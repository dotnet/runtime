// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace System.Threading
{
    public sealed partial class PreAllocatedOverlapped : IDisposable, IDeferredDisposable
    {
        internal readonly unsafe Win32ThreadPoolNativeOverlapped* _overlappedWindowsThreadPool;

        internal bool IsUserObject(byte[]? buffer)
        {
            // SAFETY: To be audited
            unsafe
            {
                return _overlappedWindowsThreadPool->IsUserObject(buffer);
            }
        }

        private void IDeferredDisposableOnFinalReleaseWindowsThreadPool(bool disposed)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_overlappedWindowsThreadPool != null)
                {
                    if (disposed)
                        Win32ThreadPoolNativeOverlapped.Free(_overlappedWindowsThreadPool);
                    else
                        *Win32ThreadPoolNativeOverlapped.ToNativeOverlapped(_overlappedWindowsThreadPool) = default(NativeOverlapped);
                }
            }
        }
    }
}
