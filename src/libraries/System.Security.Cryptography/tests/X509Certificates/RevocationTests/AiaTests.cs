// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Security.Cryptography.X509Certificates.Tests.Common;
using Microsoft.DotNet.RemoteExecutor;
using Test.Cryptography;
using Xunit;

namespace System.Security.Cryptography.X509Certificates.Tests.RevocationTests
{
    [SkipOnPlatform(TestPlatforms.Android, "Android does not support AIA fetching")]
    [SkipOnPlatform(TestPlatforms.Browser, "Browser doesn't support X.509 certificates")]
    public static class AiaTests
    {
        [Fact]
        public static void EmptyAiaResponseIsIgnored()
        {
            CertificateAuthority.BuildPrivatePki(
                PkiOptions.AllRevocation,
                out RevocationResponder responder,
                out CertificateAuthority root,
                out CertificateAuthority[] intermediates,
                out X509Certificate2 endEntity,
                intermediateAuthorityCount: 2,
                pkiOptionsInSubject: false,
                testName: nameof(EmptyAiaResponseIsIgnored));

            using (responder)
            using (root)
            using (CertificateAuthority intermediate1 = intermediates[0])
            using (CertificateAuthority intermediate2 = intermediates[1])
            using (endEntity)
            using (X509Certificate2 intermediate2Cert = intermediate2.CloneIssuerCert())
            {
                responder.RespondKind = RespondKind.Empty;

                RetryHelper.Execute(() => {
                    using (ChainHolder holder = new ChainHolder())
                    {
                        X509Chain chain = holder.Chain;
                        chain.ChainPolicy.ExtraStore.Add(intermediate2Cert);
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.VerificationTime = endEntity.NotBefore.AddMinutes(1);
                        chain.ChainPolicy.UrlRetrievalTimeout = DynamicRevocationTests.s_urlRetrievalLimit;
                        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

                        Assert.False(chain.Build(endEntity));
                        X509ChainStatusFlags chainFlags = chain.AllStatusFlags();
                        Assert.True(chainFlags.HasFlag(X509ChainStatusFlags.PartialChain), $"expected partial chain flags, got {chainFlags}");
                        Assert.Equal(2, chain.ChainElements.Count);
                    }
                });
            }
        }

        [Theory]
        [InlineData(AiaResponseKind.Pkcs12, true)]
        [InlineData(AiaResponseKind.Cert, false)]
        public static void AiaAcceptsCertTypesAndIgnoresNonCertTypes(AiaResponseKind aiaResponseKind, bool mustIgnore)
        {
            // trustd applies OCSP timeout backoff by host, so each retry needs a fresh responder hostname.
            RetryHelper.Execute(() =>
            {
                CertificateAuthority.BuildPrivatePki(
                    PkiOptions.AllRevocation,
                    out RevocationResponder responder,
                    out CertificateAuthority root,
                    out CertificateAuthority intermediate,
                    out X509Certificate2 endEntity,
                    pkiOptionsInSubject: false,
                    testName: Guid.NewGuid().ToString());

                using (responder)
                using (root)
                using (intermediate)
                using (endEntity)
                using (X509Certificate2 rootCert = root.CloneIssuerCert())
                {
                    responder.AiaResponseKind = aiaResponseKind;

                    using (ChainHolder holder = new ChainHolder())
                    {
                        X509Chain chain = holder.Chain;
                        chain.ChainPolicy.CustomTrustStore.Add(rootCert);
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.VerificationTime = endEntity.NotBefore.AddMinutes(1);
                        chain.ChainPolicy.UrlRetrievalTimeout = DynamicRevocationTests.s_urlRetrievalLimit;

                        bool chainBuilt = chain.Build(endEntity);
                        Assert.True(chainBuilt != mustIgnore, $"Chain status: {chain.AllStatusFlags()}");
                    }
                }
            });
        }

        [Fact]
        [SkipOnPlatform(PlatformSupport.MobileAppleCrypto, "CA store is not available")]
        public static void DisableAiaOptionWorks()
        {
            // trustd applies OCSP timeout backoff by host, so each retry needs a fresh responder hostname.
            RetryHelper.Execute(() =>
            {
                CertificateAuthority.BuildPrivatePki(
                    PkiOptions.AllRevocation,
                    out RevocationResponder responder,
                    out CertificateAuthority root,
                    out CertificateAuthority intermediate,
                    out X509Certificate2 endEntity,
                    pkiOptionsInSubject: false,
                    testName: nameof(DisableAiaOptionWorks));

                using (responder)
                using (root)
                using (intermediate)
                using (endEntity)
                using (X509Certificate2 rootCert = root.CloneIssuerCert())
                using (X509Certificate2 intermediateCert = intermediate.CloneIssuerCert())
                {
                    using (ChainHolder holder = new ChainHolder())
                    using (var cuCaStore = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser))
                    {
                        cuCaStore.Open(OpenFlags.ReadWrite);

                        X509Chain chain = holder.Chain;

                        // macOS combines revocation and AIA fetching in to a single flag. Both need to be disabled
                        // to prevent AIA fetches.
                        if (PlatformDetection.IsOSX)
                        {
                            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                        }

                        chain.ChainPolicy.DisableCertificateDownloads = true;
                        chain.ChainPolicy.CustomTrustStore.Add(rootCert);
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.VerificationTime = endEntity.NotBefore.AddMinutes(1);
                        chain.ChainPolicy.UrlRetrievalTimeout = DynamicRevocationTests.s_urlRetrievalLimit;

                        Assert.False(chain.Build(endEntity), "Chain build with no intermediate, AIA disabled");

                        // If a previous run of this test leaves contamination in the CU\CA store on Windows
                        // the Windows chain engine will match the bad issuer and report NotSignatureValid instead
                        // of PartialChain.
                        X509ChainStatusFlags chainFlags = chain.AllStatusFlags();

                        if (chainFlags.HasFlag(X509ChainStatusFlags.NotSignatureValid))
                        {
                            Assert.Equal(3, chain.ChainElements.Count);

                            foreach (X509Certificate2 storeCert in cuCaStore.Certificates)
                            {
                                if (storeCert.Subject.Equals(intermediateCert.Subject))
                                {
                                    cuCaStore.Remove(storeCert);
                                }

                                storeCert.Dispose();
                            }

                            holder.DisposeChainElements();

                            // Try again, with no caching side effect.
                            Assert.False(chain.Build(endEntity), "Chain build 2 with no intermediate, AIA disabled");
                        }

                        Assert.Equal(1, chain.ChainElements.Count);
                        Assert.Contains(X509ChainStatusFlags.PartialChain, chain.ChainStatus.Select(s => s.Status));
                        holder.DisposeChainElements();

                        chain.ChainPolicy.ExtraStore.Add(intermediateCert);
                        Assert.True(chain.Build(endEntity), "Chain build with intermediate, AIA disabled");
                        Assert.Equal(3, chain.ChainElements.Count);
                        Assert.Equal(X509ChainStatusFlags.NoError, chain.AllStatusFlags());
                        holder.DisposeChainElements();

                        chain.ChainPolicy.DisableCertificateDownloads = false;
                        chain.ChainPolicy.ExtraStore.Clear();
                        Assert.True(
                            chain.Build(endEntity),
                            $"Chain build with no intermediate, AIA enabled. Chain status: {chain.AllStatusFlags()}");
                        Assert.Equal(3, chain.ChainElements.Count);
                        Assert.Equal(X509ChainStatusFlags.NoError, chain.AllStatusFlags());

                        cuCaStore.Remove(intermediateCert);
                    }
                }
            });
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/57506", typeof(PlatformDetection), nameof(PlatformDetection.IsMonoRuntime), nameof(PlatformDetection.IsMariner))]
        [PlatformSpecific(TestPlatforms.Linux)]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void AiaIgnoresCertOverLimit()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppContext.SetData("System.Security.Cryptography.AiaDownloadLimit", 100);
                CertificateAuthority.BuildPrivatePki(
                    PkiOptions.AllRevocation,
                    out RevocationResponder responder,
                    out CertificateAuthority root,
                    out CertificateAuthority intermediate,
                    out X509Certificate2 endEntity,
                    pkiOptionsInSubject: false,
                    testName: Guid.NewGuid().ToString());
                using (responder)
                using (root)
                using (intermediate)
                using (endEntity)
                using (X509Certificate2 rootCert = root.CloneIssuerCert())
                {
                    responder.AiaResponseKind = AiaResponseKind.Cert;
                    using (ChainHolder holder = new ChainHolder())
                    {
                        X509Chain chain = holder.Chain;
                        chain.ChainPolicy.CustomTrustStore.Add(rootCert);
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.VerificationTime = endEntity.NotBefore.AddMinutes(1);
                        chain.ChainPolicy.UrlRetrievalTimeout = DynamicRevocationTests.s_urlRetrievalLimit;
                        Assert.False(chain.Build(endEntity));
                    }
                }
            }).Dispose();
        }
    }
}
