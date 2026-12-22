// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.Extensions;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using ContractModuleHandle = Microsoft.Diagnostics.DataContractReader.Contracts.ModuleHandle;

namespace Microsoft.Diagnostics.DataContractReader.Legacy.EnumMemory;

internal sealed class MethodCollector(CollectorTarget target)
{
    // Covers the native DAC's DacEnumCodeForStackwalk window around a call-site return IP so
    // SOS source-line lookup (which queries IP - 1) and debugger stackwalkers can read the call instruction.
    private const uint InstructionWindowRadius = 16;

    private readonly CollectorTarget _collectorTarget = target;
    private readonly HashSet<TargetPointer> _captured = [];
    private readonly HashSet<TargetPointer> _capturedCodeBlocks = [];

    public void CaptureMethod(TargetPointer methodDesc, TargetCodePointer instructionPointer)
    {
        if (instructionPointer != TargetCodePointer.Null)
        {
            EnumerateInstructionPointer(instructionPointer);
            EnumerateCodeDependencies(instructionPointer);
        }

        if (methodDesc == TargetPointer.Null || !_captured.Add(methodDesc))
            return;

        EnumerateMethodDependencies(methodDesc);
        EnumerateMethodDescDataDependencies(methodDesc);
        CacheMethodName(methodDesc);
    }

    private void EnumerateInstructionPointer(TargetCodePointer instructionPointer)
    {
        ulong address = instructionPointer.ToAddress(_collectorTarget).Value;
        ulong maxAddress = _collectorTarget.Target.PointerSize == sizeof(uint) ? uint.MaxValue : ulong.MaxValue;
        if (address == 0 || address > maxAddress - InstructionWindowRadius)
            return;

        ulong start = address > InstructionWindowRadius ? address - InstructionWindowRadius : 1;
        ulong end = address + InstructionWindowRadius;
        // The window is heuristic and may straddle an unmapped page boundary; ignore non-cancel callback failures.
        _collectorTarget.Emitter.Add(start, end - start, expectSuccess: false);
    }

    private void EnumerateCodeDependencies(TargetCodePointer instructionPointer)
    {
        IExecutionManager executionManager = _collectorTarget.Target.Contracts.ExecutionManager;
        if (executionManager.GetCodeBlockHandle(instructionPointer) is not CodeBlockHandle codeBlock
            || !_capturedCodeBlocks.Add(codeBlock.Address))
            return;

        EnumerateGCInfo(instructionPointer, codeBlock);

        IDebugInfo debugInfo = _collectorTarget.Target.Contracts.DebugInfo;
        if (!debugInfo.HasDebugInfo(instructionPointer))
            return;

        foreach (OffsetMapping _ in debugInfo.GetMethodNativeMap(instructionPointer, preferUninstrumented: true, out _))
        {
        }

        foreach (DebugVarInfo _ in debugInfo.GetMethodVarInfo(instructionPointer, out _))
        {
        }
    }

    private void EnumerateGCInfo(TargetCodePointer instructionPointer, CodeBlockHandle codeBlock)
    {
        IExecutionManager executionManager = _collectorTarget.Target.Contracts.ExecutionManager;
        executionManager.GetGCInfo(codeBlock, out TargetPointer gcInfoAddress, out uint gcVersion);
        if (gcInfoAddress == TargetPointer.Null)
            return;

        try
        {
            IGCInfo gcInfo = _collectorTarget.Target.Contracts.GCInfo;
            IGCInfoHandle handle = executionManager.GetCodeKind(instructionPointer) == CodeKind.Interpreter
                ? gcInfo.DecodeInterpreterGCInfo(gcInfoAddress, gcVersion)
                : gcInfo.DecodePlatformSpecificGCInfo(gcInfoAddress, gcVersion);

            // Force decoding of all GCInfo tables (header, interruptible/no-GC ranges, safe points,
            // slot lifetimes, and x86 transitions) so the read shim records every byte GCInfo consumers read.
            _ = gcInfo.GetInterruptibleRanges(handle);
            _ = gcInfo.GetSlotLifetimes(handle);
        }
        catch (System.Exception ex) when (ex.HResult != HResults.COR_E_OPERATIONCANCELED)
        {
            // Best-effort: an unreadable or unsupported GCInfo blob must not abort debug-info enumeration.
        }
    }

    private void EnumerateMethodDependencies(TargetPointer methodDesc)
    {
        IRuntimeTypeSystem types = _collectorTarget.Target.Contracts.RuntimeTypeSystem;
        MethodDescHandle method = types.GetMethodDescHandle(methodDesc);
        if (types.IsNoMetadataMethod(method, out _))
            return;

        uint token = types.GetMethodToken(method);
        TargetPointer methodTable = types.GetMethodTable(method);
        TargetPointer module = types.GetModule(types.GetTypeHandle(methodTable));
        ILoader loader = _collectorTarget.Target.Contracts.Loader;
        ContractModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(module);
        loader.GetAssembly(moduleHandle);
        loader.GetFlags(moduleHandle);
        if (_collectorTarget.DumpType != DumpType.Triage)
            loader.GetPath(moduleHandle);
        loader.IsProbeExtensionResultValid(moduleHandle);
        loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.MethodDefToDesc, token, out _);
        loader.GetILHeader(moduleHandle, token);
    }

    private void EnumerateMethodDescDataDependencies(TargetPointer methodDesc)
    {
        IRuntimeTypeSystem types = _collectorTarget.Target.Contracts.RuntimeTypeSystem;
        MethodDescHandle method = types.GetMethodDescHandle(methodDesc);
        ICodeVersions codeVersions = _collectorTarget.Target.Contracts.CodeVersions;
        NativeCodeVersionHandle codeVersion = codeVersions.GetActiveNativeCodeVersion(methodDesc);

        types.IsDynamicMethod(method);
        types.GetSlotNumber(method);
        if (codeVersion.Valid)
        {
            TargetCodePointer nativeCode = codeVersions.GetNativeCode(codeVersion);
            if (nativeCode != TargetCodePointer.Null)
                _collectorTarget.Target.Contracts.PrecodeStubs.GetInterpreterCodeFromInterpreterPrecodeIfPresent(nativeCode);

            codeVersions.GetGCStressCodeCopy(codeVersion);
        }
        if (types.HasNativeCodeSlot(method))
            types.GetAddressOfNativeCodeSlot(method);
    }

    private void CacheMethodName(TargetPointer methodDesc)
    {
        if (_collectorTarget.MiniMetadata.Contains(methodDesc))
            return;

        IRuntimeTypeSystem types = _collectorTarget.Target.Contracts.RuntimeTypeSystem;
        MethodDescHandle method = types.GetMethodDescHandle(methodDesc);
        if (types.IsNoMetadataMethod(method, out _) && !types.IsILStub(method))
            return;

        try
        {
            StringBuilder name = new();
            TypeNameBuilder.AppendMethodInternal(
                _collectorTarget,
                name,
                method,
                TypeNameFormat.FormatSignature |
                TypeNameFormat.FormatNamespace |
                TypeNameFormat.FormatFullInst);
            if (_collectorTarget.DumpType is DumpType.Mini or DumpType.Triage)
                Sanitizer.StripArgumentsFromMethodName(name);
            if (name.Length != 0)
                _collectorTarget.MiniMetadata.Add(methodDesc, name.ToString());
        }
        catch (System.Exception ex) when (ex.HResult != HResults.COR_E_OPERATIONCANCELED)
        {
        }
    }
}
