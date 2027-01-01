// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript
{
    public static partial class CancelablePromise
    {
        public static void CancelPromise(Task promise)
        {
            // this check makes sure that promiseGCHandle is still valid handle
            if (promise.IsCompleted)
            {
                return;
            }
            JSHostImplementation.PromiseHolder? holder = promise.AsyncState as JSHostImplementation.PromiseHolder;
            if (holder == null) throw new InvalidOperationException("Expected Task converted from JS Promise");

#if !FEATURE_WASM_MANAGED_THREADS
            if (holder.IsDisposed)
            {
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                Interop.Runtime.CancelPromise(holder.GCHandle);
            }
#else
            lock (holder.ProxyContext)
            {
                if (promise.IsCompleted || holder.IsDisposed || holder.ProxyContext._isDisposed)
                {
                    return;
                }

                // SAFETY: To be audited
                unsafe
                {
                    if (Interlocked.CompareExchange(ref (*holder.State).IsResolving, 1, 0) != 0)
                    {
                        return;
                    }
                }

                if (holder.ProxyContext.IsCurrentThread())
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Interop.Runtime.CancelPromise(holder.GCHandle);
                    }
                }
                else
                {
                    Interop.Runtime.CancelPromisePost(holder.ProxyContext.JSNativeTID, holder.GCHandle);
                }
            }
#endif
        }
    }
}
