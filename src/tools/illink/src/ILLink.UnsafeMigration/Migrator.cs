// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Concurrent;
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
    /// <summary>
    /// Runs the unsafe-v2 migration steps on an in-memory solution, one target framework at a time, repeating them until
    /// a round changes nothing. Fixes are applied the way <c>dotnet format analyzers</c> applies them (fix-all in
    /// solution scope, keyed by the first action registered for the first diagnostic), so the output matches the
    /// <c>dotnet format</c> based driver.
    /// </summary>
    internal sealed class Migrator
    {
        private sealed record Step(string Name, ImmutableArray<string> Ids);

        // The order matters: see the workflow in https://github.com/dotnet/runtime/issues/131451.
        private static readonly ImmutableArray<Step> s_steps =
        [
            new("Remove invalid unsafe", ["CS9377", "CS0106"]),
            new("Remove undocumented unsafe", ["IL5005"]),
            new("Declare contracts", ["IL5006", "SYSLIB1064", "CS9389", "CS9392"]),
            new("Synchronize contracts", ["CS9364", "CS9365", "CS9366", "CS0764", "CS9390"]),
            new("Introduce unsafe contexts", ["CS9360", "CS9361", "CS9362", "CS9363", "CS9376", "CS9402"]),
            new("Document unsafe regions", ["IL5009"]),
        ];

        private static readonly ImmutableHashSet<string> s_allIds = s_steps.SelectMany(s => s.Ids).ToImmutableHashSet();

        private readonly ImmutableArray<ProjectId> _projects;
        private readonly int _maxRounds;
        private readonly TextWriter _log;
        private readonly ConcurrentDictionary<ProjectId, Task<(VersionStamp Version, ImmutableArray<Diagnostic> Diagnostics)>> _diagnostics = new();
        private ImmutableDictionary<string, ImmutableArray<CodeFixProvider>>? _fixers;
        private Solution _solution;

        public Migrator(Solution solution, ImmutableArray<ProjectId> projects, int maxRounds, TextWriter log)
        {
            _solution = solution;
            _projects = projects;
            _maxRounds = maxRounds;
            _log = log;
        }

        public async Task<Solution> RunAsync(CancellationToken cancellationToken)
        {
            // Analyze every target framework up front, concurrently. A target framework whose documents are not changed
            // by the ones migrated before it reuses this result, which makes reruns and no-op frameworks cheap.
            foreach (ProjectId id in _projects)
                _ = StartDiagnostics(_solution.GetProject(id)!, cancellationToken);

            foreach (ProjectId id in _projects)
            {
                string framework = Program.GetTargetFramework(_solution.GetProject(id)!);
                bool converged = false;
                for (int round = 1; round <= _maxRounds && !converged; round++)
                {
                    Solution roundStart = _solution;
                    foreach (Step step in s_steps)
                    {
                        Stopwatch stopwatch = Stopwatch.StartNew();
                        Solution before = _solution;
                        await RunStepAsync(id, step, cancellationToken).ConfigureAwait(false);
                        bool changed = (await GetChangedDocumentsAsync(before, _solution, cancellationToken).ConfigureAwait(false)).Count > 0;
                        _log.WriteLine($"[{framework}] round {round}: {step.Name}: {(changed ? "changed" : "no change")} ({stopwatch.Elapsed.TotalSeconds:F1}s)");
                    }
                    converged = (await GetChangedDocumentsAsync(roundStart, _solution, cancellationToken).ConfigureAwait(false)).Count == 0;
                }

                if (!converged)
                    throw new MigrationException($"[{framework}] the migration did not converge after {_maxRounds} rounds.");
            }

            return _solution;
        }

        private async Task RunStepAsync(ProjectId projectId, Step step, CancellationToken cancellationToken)
        {
            foreach (string id in step.Ids)
            {
                Project project = _solution.GetProject(projectId)!;
                ImmutableArray<Diagnostic> diagnostics = (await GetDiagnosticsAsync(project, cancellationToken).ConfigureAwait(false))
                    .Where(d => d.Id == id)
                    .ToImmutableArray();
                if (diagnostics.IsEmpty)
                    continue;

                ImmutableDictionary<string, ImmutableArray<CodeFixProvider>> fixers = GetFixers(project);
                if (!fixers.TryGetValue(id, out ImmutableArray<CodeFixProvider> fixersForId) || fixersForId.IsEmpty)
                    throw new MigrationException($"{project.Name}: no code fix for {id}, first at {Describe(diagnostics[0])}");

                // Like dotnet format, every fixer for the id gets the diagnostics computed before the first one ran.
                foreach (CodeFixProvider fixer in fixersForId)
                {
                    Solution? changed = await ApplyFixAsync(fixer, id, project, diagnostics, cancellationToken).ConfigureAwait(false);
                    if (changed is not null)
                        _solution = await SyncLinkedDocumentsAsync(_solution, changed, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private async Task<Solution?> ApplyFixAsync(CodeFixProvider fixer, string id, Project project, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
        {
            string fixerName = fixer.GetType().Name;
            FixAllProvider? fixAllProvider = fixer.GetFixAllProvider();
            if (fixAllProvider?.GetSupportedFixAllScopes().Contains(FixAllScope.Solution) != true)
                throw new MigrationException($"{fixerName} doesn't support fix-all in solution scope for {id}.");

            Diagnostic first = diagnostics.First(d => d.Location.SourceTree is not null);
            Document document = project.GetDocument(first.Location.SourceTree)!;
            try
            {
                CodeAction? action = null;
                await fixer.RegisterCodeFixesAsync(new CodeFixContext(document, first, (a, _) => action ??= a, cancellationToken)).ConfigureAwait(false);

                var context = new FixAllContext(
                    document,
                    fixer,
                    FixAllScope.Solution,
                    action?.EquivalenceKey!,
                    [id],
                    new DiagnosticProvider(project.Id, diagnostics),
                    cancellationToken);

                // No fix-all action means every remaining diagnostic is deliberately left alone (e.g. IL5005 on a pointer signature).
                if (await fixAllProvider.GetFixAsync(context).ConfigureAwait(false) is not { } fixAll)
                    return null;

                ImmutableArray<CodeActionOperation> operations = await fixAll.GetOperationsAsync(cancellationToken).ConfigureAwait(false);
                return operations.OfType<ApplyChangesOperation>().SingleOrDefault()?.ChangedSolution
                    ?? throw new MigrationException($"{fixerName} returned an unexpected operation for {id}.");
            }
            catch (Exception ex) when (ex is not MigrationException and not OperationCanceledException)
            {
                throw new MigrationException($"{fixerName} failed to fix {id}: {ex}");
            }
        }

        // The cached result is reused as long as none of the project's documents changed since it was computed.
        private async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            VersionStamp version = await project.GetDependentVersionAsync(cancellationToken).ConfigureAwait(false);
            (VersionStamp cachedVersion, ImmutableArray<Diagnostic> diagnostics) = await StartDiagnostics(project, cancellationToken).ConfigureAwait(false);
            if (cachedVersion == version)
                return diagnostics;

            _diagnostics.TryRemove(project.Id, out _);
            return (await StartDiagnostics(project, cancellationToken).ConfigureAwait(false)).Diagnostics;
        }

        private Task<(VersionStamp Version, ImmutableArray<Diagnostic> Diagnostics)> StartDiagnostics(Project project, CancellationToken cancellationToken) =>
            _diagnostics.GetOrAdd(project.Id, _ => Task.Run(async () =>
            {
                VersionStamp version = await project.GetDependentVersionAsync(cancellationToken).ConfigureAwait(false);
                return (version, await ComputeDiagnosticsAsync(project, cancellationToken).ConfigureAwait(false));
            }, cancellationToken));

        /// <summary>
        /// Computes the diagnostics of every step at once (compiler diagnostics and the analyzers that report them).
        /// Steps that don't change anything reuse the result instead of analyzing the project again.
        /// </summary>
        private static async Task<ImmutableArray<Diagnostic>> ComputeDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            Compilation compilation = (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))
                ?? throw new MigrationException($"{project.Name} has no compilation.");
            if (compilation.ObjectType.TypeKind == TypeKind.Error)
                throw new MigrationException($"{project.Name}: required references did not load. Build the project first.");

            ImmutableArray<DiagnosticAnalyzer> analyzers = project.AnalyzerReferences
                .SelectMany(r => r.GetAnalyzers(project.Language))
                .Where(a => a is DiagnosticSuppressor || a.SupportedDiagnostics.Any(d => s_allIds.Contains(d.Id)))
                .ToImmutableArray();
            if (!analyzers.Any(a => a.SupportedDiagnostics.Any(d => d.Id.StartsWith("IL", StringComparison.Ordinal))))
                throw new MigrationException($"{project.Name}: the ILLink migration analyzers are not referenced (is the ILLink analyzer built in Debug?).");

            var options = new CompilationWithAnalyzersOptions(project.AnalyzerOptions, onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
            ImmutableArray<Diagnostic> diagnostics = await compilation.WithAnalyzers(analyzers, options).GetAllDiagnosticsAsync(cancellationToken).ConfigureAwait(false);

            HashSet<SyntaxTree> migratable = await GetMigratableTreesAsync(project, cancellationToken).ConfigureAwait(false);
            return diagnostics
                .Where(d => s_allIds.Contains(d.Id)
                    && !d.IsSuppressed
                    && d.Severity >= DiagnosticSeverity.Info
                    && d.Location.IsInSource
                    && d.Location.SourceTree is { } tree
                    && migratable.Contains(tree))
                .ToImmutableArray();
        }

        // Like dotnet format, generated code is not migrated.
        private static async Task<HashSet<SyntaxTree>> GetMigratableTreesAsync(Project project, CancellationToken cancellationToken)
        {
            var trees = new HashSet<SyntaxTree>();
            foreach (Document document in project.Documents)
            {
                if (document.FilePath is null || await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false) is not { } tree)
                    continue;
                if (!IsGeneratedCode(tree, cancellationToken))
                    trees.Add(tree);
            }
            return trees;
        }

        private static bool IsGeneratedCode(SyntaxTree tree, CancellationToken cancellationToken)
        {
            string name = Path.GetFileName(tree.FilePath);
            if (name.StartsWith("TemporaryGeneratedFile_", StringComparison.OrdinalIgnoreCase))
                return true;

            string stem = Path.GetFileNameWithoutExtension(name);
            if (stem.EndsWith(".designer", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".generated", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".g", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith(".g.i", StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (SyntaxTrivia trivia in tree.GetRoot(cancellationToken).GetLeadingTrivia())
            {
                string text = trivia.ToString();
                if (text.Contains("<autogenerated", StringComparison.OrdinalIgnoreCase) || text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private ImmutableDictionary<string, ImmutableArray<CodeFixProvider>> GetFixers(Project project)
        {
            if (_fixers is not null)
                return _fixers;

            var fixers = new List<CodeFixProvider>();
            foreach (AnalyzerReference reference in project.AnalyzerReferences)
            {
                if (reference is not AnalyzerFileReference fileReference || !File.Exists(fileReference.FullPath))
                    continue;

                Type[] types;
                try
                {
                    types = fileReference.GetAssembly().GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.OfType<Type>().ToArray();
                }

                foreach (Type type in types)
                {
                    if (!type.IsAbstract && typeof(CodeFixProvider).IsAssignableFrom(type)
                        && type.GetCustomAttribute<ExportCodeFixProviderAttribute>(inherit: false) is { } export
                        && export.Languages.Contains(project.Language)
                        && Activator.CreateInstance(type) is CodeFixProvider fixer)
                        fixers.Add(fixer);
                }
            }

            return _fixers = s_allIds.ToImmutableDictionary(
                id => id,
                id => fixers.Where(f => f.FixableDiagnosticIds.Contains(id)).ToImmutableArray());
        }

        /// <summary>
        /// Every target framework has its own copy of a shared source file. Propagates each edit to the other copies, so
        /// the next target framework sees it, as it would after a reload from disk.
        /// </summary>
        private static async Task<Solution> SyncLinkedDocumentsAsync(Solution before, Solution after, CancellationToken cancellationToken)
        {
            Solution result = after;
            foreach (DocumentId id in await GetChangedDocumentsAsync(before, after, cancellationToken).ConfigureAwait(false))
            {
                Document document = after.GetDocument(id)!;
                if (document.FilePath is null)
                    continue;

                SourceText text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                foreach (DocumentId linked in after.GetDocumentIdsWithFilePath(document.FilePath))
                {
                    if (linked != id)
                        result = result.WithDocumentText(linked, text, PreservationMode.PreserveIdentity);
                }
            }
            return result;
        }

        internal static async Task<List<DocumentId>> GetChangedDocumentsAsync(Solution before, Solution after, CancellationToken cancellationToken)
        {
            var changed = new List<DocumentId>();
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

        private sealed class DiagnosticProvider(ProjectId projectId, ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
        {
            public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
                GetProjectDiagnosticsAsync(project, cancellationToken);

            public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
                Task.FromResult<IEnumerable<Diagnostic>>(document.Project.Id == projectId
                    ? diagnostics.Where(d => d.Location.SourceTree?.FilePath == document.FilePath).ToImmutableArray()
                    : ImmutableArray<Diagnostic>.Empty);

            public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
                Task.FromResult<IEnumerable<Diagnostic>>(project.Id == projectId ? diagnostics : ImmutableArray<Diagnostic>.Empty);
        }
    }
}
