// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>Operand kinds, in the order of the OPCODE_FORMAT enum (opcode.def).</summary>
internal enum OperandType
{
    InlineNone,
    ShortInlineVar,
    InlineVar,
    ShortInlineI,
    InlineI,
    InlineI8,
    ShortInlineR,
    InlineR,
    InlineMethod,
    InlineSig,
    ShortInlineBrTarget,
    InlineBrTarget,
    InlineSwitch,
    InlineType,
    InlineString,
    InlineField,
    InlineTok,
    InlineRVA,
    InlinePhi,
}

internal readonly record struct OpcodeInfo(string Name, OperandType Type);
