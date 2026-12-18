# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from collections import Counter
import difflib
from itertools import islice
import json
import os
from pathlib import Path
import platform
import re
import sys
import tempfile

from jitutil import crossgen2_collection_args, get_assembly_simple_name, is_managed_assembly
from superpmi_wasm_native_diff_summary import NATIVE_EXAMPLE_LINES
from superpmi_wasm_native_diffs import (COMMON_V8_FLAGS, REPO, TIERS, ComparisonError, invoke,
                                      normalize_native_block, read_library_ranges, sha256, write_json)


EAGER_FLAGS = [flag for flag in COMMON_V8_FLAGS if flag != "--wasm-lazy-compilation"]
# Concurrent heap traces can interrupt disassembly lines on stdout.
EAGER_FLAGS += ["--no-wasm-lazy-compilation", "--print-wasm-code", "--trace-wasm-native-heap", "--single-threaded"]
COUNT_FIELDS = ("selected", "matched", "changed", "base_bytes", "diff_bytes", "base_only", "diff_only", "ambiguous", "missing_dumps")
CORPUS_PROCESS_TIMEOUT = 30 * 60
# BuiltinLookup::BuiltinCount() in the pinned Windows x64 debug build includes the Intl slot.
FAR_BUILTIN_SLOTS = 156


def add_arguments(parser):
    parser.add_argument("-collection_partition", type=Path, action="append", default=[],
                        help="A staged Browser SuperPMI partition (its binaries directory); repeatable")
    parser.add_argument("-crossgen2_reference_directory", type=Path)
    parser.add_argument("--crossgen2_composite", action="store_true", help="Compile each partition in its own composite version bubble")
    parser.add_argument("-crossgen2_path", type=Path)
    parser.add_argument("-base_jit_path", type=Path)
    parser.add_argument("-diff_jit_path", type=Path)
    for side in ("base", "diff"):
        parser.add_argument(f"-{side}_jit_option", action="append", default=[])
    parser.add_argument("--publish_only", action="store_true", help="Prepare the pair of module sets without running V8")
    parser.add_argument("-modules", type=Path, help="Reuse a previously prepared corpus output directory")
    parser.add_argument("-collected_modules", type=Path, help="Compare V8 builds using the same extracted collection modules")
    parser.add_argument("-v8_path", type=Path)
    parser.add_argument("-diff_v8_path", type=Path, help="Second Windows x64 debug d8 build for -collected_modules")
    parser.add_argument("-spmi_location", type=Path)


def managed_inputs(directory, recursive):
    candidates = directory.rglob("*") if recursive else directory.iterdir()
    return [path for path in sorted(candidates) if path.suffix in (".dll", ".exe")
            and path.parent.name.lower() != "aotsdk" and is_managed_assembly(path)]


def prepare(args, output, commands):
    compiler, base_jit, diff_jit = [path.resolve() for path in (args.crossgen2_path, args.base_jit_path, args.diff_jit_path)]
    references = args.crossgen2_reference_directory.resolve()
    if not all(path.is_file() for path in (compiler, base_jit, diff_jit)) or not references.is_dir():
        raise ComparisonError("Crossgen2, both JITs and the reference directory must exist")
    reference_assemblies = managed_inputs(references, False)
    if not reference_assemblies:
        raise ComparisonError(f"No managed references in {references}")

    manifest = {"schema_version": 1, "compiler_sha256": sha256(compiler), "modules": [],
                "jit_sha256": {"base": sha256(base_jit), "diff": sha256(diff_jit)}}
    for partition_number, partition in enumerate(args.collection_partition):
        partition = partition.resolve()
        inputs = managed_inputs(partition, True)
        if not inputs:
            raise ComparisonError(f"No managed inputs in collection partition {partition}")
        if args.crossgen2_composite and len({get_assembly_simple_name(path) for path in inputs}) != len(inputs):
            raise ComparisonError(f"Duplicate assembly simple names in composite partition {partition}")
        groups = [inputs] if args.crossgen2_composite else [[path] for path in inputs]
        for group in groups:
            module_id = str(len(manifest["modules"]))
            name = "composite" if args.crossgen2_composite else group[0].stem
            entry = {"id": module_id, "name": name, "partition": partition_number,
                     "assemblies": [str(path.relative_to(partition)) for path in group]}
            for side, jit in (("base", base_jit), ("diff", diff_jit)):
                directory = output / side / module_id
                directory.mkdir(parents=True)
                module = directory / (name + ".wasm")
                options = [option.replace("#", "=", 1) if "=" not in option else option
                           for option in getattr(args, side + "_jit_option")]
                if any(not re.fullmatch(r"[A-Za-z0-9_]+=[^;\r\n]+", option) for option in options):
                    raise ComparisonError("JIT options must be key=value (or key#value), without semicolons")
                rsp = directory / "crossgen2.rsp"
                arguments = crossgen2_collection_args(
                    [str(path) for path in group], str(references),
                    [str(path) for path in reference_assemblies] if args.crossgen2_composite else None, True)
                arguments += [f"-o:{module}", f"--jitpath:{jit}", "--targetarch:wasm", "--targetos:browser",
                              "--obj-format:wasm", "--parallelism:1", "--wasm-debug-info=all",
                              "--codegenopt:EnableExtraSuperPmiQueries=1", "--codegenopt:TieredCompilation=0"]
                arguments += [f"--codegenopt:{option}" for option in options]
                rsp.write_text("\n".join(arguments) + "\n", encoding="utf-8")
                try:
                    invoke([compiler, "@" + str(rsp)], directory, directory / "crossgen2.log", commands,
                           read_output=False, timeout=CORPUS_PROCESS_TIMEOUT)
                    # The other composite outputs are WebCIL forwarding stubs, not compiled assemblies.
                    entry[side] = {"module_sha256": sha256(module), "symbols_sha256": sha256(module.with_suffix(".symbols"))}
                except (ComparisonError, OSError) as error:
                    entry[side] = {"error": str(error)}
                    print(f"{side}: {name}: {error}", file=sys.stderr)
            manifest["modules"].append(entry)
    write_json(output / "modules.json", manifest)


def load_symbols(module, hashes):
    symbols = module.with_suffix(".symbols")
    if sha256(module) != hashes["module_sha256"] or sha256(symbols) != hashes["symbols_sha256"]:
        raise ComparisonError(f"Module or symbol map hash mismatch: {module}")
    result = {}
    for line in symbols.read_text(encoding="utf-8").splitlines():
        index, separator, name = line.partition(":")
        if not separator or not index.isdecimal() or not name or int(index) in result:
            raise ComparisonError(f"Invalid or duplicate function index in {symbols}: {line}")
        result[int(index)] = name
    if not result:
        raise ComparisonError(f"Empty symbol map: {symbols}")
    return result


def index_dumps(log, symbols, tier):
    """ Index V8's raw code blocks without holding an entire module's disassembly in memory. """
    offsets = {}
    reservations = []
    with log.open("rb") as stream:
        while line := stream.readline():
            if line.startswith(b"VMem alloc:"):
                reservation = re.fullmatch(rb"VMem alloc: 0x([0-9a-f]+):0x([0-9a-f]+) \(\d+\)\s*", line)
                if not reservation:
                    raise ComparisonError(f"Unrecognized native heap reservation in {log}")
                reservations.append((int(reservation[1], 16), int(reservation[2], 16), []))
            elif reservations and line.startswith(b"Code alloc for ") and len(reservations[-1][2]) < 3:
                allocation = re.fullmatch(rb"Code alloc for \w+: 0x([0-9a-f]+),\+(\d+)\s*", line)
                if not allocation:
                    raise ComparisonError(f"Unrecognized native heap trace in {log}")
                reservations[-1][2].append((int(allocation[1], 16), int(allocation[2])))
            if line.rstrip() != b"--- WebAssembly code ---":
                continue
            start = stream.tell()
            name = stream.readline().decode("utf-8").rstrip("\r\n")
            index_prefix, _, index = stream.readline().rstrip().partition(b": ")
            kind = stream.readline().rstrip()
            if kind != b"kind: wasm function":
                continue
            if index_prefix != b"index" or not index.isdigit() or name != f"name: {symbols.get(int(index))}":
                raise ComparisonError(f"Unexpected function in {log}: {name}, index {index!r}")
            index = int(index)
            if stream.readline().rstrip() != f"compiler: {tier}".encode():
                raise ComparisonError(f"Unexpected tier for function {index} in {log}")
            if index in offsets:
                raise ComparisonError(f"Duplicate dump for function {index} in {log}")
            while line := stream.readline():
                if line.rstrip() == b"--- End code ---":
                    offsets[index] = (start, stream.tell() - len(line) - start)
                    break
                if line.startswith(b"---"):
                    break
            if index not in offsets:
                raise ComparisonError(f"Truncated dump for function {index} in {log}")
    return offsets, jump_table_targets(reservations, symbols, log)


def jump_table_targets(reservations, symbols, log):
    # V8 16.0.141 allocates an optional Win64 unwind page, the near table, then
    # the far table. The first table has one 8-byte slot per defined function.
    # https://github.com/v8/v8/blob/16.0.141/src/wasm/wasm-code-manager.cc
    n = len(symbols)
    if sorted(symbols) != list(range(n)):
        raise ComparisonError(f"Expected contiguous WebCIL function definitions in {log}")
    near_size = (8 * n + 63) & ~63
    far_size = (16 * (n + FAR_BUILTIN_SLOTS) + 63) & ~63

    tables = []
    for ordinal, (start, end, allocations) in enumerate(reservations):
        if allocations and allocations[0] == (start, 4096):
            start += 4096
            allocations = allocations[1:]
        far = start + near_size
        if allocations[:2] == [(start, near_size), (far, far_size)] and far + far_size <= end:
            tables.append((start, far))
        elif ordinal == 0:
            raise ComparisonError(f"Cannot identify V8's initial jump tables in {log}")
    if not tables:
        raise ComparisonError(f"No V8 jump table reservations in {log}")

    def lookup(address):
        for near, far in tables:
            if near <= address < near + 8 * n and (address - near) % 8 == 0:
                return symbols[(address - near) // 8]
            if far <= address < far + 16 * FAR_BUILTIN_SLOTS and (address - far) % 16 == 0:
                return f"wasm-stub-slot:{(address - far) // 16}"
        raise ComparisonError(f"Unknown V8 jump table target {address:#x} in {log}")

    return lookup


def read_dump(stream, offsets, index, tier, ranges, jump_target):
    start, length = offsets[index]
    stream.seek(start)
    return normalize_native_block(stream.read(length).decode("utf-8").splitlines(), index, tier, ranges, jump_target)


def compare_tier(engines, directory, modules, symbols, tier, patch, commands):
    totals = Counter(dict.fromkeys(COUNT_FIELDS, 0))
    names = [Counter(side.values()) for side in symbols]
    functions = [{name: index for index, name in side.items() if count[name] == 1}
                 for side, count in zip(symbols, names)]
    logs, ranges, offsets, jump_targets = [], [], [], []
    for label, engine, module, expected in zip(("base", "diff"), engines, modules, symbols):
        log = directory / f"{label}-{tier}.log"
        code_log = directory / f"{label}-{tier}.v8.log"
        script = f"new WebAssembly.Module(readbuffer({json.dumps(str(module))}));"
        invoke([engine, *EAGER_FLAGS, *TIERS[tier], f"--logfile={code_log}", "-e", script],
               directory, log, commands, read_output=False, timeout=CORPUS_PROCESS_TIMEOUT)
        logs.append(log)
        ranges.append(read_library_ranges(code_log))
        index, jump_target = index_dumps(log, expected, tier)
        offsets.append(index)
        jump_targets.append(jump_target)

    with logs[0].open("rb") as base, logs[1].open("rb") as diff:
        for name in sorted(names[0].keys() | names[1].keys()):
            totals["selected"] += max(names[0][name], names[1][name])
            if names[0][name] > 1 or names[1][name] > 1:
                totals["ambiguous"] += max(names[0][name], names[1][name])
                continue
            if name not in functions[1]:
                totals["base_only"] += 1
                continue
            if name not in functions[0]:
                totals["diff_only"] += 1
                continue
            a, b = functions[0][name], functions[1][name]
            if a not in offsets[0] or b not in offsets[1]:
                totals["missing_dumps"] += 1
                continue
            a_size, a_code = read_dump(base, offsets[0], a, tier, ranges[0], jump_targets[0])
            b_size, b_code = read_dump(diff, offsets[1], b, tier, ranges[1], jump_targets[1])
            totals.update(matched=1, base_bytes=a_size, diff_bytes=b_size)
            if (a_size, a_code) != (b_size, b_code):
                totals["changed"] += 1
                before = [f"Instruction bytes: {a_size}", *a_code.splitlines()]
                after = [f"Instruction bytes: {b_size}", *b_code.splitlines()]
                patch.writelines(difflib.unified_diff(
                    [line + "\n" for line in before], [line + "\n" for line in after],
                    f"base/{directory.name}/{name}", f"diff/{directory.name}/{name}"))
    if not totals["missing_dumps"]:
        for log in logs:
            log.unlink()
            log.with_suffix(".v8.log").unlink()
    return totals


def compare(args):
    output = None
    commands = []
    try:
        if sys.platform != "win32" or platform.machine().lower() not in ("amd64", "x86_64"):
            raise ComparisonError("wasm-native-corpus currently requires a Windows x64 host")
        build_inputs = (args.crossgen2_path, args.crossgen2_reference_directory, args.base_jit_path, args.diff_jit_path)
        collected = args.collected_modules
        if (args.modules and collected) or bool(args.diff_v8_path) != bool(collected):
            raise ComparisonError("-collected_modules requires -diff_v8_path and cannot be combined with -modules")
        if args.modules or collected:
            if any(build_inputs) or args.collection_partition or args.crossgen2_composite or args.publish_only or args.base_jit_option or args.diff_jit_option:
                raise ComparisonError("Existing modules cannot be combined with Crossgen2 inputs or options")
        elif not all(build_inputs) or not args.collection_partition:
            raise ComparisonError("Preparing modules requires Crossgen2, both JITs, references and at least one collection partition")
        engines = (args.v8_path, args.diff_v8_path or args.v8_path)
        if not args.publish_only and not all(path and path.suffix.lower() == ".exe" and path.is_file() for path in engines):
            raise ComparisonError("V8 paths must point to native d8 executables")

        root = (args.spmi_location or Path(os.environ.get("SUPERPMI_CACHE_DIRECTORY", REPO / "artifacts" / "spmi"))).resolve()
        root.mkdir(parents=True, exist_ok=True)
        output = Path(tempfile.mkdtemp(prefix="wasm-native-corpus.", dir=root))
        print(f"Browser Wasm native corpus output: {output}", flush=True)
        if not (args.modules or collected):
            prepare(args, output, commands)

        snapshot = (args.modules or collected or output).resolve()
        manifest = json.loads((snapshot / "modules.json").read_text(encoding="utf-8"))
        if manifest["schema_version"] != 1 or not manifest["modules"]:
            raise ComparisonError(f"Unsupported or empty corpus snapshot: {snapshot}")
        if args.publish_only:
            return int(any("error" in entry[side] for entry in manifest["modules"] for side in ("base", "diff")))
        engines = tuple(path.resolve() for path in engines)
        version = invoke([engines[0], "--version"], output, output / "v8-version.log", commands).strip()
        diff_version = (invoke([engines[1], "--version"], output, output / "v8-diff-version.log", commands).strip()
                        if collected else version)
        if version != "V8 version 16.0.141" or diff_version != version:
            raise ComparisonError(f"The corpus comparison requires the V8 16.0.141 dump layout, found {version} and {diff_version}")
        totals = {tier: Counter(dict.fromkeys(COUNT_FIELDS, 0)) for tier in TIERS}
        results = []
        failed_modules = 0
        for ordinal, entry in enumerate(manifest["modules"]):
            module_id, name = entry["id"], entry["name"]
            if module_id != str(ordinal) or Path(name).name != name or ":" in name:
                raise ComparisonError(f"Invalid module selector in {snapshot}: {module_id}/{name}")
            result = {"id": module_id, "name": name, "stages": {}}
            if collected:
                result.update(assemblies=[entry["assembly"]])
                sides = (entry, entry)
                modules = [snapshot / module_id / (name + ".wasm")] * 2
            else:
                result.update(partition=entry["partition"], assemblies=entry["assemblies"])
                sides = (entry["base"], entry["diff"])
                modules = [snapshot / label / module_id / (name + ".wasm") for label in ("base", "diff")]
            results.append(result)
            errors = {label: side["error"] for label, side in zip(("base", "diff"), sides) if "error" in side}
            if errors:
                result["errors"] = errors
                failed_modules += 1
                continue
            try:
                symbols = [load_symbols(module, side) for module, side in zip(modules, sides)]
            except (ComparisonError, OSError, ValueError, KeyError) as error:
                result["errors"] = {"symbols": str(error)}
                failed_modules += 1
                print(f"{name}: {error}", file=sys.stderr)
                continue
            directory = output / "captures" / module_id
            directory.mkdir(parents=True)
            print(f"Comparing module {module_id}: {name}", flush=True)
            for tier in TIERS:
                module_patch = directory / f"{tier}.diff"
                try:
                    with module_patch.open("w", encoding="utf-8") as patch:
                        summary = compare_tier(engines, directory, modules, symbols, tier, patch, commands)
                except (ComparisonError, OSError, ValueError) as error:
                    errors[tier] = str(error)
                    print(f"{name}, {tier}: {error}", file=sys.stderr)
                    continue
                totals[tier].update(summary)
                result["stages"][tier] = summary
                example = output / module_patch.name
                if summary["changed"] and not example.exists():
                    with module_patch.open(encoding="utf-8") as source, example.open("w", encoding="utf-8") as target:
                        target.writelines(islice(source, NATIVE_EXAMPLE_LINES + 1))
                if not summary["changed"]:
                    module_patch.unlink()
            if errors:
                result["errors"] = errors
                failed_modules += 1
        partial = failed_modules > 0 or any(data["selected"] != data["matched"] for data in totals.values())
        changed = any(data["changed"] for data in totals.values())
        for tier, data in totals.items():
            data["delta_bytes"] = data["diff_bytes"] - data["base_bytes"]
            print(f"{tier}: {data['matched']}/{data['selected']} matched, {data['changed']} changed, "
                  f"{data['delta_bytes']:+} bytes across matched bodies")
        report = {
            "schema_version": 1, "status": "partial" if partial else ("changed" if changed else "unchanged"),
            "method": f"Compile-only corpus ({len(results)} module pairs)", "v8": version,
            "stages": totals, "modules": results, "failed_modules": failed_modules, "eager_v8_flags": EAGER_FLAGS,
        }
        if collected:
            report["method"] = f"V8 build comparison ({len(results)} identical input modules)"
            report["v8_sha256"] = {side: sha256(engine) for side, engine in zip(("base", "diff"), engines)}
        write_json(output / "result.json", report)
        if partial:
            print("Incomplete coverage; see result.json for unmatched or missing functions.", file=sys.stderr)
            return 1
        return 0
    except (ComparisonError, OSError, ValueError, KeyError) as error:
        if output:
            write_json(output / "result.json", {"schema_version": 1, "status": "incomplete", "error": str(error)})
        print(f"Error: {error}", file=sys.stderr)
        return 1
    finally:
        if output:
            write_json(output / "commands.json", commands)
