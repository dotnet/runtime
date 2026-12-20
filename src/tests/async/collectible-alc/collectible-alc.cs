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
        => await VerifySharedGenericMethod(SharedGenericKind.StaticMethod);

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsCollectibleAssembliesSupported))]
    public static async Task SharedGenericInstanceMethod()
        => await VerifySharedGenericMethod(SharedGenericKind.InstanceMethod);

    [ConditionalTheory(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsCollectibleAssembliesSupported))]
    [InlineData(SharedGenericKind.MethodContextCollectAfterResume)]
    [InlineData(SharedGenericKind.MethodContextCollectAfterOsrResume)]
    [InlineData(SharedGenericKind.ClassContextCollectAfterResume)]
    [InlineData(SharedGenericKind.ThisContextCollectAfterResume)]
    public static async Task SharedGenericContextKeptAliveAfterResume(SharedGenericKind kind)
        => await VerifySharedGenericMethod(kind);

    public enum SharedGenericKind
    {
        StaticMethod,
        InstanceMethod,
        MethodContextCollectAfterResume,
        MethodContextCollectAfterOsrResume,
        ClassContextCollectAfterResume,
        ThisContextCollectAfterResume,
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task VerifySharedGenericMethod(SharedGenericKind kind)
    {
        WeakReference collectibleType = await CallSharedGenericMethodAndUnload(kind);

        for (int i = 0; i < 10 && collectibleType.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(collectibleType.IsAlive, kind.ToString());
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
    private static async Task<WeakReference> CallSharedGenericMethodAndUnload(SharedGenericKind kind)
    {
        TaskCompletionSource completion = new();
        TaskCompletionSource secondCompletion = new();
        (Task<string> task, WeakReference collectibleType) = CallSharedGenericMethod(completion.Task, secondCompletion.Task, kind);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.True(collectibleType.IsAlive);

        completion.SetResult();
        secondCompletion.SetResult();
        Assert.Equal(nameof(Async2CollectibleAlc), await task);
        return collectibleType;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Task<string>, WeakReference) CallSharedGenericMethod(Task task, Task secondTask, SharedGenericKind kind)
    {
        CollectibleALC alc = new();
        Assembly asm = alc.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location);
        Type type = asm.GetType(nameof(Async2CollectibleAlc))!;
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type? holder = kind is SharedGenericKind.ClassContextCollectAfterResume or SharedGenericKind.ThisContextCollectAfterResume
            ? typeof(GenericHolder<>).MakeGenericType(type)
            : null;
        MethodInfo method = kind switch
        {
            SharedGenericKind.StaticMethod => typeof(Async2CollectibleAlc).GetMethod(nameof(SharedGenericMethodCore), Flags)!.MakeGenericMethod(type),
            SharedGenericKind.InstanceMethod => typeof(Async2CollectibleAlc).GetMethod(nameof(SharedGenericInstanceMethodCore), Flags)!.MakeGenericMethod(type),
            SharedGenericKind.MethodContextCollectAfterResume => typeof(Async2CollectibleAlc).GetMethod(nameof(CollectAfterResumeCore), Flags)!.MakeGenericMethod(type),
            SharedGenericKind.MethodContextCollectAfterOsrResume => typeof(Async2CollectibleAlc).GetMethod(nameof(CollectAfterOsrResumeCore), Flags)!.MakeGenericMethod(type),
            SharedGenericKind.ClassContextCollectAfterResume => holder!.GetMethod(nameof(GenericHolder<object>.CollectAfterResume), Flags)!,
            SharedGenericKind.ThisContextCollectAfterResume => holder!.GetMethod(nameof(GenericHolder<object>.InstanceCollectAfterResume), Flags)!,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        object? target = kind switch
        {
            SharedGenericKind.InstanceMethod => new Async2CollectibleAlc(),
            SharedGenericKind.ThisContextCollectAfterResume => Activator.CreateInstance(holder!),
            _ => null,
        };
        object[] args = kind is SharedGenericKind.MethodContextCollectAfterResume or SharedGenericKind.ClassContextCollectAfterResume
            or SharedGenericKind.ThisContextCollectAfterResume ? [task, secondTask] : [task];
        Task<string> resultTask = (Task<string>)method.Invoke(target, args)!;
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
        await task;
        return typeof(T).Name;
    }

    // Optimized code must report the generic context restored on resumption, since nothing
    // else keeps the collectible instantiation alive once the continuation is dead.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static async Task<string> CollectAfterResumeCore<T>(Task task, Task secondTask)
    {
        await task;
        await secondTask;
        CollectGarbage();
        return typeof(T).Name;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> CollectAfterOsrResumeCore<T>(Task task)
    {
        int count = 0;
        for (int i = 0; i < 10_000; i++)
        {
            count += i & 1;
        }
        Assert.Equal(5_000, count);

        await task;
        CollectGarbage();
        return typeof(T).Name;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CollectGarbage()
    {
        for (int i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    // Task[] to work around a compiler bug
    private static async Task<string> FooAsync(Task[] t)
    {
        await t[0];
        return "done";
    }

    private sealed class GenericHolder<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task WaitAndGetName(Task task)
        {
            await task;
            Assert.Equal(nameof(Async2CollectibleAlc), typeof(T).Name);
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        public static async Task<string> CollectAfterResume(Task task, Task secondTask)
        {
            await task;
            await secondTask;
            CollectGarbage();
            return typeof(T).Name;
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        public async Task<string> InstanceCollectAfterResume(Task task, Task secondTask)
        {
            await task;
            await secondTask;
            CollectGarbage();
            return typeof(T).Name;
        }
    }

    private class CollectibleALC : AssemblyLoadContext
    {
        public CollectibleALC() : base(true)
        {
        }
    }
}
