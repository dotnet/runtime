// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ILLink.UnsafeMigration
{
    /// <summary>The migrated solution and the errors (as "[tfm] id location: message") that no fixer could fix.</summary>
    internal sealed record MigrationResult(Solution Solution, ImmutableArray<string> Unfixed);
    /// <summary>
    /// Runs the unsafe-v2 migration steps on an in-memory solution, one target framework at a time, repeating them until
    /// a round changes nothing. Fixes are applied the way <c>dotnet format analyzers</c> applies them (fix-all in
    /// solution scope, keyed by the first action registered for the first diagnostic), so the output matches the
    /// <c>dotnet format</c> based driver. <paramref name="repairOnlyFiles"/>, already migrated by the project that owns
    /// them, are only repaired, like a target framework on the legacy rules.
    /// </summary>
    internal sealed class Migrator(Solution solution, ImmutableArray<TargetProject> targets, ImmutableHashSet<string> repairOnlyFiles, TextWriter log)
    {
        /// <param name="Repairs">Whether the step also runs for target frameworks on the legacy rules.</param>
        private sealed record Step(string Name, ImmutableArray<string> Ids, bool Repairs = false);

        /// <summary>The diagnostics of every step for one version of a project's documents.</summary>
        /// <param name="Skipped">Those in code the build generates, which the migration can't edit.</param>
        private sealed record Analysis(VersionStamp Version, ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<Diagnostic> Skipped);

        // The order matters: see the workflow in https://github.com/dotnet/runtime/issues/131451.
        private static readonly ImmutableArray<Step> s_steps =
        [
            new("Remove invalid unsafe", ["CS9377", "CS0106"]),
            new("Remove undocumented unsafe", ["IL5005"]),
            new("Declare contracts", ["IL5006", "SYSLIB1064", "CS9389", "CS9392"]),
            new("Synchronize contracts", ["CS9364", "CS9365", "CS9366", "CS0764", "CS9390"]),
            new("Introduce unsafe contexts", ["CS9360", "CS9361", "CS9362", "CS9363", "CS9376", "CS9403"], Repairs: true),
            new("Document unsafe regions", ["IL5009", "IL5010"]),
        ];

        private static readonly FrozenSet<string> s_allIds = s_steps.SelectMany(s => s.Ids).ToFrozenSet();

        private static readonly FrozenSet<string> s_repairIds = s_steps.Where(s => s.Repairs).SelectMany(s => s.Ids).ToFrozenSet();

        // Each target framework is migrated until a round changes nothing; this only stops fixers that undo each other.
        // CoreLib, the largest migration so far, converges in 3 rounds.
        private const int MaxRounds = 8;

        private readonly ConcurrentDictionary<ProjectId, Task<Analysis>> _analyses = new();
        private Solution _solution = solution;

        // Every target framework references the same migration fixers.
        private FrozenDictionary<string, ImmutableArray<CodeFixProvider>> Fixers => field ??= LoadFixers(_solution.GetProject(targets[0].Id)!);

        public async Task<MigrationResult> RunAsync(CancellationToken cancellationToken)
        {
            // Analyze every target framework concurrently up front. A framework whose documents aren't changed by the
            // ones migrated before it reuses this analysis, which makes reruns and no-op frameworks nearly free.
            foreach (TargetProject target in targets)
                _ = GetOrStartAnalysisAsync(_solution.GetProject(target.Id)!, cancellationToken);

            List<string> unfixed = [];
            foreach (TargetProject target in targets)
            {
                bool changed = true;
                for (int round = 1; changed; round++)
                {
                    if (round > MaxRounds)
                        throw new MigrationException($"[{target.Framework}] the migration did not converge after {MaxRounds} rounds.");

                    changed = false;
                    foreach (Step step in s_steps.Where(s => s.Repairs || !target.RepairOnly))
                    {
                        Stopwatch stopwatch = Stopwatch.StartNew();
                        bool stepChanged = await RunStepAsync(target.Id, step, cancellationToken).ConfigureAwait(false);
                        log.WriteLine($"[{target.Framework}] round {round}: {step.Name}: {(stepChanged ? "changed" : "no change")} ({stopwatch.Elapsed.TotalSeconds:F1}s)");
                        changed |= stepChanged;
                    }
                }

                // Errors no fixer handles. Promoted warnings, like IL5005 on a pointer signature, are left alone on purpose,
                // and a repair leaves contracts alone, so it only reports the errors its steps fix.
                Analysis analysis = await GetAnalysisAsync(_solution.GetProject(target.Id)!, cancellationToken).ConfigureAwait(false);
                foreach (Diagnostic diagnostic in analysis.Diagnostics)
                {
                    if (diagnostic is { Severity: DiagnosticSeverity.Error, IsWarningAsError: false } && (!target.RepairOnly || s_repairIds.Contains(diagnostic.Id)))
                        unfixed.Add($"[{target.Framework}] {diagnostic.Id} {Describe(diagnostic)}");
                }

                foreach (Diagnostic diagnostic in analysis.Skipped)
                {
                    if (diagnostic is { Severity: DiagnosticSeverity.Error, IsWarningAsError: false } && (!target.RepairOnly || s_repairIds.Contains(diagnostic.Id)))
                        unfixed.Add($"[{target.Framework}] {diagnostic.Id} {Describe(diagnostic)} (generated by the build; fix its generator)");
                }
            }

            return new MigrationResult(_solution, [.. unfixed]);
        }

        // Like one 'dotnet format analyzers --diagnostics <ids>' run: fixes each id of the step in turn.
        private async Task<bool> RunStepAsync(ProjectId projectId, Step step, CancellationToken cancellationToken)
        {
            bool changed = false;
            foreach (string id in step.Ids)
            {
                Project project = _solution.GetProject(projectId)!;
                ImmutableArray<Diagnostic> diagnostics = [.. (await GetDiagnosticsAsync(project, cancellationToken).ConfigureAwait(false))
                    .Where(d => d.Id == id && (step.Repairs || !repairOnlyFiles.Contains(d.Location.SourceTree!.FilePath)))];
                if (diagnostics is [])
                    continue;

                if (Fixers[id] is [])
                    throw new MigrationException($"{project.Name}: no code fix for {id}, first at {Describe(diagnostics[0])}");

                // Like dotnet format, every fixer of the id gets the diagnostics computed before the first one ran.
                foreach (CodeFixProvider fixer in Fixers[id])
                {
                    if (await ApplyFixAsync(fixer, id, diagnostics, cancellationToken).ConfigureAwait(false) is { } fixedSolution)
                        changed |= await AcceptAsync(fixedSolution, cancellationToken).ConfigureAwait(false);
                }
            }
            return changed;
        }

        // Fix-all in solution scope, with the equivalence key of the first action registered for the first diagnostic.
        private async Task<Solution?> ApplyFixAsync(CodeFixProvider fixer, string id, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
        {
            string fixerName = fixer.GetType().Name;
            if (fixer.GetFixAllProvider() is not { } fixAllProvider || !fixAllProvider.GetSupportedFixAllScopes().Contains(FixAllScope.Solution))
                throw new MigrationException($"{fixerName} doesn't support fix-all in solution scope for {id}.");

            // Null when a previous fixer of the same id already changed the document.
            Diagnostic first = diagnostics[0];
            if (_solution.GetDocument(first.Location.SourceTree) is not { } document)
                return null;

            try
            {
                CodeAction? action = null;
                await fixer.RegisterCodeFixesAsync(new CodeFixContext(document, first, (a, _) => action ??= a, cancellationToken)).ConfigureAwait(false);

                FixAllContext context = new(
                    document,
                    fixer,
                    FixAllScope.Solution,
                    action?.EquivalenceKey!,
                    [id],
                    new DiagnosticProvider(document.Project.Id, diagnostics),
                    cancellationToken);

                // No fix-all action means every diagnostic is deliberately left alone (e.g. IL5005 on a pointer signature).
                if (await fixAllProvider.GetFixAsync(context).ConfigureAwait(false) is not { } fixAll)
                    return null;

                ImmutableArray<CodeActionOperation> operations = await fixAll.GetOperationsAsync(cancellationToken).ConfigureAwait(false);
                return operations.OfType<ApplyChangesOperation>().SingleOrDefault()?.ChangedSolution
                    ?? throw new MigrationException($"{fixerName} returned an unexpected operation for {id}.");
            }
            catch (Exception ex) when (ex is not (MigrationException or OperationCanceledException))
            {
                throw new MigrationException($"{fixerName} failed to fix {id}: {ex}");
            }
        }

        /// <summary>
        /// Makes <paramref name="fixedSolution"/> current and returns whether it changed any text. Each target framework has
        /// its own linked copy of a source file and fix-all only edits the one it analyzed, so the edits are copied to the
        /// other copies: the next target framework sees them as it would after a reload from disk.
        /// </summary>
        private async Task<bool> AcceptAsync(Solution fixedSolution, CancellationToken cancellationToken)
        {
            List<DocumentId> changed = await GetChangedDocumentsAsync(_solution, fixedSolution, cancellationToken).ConfigureAwait(false);
            if (changed is [])
                return false;

            Solution result = fixedSolution;
            foreach (DocumentId id in changed)
            {
                Document document = fixedSolution.GetDocument(id)!;
                SourceText text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                foreach (DocumentId linked in document.GetLinkedDocumentIds())
                    result = result.WithDocumentText(linked, text, PreservationMode.PreserveIdentity);
            }

            _solution = result;
            return true;
        }

        // The diagnostics of every step, reusing the cached analysis while the project's documents are unchanged.
        private async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            (await GetAnalysisAsync(project, cancellationToken).ConfigureAwait(false)).Diagnostics;

        private async Task<Analysis> GetAnalysisAsync(Project project, CancellationToken cancellationToken)
        {
            VersionStamp version = await project.GetDependentVersionAsync(cancellationToken).ConfigureAwait(false);
            Analysis analysis = await GetOrStartAnalysisAsync(project, cancellationToken).ConfigureAwait(false);
            if (analysis.Version != version)
            {
                _analyses.TryRemove(project.Id, out _);
                analysis = await GetOrStartAnalysisAsync(project, cancellationToken).ConfigureAwait(false);
            }
            return analysis;
        }

        private Task<Analysis> GetOrStartAnalysisAsync(Project project, CancellationToken cancellationToken) =>
            _analyses.GetOrAdd(project.Id, _ => Task.Run(async () =>
            {
                VersionStamp version = await project.GetDependentVersionAsync(cancellationToken).ConfigureAwait(false);
                (ImmutableArray<Diagnostic> diagnostics, ImmutableArray<Diagnostic> skipped) = await ComputeDiagnosticsAsync(project, cancellationToken).ConfigureAwait(false);
                return new Analysis(version, diagnostics, skipped);
            }, cancellationToken));

        // Compiler diagnostics and the analyzers that report the step ids, in one pass over the compilation, split into
        // those the migration can fix and those in code the build generates.
        private static async Task<(ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<Diagnostic> Skipped)> ComputeDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            Compilation compilation = (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))
                ?? throw new MigrationException($"{project.Name} has no compilation.");
            if (compilation.ObjectType.TypeKind == TypeKind.Error)
                throw new MigrationException($"{project.Name}: required references did not load. Build the project first.");

            // Like dotnet format, keep the suppressors: they can suppress the diagnostics of the selected analyzers.
            ImmutableArray<DiagnosticAnalyzer> analyzers = [.. project.AnalyzerReferences
                .SelectMany(r => r.GetAnalyzers(project.Language))
                .Where(a => a is DiagnosticSuppressor || a.SupportedDiagnostics.Any(d => s_allIds.Contains(d.Id)))];
            if (!analyzers.Any(a => a.SupportedDiagnostics.Any(d => d.Id.StartsWith("IL", StringComparison.Ordinal))))
                throw new MigrationException($"{project.Name}: the ILLink migration analyzers are not referenced (is the ILLink analyzer built in Debug?).");

            CompilationWithAnalyzersOptions options = new(project.AnalyzerOptions, onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
            ImmutableArray<Diagnostic> diagnostics = await compilation.WithAnalyzers(analyzers, options).GetAllDiagnosticsAsync(cancellationToken).ConfigureAwait(false);

            HashSet<SyntaxTree> migratable = await GetMigratableTreesAsync(project, cancellationToken).ConfigureAwait(false);
            ImmutableArray<Diagnostic> inSource = [.. diagnostics.Where(d => s_allIds.Contains(d.Id)
                && !d.IsSuppressed
                && d.Severity >= DiagnosticSeverity.Info
                && d.Location is { IsInSource: true })];
            return ([.. inSource.Where(d => migratable.Contains(d.Location.SourceTree!))], [.. inSource.Where(d => !migratable.Contains(d.Location.SourceTree!))]);
        }

        /// <summary>
        /// The project's own documents, without the code the build generates: source generator output, and generated
        /// files under an <c>obj</c> directory (resources, ...). Edits to those would be lost when they're regenerated.
        /// Checked-in generated files (e.g. bindings generated by an external tool) must compile like any other source.
        /// </summary>
        private static async Task<HashSet<SyntaxTree>> GetMigratableTreesAsync(Project project, CancellationToken cancellationToken)
        {
            HashSet<SyntaxTree> trees = [];
            foreach (Document document in project.Documents)
            {
                if (document.FilePath is not null
                    && await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false) is { } tree
                    && !(IsInObjDirectory(document.FilePath) && IsGeneratedCode(tree, cancellationToken)))
                    trees.Add(tree);
            }
            return trees;
        }

        private static bool IsInObjDirectory(string path) =>
            path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("obj", StringComparer.OrdinalIgnoreCase);

        // The heuristics of Roslyn's (internal) GeneratedCodeUtilities: well-known file names or an <auto-generated> header.
        private static bool IsGeneratedCode(SyntaxTree tree, CancellationToken cancellationToken)
        {
            string fileName = Path.GetFileName(tree.FilePath);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            return fileName.StartsWith("TemporaryGeneratedFile_", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".designer", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".generated", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".g", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".g.i", StringComparison.OrdinalIgnoreCase)
                || tree.GetRoot(cancellationToken).GetLeadingTrivia().Any(static trivia => trivia.ToString() is var text
                    && (text.Contains("<autogenerated", StringComparison.OrdinalIgnoreCase) || text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase)));
        }

        // Like dotnet format: the [ExportCodeFixProvider] types of the project's analyzer assemblies.
        private static FrozenDictionary<string, ImmutableArray<CodeFixProvider>> LoadFixers(Project project)
        {
            List<CodeFixProvider> fixers = [];
            foreach (AnalyzerFileReference reference in project.AnalyzerReferences.OfType<AnalyzerFileReference>())
            {
                if (!File.Exists(reference.FullPath))
                    continue;

                foreach (Type type in GetLoadableTypes(reference.GetAssembly()))
                {
                    if (type is { IsAbstract: false } && type.IsAssignableTo(typeof(CodeFixProvider))
                        && type.GetCustomAttribute<ExportCodeFixProviderAttribute>(inherit: false) is { } export
                        && export.Languages.Contains(project.Language)
                        && type.GetConstructor(Type.EmptyTypes) is not null)
                        fixers.Add((CodeFixProvider)Activator.CreateInstance(type)!);
                }
            }

            return s_allIds.ToFrozenDictionary(id => id, id => fixers.Where(f => f.FixableDiagnosticIds.Contains(id)).ToImmutableArray());

            static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
            {
                try
                {
                    return assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    return ex.Types.OfType<Type>();
                }
            }
        }

        /// <summary>
        /// The documents whose text differs between the two solutions. <c>GetChangedDocuments</c> compares text sources,
        /// not content, so a fix that rewrites a document to the same text would otherwise count as a change.
        /// </summary>
        internal static async Task<List<DocumentId>> GetChangedDocumentsAsync(Solution before, Solution after, CancellationToken cancellationToken)
        {
            List<DocumentId> changed = [];
            if (before == after)
                return changed;

            foreach (ProjectChanges projectChanges in after.GetChanges(before).GetProjectChanges())
            {
                foreach (DocumentId id in projectChanges.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true))
                {
                    SourceText oldText = await before.GetDocument(id)!.GetTextAsync(cancellationToken).ConfigureAwait(false);
                    SourceText newText = await after.GetDocument(id)!.GetTextAsync(cancellationToken).ConfigureAwait(false);
                    if (!oldText.ContentEquals(newText))
                        changed.Add(id);
                }
            }
            return changed;
        }

        private static string Describe(Diagnostic diagnostic)
        {
            FileLinePositionSpan span = diagnostic.Location.GetMappedLineSpan();
            return $"{span.Path}({span.StartLinePosition.Line + 1}): {diagnostic.GetMessage()}";
        }

        /// <summary>Serves the diagnostics computed for one project to a fix-all, like dotnet format's provider.</summary>
        private sealed class DiagnosticProvider(ProjectId projectId, ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
        {
            public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
                GetProjectDiagnosticsAsync(project, cancellationToken);

            public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
                Task.FromResult<IEnumerable<Diagnostic>>(document.Project.Id == projectId
                    ? [.. diagnostics.Where(d => d.Location.SourceTree?.FilePath == document.FilePath)]
                    : []);

            public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
                Task.FromResult<IEnumerable<Diagnostic>>(project.Id == projectId ? diagnostics : []);
        }
    }
}
