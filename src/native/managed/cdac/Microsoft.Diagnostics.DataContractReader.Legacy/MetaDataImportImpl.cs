// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
internal sealed partial class MetaDataImportImpl : ICustomQueryInterface, IMetaDataImport2, IMetaDataAssemblyImport
{
    private readonly Lock _apiLock;
    private readonly MetadataReader _reader;
    private readonly IMetaDataImport? _legacyImport;
    private readonly IMetaDataImport2? _legacyImport2;
    private readonly IMetaDataAssemblyImport? _legacyAssemblyImport;
    private Dictionary<int, uint>? _interfaceImplToTypeDef;
    private Dictionary<int, uint>? _paramToMethod;

    private static int GetRID(uint token) => (int)EcmaMetadataUtils.GetRowId(token);

    // Tracks GCHandle values allocated by AllocEnum so that CountEnum, ResetEnum,
    // and CloseEnum can distinguish cDAC-created enum handles from legacy HENUMInternal*.
    // ConcurrentDictionary is used because COM objects may be called from multiple threads.
    private readonly ConcurrentDictionary<nint, byte> _cdacEnumHandles = new();

    public MetaDataImportImpl(MetadataReader reader, IMetaDataImport? legacyImport, Lock apiLock)
    {
        _apiLock = apiLock;
        _reader = reader;
        _legacyImport = legacyImport;
        _legacyImport2 = legacyImport as IMetaDataImport2;
        _legacyAssemblyImport = legacyImport as IMetaDataAssemblyImport;
    }

    unsafe CustomQueryInterfaceResult ICustomQueryInterface.GetInterface(ref Guid iid, out nint ppv)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        ppv = default;

        if (iid == typeof(IMetaDataImport).GUID)
        {
            // ConvertToUnmanaged returns an already-AddRef'd IMetaDataImport2 COM pointer.
            // Return it directly so consumers get the full IMetaDataImport2 vtable.
            ppv = (nint)ComInterfaceMarshaller<IMetaDataImport2>.ConvertToUnmanaged(this);
            return CustomQueryInterfaceResult.Handled;
        }

        return CustomQueryInterfaceResult.NotHandled;
    }


    private sealed class MetadataEnum
    {
        public List<uint> Tokens { get; }
        public int Position { get; set; }

        public MetadataEnum(List<uint> tokens)
        {
            Tokens = tokens;
        }
    }

    private nint AllocEnum(List<uint> tokens)
    {
        MetadataEnum e = new(tokens);
        GCHandle handle = GCHandle.Alloc(e);
        nint ptr = GCHandle.ToIntPtr(handle);
        _cdacEnumHandles.TryAdd(ptr, 0);
        return ptr;
    }

    private MetadataEnum GetEnum(nint hEnum)
    {
        if (hEnum == 0 || !_cdacEnumHandles.ContainsKey(hEnum))
            throw new ArgumentException("Invalid enum handle.", nameof(hEnum));
        GCHandle handle = GCHandle.FromIntPtr(hEnum);
        return (MetadataEnum)(handle.Target ?? throw new ArgumentException("Enum handle target is null.", nameof(hEnum)));
    }

    private int FillEnum(DacNullableByRef<nint> phEnum, List<uint> tokens, Span<uint> rTokens, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        if (phEnum.IsNullRef)
            return HResults.E_INVALIDARG;

        if (phEnum.Value == 0)
            phEnum.Value = AllocEnum(tokens);

        MetadataEnum e = GetEnum(phEnum.Value);
        uint count = 0;
        while (count < cMax && e.Position < e.Tokens.Count)
        {
            if (!rTokens.IsNull())
                rTokens[(int)count] = e.Tokens[e.Position];
            e.Position++;
            count++;
        }

        pcTokens.TrySet(count);

        return count > 0 ? HResults.S_OK : HResults.S_FALSE;
    }

    void IMetaDataImport.CloseEnum(nint hEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (hEnum == 0)
            return;

        if (_cdacEnumHandles.TryRemove(hEnum, out _))
        {
            GCHandle handle = GCHandle.FromIntPtr(hEnum);
            handle.Free();
        }
    }

    int IMetaDataImport.CountEnum(nint hEnum, DacNullableByRef<uint> pulCount)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (hEnum == 0)
        {
            pulCount.TrySet(0);
            return HResults.S_OK;
        }

        if (_cdacEnumHandles.ContainsKey(hEnum))
        {
            MetadataEnum e = GetEnum(hEnum);
            pulCount.TrySet((uint)e.Tokens.Count);
            return HResults.S_OK;
        }

        pulCount.TrySet(0);
        return HResults.E_INVALIDARG;
    }

    int IMetaDataImport.ResetEnum(nint hEnum, uint ulPos)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (hEnum == 0)
            return HResults.S_OK;

        if (_cdacEnumHandles.ContainsKey(hEnum))
        {
            MetadataEnum e = GetEnum(hEnum);
            e.Position = (int)Math.Min(ulPos, (uint)e.Tokens.Count);
            return HResults.S_OK;
        }

        return HResults.E_INVALIDARG;
    }

    int IMetaDataImport.EnumTypeDefs(DacNullableByRef<nint> phEnum, Span<uint> rTypeDefs, uint cMax, DacNullableByRef<uint> pcTypeDefs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<uint>? tokens = null;
        try
        {
            if (!phEnum.IsNullRef && phEnum.Value != 0)
            {
                hr = FillEnum(phEnum, GetEnum(phEnum.Value).Tokens, rTypeDefs, cMax, pcTypeDefs);
            }
            else
            {
                tokens = new();
                foreach (TypeDefinitionHandle h in _reader.TypeDefinitions)
                    tokens.Add((uint)MetadataTokens.GetToken(h));
                hr = FillEnum(phEnum, tokens, rTypeDefs, cMax, pcTypeDefs);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (tokens is not null && _legacyImport is not null)
        {
            nint hEnumLocal = 0;
            List<uint> legacyTokens = new();
            Span<uint> buf = stackalloc uint[64];
            while (true)
            {
                uint count = 0;
                int hrLegacy = _legacyImport.EnumTypeDefs(new(ref hEnumLocal), buf, 64, new(ref count));
                if (hrLegacy < 0 || count == 0) break;
                for (uint i = 0; i < count; i++)
                    legacyTokens.Add(buf[(int)i]);
            }
            _legacyImport.CloseEnum(hEnumLocal);
            Debug.Assert(tokens.Count == legacyTokens.Count, $"EnumTypeDefs count mismatch: cDAC={tokens.Count}, DAC={legacyTokens.Count}");
            for (int i = 0; i < Math.Min(tokens.Count, legacyTokens.Count); i++)
                Debug.Assert(tokens[i] == legacyTokens[i], $"EnumTypeDefs token mismatch at [{i}]: cDAC=0x{tokens[i]:X}, DAC=0x{legacyTokens[i]:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumInterfaceImpls(DacNullableByRef<nint> phEnum, uint td, Span<uint> rImpls, uint cMax, DacNullableByRef<uint> pcImpls)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<uint>? tokens = null;
        try
        {
            if (!phEnum.IsNullRef && phEnum.Value != 0)
            {
                hr = FillEnum(phEnum, GetEnum(phEnum.Value).Tokens, rImpls, cMax, pcImpls);
            }
            else
            {
                TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(td));
                TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);
                tokens = new();
                foreach (InterfaceImplementationHandle h in typeDef.GetInterfaceImplementations())
                    tokens.Add((uint)MetadataTokens.GetToken(h));
                hr = FillEnum(phEnum, tokens, rImpls, cMax, pcImpls);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (tokens is not null && _legacyImport is not null)
        {
            nint hEnumLocal = 0;
            List<uint> legacyTokens = new();
            Span<uint> buf = stackalloc uint[64];
            while (true)
            {
                uint count = 0;
                int hrLegacy = _legacyImport.EnumInterfaceImpls(new(ref hEnumLocal), td, buf, 64, new(ref count));
                if (hrLegacy < 0 || count == 0) break;
                for (uint i = 0; i < count; i++)
                    legacyTokens.Add(buf[(int)i]);
            }
            _legacyImport.CloseEnum(hEnumLocal);
            Debug.Assert(tokens.Count == legacyTokens.Count, $"EnumInterfaceImpls count mismatch for 0x{td:X}: cDAC={tokens.Count}, DAC={legacyTokens.Count}");
            for (int i = 0; i < Math.Min(tokens.Count, legacyTokens.Count); i++)
                Debug.Assert(tokens[i] == legacyTokens[i], $"EnumInterfaceImpls token mismatch at [{i}] for 0x{td:X}: cDAC=0x{tokens[i]:X}, DAC=0x{legacyTokens[i]:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumTypeRefs(DacNullableByRef<nint> phEnum, Span<uint> rTypeRefs, uint cMax, DacNullableByRef<uint> pcTypeRefs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMembers(DacNullableByRef<nint> phEnum, uint cl, Span<uint> rMembers, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMethods(DacNullableByRef<nint> phEnum, uint cl, Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<uint>? tokens = null;
        try
        {
            if (!phEnum.IsNullRef && phEnum.Value != 0)
            {
                hr = FillEnum(phEnum, GetEnum(phEnum.Value).Tokens, rMethods, cMax, pcTokens);
            }
            else
            {
                TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(cl));
                TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);
                tokens = new();
                foreach (MethodDefinitionHandle h in typeDef.GetMethods())
                    tokens.Add((uint)MetadataTokens.GetToken(h));
                hr = FillEnum(phEnum, tokens, rMethods, cMax, pcTokens);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (tokens is not null && _legacyImport is not null)
        {
            nint hEnumLocal = 0;
            List<uint> legacyTokens = new();
            Span<uint> buf = stackalloc uint[64];
            while (true)
            {
                uint count = 0;
                int hrLegacy = _legacyImport.EnumMethods(new(ref hEnumLocal), cl, buf, 64, new(ref count));
                if (hrLegacy < 0 || count == 0) break;
                for (uint i = 0; i < count; i++)
                    legacyTokens.Add(buf[(int)i]);
            }
            _legacyImport.CloseEnum(hEnumLocal);
            Debug.Assert(tokens.Count == legacyTokens.Count, $"EnumMethods count mismatch for 0x{cl:X}: cDAC={tokens.Count}, DAC={legacyTokens.Count}");
            for (int i = 0; i < Math.Min(tokens.Count, legacyTokens.Count); i++)
                Debug.Assert(tokens[i] == legacyTokens[i], $"EnumMethods token mismatch at [{i}] for 0x{cl:X}: cDAC=0x{tokens[i]:X}, DAC=0x{legacyTokens[i]:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumFields(DacNullableByRef<nint> phEnum, uint cl, Span<uint> rFields, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<uint>? tokens = null;
        try
        {
            if (!phEnum.IsNullRef && phEnum.Value != 0)
            {
                hr = FillEnum(phEnum, GetEnum(phEnum.Value).Tokens, rFields, cMax, pcTokens);
            }
            else
            {
                TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(cl));
                TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);
                tokens = new();
                foreach (FieldDefinitionHandle h in typeDef.GetFields())
                    tokens.Add((uint)MetadataTokens.GetToken(h));
                hr = FillEnum(phEnum, tokens, rFields, cMax, pcTokens);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (tokens is not null && _legacyImport is not null)
        {
            nint hEnumLocal = 0;
            List<uint> legacyTokens = new();
            Span<uint> buf = stackalloc uint[64];
            while (true)
            {
                uint count = 0;
                int hrLegacy = _legacyImport.EnumFields(new(ref hEnumLocal), cl, buf, 64, new(ref count));
                if (hrLegacy < 0 || count == 0) break;
                for (uint i = 0; i < count; i++)
                    legacyTokens.Add(buf[(int)i]);
            }
            _legacyImport.CloseEnum(hEnumLocal);
            Debug.Assert(tokens.Count == legacyTokens.Count, $"EnumFields count mismatch for 0x{cl:X}: cDAC={tokens.Count}, DAC={legacyTokens.Count}");
            for (int i = 0; i < Math.Min(tokens.Count, legacyTokens.Count); i++)
                Debug.Assert(tokens[i] == legacyTokens[i], $"EnumFields token mismatch at [{i}] for 0x{cl:X}: cDAC=0x{tokens[i]:X}, DAC=0x{legacyTokens[i]:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumCustomAttributes(DacNullableByRef<nint> phEnum, uint tk, uint tkType, Span<uint> rCustomAttributes, uint cMax, DacNullableByRef<uint> pcCustomAttributes)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.EnumGenericParams(DacNullableByRef<nint> phEnum, uint tk, Span<uint> rGenericParams, uint cMax, DacNullableByRef<uint> pcGenericParams)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        List<uint>? tokens = null;
        try
        {
            if (!phEnum.IsNullRef && phEnum.Value != 0)
            {
                hr = FillEnum(phEnum, GetEnum(phEnum.Value).Tokens, rGenericParams, cMax, pcGenericParams);
            }
            else
            {
                EntityHandle owner = MetadataTokens.EntityHandle((int)tk);
                GenericParameterHandleCollection genericParams;

                if (owner.Kind == HandleKind.TypeDefinition)
                    genericParams = _reader.GetTypeDefinition((TypeDefinitionHandle)owner).GetGenericParameters();
                else if (owner.Kind == HandleKind.MethodDefinition)
                    genericParams = _reader.GetMethodDefinition((MethodDefinitionHandle)owner).GetGenericParameters();
                else
                    throw new ArgumentException(null, nameof(tk));

                tokens = new();
                foreach (GenericParameterHandle h in genericParams)
                    tokens.Add((uint)MetadataTokens.GetToken(h));
                hr = FillEnum(phEnum, tokens, rGenericParams, cMax, pcGenericParams);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (tokens is not null && _legacyImport2 is not null)
        {
            nint hEnumLocal = 0;
            List<uint> legacyTokens = new();
            Span<uint> buf = stackalloc uint[64];
            while (true)
            {
                uint count = 0;
                int hrLegacy = _legacyImport2.EnumGenericParams(new(ref hEnumLocal), tk, buf, 64, new(ref count));
                if (hrLegacy < 0 || count == 0) break;
                for (uint i = 0; i < count; i++)
                    legacyTokens.Add(buf[(int)i]);
            }
            _legacyImport2.CloseEnum(hEnumLocal);
            Debug.Assert(tokens.Count == legacyTokens.Count, $"EnumGenericParams count mismatch for 0x{tk:X}: cDAC={tokens.Count}, DAC={legacyTokens.Count}");
            for (int i = 0; i < Math.Min(tokens.Count, legacyTokens.Count); i++)
                Debug.Assert(tokens[i] == legacyTokens[i], $"EnumGenericParams token mismatch at [{i}] for 0x{tk:X}: cDAC=0x{tokens[i]:X}, DAC=0x{legacyTokens[i]:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetTypeDefProps(uint td, Span<char> szTypeDef, uint cchTypeDef, DacNullableByRef<uint> pchTypeDef, DacNullableByRef<uint> pdwTypeDefFlags, DacNullableByRef<uint> ptkExtends)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(td));
            TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);

            string fullName = GetTypeDefFullName(typeDef);
            OutputBufferHelpers.CopyStringToBuffer(szTypeDef, pchTypeDef, fullName, out bool truncated);

            pdwTypeDefFlags.TrySet((uint)typeDef.Attributes);

            if (!ptkExtends.IsNullRef)
            {
                EntityHandle baseType = typeDef.BaseType;
                ptkExtends.Value = baseType.IsNil ? 0 : (uint)MetadataTokens.GetToken(baseType);
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint flagsLocal = 0, extendsLocal = 0, pchLocal = 0;
            Span<char> szLocal = cchTypeDef <= 256 ? stackalloc char[(int)cchTypeDef] : new char[cchTypeDef];
            int hrLegacy = _legacyImport.GetTypeDefProps(td, szLocal, cchTypeDef, new(ref pchLocal), new(ref flagsLocal), new(ref extendsLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pdwTypeDefFlags.IsNullRef)
                    Debug.Assert(pdwTypeDefFlags.Value == flagsLocal, $"TypeDefFlags mismatch: cDAC=0x{pdwTypeDefFlags.Value:X}, DAC=0x{flagsLocal:X}");
                if (!ptkExtends.IsNullRef)
                    Debug.Assert(ptkExtends.Value == extendsLocal, $"Extends mismatch: cDAC=0x{ptkExtends.Value:X}, DAC=0x{extendsLocal:X}");
                if (!pchTypeDef.IsNullRef)
                    Debug.Assert(pchTypeDef.Value == pchLocal, $"Name length mismatch: cDAC={pchTypeDef.Value}, DAC={pchLocal}");
                if (!szTypeDef.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szTypeDef);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"TypeDef name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetTypeRefProps(uint tr, DacNullableByRef<uint> ptkResolutionScope, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TypeReferenceHandle refHandle = MetadataTokens.TypeReferenceHandle(GetRID(tr));
            TypeReference typeRef = _reader.GetTypeReference(refHandle);

            string fullName = GetTypeRefFullName(typeRef);
            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, fullName, out bool truncated);

            if (!ptkResolutionScope.IsNullRef)
            {
                EntityHandle resolutionScope = typeRef.ResolutionScope;
                ptkResolutionScope.Value = resolutionScope.IsNil ? 0 : (uint)MetadataTokens.GetToken(resolutionScope);
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint scopeLocal = 0, pchLocal = 0;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyImport.GetTypeRefProps(tr, new(ref scopeLocal), szLocal, cchName, new(ref pchLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!ptkResolutionScope.IsNullRef)
                    Debug.Assert(ptkResolutionScope.Value == scopeLocal, $"ResolutionScope mismatch: cDAC=0x{ptkResolutionScope.Value:X}, DAC=0x{scopeLocal:X}");
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"TypeRef name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetMethodProps(uint mb, DacNullableByRef<uint> pClass, Span<char> szMethod, uint cchMethod, DacNullableByRef<uint> pchMethod,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            MethodDefinitionHandle methodHandle = MetadataTokens.MethodDefinitionHandle(GetRID(mb));
            MethodDefinition methodDef = _reader.GetMethodDefinition(methodHandle);

            string name = _reader.GetString(methodDef.Name);
            OutputBufferHelpers.CopyStringToBuffer(szMethod, pchMethod, name, out bool truncated);

            if (!pClass.IsNullRef)
                pClass.Value = MapGlobalParentToken((uint)MetadataTokens.GetToken(methodDef.GetDeclaringType()));

            pdwAttr.TrySet((uint)methodDef.Attributes);

            if (!ppvSigBlob.IsNullRef || !pcbSigBlob.IsNullRef)
            {
                BlobHandle sigHandle = methodDef.Signature;
                BlobReader blobReader = _reader.GetBlobReader(sigHandle);
                ppvSigBlob.TrySet(GetBlobStartPointer(blobReader));
                pcbSigBlob.TrySet((uint)blobReader.Length);
            }

            pulCodeRVA.TrySet((uint)methodDef.RelativeVirtualAddress);
            pdwImplFlags.TrySet((uint)methodDef.ImplAttributes);

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint classLocal = 0, attrLocal = 0, rvaLocal = 0, implLocal = 0, pchLocal = 0, cbSigLocal = 0;
            nint sigLocal = 0;
            Span<char> szLocal = cchMethod <= 256 ? stackalloc char[(int)cchMethod] : new char[cchMethod];
            int hrLegacy = _legacyImport.GetMethodProps(mb, new(ref classLocal), szLocal, cchMethod, new(ref pchLocal),
                new(ref attrLocal), new(ref sigLocal), new(ref cbSigLocal), new(ref rvaLocal), new(ref implLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pClass.IsNullRef)
                    Debug.Assert(pClass.Value == classLocal, $"Class mismatch: cDAC=0x{pClass.Value:X}, DAC=0x{classLocal:X}");
                if (!pdwAttr.IsNullRef)
                    Debug.Assert(pdwAttr.Value == attrLocal, $"Attr mismatch: cDAC=0x{pdwAttr.Value:X}, DAC=0x{attrLocal:X}");
                if (!pchMethod.IsNullRef)
                    Debug.Assert(pchMethod.Value == pchLocal, $"Name length mismatch: cDAC={pchMethod.Value}, DAC={pchLocal}");
                if (!szMethod.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szMethod);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"Method name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!pulCodeRVA.IsNullRef)
                    Debug.Assert(pulCodeRVA.Value == rvaLocal, $"RVA mismatch: cDAC=0x{pulCodeRVA.Value:X}, DAC=0x{rvaLocal:X}");
                if (!pdwImplFlags.IsNullRef)
                    Debug.Assert(pdwImplFlags.Value == implLocal, $"ImplFlags mismatch: cDAC=0x{pdwImplFlags.Value:X}, DAC=0x{implLocal:X}");
                if (!ppvSigBlob.IsNullRef)
                    ValidateBlobsEqual(ppvSigBlob.Value, !pcbSigBlob.IsNullRef ? pcbSigBlob.Value : cbSigLocal, sigLocal, cbSigLocal, "MethodSig");
                else if (!pcbSigBlob.IsNullRef)
                    Debug.Assert(pcbSigBlob.Value == cbSigLocal, $"SigBlob length mismatch: cDAC={pcbSigBlob.Value}, DAC={cbSigLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetFieldProps(uint mb, DacNullableByRef<uint> pClass, Span<char> szField, uint cchField, DacNullableByRef<uint> pchField,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pdwCPlusTypeFlag,
        DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            FieldDefinitionHandle fieldHandle = MetadataTokens.FieldDefinitionHandle(GetRID(mb));
            FieldDefinition fieldDef = _reader.GetFieldDefinition(fieldHandle);

            string name = _reader.GetString(fieldDef.Name);
            OutputBufferHelpers.CopyStringToBuffer(szField, pchField, name, out bool truncated);

            if (!pClass.IsNullRef)
                pClass.Value = MapGlobalParentToken((uint)MetadataTokens.GetToken(fieldDef.GetDeclaringType()));

            pdwAttr.TrySet((uint)fieldDef.Attributes);

            if (!ppvSigBlob.IsNullRef || !pcbSigBlob.IsNullRef)
            {
                BlobHandle sigHandle = fieldDef.Signature;
                BlobReader blobReader = _reader.GetBlobReader(sigHandle);
                ppvSigBlob.TrySet(GetBlobStartPointer(blobReader));
                pcbSigBlob.TrySet((uint)blobReader.Length);
            }

            pdwCPlusTypeFlag.TrySet((uint)CorElementType.Void);
            ppValue.TrySet(0);
            pcchValue.TrySet(0);

            ConstantHandle constHandle = fieldDef.GetDefaultValue();
            if (!constHandle.IsNil && (!pdwCPlusTypeFlag.IsNullRef || !ppValue.IsNullRef))
            {
                Constant constant = _reader.GetConstant(constHandle);
                pdwCPlusTypeFlag.TrySet((uint)constant.TypeCode);
                if (!ppValue.IsNullRef || !pcchValue.IsNullRef)
                {
                    BlobReader valueReader = _reader.GetBlobReader(constant.Value);
                    ppValue.TrySet(GetBlobStartPointer(valueReader));
                    pcchValue.TrySet((uint)constant.TypeCode == (uint)CorElementType.String ? (uint)valueReader.Length / sizeof(char) : (uint)valueReader.Length);
                }
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint classLocal = 0, attrLocal = 0, pchLocal = 0, cbSigLocal = 0, cpTypeLocal = 0, cchValueLocal = 0;
            nint sigLocal = 0;
            nint valueLocal = 0;
            Span<char> szLocal = cchField <= 256 ? stackalloc char[(int)cchField] : new char[cchField];
            int hrLegacy = _legacyImport.GetFieldProps(mb, new(ref classLocal), szLocal, cchField, new(ref pchLocal),
                new(ref attrLocal), new(ref sigLocal), new(ref cbSigLocal),
                new(ref cpTypeLocal), new(ref valueLocal), new(ref cchValueLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pClass.IsNullRef)
                    Debug.Assert(pClass.Value == classLocal, $"Class mismatch: cDAC=0x{pClass.Value:X}, DAC=0x{classLocal:X}");
                if (!pdwAttr.IsNullRef)
                    Debug.Assert(pdwAttr.Value == attrLocal, $"Attr mismatch: cDAC=0x{pdwAttr.Value:X}, DAC=0x{attrLocal:X}");
                if (!pchField.IsNullRef)
                    Debug.Assert(pchField.Value == pchLocal, $"Name length mismatch: cDAC={pchField.Value}, DAC={pchLocal}");
                if (!szField.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szField);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"Field name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!pdwCPlusTypeFlag.IsNullRef)
                    Debug.Assert(pdwCPlusTypeFlag.Value == cpTypeLocal, $"CPlusTypeFlag mismatch: cDAC=0x{pdwCPlusTypeFlag.Value:X}, DAC=0x{cpTypeLocal:X}");
                if (!ppvSigBlob.IsNullRef)
                    ValidateBlobsEqual(ppvSigBlob.Value, !pcbSigBlob.IsNullRef ? pcbSigBlob.Value : cbSigLocal, sigLocal, cbSigLocal, "FieldSig");
                else if (!pcbSigBlob.IsNullRef)
                    Debug.Assert(pcbSigBlob.Value == cbSigLocal, $"SigBlob length mismatch: cDAC={pcbSigBlob.Value}, DAC={cbSigLocal}");
                if (!ppValue.IsNullRef)
                    ValidateBlobsEqual(ppValue.Value, !pcchValue.IsNullRef ? pcchValue.Value : cchValueLocal, valueLocal, cchValueLocal, "FieldConstant");
                else if (!pcchValue.IsNullRef)
                    Debug.Assert(pcchValue.Value == cchValueLocal, $"Constant length mismatch: cDAC={pcchValue.Value}, DAC={cchValueLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetMemberProps(uint mb, DacNullableByRef<uint> pClass, Span<char> szMember, uint cchMember, DacNullableByRef<uint> pchMember,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags,
        DacNullableByRef<uint> pdwCPlusTypeFlag, DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        uint tableIndex = mb >> 24;
        if (tableIndex == 0x06) // MethodDef
        {
            int hr = ((IMetaDataImport)this).GetMethodProps(mb, pClass, szMember, cchMember, pchMember, pdwAttr, ppvSigBlob, pcbSigBlob, pulCodeRVA, pdwImplFlags);
            pdwCPlusTypeFlag.TrySet(0);
            ppValue.TrySet(0);
            pcchValue.TrySet(0);
            return hr;
        }

        if (tableIndex == 0x04) // FieldDef
        {
            int hr = ((IMetaDataImport)this).GetFieldProps(mb, pClass, szMember, cchMember, pchMember, pdwAttr, ppvSigBlob, pcbSigBlob, pdwCPlusTypeFlag, ppValue, pcchValue);
            pulCodeRVA.TrySet(0);
            pdwImplFlags.TrySet(0);
            return hr;
        }

        return HResults.E_INVALIDARG;
    }

    int IMetaDataImport.GetInterfaceImplProps(uint iiImpl, DacNullableByRef<uint> pClass, DacNullableByRef<uint> ptkIface)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            InterfaceImplementationHandle implHandle = MetadataTokens.InterfaceImplementationHandle(GetRID(iiImpl));
            InterfaceImplementation impl = _reader.GetInterfaceImplementation(implHandle);

            if (!pClass.IsNullRef)
            {
                _interfaceImplToTypeDef ??= BuildInterfaceImplLookup();
                pClass.Value = _interfaceImplToTypeDef.TryGetValue(GetRID(iiImpl), out uint ownerToken)
                    ? ownerToken : 0;
            }

            if (!ptkIface.IsNullRef)
                ptkIface.Value = (uint)MetadataTokens.GetToken(impl.Interface);

            hr = HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint classLocal = 0, ifaceLocal = 0;
            int hrLegacy = _legacyImport.GetInterfaceImplProps(iiImpl, new(ref classLocal), new(ref ifaceLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pClass.IsNullRef)
                    Debug.Assert(pClass.Value == classLocal, $"Class mismatch: cDAC=0x{pClass.Value:X}, DAC=0x{classLocal:X}");
                if (!ptkIface.IsNullRef)
                    Debug.Assert(ptkIface.Value == ifaceLocal, $"Interface mismatch: cDAC=0x{ptkIface.Value:X}, DAC=0x{ifaceLocal:X}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetNestedClassProps(uint tdNestedClass, DacNullableByRef<uint> ptdEnclosingClass)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(tdNestedClass));
            TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);
            TypeDefinitionHandle declaringType = typeDef.GetDeclaringType();

            if (!ptdEnclosingClass.IsNullRef)
                ptdEnclosingClass.Value = declaringType.IsNil ? 0 : (uint)MetadataTokens.GetToken(declaringType);

            hr = declaringType.IsNil ? CldbHResults.CLDB_E_RECORD_NOTFOUND : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint enclosingLocal = 0;
            int hrLegacy = _legacyImport.GetNestedClassProps(tdNestedClass, new(ref enclosingLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0 && !ptdEnclosingClass.IsNullRef)
                Debug.Assert(ptdEnclosingClass.Value == enclosingLocal, $"Enclosing class mismatch: cDAC=0x{ptdEnclosingClass.Value:X}, DAC=0x{enclosingLocal:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport2.GetGenericParamProps(uint gp, DacNullableByRef<uint> pulParamSeq, DacNullableByRef<uint> pdwParamFlags, DacNullableByRef<uint> ptOwner,
        DacNullableByRef<uint> reserved, Span<char> wzname, uint cchName, DacNullableByRef<uint> pchName)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            GenericParameterHandle gpHandle = MetadataTokens.GenericParameterHandle(GetRID(gp));
            GenericParameter genericParam = _reader.GetGenericParameter(gpHandle);

            pulParamSeq.TrySet((uint)genericParam.Index);
            pdwParamFlags.TrySet((uint)genericParam.Attributes);
            if (!ptOwner.IsNullRef)
                ptOwner.Value = (uint)MetadataTokens.GetToken(genericParam.Parent);
            reserved.TrySet(0);

            string name = _reader.GetString(genericParam.Name);
            OutputBufferHelpers.CopyStringToBuffer(wzname, pchName, name, out bool truncated);

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport2 is not null)
        {
            uint seqLocal = 0, flagsLocal = 0, ownerLocal = 0, pchLocal = 0;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyImport2.GetGenericParamProps(gp, new(ref seqLocal), new(ref flagsLocal), new(ref ownerLocal), default, szLocal, cchName, new(ref pchLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pulParamSeq.IsNullRef)
                    Debug.Assert(pulParamSeq.Value == seqLocal, $"ParamSeq mismatch: cDAC={pulParamSeq.Value}, DAC={seqLocal}");
                if (!pdwParamFlags.IsNullRef)
                    Debug.Assert(pdwParamFlags.Value == flagsLocal, $"ParamFlags mismatch: cDAC=0x{pdwParamFlags.Value:X}, DAC=0x{flagsLocal:X}");
                if (!ptOwner.IsNullRef)
                    Debug.Assert(ptOwner.Value == ownerLocal, $"Owner mismatch: cDAC=0x{ptOwner.Value:X}, DAC=0x{ownerLocal:X}");
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!wzname.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(wzname);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"GenericParam name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetRVA(uint tk, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            uint tableIndex = tk >> 24;
            if (tableIndex == 0x06) // MethodDef
            {
                MethodDefinitionHandle methodHandle = MetadataTokens.MethodDefinitionHandle(GetRID(tk));
                MethodDefinition methodDef = _reader.GetMethodDefinition(methodHandle);
                pulCodeRVA.TrySet((uint)methodDef.RelativeVirtualAddress);
                pdwImplFlags.TrySet((uint)methodDef.ImplAttributes);
            }
            else if (tableIndex == 0x04) // FieldDef
            {
                FieldDefinitionHandle fieldHandle = MetadataTokens.FieldDefinitionHandle(GetRID(tk));
                FieldDefinition fieldDef = _reader.GetFieldDefinition(fieldHandle);
                pulCodeRVA.TrySet((uint)fieldDef.GetRelativeVirtualAddress());
                pdwImplFlags.TrySet(0);
            }
            else
            {
                hr = HResults.E_INVALIDARG;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint rvaLocal = 0, implLocal = 0;
            int hrLegacy = _legacyImport.GetRVA(tk, new(ref rvaLocal), new(ref implLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pulCodeRVA.IsNullRef)
                    Debug.Assert(pulCodeRVA.Value == rvaLocal, $"RVA mismatch: cDAC=0x{pulCodeRVA.Value:X}, DAC=0x{rvaLocal:X}");
                if (!pdwImplFlags.IsNullRef)
                    Debug.Assert(pdwImplFlags.Value == implLocal, $"ImplFlags mismatch: cDAC=0x{pdwImplFlags.Value:X}, DAC=0x{implLocal:X}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetSigFromToken(uint mdSig, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pcbSig)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            StandaloneSignatureHandle sigHandle = MetadataTokens.StandaloneSignatureHandle(GetRID(mdSig));
            StandaloneSignature sig = _reader.GetStandaloneSignature(sigHandle);
            BlobReader blobReader = _reader.GetBlobReader(sig.Signature);

            ppvSig.TrySet(GetBlobStartPointer(blobReader));
            pcbSig.TrySet((uint)blobReader.Length);

            hr = HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint cbLocal = 0;
            nint sigLocal = 0;
            int hrLegacy = _legacyImport.GetSigFromToken(mdSig, new(ref sigLocal), new(ref cbLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!ppvSig.IsNullRef)
                    ValidateBlobsEqual(ppvSig.Value, !pcbSig.IsNullRef ? pcbSig.Value : cbLocal, sigLocal, cbLocal, "StandaloneSig");
                else if (!pcbSig.IsNullRef)
                    Debug.Assert(pcbSig.Value == cbLocal, $"Sig length mismatch: cDAC={pcbSig.Value}, DAC={cbLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetCustomAttributeByName(uint tkObj, string? szName, DacNullableByRef<nint> ppData, DacNullableByRef<uint> pcbData)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ppData.TrySet(0);
            pcbData.TrySet(0);

            string targetName = szName ?? string.Empty;
            EntityHandle parent = MetadataTokens.EntityHandle((int)tkObj);
            bool found = false;

            foreach (CustomAttributeHandle caHandle in _reader.GetCustomAttributes(parent))
            {
                CustomAttribute ca = _reader.GetCustomAttribute(caHandle);
                string attrTypeName = GetCustomAttributeTypeName(ca.Constructor);
                if (string.Equals(attrTypeName, targetName, StringComparison.Ordinal))
                {
                    BlobReader blobReader = _reader.GetBlobReader(ca.Value);
                    ppData.TrySet(GetBlobStartPointer(blobReader));
                    pcbData.TrySet((uint)blobReader.Length);
                    found = true;
                    break;
                }
            }

            if (!found)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint cbLocal = 0;
            nint dataLocal = 0;
            int hrLegacy = _legacyImport.GetCustomAttributeByName(tkObj, szName, new(ref dataLocal), new(ref cbLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!ppData.IsNullRef)
                    ValidateBlobsEqual(ppData.Value, !pcbData.IsNullRef ? pcbData.Value : cbLocal, dataLocal, cbLocal, "CustomAttribute");
                else if (!pcbData.IsNullRef)
                    Debug.Assert(pcbData.Value == cbLocal, $"CustomAttribute length mismatch: cDAC={pcbData.Value}, DAC={cbLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.IsValidToken(uint tk)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int rid = GetRID(tk);
        int tokenType = (int)(tk >> 24);

        if (rid == 0)
            return 0; // FALSE

        const int UserStringTokenType = 0x70;
        if (tokenType == UserStringTokenType)
        {
            int heapSize = _reader.GetHeapSize(HeapIndex.UserString);
            return rid < heapSize ? 1 : 0;
        }

        if (tokenType < 0 || tokenType > (int)TableIndex.CustomDebugInformation)
            return 0; // FALSE

        int rowCount = _reader.GetTableRowCount((TableIndex)tokenType);
        return rid <= rowCount ? 1 : 0; // TRUE or FALSE
    }

    private string GetCustomAttributeTypeName(EntityHandle constructor)
    {
        if (constructor.Kind == HandleKind.MethodDefinition)
        {
            MethodDefinition method = _reader.GetMethodDefinition((MethodDefinitionHandle)constructor);
            TypeDefinition typeDef = _reader.GetTypeDefinition(method.GetDeclaringType());
            return GetTypeDefFullName(typeDef);
        }
        if (constructor.Kind == HandleKind.MemberReference)
        {
            MemberReference memberRef = _reader.GetMemberReference((MemberReferenceHandle)constructor);
            EntityHandle parent = memberRef.Parent;
            if (parent.Kind == HandleKind.TypeReference)
            {
                TypeReference typeRef = _reader.GetTypeReference((TypeReferenceHandle)parent);
                return GetTypeRefFullName(typeRef);
            }
            if (parent.Kind == HandleKind.TypeDefinition)
            {
                TypeDefinition typeDef = _reader.GetTypeDefinition((TypeDefinitionHandle)parent);
                return GetTypeDefFullName(typeDef);
            }
        }
        return string.Empty;
    }

    int IMetaDataImport.FindTypeDefByName(string? szTypeDef, uint tkEnclosingClass, DacNullableByRef<uint> ptd)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ptd.TrySet(0);

            string targetName = szTypeDef ?? string.Empty;

            bool found = false;
            foreach (TypeDefinitionHandle tdh in _reader.TypeDefinitions)
            {
                TypeDefinition typeDef = _reader.GetTypeDefinition(tdh);
                string fullName = GetTypeDefFullName(typeDef);

                if (!string.Equals(fullName, targetName, StringComparison.Ordinal))
                    continue;

                if (tkEnclosingClass != 0)
                {
                    TypeDefinitionHandle declaringType = typeDef.GetDeclaringType();
                    if (declaringType.IsNil || (uint)MetadataTokens.GetToken(declaringType) != tkEnclosingClass)
                        continue;
                }

                ptd.TrySet((uint)MetadataTokens.GetToken(tdh));

                found = true;
                break;
            }

            if (!found)
                hr = CldbHResults.CLDB_E_RECORD_NOTFOUND;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint tdLocal = 0;
            int hrLegacy = _legacyImport.FindTypeDefByName(szTypeDef, tkEnclosingClass, new(ref tdLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0 && !ptd.IsNullRef)
                Debug.Assert(ptd.Value == tdLocal, $"TypeDef mismatch: cDAC=0x{ptd.Value:X}, DAC=0x{tdLocal:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetScopeProps(Span<char> szName, uint cchName, DacNullableByRef<uint> pchName, DacNullableByRef<Guid> pmvid)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetModuleFromScope(DacNullableByRef<uint> pmd)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.ResolveTypeRef(uint tr, DacNullableByRef<Guid> riid, DacNullableByRef<nint> ppIScope, DacNullableByRef<uint> ptd)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMembersWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, Span<uint> rMembers, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMethodsWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumFieldsWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, Span<uint> rFields, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumParams(DacNullableByRef<nint> phEnum, uint mb, Span<uint> rParams, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMemberRefs(DacNullableByRef<nint> phEnum, uint tkParent, Span<uint> rMemberRefs, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMethodImpls(DacNullableByRef<nint> phEnum, uint td, Span<uint> rMethodBody, Span<uint> rMethodDecl, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumPermissionSets(DacNullableByRef<nint> phEnum, uint tk, uint dwActions, Span<uint> rPermission, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.FindMember(uint td, string? szName, ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.FindMethod(uint td, string? szName, ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.FindField(uint td, string? szName, ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.FindMemberRef(uint td, string? szName, ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmr)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetMemberRefProps(uint mr, DacNullableByRef<uint> ptk, Span<char> szMember, uint cchMember, DacNullableByRef<uint> pchMember,
        DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pbSig)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            MemberReferenceHandle refHandle = MetadataTokens.MemberReferenceHandle(GetRID(mr));
            MemberReference memberRef = _reader.GetMemberReference(refHandle);

            string name = _reader.GetString(memberRef.Name);
            OutputBufferHelpers.CopyStringToBuffer(szMember, pchMember, name, out bool truncated);

            if (!ptk.IsNullRef)
                ptk.Value = MapGlobalParentToken((uint)MetadataTokens.GetToken(memberRef.Parent));

            if (!ppvSigBlob.IsNullRef || !pbSig.IsNullRef)
            {
                BlobReader blobReader = _reader.GetBlobReader(memberRef.Signature);
                ppvSigBlob.TrySet(GetBlobStartPointer(blobReader));
                pbSig.TrySet((uint)blobReader.Length);
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint tkLocal = 0, pchLocal = 0, cbSigLocal = 0;
            nint sigLocal = 0;
            Span<char> szLocal = cchMember <= 256 ? stackalloc char[(int)cchMember] : new char[cchMember];
            int hrLegacy = _legacyImport.GetMemberRefProps(mr, new(ref tkLocal), szLocal, cchMember, new(ref pchLocal), new(ref sigLocal), new(ref cbSigLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!ptk.IsNullRef)
                    Debug.Assert(ptk.Value == tkLocal, $"Parent mismatch: cDAC=0x{ptk.Value:X}, DAC=0x{tkLocal:X}");
                if (!pchMember.IsNullRef)
                    Debug.Assert(pchMember.Value == pchLocal, $"Name length mismatch: cDAC={pchMember.Value}, DAC={pchLocal}");
                if (!szMember.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szMember);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"MemberRef name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!ppvSigBlob.IsNullRef)
                    ValidateBlobsEqual(ppvSigBlob.Value, !pbSig.IsNullRef ? pbSig.Value : cbSigLocal, sigLocal, cbSigLocal, "MemberRefSig");
                else if (!pbSig.IsNullRef)
                    Debug.Assert(pbSig.Value == cbSigLocal, $"SigBlob length mismatch: cDAC={pbSig.Value}, DAC={cbSigLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumProperties(DacNullableByRef<nint> phEnum, uint td, Span<uint> rProperties, uint cMax, DacNullableByRef<uint> pcProperties)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumEvents(DacNullableByRef<nint> phEnum, uint td, Span<uint> rEvents, uint cMax, DacNullableByRef<uint> pcEvents)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetEventProps(uint ev, DacNullableByRef<uint> pClass, Span<char> szEvent, uint cchEvent, DacNullableByRef<uint> pchEvent,
        DacNullableByRef<uint> pdwEventFlags, DacNullableByRef<uint> ptkEventType, DacNullableByRef<uint> pmdAddOn, DacNullableByRef<uint> pmdRemoveOn, DacNullableByRef<uint> pmdFire,
        Span<uint> rmdOtherMethod, uint cMax, DacNullableByRef<uint> pcOtherMethod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumMethodSemantics(DacNullableByRef<nint> phEnum, uint mb, Span<uint> rEventProp, uint cMax, DacNullableByRef<uint> pcEventProp)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetMethodSemantics(uint mb, uint tkEventProp, DacNullableByRef<uint> pdwSemanticsFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetClassLayout(uint td, DacNullableByRef<uint> pdwPackSize, Span<COR_FIELD_OFFSET> rFieldOffset, uint cMax, DacNullableByRef<uint> pcFieldOffset, DacNullableByRef<uint> pulClassSize)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TypeDefinitionHandle typeHandle = MetadataTokens.TypeDefinitionHandle(GetRID(td));
            TypeDefinition typeDef = _reader.GetTypeDefinition(typeHandle);
            TypeLayout layout = typeDef.GetLayout();

            if (layout.IsDefault)
            {
                hr = CldbHResults.CLDB_E_RECORD_NOTFOUND;
            }
            else
            {
                pdwPackSize.TrySet((uint)layout.PackingSize);
                pulClassSize.TrySet((uint)layout.Size);

                if (!rFieldOffset.IsNull() || !pcFieldOffset.IsNullRef)
                {
                    uint count = 0;
                    foreach (FieldDefinitionHandle fh in typeDef.GetFields())
                    {
                        if (!rFieldOffset.IsNull() && count < cMax)
                        {
                            int offset = _reader.GetFieldDefinition(fh).GetOffset();
                            rFieldOffset[(int)count] = new COR_FIELD_OFFSET
                            {
                                ridOfField = (uint)MetadataTokens.GetToken(fh),
                                ulOffset = offset >= 0 ? (uint)offset : 0xFFFFFFFF,
                            };
                        }
                        count++;
                    }
                    pcFieldOffset.TrySet(count);
                }

                hr = HResults.S_OK;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint packLocal = 0, sizeLocal = 0, fieldCountLocal = 0;
            int hrLegacy = _legacyImport.GetClassLayout(td, new(ref packLocal), default, 0, new(ref fieldCountLocal), new(ref sizeLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pdwPackSize.IsNullRef)
                    Debug.Assert(pdwPackSize.Value == packLocal, $"PackSize mismatch: cDAC={pdwPackSize.Value}, DAC={packLocal}");
                if (!pulClassSize.IsNullRef)
                    Debug.Assert(pulClassSize.Value == sizeLocal, $"ClassSize mismatch: cDAC={pulClassSize.Value}, DAC={sizeLocal}");
                if (!pcFieldOffset.IsNullRef)
                    Debug.Assert(pcFieldOffset.Value == fieldCountLocal, $"FieldOffset count mismatch: cDAC={pcFieldOffset.Value}, DAC={fieldCountLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetFieldMarshal(uint tk, DacNullableByRef<nint> ppvNativeType, DacNullableByRef<uint> pcbNativeType)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetPermissionSetProps(uint pm, DacNullableByRef<uint> pdwAction, DacNullableByRef<nint> ppvPermission, DacNullableByRef<uint> pcbPermission)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetModuleRefProps(uint mur, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ModuleReferenceHandle modRefHandle = MetadataTokens.ModuleReferenceHandle(GetRID(mur));
            ModuleReference modRef = _reader.GetModuleReference(modRefHandle);

            string name = _reader.GetString(modRef.Name);
            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, name, out bool truncated);

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint pchLocal = 0;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyImport.GetModuleRefProps(mur, szLocal, cchName, new(ref pchLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"ModuleRef name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.EnumModuleRefs(DacNullableByRef<nint> phEnum, Span<uint> rModuleRefs, uint cmax, DacNullableByRef<uint> pcModuleRefs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetTypeSpecFromToken(uint typespec, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pcbSig)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            TypeSpecificationHandle tsHandle = MetadataTokens.TypeSpecificationHandle(GetRID(typespec));
            TypeSpecification typeSpec = _reader.GetTypeSpecification(tsHandle);
            BlobReader blobReader = _reader.GetBlobReader(typeSpec.Signature);

            ppvSig.TrySet(GetBlobStartPointer(blobReader));
            pcbSig.TrySet((uint)blobReader.Length);

            hr = HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint cbLocal = 0;
            nint sigLocal = 0;
            int hrLegacy = _legacyImport.GetTypeSpecFromToken(typespec, new(ref sigLocal), new(ref cbLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!ppvSig.IsNullRef)
                    ValidateBlobsEqual(ppvSig.Value, !pcbSig.IsNullRef ? pcbSig.Value : cbLocal, sigLocal, cbLocal, "TypeSpec");
                else if (!pcbSig.IsNullRef)
                    Debug.Assert(pcbSig.Value == cbLocal, $"Sig length mismatch: cDAC={pcbSig.Value}, DAC={cbLocal}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetNameFromToken(uint tk, DacNullableByRef<nint> pszUtf8NamePtr)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumUnresolvedMethods(DacNullableByRef<nint> phEnum, Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetUserString(uint stk, Span<char> szString, uint cchString, DacNullableByRef<uint> pchString)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            // Read the user string from raw #US heap bytes to match native behavior exactly.
            // Native does: GetUserString -> check size is odd -> TruncateBySize(1) -> GetSize()/sizeof(WCHAR).
            // Using raw bytes avoids potential discrepancies with MetadataReader.GetUserString().
            int heapMetadataOffset = _reader.GetHeapMetadataOffset(HeapIndex.UserString);
            int heapSize = _reader.GetHeapSize(HeapIndex.UserString);
            int handleOffset = GetRID(stk);

            int remaining = heapSize - handleOffset;
            if (remaining <= 0)
                throw Marshal.GetExceptionForHR(CldbHResults.CLDB_E_FILE_CORRUPT)!;

            unsafe
            {
                byte* heapBase = _reader.MetadataPointer + heapMetadataOffset;
                BlobReader blobReader = new BlobReader(heapBase + handleOffset, remaining);
                int blobSize = blobReader.ReadCompressedInteger();

                // Validate blob fits within the remaining heap to prevent out-of-bounds reads.
                if (blobSize > blobReader.RemainingBytes)
                    throw Marshal.GetExceptionForHR(CldbHResults.CLDB_E_FILE_CORRUPT)!;

                // Native rejects even-sized blobs (missing terminal byte) as corrupt.
                if ((blobSize % sizeof(char)) == 0)
                    throw Marshal.GetExceptionForHR(CldbHResults.CLDB_E_FILE_CORRUPT)!;

                int charCount = (blobSize - 1) / sizeof(char);

                pchString.TrySet((uint)charCount);

                if (!szString.IsEmpty)
                {
                    char* dataPtr = (char*)blobReader.CurrentPointer;
                    int copyChars = Math.Min(charCount, szString.Length);
                    new ReadOnlySpan<char>(dataPtr, copyChars).CopyTo(szString);

                    if (charCount > szString.Length)
                    {
                        szString[^1] = '\0';
                        hr = CldbHResults.CLDB_S_TRUNCATION;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint pchLocal = 0;
            Span<char> szLocal = cchString <= 256 ? stackalloc char[(int)cchString] : new char[cchString];
            int hrLegacy = _legacyImport.GetUserString(stk, szLocal, cchString, new(ref pchLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pchString.IsNullRef)
                    Debug.Assert(pchString.Value == pchLocal, $"String length mismatch: cDAC={pchString.Value}, DAC={pchLocal}");
                if (!szString.IsEmpty)
                {
                    // GetUserString does not null-terminate its output buffer (matching native behavior),
                    // so we must use length-bounded string construction.
                    int compareLen = Math.Min((int)pchLocal, szString.Length);
                    string cdacStr = new string(szString.Slice(0, compareLen));
                    string dacStr = new string(szLocal.Slice(0, compareLen));
                    Debug.Assert(cdacStr == dacStr, $"UserString content mismatch: cDAC='{cdacStr}', DAC='{dacStr}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetPinvokeMap(uint tk, DacNullableByRef<uint> pdwMappingFlags, Span<char> szImportName, uint cchImportName,
        DacNullableByRef<uint> pchImportName, DacNullableByRef<uint> pmrImportDLL)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumSignatures(DacNullableByRef<nint> phEnum, Span<uint> rSignatures, uint cmax, DacNullableByRef<uint> pcSignatures)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumTypeSpecs(DacNullableByRef<nint> phEnum, Span<uint> rTypeSpecs, uint cmax, DacNullableByRef<uint> pcTypeSpecs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.EnumUserStrings(DacNullableByRef<nint> phEnum, Span<uint> rStrings, uint cmax, DacNullableByRef<uint> pcStrings)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetParamForMethodIndex(uint md, uint ulParamSeq, DacNullableByRef<uint> ppd)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ppd.TrySet(0);

            MethodDefinitionHandle methodHandle = MetadataTokens.MethodDefinitionHandle(GetRID(md));
            MethodDefinition methodDef = _reader.GetMethodDefinition(methodHandle);

            bool found = false;
            foreach (ParameterHandle ph in methodDef.GetParameters())
            {
                Parameter param = _reader.GetParameter(ph);
                if (param.SequenceNumber == (int)ulParamSeq)
                {
                    ppd.TrySet((uint)MetadataTokens.GetToken(ph));
                    found = true;
                    break;
                }
            }

            if (!found)
                hr = CldbHResults.CLDB_E_RECORD_NOTFOUND;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint pdLocal = 0;
            int hrLegacy = _legacyImport.GetParamForMethodIndex(md, ulParamSeq, new(ref pdLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0 && !ppd.IsNullRef)
                Debug.Assert(ppd.Value == pdLocal, $"Param token mismatch: cDAC=0x{ppd.Value:X}, DAC=0x{pdLocal:X}");
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetCustomAttributeProps(uint cv, DacNullableByRef<uint> ptkObj, DacNullableByRef<uint> ptkType, DacNullableByRef<nint> ppBlob, DacNullableByRef<uint> pcbSize)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.FindTypeRef(uint tkResolutionScope, string? szName, DacNullableByRef<uint> ptr)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetPropertyProps(uint prop, DacNullableByRef<uint> pClass, Span<char> szProperty, uint cchProperty, DacNullableByRef<uint> pchProperty,
        DacNullableByRef<uint> pdwPropFlags, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pbSig, DacNullableByRef<uint> pdwCPlusTypeFlag,
        DacNullableByRef<nint> ppDefaultValue, DacNullableByRef<uint> pcchDefaultValue, DacNullableByRef<uint> pmdSetter, DacNullableByRef<uint> pmdGetter,
        Span<uint> rmdOtherMethod, uint cMax, DacNullableByRef<uint> pcOtherMethod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.GetParamProps(uint tk, DacNullableByRef<uint> pmd, DacNullableByRef<uint> pulSequence, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<uint> pdwCPlusTypeFlag, DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ParameterHandle paramHandle = MetadataTokens.ParameterHandle(GetRID(tk));
            Parameter param = _reader.GetParameter(paramHandle);

            string name = _reader.GetString(param.Name);
            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, name, out bool truncated);

            if (!pmd.IsNullRef)
            {
                _paramToMethod ??= BuildParamToMethodLookup();
                pmd.Value = _paramToMethod.TryGetValue(MetadataTokens.GetRowNumber(paramHandle), out uint methodToken) ? methodToken : 0;
            }

            pulSequence.TrySet((uint)param.SequenceNumber);
            pdwAttr.TrySet((uint)param.Attributes);

            pdwCPlusTypeFlag.TrySet((uint)CorElementType.Void);
            ppValue.TrySet(0);
            pcchValue.TrySet(0);

            ConstantHandle constHandle = param.GetDefaultValue();
            if (!constHandle.IsNil && (!pdwCPlusTypeFlag.IsNullRef || !ppValue.IsNullRef))
            {
                Constant constant = _reader.GetConstant(constHandle);
                pdwCPlusTypeFlag.TrySet((uint)constant.TypeCode);
                if (!ppValue.IsNullRef || !pcchValue.IsNullRef)
                {
                    BlobReader valueReader = _reader.GetBlobReader(constant.Value);
                    ppValue.TrySet(GetBlobStartPointer(valueReader));
                    pcchValue.TrySet((uint)constant.TypeCode == (uint)CorElementType.String ? (uint)valueReader.Length / sizeof(char) : (uint)valueReader.Length);
                }
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImport is not null)
        {
            uint mdLocal = 0, seqLocal = 0, attrLocal = 0, pchLocal = 0;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyImport.GetParamProps(tk, new(ref mdLocal), new(ref seqLocal), szLocal, cchName, new(ref pchLocal), new(ref attrLocal), default, default, default);
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pmd.IsNullRef)
                    Debug.Assert(pmd.Value == mdLocal, $"Method mismatch: cDAC=0x{pmd.Value:X}, DAC=0x{mdLocal:X}");
                if (!pulSequence.IsNullRef)
                    Debug.Assert(pulSequence.Value == seqLocal, $"Sequence mismatch: cDAC={pulSequence.Value}, DAC={seqLocal}");
                if (!pdwAttr.IsNullRef)
                    Debug.Assert(pdwAttr.Value == attrLocal, $"Attr mismatch: cDAC=0x{pdwAttr.Value:X}, DAC=0x{attrLocal:X}");
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"Param name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataImport.GetNativeCallConvFromSig(ReadOnlySpan<byte> pvSig, uint cbSig, DacNullableByRef<uint> pCallConv)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport.IsGlobal(uint pd, DacNullableByRef<int> pbGlobal)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    // IMetaDataImport2 methods
    int IMetaDataImport2.GetMethodSpecProps(uint mi, DacNullableByRef<uint> tkParent, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.EnumGenericParamConstraints(DacNullableByRef<nint> phEnum, uint tk, Span<uint> rGenericParamConstraints, uint cMax, DacNullableByRef<uint> pcGenericParamConstraints)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.GetGenericParamConstraintProps(uint gpc, DacNullableByRef<uint> ptGenericParam, DacNullableByRef<uint> ptkConstraintType)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.GetPEKind(DacNullableByRef<uint> pdwPEKind, DacNullableByRef<uint> pdwMachine)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.GetVersionString(Span<char> pwzBuf, uint ccBufSize, DacNullableByRef<uint> pccBufSize)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataImport2.EnumMethodSpecs(DacNullableByRef<nint> phEnum, uint tk, Span<uint> rMethodSpecs, uint cMax, DacNullableByRef<uint> pcMethodSpecs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    // =============================================
    // IMetaDataAssemblyImport
    // =============================================

    int IMetaDataAssemblyImport.GetAssemblyProps(uint mda, DacNullableByRef<nint> ppbPublicKey, DacNullableByRef<uint> pcbPublicKey,
        DacNullableByRef<uint> pulHashAlgId, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<ASSEMBLYMETADATA> pMetaData, DacNullableByRef<uint> pdwAssemblyFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            // Validate that the token is the assembly definition token
            if (mda != 0x20000001)
                throw Marshal.GetExceptionForHR(CldbHResults.CLDB_E_RECORD_NOTFOUND)!;

            AssemblyDefinition assemblyDef = _reader.GetAssemblyDefinition();
            string name = _reader.GetString(assemblyDef.Name);

            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, name, out bool truncated);

            if (!assemblyDef.PublicKey.IsNil)
            {
                BlobReader publicKeyReader = _reader.GetBlobReader(assemblyDef.PublicKey);
                ppbPublicKey.TrySet(GetBlobCurrentPointer(publicKeyReader));
                pcbPublicKey.TrySet((uint)publicKeyReader.Length);
            }
            else
            {
                ppbPublicKey.TrySet(0);
                pcbPublicKey.TrySet(0);
            }
            pulHashAlgId.TrySet((uint)assemblyDef.HashAlgorithm);

            if (!pMetaData.IsNullRef)
            {
                ref ASSEMBLYMETADATA metaData = ref pMetaData.Value;
                System.Version version = assemblyDef.Version;
                metaData.usMajorVersion = (ushort)version.Major;
                metaData.usMinorVersion = (ushort)version.Minor;
                metaData.usBuildNumber = (ushort)version.Build;
                metaData.usRevisionNumber = (ushort)version.Revision;

                string culture = _reader.GetString(assemblyDef.Culture);
                CopyLocaleToMetadata(ref metaData, culture, out bool localTruncated);
                truncated |= localTruncated;
                metaData.cbLocale = (uint)(culture.Length + 1);
                metaData.ulProcessor = 0;
                metaData.ulOS = 0;
            }

            if (!pdwAssemblyFlags.IsNullRef)
            {
                uint flags = (uint)assemblyDef.Flags;
                // Native RegMeta ORs afPublicKey (0x0001) into flags when public key blob is non-empty
                if (!assemblyDef.PublicKey.IsNil && _reader.GetBlobReader(assemblyDef.PublicKey).Length > 0)
                    flags |= 0x0001;
                pdwAssemblyFlags.Value = flags;
            }

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyAssemblyImport is not null)
        {
            uint pchLocal = 0, hashAlgLocal = 0, flagsLocal = 0, cbPublicKeyLocal = 0;
            nint publicKeyLocal = 0;
            ASSEMBLYMETADATA metaLocal = default;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyAssemblyImport.GetAssemblyProps(mda, new(ref publicKeyLocal), new(ref cbPublicKeyLocal),
                new(ref hashAlgLocal), szLocal, cchName, new(ref pchLocal), new(ref metaLocal), new(ref flagsLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"Assembly name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!pulHashAlgId.IsNullRef)
                    Debug.Assert(pulHashAlgId.Value == hashAlgLocal, $"HashAlgId mismatch: cDAC=0x{pulHashAlgId.Value:X}, DAC=0x{hashAlgLocal:X}");
                if (!pdwAssemblyFlags.IsNullRef)
                    Debug.Assert(pdwAssemblyFlags.Value == flagsLocal, $"Flags mismatch: cDAC=0x{pdwAssemblyFlags.Value:X}, DAC=0x{flagsLocal:X}");
                if (!ppbPublicKey.IsNullRef)
                    ValidateBlobsEqual(ppbPublicKey.Value, !pcbPublicKey.IsNullRef ? pcbPublicKey.Value : cbPublicKeyLocal, publicKeyLocal, cbPublicKeyLocal, "AssemblyPublicKey");
                else if (!pcbPublicKey.IsNullRef)
                    Debug.Assert(pcbPublicKey.Value == cbPublicKeyLocal, $"PublicKey length mismatch: cDAC={pcbPublicKey.Value}, DAC={cbPublicKeyLocal}");
                if (!pMetaData.IsNullRef)
                {
                    Debug.Assert(pMetaData.Value.usMajorVersion == metaLocal.usMajorVersion, $"MajorVersion mismatch: cDAC={pMetaData.Value.usMajorVersion}, DAC={metaLocal.usMajorVersion}");
                    Debug.Assert(pMetaData.Value.usMinorVersion == metaLocal.usMinorVersion, $"MinorVersion mismatch: cDAC={pMetaData.Value.usMinorVersion}, DAC={metaLocal.usMinorVersion}");
                    Debug.Assert(pMetaData.Value.usBuildNumber == metaLocal.usBuildNumber, $"BuildNumber mismatch: cDAC={pMetaData.Value.usBuildNumber}, DAC={metaLocal.usBuildNumber}");
                    Debug.Assert(pMetaData.Value.usRevisionNumber == metaLocal.usRevisionNumber, $"RevisionNumber mismatch: cDAC={pMetaData.Value.usRevisionNumber}, DAC={metaLocal.usRevisionNumber}");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataAssemblyImport.GetAssemblyRefProps(uint mdar, DacNullableByRef<nint> ppbPublicKeyOrToken, DacNullableByRef<uint> pcbPublicKeyOrToken,
        Span<char> szName, uint cchName, DacNullableByRef<uint> pchName, DacNullableByRef<ASSEMBLYMETADATA> pMetaData,
        DacNullableByRef<nint> ppbHashValue, DacNullableByRef<uint> pcbHashValue, DacNullableByRef<uint> pdwAssemblyRefFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            AssemblyReferenceHandle refHandle = MetadataTokens.AssemblyReferenceHandle(GetRID(mdar));
            AssemblyReference assemblyRef = _reader.GetAssemblyReference(refHandle);
            string name = _reader.GetString(assemblyRef.Name);

            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, name, out bool truncated);

            if (!assemblyRef.PublicKeyOrToken.IsNil)
            {
                BlobReader publicKeyReader = _reader.GetBlobReader(assemblyRef.PublicKeyOrToken);
                ppbPublicKeyOrToken.TrySet(GetBlobCurrentPointer(publicKeyReader));
                pcbPublicKeyOrToken.TrySet((uint)publicKeyReader.Length);
            }
            else
            {
                ppbPublicKeyOrToken.TrySet(0);
                pcbPublicKeyOrToken.TrySet(0);
            }

            if (!pMetaData.IsNullRef)
            {
                ref ASSEMBLYMETADATA metaData = ref pMetaData.Value;
                System.Version version = assemblyRef.Version;
                metaData.usMajorVersion = (ushort)version.Major;
                metaData.usMinorVersion = (ushort)version.Minor;
                metaData.usBuildNumber = (ushort)version.Build;
                metaData.usRevisionNumber = (ushort)version.Revision;

                string culture = _reader.GetString(assemblyRef.Culture);
                CopyLocaleToMetadata(ref metaData, culture, out bool localTruncated);
                truncated |= localTruncated;
                metaData.cbLocale = (uint)(culture.Length + 1);
                metaData.ulProcessor = 0;
                metaData.ulOS = 0;
            }

            if (!assemblyRef.HashValue.IsNil)
            {
                BlobReader hashReader = _reader.GetBlobReader(assemblyRef.HashValue);
                ppbHashValue.TrySet(GetBlobCurrentPointer(hashReader));
                pcbHashValue.TrySet((uint)hashReader.Length);
            }
            else
            {
                ppbHashValue.TrySet(0);
                pcbHashValue.TrySet(0);
            }

            pdwAssemblyRefFlags.TrySet((uint)assemblyRef.Flags);

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyAssemblyImport is not null)
        {
            uint pchLocal = 0, flagsLocal = 0, cbPublicKeyLocal = 0, cbHashLocal = 0;
            nint publicKeyLocal = 0, hashLocal = 0;
            ASSEMBLYMETADATA metaLocal = default;
            Span<char> szLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            int hrLegacy = _legacyAssemblyImport.GetAssemblyRefProps(mdar, new(ref publicKeyLocal), new(ref cbPublicKeyLocal),
                szLocal, cchName, new(ref pchLocal), new(ref metaLocal),
                new(ref hashLocal), new(ref cbHashLocal), new(ref flagsLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchLocal, $"Name length mismatch: cDAC={pchName.Value}, DAC={pchLocal}");
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szLocal);
                    Debug.Assert(cdacName == dacName, $"AssemblyRef name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!pdwAssemblyRefFlags.IsNullRef)
                    Debug.Assert(pdwAssemblyRefFlags.Value == flagsLocal, $"Flags mismatch: cDAC=0x{pdwAssemblyRefFlags.Value:X}, DAC=0x{flagsLocal:X}");
                if (!ppbPublicKeyOrToken.IsNullRef)
                    ValidateBlobsEqual(ppbPublicKeyOrToken.Value, !pcbPublicKeyOrToken.IsNullRef ? pcbPublicKeyOrToken.Value : cbPublicKeyLocal, publicKeyLocal, cbPublicKeyLocal, "AssemblyRefPublicKey");
                else if (!pcbPublicKeyOrToken.IsNullRef)
                    Debug.Assert(pcbPublicKeyOrToken.Value == cbPublicKeyLocal, $"PublicKey length mismatch: cDAC={pcbPublicKeyOrToken.Value}, DAC={cbPublicKeyLocal}");
                if (!ppbHashValue.IsNullRef)
                    ValidateBlobsEqual(ppbHashValue.Value, !pcbHashValue.IsNullRef ? pcbHashValue.Value : cbHashLocal, hashLocal, cbHashLocal, "AssemblyRefHash");
                else if (!pcbHashValue.IsNullRef)
                    Debug.Assert(pcbHashValue.Value == cbHashLocal, $"Hash length mismatch: cDAC={pcbHashValue.Value}, DAC={cbHashLocal}");
                if (!pMetaData.IsNullRef)
                {
                    Debug.Assert(pMetaData.Value.usMajorVersion == metaLocal.usMajorVersion, $"MajorVersion mismatch: cDAC={pMetaData.Value.usMajorVersion}, DAC={metaLocal.usMajorVersion}");
                    Debug.Assert(pMetaData.Value.usMinorVersion == metaLocal.usMinorVersion, $"MinorVersion mismatch: cDAC={pMetaData.Value.usMinorVersion}, DAC={metaLocal.usMinorVersion}");
                    Debug.Assert(pMetaData.Value.usBuildNumber == metaLocal.usBuildNumber, $"BuildNumber mismatch: cDAC={pMetaData.Value.usBuildNumber}, DAC={metaLocal.usBuildNumber}");
                    Debug.Assert(pMetaData.Value.usRevisionNumber == metaLocal.usRevisionNumber, $"RevisionNumber mismatch: cDAC={pMetaData.Value.usRevisionNumber}, DAC={metaLocal.usRevisionNumber}");
                }
            }
        }
#endif
        return hr;
    }

    int IMetaDataAssemblyImport.GetFileProps(uint mdf, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<nint> ppbHashValue, DacNullableByRef<uint> pcbHashValue, DacNullableByRef<uint> pdwFileFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.GetExportedTypeProps(uint mdct, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> ptkImplementation, DacNullableByRef<uint> ptkTypeDef, DacNullableByRef<uint> pdwExportedTypeFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ExportedTypeHandle handle = MetadataTokens.ExportedTypeHandle(GetRID(mdct));
            ExportedType exportedType = _reader.GetExportedType(handle);

            string name = _reader.GetString(exportedType.Name);
            string ns = _reader.GetString(exportedType.Namespace);
            string fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
            OutputBufferHelpers.CopyStringToBuffer(szName, pchName, fullName, out bool truncated);

            if (!ptkImplementation.IsNullRef)
            {
                EntityHandle impl = exportedType.Implementation;
                ptkImplementation.Value = impl.IsNil ? 0 : (uint)MetadataTokens.GetToken(impl);
            }

            ptkTypeDef.TrySet((uint)exportedType.GetTypeDefinitionId());
            pdwExportedTypeFlags.TrySet((uint)exportedType.Attributes);

            hr = truncated ? CldbHResults.CLDB_S_TRUNCATION : HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyAssemblyImport is not null)
        {
            Span<char> szNameLocal = cchName <= 256 ? stackalloc char[(int)cchName] : new char[cchName];
            uint pchNameLocal = 0;
            uint tkImplementationLocal = 0;
            uint tkTypeDefLocal = 0;
            uint dwExportedTypeFlagsLocal = 0;
            int hrLegacy = _legacyAssemblyImport.GetExportedTypeProps(mdct, szNameLocal, cchName, new(ref pchNameLocal),
                new(ref tkImplementationLocal), new(ref tkTypeDefLocal), new(ref dwExportedTypeFlagsLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0)
            {
                if (!szName.IsEmpty)
                {
                    string cdacName = ReadNullTerminatedString(szName);
                    string dacName = ReadNullTerminatedString(szNameLocal);
                    Debug.Assert(cdacName == dacName, $"ExportedType name mismatch: cDAC='{cdacName}', DAC='{dacName}'");
                }
                if (!pchName.IsNullRef)
                    Debug.Assert(pchName.Value == pchNameLocal, $"ExportedType name length mismatch: cDAC={pchName.Value}, DAC={pchNameLocal}");
                if (!ptkImplementation.IsNullRef)
                    Debug.Assert(ptkImplementation.Value == tkImplementationLocal, $"ExportedType implementation mismatch: cDAC=0x{ptkImplementation.Value:X}, DAC=0x{tkImplementationLocal:X}");
                if (!ptkTypeDef.IsNullRef)
                    Debug.Assert(ptkTypeDef.Value == tkTypeDefLocal, $"ExportedType typeDef mismatch: cDAC=0x{ptkTypeDef.Value:X}, DAC=0x{tkTypeDefLocal:X}");
                if (!pdwExportedTypeFlags.IsNullRef)
                    Debug.Assert(pdwExportedTypeFlags.Value == dwExportedTypeFlagsLocal, $"ExportedType flags mismatch: cDAC=0x{pdwExportedTypeFlags.Value:X}, DAC=0x{dwExportedTypeFlagsLocal:X}");
            }
        }
#endif
        return hr;
    }

    int IMetaDataAssemblyImport.GetManifestResourceProps(uint mdmr, Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> ptkImplementation, DacNullableByRef<uint> pdwOffset, DacNullableByRef<uint> pdwResourceFlags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.EnumAssemblyRefs(DacNullableByRef<nint> phEnum, Span<uint> rAssemblyRefs, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.EnumFiles(DacNullableByRef<nint> phEnum, Span<uint> rFiles, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.EnumExportedTypes(DacNullableByRef<nint> phEnum, Span<uint> rExportedTypes, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.EnumManifestResources(DacNullableByRef<nint> phEnum, Span<uint> rManifestResources, uint cMax, DacNullableByRef<uint> pcTokens)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IMetaDataAssemblyImport.GetAssemblyFromScope(DacNullableByRef<uint> ptkAssembly)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        ptkAssembly.TrySet(0x20000001); // TokenFromRid(1, mdtAssembly)

        int hr = HResults.S_OK;
#if DEBUG
        if (_legacyAssemblyImport is not null)
        {
            uint tkLocal = 0;
            int hrLegacy = _legacyAssemblyImport.GetAssemblyFromScope(new(ref tkLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0 && !ptkAssembly.IsNullRef)
                Debug.Assert(ptkAssembly.Value == tkLocal, $"Assembly token mismatch: cDAC=0x{ptkAssembly.Value:X}, DAC=0x{tkLocal:X}");
        }
#endif
        return hr;
    }

    int IMetaDataAssemblyImport.FindExportedTypeByName(string? szName, uint mdtExportedType, DacNullableByRef<uint> ptkExportedType)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ptkExportedType.TrySet(0);

            string targetName = szName ?? string.Empty;

            bool found = false;
            foreach (ExportedTypeHandle eth in _reader.ExportedTypes)
            {
                ExportedType exportedType = _reader.GetExportedType(eth);
                string name = _reader.GetString(exportedType.Name);
                string ns = _reader.GetString(exportedType.Namespace);
                string fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";

                if (!string.Equals(fullName, targetName, StringComparison.Ordinal))
                    continue;

                if (mdtExportedType != 0)
                {
                    EntityHandle impl = exportedType.Implementation;
                    if (impl.IsNil || (uint)MetadataTokens.GetToken(impl) != mdtExportedType)
                        continue;
                }

                ptkExportedType.TrySet((uint)MetadataTokens.GetToken(eth));

                found = true;
                break;
            }

            if (!found)
                hr = CldbHResults.CLDB_E_RECORD_NOTFOUND;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyAssemblyImport is not null)
        {
            uint tkExportedTypeLocal = 0;
            int hrLegacy = _legacyAssemblyImport.FindExportedTypeByName(szName, mdtExportedType, new(ref tkExportedTypeLocal));
            Debug.ValidateHResult(hr, hrLegacy);
            if (hr >= 0 && hrLegacy >= 0 && !ptkExportedType.IsNullRef)
                Debug.Assert(ptkExportedType.Value == tkExportedTypeLocal, $"ExportedType mismatch: cDAC=0x{ptkExportedType.Value:X}, DAC=0x{tkExportedTypeLocal:X}");
        }
#endif
        return hr;
    }

    int IMetaDataAssemblyImport.FindManifestResourceByName(string? szName, DacNullableByRef<uint> ptkManifestResource)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    void IMetaDataAssemblyImport.CloseEnum(nint hEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        ((IMetaDataImport)this).CloseEnum(hEnum);
    }

    int IMetaDataAssemblyImport.FindAssembliesByName(string? szAppBase, string? szPrivateBin, string? szAssemblyName,
        Span<nint> ppIUnk, uint cMax, DacNullableByRef<uint> pcAssemblies)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    // Helpers and lookup builders

    private static unsafe nint GetBlobStartPointer(BlobReader reader) => (nint)reader.StartPointer;

    private static unsafe nint GetBlobCurrentPointer(BlobReader reader) => (nint)reader.CurrentPointer;

    private static unsafe void CopyLocaleToMetadata(ref ASSEMBLYMETADATA metaData, string culture, out bool truncated)
    {
        Span<char> localeBuf = metaData.szLocale != 0 ? new Span<char>((char*)metaData.szLocale, (int)metaData.cbLocale) : default;
        OutputBufferHelpers.CopyStringToBuffer(localeBuf, default, culture, out truncated);
    }

    private string GetTypeDefFullName(TypeDefinition typeDef)
    {
        string name = _reader.GetString(typeDef.Name);
        string ns = _reader.GetString(typeDef.Namespace);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    private string GetTypeRefFullName(TypeReference typeRef)
    {
        string name = _reader.GetString(typeRef.Name);
        string ns = _reader.GetString(typeRef.Namespace);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    // Native RegMeta maps the global <Module> type (TypeDef RID 1) to mdTypeDefNil (0x00000000)
    // when returning parent tokens from GetMethodProps, GetFieldProps, and GetMemberRefProps.
    private static uint MapGlobalParentToken(uint token)
    {
        // TypeDef RID 1 has token 0x02000001
        return token == 0x02000001 ? 0 : token;
    }

#if DEBUG
    private static string ReadNullTerminatedString(ReadOnlySpan<char> buffer)
    {
        int nullIdx = buffer.IndexOf('\0');
        return new string(nullIdx >= 0 ? buffer.Slice(0, nullIdx) : buffer);
    }

    private static unsafe void ValidateBlobsEqual(nint cdacBlob, uint cdacLen, nint dacBlob, uint dacLen, string name)
    {
        Debug.Assert(cdacLen == dacLen, $"{name} length mismatch: cDAC={cdacLen}, DAC={dacLen}");
        if (cdacLen == dacLen && cdacLen > 0 && cdacBlob != 0 && dacBlob != 0)
        {
            ReadOnlySpan<byte> cdacSpan = new((byte*)cdacBlob, (int)cdacLen);
            ReadOnlySpan<byte> dacSpan = new((byte*)dacBlob, (int)dacLen);
            Debug.Assert(cdacSpan.SequenceEqual(dacSpan), $"{name} content mismatch (length={cdacLen})");
        }
    }
#endif

    private Dictionary<int, uint> BuildInterfaceImplLookup()
    {
        Dictionary<int, uint> lookup = new();
        foreach (TypeDefinitionHandle tdh in _reader.TypeDefinitions)
        {
            uint typeToken = (uint)MetadataTokens.GetToken(tdh);
            foreach (InterfaceImplementationHandle ih in _reader.GetTypeDefinition(tdh).GetInterfaceImplementations())
            {
                lookup[MetadataTokens.GetRowNumber(ih)] = typeToken;
            }
        }
        return lookup;
    }

    private Dictionary<int, uint> BuildParamToMethodLookup()
    {
        Dictionary<int, uint> lookup = new();
        foreach (TypeDefinitionHandle tdh in _reader.TypeDefinitions)
        {
            foreach (MethodDefinitionHandle mdh in _reader.GetTypeDefinition(tdh).GetMethods())
            {
                uint methodToken = (uint)MetadataTokens.GetToken(mdh);
                foreach (ParameterHandle ph in _reader.GetMethodDefinition(mdh).GetParameters())
                {
                    lookup[MetadataTokens.GetRowNumber(ph)] = methodToken;
                }
            }
        }
        return lookup;
    }

}
