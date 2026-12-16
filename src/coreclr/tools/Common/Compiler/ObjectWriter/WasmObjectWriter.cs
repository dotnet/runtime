// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.IL;
using Internal.JitInterface;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.ObjectWriter
{
    /// <summary>
    /// Base class for WebAssembly object writers.
    /// </summary>
    internal abstract partial class WasmObjectWriter : ObjectWriter
    {
        private static readonly Utf8String s_compilerVersion = new(
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion);

        private readonly Dictionary<ObjectNodeSection, WasmSectionType> _sectionToType = new()
        {
            { WasmObjectNodeSection.MemorySection, WasmSectionType.Memory },
            { WasmObjectNodeSection.FunctionSection, WasmSectionType.Function },
            { WasmObjectNodeSection.TableSection, WasmSectionType.Table },
            { WasmObjectNodeSection.ElementSection, WasmSectionType.Element },
            { WasmObjectNodeSection.ExportSection, WasmSectionType.Export },
            { WasmObjectNodeSection.ImportSection, WasmSectionType.Import },
            { WasmObjectNodeSection.GlobalSection, WasmSectionType.Global },
            { ObjectNodeSection.WasmTypeSection, WasmSectionType.Type },
            { ObjectNodeSection.WasmCodeSection, WasmSectionType.Code },
            { WasmObjectNodeSection.DataCountSection, WasmSectionType.DataCount },
            { WasmObjectNodeSection.DataSection, WasmSectionType.Data },
        };

        // Sections emitted before data segments.
        private readonly string[] _sectionOrder =
        [
            ObjectNodeSection.WasmTypeSection.Name,
            WasmObjectNodeSection.ImportSection.Name,
            WasmObjectNodeSection.FunctionSection.Name,
            WasmObjectNodeSection.TableSection.Name,
            WasmObjectNodeSection.MemorySection.Name,
            // Tag section (unused)
            WasmObjectNodeSection.GlobalSection.Name,
            WasmObjectNodeSection.ExportSection.Name,
            WasmObjectNodeSection.ElementSection.Name,
            WasmObjectNodeSection.DataCountSection.Name,
            // Code metadata must precede the code section: https://webassembly.github.io/branch-hinting/metadata/code/binary.html
            "metadata.code.branch_hint",
            ObjectNodeSection.WasmCodeSection.Name,
            WasmObjectNodeSection.DataSection.Name,
        ];

        private static readonly ObjectNodeSection WasmBranchHintsSection =
            new("metadata.code.branch_hint", SectionType.Debug, needsAlign: false);

        private protected readonly Dictionary<string, WasmGlobal> _definedGlobals = new();
        /// <summary>Names of the writer-inserted stub functions, which are the only exported functions.</summary>
        private protected readonly List<Utf8String> _wasmStubNames = new();
        private protected readonly WasmSections _sections = new();
        private protected readonly WasmSymbolManager _wasmSymbolManager = new();
        private readonly WasmFunctionBodyDeduplicator _functionBodyDeduplicator = new();
        private readonly Dictionary<Utf8String, int> _tableSlotIndices = [];
        private readonly List<Utf8String> _tableSlotFunctions = [];
#if READYTORUN
        private int? _runtimeFunctionTableStart;
#endif
        private readonly List<FoldedFunctionAlias> _foldedFunctionAliases = [];
        private readonly Dictionary<int, List<WasmBranchHint>> _branchHintsByFunction = [];
        /// <summary>
        /// Maps symbol names to their location in the object file. These definitions do not encode
        /// logical WebAssembly indices and must not be used to resolve index relocations.
        /// </summary>
        private protected Dictionary<Utf8String, SymbolDefinition> _definedSymbols;
        private readonly Dictionary<Utf8String, INodeWithTypeSignature> _externalFunctions = new();
        private int[] _sectionEmitOrder;

        /// <summary>
        /// The number of entries in the image's function pointer table.
        /// </summary>
        private protected int MethodCount => _tableSlotFunctions.Count;

        private protected int ActualFunctionCount => _wasmSymbolManager.GetDefinitionCount(WasmIndexSpace.Function);

        private protected virtual bool ShouldDeduplicateFunctionBodies => false;
        private protected abstract string WasmProducerName { get; }

        private readonly struct FoldedFunctionAlias
        {
            public FoldedFunctionAlias(
                ObjectNode node,
                ObjectNode.ObjectData data,
                Utf8String name,
                Utf8String alternateName,
                Utf8String canonicalName)
            {
                Node = node;
                Data = data;
                Name = name;
                AlternateName = alternateName;
                CanonicalName = canonicalName;
            }

            public ObjectNode Node { get; }
            public ObjectNode.ObjectData Data { get; }
            public Utf8String Name { get; }
            public Utf8String AlternateName { get; }
            public Utf8String CanonicalName { get; }
        }

        private protected int[] SectionEmitOrder
        {
            get
            {
                _sectionEmitOrder ??= _sectionOrder
                    .Where(_sections.Contains)
                    .Select(_sections.GetSectionIndex)
                    .ToArray();

                return _sectionEmitOrder;
            }
        }

        protected WasmObjectWriter(NodeFactory factory, ObjectWritingOptions options, OutputInfoBuilder outputInfoBuilder)
            : base(factory, options, outputInfoBuilder)
        {
        }

        private protected void EmitProducersSection(Stream outputFileStream)
        {
            using MemoryStream payload = CreateProducersSectionPayload();
            var section = new WasmCustomSection(payload, new Utf8String("producers"), sectionIndex: -1);
            section.EmitToStream(outputFileStream);
        }

        private protected MemoryStream CreateProducersSectionPayload()
        {
            MemoryStream payload = new();
            WriteULEB128(payload, 2);
            WriteProducerField(payload, new Utf8String("processed-by"), new Utf8String(WasmProducerName), s_compilerVersion);
            WriteProducerField(payload, new Utf8String("sdk"), new Utf8String(".NET"), s_compilerVersion);
            payload.Position = 0;
            return payload;
        }

        private static void WriteProducerField(Stream output, Utf8String field, Utf8String name, Utf8String version)
        {
            WriteName(output, field);
            WriteULEB128(output, 1);
            WriteName(output, name);
            WriteName(output, version);
        }

        private protected static void WriteName(Stream output, Utf8String value)
        {
            WriteULEB128(output, (ulong)value.Length);
            output.Write(value.AsSpan());
        }

        private protected static void WriteULEB128(Stream output, ulong value)
        {
            Span<byte> buffer = stackalloc byte[(int)DwarfHelper.SizeOfULEB128(value)];
            int written = DwarfHelper.WriteULEB128(buffer, value);
            output.Write(buffer.Slice(0, written));
        }

        public override void EmitObject(
            Stream outputFileStream,
            IReadOnlyCollection<DependencyNode> nodes,
            IObjectDumper dumper,
            Logger logger)
        {
            if (ShouldDeduplicateFunctionBodies)
            {
                _functionBodyDeduplicator.Prepare(nodes, _nodeFactory, ShouldSkip);
            }
            base.EmitObject(outputFileStream, nodes, dumper, logger);
#if READYTORUN
            if (_nodeFactory.RuntimeFunctionsTable is { } runtimeFunctions)
            {
                logger.LogMessage($"Wasm runtime functions: {runtimeFunctions.WasmRuntimeFunctionCount} slots, {runtimeFunctions.WasmSkipCount - runtimeFunctions.WasmAlignmentSkipCount} skips, {runtimeFunctions.WasmAlignmentSkipCount} final alignment skips.");
            }
#endif

            bool ShouldSkip(ObjectNode node)
            {
                if (node.ShouldSkipEmittingObjectNode(_nodeFactory))
                {
                    return true;
                }

                return node is ISymbolNode symbol
                    && _nodeFactory.ObjectInterner.GetDeduplicatedSymbol(_nodeFactory, symbol) != symbol;
            }
        }

        private protected override void PrepareImportsForUndefinedSymbols()
        {
            // Imports must be registered before layout consumes function indices. Only actual unresolved
            // references require imports; a marked extern can also resolve to a definition in this object.
            foreach (Utf8String name in GetUndefinedSymbols())
            {
                if (_externalFunctions.TryGetValue(name, out INodeWithTypeSignature function))
                {
                    if (function.Signature is null)
                    {
                        throw new InvalidOperationException($"Extern function '{name}' has no known signature and cannot be imported on Wasm");
                    }

                    int typeIndex = RegisterSignature(WasmLowering.GetSignature(function).FuncType);
                    string importModule = "env";
                    string importName = name.ToString();
                    if (function is INodeWithLinkageMetadata { LinkageMetadata: WasmLinkageMetadata import })
                    {
                        importModule = import.ImportModule.ToString();
                        importName = import.ImportName.ToString();
                    }
                    WriteImport(new WasmImport(importModule, importName, new WasmFunctionImportType(typeIndex)), name);
                }
            }
        }

        private protected static void EmitWasmHeader(Stream outputFileStream)
        {
            outputFileStream.Write("\0asm"u8);
            outputFileStream.Write([0x1, 0x0, 0x0, 0x0]);
        }

        private protected override void CreateSection(
            ObjectNodeSection section,
            Utf8String comdatName,
            Utf8String symbolName,
            int sectionIndex,
            Stream sectionStream)
        {
            WasmSectionType sectionType = GetWasmSectionType(section);
            SectionDataEmitter wasmSection;
            if (section.Type == SectionType.Debug)
            {
                Utf8String sectionName = new(section.Name);
                wasmSection = new WasmCustomSection(sectionStream, sectionName, sectionIndex);
                EmitSymbolDefinition(sectionIndex, sectionName);
            }
            else if (sectionType == WasmSectionType.Data)
            {
                wasmSection = CreateDataSection(section, sectionIndex, sectionStream);
            }
            else
            {
                Utf8String sectionName = new(section.Name);
                wasmSection = sectionType switch
                {
                    WasmSectionType.Type or WasmSectionType.Code => new WasmExternallyCountedSection(sectionType, sectionStream, sectionName, sectionIndex),
                    WasmSectionType.Import => new WasmImportSection(sectionStream, sectionName, sectionIndex),
                    WasmSectionType.Function => new WasmFunctionSection(sectionStream, sectionName, sectionIndex),
                    WasmSectionType.Global => new WasmGlobalSection(sectionStream, sectionName, sectionIndex),
                    WasmSectionType.Export => new WasmExportSection(sectionStream, sectionName, sectionIndex),
                    WasmSectionType.Element => new WasmElementSection(sectionStream, sectionName, sectionIndex),
                    _ => new WasmSection(sectionType, sectionStream, sectionName, sectionIndex),
                };
            }

            Debug.Assert(_sections.Sections.Count == sectionIndex);
            _sections.Add(section.Name, sectionIndex, wasmSection);
        }

        private protected abstract SectionDataEmitter CreateDataSection(
            ObjectNodeSection section,
            int sectionIndex,
            Stream sectionStream);

        private protected override void RecordMethodSignature(WasmTypeNode signature)
        {
            Utf8StringBuilder mangledNameBuilder = new();
            signature.AppendMangledName(_nodeFactory.NameMangler, mangledNameBuilder);
            Utf8String mangledName = mangledNameBuilder.ToUtf8String();
            // Record the signature's wasm type index in the shared symbol table. The signature bytes
            // are emitted by the node's own data; here we only assign its index.
            _wasmSymbolManager.AddDefinition(mangledName, WasmIndexSpace.Type);
        }

        private protected override void RecordMethodDeclaration(INodeWithTypeSignature node)
        {
            if (node is not ISymbolDefinitionNode && !node.RepresentsIndirectionCell)
            {
                _externalFunctions.TryAdd(GetMangledName(node), node);
            }
        }

        private protected override void RecordMethodDefinition(INodeWithTypeSignature node)
        {
            Utf8String methodName = new(node.GetMangledName(_nodeFactory.NameMangler));
            Utf8String alternateName = _nodeFactory.GetSymbolAlternateName(node, out _);

            if (_functionBodyDeduplicator.TryGetCanonicalBody((ObjectNode)node, out ObjectNode canonical))
            {
                Utf8String canonicalName = GetMangledName((ISymbolNode)canonical);
                // A Wasm function index has only one name-section entry. Keep all managed aliases in
                // diagnostic output, but engine-level samples necessarily use the canonical name.
                _wasmSymbolManager.AddAlias(methodName, canonicalName);
                RegisterTableSlot(methodName, canonicalName);
                RecordRuntimeFunctionPadding((ObjectNode)node, 0, canonicalName);

                if (!alternateName.IsNull)
                {
                    Utf8String alternateCName = ExternCName(alternateName);
                    _wasmSymbolManager.AddAlias(alternateCName, canonicalName);
                    RegisterTableSlotAlias(alternateCName, methodName);
                }
                return;
            }

            int functionDefinitionIndex = ActualFunctionCount;
            WriteSignatureIndexForFunction(node);
            RegisterFunctionSymbol(methodName);
            RegisterTableSlot(methodName, methodName);
            RecordRuntimeFunctionPadding((ObjectNode)node, 0, methodName);
            RecordBranchHints(functionDefinitionIndex, node);

            if (!alternateName.IsNull)
            {
                Utf8String alternateCName = ExternCName(alternateName);
                _wasmSymbolManager.AddAlias(alternateCName, methodName);
                RegisterTableSlotAlias(alternateCName, methodName);
            }

            if (node is INodeWithFunclets nodeWithFunclets)
            {
                RecordFunclets(nodeWithFunclets);
            }
        }

        private protected override bool TryRecordFoldedObjectNode(
            ObjectNode node,
            ObjectNode.ObjectData nodeContents,
            Utf8String currentSymbolName)
        {
            if (!_functionBodyDeduplicator.TryGetCanonicalBody(node, out ObjectNode canonical))
            {
                return false;
            }

            Utf8String alternateName = _nodeFactory.GetSymbolAlternateName((ISymbolNode)node, out _);
            _foldedFunctionAliases.Add(new FoldedFunctionAlias(
                node,
                nodeContents,
                currentSymbolName,
                alternateName.IsNull ? default : ExternCName(alternateName),
                GetMangledName((ISymbolNode)canonical)));
            return true;
        }

        private protected override void RecordFoldedSymbolDefinitions(
            IDictionary<Utf8String, SymbolDefinition> definedSymbols)
        {
            foreach (FoldedFunctionAlias alias in _foldedFunctionAliases)
            {
                SymbolDefinition canonical = definedSymbols[alias.CanonicalName];
                definedSymbols.Add(alias.Name, canonical);
                if (!alias.AlternateName.IsNull)
                {
                    definedSymbols.Add(alias.AlternateName, canonical);
                }

                if (_outputInfoBuilder is not null)
                {
                    OutputNode outputNode = new OutputNode(
                        canonical.SectionIndex,
                        checked((ulong)canonical.Value),
                        canonical.Size,
                        GetNodeTypeName(alias.Node.GetType()));
                    _outputInfoBuilder.AddNode(outputNode, alias.Data.DefinedSymbols[0]);
                    _outputInfoBuilder.AddSymbol(new OutputSymbol(canonical.SectionIndex, checked((ulong)canonical.Value), alias.Name));
                    if (!alias.AlternateName.IsNull)
                    {
                        _outputInfoBuilder.AddSymbol(new OutputSymbol(
                            canonical.SectionIndex,
                            checked((ulong)canonical.Value),
                            alias.AlternateName));
                    }
                }
            }
        }

        private void RecordFunclets(INodeWithFunclets nodeWithFunclets)
        {
            FuncletKind[] funcletKinds = nodeWithFunclets.GetFuncletKinds();
            if (funcletKinds.Length < 1)
            {
                return;
            }

            WasmValueType pointerType = _nodeFactory.Target.PointerSize == 8 ? WasmValueType.I64 : WasmValueType.I32;
            string mangledNodeName = nodeWithFunclets.GetMangledName(_nodeFactory.NameMangler);

            for (int i = 0; i < funcletKinds.Length; i++)
            {
                WasmFuncType funcletSignature = GetFuncletType(funcletKinds[i], pointerType);
                Utf8String funcletName = GetFuncletName(new Utf8String(mangledNodeName), i);
                RegisterFunctionSymbol(funcletName);
                RegisterTableSlot(funcletName, funcletName);
                RecordRuntimeFunctionPadding((ObjectNode)nodeWithFunclets, i + 1, funcletName);
                RegisterStubIndexAndSignature(funcletSignature);
            }
        }

        private void RecordBranchHints(int functionDefinitionIndex, INodeWithTypeSignature node)
        {
            if (node is not INodeWithWasmBranchHints nodeWithHints)
            {
                return;
            }

            foreach (WasmBranchHint hint in nodeWithHints.WasmBranchHints)
            {
                int hintFunctionIndex = checked(functionDefinitionIndex + checked((int)hint.FunctionOrdinal));
                if (!_branchHintsByFunction.TryGetValue(hintFunctionIndex, out List<WasmBranchHint> hints))
                {
                    hints = [];
                    _branchHintsByFunction.Add(hintFunctionIndex, hints);
                }

                hints.Add(hint);
            }
        }

        private protected readonly struct WasmCodeOffsetAdjustment
        {
            public WasmCodeOffsetAdjustment(uint endOffset, uint totalShrink)
            {
                EndOffset = endOffset;
                TotalShrink = totalShrink;
            }

            public uint EndOffset { get; }
            public uint TotalShrink { get; }
        }

        private protected void AdjustWasmBranchHintOffsets(
            int functionDefinitionIndex,
            IReadOnlyList<WasmCodeOffsetAdjustment> adjustments,
            uint codeLength)
        {
            if (!_branchHintsByFunction.TryGetValue(functionDefinitionIndex, out List<WasmBranchHint> hints))
            {
                return;
            }

            for (int i = 0; i < hints.Count; i++)
            {
                WasmBranchHint hint = hints[i];
                uint totalShrink = 0;
                foreach (WasmCodeOffsetAdjustment adjustment in adjustments)
                {
                    if (hint.CodeOffset < adjustment.EndOffset)
                    {
                        break;
                    }

                    totalShrink = adjustment.TotalShrink;
                }

                if (hint.CodeOffset < totalShrink)
                {
                    throw new InvalidDataException("A Wasm branch hint offset precedes the relocation shrink applied to its function.");
                }

                uint adjustedOffset = hint.CodeOffset - totalShrink;
                if (adjustedOffset >= codeLength)
                {
                    throw new InvalidDataException($"Wasm branch hint offset {adjustedOffset} is outside function {functionDefinitionIndex}.");
                }

                hints[i] = new WasmBranchHint(
                    hint.FunctionOrdinal,
                    adjustedOffset,
                    hint.IsLikelyTaken);
            }
        }

        private protected void WriteWasmBranchHints()
        {
            if (_branchHintsByFunction.Count == 0)
            {
                return;
            }

            byte[] payload = EncodeBranchHintSectionPayload(
                _branchHintsByFunction,
                _wasmSymbolManager.GetImportCount(WasmIndexSpace.Function),
                ActualFunctionCount);
            GetOrCreateSection(WasmBranchHintsSection).EmitData(payload);
        }

        internal static byte[] EncodeBranchHintSectionPayload(
            Dictionary<int, List<WasmBranchHint>> hintsByFunction,
            int functionImportCount,
            int functionCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(functionImportCount);
            ArgumentOutOfRangeException.ThrowIfNegative(functionCount);
            if (hintsByFunction.Count == 0)
            {
                return Array.Empty<byte>();
            }

            using MemoryStream payload = new();
            WriteULEB128(payload, (ulong)hintsByFunction.Count);
            List<KeyValuePair<int, List<WasmBranchHint>>> functions = new(hintsByFunction);
            functions.Sort(static (left, right) => left.Key.CompareTo(right.Key));
            foreach (KeyValuePair<int, List<WasmBranchHint>> entry in functions)
            {
                if ((uint)entry.Key >= (uint)functionCount)
                {
                    throw new InvalidDataException($"Wasm branch hint references missing function definition {entry.Key}.");
                }

                List<WasmBranchHint> hints = entry.Value;
                if (hints.Count == 0)
                {
                    throw new InvalidDataException($"Wasm branch hint function {entry.Key} has no hints.");
                }

                hints.Sort(static (left, right) => left.CodeOffset.CompareTo(right.CodeOffset));
                for (int i = 1; i < hints.Count; i++)
                {
                    if (hints[i - 1].CodeOffset == hints[i].CodeOffset)
                    {
                        throw new InvalidDataException($"Duplicate Wasm branch hint at function {entry.Key}, offset {hints[i].CodeOffset}.");
                    }
                }

                WriteULEB128(payload, checked((ulong)checked(functionImportCount + entry.Key)));
                WriteULEB128(payload, (ulong)hints.Count);
                foreach (WasmBranchHint hint in hints)
                {
                    WriteULEB128(payload, hint.CodeOffset);
                    WriteULEB128(payload, 1);
                    WriteULEB128(payload, hint.IsLikelyTaken ? 1UL : 0UL);
                }
            }

            return payload.ToArray();
        }

        private void RecordRuntimeFunctionPadding(ObjectNode node, int frameIndex, Utf8String functionName)
        {
#if READYTORUN
            if (node is DependencyAnalysis.ReadyToRun.MethodWithGCInfo method)
            {
                int count = _nodeFactory.RuntimeFunctionsTable.GetWasmPaddingAfter(method, frameIndex, out int ordinal);
                _runtimeFunctionTableStart ??= _tableSlotFunctions.Count - 1;
                Debug.Assert(_tableSlotFunctions.Count - 1 - _runtimeFunctionTableStart.Value == ordinal);
                for (int i = 0; i < count; i++)
                {
                    _tableSlotFunctions.Add(functionName);
                }
            }
#endif
        }

        private protected static Utf8String GetFuncletName(Utf8String methodName, int index) =>
            new($"{methodName}_funclet_{index}");

        private static WasmFuncType GetFuncletType(FuncletKind funcletKind, WasmValueType pointerType)
        {
            return funcletKind switch
            {
                FuncletKind.CatchOrFilterHandler or FuncletKind.Filter => new WasmFuncType(
                    new([pointerType, pointerType, pointerType]), new([pointerType])), // (SP, FP, EXN) -> RESULT
                _ => new WasmFuncType(new([pointerType, pointerType]), new([])), // (SP, FP) -> void
            };
        }

        private void WriteFunctionEntry(int signatureIndex)
        {
            WasmFunctionSection section = GetOrCreateSection<WasmFunctionSection>(
                WasmObjectNodeSection.FunctionSection,
                out SectionWriter writer);
            section.WriteEntry(writer, signatureIndex);
        }

        private void WriteSignatureIndexForFunction(INodeWithTypeSignature node)
        {
            WasmFuncType signature = WasmLowering.GetSignature(node).FuncType;
            Utf8String key = signature.GetMangledName(_nodeFactory.NameMangler);
            if (!_wasmSymbolManager.TryGetSymbol(key, out WasmSymbol signatureSymbol))
            {
                throw new InvalidOperationException($"Signature index of {key} not found for function: {node.ToString()}");
            }

            WriteFunctionEntry(signatureSymbol.Index);
        }

        /// <summary>
        /// Adds the given import entry, including its prefix (module/name/kind) and body (external ref).
        /// </summary>
        private protected void WriteImport(WasmImport import, Utf8String symbolName = default)
        {
            Utf8String importName = new(import.Name);
            if (symbolName.IsNull)
            {
                symbolName = importName;
            }
            _wasmSymbolManager.AddImport(symbolName, GetIndexSpace(import.Kind), import.Index, hasExplicitName: !symbolName.Equals(importName));

            WasmImportSection section = GetOrCreateSection<WasmImportSection>(
                WasmObjectNodeSection.ImportSection,
                out SectionWriter writer);
            writer.EmitSymbolDefinition(symbolName);
            section.WriteEntry(writer, import);
        }

        /// <summary>
        /// Maps an import kind to the index space where it can be referenced.
        /// Imports are always the first logical entries in their respective index spaces.
        /// </summary>
        private static WasmIndexSpace GetIndexSpace(WasmExternalKind kind) => kind switch
        {
            WasmExternalKind.Function => WasmIndexSpace.Function,
            WasmExternalKind.Table => WasmIndexSpace.Table,
            WasmExternalKind.Memory => WasmIndexSpace.Memory,
            WasmExternalKind.Global => WasmIndexSpace.Global,
            WasmExternalKind.Tag => WasmIndexSpace.Tag,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        private void WriteExport(string name, WasmExportKind kind, int index)
        {
            WasmExportSection section = GetOrCreateSection<WasmExportSection>(
                WasmObjectNodeSection.ExportSection,
                out SectionWriter writer);
            section.WriteEntry(writer, new WasmExport(name, kind, index));
        }

        private protected void WriteFunctionExport(string name, int functionIndex) =>
            WriteExport(name, WasmExportKind.Function, functionIndex);

        private protected void WriteTableExport(string name, int tableIndex) =>
            WriteExport(name, WasmExportKind.Table, tableIndex);

        private protected void WriteMemoryExport(string name, int memoryIndex) =>
            WriteExport(name, WasmExportKind.Memory, memoryIndex);

        private protected void WriteGlobalExport(string name, int globalIndex) =>
            WriteExport(name, WasmExportKind.Global, globalIndex);

        private protected void WriteElementSegment(ReadOnlyMemory<int> functionIndices, WasmInstructionGroup offsetExpr)
        {
            WasmElementSection section = GetOrCreateSection<WasmElementSection>(
                WasmObjectNodeSection.ElementSection,
                out SectionWriter writer);
            section.WriteEntry(writer, new WasmElementSegment(functionIndices, offsetExpr));
        }

        private protected SectionDataEmitter GetOrCreateSection(
            ObjectNodeSection section,
            out SectionWriter writer)
        {
            return GetOrCreateSection<SectionDataEmitter>(section, out writer);
        }

        private protected TSection GetOrCreateSection<TSection>(
            ObjectNodeSection section,
            out SectionWriter writer)
            where TSection : SectionDataEmitter
        {
            writer = GetOrCreateSection(section);
            return _sections.GetSection<TSection>(writer.SectionIndex);
        }

        private WasmSectionType GetWasmSectionType(ObjectNodeSection section)
        {
            if (!_sectionToType.TryGetValue(section, out WasmSectionType sectionType))
            {
                // All other sections map to generic data segments in Wasm.
                // TODO-WASM: Consider making the mapping explicit for every possible node type.
                return WasmSectionType.Data;
            }

            return sectionType;
        }

        // TODO-WASM: In the future, we may want to consider representing Wasm globals in the dependency graph so that they
        // can be referenced by other nodes and we can make effective use of them.
        private protected void WriteGlobal(
            string name,
            WasmValueType valueType,
            WasmMutabilityType mutability,
            WasmInstructionGroup initExpr)
        {
            Utf8String symbolName = new(name);
            _wasmSymbolManager.AddDefinition(symbolName, WasmIndexSpace.Global);
            int index = _wasmSymbolManager.GetSymbol(symbolName).Index;
            WasmGlobal global = new(
                index,
                name: name,
                valueType,
                mutability,
                initExpr);
            bool added = _definedGlobals.TryAdd(name, global);
            Debug.Assert(added, $"Duplicate global name: {name}");

            WasmGlobalSection section = GetOrCreateSection<WasmGlobalSection>(
                WasmObjectNodeSection.GlobalSection,
                out SectionWriter writer);
            section.WriteEntry(writer, global);
        }

        private protected void RegisterFunctionSymbol(Utf8String name) =>
            _wasmSymbolManager.AddDefinition(name, WasmIndexSpace.Function);

        private void RegisterTableSlot(Utf8String name, Utf8String functionName)
        {
            int slot = _tableSlotFunctions.Count;
            _tableSlotIndices.Add(name, slot);
            _tableSlotFunctions.Add(functionName);
        }

        private void RegisterTableSlotAlias(Utf8String alias, Utf8String target) =>
            _tableSlotIndices.Add(alias, _tableSlotIndices[target]);

        private protected int GetTableSlot(Utf8String name) => _tableSlotIndices[name];

        private protected int[] GetTableSlotFunctionIndices()
        {
            int[] functionIndices = new int[_tableSlotFunctions.Count];
            for (int i = 0; i < functionIndices.Length; i++)
            {
                functionIndices[i] = _wasmSymbolManager.GetSymbol(_tableSlotFunctions[i]).Index;
            }
            return functionIndices;
        }

        // This effectively recreates the logic of RecordMethodDefinition, but for manually inserted stubs that are not
        // represented by nodes in the dependency graph.
        // TODO-Wasm: for maintability, we should try and push some of this into the dependency graph when we do more stub generation.
        private protected void RegisterStubIndexAndSignature(WasmFuncType signature)
        {
            int signatureIndex = RegisterSignature(signature);
            WriteFunctionEntry(signatureIndex);
        }

        private protected void InsertWasmStub(Utf8String name, WasmFunctionBody body)
        {
            SectionWriter codeWriter = GetOrCreateSection(ObjectNodeSection.WasmCodeSection);

            int codeSize = body.EncodeSize();
            byte[] data = new byte[codeSize];
            body.Encode(data);

            codeWriter.EmitSymbolDefinition(name);
            codeWriter.EmitData(data);

            RegisterFunctionSymbol(name);
            RegisterTableSlot(name, name);
            RegisterStubIndexAndSignature(body.Signature);
            _wasmStubNames.Add(name);
        }

        private protected int RegisterSignature(WasmFuncType signature)
        {
            Utf8String signatureKey = signature.GetMangledName(_nodeFactory.NameMangler);
            if (_wasmSymbolManager.TryGetSymbol(signatureKey, out WasmSymbol signatureSymbol))
            {
                return signatureSymbol.Index;
            }

            SectionWriter typeSectionWriter = GetOrCreateSection(ObjectNodeSection.WasmTypeSection);
            byte[] encodedSignature = new byte[signature.EncodeSize()];
            signature.Encode(encodedSignature);
            _wasmSymbolManager.AddDefinition(signatureKey, WasmIndexSpace.Type);
            typeSectionWriter.EmitSymbolDefinition(signatureKey);
            typeSectionWriter.EmitData(encodedSignature);

            return _wasmSymbolManager.GetSymbol(signatureKey).Index;
        }

        // Populate sections whose entries are derived from the completed symbol table.
        private protected override void EmitSymbolTable(
            IDictionary<Utf8String, SymbolDefinition> definedSymbols,
            SortedSet<Utf8String> undefinedSymbols)
        {
            WriteImports();
            WriteGlobalSection();
            WriteElements();

            // Register defined symbols for use when resolving exports and relocations.
            _definedSymbols = new Dictionary<Utf8String, SymbolDefinition>(definedSymbols);
            WriteExports();
        }

        private protected abstract void WriteImports();
        private protected abstract void WriteGlobalSection();
        private protected abstract void WriteExports();
        private protected abstract void WriteElements();

        private protected void FinalizeSectionEntryCounts()
        {
            _sections.GetSection<WasmExternallyCountedSection>(ObjectNodeSection.WasmTypeSection.Name)
                .SetEntryCount(_wasmSymbolManager.GetDefinitionCount(WasmIndexSpace.Type));
            _sections.GetSection<WasmExternallyCountedSection>(ObjectNodeSection.WasmCodeSection.Name)
                .SetEntryCount(ActualFunctionCount);

            Debug.Assert(!_sections.Contains(WasmObjectNodeSection.FunctionSection.Name)
                || _sections.GetSection<WasmFunctionSection>(WasmObjectNodeSection.FunctionSection.Name).EntryCount == ActualFunctionCount);
            Debug.Assert(!_sections.Contains(WasmObjectNodeSection.ImportSection.Name)
                || _sections.GetSection<WasmImportSection>(WasmObjectNodeSection.ImportSection.Name).EntryCount == _wasmSymbolManager.GetImportCount());
            Debug.Assert(!_sections.Contains(WasmObjectNodeSection.GlobalSection.Name)
                || _sections.GetSection<WasmGlobalSection>(WasmObjectNodeSection.GlobalSection.Name).EntryCount == _wasmSymbolManager.GetDefinitionCount(WasmIndexSpace.Global));
        }
    }

    internal static class WasmObjectNodeSection
    {
        // TODO-WASM: Consider alignment needs for data sections
        public static readonly ObjectNodeSection DataSection = new("wasm.data", SectionType.Writeable, needsAlign: false);
        public static readonly ObjectNodeSection DataCountSection = new("wasm.datacount", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection CombinedDataSection = new("wasm.alldata", SectionType.Writeable, needsAlign: false);
        public static readonly ObjectNodeSection FunctionSection = new("wasm.function", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection ExportSection = new("wasm.export", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection ElementSection = new("wasm.element", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection MemorySection = new("wasm.memory", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection TableSection = new("wasm.table", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection ImportSection = new("wasm.import", SectionType.ReadOnly, needsAlign: false);
        public static readonly ObjectNodeSection GlobalSection = new("wasm.global", SectionType.ReadOnly, needsAlign: false);
    }
}
