// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
public sealed partial class ClrDataTypeDefinition : IXCLRDataTypeDefinition
{
    private readonly Lock _apiLock;
    private readonly Target _target;
    private readonly TargetPointer _module;
    private readonly uint _token;
    private readonly ITypeHandle? _typeHandle;
    private readonly IXCLRDataTypeDefinition? _legacyImpl;

    public ClrDataTypeDefinition(
        Target target,
        TargetPointer module,
        uint token,
        ITypeHandle? typeHandle,
        IXCLRDataTypeDefinition? legacyImpl,
        Lock apiLock)
    {
        _apiLock = apiLock;
        _target = target;
        _module = module;
        _token = token;
        _typeHandle = typeHandle;
        _legacyImpl = legacyImpl;
    }

    int IXCLRDataTypeDefinition.GetModule(ComNullableByRef<IXCLRDataModule> mod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.StartEnumMethodDefinitions(NullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumMethodDefinition(NullableByRef<ulong> handle, ComNullableByRef<IXCLRDataMethodDefinition> methodDefinition)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EndEnumMethodDefinitions(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.StartEnumMethodDefinitionsByName(string? name, uint flags, NullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumMethodDefinitionByName(NullableByRef<ulong> handle, ComNullableByRef<IXCLRDataMethodDefinition> method)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EndEnumMethodDefinitionsByName(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetMethodDefinitionByToken(uint token, ComNullableByRef<IXCLRDataMethodDefinition> methodDefinition)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.StartEnumInstances(IXCLRDataAppDomain? appDomain, NullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumInstance(NullableByRef<ulong> handle, ComNullableByRef<IXCLRDataTypeInstance> instance)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EndEnumInstances(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetName(uint flags, uint bufLen, NullableByRef<uint> nameLen, Span<char> nameBuf)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (flags != 0)
                throw new ArgumentException();

            string name;
            if (_typeHandle is null)
            {
                Contracts.ModuleHandle module = _target.Contracts.Loader.GetModuleHandleFromModulePtr(_module);
                MetadataReader reader = _target.Contracts.EcmaMetadata.GetMetadata(module) ?? throw new NotImplementedException();
                TypeDefinitionHandle typeDefinitionHandle = MetadataTokens.TypeDefinitionHandle((int)EcmaMetadataUtils.GetRowId(_token));
                TypeDefinition typeDefinition = reader.GetTypeDefinition(typeDefinitionHandle);
                string typeName = reader.GetString(typeDefinition.Name);
                string typeNamespace = reader.GetString(typeDefinition.Namespace);
                name = string.IsNullOrEmpty(typeNamespace) ? typeName : $"{typeNamespace}.{typeName}";
            }
            else
            {
                name = _typeHandle.GetName(_target);
            }

            OutputBufferHelpers.CopyStringToBuffer(nameBuf, nameLen, name, out bool truncated);
            if (!nameBuf.IsNull() && truncated)
                throw Marshal.GetExceptionForHR(CorDbgHResults.ERROR_INSUFFICIENT_BUFFER)!;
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
                if (!nameLen.IsNullRef)
                    Debug.Assert(nameLenLocal == nameLen.Value, $"cDAC: {nameLen.Value:x}, DAC: {nameLenLocal:x}");

                if (!nameBuf.IsEmpty && nameLenLocal > 0)
                {
                    int cmpLen = Math.Min((int)nameLenLocal - 1, nameBuf.Length);
                    string dacName = new(nameBufLocal, 0, cmpLen);
                    string cdacName = new(nameBuf.Slice(0, cmpLen));
                    Debug.Assert(dacName == cdacName, $"cDAC: {cdacName}, DAC: {dacName}");
                }
            }
        }
#endif

        return hr;
    }

    int IXCLRDataTypeDefinition.GetTokenAndScope(NullableByRef<uint> token, ComNullableByRef<IXCLRDataModule> mod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            token.TrySet(_token);

            if (!mod.IsNullRef)
            {
                IXCLRDataModule? legacyMod = null;
                if (_legacyImpl is not null)
                {
                    ComNullableByRef<IXCLRDataModule> legacyModOut = new(isNullRef: false);
                    int hrLegacy = _legacyImpl.GetTokenAndScope(NullableByRef<uint>.Null, legacyModOut);
                    if (hrLegacy >= 0)
                        legacyMod = legacyModOut.Interface;
                }

                mod.Interface = new ClrDataModule(_module, _target, legacyMod, _apiLock);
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
            uint tokenLocal = 0;
            ComNullableByRef<IXCLRDataModule> legacyModOut = new(isNullRef: mod.IsNullRef);
            int hrLocal = _legacyImpl.GetTokenAndScope(validateToken ? new(ref tokenLocal) : NullableByRef<uint>.Null, legacyModOut);

            Debug.ValidateHResult(hr, hrLocal);
            if (validateToken && hr >= 0)
                Debug.Assert(tokenLocal == token.Value, $"cDAC: {token.Value:x}, DAC: {tokenLocal:x}");
        }
#endif

        return hr;
    }

    int IXCLRDataTypeDefinition.GetCorElementType(NullableByRef<uint> type)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (type.IsNullRef)
                throw new NullReferenceException();

            if (_typeHandle is null)
                throw new NotImplementedException();

            type.Value = (uint)_target.Contracts.RuntimeTypeSystem.GetInternalCorElementType(_typeHandle);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint typeLocal = 0;
            int hrLocal = _legacyImpl.GetCorElementType(type.IsNullRef ? NullableByRef<uint>.Null : new(ref typeLocal));

            Debug.ValidateHResult(hr, hrLocal);
            if (hr >= 0)
                Debug.Assert(typeLocal == type.Value, $"cDAC: {type.Value:x}, DAC: {typeLocal:x}");
        }
#endif

        return hr;
    }

    int IXCLRDataTypeDefinition.GetFlags(NullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.IsSameObject(IXCLRDataTypeDefinition? type)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.Request(uint reqCode, uint inBufferSize, ReadOnlySpan<byte> inBuffer, uint outBufferSize, Span<byte> outBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetArrayRank(NullableByRef<uint> rank)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetBase(ComNullableByRef<IXCLRDataTypeDefinition> @base)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetNumFields(uint flags, NullableByRef<uint> numFields)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.StartEnumFields(uint flags, NullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumField(NullableByRef<ulong> handle, uint nameBufLen, NullableByRef<uint> nameLen, Span<char> nameBuf, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags, NullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EndEnumFields(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.StartEnumFieldsByName(string? name, uint nameFlags, uint fieldFlags, NullableByRef<ulong> handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        handle.TrySet(0);

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumFieldByName(NullableByRef<ulong> handle, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags, NullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EndEnumFieldsByName(ulong handle)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetFieldByToken(uint token, uint nameBufLen, NullableByRef<uint> nameLen, Span<char> nameBuf, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetTypeNotification(NullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.SetTypeNotification(uint flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumField2(NullableByRef<ulong> handle, uint nameBufLen, NullableByRef<uint> nameLen, Span<char> nameBuf, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags, ComNullableByRef<IXCLRDataModule> tokenScope, NullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.EnumFieldByName2(NullableByRef<ulong> handle, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags, ComNullableByRef<IXCLRDataModule> tokenScope, NullableByRef<uint> token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataTypeDefinition.GetFieldByToken2(IXCLRDataModule? tokenScope, uint token, uint nameBufLen, NullableByRef<uint> nameLen, Span<char> nameBuf, ComNullableByRef<IXCLRDataTypeDefinition> type, NullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
}
