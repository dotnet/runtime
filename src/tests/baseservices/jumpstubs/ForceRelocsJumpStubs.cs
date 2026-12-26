// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Runs four call shapes with DOTNET_ForceRelocs=1. On RISC-V, where W^X is off by default, Checked and Debug
// runtimes then reserve executable memory at scattered addresses, which can put helper and cross-heap targets
// out of auipc + jalr range, so that those calls go through jump stubs.

using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

public static class ForceRelocsJumpStubs
{
    private sealed class Holder
    {
        public object Field;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        var holder = new Holder();
        Assert.Same(StoreNew(holder), holder.Field);
        Assert.Equal("jumpstub", Concat("jump", "stub"));
        Assert.Equal(42, CatchFromThrower());
        Assert.Equal(7, Add(3, 4));
    }

    // Allocation and write-barrier helpers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object StoreNew(Holder holder) => holder.Field = new object();

    // A call into CoreLib.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Concat(string a, string b) => string.Concat(a, b);

    // The throw helper, and an unwind back through the caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CatchFromThrower()
    {
        try
        {
            Thrower();
            return -1;
        }
        catch (InvalidOperationException)
        {
            return 42;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Thrower() => throw new InvalidOperationException();

    // A plain managed call with a return value.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Add(int a, int b) => a + b;

    [ConditionalTheory(typeof(RuntimeFeature), nameof(RuntimeFeature.IsDynamicCodeSupported))]
    [InlineData(false)]
    [InlineData(true)]
    public static void DynamicMethodsCanBeCollectedAfterJitRetry(bool withFinally)
    {
        Func<int, int> keeper = CreateDynamicMethod(withFinally);
        Assert.Equal(42, keeper(41));
        for (int round = 0; round < 4; round++)
        {
            WeakReference[] methods = new WeakReference[32];
            for (int i = 0; i < methods.Length; i++)
                methods[i] = CreateAndInvokeDynamicMethod(withFinally);

            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            foreach (WeakReference method in methods)
                Assert.False(method.IsAlive);
        }

        Assert.Equal(42, keeper(41));
        GC.KeepAlive(keeper);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndInvokeDynamicMethod(bool withFinally)
    {
        Func<int, int> method = CreateDynamicMethod(withFinally);
        Assert.Equal(42, method(41));
        return new WeakReference(method);
    }

    private static Func<int, int> CreateDynamicMethod(bool withFinally)
    {
        DynamicMethod method = new DynamicMethod("Increment", typeof(int), new[] { typeof(int) }, typeof(ForceRelocsJumpStubs));
        ILGenerator il = method.GetILGenerator();
        if (withFinally)
        {
            il.DeclareLocal(typeof(int));
            il.BeginExceptionBlock();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, typeof(ForceRelocsJumpStubs).GetMethod(nameof(Add), BindingFlags.NonPublic | BindingFlags.Static));
            il.Emit(OpCodes.Stloc_0);
            il.BeginFinallyBlock();
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Call, typeof(ForceRelocsJumpStubs).GetMethod(nameof(Add), BindingFlags.NonPublic | BindingFlags.Static));
            il.Emit(OpCodes.Stloc_0);
            il.EndExceptionBlock();
            il.Emit(OpCodes.Ldloc_0);
        }
        else
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
        }
        il.Emit(OpCodes.Ret);
        return (Func<int, int>)method.CreateDelegate(typeof(Func<int, int>));
    }
}
