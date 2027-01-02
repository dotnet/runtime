// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests tiered compilation of methods in collectible assemblies. This assembly is loaded again into collectible contexts. The
// contexts are unloaded at different times after their methods were called, while the methods may still be waiting for the
// tiering delay or for the background worker, or may be in the process of being jitted at tier 1.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;

using Xunit;

public static class CollectibleAssemblies
{
    // The code in this class is called in the collectible contexts
    public static class Workload
    {
        public struct Value0 { }
        public struct Value1 { }
        public struct Value2 { }
        public struct Value3 { }
        public struct Value4 { }
        public struct Value5 { }

        public interface IOperation
        {
            int Interface(int x);
        }

        // There is separate code for each value type, for having a larger number of methods to promote
        public class Operation<T> : IOperation
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Static(int x) => x + 1;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public virtual int Virtual(int x) => x + 2;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Interface(int x) => x + 3;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public int Generic<U>(int x) => typeof(U) == typeof(T) ? x + 4 : x;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Loop(int x)
            {
                for (int i = 0; i < 5; i++)
                    x++;
                return x;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Call<T>(int x)
        {
            var operation = new Operation<T>();
            x = Operation<T>.Static(x);
            x = operation.Virtual(x);
            x = ((IOperation)operation).Interface(x);
            x = operation.Generic<T>(x);
            return Operation<T>.Loop(x);
        }

        public static int Run(int calls)
        {
            int x = 0;
            for (int i = 0; i < calls; i++)
            {
                x = Call<Value0>(x);
                x = Call<Value1>(x);
                x = Call<Value2>(x);
                x = Call<Value3>(x);
                x = Call<Value4>(x);
                x = Call<Value5>(x);
            }
            return x;
        }

        public const int ResultPerCall = 6 * (1 + 2 + 3 + 4 + 5);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int CollectibleHotMethod(int x) => x ^ 0x55;
    }

    // Only limits a hang. Delivering the events alone can take more than a minute with GC stress.
    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(5);

    private static Assembly LoadCollectible(out AssemblyLoadContext context)
    {
        context = new AssemblyLoadContext(nameof(CollectibleAssemblies), isCollectible: true);
        Assembly assembly = context.LoadFromAssemblyPath(typeof(CollectibleAssemblies).Assembly.Location);
        Assert.True(assembly.IsCollectible);
        return assembly;
    }

    private static Func<int, int> GetWorkloadMethod(Assembly assembly, string name) =>
        assembly.GetType(typeof(Workload).FullName, throwOnError: true).GetMethod(name).CreateDelegate<Func<int, int>>();

    private static void WaitForUnload(List<WeakReference> contexts)
    {
        // The background worker may keep a context alive for a short time
        var timeout = Stopwatch.StartNew();
        while (contexts.Exists(context => context.IsAlive))
        {
            Assert.True(timeout.Elapsed < s_timeout, "A collectible context was not unloaded");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(1);
        }
    }

    private sealed class HotMethodListener : EventListener
    {
        private const EventKeywords JitKeyword = (EventKeywords)0x10;
        private const EventKeywords EndEnumerationKeyword = (EventKeywords)0x80; // Needed for the unload events
        private const uint OptimizedTier1 = 4;

        // The start addresses of the code versions of the method
        private readonly HashSet<ulong> _loaded = new HashSet<ulong>();
        private readonly HashSet<ulong> _unloaded = new HashSet<ulong>();

        public readonly ManualResetEventSlim ReachedTier1 = new ManualResetEventSlim();

        public void WaitForUnloadOfAllCodeVersions()
        {
            // The events are dispatched asynchronously
            var timeout = Stopwatch.StartNew();
            while (true)
            {
                lock (_loaded)
                {
                    Assert.True(_loaded.Count >= 2, "Tier 0 and tier 1 code is expected");
                    if (_loaded.IsSubsetOf(_unloaded))
                        return;
                }
                Assert.True(timeout.Elapsed < s_timeout, "Unloading of a code version was not reported");
                Thread.Sleep(10);
            }
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Verbose, JitKeyword | EndEnumerationKeyword);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            bool isLoad = e.EventName is not null && e.EventName.StartsWith("MethodLoadVerbose", StringComparison.Ordinal);
            bool isUnload = e.EventName is not null && e.EventName.StartsWith("MethodUnloadVerbose", StringComparison.Ordinal);
            if ((!isLoad && !isUnload) ||
                (string)e.Payload[e.PayloadNames.IndexOf("MethodName")] != nameof(Workload.CollectibleHotMethod))
            {
                return;
            }

            lock (_loaded)
            {
                (isLoad ? _loaded : _unloaded).Add((ulong)e.Payload[e.PayloadNames.IndexOf("MethodStartAddress")]);
            }

            uint tier = ((uint)e.Payload[e.PayloadNames.IndexOf("MethodFlags")] >> 7) & 7;
            if (isLoad && tier == OptimizedTier1)
                ReachedTier1.Set();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PromoteHotMethod(HotMethodListener listener)
    {
        Assembly assembly = LoadCollectible(out AssemblyLoadContext context);
        Func<int, int> hotMethod = GetWorkloadMethod(assembly, nameof(Workload.CollectibleHotMethod));

        var timeout = Stopwatch.StartNew();
        while (!listener.ReachedTier1.IsSet)
        {
            for (int i = 0; i < 100; i++)
                Assert.Equal(i ^ 0x55, hotMethod(i));

            Assert.True(timeout.Elapsed < s_timeout, "The method did not reach tier 1");
            Thread.Sleep(10);
        }

        context.Unload();
        return new WeakReference(context, trackResurrection: true);
    }

    [Fact]
    [SkipOnCoreClr("Tier 1 code is discarded with JITMinOpts, the interpreter modes disable tiering",
        RuntimeTestModes.JitMinOpts | RuntimeTestModes.InterpreterActive)]
    public static void HotMethodIsPromoted()
    {
        using var listener = new HotMethodListener();
        WaitForUnload(new List<WeakReference> { PromoteHotMethod(listener) });
        listener.WaitForUnloadOfAllCodeVersions();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadRunAndUnload(Random random)
    {
        // Around the call count threshold of 30, and well above
        ReadOnlySpan<int> callCounts = [1, 29, 30, 31, 100];

        Assembly assembly = LoadCollectible(out AssemblyLoadContext context);
        Func<int, int> run = GetWorkloadMethod(assembly, nameof(Workload.Run));
        for (int i = 0; i < 2; i++)
        {
            int calls = callCounts[random.Next(callCounts.Length)];
            Assert.Equal(calls * Workload.ResultPerCall, run(calls));

            // The tiering delay is 100 ms by default
            Thread.Sleep(random.Next(130));
        }

        context.Unload();
        return new WeakReference(context, trackResurrection: true);
    }

    private static void LoadRunAndUnloadRepeatedly(int seed, int iterations)
    {
        var random = new Random(seed);
        var contexts = new List<WeakReference>();
        for (int i = 0; i < iterations; i++)
        {
            contexts.Add(LoadRunAndUnload(random));
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        WaitForUnload(contexts);
    }

    [Fact]
    public static void UnloadDuringTiering() => LoadRunAndUnloadRepeatedly(seed: 1, iterations: 20);

    // While a context is unloaded, methods of the other ones have to stay in the queues
    [Fact]
    public static void UnloadDuringTieringOnMultipleThreads()
    {
        Exception failure = null;
        var threads = new Thread[4];
        for (int i = 0; i < threads.Length; i++)
        {
            int seed = i + 2;
            threads[i] = new Thread(() =>
            {
                try
                {
                    LoadRunAndUnloadRepeatedly(seed, iterations: 20);
                }
                catch (Exception e)
                {
                    failure = e;
                }
            });
            threads[i].Start();
        }

        foreach (Thread thread in threads)
            thread.Join();

        Assert.Null(failure);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunSharedInstantiation(int calls, int delay, List<WeakReference> contexts)
    {
        // The method belongs to one context, and is instantiated over a type from the other one
        Assembly methodAssembly = LoadCollectible(out AssemblyLoadContext methodContext);
        Assembly typeAssembly = LoadCollectible(out AssemblyLoadContext typeContext);

        Type operation = methodAssembly.GetType(typeof(Workload.Operation<>).FullName, throwOnError: true)
            .MakeGenericType(typeAssembly.GetType(typeof(Workload.Value0).FullName, throwOnError: true));
        var method = operation.GetMethod(nameof(Workload.Operation<int>.Static)).CreateDelegate<Func<int, int>>();
        for (int i = 0; i < calls; i++)
            Assert.Equal(i + 1, method(i));

        Thread.Sleep(delay);

        methodContext.Unload();
        typeContext.Unload();
        contexts.Add(new WeakReference(methodContext, trackResurrection: true));
        contexts.Add(new WeakReference(typeContext, trackResurrection: true));
    }

    [Fact]
    public static void UnloadInstantiationOverTypeFromOtherContext()
    {
        var contexts = new List<WeakReference>();
        for (int i = 0; i < 10; i++)
        {
            RunSharedInstantiation(calls: i % 2 == 0 ? 1 : 100, delay: i * 15, contexts);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        WaitForUnload(contexts);
    }
}
