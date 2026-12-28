// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

using Microsoft.CodeAnalysis;

namespace Microsoft.Interop.JavaScript
{
    internal sealed record JSSignatureContext
    {
        private static SymbolDisplayFormat TypeAndContainingTypesStyle { get; } = new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes
        );

        private static SymbolDisplayFormat TypeContainingTypesAndNamespacesStyle { get; } = new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

        internal static readonly string GeneratorName = typeof(JSImportGenerator).Assembly.GetName().Name;

        internal static readonly string GeneratorVersion = typeof(JSImportGenerator).Assembly.GetName().Version.ToString();

        public SignatureContext SignatureContext { get; private init; }

        public static JSSignatureContext Create(
            JSMethodDeclaration declaration,
            IMethodSymbol method,
            StubEnvironment env,
            GeneratorDiagnosticsBag diagnostics,
            CancellationToken token)
        {
            // Cancel early if requested
            token.ThrowIfCancellationRequested();

            ImmutableArray<IUseSiteAttributeParser> useSiteAttributeParsers = ImmutableArray.Create<IUseSiteAttributeParser>(new JSMarshalAsAttributeParser(env.Compilation));
            var jsMarshallingAttributeParser = new MarshallingInfoParser(
                diagnostics,
                new MethodSignatureElementInfoProvider(env.Compilation, diagnostics, method, useSiteAttributeParsers),
                useSiteAttributeParsers,
                ImmutableArray.Create<IMarshallingInfoAttributeParser>(new JSMarshalAsAttributeParser(env.Compilation)),
                ImmutableArray.Create<ITypeBasedMarshallingInfoProvider>(new FallbackJSMarshallingInfoProvider()));
            SignatureContext sigContext = SignatureContext.Create(method, jsMarshallingAttributeParser, env, new CodeEmitOptions(SkipInit: true), typeof(JSImportGenerator).Assembly);

            // the parser saw one parameter at a time; from here on every element is resolved, with the declaration of the method in view
            JSMethodResolution resolution = JSMethodResolver.Resolve(declaration, sigContext.ElementTypeInformation);
            sigContext = sigContext with { ElementTypeInformation = resolution.Elements.Array };
            foreach (JSMethodResolutionFailure failure in resolution.Failures.Array)
            {
                ReportFailure(diagnostics, declaration, failure);
            }

            string stubTypeFullName = method.ContainingType.ToDisplayString(TypeContainingTypesAndNamespacesStyle);

            // there could be multiple method signatures with the same name, get unique signature name
            uint hash = 17;
            int typesHash;
            unchecked
            {
                foreach (var param in sigContext.ElementTypeInformation)
                {
                    // Manually hash the managed type names character by character as
                    // string hashes are not stable across runs.
                    foreach (char c in param.ManagedType.FullTypeName)
                        hash = hash * 31 + c;
                }
                typesHash = (int)(hash & int.MaxValue);
            };

            string fullName = $"{method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{CodeWriterHelpers.EscapeIdentifier(method.Name)}";
            string qualifiedName = GetFullyQualifiedMethodName(env, method);
            string typesHashString = typesHash.ToString(CultureInfo.InvariantCulture);

            return new JSSignatureContext()
            {
                SignatureContext = sigContext,
                TypesHash = typesHash,
                StubTypeFullName = stubTypeFullName,
                MethodName = fullName,
                QualifiedMethodName = qualifiedName,
                BindingName = "__signature_" + method.Name + "_" + typesHashString,
                WrapperName = "__Wrapper_" + method.Name + "_" + typesHashString,
                AssemblyName = env.Compilation.AssemblyName,
                HasFailures = !resolution.Failures.Array.IsEmpty,
            };
        }

        private static void ReportFailure(GeneratorDiagnosticsBag diagnostics, JSMethodDeclaration declaration, JSMethodResolutionFailure failure)
        {
            switch (failure.Kind)
            {
                case JSMethodResolutionFailureKind.InvalidImportShape:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.InvalidImportAttributedMethodSignature, declaration.Location, declaration.Name));
                    break;
                case JSMethodResolutionFailureKind.ImportContainingTypeNotPartial:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.InvalidImportAttributedMethodContainingTypeMissingModifiers, declaration.Location, declaration.Name, declaration.NonPartialContainingType!));
                    break;
                case JSMethodResolutionFailureKind.UnreadableImportAttribute:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.ConfigurationNotSupported, declaration.Import!.Location, "Invalid syntax"));
                    break;
                case JSMethodResolutionFailureKind.InvalidExportShape:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.InvalidExportAttributedMethodSignature, declaration.Location, declaration.Name));
                    break;
                case JSMethodResolutionFailureKind.ExportContainingTypeNotPartial:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.InvalidExportAttributedMethodContainingTypeMissingModifiers, declaration.Location, declaration.Name, declaration.NonPartialContainingType!));
                    break;
                case JSMethodResolutionFailureKind.RefReturn:
                    diagnostics.ReportDiagnostic(DiagnosticInfo.Create(GeneratorDiagnostics.ReturnConfigurationNotSupported, declaration.Location, "ref return", declaration.DisplayName));
                    break;
                case JSMethodResolutionFailureKind.ElementNotResolved:
                    diagnostics.ReportGeneratorDiagnostics([new GeneratorDiagnostic.NotSupported(failure.Element!)
                    {
                        NotSupportedDetails = GetElementFailureMessage(failure.Element!),
                    }]);
                    break;
                case JSMethodResolutionFailureKind.SpanAndTask:
                    diagnostics.ReportGeneratorDiagnostics([new GeneratorDiagnostic.NotSupported(failure.Element!)
                    {
                        NotSupportedDetails = SR.SpanAndTaskNotSupported,
                    }]);
                    break;
                default:
                    throw new UnreachableException();
            }
        }

        private static string? GetElementFailureMessage(TypePositionInfo element)
        {
            JSTypeResolutionFailure failure = ((JSMarshallingInfo)element.MarshallingAttributeInfo).Resolution.Failure;
            return failure.Kind switch
            {
                JSTypeResolutionFailureKind.Unsupported => SR.Format(SR.TypeNotSupportedName, element.ManagedType.FullTypeName),
                JSTypeResolutionFailureKind.NeedsAnnotation => SR.Format(SR.UseJSMarshalAsAttribute, element.ManagedType.FullTypeName),
                JSTypeResolutionFailureKind.Reason => failure.Reason,
                _ => throw new UnreachableException(),
            };
        }

        private static string GetFullyQualifiedMethodName(StubEnvironment env, IMethodSymbol method)
        {
            // JS binding uses slash-separated nested type names.
            string typeName = method.ContainingType.ToDisplayString(TypeAndContainingTypesStyle).Replace(".", "/");

            if (!method.ContainingType.ContainingNamespace.IsGlobalNamespace)
                typeName = $"{method.ContainingType.ContainingNamespace.ToDisplayString()}.{typeName}";

            return $"[{env.Compilation.AssemblyName}]{typeName}:{method.Name}";
        }
        public string StubTypeFullName { get; init; }
        public int TypesHash { get; init; }

        public string MethodName { get; init; }
        public string QualifiedMethodName { get; init; }
        public string BindingName { get; init; }
        public string WrapperName { get; init; }
        public string AssemblyName { get; init; }
        public bool HasFailures { get; init; }

        public override int GetHashCode()
        {
            throw new UnreachableException();
        }
    }
}
