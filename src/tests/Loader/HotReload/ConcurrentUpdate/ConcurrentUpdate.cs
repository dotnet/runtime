// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Threading;
using Xunit;

namespace HelloWorld
{
    public static class ConcurrentUpdate
    {
        private sealed class State
        {
            private readonly ManualResetEventSlim _in = new();
            private readonly ManualResetEventSlim _out = new();
            private readonly ManualResetEventSlim _busy = new();
            private readonly ManualResetEventSlim _busyReady = new();
            private string _result = "";

            public bool WaitForBusyReady()
            {
                return _busyReady.Wait(TimeSpan.FromSeconds(30));
            }

            public bool WaitForBusy()
            {
                return _busy.Wait(TimeSpan.FromSeconds(30));
            }

            public string ConsumerStep()
            {
                _in.Set();
                if (!_out.Wait(TimeSpan.FromSeconds(30)))
                    throw new TimeoutException("Timed out waiting for the update thread.");

                _out.Reset();
                return _result;
            }

            public void ProducerStep(Func<string> step)
            {
                _in.Wait();
                _in.Reset();
                _result = step();
                _out.Set();
            }

            public void SignalBusyChanged()
            {
                _busy.Set();
            }

            public void SignalBusyReady()
            {
                _busyReady.Set();
            }
        }

        [Fact]
        public static void ApplyUpdateIsObservedByRunningThreads()
        {
            Assert.True(System.Reflection.Metadata.MetadataUpdater.IsSupported);

            Assembly assembly = typeof(TestClass).Assembly;
            var state = new State();
            var mutatorThread = new Thread(MutatorThread);
            mutatorThread.Start(state);
            var busyThread = new Thread(BusyThread) { IsBackground = true };
            busyThread.Start(state);

            string res = state.ConsumerStep();
            Assert.Equal("OLD STRING", res);
            Assert.True(state.WaitForBusyReady());

            ApplyUpdate(assembly);

            res = state.ConsumerStep();
            Assert.Equal("NEW STRING", res);

            Assert.True(state.WaitForBusy());
        }

        private static void ApplyUpdate(Assembly assembly)
        {
            string path = assembly.Location;
            byte[] metadataDelta = System.IO.File.ReadAllBytes($"{path}.1.dmeta");
            byte[] ilDelta = System.IO.File.ReadAllBytes($"{path}.1.dil");
            System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(assembly, metadataDelta, ilDelta, ReadOnlySpan<byte>.Empty);
        }

        private static void MutatorThread(object o)
        {
            var state = (State)o;
            static string Step() => TestClass.TargetMethod();
            state.ProducerStep(Step);
            state.ProducerStep(Step);
        }

        // This method is not affected by the update, but it calls the target
        // method which is.  Still we expect to see "BusyThread" and its
        // callees show up in the trace output when it safepoints during an
        // update.
        private static void BusyThread(object o)
        {
            State state = (State)o;
            string prev = TestClass.TargetMethod();
            state.SignalBusyReady();
            while (true)
            {
                Thread.Sleep(0);
                for (int i = 0; i < 5000; ++i)
                {
                    if (i % 1000 == 0)
                    {
                        string cur = TestClass.TargetMethod();
                        if (cur != prev)
                        {
                            state.SignalBusyChanged();
                            prev = cur;
                        }
                    }
                }
            }
        }
    }
}
