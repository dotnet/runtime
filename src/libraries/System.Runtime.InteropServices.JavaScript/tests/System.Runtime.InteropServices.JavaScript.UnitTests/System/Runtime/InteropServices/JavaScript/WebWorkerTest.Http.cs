// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using System.Threading;
using System.Net.Http;
using Xunit;
using System.IO;
using System.Text;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    public class WebWorkerHttpTest : WebWorkerTestBase
    {
        #region HTTP

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task HttpClient_ContentInSameThread(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            var uri = WebWorkerTestHelper.GetOriginUrl() + "/test.json";

            await executor.Execute(async () =>
            {
                using var client = new HttpClient();
                using var response = await client.GetAsync(uri);
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync();
                Assert.Contains("hello", body);
                Assert.Contains("world", body);
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetBlockingFriendlyTargetThreads))]
        public async Task HttpClient_SyncSend(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            var uri = WebWorkerTestHelper.GetOriginUrl() + "/test.json";

            await executor.Execute(() =>
            {
                using var client = new HttpClient();

                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                using (var response = client.Send(request, HttpCompletionOption.ResponseContentRead))
                {
                    response.EnsureSuccessStatusCode();
                    using var reader = new StreamReader(response.Content.ReadAsStream());
                    var body = reader.ReadToEnd();
                    Assert.Contains("hello", body);
                    Assert.Contains("world", body);
                }

                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                using (var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();
                    using var stream = response.Content.ReadAsStream();
                    using var ms = new MemoryStream();
                    var buffer = new byte[3];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ms.Write(buffer, 0, read);
                    }
                    var body = Encoding.UTF8.GetString(ms.ToArray());
                    Assert.Contains("hello", body);
                    Assert.Contains("world", body);
                }

                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    request.Options.Set(WebAssemblyEnableStreamingResponseKey, false);
                    using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead);
                    response.EnsureSuccessStatusCode();
                    using var reader = new StreamReader(response.Content.ReadAsStream());
                    var body = reader.ReadToEnd();
                    Assert.Contains("hello", body);
                    Assert.Contains("world", body);
                }
                return Task.CompletedTask;
            }, cts.Token);
        }

        // the test host configures jsThreadBlockingMode: "ThrowWhenBlockingWait", which applies to JSWebWorker threads
        [Fact]
        public async Task HttpClient_SyncSend_JSWebWorker_Throws()
        {
            using var cts = CreateTestCaseTimeoutSource();
            var uri = WebWorkerTestHelper.GetOriginUrl() + "/test.json";

            await new Executor(ExecutorType.JSWebWorker).Execute(() =>
            {
                using var client = new HttpClient();
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                Assert.Throws<PlatformNotSupportedException>(() => client.Send(request));
                return Task.CompletedTask;
            }, cts.Token);
        }

        private static HttpRequestOptionsKey<bool> WebAssemblyEnableStreamingResponseKey = new("WebAssemblyEnableStreamingResponse");
        private static HttpRequestOptionsKey<bool> WebAssemblyEnableStreamingRequestKey = new("WebAssemblyEnableStreamingRequest");
        private static string HelloJson = "{'hello':'world'}".Replace('\'', '"');
        private static string EchoStart = "{\"Method\":\"POST\",\"Url\":\"/Echo.ashx";

        private async Task HttpClient_ActionInDifferentThread(string url, Executor executor1, Executor executor2, Func<HttpResponseMessage, Task> e2Job)
        {
            using var cts = CreateTestCaseTimeoutSource();

            var e1Job = async (Task e2done, TaskCompletionSource<HttpResponseMessage> e1State) =>
            {
                using var ms = new MemoryStream();
                await ms.WriteAsync(Encoding.UTF8.GetBytes(HelloJson));

                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Content = new StreamContent(ms);
                using var client = new HttpClient();
                var pr = client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                using var response = await pr;

                // share the state with the E2 continuation
                e1State.SetResult(response);

                await e2done;
            };
            await ActionsInDifferentThreads<HttpResponseMessage>(executor1, executor2, e1Job, e2Job, cts);
        }

        [Theory, MemberData(nameof(GetTargetThreads2x))]
        public async Task HttpClient_ContentInDifferentThread(Executor executor1, Executor executor2)
        {
            var url = WebWorkerTestHelper.LocalHttpEcho + "?guid=" + Guid.NewGuid();
            await HttpClient_ActionInDifferentThread(url, executor1, executor2, async (HttpResponseMessage response) =>
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync();
                Assert.StartsWith(EchoStart, body);
            });
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/98101")]
        [Theory, MemberData(nameof(GetTargetThreads2x))]
        public async Task HttpClient_CancelInDifferentThread(Executor executor1, Executor executor2)
        {
            var url = WebWorkerTestHelper.LocalHttpEcho + "?delay10sec=true&guid=" + Guid.NewGuid();
            await HttpClient_ActionInDifferentThread(url, executor1, executor2, async (HttpResponseMessage response) =>
            {
                await Assert.ThrowsAsync<TaskCanceledException>(async () =>
                {
                    CancellationTokenSource cts = new CancellationTokenSource();
                    var promise = response.Content.ReadAsStringAsync(cts.Token);
                    WebWorkerTestHelper.Log("HttpClient_CancelInDifferentThread: ManagedThreadId: " + Environment.CurrentManagedThreadId);
                    cts.Cancel();
                    var res = await promise;
                    throw new Exception("This should be unreachable: " + res);
                });
            });
        }

        #endregion
    }
}
