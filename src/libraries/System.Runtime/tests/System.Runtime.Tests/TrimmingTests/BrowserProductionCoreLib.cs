// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;

if (MetadataUpdater.IsSupported)
{
    Console.Error.WriteLine("Metadata updating was not disabled.");
    return -1;
}

try
{
    MetadataUpdater.ApplyUpdate(null!, [], [], []);
    Console.Error.WriteLine("ApplyUpdate accepted a null assembly.");
    return -2;
}
catch (ArgumentNullException ex) when (ex.ParamName == "assembly")
{
}

try
{
    MetadataUpdater.ApplyUpdate(Assembly.GetExecutingAssembly(), [0], [0], []);
    Console.Error.WriteLine("ApplyUpdate did not throw PlatformNotSupportedException.");
    return -3;
}
catch (PlatformNotSupportedException)
{
}

if (HasType("System.Diagnostics.Tracing.NativeRuntimeEventSource"))
{
    Console.Error.WriteLine("NativeRuntimeEventSource was not trimmed.");
    return -4;
}

if (HasPrivateMethod("System.Reflection.Metadata.MetadataUpdater", "ApplyUpdate"))
{
    Console.Error.WriteLine("The private MetadataUpdater.ApplyUpdate QCall wrapper was not trimmed.");
    return -5;
}

return 100;

[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Check that the type was trimmed without rooting it.")]
static bool HasType(string name) => typeof(object).Assembly.GetType(name, throwOnError: false) is not null;

[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Find the method without rooting it.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Check that the method was trimmed without preserving it.")]
static bool HasPrivateMethod(string typeName, string methodName) =>
    typeof(object).Assembly.GetType(typeName, throwOnError: false)
        ?.GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic) is not null;
