// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable IL2026

if (args.Length > 1 && args[0] == "instantiate")
{
    object? t = Activator.CreateInstance(Type.GetType(args[1])!);
    if (t is TrimConditionA)
    {
        Console.WriteLine("A");
    }
    else if (t is TrimConditionB)
    {
        Console.WriteLine("B");
    }

    _ = new KeptProxySource();
    _ = new KeptConditionalProxySource();
    _ = new TrimmedConditionalProxySource();
    return -1;
}

IReadOnlyDictionary<string, string> externalMap = TypeMapping.GetOrCreateExternalTypeMapping<RootValueHolder, string>();

if (!externalMap.TryGetValue("unconditional", out string? uncond) || uncond != "ok-uncond")
{
    Console.WriteLine("Unconditional entry missing.");
    return 1;
}

if (!externalMap.TryGetValue("and-kept", out string? andKept) || andKept != "ok-and")
{
    Console.WriteLine("AND-kept entry missing.");
    return 2;
}

if (externalMap.TryGetValue("and-trimmed", out _))
{
    Console.WriteLine("AND-trimmed entry should have been trimmed.");
    return 3;
}

if (!externalMap.TryGetValue("or-kept", out string? orKept) || orKept != "ok-or")
{
    Console.WriteLine("OR-kept entry missing.");
    return 4;
}

if (!externalMap.TryGetValue("linked-holder", out string? linkedVal) || linkedVal != "ok-linked")
{
    Console.WriteLine("Linked holder entry missing.");
    return 5;
}

if (GetTypeWithoutTrimAnalysis(nameof(DeadHolderPayload)) is not null)
{
    Console.WriteLine("DeadHolderPayload should have been trimmed.");
    return 6;
}

if (GetTypeWithoutTrimAnalysis(nameof(UnusedTrimCondition)) is not null)
{
    Console.WriteLine("UnusedTrimCondition should have been trimmed.");
    return 7;
}

IReadOnlyDictionary<Type, int> proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<RootValueHolder, int>();

if (!proxyMap.TryGetValue(typeof(KeptProxySource), out int proxyVal) || proxyVal != 101)
{
    Console.WriteLine("KeptProxySource missing.");
    return 8;
}

if (!proxyMap.TryGetValue(typeof(KeptConditionalProxySource), out int condProxyVal) || condProxyVal != 202)
{
    Console.WriteLine("KeptConditionalProxySource missing.");
    return 9;
}

if (proxyMap.TryGetValue(typeof(TrimmedConditionalProxySource), out _))
{
    Console.WriteLine("TrimmedConditionalProxySource should have been trimmed.");
    return 10;
}

if (proxyMap.TryGetValue(typeof(UninstantiatedProxySource), out _))
{
    Console.WriteLine("UninstantiatedProxySource should have been trimmed.");
    return 11;
}

return 100;

[MethodImpl(MethodImplOptions.NoInlining)]
static Type? GetTypeWithoutTrimAnalysis(string typeName)
    => Type.GetType(typeName, throwOnError: false);

[TypeMapTypeTarget(typeof(LinkedValueHolder))]
[TypeMapTypeTarget("DeadValueHolder")]
[TypeMapTypeTarget("MissingHolder, NonExistentOptionalAssembly")]
sealed class RootValueHolder
{
    [TypeMap("unconditional")]
    public static string GetUncond() => "ok-uncond";

    [TypeMap("and-kept", typeof(TrimConditionA), typeof(TrimConditionB))]
    public static string GetAndKept() => "ok-and";

    [TypeMap("and-trimmed", typeof(TrimConditionA), typeof(UnusedTrimCondition))]
    public static string GetAndTrimmed() => "bad-and";

    [TypeMap("or-kept", typeof(UnusedTrimCondition))]
    [TypeMap("or-kept", typeof(TrimConditionA))]
    public static string GetOrKept() => "ok-or";

    [TypeMapAssociation(typeof(KeptProxySource))]
    public static int GetProxy() => 101;

    [TypeMapAssociation(typeof(KeptConditionalProxySource), typeof(TrimConditionA), typeof(TrimConditionB))]
    public static int GetConditionalProxyKept() => 202;

    [TypeMapAssociation(typeof(TrimmedConditionalProxySource), typeof(TrimConditionA), typeof(UnusedTrimCondition))]
    public static int GetConditionalProxyTrimmed() => 303;

    [TypeMapAssociation(typeof(UninstantiatedProxySource))]
    public static int GetUninstantiatedProxy() => 404;
}

[TypeMapTypeTarget(typeof(RootValueHolder))]
sealed class LinkedValueHolder
{
    [TypeMap("linked-holder")]
    public static string GetLinked() => "ok-linked";
}

sealed class DeadValueHolder
{
    [TypeMap("dead", typeof(UnusedTrimCondition))]
    public static string GetDead() => typeof(DeadHolderPayload).Name;
}

sealed class DeadHolderPayload;
sealed class TrimConditionA;
sealed class TrimConditionB;
sealed class UnusedTrimCondition;
sealed class KeptProxySource;
sealed class KeptConditionalProxySource;
sealed class TrimmedConditionalProxySource;
sealed class UninstantiatedProxySource;
