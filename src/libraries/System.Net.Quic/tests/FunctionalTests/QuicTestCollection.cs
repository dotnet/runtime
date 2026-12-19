// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Quic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Security;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Collections.Generic;
using Xunit;

using static Microsoft.Quic.MsQuic;

namespace System.Net.Quic.Tests;

[CollectionDefinition(nameof(QuicTestCollection))]
public class QuicTestCollection : ICollectionFixture<QuicTestCollection>, IDisposable
{
    public static bool IsSupported => QuicListener.IsSupported && QuicConnection.IsSupported;

    public static Version MsQuicVersion { get; } = GetMsQuicVersion();

    private static readonly Dictionary<string, int> s_unobservedExceptions = new Dictionary<string, int>();
    private static readonly X509Certificate2 s_clientCertificate = System.Net.Test.Common.Configuration.Certificates.GetClientCertificate();
    private static readonly X509Certificate2 s_serverCertificate = System.Net.Test.Common.Configuration.Certificates.GetServerCertificate();

    internal static SslStreamCertificateContext ClientCertificateContext { get; } =
        SslStreamCertificateContext.Create(s_clientCertificate, additionalCertificates: null, offline: true);

    // Avoid rebuilding the default certificate chain, including issuer discovery, for every test connection.
    internal static SslStreamCertificateContext ServerCertificateContext { get; } =
        SslStreamCertificateContext.Create(s_serverCertificate, additionalCertificates: null, offline: true);

    internal static X509Certificate2 GetClientCertificate() => new X509Certificate2(s_clientCertificate);
    internal static X509Certificate2 GetServerCertificate() => new X509Certificate2(s_serverCertificate);

    public QuicTestCollection()
    {
        string msQuicLibraryVersion = GetMsQuicLibraryVersion();
        string tlsBackend = IsUsingSchannelBackend() ? "Schannel" : "OpenSSL";
        // If any of the reflection bellow breaks due to changes in "System.Net.Quic.MsQuicApi", also check and fix HttpStress project as it uses the same hack.
        Console.WriteLine($"MsQuic {(IsSupported ? "supported" : "not supported")} and using '{msQuicLibraryVersion}' {(IsSupported ? $"({tlsBackend})" : "")}.");

        if (IsSupported)
        {
            QUIC_SETTINGS settings = default(QUIC_SETTINGS);
            settings.IsSet.MaxWorkerQueueDelayUs = 1;
            settings.MaxWorkerQueueDelayUs = 2_500_000u; // 2.5s, 10x the default
            // SAFETY: To be audited
            unsafe
            {
                if (StatusFailed(GetApiTable()->SetParam(null, QUIC_PARAM_GLOBAL_SETTINGS, (uint)sizeof(QUIC_SETTINGS), (byte*)&settings)))
                {
                    Console.WriteLine($"Unable to set MsQuic MaxWorkerQueueDelayUs.");
                }
            }
        }

        EventHandler<UnobservedTaskExceptionEventArgs> eventHandler = (_, e) =>
        {
            lock (s_unobservedExceptions)
            {
                string text = e.Exception.ToString();
                s_unobservedExceptions[text] = s_unobservedExceptions.GetValueOrDefault(text) + 1;
            }
        };
        TaskScheduler.UnobservedTaskException += eventHandler;
    }

    public void Dispose()
    {
        foreach (X509Certificate2 certificate in ClientCertificateContext.IntermediateCertificates)
        {
            certificate.Dispose();
        }

        foreach (X509Certificate2 certificate in ServerCertificateContext.IntermediateCertificates)
        {
            certificate.Dispose();
        }

        s_clientCertificate.Dispose();
        s_serverCertificate.Dispose();

        if (!IsSupported)
        {
            return;
        }

        long[] counters = new long[(int)QUIC_PERFORMANCE_COUNTERS.MAX];
        int countersAvailable;

        int status;
        fixed (long* pCounters = counters)
        {
            uint size = (uint)counters.Length * sizeof(long);
            // SAFETY: To be audited
            unsafe
            {
                status = GetApiTable()->GetParam(null, QUIC_PARAM_GLOBAL_PERF_COUNTERS, &size, (byte*)pCounters);
            }
            countersAvailable = (int)size / sizeof(long);
        }

        if (StatusFailed(status))
        {
            Console.WriteLine($"Failed to read MsQuic counters: {status}");
            return;
        }

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("MsQuic Counters:");

        int maxlen = Enum.GetNames(typeof(QUIC_PERFORMANCE_COUNTERS)).Max(s => s.Length);
        void DumpCounter(QUIC_PERFORMANCE_COUNTERS counter)
        {
            var name = $"{counter}:".PadRight(maxlen + 1);
            var index = (int)counter;
            var value = index < countersAvailable ? counters[(int)counter].ToString() : "N/A";
            sb.AppendLine($"    {counter} {value}");
        }

        DumpCounter(QUIC_PERFORMANCE_COUNTERS.CONN_CREATED);
        DumpCounter(QUIC_PERFORMANCE_COUNTERS.CONN_HANDSHAKE_FAIL);
        DumpCounter(QUIC_PERFORMANCE_COUNTERS.CONN_APP_REJECT);
        DumpCounter(QUIC_PERFORMANCE_COUNTERS.CONN_LOAD_REJECT);

        Console.WriteLine(sb.ToString());

        Console.WriteLine($"Unobserved exceptions of {s_unobservedExceptions.Count} different types: {Environment.NewLine}{string.Join(Environment.NewLine + new string('=', 120) + Environment.NewLine, s_unobservedExceptions.Select(pair => $"Count {pair.Value}: {pair.Key}"))}");
    }

    internal static bool IsWindowsVersionWithSchannelSupport()
    {
        // copied from MsQuicApi implementation to avoid triggering the static constructor
        Version minWindowsVersion = new Version(10, 0, 20145, 1000);
        return OperatingSystem.IsWindowsVersionAtLeast(minWindowsVersion.Major, minWindowsVersion.Minor, minWindowsVersion.Build, minWindowsVersion.Revision);
    }

    private static Version GetMsQuicVersion()
    {
        Type msQuicApiType = Type.GetType("System.Net.Quic.MsQuicApi, System.Net.Quic");

        return (Version)msQuicApiType.GetProperty("Version", BindingFlags.NonPublic | BindingFlags.Static).GetGetMethod(true).Invoke(null, Array.Empty<object?>());
    }

    private static string? GetMsQuicLibraryVersion()
    {
        Type msQuicApiType = Type.GetType("System.Net.Quic.MsQuicApi, System.Net.Quic");

        return (string)msQuicApiType.GetProperty("MsQuicLibraryVersion", BindingFlags.NonPublic | BindingFlags.Static).GetGetMethod(true).Invoke(null, Array.Empty<object?>());
    }

    internal static bool IsUsingSchannelBackend()
    {
        Type msQuicApiType = Type.GetType("System.Net.Quic.MsQuicApi, System.Net.Quic");

        return (bool)msQuicApiType.GetProperty("UsesSChannelBackend", BindingFlags.NonPublic | BindingFlags.Static).GetGetMethod(true).Invoke(null, Array.Empty<object?>());
    }

    [DynamicDependency("_handle", typeof(QuicConnection))]
    internal static QUIC_SETTINGS DisableConnectionKeepAlive(QuicConnection connection)
    {
        FieldInfo? field = typeof(QuicConnection).GetField("_handle", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        SafeHandle handle = Assert.IsAssignableFrom<SafeHandle>(field.GetValue(connection));
        QUIC_API_TABLE* apiTable;
        // SAFETY: To be audited
        unsafe
        {
            apiTable = GetApiTable();
        }
        bool addedReference = false;
        try
        {
            handle.DangerousAddRef(ref addedReference);
            QUIC_HANDLE* nativeHandle = (QUIC_HANDLE*)handle.DangerousGetHandle();
            Assert.NotEqual(0u, ReadSettings().KeepAliveIntervalMs);

            QUIC_SETTINGS settings = default;
            settings.IsSet.KeepAliveIntervalMs = 1;
            settings.KeepAliveIntervalMs = 0;
            int status;
            // SAFETY: To be audited
            unsafe
            {
                status = apiTable->SetParam(nativeHandle, QUIC_PARAM_CONN_SETTINGS, (uint)sizeof(QUIC_SETTINGS), &settings);
            }
            Assert.False(StatusFailed(status), $"Disabling connection keep-alive failed: 0x{status:X8}");

            return ReadSettings();

            QUIC_SETTINGS ReadSettings()
            {
                QUIC_SETTINGS currentSettings = default;
                uint length = (uint)sizeof(QUIC_SETTINGS);
                int status;
                // SAFETY: To be audited
                unsafe
                {
                    status = apiTable->GetParam(nativeHandle, QUIC_PARAM_CONN_SETTINGS, &length, &currentSettings);
                }
                Assert.False(StatusFailed(status), $"Reading connection settings failed: 0x{status:X8}");
                Assert.True(length >= (uint)Marshal.OffsetOf<QUIC_SETTINGS>(nameof(QUIC_SETTINGS.KeepAliveIntervalMs)) + sizeof(uint));
                return currentSettings;
            }
        }
        finally
        {
            if (addedReference)
            {
                handle.DangerousRelease();
            }
            GC.KeepAlive(connection);
        }
    }

    private static unsafe QUIC_API_TABLE* GetApiTable()
    {
        Type msQuicApiType = Type.GetType("System.Net.Quic.MsQuicApi, System.Net.Quic");
        object msQuicApiInstance = msQuicApiType.GetProperty("Api", BindingFlags.NonPublic | BindingFlags.Static).GetGetMethod(true).Invoke(null, Array.Empty<object?>());
        // SAFETY: To be audited
        unsafe
        {
            return (QUIC_API_TABLE*)Pointer.Unbox(msQuicApiType.GetProperty("ApiTable").GetGetMethod().Invoke(msQuicApiInstance, Array.Empty<object?>()));
        }
    }
}
