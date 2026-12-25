// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "pal_ssl.h"
#include "pal_bio.h"
#include "openssl.h"
#include "pal_evp_pkey.h"
#include "pal_evp_pkey_rsa.h"
#include "pal_utilities.h"
#include "pal_x509.h"

#include <assert.h>
#include <errno.h>
#include <string.h>
#include <stdbool.h>

c_static_assert(PAL_SSL_ERROR_NONE == SSL_ERROR_NONE);
c_static_assert(PAL_SSL_ERROR_SSL == SSL_ERROR_SSL);
c_static_assert(PAL_SSL_ERROR_WANT_READ == SSL_ERROR_WANT_READ);
c_static_assert(PAL_SSL_ERROR_WANT_WRITE == SSL_ERROR_WANT_WRITE);
c_static_assert(PAL_SSL_ERROR_SYSCALL == SSL_ERROR_SYSCALL);
c_static_assert(PAL_SSL_ERROR_ZERO_RETURN == SSL_ERROR_ZERO_RETURN);
#ifndef SSL_ERROR_WANT_RETRY_VERIFY
#define SSL_ERROR_WANT_RETRY_VERIFY 12
#endif
c_static_assert(PAL_SSL_ERROR_WANT_RETRY_VERIFY == SSL_ERROR_WANT_RETRY_VERIFY);
c_static_assert(SSL_CTRL_SET_TLSEXT_STATUS_REQ_TYPE == 65);
c_static_assert(TLSEXT_STATUSTYPE_ocsp == 1);

#define DOTNET_DEFAULT_CIPHERSTRING \
    "ECDHE-ECDSA-AES256-GCM-SHA384:" \
    "ECDHE-ECDSA-AES128-GCM-SHA256:" \
    "ECDHE-RSA-AES256-GCM-SHA384:" \
    "ECDHE-RSA-AES128-GCM-SHA256:" \
    "ECDHE-ECDSA-AES256-SHA384:" \
    "ECDHE-ECDSA-AES128-SHA256:" \
    "ECDHE-RSA-AES256-SHA384:" \
    "ECDHE-RSA-AES128-SHA256:" \

int32_t CryptoNative_EnsureOpenSslInitialized(void);

#ifdef FEATURE_DISTRO_AGNOSTIC_SSL
// redirect all SSL_CTX_set_options and SSL_set_options calls via dynamic shims
// to work around ABI breaking change between 1.1 and 3.0

#undef SSL_CTX_set_options
#define SSL_CTX_set_options SSL_CTX_set_options_dynamic
static uint64_t SSL_CTX_set_options_dynamic(SSL_CTX* ctx, uint64_t options)
{
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wcast-function-type"
    if (API_EXISTS(ERR_new)) // OpenSSL 3.0 sentinel function
    {
        // OpenSSL 3.0 and newer, use uint64_t for options
        uint64_t (*func)(SSL_CTX* ctx, uint64_t op) = (uint64_t(*)(SSL_CTX*, uint64_t))SSL_CTX_set_options_ptr;
        return func(ctx, options);
    }
    else
    {
        // OpenSSL 1.1 and earlier, use uint32_t for options
        uint32_t (*func)(SSL_CTX* ctx, uint32_t op) = (uint32_t(*)(SSL_CTX*, uint32_t))SSL_CTX_set_options_ptr;
        return func(ctx, (uint32_t)options);
    }
#pragma clang diagnostic pop
}

#undef SSL_set_options
#define SSL_set_options SSL_set_options_dynamic
static uint64_t SSL_set_options_dynamic(SSL* s, uint64_t options)
{
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wcast-function-type"
    if (API_EXISTS(ERR_new)) // OpenSSL 3.0 sentinel function
    {
        // OpenSSL 3.0 and newer, use uint64_t for options
        uint64_t (*func)(SSL* s, uint64_t op) = (uint64_t(*)(SSL*, uint64_t))SSL_set_options_ptr;
        return func(s, options);
    }
    else
    {
        // OpenSSL 1.1 and earlier, use uint32_t for options
        uint32_t (*func)(SSL* s, uint32_t op) = (uint32_t(*)(SSL*, uint32_t))SSL_set_options_ptr;
        return func(s, (uint32_t)options);
    }
#pragma clang diagnostic pop
}
#endif

static int32_t g_config_specified_ciphersuites = 0;
static char* g_emptyAlpn = "";

static void DetectCiphersuiteConfiguration(void)
{
    // Check to see if there's a registered default CipherString. If not, we will use our own.
    SSL_CTX* ctx = SSL_CTX_new(TLS_method());
    if (ctx == NULL)
    {
        // Sometimes when OpenSSL is misconfigured the call above fails on first try.
        // This gives it one more chance and we bail out if it still fails.
        ctx = SSL_CTX_new(TLS_method());
        if (ctx == NULL)
        {
            ERR_clear_error();
            return;
        }
    }


    // SSL_get_ciphers returns a shared pointer, no need to save/free it.
    // It gets invalidated every time we touch the configuration, so we can't ask just once, either.
    SSL* ssl = SSL_new(ctx);
    if (ssl == NULL)
    {
        ERR_clear_error();
        SSL_CTX_free(ctx);
        return;
    }
    int defaultCount = sk_SSL_CIPHER_num(SSL_get_ciphers(ssl));
    SSL_free(ssl);

    int rv = SSL_CTX_set_cipher_list(ctx, "ALL");
    if (!rv)
    {
        // If cipher list configuration fails, assume no custom cipher configuration.
        // This can happen with broken OpenSSL configurations. By returning early,
        // g_config_specified_ciphersuites stays 0 and we use the default cipher list.
        ERR_clear_error();
        SSL_CTX_free(ctx);
        return;
    }

    ssl = SSL_new(ctx);
    if (ssl == NULL)
    {
        ERR_clear_error();
        SSL_CTX_free(ctx);
        return;
    }

    int allCount = sk_SSL_CIPHER_num(SSL_get_ciphers(ssl));
    SSL_free(ssl);

    // It isn't expected that the default list and the "ALL" list have the same cardinality,
    // but if that does happen (custom build, config, et cetera) then use the "RSA" list
    // instead of the "ALL" list. Since the RSA list doesn't include legacy ciphersuites
    // appropriate for ECDSA server certificates, it should be different than the ALL list.
    if (allCount == defaultCount)
    {
        rv = SSL_CTX_set_cipher_list(ctx, "RSA");
        if (!rv)
        {
            // If cipher list configuration fails, assume no custom cipher configuration.
            ERR_clear_error();
            SSL_CTX_free(ctx);
            return;
        }
        ssl = SSL_new(ctx);
        if (ssl == NULL)
        {
            ERR_clear_error();
            SSL_CTX_free(ctx);
            return;
        }
        allCount = sk_SSL_CIPHER_num(SSL_get_ciphers(ssl));
        SSL_free(ssl);
        // If the implicit default, "ALL", and "RSA" all have the same cardinality,
        // we can't determine if there's a custom configuration, so treat it like not found.
        if (allCount == defaultCount)
        {
            SSL_CTX_free(ctx);
            return;
        }
    }

    if (!SSL_CTX_config(ctx, "system_default"))
    {
        // There's no system_default configuration, so no default CipherString.
        ERR_clear_error();
    }
    else
    {
        ssl = SSL_new(ctx);
        if (ssl != NULL)
        {
            int after = sk_SSL_CIPHER_num(SSL_get_ciphers(ssl));
            SSL_free(ssl);

            g_config_specified_ciphersuites = (allCount != after);
        }
    }

    SSL_CTX_free(ctx);
}

void CryptoNative_EnsureLibSslInitialized(void)
{
    CryptoNative_EnsureOpenSslInitialized();
    DetectCiphersuiteConfiguration();
}

const SSL_METHOD* CryptoNative_SslV2_3Method(void)
{
    // No error queue impact.
    const SSL_METHOD* method = TLS_method();

    return method;
}

SSL_CTX* CryptoNative_SslCtxCreate(const SSL_METHOD* method)
{
    ERR_clear_error();

    if (method == NULL)
    {
        return NULL;
    }

    SSL_CTX* ctx = SSL_CTX_new(method);

    if (ctx != NULL)
    {
        // As of OpenSSL 1.1.0, compression is disabled by default. In case an older build
        // is used, ensure it's disabled.
        //
        // The other .NET platforms are server-preference, and the common consensus seems
        // to be to use server preference (as of June 2020), so just always assert that.
        SSL_CTX_set_options(ctx, SSL_OP_NO_COMPRESSION | SSL_OP_CIPHER_SERVER_PREFERENCE);

#ifdef NEED_OPENSSL_3_0
        if (CryptoNative_OpenSslVersionNumber() >= OPENSSL_VERSION_3_0_RTM)
        {
            // OpenSSL 3.0 forbids client-initiated renegotiation by default. To avoid platform
            // differences, we explicitly enable it and handle AllowRenegotiation flag in managed
            // code as in previous versions
#ifndef SSL_OP_ALLOW_CLIENT_RENEGOTIATION
#define SSL_OP_ALLOW_CLIENT_RENEGOTIATION ((uint64_t)1 << (uint64_t)8)
#endif
            SSL_CTX_set_options(ctx, SSL_OP_ALLOW_CLIENT_RENEGOTIATION);
        }
#endif

        // If openssl.cnf doesn't have an opinion for CipherString, then use this value instead
        if (!g_config_specified_ciphersuites)
        {
            if (!SSL_CTX_set_cipher_list(ctx, DOTNET_DEFAULT_CIPHERSTRING))
            {
                SSL_CTX_free(ctx);
                return NULL;
            }
        }
    }

    return ctx;
}

static void ResetCtxProtocolRestrictions(SSL_CTX* ctx)
{
    c_static_assert(SSL_CTRL_SET_MIN_PROTO_VERSION == 123);
    c_static_assert(SSL_CTRL_SET_MAX_PROTO_VERSION == 124);
    SSL_CTX_ctrl(ctx, SSL_CTRL_SET_MIN_PROTO_VERSION, 0, NULL);
    SSL_CTX_ctrl(ctx, SSL_CTRL_SET_MAX_PROTO_VERSION, 0, NULL);
}

void CryptoNative_SslCtxSetProtocolOptions(SSL_CTX* ctx, SslProtocols protocols)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

    // protocols may be 0, meaning system default, in which case let OpenSSL do what OpenSSL wants.
    if (protocols == 0)
    {
        return;
    }

    unsigned long protocolOptions = 0;

    if ((protocols & PAL_SSL_SSL2) != PAL_SSL_SSL2)
    {
        protocolOptions |= SSL_OP_NO_SSLv2;
    }
    if ((protocols & PAL_SSL_SSL3) != PAL_SSL_SSL3)
    {
        protocolOptions |= SSL_OP_NO_SSLv3;
    }
    if ((protocols & PAL_SSL_TLS) != PAL_SSL_TLS)
    {
        protocolOptions |= SSL_OP_NO_TLSv1;
    }
    if ((protocols & PAL_SSL_TLS11) != PAL_SSL_TLS11)
    {
        protocolOptions |= SSL_OP_NO_TLSv1_1;
    }
    if ((protocols & PAL_SSL_TLS12) != PAL_SSL_TLS12)
    {
        protocolOptions |= SSL_OP_NO_TLSv1_2;
    }

    // protocol options were specified, and there's no handler yet for TLS 1.3.
#ifndef SSL_OP_NO_TLSv1_3
#define SSL_OP_NO_TLSv1_3 0x20000000U
#endif
    if ((protocols & PAL_SSL_TLS13) != PAL_SSL_TLS13)
    {
        protocolOptions |= SSL_OP_NO_TLSv1_3;
    }

    // We manually set protocols - we need to reset OpenSSL restrictions
    // to a maximum possible range
    ResetCtxProtocolRestrictions(ctx);

    // OpenSSL 1.0 calls this long, OpenSSL 1.1 calls it unsigned long.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wsign-conversion"
    SSL_CTX_set_options(ctx, protocolOptions);
#pragma clang diagnostic pop
}

SSL* CryptoNative_SslCreate(SSL_CTX* ctx)
{
    ERR_clear_error();
    SSL* ret = SSL_new(ctx);

    if (ret != NULL)
    {
        // Opportunistically request the server present a stapled OCSP response.
        if (SSL_ctrl(ret, SSL_CTRL_SET_TLSEXT_STATUS_REQ_TYPE, TLSEXT_STATUSTYPE_ocsp, NULL) != 1)
        {
            ERR_clear_error();
        }
    }

    return ret;
}

int32_t CryptoNative_SslGetError(SSL* ssl, int32_t ret)
{
    // The error queue should be cleaned outside, if done here there will be no info
    // for managed exception.
    return SSL_get_error(ssl, ret);
}

void CryptoNative_SslDestroy(SSL* ssl)
{
    if (ssl)
    {
        SSL_free(ssl);
    }
}

void CryptoNative_SslCtxDestroy(SSL_CTX* ctx)
{
    if (ctx)
    {
        SSL_CTX_free(ctx);
    }
}

void CryptoNative_SslSetConnectState(SSL* ssl)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_set_connect_state(ssl);
}

void CryptoNative_SslSetAcceptState(SSL* ssl)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_set_accept_state(ssl);
}

const char* CryptoNative_SslGetVersion(SSL* ssl)
{
    // No error queue impact.
    return SSL_get_version(ssl);
}

int32_t CryptoNative_SslGetFinished(SSL* ssl, void* buf, int32_t count)
{
    // No error queue impact.

    size_t result = SSL_get_finished(ssl, buf, (size_t)count);
    assert(result <= INT32_MAX);
    return (int32_t)result;
}

int32_t CryptoNative_SslGetPeerFinished(SSL* ssl, void* buf, int32_t count)
{
    // No error queue impact.

    size_t result = SSL_get_peer_finished(ssl, buf, (size_t)count);
    assert(result <= INT32_MAX);
    return (int32_t)result;
}

int32_t CryptoNative_SslSessionReused(SSL* ssl)
{
    // No error queue impact.

    return SSL_session_reused(ssl) == 1;
}

int32_t CryptoNative_SslWrite(SSL* ssl, const void* buf, int32_t num, int32_t* error)
{
    ERR_clear_error();

    int32_t result = SSL_write(ssl, buf, num);

    // Capture errno before SSL_get_error so a failing send() inside the BIO stays
    // diagnosable; on SSL_ERROR_SYSCALL errno is the caller's primary diagnostic.
    int savedErrno = errno;

    if (result > 0)
    {
        *error = SSL_ERROR_NONE;
    }
    else
    {
        *error = CryptoNative_SslGetError(ssl, result);
    }

    errno = savedErrno;
    return result;
}

int32_t CryptoNative_SslRead(SSL* ssl, void* buf, int32_t num, int32_t* error)
{
    ERR_clear_error();

    int32_t result = SSL_read(ssl, buf, num);

    // See CryptoNative_SslWrite: preserve errno across SSL_get_error.
    int savedErrno = errno;

    if (result > 0)
    {
        *error = SSL_ERROR_NONE;
    }
    else
    {
        *error = CryptoNative_SslGetError(ssl, result);
    }

    errno = savedErrno;
    return result;
}

int32_t CryptoNative_SslRenegotiate(SSL* ssl, int32_t* error)
{
    ERR_clear_error();

    // These are not I/O operations; their failure reasons are on the error queue, not in SSL_get_error.
#if defined NEED_OPENSSL_1_1 || defined NEED_OPENSSL_3_0
    // TLS1.3 uses different API for renegotiation/delayed client cert request
    #ifndef TLS1_3_VERSION
    #define TLS1_3_VERSION 0x0304
    #endif
    if (SSL_version(ssl) == TLS1_3_VERSION)
    {
        // Post-handshake auth reqires SSL_VERIFY_PEER to be set
        CryptoNative_SslSetVerifyPeer(ssl, 0);
        int ret = SSL_verify_client_post_handshake(ssl);
        if (ret != 1)
        {
            *error = SSL_ERROR_SSL;
        }
        return ret;
    }
#endif

    // The openssl context is destroyed so we can't use ticket or session resumption.
    SSL_set_options(ssl, SSL_OP_NO_TICKET | SSL_OP_NO_SESSION_RESUMPTION_ON_RENEGOTIATION);

    int pending = SSL_renegotiate_pending(ssl);
    if (!pending)
    {
        CryptoNative_SslSetVerifyPeer(ssl, 0);
        int ret = SSL_renegotiate(ssl);
        if(ret != 1)
        {
            *error = SSL_ERROR_SSL;
        }
        return ret;
    }

    *error = SSL_ERROR_NONE;
    return 0;
}

int32_t CryptoNative_IsSslRenegotiatePending(SSL* ssl)
{
    ERR_clear_error();

    return SSL_renegotiate_pending(ssl) != 0;
}

int32_t CryptoNative_SslShutdown(SSL* ssl)
{
    ERR_clear_error();
    return SSL_shutdown(ssl);
}

void CryptoNative_SslSetBio(SSL* ssl, BIO* rbio, BIO* wbio)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_set_bio(ssl, rbio, wbio);
}

int32_t CryptoNative_SslSetFd(SSL* ssl, intptr_t fd)
{
    ERR_clear_error();
    return SSL_set_fd(ssl, (int)fd);
}

void CryptoNative_SslSetAcceptMovingWriteBuffer(SSL* ssl)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_set_mode(ssl, SSL_MODE_ACCEPT_MOVING_WRITE_BUFFER);
}

int32_t CryptoNative_SslDoHandshake(SSL* ssl, int32_t* errorCode, int32_t processPeer)
{
    ERR_clear_error();
    if (processPeer)
    {
        // Start processing peer-initiated renegotiation and post-handshake messages.
        // Skip this when only flushing our initial request, so sending the request
        // cannot also consume the peer's entire answer.
        // Preserve errno so the last error reflects SSL_do_handshake rather than SSL_peek.
        int peekErrno = errno;
        SSL_peek(ssl, NULL, 0);
        errno = peekErrno;
    }

    int32_t ret = SSL_do_handshake(ssl);
    // See CryptoNative_SslWrite: preserve errno across SSL_get_error.
    int savedErrno = errno;
    *errorCode = (ret <= 0) ? SSL_get_error(ssl, ret) : 0;
    errno = savedErrno;
    return ret;
}

int32_t CryptoNative_SslHandshake(
    SSL* ssl,
    const uint8_t* inputPtr,
    int32_t inputLen,
    int32_t* consumed,
    uint8_t* outputPtr,
    int32_t outputCap,
    int32_t* outputWritten,
    int32_t* outputPending,
    int32_t* errorCode)
{
    if (outputWritten != NULL) *outputWritten = 0;
    if (outputPending != NULL) *outputPending = 0;
    if (consumed != NULL) *consumed = 0;

    ERR_clear_error();

    BIO* inputBio = SSL_get_rbio(ssl);
    BIO* outputBio = SSL_get_wbio(ssl);

    if (inputBio != NULL)
    {
        CryptoNative_BioSetReadWindow(inputBio, inputPtr, inputLen);
    }
    if (outputBio != NULL)
    {
        CryptoNative_BioSetWriteWindow(outputBio, outputPtr, outputCap);
    }

    // this peek ensures that the SSL handshake state machine starts processing
    // renegotiation and post-handshake client cert requests
    // Guard errno the same way CryptoNative_SslDoHandshake does: this shim is also
    // P/Invoked with SetLastError=true, so save/restore errno around SSL_peek so the
    // last error reflects the SSL_do_handshake attempt rather than the peek.
    int peekErrno = errno;
    SSL_peek(ssl, NULL, 0);
    errno = peekErrno;

    int32_t result = SSL_do_handshake(ssl);
    *errorCode = (result == 1) ? SSL_ERROR_NONE : CryptoNative_SslGetError(ssl, result);

    if (outputBio != NULL)
    {
        CryptoNative_BioGetWriteResult(outputBio, outputWritten, outputPending);
        CryptoNative_BioSetWriteWindow(outputBio, NULL, 0);
    }
    if (inputBio != NULL)
    {
        int32_t leftover = 0;
        CryptoNative_BioClearReadWindow(inputBio, &leftover);
        if (consumed != NULL)
        {
            *consumed = inputLen - leftover;
        }
    }

    return result;
}

int32_t CryptoNative_SslEncrypt(
    SSL* ssl,
    const uint8_t* plaintextPtr,
    int32_t plaintextLen,
    uint8_t* outputPtr,
    int32_t outputCap,
    int32_t* outputWritten,
    int32_t* outputPending,
    int32_t* errorCode)
{
    if (outputWritten != NULL) *outputWritten = 0;
    if (outputPending != NULL) *outputPending = 0;

    ERR_clear_error();

    BIO* outputBio = SSL_get_wbio(ssl);
    if (outputBio != NULL)
    {
        CryptoNative_BioSetWriteWindow(outputBio, outputPtr, outputCap);
    }

    int32_t result = SSL_write(ssl, plaintextPtr, plaintextLen);
    *errorCode = (result > 0) ? SSL_ERROR_NONE : CryptoNative_SslGetError(ssl, result);

    if (outputBio != NULL)
    {
        CryptoNative_BioGetWriteResult(outputBio, outputWritten, outputPending);
        CryptoNative_BioSetWriteWindow(outputBio, NULL, 0);
    }

    return result;
}

int32_t CryptoNative_SslDecrypt(
    SSL* ssl,
    uint8_t* inputPtr,
    int32_t inputLen,
    int32_t* consumed,
    uint8_t* outputPtr,
    int32_t outputCap,
    int32_t* leftoverOffset,
    int32_t* leftoverLength,
    int32_t* errorCode)
{
    if (leftoverOffset != NULL) *leftoverOffset = 0;
    if (leftoverLength != NULL) *leftoverLength = 0;
    if (consumed != NULL) *consumed = 0;

    ERR_clear_error();

    BIO* inputBio = SSL_get_rbio(ssl);
    if (inputBio != NULL)
    {
        CryptoNative_BioSetReadWindow(inputBio, inputPtr, inputLen);
    }

    int32_t result = 0;
    int32_t leftover = 0;

    if (outputCap > 0)
    {
        result = SSL_read(ssl, outputPtr, outputCap);
    }

    // If the caller-provided destination is empty or full, look for additional plaintext that
    // SSL would otherwise buffer internally and stash it in-place in the input buffer so the
    // caller can pick it up on the next call. Skip the probe when the first SSL_read already
    // failed - that error/state should be reported as-is.
    if (result > 0 ? SSL_pending(ssl) > 0 : outputCap == 0)
    {
        leftover = SSL_read(ssl, inputPtr, inputLen);
    }

    // The first SSL_read determines the outcome when it produced bytes; otherwise the second
    // SSL_read (the one that was actually attempted) does. Only report leftoverLength when it
    // is positive - a negative value from a failed second read is not user-visible plaintext.
    int32_t outcome = result > 0 ? result : leftover;
    *errorCode = (outcome > 0) ? SSL_ERROR_NONE : CryptoNative_SslGetError(ssl, outcome);
    if (leftover > 0)
    {
        *leftoverLength = leftover;
    }

    if (inputBio != NULL)
    {
        int32_t unread = 0;
        CryptoNative_BioClearReadWindow(inputBio, &unread);
        if (consumed != NULL)
        {
            *consumed = inputLen - unread;
        }
    }

    return result;
}

int32_t CryptoNative_IsSslStateOK(SSL* ssl)
{
    // No error queue impact.
    return SSL_is_init_finished(ssl);
}

int32_t CryptoNative_SslSetRetryVerify(SSL* ssl)
{
    // OpenSSL 3.0+ only. SSL_set_retry_verify is a macro that wraps SSL_ctrl with
    // SSL_CTRL_SET_RETRY_VERIFY (=136). Calling this from inside the certificate
    // verification callback (and returning -1 from the callback) suspends the
    // handshake so the application can perform validation asynchronously and then
    // resume by calling SSL_do_handshake again. On older OpenSSL versions the
    // unknown control code returns 0 from SSL_ctrl, so the caller can fall back to
    // inline validation.
#ifndef SSL_CTRL_SET_RETRY_VERIFY
#define SSL_CTRL_SET_RETRY_VERIFY 136
#endif
    long rc = SSL_ctrl(ssl, SSL_CTRL_SET_RETRY_VERIFY, 0, NULL);
    return rc > 0 ? 1 : 0;
}

X509* CryptoNative_SslGetPeerCertificate(SSL* ssl)
{
    X509* cert = SSL_get1_peer_certificate(ssl);
    CryptoNative_SslUpdateOcspStaple(ssl, cert);

    // No error queue impact.
    return cert;
}

void CryptoNative_SslUpdateOcspStaple(SSL* ssl, X509* cert)
{
    if (ssl == NULL || cert == NULL)
        return;

    const uint8_t* data = NULL;
    long len = SSL_get_tlsext_status_ocsp_resp(ssl, &data);

    if (len > 0 && !X509_get_ex_data(cert, g_x509_ocsp_index))
    {
        OCSP_RESPONSE* ocspResp = d2i_OCSP_RESPONSE(NULL, &data, len);

        if (ocspResp == NULL)
        {
            ERR_clear_error();
        }
        else
        {
            X509_set_ex_data(cert, g_x509_ocsp_index, ocspResp);
        }
    }
}

X509* CryptoNative_SslGetCertificate(SSL* ssl)
{
    return SSL_get_certificate(ssl);
}

X509Stack* CryptoNative_SslGetPeerCertChain(SSL* ssl)
{
    // No error queue impact.
    return SSL_get_peer_cert_chain(ssl);
}

int32_t CryptoNative_SslUseCertificate(SSL* ssl, X509* x)
{
    ERR_clear_error();
    return SSL_use_certificate(ssl, x);
}

int32_t CryptoNative_SslUsePrivateKey(SSL* ssl, EVP_PKEY* pkey)
{
    ERR_clear_error();
    return SSL_use_PrivateKey(ssl, pkey);
}

int32_t CryptoNative_SslCtxUseCertificate(SSL_CTX* ctx, X509* x)
{
    ERR_clear_error();
    return SSL_CTX_use_certificate(ctx, x);
}

int32_t CryptoNative_SslCtxUsePrivateKey(SSL_CTX* ctx, EVP_PKEY* pkey)
{
    ERR_clear_error();
    return SSL_CTX_use_PrivateKey(ctx, pkey);
}

int32_t CryptoNative_SslCtxCheckPrivateKey(SSL_CTX* ctx)
{
    ERR_clear_error();
    return SSL_CTX_check_private_key(ctx);
}

void CryptoNative_SslCtxSetQuietShutdown(SSL_CTX* ctx)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_CTX_set_quiet_shutdown(ctx, 1);
}

void CryptoNative_SslSetQuietShutdown(SSL* ssl, int mode)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    SSL_set_quiet_shutdown(ssl, mode);
}

X509NameStack* CryptoNative_SslGetClientCAList(SSL* ssl)
{
    // No error queue impact.
    return SSL_get_client_CA_list(ssl);
}

void CryptoNative_SslSetVerifyPeer(SSL* ssl, int32_t failIfNoPeerCert)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.
    int mode = SSL_VERIFY_PEER;
    if (failIfNoPeerCert)
    {
        mode |= SSL_VERIFY_FAIL_IF_NO_PEER_CERT;
    }
    SSL_set_verify(ssl, mode, NULL);
}

int CryptoNative_SslCtxSetCaching(SSL_CTX* ctx, int mode, int cacheSize, int contextIdLength, uint8_t* contextId, SslCtxNewSessionCallback newSessionCb, SslCtxRemoveSessionCallback removeSessionCb)
{
    int retValue = 1;
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

    // We never reuse same CTX for both client and server
    SSL_CTX_ctrl(ctx, SSL_CTRL_SET_SESS_CACHE_MODE,  mode ? SSL_SESS_CACHE_BOTH : SSL_SESS_CACHE_OFF, NULL);
    if (mode == 0)
    {
        SSL_CTX_set_options(ctx, SSL_OP_NO_TICKET);
    }
    else if (cacheSize >= 0)
    {
        SSL_CTX_ctrl(ctx, SSL_CTRL_SET_SESS_CACHE_SIZE, (long)cacheSize, NULL);
    }

    if (contextIdLength > 0 && contextId != NULL)
    {
        SSL_CTX_set_session_id_context(ctx, contextId, contextIdLength <= SSL_MAX_SID_CTX_LENGTH ? (unsigned int)contextIdLength : SSL_MAX_SID_CTX_LENGTH);
    }

    if (newSessionCb != NULL)
    {
        SSL_CTX_sess_set_new_cb(ctx, newSessionCb);
    }

    if (removeSessionCb != NULL)
    {
        SSL_CTX_sess_set_remove_cb(ctx, removeSessionCb);
    }

    return retValue;
}

int CryptoNative_SslCtxRemoveSession(SSL_CTX* ctx, SSL_SESSION* session)
{
    return SSL_CTX_remove_session(ctx, session);
}

const char* CryptoNative_SslGetServerName(SSL* ssl)
{
    return SSL_get_servername(ssl, TLSEXT_NAMETYPE_host_name);
}

SSL_SESSION* CryptoNative_SslGetSession(SSL* ssl)
{
    return SSL_get_session(ssl);
}

int32_t CryptoNative_SslSetSession(SSL* ssl, SSL_SESSION* session)
{
    return SSL_set_session(ssl, session);
}

void CryptoNative_SslSessionFree(SSL_SESSION* session)
{
    SSL_SESSION_free(session);
}

int32_t CryptoNative_SslSessionUpRef(SSL_SESSION* session)
{
    return SSL_SESSION_up_ref(session);
}

const char* CryptoNative_SslSessionGetHostname(SSL_SESSION* session)
{
    return SSL_SESSION_get0_hostname(session);
}

int CryptoNative_SslSessionSetHostname(SSL_SESSION* session, const char* hostname)
{
    SSL_SESSION_set1_hostname(session, hostname);
    return 0;
}

void CryptoNative_SslSessionSetData(SSL_SESSION* session, void* val)
{
    SSL_SESSION_set_ex_data(session, g_ssl_sess_cert_index, val);
}

void* CryptoNative_SslSessionGetData(SSL_SESSION* session)
{
    return SSL_SESSION_get_ex_data(session, g_ssl_sess_cert_index);
}

int32_t CryptoNative_SslCtxSetEncryptionPolicy(SSL_CTX* ctx, EncryptionPolicy policy)
{
    // No error queue impact.

    switch (policy)
    {
        case AllowNoEncryption:
        case NoEncryption:
            // No minimum security policy, same as OpenSSL 1.0
            SSL_CTX_set_security_level(ctx, 0);
            ResetCtxProtocolRestrictions(ctx);
            return true;
        case RequireEncryption:
            return true;
    }

    return false;
}

static int DefaultOcspCallback(SSL* ssl, void* args)
{
    (void)args;
    int ret = SSL_TLSEXT_ERR_NOACK;

    if (ssl != NULL)
    {
        uint8_t* resp;
        long len = SSL_get_tlsext_status_ocsp_resp(ssl, &resp);

        // If we've already provided the stapled data, say so.
        if (len > 0 && resp != NULL)
        {
            ret = SSL_TLSEXT_ERR_OK;
        }
    }

    return ret;
}

void CryptoNative_SslCtxSetDefaultOcspCallback(SSL_CTX* ctx)
{
    assert(ctx != NULL);

    SSL_CTX_set_tlsext_status_cb(ctx, DefaultOcspCallback);
}

int32_t CryptoNative_SslCtxSetCiphers(SSL_CTX* ctx, const char* cipherList, const char* cipherSuites)
{
    ERR_clear_error();

    int32_t ret = true;

    // for < TLS 1.3
    if (cipherList != NULL)
    {
        ret &= SSL_CTX_set_cipher_list(ctx, cipherList);
        if (!ret)
        {
            return ret;
        }
    }

    // for TLS 1.3
#if HAVE_OPENSSL_SET_CIPHERSUITES
    if (CryptoNative_Tls13Supported() && cipherSuites != NULL)
    {
        ret &= SSL_CTX_set_ciphersuites(ctx, cipherSuites);
    }
#else
    (void)cipherSuites;
#endif

    return ret;
}

const char* CryptoNative_GetOpenSslCipherSuiteName(SSL* ssl, int32_t cipherSuite, int32_t* isTls12OrLower)
{
    // No error queue impact.

#if HAVE_OPENSSL_SET_CIPHERSUITES
    unsigned char cs[2];
    const SSL_CIPHER* cipher;
    const char* ret;

    *isTls12OrLower = 0;
    cs[0] = (cipherSuite >> 8) & 0xFF;
    cs[1] = cipherSuite & 0xFF;
    cipher = SSL_CIPHER_find(ssl, cs);

    if (cipher == NULL)
        return NULL;

    ret = SSL_CIPHER_get_name(cipher);

    if (ret == NULL)
        return NULL;

    // we should get (NONE) only when cipher is NULL
    assert(strcmp("(NONE)", ret) != 0);

    const char* version = SSL_CIPHER_get_version(cipher);
    assert(version != NULL);
    assert(strcmp(version, "unknown") != 0);

    // same rules apply for DTLS as for TLS so just shortcut
    if (version[0] == 'D')
    {
        version++;
    }

    // check if tls1.2 or lower
    // check most common case first
    if (strncmp("TLSv1", version, 5) == 0)
    {
        const char* tlsver = version + 5;
        // true for TLSv1, TLSv1.0, TLSv1.1, TLS1.2, anything else is assumed to be newer
        *isTls12OrLower =
            tlsver[0] == 0 ||
            (tlsver[0] == '.' && tlsver[1] >= '0' && tlsver[1] <= '2' && tlsver[2] == 0);
    }
    else
    {
        // if we don't know it assume it is new
        // worst case scenario OpenSSL will ignore it
        *isTls12OrLower =
            strncmp("SSLv", version, 4) == 0;
    }

    return ret;
#else
    (void)ssl;
    (void)cipherSuite;
    *isTls12OrLower = 0;
    return NULL;
#endif
}

int32_t CryptoNative_Tls13Supported(void)
{
    // No error queue impact.

#if HAVE_OPENSSL_SET_CIPHERSUITES
    return API_EXISTS(SSL_CTX_set_ciphersuites);
#else
    return false;
#endif
}

int32_t CryptoNative_SslCtxAddExtraChainCert(SSL_CTX* ctx, X509* x509)
{
    ERR_clear_error();

    if (!x509 || !ctx)
    {
        return 0;
    }

    if (SSL_CTX_add_extra_chain_cert(ctx, x509) == 1)
    {
        return 1;
    }

    return 0;
}

int32_t CryptoNative_SslAddExtraChainCert(SSL* ssl, X509* x509)
{
    ERR_clear_error();

    if (!x509 || !ssl)
    {
        return 0;
    }

    if (SSL_ctrl(ssl, SSL_CTRL_CHAIN_CERT, 1,(void*)x509) == 1)
    {
        return 1;
    }

    return 0;
}

int32_t CryptoNative_SslAddClientCAs(SSL* ssl, X509** x509s, uint32_t count)
{
    if (!x509s || !ssl)
    {
        return 0;
    }

    for (uint32_t i = 0; i < count; i++)
    {
        int res = SSL_add_client_CA(ssl, x509s[i]);
        if (res != 1)
        {
            return res;
        }
    }

    return 1;
}

void CryptoNative_SslCtxSetAlpnSelectCb(SSL_CTX* ctx, SslCtxSetAlpnCallback cb, void* arg)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

#if HAVE_OPENSSL_ALPN
    if (API_EXISTS(SSL_CTX_set_alpn_select_cb))
    {
        (void)arg;
        SSL_CTX_set_alpn_select_cb(ctx, cb, g_emptyAlpn);
    }
#else
    (void)ctx;
    (void)cb;
    (void)arg;
#endif
}

static int client_certificate_cb(SSL* ssl, void* state)
{
    (void*)ssl;
    (void*)state;
    // if we return negative number handshake will pause with SSL_ERROR_WANT_X509_LOOKUP
    return -1;
}

void CryptoNative_SslSetClientCertCallback(SSL* ssl, int set)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

    SSL_set_cert_cb(ssl, set ? client_certificate_cb : NULL, NULL);
}

void CryptoNative_SslCtxSetKeylogCallback(SSL_CTX* ctx, SslCtxSetKeylogCallback cb)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

    SSL_CTX_set_keylog_callback(ctx, cb);
}

void CryptoNative_SslSetPostHandshakeAuth(SSL* ssl, int32_t val)
{
    SSL_set_post_handshake_auth(ssl, val);
}

int32_t CryptoNative_SslSetData(SSL* ssl, void* ptr)
{
    ERR_clear_error();
    return SSL_set_ex_data(ssl, 0, ptr);
}

void* CryptoNative_SslGetData(SSL* ssl)
{
    // No error queue impact.
    return SSL_get_ex_data(ssl, 0);
}

int32_t CryptoNative_SslCtxSetData(SSL_CTX* ctx, void* ptr)
{
    return SSL_CTX_set_ex_data(ctx, 0, ptr);
}

void* CryptoNative_SslCtxGetData(SSL_CTX* ctx)
{
    return SSL_CTX_get_ex_data(ctx, 0);
}

int32_t CryptoNative_SslSetAlpnProtos(SSL* ssl, const uint8_t* protos, uint32_t protos_len)
{
    ERR_clear_error();

#if HAVE_OPENSSL_ALPN
    if (API_EXISTS(SSL_CTX_set_alpn_protos))
    {
        return SSL_set_alpn_protos(ssl, protos, protos_len);
    }
    else
#else
    (void)ssl;
    (void)protos;
    (void)protos_len;
#endif
    {
        return 0;
    }
}

void CryptoNative_SslGet0AlpnSelected(SSL* ssl, const uint8_t** protocol, uint32_t* len)
{
    // void shim functions don't lead to exceptions, so skip the unconditional error clearing.

#if HAVE_OPENSSL_ALPN
    if (API_EXISTS(SSL_get0_alpn_selected))
    {
        SSL_get0_alpn_selected(ssl, protocol, len);
    }
    else
#else
    (void)ssl;
#endif
    {
        *protocol = NULL;
        *len = 0;
    }
}

int32_t CryptoNative_SslSetTlsExtHostName(SSL* ssl, uint8_t* name)
{
    ERR_clear_error();
    return (int32_t)SSL_set_tlsext_host_name(ssl, name);
}

int32_t CryptoNative_SslSetSigalgs(SSL* ssl, uint8_t* str)
{
    ERR_clear_error();
    return (int32_t) SSL_ctrl(ssl, SSL_CTRL_SET_SIGALGS_LIST, 0, (void*)str);
}

int32_t CryptoNative_SslSetClientSigalgs(SSL* ssl, uint8_t* str)
{
    if (ssl == NULL || str == NULL)
        return 0;
    return (int32_t) SSL_ctrl(ssl, SSL_CTRL_SET_CLIENT_SIGALGS_LIST, 0, (void*)str);
}

int32_t CryptoNative_SslGetCurrentCipherId(SSL* ssl, int32_t* cipherId)
{
    // No error queue impact.

    const SSL_CIPHER* cipher = SSL_get_current_cipher(ssl);
    if (!cipher)
    {
        // During the handshake (e.g. inside the cert verify callback),
        // the current cipher may not be set yet (TLS 1.2 sets it at
        // ChangeCipherSpec). Fall back to the pending cipher which is
        // available as soon as ServerHello is processed.
        cipher = SSL_get_pending_cipher(ssl);
    }
    if (!cipher)
    {
        *cipherId = -1;
        return 0;
    }

    // OpenSSL uses its own identifier
    // lower 2 bytes of that ID contain IANA value
    *cipherId = SSL_CIPHER_get_id(cipher) & 0xFFFF;

    return 1;
}

// Maps an OpenSSL group NID (as returned by SSL_get_negotiated_group) to the
// IANA TLS Supported Group (named group) code point. Only the classic groups
// that OpenSSL exposes with a dedicated NID need translation; provider-based
// groups (e.g. the ML-KEM hybrids) are handled by the caller via the
// TLSEXT_nid_unknown fast path.
static int32_t MapNidToTlsGroupId(int nid)
{
    switch (nid)
    {
        // Elliptic Curve Groups (ECDHE) - RFC 8422 / RFC 4492
        case NID_sect163k1: return 1;
        case NID_sect163r1: return 2;
        case NID_sect163r2: return 3;
        case NID_sect193r1: return 4;
        case NID_sect193r2: return 5;
        case NID_sect233k1: return 6;
        case NID_sect233r1: return 7;
        case NID_sect239k1: return 8;
        case NID_sect283k1: return 9;
        case NID_sect283r1: return 10;
        case NID_sect409k1: return 11;
        case NID_sect409r1: return 12;
        case NID_sect571k1: return 13;
        case NID_sect571r1: return 14;
        case NID_secp160k1: return 15;
        case NID_secp160r1: return 16;
        case NID_secp160r2: return 17;
        case NID_secp192k1: return 18;
        case NID_X9_62_prime192v1: return 19; // secp192r1
        case NID_secp224k1: return 20;
        case NID_secp224r1: return 21;
        case NID_secp256k1: return 22;
        case NID_X9_62_prime256v1: return 23; // secp256r1
        case NID_secp384r1: return 24;
        case NID_secp521r1: return 25;
        case NID_brainpoolP256r1: return 26;
        case NID_brainpoolP384r1: return 27;
        case NID_brainpoolP512r1: return 28;
        case NID_X25519: return 29;
        case NID_X448: return 30;
        // Finite Field Groups (DHE) - RFC 7919
        case NID_ffdhe2048: return 256;
        case NID_ffdhe3072: return 257;
        case NID_ffdhe4096: return 258;
        case NID_ffdhe6144: return 259;
        case NID_ffdhe8192: return 260;
        // GOST (RFC 9189) and SM2 (RFC 8998) groups are members of the public
        // TlsSupportedGroup enum but are not mapped here: they are engine/provider
        // gated and rarely negotiated, so a negotiated GOST/SM2 group reports 0
        // (unavailable) rather than its IANA value. This can be extended if needed.
        default: return 0;
    }
}

int32_t CryptoNative_SslGetNegotiatedGroup(SSL* ssl)
{
    // No error queue impact.

    // SSL_get_negotiated_group is a macro over SSL_ctrl. Before OpenSSL 3.0,
    // SSL_ctrl returns NID_undef (0) for this control code.
#ifndef SSL_CTRL_GET_NEGOTIATED_GROUP
#define SSL_CTRL_GET_NEGOTIATED_GROUP 134
#endif
    int nid = (int)SSL_ctrl(ssl, SSL_CTRL_GET_NEGOTIATED_GROUP, 0, NULL);
    if (nid == NID_undef)
    {
        return 0;
    }

    // For groups that OpenSSL does not have a dedicated NID for (notably the
    // provider-based ML-KEM hybrids), SSL_get_negotiated_group returns the IANA
    // code point OR'd with TLSEXT_nid_unknown. The low 16 bits are the exact
    // IANA Supported Group value in that case.
    if ((nid & TLSEXT_nid_unknown) == TLSEXT_nid_unknown)
    {
        return nid & 0xFFFF;
    }

    return MapNidToTlsGroupId(nid);
}

// This function generates key pair and creates simple certificate.
// On success, the generated key is stored in *pEvp and the caller takes ownership.
static int MakeSelfSignedCertificate(X509* cert, EVP_PKEY** pEvp)
{
    ASN1_TIME* time = ASN1_TIME_new();
    X509_NAME * asnName;
    unsigned char * name = (unsigned char*)"localhost";

    int ret = 0;

    EVP_PKEY* pkey = CryptoNative_RsaGenerateKey(2048);

    if (pkey != NULL)
    {
        X509_set_pubkey(cert, pkey);

        asnName = X509_NAME_dup(X509_get_subject_name(cert));

        if (asnName != NULL)
        {
            X509_NAME_add_entry_by_txt(asnName, "CN", MBSTRING_ASC, name, -1, -1, 0);
            X509_set_subject_name(cert, asnName);
            X509_NAME_free(asnName);

            asnName =  X509_NAME_dup(X509_get_issuer_name(cert));

            if (asnName != NULL)
            {
                X509_NAME_add_entry_by_txt(asnName, "CN", MBSTRING_ASC, name, -1, -1, 0);
                X509_set_issuer_name(cert, asnName);
                X509_NAME_free(asnName);

                ASN1_TIME_set(time, 0);
                X509_set1_notBefore(cert, time);
                X509_set1_notAfter(cert, time);

                ret = X509_sign(cert, pkey, EVP_sha256());
            }
        }

        if (ret)
        {
            *pEvp = pkey;
        }
        else
        {
            EVP_PKEY_free(pkey);
        }
    }

    if (time != NULL)
    {
        ASN1_TIME_free(time);
    }

    return ret;
}

int32_t CryptoNative_GetDefaultSignatureAlgorithms(uint16_t* buffer, int32_t* count)
{
    int ret = 0;

    SSL_CTX* clientCtx = CryptoNative_SslCtxCreate(TLS_method());
    SSL_CTX* serverCtx = CryptoNative_SslCtxCreate(TLS_method());

    BIO *bio1 = BIO_new(BIO_s_mem());
    BIO *bio2 = BIO_new(BIO_s_mem());

    SSL* client = NULL;
    SSL* server = NULL;

    if (clientCtx != NULL && serverCtx != NULL && bio1 != NULL && bio2 != NULL)
    {
        SSL_CTX_set_verify(clientCtx, SSL_VERIFY_NONE, NULL);
        SSL_CTX_set_verify(serverCtx, SSL_VERIFY_NONE, NULL);

        server = CryptoNative_SslCreate(serverCtx);
        SSL_set_accept_state(server);

        client = CryptoNative_SslCreate(clientCtx);
        SSL_set_connect_state(client);

        // set BIOs in opposite
        SSL_set_bio(client, bio1, bio2);
        SSL_set_bio(server, bio2, bio1);

        // SSL_set_bio takes ownership so we need to up reference since same BIO is shared.
        BIO_up_ref(bio1);
        BIO_up_ref(bio2);
        bio1 = NULL;
        bio2 = NULL;

        // send/receive the client hello
        ret = SSL_do_handshake(client);
        ret = SSL_do_handshake(server);

        int c = SSL_get_sigalgs(server, 0, NULL, NULL, NULL, NULL, NULL);
        if (c > 0)
        {
            for (int i = 0; i < c; i++)
            {
                if (i >= *count)
                {
                    // this should not happen, but just in case
                    ret = -1;
                    break;
                }

                unsigned char sig, hash;
                SSL_get_sigalgs(server, i, NULL, NULL, NULL, &sig, &hash);
                buffer[i] = (uint16_t)(hash << 8 | sig);
            }

            *count = c;
            ret = 0;
        }
    }

    if (bio1)
    {
        BIO_free(bio1);
    }

    if (bio2)
    {
        BIO_free(bio2);
    }

    if (client != NULL)
    {
        SSL_free(client);
    }

    if (server != NULL)
    {
        SSL_free(server);
    }

    ERR_clear_error();

    return ret;
}

int32_t CryptoNative_OpenSslGetProtocolSupport(SslProtocols protocol)
{
    // Many of these helpers already clear the error queue, and we unconditionally
    // clear it at the end.

    int ret = 0;

    SSL_CTX* clientCtx = CryptoNative_SslCtxCreate(TLS_method());
    SSL_CTX* serverCtx = CryptoNative_SslCtxCreate(TLS_method());
    X509 * cert = X509_new();
    EVP_PKEY* evp = NULL;
    BIO *bio1 = BIO_new(BIO_s_mem());
    BIO *bio2 = BIO_new(BIO_s_mem());

    SSL* client = NULL;
    SSL* server = NULL;

    if (clientCtx != NULL && serverCtx != NULL && cert != NULL && bio1 != NULL && bio2 != NULL)
    {
        CryptoNative_SslCtxSetProtocolOptions(serverCtx, protocol);
        CryptoNative_SslCtxSetProtocolOptions(clientCtx, protocol);
        SSL_CTX_set_verify(clientCtx, SSL_VERIFY_NONE, NULL);
        SSL_CTX_set_verify(serverCtx, SSL_VERIFY_NONE, NULL);

        if (MakeSelfSignedCertificate(cert, &evp))
        {
            CryptoNative_SslCtxUseCertificate(serverCtx, cert);
            CryptoNative_SslCtxUsePrivateKey(serverCtx, evp);

            server = CryptoNative_SslCreate(serverCtx);
            SSL_set_accept_state(server);

            client = CryptoNative_SslCreate(clientCtx);
            SSL_set_connect_state(client);

            // set BIOs in opposite
            SSL_set_bio(client, bio1, bio2);
            SSL_set_bio(server, bio2, bio1);
            // SSL_set_bio takes ownership so we need to up reference since same BIO is shared.
            BIO_up_ref(bio1);
            BIO_up_ref(bio2);
            bio1 = NULL;
            bio2 = NULL;

            // Try handshake, client side first.
            SSL* side = client;
            int sslError = 0;
            while (1)
            {
                ret = SSL_do_handshake(side);
                if (ret == 1)
                {
                    break;
                }

                sslError = SSL_get_error(side, ret);
                if (sslError != SSL_ERROR_WANT_READ)
                {
                    break;
                }

                side = side == client ? server : client;
            }
        }
    }

    if (cert != NULL)
    {
        X509_free(cert);
    }

    if (evp != NULL)
    {
        CryptoNative_EvpPkeyDestroy(evp);
    }

    if (bio1)
    {
        BIO_free(bio1);
    }

    if (bio2)
    {
        BIO_free(bio2);
    }

    if (client != NULL)
    {
        SSL_free(client);
    }

    if (server != NULL)
    {
        SSL_free(server);
    }

    ERR_clear_error();

    return ret == 1;
}

void CryptoNative_SslStapleOcsp(SSL* ssl, uint8_t* buf, int32_t len)
{
    assert(ssl != NULL);
    assert(buf != NULL);
    assert(len > 0);

    // OpenSSL's cleanup of the SSL structure will always call OPENSSL_free on
    // the pointer we provide for the OCSP response, so we need to freshly
    // duplicate it here, using an OpenSSL allocator.
    size_t size = Int32ToSizeT(len);
    void* copy = OPENSSL_malloc(size);
    memcpy(copy, buf, size);

    if (SSL_set_tlsext_status_ocsp_resp(ssl, copy, len) != 1)
    {
        OPENSSL_free(copy);
    }
}

void CryptoNative_SslCtxSetCertVerifyCallback(SSL_CTX* ctx, SslCtxCertVerifyCallback callback)
{
    if (ctx != NULL)
    {
        SSL_CTX_set_cert_verify_callback(ctx, callback, NULL);
    }
}

SSL* CryptoNative_X509StoreCtxGetSslPtr(X509_STORE_CTX* storeCtx)
{
    return (SSL*)X509_STORE_CTX_get_ex_data(storeCtx, SSL_get_ex_data_X509_STORE_CTX_idx());
}

void CryptoNative_X509StoreCtxSetError(X509_STORE_CTX* storeCtx, int32_t error)
{
    X509_STORE_CTX_set_error(storeCtx, error);
}

/*
Shims SSL_get_SSL_CTX to retrieve the SSL_CTX from the SSL.
*/
SSL_CTX* CryptoNative_SslGetSslCtx(SSL* ssl)
{
    // No error queue impact.
    return SSL_get_SSL_CTX(ssl);
}
