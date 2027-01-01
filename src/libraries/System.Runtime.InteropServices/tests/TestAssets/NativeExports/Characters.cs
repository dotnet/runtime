// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class Characters
    {
        [UnmanagedCallersOnly(EntryPoint = "ushort_return_as_uint")]
        public static uint ReturnUnicodeAsUInt(ushort input)
        {
            return input;
        }

        [UnmanagedCallersOnly(EntryPoint = "char_return_as_uint")]
        public static uint ReturnUIntAsUInt(uint input)
        {
            return input;
        }

        [UnmanagedCallersOnly(EntryPoint = "char_return_as_refushort")]
        public static unsafe void ReturnUIntAsRefUInt(uint input, ushort* res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = (ushort)input;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "char_reverse_buffer_ref")]
        public static unsafe void ReverseBuffer(ushort *buffer, int len)
        {
            // SAFETY: To be audited
            unsafe
            {
                var span = new Span<ushort>(buffer, len);
                span.Reverse();
            }
        }
    }
}
