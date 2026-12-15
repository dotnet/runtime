// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Http;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;

public partial class MultiThreadingTest
{
    [JSImport("globalThis.Date.now")]
    private static partial double DateNow();

    [JSExport]
    public static async Task<int> Run()
    {
        int failures = 0;
        int mainTid = Environment.CurrentManagedThreadId;
        TestOutput.WriteLine($"main SynchronizationContext={SynchronizationContext.Current?.GetType().Name}");

        Uri url = new Uri(HttpTest.GetOriginUrl() + "/main.js");

        int workerTid = 0;
        bool workerInterop = false;
        await RunOnWebWorker(async () =>
        {
            workerInterop = DateNow() > 0;
            await Task.Delay(10);
            workerTid = Environment.CurrentManagedThreadId;
        });
        Check(workerInterop && workerTid != 0 && workerTid != mainTid, "JSWebWorker interop", ref failures);
        Check(Environment.CurrentManagedThreadId == mainTid, "resumed on main thread after JSWebWorker", ref failures);

        using HttpClient client = new HttpClient();
        string body = await client.GetStringAsync(url);
        Check(body.Length > 0 && Environment.CurrentManagedThreadId == mainTid, "async HttpClient", ref failures);

        // HttpClient.Send is annotated unsupported on browser because single-threaded runtimes throw.
#pragma warning disable CA1416
        using (HttpResponseMessage response = client.Send(new HttpRequestMessage(HttpMethod.Get, url)))
#pragma warning restore CA1416
        {
            Check(response.IsSuccessStatusCode, "sync HttpClient.Send", ref failures);
        }

        int workerBodyLength = 0;
        await RunOnWebWorker(async () =>
        {
            using HttpClient workerClient = new HttpClient();
            workerBodyLength = (await workerClient.GetStringAsync(url)).Length;
        });
        Check(workerBodyLength == body.Length, "HttpClient on JSWebWorker", ref failures);
        Check(Environment.CurrentManagedThreadId == mainTid, "resumed on main thread at end", ref failures);

        TestOutput.WriteLine($"failures={failures}");
        return failures == 0 ? 42 : 1;
    }

    private static void Check(bool ok, string name, ref int failures)
    {
        TestOutput.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
        if (!ok)
        {
            failures++;
        }
    }

    // JSWebWorker is not in the reference assembly yet.
    private static Task RunOnWebWorker(Func<Task> body)
    {
        Type type = Type.GetType("System.Runtime.InteropServices.JavaScript.JSWebWorker, System.Runtime.InteropServices.JavaScript", throwOnError: true)!;
        var method = type.GetMethod("RunAsync", [typeof(Func<Task>), typeof(CancellationToken)])!;
        return (Task)method.Invoke(null, [body, CancellationToken.None])!;
    }
}
