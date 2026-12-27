// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceGenerators;

namespace Microsoft.Interop.JavaScript
{
    // What the JSImport and JSExport generators share before they write a stub: finding the methods that have the attribute and resolving their signatures.
    internal static class JSMethodStubPipeline
    {
        public const string CalculateStubInformationStep = "CalculateStubInformation";

        internal sealed record StubGenerationContext<TAttributeData>(
            JSSignatureContext SignatureContext,
            ContainingSyntaxContext ContainingSyntaxContext,
            DeclarationHeader StubMethodSyntaxTemplate,
            MethodSignatureDiagnosticLocations DiagnosticLocation,
            TAttributeData AttributeData);

        // The methods that can have a stub: those whose declaration is valid. The invalid ones are only reported by the analyzer.
        public static IncrementalValuesProvider<StubGenerationContext<TAttributeData>> GetStubContexts<TAttributeData>(
            IncrementalGeneratorInitializationContext context,
            string attributeName,
            bool isExport,
            Func<AttributeData, TAttributeData> getAttributeData)
        {
            var methodsToGenerate = context.SyntaxProvider
                .ForAttributeWithMetadataName(attributeName,
                    static (node, ct) => node is MethodDeclarationSyntax,
                    static (context, ct) => new { Syntax = (MethodDeclarationSyntax)context.TargetNode, Symbol = (IMethodSymbol)context.TargetSymbol });

            IncrementalValueProvider<StubEnvironment> stubEnvironment = context.CreateStubEnvironmentProvider();

            return methodsToGenerate
                .Combine(stubEnvironment)
                .Select((data, ct) => CalculateStubInformation(data.Left.Syntax, data.Left.Symbol, data.Right, attributeName, isExport, getAttributeData, ct))
                .WithTrackingName(CalculateStubInformationStep)
                .Where(static data => !data.SignatureContext.HasInvalidDeclaration);
        }

        private static StubGenerationContext<TAttributeData> CalculateStubInformation<TAttributeData>(
            MethodDeclarationSyntax originalSyntax,
            IMethodSymbol symbol,
            StubEnvironment environment,
            string attributeName,
            bool isExport,
            Func<AttributeData, TAttributeData> getAttributeData,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            AttributeData? attribute = null;
            foreach (AttributeData attr in symbol.GetAttributes())
            {
                if (attr.AttributeClass is not null
                    && attr.AttributeClass.ToDisplayString() == attributeName)
                {
                    attribute = attr;
                }
            }

            Debug.Assert(attribute is not null);

            var locations = new MethodSignatureDiagnosticLocations(originalSyntax);
            var generatorDiagnostics = new GeneratorDiagnosticsBag(new DescriptorProvider(), locations, SR.ResourceManager, typeof(FxResources.Microsoft.Interop.JavaScript.JSImportGenerator.SR));
            var declaration = JSMethodDeclaration.From(symbol, originalSyntax, isExport);
            var signatureContext = JSSignatureContext.Create(declaration, symbol, environment, generatorDiagnostics, ct);
            ContainingSyntaxContext containingTypeContext = originalSyntax.GetContainingSyntaxContext();
            DeclarationHeader methodTemplate = ContainingTypeUtilities.GetDeclarationHeader(originalSyntax);

            return new StubGenerationContext<TAttributeData>(signatureContext, containingTypeContext, methodTemplate, locations, getAttributeData(attribute!));
        }
    }
}
