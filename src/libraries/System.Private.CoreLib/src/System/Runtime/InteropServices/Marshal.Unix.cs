// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace System.Runtime.InteropServices
{
    public static partial class Marshal
    {
        public static string? PtrToStringAuto(IntPtr ptr, int len)
        {
            return PtrToStringUTF8(ptr, len);
        }

        public static string? PtrToStringAuto(IntPtr ptr)
        {
            return PtrToStringUTF8(ptr);
        }

        public static IntPtr StringToHGlobalAuto(string? s)
        {
            return StringToHGlobalUTF8(s);
        }

        public static IntPtr StringToCoTaskMemAuto(string? s)
        {
            return StringToCoTaskMemUTF8(s);
        }

        private static int GetSystemMaxDBCSCharSize() => 3;

        private static bool IsNullOrWin32Atom(IntPtr ptr) => ptr == IntPtr.Zero;

        internal static unsafe int StringToAnsiString(string s, byte* buffer, int bufferLength, bool bestFit = false, bool throwOnUnmappableChar = false)
        {
            Debug.Assert(bufferLength >= (s.Length + 1) * SystemMaxDBCSCharSize, "Insufficient buffer length passed to StringToAnsiString");

            int convertedBytes;
            // SAFETY: To be audited
            unsafe
            {
                convertedBytes = Encoding.UTF8.GetBytes(s, new Span<byte>(buffer, bufferLength));
                buffer[convertedBytes] = 0;
            }

            return convertedBytes;
        }

        // Returns number of bytes required to convert given string to Ansi string. The return value includes null terminator.
        internal static int GetAnsiStringByteCount(ReadOnlySpan<char> chars)
        {
            int byteLength = Encoding.UTF8.GetByteCount(chars);
            return checked(byteLength + 1);
        }

        // Converts given string to Ansi string. The destination buffer must be large enough to hold the converted value, including null terminator.
        internal static void GetAnsiStringBytes(ReadOnlySpan<char> chars, Span<byte> bytes)
        {
            int actualByteLength = Encoding.UTF8.GetBytes(chars, bytes);
            bytes[actualByteLength] = 0;
        }

        public static IntPtr AllocHGlobal(nint cb)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (nint)NativeMemory.Alloc((nuint)cb);
            }
        }

        public static void FreeHGlobal(IntPtr hglobal)
        {
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Free((void*)(nint)hglobal);
            }
        }

        public static IntPtr ReAllocHGlobal(IntPtr pv, nint cb)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (nint)NativeMemory.Realloc((void*)(nint)pv, (nuint)cb);
            }
        }

        public static IntPtr AllocCoTaskMem(int cb) => AllocHGlobal((nint)(uint)cb);

        public static void FreeCoTaskMem(IntPtr ptr) => FreeHGlobal(ptr);

        public static IntPtr ReAllocCoTaskMem(IntPtr pv, int cb)
        {
            nuint cbNative = (nuint)(uint)cb;
            void* pvNative = (void*)(nint)pv;

            if ((cbNative == 0) && (pvNative != null))
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Sys.Free(pvNative);
                }
                return IntPtr.Zero;
            }

            // SAFETY: To be audited
            unsafe
            {
                return (nint)NativeMemory.Realloc((void*)(nint)pv, cbNative);
            }
        }

        internal static IntPtr AllocBSTR(int length)
        {
            // SysAllocString on Windows aligns the memory block size up
            const nuint WIN32_ALLOC_ALIGN = 15;

            ulong cbNative = 2 * (ulong)(uint)length + (uint)sizeof(IntPtr) + (uint)sizeof(char) + WIN32_ALLOC_ALIGN;

            if (cbNative > uint.MaxValue)
            {
                throw new OutOfMemoryException();
            }

            void* p;
            // SAFETY: To be audited
            unsafe
            {
                p = Interop.Sys.Malloc((nuint)cbNative & ~WIN32_ALLOC_ALIGN);
            }

            if (p == null)
            {
                throw new OutOfMemoryException();
            }

            void* s = (byte*)p + sizeof(nuint);
            // SAFETY: To be audited
            unsafe
            {
                *(((uint*)s) - 1) = (uint)(length * sizeof(char));
                ((char*)s)[length] = '\0';
            }

            return (nint)s;
        }

        internal static IntPtr AllocBSTRByteLen(uint length)
        {
            // SysAllocString on Windows aligns the memory block size up
            const nuint WIN32_ALLOC_ALIGN = 15;

            ulong cbNative = (ulong)(uint)length + (uint)sizeof(IntPtr) + (uint)sizeof(char) + WIN32_ALLOC_ALIGN;

            if (cbNative > uint.MaxValue)
            {
                throw new OutOfMemoryException();
            }

            void* p;
            // SAFETY: To be audited
            unsafe
            {
                p = Interop.Sys.Malloc((nuint)cbNative & ~WIN32_ALLOC_ALIGN);
            }

            if (p == null)
            {
                throw new OutOfMemoryException();
            }

            void* s = (byte*)p + sizeof(nuint);
            // SAFETY: To be audited
            unsafe
            {
                *(((uint*)s) - 1) = (uint)length;

                // NULL-terminate with both a narrow and wide zero.
                *(byte*)((byte*)s + length) = (byte)'\0';
                *(short*)((byte*)s + ((length + 1) & ~1)) = 0;
            }

            return (nint)s;
        }

        public static void FreeBSTR(IntPtr ptr)
        {
            void* ptrNative = (void*)(nint)ptr;

            if (ptrNative != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Sys.Free((byte*)ptr - sizeof(nuint));
                }
            }
        }

#pragma warning disable IDE0060
        internal static Type? GetTypeFromProgID(string progID, string? server, bool throwOnError)
        {
            ArgumentNullException.ThrowIfNull(progID);

            if (throwOnError)
                throw new PlatformNotSupportedException(SR.PlatformNotSupported_ComInterop);

            return null;
        }
#pragma warning restore IDE0060

        /// <summary>
        /// Gets the last system error on the current thread.
        /// </summary>
        /// <returns>The last system error.</returns>
        /// <remarks>
        /// The error is that for the current operating system (for example, errno on Unix, GetLastError on Windows).
        /// </remarks>
        public static int GetLastSystemError()
        {
            return Interop.Sys.GetErrNo();
        }

        /// <summary>
        /// Sets the last system error on the current thread.
        /// </summary>
        /// <param name="error">The error to set.</param>
        /// <remarks>
        /// The error is that for the current operating system (for example, errno on Unix, SetLastError on Windows).
        /// </remarks>
        public static void SetLastSystemError(int error)
        {
            Interop.Sys.SetErrNo(error);
        }

        /// <summary>
        /// Gets the system error message for the supplied error code.
        /// </summary>
        /// <param name="error">The error code.</param>
        /// <returns>The error message associated with <paramref name="error"/>.</returns>
        public static string GetPInvokeErrorMessage(int error)
        {
            return Interop.Sys.StrError(error);
        }
    }
}
