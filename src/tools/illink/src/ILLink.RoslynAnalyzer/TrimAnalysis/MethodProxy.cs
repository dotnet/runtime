// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Immutable;
using ILLink.RoslynAnalyzer;
using Microsoft.CodeAnalysis;

namespace ILLink.Shared.TypeSystemProxy
{
    internal readonly partial struct MethodProxy : IEquatable<MethodProxy>
    {
        public MethodProxy(IMethodSymbol method) => Method = method;

        public readonly IMethodSymbol Method;

        public string Name { get => Method.Name; }

        public string GetDisplayName() => Method.GetDisplayName();

        internal partial bool IsDeclaredOnType(string fullTypeName) => IsTypeOf(Method.ContainingType, fullTypeName);

        internal partial bool HasMetadataParameters() => Method.Parameters.Length > 0;

        internal partial int GetMetadataParametersCount() => Method.GetMetadataParametersCount();

        internal partial int GetParametersCount() => Method.GetParametersCount();

        internal partial ParameterProxyEnumerable GetParameters() => Method.GetParameters();

        internal partial ParameterProxy GetParameter(ParameterIndex index) => Method.GetParameter(index);

        internal partial bool HasGenericParameters() => Method.IsGenericMethod;

        internal partial bool HasGenericArgumentsCount(int genericArgumentCount) => Method.TypeArguments.Length == genericArgumentCount;

        internal partial ImmutableArray<GenericParameterProxy> GetGenericParameters()
        {
            if (Method.TypeParameters.IsEmpty)
                return ImmutableArray<GenericParameterProxy>.Empty;

            var builder = ImmutableArray.CreateBuilder<GenericParameterProxy>(Method.TypeParameters.Length);
            foreach (var typeParameter in Method.TypeParameters)
            {
                builder.Add(new GenericParameterProxy(typeParameter));
            }

            return builder.MoveToImmutable();
        }

        internal partial bool IsConstructor() => Method.IsConstructor();

        internal partial bool IsStatic() => Method.IsStatic;

        internal partial bool HasImplicitThis() => Method.HasImplicitThis();

        internal partial bool ReturnsVoid() => Method.ReturnType.SpecialType == SpecialType.System_Void;

        private static bool IsTypeOf(ITypeSymbol type, string fullTypeName)
        {
            if (type is not INamedTypeSymbol namedType)
                return false;

            return namedType.HasName(fullTypeName);
        }

        public override string ToString() => Method.ToString();

        // Value types without these overrides fall back to the reflection-based ValueType.Equals/GetHashCode,
        // which box and are very slow. Values holding this proxy are hashed and compared on every dataflow iteration.
        public bool Equals(MethodProxy other) => SymbolEqualityComparer.Default.Equals(Method, other.Method);

        public override bool Equals(object? obj) => obj is MethodProxy other && Equals(other);

        public override int GetHashCode() => SymbolEqualityComparer.Default.GetHashCode(Method);
    }
}
