// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using ILCompiler.DependencyAnalysis;
using Internal.Text;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using Debug = System.Diagnostics.Debug;

namespace ILCompiler
{
    public static class MethodExtensions
    {
        /// <summary>
        /// Gets the name of the native runtime function implementing the given InternalCall method,
        /// or null if the method is not implemented by a native runtime function.
        /// </summary>
        public static Utf8String? GetRuntimeImportName(this MethodDesc method)
        {
            if (!method.IsInternalCall || method is not EcmaMethod ecmaMethod)
                return null;

            var decoded = ecmaMethod.GetDecodedCustomAttribute("System.Runtime", "RuntimeImportAttribute");
            if (decoded != null)
            {
                foreach (var argument in decoded.Value.NamedArguments)
                {
                    if (argument.Name == "EntryPoint")
                        return new Utf8String((string)argument.Value);
                }

                ThrowHelper.ThrowBadImageFormatException();
            }

            // InternalCall methods in the core library without explicit RuntimeImportAttribute are implemented
            // by native runtime functions named <type name>_<method name>. This matches CoreCLR FCall naming convention.
            if (ecmaMethod.Module == ecmaMethod.Context.SystemModule && !ecmaMethod.IsIntrinsic && !ecmaMethod.IsConstructor)
                return Utf8String.Concat(ecmaMethod.OwningType.Name.AsSpan(), "_"u8, ecmaMethod.Name.AsSpan());

            return null;
        }

        public static string GetRuntimeExportName(this EcmaMethod This)
        {
            var decoded = This.GetDecodedCustomAttribute("System.Runtime", "RuntimeExportAttribute");
            if (decoded == null)
                return null;

            var decodedValue = decoded.Value;

            if (decodedValue.FixedArguments.Length != 0)
                return (string)decodedValue.FixedArguments[0].Value;

            foreach (var argument in decodedValue.NamedArguments)
            {
                if (argument.Name == "EntryPoint")
                    return (string)argument.Value;
            }

            return null;
        }

        public static string GetUnmanagedCallersOnlyExportName(this EcmaMethod This)
        {
            var decoded = This.GetDecodedCustomAttribute("System.Runtime.InteropServices", "UnmanagedCallersOnlyAttribute");
            if (decoded == null)
                return null;

            var decodedValue = decoded.Value;

            foreach (var argument in decodedValue.NamedArguments)
            {
                if (argument.Name == "EntryPoint")
                    return (string)argument.Value;
            }

            return null;
        }

        public static TypeDesc GetUnmanagedCallersOnlyAssociatedSourceType(this EcmaMethod This)
        {
            var decoded = This.GetDecodedCustomAttribute("System.Runtime.InteropServices", "UnmanagedCallersOnlyAttribute");
            if (decoded == null)
                return null;

            var decodedValue = decoded.Value;

            foreach (var argument in decodedValue.NamedArguments)
            {
                if (argument.Name == "AssociatedSourceType")
                    return (TypeDesc)argument.Value;
            }

            return null;
        }

#if !READYTORUN
        /// <summary>
        /// Determine whether a method can go into the sealed vtable of a type. Such method must be a sealed virtual
        /// method that is not overriding any method on a base type.
        /// Given that such methods can never be overridden in any derived type, we can
        /// save space in the vtable of a type, and all of its derived types by not emitting these methods in their vtables,
        /// and storing them in a separate table on the side. This is especially beneficial for all array types,
        /// since all of their collection interface methods are sealed and implemented on the System.Array and
        /// System.Array&lt;T&gt; base types, and therefore we can minimize the vtable sizes of all derived array types.
        /// </summary>
        public static bool CanMethodBeInSealedVTable(this MethodDesc method, NodeFactory factory)
        {
            Debug.Assert(!method.OwningType.ContainsSignatureVariables(treatGenericParameterLikeSignatureVariable: true));

            TypeDesc owningType = method.OwningType;

            // Interface types don't have physical slots so we never optimize to sealed slots
            if (owningType.IsInterface)
                return false;

            // Implementations of static virtual methods go into the sealed vtable.
            if (method.Signature.IsStatic)
                return true;

            // If the owning type is already considered sealed, there's little benefit in placing the slots
            // in the sealed vtable: the sealed vtable has these properties:
            //
            // 1. We don't need to repeat them in derived classes.
            // 2. The slots use 4-byte relative pointers, so they can be smaller.
            // 3. The sealed vtable is shared among canonically-equivalent types.
            //
            // Benefit 1 doesn't apply to sealed types by definition. Benefit 2 doesn't manifest itself
            // when data dehydration is enabled (which is the default) since pointers are compressed either way.
            // Benefit 3 is still real, so we condition this opt out on type not having a canonical form.
            if (factory.DevirtualizationManager.IsEffectivelySealed(owningType)
                && !owningType.ConvertToCanonForm(CanonicalFormKind.Specific).IsCanonicalSubtype(CanonicalFormKind.Any))
            {
                return false;
            }

            // Newslot final methods go into the sealed vtable.
            if (method.IsNewSlot && factory.DevirtualizationManager.IsEffectivelySealed(method))
                return true;

            return false;
        }
#endif

        public static bool NotCallableWithoutOwningEEType(this MethodDesc method)
        {
            TypeDesc owningType = method.OwningType;
            return !method.Signature.IsStatic && /* Static methods don't have this */
                !owningType.IsValueType && /* Value type instance methods take a ref to data */
                !owningType.IsInterface && /* Interface MethodTable can be optimized away but the instance method can still be callable (`this` is of a non-interface type) */
                !owningType.IsArrayTypeWithoutGenericInterfaces() && /* Type loader can make these at runtime */
                (owningType is not MetadataType mdType || !mdType.IsModuleType) && /* Compiler parks some instance methods on the <Module> type */
                !method.IsSharedByGenericInstantiations; /* Current impl limitation; can be lifted */
        }

        public static bool ReturnsTaskOrValueTask(this MethodSignature method)
        {
            TypeDesc ret = method.ReturnType;

            if (ret is MetadataType md
                && md.Module == method.Context.SystemModule
                && md.Namespace == "System.Threading.Tasks"u8)
            {
                Utf8Span name = md.Name;
                if (name == "Task"u8 || name == "Task`1"u8
                    || name == "ValueTask"u8 || name == "ValueTask`1"u8)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsCallEffectivelyDirect(this MethodDesc method)
        {
            if (!method.IsVirtual)
            {
                return true;
            }

            // Final/sealed has no meaning for interfaces, but might let us devirtualize otherwise
            if (method.OwningType.IsInterface)
            {
                return false;
            }

            // Check if we can devirt per metadata
            if (method.IsFinal || method.OwningType.IsSealed())
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether a method uses the async calling convention.
        /// Returns true for async variants (compiler-generated wrappers around Task-returning methods),
        /// return-dropping async thunks, instantiating thunks for async methods, and special async
        /// intrinsics that don't return Task/ValueTask but use the async calling convention.
        /// </summary>
        public static bool IsAsyncCall(this MethodDesc method)
        {
            if (method.CanHaveAsyncSuspensionPoints())
            {
                return true;
            }

#if !READYTORUN
            if (method.Context is CompilerTypeSystemContext context)
            {
                if (context.IsSpecialUnboxingThunk(method))
                {
                    return context.GetTargetOfSpecialUnboxingThunk(method).IsAsyncCall();
                }

                if (context.IsDefaultInterfaceMethodImplementationInstantiationThunk(method))
                {
                    return context.GetTargetOfDefaultInterfaceMethodImplementationInstantiationThunk(method).IsAsyncCall();
                }
            }
#endif

            return false;
        }

        // Instantiating thunks use the async ABI but forward with a tail await,
        // so they cannot have suspension points of their own.
        public static bool CanHaveAsyncSuspensionPoints(this MethodDesc method)
            => method.IsAsyncVariant() || method.IsReturnDroppingAsyncThunk() ||
                (method.IsAsync && !method.GetTypicalMethodDefinition().Signature.ReturnsTaskOrValueTask());

        /// <summary>
        /// Check if this is an async method whose codegen supports passing it the IL of the original non-async method.
        /// </summary>
        /// <param name="method"></param>
        /// <returns></returns>
        public static bool SupportsAsyncVersionCodegen(this MethodDesc method) => method.IsAsyncVariant() && method.IsAsyncThunk() && !method.IsReturnDroppingAsyncThunk();
    }
}
