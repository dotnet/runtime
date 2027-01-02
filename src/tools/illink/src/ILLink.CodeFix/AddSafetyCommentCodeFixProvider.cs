// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ILLink.CodeFixProvider;
using ILLink.RoslynAnalyzer;
using ILLink.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;

namespace ILLink.CodeFix
{
    /// <summary>
    /// Fixes analyzer diagnostics <c>IL5009</c> and <c>IL5010</c> by inserting the <c>// SAFETY: To be audited</c>
    /// placeholder above an undocumented <c>unsafe</c> region or an unjustified <c>safe</c> member.
    /// </summary>
    /// <remarks>
    /// The stub only marks the region for review. It deliberately does not attempt to describe the reasoning,
    /// which is what the developer has to supply. It is the same placeholder the unsafe-context fixer writes, so the
    /// region is treated as unaudited by later passes.
    /// </remarks>
    [ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddSafetyCommentCodeFixProvider)), Shared]
    public sealed class AddSafetyCommentCodeFixProvider : Microsoft.CodeAnalysis.CodeFixes.CodeFixProvider
    {
        private const string SafetyComment = UnsafeContext.UnsafeContextFacts.BlockMarker;

        private static LocalizableString CodeFixTitle =>
            new LocalizableResourceString(
                nameof(Resources.AddSafetyCommentCodeFixTitle),
                Resources.ResourceManager,
                typeof(Resources));

        public override ImmutableArray<string> FixableDiagnosticIds =>
            [
                DiagnosticId.UnsafeBlockMissingSafetyComment.AsString(),
                DiagnosticId.SafeModifierMissingJustification.AsString(),
            ];

        public override FixAllProvider GetFixAllProvider() => UnsafeMigrationFixAllProvider.Instance;

        public override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            Diagnostic diagnostic = context.Diagnostics[0];
            if (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false) is not { } root)
                return;

            SyntaxToken keyword = root.FindToken(diagnostic.Location.SourceSpan.Start);
            if (GetCommentTarget(keyword) is not { } target)
                return;

            string title = CodeFixTitle.ToString();
            context.RegisterCodeFix(
                CodeAction.Create(
                    title,
                    cancellationToken => AddSafetyCommentAsync(context.Document, target, cancellationToken),
                    title),
                diagnostic);
        }

        private static async Task<Document> AddSafetyCommentAsync(
            Document document,
            SyntaxNode target,
            CancellationToken cancellationToken)
        {
            var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

            // The comment goes on its own line immediately above the target, below any existing leading trivia,
            // so that it stays adjacent to the code it describes and XML documentation keeps its place on top.
            string newLine = editor.OriginalRoot.DescendantTrivia().FirstOrDefault(static t => t.IsKind(SyntaxKind.EndOfLineTrivia)).ToFullString();
            SyntaxTriviaList leadingTrivia = target.GetLeadingTrivia();
            SyntaxTriviaList indentation = GetIndentation(leadingTrivia);
            SyntaxTriviaList updated = leadingTrivia
                .Add(SyntaxFactory.Comment(SafetyComment))
                .Add(SyntaxFactory.EndOfLine(newLine.Length > 0 ? newLine : Environment.NewLine))
                .AddRange(indentation);

            editor.ReplaceNode(target, target.WithLeadingTrivia(updated));
            return editor.GetChangedDocument();
        }

        /// <summary>
        /// Returns the whitespace that indents the target, so the inserted comment and the target line up.
        /// </summary>
        private static SyntaxTriviaList GetIndentation(SyntaxTriviaList leadingTrivia)
        {
            int start = leadingTrivia.Count;
            while (start > 0 && leadingTrivia[start - 1].IsKind(SyntaxKind.WhitespaceTrivia))
                start--;

            return SyntaxFactory.TriviaList(leadingTrivia.Skip(start));
        }

        /// <summary>
        /// Finds the node the comment should be attached to.
        /// </summary>
        /// <remarks>
        /// An <c>unsafe</c> block is its own statement, but an <c>unsafe</c> expression sits inside a larger
        /// statement, and a comment reads better above that statement than inline before the keyword. A <c>safe</c>
        /// modifier is justified above its declaration, below any XML documentation.
        /// </remarks>
        private static SyntaxNode? GetCommentTarget(SyntaxToken keyword)
        {
            if (keyword.Parent is null)
                return null;

            if (UnsafeMigrationSyntaxHelpers.SafeKeywordKind != SyntaxKind.None
                && keyword.IsKind(UnsafeMigrationSyntaxHelpers.SafeKeywordKind))
            {
                return keyword.Parent is MemberDeclarationSyntax or LocalFunctionStatementSyntax ? keyword.Parent : null;
            }

            if (!keyword.IsKind(SyntaxKind.UnsafeKeyword))
                return null;

            if (keyword.Parent.IsKind(SyntaxKind.UnsafeStatement))
                return keyword.Parent;

            return keyword.Parent.AncestorsAndSelf()
                .FirstOrDefault(static ancestor => ancestor is StatementSyntax or MemberDeclarationSyntax);
        }
    }
}
#endif
