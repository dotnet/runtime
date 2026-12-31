// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class Strings
    {
        [UnmanagedCallersOnly(EntryPoint = "return_length_ushort")]
        public static unsafe int ReturnLengthUShort(ushort* input)
        {
            if (input == null)
                return -1;

            // SAFETY: To be audited
            unsafe
            {
                return GetLength(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_length_byte")]
        public static unsafe int ReturnLengthByte(byte* input)
        {
            if (input == null)
                return -1;

            // SAFETY: To be audited
            unsafe
            {
                return GetLength(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_length_bstr")]
        public static unsafe int ReturnLengthBStr(byte* input)
        {
            if (input == null)
                return -1;

            // SAFETY: To be audited
            unsafe
            {
                return GetLengthBStr(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_return_ushort")]
        public static unsafe ushort* ReverseReturnUShort(ushort* input)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Reverse(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_return_byte")]
        public static unsafe byte* ReverseReturnByte(byte* input)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Reverse(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_return_bstr")]
        public static unsafe byte* ReverseReturnBStr(byte* input)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReverseBStr(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_out_ushort")]
        public static unsafe void ReverseReturnAsOutUShort(ushort* input, ushort** ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = Reverse(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_out_byte")]
        public static unsafe void ReverseReturnAsOutByte(byte* input, byte** ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = Reverse(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_out_bstr")]
        public static unsafe void ReverseReturnAsOutBStr(byte* input, byte** ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = ReverseBStr(input);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_inplace_ref_ushort")]
        public static unsafe void ReverseInPlaceUShort(ushort** refInput)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*refInput == null)
                    return;

                int len = GetLength(*refInput);
                var span = new Span<ushort>(*refInput, len);
                span.Reverse();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_inplace_ref_byte")]
        public static unsafe void ReverseInPlaceByte(byte** refInput)
        {
            // SAFETY: To be audited
            unsafe
            {
                int len = GetLength(*refInput);
                var span = new Span<byte>(*refInput, len);
                span.Reverse();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_inplace_ref_bstr")]
        public static unsafe void ReverseInPlaceBStr(byte** refInput)
        {
            // SAFETY: To be audited
            unsafe
            {
                int len = GetLengthBStr(*refInput);

                // Testing of BSTRs is done under the assumption the
                // test character input size is 16 bit.
                var span = new Span<ushort>(*refInput, len);
                span.Reverse();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_replace_ref_ushort")]
        public static unsafe void ReverseReplaceRefUShort(ushort** s)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*s == null)
                    return;

                ushort* ret = Reverse(*s);
                Marshal.FreeCoTaskMem((IntPtr)(*s));
                *s = ret;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_replace_ref_byte")]
        public static unsafe void ReverseReplaceRefByte(byte** s)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*s == null)
                    return;

                byte* ret = Reverse(*s);
                Marshal.FreeCoTaskMem((IntPtr)(*s));
                *s = ret;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_replace_ref_bstr")]
        public static unsafe void ReverseReplaceRefBStr(byte** s)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*s == null)
                    return;

                byte* ret = ReverseBStr(*s);
                Marshal.FreeBSTR((IntPtr)(*s));
                *s = ret;
            }
        }

        internal static unsafe ushort* Reverse(ushort *s)
        {
            if (s == null)
                return null;

            int len;
            // SAFETY: To be audited
            unsafe
            {
                len = GetLength(s);
            }
            ushort* ret = (ushort*)Marshal.AllocCoTaskMem((len + 1) * sizeof(ushort));
            // SAFETY: To be audited
            unsafe
            {
                var span = new Span<ushort>(ret, len);

                new Span<ushort>(s, len).CopyTo(span);
                span.Reverse();
                ret[len] = 0;
            }
            return ret;
        }

        internal static unsafe byte* Reverse(byte* s)
        {
            if (s == null)
                return null;

            int len;
            // SAFETY: To be audited
            unsafe
            {
                len = GetLength(s);
            }
            byte* ret = (byte*)Marshal.AllocCoTaskMem((len + 1) * sizeof(byte));
            // SAFETY: To be audited
            unsafe
            {
                var span = new Span<byte>(ret, len);

                new Span<byte>(s, len).CopyTo(span);
                span.Reverse();
                ret[len] = 0;
            }
            return ret;
        }

        internal static unsafe byte* ReverseBStr(byte* s)
        {
            if (s == null)
                return null;

            char[] arr;
            // SAFETY: To be audited
            unsafe
            {
                arr = Marshal.PtrToStringBSTR((IntPtr)s).ToCharArray();
            }
            Array.Reverse(arr);
            var revStr = new string(arr);
            return (byte*)Marshal.StringToBSTR(revStr);
        }

        private static unsafe int GetLength(ushort* input)
        {
            if (input == null)
                return 0;

            int len = 0;
            // SAFETY: To be audited
            unsafe
            {
                while (*input != 0)
                {
                    input++;
                    len++;
                }
            }

            return len;
        }

        private static unsafe int GetLength(byte* input)
        {
            if (input == null)
                return 0;

            int len = 0;
            // SAFETY: To be audited
            unsafe
            {
                while (*input != 0)
                {
                    input++;
                    len++;
                }
            }

            return len;
        }

        private static unsafe int GetLengthBStr(byte* input)
        {
            if (input == null)
                return 0;

            // SAFETY: To be audited
            unsafe
            {
                return Marshal.PtrToStringBSTR((IntPtr)input).Length;
            }
        }
    }
}
