# SoA prototype benchmarks

These BenchmarkDotNet tests compare a Windows x64 CoreCLR build from `main` with a build from the prototype branch. Prepare one Core_Root for each build with its matching VM, JIT, CoreLib, LINQ, and System.Collections.

Build the benchmark from a directory outside the runtime checkout so the installed SDK can target .NET 10. Pass the project path explicitly.

```powershell
dotnet build <project-path> -c Release -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false
```

Run each configuration in a fresh `corerun` process. The in-process BenchmarkDotNet toolchain measures the selected CoreCLR directly. Use the same benchmark assembly, P-core mask, and runtime settings for each run. The runner applies and verifies affinity before benchmarking.

```powershell
$env:DOTNET_ReadyToRun = '0'
$env:DOTNET_TieredCompilation = '0'
$env:DOTNET_ExperimentalSoa = '0'
& <main-core-root>/corerun.exe <benchmark-dll> <P-core-mask-hex> main-aos --filter '*'

$env:DOTNET_ExperimentalSoa = '1'
foreach ($mode in 'pr-aos', 'pr-soa1', 'pr-soa2', 'pr-soa3') {
    & <prototype-core-root>/corerun.exe <benchmark-dll> <P-core-mask-hex> $mode --filter '*'
}
```

If the Core_Root contains a different version of Roslyn, copy the benchmark output's `Microsoft.CodeAnalysis.dll` and `Microsoft.CodeAnalysis.CSharp.dll` into the two test roots so BenchmarkDotNet loads the versions it was compiled against.

`main-aos` and `pr-aos` use the same unmarked ticket type. The three SoA modes use types with one, two, and three marked fields. All modes populate 262,144 tickets with the same data and verify the expected array layout and binary search results before timing. The one-column ticket marks only Distance. The two-column ticket also marks Cost, and the three-column ticket adds Station. The Cost lookup can use the specialized decimal-column search only when Cost is marked.

`OrdinaryCode` runs on both AoS configurations and covers unmarked arrays, spans, lists, and ref locals. Each binary-search benchmark measures a batch of 512 queries. The ticket batch uses equal counts of hits and misses. `QueueOperations` measures a batch of 8,192 items with predetermined priorities. It runs in both AoS configurations and uses the independent split-storage switch in the final SoA process. These tests measure selected steady-state operations with tiering off.

## Published results

The main build is `cd611b8cdfb0c92ba06b2d15451cdbcd173a2d8a` and the prototype build is `ce39fd435d7c64631e00801d0fec3cfc164ac862`. The [combined BenchmarkDotNet CSV](results/windows-x64-bdn.csv) includes the individual run means, errors, and allocation reports. Interleave the five configurations three times on one P-core. The published runs used mask `0x1`, three warmup iterations, and seven measurement iterations. Take the median of the three reported means per case. The allocation column describes managed allocations per operation.

For the [binary-search diagnostic](results/binary-search-rejit-on-attach.csv), run `pr-soa1` with `--filter '*ColumnOperations*ArrayBinarySearch*'`, setting `DOTNET_ProfApi_RejitOnAttach` to `0` or `1` in separate processes. Use the same builds, data, affinity, and remaining runtime settings. Each reported time covers 512 queries. The main matrix uses the default setting.
