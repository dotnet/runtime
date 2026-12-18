// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;
using ILLink.CodeFixProvider;
using ILLink.RoslynAnalyzer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ILLink.CodeFix
{
    /// <summary>
    /// Fixes <c>CS9362</c> and <c>CS9363</c> on a <c>: this(...)</c> or <c>: base(...)</c> initializer that calls a
    /// requires-unsafe constructor by marking the calling constructor <c>unsafe</c>. No unsafe block or expression can
    /// cover a constructor initializer; by design, only an <c>unsafe</c> constructor's initializer may make that call.
    /// </summary>
    [ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddUnsafeToConstructorCodeFixProvider)), Shared]
    public sealed class AddUnsafeToConstructorCodeFixProvider : Microsoft.CodeAnalysis.CodeFixes.CodeFixProvider
    {
        private static LocalizableString CodeFixTitle =>
            new LocalizableResourceString(
                nameof(Resources.AddUnsafeToConstructorCodeFixTitle),
                Resources.ResourceManager,
                typeof(Resources));

        public override ImmutableArray<string> FixableDiagnosticIds => ["CS9362", "CS9363"];

        public override FixAllProvider GetFixAllProvider() => UnsafeMigrationFixAllProvider.Instance;

        public override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            Diagnostic diagnostic = context.Diagnostics[0];

            // The diagnostic for the constructor call spans the whole initializer; its arguments get unsafe(...) instead.
            if (root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not ConstructorInitializerSyntax { Parent: ConstructorDeclarationSyntax constructor }
                || UnsafeMigrationSyntaxHelpers.HasModifier(constructor, SyntaxKind.UnsafeKeyword)
                || UnsafeMigrationSyntaxHelpers.HasSafeModifier(constructor))
            {
                return;
            }

            string title = CodeFixTitle.ToString();
            context.RegisterCodeFix(
                CodeAction.Create(
                    title,
                    cancellationToken => UnsafeModifierCodeFixHelpers.AddUnsafeModifierAsync(context.Document, constructor, cancellationToken),
                    title),
                diagnostic);
        }
    }
}
#endif
