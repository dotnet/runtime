// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32.SafeHandles;

namespace System.Security.Cryptography
{
    public sealed partial class AesCcm
    {
        private FixedMemoryKeyBox _keyBox;

        public static bool IsSupported { get; } = Interop.OpenSslNoInit.OpenSslIsAvailable;

        [MemberNotNull(nameof(_keyBox))]
        private void ImportKey(ReadOnlySpan<byte> key)
        {
            // OpenSSL does not allow setting nonce length after setting the key
            // we need to store it as bytes instead
            // We should only be calling this in the constructor, so there shouldn't be a previous key.
            Debug.Assert(_keyBox is null);
            _keyBox = new FixedMemoryKeyBox(key);
        }

        private void EncryptCore(
            ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> plaintext,
            Span<byte> ciphertext,
            Span<byte> tag,
            ReadOnlySpan<byte> associatedData = default)
        {
            bool acquired = false;

            try
            {
                _keyBox.DangerousAddRef(ref acquired);
                ReadOnlySpan<byte> key = _keyBox.DangerousKeySpan;

                // SAFETY: To be audited
                unsafe
                {
                    using (SafeEvpCipherCtxHandle ctx = Interop.Crypto.EvpCipherCreatePartial(GetCipher(key.Length * 8)))
                    {
                        Interop.Crypto.CheckValidOpenSslHandle(ctx);

                        // We need to set mode to encryption before setting the tag and nonce length
                        // otherwise older versions of OpenSSL (i.e. 1.0.1f which can be found on Ubuntu 14.04) will fail
                        Interop.Crypto.EvpCipherSetKeyAndIV(ctx, ReadOnlySpan<byte>.Empty, ReadOnlySpan<byte>.Empty, Interop.Crypto.EvpCipherDirection.Encrypt);
                        Interop.Crypto.EvpCipherSetCcmTagLength(ctx, tag.Length);
                        Interop.Crypto.EvpCipherSetCcmNonceLength(ctx, nonce.Length);
                        Interop.Crypto.EvpCipherSetKeyAndIV(ctx, key, nonce, Interop.Crypto.EvpCipherDirection.NoChange);

                        if (associatedData.Length != 0)
                        {
                            // length needs to be known ahead of time in CCM mode
                            Interop.Crypto.EvpCipherSetInputLength(ctx, plaintext.Length);

                            if (!Interop.Crypto.EvpCipherUpdate(ctx, Span<byte>.Empty, out _, associatedData))
                            {
                                throw Interop.Crypto.CreateOpenSslCryptographicException();
                            }
                        }

                        if (!Interop.Crypto.EvpCipherUpdate(ctx, ciphertext, out int ciphertextBytesWritten, plaintext))
                        {
                            throw Interop.Crypto.CreateOpenSslCryptographicException();
                        }

                        if (!Interop.Crypto.EvpCipherFinalEx(
                            ctx,
                            ciphertext.Slice(ciphertextBytesWritten),
                            out int bytesWritten))
                        {
                            throw Interop.Crypto.CreateOpenSslCryptographicException();
                        }

                        ciphertextBytesWritten += bytesWritten;

                        if (ciphertextBytesWritten != ciphertext.Length)
                        {
                            Debug.Fail($"CCM encrypt wrote {ciphertextBytesWritten} of {ciphertext.Length} bytes.");
                            throw new CryptographicException();
                        }

                        Interop.Crypto.EvpCipherGetCcmTag(ctx, tag);
                    }
                }
            }
            finally
            {
                if (acquired)
                {
                    _keyBox.DangerousRelease();
                }
            }
        }

        private void DecryptCore(
            ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> ciphertext,
            ReadOnlySpan<byte> tag,
            Span<byte> plaintext,
            ReadOnlySpan<byte> associatedData)
        {
            bool acquired = false;

            try
            {
                _keyBox.DangerousAddRef(ref acquired);
                ReadOnlySpan<byte> key = _keyBox.DangerousKeySpan;

                // SAFETY: To be audited
                unsafe
                {
                    using (SafeEvpCipherCtxHandle ctx = Interop.Crypto.EvpCipherCreatePartial(GetCipher(key.Length * 8)))
                    {
                        Interop.Crypto.CheckValidOpenSslHandle(ctx);
                        Interop.Crypto.EvpCipherSetCcmNonceLength(ctx, nonce.Length);
                        Interop.Crypto.EvpCipherSetCcmTag(ctx, tag);

                        Interop.Crypto.EvpCipherSetKeyAndIV(ctx, key, nonce, Interop.Crypto.EvpCipherDirection.Decrypt);

                        if (associatedData.Length != 0)
                        {
                            // length needs to be known ahead of time in CCM mode
                            Interop.Crypto.EvpCipherSetInputLength(ctx, ciphertext.Length);

                            if (!Interop.Crypto.EvpCipherUpdate(ctx, Span<byte>.Empty, out _, associatedData))
                            {
                                throw Interop.Crypto.CreateOpenSslCryptographicException();
                            }
                        }

                        if (!Interop.Crypto.EvpCipherUpdate(ctx, plaintext, out int plaintextBytesWritten, ciphertext))
                        {
                            plaintext.Clear();
                            throw new AuthenticationTagMismatchException();
                        }

                        if (plaintextBytesWritten != plaintext.Length)
                        {
                            Debug.Fail($"CCM decrypt wrote {plaintextBytesWritten} of {plaintext.Length} bytes.");
                            throw new CryptographicException();
                        }

                        // The OpenSSL documentation says not to call EvpCipherFinalEx for CCM decryption, and calling it will report failure.
                        // https://wiki.openssl.org/index.php/EVP_Authenticated_Encryption_and_Decryption#Authenticated_Decryption_using_CCM_mode
                    }
                }
            }
            finally
            {
                if (acquired)
                {
                    _keyBox.DangerousRelease();
                }
            }
        }

        private static IntPtr GetCipher(int keySizeInBits)
        {
            switch (keySizeInBits)
            {
                case 128: return /* SAFETY: To be audited */ unsafe(Interop.Crypto.EvpAes128Ccm());
                case 192: return /* SAFETY: To be audited */ unsafe(Interop.Crypto.EvpAes192Ccm());
                case 256: return /* SAFETY: To be audited */ unsafe(Interop.Crypto.EvpAes256Ccm());
                default:
                    Debug.Fail("Key size should already be validated");
                    return IntPtr.Zero;
            }
        }

        public void Dispose() => _keyBox.Dispose();
    }
}
