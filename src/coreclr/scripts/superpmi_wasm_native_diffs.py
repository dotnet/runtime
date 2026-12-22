# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import csv
import difflib
import hashlib
import json
import ntpath
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tempfile


SCRIPTS = Path(__file__).resolve().parent
REPO = (SCRIPTS / ".." / ".." / "..").resolve()
MODULE = "WasmNativeDiffsFixture"
METHOD = "Program.Target(int)"
SYMBOL = MODULE + "_Program__Target"
BEGIN = "WASM_NATIVE_DIFFS_BEGIN"
RESULT = "WASM_NATIVE_DIFFS_RESULT=42"
TIERS = {"Liftoff": ["--liftoff-only"], "TurboFan": ["--no-liftoff", "--no-wasm-tier-up"]}
COMMON_V8_FLAGS = ["--wasm-lazy-compilation", "--code-comments", "--log-code", "--prof-cpp", "--no-logfile-per-isolate"]
NATIVE_ROW = re.compile(r"^0x([0-9a-f]+)\s+([0-9a-f]+)\s+([0-9a-f]+)\s+(.+)$", re.I)
ABSOLUTE_BRANCH = re.compile(r"^((?:j[a-z]+|call)\s+)([0-9a-f]{12,16})(\s|$)", re.I)
MOVABS = re.compile(r"^(REX\.W movq (r\w+),)([0-9a-f]{16})$", re.I)
DISASSEMBLER_OFFSET = re.compile(r"\s+<[+-]0x[0-9a-f]+>$", re.I)
WASM_TABLE_COMMENT = re.compile(r"^\s*\[\s+- .*\bMacroAssembler::CallWasmCodePointer\(")


class ComparisonError(Exception):
    pass


def add_arguments(parser):
    parser.add_argument("-v8_path", type=Path, help="Path to a pinned Windows x64 d8 executable with disassembly enabled")
    parser.add_argument("-wasm_dis_path", type=Path, help="Path to Binaryen wasm-dis")
    parser.add_argument("-spmi_location", type=Path, help="Output root (defaults to SUPERPMI_CACHE_DIRECTORY or artifacts/spmi)")
    parser.add_argument("-base_jit_path", type=Path, help="Baseline Crossgen2 Wasm JIT")
    parser.add_argument("-diff_jit_path", type=Path, help="Candidate Crossgen2 Wasm JIT")
    parser.add_argument("-jitoption", action="append", default=[], help="JIT option (key=value) for both publishes; repeatable")
    parser.add_argument("-base_jit_option", action="append", default=[], help="Baseline-only JIT option (key=value); repeatable")
    parser.add_argument("-diff_jit_option", action="append", default=[], help="Candidate-only JIT option (key=value); repeatable")
    parser.add_argument("-runtime_pack_version", help="Matching .NET 12 Browser runtime, Wasm SDK and Crossgen2 pack version")
    parser.add_argument("-crossgen2_path", type=Path, help="Override the pack compiler with a complete Windows x64 Crossgen2 build")
    parser.add_argument("-dotnet_path", type=Path, default=REPO / ".dotnet" / "dotnet.exe", help="Path to dotnet with a compatible .NET 12 SDK")
    parser.add_argument("-base_publish", type=Path, help="Base snapshot directory from a previous run")
    parser.add_argument("-diff_publish", type=Path, help="Diff snapshot directory from a previous run")
    parser.add_argument("--publish_only", action="store_true", help="Prepare the two snapshots without running V8")


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def invoke(command, cwd, log, commands, environment=None, read_output=True, timeout=300):
    command = [str(arg) for arg in command]
    record = {"argv": command, "cwd": str(cwd), "log": str(log)}
    if environment:
        record["environment"] = environment
    commands.append(record)
    with log.open("wb") as stream:
        try:
            result = subprocess.run(command, cwd=cwd, env={**os.environ, **(environment or {})},
                                    stdout=stream, stderr=subprocess.STDOUT, timeout=timeout)
        except subprocess.TimeoutExpired as exc:
            raise ComparisonError(f"{command[0]} timed out after {timeout} seconds; see {log}") from exc
    if result.returncode:
        raise ComparisonError(f"{command[0]} exited with {result.returncode}; see {log}")
    if read_output:
        return log.read_text(encoding="utf-8", errors="replace")


def publish(args, fixture, snapshot, sdk_version, jit, options, commands):
    packages = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget" / "packages")).resolve()
    options = [option.replace("#", "=", 1) if "=" not in option else option for option in options]
    if any(not re.fullmatch(r"[A-Za-z0-9_]+=[^;\r\n]+", option) for option in options):
        raise ComparisonError("JIT options must be key=value (or key#value), without semicolons")
    version = args.runtime_pack_version
    environment = {"FixtureJitPath": str(jit), "FixtureJitOptions": ";".join("--codegenopt:" + option for option in options)}
    publish_dir = snapshot / "publish"
    command = [args.dotnet_path, "publish", "Fixture.csproj", "-c", "Release", "-o", publish_dir,
               f"-bl:{snapshot / 'publish.binlog'}", "-p:ImportDirectoryBuildProps=false",
               "-p:ImportDirectoryBuildTargets=false", f"-p:RestorePackagesPath={packages}",
               f"-p:RuntimeFrameworkVersion={version}"]
    expected_crossgen2 = packages / "microsoft.netcore.app.crossgen2.win-x64" / version / "tools" / "crossgen2.exe"
    if args.crossgen2_path:
        expected_crossgen2 = args.crossgen2_path.resolve()
        command.append(f"-p:FixtureCrossgen2Path={expected_crossgen2}")
    invoke(command, fixture, snapshot / "publish.log", commands, environment)

    intermediate = fixture / "obj" / "Release" / "net12.0"
    r2r = intermediate / "R2R"
    module = publish_dir / "wwwroot" / "_framework" / (MODULE + ".wasm")
    module_hash = sha256(module)
    if sha256(r2r / module.name) != module_hash:
        raise ComparisonError(f"Staged module does not match Crossgen2 output: {module}")
    symbols = snapshot / (MODULE + ".symbols")
    shutil.copyfile(r2r / symbols.name, symbols)
    crossgen2 = Path((intermediate / "FixtureCrossgen2Path.txt").read_text(encoding="utf-8-sig").strip())
    if crossgen2.resolve() != expected_crossgen2.resolve():
        raise ComparisonError(f"Expected {expected_crossgen2}, but the SDK resolved {crossgen2}")
    write_json(snapshot / "publish.json", {
        "schema_version": 1,
        "module_sha256": module_hash,
        "symbols_sha256": sha256(symbols),
        "app_il_sha256": sha256(intermediate / (MODULE + ".dll")),
        "browser_host_sha256": sha256(module.parent / "dotnet.native.wasm"),
        "browser_pack_version": version,
        "crossgen2_sha256": sha256(crossgen2),
        "sdk_version": sdk_version,
        "jit": str(jit),
        "jit_sha256": sha256(jit),
        "jit_options": options,
    })
    # Keep the same IL and compilation paths but force Crossgen2 to run again for the other JIT.
    r2r.rename(snapshot / "crossgen2")


def load_snapshot(snapshot):
    manifest = json.loads((snapshot / "publish.json").read_text(encoding="utf-8"))
    if not isinstance(manifest, dict) or manifest.get("schema_version") != 1:
        raise ComparisonError(f"Unsupported publish snapshot: {snapshot}")
    module = snapshot / "publish" / "wwwroot" / "_framework" / (MODULE + ".wasm")
    symbols = snapshot / (MODULE + ".symbols")
    for path, key in [(module, "module_sha256"), (symbols, "symbols_sha256"),
                      (module.parent / "dotnet.native.wasm", "browser_host_sha256")]:
        if sha256(path) != manifest[key]:
            raise ComparisonError(f"Snapshot hash mismatch: {path}")
    indices = [line.partition(":")[0] for line in symbols.read_text(encoding="utf-8").splitlines()
               if line.partition(":")[2] == SYMBOL]
    if len(indices) != 1 or not indices[0].isdecimal():
        raise ComparisonError(f"Expected one function index for {SYMBOL} in {symbols}, found {indices}")
    return module, int(indices[0]), manifest


def read_u32(data, offset):
    value = 0
    for shift in range(0, 35, 7):
        if offset >= len(data):
            raise ComparisonError("Truncated Wasm unsigned LEB128")
        byte = data[offset]
        offset += 1
        value |= (byte & 127) << shift
        if byte < 128 and value <= 0xffffffff:
            return value, offset
    raise ComparisonError("Invalid Wasm unsigned LEB128")


def wasm_body(data, index):
    if data[:8] != b"\0asm\x01\0\0\0":
        raise ComparisonError("Expected a Wasm binary")
    offset = 8
    while offset < len(data):
        section_id = data[offset]
        size, offset = read_u32(data, offset + 1)
        end = offset + size
        if end > len(data):
            raise ComparisonError("Truncated Wasm section")
        if section_id == 10:
            code = data[offset:end]
            count, offset = read_u32(code, 0)
            if index >= count:
                raise ComparisonError(f"Wasm function index {index} is outside the code section")
            for _ in range(index + 1):
                length, offset = read_u32(code, offset)
                start = offset
                offset += length
                if offset > len(code):
                    raise ComparisonError("Truncated Wasm function body")
            return code[start:offset]
        offset = end
    raise ComparisonError("Missing Wasm code section")


def capture_wasm(args, module, index, output, commands):
    wat = invoke([args.wasm_dis_path, module], output, output / "module.wat", commands)
    # In this fixture function indices are code-section ordinals: it has no function imports.
    if re.search(r'(?m)^ \(import .* \(func\b', wat):
        raise ComparisonError(f"Unexpected function imports in {module}")
    functions = re.findall(rf"(?m)^ \(func \${SYMBOL}(?=[\s)])[\s\S]*?^ \)$", wat)
    if len(functions) != 1:
        raise ComparisonError(f"Expected one named Wasm body for {SYMBOL} in {module}")
    text = functions[0] + "\n"
    body = wasm_body(module.read_bytes(), index)
    (output / "Wasm.wat").write_text(text, encoding="utf-8")
    return len(body), text, body


def read_library_ranges(path):
    with path.open(encoding="utf-8") as stream:
        ranges = [(int(start, 16), int(end, 16), ntpath.basename(library).lower())
                  for _, library, start, end, _ in csv.reader(
                      line for line in stream if line.startswith("shared-library,"))]
    if not ranges:
        raise ComparisonError(f"No loaded-library address ranges in {path}")
    return ranges


def parse_native(log, index, tier, libraries=()):
    lines = log.splitlines()
    if lines.count(BEGIN) != 1 or lines.count(RESULT) != 1 or lines.index(BEGIN) >= lines.index(RESULT):
        raise ComparisonError("Missing or out-of-order managed execution markers")
    starts = [i for i, line in enumerate(lines) if line == f"name: {SYMBOL}"]
    if len(starts) != 1:
        raise ComparisonError(f"Expected one {SYMBOL} dump, found {len(starts)}")
    start = starts[0]
    if not lines.index(BEGIN) < start < lines.index(RESULT):
        raise ComparisonError("Target dump did not occur on the first managed call")
    end = next((i for i in range(start + 1, lines.index(RESULT)) if lines[i].startswith("---")), None)
    if end is None or lines[end] != "--- End code ---":
        raise ComparisonError("Truncated target dump")
    return normalize_native_block(lines[start:end], index, tier, libraries)


def normalize_native_block(block, index, tier, libraries, jump_target=None):
    if block[1:2] != [f"index: {index}"] or f"compiler: {tier}" not in block:
        raise ComparisonError(f"Expected function index {index} and tier {tier}")
    sizes = re.findall(r"(?m)^Instructions \(size = (\d+)\)$", "\n".join(block))
    external_refs = {int(address, 16) for address in re.findall(r"(?m)^0x([0-9a-f]+)\s+external reference\b", "\n".join(block))}
    rows = []
    for i, line in enumerate(block):
        row = NATIVE_ROW.fullmatch(line)
        if row:
            address, offset, encoded, instruction = row.groups()
            # V8 can mistake an immediate for an address and print an offset into the code space.
            rows.append((address, offset, encoded, DISASSEMBLER_OFFSET.sub("", instruction),
                         i > 0 and WASM_TABLE_COMMENT.match(block[i - 1]) is not None))
    instructions = []
    for i, (address, offset, encoded, instruction, wasm_table) in enumerate(rows):
        body_start = int(address, 16) - int(offset, 16)
        branch = ABSOLUTE_BRANCH.match(instruction)
        if branch:
            target = int(branch[2], 16)
            if jump_target and instruction.endswith(" (jump table)") and encoded[:2] in ("e8", "e9") and len(encoded) == 10:
                instruction = f"{branch[1]}<{jump_target(target)}>"
                encoded = encoded[:2] + "????????"
            else:
                instruction = f"{branch[1]}<body{target - body_start:+#x}>{branch[3]}{instruction[branch.end():]}"
        mov = MOVABS.fullmatch(instruction)
        if mov and len(encoded) == 20 and int.from_bytes(bytes.fromhex(encoded[-16:]), "little") == int(mov[3], 16):
            target = int(mov[3], 16)
            symbolic_target = None
            # The first instruction in V8's annotated x64 helper loads the process-wide table base.
            if wasm_table and mov[2] == "r10":
                symbolic_target = "wasm_code_pointer_table"
            # Liftoff doesn't always record a relocation for loads immediately used by a register call.
            elif int(address, 16) + 2 in external_refs or (i + 1 < len(rows) and rows[i + 1][3] == f"call {mov[2]}"):
                image_targets = {(name, target - start) for start, end, name in libraries if start <= target < end}
                if len(image_targets) == 1:
                    name, rva = image_targets.pop()
                    symbolic_target = f"{name}+{rva:#x}"
            if symbolic_target is not None:
                instruction = f"{mov[1]}<{symbolic_target}>"
                encoded = encoded[:-16] + "????????????????"
        instructions.append(f"{offset:>5}  {encoded:<24} {instruction}")
    if len(sizes) != 1 or not instructions:
        raise ComparisonError("Missing native disassembly or instruction size")
    return int(sizes[0]), "\n".join(instructions) + "\n"


def capture_native(args, module, index, tier, output, commands):
    log_path = output / f"{tier}.log"
    code_log = output / f"{tier}.v8.log"
    log = invoke([args.v8_path, *COMMON_V8_FLAGS, *TIERS[tier], f"--logfile={code_log}",
                  f"--print-wasm-code-function-index={index}", "./main.mjs", "--", "21"],
                 module.parent.parent, log_path, commands)
    try:
        size, text = parse_native(log, index, tier, read_library_ranges(code_log))
    except ComparisonError as exc:
        raise ComparisonError(f"{exc}; see {log_path}") from exc
    (output / f"{tier}.dasm").write_text(text, encoding="utf-8")
    return size, text, None


def compare(args):
    output = None
    commands = []
    try:
        if sys.platform != "win32" or platform.machine().lower() not in ("amd64", "x86_64"):
            raise ComparisonError("wasm-native-diffs currently requires a Windows x64 host")
        reuse = args.base_publish is not None or args.diff_publish is not None
        jit_options = args.jitoption or args.base_jit_option or args.diff_jit_option
        if reuse:
            if not (args.base_publish and args.diff_publish) or args.base_jit_path or args.diff_jit_path or args.runtime_pack_version or args.crossgen2_path or jit_options or args.publish_only:
                raise ComparisonError("Specify both publish snapshots, without JIT or pack inputs")
        elif not (args.base_jit_path and args.diff_jit_path and args.runtime_pack_version):
            raise ComparisonError("Publishing requires both JIT paths and -runtime_pack_version")
        elif any(not path.is_file() for path in (args.base_jit_path, args.diff_jit_path, args.dotnet_path)):
            raise ComparisonError("Both JIT paths and -dotnet_path must point to existing files")
        elif args.crossgen2_path and (not args.crossgen2_path.is_file() or
                                      not args.crossgen2_path.with_name("jitinterface_x64.dll").is_file()):
            raise ComparisonError("-crossgen2_path must point to an existing compiler alongside jitinterface_x64.dll")
        args.dotnet_path = args.dotnet_path.resolve()
        if not args.publish_only:
            if not args.v8_path or args.v8_path.suffix.lower() != ".exe" or not args.v8_path.is_file():
                raise ComparisonError("-v8_path must point to a native d8 executable, not a launcher script")
            if not args.wasm_dis_path or not args.wasm_dis_path.is_file():
                raise ComparisonError("-wasm_dis_path must point to an existing wasm-dis executable")
            args.v8_path = args.v8_path.resolve()
            args.wasm_dis_path = args.wasm_dis_path.resolve()

        root = (args.spmi_location or Path(os.environ.get("SUPERPMI_CACHE_DIRECTORY", REPO / "artifacts" / "spmi"))).resolve()
        root.mkdir(parents=True, exist_ok=True)
        output = Path(tempfile.mkdtemp(prefix="wasm-native-diffs.", dir=root))
        print(f"Browser Wasm native diff output: {output}", flush=True)
        if not args.publish_only:
            version = invoke([args.v8_path, "--version"], output, output / "v8-version.log", commands).strip()
            help_text = invoke([args.v8_path, "--help"], output, output / "v8-help.log", commands)
            required_flags = ("print-wasm-code-function-index", "wasm-lazy-compilation", "liftoff-only", "liftoff",
                              "wasm-tier-up", "log-code", "prof-cpp", "logfile", "logfile-per-isolate")
            if any(not re.search(rf"(?m)^\s+--{flag}(?=\s|$)", help_text) for flag in required_flags):
                raise ComparisonError("d8 does not advertise the required Wasm disassembly and tier flags")

        labels = ("base", "diff")
        for label in labels:
            (output / label).mkdir()
        if reuse:
            snapshots = [args.base_publish.resolve(), args.diff_publish.resolve()]
        else:
            fixture = output / "fixture"
            shutil.copytree(SCRIPTS / "wasm-native-diffs", fixture)
            shutil.copyfile(REPO / "global.json", fixture / "global.json")
            shutil.copyfile(REPO / "NuGet.Config", fixture / "NuGet.Config")
            sdk_version = invoke([args.dotnet_path, "--version"], fixture, output / "sdk-version.log", commands).strip()
            snapshots = [output / label for label in labels]
            for snapshot, jit, options in zip(snapshots, (args.base_jit_path, args.diff_jit_path),
                                              (args.base_jit_option, args.diff_jit_option)):
                publish(args, fixture, snapshot, sdk_version, jit.resolve(), args.jitoption + options, commands)
        base, diff = (load_snapshot(snapshot) for snapshot in snapshots)
        for key in ("app_il_sha256", "crossgen2_sha256", "browser_host_sha256", "browser_pack_version", "sdk_version"):
            if base[2][key] != diff[2][key]:
                raise ComparisonError(f"Publish snapshots disagree on {key}")
        if args.publish_only:
            return 0

        sides = []
        for label, (module, index, _) in zip(labels, (base, diff)):
            side = output / label
            results = {"Wasm": capture_wasm(args, module, index, side, commands)}
            for tier in TIERS:
                results[tier] = capture_native(args, module, index, tier, side, commands)
            sides.append(results)
        stages = {}
        markdown = ["# Browser/Wasm -> V8 x64", "", f"`{METHOD}` ({version}); **1/1 matched per stage**.", "",
                    "| Stage | Changed bodies | Base bytes | Diff bytes | Delta | Disassembly |",
                    "| --- | ---: | ---: | ---: | ---: | --- |"]
        for stage in sides[0]:
            a_size, a_code, a_body = sides[0][stage]
            b_size, b_code, b_body = sides[1][stage]
            changed = (a_size, a_code, a_body) != (b_size, b_code, b_body)
            stages[stage] = {"selected": 1, "matched": 1, "changed": int(changed), "base_bytes": a_size,
                             "diff_bytes": b_size, "delta_bytes": b_size - a_size}
            suffix = "wat" if stage == "Wasm" else "dasm"
            links = f"[base](base/{stage}.{suffix}), [diff](diff/{stage}.{suffix})"
            if changed:
                delta = list(difflib.unified_diff(a_code.splitlines(), b_code.splitlines(), f"base/{stage}", f"diff/{stage}", lineterm=""))
                if not delta and stage == "Wasm":
                    delta = list(difflib.unified_diff([a_body.hex()], [b_body.hex()], "base/Wasm bytes", "diff/Wasm bytes", lineterm=""))
                (output / f"{stage}.diff").write_text("\n".join(delta) + "\n", encoding="utf-8")
                links += f", [patch]({stage}.diff)"
            markdown.append(f"| {stage} | {int(changed)} | {a_size} | {b_size} | {b_size - a_size:+} | {links} |")
        markdown += ["", "Wasm bytes include locals. Native byte counts are V8's reported instruction sizes, not performance measurements.",
                     "", "See [commands.json](commands.json) for exact arguments and working directories."]
        (output / "summary.md").write_text("\n".join(markdown) + "\n", encoding="utf-8")
        write_json(output / "result.json", {
            "schema_version": 1, "status": "changed" if any(stage["changed"] for stage in stages.values()) else "unchanged",
            "method": METHOD, "module": MODULE, "v8": version, "host": "windows-x64", "target": "browser-wasm",
            "common_v8_flags": COMMON_V8_FLAGS, "tier_flags": TIERS, "stages": stages,
            "base": {**base[2], "function_index": base[1], "snapshot": str(snapshots[0])},
            "diff": {**diff[2], "function_index": diff[1], "snapshot": str(snapshots[1])},
        })
        print("\n".join(markdown))
        return 0
    except (ComparisonError, OSError, ValueError, KeyError) as exc:
        if output:
            write_json(output / "result.json", {"schema_version": 1, "status": "incomplete", "error": str(exc)})
        print(f"Error: {exc}", file=sys.stderr)
        return 1
    finally:
        if output:
            write_json(output / "commands.json", commands)
