# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import html
from itertools import islice
import json
from pathlib import Path
import re
import zipfile

NATIVE_EXAMPLE_LINES = 40


def append_wasm_native_diffs(output, directory):
    output.write("\n## Browser/Wasm -> V8 x64 (experimental)\n\n")
    reports = list(Path(directory).rglob("WasmNativeDiffs.json"))
    if len(reports) != 1:
        output.write(f"Comparison incomplete: expected one work-item result, found {len(reports)}. Check the preparation and Helix logs.\n")
        return False
    try:
        result = json.loads(reports[0].read_text(encoding="utf-8"))
        if result["schema_version"] != 1:
            raise ValueError("Unsupported result schema")
        if result["status"] == "incomplete":
            output.write(f"Comparison incomplete: {html.escape(str(result['error']))}\n")
            return False
        if result["status"] not in ("changed", "unchanged"):
            raise ValueError("Unknown comparison status")
        method, v8 = result["method"], result["v8"]
        rows = []
        changed_tiers = []
        for stage in ("Wasm", "Liftoff", "TurboFan"):
            data = result["stages"][stage]
            if data["matched"] != 1 or data["selected"] != 1:
                raise ValueError(f"{stage} did not match the fixture method")
            rows.append(f"| {stage} | {data['matched']}/{data['selected']} | {data['changed']} | "
                        f"{data['base_bytes']} | {data['diff_bytes']} | {data['delta_bytes']:+} |")
            if stage != "Wasm" and data["changed"]:
                changed_tiers.append(stage)
    except (OSError, KeyError, TypeError, ValueError) as error:
        output.write(f"Comparison incomplete: cannot read the work-item result ({html.escape(str(error))}).\n")
        return False
    output.write(f"`{method}` ({v8})\n\n")
    output.write("| Stage | Matched bodies | Changed bodies | Base bytes | Diff bytes | Delta |\n")
    output.write("| --- | ---: | ---: | ---: | ---: | ---: |\n")
    output.write("\n".join(rows) + "\n\n")
    if changed_tiers:
        append_wasm_native_examples(output, {tier: reports[0].with_suffix(".zip") for tier in changed_tiers})
    output.write("See `WasmNativeDiffs.zip` in the SuperPMI diffs artifact for raw and normalized disassembly, patches, and invocation details. Byte counts are not performance measurements.\n")
    return True


def append_wasm_corpus_diffs(output, directory):
    output.write("\n## Browser/Wasm -> V8 x64 corpus (experimental)\n\n")
    root = Path(directory)
    try:
        shards = json.loads((root / "WasmNativeDiffShards.json").read_text(encoding="utf-8"))
        if not shards or len(set(shards)) != len(shards) or any(not re.fullmatch(r"(libraries|coreclr_tests)-\d+", shard) for shard in shards):
            raise ValueError("Invalid or empty expected shard list")
    except (OSError, ValueError, TypeError) as error:
        output.write(f"Comparison incomplete: cannot read the expected shard list ({html.escape(str(error))}).\n")
        return False

    fields = ("selected", "matched", "changed", "base_bytes", "diff_bytes", "base_only", "diff_only", "ambiguous", "missing_dumps")
    totals = {tier: dict.fromkeys(fields, 0) for tier in ("Liftoff", "TurboFan")}
    examples = {}
    incomplete = []
    completed = 0
    for shard in shards:
        reports = list(root.rglob(f"WasmNativeDiffs-{shard}.json"))
        if len(reports) != 1:
            incomplete.append(f"{shard}: expected one result, found {len(reports)}")
            continue
        try:
            result = json.loads(reports[0].read_text(encoding="utf-8"))
            if result["schema_version"] != 1 or result["status"] not in ("changed", "unchanged", "partial", "incomplete"):
                raise ValueError("Unsupported corpus result")
            if result["status"] == "incomplete":
                incomplete.append(f"{shard}: {result['error']}")
                continue
            stages = {tier: {name: result["stages"][tier][name] for name in fields} for tier in totals}
            failed_modules = result["failed_modules"]
            if (type(failed_modules) is not int or failed_modules < 0
                    or any(type(value) is not int or value < 0 for data in stages.values() for value in data.values())):
                raise ValueError("Invalid corpus counts")
        except (OSError, KeyError, TypeError, ValueError) as error:
            incomplete.append(f"{shard}: {error}")
            continue
        if (result["status"] == "partial" or failed_modules
                or any(not data["matched"] or data["matched"] != data["selected"] for data in stages.values())):
            reason = f"{failed_modules} module pair(s) with comparison errors" if failed_modules else "not all functions matched"
            incomplete.append(f"{shard}: {reason}")
        else:
            completed += 1
        for tier, data in stages.items():
            for name in fields:
                totals[tier][name] += data[name]
            if data["changed"]:
                examples.setdefault(tier, reports[0].with_suffix(".zip"))

    if len(shards) == 1:
        output.write(f"Corpus scope: `{shards[0]}` only.\n\n")
    output.write(f"**{completed}/{len(shards)} complete shards.** Counts are finalized function bodies, not `.mch` contexts.\n\n")
    output.write("| Tier | Matched bodies | Changed | Baseline bytes | Candidate bytes | Delta | Base only | Diff only | Ambiguous | Missing dumps |\n"
                 "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n")
    for tier, data in totals.items():
        delta = data["diff_bytes"] - data["base_bytes"]
        output.write(f"| {tier} | {data['matched']}/{data['selected']} | {data['changed']} | {data['base_bytes']} | "
                     f"{data['diff_bytes']} | {delta:+} | {data['base_only']} | {data['diff_only']} | {data['ambiguous']} | "
                     f"{data['missing_dumps']} |\n")
    output.write("\n")
    if incomplete:
        output.write(f"Comparison incomplete ({len(incomplete)} shard(s)). "
                     "Counts exclude modules or tiers that could not be compared.\n\n")
        for message in incomplete[:10]:
            output.write(f"- {html.escape(message)}\n")
        if len(incomplete) > 10:
            output.write("- More failures are listed in the shard results.\n")
        output.write("\n")
    if examples:
        append_wasm_native_examples(output, examples)
    output.write("See `WasmNativeDiffs-*.zip` in the SuperPMI diffs artifact for full instruction patches. "
                 "Byte totals include only matched bodies and are not performance measurements.\n")
    return not incomplete


def append_wasm_native_examples(output, archives):
    line_limit = NATIVE_EXAMPLE_LINES
    examples = []
    try:
        for tier, archive_path in archives.items():
            with zipfile.ZipFile(archive_path) as archive:
                with archive.open(f"{tier}.diff") as patch:
                    lines = [line.decode("utf-8").rstrip("\r\n") for line in islice(patch, line_limit + 1)]
                if not lines:
                    raise ValueError(f"{tier}.diff is empty")
                examples.append((tier, lines))
    except (OSError, KeyError, ValueError, zipfile.BadZipFile) as error:
        output.write(f"Example diffs unavailable: {html.escape(str(error))}\n\n")
        return

    output.write('<details>\n<summary>Example diffs</summary>\n<div style="margin-left:1em">\n\n')
    for tier, lines in examples:
        output.write(f"**{tier}**\n\n```diff\n" + "\n".join(lines[:line_limit]) + "\n```\n\n")
        if len(lines) > line_limit:
            output.write(f"Example truncated; see `{archives[tier].name}` for the full patch.\n\n")
    output.write("</div></details>\n\n")
