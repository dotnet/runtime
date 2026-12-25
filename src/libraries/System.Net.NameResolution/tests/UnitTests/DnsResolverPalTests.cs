// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.Net.NameResolution.Tests
{
    using DnsRecordType = DnsResponseBuilder.DnsRecordType;

    public class DnsResolverPalTests
    {
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [InlineData(false, "self")]
        [InlineData(true, "self")]
        [InlineData(false, "cycle")]
        [InlineData(true, "cycle")]
        [InlineData(false, "conflict")]
        [InlineData(true, "conflict")]
        [InlineData(false, "malformed")]
        [InlineData(true, "malformed")]
        public async Task ResolveAddresses_InvalidCNameChain_Throws(bool async, string scenario)
        {
            const string Name = "query.test";
            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddResponse(Name, DnsRecordType.A, builder =>
            {
                builder.Answer(DnsRecordType.CNAME,
                    scenario switch
                    {
                        "self" => DnsResponseBuilder.EncodeName(Name),
                        "malformed" => new byte[] { 1, (byte)'a' },
                        _ => DnsResponseBuilder.EncodeName("alias.test"),
                    });
                if (scenario == "cycle")
                {
                    builder.Answer("alias.test", DnsRecordType.CNAME, DnsResponseBuilder.EncodeName(Name));
                }
                else if (scenario == "conflict")
                {
                    builder.Answer(DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("other.test"));
                }

                return builder;
            });

            await Assert.ThrowsAsync<InvalidDataException>(() => DnsResolverPal.ResolveAddresses(
                new[] { server.EndPoint }, async, Name, AddressFamily.InterNetwork, CancellationToken.None));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ResolveAddresses_DuplicateAliasAndUnrelatedInvalidAliases_ReturnsAnswer(bool async)
        {
            const string Name = "query.test";
            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddResponse(Name, DnsRecordType.A, builder => builder
                .Answer(DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("alias.test"))
                .Answer(DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("ALIAS.TEST"))
                .Answer("unrelated.test", DnsRecordType.CNAME, new byte[] { 1, (byte)'a' })
                .Answer("conflict.test", DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("one.test"))
                .Answer("conflict.test", DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("two.test"))
                .Answer("alias.test", DnsRecordType.A, new byte[] { 192, 0, 2, 1 }));

            DnsResult<AddressRecord> result = await DnsResolverPal.ResolveAddresses(
                new[] { server.EndPoint }, async, Name, AddressFamily.InterNetwork, CancellationToken.None);

            Assert.Equal(DnsResponseCode.NoError, result.ResponseCode);
            Assert.Equal(IPAddress.Parse("192.0.2.1"), Assert.Single(result.Records).Address);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task ResolveAddresses_NonInternetClass_IsIgnored(bool async, bool alias)
        {
            const string Name = "query.test";
            byte[] encodedName = DnsResponseBuilder.EncodeName(Name);
            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddRawResponse(Name, DnsRecordType.A, id =>
            {
                DnsResponseBuilder builder = DnsResponseBuilder.For(id, encodedName, DnsRecordType.A);
                if (alias)
                {
                    builder.Answer(DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("alias.test"))
                        .Answer("alias.test", DnsRecordType.A, new byte[] { 192, 0, 2, 1 });
                }
                else
                {
                    builder.Answer(new byte[] { 192, 0, 2, 1 });
                }

                byte[] response = builder.Build();
                // Header, question (name/type/class), first answer owner/type, then CLASS.
                int classOffset = 12 + encodedName.Length + 4 + encodedName.Length + 2;
                BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(classOffset), 3); // CHAOS
                return response;
            });

            DnsResult<AddressRecord> result = await DnsResolverPal.ResolveAddresses(
                new[] { server.EndPoint }, async, Name, AddressFamily.InterNetwork, CancellationToken.None);

            Assert.Equal(DnsResponseCode.NoError, result.ResponseCode);
            Assert.Empty(result.Records);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ResolveAddresses_QuestionWithDifferentLabelBoundaries_Throws(bool async)
        {
            const string Name = "query.test";
            byte[] singleLabelName = [10, (byte)'q', (byte)'u', (byte)'e', (byte)'r', (byte)'y', (byte)'.', (byte)'t', (byte)'e', (byte)'s', (byte)'t', 0];
            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddRawResponse(Name, DnsRecordType.A, id =>
                DnsResponseBuilder.For(id, singleLabelName, DnsRecordType.A)
                    .Answer(new byte[] { 192, 0, 2, 1 })
                    .Build());

            await Assert.ThrowsAsync<InvalidDataException>(() => DnsResolverPal.ResolveAddresses(
                new[] { server.EndPoint }, async, Name, AddressFamily.InterNetwork, CancellationToken.None));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ResolveCName_OnlyReturnsQueriedAlias(bool async)
        {
            const string Name = "query.test";
            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddResponse(Name, DnsRecordType.CNAME, builder => builder
                .Answer("alias.test", DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("canonical.test"))
                .Answer(DnsRecordType.CNAME, DnsResponseBuilder.EncodeName("alias.test")));

            DnsResult<CNameRecord> result = await DnsResolverPal.ResolveCName(
                new[] { server.EndPoint }, async, Name, CancellationToken.None);

            Assert.Equal(DnsResponseCode.NoError, result.ResponseCode);
            Assert.Equal("alias.test", Assert.Single(result.Records).CanonicalName);
        }

        public static IEnumerable<object[]> AnswerOwner_TestData()
        {
            foreach (string recordType in new[] { "A", "AAAA", "SRV", "MX", "TXT", "CNAME", "PTR", "NS" })
            {
                foreach (bool async in new[] { false, true })
                {
                    yield return new object[] { recordType, async, false, false, false };
                    yield return new object[] { recordType, async, true, false, false };

                    if (recordType != "CNAME")
                    {
                        yield return new object[] { recordType, async, false, true, false };
                        yield return new object[] { recordType, async, true, true, false };
                        yield return new object[] { recordType, async, true, true, true };
                    }
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [MemberData(nameof(AnswerOwner_TestData))]
        public async Task Resolve_OnlyReturnsAnswersReachableFromQuestion(
            string recordType, bool async, bool includeMatchingAnswer, bool useCNameChain, bool reverseOrder)
        {
            const string Name = "query.test";
            const string Alias = "alias.test";
            const string CanonicalName = "canonical.test";
            const string UnrelatedName = "other.query.test";
            const uint ExpectedTtl = 120;
            const uint UnrelatedTtl = 600;

            DnsRecordType type = Enum.Parse<DnsRecordType>(recordType);
            byte[] rdata = type switch
            {
                DnsRecordType.A => IPAddress.Parse("192.0.2.1").GetAddressBytes(),
                DnsRecordType.AAAA => IPAddress.Parse("2001:db8::1").GetAddressBytes(),
                DnsRecordType.SRV => DnsResponseBuilder.BuildSrvRdata(10, 20, 443, "target.test"),
                DnsRecordType.MX => DnsResponseBuilder.BuildMxRdata(10, "target.test"),
                DnsRecordType.TXT => DnsResponseBuilder.BuildTxtRdata("expected"),
                _ => DnsResponseBuilder.EncodeName("target.test"),
            };

            var answers = new List<(string Owner, DnsRecordType Type, byte[] Data, uint Ttl)>
            {
                ("disconnected.test", DnsRecordType.CNAME, DnsResponseBuilder.EncodeName(UnrelatedName), UnrelatedTtl),
                (UnrelatedName, type, rdata, UnrelatedTtl),
            };

            if (useCNameChain)
            {
                answers.Add((Name, DnsRecordType.CNAME, DnsResponseBuilder.EncodeName(Alias), ExpectedTtl));
                answers.Add((Alias.ToUpperInvariant(), DnsRecordType.CNAME, DnsResponseBuilder.EncodeName(CanonicalName), ExpectedTtl));
            }

            if (includeMatchingAnswer)
            {
                string owner = useCNameChain ? CanonicalName : Name;
                answers.Add((owner.ToUpperInvariant(), type, rdata, ExpectedTtl));
            }

            if (reverseOrder)
            {
                answers.Reverse();
            }

            await using LoopbackDnsServer server = LoopbackDnsServer.Start();
            server.AddResponse(Name, type, builder =>
            {
                foreach ((string owner, DnsRecordType answerType, byte[] data, uint ttl) in answers)
                {
                    builder.Answer(owner, answerType, data, ttl);
                }

                return builder;
            });

            IList<IPEndPoint> servers = new[] { server.EndPoint };
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));
            CancellationToken ct = cts.Token;

            // Call the linked managed PAL even on Windows, where DnsResolver uses DnsQueryEx.
            Task assertion = type switch
            {
                DnsRecordType.A => AssertRecords(DnsResolverPal.ResolveAddresses(servers, async, Name, AddressFamily.InterNetwork, ct), r => r.Ttl),
                DnsRecordType.AAAA => AssertRecords(DnsResolverPal.ResolveAddresses(servers, async, Name, AddressFamily.InterNetworkV6, ct), r => r.Ttl),
                DnsRecordType.SRV => AssertRecords(DnsResolverPal.ResolveSrv(servers, async, Name, ct), r => r.Ttl),
                DnsRecordType.MX => AssertRecords(DnsResolverPal.ResolveMx(servers, async, Name, ct), r => r.Ttl),
                DnsRecordType.TXT => AssertRecords(DnsResolverPal.ResolveTxt(servers, async, Name, ct), r => r.Ttl),
                DnsRecordType.CNAME => AssertRecords(DnsResolverPal.ResolveCName(servers, async, Name, ct), r => r.Ttl),
                DnsRecordType.PTR => AssertRecords(DnsResolverPal.ResolvePtr(servers, async, Name, ct), r => r.Ttl),
                DnsRecordType.NS => AssertRecords(DnsResolverPal.ResolveNs(servers, async, Name, ct), r => r.Ttl),
                _ => throw new System.Diagnostics.UnreachableException(),
            };
            await assertion;

            async Task AssertRecords<T>(Task<DnsResult<T>> resolveTask, Func<T, TimeSpan> getTtl)
            {
                DnsResult<T> result = await resolveTask;

                Assert.Equal(DnsResponseCode.NoError, result.ResponseCode);
                Assert.Equal(TimeSpan.Zero, result.NegativeCacheTtl);
                Assert.Equal(
                    includeMatchingAnswer ? new[] { TimeSpan.FromSeconds(ExpectedTtl) } : Array.Empty<TimeSpan>(),
                    result.Records.Select(getTtl));
            }
        }
    }
}
