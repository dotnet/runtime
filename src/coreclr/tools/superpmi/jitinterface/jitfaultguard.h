// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Lets the collector save the method context when the JIT crashes (an access violation, a division by zero, an
// illegal instruction) elsewhere than on Windows, where the structured exception handling of the callers does it.
// While a thread runs the code of the JIT, it is marked in TLS; a fault on such a thread jumps back to
// CallCatchingJitFaults, which returns the signal so that the caller can save what was recorded (on the thread's
// stack, as the handler can run on a small alternate stack) and then pass the signal on. Any other signal goes to the
// handler that was installed before (for example, that of the runtime).

#ifndef JITFAULTGUARD_H
#define JITFAULTGUARD_H

#ifndef _WIN32
#define JIT_FAULT_GUARD 1

#include <atomic>
#include <pthread.h>
#include <setjmp.h>
#include <signal.h>
#include <mutex>

namespace JitFaultGuard
{
    static const int s_signals[] = {SIGSEGV, SIGBUS, SIGILL, SIGFPE};
    static const int SignalCount = sizeof(s_signals) / sizeof(s_signals[0]);

    static struct sigaction s_previousActions[SignalCount];

    // The JIT call that CallCatchingJitFaults runs on the thread, while the thread runs the code of the JIT.
    struct Scope
    {
        sigjmp_buf jmp;
        volatile int signal;
    };

    // Use a pthread_key_t slot instead of thread_local to avoid async-signal-unsafe
    // dynamic TLS allocation via __tls_get_addr in this dlopen'd library when the
    // SIGSEGV handler runs on a thread that has never called compileMethod.
    static pthread_key_t s_scopeKey;
    static std::atomic<bool> s_handlersInstalled;

    static Scope* GetScope()
    {
        return s_handlersInstalled.load(std::memory_order_acquire) ? static_cast<Scope*>(pthread_getspecific(s_scopeKey)) : nullptr;
    }

    static void SetScope(Scope* scope)
    {
        if (s_handlersInstalled.load(std::memory_order_acquire))
            pthread_setspecific(s_scopeKey, scope);
    }

    static void ChainToPreviousHandler(int signal, siginfo_t* info, void* context)
    {
        const struct sigaction* previous = nullptr;
        for (int i = 0; i < SignalCount; i++)
        {
            if (s_signals[i] == signal)
                previous = &s_previousActions[i];
        }

        if (previous != nullptr && (previous->sa_flags & SA_SIGINFO) != 0)
        {
            previous->sa_sigaction(signal, info, context);
        }
        else if (previous != nullptr && previous->sa_handler == SIG_IGN)
        {
            return;
        }
        else if (previous != nullptr && previous->sa_handler != SIG_DFL)
        {
            previous->sa_handler(signal);
        }
        else
        {
            // The fault happens again when the handler returns, with the default action; a signal that was sent
            // rather than caused by an instruction is sent again.
            struct sigaction action = {};
            action.sa_handler = SIG_DFL;
            sigaction(signal, &action, nullptr);
            if (info->si_code <= 0)
                raise(signal);
        }
    }

    static void Handler(int signal, siginfo_t* info, void* context)
    {
        // Only a fault of an instruction (si_code > 0), not a signal that was sent.
        Scope* scope = info->si_code > 0 ? GetScope() : nullptr;
        if (scope != nullptr)
        {
            SetScope(nullptr);
            scope->signal = signal;
            siglongjmp(scope->jmp, 1);
        }

        ChainToPreviousHandler(signal, info, context);
    }

    static void InstallHandlers()
    {
        static std::once_flag s_installed;
        std::call_once(s_installed, []() {
            if (pthread_key_create(&s_scopeKey, nullptr) != 0)
                return;

            s_handlersInstalled.store(true, std::memory_order_release);
            for (int i = 0; i < SignalCount; i++)
            {
                struct sigaction action = {};
                action.sa_sigaction = Handler;
                action.sa_flags = SA_SIGINFO | SA_RESTART;

                // Populate s_previousActions[i] before installing Handler, without overwriting
                // it in the second sigaction call; preserve sa_mask, SA_ONSTACK, and SA_NODEFER
                // for the chained handler.
                sigaction(s_signals[i], nullptr, &s_previousActions[i]);
                action.sa_mask = s_previousActions[i].sa_mask;
                action.sa_flags |= s_previousActions[i].sa_flags & (SA_ONSTACK | SA_NODEFER);
                sigaction(s_signals[i], &action, nullptr);
            }
        });
    }

    // Marks the thread as outside of the JIT while the JIT calls out (to the EE, the host or the managed collector),
    // whose faults are theirs to handle.
    struct OutsideJit
    {
        Scope* scope;

        OutsideJit()
            : scope(GetScope())
        {
            if (scope != nullptr)
                SetScope(nullptr);
        }

        ~OutsideJit()
        {
            SetScope(scope);
        }
    };

    // Calls 'call', which runs the JIT, and returns 0; or the signal of a fault while the thread ran the code of the
    // JIT, which abandons the call.
    template <typename F>
    static int CallCatchingJitFaults(F& call)
    {
        InstallHandlers();

        Scope scope;
        scope.signal = 0;
        OutsideJit restorer;
        if (sigsetjmp(scope.jmp, 1) == 0)
        {
            SetScope(&scope);
            call();
            return 0;
        }

        return scope.signal;
    }

    // Ends the process with the signal of the fault, as it would have without the collector.
    static void Raise(int signal)
    {
        struct sigaction action = {};
        action.sa_handler = SIG_DFL;
        sigaction(signal, &action, nullptr);
        raise(signal);
    }
}

#endif

#endif // JITFAULTGUARD_H
