// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

// Managed declarations for IMetaDataImport and IMetaDataImport2.
// See src/coreclr/inc/cor.h
// Vtable ordering must exactly match the native interface.

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("7DAC8207-D3AE-4c75-9B67-92801A497D44")]
public partial interface IMetaDataImport
{
    [PreserveSig]
    void CloseEnum(nint hEnum);

    [PreserveSig]
    int CountEnum(nint hEnum, NullableByRef<uint> pulCount);

    [PreserveSig]
    int ResetEnum(nint hEnum, uint ulPos);

    [PreserveSig]
    int EnumTypeDefs(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rTypeDefs, uint cMax, NullableByRef<uint> pcTypeDefs);

    [PreserveSig]
    int EnumInterfaceImpls(NullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rImpls, uint cMax, NullableByRef<uint> pcImpls);

    [PreserveSig]
    int EnumTypeRefs(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rTypeRefs, uint cMax, NullableByRef<uint> pcTypeRefs);

    [PreserveSig]
    int FindTypeDefByName(string? szTypeDef, uint tkEnclosingClass, NullableByRef<uint> ptd);

    [PreserveSig]
    int GetScopeProps([MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName, NullableByRef<Guid> pmvid);

    [PreserveSig]
    int GetModuleFromScope(NullableByRef<uint> pmd);

    [PreserveSig]
    int GetTypeDefProps(uint td, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchTypeDef))] Span<char> szTypeDef, uint cchTypeDef, NullableByRef<uint> pchTypeDef, NullableByRef<uint> pdwTypeDefFlags, NullableByRef<uint> ptkExtends);

    [PreserveSig]
    int GetInterfaceImplProps(uint iiImpl, NullableByRef<uint> pClass, NullableByRef<uint> ptkIface);

    [PreserveSig]
    int GetTypeRefProps(uint tr, NullableByRef<uint> ptkResolutionScope, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName);

    [PreserveSig]
    int ResolveTypeRef(uint tr, NullableByRef<Guid> riid, NullableByRef<nint> ppIScope, NullableByRef<uint> ptd);

    [PreserveSig]
    int EnumMembers(NullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMembers, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMembersWithName(NullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMembers, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethods(NullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethodsWithName(NullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFields(NullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFields, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFieldsWithName(NullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFields, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumParams(NullableByRef<nint> phEnum, uint mb, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rParams, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMemberRefs(NullableByRef<nint> phEnum, uint tkParent, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMemberRefs, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethodImpls(NullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodBody, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodDecl, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumPermissionSets(NullableByRef<nint> phEnum, uint tk, uint dwActions, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rPermission, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int FindMember(uint td, string? szName, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, NullableByRef<uint> pmb);

    [PreserveSig]
    int FindMethod(uint td, string? szName, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, NullableByRef<uint> pmb);

    [PreserveSig]
    int FindField(uint td, string? szName, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, NullableByRef<uint> pmb);

    [PreserveSig]
    int FindMemberRef(uint td, string? szName, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, NullableByRef<uint> pmr);

    [PreserveSig]
    int GetMethodProps(uint mb, NullableByRef<uint> pClass, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchMethod))] Span<char> szMethod, uint cchMethod, NullableByRef<uint> pchMethod,
        NullableByRef<uint> pdwAttr, NullableByRef<nint> ppvSigBlob, NullableByRef<uint> pcbSigBlob, NullableByRef<uint> pulCodeRVA, NullableByRef<uint> pdwImplFlags);

    [PreserveSig]
    int GetMemberRefProps(uint mr, NullableByRef<uint> ptk, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchMember))] Span<char> szMember, uint cchMember, NullableByRef<uint> pchMember,
        NullableByRef<nint> ppvSigBlob, NullableByRef<uint> pbSig);

    [PreserveSig]
    int EnumProperties(NullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rProperties, uint cMax, NullableByRef<uint> pcProperties);

    [PreserveSig]
    int EnumEvents(NullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rEvents, uint cMax, NullableByRef<uint> pcEvents);

    [PreserveSig]
    int GetEventProps(uint ev, NullableByRef<uint> pClass, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchEvent))] Span<char> szEvent, uint cchEvent, NullableByRef<uint> pchEvent,
        NullableByRef<uint> pdwEventFlags, NullableByRef<uint> ptkEventType, NullableByRef<uint> pmdAddOn, NullableByRef<uint> pmdRemoveOn, NullableByRef<uint> pmdFire,
        [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rmdOtherMethod, uint cMax, NullableByRef<uint> pcOtherMethod);

    [PreserveSig]
    int EnumMethodSemantics(NullableByRef<nint> phEnum, uint mb, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rEventProp, uint cMax, NullableByRef<uint> pcEventProp);

    [PreserveSig]
    int GetMethodSemantics(uint mb, uint tkEventProp, NullableByRef<uint> pdwSemanticsFlags);

    [PreserveSig]
    int GetClassLayout(uint td, NullableByRef<uint> pdwPackSize, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<COR_FIELD_OFFSET> rFieldOffset, uint cMax, NullableByRef<uint> pcFieldOffset, NullableByRef<uint> pulClassSize);

    [PreserveSig]
    int GetFieldMarshal(uint tk, NullableByRef<nint> ppvNativeType, NullableByRef<uint> pcbNativeType);

    [PreserveSig]
    int GetRVA(uint tk, NullableByRef<uint> pulCodeRVA, NullableByRef<uint> pdwImplFlags);

    [PreserveSig]
    int GetPermissionSetProps(uint pm, NullableByRef<uint> pdwAction, NullableByRef<nint> ppvPermission, NullableByRef<uint> pcbPermission);

    [PreserveSig]
    int GetSigFromToken(uint mdSig, NullableByRef<nint> ppvSig, NullableByRef<uint> pcbSig);

    [PreserveSig]
    int GetModuleRefProps(uint mur, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName);

    [PreserveSig]
    int EnumModuleRefs(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rModuleRefs, uint cmax, NullableByRef<uint> pcModuleRefs);

    [PreserveSig]
    int GetTypeSpecFromToken(uint typespec, NullableByRef<nint> ppvSig, NullableByRef<uint> pcbSig);

    [PreserveSig]
    int GetNameFromToken(uint tk, NullableByRef<nint> pszUtf8NamePtr);

    [PreserveSig]
    int EnumUnresolvedMethods(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int GetUserString(uint stk, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchString))] Span<char> szString, uint cchString, NullableByRef<uint> pchString);

    [PreserveSig]
    int GetPinvokeMap(uint tk, NullableByRef<uint> pdwMappingFlags, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchImportName))] Span<char> szImportName, uint cchImportName,
        NullableByRef<uint> pchImportName, NullableByRef<uint> pmrImportDLL);

    [PreserveSig]
    int EnumSignatures(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rSignatures, uint cmax, NullableByRef<uint> pcSignatures);

    [PreserveSig]
    int EnumTypeSpecs(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rTypeSpecs, uint cmax, NullableByRef<uint> pcTypeSpecs);

    [PreserveSig]
    int EnumUserStrings(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rStrings, uint cmax, NullableByRef<uint> pcStrings);

    [PreserveSig]
    int GetParamForMethodIndex(uint md, uint ulParamSeq, NullableByRef<uint> ppd);

    [PreserveSig]
    int EnumCustomAttributes(NullableByRef<nint> phEnum, uint tk, uint tkType, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rCustomAttributes, uint cMax, NullableByRef<uint> pcCustomAttributes);

    [PreserveSig]
    int GetCustomAttributeProps(uint cv, NullableByRef<uint> ptkObj, NullableByRef<uint> ptkType, NullableByRef<nint> ppBlob, NullableByRef<uint> pcbSize);

    [PreserveSig]
    int FindTypeRef(uint tkResolutionScope, string? szName, NullableByRef<uint> ptr);

    [PreserveSig]
    int GetMemberProps(uint mb, NullableByRef<uint> pClass, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchMember))] Span<char> szMember, uint cchMember, NullableByRef<uint> pchMember,
        NullableByRef<uint> pdwAttr, NullableByRef<nint> ppvSigBlob, NullableByRef<uint> pcbSigBlob, NullableByRef<uint> pulCodeRVA, NullableByRef<uint> pdwImplFlags,
        NullableByRef<uint> pdwCPlusTypeFlag, NullableByRef<nint> ppValue, NullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetFieldProps(uint mb, NullableByRef<uint> pClass, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchField))] Span<char> szField, uint cchField, NullableByRef<uint> pchField,
        NullableByRef<uint> pdwAttr, NullableByRef<nint> ppvSigBlob, NullableByRef<uint> pcbSigBlob, NullableByRef<uint> pdwCPlusTypeFlag,
        NullableByRef<nint> ppValue, NullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetPropertyProps(uint prop, NullableByRef<uint> pClass, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchProperty))] Span<char> szProperty, uint cchProperty, NullableByRef<uint> pchProperty,
        NullableByRef<uint> pdwPropFlags, NullableByRef<nint> ppvSig, NullableByRef<uint> pbSig, NullableByRef<uint> pdwCPlusTypeFlag,
        NullableByRef<nint> ppDefaultValue, NullableByRef<uint> pcchDefaultValue, NullableByRef<uint> pmdSetter, NullableByRef<uint> pmdGetter,
        [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rmdOtherMethod, uint cMax, NullableByRef<uint> pcOtherMethod);

    [PreserveSig]
    int GetParamProps(uint tk, NullableByRef<uint> pmd, NullableByRef<uint> pulSequence, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName,
        NullableByRef<uint> pdwAttr, NullableByRef<uint> pdwCPlusTypeFlag, NullableByRef<nint> ppValue, NullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetCustomAttributeByName(uint tkObj, string? szName, NullableByRef<nint> ppData, NullableByRef<uint> pcbData);

    [PreserveSig]
    int IsValidToken(uint tk);

    [PreserveSig]
    int GetNestedClassProps(uint tdNestedClass, NullableByRef<uint> ptdEnclosingClass);

    [PreserveSig]
    int GetNativeCallConvFromSig([MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSig))] ReadOnlySpan<byte> pvSig, uint cbSig, NullableByRef<uint> pCallConv);

    [PreserveSig]
    int IsGlobal(uint pd, NullableByRef<int> pbGlobal);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("FCE5EFA0-8BBA-4f8e-A036-8F2022B08466")]
public partial interface IMetaDataImport2 : IMetaDataImport
{
    [PreserveSig]
    int EnumGenericParams(NullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rGenericParams, uint cMax, NullableByRef<uint> pcGenericParams);

    [PreserveSig]
    int GetGenericParamProps(uint gp, NullableByRef<uint> pulParamSeq, NullableByRef<uint> pdwParamFlags, NullableByRef<uint> ptOwner,
        NullableByRef<uint> reserved, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> wzname, uint cchName, NullableByRef<uint> pchName);

    [PreserveSig]
    int GetMethodSpecProps(uint mi, NullableByRef<uint> tkParent, NullableByRef<nint> ppvSigBlob, NullableByRef<uint> pcbSigBlob);

    [PreserveSig]
    int EnumGenericParamConstraints(NullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rGenericParamConstraints, uint cMax, NullableByRef<uint> pcGenericParamConstraints);

    [PreserveSig]
    int GetGenericParamConstraintProps(uint gpc, NullableByRef<uint> ptGenericParam, NullableByRef<uint> ptkConstraintType);

    [PreserveSig]
    int GetPEKind(NullableByRef<uint> pdwPEKind, NullableByRef<uint> pdwMachine);

    [PreserveSig]
    int GetVersionString([MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(ccBufSize))] Span<char> pwzBuf, uint ccBufSize, NullableByRef<uint> pccBufSize);

    [PreserveSig]
    int EnumMethodSpecs(NullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodSpecs, uint cMax, NullableByRef<uint> pcMethodSpecs);
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_FIELD_OFFSET
{
    public uint ridOfField;
    public uint ulOffset;
}

// ASSEMBLYMETADATA from cor.h — version + locale info for assemblies.
// rProcessor and rOS are deprecated and always null/0 in modern usage.
// This struct contains pointer-sized fields (szLocale, rProcessor, rOS) which is safe because
// it is only used in same-process COM interop where bitness always matches the caller.
[StructLayout(LayoutKind.Sequential)]
public struct ASSEMBLYMETADATA
{
    public ushort usMajorVersion;
    public ushort usMinorVersion;
    public ushort usBuildNumber;
    public ushort usRevisionNumber;
    public nint szLocale;
    public uint cbLocale;
    public nint rProcessor;
    public uint ulProcessor;
    public nint rOS;
    public uint ulOS;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("EE62470B-E94B-424E-9B7C-2F00C9249F93")]
public partial interface IMetaDataAssemblyImport
{
    [PreserveSig]
    int GetAssemblyProps(uint mda, NullableByRef<nint> ppbPublicKey, NullableByRef<uint> pcbPublicKey, NullableByRef<uint> pulHashAlgId,
        [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName, NullableByRef<ASSEMBLYMETADATA> pMetaData, NullableByRef<uint> pdwAssemblyFlags);

    [PreserveSig]
    int GetAssemblyRefProps(uint mdar, NullableByRef<nint> ppbPublicKeyOrToken, NullableByRef<uint> pcbPublicKeyOrToken,
        [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName, NullableByRef<ASSEMBLYMETADATA> pMetaData,
        NullableByRef<nint> ppbHashValue, NullableByRef<uint> pcbHashValue, NullableByRef<uint> pdwAssemblyRefFlags);

    [PreserveSig]
    int GetFileProps(uint mdf, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName,
        NullableByRef<nint> ppbHashValue, NullableByRef<uint> pcbHashValue, NullableByRef<uint> pdwFileFlags);

    [PreserveSig]
    int GetExportedTypeProps(uint mdct, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName,
        NullableByRef<uint> ptkImplementation, NullableByRef<uint> ptkTypeDef, NullableByRef<uint> pdwExportedTypeFlags);

    [PreserveSig]
    int GetManifestResourceProps(uint mdmr, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, NullableByRef<uint> pchName,
        NullableByRef<uint> ptkImplementation, NullableByRef<uint> pdwOffset, NullableByRef<uint> pdwResourceFlags);

    [PreserveSig]
    int EnumAssemblyRefs(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rAssemblyRefs, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFiles(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFiles, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumExportedTypes(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rExportedTypes, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumManifestResources(NullableByRef<nint> phEnum, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rManifestResources, uint cMax, NullableByRef<uint> pcTokens);

    [PreserveSig]
    int GetAssemblyFromScope(NullableByRef<uint> ptkAssembly);

    [PreserveSig]
    int FindExportedTypeByName(string? szName, uint mdtExportedType, NullableByRef<uint> ptkExportedType);

    [PreserveSig]
    int FindManifestResourceByName(string? szName, NullableByRef<uint> ptkManifestResource);

    [PreserveSig]
    void CloseEnum(nint hEnum);

    [PreserveSig]
    int FindAssembliesByName(string? szAppBase, string? szPrivateBin, string? szAssemblyName,
        [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<nint> ppIUnk, uint cMax, NullableByRef<uint> pcAssemblies);
}

internal static class CldbHResults
{
    public const int CLDB_E_RECORD_NOTFOUND = unchecked((int)0x80131130);
    public const int CLDB_E_FILE_CORRUPT = unchecked((int)0x8013110E);
    public const int CLDB_S_TRUNCATION = 0x00131106;
}
