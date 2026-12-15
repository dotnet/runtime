// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Intrinsics;
using Xunit;

// Vector128<T> has 16-byte alignment, while the ReadyToRun field-base offset for a
// reference type is only 8-byte aligned on 64-bit targets. Compiling this test and
// FieldAlignmentDerivedC together with CoreLib puts Vector128<T> in the version bubble,
// which makes the type layout appear fixed and exercises FIELD_BASE_OFFSET encoding.
public static class FieldBaseOffsetAlignmentComposite
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TestAccessors()
    {
        string basePath = AppContext.BaseDirectory;
        string librariesPath = Path.Combine(basePath, "FieldAlignmentLibraries");

        AssemblyLoadContext.Default.Resolving += (_, assemblyName) =>
        {
            string path = Path.Combine(librariesPath, assemblyName.Name + ".dll");
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };

        Assembly derivedAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(
            Path.Combine(basePath, "FieldAlignmentDerivedC.dll"));
        Type derivedType = derivedAssembly.GetType("DerivedAligned16", throwOnError: true)!;
        Type aligned16Type = derivedAssembly.GetType("Aligned16", throwOnError: true)!;
        FieldInfo valueField = derivedType.GetField("Value")!;
        FieldInfo tagField = derivedType.GetField("Tag")!;
        MethodInfo setter = derivedType.GetMethod("SetValue")!;
        MethodInfo getter = derivedType.GetMethod("GetValue")!;

        Vector128<long> expected = Vector128.Create(0x1111111111111111L, 0x2222222222222222L);
        object boxedValue = Activator.CreateInstance(aligned16Type)!;
        aligned16Type.GetField("Inner")!.SetValue(boxedValue, expected);

        object tag = new object();
        object instance = Activator.CreateInstance(derivedType)!;
        tagField.SetValue(instance, tag);
        setter.Invoke(instance, new[] { boxedValue });

        object storedValue = valueField.GetValue(instance)!;
        Vector128<long> storedVector = (Vector128<long>)aligned16Type.GetField("Inner")!.GetValue(storedValue)!;
        Assert.True(storedVector == expected, "The precompiled setter stored an incorrect 16-byte field");
        object actual = getter.Invoke(instance, null)!;
        Vector128<long> actualVector = (Vector128<long>)aligned16Type.GetField("Inner")!.GetValue(actual)!;
        Assert.True(actualVector == expected, "The precompiled getter returned an incorrect 16-byte field");
        Assert.True(ReferenceEquals(tagField.GetValue(instance), tag), "The precompiled setter overwrote the following object reference");

        valueField.SetValue(instance, boxedValue);
        actual = getter.Invoke(instance, null)!;
        actualVector = (Vector128<long>)aligned16Type.GetField("Inner")!.GetValue(actual)!;
        Assert.True(actualVector == expected, "The precompiled getter disagreed with the runtime field offset");

        GC.Collect();
        GC.KeepAlive(instance);
    }

    public static int Main()
    {
        TestAccessors();
        return 100;
    }
}
