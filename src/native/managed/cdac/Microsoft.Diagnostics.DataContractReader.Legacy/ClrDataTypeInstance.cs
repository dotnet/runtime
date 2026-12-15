// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
public sealed partial class ClrDataTypeInstance : IXCLRDataTypeInstance
{
    private readonly Lock _apiLock;
    private readonly Target _target;
    private readonly ITypeHandle _typeHandle;
    private readonly IXCLRDataTypeInstance? _legacyImpl;

    internal ITypeHandle TypeHandle => _typeHandle;
    internal IXCLRDataTypeInstance? LegacyImpl => _legacyImpl;

    public ClrDataTypeInstance(Target target, ITypeHandle typeHandle, IXCLRDataTypeInstance? legacyImpl, Lock apiLock)
    {
        _apiLock = apiLock;
        _target = target;
        _typeHandle = typeHandle;
        _legacyImpl = legacyImpl;
    }

    int IXCLRDataTypeInstance.StartEnumMethodInstances(DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumMethodInstance(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> methodInstance)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EndEnumMethodInstances(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.StartEnumMethodInstancesByName(string? name, uint flags, DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumMethodInstanceByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> method)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EndEnumMethodInstancesByName(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetNumStaticFields(DacNullableByRef<uint> numFields)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetStaticFieldByIndex(uint index, IXCLRDataTask? tlsTask, DacComNullableByRef<IXCLRDataValue> field, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf, DacNullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.StartEnumStaticFieldsByName(string? name, uint flags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumStaticFieldByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EndEnumStaticFieldsByName(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetNumTypeArguments(DacNullableByRef<uint> numTypeArgs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetTypeArgumentByIndex(uint index, DacComNullableByRef<IXCLRDataTypeInstance> typeArg)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetName(uint flags, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (flags != 0)
                throw new ArgumentException("GetName requires flags=0.", nameof(flags));

            string name = _typeHandle.GetName(_target);
            OutputBufferHelpers.CopyStringToBuffer(nameBuf, nameLen, name, out bool truncated);
            if (truncated)
                hr = CorDbgHResults.ERROR_INSUFFICIENT_BUFFER;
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
            if (hr >= 0)
            {
                string nameLenMessage = nameLen.IsNullRef
                    ? $"cDAC: <null>, DAC: {nameLenLocal}"
                    : $"cDAC: {nameLen.Value}, DAC: {nameLenLocal}";
                Debug.Assert(nameLen.IsNullRef || nameLenLocal == nameLen.Value, nameLenMessage);

                if (!nameBuf.IsEmpty && nameLenLocal > 0)
                {
                    string dacName = new string(nameBufLocal, 0, (int)nameLenLocal - 1);
                    string cdacName = new string(nameBuf.Slice(0, (int)nameLenLocal - 1));
                    Debug.Assert(dacName == cdacName, $"cDAC: {cdacName}, DAC: {dacName}");
                }
            }
        }
#endif

        return hr;
    }

    int IXCLRDataTypeInstance.GetModule(DacComNullableByRef<IXCLRDataModule> mod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetDefinition(DacComNullableByRef<IXCLRDataTypeDefinition> typeDefinition)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        int hrLocal = HResults.S_OK;
        IXCLRDataTypeDefinition? legacyDefinition = null;
        if (_legacyImpl is not null && !typeDefinition.IsNullRef)
        {
            DacComNullableByRef<IXCLRDataTypeDefinition> legacyDefinitionOut = new(isNullRef: false);
            hrLocal = _legacyImpl.GetDefinition(legacyDefinitionOut);
            legacyDefinition = legacyDefinitionOut.Interface;
        }

        try
        {
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle? definitionType = null;
            TargetPointer module = default;
            uint token = 0;

            if (rts.IsArray(_typeHandle, out _) || rts.IsFunctionPointer(_typeHandle, out _, out _))
            {
                definitionType = _typeHandle;
                module = rts.GetModule(definitionType);
                token = rts.GetTypeDefToken(definitionType);
            }
            else if (rts.IsTypeDesc(_typeHandle) && rts.HasTypeParam(_typeHandle))
            {
                definitionType = rts.GetTypeParam(_typeHandle);
                module = rts.GetModule(definitionType);
                token = rts.GetTypeDefToken(definitionType);
            }
            else
            {
                module = rts.GetModule(_typeHandle);
                token = rts.GetTypeDefToken(_typeHandle);
                ILoader loader = _target.Contracts.Loader;
                Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(module);
                TargetPointer definitionTypeAddress = loader.GetModuleLookupMapElement(
                    moduleHandle,
                    ModuleLookupMapKind.TypeDefToMethodTable,
                    token,
                    out _);
                definitionType = definitionTypeAddress == TargetPointer.Null ? null : rts.GetTypeHandle(definitionTypeAddress);
            }

            typeDefinition.Interface = new ClrDataTypeDefinition(
                _target,
                module,
                token,
                definitionType,
                legacyDefinition,
                _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null && !typeDefinition.IsNullRef)
        {
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int IXCLRDataTypeInstance.GetFlags(DacNullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.IsSameObject(IXCLRDataTypeInstance? type)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.Request(uint reqCode, uint inBufferSize, ReadOnlySpan<byte> inBuffer, uint outBufferSize, Span<byte> outBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetNumStaticFields2(uint flags, DacNullableByRef<uint> numFields)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.StartEnumStaticFields(uint flags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumStaticField(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EndEnumStaticFields(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.StartEnumStaticFieldsByName2(string? name, uint nameFlags, uint fieldFlags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumStaticFieldByName2(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EndEnumStaticFieldsByName2(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetStaticFieldByToken(uint token, IXCLRDataTask? tlsTask, DacComNullableByRef<IXCLRDataValue> field, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetBase(DacComNullableByRef<IXCLRDataTypeInstance> @base)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumStaticField2(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf, DacComNullableByRef<IXCLRDataModule> tokenScope, DacNullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.EnumStaticFieldByName3(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value, DacComNullableByRef<IXCLRDataModule> tokenScope, DacNullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeInstance.GetStaticFieldByToken2(IXCLRDataModule? tokenScope, uint token, IXCLRDataTask? tlsTask, DacComNullableByRef<IXCLRDataValue> field, uint bufLen, DacNullableByRef<uint> nameLen, Span<char> nameBuf)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
}
