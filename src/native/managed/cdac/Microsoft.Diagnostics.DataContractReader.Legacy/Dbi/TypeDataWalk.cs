// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

// Port of native DacDbiInterfaceImpl::TypeDataWalk
//
// Walks the flattened DebuggerIPCE_TypeArgData[] tree that the right side built in
// CordbType::GatherTypeData and produces an ITypeHandle for the loaded representation
// (exact, or canonical when generic code-sharing collapses reference type-args to
// System.__Canon and value type-args to their canonical form).
//
internal ref struct TypeDataWalk
{
    private readonly Target _target;
    private readonly IRuntimeTypeSystem _rts;
    private readonly ITypeHandle _canonTh;
    private ReadOnlySpan<DebuggerIPCE_TypeArgData> _remaining;

    public TypeDataWalk(Target target, IRuntimeTypeSystem rts, ITypeHandle canonTh, ReadOnlySpan<DebuggerIPCE_TypeArgData> data)
    {
        _target = target;
        _rts = rts;
        _canonTh = canonTh;
        _remaining = data;
    }

    // Pop a single node from the head of the list, or return false if exhausted.
    private bool TryReadOne(out DebuggerIPCE_TypeArgData node)
    {
        if (_remaining.IsEmpty)
        {
            node = default;
            return false;
        }
        node = _remaining[0];
        _remaining = _remaining.Slice(1);
        return true;
    }

    // Skip a single node and all of its descendants.
    private void Skip()
    {
        if (TryReadOne(out DebuggerIPCE_TypeArgData node))
        {
            uint n = DacDbiImpl.ReadLittleEndian(node.numTypeArgs);
            for (uint i = 0; i < n; i++)
                Skip();
        }
    }

    public ITypeHandle? ReadLoadedTypeHandle()
    {
        if (!TryReadOne(out DebuggerIPCE_TypeArgData node))
            return null;

        CorElementType et = (CorElementType)DacDbiImpl.ReadLittleEndian(node.data.elementType);
        switch (et)
        {
            case CorElementType.Array:
            case CorElementType.SzArray:
                return ArrayTypeArg(in node);

            case CorElementType.Ptr:
            case CorElementType.Byref:
                return PtrOrByRefTypeArg(in node);

            case CorElementType.Class:
            case CorElementType.ValueType:
                {
                    ulong vmAssembly = DacDbiImpl.ReadLittleEndian(node.data.ClassTypeData_vmAssembly);
                    uint metadataToken = DacDbiImpl.ReadLittleEndian(node.data.ClassTypeData_metadataToken);
                    return ReadLoadedInstantiation(vmAssembly, metadataToken, DacDbiImpl.ReadLittleEndian(node.numTypeArgs));
                }

            case CorElementType.FnPtr:
                return FnPtrTypeArg(in node);

            default:
                return _rts.GetPrimitiveType(et);
        }
    }

    // Read a single type argument in canonicalization-aware fashion.
    private ITypeHandle? ReadLoadedTypeArg()
    {
        if (!TryReadOne(out DebuggerIPCE_TypeArgData node))
            return null;

        CorElementType et = (CorElementType)DacDbiImpl.ReadLittleEndian(node.data.elementType);
        switch (et)
        {
            case CorElementType.Ptr:
                return PtrOrByRefTypeArg(in node);

            case CorElementType.Class:
            case CorElementType.ValueType:
                return ClassTypeArg(in node);

            case CorElementType.FnPtr:
                return FnPtrTypeArg(in node);

            default:
                return ObjRefOrPrimitiveTypeArg(in node, et);
        }
    }

    // Read an instantiation and ask the runtime-type-system for the loaded handle.
    private ITypeHandle? ReadLoadedInstantiation(ulong vmAssembly, uint metadataToken, uint nTypeArgs)
    {
        ITypeHandle? typeDef = TryLookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);
        if (typeDef is null)
            return null;

        if (nTypeArgs == 0)
            return typeDef;

        ImmutableArray<ITypeHandle?>.Builder builder = ImmutableArray.CreateBuilder<ITypeHandle?>((int)nTypeArgs);
        for (uint i = 0; i < nTypeArgs; i++)
        {
            ITypeHandle? th = ReadLoadedTypeArg();
            if (th is null)
                return null;
            builder.Add(th);
        }

        return _rts.GetConstructedType(typeDef, CorElementType.GenericInst, 0, builder.MoveToImmutable());
    }

    private ITypeHandle? ArrayTypeArg(in DebuggerIPCE_TypeArgData info)
    {
        ITypeHandle? elem = ReadLoadedTypeArg();
        if (elem is null)
            return null;
        CorElementType et = (CorElementType)DacDbiImpl.ReadLittleEndian(info.data.elementType);
        int rank = (int)DacDbiImpl.ReadLittleEndian(info.data.ArrayTypeData_arrayRank);
        return _rts.GetConstructedType(elem, et, rank, ImmutableArray<ITypeHandle?>.Empty);
    }

    private ITypeHandle? PtrOrByRefTypeArg(in DebuggerIPCE_TypeArgData info)
    {
        ITypeHandle? referent = ReadLoadedTypeArg();
        if (referent is null)
            return null;
        CorElementType et = (CorElementType)DacDbiImpl.ReadLittleEndian(info.data.elementType);
        return _rts.GetConstructedType(referent, et, 0, ImmutableArray<ITypeHandle?>.Empty);
    }

    // A generic reference type collapses to System.__Canon
    // (and its type arguments are skipped); a value-type instantiation is recursively
    // resolved.
    private ITypeHandle? ClassTypeArg(in DebuggerIPCE_TypeArgData info)
    {
        ulong vmAssembly = DacDbiImpl.ReadLittleEndian(info.data.ClassTypeData_vmAssembly);
        uint metadataToken = DacDbiImpl.ReadLittleEndian(info.data.ClassTypeData_metadataToken);
        uint numTypeArgs = DacDbiImpl.ReadLittleEndian(info.numTypeArgs);
        CorElementType et = (CorElementType)DacDbiImpl.ReadLittleEndian(info.data.elementType);

        ITypeHandle? typeDef = TryLookupTypeDefOrRefInAssembly(vmAssembly, metadataToken);

        if ((typeDef is not null && _rts.IsValueType(typeDef)) || et == CorElementType.ValueType)
        {
            return ReadLoadedInstantiation(vmAssembly, metadataToken, numTypeArgs);
        }
        else
        {
            for (uint i = 0; i < numTypeArgs; i++)
                Skip();
            return _canonTh;
        }
    }

    private ITypeHandle? FnPtrTypeArg(in DebuggerIPCE_TypeArgData info)
    {
        uint numTypeArgs = DacDbiImpl.ReadLittleEndian(info.numTypeArgs);
        ImmutableArray<ITypeHandle?>.Builder builder = ImmutableArray.CreateBuilder<ITypeHandle?>((int)numTypeArgs);
        for (uint i = 0; i < numTypeArgs; i++)
        {
            ITypeHandle? th = ReadLoadedTypeArg();
            if (th is null)
                return null;
            builder.Add(th);
        }

        // Non-default calling conventions are not supported (matches the exact-handle path).
        return _rts.GetConstructedType(null, CorElementType.FnPtr, 0, builder.MoveToImmutable());
    }

    private ITypeHandle ObjRefOrPrimitiveTypeArg(in DebuggerIPCE_TypeArgData info, CorElementType elementType)
    {
        // Skip any children: they are part of a reference-typed argument that canonicalizes to __Canon.
        uint numTypeArgs = DacDbiImpl.ReadLittleEndian(info.numTypeArgs);
        for (uint i = 0; i < numTypeArgs; i++)
            Skip();

        if (_rts.IsCorElementTypeObjRef(elementType))
            return _canonTh;
        return _rts.GetPrimitiveType(elementType);
    }

    private ITypeHandle? TryLookupTypeDefOrRefInAssembly(ulong vmAssembly, uint metadataToken)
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
}
