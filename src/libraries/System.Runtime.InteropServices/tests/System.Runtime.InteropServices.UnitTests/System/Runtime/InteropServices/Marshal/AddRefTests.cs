// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices.Tests.Common;
using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class AddRefTests
    {
        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "Built-in COM / ComWrappers is not supported on WebAssembly")]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/76005", typeof(PlatformDetection), nameof(PlatformDetection.IsNativeAot), nameof(PlatformDetection.IsNotWindows))]
        public void AddRef_ValidPointer_Success()
        {
            var cw = new ComWrappersImpl();
            IntPtr iUnknown = cw.GetOrCreateComInterfaceForObject(new object(), CreateComInterfaceFlags.None);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(2, Marshal.AddRef(iUnknown));
                    Assert.Equal(3, Marshal.AddRef(iUnknown));

                    Marshal.Release(iUnknown);
                    Marshal.Release(iUnknown);
                    Assert.Equal(2, Marshal.AddRef(iUnknown));
                    Marshal.Release(iUnknown);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(iUnknown);
                }
            }
        }

        [Fact]
        public void AddRef_ZeroPointer_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("pUnk", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.AddRef(IntPtr.Zero);
                }
            });
        }
    }
}
