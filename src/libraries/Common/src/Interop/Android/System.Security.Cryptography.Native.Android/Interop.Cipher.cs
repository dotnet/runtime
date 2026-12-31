// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class Crypto
    {
        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherCreate")]
        internal static unsafe partial SafeEvpCipherCtxHandle EvpCipherCreate(
            IntPtr cipher,
            ref byte key,
            int keyLength,
            ref byte iv,
            int enc);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherCreatePartial")]
        internal static unsafe partial SafeEvpCipherCtxHandle EvpCipherCreatePartial(
            IntPtr cipher);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherSetKeyAndIV")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool EvpCipherSetKeyAndIV(
            SafeEvpCipherCtxHandle ctx,
            ref byte key,
            ref byte iv,
            EvpCipherDirection direction);

        internal static void EvpCipherSetKeyAndIV(
            SafeEvpCipherCtxHandle ctx,
            ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> iv,
            EvpCipherDirection direction)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!EvpCipherSetKeyAndIV(
                    ctx,
                    ref MemoryMarshal.GetReference(key),
                    ref MemoryMarshal.GetReference(iv),
                    direction))
                {
                    throw new CryptographicException();
                }
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherSetNonceLength")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool AndroidCryptoNative_CipherSetNonceLength(
            SafeEvpCipherCtxHandle ctx, int nonceLength);

        internal static void CipherSetNonceLength(SafeEvpCipherCtxHandle ctx, int nonceLength)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!AndroidCryptoNative_CipherSetNonceLength(ctx, nonceLength))
                {
                    throw new CryptographicException();
                }
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherDestroy")]
        internal static unsafe partial void EvpCipherDestroy(IntPtr ctx);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherReset")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool EvpCipherReset(SafeEvpCipherCtxHandle ctx, byte* pIv, int cIv);

        internal static bool EvpCipherReset(SafeEvpCipherCtxHandle ctx, ReadOnlySpan<byte> iv)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* pIv = &MemoryMarshal.GetReference(iv))
                {
                    return EvpCipherReset(ctx, pIv, iv.Length);
                }
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherCtxSetPadding")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvpCipherCtxSetPadding(SafeEvpCipherCtxHandle x, int padding);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherUpdate")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool EvpCipherUpdate(
            SafeEvpCipherCtxHandle ctx,
            ref byte @out,
            out int outl,
            ref byte @in,
            int inl);

        internal static bool EvpCipherUpdate(
            SafeEvpCipherCtxHandle ctx,
            Span<byte> output,
            out int bytesWritten,
            ReadOnlySpan<byte> input)
        {
            // SAFETY: To be audited
            unsafe
            {
                return EvpCipherUpdate(
                    ctx,
                    ref MemoryMarshal.GetReference(output),
                    out bytesWritten,
                    ref MemoryMarshal.GetReference(input),
                    input.Length);
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherUpdateAAD")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool CipherUpdateAAD(
            SafeEvpCipherCtxHandle ctx,
            ref byte @in,
            int inl);

        internal static void CipherUpdateAAD(
            SafeEvpCipherCtxHandle ctx,
            ReadOnlySpan<byte> input)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!CipherUpdateAAD(
                    ctx,
                    ref MemoryMarshal.GetReference(input),
                    input.Length))
                {
                    throw new CryptographicException();
                }
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherFinalEx")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool EvpCipherFinalEx(
            SafeEvpCipherCtxHandle ctx,
            ref byte outm,
            out int outl);

        internal static bool EvpCipherFinalEx(
            SafeEvpCipherCtxHandle ctx,
            Span<byte> output,
            out int bytesWritten)
        {
            // SAFETY: To be audited
            unsafe
            {
                return EvpCipherFinalEx(ctx, ref MemoryMarshal.GetReference(output), out bytesWritten);
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_AeadCipherFinalEx")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool EvpAeadCipherFinalEx(
            SafeEvpCipherCtxHandle ctx,
            byte* outm,
            out int outl,
            [MarshalAs(UnmanagedType.Bool)] out bool authTagMismatch);

        internal static bool EvpAeadCipherFinalEx(
            SafeEvpCipherCtxHandle ctx,
            Span<byte> output,
            out int bytesWritten,
            out bool authTagMismatch)
        {
            fixed (byte* pOutput = output)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return EvpAeadCipherFinalEx(ctx, pOutput, out bytesWritten, out authTagMismatch);
                }
            }
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherSetTagLength")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool CipherSetTagLength(
            SafeEvpCipherCtxHandle ctx,
            int tagLength);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_CipherIsSupported")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool CipherIsSupported(IntPtr cipher);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Ecb")]
        internal static unsafe partial IntPtr EvpAes128Ecb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Cbc")]
        internal static unsafe partial IntPtr EvpAes128Cbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Gcm")]
        internal static unsafe partial IntPtr EvpAes128Gcm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Cfb8")]
        internal static unsafe partial IntPtr EvpAes128Cfb8();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Cfb128")]
        internal static unsafe partial IntPtr EvpAes128Cfb128();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes128Ccm")]
        internal static unsafe partial IntPtr EvpAes128Ccm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Ecb")]
        internal static unsafe partial IntPtr EvpAes192Ecb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Cbc")]
        internal static unsafe partial IntPtr EvpAes192Cbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Gcm")]
        internal static unsafe partial IntPtr EvpAes192Gcm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Cfb8")]
        internal static unsafe partial IntPtr EvpAes192Cfb8();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Cfb128")]
        internal static unsafe partial IntPtr EvpAes192Cfb128();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes192Ccm")]
        internal static unsafe partial IntPtr EvpAes192Ccm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Ecb")]
        internal static unsafe partial IntPtr EvpAes256Ecb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Cbc")]
        internal static unsafe partial IntPtr EvpAes256Cbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Gcm")]
        internal static unsafe partial IntPtr EvpAes256Gcm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Cfb128")]
        internal static unsafe partial IntPtr EvpAes256Cfb128();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Cfb8")]
        internal static unsafe partial IntPtr EvpAes256Cfb8();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Aes256Ccm")]
        internal static unsafe partial IntPtr EvpAes256Ccm();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_DesCbc")]
        internal static unsafe partial IntPtr EvpDesCbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_DesEcb")]
        internal static unsafe partial IntPtr EvpDesEcb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_DesCfb8")]
        internal static unsafe partial IntPtr EvpDesCfb8();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Des3Cbc")]
        internal static unsafe partial IntPtr EvpDes3Cbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Des3Ecb")]
        internal static unsafe partial IntPtr EvpDes3Ecb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Des3Cfb8")]
        internal static unsafe partial IntPtr EvpDes3Cfb8();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_Des3Cfb64")]
        internal static unsafe partial IntPtr EvpDes3Cfb64();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_RC2Cbc")]
        internal static unsafe partial IntPtr EvpRC2Cbc();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_RC2Ecb")]
        internal static unsafe partial IntPtr EvpRC2Ecb();

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_ChaCha20Poly1305")]
        internal static unsafe partial IntPtr EvpChaCha20Poly1305();

        internal enum EvpCipherDirection : int
        {
            NoChange = -1,
            Decrypt = 0,
            Encrypt = 1,
        }
    }
}
