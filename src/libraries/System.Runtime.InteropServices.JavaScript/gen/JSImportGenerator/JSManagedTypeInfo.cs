// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Microsoft.Interop.JavaScript
{
    internal abstract record JSTypeInfo(KnownManagedType KnownType, string FullTypeName)
    {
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
                    if (CreateJSTypeInfoForTypeSymbol(nullable.TypeArguments[0]) is JSSimpleTypeInfo uti)
                    {
                        return new JSNullableTypeInfo(uti, fullTypeName);
                    }
                    return new JSInvalidTypeInfo();

                // array
                case IArrayTypeSymbol { IsSZArray: true, ElementType: ITypeSymbol elementType }:
                    if (CreateJSTypeInfoForTypeSymbol(elementType) is JSSimpleTypeInfo eti)
                    {
                        return new JSArrayTypeInfo(eti, fullTypeName);
                    }
                    return new JSInvalidTypeInfo();

                // task
                case ITypeSymbol when fullTypeName == Constants.TaskGlobal:
                    return new JSTaskTypeInfo(new JSSimpleTypeInfo(KnownManagedType.Void, "void"), fullTypeName);
                case INamedTypeSymbol { TypeArguments.Length: 1 } taskType when fullTypeName.StartsWith(Constants.TaskGlobal, StringComparison.Ordinal):
                    // a Task result can also be an array or a delegate; JSGeneratorResolver decides which of those it supports
                    JSTypeInfo rti = CreateJSTypeInfoForTypeSymbol(taskType.TypeArguments[0]);
                    if (rti is JSSimpleTypeInfo or JSArrayTypeInfo or JSFunctionTypeInfo)
                    {
                        return new JSTaskTypeInfo(rti, fullTypeName);
                    }
                    return new JSInvalidTypeInfo();

                // span
                case INamedTypeSymbol { TypeArguments.Length: 1 } spanType when fullTypeName.StartsWith(Constants.SpanGlobal, StringComparison.Ordinal):
                    if (CreateJSTypeInfoForTypeSymbol(spanType.TypeArguments[0]) is JSSimpleTypeInfo sti)
                    {
                        return new JSSpanTypeInfo(sti, fullTypeName);
                    }
                    return new JSInvalidTypeInfo();

                // array segment
                case INamedTypeSymbol { TypeArguments.Length: 1 } arraySegmentType when fullTypeName.StartsWith(Constants.ArraySegmentGlobal, StringComparison.Ordinal):
                    if (CreateJSTypeInfoForTypeSymbol(arraySegmentType.TypeArguments[0]) is JSSimpleTypeInfo gti)
                    {
                        return new JSArraySegmentTypeInfo(gti, fullTypeName);
                    }
                    return new JSInvalidTypeInfo();

                // action
                case ITypeSymbol when fullTypeName == Constants.ActionGlobal:
                    return new JSFunctionTypeInfo(true, Array.Empty<JSTypeInfo>(), fullTypeName);
                case INamedTypeSymbol actionType when fullTypeName.StartsWith(Constants.ActionGlobal, StringComparison.Ordinal):
                    var argumentTypes = actionType.TypeArguments
                        .Select(CreateJSTypeInfoForDelegateArgument)
                        .ToArray();
                    if (argumentTypes.Any(x => x is null))
                    {
                        return new JSInvalidTypeInfo();
                    }
                    return new JSFunctionTypeInfo(true, argumentTypes!, fullTypeName);

                // function
                case INamedTypeSymbol funcType when fullTypeName.StartsWith(Constants.FuncGlobal, StringComparison.Ordinal):
                    var signatureTypes = funcType.TypeArguments
                        .Select(CreateJSTypeInfoForDelegateArgument)
                        .ToArray();
                    if (signatureTypes.Any(x => x is null))
                    {
                        return new JSInvalidTypeInfo();
                    }
                    return new JSFunctionTypeInfo(false, signatureTypes!, fullTypeName);
                default:
                    // JS Interop generator does not support the marshalling of structs
                    // In case structs were to be allowed for marshalling in the future,
                    // disallow marshalling of structs with the InlineArrayAttribute
                    return new JSInvalidTypeInfo();
            }
        }

        // a delegate argument or result can also be a Task; JSGeneratorResolver decides which of those it supports
        private static JSTypeInfo? CreateJSTypeInfoForDelegateArgument(ITypeSymbol type)
        {
            JSTypeInfo typeInfo = CreateJSTypeInfoForTypeSymbol(type);
            return typeInfo is JSSimpleTypeInfo or JSTaskTypeInfo ? typeInfo : null;
        }
    }

    internal sealed record JSInvalidTypeInfo() : JSSimpleTypeInfo(KnownManagedType.None, "");

    internal record JSSimpleTypeInfo(KnownManagedType KnownType, string FullTypeName) : JSTypeInfo(KnownType, FullTypeName);

    internal sealed record JSArrayTypeInfo(JSSimpleTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Array, FullTypeName);

    internal sealed record JSSpanTypeInfo(JSSimpleTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Span, FullTypeName);

    internal sealed record JSArraySegmentTypeInfo(JSSimpleTypeInfo ElementTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.ArraySegment, FullTypeName);

    internal sealed record JSTaskTypeInfo(JSTypeInfo ResultTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Task, FullTypeName);

    internal sealed record JSNullableTypeInfo(JSSimpleTypeInfo ResultTypeInfo, string FullTypeName) : JSTypeInfo(KnownManagedType.Nullable, FullTypeName);

    internal sealed record JSFunctionTypeInfo(bool IsAction, JSTypeInfo[] ArgsTypeInfo, string FullTypeName) : JSTypeInfo(IsAction ? KnownManagedType.Action : KnownManagedType.Function, FullTypeName)
    {
        public bool Equals(JSFunctionTypeInfo? other)
        {
            return other is not null
                && IsAction == other.IsAction
                && ArgsTypeInfo.SequenceEqual(other.ArgsTypeInfo);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IsAction.GetHashCode();
                foreach (JSTypeInfo argument in ArgsTypeInfo)
                {
                    hash = hash * 31 + argument.GetHashCode();
                }
                return hash;
            }
        }
    }
}
