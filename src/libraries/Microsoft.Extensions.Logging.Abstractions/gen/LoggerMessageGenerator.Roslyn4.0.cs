// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.DotnetRuntime.Extensions;
using Microsoft.CodeAnalysis.Text;
using SourceGenerators;

[assembly: System.Resources.NeutralResourcesLanguage("en-us")]

namespace Microsoft.Extensions.Logging.Generators
{
    [Generator]
    public partial class LoggerMessageGenerator : IIncrementalGenerator
    {
        public static class StepNames
        {
            public const string LoggerMessageTransform = nameof(LoggerMessageTransform);
            public const string LoggerMessageDistinctClasses = nameof(LoggerMessageDistinctClasses);
            public const string LoggerMessageParse = nameof(LoggerMessageParse);
        }

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // Stage 1: for each attributed method, produce a cheap equatable identity of the
            // containing class declaration. No parsing happens here: this transform runs once
            // per attributed method, so parsing the whole class inside it made generator time
            // grow with the square of the number of [LoggerMessage] methods in one declaration
            // (https://github.com/dotnet/runtime/issues/139213).
            IncrementalValuesProvider<LoggerClassIdentity> classIdentities = context.SyntaxProvider
                .ForAttributeWithMetadataName(
#if !ROSLYN4_4_OR_GREATER
                    context,
#endif
                    Parser.LoggerMessageAttribute,
                    (node, _) => node is MethodDeclarationSyntax,
                    (context, cancellationToken) =>
                    {
                        return context.TargetNode.Parent is ClassDeclarationSyntax classDeclaration
                            ? LoggerClassIdentity.From(classDeclaration)
                            : default;
                    })
#if ROSLYN4_4_OR_GREATER
                .WithTrackingName(StepNames.LoggerMessageTransform)
#endif
                ;

            // Stage 2: dedupe the identities so each class declaration is handled exactly once,
            // no matter how many of its methods carry the attribute.
            IncrementalValueProvider<ImmutableEquatableArray<LoggerClassIdentity>> distinctClasses =
                classIdentities.Collect().Select(static (items, _) =>
                {
                    var seen = new HashSet<LoggerClassIdentity>();
                    ImmutableArray<LoggerClassIdentity>.Builder? builder = null;
                    foreach (LoggerClassIdentity identity in items)
                    {
                        if (!identity.IsDefault && seen.Add(identity))
                        {
                            (builder ??= ImmutableArray.CreateBuilder<LoggerClassIdentity>()).Add(identity);
                        }
                    }

                    return builder?.ToImmutableEquatableArray() ?? ImmutableEquatableArray<LoggerClassIdentity>.Empty;
                })
#if ROSLYN4_4_OR_GREATER
                .WithTrackingName(StepNames.LoggerMessageDistinctClasses)
#endif
                ;

            // Stage 3: parse each distinct class declaration once per compilation, restoring the
            // pre-11.0 behavior of collecting the distinct class declarations and parsing each
            // one once. Diagnostics are deduplicated defensively, preserving the previous
            // output where repeated per-method parses produced duplicate diagnostics.
            IncrementalValueProvider<(ImmutableEquatableArray<(LoggerClassSpec LoggerClassSpec, bool HasStringCreate)> Specs, ImmutableArray<Diagnostic> Diagnostics)> collected =
                distinctClasses.Combine(context.CompilationProvider).Select(static (pair, cancellationToken) =>
                {
                    Compilation compilation = pair.Right;
                    ImmutableEquatableArray<LoggerClassIdentity> identities = pair.Left;

                    // Get well-known symbols
                    INamedTypeSymbol? loggerMessageAttribute = compilation.GetBestTypeByMetadataName(Parser.LoggerMessageAttribute);
                    INamedTypeSymbol? loggerSymbol = compilation.GetBestTypeByMetadataName("Microsoft.Extensions.Logging.ILogger");
                    INamedTypeSymbol? logLevelSymbol = compilation.GetBestTypeByMetadataName("Microsoft.Extensions.Logging.LogLevel");
                    INamedTypeSymbol? exceptionSymbol = compilation.GetBestTypeByMetadataName("System.Exception");
                    INamedTypeSymbol? enumerableSymbol = compilation.GetSpecialType(SpecialType.System_Collections_IEnumerable);
                    INamedTypeSymbol? stringSymbol = compilation.GetSpecialType(SpecialType.System_String);

                    ImmutableArray<(LoggerClassSpec, bool)>.Builder? specs = null;
                    ImmutableArray<Diagnostic>.Builder? diagnostics = null;

                    if (loggerMessageAttribute != null && loggerSymbol != null && logLevelSymbol != null)
                    {
                        if (exceptionSymbol == null)
                        {
                            diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
                            diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.MissingRequiredType, null, new object?[] { "System.Exception" }));
                        }
                        else if (enumerableSymbol != null && stringSymbol != null)
                        {
                            // Check if String.Create exists
                            bool hasStringCreate = stringSymbol.GetMembers("Create").OfType<IMethodSymbol>()
                                .Any(static m => m.IsStatic &&
                                          m.Parameters.Length == 2 &&
                                          m.Parameters[0].Type.Name == "IFormatProvider" &&
                                          m.Parameters[1].RefKind == RefKind.Ref);

                            var parser = new Parser(
                                loggerMessageAttribute,
                                loggerSymbol,
                                logLevelSymbol,
                                exceptionSymbol,
                                enumerableSymbol,
                                stringSymbol,
                                null, // Don't report diagnostics in transform; they're collected and reported in Execute
                                cancellationToken);

                            // Group by syntax tree so a semantic model is only created once per tree.
                            var models = new Dictionary<SyntaxTree, SemanticModel>();

                            foreach (LoggerClassIdentity identity in identities)
                            {
                                cancellationToken.ThrowIfCancellationRequested();

                                SyntaxTree? tree = null;
                                foreach (SyntaxTree candidate in compilation.SyntaxTrees)
                                {
                                    if (string.Equals(candidate.FilePath, identity.FilePath, StringComparison.Ordinal))
                                    {
                                        tree = candidate;
                                        break;
                                    }
                                }

                                if (tree == null)
                                {
                                    continue;
                                }

                                if (!models.TryGetValue(tree, out SemanticModel? semanticModel))
                                {
                                    semanticModel = compilation.GetSemanticModel(tree);
                                    models.Add(tree, semanticModel);
                                }

                                ClassDeclarationSyntax? classDeclaration = tree.GetRoot(cancellationToken).FindNode(identity.Span) as ClassDeclarationSyntax;
                                if (classDeclaration == null)
                                {
                                    continue;
                                }

                                IReadOnlyList<LoggerClass> logClasses = parser.GetLogClasses(new[] { classDeclaration }, semanticModel);

                                // Convert to immutable spec for incremental caching
                                if (logClasses.Count > 0)
                                {
                                    (specs ??= ImmutableArray.CreateBuilder<(LoggerClassSpec, bool)>()).Add((logClasses[0].ToSpec(), hasStringCreate));
                                }

                                foreach (Diagnostic diagnostic in parser.Diagnostics)
                                {
                                    (diagnostics ??= ImmutableArray.CreateBuilder<Diagnostic>()).Add(diagnostic);
                                }
                            }
                        }
                    }

                    // Deduplicate diagnostics (defensive; a single parse per class makes
                    // duplicates unlikely) while preserving first-occurrence order.
                    if (diagnostics != null)
                    {
                        var seen = new HashSet<(string Id, TextSpan Span, string? FilePath, string Message)>();
                        ImmutableArray<Diagnostic>.Builder? deduplicated = null;
                        foreach (Diagnostic diagnostic in diagnostics)
                        {
                            Location? location = diagnostic.Location;
                            if (seen.Add((diagnostic.Id, location?.SourceSpan ?? default, location?.SourceTree?.FilePath, diagnostic.GetMessage())))
                            {
                                (deduplicated ??= ImmutableArray.CreateBuilder<Diagnostic>()).Add(diagnostic);
                            }
                        }

                        diagnostics = deduplicated;
                    }

                    return (
                        specs?.ToImmutableEquatableArray() ?? ImmutableEquatableArray<(LoggerClassSpec, bool)>.Empty,
                        diagnostics?.ToImmutable() ?? ImmutableArray<Diagnostic>.Empty);
                })
#if ROSLYN4_4_OR_GREATER
                .WithTrackingName(StepNames.LoggerMessageParse)
#endif
                ;

            // Project to just the equatable source model, discarding diagnostics.
            // ImmutableEquatableArray provides deep value equality, so Roslyn's Select operator
            // compares successive model snapshots and only propagates changes downstream when the
            // model structurally differs. This ensures source generation is fully incremental.
            IncrementalValueProvider<ImmutableEquatableArray<(LoggerClassSpec LoggerClassSpec, bool HasStringCreate)>> sourceGenerationSpecs =
                collected.Select(static (t, _) => t.Specs);

            context.RegisterSourceOutput(sourceGenerationSpecs, static (spc, items) => EmitSource(items, spc));

            // Project to just the diagnostics, discarding the model. ImmutableArray<Diagnostic> does not
            // implement value equality, so Roslyn's incremental pipeline uses reference equality for these
            // values — the callback fires on every compilation change. This is by design: diagnostic
            // emission is cheap, and we need fresh SourceLocation instances that are pragma-suppressible
            // (cf. https://github.com/dotnet/runtime/issues/92509).
            IncrementalValueProvider<ImmutableArray<Diagnostic>> diagnosticResults =
                collected.Select(static (t, _) => t.Diagnostics);

            context.RegisterSourceOutput(diagnosticResults, EmitDiagnostics);
        }

        private static void EmitDiagnostics(SourceProductionContext context, ImmutableArray<Diagnostic> diagnostics)
        {
            foreach (Diagnostic diagnostic in diagnostics)
            {
                context.ReportDiagnostic(diagnostic);
            }
        }

        private static void EmitSource(ImmutableEquatableArray<(LoggerClassSpec LoggerClassSpec, bool HasStringCreate)> items, SourceProductionContext context)
        {
            if (items.Count == 0)
            {
                return;
            }

            bool hasStringCreate = false;
            var allLogClasses = new Dictionary<string, LoggerClass>(); // Deduplicate by class key

            foreach (var item in items)
            {
                hasStringCreate |= item.HasStringCreate;

                // Build unique key including parent class chain to handle nested classes
                string classKey = BuildClassKey(item.LoggerClassSpec);

                // Each attributed method in a partial class file produces the same LoggerClassSpec with all methods in that file.
                // However, different partial class files produce different LoggerClassSpecs with different methods. Merge them.
                if (!allLogClasses.TryGetValue(classKey, out LoggerClass? existingClass))
                {
                    allLogClasses[classKey] = FromSpec(item.LoggerClassSpec);
                }
                else
                {
                    var newClass = FromSpec(item.LoggerClassSpec);

                    var existingMethodKeys = new HashSet<(string Name, int EventId)>();
                    foreach (var method in existingClass.Methods)
                    {
                        existingMethodKeys.Add((method.Name, method.EventId));
                    }

                    foreach (var method in newClass.Methods)
                    {
                        if (existingMethodKeys.Add((method.Name, method.EventId)))
                        {
                            existingClass.Methods.Add(method);
                        }
                    }
                }
            }

            if (allLogClasses.Count > 0)
            {
                var e = new Emitter(hasStringCreate);
                var orderedLoggerClasses = allLogClasses
                    .OrderBy(static kvp => kvp.Key, System.StringComparer.Ordinal)
                    .Select(static kvp => kvp.Value)
                    .ToList();
                string result = e.Emit(orderedLoggerClasses, context.CancellationToken);

                context.AddSource("LoggerMessage.g.cs", SourceText.From(result, Encoding.UTF8));
            }
        }

        private static string BuildClassKey(LoggerClassSpec classSpec)
        {
            // Build key with full namespace and parent class chain to handle nested classes
            var parts = new List<string>();
            var current = classSpec;
            while (current != null)
            {
                parts.Add(current.Name);
                current = current.ParentClass;
            }
            parts.Reverse();
            return classSpec.Namespace + "." + string.Join(".", parts);
        }

        private static LoggerClass FromSpec(LoggerClassSpec spec)
        {
            var lc = new LoggerClass
            {
                Keyword = spec.Keyword,
                Namespace = spec.Namespace,
                Name = spec.Name,
                ParentClass = spec.ParentClass != null ? FromSpec(spec.ParentClass) : null
            };

            foreach (var methodSpec in spec.Methods)
            {
                var lm = new LoggerMethod
                {
                    Name = methodSpec.Name,
                    UniqueName = methodSpec.UniqueName,
                    Message = methodSpec.Message,
                    Level = methodSpec.Level,
                    EventId = methodSpec.EventId,
                    EventName = methodSpec.EventName,
                    IsExtensionMethod = methodSpec.IsExtensionMethod,
                    Modifiers = methodSpec.Modifiers,
                    LoggerField = methodSpec.LoggerField,
                    SkipEnabledCheck = methodSpec.SkipEnabledCheck
                };

                foreach (var paramSpec in methodSpec.AllParameters)
                {
                    lm.AllParameters.Add(new LoggerParameter
                    {
                        Name = paramSpec.Name,
                        Type = paramSpec.Type,
                        CodeName = paramSpec.CodeName,
                        Qualifier = paramSpec.Qualifier,
                        IsLogger = paramSpec.IsLogger,
                        IsException = paramSpec.IsException,
                        IsLogLevel = paramSpec.IsLogLevel,
                        IsEnumerable = paramSpec.IsEnumerable,
                    });
                }

                foreach (var paramSpec in methodSpec.TemplateParameters)
                {
                    lm.TemplateParameters.Add(new LoggerParameter
                    {
                        Name = paramSpec.Name,
                        Type = paramSpec.Type,
                        CodeName = paramSpec.CodeName,
                        Qualifier = paramSpec.Qualifier,
                        IsLogger = paramSpec.IsLogger,
                        IsException = paramSpec.IsException,
                        IsLogLevel = paramSpec.IsLogLevel,
                        IsEnumerable = paramSpec.IsEnumerable,
                    });
                }

                foreach (var kvp in methodSpec.TemplateMap)
                {
                    lm.TemplateMap[kvp.Key] = kvp.Value;
                }

                foreach (var template in methodSpec.TemplateList)
                {
                    lm.TemplateList.Add(template);
                }

                foreach (var typeParamSpec in methodSpec.TypeParameters)
                {
                    lm.TypeParameters.Add(new LoggerMethodTypeParameter
                    {
                        Name = typeParamSpec.Name,
                        Constraints = typeParamSpec.Constraints
                    });
                }

                lc.Methods.Add(lm);
            }

            return lc;
        }
    }

    /// <summary>
    /// A cheap, equatable identity of a class declaration containing attributed methods.
    /// Lets the pipeline deduplicate classes and parse each one exactly once per compilation.
    /// </summary>
    internal readonly struct LoggerClassIdentity : IEquatable<LoggerClassIdentity>
    {
        public string? FilePath { get; }

        public TextSpan Span { get; }

        public bool IsDefault => FilePath is null;

        private LoggerClassIdentity(string filePath, TextSpan span)
        {
            FilePath = filePath;
            Span = span;
        }

        public static LoggerClassIdentity From(ClassDeclarationSyntax classDeclaration) =>
            new(classDeclaration.SyntaxTree.FilePath, classDeclaration.Span);

        public bool Equals(LoggerClassIdentity other) =>
            Span.Equals(other.Span) && string.Equals(FilePath, other.FilePath, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is LoggerClassIdentity other && Equals(other);

        public override int GetHashCode() =>
            unchecked(((FilePath is null ? 0 : StringComparer.Ordinal.GetHashCode(FilePath)) * 397) ^ Span.GetHashCode());
    }
}
