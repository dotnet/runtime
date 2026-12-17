#!/usr/bin/env python3
#
## Licensed to the .NET Foundation under one or more agreements.
## The .NET Foundation licenses this file to you under the MIT license.
#
##
# Title: superpmi_diffs_summarize.py
#
# Notes:
#
# Script to summarize issues found from all partitions and print them on console.
#
################################################################################
################################################################################

import argparse
import html
from itertools import islice
import json
import os
from pathlib import Path
import re
import zipfile
from coreclr_arguments import *
from jitutil import run_command
from superpmi_wasm_native_diffs import NATIVE_EXAMPLE_LINES

parser = argparse.ArgumentParser(description="description")

parser.add_argument("-diff_summary_dir", required=True, help="Path to diff summary directory")
parser.add_argument("--wasm-native-diffs", action="store_true", help="Include the opt-in Browser/Wasm native diff work item")
parser.add_argument("--wasm-native-corpus", action="store_true", help="Include the opt-in Browser/Wasm native corpus work items")
parser.add_argument("-arch", required=True, help="Architecture")
parser.add_argument("-platform", required=True, help="OS platform")
parser.add_argument("-type", required=True, help="Type of diff (asmdiffs, tpdiff, metricdiff, all)")
parser.add_argument("-source_directory", required=True, help="Path to the root directory of the dotnet/runtime source tree")

def setup_args(args):
    """ Setup the args.

    Args:
        args (ArgParse): args parsed by arg parser

    Returns:
        args (CoreclrArguments)

    """
    coreclr_args = CoreclrArguments(args, require_built_core_root=False, require_built_product_dir=False,
                                    require_built_test_dir=False, default_build_type="Checked")

    coreclr_args.verify(args,
                        "diff_summary_dir",
                        lambda diff_summary_dir: os.path.isdir(diff_summary_dir),
                        "diff_summary_dir doesn't exist")

    coreclr_args.verify(args,
                        "arch",
                        lambda unused: True,
                        "Unable to set arch")

    coreclr_args.verify(args,
                        "platform",
                        lambda unused: True,
                        "Unable to set platform")

    coreclr_args.verify(args,
                        "type",
                        lambda type: type in ["asmdiffs", "tpdiff", "metricdiff", "all"],
                        "Invalid type \"{}\"".format)

    coreclr_args.verify(args,
                        "source_directory",
                        os.path.isdir,
                        "source_directory doesn't exist")

    return coreclr_args


def append_diff_file(f, file_name, full_file_path):
    """ Append a single summary file to the consolidated diff file.

    Args:
        f : File we are appending to
        arch (string): architecture we ran on
        file_name (string): base file name of file to append (not including path components)
        full_file_path (string): full path to file to append

    Returns:
        True if diffs were found in the file, False otherwise
    """

    diffs_found = False
    print("Appending {}".format(full_file_path))

    # What platform is this file summarizing? We parse the filename itself, which is of the form:
    #   superpmi_asmdiffs_summary_<platform>_<arch>.md
    #   superpmi_tpdiff_summary_<platform>_<arch>.md
    #   superpmi_metricdiff_summary_<platform>_<arch>.md

    diff_os = "unknown"
    diff_arch = "unknown"
    match_obj = re.search(r'^superpmi_(tpdiff|asmdiffs|metricdiff)_summary_([^_]+)_([^_]+)\.md$', file_name)
    if match_obj is not None:
        diff_os = match_obj.group(2)
        diff_arch = match_obj.group(3)

    with open(full_file_path, "r") as current_superpmi_md:
        contents = current_superpmi_md.read()

        # Were there actually any asm diffs? We currently look to see if the file contains the text "<empty>",
        # inserted by `superpmi_diffs.py`, instead of just not having a diff summary .md file.
        # (A missing file has the same effect.)
        match_obj = re.search(r'^<empty>', contents)
        if match_obj is not None:
            # There were no diffs in this file; don't add it to the result
            pass
        else:
            diffs_found = True
            f.write("## {} {}\n".format(diff_os, diff_arch))
            f.write(contents)
            f.write("\n\n---\n\n")

    return diffs_found


def append_wasm_native_diffs(output, directory):
    output.write("\n## Browser/Wasm -> V8 x64 (experimental)\n\n")
    reports = list(Path(directory).rglob("WasmNativeDiffs.json"))
    if len(reports) != 1:
        output.write(f"Comparison incomplete: expected one work-item result, found {len(reports)}. Check the preparation and Helix logs.\n")
        return
    try:
        result = json.loads(reports[0].read_text(encoding="utf-8"))
        if result["schema_version"] != 1:
            raise ValueError("Unsupported result schema")
        if result["status"] == "incomplete":
            output.write(f"Comparison incomplete: {html.escape(str(result['error']))}\n")
            return
        if result["status"] not in ("changed", "unchanged"):
            raise ValueError("Unknown comparison status")
        method, v8 = result["method"], result["v8"]
        rows = []
        changed_tiers = []
        for stage in ("Wasm", "Liftoff", "TurboFan"):
            data = result["stages"][stage]
            rows.append(f"| {stage} | {data['matched']}/{data['selected']} | {data['changed']} | "
                        f"{data['base_bytes']} | {data['diff_bytes']} | {data['delta_bytes']:+} |")
            if stage != "Wasm" and data["changed"]:
                changed_tiers.append(stage)
    except (OSError, KeyError, TypeError, ValueError) as error:
        output.write(f"Comparison incomplete: cannot read the work-item result ({html.escape(str(error))}).\n")
        return
    output.write(f"`{method}` ({v8})\n\n")
    output.write("| Stage | Matched bodies | Changed bodies | Base bytes | Diff bytes | Delta |\n")
    output.write("| --- | ---: | ---: | ---: | ---: | ---: |\n")
    output.write("\n".join(rows) + "\n\n")
    if changed_tiers:
        append_wasm_native_examples(output, {tier: reports[0].with_suffix(".zip") for tier in changed_tiers})
    output.write("See `WasmNativeDiffs.zip` in the SuperPMI diffs artifact for raw and normalized disassembly, patches, and invocation details. Byte counts are not performance measurements.\n")


def append_wasm_corpus_diffs(output, directory):
    output.write("\n## Browser/Wasm -> V8 x64 corpus (experimental)\n\n")
    root = Path(directory)
    try:
        shards = json.loads((root / "WasmNativeDiffShards.json").read_text(encoding="utf-8"))
        if not shards or len(set(shards)) != len(shards) or any(not re.fullmatch(r"(libraries|coreclr_tests)-\d+", shard) for shard in shards):
            raise ValueError("Invalid or empty expected shard list")
    except (OSError, ValueError, TypeError) as error:
        output.write(f"Comparison incomplete: cannot read the expected shard list ({html.escape(str(error))}).\n")
        return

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
        if result["status"] == "partial":
            reason = f"{failed_modules} module pair(s) with comparison errors" if failed_modules else "not all functions matched"
            incomplete.append(f"{shard}: {reason}")
        else:
            completed += 1
        for tier, data in stages.items():
            for name in fields:
                totals[tier][name] += data[name]
            if data["changed"]:
                examples.setdefault(tier, reports[0].with_suffix(".zip"))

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


def main(main_args):
    """Main entrypoint

    Args:
        main_args ([type]): Arguments to the script
    """

    coreclr_args = setup_args(main_args)

    diff_summary_dir = coreclr_args.diff_summary_dir
    arch = coreclr_args.arch
    platform_name = coreclr_args.platform.lower()
    source_directory = coreclr_args.source_directory

    do_asmdiffs = False
    do_tpdiff = False
    do_metricdiff = False
    if coreclr_args.type == 'asmdiffs':
        do_asmdiffs = True
    if coreclr_args.type == 'tpdiff':
        do_tpdiff = True
    if coreclr_args.type == 'metricdiff':
        do_metricdiff = True
    if coreclr_args.type == 'all':
        do_asmdiffs = True
        do_tpdiff = True
        do_metricdiff = True

    superpmi_scripts_directory = os.path.join(source_directory, 'src', 'coreclr', 'scripts')
    python_path = sys.executable

    # First summarize all .JSON to a .md for each (diff_type, target_os, target_arch).
    per_diff_target = {}
    for dir_path, _, file_names in os.walk(diff_summary_dir):
        for file_name in sorted(file_names):
            match = re.search("superpmi_(.*)_summary_(.*)-(.*)-(\\d+)\\.json", file_name)
            if match:
                diff_type = match.group(1)
                target_os = match.group(2)
                target_arch = match.group(3)
                if (diff_type, target_os, target_arch) not in per_diff_target:
                    per_diff_target[(diff_type, target_os, target_arch)] = []

                per_diff_target[(diff_type, target_os, target_arch)].append(os.path.join(dir_path, file_name))

    superpmi_script = os.path.join(superpmi_scripts_directory, "superpmi.py")
    for (diff_type, target_os, target_arch), json_files in per_diff_target.items():
        output_path = os.path.join(diff_summary_dir, "superpmi_{}_summary_{}_{}.md".format(diff_type, target_os, target_arch))
        args = [
            python_path,
            superpmi_script,
            "summarize",
            "-summary_type", diff_type,
            "-output_long_summary_path", output_path,
            "-summaries"
            ]
        args.extend(json_files)
        print("Invoking {}".format(" ".join(args)))
        _, _, return_code = run_command(args, source_directory)

        if return_code != 0:
            print("'{}' failed with '{}'".format(superpmi_script, return_code))
            return return_code

    # Consolidate all superpmi_asmdiffs_summary_*.json and superpmi_tpdiff_summary_*.json
    # into overall_<N>_<asmdiffs|tpdiff|metricdiff>_summary_<os>_<architecture>.md.
    # (Don't name it "superpmi_xxx.md" or we might consolidate it into itself.)
    # If there are no summary files found, add a "No diffs found" text to be explicit about that.
    #
    # Note that we currently do this summarizing in an architecture-specific job. That means that diffs that run
    # in a Windows x64 job and those that run in a Windows x86 job will be summarized in two separate files.
    # We should create a job that depends on all the diff jobs, downloads all the .md file artifacts,
    # and consolidates everything together in one file.

    # Use a numeric prefix so tabs sort in the desired order on the AzDO Extensions page:
    # asmdiffs first, tpdiff second, metricdiff last.
    type_sort_prefix = {"asmdiffs": "1", "tpdiff": "2", "metricdiff": "3"}
    prefix = type_sort_prefix.get(coreclr_args.type, "0")
    final_md_path = os.path.join(diff_summary_dir, "overall_{}_{}_summary_{}_{}.md".format(prefix, coreclr_args.type, platform_name, arch))
    print("Consolidating final {}".format(final_md_path))
    with open(final_md_path, "w") as f:

        if do_asmdiffs:
            f.write("# ASM diffs generated on {} {}\n\n".format(platform_name, arch))

            any_asmdiffs_found = False
            for dirpath, _, files in os.walk(diff_summary_dir):
                for file_name in files:
                    if file_name.startswith("superpmi_asmdiffs") and file_name.endswith(".md"):
                        full_file_path = os.path.join(dirpath, file_name)
                        if append_diff_file(f, file_name, full_file_path):
                            any_asmdiffs_found = True

            if not any_asmdiffs_found:
                f.write("No asmdiffs found\n")
            if main_args.wasm_native_corpus:
                append_wasm_corpus_diffs(f, diff_summary_dir)
            elif main_args.wasm_native_diffs:
                append_wasm_native_diffs(f, diff_summary_dir)

        if do_tpdiff:
            f.write("# Throughput impact on {} {}\n\n".format(platform_name, arch))
            f.write("The following shows the impact on throughput " +
                    "in terms of number of instructions executed inside the JIT. " +
                    "Negative percentages/lower numbers are better.\n\n")

            any_tpdiff_found = False
            for dirpath, _, files in os.walk(diff_summary_dir):
                for file_name in files:
                    if file_name.startswith("superpmi_tpdiff") and file_name.endswith(".md"):
                        full_file_path = os.path.join(dirpath, file_name)
                        if append_diff_file(f, file_name, full_file_path):
                            any_tpdiff_found = True

            if not any_tpdiff_found:
                f.write("No throughput diffs found\n")

        if do_metricdiff:
            f.write("# JIT metric diffs on {} {}\n\n".format(platform_name, arch))
            f.write("The following shows the impact on JIT metrics.\n\n")

            any_metricdiff_found = False
            for dirpath, _, files in os.walk(diff_summary_dir):
                for file_name in files:
                    if file_name.startswith("superpmi_metricdiff") and file_name.endswith(".md"):
                        full_file_path = os.path.join(dirpath, file_name)
                        if append_diff_file(f, file_name, full_file_path):
                            any_metricdiff_found = True

            if not any_metricdiff_found:
                f.write("No metric diffs found\n")

    with open(final_md_path, "r") as f:
        print(f.read())

    # AzDO does not support syntax highlighting in fenced blocks. This hack rewrites ```diff blocks to HTML for AzDO purposes.
    print("Coloring for AzDO...")
    with open(final_md_path, "r") as f:
        lines = f.read().splitlines()

    inside_diff = False
    cur_diff_lines = []
    new_lines = []
    for line in lines:
        if line.startswith("```diff"):
            inside_diff = True
            cur_diff_lines = []
        elif inside_diff and line.startswith("```"):
            inside_diff = False
            new_lines.append(html_color_diff(cur_diff_lines))
        elif inside_diff:
            cur_diff_lines.append(html.escape(line, False))
        else:
            new_lines.append(line)

    with open(final_md_path, "w") as f:
        for line in new_lines:
            f.write(line)
            f.write("\n")

    print("##vso[task.uploadsummary]{}".format(final_md_path))

    return 0


def html_color_diff(lines):
    new_text = ""

    addition_line_color = "rgba(46,160,67,0.15)"
    deletion_line_color = "rgba(248,81,73,0.15)"

    cur_block = None
    cur_block_color = None

    def commit_block():
        nonlocal new_text, cur_block, cur_block_color
        if cur_block is None:
            return

        style = ""

        if cur_block_color is not None:
            style = ' style="background-color:{}"'.format(cur_block_color)

        new_block_text = '<div{}>'.format(style) + cur_block + "</div>"
        new_text += new_block_text

    def add_block_line(line, color):
        nonlocal cur_block, cur_block_color

        if cur_block_color != color:
            commit_block()
            cur_block_color = color
            cur_block = line
        else:
            if cur_block is None:
                cur_block = line
            else:
                cur_block += "\n" + line

    for line in lines:
        if line.startswith("+"):
            add_block_line(line, addition_line_color)
        elif line.startswith("-"):
            add_block_line(line, deletion_line_color)
        else:
            add_block_line(line, None)

    commit_block()
    return "<pre><code>" + new_text + "</code></pre>"


if __name__ == "__main__":
    args = parser.parse_args()
    sys.exit(main(args))
