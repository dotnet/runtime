// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Security.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    public class SslStreamRemoteExecutorTests
    {
        private readonly ITestOutputHelper _output;

        public SslStreamRemoteExecutorTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux | TestPlatforms.FreeBSD)]
        [InlineData(null, null, false)]
        [InlineData(false, null, false)]
        [InlineData(true, null, true)]
        [InlineData(null, false, false)]
        [InlineData(null, true, true)]
        [InlineData(false, true, false)]
        [InlineData(true, false, true)]
        public async Task UseLegacySslStreamHandshake_SelectsExpectedHandshakePath(bool? appContextValue, bool? environmentValue, bool expectLegacyPath)
        {
            var psi = new ProcessStartInfo();
            psi.Environment.Remove("DOTNET_SYSTEM_NET_SECURITY_USELEGACYSSLSTREAMHANDSHAKE");
            if (environmentValue.HasValue)
            {
                psi.Environment["DOTNET_SYSTEM_NET_SECURITY_USELEGACYSSLSTREAMHANDSHAKE"] = environmentValue.Value ? "1" : "0";
            }

            await RemoteExecutor.Invoke(async (switchValue, expectLegacyPathValue) =>
            {
                if (bool.TryParse(switchValue, out bool value))
                {
                    AppContext.SetSwitch("System.Net.Security.UseLegacySslStreamHandshake", value);
                }

                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                using (clientStream)
                using (serverStream)
                using (var client = new SslStream(clientStream))
                using (var server = new SslStream(serverStream))
                using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
                {
                    var clientOptions = new SslClientAuthenticationOptions
                    {
                        RemoteCertificateValidationCallback = delegate { return true; },
                    };
                    var serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificate = certificate,
                    };

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions),
                        server.AuthenticateAsServerAsync(serverOptions));

                    FieldInfo tlsSessionField = typeof(SslStream).GetField("_tlsSession", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(tlsSessionField);

                    bool expectLegacy = bool.Parse(expectLegacyPathValue);
                    Assert.Equal(expectLegacy, tlsSessionField.GetValue(client) is null);
                    Assert.Equal(expectLegacy, tlsSessionField.GetValue(server) is null);
                    await TestHelper.PingPong(client, server);
                }
            }, appContextValue.ToString(), expectLegacyPath.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux | TestPlatforms.FreeBSD)]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ServerAuthenticate_EmptyHandshakeRecord_ThrowsIOException(bool useLegacyHandshake)
        {
            await RemoteExecutor.Invoke(async useLegacyHandshakeValue =>
            {
                AppContext.SetSwitch("System.Net.Security.UseLegacySslStreamHandshake", bool.Parse(useLegacyHandshakeValue));
                using X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate();
                foreach (object[] data in ServerAsyncAuthenticateTest.EmptyHandshakeRecordData())
                {
                    await ServerAsyncAuthenticateTest.AuthenticateEmptyHandshakeRecord(
                        certificate, (ServerAsyncAuthenticateTest.ServerCertificateSource)data[0], (bool)data[1], (int)data[2], (bool)data[3]);
                }
            }, useLegacyHandshake.ToString()).DisposeAsync();
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)] // SSLKEYLOGFILE is only supported on Linux for SslStream
        [InlineData(true)]
        [InlineData(false)]
        public async Task SslKeyLogFile_IsCreatedAndFilled(bool enabledBySwitch)
        {
            if (PlatformDetection.IsDebugLibrary(typeof(SslStream).Assembly) && !enabledBySwitch)
            {
                // AppCtxSwitch is not checked for SSLKEYLOGFILE in Debug builds, the same code path
                // will be tested by the enabledBySwitch = true case. Skip it here.
                return;
            }

            if (PlatformDetection.IsOpenSsl3_5 && !enabledBySwitch)
            {
                // OpenSSL 3.5 and later versions log into file in SSLKEYLOGFILE environment variable by default,
                // regardless of AppContext switch.
                return;
            }

            var psi = new ProcessStartInfo();
            var tempFile = Path.GetTempFileName();
            psi.Environment.Add("SSLKEYLOGFILE", tempFile);

            await RemoteExecutor.Invoke(async (enabledBySwitch) =>
            {
                if (bool.Parse(enabledBySwitch))
                {
                    AppContext.SetSwitch("System.Net.EnableSslKeyLogging", true);
                }

                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                using (clientStream)
                using (serverStream)
                using (var client = new SslStream(clientStream))
                using (var server = new SslStream(serverStream))
                using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
                {
                    SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions();
                    clientOptions.RemoteCertificateValidationCallback = delegate { return true; };

                    SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions();
                    serverOptions.ServerCertificate = certificate;

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions),
                        server.AuthenticateAsServerAsync(serverOptions));

                    await TestHelper.PingPong(client, server);
                }
            }, enabledBySwitch.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();

            if (enabledBySwitch)
            {
                Assert.True(File.ReadAllText(tempFile).Length > 0);
            }
            else
            {
                Assert.True(File.ReadAllText(tempFile).Length == 0);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)] // OpenSSL configuration is only used on Linux
        public async Task MalformedOpenSslConfig_DoesNotCrash()
        {
            // This test verifies that when OpenSSL has a malformed configuration,
            // the SSL initialization gracefully falls back to defaults instead of crashing.

            // Create a malformed OpenSSL configuration file
            var tempConfigFile = Path.GetTempFileName();
            try
            {
                // Write a malformed config that references a non-existent provider section
                File.WriteAllText(tempConfigFile, @"openssl_conf = openssl_init

[openssl_init]
providers = provider_sect

[provider_sect]
default = default_sect
legacy = legacy_sect

[default_sect]
activate = 1

# The legacy_sect section is intentionally missing to cause a configuration error
");

                var psi = new ProcessStartInfo
                {
                    Environment = { { "OPENSSL_CONF", tempConfigFile } }
                };

                // The test should complete successfully without crashing
                await RemoteExecutor.Invoke(async () =>
                {
                    // Create an SSL stream and perform a handshake
                    // This will trigger SSL initialization which should gracefully handle the malformed config
                    (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                    using (clientStream)
                    using (serverStream)
                    using (var client = new SslStream(clientStream))
                    using (var server = new SslStream(serverStream))
                    using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
                    {
                        SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions();
                        clientOptions.RemoteCertificateValidationCallback = delegate { return true; };

                        SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions();
                        serverOptions.ServerCertificate = certificate;

                        // This should not crash even with malformed OpenSSL config
                        await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                            client.AuthenticateAsClientAsync(clientOptions),
                            server.AuthenticateAsServerAsync(serverOptions));

                        await TestHelper.PingPong(client, server);
                    }
                }, new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();

                // If we get here without exception, the test passed
                _output.WriteLine("Successfully handled malformed OpenSSL configuration without crashing");
            }
            finally
            {
                // Clean up the temporary config file
                if (File.Exists(tempConfigFile))
                {
                    File.Delete(tempConfigFile);
                }
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, true)]
        [InlineData(false, false, true)]
        [InlineData(null, true, false)]
        [InlineData(null, false, true)]
        public async Task SslStream_ServerDisablesCertificateDownloads_DefaultAndCompatSwitch(bool? appCtxSwitchValue, bool envVarSet, bool shouldDisableDownloads)
        {
            var psi = new ProcessStartInfo
            {
                Environment = { { "DOTNET_SYSTEM_NET_SECURITY_ENABLESERVERAIADOWNLOADS", envVarSet ? "1" : "0" } }
            };

            await RemoteExecutor.Invoke(async (appCtxSwitchValueString, shouldDisableDownloadsString) =>
            {
                if (bool.TryParse(appCtxSwitchValueString, out bool value))
                {
                    AppContext.SetSwitch("System.Net.Security.EnableServerAiaDownloads", value);
                }

                bool? disableCertificateDownloadsObserved = false;
                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                using (clientStream)
                using (serverStream)
                using (var client = new SslStream(clientStream))
                using (var server = new SslStream(serverStream, false, (sender, certificate, chain, sslPolicyErrors) =>
                {
                    Assert.NotNull(chain);
                    disableCertificateDownloadsObserved = chain.ChainPolicy.DisableCertificateDownloads;
                    return true;
                }))

                using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
                using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
                {
                    SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions
                    {
                        RemoteCertificateValidationCallback = delegate { return true; },
                        ClientCertificates = new X509Certificate2Collection(clientCertificate),
                        TargetHost = certificate.GetNameInfo(X509NameType.SimpleName, false),
                    };

                    SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificate = certificate,
                        ClientCertificateRequired = true,
                    };

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions),
                        server.AuthenticateAsServerAsync(serverOptions));

                    bool expectDisabled = bool.Parse(shouldDisableDownloadsString);
                    Assert.Equal(expectDisabled, disableCertificateDownloadsObserved);
                }
            }, appCtxSwitchValue.ToString(), shouldDisableDownloads.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        [InlineData(null, null, false)]
        [InlineData(null, true, false)]
        [InlineData(null, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, true)]
        public async Task SslStream_SchannelCredentialAiaDownloads_DefaultAndCompatSwitch(bool? appCtxSwitchValue, bool? envVarValue, bool expectAiaDownload)
        {
            var psi = new ProcessStartInfo();
            if (envVarValue is not null)
            {
                psi.Environment["DOTNET_SYSTEM_NET_SECURITY_DISABLESCHANNELCREDENTIALAIADOWNLOADS"] = envVarValue.Value ? "1" : "0";
            }
            else
            {
                psi.Environment.Remove("DOTNET_SYSTEM_NET_SECURITY_DISABLESCHANNELCREDENTIALAIADOWNLOADS");
            }

            await RemoteExecutor.Invoke(async (appCtxSwitchValueString, expectAiaDownloadString) =>
            {
                if (bool.TryParse(appCtxSwitchValueString, out bool value))
                {
                    AppContext.SetSwitch("System.Net.Security.DisableSchannelCredentialAiaDownloads", value);
                }

                bool expectAia = bool.Parse(expectAiaDownloadString);
                string testName = $"{nameof(SslStream_SchannelCredentialAiaDownloads_DefaultAndCompatSwitch)}_{Guid.NewGuid():N}";
                using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates("localhost", testName: testName);
                using X509Certificate2 rootCert = pkiHolder.Root.CloneIssuerCert();

                SslStreamCertificateContext context = SslStreamCertificateContext.Create(pkiHolder.EndEntity, additionalCertificates: null, offline: true);
                Assert.Empty(context.IntermediateCertificates);

                SslPolicyErrors observedErrors = SslPolicyErrors.None;
                int observedChainCount = 0;

                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                await using (clientStream)
                await using (serverStream)
                await using (var client = new SslStream(clientStream))
                await using (var server = new SslStream(serverStream))
                {
                    SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions
                    {
                        TargetHost = "localhost",
                        CertificateChainPolicy = new X509ChainPolicy
                        {
                            TrustMode = X509ChainTrustMode.CustomRootTrust,
                            CustomTrustStore = { rootCert },
                            RevocationMode = X509RevocationMode.NoCheck,
                            DisableCertificateDownloads = true,
                        },
                        RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                        {
                            observedErrors = sslPolicyErrors;
                            observedChainCount = chain?.ChainElements.Count ?? 0;
                            return true;
                        },
                    };

                    SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificateContext = context,
                    };

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions),
                        server.AuthenticateAsServerAsync(serverOptions));
                }

                if (expectAia)
                {
                    Assert.Equal(SslPolicyErrors.None, observedErrors);
                    Assert.Equal(3, observedChainCount);
                }
                else
                {
                    Assert.Equal(SslPolicyErrors.RemoteCertificateChainErrors, observedErrors);
                    Assert.Equal(1, observedChainCount);
                }
            }, appCtxSwitchValue.ToString(), expectAiaDownload.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }
    }
}
