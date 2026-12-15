// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Swift;
using Xunit;
using TestLibrary;

[PlatformSpecific(TestPlatforms.AnyApple)]
public unsafe class SwiftVersionBubbleTests
{
    // Same layout as OtherAssemblyIntAndFloat, which is defined in another assembly.
    private struct LocalIntAndFloatValue
    {
        public int Flag;
        public float Value;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    private static long ReversePInvokeWeighLocalIntAndFloat(LocalIntAndFloatValue value, SwiftSelf self)
    {
        return value.Flag + (long)(value.Value * 10);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    private static long ReversePInvokeWeighOtherAssemblyIntAndFloat(OtherAssemblyIntAndFloat value, SwiftSelf self)
    {
        return value.Flag + (long)(value.Value * 10);
    }

    // Defined locally, but its lowering depends on a type from another assembly.
    private struct LocalWrapperOfOtherAssembly
    {
        public OtherAssemblyIntAndFloat Inner;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    private static long ReversePInvokeWeighLocalWrapperOfOtherAssembly(LocalWrapperOfOtherAssembly value, SwiftSelf self)
    {
        return value.Inner.Flag + (long)(value.Inner.Value * 10);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWeighLocalIntAndFloat(delegate* unmanaged[Swift]<LocalIntAndFloatValue, SwiftSelf, long> callback)
        => callback(new LocalIntAndFloatValue { Flag = 1, Value = 2.5f }, default);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWeighOtherAssemblyIntAndFloat(delegate* unmanaged[Swift]<OtherAssemblyIntAndFloat, SwiftSelf, long> callback)
        => callback(new OtherAssemblyIntAndFloat { Flag = 1, Value = 2.5f }, default);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWeighLocalWrapperOfOtherAssembly(delegate* unmanaged[Swift]<LocalWrapperOfOtherAssembly, SwiftSelf, long> callback)
        => callback(new LocalWrapperOfOtherAssembly { Inner = new OtherAssemblyIntAndFloat { Flag = 1, Value = 2.5f } }, default);

    private sealed class CodeSourceListener : EventListener
    {
        private const EventKeywords JitKeyword = (EventKeywords)0x10;
        private const EventKeywords CompilationDiagnosticKeyword = (EventKeywords)0x2000000000;

        private readonly ConcurrentQueue<(string Method, bool FromR2R)> _records = new();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Verbose, JitKeyword | CompilationDiagnosticKeyword);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            int name = e.PayloadNames?.IndexOf("MethodName") ?? -1;
            if (name < 0)
                return;

            if (e.EventName == "R2RGetEntryPoint")
            {
                // The event also reports lookups that found no precompiled code.
                int entryPoint = e.PayloadNames!.IndexOf("EntryPoint");
                if (entryPoint >= 0 && Convert.ToUInt64(e.Payload![entryPoint]!) != 0)
                    _records.Enqueue(((string)e.Payload![name]!, true));
            }
            else if (e.EventName != null && e.EventName.StartsWith("MethodLoadVerbose"))
            {
                int flags = e.PayloadNames!.IndexOf("MethodFlags");
                if (flags >= 0 && (Convert.ToUInt64(e.Payload![flags]!) & 0x8) != 0) // Jitted
                    _records.Enqueue(((string)e.Payload![name]!, false));
            }
        }

        // Runtime events arrive asynchronously; wait until the method's code
        // source has been reported. Returns whether it came from ReadyToRun.
        public bool? WaitForCodeSource(string method)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 15000)
            {
                foreach ((string m, bool fromR2R) in _records)
                {
                    if (m == method)
                        return fromR2R;
                }

                System.Threading.Thread.Sleep(50);
            }

            return null;
        }
    }

    [Fact]
    public static void TestSwiftLoweringFromOtherAssemblyIsNotPrecompiled()
    {
        // Precompiled code bakes in the Swift lowering of its types, but the
        // runtime does not check that lowering when it loads the code. A type
        // from another assembly can change without this code being rebuilt, so
        // ReadyToRun leaves methods that lower such a type to the JIT.
        // NativeAOT has no ReadyToRun code to observe, and under GCStress the
        // in-process event listener can be too slow to see the events in time.
        if (TestLibrary.Utilities.IsNativeAot || TestLibrary.CoreClrConfigurationDetection.IsGCStress)
        {
            Assert.Equal(1 + 25, CallWeighLocalIntAndFloat(&ReversePInvokeWeighLocalIntAndFloat));
            Assert.Equal(1 + 25, CallWeighOtherAssemblyIntAndFloat(&ReversePInvokeWeighOtherAssemblyIntAndFloat));
            Assert.Equal(1 + 25, CallWeighLocalWrapperOfOtherAssembly(&ReversePInvokeWeighLocalWrapperOfOtherAssembly));
            return;
        }

        using var listener = new CodeSourceListener();
        Assert.Equal(1 + 25, CallWeighLocalIntAndFloat(&ReversePInvokeWeighLocalIntAndFloat));
        Assert.Equal(1 + 25, CallWeighOtherAssemblyIntAndFloat(&ReversePInvokeWeighOtherAssemblyIntAndFloat));
        Assert.Equal(1 + 25, CallWeighLocalWrapperOfOtherAssembly(&ReversePInvokeWeighLocalWrapperOfOtherAssembly));

        bool? localFromR2R = listener.WaitForCodeSource(nameof(ReversePInvokeWeighLocalIntAndFloat));
        bool? otherFromR2R = listener.WaitForCodeSource(nameof(ReversePInvokeWeighOtherAssemblyIntAndFloat));
        bool? wrapperFromR2R = listener.WaitForCodeSource(nameof(ReversePInvokeWeighLocalWrapperOfOtherAssembly));
        Assert.NotNull(localFromR2R);
        Assert.NotNull(otherFromR2R);
        Assert.NotNull(wrapperFromR2R);

        // In a ReadyToRun test run, the local callback must have been precompiled,
        // otherwise the checks below would pass without testing anything.
        if (PlatformDetection.IsReadyToRunCompiled && !TestLibrary.CoreClrConfigurationDetection.IsDisableR2R && !TestLibrary.Utilities.IsInterpreter)
            Assert.True(localFromR2R);

        // Composite and large version bubble images put both assemblies in one
        // version bubble, so there the other callbacks can be precompiled too.
        bool singleVersionBubble =
            Environment.GetEnvironmentVariable("CompositeBuildMode") is not null ||
            Environment.GetEnvironmentVariable("LargeVersionBubble") is not null;
        if (localFromR2R == true && !singleVersionBubble)
        {
            Assert.False(otherFromR2R);
            Assert.False(wrapperFromR2R);
        }
    }
}
