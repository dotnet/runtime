// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SharedTypes;
using static SharedTypes.BoolStructMarshaller;
using static SharedTypes.StringContainerMarshaller;

namespace NativeExports
{
    public static class CustomMarshalling
    {
        [UnmanagedCallersOnly(EntryPoint = "stringcontainer_deepduplicate")]
        [DNNE.C99DeclCode("struct string_container { char* str1; char* str2; };")]
        public static unsafe void DeepDuplicateStrings(
            [DNNE.C99Type("struct string_container")] StringContainerNative strings,
            [DNNE.C99Type("struct string_container*")] StringContainerNative* pStringsOut)
        {
            // Round trip through the managed view to allocate a new native instance.
            // SAFETY: To be audited
            unsafe
            {
                *pStringsOut = StringContainerMarshaller.In.ConvertToUnmanaged(StringContainerMarshaller.Out.ConvertToManaged(strings));
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "stringcontainer_reverse_strings")]
        public static unsafe void ReverseStrings(
            [DNNE.C99Type("struct string_container*")] StringContainerNative* strings)
        {
            // SAFETY: To be audited
            unsafe
            {
                strings->str1 = (IntPtr)Strings.Reverse((byte*)strings->str1);
                strings->str2 = (IntPtr)Strings.Reverse((byte*)strings->str2);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "get_long_bytes_as_double")]
        public static double GetLongBytesAsDouble(long l)
        {
            // SAFETY: To be audited
            unsafe
            {
                return *(double*)&l;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "get_bytes_as_double_big_endian")]
        public static unsafe double GetBytesAsDoubleBigEndian(byte* b)
        {
            // SAFETY: To be audited
            unsafe
            {
                return BinaryPrimitives.ReadDoubleBigEndian(new ReadOnlySpan<byte>(b, 8));
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_zero")]
        public static unsafe int ReturnZero(int* ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = 0;
            }
            return 0;
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bools")]
        [DNNE.C99DeclCode("struct bool_struct { int8_t b1; int8_t b2; int8_t b3; };")]
        public static unsafe void NegateBools(
            [DNNE.C99Type("struct bool_struct")] BoolStructNative boolStruct,
            [DNNE.C99Type("struct bool_struct*")] BoolStructNative* pBoolStructOut)
        {
            // SAFETY: To be audited
            unsafe
            {
                *pBoolStructOut = new BoolStructNative
                {
                    b1 = (byte)(boolStruct.b1 != 0 ? 0 : 1),
                    b2 = (byte)(boolStruct.b2 != 0 ? 0 : 1),
                    b3 = (byte)(boolStruct.b3 != 0 ? 0 : 1),
                };
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "and_bools_ref")]
        public static unsafe byte AndBoolsRef(
            [DNNE.C99Type("struct bool_struct*")] BoolStructNative* boolStruct)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (byte)(boolStruct->b1 != 0 && boolStruct->b2 != 0 && boolStruct->b3 != 0 ? 1 : 0);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "double_int_ref")]
        public static unsafe int* DoubleIntRef(int* pInt)
        {
            // SAFETY: To be audited
            unsafe
            {
                *pInt *= 2;
            }
            int* retVal = (int*)Marshal.AllocCoTaskMem(sizeof(int));
            // SAFETY: To be audited
            unsafe
            {
                *retVal = *pInt;
            }
            return retVal;
        }
    }
}
