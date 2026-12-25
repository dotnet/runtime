# Documentation for the superpmi.py tool

SuperPMI is a tool for developing and testing the JIT compiler.
General information on SuperPMI can be found [here](../tools/superpmi/readme.md).

## Overview

superpmi.py is a tool to simplify the use of SuperPMI.
The tool has three primary modes: collect, replay, and asmdiffs.
Below you will find more specific information on each of the different modes.

superpmi.py lives in the dotnet/runtime GitHub repo, src\coreclr\scripts directory.

## General usage

From the usage message:

```
usage: superpmi.py [-h] {collect,replay,asmdiffs,upload,download,list-collections,merge-mch} ...

Script to run SuperPMI replay, ASM diffs, and collections. The script also manages the Azure
store of pre-created SuperPMI collection files. Help for each individual command can be shown
by asking for help on the individual command, for example `superpmi.py collect --help`.

positional arguments:
  {collect,replay,asmdiffs,upload,download,list-collections,merge-mch}
                        Command to invoke

optional arguments:
  -h, --help            show this help message and exit
```

## Replay

The simplest usage is to replay using:

```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py replay
```

In this case, everything needed is found using defaults:

- The processor architecture is assumed to be the current default (e.g., x64).
- The build type is assumed to be Checked.
- Core_Root is found by assuming superpmi.py is in the normal location in the
clone of the repo, and using the processor architecture, build type, and current
OS, to find it in the default `artifacts` directory location. Note that you must
have performed a product build for this platform / build type combination, and
created the appropriate Core_Root directory as well.
- The SuperPMI tool and JIT to use for replay is found in Core_Root.
- The SuperPMI collections to use for replay are found in the Azure store of
precomputed collections for this JIT-EE interface GUID, OS, and processor architecture.

If you want to use a specific MCH file collection, use the `-mch_files` argument to specify
one or more MCH files on your machine:

```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py replay -mch_files f:\spmi\collections\tests.pmi.windows.x64.Release.mch
```

The `-mch_files` argument takes a list of one or more directories or files to use. For
each directory, all the MCH files in that directory are used.

If you want to use just a subset of the collections, either default collections or collections
specified by `-mch_files`, use the `-filter` argument to restrict the MCH files used, e.g.:

```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py replay -filter tests
```

## ASM diffs

To generate ASM diffs, use the `asmdiffs` command. This requires a "diff" and "baseline"
JIT. By default, the "diff" JIT is determined automatically as for the "replay" command,
described above. Also by default, the baseline JIT is determined based on comparing the
state of your branch with the `main` branch, and downloading an appropriate baseline JIT from the JIT
rolling build system. Alternatively, you can specify the path to a baseline JIT
compiler using the `-base_jit_path` argument.

Example:
```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py asmdiffs
```

ASM diffs requires the coredistools library. The script attempts to find
or download an appropriate version that can be used.

As for the "replay" case, the set of collections used defaults to the set available
in Azure, or can be specified using the `mch_files` argument. In either case, the
`-filter` argument can restrict the set used.

## Browser ReadyToRun native diffs (experimental)

`wasm-native-diffs` runs a fixed CoreCLR Browser console fixture through BrowserHost
in the V8 shell. It compares Crossgen2's Wasm and the x64 disassembly that V8 emits
for the same ReadyToRun method, running Liftoff and TurboFan separately. It does not
consume `.mch` files, replace `asmdiffs`, or measure Chrome performance.

On Windows x64, supply a compatible .NET 12 SDK, matching Browser runtime/WebAssembly
SDK/Crossgen2 pack versions, two compatible cross-target JIT paths, a pinned d8
**executable** with the disassembler enabled (not the jsvu `.cmd` shim), and an
Emscripten/Binaryen `wasm-dis` executable. Use `NUGET_PACKAGES` if the packs are in
a non-default NuGet cache. For a known change, use the same JIT on both sides and
disable inlining on the candidate:

```powershell
python .\src\coreclr\scripts\superpmi.py wasm-native-diffs `
  -dotnet_path $dotnet -runtime_pack_version $packVersion `
  -v8_path $d8 -wasm_dis_path $wasmDis `
  -base_jit_path $jit -diff_jit_path $jit -diff_jit_option JitNoInline=1
```

The command prints the output directory under `-spmi_location`,
`SUPERPMI_CACHE_DIRECTORY`, or `artifacts\spmi`, in that order. It writes a Markdown
summary, versioned `result.json`, per-stage text diffs, raw and normalized dumps,
and `commands.json` with the exact subprocess arguments, working directories, and
overridden environment variables. Differences do not fail the command. A missing
or ambiguous capture is an error, not an unchanged result.

Rerun the comparison without publishing by passing the previous output's `base`
and `diff` directories (each containing a `publish.json` snapshot):

```powershell
python .\src\coreclr\scripts\superpmi.py wasm-native-diffs `
  -v8_path $d8 -wasm_dis_path $wasmDis `
  -base_publish $base -diff_publish $diff
```

For an A/A check, pass the same snapshot to both arguments. The command supports
only the fixed fixture and explicit JIT paths for now. It does not infer a match
between a published body and a SuperPMI context.

The native comparison shows recognized external call targets as DLL-relative
offsets and uses V8's code comments to identify the process-specific Wasm code
pointer table address. Other immediates are preserved.

The Windows x64 SuperPMI asm-diff job runs the experimental fixture by default
with Browser runtime and WebAssembly SDK pack version `12.0.0-alpha.1.26616.122`.
The fixture uses the complete Crossgen2 build (including its JIT–EE wrapper)
from the Blob bundle selected for the checked build's JIT–EE GUID. Both checked
Wasm JITs use that compiler. In public CI, `coreclr_tests-11` uses the same
bundle's compiler, IL and references, with a 30-minute Helix timeout. CI
resolves one bundle for both work items and logs its exact version.
Use `spmi_wasm_native_diff_pack_version` to select another exact runtime and
SDK pack version, or clear it to disable the default V8 work items. Set
`spmi_wasm_native_diff_sample_version` to reproduce a specific compatible Blob
bundle instead of automatically selecting one.

Until the first trusted bundle is promoted, a missing pointer for GUID
`a36d3228-2dd6-4d15-8351-cec9103271b9` uses public collection `1743061`, attempt
1. Retain that run until the fallback is removed. Other GUIDs require their
own promoted bundle; an invalid bundle or failed download does not fall back.

The full corpus remains opt-in
and replaces both default work items when `spmi_wasm_native_diff_corpus_run` is
set. The job prepares the fixture snapshots with `--publish_only` and stages
the pinned V8 debug build and the shared Binaryen
`wasm-dis` from the Wasm tool cache. V8 debug has a separate cache entry from
regular V8. The pipeline restores the cache between runs, and the build agent
downloads and verifies tool archives only on cache misses. Local preparation
honors `DOTNET_WASM_TOOL_CACHE_DIR`. The fixture Helix item receives the staged
snapshots; it does not publish or download tools. Look for the
**Browser/Wasm -> V8 x64** section in the existing Azure DevOps asm-diff summary.
Changed native tiers show a short instruction patch under **Example diffs**, as
for the other targets. The full patches and dumps are in `WasmNativeDiffs.zip`
in the diffs artifact. The job still publishes diagnostics but fails if a
default Wasm comparison is missing or incomplete. Partial results from the
opt-in full corpus are informational. Code-size changes do not gate the pipeline.

### Browser/Wasm V8 corpus comparison

`wasm-native-corpus` takes the **original Crossgen2 inputs**, not `.mch` files.
Pass the `binaries` directory of each staged Browser collection partition and the
matching `crossgen2References` directory. Use `--crossgen2_composite` for
`libraries` partitions; omit it for `coreclr_tests`. Use the same Windows x64
Crossgen2 build that produced the collection and a compatible checked Wasm JIT pair.

```powershell
python .\src\coreclr\scripts\superpmi.py wasm-native-corpus `
  -collection_partition $partitionBinaries -crossgen2_reference_directory $references `
  -crossgen2_path $crossgen2 -base_jit_path $baseJit -diff_jit_path $diffJit `
  -v8_path $d8
```

The command builds both finalized Wasm module sets, then asks the pinned
Windows x64 V8 16.0.141 debug shell (with Intl support) to compile each module
eagerly, once per tier. It neither instantiates the modules nor calls managed
methods. It compares all uniquely
named finalized functions, including generated thunks, not just methods with
SuperPMI diffs. The report counts functions present on one side, ambiguous
symbols and missing dumps separately and exits nonzero for incomplete coverage.
The output includes `result.json` with counts and byte totals, and full patches
for changed code under `captures\<module id>`. To repeat only the V8 pass, use
`-modules <output directory>` and `-v8_path`; use `--publish_only` on the first
run to build the module sets without V8.

Browser collection CI publishes the partition inputs, matching references and
Crossgen2 tool as `SuperPMI_WasmCorpus_*` artifacts. To compare both collections
in the existing Windows x64 asm-diff summary, set
`spmi_wasm_native_diff_corpus_run` to a collection pipeline run in the same
Azure DevOps project that published both artifacts. This replaces both default
V8 work items. Helix runs one work item per original
partition; the summary identifies incomplete shards and module comparison
errors separately from the function match counts. It includes byte totals for
matched functions and examples. `WasmNativeDiffs-*.zip` contains the complete
per-module patches.

The Browser `coreclr_tests` collection pilot preserves the Webcil modules and
`.symbols` maps emitted while collecting partition 11. Both collection
pipelines publish `SuperPMI_WasmCorpusPilot_Attempt*` with separate `replay.zip`,
`inputs.zip`, and `modules.zip` files. The manifest ties them together by source
commit, build ID, attempt, JIT-EE version, and archive hashes. Module records
identify the original assembly-relative path, Crossgen2, JIT, collector shim,
and options. Missing module outputs are recorded, not silently omitted.

The internal production collection on `main` can publish a complete pilot
bundle to the SuperPMI Azure Storage account, under
`wasm-corpus/v1/<commit>-<build ID>-<job attempt>/coreclr_tests-11/`. It does not
overwrite existing versions. Normal `.mch` discovery is unchanged. The V8 diff
job uses only `inputs.zip` from the versioned bundle and still compiles both
sides: the collection JIT and shim are not assumed to be equivalent to the
requested baseline. After publishing the complete bundle, the production job
promotes the first bundle for each GUID at
`wasm-corpus/v1/by-jitee/<guid>/windows-x64/browser-wasm/coreclr_tests-11/current.json`.
Later collection runs publish new immutable versions but leave the selected
test inputs stable. Preserve promoted bundles in Blob Storage while in use.

To compare two debug V8 builds that use the supported 16.0.141 dump layout,
extract `modules.zip` and run:

```powershell
python .\src\coreclr\scripts\superpmi.py wasm-native-corpus `
  -collected_modules $extractedModules -v8_path $baseD8 -diff_v8_path $diffD8
```

Both engines see the same Wasm bytes. This mode does not run Crossgen2.

The CI worker writes schema-versioned `WasmNativeDiffs*.json` results and
matching ZIP archives. The summary reads those artifacts and, for corpus
runs, `WasmNativeDiffShards.json` to identify missing work-item results. It
does not need the compiler, the V8 executable, or the original input payload.

This reuses the **inputs and partitioning** of the Wasm SuperPMI corpus. It does
not infer `.mch` context IDs from function names, and does not retroactively
recover modules or inputs for old `.mch`-only collections. Counts can differ
from replay because replay deduplicates contexts and does not count finalized
thunks as compilations.

## Collections

SuperPMI requires a collection to enable replay. You can do a collection
yourself using the superpmi.py `collect` command, but it is more convenient
to use existing precomputed collections stored in Azure.

You can see which collections are available for your current settings using
the `list-collections` command. You can also see all the available collections
using the `list-collections --all` command. Finally, you can see which Azure stored
collections have been locally cached on your machine in the default cache location
by using `list-collections --local`.

Note that when collections are downloaded, they are cached locally. If there are
any cached collections, then no download attempt is made. To force re-download,
use the `--force_download` argument to the `replay`, `asmdiffs`, or `download` command.

### Creating a collection

Example commands to create a collection (on Linux, by running the tests):

```
# First, build the product, possibly the tests, and create a Core_Root directory.
/Users/jashoo/runtime/src/coreclr/scripts/superpmi.py collect bash "/Users/jashoo/runtime/src/tests/runtest.sh x64 checked"
```

The above command collects over all of the managed code called by the
child process. Note that this allows many different invocations of any
managed code.

You can also collect using PMI instead of running code. Do with with the `--pmi` and `-assemblies`
arguments. E.g.:

```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py collect --pmi -assemblies f:\assembly_store -output_mch_path f:\collections\my_collection.mch
```

You can alternatively collect by running `crossgen` on a set of assemblies, e.g.:

```
python f:\gh\runtime\src\coreclr\scripts\superpmi.py collect --crossgen -assemblies f:\assembly_store -output_mch_path f:\collections\my_collection.mch
```

You can specify both `--pmi` and `--crossgen` to do both types of collections across the
same set of specified assemblies, with the results being accumulated into a single collection.

Note that the collection process generates gigabytes of data. Most of this data will
be removed when the collection is finished. It is recommended to set the TEMP variable
to a location with adequate space, and preferably on a fast SSD to improve performance,
before running `collect` to avoid running out of disk space.

Linux ARM32 and ARM64 CI collections configured by `superpmi_collect_setup.py`
use Azure Linux 4 ARM64 Helix hosts for both public and internal queues.
The containers remain Debian 12 for ARM32 and Azure Linux 4 for ARM64.

The Aspire collection uses `superpmi_nativeaot_app.py --public_sign` to build its
collection inputs without generating RSA/SHA-1 strong-name signatures or relaxing
the OS crypto policy. Public signing preserves assembly identity; these builds are
collection inputs, not production release artifacts. Other applications retain
their existing signing settings unless `--public_sign` is specified.

### Azure Storage collections

As stated above, you can use the `list-collections` command to see which collections
are available in Azure.

There is also a `download` command to download one or more Azure stored collection
to the local cache, as well as an `upload` command to populate the Azure collection
set.
