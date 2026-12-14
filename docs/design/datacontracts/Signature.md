# Contract Signature

This contract describes the format of method, field, and local-variable signatures stored in target memory. Signatures use the ECMA-335 §II.23.2 format with CoreCLR-internal element types added by the runtime.

## Internal element types

The runtime extends the standard ECMA-335 element type encoding with values that may appear in signatures stored in target memory:

| Encoding | Value | Layout following the tag |
| --- | --- | --- |
| `ELEMENT_TYPE_INTERNAL` | `0x21` | a target-sized pointer to a runtime `TypeHandle` |
| `ELEMENT_TYPE_CMOD_INTERNAL` | `0x22` | one byte (`1` = required, `0` = optional), then a target-sized pointer to a runtime `TypeHandle` |

These tags are used in signatures generated internally by the runtime that are not persisted to a managed image. They are defined alongside the standard ECMA-335 element types in `src/coreclr/inc/corhdr.h`. Their literal values are part of this contract -- changing them is a breaking change.

## APIs of contract

```csharp
ITypeHandle? DecodeFieldSignature(BlobHandle blobHandle, ModuleHandle moduleHandle, ITypeHandle? ctx);

// Returns the address of the first argument of a vararg call relative to the cookie pointer location.
TargetPointer GetVarArgArgsBase(TargetPointer vaSigCookieAddr);

// Returns the address and length of the raw vararg signature blob held by the cookie.
void GetVarArgSignature(TargetPointer vaSigCookieAddr, out TargetPointer signatureAddress, out uint signatureLength);
```

## Version 1

<!-- BEGIN GENERATED: usage contract=Signature version=c1 -->
### Data descriptors used

| Data Descriptor | Field | Type | Meaning |
| --- | --- | --- | --- |
| `Signature` | `SignatureLength` | `uint32` | Length in bytes of the raw signature blob. |
| `Signature` | `SignaturePointer` | `pointer` | Target address of the raw signature blob. |
| `VASigCookie` | `Signature` | `Signature` | The raw vararg signature (see `Signature`). |
| `VASigCookie` | `SizeOfArgs` | `uint32` | Total size in bytes of the varargs argument area; used on x86 to locate the argument base |

### Global variables used

_None._

### Contracts used

| Contract Name |
| --- |
| `EcmaMetadata` |
| `Loader` |
| `RuntimeInfo` |
| `RuntimeTypeSystem` |
<!-- END GENERATED: usage contract=Signature version=c1 -->

Constants:
| Constant Name | Meaning | Value |
| --- | --- | --- |
| `ELEMENT_TYPE_INTERNAL` | runtime-internal element type tag for an internal `TypeHandle` | `0x21` |
| `ELEMENT_TYPE_CMOD_INTERNAL` | runtime-internal element type tag for an internal modified type | `0x22` |

Decoding a signature follows the ECMA-335 §II.23.2 grammar. For all standard element types, decoding behaves identically to `System.Reflection.Metadata.SignatureDecoder<TType, TGenericContext>`. When the decoder encounters one of the runtime-internal tags above, it reads the target-sized pointer to a runtime `TypeHandle` (and optional `required` byte for `ELEMENT_TYPE_CMOD_INTERNAL`) from the signature blob and resolves it to an `ITypeHandle`.

The decoder is implemented as `RuntimeSignatureDecoder<TType, TGenericContext>` -- a clone of SRM's `SignatureDecoder<TType, TGenericContext>` with added support for the runtime-internal element types. The clone takes an additional `Target` so internal-type pointers can be sized for the target architecture. Provider implementations implement `IRuntimeSignatureTypeProvider<TType, TGenericContext>` -- a superset of `System.Reflection.Metadata.ISignatureTypeProvider<TType, TGenericContext>` -- adding methods for the runtime-internal element types:

```csharp
TType GetInternalType(TargetPointer typeHandlePointer);
TType GetInternalModifiedType(TargetPointer typeHandlePointer, TType unmodifiedType, bool isRequired);
```

The contract's provider resolves these pointers through `RuntimeTypeSystem.GetTypeHandle`. Standard ECMA-335 element types resolve through `RuntimeTypeSystem.GetPrimitiveType` and `RuntimeTypeSystem.GetConstructedType`. Generic type parameters (`VAR`) and generic method parameters (`MVAR`) resolve via `RuntimeTypeSystem.GetInstantiation` and `RuntimeTypeSystem.GetGenericMethodInstantiation` respectively, using an `ITypeHandle` (for generic types) or `MethodDescHandle` (for generic methods) generic context. `GetTypeFromDefinition` and `GetTypeFromReference` resolve tokens with `Loader.GetModuleLookupMapElement` using the `TypeDefToMethodTable` and `TypeRefToMethodTable` lookup-map kinds; cross-module references and `GetTypeFromSpecification` are not currently implemented.

```csharp
ITypeHandle? ISignature.DecodeFieldSignature(BlobHandle blobHandle, ModuleHandle moduleHandle, ITypeHandle? ctx)
{
    SignatureTypeProvider<ITypeHandle?> provider = new(_target, moduleHandle);
    MetadataReader mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle)!;
    BlobReader blobReader = mdReader.GetBlobReader(blobHandle);
    RuntimeSignatureDecoder<ITypeHandle?, ITypeHandle?> decoder = new(provider, _target, mdReader, ctx);
    return decoder.DecodeFieldSignature(ref blobReader);
}
```

### Vararg call cookies

`GetVarArgArgsBase` and `GetVarArgSignature` decode a `VASigCookie*` slot pushed by a vararg call site.

```csharp
TargetPointer ISignature.GetVarArgArgsBase(TargetPointer vaSigCookieAddr)
{
    // On x86 the args are pushed below the cookie pointer (stack grows down on the args walk),
    // so the first argument lies at vaSigCookieAddr + cookie.SizeOfArgs.
    // On every other platform the first argument follows the cookie pointer in memory
    // (stack grows up on the args walk), so its address is vaSigCookieAddr + sizeof(VASigCookie*).
    if (RuntimeInfo.GetTargetArchitecture() == X86)
    {
        TargetPointer vaSigCookie = _target.ReadPointer(vaSigCookieAddr);
        VASigCookie cookie = _target.ProcessedData.GetOrAdd<VASigCookie>(vaSigCookie);
        return vaSigCookieAddr + cookie.SizeOfArgs;
    }
    return vaSigCookieAddr + sizeof(TargetPointer);
}

void ISignature.GetVarArgSignature(TargetPointer vaSigCookieAddr, out TargetPointer signatureAddress, out uint signatureLength)
{
    TargetPointer vaSigCookie = _target.ReadPointer(vaSigCookieAddr);
    VASigCookie cookie = _target.ProcessedData.GetOrAdd<VASigCookie>(vaSigCookie);

    signatureAddress = cookie.Signature.SignaturePointer;
    signatureLength = cookie.Signature.SignatureLength;
}
```

## Version 2

<!-- BEGIN GENERATED: usage contract=Signature version=c2 diff-from=c1 -->
### Data descriptor changes from `c1`

| Change | Data Descriptor | Field | Type | Meaning |
| --- | --- | --- | --- | --- |
| Removed | `Signature` | `SignatureLength` | `uint32` | Length in bytes of the raw signature blob. |
| Removed | `Signature` | `SignaturePointer` | `pointer` | Target address of the raw signature blob. |
| Removed | `VASigCookie` | `Signature` | `Signature` | The raw vararg signature (see `Signature`). |
| Removed | `VASigCookie` | `SizeOfArgs` | `uint32` | Total size in bytes of the varargs argument area; used on x86 to locate the argument base |

### Global variable changes from `c1`

_No changes._

### Contract dependency changes from `c1`

| Change | Contract Name |
| --- | --- |
| Removed | `RuntimeInfo` |
<!-- END GENERATED: usage contract=Signature version=c2 diff-from=c1 -->

Version 2 removes the `VASigCookie` data descriptor dependency (`GetVarArgArgsBase` and `GetVarArgSignature` are not implemented in Version 2 because managed varargs uses `System.VarArgs` instead of `VASigCookie`).
