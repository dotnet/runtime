// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.ObjectWriter;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler;

public static class WasmDataObject
{
    public static void Write(string outputPath, string symbol, byte[] contents, TargetDetails target, Logger logger)
    {
        var context = new CompilerTypeSystemContext(target, SharedGenericsMode.CanonicalReferenceTypes);
        var instructionSetSupport = new InstructionSetSupport(default, default, target.Architecture);
        var compilationGroup = new NoMethodsCompilationModuleGroup(new ReadyToRunCompilationModuleGroupConfig
        {
            Context = context,
            IsCompositeBuildMode = true,
            CompilationModuleSet = [],
            VersionBubbleModuleSet = [],
            CrossModuleInlineable = [],
            InstructionSetSupport = instructionSetSupport,
        });
        var factory = new NodeFactory(context, compilationGroup, profileDataManager: null, new NativeAotNameMangler(),
            corHeaderNode: null, debugDirectoryNode: null, win32Resources: null, flags: default,
            new NodeFactoryOptimizationFlags(), format: default, imageBase: 0, associatedModule: null,
            genericCycleDepthCutoff: -1, genericCycleBreadthCutoff: -1);

        var graph = new DependencyAnalyzer<NoLogStrategy<NodeFactory>, NodeFactory>(factory,
            new SortableDependencyNode.ObjectNodeComparer(CompilerComparer.Instance));
        graph.AddRoot(new BlobNode(new Utf8String(symbol), ObjectNodeSection.ReadOnlyDataSection, contents, sizeof(int)), "Wasm data blob");
        graph.ComputeMarkedNodes();
        factory.SetMarkingComplete();

        using var buffer = new MemoryStream();
        var writer = new WasmRelocatableObjectWriter(factory, ObjectWritingOptions.None, instructionSetSupport);
        writer.EmitObject(buffer, graph.MarkedNodeList, dumper: null, logger);
        byte[] objectBytes = buffer.ToArray();
        if (File.Exists(outputPath) && objectBytes.AsSpan().SequenceEqual(File.ReadAllBytes(outputPath)))
            return;

        File.WriteAllBytes(outputPath, objectBytes);
    }
}
