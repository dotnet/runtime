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
    int CountEnum(nint hEnum, DacNullableByRef<uint> pulCount);

    [PreserveSig]
    int ResetEnum(nint hEnum, uint ulPos);

    [PreserveSig]
    int EnumTypeDefs(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rTypeDefs, uint cMax, DacNullableByRef<uint> pcTypeDefs);

    [PreserveSig]
    int EnumInterfaceImpls(DacNullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rImpls, uint cMax, DacNullableByRef<uint> pcImpls);

    [PreserveSig]
    int EnumTypeRefs(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rTypeRefs, uint cMax, DacNullableByRef<uint> pcTypeRefs);

    [PreserveSig]
    int FindTypeDefByName(string? szTypeDef, uint tkEnclosingClass, DacNullableByRef<uint> ptd);

    [PreserveSig]
    int GetScopeProps([MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName, DacNullableByRef<Guid> pmvid);

    [PreserveSig]
    int GetModuleFromScope(DacNullableByRef<uint> pmd);

    [PreserveSig]
    int GetTypeDefProps(uint td, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchTypeDef))] Span<char> szTypeDef, uint cchTypeDef, DacNullableByRef<uint> pchTypeDef, DacNullableByRef<uint> pdwTypeDefFlags, DacNullableByRef<uint> ptkExtends);

    [PreserveSig]
    int GetInterfaceImplProps(uint iiImpl, DacNullableByRef<uint> pClass, DacNullableByRef<uint> ptkIface);

    [PreserveSig]
    int GetTypeRefProps(uint tr, DacNullableByRef<uint> ptkResolutionScope, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName);

    [PreserveSig]
    int ResolveTypeRef(uint tr, DacNullableByRef<Guid> riid, DacNullableByRef<nint> ppIScope, DacNullableByRef<uint> ptd);

    [PreserveSig]
    int EnumMembers(DacNullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMembers, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMembersWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMembers, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethods(DacNullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethodsWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFields(DacNullableByRef<nint> phEnum, uint cl, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFields, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFieldsWithName(DacNullableByRef<nint> phEnum, uint cl, string? szName, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFields, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumParams(DacNullableByRef<nint> phEnum, uint mb, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rParams, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMemberRefs(DacNullableByRef<nint> phEnum, uint tkParent, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMemberRefs, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumMethodImpls(DacNullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodBody, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodDecl, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumPermissionSets(DacNullableByRef<nint> phEnum, uint tk, uint dwActions, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rPermission, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int FindMember(uint td, string? szName, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb);

    [PreserveSig]
    int FindMethod(uint td, string? szName, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb);

    [PreserveSig]
    int FindField(uint td, string? szName, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmb);

    [PreserveSig]
    int FindMemberRef(uint td, string? szName, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSigBlob))] ReadOnlySpan<byte> pvSigBlob, uint cbSigBlob, DacNullableByRef<uint> pmr);

    [PreserveSig]
    int GetMethodProps(uint mb, DacNullableByRef<uint> pClass, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchMethod))] Span<char> szMethod, uint cchMethod, DacNullableByRef<uint> pchMethod,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags);

    [PreserveSig]
    int GetMemberRefProps(uint mr, DacNullableByRef<uint> ptk, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchMember))] Span<char> szMember, uint cchMember, DacNullableByRef<uint> pchMember,
        DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pbSig);

    [PreserveSig]
    int EnumProperties(DacNullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rProperties, uint cMax, DacNullableByRef<uint> pcProperties);

    [PreserveSig]
    int EnumEvents(DacNullableByRef<nint> phEnum, uint td, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rEvents, uint cMax, DacNullableByRef<uint> pcEvents);

    [PreserveSig]
    int GetEventProps(uint ev, DacNullableByRef<uint> pClass, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchEvent))] Span<char> szEvent, uint cchEvent, DacNullableByRef<uint> pchEvent,
        DacNullableByRef<uint> pdwEventFlags, DacNullableByRef<uint> ptkEventType, DacNullableByRef<uint> pmdAddOn, DacNullableByRef<uint> pmdRemoveOn, DacNullableByRef<uint> pmdFire,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rmdOtherMethod, uint cMax, DacNullableByRef<uint> pcOtherMethod);

    [PreserveSig]
    int EnumMethodSemantics(DacNullableByRef<nint> phEnum, uint mb, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rEventProp, uint cMax, DacNullableByRef<uint> pcEventProp);

    [PreserveSig]
    int GetMethodSemantics(uint mb, uint tkEventProp, DacNullableByRef<uint> pdwSemanticsFlags);

    [PreserveSig]
    int GetClassLayout(uint td, DacNullableByRef<uint> pdwPackSize, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<COR_FIELD_OFFSET> rFieldOffset, uint cMax, DacNullableByRef<uint> pcFieldOffset, DacNullableByRef<uint> pulClassSize);

    [PreserveSig]
    int GetFieldMarshal(uint tk, DacNullableByRef<nint> ppvNativeType, DacNullableByRef<uint> pcbNativeType);

    [PreserveSig]
    int GetRVA(uint tk, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags);

    [PreserveSig]
    int GetPermissionSetProps(uint pm, DacNullableByRef<uint> pdwAction, DacNullableByRef<nint> ppvPermission, DacNullableByRef<uint> pcbPermission);

    [PreserveSig]
    int GetSigFromToken(uint mdSig, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pcbSig);

    [PreserveSig]
    int GetModuleRefProps(uint mur, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName);

    [PreserveSig]
    int EnumModuleRefs(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rModuleRefs, uint cmax, DacNullableByRef<uint> pcModuleRefs);

    [PreserveSig]
    int GetTypeSpecFromToken(uint typespec, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pcbSig);

    [PreserveSig]
    int GetNameFromToken(uint tk, DacNullableByRef<nint> pszUtf8NamePtr);

    [PreserveSig]
    int EnumUnresolvedMethods(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethods, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int GetUserString(uint stk, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchString))] Span<char> szString, uint cchString, DacNullableByRef<uint> pchString);

    [PreserveSig]
    int GetPinvokeMap(uint tk, DacNullableByRef<uint> pdwMappingFlags, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchImportName))] Span<char> szImportName, uint cchImportName,
        DacNullableByRef<uint> pchImportName, DacNullableByRef<uint> pmrImportDLL);

    [PreserveSig]
    int EnumSignatures(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rSignatures, uint cmax, DacNullableByRef<uint> pcSignatures);

    [PreserveSig]
    int EnumTypeSpecs(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rTypeSpecs, uint cmax, DacNullableByRef<uint> pcTypeSpecs);

    [PreserveSig]
    int EnumUserStrings(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cmax))] Span<uint> rStrings, uint cmax, DacNullableByRef<uint> pcStrings);

    [PreserveSig]
    int GetParamForMethodIndex(uint md, uint ulParamSeq, DacNullableByRef<uint> ppd);

    [PreserveSig]
    int EnumCustomAttributes(DacNullableByRef<nint> phEnum, uint tk, uint tkType, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rCustomAttributes, uint cMax, DacNullableByRef<uint> pcCustomAttributes);

    [PreserveSig]
    int GetCustomAttributeProps(uint cv, DacNullableByRef<uint> ptkObj, DacNullableByRef<uint> ptkType, DacNullableByRef<nint> ppBlob, DacNullableByRef<uint> pcbSize);

    [PreserveSig]
    int FindTypeRef(uint tkResolutionScope, string? szName, DacNullableByRef<uint> ptr);

    [PreserveSig]
    int GetMemberProps(uint mb, DacNullableByRef<uint> pClass, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchMember))] Span<char> szMember, uint cchMember, DacNullableByRef<uint> pchMember,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pulCodeRVA, DacNullableByRef<uint> pdwImplFlags,
        DacNullableByRef<uint> pdwCPlusTypeFlag, DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetFieldProps(uint mb, DacNullableByRef<uint> pClass, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchField))] Span<char> szField, uint cchField, DacNullableByRef<uint> pchField,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob, DacNullableByRef<uint> pdwCPlusTypeFlag,
        DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetPropertyProps(uint prop, DacNullableByRef<uint> pClass, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchProperty))] Span<char> szProperty, uint cchProperty, DacNullableByRef<uint> pchProperty,
        DacNullableByRef<uint> pdwPropFlags, DacNullableByRef<nint> ppvSig, DacNullableByRef<uint> pbSig, DacNullableByRef<uint> pdwCPlusTypeFlag,
        DacNullableByRef<nint> ppDefaultValue, DacNullableByRef<uint> pcchDefaultValue, DacNullableByRef<uint> pmdSetter, DacNullableByRef<uint> pmdGetter,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rmdOtherMethod, uint cMax, DacNullableByRef<uint> pcOtherMethod);

    [PreserveSig]
    int GetParamProps(uint tk, DacNullableByRef<uint> pmd, DacNullableByRef<uint> pulSequence, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> pdwAttr, DacNullableByRef<uint> pdwCPlusTypeFlag, DacNullableByRef<nint> ppValue, DacNullableByRef<uint> pcchValue);

    [PreserveSig]
    int GetCustomAttributeByName(uint tkObj, string? szName, DacNullableByRef<nint> ppData, DacNullableByRef<uint> pcbData);

    [PreserveSig]
    int IsValidToken(uint tk);

    [PreserveSig]
    int GetNestedClassProps(uint tdNestedClass, DacNullableByRef<uint> ptdEnclosingClass);

    [PreserveSig]
    int GetNativeCallConvFromSig([MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(cbSig))] ReadOnlySpan<byte> pvSig, uint cbSig, DacNullableByRef<uint> pCallConv);

    [PreserveSig]
    int IsGlobal(uint pd, DacNullableByRef<int> pbGlobal);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("FCE5EFA0-8BBA-4f8e-A036-8F2022B08466")]
public partial interface IMetaDataImport2 : IMetaDataImport
{
    [PreserveSig]
    int EnumGenericParams(DacNullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rGenericParams, uint cMax, DacNullableByRef<uint> pcGenericParams);

    [PreserveSig]
    int GetGenericParamProps(uint gp, DacNullableByRef<uint> pulParamSeq, DacNullableByRef<uint> pdwParamFlags, DacNullableByRef<uint> ptOwner,
        DacNullableByRef<uint> reserved, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> wzname, uint cchName, DacNullableByRef<uint> pchName);

    [PreserveSig]
    int GetMethodSpecProps(uint mi, DacNullableByRef<uint> tkParent, DacNullableByRef<nint> ppvSigBlob, DacNullableByRef<uint> pcbSigBlob);

    [PreserveSig]
    int EnumGenericParamConstraints(DacNullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rGenericParamConstraints, uint cMax, DacNullableByRef<uint> pcGenericParamConstraints);

    [PreserveSig]
    int GetGenericParamConstraintProps(uint gpc, DacNullableByRef<uint> ptGenericParam, DacNullableByRef<uint> ptkConstraintType);

    [PreserveSig]
    int GetPEKind(DacNullableByRef<uint> pdwPEKind, DacNullableByRef<uint> pdwMachine);

    [PreserveSig]
    int GetVersionString([MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(ccBufSize))] Span<char> pwzBuf, uint ccBufSize, DacNullableByRef<uint> pccBufSize);

    [PreserveSig]
    int EnumMethodSpecs(DacNullableByRef<nint> phEnum, uint tk, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rMethodSpecs, uint cMax, DacNullableByRef<uint> pcMethodSpecs);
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
    int GetAssemblyProps(uint mda, DacNullableByRef<nint> ppbPublicKey, DacNullableByRef<uint> pcbPublicKey, DacNullableByRef<uint> pulHashAlgId,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName, DacNullableByRef<ASSEMBLYMETADATA> pMetaData, DacNullableByRef<uint> pdwAssemblyFlags);

    [PreserveSig]
    int GetAssemblyRefProps(uint mdar, DacNullableByRef<nint> ppbPublicKeyOrToken, DacNullableByRef<uint> pcbPublicKeyOrToken,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName, DacNullableByRef<ASSEMBLYMETADATA> pMetaData,
        DacNullableByRef<nint> ppbHashValue, DacNullableByRef<uint> pcbHashValue, DacNullableByRef<uint> pdwAssemblyRefFlags);

    [PreserveSig]
    int GetFileProps(uint mdf, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<nint> ppbHashValue, DacNullableByRef<uint> pcbHashValue, DacNullableByRef<uint> pdwFileFlags);

    [PreserveSig]
    int GetExportedTypeProps(uint mdct, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> ptkImplementation, DacNullableByRef<uint> ptkTypeDef, DacNullableByRef<uint> pdwExportedTypeFlags);

    [PreserveSig]
    int GetManifestResourceProps(uint mdmr, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cchName))] Span<char> szName, uint cchName, DacNullableByRef<uint> pchName,
        DacNullableByRef<uint> ptkImplementation, DacNullableByRef<uint> pdwOffset, DacNullableByRef<uint> pdwResourceFlags);

    [PreserveSig]
    int EnumAssemblyRefs(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rAssemblyRefs, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumFiles(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rFiles, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumExportedTypes(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rExportedTypes, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int EnumManifestResources(DacNullableByRef<nint> phEnum, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<uint> rManifestResources, uint cMax, DacNullableByRef<uint> pcTokens);

    [PreserveSig]
    int GetAssemblyFromScope(DacNullableByRef<uint> ptkAssembly);

    [PreserveSig]
    int FindExportedTypeByName(string? szName, uint mdtExportedType, DacNullableByRef<uint> ptkExportedType);

    [PreserveSig]
    int FindManifestResourceByName(string? szName, DacNullableByRef<uint> ptkManifestResource);

    [PreserveSig]
    void CloseEnum(nint hEnum);

    [PreserveSig]
    int FindAssembliesByName(string? szAppBase, string? szPrivateBin, string? szAssemblyName,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMax))] Span<nint> ppIUnk, uint cMax, DacNullableByRef<uint> pcAssemblies);
}

internal static class CldbHResults
{
    public const int CLDB_E_RECORD_NOTFOUND = unchecked((int)0x80131130);
    public const int CLDB_E_FILE_CORRUPT = unchecked((int)0x8013110E);
    public const int CLDB_S_TRUNCATION = 0x00131106;
}
