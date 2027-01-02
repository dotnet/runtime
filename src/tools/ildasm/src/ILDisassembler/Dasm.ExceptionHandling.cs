// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// The EH clauses of a method body: as nested .try/handler blocks in the code where possible, else as a list after it.
/// </summary>
internal sealed partial class Dasm
{
    private sealed class EHClause
    {
        /// <summary>The raw clause flags.</summary>
        public ExceptionRegionKind Kind;
        public uint TryOffset;
        public uint TryLength;
        public uint HandlerOffset;
        public uint HandlerLength;
        public uint ClassTokenOrFilterOffset;

        /// <summary>The clause as stored in the image (small or fat format), kept only for the /BYTES dump.</summary>
        public byte[]? Bytes;

        /// <summary>Whether the clause starts a new .try.</summary>
        public bool NewTryBlock;

        /// <summary>Whether the clause is put in the code (as nested blocks) rather than listed after it.</summary>
        public bool PutIntoCode;
    }

    /// <summary>The kinds of a clause that matter when comparing clauses.</summary>
    private const ExceptionRegionKind KindMask = ExceptionRegionKind.Filter | ExceptionRegionKind.Finally | ExceptionRegionKind.Fault;

    /// <summary>The offset that marks a clause whose handler block was closed in the code.</summary>
    private const uint ClosedClauseOffset = 0xFF000000;

    /// <summary>
    /// The indentation of a clause listed after the code that shares the try block of the clause above it: the width of
    /// ".try IL_xxxx to IL_xxxx ".
    /// </summary>
    private const string SameTryBlockIndent = "                        ";

    private List<EHClause> _ehInfo = new();

    /// <summary>
    /// Copies the clauses of <paramref name="method"/> to <see cref="_ehInfo"/> and decides how each is printed.
    /// </summary>
    /// <param name="rawExceptionHandling">Whether all the clauses are listed after the code.</param>
    /// <returns>Whether some clauses can be put in the code.</returns>
    private bool EnumEHInfo(MethodBody method, bool rawExceptionHandling)
    {
        _ehInfo = new List<EHClause>();
        if (method.EH.IsEmpty)
        {
            return false;
        }

        foreach (EHClause src in method.EH)
        {
            _ehInfo.Add(new EHClause
            {
                Kind = src.Kind,
                TryOffset = src.TryOffset,
                TryLength = src.TryLength,
                HandlerOffset = src.HandlerOffset,
                HandlerLength = src.HandlerLength,
                ClassTokenOrFilterOffset = src.ClassTokenOrFilterOffset,
                Bytes = src.Bytes,
            });
        }

        // The clauses are listed after the code when any of their blocks is outside of it.
        uint codeSize = method.CodeSize;
        bool tryInCode = !rawExceptionHandling;
        foreach (EHClause e in _ehInfo)
        {
            if (e.TryOffset >= codeSize || e.TryOffset + e.TryLength >= codeSize
                || e.HandlerOffset >= codeSize || e.HandlerOffset + e.HandlerLength > codeSize)
            {
                tryInCode = false;
            }
        }

        if (tryInCode)
        {
            // A stable sort: clauses with the same try and handler blocks keep their order.
            _ehInfo = _ehInfo
                .OrderBy(e => (int)e.TryOffset)
                .ThenBy(e => (int)e.TryLength)
                .ThenBy(e => (int)e.HandlerOffset)
                .ThenBy(e => (int)e.HandlerLength)
                .ToList();

            // A clause goes in the code when its filter or handler starts where its try block (or the previous handler
            // of the same try block) ends; the others are listed after the code.
            uint wasTryOffset = 0xFFFFFFFF;
            uint wasTryLength = 0xFFFFFFFF;
            uint lastOffset = 0xFFFFFFFF;
            int newTryBlock = 0;
            for (int i = 0; i < _ehInfo.Count; i++)
            {
                EHClause e = _ehInfo[i];
                if (e.TryOffset != wasTryOffset || e.TryLength != wasTryLength)
                {
                    e.NewTryBlock = true;
                    lastOffset = e.TryOffset + e.TryLength;
                    wasTryOffset = e.TryOffset;
                    wasTryLength = e.TryLength;
                    newTryBlock = i;
                }

                uint filterOrHandler = (e.Kind & ExceptionRegionKind.Filter) != 0 ? e.ClassTokenOrFilterOffset : e.HandlerOffset;
                if (filterOrHandler == lastOffset)
                {
                    if (i == newTryBlock || _ehInfo[newTryBlock].PutIntoCode)
                    {
                        e.PutIntoCode = true;
                    }
                    else
                    {
                        e.NewTryBlock = true;
                    }

                    lastOffset = e.HandlerOffset + e.HandlerLength;
                }
                else
                {
                    e.NewTryBlock = true;
                }
            }
        }
        else
        {
            foreach (EHClause e in _ehInfo)
            {
                e.NewTryBlock = true;
            }
        }

        return tryInCode;
    }

    private void DumpHexEHInfo(EHClause e)
    {
        StringBuilder builder = new("HEX:");
        foreach (byte b in e.Bytes!)
        {
            builder.Append($" {b:X2}");
        }

        PrintLine(COMMENT(builder.ToString(), CommentFormat.SingleLine, Indent));
    }

    /// <summary>Prints a clause listed after the code.</summary>
    private void DumpOneEHInfo(SignatureWriter sigWriter, EHClause e)
    {
        if (e.PutIntoCode)
        {
            return;
        }

        StringBuilder builder = new();
        builder.Append(e.NewTryBlock
            ? $"{Indent}{KEYWORD(".try")} {EHLabel(e.TryOffset)} {KEYWORD("to")} {EHLabel(e.TryOffset + e.TryLength)} "
            : $"{Indent}{SameTryBlockIndent}");

        if ((e.Kind & ExceptionRegionKind.Filter) != 0)
        {
            builder.Append($"{KEYWORD("filter")} {EHLabel(e.ClassTokenOrFilterOffset)} ");
        }
        else if ((e.Kind & ExceptionRegionKind.Fault) != 0)
        {
            builder.Append(KEYWORD("fault "));
        }
        else if ((e.Kind & ExceptionRegionKind.Finally) != 0 || IsNilCatchType(e))
        {
            builder.Append(KEYWORD("finally "));
        }
        else
        {
            builder.Append($"{KEYWORD("catch")} {PrettyPrintCatchType(sigWriter, e)} ");
        }

        builder.Append($"{KEYWORD("handler")} {EHLabel(e.HandlerOffset)}");
        if (e.HandlerLength != 0xFFFFFFFF)
        {
            builder.Append($" {KEYWORD("to")} {EHLabel(e.HandlerOffset + e.HandlerLength)}");
        }

        PrintLine(builder);
        if (_options.ShowBytes)
        {
            DumpHexEHInfo(e);
        }
    }

    /// <summary>Prints the clauses listed after the code.</summary>
    private void DumpEHInfo(SignatureWriter sigWriter)
    {
        if (_ehInfo.Count == 0)
        {
            return;
        }

        PrintLine(COMMENT($"Exception count {_ehInfo.Count}", CommentFormat.SingleLine, Indent));
        foreach (EHClause e in _ehInfo)
        {
            DumpOneEHInfo(sigWriter, e);
        }
    }

    /// <summary>A catch clause without a class (a nil token) is shown as finally.</summary>
    private static bool IsNilCatchType(EHClause e) => RowId((int)e.ClassTokenOrFilterOffset) == 0;

    private string PrettyPrintCatchType(SignatureWriter sigWriter, EHClause e)
    {
        int tk = (int)e.ClassTokenOrFilterOffset;
        return TryGetHandle(tk, out EntityHandle h) ? sigWriter.PrettyPrintClass(h) : ERRORMSG($" [ERROR: INVALID TOKEN 0x{tk:X8}] ");
    }

    /// <summary>Closes the handler blocks that end at <paramref name="pc"/> and opens the blocks that start there.</summary>
    private void DumpEHRegionsAt(SignatureWriter sigWriter, uint pc)
    {
        CloseHandlersAt(pc);

        for (int i = 0; i < _ehInfo.Count; i++)
        {
            EHClause e = _ehInfo[i];
            if (!e.PutIntoCode)
            {
                continue;
            }

            if (e.NewTryBlock)
            {
                if (pc == e.TryOffset + e.TryLength)
                {
                    PopIndent();
                    PrintLine($"{Indent}{UNSCOPE()}  {COMMENT("end .try", CommentFormat.SingleLine)}");
                }

                if (pc == e.TryOffset)
                {
                    PrintLine(Indent + KEYWORD(".try"));
                    PrintLine(Indent + SCOPE());
                    PushIndent();
                }
            }

            if ((e.Kind & ExceptionRegionKind.Filter) != 0 && pc == e.ClassTokenOrFilterOffset)
            {
                PrintLine(Indent + KEYWORD("filter"));
                PrintLine(Indent + SCOPE());
                PushIndent();
            }

            if (pc == e.HandlerOffset)
            {
                if ((e.Kind & ExceptionRegionKind.Filter) != 0)
                {
                    PopIndent();
                    PrintLine($"{Indent}{UNSCOPE()}  {COMMENT("end filter", CommentFormat.SingleLine)}");
                    PrintLine($"{Indent}{SCOPE()}  {COMMENT("handler", CommentFormat.SingleLine)}");
                    PushIndent();
                }
                else
                {
                    if ((e.Kind & ExceptionRegionKind.Fault) != 0)
                    {
                        PrintLine(Indent + KEYWORD("fault"));
                    }
                    else if ((e.Kind & ExceptionRegionKind.Finally) != 0 || IsNilCatchType(e))
                    {
                        PrintLine(Indent + KEYWORD("finally"));
                    }
                    else
                    {
                        PrintLine($"{Indent}{KEYWORD("catch")} {PrettyPrintCatchType(sigWriter, e)} ");
                    }

                    PrintLine(Indent + SCOPE());
                    PushIndent();
                }
            }
        }
    }

    /// <summary>Closes the handler blocks put in the code that end at <paramref name="pc"/>.</summary>
    private void CloseHandlersAt(uint pc)
    {
        foreach (EHClause e in _ehInfo)
        {
            uint theEnd = e.HandlerOffset + e.HandlerLength;
            if (e.PutIntoCode && pc == theEnd)
            {
                PopIndent();
                PrintLine($"{Indent}{UNSCOPE()}  {COMMENT("end handler", CommentFormat.SingleLine)}");
                if (_options.ShowBytes)
                {
                    DumpHexEHInfo(e);
                }

                e.TryOffset = ClosedClauseOffset;
                e.HandlerOffset = ClosedClauseOffset;
            }
        }
    }

    /// <summary>
    /// Whether the nested .try/handler form reproduces the clause table: every boundary of a clause put in the code
    /// must be an instruction start (or the end of the code), and ilasm, which adds a clause when its handler block
    /// closes, must get the clauses in their original order.
    /// </summary>
    private bool StructuredEHRoundTrips(MethodBody method)
    {
        List<(EHClause Clause, int Index)> inCode = new();
        List<EHClause> raw = new();
        for (int i = 0; i < _ehInfo.Count; i++)
        {
            EHClause e = _ehInfo[i];
            if (!e.PutIntoCode)
            {
                raw.Add(e);
                continue;
            }

            bool Boundary(uint o) => _instrStarts.Contains(o) || o == method.CodeSize;
            if (!Boundary(e.TryOffset) || !Boundary(e.TryOffset + e.TryLength) || !Boundary(e.HandlerOffset)
                || !Boundary(e.HandlerOffset + e.HandlerLength)
                || ((e.Kind & ExceptionRegionKind.Filter) != 0 && !Boundary(e.ClassTokenOrFilterOffset)))
            {
                return false;
            }

            inCode.Add((e, i));
        }

        // Handlers close in order of their end offset. Braces closing at the same offset are matched by ilasm with the
        // innermost open blocks first, whatever order the comments suggest: the block opened last closes first.
        static uint OpenOffset(EHClause e) => (e.Kind & ExceptionRegionKind.Filter) != 0 ? e.ClassTokenOrFilterOffset : e.HandlerOffset;
        inCode.Sort((a, b) =>
        {
            int c = (a.Clause.HandlerOffset + a.Clause.HandlerLength).CompareTo(b.Clause.HandlerOffset + b.Clause.HandlerLength);
            if (c != 0)
            {
                return c;
            }

            c = OpenOffset(b.Clause).CompareTo(OpenOffset(a.Clause));
            return c != 0 ? c : b.Index.CompareTo(a.Index);
        });

        List<EHClause> emitted = new(inCode.Count + raw.Count);
        foreach ((EHClause c, _) in inCode)
        {
            emitted.Add(c);
        }

        emitted.AddRange(raw);
        for (int i = 0; i < method.EH.Length; i++)
        {
            EHClause a = method.EH[i];
            EHClause b = emitted[i];
            if ((a.Kind & KindMask) != (b.Kind & KindMask) || a.TryOffset != b.TryOffset || a.TryLength != b.TryLength
                || a.HandlerOffset != b.HandlerOffset || a.HandlerLength != b.HandlerLength
                || a.ClassTokenOrFilterOffset != b.ClassTokenOrFilterOffset)
            {
                return false;
            }
        }

        return true;
    }
}
