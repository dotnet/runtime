// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.ObjectWriter;
using Internal.IL;
using Internal.Text;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler.PortableCallHelpers
{
    internal static class WasmImportTableGenerator
    {
        // The layout is shared with WasmPInvokeImport in vm/dllimport.cpp.
        internal const string TableSymbol = "g_WasmPInvokeImports";

        public static void Emit(Stream output, ReadyToRunCompilerContext context,
            ReadyToRunCompilationModuleGroupBase compilationGroup, List<PInvokeInfo> pinvokes,
            InteropLogger log, Logger logger)
        {
            var groups = new SortedDictionary<(string Module, string EntryPoint), List<PInvokeInfo>>(
                Comparer<(string Module, string EntryPoint)>.Create((left, right) =>
                {
                    int result = string.CompareOrdinal(left.Module, right.Module);
                    return result != 0 ? result : string.CompareOrdinal(left.EntryPoint, right.EntryPoint);
                }));
            foreach (PInvokeInfo pinvoke in pinvokes)
            {
                if (!pinvoke.WasmLinkage)
                    continue;

                var key = (pinvoke.Module, pinvoke.EntryPoint);
                if (!groups.TryGetValue(key, out List<PInvokeInfo> group))
                    groups.Add(key, group = []);
                group.Add(pinvoke);
            }

            var imports = new List<PInvokeInfo>(groups.Count);
            foreach (List<PInvokeInfo> group in groups.Values)
            {
                var methods = new List<MethodDesc>(group.Count);
                foreach (PInvokeInfo pinvoke in group)
                    methods.Add(pinvoke.Method);

                if (PInvokeTableGenerator.HasIncompatibleSignatures(methods))
                {
                    log.Warning("WASM0001",
                        $"Wasm import '{group[0].Module}!{group[0].EntryPoint}' has incompatible signatures. Calling it is not supported, and will fail at runtime.");
                    continue;
                }

                imports.Add(group[0]);
            }

            var factory = new NodeFactory(context, compilationGroup, profileDataManager: null,
                new NativeAotNameMangler { CompilationUnitPrefix = new Utf8String(TableSymbol) },
                corHeaderNode: null, debugDirectoryNode: null,
                win32Resources: new Win32Resources.ResourceData((EcmaModule)context.SystemModule, static (_, _, _) => false),
                flags: default, new NodeFactoryOptimizationFlags(),
                format: default, imageBase: 0, associatedModule: null,
                genericCycleDepthCutoff: -1, genericCycleBreadthCutoff: -1);
            var graph = new DependencyAnalyzer<NoLogStrategy<NodeFactory>, NodeFactory>(factory, resultSorter: null);
            if (imports.Count != 0)
                graph.AddRoot(new ImportTableNode(imports), "Wasm P/Invoke imports");
            graph.ComputeMarkedNodes();
            factory.SetMarkingComplete();

            var writer = new WasmRelocatableObjectWriter(factory, ObjectWritingOptions.None, context.InstructionSetSupport);
            writer.EmitObject(output, graph.MarkedNodeList, dumper: null, logger);
        }

        private sealed class ImportTableNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly List<PInvokeInfo> _imports;
            private readonly ExternFunctionSymbolNode[] _functions;

            public ImportTableNode(List<PInvokeInfo> imports)
            {
                _imports = imports;
                _functions = new ExternFunctionSymbolNode[imports.Count];
                for (int i = 0; i < imports.Count; i++)
                {
                    PInvokeInfo import = imports[i];
                    _functions[i] = new ExternFunctionSymbolNode(
                        new Utf8String("__wasm_pinvoke_import_" + i.ToString(CultureInfo.InvariantCulture)),
                        import.Method.Signature, isUnmanagedCallersOnly: true, isAsyncCall: false,
                        hasGenericContextArg: false,
                        new WasmLinkageMetadata(new Utf8String(import.EntryPoint), new Utf8String(import.Module)));
                }
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 203681417;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => TableSymbol;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder builder) => builder.Append(TableSymbol);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer) => 0;

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                var strings = new List<byte[]>(_imports.Count * 2);
                int stringOffset = checked((_imports.Count + 1) * 3 * factory.Target.PointerSize);
                for (int i = 0; i < _imports.Count; i++)
                {
                    EmitString(_imports[i].Module, ref builder, ref stringOffset, strings);
                    EmitString(_imports[i].EntryPoint, ref builder, ref stringOffset, strings);
                    builder.EmitPointerReloc(_functions[i]);
                }

                // A null module terminates the array without a separate count symbol.
                builder.EmitZeroPointer();
                builder.EmitZeroPointer();
                builder.EmitZeroPointer();
                foreach (byte[] bytes in strings)
                {
                    builder.EmitBytes(bytes);
                    builder.EmitByte(0);
                }
                return builder.ToObjectData();
            }

            private void EmitString(string value, ref ObjectDataBuilder builder, ref int offset, List<byte[]> strings)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                builder.EmitPointerReloc(this, offset);
                offset = checked(offset + bytes.Length + 1);
                strings.Add(bytes);
            }
        }
    }
}
