// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SharedTypes.ComInterfaces;
using Xunit;

namespace ComInterfaceGenerator.Tests
{
    public partial class StringMarshallingTests
    {
        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_utf8_marshalling")]
        public static unsafe partial void* NewIUtf8Marshalling();

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_utf16_marshalling")]
        public static unsafe partial void* NewIUtf16Marshalling();

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "new_string_marshalling_override")]
        public static unsafe partial void* NewStringMarshallingOverride();

        [GeneratedComClass]
        internal partial class Utf8MarshalledClass : IUTF8Marshalling
        {
            string _data = "Hello, World!";

            public string GetString() => _data;
            public void SetString(string value) => _data = value;
        }

        [GeneratedComClass]
        internal partial class Utf16MarshalledClass : IUTF16Marshalling
        {
            string _data = "Hello, World!";

            public string GetString() => _data;
            public void SetString(string value) => _data = value;
        }

        [GeneratedComClass]
        internal partial class CustomUtf16MarshalledClass : ICustomStringMarshallingUtf16
        {
            string _data = "Hello, World!";

            public string GetString() => _data;
            public void SetString(string value) => _data = value;
        }

        [Fact]
        public void ValidateStringMarshallingRCW()
        {
            var cw = new StrategyBasedComWrappers();
            IUTF8Marshalling obj8;
            // SAFETY: To be audited
            unsafe
            {
                var utf8 = NewIUtf8Marshalling();
                obj8 = (IUTF8Marshalling)cw.GetOrCreateObjectForComInstance((nint)utf8, CreateObjectFlags.None);
            }
            string value = obj8.GetString();
            Assert.Equal("Hello, World!", value);
            obj8.SetString("TestString");
            value = obj8.GetString();
            Assert.Equal("TestString", value);

            ICustomStringMarshallingUtf16 objCustom;
            // SAFETY: To be audited
            unsafe
            {
                var utf16 = NewIUtf16Marshalling();
                IUTF16Marshalling obj16 = (IUTF16Marshalling)cw.GetOrCreateObjectForComInstance((nint)utf16, CreateObjectFlags.None);
                Assert.Equal("Hello, World!", obj16.GetString());
                obj16.SetString("TestString");
                Assert.Equal("TestString", obj16.GetString());

                var utf16custom = NewIUtf16Marshalling();
                objCustom = (ICustomStringMarshallingUtf16)cw.GetOrCreateObjectForComInstance((nint)utf16custom, CreateObjectFlags.None);
            }
            Assert.Equal("Hello, World!", objCustom.GetString());
            objCustom.SetString("TestString");
            Assert.Equal("TestString", objCustom.GetString());
        }

        [Fact]
        public void RcwToCcw()
        {
            var cw = new StrategyBasedComWrappers();

            var utf8 = new Utf8MarshalledClass();
            var utf8ComInstance = cw.GetOrCreateComInterfaceForObject(utf8, CreateComInterfaceFlags.None);
            IUTF8Marshalling utf8ComObject;
            // SAFETY: To be audited
            unsafe
            {
                utf8ComObject = (IUTF8Marshalling)cw.GetOrCreateObjectForComInstance(utf8ComInstance, CreateObjectFlags.None);
            }
            Assert.Equal(utf8.GetString(), utf8ComObject.GetString());
            utf8.SetString("Set from CLR object");
            Assert.Equal(utf8.GetString(), utf8ComObject.GetString());
            utf8ComObject.SetString("Set from COM object");
            Assert.Equal(utf8.GetString(), utf8ComObject.GetString());

            var utf16 = new Utf16MarshalledClass();
            var utf16ComInstance = cw.GetOrCreateComInterfaceForObject(utf16, CreateComInterfaceFlags.None);
            IUTF16Marshalling utf16ComObject;
            // SAFETY: To be audited
            unsafe
            {
                utf16ComObject = (IUTF16Marshalling)cw.GetOrCreateObjectForComInstance(utf16ComInstance, CreateObjectFlags.None);
            }
            Assert.Equal(utf16.GetString(), utf16ComObject.GetString());
            utf16.SetString("Set from CLR object");
            Assert.Equal(utf16.GetString(), utf16ComObject.GetString());
            utf16ComObject.SetString("Set from COM object");
            Assert.Equal(utf16.GetString(), utf16ComObject.GetString());

            var customUtf16 = new CustomUtf16MarshalledClass();
            var customUtf16ComInstance = cw.GetOrCreateComInterfaceForObject(customUtf16, CreateComInterfaceFlags.None);
            ICustomStringMarshallingUtf16 customUtf16ComObject;
            // SAFETY: To be audited
            unsafe
            {
                customUtf16ComObject = (ICustomStringMarshallingUtf16)cw.GetOrCreateObjectForComInstance(customUtf16ComInstance, CreateObjectFlags.None);
            }
            Assert.Equal(customUtf16.GetString(), customUtf16ComObject.GetString());
            customUtf16.SetString("Set from CLR object");
            Assert.Equal(customUtf16.GetString(), customUtf16ComObject.GetString());
            customUtf16ComObject.SetString("Set from COM object");
            Assert.Equal(customUtf16.GetString(), customUtf16ComObject.GetString());
        }

        [Fact]
        public void MarshalAsAndMarshalUsingOverrideStringMarshalling()
        {
            void* ptr;
            // SAFETY: To be audited
            unsafe
            {
                ptr = NewStringMarshallingOverride();
            }
            var cw = new StrategyBasedComWrappers();
            object obj;
            // SAFETY: To be audited
            unsafe
            {
                obj = cw.GetOrCreateObjectForComInstance((nint)ptr, CreateObjectFlags.None);
            }
            var stringMarshallingOverride = (IStringMarshallingOverride)obj;
            Assert.Equal("Your string: MyUtf8String", stringMarshallingOverride.StringMarshallingUtf8("MyUtf8String"));
            Assert.Equal("Your string: MyLPWStrString", stringMarshallingOverride.MarshalAsLPWString("MyLPWStrString"));
            Assert.Equal("Your string: MyUtf16String", stringMarshallingOverride.MarshalUsingUtf16("MyUtf16String"));

            // Make sure the shadowing methods generated for the derived interface also follow the rules
            var stringMarshallingOverrideDerived = (IStringMarshallingOverrideDerived)obj;
            Assert.Equal("Your string: MyUtf8String", stringMarshallingOverrideDerived.StringMarshallingUtf8("MyUtf8String"));
            Assert.Equal("Your string: MyLPWStrString", stringMarshallingOverrideDerived.MarshalAsLPWString("MyLPWStrString"));
            Assert.Equal("Your string: MyUtf16String", stringMarshallingOverrideDerived.MarshalUsingUtf16("MyUtf16String"));
            Assert.Equal("Your string 2: MyUtf8String", stringMarshallingOverrideDerived.StringMarshallingUtf8_2("MyUtf8String"));
            Assert.Equal("Your string 2: MyLPWStrString", stringMarshallingOverrideDerived.MarshalAsLPWString_2("MyLPWStrString"));
            Assert.Equal("Your string 2: MyUtf16String", stringMarshallingOverrideDerived.MarshalUsingUtf16_2("MyUtf16String"));
        }
    }
}
