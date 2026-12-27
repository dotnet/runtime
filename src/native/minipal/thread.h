// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef HAVE_MINIPAL_THREAD_H
#define HAVE_MINIPAL_THREAD_H

#ifndef HOST_WINDOWS

#include <stdbool.h>
#include <stddef.h>
#include <pthread.h>
#include <minipal/utils.h>

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Get the current thread ID without caching in a TLS variable.
 *
 * @return The current thread ID as a size_t value.
 */
size_t minipal_get_current_thread_id_no_cache(void);

#if !defined(__wasm) || defined(_REENTRANT)
extern PLATFORM_THREAD_LOCAL size_t minipal_cached_thread_id;
#endif

/**
 * Get the current thread ID.
 *
 * @return The current thread ID as a size_t value.
 */
inline size_t minipal_get_current_thread_id(void)
{
#if defined(__wasm) && !defined(_REENTRANT)
    return minipal_get_current_thread_id_no_cache();

#else // !__wasm || _REENTRANT
    if (!minipal_cached_thread_id)
    {
        minipal_cached_thread_id = minipal_get_current_thread_id_no_cache();
    }

    return minipal_cached_thread_id;
#endif // __wasm && !_REENTRANT
}

/**
 * Set the name of the specified thread. Names longer than the platform limit are truncated.
 *
 * @param thread The thread for which to set the name.
 * @param name The desired name for the thread.
 * @return 0 on success, or an error code if the operation fails.
 */
int minipal_set_thread_name(pthread_t thread, const char* name);

/**
 * Get the full range of memory reserved for the current thread's stack.
 *
 * @param low Receives the lowest address of the stack, which is its limit.
 * @param high Receives the highest address of the stack, which is its base.
 * @return true on success, false if the bounds can't be determined.
 */
bool minipal_get_current_thread_stack_bounds(void** low, void** high);

#ifdef __cplusplus
}
#endif // extern "C"

#else // !HOST_WINDOWS

#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Get the current thread ID.
 *
 * @return The current thread ID as a size_t value.
 */
size_t minipal_get_current_thread_id(void);

#ifdef __cplusplus
}
#endif // extern "C"

#endif // !HOST_WINDOWS

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Get the current process ID.
 *
 * @return The current process ID.
 */
uint32_t minipal_get_current_process_id(void);

/**
 * Raise the priority of the current thread to normal if it is lower, for example while other threads
 * wait for this one. A thread in background processing mode leaves that mode until it is restored.
 * Does nothing on platforms other than Windows.
 *
 * @return The state to pass to minipal_restore_current_thread_priority, or 0 if nothing was changed.
 */
uint32_t minipal_boost_current_thread_priority(void);

/**
 * Undo minipal_boost_current_thread_priority. Must be called on the same thread.
 *
 * @param state The value returned by minipal_boost_current_thread_priority.
 */
void minipal_restore_current_thread_priority(uint32_t state);

#ifdef __cplusplus
}
#endif // extern "C"

#endif // HAVE_MINIPAL_THREAD_H
