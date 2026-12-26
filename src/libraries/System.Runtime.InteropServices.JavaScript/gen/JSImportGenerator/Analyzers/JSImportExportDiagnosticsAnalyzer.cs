// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Interop.JavaScript
{
    /// <summary>
    /// Abstract base analyzer for JSImport and JSExport diagnostics.
    /// Derived classes specialize for each attribute type.
    /// </summary>
    public abstract class JSInteropDiagnosticsAnalyzer : DiagnosticAnalyzer
    {
        // Diagnostic descriptors shared by both JSImport and JSExport analyzers.
        private static readonly ImmutableArray<DiagnosticDescriptor> s_sharedDescriptors = ImmutableArray.Create(
            GeneratorDiagnostics.ParameterTypeNotSupported,
            GeneratorDiagnostics.ReturnTypeNotSupported,
            GeneratorDiagnostics.ParameterTypeNotSupportedWithDetails,
            GeneratorDiagnostics.ReturnTypeNotSupportedWithDetails,
            GeneratorDiagnostics.ParameterConfigurationNotSupported,
            GeneratorDiagnostics.ReturnConfigurationNotSupported,
            GeneratorDiagnostics.ConfigurationNotSupported,
            GeneratorDiagnostics.ConfigurationValueNotSupported,
            GeneratorDiagnostics.MarshallingAttributeConfigurationNotSupported);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            s_sharedDescriptors
                .Add(InvalidSignatureDescriptor)
                .Add(ContainingTypeMissingModifiersDescriptor)
                .Add(RequiresAllowUnsafeBlocksDescriptor);

        /// <summary>The metadata name of the attribute this analyzer handles.</summary>
        protected abstract string AttributeMetadataName { get; }

        /// <summary>Descriptor for an invalid method signature for this attribute type.</summary>
        protected abstract DiagnosticDescriptor InvalidSignatureDescriptor { get; }

        /// <summary>Descriptor when the containing type is missing partial modifiers.</summary>
        protected abstract DiagnosticDescriptor ContainingTypeMissingModifiersDescriptor { get; }

        /// <summary>Descriptor reported when AllowUnsafeBlocks is not enabled.</summary>
        protected abstract DiagnosticDescriptor RequiresAllowUnsafeBlocksDescriptor { get; }

        /// <summary>
        /// When <see langword="true"/>, the method must have a body and must not be partial.
        /// When <see langword="false"/>, the method must not have a body and must be partial.
        /// </summary>
        protected abstract bool RequiresImplementation { get; }

        /// <summary>
        /// Calculate the diagnostics of a method: about its declaration and about its marshalling.
        /// </summary>
        protected abstract ImmutableArray<DiagnosticInfo> CalculateDiagnostics(
            MethodDeclarationSyntax methodSyntax,
            IMethodSymbol method,
            AttributeData attr,
            StubEnvironment environment,
            System.Threading.CancellationToken ct);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(context =>
            {
                INamedTypeSymbol? attrType = context.Compilation.GetTypeByMetadataName(AttributeMetadataName);
                if (attrType is null)
                    return;

                StubEnvironment env = new StubEnvironment(
                    context.Compilation,
                    context.Compilation.GetEnvironmentFlags());

                bool unsafeEnabled = context.Compilation.Options is CSharpCompilationOptions { AllowUnsafe: true };

                int foundMethod = 0;

                context.RegisterSymbolAction(symbolContext =>
                {
                    IMethodSymbol method = (IMethodSymbol)symbolContext.Symbol;
                    foreach (AttributeData attr in method.GetAttributes())
                    {
                        if (SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attrType))
                        {
                            if (AnalyzeMethod(symbolContext, method, attr, env))
                            {
                                Interlocked.Exchange(ref foundMethod, 1);
                            }
                            break;
                        }
                    }
                }, SymbolKind.Method);

                if (!unsafeEnabled)
                {
                    context.RegisterCompilationEndAction(endContext =>
                    {
                        if (Volatile.Read(ref foundMethod) != 0)
                        {
                            endContext.ReportDiagnostic(DiagnosticInfo.Create(RequiresAllowUnsafeBlocksDescriptor, null).ToDiagnostic());
                        }
                    });
                }
            });
        }

        private bool AnalyzeMethod(SymbolAnalysisContext context, IMethodSymbol method, AttributeData attr, StubEnvironment env)
        {
            foreach (SyntaxReference syntaxRef in method.DeclaringSyntaxReferences)
            {
                if (syntaxRef.GetSyntax(context.CancellationToken) is MethodDeclarationSyntax methodSyntax)
                {
                    foreach (DiagnosticInfo diagnostic in CalculateDiagnostics(methodSyntax, method, attr, env, context.CancellationToken))
                    {
                        context.ReportDiagnostic(diagnostic.ToDiagnostic());
                    }
                    break;
                }
            }
            return true;
        }
    }
}
