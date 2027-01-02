// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGenerators;

namespace Microsoft.Interop.JavaScript
{
    // What the JSImport and JSExport generators share before they write a stub: finding the methods that have the attribute and resolving their signatures.
    internal static class JSMethodStubPipeline
    {
        public const string CalculateStubInformationStep = "CalculateStubInformation";

        // Everything that the two parts of a partial method have to agree on, except for the modifiers.
        private static readonly SymbolDisplayFormat s_placeholderFormat = new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
            memberOptions: SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeRef | SymbolDisplayMemberOptions.IncludeParameters,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeExtensionThis,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

        // CanGenerate is false for a method that fails to resolve, and for every method of a project that does not allow the generated code, which is unsafe.
        // PlaceholderSignature is what a JSImport method that cannot be generated is implemented with, or null if it gets no implementation.
        internal sealed record StubGenerationContext(
            JSMethodDeclaration Declaration,
            JSSignatureContext SignatureContext,
            ContainingSyntaxContext ContainingSyntaxContext,
            DeclarationHeader StubMethodSyntaxTemplate,
            MethodSignatureDiagnosticLocations DiagnosticLocation,
            bool CanGenerate,
            string? PlaceholderSignature);

        // All methods that have the attribute, whether they can be generated or not. The analyzer reports why one cannot.
        public static IncrementalValuesProvider<StubGenerationContext> GetStubContexts(IncrementalGeneratorInitializationContext context, string attributeName)
        {
            var methodsToGenerate = context.SyntaxProvider
                .ForAttributeWithMetadataName(attributeName,
                    static (node, ct) => node is MethodDeclarationSyntax,
                    static (context, ct) => new { Syntax = (MethodDeclarationSyntax)context.TargetNode, Symbol = (IMethodSymbol)context.TargetSymbol });

            IncrementalValueProvider<StubEnvironment> stubEnvironment = context.CreateStubEnvironmentProvider();

            return methodsToGenerate
                .Combine(stubEnvironment)
                .Select(static (data, ct) => CalculateStubInformation(data.Left.Syntax, data.Left.Symbol, data.Right, ct))
                .WithTrackingName(CalculateStubInformationStep);
        }

        private static StubGenerationContext CalculateStubInformation(
            MethodDeclarationSyntax originalSyntax,
            IMethodSymbol symbol,
            StubEnvironment environment,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            var locations = new MethodSignatureDiagnosticLocations(originalSyntax);
            var generatorDiagnostics = new GeneratorDiagnosticsBag(new DescriptorProvider(), locations, SR.ResourceManager, typeof(FxResources.Microsoft.Interop.JavaScript.JSImportGenerator.SR));
            // not null: the method was found by its attribute
            JSMethodDeclaration declaration = JSMethodDeclaration.From(symbol, originalSyntax)!;
            var signatureContext = JSSignatureContext.Create(declaration, symbol, environment, generatorDiagnostics, ct);
            ContainingSyntaxContext containingTypeContext = originalSyntax.GetContainingSyntaxContext();
            DeclarationHeader methodTemplate = ContainingTypeUtilities.GetDeclarationHeader(originalSyntax);

            bool canGenerate = !signatureContext.HasFailures && environment.Compilation.Options is CSharpCompilationOptions { AllowUnsafe: true };
            string? placeholderSignature = canGenerate ? null : GetPlaceholderSignature(declaration, symbol, methodTemplate);

            return new StubGenerationContext(declaration, signatureContext, containingTypeContext, methodTemplate, locations, canGenerate, placeholderSignature);
        }

        // A partial method without an implementation is an error in a declaration (CS8795). The compiler stops at those, before it asks the analyzers for
        // their diagnostics, so the reason why the method was not generated would be missing from the output of a build.
        private static string? GetPlaceholderSignature(JSMethodDeclaration declaration, IMethodSymbol method, DeclarationHeader methodTemplate)
        {
            if (declaration is not { Import: not null, IsPartial: true, HasBody: false })
            {
                return null;
            }
            // a type that does not exist is such an error itself, and a placeholder would only repeat it in generated code
            if (method.ReturnType.TypeKind == TypeKind.Error || method.Parameters.Any(static parameter => parameter.Type.TypeKind == TypeKind.Error))
            {
                return null;
            }
            return $"{string.Join(" ", methodTemplate.Modifiers)} {method.ToDisplayString(s_placeholderFormat)}";
        }
    }
}
