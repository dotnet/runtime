// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

[Collection(nameof(DisableParallelization))] // Console.Out is a static singleton, other tests should not be using it at the same time
public class SetOut
{
    [Fact]
    public static void SetOutThrowsOnNull()
    {
        TextWriter savedOut = Console.Out;
        try
        {
            Assert.Throws<ArgumentNullException>(() => Console.SetOut(null));
        }
        finally
        {
            Console.SetOut(savedOut);
        }
    }

    [Fact]
    public static void SetOutReadLine()
    {
        Helpers.SetAndReadHelper(tw => Console.SetOut(tw), () => Console.Out, sr => sr.ReadLine());
    }

    [Fact]
    public static void SetOutReadToEnd()
    {
        Helpers.SetAndReadHelper(tw => Console.SetOut(tw), () => Console.Out, sr => sr.ReadToEnd());
    }

    [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
    [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.iOS | TestPlatforms.MacCatalyst | TestPlatforms.tvOS, "Not supported on Browser, iOS, MacCatalyst, or tvOS.")]
    [InlineData(false)]
    [InlineData(true)]
    public static void SetOutForwardingToPreviousOut_ConcurrentOutputDoesNotDeadlock(bool resetColor)
    {
        // One thread holds the current Console.Out and writes through it to the previous Console.Out,
        // while another thread holds the previous Console.Out and writes console output.
        // The events force both threads to own their first writer before either requests another lock,
        // so console output must not synchronize on the current Console.Out.
        RemoteExecutor.Invoke(static resetColorString =>
        {
            bool resetColor = bool.Parse(resetColorString);

            TextWriter originalOut = Console.Out;
            Console.SetOut(new ForwardingTextWriter(originalOut));
            TextWriter redirectedOut = Console.Out;

            using var redirectedOutLocked = new ManualResetEventSlim();
            using var originalOutLocked = new ManualResetEventSlim();

            var redirectedOutThread = new Thread(() =>
            {
                lock (redirectedOut)
                {
                    redirectedOutLocked.Set();
                    originalOutLocked.Wait();

                    redirectedOut.WriteLine("Written through the redirected writer.");
                }
            });

            var originalOutThread = new Thread(() =>
            {
                redirectedOutLocked.Wait();

                lock (originalOut)
                {
                    originalOutLocked.Set();

                    if (resetColor)
                    {
                        Console.ResetColor();
                    }
                    else
                    {
                        originalOut.WriteLine("Written through the original writer.");
                    }
                }
            });

            redirectedOutThread.Start();
            originalOutThread.Start();

            redirectedOutThread.Join();
            originalOutThread.Join();
        }, resetColor.ToString()).Dispose();
    }

    private sealed class ForwardingTextWriter(TextWriter writer) : TextWriter
    {
        public override Encoding Encoding => writer.Encoding;

        public override void Write(char value) => writer.Write(value);

        public override void Write(string? value) => writer.Write(value);

        public override void WriteLine(string? value) => writer.WriteLine(value);
    }
}
