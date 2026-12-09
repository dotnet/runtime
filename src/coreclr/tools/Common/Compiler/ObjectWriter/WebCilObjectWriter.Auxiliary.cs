// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.ReadyToRun;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.Text;

namespace ILCompiler.ObjectWriter
{
    /// Splits the bodies of auxiliary methods into a separate WebAssembly module. The primary module keeps the
    /// Webcil payload, every primary function, and the table slots of primary functions. The auxiliary module
    /// (module_name.1.wasm) contains the auxiliary function bodies, deferred EntryPoints, RuntimeFunctions and GC info
    /// data, and an ActivateModule export, which installs them into their reserved ranges of shared memory and the function
    /// table and marks the module active in the primary module's auxiliary module metadata.
    internal sealed partial class WebCilObjectWriter
    {
        private const string ActivateModuleExportName = "ActivateModule";

        // First auxiliary function index in WasmIndexSpace.Function, including imports; also the
        // exclusive end of the primary function-index span.
        private int _firstAuxiliaryFunctionIndex;

        // First function-pointer-table slot owned by the auxiliary module (module-relative).
        private int _auxiliarySlotStart;

        // Number of consecutive table-0 slots owned by the auxiliary module, including funclets.
        private int _auxiliarySlotCount;

        // ActivateModule index in the auxiliary module's WasmIndexSpace.Function, including imports;
        // its Code-section entry ordinal is this value minus the shared function-import count.
        private int _activationFunctionIndex;

        private protected override bool CanIdenticalMethodBodiesBeDeduplicated(ObjectNode left, ObjectNode right) =>
            (left is MethodWithGCInfo { IsAuxiliary: true }) ==
            (right is MethodWithGCInfo { IsAuxiliary: true });

        private bool IsAuxiliaryFunctionIndex(int index) =>
            _firstAuxiliaryFunctionIndex >= 0 && index >= _firstAuxiliaryFunctionIndex;

        private int GetPartitionedFunctionIndex(int index) => IsAuxiliaryFunctionIndex(index)
            ? index - _firstAuxiliaryFunctionIndex + _wasmSymbolManager.GetImportCount(WasmIndexSpace.Function)
            : index;

        /// <summary>
        /// Computes the range of the function pointer table allotted to the auxiliary module,
        /// as well as the range of entries in the Code and Function section that belong to the
        /// auxiliary module.
        /// </summary>
        /// <param name="tableFunctions">
        /// Maps each module-relative function-table slot to its WebAssembly function index.
        /// </param>
        /// <returns>
        /// True if any methods were placed in the auxiliary module; otherwise, false.
        /// </returns>
        /// <remarks>
        /// Auxiliary methods must come after all primary methods in the function pointer table
        /// and the Code and Function sections.
        /// </remarks>
        private bool PrepareAuxiliaryPartition(int[] tableFunctions)
        {
            // Set up default values to indicate there are no auxiliary functions
            // so that we can exit early from the method with valid values.
            int functionImports = _wasmSymbolManager.GetImportCount(WasmIndexSpace.Function);
            int functionCount = functionImports
                + _wasmSymbolManager.GetDefinitionCount(WasmIndexSpace.Function);

            _auxiliarySlotStart = tableFunctions.Length;
            _auxiliarySlotCount = 0;
            _firstAuxiliaryFunctionIndex = functionCount;

            if (_nodeFactory.AuxiliaryModuleMetadata is null)
                return false;

            int slotStart = int.MaxValue;
            int slotEnd = 0;
            int slotCount = 0;
            foreach (MethodWithGCInfo method in _nodeFactory.EnumerateCompiledMethods())
            {
                if (!method.IsAuxiliary)
                    continue;

                int slot = GetTableSlot(new Utf8String(method.GetMangledName(_nodeFactory.NameMangler)));
                int methodSlotCount = _nodeFactory.RuntimeFunctionsTable.GetWasmTableSlotCount(method);
                slotStart = Math.Min(slotStart, slot);
                slotEnd = Math.Max(slotEnd, slot + methodSlotCount);
                slotCount += methodSlotCount;
            }

            if (slotCount == 0)
                return false;

            if (slotEnd != tableFunctions.Length || slotEnd - slotStart != slotCount)
                throw new InvalidDataException("Auxiliary methods must occupy a contiguous suffix of the WebAssembly function table.");

            bool[] isAuxiliaryFunction = new bool[functionCount];
            int firstAuxiliaryFunctionIndex = functionCount;
            for (int slot = slotStart; slot < slotEnd; slot++)
            {
                int index = tableFunctions[slot];
                isAuxiliaryFunction[index] = true;
                firstAuxiliaryFunctionIndex = Math.Min(firstAuxiliaryFunctionIndex, index);
            }

            for (int slot = 0; slot < slotStart; slot++)
            {
                if (tableFunctions[slot] >= firstAuxiliaryFunctionIndex)
                    throw new InvalidDataException("A WebAssembly function is referenced by both primary and auxiliary table slots.");
            }

            if (firstAuxiliaryFunctionIndex < functionImports)
                throw new InvalidDataException("An auxiliary slot points to an imported function.");
            for (int index = firstAuxiliaryFunctionIndex; index < functionCount; index++)
            {
                if (!isAuxiliaryFunction[index])
                    throw new InvalidDataException("Auxiliary methods must occupy a contiguous suffix of WebAssembly function definitions.");
            }

            _auxiliarySlotStart = slotStart;
            _auxiliarySlotCount = slotCount;
            _firstAuxiliaryFunctionIndex = firstAuxiliaryFunctionIndex;
            return true;
        }

        private sealed class AuxiliaryPartition : IDisposable
        {
            public required WasmExternallyCountedSection PrimaryFunctionSection;
            public required WasmExternallyCountedSection PrimaryCodeSection;
            public required WasmExternallyCountedSection AuxiliaryFunctionEntries;
            public required WasmExternallyCountedSection AuxiliaryCode;
            public required WasmExternallyCountedSection AuxiliaryExportSection;
            public WasmNameSection? AuxiliaryNameSection;
            public required WasmDataSection AuxiliaryDataSection;
            public required ulong CodeBoundary;

            public void Dispose()
            {
                PrimaryFunctionSection.ContentReadStream.Dispose();
                PrimaryCodeSection.ContentReadStream.Dispose();
                AuxiliaryFunctionEntries.ContentReadStream.Dispose();
                AuxiliaryCode.ContentReadStream.Dispose();
                AuxiliaryExportSection.ContentReadStream.Dispose();
            }
        }

        /// <summary>
        /// Splits the Code and Function sections into primary and auxiliary partitions based
        /// on the indices calculated in <see cref="PrepareAuxiliaryPartition"/>. It is expected
        /// that relocations have been resolved before calling this method.
        /// </summary>
        private AuxiliaryPartition PreparePartitionedSections(WebcilSection[] webcilSections)
        {
            int functionImports = _wasmSymbolManager.GetImportCount(WasmIndexSpace.Function);
            int functionCount = _wasmSymbolManager.GetDefinitionCount(WasmIndexSpace.Function);
            int primaryFunctionCount = _firstAuxiliaryFunctionIndex - functionImports;

            long auxiliaryModuleMetadataSectionRva = ResolveSymbolRVA(webcilSections,
                _definedSymbols[GetMangledName(_nodeFactory.AuxiliaryModuleMetadata)]);

            // Defer the parts of the RuntimeFunctions table and its GC info that only auxiliary methods use.
            (int runtimeFunctionsOffset, int runtimeFunctionsLength) =
                _nodeFactory.RuntimeFunctionsTable.GetWasmAuxiliaryDeferredRange();
            (int gcInfoOffset, int gcInfoLength) = _nodeFactory.RuntimeFunctionsGCInfo.GetWasmAuxiliaryDeferredRange();
            (long runtimeFunctionsRva, IWasmDataSegment runtimeFunctionsSegment) = DeferNodeRange(
                _nodeFactory.RuntimeFunctionsTable,
                runtimeFunctionsOffset,
                runtimeFunctionsLength,
                new Utf8String("auxiliaryRuntimeFunctionsSegment"u8));
            (long gcInfoRva, IWasmDataSegment gcInfoSegment) = DeferNodeRange(
                _nodeFactory.RuntimeFunctionsGCInfo,
                gcInfoOffset,
                gcInfoLength,
                new Utf8String("auxiliaryGCInfoSegment"u8));

            // Create parallel arrays of auxiliary data segments and their corresponding destination RVAs
            List<IWasmDataSegment> auxiliaryDataSegments = [runtimeFunctionsSegment, gcInfoSegment];
            List<long> destinationRvas = [runtimeFunctionsRva, gcInfoRva];
            IEnumerable<AuxiliaryWebcilSection> auxiliaryWebcilSections =
                webcilSections.OfType<AuxiliaryWebcilSection>();
            foreach (AuxiliaryWebcilSection auxiliaryWebcilSection in auxiliaryWebcilSections)
            {
                auxiliaryDataSegments.Add(auxiliaryWebcilSection.GetAuxiliaryDataSegment());
                destinationRvas.Add(auxiliaryWebcilSection.Header.VirtualAddress);
            }
            WasmDataSection auxiliaryDataSection = new(
                auxiliaryDataSegments,
                new Utf8String("data"));

            WasmExternallyCountedSection codeSection = GetOrCreateSection<WasmExternallyCountedSection>(
                ObjectNodeSection.WasmCodeSection, out _);
            (Stream primaryCodeStream, Stream auxiliaryCodeStream) = PartitionCodeSection(
                codeSection,
                primaryFunctionCount,
                out uint auxiliaryCodeSectionOffset);

            WasmFunctionSection functionSection = GetOrCreateSection<WasmFunctionSection>(
                WasmObjectNodeSection.FunctionSection, out _);
            (Stream primaryFunctionSectionData, Stream auxiliaryFunctionSectionData) = PartitionFunctionSection(primaryFunctionCount, functionSection);

            WasmExternallyCountedSection primaryFunctionSection = new(
                WasmSectionType.Function,
                primaryFunctionSectionData,
                functionSection.SectionName,
                functionSection.SectionIndex);
            primaryFunctionSection.SetEntryCount(primaryFunctionCount);
            WasmExternallyCountedSection primaryCodeSection = new(
                WasmSectionType.Code,
                primaryCodeStream,
                codeSection.SectionName,
                codeSection.SectionIndex);
            primaryCodeSection.SetEntryCount(primaryFunctionCount);

            // Write the ActivateModule method into the auxiliary code section
            uint activationStatusRva = (uint)(auxiliaryModuleMetadataSectionRva
                + AuxiliaryModuleMetadataNode.GetActivationStatusOffset(0));
            uint entryPointsActivationStatusRva = (uint)(auxiliaryModuleMetadataSectionRva
                + AuxiliaryModuleMetadataNode.GetEntryPointsActivationStatusOffset());
            WriteFunctionBody(auxiliaryCodeStream,
                CreateActivateModuleBody(
                    activationStatusRva,
                    auxiliaryDataSegments,
                    destinationRvas,
                    entryPointsActivationStatusRva));
            // Write the signature for ActivateModule to the Function section
            int activateModuleSignature = RegisterSignature(RtlRestoreContextTagSignature);
            WriteUnsigned(auxiliaryFunctionSectionData, activateModuleSignature);

            // Create the auxiliary sections
            WasmExternallyCountedSection auxiliaryFunctionSection = new(
                WasmSectionType.Function,
                auxiliaryFunctionSectionData,
                functionSection.SectionName,
                functionSection.SectionIndex);
            auxiliaryFunctionSection.SetEntryCount(functionCount - primaryFunctionCount + 1 /* ActivateModule() */);
            WasmExternallyCountedSection auxiliaryCodeSection = new(
                WasmSectionType.Code,
                auxiliaryCodeStream,
                codeSection.SectionName,
                codeSection.SectionIndex);
            auxiliaryCodeSection.SetEntryCount(functionCount - primaryFunctionCount + 1 /* ActivateModule() */);

            // Both modules use the same function imports, and ActivateModule is the last definition.
            _activationFunctionIndex = functionImports + auxiliaryCodeSection.EntryCount - 1;
            MemoryStream auxiliaryExports = new();
            WriteExport(auxiliaryExports, ActivateModuleExportName, WasmExportKind.Function, _activationFunctionIndex);
            WasmExternallyCountedSection auxiliaryExportSection = new(WasmSectionType.Export, auxiliaryExports, default, sectionIndex: -1);
            auxiliaryExportSection.SetEntryCount(1);

            WasmNameSection? auxiliaryNameSection = _emitNameSection
                ? new WasmNameSection(GetPartitionedFunctionNames(auxiliary: true))
                : null;

            return new AuxiliaryPartition
            {
                PrimaryFunctionSection = primaryFunctionSection,
                PrimaryCodeSection = primaryCodeSection,
                AuxiliaryFunctionEntries = auxiliaryFunctionSection,
                AuxiliaryCode = auxiliaryCodeSection,
                AuxiliaryExportSection = auxiliaryExportSection,
                AuxiliaryNameSection = auxiliaryNameSection,
                AuxiliaryDataSection = auxiliaryDataSection,
                CodeBoundary = (ulong)auxiliaryCodeSectionOffset,
            };
        }

        private static (Stream PrimaryFunctionSection, Stream AuxiliaryFunctionSection) PartitionFunctionSection
            (int primaryFunctionCount, WasmFunctionSection functionSection)
        {
            var functionSectionStream = functionSection.ContentReadStream;
            functionSectionStream.Position = 0;
            // Parse the Function section to find the boundary between primary and auxiliary functions
            for (int i = 0; i < primaryFunctionCount; i++)
                DwarfHelper.ReadULEB128(functionSectionStream, out _);
            int functionBoundary = (int)functionSectionStream.Position;

            // Create WASM section structures for the primary Function and Code sections
            MemoryStream primaryFunctionSectionData = new(new byte[functionBoundary]);
            CopyStream(functionSectionStream, primaryFunctionSectionData, sourceOffset: 0, functionBoundary);
            // The auxiliary function section must be resizable to add the ActivateModule() signature later.
            MemoryStream auxiliaryFunctionSectionData = new((int)(functionSectionStream.Length - functionBoundary));
            CopyStream(functionSectionStream, auxiliaryFunctionSectionData, sourceOffset: functionBoundary, auxiliaryFunctionSectionData.Capacity);
            return (primaryFunctionSectionData, auxiliaryFunctionSectionData);
        }

        private (Stream PrimaryCodeSection, Stream AuxiliaryCodeSection) PartitionCodeSection(
                WasmExternallyCountedSection codeSection,
                int primaryFunctionCount,
                out uint auxiliaryCodeSectionOffset)
        {
            Stream resolvedCode = codeSection.ContentReadStream;
            resolvedCode.Position = 0;

            List<CodeBlob> codeBlobs = ParseCodeBlobs(resolvedCode);
            auxiliaryCodeSectionOffset = codeBlobs[primaryFunctionCount].EntryStart;

            if (_outputInfoBuilder is not null && _codeOffsetMap.Count == 0)
            {
                // Relocation-free code still needs entry boundaries to split the perf map.
                _codeOffsetMap.Add(0, 0);
                foreach (CodeBlob blob in codeBlobs)
                    _codeOffsetMap.Add(blob.End, blob.End);
            }

            MemoryStream primaryCodeSectionData = new(new byte[auxiliaryCodeSectionOffset]);
            CopyStream(resolvedCode, primaryCodeSectionData, sourceOffset: 0, auxiliaryCodeSectionOffset);
            // The auxiliary stream needs to be resizable to add the ActivateModule() method body later.
            MemoryStream auxiliaryCodeSectionData = new(capacity: (int)(resolvedCode.Length - auxiliaryCodeSectionOffset));
            CopyStream(resolvedCode, auxiliaryCodeSectionData, sourceOffset: auxiliaryCodeSectionOffset, resolvedCode.Length - auxiliaryCodeSectionOffset);

            return (primaryCodeSectionData, auxiliaryCodeSectionData);
        }

        /// <summary>
        /// Moves <paramref name="length"/> bytes at <paramref name="offset"/> within <paramref name="node"/>'s
        /// resolved data into an auxiliary data segment, and zeroes them in the primary module.
        /// </summary>
        /// <returns>The RVA the auxiliary module copies the segment to on activation, and the segment.</returns>
        private (long RvaDestination, IWasmDataSegment DataSegment) DeferNodeRange(
            ISymbolNode node, int offset, int length, Utf8String segmentName)
        {
            SymbolDefinition definition = _definedSymbols[GetMangledName(node)];
            if (_sections[definition.SectionIndex] is not WebcilSection section)
                throw new InvalidDataException($"Deferred auxiliary data of {node} must be in a WebCIL section.");

            long start = definition.Value + offset;
            Stream content = section.ContentReadStream;
            Debug.Assert(content.CanWrite, "The section's content stream is assumed to be" +
                                           " writable after relocation resolution");
            if (offset < 0 || length < 0 || start + length > content.Length)
                throw new InvalidDataException($"The deferred auxiliary range of {node} is outside its WebCIL section.");

            byte[] deferredData = new byte[length];
            content.Position = start;
            content.ReadExactly(deferredData);
            content.Position = start;
            content.Write(new byte[length]);
            return (checked((int)(section.Header.VirtualAddress + start)),
                    new WasmByteArrayDataSegment(deferredData, segmentName, fileAlignment: 1));
        }

        // Returns the byte offset in the auxiliary file of the first Code section entry's size prefix,
        // after the section header and function count. This is the base offset for the auxiliary perf map.
        private ulong EmitAuxiliaryModule(Stream primaryOutput, AuxiliaryPartition partition)
        {
            if (primaryOutput is not FileStream primaryFile)
                throw new InvalidOperationException("Auxiliary WebAssembly modules require a file output stream.");

            int[] tableFunctions = GetTableSlotFunctionIndices();
            string auxiliaryPath = GetAuxiliaryModulePath(primaryFile.Name);
            using FileStream auxiliaryOutput = new FileStream(auxiliaryPath, FileMode.Create);

            EmitWasmHeader(auxiliaryOutput);
            // Type and Import sections are exact duplicates of the primary module's sections.
            _sections.GetSection<WasmExternallyCountedSection>(ObjectNodeSection.WasmTypeSection.Name)
                .EmitToStream(auxiliaryOutput);
            _sections.GetSection<WasmImportSection>(WasmObjectNodeSection.ImportSection.Name)
                .EmitToStream(auxiliaryOutput);

            partition.AuxiliaryFunctionEntries.EmitToStream(auxiliaryOutput);
            partition.AuxiliaryExportSection.EmitToStream(auxiliaryOutput);

            WriteRawSection(auxiliaryOutput, WasmSectionType.Element, content =>
            {
                WriteUnsigned(content, 1);
                WritePassiveElementSegment(content, tableFunctions, _auxiliarySlotStart, _auxiliarySlotCount);
            });
            WriteRawSection(auxiliaryOutput, WasmSectionType.DataCount,
                content => WriteUnsigned(content, partition.AuxiliaryDataSection.SegmentCount));

            ulong codeContentFileOffset = GetSectionContentFileOffset(auxiliaryOutput, partition.AuxiliaryCode);
            partition.AuxiliaryCode.EmitToStream(auxiliaryOutput);
            partition.AuxiliaryDataSection.EmitToStream(auxiliaryOutput);
            partition.AuxiliaryNameSection?.EmitToStream(auxiliaryOutput);

            Span<byte> auxiliaryBuildId = stackalloc byte[SHA256.HashSizeInBytes];
            ComputeModuleHash(auxiliaryOutput, auxiliaryBuildId);
            EmitProducersSection(auxiliaryOutput);
            EmitBuildIdSection(auxiliaryOutput, auxiliaryBuildId);
            return codeContentFileOffset;
        }

        /// <summary>
        /// Rejects direct references that would cross a module boundary: direct calls between primary and
        /// auxiliary functions, and auxiliary references to globals the auxiliary module does not import.
        /// </summary>
        [Conditional("DEBUG")]
        private void ValidateAuxiliaryReferences(List<CodeBlob> blobs, List<SymbolicRelocation> relocations, int functionImports)
        {
            List<SymbolicRelocation> sorted = new(relocations);
            sorted.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            int ordinal = 0;
            foreach (SymbolicRelocation relocation in sorted)
            {
                while (ordinal < blobs.Count && relocation.Offset >= blobs[ordinal].End)
                    ordinal++;
                if (ordinal >= blobs.Count)
                    break;

                bool callerIsAuxiliary = IsAuxiliaryFunctionIndex(functionImports + ordinal);
                switch (relocation.Type)
                {
                    case RelocType.WASM_FUNCTION_INDEX_LEB:
                        WasmSymbol target = _wasmSymbolManager.GetSymbol(relocation.SymbolName);
                        if (IsAuxiliaryFunctionIndex(target.Index) != callerIsAuxiliary)
                            throw new InvalidDataException($"Direct WebAssembly call to '{target.Name}' crosses an auxiliary module boundary.");
                        break;
                    case RelocType.WASM_GLOBAL_INDEX_LEB:
                        if (callerIsAuxiliary && !_wasmSymbolManager.GetSymbol(relocation.SymbolName).IsImport)
                            throw new InvalidDataException($"Auxiliary WebAssembly function references the primary module global '{relocation.SymbolName}'.");
                        break;
                }
            }
        }

        /// <summary>
        /// Creates the body of <c>ActivateModule</c>: on the first call, copies the passive data segments into the
        /// image's zero-filled table ranges, copies the passive element segment into the module's reserved function-table
        /// range, and then sets the module's <c>ActivationStatus</c> in the primary image.
        /// The status is published last so the runtime never observes it before the tables and slots are installed.
        /// </summary>
        private WasmFunctionBody CreateActivateModuleBody(uint activationStatusRva,
           List<IWasmDataSegment> auxiliaryDataSegments,
           List<long> destinationRvas,
           uint entryPointsActivationFlagRva)
        {
            List<WasmExpr> instructions = [];

            // Activate only while the module's status is zero.
            instructions.AddRange(
            [
                Global.Get(ImageBaseGlobalIndex),
                I32.Load((ulong)activationStatusRva),
                I32.Eqz,
                Block.If(WasmBlockType.Empty),
            ]);
            {
                for (int i = 0; i < auxiliaryDataSegments.Count; i++)
                {
                    instructions.AddRange(
                    [
                        Global.Get(ImageBaseGlobalIndex),
                        I32.Const(destinationRvas[i]),
                        I32.Add,
                        I32.Const(0),
                        I32.Const(auxiliaryDataSegments[i].ContentSize),
                        Memory.Init(i),
                    ]);
                }

                // Install the auxiliary function references at table base + their reserved slot range.
                instructions.AddRange(
                [
                    Global.Get(TableBaseGlobalIndex),
                    I32.Const(_auxiliarySlotStart),
                    I32.Add,
                    I32.Const(0),
                    I32.Const(_auxiliarySlotCount),
                    Table.Init(0),
                ]);

                // Publish active only after all primary-image data and table slots are installed.
                instructions.AddRange(
                [
                    Global.Get(ImageBaseGlobalIndex),
                    I32.Const(1),
                    I32.Store((ulong)activationStatusRva),
                ]);

                instructions.AddRange(
                [
                    Global.Get(ImageBaseGlobalIndex),
                    I32.Const(1),
                    I32.Store((ulong)entryPointsActivationFlagRva),
                ]);

                instructions.Add(Block.End);
            }

            return new WasmFunctionBody(RtlRestoreContextTagSignature, instructions.ToArray());
        }

        internal static string GetAuxiliaryModulePath(string primaryModulePath) =>
            Path.Combine(Path.GetDirectoryName(primaryModulePath)!,
                AuxiliaryModuleMetadataNode.GetAuxiliaryModuleFileName(primaryModulePath, 0));

        public static string GetAuxiliarySymbolMapPath(string primaryModulePath) =>
            Path.ChangeExtension(GetAuxiliaryModulePath(primaryModulePath), ".symbols");

        private IEnumerable<WasmSymbol> GetPartitionedFunctionNames(bool auxiliary, bool includeSharedImports = false)
        {
            foreach (WasmSymbol symbol in _wasmSymbolManager.GetDefinitions(WasmIndexSpace.Function))
                if (IsAuxiliaryFunctionIndex(symbol.Index) == auxiliary || (includeSharedImports && symbol.IsImport))
                    yield return symbol with { Index = GetPartitionedFunctionIndex(symbol.Index) };

            if (auxiliary)
                yield return new WasmSymbol(new Utf8String(ActivateModuleExportName), WasmIndexSpace.Function, _activationFunctionIndex, IsImport: false, HasExplicitName: false);
        }

        private void WritePassiveElementSegment(Stream stream, int[] tableFunctions, int start, int count)
        {
            stream.WriteByte(1); // passive, elemkind
            stream.WriteByte(0); // funcref
            WriteUnsigned(stream, count);
            for (int slot = start; slot < start + count; slot++)
                WriteUnsigned(stream, GetPartitionedFunctionIndex(tableFunctions[slot]));
        }

        private static void WriteFunctionBody(Stream stream, WasmFunctionBody body)
        {
            byte[] bytes = new byte[body.EncodeSize()];
            body.Encode(bytes);
            stream.Write(bytes);
        }

        private static void WriteExport(Stream stream, string name, WasmExportKind kind, int index)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(name);
            WriteUnsigned(stream, bytes.Length);
            stream.Write(bytes);
            stream.WriteByte((byte)kind);
            WriteUnsigned(stream, index);
        }

        private static void WriteRawSection(Stream output, WasmSectionType type, Action<MemoryStream> emit)
        {
            using MemoryStream content = new();
            emit(content);
            output.WriteByte((byte)type);
            WriteUnsigned(output, checked((int)content.Length));
            content.Position = 0;
            content.CopyTo(output);
        }

        private static void WriteUnsigned(Stream stream, int value)
        {
            Span<byte> bytes = stackalloc byte[10];
            int length = DwarfHelper.WriteULEB128(bytes, checked((ulong)value));
            stream.Write(bytes.Slice(0, length));
        }
    }
}
