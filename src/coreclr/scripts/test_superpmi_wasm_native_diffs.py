# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from pathlib import Path
import tempfile
import unittest

from superpmi_wasm_native_corpus import index_dumps, read_dump
from superpmi_wasm_native_diffs import BEGIN, RESULT, SYMBOL, ComparisonError, parse_native, wasm_body


def dump(address, target_address, encoded="751e", symbol=SYMBOL, index=2):
    return (f"--- WebAssembly code ---\nname: {symbol}\nindex: {index}\nkind: wasm function\n"
            "compiler: Liftoff\nInstructions (size = 2)\n"
            f"0x{address:x} 0 {encoded} jnz {target_address:016x}\n--- End code ---\n")


class NativeDumpTests(unittest.TestCase):
    def test_eager_dump_uses_symbol_for_relocated_direct_call(self):
        def capture(log, near, target_index, symbols):
            far = near + 64
            start = near + 0x10000
            target = near + target_index * 8
            displacement = (target - (start + 5)).to_bytes(4, "little", signed=True).hex()
            log.write_text(f"VMem alloc: 0x{near:x}:0x{near + 0x10000:x} (65536)\n"
                           f"Code alloc for 001: 0x{near:x},+64\n"
                           f"Code alloc for 001: 0x{far:x},+2560\n"
                           "New NativeModule 001\n"
                           "--- WebAssembly code ---\nname: caller\nindex: 0\nkind: wasm function\ncompiler: Liftoff\n"
                           f"Instructions (size = 5)\n0x{start:x} 0 e8{displacement} call {target:016x}  (jump table)\n"
                           "--- End code ---\n", encoding="utf-8")
            offsets, targets = index_dumps(log, symbols, "Liftoff")
            with log.open("rb") as stream:
                return read_dump(stream, offsets, 0, "Liftoff", (), targets)

        with tempfile.TemporaryDirectory() as directory:
            log = Path(directory) / "d8.log"
            original = capture(log, 0x100000, 1, {0: "caller", 1: "target", 2: "other"})
            self.assertEqual(original, capture(log, 0x200000, 2, {0: "caller", 1: "other", 2: "target"}))
            self.assertNotEqual(original, capture(log, 0x200000, 1, {0: "caller", 1: "other", 2: "target"}))

    def test_eager_dump_resolves_secondary_jump_tables_but_not_code_allocations(self):
        def reserve(start, allocations):
            trace = f"VMem alloc: {start:#x}:{start + 0x10000:#x} (65536)\n"
            for size in allocations:
                trace += f"Code alloc for 001: {start:#x},+{size}\n"
                start += size
            return trace

        with tempfile.TemporaryDirectory() as directory:
            log = Path(directory) / "d8.log"
            log.write_text(reserve(0x100000, (4096, 64, 2560)) + "New NativeModule 001\n"
                           + reserve(0x200000, (4096, 64, 2560))
                           + reserve(0x300000, (4096, 1024, 64, 2560)), encoding="utf-8")
            _, targets = index_dumps(log, {0: "caller", 1: "target"}, "Liftoff")
            self.assertEqual(targets(0x101008), targets(0x201008))
            self.assertEqual(targets(0x101050), targets(0x201050))
            self.assertNotEqual(targets(0x201050), targets(0x201060))
            for address in (0x201040 + 155 * 16, 0x301408):
                with self.assertRaises(ComparisonError):
                    targets(address)

    def test_normalizes_v8_annotated_wasm_table_base_but_not_other_immediates(self):
        def capture(table_address, constant):
            def mov(address, offset, value):
                return f"0x{address:x} {offset:x} 49ba{value.to_bytes(8, 'little').hex()} REX.W movq r10,{value:016x}\n"

            log = (f"{BEGIN}\nname: {SYMBOL}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 20)\n"
                   "    [  - void v8::internal::MacroAssembler::CallWasmCodePointer(Register, uint64_t, "
                   "CallJumpMode)@macro-assembler-x64.cc:3911\n"
                   + mov(0x1000, 0, table_address) + mov(0x100a, 10, constant)
                   + f"--- End code ---\n{RESULT}")
            return parse_native(log, 2, "Liftoff")

        baseline = capture(0x24217020000, 0x24217020000)
        self.assertEqual(baseline, capture(0x1c600000000, 0x24217020000))
        self.assertNotEqual(baseline, capture(0x1c600000000, 0x1c600000000))

    def test_normalizes_mapped_helper_address_but_not_constants_or_changed_targets(self):
        def capture(base, target_offset, reloc, register_call):
            address = base + target_offset
            encoded = address.to_bytes(8, "little").hex()
            suffix = "0x100a a ffd0 call rax\n" if register_call else ""
            if reloc:
                suffix += f"RelocInfo (size = 1)\n0x1002 external reference (0x{address:x})\n"
            log = (f"{BEGIN}\nname: {SYMBOL}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 12)\n"
                   f"0x1000 0 48b8{encoded} REX.W movq rax,{address:016x}\n{suffix}--- End code ---\n{RESULT}")
            return parse_native(log, 2, "Liftoff", [(base, base + 0x1000, "v8.dll")])

        for reloc, call in ((True, False), (False, True)):
            baseline = capture(0x7ffc00000000, 0x123, reloc, call)
            self.assertEqual(baseline, capture(0x7ffd00000000, 0x123, reloc, call))
            self.assertNotEqual(baseline, capture(0x7ffd00000000, 0x124, reloc, call))
        self.assertNotEqual(capture(0x7ffc00000000, 0x123, False, False),
                            capture(0x7ffd00000000, 0x123, False, False))

    def test_normalizes_address_but_not_same_size_code_changes(self):
        baseline = parse_native(BEGIN + "\n" + dump(0x1000, 0x1020) + RESULT, 2, "Liftoff")
        relocated = parse_native(BEGIN + "\n" + dump(0x5000, 0x5020) + RESULT, 2, "Liftoff")
        changed = parse_native(BEGIN + "\n" + dump(0x5000, 0x5021, "751f") + RESULT, 2, "Liftoff")
        self.assertEqual(baseline, relocated)
        self.assertEqual(baseline[0], changed[0])
        self.assertNotEqual(baseline[1], changed[1])

    def test_ignores_optional_disassembler_offsets_without_masking_immediates(self):
        def capture(value, suffix):
            return parse_native(f"{BEGIN}\nname: {SYMBOL}\nindex: 2\ncompiler: Liftoff\nInstructions (size = 6)\n"
                                f"0x1000 0 41bc{value.to_bytes(4, 'little').hex()} movl r12,{value:016x}{suffix}\n"
                                f"--- End code ---\n{RESULT}", 2, "Liftoff")

        self.assertEqual(capture(0x30b, "  <+0x4990b>"), capture(0x30b, ""))
        self.assertNotEqual(capture(0x30b, "  <+0x4990b>"), capture(0x30c, ""))

    def test_ignores_same_index_with_a_different_name(self):
        target = dump(0x1000, 0x1020)
        unrelated = dump(0x2000, 0x2020, symbol="OtherModule")
        self.assertEqual(parse_native(BEGIN + "\n" + unrelated + target + RESULT, 2, "Liftoff")[0], 2)

    def test_rejects_missing_ambiguous_or_misattributed_dump(self):
        target = dump(0x1000, 0x1020)
        for capture, index, tier in [
            ("", 2, "Liftoff"),
            (target * 2, 2, "Liftoff"),
            (target, 1, "Liftoff"),
            (target, 2, "TurboFan"),
            (target.split("--- End code ---")[0], 2, "Liftoff"),
        ]:
            with self.subTest(index=index, tier=tier, capture=capture):
                with self.assertRaises(ComparisonError):
                    parse_native(BEGIN + "\n" + capture + RESULT, index, tier)

    def test_reads_encoded_body_and_rejects_truncation(self):
        data = b"\0asm\x01\0\0\0\x0a\x08\x02\x02\x00\x0b\x03\x00\x01\x0b"
        self.assertEqual(wasm_body(data, 1), b"\x00\x01\x0b")
        with self.assertRaises(ComparisonError):
            wasm_body(data[:-1], 1)


if __name__ == "__main__":
    unittest.main()
