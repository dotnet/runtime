# Browser WebAssembly threading

For WebAssembly documentation including building, testing, and debugging, see [WebAssembly Documentation](../../workflow/wasm-documentation.md).

## Building the runtime

Build the runtime with `/p:TargetRid=browser-threads-wasm` to select the threaded CoreCLR Browser wasm32 interpreter.

This builds the separate `Microsoft.NETCore.App.Runtime.browser-threads-wasm` pack. The browser
loader starts an Emscripten owner Worker, which starts managed Main on a
separate pthread. The page must be cross-origin isolated and the browser must
support module Workers and `Atomics.waitAsync`.

The page does not instantiate the native Wasm runtime. It receives the shared
memory and can use `localHeapView*()` to obtain a view of the current buffer.
Obtain a fresh view after memory growth.

After `create()` completes, `getAssemblyExports()` exposes supported Task-returning
exports to Window. The asynchronous channel supports multiple arguments, including
strings, numbers, booleans, nulls and copied byte arrays. A module registered in
Window with `setModuleImports()` can provide Task-returning imports to managed Main,
including during startup. Imports registered locally on managed Main take precedence.
Window-owned objects, delegates, spans, shared heap views, and synchronous Window
module imports do not cross this channel.

The scalar `int` exports retain the four-slot shared mailbox and their special
call-scoped import mechanism. An `int`-returning export requires an explicit
blocking-wait mode. Closing the runtime rejects pending calls on both transports.
Calls can complete out of order.

With `WasmJSThreadBlockingMode=PreventSynchronousJSExport`, the page submits
calls from a later browser task. Calls enter managed code in submission order,
including while an asynchronous `runMain()` is pending.
`runtime.INTERNAL.whenPendingManagedCallsStarted()` waits for earlier calls to
enter managed code, not for their Tasks to finish.

## Building sample apps

Apps select the threaded pack with `<RuntimeIdentifier>browser-threads-wasm</RuntimeIdentifier>`.

## Libraries feature defines

Libraries use the selected RID to conditionally define
`FEATURE_WASM_MANAGED_THREADS` which is used to affect how the libraries are built for the multi-threaded
runtime.

### Ref assemblies

For ref assemblies that have APIs that are related to threading, we use
`[UnsupportedOSPlatform("browser")]` under a `FEATURE_WASM_MANAGED_THREADS` define to mark APIs that are not
supported with the single-threaded runtime.  Each such ref assembly (for example
`System.Threading.Thread`) is defined in two places: `src/libraries/System.Threading.Thread/ref` for
the single-threaded ref assemblies, and
`src/libraries/System.Threading.Thread.WebAssembly.Threading/ref/` for the multi-threaded ref
assemblies.  By default users compile against the single-threaded ref assemblies, but by adding a
`PackageReference` to `Microsoft.NET.WebAssembly.Threading`, they get the multi-threaded ref
assemblies.
This fork of reference assemblies exists just for the experimental support. It will have to be undone if/once wasm threads are supported for real.

### Implementation assemblies

The implementation in `System.Private.CoreLib` checks
`System.Runtime.CompilerServices.RuntimeFeature.IsMultithreadingSupported` or uses
`FEATURE_MULTITHREADING` to guard code paths that depend on
multi-threading. The property is a boolean constant that allows the IL trimmer and JIT to drop the
multi-threaded implementation in the single-threaded CoreLib.

The implementation should not use `[UnsupportedOSPlatform("browser")]`

Synchronous wait APIs can succeed when a semaphore count, task completion, or set state is already
available, and a zero-timeout wait should return its normal result. Both single-threaded and
multi-threaded implementations also honor positive finite timeouts. On the DOM thread, these waits
may spin until the operation succeeds or the timeout expires. They do not pump the JavaScript event
loop or run queued managed work, so they can delay rendering and event processing. Unsatisfied
infinite waits remain unsupported in single-threaded implementations.

Multi-threaded WebAssembly implementations should pass the wait timeout to
`System.Runtime.CompilerServices.RuntimeFeature.ThrowIfBlockingIsNotSupported(millisecondsTimeout)`.
Only infinite waits are subject to the current thread's blocking policy. Operations without a timeout
omit the argument, which defaults to an infinite timeout. The public APIs remain annotated as
unsupported because whether a wait blocks depends on runtime state.

## Running work on other threads

Emscripten provides an API to queue up callbacks to run on the main thread, or on a particular
worker thread.  See
[`emscripten/threading.h`](https://github.com/emscripten-core/emscripten/blob/main/system/include/emscripten/threading.h).

## Background tasks

The runtime has a number of tasks that are scheduled with `SystemJS_ScheduleBackgroundJob`
(pumping the threadpool task queue, running GC finalizers, etc).

The browser host queues these tasks on the JavaScript event loop and invokes
`SystemJS_ExecuteBackgroundJobCallback` when the work is ready to run.

## JS interop on dedicated threads

JavaScript objects have web-worker affinity. DOM objects, WebSockets, and their promises cannot be
used from a different worker. `JSSynchronizationContext` keeps continuations on the worker that owns
those objects instead of allowing an `await` continuation to resume on an arbitrary thread-pool thread.

Browser events, such as an incoming WebSocket message, can arrive after the worker's synchronous code
has completed. A worker used for JavaScript interop therefore has a user-managed lifetime.
[JSWebWorker](../../../src/libraries/System.Runtime.InteropServices.JavaScript/src/System/Runtime/InteropServices/JavaScript/JSWebWorker.cs)
is the API for starting these dedicated workers.
