# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
from urllib.error import HTTPError
import zipfile

from superpmi_wasm_native_corpus import COUNT_FIELDS, index_dumps, read_dump
from superpmi_wasm_native_diff_summary import append_wasm_corpus_diffs, append_wasm_native_diffs
from superpmi_wasm_native_diffs import BEGIN, RESULT, SYMBOL, ComparisonError, parse_native, sha256, wasm_body
from superpmi_wasm_native_diffs_ci import (BOOTSTRAP_COLLECTION, download_collection_pilot, download_pilot, pack_pilot,
                                          prepare_corpus, save_collected_module, select_pilot, write_collected_modules)


JIT_EE_GUID = "a36d3228-2dd6-4d15-8351-cec9103271b9"
OTHER_JIT_EE_GUID = "a36d3228-2dd6-4d15-8351-cec9103271b8"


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
            for address in (0x201040 + 156 * 16, 0x301408):
                with self.assertRaises(ComparisonError):
                    targets(address)

    def test_eager_dump_resolves_last_builtin_in_windows_debug_layout(self):
        with tempfile.TemporaryDirectory() as directory:
            log = Path(directory) / "d8.log"
            log.write_text("VMem alloc: 0x100000:0x190000 (589824)\n"
                           "Code alloc for 001: 0x100000,+4096\n"
                           "Code alloc for 001: 0x101000,+1728\n"
                           "Code alloc for 001: 0x1016c0,+5952\n", encoding="utf-8")
            _, targets = index_dumps(log, {i: f"function{i}" for i in range(213)}, "Liftoff")
            self.assertEqual(targets(0x101000 + 212 * 8), "function212")
            self.assertEqual(targets(0x1016c0 + 155 * 16), "wasm-stub-slot:155")
            with self.assertRaises(ComparisonError):
                targets(0x1016c0 + 156 * 16)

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


class CiSummaryTests(unittest.TestCase):
    def test_selected_corpus_partition_is_staged_and_reported_without_other_shards(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            corpus = root / "download"
            source = corpus / "SuperPMI_WasmCorpus_coreclr_tests_Attempt1"
            inputs = root / "inputs"
            args = SimpleNamespace(payload=root / "payload", shard_manifest=root / "WasmNativeDiffShards.json",
                                   dotnet=root / "dotnet.exe")
            (source / "references").mkdir(parents=True)
            (source / "crossgen2").mkdir()
            (source / "crossgen2" / "crossgen2.exe").touch()
            (source / "partitions" / "12" / "binaries").mkdir(parents=True)
            with self.assertRaisesRegex(ValueError, "11/binaries"):
                prepare_corpus(args, corpus, inputs, partition_filter=11)
            self.assertFalse((inputs / "ready").exists())

            selected = source / "partitions" / "11" / "binaries"
            selected.mkdir(parents=True)
            (selected / "Test.dll").touch()
            with patch("superpmi_wasm_native_diffs_ci.stage_tools"):
                prepare_corpus(args, corpus, inputs, partition_filter=11)
            self.assertEqual(list((inputs / "partitions").iterdir()), [inputs / "partitions" / "coreclr_tests-11"])
            self.assertTrue((inputs / "partitions" / "coreclr_tests-11" / "Test.dll").is_file())
            self.assertTrue((inputs / "ready").is_file())

    def test_pilot_bundle_round_trip_downloads_only_rebuild_inputs(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            corpus = root / "corpus"
            for subdir in ("partitions/11/binaries/group", "partitions/12/binaries", "references", "crossgen2"):
                (corpus / subdir).mkdir(parents=True)
            (corpus / "partitions/11/binaries/group/Test.dll").write_bytes(b"selected IL")
            (corpus / "partitions/12/binaries/Other.dll").touch()
            (corpus / "references/System.Runtime.dll").touch()
            compiler = corpus / "crossgen2/crossgen2.exe"
            compiler.write_bytes(b"compiler")
            compiler.with_name("jitinterface_x64.dll").touch()
            jit, shim = root / "jit.dll", root / "shim.dll"
            jit.write_bytes(b"jit")
            shim.write_bytes(b"shim")
            results = root / "results"
            results.mkdir()
            prefix = "coreclr_tests.crossgen2.11.browser.x64.Checked"
            (results / (prefix + ".mch")).touch()
            (results / (prefix + ".mch.mct")).touch()
            emitted = root / "crossgen2.out.dll"
            emitted.write_bytes(b"\0asm\x01\0\0\0")
            emitted.with_suffix(".symbols").write_text("0:example\n", encoding="utf-8")
            module = {"id": "0", "name": "Test", "assembly": "group/Test.dll"}
            captured = root / "captured"
            save_collected_module(captured, module, emitted)
            archive = results / (prefix + ".wasm-modules.zip")
            write_collected_modules(archive, captured, [module], compiler, jit, shim, {"TieredCompilation": "0"}, JIT_EE_GUID)

            bundle = root / "bundle"
            version = "1" * 40 + "-42-1"
            pack_pilot(SimpleNamespace(version=version, corpus=corpus, results=results, output=bundle))
            with zipfile.ZipFile(bundle / "modules.zip") as modules:
                self.assertEqual(modules.read("0/Test.wasm"), b"\0asm\x01\0\0\0")
                self.assertEqual(modules.read("0/Test.symbols").strip(), b"0:example")

            def open_bundle(url, timeout):
                if url.endswith("/current.json"):
                    self.assertIn(f"/by-jitee/{JIT_EE_GUID}/windows-x64/browser-wasm/coreclr_tests-11/", url)
                    return io.BytesIO(json.dumps({
                        "schema_version": 1, "version": version, "jit_ee_version": JIT_EE_GUID,
                    }).encode())
                return (bundle / url.rsplit("/", 1)[1]).open("rb")

            download = root / "download"
            with patch("superpmi_wasm_native_diffs_ci.urllib.request.urlopen", side_effect=open_bundle) as request:
                select_pilot(JIT_EE_GUID, None, download)
                self.assertEqual([call.args[0].rsplit("/", 1)[1] for call in request.call_args_list],
                                 ["current.json", "bundle.json", "inputs.zip"])
                request.reset_mock()
                with self.assertRaisesRegex(ValueError, "JIT-EE GUID"):
                    select_pilot(OTHER_JIT_EE_GUID, version, root / "wrong-guid")
                self.assertEqual([call.args[0].rsplit("/", 1)[1] for call in request.call_args_list], ["bundle.json"])
                (bundle / "inputs.zip").write_bytes(b"wrong content")
                with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                    download_pilot(version, JIT_EE_GUID, root / "invalid")
            staged = download / "SuperPMI_WasmCorpus_coreclr_tests_Attempt1"
            self.assertEqual((staged / "partitions/11/binaries/group/Test.dll").read_bytes(), b"selected IL")
            self.assertFalse((staged / "partitions/12").exists())
            self.assertFalse((root / "invalid").exists())

    def test_bootstrap_uses_verified_inputs_from_pinned_collection_attempt(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            version = "1" * 40 + "-42-2"
            name = "SuperPMI_WasmCorpusPilot_Attempt2"
            inputs = root / "rebuild.zip"
            with zipfile.ZipFile(inputs, "w") as rebuild:
                rebuild.writestr("crossgen2/crossgen2.exe", b"compiler")
                rebuild.writestr("crossgen2/jitinterface_x64.dll", b"wrapper")
                rebuild.writestr("partitions/11/binaries/Test.dll", b"IL")
            manifest = {
                "schema_version": 1, "version": version, "shard": "coreclr_tests-11", "failed_modules": 0,
                "sha256": {"inputs.zip": sha256(inputs)}, "jit_ee_version": JIT_EE_GUID,
            }
            url = "https://example.test/fixture-pilot.zip"
            for content in (b"tampered inputs", inputs.read_bytes()):
                archive = root / "download.zip"
                with zipfile.ZipFile(archive, "w") as pilot:
                    pilot.writestr(f"{name}/bundle.json", json.dumps(manifest))
                    pilot.writestr(f"{name}/inputs.zip", content)
                metadata = io.BytesIO(json.dumps({"resource": {"downloadUrl": url}}).encode())
                with archive.open("rb") as stream, patch(
                    "superpmi_wasm_native_diffs_ci.urllib.request.urlopen", side_effect=[metadata, stream]
                ) as request:
                    if content == b"tampered inputs":
                        with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                            download_collection_pilot(version, JIT_EE_GUID, root)
                        self.assertFalse((root / "SuperPMI_WasmCorpus_coreclr_tests_Attempt1").exists())
                    else:
                        source = download_collection_pilot(version, JIT_EE_GUID, root)
                        compiler = source / "crossgen2" / "crossgen2.exe"
                        self.assertEqual(compiler.read_bytes(), b"compiler")
                        self.assertEqual(compiler.with_name("jitinterface_x64.dll").read_bytes(), b"wrapper")
                        self.assertEqual((source / "partitions/11/binaries/Test.dll").read_bytes(), b"IL")
                    self.assertIn(f"/42/artifacts?artifactName={name}", request.call_args_list[0].args[0])
                    self.assertEqual(request.call_args_list[1].args[0], url)

    def test_bootstrap_requires_missing_pointer_and_matching_guid(self):
        root = Path("corpus")
        for guid, status in ((JIT_EE_GUID, 404), (OTHER_JIT_EE_GUID, 404), (JIT_EE_GUID, 503)):
            with self.subTest(guid=guid, status=status), patch(
                "superpmi_wasm_native_diffs_ci.urllib.request.urlopen",
                side_effect=HTTPError("https://example.test", status, "test error", {}, None),
            ), patch("superpmi_wasm_native_diffs_ci.download_collection_pilot") as bootstrap:
                if status == 404 and guid == JIT_EE_GUID:
                    self.assertIs(select_pilot(guid, None, root), bootstrap.return_value)
                    bootstrap.assert_called_once_with(BOOTSTRAP_COLLECTION[1], guid, root)
                elif status == 404:
                    with self.assertRaisesRegex(ValueError, f"No published Browser/Wasm bundle for JIT-EE GUID {guid}"):
                        select_pilot(guid, None, root)
                    bootstrap.assert_not_called()
                else:
                    with self.assertRaises(HTTPError):
                        select_pilot(guid, None, root)
                    bootstrap.assert_not_called()

    def test_corpus_summary_sums_shards_and_reports_missing_or_partial_results(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            shards = ["libraries-0", "coreclr_tests-0", "coreclr_tests-1", "coreclr_tests-2"]
            (root / "WasmNativeDiffShards.json").write_text(json.dumps(shards), encoding="utf-8")
            full = dict(dict.fromkeys(COUNT_FIELDS, 0), selected=3, matched=3, base_bytes=100, diff_bytes=100)
            partial = dict(full, selected=5, matched=2, base_bytes=70, diff_bytes=80, diff_only=2, missing_dumps=1)
            for name, status, counts, failed_modules in [
                ("libraries-0", "unchanged", full, 0),
                ("coreclr_tests-0", "partial", partial, 0),
                ("coreclr_tests-1", "partial", full, 4),
            ]:
                (root / f"WasmNativeDiffs-{name}.json").write_text(json.dumps({
                    "schema_version": 1, "status": status, "stages": dict(Liftoff=counts, TurboFan=counts),
                    "failed_modules": failed_modules,
                }), encoding="utf-8")
            output = io.StringIO()
            append_wasm_corpus_diffs(output, root)
            report = output.getvalue()
            self.assertIn("1/4 complete shards", report)
            self.assertIn("| Liftoff | 8/11 | 0 | 270 | 280 | +10 | 0 | 2 | 0 | 1 |", report)
            self.assertIn("coreclr_tests-0: not all functions matched", report)
            self.assertIn("coreclr_tests-1: 4 module pair(s) with comparison errors", report)
            self.assertIn("coreclr_tests-2: expected one result, found 0", report)

    def test_includes_bounded_example_for_changed_native_tier_even_at_equal_size(self):
        body = {"matched": 1, "selected": 1, "changed": 0, "base_bytes": 4, "diff_bytes": 4, "delta_bytes": 0}
        with tempfile.TemporaryDirectory() as directory:
            report = Path(directory) / "WasmNativeDiffs.json"
            report.write_text(json.dumps({
                "schema_version": 1, "status": "changed", "method": "Program.Target(int)", "v8": "V8 version test",
                "stages": {"Wasm": body, "Liftoff": body, "TurboFan": dict(body, changed=1)},
            }), encoding="utf-8")
            output = io.StringIO()
            append_wasm_native_diffs(output, directory)
            self.assertIn("Example diffs unavailable", output.getvalue())

            with zipfile.ZipFile(report.with_suffix(".zip"), "w") as archive:
                archive.writestr("TurboFan.diff", "--- base/TurboFan\n+++ diff/TurboFan\n@@ -1 +1 @@\n"
                                 "-0000 90 nop\n+0000 c3 ret\n" + " context\n" * 50 + "+omitted tail\n")
            output = io.StringIO()
            append_wasm_native_diffs(output, directory)
            summary = output.getvalue()
            self.assertIn("<summary>Example diffs</summary>", summary)
            self.assertIn("| TurboFan | 1/1 | 1 | 4 | 4 | +0 |", summary)
            self.assertIn("```diff\n--- base/TurboFan\n+++ diff/TurboFan\n@@ -1 +1 @@\n-0000 90 nop\n+0000 c3 ret\n", summary)
            self.assertIn("truncated", summary)
            self.assertNotIn("+omitted tail", summary)
            self.assertNotIn("**Liftoff**", summary)

    def test_wasm_only_change_does_not_require_a_native_example(self):
        body = {"matched": 1, "selected": 1, "changed": 0, "base_bytes": 4, "diff_bytes": 4, "delta_bytes": 0}
        with tempfile.TemporaryDirectory() as directory:
            (Path(directory) / "WasmNativeDiffs.json").write_text(json.dumps({
                "schema_version": 1, "status": "changed", "method": "Program.Target(int)", "v8": "V8 version test",
                "stages": {"Wasm": dict(body, changed=1, diff_bytes=3, delta_bytes=-1),
                           "Liftoff": body, "TurboFan": body},
            }), encoding="utf-8")
            output = io.StringIO()
            append_wasm_native_diffs(output, directory)
            self.assertIn("| Wasm | 1/1 | 1 | 4 | 3 | -1 |", output.getvalue())
            self.assertNotIn("Example diffs", output.getvalue())

    def test_missing_and_incomplete_results_are_not_reported_as_unchanged(self):
        with tempfile.TemporaryDirectory() as directory:
            output = io.StringIO()
            append_wasm_native_diffs(output, directory)
            self.assertIn("Comparison incomplete: expected one work-item result, found 0", output.getvalue())

            report = Path(directory) / "WasmNativeDiffs.json"
            report.write_text(json.dumps({"schema_version": 1, "status": "incomplete", "error": "Missing snapshot"}))
            output = io.StringIO()
            append_wasm_native_diffs(output, directory)
            self.assertIn("Comparison incomplete: Missing snapshot", output.getvalue())
            self.assertNotIn("Matched bodies", output.getvalue())

    def test_summary_enforces_default_wasm_coverage_but_keeps_partial_opt_in_results(self):
        scripts = Path(__file__).resolve().parent
        counts = dict(dict.fromkeys(COUNT_FIELDS, 0), selected=1, matched=1, base_bytes=4, diff_bytes=4)
        fixture_counts = dict(counts, delta_bytes=0)
        for fixture, corpus, strict, expected_exit in [
            (False, None, True, 1),
            (False, "unchanged", True, 1),
            (True, None, True, 1),
            (True, "partial", True, 1),
            (True, "partial", False, 0),
            (True, "changed", True, 0),
        ]:
            with self.subTest(fixture=fixture, corpus=corpus, strict=strict), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                if fixture:
                    (root / "WasmNativeDiffs.json").write_text(json.dumps({
                        "schema_version": 1, "status": "unchanged", "method": "Program.Target(int)", "v8": "V8 test",
                        "stages": dict.fromkeys(("Wasm", "Liftoff", "TurboFan"), fixture_counts),
                    }), encoding="utf-8")
                if corpus:
                    (root / "WasmNativeDiffShards.json").write_text('["coreclr_tests-11"]', encoding="utf-8")
                    corpus_counts = dict(counts, changed=int(corpus == "changed"))
                    (root / "WasmNativeDiffs-coreclr_tests-11.json").write_text(json.dumps({
                        "schema_version": 1, "status": corpus, "failed_modules": int(corpus == "partial"),
                        "stages": dict.fromkeys(("Liftoff", "TurboFan"), corpus_counts),
                    }), encoding="utf-8")
                command = [sys.executable, "-B", str(scripts / "superpmi_diffs_summarize.py"),
                           "-source_directory", str(scripts.parents[2]), "-diff_summary_dir", directory,
                           "-type", "asmdiffs", "-platform", "windows", "-arch", "x64", "--wasm-native-corpus"]
                if strict:
                    command.extend(["--wasm-native-diffs", "--require-complete-wasm-diffs"])
                result = subprocess.run(command, capture_output=True, text=True)
                self.assertEqual(expected_exit, result.returncode, result.stdout + result.stderr)
                self.assertIn("task.uploadsummary", result.stdout)
                if not fixture or corpus in (None, "partial"):
                    self.assertIn("Comparison incomplete", result.stdout)


if __name__ == "__main__":
    unittest.main()
