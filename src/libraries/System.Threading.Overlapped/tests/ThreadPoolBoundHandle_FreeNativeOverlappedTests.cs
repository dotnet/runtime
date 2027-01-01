// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using Xunit;

public partial class ThreadPoolBoundHandleTests
{
    [Fact]
    [PlatformSpecific(TestPlatforms.Windows)] // ThreadPoolBoundHandle.BindHandle is not supported on Unix
    public void FreeNativeOverlapped_NullAsNativeOverlapped_ThrowsArgumentNullException()
    {
        using(ThreadPoolBoundHandle handle = CreateThreadPoolBoundHandle())
        {
            AssertExtensions.Throws<ArgumentNullException>("overlapped", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    handle.FreeNativeOverlapped((NativeOverlapped*)null);
                }
            });
        }
    }

    [Fact]
    [PlatformSpecific(TestPlatforms.Windows)] // ThreadPoolBoundHandle.BindHandle is not supported on Unix
    public void FreeNativeOverlapped_WhenDisposed_DoesNotThrow()
    {
        ThreadPoolBoundHandle boundHandle = CreateThreadPoolBoundHandle();
        // SAFETY: To be audited
        unsafe
        {
            NativeOverlapped* overlapped = boundHandle.AllocateNativeOverlapped((_, __, ___) => { }, new object(), new byte[256]);
            boundHandle.Dispose();
            boundHandle.FreeNativeOverlapped(overlapped);
        }
    }

    [Fact]
    [PlatformSpecific(TestPlatforms.Windows)] // ThreadPoolBoundHandle.BindHandle is not supported on Unix
    public void FreeNativeOverlapped_WithWrongHandle_ThrowsArgumentException()
    {
        using(ThreadPoolBoundHandle handle = CreateThreadPoolBoundHandle())
        {
            NativeOverlapped* overlapped;
            // SAFETY: To be audited
            unsafe
            {
                overlapped = handle.AllocateNativeOverlapped((_, __, ___) => { }, (object)null, (byte[])null);
            }

            using (ThreadPoolBoundHandle handle2 = CreateThreadPoolBoundHandle())
            {
                AssertExtensions.Throws<ArgumentException>("overlapped", () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        handle2.FreeNativeOverlapped(overlapped);
                    }
                });
            }

            // SAFETY: To be audited
            unsafe
            {
                handle.FreeNativeOverlapped(overlapped);
            }
        }
    }
}
