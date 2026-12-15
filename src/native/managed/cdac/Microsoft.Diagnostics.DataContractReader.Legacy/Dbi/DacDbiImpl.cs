// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers;
using Microsoft.Diagnostics.DataContractReader.RuntimeTypeSystemHelpers;
using DACF = Microsoft.Diagnostics.DataContractReader.Contracts.DebuggerAssemblyControlFlags;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
public sealed unsafe partial class DacDbiImpl : IDacDbiInterface
{
    private const uint DefaultAppDomainId = 1;

    private readonly Lock _apiLock;
    private readonly Target _target;
    private IDacDbiInterface? _legacy;
    private ComObject? _legacyComObject;
    private ComObject? _dataTargetComObject;
    private ulong CorDBDefaultEnCFunctionVersion => _target.ReadGlobalPointer(Constants.Globals.CorDBDefaultEnCFunctionVersion).Value;

    // IStringHolder is a native C++ abstract class (not COM) with a single virtual method:
    //   virtual HRESULT AssignCopy(const WCHAR* psz) = 0;
    // The nint we receive is a pointer to the object, whose first field is the vtable pointer.
    // The vtable has a single entry: a function pointer for AssignCopy.
    // Use Thiscall because this is a C++ virtual method (thiscall on x86, no-op on x64/arm64).
    private delegate* unmanaged[Thiscall]<nint, char*, int> GetAssignCopyFnPtr(nint stringHolder)
    {
        // stringHolder -> vtable ptr -> first slot is AssignCopy
        nint vtable = *(nint*)stringHolder;
        return (delegate* unmanaged[Thiscall]<nint, char*, int>)(*(nint*)vtable);
    }

    private int StringHolderAssignCopy(nint stringHolder, string str)
    {
        fixed (char* pStr = str)
        {
            return GetAssignCopyFnPtr(stringHolder)(stringHolder, pStr);
        }
    }

    private bool CORProfilerPresent()
    {
        if (!_target.TryReadGlobalPointer(Constants.Globals.ProfilerControlBlock, out TargetPointer? profControlBlockAddress))
            return false;

        Target.TypeInfo type = _target.GetTypeInfo(DataType.ProfControlBlock);
        TargetPointer mainProfInterface = _target.ReadPointerField(profControlBlockAddress.Value, type, "MainProfilerProfInterface");
        int notificationCount = _target.ReadField<int>(profControlBlockAddress.Value, type, "NotificationProfilerCount");
        return mainProfInterface != TargetPointer.Null || notificationCount > 0;
    }

    public DacDbiImpl(
        Target target,
        object? legacyObj,
        Lock apiLock,
        ComObject? dataTargetComObject = null)
    {
        _apiLock = apiLock;
        _target = target;
#if DEBUG
        _legacy = legacyObj as IDacDbiInterface;
#else
        _legacy = null;
#endif
        _legacyComObject = legacyObj as ComObject;
        _dataTargetComObject = dataTargetComObject;
    }

    public int FlushCache()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        _target.Flush(FlushScope.All);

        if (_legacy is not null)
        {
            int hrLocal = _legacy.FlushCache();
            Debug.ValidateHResult(HResults.S_OK, hrLocal);
        }

        return HResults.S_OK;
    }

    public int Destroy()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        try
        {
            _dataTargetComObject?.FinalRelease();
            _dataTargetComObject = null;
            _legacyComObject?.FinalRelease();
            _legacyComObject = null;
            _legacy = null;

            return HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            return ex.HResult < 0 ? ex.HResult : HResults.E_FAIL;
        }
    }

    public int DacSetTargetConsistencyChecks(Interop.BOOL fEnableAsserts)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        // Keep the legacy DBI's comparison state synchronized without allowing its result
        // to control cDAC behavior.
        if (_legacy is not null)
        {
            int hrLocal = _legacy.DacSetTargetConsistencyChecks(fEnableAsserts);
            Debug.ValidateHResult(HResults.S_OK, hrLocal);
        }

        return HResults.S_OK;
    }

    public int IsLeftSideInitialized(DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            pResult.Value = _target.Contracts.Debugger.TryGetDebuggerData(out Contracts.DebuggerData data) && data.IsLeftSideInitialized ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsLeftSideInitialized(new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal);
        }
#endif

        return hr;
    }

    public int GetAppDomainId(ulong vmAppDomain, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = vmAppDomain == 0 ? 0u : DefaultAppDomainId;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint retValLocal = default;
            int hrLocal = _legacy.GetAppDomainId(vmAppDomain, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetAppDomainFullName(ulong vmAppDomain, nint pStrName)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            string name = _target.Contracts.Loader.GetAppDomainFriendlyName();
            hr = StringHolderAssignCopy(pStrName, name);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.GetAppDomainFullName(vmAppDomain, pStrName);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int GetModuleSimpleName(ulong vmModule, nint pStrFilename)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        string? cdacSimpleName = null;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
            cdacSimpleName = loader.GetSimpleName(handle);
            hr = StringHolderAssignCopy(pStrFilename, cdacSimpleName);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            using var legacyHolder = new NativeStringHolder();
            int hrLocal = _legacy.GetModuleSimpleName(vmModule, legacyHolder.Ptr);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(
                    string.Equals(cdacSimpleName, legacyHolder.Value, System.StringComparison.Ordinal),
                    $"GetModuleSimpleName string mismatch - cDAC: '{cdacSimpleName}', DAC: '{legacyHolder.Value}'");
            }
        }
#endif
        return hr;
    }

    public int GetAssemblyPath(ulong vmAssembly, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
            string path = loader.GetPath(handle);
            if (string.IsNullOrEmpty(path))
            {
                // Match the native DAC: assign an empty name so callers can distinguish "no file name" from "not read".
                hr = StringHolderAssignCopy(pStrFilename, string.Empty);
                pResult.Value = Interop.BOOL.FALSE;
            }
            else
            {
                hr = StringHolderAssignCopy(pStrFilename, path);
                pResult.Value = Interop.BOOL.TRUE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.GetAssemblyPath(vmAssembly, pStrFilename, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int ResolveTypeReference(DacNullableByRef<DacDbiTypeRefData> pTypeRefInfo, DacNullableByRef<DacDbiTypeRefData> pTargetRefInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        bool resolved = false;
        TargetPointer targetAssembly = TargetPointer.Null;
        uint targetTypeDef = 0;
        pTargetRefInfo.Value.vmAssembly = 0;
        pTargetRefInfo.Value.typeToken = 0;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle referencingModule = loader.GetModuleHandleFromAssemblyPtr(pTypeRefInfo.Value.vmAssembly);

            uint typeToken = pTypeRefInfo.Value.typeToken;
            uint tokenType = typeToken & EcmaMetadataUtils.TokenTypeMask;

            // It's a TypeDef already
            if (tokenType == (uint)EcmaMetadataUtils.TokenType.mdtTypeDef)
            {
                targetAssembly = loader.GetAssembly(referencingModule);
                targetTypeDef = typeToken;
                resolved = true;
            }
            else if (tokenType == (uint)EcmaMetadataUtils.TokenType.mdtTypeRef)
            {
                Contracts.IEcmaMetadata ecmaMetadata = _target.Contracts.EcmaMetadata;

                // The TypeRef is already cached in the referencing module's TypeRef->MethodTable map
                TargetPointer methodTable = loader.GetModuleLookupMapElement(
                    referencingModule,
                    ModuleLookupMapKind.TypeRefToMethodTable,
                    typeToken,
                    out _);
                if (methodTable != TargetPointer.Null)
                {
                    Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                    ITypeHandle typeHandle = rts.GetTypeHandle(methodTable);
                    TargetPointer typeDefModulePtr = rts.GetModule(typeHandle);
                    Contracts.ModuleHandle typeDefModule = loader.GetModuleHandleFromModulePtr(typeDefModulePtr);
                    targetAssembly = loader.GetAssembly(typeDefModule);
                    targetTypeDef = rts.GetTypeDefToken(typeHandle);
                    resolved = true;
                }

                // Resolve the TypeRef via metadata (resolution scope + type-forwarder chain).
                else if (EcmaMetadataUtils.TryResolveTypeRef(loader, ecmaMetadata, referencingModule, typeToken, out targetAssembly, out targetTypeDef))
                {
                    resolved = true;
                }
            }

            if (resolved)
            {
                pTargetRefInfo.Value.vmAssembly = targetAssembly.Value;
                pTargetRefInfo.Value.typeToken = targetTypeDef;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        if (!resolved && hr == HResults.S_OK)
        {
            hr = CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED;
        }

#if DEBUG
        if (resolved && _legacy is not null)
        {
            DacDbiTypeRefData targetLocal = default;
            int hrLocal = _legacy.ResolveTypeReference(pTypeRefInfo, new(ref targetLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTargetRefInfo.Value.vmAssembly == targetLocal.vmAssembly, $"cDAC: {pTargetRefInfo.Value.vmAssembly:x}, DAC: {targetLocal.vmAssembly:x}");
                Debug.Assert(pTargetRefInfo.Value.typeToken == targetLocal.typeToken, $"cDAC: {pTargetRefInfo.Value.typeToken:x}, DAC: {targetLocal.typeToken:x}");
            }
        }
#endif
        return hr;
    }

    public int GetModulePath(ulong vmModule, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
            string path = string.Empty;
            try
            {
                path = loader.GetPath(handle);
            }
            catch (VirtualReadException)
            {
                path = loader.GetFileName(handle);
            }

            if (string.IsNullOrEmpty(path))
            {
                // pStrFilename needs to be set for ICorDebugModule::GetName to succeed.
                hr = StringHolderAssignCopy(pStrFilename, string.Empty);
                pResult.Value = Interop.BOOL.FALSE;
            }
            else
            {
                hr = StringHolderAssignCopy(pStrFilename, path);
                pResult.Value = Interop.BOOL.TRUE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.GetModulePath(vmModule, pStrFilename, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetMetadata(ulong vmModule, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pTargetBuffer.Value = default;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
            Contracts.ModuleFlags flags = loader.GetFlags(handle);
            Contracts.IEcmaMetadata ecmaMetadata = _target.Contracts.EcmaMetadata;

            // Dynamic modules keep an eagerly-serialized metadata buffer, while non-dynamic modules read metadata from the loaded PE image.
            TargetSpan targetSpan = flags.HasFlag(Contracts.ModuleFlags.ReflectionEmit)
                ? ecmaMetadata.GetReadWriteSavedMetadataAddress(handle)
                : ecmaMetadata.GetReadOnlyMetadataAddress(handle);

            pTargetBuffer.Value.pAddress = targetSpan.Address.Value;
            pTargetBuffer.Value.cbSize = checked((uint)targetSpan.Size);

            if (pTargetBuffer.Value.cbSize == 0)
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_MISSING_METADATA)!;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiTargetBuffer pTargetBufferLocal = default;
            int hrLocal = _legacy.GetMetadata(vmModule, pTargetBuffer.IsNullRef ? default : new(ref pTargetBufferLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTargetBuffer.Value.pAddress == pTargetBufferLocal.pAddress, $"pAddress: cDAC: {pTargetBuffer.Value.pAddress:x}, DAC: {pTargetBufferLocal.pAddress:x}");
                Debug.Assert(pTargetBuffer.Value.cbSize == pTargetBufferLocal.cbSize, $"cbSize: cDAC: {pTargetBuffer.Value.cbSize}, DAC: {pTargetBufferLocal.cbSize}");
            }
        }
#endif
        return hr;
    }

    public int GetReadWriteMetadataSize(ulong vmModule, DacNullableByRef<uint> pSize)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pSize.IsNullRef)
                throw new ArgumentNullException(nameof(pSize));
            if (vmModule == 0)
                throw new ArgumentException("Module pointer must be non-zero.", nameof(vmModule));

            pSize.Value = 0;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));

            byte[] blob = _target.Contracts.EcmaMetadata.GetReadWriteMetadata(handle);
            pSize.Value = (uint)blob.Length;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint sizeLocal = default;
            int hrLocal = _legacy.GetReadWriteMetadataSize(vmModule, new(ref sizeLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pSize.Value == sizeLocal, $"cDAC size: {pSize.Value}, DAC size: {sizeLocal}");
            }
        }
#endif
        return hr;
    }

    public int FillReadWriteMetadata(ulong vmModule, Span<byte> pBuffer, uint cbBuffer)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        int blobLength = 0;
        try
        {
            if (pBuffer.IsNull())
                throw new ArgumentNullException(nameof(pBuffer));
            if (vmModule == 0)
                throw new ArgumentException("Module pointer must be non-zero.", nameof(vmModule));

            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));

            byte[] blob = _target.Contracts.EcmaMetadata.GetReadWriteMetadata(handle);
            blobLength = blob.Length;
            if (cbBuffer < (uint)blob.Length)
                throw Marshal.GetExceptionForHR(CorDbgHResults.ERROR_INSUFFICIENT_BUFFER)!;

            blob.AsSpan().CopyTo(pBuffer);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            byte[] bufferLocal = new byte[cbBuffer];
            int hrLocal = _legacy.FillReadWriteMetadata(vmModule, bufferLocal, cbBuffer);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pBuffer.Slice(0, blobLength).SequenceEqual(bufferLocal.AsSpan(0, blobLength)), "cDAC and DAC read-write metadata buffers differ.");
            }
        }
#endif
        return hr;
    }

    public int GetSymbolsBuffer(ulong vmModule, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer, DacNullableByRef<SymbolFormat> pSymbolFormat)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pTargetBuffer.IsNullRef)
                throw new ArgumentNullException(nameof(pTargetBuffer));

            if (pSymbolFormat.IsNullRef)
                throw new ArgumentNullException(nameof(pSymbolFormat));

            pTargetBuffer.Value = default;
            pSymbolFormat.Value = SymbolFormat.None;

            if (vmModule == 0)
                throw new ArgumentException("Module pointer must be non-zero.", nameof(vmModule));

            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));

            if (loader.TryGetSymbolStream(handle, out TargetPointer buffer, out uint size) && size != 0)
            {
                pTargetBuffer.Value.pAddress = buffer.Value;
                pTargetBuffer.Value.cbSize = size;
                pSymbolFormat.Value = SymbolFormat.Pdb;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiTargetBuffer bufferLocal = default;
            SymbolFormat formatLocal = default;
            int hrLocal = _legacy.GetSymbolsBuffer(vmModule, new(ref bufferLocal), new(ref formatLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTargetBuffer.Value.pAddress == bufferLocal.pAddress, $"pAddress: cDAC: {pTargetBuffer.Value.pAddress:x}, DAC: {bufferLocal.pAddress:x}");
                Debug.Assert(pTargetBuffer.Value.cbSize == bufferLocal.cbSize, $"cbSize: cDAC: {pTargetBuffer.Value.cbSize}, DAC: {bufferLocal.cbSize}");
                Debug.Assert(pSymbolFormat.Value == formatLocal, $"pSymbolFormat: cDAC: {pSymbolFormat.Value}, DAC: {formatLocal}");
            }
        }
#endif
        return hr;
    }

    public int GetModuleData(ulong vmModule, DacNullableByRef<DacDbiModuleInfo> pData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (vmModule == 0)
                throw new ArgumentException("Module pointer must be non-zero.", nameof(vmModule));

            if (pData.IsNullRef)
                throw new ArgumentNullException(nameof(pData));

            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));

            pData.Value = default;
            pData.Value.vmAssembly = loader.GetAssembly(handle).Value;
            pData.Value.vmPEAssembly = loader.GetPEAssembly(handle).Value;
            bool isDynamic = loader.IsDynamic(handle);
            pData.Value.fIsDynamic = isDynamic ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            try
            {
                string path = loader.GetPath(handle);
                pData.Value.fInMemory = string.IsNullOrEmpty(path) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            }
            catch (VirtualReadException)
            {
                // In triage dumps, heap-allocated module path buffers for on-disk modules are omitted
                // to avoid PII, while empty paths point to CoreCLR's static empty buffer and succeed.
                pData.Value.fInMemory = Interop.BOOL.FALSE;
            }
            if (!isDynamic && loader.TryGetLoadedImageContents(handle, out TargetPointer baseAddress, out uint size, out uint _))
            {
                pData.Value.pPEBaseAddress = baseAddress.Value;
                pData.Value.nPESize = size;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiModuleInfo dataLocal = default;
            int hrLocal = _legacy.GetModuleData(vmModule, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pData.Value.vmAssembly == dataLocal.vmAssembly, $"vmAssembly: cDAC: {pData.Value.vmAssembly:x}, DAC: {dataLocal.vmAssembly:x}");
                Debug.Assert(pData.Value.vmPEAssembly == dataLocal.vmPEAssembly, $"vmPEAssembly: cDAC: {pData.Value.vmPEAssembly:x}, DAC: {dataLocal.vmPEAssembly:x}");
                Debug.Assert(pData.Value.fIsDynamic == dataLocal.fIsDynamic, $"fIsDynamic: cDAC: {pData.Value.fIsDynamic}, DAC: {dataLocal.fIsDynamic}");
                Debug.Assert(pData.Value.fInMemory == dataLocal.fInMemory, $"fInMemory: cDAC: {pData.Value.fInMemory}, DAC: {dataLocal.fInMemory}");
                Debug.Assert(pData.Value.pPEBaseAddress == dataLocal.pPEBaseAddress, $"pPEBaseAddress: cDAC: {pData.Value.pPEBaseAddress:x}, DAC: {dataLocal.pPEBaseAddress:x}");
                Debug.Assert(pData.Value.nPESize == dataLocal.nPESize, $"nPESize: cDAC: {pData.Value.nPESize}, DAC: {dataLocal.nPESize}");
            }
        }
#endif
        return hr;
    }
    public int GetModuleForAssembly(ulong vmAssembly, DacNullableByRef<ulong> pModule, DacNullableByRef<Interop.BOOL> pIsModuleLoaded)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pModule.IsNullRef)
                throw new ArgumentNullException(nameof(pModule));

            pModule.Value = 0;
            if (!pIsModuleLoaded.IsNullRef)
                pIsModuleLoaded.Value = Interop.BOOL.FALSE;

            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
            TargetPointer modulePtr = loader.GetModule(handle);
            pModule.Value = modulePtr.Value;

            if (!pIsModuleLoaded.IsNullRef)
                pIsModuleLoaded.Value = loader.IsAssemblyLoaded(handle) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong moduleLocal = default;
            Interop.BOOL isModuleLoadedLocal = default;
            int hrLocal = _legacy.GetModuleForAssembly(vmAssembly, new(ref moduleLocal), new(ref isModuleLoadedLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pModule.Value == moduleLocal, $"cDAC: {pModule.Value:x}, DAC: {moduleLocal:x}");
                if (!pIsModuleLoaded.IsNullRef)
                    Debug.Assert(pIsModuleLoaded.Value == isModuleLoadedLocal, $"cDAC: {pIsModuleLoaded.Value}, DAC: {isModuleLoadedLocal}");
            }
        }
#endif
        return hr;
    }

    public int IsManagedCode(ulong address, DacNullableByRef<Interop.BOOL> pIsManaged)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pIsManaged.IsNullRef)
                throw new ArgumentNullException(nameof(pIsManaged));
            pIsManaged.Value = Interop.BOOL.FALSE;
            IExecutionManager eman = _target.Contracts.ExecutionManager;
            if (_target.TryRead(address, out byte _) && eman.GetCodeBlockHandle(address) is not null)
            {
                pIsManaged.Value = Interop.BOOL.TRUE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL isManagedLocal = default;
            int hrLocal = _legacy.IsManagedCode(address, new(ref isManagedLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pIsManaged.Value == isManagedLocal, $"cDAC: {pIsManaged.Value}, DAC: {isManagedLocal}");
            }
        }
#endif
        return hr;
    }

    public int GetCompilerFlags(ulong vmAssembly, DacNullableByRef<Interop.BOOL> pfAllowJITOpts, DacNullableByRef<Interop.BOOL> pfEnableEnC)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pfAllowJITOpts.Value = Interop.BOOL.FALSE;
        pfEnableEnC.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
            Contracts.ModuleFlags flags = loader.GetFlags(handle);
            pfAllowJITOpts.Value = (flags & Contracts.ModuleFlags.JitOptimizationDisabled) == 0
                ? Interop.BOOL.TRUE
                : Interop.BOOL.FALSE;
            pfEnableEnC.Value = (flags & Contracts.ModuleFlags.EditAndContinue) != 0
                ? Interop.BOOL.TRUE
                : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL allowJITOptsLocal = default;
            Interop.BOOL enableEnCLocal = default;
            int hrLocal = _legacy.GetCompilerFlags(vmAssembly, new(ref allowJITOptsLocal), new(ref enableEnCLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pfAllowJITOpts.Value == allowJITOptsLocal, $"cDAC: {pfAllowJITOpts.Value}, DAC: {allowJITOptsLocal}");
                Debug.Assert(pfEnableEnC.Value == enableEnCLocal, $"cDAC: {pfEnableEnC.Value}, DAC: {enableEnCLocal}");
            }
        }
#endif
        return hr;
    }

    public int SetCompilerFlags(ulong vmAssembly, Interop.BOOL fAllowJitOpts, Interop.BOOL fEnableEnC)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));

            DACF debuggerInfoBits = loader.GetDebuggerInfoBits(handle);
            DACF controlFlags = debuggerInfoBits & ~(DACF.DACF_ALLOW_JIT_OPTS | DACF.DACF_ENC_ENABLED);
            controlFlags &= DACF.DACF_CONTROL_FLAGS_MASK;

            if (fAllowJitOpts != Interop.BOOL.FALSE)
            {
                controlFlags |= DACF.DACF_ALLOW_JIT_OPTS;
            }

            if (fEnableEnC != Interop.BOOL.FALSE)
            {
                bool fIgnorePdbs = (debuggerInfoBits & DACF.DACF_IGNORE_PDBS) != 0;
                bool canSetEnC = (loader.GetFlags(handle) & Contracts.ModuleFlags.EncCapable) != 0 && !CORProfilerPresent() && fIgnorePdbs;
                if (canSetEnC)
                {
                    controlFlags |= DACF.DACF_ENC_ENABLED;
                }
                else
                {
                    hr = CorDbgHResults.CORDBG_S_NOT_ALL_BITS_SET;
                }
            }

            loader.SetDebuggerInfoBits(handle, controlFlags);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.SetCompilerFlags(vmAssembly, fAllowJitOpts, fEnableEnC);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int EnumerateAssembliesInAppDomain(ulong vmAppDomain, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<ulong>? cdacAssemblies = _legacy is not null ? new() : null;
#endif
        try
        {
            if (fpCallback == 0)
            {
                throw new ArgumentNullException(nameof(fpCallback));
            }

            if (vmAppDomain == 0)
            {
                return hr;
            }

            Contracts.ILoader loader = _target.Contracts.Loader;
            foreach (Contracts.ModuleHandle handle in loader.GetModuleHandles(
                new TargetPointer(vmAppDomain),
                AssemblyIterationFlags.IncludeLoading | AssemblyIterationFlags.IncludeLoaded | AssemblyIterationFlags.IncludeExecution))
            {
                TargetPointer assembly = loader.GetAssembly(handle);
                ((delegate* unmanaged<ulong, nint, void>)fpCallback)(assembly.Value, pUserData);
#if DEBUG
                cdacAssemblies?.Add(assembly.Value);
#endif
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && fpCallback != 0)
        {
            List<ulong> dacAssemblies = new();
            GCHandle dacHandle = GCHandle.Alloc(dacAssemblies);
            try
            {
                int hrLocal = _legacy.EnumerateAssembliesInAppDomain(vmAppDomain, (nint)(delegate* unmanaged<ulong, nint, void>)&CollectEnumerationCallback, GCHandle.ToIntPtr(dacHandle));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                {
                    Debug.Assert(
                        cdacAssemblies!.SequenceEqual(dacAssemblies),
                        $"Assembly enumeration mismatch - "
                        + $"cDAC: [{string.Join(",", cdacAssemblies!.Select(a => $"0x{a:x}"))}], "
                        + $"DAC: [{string.Join(",", dacAssemblies.Select(a => $"0x{a:x}"))}]");
                }
            }
            finally
            {
                dacHandle.Free();
            }
        }
#endif
        return hr;
    }

    public int RequestSyncAtEvent()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            _target.Contracts.Debugger.RequestSyncAtEvent();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.RequestSyncAtEvent();
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int SetSendExceptionsOutsideOfJMC(Interop.BOOL sendExceptionsOutsideOfJMC)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            _target.Contracts.Debugger.SetSendExceptionsOutsideOfJMC(sendExceptionsOutsideOfJMC != Interop.BOOL.FALSE);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.SetSendExceptionsOutsideOfJMC(sendExceptionsOutsideOfJMC);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int MarkDebuggerAttachPending()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IDebugger debugger = _target.Contracts.Debugger;
            if (debugger.TryGetDebuggerData(out _))
            {
                debugger.MarkDebuggerAttachPending();
            }
            else
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_NOTREADY)!;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.MarkDebuggerAttachPending();
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    public int MarkDebuggerAttached(Interop.BOOL fAttached)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IDebugger debugger = _target.Contracts.Debugger;
            if (debugger.TryGetDebuggerData(out _))
            {
                debugger.MarkDebuggerAttached(fAttached != Interop.BOOL.FALSE);
            }
            else if (fAttached != Interop.BOOL.FALSE)
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_NOTREADY)!;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.MarkDebuggerAttached(fAttached);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    // EXCEPTION_MAXIMUM_PARAMETERS from the Windows SDK.
    private const int ExceptionMaximumParameters = 15;

    // Full size of a native EXCEPTION_RECORD for the target's pointer size: the header
    // (two DWORDs + two pointers + NumberParameters DWORD, aligned up to the pointer size)
    // followed by the fixed ExceptionInformation[EXCEPTION_MAXIMUM_PARAMETERS] array.
    private static int ExceptionRecordFullSize(int ptrSize)
    {
        int unaligned = sizeof(uint) + sizeof(uint) + ptrSize + ptrSize + sizeof(uint);
        int header = (unaligned + (ptrSize - 1)) & ~(ptrSize - 1);
        return header + (ExceptionMaximumParameters * ptrSize);
    }

    public int Hijack(ulong vmThread, uint dwThreadId, nint pRecord, nint pOriginalContext, uint cbSizeContext, int reason, nint pUserData, DacNullableByRef<ulong> pRemoteContextAddr)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Hijack mutates live target state (it writes to the thread's stack and sets the thread context).
        // It therefore cannot be cross-checked against the legacy implementation in DEBUG builds.
        // See https://github.com/dotnet/runtime/blob/0d1a20fb14109f277df06ebee3f83c964f9dcc61/src/coreclr/debug/daccess/dacdbiimpl.cpp#L4907 for more algorithm detail.
        int hr = HResults.S_OK;
        try
        {
            // Read the thread's current context.
            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            byte[] contextBuffer = new byte[ctx.Size];
            if (!_target.TryGetThreadContext(dwThreadId, ctx.AllContextFlags, contextBuffer))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            // If the caller requested it, copy back the original (pre-hijack) context.
            if (pOriginalContext != 0)
            {
                if (cbSizeContext != contextBuffer.Length)
                    throw Marshal.GetExceptionForHR(HResults.E_INVALIDARG)!;
                contextBuffer.AsSpan().CopyTo(new Span<byte>((void*)pOriginalContext, (int)cbSizeContext));
            }

            byte[]? recordBytes = null;
            if (pRecord != 0)
            {
                int recordSize = ExceptionRecordFullSize(_target.PointerSize);
                recordBytes = new byte[recordSize];
                new ReadOnlySpan<byte>((void*)pRecord, recordSize).CopyTo(recordBytes);
            }

            TargetPointer espContext = _target.Contracts.Debugger.PrepareExceptionHijack(
                contextBuffer,
                new TargetPointer(vmThread),
                recordBytes,
                reason,
                new TargetPointer((ulong)pUserData));

            if (!pRemoteContextAddr.IsNullRef)
                pRemoteContextAddr.Value = espContext.Value;

            // Commit the modified context to the thread.
            if (!_target.TrySetThreadContext(dwThreadId, contextBuffer))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        return hr;
    }

    public int EnumerateThreads(nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<ulong>? cdacThreads = _legacy is not null ? new() : null;
#endif
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));
            Contracts.IThread threadContract = _target.Contracts.Thread;
            Contracts.ThreadStoreData threadStore = threadContract.GetThreadStoreData();
            TargetPointer currentThread = threadStore.FirstThread;
            while (currentThread != TargetPointer.Null)
            {
                Contracts.ThreadData threadData = threadContract.GetThreadData(currentThread);
                // Match native: skip stopped and unstarted threads
                if ((threadData.State & (Contracts.ThreadState.Stopped | Contracts.ThreadState.Unstarted)) == 0)
                {
                    ((delegate* unmanaged<ulong, nint, void>)fpCallback)(currentThread.Value, pUserData);
#if DEBUG
                    cdacThreads?.Add(currentThread.Value);
#endif
                }
                currentThread = threadData.NextThread;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            List<ulong> dacThreads = new();
            GCHandle dacHandle = GCHandle.Alloc(dacThreads);
            int hrLocal = _legacy.EnumerateThreads((nint)(delegate* unmanaged<ulong, nint, void>)&CollectEnumerationCallback, GCHandle.ToIntPtr(dacHandle));
            dacHandle.Free();
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(
                    cdacThreads!.SequenceEqual(dacThreads),
                    $"Thread enumeration mismatch - cDAC: [{string.Join(",", cdacThreads!.Select(t => $"0x{t:x}"))}], DAC: [{string.Join(",", dacThreads.Select(t => $"0x{t:x}"))}]");
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [UnmanagedCallersOnly]
    private static void CollectEnumerationCallback(ulong value, nint pUserData)
    {
        GCHandle handle = GCHandle.FromIntPtr(pUserData);
        ((List<ulong>)handle.Target!).Add(value);
    }
#endif

    public int IsThreadMarkedDead(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            pResult.Value = (threadData.State & Contracts.ThreadState.Stopped) != 0 ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsThreadMarkedDead(vmThread, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetThreadHandle(ulong vmThread, DacNullableByRef<nint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            pRetVal.Value = (nint)threadData.ThreadHandle.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            nint retValLocal = 0;
            int hrLocal = _legacy.GetThreadHandle(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {(nuint)pRetVal.Value:x}, DAC: {(nuint)retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetThreadObject(ulong vmThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            if ((threadData.State & (Contracts.ThreadState.Stopped | Contracts.ThreadState.Unstarted | Contracts.ThreadState.Detached)) != 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_BAD_THREAD_STATE)!;

            pRetVal.Value = threadData.ExposedObjectHandle.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetThreadObject(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetThreadAllocInfo(ulong vmThread, DacNullableByRef<DacDbiThreadAllocInfo> pThreadAllocInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TargetPointer threadPtr = new TargetPointer(vmThread);
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(threadPtr);
            _target.Contracts.Thread.GetThreadAllocContext(threadPtr, out long allocBytes, out long allocBytesLoh);

            ulong limit = threadData.AllocContextLimit.Value;
            ulong pointer = threadData.AllocContextPointer.Value;
            pThreadAllocInfo.Value.allocBytesSOH = (ulong)allocBytes - (limit - pointer);
            pThreadAllocInfo.Value.allocBytesUOH = (ulong)allocBytesLoh;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiThreadAllocInfo allocInfoLocal = default;
            int hrLocal = _legacy.GetThreadAllocInfo(vmThread, new(ref allocInfoLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pThreadAllocInfo.Value.allocBytesSOH == allocInfoLocal.allocBytesSOH, $"cDAC: {pThreadAllocInfo.Value.allocBytesSOH}, DAC: {allocInfoLocal.allocBytesSOH}");
                Debug.Assert(pThreadAllocInfo.Value.allocBytesUOH == allocInfoLocal.allocBytesUOH, $"cDAC: {pThreadAllocInfo.Value.allocBytesUOH}, DAC: {allocInfoLocal.allocBytesUOH}");
            }
        }
#endif
        return hr;
    }

    public int SetDebugState(ulong vmThread, int debugState)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TargetPointer threadPtr = new TargetPointer(vmThread);

            if (debugState == (int)CorDebugThreadState.ThreadSuspend)
            {
                _target.Contracts.Thread.SetDebuggerControlledThreadState(threadPtr, Contracts.DebuggerControlledThreadState.UserSuspend);
            }
            else if (debugState == (int)CorDebugThreadState.ThreadRun)
            {
                _target.Contracts.Thread.ResetDebuggerControlledThreadState(threadPtr, Contracts.DebuggerControlledThreadState.UserSuspend);
            }
            else
            {
                throw new ArgumentException("Invalid debug state value.", nameof(debugState));
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.SetDebugState(vmThread, debugState);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int HasUnhandledException(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            pResult.Value = threadData.HasUnhandledException ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.HasUnhandledException(vmThread, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetUserState(ulong vmThread, DacNullableByRef<int> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = default;
            CorDebugUserState partialState = default;
            hr = GetPartialUserState(vmThread, new(ref partialState));
            if (hr != HResults.S_OK)
                throw Marshal.GetExceptionForHR(hr)!;

            CorDebugUserState result = partialState;

            TargetPointer threadPtr = new TargetPointer(vmThread);
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(threadPtr);

            IPlatformAgnosticContext context = IPlatformAgnosticContext.GetContextForPlatform(_target);
            byte[] contextBytes = _target.Contracts.StackWalk.GetContext(threadData, ThreadContextSource.Debugger, context.FullContextFlags);
            context.FillFromBuffer(contextBytes);
            if (!_target.Contracts.ExecutionManager.IsGcSafe(context.InstructionPointer))
                result |= CorDebugUserState.USER_UNSAFE_POINT;

            pRetVal.Value = (int)result;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int retValLocal = default;
            int hrLocal = _legacy.GetUserState(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetPartialUserState(ulong vmThread, DacNullableByRef<CorDebugUserState> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = default;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer threadPtr = new TargetPointer(vmThread);
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(threadPtr);
            Contracts.ThreadState threadState = threadData.State;

            CorDebugUserState result = default;
            if ((threadState & Contracts.ThreadState.Background) != 0)
                result |= CorDebugUserState.USER_BACKGROUND;

            if ((threadState & Contracts.ThreadState.Unstarted) != 0)
                result |= CorDebugUserState.USER_UNSTARTED;

            if ((threadState & Contracts.ThreadState.Stopped) != 0)
                result |= CorDebugUserState.USER_STOPPED;

            if ((threadState & Contracts.ThreadState.WaitSleepJoin) != 0)
                result |= CorDebugUserState.USER_WAIT_SLEEP_JOIN;

            if ((threadState & Contracts.ThreadState.ThreadPoolWorker) != 0)
                result |= CorDebugUserState.USER_THREADPOOL;

            pRetVal.Value = result;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            CorDebugUserState retValLocal = default;
            int hrLocal = _legacy.GetPartialUserState(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetConnectionID(ulong vmThread, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
#if DEBUG
        if (_legacy is not null)
        {
            uint retValLocal = default;
            int hrLocal = _legacy.GetConnectionID(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetTaskID(ulong vmThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetTaskID(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int TryGetVolatileOSThreadID(ulong vmThread, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            uint osId = (uint)threadData.OSId.Value;
            // Match native: SWITCHED_OUT_FIBER_OSID (0xbaadf00d) means thread is switched out
            const uint SWITCHED_OUT_FIBER_OSID = 0xbaadf00d;
            pRetVal.Value = osId == SWITCHED_OUT_FIBER_OSID ? 0 : osId;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint retValLocal = default;
            int hrLocal = _legacy.TryGetVolatileOSThreadID(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetUniqueThreadID(ulong vmThread, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            pRetVal.Value = (uint)threadData.OSId.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint retValLocal = default;
            int hrLocal = _legacy.GetUniqueThreadID(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetCurrentException(ulong vmThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer threadPtr = new TargetPointer(vmThread);
            TargetPointer exceptionHandle = _target.Contracts.Thread.GetCurrentExceptionHandle(threadPtr);
            if (exceptionHandle == TargetPointer.Null)
            {
                ThreadData data = _target.Contracts.Thread.GetThreadData(threadPtr);
                if (data.LastThrownObjectIsUnhandled)
                    exceptionHandle = data.LastThrownObjectHandle;
            }
            pRetVal.Value = exceptionHandle.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetCurrentException(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetObjectForCCW(ulong ccwPtr, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer objectHandle = TargetPointer.Null;
            TargetPointer ccwAddress = new(ccwPtr);
            bool comWrappersSuccess = false;

            if (_target.Contracts.TryGetContract<IComWrappers>(out IComWrappers? comWrappers))
            {
                TargetPointer managedObjectWrapper = comWrappers.GetManagedObjectWrapperFromCCW(ccwAddress);
                if (managedObjectWrapper != TargetPointer.Null)
                {
                    comWrappersSuccess = _target.TryReadPointer(managedObjectWrapper, out objectHandle);
                }
            }

            if (!comWrappersSuccess && _target.Contracts.TryGetContract<IBuiltInCOM>(out IBuiltInCOM? builtInCOM))
            {
                TargetPointer ccw = builtInCOM.GetCCWFromInterfacePointer(ccwAddress);
                if (ccw == TargetPointer.Null)
                {
                    ccw = ccwAddress;
                }
                ccw = builtInCOM.GetStartWrapper(ccw);
                objectHandle = builtInCOM.GetObjectHandle(ccw);
            }

            pRetVal.Value = objectHandle.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetObjectForCCW(ccwPtr, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetCurrentCustomDebuggerNotification(ulong vmThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            pRetVal.Value = threadData.CurrentCustomDebuggerNotificationHandle.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetCurrentCustomDebuggerNotification(vmThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetCurrentAppDomain(DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer defaultAppDomain = _target.Contracts.Loader.GetAppDomain();
            pRetVal.Value = defaultAppDomain;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetCurrentAppDomain(new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int ResolveAssembly(ulong vmScope, uint tkAssemblyRef, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle scopeModule = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmScope));
            TargetPointer referencedModule = loader.GetModuleLookupMapElement(
                scopeModule,
                ModuleLookupMapKind.ManifestModuleReferences,
                tkAssemblyRef,
                out _);
            if (referencedModule != TargetPointer.Null)
            {
                Contracts.ModuleHandle referencedModuleHandle = loader.GetModuleHandleFromModulePtr(referencedModule);
                pRetVal.Value = loader.GetAssembly(referencedModuleHandle).Value;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.ResolveAssembly(vmScope, tkAssemblyRef, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetNativeCodeSequencePointsAndVarInfo(ulong vmMethodDesc, ulong startAddress, Interop.BOOL fCodeAvailable, DacNullableByRef<uint> pFixedArgCount, nint fpVarInfoCallback, nint fpSeqPointCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Fully materialize both arrays before invoking any callback to avoid delivering partial results on failure.
        List<NativeVarInfo> cdacVarInfos = new();
        List<DbiOffsetMapping> cdacSeqPoints = new();
        int hr = HResults.S_OK;
        if (!pFixedArgCount.IsNullRef)
            pFixedArgCount.Value = 0;
        try
        {
            Debug.Assert(vmMethodDesc != 0, $"vmMethodDesc is null");
            Debug.Assert(fCodeAvailable != 0, $"fCodeAvailable is false");

            Contracts.IDebugInfo debugInfo = _target.Contracts.DebugInfo;
            TargetCodePointer codePointer = new TargetCodePointer(startAddress);

            if (!pFixedArgCount.IsNullRef)
                pFixedArgCount.Value = GetArgCount(vmMethodDesc);

            bool hasDebugInfo = debugInfo.HasDebugInfo(codePointer);
            if (!hasDebugInfo && (fpVarInfoCallback != 0 || fpSeqPointCallback != 0))
            {
                hr = HResults.E_FAIL;
            }

            if (fpVarInfoCallback != 0 && hasDebugInfo)
            {
                IEnumerable<DebugVarInfo> varInfos = debugInfo.GetMethodVarInfo(codePointer, out _);
                foreach (DebugVarInfo varInfo in varInfos)
                {
                    cdacVarInfos.Add(ConvertToNativeVarInfo(varInfo));
                }
            }

            if (fpSeqPointCallback != 0 && hasDebugInfo)
            {
                IEnumerable<Contracts.OffsetMapping> sequencePoints = debugInfo.GetMethodNativeMap(codePointer, preferUninstrumented: true, out _);
                foreach (Contracts.OffsetMapping mapping in sequencePoints)
                {
                    cdacSeqPoints.Add(ConvertToDbiOffsetMapping(mapping));
                }
            }

            foreach (NativeVarInfo nvi in cdacVarInfos)
            {
                NativeVarInfo entry = nvi;
                ((delegate* unmanaged<NativeVarInfo*, void*, void>)fpVarInfoCallback)(&entry, (void*)pUserData);
            }

            foreach (DbiOffsetMapping mapping in cdacSeqPoints)
            {
                DbiOffsetMapping entry = mapping;
                ((delegate* unmanaged<DbiOffsetMapping*, void*, void>)fpSeqPointCallback)(&entry, (void*)pUserData);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ValidateNativeCodeInfoAgainstLegacy(
                vmMethodDesc, startAddress, fCodeAvailable,
                pFixedArgCount, cdacVarInfos, cdacSeqPoints, hr,
                varInfoRequested: fpVarInfoCallback != 0,
                seqPointsRequested: fpSeqPointCallback != 0);
        }
#endif
        return hr;
    }

    public int GetManagedStoppedContext(ulong vmThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = 0;
            Contracts.IThread threadContract = _target.Contracts.Thread;
            Contracts.ThreadData threadData = threadContract.GetThreadData(vmThread);

            if (!threadData.IsInteropDebuggingHijacked)
            {
                TargetPointer filterContext = threadData.DebuggerFilterContext;
                if (filterContext != TargetPointer.Null)
                {
                    pRetVal.Value = filterContext.Value;
                }
                else
                {
                    IStackWalk sw = _target.Contracts.StackWalk;
                    TargetPointer redirectedContext = sw.GetRedirectedContextPointer(threadData);
                    if (redirectedContext != TargetPointer.Null)
                    {
                        pRetVal.Value = redirectedContext.Value;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong pRetValLocal = default;
            int hrLocal = _legacy.GetManagedStoppedContext(vmThread, new(ref pRetValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == pRetValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {pRetValLocal:x}");
        }
#endif
        return hr;
    }

    private void SeedHandleFromNativeContext(StackWalkHandleData handleData, ContextBuffer contextBuffer, bool isFirst)
    {
        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.pContextBytes == 0 || contextBuffer.contextSize < expectedContextSize)
            throw new ArgumentException("The context buffer is invalid.", nameof(contextBuffer));

        byte[] contextBuf = new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize).ToArray();
        handleData.Reset(contextBuf, isFirst);
    }

#if DEBUG
    private string DescribeContextDiff(ReadOnlySpan<byte> cdac, ReadOnlySpan<byte> legacy)
    {
        System.Text.StringBuilder sb = new();
        sb.Append("CONTEXT byte mismatch (cdac vs legacy):");
        int diffs = 0;
        for (int i = 0; i < cdac.Length && diffs < 16; i++)
        {
            if (cdac[i] != legacy[i])
            {
                sb.Append($" @0x{i:X3} cdac=0x{cdac[i]:X2} dac=0x{legacy[i]:X2};");
                diffs++;
            }
        }

        try
        {
            IPlatformAgnosticContext cdacCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            IPlatformAgnosticContext dacCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            cdacCtx.FillFromBuffer(new Span<byte>(cdac.ToArray()));
            dacCtx.FillFromBuffer(new Span<byte>(legacy.ToArray()));
            sb.Append($" | flags cdac=0x{cdacCtx.RawContextFlags:X8} dac=0x{dacCtx.RawContextFlags:X8}");
            sb.Append($" | IP   cdac=0x{cdacCtx.InstructionPointer.Value:X16} dac=0x{dacCtx.InstructionPointer.Value:X16}");
            sb.Append($" | SP   cdac=0x{cdacCtx.StackPointer.Value:X16} dac=0x{dacCtx.StackPointer.Value:X16}");
            sb.Append($" | FP   cdac=0x{cdacCtx.FramePointer.Value:X16} dac=0x{dacCtx.FramePointer.Value:X16}");
        }
        catch (System.Exception ex)
        {
            sb.Append($" | (decode failed: {ex.GetType().Name}: {ex.Message})");
        }

        return sb.ToString();
    }
#endif

    public int CreateStackWalk(ulong vmThread, ContextBuffer contextBuffer, DacNullableByRef<nuint> ppSFIHandle)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (ppSFIHandle.IsNullRef)
            return HResults.E_POINTER;
        ppSFIHandle.Value = 0;
        if (contextBuffer.pContextBytes == 0)
            return HResults.E_POINTER;
        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.contextSize < expectedContextSize)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        StackWalkHandleData? handleData = null;
        try
        {
            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            uint allFlags = ctx.AllContextFlags;
            ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            byte[] seedContext = _target.Contracts.StackWalk.GetContext(threadData, ThreadContextSource.Debugger, allFlags);
            seedContext.AsSpan().CopyTo(new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize));

            handleData = new StackWalkHandleData(_target.Contracts.StackWalk, threadData);
            SeedHandleFromNativeContext(handleData, contextBuffer, isFirst: true);
            ppSFIHandle.Value = handleData.GetHandle();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        // Mirror the create onto the legacy DBI
        if (_legacy is not null)
        {
            nuint legacyHandle = 0;
            byte* pLocal = (byte*)NativeMemory.AlignedAlloc(expectedContextSize, 16);
            try
            {
                new Span<byte>(pLocal, (int)expectedContextSize).Clear();
                ContextBuffer legacyContext = new() { pContextBytes = (nint)pLocal, contextSize = expectedContextSize };
                int hrLocal = _legacy.CreateStackWalk(vmThread, legacyContext, new(ref legacyHandle));
                Debug.ValidateHResult(hr, hrLocal);

                if (hr == HResults.S_OK && hrLocal == HResults.S_OK)
                {
#if DEBUG
                    ReadOnlySpan<byte> cdacBytes = new((void*)contextBuffer.pContextBytes, (int)expectedContextSize);
                    ReadOnlySpan<byte> legacyBytes = new(pLocal, (int)expectedContextSize);
                    if (!cdacBytes.SequenceEqual(legacyBytes))
                        Debug.Fail(DescribeContextDiff(cdacBytes, legacyBytes));
#endif
                    if (handleData is not null)
                        handleData.LegacyHandle = legacyHandle;
                }
                else if (hrLocal == HResults.S_OK)
                {
                    _legacy.DeleteStackWalk(legacyHandle);
                }
            }
            finally
            {
                NativeMemory.AlignedFree(pLocal);
            }
        }
        return hr;
    }

    public int DeleteStackWalk(nuint ppSFIHandle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (ppSFIHandle == 0)
            return HResults.S_OK;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)ppSFIHandle);
            if (gcHandle.Target is not StackWalkHandleData handleData)
                throw new ArgumentException("Invalid stack walk handle", nameof(ppSFIHandle));
            legacyHandle = handleData.LegacyHandle;
            handleData.Dispose();
            gcHandle.Free();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        if (_legacy is not null && legacyHandle != 0)
        {
            int hrLocal = _legacy.DeleteStackWalk(legacyHandle);
            Debug.ValidateHResult(hr, hrLocal);
        }
        return hr;
    }

    public int GetStackWalkCurrentContext(nuint pSFIHandle, ContextBuffer contextBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pSFIHandle == 0)
            return HResults.E_INVALIDARG;
        if (contextBuffer.pContextBytes == 0)
            return HResults.E_POINTER;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.contextSize < expectedContextSize)
            return HResults.E_INVALIDARG;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)pSFIHandle);
            if (gcHandle.Target is not StackWalkHandleData handleData)
                throw new ArgumentException("Invalid stack walk handle", nameof(pSFIHandle));
            legacyHandle = handleData.LegacyHandle;

            if (handleData.IsValid)
            {
                byte[] context = GetCurrentContextBytes(handleData.Current!);
                context.AsSpan().CopyTo(new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize));
            }
            else
            {
                hr = HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && legacyHandle != 0)
        {
            byte* pLocal = (byte*)NativeMemory.AlignedAlloc(expectedContextSize, 16);
            try
            {
                new Span<byte>(pLocal, (int)expectedContextSize).Clear();
                ContextBuffer legacyContext = new() { pContextBytes = (nint)pLocal, contextSize = expectedContextSize };
                int hrLocal = _legacy.GetStackWalkCurrentContext(legacyHandle, legacyContext);
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                {
                    ReadOnlySpan<byte> cdacBytes = new((void*)contextBuffer.pContextBytes, (int)expectedContextSize);
                    ReadOnlySpan<byte> legacyBytes = new(pLocal, (int)expectedContextSize);
                    if (!cdacBytes.SequenceEqual(legacyBytes))
                        Debug.Fail(DescribeContextDiff(cdacBytes, legacyBytes));
                }
            }
            finally
            {
                NativeMemory.AlignedFree(pLocal);
            }
        }
#endif
        return hr;
    }

    public int SetStackWalkCurrentContext(ulong vmThread, nuint pSFIHandle, int flag, ContextBuffer contextBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pSFIHandle == 0)
            return HResults.E_INVALIDARG;
        if (contextBuffer.pContextBytes == 0)
            return HResults.E_POINTER;
        if (contextBuffer.contextSize < IPlatformAgnosticContext.GetContextForPlatform(_target).Size)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)pSFIHandle);
            if (gcHandle.Target is not StackWalkHandleData handleData)
                throw new ArgumentException("Invalid stack walk handle", nameof(pSFIHandle));
            legacyHandle = handleData.LegacyHandle;

            SeedHandleFromNativeContext(handleData, contextBuffer, isFirst: flag == (int)CorDebugSetContextFlags.SET_CONTEXT_FLAG_ACTIVE_FRAME);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        // Mirror to the legacy DBI for validation so its walker tracks the cDAC walker.
        if (_legacy is not null && legacyHandle != 0)
        {
            int hrLocal = _legacy.SetStackWalkCurrentContext(vmThread, legacyHandle, flag, contextBuffer);
            Debug.ValidateHResult(hr, hrLocal);
        }
        return hr;
    }

    public int UnwindStackWalkFrame(nuint pSFIHandle, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pSFIHandle == 0)
            return HResults.E_INVALIDARG;
        if (pResult.IsNullRef)
            return HResults.E_POINTER;

        pResult.Value = Interop.BOOL.FALSE;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)pSFIHandle);
            if (gcHandle.Target is not StackWalkHandleData handleData)
                throw new ArgumentException("Invalid stack walk handle", nameof(pSFIHandle));
            legacyHandle = handleData.LegacyHandle;

            // If the walker is already invalid, treat as end-of-stack.
            if (!handleData.IsValid)
            {
                pResult.Value = Interop.BOOL.FALSE;
            }
            else
            {
                handleData.Advance();

                bool atEndOfStack = !handleData.IsValid;
                pResult.Value = atEndOfStack ? Interop.BOOL.FALSE : Interop.BOOL.TRUE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        // Mirror to the legacy DBI for validation so its walker tracks the cDAC walker.
        if (_legacy is not null && legacyHandle != 0)
        {
            Interop.BOOL localResult = default;
            int hrLocal = _legacy.UnwindStackWalkFrame(legacyHandle, new(ref localResult));
            Debug.ValidateHResult(hr, hrLocal);
#if DEBUG
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pResult.Value == localResult, $"cDAC: {pResult.Value}, DAC: {localResult}");
            }
#endif
        }
        return hr;
    }

    public int CheckContext(ulong vmThread, ContextBuffer contextBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (contextBuffer.pContextBytes == 0)
            return HResults.E_POINTER;

        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.contextSize < expectedContextSize)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        try
        {
            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            ctx.FillFromBuffer(new Span<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size));

            if ((ctx.RawContextFlags & ctx.ContextControlFlags) != 0)
            {
                _target.Contracts.Thread.GetStackLimitData(new TargetPointer(vmThread), out TargetPointer stackBase, out TargetPointer stackLimit, out _);
                TargetPointer sp = ctx.StackPointer;
                if (sp < stackLimit || stackBase <= sp)
                {
                    hr = CorDbgHResults.CORDBG_E_NON_MATCHING_CONTEXT;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.CheckContext(vmThread, contextBuffer);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int GetStackWalkCurrentFrameInfo(nuint pSFIHandle, nint pFrameData, DacNullableByRef<FrameType> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pSFIHandle == 0)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        FrameType ftResult = FrameType.Invalid;
#if DEBUG
        bool haveFrameInfo = false;
        bool isInterrupted = false;
#endif
        try
        {
            pRetVal.Value = FrameType.Invalid;
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)pSFIHandle);
            if (gcHandle.Target is not StackWalkHandleData handleData)
                throw new ArgumentException("Invalid stack walk handle", nameof(pSFIHandle));
            legacyHandle = handleData.LegacyHandle;

            if (!handleData.IsValid)
            {
                ftResult = FrameType.AtEndOfStack;
            }
            else
            {
                IStackDataFrameHandle handle = handleData.Current;
                bool initFrameData = false;
                switch (handle.State)
                {
                    case StackWalkState.Frameless:
                        ftResult = FrameType.ManagedStackFrame;
                        initFrameData = true;
                        break;
                    case StackWalkState.InitialNativeContext:
                    case StackWalkState.NativeMarker:
                        TargetCodePointer controlPC = _target.Contracts.StackWalk.GetInstructionPointer(handle);
                        if (_target.Contracts.Debugger.GetHijackKind(controlPC) != HijackKind.None)
                        {
                            ftResult = FrameType.NativeRuntimeUnwindableStackFrame;
                            initFrameData = true;
                        }
                        else
                        {
                            ftResult = FrameType.NativeStackFrame;
                        }
                        break;
                    default:
                        ftResult = FrameType.Invalid;
                        break;
                }

                if (initFrameData && pFrameData != 0)
                {
#if DEBUG
                    haveFrameInfo = true;
                    isInterrupted = handle.IsInterrupted;
#endif
                    InitFrameData(handle, ftResult, pFrameData);
                }
            }

            pRetVal.Value = ftResult;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && legacyHandle != 0)
        {
            uint contextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
            byte* pLegacyCtx = (byte*)NativeMemory.AlignedAlloc(contextSize, 16);
            try
            {
                new Span<byte>(pLegacyCtx, (int)contextSize).Clear();
                Debugger_STRData legacyData = default;
                legacyData.ctx = new ContextBuffer { pContextBytes = (nint)pLegacyCtx, contextSize = contextSize };
                FrameType legacyRetVal = FrameType.Invalid;
                int hrLocal = _legacy.GetStackWalkCurrentFrameInfo(legacyHandle, (nint)(&legacyData), new(ref legacyRetVal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                {
                    Debug.Assert(ftResult == legacyRetVal, $"FrameType mismatch - cDAC: {ftResult}, DAC: {legacyRetVal}");
                    if (haveFrameInfo && pFrameData != 0)
                    {
                        Debugger_STRData* pcdac = (Debugger_STRData*)pFrameData;
                        Debug.Assert(pcdac->fp == legacyData.fp, $"fp mismatch - cDAC: 0x{pcdac->fp:x}, DAC: 0x{legacyData.fp:x}");
                        Debug.Assert(pcdac->vmCurrentAppDomainToken == legacyData.vmCurrentAppDomainToken, $"appDomain mismatch - cDAC: 0x{pcdac->vmCurrentAppDomainToken:x}, DAC: 0x{legacyData.vmCurrentAppDomainToken:x}");
                        Debug.Assert(pcdac->eType == legacyData.eType, $"eType mismatch - cDAC: {pcdac->eType}, DAC: {legacyData.eType}");

                        if (pcdac->ctx.pContextBytes != 0)
                        {
                            ReadOnlySpan<byte> cctx = new((void*)pcdac->ctx.pContextBytes, (int)contextSize);
                            ReadOnlySpan<byte> lctx = new(pLegacyCtx, (int)contextSize);
                            if (!cctx.SequenceEqual(lctx))
                                Debug.Fail(DescribeContextDiff(cctx, lctx));
                        }

                        if (ftResult == FrameType.ManagedStackFrame)
                        {
                            DebuggerIPCE_STRData_MethodFrame cv = pcdac->v;
                            DebuggerIPCE_STRData_MethodFrame lv = legacyData.v;
                            Debug.Assert(cv.mapping == lv.mapping, $"mapping mismatch - cDAC: {cv.mapping}, DAC: {lv.mapping}");
                            Debug.Assert(cv.fVarArgs == lv.fVarArgs, $"fVarArgs mismatch - cDAC: {cv.fVarArgs}, DAC: {lv.fVarArgs}");
                            Debug.Assert(cv.fNoMetadata == lv.fNoMetadata, $"fNoMetadata mismatch - cDAC: {cv.fNoMetadata}, DAC: {lv.fNoMetadata}");
                            Debug.Assert(cv.taAmbientESP == lv.taAmbientESP, $"taAmbientESP mismatch - cDAC: 0x{cv.taAmbientESP:x}, DAC: 0x{lv.taAmbientESP:x}");
                            Debug.Assert(cv.exactGenericArgsToken == lv.exactGenericArgsToken, $"exactGenericArgsToken mismatch - cDAC: 0x{cv.exactGenericArgsToken:x}, DAC: 0x{lv.exactGenericArgsToken:x}");
                            Debug.Assert(cv.dwExactGenericArgsTokenIndex == lv.dwExactGenericArgsTokenIndex, $"dwExactGenericArgsTokenIndex mismatch - cDAC: 0x{cv.dwExactGenericArgsTokenIndex:x}, DAC: 0x{lv.dwExactGenericArgsTokenIndex:x}");
                            Debug.Assert(cv.funcData.funcMetadataToken == lv.funcData.funcMetadataToken, $"funcMetadataToken mismatch - cDAC: 0x{cv.funcData.funcMetadataToken:x}, DAC: 0x{lv.funcData.funcMetadataToken:x}");
                            Debug.Assert(cv.funcData.vmAssembly == lv.funcData.vmAssembly, $"vmAssembly mismatch - cDAC: 0x{cv.funcData.vmAssembly:x}, DAC: 0x{lv.funcData.vmAssembly:x}");
                            Debug.Assert(cv.jitFuncData.nativeStartAddressPtr == lv.jitFuncData.nativeStartAddressPtr, $"nativeStartAddressPtr mismatch - cDAC: 0x{cv.jitFuncData.nativeStartAddressPtr:x}, DAC: 0x{lv.jitFuncData.nativeStartAddressPtr:x}");
                            Debug.Assert(cv.jitFuncData.nativeOffset == lv.jitFuncData.nativeOffset, $"nativeOffset mismatch - cDAC: 0x{cv.jitFuncData.nativeOffset:x}, DAC: 0x{lv.jitFuncData.nativeOffset:x}");
                            Debug.Assert(cv.jitFuncData.vmNativeCodeMethodDescToken == lv.jitFuncData.vmNativeCodeMethodDescToken, $"vmNativeCodeMethodDescToken mismatch - cDAC: 0x{cv.jitFuncData.vmNativeCodeMethodDescToken:x}, DAC: 0x{lv.jitFuncData.vmNativeCodeMethodDescToken:x}");
                            Debug.Assert(cv.jitFuncData.fIsFilterFrame == lv.jitFuncData.fIsFilterFrame, $"fIsFilterFrame mismatch - cDAC: {cv.jitFuncData.fIsFilterFrame}, DAC: {lv.jitFuncData.fIsFilterFrame}");
                            Debug.Assert(cv.jitFuncData.isInstantiatedGeneric == lv.jitFuncData.isInstantiatedGeneric, $"isInstantiatedGeneric mismatch - cDAC: {cv.jitFuncData.isInstantiatedGeneric}, DAC: {lv.jitFuncData.isInstantiatedGeneric}");
                            Debug.Assert(cv.jitFuncData.fpParentOrSelf == lv.jitFuncData.fpParentOrSelf, $"fpParentOrSelf mismatch - cDAC: 0x{cv.jitFuncData.fpParentOrSelf:x}, DAC: 0x{lv.jitFuncData.fpParentOrSelf:x}");
                            Debug.Assert(cv.jitFuncData.parentNativeOffset == lv.jitFuncData.parentNativeOffset, $"parentNativeOffset mismatch - cDAC: 0x{cv.jitFuncData.parentNativeOffset:x}, DAC: 0x{lv.jitFuncData.parentNativeOffset:x}");
                            if (isInterrupted)
                                Debug.Assert(cv.jitFuncData.justAfterILThrow == lv.jitFuncData.justAfterILThrow, $"justAfterILThrow mismatch - cDAC: {cv.jitFuncData.justAfterILThrow}, DAC: {lv.jitFuncData.justAfterILThrow}");
                        }
                    }
                }
            }
            finally
            {
                NativeMemory.AlignedFree(pLegacyCtx);
            }
        }
#endif
        return hr;
    }

    private byte[] GetCurrentContextBytes(IStackDataFrameHandle handle)
    {
        IStackWalk sw = _target.Contracts.StackWalk;
        byte[] context = sw.GetRawContext(handle).ToArray();

        // See https://github.com/dotnet/runtime/blob/ad50b412069ee7f274c585d191df797ac5548525/src/coreclr/debug/daccess/dacdbiimplstackwalk.cpp#L184
        RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
        if (arch is RuntimeInfoArchitecture.X86 or RuntimeInfoArchitecture.X64)
        {
            IPlatformAgnosticContext stripped = IPlatformAgnosticContext.GetContextForPlatform(_target);
            stripped.FillFromBuffer(context);
            stripped.RawContextFlags &= ~0x40u;
            context = stripped.GetBytes().ToArray();
        }
        return context;
    }

    private void WriteContext(IStackDataFrameHandle handle, ContextBuffer contextBuffer)
    {
        if (contextBuffer.pContextBytes == 0)
            return;

        byte[] context = GetCurrentContextBytes(handle);
        if (contextBuffer.contextSize < context.Length)
            throw new ArgumentException("The context buffer is invalid.", nameof(contextBuffer));

        context.AsSpan().CopyTo(new Span<byte>((void*)contextBuffer.pContextBytes, context.Length));
    }

    private void InitFrameData(IStackDataFrameHandle handle, FrameType ft, nint pFrameData)
    {
        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        IExecutionManager eman = _target.Contracts.ExecutionManager;
        TargetPointer currentAppDomain = _target.Contracts.Loader.GetAppDomain();

        Debugger_STRData* pDest = (Debugger_STRData*)pFrameData;
        ContextBuffer incomingCtx = pDest->ctx;

        Debugger_STRData data = default;
        data.ctx = incomingCtx;
        data.fp = _target.Contracts.StackWalk.GetRuntimeFramePointer(handle).Value;
        data.vmCurrentAppDomainToken = currentAppDomain.Value;
        WriteContext(handle, incomingCtx);

        if (ft == FrameType.NativeRuntimeUnwindableStackFrame)
        {
            data.eType = Debugger_STRData.EType.cRuntimeNativeFrame;
        }
        else
        {
            data.eType = Debugger_STRData.EType.cMethodFrame;

            TargetPointer mdPtr = _target.Contracts.StackWalk.GetMethodDescPtr(handle);
            MethodDescHandle md = rts.GetMethodDescHandle(mdPtr);

            data.v.mapping = (int)CorDebugMappingResult.MAPPING_NO_INFO;
            data.v.fVarArgs = (byte)(rts.IsVarArg(md) ? 1 : 0);
            data.v.fNoMetadata = (byte)((rts.IsNoMetadataMethod(md, out _) || rts.IsDiagnosticsHidden(md)) ? 1 : 0);
            GenericContextLoc genericContextLoc = rts.GetGenericContextLoc(md);
            if (genericContextLoc != GenericContextLoc.None)
            {
                try
                {
                    data.v.exactGenericArgsToken = _target.Contracts.StackWalk.GetExactGenericArgsToken(handle).Value;
                }
                catch (VirtualReadException)
                {

                }
                data.v.dwExactGenericArgsTokenIndex = genericContextLoc == GenericContextLoc.ThisPtr ? 0u : unchecked((uint)IlNum.TYPECTXT_ILNUM);
            }
            else
            {
                data.v.dwExactGenericArgsTokenIndex = unchecked((uint)IlNum.MAX_ILNUM);
            }

            data.v.funcData.funcMetadataToken = rts.GetMethodToken(md);
            TargetPointer vmAssembly = ResolveMethodAssembly(rts, md);
            data.v.funcData.vmAssembly = vmAssembly.Value;

            TargetCodePointer controlPC = _target.Contracts.StackWalk.GetInstructionPointer(handle);
            ulong nativeOffset = 0;
            CodeBlockHandle? codeBlockHandle = eman.GetCodeBlockHandle(controlPC);
            if (codeBlockHandle is CodeBlockHandle cbh)
            {
                try
                {
                    data.v.jitFuncData.nativeStartAddressPtr = eman.GetStartAddress(cbh).Value;
                }
                catch (VirtualReadException)
                {

                }
                nativeOffset = eman.GetRelativeOffset(cbh).Value;
            }
            data.v.jitFuncData.nativeHotSize = 0;
            data.v.jitFuncData.nativeStartAddressColdPtr = 0;
            data.v.jitFuncData.nativeColdSize = 0;
            data.v.jitFuncData.nativeOffset = nativeOffset;
            data.v.jitFuncData.vmNativeCodeMethodDescToken = mdPtr.Value;
            data.v.taAmbientESP = GetAmbientSP(handle, codeBlockHandle, (uint)nativeOffset).Value;
            data.v.jitFuncData.fIsFilterFrame = codeBlockHandle is CodeBlockHandle codeBlock && eman.IsFilterFunclet(codeBlock)
                ? Interop.BOOL.TRUE
                : Interop.BOOL.FALSE;
            data.v.jitFuncData.fpParentOrSelf = _target.Contracts.StackWalk.GetFuncletRootId(handle, out uint parentNativeOffset).Value;
            data.v.jitFuncData.parentNativeOffset = parentNativeOffset;
            data.v.jitFuncData.isInstantiatedGeneric = HasClassOrMethodInstantiation(rts, md) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            data.v.jitFuncData.justAfterILThrow = (handle.IsInterrupted && !handle.HasFaulted && nativeOffset != 0) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }

        *pDest = data;
    }

    private TargetPointer GetAmbientSP(IStackDataFrameHandle handle, CodeBlockHandle? codeBlockHandle, uint nativeOffset)
    {
        if (codeBlockHandle is not CodeBlockHandle cbh)
            return TargetPointer.Null;

        IExecutionManager eman = _target.Contracts.ExecutionManager;
        eman.GetGCInfo(cbh, out TargetPointer gcInfoAddress, out uint gcVersion);
        IGCInfo gcInfo = _target.Contracts.GCInfo;
        TargetCodePointer ip = _target.Contracts.StackWalk.GetInstructionPointer(handle);
        CodeKind codeKind = eman.GetCodeKind(ip);
        IGCInfoHandle gcInfoHandle = codeKind == CodeKind.Interpreter
            ? gcInfo.DecodeInterpreterGCInfo(gcInfoAddress, gcVersion)
            : gcInfo.DecodePlatformSpecificGCInfo(gcInfoAddress, gcVersion);
        IStackWalk stackWalk = _target.Contracts.StackWalk;
        return gcInfo.GetAmbientSP(gcInfoHandle, nativeOffset, stackWalk.GetContextFramePointer(handle), stackWalk.GetStackPointer(handle));
    }

    private static bool HasClassOrMethodInstantiation(IRuntimeTypeSystem rts, MethodDescHandle md)
    {
        try
        {
            TargetPointer mtAddr = rts.GetMethodTable(md);
            ITypeHandle mt = rts.GetTypeHandle(mtAddr);
            bool hasClassInstantiation = !rts.GetInstantiation(mt).IsEmpty;
            bool hasMethodInstantiation = rts.IsGenericMethodDefinition(md) || !rts.GetGenericMethodInstantiation(md).IsEmpty;
            return hasClassInstantiation || hasMethodInstantiation;
        }
        catch (VirtualReadException)
        {
            return false;
        }
    }

    // Filter used by GetCountOfInternalFrames and EnumerateInternalFrames to decide
    // which entries from IStackWalk.GetFrames should be surfaced to the DBI as internal frames.
    private static bool IsReportedInternalFrame(IStackWalk stackwalk, Contracts.StackFrameData frame)
    {
        return frame.InternalFrameType != Contracts.InternalFrameType.None
            && stackwalk.GetFrameName(frame.FrameIdentifier) != "InterpreterFrame"
            && !stackwalk.IsExceptionHandlingHelperInlinedCallFrame(frame.FrameAddress);
    }

    public int GetCountOfInternalFrames(ulong vmThread, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pRetVal.IsNullRef)
                throw new ArgumentNullException(nameof(pRetVal));

            uint count = 0;
            IStackWalk stackwalk = _target.Contracts.StackWalk;
            foreach (Contracts.StackFrameData frame in stackwalk.GetFrames(new TargetPointer(vmThread)))
            {
                if (IsReportedInternalFrame(stackwalk, frame))
                    count++;
            }
            pRetVal.Value = count;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint dacCount = default;
            int hrLocal = _legacy.GetCountOfInternalFrames(vmThread, new(ref dacCount));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == dacCount, $"Internal frame count mismatch - cDAC: {pRetVal.Value}, DAC: {dacCount}");
        }
#endif
        return hr;
    }

    public int EnumerateInternalFrames(ulong vmThread, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<Debugger_STRData>? cdacFrames = _legacy is not null ? new() : null;
#endif
        try
        {
            TargetPointer threadPtr = new TargetPointer(vmThread);
            TargetPointer currentAppDomain = _target.Contracts.Loader.GetAppDomain();
            IStackWalk stackwalk = _target.Contracts.StackWalk;

            foreach (Contracts.StackFrameData frame in stackwalk.GetFrames(threadPtr))
            {
                if (!IsReportedInternalFrame(stackwalk, frame))
                    continue;

                TargetPointer vmAssembly;
                uint funcMetadataToken;
                TargetPointer vmMethodDesc;
                if (frame.InternalFrameType == Contracts.InternalFrameType.FuncEval)
                {
                    Contracts.DebuggerEvalData evalData = stackwalk.GetDebuggerEvalData(frame.FrameAddress);
                    funcMetadataToken = evalData.MethodToken;
                    vmAssembly = evalData.AssemblyPtr;
                    vmMethodDesc = TargetPointer.Null;
                }
                else
                {
                    TargetPointer methodDescPtr = stackwalk.GetMethodDescPtr(frame.FrameAddress);
                    ResolveStubFrameAssemblyAndToken(methodDescPtr, out vmAssembly, out funcMetadataToken);
                    vmMethodDesc = methodDescPtr;
                }

                // ctx is intentionally left as 0 (consumer does not read for cStubFrame).
                Debugger_STRData data = default;
                data.fp = frame.FrameAddress.Value;
                data.vmCurrentAppDomainToken = currentAppDomain.Value;
                data.eType = Debugger_STRData.EType.cStubFrame;
                data.stubFrame.funcMetadataToken = funcMetadataToken;
                data.stubFrame.vmAssembly = vmAssembly.Value;
                data.stubFrame.vmMethodDesc = vmMethodDesc.Value;
                data.stubFrame.frameType = (int)ToCorDebugInternalFrameType(frame.InternalFrameType);
#if DEBUG
                cdacFrames?.Add(data);
#endif
                ((delegate* unmanaged<Debugger_STRData*, void*, void>)fpCallback)(&data, (void*)pUserData);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            List<Debugger_STRData> dacFrames = new();
            GCHandle dacHandle = GCHandle.Alloc(dacFrames);
            int hrLocal = _legacy.EnumerateInternalFrames(vmThread, (nint)(delegate* unmanaged<Debugger_STRData*, void*, void>)&CollectStubFrameCallback, GCHandle.ToIntPtr(dacHandle));
            dacHandle.Free();
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(cdacFrames!.Count == dacFrames.Count, $"Internal frame count mismatch - cDAC: {cdacFrames!.Count}, DAC: {dacFrames.Count}");
                int n = Math.Min(cdacFrames!.Count, dacFrames.Count);
                for (int i = 0; i < n; i++)
                {
                    Debugger_STRData c = cdacFrames![i];
                    Debugger_STRData d = dacFrames[i];
                    Debug.Assert(c.fp == d.fp, $"Frame[{i}] fp mismatch - cDAC: 0x{c.fp:x}, DAC: 0x{d.fp:x}");
                    Debug.Assert(c.vmCurrentAppDomainToken == d.vmCurrentAppDomainToken, $"Frame[{i}] vmCurrentAppDomainToken mismatch - cDAC: 0x{c.vmCurrentAppDomainToken:x}, DAC: 0x{d.vmCurrentAppDomainToken:x}");
                    Debug.Assert(c.eType == d.eType, $"Frame[{i}] eType mismatch - cDAC: {c.eType}, DAC: {d.eType}");
                    Debug.Assert(c.stubFrame.funcMetadataToken == d.stubFrame.funcMetadataToken, $"Frame[{i}] funcMetadataToken mismatch - cDAC: 0x{c.stubFrame.funcMetadataToken:x}, DAC: 0x{d.stubFrame.funcMetadataToken:x}");
                    Debug.Assert(c.stubFrame.vmAssembly == d.stubFrame.vmAssembly, $"Frame[{i}] vmAssembly mismatch - cDAC: 0x{c.stubFrame.vmAssembly:x}, DAC: 0x{d.stubFrame.vmAssembly:x}");
                    Debug.Assert(c.stubFrame.vmMethodDesc == d.stubFrame.vmMethodDesc, $"Frame[{i}] vmMethodDesc mismatch - cDAC: 0x{c.stubFrame.vmMethodDesc:x}, DAC: 0x{d.stubFrame.vmMethodDesc:x}");
                    Debug.Assert(c.stubFrame.frameType == d.stubFrame.frameType, $"Frame[{i}] frameType mismatch - cDAC: {c.stubFrame.frameType}, DAC: {d.stubFrame.frameType}");
                }
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [UnmanagedCallersOnly]
    private static void CollectStubFrameCallback(Debugger_STRData* data, void* pUserData)
    {
        GCHandle handle = GCHandle.FromIntPtr((nint)pUserData);
        ((List<Debugger_STRData>)handle.Target!).Add(*data);
    }
#endif

    private void ResolveStubFrameAssemblyAndToken(TargetPointer methodDescPtr, out TargetPointer vmAssembly, out uint funcMetadataToken)
    {
        vmAssembly = TargetPointer.Null;
        funcMetadataToken = 0; // mdTokenNil
        if (methodDescPtr == TargetPointer.Null)
            return;

        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
        funcMetadataToken = rts.GetMethodToken(mdHandle);
        vmAssembly = ResolveMethodAssembly(rts, mdHandle);
    }

    private TargetPointer ResolveMethodAssembly(IRuntimeTypeSystem rts, MethodDescHandle mdHandle)
    {
        try
        {
            TargetPointer mtPtr = rts.GetMethodTable(mdHandle);
            if (mtPtr == TargetPointer.Null)
                return TargetPointer.Null;
            ITypeHandle typeHandle = rts.GetTypeHandle(mtPtr);
            TargetPointer modulePtr = rts.GetModule(typeHandle);
            if (modulePtr == TargetPointer.Null)
                return TargetPointer.Null;

            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);
            return loader.GetAssembly(moduleHandle);
        }
        catch (VirtualReadException)
        {
            return TargetPointer.Null;
        }
    }

    private static CorDebugInternalFrameType ToCorDebugInternalFrameType(Contracts.InternalFrameType frameType)
        => frameType switch
        {
            Contracts.InternalFrameType.None => CorDebugInternalFrameType.STUBFRAME_NONE,
            Contracts.InternalFrameType.M2U => CorDebugInternalFrameType.STUBFRAME_M2U,
            Contracts.InternalFrameType.U2M => CorDebugInternalFrameType.STUBFRAME_U2M,
            Contracts.InternalFrameType.FuncEval => CorDebugInternalFrameType.STUBFRAME_FUNC_EVAL,
            Contracts.InternalFrameType.InternalCall => CorDebugInternalFrameType.STUBFRAME_INTERNALCALL,
            Contracts.InternalFrameType.ClassInit => CorDebugInternalFrameType.STUBFRAME_CLASS_INIT,
            Contracts.InternalFrameType.Exception => CorDebugInternalFrameType.STUBFRAME_EXCEPTION,
            Contracts.InternalFrameType.JitCompilation => CorDebugInternalFrameType.STUBFRAME_JIT_COMPILATION,
            _ => CorDebugInternalFrameType.STUBFRAME_NONE,
        };

    public int GetStackParameterSize(ulong controlPC, DacNullableByRef<uint> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pRetVal.IsNullRef)
                throw new ArgumentNullException(nameof(pRetVal));

            pRetVal.Value = 0;
            IExecutionManager eman = _target.Contracts.ExecutionManager;
            if (eman.GetCodeBlockHandle(new TargetCodePointer(controlPC)) is not CodeBlockHandle cbh)
                throw new InvalidOperationException($"No code block found for controlPC 0x{controlPC:x}");

            pRetVal.Value = eman.GetStackParameterSize(cbh);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint retValLocal = default;
            int hrLocal = _legacy.GetStackParameterSize(controlPC, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    private static nuint TryGetLegacyHandle(nuint pSFIHandle)
    {
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)pSFIHandle);
            return gcHandle.Target is StackWalkHandleData handleData ? handleData.LegacyHandle : 0;
        }
        catch
        {
            return 0;
        }
    }

    public int IsLeafFrame(ulong vmThread, ContextBuffer contextBuffer, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (contextBuffer.pContextBytes == 0 || pResult.IsNullRef)
            return HResults.E_POINTER;

        pResult.Value = Interop.BOOL.FALSE;
        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.contextSize < expectedContextSize)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        try
        {
            IPlatformAgnosticContext leafCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            uint allFlags = leafCtx.AllContextFlags;
            ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            byte[] leafContext = _target.Contracts.StackWalk.GetContext(threadData, ThreadContextSource.None, allFlags);
            leafCtx.FillFromBuffer(leafContext);

            // Read the given context from the native buffer.
            IPlatformAgnosticContext givenCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            givenCtx.FillFromBuffer(new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize));

            pResult.Value = givenCtx.StackPointer == leafCtx.StackPointer
                && givenCtx.InstructionPointer == leafCtx.InstructionPointer
                ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsLeafFrame(vmThread, contextBuffer, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetContext(ulong vmThread, ContextBuffer contextBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (contextBuffer.pContextBytes == 0)
            return HResults.E_POINTER;

        uint expectedContextSize = IPlatformAgnosticContext.GetContextForPlatform(_target).Size;
        if (contextBuffer.contextSize < expectedContextSize)
            return HResults.E_INVALIDARG;

        int hr = HResults.S_OK;
        try
        {
            uint allFlags = IPlatformAgnosticContext.GetContextForPlatform(_target).AllContextFlags;
            ThreadData threadData = _target.Contracts.Thread.GetThreadData(new TargetPointer(vmThread));
            byte[] context = _target.Contracts.StackWalk.GetContext(threadData, ThreadContextSource.Debugger, allFlags);

            context.AsSpan().CopyTo(new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize));
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            byte[] localContextBuf = new byte[expectedContextSize];
            fixed (byte* pLocal = localContextBuf)
            {
                ContextBuffer legacyContext = new() { pContextBytes = (nint)pLocal, contextSize = expectedContextSize };
                int hrLocal = _legacy.GetContext(vmThread, legacyContext);
                Debug.ValidateHResult(hr, hrLocal);

                if (hr == HResults.S_OK)
                {
                    IPlatformAgnosticContext contextStruct = IPlatformAgnosticContext.GetContextForPlatform(_target);
                    IPlatformAgnosticContext localContextStruct = IPlatformAgnosticContext.GetContextForPlatform(_target);
                    contextStruct.FillFromBuffer(new Span<byte>((void*)contextBuffer.pContextBytes, (int)expectedContextSize));
                    localContextStruct.FillFromBuffer(localContextBuf);

                    Debug.Assert(contextStruct.Equals(localContextStruct));
                }
            }
        }
#endif
        return hr;
    }

    public int IsDiagnosticsHiddenOrLCGMethod(ulong vmMethodDesc, DacNullableByRef<int> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = (int)DynamicMethodType.kNone;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.MethodDescHandle md = rts.GetMethodDescHandle(new TargetPointer(vmMethodDesc));
            if (rts.IsDiagnosticsHiddenLCGMethod(md))
            {
                pRetVal.Value = (int)DynamicMethodType.kDiagnosticHiddenLCGMethod;
            }
            else if (rts.IsDiagnosticsHidden(md))
            {
                pRetVal.Value = (int)DynamicMethodType.kDiagnosticHidden;
            }
            else if (rts.IsDynamicMethod(md))
            {
                pRetVal.Value = (int)DynamicMethodType.kLCGMethod;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int resultLocal = default;
            int hrLocal = _legacy.IsDiagnosticsHiddenOrLCGMethod(vmMethodDesc, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == resultLocal, $"cDAC: {pRetVal.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetVarArgSig(ulong VASigCookieAddr, DacNullableByRef<ulong> pArgBase, DacNullableByRef<DacDbiTargetBuffer> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pArgBase.Value = 0;
        pRetVal.Value = default;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ISignature signature = _target.Contracts.Signature;
            TargetPointer argBase = signature.GetVarArgArgsBase(new TargetPointer(VASigCookieAddr));
            signature.GetVarArgSignature(new TargetPointer(VASigCookieAddr), out TargetPointer sigAddr, out uint sigLen);

            pArgBase.Value = argBase.Value;
            pRetVal.Value = new DacDbiTargetBuffer { pAddress = sigAddr.Value, cbSize = sigLen };
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong argBaseLocal = default;
            DacDbiTargetBuffer retValLocal = default;
            int hrLocal = _legacy.GetVarArgSig(VASigCookieAddr, new(ref argBaseLocal), new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pArgBase.Value == argBaseLocal, $"cDAC argBase: 0x{pArgBase.Value:X}, DAC argBase: 0x{argBaseLocal:X}");
                Debug.Assert(pRetVal.Value.pAddress == retValLocal.pAddress, $"cDAC sigAddr: 0x{pRetVal.Value.pAddress:X}, DAC sigAddr: 0x{retValLocal.pAddress:X}");
                Debug.Assert(pRetVal.Value.cbSize == retValLocal.cbSize, $"cDAC sigLen: {pRetVal.Value.cbSize}, DAC sigLen: {retValLocal.cbSize}");
            }
        }
#endif
        return hr;
    }

    public int RequiresAlign8(ulong thExact, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
        try
        {
            // Some 32-bit platform ABIs require 64-bit alignment (FEATURE_64BIT_ALIGNMENT).
            if (arch == RuntimeInfoArchitecture.Arm || arch == RuntimeInfoArchitecture.Wasm)
            {
                Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                ITypeHandle th = rts.GetTypeHandle(new TargetPointer(thExact));
                pResult.Value = rts.RequiresAlign8(th) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            }
            else
            {
                throw new NotImplementedException();
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.RequiresAlign8(thExact, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int ResolveExactGenericArgsToken(uint dwExactGenericArgsTokenIndex, ulong rawToken, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            if (dwExactGenericArgsTokenIndex == 0)
            {
                // In a rare case of VS4Mac debugging VS4Mac ARM64 optimized code we get a null
                // generics argument token. We aren't sure why the token is null, it may be a bug
                // or it may be by design in the runtime. In the interest of time we are working
                // around the issue rather than investigating the root cause.
                if (rawToken == 0)
                {
                    pRetVal.Value = rawToken;
                }
                else
                {
                    // The real generics type token is the MethodTable of the "this" object.
                    // The incoming rawToken is a target address of the 'this' Object.
                    pRetVal.Value = _target.Contracts.Object.GetMethodTableAddress(new TargetPointer(rawToken)).Value;
                }
            }
            else if (dwExactGenericArgsTokenIndex == unchecked((uint)IlNum.TYPECTXT_ILNUM))
            {
                // rawToken is already the real generics type token. Nothing to do.
                pRetVal.Value = rawToken;
            }
            else
            {
                // The index of the generics type token should not be anything else.
                Debug.Fail($"Unexpected generics type token index: {dwExactGenericArgsTokenIndex}");
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_TARGET_INCONSISTENT)!;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.ResolveExactGenericArgsToken(dwExactGenericArgsTokenIndex, rawToken, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetILCodeAndSig(ulong vmAssembly, uint functionToken, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer, DacNullableByRef<uint> pLocalSigToken)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pTargetBuffer.Value = default;
            pLocalSigToken.Value = (uint)EcmaMetadataUtils.TokenType.mdtSignature;
            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));

            MetadataReader mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle)
                ?? throw new InvalidOperationException("Module has no metadata.");
            MethodDefinitionHandle mdMethodHandle = MetadataTokens.MethodDefinitionHandle((int)EcmaMetadataUtils.GetRowId(functionToken));
            MethodDefinition methodDef = mdReader.GetMethodDefinition(mdMethodHandle);

            // Reject anything whose metadata CodeType isn't IL.
            if ((methodDef.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_FUNCTION_NOT_IL)!;

            TargetPointer methodDescPtr = loader.GetModuleLookupMapElement(
                moduleHandle,
                ModuleLookupMapKind.MethodDefToDesc,
                functionToken,
                out _);
            if (methodDescPtr != TargetPointer.Null)
            {
                IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
                if (!rts.IsIL(mdHandle))
                    throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_FUNCTION_NOT_IL)!;
            }
            else if (methodDef.RelativeVirtualAddress == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_FUNCTION_NOT_IL)!;

            TargetPointer headerPtr = loader.GetILHeader(moduleHandle, functionToken);

            if (headerPtr != TargetPointer.Null)
            {
                int headerSize = HeaderReaderHelpers.GetHeaderSize(_target, headerPtr);
                int codeSize = HeaderReaderHelpers.GetCodeSize(_target, headerPtr);

                if (HeaderReaderHelpers.TryGetLocalVarSigToken(_target, headerPtr, out int localToken) && localToken != 0)
                {
                    pLocalSigToken.Value = (uint)localToken;
                }

                pTargetBuffer.Value.pAddress = headerPtr.Value + (ulong)headerSize;
                pTargetBuffer.Value.cbSize = (uint)codeSize;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiTargetBuffer bufferLocal = default;
            uint sigLocal = default;
            int hrLocal = _legacy.GetILCodeAndSig(vmAssembly, functionToken, new(ref bufferLocal), new(ref sigLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTargetBuffer.Value.pAddress == bufferLocal.pAddress, $"cDAC ILAddr: 0x{pTargetBuffer.Value.pAddress:X}, DAC ILAddr: 0x{bufferLocal.pAddress:X}");
                Debug.Assert(pTargetBuffer.Value.cbSize == bufferLocal.cbSize, $"cDAC ILSize: {pTargetBuffer.Value.cbSize}, DAC ILSize: {bufferLocal.cbSize}");
                Debug.Assert(pLocalSigToken.Value == sigLocal, $"cDAC LocalSig: 0x{pLocalSigToken.Value:X}, DAC LocalSig: 0x{sigLocal:X}");
            }
        }
#endif
        return hr;
    }

    public int GetNativeCodeInfo(ulong vmAssembly, uint functionToken, DacNullableByRef<NativeCodeFunctionData> pCodeInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pCodeInfo.Value = default;
            pCodeInfo.Value.encVersion = CorDBDefaultEnCFunctionVersion;
            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle module = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
            TargetPointer methodDesc = FindLoadedMethodRefOrDef(loader, module, functionToken);
            if (methodDesc != TargetPointer.Null)
            {
                IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                MethodDescHandle methodDescHandle = rts.GetMethodDescHandle(methodDesc);
                if (rts.GetAsyncMethodFlags(methodDescHandle).HasFlag(AsyncMethodFlags.Thunk))
                {
                    TargetPointer asyncVariant = rts.GetAsyncVariant(methodDescHandle);
                    if (asyncVariant != TargetPointer.Null)
                    {
                        methodDesc = asyncVariant;
                        methodDescHandle = rts.GetMethodDescHandle(methodDesc);
                    }
                }

                pCodeInfo.Value.vmNativeCodeMethodDescToken = methodDesc.ToClrDataAddress(_target);
                TargetCodePointer nativeCode = rts.GetNativeCode(methodDescHandle);
                if (nativeCode != TargetCodePointer.Null)
                {
                    nativeCode = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCode);
                    pCodeInfo.Value.hotRegion.pAddress = nativeCode.ToAddress(_target).ToClrDataAddress(_target);

                    IExecutionManager executionManager = _target.Contracts.ExecutionManager;
                    CodeBlockHandle codeBlock = executionManager.GetCodeBlockHandle(nativeCode)
                        ?? throw new InvalidOperationException("Unable to find native code.");
                    executionManager.GetMethodRegionInfo(codeBlock, out pCodeInfo.Value.hotRegion.cbSize, out TargetPointer coldStart, out pCodeInfo.Value.coldRegion.cbSize);
                    pCodeInfo.Value.coldRegion.pAddress = coldStart.ToClrDataAddress(_target);
                    pCodeInfo.Value.isInstantiatedGeneric = HasClassOrMethodInstantiation(rts, methodDescHandle)
                        ? Interop.BOOL.TRUE
                        : Interop.BOOL.FALSE;
                    if (_target.Contracts.TryGetContract(out ICodeVersions codeVersions))
                    {
                        ILCodeVersionHandle ilCodeVersion = codeVersions.GetActiveILCodeVersion(methodDesc);
                        if (ilCodeVersion.IsValid)
                            pCodeInfo.Value.encVersion = codeVersions.GetEnCVersion(ilCodeVersion).Value;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            NativeCodeFunctionData codeInfoLocal = default;
            int hrLocal = _legacy.GetNativeCodeInfo(vmAssembly, functionToken, new(ref codeInfoLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                ValidateNativeCodeFunctionData(pCodeInfo.Value, codeInfoLocal);
        }
#endif
        return hr;
    }

    public int GetNativeCodeInfoForAddr(ulong codeAddress, DacNullableByRef<NativeCodeFunctionData> pCodeInfo, DacNullableByRef<ulong> pVmModule, DacNullableByRef<uint> pFunctionToken)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pCodeInfo.Value = default;
            if (!pVmModule.IsNullRef)
                pVmModule.Value = 0;
            if (!pFunctionToken.IsNullRef)
                pFunctionToken.Value = 0;
            pCodeInfo.Value.encVersion = CorDBDefaultEnCFunctionVersion;
            if (codeAddress != 0)
            {
                TargetCodePointer code = ((ClrDataAddress)codeAddress).ToTargetCodePointer(_target);
                try
                {
                    code = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(code);
                }
                catch (VirtualReadException)
                {
                }
                code = new TargetCodePointer(code.ToAddress(_target).Value);

                IExecutionManager executionManager = _target.Contracts.ExecutionManager;
                CodeBlockHandle codeBlock = executionManager.GetCodeBlockHandle(code)
                    ?? throw new InvalidOperationException("Unable to find native code.");
                TargetPointer codeStart = executionManager.GetStartAddress(codeBlock);
                pCodeInfo.Value.hotRegion.pAddress = codeStart.ToClrDataAddress(_target);
                try
                {
                    executionManager.GetMethodRegionInfo(codeBlock, out pCodeInfo.Value.hotRegion.cbSize, out TargetPointer coldStart, out pCodeInfo.Value.coldRegion.cbSize);
                    pCodeInfo.Value.coldRegion.pAddress = coldStart.ToClrDataAddress(_target);
                }
                catch (VirtualReadException)
                {
                }

                TargetPointer methodDesc = executionManager.GetMethodDesc(codeBlock);
                IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                MethodDescHandle methodDescHandle = rts.GetMethodDescHandle(methodDesc);
                pCodeInfo.Value.vmNativeCodeMethodDescToken = methodDesc.ToClrDataAddress(_target);
                pCodeInfo.Value.isInstantiatedGeneric = HasClassOrMethodInstantiation(rts, methodDescHandle)
                    ? Interop.BOOL.TRUE
                    : Interop.BOOL.FALSE;
                if (_target.Contracts.TryGetContract(out ICodeVersions codeVersions))
                {
                    NativeCodeVersionHandle nativeCodeVersion = codeVersions.GetNativeCodeVersionForIP(new TargetCodePointer(codeStart.Value));
                    if (nativeCodeVersion.Valid)
                    {
                        ILCodeVersionHandle ilCodeVersion = codeVersions.GetILCodeVersion(nativeCodeVersion);
                        if (ilCodeVersion.IsValid)
                            pCodeInfo.Value.encVersion = codeVersions.GetEnCVersion(ilCodeVersion).Value;
                    }
                }

                TargetPointer methodTable = rts.GetMethodTable(methodDescHandle);
                TargetPointer module = rts.GetModule(rts.GetTypeHandle(methodTable));
                if (!pVmModule.IsNullRef)
                    pVmModule.Value = module.ToClrDataAddress(_target);
                if (!pFunctionToken.IsNullRef)
                    pFunctionToken.Value = rts.GetMethodToken(methodDescHandle);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            NativeCodeFunctionData codeInfoLocal = new() { encVersion = CorDBDefaultEnCFunctionVersion };
            ulong vmModuleLocal = 0;
            uint functionTokenLocal = 0;
            int hrLocal = _legacy.GetNativeCodeInfoForAddr(
                codeAddress,
                new(ref codeInfoLocal),
                pVmModule.IsNullRef ? default : new(ref vmModuleLocal),
                pFunctionToken.IsNullRef ? default : new(ref functionTokenLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ValidateNativeCodeFunctionData(pCodeInfo.Value, codeInfoLocal);
                if (!pVmModule.IsNullRef)
                    Debug.Assert(pVmModule.Value == vmModuleLocal, $"cDAC: 0x{pVmModule.Value:X}, DAC: 0x{vmModuleLocal:X}");
                if (!pFunctionToken.IsNullRef)
                    Debug.Assert(pFunctionToken.Value == functionTokenLocal, $"cDAC: 0x{pFunctionToken.Value:X}, DAC: 0x{functionTokenLocal:X}");
            }
        }
#endif
        return hr;
    }

    private static TargetPointer FindLoadedMethodRefOrDef(ILoader loader, Contracts.ModuleHandle module, uint token)
    {
        uint tokenType = token & EcmaMetadataUtils.TokenTypeMask;
        if (tokenType == (uint)EcmaMetadataUtils.TokenType.mdtMethodDef)
        {
            return loader.GetModuleLookupMapElement(module, ModuleLookupMapKind.MethodDefToDesc, token, out _);
        }

        else if (tokenType == (uint)EcmaMetadataUtils.TokenType.mdtMemberRef)
        {
            return loader.LookupMemberRefAsMethod(module, token);
        }
        return TargetPointer.Null;
    }

#if DEBUG
    private static void ValidateNativeCodeFunctionData(NativeCodeFunctionData codeInfo, NativeCodeFunctionData codeInfoLocal)
    {
        Debug.Assert(codeInfo.hotRegion.pAddress == codeInfoLocal.hotRegion.pAddress, $"cDAC: 0x{codeInfo.hotRegion.pAddress:X}, DAC: 0x{codeInfoLocal.hotRegion.pAddress:X}");
        Debug.Assert(codeInfo.hotRegion.cbSize == codeInfoLocal.hotRegion.cbSize, $"cDAC: {codeInfo.hotRegion.cbSize}, DAC: {codeInfoLocal.hotRegion.cbSize}");
        Debug.Assert(codeInfo.coldRegion.pAddress == codeInfoLocal.coldRegion.pAddress, $"cDAC: 0x{codeInfo.coldRegion.pAddress:X}, DAC: 0x{codeInfoLocal.coldRegion.pAddress:X}");
        Debug.Assert(codeInfo.coldRegion.cbSize == codeInfoLocal.coldRegion.cbSize, $"cDAC: {codeInfo.coldRegion.cbSize}, DAC: {codeInfoLocal.coldRegion.cbSize}");
        Debug.Assert(codeInfo.isInstantiatedGeneric == codeInfoLocal.isInstantiatedGeneric, $"cDAC: {codeInfo.isInstantiatedGeneric}, DAC: {codeInfoLocal.isInstantiatedGeneric}");
        Debug.Assert(codeInfo.vmNativeCodeMethodDescToken == codeInfoLocal.vmNativeCodeMethodDescToken, $"cDAC: 0x{codeInfo.vmNativeCodeMethodDescToken:X}, DAC: 0x{codeInfoLocal.vmNativeCodeMethodDescToken:X}");
        Debug.Assert(codeInfo.encVersion == codeInfoLocal.encVersion, $"cDAC: {codeInfo.encVersion}, DAC: {codeInfoLocal.encVersion}");
    }
#endif

    public int IsValueType(ulong vmTypeHandle, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle th = rts.GetTypeHandle(new TargetPointer(vmTypeHandle));
            pResult.Value = rts.IsValueType(th) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsValueType(vmTypeHandle, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int HasTypeParams(ulong vmTypeHandle, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = rts.GetTypeHandle(new TargetPointer(vmTypeHandle));
            pResult.Value = rts.ContainsGenericVariables(typeHandle) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.HasTypeParams(vmTypeHandle, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int EnumerateClassFields(ulong thExact, DacNullableByRef<nuint> pObjectSize, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (!pObjectSize.IsNullRef)
            pObjectSize.Value = 0;

        nuint cdacObjectSize = 0;
        List<FieldData>? cdacFields = null;
#if DEBUG
        if (_legacy is not null)
            cdacFields = new();
#endif
        int hr = HResults.S_OK;
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle thExactHandle = rts.GetTypeHandle(thExact);
            // Native semantics: thApprox is the same ITypeHandle that was passed in.
            ITypeHandle thApprox = thExactHandle;

            // For Generic classes the object size only comes through with an instantiated type.
            cdacObjectSize = 0;
            if (rts.GetInstantiation(thApprox).Length == 0)
            {
                cdacObjectSize = rts.GetNumInstanceFieldBytes(thApprox);
            }

            CollectFieldsForDbi(rts, thExactHandle, thApprox, (delegate* unmanaged<FieldData*, void*, void>)fpCallback, pUserData, cdacFields);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        if (hr == HResults.S_OK && !pObjectSize.IsNullRef)
            pObjectSize.Value = cdacObjectSize;

#if DEBUG
        if (_legacy is not null)
        {
            ValidateEnumerateFieldsAgainstLegacy(
                nameof(IDacDbiInterface.EnumerateClassFields),
                cdacObjectSize,
                cdacFields,
                hr,
                (pSize, pUser) => _legacy!.EnumerateClassFields(thExact, pSize, (nint)(delegate* unmanaged<FieldData*, void*, void>)&CollectFieldDataCallback, pUser));
        }
#endif
        return hr;
    }

    public int EnumerateInstantiationFields(ulong vmAssembly, ulong vmThExact, ulong vmThApprox, DacNullableByRef<nuint> pObjectSize, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (!pObjectSize.IsNullRef)
            pObjectSize.Value = 0;

        nuint cdacObjectSize = 0;
        List<FieldData>? cdacFields = null;
#if DEBUG
        if (_legacy is not null)
            cdacFields = new();
#endif
        int hr = HResults.S_OK;
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle? thExactHandle = vmThExact == 0 ? null : rts.GetTypeHandle(vmThExact);
            if (vmThApprox == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;

            ITypeHandle thApproxHandle = rts.GetTypeHandle(vmThApprox);
            cdacObjectSize = rts.GetNumInstanceFieldBytes(thApproxHandle);

            CollectFieldsForDbi(rts, thExactHandle, thApproxHandle, (delegate* unmanaged<FieldData*, void*, void>)fpCallback, pUserData, cdacFields);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        if (hr == HResults.S_OK && !pObjectSize.IsNullRef)
            pObjectSize.Value = cdacObjectSize;

#if DEBUG
        if (_legacy is not null)
        {
            ValidateEnumerateFieldsAgainstLegacy(
                nameof(IDacDbiInterface.EnumerateInstantiationFields),
                cdacObjectSize,
                cdacFields,
                hr,
                (pSize, pUser) => _legacy!.EnumerateInstantiationFields(vmAssembly, vmThExact, vmThApprox, pSize, (nint)(delegate* unmanaged<FieldData*, void*, void>)&CollectFieldDataCallback, pUser));
        }
#endif
        return hr;
    }

    // Mirrors native DacDbiInterfaceImpl::CollectFields. Iterates the regular FieldDescs first
    // then EnC-added instance fields, then EnC-added static fields.
    private void CollectFieldsForDbi(
        IRuntimeTypeSystem rts,
        ITypeHandle? thExact,
        ITypeHandle thApprox,
        delegate* unmanaged<FieldData*, void*, void> fpCallback,
        nint pUserData,
        List<FieldData>? cdacFields)
    {
        TargetPointer gcStaticsBase = TargetPointer.Null;
        TargetPointer nonGCStaticsBase = TargetPointer.Null;
        if (thExact is not null && !rts.IsCollectible(thExact))
        {
            gcStaticsBase = rts.GetGCStaticsBasePointer(thExact);
            nonGCStaticsBase = rts.GetNonGCStaticsBasePointer(thExact);
        }

        IRuntimeMutableTypeSystem? mts = _target.Contracts.TryGetContract<IRuntimeMutableTypeSystem>(out IRuntimeMutableTypeSystem enc) ? enc : null;

        foreach (TargetPointer fdPtr in rts.GetFieldDescList(thApprox))
            EmitFieldData(rts, mts, fdPtr, gcStaticsBase, nonGCStaticsBase, fpCallback, pUserData, cdacFields);

        if (mts is not null)
        {
            foreach (TargetPointer fdPtr in mts.EnumerateAddedFieldDescs(thApprox, staticFields: false))
                EmitFieldData(rts, mts, fdPtr, gcStaticsBase, nonGCStaticsBase, fpCallback, pUserData, cdacFields);
            foreach (TargetPointer fdPtr in mts.EnumerateAddedFieldDescs(thApprox, staticFields: true))
                EmitFieldData(rts, mts, fdPtr, gcStaticsBase, nonGCStaticsBase, fpCallback, pUserData, cdacFields);
        }
    }

    // Mirrors native DacDbiInterfaceImpl::ComputeFieldData for one FieldDesc and then invokes the
    // user callback.
    private static void EmitFieldData(
        IRuntimeTypeSystem rts,
        IRuntimeMutableTypeSystem? mts,
        TargetPointer fdPtr,
        TargetPointer gcStaticsBase,
        TargetPointer nonGCStaticsBase,
        delegate* unmanaged<FieldData*, void*, void> fpCallback,
        nint pUserData,
        List<FieldData>? cdacFields)
    {
        bool isStatic = rts.IsFieldDescStatic(fdPtr);
        CorElementType type = rts.GetFieldDescType(fdPtr);
        bool isPrimitive = IsPrimitiveType(type);

        FieldData fd = default;
        fd.m_fldMetadataToken = rts.GetFieldDescMemberDef(fdPtr);
        fd.m_fFldIsStatic = isStatic ? (byte)1 : (byte)0;
        fd.m_fFldIsPrimitive = isPrimitive ? (byte)1 : (byte)0;
        fd.m_fldSignatureCache = 0;
        fd.m_fldSignatureCacheSize = 0;
        fd.m_vmFieldDesc = fdPtr.Value;

        bool isEnCNew = mts?.IsFieldDescEnCNew(fdPtr) ?? false;
        if (isEnCNew)
        {
            // Mirrors native: storage not yet available; carry the FieldDesc pointer through
            // m_vmFieldDesc and clear the address-related flags (TLS/RVA/collectible).
            fd.m_fFldStorageAvailable = Interop.BOOL.FALSE;
            fd.m_fFldIsTLS = 0;
            fd.m_fFldIsRVA = 0;
            fd.m_fFldIsCollectibleStatic = 0;
        }
        if (!isEnCNew)
        {
            fd.m_fFldStorageAvailable = Interop.BOOL.TRUE;
            bool isTLS = rts.IsFieldDescThreadStatic(fdPtr);
            bool isRVA = rts.IsFieldDescRVA(fdPtr);
            bool isCollectibleStatic = false;
            if (isStatic)
            {
                TargetPointer enclosingMT = rts.GetMTOfEnclosingClass(fdPtr);
                if (enclosingMT != TargetPointer.Null)
                {
                    ITypeHandle enclosingTh = rts.GetTypeHandle(enclosingMT);
                    isCollectibleStatic = rts.IsCollectible(enclosingTh);
                }
            }

            fd.m_fFldIsTLS = isTLS ? (byte)1 : (byte)0;
            fd.m_fFldIsRVA = isRVA ? (byte)1 : (byte)0;
            fd.m_fFldIsCollectibleStatic = isCollectibleStatic ? (byte)1 : (byte)0;

            if (isStatic)
            {
                if (isRVA)
                {
                    TargetPointer addr = rts.GetFieldDescStaticAddress(fdPtr, unboxValueTypes: false);
                    fd.m_pFldStaticAddress = addr.Value;
                }
                else if (!isTLS && !isCollectibleStatic)
                {
                    TargetPointer baseAddr = isPrimitive ? nonGCStaticsBase : gcStaticsBase;
                    if (baseAddr != TargetPointer.Null)
                    {
                        uint offset = rts.GetFieldDescOffset(fdPtr, null);
                        fd.m_pFldStaticAddress = baseAddr + offset;
                    }
                }
            }
            else
            {
                // instance: store the offset
                uint offset = rts.GetFieldDescOffset(fdPtr, null);
                fd.m_fldInstanceOffset = offset;
            }
        }

#if DEBUG
        cdacFields?.Add(fd);
#endif
        fpCallback(&fd, (void*)pUserData);
    }

    private static bool IsPrimitiveType(CorElementType type)
    {
        return (type < CorElementType.Ptr)
            || type == CorElementType.I
            || type == CorElementType.U;
    }

#if DEBUG
    [UnmanagedCallersOnly]
    private static void CollectFieldDataCallback(FieldData* data, void* pUserData)
    {
        GCHandle handle = GCHandle.FromIntPtr((nint)pUserData);
        ((List<FieldData>)handle.Target!).Add(*data);
    }

    private delegate int LegacyEnumerateFieldsFn(DacNullableByRef<nuint> pObjectSize, nint pUserData);

    private static void ValidateEnumerateFieldsAgainstLegacy(string label, nuint cdacObjectSize, List<FieldData>? cdacFields, int hr, LegacyEnumerateFieldsFn legacyEnumerate)
    {
        List<FieldData> dacFields = new();
        GCHandle dacHandle = GCHandle.Alloc(dacFields);
        nuint dacObjectSize = 0;
        int hrLocal = legacyEnumerate(new(ref dacObjectSize), GCHandle.ToIntPtr(dacHandle));
        dacHandle.Free();
        Debug.ValidateHResult(hr, hrLocal);
        if (hr == HResults.S_OK)
        {
            Debug.Assert(cdacObjectSize == dacObjectSize, $"{label} object size mismatch - cDAC: {cdacObjectSize}, DAC: {dacObjectSize}");
            AssertFieldListsEqual(cdacFields, dacFields, label);
        }
    }

    private static void AssertFieldListsEqual(List<FieldData>? cdacFields, List<FieldData> dacFields, string label)
    {
        Debug.Assert(cdacFields!.Count == dacFields.Count, $"{label} field count mismatch - cDAC: {cdacFields!.Count}, DAC: {dacFields.Count}");
        int n = Math.Min(cdacFields!.Count, dacFields.Count);
        for (int i = 0; i < n; i++)
        {
            FieldData c = cdacFields![i];
            FieldData d = dacFields[i];
            Debug.Assert(c.m_fldMetadataToken == d.m_fldMetadataToken, $"{label} field[{i}] m_fldMetadataToken mismatch - cDAC: 0x{c.m_fldMetadataToken:x}, DAC: 0x{d.m_fldMetadataToken:x}");
            Debug.Assert(c.m_fFldStorageAvailable == d.m_fFldStorageAvailable, $"{label} field[{i}] m_fFldStorageAvailable mismatch - cDAC: {c.m_fFldStorageAvailable}, DAC: {d.m_fFldStorageAvailable}");
            Debug.Assert(c.m_fFldIsStatic == d.m_fFldIsStatic, $"{label} field[{i}] m_fFldIsStatic mismatch - cDAC: {c.m_fFldIsStatic}, DAC: {d.m_fFldIsStatic}");
            Debug.Assert(c.m_fFldIsRVA == d.m_fFldIsRVA, $"{label} field[{i}] m_fFldIsRVA mismatch - cDAC: {c.m_fFldIsRVA}, DAC: {d.m_fFldIsRVA}");
            Debug.Assert(c.m_fFldIsTLS == d.m_fFldIsTLS, $"{label} field[{i}] m_fFldIsTLS mismatch - cDAC: {c.m_fFldIsTLS}, DAC: {d.m_fFldIsTLS}");
            Debug.Assert(c.m_fFldIsPrimitive == d.m_fFldIsPrimitive, $"{label} field[{i}] m_fFldIsPrimitive mismatch - cDAC: {c.m_fFldIsPrimitive}, DAC: {d.m_fFldIsPrimitive}");
            Debug.Assert(c.m_fFldIsCollectibleStatic == d.m_fFldIsCollectibleStatic, $"{label} field[{i}] m_fFldIsCollectibleStatic mismatch - cDAC: {c.m_fFldIsCollectibleStatic}, DAC: {d.m_fFldIsCollectibleStatic}");
            Debug.Assert(c.m_fldInstanceOffset == d.m_fldInstanceOffset, $"{label} field[{i}] m_fldInstanceOffset mismatch - cDAC: 0x{c.m_fldInstanceOffset:x}, DAC: 0x{d.m_fldInstanceOffset:x}");
            Debug.Assert(c.m_pFldStaticAddress == d.m_pFldStaticAddress, $"{label} field[{i}] m_pFldStaticAddress mismatch - cDAC: 0x{c.m_pFldStaticAddress:x}, DAC: 0x{d.m_pFldStaticAddress:x}");
            Debug.Assert(c.m_vmFieldDesc == d.m_vmFieldDesc, $"{label} field[{i}] m_vmFieldDesc mismatch - cDAC: 0x{c.m_vmFieldDesc:x}, DAC: 0x{d.m_vmFieldDesc:x}");
        }
    }
#endif

    public int TypeHandleToExpandedTypeInfo(AreValueTypesBoxed boxed, ulong vmTypeHandle, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pTypeInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle th = rts.GetTypeHandle(new TargetPointer(vmTypeHandle));
            fixed (DebuggerIPCE_ExpandedTypeData* pData = &pTypeInfo.Value)
                TypeHandleToExpandedTypeInfoImpl(rts, boxed, th, pData);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DebuggerIPCE_ExpandedTypeData dataLocal = default;
            int hrLocal = _legacy.TypeHandleToExpandedTypeInfo(boxed, vmTypeHandle, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                fixed (DebuggerIPCE_ExpandedTypeData* pData = &pTypeInfo.Value)
                    ValidateExpandedTypeData(pData, &dataLocal);
            }
        }
#endif
        return hr;
    }

    public int GetObjectExpandedTypeInfo(AreValueTypesBoxed boxed, ulong addr, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pTypeInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer mtAddr = _target.Contracts.Object.GetMethodTableAddress(new TargetPointer(addr));
            ITypeHandle th = rts.GetTypeHandle(mtAddr);
            fixed (DebuggerIPCE_ExpandedTypeData* pData = &pTypeInfo.Value)
                TypeHandleToExpandedTypeInfoImpl(rts, boxed, th, pData);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DebuggerIPCE_ExpandedTypeData dataLocal = default;
            int hrLocal = _legacy.GetObjectExpandedTypeInfo(boxed, addr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                fixed (DebuggerIPCE_ExpandedTypeData* pData = &pTypeInfo.Value)
                    ValidateExpandedTypeData(pData, &dataLocal);
            }
        }
#endif
        return hr;
    }

#if DEBUG
    private static void ValidateExpandedTypeData(DebuggerIPCE_ExpandedTypeData* cdac, DebuggerIPCE_ExpandedTypeData* dac)
    {
        Debug.Assert(cdac->elementType == dac->elementType,
            $"cDAC elementType: {cdac->elementType}, DAC: {dac->elementType}");
        switch ((CorElementType)ReadLittleEndian(cdac->elementType))
        {
            case CorElementType.Class:
            case CorElementType.ValueType:
                Debug.Assert(cdac->ClassTypeData_metadataToken == dac->ClassTypeData_metadataToken,
                    $"cDAC ClassTypeData.metadataToken: {cdac->ClassTypeData_metadataToken:x}, DAC: {dac->ClassTypeData_metadataToken:x}");
                Debug.Assert(cdac->ClassTypeData_vmAssembly == dac->ClassTypeData_vmAssembly,
                    $"cDAC ClassTypeData.vmAssembly: {cdac->ClassTypeData_vmAssembly:x}, DAC: {dac->ClassTypeData_vmAssembly:x}");
                Debug.Assert(cdac->ClassTypeData_typeHandle == dac->ClassTypeData_typeHandle,
                    $"cDAC ClassTypeData.typeHandle: {cdac->ClassTypeData_typeHandle:x}, DAC: {dac->ClassTypeData_typeHandle:x}");
                break;
            case CorElementType.Array:
            case CorElementType.SzArray:
                Debug.Assert(cdac->ArrayTypeData_arrayRank == dac->ArrayTypeData_arrayRank,
                    $"cDAC ArrayTypeData.arrayRank: {cdac->ArrayTypeData_arrayRank}, DAC: {dac->ArrayTypeData_arrayRank}");
                Debug.Assert(cdac->ArrayTypeData_arrayTypeArg.elementType == dac->ArrayTypeData_arrayTypeArg.elementType,
                    $"cDAC ArrayTypeData.arrayTypeArg.elementType: {cdac->ArrayTypeData_arrayTypeArg.elementType}, DAC: {dac->ArrayTypeData_arrayTypeArg.elementType}");
                Debug.Assert(cdac->ArrayTypeData_arrayTypeArg.metadataToken == dac->ArrayTypeData_arrayTypeArg.metadataToken,
                    $"cDAC ArrayTypeData.arrayTypeArg.metadataToken: {cdac->ArrayTypeData_arrayTypeArg.metadataToken:x}, DAC: {dac->ArrayTypeData_arrayTypeArg.metadataToken:x}");
                Debug.Assert(cdac->ArrayTypeData_arrayTypeArg.vmAssembly == dac->ArrayTypeData_arrayTypeArg.vmAssembly,
                    $"cDAC ArrayTypeData.arrayTypeArg.vmAssembly: {cdac->ArrayTypeData_arrayTypeArg.vmAssembly:x}, DAC: {dac->ArrayTypeData_arrayTypeArg.vmAssembly:x}");
                Debug.Assert(cdac->ArrayTypeData_arrayTypeArg.vmTypeHandle == dac->ArrayTypeData_arrayTypeArg.vmTypeHandle,
                    $"cDAC ArrayTypeData.arrayTypeArg.vmTypeHandle: {cdac->ArrayTypeData_arrayTypeArg.vmTypeHandle:x}, DAC: {dac->ArrayTypeData_arrayTypeArg.vmTypeHandle:x}");
                break;
            case CorElementType.Ptr:
            case CorElementType.Byref:
                Debug.Assert(cdac->UnaryTypeData_unaryTypeArg.elementType == dac->UnaryTypeData_unaryTypeArg.elementType,
                    $"cDAC UnaryTypeData.unaryTypeArg.elementType: {cdac->UnaryTypeData_unaryTypeArg.elementType}, DAC: {dac->UnaryTypeData_unaryTypeArg.elementType}");
                Debug.Assert(cdac->UnaryTypeData_unaryTypeArg.metadataToken == dac->UnaryTypeData_unaryTypeArg.metadataToken,
                    $"cDAC UnaryTypeData.unaryTypeArg.metadataToken: {cdac->UnaryTypeData_unaryTypeArg.metadataToken:x}, DAC: {dac->UnaryTypeData_unaryTypeArg.metadataToken:x}");
                Debug.Assert(cdac->UnaryTypeData_unaryTypeArg.vmAssembly == dac->UnaryTypeData_unaryTypeArg.vmAssembly,
                    $"cDAC UnaryTypeData.unaryTypeArg.vmAssembly: {cdac->UnaryTypeData_unaryTypeArg.vmAssembly:x}, DAC: {dac->UnaryTypeData_unaryTypeArg.vmAssembly:x}");
                Debug.Assert(cdac->UnaryTypeData_unaryTypeArg.vmTypeHandle == dac->UnaryTypeData_unaryTypeArg.vmTypeHandle,
                    $"cDAC UnaryTypeData.unaryTypeArg.vmTypeHandle: {cdac->UnaryTypeData_unaryTypeArg.vmTypeHandle:x}, DAC: {dac->UnaryTypeData_unaryTypeArg.vmTypeHandle:x}");
                break;
            case CorElementType.FnPtr:
                Debug.Assert(cdac->NaryTypeData_typeHandle == dac->NaryTypeData_typeHandle,
                    $"cDAC NaryTypeData.typeHandle: {cdac->NaryTypeData_typeHandle:x}, DAC: {dac->NaryTypeData_typeHandle:x}");
                break;
        }
    }
#endif

    public int GetTypeHandle(ulong vmModule, uint metadataToken, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer module = new TargetPointer(vmModule);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(module);
            switch ((EcmaMetadataUtils.TokenType)(metadataToken & EcmaMetadataUtils.TokenTypeMask))
            {
                case EcmaMetadataUtils.TokenType.mdtTypeDef:
                    pRetVal.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeDefToMethodTable, metadataToken, out var _).Value;
                    break;
                case EcmaMetadataUtils.TokenType.mdtTypeRef:
                    pRetVal.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeRefToMethodTable, metadataToken, out var _).Value;
                    break;
                default:
                    throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
            }
            if (pRetVal.Value == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetTypeHandle(vmModule, metadataToken, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetApproxTypeHandle(DacNullableByRef<TypeInfoList> pTypeData, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pTypeData.IsNullRef || pRetVal.IsNullRef)
            return HResults.E_POINTER;
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;

            TargetPointer canonMtPtr = rts.GetWellKnownMethodTable(WellKnownMethodTable.Canon);
            if (canonMtPtr == TargetPointer.Null)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
            ITypeHandle canonTh = rts.GetTypeHandle(canonMtPtr);

            TypeDataWalk walk = new TypeDataWalk(_target, rts, canonTh, (DebuggerIPCE_TypeArgData*)pTypeData.Value.m_pList, (uint)pTypeData.Value.m_nEntries);
            ITypeHandle? th = walk.ReadLoadedTypeHandle();
            if (th is null)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
            pRetVal.Value = th.Address.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong vmLocal = default;
            int hrLocal = _legacy.GetApproxTypeHandle(pTypeData, new(ref vmLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == vmLocal, $"cDAC: {pRetVal.Value:x}, DAC: {vmLocal:x}");
        }
#endif
        return hr;
    }


    public int GetExactTypeHandle(DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pTypeData, DacNullableByRef<ArgInfoList> pArgInfo, DacNullableByRef<ulong> pVmTypeHandle)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (pVmTypeHandle.IsNullRef || pTypeData.IsNullRef || pArgInfo.IsNullRef)
            return HResults.E_POINTER;
        pVmTypeHandle.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle? th = null;
            CorElementType et = (CorElementType)ReadLittleEndian(pTypeData.Value.elementType);
            switch (et)
            {
                case CorElementType.Array:
                case CorElementType.SzArray:
                    th = GetExactArrayTypeHandle(rts, ref pTypeData.Value, ref pArgInfo.Value);
                    break;
                case CorElementType.Ptr:
                case CorElementType.Byref:
                    th = GetExactPtrOrByRefTypeHandle(rts, ref pTypeData.Value, ref pArgInfo.Value);
                    break;
                case CorElementType.Class:
                case CorElementType.ValueType:
                    th = GetExactClassTypeHandle(rts, ref pTypeData.Value, ref pArgInfo.Value);
                    break;
                case CorElementType.FnPtr:
                    th = GetExactFnPtrTypeHandle(rts, ref pArgInfo.Value);
                    break;
                default:
                    th = rts.GetPrimitiveType(et);
                    break;
            }
            if (th is null)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
            pVmTypeHandle.Value = th.Address.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong vmLocal = default;
            int hrLocal = _legacy.GetExactTypeHandle(pTypeData, pArgInfo, new(ref vmLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pVmTypeHandle.Value == vmLocal, $"cDAC: {pVmTypeHandle.Value:x}, DAC: {vmLocal:x}");
        }
#endif
        return hr;
    }

    private ITypeHandle BasicTypeInfoToTypeHandle(IRuntimeTypeSystem rts, DebuggerIPCE_BasicTypeData* pData)
    {
        CorElementType et = (CorElementType)ReadLittleEndian(pData->elementType);
        ITypeHandle th;
        switch (et)
        {
            case CorElementType.Array:
            case CorElementType.SzArray:
            case CorElementType.Ptr:
            case CorElementType.Byref:
            case CorElementType.FnPtr:
                ulong vmTh = ReadLittleEndian(pData->vmTypeHandle);
                if (vmTh == 0)
                    throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
                th = rts.GetTypeHandle(new TargetPointer(vmTh));
                break;
            case CorElementType.Class:
            case CorElementType.ValueType:
                th = GetClassOrValueTypeHandle(rts, pData);
                break;
            default:
                th = rts.GetPrimitiveType(et);
                break;
        }
        if (th.Address == TargetPointer.Null)
            throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
        return th;
    }

    private ITypeHandle GetClassOrValueTypeHandle(IRuntimeTypeSystem rts, DebuggerIPCE_BasicTypeData* pData)
    {
        ulong vmTh = ReadLittleEndian(pData->vmTypeHandle);
        if (vmTh != 0)
            return rts.GetTypeHandle(new TargetPointer(vmTh));

        ulong vmAssembly = ReadLittleEndian(pData->vmAssembly);
        uint metadataToken = ReadLittleEndian(pData->metadataToken);
        return LookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);
    }

    private ITypeHandle GetExactArrayTypeHandle(IRuntimeTypeSystem rts, ref DebuggerIPCE_ExpandedTypeData topLevel, ref ArgInfoList argInfo)
    {
        if (argInfo.m_nEntries != 1)
            throw new ArgumentException($"Array type with arg count: {argInfo.m_nEntries}");
        ITypeHandle elementType = BasicTypeInfoToTypeHandle(rts, &((DebuggerIPCE_BasicTypeData*)argInfo.m_pList)[0]);
        CorElementType et = (CorElementType)ReadLittleEndian(topLevel.elementType);
        int rank = (int)ReadLittleEndian(topLevel.ArrayTypeData_arrayRank);
        return rts.GetConstructedType(elementType, et, rank, ImmutableArray<ITypeHandle?>.Empty)
            ?? throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
    }

    private ITypeHandle GetExactPtrOrByRefTypeHandle(IRuntimeTypeSystem rts, ref DebuggerIPCE_ExpandedTypeData topLevel, ref ArgInfoList argInfo)
    {
        if (argInfo.m_nEntries != 1)
            throw new ArgumentException($"Pointer or byref type with arg count: {argInfo.m_nEntries}");
        ITypeHandle referent = BasicTypeInfoToTypeHandle(rts, &((DebuggerIPCE_BasicTypeData*)argInfo.m_pList)[0]);
        CorElementType et = (CorElementType)ReadLittleEndian(topLevel.elementType);
        return rts.GetConstructedType(referent, et, 0, ImmutableArray<ITypeHandle?>.Empty)
            ?? throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
    }

    private ITypeHandle GetExactClassTypeHandle(IRuntimeTypeSystem rts, ref DebuggerIPCE_ExpandedTypeData topLevel, ref ArgInfoList argInfo)
    {
        ulong vmAssembly = ReadLittleEndian(topLevel.ClassTypeData_vmAssembly);
        uint metadataToken = ReadLittleEndian(topLevel.ClassTypeData_metadataToken);
        ITypeHandle typeConstructor = LookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);

        int argCount = argInfo.m_nEntries;
        if (argCount == 0)
            return typeConstructor;

        ImmutableArray<ITypeHandle?>.Builder builder = ImmutableArray.CreateBuilder<ITypeHandle?>(argCount);
        DebuggerIPCE_BasicTypeData* list = (DebuggerIPCE_BasicTypeData*)argInfo.m_pList;
        for (int i = 0; i < argCount; i++)
            builder.Add(BasicTypeInfoToTypeHandle(rts, &list[i]));

        return rts.GetConstructedType(typeConstructor, CorElementType.GenericInst, 0, builder.MoveToImmutable())
            ?? throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
    }

    private ITypeHandle GetExactFnPtrTypeHandle(IRuntimeTypeSystem rts, ref ArgInfoList argInfo)
    {
        int argCount = argInfo.m_nEntries;
        ImmutableArray<ITypeHandle?>.Builder builder = ImmutableArray.CreateBuilder<ITypeHandle?>(argCount);
        DebuggerIPCE_BasicTypeData* list = (DebuggerIPCE_BasicTypeData*)argInfo.m_pList;
        for (int i = 0; i < argCount; i++)
            builder.Add(BasicTypeInfoToTypeHandle(rts, &list[i]));

        // Non-default calling conventions are not supported.
        // Currently passes callConv=0 to match native DAC.
        return rts.GetConstructedType(null, CorElementType.FnPtr, 0, builder.MoveToImmutable())
            ?? throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
    }

    public int EnumerateMethodDescParams(ulong vmMethodDesc, ulong genericsToken, DacNullableByRef<uint> pcGenericClassTypeParams, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<DebuggerIPCE_ExpandedTypeData> entries = new();
#endif
        uint cClassParams = 0;
        try
        {
            if (vmMethodDesc == 0)
                throw new ArgumentException("MethodDesc cannot be null", nameof(vmMethodDesc));
            if (pcGenericClassTypeParams.IsNullRef)
                throw new ArgumentNullException(nameof(pcGenericClassTypeParams));
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            pcGenericClassTypeParams.Value = 0;
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.MethodDescHandle pRepMethod = rts.GetMethodDescHandle(vmMethodDesc);
            ITypeHandle thRepMt = rts.GetTypeHandle(rts.GetMethodTable(pRepMethod));

            // Try to resolve exact instantiations using the generics token. Fall back
            // to canonical when the token is unavailable, the method isn't shared, or any
            // resolution step fails (analogous to native's SanityCheck path).
            Contracts.MethodDescHandle pSpecificMethod = pRepMethod;
            ITypeHandle thSpecificClass = thRepMt;
            bool isExact = false;

            GenericContextLoc ctxLoc = rts.GetGenericContextLoc(pRepMethod);
            if (ctxLoc == GenericContextLoc.None)
            {
                isExact = true;
            }
            else if (genericsToken != 0)
            {
                try
                {
                    if (ctxLoc == GenericContextLoc.InstArgMethodDesc)
                    {
                        // RequiresInstMethodDescArg: token is a MethodDesc*.
                        pSpecificMethod = rts.GetMethodDescHandle(new TargetPointer(genericsToken));
                        thSpecificClass = rts.GetTypeHandle(rts.GetMethodTable(pSpecificMethod));
                        isExact = true;
                    }
                    else if (ctxLoc == GenericContextLoc.InstArgMethodTable)
                    {
                        // RequiresInstMethodTableArg: token is a MethodTable*.
                        thSpecificClass = rts.GetTypeHandle(new TargetPointer(genericsToken));
                        isExact = true;
                    }
                    else
                    {
                        // AcquiresInstMethodTableFromThis: token is some MethodTable*; it may be a
                        // subclass, so walk the parent chain to find the exact declaring class.
                        ITypeHandle thFromThis = rts.GetTypeHandle(new TargetPointer(genericsToken));
                        ITypeHandle? thMatch = GetMethodTableMatchingParentClass(rts, thFromThis, thRepMt);
                        if (thMatch is not null)
                        {
                            thSpecificClass = thMatch;
                            isExact = true;
                        }
                    }
                }
                catch (VirtualReadException)
                {
                    // Any failure resolving the exact token: fall back to canonical.
                    isExact = false;
                }
            }

            if (!isExact)
            {
                pSpecificMethod = pRepMethod;
                thSpecificClass = thRepMt;
            }

            // Project the specific class onto the method's declaring class to get the class instantiation.
            TargetPointer specMethodMtPtr = rts.GetMethodTable(pSpecificMethod);
            ITypeHandle thSpecMethodMt = rts.GetTypeHandle(specMethodMtPtr);
            ITypeHandle? thMatchingParent = GetMethodTableMatchingParentClass(rts, thSpecificClass, thSpecMethodMt);
            ReadOnlySpan<ITypeHandle> classInst = thMatchingParent is null
                ? default
                : rts.GetInstantiation(thMatchingParent);
            ReadOnlySpan<ITypeHandle> methodInst = rts.GetGenericMethodInstantiation(pSpecificMethod);

            cClassParams = (uint)classInst.Length;
            pcGenericClassTypeParams.Value = cClassParams;

            // Resolve the System.__Canon ITypeHandle for per-parameter fallback.
            TargetPointer canonMtPtr = rts.GetWellKnownMethodTable(WellKnownMethodTable.Canon);
            ITypeHandle thCanon = rts.GetTypeHandle(canonMtPtr);

            DebuggerIPCE_ExpandedTypeData entry;
            for (int i = 0; i < classInst.Length; i++)
            {
                FillExpandedTypeDataWithCanonFallback(rts, classInst[i], thCanon, &entry);
#if DEBUG
                entries.Add(entry);
#endif
                ((delegate* unmanaged<DebuggerIPCE_ExpandedTypeData*, nint, void>)fpCallback)(&entry, pUserData);
            }
            for (int i = 0; i < methodInst.Length; i++)
            {
                FillExpandedTypeDataWithCanonFallback(rts, methodInst[i], thCanon, &entry);
#if DEBUG
                entries.Add(entry);
#endif
                ((delegate* unmanaged<DebuggerIPCE_ExpandedTypeData*, nint, void>)fpCallback)(&entry, pUserData);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugExpandedTypeInfo.Clear();
            uint cClassParamsLocal = 0;
            delegate* unmanaged<DebuggerIPCE_ExpandedTypeData*, nint, void> debugCallbackPtr = &EnumExpandedTypeInfoCallback;
            int hrLocal = _legacy.EnumerateMethodDescParams(vmMethodDesc, genericsToken, new(ref cClassParamsLocal), (nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(cClassParams == cClassParamsLocal,
                    $"cDAC class params: {cClassParams}, DAC: {cClassParamsLocal}");

                List<DebuggerIPCE_ExpandedTypeData> legacyEntries = DebugExpandedTypeInfo;
                if (!entries.SequenceEqual(legacyEntries))
                {
                    Debug.Assert(entries.Count == legacyEntries.Count,
                        $"cDAC param count: {entries.Count}, DAC: {legacyEntries.Count}");

                    int compareCount = Math.Min(entries.Count, legacyEntries.Count);
                    for (int i = 0; i < compareCount; i++)
                    {
                        Debug.Assert(entries[i].Equals(legacyEntries[i]),
                            $"Type param {i} mismatch{Environment.NewLine}" +
                            $"  cDAC: ({FormatExpandedTypeData(entries[i])}){Environment.NewLine}" +
                            $"  DAC:  ({FormatExpandedTypeData(legacyEntries[i])})");
                    }
                }
            }
            DebugExpandedTypeInfo.Clear();
        }
#endif
        return hr;
    }

    public int GetThreadStaticAddress(ulong vmField, ulong vmRuntimeThread, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer fd = new TargetPointer(vmField);
            if (vmRuntimeThread == 0)
                throw new ArgumentException("vmRuntimeThread cannot be null for thread static fields");
            if (!rts.IsFieldDescThreadStatic(fd))
            {
                throw new NotImplementedException();
            }
            pRetVal.Value = rts.GetFieldDescThreadStaticAddress(fd, new TargetPointer(vmRuntimeThread)).Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetThreadStaticAddress(vmField, vmRuntimeThread, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetCollectibleTypeStaticAddress(ulong vmField, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer fd = new TargetPointer(vmField);
            pRetVal.Value = rts.GetFieldDescStaticAddress(fd, unboxValueTypes: false).Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetCollectibleTypeStaticAddress(vmField, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value}, DAC: {retValLocal}");
        }
#endif
        return hr;
    }

    public int GetEnCHangingFieldInfo(DacNullableByRef<EnCHangingFieldInfo> pEnCFieldInfo, DacNullableByRef<FieldData> pFieldData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            IRuntimeMutableTypeSystem mrts = _target.Contracts.RuntimeMutableTypeSystem;
            Contracts.ILoader loader = _target.Contracts.Loader;

            // Resolve the assembly and module
            ulong vmAssembly = ReadLittleEndian(pEnCFieldInfo.Value.objectTypeData.vmAssembly);
            uint metadataToken = ReadLittleEndian(pEnCFieldInfo.Value.objectTypeData.metadataToken);
            uint fldToken = pEnCFieldInfo.Value.fldToken;

            _ = LookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
            TargetPointer fieldDescPointer = loader.GetModuleLookupMapElement(
                moduleHandle,
                ModuleLookupMapKind.FieldDefToDesc,
                fldToken,
                out _);
            if (fieldDescPointer == TargetPointer.Null || mrts.DoesEnCFieldDescNeedFixup(fieldDescPointer))
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_ENC_HANGING_FIELD)!;

            bool isStatic = rts.IsFieldDescStatic(fieldDescPointer);
            TargetPointer fieldAddress;

            if (isStatic)
            {
                fieldAddress = mrts.GetEnCStaticFieldDataAddress(fieldDescPointer);
            }
            else
            {
                TargetPointer objectPointer = new TargetPointer(pEnCFieldInfo.Value.vmObject);
                fieldAddress = mrts.GetEnCInstanceFieldAddress(objectPointer, fieldDescPointer);
            }

            if (fieldAddress == TargetPointer.Null)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_ENC_HANGING_FIELD)!;

            // Fill the FieldData output struct
            pFieldData.Value = default;
            pFieldData.Value.m_fldMetadataToken = fldToken;
            pFieldData.Value.m_fFldStorageAvailable = Interop.BOOL.TRUE;
            pFieldData.Value.m_fFldIsStatic = isStatic ? (byte)1 : (byte)0;
            pFieldData.Value.m_vmFieldDesc = fieldDescPointer.Value;

            if (isStatic)
            {
                pFieldData.Value.m_pFldStaticAddress = fieldAddress.Value;
            }
            else
            {
                // Instance offset is: fieldAddress - (objectAddress + offsetToVars)
                ulong objectAddr = pEnCFieldInfo.Value.vmObject;
                ulong offsetToVars = pEnCFieldInfo.Value.offsetToVars;
                pFieldData.Value.m_fldInstanceOffset = fieldAddress.Value - (objectAddr + offsetToVars);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            FieldData fieldDataLocal = default;
            int hrLocal = _legacy.GetEnCHangingFieldInfo(pEnCFieldInfo, new(ref fieldDataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pFieldData.Value.m_fldMetadataToken == fieldDataLocal.m_fldMetadataToken,
                    $"cDAC m_fldMetadataToken: {pFieldData.Value.m_fldMetadataToken:X}, DAC: {fieldDataLocal.m_fldMetadataToken:X}");
                Debug.Assert(pFieldData.Value.m_fFldStorageAvailable == fieldDataLocal.m_fFldStorageAvailable,
                    $"cDAC m_fFldStorageAvailable: {pFieldData.Value.m_fFldStorageAvailable}, DAC: {fieldDataLocal.m_fFldStorageAvailable}");
                Debug.Assert(pFieldData.Value.m_fFldIsStatic == fieldDataLocal.m_fFldIsStatic,
                    $"cDAC m_fFldIsStatic: {pFieldData.Value.m_fFldIsStatic}, DAC: {fieldDataLocal.m_fFldIsStatic}");
                Debug.Assert(pFieldData.Value.m_fFldIsRVA == fieldDataLocal.m_fFldIsRVA,
                    $"cDAC m_fFldIsRVA: {pFieldData.Value.m_fFldIsRVA}, DAC: {fieldDataLocal.m_fFldIsRVA}");
                Debug.Assert(pFieldData.Value.m_fFldIsTLS == fieldDataLocal.m_fFldIsTLS,
                    $"cDAC m_fFldIsTLS: {pFieldData.Value.m_fFldIsTLS}, DAC: {fieldDataLocal.m_fFldIsTLS}");
                Debug.Assert(pFieldData.Value.m_fFldIsPrimitive == fieldDataLocal.m_fFldIsPrimitive,
                    $"cDAC m_fFldIsPrimitive: {pFieldData.Value.m_fFldIsPrimitive}, DAC: {fieldDataLocal.m_fFldIsPrimitive}");
                Debug.Assert(pFieldData.Value.m_fFldIsCollectibleStatic == fieldDataLocal.m_fFldIsCollectibleStatic,
                    $"cDAC m_fFldIsCollectibleStatic: {pFieldData.Value.m_fFldIsCollectibleStatic}, DAC: {fieldDataLocal.m_fFldIsCollectibleStatic}");
                Debug.Assert(pFieldData.Value.m_vmFieldDesc == fieldDataLocal.m_vmFieldDesc,
                    $"cDAC m_vmFieldDesc: {pFieldData.Value.m_vmFieldDesc:X}, DAC: {fieldDataLocal.m_vmFieldDesc:X}");
                if (pFieldData.Value.m_fFldIsStatic != 0)
                    Debug.Assert(pFieldData.Value.m_pFldStaticAddress == fieldDataLocal.m_pFldStaticAddress,
                        $"cDAC static addr: {pFieldData.Value.m_pFldStaticAddress:X}, DAC: {fieldDataLocal.m_pFldStaticAddress:X}");
                else
                    Debug.Assert(pFieldData.Value.m_fldInstanceOffset == fieldDataLocal.m_fldInstanceOffset,
                        $"cDAC instance offset: {pFieldData.Value.m_fldInstanceOffset:X}, DAC: {fieldDataLocal.m_fldInstanceOffset:X}");
            }
        }
#endif
        return hr;
    }

    internal ITypeHandle LookupTypeDefOrRefInAssembly(ulong vmAssembly, uint metadataToken)
    {
        ITypeHandle? th = TryLookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);
        if (th is null)
            throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
        return th;
    }

    internal ITypeHandle? TryLookupTypeDefOrRefInAssembly(ulong vmAssembly, uint metadataToken)
    {
        ILoader loader = _target.Contracts.Loader;
        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromAssemblyPtr(new TargetPointer(vmAssembly));
        TargetPointer mt;
        switch ((EcmaMetadataUtils.TokenType)(metadataToken & EcmaMetadataUtils.TokenTypeMask))
        {
            case EcmaMetadataUtils.TokenType.mdtTypeDef:
                mt = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeDefToMethodTable, metadataToken, out _);
                break;
            case EcmaMetadataUtils.TokenType.mdtTypeRef:
                mt = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeRefToMethodTable, metadataToken, out _);
                break;
            default:
                return null;
        }
        if (mt == TargetPointer.Null)
            return null;
        return rts.GetTypeHandle(mt);
    }

    public int EnumerateTypeHandleParams(ulong vmTypeHandle, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<DebuggerIPCE_ExpandedTypeData> entries = new();
#endif
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = rts.GetTypeHandle(new TargetPointer(vmTypeHandle));
            ReadOnlySpan<ITypeHandle> instantiation = rts.GetInstantiation(typeHandle);

            DebuggerIPCE_ExpandedTypeData entry;
            for (int i = 0; i < instantiation.Length; i++)
            {
                TypeHandleToExpandedTypeInfoImpl(rts, AreValueTypesBoxed.NoValueTypeBoxing, instantiation[i], &entry);
                ((delegate* unmanaged<DebuggerIPCE_ExpandedTypeData*, nint, void>)fpCallback)(&entry, pUserData);
#if DEBUG
                entries.Add(entry);
#endif
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugExpandedTypeInfo.Clear();
            delegate* unmanaged<DebuggerIPCE_ExpandedTypeData*, nint, void> debugCallbackPtr = &EnumExpandedTypeInfoCallback;
            int hrLocal = _legacy.EnumerateTypeHandleParams(vmTypeHandle, (nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                List<DebuggerIPCE_ExpandedTypeData> legacyEntries = DebugExpandedTypeInfo;
                if (!entries.SequenceEqual(legacyEntries))
                {
                    Debug.Assert(entries.Count == legacyEntries.Count,
                        $"cDAC param count: {entries.Count}, DAC: {legacyEntries.Count}");

                    int compareCount = Math.Min(entries.Count, legacyEntries.Count);
                    for (int i = 0; i < compareCount; i++)
                    {
                        Debug.Assert(entries[i].Equals(legacyEntries[i]),
                            $"Type param {i} mismatch{Environment.NewLine}" +
                            $"  cDAC: ({FormatExpandedTypeData(entries[i])}){Environment.NewLine}" +
                            $"  DAC:  ({FormatExpandedTypeData(legacyEntries[i])})");
                    }
                }
            }
            DebugExpandedTypeInfo.Clear();
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<DebuggerIPCE_ExpandedTypeData>? _debugExpandedTypeInfo;

    private static List<DebuggerIPCE_ExpandedTypeData> DebugExpandedTypeInfo
        => _debugExpandedTypeInfo ??= new();

    [UnmanagedCallersOnly]
    private static void EnumExpandedTypeInfoCallback(DebuggerIPCE_ExpandedTypeData* pTypeData, nint _)
    {
        DebugExpandedTypeInfo.Add(*pTypeData);
    }

    private static string FormatExpandedTypeData(DebuggerIPCE_ExpandedTypeData e) =>
        $"elementType={e.elementType}, " +
        $"token=0x{e.ClassTypeData_metadataToken:x}, " +
        $"vmAssembly=0x{e.ClassTypeData_vmAssembly:x}, " +
        $"vmTypeHandle=0x{e.ClassTypeData_typeHandle:x}";
#endif

    public int GetSimpleType(int simpleType, DacNullableByRef<uint> pMetadataToken, DacNullableByRef<ulong> pVmModule)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        Debug.Assert(!pVmModule.IsNullRef);
        pVmModule.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = rts.GetPrimitiveType((CorElementType)simpleType);

            Debug.Assert(!pMetadataToken.IsNullRef);
            pMetadataToken.Value = rts.GetTypeDefToken(typeHandle);

            TargetPointer module = rts.GetModule(typeHandle);
            if (module == TargetPointer.Null)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_TARGET_INCONSISTENT)!;

            pVmModule.Value = module.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint metadataTokenLocal = default;
            ulong vmModuleLocal = default;
            int hrLocal = _legacy.GetSimpleType(simpleType, new(ref metadataTokenLocal), new(ref vmModuleLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pMetadataToken.Value == metadataTokenLocal, $"cDAC: {pMetadataToken.Value}, DAC: {metadataTokenLocal}");
                Debug.Assert(pVmModule.Value == vmModuleLocal, $"cDAC: {pVmModule.Value}, DAC: {vmModuleLocal}");
            }
        }
#endif
        return hr;
    }

    public int IsExceptionObject(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer objectAddress = new TargetPointer(vmObject);
            TargetPointer parentMT = _target.Contracts.Object.GetMethodTableAddress(objectAddress);
            TargetPointer exceptionMT = rts.GetWellKnownMethodTable(WellKnownMethodTable.Exception);

            while (parentMT != TargetPointer.Null)
            {
                if (parentMT == exceptionMT)
                {
                    pResult.Value = Interop.BOOL.TRUE;
                    break;
                }

                ITypeHandle typeHandle = rts.GetTypeHandle(parentMT);
                parentMT = rts.GetParentMethodTable(typeHandle);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsExceptionObject(vmObject, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<(ulong VmAppDomain, ulong VmAssembly, ulong Ip, uint MethodDef, Interop.BOOL IsLastForeignExceptionFrame)>? _debugEnumerateStackFramesFromException;

    private static List<(ulong VmAppDomain, ulong VmAssembly, ulong Ip, uint MethodDef, Interop.BOOL IsLastForeignExceptionFrame)> DebugEnumerateStackFramesFromException
        => _debugEnumerateStackFramesFromException ??= new();

    [UnmanagedCallersOnly]
    private static void EnumerateStackFramesFromExceptionDebugCallback(ulong vmAppDomain, ulong vmAssembly, ulong ip, uint methodDef, Interop.BOOL isLastForeignExceptionFrame, nint _)
    {
        DebugEnumerateStackFramesFromException.Add((vmAppDomain, vmAssembly, ip, methodDef, isLastForeignExceptionFrame));
    }
#endif

    public int EnumerateStackFramesFromException(ulong vmObject, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<(ulong VmAppDomain, ulong VmAssembly, ulong Ip, uint MethodDef, Interop.BOOL IsLastForeignExceptionFrame)> frames = new();
#endif
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            ulong vmAppDomain = _target.Contracts.Loader.GetAppDomain().Value;

            IException exceptionContract = _target.Contracts.Exception;
            foreach (ExceptionStackFrameInfo frame in exceptionContract.GetExceptionStackFrames(new TargetPointer(vmObject)))
            {
                ResolveStubFrameAssemblyAndToken(frame.MethodDesc, out TargetPointer vmAssembly, out uint methodDef);
                Interop.BOOL isLastForeign = frame.IsLastForeignExceptionFrame ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
#if DEBUG
                frames.Add((vmAppDomain, vmAssembly.Value, frame.Ip.Value, methodDef, isLastForeign));
#endif
                ((delegate* unmanaged<ulong, ulong, ulong, uint, Interop.BOOL, nint, void>)fpCallback)(vmAppDomain, vmAssembly.Value, frame.Ip.Value, methodDef, isLastForeign, pUserData);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugEnumerateStackFramesFromException.Clear();
            delegate* unmanaged<ulong, ulong, ulong, uint, Interop.BOOL, nint, void> debugCallbackPtr = &EnumerateStackFramesFromExceptionDebugCallback;
            int hrLocal = _legacy.EnumerateStackFramesFromException(vmObject, (nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                List<(ulong VmAppDomain, ulong VmAssembly, ulong Ip, uint MethodDef, Interop.BOOL IsLastForeignExceptionFrame)> legacyFrames = DebugEnumerateStackFramesFromException;
                static string FormatFrame((ulong VmAppDomain, ulong VmAssembly, ulong Ip, uint MethodDef, Interop.BOOL IsLastForeignExceptionFrame) f)
                    => $"(AppDomain=0x{f.VmAppDomain:x}, Assembly=0x{f.VmAssembly:x}, Ip=0x{f.Ip:x}, MethodDef=0x{f.MethodDef:x}, IsLastForeignExceptionFrame={f.IsLastForeignExceptionFrame})";
                Debug.Assert(frames.SequenceEqual(legacyFrames),
                    $"Exception stack frame enumeration mismatch - "
                    + $"cDAC: [{string.Join(",", frames.Select(FormatFrame))}], "
                    + $"DAC: [{string.Join(",", legacyFrames.Select(FormatFrame))}]");
            }
            DebugEnumerateStackFramesFromException.Clear();
        }
#endif
        return hr;
    }

    public int IsRcw(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            IObject obj = _target.Contracts.Object;
            _ = obj.GetBuiltInComData(new TargetPointer(vmObject), out TargetPointer rcw, out _, out _);
            pResult.Value = rcw != TargetPointer.Null ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsRcw(vmObject, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<ulong>? _debugEnumerateRcwCachedInterfacePointers;

    private static List<ulong> DebugEnumerateRcwCachedInterfacePointers
        => _debugEnumerateRcwCachedInterfacePointers ??= new();

    [UnmanagedCallersOnly]
    private static void EnumerateRcwCachedInterfacePointersDebugCallback(ulong itfPtr, nint _)
    {
        DebugEnumerateRcwCachedInterfacePointers.Add(itfPtr);
    }
#endif

    public int EnumerateRcwCachedInterfacePointers(ulong vmObject, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<ulong> itfPtrs = new();
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            IObject obj = _target.Contracts.Object;
            _ = obj.GetBuiltInComData(new TargetPointer(vmObject), out TargetPointer rcw, out _, out _);
            if (rcw != TargetPointer.Null)
            {
                IBuiltInCOM builtInCom = _target.Contracts.BuiltInCOM;
                foreach ((TargetPointer methodTable, TargetPointer unknown) in builtInCom.GetRCWInterfaces(rcw))
                {
                    if (methodTable != TargetPointer.Null && unknown != TargetPointer.Null)
                        itfPtrs.Add(unknown.Value);
                }
            }

            foreach (ulong itfPtr in itfPtrs)
                ((delegate* unmanaged<ulong, nint, void>)fpCallback)(itfPtr, pUserData);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugEnumerateRcwCachedInterfacePointers.Clear();
            delegate* unmanaged<ulong, nint, void> debugCallbackPtr = &EnumerateRcwCachedInterfacePointersDebugCallback;
            int hrLocal = _legacy.EnumerateRcwCachedInterfacePointers(vmObject, (nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK)
            {
                List<ulong> legacyItfPtrs = DebugEnumerateRcwCachedInterfacePointers;
                Debug.Assert(itfPtrs.SequenceEqual(legacyItfPtrs),
                    $"cDAC: [{string.Join(",", itfPtrs.Select(p => $"0x{p:x}"))}], DAC: [{string.Join(",", legacyItfPtrs.Select(p => $"0x{p:x}"))}]");
            }
            DebugEnumerateRcwCachedInterfacePointers.Clear();
        }
#endif
        return hr;
    }

    public int GetTypedByRefInfo(ulong pTypedByRef, DacNullableByRef<ulong> pObjRef, DacNullableByRef<DebuggerIPCE_BasicTypeData> pTypedByRefType)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pObjRef.Value = 0;
        pTypedByRefType.Value = default;
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TypedByRefInfo info = rts.GetTypedByRefInfo(pTypedByRef);
            ITypeHandle th = rts.GetTypeHandle(info.TypeHandle);
            FillBasicTypeInfo(rts, th, out DebuggerIPCE_BasicTypeData typeData);
            pTypedByRefType.Value = typeData;
            pObjRef.Value = info.Data.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong objRefLocal = 0;
            DebuggerIPCE_BasicTypeData typeLocal = default;
            int hrLocal = _legacy.GetTypedByRefInfo(pTypedByRef, new(ref objRefLocal), new(ref typeLocal));
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(pObjRef.Value == objRefLocal, $"cDAC objRef: 0x{pObjRef.Value:x}, DAC: 0x{objRefLocal:x}");
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTypedByRefType.Value.elementType == typeLocal.elementType,
                    $"cDAC elementType: {pTypedByRefType.Value.elementType}, DAC: {typeLocal.elementType}");
                Debug.Assert(pTypedByRefType.Value.metadataToken == typeLocal.metadataToken,
                    $"cDAC metadataToken: 0x{pTypedByRefType.Value.metadataToken:x}, DAC: 0x{typeLocal.metadataToken:x}");
                Debug.Assert(pTypedByRefType.Value.vmAssembly == typeLocal.vmAssembly,
                    $"cDAC vmAssembly: 0x{pTypedByRefType.Value.vmAssembly:x}, DAC: 0x{typeLocal.vmAssembly:x}");
            }
        }
#endif
        return hr;
    }

    public int GetStringData(ulong objectAddress, DacNullableByRef<uint> pLength, DacNullableByRef<uint> pOffsetToStringBase)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer mtAddr = _target.Contracts.Object.GetMethodTableAddress(objectAddress);
            ITypeHandle th = rts.GetTypeHandle(mtAddr);
            if (!rts.IsString(th))
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_TARGET_INCONSISTENT)!;
            }
            _target.Contracts.Object.GetStringData(objectAddress, out uint length, out uint offset);
            pLength.Value = length;
            pOffsetToStringBase.Value = offset;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint lengthLocal = 0, offsetLocal = 0;
            int hrLocal = _legacy.GetStringData(objectAddress, new(ref lengthLocal), new(ref offsetLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pLength.Value == lengthLocal, $"cDAC length: {pLength.Value}, DAC: {lengthLocal}");
                Debug.Assert(pOffsetToStringBase.Value == offsetLocal, $"cDAC offsetToStringBase: {pOffsetToStringBase.Value}, DAC: {offsetLocal}");
            }
        }
#endif
        return hr;
    }

    public int GetArrayData(ulong objectAddress, DacNullableByRef<Interop.BOOL> pIsValidArray, DacNullableByRef<DacDbiArrayInfo> pArrayInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pIsValidArray.Value = Interop.BOOL.FALSE;
        pArrayInfo.Value = default;
        int hr = HResults.S_OK;
        try
        {
            IObject objectContract = _target.Contracts.Object;
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer mt = objectContract.GetMethodTableAddress(objectAddress);
            ITypeHandle th = rts.GetTypeHandle(mt);
            if (rts.IsArray(th, out uint rank))
            {
                TargetPointer dataStart = objectContract.GetArrayData(objectAddress, out uint numComponents, out TargetPointer boundsStart, out TargetPointer lowerBounds, out _, out _);
                pIsValidArray.Value = Interop.BOOL.TRUE;

                uint offsetToArrayBase = (uint)(dataStart - objectAddress);
                uint offsetToUpperBounds = 0;
                uint offsetToLowerBounds = 0;
                if (rts.GetSignatureCorElementType(th) == CorElementType.Array)
                {
                    offsetToUpperBounds = (uint)(boundsStart - objectAddress);
                    offsetToLowerBounds = (uint)(lowerBounds - objectAddress);
                }

                pArrayInfo.Value.rank = rank;
                pArrayInfo.Value.componentCount = numComponents;
                pArrayInfo.Value.offsetToArrayBase = offsetToArrayBase;
                pArrayInfo.Value.offsetToUpperBounds = offsetToUpperBounds;
                pArrayInfo.Value.offsetToLowerBounds = offsetToLowerBounds;
                pArrayInfo.Value.elementSize = rts.GetComponentSize(th);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL isValidLocal = default;
            DacDbiArrayInfo arrayInfoLocal = default;
            int hrLocal = _legacy.GetArrayData(objectAddress, new(ref isValidLocal), new(ref arrayInfoLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pIsValidArray.Value == isValidLocal, $"cDAC isValidArray: {pIsValidArray.Value}, DAC: {isValidLocal}");
                if (pIsValidArray.Value == Interop.BOOL.TRUE)
                {
                    Debug.Assert(pArrayInfo.Value.rank == arrayInfoLocal.rank, $"cDAC rank: {pArrayInfo.Value.rank}, DAC: {arrayInfoLocal.rank}");
                    Debug.Assert(pArrayInfo.Value.componentCount == arrayInfoLocal.componentCount, $"cDAC componentCount: {pArrayInfo.Value.componentCount}, DAC: {arrayInfoLocal.componentCount}");
                    Debug.Assert(pArrayInfo.Value.offsetToArrayBase == arrayInfoLocal.offsetToArrayBase, $"cDAC offsetToArrayBase: {pArrayInfo.Value.offsetToArrayBase}, DAC: {arrayInfoLocal.offsetToArrayBase}");
                    Debug.Assert(pArrayInfo.Value.offsetToUpperBounds == arrayInfoLocal.offsetToUpperBounds, $"cDAC offsetToUpperBounds: {pArrayInfo.Value.offsetToUpperBounds}, DAC: {arrayInfoLocal.offsetToUpperBounds}");
                    Debug.Assert(pArrayInfo.Value.offsetToLowerBounds == arrayInfoLocal.offsetToLowerBounds, $"cDAC offsetToLowerBounds: {pArrayInfo.Value.offsetToLowerBounds}, DAC: {arrayInfoLocal.offsetToLowerBounds}");
                    Debug.Assert(pArrayInfo.Value.elementSize == arrayInfoLocal.elementSize, $"cDAC elementSize: {pArrayInfo.Value.elementSize}, DAC: {arrayInfoLocal.elementSize}");
                }
            }
        }
#endif
        return hr;
    }

    public int GetBasicObjectInfo(ulong objectAddress, DacNullableByRef<Interop.BOOL> pIsValidRef, DacNullableByRef<uint> pObjSize, DacNullableByRef<uint> pObjOffsetToVars, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pObjTypeData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            pIsValidRef.Value = Interop.BOOL.TRUE;
            pObjSize.Value = 0;
            pObjOffsetToVars.Value = 0;
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            // verify the object reference is readable and has a valid MethodTable
            ITypeHandle? th = null;
            try
            {
                TargetPointer mt = _target.Contracts.Object.GetMethodTableAddress(objectAddress);
                th = rts.GetTypeHandle(mt);
            }
            catch
            {
                pIsValidRef.Value = Interop.BOOL.FALSE;
            }

            if (pIsValidRef.Value == Interop.BOOL.TRUE && th is not null)
            {
                // objOffsetToVars = offset from the object base to the first field = sizeof(Object) = pointer size
                pObjOffsetToVars.Value = (uint)_target.GetTypeInfo(DataType.Object).Size!.Value;
                pObjSize.Value = (uint)_target.Contracts.Object.GetSize(objectAddress);
                fixed (DebuggerIPCE_ExpandedTypeData* pObjType = &pObjTypeData.Value)
                    TypeHandleToExpandedTypeInfoImpl(rts, AreValueTypesBoxed.AllBoxed, th, pObjType);

                // If this is a string, force elementType to ELEMENT_TYPE_STRING
                if (rts.IsString(th))
                {
                    WriteLittleEndian(ref pObjTypeData.Value.elementType, (int)CorElementType.String);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL isValidLocal = default;
            uint objSizeLocal = 0, objOffsetLocal = 0;
            DebuggerIPCE_ExpandedTypeData typeDataLocal = default;
            int hrLocal = _legacy.GetBasicObjectInfo(objectAddress, new(ref isValidLocal), new(ref objSizeLocal), new(ref objOffsetLocal), new(ref typeDataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pIsValidRef.Value == isValidLocal, $"cDAC isValidRef: {pIsValidRef.Value}, DAC: {isValidLocal}");
                if (pIsValidRef.Value == Interop.BOOL.TRUE)
                {
                    Debug.Assert(pObjSize.Value == objSizeLocal, $"cDAC objSize: {pObjSize.Value}, DAC: {objSizeLocal}");
                    Debug.Assert(pObjOffsetToVars.Value == objOffsetLocal, $"cDAC objOffsetToVars: {pObjOffsetToVars.Value}, DAC: {objOffsetLocal}");
                    Debug.Assert(pObjTypeData.Value.elementType == typeDataLocal.elementType,
                        $"cDAC elementType: {pObjTypeData.Value.elementType}, DAC: {typeDataLocal.elementType}");
                }
            }
        }
#endif
        return hr;
    }

    public int GetDebuggerControlBlockAddress(DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = _target.Contracts.Debugger.GetDebuggerControlBlockAddress().Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetDebuggerControlBlockAddress(new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetObjectFromRefPtr(ulong ptr, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = _target.ReadPointer(new TargetPointer(ptr)).Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetObjectFromRefPtr(ptr, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetObject(ulong ptr, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Native GetObject wraps the address directly in a VMPTR_Object without dereferencing.
        pRetVal.Value = ptr;
        int hr = HResults.S_OK;
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetObject(ptr, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetVmObjectHandle(ulong handleAddress, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = handleAddress;
        int hr = HResults.S_OK;
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetVmObjectHandle(handleAddress, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int IsVmObjectHandleValid(ulong vmHandle, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer obj = _target.ReadPointer(new TargetPointer(vmHandle));
            pResult.Value = obj != TargetPointer.Null ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsVmObjectHandleValid(vmHandle, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int GetHandleAddressFromVmHandle(ulong vmHandle, DacNullableByRef<ulong> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = vmHandle;
        int hr = HResults.S_OK;
#if DEBUG
        if (_legacy is not null)
        {
            ulong retValLocal = default;
            int hrLocal = _legacy.GetHandleAddressFromVmHandle(vmHandle, new(ref retValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == retValLocal, $"cDAC: {pRetVal.Value:x}, DAC: {retValLocal:x}");
        }
#endif
        return hr;
    }

    public int GetThreadOwningMonitorLock(ulong vmObject, DacNullableByRef<DacDbiMonitorLockInfo> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        pRetVal.Value = default;
        try
        {
            DacDbiMonitorLockInfo info = default;
            uint threadId = 0;
            uint recursionCount = 0;
            TargetPointer syncBlock = _target.Contracts.Object.GetSyncBlockAddress(vmObject);

            if (syncBlock == TargetPointer.Null || !_target.Contracts.SyncBlock.TryGetLockInfo(syncBlock, out threadId, out recursionCount))
            {
                pRetVal.Value = info;
            }
            else
            {
                TargetPointer threadPtr = _target.Contracts.Thread.IdToThread(threadId);
                Debug.Assert(threadPtr != TargetPointer.Null, "A thread should have been found");
                if (threadPtr != TargetPointer.Null)
                {
                    info.lockOwner = threadPtr;
                    info.acquisitionCount = recursionCount + 1; // The runtime tracks recursion count starting at 0, but diagnostics users expect it to start at 1.
                }
                pRetVal.Value = info;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            DacDbiMonitorLockInfo pRetValLocal = default;
            int hrLocal = _legacy.GetThreadOwningMonitorLock(vmObject, new(ref pRetValLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pRetVal.Value.lockOwner == pRetValLocal.lockOwner,
                    $"lockOwner mismatch: cDAC={pRetVal.Value.lockOwner}, DAC={pRetValLocal.lockOwner}");
                Debug.Assert(pRetVal.Value.acquisitionCount == pRetValLocal.acquisitionCount,
                    $"acquisitionCount mismatch: cDAC={pRetVal.Value.acquisitionCount}, DAC={pRetValLocal.acquisitionCount}");
            }
        }
#endif
        return hr;
    }

    public int EnumerateMonitorEventWaitList(ulong vmObject, nint fpCallback, nint pUserData)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    public int GetAttachStateFlags(DacNullableByRef<int> pRetVal)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pRetVal.Value = 0;
        int hr = HResults.S_OK;
        try
        {
            pRetVal.Value = _target.Contracts.Debugger.GetAttachStateFlags();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            int resultLocal = default;
            int hrLocal = _legacy.GetAttachStateFlags(new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pRetVal.Value == resultLocal);
        }
#endif

        return hr;
    }

    public int GetModuleMetaDataFileInfo(ulong vmModule, DacNullableByRef<uint> dwTimeStamp, DacNullableByRef<uint> dwImageSize, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        string path = string.Empty;
        try
        {
            if (dwTimeStamp.IsNullRef || dwImageSize.IsNullRef || pStrFilename == 0 || pResult.IsNullRef)
                throw new NullReferenceException("One or more parameters are null");
            pResult.Value = Interop.BOOL.FALSE;
            dwTimeStamp.Value = 0;
            dwImageSize.Value = 0;
            if (vmModule == 0)
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(vmModule);
            bool result = loader.GetFileHeadersInfo(moduleHandle, out uint timeStamp, out uint imageSize);
            if (result)
            {
                dwTimeStamp.Value = timeStamp;
                dwImageSize.Value = imageSize;
            }
            try
            {
                path = loader.GetPath(moduleHandle);
            }
            catch (VirtualReadException)
            {
                path = loader.GetFileName(moduleHandle);
            }
            if (string.IsNullOrEmpty(path))
            {
                path = loader.GetFileName(moduleHandle);
            }
            hr = StringHolderAssignCopy(pStrFilename, path);
            pResult.Value = result ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint timeStampLocal = default;
            uint imageSizeLocal = default;
            Interop.BOOL resultLocal = default;
            using var legacyHolder = new NativeStringHolder();
            int hrLocal = _legacy.GetModuleMetaDataFileInfo(vmModule, new(ref timeStampLocal), new(ref imageSizeLocal), legacyHolder.Ptr, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pResult.Value == resultLocal, $"GetModuleMetaDataFileInfo result mismatch - cDAC: {pResult.Value}, DAC: {resultLocal}");
                if (pResult.Value == Interop.BOOL.TRUE)
                {
                    Debug.Assert(dwTimeStamp.Value == timeStampLocal, $"GetModuleMetaDataFileInfo timestamp mismatch - cDAC: {dwTimeStamp.Value}, DAC: {timeStampLocal}");
                    Debug.Assert(dwImageSize.Value == imageSizeLocal, $"GetModuleMetaDataFileInfo image size mismatch - cDAC: {dwImageSize.Value}, DAC: {imageSizeLocal}");
                    Debug.Assert(
                        string.Equals(path, legacyHolder.Value, System.StringComparison.Ordinal),
                        $"GetModuleMetaDataFileInfo path mismatch - cDAC: '{path}', DAC: '{legacyHolder.Value}'");
                }
            }
        }
#endif
        return hr;
    }

    public int IsThreadSuspendedOrHijacked(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pResult.IsNullRef)
                throw new NullReferenceException();

            pResult.Value = Interop.BOOL.FALSE;
            Contracts.ThreadState threadState = _target.Contracts.Thread.GetThreadData(vmThread).State;
            pResult.Value = (threadState & (Contracts.ThreadState.DebugSyncSuspended | Contracts.ThreadState.Hijacked)) != 0
                        ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = Interop.BOOL.FALSE;
            int hrLocal = _legacy.IsThreadSuspendedOrHijacked(vmThread, pResult.IsNullRef ? default : new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal);
        }
#endif
        return hr;
    }

    public int CreateHeapWalk(DacNullableByRef<nuint> pHandle)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        if (pHandle.IsNullRef)
            return HResults.E_POINTER;
        pHandle.Value = 0;
        HeapWalk? walk = null;
        try
        {
            walk = new HeapWalk(_target);
            pHandle.Value = (nuint)((IEnum<COR_HEAPOBJECT>)walk).GetHandle();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            nuint legacyHandle = 0;
            int hrLocal = _legacy.CreateHeapWalk(new(ref legacyHandle));
            // The cDAC walker uses a lazy C# iterator and doesn't pre-validate objects at construction time;
            // the legacy walker eagerly validates the heap-start object and can refuse if it's corrupt.
            Debug.ValidateHResult(hr, hrLocal, HResultValidationMode.AllowCdacSuccess);
            if (hrLocal == HResults.S_OK && walk is not null)
                walk.LegacyHandle = legacyHandle;
            else if (hrLocal == HResults.S_OK)
                _legacy.DeleteHeapWalk(legacyHandle);
        }
#endif
        return hr;
    }

    public int DeleteHeapWalk(nuint handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (handle == 0)
            return HResults.S_OK;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)handle);
            if (gcHandle.Target is not HeapWalk walk)
                throw new ArgumentException("Invalid heap walk handle", nameof(handle));
            legacyHandle = walk.LegacyHandle;
            ((IEnum<COR_HEAPOBJECT>)walk).Dispose();
            gcHandle.Free();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && legacyHandle != 0)
        {
            int hrLocal = _legacy.DeleteHeapWalk(legacyHandle);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    // Should be called repeatedly until it returns S_FALSE. E_FAIL is not fatal, just indicates partial heap corruption.
    public int WalkHeap(nuint handle, uint count, Span<COR_HEAPOBJECT> objects, DacNullableByRef<uint> fetched)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (fetched.IsNullRef)
            return HResults.E_INVALIDARG;
        fetched.Value = 0;
        if (objects.IsNull() && count > 0)
            return HResults.E_INVALIDARG;
        if (handle == 0)
            return HResults.E_INVALIDARG;

        HeapWalk walk;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)handle);
            if (gcHandle.Target is not HeapWalk hw)
                throw new ArgumentException("Invalid heap walk handle", nameof(handle));
            walk = hw;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }

        int hr = HResults.S_OK;
        uint i = 0;
        try
        {
            while (i < count && walk.Enumerator.MoveNext())
            {
                COR_HEAPOBJECT current = walk.Enumerator.Current;
                // Sentinel value indicates invalid object.
                if (current.address == 0)
                {
                    hr = HResults.E_FAIL;
                    break;
                }
                objects[(int)i++] = current;
            }

            // A clean batch reports S_FALSE iff we couldn't fill the caller's request.
            if (hr == HResults.S_OK && i < count)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        fetched.Value = i;
#if DEBUG
        if (_legacy is not null && walk.LegacyHandle != 0)
        {
            COR_HEAPOBJECT[] objectsLocal = new COR_HEAPOBJECT[count];
            uint fetchedLocal = 0;
            int hrLocal = _legacy.WalkHeap(walk.LegacyHandle, count, objectsLocal, new(ref fetchedLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr >= HResults.S_OK)
            {
                Debug.Assert(fetched.Value == fetchedLocal,
                    $"cDAC WalkHeap fetched {fetched.Value}, legacy fetched {fetchedLocal}");
                for (int k = 0; k < (int)fetchedLocal; k++)
                {
                    Debug.Assert(objects[k].address == objectsLocal[k].address,
                        $"cDAC[{k}].address=0x{objects[k].address:x}, legacy=0x{objectsLocal[k].address:x}");
                    Debug.Assert(objects[k].size == objectsLocal[k].size,
                        $"cDAC[{k}].size=0x{objects[k].size:x}, legacy=0x{objectsLocal[k].size:x} (addr 0x{objects[k].address:x})");
                    Debug.Assert(objects[k].type.token1 == objectsLocal[k].type.token1,
                        $"cDAC[{k}].type.token1=0x{objects[k].type.token1:x}, legacy=0x{objectsLocal[k].type.token1:x} (addr 0x{objects[k].address:x})");
                }
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<(ulong Start, ulong End, int Generation, uint Heap)>? _debugEnumerateHeapSegments;

    private static List<(ulong Start, ulong End, int Generation, uint Heap)> DebugEnumerateHeapSegments
        => _debugEnumerateHeapSegments ??= new();

    [UnmanagedCallersOnly]
    private static void EnumerateHeapSegmentsDebugCallback(ulong start, ulong end, int generation, uint heap, nint _)
    {
        DebugEnumerateHeapSegments.Add((start, end, generation, heap));
    }
#endif

    public int EnumerateHeapSegments(nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<(ulong Start, ulong End, int Generation, uint Heap)> segments = new();
        try
        {
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            bool regions = gcIdentifiers.Contains(GCIdentifiers.Regions);
            bool isWorkstation = gcIdentifiers.Contains(GCIdentifiers.Workstation);

            uint heapIndex = 0;
            foreach (GCHeapData heapData in EnumerateHeaps(gc, isWorkstation))
            {
                TargetPointer gen0AllocStart = heapData.GenerationTable[0].AllocationStart;
                TargetPointer gen1AllocStart = heapData.GenerationTable[1].AllocationStart;

                // In segments mode, Gen0 lives outside the segment list - synthesize it as a
                // heap-level entry bracketed by [gen0.AllocationStart, alloc_allocated).
                if (!regions)
                    segments.Add((gen0AllocStart.Value, heapData.AllocAllocated.Value, (int)CorDebugGenerationTypes.CorDebug_Gen0, heapIndex));

                foreach (GCHeapSegmentInfo raw in gc.EnumerateHeapSegments(heapData))
                {
                    if (raw.Generation != GCSegmentClassification.Ephemeral)
                    {
                        segments.Add((raw.Start.Value, raw.End.Value, (int)ToCorDebugGenerationType(raw.Generation), heapIndex));
                    }
                    else
                    {
                        // Segments mode only: split the ephemeral marker into the Gen1 piece
                        // ([gen1.AllocationStart, gen0.AllocationStart)) plus an optional Gen2
                        // prefix ([raw.Start, gen1.AllocationStart)).
                        segments.Add((gen1AllocStart.Value, gen0AllocStart.Value, (int)CorDebugGenerationTypes.CorDebug_Gen1, heapIndex));
                        if (raw.Start != gen1AllocStart)
                            segments.Add((raw.Start.Value, gen1AllocStart.Value, (int)CorDebugGenerationTypes.CorDebug_Gen2, heapIndex));
                    }
                }

                heapIndex++;
            }

            foreach ((ulong start, ulong end, int generation, uint heap) in segments)
                ((delegate* unmanaged<ulong, ulong, int, uint, nint, void>)fpCallback)(start, end, generation, heap, pUserData);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugEnumerateHeapSegments.Clear();
            delegate* unmanaged<ulong, ulong, int, uint, nint, void> debugCallbackPtr = &EnumerateHeapSegmentsDebugCallback;
            int hrLocal = _legacy.EnumerateHeapSegments((nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK && hrLocal == HResults.S_OK)
            {
                List<(ulong Start, ulong End, int Generation, uint Heap)> legacySegments = DebugEnumerateHeapSegments;
                if (!segments.SequenceEqual(legacySegments))
                {
                    Debug.Assert(segments.Count == legacySegments.Count,
                        $"cDAC: {segments.Count} segments, DAC: {legacySegments.Count} segments");

                    int compareCount = Math.Min(segments.Count, legacySegments.Count);
                    for (int i = 0; i < compareCount; i++)
                    {
                        Debug.Assert(segments[i] == legacySegments[i],
                            $"Segment {i} mismatch - cDAC: (0x{segments[i].Start:x}, 0x{segments[i].End:x}, gen={segments[i].Generation}, heap={segments[i].Heap}), DAC: (0x{legacySegments[i].Start:x}, 0x{legacySegments[i].End:x}, gen={legacySegments[i].Generation}, heap={legacySegments[i].Heap})");
                    }
                }
            }
            DebugEnumerateHeapSegments.Clear();
        }
#endif
        return hr;
    }

    private static IEnumerable<GCHeapData> EnumerateHeaps(IGC gc, bool isWorkstation)
    {
        if (isWorkstation)
        {
            yield return gc.GetHeapData();
        }
        else
        {
            foreach (TargetPointer heapAddress in gc.GetGCHeaps())
                yield return gc.GetHeapData(heapAddress);
        }
    }

    private static CorDebugGenerationTypes ToCorDebugGenerationType(GCSegmentClassification generation) => generation switch
    {
        GCSegmentClassification.Gen0 => CorDebugGenerationTypes.CorDebug_Gen0,
        GCSegmentClassification.Gen1 => CorDebugGenerationTypes.CorDebug_Gen1,
        GCSegmentClassification.Gen2 => CorDebugGenerationTypes.CorDebug_Gen2,
        GCSegmentClassification.LOH => CorDebugGenerationTypes.CorDebug_LOH,
        GCSegmentClassification.POH => CorDebugGenerationTypes.CorDebug_POH,
        GCSegmentClassification.NonGC => CorDebugGenerationTypes.CorDebug_NonGC,
        // Ephemeral is an internal marker that must be split by the caller; it never appears in
        // emitted output.
        _ => throw new ArgumentOutOfRangeException(nameof(generation), generation, null),
    };

    public int IsValidObject(ulong obj, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        Interop.BOOL isValid = Interop.BOOL.FALSE;

        if (obj != 0 && obj != ulong.MaxValue)
        {
            try
            {
                IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
                TargetPointer mt = _target.Contracts.Object.GetMethodTableAddress(new TargetPointer(obj));

                // GetTypeHandle validation performs the MethodTable -> EEClass -> MethodTable
                // round-trip check (the port of MethodTable::ValidateWithPossibleAV), so a
                // successfully resolved type handle means the object's MethodTable is self-consistent.
                rts.GetTypeHandle(mt);
                isValid = Interop.BOOL.TRUE;
            }
            catch (System.Exception)
            {
                isValid = Interop.BOOL.FALSE;
            }
        }
        pResult.Value = isValid;

#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.IsValidObject(obj, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
            }
        }
#endif

        return hr;
    }

    public int CreateRefWalk(DacNullableByRef<nuint> pHandle, Interop.BOOL walkStacks, CorGCReferenceType handleWalkMask)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        RefWalk? walk = null;
        try
        {
            if (pHandle.IsNullRef)
                throw new NullReferenceException(nameof(pHandle));

            pHandle.Value = 0;
            walk = new RefWalk(_target, walkStacks != Interop.BOOL.FALSE, handleWalkMask);
            pHandle.Value = (nuint)((IEnum<DacGcReference>)walk).GetHandle();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            nuint legacyHandle = 0;
            int hrLocal = _legacy.CreateRefWalk(new(ref legacyHandle), walkStacks, handleWalkMask);
            Debug.ValidateHResult(hr, hrLocal);
            if (hrLocal == HResults.S_OK && walk is not null)
                walk.LegacyHandle = legacyHandle;
            else if (hrLocal == HResults.S_OK)
                _legacy.DeleteRefWalk(legacyHandle);
        }
#endif
        return hr;
    }

    public int DeleteRefWalk(nuint handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (handle == 0)
            return HResults.S_OK;

        int hr = HResults.S_OK;
        nuint legacyHandle = 0;
        try
        {
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)handle);
            if (gcHandle.Target is not RefWalk walk)
                throw new ArgumentException("Handle does not reference a valid RefWalk instance.", nameof(handle));
            legacyHandle = walk.LegacyHandle;
            ((IEnum<DacGcReference>)walk).Dispose();
            gcHandle.Free();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && legacyHandle != 0)
        {
            int hrLocal = _legacy.DeleteRefWalk(legacyHandle);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    // Should be called repeatedly until it returns S_FALSE.
    public int WalkRefs(nuint handle, uint count, DacGcReference[] refs, DacNullableByRef<uint> pFetched)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        RefWalk walk;
        try
        {
            if (pFetched.IsNullRef)
                throw new NullReferenceException(nameof(pFetched));
            if (handle == 0)
                throw new ArgumentException("Handle is invalid.", nameof(handle));
            GCHandle gcHandle = GCHandle.FromIntPtr((nint)handle);
            if (gcHandle.Target is not RefWalk rw)
                throw new ArgumentException("Handle does not reference a valid RefWalk instance.", nameof(handle));
            walk = rw;
            pFetched.Value = 0;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }

        int hr = HResults.S_OK;
        uint i = 0;
        try
        {
            while (i < count && walk.Enumerator.MoveNext())
                refs[i++] = walk.Enumerator.Current;

            // A clean batch reports S_FALSE iff we couldn't fill the caller's request.
            if (i < count)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        pFetched.Value = i;

#if DEBUG
        if (_legacy is not null && walk.LegacyHandle != 0 && count > 0)
        {
            // External roots can be duplicated and span different batch boundaries.
            // Compare complete root sets before the stack-reference portion of each walk.
            DacGcReference[] legacyRefs = new DacGcReference[(int)count];
            uint legacyFetched = 0;
            int hrLocal = _legacy.WalkRefs(walk.LegacyHandle, count, legacyRefs, new(ref legacyFetched));
            // The number of reported stack refs is not guaranteed to match between cDAC and legacy DAC.
            // If this is the case, the cDAC may report S_FALSE while the legacy DAC reports S_OK, or vice versa.
            // Allow divergent success codes, but still validate the rest of the results.
            Debug.ValidateHResult(hr, hrLocal, HResultValidationMode.AllowDivergentSuccess);
            RefWalkHandlePrefixValidator validator = walk.HandlePrefixValidator;
            validator.AddBatch(refs.AsSpan(0, (int)i), legacy: false, endOfWalk: hr == HResults.S_FALSE);
            validator.AddBatch(legacyRefs.AsSpan(0, (int)legacyFetched), legacy: true, endOfWalk: hrLocal == HResults.S_FALSE);
            while (validator.NeedsLegacyBatch && hrLocal >= 0)
            {
                hrLocal = _legacy.WalkRefs(walk.LegacyHandle, count, legacyRefs, new(ref legacyFetched));
                Debug.ValidateHResult(hr, hrLocal, HResultValidationMode.AllowDivergentSuccess);
                validator.AddBatch(legacyRefs.AsSpan(0, (int)legacyFetched), legacy: true,
                    endOfWalk: hrLocal == HResults.S_FALSE);
                Debug.Assert(hrLocal != HResults.S_OK || legacyFetched > 0,
                    "Legacy handle-prefix walk did not make progress.");
                if (legacyFetched == 0)
                    break;
            }

            if (validator.TryCompare(out bool matches))
            {
                Debug.Assert(matches, "cDAC and legacy handle-prefix root sets differ.");
            }
        }
#endif

        return hr;
    }

    public int GetTypeID(ulong obj, DacNullableByRef<COR_TYPEID> pType)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pType.Value = default;
        int hr = HResults.S_OK;
        try
        {
            TargetPointer mt = _target.Contracts.Object.GetMethodTableAddress(new TargetPointer(obj));
            pType.Value.token1 = mt.Value;
            pType.Value.token2 = 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            COR_TYPEID resultLocal = default;
            int hrLocal = _legacy.GetTypeID(obj, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pType.Value.token1 == resultLocal.token1);
                Debug.Assert(pType.Value.token2 == resultLocal.token2);
            }
        }
#endif

        return hr;
    }

    public int GetTypeIDForType(ulong vmTypeHandle, DacNullableByRef<COR_TYPEID> pId)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pId.Value = default;
        int hr = HResults.S_OK;
        try
        {
            pId.Value.token1 = vmTypeHandle;
            pId.Value.token2 = 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            COR_TYPEID resultLocal = default;
            int hrLocal = _legacy.GetTypeIDForType(vmTypeHandle, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pId.Value.token1 == resultLocal.token1);
                Debug.Assert(pId.Value.token2 == resultLocal.token2);
            }
        }
#endif

        return hr;
    }

    public int GetObjectFields(ulong id, uint celt, Span<COR_FIELD> layout, DacNullableByRef<uint> pceltFetched)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        uint cFields = 0;
        try
        {
            if (pceltFetched.IsNullRef)
                throw new NullReferenceException(nameof(pceltFetched));

            if (id == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = rts.GetTypeHandle(new TargetPointer(id));

            if (rts.IsTypeDesc(typeHandle))
                throw new ArgumentException("TypeDescs are not supported", nameof(id));

            typeHandle = UpCastTypeIfNeeded(rts, typeHandle);

            // Number of introduced instance fields = NumInstanceFields - parent's NumInstanceFields.
            cFields = rts.GetNumInstanceFields(typeHandle);
            TargetPointer parentMT = rts.GetParentMethodTable(typeHandle);
            if (parentMT != TargetPointer.Null)
            {
                ITypeHandle parentHandle = rts.GetTypeHandle(parentMT);
                cFields -= rts.GetNumInstanceFields(parentHandle);
            }

            // Caller may pass a null layout buffer to query the number of fields.
            if (layout.IsNull())
            {
                pceltFetched.Value = cFields;
                hr = HResults.S_FALSE;
            }
            else
            {
                if (celt < cFields)
                {
                    cFields = celt;
                    hr = HResults.S_FALSE;
                }

                // Match native DAC: pceltFetched is set to celt (the input capacity), not the
                // count actually written. Preserve this behavior for compatibility w/ICorDebug.
                pceltFetched.Value = celt;

                bool isReferenceType = rts.IsCorElementTypeObjRef(rts.GetInternalCorElementType(typeHandle));
                uint firstFieldOffset = isReferenceType ? _target.GetTypeInfo(DataType.Object).Size!.Value : 0;

                TargetPointer[] fieldDescList = rts.GetFieldDescList(typeHandle).Take((int)cFields).ToArray();

                IEcmaMetadata ecmaMetadataContract = _target.Contracts.EcmaMetadata;
                ISignature signature = _target.Contracts.Signature;

                for (int i = 0; i < (int)cFields; ++i)
                {
                    TargetPointer fieldDescPtr = fieldDescList[i];
                    ref COR_FIELD corField = ref layout[i];

                    uint memberDef = rts.GetFieldDescMemberDef(fieldDescPtr);
                    corField.token = memberDef;

                    // Resolve metadata for this field's enclosing class (for offset lookup and
                    // signature decoding context).
                    TargetPointer enclosingMT = rts.GetMTOfEnclosingClass(fieldDescPtr);
                    ITypeHandle enclosingTypeHandle = rts.GetTypeHandle(enclosingMT);
                    TargetPointer enclosingModulePtr = rts.GetModule(enclosingTypeHandle);
                    Contracts.ModuleHandle enclosingModuleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(enclosingModulePtr);
                    MetadataReader enclosingMdReader = ecmaMetadataContract.GetMetadata(enclosingModuleHandle)!;
                    FieldDefinitionHandle fieldDefHandle = (FieldDefinitionHandle)MetadataTokens.Handle((int)memberDef);
                    FieldDefinition fieldDef = enclosingMdReader.GetFieldDefinition(fieldDefHandle);

                    corField.offset = rts.GetFieldDescOffset(fieldDescPtr, fieldDef) + firstFieldOffset;

                    // Resolve the field's type. If we cannot decode the signature (e.g. corrupt
                    // metadata or a type that cannot be loaded), zero out the type id and
                    // fieldType, matching native DAC behavior when LookupFieldTypeHandle returns
                    // a null ITypeHandle.
                    try
                    {
                        ITypeHandle? fieldTypeHandle = signature.DecodeFieldSignature(fieldDef.Signature, enclosingModuleHandle, enclosingTypeHandle);
                        if (fieldTypeHandle is null)
                        {
                            corField.id = default;
                            corField.fieldType = 0;
                            continue;
                        }
                        CorElementType signatureType = rts.GetSignatureCorElementType(fieldTypeHandle);
                        if (signatureType == CorElementType.Byref)
                        {
                            corField.fieldType = (int)CorElementType.Byref;
                            // All ByRefs intentionally return IntPtr's MethodTable.
                            corField.id.token1 = rts.GetPrimitiveType(CorElementType.I).Address.Value;
                            corField.id.token2 = 0;
                        }
                        else
                        {
                            //   - Pointer/FnPtr typedescs report ELEMENT_TYPE_U's MethodTable.
                            ITypeHandle mtHandle = (signatureType == CorElementType.Ptr || signatureType == CorElementType.FnPtr)
                                ? rts.GetPrimitiveType(CorElementType.U)
                                : fieldTypeHandle;

                            corField.fieldType = (int)rts.GetInternalCorElementType(mtHandle);
                            corField.id.token1 = mtHandle.Address.Value;
                            corField.id.token2 = 0;
                        }
                    }
                    catch (System.Exception)
                    {
                        // Field type could not be resolved - mirror native's null-ITypeHandle path.
                        corField.id = default;
                        corField.fieldType = 0;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            uint fetchedLocal = 0;
            COR_FIELD[]? localFields = layout.IsNull() ? null : new COR_FIELD[celt];
            int hrLocal = _legacy.GetObjectFields(id, celt, localFields, new(ref fetchedLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr >= HResults.S_OK && hrLocal >= HResults.S_OK)
            {
                Debug.Assert(pceltFetched.Value == fetchedLocal, $"cDAC: {pceltFetched.Value}, DAC: {fetchedLocal}");
                int written = layout.IsNull() ? 0 : (int)Math.Min(celt, cFields);
                for (int i = 0; i < written; ++i)
                {
                    Debug.Assert(layout[i].token == localFields![i].token, $"field[{i}].token cDAC: {layout[i].token:x}, DAC: {localFields[i].token:x}");
                    Debug.Assert(layout[i].offset == localFields[i].offset, $"field[{i}].offset cDAC: {layout[i].offset}, DAC: {localFields[i].offset}");
                    Debug.Assert(layout[i].fieldType == localFields[i].fieldType, $"field[{i}].fieldType cDAC: {layout[i].fieldType}, DAC: {localFields[i].fieldType}");
                    Debug.Assert(layout[i].id.token1 == localFields[i].id.token1, $"field[{i}].id.token1 cDAC: {layout[i].id.token1:x}, DAC: {localFields[i].id.token1:x}");
                    Debug.Assert(layout[i].id.token2 == localFields[i].id.token2, $"field[{i}].id.token2 cDAC: {layout[i].id.token2:x}, DAC: {localFields[i].id.token2:x}");
                }
            }
        }
#endif

        return hr;
    }

    public int GetTypeLayout(ulong id, DacNullableByRef<COR_TYPE_LAYOUT> pLayout)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pLayout.IsNullRef)
                throw new NullReferenceException(nameof(pLayout));

            if (id == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = rts.GetTypeHandle(new TargetPointer((ulong)id));

            TargetPointer parentMT = rts.GetParentMethodTable(typeHandle);
            pLayout.Value.parentID.token1 = parentMT.Value;
            pLayout.Value.parentID.token2 = 0;
            pLayout.Value.objectSize = rts.GetBaseSize(typeHandle);
            ushort numInstanceFields = rts.GetNumInstanceFields(typeHandle);
            if (parentMT != TargetPointer.Null)
            {
                ITypeHandle parentHandle = rts.GetTypeHandle(parentMT);
                numInstanceFields -= rts.GetNumInstanceFields(parentHandle);
            }
            pLayout.Value.numFields = numInstanceFields;
            CorElementType componentType = rts.IsString(typeHandle)
                ? CorElementType.String
                : rts.GetInternalCorElementType(typeHandle);
            pLayout.Value.type = (int)componentType;
            pLayout.Value.boxOffset = rts.IsCorElementTypeObjRef(componentType) ? 0u : (uint)_target.PointerSize;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            COR_TYPE_LAYOUT resultLocal = default;
            int hrLocal = _legacy.GetTypeLayout(id, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pLayout.Value.parentID.token1 == resultLocal.parentID.token1, $"cDAC: {pLayout.Value.parentID.token1:x}, DAC: {resultLocal.parentID.token1:x}");
                Debug.Assert(pLayout.Value.parentID.token2 == resultLocal.parentID.token2, $"cDAC: {pLayout.Value.parentID.token2:x}, DAC: {resultLocal.parentID.token2:x}");
                Debug.Assert(pLayout.Value.objectSize == resultLocal.objectSize, $"cDAC: {pLayout.Value.objectSize}, DAC: {resultLocal.objectSize}");
                Debug.Assert(pLayout.Value.numFields == resultLocal.numFields, $"cDAC: {pLayout.Value.numFields}, DAC: {resultLocal.numFields}");
                Debug.Assert(pLayout.Value.boxOffset == resultLocal.boxOffset, $"cDAC: {pLayout.Value.boxOffset}, DAC: {resultLocal.boxOffset}");
                Debug.Assert(pLayout.Value.type == resultLocal.type, $"cDAC: {pLayout.Value.type}, DAC: {resultLocal.type}");
            }
        }
#endif

        return hr;
    }

    public int GetArrayLayout(ulong id, DacNullableByRef<COR_ARRAY_LAYOUT> pLayout)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pLayout.IsNullRef)
                throw new NullReferenceException(nameof(pLayout));

            if (id == 0)
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_CLASS_NOT_LOADED)!;
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle arrayOrStringTypeHandle = rts.GetTypeHandle(new TargetPointer(id));
            uint pointerSize = (uint)_target.PointerSize;

            if (rts.IsString(arrayOrStringTypeHandle))
            {
                ITypeHandle charTypeHandle = rts.GetPrimitiveType(CorElementType.Char);
                pLayout.Value.componentID.token1 = charTypeHandle.Address.Value;
                pLayout.Value.componentID.token2 = 0;
                pLayout.Value.componentType = CorElementType.Char;
                pLayout.Value.firstElementOffset = pointerSize + 4;
                pLayout.Value.elementSize = sizeof(char);
                pLayout.Value.countOffset = pointerSize;
                pLayout.Value.rankSize = 4;
                pLayout.Value.numRanks = 1;
                pLayout.Value.rankOffset = pointerSize;
            }
            else
            {
                if (!rts.IsArray(arrayOrStringTypeHandle, out uint rank))
                    throw Marshal.GetExceptionForHR(HResults.E_INVALIDARG)!;

                ITypeHandle componentTypeHandle = rts.GetTypeParam(arrayOrStringTypeHandle);
                CorElementType componentType = rts.IsString(componentTypeHandle) ? CorElementType.String : rts.GetInternalCorElementType(componentTypeHandle);
                pLayout.Value.componentID.token1 = componentTypeHandle.Address.Value;
                pLayout.Value.componentID.token2 = 0;
                pLayout.Value.componentType = componentType;
                Target.TypeInfo objectHeaderTypeInfo = _target.GetTypeInfo(DataType.ObjectHeader);
                uint objectHeaderSize = (uint)objectHeaderTypeInfo.Size!.Value;
                pLayout.Value.firstElementOffset = rts.GetBaseSize(arrayOrStringTypeHandle) - objectHeaderSize;
                pLayout.Value.elementSize = rts.GetComponentSize(arrayOrStringTypeHandle);
                pLayout.Value.countOffset = pointerSize;
                pLayout.Value.rankSize = 4;
                pLayout.Value.numRanks = rank;
                pLayout.Value.rankOffset = rank > 1 ? pointerSize * 2 : pointerSize;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            COR_ARRAY_LAYOUT resultLocal = default;
            int hrLocal = _legacy.GetArrayLayout(id, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pLayout.Value.componentID.token1 == resultLocal.componentID.token1, $"cDAC: {pLayout.Value.componentID.token1:x}, DAC: {resultLocal.componentID.token1:x}");
                Debug.Assert(pLayout.Value.componentID.token2 == resultLocal.componentID.token2, $"cDAC: {pLayout.Value.componentID.token2:x}, DAC: {resultLocal.componentID.token2:x}");
                Debug.Assert(pLayout.Value.componentType == resultLocal.componentType, $"cDAC: {pLayout.Value.componentType}, DAC: {resultLocal.componentType}");
                Debug.Assert(pLayout.Value.firstElementOffset == resultLocal.firstElementOffset, $"cDAC: {pLayout.Value.firstElementOffset}, DAC: {resultLocal.firstElementOffset}");
                Debug.Assert(pLayout.Value.elementSize == resultLocal.elementSize, $"cDAC: {pLayout.Value.elementSize}, DAC: {resultLocal.elementSize}");
                Debug.Assert(pLayout.Value.countOffset == resultLocal.countOffset, $"cDAC: {pLayout.Value.countOffset}, DAC: {resultLocal.countOffset}");
                Debug.Assert(pLayout.Value.rankSize == resultLocal.rankSize, $"cDAC: {pLayout.Value.rankSize}, DAC: {resultLocal.rankSize}");
                Debug.Assert(pLayout.Value.numRanks == resultLocal.numRanks, $"cDAC: {pLayout.Value.numRanks}, DAC: {resultLocal.numRanks}");
                Debug.Assert(pLayout.Value.rankOffset == resultLocal.rankOffset, $"cDAC: {pLayout.Value.rankOffset}, DAC: {resultLocal.rankOffset}");
            }
        }
#endif

        return hr;
    }

    public int GetGCHeapInformation(DacNullableByRef<COR_HEAPINFO> pHeapInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pHeapInfo.Value = default;
        int hr = HResults.S_OK;
        try
        {
            Contracts.IGC gc = _target.Contracts.GC;
            pHeapInfo.Value.areGCStructuresValid = gc.GetGCStructuresValid() ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            pHeapInfo.Value.numHeaps = gc.GetGCHeapCount();
            pHeapInfo.Value.pointerSize = (uint)_target.PointerSize;

            string[] identifiers = gc.GetGCIdentifiers();
            bool isServer = identifiers.Contains(GCIdentifiers.Server);
            pHeapInfo.Value.gcType = isServer ? 1 : 0; // CorDebugServerGC = 1, CorDebugWorkstationGC = 0
            pHeapInfo.Value.concurrent = identifiers.Contains(GCIdentifiers.Background) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            COR_HEAPINFO resultLocal = default;
            int hrLocal = _legacy.GetGCHeapInformation(new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pHeapInfo.Value.areGCStructuresValid == resultLocal.areGCStructuresValid);
                Debug.Assert(pHeapInfo.Value.numHeaps == resultLocal.numHeaps);
                Debug.Assert(pHeapInfo.Value.pointerSize == resultLocal.pointerSize);
                Debug.Assert(pHeapInfo.Value.gcType == resultLocal.gcType);
                Debug.Assert(pHeapInfo.Value.concurrent == resultLocal.concurrent);
            }
        }
#endif

        return hr;
    }

    public int HasReadWriteMetadata(ulong vmPEAssembly, DacNullableByRef<Interop.BOOL> pHasReadWriteMetadata)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pHasReadWriteMetadata.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pHasReadWriteMetadata));

            pHasReadWriteMetadata.Value = Interop.BOOL.FALSE;
            bool hasReadWriteMetadata = _target.Contracts.EcmaMetadata.HasReadWriteMetadata(new TargetPointer(vmPEAssembly));
            pHasReadWriteMetadata.Value = hasReadWriteMetadata ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.HasReadWriteMetadata(vmPEAssembly, pHasReadWriteMetadata.IsNullRef ? default : new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pHasReadWriteMetadata.Value == resultLocal, $"cDAC: {pHasReadWriteMetadata.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int AreOptimizationsDisabled(ulong vmModule, uint methodTk, DacNullableByRef<Interop.BOOL> pOptimizationsDisabled)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (vmModule == 0)
                throw new ArgumentException("Module pointer cannot be null.", nameof(vmModule));

            if (pOptimizationsDisabled.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pOptimizationsDisabled));

            if ((EcmaMetadataUtils.TokenType)(methodTk & EcmaMetadataUtils.TokenTypeMask) != EcmaMetadataUtils.TokenType.mdtMethodDef)
                throw new ArgumentException("methodTk must be a MethodDef token.", nameof(methodTk));

            pOptimizationsDisabled.Value = Interop.BOOL.FALSE;
            if (_target.Contracts.TryGetContract<IReJIT>(out IReJIT rejit))
            {
                ILoader loader = _target.Contracts.Loader;
                Contracts.ModuleHandle module = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
                TargetPointer methodDesc = loader.GetModuleLookupMapElement(
                    module,
                    ModuleLookupMapKind.MethodDefToDesc,
                    methodTk,
                    out _);

                if (methodDesc != TargetPointer.Null)
                {
                    ICodeVersions codeVersions = _target.Contracts.CodeVersions;
                    ILCodeVersionHandle ilCodeVersion = codeVersions.GetActiveILCodeVersion(methodDesc);
                    if (rejit.IsDeoptimized(ilCodeVersion))
                    {
                        pOptimizationsDisabled.Value = Interop.BOOL.TRUE;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL localPOptimizationsDisabled = default;
            int hrLocal = _legacy.AreOptimizationsDisabled(vmModule, methodTk, new(ref localPOptimizationsDisabled));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pOptimizationsDisabled.Value == localPOptimizationsDisabled);
        }
#endif

        return hr;
    }

    public int GetActiveRejitILCodeVersionNode(ulong vmModule, uint methodTk, DacNullableByRef<ulong> pVmILCodeVersionNode)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pVmILCodeVersionNode.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pVmILCodeVersionNode));

            pVmILCodeVersionNode.Value = 0;

            if (!_target.Contracts.TryGetContract<IReJIT>(out IReJIT rejit))
                return hr;

            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle module = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
            TargetPointer methodDesc = TargetPointer.Null;

            if ((EcmaMetadataUtils.TokenType)(methodTk & EcmaMetadataUtils.TokenTypeMask) != EcmaMetadataUtils.TokenType.mdtMethodDef)
                throw new ArgumentException("methodTk must be a MethodDef token.", nameof(methodTk));
            methodDesc = loader.GetModuleLookupMapElement(
                module,
                ModuleLookupMapKind.MethodDefToDesc,
                methodTk,
                out _);

            if (methodDesc != TargetPointer.Null)
            {
                ICodeVersions codeVersions = _target.Contracts.CodeVersions;
                ILCodeVersionHandle ilCodeVersion = codeVersions.GetActiveILCodeVersion(methodDesc);
                if (ilCodeVersion.IsValid
                    && ilCodeVersion.IsExplicit
                    && rejit.GetRejitState(ilCodeVersion) == RejitState.Active
                    && codeVersions.GetSource(ilCodeVersion) == CodeVersionSource.ReJIT)
                {
                    pVmILCodeVersionNode.Value = ilCodeVersion.ILCodeVersionNode.Value;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            ulong resultLocal = default;
            int hrLocal = _legacy.GetActiveRejitILCodeVersionNode(vmModule, methodTk, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pVmILCodeVersionNode.Value == resultLocal, $"cDAC: {pVmILCodeVersionNode.Value:x}, DAC: {resultLocal:x}");
        }
#endif

        return hr;
    }

    public int GetEnCILCodeAndSig(ulong vmModule, uint methodTk, nuint enCVersion, DacNullableByRef<DacDbiTargetBuffer> pCodeInfo, DacNullableByRef<uint> pLocalSigToken)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pCodeInfo.IsNullRef || pLocalSigToken.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.");

            pCodeInfo.Value = default;
            pLocalSigToken.Value = (uint)EcmaMetadataUtils.TokenType.mdtSignature;

            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle module = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));

            if ((EcmaMetadataUtils.TokenType)(methodTk & EcmaMetadataUtils.TokenTypeMask) != EcmaMetadataUtils.TokenType.mdtMethodDef)
                throw new ArgumentException("methodTk must be a MethodDef token.", nameof(methodTk));
            TargetPointer methodDesc = loader.GetModuleLookupMapElement(module, ModuleLookupMapKind.MethodDefToDesc, methodTk, out _);

            if (methodDesc != TargetPointer.Null)
            {
                ICodeVersions codeVersions = _target.Contracts.CodeVersions;

                foreach (ILCodeVersionHandle ilCodeVersion in codeVersions.GetILCodeVersions(methodDesc))
                {
                    if (ilCodeVersion.IsExplicit
                        && codeVersions.GetSource(ilCodeVersion) == CodeVersionSource.EnC
                        && codeVersions.GetEnCVersion(ilCodeVersion).Value == enCVersion)
                    {
                        TargetPointer headerPtr = codeVersions.GetIL(ilCodeVersion);
                        if (headerPtr != TargetPointer.Null)
                        {
                            int headerSize = HeaderReaderHelpers.GetHeaderSize(_target, headerPtr);
                            int codeSize = HeaderReaderHelpers.GetCodeSize(_target, headerPtr);

                            if (HeaderReaderHelpers.TryGetLocalVarSigToken(_target, headerPtr, out int localToken) && localToken != 0)
                            {
                                pLocalSigToken.Value = (uint)localToken;
                            }

                            pCodeInfo.Value.pAddress = headerPtr.Value + (ulong)headerSize;
                            pCodeInfo.Value.cbSize = (uint)codeSize;
                        }
                        break;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DacDbiTargetBuffer bufferLocal = default;
            uint sigLocal = default;
            int hrLocal = _legacy.GetEnCILCodeAndSig(vmModule, methodTk, enCVersion, new(ref bufferLocal), new(ref sigLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pCodeInfo.Value.pAddress == bufferLocal.pAddress, $"cDAC ILAddr: 0x{pCodeInfo.Value.pAddress:X}, DAC ILAddr: 0x{bufferLocal.pAddress:X}");
                Debug.Assert(pCodeInfo.Value.cbSize == bufferLocal.cbSize, $"cDAC ILSize: {pCodeInfo.Value.cbSize}, DAC ILSize: {bufferLocal.cbSize}");
                Debug.Assert(pLocalSigToken.Value == sigLocal, $"cDAC LocalSig: 0x{pLocalSigToken.Value:X}, DAC LocalSig: 0x{sigLocal:X}");
            }
        }
#endif

        return hr;
    }

    public int GetNativeCodeVersionNode(ulong vmMethod, ulong codeStartAddress, DacNullableByRef<ulong> pVmNativeCodeVersionNode)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pVmNativeCodeVersionNode.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pVmNativeCodeVersionNode));

            pVmNativeCodeVersionNode.Value = 0;

            TargetCodePointer codeAddress = new TargetCodePointer(codeStartAddress);
            ICodeVersions codeVersions = _target.Contracts.CodeVersions;

            NativeCodeVersionHandle nativeCodeVersion = codeVersions.GetNativeCodeVersionForIP(codeAddress);
            if (nativeCodeVersion.Valid && nativeCodeVersion.IsExplicit)
            {
                pVmNativeCodeVersionNode.Value = nativeCodeVersion.CodeVersionNodeAddress.Value;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            ulong resultLocal = default;
            int hrLocal = _legacy.GetNativeCodeVersionNode(vmMethod, codeStartAddress, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pVmNativeCodeVersionNode.Value == resultLocal, $"cDAC: {pVmNativeCodeVersionNode.Value:x}, DAC: {resultLocal:x}");
        }
#endif

        return hr;
    }

    public int GetILCodeVersionNode(ulong vmNativeCodeVersionNode, DacNullableByRef<ulong> pVmILCodeVersionNode)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pVmILCodeVersionNode.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pVmILCodeVersionNode));

            pVmILCodeVersionNode.Value = 0;

            ICodeVersions codeVersions = _target.Contracts.CodeVersions;
            NativeCodeVersionHandle nativeCodeVersion = NativeCodeVersionHandle.CreateExplicit(new TargetPointer(vmNativeCodeVersionNode));
            ILCodeVersionHandle ilCodeVersion = codeVersions.GetILCodeVersion(nativeCodeVersion);
            if (ilCodeVersion.IsValid && ilCodeVersion.IsExplicit && codeVersions.GetSource(ilCodeVersion) == CodeVersionSource.ReJIT)
            {
                pVmILCodeVersionNode.Value = ilCodeVersion.ILCodeVersionNode.Value;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            ulong resultLocal = default;
            int hrLocal = _legacy.GetILCodeVersionNode(vmNativeCodeVersionNode, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pVmILCodeVersionNode.Value == resultLocal, $"cDAC: {pVmILCodeVersionNode.Value:x}, DAC: {resultLocal:x}");
        }
#endif

        return hr;
    }

    public int GetILCodeVersionNodeData(ulong ilCodeVersionNode, DacNullableByRef<DacDbiSharedReJitInfo> pData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pData.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pData));
            pData.Value = default;
            if (_target.Contracts.TryGetContract<IReJIT>(out _))
            {
                ICodeVersions codeVersions = _target.Contracts.CodeVersions;
                ILCodeVersionHandle ilCodeVersion = ILCodeVersionHandle.CreateExplicit(ilCodeVersionNode);

                pData.Value.pbIL = codeVersions.GetIL(ilCodeVersion).Value;
                if (codeVersions.TryGetInstrumentedILMap(ilCodeVersion, out uint mapEntryCount, out TargetPointer mapEntries))
                {
                    pData.Value.cInstrumentedMapEntries = mapEntryCount;
                    pData.Value.rgInstrumentedMapEntries = mapEntries.Value;
                }
                else
                {
                    pData.Value.cInstrumentedMapEntries = 0;
                    pData.Value.rgInstrumentedMapEntries = 0;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DacDbiSharedReJitInfo dataLocal = default;
            int hrLocal = _legacy.GetILCodeVersionNodeData(ilCodeVersionNode, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pData.Value.pbIL == dataLocal.pbIL, $"cDAC: {pData.Value.pbIL:x}, DAC: {dataLocal.pbIL:x}");
                Debug.Assert(pData.Value.cInstrumentedMapEntries == dataLocal.cInstrumentedMapEntries, $"cDAC: {pData.Value.cInstrumentedMapEntries:x}, DAC: {dataLocal.cInstrumentedMapEntries:x}");
                Debug.Assert(pData.Value.rgInstrumentedMapEntries == dataLocal.rgInstrumentedMapEntries, $"cDAC: {pData.Value.rgInstrumentedMapEntries:x}, DAC: {dataLocal.rgInstrumentedMapEntries:x}");
            }
        }
#endif

        return hr;
    }

    public int EnableGCNotificationEvents(Interop.BOOL fEnable)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            _target.Contracts.Debugger.EnableGCNotificationEvents(fEnable != Interop.BOOL.FALSE);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            int hrLocal = _legacy.EnableGCNotificationEvents(fEnable);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    public int IsDelegate(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (vmObject == 0)
            {
                pResult.Value = Interop.BOOL.FALSE;
            }
            else
            {
                pResult.Value = IsDelegateHelper(vmObject) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL pResultLocal = default;
            int hrLocal = _legacy.IsDelegate(vmObject, new(ref pResultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == pResultLocal, $"cDAC: {pResult.Value}, DAC: {pResultLocal}");
        }
#endif
        return hr;
    }

    public int GetDelegateFunctionData(ulong delegateObject, DacNullableByRef<ulong> ppFunctionAssembly, DacNullableByRef<uint> pMethodDef)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ppFunctionAssembly.IsNullRef)
                throw new ArgumentNullException(nameof(ppFunctionAssembly));
            if (pMethodDef.IsNullRef)
                throw new ArgumentNullException(nameof(pMethodDef));
            if (!IsDelegateHelper(delegateObject))
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_UNSUPPORTED_DELEGATE)!;

            DelegateInfo delegateInfo = _target.Contracts.Object.GetDelegateInfo(new TargetPointer(delegateObject));

            // Only closed/open delegates expose a single managed target method via this API.
            // Multicast, unmanaged-fptr, wrapper, and special-sig delegates are not supported.
            if (delegateInfo.DelegateType is not (DelegateType.Closed or DelegateType.Open))
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_UNSUPPORTED_DELEGATE)!;
            }

            IExecutionManager eman = _target.Contracts.ExecutionManager;
            TargetPointer methodDescPtr = eman.NonVirtualEntry2MethodDesc(delegateInfo.TargetMethodPtr);

            if (methodDescPtr == TargetPointer.Null)
            {
                throw new ArgumentException("Unable to find MethodDesc for the delegate's target method.", nameof(delegateObject));
            }

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            pMethodDef.Value = rts.GetMethodToken(mdHandle);

            TargetPointer mtPtr = rts.GetMethodTable(mdHandle);
            ITypeHandle typeHandle = rts.GetTypeHandle(mtPtr);
            TargetPointer modulePtr = rts.GetModule(typeHandle);
            Contracts.ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
            ppFunctionAssembly.Value = _target.Contracts.Loader.GetAssembly(moduleHandle).Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong asmLocal = default;
            uint methodDefLocal = default;
            int hrLocal = _legacy.GetDelegateFunctionData(delegateObject, new(ref asmLocal), new(ref methodDefLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(ppFunctionAssembly.Value == asmLocal, $"cDAC: {ppFunctionAssembly.Value:x}, DAC: {asmLocal:x}");
                Debug.Assert(pMethodDef.Value == methodDefLocal, $"cDAC: {pMethodDef.Value:x}, DAC: {methodDefLocal:x}");
            }
        }
#endif
        return hr;
    }

    public int GetDelegateTargetObject(ulong delegateObject, DacNullableByRef<ulong> ppTargetObj)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ppTargetObj.IsNullRef)
                throw new ArgumentNullException(nameof(ppTargetObj));
            if (!IsDelegateHelper(delegateObject))
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_UNSUPPORTED_DELEGATE)!;

            DelegateInfo delegateInfo = _target.Contracts.Object.GetDelegateInfo(new TargetPointer(delegateObject));
            if (delegateInfo.DelegateType is not (DelegateType.Closed or DelegateType.Open))
            {
                throw Marshal.GetExceptionForHR(CorDbgHResults.CORDBG_E_UNSUPPORTED_DELEGATE)!;
            }

            ppTargetObj.Value = delegateInfo.TargetObject.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong targetObjLocal = default;
            int hrLocal = _legacy.GetDelegateTargetObject(delegateObject, new(ref targetObjLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(ppTargetObj.Value == targetObjLocal, $"cDAC: {ppTargetObj.Value:x}, DAC: {targetObjLocal:x}");
        }
#endif
        return hr;
    }

    private bool IsDelegateHelper(ulong vmObject)
    {
        TargetPointer mt = _target.Contracts.Object.GetMethodTableAddress(vmObject);
        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
        ITypeHandle typeHandle = rts.GetTypeHandle(mt);
        return rts.IsDelegate(typeHandle);
    }

    public int IsModuleMapped(ulong pModule, DacNullableByRef<Interop.BOOL> isModuleMapped)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_FALSE;
        try
        {
            if (pModule == 0)
                throw new ArgumentException("Module pointer must not be zero.", nameof(pModule));

            if (isModuleMapped.IsNullRef)
                throw new ArgumentNullException(nameof(isModuleMapped));

            isModuleMapped.Value = Interop.BOOL.FALSE;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(pModule));
            if (loader.TryGetLoadedImageContents(handle, out _, out _, out _))
            {
                isModuleMapped.Value = loader.IsModuleMapped(handle) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
                hr = HResults.S_OK;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL isModuleMappedLocal = default;
            int hrLocal = _legacy.IsModuleMapped(pModule, new(ref isModuleMappedLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(isModuleMapped.Value == isModuleMappedLocal, $"cDAC: {isModuleMapped.Value}, DAC: {isModuleMappedLocal}");
        }
#endif
        return hr;
    }

    public int MetadataUpdatesApplied(DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        pResult.Value = Interop.BOOL.FALSE;
        int hr = HResults.S_OK;
        try
        {
            pResult.Value = _target.Contracts.Debugger.MetadataUpdatesApplied() ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.MetadataUpdatesApplied(new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal);
        }
#endif

        return hr;
    }

    public int GetAssemblyFromModule(ulong vmModule, DacNullableByRef<ulong> pVmAssembly)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pVmAssembly.IsNullRef)
                throw new ArgumentNullException(nameof(pVmAssembly));

            pVmAssembly.Value = 0;

            if (vmModule == 0)
                throw new ArgumentException("Module pointer must not be zero.", nameof(vmModule));

            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = loader.GetModuleHandleFromModulePtr(new TargetPointer(vmModule));
            TargetPointer assemblyPtr = loader.GetAssembly(handle);
            pVmAssembly.Value = assemblyPtr.Value;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong assemblyLocal = default;
            int hrLocal = _legacy.GetAssemblyFromModule(vmModule, new(ref assemblyLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pVmAssembly.Value == assemblyLocal, $"cDAC: {pVmAssembly.Value:x}, DAC: {assemblyLocal:x}");
        }
#endif
        return hr;
    }

    public int ParseContinuation(ulong continuationAddress, DacNullableByRef<ulong> pDiagnosticIP, DacNullableByRef<ulong> pNextContinuation, DacNullableByRef<uint> pState)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pDiagnosticIP.IsNullRef || pNextContinuation.IsNullRef || pState.IsNullRef)
                throw new ArgumentException("Output pointers must not be null.");

            ContinuationInfo info = _target.Contracts.Object.GetContinuationInfo(new TargetPointer(continuationAddress));
            pDiagnosticIP.Value = info.DiagnosticIP.Value;
            pNextContinuation.Value = info.Next.Value;
            pState.Value = info.State;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong diagnosticIPLocal = default;
            ulong nextLocal = default;
            uint stateLocal = default;
            int hrLocal = _legacy.ParseContinuation(continuationAddress, new(ref diagnosticIPLocal), new(ref nextLocal), new(ref stateLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pDiagnosticIP.Value == diagnosticIPLocal, $"cDAC: {pDiagnosticIP.Value:x}, DAC: {diagnosticIPLocal:x}");
                Debug.Assert(pNextContinuation.Value == nextLocal, $"cDAC: {pNextContinuation.Value:x}, DAC: {nextLocal:x}");
                Debug.Assert(pState.Value == stateLocal, $"cDAC: {pState.Value}, DAC: {stateLocal}");
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<AsyncLocalData>? _debugEnumerateAsyncLocals;

    private static List<AsyncLocalData> DebugEnumerateAsyncLocals
        => _debugEnumerateAsyncLocals ??= new();

    [UnmanagedCallersOnly]
    private static void EnumerateAsyncLocalsDebugCallback(AsyncLocalData* pLocal, nint _)
    {
        DebugEnumerateAsyncLocals.Add(*pLocal);
    }
#endif

    public int EnumerateAsyncLocals(ulong vmMethod, ulong codeAddr, uint state, nint fpCallback, nint pUserData)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<AsyncLocalData> locals = new();
#endif
        try
        {
            if (vmMethod == 0)
                throw new ArgumentException("vmMethod must not be zero.", nameof(vmMethod));
            if (fpCallback == 0)
                throw new ArgumentNullException(nameof(fpCallback));

            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.MethodDescHandle md = rts.GetMethodDescHandle(new TargetPointer(vmMethod));

            if (!rts.GetAsyncMethodFlags(md).HasFlag(Contracts.AsyncMethodFlags.Thunk))
            {
                TargetCodePointer pCode;
                if (codeAddr != 0)
                {
                    Contracts.ICodeVersions cv = _target.Contracts.CodeVersions;
                    NativeCodeVersionHandle ncvh = cv.GetNativeCodeVersionForIP(new TargetCodePointer(codeAddr));
                    pCode = ncvh.Valid ? cv.GetNativeCode(ncvh) : TargetCodePointer.Null;
                }
                else
                {
                    pCode = rts.GetNativeCode(md);
                }

                if (pCode != TargetCodePointer.Null)
                {
                    pCode = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(pCode);
                    IReadOnlyList<AsyncSuspensionInfo> suspensionPoints = _target.Contracts.DebugInfo.GetAsyncSuspensionPoints(pCode);
                    if (state < (uint)suspensionPoints.Count)
                    {
                        IReadOnlyList<AsyncLocalInfo> localInfos = suspensionPoints[(int)state].Locals;
                        int varCount = localInfos.Count;
                        for (int i = 0; i < varCount; i++)
                        {
                            AsyncLocalData local = new()
                            {
                                Offset = localInfos[i].Offset,
                                IlVarNum = localInfos[i].ILVarNumber,
                            };
#if DEBUG
                            locals.Add(local);
#endif
                            ((delegate* unmanaged<AsyncLocalData*, nint, void>)fpCallback)(&local, pUserData);
                        }
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacy is not null)
        {
            DebugEnumerateAsyncLocals.Clear();
            delegate* unmanaged<AsyncLocalData*, nint, void> debugCallbackPtr = &EnumerateAsyncLocalsDebugCallback;
            int hrLocal = _legacy.EnumerateAsyncLocals(vmMethod, codeAddr, state, (nint)debugCallbackPtr, 0);
            Debug.ValidateHResult(hr, hrLocal);

            if (hr == HResults.S_OK)
            {
                List<AsyncLocalData> legacyLocals = DebugEnumerateAsyncLocals;
                Debug.Assert(locals.Count == legacyLocals.Count,
                    $"cDAC: {locals.Count} async locals, DAC: {legacyLocals.Count}");
                for (int i = 0; i < locals.Count; i++)
                {
                    Debug.Assert(locals[i].Offset == legacyLocals[i].Offset,
                        $"cDAC[{i}].Offset {locals[i].Offset} != DAC {legacyLocals[i].Offset}");
                    Debug.Assert(locals[i].IlVarNum == legacyLocals[i].IlVarNum,
                        $"cDAC[{i}].IlVarNum {locals[i].IlVarNum} != DAC {legacyLocals[i].IlVarNum}");
                }
            }
            DebugEnumerateAsyncLocals.Clear();
        }
#endif
        return hr;
    }

    public int GetGenericArgTokenIndex(ulong vmMethod, DacNullableByRef<uint> pIndex)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (vmMethod == 0)
                throw new ArgumentException("vmMethod must not be zero.", nameof(vmMethod));
            if (pIndex.IsNullRef)
                throw new ArgumentException("pIndex must not be null.", nameof(pIndex));
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.MethodDescHandle md = rts.GetMethodDescHandle(new TargetPointer(vmMethod));

            switch (rts.GetGenericContextLoc(md))
            {
                case GenericContextLoc.None:
                    hr = HResults.S_FALSE;
                    break;
                case GenericContextLoc.InstArgMethodDesc:
                case GenericContextLoc.InstArgMethodTable:
                    pIndex.Value = unchecked((uint)IlNum.TYPECTXT_ILNUM);
                    break;
                case GenericContextLoc.ThisPtr:
                    pIndex.Value = 0u;
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected generic context location: {rts.GetGenericContextLoc(md)}");
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint indexLocal = default;
            int hrLocal = _legacy.GetGenericArgTokenIndex(vmMethod, new(ref indexLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pIndex.Value == indexLocal, $"cDAC: {pIndex.Value}, DAC: {indexLocal}");
        }
#endif
        return hr;
    }

    public int GetFullContextFlags(DacNullableByRef<uint> pFlags)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pFlags.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pFlags));

            pFlags.Value = IPlatformAgnosticContext.GetContextForPlatform(_target).FullContextFlags;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint flagsLocal = 0;
            int hrLocal = _legacy.GetFullContextFlags(pFlags.IsNullRef ? default : new(ref flagsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pFlags.Value == flagsLocal, $"cDAC: {pFlags.Value}, DAC: {flagsLocal}");
        }
#endif
        return hr;
    }

    public int GetTargetContextSize(uint contextFlags, DacNullableByRef<uint> pSize)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pSize.IsNullRef)
                throw new ArgumentNullException(nameof(pSize));

            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);

            ctx.RawContextFlags = contextFlags;
            pSize.Value = ctx.GetSize();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            uint sizeLocal = default;
            int hrLocal = _legacy.GetTargetContextSize(contextFlags, new(ref sizeLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pSize.Value == sizeLocal, $"cDAC: {pSize.Value}, DAC: {sizeLocal}");
        }
#endif
        return hr;
    }

    public int ContextHasExtendedRegisters(ContextBuffer contextBuffer, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (contextBuffer.pContextBytes == 0)
                throw new ArgumentNullException(nameof(contextBuffer));
            if (pResult.IsNullRef)
                throw new ArgumentNullException(nameof(pResult));

            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            if (contextBuffer.contextSize < ctx.Size)
                throw new ArgumentException("Context buffer too small", nameof(contextBuffer));

            ctx.FillFromBuffer(new Span<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size));
            uint size = ctx.GetSize();
            ctx.RawContextFlags = 0;
            pResult.Value = size > ctx.GetSize() ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.ContextHasExtendedRegisters(contextBuffer, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int CompareControlRegisters(ContextBuffer contextBuffer1, ContextBuffer contextBuffer2, DacNullableByRef<Interop.BOOL> pResult)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (contextBuffer1.pContextBytes == 0 || contextBuffer2.pContextBytes == 0)
                throw new ArgumentNullException(contextBuffer1.pContextBytes == 0 ? nameof(contextBuffer1) : nameof(contextBuffer2));
            if (pResult.IsNullRef)
                throw new ArgumentNullException(nameof(pResult));

            IPlatformAgnosticContext ctx1 = IPlatformAgnosticContext.GetContextForPlatform(_target);
            IPlatformAgnosticContext ctx2 = IPlatformAgnosticContext.GetContextForPlatform(_target);
            if (contextBuffer1.contextSize < ctx1.Size || contextBuffer2.contextSize < ctx2.Size)
                throw new ArgumentException("Context buffer too small");

            ctx1.FillFromBuffer(new Span<byte>((void*)contextBuffer1.pContextBytes, (int)ctx1.Size));
            ctx2.FillFromBuffer(new Span<byte>((void*)contextBuffer2.pContextBytes, (int)ctx2.Size));

            pResult.Value = ctx1.StackPointer == ctx2.StackPointer
                && ctx1.InstructionPointer == ctx2.InstructionPointer
                ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            Interop.BOOL resultLocal = default;
            int hrLocal = _legacy.CompareControlRegisters(contextBuffer1, contextBuffer2, new(ref resultLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pResult.Value == resultLocal, $"cDAC: {pResult.Value}, DAC: {resultLocal}");
        }
#endif
        return hr;
    }

    public int CopyContext(ContextBuffer destinationContext, ContextBuffer sourceContext, ContextCopyMode copyMode, uint flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
        // Capture the untouched destination image so the legacy cross-check below can
        // replay the same copy from an identical starting state.
        byte[]? originalDst = (destinationContext.pContextBytes != 0 && destinationContext.contextSize >= ctx.GetSize())
            ? new ReadOnlySpan<byte>((void*)destinationContext.pContextBytes, (int)Math.Min(destinationContext.contextSize, ctx.Size)).ToArray()
            : null;
#endif
        try
        {
            if (copyMode != ContextCopyMode.UseExplicitFlags && flags != 0)
                throw new ArgumentException("Flags are only valid when explicit context flags are requested.", nameof(flags));

            if (sourceContext.pContextBytes == 0 || destinationContext.pContextBytes == 0)
                throw new ArgumentNullException(sourceContext.pContextBytes == 0 ? nameof(sourceContext) : nameof(destinationContext));

            IPlatformAgnosticContext srcCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            srcCtx.FillFromBuffer(new Span<byte>((void*)sourceContext.pContextBytes, (int)Math.Min(sourceContext.contextSize, srcCtx.Size)));
            IPlatformAgnosticContext dstCtx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            dstCtx.FillFromBuffer(new Span<byte>((void*)destinationContext.pContextBytes, (int)Math.Min(destinationContext.contextSize, dstCtx.Size)));
            switch (copyMode)
            {
                case ContextCopyMode.PreserveDestinationFlags:
                    break;
                case ContextCopyMode.MergeSourceFlags:
                    dstCtx.RawContextFlags |= srcCtx.RawContextFlags;
                    break;
                case ContextCopyMode.UseExplicitFlags:
                    dstCtx.RawContextFlags = flags;
                    break;
                default:
                    throw new ArgumentException("Invalid context copy mode.", nameof(copyMode));
            }

            if (sourceContext.contextSize < srcCtx.GetSize() || destinationContext.contextSize < dstCtx.GetSize())
                throw new ArgumentException("Context buffer too small");

            dstCtx.CopyContext(srcCtx);
            int destinationSize = (int)Math.Min(destinationContext.contextSize, dstCtx.Size);
            dstCtx.GetBytes()[..destinationSize].CopyTo(new Span<byte>((void*)destinationContext.pContextBytes, destinationSize));
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && originalDst is not null &&
            sourceContext.pContextBytes != 0 && sourceContext.contextSize >= ctx.GetSize())
        {
            byte[] scratchDst = (byte[])originalDst.Clone();
            byte[] scratchSrc = new ReadOnlySpan<byte>((void*)sourceContext.pContextBytes, (int)Math.Min(sourceContext.contextSize, ctx.Size)).ToArray();
            fixed (byte* pScratchDst = scratchDst)
            fixed (byte* pScratchSrc = scratchSrc)
            {
                ContextBuffer scratchDestination = new() { pContextBytes = (nint)pScratchDst, contextSize = (uint)scratchDst.Length };
                ContextBuffer scratchSource = new() { pContextBytes = (nint)pScratchSrc, contextSize = (uint)scratchSrc.Length };
                int hrLocal = _legacy.CopyContext(scratchDestination, scratchSource, copyMode, flags);
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                    Debug.Assert(new ReadOnlySpan<byte>((void*)destinationContext.pContextBytes, scratchDst.Length).SequenceEqual(scratchDst),
                                 "cDAC and DAC produced different copied contexts");
            }
        }
#endif
        return hr;
    }

    public int WriteRegistersToContext(ContextBuffer contextBuffer, ReadOnlySpan<CorDebugRegister> regs, uint nRegs, ReadOnlySpan<nuint> values)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
        try
        {
            if (contextBuffer.pContextBytes == 0)
                throw new ArgumentNullException(nameof(contextBuffer));
            if (nRegs > 0 && (regs.IsNull() || values.IsNull()))
                throw new ArgumentNullException(regs.IsNull() ? nameof(regs) : nameof(values));
            if (contextBuffer.contextSize < ctx.Size)
                throw new ArgumentException("Context buffer too small", nameof(contextBuffer));

            Span<byte> bufSpan = new Span<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size);
            ctx.FillFromBuffer(bufSpan);

            RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
            for (int i = 0; i < (int)nRegs; i++)
            {
                // Registers with no CONTEXT slot (float / SIMD) are skipped.
                string? name = MapToCdacName(arch, regs[i]);
                if (name is not null)
                    ctx.TrySetRegister(name, new TargetNUInt(values[i]));
            }

            ctx.GetBytes()[..(int)ctx.Size].CopyTo(bufSpan);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && contextBuffer.pContextBytes != 0 && contextBuffer.contextSize >= ctx.Size)
        {
            byte[] scratch = new byte[ctx.Size];
            new ReadOnlySpan<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size).CopyTo(scratch);
            fixed (byte* pScratch = scratch)
            {
                ContextBuffer scratchContext = new() { pContextBytes = (nint)pScratch, contextSize = ctx.Size };
                int hrLocal = _legacy.WriteRegistersToContext(scratchContext, regs, nRegs, values);
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                    Debug.Assert(new ReadOnlySpan<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size).SequenceEqual(scratch),
                                 "cDAC and DAC produced different mutated contexts");
            }
        }
#endif
        return hr;
    }

    public int ReadRegistersFromContext(ContextBuffer contextBuffer, ReadOnlySpan<CorDebugRegister> regs, uint nRegs, Span<ulong> pValues)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (contextBuffer.pContextBytes == 0)
                throw new ArgumentNullException(nameof(contextBuffer));
            if (nRegs > 0 && (regs.IsNull() || pValues.IsNull()))
                throw new ArgumentNullException(regs.IsNull() ? nameof(regs) : nameof(pValues));

            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            if (contextBuffer.contextSize < ctx.Size)
                throw new ArgumentException("Context buffer too small", nameof(contextBuffer));

            ctx.FillFromBuffer(new Span<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size));

            RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
            for (int i = 0; i < (int)nRegs; i++)
            {
                string? name = MapToCdacName(arch, regs[i]);
                if (name is not null && ctx.TryReadRegister(name, out TargetNUInt v))
                {
                    // Integer register: zero-extend the pointer-sized value to 64 bits.
                    pValues[i] = (ulong)v.Value;
                }
                else if (TryReadFloatRegister(ctx, arch, regs[i], out double floatValue))
                {
                    // Float / SIMD register: its scalar 64-bit double bit pattern.
                    pValues[i] = (ulong)BitConverter.DoubleToInt64Bits(floatValue);
                }
                else
                {
                    // Registers with no CONTEXT slot at all read as zero.
                    pValues[i] = 0;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            ulong[] valuesLocal = new ulong[nRegs];
            int hrLocal = _legacy.ReadRegistersFromContext(contextBuffer, regs, nRegs, valuesLocal);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                for (int i = 0; i < (int)nRegs; i++)
                    Debug.Assert(pValues[i] == valuesLocal[i], $"reg[{i}] cDAC: {pValues[i]:x}, DAC: {valuesLocal[i]:x}");
            }
        }
#endif
        return hr;
    }

    // Reads a single float / SIMD register's scalar 64-bit value (as a double) from the target context.
    private static bool TryReadFloatRegister(IPlatformAgnosticContext ctx,
                                             RuntimeInfoArchitecture arch, CorDebugRegister reg, out double value)
    {
        value = 0.0;
        if (!TryGetFloatRegisterIndex(arch, reg, out int index))
            return false;
        return ctx.TryReadFloatingPointRegister(index, out value);
    }

    private static bool TryGetFloatRegisterIndex(RuntimeInfoArchitecture arch, CorDebugRegister reg, out int index)
    {
        int first = arch switch
        {
            RuntimeInfoArchitecture.X86 => (int)CorDebugRegister.REGISTER_X86_FPSTACK_0,
            RuntimeInfoArchitecture.X64 => (int)CorDebugRegister.REGISTER_AMD64_XMM0,
            RuntimeInfoArchitecture.Arm64 => (int)CorDebugRegister.REGISTER_ARM64_V0,
            RuntimeInfoArchitecture.Arm => (int)CorDebugRegister.REGISTER_ARM_D0,
            RuntimeInfoArchitecture.LoongArch64 => (int)CorDebugRegister.REGISTER_LOONGARCH64_F0,
            RuntimeInfoArchitecture.RiscV64 => (int)CorDebugRegister.REGISTER_RISCV64_F0,
            _ => -1,
        };
        index = first < 0 ? -1 : (int)reg - first;
        return index >= 0;
    }

    public int GetAvailableRegistersMask(Interop.BOOL fActive, Interop.BOOL fQuickUnwind, uint regCount, Span<byte> pAvailable)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pAvailable.IsNull())
                throw new ArgumentNullException(nameof(pAvailable));
            if (regCount == 0)
                throw new ArgumentException("regCount must be non-zero", nameof(regCount));

            pAvailable.Clear();

            RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
            WriteAvailableRegistersMask(arch, fActive != Interop.BOOL.FALSE, fQuickUnwind != Interop.BOOL.FALSE,
                                        pAvailable, regCount);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && !pAvailable.IsNull() && regCount > 0)
        {
            byte[] localBuf = new byte[regCount];
            int hrLocal = _legacy.GetAvailableRegistersMask(fActive, fQuickUnwind, regCount, localBuf);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(pAvailable.SequenceEqual(localBuf),
                             "cDAC and DAC produced different availability masks");
        }
#endif
        return hr;
    }

    public int ConvertJitRegNumToCorDebugRegister(uint jitRegNum, DacNullableByRef<CorDebugRegister> pReg, DacNullableByRef<Interop.BOOL> pIsAmbientSP)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pReg.IsNullRef)
                throw new ArgumentNullException(nameof(pReg));

            RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
            bool isAmbientSP = IsAmbientStackPointer(arch, jitRegNum);
            CorDebugRegister? reg = isAmbientSP ? CorDebugRegister.REGISTER_STACK_POINTER : MapJitRegNumToCorDebugRegister(arch, jitRegNum);
            if (reg is null)
                throw new ArgumentException($"Unsupported JIT register {jitRegNum}", nameof(jitRegNum));

            pReg.Value = reg.Value;
            if (!pIsAmbientSP.IsNullRef)
                pIsAmbientSP.Value = isAmbientSP ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
            if (!pReg.IsNullRef) pReg.Value = default;
            if (!pIsAmbientSP.IsNullRef) pIsAmbientSP.Value = Interop.BOOL.FALSE;
        }
#if DEBUG
        if (_legacy is not null)
        {
            CorDebugRegister regLocal = default;
            Interop.BOOL isAmbientSPLocal = default;
            int hrLocal = _legacy.ConvertJitRegNumToCorDebugRegister(jitRegNum, new(ref regLocal), pIsAmbientSP.IsNullRef ? default : new(ref isAmbientSPLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pReg.Value == regLocal, $"cDAC: {(int)(pReg.Value)}, DAC: {(int)regLocal}");
                if (!pIsAmbientSP.IsNullRef)
                {
                    Debug.Assert(pIsAmbientSP.Value == isAmbientSPLocal,
                        $"cDAC: {pIsAmbientSP.Value}, DAC: {isAmbientSPLocal}");
                }
            }
        }
#endif
        return hr;
    }

    public int WriteFloatRegisterToContext(ContextBuffer contextBuffer, CorDebugRegister reg, ReadOnlySpan<byte> pValue, uint valueSize)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
#if DEBUG
        byte[]? originalContext = null;
        if (contextBuffer.pContextBytes != 0 && contextBuffer.contextSize > 0)
            originalContext = new ReadOnlySpan<byte>((void*)contextBuffer.pContextBytes, (int)contextBuffer.contextSize).ToArray();
#endif
        int hr = HResults.S_OK;
        try
        {
            if (contextBuffer.pContextBytes == 0 || pValue.IsNull() ||
                (valueSize != sizeof(float) && valueSize != sizeof(double)))
            {
                throw new ArgumentException("Invalid argument to WriteFloatRegisterToContext");
            }

            IPlatformAgnosticContext ctx = IPlatformAgnosticContext.GetContextForPlatform(_target);
            if (contextBuffer.contextSize < ctx.Size)
                throw new ArgumentException("Context buffer too small", nameof(contextBuffer));

            Span<byte> buf = new Span<byte>((void*)contextBuffer.pContextBytes, (int)ctx.Size);
            ctx.FillFromBuffer(buf);

            RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
            ReadOnlySpan<byte> valueBytes = pValue;

            if (!TryGetFloatRegisterIndex(arch, reg, out int index))
                throw new ArgumentException($"Register {reg} is not a float register", nameof(reg));

            double value = 0;
            if (valueSize == sizeof(float) && arch == RuntimeInfoArchitecture.X86)
                value = BitConverter.ToSingle(valueBytes);
            else
            {
                // R4 writes must preserve the other four bytes of the scalar SIMD value.
                if (valueSize == sizeof(float) && !ctx.TryReadFloatingPointRegister(index, out value))
                    throw new ArgumentException($"Register {reg} is not a float register", nameof(reg));

                valueBytes.CopyTo(MemoryMarshal.AsBytes(new Span<double>(ref value)));
            }

            if (!ctx.TryWriteFloatingPointRegister(index, value))
            {
                throw new ArgumentException($"Register {reg} is not a float register", nameof(reg));
            }
            ctx.GetBytes().CopyTo(buf);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null && originalContext is not null && !pValue.IsNull() &&
            (valueSize == sizeof(float) || valueSize == sizeof(double)))
        {
            // Replay the same write through the legacy DAC on a copy of the
            // pre-write context bytes and confirm the resulting buffers match.
            byte[] legacyContext = originalContext;
            int hrLocal;
            fixed (byte* pLegacy = legacyContext)
            {
                ContextBuffer legacyBuffer = new ContextBuffer { pContextBytes = (nint)pLegacy, contextSize = contextBuffer.contextSize };
                hrLocal = _legacy.WriteFloatRegisterToContext(legacyBuffer, reg, pValue, valueSize);
            }
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ReadOnlySpan<byte> cdacResult = new ReadOnlySpan<byte>((void*)contextBuffer.pContextBytes, (int)contextBuffer.contextSize);
                Debug.Assert(cdacResult.SequenceEqual(legacyContext),
                             "cDAC and DAC produced different context bytes after WriteFloatRegisterToContext");
            }
        }
#endif
        return hr;
    }

    private static void WriteAvailableRegistersMask(RuntimeInfoArchitecture arch, bool fActive, bool fQuickUnwind,
                                                    Span<byte> pAvailable, uint regCount)
    {
        static void SetBit(Span<byte> available, uint regCount, int reg)
        {
            int byteIdx = reg / 8;
            if ((uint)byteIdx < regCount)
                available[byteIdx] |= (byte)(1 << (reg % 8));
        }
        static void SetRange(Span<byte> available, uint regCount, CorDebugRegister first, CorDebugRegister last)
        {
            for (int r = (int)first; r <= (int)last; r++)
                SetBit(available, regCount, r);
        }
        switch (arch)
        {
            case RuntimeInfoArchitecture.X86:
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_X86_EIP);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_X86_ESP);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_X86_EBP);
                if (!fQuickUnwind || fActive)
                    SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_X86_EAX, CorDebugRegister.REGISTER_X86_EDI);
                if (fActive)
                    SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_X86_FPSTACK_0, CorDebugRegister.REGISTER_X86_FPSTACK_7);
                break;

            case RuntimeInfoArchitecture.X64:
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_AMD64_RIP);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_AMD64_RSP);
                if (!fQuickUnwind || fActive)
                    SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_AMD64_RBP, CorDebugRegister.REGISTER_AMD64_R15);
                if (fActive)
                    SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_AMD64_XMM0, CorDebugRegister.REGISTER_AMD64_XMM15);
                break;

            case RuntimeInfoArchitecture.Arm:
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM_PC);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM_SP);
                SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_ARM_R0, CorDebugRegister.REGISTER_ARM_LR);
                break;

            case RuntimeInfoArchitecture.Arm64:
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM64_PC);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM64_SP);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM64_FP);
                SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_ARM64_X0, CorDebugRegister.REGISTER_ARM64_X28);
                SetBit(pAvailable, regCount, (int)CorDebugRegister.REGISTER_ARM64_LR);
                SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_ARM64_V0, CorDebugRegister.REGISTER_ARM64_V31);
                break;

            case RuntimeInfoArchitecture.LoongArch64:
                for (int r = (int)CorDebugRegister.REGISTER_LOONGARCH64_PC;
                         r <= (int)CorDebugRegister.REGISTER_LOONGARCH64_S8; r++)
                    SetBit(pAvailable, regCount, r);
                SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_LOONGARCH64_F0, CorDebugRegister.REGISTER_LOONGARCH64_F31);
                break;

            case RuntimeInfoArchitecture.RiscV64:
                for (int r = (int)CorDebugRegister.REGISTER_RISCV64_PC;
                         r <= (int)CorDebugRegister.REGISTER_RISCV64_T6; r++)
                    SetBit(pAvailable, regCount, r);
                SetRange(pAvailable, regCount, CorDebugRegister.REGISTER_RISCV64_F0, CorDebugRegister.REGISTER_RISCV64_F31);
                break;

            default:
                throw new NotImplementedException($"GetAvailableRegistersMask: unsupported architecture {arch}");
        }
    }

    private static CorDebugRegister? MapJitRegNumToCorDebugRegister(RuntimeInfoArchitecture arch, uint jitRegNum)
    {
        switch (arch)
        {
            case RuntimeInfoArchitecture.X86:
                return jitRegNum switch
                {
                    0 => CorDebugRegister.REGISTER_X86_EAX,
                    1 => CorDebugRegister.REGISTER_X86_ECX,
                    2 => CorDebugRegister.REGISTER_X86_EDX,
                    3 => CorDebugRegister.REGISTER_X86_EBX,
                    4 => CorDebugRegister.REGISTER_X86_ESP,
                    5 => CorDebugRegister.REGISTER_X86_EBP,
                    6 => CorDebugRegister.REGISTER_X86_ESI,
                    7 => CorDebugRegister.REGISTER_X86_EDI,
                    _ => null,
                };

            case RuntimeInfoArchitecture.X64:
                return jitRegNum switch
                {
                    0 => CorDebugRegister.REGISTER_AMD64_RAX,
                    1 => CorDebugRegister.REGISTER_AMD64_RCX,
                    2 => CorDebugRegister.REGISTER_AMD64_RDX,
                    3 => CorDebugRegister.REGISTER_AMD64_RBX,
                    4 => CorDebugRegister.REGISTER_AMD64_RSP,
                    5 => CorDebugRegister.REGISTER_AMD64_RBP,
                    6 => CorDebugRegister.REGISTER_AMD64_RSI,
                    7 => CorDebugRegister.REGISTER_AMD64_RDI,
                    >= 8 and <= 15 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_AMD64_R8 + (int)(jitRegNum - 8)),
                    >= 16 and <= 31 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_AMD64_XMM0 + (int)(jitRegNum - 16)),
                    _ => null,
                };

            case RuntimeInfoArchitecture.Arm:
                return jitRegNum switch
                {
                    <= 12 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_ARM_R0 + (int)jitRegNum),
                    13 => CorDebugRegister.REGISTER_ARM_SP,
                    14 => CorDebugRegister.REGISTER_ARM_LR,
                    15 => CorDebugRegister.REGISTER_ARM_PC,
                    _ => null,
                };

            case RuntimeInfoArchitecture.Arm64:
                return jitRegNum switch
                {
                    <= 28 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_ARM64_X0 + (int)jitRegNum),
                    29 => CorDebugRegister.REGISTER_ARM64_FP,
                    30 => CorDebugRegister.REGISTER_ARM64_LR,
                    31 => CorDebugRegister.REGISTER_ARM64_SP,
                    32 => CorDebugRegister.REGISTER_ARM64_PC,
                    >= 33 and <= 64 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_ARM64_V0 + (int)(jitRegNum - 33)),
                    _ => null,
                };

            case RuntimeInfoArchitecture.LoongArch64:
                return jitRegNum switch
                {
                    0 => null,
                    1 => CorDebugRegister.REGISTER_LOONGARCH64_RA,
                    2 => CorDebugRegister.REGISTER_LOONGARCH64_TP,
                    3 => CorDebugRegister.REGISTER_LOONGARCH64_SP,
                    >= 4 and <= 11 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_LOONGARCH64_A0 + (int)(jitRegNum - 4)),
                    >= 12 and <= 20 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_LOONGARCH64_T0 + (int)(jitRegNum - 12)),
                    21 => CorDebugRegister.REGISTER_LOONGARCH64_X0,
                    22 => CorDebugRegister.REGISTER_LOONGARCH64_FP,
                    >= 23 and <= 31 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_LOONGARCH64_S0 + (int)(jitRegNum - 23)),
                    32 => CorDebugRegister.REGISTER_LOONGARCH64_PC,
                    _ => null,
                };

            case RuntimeInfoArchitecture.RiscV64:
                return jitRegNum switch
                {
                    0 => null,
                    1 => CorDebugRegister.REGISTER_RISCV64_RA,
                    2 => CorDebugRegister.REGISTER_RISCV64_SP,
                    3 => CorDebugRegister.REGISTER_RISCV64_GP,
                    4 => CorDebugRegister.REGISTER_RISCV64_TP,
                    >= 5 and <= 7 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_RISCV64_T0 + (int)(jitRegNum - 5)),
                    8 => CorDebugRegister.REGISTER_RISCV64_FP,
                    9 => CorDebugRegister.REGISTER_RISCV64_S1,
                    >= 10 and <= 17 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_RISCV64_A0 + (int)(jitRegNum - 10)),
                    >= 18 and <= 27 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_RISCV64_S2 + (int)(jitRegNum - 18)),
                    >= 28 and <= 31 => (CorDebugRegister)((int)CorDebugRegister.REGISTER_RISCV64_T3 + (int)(jitRegNum - 28)),
                    32 => CorDebugRegister.REGISTER_RISCV64_PC,
                    _ => null,
                };

            default:
                return null;
        }
    }

    private static bool IsAmbientStackPointer(RuntimeInfoArchitecture arch, uint jitRegNum)
    {
        return arch switch
        {
            RuntimeInfoArchitecture.X86 => jitRegNum == 9,
            RuntimeInfoArchitecture.X64 => jitRegNum == 33,
            RuntimeInfoArchitecture.Arm => jitRegNum == 17,
            RuntimeInfoArchitecture.Arm64 => jitRegNum == 66,
            RuntimeInfoArchitecture.LoongArch64 => jitRegNum == 34,
            RuntimeInfoArchitecture.RiscV64 => jitRegNum == 34,
            _ => false,
        };
    }

    private static string? MapToCdacName(RuntimeInfoArchitecture arch, CorDebugRegister reg)
    {
        int n = (int)reg;
        switch (arch)
        {
            case RuntimeInfoArchitecture.X86:
                return n switch
                {
                    0 => "eip", 1 => "esp", 2 => "ebp",
                    3 => "eax", 4 => "ecx", 5 => "edx",
                    6 => "ebx", 7 => "esi", 8 => "edi",
                    _ => null,
                };

            case RuntimeInfoArchitecture.X64:
                return n switch
                {
                    0 => "rip", 1 => "rsp", 2 => "rbp",
                    3 => "rax", 4 => "rcx", 5 => "rdx",
                    6 => "rbx", 7 => "rsi", 8 => "rdi",
                    >= 9 and <= 16 => "r" + (n - 9 + 8).ToString(),
                    _ => null,
                };

            case RuntimeInfoArchitecture.Arm:
                return n switch
                {
                    0 => "pc",
                    1 => "sp",
                    >= 2 and <= 14 => "r" + (n - 2).ToString(),
                    15 => "lr",
                    _ => null,
                };

            case RuntimeInfoArchitecture.Arm64:
                return n switch
                {
                    0 => "pc",
                    1 => "sp",
                    2 => "fp",
                    >= 3 and <= 31 => "x" + (n - 3).ToString(),
                    32 => "lr",
                    _ => null,
                };

            case RuntimeInfoArchitecture.LoongArch64:
                return n switch
                {
                    0 => "pc", 1 => "sp", 2 => "fp", 3 => "ra", 4 => "tp",
                    >= 5 and <= 12 => "a" + (n - 5).ToString(),
                    >= 13 and <= 21 => "t" + (n - 13).ToString(),
                    22 => "x0",
                    >= 23 and <= 31 => "s" + (n - 23).ToString(),
                    _ => null,
                };

            case RuntimeInfoArchitecture.RiscV64:
                return n switch
                {
                    0 => "pc", 1 => "sp", 2 => "fp", 3 => "ra", 4 => "gp", 5 => "tp",
                    >= 6 and <= 8 => "t" + (n - 6).ToString(),
                    9 => "s1",
                    >= 10 and <= 17 => "a" + (n - 10).ToString(),
                    >= 18 and <= 27 => "s" + (n - 18 + 2).ToString(),
                    >= 28 and <= 31 => "t" + (n - 28 + 3).ToString(),
                    _ => null,
                };

            default:
                return null;
        }
    }

    public int GetRuntimeVersion(DacNullableByRef<COR_VERSION> pVersion)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pVersion.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pVersion));
            pVersion.Value = default;

            ReadOnlySpan<char> productVersion = _target.Contracts.RuntimeInfo.GetRuntimeProductVersion().AsSpan();
            int suffix = productVersion.IndexOfAny('-', '+');
            if (!Version.TryParse(suffix >= 0 ? productVersion[..suffix] : productVersion, out Version? version) ||
                version.Build < 0 || version.Revision >= 0)
                throw new FormatException($"Expected a three-component runtime product version, got '{productVersion}'.");

            pVersion.Value = new COR_VERSION
            {
                dwMajor = (uint)version.Major,
                dwMinor = (uint)version.Minor,
                dwBuild = (uint)version.Build,
                dwSubBuild = 0,
            };
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            COR_VERSION versionLocal = default;
            int hrLocal = _legacy.GetRuntimeVersion(pVersion.IsNullRef ? default : new(ref versionLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pVersion.Value.dwMajor == versionLocal.dwMajor, $"cDAC: {pVersion.Value.dwMajor}, DAC: {versionLocal.dwMajor}");
                Debug.Assert(pVersion.Value.dwMinor == versionLocal.dwMinor, $"cDAC: {pVersion.Value.dwMinor}, DAC: {versionLocal.dwMinor}");
                Debug.Assert(pVersion.Value.dwBuild == versionLocal.dwBuild, $"cDAC: {pVersion.Value.dwBuild}, DAC: {versionLocal.dwBuild}");
                Debug.Assert(pVersion.Value.dwSubBuild == versionLocal.dwSubBuild, $"cDAC: {pVersion.Value.dwSubBuild}, DAC: {versionLocal.dwSubBuild}");
            }
        }
#endif
        return hr;
    }

    public int GetTargetInfo(DacNullableByRef<TargetInfo> pTargetInfo)

    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pTargetInfo.IsNullRef)
                throw new ArgumentException("Output pointer cannot be null.", nameof(pTargetInfo));
            Contracts.IRuntimeInfo runtimeInfo = _target.Contracts.RuntimeInfo;

            pTargetInfo.Value.Arch = runtimeInfo.GetTargetArchitecture() switch
            {
                Contracts.RuntimeInfoArchitecture.X86 => TargetArchitecture.X86,
                Contracts.RuntimeInfoArchitecture.X64 => TargetArchitecture.AMD64,
                Contracts.RuntimeInfoArchitecture.Arm => TargetArchitecture.Arm,
                Contracts.RuntimeInfoArchitecture.Arm64 => TargetArchitecture.Arm64,
                Contracts.RuntimeInfoArchitecture.LoongArch64 => TargetArchitecture.LoongArch64,
                Contracts.RuntimeInfoArchitecture.RiscV64 => TargetArchitecture.RiscV64,
                Contracts.RuntimeInfoArchitecture.Wasm => TargetArchitecture.Wasm,
                _ => TargetArchitecture.Unknown,
            };

            pTargetInfo.Value.OS = runtimeInfo.GetTargetOperatingSystem() switch
            {
                Contracts.RuntimeInfoOperatingSystem.Windows => TargetOperatingSystem.Windows,
                Contracts.RuntimeInfoOperatingSystem.Unix => TargetOperatingSystem.Unix,
                Contracts.RuntimeInfoOperatingSystem.Browser => TargetOperatingSystem.Browser,
                Contracts.RuntimeInfoOperatingSystem.Apple => TargetOperatingSystem.Apple,
                _ => TargetOperatingSystem.Unknown,
            };

            pTargetInfo.Value.PointerSize = (uint)_target.PointerSize;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacy is not null)
        {
            TargetInfo targetInfoLocal = default;
            int hrLocal = _legacy.GetTargetInfo(pTargetInfo.IsNullRef ? default : new(ref targetInfoLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pTargetInfo.Value.Arch == targetInfoLocal.Arch, $"cDAC: {pTargetInfo.Value.Arch}, DAC: {targetInfoLocal.Arch}");
                Debug.Assert(pTargetInfo.Value.OS == targetInfoLocal.OS, $"cDAC: {pTargetInfo.Value.OS}, DAC: {targetInfoLocal.OS}");
                Debug.Assert(pTargetInfo.Value.PointerSize == targetInfoLocal.PointerSize, $"cDAC: {pTargetInfo.Value.PointerSize}, DAC: {targetInfoLocal.PointerSize}");
            }
        }
#endif
        return hr;
    }

    // Fills a DebuggerIPCE_ExpandedTypeData entry for a single type parameter, falling back to System.__Canon on failure.
    private void FillExpandedTypeDataWithCanonFallback(IRuntimeTypeSystem rts, ITypeHandle typeHandle, ITypeHandle thCanon, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        try
        {
            TypeHandleToExpandedTypeInfoImpl(rts, AreValueTypesBoxed.NoValueTypeBoxing, typeHandle, pTypeInfo);
        }
        catch (VirtualReadException)
        {
            TypeHandleToExpandedTypeInfoImpl(rts, AreValueTypesBoxed.NoValueTypeBoxing, thCanon, pTypeInfo);
        }
    }

    // True if `a` and `b` share the same non-zero TypeDef RID and Module.
    // Mirrors native MethodTable::HasSameTypeDefAs.
    private static bool HasSameTypeDefAs(IRuntimeTypeSystem rts, ITypeHandle a, ITypeHandle b)
    {
        if (a.Address == b.Address)
            return true;
        uint ridA = EcmaMetadataUtils.GetRowId(rts.GetTypeDefToken(a));
        uint ridB = EcmaMetadataUtils.GetRowId(rts.GetTypeDefToken(b));
        if (ridA == 0 || ridA != ridB)
            return false;
        return rts.GetModule(a) == rts.GetModule(b);
    }

    // Walks the parent chain of `start` and returns the first MethodTable whose TypeDef matches `parent`,
    // or default if no match is found. The walk is bounded by a hard iteration cap to defend against
    // cycles observed in corrupt dumps. Mirrors native MethodTable::GetMethodTableMatchingParentClass.
    private static ITypeHandle? GetMethodTableMatchingParentClass(IRuntimeTypeSystem rts, ITypeHandle start, ITypeHandle parent)
    {
        ITypeHandle current = start;
        TargetPointer prev = TargetPointer.Null;
        for (int i = 0; i < 1000; i++)
        {
            if (HasSameTypeDefAs(rts, current, parent))
                return current;
            TargetPointer next = rts.GetParentMethodTable(current);
            if (next == TargetPointer.Null || next == prev || next == current.Address)
                break;
            prev = current.Address;
            current = rts.GetTypeHandle(next);
        }
        return null;
    }

    // Shared core implementation for TypeHandleToExpandedTypeInfo and GetObjectExpandedTypeInfo.
    private void TypeHandleToExpandedTypeInfoImpl(IRuntimeTypeSystem rts, AreValueTypesBoxed boxed, ITypeHandle typeHandle, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        *pTypeInfo = default;
        CorElementType elementType = GetElementType(rts, typeHandle);
        WriteLittleEndian(ref pTypeInfo->elementType, (int)elementType);

        switch (elementType)
        {
            case CorElementType.Array:
            case CorElementType.SzArray:
                FillArrayTypeInfo(rts, typeHandle, pTypeInfo);
                break;

            case CorElementType.Ptr:
            case CorElementType.Byref:
                FillPtrTypeInfo(rts, boxed, typeHandle, pTypeInfo);
                break;

            case CorElementType.ValueType:
                if (boxed == AreValueTypesBoxed.OnlyPrimitivesUnboxed || boxed == AreValueTypesBoxed.AllBoxed)
                {
                    WriteLittleEndian(ref pTypeInfo->elementType, (int)CorElementType.Class);
                }
                FillClassTypeInfo(rts, typeHandle, pTypeInfo);
                break;

            case CorElementType.Class:
                FillClassTypeInfo(rts, typeHandle, pTypeInfo);
                break;

            case CorElementType.FnPtr:
                FillFnPtrTypeInfo(rts, boxed, typeHandle, pTypeInfo);
                break;

            default:
                if (boxed == AreValueTypesBoxed.AllBoxed)
                {
                    WriteLittleEndian(ref pTypeInfo->elementType, (int)CorElementType.Class);
                    FillClassTypeInfo(rts, typeHandle, pTypeInfo);
                }
                break;
        }
    }

    // Determines the CorElementType for a type handle, mapping System.Object and System.String
    // to their specific element types (the runtime's GetSignatureCorElementType returns E_T_CLASS
    // for both Object and String).
    private static CorElementType GetElementType(IRuntimeTypeSystem rts, ITypeHandle? typeHandle)
    {
        if (typeHandle is null)
            return CorElementType.Void;

        if (rts.IsString(typeHandle))
            return CorElementType.String;

        if (rts.IsObject(typeHandle))
            return CorElementType.Object;

        return rts.GetSignatureCorElementType(typeHandle);
    }

    // Mirrors native TypeHandle::UpCastTypeIfNeeded — for continuation types, returns the
    // parent (continuation base) type handle instead.
    private static ITypeHandle UpCastTypeIfNeeded(IRuntimeTypeSystem rts, ITypeHandle typeHandle)
    {
        if (rts.IsContinuationWithoutMetadata(typeHandle))
        {
            TargetPointer parentMT = rts.GetParentMethodTable(typeHandle);
            if (parentMT != TargetPointer.Null)
                return rts.GetTypeHandle(parentMT);
        }
        return typeHandle;
    }

    // Fills ArrayTypeData for E_T_ARRAY and E_T_SZARRAY.
    // Mirrors native DacDbiInterfaceImpl::GetArrayTypeInfo.
    private void FillArrayTypeInfo(IRuntimeTypeSystem rts, ITypeHandle typeHandle, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        Debug.Assert(rts.IsArray(typeHandle, out _));
        rts.IsArray(typeHandle, out uint rank);
        WriteLittleEndian(ref pTypeInfo->ArrayTypeData_arrayRank, rank);
        ITypeHandle elemTypeHandle = rts.GetTypeParam(typeHandle);
        FillBasicTypeInfo(rts, elemTypeHandle, out pTypeInfo->ArrayTypeData_arrayTypeArg);
    }

    // Fills UnaryTypeData for E_T_PTR and E_T_BYREF (or ClassTypeData if AllBoxed).
    private void FillPtrTypeInfo(IRuntimeTypeSystem rts, AreValueTypesBoxed boxed, ITypeHandle typeHandle, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        if (boxed == AreValueTypesBoxed.AllBoxed)
        {
            FillClassTypeInfo(rts, typeHandle, pTypeInfo);
        }
        else
        {
            ITypeHandle paramTypeHandle = rts.GetTypeParam(typeHandle);
            FillBasicTypeInfo(rts, paramTypeHandle, out pTypeInfo->UnaryTypeData_unaryTypeArg);
        }
    }

    // Fills ClassTypeData for E_T_CLASS and E_T_VALUETYPE.
    private void FillClassTypeInfo(IRuntimeTypeSystem rts, ITypeHandle typeHandle, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        typeHandle = UpCastTypeIfNeeded(rts, typeHandle);

        TargetPointer modulePtr = rts.GetModule(typeHandle);
        Contracts.ILoader loader = _target.Contracts.Loader;
        Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);

        ReadOnlySpan<ITypeHandle> instantiation = rts.GetInstantiation(typeHandle);
        if (instantiation.Length > 0)
        {
            // Generic instantiation — set the type handle so the debugger can fetch type arguments
            WriteLittleEndian(ref pTypeInfo->ClassTypeData_typeHandle, typeHandle.Address.Value);
        }
        // else: non-generic — typeHandle stays null

        WriteLittleEndian(ref pTypeInfo->ClassTypeData_metadataToken, rts.GetTypeDefToken(typeHandle));

        Debug.Assert(modulePtr != TargetPointer.Null);
        WriteLittleEndian(ref pTypeInfo->ClassTypeData_vmAssembly, loader.GetAssembly(moduleHandle).Value);
    }

    // Fills NaryTypeData for E_T_FNPTR (or ClassTypeData if AllBoxed).
    private void FillFnPtrTypeInfo(IRuntimeTypeSystem rts, AreValueTypesBoxed boxed, ITypeHandle typeHandle, DebuggerIPCE_ExpandedTypeData* pTypeInfo)
    {
        if (boxed == AreValueTypesBoxed.AllBoxed)
        {
            FillClassTypeInfo(rts, typeHandle, pTypeInfo);
        }
        else
        {
            WriteLittleEndian(ref pTypeInfo->NaryTypeData_typeHandle, typeHandle.Address.Value);
        }
    }

    // Fills a DebuggerIPCE_BasicTypeData for a type handle — used for array element types
    // and ptr/byref referent types. Exposed as internal so tests can build the ArgInfoList
    // needed to round-trip an ITypeHandle through GetExactTypeHandle.
    internal void FillBasicTypeInfo(IRuntimeTypeSystem rts, ITypeHandle typeHandle, out DebuggerIPCE_BasicTypeData typeInfo)
    {
        typeInfo = default;
        CorElementType elementType = GetElementType(rts, typeHandle);
        WriteLittleEndian(ref typeInfo.elementType, (int)elementType);

        switch (elementType)
        {
            case CorElementType.Array:
            case CorElementType.SzArray:
            case CorElementType.FnPtr:
            case CorElementType.Ptr:
            case CorElementType.Byref:
                WriteLittleEndian(ref typeInfo.vmTypeHandle, typeHandle.Address.Value);
                // metadataToken and vmAssembly stay zero
                break;

            case CorElementType.Class:
            case CorElementType.ValueType:
            {
                typeHandle = UpCastTypeIfNeeded(rts, typeHandle);

                TargetPointer modulePtr = rts.GetModule(typeHandle);
                Contracts.ILoader loader = _target.Contracts.Loader;
                Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);

                ReadOnlySpan<ITypeHandle> instantiation = rts.GetInstantiation(typeHandle);
                if (instantiation.Length > 0)
                {
                    WriteLittleEndian(ref typeInfo.vmTypeHandle, typeHandle.Address.Value);
                }
                // else: vmTypeHandle stays null

                WriteLittleEndian(ref typeInfo.metadataToken, rts.GetTypeDefToken(typeHandle));
                Debug.Assert(modulePtr != TargetPointer.Null);
                WriteLittleEndian(ref typeInfo.vmAssembly, loader.GetAssembly(moduleHandle).Value);
                break;
            }

            default:
                // All fields zero
                break;
        }
    }

    // Little-endian read/write helpers for IPCE structs.
    // Native IPCE structs use Portable<T>, which stores data in little-endian format.
    // These helpers ensure managed reads/writes match that convention.
    private static void WriteLittleEndian<T>(ref T dest, T value) where T : unmanaged, IBinaryInteger<T>
    {
        if (BitConverter.IsLittleEndian)
        {
            dest = value;
        }
        else
        {
            Span<byte> destBytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref dest, 1));
            value.WriteLittleEndian(destBytes);
        }
    }

    internal static T ReadLittleEndian<T>(T value) where T : unmanaged, IBinaryInteger<T>
    {
        if (BitConverter.IsLittleEndian)
            return value;
        MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref value, 1)).Reverse();
        return value;
    }

}
