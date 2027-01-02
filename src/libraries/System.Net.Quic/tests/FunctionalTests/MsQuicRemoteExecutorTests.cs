// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Quic.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    [Collection(nameof(QuicTestCollection))]
    [ConditionalClass(typeof(QuicTestBase), nameof(QuicTestBase.IsSupported), nameof(QuicTestBase.IsNotArm32CoreClrStressTest))]
    public class MsQuicRemoteExecutorTests : QuicTestBase
    {
        public static bool IsSchannelRemoteExecutorSupported =>
            RemoteExecutor.IsSupported && QuicTestCollection.IsUsingSchannelBackend();

        public MsQuicRemoteExecutorTests()
            : base(null!) { }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SslKeyLogFile_IsCreatedAndFilled(bool enabledBySwitch)
        {
            if (PlatformDetection.IsDebugLibrary(typeof(QuicConnection).Assembly) && !enabledBySwitch)
            {
                // AppCtxSwitch is not checked for SSLKEYLOGFILE in Debug builds, the same code path
                // will be tested by the enabledBySwitch = true case. Skip it here.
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

                (QuicConnection clientConnection, QuicConnection serverConnection) = await CreateConnectedQuicConnection();
                await clientConnection.DisposeAsync();
                await serverConnection.DisposeAsync();
            }
            , enabledBySwitch.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();

            if (enabledBySwitch)
            {
                Assert.True(File.ReadAllText(tempFile).Length > 0);
            }
            else
            {
                Assert.True(File.ReadAllText(tempFile).Length == 0);
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, true)]
        [InlineData(false, false, true)]
        [InlineData(null, true, false)]
        [InlineData(null, false, true)]
        public async Task Server_DisablesCertificateDownloads_DefaultAndCompatSwitch(bool? appCtxSwitchValue, bool envVarSet, bool shouldDisableDownloads)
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

                bool? disableCertificateDownloadsObserved = null;
                var listenerOptions = new QuicListenerOptions()
                {
                    ListenEndPoint = new IPEndPoint(IPAddress.Loopback, 0),
                    ApplicationProtocols = new List<SslApplicationProtocol>() { ApplicationProtocol },
                    ConnectionOptionsCallback = (_, _, _) =>
                    {
                        var serverOptions = CreateQuicServerOptions();
                        serverOptions.ServerAuthenticationOptions.ClientCertificateRequired = true;
                        serverOptions.ServerAuthenticationOptions.RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                        {
                            Assert.NotNull(chain);
                            disableCertificateDownloadsObserved = chain.ChainPolicy.DisableCertificateDownloads;
                            return true;
                        };
                        return ValueTask.FromResult(serverOptions);
                    }
                };

                await using QuicListener listener = await CreateQuicListener(listenerOptions);
                QuicClientConnectionOptions clientOptions = CreateQuicClientOptions(listener.LocalEndPoint);
                clientOptions.ClientAuthenticationOptions.ClientCertificates = new X509CertificateCollection() { ClientCertificate };

                (QuicConnection clientConnection, QuicConnection serverConnection) = await CreateConnectedQuicConnection(clientOptions, listener);
                await clientConnection.DisposeAsync();
                await serverConnection.DisposeAsync();

                Assert.Equal(bool.Parse(shouldDisableDownloadsString), disableCertificateDownloadsObserved);
            }, appCtxSwitchValue.ToString(), shouldDisableDownloads.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }

        [ConditionalTheory(typeof(MsQuicRemoteExecutorTests), nameof(IsSchannelRemoteExecutorSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        [InlineData(null, null, false)]
        [InlineData(null, true, true)]
        [InlineData(null, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        public async Task MsQuic_SchannelCredentialAiaDownloads_DefaultAndCompatSwitch(bool? appCtxSwitchValue, bool? envVarValue, bool expectDisabled)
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

            await RemoteExecutor.Invoke(async (appCtxSwitchValueString, expectDisabledString) =>
            {
                if (bool.TryParse(appCtxSwitchValueString, out bool value))
                {
                    AppContext.SetSwitch("System.Net.Security.DisableSchannelCredentialAiaDownloads", value);
                }

                bool isDisabled = bool.Parse(expectDisabledString);
                string testName = $"{nameof(MsQuic_SchannelCredentialAiaDownloads_DefaultAndCompatSwitch)}_{Guid.NewGuid():N}";
                using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates("localhost", testName: testName);
                using X509Certificate2 rootCert = pkiHolder.Root.CloneIssuerCert();

                SslPolicyErrors observedErrors = SslPolicyErrors.None;
                int observedChainCount = 0;

                // When DisableSchannelCredentialAiaDownloads is enabled, MsQuicConfiguration builds an
                // SslStreamCertificateContext in-process for ServerCertificate (populating the intermediate
                // CA in the store); by default it skips that managed chain build.
                QuicListenerOptions listenerOptions = CreateQuicListenerOptions(changeServerOptions: serverOptions =>
                {
                    serverOptions.ServerAuthenticationOptions.ServerCertificate = pkiHolder.EndEntity;
                    serverOptions.ServerAuthenticationOptions.ServerCertificateContext = null;
                });

                QuicClientConnectionOptions clientOptions = CreateQuicClientOptions(new IPEndPoint(IPAddress.Loopback, 0));
                clientOptions.ClientAuthenticationOptions.TargetHost = "localhost";
                clientOptions.ClientAuthenticationOptions.CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { rootCert },
                    RevocationMode = X509RevocationMode.NoCheck,
                    DisableCertificateDownloads = true,
                };
                clientOptions.ClientAuthenticationOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    observedErrors = sslPolicyErrors;
                    observedChainCount = chain?.ChainElements.Count ?? 0;
                    return true;
                };

                (QuicConnection clientConnection, QuicConnection serverConnection) = await CreateConnectedQuicConnection(clientOptions, listenerOptions);
                await clientConnection.DisposeAsync();
                await serverConnection.DisposeAsync();

                if (isDisabled)
                {
                    Assert.Equal(SslPolicyErrors.None, observedErrors);
                    Assert.Equal(3, observedChainCount);
                }
                else
                {
                    Assert.Equal(SslPolicyErrors.RemoteCertificateChainErrors, observedErrors);
                    Assert.Equal(1, observedChainCount);
                }
            }, appCtxSwitchValue.ToString(), expectDisabled.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }
    }
}
