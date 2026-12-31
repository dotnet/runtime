// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class Crypto
    {
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacCreate")]
        internal static unsafe partial SafeHmacCtxHandle HmacCreate(ref byte key, int keyLen, IntPtr md);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacDestroy")]
        internal static unsafe partial void HmacDestroy(IntPtr ctx);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacReset")]
        internal static unsafe partial int HmacReset(SafeHmacCtxHandle ctx);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacUpdate")]
        internal static unsafe partial int HmacUpdate(SafeHmacCtxHandle ctx, ReadOnlySpan<byte> data, int len);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacFinal")]
        internal static unsafe partial int HmacFinal(SafeHmacCtxHandle ctx, ref byte data, ref int len);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacCurrent")]
        internal static unsafe partial int HmacCurrent(SafeHmacCtxHandle ctx, ref byte data, ref int len);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacOneShot")]
        private static unsafe partial int HmacOneShot(IntPtr type, byte* key, int keySize, byte* source, int sourceSize, byte* md, int* mdSize);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_HmacCopy")]
        internal static unsafe partial SafeHmacCtxHandle HmacCopy(SafeHmacCtxHandle ctx);

        internal static int HmacOneShot(IntPtr type, ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination)
        {
            int size = destination.Length;
            const int Success = 1;

            fixed (byte* pKey = key)
            fixed (byte* pSource = source)
            fixed (byte* pDestination = destination)
            {
                int result;
                // SAFETY: To be audited
                unsafe
                {
                    result = HmacOneShot(type, pKey, key.Length, pSource, source.Length, pDestination, &size);
                }

                if (result != Success)
                {
                    Debug.Assert(result == 0);
                    throw CreateOpenSslCryptographicException();
                }
            }

            return size;
        }
    }
}
