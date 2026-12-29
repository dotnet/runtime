// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Formats.Asn1;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Xunit;

namespace System.Security.Cryptography.X509Certificates.Tests.Common
{
    internal sealed class RevocationResponder : IDisposable
    {
        private static readonly bool s_traceEnabled =
            Environment.GetEnvironmentVariable("TRACE_REVOCATION_RESPONSE") != null;

        private static readonly byte[] s_invalidResponse =
            "<html><marquee>The server is down for maintenence.</marquee></html>"u8.ToArray();

        private readonly HttpListener _listener;

        private readonly Dictionary<string, CertificateAuthority> _aiaPaths =
            new Dictionary<string, CertificateAuthority>();

        private readonly Dictionary<string, CertificateAuthority> _crlPaths
            = new Dictionary<string, CertificateAuthority>();

        private readonly List<(string, CertificateAuthority)> _ocspAuthorities =
            new List<(string, CertificateAuthority)>();

        public string UriPrefix { get; }

        // RawUrl includes the listener's path prefix, so request paths start after the URI authority.
        private int RequestPathStart => UriPrefix.IndexOf('/', UriPrefix.IndexOf("://", StringComparison.Ordinal) + 3);

        public RespondKind RespondKind { get; set; }
        public AiaResponseKind AiaResponseKind { get; set; }

        public TimeSpan ResponseDelay { get; set; }
        public DelayedActionsFlag DelayedActions { get; set; }

        private RevocationResponder(HttpListener listener, string uriPrefix)
        {
            _listener = listener;
            UriPrefix = uriPrefix;
        }

        public void Dispose()
        {
            _listener.Close();
        }

        internal void AddCertificateAuthority(CertificateAuthority authority)
        {
            if (authority.AiaHttpUri != null && authority.AiaHttpUri.StartsWith(UriPrefix))
            {
                string path = authority.AiaHttpUri.Substring(RequestPathStart);
                Trace($"Adding AIA path : {path}");
                _aiaPaths.Add(path, authority);
            }

            if (authority.CdpUri != null && authority.CdpUri.StartsWith(UriPrefix))
            {
                string path = authority.CdpUri.Substring(RequestPathStart);
                Trace($"Adding CRL path : {path}");
                _crlPaths.Add(path, authority);
            }

            if (authority.OcspUri != null && authority.OcspUri.StartsWith(UriPrefix))
            {
                string path = authority.OcspUri.Substring(RequestPathStart);
                Trace($"Adding OCSP path : {path}");
                _ocspAuthorities.Add((path, authority));
            }
        }

        // Every work item here is queued with preferLocal: false. The accept loop blocks its
        // thread pool thread in GetContext for as long as the listener lives, so a work item put
        // in that thread's local queue can only run when another worker steals it, and workers
        // steal only after the global queue is empty. While a busy test process keeps the global
        // queue non-empty, a request queued locally waits until the chain builder's fetch timeout
        // (3 seconds in trustd on macOS) and the chain reports RevocationStatusUnknown instead
        // of Revoked.
        private void HandleRequests()
        {
            ThreadPool.QueueUserWorkItem(
                state =>
                {
                    while (state._listener.IsListening)
                    {
                        state.HandleRequest();
                    }
                },
                this,
                preferLocal: false);
        }

        internal void HandleRequest()
        {
            HttpListenerContext context = null;

            try
            {
                context = _listener.GetContext();
            }
            catch (Exception)
            {
            }

            if (context != null)
            {
                ThreadPool.QueueUserWorkItem(
                    state => HandleRequest(state),
                    context,
                    preferLocal: false);
            }
        }

        internal async Task HandleRequestAsync()
        {
            HttpListenerContext context = null;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception)
            {
            }

            if (context != null)
            {
                ThreadPool.QueueUserWorkItem(
                    state => HandleRequest(state),
                    context,
                    preferLocal: false);
            }
        }

        internal void HandleRequest(HttpListenerContext context)
        {
            bool responded = false;
            try
            {
                Trace($"{context.Request.HttpMethod} {context.Request.RawUrl} (HTTP {context.Request.ProtocolVersion})");
                HandleRequest(context, ref responded);
            }
            catch (Exception e)
            {
                try
                {
                    if (!responded && context != null)
                    {
                        context.Response.StatusCode = 500;
                        context.Response.StatusDescription = "Internal Server Error";
                        context.Response.Close();

                        Trace($"Sent 500 due to exception on {context.Request.HttpMethod} {context.Request.RawUrl}");
                        Trace(e.ToString());
                    }
                }
                catch (Exception)
                {
                }

                return;
            }

            if (!responded)
            {
                Trace($"404 for {context.Request.HttpMethod} {context.Request.RawUrl}");

                try
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                }
                catch (Exception)
                {
                }
            }
        }

        private void HandleRequest(HttpListenerContext context, ref bool responded)
        {
            CertificateAuthority authority;
            string url = context.Request.RawUrl;

            if (_aiaPaths.TryGetValue(url, out authority))
            {
                if (DelayedActions.HasFlag(DelayedActionsFlag.Aia))
                {
                    Trace($"Delaying response by {ResponseDelay}.");
                    Thread.Sleep(ResponseDelay);
                }

                byte[] certData = RespondKind switch
                {
                    RespondKind.Empty => Array.Empty<byte>(),
                    RespondKind.Invalid => s_invalidResponse,
                    _ => GetCertDataForAiaResponseKind(AiaResponseKind, authority),
                };

                responded = true;
                context.Response.StatusCode = 200;
                context.Response.ContentType = AiaResponseKindToContentType(AiaResponseKind);
                context.Response.Close(certData, willBlock: true);
                Trace($"Responded with {certData.Length}-byte {AiaResponseKind} from {authority.SubjectName}.");
                return;
            }

            if (_crlPaths.TryGetValue(url, out authority))
            {
                if (DelayedActions.HasFlag(DelayedActionsFlag.Crl))
                {
                    Trace($"Delaying response by {ResponseDelay}.");
                    Thread.Sleep(ResponseDelay);
                }

                byte[] crl = RespondKind switch
                {
                    RespondKind.Empty => Array.Empty<byte>(),
                    RespondKind.Invalid => s_invalidResponse,
                    _ => authority.GetCrl(),
                };

                responded = true;
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/pkix-crl";
                context.Response.Close(crl, willBlock: true);
                Trace($"Responded with {crl.Length}-byte CRL from {authority.SubjectName}.");
                return;
            }

            string prefix;

            foreach (var tuple in _ocspAuthorities)
            {
                (prefix, authority) = tuple;

                if (url.StartsWith(prefix))
                {
                    byte[] reqBytes;
                    if (TryGetOcspRequestBytes(context.Request, prefix, out reqBytes))
                    {
                        ReadOnlyMemory<byte> certId;
                        ReadOnlyMemory<byte> nonce;
                        try
                        {
                            DecodeOcspRequest(reqBytes, out certId, out nonce);
                        }
                        catch (Exception e)
                        {
                            Trace($"OcspRequest Decode failed ({url}) - {e}");
                            context.Response.StatusCode = 400;
                            context.Response.Close();
                            return;
                        }

                        byte[] ocspResponse = RespondKind switch
                        {
                            RespondKind.Empty => Array.Empty<byte>(),
                            RespondKind.Invalid => s_invalidResponse,
                            _ => authority.BuildOcspResponse(certId, nonce),
                        };

                        if (DelayedActions.HasFlag(DelayedActionsFlag.Ocsp))
                        {
                            Trace($"Delaying response by {ResponseDelay}.");
                            Thread.Sleep(ResponseDelay);
                        }

                        responded = true;
                        context.Response.StatusCode = 200;
                        context.Response.StatusDescription = "OK";
                        context.Response.ContentType = "application/ocsp-response";
                        context.Response.Close(ocspResponse, willBlock: true);

                        if (authority.HasOcspDelegation)
                        {
                            Trace($"OCSP Response: {ocspResponse.Length} bytes from {authority.SubjectName} delegated to {authority.OcspResponderSubjectName}");
                        }
                        else
                        {
                            Trace($"OCSP Response: {ocspResponse.Length} bytes from {authority.SubjectName}");
                        }

                        return;
                    }
                }
            }
        }

        internal static RevocationResponder CreateAndListen()
        {
            HttpListener listener = OpenListener(out string uriPrefix);

            RevocationResponder responder = new RevocationResponder(listener, uriPrefix);
            responder.HandleRequests();
            return responder;
        }

        private static HttpListener OpenListener(out string uriPrefix)
        {
            // Starting in Apple OS 26.7, trustd enforces SSRF port filtering (only ports 80 and 8080
            // are allowed) and literal IP blocking; it also keys failed OCSP fetch backoff by host,
            // not port. Unique .localhost hostnames require the native resolver support in Apple OS 26+.
            if (PlatformDetection.IsApplePlatform26OrLater)
            {
                return OpenTrustdAllowedListener(() => $"{Guid.NewGuid():N}.localhost", () => "/", out uriPrefix);
            }

            // macOS 15.8 trustd also skips AIA and OCSP fetches to literal IPs and random ports, but it can't
            // resolve unique .localhost hostnames. Use localhost and isolate responders by path instead.
            if (OperatingSystem.IsMacOSVersionAtLeast(15, 8))
            {
                return OpenTrustdAllowedListener(() => "localhost", () => $"/{Guid.NewGuid():N}/", out uriPrefix);
            }

            while (true)
            {
                int port = RandomNumberGenerator.GetInt32(41000, 42000);

                if (TryStartListener("127.0.0.1", port, "/", out uriPrefix, out HttpListener listener, out _))
                {
                    return listener;
                }
            }
        }

        private static HttpListener OpenTrustdAllowedListener(Func<string> getHost, Func<string> getPath, out string uriPrefix)
        {
            const int AllowedApplePort = 8080;
            const int FallbackAllowedApplePort = 80;
            Exception port8080Exception = null;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(100);
                }

                if (TryStartListener(getHost(), AllowedApplePort, getPath(), out uriPrefix, out HttpListener listener, out port8080Exception))
                {
                    return listener;
                }
            }

            if (TryStartListener(getHost(), FallbackAllowedApplePort, getPath(), out uriPrefix, out HttpListener fallbackListener, out _))
            {
                return fallbackListener;
            }

            throw new InvalidOperationException(
                $"Failed to bind trustd-allowed ports ({AllowedApplePort} or {FallbackAllowedApplePort}) for {nameof(RevocationResponder)} on {RuntimeInformation.OSDescription}. Ensure port {AllowedApplePort} is not in use by another process.",
                port8080Exception);
        }

        private static bool TryStartListener(string host, int port, string path, out string uriPrefix, out HttpListener listener, out Exception error)
        {
            uriPrefix = $"http://{host}:{port}{path}";
            listener = new HttpListener();
            listener.Prefixes.Add(uriPrefix);
            listener.IgnoreWriteExceptions = true;

            try
            {
                listener.Start();
                Trace($"Listening at {uriPrefix}");
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                listener.Close();
                listener = null;
                error = ex;
                return false;
            }
        }

        private static string AiaResponseKindToContentType(AiaResponseKind kind)
        {
            if (kind == AiaResponseKind.Cert)
            {
                return "application/pkix-cert";
            }
            else if (kind == AiaResponseKind.Pkcs12)
            {
                return "application/x-pkcs12";
            }
            else
            {
                Assert.Fail($"Unknown value AiaResponseKind.`{kind}`.");
                return null;
            }
        }

        private static byte[] GetCertDataForAiaResponseKind(AiaResponseKind kind, CertificateAuthority authority)
        {
            if (kind == AiaResponseKind.Cert)
            {
                return authority.GetCertData();
            }
            else if (kind == AiaResponseKind.Pkcs12)
            {
                using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(authority.GetCertData());
                return cert.Export(X509ContentType.Pkcs12);
            }
            else
            {
                Assert.Fail($"Unknown value AiaResponseKind.`{kind}`.");
                return null;
            }
        }

        private static bool TryGetOcspRequestBytes(HttpListenerRequest request, string prefix, out byte[] requestBytes)
        {
            requestBytes = null;
            try
            {
                if (request.HttpMethod == "GET")
                {
                    string base64 = HttpUtility.UrlDecode(request.RawUrl.Substring(prefix.Length + 1));
                    requestBytes = Convert.FromBase64String(base64);
                    return true;
                }
                else if (request.HttpMethod == "POST" && request.ContentType == "application/ocsp-request")
                {
                    using (System.IO.Stream stream = request.InputStream)
                    {
                        requestBytes = new byte[request.ContentLength64];
                        int read = stream.Read(requestBytes, 0, requestBytes.Length);
                        System.Diagnostics.Debug.Assert(read == requestBytes.Length);
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                Trace($"Failed to get OCSP request bytes ({request.RawUrl}) - {e}");
            }

            return false;
        }

        private static void DecodeOcspRequest(
            byte[] requestBytes,
            out ReadOnlyMemory<byte> certId,
            out ReadOnlyMemory<byte> nonceExtension)
        {
            Asn1Tag context0 = new Asn1Tag(TagClass.ContextSpecific, 0);
            Asn1Tag context1 = new Asn1Tag(TagClass.ContextSpecific, 1);

            AsnReader reader = new AsnReader(requestBytes, AsnEncodingRules.DER);
            AsnReader request = reader.ReadSequence();
            reader.ThrowIfNotEmpty();

            AsnReader tbsRequest = request.ReadSequence();

            if (request.HasData)
            {
                // Optional signature
                request.ReadEncodedValue();
                request.ThrowIfNotEmpty();
            }

            // Only v1(0) is supported, and it shouldn't be written per DER.
            // But Apple writes it anyways, so let's go ahead and be lenient.
            if (tbsRequest.PeekTag().HasSameClassAndValue(context0))
            {
                AsnReader versionReader = tbsRequest.ReadSequence(context0);

                if (!versionReader.TryReadInt32(out int version) || version != 0)
                {
                    throw new CryptographicException("ASN1 corrupted data");
                }

                versionReader.ThrowIfNotEmpty();
            }

            if (tbsRequest.PeekTag().HasSameClassAndValue(context1))
            {
                tbsRequest.ReadEncodedValue();
            }

            AsnReader requestList = tbsRequest.ReadSequence();
            AsnReader requestExtensions = null;

            if (tbsRequest.HasData)
            {
                AsnReader requestExtensionsWrapper = tbsRequest.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 2));
                requestExtensions = requestExtensionsWrapper.ReadSequence();
                requestExtensionsWrapper.ThrowIfNotEmpty();
            }

            tbsRequest.ThrowIfNotEmpty();

            AsnReader firstRequest = requestList.ReadSequence();
            requestList.ThrowIfNotEmpty();

            certId = firstRequest.ReadEncodedValue();

            if (firstRequest.HasData)
            {
                firstRequest.ReadSequence(context0);
            }

            firstRequest.ThrowIfNotEmpty();

            nonceExtension = default;

            if (requestExtensions != null)
            {
                while (requestExtensions.HasData)
                {
                    ReadOnlyMemory<byte> wholeExtension = requestExtensions.PeekEncodedValue();
                    AsnReader extension = requestExtensions.ReadSequence();

                    if (extension.ReadObjectIdentifier() == "1.3.6.1.5.5.7.48.1.2")
                    {
                        nonceExtension = wholeExtension;
                    }
                }
            }
        }

        internal void Stop() => _listener.Stop();

        private static void Trace(string trace)
        {
            if (s_traceEnabled)
            {
                Console.WriteLine(trace);
            }
        }
    }

    public enum DelayedActionsFlag : byte
    {
        None = 0,
        Ocsp = 0b1,
        Crl = 0b10,
        Aia = 0b100,
        All = 0b11111111
    }

    public enum AiaResponseKind
    {
        Cert = 0,
        Pkcs12 = 1,
    }

    public enum RespondKind
    {
        Normal = 0,
        Empty = 1,
        Invalid = 2,
    }
}
