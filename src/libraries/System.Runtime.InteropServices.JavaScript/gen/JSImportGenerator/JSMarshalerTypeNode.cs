// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // A type in the signature of a JS interop method as it is marshaled: what the C# type and its JSMarshalAs annotation resolve to, one record per shape.
    // JSTypeResolver is the only code that builds one, and only for a type that the generator marshals, so whoever reads a node can rely on its shape.
    internal abstract record JSMarshalerTypeNode
    {
        private protected JSMarshalerTypeNode(MarshalerKind kind, string managedTypeName)
        {
            Kind = kind;
            ManagedTypeName = managedTypeName;
        }

        public MarshalerKind Kind { get; }

        // The C# type, as the marshalling lambda of a Task or a delegate declares it.
        public string ManagedTypeName { get; }
    }

    // A type without type arguments, also the element of an array, a view or a nullable: void, discard and the types that have a ToJS and ToManaged overload of their own.
    internal sealed record JSSimpleNode(MarshalerKind Kind, string ManagedTypeName) : JSMarshalerTypeNode(Kind, ManagedTypeName);

    // The generator of the underlying type writes the code: the ToJS and ToManaged overloads for T? have the same names as those for T.
    internal sealed record JSNullableNode(JSSimpleNode Underlying, string ManagedTypeName) : JSMarshalerTypeNode(MarshalerKind.Nullable, ManagedTypeName);

    internal sealed record JSArrayNode(JSSimpleNode Element, string ManagedTypeName) : JSMarshalerTypeNode(MarshalerKind.Array, ManagedTypeName);

    internal sealed record JSViewNode(MarshalerKind ViewKind, JSSimpleNode Element, string ManagedTypeName) : JSMarshalerTypeNode(ViewKind, ManagedTypeName);

    // The result is null for a Task that has none.
    internal sealed record JSTaskNode(JSMarshalerTypeNode? Result, string ManagedTypeName) : JSMarshalerTypeNode(MarshalerKind.Task, ManagedTypeName);

    // The arguments of a delegate, and for a Func the result as the last one.
    internal sealed record JSDelegateNode(bool IsAction, SequenceEqualImmutableArray<JSMarshalerTypeNode> Arguments, string ManagedTypeName)
        : JSMarshalerTypeNode(IsAction ? MarshalerKind.Action : MarshalerKind.Function, ManagedTypeName);
}
