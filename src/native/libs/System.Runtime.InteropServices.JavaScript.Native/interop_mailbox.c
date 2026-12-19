// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Cross-thread JavaScript interop transport for the multithreaded CoreCLR browser runtime.
// The UI realm side is in interop/mailbox.ts.
//
// Every realm (the UI thread and each JSWebWorker realm pthread) and every managed thread that
// receives interop work owns a multi-producer, single-consumer mailbox in linear memory. Producers push requests on a
// lock-free stack and ring the doorbell word; the consumer takes the whole stack, reverses it
// to FIFO order and waits on the doorbell with a futex (managed threads) or Atomics.waitAsync (UI).
// A completed sync request also rings the caller's doorbell, so a waiting caller blocks on a
// single word while it services reentrant sync requests addressed to it (the interop wait).
//
// The mailbox of a JSWebWorker realm, and of its managed thread, is closed when the JSWebWorker stops:
// the head becomes JS_INTEROP_CLOSED, pending requests fail with JS_INTEROP_RESULT_CLOSED and so do
// later ones, instead of waiting forever for a consumer that is gone. Such mailboxes are leaked on purpose.

#ifdef __EMSCRIPTEN_PTHREADS__

#include <emscripten.h>
#include <emscripten/console.h>
#include <emscripten/threading.h>
#include <assert.h>
#include <errno.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <limits.h>
#include <math.h>

// Layout is shared with interop/mailbox.ts; keep every field 32-bit.
typedef struct JSInteropMailbox
{
    _Atomic int32_t doorbell;
    _Atomic int32_t head;
} JSInteropMailbox;

typedef struct JSInteropRequest
{
    int32_t next;
    int32_t op;
    int32_t flags;
    int32_t caller;   // JSInteropMailbox* rung on completion, or 0
    _Atomic int32_t done;
    int32_t arg0;
    int32_t arg1;
    int32_t result;
} JSInteropRequest;

static_assert(sizeof(JSInteropRequest) == 32, "keep in sync with interop/mailbox.ts");

#define JS_INTEROP_FLAG_SYNC 1
#define JS_INTEROP_FLAG_FREE_REQUEST 2
#define JS_INTEROP_FLAG_FREE_ARG1 4

// The head of a closed mailbox; requests are at least 4-byte aligned, so never 1.
#define JS_INTEROP_CLOSED 1
// The result of a request to a closed mailbox; keep in sync with interop/mailbox.ts and Interop.Runtime.CoreCLR.cs.
#define JS_INTEROP_RESULT_CLOSED INT32_MIN

// Operations executed by a realm; keep in sync with JSInteropOp in interop/mailbox.ts.
#define JS_INTEROP_OP_BIND_JSIMPORT 1
#define JS_INTEROP_OP_INVOKE_JSIMPORT 2
#define JS_INTEROP_OP_INVOKE_JSFUNCTION 3
#define JS_INTEROP_OP_RELEASE_CS_OWNED_OBJECT 4
#define JS_INTEROP_OP_RESOLVE_OR_REJECT_PROMISE 5
#define JS_INTEROP_OP_CANCEL_PROMISE 6
// Binds the JSImport in the target realm on first use; the function handle is the same in every realm.
#define JS_INTEROP_OP_INVOKE_JSIMPORT_BY_SIGNATURE 7
#define JS_INTEROP_OP_INSTALL_REALM 8
#define JS_INTEROP_OP_UNINSTALL_REALM 9

// Operations executed by managed threads.
#define JS_INTEROP_OP_CALL_JSEXPORT 16
#define JS_INTEROP_OP_CALL_DELEGATE 17
#define JS_INTEROP_OP_GET_MANAGED_STACK_TRACE 18
#define JS_INTEROP_OP_BIND_ASSEMBLY_EXPORTS 19
#define JS_INTEROP_OP_COMPLETE_TASK 20
#define JS_INTEROP_OP_RELEASE_JS_OWNED_OBJECT 21
#define JS_INTEROP_OP_PUMP_SYNC_CONTEXT 22
#define JS_INTEROP_OP_STOP_DISPATCHER 23

// Operations at or above this value are forwarded to the host, see SystemInteropJS_SetHostHandler.
#define JS_INTEROP_OP_HOST_FIRST 64

#define JS_INTEROP_STALL_WARNING_MS 5000

// Implemented in managed code, see JavaScriptExports.CoreCLR.cs.
extern void SystemInteropJS_CallJSExport(int32_t methodHandle, void* args);
extern void SystemInteropJS_CallDelegate(void* args);
extern void SystemInteropJS_GetManagedStackTrace(void* args);
extern void SystemInteropJS_BindAssemblyExports(void* args);
extern void SystemInteropJS_CompleteTask(void* args);
extern void SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(void* args);
extern void SystemInteropJS_PumpMainSynchronizationContext(void);

typedef int32_t (*JSInteropHostHandler)(int32_t op, int32_t arg0, int32_t arg1);

static JSInteropMailbox s_uiMailbox;
static JSInteropMailbox s_mainMailbox;
static JSInteropMailbox s_completionMailbox;
static JSInteropHostHandler s_hostHandler;
static int32_t s_threadBlockingMode;
static char* s_runtimeUrl;

static __thread JSInteropMailbox t_ownMailbox;
static __thread JSInteropMailbox* t_mailbox;
static __thread bool t_stopDispatcher;
// The mailbox of a JSWebWorker thread is on the heap, so that it outlives the thread, see SystemInteropJS_CreateRealm.
static __thread bool t_mailboxClosesOnStop;
// The mailbox of the realm running on this pthread, see realm_thread.
static __thread JSInteropMailbox* t_realmMailbox;

static JSInteropMailbox* current_mailbox(void)
{
    if (t_mailbox == NULL)
    {
        t_mailbox = &t_ownMailbox;
    }
    return t_mailbox;
}

static void ring(JSInteropMailbox* mailbox)
{
    atomic_fetch_add(&mailbox->doorbell, 1);
    emscripten_futex_wake((void*)&mailbox->doorbell, INT_MAX);
}

// Returns false when the mailbox is closed.
static bool push(JSInteropMailbox* mailbox, JSInteropRequest* request)
{
    int32_t old = atomic_load(&mailbox->head);
    do
    {
        if (old == JS_INTEROP_CLOSED)
        {
            return false;
        }
        request->next = old;
    } while (!atomic_compare_exchange_weak(&mailbox->head, &old, (int32_t)(intptr_t)request));
    ring(mailbox);
    return true;
}

// Takes all pending requests in FIFO order. Only the consumer calls it, and never after closing the mailbox.
static JSInteropRequest* take_all(JSInteropMailbox* mailbox)
{
    JSInteropRequest* lifo = (JSInteropRequest*)(intptr_t)atomic_exchange(&mailbox->head, 0);
    assert((int32_t)(intptr_t)lifo != JS_INTEROP_CLOSED);
    JSInteropRequest* fifo = NULL;
    while (lifo != NULL)
    {
        JSInteropRequest* next = (JSInteropRequest*)(intptr_t)lifo->next;
        lifo->next = (int32_t)(intptr_t)fifo;
        fifo = lifo;
        lifo = next;
    }
    return fifo;
}

static void complete(JSInteropRequest* request, int32_t result)
{
    int32_t flags = request->flags;
    JSInteropMailbox* caller = (JSInteropMailbox*)(intptr_t)request->caller;
    if (flags & JS_INTEROP_FLAG_FREE_ARG1)
    {
        free((void*)(intptr_t)request->arg1);
    }
    if (flags & JS_INTEROP_FLAG_FREE_REQUEST)
    {
        free(request);
    }
    else
    {
        request->result = result;
        atomic_store(&request->done, 1);
        emscripten_futex_wake((void*)&request->done, INT_MAX);
    }
    if (caller != NULL)
    {
        ring(caller);
    }
}

// Called by the consumer when it stops for good.
static void close_mailbox(JSInteropMailbox* mailbox)
{
    JSInteropRequest* pending = (JSInteropRequest*)(intptr_t)atomic_exchange(&mailbox->head, JS_INTEROP_CLOSED);
    while (pending != NULL)
    {
        JSInteropRequest* next = (JSInteropRequest*)(intptr_t)pending->next;
        complete(pending, JS_INTEROP_RESULT_CLOSED);
        pending = next;
    }
}

static void handle(JSInteropRequest* request)
{
    void* args = (void*)(intptr_t)request->arg1;
    switch (request->op)
    {
        case JS_INTEROP_OP_CALL_JSEXPORT:
            SystemInteropJS_CallJSExport(request->arg0, args);
            break;
        case JS_INTEROP_OP_CALL_DELEGATE:
            SystemInteropJS_CallDelegate(args);
            break;
        case JS_INTEROP_OP_GET_MANAGED_STACK_TRACE:
            SystemInteropJS_GetManagedStackTrace(args);
            break;
        case JS_INTEROP_OP_BIND_ASSEMBLY_EXPORTS:
            SystemInteropJS_BindAssemblyExports(args);
            break;
        case JS_INTEROP_OP_COMPLETE_TASK:
            SystemInteropJS_CompleteTask(args);
            break;
        case JS_INTEROP_OP_RELEASE_JS_OWNED_OBJECT:
            SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(args);
            break;
        case JS_INTEROP_OP_PUMP_SYNC_CONTEXT:
            // Pumps the JSSynchronizationContext of the current thread.
            SystemInteropJS_PumpMainSynchronizationContext();
            break;
        case JS_INTEROP_OP_STOP_DISPATCHER:
            t_stopDispatcher = true;
            break;
        default:
            if (request->op >= JS_INTEROP_OP_HOST_FIRST && s_hostHandler != NULL)
            {
                complete(request, s_hostHandler(request->op, request->arg0, request->arg1));
                return;
            }
            abort();
    }
    complete(request, 0);
}

// Sync call into a realm. While waiting, service sync requests addressed to this thread,
// such as a nested sync JSExport called by the JS code we are waiting on.
static int32_t dispatch(JSInteropMailbox* target, int32_t op, int32_t arg0, int32_t arg1)
{
    JSInteropMailbox* self = current_mailbox();
    JSInteropRequest request;
    memset(&request, 0, sizeof(request));
    request.op = op;
    request.flags = JS_INTEROP_FLAG_SYNC;
    request.caller = (int32_t)(intptr_t)self;
    request.arg0 = arg0;
    request.arg1 = arg1;
    if (!push(target, &request))
    {
        return JS_INTEROP_RESULT_CLOSED;
    }

    JSInteropRequest* deferred = NULL;
    JSInteropRequest* deferredTail = NULL;
    bool reported = false;
    for (;;)
    {
        int32_t seen = atomic_load(&self->doorbell);
        if (atomic_load(&request.done))
        {
            break;
        }
        JSInteropRequest* pending = take_all(self);
        while (pending != NULL)
        {
            JSInteropRequest* next = (JSInteropRequest*)(intptr_t)pending->next;
            if (pending->flags & JS_INTEROP_FLAG_SYNC)
            {
                handle(pending);
            }
            else
            {
                pending->next = 0;
                if (deferredTail != NULL)
                {
                    deferredTail->next = (int32_t)(intptr_t)pending;
                }
                else
                {
                    deferred = pending;
                }
                deferredTail = pending;
            }
            pending = next;
        }
        if (atomic_load(&request.done))
        {
            break;
        }
        if (emscripten_futex_wait((void*)&self->doorbell, (uint32_t)seen, JS_INTEROP_STALL_WARNING_MS) == -ETIMEDOUT && !reported)
        {
            reported = true;
            // Not stdio: it is proxied to the UI thread, which may be what we are waiting for.
            emscripten_errf("Managed thread %p is waiting for a JS realm for more than %d ms (interop operation %d).",
                (void*)pthread_self(), JS_INTEROP_STALL_WARNING_MS, op);
        }
    }

    // Async posts that arrived during the wait run after it, in order.
    while (deferred != NULL)
    {
        JSInteropRequest* next = (JSInteropRequest*)(intptr_t)deferred->next;
        handle(deferred);
        deferred = next;
    }
    return request.result;
}

EMSCRIPTEN_KEEPALIVE int32_t SystemInteropJS_DispatchToUI(int32_t op, int32_t arg0, int32_t arg1)
{
    return dispatch(&s_uiMailbox, op, arg0, arg1);
}

// Runs the message loop of a managed thread until a STOP_DISPATCHER request, which may have been
// handled already by a sync call before the loop started.
static void run_dispatcher(JSInteropMailbox* mailbox)
{
    t_mailbox = mailbox;
    while (!t_stopDispatcher)
    {
        int32_t seen = atomic_load(&mailbox->doorbell);
        JSInteropRequest* pending = take_all(mailbox);
        while (pending != NULL)
        {
            JSInteropRequest* next = (JSInteropRequest*)(intptr_t)pending->next;
            handle(pending);
            pending = next;
        }
        if (t_stopDispatcher)
        {
            break;
        }
        emscripten_futex_wait((void*)&mailbox->doorbell, (uint32_t)seen, INFINITY);
    }
    t_stopDispatcher = false;
    if (t_mailboxClosesOnStop && mailbox == t_mailbox)
    {
        // The JSWebWorker stopped: its realm may still have a late request on the way.
        close_mailbox(mailbox);
        t_mailboxClosesOnStop = false;
        t_mailbox = &t_ownMailbox;
    }
}

static void* completion_thread(void* arg)
{
    (void)arg;
    run_dispatcher(&s_completionMailbox);
    return NULL;
}

void SystemInteropJS_SetHostHandler(JSInteropHostHandler handler)
{
    s_hostHandler = handler;
}

// Called on the main managed thread: starts the completion thread and runs the main dispatcher.
void SystemInteropJS_RunMainThread(void)
{
    pthread_t thread;
    pthread_attr_t attr;
    pthread_attr_init(&attr);
    pthread_attr_setdetachstate(&attr, PTHREAD_CREATE_DETACHED);
    if (pthread_create(&thread, &attr, completion_thread, NULL) != 0)
    {
        abort();
    }
    pthread_attr_destroy(&attr);
    run_dispatcher(&s_mainMailbox);
}

// Posts a request to the main managed thread. The caller polls or waits on request->done and frees the request.
EMSCRIPTEN_KEEPALIVE JSInteropRequest* SystemInteropJS_PostToMainThread(int32_t op, int32_t arg0, int32_t arg1)
{
    JSInteropRequest* request = (JSInteropRequest*)calloc(1, sizeof(JSInteropRequest));
    if (request == NULL)
    {
        abort();
    }
    request->op = op;
    request->arg0 = arg0;
    request->arg1 = arg1;
    bool pushed = push(&s_mainMailbox, request);
    assert(pushed);
    (void)pushed;
    return request;
}

// Fire-and-forget request, freed by the consumer. FIFO with the other requests of this thread.
static void post(JSInteropMailbox* target, int32_t op, int32_t arg0, int32_t arg1)
{
    JSInteropRequest* request = (JSInteropRequest*)calloc(1, sizeof(JSInteropRequest));
    if (request == NULL)
    {
        abort();
    }
    request->op = op;
    request->flags = JS_INTEROP_FLAG_FREE_REQUEST;
    request->arg0 = arg0;
    request->arg1 = arg1;
    if (!push(target, request))
    {
        // the target stopped; so did the work this request was for
        free(request);
    }
}

EMSCRIPTEN_KEEPALIVE void SystemInteropJS_PostToUI(int32_t op, int32_t arg0, int32_t arg1)
{
    post(&s_uiMailbox, op, arg0, arg1);
}

// Sync request to any mailbox: a realm, or a managed thread. Returns JS_INTEROP_RESULT_CLOSED if the target stopped.
int32_t SystemInteropJS_DispatchToRealm(int32_t mailbox, int32_t op, int32_t arg0, int32_t arg1)
{
    return dispatch((JSInteropMailbox*)(intptr_t)mailbox, op, arg0, arg1);
}

// Fire-and-forget request to any mailbox: a realm, or a managed thread.
void SystemInteropJS_PostToRealm(int32_t mailbox, int32_t op, int32_t arg0, int32_t arg1)
{
    post((JSInteropMailbox*)(intptr_t)mailbox, op, arg0, arg1);
}

int32_t SystemInteropJS_GetUIMailbox(void)
{
    return (int32_t)(intptr_t)&s_uiMailbox;
}

int32_t SystemInteropJS_GetCurrentMailbox(void)
{
    return (int32_t)(intptr_t)current_mailbox();
}

// Runs the message loop of the calling managed thread until it receives STOP_DISPATCHER.
void SystemInteropJS_RunDispatcher(void)
{
    run_dispatcher(current_mailbox());
}

// Implemented in native/index.ts: bootstraps the interop JS in the worker and runs the realm mailbox.
extern void SystemInteropJS_StartRealm(int32_t realm, int32_t managed, int32_t completion, int32_t threadBlockingMode, const char* runtimeUrl);

typedef struct JSInteropRealmStart
{
    JSInteropMailbox* realm;
    JSInteropMailbox* managed;
} JSInteropRealmStart;

static void* realm_thread(void* arg)
{
    JSInteropRealmStart start = *(JSInteropRealmStart*)arg;
    free(arg);
    t_realmMailbox = start.realm;
    // The realm lives in the JS event loop of this worker until SystemInteropJS_ExitRealm.
    emscripten_runtime_keepalive_push();
    SystemInteropJS_StartRealm((int32_t)(intptr_t)start.realm, (int32_t)(intptr_t)start.managed,
        (int32_t)(intptr_t)&s_completionMailbox, s_threadBlockingMode, s_runtimeUrl);
    return NULL;
}

// Starts a JS realm pthread paired with the calling managed thread, whose mailbox is managedMailbox. Requests can be
// dispatched to the returned mailbox right away; they run once the realm has started.
// The mailbox of the calling thread moves to the heap and is closed when its dispatcher stops, because the realm
// may still call it after the thread is gone. Nothing else knows the address of the thread's mailbox yet.
int32_t SystemInteropJS_CreateRealm(int32_t managedMailbox)
{
    assert((JSInteropMailbox*)(intptr_t)managedMailbox == current_mailbox());
    if (!t_mailboxClosesOnStop)
    {
        JSInteropMailbox* own = (JSInteropMailbox*)calloc(1, sizeof(JSInteropMailbox));
        if (own == NULL)
        {
            abort();
        }
        t_mailbox = own;
        t_mailboxClosesOnStop = true;
    }
    managedMailbox = (int32_t)(intptr_t)t_mailbox;

    JSInteropMailbox* realm = (JSInteropMailbox*)calloc(1, sizeof(JSInteropMailbox));
    JSInteropRealmStart* start = (JSInteropRealmStart*)malloc(sizeof(JSInteropRealmStart));
    if (realm == NULL || start == NULL)
    {
        abort();
    }
    start->realm = realm;
    start->managed = (JSInteropMailbox*)(intptr_t)managedMailbox;

    pthread_t thread;
    pthread_attr_t attr;
    pthread_attr_init(&attr);
    pthread_attr_setdetachstate(&attr, PTHREAD_CREATE_DETACHED);
    int rc = pthread_create(&thread, &attr, realm_thread, start);
    pthread_attr_destroy(&attr);
    if (rc != 0)
    {
        free(start);
        free(realm);
        return 0;
    }
    return (int32_t)(intptr_t)realm;
}

// Called by the realm JS after UNINSTALL_REALM. Requests that arrived meanwhile, and later ones, fail.
// The mailbox is leaked on purpose: a late request may still target it. pthread_exit throws 'unwind' to the calling JS.
EMSCRIPTEN_KEEPALIVE void SystemInteropJS_ExitRealm(void)
{
    close_mailbox(t_realmMailbox);
    t_realmMailbox = NULL;
    emscripten_runtime_keepalive_pop();
    pthread_exit(NULL);
}

// Called by interop/mailbox.ts before the main managed thread starts.
// Returns the [ui, main, completion] mailbox addresses and stores the JSThreadBlockingMode for managed code
// and the URL of dotnet.runtime.js for JS realms. Takes ownership of runtimeUrl.
EMSCRIPTEN_KEEPALIVE void SystemInteropJS_InitializeMailboxes(int32_t* mailboxes, int32_t threadBlockingMode, char* runtimeUrl)
{
    s_threadBlockingMode = threadBlockingMode;
    s_runtimeUrl = runtimeUrl;
    mailboxes[0] = (int32_t)(intptr_t)&s_uiMailbox;
    mailboxes[1] = (int32_t)(intptr_t)&s_mainMailbox;
    mailboxes[2] = (int32_t)(intptr_t)&s_completionMailbox;
}

// JSHostImplementation.JSThreadBlockingMode, read once by JSProxyContext.
int32_t SystemInteropJS_GetThreadBlockingMode(void)
{
    return s_threadBlockingMode;
}

#endif // __EMSCRIPTEN_PTHREADS__
