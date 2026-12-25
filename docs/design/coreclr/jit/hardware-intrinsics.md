# Hardware intrinsics in RyuJIT

Use this guide to reproduce an intrinsic, trace it from the managed API to machine code, and
decide what to change and test. When investigating a failure, separate what the API promises,
what processor features the compiler can assume, and what the generated code does.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Taking ownership](#taking-ownership)
- [Reproducing behavior on your build](#reproducing-behavior-on-your-build)
- [Worked example: AVX2 shift](#worked-example-avx2-shift)
- [When the compilation mode matters](#when-the-compilation-mode-matters)
- [What ISA support means](#what-isa-support-means)
- [From call to instruction](#from-call-to-instruction)
- [Triaging and prioritizing work](#triaging-and-prioritizing-work)
- [Adding or extending intrinsic support](#adding-or-extending-intrinsic-support)

## Terms and definitions

### Compilation and feature support

| Term | Meaning in this guide |
|---|---|
| RyuJIT; JIT; AOT | RyuJIT translates .NET intermediate language (IL) into machine code. Just-in-time (JIT) compilation does this when CoreCLR needs a method; ahead-of-time (AOT) compilation does it before execution. |
| CoreLib | `System.Private.CoreLib`, the library that defines core types and the managed intrinsic declarations. |
| Execution environment (EE); virtual machine (VM) | The EE supplies information to the JIT and answers its queries. It is the CoreCLR VM for live JIT compilation and the compiler's JIT interface implementation for AOT. |
| Host; target; xarch | The host runs the compiler; the target runs the generated code. In JIT source, xarch is the target-specific code shared by x86 and x64. |
| Instruction set architecture (ISA) | A processor's instruction set. The JIT also uses *ISA* to refer to extensions such as AVX2. |
| Baseline; optimistic set | The baseline is the feature set the compiled image requires. The optimistic set includes features the compiler may use when a guard or prerequisite makes their use safe. |
| ISA dependency; fixup | A dependency reports reliance on a feature being present (positive) or absent (negative). An ISA fixup is a check stored in a ReadyToRun image that the runtime resolves before accepting a method body. |
| ReadyToRun (R2R); NativeAOT | Crossgen2 produces R2R images with precompiled bodies that CoreCLR can use or replace with JIT code. NativeAOT produces a native executable or library without JIT fallback. |
| Tiering; inlining | In a tiered CoreCLR run, a method can start with quick Tier 0 code and later get optimized Tier 1 code. Inlining replaces a call with the called method's body. |

### Intrinsic APIs and operands

| Term | Meaning in this guide |
|---|---|
| Hardware intrinsic; expansion | A hardware intrinsic is a managed API the compiler can recognize and replace with operations it understands directly. This replacement is *expansion*; it can still perform checks or make calls. Not every call expands. |
| Platform-specific; portable | Call `Avx2.ShiftLeftLogical` only when `Avx2.IsSupported` is true. A portable API such as `Vector128.Add` does not require the caller to select an ISA; its managed body and expansion follow the same API contract. |
| SIMD; lane; width | Single instruction, multiple data (SIMD) processes several elements, or *lanes*, at once. `Vector128<int>` has four 32-bit lanes and a total width of 128 bits. Some hardware intrinsics operate on a single value instead. |
| Masking (predication) | A mask selects which lanes participate. An inactive lane may retain an input value (merge) or become zero. Some masked instructions also suppress memory faults for inactive lanes. |
| Operand; immediate; instruction form | An operand is a value an instruction reads or writes. An immediate is a constant encoded in the instruction. Forms can share an assembly name but differ in their operands or encoding. |

### Compiler phases

| Term | Meaning in this guide |
|---|---|
| Import; IR; LIR | The importer translates IL into intermediate representation (IR), nodes describing operations and inputs. Rationalization transitions the JIT to linear IR (LIR), where nodes are ordered for execution. |
| Lowering; containment | Lowering makes operations implementable on the target. Containment encodes an operand within its consuming instruction instead of computing it separately. |
| Register allocation; code generation; emission | The allocator assigns physical registers to values and decides which values must be saved to the stack. Code generation (codegen) selects instructions; the emitter writes their bytes. |

See the [RyuJIT overview](ryujit-overview.md) for the full compiler pipeline and
[Vectors and Intrinsics](../botr/vectors-and-intrinsics.md) for library usage and R2R policy.

## Taking ownership

The JIT intrinsics owner handles recognition, expansion, and generated code. CoreLib owns the
managed API and fallback; the VM and AOT compiler owners share responsibility for feature support
and compiled-image assumptions. For managed API and library-side validation, see
[Maintaining SIMD and hardware intrinsics](../../libraries/maintainers/simd-and-intrinsics.md).
Use the [area-owner directory](../../../area-owners.md) and
[CODEOWNERS][codeowners] to find current reviewers instead of relying on individual contacts.

| First task | What counts as done |
|---|---|
| Verify your setup | Run the [known case](#reproducing-behavior-on-your-build) and identify both the emitted `pause` and the disabled test's expected exception. |
| Learn to investigate | Complete the [AVX2 shift walkthrough](#worked-example-avx2-shift). Explain why a literal and a parameter select different forms and point to the evidence in the dump or disassembly. |
| Take a first issue | Pick a scoped report from the [JIT area queue][jit-issues]. Find or confirm a reproduction, identify the first wrong layer, and turn it into a regression test or route it with evidence. A new ISA is not a good first change. |

Keep the issue and review queues moving: give each actionable report an owner or a clear next
step, and record what is blocking work. Follow the [triage rules](../../../project/issue-guide.md#triage-rules---simplified)
for labels and milestones and the [PR guide](../../../workflow/ci/pr-guide.md#pull-request-ownership)
for review and merge ownership. For suspected security issues, follow the
[private reporting policy](../../../../SECURITY.md#reporting-a-vulnerability), not public triage.

## Reproducing behavior on your build

Start with `X86Base.Pause` to verify your setup, then [trace a shift](#worked-example-avx2-shift)
to compare two instruction forms.

### Build a local test layout

Use the [CoreCLR build guide](../../../workflow/building/coreclr/README.md) to set up the host.
A **Checked** build optimizes the JIT binary while keeping assertions and IR dumps available.
`Core_Root` is the test layout containing matching runtime, JIT, and library binaries. Regenerate
it after rebuilding those components.

Run from the repository root on Windows x64, in PowerShell with no runtime overrides. The
[test build][test-build] selects the managed-only [`Pause_ro` project][pause-project] at priority 1
and creates `Core_Root`. `BuildAsStandalone` makes the test runnable on its own.

On other hosts, use the [CoreCLR test workflow][test-build] for the platform's script syntax.
The examples below exercise x64 code. For work on another target, use an existing test from
that target's [intrinsic test projects][hw-tests] and arrange a run on matching hardware
or a matching CI job before treating the target as covered.

```powershell
.\build.cmd -subset clr+libs -arch x64 -c Checked -lc Release
if ($LASTEXITCODE -ne 0) { throw 'CoreCLR and libraries build failed.' }
$env:BuildAsStandalone = 'true'
.\src\tests\build.cmd x64 checked skipnative priority 1 test JIT\HardwareIntrinsics\X86\X86Base\Pause_ro.csproj
Remove-Item Env:\BuildAsStandalone
if ($LASTEXITCODE -ne 0) { throw 'Intrinsic test build failed.' }
```

For JIT-only edits, rebuild with `.\build.cmd -subset clr.jit -arch x64 -c Checked`
and refresh the layout with `.\src\tests\build.cmd x64 checked generatelayoutonly`.
Rebuild the affected components together if you change the JIT/EE interface.

### Run the enabled and disabled cases

Use [the local `corerun`](../../../workflow/testing/using-corerun-and-coreroot.md) to load
CoreCLR from `Core_Root`, not the installed runtime. Disabling R2R and tiering here gives one
ordinary optimized JIT body. Disable inlining for this check so `Pause` has its own listing.

```powershell
$testRoot = (Resolve-Path .\artifacts\tests\coreclr\windows.x64.Checked -ErrorAction Stop).Path
$env:CORE_ROOT = Join-Path $testRoot 'Tests\Core_Root'
$pauseTest = Join-Path $testRoot 'JIT\HardwareIntrinsics\X86\X86Base\Pause_ro\X86_Pause_ro.dll'
$env:DOTNET_ReadyToRun = '0'
$env:DOTNET_TieredCompilation = '0'
$env:DOTNET_JitNoInline = '1'
$env:DOTNET_JitDisasm = 'Pause'
& "$env:CORE_ROOT\corerun.exe" $pauseTest
if ($LASTEXITCODE -ne 100) { throw "Enabled test returned $LASTEXITCODE." }
$env:DOTNET_EnableHWIntrinsic = '0'
& "$env:CORE_ROOT\corerun.exe" $pauseTest
if ($LASTEXITCODE -ne 100) { throw "Disabled test returned $LASTEXITCODE." }
```

| Run | Evidence to look for |
|---|---|
| Enabled by default | A `pause` instruction in the assembly listing for `IntelHardwareIntrinsicTest.Pause.Program:Pause`. If it's missing, verify that `X86Base.IsSupported` was true and that you're reading the right method. |
| Disabled | The [test][pause-test] expects `PlatformNotSupportedException`. |

The standalone runner returns `100` on success in both cases. That alone does not prove the
enabled path ran. Use a fresh shell for subsequent experiments so overrides do not carry over.

### Read the right output

- **Final instructions or tier:** Use [`JitDisasm`](viewing-jit-dumps.md) for disassembly, the
  assembly listing of generated machine code.
- **First incorrect compiler phase:** Use [`JitDump`](viewing-jit-dumps.md) in a Checked or Debug
  build to see IR and compilation decisions.
- **Missing method:** Check inlining, a skipped branch, a precompiled body, or a stale layout.
  Verify the loaded JIT path in a [native debugger](../../../workflow/debugging/coreclr/debugging-runtime.md)
  if needed.

When reproducing a report, keep its original tiering, profile-guided optimization (PGO), and
stress settings before isolating a change. JIT stress varies compiler decisions to exercise
less common paths. Cross-compiling shows what code was generated, not whether it runs correctly
on the target.

### Worked example: AVX2 shift

Trace `Avx2.ShiftLeftLogical(Vector256<uint>, byte)` to see why the same instruction name
does not imply the same instruction form.

1. **Read the overload.** The [declaration][avx2] names the `VPSLLD` form with an 8-bit immediate
   (`imm8`); another overload takes a `Vector128<uint>` count. A single count applies to all lanes.
   The [test generator][xarch-test-gen] verifies that count 32 yields zero in every lane, unlike
   C# `3u << 32`, which masks the count and returns `3`.
2. **Find the import decision.** Search the [xarch table][xarch-list] for `AVX2` and `ShiftLeftLogical`.
   `HW_Category_IMM` and `HW_Flag_MaybeIMM` indicate that an immediate is possible.
   `HWIntrinsicInfo::isImmOp` distinguishes the integer control from the vector operand.
   For a count not known at compile time, [xarch `impNonConstFallback`][xarch-import] puts the count
   in a vector and can use the register-count form without dispatching on every value.
3. **Compare forms.** From the repository root, create a console app in a scratch directory
   with `.\dotnet.cmd new console -o <directory>`. Replace its `Program.cs` with the sample
   below and build with `.\dotnet.cmd build <directory> -c Release`. In a fresh shell,
   [run its DLL with `corerun`][jit-repro] from the Checked layout. Turn off R2R and tiering
   as in the known case and set
   `DOTNET_JitDisasm` to `*ShiftLiteral* *ShiftParameter*`.
   Compare `vpslld` with an immediate versus a register or memory count. The no-inlining
   attribute keeps the two callers separate so the JIT cannot substitute `Main`'s constant
   for the parameter.
4. **Locate the first wrong step.** If the sample reports that AVX2 is unavailable, neither
   form ran. Investigate feature support first. If the count operand is already wrong after
   import in the JIT dump, start with `impNonConstFallback`. If import is correct, check the
   subsequent IR, register assignment, and emitted operand in order.

```csharp
using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

if (!Avx2.IsSupported)
    throw new PlatformNotSupportedException("The enabled path requires AVX2.");

Vector256<uint> input = Vector256.Create(3u);
if (ShiftLiteral(input) != Vector256.Create(6u) ||
    ShiftParameter(input, 1) != Vector256.Create(6u) ||
    ShiftParameter(input, 32) != Vector256<uint>.Zero)
    throw new InvalidOperationException("Unexpected shift result.");

[MethodImpl(MethodImplOptions.NoInlining)]
static Vector256<uint> ShiftLiteral(Vector256<uint> input) => Avx2.ShiftLeftLogical(input, 1);

[MethodImpl(MethodImplOptions.NoInlining)]
static Vector256<uint> ShiftParameter(Vector256<uint> input, byte count) => Avx2.ShiftLeftLogical(input, count);
```

**Turn a repro into a repository test.** For a missing immediate case, find the `Avx2` /
`ShiftLeftLogical` / `UInt32` rows in the [generator][xarch-test-gen]. The `Imm=32` row uses
[`ImmUnOpTest.template`][imm-unary-template] to check zero results for both direct and
reflection calls. Add a row for an uncovered immediate that reproduces the failure; don't edit
generated files. If the bug needs a normal call with a runtime argument, put the no-inlining
parameter case in a focused `[Fact]` instead of changing the shared template.

Repeat the standalone build above, selecting
[`JIT\HardwareIntrinsics\X86_Avx\Avx2\Avx2_ro.csproj`][avx2-project] instead of `Pause_ro`.
Run `JIT\HardwareIntrinsics\X86_Avx\Avx2\Avx2_ro\X86_Avx2_ro.dll` from `$testRoot` using the
same `corerun`. Check the expected lane values with AVX2 enabled, the unsupported path with
`DOTNET_EnableAVX2=0`, and the operand form in the isolated repro if the fix changes codegen.

### When the compilation mode matters

Use these checks for changes to ISA prerequisites or runtime feature selection. The local JIT
test does not exercise either compiled-image contract.

#### ReadyToRun

From the repository root in a fresh PowerShell session, build and run the
[`HalfEstimateR2R` test][half-r2r-project] against the x64 Checked layout. Use the SDK
selected by the repository build to run Crossgen2 and R2RDump.

```powershell
.\dotnet.cmd --info
if ($LASTEXITCODE -ne 0) { throw 'Repository SDK setup failed.' }
.\src\tests\build.cmd x64 checked skipnative test readytorun\HardwareIntrinsics\X86\HalfEstimateR2R.csproj
if ($LASTEXITCODE -ne 0) { throw 'ReadyToRun test build failed.' }
$testRoot = (Resolve-Path .\artifacts\tests\coreclr\windows.x64.Checked -ErrorAction Stop).Path
$env:CORE_ROOT = Join-Path $testRoot 'Tests\Core_Root'
$env:__TestDotNetCmd = Join-Path (Get-Content .\artifacts\toolset\sdk.txt -TotalCount 1 -ErrorAction Stop) 'dotnet.exe'
& (Join-Path $testRoot 'readytorun\HardwareIntrinsics\X86\HalfEstimateR2R\HalfEstimateR2R.cmd')
if ($LASTEXITCODE -ne 0) { throw "ReadyToRun test wrapper returned $LASTEXITCODE." }
```

Unlike direct `corerun`, the [test wrapper][test-exit] reports `END EXECUTION - PASSED`
and returns `0` after a successful test. It runs Crossgen2 in composite mode (multiple
assemblies) with an AVX2 baseline.
The [test][half-r2r-test] runs R2RDump on the saved image. Estimate wrappers retain calls
instead of emitting 16-bit floating-point estimate instructions and have a negative
`Check_InstructionSetSupport` prerequisite for AVX10v1 (displayed as `Avx512Bf16-`). `Half.Sqrt`
has no such check. When comparing compiler builds, use fresh test output: the
[wrapper][r2r-wrapper] reuses an existing image if its compilation marker is present.

To prove the saved body was **used**, add a temporary
`Console.WriteLine(TestReciprocal((Half)2));` to `TestEntryPoint` and rebuild in fresh test output.
Run the same image twice with R2R enabled and tiering off on a machine that supports AVX10v1:

| Runtime setting | Expected result for `TestReciprocal` |
|---|---|
| `DOTNET_EnableAVX10v1=0` | The negative ISA check matches; [`ReadyToRunInfo::GetEntryPoint`][r2r-entry] returns the saved entry point if the other fixups pass. |
| No ISA override | The negative ISA check fails; `GetEntryPoint` returns no saved body and the method gets JIT-compiled. |

Use the [native debugger](../../../workflow/debugging/coreclr/debugging-runtime.md) to inspect
the entry-point decision for that method with fixups enabled (`fFixups` is true).
`DOTNET_JitDisasm=TestReciprocal` can confirm the fallback compilation. A successful process
alone does not distinguish the two paths. Leave AVX2 enabled: disabling it fails the image's
baseline check, not just this method's prerequisite.

#### NativeAOT

Use the `clr.aot+libs` product build and `nativeaot` test build described in the
[NativeAOT workflow](../../../workflow/building/coreclr/nativeaot.md#building) with its
[test instructions](../../../workflow/building/coreclr/nativeaot.md#running-tests).
The [hardware-intrinsic smoke projects][aot-hw-tests] share [assertions][aot-hw-check]
that check the generated support query and the operation or exception.

| Project | AVX2 configuration |
|---|---|
| `X64Avx` | Dynamic `IsSupported` on an AVX baseline. |
| `X64Avx2` | AVX2 required. |
| `X64Avx_NoAvx2` | AVX2 explicitly excluded. |
| `X64Baseline` | AVX2 support folds to `false`. |

To test runtime **light-up**, copy the test's native executable from its output directory
and run that same binary directly on AVX-capable targets with and without AVX2. The
`Avx2.IsSupported` line should report `(not constant)` on both; expect
`True` and `OK` on one and `False` and `[no CPU support to run body]` on the other.
NativeAOT [detects features at startup][aot-startup]; CoreCLR's `DOTNET_EnableAVX2` switch
does not simulate a different CPU there. Use two CPU configurations, on hardware or in
an emulator or CI environment that exposes the required feature set. Use
[`--codegenopt`][debug-aot] for target compiler dumps rather than setting `DOTNET_JitDump`
on the compiler host.

## What ISA support means

Distinguish what the CPU and OS enable, what the compilation is configured to emit, and
what a compiled method may assume when it runs.

| Where the flags come from | What to inspect |
|---|---|
| CoreCLR JIT | [`EEJitManager::SetCpuInfo`][codeman] combines [platform feature detection](../../../../src/native/minipal/cpufeatures.c) with runtime configuration. |
| AOT | [`InstructionSetHelpers.ConfigureInstructionSetSupport`][isa-config] builds baseline, explicitly unsupported, and optimistic sets. The [managed JIT interface][aot-ee] passes the optimistic set to RyuJIT. |
| JIT initialization | [`Compiler::compSetProcessor`][compiler-init] normalizes the incoming flags, restoring required backend baseline ISAs and deriving vector-width flags. Disabling managed intrinsics does not prohibit baseline instructions in ordinary code. |

### Choosing a dependency helper

The [helpers][compiler] read the configured bits from `opts.compSupportsISA`. The exact query
is implemented on xarch, Arm64, and RISC-V 64; it returns `false` on other targets.

| Helper | Use when | What it reports and returns |
|---|---|---|
| `compExactlyDependsOn(isa)` | The choice can change an observable result or layout. | Reports the enabled bit on the first query, even when false. Returns the EE's answer. |
| `compOpportunisticallyDependsOn(isa)` | An optional improvement has an equivalent fallback. | Asks the exact helper when the bit is set. Otherwise returns `false` without reporting absence. |
| `compHWIntrinsicDependsOn(isa)` | Expanding an explicit intrinsic via `compSupportsHWIntrinsic`. | Reports via the exact helper but returns the configured bit, not the EE's answer. The use can still require a runtime guard. |

- **Recording and caching:** `Compiler::notifyInstructionSetUsage` forwards to
  [`ICorJitInfo::notifyInstructionSetUsage`][corinfo]. `compSupportsISAReported` records which
  ISAs were reported; `compSupportsISAExactly` records affirmative EE answers. Do not call
  the dependency helpers in assertions. On supported targets, use `compIsaSupportedDebugOnly`
  to check the configured bit without recording a dependency.
- **Preserving absence:** `preserveNegativeDependency: true` bypasses both the exact helper's
  report cache and the opportunistic helper's early return for absence. It requests retention
  of a negative prerequisite; it does not change the configured bits or force a `true` answer.
- **Interpreting `false`:** A false result does not prove runtime absence. NativeAOT can
  configure an optimistic feature that the baseline does not guarantee, and Crossgen2 can
  omit a negative prerequisite for CoreLib.

Examples from the implementation:

- **Representation:** Unlike `Vector128<T>`, `Vector<T>` has a width selected for the runtime or
  AOT target. `getCompileTimeVectorTByteLength` uses exact queries for the `VectorT*`
  ISA markers because `Vector<T>` layout must agree with the EE. In contrast,
  `getMaxVectorByteLength` uses opportunistic AVX512 and AVX queries on xarch to determine what
  widths it can use for code generation. Neither is a substitute for the width of a fixed-width API.
- **Encoding:** `canUseVexEncoding` uses an opportunistic AVX query. `compSetProcessor` uses it
  when configuring the emitter. VEX is an x86/x64 instruction encoding; equivalent code can
  use older encodings without requiring AVX to be absent. Dependencies can be reported when
  choosing an encoding, before any particular instruction is emitted.
- **Observable result:** The xarch expansion of `NI_Vector_MultiplyAddEstimate` in
  [the shared importer][hw] calls `compExactlyDependsOn(InstructionSet_AVX2, true)` for floating
  elements. A fused operation rounds once; separate multiply and add can round twice. An R2R body
  selecting the unfused result because AVX2 was absent must not be used where the fused result
  would be selected. The same importer contrasts `ConvertToInt64`, which uses an ordinary
  opportunistic AVX512 query, with `ConvertToInt64Native`, which passes `true` to preserve the
  negative prerequisite because the overflow result can differ. `HWIntrinsicInfo::resolveId`
  also requests preservation when resolving native min/max and shuffle IDs.

### How the same report is used in each compilation mode

| Mode | EE answer and enforcement |
|---|---|
| **CoreCLR JIT** | [`CEEInfo::notifyInstructionSetUsage`][vm-ee] returns the configured answer. No ISA fixup is saved. Tier 0 and optimized code have the same ISA contract but can run different optimizations. |
| **Crossgen2 / R2R** | [The R2R EE][aot-ee] returns the configured answer and records positive and applicable negative prerequisites. If the baseline doesn't guarantee them, `RequiresInstructionSetSupportFixup` requires a per-method fixup. The [VM handler][vm-ee] rejects the saved body on mismatch; CoreCLR can JIT the method instead. |
| **NativeAOT** | [The NativeAOT EE][aot-ee] returns `true` only for an enabled feature guaranteed by the baseline. There is no R2R-style per-method fixup. Explicit intrinsics can still expand for optimistic features, so expansion does not establish that unguarded execution is safe. |

- **R2R and CoreLib:** Crossgen2 generally suppresses negative prerequisites for CoreLib
  except in compiled support-query getters or when explicitly asked to preserve negatives.
  The managed `[CompExactlyDependsOn]` attribute is separate from the C++ helper.
  [`ShouldCodeNotBeCompiledIntoFinalImage`][r2r-ee] uses the attribute to exclude methods if
  a listed ISA's support isn't invariant, or if none is supported and there is no declared
  fallback. See the [CoreLib policy][corelib-policy] for guards and versioning rules.
- **NativeAOT optimistic features:** `resolveId` can leave `IsSupported` dynamic;
  [`HardwareIntrinsicILProvider`][aot-il] supplies a getter that reads feature state.
  On x86, x64, and Arm64, [startup][aot-startup] checks required features and saves detected
  ones for these queries.
- **WebAssembly (Wasm):** RyuJIT resolves support queries against the compilation target,
  without runtime ISA detection.

## From call to instruction

When investigating a wrong result, look for the first phase where the operation or its inputs
stop matching the API contract. Later phases may simply be following a decision made earlier.

### Recognition and import

- **Recognize the call.** `[Intrinsic]` on a [CoreLib method or class][managed] makes it a
  candidate (`CORINFO_FLG_INTRINSIC`), not a guaranteed expansion.
  [`lookupNamedIntrinsic` and `resolveNamedIntrinsic`][import] use the namespace, declaring
  class (including nesting), method name, and signature.
- **Resolve the operation.** The [common `Vector` table][shared-list] and target tables
  ([xarch][xarch-list], [Arm64][arm64-list], [Wasm][wasm-list]) describe intrinsic IDs,
  operand counts, widths, per-element instruction selection, and handling flags.
  The implementing ID can differ from the declaring ISA: AVX10v1 can reuse AVX512 IDs, but
  `HWIntrinsicInfo::resolveId` reports the dependency on the declaring ISA.
- **Import it.** [`Compiler::impHWIntrinsic`][hw] derives types from the signature and metadata,
  checks immediates, and uses table-driven or special handling. It can produce an intrinsic
  node, ordinary IR, or several nodes.

| Support query | What it answers |
|---|---|
| `Avx2.IsSupported` | Whether the platform-specific API is available. The compiler can fold the query to a constant or leave it dynamic. |
| `Vector128<T>.IsSupported` | Whether `T` is a supported element type. |
| `Vector256.IsHardwareAccelerated` | Whether the width meets the JIT's acceleration policy. On xarch, the check uses AVX2 and the preferred vector width; some portable operations can still use AVX. |

**If a call doesn't expand:** Portable APIs can use their managed body. For unavailable platform
APIs, `impUnsupportedNamedIntrinsic` can emit a `PlatformNotSupportedException` directly or
leave a call to the throwing body; some targets build dedicated [throwing stubs][avx2-unsupported].

**If the body calls itself:** `impIntrinsic` marks a non-virtual self-call `mustExpand`, not the
API attribute or the VM. Direct callers can decline expansion, but the standalone body must not
recurse. Test it through a delegate or reflection when changing this path.

### Immediates and fallback

- **Find the operand and bounds.** `[ConstantExpected]` documents the managed expectation; it
  does not validate IL at runtime. `getHWIntrinsicImmOps` and `CheckHWIntrinsicImmRange` select
  and validate the immediate according to the form and signature.
- **Handle a nonconstant value.** The [AVX2 shift](#worked-example-avx2-shift) can use a vector
  count. On Arm64, [`AdvSimd.Insert(Vector128<int>, byte, int)`][advsimd] instead takes a
  lane index in its middle argument. [Import][arm64-import] derives the valid range (0 to 3)
  from the vector and lane sizes. For a runtime index in the standalone body,
  [codegen][arm64-codegen] uses `HWIntrinsicImmOpHelper` to dispatch among constant-index
  forms, with temporaries reserved by the allocator. Preserve required bounds checks, argument
  evaluation, and exceptions.
- **Recover the call when allowed.** An optimized import may retain the method handle while
  waiting for a constant to become known. If expansion still isn't possible,
  [rationalization][rationalize] restores the call and prepares its arguments before LIR.
  Preserve the declared managed vector ABI across that recovery: convert internal `TYP_MASK`
  arguments back to the signature's SIMD type, and convert a vector return to a mask only for an
  internal consumer. Cover a nonconstant immediate that forces recovery as well as direct and
  indirect invocation.

### IR and optimization

[`GenTreeHWIntrinsic`][tree] (`GT_HWINTRINSIC`) carries the ID, operands, SIMD base type (the element
type), and operation width in bytes. Track those independently of the result type (`TypeGet()`).
For example, `GetLower` reads a wider vector and returns a narrower one, an extract can return
a single element, and widening/narrowing conversions can select the instruction using the input
element type.
[`getBaseTypeAndSizeOfSIMDType`][simd] bridges managed type/size information and JIT types.
For example, the shared import of `Vector128<int>` addition uses `gtNewSimdBinOpNode` with
`GT_ADD`. [The IR factory][gentree] selects `NI_X86Base_Add`, `NI_AdvSimd_Add`, or
`NI_PackedSimd_Add` for the target. Optimizations can use the same factory without any
corresponding managed call.

- **Legalization vs. optimization:** [Morph][morph] rewrites IR both to make it valid for
  later phases and to improve it. Keep the required rewrites separate from optional ones.
- **Equivalence:** [Folding][gentree] simplifies operations, such as evaluating a constant
  expression at compile time. [Value numbering][vn] tracks expressions that compute the
  same value. Preserve lane boundaries, signedness, overflow, and floating-point rules
  (rounding, NaNs, signed zero), as well as memory effects, exceptions, and argument
  evaluation order and count.
- **Example:** `fgMorphHWIntrinsicRequired` can replace integral `Equals(mask, Zero)` by
  inverting the mask or reversing its comparison. This works only if `IsVectorPerElementMask`
  proves every element is all bits set or zero: an arbitrary nonzero element would not
  invert to zero.
- **Hidden state:** SVE first-faulting loads depend on and update the first-fault register (FFR).
  Preserve the `SetFfr`/load/`GetFfr` dependency even when the loaded vector is unused, and ensure
  each codegen family that receives lowering's extra FFR operand restores it before the instruction.
  Do not model the operation as a pure load. The first-faulting load test template validates both
  data and post-load FFR over bounded memory.

### Lowering and containment

[`LowerHWIntrinsic` on xarch][lowerxarch] and [Arm64][lowerarm] legalizes target forms.
`ContainCheckHWIntrinsic` decides which operands can be encoded in the consuming instruction.

- **Memory operands:** Check operand position, encoding, width, alignment, and
  `IsSafeToContainMem`. Changing the timing or width of a load can change behavior.
  xarch can fold eligible loads into arithmetic instructions; Arm64 typically needs a
  separate load. [Wasm instructions take values from an operand stack][wasm-lower].
- **Width:** xarch and Arm64 can remove `GetLower` or certain `ToVector*Unsafe` nodes when
  another intrinsic reads the register at the required width. The memory source still must
  cover the access; a call, store, or return may need the full value, including any width
  required by calling and layout rules (the application binary interface, or ABI).
  AVX2 gathers load from multiple addresses: the index vector's width selects the
  vector-indexed address encoding (VSIB), so dropping its width-changing node changes the form.
- **Masks:** A vector mask with all bits set or clear per lane, an AVX512 mask-register bit
  (`TYP_MASK`), and an Arm64 Scalable Vector Extension (SVE) predicate are different
  representations. Use the [xarch][xarch-list] and [SVE][sve-list] metadata to check which
  lanes the mask governs, merge vs. zero semantics, and whether it changes memory faults.
  `GenTree::isEmbeddedMaskingCompatible` rejects potentially faulting contained loads because
  the x86/x64 EVEX encoding can suppress faults on masked-off lanes. It also excludes narrowing
  forms such as `vcvttpd2dq`: the mask applies per converted destination element, but the source
  width determines how many conversions there are.

### Register allocation, code generation, and encoding

- **Allocate registers.** After lowering, [linear-scan register allocation (LSRA)](lsra-detail.md)
  uses `BuildHWIntrinsic` ([xarch][lsraxarch], [Arm64][lsraarm64]) to constrain registers, record
  reads (`uses`) and writes (`defs`), and reserve temporaries. Check which operands can share a
  register, which registers are overwritten, and whether a form needs fixed or consecutive
  registers or multiple results.
- **Keep operands live until their last use.** Arm64 `AdvSimd.Insert` copies the input vector
  to the destination before reading the inserted data. `delayFree` prevents the destination
  from overwriting separately allocated inserted data before that read.
- **Select and encode the form.** `genHWIntrinsic` ([xarch][xarch-codegen], [Arm64][arm64-codegen],
  [Wasm][wasm-codegen]) selects the instruction form. Special handling can be needed for tied
  source and destination registers, runtime selection of immediates, or encoded rounding modes.
  Check the chosen form and scratch registers against the instruction specification and allocator
  constraints. The [xarch instruction table][ins-xarch] and [emitter][emit-xarch] define the
  register and memory encodings; the **tuple type** of a memory form helps determine how to scale
  a compressed EVEX address offset.

## Triaging and prioritizing work

### Intake and routing

1. **Capture the failure.** Record the exact overload, inputs, call pattern, and expected
   and actual result. Include the last good and first failing builds if known, target, OS,
   compilation mode and tier, and overrides. For a continuous integration (CI) failure, use
   [Build Analysis][build-analysis] and the [CI repro guide][ci-repro] to recover the original setup.
2. **Isolate the first difference.** Save the smallest reproduction. Verify support, then
   vary one input or setting at a time. Look for the first wrong support query, IR, or instruction.
3. **Hand off evidence.** Attach the command, result, and relevant JIT output to the issue.
   Mark untested configurations and separate observed behavior from suspected cause. A source
   search or generated explanation can suggest where to look, not prove a path ran.

Route by the first broken boundary, not by the test directory or API name. Use one primary
area label, and bring in the other owners when the behavior crosses a boundary.

| What the evidence shows | Where to start |
|---|---|
| Wrong portable semantics or an incorrect managed fallback, declaration, or unsupported stub | `area-System.Runtime.Intrinsics`; compare the managed result with the expanded result and include the JIT owner if they differ. |
| Correct API contract and support query, but a wrong result or instruction in expanded code | `area-CodeGen-coreclr`; find the first wrong import, IR rewrite, operand form, or encoding. A register-sensitive failure warrants the failing allocation and stress configuration. |
| Wrong feature state before import | `area-VM-coreclr` and the target platform owner for CoreCLR detection or configuration; include the JIT owner for changed flag interpretation. |
| Compiler baseline, image prerequisite, or dynamic query is wrong | `area-ReadyToRun` or `area-NativeAOT-coreclr` with the JIT owner. Compare configured flags, the EE response, emitted code, and image or runtime checks. |

### What to prioritize

Use the [issue process](../../../project/issue-guide.md#milestones) to agree on ownership
and priority.

| Kind of work | Decision |
|---|---|
| Wrong results, unexpected faults, broken support or fallback | Fix these before expanding coverage. Check affected deployment modes and variants of shared code, not just the first failing overload. |
| Optimization | Require a representative workload and before/after code or performance evidence before adding lowering or encoding complexity. Check shared changes for collateral regressions per the [performance guidelines](../../../project/performance-guidelines.md). |
| New coverage | An approved API missing expansion can usually get a focused implementation and tests. A new public overload needs API review. A new ISA needs agreement on detection, implied ISAs, supported targets, and AOT baselines. |

## Adding or extending intrinsic support

1. **Start with the contract.** Find an existing intrinsic with the same ISA, signature shape,
   and encoding constraints. For a portable API, establish which results must be identical across the
   managed and native paths. For a platform API, verify the declaring ISA, nested-class
   variants, immediate ranges, and unsupported behavior. Follow the
   [API review process](../../../project/api-review-process.md) for public additions and keep
   CoreLib's implementation, unsupported stubs, and [reference surface][ref] (the API
   declarations consumers compile against) consistent.
2. **Add ISA plumbing only if the feature needs it.** A new overload in an existing ISA and a
   new feature bit are different changes. [`InstructionSetDesc.txt`][isa-desc] is the source
   for managed names, JIT ISA groups, implication rules, and stable R2R identifiers. Regenerate
   the managed and native tables with the [ThunkGenerator scripts][thunks] (`gen.bat` or `gen.sh`).
   Don't renumber existing R2R IDs. The generator updates the
   [JIT/EE version](../../../project/updating-jitinterface.md); rebuild its consumers together.
   Check CPU/OS detection, VM flags and configuration, AOT baseline/optimistic policy, the
   [AOT feature flag mapping][aot-features], and the JIT lookup ranges as applicable. ISA groups
   are not necessarily one-to-one with managed classes: `Fma` and `Avx2` both map to
   `InstructionSet_AVX2` on xarch.
   Layout or calling-convention changes also need agreement with the EE/type system.
3. **Carry the operation through the pipeline.** Prefer a table entry and shared importer or
   IR helper when their contracts fit. Add special handling only where required by semantics or
   encoding. Trace the constant and nonconstant paths, the managed body or unsupported path,
   and any ISA decisions in an optimization or in the emitter. Check that the selected forms
   work without optimizations and that lowering, containment, LSRA, and codegen agree on access
   sizes, register classes, aliasing rules, and temporaries.

### Validation checklist

Use the [hardware-intrinsic test projects][hw-tests]. Many cases come from
[generators and templates][test-gen] invoked by project targets such as
[xarch's generator target][test-target]. Check results separately from instruction forms.
When using a merged runner (one process for multiple test cases), inspect its
`.testResults.xml` for the expected cases and results; exit code `100` alone is not a pass.
Check that CPU guards did not skip the path you intended to validate.

| Change under test | Evidence to collect |
|---|---|
| Managed and expanded results | Affected widths, element types, immediate bounds, and constant and runtime controls. Cover direct and indirect invocation when the intrinsic has a recursive body. |
| Support and fallback | Enabled and disabled results on relevant targets. In a fresh CoreCLR process, use the matching feature switch (for example `DOTNET_EnableAVX2=0`) or `DOTNET_EnableHWIntrinsic=0`. |
| AOT prerequisites or runtime light-up | Use the [compilation-mode checks](#when-the-compilation-mode-matters); confirm the saved prerequisite or runtime query, and which code actually ran. |
| Instruction or register constraints | Use [FileCheck](../../../workflow/testing/coreclr/disasm-checks.md) for invariant instruction forms, not incidental registers. Include stress configurations for containment, operand overlap, or register constraints. |
| Shared lowering or encoding | Use [SuperPMI][superpmi] to replay recorded JIT compilations and compare assembly beyond the new overload. |

### Carry the change through review

- **Show the fix.** Link the owning issue. For a regression, show the focused test failing
  before the fix and passing after it. Include the relevant instruction or ISA evidence
  when the change affects generated code or availability.
- **Get the right reviews.** Ask the owners of both sides of a changed contract to review it
  (for example, JIT and ReadyToRun for a new image prerequisite). State the architectures,
  feature states, and compilation modes tested, and who will cover any remaining cases.
- **Follow CI to a decision.** Use [Build Analysis][build-analysis] to separate regressions
  from known failures. If relevant coverage is missing, keep the change open and arrange
  the run; an unrelated failure does not establish that the affected lane passed.

[codeman]: ../../../../src/coreclr/vm/codeman.cpp
[compiler-init]: ../../../../src/coreclr/jit/compiler.cpp
[compiler]: ../../../../src/coreclr/jit/compiler.h
[corinfo]: ../../../../src/coreclr/inc/corinfo.h
[vm-ee]: ../../../../src/coreclr/vm/jitinterface.cpp
[aot-ee]: ../../../../src/coreclr/tools/Common/JitInterface/CorInfoImpl.cs
[r2r-ee]: ../../../../src/coreclr/tools/aot/ILCompiler.ReadyToRun/JitInterface/CorInfoImpl.ReadyToRun.cs
[aot-il]: ../../../../src/coreclr/tools/aot/ILCompiler.Compiler/Compiler/HardwareIntrinsicILProvider.cs
[aot-startup]: ../../../../src/coreclr/nativeaot/Runtime/startup.cpp
[aot-features]: ../../../../src/coreclr/tools/aot/ILCompiler.Compiler/Compiler/HardwareIntrinsicHelpers.Aot.cs
[corelib-policy]: ../botr/vectors-and-intrinsics.md#crossgen2-adjustment-to-rules-for-systemprivatecorelibdll
[isa-config]: ../../../../src/coreclr/tools/Common/InstructionSetHelpers.cs
[isa-desc]: ../../../../src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
[thunks]: ../../../../src/coreclr/tools/Common/JitInterface/ThunkGenerator/
[managed]: ../../../../src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/
[ref]: ../../../../src/libraries/System.Runtime.Intrinsics/ref/System.Runtime.Intrinsics.cs
[avx2]: ../../../../src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/X86/Avx2.cs
[avx2-unsupported]: ../../../../src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/X86/Avx2.PlatformNotSupported.cs
[advsimd]: ../../../../src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/Arm/AdvSimd.cs
[import]: ../../../../src/coreclr/jit/importercalls.cpp
[hw]: ../../../../src/coreclr/jit/hwintrinsic.cpp
[shared-list]: ../../../../src/coreclr/jit/hwintrinsiclist.h
[xarch-list]: ../../../../src/coreclr/jit/hwintrinsiclistxarch.h
[arm64-list]: ../../../../src/coreclr/jit/hwintrinsiclistarm64.h
[wasm-list]: ../../../../src/coreclr/jit/hwintrinsiclistwasm.h
[sve-list]: ../../../../src/coreclr/jit/hwintrinsiclistarm64sve.h
[xarch-import]: ../../../../src/coreclr/jit/hwintrinsicxarch.cpp
[arm64-import]: ../../../../src/coreclr/jit/hwintrinsicarm64.cpp
[tree]: ../../../../src/coreclr/jit/gentree.h
[gentree]: ../../../../src/coreclr/jit/gentree.cpp
[morph]: ../../../../src/coreclr/jit/morph.cpp
[vn]: ../../../../src/coreclr/jit/valuenum.cpp
[simd]: ../../../../src/coreclr/jit/simd.cpp
[rationalize]: ../../../../src/coreclr/jit/rationalize.cpp
[lowerxarch]: ../../../../src/coreclr/jit/lowerxarch.cpp
[lowerarm]: ../../../../src/coreclr/jit/lowerarmarch.cpp
[wasm-lower]: ../../../../src/coreclr/jit/lowerwasm.cpp
[lsraxarch]: ../../../../src/coreclr/jit/lsraxarch.cpp
[lsraarm64]: ../../../../src/coreclr/jit/lsraarm64.cpp
[xarch-codegen]: ../../../../src/coreclr/jit/hwintrinsiccodegenxarch.cpp
[arm64-codegen]: ../../../../src/coreclr/jit/hwintrinsiccodegenarm64.cpp
[wasm-codegen]: ../../../../src/coreclr/jit/hwintrinsiccodegenwasm.cpp
[ins-xarch]: ../../../../src/coreclr/jit/instrsxarch.h
[emit-xarch]: ../../../../src/coreclr/jit/emitxarch.cpp
[hw-tests]: ../../../../src/tests/JIT/HardwareIntrinsics/
[test-gen]: ../../../../src/tests/Common/GenerateHWIntrinsicTests/
[xarch-test-gen]: ../../../../src/tests/Common/GenerateHWIntrinsicTests/GenerateHWIntrinsicTests_X86.cs
[imm-unary-template]: ../../../../src/tests/JIT/HardwareIntrinsics/X86/Shared/ImmUnOpTest.template
[avx2-project]: ../../../../src/tests/JIT/HardwareIntrinsics/X86_Avx/Avx2/Avx2_ro.csproj
[test-target]: ../../../../src/tests/JIT/HardwareIntrinsics/X86/Directory.Build.targets
[superpmi]: ../../../../src/coreclr/scripts/superpmi.md#asm-diffs
[test-build]: ../../../workflow/testing/coreclr/testing.md#building-an-individual-test
[jit-repro]: ../../../workflow/testing/using-corerun-and-coreroot.md#running-apps-with-corerun
[pause-project]: ../../../../src/tests/JIT/HardwareIntrinsics/X86/X86Base/Pause_ro.csproj
[pause-test]: ../../../../src/tests/JIT/HardwareIntrinsics/X86/X86Base/Pause.cs
[half-r2r-project]: ../../../../src/tests/readytorun/HardwareIntrinsics/X86/HalfEstimateR2R.csproj
[half-r2r-test]: ../../../../src/tests/readytorun/HardwareIntrinsics/X86/HalfEstimateR2R.cs
[r2r-wrapper]: ../../../../src/tests/Common/CLRTest.CrossGen.targets
[test-exit]: ../../../../src/tests/Common/CLRTest.Execute.Batch.targets
[r2r-entry]: ../../../../src/coreclr/vm/readytoruninfo.cpp
[aot-hw-tests]: ../../../../src/tests/nativeaot/SmokeTests/HardwareIntrinsics/
[aot-hw-check]: ../../../../src/tests/nativeaot/SmokeTests/HardwareIntrinsics/Program.cs
[debug-aot]: ../../../workflow/debugging/coreclr/debugging-aot-compilers.md#built-in-debugging-aids-in-the-managed-compilers
[build-analysis]: ../../../workflow/ci/failure-analysis.md
[ci-repro]: ../../../workflow/ci/triaging-failures.md
[codeowners]: ../../../../.github/CODEOWNERS
[jit-issues]: https://github.com/dotnet/runtime/issues?q=is%3Aissue+is%3Aopen+label%3Aarea-CodeGen-coreclr
