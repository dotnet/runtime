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
from urllib.error import HTTPError
import urllib.request
from uuid import UUID
import zipfile

from superpmi_wasm_native_diffs import REPO, SCRIPTS, sha256, write_json


JIT = "clrjit_universal_wasm_x64.dll"
CORPUS_COLLECTIONS = ("libraries", "coreclr_tests")
SUPERPMI_COMMAND = (sys.executable, SCRIPTS / "superpmi.py")
PILOT_SHARD = "coreclr_tests-11"
PILOT_STORAGE = "https://clrjit2.blob.core.windows.net/superpmi/wasm-corpus/v1"
PUBLIC_COLLECTION_BUILDS = "https://dev.azure.com/dnceng-public/public/_apis/build/builds"
BOOTSTRAP_COLLECTION = ("a36d3228-2dd6-4d15-8351-cec9103271b9", "93ac8dd23d17c3643f2c132b2acea9638a3f2f0c-1743061-1")


def save_collected_module(root, entry, output):
    symbols = output.with_suffix(".symbols")
    if not output.is_file() or not symbols.is_file():
        entry["error"] = "Crossgen2 did not emit both the Webcil module and symbol map"
        print(f"{entry['assembly']}: {entry['error']}", file=sys.stderr)
        return
    directory = root / entry["id"]
    directory.mkdir(parents=True)
    module = directory / (entry["name"] + ".wasm")
    shutil.move(output, module)
    shutil.move(symbols, module.with_suffix(".symbols"))
    entry.update(module_sha256=sha256(module), symbols_sha256=sha256(module.with_suffix(".symbols")))


def write_collected_modules(archive, root, modules, compiler, jit, shim, options, jit_ee_version):
    root.mkdir(parents=True, exist_ok=True)
    for entry in modules:
        if "module_sha256" not in entry:
            entry.setdefault("error", "Crossgen2 did not produce a usable result")
    write_json(root / "modules.json", {
        "schema_version": 1, "compiler_sha256": sha256(Path(compiler)), "jit_sha256": sha256(Path(jit)),
        "collector_shim_sha256": sha256(Path(shim)), "jit_ee_version": jit_ee_version,
        "codegen_options": options, "modules": modules,
    })
    shutil.make_archive(str(archive.with_suffix("")), "zip", root)


def validate_pilot_version(version):
    if not re.fullmatch(r"[a-f0-9]{40}-[1-9]\d*-[1-9]\d*", version):
        raise ValueError(f"Expected a collection version of <commit SHA>-<build ID>-<job attempt>; got {version!r}")


def pack_pilot(args):
    validate_pilot_version(args.version)
    archives = list(args.results.rglob("coreclr_tests.crossgen2.11.*.wasm-modules.zip"))
    if len(archives) != 1:
        raise ValueError(f"Expected one module archive for {PILOT_SHARD} under {args.results}, found {len(archives)}")
    archive = archives[0]
    replay = archive.with_name(archive.name.removesuffix(".wasm-modules.zip") + ".mch")
    index = replay.with_suffix(".mch.mct")
    partition = args.corpus / "partitions" / "11" / "binaries"
    compiler = args.corpus / "crossgen2" / "crossgen2.exe"
    with zipfile.ZipFile(archive) as source:
        capture = json.loads(source.read("modules.json"))
    if capture["schema_version"] != 1 or capture["compiler_sha256"] != sha256(compiler):
        raise ValueError("The collected modules do not match the staged Crossgen2 compiler")
    if not capture["modules"]:
        raise ValueError(f"No Crossgen2 module results for {PILOT_SHARD}")
    for entry in capture["modules"]:
        if not (partition / entry["assembly"]).is_file():
            raise ValueError(f"Collected assembly is missing from {PILOT_SHARD}: {entry['assembly']}")
    args.output.mkdir(parents=True)
    shutil.copyfile(archive, args.output / "modules.zip")
    with zipfile.ZipFile(args.output / "replay.zip", "w", zipfile.ZIP_DEFLATED) as output:
        for path in (replay, index):
            output.write(path, path.name)
    with zipfile.ZipFile(args.output / "inputs.zip", "w", zipfile.ZIP_DEFLATED) as output:
        for directory in (partition, args.corpus / "references", compiler.parent):
            files = sorted(path for path in directory.rglob("*") if path.is_file())
            if not files:
                raise ValueError(f"No rebuild inputs under {directory}")
            for path in files:
                output.write(path, path.relative_to(args.corpus))
    failures = sum("error" in entry for entry in capture["modules"])
    write_json(args.output / "bundle.json", {
        "schema_version": 1, "version": args.version, "shard": PILOT_SHARD,
        "jit_ee_version": capture["jit_ee_version"], "failed_modules": failures,
        "sha256": {name: sha256(args.output / name) for name in ("inputs.zip", "modules.zip", "replay.zip")},
    })
    print(f"{PILOT_SHARD}: produced {len(capture['modules']) - failures}/{len(capture['modules'])} modules")


def validate_pilot_manifest(manifest, version, jit_ee_version, url):
    if (manifest["schema_version"], manifest["version"], manifest["shard"], manifest["failed_modules"]) != (
        1, version, PILOT_SHARD, 0
    ):
        raise ValueError(f"Unexpected or incomplete Browser/Wasm bundle at {url}")
    if manifest["jit_ee_version"] != jit_ee_version:
        raise ValueError(f"Browser/Wasm bundle at {url} has JIT-EE GUID {manifest['jit_ee_version']}; expected {jit_ee_version}")


def verify_rebuild_inputs(archive, manifest, url):
    if sha256(archive) != manifest["sha256"]["inputs.zip"]:
        raise ValueError(f"Browser/Wasm bundle checksum mismatch at {url}")


def extract_rebuild_inputs(archive, manifest, url, corpus):
    verify_rebuild_inputs(archive, manifest, url)
    source = corpus / "SuperPMI_WasmCorpus_coreclr_tests_Attempt1"
    with zipfile.ZipFile(archive) as inputs:
        if not {"crossgen2/crossgen2.exe", "crossgen2/jitinterface_x64.dll"}.issubset(inputs.namelist()):
            raise ValueError(f"Missing Crossgen2 or its JIT interface in {url}")
        inputs.extractall(source)
    return source


def download_pilot(version, jit_ee_version, corpus):
    validate_pilot_version(version)
    url = f"{PILOT_STORAGE}/{version}/{PILOT_SHARD}"
    with urllib.request.urlopen(f"{url}/bundle.json", timeout=60) as response:
        manifest = json.load(response)
    validate_pilot_manifest(manifest, version, jit_ee_version, url)
    print(f"Using Browser/Wasm Blob bundle {version} for JIT-EE GUID {jit_ee_version}", flush=True)
    with tempfile.TemporaryDirectory() as temp:
        archive = Path(temp) / "inputs.zip"
        with urllib.request.urlopen(f"{url}/inputs.zip", timeout=60) as response, archive.open("wb") as file:
            shutil.copyfileobj(response, file)
        return extract_rebuild_inputs(archive, manifest, url, corpus)


def download_collection_pilot(version, jit_ee_version, scratch):
    validate_pilot_version(version)
    _, run, attempt = version.split("-")
    name = f"SuperPMI_WasmCorpusPilot_Attempt{attempt}"
    url = f"{PUBLIC_COLLECTION_BUILDS}/{run}/artifacts?artifactName={name}&api-version=7.1"
    print(f"Using Browser/Wasm bootstrap bundle {version} for JIT-EE GUID {jit_ee_version}", flush=True)
    with urllib.request.urlopen(url, timeout=60) as response:
        artifact = json.load(response)
    archive = scratch / "pilot.zip"
    with urllib.request.urlopen(artifact["resource"]["downloadUrl"], timeout=180) as response, archive.open("wb") as file:
        shutil.copyfileobj(response, file)
    inputs = scratch / "inputs.zip"
    with zipfile.ZipFile(archive) as pilot:
        manifest = json.loads(pilot.read(f"{name}/bundle.json"))
        validate_pilot_manifest(manifest, version, jit_ee_version, url)
        with pilot.open(f"{name}/inputs.zip") as source, inputs.open("wb") as file:
            shutil.copyfileobj(source, file)
    return extract_rebuild_inputs(inputs, manifest, url, scratch)


def select_pilot(jit_ee_version, bundle_version, corpus):
    if bundle_version:
        return download_pilot(bundle_version, jit_ee_version, corpus)
    pointer = f"{PILOT_STORAGE}/by-jitee/{jit_ee_version}/windows-x64/browser-wasm/{PILOT_SHARD}/current.json"
    try:
        response = urllib.request.urlopen(pointer, timeout=60)
    except HTTPError as error:
        if error.code != 404:
            raise
        if jit_ee_version == BOOTSTRAP_COLLECTION[0]:
            return download_collection_pilot(BOOTSTRAP_COLLECTION[1], jit_ee_version, corpus)
        # Expected until the collection triggered by a JIT-EE GUID change publishes a bundle, so don't require the comparison.
        print("##vso[task.setvariable variable=WasmNativeDiffSummaryArg]", flush=True)
        raise ValueError(f"No published Browser/Wasm bundle for JIT-EE GUID {jit_ee_version}: {pointer}") from error
    with response:
        selected = json.load(response)
    if selected["schema_version"] != 1 or selected["jit_ee_version"] != jit_ee_version:
        raise ValueError(f"Invalid Browser/Wasm bundle pointer at {pointer}")
    return download_pilot(selected["version"], jit_ee_version, corpus)


def stage_corpus(args):
    shutil.copytree(args.partitions, args.output / "partitions")
    shutil.copytree(args.references, args.output / "references")
    shutil.copytree(args.compiler, args.output / "crossgen2")


def prepare_corpus(args, corpus, inputs, partition_filter=None):
    shared = args.payload / "wasm-corpus"
    shards = []
    collections = ("coreclr_tests",) if partition_filter is not None else CORPUS_COLLECTIONS
    for collection in collections:
        prefix = f"SuperPMI_WasmCorpus_{collection}_Attempt"
        attempts = [(int(path.name.removeprefix(prefix)), path) for path in corpus.glob(prefix + "*")
                    if path.is_dir() and path.name.removeprefix(prefix).isdecimal()]
        if not attempts:
            raise ValueError(f"No {collection} corpus artifact in {corpus}")
        source = max(attempts)[1]
        partition_pattern = "*/binaries" if partition_filter is None else f"{partition_filter}/binaries"
        partitions = sorted((source / "partitions").glob(partition_pattern))
        if not partitions or not (source / "crossgen2" / "crossgen2.exe").is_file() or not (source / "references").is_dir():
            raise ValueError(f"Missing compiler, references or partitions ({partition_pattern}) for {collection} in {source}")
        if any(not path.parent.name.isdecimal() for path in partitions):
            raise ValueError(f"Invalid partition directory under {source}")
        (shared / collection).mkdir(parents=True)
        for directory in ("crossgen2", "references"):
            shutil.move(source / directory, shared / collection / directory)
        for partition in partitions:
            shard = f"{collection}-{partition.parent.name}"
            dest = inputs / "partitions" / shard
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(partition, dest)
            shards.append(shard)
    write_json(shared / "jit-options.json", {
        side: [value.strip() for value in os.environ.get(f"WASM_NATIVE_{side.upper()}_JIT_OPTIONS", "").split(";") if value.strip()]
        for side in ("base", "diff")
    })
    write_json(args.shard_manifest, shards)
    stage_tools(args.dotnet, shared, v8_only=True)
    (inputs / "ready").touch()


def stage_tools(dotnet, payload, env=None, v8_only=False):
    subprocess.run([
        dotnet, "msbuild", REPO / "eng" / "wasm" / "SuperPmiWasmNativeDiffTools.proj", "-nologo",
        f"-p:WasmNativeDiffInputs={payload.resolve()}",
        f"-p:WasmNativeDiffV8Only={str(v8_only).lower()}",
    ], cwd=REPO, env=env, check=True)


def prepare_default(args):
    if args.corpus_inputs:
        write_json(args.shard_manifest, [PILOT_SHARD])
    jit_ee_version = str(UUID(subprocess.check_output([args.mcs, "-printJITEEVersion"], text=True).strip()))
    with tempfile.TemporaryDirectory(prefix="wasm-corpus-") as temp:
        corpus = Path(temp)
        source = select_pilot(jit_ee_version, args.bundle_version, corpus)
        prepare_fixture(args, source / "crossgen2" / "crossgen2.exe")
        if args.corpus_inputs:
            prepare_corpus(args, corpus, args.corpus_inputs, partition_filter=11)


def prepare_fixture(args, compiler):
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
            *SUPERPMI_COMMAND, "wasm-native-diffs", "--publish_only",
            "-spmi_location", publish_root, "-dotnet_path", args.dotnet, "-runtime_pack_version", version,
            "-base_jit_path", args.payload / "base" / "checked" / JIT,
            "-diff_jit_path", args.payload / "diff" / "checked" / JIT,
            "-crossgen2_path", compiler,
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
            *SUPERPMI_COMMAND, "wasm-native-corpus",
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
            *SUPERPMI_COMMAND, "wasm-native-diffs",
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
    pack_parser = modes.add_parser("pack-pilot", help="Package the Browser/Wasm shard 11 CI results and rebuild inputs")
    for argument in ("corpus", "results", "output"):
        pack_parser.add_argument("--" + argument, type=Path, required=True)
    pack_parser.add_argument("--version", required=True)
    prepare_parser = modes.add_parser("prepare")
    prepare_parser.add_argument("--payload", type=Path, required=True, help="SuperPMI correlation payload containing the JIT pair")
    prepare_parser.add_argument("--inputs", type=Path, required=True, help="Output directory for the dedicated Helix work-item payload")
    prepare_parser.add_argument("--dotnet", type=Path, required=True)
    prepare_parser.add_argument("--pack-version")
    prepare_parser.add_argument("--mcs", type=Path, help="mcs from the checked JIT build")
    prepare_parser.add_argument("--corpus", type=Path)
    prepare_parser.add_argument("--corpus-inputs", type=Path, help="Also stage the default shard for Helix")
    prepare_parser.add_argument("--shard-manifest", type=Path)
    prepare_parser.add_argument("--bundle-version", help="Override automatic selection with an immutable Blob bundle version")
    run_parser = modes.add_parser("run")
    run_parser.add_argument("--inputs", type=Path, required=True)
    run_parser.add_argument("--upload", type=Path, required=True)
    run_parser.add_argument("--work", type=Path, required=True)
    run_parser.add_argument("--corpus-shard")
    run_parser.add_argument("--payload", type=Path)
    args = parser.parse_args()
    if args.mode == "prepare":
        if bool(args.corpus) == bool(args.pack_version) or bool(args.pack_version) != bool(args.mcs):
            parser.error("prepare requires either --corpus or both --pack-version and --mcs")
        if (args.bundle_version or args.corpus_inputs) and not args.pack_version:
            parser.error("--bundle-version and --corpus-inputs require --pack-version")
        if bool(args.corpus or args.corpus_inputs) != bool(args.shard_manifest):
            parser.error("--shard-manifest is required when staging corpus inputs")
        if args.corpus:
            prepare_corpus(args, args.corpus, args.inputs)
        else:
            prepare_default(args)
    elif args.mode == "stage-corpus":
        stage_corpus(args)
    elif args.mode == "pack-pilot":
        pack_pilot(args)
    else:
        if bool(args.corpus_shard) != bool(args.payload):
            parser.error("run requires --corpus-shard and --payload together")
        run(args)


if __name__ == "__main__":
    main()
