// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

using crossgen2::ILCompiler.DependencyAnalysis;
using crossgen2::ILCompiler.ObjectWriter;
using crossgen2::Internal.Text;

using Xunit;

namespace ILCompiler.ReadyToRun.Tests;

public class WasmRelocatableObjectWriterTests
{
    [Fact]
    public void ExceptionTagRelocationIsRejected()
    {
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        Utf8String methodName = new("method");
        WasmSection codeSection = new(WasmSectionType.Code, new MemoryStream([0x80, 0x80, 0x80, 0x80, 0]),
            new Utf8String(ObjectNodeSection.WasmCodeSection.Name), 0);
        WasmSections sections = new();
        sections.Add(ObjectNodeSection.WasmCodeSection.Name, 0, codeSection);
        WasmSymbolManager symbols = new();
        symbols.AddDefinition(methodName, WasmIndexSpace.Function);

        WasmRelocatableObjectWriter writer = (WasmRelocatableObjectWriter)RuntimeHelpers.GetUninitializedObject(
            typeof(WasmRelocatableObjectWriter));
        Type baseType = typeof(WasmObjectWriter);
        baseType.GetField("_sections", PrivateInstance)!.SetValue(writer, sections);
        baseType.GetField("_wasmSymbolManager", PrivateInstance)!.SetValue(writer, symbols);
        FieldInfo definitions = baseType.GetField("_definedSymbols", PrivateInstance)!;
        definitions.SetValue(writer, Activator.CreateInstance(definitions.FieldType));
        typeof(WasmRelocatableObjectWriter).GetField("_linkingSymbolIndices", PrivateInstance)!
            .SetValue(writer, new Dictionary<Utf8String, int> { [methodName] = 0 });

        Type relocationType = typeof(crossgen2::ILCompiler.ObjectWriter.ObjectWriter)
            .GetNestedType("SymbolicRelocation", BindingFlags.NonPublic)!;
        IList relocations = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(relocationType))!;
        relocations.Add(Activator.CreateInstance(relocationType, 0L,
            RelocType.WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB, methodName, 0L)!);

        using MemoryStream payload = new();
        MethodInfo writeRelocations = typeof(WasmRelocatableObjectWriter).GetMethod("WriteRelocationEntries", PrivateInstance)!;
        TargetInvocationException invocation = Assert.Throws<TargetInvocationException>(() =>
            writeRelocations.Invoke(writer, [codeSection, 0, relocations, payload]));
        NotSupportedException exception = Assert.IsType<NotSupportedException>(invocation.InnerException);
        Assert.Contains(nameof(RelocType.WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB), exception.Message);
        Assert.Equal(0, payload.Length);
    }
}
