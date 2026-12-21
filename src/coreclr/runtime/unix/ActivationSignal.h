// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Signal used to inject activations into threads.

#ifndef _ACTIVATION_SIGNAL_H_
#define _ACTIVATION_SIGNAL_H_

// Wasm has no signals to inject activations with.
#ifndef FEATURE_PORTABLE_HELPERS

#include <errno.h>
#include <pthread.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
#ifdef __APPLE__
#include <dispatch/dispatch.h>
#endif

#ifdef SIGRTMIN
#define INJECT_ACTIVATION_SIGNAL SIGRTMIN
#else
#define INJECT_ACTIVATION_SIGNAL SIGUSR1
#endif

#ifdef __APPLE__
// Allows sending the activation signal to dispatch queue threads. Returns true on success.
inline bool AllowActivationSignalOnDispatchQueueThreads()
{
#ifndef HOST_TVOS // dispatch_allow_send_signals is not available on tvOS
    if (__builtin_available(macOS 14.4, iOS 17.4, *))
    {
        return dispatch_allow_send_signals(INJECT_ACTIVATION_SIGNAL) == 0;
    }
#endif // !HOST_TVOS

    return false;
}
#endif // __APPLE__

enum class ActivationSignalResult
{
    Sent,
    NotSent, // The thread can't take the signal right now; the caller may retry later.
    Failed,  // Sending the signal failed; the caller should fail fast.
};

// Sends the activation signal to the given thread.
inline ActivationSignalResult SendActivationSignal(pthread_t thread)
{
    int status = pthread_kill(thread, INJECT_ACTIVATION_SIGNAL);

    // We can get EAGAIN when printing stack overflow stack trace and when other threads hit
    // stack overflow too. Those are held in the sigsegv_handler with blocked signals until
    // the process exits.
    // ESRCH may happen on some OSes when the thread is exiting.
    if ((status == EAGAIN)
     || (status == ESRCH)
#ifdef __APPLE__
        // On Apple, pthread_kill is not allowed to be sent to dispatch queue threads on macOS older than 14.4 or iOS/tvOS older than 17.4
     || (status == ENOTSUP)
#endif
       )
    {
        return ActivationSignalResult::NotSent;
    }

    if (status != 0)
    {
        // Sending the signal can fail if the signal ID is invalid, if the thread doesn't exist
        // anymore, or if the environment denies sending signals to threads of this process
        // (e.g. a restrictive AppArmor/seccomp policy returning EACCES or EPERM). Report the
        // reason, since the resulting abort is otherwise very hard to diagnose.
        fprintf(stderr, "Failed to inject activation signal %d into thread: %s (%d)\n",
            INJECT_ACTIVATION_SIGNAL, strerror(status), status);
        return ActivationSignalResult::Failed;
    }

    return ActivationSignalResult::Sent;
}

#endif // !FEATURE_PORTABLE_HELPERS

#endif // _ACTIVATION_SIGNAL_H_
