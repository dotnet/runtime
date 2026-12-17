// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Text;

using ILCompiler.DependencyAnalysis;
using Internal.IL;
using Internal.IL.Stubs;
using Internal.NativeFormat;
using Internal.Text;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using MethodSignature = Internal.TypeSystem.MethodSignature;

namespace ILCompiler
{
    internal enum ValueTypeMapEntryKind : uint
    {
        Data = 0,
        Method = 1,
    }

    internal sealed class ValueTypeMapEvaluation
    {
        private ValueTypeMapEvaluation(MethodDesc method, TypeDesc valueType, ValueTypeMapEntryKind kind)
        {
            Method = method;
            ValueType = valueType;
            Kind = kind;
        }

        public MethodDesc Method { get; }
        public TypeDesc ValueType { get; }
        public ValueTypeMapEntryKind Kind { get; }
        public TypePreinit.ISerializableValue Data { get; private init; }
        public string FallbackReason { get; private init; }

        public static ValueTypeMapEvaluation ForData(MethodDesc method, TypeDesc valueType, TypePreinit.ISerializableValue data)
            => new ValueTypeMapEvaluation(method, valueType, ValueTypeMapEntryKind.Data) { Data = data };

        public static ValueTypeMapEvaluation ForMethod(MethodDesc method, TypeDesc valueType, string reason)
            => new ValueTypeMapEvaluation(method, valueType, ValueTypeMapEntryKind.Method) { FallbackReason = reason };

        public object GetDependencyNode(NodeFactory factory, TypeDesc targetType, TypeDesc valueType, bool isProxy)
            => Kind == ValueTypeMapEntryKind.Data
                ? factory.TypeMapValueData(targetType, valueType, isProxy, this)
                : factory.ExactCallableAddress(Method);
    }

    internal readonly struct ValueExternalTypeMapEntry(string key, MethodDesc method, List<TypeDesc[]> trimTargetClauses)
    {
        public string Key { get; } = key;
        public MethodDesc Method { get; } = method;
        public List<TypeDesc[]> TrimTargetClauses { get; } = trimTargetClauses;
    }

    internal readonly struct ValueProxyTypeMapEntry(TypeDesc sourceType, MethodDesc method, List<TypeDesc[]> trimTargetClauses)
    {
        public TypeDesc SourceType { get; } = sourceType;
        public MethodDesc Method { get; } = method;
        public List<TypeDesc[]> TrimTargetClauses { get; } = trimTargetClauses;
    }

    internal readonly struct ValueTypeMapScanResult<TEntry>(IReadOnlyList<TEntry> entries, MethodDesc throwingMethodStub)
    {
        public IReadOnlyList<TEntry> Entries { get; } = entries;
        public MethodDesc ThrowingMethodStub { get; } = throwingMethodStub;
    }

    internal static class ValueTypeMapSupport
    {
        public static int ComputeValueMapHashCode(TypeDesc targetType, TypeDesc valueType)
            => unchecked((targetType.GetHashCode() * 31) ^ valueType.GetHashCode());

        public static ValueTypeMapEvaluation Evaluate(NodeFactory factory, MethodDesc method)
        {
            TypeDesc valueType = method.Signature.ReturnType;
            string reason;
            try
            {
                TypePreinit.GetterEvaluationResult result = factory.PreinitializationManager.ScanGetter(method);
                if (!result.IsSuccessful)
                {
                    reason = result.FailureReason;
                }
                else
                {
                    MetadataType unpreinitializedOwner = null;
                    if (result.RequiredPreinitializedTypes is not null)
                    {
                        foreach (MetadataType requiredType in result.RequiredPreinitializedTypes)
                        {
                            if (!factory.PreinitializationManager.IsPreinitialized(requiredType))
                            {
                                unpreinitializedOwner = requiredType;
                                break;
                            }
                        }
                    }

                    if (unpreinitializedOwner is not null)
                    {
                        reason = $"Depends on static state of '{unpreinitializedOwner}', whose static constructor is not preinitialized";
                    }
                    else
                    {
                        return ValueTypeMapEvaluation.ForData(method, valueType, result.Value);
                    }
                }
            }
            catch (TypeSystemException ex)
            {
                reason = ex.Message;
            }

            return ValueTypeMapEvaluation.ForMethod(method, valueType, reason);
        }

        public static Dictionary<MethodDesc, int> GetRanks(NodeFactory factory, TypeDesc targetType, TypeDesc valueType, bool isProxy)
        {
            Dictionary<MethodDesc, int> ranks = new Dictionary<MethodDesc, int>();
            TypeMapValueArrayNode array = factory.TypeMapValueArray(targetType, valueType, isProxy);
            int rank = 0;
            foreach (TypeMapValueDataNode node in array.GetSortedNodes())
            {
                ranks.Add(node.Method, rank++);
            }

            return ranks;
        }

        public static uint EncodeEntryValue(NodeFactory factory, ValueTypeMapEvaluation evaluation, Dictionary<MethodDesc, int> ranks)
        {
            if (evaluation.Kind == ValueTypeMapEntryKind.Data)
            {
                return ((uint)ranks[evaluation.Method] << 1) | (uint)ValueTypeMapEntryKind.Data;
            }

            uint methodFixup = factory.GetCommonFixupIndex(factory.ExactCallableAddress(evaluation.Method));
            return (methodFixup << 1) | (uint)ValueTypeMapEntryKind.Method;
        }

        public static Vertex CreateMapHeader(
            NodeFactory factory,
            NativeWriter writer,
            INativeFormatTypeReferenceProvider externalReferences,
            TypeDesc targetType,
            TypeDesc valueType,
            bool isProxy,
            Vertex hashTable)
        {
            Vertex targetVertex = externalReferences.EncodeReferenceToType(writer, targetType, null);
            Vertex valueVertex = externalReferences.EncodeReferenceToType(writer, valueType, null);
            Vertex validStateVertex = writer.GetUnsignedConstant(1);

            TypeMapValueArrayNode array = factory.TypeMapValueArray(targetType, valueType, isProxy);
            uint dataTableIndexPlusOne = array.ShouldSkipEmittingObjectNode(factory) ? 0 : factory.GetCommonFixupIndex(array) + 1;
            Vertex dataTableVertex = writer.GetUnsignedConstant(dataTableIndexPlusOne);

            return writer.GetTuple(
                writer.GetTuple(writer.GetTuple(targetVertex, valueVertex), validStateVertex, dataTableVertex),
                hashTable);
        }

        public static Vertex CreateInvalidMapHeader(
            NativeWriter writer,
            INativeFormatTypeReferenceProvider externalReferences,
            TypeDesc targetType,
            TypeDesc valueType,
            MethodDesc throwingMethodStub)
        {
            Vertex targetVertex = externalReferences.EncodeReferenceToType(writer, targetType, null);
            Vertex valueVertex = externalReferences.EncodeReferenceToType(writer, valueType, null);
            Vertex invalidStateVertex = writer.GetUnsignedConstant(0);
            Vertex exceptionStubVertex = externalReferences.EncodeReferenceToMethod(writer, throwingMethodStub);
            return writer.GetTuple(writer.GetTuple(targetVertex, valueVertex), invalidStateVertex, exceptionStubVertex);
        }
    }

    internal static class ValueTypeMapScanner
    {
        private enum ValueAttributeKind
        {
            None,
            TypeMapTypeTarget,
            TypeMap,
            TypeMapAssociation,
        }

        private readonly struct OptionalTypeWithSerializedName(TypeDesc type, string serializedName)
        {
            public TypeDesc Type { get; } = type;
            public string SerializedName { get; } = serializedName;
        }

        private readonly struct OptionalCustomAttributeTypeProvider(EcmaModule module) : ICustomAttributeTypeProvider<OptionalTypeWithSerializedName>
        {
            private readonly CustomAttributeTypeProvider _provider = new CustomAttributeTypeProvider(module);

            public OptionalTypeWithSerializedName GetPrimitiveType(PrimitiveTypeCode typeCode)
                => new OptionalTypeWithSerializedName(_provider.GetPrimitiveType(typeCode), string.Empty);

            public OptionalTypeWithSerializedName GetSystemType()
                => new OptionalTypeWithSerializedName(_provider.GetSystemType(), string.Empty);

            public OptionalTypeWithSerializedName GetSZArrayType(OptionalTypeWithSerializedName elementType)
                => new OptionalTypeWithSerializedName(elementType.Type?.MakeArrayType(), elementType.SerializedName ?? string.Empty);

            public OptionalTypeWithSerializedName GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
                => new OptionalTypeWithSerializedName(_provider.GetTypeFromDefinition(reader, handle, rawTypeKind), string.Empty);

            public OptionalTypeWithSerializedName GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
                => new OptionalTypeWithSerializedName(module.GetObject(handle, NotFoundBehavior.ReturnNull) as TypeDesc, string.Empty);

            public OptionalTypeWithSerializedName GetTypeFromSpecification(MetadataReader reader, TypeSpecificationHandle handle, byte rawTypeKind)
                => new OptionalTypeWithSerializedName(module.GetObject(handle, NotFoundBehavior.ReturnNull) as TypeDesc, string.Empty);

            public OptionalTypeWithSerializedName GetTypeFromSerializedName(string name)
            {
                if (name is null)
                {
                    return new OptionalTypeWithSerializedName(null, null);
                }

                TypeDesc resolved = module.GetTypeByCustomAttributeTypeName(name, throwIfNotFound: false);
                return new OptionalTypeWithSerializedName(resolved, name);
            }

            public PrimitiveTypeCode GetUnderlyingEnumType(OptionalTypeWithSerializedName type)
                => _provider.GetUnderlyingEnumType(type.Type);

            public bool IsSystemType(OptionalTypeWithSerializedName type)
                => type.Type is not null && _provider.IsSystemType(type.Type);
        }

        private sealed class ValueTypeMapThrowingStub : ILStubMethod
        {
            private readonly byte[] _name;

            public ValueTypeMapThrowingStub(TypeDesc owningType, TypeDesc targetType, TypeDesc valueType, bool isProxy, TypeSystemException ex)
            {
                OwningType = owningType;
                Exception = ex;
                _name = Encoding.UTF8.GetBytes($"InvalidValueTypeMapStub_{targetType}_{valueType}_{(isProxy ? "Proxy" : "External")}");
            }

            public TypeSystemException Exception { get; }
            public override Utf8Span Name => _name;
            public override MethodIL EmitIL() => TypeSystemThrowingILEmitter.EmitIL(this, Exception);
            protected override int CompareToImpl(MethodDesc other, TypeSystemComparer comparer)
                => Name.AsSpan().SequenceCompareTo(other.Name.AsSpan());
            public override bool IsPInvoke => false;
            public override string DiagnosticName => GetName();
            protected override int ClassCode => -1472918361;
            public override TypeDesc OwningType { get; }
            public override MethodSignature Signature => new MethodSignature(MethodSignatureFlags.Static, 0, Context.GetWellKnownType(WellKnownType.Void), []);
            public override TypeSystemContext Context => OwningType.Context;
        }

        public static ValueTypeMapScanResult<ValueExternalTypeMapEntry> ScanExternal(TypeDesc targetType, TypeDesc valueType, ModuleDesc stubModule)
        {
            List<ValueExternalTypeMapEntry> entries = [];
            Dictionary<string, int> keyToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            MethodDesc throwingStub = ScanHolders(
                targetType,
                valueType,
                stubModule,
                isProxy: false,
                (method, ecmaModule, attr) =>
                {
                    CustomAttributeValue<OptionalTypeWithSerializedName> attrValue = attr.DecodeValue(new OptionalCustomAttributeTypeProvider(ecmaModule));
                    string key;
                    TypeDesc[] trimTargets;

                    switch (attrValue.FixedArguments)
                    {
                        case [{ Value: string k }]:
                            key = k;
                            trimTargets = Array.Empty<TypeDesc>();
                            break;

                        case [{ Value: null }]:
                        case [{ Value: null }, _]:
                            ThrowHelper.ThrowBadImageFormatException();
                            return;

                        case [{ Value: string k }, { Value: ImmutableArray<CustomAttributeTypedArgument<OptionalTypeWithSerializedName>> rawTrimTargets }]:
                            key = k;
                            if (!TryExtractTrimTargets(rawTrimTargets, out trimTargets))
                            {
                                return;
                            }
                            break;

                        default:
                            ThrowHelper.ThrowBadImageFormatException();
                            return;
                    }

                    if (keyToIndex.TryGetValue(key, out int existingIndex))
                    {
                        ValueExternalTypeMapEntry existing = entries[existingIndex];
                        if (existing.Method != method)
                        {
                            ThrowHelper.ThrowBadImageFormatException();
                        }

                        existing.TrimTargetClauses.Add(trimTargets);
                    }
                    else
                    {
                        keyToIndex.Add(key, entries.Count);
                        entries.Add(new ValueExternalTypeMapEntry(key, method, [trimTargets]));
                    }
                });

            return new ValueTypeMapScanResult<ValueExternalTypeMapEntry>(entries, throwingStub);
        }

        public static ValueTypeMapScanResult<ValueProxyTypeMapEntry> ScanProxy(TypeDesc targetType, TypeDesc valueType, ModuleDesc stubModule)
        {
            List<ValueProxyTypeMapEntry> entries = [];
            Dictionary<TypeDesc, int> sourceToIndex = [];
            MethodDesc throwingStub = ScanHolders(
                targetType,
                valueType,
                stubModule,
                isProxy: true,
                (method, ecmaModule, attr) =>
                {
                    CustomAttributeValue<OptionalTypeWithSerializedName> attrValue = attr.DecodeValue(new OptionalCustomAttributeTypeProvider(ecmaModule));
                    OptionalTypeWithSerializedName sourceArg;
                    TypeDesc[] trimTargets;

                    switch (attrValue.FixedArguments)
                    {
                        case [{ Value: OptionalTypeWithSerializedName s }]:
                            sourceArg = s;
                            trimTargets = Array.Empty<TypeDesc>();
                            break;

                        case [{ Value: OptionalTypeWithSerializedName s }, { Value: ImmutableArray<CustomAttributeTypedArgument<OptionalTypeWithSerializedName>> rawTrimTargets }]:
                            sourceArg = s;
                            if (sourceArg.SerializedName is null)
                            {
                                ThrowHelper.ThrowBadImageFormatException();
                                return;
                            }

                            if (!TryExtractTrimTargets(rawTrimTargets, out trimTargets))
                            {
                                return;
                            }
                            break;

                        default:
                            ThrowHelper.ThrowBadImageFormatException();
                            return;
                    }

                    if (sourceArg.SerializedName is null)
                    {
                        ThrowHelper.ThrowBadImageFormatException();
                        return;
                    }

                    if (!IsValidConditionType(sourceArg.Type))
                    {
                        return;
                    }

                    TypeDesc sourceType = sourceArg.Type;
                    if (sourceToIndex.TryGetValue(sourceType, out int existingIndex))
                    {
                        ValueProxyTypeMapEntry existing = entries[existingIndex];
                        if (existing.Method != method)
                        {
                            ThrowHelper.ThrowBadImageFormatException();
                        }

                        existing.TrimTargetClauses.Add(trimTargets);
                    }
                    else
                    {
                        sourceToIndex.Add(sourceType, entries.Count);
                        entries.Add(new ValueProxyTypeMapEntry(sourceType, method, [trimTargets]));
                    }
                });

            return new ValueTypeMapScanResult<ValueProxyTypeMapEntry>(entries, throwingStub);
        }

        private static bool TryExtractTrimTargets(
            ImmutableArray<CustomAttributeTypedArgument<OptionalTypeWithSerializedName>> rawTrimTargets,
            out TypeDesc[] trimTargets)
        {
            if (rawTrimTargets.IsDefaultOrEmpty)
            {
                trimTargets = Array.Empty<TypeDesc>();
                return true;
            }

            TypeDesc[] result = new TypeDesc[rawTrimTargets.Length];
            for (int i = 0; i < rawTrimTargets.Length; i++)
            {
                OptionalTypeWithSerializedName item = (OptionalTypeWithSerializedName)rawTrimTargets[i].Value;
                if (item.SerializedName is null)
                {
                    ThrowHelper.ThrowBadImageFormatException();
                }

                if (!IsValidConditionType(item.Type))
                {
                    trimTargets = null;
                    return false;
                }

                result[i] = item.Type;
            }

            trimTargets = result;
            return true;
        }

        private static MethodDesc ScanHolders(
            TypeDesc targetType,
            TypeDesc valueType,
            ModuleDesc stubModule,
            bool isProxy,
            Action<MethodDesc, EcmaModule, CustomAttribute> processEntryAttribute)
        {
            if (!IsValidHolderType(targetType))
            {
                return null;
            }

            HashSet<TypeDesc> visitedHolders = [targetType];
            Queue<TypeDesc> holdersQueue = new Queue<TypeDesc>();
            holdersQueue.Enqueue(targetType);

            ValueAttributeKind desiredMethodAttrKind = isProxy ? ValueAttributeKind.TypeMapAssociation : ValueAttributeKind.TypeMap;

            try
            {
                while (holdersQueue.Count > 0)
                {
                    TypeDesc holderType = holdersQueue.Dequeue();
                    EcmaType ecmaHolder = (EcmaType)holderType.GetTypeDefinition();
                    EcmaModule ecmaModule = ecmaHolder.Module;
                    MetadataReader reader = ecmaModule.MetadataReader;

                    foreach (CustomAttributeHandle attrHandle in reader.GetCustomAttributes(ecmaHolder.Handle))
                    {
                        if (GetAttributeKind(ecmaModule, attrHandle) != ValueAttributeKind.TypeMapTypeTarget)
                        {
                            continue;
                        }

                        CustomAttribute attr = reader.GetCustomAttribute(attrHandle);
                        CustomAttributeValue<OptionalTypeWithSerializedName> attrValue = attr.DecodeValue(new OptionalCustomAttributeTypeProvider(ecmaModule));

                        TypeDesc nextHolder = null;
                        switch (attrValue.FixedArguments)
                        {
                            case [{ Value: OptionalTypeWithSerializedName tsn }]:
                                if (tsn.SerializedName is null)
                                {
                                    ThrowHelper.ThrowBadImageFormatException();
                                }

                                nextHolder = tsn.Type;
                                break;

                            case [{ Value: string typeName }]:
                                if (typeName.Length > 0)
                                {
                                    nextHolder = ecmaModule.GetTypeByCustomAttributeTypeName(typeName, throwIfNotFound: false);
                                }
                                break;

                            case [{ Value: null }]:
                                ThrowHelper.ThrowBadImageFormatException();
                                break;

                            default:
                                ThrowHelper.ThrowBadImageFormatException();
                                break;
                        }

                        if (nextHolder is not null && IsValidHolderType(nextHolder) && visitedHolders.Add(nextHolder))
                        {
                            holdersQueue.Enqueue(nextHolder);
                        }
                    }

                    foreach (MethodDefinitionHandle methodHandle in ecmaHolder.MetadataReader.GetTypeDefinition(ecmaHolder.Handle).GetMethods())
                    {
                        CustomAttributeHandleCollection methodAttrs = reader.GetCustomAttributes(methodHandle);
                        bool hasMatchingAttr = false;
                        foreach (CustomAttributeHandle attrHandle in methodAttrs)
                        {
                            if (GetAttributeKind(ecmaModule, attrHandle) == desiredMethodAttrKind)
                            {
                                hasMatchingAttr = true;
                                break;
                            }
                        }

                        if (!hasMatchingAttr)
                        {
                            continue;
                        }

                        EcmaMethod typicalMethod = ecmaModule.GetMethod(methodHandle);
                        if (typicalMethod.IsConstructor || typicalMethod.IsStaticConstructor || typicalMethod.HasInstantiation)
                        {
                            continue;
                        }

                        MethodDesc method = holderType is InstantiatedType instantiatedHolder
                            ? ecmaModule.Context.GetMethodForInstantiatedType(typicalMethod, instantiatedHolder)
                            : typicalMethod;

                        MethodSignature sig;
                        try
                        {
                            sig = method.Signature;
                        }
                        catch (TypeSystemException)
                        {
                            continue;
                        }

                        if (!sig.IsStatic || sig.Length != 0 || sig.ReturnType != valueType)
                        {
                            continue;
                        }

                        foreach (CustomAttributeHandle attrHandle in methodAttrs)
                        {
                            if (GetAttributeKind(ecmaModule, attrHandle) == desiredMethodAttrKind)
                            {
                                processEntryAttribute(method, ecmaModule, reader.GetCustomAttribute(attrHandle));
                            }
                        }
                    }
                }
            }
            catch (TypeSystemException ex)
            {
                return new ValueTypeMapThrowingStub(stubModule.GetGlobalModuleType(), targetType, valueType, isProxy, ex);
            }

            return null;
        }

        private static bool IsValidConditionType(TypeDesc type)
            => type is not null && (type.IsGenericDefinition || !type.ContainsSignatureVariables(treatGenericParameterLikeSignatureVariable: true));

        private static bool IsValidHolderType(TypeDesc type)
        {
            return type.IsDefType
                && !type.IsInterface
                && !type.IsGenericDefinition
                && !type.ContainsSignatureVariables(treatGenericParameterLikeSignatureVariable: true)
                && !type.IsCanonicalSubtype(CanonicalFormKind.Any)
                && type.GetTypeDefinition() is EcmaType;
        }

        private static ValueAttributeKind GetAttributeKind(EcmaModule module, CustomAttributeHandle attrHandle)
        {
            if (!MetadataExtensions.GetAttributeTypeAndConstructor(module.MetadataReader, attrHandle, out EntityHandle attributeTypeHandle, out _))
            {
                return ValueAttributeKind.None;
            }

            if (module.GetObject(attributeTypeHandle, NotFoundBehavior.ReturnNull) is not MetadataType attrType
                || attrType.Namespace != "System.Runtime.InteropServices"u8)
            {
                return ValueAttributeKind.None;
            }

            if (attrType.Name == "TypeMapTypeTargetAttribute"u8)
                return ValueAttributeKind.TypeMapTypeTarget;
            if (attrType.Name == "TypeMapAttribute"u8)
                return ValueAttributeKind.TypeMap;
            if (attrType.Name == "TypeMapAssociationAttribute"u8)
                return ValueAttributeKind.TypeMapAssociation;

            return ValueAttributeKind.None;
        }
    }
}
