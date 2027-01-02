// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Immutable;
using ILLink.RoslynAnalyzer;
using Microsoft.CodeAnalysis;

namespace ILLink.Shared.TypeSystemProxy
{
    internal readonly partial struct TypeProxy : IEquatable<TypeProxy>
    {
        public TypeProxy(ITypeSymbol type) => Type = type;

        internal partial ImmutableArray<GenericParameterProxy> GetGenericParameters()
        {
            if (Type is not INamedTypeSymbol namedType ||
                namedType.TypeParameters.IsEmpty)
                return ImmutableArray<GenericParameterProxy>.Empty;

            var builder = ImmutableArray.CreateBuilder<GenericParameterProxy>(namedType.TypeParameters.Length);
            foreach (var typeParameter in namedType.TypeParameters)
            {
                builder.Add(new GenericParameterProxy(typeParameter));
            }

            return builder.MoveToImmutable();
        }

        public readonly ITypeSymbol Type;

        public string Name { get => Type.MetadataName; }

        public string? Namespace { get => Type.ContainingNamespace?.Name; }

        public bool IsTypeOf(string @namespace, string name) => Type.IsTypeOf(@namespace, name);

        public bool IsTypeOf(WellKnownType wellKnownType) => Type.IsTypeOf(wellKnownType);

        public string GetDisplayName() => Type.GetDisplayName();

        public override string ToString() => Type.ToString();

        // Value types without these overrides fall back to the reflection-based ValueType.Equals/GetHashCode,
        // which box and are very slow. Values holding this proxy are hashed and compared on every dataflow iteration.
        public bool Equals(TypeProxy other) => SymbolEqualityComparer.Default.Equals(Type, other.Type);

        public override bool Equals(object? obj) => obj is TypeProxy other && Equals(other);

        public override int GetHashCode() => SymbolEqualityComparer.Default.GetHashCode(Type);
    }
}
