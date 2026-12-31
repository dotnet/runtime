// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SharedTypes.ComInterfaces;
using Xunit;
using Xunit.Sdk;

namespace ComInterfaceGenerator.Tests
{
    public partial class IGetAndSetIntTests
    {

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_get_and_set_int")]
        public static unsafe partial void* NewNativeObject();

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_get_and_set_int")]
        internal static unsafe partial IGetAndSetInt NewNativeObjectWithMarshaller();

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_get_and_set_int")]
        [return:MarshalUsing(typeof(UniqueComInterfaceMarshaller<IGetAndSetInt>))]
        internal static unsafe partial IGetAndSetInt NewNativeObjectWithUniqueMarshaller();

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
            object obj;
            // SAFETY: To be audited
            unsafe
            {
                obj = cw.GetOrCreateObjectForComInstance((nint)ptr, CreateObjectFlags.None);
            }

            var intObj = (IGetAndSetInt)obj;
            Assert.Equal(0, intObj.GetInt());
            intObj.SetInt(2);
            Assert.Equal(2, intObj.GetInt());
        }

        [Fact]
        public void CallRcwFromGeneratedComInterfaceConstructedByMarshaller()
        {
            IGetAndSetInt intObj;
            // SAFETY: To be audited
            unsafe
            {
                intObj = NewNativeObjectWithMarshaller(); // new_native_object
            }

            Assert.Equal(0, intObj.GetInt());
            intObj.SetInt(2);
            Assert.Equal(2, intObj.GetInt());
        }

        [Fact]
        public void CallRcwFromGeneratedComInterfaceConstructedByUniqueMarshaller()
        {
            IGetAndSetInt intObj;
            IGetAndSetInt intObj2;
            // SAFETY: To be audited
            unsafe
            {
                intObj = NewNativeObjectWithUniqueMarshaller(); // new_native_object
                intObj2 = NewNativeObjectWithUniqueMarshaller(); // new_native_object
            }
            Assert.NotSame(intObj, intObj2);

            Assert.Equal(0, intObj.GetInt());
            intObj.SetInt(2);
            Assert.Equal(2, intObj.GetInt());
        }
    }
}
