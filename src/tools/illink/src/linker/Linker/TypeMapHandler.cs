// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Mono.Cecil;
using Mono.Linker.Steps;

using CustomAttributeWithOrigin = (Mono.Cecil.CustomAttribute Attribute, Mono.Cecil.AssemblyDefinition Origin);

namespace Mono.Linker
{
    sealed class TypeMapHandler
    {
        TypeMapResolver _lazyTypeMapResolver = null!;
        LinkContext _context = null!;
        MarkStep _markStep = null!;

        // [trim target: [type map group: custom attributes with assembly origin]]
        readonly Dictionary<TypeDefinition, Dictionary<TypeReference, List<CustomAttributeWithOrigin>>> _unmarkedExternalTypeMapEntries = [];

        // [source type: [type map group: custom attributes]]
        readonly Dictionary<TypeDefinition, Dictionary<TypeReference, List<CustomAttributeWithOrigin>>> _unmarkedProxyTypeMapEntries = [];

        // CustomAttributes that we want to mark when the type mapping APIs are used.
        // [type map group: custom attributes]
        Dictionary<TypeReference, List<CustomAttributeWithOrigin>> _pendingExternalTypeMapEntries = null!;
        Dictionary<TypeReference, List<CustomAttributeWithOrigin>> _pendingProxyTypeMapEntries = null!;

        // [type map group: (custom attribute, resolved target assembly)]
        // The resolved target assembly is null if it could not be found. In that case, the attribute will not be marked.
        Dictionary<TypeReference, List<(CustomAttributeWithOrigin Attr, AssemblyDefinition? TargetAssembly)>> _pendingAssemblyTargets = null!;

        // [target assembly: (type map group, custom attribute, calling method)]
        // When a type map group is seen, assembly targets whose referenced assembly has not yet been marked are moved here.
        // When the referenced assembly is eventually marked (due to a TypeMap entry being marked), all pending entries for
        // it are also marked.
        Dictionary<AssemblyDefinition, List<(TypeReference Group, CustomAttributeWithOrigin Attr, MethodDefinition? CallingMethod)>> _pendingAssemblyTargetsByAssembly = null!;

        HashSet<TypeReference> _referencedExternalTypeMaps = null!;
        HashSet<TypeReference> _referencedProxyTypeMaps = null!;

        TypeReferenceEqualityComparer _typeReferenceEqualityComparer = null!;
        HashSet<(TypeReference TargetType, TypeReference ValueType, bool IsProxy, bool IsLibraryMode)> _seenValueTypeMaps = null!;
        readonly HashSet<TypeDefinition> _seenProcessTypes = [];
        readonly HashSet<TypeDefinition> _seenInstantiatedTypes = [];
        readonly Dictionary<TypeDefinition, List<PendingValueEntry>> _pendingValueEntriesByProcessType = [];
        readonly Dictionary<TypeDefinition, List<PendingValueEntry>> _pendingValueEntriesByInstantiatedType = [];

        public TypeMapHandler()
        {
        }

        [Conditional("DEBUG")]
        private void EnsureInitialized()
        {
            if (_lazyTypeMapResolver is null)
                throw new InvalidOperationException("TypeMapHandler not initialized");
        }

        public void Initialize(LinkContext context, MarkStep markStep, AssemblyDefinition? entryPointAssembly)
        {
            _context = context;
            _markStep = markStep;
            var typeReferenceEqualityComparer = new TypeReferenceEqualityComparer(context);
            _typeReferenceEqualityComparer = typeReferenceEqualityComparer;
            _seenValueTypeMaps = new(new ValueTypeMapKeyComparer(typeReferenceEqualityComparer));
            _pendingExternalTypeMapEntries = new(typeReferenceEqualityComparer);
            _pendingProxyTypeMapEntries = new(typeReferenceEqualityComparer);
            _pendingAssemblyTargets = new(typeReferenceEqualityComparer);
            _pendingAssemblyTargetsByAssembly = [];
            _referencedExternalTypeMaps = new(typeReferenceEqualityComparer);
            _referencedProxyTypeMaps = new(typeReferenceEqualityComparer);
            var typeMapResolver = new TypeMapResolver(entryPointAssembly);
            typeMapResolver.Resolve(context, this);
            _lazyTypeMapResolver = typeMapResolver;
        }

        public void ProcessExternalTypeMapGroupSeen(MethodDefinition callingMethod, TypeReference typeMapGroup)
        {
            EnsureInitialized();
            _referencedExternalTypeMaps.Add(typeMapGroup);
            if (_pendingExternalTypeMapEntries.Remove(typeMapGroup, out List<CustomAttributeWithOrigin>? pendingEntries))
            {
                foreach (var entry in pendingEntries)
                {
                    MarkTypeMapAttribute(entry, new DependencyInfo(DependencyKind.TypeMapEntry, callingMethod));
                }
            }
            if (_pendingAssemblyTargets.Remove(typeMapGroup, out List<(CustomAttributeWithOrigin Attr, AssemblyDefinition? TargetAssembly)>? assemblyTargets))
            {
                foreach (var (entry, targetAssembly) in assemblyTargets)
                {
                    MarkAssemblyTargetIfReady(typeMapGroup, entry, targetAssembly, callingMethod);
                }
            }
        }

        public void ProcessProxyTypeMapGroupSeen(MethodDefinition callingMethod, TypeReference typeMapGroup)
        {
            EnsureInitialized();
            _referencedProxyTypeMaps.Add(typeMapGroup);
            if (_pendingProxyTypeMapEntries.Remove(typeMapGroup, out List<CustomAttributeWithOrigin>? pendingEntries))
            {
                foreach (var entry in pendingEntries)
                {
                    MarkTypeMapAttribute(entry, new DependencyInfo(DependencyKind.TypeMapEntry, callingMethod));
                }
            }
            if (_pendingAssemblyTargets.Remove(typeMapGroup, out List<(CustomAttributeWithOrigin Attr, AssemblyDefinition? TargetAssembly)>? assemblyTargets))
            {
                foreach (var (entry, targetAssembly) in assemblyTargets)
                {
                    MarkAssemblyTargetIfReady(typeMapGroup, entry, targetAssembly, callingMethod);
                }
            }
        }

        void MarkTypeMapAttribute(CustomAttributeWithOrigin entry, DependencyInfo info)
        {
            _markStep.MarkCustomAttribute(entry.Attribute, info, new MessageOrigin(entry.Origin));
            _markStep.MarkAssembly(entry.Origin, info, new MessageOrigin(entry.Origin));

            // Mark the target type as instantiated
            if (entry.TargetType is { } targetType
                && _context.Resolve(UnwrapToResolvableType(targetType)) is TypeDefinition targetTypeDef)
                _markStep.MarkRequirementsForInstantiatedTypes(targetTypeDef);
        }

        void MarkAssemblyTargetIfReady(TypeReference typeMapGroup, CustomAttributeWithOrigin entry, AssemblyDefinition? targetAssembly, MethodDefinition? callingMethod)
        {
            // If the target assembly could not be resolved (it is not present in the linker input),
            // the attribute cannot safely be kept: at runtime Assembly.Load would throw
            // FileNotFoundException. Drop it silently; the assembly simply does not participate
            // in the type map.
            if (targetAssembly is null)
                return;

            if (_context.Annotations.IsMarked(targetAssembly))
            {
                // Target assembly is already marked. Ideally we would only keep the attribute when the
                // assembly has at least one surviving TypeMap/TypeMapAssociation entry, but checking that
                // here would add complexity for a narrow case. We accept this slight over-approximation.
                MarkTypeMapAttribute(entry, new DependencyInfo(DependencyKind.TypeMapAssemblyTarget, callingMethod));
            }
            else
            {
                // Target assembly is not yet marked. Defer: mark when (if) the assembly eventually gets marked.
                _pendingAssemblyTargetsByAssembly.AddToList(targetAssembly, (typeMapGroup, entry, callingMethod));
            }
        }

        // Called from MarkStep.MarkAssembly whenever an assembly is first marked (for any reason).
        // This ensures that pending TypeMapAssemblyTarget attributes are flushed regardless of
        // the order in which assemblies are visited.
        internal void TriggerPendingAssemblyTargets(AssemblyDefinition newlyMarkedAssembly)
        {
            if (!_pendingAssemblyTargetsByAssembly.Remove(newlyMarkedAssembly, out List<(TypeReference Group, CustomAttributeWithOrigin Attr, MethodDefinition? CallingMethod)>? waiting))
                return;

            foreach (var (_, attr, callingMethod) in waiting)
                MarkTypeMapAttribute(attr, new DependencyInfo(DependencyKind.TypeMapAssemblyTarget, callingMethod));
        }

        public void ProcessType(TypeDefinition definition)
        {
            EnsureInitialized();
            RecordTargetTypeSeen(definition, _unmarkedExternalTypeMapEntries, _referencedExternalTypeMaps, _pendingExternalTypeMapEntries);

            if (_seenProcessTypes.Add(definition) && _pendingValueEntriesByProcessType.Remove(definition, out List<PendingValueEntry>? waiting))
            {
                foreach (PendingValueEntry entry in waiting)
                {
                    entry.OnProcessTypeSeen(definition, this);
                }
            }
        }

        void RecordTargetTypeSeen(
            TypeDefinition targetType,
            Dictionary<TypeDefinition, Dictionary<TypeReference, List<CustomAttributeWithOrigin>>> unmarkedTypeMapAttributes,
            HashSet<TypeReference> referenceTypeMapGroups,
            Dictionary<TypeReference, List<CustomAttributeWithOrigin>> typeMapAttributesPendingUniverseMarking)
        {
            if (!unmarkedTypeMapAttributes.Remove(targetType, out Dictionary<TypeReference, List<CustomAttributeWithOrigin>>? entries))
                return;

            foreach (var (typeMapGroup, attributes) in entries)
            {
                if (referenceTypeMapGroups.Contains(typeMapGroup))
                {
                    foreach (var attr in attributes)
                    {
                        MarkTypeMapAttribute(attr, new DependencyInfo(DependencyKind.TypeMapEntry, targetType));
                    }
                }
                else if (!typeMapAttributesPendingUniverseMarking.TryGetValue(typeMapGroup, out List<CustomAttributeWithOrigin>? value))
                {
                    typeMapAttributesPendingUniverseMarking[typeMapGroup] = [.. attributes];
                }
                else
                {
                    value.AddRange(attributes);
                }
            }
        }

        public void ProcessInstantiated(TypeDefinition definition)
        {
            EnsureInitialized();
            RecordTargetTypeSeen(definition, _unmarkedProxyTypeMapEntries, _referencedProxyTypeMaps, _pendingProxyTypeMapEntries);

            if (_seenInstantiatedTypes.Add(definition) && _pendingValueEntriesByInstantiatedType.Remove(definition, out List<PendingValueEntry>? waiting))
            {
                foreach (PendingValueEntry entry in waiting)
                {
                    entry.OnInstantiatedTypeSeen(this);
                }
            }
        }

        void AddExternalTypeMapEntry(TypeReference group, CustomAttributeWithOrigin attr)
        {
            if (attr.Attribute.ConstructorArguments is [_, _, { Value: TypeReference trimTarget }])
            {
                RecordTypeMapEntry(attr, group, UnwrapToResolvableType(trimTarget), _unmarkedExternalTypeMapEntries, _referencedExternalTypeMaps, _pendingExternalTypeMapEntries);
            }
            else if (attr.Attribute.ConstructorArguments is [_, { Value: TypeReference }])
            {
                // There's no trim target, so include the attribute unconditionally.
                RecordTypeMapEntry(attr, group, null, _unmarkedExternalTypeMapEntries, _referencedExternalTypeMaps, _pendingExternalTypeMapEntries);
            }
            // Invalid attribute, skip it.
            // Let the runtime handle the failure.
        }

        void AddProxyTypeMapEntry(TypeReference group, CustomAttributeWithOrigin attr)
        {
            if (attr.Attribute.ConstructorArguments is [{ Value: TypeReference sourceType }, _])
            {
                // This is a TypeMapAssociationAttribute with two constructor type arguments (source and proxy).
                RecordTypeMapEntry(attr, group, UnwrapToResolvableType(sourceType), _unmarkedProxyTypeMapEntries, _referencedProxyTypeMaps, _pendingProxyTypeMapEntries);
                return;
            }
            // Invalid attribute, skip it.
            // Let the runtime handle the failure.
        }

        /// <summary>
        /// Strips non-resolvable <see cref="TypeSpecification"/> wrappers (array, pointer, byref, etc.)
        /// from <paramref name="type"/> until a <see cref="TypeDefinition"/> or <see cref="GenericInstanceType"/>
        /// is reached. Both of those are resolvable by <see cref="LinkContext.Resolve"/>.
        /// </summary>
        static TypeReference UnwrapToResolvableType(TypeReference type)
        {
            while (type is TypeSpecification { ElementType: var elementType } and not GenericInstanceType)
                type = elementType;
            return type;
        }

        private void AddAssemblyTarget(TypeReference typeMapGroup, CustomAttributeWithOrigin attr, AssemblyDefinition? resolvedTargetAssembly)
        {
            // Validate attribute
            if (attr.Attribute.ConstructorArguments is not ([{ Value: string }]))
                return;

            // If the type map group has been seen, process the attribute immediately.
            if (_referencedExternalTypeMaps.Contains(typeMapGroup) || _referencedProxyTypeMaps.Contains(typeMapGroup))
            {
                MarkAssemblyTargetIfReady(typeMapGroup, attr, resolvedTargetAssembly, callingMethod: null);
                return;
            }

            // Otherwise, it's pending until the type map group is seen.
            // Note: resolvedTargetAssembly may be null if the assembly could not be resolved (e.g., it doesn't
            // exist in the input). In that case the attribute will be dropped (not marked) when the group is seen.
            _pendingAssemblyTargets.AddToList(typeMapGroup, (attr, resolvedTargetAssembly));
        }


        void RecordTypeMapEntry(CustomAttributeWithOrigin attr, TypeReference group, TypeReference? dependencySource, Dictionary<TypeDefinition, Dictionary<TypeReference, List<CustomAttributeWithOrigin>>> pendingDependencySourceMarking, HashSet<TypeReference> seenTypeGroups, Dictionary<TypeReference, List<CustomAttributeWithOrigin>> pendingTypeMapGroupMarking)
        {
            if (dependencySource is null)
            {
                // Mark or directly add to pending group
                if (seenTypeGroups.Contains(group))
                {
                    // If there's no trim target, we can just mark the attribute.
                    MarkTypeMapAttribute(attr, new DependencyInfo(DependencyKind.TypeMapEntry, null));
                    return;
                }
                else
                {
                    pendingTypeMapGroupMarking.AddToList(group, attr);
                    return;
                }
            }

            TypeDefinition? dependencyTypeDef = _context.Resolve(dependencySource);
            if (dependencyTypeDef is null)
            {
                return; // Couldn't find the type we were asked about.
            }

            if (attr.DependencySourceRequiresTarget(_context, dependencyTypeDef))
            {
                if (seenTypeGroups.Contains(group))
                {
                    MarkTypeMapAttribute(attr, new DependencyInfo(DependencyKind.TypeMapEntry, dependencySource));
                }
                else
                {
                    pendingTypeMapGroupMarking.AddToList(group, attr);
                }
            }
            else
            {
                if (!pendingDependencySourceMarking.TryGetValue(dependencyTypeDef, out Dictionary<TypeReference, List<CustomAttributeWithOrigin>>? entries))
                {
                    entries = new(new TypeReferenceEqualityComparer(_context)) {
                        { group, [] }
                    };
                    pendingDependencySourceMarking[dependencyTypeDef] = entries;
                }

                entries.AddToList(group, attr);
            }
        }

        public static bool IsTypeMapAttributeType(TypeDefinition type)
        {
            return type is
            {
                Namespace: "System.Runtime.InteropServices",
                Name: "TypeMapAttribute`1" or "TypeMapAssociationAttribute`1" or "TypeMapAssemblyTargetAttribute`1"
                    or "TypeMapAttribute" or "TypeMapAssociationAttribute" or "TypeMapTypeTargetAttribute"
            };
        }

        public static bool IsValueTypeMapAttributeType(TypeReference type)
        {
            return type is
            {
                Namespace: "System.Runtime.InteropServices",
                Name: "TypeMapAttribute" or "TypeMapAssociationAttribute" or "TypeMapTypeTargetAttribute"
            };
        }

        public void ProcessValueTypeMapSeen(MethodDefinition callingMethod, TypeReference targetType, TypeReference valueType, bool isProxy)
        {
            EnsureInitialized();

            bool isLibraryMode = _context.Annotations.IsLibraryRootAssembly(callingMethod.Module.Assembly);
            if (_seenValueTypeMaps.Contains((targetType, valueType, isProxy, true))
                || !_seenValueTypeMaps.Add((targetType, valueType, isProxy, isLibraryMode)))
            {
                return;
            }

            // Always mark the root target type and value type from the generic instantiation.
            var callInfo = new DependencyInfo(DependencyKind.TypeMapEntry, callingMethod);
            var callOrigin = new MessageOrigin(callingMethod);
            _markStep.MarkType(targetType, callInfo, callOrigin);
            _markStep.MarkType(valueType, callInfo, callOrigin);

            if (!IsValidHolderTypeReference(targetType, out TypeDefinition? rootHolderDef))
            {
                return;
            }

            HashSet<TypeReference> visitedHolders = new(_typeReferenceEqualityComparer);
            Queue<ValueHolderNode> holdersQueue = new();

            visitedHolders.Add(targetType);
            holdersQueue.Enqueue(new ValueHolderNode(targetType, rootHolderDef, parent: null, parentLinkAttribute: null, callingMethod));

            while (holdersQueue.Count > 0)
            {
                ValueHolderNode holder = holdersQueue.Dequeue();
                if (isLibraryMode)
                {
                    holder.MarkPath(this);
                }

                if (holder.HolderTypeDef.HasCustomAttributes)
                {
                    foreach (CustomAttribute attr in holder.HolderTypeDef.CustomAttributes)
                    {
                        if (attr.AttributeType is not { Namespace: "System.Runtime.InteropServices", Name: "TypeMapTypeTargetAttribute" }
                            || !attr.HasConstructorArguments
                            || attr.ConstructorArguments.Count != 1)
                        {
                            continue;
                        }

                        CustomAttributeArgument arg = attr.ConstructorArguments[0];
                        if (arg.Value is null)
                        {
                            // Preserve malformed null-target attribute so runtime validation sees it.
                            holder.MarkPath(this);
                            _markStep.MarkCustomAttribute(attr, callInfo, new MessageOrigin(holder.HolderTypeDef));
                            continue;
                        }

                        TypeReference? nextHolderRef = null;
                        if (arg.Type is { Namespace: "System", Name: "Type" } && arg.Value is TypeReference directTypeRef)
                        {
                            nextHolderRef = directTypeRef;
                        }
                        else if (arg.Type is { Namespace: "System", Name: "String" } && arg.Value is string typeName)
                        {
                            _context.TypeNameResolver.TryResolveTypeName(
                                holder.HolderTypeDef.Module.Assembly,
                                typeName,
                                fallbackToCoreLib: true,
                                out nextHolderRef,
                                out _);
                        }

                        if (nextHolderRef is not null
                            && IsValidHolderTypeReference(nextHolderRef, out TypeDefinition? nextHolderDef))
                        {
                            if (visitedHolders.Add(nextHolderRef))
                            {
                                holdersQueue.Enqueue(new ValueHolderNode(nextHolderRef, nextHolderDef, holder, attr, callingMethod));
                            }
                            else if (isLibraryMode)
                            {
                                _markStep.MarkCustomAttribute(attr, callInfo, new MessageOrigin(holder.HolderTypeDef));
                            }
                        }
                        else if (isLibraryMode)
                        {
                            // Preserve unresolved optional TypeMapTypeTarget attributes in library mode.
                            _markStep.MarkCustomAttribute(attr, callInfo, new MessageOrigin(holder.HolderTypeDef));
                        }
                    }
                }

                if (!holder.HolderTypeDef.HasMethods)
                {
                    continue;
                }

                GenericInstanceType? holderGit = holder.HolderTypeRef as GenericInstanceType;
                foreach (MethodDefinition candidate in holder.HolderTypeDef.Methods)
                {
                    if (!candidate.IsStatic
                        || candidate.IsConstructor
                        || candidate.HasGenericParameters
                        || candidate.Parameters.Count != 0
                        || !candidate.HasCustomAttributes)
                    {
                        continue;
                    }

                    TypeReference effectiveReturnType = SubstituteHolderTypeParameters(candidate.ReturnType, holderGit);
                    if (!IsFullyResolvable(effectiveReturnType)
                        || !_typeReferenceEqualityComparer.Equals(effectiveReturnType, valueType))
                    {
                        continue;
                    }

                    MethodReference methodRefOnHolder = holderGit is null
                        ? candidate
                        : new MethodReference(candidate.Name, candidate.ReturnType, holderGit)
                        {
                            HasThis = false,
                            ExplicitThis = false,
                            CallingConvention = candidate.CallingConvention
                        };

                    foreach (CustomAttribute attr in candidate.CustomAttributes)
                    {
                        if (!isProxy && attr.AttributeType is { Namespace: "System.Runtime.InteropServices", Name: "TypeMapAttribute" })
                        {
                            ProcessValueExternalAttribute(holder, candidate, methodRefOnHolder, attr, isLibraryMode);
                        }
                        else if (isProxy && attr.AttributeType is { Namespace: "System.Runtime.InteropServices", Name: "TypeMapAssociationAttribute" })
                        {
                            ProcessValueProxyAttribute(holder, candidate, methodRefOnHolder, attr, isLibraryMode);
                        }
                    }
                }
            }
        }

        private void ProcessValueExternalAttribute(ValueHolderNode holder, MethodDefinition method, MethodReference methodRefOnHolder, CustomAttribute attr, bool isLibraryMode)
        {
            if (isLibraryMode || attr.ConstructorArguments is [{ Value: null }] or [{ Value: null }, _])
            {
                MarkValueEntry(holder, method, methodRefOnHolder, attr);
                return;
            }

            if (attr.ConstructorArguments is [{ Value: string }])
            {
                MarkValueEntry(holder, method, methodRefOnHolder, attr);
                return;
            }

            if (attr.ConstructorArguments is [{ Value: string }, { Value: var trimTargetsValue }])
            {
                if (!TryCollectTrimTargets(trimTargetsValue as CustomAttributeArgument[], out HashSet<TypeDefinition>? remainingProcessTypes))
                {
                    return;
                }

                if (remainingProcessTypes is null || remainingProcessTypes.Count == 0)
                {
                    MarkValueEntry(holder, method, methodRefOnHolder, attr);
                    return;
                }

                var pending = new PendingValueEntry(holder, method, methodRefOnHolder, attr, waitingOnInstantiated: false, remainingProcessTypes);
                foreach (TypeDefinition td in remainingProcessTypes)
                {
                    _pendingValueEntriesByProcessType.AddToList(td, pending);
                }
            }
        }

        private void ProcessValueProxyAttribute(ValueHolderNode holder, MethodDefinition method, MethodReference methodRefOnHolder, CustomAttribute attr, bool isLibraryMode)
        {
            if (isLibraryMode || attr.ConstructorArguments is [{ Value: null }] or [{ Value: null }, _])
            {
                MarkValueEntry(holder, method, methodRefOnHolder, attr);
                return;
            }

            TypeReference? sourceTypeRef;
            CustomAttributeArgument[]? trimTargetArgs = null;
            if (attr.ConstructorArguments is [{ Value: TypeReference s1 }])
            {
                sourceTypeRef = s1;
            }
            else if (attr.ConstructorArguments is [{ Value: TypeReference s2 }, { Value: var trimTargetsValue }])
            {
                sourceTypeRef = s2;
                trimTargetArgs = trimTargetsValue as CustomAttributeArgument[];
            }
            else
            {
                return;
            }

            if (!IsFullyResolvable(sourceTypeRef) || _context.TryResolve(sourceTypeRef) is not TypeDefinition sourceDef)
            {
                return;
            }

            if (!TryCollectTrimTargets(trimTargetArgs, out HashSet<TypeDefinition>? remainingProcessTypes))
            {
                return;
            }

            bool waitingOnInstantiated = !_seenInstantiatedTypes.Contains(sourceDef);
            if (!waitingOnInstantiated && (remainingProcessTypes is null || remainingProcessTypes.Count == 0))
            {
                MarkValueEntry(holder, method, methodRefOnHolder, attr);
                return;
            }

            var pending = new PendingValueEntry(holder, method, methodRefOnHolder, attr, waitingOnInstantiated, remainingProcessTypes);
            if (waitingOnInstantiated)
            {
                _pendingValueEntriesByInstantiatedType.AddToList(sourceDef, pending);
            }

            if (remainingProcessTypes is not null)
            {
                foreach (TypeDefinition td in remainingProcessTypes)
                {
                    _pendingValueEntriesByProcessType.AddToList(td, pending);
                }
            }
        }

        private bool TryCollectTrimTargets(CustomAttributeArgument[]? trimTargetArgs, out HashSet<TypeDefinition>? remainingProcessTypes)
        {
            remainingProcessTypes = null;
            if (trimTargetArgs is null || trimTargetArgs.Length == 0)
            {
                return true;
            }

            foreach (CustomAttributeArgument arg in trimTargetArgs)
            {
                if (arg.Value is not TypeReference trimTargetRef
                    || !IsFullyResolvable(trimTargetRef)
                    || _context.TryResolve(trimTargetRef) is not TypeDefinition trimTargetDef)
                {
                    return false;
                }

                if (!_seenProcessTypes.Contains(trimTargetDef))
                {
                    remainingProcessTypes ??= [];
                    remainingProcessTypes.Add(trimTargetDef);
                }
            }

            return true;
        }

        private void MarkValueEntry(ValueHolderNode holder, MethodDefinition method, MethodReference methodRefOnHolder, CustomAttribute attr)
        {
            holder.MarkPath(this);
            var info = new DependencyInfo(DependencyKind.TypeMapEntry, holder.CallingMethod);
            _markStep.MarkTypeMapEntryMethod(methodRefOnHolder, info, new MessageOrigin(holder.HolderTypeDef));
            _markStep.MarkCustomAttribute(attr, info, new MessageOrigin(method));
        }

        private bool IsValidHolderTypeReference(TypeReference typeRef, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TypeDefinition? typeDef)
        {
            typeDef = null;
            if (typeRef is TypeSpecification and not GenericInstanceType)
            {
                return false;
            }

            if (!IsFullyResolvable(typeRef))
            {
                return false;
            }

            typeDef = _context.TryResolve(typeRef);
            return typeDef is not null && !typeDef.IsInterface && !(typeDef.HasGenericParameters && typeRef is not GenericInstanceType);
        }

        private bool IsFullyResolvable(TypeReference? typeRef)
        {
            if (typeRef is null || typeRef is GenericParameter)
            {
                return false;
            }

            if (typeRef is GenericInstanceType git)
            {
                if (!IsFullyResolvable(git.ElementType))
                {
                    return false;
                }

                foreach (TypeReference arg in git.GenericArguments)
                {
                    if (!IsFullyResolvable(arg))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (typeRef is FunctionPointerType fpt)
            {
                if (!IsFullyResolvable(fpt.ReturnType))
                {
                    return false;
                }

                foreach (ParameterDefinition param in fpt.Parameters)
                {
                    if (!IsFullyResolvable(param.ParameterType))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (typeRef is TypeSpecification ts)
            {
                return IsFullyResolvable(ts.ElementType);
            }

            return _context.TryResolve(typeRef) is not null;
        }

        private static TypeReference SubstituteHolderTypeParameters(TypeReference type, GenericInstanceType? holderGit)
        {
            if (holderGit is null)
            {
                return type;
            }

            if (type is GenericParameter { Type: GenericParameterType.Type } gp && (uint)gp.Position < (uint)holderGit.GenericArguments.Count)
            {
                return holderGit.GenericArguments[gp.Position];
            }

            if (type is GenericInstanceType git)
            {
                var substituted = new GenericInstanceType(git.ElementType);
                foreach (TypeReference arg in git.GenericArguments)
                {
                    substituted.GenericArguments.Add(SubstituteHolderTypeParameters(arg, holderGit));
                }

                return substituted;
            }

            if (type is ArrayType at)
            {
                TypeReference elem = SubstituteHolderTypeParameters(at.ElementType, holderGit);
                return ReferenceEquals(elem, at.ElementType) ? at : (at.IsVector ? new ArrayType(elem) : new ArrayType(elem, at.Rank));
            }

            if (type is PointerType pt)
            {
                TypeReference elem = SubstituteHolderTypeParameters(pt.ElementType, holderGit);
                return ReferenceEquals(elem, pt.ElementType) ? pt : new PointerType(elem);
            }

            if (type is ByReferenceType brt)
            {
                TypeReference elem = SubstituteHolderTypeParameters(brt.ElementType, holderGit);
                return ReferenceEquals(elem, brt.ElementType) ? brt : new ByReferenceType(elem);
            }

            return type;
        }

        private sealed class ValueTypeMapKeyComparer(TypeReferenceEqualityComparer typeComparer)
            : IEqualityComparer<(TypeReference TargetType, TypeReference ValueType, bool IsProxy, bool IsLibraryMode)>
        {
            public bool Equals((TypeReference TargetType, TypeReference ValueType, bool IsProxy, bool IsLibraryMode) x, (TypeReference TargetType, TypeReference ValueType, bool IsProxy, bool IsLibraryMode) y)
                => x.IsProxy == y.IsProxy
                && x.IsLibraryMode == y.IsLibraryMode
                && typeComparer.Equals(x.TargetType, y.TargetType)
                && typeComparer.Equals(x.ValueType, y.ValueType);

            public int GetHashCode((TypeReference TargetType, TypeReference ValueType, bool IsProxy, bool IsLibraryMode) obj)
                => HashCode.Combine(typeComparer.GetHashCode(obj.TargetType), typeComparer.GetHashCode(obj.ValueType), obj.IsProxy, obj.IsLibraryMode);
        }

        private sealed class ValueHolderNode(
            TypeReference holderTypeRef,
            TypeDefinition holderTypeDef,
            ValueHolderNode? parent,
            CustomAttribute? parentLinkAttribute,
            MethodDefinition callingMethod)
        {
            private bool _linkMarked;

            public TypeReference HolderTypeRef => holderTypeRef;
            public TypeDefinition HolderTypeDef => holderTypeDef;
            public MethodDefinition CallingMethod => callingMethod;

            public void MarkPath(TypeMapHandler handler)
            {
                if (_linkMarked)
                {
                    return;
                }

                _linkMarked = true;
                var info = new DependencyInfo(DependencyKind.TypeMapEntry, callingMethod);
                handler._markStep.MarkType(holderTypeRef, info, new MessageOrigin(parent?.HolderTypeDef ?? (ICustomAttributeProvider)callingMethod));

                if (parent is not null && parentLinkAttribute is not null)
                {
                    parent.MarkPath(handler);
                    handler._markStep.MarkCustomAttribute(parentLinkAttribute, info, new MessageOrigin(parent.HolderTypeDef));
                }
            }
        }

        private sealed class PendingValueEntry(
            ValueHolderNode holder,
            MethodDefinition method,
            MethodReference methodRefOnHolder,
            CustomAttribute attribute,
            bool waitingOnInstantiated,
            HashSet<TypeDefinition>? remainingProcessTypes)
        {
            private bool _waitingOnInstantiated = waitingOnInstantiated;
            private readonly HashSet<TypeDefinition>? _remainingProcessTypes = remainingProcessTypes;
            private bool _marked;

            public void OnProcessTypeSeen(TypeDefinition definition, TypeMapHandler handler)
            {
                if (_marked)
                {
                    return;
                }

                _remainingProcessTypes?.Remove(definition);
                TryComplete(handler);
            }

            public void OnInstantiatedTypeSeen(TypeMapHandler handler)
            {
                if (_marked)
                {
                    return;
                }

                _waitingOnInstantiated = false;
                TryComplete(handler);
            }

            private void TryComplete(TypeMapHandler handler)
            {
                if (!_waitingOnInstantiated && (_remainingProcessTypes is null || _remainingProcessTypes.Count == 0))
                {
                    _marked = true;
                    handler.MarkValueEntry(holder, method, methodRefOnHolder, attribute);
                }
            }
        }

        class TypeMapResolver(AssemblyDefinition? _assembly)
        {
            public void Resolve(LinkContext context, TypeMapHandler manager)
            {
                if (_assembly is null)
                    return;
                HashSet<AssemblyDefinition> seen = new();
                Queue<AssemblyDefinition> toVisit = new();
                toVisit.Enqueue(_assembly);
                while (toVisit.Count > 0)
                {
                    var assembly = toVisit.Dequeue();
                    foreach (CustomAttribute attr in assembly.CustomAttributes)
                    {
                        if (attr.AttributeType is not GenericInstanceType
                            {
                                Namespace: "System.Runtime.InteropServices",
                                GenericArguments: [TypeReference typeMapGroup]
                            })
                        {
                            continue; // Only interested in System.Runtime.InteropServices attributes
                        }

                        if (attr.AttributeType.Name is "TypeMapAttribute`1")
                        {
                            manager.AddExternalTypeMapEntry(typeMapGroup, (attr, assembly));
                        }
                        else if (attr.AttributeType.Name is "TypeMapAssociationAttribute`1")
                        {
                            manager.AddProxyTypeMapEntry(typeMapGroup, (attr, assembly));
                        }
                        else if (attr.AttributeType.Name is "TypeMapAssemblyTargetAttribute`1")
                        {
                            AssemblyDefinition? resolvedTargetAssembly = null;
                            if (attr.ConstructorArguments[0].Value is string str)
                            {
                                var nextAssemblyName = LinkContext.TryParseAssemblyName(str);
                                if (nextAssemblyName is not null && context.TryResolve(nextAssemblyName) is AssemblyDefinition nextAssembly)
                                {
                                    resolvedTargetAssembly = nextAssembly;
                                    if (seen.Add(nextAssembly))
                                    {
                                        toVisit.Enqueue(nextAssembly);
                                    }
                                }
                            }
                            manager.AddAssemblyTarget(typeMapGroup, (attr, assembly), resolvedTargetAssembly);
                        }
                    }
                }
            }
        }
    }

    file static class CustomAttributeWithOriginExtensions
    {
        extension(CustomAttributeWithOrigin self)
        {
            public bool DependencySourceRequiresTarget(LinkContext context, TypeDefinition sourceType)
            {
                return self.Attribute.AttributeType.Name switch
                {
                    "TypeMapAttribute`1" =>
                        sourceType is null || context.Annotations.IsMarked(sourceType),
                    "TypeMapAssociationAttribute`1" =>
                        context.Annotations.IsMarked(sourceType),
                    _ => false,
                };
            }

            public TypeReference? TargetType =>
                self.Attribute.AttributeType.Name switch
                {
                    "TypeMapAttribute`1" or "TypeMapAssociationAttribute`1" =>
                        (TypeReference)self.Attribute.ConstructorArguments[1].Value!,
                    _ => null
                };

        }
    }
 }
