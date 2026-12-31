// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SharedTypes.ComInterfaces;
using Xunit;

namespace ComInterfaceGenerator.Tests
{
    public partial class PreserveSigTests
    {
        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "create_point_provider")]
        public static unsafe partial void* NewNativeObject();

        [Fact]
        public void CallRcwFromGeneratedComInterface()
        {
            void* ptr;
            // SAFETY: To be audited
            unsafe
            {
                ptr = NewNativeObject(); // new_native_object
            }
            var cw = new StrategyBasedComWrappers();
            IPointProvider obj;
            // SAFETY: To be audited
            unsafe
            {
                obj = (IPointProvider)cw.GetOrCreateObjectForComInstance((nint)ptr, CreateObjectFlags.None);
            }

            var expected = new Point(42, 63);

            var hr = obj.SetPoint(expected);

            Assert.Equal(0, hr.Value);

            Assert.Equal(expected, obj.GetPoint());
        }
    }
}
