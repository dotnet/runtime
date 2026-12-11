// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using ILCompiler.ReadyToRun.Tests.TestCasesRunner;
using R2RDump;
using Xunit;

namespace ILCompiler.ReadyToRun.Tests;

// Like WasmR2RAssert, these tests load R2RDump, which is only deployed with the test assembly on the Wasm legs.
[ConditionalClass(typeof(TestPaths), nameof(TestPaths.IsWasmTarget))]
public class WasmDisassemblyTests
{
    [Fact]
    public void ManagedFallbackDecodesRelaxedSimd()
    {
        ImmutableArray<byte> code = [0xFD, 0x85, 0x02, 0x0B];
        var disassembler = new WasmDisassembler(code, 0, code.Length);

        Assert.Equal($"    0000: f32x4.relaxed_madd{Environment.NewLine}    0003: end{Environment.NewLine}", disassembler.Disassemble());
    }

    [Theory]
    [InlineData("0: 28 00 7b\ti32.load\t123:p2align=0\n", "i32.load", "123:p2align=0")]
    [InlineData("0: 0b\tend\t\n", "end", "")]
    public void NativeInstructionTextIsParsed(string instruction, string expectedMnemonic, string expectedOperands)
    {
        Assert.True(TextDumper.TryParseWasmInstruction(instruction, out string mnemonic, out string operands));
        Assert.Equal(expectedMnemonic, mnemonic);
        Assert.Equal(expectedOperands, operands);
    }

    [Theory]
    [InlineData(new byte[] { 0x7F }, -1)]
    [InlineData(new byte[] { 0x80, 0x01 }, 128)]
    [InlineData(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x78 }, int.MinValue)]
    public void SignedLeb128IsDecoded(byte[] encoded, int expected)
    {
        int offset = 0;
        Assert.True(TextDumper.TryReadWasmI32(encoded, ref offset, out int value));
        Assert.Equal(expected, value);
        Assert.Equal(encoded.Length, offset);
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0x7B }, 0, 123, false)]
    [InlineData(new byte[] { 0x40, 0x01, 0x7B }, 0x40, 123, true)]
    public void MemoryArgumentIsDecoded(byte[] encoded, uint expectedAlignment, uint expectedOffset, bool hasMemoryIndex)
    {
        int offset = 0;
        Assert.True(TextDumper.TryReadWasmU32(encoded, ref offset, out uint alignment));
        Assert.Equal(expectedAlignment, alignment);
        if (hasMemoryIndex)
        {
            Assert.True(TextDumper.TryReadWasmU32(encoded, ref offset, out uint memoryIndex));
            Assert.Equal(1u, memoryIndex);
        }
        Assert.True(TextDumper.TryReadWasmU32(encoded, ref offset, out uint memoryOffset));
        Assert.Equal(expectedOffset, memoryOffset);
        Assert.Equal(encoded.Length, offset);
    }
}
