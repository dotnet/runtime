// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.CommandLine;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace HttpServer
{
    public sealed class Session
    {
        public Task CurrentDelay { get; set; } = Task.CompletedTask;
        public int Started { get; set; } = 0;
        public int Finished { get; set; } = 0;
    }

    public sealed record FileContent(byte[] buffer, string hash);

    public sealed class Program
    {
        internal static bool Verbose = false;
        private static string URLSuffix = "";
        private static bool UseChromeDriver = false;
        internal static string? ChromeDriverExitLine = null;
        private static SeleniumHelper? seleniumHelper;
        private ConcurrentDictionary<string, Session> Sessions = new ConcurrentDictionary<string, Session>();
        private Dictionary<string, FileContent> cache = new(StringComparer.OrdinalIgnoreCase);

        private static RootCommand CreateCommand()
        {
            var suffixOption = new Option<string?>("-s")
            {
                Description = "URL suffix"
            };
            var chromeDriverOption = new Option<bool>("--chromedriver")
            {
                Description = "Use ChromeDriver"
            };
            var chromeDriverExitLineOption = new Option<string?>("--chromedriver-exit-line")
            {
                Description = "Regex to match against ChromeDriver output to exit. This forces verbose output."
            };
            var verboseOption = new Option<bool>("--verbose", "-v")
            {
                Description = "Output more information during the server run."
            };
            var command = new RootCommand("Simple HTTP server for the browser-bench sample.")
            {
                TreatUnmatchedTokensAsErrors = false
            };
            command.Options.Add(suffixOption);
            command.Options.Add(chromeDriverOption);
            command.Options.Add(chromeDriverExitLineOption);
            command.Options.Add(verboseOption);
            command.SetAction(result =>
            {
                URLSuffix = result.GetValue(suffixOption) ?? "";
                UseChromeDriver = result.GetValue(chromeDriverOption);
                ChromeDriverExitLine = result.GetValue(chromeDriverExitLineOption);
                Verbose = result.GetValue(verboseOption) || ChromeDriverExitLine is not null;
                return Run();
            });
            return command;
        }

        public static int Main(string[] args) => CreateCommand().Parse(args).Invoke();

        private static int Run()
        {
            if (!HttpListener.IsSupported)
            {
                Console.WriteLine("error: HttpListener is not supported.");
                return -1;
            }

            // retry upto 9 times to find free port
            for (int i = 0; i < 10; i++)
            {
                if (new Program().StartServer())
                    break;
            }

            seleniumHelper?.Dispose();

            return 0;
        }

        private bool StartServer()
        {
            var port = 8000 + Random.Shared.Next(1000);
            var listener = new HttpListener();
            var url = $"http://localhost:{port}/";
            listener.Prefixes.Add(url);

            try
            {
                listener.Start();
            }
            catch (HttpListenerException)
            {
                return false;
            }

            Console.WriteLine($"Listening on {url}");
            OpenUrl(url + URLSuffix);

            while (true)
                HandleRequest(listener);
        }

        private void OpenUrl(string url)
        {
            if (UseChromeDriver)
            {
                new Thread(() => {
                    seleniumHelper = new SeleniumHelper();
                    seleniumHelper.OpenUrl(url);
                }).Start();
            }
            else
                OpenUrlWithDefaultBrowser(url);
        }

        private void OpenUrlWithDefaultBrowser(string url)
        {
            var proc = new Process();
            var si = new ProcessStartInfo();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                si.FileName = url;
                si.UseShellExecute = true;
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                si.FileName = "xdg-open";
                si.ArgumentList.Add(url);
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                si.FileName = "open";
                si.ArgumentList.Add(url);
            }
            else
            {
                Console.WriteLine("Don't know how to open url on this OS platform");
            }

            proc.StartInfo = si;
            proc.Start();
        }

        private void HandleRequest(HttpListener listener)
        {
            var context = listener.GetContext();
            if (Verbose)
                Console.WriteLine($"request url: {context.Request.Url}");

            if (context.Request.HttpMethod == "GET")
                ServeAsync(context);
            else if (context.Request.HttpMethod == "POST")
                ReceivePostAsync(context);
        }

        private async Task<FileContent?> GetFileContent(string path)
        {
            if (Verbose)
                await Console.Out.WriteLineAsync($"get content for: {path}");

            if (cache.ContainsKey(path))
            {
                if (Verbose)
                    await Console.Out.WriteLineAsync($"returning cached content for: {path}");

                return cache[path];
            }

            var content = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
            if (content == null)
                return null;

            if (Verbose)
                await Console.Out.WriteLineAsync($"adding content to cache for: {path}");

            using HashAlgorithm hashAlgorithm = SHA256.Create();
            byte[] hash = hashAlgorithm.ComputeHash(content);
            var fc = new FileContent(content, "sha256-" + Convert.ToBase64String(hash));

            cache[path] = fc;

            return fc;
        }

        private async void ReceivePostAsync(HttpListenerContext context)
        {
            if (Verbose)
            {
                Console.WriteLine("got POST request");
                Console.WriteLine($"  content type: {context.Request.ContentType}");
            }

            var url = context.Request.Url;
            if (url == null)
                return;

            var path = url.LocalPath;
            var contentType = context.Request.ContentType;
            if (contentType != null && contentType.StartsWith("text/plain") && path.StartsWith("/"))
            {
                path = path.Substring(1);
                var split = path.Split('=');
                string cmd;
                if (split.Length > 1)
                {
                    cmd = split[0];
                    path = split[1];
                } else
                    cmd = "rewrite";

                if (Verbose)
                    Console.WriteLine($"  POST cmd: {cmd} path: '{path}'");

                var content = await new StreamReader(context.Request.InputStream).ReadToEndAsync().ConfigureAwait(false);

                switch (cmd) {
                    case "rewrite":
                        await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
                        break;
                    case "log":
                        await File.AppendAllTextAsync(path, content + "\n").ConfigureAwait(false); 
                        Console.WriteLine($"  log: {content}");
                        break;
                    default:
                        Console.WriteLine($"  unknown command: {cmd}");
                        break;
                }
            }
            else
                return;

            var stream = context.Response.OutputStream;
            stream.Close();
            context.Response.Close();
        }

        private async void ServeAsync(HttpListenerContext context)
        {
            if (Verbose)
                Console.WriteLine("got GET request");

            var request = context.Request;
            var url = request.Url;
            if (url == null)
                return;

            string path = url.LocalPath.EndsWith("/") ? url.LocalPath + "index.html" : url.LocalPath;
            if (Verbose)
                Console.WriteLine($"  serving: {path}");

            Session? session = null;
            var throttleMbps = 0.0;
            var latencyMs = 0;
            string? sessionId = null;
            if (path.StartsWith("/unique/")) // like /unique/7a3da2c7-bf35-477e-a585-a207ea30730c/dotnet.js
            {
                sessionId = path.Substring(0, 45);
                session = Sessions.GetOrAdd(sessionId, new Session());
                path = path.Substring(45);
                throttleMbps = 30.0;
                latencyMs = 100;
            }
            else if (path.StartsWith("/"))
                path = path.Substring(1);

            FileContent? fc;
            try
            {
                fc = await GetFileContent(path);

                if (fc != null && throttleMbps > 0)
                {
                    double delaySeconds = (fc.buffer.Length * 8) / (throttleMbps * 1024 * 1024);
                    int delayMs = (int)(delaySeconds * 1000);
                    if (session != null)
                    {
                        Task currentDelay;
                        int myIndex;
                        lock (session)
                        {
                            currentDelay = session.CurrentDelay;
                            myIndex = session.Started;
                            session.Started++;
                        }

                        while (true)
                        {
                            // wait for everybody else to finish in this while loop
                            await currentDelay;

                            lock (session)
                            {
                                // it's my turn to insert delay for others
                                if (session.Finished == myIndex)
                                {
                                    session.CurrentDelay = Task.Delay(delayMs);
                                    break;
                                }
                                else
                                {
                                    currentDelay = session.CurrentDelay;
                                }
                            }
                        }
                        // wait my own delay
                        await Task.Delay(delayMs + latencyMs);

                        lock (session)
                        {
                            session.Finished++;
                            if (session.Finished == session.Started)
                            {
                                Sessions.TryRemove(sessionId!, out _);
                            }
                        }
                    }
                    else
                    {
                        await Task.Delay(delayMs + latencyMs);
                    }
                }
            }
            catch (System.IO.DirectoryNotFoundException)
            {
                if (Verbose)
                    Console.WriteLine($"Not found: {path}");
                fc = null;
            }
            catch (Exception ex)
            {
                if (Verbose)
                    Console.WriteLine($"Exception: {ex}");
                fc = null;
            }

            if (fc != null)
            {
                string? contentType = null;
                if (path.EndsWith(".wasm"))
                    contentType = "application/wasm";
                if (path.EndsWith(".webcil") || path.EndsWith(".dll") || path.EndsWith(".pdb"))
                    contentType = "application/octet-stream";
                if (path.EndsWith(".json"))
                    contentType = "application/json";
                if (path.EndsWith(".js") || path.EndsWith(".mjs") || path.EndsWith(".cjs"))
                    contentType = "text/javascript";

                var stream = context.Response.OutputStream;

                // test download re-try
                if (url.Query.Contains("testError"))
                {
                    Console.WriteLine("Faking 500 " + url);
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    await stream.WriteAsync(fc.buffer, 0, 0).ConfigureAwait(false);
                    await stream.FlushAsync();
                    context.Response.Close();
                    return;
                }

                if (contentType != null)
                    context.Response.ContentType = contentType;

                // context.Response.AppendHeader("cache-control", "public, max-age=31536000");
                context.Response.AppendHeader("Cross-Origin-Embedder-Policy", "require-corp");
                context.Response.AppendHeader("Cross-Origin-Opener-Policy", "same-origin");
                context.Response.AppendHeader("Timing-Allow-Origin", "*");
                context.Response.AppendHeader("ETag", fc.hash);

                // test download re-try
                if (url.Query.Contains("testAbort"))
                {
                    Console.WriteLine("Faking abort " + url);
                    context.Response.ContentLength64 = fc.buffer.Length;
                    await stream.WriteAsync(fc.buffer, 0, 10).ConfigureAwait(false);
                    await stream.FlushAsync();
                    await Task.Delay(100);
                    context.Response.Abort();
                    return;
                }
                var ifNoneMatch = context.Request.Headers.Get("If-None-Match");
                if (ifNoneMatch == fc.hash)
                {
                    context.Response.StatusCode = 304;
                    await stream.FlushAsync();
                    stream.Close();
                    context.Response.Close();
                    return;
                }

                try
                {
                    context.Response.ContentLength64 = fc.buffer.Length;
                    await stream.WriteAsync(fc.buffer).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    if (Verbose)
                        Console.WriteLine($"interrupted: {e.Message}");
                }

                stream.Close();
                context.Response.Close();
            }
            else
            {
                if (Verbose)
                    Console.WriteLine("  => not found");

                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                context.Response.Close();
            }

            if (Verbose)
                Console.WriteLine($"finished url: {context.Request.Url}");
        }
    }
}
