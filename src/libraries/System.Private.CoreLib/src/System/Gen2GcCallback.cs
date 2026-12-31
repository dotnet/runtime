// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.ConstrainedExecution;
using System.Runtime.InteropServices;

namespace System
{
    /// <summary>
    /// Schedules a callback roughly every gen 2 GC (you may see a Gen 0 an Gen 1 but only once)
    /// (We can fix this by capturing the Gen 2 count at startup and testing, but I mostly don't care)
    /// </summary>
    internal sealed class Gen2GcCallback : CriticalFinalizerObject
    {
        private readonly Func<bool>? _callback;
        private WeakGCHandle<Func<bool>> _weakCallback;

        private Gen2GcCallback(Func<bool> callback, bool weak)
        {
            if (weak)
            {
                _weakCallback = new WeakGCHandle<Func<bool>>(callback);
            }
            else
            {
                _callback = callback;
            }
        }

        /// <summary>
        /// Schedule 'callback' to be called in the next GC.  If the callback returns true it is
        /// rescheduled for the next Gen 2 GC.  Otherwise the callbacks stop.
        /// </summary>
        public static void Register(Func<bool> callback)
        {
            // Create an unreachable object that remembers the callback function.
            new Gen2GcCallback(callback, weak: false);
        }

        /// <summary>
        /// Schedule 'callback' to be called in the next GC without rooting it.
        /// The caller must keep 'callback' alive for as long as it wants to receive callbacks.
        ///
        /// NOTE: This callback will be kept alive until either the callback function returns false,
        /// or the callback delegate dies.
        /// </summary>
        public static void RegisterWeak(Func<bool> callback)
        {
            // Create an unreachable object that weakly references the callback function.
            new Gen2GcCallback(callback, weak: true);
        }

        ~Gen2GcCallback()
        {
            Func<bool>? callback = _callback;
            if (callback is null)
            {
                if (!_weakCallback.IsAllocated)
                {
                    // Constructor failed before allocating the weak handle (e.g. OutOfMemoryException).
                    return;
                }

                if (!_weakCallback.TryGetTarget(out callback))
                {
                    // The callback delegate is dead, so this Gen2GcCallback object is no longer needed.
                    _weakCallback.Dispose();
                    return;
                }
            }

            // Execute the callback method.
            try
            {
                if (!callback())
                {
                    // If the callback returns false, this callback object is no longer needed.
                    if (_weakCallback.IsAllocated)
                    {
                        _weakCallback.Dispose();
                    }
                    return;
                }
            }
            catch
            {
                // Ensure that we still get a chance to resurrect this object, even if the callback throws an exception.
#if DEBUG
                // Except in DEBUG, as we really shouldn't be hitting any exceptions here.
                throw;
#endif
            }

            // Resurrect ourselves by re-registering for finalization.
            GC.ReRegisterForFinalize(this);
        }
    }
}
