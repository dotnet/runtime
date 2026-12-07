// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;
using TestLibrary;

// Delegates whose exact type or target involves a collectible type must keep that type's
// LoaderAllocator alive. Shared generic code learns the exact instantiation at run time.
public class CollectibleDelegates
{
    private sealed class NonCollectibleType : IHasName
    {
        public static string Name() => "NonCollectibleType.Name";
    }

    private sealed class OtherType : IHasName
    {
        public static string Name() => "OtherType.Name";
    }

    private static readonly string[] s_factories =
    [
        nameof(Factories.OpenStaticInGenericType),
        nameof(Factories.OpenGenericStaticMethod),
        nameof(Factories.ClosedGenericStaticMethod),
        nameof(Factories.StaticVirtualMethod),
        nameof(Factories.ClosedGenericInstanceMethod),
        nameof(Factories.ClosedGenericVirtualMethod),
        nameof(Factories.ClosedVirtualMethodOnGenericType),
        nameof(Factories.ClosedValueTypeMethod),
    ];

    private static string Expected(string factory, string typeName, string name) => factory switch
    {
        nameof(Factories.OpenStaticInGenericType) => "Holder:" + typeName,
        nameof(Factories.OpenGenericStaticMethod) => "Util:" + typeName,
        nameof(Factories.ClosedGenericStaticMethod) => "Prefix:" + typeName,
        nameof(Factories.ClosedGenericInstanceMethod) => "Inst:" + typeName,
        nameof(Factories.ClosedGenericVirtualMethod) => "Virtual:" + typeName,
        nameof(Factories.ClosedVirtualMethodOnGenericType) => "GenericVirtual:" + typeName,
        nameof(Factories.ClosedValueTypeMethod) => "GenericValue:" + typeName,
        _ => name,
    };

    private static Func<string> Create(string factory, Type type)
    {
        MethodInfo method = typeof(Factories).GetMethod(factory)!.MakeGenericMethod(type);
        object[] args = method.GetParameters() switch
        {
            [] => [],
            [{ ParameterType: var t }] when t == typeof(string) => ["Prefix:"],
            _ => factory switch
            {
                nameof(Factories.ClosedVirtualMethodOnGenericType) =>
                    [Activator.CreateInstance(typeof(GenericInstance<>).MakeGenericType(type))!],
                nameof(Factories.ClosedValueTypeMethod) =>
                    [Activator.CreateInstance(typeof(GenericValue<>).MakeGenericType(type))!],
                _ => [new InstanceUtil()],
            },
        };
        return (Func<string>)method.Invoke(null, args)!;
    }

    [Fact]
    public static void SharedGenericCodeBindsExactTargets()
    {
        foreach (string factory in s_factories)
        {
            Assert.Equal(Expected(factory, nameof(NonCollectibleType), NonCollectibleType.Name()), Create(factory, typeof(NonCollectibleType))());
            Assert.Equal(Expected(factory, nameof(OtherType), OtherType.Name()), Create(factory, typeof(OtherType))());
        }
    }

    [Fact]
    public static void SharedGenericDelegateTypeBindsExactTarget()
    {
        MethodInfo method = typeof(Factories).GetMethod(nameof(Factories.GenericDelegateType))!
            .MakeGenericMethod(typeof(string));
        Func<string> factory = (Func<string>)method.Invoke(null, null)!;
        Assert.Null(factory());
    }

    [ActiveIssue("https://github.com/dotnet/runtimelab/issues/155: Collectible assemblies", typeof(Utilities), nameof(Utilities.IsNativeAot))]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/34072", TestRuntimes.Mono)]
    [SkipOnCoreClr("Test polls a fixed number of times for collectible ALCs to be unloaded, which is unreliable under GC stress", RuntimeTestModes.AnyGCStress)]
    [Fact]
    public static void DelegatesKeepCollectibleTargetsAlive()
    {
        string assemblyPath = Assembly.GetExecutingAssembly().Location;
        if (assemblyPath.Length == 0)
        {
            return;
        }

        string payloadPath = Path.Combine(Path.GetDirectoryName(assemblyPath)!, "DelegatesUnloaded.dll");

        foreach (string factory in s_factories)
        {
            Func<string>[] holder = new Func<string>[1];
            WeakReference collectibleType = CreateAndUnload(payloadPath, factory, holder);

            Collect();
            Assert.True(collectibleType.IsAlive, $"{factory}: the delegate didn't keep its target alive.");
            Invoke(factory, holder);

            holder[0] = null;
            for (int i = 0; collectibleType.IsAlive && i < 10; i++)
            {
                Collect();
            }

            Assert.False(collectibleType.IsAlive, $"{factory}: the collectible assembly was not unloaded.");
        }
    }

    [ActiveIssue("https://github.com/dotnet/runtimelab/issues/155: Collectible assemblies", typeof(Utilities), nameof(Utilities.IsNativeAot))]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/34072", TestRuntimes.Mono)]
    [SkipOnCoreClr("Test polls a fixed number of times for collectible ALCs to be unloaded, which is unreliable under GC stress", RuntimeTestModes.AnyGCStress)]
    [Fact]
    public static void GenericDelegateTypeKeepsCollectibleTargetAlive()
    {
        string assemblyPath = Assembly.GetExecutingAssembly().Location;
        if (assemblyPath.Length == 0)
        {
            return;
        }

        string payloadPath = Path.Combine(Path.GetDirectoryName(assemblyPath)!, "DelegatesUnloaded.dll");
        Delegate[] holder = new Delegate[1];
        WeakReference collectibleType = CreateGenericDelegateAndUnload(payloadPath, holder);

        Collect();
        Assert.True(collectibleType.IsAlive, "The generic delegate type didn't keep its target alive.");
        InvokeGenericDelegate(holder);

        holder[0] = null;
        for (int i = 0; collectibleType.IsAlive && i < 10; i++)
        {
            Collect();
        }

        Assert.False(collectibleType.IsAlive, "The generic delegate's collectible assembly was not unloaded.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Invoke(string factory, Func<string>[] holder)
    {
        Assert.Equal(Expected(factory, "CollectibleType", "CollectibleType.Name"), holder[0]());
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndUnload(string payloadPath, string factory, Func<string>[] holder)
    {
        AssemblyLoadContext alc = new AssemblyLoadContext("CollectibleDelegates", isCollectible: true);
        Type type = alc.LoadFromAssemblyPath(payloadPath).GetType("CollectibleType", throwOnError: true)!;
        holder[0] = Create(factory, type);
        alc.Unload();
        return new WeakReference(type);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InvokeGenericDelegate(Delegate[] holder)
    {
        Assert.Null(holder[0].DynamicInvoke());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateGenericDelegateAndUnload(string payloadPath, Delegate[] holder)
    {
        AssemblyLoadContext alc = new AssemblyLoadContext("CollectibleGenericDelegate", isCollectible: true);
        Type type = alc.LoadFromAssemblyPath(payloadPath).GetType("CollectibleType", throwOnError: true)!;
        MethodInfo method = typeof(Factories).GetMethod(nameof(Factories.GenericDelegateType))!.MakeGenericMethod(type);
        holder[0] = (Delegate)method.Invoke(null, null)!;
        alc.Unload();
        return new WeakReference(type);
    }
}
