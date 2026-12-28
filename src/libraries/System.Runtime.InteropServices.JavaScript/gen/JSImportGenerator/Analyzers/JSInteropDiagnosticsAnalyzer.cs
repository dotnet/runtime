// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Interop.JavaScript
{
    /// <summary>
    /// Analyzer that reports why a method with a <see cref="System.Runtime.InteropServices.JavaScript.JSImportAttribute"/> or a <see cref="System.Runtime.InteropServices.JavaScript.JSExportAttribute"/> cannot be generated.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class JSInteropDiagnosticsAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
            GeneratorDiagnostics.InvalidImportAttributedMethodSignature,
            GeneratorDiagnostics.InvalidImportAttributedMethodContainingTypeMissingModifiers,
            GeneratorDiagnostics.JSImportRequiresAllowUnsafeBlocks,
            GeneratorDiagnostics.InvalidExportAttributedMethodSignature,
            GeneratorDiagnostics.InvalidExportAttributedMethodContainingTypeMissingModifiers,
            GeneratorDiagnostics.JSExportRequiresAllowUnsafeBlocks,
            GeneratorDiagnostics.ParameterTypeNotSupported,
            GeneratorDiagnostics.ReturnTypeNotSupported,
            GeneratorDiagnostics.ParameterTypeNotSupportedWithDetails,
            GeneratorDiagnostics.ReturnTypeNotSupportedWithDetails,
            GeneratorDiagnostics.ParameterConfigurationNotSupported,
            GeneratorDiagnostics.ReturnConfigurationNotSupported,
            GeneratorDiagnostics.ConfigurationNotSupported,
            GeneratorDiagnostics.ConfigurationValueNotSupported,
            GeneratorDiagnostics.MarshallingAttributeConfigurationNotSupported);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(static context =>
            {
                Compilation compilation = context.Compilation;
                if (compilation.GetTypeByMetadataName(Constants.JSImportAttribute) is null
                    && compilation.GetTypeByMetadataName(Constants.JSExportAttribute) is null)
                {
                    return;
                }

                StubEnvironment environment = new StubEnvironment(compilation, compilation.GetEnvironmentFlags());

                // Set from several threads, but only ever to true, and read after all methods are done.
                bool usesImport = false;
                bool usesExport = false;

                context.RegisterSymbolAction(symbolContext =>
                {
                    if (AnalyzeMethod(symbolContext, (IMethodSymbol)symbolContext.Symbol, environment) is not { } declaration)
                    {
                        return;
                    }
                    if (declaration.Import is not null)
                    {
                        usesImport = true;
                    }
                    if (declaration.Export is not null)
                    {
                        usesExport = true;
                    }
                }, SymbolKind.Method);

                if (compilation.Options is CSharpCompilationOptions { AllowUnsafe: true })
                {
                    return;
                }

                // AllowUnsafeBlocks is an option of the project, so a missing one is reported once and not for each method.
                context.RegisterCompilationEndAction(endContext =>
                {
                    if (usesImport)
                    {
                        endContext.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.JSImportRequiresAllowUnsafeBlocks, null).ToDiagnostic());
                    }
                    if (usesExport)
                    {
                        endContext.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.JSExportRequiresAllowUnsafeBlocks, null).ToDiagnostic());
                    }
                });
            });
        }

        // Reports the failures of a method and returns its declaration, or null if it has neither attribute.
        private static JSMethodDeclaration? AnalyzeMethod(SymbolAnalysisContext context, IMethodSymbol method, StubEnvironment environment)
        {
            foreach (SyntaxReference syntaxReference in method.DeclaringSyntaxReferences)
            {
                if (syntaxReference.GetSyntax(context.CancellationToken) is not MethodDeclarationSyntax syntax)
                {
                    continue;
                }
                if (JSMethodDeclaration.From(method, syntax) is not { } declaration)
                {
                    return null;
                }

                var diagnostics = new GeneratorDiagnosticsBag(new DescriptorProvider(), new MethodSignatureDiagnosticLocations(syntax), SR.ResourceManager, typeof(FxResources.Microsoft.Interop.JavaScript.JSImportGenerator.SR));
                // resolves the method, which reports every failure
                _ = JSSignatureContext.Create(declaration, method, environment, diagnostics, context.CancellationToken);
                foreach (DiagnosticInfo diagnostic in diagnostics.Diagnostics)
                {
                    context.ReportDiagnostic(diagnostic.ToDiagnostic());
                }
                return declaration;
            }
            return null;
        }
    }
}
