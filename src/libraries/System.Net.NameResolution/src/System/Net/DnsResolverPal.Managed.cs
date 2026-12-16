// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    // Managed stub-resolver implementation of the DNS PAL for Unix platforms.
    //
    // Builds and parses DNS wire messages and talks to the configured servers over
    // UDP (with TCP fallback on truncation). Sockets are reached through the DnsSocket
    // reflection wrapper because System.Net.NameResolution cannot statically reference
    // System.Net.Sockets (that would create a shared-framework dependency cycle, since
    // Sockets already depends on NameResolution). When no servers are configured, the
    // system servers from /etc/resolv.conf are used.
    //
    // Each entry point takes a `bool async` flag. When async is false the underlying
    // socket operations are issued synchronously (blocking) and the returned Task is
    // already completed, so the synchronous public entry points can unwrap it without
    // blocking a thread pool thread.
    internal static partial class DnsResolverPal
    {
        // Maximum UDP DNS message size without EDNS0 (RFC 1035 §4.2.1).
        private const int MaxUdpResponseSize = 512;

        // Maximum TCP DNS message size, bounded by the 2-byte length prefix (RFC 1035 §4.2.2).
        private const int MaxTcpResponseSize = ushort.MaxValue;

        // Default per-attempt timeout and retry count (DnsResolverOptions exposes only Servers).
        private static readonly TimeSpan s_queryTimeout = TimeSpan.FromSeconds(3);
        private const int MaxRetries = 2;

        // ---- Public PAL entry points (one per record type) ----

        // Validates the configured DNS servers. The managed resolver honors custom ports
        // and per-server address families (each query targets its server's endpoint over a
        // socket of the matching family), so unlike the Windows PAL it accepts non-default
        // ports and mixed IPv4/IPv6 lists. Only address families it can open a socket for
        // (InterNetwork / InterNetworkV6) are supported.
        public static void ValidateServers(IPEndPoint[] servers)
        {
            if (servers.Length == 0 && OperatingSystem.IsAndroid())
            {
                // With no explicit servers the resolver falls back to the system configuration,
                // which on Android cannot be read: there is no accessible /etc/resolv.conf and
                // IPInterfaceProperties.DnsAddresses is unsupported there for the same reason.
                // Rather than silently querying an unreachable fallback address, reject the
                // configuration up front. See https://github.com/dotnet/runtime/issues/132212.
                throw new PlatformNotSupportedException(SR.net_dns_system_servers_not_supported);
            }

            foreach (IPEndPoint server in servers)
            {
                if (server.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                {
                    throw new ArgumentException(SR.net_dns_unsupported_address_family, nameof(DnsResolverOptions.Servers));
                }
            }
        }

        public static async Task<DnsResult<AddressRecord>> ResolveAddresses(IList<IPEndPoint> servers, bool async, string name, AddressFamily addressFamily, CancellationToken cancellationToken)
        {
            DnsRecordType qtype = addressFamily switch
            {
                AddressFamily.InterNetwork => DnsRecordType.A,
                AddressFamily.InterNetworkV6 => DnsRecordType.AAAA,
                _ => throw new ArgumentException(SR.net_dns_unsupported_address_family, nameof(addressFamily)),
            };

            using DnsResponse response = await SendQuery(servers, async, name, qtype, cancellationToken).ConfigureAwait(false);
            return ParseAddresses(response.Span, qtype);
        }

        public static async Task<DnsResult<SrvRecord>> ResolveSrv(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.SRV, cancellationToken).ConfigureAwait(false);
            return ParseSrv(response.Span);
        }

        public static async Task<DnsResult<MxRecord>> ResolveMx(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.MX, cancellationToken).ConfigureAwait(false);
            return ParseMx(response.Span);
        }

        public static async Task<DnsResult<TxtRecord>> ResolveTxt(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.TXT, cancellationToken).ConfigureAwait(false);
            return ParseTxt(response.Span);
        }

        public static async Task<DnsResult<CNameRecord>> ResolveCName(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.CNAME, cancellationToken).ConfigureAwait(false);
            return ParseCName(response.Span);
        }

        public static async Task<DnsResult<PtrRecord>> ResolvePtr(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.PTR, cancellationToken).ConfigureAwait(false);
            return ParsePtr(response.Span);
        }

        public static async Task<DnsResult<NsRecord>> ResolveNs(IList<IPEndPoint> servers, bool async, string name, CancellationToken cancellationToken)
        {
            using DnsResponse response = await SendQuery(servers, async, name, DnsRecordType.NS, cancellationToken).ConfigureAwait(false);
            return ParseNs(response.Span);
        }

        // ---- Response parsers ----

        private static DnsResult<AddressRecord> ParseAddresses(ReadOnlySpan<byte> response, DnsRecordType qtype)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<AddressRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<AddressRecord> records = new List<AddressRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (record.Type != qtype || !IsAnswer(record, answerName))
                {
                    // A different type or owner (e.g. a CNAME in the chain); not our answer.
                    continue;
                }

                // The record type matches the query, so a parse failure indicates a malformed
                // record (e.g. an A record whose RDLENGTH is not 4) rather than NODATA.
                if (qtype == DnsRecordType.A)
                {
                    if (!record.TryParseARecord(out DnsARecordData a))
                    {
                        ThrowMalformedResponse();
                    }
                    records.Add(new AddressRecord(a.ToIPAddress(), TimeSpan.FromSeconds(record.TimeToLive)));
                }
                else
                {
                    Debug.Assert(qtype == DnsRecordType.AAAA);
                    if (!record.TryParseAAAARecord(out DnsAAAARecordData aaaa))
                    {
                        ThrowMalformedResponse();
                    }
                    records.Add(new AddressRecord(aaaa.ToIPAddress(), TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            // NODATA: NoError with no matching records — extract negative TTL from SOA
            // in the authority section per RFC 2308 §5.
            TimeSpan negTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<AddressRecord>(DnsResponseCode.NoError, records, negTtl);
        }

        private static DnsResult<SrvRecord> ParseSrv(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<SrvRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            // First pass: collect SRV answers (target names captured eagerly as strings).
            List<(string Target, ushort Port, ushort Priority, ushort Weight, uint Ttl)> srvs = new();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParseSrvRecord(out DnsSrvRecordData srv))
                {
                    srvs.Add((srv.Target.ToString(), srv.Port, srv.Priority, srv.Weight, record.TimeToLive));
                }
            }

            // Skip the authority section.
            SkipRecords(ref reader, header.AuthorityCount);

            // Gather additional-section A/AAAA glue addresses keyed by owner name.
            Dictionary<string, List<AddressRecord>>? glue = null;
            for (int i = 0; i < header.AdditionalCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                IPAddress? address = null;
                if (record.TryParseARecord(out DnsARecordData a))
                {
                    address = a.ToIPAddress();
                }
                else if (record.TryParseAAAARecord(out DnsAAAARecordData aaaa))
                {
                    address = aaaa.ToIPAddress();
                }

                if (address is not null)
                {
                    string owner = record.Name.ToString();
                    glue ??= new Dictionary<string, List<AddressRecord>>(StringComparer.OrdinalIgnoreCase);
                    ref List<AddressRecord>? list = ref CollectionsMarshal.GetValueRefOrAddDefault(glue, owner, out _);
                    list ??= new List<AddressRecord>();
                    list.Add(new AddressRecord(address, TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            List<SrvRecord> records = new List<SrvRecord>(srvs.Count);
            foreach ((string target, ushort port, ushort priority, ushort weight, uint ttl) in srvs)
            {
                IReadOnlyList<AddressRecord>? attached = null;
                if (glue is not null && glue.TryGetValue(target, out List<AddressRecord>? list))
                {
                    attached = list;
                }
                records.Add(new SrvRecord(target, port, priority, weight, TimeSpan.FromSeconds(ttl), attached));
            }

            TimeSpan negTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<SrvRecord>(DnsResponseCode.NoError, records, negTtl);
        }

        private static DnsResult<TxtRecord> ParseTxt(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<TxtRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<TxtRecord> records = new List<TxtRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParseTxtRecord(out DnsTxtRecordData txt))
                {
                    List<string> values = new List<string>();
                    foreach (ReadOnlySpan<byte> str in txt.EnumerateStrings())
                    {
                        values.Add(Encoding.UTF8.GetString(str));
                    }
                    records.Add(new TxtRecord(values, TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            TimeSpan txtNegTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<TxtRecord>(DnsResponseCode.NoError, records, txtNegTtl);
        }

        private static DnsResult<MxRecord> ParseMx(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<MxRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<MxRecord> records = new List<MxRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParseMxRecord(out DnsMxRecordData mx))
                {
                    records.Add(new MxRecord(mx.Exchange.ToString(), mx.Preference, TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            TimeSpan mxNegTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<MxRecord>(DnsResponseCode.NoError, records, mxNegTtl);
        }

        private static DnsResult<CNameRecord> ParseCName(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<CNameRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<CNameRecord> records = new List<CNameRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParseCNameRecord(out DnsCNameRecordData cname))
                {
                    records.Add(new CNameRecord(cname.CName.ToString(), TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            TimeSpan cnameNegTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<CNameRecord>(DnsResponseCode.NoError, records, cnameNegTtl);
        }

        private static DnsResult<PtrRecord> ParsePtr(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<PtrRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<PtrRecord> records = new List<PtrRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParsePtrRecord(out DnsPtrRecordData ptr))
                {
                    records.Add(new PtrRecord(ptr.Name.ToString(), TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            TimeSpan ptrNegTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<PtrRecord>(DnsResponseCode.NoError, records, ptrNegTtl);
        }

        private static DnsResult<NsRecord> ParseNs(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;
            if (header.ResponseCode != DnsResponseCode.NoError)
            {
                return new DnsResult<NsRecord>(header.ResponseCode, null, ExtractNegativeCacheTtl(response));
            }

            DnsEncodedName answerName = ReadAnswerName(ref reader, response);

            List<NsRecord> records = new List<NsRecord>();
            for (int i = 0; i < header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (IsAnswer(record, answerName) && record.TryParseNsRecord(out DnsNsRecordData ns))
                {
                    records.Add(new NsRecord(ns.Name.ToString(), TimeSpan.FromSeconds(record.TimeToLive)));
                }
            }

            TimeSpan nsNegTtl = records.Count == 0 ? ExtractNegativeCacheTtl(response) : TimeSpan.Zero;
            return new DnsResult<NsRecord>(DnsResponseCode.NoError, records, nsNegTtl);
        }

        private static bool IsAnswer(DnsRecord record, DnsEncodedName answerName) =>
            record.Class == DnsRecordClass.Internet && record.Name.Equals(answerName);

        private static DnsEncodedName ReadAnswerName(ref DnsMessageReader reader, ReadOnlySpan<byte> response)
        {
            if (!reader.TryReadQuestion(out DnsQuestion question))
            {
                ThrowMalformedResponse();
            }

            DnsEncodedName answerName = question.Name;
            if (question.Type == DnsRecordType.CNAME)
            {
                return answerName;
            }

            // RFC 1034 section 4.3.2: restart at the CNAME target. Index the whole
            // answer section first because resource records need not be in chain order.
            Dictionary<string, (int Offset, int Length)>? aliases = null;
            DnsMessageReader scan = reader;
            for (int i = 0; i < scan.Header.AnswerCount; i++)
            {
                DnsRecord record = ReadRecord(ref scan);
                if (record.Type != DnsRecordType.CNAME || record.Class != DnsRecordClass.Internet)
                {
                    continue;
                }

                aliases ??= new Dictionary<string, (int Offset, int Length)>(StringComparer.Ordinal);
                string owner = record.Name.GetComparisonKey();
                if (!aliases.TryAdd(owner, (record.DataOffset, record.Data.Length)))
                {
                    (int offset, int length) = aliases[owner];
                    if (length < 0 ||
                        !DnsEncodedName.TryParse(response[..(offset + length)], offset, out DnsEncodedName previous, out int consumed) ||
                        consumed != length ||
                        !record.TryParseCNameRecord(out DnsCNameRecordData cname) ||
                        !previous.Equals(cname.CName))
                    {
                        // Only a conflicting alias on the queried chain invalidates the answer.
                        aliases[owner] = (offset, -1);
                    }
                }
            }

            if (aliases is not null)
            {
                int remaining = aliases.Count;
                string current = answerName.GetComparisonKey();
                while (aliases.TryGetValue(current, out (int Offset, int Length) target))
                {
                    // Following more aliases than the response contains implies a cycle.
                    if (remaining-- == 0 ||
                        target.Length < 0 ||
                        !DnsEncodedName.TryParse(response[..(target.Offset + target.Length)], target.Offset, out answerName, out int consumed) ||
                        consumed != target.Length)
                    {
                        ThrowMalformedResponse();
                    }

                    current = answerName.GetComparisonKey();
                }
            }

            return answerName;
        }

        // Per RFC 2308 §5, the negative cache TTL is the minimum of the SOA record TTL
        // and the SOA MINIMUM field of the SOA record in the authority section.
        private static TimeSpan ExtractNegativeCacheTtl(ReadOnlySpan<byte> response)
        {
            DnsMessageReader reader = CreateReader(response);
            DnsMessageHeader header = reader.Header;

            SkipQuestions(ref reader);
            SkipRecords(ref reader, header.AnswerCount);

            for (int i = 0; i < header.AuthorityCount; i++)
            {
                DnsRecord record = ReadRecord(ref reader);
                if (record.TryParseSoaRecord(out DnsSoaRecordData soa))
                {
                    uint negTtl = Math.Min(record.TimeToLive, soa.MinimumTtl);
                    return TimeSpan.FromSeconds(negTtl);
                }
            }

            return TimeSpan.Zero;
        }

        // ---- Query engine ----

        private static async Task<DnsResponse> SendQuery(IList<IPEndPoint> servers, bool async, string name, DnsRecordType qtype, CancellationToken cancellationToken)
        {
            IReadOnlyList<IPEndPoint> serverList = GetServers(servers);
            Debug.Assert(serverList.Count > 0);

            byte[] queryBytes = ArrayPool<byte>.Shared.Rent(MaxUdpResponseSize);
            try
            {
                ushort queryId = (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
                int queryLength = WriteQuery(queryId, name, qtype, queryBytes);
                ReadOnlyMemory<byte> query = queryBytes.AsMemory(0, queryLength);

                byte[] responseBuffer = ArrayPool<byte>.Shared.Rent(MaxUdpResponseSize);
                Exception? lastException = null;
                byte[]? softErrorBuffer = null;
                int softErrorLength = 0;

                foreach (IPEndPoint server in serverList)
                {
                    for (int attempt = 0; attempt <= MaxRetries; attempt++)
                    {
                        try
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            int responseLength = async
                                ? await SendUdpQueryAsync(query, server, responseBuffer, cancellationToken).ConfigureAwait(false)
                                : SendUdpQuerySync(query, server, responseBuffer);

                            ResponseValidation validation = ValidateResponse(
                                responseBuffer.AsSpan(0, responseLength), queryId, query.Span, qtype, out Exception? validationError);

                            if (validation == ResponseValidation.Retry)
                            {
                                // Preserve an earlier failure reason when this attempt was
                                // rejected without a specific error (e.g. an ID mismatch).
                                lastException = validationError ?? lastException;
                                continue;
                            }

                            if (validation == ResponseValidation.TcpFallback)
                            {
                                (byte[]? tcpBuffer, int tcpLength, Exception? tcpError) = async
                                    ? await TryTcpFallbackAsync(query, server, cancellationToken).ConfigureAwait(false)
                                    : TryTcpFallbackSync(query, server);

                                if (tcpBuffer is not null)
                                {
                                    // Validate the TCP response (ID, QR bit, echoed question).
                                    ResponseValidation tcpValidation = ValidateResponse(
                                        tcpBuffer.AsSpan(0, tcpLength), queryId, query.Span, qtype, out Exception? tcpValidationError);
                                    if (tcpValidation != ResponseValidation.Ok)
                                    {
                                        ArrayPool<byte>.Shared.Return(tcpBuffer);
                                        lastException = tcpValidationError ?? new InvalidDataException();
                                        continue;
                                    }

                                    if (IsServerFailure(tcpBuffer.AsSpan(0, tcpLength)))
                                    {
                                        // The server could not answer (SERVFAIL/REFUSED); try
                                        // the next server but keep the response as a fallback.
                                        if (softErrorBuffer is null)
                                        {
                                            softErrorBuffer = tcpBuffer;
                                            softErrorLength = tcpLength;
                                        }
                                        else
                                        {
                                            ArrayPool<byte>.Shared.Return(tcpBuffer);
                                        }
                                        break;
                                    }

                                    ArrayPool<byte>.Shared.Return(responseBuffer);
                                    if (softErrorBuffer is not null)
                                    {
                                        ArrayPool<byte>.Shared.Return(softErrorBuffer);
                                    }
                                    return new DnsResponse(tcpBuffer, tcpLength);
                                }

                                lastException = tcpError;
                                continue;
                            }

                            if (IsServerFailure(responseBuffer.AsSpan(0, responseLength)))
                            {
                                // The server could not answer (SERVFAIL/REFUSED). Remember the
                                // response and try the next server; it is returned only if no
                                // other server produces a definitive answer.
                                if (softErrorBuffer is null)
                                {
                                    softErrorBuffer = responseBuffer;
                                    softErrorLength = responseLength;
                                    responseBuffer = ArrayPool<byte>.Shared.Rent(MaxUdpResponseSize);
                                }
                                break;
                            }

                            if (softErrorBuffer is not null)
                            {
                                // A previous server returned SERVFAIL/REFUSED but this one
                                // produced a definitive answer; discard the saved response.
                                ArrayPool<byte>.Shared.Return(softErrorBuffer);
                                softErrorBuffer = null;
                            }

                            return new DnsResponse(responseBuffer, responseLength);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            ArrayPool<byte>.Shared.Return(responseBuffer);
                            if (softErrorBuffer is not null)
                            {
                                ArrayPool<byte>.Shared.Return(softErrorBuffer);
                            }
                            throw;
                        }
                        catch (OperationCanceledException)
                        {
                            lastException = new TimeoutException();
                        }
                        catch (SocketException ex)
                        {
                            // Normalize the synchronous per-attempt timeout (surfaced as a
                            // timed-out SocketException) to the same TimeoutException produced
                            // by the asynchronous path's cancellation.
                            lastException = ex.SocketErrorCode == SocketError.TimedOut
                                ? new TimeoutException()
                                : ex;
                        }
                        catch (IOException ex)
                        {
                            lastException = ex;
                        }
                    }
                }

                ArrayPool<byte>.Shared.Return(responseBuffer);

                if (softErrorBuffer is not null)
                {
                    // Every server that responded returned SERVFAIL/REFUSED; surface that
                    // response so the caller sees the server's response code.
                    return new DnsResponse(softErrorBuffer, softErrorLength);
                }

                if (lastException is not null)
                {
                    ExceptionDispatchInfo.Throw(lastException);
                }
                throw new TimeoutException();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(queryBytes);
            }
        }

        private enum ResponseValidation
        {
            Ok,
            Retry,
            TcpFallback,
        }

        private static bool IsServerFailure(ReadOnlySpan<byte> response)
        {
            return DnsMessageHeader.TryRead(response, out DnsMessageHeader header)
                && header.ResponseCode is DnsResponseCode.ServerFailure or DnsResponseCode.Refused;
        }

        private static ResponseValidation ValidateResponse(
            ReadOnlySpan<byte> response, ushort expectedId, ReadOnlySpan<byte> query, DnsRecordType expectedType,
            out Exception? error)
        {
            error = null;

            if (!DnsMessageHeader.TryRead(response, out DnsMessageHeader header))
            {
                error = new InvalidDataException();
                return ResponseValidation.Retry;
            }

            if (!header.IsResponse || header.Id != expectedId)
            {
                return ResponseValidation.Retry;
            }

            if (!ValidateResponseQuestion(response, header, query, expectedType))
            {
                error = new InvalidDataException();
                return ResponseValidation.Retry;
            }

            if ((header.Flags & DnsHeaderFlags.Truncation) != 0)
            {
                return ResponseValidation.TcpFallback;
            }

            return ResponseValidation.Ok;
        }

        private static bool ValidateResponseQuestion(
            ReadOnlySpan<byte> response, DnsMessageHeader header, ReadOnlySpan<byte> query, DnsRecordType expectedType)
        {
            if (header.QuestionCount != 1)
            {
                return false;
            }

            if (!DnsMessageReader.TryCreate(response, out DnsMessageReader reader) ||
                !reader.TryReadQuestion(out DnsQuestion question))
            {
                return false;
            }

            bool parsedExpected = DnsEncodedName.TryParse(query, DnsMessageHeader.Size, out DnsEncodedName expectedName, out _);
            Debug.Assert(parsedExpected);

            return question.Type == expectedType
                && question.Class == DnsRecordClass.Internet
                && question.Name.Equals(expectedName);
        }

        private static unsafe int WriteQuery(ushort queryId, string name, DnsRecordType type, Span<byte> destination)
        {
            Span<byte> nameBuffer = stackalloc byte[DnsEncodedName.MaxEncodedLength];
            OperationStatus status = DnsEncodedName.TryEncode(name, nameBuffer, out DnsEncodedName encodedName, out _);
            if (status == OperationStatus.InvalidData)
            {
                throw new ArgumentException(SR.Format(SR.net_invalid_dns_name, name), nameof(name));
            }
            Debug.Assert(status == OperationStatus.Done);

            DnsMessageWriter writer = new DnsMessageWriter(destination);
            bool ok = writer.TryWriteHeader(new DnsMessageHeader { Id = queryId, Flags = DnsHeaderFlags.RecursionDesired, QuestionCount = 1 });
            Debug.Assert(ok);
            ok = writer.TryWriteQuestion(encodedName, type);
            Debug.Assert(ok);
            return writer.BytesWritten;
        }

        private static async Task<int> SendUdpQueryAsync(
            ReadOnlyMemory<byte> query, IPEndPoint server, byte[] responseBuffer, CancellationToken cancellationToken)
        {
            using DnsSocket socket = new DnsSocket(server.AddressFamily, stream: false);
            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(s_queryTimeout);

            await socket.ConnectAsync(server, timeoutCts.Token).ConfigureAwait(false);
            await socket.SendAsync(query, timeoutCts.Token).ConfigureAwait(false);
            return await socket.ReceiveAsync(responseBuffer, timeoutCts.Token).ConfigureAwait(false);
        }

        private static int SendUdpQuerySync(
            ReadOnlyMemory<byte> query, IPEndPoint server, byte[] responseBuffer)
        {
            using DnsSocket socket = new DnsSocket(server.AddressFamily, stream: false);
            socket.SendTimeout = (int)s_queryTimeout.TotalMilliseconds;
            socket.ReceiveTimeout = (int)s_queryTimeout.TotalMilliseconds;

            socket.Connect(server);
            socket.Send(query.Span);
            return socket.Receive(responseBuffer);
        }

        private static async Task<(byte[]? Buffer, int Length, Exception? Error)> TryTcpFallbackAsync(
            ReadOnlyMemory<byte> query, IPEndPoint server, CancellationToken cancellationToken)
        {
            try
            {
                (byte[] buffer, int length) = await SendTcpQueryAsync(query, server, cancellationToken).ConfigureAwait(false);
                return (buffer, length, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return (null, 0, new TimeoutException());
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                return (null, 0, ex);
            }
        }

        private static (byte[]? Buffer, int Length, Exception? Error) TryTcpFallbackSync(
            ReadOnlyMemory<byte> query, IPEndPoint server)
        {
            try
            {
                (byte[] buffer, int length) = SendTcpQuerySync(query, server);
                return (buffer, length, null);
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                return (null, 0, ex);
            }
        }

        private static async Task<(byte[] Buffer, int Length)> SendTcpQueryAsync(
            ReadOnlyMemory<byte> query, IPEndPoint server, CancellationToken cancellationToken)
        {
            using DnsSocket socket = new DnsSocket(server.AddressFamily, stream: true);
            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(s_queryTimeout);

            await socket.ConnectAsync(server, timeoutCts.Token).ConfigureAwait(false);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxTcpResponseSize);
            try
            {
                BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)query.Length);
                await SendExactAsync(socket, buffer.AsMemory(0, 2), timeoutCts.Token).ConfigureAwait(false);
                await SendExactAsync(socket, query, timeoutCts.Token).ConfigureAwait(false);

                await ReceiveExactAsync(socket, buffer.AsMemory(0, 2), timeoutCts.Token).ConfigureAwait(false);
                int responseLength = BinaryPrimitives.ReadUInt16BigEndian(buffer);

                await ReceiveExactAsync(socket, buffer.AsMemory(0, responseLength), timeoutCts.Token).ConfigureAwait(false);
                return (buffer, responseLength);
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(buffer);
                throw;
            }
        }

        private static (byte[] Buffer, int Length) SendTcpQuerySync(
            ReadOnlyMemory<byte> query, IPEndPoint server)
        {
            using DnsSocket socket = new DnsSocket(server.AddressFamily, stream: true);
            socket.SendTimeout = (int)s_queryTimeout.TotalMilliseconds;
            socket.ReceiveTimeout = (int)s_queryTimeout.TotalMilliseconds;

            // Connect with explicit timeout to prevent unbounded blocking when
            // the server's TCP endpoint is unreachable.
            socket.ConnectWithTimeout(server, s_queryTimeout);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxTcpResponseSize);
            try
            {
                BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)query.Length);
                SendExactSync(socket, buffer.AsSpan(0, 2));
                SendExactSync(socket, query.Span);

                ReceiveExactSync(socket, buffer.AsSpan(0, 2));
                int responseLength = BinaryPrimitives.ReadUInt16BigEndian(buffer);

                ReceiveExactSync(socket, buffer.AsSpan(0, responseLength));
                return (buffer, responseLength);
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(buffer);
                throw;
            }
        }

        private static async Task ReceiveExactAsync(DnsSocket socket, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int totalReceived = 0;
            while (totalReceived < buffer.Length)
            {
                int received = await socket.ReceiveAsync(buffer[totalReceived..], cancellationToken).ConfigureAwait(false);
                if (received == 0)
                {
                    // The peer closed the connection before sending the full message. Treat this
                    // as a transport failure so the query is retried against the next server.
                    throw new IOException(SR.net_io_eof);
                }
                totalReceived += received;
            }
        }

        private static void ReceiveExactSync(DnsSocket socket, Span<byte> buffer)
        {
            int totalReceived = 0;
            while (totalReceived < buffer.Length)
            {
                int received = socket.Receive(buffer.Slice(totalReceived));
                if (received == 0)
                {
                    // The peer closed the connection before sending the full message. Treat this
                    // as a transport failure so the query is retried against the next server.
                    throw new IOException(SR.net_io_eof);
                }
                totalReceived += received;
            }
        }

        private static async Task SendExactAsync(DnsSocket socket, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            int totalSent = 0;
            while (totalSent < buffer.Length)
            {
                int sent = await socket.SendAsync(buffer[totalSent..], cancellationToken).ConfigureAwait(false);
                if (sent == 0)
                {
                    throw new IOException();
                }
                totalSent += sent;
            }
        }

        private static void SendExactSync(DnsSocket socket, ReadOnlySpan<byte> buffer)
        {
            int totalSent = 0;
            while (totalSent < buffer.Length)
            {
                int sent = socket.Send(buffer.Slice(totalSent));
                if (sent == 0)
                {
                    throw new IOException();
                }
                totalSent += sent;
            }
        }

        private static IReadOnlyList<IPEndPoint> GetServers(IList<IPEndPoint> servers)
        {
            if (servers.Count > 0)
            {
                // A port of 0 means "use the default DNS port" (53).
                // Avoid allocating if all ports are already non-zero.
                bool needsNormalization = false;
                for (int i = 0; i < servers.Count; i++)
                {
                    if (servers[i].Port == 0)
                    {
                        needsNormalization = true;
                        break;
                    }
                }

                if (!needsNormalization)
                {
                    // The IList may already be an array or List; wrap in a read-only view.
                    if (servers is IReadOnlyList<IPEndPoint> readOnlyServers)
                    {
                        return readOnlyServers;
                    }
                    IPEndPoint[] copy = new IPEndPoint[servers.Count];
                    servers.CopyTo(copy, 0);
                    return copy;
                }

                IPEndPoint[] resolved = new IPEndPoint[servers.Count];
                for (int i = 0; i < servers.Count; i++)
                {
                    IPEndPoint server = servers[i];
                    resolved[i] = server.Port == 0 ? new IPEndPoint(server.Address, ResolvConf.DefaultDnsPort) : server;
                }
                return resolved;
            }

            List<IPEndPoint> systemServers = ResolvConf.GetNameServers();
            if (systemServers.Count > 0)
            {
                return systemServers;
            }

            // Matches glibc: resolv.conf(5) specifies that when the file is missing or contains
            // no nameserver entries, the name server on the local machine is queried. Hosts
            // running a local resolver (dnsmasq, unbound, a container sidecar) rely on this.
            return new IPEndPoint[] { new IPEndPoint(IPAddress.Loopback, ResolvConf.DefaultDnsPort) };
        }

        // ---- Message reading helpers ----

        private static DnsMessageReader CreateReader(ReadOnlySpan<byte> response)
        {
            if (!DnsMessageReader.TryCreate(response, out DnsMessageReader reader))
            {
                ThrowMalformedResponse();
            }
            return reader;
        }

        private static void SkipQuestions(ref DnsMessageReader reader)
        {
            for (int i = 0; i < reader.Header.QuestionCount; i++)
            {
                if (!reader.TryReadQuestion(out _))
                {
                    ThrowMalformedResponse();
                }
            }
        }

        private static DnsRecord ReadRecord(ref DnsMessageReader reader)
        {
            if (!reader.TryReadRecord(out DnsRecord record))
            {
                ThrowMalformedResponse();
            }
            return record;
        }

        private static void SkipRecords(ref DnsMessageReader reader, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (!reader.TryReadRecord(out _))
                {
                    ThrowMalformedResponse();
                }
            }
        }

        [DoesNotReturn]
        private static void ThrowMalformedResponse() =>
            throw new InvalidDataException();

        // Holds a response message buffer rented from the shared ArrayPool.
        private readonly struct DnsResponse : IDisposable
        {
            private readonly byte[] _buffer;
            private readonly int _length;

            public DnsResponse(byte[] buffer, int length)
            {
                _buffer = buffer;
                _length = length;
            }

            public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, _length);

            public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
        }
    }
}
