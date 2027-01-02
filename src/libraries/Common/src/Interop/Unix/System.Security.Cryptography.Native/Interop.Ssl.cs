// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class Ssl
    {
        internal const int SSL_TLSEXT_ERR_OK = 0;
        internal const int OPENSSL_NPN_NEGOTIATED = 1;
        internal const int SSL_TLSEXT_ERR_ALERT_FATAL = 2;
        internal const int SSL_TLSEXT_ERR_NOACK = 3;

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslV2_3Method")]
        internal static unsafe partial IntPtr SslV2_3Method();

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslCreate")]
        internal static unsafe partial SafeSslHandle SslCreate(SafeSslContextHandle ctx);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetError")]
        internal static unsafe partial SslErrorCode SslGetError(SafeSslHandle ssl, int ret);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetQuietShutdown")]
        internal static unsafe partial void SslSetQuietShutdown(SafeSslHandle ssl, int mode);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslDestroy")]
        internal static unsafe partial void SslDestroy(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetConnectState")]
        internal static unsafe partial void SslSetConnectState(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetAcceptState")]
        internal static unsafe partial void SslSetAcceptState(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetAlpnProtos")]
        internal static unsafe partial int SslSetAlpnProtos(SafeSslHandle ssl, byte* protos, int len);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetVersion")]
        internal static unsafe partial IntPtr SslGetVersion(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetVersion")]
        internal static unsafe partial byte* SslGetVersion(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetTlsExtHostName", StringMarshalling = StringMarshalling.Utf8)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool SslSetTlsExtHostName(SafeSslHandle ssl, string host);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetServerName")]
        internal static unsafe partial byte* SslGetServerName(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetSession")]
        internal static unsafe partial int SslSetSession(SafeSslHandle ssl, IntPtr session);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGet0AlpnSelected")]
        internal static unsafe partial void SslGetAlpnSelected(SafeSslHandle ssl, out IntPtr protocol, out int len);

        internal static ReadOnlySpan<byte> SslGetAlpnSelected(SafeSslHandle ssl)
        {
            IntPtr protocol;
            int len;
            // SAFETY: To be audited
            unsafe
            {
                SslGetAlpnSelected(ssl, out protocol, out len);

                if (len == 0)
                    return ReadOnlySpan<byte>.Empty;

                return new ReadOnlySpan<byte>((void*)protocol, len);
            }
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslWrite", SetLastError = true)]
        internal static unsafe partial int SslWrite(SafeSslHandle ssl, ref byte buf, int num, out SslErrorCode error);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslRead", SetLastError = true)]
        internal static unsafe partial int SslRead(SafeSslHandle ssl, ref byte buf, int num, out SslErrorCode error);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetDefaultSignatureAlgorithms")]
        private static unsafe partial int GetDefaultSignatureAlgorithms(Span<ushort> algorithms, ref int algorithmCount);

        internal static ushort[] GetDefaultSignatureAlgorithms()
        {
            // 256 algorithms should be more than enough for any use case.
            Span<ushort> algorithms = stackalloc ushort[256];
            int algorithmCount = algorithms.Length;
            int res;
            // SAFETY: To be audited
            unsafe
            {
                res = GetDefaultSignatureAlgorithms(algorithms, ref algorithmCount);
            }

            if (res != 0 || algorithmCount > algorithms.Length)
            {
                throw Interop.OpenSsl.CreateSslException(SR.net_ssl_get_default_sigalgs_failed);
            }

            return algorithms.Slice(0, algorithmCount).ToArray();
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslRenegotiate")]
        internal static unsafe partial int SslRenegotiate(SafeSslHandle ssl, out SslErrorCode error);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_IsSslRenegotiatePending")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool IsSslRenegotiatePending(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslShutdown")]
        internal static unsafe partial int SslShutdown(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslShutdown")]
        internal static unsafe partial int SslShutdown(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetBio")]
        internal static unsafe partial void SslSetBio(SafeSslHandle ssl, SafeBioHandle rbio, SafeBioHandle wbio);

        // The OpenSSL shims below report errors via out params + the OpenSSL error
        // queue (SSL_get_error / ERR_get_error); they do not set errno. SetLastError is
        // omitted so we don't pay the marshaller cost of capturing a value no caller reads.
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetFd")]
        internal static unsafe partial int SslSetFd(SafeSslHandle ssl, SafeSocketHandle socket);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetAcceptMovingWriteBuffer")]
        internal static unsafe partial void SslSetAcceptMovingWriteBuffer(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslDoHandshake", SetLastError = true)]
        internal static unsafe partial int SslDoHandshake(SafeSslHandle ssl, out SslErrorCode error, [MarshalAs(UnmanagedType.Bool)] bool processPeer);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslHandshake", SetLastError = true)]
        internal static unsafe partial int SslHandshake(
            SafeSslHandle ssl,
            byte* inputPtr,
            int inputLen,
            out int consumed,
            byte* outputPtr,
            int outputCap,
            out int outputWritten,
            out int outputPending,
            out SslErrorCode errorCode);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslEncrypt", SetLastError = true)]
        internal static unsafe partial int SslEncrypt(
            SafeSslHandle ssl,
            byte* plaintextPtr,
            int plaintextLen,
            byte* outputPtr,
            int outputCap,
            out int outputWritten,
            out int outputPending,
            out SslErrorCode errorCode);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslDecrypt", SetLastError = true)]
        internal static unsafe partial int SslDecrypt(
            SafeSslHandle ssl,
            byte* inputPtr,
            int inputLen,
            out int consumed,
            byte* outputPtr,
            int outputCap,
            out int leftoverOffset,
            out int leftoverLength,
            out SslErrorCode errorCode);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_IsSslStateOK")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool IsSslStateOK(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioWrite")]
        internal static unsafe partial int BioWrite(SafeBioHandle b, ref byte data, int len);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioNewManagedSpan")]
        internal static unsafe partial SafeBioHandle BioNewManagedSpan();

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioNewSocketReplay")]
        private static unsafe partial SafeBioHandle BioNewSocketReplay(IntPtr fd, byte* prefix, int prefixLen);

        internal static SafeBioHandle BioNewSocketReplay(SafeSocketHandle socket, ReadOnlySpan<byte> prefix)
        {
            fixed (byte* pPrefix = prefix)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return BioNewSocketReplay(socket.DangerousGetHandle(), pPrefix, prefix.Length);
                }
            }
        }

        // Reads directly from the BIO's bound fd into its internal peek buffer until a
        // full TLS record is present. Returns:
        //   1  = have full frame; framePtr / frameLen point into the BIO's buffer.
        //   0  = need more data (fd would block); caller polls SelectRead and retries.
        //  -1  = error (EOF, oversized record, or recv failure).
        //
        // The returned pointer is valid until the BIO is destroyed or SocketReplayBioRead
        // starts consuming the buffer (i.e. once SSL_do_handshake runs against this BIO).
        // Callers must span-wrap and parse before creating the SSL* that owns the BIO.
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioPeekTlsFrame")]
        internal static unsafe partial int BioPeekTlsFrame(SafeBioHandle bio, out byte* framePtr, out int frameLen);

        // Returns the socket-replay BIO's retained peek buffer (bytes captured by
        // BioPeekTlsFrame). Valid until the BIO is destroyed, even after OpenSSL has
        // drained it during handshake.
        //   1  = prefix present; prefixPtr / prefixLen wrap the internal buffer.
        //   0  = BIO has no captured prefix.
        //  -1  = error (invalid args).
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioGetReplayPrefix")]
        internal static unsafe partial int BioGetReplayPrefix(SafeBioHandle bio, out byte* prefixPtr, out int prefixLen);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioGetWriteResult")]
        internal static unsafe partial void BioGetWriteResult(SafeBioHandle bio, out int writtenToWindow, out int spillLen);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioDrainSpill")]
        internal static unsafe partial int BioDrainSpill(SafeBioHandle bio, byte* dst, int dstLen);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetPeerCertificate")]
        internal static unsafe partial IntPtr SslGetPeerCertificate(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslUpdateOcspStaple")]
        internal static unsafe partial void SslUpdateOcspStaple(SafeSslHandle ssl, IntPtr cert);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetCertificate")]
        internal static unsafe partial IntPtr SslGetCertificate(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetCertificate")]
        internal static unsafe partial IntPtr SslGetCertificate(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetPeerCertChain")]
        private static unsafe partial SafeSharedX509StackHandle SslGetPeerCertChain_private(SafeSslHandle ssl);

        internal static SafeSharedX509StackHandle SslGetPeerCertChain(SafeSslHandle ssl)
        {
            // SAFETY: To be audited
            unsafe
            {
                return SafeInteriorHandle.OpenInteriorHandle(
                    SslGetPeerCertChain_private,
                    ssl);
            }
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetPeerFinished")]
        internal static unsafe partial int SslGetPeerFinished(SafeSslHandle ssl, IntPtr buf, int count);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetFinished")]
        internal static unsafe partial int SslGetFinished(SafeSslHandle ssl, IntPtr buf, int count);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionReused")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool SslSessionReused(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionReused")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool SslSessionReused(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetSession")]
        internal static unsafe partial IntPtr SslGetSession(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetSession")]
        internal static unsafe partial IntPtr SslGetSession(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetClientCAList")]
        private static unsafe partial SafeSharedX509NameStackHandle SslGetClientCAList_private(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetCurrentCipherId")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool SslGetCurrentCipherId(SafeSslHandle ssl, out int cipherId);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetNegotiatedGroup")]
        internal static partial int SslGetNegotiatedGroup(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetOpenSslCipherSuiteName")]
        private static unsafe partial byte* GetOpenSslCipherSuiteName(SafeSslHandle ssl, int cipherSuite, out int isTls12OrLower);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetVerifyPeer")]
        internal static unsafe partial void SslSetVerifyPeer(SafeSslHandle ssl, [MarshalAs(UnmanagedType.Bool)] bool failIfNoPeerCert);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetRetryVerify")]
        internal static unsafe partial int SslSetRetryVerify(SafeSslHandle ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetData")]
        internal static unsafe partial IntPtr SslGetData(IntPtr ssl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetData")]
        internal static unsafe partial int SslSetData(SafeSslHandle ssl, IntPtr data);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetData")]
        internal static unsafe partial int SslSetData(IntPtr ssl, IntPtr data);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslUseCertificate")]
        internal static unsafe partial int SslUseCertificate(SafeSslHandle ssl, SafeX509Handle certPtr);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslUsePrivateKey")]
        internal static unsafe partial int SslUsePrivateKey(SafeSslHandle ssl, SafeEvpPKeyHandle keyPtr);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetClientCertCallback")]
        internal static unsafe partial void SslSetClientCertCallback(SafeSslHandle ssl, int set);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetPostHandshakeAuth")]
        internal static unsafe partial void SslSetPostHandshakeAuth(SafeSslHandle ssl, int value);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetSigalgs")]
        internal static unsafe partial int SslSetSigalgs(SafeSslHandle ssl, byte* str);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSetClientSigalgs")]
        internal static unsafe partial int SslSetClientSigalgs(SafeSslHandle ssl, byte* str);

        // SAFETY: Checks whether an OpenSSL export is available.
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_Tls13Supported")]
        private static safe partial int Tls13SupportedImpl();

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionGetHostname")]
        internal static unsafe partial byte* SessionGetHostname(IntPtr session);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionFree")]
        internal static unsafe partial void SessionFree(IntPtr session);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionUpRef")]
        internal static unsafe partial int SessionUpRef(IntPtr session);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionSetHostname")]
        internal static unsafe partial int SessionSetHostname(IntPtr session, byte* name);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionGetData")]
        internal static unsafe partial IntPtr SslSessionGetData(IntPtr session);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslSessionSetData")]
        internal static unsafe partial void SslSessionSetData(IntPtr session, IntPtr val);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslGetSslCtx")]
        internal static unsafe partial IntPtr SslGetSslCtx(IntPtr ssl);

        internal static class Capabilities
        {
            // needs separate type (separate static cctor) to be sure OpenSSL is initialized.
            internal static readonly bool Tls13Supported = Tls13SupportedImpl() != 0;
        }

        internal static int GetAlpnProtocolListSerializedLength(List<SslApplicationProtocol> applicationProtocols)
        {
            int protocolSize = 0;
            foreach (SslApplicationProtocol protocol in applicationProtocols)
            {
                if (protocol.Protocol.Length == 0 || protocol.Protocol.Length > byte.MaxValue)
                {
                    throw new ArgumentException(SR.net_ssl_app_protocols_invalid, nameof(applicationProtocols));
                }

                protocolSize += protocol.Protocol.Length + 1;

                if (protocolSize > ushort.MaxValue)
                {
                    throw new ArgumentException(SR.net_ssl_app_protocols_invalid, nameof(applicationProtocols));
                }
            }

            return protocolSize;
        }

        internal static void SerializeAlpnProtocolList(List<SslApplicationProtocol> applicationProtocols, Span<byte> buffer)
        {
            Debug.Assert(GetAlpnProtocolListSerializedLength(applicationProtocols) == buffer.Length,
                "GetAlpnProtocolListSerializedSize(applicationProtocols) == buffer.Length");

            int offset = 0;
            foreach (SslApplicationProtocol protocol in applicationProtocols)
            {
                buffer[offset++] = (byte)protocol.Protocol.Length;
                protocol.Protocol.Span.CopyTo(buffer.Slice(offset));
                offset += protocol.Protocol.Length;
            }
        }

        internal static int SslSetAlpnProtos(SafeSslHandle ssl, List<SslApplicationProtocol> applicationProtocols)
        {
            int length = GetAlpnProtocolListSerializedLength(applicationProtocols);
            Span<byte> buffer = (uint)length <= 256 ? stackalloc byte[256].Slice(0, length) : new byte[length];
            SerializeAlpnProtocolList(applicationProtocols, buffer);
            return SslSetAlpnProtos(ssl, buffer);
        }

        internal static int SslSetAlpnProtos(SafeSslHandle ssl, Span<byte> serializedProtocols)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* pBuffer = &MemoryMarshal.GetReference(serializedProtocols))
                {
                    return SslSetAlpnProtos(ssl, pBuffer, serializedProtocols.Length);
                }
            }
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslAddExtraChainCert")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool SslAddExtraChainCert(SafeSslHandle ssl, SafeX509Handle x509);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_SslAddClientCAs")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool SslAddClientCAs(SafeSslHandle ssl, IntPtr* x509s, int count);

        internal static bool SslAddClientCAs(SafeSslHandle ssl, Span<IntPtr> x509handles)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (IntPtr* pHandles = &MemoryMarshal.GetReference(x509handles))
                {
                    return SslAddClientCAs(ssl, pHandles, x509handles.Length);
                }
            }
        }

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial void CryptoNative_SslStapleOcsp(SafeSslHandle ssl, byte* buf, int len);

        internal static void SslStapleOcsp(SafeSslHandle ssl, ReadOnlySpan<byte> stapledResponse)
        {
            Debug.Assert(stapledResponse.Length > 0);

            fixed (byte* ptr = stapledResponse)
            {
                // SAFETY: To be audited
                unsafe
                {
                    CryptoNative_SslStapleOcsp(ssl, ptr, stapledResponse.Length);
                }
            }
        }

        internal static bool AddExtraChainCertificates(SafeSslHandle ssl, ReadOnlyCollection<X509Certificate2> chain)
        {
            // send pre-computed list of intermediates.
            for (int i = 0; i < chain.Count; i++)
            {
                SafeX509Handle dupCertHandle;
                // SAFETY: To be audited
                unsafe
                {
                    dupCertHandle = Crypto.X509UpRef(chain[i].Handle);
                }
                Crypto.CheckValidOpenSslHandle(dupCertHandle);
                // SAFETY: To be audited
                unsafe
                {
                    if (!SslAddExtraChainCert(ssl, dupCertHandle))
                    {
                        Crypto.ErrClearError();
                        dupCertHandle.Dispose(); // we still own the safe handle; clean it up
                        return false;
                    }
                }

                // CryptoNative_SslAddExtraChainCert is SSL_ctrl(ssl, SSL_CTRL_CHAIN_CERT, 1, ...) --
                // SSL_add1_chain_cert -- so OpenSSL has taken a reference of its own. The up-ref above
                // exists only to close the SafeHandle GC hole for the duration of the call, so we still
                // own that reference and must release it here. Transferring it instead
                // (SetHandleAsInvalid) leaves two references taken and one never returned; because that
                // also disarms the SafeHandle nothing finalizes it either, so the X509, its X509_PUBKEY
                // and the EVP_PKEY cached inside it survive until process exit, invisible to the GC.
                //
                // The SSL_CTX path in Interop.SslCtx is deliberately different: SSL_CTX_add_extra_chain_cert
                // is add0 and does consume the caller's reference, so SetHandleAsInvalid is correct there.
                dupCertHandle.Dispose();
            }

            return true;
        }

        internal static string? GetOpenSslCipherSuiteName(SafeSslHandle ssl, TlsCipherSuite cipherSuite, out bool isTls12OrLower)
        {
            int isTls12OrLowerInt;
            string? ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = Utf8StringMarshaller.ConvertToManaged(GetOpenSslCipherSuiteName(ssl, (int)cipherSuite, out isTls12OrLowerInt));
            }
            isTls12OrLower = isTls12OrLowerInt != 0;
            return ret;
        }

        internal static SafeSharedX509NameStackHandle SslGetClientCAList(SafeSslHandle ssl)
        {
            Crypto.CheckValidOpenSslHandle(ssl);

            SafeSharedX509NameStackHandle handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = SslGetClientCAList_private(ssl);
            }

            if (!handle.IsInvalid)
            {
                handle.SetParent(ssl);
            }

            return handle;
        }

        internal static class SslMethods
        {
            internal static readonly IntPtr SSLv23_method = /* SAFETY: To be audited */ unsafe(SslV2_3Method());
        }

        internal enum SslErrorCode
        {
            SSL_ERROR_NONE = 0,
            SSL_ERROR_SSL = 1,
            SSL_ERROR_WANT_READ = 2,
            SSL_ERROR_WANT_WRITE = 3,
            SSL_ERROR_WANT_X509_LOOKUP = 4,
            SSL_ERROR_SYSCALL = 5,
            SSL_ERROR_ZERO_RETURN = 6,
            SSL_ERROR_WANT_RETRY_VERIFY = 12,

            // NOTE: this SslErrorCode value doesn't exist in OpenSSL, but
            // we use it to distinguish when a renegotiation is pending.
            // Choosing an arbitrarily large value that shouldn't conflict
            // with any actual OpenSSL error codes
            SSL_ERROR_RENEGOTIATE = 29304
        }
    }
}

namespace Microsoft.Win32.SafeHandles
{
    internal sealed class SafeSslHandle : SafeDeleteSslContext
    {
        private SafeBioHandle? _readBio;
        private SafeBioHandle? _writeBio;
        private bool _isServer;
        private bool _handshakeCompleted;

        private WeakGCHandle<SslAuthenticationOptions> _authOptionsHandle;
        // Reference to the parent SSL_CTX handle in the SSL_CTX is being cached. Only used for
        // refcount management.
        public SafeSslContextHandle? SslContextHandle;

        // Storage for the exception that occurred during certificate validation callback so that
        // we may rethrow it after returning to managed code.
        public Exception? CertificateValidationException;

        // OpenSSL 3.0+ retry-verify state (dormant infrastructure). When CertVerifyCallback
        // eventually opts into SSL_set_retry_verify (currently disabled — upstream OpenSSL
        // does not re-enter the peer-cert verify callback on either client or server SSLs),
        // it will set RetryVerifyAttempted = true and, on re-entry, honor
        // ExternalValidationAccepted (posted by TlsSession.PushExternalValidationVerdict-
        // ToPalIfRetryVerify). Both fields are read but never written today, hence CS0649.
#pragma warning disable CS0649
        public bool RetryVerifyAttempted;
        public bool ExternalValidationAccepted;
#pragma warning restore CS0649

        public bool IsServer
        {
            get { return _isServer; }
        }

        public SafeBioHandle? InputBio
        {
            get
            {
                return _readBio;
            }
        }

        public SafeBioHandle? OutputBio
        {
            get
            {
                return _writeBio;
            }
        }

        internal void MarkHandshakeCompleted()
        {
            _handshakeCompleted = true;
        }

        public static SafeSslHandle Create(SafeSslContextHandle context, SslAuthenticationOptions options)
        {
            SafeSocketHandle? socket = options.SocketHandle;
            bool useFd = socket is not null && !socket.IsInvalid;
            SafeBioHandle? preallocatedReadBio = useFd ? options.PreallocatedReadBio : null;
            byte[]? replayPrefix = useFd ? options.ReplayPrefix : null;
            bool usePreallocatedBio = preallocatedReadBio is not null;
            bool useReplayBio = usePreallocatedBio || (useFd && replayPrefix is not null);

            SafeBioHandle? readBio = null;
            SafeBioHandle? writeBio = null;
            if (usePreallocatedBio)
            {
                // Deferred-server flow (native pre-fetch): the caller populated a
                // socket-replay BIO via BioPeekTlsFrame; adopt it as the read BIO
                // and create a peer write BIO for OpenSSL's outbound records.
                // Clear the field so ownership transfer happens exactly once.
                readBio = preallocatedReadBio;
                options.PreallocatedReadBio = null;
                writeBio = Interop.Ssl.BioNewSocketReplay(socket!, ReadOnlySpan<byte>.Empty);
            }
            else if (useReplayBio)
            {
                // Legacy deferred-server flow (managed pre-fetch): install a socket-
                // replay BIO seeded with the peeked ClientHello bytes.
                readBio = Interop.Ssl.BioNewSocketReplay(socket!, replayPrefix);
                writeBio = Interop.Ssl.BioNewSocketReplay(socket!, ReadOnlySpan<byte>.Empty);
            }
            else if (!useFd)
            {
                // SAFETY: To be audited
                unsafe
                {
                    readBio = Interop.Ssl.BioNewManagedSpan();
                    writeBio = Interop.Ssl.BioNewManagedSpan();
                }
            }

            SafeSslHandle handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = Interop.Ssl.SslCreate(context);
            }
            if (((readBio is not null) && (readBio.IsInvalid || writeBio!.IsInvalid)) || handle.IsInvalid)
            {
                readBio?.Dispose();
                writeBio?.Dispose();
                handle.Dispose(); // will make IsInvalid==true if it's not already
                return handle;
            }
            handle._isServer = options.IsServer;
            // SAFETY: To be audited
            unsafe
            {
                handle._authOptionsHandle = new WeakGCHandle<SslAuthenticationOptions>(options);
                Interop.Ssl.SslSetData(handle, WeakGCHandle<SslAuthenticationOptions>.ToIntPtr(handle._authOptionsHandle));
            }

            // CertVerifyCallback needs the SafeSslHandle to stash a
            // CertificateValidationException; expose it via the options.
            options.SafeSslHandle = handle;

            if (useFd)
            {
                // Socket-bound sessions can see SSL_write flush only part of a record and
                // report WANT_WRITE. The retry hands OpenSSL a span over the same managed
                // buffer, but the GC may have relocated it in the meantime; without this
                // mode OpenSSL rejects the changed address with SSL_R_BAD_WRITE_RETRY.
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Ssl.SslSetAcceptMovingWriteBuffer(handle);
                }
            }

            if (useFd && !useReplayBio)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (Interop.Ssl.SslSetFd(handle, socket!) != 1)
                    {
                        handle.Dispose();
                        throw Interop.OpenSsl.CreateSslException(SR.net_allocate_ssl_context_failed);
                    }
                }
            }
            else
            {
                // SslSetBio will transfer ownership of the BIO handles to the SSL context
                try
                {
                    readBio!.TransferOwnershipToParent(handle);
                    writeBio!.TransferOwnershipToParent(handle);
                    handle._readBio = readBio;
                    handle._writeBio = writeBio;
                    // SAFETY: To be audited
                    unsafe
                    {
                        Interop.Ssl.SslSetBio(handle, readBio, writeBio);
                    }
                }
                catch (Exception exc)
                {
                    // The only way this should be able to happen without thread aborts is if we hit OOMs while
                    // manipulating the safe handles, in which case we may leak the bio handles.
                    Debug.Fail("Unexpected exception while transferring SafeBioHandle ownership to SafeSslHandle", exc.ToString());
                    throw;
                }
            }

            // Consumed exactly once: the BIO holds its own copy of the prefix bytes.
            options.ReplayPrefix = null;

            if (options.IsServer)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Ssl.SslSetAcceptState(handle);
                }
            }
            else
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Ssl.SslSetConnectState(handle);
                }
            }
            return handle;
        }

        public override bool IsInvalid
        {
            get { return handle == IntPtr.Zero; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _readBio?.Dispose();
                _writeBio?.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override bool ReleaseHandle()
        {
            if (_handshakeCompleted)
            {
                Disconnect();
            }

            SslContextHandle?.Dispose();

            if (_authOptionsHandle.IsAllocated)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Ssl.SslSetData(handle, IntPtr.Zero);
                }
                _authOptionsHandle.Dispose();
                _authOptionsHandle = default;
            }

            IntPtr h = handle;
            SetHandle(IntPtr.Zero);
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ssl.SslDestroy(h); // will free the handles underlying _readBio and _writeBio
            }

            return true;
        }

        private void Disconnect()
        {
            Debug.Assert(!IsInvalid, "Expected a valid context in Disconnect");

            int retVal;
            // SAFETY: To be audited
            unsafe
            {
                retVal = Interop.Ssl.SslShutdown(handle);
            }

            // Here, we are ignoring checking for <0 return values from Ssl_Shutdown,
            // since the underlying memory bio is already disposed, we are not
            // interested in reading or writing to it.
            if (retVal == 0)
            {
                // Do a bi-directional shutdown.
                // SAFETY: To be audited
                unsafe
                {
                    retVal = Interop.Ssl.SslShutdown(handle);
                }
            }

            if (retVal < 0)
            {
                // Clean up the errors
                Interop.Crypto.ErrClearError();
            }
        }

        public SafeSslHandle() : base(IntPtr.Zero, true)
        {
        }

        internal SafeSslHandle(IntPtr validSslPointer, bool ownsHandle) : base(IntPtr.Zero, ownsHandle)
        {
            handle = validSslPointer;
        }
    }
}
