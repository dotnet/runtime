// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;

#nullable enable

public static partial class MainThreadExportTest
{
    private const string InteropFixtureModule = "main-thread-interop-fixture";
    private const string InteropFixturePath = "../main-thread-interop-fixture.js";

    private static readonly TaskCompletionSource s_release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly TaskCompletionSource s_untilExit = new();

#if TEST_DEFERRED_MAIN_INTEROP
    private static readonly TaskCompletionSource s_mainRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly int[] s_entries = GC.AllocateArray<int>(1, pinned: true);

    internal static async Task WaitForMainRelease()
    {
        string reply = await InvokeWindow(null, 0, [0, 255]);
        if (reply != "startup:0:00FF")
            throw new InvalidOperationException($"Unexpected response from the Window during Main startup: '{reply}'");

        Console.WriteLine("Managed Main waiting for an export");
        await s_mainRelease.Task;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static unsafe Task<int> GetEntryAddress(int unused)
        => Task.FromResult((int)Unsafe.AsPointer(ref s_entries[0]));

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static async Task<int> RecordEntry(int value)
    {
        AssertMain();
        AddEntry(value);
        if (value == 1)
            await s_release.Task;

        return value;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> ReleaseMain(int value)
    {
        AssertMain();
        s_mainRelease.SetResult();
        return Task.FromResult(value);
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    public static async Task<string> ExchangeWithWindow(string? id, int value, byte[] payload)
    {
        AssertMain();
        if (value is 1 or 2)
            AddEntry(value + 3);
        return await InvokeWindow(id, value, payload);
    }

    private static void AddEntry(int value) => Interlocked.Exchange(ref s_entries[0], s_entries[0] * 10 + value);

    [JSImport("invoke", "main-thread-window-fixture")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    private static partial Task<string> InvokeWindow(string? id, int value, byte[] payload);
#endif

    [ThreadStatic]
    private static bool t_isMain;

    internal static void MarkMain()
    {
        if (Abs(-5) != 5)
            throw new InvalidOperationException("The startup import did not execute on managed Main");

        t_isMain = true;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static async Task<int> RoundTrip(int value)
    {
        AssertMain();
        switch (value)
        {
            case 41:
                await s_release.Task;
                break;
            case -1:
                throw new InvalidOperationException("Intentional export fault");
            case -2:
                await Task.FromCanceled(new CancellationToken(canceled: true));
                break;
            case 62:
                GC.KeepAlive(new byte[128 * 1024 * 1024]);
                break;
            case 61:
                Console.WriteLine("Export waiting for exit");
                await s_untilExit.Task;
                break;
        }

        AssertMain();
        return value + 1;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> Release(int value)
    {
        AssertMain();
        s_release.SetResult();
        return Task.FromResult(value - 1);
    }

    [JSImport("globalThis.Math.abs")]
    private static partial int Abs(int value);

    [JSImport("roundTripOnMain", InteropFixtureModule)]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    private static partial Task<int> RoundTripOnMain(int value);

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static async Task<int> RealmLocalImport(int value)
    {
        AssertMain();
        using JSObject module = await JSHost.ImportAsync(InteropFixtureModule, InteropFixturePath);
        if (await RoundTripOnMain(value) != value + 1)
            throw new InvalidOperationException("The realm-local fixture did not round-trip the managed export");

        int result = Abs(value);
        await Task.Run(() =>
        {
            string englishName = CultureInfo.GetCultureInfo("fr-FR").EnglishName;
            if (englishName != "French (France)")
                throw new InvalidOperationException($"Unexpected English culture name: '{englishName}'");

            try
            {
                Abs(value);
            }
            catch (PlatformNotSupportedException)
            {
                return;
            }

            throw new InvalidOperationException("The cached import executed outside its JavaScript realm");
        });
        AssertMain();
        return result;
    }

    [JSImport("createProxy", InteropFixtureModule)]
    private static partial JSObject CreateProxy();

    [JSImport("hasProxy", InteropFixtureModule)]
    private static partial bool HasProxy();

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static async Task<int> FinalizeProxy(int value)
    {
        AssertMain();
        using JSObject module = await JSHost.ImportAsync(InteropFixtureModule, InteropFixturePath);
        CreateUnrootedProxy();

        await Task.Run(static () =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        });
        // Give releases already posted by the finalizer their turn on Main.
        await Task.Yield();

        AssertMain();
        if (HasProxy())
            throw new InvalidOperationException("The finalizer did not release the proxy on managed Main");

        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateUnrootedProxy()
    {
        JSObject proxy = CreateProxy();
        if (!HasProxy())
            throw new InvalidOperationException("The JavaScript object did not acquire a proxy");

        GC.KeepAlive(proxy);
    }

    internal static void AssertMain()
    {
        if (!t_isMain)
            throw new InvalidOperationException("The export did not execute on managed Main");
    }
}
