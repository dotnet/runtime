// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
public sealed partial class ClrDataMethodInstance : IXCLRDataMethodInstance
{
    private sealed class EnumMethodExtents : IEnum<ClrDataAddressRange>
    {
        public IEnumerator<ClrDataAddressRange> Enumerator { get; }
        public nuint LegacyHandle { get; set; }

        public EnumMethodExtents(ClrDataAddressRange extent)
        {
            Enumerator = Enumerable.Repeat(extent, 1).GetEnumerator();
        }
    }

    private readonly Lock _apiLock;
    private readonly Target _target;
    private readonly MethodDescHandle _methodDesc;
    private readonly TargetPointer _appDomain;
    private readonly IXCLRDataMethodInstance? _legacyImpl;
    public ClrDataMethodInstance(
        Target target,
        MethodDescHandle methodDesc,
        TargetPointer appDomain,
        IXCLRDataMethodInstance? legacyImpl,
        Lock apiLock)
    {
        _apiLock = apiLock;
        _target = target;
        _methodDesc = methodDesc;
        _appDomain = appDomain;
        _legacyImpl = legacyImpl;
    }

    int IXCLRDataMethodInstance.GetTypeInstance(DacComNullableByRef<IXCLRDataTypeInstance> typeInstance)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.GetDefinition(DacComNullableByRef<IXCLRDataMethodDefinition> methodDefinition)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        int hrLocal = HResults.S_OK;
        IXCLRDataMethodDefinition? legacyMethodDefinition = null;

        try
        {
            if (_legacyImpl is not null)
            {
                DacComNullableByRef<IXCLRDataMethodDefinition> legacyMethodDefinitionOut = new(isNullRef: methodDefinition.IsNullRef);
                hrLocal = _legacyImpl.GetDefinition(legacyMethodDefinitionOut);
                legacyMethodDefinition = legacyMethodDefinitionOut.Interface;
            }

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            uint token = rts.GetMethodToken(_methodDesc);
            TargetPointer methodTable = rts.GetMethodTable(_methodDesc);
            TargetPointer module = rts.GetModule(rts.GetTypeHandle(methodTable));
            methodDefinition.Interface = new ClrDataMethodDefinition(_target, module, token, legacyMethodDefinition, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetTokenAndScope(DacNullableByRef<uint> token, DacComNullableByRef<IXCLRDataModule> mod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            if (!token.IsNullRef)
                token.Value = rts.GetMethodToken(_methodDesc);
            if (!mod.IsNullRef)
            {
                IXCLRDataModule? legacyMod = null;
                if (_legacyImpl is not null)
                {
                    DacComNullableByRef<IXCLRDataModule> legacyModOut = new(isNullRef: false);
                    int hrLegacy = _legacyImpl.GetTokenAndScope(DacNullableByRef<uint>.Null, legacyModOut);
                    if (hrLegacy >= 0)
                        legacyMod = legacyModOut.Interface;
                }

                TargetPointer mtAddr = rts.GetMethodTable(_methodDesc);
                ITypeHandle mainMT = rts.GetTypeHandle(mtAddr);
                TargetPointer module = rts.GetModule(mainMT);
                mod.Interface = new ClrDataModule(module, _target, legacyMod, _apiLock);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            bool validateToken = !token.IsNullRef;
            bool validateMod = !mod.IsNullRef;

            uint tokenLocal = 0;
            DacComNullableByRef<IXCLRDataModule> legacyModOutLocal = new(isNullRef: !validateMod);
            int hrLocal = _legacyImpl.GetTokenAndScope(validateToken ? new(ref tokenLocal) : DacNullableByRef<uint>.Null, legacyModOutLocal);

            Debug.ValidateHResult(hr, hrLocal);

            if (validateToken)
                Debug.Assert(tokenLocal == token.Value, $"cDAC: {token.Value:x}, DAC: {tokenLocal:x}");
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetName(uint flags, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;

            if (flags != 0)
                throw new ArgumentException();

            bool fallbackToUnknown = false;
            StringBuilder sb = new();
            try
            {
                TypeNameBuilder.AppendMethodInternal(
                    _target,
                    sb,
                    _methodDesc,
                    TypeNameFormat.FormatSignature |
                    TypeNameFormat.FormatNamespace |
                    TypeNameFormat.FormatFullInst);
            }
            catch
            {
                string? fallbackName = _target.Contracts.DacStreams.StringFromEEAddress(_methodDesc.Address);
                if (fallbackName != null)
                {
                    sb.Clear();
                    sb.Append(fallbackName);
                }
                else
                {
                    sb.Clear();
                    sb.Append("Unknown");
                    fallbackToUnknown = true;
                }
            }

            OutputBufferHelpers.CopyStringToBuffer(nameBuf, nameLen, sb.ToString());

            if (!fallbackToUnknown && !nameBuf.IsNull() && bufLen < sb.Length + 1)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint nameLenLocal = 0;
            char[] nameBufLocal = new char[bufLen > 0 ? bufLen : 1];
            int hrLocal = _legacyImpl.GetName(flags, bufLen, new(ref nameLenLocal), nameBuf.IsNull() ? default : nameBufLocal.AsSpan(0, (int)bufLen));

            Debug.ValidateHResult(hr, hrLocal);
            if (!nameLen.IsNullRef)
                Debug.Assert(nameLenLocal == nameLen.Value, $"cDAC: {nameLen.Value:x}, DAC: {nameLenLocal:x}");

            if (!nameBuf.IsEmpty && nameLenLocal > 0)
            {
                int cmpLen = Math.Min((int)nameLenLocal - 1, nameBuf.Length);
                string dacName = new string(nameBufLocal, 0, cmpLen);
                string cdacName = new string(nameBuf.Slice(0, cmpLen));
                Debug.Assert(dacName == cdacName, $"cDAC: {cdacName}, DAC: {dacName}");
            }
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetFlags(DacNullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.IsSameObject(IXCLRDataMethodInstance? method)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.GetEnCVersion(DacNullableByRef<uint> version)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.GetNumTypeArguments(DacNullableByRef<uint> numTypeArgs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.GetTypeArgumentByIndex(uint index, DacComNullableByRef<IXCLRDataTypeInstance> typeArg)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataMethodInstance.GetILOffsetsByAddress(ClrDataAddress address, uint offsetsLen, DacNullableByRef<uint> offsetsNeeded, Span<uint> ilOffsets)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            TargetCodePointer pCode = address.ToTargetCodePointer(_target);

            // No debug info exists at all (e.g. ILStubs).
            // This matches the DAC where GetBoundariesAndVars returns FALSE -> E_FAIL.
            if (!_target.Contracts.DebugInfo.HasDebugInfo(pCode))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            IEnumerable<OffsetMapping> mapEnumerable = _target.Contracts.DebugInfo.GetMethodNativeMap(
                pCode,
                preferUninstrumented: false,
                out uint codeOffset);

            List<OffsetMapping> map = [.. mapEnumerable];

            uint hits = 0;
            for (int i = 0; i < map.Count; i++)
            {
                bool isEpilog = map[i].ILOffset == (uint)CLRDataILOffsetMarker.CLRDATA_IL_OFFSET_EPILOG;
                bool lastValue = i == map.Count - 1;
                uint nativeEndOffset = lastValue ? 0 : map[i + 1].NativeOffset;
                if (codeOffset >= map[i].NativeOffset && (((isEpilog || lastValue) && nativeEndOffset == 0) || codeOffset < nativeEndOffset))
                {
                    if (hits < (uint)ilOffsets.Length)
                        ilOffsets[(int)hits] = map[i].ILOffset;

                    hits++;
                }
            }

            offsetsNeeded.TrySet(hits);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            bool validateOffsetsNeeded = !offsetsNeeded.IsNullRef;
            uint localOffsetsNeeded = 0;

            bool validateIlOffsets = !ilOffsets.IsNull();
            uint[] localIlOffsets = new uint[offsetsLen];

            int hrLocal = _legacyImpl.GetILOffsetsByAddress(
                address,
                offsetsLen,
                validateOffsetsNeeded ? new(ref localOffsetsNeeded) : DacNullableByRef<uint>.Null,
                validateIlOffsets ? localIlOffsets : default);

            // AllowCdacSuccess: the DAC fails on interpreted code.
            Debug.ValidateHResult(hr, hrLocal, HResultValidationMode.AllowCdacSuccess);

            if (hr == HResults.S_OK && hrLocal == HResults.S_OK)
            {
                if (validateOffsetsNeeded)
                    Debug.Assert(localOffsetsNeeded == offsetsNeeded.Value, $"cDAC: {offsetsNeeded.Value:x}, DAC: {localOffsetsNeeded:x}");

                if (validateIlOffsets)
                {
                    for (int i = 0; i < localIlOffsets.Length; i++)
                        Debug.Assert(localIlOffsets[i] == ilOffsets[i], $"cDAC: {localIlOffsets[i]:x}, DAC: {ilOffsets[i]:x}");
                }
            }
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetAddressRangesByILOffset(
        uint ilOffset,
        uint rangesLen,
        DacNullableByRef<uint> rangesNeeded,
        Span<ClrDataAddressRange> addressRanges)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            rangesNeeded.TrySet(0);

            TargetCodePointer nativeCode = _target.Contracts.RuntimeTypeSystem.GetNativeCode(_methodDesc);
            TargetCodePointer pCode = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCode);
            TargetPointer codeStart = pCode.ToAddress(_target);
            if (!_target.Contracts.DebugInfo.HasDebugInfo(pCode))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            IEnumerable<OffsetMapping> mapEnumerable = _target.Contracts.DebugInfo.GetMethodNativeMap(
                pCode,
                preferUninstrumented: false,
                out uint _);

            List<OffsetMapping> map = [.. mapEnumerable];
            uint hits = 0;

            for (int i = 0; i < map.Count; i++)
            {
                OffsetMapping entry = map[i];
                if (entry.ILOffset != ilOffset)
                    continue;

                if (hits < (uint)addressRanges.Length)
                {
                    uint nativeEndOffset = i == map.Count - 1 ? 0 : map[i + 1].NativeOffset;
                    addressRanges[(int)hits].startAddress = new TargetPointer(codeStart + entry.NativeOffset).ToClrDataAddress(_target);
                    addressRanges[(int)hits].endAddress = entry.ILOffset == (uint)CLRDataILOffsetMarker.CLRDATA_IL_OFFSET_EPILOG && nativeEndOffset == 0
                        ? default
                        : new TargetPointer(codeStart + nativeEndOffset).ToClrDataAddress(_target);
                }

                hits++;
            }

            rangesNeeded.TrySet(hits);

            if (hits == 0)
                throw new InvalidCastException();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            bool validateRangesNeeded = !rangesNeeded.IsNullRef;
            uint rangesNeededLocal = 0;
            ClrDataAddressRange[]? addressRangesLocal = rangesLen > 0 ? new ClrDataAddressRange[rangesLen] : null;

            int hrLocal = _legacyImpl.GetAddressRangesByILOffset(
                ilOffset,
                rangesLen,
                validateRangesNeeded ? new(ref rangesNeededLocal) : DacNullableByRef<uint>.Null,
                addressRangesLocal);

            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK && hrLocal == HResults.S_OK)
            {
                if (validateRangesNeeded)
                    Debug.Assert(rangesNeededLocal == rangesNeeded.Value, $"cDAC: {rangesNeeded.Value:x}, DAC: {rangesNeededLocal:x}");

                if (addressRangesLocal is not null && !addressRanges.IsNull())
                {
                    int countToCheck = Math.Min(addressRangesLocal.Length, (int)rangesNeededLocal);
                    for (int i = 0; i < countToCheck; i++)
                    {
                        Debug.Assert(addressRangesLocal[i].startAddress == addressRanges[i].startAddress, $"StartAddress - cDAC: {addressRanges[i].startAddress:x}, DAC: {addressRangesLocal[i].startAddress:x}");
                        Debug.Assert(addressRangesLocal[i].endAddress == addressRanges[i].endAddress, $"EndAddress - cDAC: {addressRanges[i].endAddress:x}, DAC: {addressRangesLocal[i].endAddress:x}");
                    }
                }
            }
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetILAddressMap(uint mapLen, DacNullableByRef<uint> mapNeeded, Span<ClrDataILAddressMap> maps)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            TargetCodePointer nativeCode = _target.Contracts.RuntimeTypeSystem.GetNativeCode(_methodDesc);
            TargetCodePointer pCode = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCode);
            TargetPointer codeStart = pCode.ToAddress(_target);

            // No debug info exists at all (e.g. ILStubs).
            // This matches the DAC where GetBoundariesAndVars returns FALSE -> E_FAIL.
            if (!_target.Contracts.DebugInfo.HasDebugInfo(pCode))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            IEnumerable<OffsetMapping> mapEnumerable = _target.Contracts.DebugInfo.GetMethodNativeMap(
                pCode,
                preferUninstrumented: false,
                out uint _);

            List<OffsetMapping> map = [.. mapEnumerable];

            if (!maps.IsNull())
            {
                int outputMapIndex = 0;
                for (int i = 0; i < map.Count; i++)
                {
                    OffsetMapping entry = map[i];

                    bool lastValue = i == map.Count - 1;
                    uint nativeEndOffset = lastValue ? 0 : map[i + 1].NativeOffset;

                    if (outputMapIndex < maps.Length)
                    {
                        maps[outputMapIndex].ilOffset = entry.ILOffset;
                        maps[outputMapIndex].startAddress = new TargetPointer(codeStart + entry.NativeOffset).ToClrDataAddress(_target);
                        maps[outputMapIndex].endAddress = new TargetPointer(codeStart + nativeEndOffset).ToClrDataAddress(_target);
                        maps[outputMapIndex].type = ClrDataSourceType.CLRDATA_SOURCE_TYPE_INVALID;

                        outputMapIndex++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            mapNeeded.TrySet((uint)map.Count);

            if (map.Count == 0)
                throw new InvalidCastException();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint mapNeededLocal = 0;
            ClrDataILAddressMap[]? mapsLocal = mapLen > 0 ? new ClrDataILAddressMap[mapLen] : null;
            int hrLocal = _legacyImpl.GetILAddressMap(mapLen, new(ref mapNeededLocal), mapsLocal);
            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK)
            {
                Debug.Assert(mapNeeded.IsNullRef || mapNeeded.Value == mapNeededLocal);
                if (mapsLocal is not null && !maps.IsNull())
                {
                    int countToCheck = Math.Min(mapsLocal.Length, (int)mapNeededLocal);
                    for (int i = 0; i < countToCheck; i++)
                    {
                        Debug.Assert(mapsLocal[i].ilOffset == maps[i].ilOffset, $"ILOffset - cDAC: {maps[i].ilOffset:x}, DAC: {mapsLocal[i].ilOffset:x}");
                        Debug.Assert(mapsLocal[i].startAddress == maps[i].startAddress, $"StartAddress - cDAC: {maps[i].startAddress:x}, DAC: {mapsLocal[i].startAddress:x}");
                        Debug.Assert(mapsLocal[i].endAddress == maps[i].endAddress, $"EndAddress - cDAC: {maps[i].endAddress:x}, DAC: {mapsLocal[i].endAddress:x}");
                        Debug.Assert(mapsLocal[i].type == maps[i].type, $"Type - cDAC: {maps[i].type:x}, DAC: {mapsLocal[i].type:x}");
                    }
                }
            }
        }
#endif

        return hr;
    }

    private ClrDataAddressRange GetMethodExtent()
    {
        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        TargetCodePointer nativeCode = rts.GetNativeCode(_methodDesc);
        TargetCodePointer code = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCode);
        if (code == TargetCodePointer.Null)
        {
            code = nativeCode;
        }

        if (code == TargetCodePointer.Null)
        {
            throw new InvalidCastException(); // E_NOINTERFACE
        }

        IExecutionManager executionManager = _target.Contracts.ExecutionManager;
        CodeBlockHandle? codeBlock = executionManager.GetCodeBlockHandle(code);
        if (codeBlock is null)
        {
            throw new InvalidOperationException($"No code block found for native code address {code.ToClrDataAddress(_target):x} (the address may be invalid or the corresponding module may not be loaded).");
        }

        executionManager.GetGCInfo(codeBlock.Value, out TargetPointer gcInfoAddress, out uint gcVersion);
        CodeKind codeKind = executionManager.GetCodeKind(code);
        IGCInfo gcInfo = _target.Contracts.GCInfo;
        IGCInfoHandle gcInfoHandle = codeKind == CodeKind.Interpreter
            ? gcInfo.DecodeInterpreterGCInfo(gcInfoAddress, gcVersion)
            : gcInfo.DecodePlatformSpecificGCInfo(gcInfoAddress, gcVersion);

        ClrDataAddress startAddress = code.ToClrDataAddress(_target);
        uint codeLength = gcInfo.GetCodeLength(gcInfoHandle);
        return new ClrDataAddressRange
        {
            startAddress = startAddress,
            endAddress = startAddress + codeLength,
        };
    }

    int IXCLRDataMethodInstance.StartEnumExtents(DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (handle.IsNullRef)
                throw new ArgumentNullException(nameof(handle));

            EnumMethodExtents extents = new(GetMethodExtent());
            handle.Value = (ulong)((IEnum<ClrDataAddressRange>)extents).GetHandle();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ulong legacyHandle = 0;
            int hrLocal = _legacyImpl.StartEnumExtents(handle.IsNullRef ? DacNullableByRef<ulong>.Null : new(ref legacyHandle));
            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK && hrLocal == HResults.S_OK)
            {
                GCHandle gcHandle = GCHandle.FromIntPtr((IntPtr)handle.Value);
                ((EnumMethodExtents)gcHandle.Target!).LegacyHandle = (nuint)legacyHandle;
            }
            else if (hrLocal == HResults.S_OK)
            {
                _legacyImpl.EndEnumExtents(legacyHandle);
            }
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.EnumExtent(DacNullableByRef<ulong> handle, DacNullableByRef<ClrDataAddressRange> extent)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        EnumMethodExtents? extents = null;
        try
        {
            if (handle.IsNullRef)
                throw new ArgumentNullException(nameof(handle));
            if (extent.IsNullRef)
                throw new ArgumentNullException(nameof(extent));
            if (handle.Value == 0)
                throw new ArgumentException("Invalid extent handle.", nameof(handle));

            GCHandle gcHandle = GCHandle.FromIntPtr((IntPtr)handle.Value);
            if (gcHandle.Target is not EnumMethodExtents methodExtents)
                throw new ArgumentException("Invalid extent handle.", nameof(handle));

            extents = methodExtents;
            if (extents.Enumerator.MoveNext())
                extent.Value = extents.Enumerator.Current;
            else
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null && extents is { LegacyHandle: not 0 })
        {
            ulong legacyHandle = (ulong)extents.LegacyHandle;
            ClrDataAddressRange extentLocal = default;
            int hrLocal = _legacyImpl.EnumExtent(new(ref legacyHandle), new(ref extentLocal));
            extents.LegacyHandle = (nuint)legacyHandle;
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(extent.Value.startAddress == extentLocal.startAddress, $"StartAddress - cDAC: {extent.Value.startAddress:x}, DAC: {extentLocal.startAddress:x}");
                Debug.Assert(extent.Value.endAddress == extentLocal.endAddress, $"EndAddress - cDAC: {extent.Value.endAddress:x}, DAC: {extentLocal.endAddress:x}");
            }
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.EndEnumExtents(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            if (handle != 0)
            {
                GCHandle gcHandle = GCHandle.FromIntPtr((IntPtr)handle);
                if (gcHandle.Target is not EnumMethodExtents extents)
                    throw new ArgumentException("Invalid extent handle.", nameof(handle));

                legacyHandle = extents.LegacyHandle;
                ((IEnum<ClrDataAddressRange>)extents).Dispose();
                gcHandle.Free();
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null && legacyHandle != 0)
        {
            int hrLocal = _legacyImpl.EndEnumExtents((ulong)legacyHandle);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.Request(uint reqCode, uint inBufferSize, ReadOnlySpan<byte> inBuffer, uint outBufferSize, Span<byte> outBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (reqCode != (uint)CLRDataGeneralRequest.CLRDATA_REQUEST_REVISION
                || inBufferSize != 0
                || !inBuffer.IsNull()
                || outBufferSize != sizeof(uint))
            {
                throw new ArgumentException("Invalid request parameters.");
            }

            if (outBuffer.IsNull())
                throw new NullReferenceException("The output buffer is null.");

            MemoryMarshal.Write(outBuffer, 1u);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint revisionLocal = 0;
            int hrLocal = _legacyImpl.Request(
                reqCode,
                inBufferSize,
                inBuffer,
                outBufferSize,
                outBuffer.IsNull() ? default : MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref revisionLocal, 1)));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(MemoryMarshal.Read<uint>(outBuffer) == revisionLocal);
        }
#endif

        return hr;
    }

    int IXCLRDataMethodInstance.GetRepresentativeEntryAddress(DacNullableByRef<ClrDataAddress> addr)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;

            TargetCodePointer addrCode = rts.GetNativeCode(_methodDesc);

            if (addrCode.Value != 0)
                addr.Value = addrCode.Value;
            else
                hr = CorDbgHResults.E_UNEXPECTED;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress addrLocal = default;
            int hrLocal = _legacyImpl.GetRepresentativeEntryAddress(new(ref addrLocal));

            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(addrLocal == addr.Value, $"cDAC: {addr.Value:x}, DAC: {addrLocal:x}");
        }
#endif

        return hr;
    }
}
