// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.Interop.JavaScript
{
    // What the declaration of a JSImport or JSExport method says, as plain values: JSMethodResolver decides on these whether the method can be generated.
    internal sealed record JSMethodDeclaration(
        string Name,
        string DisplayName,
        Location Location,
        JSImportInfo? Import,
        JSExportInfo? Export,
        bool IsStatic,
        bool IsGeneric,
        bool HasBody,
        bool IsPartial,
        bool ReturnsByRef,
        string? NonPartialContainingType)
    {
        public static JSMethodDeclaration? From(IMethodSymbol method, MethodDeclarationSyntax syntax)
        {
            JSImportInfo? import = null;
            JSExportInfo? export = null;
            foreach (AttributeData attribute in method.GetAttributes())
            {
                if (IsAttribute(attribute, "JSImportAttribute"))
                {
                    import = JSImportInfo.From(attribute);
                }
                else if (IsAttribute(attribute, "JSExportAttribute"))
                {
                    export = JSExportInfo.From(attribute);
                }
            }
            if (import is null && export is null)
            {
                // no attribute means no JSMethodDeclaration, early return
                return null;
            }

            string? nonPartialContainingType = syntax.Parent is TypeDeclarationSyntax typeDeclaration && !typeDeclaration.IsInPartialContext(out SyntaxToken? nonPartialIdentifier)
                ? nonPartialIdentifier?.Text
                : null;
            return new JSMethodDeclaration(
                method.Name,
                method.ToDisplayString(),
                syntax.Identifier.GetLocation(),
                import,
                export,
                IsStatic: syntax.Modifiers.Any(SyntaxKind.StaticKeyword),
                IsGeneric: syntax.TypeParameterList is not null,
                HasBody: syntax.Body is not null || syntax.ExpressionBody is not null,
                IsPartial: syntax.Modifiers.Any(SyntaxKind.PartialKeyword),
                ReturnsByRef: method.ReturnsByRef || method.ReturnsByRefReadonly,
                nonPartialContainingType);
        }

        private static bool IsAttribute(AttributeData attribute, string name)
            => attribute.AttributeClass is { ContainingType: null } type
                && type.Name == name
                && type.ContainingNamespace?.ToDisplayString() == Constants.JavaScriptNamespace;
    }

    // The JSImport attribute of a method. FunctionName is null if the arguments cannot be read; ModuleName is also null if there is no module.
    internal sealed record JSImportInfo(Location Location, string? FunctionName, string? ModuleName)
    {
        public static JSImportInfo From(AttributeData attribute)
        {
            Location location = attribute.GetLocation();

            // This can occur when targeting an incompatible reference assembly.
            if (attribute.AttributeClass?.TypeKind is null or TypeKind.Error)
            {
                return new JSImportInfo(location, null, null);
            }

            // the function name has to be a string, and the module name a string or null
            return attribute.ConstructorArguments switch
            {
                [{ Kind: TypedConstantKind.Primitive, Value: string functionName }] => new JSImportInfo(location, functionName, null),
                [{ Kind: TypedConstantKind.Primitive, Value: string functionName }, { Kind: TypedConstantKind.Primitive, Value: string or null } moduleName] => new JSImportInfo(location, functionName, (string?)moduleName.Value),
                _ => new JSImportInfo(location, null, null),
            };
        }
    }

    // The JSExport attribute of a method, which has no arguments.
    internal sealed record JSExportInfo(Location Location)
    {
        public static JSExportInfo From(AttributeData attribute) => new JSExportInfo(attribute.GetLocation());
    }

    internal static class JSAttributeDataExtensions
    {
        public static Location GetLocation(this AttributeData attribute)
            => attribute.ApplicationSyntaxReference is { } reference ? reference.SyntaxTree.GetLocation(reference.Span) : Location.None;
    }
}
