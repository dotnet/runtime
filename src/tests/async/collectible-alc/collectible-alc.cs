// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Xunit;

[ActiveIssue("https://github.com/dotnet/runtime/issues/134001", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasm))]
public class Async2CollectibleAlc
{
    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsCollectibleAssembliesSupported))]
    public static async Task AsyncEntryPoint()
    {
        WeakReference wr = await CallFooAsyncAndUnload();

        for (int i = 0; i < 10 && wr.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(wr.IsAlive);
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsCollectibleAssembliesSupported))]
    public static async Task SharedGenericMethod()
        => await VerifySharedGenericMethod(useInstanceMethod: false);

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsCollectibleAssembliesSupported))]
    public static async Task SharedGenericInstanceMethod()
        => await VerifySharedGenericMethod(useInstanceMethod: true);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task VerifySharedGenericMethod(bool useInstanceMethod)
    {
        WeakReference collectibleType = await CallSharedGenericMethodAndUnload(useInstanceMethod);

        for (int i = 0; i < 10 && collectibleType.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(collectibleType.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> CallFooAsyncAndUnload()
    {
        TaskCompletionSource tcs = new();
        (Task<string> task, WeakReference wr) = CallFooAsyncInCollectibleALC(tcs.Task);
        for (int i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.True(wr.IsAlive);

        tcs.SetResult();
        string result = await task;
        Assert.Equal("done", result);
        return wr;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Task<string>, WeakReference) CallFooAsyncInCollectibleALC(Task task)
    {
        CollectibleALC alc = new CollectibleALC();
        Assembly asm = alc.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location);

        MethodInfo[] mis = asm.GetType(nameof(Async2CollectibleAlc)).GetMethods(BindingFlags.Static | BindingFlags.NonPublic);
        MethodInfo mi = mis.Single(mi => mi.Name == "FooAsync" && mi.ReturnType == typeof(Task<string>));
        Task<string> resultTask = (Task<string>)mi.Invoke(null, new object[] { new Task[] { task } });
        alc.Unload();
        return (resultTask, new WeakReference(alc, trackResurrection: true));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> CallSharedGenericMethodAndUnload(bool useInstanceMethod)
    {
        TaskCompletionSource completion = new();
        (Task<string> task, WeakReference collectibleType) = CallSharedGenericMethod(completion.Task, useInstanceMethod);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.True(collectibleType.IsAlive);

        completion.SetResult();
        Assert.Equal(nameof(Async2CollectibleAlc), await task);
        return collectibleType;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Task<string>, WeakReference) CallSharedGenericMethod(Task task, bool useInstanceMethod)
    {
        CollectibleALC alc = new();
        Assembly asm = alc.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location);
        Type type = asm.GetType(nameof(Async2CollectibleAlc))!;
        string methodName = useInstanceMethod ? nameof(SharedGenericInstanceMethodCore) : nameof(SharedGenericMethodCore);
        MethodInfo method = typeof(Async2CollectibleAlc)
            .GetMethod(methodName, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(type);
        object? target = useInstanceMethod ? new Async2CollectibleAlc() : null;
        Task<string> resultTask = (Task<string>)method.Invoke(target, [task])!;
        alc.Unload();
        return (resultTask, new WeakReference(type));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> SharedGenericMethodCore<T>(Task task)
    {
        await GenericHolder<T>.WaitAndGetName(task);
        return typeof(T).Name;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<string> SharedGenericInstanceMethodCore<T>(Task task)
    {
        await GenericHolder<T>.WaitAndGetName(task);
        return typeof(T).Name;
    }

    // Task[] to work around a compiler bug
    private static async Task<string> FooAsync(Task[] t)
    {
        await t[0];
        return "done";
    }

    private static class GenericHolder<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task WaitAndGetName(Task task)
        {
            await task;
            Assert.Equal(nameof(Async2CollectibleAlc), typeof(T).Name);
        }
    }

    private class CollectibleALC : AssemblyLoadContext
    {
        public CollectibleALC() : base(true)
        {
        }
    }
}
