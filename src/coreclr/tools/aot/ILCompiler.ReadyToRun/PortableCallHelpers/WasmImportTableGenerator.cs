// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using Internal.IL;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.PortableCallHelpers
{
    internal static class WasmImportTableGenerator
    {
        // The layout is shared with WasmPInvokeImport in vm/dllimport.cpp.
        internal const string TableSymbol = "g_WasmPInvokeImports";

        public static void AddImportTable(Action<DependencyNodeCore<NodeFactory>> root, ReadyToRunCompilerContext context,
            List<PInvokeInfo> pinvokes, InteropLogger log)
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

            if (imports.Count == 0)
                return;

            var table = new ImportTableNode(imports, context);
            foreach (ImportEntryNode import in table.Imports)
                root(import);
        }

        private sealed class ImportTableNode : ArrayOfEmbeddedDataNode<ImportEntryNode>, ISymbolDefinitionNode
        {
            private readonly List<ImportEntryNode> _imports = [];

            public ImportTableNode(List<PInvokeInfo> imports, ReadyToRunCompilerContext context)
                : base(TableSymbol, Comparer<ImportEntryNode>.Create((left, right) => left.Index.CompareTo(right.Index)))
            {
                int pointerSize = context.Target.PointerSize;
                int stringOffset = checked((imports.Count + 1) * 3 * pointerSize);
                for (int i = 0; i < imports.Count; i++)
                {
                    PInvokeInfo import = imports[i];
                    var function = new ExternFunctionSymbolNode(
                        new Utf8String("__wasm_pinvoke_import_" + i.ToString(CultureInfo.InvariantCulture)),
                        import.Method.Signature, isUnmanagedCallersOnly: true, isAsyncCall: false,
                        hasGenericContextArg: false,
                        new WasmLinkageMetadata(new Utf8String(import.EntryPoint), new Utf8String(import.Module)));

                    Utf8String module = new(import.Module);
                    Utf8String entryPoint = new(import.EntryPoint);
                    var entry = new ImportEntryNode(this, i, stringOffset, module, stringOffset + module.Length + 1, entryPoint, function);
                    _imports.Add(entry);
                    stringOffset = checked(stringOffset + module.Length + entryPoint.Length + 2);
                }
            }

            public List<ImportEntryNode> Imports => _imports;

            // The runtime looks the table up by this exact name, so it must not carry the
            // compilation-unit prefix that embedded-data containers normally add.
            void ISymbolNode.AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(TableSymbol);

            protected override string GetName(NodeFactory factory) => $"Region {TableSymbol}";

            protected override void GetElementDataForNodes(ref ObjectDataBuilder builder, NodeFactory factory, bool relocsOnly)
            {
                base.GetElementDataForNodes(ref builder, factory, relocsOnly);

                // A null module terminates the array without a separate count symbol.
                builder.EmitZeroPointer();
                builder.EmitZeroPointer();
                builder.EmitZeroPointer();

                foreach (ImportEntryNode import in _imports)
                {
                    builder.EmitBytes(import.Module.AsSpan().ToArray());
                    builder.EmitByte(0);
                    builder.EmitBytes(import.EntryPoint.AsSpan().ToArray());
                    builder.EmitByte(0);
                }
            }
        }

        private sealed class ImportEntryNode : EmbeddedObjectNode
        {
            private readonly ImportTableNode _table;
            private readonly int _moduleOffset;
            private readonly int _entryPointOffset;
            private readonly Utf8String _module;
            private readonly Utf8String _entryPoint;
            private readonly ExternFunctionSymbolNode _function;

            public ImportEntryNode(ImportTableNode table, int index, int moduleOffset, Utf8String module,
                int entryPointOffset, Utf8String entryPoint, ExternFunctionSymbolNode function)
            {
                _table = table;
                Index = index;
                _moduleOffset = moduleOffset;
                _module = module;
                _entryPointOffset = entryPointOffset;
                _entryPoint = entryPoint;
                _function = function;
            }

            public int Index { get; }
            public Utf8String Module => _module;
            public Utf8String EntryPoint => _entryPoint;

            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 203681417;

            protected override string GetName(NodeFactory factory) => $"Wasm P/Invoke import {_table.GetMangledName(factory.NameMangler)}[{Index}]";

            protected override void OnMarked(NodeFactory factory) => _table.AddEmbeddedObject(this);

            public override void AddStaticDependencies(DependencySink sink, NodeFactory factory)
            {
                sink.Add(_table, "Wasm P/Invoke import table");
                sink.Add(_function, "Wasm P/Invoke imported function");
            }

            public override void EncodeData(ref ObjectDataBuilder dataBuilder, NodeFactory factory, bool relocsOnly)
            {
                dataBuilder.EmitPointerReloc(_table, _moduleOffset);
                dataBuilder.EmitPointerReloc(_table, _entryPointOffset);
                dataBuilder.EmitPointerReloc(_function);
            }

            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => Index.CompareTo(((ImportEntryNode)other).Index);
        }
    }
}
