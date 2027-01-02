// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//
// Network.framework requires an underlying network connection for TLS operations,
// but we need to perform TLS without an actual connection so that we can expose
// it as the SslStream abstraction. This implementation uses a workaround: we
// create a dummy UDP connection that will never be used.
//
// The trick works by layering a custom framer on top of this dummy connection,
// then adding TLS on top of the framer. The framer intercepts the raw TLS data
// and exposes it to SslStream, preventing it from ever reaching the underlying
// connection.
//

#include "pal_networkframework.h"
#include <Foundation/Foundation.h>
#include <Network/Network.h>
#include <Security/Security.h>
#include <sys/socket.h>
#include <netinet/in.h>
#include <arpa/inet.h>
#include <unistd.h>
#include <errno.h>

PAL_AUTOLINK_FRAMEWORK("Network");
PAL_AUTOLINK_FRAMEWORK("Security");

static WriteCallback _writeFunc;
static StatusUpdateCallback _statusFunc;
static ChallengeCallback _challengeFunc;
static nw_protocol_definition_t _framerDefinition;
static nw_protocol_definition_t _tlsDefinition;
static dispatch_queue_t _tlsQueue;
static dispatch_queue_t _inputQueue;
static nw_endpoint_t _endpoint;

PALEXPORT void* AppleCryptoNative_NwIdentityCreate(void* identity, CFArrayRef intermediateCertificates)
{
    SecCertificateRef leaf = NULL;
    if (identity == NULL || SecIdentityCopyCertificate((SecIdentityRef)identity, &leaf) != errSecSuccess)
    {
        return NULL;
    }

    CFMutableArrayRef certificates = CFArrayCreateMutable(NULL, 0, &kCFTypeArrayCallBacks);
    if (certificates == NULL)
    {
        CFRelease(leaf);
        return NULL;
    }

    CFArrayAppendValue(certificates, leaf);
    CFRelease(leaf);
    CFIndex count = intermediateCertificates == NULL ? 0 : CFArrayGetCount(intermediateCertificates);
    for (CFIndex i = 0; i < count; i++)
    {
        CFTypeRef item = CFArrayGetValueAtIndex(intermediateCertificates, i);
        if (item == NULL)
        {
            CFRelease(certificates);
            return NULL;
        }

        if (CFGetTypeID(item) == SecIdentityGetTypeID())
        {
            SecCertificateRef certificate = NULL;
            // CFArray returns const values, while the copy API takes a non-const opaque identity.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wcast-qual"
            OSStatus status = SecIdentityCopyCertificate((SecIdentityRef)item, &certificate);
#pragma clang diagnostic pop
            if (status != errSecSuccess)
            {
                CFRelease(certificates);
                return NULL;
            }
            CFArrayAppendValue(certificates, certificate);
            CFRelease(certificate);
        }
        else if (CFGetTypeID(item) == SecCertificateGetTypeID())
        {
            CFArrayAppendValue(certificates, item);
        }
        else
        {
            CFRelease(certificates);
            return NULL;
        }
    }

    sec_identity_t result = sec_identity_create_with_certificates((SecIdentityRef)identity, certificates);
    CFRelease(certificates);
    return result;
}

PALEXPORT void AppleCryptoNative_NwIdentityRelease(void* identity)
{
    sec_release((sec_identity_t)identity);
}

#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wunguarded-availability-new"

#define LOG_IMPL_(context, isError, ...) \
    do { \
        char buff[256]; \
        snprintf(buff, sizeof(buff), __VA_ARGS__); \
        _statusFunc(context, PAL_NwStatusUpdates_DebugLog, (size_t)(buff), (size_t)(isError), NULL); \
    } while (0)

#ifdef DEBUG
#define LOG_INFO(context, ...) LOG_IMPL_(context, 0, __VA_ARGS__)
#else
#define LOG_INFO(context, ...) do { (void)context; } while (0)
#endif

#define LOG_ERROR(context, ...) LOG_IMPL_(context, 1, __VA_ARGS__)

#define MANAGED_CONTEXT_KEY "GCHANDLE"
#define SESSION_QUEUE_KEY "SESSIONQUEUE"

@interface NwFramerSessionQueue : NSObject
@property(nonatomic, readonly, retain) dispatch_queue_t queue;
- (instancetype)initWithQueue:(dispatch_queue_t)queue;
@end

@implementation NwFramerSessionQueue
@synthesize queue = _queue;

- (instancetype)initWithQueue:(dispatch_queue_t)queue
{
    self = [super init];
    if (self != nil)
    {
        dispatch_retain(queue);
        _queue = queue;
    }
    return self;
}

- (void)dealloc
{
    dispatch_release(_queue);
    [super dealloc];
}
@end

static dispatch_queue_t FramerGetSessionQueue(nw_framer_t framer)
{
    nw_protocol_options_t framer_options = nw_framer_copy_options(framer);
    if (framer_options == NULL)
    {
        return NULL;
    }

    NwFramerSessionQueue* holder = nw_framer_options_copy_object_value(framer_options, SESSION_QUEUE_KEY);
    dispatch_queue_t queue = [holder queue];
    [holder release];
    nw_release(framer_options);

    return queue;
}

static void* FramerGetManagedContext(nw_framer_t framer)
{
    void* ptr = NULL;

    nw_protocol_options_t framer_options = nw_framer_copy_options(framer);
    assert(framer_options != NULL);

    NSNumber* num = nw_framer_options_copy_object_value(framer_options, MANAGED_CONTEXT_KEY);
    assert(num != NULL);
    [num getValue:&ptr];
    [num release];

    nw_release(framer_options);

    return ptr;
}

static void FramerOptionsSetManagedContext(nw_protocol_options_t framer_options, void* context)
{
    NSNumber *ref = [NSNumber numberWithLong:(long)context];
    nw_framer_options_set_object_value(framer_options, MANAGED_CONTEXT_KEY, ref);
    [ref release];
}

static void FramerOptionsSetSessionQueue(nw_protocol_options_t framer_options, dispatch_queue_t sessionQueue)
{
    // The options own the retain, including when setup fails before the framer starts.
    NwFramerSessionQueue* holder = [[NwFramerSessionQueue alloc] initWithQueue:sessionQueue];
    nw_framer_options_set_object_value(framer_options, SESSION_QUEUE_KEY, holder);
    [holder release];
}

static tls_protocol_version_t PalSslProtocolToTlsProtocolVersion(PAL_SslProtocol palProtocolId)
{
    switch (palProtocolId)
    {
        case PAL_SslProtocol_Tls13:
            return tls_protocol_version_TLSv13;
        case PAL_SslProtocol_Tls12:
            return tls_protocol_version_TLSv12;
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
        case PAL_SslProtocol_Tls11:
            return tls_protocol_version_TLSv11;
        case PAL_SslProtocol_Tls10:
            return tls_protocol_version_TLSv10;
        case tls_protocol_version_DTLSv10:
        default:
            break;
#pragma clang diagnostic pop
    }

    return (tls_protocol_version_t)0;
}


// Helper function to extract error information from nw_error_t
// Returns CFStringRef that needs to be released after use, or NULL if no CFString was created
static CFStringRef ExtractNetworkFrameworkError(nw_error_t error, PAL_NetworkFrameworkError* outError)
{
    if (error == NULL || outError == NULL)
    {
        if (outError != NULL)
        {
            outError->errorCode = 0;
            outError->errorDomain = 0;
            outError->errorMessage = NULL;
        }
        return NULL;
    }

    outError->errorCode = nw_error_get_error_code(error);
    nw_error_domain_t domain = nw_error_get_error_domain(error);
    outError->errorDomain = (int32_t)domain;

    if (domain == nw_error_domain_posix)
    {
        outError->errorMessage = strerror(outError->errorCode);
        return NULL;
    }

    // Get error message from CoreFoundation error if available
    CFStringRef descriptionToRelease = NULL;
    CFErrorRef cfError = nw_error_copy_cf_error(error);
    if (cfError != NULL)
    {
        CFStringRef description = CFErrorCopyDescription(cfError);
        if (description != NULL)
        {
            outError->errorMessage = CFStringGetCStringPtr(description, kCFStringEncodingUTF8);
            if (outError->errorMessage == NULL)
            {
                // If direct pointer access fails, we'll leave it as NULL
                CFRelease(description);
            }
            else
            {
                // We got a direct pointer, so we need to keep the CFString alive
                descriptionToRelease = description;
            }
        }
        CFRelease(cfError);
    }
    else
    {
        outError->errorMessage = NULL;
    }

    return descriptionToRelease;
}

// Build nw_parameters_t with our framer + TLS layered on top of UDP. The framer
// fully absorbs handshake/app data before it reaches the transport, so the choice
// of UDP is purely a vehicle for getting an nw_connection_t object — no packets
// ever traverse the network. UDP is used on both sides so the server's listener
// can be cancelled while keeping the delivered inbound connection alive
// (connectionless semantics mean the inbound has no upstream peer to depend on).
static nw_parameters_t BuildTlsParameters(int32_t isServer, void* context, const char* targetName, void* serverIdentity,
    const uint8_t* alpnBuffer, int alpnLength, PAL_SslProtocol minTlsProtocol, PAL_SslProtocol maxTlsProtocol,
    dispatch_queue_t sessionQueue, int32_t requireClientCert, int32_t allowRenegotiation, int32_t allowTlsResume)
{
    nw_parameters_t parameters = nw_parameters_create_secure_udp(
        NW_PARAMETERS_DISABLE_PROTOCOL, NW_PARAMETERS_DEFAULT_CONFIGURATION);

    if (!allowTlsResume)
    {
        // The TLS option alone does not prevent reuse of a session already in the shared cache.
        nw_privacy_context_t privacyContext = nw_privacy_context_create("com.dotnet.networkframework.no-resumption");
        if (privacyContext == NULL)
        {
            LOG_ERROR(context, "Failed to create an isolated TLS session cache");
            nw_release(parameters);
            return NULL;
        }

        nw_parameters_set_privacy_context(parameters, privacyContext);
        nw_release(privacyContext);
    }

    nw_protocol_options_t tls_options = nw_tls_create_options();
    sec_protocol_options_t sec_options = nw_tls_copy_sec_protocol_options(tls_options);
    sec_protocol_options_set_tls_renegotiation_enabled(sec_options, allowRenegotiation != 0);
    if (!allowTlsResume)
    {
        sec_protocol_options_set_tls_resumption_enabled(sec_options, false);
        sec_protocol_options_set_tls_tickets_enabled(sec_options, false);
    }

    if (!isServer && targetName != NULL)
    {
        sec_protocol_options_set_tls_server_name(sec_options, targetName);
    }

    if (isServer && requireClientCert)
    {
        // Without this the server never sends a CertificateRequest, so SslServerAuthenticationOptions
        // .ClientCertificateRequired would be silently ignored and the peer would stay unauthenticated.
        //
        // This is stricter than the other PALs. .NET treats ClientCertificateRequired as "request a
        // certificate and let RemoteCertificateValidationCallback decide", so a callback may accept a
        // client that sent none (SslPolicyErrors.RemoteCertificateNotAvailable). Network.framework
        // enforces the requirement itself and aborts the handshake with errSSLCertificateRequired
        // before any verify block runs, so there is no point at which managed code can accept the
        // absence. sec_protocol_options_set_peer_authentication_optional() expresses exactly the
        // semantics .NET wants, but it is declared API_UNAVAILABLE(macos, ios, watchos, tvos), and
        // per its own documentation it is disregarded whenever peer_authentication_required is set.
        //
        // Net effect: with Network.framework a server that requires a client certificate rejects a
        // client that provides none, even when the validation callback would have allowed it.
        sec_protocol_options_set_peer_authentication_required(sec_options, true);
    }

    if (isServer && serverIdentity != NULL)
    {
        sec_protocol_options_set_local_identity(sec_options, (sec_identity_t)serverIdentity);
    }

    tls_protocol_version_t version = PalSslProtocolToTlsProtocolVersion(minTlsProtocol);
    if ((int)version != 0)
    {
        LOG_INFO(context, "Min TLS version: %d", version);
        sec_protocol_options_set_min_tls_protocol_version(sec_options, version);
    }

    version = PalSslProtocolToTlsProtocolVersion(maxTlsProtocol);
    if ((int)version != 0)
    {
        LOG_INFO(context, "Max TLS version: %d", version);
        sec_protocol_options_set_max_tls_protocol_version(sec_options, version);
    }

    if (alpnBuffer != NULL)
    {
        int offset = 0;
        while (offset < alpnLength)
        {
            uint8_t length = alpnBuffer[offset];
            const char* alpn = (const char*) &alpnBuffer[offset + 1];
            LOG_INFO(context, "Appending ALPN: %s", alpn);
            sec_protocol_options_add_tls_application_protocol(sec_options, alpn);
            offset += length + 2;
        }
    }

    // Set up challenge block to detect when server requests client certificate
    sec_protocol_options_set_challenge_block(sec_options, ^(sec_protocol_metadata_t metadata, sec_protocol_challenge_complete_t complete)
    {
        // Extract acceptable issuers from metadata
        CFMutableArrayRef acceptableIssuers = NULL;

        if (metadata != NULL)
        {
            // Create array to hold distinguished names
            acceptableIssuers = CFArrayCreateMutable(NULL, 0, &kCFTypeArrayCallBacks);

            // Access distinguished names from the metadata
            sec_protocol_metadata_access_distinguished_names(metadata, ^(dispatch_data_t dn)
            {
                // Convert dispatch_data to CFData
                const void* dnBytes = NULL;
                size_t dnLength = 0;
                dispatch_data_t contiguousDN = dispatch_data_create_map(dn, &dnBytes, &dnLength);

                if (dnBytes != NULL && dnLength > 0)
                {
                    CFDataRef dnData = CFDataCreate(NULL, (const UInt8*)dnBytes, (CFIndex)dnLength);
                    if (dnData != NULL)
                    {
                        if (acceptableIssuers != NULL)
                        {
                            CFArrayAppendValue(acceptableIssuers, dnData);
                        }
                        CFRelease(dnData);
                    }
                }

                if (contiguousDN != NULL)
                {
                    dispatch_release(contiguousDN);
                }
            });
        }

        // Call the managed callback to get the client identity
        void* identity = _challengeFunc(context, acceptableIssuers);

        // Clean up
        if (acceptableIssuers != NULL)
        {
            CFRelease(acceptableIssuers);
        }

        // Managed code owns the identity through the connection lifetime.
        complete((sec_identity_t)identity);
    }, sessionQueue);

    // we accept all certificates here and we will do validation later
    sec_protocol_options_set_verify_block(sec_options, ^(sec_protocol_metadata_t metadata, sec_trust_t trust_ref, sec_protocol_verify_complete_t complete)
    {
        LOG_INFO(context, "Cert validation callback called");

        SecTrustRef chain = sec_trust_copy_ref(trust_ref);

        _statusFunc(context, PAL_NwStatusUpdates_CertificateAvailable, (size_t)chain, 0, NULL);

        (void)metadata;
        (void)trust_ref;
        complete(true);
    }, sessionQueue);

    nw_release(sec_options);

    nw_protocol_options_t framer_options = nw_framer_create_options(_framerDefinition);
    FramerOptionsSetManagedContext(framer_options, context);
    FramerOptionsSetSessionQueue(framer_options, sessionQueue);

    nw_protocol_stack_t protocol_stack = nw_parameters_copy_default_protocol_stack(parameters);
    nw_protocol_stack_prepend_application_protocol(protocol_stack, framer_options);
    nw_protocol_stack_prepend_application_protocol(protocol_stack, tls_options);

    nw_release(framer_options);
    nw_release(protocol_stack);
    nw_release(tls_options);

    return parameters;
}

// Forward declaration for server bootstrap.
static nw_connection_t CreateServerConnection(void* context, void* serverIdentity, const uint8_t* alpnBuffer, int alpnLength, int32_t requireClientCert,
    PAL_SslProtocol minTlsProtocol, PAL_SslProtocol maxTlsProtocol, int32_t allowRenegotiation, int32_t allowTlsResume);

PALEXPORT nw_connection_t AppleCryptoNative_NwConnectionCreate(int32_t isServer, void* context, char* targetName, const uint8_t * alpnBuffer, int alpnLength, PAL_SslProtocol minTlsProtocol, PAL_SslProtocol maxTlsProtocol, void* serverIdentity, int32_t requireClientCert, int32_t allowRenegotiation, int32_t allowTlsResume)
{
    if (isServer != 0)
    {
        return CreateServerConnection(context, serverIdentity, alpnBuffer, alpnLength, requireClientCert, minTlsProtocol, maxTlsProtocol, allowRenegotiation, allowTlsResume);
    }

    // Per-session serial queue targeting the concurrent root. NW serializes all
    // callbacks (state changes, framer events) for a single connection on this
    // queue, while distinct sessions run on different worker threads in parallel.
    dispatch_queue_t sessionQueue = dispatch_queue_create_with_target(
        "com.dotnet.networkframework.session", DISPATCH_QUEUE_SERIAL, _tlsQueue);

    nw_parameters_t parameters = BuildTlsParameters(0, context, targetName, NULL, alpnBuffer, alpnLength, minTlsProtocol, maxTlsProtocol, sessionQueue, 0, allowRenegotiation, allowTlsResume);
    if (parameters == NULL)
    {
        LOG_ERROR(context, "Failed to build TLS parameters");
        dispatch_release(sessionQueue);
        return NULL;
    }

    nw_connection_t connection = nw_connection_create(_endpoint, parameters);

    nw_release(parameters);

    if (connection == NULL)
    {
        LOG_ERROR(context, "Failed to create Network Framework connection");
        dispatch_release(sessionQueue);
        return NULL;
    }

    // Bind the queue to the connection so the caller's NwConnectionStart sees it.
    // The connection retains the queue; we drop our reference here.
    nw_connection_set_queue(connection, sessionQueue);
    dispatch_release(sessionQueue);

    return connection;
}

// Server-side bootstrap. Network.framework can only perform server-role TLS on a
// connection delivered by a listener, so we stand up an ephemeral UDP listener on
// 127.0.0.1 with our framer+TLS+identity stack, fire a single 1-byte UDP datagram
// from a plain BSD socket to provoke an inbound connection, then return that
// inbound connection. The framer above UDP swallows all TLS bytes (no input
// handler is wired, so the UDP transport never carries any real bytes), while
// managed code feeds the ClientHello via nw_framer_deliver_input.
//
// Because UDP is connectionless, the listener and the trigger socket can both
// be torn down immediately after the inbound is delivered — the inbound
// connection survives independently. Net cost: 1 fd per session (the inbound),
// vs the 3 fds (listener+TCP-trigger+inbound) we held alive previously.
static nw_connection_t CreateServerConnection(void* context, void* serverIdentity, const uint8_t* alpnBuffer, int alpnLength, int32_t requireClientCert,
    PAL_SslProtocol minTlsProtocol, PAL_SslProtocol maxTlsProtocol, int32_t allowRenegotiation, int32_t allowTlsResume)
{
    if (serverIdentity == NULL)
    {
        LOG_ERROR(context, "Server identity is required for server-side TLS");
        return NULL;
    }

    // Per-session serial queue (see client-side comment). The listener and the
    // inbound connection it delivers share this queue so that all callbacks for
    // this session are ordered, but separate sessions run in parallel.
    dispatch_queue_t sessionQueue = dispatch_queue_create_with_target(
        "com.dotnet.networkframework.session", DISPATCH_QUEUE_SERIAL, _tlsQueue);

    nw_parameters_t listenerParams = BuildTlsParameters(1, context, NULL, serverIdentity, alpnBuffer, alpnLength, minTlsProtocol, maxTlsProtocol, sessionQueue, requireClientCert, allowRenegotiation, allowTlsResume);
    if (listenerParams == NULL)
    {
        LOG_ERROR(context, "Failed to build server TLS parameters");
        dispatch_release(sessionQueue);
        return NULL;
    }

    // Bind the listener to 127.0.0.1 (loopback only) on an ephemeral port.
    nw_endpoint_t localEndpoint = nw_endpoint_create_host("127.0.0.1", "0");
    nw_parameters_set_local_endpoint(listenerParams, localEndpoint);
    nw_release(localEndpoint);

    nw_listener_t listener = nw_listener_create(listenerParams);
    nw_release(listenerParams);

    if (listener == NULL)
    {
        LOG_ERROR(context, "Failed to create server listener");
        dispatch_release(sessionQueue);
        return NULL;
    }

    __block nw_connection_t inbound = NULL;
    dispatch_semaphore_t inboundSem = dispatch_semaphore_create(0);
    dispatch_semaphore_t listenerReadySem = dispatch_semaphore_create(0);
    __block int listenerFailed = 0;

    nw_listener_set_queue(listener, sessionQueue);

    nw_listener_set_state_changed_handler(listener, ^(nw_listener_state_t state, nw_error_t error)
    {
        PAL_NetworkFrameworkError errorInfo;
        CFStringRef cfStringToRelease = ExtractNetworkFrameworkError(error, &errorInfo);
        LOG_INFO(context, "Listener state changed: %d, errorCode: %d", (int)state, errorInfo.errorCode);

        if (state == nw_listener_state_ready)
        {
            dispatch_semaphore_signal(listenerReadySem);
        }
        else if (state == nw_listener_state_failed || state == nw_listener_state_cancelled)
        {
            listenerFailed = 1;
            dispatch_semaphore_signal(listenerReadySem);
            dispatch_semaphore_signal(inboundSem);
        }

        if (cfStringToRelease != NULL)
        {
            CFRelease(cfStringToRelease);
        }
    });

    nw_listener_set_new_connection_handler(listener, ^(nw_connection_t conn)
    {
        if (inbound == NULL)
        {
            // Inherit the same per-session serial queue so framer/state callbacks
            // for the inbound stay ordered with respect to the listener's setup.
            nw_connection_set_queue(conn, sessionQueue);
            inbound = conn;
            nw_retain(inbound);
            dispatch_semaphore_signal(inboundSem);
        }
        // Any subsequent inbound connections are ignored (we should only ever get one).
    });

    nw_listener_start(listener);

    // Wait for the listener to bind to a real port (or fail).
    if (dispatch_semaphore_wait(listenerReadySem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC)) != 0 || listenerFailed)
    {
        LOG_ERROR(context, "Listener failed to become ready");
        nw_listener_cancel(listener);
        nw_release(listener);
        dispatch_release(inboundSem);
        dispatch_release(listenerReadySem);
        dispatch_release(sessionQueue);
        return NULL;
    }

    uint16_t port = nw_listener_get_port(listener);
    if (port == 0)
    {
        LOG_ERROR(context, "Listener has no port");
        nw_listener_cancel(listener);
        nw_release(listener);
        dispatch_release(inboundSem);
        dispatch_release(listenerReadySem);
        dispatch_release(sessionQueue);
        return NULL;
    }

    // Fire a single 1-byte UDP datagram from a plain BSD socket to provoke the
    // listener into minting a new connection. The socket is closed immediately —
    // UDP is connectionless so the listener-side inbound is unaffected.
    int triggerFd = socket(AF_INET, SOCK_DGRAM, 0);
    if (triggerFd < 0)
    {
        LOG_ERROR(context, "Failed to create trigger socket (errno=%d)", errno);
        nw_listener_cancel(listener);
        nw_release(listener);
        dispatch_release(inboundSem);
        dispatch_release(listenerReadySem);
        dispatch_release(sessionQueue);
        return NULL;
    }

    struct sockaddr_in addr;
    memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons(port);
    inet_pton(AF_INET, "127.0.0.1", &addr.sin_addr);
    uint8_t triggerByte = 0;
    ssize_t sent = sendto(triggerFd, &triggerByte, sizeof(triggerByte), 0, (struct sockaddr*)&addr, sizeof(addr));
    close(triggerFd);
    if (sent != (ssize_t)sizeof(triggerByte))
    {
        LOG_ERROR(context, "Trigger sendto failed (errno=%d)", errno);
        nw_listener_cancel(listener);
        nw_release(listener);
        dispatch_release(inboundSem);
        dispatch_release(listenerReadySem);
        dispatch_release(sessionQueue);
        return NULL;
    }

    // Wait for the listener to deliver the inbound connection.
    if (dispatch_semaphore_wait(inboundSem, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC)) != 0 || inbound == NULL)
    {
        LOG_ERROR(context, "Inbound connection not delivered");
        nw_listener_cancel(listener);
        nw_release(listener);
        dispatch_release(inboundSem);
        dispatch_release(listenerReadySem);
        dispatch_release(sessionQueue);
        return NULL;
    }

    // Listener is no longer needed: the inbound is independent because UDP is
    // connectionless. Cancelling here releases the listener fd while the
    // inbound continues to live on its own kernel UDP socket. The session queue
    // remains retained by the inbound connection.
    nw_listener_cancel(listener);
    nw_release(listener);
    dispatch_release(inboundSem);
    dispatch_release(listenerReadySem);
    dispatch_release(sessionQueue);

    return inbound;
}

// This writes encrypted TLS frames to the safe handle. It is executed on NW Thread pool
static nw_framer_output_handler_t framer_output_handler = ^(nw_framer_t framer, nw_framer_message_t message, size_t message_length, bool is_complete)
{
    void* context = FramerGetManagedContext(framer);
    size_t size = message_length;

    nw_framer_parse_output(framer, 1, message_length, NULL, ^size_t(uint8_t *buffer, size_t buffer_length, bool is_complete2)
    {
        (_writeFunc)(context, buffer, buffer_length);
        (void)is_complete2;
        (void)message;
        return buffer_length;
    });

    (void)is_complete;
};

static nw_framer_stop_handler_t framer_stop_handler = ^bool(nw_framer_t framer)
{
    (void)framer;
    return TRUE;
};

// This is called when connection start to set up framer
static nw_framer_start_handler_t framer_start = ^nw_framer_start_result_t(nw_framer_t framer)
{
    assert(_statusFunc != NULL);

    void* context = FramerGetManagedContext(framer);

    // Notify managed code with framer reference so we can submit to it directly.
    (_statusFunc)(context, PAL_NwStatusUpdates_FramerStart, (size_t)framer, 0, NULL);

    nw_framer_set_output_handler(framer, framer_output_handler);

    nw_framer_set_stop_handler(framer, framer_stop_handler);

    return nw_framer_start_result_ready;
};


// this takes encrypted input from underlying stream and feeds it to nw_connection.
PALEXPORT int32_t AppleCryptoNative_NwFramerDeliverInput(nw_framer_t framer, void* context, const uint8_t* buffer, int bufferLength, CompletionCallback completionCallback)
{
    assert(framer != NULL);
    if (framer == NULL)
    {
        LOG_ERROR(context, "NwFramerDeliverInput called with NULL framer");
        return -1;
    }

    nw_framer_message_t message = nw_framer_message_create(framer);

    // There is a race condition when connection can fail or be canceled and if it does we fail to create the message here.
    if (message == NULL)
    {
        LOG_ERROR(context, "NwFramerDeliverInput failed to create message");
        return -1;
    }

    nw_framer_async(framer, ^(void)
    {
        nw_framer_deliver_input(framer, buffer, (size_t)bufferLength, message, bufferLength > 0 ? FALSE : TRUE);

        // Use the connection's queue to observe state changes already queued by delivery.
        // TLS processing can continue asynchronously, so the managed handshake read still
        // needs cancellation and must preserve any bytes it consumed before cancellation.
        dispatch_queue_t sessionQueue = FramerGetSessionQueue(framer);
        if (sessionQueue != NULL)
        {
            dispatch_async(sessionQueue, ^(void)
            {
                completionCallback(context, NULL);
                nw_release(message);
            });
        }
        else
        {
            completionCallback(context, NULL);
            nw_release(message);
        }
    });

    return 0;
}

// This starts TLS handshake. For client, it will produce ClientHello and call output handler (on thread pool)
// important part here is the context handler that will get asynchronous notifications about progress.
PALEXPORT int AppleCryptoNative_NwConnectionStart(nw_connection_t connection, void* context)
{
    if (connection == NULL)
    {
        LOG_ERROR(context, "NwConnectionStart called with NULL connection");
        return -1;
    }

    nw_connection_set_state_changed_handler(connection, ^(nw_connection_state_t status, nw_error_t error)
    {
        PAL_NetworkFrameworkError errorInfo;
        CFStringRef cfStringToRelease = ExtractNetworkFrameworkError(error, &errorInfo);
        LOG_INFO(context, "Connection context changed: %d, errorCode: %d", (int)status, errorInfo.errorCode);
        switch (status)
        {
            case nw_connection_state_preparing:
            case nw_connection_state_waiting:
            case nw_connection_state_failed:
            {
                if (errorInfo.errorCode != 0 || status == nw_connection_state_failed)
                {
                    (_statusFunc)(context, PAL_NwStatusUpdates_ConnectionFailed, 0, 0, &errorInfo);
                }
            }
            break;
            case nw_connection_state_ready:
            {
                (_statusFunc)(context, PAL_NwStatusUpdates_HandshakeFinished, 0, 0, NULL);
            }
            break;
            case nw_connection_state_cancelled:
            {
                (_statusFunc)(context, PAL_NwStatusUpdates_ConnectionCancelled, 0, 0, NULL);
            }
            break;
            case nw_connection_state_invalid:
            {
                (_statusFunc)(context, PAL_NwStatusUpdates_UnknownError, 0, 0, NULL);
            }
            break;
        }

        // Release CFString if we created one
        if (cfStringToRelease != NULL)
        {
            CFRelease(cfStringToRelease);
        }
    });

    // Queue was assigned at create time (per-session serial queue targeting the
    // concurrent root) so handshake/state callbacks for this connection are
    // ordered, while sessions run in parallel.
    nw_connection_start(connection);

    return 0;
}

// This will start connection cleanup
PALEXPORT void AppleCryptoNative_NwConnectionCancel(nw_connection_t connection)
{
    nw_connection_cancel(connection);
}

// this is used by encrypt. We write plain text to the connection and it will be handound out encrypted via output handler
PALEXPORT void AppleCryptoNative_NwConnectionSend(nw_connection_t connection, void* context, uint8_t* buffer, int length, CompletionCallback completionCallback)
{
    dispatch_data_t data = dispatch_data_create(buffer, (size_t)length, _inputQueue, ^()
    {
        // we specify empty destructor instead of DISPATCH_DATA_DESTRUCTOR_DEFAULT to avoid creating
        // an internal copy of the data. The caller ensures the buffer is valid until we call completionCallback.
    });

    nw_connection_send(connection, data, NW_CONNECTION_DEFAULT_MESSAGE_CONTEXT, FALSE, ^(nw_error_t error)
    {
        PAL_NetworkFrameworkError errorInfo;
        CFStringRef cfStringToRelease = ExtractNetworkFrameworkError(error, &errorInfo);
        completionCallback(context, error != NULL ? &errorInfo : NULL);

        // Release CFString if we created one
        if (cfStringToRelease != NULL)
        {
            CFRelease(cfStringToRelease);
        }
    });

    // Release our reference to dispatch_data - nw_connection_send retains it
    dispatch_release(data);
}

// This is used by decrypt. We feed data in via AppleCryptoNative_NwProcessInputData and we try to read from the connection.
PALEXPORT void AppleCryptoNative_NwConnectionReceive(nw_connection_t connection, void* context, uint32_t length, ReadCompletionCallback readCompletionCallback)
{
    nw_connection_receive(connection, 0, length, ^(dispatch_data_t content, nw_content_context_t ctx, bool is_complete, nw_error_t error)
    {
        PAL_NetworkFrameworkError errorInfo;

        if (error != NULL)
        {
            CFStringRef cfStringToRelease = ExtractNetworkFrameworkError(error, &errorInfo);
            readCompletionCallback(context, &errorInfo, NULL, 0);

            // Release CFString if we created one
            if (cfStringToRelease != NULL)
            {
                CFRelease(cfStringToRelease);
            }
            return;
        }

        if (content != NULL)
        {
            const void *buffer;
            size_t bufferLength;
            dispatch_data_t tmp = dispatch_data_create_map(content, &buffer, &bufferLength);
            readCompletionCallback(context, NULL, (const uint8_t*)buffer, bufferLength);
            dispatch_release(tmp);
            return;
         }

         if (is_complete || content == NULL)
         {
            readCompletionCallback(context, NULL, NULL, 0);
            return;
         }

        (void)ctx;
    });
}

static bool TryCopyMetadataString(const char* source, char* destination, int32_t* destinationLength)
{
    int32_t destinationCapacity = *destinationLength;
    *destinationLength = 0;

    if (source == NULL)
    {
        return true;
    }

    size_t sourceLength = strlen(source);
    if (destinationCapacity <= 0 || sourceLength >= (size_t)destinationCapacity)
    {
        return false;
    }

    memcpy(destination, source, sourceLength);
    destination[sourceLength] = '\0';
    *destinationLength = (int32_t)sourceLength;
    return true;
}

// This will get TLS details after handshake is finished
PALEXPORT int32_t AppleCryptoNative_GetConnectionInfo(nw_connection_t connection, void* context, PAL_SslProtocol* protocol, uint16_t* pCipherSuiteOut, char* negotiatedAlpn, int32_t* negotiatedAlpnLength, char* serverName, int32_t* serverNameLength)
{
    nw_protocol_metadata_t meta = nw_connection_copy_protocol_metadata(connection, _tlsDefinition);

    if (meta == NULL)
    {
        LOG_ERROR(context, "nw_connection_copy_protocol_metadata returned null");
        return -1;
    }

    sec_protocol_metadata_t secMeta = nw_tls_copy_sec_protocol_metadata(meta);

    const char* alpn = sec_protocol_metadata_get_negotiated_protocol(secMeta);
    if (!TryCopyMetadataString(alpn, negotiatedAlpn, negotiatedAlpnLength))
    {
        LOG_ERROR(context, "Negotiated ALPN exceeds the supplied buffer");
        nw_release(meta);
        sec_release(secMeta);
        return -1;
    }

#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    const char* negotiatedServerName = sec_protocol_metadata_get_server_name(secMeta);
#pragma clang diagnostic pop
    if (!TryCopyMetadataString(negotiatedServerName, serverName, serverNameLength))
    {
        LOG_ERROR(context, "Server name exceeds the supplied buffer");
        nw_release(meta);
        sec_release(secMeta);
        return -1;
    }

    tls_protocol_version_t version = sec_protocol_metadata_get_negotiated_tls_protocol_version(secMeta);
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    switch (version)
    {
        case tls_protocol_version_TLSv10:
            *protocol = PAL_SslProtocol_Tls10;
            break;
        case tls_protocol_version_TLSv11:
            *protocol = PAL_SslProtocol_Tls11;
            break;
        case tls_protocol_version_TLSv12:
            *protocol = PAL_SslProtocol_Tls12;
            break;
        case tls_protocol_version_TLSv13:
            *protocol = PAL_SslProtocol_Tls13;
            break;
        case tls_protocol_version_DTLSv10:
        case tls_protocol_version_DTLSv12:
        default:
            *protocol = PAL_SslProtocol_None;
            break;
    }
#pragma clang diagnostic pop

    *pCipherSuiteOut = sec_protocol_metadata_get_negotiated_tls_ciphersuite(secMeta);

    nw_release(meta);
    sec_release(secMeta);
    return 0;
}

PALEXPORT int32_t AppleCryptoNative_NwCopyPeerCertificates(nw_connection_t connection, void* context, CFArrayRef* certificatesOut)
{
    *certificatesOut = NULL;
    nw_protocol_metadata_t metadata = nw_connection_copy_protocol_metadata(connection, _tlsDefinition);
    if (metadata == NULL)
    {
        LOG_ERROR(context, "nw_connection_copy_protocol_metadata returned null");
        return errSecInternalComponent;
    }

    sec_protocol_metadata_t tlsMetadata = nw_tls_copy_sec_protocol_metadata(metadata);
    nw_release(metadata);
    if (tlsMetadata == NULL)
    {
        LOG_ERROR(context, "nw_tls_copy_sec_protocol_metadata returned null");
        return errSecInternalComponent;
    }

    CFMutableArrayRef certificates = CFArrayCreateMutable(NULL, 0, &kCFTypeArrayCallBacks);
    if (certificates == NULL)
    {
        sec_release(tlsMetadata);
        return errSecAllocate;
    }

    sec_protocol_metadata_access_peer_certificate_chain(tlsMetadata, ^(sec_certificate_t certificate)
    {
        SecCertificateRef cert = sec_certificate_copy_ref(certificate);
        CFArrayAppendValue(certificates, cert);
        CFRelease(cert);
    });
    sec_release(tlsMetadata);

    *certificatesOut = certificates;
    return 0;
}

// this is called once to set everything up
PALEXPORT int32_t AppleCryptoNative_Init(StatusUpdateCallback statusFunc, WriteCallback writeFunc, ChallengeCallback challengeFunc)
{
    assert(statusFunc != NULL);
    assert(writeFunc != NULL);

    _writeFunc = writeFunc;
    _statusFunc = statusFunc;
    _challengeFunc = challengeFunc;
    _framerDefinition = nw_framer_create_definition("com.dotnet.networkframework.tlsframer",
        NW_FRAMER_CREATE_FLAGS_DEFAULT, framer_start);
    _tlsDefinition = nw_protocol_copy_tls_definition();
    _tlsQueue = dispatch_queue_create("com.dotnet.networkframework.tlsqueue",
        dispatch_queue_attr_make_with_qos_class(DISPATCH_QUEUE_CONCURRENT, QOS_CLASS_USER_INITIATED, 0));
    _inputQueue = _tlsQueue;

    // The endpoint values (127.0.0.1:42) are arbitrary - they just need to be
    // syntactically and semantically valid since the connection is never established.
    _endpoint = nw_endpoint_create_host("127.0.0.1", "42");

    return 0;
}
