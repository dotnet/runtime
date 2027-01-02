// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.CodeAnalysis;

namespace Microsoft.Interop.JavaScript
{
    internal sealed class JSMarshalAsAttributeParser : IMarshallingInfoAttributeParser, IUseSiteAttributeParser
    {
        private readonly INamedTypeSymbol _jsMarshalAsAttribute;
        private readonly INamedTypeSymbol? _jsType;

        public JSMarshalAsAttributeParser(Compilation compilation)
        {
            _jsMarshalAsAttribute = compilation.GetTypeByMetadataName(Constants.JSMarshalAsAttribute)!.ConstructUnboundGenericType();
            _jsType = compilation.GetTypeByMetadataName(Constants.JSType);
        }
        public bool CanParseAttributeType(INamedTypeSymbol attributeType) => attributeType.IsGenericType && SymbolEqualityComparer.Default.Equals(_jsMarshalAsAttribute, attributeType.ConstructUnboundGenericType());
        public MarshallingInfo ParseAttribute(AttributeData attributeData, ITypeSymbol type, int indirectionDepth, UseSiteAttributeProvider useSiteAttributes, GetMarshallingInfoCallback marshallingInfoCallback)
        {
            bool valid = true;
            JSTypeAnnotation annotation = ParseJSType(attributeData.AttributeClass!.TypeArguments[0], ref valid);
            return new JSUnresolvedMarshallingInfo(JSTypeInfo.CreateJSTypeInfoForTypeSymbol(type), valid ? annotation : JSInvalidAnnotation.Instance);
        }

        // Anything else is invalid: a C# type such as string or int[], a type parameter, or a type that doesn't exist. Valid is false then, and the caller makes one invalid annotation of the whole.
        // The part keeps its position, so an annotation with an argument of the wrong kind still has the right number of arguments.
        private JSTypeAnnotation ParseJSType(ITypeSymbol type, ref bool valid)
        {
            if (type is not INamedTypeSymbol { TypeKind: not TypeKind.Error } namedType
                || !SymbolEqualityComparer.Default.Equals(namedType.ContainingType, _jsType)
                || !Enum.TryParse(namedType.Name, out JSTypeFlags jsType))
            {
                return InvalidPart(ref valid);
            }

            return (jsType, namedType.TypeArguments) switch
            {
                (JSTypeFlags.Promise, [var result]) => new JSPromiseAnnotation(ParseJSType(result, ref valid)),
                (JSTypeFlags.Array, [var element]) => new JSArrayAnnotation(ParseJSType(element, ref valid)),
                (JSTypeFlags.Function, var arguments) => new JSFunctionAnnotation(ParseJSTypes(arguments, ref valid)),
                (JSTypeFlags.Promise or JSTypeFlags.Array, _) => InvalidPart(ref valid),
                _ => new JSSimpleAnnotation(jsType),
            };
        }

        private SequenceEqualImmutableArray<JSTypeAnnotation> ParseJSTypes(ImmutableArray<ITypeSymbol> types, ref bool valid)
        {
            var annotations = new List<JSTypeAnnotation>(types.Length);
            foreach (ITypeSymbol type in types)
            {
                annotations.Add(ParseJSType(type, ref valid));
            }
            return annotations.ToSequenceEqualImmutableArray();
        }

        private static JSInvalidAnnotation InvalidPart(ref bool valid)
        {
            valid = false;
            return JSInvalidAnnotation.Instance;
        }

        UseSiteAttributeData IUseSiteAttributeParser.ParseAttribute(AttributeData attributeData, IElementInfoProvider elementInfoProvider, GetMarshallingInfoCallback marshallingInfoCallback)
        {
            return new UseSiteAttributeData(0, NoCountInfo.Instance, attributeData);
        }
    }
}
