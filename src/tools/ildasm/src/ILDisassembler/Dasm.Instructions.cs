// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Text;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Method body disassembly: the locals and the instructions.
/// </summary>
internal sealed partial class Dasm
{
    private void DumpLocals(SignatureWriter sigWriter, MethodBody method)
    {
        StandaloneSignatureHandle h = method.LocalSignature;
        if (h.IsNil)
        {
            return;
        }

        if (!IsValid(h))
        {
            PrintLine(ERRORMSG($"{Indent}// ERROR: invalid local signature token 0x{Token(h):X8}"));
            return;
        }

        byte[] sig = Blob(_md.GetStandaloneSignature(h).Signature);
        StringBuilder builder = new();
        builder.Append($"{Indent}{KEYWORD(".locals ")}");
        if (_options.ShowTokens)
        {
            builder.Append(TokenComment(Token(h)));
        }

        if (method.InitLocals)
        {
            builder.Append(KEYWORD("init "));
        }

        int dwL = builder.Length;
        string tail = sigWriter.PrettyPrintSig(sig, null, builder.ToString(), new SigLabel { Prefix = "V", StartIndex = 0 });
        if (tail.Length < dwL + 3)
        {
            return;
        }

        // One local per line: the line is split after each comma that separates two locals, that is, a comma outside
        // of brackets (array bounds), generic arguments and quoted names; the continuation lines are aligned after
        // ".locals (".
        int indent = Indent.Length + 9;
        string ltn = LTN();
        string gtn = GTN();
        int pComma = tail.IndexOf(',');
        while (pComma >= 0)
        {
            int brackets = 0;
            int inQuotes = 0;
            int genericArguments = 0;
            for (int pch = 0; pch < pComma; pch++)
            {
                char c = tail[pch];
                if (c == '\'')
                {
                    inQuotes = 1 - inQuotes;
                }
                else if (inQuotes == 0)
                {
                    if (c == '[')
                    {
                        brackets++;
                    }
                    else if (c == ']')
                    {
                        brackets--;
                    }
                    else if (string.CompareOrdinal(tail, pch, ltn, 0, ltn.Length) == 0)
                    {
                        genericArguments++;
                    }
                    else if (string.CompareOrdinal(tail, pch, gtn, 0, gtn.Length) == 0)
                    {
                        genericArguments--;
                    }
                }
            }

            pComma++;
            if (brackets == 0 && genericArguments == 0 && inQuotes == 0)
            {
                PrintLine(tail.Substring(0, pComma));
                tail = new string(' ', indent) + tail.Substring(pComma);
                pComma = tail.IndexOf(',');
            }
            else
            {
                pComma = tail.IndexOf(',', pComma);
            }
        }

        PrintLine(tail);
    }

    private bool _thisIsInstanceMethod;

    /// <summary>Offsets where instructions start: branch and EH targets elsewhere have no IL_xxxx label and print as raw offsets.</summary>
    private HashSet<uint> _instrStarts = new();
    private uint _codeSize;

    /// <summary>
    /// The index of an undefined opcode in <see cref="OpcodeTable.Opcodes"/>, which is indexed by the opcode byte, or 256 +
    /// the second byte of a 0xFE-prefixed opcode.
    /// </summary>
    private static int UndefinedOpcode => OpcodeTable.Opcodes.Length;

    /// <summary>The index of the first two-byte opcode (0xFE 0x00) in <see cref="OpcodeTable.Opcodes"/>.</summary>
    private const int TwoByteOpcodeIndex = 0x100;

    // The first bytes of the multi-byte opcodes (CEE_PREFIX7 to CEE_PREFIX1 and CEE_PREFIXREF in opcode.def). Only the
    // two-byte opcodes starting with Prefix1 are defined; those of the other (reserved) prefixes are three bytes long.
    private const byte Prefix7 = 0xF8;
    private const byte Prefix1 = 0xFE;
    private const byte PrefixRef = 0xFF;

    private static ILOpCode ToILOpCode(int instr)
        => (ILOpCode)(instr < TwoByteOpcodeIndex ? instr : (Prefix1 << 8) | (instr - TwoByteOpcodeIndex));

    /// <summary>
    /// The 'no.' prefix (0xFE 0x19), which neither opcode.def nor ILOpCode define, and which ilasm accepts as an
    /// instruction with a byte operand.
    /// </summary>
    private const ILOpCode NoPrefix = (ILOpCode)0xFE19;

    private static OpcodeInfo GetOpcodeInfo(int instr)
        => ToILOpCode(instr) == NoPrefix ? new OpcodeInfo("no.", OperandType.ShortInlineI) : OpcodeTable.Opcodes[instr];

    private static bool IsUndefinedOpcode(int instr)
        => instr == UndefinedOpcode || (ToILOpCode(instr) != NoPrefix && OpcodeTable.Opcodes[instr].Name is "unused" or "illegal" or "endmac" or "codelabel");

    private static HashSet<uint> ComputeInstructionStarts(ReadOnlySpan<byte> code, uint codeSize)
    {
        HashSet<uint> starts = new();
        uint pc = 0;
        while (pc < codeSize && pc < code.Length)
        {
            int instr = DecodeOpcode(code, (int)pc, out int len);
            starts.Add(pc);
            if (IsUndefinedOpcode(instr))
            {
                pc += instr == UndefinedOpcode && len == 3 ? 1u : (uint)len;
                continue;
            }

            pc += (uint)len;
            switch (GetOpcodeInfo(instr).Type)
            {
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineBrTarget:
                    pc += sizeof(byte);
                    break;
                case OperandType.InlineVar:
                    pc += sizeof(ushort);
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    pc += sizeof(ulong);
                    break;
                case OperandType.InlineSwitch:
                    pc += pc + 4 <= code.Length ? 4 + 4 * ReadUInt32(code, (int)pc) : 4;
                    break;
                case OperandType.InlineNone:
                    break;
                default:
                    pc += sizeof(uint);
                    break;
            }
        }

        return starts;
    }

    /// <summary>
    /// The label of an EH boundary: IL_xxxx at an instruction start or at the end of the code (which gets a label before
    /// the raw clauses), else the plain offset, which ilasm accepts too.
    /// </summary>
    private string EHLabel(uint offset)
        => _instrStarts.Contains(offset) || offset == _codeSize ? $"IL_{offset:x4}" : offset.ToString(InvariantCulture);

    private static int DecodeOpcode(ReadOnlySpan<byte> code, int pc, out int len)
    {
        len = 1;
        int op = code[pc];
        switch (op)
        {
            case Prefix1:
                op = (pc + 1 < code.Length ? code[pc + 1] : 0) + TwoByteOpcodeIndex;
                if (op >= UndefinedOpcode)
                {
                    op = UndefinedOpcode;
                }

                len = 2;
                break;
            case >= Prefix7 and <= PrefixRef:
                len = 3;
                return UndefinedOpcode;
        }

        return op;
    }

    /// <summary>
    /// Appends the bytes of an operand for /BYTES: the little-endian value, most significant byte first.
    /// </summary>
    private static void AppendOperandBytes(StringBuilder builder, ReadOnlySpan<byte> operand)
    {
        for (int i = operand.Length - 1; i >= 0; i--)
        {
            builder.Append($"{operand[i]:X2}");
        }
    }

    /// <summary>Appends bytes in memory order, separated by spaces.</summary>
    private static void AppendByteList(StringBuilder builder, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            builder.Append(i == 0 ? $"{bytes[i]:X2}" : $" {bytes[i]:X2}");
        }
    }

    private bool Disassemble(SignatureWriter sigWriter, MethodBody method, MethodDefinitionHandle methodHandle, ReadOnlySpan<ParamDescriptor> argNames)
    {
        ReadOnlySpan<byte> code = method.Code.AsSpan();
        PrintLine($"{Indent}// Code size       {method.CodeSize} (0x{method.CodeSize:x})");
        if (method.CodeSize == 0)
        {
            return true;
        }

        PrintLine($"{Indent}{KEYWORD(".maxstack")}  {method.MaxStack}");

        DumpLocals(sigWriter, method);

        bool fNeedNewLine = false;
        uint pc = 0;
        _codeSize = method.CodeSize;
        _instrStarts = ComputeInstructionStarts(code, method.CodeSize);
        bool fTryInCode = EnumEHInfo(method, _options.RawExceptionHandling);
        if (fTryInCode && !StructuredEHRoundTrips(method))
        {
            // The nested form would not reassemble to the same clauses (dotnet/runtime#4873): list them raw instead.
            fTryInCode = EnumEHInfo(method, rawExceptionHandling: true);
        }

        uint codeSize = method.CodeSize;
        List<SequencePoint>? sequencePoints = GetSequencePoints(methodHandle);
        int spIndex = 0;

        while (pc < codeSize)
        {
            if (pc >= code.Length)
            {
                // The body claims more code than the image holds.
                throw new IndexOutOfRangeException();
            }

            int instr = DecodeOpcode(code, (int)pc, out int len);
            if (IsUndefinedOpcode(instr))
            {
                // Undefined opcodes have no unambiguous mnemonic: emit their bytes so that the IL reassembles
                // exactly.
                if (instr == UndefinedOpcode && len == 3)
                {
                    // A reserved prefix byte: only that byte is undefined.
                    len = 1;
                }

                if (fNeedNewLine)
                {
                    fNeedNewLine = false;
                    PrintLine("");
                }

                if (fTryInCode)
                {
                    DumpEHRegionsAt(sigWriter, pc);
                }

                StringBuilder raw = new();
                raw.Append($"{Indent}IL_{pc:x4}:  ");
                for (int i = 0; i < len && pc + i < code.Length; i++)
                {
                    raw.Append($"{(i == 0 ? "" : " ")}{KEYWORD(".emitbyte")} 0x{code[(int)pc + i]:x2}");
                }

                PrintLine(raw);
                pc += (uint)len;
                continue;
            }

            if (fNeedNewLine)
            {
                fNeedNewLine = false;
                PrintLine("");
            }

            // Sequence points that are not at an instruction start are skipped rather than stalling the rest.
            while (sequencePoints is not null && spIndex < sequencePoints.Count && sequencePoints[spIndex].Offset <= pc)
            {
                if (sequencePoints[spIndex].Offset == pc)
                {
                    DumpSourceLine(sequencePoints[spIndex]);
                }

                spIndex++;
            }

            if (fTryInCode)
            {
                DumpEHRegionsAt(sigWriter, pc);
            }

            StringBuilder builder = new();
            builder.Append($"{Indent}IL_{pc:x4}:  ");
            if (_options.ShowBytes)
            {
                // The opcode bytes, padded to two bytes; the operand bytes follow before Pad().
                builder.Append($"{CommentPrefix}/* ");
                foreach (byte b in code.Slice((int)pc, len))
                {
                    builder.Append($"{b:X2}");
                }

                builder.Append(' ', 2 * Math.Max(0, 2 - len));
                builder.Append(" | ");
            }

            pc += (uint)len;
            len = 0;

            OpcodeInfo info = GetOpcodeInfo(instr);
            string name = KEYWORD(info.Name);

            // Ends the /BYTES comment, aligning the instructions whatever the length of their operand bytes.
            void Pad()
            {
                if (len < 16)
                {
                    builder.Append(' ', 16 - len);
                }

                builder.Append($" */{CommentPostfix} ");
            }

            // Appends the bytes of an operand for /BYTES, then a space, and ends the comment.
            void AppendOperand(ReadOnlySpan<byte> operand, int width)
            {
                AppendOperandBytes(builder, operand);
                builder.Append(' ');
                len += width;
                Pad();
            }

            switch (info.Type)
            {
                case OperandType.InlineNone:
                    if (_options.ShowBytes)
                    {
                        Pad();
                    }

                    builder.Append(name);
                    if (ToILOpCode(instr) is ILOpCode.Ret or ILOpCode.Throw)
                    {
                        fNeedNewLine = true;
                    }

                    break;

                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                {
                    byte ch = code[(int)pc];
                    int sh = info.Type == OperandType.ShortInlineVar ? ch : (sbyte)ch;
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(byte)), 3);
                    }

                    switch (ToILOpCode(instr))
                    {
                        case ILOpCode.Ldarg_s:
                        case ILOpCode.Ldarga_s:
                        case ILOpCode.Starg_s:
                            AppendArg(builder, name, ch, argNames);
                            break;
                        case ILOpCode.Ldloc_s:
                        case ILOpCode.Ldloca_s:
                        case ILOpCode.Stloc_s:
                            builder.Append($"{Pad10(name)} V_{ch}");
                            break;
                        default:
                            builder.Append(InvariantCulture, $"{Pad10(name)} {sh}");
                            break;
                    }

                    pc += sizeof(byte);
                    break;
                }

                case OperandType.InlineVar:
                {
                    ushort v = ReadUInt16(code, (int)pc);
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(ushort)), 5);
                    }

                    switch (ToILOpCode(instr))
                    {
                        case ILOpCode.Ldarga:
                        case ILOpCode.Ldarg:
                        case ILOpCode.Starg:
                            AppendArg(builder, name, v, argNames);
                            break;
                        case ILOpCode.Ldloca:
                        case ILOpCode.Ldloc:
                        case ILOpCode.Stloc:
                            builder.Append($"{Pad10(name)} V_{v}");
                            break;
                        default:
                            builder.Append($"{Pad10(name)} {v}");
                            break;
                    }

                    pc += sizeof(ushort);
                    break;
                }

                case OperandType.InlineI:
                case OperandType.InlineRVA:
                {
                    uint v = ReadUInt32(code, (int)pc);
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(uint)), 9);
                    }

                    builder.Append($"{Pad10(name)} 0x{v:x}");
                    pc += sizeof(uint);
                    break;
                }

                case OperandType.InlineI8:
                {
                    ulong v = ReadUInt64(code, (int)pc);
                    if (_options.ShowBytes)
                    {
                        AppendOperandBytes(builder, code.Slice((int)pc, sizeof(ulong)));
                        len += 16;
                        Pad();
                    }

                    builder.Append($"{Pad10(name)} 0x{v:x}");
                    pc += sizeof(ulong);
                    break;
                }

                case OperandType.ShortInlineR:
                {
                    ReadOnlySpan<byte> operand = code.Slice((int)pc, sizeof(float));
                    int v = (int)ReadUInt32(operand, 0);
                    float f = BitConverter.Int32BitsToSingle(v);
                    if (_options.ShowBytes)
                    {
                        AppendOperand(operand, 9);
                    }

                    // The value is printed when it reads back to the same bits, else its bytes are.
                    string szf = f == 0.0f ? (float.IsNegative(f) ? "-0.0" : "0.0") : f.ToString("g8", InvariantCulture);
                    builder.Append($"{Pad10(name)} ");
                    if (float.IsFinite(f) && BitConverter.SingleToInt32Bits(float.Parse(szf, InvariantCulture)) == v)
                    {
                        builder.Append(szf);
                    }
                    else
                    {
                        builder.Append('(');
                        AppendByteList(builder, operand);
                        builder.Append(')');
                    }

                    pc += sizeof(float);
                    break;
                }

                case OperandType.InlineR:
                {
                    ReadOnlySpan<byte> operand = code.Slice((int)pc, sizeof(double));
                    long v = (long)ReadUInt64(operand, 0);
                    double d = BitConverter.Int64BitsToDouble(v);
                    if (_options.ShowBytes)
                    {
                        AppendOperandBytes(builder, operand);
                        len += 16;
                        Pad();
                    }

                    // The value is printed when it reads back to the same bits, else its bytes are.
                    string szf = d == 0.0 ? (double.IsNegative(d) ? "-0.0" : "0.0") : d.ToString("g17", InvariantCulture);
                    builder.Append($"{Pad10(name)} ");
                    if (double.IsFinite(d) && BitConverter.DoubleToInt64Bits(double.Parse(szf, InvariantCulture)) == v)
                    {
                        builder.Append(szf);
                    }
                    else
                    {
                        builder.Append('(');
                        AppendByteList(builder, operand);
                        builder.Append(')');
                    }

                    pc += sizeof(double);
                    break;
                }

                case OperandType.ShortInlineBrTarget:
                {
                    sbyte offset = (sbyte)code[(int)pc];
                    long dest = pc + 1 + offset;
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(sbyte)), 3);
                    }

                    pc += sizeof(sbyte);
                    AppendBranchTarget(builder, name, dest, offset);
                    fNeedNewLine = true;
                    break;
                }

                case OperandType.InlineBrTarget:
                {
                    int offset = (int)ReadUInt32(code, (int)pc);
                    long dest = pc + 4 + offset;
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(int)), 9);
                    }

                    pc += sizeof(int);
                    AppendBranchTarget(builder, name, dest, offset);
                    fNeedNewLine = true;
                    break;
                }

                case OperandType.InlineSwitch:
                {
                    uint cases = ReadUInt32(code, (int)pc);
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(uint)), 9);
                    }

                    builder.Append($"{Pad10(name)}{(cases != 0 ? " ( " : " ( )")}");
                    PrintLine(builder);
                    pc += sizeof(uint);
                    uint next = pc + 4 * cases;
                    for (uint i = 0; i < cases; i++)
                    {
                        int offset = (int)ReadUInt32(code, (int)pc);
                        long dest = next + offset;
                        builder.Clear();
                        builder.Append($"{Indent}          ");
                        if (_options.ShowBytes)
                        {
                            builder.Append("/*      | ");
                            len = 0;
                            AppendOperand(code.Slice((int)pc, sizeof(int)), 9);
                        }

                        string target = dest >= 0 && _instrStarts.Contains((uint)dest) ? $"IL_{(uint)dest:x4}" : offset.ToString(InvariantCulture);
                        builder.Append($"            {target}{(i == cases - 1 ? ")" : ",")}");
                        pc += sizeof(int);
                        PrintLine(builder);
                    }

                    continue;
                }

                case OperandType.InlineString:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineMethod:
                {
                    int tk = (int)ReadUInt32(code, (int)pc);
                    if (_options.ShowBytes)
                    {
                        // The token type byte in parentheses, then the row id.
                        string hex = $"{tk:X8}";
                        builder.Append('(').Append(hex, 0, 2).Append(')').Append(hex, 2, hex.Length - 2).Append(' ');
                        len += 11;
                        Pad();
                    }

                    pc += sizeof(int);
                    builder.Append($"{Pad10(name)} ");
                    if (HasTokenKind(tk, HandleKind.ModuleDefinition))
                    {
                        builder.Append(tk == 0 ? "0 " : $"0x{tk:x} ");
                        break;
                    }

                    if (!TryGetHandle(tk, out Handle h))
                    {
                        builder.Append(ERRORMSG($" [ERROR: INVALID TOKEN 0x{tk:X8}] "));
                        break;
                    }

                    if (h.Kind == HandleKind.UserString)
                    {
                        PrettyPrintUserString(builder, (UserStringHandle)h);
                        break;
                    }

                    if (info.Type == OperandType.InlineTok)
                    {
                        switch (h.Kind)
                        {
                            case HandleKind.MethodDefinition:
                            case HandleKind.MethodSpecification:
                                builder.Append(KEYWORD("method "));
                                break;
                            case HandleKind.FieldDefinition:
                                builder.Append(KEYWORD("field "));
                                break;
                            case HandleKind.MemberReference:
                                builder.Append(KEYWORD(IsFieldMemberRef((MemberReferenceHandle)h) ? "field " : "method "));
                                break;
                        }
                    }

                    sigWriter.PrettyPrintToken(builder, (EntityHandle)h);
                    break;
                }

                case OperandType.InlineSig:
                {
                    if (_options.ShowBytes)
                    {
                        AppendOperand(code.Slice((int)pc, sizeof(int)), 9);
                    }

                    int tk = (int)ReadUInt32(code, (int)pc);
                    pc += sizeof(int);
                    if (TryGetHandle(tk, out EntityHandle sigHandle) && sigHandle.Kind == HandleKind.StandaloneSignature)
                    {
                        builder.Append($"{Pad10(name)} {sigWriter.PrettyPrintSig(Blob(_md.GetStandaloneSignature((StandaloneSignatureHandle)sigHandle).Signature), "")}");
                        if (_options.ShowTokens)
                        {
                            builder.Append(COMMENT($"{tk:X8}", CommentFormat.MultiLine, " "));
                        }
                    }
                    else
                    {
                        builder.Append(ERRORMSG($"{Pad10(name)} 0x{tk:X8} // ERROR: invalid token"));
                    }

                    break;
                }

                default:
                    builder.Append($"ERROR: Unknown type 0x{(int)info.Type:X} of instruction 0x{instr:X}");
                    PrintLine(builder);
                    return false;
            }

            PrintLine(builder);
        }

        // Close anything that may still be open and dump the EH regions that could not be put in the code.
        if (_ehInfo.Count != 0)
        {
            if (fTryInCode)
            {
                CloseHandlersAt(pc);
            }

            bool more = false;
            foreach (EHClause e in _ehInfo)
            {
                if (!(e.TryOffset == ClosedClauseOffset && e.HandlerOffset == ClosedClauseOffset))
                {
                    more = true;
                    break;
                }
            }

            if (more)
            {
                PrintLine($"{Indent}IL_{codeSize:x4}:  ");
                DumpEHInfo(sigWriter);
            }
        }

        return true;
    }

    /// <summary>A branch to an instruction start uses its label; any other target uses the raw relative offset.</summary>
    private void AppendBranchTarget(StringBuilder builder, string name, long dest, int offset)
    {
        builder.Append(dest >= 0 && _instrStarts.Contains((uint)dest)
            ? $"{Pad10(name)} IL_{(uint)dest:x4}"
            : string.Create(InvariantCulture, $"{Pad10(name)} {offset}"));
    }

    private void AppendArg(StringBuilder builder, string name, int ch, ReadOnlySpan<ParamDescriptor> argNames)
    {
        if (_thisIsInstanceMethod && ch == 0)
        {
            builder.Append(InvariantCulture, $"{Pad10(name)} {ch}");
        }
        else if (!argNames.IsEmpty)
        {
            int ch1 = _thisIsInstanceMethod ? ch - 1 : ch;
            if (_thisIsInstanceMethod && ch1 < 0)
            {
                ch1 = (name.Length > 0 && ch1 < 0) ? int.MaxValue : ch1;
            }

            if (ch1 < argNames.Length)
            {
                builder.Append($"{Pad10(name)} {(argNames[ch1].Name is { } n ? ProperLocalName(n) : "(null)")}");
            }
            else
            {
                builder.Append(ERRORMSG(string.Create(InvariantCulture, $"{Pad10(name)} {ch} // ERROR: invalid arg index (>={argNames.Length})")));
            }
        }
        else
        {
            builder.Append(InvariantCulture, $"{Pad10(name)} A_{ch}");
        }
    }
}
