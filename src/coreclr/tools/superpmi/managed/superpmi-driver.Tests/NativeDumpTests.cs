// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Xunit;

using static SuperPmi.Driver.WasmNative;

namespace SuperPmi.Driver.Tests;

public sealed class NativeDumpTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("superpmi-driver-tests.").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string Dump(long address, long targetAddress, string encoded = "751e", string symbol = Symbol, int index = 2) =>
        $"--- WebAssembly code ---\nname: {symbol}\nindex: {index}\nkind: wasm function\n"
        + "compiler: Liftoff\nInstructions (size = 2)\n"
        + $"0x{address:x} 0 {encoded} jnz {targetAddress:x16}\n--- End code ---\n";

    private static string LittleEndianHex(long value, int size)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return Convert.ToHexStringLower(bytes, 0, size);
    }

    private static (long Size, string Code) Parse(string log, long index = 2, string tier = "Liftoff", IReadOnlyList<LibraryRange>? libraries = null) =>
        ParseNative(log, index, tier, libraries);

    [Fact]
    public void EagerDumpUsesSymbolForRelocatedDirectCall()
    {
        string log = Path.Combine(_directory, "d8.log");

        (long, string) Capture(long near, int targetIndex, Dictionary<long, string> symbols)
        {
            long far = near + 64;
            long start = near + 0x10000;
            long target = near + targetIndex * 8;
            string displacement = LittleEndianHex(target - (start + 5), 4);
            File.WriteAllText(log, $"VMem alloc: 0x{near:x}:0x{near + 0x10000:x} (65536)\n"
                + $"Code alloc for 001: 0x{near:x},+64\n"
                + $"Code alloc for 001: 0x{far:x},+2560\n"
                + "New NativeModule 001\n"
                + "--- WebAssembly code ---\nname: caller\nindex: 0\nkind: wasm function\ncompiler: Liftoff\n"
                + $"Instructions (size = 5)\n0x{start:x} 0 e8{displacement} call {target:x16}  (jump table)\n"
                + "--- End code ---\n");
            var (offsets, targets) = V8DumpIndex.IndexDumps(log, symbols, "Liftoff");
            using FileStream stream = File.OpenRead(log);
            return V8DumpIndex.ReadDump(stream, offsets, 0, "Liftoff", [], targets);
        }

        var original = Capture(0x100000, 1, new() { [0] = "caller", [1] = "target", [2] = "other" });
        Assert.Equal(original, Capture(0x200000, 2, new() { [0] = "caller", [1] = "other", [2] = "target" }));
        Assert.NotEqual(original, Capture(0x200000, 1, new() { [0] = "caller", [1] = "other", [2] = "target" }));
    }

    [Fact]
    public void EagerDumpResolvesSecondaryJumpTablesButNotCodeAllocations()
    {
        static string Reserve(long start, params long[] allocations)
        {
            string trace = $"VMem alloc: 0x{start:x}:0x{start + 0x10000:x} (65536)\n";
            foreach (long size in allocations)
            {
                trace += $"Code alloc for 001: 0x{start:x},+{size}\n";
                start += size;
            }

            return trace;
        }

        string log = Path.Combine(_directory, "d8.log");
        File.WriteAllText(log, Reserve(0x100000, 4096, 64, 2560) + "New NativeModule 001\n"
            + Reserve(0x200000, 4096, 64, 2560)
            + Reserve(0x300000, 4096, 1024, 64, 2560));
        var (_, targets) = V8DumpIndex.IndexDumps(log, new Dictionary<long, string> { [0] = "caller", [1] = "target" }, "Liftoff");
        Assert.Equal(targets(0x101008), targets(0x201008));
        Assert.Equal(targets(0x101050), targets(0x201050));
        Assert.NotEqual(targets(0x201050), targets(0x201060));
        foreach (long address in new long[] { 0x201040 + 155 * 16, 0x301408 })
        {
            Assert.Throws<ComparisonError>(() => targets(address));
        }
    }

    [Fact]
    public void NormalizesV8AnnotatedWasmTableBaseButNotOtherImmediates()
    {
        static (long, string) Capture(long tableAddress, long constant)
        {
            static string Mov(long address, long offset, long value) =>
                $"0x{address:x} {offset:x} 49ba{LittleEndianHex(value, 8)} REX.W movq r10,{value:x16}\n";

            string log = $"{Begin}\nname: {Symbol}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 20)\n"
                + "    [  - void v8::internal::MacroAssembler::CallWasmCodePointer(Register, uint64_t, "
                + "CallJumpMode)@macro-assembler-x64.cc:3911\n"
                + Mov(0x1000, 0, tableAddress) + Mov(0x100a, 10, constant)
                + $"--- End code ---\n{Result}";
            return Parse(log);
        }

        var baseline = Capture(0x24217020000, 0x24217020000);
        Assert.Equal(baseline, Capture(0x1c600000000, 0x24217020000));
        Assert.NotEqual(baseline, Capture(0x1c600000000, 0x1c600000000));
    }

    [Fact]
    public void NormalizesMappedHelperAddressButNotConstantsOrChangedTargets()
    {
        static (long, string) Capture(long baseAddress, long targetOffset, bool reloc, bool registerCall)
        {
            long address = baseAddress + targetOffset;
            string encoded = LittleEndianHex(address, 8);
            string suffix = registerCall ? "0x100a a ffd0 call rax\n" : "";
            if (reloc)
            {
                suffix += $"RelocInfo (size = 1)\n0x1002 external reference (0x{address:x})\n";
            }

            string log = $"{Begin}\nname: {Symbol}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 12)\n"
                + $"0x1000 0 48b8{encoded} REX.W movq rax,{address:x16}\n{suffix}--- End code ---\n{Result}";
            return Parse(log, libraries: [new LibraryRange(baseAddress, baseAddress + 0x1000, "v8.dll")]);
        }

        foreach ((bool reloc, bool call) in new[] { (true, false), (false, true) })
        {
            var baseline = Capture(0x7ffc00000000, 0x123, reloc, call);
            Assert.Equal(baseline, Capture(0x7ffd00000000, 0x123, reloc, call));
            Assert.NotEqual(baseline, Capture(0x7ffd00000000, 0x124, reloc, call));
        }

        Assert.NotEqual(Capture(0x7ffc00000000, 0x123, false, false), Capture(0x7ffd00000000, 0x123, false, false));
    }

    [Fact]
    public void NormalizesAddressButNotSameSizeCodeChanges()
    {
        var baseline = Parse(Begin + "\n" + Dump(0x1000, 0x1020) + Result);
        var relocated = Parse(Begin + "\n" + Dump(0x5000, 0x5020) + Result);
        var changed = Parse(Begin + "\n" + Dump(0x5000, 0x5021, "751f") + Result);
        Assert.Equal(baseline, relocated);
        Assert.Equal(baseline.Size, changed.Size);
        Assert.NotEqual(baseline.Code, changed.Code);
    }

    [Fact]
    public void IgnoresOptionalDisassemblerOffsetsWithoutMaskingImmediates()
    {
        static (long, string) Capture(int value, string suffix) =>
            Parse($"{Begin}\nname: {Symbol}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 6)\n"
                + $"0x1000 0 41bc{LittleEndianHex(value, 4)} movl r12,{value:x16}{suffix}\n"
                + $"--- End code ---\n{Result}");

        Assert.Equal(Capture(0x30b, "  <+0x4990b>"), Capture(0x30b, ""));
        Assert.NotEqual(Capture(0x30b, "  <+0x4990b>"), Capture(0x30c, ""));
    }

    [Fact]
    public void IgnoresSameIndexWithADifferentName()
    {
        string target = Dump(0x1000, 0x1020);
        string unrelated = Dump(0x2000, 0x2020, symbol: "OtherModule");
        Assert.Equal(2, Parse(Begin + "\n" + unrelated + target + Result).Size);
    }

    public static TheoryData<string, int, string> MissingAmbiguousOrMisattributedDumps()
    {
        string target = Dump(0x1000, 0x1020);
        return new()
        {
            { "", 2, "Liftoff" },
            { target + target, 2, "Liftoff" },
            { target, 1, "Liftoff" },
            { target, 2, "TurboFan" },
            { target.Split("--- End code ---")[0], 2, "Liftoff" },
        };
    }

    [Theory]
    [MemberData(nameof(MissingAmbiguousOrMisattributedDumps))]
    public void RejectsMissingAmbiguousOrMisattributedDump(string capture, int index, string tier)
    {
        Assert.Throws<ComparisonError>(() => Parse(Begin + "\n" + capture + Result, index, tier));
    }

    [Fact]
    public void ReadsEncodedBodyAndRejectsTruncation()
    {
        byte[] data = [0, (byte)'a', (byte)'s', (byte)'m', 1, 0, 0, 0, 0x0a, 0x08, 0x02, 0x02, 0x00, 0x0b, 0x03, 0x00, 0x01, 0x0b];
        Assert.Equal([0x00, 0x01, 0x0b], WasmBody(data, 1));
        Assert.Throws<ComparisonError>(() => WasmBody(data.AsSpan(0, data.Length - 1), 1));
    }

}
