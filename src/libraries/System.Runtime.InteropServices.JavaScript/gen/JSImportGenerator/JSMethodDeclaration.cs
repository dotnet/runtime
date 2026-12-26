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
        // the name of the method with its type and parameters, as the diagnostic about a ref return writes it
        string DisplayName,
        Location Location,
        // JSExport has a body that the generator calls, and JSImport has none: the generator writes it
        bool IsExport,
        bool IsStatic,
        bool IsGeneric,
        bool HasBody,
        bool IsPartial,
        bool ReturnsByRef,
        string? NonPartialContainingType)
    {
        public static JSMethodDeclaration From(IMethodSymbol method, MethodDeclarationSyntax syntax, bool isExport)
        {
            string? nonPartialContainingType = syntax.Parent is TypeDeclarationSyntax typeDeclaration && !typeDeclaration.IsInPartialContext(out SyntaxToken? nonPartialIdentifier)
                ? nonPartialIdentifier?.Text
                : null;
            return new JSMethodDeclaration(
                method.Name,
                method.ToDisplayString(),
                syntax.Identifier.GetLocation(),
                isExport,
                IsStatic: syntax.Modifiers.Any(SyntaxKind.StaticKeyword),
                IsGeneric: syntax.TypeParameterList is not null,
                HasBody: syntax.Body is not null || syntax.ExpressionBody is not null,
                IsPartial: syntax.Modifiers.Any(SyntaxKind.PartialKeyword),
                ReturnsByRef: method.ReturnsByRef || method.ReturnsByRefReadonly,
                nonPartialContainingType);
        }
    }
}
