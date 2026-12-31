// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.GCInfoHelpers;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Moq;
using Xunit;
using Amd64Decoder = Microsoft.Diagnostics.DataContractReader.Contracts.GCInfoHelpers.GcInfoDecoder<Microsoft.Diagnostics.DataContractReader.Contracts.GCInfoHelpers.AMD64GCInfoTraits>;

namespace Microsoft.Diagnostics.DataContractReader.Tests;

public class GCInfoHeaderTests
{
    [Theory]
    [InlineData(RuntimeInfoArchitecture.X64, 24u)]
    [InlineData(RuntimeInfoArchitecture.Arm, 12u)]
    [InlineData(RuntimeInfoArchitecture.Arm64, 24u)]
    [InlineData(RuntimeInfoArchitecture.LoongArch64, 24u)]
    [InlineData(RuntimeInfoArchitecture.RiscV64, 24u)]
    public void GetHeaderDecodesOutgoingAreaBeforeSlotLifetimes(RuntimeInfoArchitecture architecture, uint expectedSize)
    {
        byte[] encoded = architecture == RuntimeInfoArchitecture.Arm
            ? [0x03, 0x40, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00]
            : [0x03, 0x40, 0x30, 0x00, 0x00, 0x00, 0x00, 0x00];
        IGCInfoDecoder decoder = CreateDecoder(architecture, encoded);

        GCInfoHeader header = decoder.GetHeader();
        Assert.Equal(expectedSize, header.SizeOfStackParameterArea);
        Assert.Empty(decoder.GetSlotLifetimes());
        Assert.Equal(expectedSize, decoder.GetHeader().SizeOfStackParameterArea);
    }

    [Fact]
    public void GenericContextLookupStopsBeforeOutgoingArea()
    {
        // The outgoing-area encoding is deliberately unterminated.
        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64,
            [0x03, 0x40, 0x80, 0x88, 0x88, 0x88, 0x88, 0x88]);

        Assert.False(decoder.TryGetGenericContextStorage(GenericContextLoc.ThisPtr, 0, out _));
    }

    [Fact]
    public void SlimHeaderStopsBeforeSafePointCount()
    {
        // The safe-point count is deliberately unterminated.
        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, [0x22, 0xF8]);

        GCInfoHeader header = decoder.GetHeader();
        Assert.Equal(8u, header.CodeSize);
        Assert.Equal(0u, header.SizeOfStackParameterArea);
    }

    [Fact]
    public void ReadyToRunAccessorsExposeHeaderAndSlotTable()
    {
        // Fat AMD64 header: stack base register RBP, EnC preserved area 2, reverse P/Invoke slot -7,
        // then RAX (interior), sp+8 and an untracked pinned caller.sp-16.
        Amd64Decoder decoder = (Amd64Decoder)CreateDecoder(RuntimeInfoArchitecture.X64,
            [0x81, 0x46, 0x00, 0x22, 0x07, 0x60, 0x26, 0xA8, 0x00, 0xF8, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00]);

        Assert.False(decoder.IsSlimHeader);
        Assert.True(decoder.HasStackBaseRegister);
        Assert.Equal(2u, decoder.SizeOfEditAndContinuePreservedArea);
        Assert.Equal(-56, decoder.ReversePInvokeFrameStackSlot);
        Assert.Equal(1u, decoder.NumRegisters);
        Assert.Equal(1u, decoder.NumUntrackedSlots);
        Assert.Equal(2u, decoder.NumTrackedSlots);
        Assert.Equal(new Amd64Decoder.GcSlotDesc[]
        {
            Amd64Decoder.GcSlotDesc.CreateRegisterSlot(0, Amd64Decoder.GcSlotFlags.GC_SLOT_INTERIOR),
            Amd64Decoder.GcSlotDesc.CreateStackSlot(8, Amd64Decoder.GcStackSlotBase.GC_SP_REL, Amd64Decoder.GcSlotFlags.GC_SLOT_BASE),
            Amd64Decoder.GcSlotDesc.CreateStackSlot(-16, Amd64Decoder.GcStackSlotBase.GC_CALLER_SP_REL, Amd64Decoder.GcSlotFlags.GC_SLOT_PINNED),
        }, decoder.Slots);
    }

    [Fact]
    public void ReadyToRunAccessorsReportAbsentOptionalFields()
    {
        Amd64Decoder decoder = (Amd64Decoder)CreateDecoder(RuntimeInfoArchitecture.X64,
            [0x03, 0x40, 0x30, 0x00, 0x00, 0x00, 0x00, 0x00]);

        Assert.False(decoder.HasStackBaseRegister);
        Assert.Null(decoder.SizeOfEditAndContinuePreservedArea);
        Assert.Null(decoder.ReversePInvokeFrameStackSlot);
        Assert.Empty(decoder.Slots);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void LiveSlotsSkipSafePointTable(int bitsPerOffset, bool executionAborted)
    {
        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, MixedSafePointsAndRanges(bitsPerOffset));
        GcSlotEnumerationOptions options = new() { IsActiveFrame = true, IsExecutionAborted = executionAborted };

        if (!executionAborted)
        {
            foreach (uint safePoint in new uint[] { 4, 8, 12 })
            {
                Assert.Equal(new LiveSlot(true, 3, 0, 0, 0),
                    Assert.Single(decoder.EnumerateLiveSlots(safePoint, options)));
            }
        }

        Assert.Equal(new LiveSlot(true, 3, 0, 0, 0),
            Assert.Single(decoder.EnumerateLiveSlots(20, options)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void SlotLifetimesSkipSafePointTable(int bitsPerOffset)
    {
        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, MixedSafePointsAndRanges(bitsPerOffset));

        Assert.Equal(new GCSlotLifetime(true, 3, 0, 0, 0, 16, 64),
            Assert.Single(decoder.GetSlotLifetimes()));
    }

    [Fact]
    public void DecodeLargeGCInfoBlobBeyond10KB()
    {
        // 6000 safe points at 16 bits each = 12,000 bytes (> the old 10,000-byte TargetStream limit).
        const uint codeLength = 0x10000;
        const uint numSafePoints = 6000;
        BitWriter writer = new();
        writer.WriteBits(0, 1); // slim header
        writer.WriteBits(0, 1); // no stack base register
        writer.WriteVarLengthUnsigned(codeLength, AMD64GCInfoTraits.CODE_LENGTH_ENCBASE);
        writer.WriteVarLengthUnsigned(numSafePoints, AMD64GCInfoTraits.NUM_SAFE_POINTS_ENCBASE);
        for (uint i = 0; i < numSafePoints; i++)
            writer.WriteBits(i * 4, 16);

        byte[] encoded = writer.ToArray();
        Assert.True(encoded.Length > 10_000);

        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, encoded);
        IReadOnlyList<uint> safePoints = decoder.GetSafePoints();
        Assert.Equal((int)numSafePoints, safePoints.Count);
        Assert.Equal(0u, safePoints[0]);
        Assert.Equal((numSafePoints - 1) * 4, safePoints[(int)numSafePoints - 1]);
    }

    [Theory]
    [InlineData(0x4000_0000u)]
    [InlineData(0x8000_0000u)]
    public void CorruptHugeSafePointCountFailsWithoutOomOrCapacityOverflow(uint bogusSafePoints)
    {
        BitWriter writer = new();
        writer.WriteBits(0, 1); // slim header
        writer.WriteBits(0, 1); // no stack base register
        writer.WriteVarLengthUnsigned(0x100, AMD64GCInfoTraits.CODE_LENGTH_ENCBASE);
        writer.WriteVarLengthUnsigned(bogusSafePoints, AMD64GCInfoTraits.NUM_SAFE_POINTS_ENCBASE);

        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, writer.ToArray());
        // Should fail reading past the mapped target memory rather than throwing OOM or
        // ArgumentOutOfRangeException from pre-allocating List<uint>((int)bogusSafePoints).
        Assert.Throws<VirtualReadException>(() => decoder.GetSafePoints());
    }

    [Theory]
    [InlineData(0u, 1u)]
    [InlineData(1u, 2u)]
    public void InvalidSafePointsForCodeLengthThrowsBadImageFormat(uint codeLength, uint numSafePoints)
    {
        BitWriter writer = new();
        writer.WriteBits(0, 1); // slim header
        writer.WriteBits(0, 1); // no stack base register
        writer.WriteVarLengthUnsigned(codeLength, AMD64GCInfoTraits.CODE_LENGTH_ENCBASE);
        writer.WriteVarLengthUnsigned(numSafePoints, AMD64GCInfoTraits.NUM_SAFE_POINTS_ENCBASE);

        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, writer.ToArray());
        Assert.Throws<BadImageFormatException>(() => decoder.GetSafePoints());
    }

    [Fact]
    public void GetSlotLifetimesReusesLiveArrayAcrossSafePoints()
    {
        // Slim AMD64 header with 3 safe points (4, 8, 12) and 2 tracked register slots (reg 0, reg 1).
        // Direct live-state bitmap per safe point:
        //   sp0 (offset 4):  slot0=1, slot1=0
        //   sp1 (offset 8):  slot0=0, slot1=1
        //   sp2 (offset 12): slot0=1, slot1=1
        BitWriter writer = new();
        writer.WriteBits(0, 1); // slim header
        writer.WriteBits(0, 1); // no stack base register
        writer.WriteVarLengthUnsigned(32, AMD64GCInfoTraits.CODE_LENGTH_ENCBASE); // 5 bits per offset
        writer.WriteVarLengthUnsigned(3, AMD64GCInfoTraits.NUM_SAFE_POINTS_ENCBASE);
        writer.WriteBits(4, 5);
        writer.WriteBits(8, 5);
        writer.WriteBits(12, 5);

        // Slot table: 2 register slots (reg 0, reg 1), 0 stack/untracked slots
        writer.WriteBits(1, 1); // has registers
        writer.WriteVarLengthUnsigned(2, AMD64GCInfoTraits.NUM_REGISTERS_ENCBASE);
        writer.WriteBits(0, 1); // no stack/untracked slots
        writer.WriteVarLengthUnsigned(0, AMD64GCInfoTraits.REGISTER_ENCBASE);
        writer.WriteBits(0, 2); // flags = 0
        writer.WriteVarLengthUnsigned(0, AMD64GCInfoTraits.REGISTER_DELTA_ENCBASE); // reg 0 + 0 + 1 = reg 1

        // Live state: direct table (0), then 3 safe points x 2 slots
        writer.WriteBits(0, 1);
        writer.WriteBits(1, 1); writer.WriteBits(0, 1); // sp0
        writer.WriteBits(0, 1); writer.WriteBits(1, 1); // sp1
        writer.WriteBits(1, 1); writer.WriteBits(1, 1); // sp2

        IGCInfoDecoder decoder = CreateDecoder(RuntimeInfoArchitecture.X64, writer.ToArray());
        IReadOnlyList<GCSlotLifetime> lifetimes = decoder.GetSlotLifetimes();

        Assert.Equal(new GCSlotLifetime[]
        {
            new(true, 0, 0, 0, 0, 4, 5),
            new(true, 0, 0, 0, 0, 12, 13),
            new(true, 1, 0, 0, 0, 8, 13),
        }, lifetimes);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _bitPos;

        public void WriteBits(uint value, int numBits)
        {
            for (int i = 0; i < numBits; i++)
            {
                int byteIndex = _bitPos >> 3;
                int bitIndex = _bitPos & 7;
                if (byteIndex == _bytes.Count)
                    _bytes.Add(0);
                if (((value >> i) & 1u) != 0)
                    _bytes[byteIndex] |= (byte)(1 << bitIndex);
                _bitPos++;
            }
        }

        public void WriteVarLengthUnsigned(uint value, int encBase)
        {
            uint chunkMask = (1u << encBase) - 1;
            while (true)
            {
                uint chunk = value & chunkMask;
                value >>= encBase;
                if (value != 0)
                {
                    WriteBits(chunk | (1u << encBase), encBase + 1);
                }
                else
                {
                    WriteBits(chunk, encBase + 1);
                    return;
                }
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }

    private static byte[] MixedSafePointsAndRanges(int bitsPerOffset)
    {
        // Synthetic AMD64 GC info with three safe points, an interruptible range [16, 64),
        // and two tracked registers. Current encoders do not emit this combination.
        return bitsPerOffset switch
        {
            0 => [0x01, 0x00, 0x02, 0x8B, 0x40, 0x18, 0xC8, 0xAB, 0x0C, 0x51, 0x45, 0x0A, 0, 0, 0, 0],
            1 => [0x01, 0x00, 0x02, 0x8B, 0x40, 0x18, 0xC8, 0xAB, 0x0C, 0x09, 0x18, 0x02, 0x52, 0, 0, 0],
            3 => [0x01, 0x00, 0x02, 0x8B, 0x40, 0x18, 0xC8, 0xAB, 0x0C, 0x29, 0x00, 0x86, 0x52, 0, 0, 0],
            _ => throw new System.ArgumentOutOfRangeException(nameof(bitsPerOffset)),
        };
    }

    private static IGCInfoDecoder CreateDecoder(RuntimeInfoArchitecture architecture, byte[] encoded)
    {
        MockTarget.Architecture arch = new()
        {
            IsLittleEndian = true,
            Is64Bit = architecture != RuntimeInfoArchitecture.Arm,
        };
        TestPlaceholderTarget.Builder builder = new(arch);
        const ulong GCInfoAddress = 0x10000;
        builder.MemoryBuilder.AddHeapFragment(new MockMemorySpace.HeapFragment
        {
            Address = GCInfoAddress,
            Data = encoded,
            Name = "GCInfo header",
        });
        Mock<IRuntimeInfo> runtimeInfo = new();
        runtimeInfo.Setup(c => c.GetTargetArchitecture()).Returns(architecture);
        Target target = builder.AddMockContract(runtimeInfo).Build();
        TargetPointer address = new(GCInfoAddress);
        return architecture switch
        {
            RuntimeInfoArchitecture.X64 => new GcInfoDecoder<AMD64GCInfoTraits>(target, address, 5),
            RuntimeInfoArchitecture.Arm => new GcInfoDecoder<ARMGCInfoTraits>(target, address, 5),
            RuntimeInfoArchitecture.Arm64 => new GcInfoDecoder<ARM64GCInfoTraits>(target, address, 5),
            RuntimeInfoArchitecture.LoongArch64 => new GcInfoDecoder<LoongArch64GCInfoTraits>(target, address, 5),
            RuntimeInfoArchitecture.RiscV64 => new GcInfoDecoder<RISCV64GCInfoTraits>(target, address, 5),
            _ => throw new System.InvalidOperationException(),
        };
    }
}
