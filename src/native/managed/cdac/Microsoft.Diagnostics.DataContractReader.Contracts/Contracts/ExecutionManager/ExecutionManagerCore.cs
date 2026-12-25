// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Diagnostics.DataContractReader.ExecutionManagerHelpers;
using Microsoft.Diagnostics.DataContractReader.Data;

namespace Microsoft.Diagnostics.DataContractReader.Contracts;

internal sealed partial class ExecutionManagerCore<T> : IExecutionManager
    where T : INibbleMap
{
    internal readonly Target _target;

    // maps CodeBlockHandle.Address (which is the CodeHeaderAddress) to the CodeBlock
    private readonly Dictionary<TargetPointer, CodeBlock> _codeInfos = new();
    private readonly Dictionary<TargetCodePointer, RangeSection> _rangeSections = new();
    private readonly TargetPointer _topRangeSectionMapAddress;
    private readonly ExecutionManagerHelpers.RangeSectionMap _rangeSectionMapLookup;
    private readonly EEJitManager _eeJitManager;
    private readonly ReadyToRunJitManager _r2rJitManager;
    private readonly InterpreterJitManager _interpreterJitManager;
    private readonly CachedValue<TargetPointer> _thePreStub;
    private readonly TargetPointer _virtualIPRangeListAddress;
    private WasmFunctionTableIndexLookup? _wasmFunctionTableIndexLookup;

    // Mirrors PortableEntryPoint::kPrefersInterpreterEntryPoint in src/coreclr/vm/precode_portable.hpp.
    private const int PortableEntryPointPrefersInterpreterEntryPoint = 0x4;

    // Mirrors INTERPRETER_CODE_POISON in src/coreclr/vm/method.hpp.
    private const ulong InterpreterCodePoison = 1;

    public ExecutionManagerCore(Target target, TargetPointer topRangeSectionMapAddress)
    {
        _target = target;
        _topRangeSectionMapAddress = topRangeSectionMapAddress;
        _rangeSectionMapLookup = ExecutionManagerHelpers.RangeSectionMap.Create(_target);
        INibbleMap nibbleMap = T.Create(_target);
        _eeJitManager = new EEJitManager(_target, nibbleMap);
        _r2rJitManager = new ReadyToRunJitManager(_target);
        _interpreterJitManager = new InterpreterJitManager(_target, nibbleMap);
        _thePreStub = new(() => target.TryReadGlobalPointer(Constants.Globals.ThePreStub, out TargetPointer? thePreStubPtr)
            ? target.ReadPointer(thePreStubPtr.Value)
            : TargetPointer.Null);
        _virtualIPRangeListAddress = _target.TryReadGlobalPointer(Constants.Globals.VirtualIPRangeList, out TargetPointer? virtualIPRangeListAddress)
            ? virtualIPRangeListAddress.Value
            : TargetPointer.Null;
    }

    public void Flush(FlushScope scope)
    {
        _thePreStub.Clear();
        _codeInfos.Clear();
        _rangeSections.Clear();
    }

    // Note, because of RelativeOffset, this code info is per code pointer, not per method
    private sealed class CodeBlock
    {
        public TargetPointer StartAddress { get; }
        public TargetPointer MethodDescAddress { get; }
        public TargetPointer JitManagerAddress { get; }
        public TargetNUInt RelativeOffset { get; }
        public RangeSection RangeSection { get; }
        public CodeBlock(TargetPointer startAddress, TargetPointer methodDesc, TargetNUInt relativeOffset, RangeSection rangeSection)
        {
            StartAddress = startAddress;
            MethodDescAddress = methodDesc;
            RelativeOffset = relativeOffset;
            JitManagerAddress = rangeSection.Data!.JitManager;
            RangeSection = rangeSection;
        }

        public bool Valid => JitManagerAddress != TargetPointer.Null;
    }

    [Flags]
    private enum RangeSectionFlags : int
    {
        CodeHeap = 0x02,
        RangeList = 0x04,
        Interpreter = 0x08,
        VirtualIP = 0x10,
    }

    // Mirrors the native CodeHeap::CodeHeapType enum in codeman.h.
    // Used to interpret the raw byte stored in the target process.
    private enum CodeHeapType : byte
    {
        LoaderCodeHeap  = 0,
        HostCodeHeap    = 1,
        UnknownCodeHeap = 0xff,
    }

    private enum ExceptionClauseFlags_1 : uint
    {
        Filter = 0x1,
        Finally = 0x2,
        Fault = 0x4,
        R2RTypeImport = 0x40,
        CachedClass = 0x10000000,
    }

    // Mirrors StubCodeBlockKind in codeman.h
    private enum StubKind : int
    {
        Unknown = 0,
        JumpStub = 1,
        DynamicHelper = 2,
        StubPrecode = 3,
        FixupPrecode = 4,
        VSDDispatchStub = 5,
        VSDResolveStub = 6,
        VSDLookupStub = 7,
        VSDVTableStub = 8,
        CallCountingStub = 9,
        WrapperStub = 10,
        ShuffleThunk = 11,
    }

    private abstract class JitManager
    {
        public Target Target { get; }

        protected JitManager(Target target)
        {
            Target = target;
        }

        public abstract bool GetMethodInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress, [NotNullWhen(true)] out CodeBlock? info);
        public abstract void GetMethodRegionInfo(
            RangeSection rangeSection,
            TargetCodePointer jittedCodeAddress,
            out uint hotSize,
            out TargetPointer coldStart,
            out uint coldSize);
        public abstract TargetPointer GetUnwindInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress);
        public abstract TargetPointer GetDebugInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress, out bool hasFlagByte);
        public abstract void GetGCInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress, out TargetPointer gcInfo, out uint gcVersion);
        public abstract void GetExceptionClauses(RangeSection rangeSection, CodeBlockHandle codeInfoHandle, out TargetPointer startAddr, out TargetPointer endAddr);
        public abstract CodeKind GetCodeKind(RangeSection rangeSection, TargetCodePointer jittedCodeAddress);
    }

    private sealed class RangeSection
    {
        public readonly Data.RangeSection? Data;

        public RangeSection()
        {
            Data = default;
        }
        public RangeSection(Data.RangeSection rangeSection)
        {
            Data = rangeSection;
        }

        private bool HasFlags(RangeSectionFlags mask) => (Data!.Flags & (int)mask) != 0;
        internal bool IsRangeList => HasFlags(RangeSectionFlags.RangeList);
        internal bool IsCodeHeap => HasFlags(RangeSectionFlags.CodeHeap);
        internal bool IsInterpreter => HasFlags(RangeSectionFlags.Interpreter);
        internal bool IsVirtualIP => HasFlags(RangeSectionFlags.VirtualIP);

        internal bool HasR2RModule => Data!.R2RModule != TargetPointer.Null;

        internal static bool IsStubCodeBlock(Target target, TargetPointer codeHeaderIndirect)
        {
            byte stubCodeBlockLast = target.ReadGlobal<byte>(Constants.Globals.StubCodeBlockLast);
            return codeHeaderIndirect.Value <= stubCodeBlockLast;
        }

        internal static RangeSection Find(
            Target target,
            TargetPointer topRangeSectionMapAddress,
            ExecutionManagerHelpers.RangeSectionMap rangeSectionLookup,
            TargetPointer virtualIPRangeListAddress,
            TargetCodePointer jittedCodeAddress)
        {
            if (IsVirtualIPAddress(target, jittedCodeAddress))
                return FindVirtualIPRangeSection(target, virtualIPRangeListAddress, jittedCodeAddress);

            Data.RangeSectionMap topRangeSectionMap = target.ProcessedData.GetOrAdd<Data.RangeSectionMap>(topRangeSectionMapAddress);
            TargetPointer rangeSectionFragmentPtr = rangeSectionLookup.FindFragment(target, topRangeSectionMap, jittedCodeAddress);
            // The lowest level of the range section map covers a large address space which may contain multiple small fragments.
            // Iterate over them to find the one that contains the jitted code address.
            while (rangeSectionFragmentPtr != TargetPointer.Null)
            {
                Data.RangeSectionFragment curFragment = target.ProcessedData.GetOrAdd<Data.RangeSectionFragment>(rangeSectionFragmentPtr);
                if (curFragment.Contains(jittedCodeAddress))
                {
                    break;
                }
                rangeSectionFragmentPtr = curFragment.Next;
            }
            if (rangeSectionFragmentPtr == TargetPointer.Null)
            {
                return new RangeSection();
            }
            Data.RangeSectionFragment fragment = target.ProcessedData.GetOrAdd<Data.RangeSectionFragment>(rangeSectionFragmentPtr);
            Data.RangeSection rangeSection = target.ProcessedData.GetOrAdd<Data.RangeSection>(fragment.RangeSection);
            if (rangeSection.NextForDelete != TargetPointer.Null)
            {
                return new RangeSection();
            }
            return new RangeSection(rangeSection);
        }

        private static RangeSection FindVirtualIPRangeSection(
            Target target,
            TargetPointer virtualIPRangeListAddress,
            TargetCodePointer virtualIP)
        {
            // Reader resource budget, not a limit imposed by native range registration.
            const int MaxVirtualIPRangeNodes = 65_536;

            if (virtualIPRangeListAddress == TargetPointer.Null)
                return new RangeSection();

            try
            {
                TargetPointer current = target.ReadPointer(virtualIPRangeListAddress);
                HashSet<TargetPointer> visited = new();
                Data.RangeSection? matchingRange = null;
                while (current != TargetPointer.Null)
                {
                    if (visited.Count == MaxVirtualIPRangeNodes || !visited.Add(current))
                        return new RangeSection();

                    Data.VirtualIPRangeSection node = target.ProcessedData.GetOrAdd<Data.VirtualIPRangeSection>(current);
                    Data.RangeSection range = target.ProcessedData.GetOrAdd<Data.RangeSection>(node.RangeSection);
                    if (range.RangeBegin >= range.RangeEndOpen
                        || range.R2RModule == TargetPointer.Null
                        || range.JitManager == TargetPointer.Null
                        || range.NextForDelete != TargetPointer.Null
                        || (range.Flags & (int)RangeSectionFlags.VirtualIP) == 0)
                    {
                        return new RangeSection();
                    }

                    if (range.RangeBegin <= virtualIP.Value && virtualIP.Value < range.RangeEndOpen)
                    {
                        if (matchingRange is not null)
                            return new RangeSection();

                        // Registration publishes the node before setting MinVirtualIP. Only
                        // the candidate module must be initialized for this lookup to succeed.
                        Data.Module module = target.ProcessedData.GetOrAdd<Data.Module>(range.R2RModule);
                        if (module.ReadyToRunInfo == TargetPointer.Null)
                            return new RangeSection();

                        Data.ReadyToRunInfo r2rInfo = target.ProcessedData.GetOrAdd<Data.ReadyToRunInfo>(module.ReadyToRunInfo);
                        if (r2rInfo.MinVirtualIP is not TargetPointer minVirtualIP
                            || minVirtualIP != range.RangeBegin
                            || r2rInfo.LoadedImageBase == TargetPointer.Null)
                        {
                            return new RangeSection();
                        }

                        matchingRange = range;
                    }

                    current = node.Next;
                }

                return matchingRange is null ? new RangeSection() : new RangeSection(matchingRange);
            }
            catch (VirtualReadException)
            {
                return new RangeSection();
            }
        }

        private static bool IsVirtualIPAddress(Target target, TargetCodePointer codeAddress)
        {
            if (target.Contracts.RuntimeInfo.GetTargetArchitecture() != RuntimeInfoArchitecture.Wasm)
                return false;

            ulong mask = target.PointerSize == sizeof(uint)
                ? 0x80000001u
                : 0x8000000000000001ul;
            return (codeAddress.Value & mask) == mask;
        }
    }

    private RangeSection FindRangeSection(TargetCodePointer ip)
    {
        if (_rangeSections.TryGetValue(ip, out RangeSection? range))
            return range;

        range = RangeSection.Find(_target, _topRangeSectionMapAddress, _rangeSectionMapLookup, _virtualIPRangeListAddress, ip);
        // Virtual-IP lookup also returns an empty range for unreadable memory. Allow those lookups to retry.
        if (range.Data is not null)
            _rangeSections.Add(ip, range);

        return range;
    }

    private JitManager? GetJitManager(RangeSection rangeSection)
    {
        if (rangeSection.IsInterpreter)
        {
            return _interpreterJitManager;
        }
        else if (rangeSection.Data!.R2RModule != TargetPointer.Null)
        {
            return _r2rJitManager;
        }
        else if (rangeSection.IsCodeHeap)
        {
            return _eeJitManager;
        }
        else
        {
            return null;
        }
    }

    private CodeBlock? GetCodeBlock(TargetCodePointer jittedCodeAddress)
    {
        RangeSection range = FindRangeSection(jittedCodeAddress);
        if (range.Data == null)
        {
            return null;
        }
        JitManager? jitManager = GetJitManager(range);
        if (jitManager?.GetMethodInfo(range, jittedCodeAddress, out CodeBlock? info) == true)
        {
            return info;
        }
        else
        {
            return null;
        }
    }
    CodeBlockHandle? IExecutionManager.GetCodeBlockHandle(TargetCodePointer ip)
    {
        TargetPointer key = ip.AsTargetPointer; // FIXME: thumb bit. It's harmless (we potentialy have 2 cache entries per IP), but we should fix it
        if (_codeInfos.ContainsKey(key))
        {
            return new CodeBlockHandle(key);
        }
        CodeBlock? info = GetCodeBlock(ip);
        if (info == null || !info.Valid)
        {
            return null;
        }
        _codeInfos.TryAdd(key, info);
        return new CodeBlockHandle(key);
    }

    TargetPointer IExecutionManager.GetMethodDesc(CodeBlockHandle codeInfoHandle)
    {
        if (!_codeInfos.TryGetValue(codeInfoHandle.Address, out CodeBlock? info))
            throw new InvalidOperationException($"{nameof(CodeBlock)} not found for {codeInfoHandle.Address}");

        return info.MethodDescAddress;
    }

    TargetPointer IExecutionManager.GetStartAddress(CodeBlockHandle codeInfoHandle)
    {
        if (!_codeInfos.TryGetValue(codeInfoHandle.Address, out CodeBlock? info))
            throw new InvalidOperationException($"{nameof(CodeBlock)} not found for {codeInfoHandle.Address}");

        return info.StartAddress;
    }

    TargetPointer IExecutionManager.GetFuncletStartAddress(CodeBlockHandle codeInfoHandle)
    {
        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            throw new InvalidOperationException("Unable to get runtime function address");

        JitManager? jitManager = GetJitManager(range);
        if (jitManager is InterpreterJitManager)
            return GetInterpreterFuncletStartAddress(codeInfoHandle);

        TargetPointer runtimeFunctionPtr = jitManager?.GetUnwindInfo(range, codeInfoHandle.Address.Value) ?? TargetPointer.Null;

        if (runtimeFunctionPtr == TargetPointer.Null)
            throw new InvalidOperationException("Unable to get runtime function address");

        // TODO(cdac): EXCEPTION_DATA_SUPPORTS_FUNCTION_FRAGMENTS, implement iterating over fragments until finding
        // non-fragment RuntimeFunction

        uint beginAddress = range.IsVirtualIP
            ? _target.ProcessedData.GetOrAdd<Data.WasmRuntimeFunction>(runtimeFunctionPtr).BeginAddress
            : _target.ProcessedData.GetOrAdd<Data.RuntimeFunction>(runtimeFunctionPtr).BeginAddress;
        return CodePointerUtils.AddressFromCodePointer(
            new TargetCodePointer(range.Data.RangeBegin + beginAddress), _target);
    }

    void IExecutionManager.GetMethodRegionInfo(CodeBlockHandle codeInfoHandle, out uint hotSize, out TargetPointer coldStart, out uint coldSize)
    {
        hotSize = 0;
        coldStart = TargetPointer.Null;
        coldSize = 0;

        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            throw new InvalidOperationException("Unable to get runtime function address");

        JitManager? jitManager = GetJitManager(range);

        jitManager?.GetMethodRegionInfo(range, codeInfoHandle.Address.Value, out hotSize, out coldStart, out coldSize);
    }

    TargetPointer IExecutionManager.NonVirtualEntry2MethodDesc(TargetCodePointer entrypoint)
    {
        if (_target.Contracts.FeatureFlags.IsEnabled(RuntimeFeature.PortableEntrypoints))
        {
            Data.PortableEntryPoint portableEntryPoint = _target.ProcessedData.GetOrAdd<Data.PortableEntryPoint>(entrypoint.AsTargetPointer);
            return portableEntryPoint.MethodDesc;
        }
        RangeSection range = FindRangeSection(entrypoint);
        if (range.Data == null)
            return TargetPointer.Null;
        if (range.IsRangeList)
        {
            // An address may fall within a precode RangeSection without actually being a
            // valid precode (e.g., a MethodDesc address that shares the same memory range).
            // GetMethodDescFromStubAddress throws InvalidOperationException when the bytes
            // at the address don't match any known precode type. The DAC's C++ implementation
            // returns NULL in this case, so we match that behavior by returning TargetPointer.Null.
            IPrecodeStubs precodeStubs = _target.Contracts.PrecodeStubs;
            try
            {
                return precodeStubs.GetMethodDescFromStubAddress(entrypoint);
            }
            catch (InvalidOperationException)
            {
                return TargetPointer.Null;
            }
        }
        else
        {
            JitManager? jitManager = GetJitManager(range);
            if (jitManager?.GetMethodInfo(range, entrypoint, out CodeBlock? info) == true && info != null)
            {
                return info.MethodDescAddress;
            }
        }
        return TargetPointer.Null;
    }

    TargetCodePointer IExecutionManager.GetDiagnosticCodeStartFromEntryPoint(TargetCodePointer entryPoint)
    {
        if (entryPoint == TargetCodePointer.Null)
            return entryPoint;

        if (!_target.Contracts.FeatureFlags.IsEnabled(RuntimeFeature.PortableEntrypoints))
            return _target.Contracts.PrecodeStubs.GetInterpreterCodeFromInterpreterPrecodeIfPresent(entryPoint);

        try
        {
            return GetDiagnosticCodeStartFromPortableEntryPoint(entryPoint);
        }
        catch (VirtualReadException)
        {
            return entryPoint;
        }
    }

    // Mirrors the FEATURE_PORTABLE_ENTRYPOINTS paths of GetInterpreterCodeFromEntryPointIfPresent and
    // GetDiagnosticCodeStartFromEntryPoint in src/coreclr/vm/precode.cpp.
    private TargetCodePointer GetDiagnosticCodeStartFromPortableEntryPoint(TargetCodePointer entryPoint)
    {
        // An address in a code range (including a Wasm R2R virtual IP) is already a code start.
        RangeSection range = FindRangeSection(entryPoint);
        if (range.Data != null)
            return entryPoint;

        Data.PortableEntryPoint portableEntryPoint = _target.ProcessedData.GetOrAdd<Data.PortableEntryPoint>(entryPoint.AsTargetPointer);
        if (portableEntryPoint.MethodDesc == TargetPointer.Null)
            return entryPoint;

        Data.MethodDesc methodDesc = _target.ProcessedData.GetOrAdd<Data.MethodDesc>(portableEntryPoint.MethodDesc);
        if (methodDesc.InterpreterCode is TargetPointer interpreterCode
            && interpreterCode != TargetPointer.Null
            && interpreterCode.Value != InterpreterCodePoison)
        {
            return new TargetCodePointer(interpreterCode);
        }

        // Native R2R portable entry points store a Wasm function-table index rather than an address
        // registered with the ExecutionManager. Map it to the corresponding synthetic virtual IP. As in
        // native code, this applies only to the method's own portable entry point, which is currently
        // its temporary entry point.
        if (portableEntryPoint.ActualCode == TargetPointer.Null
            || (portableEntryPoint.Flags & PortableEntryPointPrefersInterpreterEntryPoint) != 0
            || methodDesc.CodeData == TargetPointer.Null
            || _target.ProcessedData.GetOrAdd<Data.MethodDescCodeData>(methodDesc.CodeData).TemporaryEntryPoint != entryPoint)
        {
            return entryPoint;
        }

        _wasmFunctionTableIndexLookup ??= new WasmFunctionTableIndexLookup(_target);
        uint functionTableIndex = (uint)portableEntryPoint.ActualCode.Value;
        return _wasmFunctionTableIndexLookup.TryGetVirtualIPBase(functionTableIndex, out ulong virtualIP)
            ? new TargetCodePointer(virtualIP)
            : entryPoint;
    }

    bool IExecutionManager.IsFunclet(CodeBlockHandle codeInfoHandle)
    {
        TargetPointer startAddress = ((IExecutionManager)this).GetStartAddress(codeInfoHandle);
        return startAddress != ((IExecutionManager)this).GetFuncletStartAddress(codeInfoHandle);
    }

    // Mirrors InterpreterJitManager::GetFuncletStartAddress (codeman.cpp): interpreted funclets are not separate
    // code regions, so the funclet containing an IP is the handler (or filter) range of the EH clause it falls in.
    private TargetPointer GetInterpreterFuncletStartAddress(CodeBlockHandle codeInfoHandle)
    {
        IExecutionManager eman = this;
        TargetPointer methodStart = eman.GetStartAddress(codeInfoHandle);
        ulong relOffset = eman.GetRelativeOffset(codeInfoHandle).Value;
        foreach (ExceptionClauseInfo clause in eman.GetExceptionClauses(codeInfoHandle))
        {
            if (clause.HandlerStartPC <= relOffset && relOffset < clause.HandlerEndPC)
                return methodStart + clause.HandlerStartPC;

            // A filter funclet is stored right before its handler funclet (ECMA-335).
            if (clause.FilterOffset is uint filterOffset && filterOffset <= relOffset && relOffset < clause.HandlerStartPC)
                return methodStart + filterOffset;
        }

        return methodStart;
    }

    bool IExecutionManager.IsFilterFunclet(CodeBlockHandle codeInfoHandle)
    {
        if (!_codeInfos.TryGetValue(codeInfoHandle.Address, out CodeBlock? info))
            throw new InvalidOperationException($"{nameof(CodeBlock)} not found for {codeInfoHandle.Address}");

        IExecutionManager eman = this;

        if (!eman.IsFunclet(codeInfoHandle))
            return false;

        TargetPointer funcletStartAddress = eman.GetFuncletStartAddress(codeInfoHandle);
        uint funcletStartOffset = (uint)(funcletStartAddress - info.StartAddress);

        List<ExceptionClauseInfo> clauses = eman.GetExceptionClauses(codeInfoHandle);
        foreach (ExceptionClauseInfo clause in clauses)
        {
            if (clause.ClauseType != ExceptionClauseInfo.ExceptionClauseFlags.Filter
                || clause.FilterOffset is not uint filterOffset)
            {
                continue;
            }

            if (_target.Contracts.RuntimeInfo.GetTargetArchitecture() == RuntimeInfoArchitecture.Wasm)
            {
                TargetCodePointer filterAddress = new(info.StartAddress.Value + filterOffset);
                if (eman.GetCodeBlockHandle(filterAddress) is CodeBlockHandle filterCodeInfoHandle
                    && eman.GetFuncletStartAddress(filterCodeInfoHandle) == funcletStartAddress)
                {
                    return true;
                }
            }
            else if (filterOffset == funcletStartOffset)
            {
                return true;
            }
        }

        return false;
    }

    TargetPointer IExecutionManager.GetUnwindInfo(CodeBlockHandle codeInfoHandle)
    {
        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            return TargetPointer.Null;

        JitManager? jitManager = GetJitManager(range);

        return jitManager?.GetUnwindInfo(range, codeInfoHandle.Address.Value) ?? TargetPointer.Null;
    }

    TargetPointer IExecutionManager.GetUnwindInfoBaseAddress(CodeBlockHandle codeInfoHandle)
    {
        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            throw new InvalidOperationException($"{nameof(RangeSection)} not found for {codeInfoHandle.Address}");

        // Virtual IP ranges are only used for WebAssembly ReadyToRun code. Their unwind data offsets
        // are relative to the ReadyToRun GC-info base rather than to the start of the range.
        if (range.IsVirtualIP)
        {
            Data.Module module = _target.ProcessedData.GetOrAdd<Data.Module>(range.Data.R2RModule);
            Data.ReadyToRunInfo r2rInfo = _target.ProcessedData.GetOrAdd<Data.ReadyToRunInfo>(module.ReadyToRunInfo);
            return r2rInfo.GetWasmGCInfoBase();
        }

        return range.Data.RangeBegin;
    }

    TargetPointer IExecutionManager.GetDebugInfo(CodeBlockHandle codeInfoHandle, out bool hasFlagByte)
    {
        hasFlagByte = false;
        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            return TargetPointer.Null;

        JitManager? jitManager = GetJitManager(range);
        return jitManager?.GetDebugInfo(range, codeInfoHandle.Address.Value, out hasFlagByte) ?? TargetPointer.Null;
    }

    void IExecutionManager.GetGCInfo(CodeBlockHandle codeInfoHandle, out TargetPointer gcInfo, out uint gcVersion)
    {
        gcInfo = TargetPointer.Null;
        gcVersion = 0;

        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            return;

        JitManager? jitManager = GetJitManager(range);
        jitManager?.GetGCInfo(range, codeInfoHandle.Address.Value, out gcInfo, out gcVersion);
    }


    TargetNUInt IExecutionManager.GetRelativeOffset(CodeBlockHandle codeInfoHandle)
    {
        if (!_codeInfos.TryGetValue(codeInfoHandle.Address, out CodeBlock? info))
            throw new InvalidOperationException($"{nameof(CodeBlock)} not found for {codeInfoHandle.Address}");

        return info.RelativeOffset;
    }

    bool IExecutionManager.IsGcSafe(TargetCodePointer instructionPointer)
    {
        IExecutionManager eman = this;
        if (eman.GetCodeBlockHandle(instructionPointer) is not CodeBlockHandle cbh)
            return false; // not managed code

        TargetNUInt relativeOffset = eman.GetRelativeOffset(cbh);
        eman.GetGCInfo(cbh, out TargetPointer gcInfoAddr, out uint gcVersion);
        IGCInfoHandle handle = _target.Contracts.GCInfo.DecodePlatformSpecificGCInfo(gcInfoAddr, gcVersion);

        uint offset = (uint)relativeOffset.Value;
        return _target.Contracts.GCInfo.IsGcSafe(handle, offset);
    }

    uint IExecutionManager.GetStackParameterSize(CodeBlockHandle codeInfoHandle)
    {
        IExecutionManager eman = this;
        if (_target.Contracts.RuntimeInfo.GetTargetArchitecture() is not RuntimeInfoArchitecture.X86)
            return 0;

        if (eman.IsFunclet(codeInfoHandle))
            return 0;

        eman.GetGCInfo(codeInfoHandle, out TargetPointer gcInfoAddress, out uint gcInfoVersion);
        if (gcInfoAddress == TargetPointer.Null)
            throw new InvalidOperationException($"GC info not available for {codeInfoHandle.Address}");

        IGCInfo gcInfoContract = _target.Contracts.GCInfo;
        IGCInfoHandle handle = gcInfoContract.DecodePlatformSpecificGCInfo(gcInfoAddress, gcInfoVersion);
        return gcInfoContract.GetCalleePoppedArgumentsSize(handle);
    }

    TargetPointer IExecutionManager.FindReadyToRunModule(TargetPointer address)
    {
        // Use the range section map to find the RangeSection containing the address.
        // The R2R range section covers the entire PE image (code + data), so this
        // works for import section addresses used by FindGCRefMap.
        TargetCodePointer codeAddr = CodePointerUtils.CodePointerFromAddress(address, _target);
        RangeSection range = FindRangeSection(codeAddr);
        if (range.Data is null)
            return TargetPointer.Null;

        return range.Data.R2RModule;
    }

    JitManagerInfo? IExecutionManager.GetJitManagerInfo(JitManagerKind kind)
    {
        return kind switch
        {
            JitManagerKind.EE => GetJitManagerInfo(
                _target.ReadPointer(_target.ReadGlobalPointer(Constants.Globals.EEJitManagerAddress)),
                codeType: 0), // miManaged | miIL
            JitManagerKind.Interpreter => GetInterpreterJitManagerInfo(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private JitManagerInfo? GetInterpreterJitManagerInfo()
    {
        if (!_target.TryReadGlobalPointer(
                Constants.Globals.InterpreterJitManagerAddress,
                out TargetPointer? interpreterJitManagerPointer)
            || interpreterJitManagerPointer is not TargetPointer interpreterJitManagerPointerAddress)
        {
            return null;
        }

        TargetPointer interpreterJitManagerAddress = _target.ReadPointer(interpreterJitManagerPointerAddress);
        return interpreterJitManagerAddress == TargetPointer.Null
            ? null
            : GetJitManagerInfo(
                interpreterJitManagerAddress,
                codeType: 2); // miManaged | miIL | miOPTIL
    }

    private JitManagerInfo GetJitManagerInfo(TargetPointer jitManagerAddress, uint codeType)
    {
        Data.EEJitManager jitManager = _target.ProcessedData.GetOrAdd<Data.EEJitManager>(jitManagerAddress);
        return new JitManagerInfo
        {
            ManagerAddress = jitManagerAddress,
            CodeType = codeType,
            HeapListAddress = jitManager.AllCodeHeaps,
        };
    }

    private ICodeHeapInfo GetCodeHeapInfo(TargetPointer codeHeapAddress)
    {
        Data.CodeHeap codeHeap = _target.ProcessedData.GetOrAdd<Data.CodeHeap>(codeHeapAddress);
        return (CodeHeapType)codeHeap.HeapType switch
        {
            CodeHeapType.LoaderCodeHeap => new Contracts.LoaderCodeHeapInfo(codeHeapAddress,
                _target.ProcessedData.GetOrAdd<Data.LoaderCodeHeap>(codeHeapAddress).LoaderHeap),
            CodeHeapType.HostCodeHeap => new Contracts.HostCodeHeapInfo(codeHeapAddress,
                _target.ProcessedData.GetOrAdd<Data.HostCodeHeap>(codeHeapAddress).BaseAddress,
                _target.ProcessedData.GetOrAdd<Data.HostCodeHeap>(codeHeapAddress).CurrentAddress),
            _ => new Contracts.UnknownCodeHeapInfo(),
        };
    }

    IEnumerable<ICodeHeapInfo> IExecutionManager.GetCodeHeapInfos(JitManagerKind kind)
    {
        JitManagerInfo? jitManagerInfo = ((IExecutionManager)this).GetJitManagerInfo(kind);
        if (jitManagerInfo is not JitManagerInfo info)
        {
            yield break;
        }

        TargetPointer nodeAddr = info.HeapListAddress;
        while (nodeAddr != TargetPointer.Null)
        {
            Data.CodeHeapListNode node = _target.ProcessedData.GetOrAdd<Data.CodeHeapListNode>(nodeAddr);
            yield return GetCodeHeapInfo(node.Heap);
            nodeAddr = node.Next;
        }
    }

    IReadOnlyList<TargetPointer> IExecutionManager.GetDynamicFunctionTableEntries(TargetPointer tableAddress)
    {
        IRuntimeInfo runtimeInfo = _target.Contracts.RuntimeInfo;
        if (runtimeInfo.GetTargetOperatingSystem() != RuntimeInfoOperatingSystem.Windows ||
            runtimeInfo.GetTargetArchitecture() == RuntimeInfoArchitecture.X86)
        {
            return [];
        }

        // Port of the DAC's OutOfProcessFunctionTableCallbackEx (see vm/../debug/daccess/fntableaccess.cpp).
        // The dynamic-function-table header identifies both the owning JIT manager (via its Context) and
        // the module base (via MinimumAddress) of the code heap whose function table is requested.
        Data.DynamicFunctionTable table = _target.ProcessedData.GetOrAdd<Data.DynamicFunctionTable>(tableAddress);

        // The low bits of Context are flags; the remaining bits point at the owning EEJitManager.
        TargetPointer jitManagerAddress = new(table.Context.Value & ~(ulong)3);
        TargetPointer minimumAddress = table.MinimumAddress;

        Data.EEJitManager jitManager = _target.ProcessedData.GetOrAdd<Data.EEJitManager>(jitManagerAddress);

        TargetPointer nodeAddr = jitManager.AllCodeHeaps;
        while (nodeAddr != TargetPointer.Null)
        {
            Data.CodeHeapListNode node = _target.ProcessedData.GetOrAdd<Data.CodeHeapListNode>(nodeAddr);

            // HeapList::GetModuleBase - the personality routine on 64-bit targets when set,
            // otherwise the map base. This matches the value used to register the function table.
            TargetPointer moduleBase = node.CLRPersonalityRoutine is { } personalityRoutine && personalityRoutine != TargetPointer.Null
                ? personalityRoutine
                : node.MapBase;
            if (moduleBase == minimumAddress)
                return _eeJitManager.EnumerateFunctionTableEntries(node);

            nodeAddr = node.Next;
        }

        return [];
    }

    private RangeSection RangeSectionFromCodeBlockHandle(CodeBlockHandle codeInfoHandle)
    {
        if (!_codeInfos.TryGetValue(codeInfoHandle.Address, out CodeBlock? info))
            throw new InvalidOperationException($"{nameof(CodeBlock)} not found for {codeInfoHandle.Address}");

        return info.RangeSection;
    }

    private static ExceptionClauseInfo.ExceptionClauseFlags GetExceptionClauseFlags(uint flags)
    {
        if ((flags & (uint)ExceptionClauseFlags_1.Fault) != 0) return ExceptionClauseInfo.ExceptionClauseFlags.Fault;
        if ((flags & (uint)ExceptionClauseFlags_1.Finally) != 0) return ExceptionClauseInfo.ExceptionClauseFlags.Finally;
        if ((flags & (uint)ExceptionClauseFlags_1.Filter) != 0) return ExceptionClauseInfo.ExceptionClauseFlags.Filter;
        return ExceptionClauseInfo.ExceptionClauseFlags.Typed;
    }

    private static bool IsFilterHandler(ExceptionClauseInfo.ExceptionClauseFlags flags) => flags == ExceptionClauseInfo.ExceptionClauseFlags.Filter;
    private static bool IsTypedHandler(ExceptionClauseInfo.ExceptionClauseFlags flags) => flags == ExceptionClauseInfo.ExceptionClauseFlags.Typed;
    private static bool HasCachedTypeHandle(IExceptionClauseData clause) => (clause.Flags & (uint)ExceptionClauseFlags_1.CachedClass) != 0;

    private bool IsObjectType(TargetPointer moduleAddr, uint classToken)
    {
        ILoader loader = _target.Contracts.Loader;
        ModuleHandle module = loader.GetModuleHandleFromModulePtr(moduleAddr);

        TargetPointer resolvedMethodTable = (EcmaMetadataUtils.TokenType)(classToken & EcmaMetadataUtils.TokenTypeMask) switch
        {
            EcmaMetadataUtils.TokenType.mdtTypeDef => loader.GetModuleLookupMapElement(module, ModuleLookupMapKind.TypeDefToMethodTable, classToken, out _),
            EcmaMetadataUtils.TokenType.mdtTypeRef => loader.GetModuleLookupMapElement(module, ModuleLookupMapKind.TypeRefToMethodTable, classToken, out _),
            _ => TargetPointer.Null,
        };

        if (resolvedMethodTable == TargetPointer.Null)
            return false;

        TargetPointer objectMethodTable = _target.ReadPointer(
            _target.ReadGlobalPointer(Constants.Globals.ObjectMethodTable));

        return resolvedMethodTable == objectMethodTable;
    }

    List<ExceptionClauseInfo> IExecutionManager.GetExceptionClauses(CodeBlockHandle codeInfoHandle)
    {
        RangeSection range = RangeSectionFromCodeBlockHandle(codeInfoHandle);
        if (range.Data == null)
            return new List<ExceptionClauseInfo>();

        JitManager? jitManager = GetJitManager(range);
        if (jitManager == null)
            return new List<ExceptionClauseInfo>();
        jitManager.GetExceptionClauses(range, codeInfoHandle, out TargetPointer startAddr, out TargetPointer endAddr);
        bool isR2R = jitManager is ReadyToRunJitManager;
        uint clauseSize = isR2R
            ? Data.R2RExceptionClause.GetSize(_target)
            : Data.EEExceptionClause.GetSize(_target);
        TargetPointer methodDescPtr = ((IExecutionManager)this).GetMethodDesc(codeInfoHandle);
        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
        TargetPointer mtPtr = rts.GetMethodTable(mdHandle);
        ITypeHandle th = rts.GetTypeHandle(mtPtr);
        TargetPointer handleModuleAddr = rts.GetModule(th);

        List<ExceptionClauseInfo> exceptionClauses = new List<ExceptionClauseInfo>();
        for (TargetPointer addr = startAddr; addr < endAddr; addr += clauseSize)
        {
            IExceptionClauseData entry = isR2R
                ? _target.ProcessedData.GetOrAdd<R2RExceptionClause>(addr)
                : _target.ProcessedData.GetOrAdd<EEExceptionClause>(addr);

            ExceptionClauseInfo.ExceptionClauseFlags flags = GetExceptionClauseFlags(entry.Flags);
            uint? filterOffset = IsFilterHandler(flags) ? entry.FilterOffset : null;
            TargetNUInt? typeHandle = null;
            bool? isCatchAllHandler = null;
            TargetPointer? moduleAddr = null;
            uint? classToken = null;

            if (IsTypedHandler(flags))
            {
                if (jitManager is ReadyToRunJitManager r2r && (entry.Flags & (uint)ExceptionClauseFlags_1.R2RTypeImport) != 0)
                {
                    typeHandle = new TargetNUInt(r2r.ReadCatchTypeImport(range, entry.ClassToken).Value);
                }
                else if (!isR2R && HasCachedTypeHandle(entry))
                {
                    typeHandle = ((EEExceptionClause)entry).TypeHandle;
                }

                if (typeHandle is not null)
                {
                    TargetPointer objectMethodTable = _target.ReadPointer(
                        _target.ReadGlobalPointer(Constants.Globals.ObjectMethodTable));
                    isCatchAllHandler = typeHandle.Value.Value == objectMethodTable.Value;
                }
                else
                {
                    isCatchAllHandler = IsObjectType(handleModuleAddr, entry.ClassToken);
                    moduleAddr = handleModuleAddr;
                    classToken = entry.ClassToken;
                }
            }

            exceptionClauses.Add(new ExceptionClauseInfo
            {
                ClauseType = flags,
                IsCatchAllHandler = isCatchAllHandler,
                TryStartPC = entry.TryStartPC,
                TryEndPC = entry.TryEndPC,
                HandlerStartPC = entry.HandlerStartPC,
                HandlerEndPC = entry.HandlerEndPC,
                FilterOffset = filterOffset,
                ClassToken = classToken,
                TypeHandle = typeHandle,
                ModuleAddr = moduleAddr,
            });
        }
        return exceptionClauses;
    }

    private static CodeKind GetStubKind(StubKind stubKind)
    {
        return stubKind switch
        {
            StubKind.JumpStub => CodeKind.JumpStub,
            StubKind.DynamicHelper => CodeKind.DynamicHelper,
            StubKind.StubPrecode => CodeKind.StubPrecode,
            StubKind.FixupPrecode => CodeKind.FixupPrecode,
            StubKind.VSDDispatchStub => CodeKind.VSD_DispatchStub,
            StubKind.VSDResolveStub => CodeKind.VSD_ResolveStub,
            StubKind.VSDLookupStub => CodeKind.VSD_LookupStub,
            StubKind.VSDVTableStub => CodeKind.VSD_VTableStub,
            StubKind.CallCountingStub => CodeKind.CallCountingStub,
            StubKind.WrapperStub => CodeKind.WrapperStub,
            StubKind.ShuffleThunk => CodeKind.ShuffleThunk,
            _ => CodeKind.Unknown,
        };
    }

    public CodeKind GetCodeKind(TargetCodePointer codeAddress)
    {
        RangeSection range = FindRangeSection(codeAddress);
        if (range.Data == null)
        {
            TargetPointer address = new(codeAddress.Value);
            if (address == _thePreStub && _thePreStub != TargetPointer.Null)
                return CodeKind.ThePreStub;

            return CodeKind.Unknown;
        }

        // check if this is a stub
        JitManager? jitManager = GetJitManager(range);
        if (jitManager == null)
        {
            CodeRangeMapRangeList rangeList = _target.ProcessedData.GetOrAdd<Data.CodeRangeMapRangeList>(range.Data.RangeList);
            return GetStubKind((StubKind)rangeList.RangeListType);
        }
        return jitManager.GetCodeKind(range, codeAddress);
    }
}
