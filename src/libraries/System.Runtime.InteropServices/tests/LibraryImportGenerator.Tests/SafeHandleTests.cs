// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;
using Xunit;

namespace LibraryImportGenerator.IntegrationTests
{
    partial class NativeExportsNE
    {
        public partial class NativeExportsSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public NativeExportsSafeHandle() : base(ownsHandle: true)
            { }

            protected override bool ReleaseHandle()
            {
                bool didRelease;
                // SAFETY: To be audited
                unsafe
                {
                    didRelease = NativeExportsNE.ReleaseHandle(handle);
                }
                Assert.True(didRelease);
                return didRelease;
            }

            public static NativeExportsSafeHandle CreateNewHandle()
            {
                // SAFETY: To be audited
                unsafe
                {
                    return AllocateHandle();
                }
            }


            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "alloc_handle")]
            private static unsafe partial NativeExportsSafeHandle AllocateHandle();
        }

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "alloc_handle")]
        public static unsafe partial NativeExportsSafeHandle AllocateHandle();

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "alloc_handle_out")]
        public static unsafe partial void AllocateHandle(out NativeExportsSafeHandle handle);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "release_handle")]
        [return:MarshalAs(UnmanagedType.I1)]
        private static unsafe partial bool ReleaseHandle(nint handle);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "is_handle_alive")]
        [return:MarshalAs(UnmanagedType.I1)]
        public static unsafe partial bool IsHandleAlive(NativeExportsSafeHandle handle);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "modify_handle")]
        public static unsafe partial void ModifyHandle(ref NativeExportsSafeHandle handle, [MarshalAs(UnmanagedType.I1)] bool newHandle);
    }

    public class SafeHandleTests
    {
        [Fact]
        public void ReturnValue_CreatesSafeHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                using NativeExportsNE.NativeExportsSafeHandle handle = NativeExportsNE.AllocateHandle();
                Assert.False(handle.IsClosed);
                Assert.False(handle.IsInvalid);
            }
        }

        [Fact]
        public void ReturnValue_CreatesSafeHandle_DirectConstructorCall()
        {
            using NativeExportsNE.NativeExportsSafeHandle handle = NativeExportsNE.NativeExportsSafeHandle.CreateNewHandle();
            Assert.False(handle.IsClosed);
            Assert.False(handle.IsInvalid);
        }

        [Fact]
        public void ByValue_CorrectlyUnwrapsHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                using NativeExportsNE.NativeExportsSafeHandle handle = NativeExportsNE.AllocateHandle();
                Assert.True(NativeExportsNE.IsHandleAlive(handle));
            }
        }

        [Fact]
        public void ByRefOut_CreatesSafeHandle()
        {
            NativeExportsNE.NativeExportsSafeHandle handle;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.AllocateHandle(out handle);
            }
            Assert.False(handle.IsClosed);
            Assert.False(handle.IsInvalid);
            handle.Dispose();
        }

        [Fact]
        public void ByRefSameValue_UsesSameHandleInstance()
        {
            // SAFETY: To be audited
            unsafe
            {
                using NativeExportsNE.NativeExportsSafeHandle handleToDispose = NativeExportsNE.AllocateHandle();
                NativeExportsNE.NativeExportsSafeHandle handle = handleToDispose;
                NativeExportsNE.ModifyHandle(ref handle, newHandle: false);
                Assert.Same(handleToDispose, handle);
            }
        }

        [Fact]
        public void ByRefDifferentValue_UsesNewHandleInstance()
        {
            // SAFETY: To be audited
            unsafe
            {
                using NativeExportsNE.NativeExportsSafeHandle handleToDispose = NativeExportsNE.AllocateHandle();
                NativeExportsNE.NativeExportsSafeHandle handle = handleToDispose;
                NativeExportsNE.ModifyHandle(ref handle, newHandle: true);
                Assert.NotSame(handleToDispose, handle);
                handle.Dispose();
            }
        }
    }
}
