// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using Internal.TypeSystem;

using Debug = System.Diagnostics.Debug;

namespace ILCompiler
{
    public static class TypeExtensions
    {
        public static bool IsSealed(this TypeDesc type)
        {
            var metadataType = type as MetadataType;
            if (metadataType != null)
            {
                return metadataType.IsSealed || metadataType.IsModuleType;
            }

            Debug.Assert(type.IsArray, "IsSealed on a type with no virtual methods?");
            return true;
        }

        /// <summary>
        /// Gets the type that defines virtual method slots for the specified type.
        /// </summary>
        public static DefType GetClosestDefType(this TypeDesc type)
        {
#if ILTRIM
            return type.IsArray ? type.Context.GetWellKnownType(WellKnownType.Array) : (DefType)type;
#else
            return ((CompilerTypeSystemContext)type.Context).GetClosestDefType(type);
#endif
        }

        /// <summary>
        /// Gets a value indicating whether the method requires a hidden instantiation argument in addition
        /// to the formal arguments defined in the method signature.
        /// </summary>
        public static bool RequiresInstArg(this MethodDesc method)
        {
            return method.IsSharedByGenericInstantiations &&
                (method.HasInstantiation || method.Signature.IsStatic || method.ImplementationType.IsValueType || (method.ImplementationType.IsInterface && !method.IsAbstract));
        }

        /// <summary>
        /// Gets a value indicating whether the method acquires the generic context from a hidden
        /// instantiation argument that points to the method's generic dictionary.
        /// </summary>
        public static bool RequiresInstMethodDescArg(this MethodDesc method)
        {
            return method.HasInstantiation && method.IsSharedByGenericInstantiations;
        }

        /// <summary>
        /// Gets a value indicating whether the method acquires the generic context from a hidden
        /// instantiation argument that points to the generic dictionary of the method's owning type.
        /// </summary>
        public static bool RequiresInstMethodTableArg(this MethodDesc method)
        {
            return (method.Signature.IsStatic || method.ImplementationType.IsValueType || (method.ImplementationType.IsInterface && !method.IsAbstract)) &&
                method.IsSharedByGenericInstantiations &&
                !method.HasInstantiation;
        }

        /// <summary>
        /// Gets a value indicating whether the method acquires the generic context from the this pointer.
        /// </summary>
        public static bool AcquiresInstMethodTableFromThis(this MethodDesc method)
        {
            return method.IsSharedByGenericInstantiations &&
                !method.HasInstantiation &&
                !method.Signature.IsStatic &&
                !method.ImplementationType.IsValueType &&
                !(method.ImplementationType.IsInterface && !method.IsAbstract);
        }

        /// <summary>
        /// Returns true if '<paramref name="method"/>' is the "Address" method on multidimensional array types.
        /// </summary>
        public static bool IsArrayAddressMethod(this MethodDesc method)
        {
            var arrayMethod = method as ArrayMethod;
            return arrayMethod != null && arrayMethod.Kind == ArrayMethodKind.Address;
        }


        /// <summary>
        /// Returns true if '<paramref name="method"/>' is one of the special methods on multidimensional array types (set, get, address).
        /// </summary>
        public static bool IsArrayMethod(this MethodDesc method)
        {
            var arrayMethod = method as ArrayMethod;
            return arrayMethod != null && (arrayMethod.Kind == ArrayMethodKind.Address ||
                                           arrayMethod.Kind == ArrayMethodKind.Get ||
                                           arrayMethod.Kind == ArrayMethodKind.Set ||
                                           arrayMethod.Kind == ArrayMethodKind.Ctor);
        }

        /// <summary>
        /// Wrapper helper function around the IsCanonicalDefinitionType API on the TypeSystemContext
        /// </summary>
        public static bool IsCanonicalDefinitionType(this TypeDesc type, CanonicalFormKind kind)
        {
            return type.Context.IsCanonicalDefinitionType(type, kind);
        }

        /// <summary>
        /// Determine if a type has a generic depth greater than a given value
        /// </summary>
        public static bool IsGenericDepthGreaterThan(this TypeDesc type, int depth)
        {
            if (depth < 0)
                return true;

            foreach (TypeDesc instantiationType in type.Instantiation)
            {
                if (instantiationType.IsGenericDepthGreaterThan(depth - 1))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Determine if a type has a generic depth greater than a given value
        /// </summary>
        /// <param name="depth"></param>
        /// <returns></returns>
        public static bool IsGenericDepthGreaterThan(this MethodDesc method, int depth)
        {
            if (method.OwningType.IsGenericDepthGreaterThan(depth))
                return true;

            foreach (TypeDesc type in method.Instantiation)
            {
                if (type.IsGenericDepthGreaterThan(depth))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether an array type does implements the generic collection interfaces. This is the case
        /// for multi-dimensional arrays, and arrays of pointers.
        /// </summary>
        public static bool IsArrayTypeWithoutGenericInterfaces(this TypeDesc type)
        {
            if (!type.IsArray)
                return false;

            var arrayType = (ArrayType)type;
            TypeDesc elementType = arrayType.ElementType;
            return type.IsMdArray || elementType.IsPointer || elementType.IsFunctionPointer;
        }

        public static bool? CompareTypesForEquality(TypeDesc type1, TypeDesc type2)
        {
            // If neither type is a canonical subtype, type handle comparison suffices
            if (!type1.IsCanonicalSubtype(CanonicalFormKind.Any) && !type2.IsCanonicalSubtype(CanonicalFormKind.Any))
            {
                return type1 == type2;
            }

            // If either or both types are canonical subtypes, we can sometimes prove inequality.
            if (AreGuaranteedToRepresentDifferentTypes(type1, type2))
            {
                return false;
            }

            return null;

            static bool AreGuaranteedToRepresentDifferentTypes(TypeDesc type1, TypeDesc type2)
            {
                if (type1.IsCanonicalDefinitionType(CanonicalFormKind.Any) || type2.IsCanonicalDefinitionType(CanonicalFormKind.Any))
                {
                    // Universal canonical definition can match any type. We can't prove inequality.
                    if (type1.IsCanonicalDefinitionType(CanonicalFormKind.Universal) || type2.IsCanonicalDefinitionType(CanonicalFormKind.Universal))
                        return false;

                    return type1.IsGCPointer != type2.IsGCPointer;
                }

                TypeFlags category = type1.Category;
                if (category != type2.Category)
                    return true;

                switch (category)
                {
                    case TypeFlags.Array:
                        if (((ArrayType)type1).Rank != ((ArrayType)type2).Rank)
                            return true;
                        return AreGuaranteedToRepresentDifferentTypes(((ArrayType)type1).ElementType, ((ArrayType)type2).ElementType);
                    case TypeFlags.SzArray:
                    case TypeFlags.ByRef:
                    case TypeFlags.Pointer:
                        return AreGuaranteedToRepresentDifferentTypes(((ParameterizedType)type1).ParameterType, ((ParameterizedType)type2).ParameterType);

                    default:
                        if (type1.IsDefType || type2.IsDefType)
                        {
                            if (!type1.HasSameTypeDefinition(type2))
                                return true;

                            Instantiation inst1 = type1.Instantiation;
                            if (inst1.Length != 0)
                            {
                                var inst2 = type2.Instantiation;
                                Debug.Assert(inst1.Length == inst2.Length);
                                for (int i = 0; i < inst1.Length; i++)
                                {
                                    if (AreGuaranteedToRepresentDifferentTypes(inst1[i], inst2[i]))
                                        return true;
                                }
                            }
                        }
                        break;
                }
                return false;
            }
        }

        public static TypeDesc MergeTypesToCommonParent(TypeDesc ta, TypeDesc tb)
        {
            if (ta == tb)
            {
                return ta;
            }

            // Handle the array case
            if (ta.IsArray)
            {
                if (tb.IsArray)
                {
                    return MergeArrayTypesToCommonParent((ArrayType)ta, (ArrayType)tb);
                }
                else if (tb.IsInterface)
                {
                    // Check to see if we can merge the array to a common interface (such as Derived[] and IList<Base>)
                    if (ta.CanCastTo(tb))
                    {
                        return tb;
                    }
                }
                // keep merging from here
                ta = ta.Context.GetWellKnownType(WellKnownType.Array);
            }
            else if (tb.IsArray)
            {
                if (ta.IsInterface && tb.CanCastTo(ta))
                {
                    return ta;
                }

                tb = tb.Context.GetWellKnownType(WellKnownType.Array);
            }

            Debug.Assert(ta.IsDefType);
            Debug.Assert(tb.IsDefType);

            if (tb.IsInterface)
            {
                if (ta.IsInterface)
                {
                    //
                    // Both classes are interfaces.  Check that if one
                    // interface extends the other.
                    //
                    // Does tb extend ta ?
                    //
                    if (tb.ImplementsEquivalentInterface(ta))
                    {
                        return ta;
                    }

                    //
                    // Does tb extend ta ?
                    //
                    if (ta.ImplementsEquivalentInterface(tb))
                    {
                        return tb;
                    }

                    // No compatible merge found - using Object
                    return ta.Context.GetWellKnownType(WellKnownType.Object);
                }
                else
                {
                    return MergeClassWithInterface(ta, tb);
                }
            }
            else if (ta.IsInterface)
            {
                return MergeClassWithInterface(tb, ta);
            }

            int aDepth = 0;
            int bDepth = 0;

            // find the depth in the class hierarchy for each class
            for (TypeDesc searchType = ta; searchType != null; searchType = searchType.BaseType)
            {
                aDepth++;
            }

            for (TypeDesc searchType = tb; searchType != null; searchType = searchType.BaseType)
            {
                bDepth++;
            }

            // for whichever class is lower down in the hierarchy, walk up the superclass chain
            // to the same level as the other class
            while (aDepth > bDepth)
            {
                ta = ta.BaseType;
                aDepth--;
            }

            while (bDepth > aDepth)
            {
                tb = tb.BaseType;
                bDepth--;
            }

            while (!ta.IsEquivalentTo(tb))
            {
                ta = ta.BaseType;
                tb = tb.BaseType;
            }

            // If no compatible merge is found, we end up using Object

            Debug.Assert(ta != null);

            return ta;
        }

        private static TypeDesc MergeArrayTypesToCommonParent(ArrayType ta, ArrayType tb)
        {
            Debug.Assert(ta.IsArray && tb.IsArray && ta != tb);

            // if no match on the rank the common ancestor is System.Array
            if (ta.IsSzArray != tb.IsSzArray || ta.Rank != tb.Rank)
            {
                return ta.Context.GetWellKnownType(WellKnownType.Array);
            }

            TypeDesc taElem = ta.ElementType;
            TypeDesc tbElem = tb.ElementType;
            Debug.Assert(taElem != tbElem);

            TypeDesc mergeElem;
            if (taElem.IsEquivalentTo(tbElem))
            {
                mergeElem = taElem;
            }
            else if (taElem.IsArray && tbElem.IsArray)
            {
                mergeElem = MergeArrayTypesToCommonParent((ArrayType)taElem, (ArrayType)tbElem);
            }
            else if (taElem.IsGCPointer && tbElem.IsGCPointer)
            {
                // Find the common ancestor of the element types.
                mergeElem = MergeTypesToCommonParent(taElem, tbElem);
            }
            else
            {
                // The element types have nothing in common.
                return ta.Context.GetWellKnownType(WellKnownType.Array);
            }

            if (mergeElem == taElem)
            {
                return ta;
            }

            if (mergeElem == tbElem)
            {
                return tb;
            }

            if (taElem.IsMdArray)
            {
                return mergeElem.MakeArrayType(ta.Rank);
            }

            return mergeElem.MakeArrayType();
        }

        private static bool ImplementsEquivalentInterface(this TypeDesc type, TypeDesc interfaceType)
        {
            foreach (DefType implementedInterface in type.RuntimeInterfaces)
            {
                if (implementedInterface == interfaceType)
                {
                    return true;
                }
            }

            return false;
        }

        public static MethodDesc TryResolveConstraintMethodApprox(this TypeDesc constrainedType, TypeDesc interfaceType, MethodDesc interfaceMethod, out bool forceRuntimeLookup)
        {
            DefaultInterfaceMethodResolution staticResolution = default;
            return TryResolveConstraintMethodApprox(constrainedType, interfaceType, interfaceMethod, out forceRuntimeLookup, ref staticResolution);
        }

        /// <summary>
        /// Attempts to resolve constrained call to <paramref name="interfaceMethod"/> into a concrete non-unboxing
        /// method on <paramref name="constrainedType"/>.
        /// The ability to resolve constraint methods is affected by the degree of code sharing we are performing
        /// for generic code.
        /// </summary>
        /// <returns>The resolved method or null if the constraint couldn't be resolved.</returns>
        public static MethodDesc TryResolveConstraintMethodApprox(this TypeDesc constrainedType, TypeDesc interfaceType, MethodDesc interfaceMethod, out bool forceRuntimeLookup, ref DefaultInterfaceMethodResolution staticResolution)
        {
            forceRuntimeLookup = false;

            bool isStatic = interfaceMethod.Signature.IsStatic;
            Debug.Assert(!isStatic || (interfaceType.IsInterface && interfaceMethod.OwningType.IsInterface));

            // Exact static calls can use the full resolver. Type equivalence also
            // needs that resolver because equivalent types can canonicalize differently.
            bool scanInterfaces = true;
            if (isStatic)
            {
                scanInterfaces = !interfaceType.HasTypeEquivalence &&
                    (constrainedType.IsCanonicalSubtype(CanonicalFormKind.Any) ||
                     interfaceType.IsCanonicalSubtype(CanonicalFormKind.Any) ||
                     interfaceMethod.IsCanonicalMethod(CanonicalFormKind.Any));
            }

            // Match CoreCLR's canonical method, but keep the caller's original arguments
            // for the fallback and for binding the selected target.
            Instantiation methodInstantiation = interfaceMethod.Instantiation;
            interfaceMethod = interfaceMethod.GetCanonMethodTarget(CanonicalFormKind.Specific);

            // We can't resolve constrained instance calls effectively for reference types, and there's
            // not a lot of perf. benefit in doing it anyway.
            if (!isStatic && !constrainedType.IsValueType)
                return null;

            MethodDesc genInterfaceMethod = interfaceMethod.GetMethodDefinition();
            MethodDesc method = null;
            TypeDesc resolutionType = constrainedType;
            TypeDesc staticInterfaceType = interfaceType;

            if (genInterfaceMethod.OwningType.IsInterface && scanInterfaces)
            {
                // For an instance call, find the method that would implement the constraint
                // if we were making a call on a boxed value type.
                TypeDesc scanType = isStatic ? constrainedType : constrainedType.ConvertToCanonForm(CanonicalFormKind.Specific);

                // For shared static calls, resolve on the definition before canonicalization
                // merges distinct parameters. The scan still needs the instantiated interfaces.
                if (isStatic && constrainedType.IsCanonicalSubtype(CanonicalFormKind.Any))
                    resolutionType = constrainedType.GetTypeDefinition();

                // Variance changes only reference arguments, so every possible match
                // has the same canonical form. A shared static call can use a target
                // only if all matching slots agree on the method and its owner.
                int potentialMatchingInterfaces = 0;
                TypeDesc matchingInterface = null;
                TypeDesc canonInterfaceType = interfaceType.ConvertToCanonForm(CanonicalFormKind.Specific);
                DefType[] runtimeInterfaces = scanType.RuntimeInterfaces;
                Debug.Assert(!isStatic || resolutionType.RuntimeInterfaces.Length == runtimeInterfaces.Length);
                for (int i = 0; i < runtimeInterfaces.Length; i++)
                {
                    DefType potentialInterface = runtimeInterfaces[i];
                    if (potentialInterface.ConvertToCanonForm(CanonicalFormKind.Specific) != canonInterfaceType)
                        continue;

                    potentialMatchingInterfaces++;
                    matchingInterface = potentialInterface;

                    // Instantiation preserves the order of the interface map.
                    TypeDesc owner = resolutionType == constrainedType ? potentialInterface : resolutionType.RuntimeInterfaces[i];
                    MethodDesc slot = GetInterfaceMethodForConstraint(genInterfaceMethod, owner);
                    if (!isStatic)
                    {
                        // Do not lose track of `method` if we were able to resolve it previously.
                        method = scanType.ResolveInterfaceMethodToVirtualMethodOnType(slot) ?? method;
                        // See code:#TryResolveConstraintMethodApprox_DoNotReturnParentMethod
                        if (method != null && !method.OwningType.IsValueType)
                        {
                            // The lookup above doesn't consider default interface methods.
                            // We wouldn't want to abort here if it found a default implementation.
                            Debug.Assert(!method.OwningType.IsInterface);
                            return null;
                        }
                        continue;
                    }

                    MethodDesc candidate = ResolveStaticVirtualCandidate(resolutionType, slot)
                        ?? ResolveDefaultCandidate(resolutionType, slot, out _);

                    // MethodDesc identity includes the declaring instantiation.
                    if (potentialMatchingInterfaces == 1)
                    {
                        method = candidate;
                    }
                    else if (candidate == null || candidate != method)
                    {
                        method = null;
                        break;
                    }
                }

                Debug.Assert(isStatic || potentialMatchingInterfaces != 0);

                // Static targets can agree even when the exact interface is unknown.
                // Otherwise multiple matches require an exact receiver and interface.
                if (potentialMatchingInterfaces > 1)
                {
                    Debug.Assert(interfaceType.HasInstantiation);
                    static bool IsExact(TypeDesc type) =>
                        !type.IsCanonicalSubtype(CanonicalFormKind.Any) && !type.IsGenericDefinition;

                    bool resolved = isStatic && method != null;
                    if (!resolved && IsExact(interfaceType) && IsExact(constrainedType) && constrainedType.CanCastTo(interfaceType))
                    {
                        MethodDesc slot = GetInterfaceMethodForConstraint(genInterfaceMethod, interfaceType);
                        method = isStatic
                            ? ResolveStaticVirtualCandidate(constrainedType, slot)
                            : constrainedType.ResolveVariantInterfaceMethodToVirtualMethodOnType(slot);
                        resolved = method != null;
                    }

                    // An instance candidate can still describe the calling convention
                    // even when the runtime must determine the actual entry point.
                    if (!resolved && !isStatic)
                        forceRuntimeLookup = true;
                }
                else
                {
                    if (isStatic && potentialMatchingInterfaces == 1)
                        staticInterfaceType = matchingInterface;

                    // A single static match already supplies its implementation.
                    // Otherwise try the requested interface before falling back.
                    if ((!isStatic || method == null) && constrainedType.CanCastTo(interfaceType))
                    {
                        MethodDesc slot = GetInterfaceMethodForConstraint(genInterfaceMethod, interfaceType);
                        method = isStatic
                            ? ResolveStaticVirtualCandidate(constrainedType, slot)
                            : constrainedType.ResolveVariantInterfaceMethodToVirtualMethodOnType(slot)
                                ?? ResolveDefaultCandidate(constrainedType, slot, out _);
                    }
                }
            }
            else if (!isStatic && genInterfaceMethod.IsVirtual)
            {
                MethodDesc targetMethod = interfaceType.FindMethodOnTypeWithMatchingTypicalMethod(genInterfaceMethod);
                method = constrainedType.FindVirtualFunctionTargetMethodOnObjectType(targetMethod);
            }

            if (method == null)
            {
                // An instance call can remain unresolved here, including constrained
                // calls to non-virtual instance methods on System.Object.
                if (!isStatic)
                    return null;

                method = ResolveStaticConstraintFallback(
                    constrainedType, staticInterfaceType, genInterfaceMethod, methodInstantiation, ref staticResolution);
                if (method == null)
                    return null;
            }
            else if (isStatic)
            {
                // Map definition-form results back to the constrained type before instantiating.
                if (method.OwningType.IsInterface)
                {
                    if (resolutionType != constrainedType)
                        method = method.InstantiateSignature(constrainedType.Instantiation, default);

                    staticResolution = DefaultInterfaceMethodResolution.DefaultImplementation;
                }
                else if (resolutionType != constrainedType)
                    method = constrainedType.FindMethodOnTypeWithMatchingTypicalMethod(method);
            }
            else if (!method.OwningType.IsValueType)
            {
                //#TryResolveConstraintMethodApprox_DoNotReturnParentMethod
                // Only use an unboxed entry point if the value type itself declares the method.
                // Inherited methods and instance defaults still require a boxed receiver.
                return null;
            }

            Debug.Assert(method != null);
            Debug.Assert(method.Signature.IsStatic == isStatic);
            Debug.Assert(method.Instantiation.Length == methodInstantiation.Length);

            // Apply the method arguments only after resolving the declaring type.
            return methodInstantiation.Length == 0
                ? method
                : method.GetMethodDefinition().MakeInstantiatedMethod(methodInstantiation);
        }

        private static MethodDesc GetInterfaceMethodForConstraint(MethodDesc method, TypeDesc owner)
        {
            Debug.Assert(method.OwningType.HasSameTypeDefinition(owner));
            if (method.OwningType == owner)
                return method;

            return method.Context.GetMethodForInstantiatedType(method.GetTypicalMethodDefinition(), (InstantiatedType)owner);
        }

        private static MethodDesc ResolveStaticConstraintFallback(TypeDesc constrainedType, TypeDesc interfaceType,
            MethodDesc method, Instantiation methodInstantiation, ref DefaultInterfaceMethodResolution staticResolution)
        {
            // ResolveVirtualStaticMethod in the VM only resolves when the interface and method
            // are exact (not shared by generic instantiations). For canonical forms, return null.
            // Note: interfaceMethod was canonicalized above so its instantiation may contain
            // __Canon even when the original was exact. Check methodInstantiation (saved before
            // canonicalization) to match the C++ IsSharedByGenericMethodInstantiations check.
            if (interfaceType.IsCanonicalSubtype(CanonicalFormKind.Any))
                return null;

            foreach (TypeDesc arg in methodInstantiation)
            {
                if (arg.IsCanonicalSubtype(CanonicalFormKind.Any))
                    return null;
            }

            // CoreCLR's ClassLoader::LoadGenericInstantiationThrowing normalizes I<__Canon[]> to I<__Canon>
            // before MethodTable::ResolveVirtualStaticMethod checks the interface map. Do the same here
            // to defer resolution when the exact arguments can change the target.
            TypeDesc canonInterfaceType = interfaceType.ConvertToCanonForm(CanonicalFormKind.Specific);
            if (interfaceType != canonInterfaceType)
            {
                foreach (DefType runtimeInterface in constrainedType.RuntimeInterfaces)
                {
                    if (runtimeInterface.NormalizeInstantiation() == canonInterfaceType)
                        return null;
                }
            }

            MethodDesc slot = GetInterfaceMethodForConstraint(method, interfaceType);
            return ResolveStaticVirtualCandidate(constrainedType, slot)
                ?? ResolveDefaultCandidate(constrainedType, slot, out staticResolution);
        }

        // Resolve one static interface method candidate on the given form of the constrained
        // type, honoring variance where the interface declares it.
        private static MethodDesc ResolveStaticVirtualCandidate(TypeDesc type, MethodDesc interfaceMethod)
        {
            return interfaceMethod.OwningType.HasVariance
                ? type.ResolveVariantInterfaceMethodToStaticVirtualMethodOnType(interfaceMethod)
                : type.ResolveInterfaceMethodToStaticVirtualMethodOnType(interfaceMethod);
        }

        // The default-interface-method complement to the virtual-candidate resolvers, shared by
        // the static and instance halves. Partial resolutions (diamond, reabstraction) are
        // reported but produce no candidate.
        private static MethodDesc ResolveDefaultCandidate(TypeDesc type, MethodDesc interfaceMethod, out DefaultInterfaceMethodResolution resolution)
        {
            MethodDesc candidate;
            resolution = interfaceMethod.OwningType.HasVariance
                ? type.ResolveVariantInterfaceMethodToDefaultImplementationOnType(interfaceMethod, out candidate)
                : type.ResolveInterfaceMethodToDefaultImplementationOnType(interfaceMethod, out candidate);
            return resolution == DefaultInterfaceMethodResolution.DefaultImplementation ? candidate : null;
        }

        // Rebind a resolved constrained target to its runtime-determined declaring context and
        // method arguments. An ambiguous declaring context still requires constrained dispatch.
        public static MethodDesc TryGetRuntimeDeterminedConstrainedMethod(this TypeDesc constrainedType,
            MethodDesc method, Instantiation methodInstantiation)
        {
            TypeDesc owner = TryGetRuntimeDeterminedDeclaringType(constrainedType, method.OwningType);
            if (owner == null)
                return null;

            MethodDesc result;
            if (owner is RuntimeDeterminedType runtimeOwner)
                result = method.Context.GetMethodForRuntimeDeterminedType(method.GetTypicalMethodDefinition(), runtimeOwner);
            else if (owner is InstantiatedType instantiatedOwner)
                result = method.Context.GetMethodForInstantiatedType(method.GetTypicalMethodDefinition(), instantiatedOwner);
            else
                result = method.GetMethodDefinition();

            if (result.HasInstantiation)
                result = result.MakeInstantiatedMethod(methodInstantiation);

            Debug.Assert(result.GetCanonMethodTarget(CanonicalFormKind.Specific) == method.GetCanonMethodTarget(CanonicalFormKind.Specific));
            return result;
        }

        private static TypeDesc TryGetRuntimeDeterminedDeclaringType(TypeDesc constrainedType, TypeDesc declaringType)
        {
            TypeDesc constraintDefinition = constrainedType is RuntimeDeterminedType runtimeType
                ? runtimeType.CanonicalType : constrainedType;
            if (constraintDefinition.HasSameTypeDefinition(declaringType))
                return constrainedType;

            if (constrainedType.IsRuntimeDeterminedType)
                return null;

            TypeDesc canonicalOwner = declaringType.ConvertToCanonForm(CanonicalFormKind.Specific);
            if (!declaringType.IsInterface)
            {
                for (DefType current = constrainedType.BaseType; current != null; current = current.BaseType)
                {
                    if (current.ConvertToCanonForm(CanonicalFormKind.Specific) == canonicalOwner)
                        return current;
                }
                Debug.Fail("Not a base?");
                return null;
            }

            TypeDesc result = null;
            foreach (DefType iface in constrainedType.RuntimeInterfaces)
            {
                if (iface.ConvertToCanonForm(CanonicalFormKind.Specific) != canonicalOwner)
                    continue;

                // Different owners can share a canonical body but need different
                // dictionaries. Let constrained dispatch recover the exact owner.
                if (result != null && result != iface)
                    return null;

                result = iface;
            }
            Debug.Assert(result != null, "Not an implemented interface?");
            return result;
        }

        private static TypeDesc MergeClassWithInterface(TypeDesc type, TypeDesc interfaceType)
        {
            // Check if the class implements the interface
            if (type.ImplementsEquivalentInterface(interfaceType))
            {
                return interfaceType;
            }

            // Check if the class and the interface implement a common interface
            foreach (var potentialCommonInterface in interfaceType.RuntimeInterfaces)
            {
                if (type.ImplementsEquivalentInterface(potentialCommonInterface))
                {
                    // Found a common interface.  If there are multiple common interfaces, then
                    // the problem is ambiguous so we'll just take the first one--it's the best
                    // we can do.
                    return potentialCommonInterface;
                }
            }

            // No compatible merge found - using Object
            return type.Context.GetWellKnownType(WellKnownType.Object);
        }

        /// <summary>
        /// Normalizes canonical instantiations (converts Foo&lt;object, __Canon&gt; to
        /// Foo&lt;__Canon, __Canon>). Returns identity for non-canonical types.
        /// </summary>
        public static TypeDesc NormalizeInstantiation(this TypeDesc thisType)
        {
            if (thisType.IsCanonicalSubtype(CanonicalFormKind.Any))
                return thisType.ConvertToCanonForm(CanonicalFormKind.Specific);

            return thisType;
        }

        public static Instantiation GetInstantiationThatMeetsConstraints(Instantiation inst, bool allowCanon)
        {
            TypeDesc[] resultArray = new TypeDesc[inst.Length];
            for (int i = 0; i < inst.Length; i++)
            {
                TypeDesc instArg = GetTypeThatMeetsConstraints((GenericParameterDesc)inst[i], allowCanon);
                if (instArg == null)
                    return default(Instantiation);
                resultArray[i] = instArg;
            }

            return new Instantiation(resultArray);
        }

        private static TypeDesc GetTypeThatMeetsConstraints(GenericParameterDesc genericParam, bool allowCanon)
        {
            TypeSystemContext context = genericParam.Context;

            // Universal canon is the best option if it's supported
            if (allowCanon && context.SupportsUniversalCanon)
                return context.UniversalCanonType;

            // Not nullable type is the only thing where we can't substitute reference types
            GenericConstraints constraints = genericParam.Constraints;
            if ((constraints & GenericConstraints.NotNullableValueTypeConstraint) != 0)
                return null;

            // If canon is allowed, we can use that
            if (allowCanon && context.SupportsCanon)
            {
                foreach (var c in genericParam.TypeConstraints)
                {
                    // Could be e.g. "where T : U"
                    // We could try to dig into the U and solve it, but that just opens us up to
                    // recursion and it's just not worth it.
                    if (c.IsSignatureVariable)
                        return null;

                    if (!c.IsGCPointer)
                        return null;
                }

                return genericParam.Context.CanonType;
            }

            // If canon is not allowed, we're limited in our choices.
            TypeDesc constrainedType = null;
            foreach (var c in genericParam.TypeConstraints)
            {
                // Can't do multiple constraints
                if (constrainedType != null)
                    return null;

                // Could be e.g. "where T : IFoo<U>" or "where T : U"
                if (c.ContainsSignatureVariables())
                    return null;

                // If there's unimplemented static abstract methods, this is not a suitable instantiation.
                // We shortcut to look for any static virtuals. It matches what Roslyn does for error CS8920.
                // Once TypeSystemConstraintsHelpers is updated to check constraints around static virtuals,
                // we could dispatch there instead.
                if (c.IsInterface)
                {
                    if (HasStaticVirtualMethods(c))
                        return null;

                    foreach (DefType intface in c.RuntimeInterfaces)
                        if (HasStaticVirtualMethods(intface))
                            return null;

                    static bool HasStaticVirtualMethods(TypeDesc type)
                    {
                        foreach (MethodDesc method in type.GetVirtualMethods())
                            if (method.Signature.IsStatic)
                                return true;
                        return false;
                    }
                }

                constrainedType = c;
            }

            return constrainedType ?? genericParam.Context.GetWellKnownType(WellKnownType.Object);
        }

        public static bool ContainsSignatureVariables(this Instantiation instantiation, bool treatGenericParameterLikeSignatureVariable = false)
        {
            foreach (var arg in instantiation)
            {
                if (arg.ContainsSignatureVariables(treatGenericParameterLikeSignatureVariable))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Returns true if <paramref name="method"/> is an actual native entrypoint.
        /// There's a distinction between when a method reports it's a PInvoke in the metadata
        /// versus how it's treated in the compiler. For many PInvoke methods the compiler will generate
        /// an IL body. The methods with an IL method body shouldn't be treated as PInvoke within the compiler.
        /// </summary>
        public static bool IsRawPInvoke(this MethodDesc method)
        {
            return method.IsPInvoke && (method is Internal.IL.Stubs.PInvokeTargetNativeMethod);
        }

        public static bool IsDynamicInterfaceCastableImplementation(this MetadataType interfaceType)
        {
            Debug.Assert(interfaceType.IsInterface);
            return interfaceType.HasCustomAttribute("System.Runtime.InteropServices", "DynamicInterfaceCastableImplementationAttribute");
        }

        public static bool HasImpliedRepeatedFields(this MetadataType mdType)
        {
            if (mdType.IsInlineArray)
            {
                return true;
            }

            // If the type is not an [InlineArray] type, do a best-effort detection of whether the type is a fixed buffer type
            // as emitted by the C# compiler.

            if (!mdType.IsSequentialLayout)
            {
                return false;
            }

            if (mdType.GetClassLayout().Size == 0)
            {
                // Unsafe fixed buffers have a specified size in the class layout information.
                return false;
            }

            FieldDesc firstField = null;
            foreach (FieldDesc field in mdType.GetFields())
            {
                if (!field.IsStatic)
                {
                    // A type is only an unsafe fixed buffer type if it has exactly one field.
                    if (firstField is not null)
                    {
                        return false;
                    }
                    firstField = field;
                }
            }

            if (firstField is null)
            {
                return false;
            }
            TypeDesc firstFieldElementType = firstField.FieldType;

            // A fixed buffer type is always a value type that has exactly one value type field at offset 0
            // and whose size is an exact multiple of the size of the field.
            // It is possible that we catch a false positive with this check, but that chance is extremely slim
            // and the user can always change their structure to something more descriptive of what they want
            // instead of adding additional padding at the end of a one-field structure.
            // We do this check here to save looking up the FixedBufferAttribute when loading the field
            // from metadata.
            return firstFieldElementType.IsValueType
                    && firstField.Offset.AsInt == 0
                    && ((mdType.GetElementSize().AsInt % firstFieldElementType.GetElementSize().AsInt) == 0);
        }
    }
}
