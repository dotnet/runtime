// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ILLink.CodeFix.UnsafeContext
{
    /// <summary>
    /// Diagnostic IDs, audit markers and the unsafe-evolution compiler APIs. The fixer builds against a Roslyn that
    /// predates <c>unsafe(...)</c>, so it is reached at run time.
    /// </summary>
    internal static class UnsafeContextFacts
    {
        internal const string UnsafeOperationId = "CS9360";
        internal const string UninitializedStackallocId = "CS9361";
        internal const string UnsafeMemberOperationId = "CS9362";
        internal const string UnsafeMemberOperationCompatId = "CS9363";
        internal const string UnsafeConstructorConstraintId = "CS9376";
        // ERR_UnsafeUnassignedAddressOf (dotnet/roslyn#86017); CS9402 is now WRN_DeprecatedFeatureFlag.
        internal const string UnassignedAddressOfId = "CS9403";

        internal static readonly ImmutableArray<string> FixableDiagnosticIds =
        [
            UnsafeOperationId,
            UninitializedStackallocId,
            UnsafeMemberOperationId,
            UnsafeMemberOperationCompatId,
            UnsafeConstructorConstraintId,
            UnassignedAddressOfId,
        ];

        /// <summary>The placeholder audit comment on the line above every introduced <c>unsafe { }</c> block.</summary>
        internal const string BlockMarker = "// SAFETY: To be audited";

        /// <summary>The placeholder audit comment directly before every introduced <c>unsafe(...)</c> expression.</summary>
        internal const string ExpressionMarker = "/* SAFETY: To be audited */";

        private static readonly SyntaxKind s_unsafeExpressionKind =
            Enum.TryParse("UnsafeExpression", out SyntaxKind kind) ? kind : SyntaxKind.None;

        internal static bool IsFixableDiagnosticId(string id) => FixableDiagnosticIds.Contains(id);

        internal static bool IsUnsafeExpression(SyntaxNode node) =>
            s_unsafeExpressionKind != SyntaxKind.None && node.IsKind(s_unsafeExpressionKind);

        internal static bool HasContextBoundary(SyntaxNode node) =>
            node.DescendantNodesAndSelf().Any(static n =>
                n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or YieldStatementSyntax or UnsafeStatementSyntax);

        /// <summary>Returns the expression inside <c>unsafe(...)</c>.</summary>
        internal static ExpressionSyntax GetUnsafeExpressionOperand(SyntaxNode unsafeExpression) =>
            unsafeExpression.ChildNodes().OfType<ExpressionSyntax>().Single();

        /// <summary>
        /// Returns <c>/* SAFETY: To be audited */ unsafe(expression)</c> with the expression's outer trivia; without the
        /// marker when <paramref name="withMarker"/> is false, e.g. when the token before already carries it.
        /// </summary>
        internal static ExpressionSyntax CreateUnsafeExpression(ExpressionSyntax expression, CSharpParseOptions options, bool withMarker = true)
        {
            var template = SyntaxFactory.ParseExpression("unsafe(_)", options: options);
            var wrapper = template.ReplaceNode(GetUnsafeExpressionOperand(template), expression.WithoutTrivia());
            SyntaxTriviaList leading = expression.GetLeadingTrivia();
            return wrapper
                .WithLeadingTrivia(withMarker ? leading.AddRange([SyntaxFactory.Comment(ExpressionMarker), SyntaxFactory.Space]) : leading)
                .WithTrailingTrivia(expression.GetTrailingTrivia());
        }

        /// <summary>
        /// Whether the fixer may introduce contexts in a document: unsafe code allowed, a language version with
        /// <c>unsafe(...)</c>, and no generated code.
        /// </summary>
        /// <remarks>
        /// The legacy memory safety rules are allowed too: they report the same diagnostics for pointer operations and
        /// pointer signatures outside an unsafe context, e.g. in a file shared with an assembly that has been migrated.
        /// </remarks>
        internal static bool IsEnabled(Document document, SyntaxNode root, Compilation compilation) =>
            document is not SourceGeneratedDocument
            && compilation.Options is CSharpCompilationOptions { AllowUnsafe: true }
            && root.SyntaxTree.Options is CSharpParseOptions parseOptions
            && SupportsUnsafeExpressions(parseOptions)
            && !IsGeneratedCode(root);

        private static bool SupportsUnsafeExpressions(CSharpParseOptions options) =>
            SyntaxFactory.ParseExpression("unsafe(0)", options: options) is var expression
            && IsUnsafeExpression(expression)
            && !expression.ContainsDiagnostics;

        private static bool IsGeneratedCode(SyntaxNode root)
        {
            string fileName = Path.GetFileName(root.SyntaxTree.FilePath ?? string.Empty);
            string[] generatedSuffixes = [".designer.cs", ".generated.cs", ".g.cs", ".g.i.cs"];
            if (fileName.StartsWith("TemporaryGeneratedFile_", StringComparison.OrdinalIgnoreCase)
                || generatedSuffixes.Any(suffix => fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return root.GetLeadingTrivia().Any(static trivia =>
                (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
                && trivia.ToString().IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
