// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Microsoft.Interop.JavaScript
{
    // The C# type of a parameter or a return value, one record per shape, with the type infos of its element, result or arguments.
    // A child can be any type info, so a type that the generator does not marshal can still be described: JSTypeResolver says which shapes are marshaled.
    // KnownType is the type itself for a JSSimpleTypeInfo and the shape for the others.
    internal abstract record JSTypeInfo
    {
        private protected JSTypeInfo(KnownManagedType knownType, string fullTypeName)
        {
            KnownType = knownType;
            FullTypeName = fullTypeName;
        }

        public KnownManagedType KnownType { get; }

        public string FullTypeName { get; }

        private static bool IsType(ITypeSymbol type, string containingNamespace, string name)
            => type.Name == name
            && type.ContainingType is null
            && type.ContainingNamespace?.ToDisplayString() == containingNamespace;

        // Describes the type of a symbol. Only a type that cannot be described, such as a struct, a tuple or a dictionary, is a JSInvalidTypeInfo.
        public static JSTypeInfo CreateJSTypeInfoForTypeSymbol(ITypeSymbol type)
        {
            string fullTypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            switch (type)
            {
                case { SpecialType: SpecialType.System_Void }:
                    return new JSSimpleTypeInfo(KnownManagedType.Void, "void");
                case { SpecialType: SpecialType.System_Boolean }:
                    return new JSSimpleTypeInfo(KnownManagedType.Boolean, "bool");
                case { SpecialType: SpecialType.System_Byte }:
                    return new JSSimpleTypeInfo(KnownManagedType.Byte, "byte");
                case { SpecialType: SpecialType.System_Char }:
                    return new JSSimpleTypeInfo(KnownManagedType.Char, "char");
                case { SpecialType: SpecialType.System_Int16 }:
                    return new JSSimpleTypeInfo(KnownManagedType.Int16, "short");
                case { SpecialType: SpecialType.System_Int32 }:
                    return new JSSimpleTypeInfo(KnownManagedType.Int32, "int");
                case { SpecialType: SpecialType.System_Int64 }:
                    return new JSSimpleTypeInfo(KnownManagedType.Int64, "long");
                case { SpecialType: SpecialType.System_Single }:
                    return new JSSimpleTypeInfo(KnownManagedType.Single, "float");
                case { SpecialType: SpecialType.System_Double }:
                    return new JSSimpleTypeInfo(KnownManagedType.Double, "double");
                case { SpecialType: SpecialType.System_IntPtr }:
                case IPointerTypeSymbol { PointedAtType.SpecialType: SpecialType.System_Void }:
                    return new JSSimpleTypeInfo(KnownManagedType.IntPtr, "nint");
                case { SpecialType: SpecialType.System_DateTime }:
                    return new JSSimpleTypeInfo(KnownManagedType.DateTime, fullTypeName);
                case ITypeSymbol when fullTypeName == "global::System.DateTimeOffset":
                    return new JSSimpleTypeInfo(KnownManagedType.DateTimeOffset, fullTypeName);
                case ITypeSymbol when fullTypeName == "global::System.Exception":
                    return new JSSimpleTypeInfo(KnownManagedType.Exception, fullTypeName);
                case { SpecialType: SpecialType.System_Object }:
                    return new JSSimpleTypeInfo(KnownManagedType.Object, "object");
                case { SpecialType: SpecialType.System_String }:
                    return new JSSimpleTypeInfo(KnownManagedType.String, "string");
                case ITypeSymbol when fullTypeName == "global::System.Runtime.InteropServices.JavaScript.JSObject":
                    return new JSSimpleTypeInfo(KnownManagedType.JSObject, fullTypeName);

                //nullable
                case INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } nullable:
                    return new JSNullableTypeInfo(CreateJSTypeInfoForTypeSymbol(nullable.TypeArguments[0]), fullTypeName);

                // array
                case IArrayTypeSymbol { IsSZArray: true, ElementType: ITypeSymbol elementType }:
                    return new JSArrayTypeInfo(CreateJSTypeInfoForTypeSymbol(elementType), fullTypeName);

                // task
                case ITypeSymbol when fullTypeName == Constants.TaskGlobal:
                    return new JSTaskTypeInfo(new JSSimpleTypeInfo(KnownManagedType.Void, "void"), fullTypeName);
                case INamedTypeSymbol { TypeArguments.Length: 1 } taskType when IsType(taskType, Constants.TasksNamespace, "Task"):
                    return new JSTaskTypeInfo(CreateJSTypeInfoForTypeSymbol(taskType.TypeArguments[0]), fullTypeName);

                // span
                case INamedTypeSymbol { TypeArguments.Length: 1 } spanType when IsType(spanType, Constants.SystemNamespace, "Span"):
                    return new JSSpanTypeInfo(CreateJSTypeInfoForTypeSymbol(spanType.TypeArguments[0]), fullTypeName);

                // array segment
                case INamedTypeSymbol { TypeArguments.Length: 1 } arraySegmentType when IsType(arraySegmentType, Constants.SystemNamespace, "ArraySegment"):
                    return new JSArraySegmentTypeInfo(CreateJSTypeInfoForTypeSymbol(arraySegmentType.TypeArguments[0]), fullTypeName);

                // action
                case ITypeSymbol when fullTypeName == Constants.ActionGlobal:
                    return new JSFunctionTypeInfo(true, ImmutableArray<JSTypeInfo>.Empty.ToSequenceEqual(), fullTypeName);
                case INamedTypeSymbol actionType when IsType(actionType, Constants.SystemNamespace, "Action"):
                    return new JSFunctionTypeInfo(true, actionType.TypeArguments.Select(CreateJSTypeInfoForTypeSymbol).ToSequenceEqualImmutableArray(), fullTypeName);

                // function
                case INamedTypeSymbol funcType when IsType(funcType, Constants.SystemNamespace, "Func"):
                    return new JSFunctionTypeInfo(false, funcType.TypeArguments.Select(CreateJSTypeInfoForTypeSymbol).ToSequenceEqualImmutableArray(), fullTypeName);
                default:
                    // JS Interop generator does not support the marshalling of structs
                    // In case structs were to be allowed for marshalling in the future,
                    // disallow marshalling of structs with the InlineArrayAttribute
                    return new JSInvalidTypeInfo(fullTypeName);
            }
        }
    }

    internal sealed record JSSimpleTypeInfo(KnownManagedType KnownType, string FullTypeName) : JSTypeInfo(KnownType, FullTypeName);

    // A type that cannot be described, such as a struct, a tuple or a dictionary; its name is for reporting it. It is not a JSSimpleTypeInfo: no known type is hidden behind it.
    internal sealed record JSInvalidTypeInfo(string FullTypeName) : JSTypeInfo(KnownManagedType.None, FullTypeName);

    internal sealed record JSNullableTypeInfo(JSTypeInfo ResultTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Nullable, FullTypeName);

    internal sealed record JSArrayTypeInfo(JSTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Array, FullTypeName);

    internal sealed record JSSpanTypeInfo(JSTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Span, FullTypeName);

    internal sealed record JSArraySegmentTypeInfo(JSTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.ArraySegment, FullTypeName);

    internal sealed record JSTaskTypeInfo(JSTypeInfo ResultTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Task, FullTypeName);

    internal sealed record JSFunctionTypeInfo(bool IsAction, SequenceEqualImmutableArray<JSTypeInfo> ArgsTypeInfo, string FullTypeName)
        : JSTypeInfo(IsAction ? KnownManagedType.Action : KnownManagedType.Function, FullTypeName);
}
