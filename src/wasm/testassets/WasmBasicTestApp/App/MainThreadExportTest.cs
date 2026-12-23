// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;

public static partial class MainThreadExportTest
{
    private static readonly TaskCompletionSource s_release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly TaskCompletionSource s_untilExit = new();

    [ThreadStatic]
    private static bool t_isMain;

    internal static void MarkMain()
    {
        string englishName = CultureInfo.GetCultureInfo("fr-FR").EnglishName;
        if (englishName != "French (France)")
            throw new InvalidOperationException($"Unexpected English culture name: '{englishName}'");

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

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static async Task<int> RealmLocalImport(int value)
    {
        AssertMain();
        int result = Abs(value);
        await Task.Run(() =>
        {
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

    internal static void AssertMain()
    {
        if (!t_isMain)
            throw new InvalidOperationException("The export did not execute on managed Main");
    }
}
