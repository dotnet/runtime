// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Antlr4.Runtime;
using Antlr4.Runtime.Atn;

namespace Microsoft.DotNet.ILAssembler;
public sealed class DocumentCompiler
{
    public (ImmutableArray<Diagnostic>, CompilationResult?) Compile(SourceText document, Func<string, SourceText> includedDocumentLoader, Func<string, byte[]?> resourceLocator, Options options)
    {
        return Compile([document], includedDocumentLoader, resourceLocator, options);
    }

    public (ImmutableArray<Diagnostic>, CompilationResult?) Compile(ImmutableArray<SourceText> documents, Func<string, SourceText> includedDocumentLoader, Func<string, byte[]?> resourceLocator, Options options)
    {
        // ANTLR's SLL mode is much faster than the default LL mode, for example for the custom attributes of parameters.
        // It either gives the same result or reports a syntax error. A few constructs need LL, like function pointers
        // as return types. So use LL only if there are syntax errors.
        return Compile(documents, includedDocumentLoader, resourceLocator, options, PredictionMode.SLL)
            ?? Compile(documents, includedDocumentLoader, resourceLocator, options, PredictionMode.LL)!.Value;
    }

    // Returns null if there are syntax errors in SLL mode.
    private static (ImmutableArray<Diagnostic>, CompilationResult?)? Compile(ImmutableArray<SourceText> documents, Func<string, SourceText> includedDocumentLoader, Func<string, byte[]?> resourceLocator, Options options, PredictionMode predictionMode)
    {
        Dictionary<string, SourceText> loadedDocuments = new();
        ImmutableArray<Diagnostic>.Builder diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();

        GrammarActions? actions = null;
        IReadOnlyDictionary<string, string?>? definedVariables = null;

        foreach (var document in documents)
        {
            loadedDocuments[document.Path] = document;

            StringCharStream inputSource = new(document.Text, document.Path);
            CILLexer lexer = new(inputSource);
            PreprocessedTokenSource preprocessor = new(lexer, path =>
            {
                SourceText includedDocument = includedDocumentLoader(path);
                StringCharStream includedSource = new(includedDocument.Text, includedDocument.Path);
                loadedDocuments[includedDocument.Path] = includedDocument;
                return new CILLexer(includedSource);
            }, text => new CILLexer(new StringCharStream(text)), definedVariables);

            preprocessor.OnPreprocessorSyntaxError += (source, start, length, msg) =>
            {
                if (loadedDocuments.TryGetValue(source, out var sourceText))
                {
                    diagnostics.Add(new Diagnostic("Preprocessor", DiagnosticSeverity.Error, msg, new Location(new(start, length), sourceText)));
                }
                else
                {
                    diagnostics.Add(new Diagnostic("Preprocessor", DiagnosticSeverity.Error, msg, new Location(new(start, length), new SourceText("", source))));
                }
            };

            actions ??= new GrammarActions(loadedDocuments, options, resourceLocator);
            actions.BeginDocument(document.Path);

            CILParser parser = new(new UnbufferedTokenStream(preprocessor))
            {
                Actions = actions,
                BuildParseTree = false
            };
            parser.Interpreter.PredictionMode = predictionMode;
            parser.RemoveErrorListeners();
            ImmutableArray<Diagnostic>.Builder parserDiagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
            parser.AddErrorListener(new ParserErrorListener(parserDiagnostics, loadedDocuments, actions.RecordSyntaxError));
            _ = parser.document();

            if (predictionMode == PredictionMode.SLL && parser.NumberOfSyntaxErrors > 0)
            {
                return null;
            }

            // Add parser diagnostics to the main list
            diagnostics.AddRange(parserDiagnostics);

            // Transfer defined constants to the next document
            definedVariables = preprocessor.DefinedVariables;
        }

        if (actions is null)
        {
            return (diagnostics.ToImmutable(), null);
        }

        var image = actions.BuildImage();

        bool anyErrors = diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        anyErrors |= image.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        diagnostics.AddRange(image.Diagnostics);

        // In error-tolerant mode, return image even with errors
        bool returnImage = !anyErrors || options.ErrorTolerant;
        return (diagnostics.ToImmutable(), returnImage ? image.Image : null);
    }
}

internal sealed class ParserErrorListener : Antlr4.Runtime.IAntlrErrorListener<IToken>
{
    private readonly ImmutableArray<Diagnostic>.Builder _diagnostics;
    private readonly Dictionary<string, SourceText> _loadedDocuments;
    private readonly Action _recordSyntaxError;

    public ParserErrorListener(
        ImmutableArray<Diagnostic>.Builder diagnostics,
        Dictionary<string, SourceText> loadedDocuments,
        Action recordSyntaxError)
    {
        _diagnostics = diagnostics;
        _loadedDocuments = loadedDocuments;
        _recordSyntaxError = recordSyntaxError;
    }

    public void SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol, int line, int charPositionInLine, string msg, RecognitionException e)
    {
        _recordSyntaxError();
        string sourceName =
            offendingSymbol?.TokenSource?.InputStream?.SourceName ??
            offendingSymbol?.TokenSource?.SourceName ??
            string.Empty;
        SourceSpan span = Location.GetSourceSpan(offendingSymbol);
        if (_loadedDocuments.TryGetValue(sourceName, out var sourceText))
        {
            _diagnostics.Add(new Diagnostic(DiagnosticIds.Parser, DiagnosticSeverity.Error, $"line {line}:{charPositionInLine} {msg}", new Location(span, sourceText)));
        }
        else
        {
            _diagnostics.Add(new Diagnostic(DiagnosticIds.Parser, DiagnosticSeverity.Error, $"line {line}:{charPositionInLine} {msg}", new Location(span, new SourceText("", sourceName))));
        }
    }
}
