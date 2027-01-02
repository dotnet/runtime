// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection.Metadata;

using Internal.TypeSystem;

namespace Internal.TypeSystem
{
    public static class CustomAttributeTypeNameParser
    {
        private static readonly TypeNameParseOptions s_typeNameParseOptions = new() { MaxNodes = int.MaxValue };

        /// <summary>
        /// Parses the string '<paramref name="name"/>' and returns the type corresponding to the parsed type name.
        /// The type name string should be in the 'SerString' format as defined by the ECMA-335 standard.
        /// This is the inverse of what <c>CustomAttributeTypeNameFormatter</c> does.
        /// </summary>
        public static TypeDesc GetTypeByCustomAttributeTypeName(this ModuleDesc module, string name, bool throwIfNotFound = true,
            Func<ModuleDesc, string, TypeDesc> canonGenericResolver = null)
        {
            if (!TypeName.TryParse(name.AsSpan(), out TypeName parsed, s_typeNameParseOptions))
                ThrowHelper.ThrowTypeLoadException(name, module);

            return new TypeNameResolver()
            {
                _context = module.Context,
                _module = module,
                _throwIfNotFound = throwIfNotFound,
                _fallbackToCoreLib = true,
                _canonGenericResolver = canonGenericResolver
            }.Resolve(parsed);
        }

        /// <summary>
        /// Determines whether <paramref name="name"/> is a valid assembly-qualified type name,
        /// including assembly qualification for constructed generic arguments.
        /// </summary>
        public static bool IsAssemblyQualifiedTypeName(string name)
        {
            return TypeName.TryParse(name.AsSpan(), out TypeName parsed, s_typeNameParseOptions)
                && IsFullyQualified(parsed);
        }

        public static TypeDesc GetTypeByCustomAttributeTypeNameForDataFlow(string name, ModuleDesc callingModule,
            TypeSystemContext context, List<ModuleDesc> referencedModules, bool needsAssemblyName, bool fallbackToCoreLib, out bool failedBecauseNotFullyQualified)
        {
            failedBecauseNotFullyQualified = false;
            if (!TypeName.TryParse(name.AsSpan(), out TypeName parsed, s_typeNameParseOptions))
                return null;

            if (needsAssemblyName && !IsFullyQualified(parsed))
            {
                failedBecauseNotFullyQualified = true;
                return null;
            }

            // Assembly.GetType (signaled by !fallbackToCoreLib) rejects top-level assembly-qualified
            // names at runtime (Argument_AssemblyGetTypeCannotSpecifyAssembly).
            if (!fallbackToCoreLib && parsed.AssemblyName is not null)
                return null;

            TypeNameResolver resolver = new()
            {
                _context = context,
                _module = callingModule,
                _referencedModules = referencedModules,
                _fallbackToCoreLib = fallbackToCoreLib,
            };

            TypeDesc type = resolver.Resolve(parsed);

            return type;
        }

        private static bool IsFullyQualified(TypeName typeName)
        {
            if (typeName.AssemblyName is null)
            {
                return false;
            }

            if (typeName.IsArray || typeName.IsPointer || typeName.IsByRef)
            {
                return IsFullyQualified(typeName.GetElementType());
            }

            if (typeName.IsConstructedGenericType)
            {
                foreach (TypeName typeArgument in typeName.GetGenericArguments())
                {
                    if (!IsFullyQualified(typeArgument))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private struct TypeNameResolver
        {
            internal TypeSystemContext _context;
            internal ModuleDesc _module;
            internal bool _throwIfNotFound;
            internal bool _fallbackToCoreLib;
            internal Func<ModuleDesc, string, TypeDesc> _canonGenericResolver;

            internal List<ModuleDesc> _referencedModules;

            internal TypeDesc Resolve(TypeName typeName)
            {
                if (typeName.IsSimple)
                {
                    return GetSimpleType(typeName);
                }

                if (typeName.IsConstructedGenericType)
                {
                    return GetGenericType(typeName);
                }

                if (typeName.IsArray || typeName.IsPointer || typeName.IsByRef)
                {
                    TypeDesc type = Resolve(typeName.GetElementType());
                    if (type == null)
                        return null;

                    if (typeName.IsArray)
                        return typeName.IsSZArray ? type.MakeArrayType() : type.MakeArrayType(rank: typeName.GetArrayRank());

                    if (typeName.IsPointer)
                        return type.MakePointerType();

                    if (typeName.IsByRef)
                        return type.MakeByRefType();
                }

                Debug.Fail("Expected to be unreachable");
                return null;
            }

            private TypeDesc GetSimpleType(TypeName typeName)
            {
                TypeName topLevelTypeName = typeName;
                while (topLevelTypeName.IsNested)
                {
                    topLevelTypeName = topLevelTypeName.DeclaringType;
                }

                ModuleDesc module = _module;
                if (topLevelTypeName.AssemblyName is not null)
                {
                    module = _context.ResolveAssembly(typeName.AssemblyName, throwIfNotFound: _throwIfNotFound);
                    if (module == null)
                        return null;
                }

                if (module is not null)
                {
                    TypeDesc type = GetSimpleTypeFromModule(typeName, module);
                    if (type is not null)
                    {
                        _referencedModules?.Add(module);
                        return type;
                    }
                }

                if (_fallbackToCoreLib && topLevelTypeName.AssemblyName == null)
                {
                    // If it didn't resolve and wasn't assembly-qualified, we also try core library
                    if (module != _context.SystemModule)
                    {
                        TypeDesc type = GetSimpleTypeFromModule(typeName, _context.SystemModule);
                        if (type is not null)
                        {
                            _referencedModules?.Add(_context.SystemModule);
                            return type;
                        }
                    }
                }

                if (_throwIfNotFound)
                    ThrowHelper.ThrowTypeLoadException(typeName.FullName, module);
                return null;
            }

            private TypeDesc GetSimpleTypeFromModule(TypeName typeName, ModuleDesc module)
            {
                if (typeName.IsNested)
                {
                    TypeDesc type = GetSimpleTypeFromModule(typeName.DeclaringType, module);
                    if (type == null)
                        return null;
                    return ((MetadataType)type).GetNestedType(System.Text.Encoding.UTF8.GetBytes(TypeName.Unescape(typeName.Name)));
                }

                if (_canonGenericResolver != null)
                {
                    string fullName = TypeName.Unescape(typeName.FullName);
                    TypeDesc canonType = _canonGenericResolver(module, fullName);
                    if (canonType != null)
                        return canonType;
                }

                return module.GetType(
                    System.Text.Encoding.UTF8.GetBytes(TypeName.Unescape(typeName.Namespace)),
                    System.Text.Encoding.UTF8.GetBytes(TypeName.Unescape(typeName.Name)), throwIfNotFound: false);
            }

            private InstantiatedType GetGenericType(TypeName typeName)
            {
                TypeDesc typeDefinition = Resolve(typeName.GetGenericTypeDefinition());
                if (typeDefinition == null)
                    return null;

                ImmutableArray<TypeName> typeArguments = typeName.GetGenericArguments();
                TypeDesc[] instantiation = new TypeDesc[typeArguments.Length];
                for (int i = 0; i < typeArguments.Length; i++)
                {
                    TypeDesc type = Resolve(typeArguments[i]);
                    if (type == null)
                        return null;
                    instantiation[i] = type;
                }
                return ((MetadataType)typeDefinition).MakeInstantiatedType(instantiation);
            }
        }
    }
}
