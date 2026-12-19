// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using Microsoft.Diagnostics.DataContractReader.RuntimeTypeSystemHelpers;
using Microsoft.Diagnostics.DataContractReader.Data;
using System.Reflection.Metadata;
using System.Collections.Immutable;
using System.Reflection;

namespace Microsoft.Diagnostics.DataContractReader.Contracts;

internal partial struct RuntimeTypeSystem_1 : IRuntimeTypeSystem
{
    private const int TYPE_MASK_OFFSET = 27; // offset of type in field desc flags2
    private readonly Target _target;
    private readonly CachedValue<TargetPointer> _freeObjectMethodTablePointer;
    private readonly CachedValue<TargetPointer> _objectMethodTablePointer;
    private readonly CachedValue<TargetPointer> _continuationMethodTablePointer;
    private readonly CachedValue<TargetPointer> _continuationSingletonEEClassPointer;
    private readonly CachedValue<TargetPointer> _multicastDelegateMethodTablePointer;
    private readonly ulong _methodDescAlignment;
    private readonly TypeValidation _typeValidation;
    private readonly MethodValidation _methodValidation;

    // TODO(cdac): we mutate this dictionary - copies of the RuntimeTypeSystem_1 struct share this instance.
    // If we need to invalidate our view of memory, we should clear this dictionary.
    private readonly Dictionary<TargetPointer, MethodTable> _methodTables = new();
    private readonly Dictionary<TargetPointer, MethodDesc> _methodDescs = new();
    private readonly Dictionary<TypeKey, ITypeHandle> _typeHandles = new();
    // Interns TargetTypeHandle instances per address so repeated GetTypeHandle calls
    // (a hot entrypoint for signature decoding, object/type inspection, etc.) don't
    // allocate a new handle each time.
    private readonly Dictionary<TargetPointer, TargetTypeHandle> _targetTypeHandles = new();

    public void Flush(FlushScope scope)
    {
        _freeObjectMethodTablePointer.Clear();
        _objectMethodTablePointer.Clear();
        _continuationMethodTablePointer.Clear();
        _continuationSingletonEEClassPointer.Clear();
        _multicastDelegateMethodTablePointer.Clear();
        _methodTables.Clear();
        _methodDescs.Clear();
        _typeHandles.Clear();
        _targetTypeHandles.Clear();
    }

    private TargetTypeHandle GetOrCreateTargetTypeHandle(TargetPointer address)
    {
        if (!_targetTypeHandles.TryGetValue(address, out TargetTypeHandle? handle))
        {
            handle = new TargetTypeHandle(address);
            _targetTypeHandles[address] = handle;
        }
        return handle;
    }

    internal struct MethodTable
    {
        internal MethodTableFlags_1 Flags { get; }
        internal ushort NumInterfaces { get; }
        internal ushort NumVirtuals { get; }
        internal TargetPointer ParentMethodTable { get; }
        internal TargetPointer Module { get; }
        internal TargetPointer EEClassOrCanonMT { get; }
        internal TargetPointer PerInstInfo { get; }
        internal TargetPointer AuxiliaryData { get; }
        internal MethodTable(Data.MethodTable data)
        {
            Flags = new MethodTableFlags_1
            {
                MTFlags = data.MTFlags,
                MTFlags2 = data.MTFlags2,
                BaseSize = data.BaseSize,
            };
            NumInterfaces = data.NumInterfaces;
            NumVirtuals = data.NumVirtuals;
            EEClassOrCanonMT = data.EEClassOrCanonMT;
            Module = data.Module;
            ParentMethodTable = data.ParentMethodTable;
            PerInstInfo = data.PerInstInfo;
            AuxiliaryData = data.AuxiliaryData;
        }

        // this MethodTable is a canonical MethodTable if its EEClassOrCanonMT is an EEClass
        internal bool IsCanonMT => MethodTableFlags_1.GetEEClassOrCanonMTBits(EEClassOrCanonMT) == MethodTableFlags_1.EEClassOrCanonMTBits.EEClass;
    }

    private readonly struct TypeKey : IEquatable<TypeKey>
    {
        public TypeKey(ITypeHandle? typeHandle, CorElementType elementType, int rank, ImmutableArray<ITypeHandle?> typeArgs, SignatureCallingConvention callConv = SignatureCallingConvention.Default)
        {
            TypeHandle = typeHandle;
            ElementType = elementType;
            Rank = rank;
            TypeArgs = typeArgs;
            CallConv = callConv;
        }
        public ITypeHandle? TypeHandle { get; }
        public CorElementType ElementType { get; }
        public int Rank { get; }
        public ImmutableArray<ITypeHandle?> TypeArgs { get; }
        public SignatureCallingConvention CallConv { get; }

        public bool Equals(TypeKey other)
        {
            if (ElementType != other.ElementType || Rank != other.Rank || CallConv != other.CallConv || TypeArgs.Length != other.TypeArgs.Length || !ReferenceEquals(TypeHandle, other.TypeHandle))
                return false;
            for (int i = 0; i < TypeArgs.Length; i++)
            {
                if (!ReferenceEquals(TypeArgs[i], other.TypeArgs[i]))
                    return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is TypeKey other && Equals(other);

        public override int GetHashCode()
        {
            int typeHandleHash = TypeHandle is null ? 0 : RuntimeHelpers.GetHashCode(TypeHandle);
            int hash = HashCode.Combine(typeHandleHash, (int)ElementType, Rank, (int)CallConv);
            foreach (ITypeHandle? th in TypeArgs)
            {
                hash = HashCode.Combine(hash, th is null ? 0 : RuntimeHelpers.GetHashCode(th));
            }
            return hash;
        }
    }

    // Low order bits of ITypeHandle address.
    // If the low bits contain a 2, then it is a TypeDesc
    [Flags]
    internal enum TypeHandleBits
    {
        MethodTable = 0,
        TypeDesc = 2,
        ValidMask = 2,
    }

    internal enum InstantiatedMethodDescFlags2 : ushort
    {
        KindMask = 0x07,
        GenericMethodDefinition = 0x01,
        UnsharedMethodInstantiation = 0x02,
        SharedMethodInstantiation = 0x03,
        WrapperStubWithInstantiations = 0x04,
    }

    [Flags]
    internal enum DynamicMethodDescExtendedFlags : uint
    {
        IsLCGMethod = 0x00004000,
        IsILStub = 0x00008000,
        IsDiagnosticsHidden = 0x00020000,
        ILStubTypeMask = 0x000007FF,
    }

    [Flags]
    internal enum AsyncMethodFlags_1 : uint
    {
        None = 0,
        AsyncCall = 0x1,
        IsAsyncVariant = 0x4,
        Thunk = 0x10,
        ReturnDroppingThunk = 0x20,
        CovariantForwardingThunk = 0x40,
    }

    [Flags]
    internal enum ILStubType : uint
    {
        StubPInvokeVarArg = 0x4,
        StubCLRToCOMInterop = 0x6,
    }

    // on MethodDescChunk.FlagsAndTokenRange
    [Flags]
    internal enum MethodDescChunkFlags : ushort
    {
        // Has this chunk had its methods been determined eligible for tiered compilation or not
        DeterminedIsEligibleForTieredCompilation = 0x4000,
        // Is this chunk associated with a LoaderModule directly? If this flag is set, then the LoaderModule pointer is placed at the end of the chunk.
        LoaderModuleAttachedToChunk = 0x8000,
    }

    internal enum MethodTableAuxiliaryFlags : uint
    {
        Initialized = 0x0001,
        IsInitError = 0x0100,
        IsNotFullyLoaded = 0x0040,
    }

    internal enum TypeDescFlags : uint
    {
        IsNotFullyLoaded = 0x00001000,
    }

    internal enum FieldDescFlags1 : uint
    {
        TokenMask = 0xffffff,
        IsStatic = 0x1000000,
        IsThreadStatic = 0x2000000,
        IsRVA = 0x4000000,
    }

    internal enum FieldDescFlags2 : uint
    {
        TypeMask = 0xf8000000,
        OffsetMask = 0x07ffffff,
    }

    internal struct MethodDesc
    {
        private readonly Data.MethodDesc _desc;
        private readonly Data.MethodDescChunk _chunk;
        private readonly Target _target;

        internal TargetPointer Address { get; init; }

        internal TargetPointer ChunkAddress { get; init; }

        internal MethodDesc(Target target, TargetPointer methodDescPointer, Data.MethodDesc desc, TargetPointer methodDescChunkAddress, Data.MethodDescChunk chunk)
        {
            _target = target;
            _desc = desc;
            _chunk = chunk;
            ChunkAddress = methodDescChunkAddress;
            Address = methodDescPointer;

            Token = ComputeToken(target, desc, chunk);
            Size = ComputeSize(target, desc);
        }

        public TargetPointer MethodTable => _chunk.MethodTable;
        public ushort Slot => _desc.Slot;
        public uint Token { get; }
        public uint Size { get; }

        private static uint ComputeToken(Target target, Data.MethodDesc desc, Data.MethodDescChunk chunk)
        {
            int tokenRemainderBitCount = target.ReadGlobal<byte>(Constants.Globals.MethodDescTokenRemainderBitCount);
            int tokenRangeBitCount = EcmaMetadataUtils.RowIdBitCount - tokenRemainderBitCount;
            uint allRidBitsSet = EcmaMetadataUtils.RIDMask;
            uint tokenRemainderMask = allRidBitsSet >> tokenRangeBitCount;
            uint tokenRangeMask = allRidBitsSet >> tokenRemainderBitCount;

            uint tokenRemainder = (uint)(desc.Flags3AndTokenRemainder & tokenRemainderMask);
            uint tokenRange = ((uint)(chunk.FlagsAndTokenRange & tokenRangeMask)) << tokenRemainderBitCount;
            return EcmaMetadataUtils.CreateMethodDef(tokenRange | tokenRemainder);
        }

        private static uint ComputeSize(Target target, Data.MethodDesc desc)
        {
            // See s_ClassificationSizeTable in method.cpp in the runtime for how the size is determined based on the method classification and flags.
            uint baseSize;
            switch ((MethodClassification)(desc.Flags & (ushort)MethodDescFlags_1.MethodDescFlags.ClassificationMask))
            {
                case MethodClassification.IL:
                    baseSize = Data.MethodDesc.GetSize(target);
                    break;
                case MethodClassification.FCall:
                    baseSize = Data.FCallMethodDesc.GetSize(target);
                    break;
                case MethodClassification.PInvoke:
                    baseSize = Data.PInvokeMethodDesc.GetSize(target);
                    break;
                case MethodClassification.EEImpl:
                    baseSize = Data.EEImplMethodDesc.GetSize(target);
                    break;
                case MethodClassification.Array:
                    baseSize = Data.ArrayMethodDesc.GetSize(target);
                    break;
                case MethodClassification.Instantiated:
                    baseSize = Data.InstantiatedMethodDesc.GetSize(target);
                    break;
                case MethodClassification.ComInterop:
                    baseSize = Data.CLRToCOMCallMethodDesc.GetSize(target);
                    break;
                case MethodClassification.Dynamic:
                    baseSize = Data.DynamicMethodDesc.GetSize(target);
                    break;
                default:
                    throw new InvalidOperationException("Invalid method classification");
            }

            MethodDescFlags_1.MethodDescFlags flags = (MethodDescFlags_1.MethodDescFlags)desc.Flags;
            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot))
                baseSize += Data.NonVtableSlot.GetSize(target);

            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasMethodImpl))
                baseSize += Data.MethodImpl.GetSize(target);

            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot))
                baseSize += Data.NativeCodeSlot.GetSize(target);

            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData))
                baseSize += Data.AsyncMethodData.GetSize(target);

            return baseSize;
        }

        public MethodClassification Classification => (MethodClassification)((int)_desc.Flags & (int)MethodDescFlags_1.MethodDescFlags.ClassificationMask);

        private bool HasFlags(MethodDescFlags_1.MethodDescFlags flags) => (_desc.Flags & (ushort)flags) != 0;
        private bool HasFlags(MethodDescFlags_1.MethodDescFlags3 flags) => (_desc.Flags3AndTokenRemainder & (ushort)flags) != 0;
        internal bool HasFlags(MethodDescChunkFlags flags) => (_chunk.FlagsAndTokenRange & (ushort)flags) != 0;

        public bool IsEligibleForTieredCompilation => HasFlags(MethodDescFlags_1.MethodDescFlags3.IsEligibleForTieredCompilation);


        public bool IsUnboxingStub => HasFlags(MethodDescFlags_1.MethodDescFlags3.IsUnboxingStub);

        public TargetPointer CodeData => _desc.CodeData;

        public TargetPointer? GCCoverageInfo => _desc.GCCoverageInfo;

        public bool IsIL => Classification == MethodClassification.IL || Classification == MethodClassification.Instantiated;

        internal bool HasNonVtableSlot => MethodDescOptionalSlots.HasNonVtableSlot(_desc.Flags);
        internal bool HasNativeCodeSlot => MethodDescOptionalSlots.HasNativeCodeSlot(_desc.Flags);
        internal bool HasAsyncMethodData => MethodDescOptionalSlots.HasAsyncMethodData(_desc.Flags);

        internal bool HasStableEntryPoint => HasFlags(MethodDescFlags_1.MethodDescFlags3.HasStableEntryPoint);
        internal bool HasPrecode => HasFlags(MethodDescFlags_1.MethodDescFlags3.HasPrecode);
        internal bool IsStatic => HasFlags(MethodDescFlags_1.MethodDescFlags.Static);

        internal TargetPointer GetAddressOfNonVtableSlot() => MethodDescOptionalSlots.GetAddressOfNonVtableSlot(Address, Classification, _desc.Flags, _target);
        internal TargetPointer GetAddressOfNativeCodeSlot() => MethodDescOptionalSlots.GetAddressOfNativeCodeSlot(Address, Classification, _desc.Flags, _target);
        internal TargetPointer GetAddressOfAsyncMethodData() => MethodDescOptionalSlots.GetAddressOfAsyncMethodData(Address, Classification, _desc.Flags, _target);

        internal bool IsLoaderModuleAttachedToChunk => HasFlags(MethodDescChunkFlags.LoaderModuleAttachedToChunk);

        public ulong SizeOfChunk
        {
            get
            {
                ulong typeSize = Data.MethodDescChunk.GetSize(_target);
                ulong chunkSize = (ulong)(_chunk.Size + 1) * _target.ReadGlobal<ulong>(Constants.Globals.MethodDescAlignment);
                ulong extra = IsLoaderModuleAttachedToChunk ? (ulong)_target.PointerSize : 0;
                return typeSize + chunkSize + extra;
            }
        }

    }

    private enum OptimizationTier_1 : uint
    {
        OptimizationTier0,
        OptimizationTier1,
        OptimizationTier1OSR,
        OptimizationTierOptimized,
        OptimizationTier0Instrumented,
        OptimizationTier1Instrumented,
        OptimizationTierUnknown = 0xFFFFFFFF
    }

    private sealed class InstantiatedMethodDesc : IData<InstantiatedMethodDesc>
    {
        public static InstantiatedMethodDesc Create(Target target, TargetPointer address) => new InstantiatedMethodDesc(target, address);

        private readonly TargetPointer _address;
        private readonly Data.InstantiatedMethodDesc _desc;

        private InstantiatedMethodDesc(Target target, TargetPointer methodDescPointer)
        {
            _address = methodDescPointer;
            RuntimeTypeSystem_1 rts = (RuntimeTypeSystem_1)target.Contracts.RuntimeTypeSystem;
            _desc = target.ProcessedData.GetOrAdd<Data.InstantiatedMethodDesc>(methodDescPointer);

            int numGenericArgs = _desc.NumGenericArgs;
            TargetPointer perInstInfo = _desc.PerInstInfo;
            if ((perInstInfo == TargetPointer.Null) || (numGenericArgs == 0))
            {
                Instantiation = System.Array.Empty<ITypeHandle>();
            }
            else
            {
                Instantiation = new ITypeHandle[numGenericArgs];
                for (int i = 0; i < numGenericArgs; i++)
                {
                    Instantiation[i] = rts.GetTypeHandle(target.ReadPointer(perInstInfo + (ulong)target.PointerSize * (ulong)i));
                }
            }
        }

        private bool HasFlags(InstantiatedMethodDescFlags2 mask, InstantiatedMethodDescFlags2 flags) => (_desc.Flags2 & (ushort)mask) == (ushort)flags;
        internal bool IsWrapperStubWithInstantiations => HasFlags(InstantiatedMethodDescFlags2.KindMask, InstantiatedMethodDescFlags2.WrapperStubWithInstantiations);
        internal bool IsGenericMethodDefinition => HasFlags(InstantiatedMethodDescFlags2.KindMask, InstantiatedMethodDescFlags2.GenericMethodDefinition);
        internal bool HasPerInstInfo => _desc.PerInstInfo != TargetPointer.Null;
        internal bool HasMethodInstantiation => IsGenericMethodDefinition || HasPerInstInfo;
        public ITypeHandle[] Instantiation { get; }
    }

    private sealed class DynamicMethodDesc : IData<DynamicMethodDesc>
    {
        public static DynamicMethodDesc Create(Target target, TargetPointer address) => new DynamicMethodDesc(target, address);

        private readonly TargetPointer _address;
        private readonly Data.DynamicMethodDesc _desc;
        private readonly Data.StoredSigMethodDesc _storedSigDesc;

        private DynamicMethodDesc(Target target, TargetPointer methodDescPointer)
        {
            _address = methodDescPointer;
            _desc = target.ProcessedData.GetOrAdd<Data.DynamicMethodDesc>(methodDescPointer);

            MethodName = _desc.MethodName != TargetPointer.Null
                ? target.ReadUtf8String(_desc.MethodName)
                : string.Empty;

            _storedSigDesc = target.ProcessedData.GetOrAdd<Data.StoredSigMethodDesc>(methodDescPointer);
        }

        public string MethodName { get; }
        public DynamicMethodDescExtendedFlags ExtendedFlags => (DynamicMethodDescExtendedFlags)_storedSigDesc.ExtendedFlags;

        public bool IsDynamicMethod => ExtendedFlags.HasFlag(DynamicMethodDescExtendedFlags.IsLCGMethod);
        public bool IsILStub => ExtendedFlags.HasFlag(DynamicMethodDescExtendedFlags.IsILStub);
        public ILStubType ILStubType => (ILStubType)(ExtendedFlags & DynamicMethodDescExtendedFlags.ILStubTypeMask);
        public bool IsCLRToCOMStub => ILStubType == ILStubType.StubCLRToCOMInterop;
        public bool IsPInvokeVarArgStub => ILStubType == ILStubType.StubPInvokeVarArg;
        public bool HasMDContextArg => IsCLRToCOMStub || IsPInvokeVarArgStub;
    }

    private sealed class StoredSigMethodDesc : IData<StoredSigMethodDesc>
    {
        public static StoredSigMethodDesc Create(Target target, TargetPointer address) => new StoredSigMethodDesc(target, address);

        public byte[] Signature { get; }
        private StoredSigMethodDesc(Target target, TargetPointer methodDescPointer)
        {
            Data.StoredSigMethodDesc storedSigMethodDesc = target.ProcessedData.GetOrAdd<Data.StoredSigMethodDesc>(methodDescPointer);
            Signature = new byte[storedSigMethodDesc.cSig];
            target.ReadBuffer(storedSigMethodDesc.Sig, Signature.AsSpan());
        }
    }

    internal RuntimeTypeSystem_1(Target target)
    {
        _target = target;
        _freeObjectMethodTablePointer = new(() => target.ReadPointer(target.ReadGlobalPointer(Constants.Globals.FreeObjectMethodTable)));
        _objectMethodTablePointer = new(() => target.ReadPointer(target.ReadGlobalPointer(Constants.Globals.ObjectMethodTable)));
        _continuationMethodTablePointer = new(() => target.ReadPointer(target.ReadGlobalPointer(Constants.Globals.ContinuationMethodTable)));
        _continuationSingletonEEClassPointer = new(() => target.ReadPointer(target.ReadGlobalPointer(Constants.Globals.ContinuationSingletonEEClass)));
        _multicastDelegateMethodTablePointer = new(() => target.ReadPointer(target.ReadGlobalPointer(Constants.Globals.MulticastDelegateMethodTable)));
        _methodDescAlignment = target.ReadGlobal<ulong>(Constants.Globals.MethodDescAlignment);
        _typeValidation = new TypeValidation(target, _continuationMethodTablePointer, _continuationSingletonEEClassPointer);
        _methodValidation = new MethodValidation(target, _methodDescAlignment);
        _methodValidation.SetMethodTableQueries(new NonValidatedMethodTableQueries(this));
    }

    internal TargetPointer FreeObjectMethodTablePointer => _freeObjectMethodTablePointer;
    internal TargetPointer ObjectMethodTablePointer => _objectMethodTablePointer;
    internal TargetPointer ContinuationMethodTablePointer => _continuationMethodTablePointer;
    internal TargetPointer ContinuationSingletonEEClassPointer => _continuationSingletonEEClassPointer;

    internal ulong MethodDescAlignment => _methodDescAlignment;

    public ITypeHandle GetTypeHandle(TargetPointer typeHandlePointer)
    {
        TypeHandleBits addressLowBits = (TypeHandleBits)((ulong)typeHandlePointer & ((ulong)_target.PointerSize - 1));

        if ((addressLowBits != TypeHandleBits.MethodTable) && (addressLowBits != TypeHandleBits.TypeDesc))
        {
            throw new ArgumentException("Invalid type handle pointer", nameof(typeHandlePointer));
        }

        // if we already validated this address, return a handle
        if (_methodTables.ContainsKey(typeHandlePointer))
        {
            return GetOrCreateTargetTypeHandle(typeHandlePointer);
        }

        // Check for a TypeDesc
        if (addressLowBits == TypeHandleBits.TypeDesc)
        {
            // This is a TypeDesc
            return GetOrCreateTargetTypeHandle(typeHandlePointer);
        }

        TargetPointer methodTablePointer = typeHandlePointer;

        // Check if we cached the underlying data already
        if (_target.ProcessedData.TryGet(methodTablePointer, out Data.MethodTable? methodTableData))
        {
            // we already cached the data, we must have validated the address, create the representation struct for our use
            MethodTable trustedMethodTable = new MethodTable(methodTableData);
            _ = _methodTables.TryAdd(methodTablePointer, trustedMethodTable);
            return GetOrCreateTargetTypeHandle(methodTablePointer);
        }

        // If it's the free object method table, we trust it to be valid
        if (methodTablePointer == FreeObjectMethodTablePointer)
        {
            Data.MethodTable freeObjectMethodTableData = _target.ProcessedData.GetOrAdd<Data.MethodTable>(methodTablePointer);
            MethodTable trustedMethodTable = new MethodTable(freeObjectMethodTableData);
            _ = _methodTables.TryAdd(methodTablePointer, trustedMethodTable);
            return GetOrCreateTargetTypeHandle(methodTablePointer);
        }

        // Otherwise, get ready to validate
        if (!_typeValidation.TryValidateMethodTablePointer(methodTablePointer))
        {
            throw new ArgumentException("Invalid method table pointer", nameof(typeHandlePointer));
        }
        // ok, we validated it, cache the data and add the MethodTable_1 struct to the dictionary
        Data.MethodTable trustedMethodTableData = _target.ProcessedData.GetOrAdd<Data.MethodTable>(methodTablePointer);
        MethodTable trustedMethodTableF = new MethodTable(trustedMethodTableData);
        _ = _methodTables.TryAdd(methodTablePointer, trustedMethodTableF);
        return GetOrCreateTargetTypeHandle(methodTablePointer);
    }
    public TargetPointer GetModule(ITypeHandle typeHandle)
    {
        if (typeHandle.IsMethodTable())
        {
            return _methodTables[typeHandle.Address].Module;
        }
        else if (typeHandle.IsTypeDesc())
        {
            if (HasTypeParam(typeHandle))
            {
                return GetModule(GetTypeParam(typeHandle));
            }
            else if (IsGenericVariable(typeHandle, out TargetPointer genericParamModule, out _, out _))
            {
                return genericParamModule;
            }
            else
            {
                System.Diagnostics.Debug.Assert(IsFunctionPointer(typeHandle, out _, out _));
                return TargetPointer.Null;
            }
        }
        else
        {
            return TargetPointer.Null;
        }
    }
    public TargetPointer GetCanonicalMethodTable(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? TargetPointer.Null : GetClassData(typeHandle).MethodTable;
    public bool IsCanonicalMethodTable(ITypeHandle typeHandle) => typeHandle.IsMethodTable() && _methodTables[typeHandle.Address].IsCanonMT;
    public TargetPointer GetParentMethodTable(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? TargetPointer.Null : _methodTables[typeHandle.Address].ParentMethodTable;

    public uint GetBaseSize(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (uint)0 : _methodTables[typeHandle.Address].Flags.BaseSize;

    public uint GetNumInstanceFieldBytes(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (uint)0 : _methodTables[typeHandle.Address].Flags.BaseSize - GetClassData(typeHandle).BaseSizePadding;

    public uint GetComponentSize(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (uint)0 : _methodTables[typeHandle.Address].Flags.ComponentSize;

    private TargetPointer GetClassPointer(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return TargetPointer.Null;
        MethodTable methodTable = _methodTables[typeHandle.Address];
        switch (MethodTableFlags_1.GetEEClassOrCanonMTBits(methodTable.EEClassOrCanonMT))
        {
            case MethodTableFlags_1.EEClassOrCanonMTBits.EEClass:
                return methodTable.EEClassOrCanonMT;
            case MethodTableFlags_1.EEClassOrCanonMTBits.CanonMT:
                TargetPointer canonMTPtr = MethodTableFlags_1.UntagEEClassOrCanonMT(methodTable.EEClassOrCanonMT);
                ITypeHandle canonMTHandle = GetTypeHandle(canonMTPtr);
                MethodTable canonMT = _methodTables[canonMTHandle.Address];
                return canonMT.EEClassOrCanonMT; // canonical method table EEClassOrCanonMT is always EEClass
            default:
                throw new InvalidOperationException();
        }
    }

    public bool TryGetSystemVAmd64EightByteClassification(ITypeHandle typeHandle, out SystemVAmd64EightByteClassification classification)
    {
        classification = default;

        TargetPointer eeClassPtr = GetClassPointer(typeHandle);
        if (eeClassPtr == TargetPointer.Null)
            return false;

        Data.EEClass eeClass = _target.ProcessedData.GetOrAdd<Data.EEClass>(eeClassPtr);
        if (eeClass.OptionalFields == TargetPointer.Null)
            return false;

        Data.EEClassOptionalFields optFields = _target.ProcessedData.GetOrAdd<Data.EEClassOptionalFields>(eeClass.OptionalFields);
        if (optFields.EightByteRegistersInfo is not Data.SystemVEightByteRegistersInfo info || info.NumEightBytes == 0)
            return false;

        // The underlying data only stores two eightbyte slots
        // (CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS). Treat a corrupted / out-of-range
        // count as "no classification" so consumers can't read beyond the two stored slots.
        if (info.NumEightBytes > 2)
            return false;

        SystemVAmd64EightByte first = new((SystemVAmd64Classification)info.EightByteClassification0, info.EightByteSize0);
        SystemVAmd64EightByte? second = info.NumEightBytes > 1
            ? new SystemVAmd64EightByte((SystemVAmd64Classification)info.EightByteClassification1, info.EightByteSize1)
            : null;

        classification = new SystemVAmd64EightByteClassification(first, second);
        return true;
    }

    // ENREGISTERED_PARAMTYPE_MAXSIZE on RISC-V and LoongArch64.
    private const uint FpStructMaxSize = 16;
    // Reader-side guard against corrupted target data; native FlattenFields has no such limit.
    private const int FpStructMaxNestingDepth = 16;

    public bool TryGetFpStructInRegistersClassification(ITypeHandle typeHandle, out FpStructInRegistersClassification classification)
    {
        classification = default;

        RuntimeInfoArchitecture arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
        if (arch is not (RuntimeInfoArchitecture.RiscV64 or RuntimeInfoArchitecture.LoongArch64))
            return false;

        if (!typeHandle.IsMethodTable() || GetNumInstanceFieldBytes(typeHandle) > FpStructMaxSize)
            return false;

        FpStructField[] fields = new FpStructField[2];
        int count = 0;
        if (!FlattenFpStructFields(typeHandle, 0, fields, ref count, 0))
            return false;

        if (count == 0 || (!fields[0].IsFloatingPoint && (count == 1 || !fields[1].IsFloatingPoint)))
            return false; // no floating-point fields

        if (count == 2 && fields[0].Offset > fields[1].Offset)
            (fields[0], fields[1]) = (fields[1], fields[0]);

        classification = new FpStructInRegistersClassification(fields[0], count == 2 ? fields[1] : null);
        return true;
    }

    // Mirrors FlattenFields (managed layout) in src/coreclr/vm/methodtable.cpp.
    private bool FlattenFpStructFields(ITypeHandle typeHandle, uint structOffset, FpStructField[] fields, ref int count, int depth)
    {
        if (depth >= FpStructMaxNestingDepth)
            return false;

        IRuntimeTypeSystem rts = this;
        int elementIndex = count;
        int numFields = 0;
        uint occupiedBytesMap = 0;
        CorElementType lastFieldType = default;
        uint lastFieldOffset = 0;
        uint lastFieldSize = 0;
        foreach (TargetPointer fd in rts.GetFieldDescList(typeHandle))
        {
            if (rts.IsFieldDescStatic(fd))
                continue;
            numFields++;

            CorElementType type = rts.GetFieldDescType(fd);
            uint fieldOffset = rts.GetFieldDescOffset(fd, null);
            ITypeHandle? nested = null;
            uint size;
            if (type == CorElementType.ValueType)
            {
                nested = rts.GetFieldDescApproxTypeHandle(fd);
                if (nested is null || !nested.IsMethodTable())
                    return false;
                size = GetNumInstanceFieldBytes(nested);
            }
            else
            {
                size = GetFpStructPrimitiveFieldSize(type);
                if (size == 0)
                    return false;
            }

            uint startOffset = structOffset + fieldOffset;
            uint endOffset = startOffset + size;
            if (endOffset > FpStructMaxSize)
                return false;

            uint fieldOccupation = (~0u << (int)startOffset) ^ (~0u << (int)endOffset);
            if ((occupiedBytesMap & fieldOccupation) != 0)
                return false; // fields overlap, treat as union
            occupiedBytesMap |= fieldOccupation;

            lastFieldType = type;
            lastFieldOffset = fieldOffset;
            lastFieldSize = size;

            if (nested is not null)
            {
                if (!FlattenFpStructFields(nested, startOffset, fields, ref count, depth + 1))
                    return false;
            }
            else if (size <= (uint)_target.PointerSize)
            {
                if (count >= 2)
                    return false; // too many fields
                fields[count++] = new FpStructField(type is CorElementType.R4 or CorElementType.R8, (byte)size, startOffset);
            }
            else
            {
                return false; // field is too big
            }
        }

        // Mirrors HasImpliedRepeatedFields: inline arrays, and fixed buffers (a single primitive or value-type
        // field at offset 0 of a type with layout whose size is a multiple of the field size).
        Data.EEClass eeClass = GetClassData(typeHandle);
        bool hasImpliedRepeatedFields = eeClass.IsInlineArray
            || (numFields == 1
                && (IsCorPrimitiveType(lastFieldType) || lastFieldType == CorElementType.ValueType)
                && lastFieldOffset == 0
                && eeClass.HasLayout
                && lastFieldSize != 0
                && GetNumInstanceFieldBytes(typeHandle) % lastFieldSize == 0);
        if (!hasImpliedRepeatedFields)
            return true;

        if (numFields != 1 || lastFieldSize == 0)
            return false;

        uint numElements = GetNumInstanceFieldBytes(typeHandle) / lastFieldSize;
        int fieldsPerElement = count - elementIndex;
        if (fieldsPerElement == 0)
        {
            // Only InlineArrays can have an empty struct element type; such arrays use the integer calling convention.
            return !eeClass.IsInlineArray;
        }

        if (numElements > 2)
            return false; // array has too many elements

        if (numElements == 2)
        {
            if (count + fieldsPerElement > 2)
                return false; // array has too many fields per element

            FpStructField element = fields[elementIndex];
            uint startOffset = element.Offset + element.Size;
            uint endOffset = startOffset + element.Size;
            uint fieldOccupation = (~0u << (int)startOffset) ^ (~0u << (int)endOffset);
            if ((occupiedBytesMap & fieldOccupation) != 0)
                return false; // duplicated array element overlaps with other fields

            fields[count++] = element with { Offset = startOffset };
        }

        return true;
    }

    // Mirrors CorTypeInfo::Size_NoThrow for the element types FlattenFields can encounter outside value types.
    private uint GetFpStructPrimitiveFieldSize(CorElementType type)
        => type switch
        {
            CorElementType.Boolean or CorElementType.I1 or CorElementType.U1 => 1,
            CorElementType.Char or CorElementType.I2 or CorElementType.U2 => 2,
            CorElementType.I4 or CorElementType.U4 or CorElementType.R4 => 4,
            CorElementType.I8 or CorElementType.U8 or CorElementType.R8 => 8,
            CorElementType.I or CorElementType.U or CorElementType.Ptr or CorElementType.FnPtr
                or CorElementType.Class or CorElementType.Object or CorElementType.String
                or CorElementType.Array or CorElementType.SzArray or CorElementType.Byref => (uint)_target.PointerSize,
            _ => 0,
        };

    // Mirrors CorTypeInfo::IsPrimitiveType_NoThrow.
    private static bool IsCorPrimitiveType(CorElementType type)
        => (type >= CorElementType.Boolean && type <= CorElementType.R8)
            || type == CorElementType.I
            || type == CorElementType.U;

    // only called on validated method tables, so we don't need to re-validate the EEClass
    private Data.EEClass GetClassData(ITypeHandle typeHandle)
    {
        TargetPointer clsPtr = GetClassPointer(typeHandle);
        return _target.ProcessedData.GetOrAdd<Data.EEClass>(clsPtr);
    }


    public bool IsFreeObjectMethodTable(ITypeHandle typeHandle) => FreeObjectMethodTablePointer == typeHandle.Address;

    public bool IsObject(ITypeHandle typeHandle) => ObjectMethodTablePointer != TargetPointer.Null && ObjectMethodTablePointer == typeHandle.Address;

    public bool IsString(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.IsString;

    public bool IsCorElementTypeObjRef(CorElementType elementType)
        => elementType is CorElementType.Class
            or CorElementType.Object
            or CorElementType.String
            or CorElementType.Array
            or CorElementType.SzArray;

    public TargetPointer GetWellKnownMethodTable(WellKnownMethodTable kind)
    {
        string globalName = kind switch
        {
            WellKnownMethodTable.Object => Constants.Globals.ObjectMethodTable,
            WellKnownMethodTable.String => Constants.Globals.StringMethodTable,
            WellKnownMethodTable.Array => Constants.Globals.ObjectArrayMethodTable,
            WellKnownMethodTable.Exception => Constants.Globals.ExceptionMethodTable,
            WellKnownMethodTable.Free => Constants.Globals.FreeObjectMethodTable,
            WellKnownMethodTable.Canon => Constants.Globals.CanonMethodTable,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        if (!_target.TryReadGlobalPointer(globalName, out TargetPointer? ptrPtr) || ptrPtr is null)
            return TargetPointer.Null;
        if (!_target.TryReadPointer(ptrPtr.Value, out TargetPointer value))
            return TargetPointer.Null;
        return value;
    }

    public bool ContainsGCPointers(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.ContainsGCPointers;
    public bool IsByRefLike(ITypeHandle typeHandle) => typeHandle.IsMethodTable() && _methodTables[typeHandle.Address].Flags.IsByRefLike;
    public bool IsInlineArray(ITypeHandle typeHandle) => typeHandle.IsMethodTable() && GetClassData(typeHandle).IsInlineArray;

    private bool IsFeatureHfaTarget(out RuntimeInfoArchitecture arch)
    {
        arch = _target.Contracts.RuntimeInfo.GetTargetArchitecture();
        return arch is RuntimeInfoArchitecture.Arm or RuntimeInfoArchitecture.Arm64;
    }

    public bool TryGetHFAElementSize(ITypeHandle typeHandle, out int elementSize)
    {
        elementSize = 0;

        if (!IsFeatureHfaTarget(out RuntimeInfoArchitecture arch))
            return false;

        if (!typeHandle.IsMethodTable() || !_methodTables[typeHandle.Address].Flags.IsHFA)
            return false;

        // ARM shortcut: no HVA, and RequiresAlign8 encodes the R4-vs-R8 choice
        // (CheckForHFA sets the alignment flag based on the resolved element
        // type). Avoids walking fields.
        if (arch == RuntimeInfoArchitecture.Arm)
        {
            elementSize = _methodTables[typeHandle.Address].Flags.RequiresAlign8 ? 8 : 4;
            return true;
        }

        ITypeHandle current = typeHandle;
        for (int depth = 0; depth < 16; depth++)
        {
            int vectorElem = GetVectorHFAElementSize(current);
            if (vectorElem != 0)
            {
                elementSize = vectorElem;
                return true;
            }

            TargetPointer firstField = TargetPointer.Null;
            foreach (TargetPointer fd in ((IRuntimeTypeSystem)this).GetFieldDescList(current))
            {
                if (((IRuntimeTypeSystem)this).IsFieldDescStatic(fd))
                    continue;
                firstField = fd;
                break;
            }

            if (firstField == TargetPointer.Null)
                return false;

            CorElementType ft = ((IRuntimeTypeSystem)this).GetFieldDescType(firstField);
            switch (ft)
            {
                case CorElementType.R4:
                    elementSize = 4;
                    return true;
                case CorElementType.R8:
                    elementSize = 8;
                    return true;
                case CorElementType.ValueType:
                    ITypeHandle? next = ((IRuntimeTypeSystem)this).GetFieldDescApproxTypeHandle(firstField);
                    if (next is null)
                        return false;
                    current = next;
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    // Mirrors MethodTable::GetVectorHFA in src/coreclr/vm/class.cpp. Any
    // metadata decode failure returns 0 (treated as "not an HVA").
    private int GetVectorHFAElementSize(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable() || !_methodTables[typeHandle.Address].Flags.IsIntrinsicType)
            return 0;

        try
        {
            TargetPointer modulePtr = ((IRuntimeTypeSystem)this).GetModule(typeHandle);
            if (modulePtr == TargetPointer.Null)
                return 0;

            ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
            MetadataReader? reader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle);
            if (reader is null)
                return 0;

            uint typeDefToken = ((IRuntimeTypeSystem)this).GetTypeDefToken(typeHandle);
            if (EcmaMetadataUtils.GetRowId(typeDefToken) == 0)
                return 0;

            EntityHandle handle = (EntityHandle)MetadataTokens.Handle((int)typeDefToken);
            if (handle.Kind != HandleKind.TypeDefinition)
                return 0;

            TypeDefinition typeDef = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
            string className = reader.GetString(typeDef.Name);
            string namespaceName = reader.GetString(typeDef.Namespace);

            int elemSize;
            if (className == "Vector`1" && namespaceName == "System.Numerics")
            {
                elemSize = ((IRuntimeTypeSystem)this).GetNumInstanceFieldBytes(typeHandle) switch
                {
                    8 => 8,
                    16 => 16,
                    _ => 0,
                };
            }
            else if (className == "Vector128`1" && namespaceName == "System.Runtime.Intrinsics")
            {
                elemSize = 16;
            }
            else if (className == "Vector64`1" && namespaceName == "System.Runtime.Intrinsics")
            {
                elemSize = 8;
            }
            else
            {
                return 0;
            }

            if (elemSize == 0)
                return 0;

            ReadOnlySpan<ITypeHandle> instantiation = ((IRuntimeTypeSystem)this).GetInstantiation(typeHandle);
            if (instantiation.Length < 1)
                return 0;

            CorElementType argType = ((IRuntimeTypeSystem)this).GetSignatureCorElementType(instantiation[0]);
            if (!IsCorNumericalType(argType))
                return 0;

            return elemSize;
        }
        catch
        {
            return 0;
        }
    }

    // Mirrors CorIsNumericalType in src/coreclr/inc/cor.h.
    private static bool IsCorNumericalType(CorElementType t)
        => (t >= CorElementType.I1 && t <= CorElementType.R8)
            || t == CorElementType.I
            || t == CorElementType.U;
    public bool RequiresAlign8(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.RequiresAlign8;

    // Mirrors CEEInfo::getClassAlignmentRequirementStatic for managed value types. TypeDesc and
    // native-value-type paths are omitted because the managed signature decoder cannot produce them.
    public int GetClassAlignmentRequirement(ITypeHandle typeHandle)
    {
        int result = _target.PointerSize;
        if (!typeHandle.IsMethodTable())
            return result;

        TargetPointer eeClassPtr = GetClassPointer(typeHandle);
        if (eeClassPtr != TargetPointer.Null)
        {
            Data.EEClass eeClass = _target.ProcessedData.GetOrAdd<Data.EEClass>(eeClassPtr);

            // LayoutInfo aliases unrelated memory unless HasLayout is set.
            if (eeClass.HasLayout)
            {
                Data.EEClassLayoutInfo layoutInfo =
                    _target.ProcessedData.GetOrAdd<Data.LayoutEEClass>(eeClassPtr).LayoutInfo;
                if (layoutInfo.LayoutType == (byte)Data.EEClassLayoutInfo.Type.Sequential || layoutInfo.IsBlittable)
                {
                    result = layoutInfo.AlignmentRequirement;
                }
            }
        }

        // RequiresAlign8 is only set on FEATURE_64BIT_ALIGNMENT targets.
        if (result < 8 && RequiresAlign8(typeHandle))
        {
            result = 8;
        }

        return result;
    }

    public bool IsContinuationWithoutMetadata(ITypeHandle typeHandle) => typeHandle.IsMethodTable()
        && ContinuationMethodTablePointer != TargetPointer.Null
        && _methodTables[typeHandle.Address].ParentMethodTable == ContinuationMethodTablePointer
        && ContinuationSingletonEEClassPointer != TargetPointer.Null
        && GetClassPointer(typeHandle) == ContinuationSingletonEEClassPointer;

    IEnumerable<(uint Offset, uint Size)> IRuntimeTypeSystem.GetGCDescSeries(ITypeHandle typeHandle, uint numComponents)
    {
        if (!typeHandle.IsMethodTable())
            yield break;

        if (!ContainsGCPointers(typeHandle))
            yield break;

        uint baseSize = GetBaseSize(typeHandle);
        uint componentSize = GetComponentSize(typeHandle);
        uint objectSize = baseSize + numComponents * componentSize;

        ulong mtAddress = typeHandle.Address;
        ulong pointerSize = (ulong)_target.PointerSize;

        // Sign-extend NumSeries from native pointer width.
        long numSeries = _target.PointerSize == sizeof(uint)
            ? (long)(int)_target.ReadPointer(mtAddress - pointerSize).Value
            : (long)_target.ReadPointer(mtAddress - pointerSize).Value;
        if (numSeries == 0)
            yield break;

        if (numSeries > 0)
        {
            // Regular series: iterate from highest (closest to MT) to lowest.
            for (ulong i = 0; i < (ulong)numSeries; i++)
            {
                ulong seriesBase = mtAddress - (3 + 2 * i) * pointerSize;
                ulong rawSeriesSize = _target.ReadPointer(seriesBase).Value;
                ulong seriesOffset = _target.ReadPointer(seriesBase + pointerSize).Value;
                yield return ((uint)seriesOffset, (uint)(rawSeriesSize + objectSize));
            }
        }
        else
        {
            long absNumSeries = -numSeries;
            ulong startOffset = _target.ReadPointer(mtAddress - 2 * pointerSize).Value;
            // A split array tags the aligned offset and stores its ordinary row stride above it.
            if ((startOffset & 1) != 0)
                startOffset &= 0xfffe;

            var seriesItems = new (uint Nptrs, uint Skip)[absNumSeries];
            for (long i = 0; i < absNumSeries; i++)
            {
                ulong itemAddress = mtAddress - (3 + (ulong)i) * pointerSize;

                // Read val_serie_item fields individually for endianness safety.
                uint nptrs, skip;
                if (_target.PointerSize == sizeof(uint))
                {
                    nptrs = _target.Read<ushort>(itemAddress);
                    skip = _target.Read<ushort>(itemAddress + sizeof(ushort));
                }
                else
                {
                    nptrs = _target.Read<uint>(itemAddress);
                    skip = _target.Read<uint>(itemAddress + sizeof(uint));
                }

                seriesItems[i] = (nptrs, skip);
            }

            ulong currentOffset = startOffset;
            for (int i = 0; i < numComponents; i++)
            {
                for (long j = 0; j < absNumSeries; j++)
                {
                    if (currentOffset > objectSize - pointerSize)
                        yield break;
                    uint runBytes = seriesItems[j].Nptrs * (uint)pointerSize;
                    yield return ((uint)currentOffset, runBytes);
                    currentOffset += runBytes + seriesItems[j].Skip;
                }
            }
        }
    }

    public bool IsDynamicStatics(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.IsDynamicStatics;
    public ushort GetNumInterfaces(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (ushort)0 : _methodTables[typeHandle.Address].NumInterfaces;

    public uint GetTypeDefToken(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return 0;
        MethodTable methodTable = _methodTables[typeHandle.Address];
        return (uint)(methodTable.Flags.GetTypeDefRid() | ((int)TableIndex.TypeDef << 24));
    }
    public ushort GetNumVtableSlots(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return 0;
        MethodTable methodTable = _methodTables[typeHandle.Address];
        ushort numNonVirtualSlots = methodTable.IsCanonMT ? GetClassData(typeHandle).NumNonVirtualSlots : (ushort)0;
        return checked((ushort)(methodTable.NumVirtuals + numNonVirtualSlots));
    }
    public ushort GetNumMethods(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (ushort)0 : GetClassData(typeHandle).NumMethods;
    public uint GetTypeDefTypeAttributes(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (uint)0 : GetClassData(typeHandle).CorTypeAttr;
    public ushort GetNumInstanceFields(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (ushort)0 : GetClassData(typeHandle).NumInstanceFields;
    public ushort GetNumStaticFields(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (ushort)0 : GetClassData(typeHandle).NumStaticFields;
    public ushort GetNumThreadStaticFields(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? (ushort)0 : GetClassData(typeHandle).NumThreadStaticFields;
    public IEnumerable<TargetPointer> GetFieldDescList(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            yield break;

        (TargetPointer fieldDescListPtr, uint fieldDescSize, int totalFields) = GetFieldDescListLayout(typeHandle);
        for (int i = 0; i < totalFields; i++)
        {
            yield return fieldDescListPtr + (ulong)i * fieldDescSize;
        }
    }

    // Returns the start pointer, per-element size, and count of the enclosing type's contiguous FieldDesc
    // array (the fields declared by the type: its own instance fields plus its static fields).
    private (TargetPointer ListStart, uint FieldDescSize, int TotalFields) GetFieldDescListLayout(ITypeHandle typeHandle)
    {
        TargetPointer fieldDescListPtr = GetClassData(typeHandle).FieldDescList;
        uint fieldDescSize = Data.FieldDesc.GetSize(_target);

        ushort numInstanceFields = GetNumInstanceFields(typeHandle);
        TargetPointer parentMT = GetParentMethodTable(typeHandle);
        if (parentMT != TargetPointer.Null)
        {
            ITypeHandle parentHandle = GetTypeHandle(parentMT);
            numInstanceFields -= GetNumInstanceFields(parentHandle);
        }
        int totalFields = numInstanceFields + GetNumStaticFields(typeHandle);
        return (fieldDescListPtr, fieldDescSize, totalFields);
    }
    public bool IsTrackedReferenceWithFinalizer(ITypeHandle typeHandle) => typeHandle.IsMethodTable() && _methodTables[typeHandle.Address].Flags.IsTrackedReferenceWithFinalizer;
    private TargetPointer GetDynamicStaticsInfo(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return default;

        MethodTable methodTable = _methodTables[typeHandle.Address];
        if (!methodTable.Flags.IsDynamicStatics)
            return default;
        TargetPointer dynamicStaticsInfoSize = Data.DynamicStaticsInfo.GetSize(_target);
        TargetPointer dynamicStaticsInfoAddr = methodTable.AuxiliaryData - dynamicStaticsInfoSize;
        return dynamicStaticsInfoAddr;
    }

    private Data.ThreadStaticsInfo GetThreadStaticsInfo(ITypeHandle typeHandle)
    {
        MethodTable methodTable = _methodTables[typeHandle.Address];
        TargetPointer threadStaticsInfoSize = Data.ThreadStaticsInfo.GetSize(_target);
        TargetPointer threadStaticsInfoAddr = methodTable.AuxiliaryData - threadStaticsInfoSize;
        Data.ThreadStaticsInfo threadStaticsInfo = _target.ProcessedData.GetOrAdd<Data.ThreadStaticsInfo>(threadStaticsInfoAddr);
        return threadStaticsInfo;
    }

    public TargetPointer GetGCThreadStaticsBasePointer(ITypeHandle typeHandle, TargetPointer threadPtr)
    {
        if (GetNumThreadStaticFields(typeHandle) == 0)
            return TargetPointer.Null;
        TargetPointer tlsIndexPtr = GetThreadStaticsInfo(typeHandle).GCTlsIndex;
        Contracts.IThread threadContract = _target.Contracts.Thread;
        return threadContract.GetThreadLocalStaticBase(threadPtr, tlsIndexPtr);
    }

    public TargetPointer GetNonGCThreadStaticsBasePointer(ITypeHandle typeHandle, TargetPointer threadPtr)
    {
        if (GetNumThreadStaticFields(typeHandle) == 0)
            return TargetPointer.Null;
        TargetPointer tlsIndexPtr = GetThreadStaticsInfo(typeHandle).NonGCTlsIndex;
        Contracts.IThread threadContract = _target.Contracts.Thread;
        return threadContract.GetThreadLocalStaticBase(threadPtr, tlsIndexPtr);
    }

    public TargetPointer GetGCStaticsBasePointer(ITypeHandle typeHandle)
    {
        TargetPointer dynamicStaticsInfoAddr = GetDynamicStaticsInfo(typeHandle);
        if (dynamicStaticsInfoAddr == TargetPointer.Null)
            return TargetPointer.Null;
        Data.DynamicStaticsInfo dynamicStaticsInfo = _target.ProcessedData.GetOrAdd<Data.DynamicStaticsInfo>(dynamicStaticsInfoAddr);
        return dynamicStaticsInfo.GCStatics;
    }

    public TargetPointer GetNonGCStaticsBasePointer(ITypeHandle typeHandle)
    {
        TargetPointer dynamicStaticsInfoAddr = GetDynamicStaticsInfo(typeHandle);
        if (dynamicStaticsInfoAddr == TargetPointer.Null)
            return TargetPointer.Null;
        Data.DynamicStaticsInfo dynamicStaticsInfo = _target.ProcessedData.GetOrAdd<Data.DynamicStaticsInfo>(dynamicStaticsInfoAddr);
        return dynamicStaticsInfo.NonGCStatics;
    }

    public ReadOnlySpan<ITypeHandle> GetInstantiation(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return default;

        MethodTable methodTable = _methodTables[typeHandle.Address];
        if (!methodTable.Flags.HasInstantiation)
            return default;

        return _target.ProcessedData.GetOrAdd<TypeInstantiation>(typeHandle.Address).TypeHandles;
    }

    public bool IsClassInited(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return false;
        MethodTable methodTable = _methodTables[typeHandle.Address];
        MethodTableAuxiliaryData auxiliaryData = _target.ProcessedData.GetOrAdd<MethodTableAuxiliaryData>(methodTable.AuxiliaryData);
        return (auxiliaryData.Flags & (uint)MethodTableAuxiliaryFlags.Initialized) != 0;
    }

    public bool IsInitError(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return false;
        MethodTable methodTable = _methodTables[typeHandle.Address];
        MethodTableAuxiliaryData auxiliaryData = _target.ProcessedData.GetOrAdd<MethodTableAuxiliaryData>(methodTable.AuxiliaryData);
        return (auxiliaryData.Flags & (uint)MethodTableAuxiliaryFlags.IsInitError) != 0;
    }

    private sealed class TypeInstantiation : IData<TypeInstantiation>
    {
        public static TypeInstantiation Create(Target target, TargetPointer address) => new TypeInstantiation(target, address);

        public ITypeHandle[] TypeHandles { get; }
        private TypeInstantiation(Target target, TargetPointer typePointer)
        {
            RuntimeTypeSystem_1 rts = (RuntimeTypeSystem_1)target.Contracts.RuntimeTypeSystem;
            MethodTable methodTable = rts._methodTables[typePointer];
            Debug.Assert(methodTable.Flags.HasInstantiation);

            TargetPointer perInstInfo = methodTable.PerInstInfo;
            TargetPointer genericsDictInfoAddr = perInstInfo - (ulong)target.PointerSize;
            GenericsDictInfo genericsDictInfo = target.ProcessedData.GetOrAdd<GenericsDictInfo>(genericsDictInfoAddr);

            // Use the last dictionary. This corresponds to the specific type - any previous ones are for superclasses
            // See PerInstInfo in methodtable.h for details in coreclr
            TargetPointer dictionaryPointer = target.ReadPointer(perInstInfo + (ulong)target.PointerSize * (ulong)(genericsDictInfo.NumDicts - 1));

            int numberOfGenericArgs = genericsDictInfo.NumTypeArgs;
            TypeHandles = new ITypeHandle[numberOfGenericArgs];
            for (int i = 0; i < numberOfGenericArgs; i++)
            {
                TypeHandles[i] = rts.GetTypeHandle(target.ReadPointer(dictionaryPointer + (ulong)target.PointerSize * (ulong)i));
            }
        }
    }

    public bool IsGenericTypeDefinition(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.IsGenericTypeDefinition;
    public bool ContainsGenericVariables(ITypeHandle typeHandle)
    {
        if (typeHandle.IsTypeDesc())
        {
            CorElementType type = GetSignatureCorElementType(typeHandle);
            if (type == CorElementType.Var || type == CorElementType.MVar)
                return true;

            else if (HasTypeParam(typeHandle))
            {
                return ContainsGenericVariables(GetRootTypeParam(typeHandle));
            }

            else if (type == CorElementType.FnPtr)
            {
                _ = IsFunctionPointer(typeHandle, out ReadOnlySpan<ITypeHandle> signatureTypeArgs, out _);
                foreach (ITypeHandle sigTypeArg in signatureTypeArgs)
                {
                    if (ContainsGenericVariables(sigTypeArg))
                        return true;
                }
            }

            return false;
        }
        return _methodTables[typeHandle.Address].Flags.ContainsGenericVariables;
    }

    public bool IsCollectible(ITypeHandle typeHandle) => !typeHandle.IsMethodTable() ? false : _methodTables[typeHandle.Address].Flags.IsCollectible;
    public bool HasTypeParam(ITypeHandle typeHandle)
    {
        if (typeHandle.IsMethodTable())
        {
            MethodTable methodTable = _methodTables[typeHandle.Address];
            return methodTable.Flags.IsArray;
        }
        else if (typeHandle.IsTypeDesc())
        {
            var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
            CorElementType elemType = (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
            switch (elemType)
            {
                case CorElementType.ValueType:
                case CorElementType.Byref:
                case CorElementType.Ptr:
                    return true;
            }
        }
        return false;
    }

    public CorElementType GetSignatureCorElementType(ITypeHandle typeHandle)
    {
        if (typeHandle.IsMethodTable())
        {
            MethodTable methodTable = _methodTables[typeHandle.Address];

            switch (methodTable.Flags.GetFlag(MethodTableFlags_1.WFLAGS_HIGH.Category_Mask))
            {
                case MethodTableFlags_1.WFLAGS_HIGH.Category_Array:
                    return CorElementType.Array;
                case MethodTableFlags_1.WFLAGS_HIGH.Category_Array | MethodTableFlags_1.WFLAGS_HIGH.Category_IfArrayThenSzArray:
                    return CorElementType.SzArray;
                case MethodTableFlags_1.WFLAGS_HIGH.Category_ValueType:
                case MethodTableFlags_1.WFLAGS_HIGH.Category_Nullable:
                case MethodTableFlags_1.WFLAGS_HIGH.Category_Primitive:
                    return CorElementType.ValueType;
                case MethodTableFlags_1.WFLAGS_HIGH.Category_TruePrimitive:
                    return (CorElementType)GetClassData(typeHandle).InternalCorElementType;
                default:
                    return CorElementType.Class;
            }
        }
        else if (typeHandle.IsTypeDesc())
        {
            var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
            return (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
        }

        return default;
    }

    public CorElementType GetInternalCorElementType(ITypeHandle typeHandle)
    {
        CorElementType sigType = GetSignatureCorElementType(typeHandle);
        if (sigType == CorElementType.ValueType && typeHandle.IsMethodTable())
        {
            CorElementType internalType = (CorElementType)GetClassData(typeHandle).InternalCorElementType;
            if (internalType != CorElementType.ValueType)
                return internalType;
        }

        return sigType;
    }

    public bool IsValueType(ITypeHandle typeHandle)
    {
        if (typeHandle.IsMethodTable())
        {
            MethodTable methodTable = _methodTables[typeHandle.Address];
            return methodTable.Flags.IsValueType;
        }
        else if (typeHandle.IsTypeDesc())
        {
            var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
            return (CorElementType)(typeDesc.TypeAndFlags & 0xFF) == CorElementType.ValueType;
        }

        return false;
    }

    public bool IsEnum(ITypeHandle typeHandle)
    {
        // Enums have Category_Primitive in their MethodTable flags and their
        // InternalCorElementType is a primitive type (I1, U1, I2, U2, I4, U4, I8, U8),
        // not ValueType.
        if (!typeHandle.IsMethodTable())
            return false;

        MethodTable methodTable = _methodTables[typeHandle.Address];
        return methodTable.Flags.GetFlag(MethodTableFlags_1.WFLAGS_HIGH.Category_Mask) == MethodTableFlags_1.WFLAGS_HIGH.Category_Primitive;
    }

    public bool IsDelegate(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            return false;

        TargetPointer parentMT = GetParentMethodTable(typeHandle);
        return parentMT == _multicastDelegateMethodTablePointer;
    }

    // return true if the ITypeHandle represents an array, and set the rank to either 0 (if the type is not an array), or the rank number if it is.
    public bool IsArray(ITypeHandle typeHandle, out uint rank)
    {
        if (typeHandle.IsMethodTable())
        {
            MethodTable methodTable = _methodTables[typeHandle.Address];

            switch (methodTable.Flags.GetFlag(MethodTableFlags_1.WFLAGS_HIGH.Category_Mask))
            {
                case MethodTableFlags_1.WFLAGS_HIGH.Category_Array:
                    // Multidim array: BaseSize = ArrayBaseSize + Rank * sizeof(uint) * 2
                    uint arrayBaseSize = _target.ReadGlobal<uint>(Constants.Globals.ArrayBaseSize);
                    uint boundsSize = methodTable.Flags.BaseSize - arrayBaseSize;
                    rank = boundsSize / (sizeof(uint) * 2);
                    return true;

                case MethodTableFlags_1.WFLAGS_HIGH.Category_Array | MethodTableFlags_1.WFLAGS_HIGH.Category_IfArrayThenSzArray:
                    rank = 1;
                    return true;
            }
        }

        rank = 0;
        return false;
    }

    public ITypeHandle GetTypeParam(ITypeHandle typeHandle)
    {
        if (typeHandle.IsMethodTable())
        {
            MethodTable methodTable = _methodTables[typeHandle.Address];
            if (!methodTable.Flags.IsArray)
                throw new ArgumentException(nameof(typeHandle));

            return GetTypeHandle(methodTable.PerInstInfo);
        }
        else if (typeHandle.IsTypeDesc())
        {
            var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
            CorElementType elemType = (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
            switch (elemType)
            {
                case CorElementType.ValueType:
                case CorElementType.Byref:
                case CorElementType.Ptr:
                    ParamTypeDesc paramTypeDesc = _target.ProcessedData.GetOrAdd<ParamTypeDesc>(typeHandle.TypeDescAddress());
                    return GetTypeHandle(paramTypeDesc.TypeArg);
            }
        }
        throw new ArgumentException(nameof(typeHandle));
    }

    private ITypeHandle GetRootTypeParam(ITypeHandle typeHandle)
    {
        ITypeHandle current = typeHandle;
        while (HasTypeParam(current))
        {
            current = GetTypeParam(current);
        }
        return current;
    }

    private bool GenericInstantiationMatch(ITypeHandle genericType, ITypeHandle potentialMatch, ImmutableArray<ITypeHandle?> typeArguments)
    {
        ReadOnlySpan<ITypeHandle> instantiation = GetInstantiation(potentialMatch);
        if (instantiation.Length != typeArguments.Length)
            return false;

        if (GetTypeDefToken(genericType) != GetTypeDefToken(potentialMatch))
            return false;

        if (GetModule(genericType) != GetModule(potentialMatch))
            return false;

        for (int i = 0; i < instantiation.Length; i++)
        {
            if (typeArguments[i] is not ITypeHandle typeArgument || instantiation[i].Address != typeArgument.Address)
                return false;
        }
        return true;
    }

    private bool ArrayPtrMatch(ITypeHandle elementType, CorElementType corElementType, int rank, ITypeHandle potentialMatch)
    {
        IsArray(potentialMatch, out uint typeHandleRank);
        return GetSignatureCorElementType(potentialMatch) == corElementType &&
                GetTypeParam(potentialMatch).Address == elementType.Address &&
                (corElementType == CorElementType.SzArray || corElementType == CorElementType.Byref ||
                corElementType == CorElementType.Ptr || (rank == typeHandleRank));

    }

    private bool FnPtrMatch(ITypeHandle candidate, ImmutableArray<ITypeHandle?> retAndArgTypes, SignatureCallingConvention callConv)
    {
        if (!IsFunctionPointer(candidate, out ReadOnlySpan<ITypeHandle> candidateRetAndArgs, out SignatureCallingConvention candidateCallConv))
            return false;
        if (candidateCallConv != callConv)
            return false;
        if (candidateRetAndArgs.Length != retAndArgTypes.Length)
            return false;
        for (int i = 0; i < candidateRetAndArgs.Length; i++)
        {
            if (retAndArgTypes[i] is not ITypeHandle retOrArgType || candidateRetAndArgs[i].Address != retOrArgType.Address)
                return false;
        }
        return true;
    }

    private bool IsLoaded(ITypeHandle typeHandle)
    {
        if (typeHandle.Address == TargetPointer.Null)
            return false;
        if (typeHandle.IsTypeDesc())
        {
            Data.TypeDesc typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
            return (typeDesc.TypeAndFlags & (uint)TypeDescFlags.IsNotFullyLoaded) == 0; // IsUnloaded
        }

        MethodTable methodTable = _methodTables[typeHandle.Address];
        Data.MethodTableAuxiliaryData auxData = _target.ProcessedData.GetOrAdd<Data.MethodTableAuxiliaryData>(methodTable.AuxiliaryData);
        return (auxData.Flags & (uint)MethodTableAuxiliaryFlags.IsNotFullyLoaded) == 0; // IsUnloaded
    }

    private uint GetConstructedTypeHash(ITypeHandle? typeHandle, CorElementType elementType, ImmutableArray<ITypeHandle?> typeArguments, SignatureCallingConvention callConv)
    {
        // Match HashTypeKey in src/coreclr/vm/typehash.cpp. Module and array rank are not hashed.
        uint hash = 5381;
        if (elementType == CorElementType.GenericInst)
        {
            Debug.Assert(typeHandle is not null);
            hash = Mix(hash, GetTypeDefToken(typeHandle));
            foreach (ITypeHandle? argument in typeArguments)
            {
                Debug.Assert(argument is not null);
                hash = Mix(hash, argument.Address.Value);
            }
        }
        else if (elementType == CorElementType.FnPtr)
        {
            hash = Mix(hash, (uint)CorElementType.FnPtr);
            hash = Mix(hash, (uint)callConv);
            hash = Mix(hash, unchecked((uint)(typeArguments.Length - 1)));
            foreach (ITypeHandle? argument in typeArguments)
            {
                Debug.Assert(argument is not null);
                hash = Mix(hash, argument.Address.Value);
            }
        }
        else
        {
            Debug.Assert(typeHandle is not null);
            hash = Mix(hash, (uint)elementType);
            hash = Mix(hash, typeHandle.Address.Value);
        }
        return hash;

        static uint Mix(uint hash, ulong value) => unchecked((hash * 33) ^ (uint)value);
    }

    ITypeHandle? IRuntimeTypeSystem.GetConstructedType(ITypeHandle? typeHandle, CorElementType corElementType, int rank, ImmutableArray<ITypeHandle?> typeArguments, SignatureCallingConvention callConv)
    {
        if (typeHandle is null && corElementType != CorElementType.FnPtr)
            return null;
        foreach (ITypeHandle? typeArgument in typeArguments)
        {
            if (typeArgument is null)
                return null;
        }
        if (_typeHandles.TryGetValue(new TypeKey(typeHandle, corElementType, rank, typeArguments, callConv), out ITypeHandle? existing) && existing is not null)
            return existing;
        ILoader loaderContract = _target.Contracts.Loader;
        TargetPointer loaderModule;
        if (corElementType == CorElementType.FnPtr)
            loaderModule = ComputeLoaderModule(TargetPointer.Null, typeArguments);
        else if (corElementType == CorElementType.GenericInst)
            loaderModule = ComputeLoaderModule(GetModule(typeHandle!), typeArguments);
        else
            loaderModule = GetLoaderModule(typeHandle!);

        ModuleHandle moduleHandle = loaderContract.GetModuleHandleFromModulePtr(loaderModule);
        ITypeHandle potentialMatch;
        uint hash = GetConstructedTypeHash(typeHandle, corElementType, typeArguments, callConv);
        foreach (TargetPointer ptr in loaderContract.GetAvailableTypeParams(moduleHandle, hash))
        {
            potentialMatch = GetTypeHandle(ptr);
            if (corElementType == CorElementType.GenericInst)
            {
                if (GenericInstantiationMatch(typeHandle!, potentialMatch, typeArguments) && IsLoaded(potentialMatch))
                {
                    _ = _typeHandles.TryAdd(new TypeKey(typeHandle, corElementType, rank, typeArguments), potentialMatch);
                    return potentialMatch;
                }
            }
            else if (corElementType == CorElementType.FnPtr)
            {
                if (FnPtrMatch(potentialMatch, typeArguments, callConv) && IsLoaded(potentialMatch))
                {
                    _ = _typeHandles.TryAdd(new TypeKey(typeHandle, corElementType, rank, typeArguments, callConv), potentialMatch);
                    return potentialMatch;
                }
            }
            else if (ArrayPtrMatch(typeHandle!, corElementType, rank, potentialMatch) && IsLoaded(potentialMatch))
            {
                _ = _typeHandles.TryAdd(new TypeKey(typeHandle, corElementType, rank, typeArguments), potentialMatch);
                return potentialMatch;
            }
        }
        return null;
    }

    // See https://github.com/dotnet/runtime/blob/e1979b72ccb5f916649f1d9949ef663254790c25/src/coreclr/vm/clsload.cpp#L78
    private TargetPointer ComputeLoaderModule(TargetPointer definitionModule, ImmutableArray<ITypeHandle?> inst)
    {
        ILoader loaderContract = _target.Contracts.Loader;
        TargetPointer latestLoaderModule = TargetPointer.Null;
        // Use the definition module as the loader module by default.
        TargetPointer loaderModule = definitionModule;
        ulong latestFoundNumber = 0;

        if (TryGetCollectibleLoaderAllocator(definitionModule, out Data.LoaderAllocator? definitionLoaderAllocator))
        {
            latestLoaderModule = definitionModule;
            latestFoundNumber = definitionLoaderAllocator.CreationNumber;
        }

        bool anyCollectible = false;
        foreach (ITypeHandle? nullableArg in inst)
        {
            ITypeHandle arg = nullableArg!;
            if (arg.Address == TargetPointer.Null)
                continue;

            TargetPointer argModule = GetLoaderModule(arg);
            if (TryGetCollectibleLoaderAllocator(argModule, out Data.LoaderAllocator? argLoaderAllocator) &&
                argLoaderAllocator.CreationNumber > latestFoundNumber)
            {
                anyCollectible = true;
                latestLoaderModule = argModule;
                latestFoundNumber = argLoaderAllocator.CreationNumber;
            }
            if (loaderModule == TargetPointer.Null)
                loaderModule = argModule;
        }

        if (!anyCollectible)
        {
            if (loaderModule == TargetPointer.Null)
            {
                TargetPointer systemAssembly = loaderContract.GetSystemAssembly();
                ModuleHandle coreLibModuleHandle = loaderContract.GetModuleHandleFromAssemblyPtr(systemAssembly);
                loaderModule = loaderContract.GetModule(coreLibModuleHandle);
            }
            return loaderModule;
        }

        // If nothing was found, then by default we use the definition module.
        if (latestLoaderModule != TargetPointer.Null)
            loaderModule = latestLoaderModule;

        return loaderModule;
    }

    private bool TryGetCollectibleLoaderAllocator(TargetPointer modulePtr, [NotNullWhen(true)] out Data.LoaderAllocator? loaderAllocator)
    {
        loaderAllocator = null;
        if (modulePtr == TargetPointer.Null)
            return false;

        ILoader loaderContract = _target.Contracts.Loader;
        ModuleHandle moduleHandle = loaderContract.GetModuleHandleFromModulePtr(modulePtr);
        TargetPointer loaderAllocatorPtr = loaderContract.GetLoaderAllocator(moduleHandle);
        if (loaderAllocatorPtr == TargetPointer.Null)
            return false;

        Data.LoaderAllocator candidate = _target.ProcessedData.GetOrAdd<Data.LoaderAllocator>(loaderAllocatorPtr);
        if (!candidate.IsCollectible)
            return false;

        loaderAllocator = candidate;
        return true;
    }

    ITypeHandle IRuntimeTypeSystem.GetPrimitiveType(CorElementType typeCode)
    {
        TargetPointer coreLib = _target.ReadGlobalPointer(Constants.Globals.CoreLib);
        CoreLibBinder coreLibData = _target.ProcessedData.GetOrAdd<CoreLibBinder>(coreLib);
        TargetPointer typeHandlePtr = _target.ReadPointer(coreLibData.Classes + (ulong)typeCode * (ulong)_target.PointerSize);
        return GetTypeHandle(typeHandlePtr);
    }

    public bool IsGenericVariable(ITypeHandle typeHandle, out TargetPointer module, out uint token, out uint index)
    {
        module = TargetPointer.Null;
        token = 0;
        index = 0;

        if (!typeHandle.IsTypeDesc())
            return false;

        var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
        CorElementType elemType = (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
        switch (elemType)
        {
            case CorElementType.MVar:
            case CorElementType.Var:
                TypeVarTypeDesc typeVarTypeDesc = _target.ProcessedData.GetOrAdd<TypeVarTypeDesc>(typeHandle.TypeDescAddress());
                module = typeVarTypeDesc.Module;
                token = typeVarTypeDesc.Token;
                index = typeVarTypeDesc.Index;
                return true;
        }
        return false;
    }

    public bool IsFunctionPointer(ITypeHandle typeHandle, out ReadOnlySpan<ITypeHandle> retAndArgTypes, out SignatureCallingConvention callConv)
    {
        retAndArgTypes = default;
        callConv = default;

        if (!typeHandle.IsTypeDesc())
            return false;

        var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
        CorElementType elemType = (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
        if (elemType != CorElementType.FnPtr)
            return false;

        FnPtrTypeDesc fnPtrTypeDesc = _target.ProcessedData.GetOrAdd<FnPtrTypeDesc>(typeHandle.TypeDescAddress());
        retAndArgTypes = _target.ProcessedData.GetOrAdd<FunctionPointerRetAndArgs>(typeHandle.TypeDescAddress()).TypeHandles;
        callConv = (SignatureCallingConvention)fnPtrTypeDesc.CallConv;
        return true;
    }

    public bool IsPointer(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsTypeDesc())
            return false;

        var typeDesc = _target.ProcessedData.GetOrAdd<TypeDesc>(typeHandle.TypeDescAddress());
        CorElementType elemType = (CorElementType)(typeDesc.TypeAndFlags & 0xFF);
        return elemType == CorElementType.Ptr;
    }

    public bool IsTypeDesc(ITypeHandle typeHandle) => typeHandle.IsTypeDesc();

    public TypedByRefInfo GetTypedByRefInfo(TargetPointer typedByRef)
    {
        Data.TypedByRef typedByRefData = _target.ProcessedData.GetOrAdd<Data.TypedByRef>(typedByRef);
        return new TypedByRefInfo(typedByRefData.Data, typedByRefData.Type);
    }

    public TargetPointer GetLoaderModule(ITypeHandle typeHandle)
    {
        if (typeHandle.IsTypeDesc())
        {
            // TypeDesc::GetLoaderModule
            if (HasTypeParam(typeHandle))
            {
                return GetLoaderModule(GetTypeParam(typeHandle));
            }
            else if (IsGenericVariable(typeHandle, out TargetPointer genericParamModule, out _, out _))
            {
                return genericParamModule;
            }
            else
            {
                System.Diagnostics.Debug.Assert(IsFunctionPointer(typeHandle, out _, out _));
                FnPtrTypeDesc fnPtrTypeDesc = _target.ProcessedData.GetOrAdd<FnPtrTypeDesc>(typeHandle.TypeDescAddress());
                return fnPtrTypeDesc.LoaderModule;
            }
        }

        MethodTable mt = _methodTables[typeHandle.Address];
        Data.MethodTableAuxiliaryData mtAuxData = _target.ProcessedData.GetOrAdd<Data.MethodTableAuxiliaryData>(mt.AuxiliaryData);
        return mtAuxData.LoaderModule;
    }

    private sealed class FunctionPointerRetAndArgs : IData<FunctionPointerRetAndArgs>
    {
        public static FunctionPointerRetAndArgs Create(Target target, TargetPointer address) => new FunctionPointerRetAndArgs(target, address);

        public ITypeHandle[] TypeHandles { get; }
        private FunctionPointerRetAndArgs(Target target, TargetPointer typePointer)
        {
            RuntimeTypeSystem_1 rts = (RuntimeTypeSystem_1)target.Contracts.RuntimeTypeSystem;
            FnPtrTypeDesc fnPtrTypeDesc = target.ProcessedData.GetOrAdd<FnPtrTypeDesc>(typePointer);

            TargetPointer retAndArgs = fnPtrTypeDesc.RetAndArgTypes;
            int numberOfRetAndArgTypes = checked((int)fnPtrTypeDesc.NumArgs + 1);

            TypeHandles = new ITypeHandle[numberOfRetAndArgTypes];
            for (int i = 0; i < numberOfRetAndArgTypes; i++)
            {
                TypeHandles[i] = rts.GetTypeHandle(target.ReadPointer(retAndArgs + (ulong)target.PointerSize * (ulong)i));
            }
        }
    }

    public MethodDescHandle GetMethodDescHandle(TargetPointer methodDescPointer)
        => GetMethodDescHandle(methodDescPointer, validate: true);

    private MethodDescHandle GetMethodDescHandle(TargetPointer methodDescPointer, bool validate)
    {
        // if we already have a method desc at this address, return a handle
        if (_methodDescs.ContainsKey(methodDescPointer))
        {
            return new MethodDescHandle(methodDescPointer);
        }

        TargetPointer methodDescChunkPointer;
        if (validate)
        {
            if (!_methodValidation.ValidateMethodDescPointer(methodDescPointer, out methodDescChunkPointer))
            {
                throw new ArgumentException("Invalid method desc pointer", nameof(methodDescPointer));
            }
        }
        else
        {
            methodDescChunkPointer = _methodValidation.GetMethodDescChunkPointerThrowing(methodDescPointer, _target.ProcessedData.GetOrAdd<Data.MethodDesc>(methodDescPointer));
        }

        // ok, we validated it, cache the data and add the MethodDesc struct to the dictionary
        Data.MethodDescChunk validatedMethodDescChunkData = _target.ProcessedData.GetOrAdd<Data.MethodDescChunk>(methodDescChunkPointer);
        Data.MethodDesc validatedMethodDescData = _target.ProcessedData.GetOrAdd<Data.MethodDesc>(methodDescPointer);

        MethodDesc trustedMethodDescF = new MethodDesc(_target, methodDescPointer, validatedMethodDescData, methodDescChunkPointer, validatedMethodDescChunkData);
        _ = _methodDescs.TryAdd(methodDescPointer, trustedMethodDescF);
        return new MethodDescHandle(methodDescPointer);
    }

    public TargetPointer GetMethodTable(MethodDescHandle methodDescHandle) => _methodDescs[methodDescHandle.Address].MethodTable;

    private InstantiatedMethodDesc AsInstantiatedMethodDesc(MethodDesc methodDesc)
    {
        Debug.Assert(methodDesc.Classification == MethodClassification.Instantiated);
        return _target.ProcessedData.GetOrAdd<InstantiatedMethodDesc>(methodDesc.Address);
    }

    private DynamicMethodDesc AsDynamicMethodDesc(MethodDesc methodDesc)
    {
        Debug.Assert(methodDesc.Classification == MethodClassification.Dynamic);
        return _target.ProcessedData.GetOrAdd<DynamicMethodDesc>(methodDesc.Address);
    }

    private StoredSigMethodDesc AsStoredSigMethodDesc(MethodDesc methodDesc)
    {
        Debug.Assert(methodDesc.Classification == MethodClassification.Dynamic ||
                     methodDesc.Classification == MethodClassification.EEImpl ||
                     methodDesc.Classification == MethodClassification.Array);
        return _target.ProcessedData.GetOrAdd<StoredSigMethodDesc>(methodDesc.Address);
    }

    public bool IsGenericMethodDefinition(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Instantiated)
            return false;
        return AsInstantiatedMethodDesc(methodDesc).IsGenericMethodDefinition;
    }

    public ReadOnlySpan<ITypeHandle> GetGenericMethodInstantiation(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Instantiated)
            return default;

        return AsInstantiatedMethodDesc(methodDesc).Instantiation;
    }

    private bool RequiresInstArgMethodTable(MethodDesc methodDesc)
    {
        if (methodDesc.IsStatic)
            return true;

        MethodTable mt = GetOrCreateMethodTable(methodDesc);
        if (mt.Flags.IsValueType)
            return true;

        if (mt.Flags.IsInterface && !IsAbstract(methodDesc))
            return true;

        return false;
    }

    public GenericContextLoc GetGenericContextLoc(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        if (!IsSharedByGenericInstantiations(methodDesc))
            return GenericContextLoc.None;
        else if (HasMethodInstantiation(methodDesc))
            return GenericContextLoc.InstArgMethodDesc;
        else if (RequiresInstArgMethodTable(methodDesc))
            return GenericContextLoc.InstArgMethodTable;
        else
            return GenericContextLoc.ThisPtr;
    }

    private bool IsSharedByGenericInstantiations(MethodDesc methodDesc)
    {
        // Check method-level sharing: InstantiatedMethodDesc with SharedMethodInstantiation
        if (methodDesc.Classification == MethodClassification.Instantiated)
        {
            InstantiatedMethodDesc imd = AsInstantiatedMethodDesc(methodDesc);
            if (imd.IsWrapperStubWithInstantiations)
                return false;

            // Check SharedMethodInstantiation flag
            Data.InstantiatedMethodDesc imdData = _target.ProcessedData.GetOrAdd<Data.InstantiatedMethodDesc>(methodDesc.Address);
            if ((imdData.Flags2 & (ushort)InstantiatedMethodDescFlags2.KindMask)
                == (ushort)InstantiatedMethodDescFlags2.SharedMethodInstantiation)
                return true;
        }

        // Check class-level sharing: canonical MethodTable with generic instantiation
        MethodTable mt = GetOrCreateMethodTable(methodDesc);
        return mt.Flags.IsSharedByGenericInstantiations;
    }

    private bool IsAbstract(MethodDesc methodDesc)
    {
        if (methodDesc.Classification == MethodClassification.Array || methodDesc.Classification == MethodClassification.Dynamic)
            return false;
        uint token = methodDesc.Token;
        if (EcmaMetadataUtils.GetRowId(token) == 0)
            return false;

        TargetPointer modulePtr = GetOrCreateMethodTable(methodDesc).Module;
        ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
        MetadataReader? mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle);
        if (mdReader is null)
            return false;

        MethodDefinitionHandle methodDefHandle = MetadataTokens.MethodDefinitionHandle((int)EcmaMetadataUtils.GetRowId(token));
        MethodDefinition methodDef = mdReader.GetMethodDefinition(methodDefHandle);
        return (methodDef.Attributes & MethodAttributes.Abstract) != 0;
    }

    public bool IsAsyncMethod(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        if (!methodDesc.HasAsyncMethodData)
            return false;

        // AsyncMethodData is the last optional slot, placed after NativeCodeSlot.
        // Read the AsyncMethodFlags (first field) and check for AsyncCall.
        TargetPointer asyncDataAddr = methodDesc.GetAddressOfAsyncMethodData();
        uint asyncFlags = _target.Read<uint>(asyncDataAddr);
        return (asyncFlags & (uint)AsyncMethodFlags_1.AsyncCall) != 0;
    }

    public uint GetMethodToken(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return methodDesc.Token;
    }

    public bool IsArrayMethod(MethodDescHandle methodDescHandle, out ArrayFunctionType functionType)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Array)
        {
            functionType = default;
            return false;
        }

        // To get the array function index, subtract the number of virtuals from the method's slot
        // The array vtable looks like:
        //    System.Object vtable
        //    System.Array vtable
        //    type[] vtable
        //    Get
        //    Set
        //    Address
        //    .ctor        // possibly more
        // See ArrayMethodDesc for details in coreclr
        MethodTable methodTable = GetOrCreateMethodTable(methodDesc);
        int arrayMethodIndex = methodDesc.Slot - methodTable.NumVirtuals;
        functionType = arrayMethodIndex switch
        {
            0 => ArrayFunctionType.Get,
            1 => ArrayFunctionType.Set,
            2 => ArrayFunctionType.Address,
            >= 3 => ArrayFunctionType.Constructor,
            _ => throw new InvalidOperationException()
        };

        return true;
    }

    public bool IsNoMetadataMethod(MethodDescHandle methodDescHandle, out string methodName)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Dynamic)
        {
            methodName = string.Empty;
            return false;
        }

        methodName = AsDynamicMethodDesc(methodDesc).MethodName;
        return true;
    }

    private bool IsStoredSigMethodDesc(MethodDescHandle methodDescHandle, out ReadOnlySpan<byte> signature)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        switch (methodDesc.Classification)
        {
            case MethodClassification.Dynamic:
            case MethodClassification.EEImpl:
            case MethodClassification.Array:
                break; // These have stored sigs

            default:
                signature = default;
                return false;
        }

        signature = AsStoredSigMethodDesc(methodDesc).Signature;
        return true;
    }

    public bool TryGetMethodSignature(MethodDescHandle methodDescHandle, out ReadOnlySpan<byte> signature)
    {
        if (IsStoredSigMethodDesc(methodDescHandle, out signature))
        {
            return true;
        }

        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.HasAsyncMethodData)
        {
            Data.AsyncMethodData asyncData = _target.ProcessedData.GetOrAdd<Data.AsyncMethodData>(methodDesc.GetAddressOfAsyncMethodData());
            if (((AsyncMethodFlags_1)asyncData.Flags).HasFlag(AsyncMethodFlags_1.IsAsyncVariant))
            {
                byte[] sig = new byte[asyncData.Signature.SignatureLength];
                _target.ReadBuffer(asyncData.Signature.SignaturePointer, sig.AsSpan());
                signature = sig;
                return true;
            }
        }

        uint token = methodDesc.Token;
        if (EcmaMetadataUtils.GetRowId(token) == 0)
        {
            signature = default;
            return false;
        }

        TargetPointer modulePtr = GetOrCreateMethodTable(methodDesc).Module;
        ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
        MetadataReader? mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle);
        if (mdReader is null)
        {
            signature = default;
            return false;
        }

        MethodDefinitionHandle methodDefHandle = MetadataTokens.MethodDefinitionHandle((int)EcmaMetadataUtils.GetRowId(token));
        MethodDefinition methodDef = mdReader.GetMethodDefinition(methodDefHandle);
        signature = mdReader.GetBlobBytes(methodDef.Signature);
        return true;
    }

    public bool IsDynamicMethod(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Dynamic)
        {
            return false;
        }

        return AsDynamicMethodDesc(methodDesc).IsDynamicMethod;
    }

    public bool IsIL(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return methodDesc.IsIL;
    }

    public bool IsILStub(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        if (methodDesc.Classification != MethodClassification.Dynamic)
        {
            return false;
        }

        return AsDynamicMethodDesc(methodDesc).IsILStub;
    }

    public bool IsDiagnosticsHidden(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        if (methodDesc.Classification == MethodClassification.Dynamic)
        {
            DynamicMethodDesc dynamicMethod = AsDynamicMethodDesc(methodDesc);
            if (dynamicMethod.IsILStub ||
                dynamicMethod.ExtendedFlags.HasFlag(DynamicMethodDescExtendedFlags.IsDiagnosticsHidden))
            {
                return true;
            }
        }

        AsyncMethodFlags flags = GetAsyncMethodFlags(methodDescHandle);
        return IsWrapperStub(methodDesc) ||
            (flags.HasFlag(AsyncMethodFlags.Thunk) &&
                (flags.HasFlag(AsyncMethodFlags.ReturnDroppingThunk) ||
                    flags.HasFlag(AsyncMethodFlags.CovariantForwardingThunk) ||
                    !flags.HasFlag(AsyncMethodFlags.IsAsyncVariant)));
    }

    public bool IsDiagnosticsHiddenLCGMethod(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        if (methodDesc.Classification != MethodClassification.Dynamic)
        {
            return false;
        }

        DynamicMethodDesc dynamicMethod = AsDynamicMethodDesc(methodDesc);
        return dynamicMethod.IsDynamicMethod &&
            dynamicMethod.ExtendedFlags.HasFlag(DynamicMethodDescExtendedFlags.IsDiagnosticsHidden);
    }

    public bool HasMDContextArg(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];

        if (methodDesc.Classification != MethodClassification.Dynamic)
        {
            return false;
        }

        return AsDynamicMethodDesc(methodDesc).HasMDContextArg;
    }

    private MethodTable GetOrCreateMethodTable(MethodDesc methodDesc)
    {
        // Ensures that the method table is valid, created, and cached
        _ = GetTypeHandle(methodDesc.MethodTable);
        return _methodTables[methodDesc.MethodTable];
    }

    private struct VtableIndirections
    {
        // See methodtable.inl  VTABLE_SLOTS_PER_CHUNK and the comment on it
        private const int NumPointersPerIndirection = 8;
        private const int NumPointersPerIndirectionLog2 = 3;
        private readonly Target _target;
        public readonly TargetPointer Address;
        public VtableIndirections(Target target, TargetPointer address)
        {
            _target = target;
            Address = address;
        }

        public TargetPointer GetAddressOfSlot(uint slotNum)
        {
            TargetPointer indirectionPointer = Address + (ulong)(slotNum >> NumPointersPerIndirectionLog2) * (ulong)_target.PointerSize;
            TargetPointer slotsStart = _target.ReadPointer(indirectionPointer);
            return slotsStart + (ulong)(slotNum & (NumPointersPerIndirection - 1)) * (ulong)_target.PointerSize;
        }
    }

    private VtableIndirections GetVTableIndirections(TargetPointer methodTableAddress)
    {
        return new VtableIndirections(_target, methodTableAddress + Data.MethodTable.GetSize(_target));
    }

    private TargetPointer GetAddressOfSlot(ITypeHandle typeHandle, uint slotNum)
    {
        if (!typeHandle.IsMethodTable())
            throw new InvalidOperationException($"nameof{typeHandle} is not a MethodTable");

        Debug.Assert(slotNum < GetNumVtableSlots(typeHandle), "Slot number is greater than the number of slots");

        // MethodTable::GetSlotPtrRaw
        MethodTable mt = _methodTables[typeHandle.Address];
        if (slotNum < mt.NumVirtuals)
        {
            // Virtual slots live in chunks pointed to by vtable indirections
            return GetVTableIndirections(typeHandle.Address).GetAddressOfSlot(slotNum);
        }
        else
        {
            Debug.Assert(mt.NumVirtuals < GetNumVtableSlots(typeHandle), "Method table does not have non-virtual slots");

            // Non-virtual slots < GetNumVtableSlots live before the MethodTableAuxiliaryData. The array grows backwards
            TargetPointer auxDataPtr = mt.AuxiliaryData;
            Data.MethodTableAuxiliaryData auxData = _target.ProcessedData.GetOrAdd<Data.MethodTableAuxiliaryData>(auxDataPtr);
            TargetPointer nonVirtualSlotsArray = auxDataPtr + (ulong)auxData.OffsetToNonVirtualSlots;
            return nonVirtualSlotsArray - ((1 + (slotNum - mt.NumVirtuals)) * (ulong)_target.PointerSize);
        }
    }

    private bool IsWrapperStub(MethodDesc md)
    {
        return md.IsUnboxingStub || IsInstantiatingStub(md);
    }

    private bool IsInstantiatingStub(MethodDesc md)
    {
        return md.Classification == MethodClassification.Instantiated && !md.IsUnboxingStub && AsInstantiatedMethodDesc(md).IsWrapperStubWithInstantiations;
    }

    private bool HasMethodInstantiation(MethodDesc md)
    {
        return md.Classification == MethodClassification.Instantiated && AsInstantiatedMethodDesc(md).HasMethodInstantiation;
    }

    private bool IsGenericMethodDefinition(MethodDesc md)
    {
        return md.Classification == MethodClassification.Instantiated && AsInstantiatedMethodDesc(md).IsGenericMethodDefinition;
    }

    private TargetPointer GetLoaderModule(MethodDesc md)
    {
        // MethodDesc::GetLoaderModule:
        // return GetMethodDescChunk()->GetLoaderModule();
        // MethodDescChunk::GetLoaderModule:
        if (md.IsLoaderModuleAttachedToChunk)
        {
            TargetPointer methodDescChunkPointer = md.ChunkAddress;
            TargetPointer endOfChunk = methodDescChunkPointer + md.SizeOfChunk;
            TargetPointer ppLoaderModule = endOfChunk - (ulong)_target.PointerSize;
            return _target.ReadPointer(ppLoaderModule);
        }
        else
        {
            TargetPointer mtAddr = GetMethodTable(new MethodDescHandle(md.Address));
            ITypeHandle mt = GetTypeHandle(mtAddr);
            return GetLoaderModule(mt);
        }
    }

    bool IRuntimeTypeSystem.IsCollectibleMethod(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        TargetPointer loaderModuleAddr = GetLoaderModule(md);
        ModuleHandle mod = _target.Contracts.Loader.GetModuleHandleFromModulePtr(loaderModuleAddr);
        return _target.Contracts.Loader.IsCollectible(mod);
    }

    bool IRuntimeTypeSystem.IsVersionable(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        if (md.IsEligibleForTieredCompilation)
            return true;
        // MethodDesc::IsEligibleForReJIT. The ReJIT contract is advertised only with PROFILING_SUPPORTED;
        // targets without it (wasm) also lack FEATURE_REJIT, so nothing is ReJIT-eligible.
        if (_target.Contracts.TryGetContract(out IReJIT reJit) && reJit.IsEnabled())
        {
            if (!md.IsIL)
                return false;
            if (IsWrapperStub(md))
                return false;
            return _target.Contracts.CodeVersions.CodeVersionManagerSupportsMethod(methodDesc.Address);
        }
        return false;
    }

    TargetPointer IRuntimeTypeSystem.GetMethodDescVersioningState(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        TargetPointer codeDataAddress = md.CodeData;
        if (codeDataAddress == TargetPointer.Null)
            return TargetPointer.Null;

        Data.MethodDescCodeData codeData = _target.ProcessedData.GetOrAdd<Data.MethodDescCodeData>(codeDataAddress);
        return codeData.VersioningState;
    }

    uint IRuntimeTypeSystem.GetMethodToken(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return methodDesc.Token;
    }

    ushort IRuntimeTypeSystem.GetSlotNumber(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        return md.Slot;
    }
    bool IRuntimeTypeSystem.HasNativeCodeSlot(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        return md.HasNativeCodeSlot;
    }

    // Based on MethodTable::IntroducedMethodIterator
    private IEnumerable<MethodDescHandle> GetIntroducedMethods(ITypeHandle typeHandle)
    {
        Debug.Assert(typeHandle.IsMethodTable());

        EEClass eeClass = GetClassData(typeHandle);

        TargetPointer chunkAddr = eeClass.MethodDescChunk;
        while (chunkAddr != TargetPointer.Null)
        {
            MethodDescChunk chunk = _target.ProcessedData.GetOrAdd<MethodDescChunk>(chunkAddr);
            TargetPointer methodDescPtr = chunk.FirstMethodDesc;
            // chunk.Count is the number of MethodDescs in the chunk - 1
            for (int i = 0; i < chunk.Count + 1; i++)
            {
                // Validation of some MethodDescs fails in heap dumps due to missing memory.
                // Skipping validation should be okay as the pointers come from the target.
                MethodDescHandle methodDescHandle = GetMethodDescHandle(methodDescPtr, validate: false);
                MethodDesc md = _methodDescs[methodDescHandle.Address];
                methodDescPtr += md.Size;
                yield return methodDescHandle;
            }

            chunkAddr = chunk.Next;
        }
    }

    TargetPointer IRuntimeTypeSystem.GetAsyncVariant(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        ITypeHandle methodTable = GetTypeHandle(methodDesc.MethodTable);
        ITypeHandle canonicalMethodTable = GetTypeHandle(GetCanonicalMethodTable(methodTable));
        TargetPointer module = GetModule(methodTable);
        AsyncMethodFlags methodFlags = ((IRuntimeTypeSystem)this).GetAsyncMethodFlags(methodDescHandle);
        bool matchSlot = methodDesc.Slot != ushort.MaxValue &&
            methodFlags.HasFlag(AsyncMethodFlags.IsAsyncVariant) &&
            !methodFlags.HasFlag(AsyncMethodFlags.ReturnDroppingThunk);

        foreach (MethodDescHandle candidateHandle in GetIntroducedMethods(canonicalMethodTable))
        {
            MethodDesc candidate = _methodDescs[candidateHandle.Address];
            if (matchSlot ? candidate.Slot != methodDesc.Slot :
                candidate.Token != methodDesc.Token ||
                GetModule(GetTypeHandle(candidate.MethodTable)) != module)
                continue;

            AsyncMethodFlags flags = ((IRuntimeTypeSystem)this).GetAsyncMethodFlags(candidateHandle);
            if (flags.HasFlag(AsyncMethodFlags.IsAsyncVariant) && !flags.HasFlag(AsyncMethodFlags.ReturnDroppingThunk))
                return candidateHandle.Address;
        }

        return TargetPointer.Null;
    }

    IEnumerable<TargetPointer> IRuntimeTypeSystem.GetIntroducedMethodDescs(ITypeHandle typeHandle)
    {
        if (!typeHandle.IsMethodTable())
            yield break;

        ITypeHandle canonMT = GetTypeHandle(GetCanonicalMethodTable(typeHandle));
        foreach (MethodDescHandle mdh in GetIntroducedMethods(canonMT))
        {
            yield return mdh.Address;
        }
    }

    // Uses GetMethodDescForVtableSlot if slot is less than the number of vtable slots
    // otherwise looks for the slot in the introduced methods
    TargetPointer IRuntimeTypeSystem.GetMethodDescForSlot(ITypeHandle typeHandle, ushort slot)
    {
        if (!typeHandle.IsMethodTable())
            // TypeDesc do not contain any slots.
            return TargetPointer.Null;

        ITypeHandle canonMT = GetTypeHandle(GetCanonicalMethodTable(typeHandle));
        if (slot < GetNumVtableSlots(canonMT))
        {
            return GetMethodDescForVtableSlot(canonMT, slot);
        }
        else
        {
            foreach (MethodDescHandle mdh in GetIntroducedMethods(canonMT))
            {
                MethodDesc md = _methodDescs[mdh.Address];
                if (md.Slot == slot)
                {
                    return mdh.Address;
                }
            }
            return TargetPointer.Null;
        }
    }

    private TargetPointer GetMethodDescForVtableSlot(ITypeHandle typeHandle, ushort slot)
    {
        // based on MethodTable::GetMethodDescForSlot_NoThrow
        if (!typeHandle.IsMethodTable())
            // TypeDesc do not contain any slots.
            throw new ArgumentException(nameof(slot), "Slot number is greater than the number of slots");

        TargetPointer cannonMTPTr = GetCanonicalMethodTable(typeHandle);
        ITypeHandle canonMT = GetTypeHandle(cannonMTPTr);
        if (slot >= GetNumVtableSlots(canonMT))
            throw new ArgumentException(nameof(slot), "Slot number is greater than the number of slots");

        TargetPointer slotPtr = GetAddressOfSlot(canonMT, slot);
        TargetCodePointer pCode = _target.ReadCodePointer(slotPtr);

        if (pCode == TargetCodePointer.Null)
        {
            TargetPointer lookupMTPtr = cannonMTPTr;
            while (lookupMTPtr != TargetPointer.Null)
            {
                // if pCode is null, we iterate through the method descs in the MT.
                ITypeHandle lookupMT = GetTypeHandle(lookupMTPtr);
                foreach (MethodDescHandle mdh in GetIntroducedMethods(lookupMT))
                {
                    MethodDesc md = _methodDescs[mdh.Address];
                    if (md.Slot == slot)
                    {
                        return mdh.Address;
                    }
                }
                lookupMTPtr = GetParentMethodTable(lookupMT);
                if (lookupMTPtr != TargetPointer.Null)
                    lookupMTPtr = GetCanonicalMethodTable(GetTypeHandle(lookupMTPtr));
            }
            return TargetPointer.Null;
        }

        return _target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(pCode);
    }

    TargetCodePointer IRuntimeTypeSystem.GetSlot(ITypeHandle typeHandle, uint slot)
    {
        // based on MethodTable::GetSlot(uint slotNumber)

        if (slot < GetNumVtableSlots(typeHandle))
        {
            TargetPointer slotPtr = GetAddressOfSlot(typeHandle, slot);
            return _target.ReadCodePointer(slotPtr);
        }

        return TargetCodePointer.Null;
    }

    TargetPointer IRuntimeTypeSystem.GetAddressOfNativeCodeSlot(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        return md.GetAddressOfNativeCodeSlot();
    }

    TargetCodePointer IRuntimeTypeSystem.GetNativeCode(MethodDescHandle methodDescHandle)
    {
        MethodDesc md = _methodDescs[methodDescHandle.Address];
        // TODO(cdac): _ASSERTE(!IsDefaultInterfaceMethod() || HasNativeCodeSlot());
        if (md.HasNativeCodeSlot)
        {
            // When profiler is enabled, profiler may ask to rejit a code even though we
            // we have ngen code for this MethodDesc.  (See MethodDesc::DoPrestub).
            // This means that *ppCode is not stable. It can turn from non-zero to zero.
            TargetPointer ppCode = md.GetAddressOfNativeCodeSlot();
            TargetCodePointer pCode = _target.ReadCodePointer(ppCode);
            return CodePointerUtils.CodePointerFromAddress(pCode.AsTargetPointer, _target);
        }

        if (!md.HasStableEntryPoint || md.HasPrecode)
            return TargetCodePointer.Null;

        return GetStableEntryPoint(md);
    }

    TargetCodePointer IRuntimeTypeSystem.GetMethodEntryPointIfExists(MethodDescHandle methodDescHandle)
    {
        MethodDesc md = _methodDescs[methodDescHandle.Address];
        return GetMethodEntryPointIfExists(md);
    }

    private TargetCodePointer GetStableEntryPoint(MethodDesc md)
    {
        // TODO(cdac): _ASSERTE(!IsVersionableWithVtableSlotBackpatch());
        Debug.Assert(md.HasStableEntryPoint);

        return GetMethodEntryPointIfExists(md);
    }

    private TargetCodePointer GetMethodEntryPointIfExists(MethodDesc md)
    {
        if (md.HasNonVtableSlot)
        {
            TargetPointer pSlot = md.GetAddressOfNonVtableSlot();
            return _target.ReadCodePointer(pSlot);
        }

        TargetPointer methodTablePointer = md.MethodTable;
        ITypeHandle typeHandle = GetTypeHandle(methodTablePointer);
        Debug.Assert(_methodTables[typeHandle.Address].IsCanonMT);
        TargetPointer addrOfSlot = GetAddressOfSlot(typeHandle, md.Slot);
        return _target.ReadCodePointer(addrOfSlot);
    }

    TargetPointer IRuntimeTypeSystem.GetGCStressCodeCopy(MethodDescHandle methodDesc)
    {
        MethodDesc md = _methodDescs[methodDesc.Address];
        if (md.GCCoverageInfo is TargetPointer gcCoverageInfoAddr && gcCoverageInfoAddr != TargetPointer.Null)
        {
            return gcCoverageInfoAddr + (ulong)Data.GCCoverageInfo.GetSavedCodeOffset(_target);
        }
        return TargetPointer.Null;
    }

    internal static OptimizationTier GetOptimizationTier(uint? optimizationTier)
    {
        return (OptimizationTier_1?)optimizationTier switch
        {
            OptimizationTier_1.OptimizationTier0 => OptimizationTier.OptimizationTier0,
            OptimizationTier_1.OptimizationTier1 => OptimizationTier.OptimizationTier1,
            OptimizationTier_1.OptimizationTier1OSR => OptimizationTier.OptimizationTier1OSR,
            OptimizationTier_1.OptimizationTierOptimized => OptimizationTier.OptimizationTierOptimized,
            OptimizationTier_1.OptimizationTier0Instrumented => OptimizationTier.OptimizationTier0Instrumented,
            OptimizationTier_1.OptimizationTier1Instrumented => OptimizationTier.OptimizationTier1Instrumented,
            _ => OptimizationTier.OptimizationTierUnknown,
        };
    }

    OptimizationTier IRuntimeTypeSystem.GetMethodDescOptimizationTier(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        TargetPointer codeDataAddress = methodDesc.CodeData;
        if (codeDataAddress == TargetPointer.Null)
            return OptimizationTier.OptimizationTierUnknown;

        Data.MethodDescCodeData codeData = _target.ProcessedData.GetOrAdd<Data.MethodDescCodeData>(codeDataAddress);
        return GetOptimizationTier(codeData.OptimizationTier);
    }

    bool IRuntimeTypeSystem.IsEligibleForTieredCompilation(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return methodDesc.IsEligibleForTieredCompilation;
    }

    public AsyncMethodFlags GetAsyncMethodFlags(MethodDescHandle methodDescHandle)
    {
        MethodDesc md = _methodDescs[methodDescHandle.Address];
        if (!md.HasAsyncMethodData)
        {
            return AsyncMethodFlags.None;
        }

        AsyncMethodFlags_1 raw = (AsyncMethodFlags_1)_target.ProcessedData.GetOrAdd<Data.AsyncMethodData>(md.GetAddressOfAsyncMethodData()).Flags;
        AsyncMethodFlags result = AsyncMethodFlags.None;
        if ((raw & AsyncMethodFlags_1.AsyncCall) != 0)
            result |= AsyncMethodFlags.AsyncCall;
        if ((raw & AsyncMethodFlags_1.IsAsyncVariant) != 0)
            result |= AsyncMethodFlags.IsAsyncVariant;
        if ((raw & AsyncMethodFlags_1.Thunk) != 0)
            result |= AsyncMethodFlags.Thunk;
        if ((raw & AsyncMethodFlags_1.ReturnDroppingThunk) != 0)
            result |= AsyncMethodFlags.ReturnDroppingThunk;
        if ((raw & AsyncMethodFlags_1.CovariantForwardingThunk) != 0)
            result |= AsyncMethodFlags.CovariantForwardingThunk;
        return result;
    }

    public bool IsWrapperStub(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return IsWrapperStub(methodDesc);
    }

    public bool IsUnboxingStub(MethodDescHandle methodDescHandle)
    {
        MethodDesc methodDesc = _methodDescs[methodDescHandle.Address];
        return methodDesc.IsUnboxingStub;
    }

    public bool IsVarArg(MethodDescHandle methodDescHandle)
    {
        if (!TryGetMethodSignature(methodDescHandle, out ReadOnlySpan<byte> signature) || signature.IsEmpty)
            return false;

        return (SignatureCallingConvention)(signature[0] & 0x0F) == SignatureCallingConvention.VarArgs;
    }

    private sealed class NonValidatedMethodTableQueries : MethodValidation.IMethodTableQueries
    {
        private readonly RuntimeTypeSystem_1 _rts;
        public NonValidatedMethodTableQueries(RuntimeTypeSystem_1 rts)
        {
            _rts = rts;
        }

        public bool SlotIsVtableSlot(TargetPointer methodTablePointer, uint slot)
        {
            return _rts.SlotIsVtableSlot(methodTablePointer, slot);
        }

        public TargetPointer GetAddressOfMethodTableSlot(TargetPointer methodTablePointer, uint slot)
        {
            return _rts.GetAddressOfMethodTableSlot(methodTablePointer, slot);
        }
    }

    // for the benefit of MethodValidation
    private TargetPointer GetAddressOfMethodTableSlot(TargetPointer methodTablePointer, uint slot)
    {
        ITypeHandle typeHandle = GetTypeHandle(methodTablePointer);
        Debug.Assert(_methodTables[typeHandle.Address].IsCanonMT);
        TargetPointer addrOfSlot = GetAddressOfSlot(typeHandle, slot);
        return addrOfSlot;
    }

    private bool SlotIsVtableSlot(TargetPointer methodTablePointer, uint slot)
    {
        ITypeHandle typeHandle = GetTypeHandle(methodTablePointer);
        return slot < GetNumVtableSlots(typeHandle);
    }
    TargetPointer IRuntimeTypeSystem.GetMTOfEnclosingClass(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        return fieldDesc.MTOfEnclosingClass;
    }

    uint IRuntimeTypeSystem.GetFieldDescMemberDef(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        return EcmaMetadataUtils.CreateFieldDef(fieldDesc.DWord1 & (uint)FieldDescFlags1.TokenMask);
    }

    bool IRuntimeTypeSystem.IsFieldDescThreadStatic(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        return (fieldDesc.DWord1 & (uint)FieldDescFlags1.IsThreadStatic) != 0;
    }

    bool IRuntimeTypeSystem.IsFieldDescRVA(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        return (fieldDesc.DWord1 & (uint)FieldDescFlags1.IsRVA) != 0;
    }

    bool IRuntimeTypeSystem.IsFieldDescStatic(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        return (fieldDesc.DWord1 & (uint)FieldDescFlags1.IsStatic) != 0;
    }

    CorElementType IRuntimeTypeSystem.GetFieldDescType(TargetPointer fieldDescPointer)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        // 27 is the number of bits that the type is shifted left. if you change the enum, please change this too.
        return (CorElementType)((fieldDesc.DWord2 & (uint)FieldDescFlags2.TypeMask) >> TYPE_MASK_OFFSET);
    }

    uint IRuntimeTypeSystem.GetFieldDescOffset(TargetPointer fieldDescPointer, FieldDefinition? fieldDef)
    {
        Data.FieldDesc fieldDesc = _target.ProcessedData.GetOrAdd<Data.FieldDesc>(fieldDescPointer);
        // DWord2 packs the 27-bit offset (low bits) with the 5-bit field type (high bits), so the offset
        // must be masked out before comparing against the big-RVA sentinel. The native runtime compares the
        // FieldDesc's m_dwOffset bitfield directly (see FieldDesc::GetOffset in src/coreclr/vm/field.h).
        uint offset = fieldDesc.DWord2 & (uint)FieldDescFlags2.OffsetMask;
        if (offset == _target.ReadGlobal<uint>(Constants.Globals.FieldOffsetBigRVA))
        {
            if (fieldDef is null)
                throw new ArgumentNullException(nameof(fieldDef), "Field definition is required for big RVA fields");
            return (uint)fieldDef.Value.GetRelativeVirtualAddress();
        }
        return offset;
    }

    ITypeHandle? IRuntimeTypeSystem.GetFieldDescApproxTypeHandle(TargetPointer fieldDescPointer)
    {
        try
        {
            TargetPointer enclosingMT = ((IRuntimeTypeSystem)this).GetMTOfEnclosingClass(fieldDescPointer);
            if (enclosingMT == TargetPointer.Null)
                return null;
            ITypeHandle enclosingType = GetTypeHandle(enclosingMT);
            TargetPointer modulePtr = GetModule(enclosingType);
            if (modulePtr == TargetPointer.Null)
                return null;

            ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
            MetadataReader? mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle);
            if (mdReader is null)
                return null;

            uint memberDef = ((IRuntimeTypeSystem)this).GetFieldDescMemberDef(fieldDescPointer);
            FieldDefinitionHandle fieldDefHandle = (FieldDefinitionHandle)MetadataTokens.Handle((int)memberDef);
            FieldDefinition fieldDef = mdReader.GetFieldDefinition(fieldDefHandle);

            return _target.Contracts.Signature.DecodeFieldSignature(fieldDef.Signature, moduleHandle, enclosingType);
        }
        catch
        {
            return null;
        }
    }

    bool IRuntimeTypeSystem.TryGetFieldDescNext(TargetPointer fieldDescPointer, out TargetPointer nextFieldDesc)
    {
        // Bounds check the advance: the FieldDescs of a type form a contiguous array with no terminator,
        // so advancing past the last one would yield a pointer that is not a valid FieldDesc. Locate the
        // enclosing type and return false when this is the final FieldDesc in its list.
        TargetPointer enclosingMT = ((IRuntimeTypeSystem)this).GetMTOfEnclosingClass(fieldDescPointer);
        (TargetPointer listStart, uint fieldDescSize, int totalFields) = GetFieldDescListLayout(GetTypeHandle(enclosingMT));

        TargetPointer lastFieldDesc = listStart + (ulong)(totalFields - 1) * fieldDescSize;
        if (fieldDescPointer == lastFieldDesc)
        {
            nextFieldDesc = TargetPointer.Null;
            return false;
        }
        nextFieldDesc = fieldDescPointer + fieldDescSize;
        return true;
    }

    TargetPointer IRuntimeTypeSystem.GetFieldDescByName(ITypeHandle typeHandle, string fieldName)
    {
        if (!typeHandle.IsMethodTable())
            return TargetPointer.Null;

        TargetPointer modulePtr = GetModule(typeHandle);
        if (modulePtr == TargetPointer.Null)
            return TargetPointer.Null;

        uint typeDefToken = GetTypeDefToken(typeHandle);
        if (typeDefToken == 0)
            return TargetPointer.Null;

        EntityHandle entityHandle = MetadataTokens.EntityHandle((int)typeDefToken);
        if (entityHandle.Kind != HandleKind.TypeDefinition)
            return TargetPointer.Null;

        TypeDefinitionHandle typeDefHandle = (TypeDefinitionHandle)entityHandle;

        ILoader loader = _target.Contracts.Loader;
        ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);
        MetadataReader? md = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle);
        if (md is null)
            return TargetPointer.Null;

        foreach (FieldDefinitionHandle fieldDefHandle in md.GetTypeDefinition(typeDefHandle).GetFields())
        {
            FieldDefinition fieldDef = md.GetFieldDefinition(fieldDefHandle);
            if (md.GetString(fieldDef.Name) == fieldName)
            {
                uint fieldDefToken = (uint)MetadataTokens.GetToken(fieldDefHandle);
                TargetPointer fieldDescPtr = loader.GetModuleLookupMapElement(
                    moduleHandle,
                    ModuleLookupMapKind.FieldDefToDesc,
                    fieldDefToken,
                    out _);
                return fieldDescPtr;
            }
        }

        return TargetPointer.Null;
    }

    private TargetPointer GetStaticAddressHandle(TargetPointer @base, uint offset, bool isRVA, TargetPointer fieldDescPointer, ModuleHandle moduleHandle)
    {
        if (isRVA)
        {
            ILoader loader = _target.Contracts.Loader;
            if (offset == _target.ReadGlobal<uint>(Constants.Globals.FieldOffsetDynamicRVA))
            {
                return loader.GetDynamicIL(moduleHandle, ((IRuntimeTypeSystem)this).GetFieldDescMemberDef(fieldDescPointer));
            }
            TargetPointer peAssembly = loader.GetPEAssembly(moduleHandle);
            return loader.GetFieldAddressFromRva(peAssembly, (int)offset);
        }
        return new TargetPointer(@base + offset);
    }

    private TargetPointer GetFieldDescStaticOrThreadStaticAddress(TargetPointer fieldDescPointer, TargetPointer? thread = null, bool unboxValueTypes = true)
    {
        TargetPointer enclosingMT = ((IRuntimeTypeSystem)this).GetMTOfEnclosingClass(fieldDescPointer);
        ITypeHandle ctx = GetTypeHandle(enclosingMT);
        TargetPointer modulePtr = GetModule(ctx);
        ILoader loader = _target.Contracts.Loader;
        ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);
        CorElementType type = ((IRuntimeTypeSystem)this).GetFieldDescType(fieldDescPointer);
        bool isRVA = ((IRuntimeTypeSystem)this).IsFieldDescRVA(fieldDescPointer);

        TargetPointer @base = TargetPointer.Null;
        if (!isRVA)
        {
            if (type == CorElementType.Class || type == CorElementType.ValueType)
            {
                if (thread.HasValue)
                {
                    @base = GetGCThreadStaticsBasePointer(ctx, thread.Value);
                }
                else
                {
                    @base = GetGCStaticsBasePointer(ctx);
                }
            }
            else
            {
                if (thread.HasValue)
                {
                    @base = GetNonGCThreadStaticsBasePointer(ctx, thread.Value);
                }
                else
                {
                    @base = GetNonGCStaticsBasePointer(ctx);
                }
            }

            if (@base == TargetPointer.Null)
                return TargetPointer.Null;
        }

        MetadataReader mdReader = _target.Contracts.EcmaMetadata.GetMetadata(moduleHandle)!;
        uint token = ((IRuntimeTypeSystem)this).GetFieldDescMemberDef(fieldDescPointer);
        FieldDefinitionHandle fieldHandle = (FieldDefinitionHandle)MetadataTokens.Handle((int)token);
        FieldDefinition fieldDef = mdReader.GetFieldDefinition(fieldHandle);
        uint offset = ((IRuntimeTypeSystem)this).GetFieldDescOffset(fieldDescPointer, fieldDef);
        TargetPointer handleAddr = GetStaticAddressHandle(@base, offset, isRVA, fieldDescPointer, moduleHandle);
        if (unboxValueTypes && type == CorElementType.ValueType && !isRVA)
        {
            TargetPointer objRef = _target.ReadPointer(handleAddr);
            Data.Object obj = _target.ProcessedData.GetOrAdd<Data.Object>(objRef);
            return obj.Data;
        }
        return handleAddr;
    }

    TargetPointer IRuntimeTypeSystem.GetFieldDescStaticAddress(TargetPointer fieldDescPointer, bool unboxValueTypes) => GetFieldDescStaticOrThreadStaticAddress(fieldDescPointer, null, unboxValueTypes);

    TargetPointer IRuntimeTypeSystem.GetFieldDescThreadStaticAddress(TargetPointer fieldDescPointer, TargetPointer thread, bool unboxValueTypes) => GetFieldDescStaticOrThreadStaticAddress(fieldDescPointer, thread, unboxValueTypes);
}
