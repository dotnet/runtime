# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

from superpmi_wasm_native_diffs import REPO, SCRIPTS, write_json


JIT = "clrjit_universal_wasm_x64.dll"
CORPUS_COLLECTIONS = ("libraries", "coreclr_tests")


def stage_corpus(args):
    shutil.copytree(args.partitions, args.output / "partitions")
    shutil.copytree(args.references, args.output / "references")
    shutil.copytree(args.compiler, args.output / "crossgen2")


def prepare_corpus(args):
    shared = args.payload / "wasm-corpus"
    shards = []
    for collection in CORPUS_COLLECTIONS:
        prefix = f"SuperPMI_WasmCorpus_{collection}_Attempt"
        attempts = [(int(path.name.removeprefix(prefix)), path) for path in args.corpus.glob(prefix + "*")
                    if path.is_dir() and path.name.removeprefix(prefix).isdecimal()]
        if not attempts:
            raise ValueError(f"No {collection} corpus artifact in {args.corpus}")
        source = max(attempts)[1]
        partitions = sorted((source / "partitions").glob("*/binaries"))
        if not partitions or not (source / "crossgen2" / "crossgen2.exe").is_file() or not (source / "references").is_dir():
            raise ValueError(f"Missing compiler, references or partitions for {collection} in {source}")
        if any(not path.parent.name.isdecimal() for path in partitions):
            raise ValueError(f"Invalid partition directory under {source}")
        (shared / collection).mkdir(parents=True)
        for directory in ("crossgen2", "references"):
            shutil.move(source / directory, shared / collection / directory)
        for partition in partitions:
            shard = f"{collection}-{partition.parent.name}"
            dest = args.inputs / "partitions" / shard
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(partition, dest)
            shards.append(shard)
    write_json(shared / "jit-options.json", {
        side: [value.strip() for value in os.environ.get(f"WASM_NATIVE_{side.upper()}_JIT_OPTIONS", "").split(";") if value.strip()]
        for side in ("base", "diff")
    })
    write_json(args.shard_manifest, shards)
    stage_tools(args.dotnet, shared, v8_only=True)
    (args.inputs / "ready").touch()


def stage_tools(dotnet, payload, env=None, v8_only=False):
    subprocess.run([
        dotnet, "msbuild", REPO / "eng" / "wasm" / "SuperPmiWasmNativeDiffTools.proj", "-nologo",
        f"-p:WasmNativeDiffInputs={payload.resolve()}",
        f"-p:WasmNativeDiffV8Only={str(v8_only).lower()}",
    ], cwd=REPO, env=env, check=True)


def prepare(args):
    if args.corpus:
        return prepare_corpus(args)
    version = args.pack_version
    if not re.fullmatch(r"12\.0\.\d+(?:-[0-9A-Za-z.-]+)?", version):
        raise ValueError(f"Expected an exact .NET 12 package version; got {version!r}")
    env = dict(os.environ, DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")
    env.setdefault("NUGET_PACKAGES", str(REPO / ".packages"))
    artifacts = REPO / "artifacts"
    artifacts.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="wasm-native-diffs-", dir=artifacts) as temp:
        scratch = Path(temp)
        # The fixture needs the SDK pack before MSBuild can evaluate its imports.
        bootstrap = scratch / "SdkPack.csproj"
        bootstrap.write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net12.0</TargetFramework>'
            '<DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences></PropertyGroup>'
            f'<ItemGroup><PackageDownload Include="Microsoft.NET.Sdk.WebAssembly.Pack" Version="[{version}]" />'
            '</ItemGroup></Project>', encoding="utf-8"
        )
        subprocess.run([args.dotnet, "restore", bootstrap, "--configfile", REPO / "NuGet.Config",
                        "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false"],
                       cwd=REPO, env=env, check=True)
        publish_root = scratch / "publish"
        command = [
            sys.executable, SCRIPTS / "superpmi.py", "wasm-native-diffs", "--publish_only",
            "-spmi_location", publish_root, "-dotnet_path", args.dotnet, "-runtime_pack_version", version,
            "-base_jit_path", args.payload / "base" / "checked" / JIT,
            "-diff_jit_path", args.payload / "diff" / "checked" / JIT,
        ]
        for side in ("base", "diff"):
            for value in os.environ.get(f"WASM_NATIVE_{side.upper()}_JIT_OPTIONS", "").split(";"):
                if value.strip():
                    command.extend([f"-{side}_jit_option", value.strip()])
        code = subprocess.run(command, cwd=REPO, env=env).returncode
        if code:
            for log in publish_root.glob("*/**/publish.log"):
                print(f"{log.parent.name} publish:\n" + "\n".join(log.read_text(encoding="utf-8", errors="replace").splitlines()[-30:]))
            raise RuntimeError(f"Browser/Wasm snapshot preparation exited with {code}")
        report, = publish_root.iterdir()

        payload = args.inputs
        payload.mkdir()
        for side in ("base", "diff"):
            snapshot = payload / side
            (snapshot / "publish").mkdir(parents=True)
            shutil.move(report / side / "publish" / "wwwroot", snapshot / "publish" / "wwwroot")
            for name in ("publish.json", "publish.log", "publish.binlog", "WasmNativeDiffsFixture.symbols"):
                shutil.copyfile(report / side / name, snapshot / name)
        shutil.copyfile(report / "commands.json", payload / "publish-commands.json")
        stage_tools(args.dotnet, payload, env)
        (payload / "ready").touch()


def run_corpus(args):
    tag = args.corpus_shard
    collection, separator, partition = tag.rpartition("-")
    if collection not in CORPUS_COLLECTIONS or not separator or not partition.isdecimal():
        raise ValueError(f"Invalid Wasm corpus shard: {tag}")
    args.upload.mkdir(parents=True, exist_ok=True)
    name = f"WasmNativeDiffs-{tag}"
    shared = args.payload / "wasm-corpus"
    with tempfile.TemporaryDirectory(prefix="v8-corpus-", dir=args.work) as temp:
        command = [
            sys.executable, SCRIPTS / "superpmi.py", "wasm-native-corpus",
            "-spmi_location", temp, "-v8_path", shared / "v8" / "d8.exe",
            "-collection_partition", args.inputs, "-crossgen2_path", shared / collection / "crossgen2" / "crossgen2.exe",
            "-crossgen2_reference_directory", shared / collection / "references",
            "-base_jit_path", args.payload / "base" / "checked" / JIT,
            "-diff_jit_path", args.payload / "diff" / "checked" / JIT,
        ]
        if collection == "libraries":
            command.append("--crossgen2_composite")
        for side, options in json.loads((shared / "jit-options.json").read_text(encoding="utf-8")).items():
            command.extend(f"-{side}_jit_option={option}" for option in options)
        code = subprocess.run(command).returncode
        reports = list(Path(temp).iterdir())
        if not reports or not (reports[0] / "result.json").is_file():
            error = f"Browser/Wasm corpus shard {tag} exited with {code} without writing a report."
            print(error, file=sys.stderr)
            write_json(args.upload / f"{name}.json", {"schema_version": 1, "status": "incomplete", "error": error})
            return
        report, = reports
        shutil.copyfile(report / "result.json", args.upload / f"{name}.json")
        shutil.make_archive(str(args.upload / name), "zip", report)
        if code:
            print(f"Browser/Wasm corpus shard {tag} did not complete; see {name}.zip.", file=sys.stderr)


def run(args):
    if args.corpus_shard:
        return run_corpus(args)
    inputs = args.inputs
    args.upload.mkdir(parents=True, exist_ok=True)
    result = args.upload / "WasmNativeDiffs.json"
    if not (inputs / "ready").is_file():
        error = "Browser/Wasm native diff inputs were not staged. Check the CI preparation step."
        print(error, file=sys.stderr)
        write_json(result, {"schema_version": 1, "status": "incomplete", "error": error})
        return

    with tempfile.TemporaryDirectory(prefix="wasm-native-diffs-", dir=args.work) as temp:
        code = subprocess.run([
            sys.executable, SCRIPTS / "superpmi.py", "wasm-native-diffs",
            "-spmi_location", temp, "-v8_path", inputs / "v8" / "d8.exe", "-wasm_dis_path", inputs / "wasm-dis.exe",
            "-base_publish", inputs / "base", "-diff_publish", inputs / "diff",
        ]).returncode
        reports = list(Path(temp).iterdir())
        if not reports or not (reports[0] / "result.json").is_file():
            error = f"Browser/Wasm native diff exited with {code} without writing a report."
            print(error, file=sys.stderr)
            write_json(result, {"schema_version": 1, "status": "incomplete", "error": error})
            return
        report, = reports
        shutil.copyfile(report / "result.json", result)
        shutil.copyfile(inputs / "publish-commands.json", report / "publish-commands.json")
        for side in ("base", "diff"):
            for name in ("publish.json", "publish.log", "publish.binlog", "WasmNativeDiffsFixture.symbols"):
                shutil.copyfile(inputs / side / name, report / side / name)
        shutil.make_archive(str(args.upload / "WasmNativeDiffs"), "zip", report)
        if code:
            print("Browser/Wasm native diff was incomplete; see WasmNativeDiffs.zip.", file=sys.stderr)


def main():
    parser = argparse.ArgumentParser(description="Stage and run the informational Browser/Wasm native diff work item")
    modes = parser.add_subparsers(dest="mode", required=True)
    stage_parser = modes.add_parser("stage-corpus", help="Preserve the inputs of a collection job as a pipeline artifact")
    for argument in ("partitions", "references", "compiler", "output"):
        stage_parser.add_argument("--" + argument, type=Path, required=True)
    prepare_parser = modes.add_parser("prepare")
    prepare_parser.add_argument("--payload", type=Path, required=True, help="SuperPMI correlation payload containing the JIT pair")
    prepare_parser.add_argument("--inputs", type=Path, required=True, help="Output directory for the dedicated Helix work-item payload")
    prepare_parser.add_argument("--dotnet", type=Path, required=True)
    prepare_parser.add_argument("--pack-version")
    prepare_parser.add_argument("--corpus", type=Path)
    prepare_parser.add_argument("--shard-manifest", type=Path)
    run_parser = modes.add_parser("run")
    run_parser.add_argument("--inputs", type=Path, required=True)
    run_parser.add_argument("--upload", type=Path, required=True)
    run_parser.add_argument("--work", type=Path, required=True)
    run_parser.add_argument("--corpus-shard")
    run_parser.add_argument("--payload", type=Path)
    args = parser.parse_args()
    if args.mode == "prepare":
        if bool(args.corpus) == bool(args.pack_version) or bool(args.corpus) != bool(args.shard_manifest):
            parser.error("prepare requires either --pack-version or both --corpus and --shard-manifest")
        prepare(args)
    elif args.mode == "stage-corpus":
        stage_corpus(args)
    else:
        if bool(args.corpus_shard) != bool(args.payload):
            parser.error("run requires --corpus-shard and --payload together")
        run(args)


if __name__ == "__main__":
    main()
