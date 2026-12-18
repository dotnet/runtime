// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using System.Diagnostics.CodeAnalysis;

namespace System
{
    public partial class String
    {
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe string FastAllocateString(MethodTable *pMT, nint length);

        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static string FastAllocateString(nint length)
        {
            // SAFETY: To be audited
            unsafe
            {
                return FastAllocateString(TypeHandle.TypeHandleOf<string>().AsMethodTable(), length);
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "String_Intern")]
        private static unsafe partial void Intern(StringHandleOnStack src);

        public static string Intern(string str)
        {
            ArgumentNullException.ThrowIfNull(str);
            // SAFETY: To be audited
            unsafe
            {
                Intern(new StringHandleOnStack(ref str!));
            }
            return str;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "String_IsInterned")]
        private static unsafe partial void IsInterned(StringHandleOnStack src);

        public static string? IsInterned(string str)
        {
            ArgumentNullException.ThrowIfNull(str);
            // SAFETY: To be audited
            unsafe
            {
                IsInterned(new StringHandleOnStack(ref str!));
            }
            return str;
        }

        // Copies the source String (byte buffer) to the destination IntPtr memory allocated with len bytes.
        // Used by ilmarshalers.cpp
        internal static void InternalCopy(string src, IntPtr dest, int len)
        {
            if (len != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    SpanHelpers.Memmove(ref *(byte*)dest, ref src.GetRawStringDataAsUInt8(), (nuint)len);
                }
            }
        }

        internal unsafe int GetBytesFromEncoding(byte* pbNativeBuffer, int cbNativeBuffer, Encoding encoding)
        {
            // encoding == Encoding.UTF8
            fixed (char* pwzChar = &_firstChar)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return encoding.GetBytes(pwzChar, Length, pbNativeBuffer, cbNativeBuffer);
                }
            }
        }
    }
}
