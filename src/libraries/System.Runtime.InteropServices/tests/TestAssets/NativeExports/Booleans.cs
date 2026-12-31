// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class Booleans
    {
        [UnmanagedCallersOnly(EntryPoint = "bytebool_return_as_uint")]
        public static uint ReturnByteAsUInt(byte input)
        {
            return input;
        }

        [UnmanagedCallersOnly(EntryPoint = "variantbool_return_as_uint")]
        public static uint ReturnUShortAsUInt(ushort input)
        {
            return input;
        }

        [UnmanagedCallersOnly(EntryPoint = "winbool_return_as_uint")]
        public static uint ReturnUIntAsUInt(uint input)
        {
            return input;
        }

        [UnmanagedCallersOnly(EntryPoint = "uint_return_as_refbool")]
        public static unsafe void ReturnUIntAsRefByte(uint input, byte* res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = (byte)input;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "uint_return_as_refvariantbool")]
        public static unsafe void ReturnUIntAsRefUShort(uint input, ushort* res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = (ushort)input;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "uint_return_as_refwinbool")]
        public static unsafe void ReturnUIntAsRefUInt(uint input, uint* res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = input;
            }
        }
    }
}
