// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

public class Runtime_126501
{
    public interface IMutableDim
    {
        int Value { get; set; }

        int ThreeReads(int x) => (x * Value) + (Value ^ 3) + Value;

        int MutateNormal(int x)
        {
            Value += 1;
            return (x * Value) ^ 0x5A;
        }

        int MutateAndEscape(int x)
        {
            Value += 1;
            s_escaped = this;
            return (x * Value) ^ 0x5A;
        }
    }

    public struct MutableStruct : IMutableDim
    {
        public int Value { get; set; }
        public MutableStruct(int value) => Value = value;
    }

    public sealed class SealedImpl : IMutableDim
    {
        public int Value { get; set; }
        public SealedImpl(int value) => Value = value;
    }

    private static IMutableDim s_escaped;

    [Fact]
    public static void Test()
    {
        SealedImpl sealedObj = new SealedImpl(10);

        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                int v = (j & 15) + 1;
                TestThreeReads(new MutableStruct(v), j);
                TestMutateNormal(new MutableStruct(v), j);
                TestDoubleMutateLocal(v, j);
                TestBoxedNonThisArg(v, j);
                sealedObj.Value = v;
                TestSealedClassDim(sealedObj, j);
                TestEscapingDim(new MutableStruct(v), j);
            }

            s_escaped = null;
            Thread.Sleep(10);
        }

        // Verify semantics in all configurations
        sealedObj.Value = 10;
        Assert.Equal(49, TestThreeReads(new MutableStruct(10), 3));
        Assert.Equal(123, TestMutateNormal(new MutableStruct(10), 3));
        Assert.Equal(261, TestDoubleMutateLocal(10, 3));
        Assert.Equal(123, TestBoxedNonThisArg(10, 3));
        Assert.Equal(123, TestSealedClassDim(sealedObj, 3));
        Assert.Equal(11, sealedObj.Value);

        s_escaped = null;
        Assert.Equal(123, TestEscapingDim(new MutableStruct(10), 3));
        Assert.NotNull(s_escaped);
        Assert.Equal(11, s_escaped.Value);
        s_escaped = null;

        if (ShouldCheckZeroAlloc())
        {
            sealedObj.Value = 10;
            long beforeCore = GC.GetAllocatedBytesForCurrentThread();
            int r1 = TestThreeReads(new MutableStruct(10), 3);
            int r2 = TestMutateNormal(new MutableStruct(10), 3);
            int r3 = TestDoubleMutateLocal(10, 3);
            int r4 = TestSealedClassDim(sealedObj, 3);
            long afterCore = GC.GetAllocatedBytesForCurrentThread();

            Assert.Equal(49, r1);
            Assert.Equal(123, r2);
            Assert.Equal(261, r3);
            Assert.Equal(123, r4);
            Assert.Equal(0L, afterCore - beforeCore);

            long beforeArg = GC.GetAllocatedBytesForCurrentThread();
            int r5 = TestBoxedNonThisArg(10, 3);
            long afterArg = GC.GetAllocatedBytesForCurrentThread();

            Assert.Equal(123, r5);
            Assert.Equal(0L, afterArg - beforeArg);
        }
    }

    private static bool ShouldCheckZeroAlloc()
    {
        return !TestLibrary.PlatformDetection.IsMonoRuntime &&
               !TestLibrary.PlatformDetection.IsReadyToRunCompiled &&
               !TestLibrary.PlatformDetection.IsInterpreter &&
               !TestLibrary.PlatformDetection.IsWasi &&
               !IsEnvVarEnabled("DOTNET_GCStress") &&
               !IsEnvVarEnabled("DOTNET_JitStress") &&
               !IsEnvVarEnabled("DOTNET_JitStressRegs") &&
               !IsEnvVarEnabled("DOTNET_JitMinOpts") &&
               !IsEnvVarEnabled("DOTNET_JitNoInline");
    }

    private static bool IsEnvVarEnabled(string name)
    {
        string value = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrEmpty(value) && value != "0";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestThreeReads<T>(T s, int x) where T : struct, IMutableDim => s.ThreeReads(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestMutateNormal<T>(T s, int x) where T : struct, IMutableDim => s.MutateNormal(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestDoubleMutateLocal(int v, int x)
    {
        IMutableDim d = new MutableStruct(v);
        int a = d.MutateNormal(x);
        int b = d.MutateNormal(x);
        return a + b + d.Value;
    }

    private static int HelperArg(IMutableDim d, int x) => d.MutateNormal(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestBoxedNonThisArg(int v, int x) => HelperArg(new MutableStruct(v), x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestSealedClassDim(SealedImpl c, int x) => ((IMutableDim)c).MutateNormal(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TestEscapingDim<T>(T s, int x) where T : struct, IMutableDim => s.MutateAndEscape(x);
}
