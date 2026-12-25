# Hardware intrinsics API guidelines

This document covers authoring and reviewing the `System.Runtime.Intrinsics` API surface: the
cross-platform `Vector64/128/256/512<T>` types and the platform-specific ISA classes in
`System.Runtime.Intrinsics.X86`, `.Arm`, and `.Wasm`. For *consuming* these APIs in library code, see
[vectorization-guidelines.md](vectorization-guidelines.md). For JIT internals, see
the [RyuJIT hardware intrinsics guide](../design/coreclr/jit/hardware-intrinsics.md) and
[Arm64-specific design notes](../design/features/arm64-intrinsics.md). For library usage and
ReadyToRun policy, see
[Vectors and Intrinsics](../design/coreclr/botr/vectors-and-intrinsics.md).

## Where things live

| Piece | Location |
|---|---|
| Cross-platform vector types | `src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/Vector*.cs`, `Vector*_1.cs` |
| ISA classes | `src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/{X86,Arm,Wasm}/<Isa>.cs` |
| Not-supported stubs | `<Isa>.PlatformNotSupported.cs` beside each ISA class |
| Trimming substitutions | `src/libraries/System.Private.CoreLib/src/ILLink/ILLink.Substitutions.No{X86,Arm,Wasm}Intrinsics.xml`: `get_IsSupported` substitutions returning `false` for ISA types where the corresponding architecture support is not built |
| Build inclusion | `System.Private.CoreLib.Shared.projitems` (`SupportsX86Intrinsics`, `SupportsArmIntrinsics`, `$(NotSupportedOnMono)`) |
| Reference assembly | `src/libraries/System.Runtime.Intrinsics/ref/System.Runtime.Intrinsics.cs` |
| JIT intrinsic tables | `src/coreclr/jit/hwintrinsiclist.h` (shared portable operations), `hwintrinsiclistxarch.h`, `hwintrinsiclistarm64.h`, `hwintrinsiclistarm64sve.h`, `hwintrinsiclistwasm.h` |
| JIT import/codegen | `src/coreclr/jit/hwintrinsic*.cpp` |
| ISA definitions for JIT, R2R, and NativeAOT | `src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt` (regenerate with `gen.sh`/`gen.bat` in that directory) |
| Mono | `src/mono/mono/mini/simd-intrinsics.c` |
| Library tests | `src/libraries/System.Runtime.Intrinsics/tests/` |
| JIT tests | `src/tests/JIT/HardwareIntrinsics/`, generated from `src/tests/Common/GenerateHWIntrinsicTests/` |

A new API is complete only when the managed surface, the ref assembly, the PNSE stub (for ISA APIs),
the JIT support for every relevant target, and tests all agree. Managed compositions do not require
their own JIT table entry.

## ISA class shape

```csharp
[Intrinsic]
[CLSCompliant(false)]
public abstract class Avx2 : Avx
{
    internal Avx2() { }

    public static new bool IsSupported { get => IsSupported; }

    [Intrinsic]
    public new abstract class X64 : Avx.X64
    {
        internal X64() { }
        public static new bool IsSupported { get => IsSupported; }
    }

    /// <summary>
    ///   <para>__m256i _mm256_abs_epi8 (__m256i a)</para>
    ///   <para>  VPABSB ymm1,         ymm2/m256</para>
    ///   <para>  VPABSB ymm1 {k1}{z}, ymm2/m256</para>
    /// </summary>
    public static Vector256<byte> Abs(Vector256<sbyte> value) => Abs(value);
}
```

- The class is `abstract` with an `internal` constructor and derives from the ISA it implies, so a
  derived class's `IsSupported` implies its base's.
- Use the declaring class's `IsSupported`, not raw CPUID alone: support depends on the process
  architecture, CPU/OS capabilities, and runtime configuration. ISA intrinsics have no portable
  software-emulation contract when support is false.
- JIT-implemented ISA methods use self-recursive bodies. The JIT replaces them with intrinsic
  expansion or an unsupported-platform throw, including for indirect invocation (reflection,
  delegates). Managed wrappers such as `X86Base.CpuId` can instead call runtime helpers.
- 64-bit-only instructions go in a nested `X64` (x86) or `Arm64` (Arm) class deriving from the base
  ISA's nested class.
- A nested class that hides an inherited nested class of the same name is declared `new` and derives
  from it (`public new abstract class X64 : Avx.X64`). When the base ISA has no counterpart, omit
  `new` and follow the existing family's base choice; some `V512` classes derive from another ISA and
  others declare no base type.
- AVX-512 width variants use nested classes: `Avx512F.VL` for 128/256-bit forms and `Avx10v1.V512`
  for 512-bit forms. Follow the existing pattern for the ISA family rather than inventing a new nesting.
- Experimental managed API surfaces carry `[Experimental]` with a diagnostic ID from
  `src/libraries/Common/src/System/Experimentals.cs` (for example `Sve`). This describes the .NET
  API's stability, not whether the hardware ISA specification is final.
- The PNSE file declares the identical surface; every method throws `PlatformNotSupportedException`
  and `IsSupported` returns `false`. Keep both files in sync so unsupported configurations expose the
  same API and throw rather than silently losing a member.

## Naming and signatures

- Names describe the operation in .NET terms, not the mnemonic: `Add`, `AbsoluteDifference`,
  `MultiplyAddEstimate`, `ShiftLeftLogical`. Reuse the established name when the same operation
  exists on another ISA or on `Vector128`; consistency across `X86`, `Arm`, `Wasm`, and the
  cross-platform API is a review requirement.
- Overloads cover the element types the instruction supports, each mapping to one encoding. Do not add
  an overload that needs emulation; that belongs on the cross-platform API.
- The return element type follows the result's meaning, which may differ from the input (`Abs` of
  `sbyte` returns `byte`).
- Scalar forms use a `Scalar` suffix; operations returning a mask on AVX-512 or SVE follow the existing
  `Mask` naming for that ISA.
- XML docs list the C/C++ intrinsic and each instruction encoding (VEX and EVEX on x86; A32 and A64 on
  Arm). They are the contract that ties the API to the hardware.

## Immediate operands

- Immediate-control parameters use `byte` (or the narrowest fitting type) and are annotated with
  `[ConstantExpected]`, with `Min`/`Max` when the expected range is narrower than the type. The attribute
  informs tooling; it does not make nonconstant arguments illegal. A value can also become constant
  after inlining. Preserve the exact overload's nonconstant and out-of-range behavior rather than
  adding a compile-time-constant requirement.
- When a non-constant is passed, the JIT emits a jump-table fallback (or a call to a fallback path) and,
  for intrinsics whose valid range is narrower than `imm8`, a bounds check that throws
  `ArgumentOutOfRangeException`. JIT table flags control this:
  `HW_Flag_FullRangeIMM`, `HW_Flag_NoJmpTableIMM`, and, on x86, `HW_Flag_MaybeIMM` for intrinsics that
  have both an immediate overload and a vector-operand overload under one name.
- Rounding-mode controls (`FloatRoundingMode` on AVX-512 conversions and arithmetic) are immediate
  operands. Some IDs that accept a rounding mode also have integer-conversion overloads where the
  trailing integer is data. The JIT distinguishes the rounding form by intrinsic ID and operand
  count; the capability flag and integer operand type alone are insufficient.
- Check the inclusive lower and upper bounds for the exact overload. Arm shift and selected-lane
  operations need not accept zero or the whole byte range. Derive a lane selector's range from the
  vector being indexed, not the result width; test constants at both limits, nonconstant valid
  values, and invalid values where the API defines validation.

## Operand shape and memory addressing

- Track each input's vector width, element width and signedness independently of the result.
  Widening adds with two narrow inputs and with one already-wide input need different encodings.
  A reduction returning `Vector64<T>` can still consume a `Vector128<T>`; selecting its instruction
  size from the return type silently drops input lanes. Inspect the managed signature, JIT metadata
  and generated test oracle together.
- Distinguish numeric widening from zero-extension of a narrow result's bits. AVX10v2's
  `ConvertToSByteWithSaturationAndZeroExtendToInt32` saturates to an `sbyte` and then zero-extends
  that byte into each `int` lane: a converted `-1` becomes `255`, not `-1`. Negative test inputs
  distinguish these contracts; an ordinary signed cast is not an equivalent oracle.
- Keep byte offsets separate from element indices. For example, `Sve.ScatterWithByteOffsets`
  must not apply the element-size scaling used by an indexed scatter; signed and unsigned offsets
  also require the appropriate extension. Check the self-call in the managed intrinsic body as
  well as codegen: forwarding to a similarly named intrinsic can change indirect-call behavior.
  Audit the corresponding gather, scatter, narrowing and first-faulting families for the same
  distinction instead of fixing only one overload.
- The test oracle must use the same documented units without reproducing the implementation's
  mistake. Use elements wider than a byte and nonzero offsets to expose accidental scaling.
  Scatter tests need non-overlapping destinations for deterministic expected values, including
  the entire stored element, not merely distinct starting offsets. See
  [`SveScatterVector.template`](/src/tests/JIT/HardwareIntrinsics/Arm/Shared/SveScatterVector.template)
  and its inputs in
  [`Arm/SveTests.cs`](/src/tests/Common/GenerateHWIntrinsicTests/Arm/SveTests.cs).
- For a masked memory API, determine which accesses the predicate suppresses before replacing it
  with `ConditionalSelect`; selecting values after an unmasked load is not equivalent, because the
  unmasked load can fault. Test an all-false mask with an otherwise faulting address and mixed
  active/inactive masks, as
  [`SveLoad2xVectorAndUnzipTest.template`](/src/tests/JIT/HardwareIntrinsics/Arm/Shared/SveLoad2xVectorAndUnzipTest.template)
  does, not only all-true masks.

## JIT table coupling

- Methods recognized directly by the JIT map to `HARDWARE_INTRINSIC` entries. The ten instruction
  slots are indexed by base type (`sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`,
  `float`, `double`). For table-driven codegen, `INS_invalid` marks an unavailable encoding; special
  import/codegen can implement operations without a directly listed instruction.
- Lookup is by JIT ISA and method name. The JIT ISA is the JIT-name column of
  `src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt`, not the managed class:
  several managed classes share one JIT ISA (for example `Ssse3` maps to `X86Base` and `Avx512BW` to
  `AVX512`), so same-named methods on those classes share one entry. A new overload must be valid under
  the existing entry's category and flags or needs a distinct entry.
- `Sse` through `Sse42` and `Popcnt` use `X86Base`; `Bmi1`, `Bmi2`, `Fma`, and `Lzcnt` use `AVX2`.
  AVX-512 groups are `AVX512`, `AVX512v2`, and `AVX512v3`; AVX10 has its own support groups and can
  alias operation IDs from AVX-512. Preserve the declaring ISA's support check when sharing an ID.
  Managed class inheritance and nested `VL`/`V512` names are not separate CPU feature bits.
- `AvxVnniInt8` and `AvxVnniInt16` share the `AVXVNNIINT` JIT group; its VEX detection requires both
  CPUID bits. The `AVXVNNIINT_V512` group is separate and depends on AVX10v2. Do not equate an
  individual CPUID bit with managed support, or API availability with the encoding the emitter may
  use. Check `cpufeatures.c`, `InstructionSetDesc.txt`, class lookup, and emitter selection together.
- In instruction metadata, `Input_*Bit` describes the scalar or broadcast memory-operand width, not
  necessarily the arithmetic element width. Check it against the instruction's memory tuple when
  adding EVEX embedded-broadcast support.
- Mono's SIMD dispatcher matches some types by method name without requiring `[Intrinsic]`. Do not add
  overloads of recognized method names whose signatures Mono's handler cannot accept.

## Cross-platform vector APIs

- `Vector128.Foo` must have the same contract on every platform and a software fallback that is the
  reference behavior. Platform lowering is an implementation detail.
- Floating-point semantics follow the scalar API's contract (see
  [floating-point-guidelines.md](floating-point-guidelines.md)): correctly rounded operations match
  exactly, and approximated functions meet the documented accuracy and special-value behavior. APIs
  whose results intentionally vary by platform document it; new ones use the `Native` or `Estimate`
  suffix.
- `Min`/`Max` and their magnitude variants follow IEEE 754:2019: propagate NaN and order `-0` below
  `+0`; magnitude ties select the negative value for minimum and the positive value for maximum.
  The `*Number` variants select the number when exactly one operand is NaN. `MinNative`/`MaxNative`
  allow platform-specific NaN and signed-zero behavior; ISA-specific min/max follow their instruction,
  not the portable API.
- Floating-to-integer `ConvertToInt32`/`Int64`/`UInt32`/`UInt64` truncate toward zero, saturate on
  overflow, and map NaN to zero. Their `Native` variants permit platform-specific overflow/NaN results.
- Portable shifts mask the count by element bit width minus one, including for byte and short
  elements. ISA-specific shift instructions can have different out-of-range behavior.
- `FusedMultiplyAdd` guarantees one rounding. `MultiplyAddEstimate` permits either fused or unfused
  evaluation; it does not guarantee bitwise agreement across hardware. Horizontal reductions such as
  `Sum` are not element-wise operations; verify their evaluation order separately.
- `Native`/`Estimate` variation across hardware is not permission for direct and indirect calls to the
  same API to disagree within one process, or for results to change between ReadyToRun and JIT tiers.
- `Vector*.Equals` produces per-element comparison masks and `==` requires every lane to compare
  equal, so NaN does not equal itself. The instance `Vector*<T>.Equals` follows scalar `Equals`
  semantics, including NaN equality.
- And-not operand order differs by API. x86 `AndNot(left, right)` computes `~left & right`;
  `Vector128.AndNot(left, right)` and Arm `AdvSimd.BitwiseClear(value, mask)` compute
  `left & ~right`. Swap operands when mapping between them and test with asymmetric inputs.
- Legacy non-generic `Vector` comparisons over `Vector<float>`/`Vector<double>` (for example
  `GreaterThan`) return `Vector<int>`/`Vector<long>` and win overload resolution over the generic
  form; `Vector128/256/512` comparisons return `Vector*<T>`. Do not assume the mask type matches
  across the families.
- `Vector*<T>.IsSupported` describes element-type support, not hardware acceleration. Unsupported
  element types throw `NotSupportedException` from vector operations. Supported portable vectors
  remain usable when `IsHardwareAccelerated` is false; lack of an ISA is not a PNSE condition for them.
- New cross-platform APIs land on `Vector64` (where applicable), `Vector128`, `Vector256`,
  `Vector512`, and `Vector<T>` together, plus the internal `ISimdVector<TSelf, T>` so shared generic
  kernels can use them.
- Methods recognized directly by the JIT have entries in the per-architecture tables; shared
  portable operations also use the `Vector` group. Managed compositions (for example `Vector128.Exp`)
  need no table entry. `[Intrinsic]` is not a substitute for checking actual JIT or Mono recognition.

## Library code that uses ISA classes in CoreLib

- Every use of a non-baseline ISA intrinsic, or of a helper marked `[CompExactlyDependsOn(typeof(Isa))]`,
  must be protected either by an enclosing `if (Isa.IsSupported)` check or by the containing method
  itself carrying `[CompExactlyDependsOn(typeof(Isa))]`. The attribute tells ReadyToRun the method's
  meaning depends on that ISA, so it is not precompiled with a different answer than the JIT would
  produce at runtime. `IntrinsicsInSystemPrivateCoreLibAnalyzer` enforces this in CoreLib and reports
  an attribute that is related to, but not specific enough for, an `IsSupported` check.
- When a CoreLib intrinsic's permitted result depends on ISA selection (`Native`/`Estimate` APIs),
  retain both positive and negative ReadyToRun ISA prerequisites. Use
  `compExactlyDependsOn(isa, true)` or the appropriate dependency helper with
  `preserveNegativeDependency: true` when absence selects a different result. Performance-only
  choices do not need that override; see the linked vectors-and-intrinsics design.

## API proposal bar

- Name the instruction(s), C intrinsic(s), ISA, and every element type; show the API next to its
  equivalents on other architectures.
- Justify why the cross-platform API cannot express the operation, or propose the cross-platform API as
  well.
- New ISAs need hardware availability, target-appropriate feature detection (CPUID/HWCAP or
  compile-time Wasm features), `InstructionSetDesc.txt` changes, and whether the managed API should
  start `[Experimental]`.
- Follow the class shape, naming, and immediate conventions above.
- Propose one ISA per proposal. An extension with its own CPUID/HWCAP bit gets its own class, even
  when it extends an existing family (for example `SveAes` and `SvePmull128`).

## Test coverage bar

- For a new ISA class or nested class with `IsSupported`, verify its `false` trimming substitution
  is present in the applicable manifest. Check the build conditions in
  [`System.Private.CoreLib.Shared.projitems`](/src/libraries/System.Private.CoreLib/src/System.Private.CoreLib.Shared.projitems).
  A passing JIT test on supported hardware does not exercise that manifest.
- Generated JIT tests: x86 inputs are in `GenerateHWIntrinsicTests_X86.cs`; Arm inputs and template
  configuration are in `Arm/*Tests.cs` and `Arm/Templates.cs` under
  `src/tests/Common/GenerateHWIntrinsicTests/`. Templates live under
  `src/tests/JIT/HardwareIntrinsics/{X86,Arm}/Shared/`. Cover register, memory-operand, and (where
  relevant) non-constant-immediate forms; inspect generated coverage rather than assuming a template
  covers every signature.
- PNSE behavior on unsupported hardware: calling the API throws `PlatformNotSupportedException`.
- Cross-platform APIs: tests in `System.Runtime.Intrinsics/tests/Vectors/` for every element type and
  floating-point special values, run with and without acceleration (`DOTNET_EnableHWIntrinsic=0`,
  `DOTNET_EnableAVX2=0`, `DOTNET_EnableAVX512=0`).
- These are CoreCLR knobs. `DOTNET_EnableAVX2=0` disables the grouped AVX2 features and dependents;
  `DOTNET_EnableAVX512=0` disables the grouped AVX-512 features and dependents. Neither disables the
  portable vector types. Use `DOTNET_PreferredVectorBitWidth=128` or `256` to limit which fixed widths
  report acceleration; this also caps `Vector<T>`. `DOTNET_MaxVectorTBitWidth` caps `Vector<T>` only.
  Widths are decimal bits, rounded down to a multiple of 128; values below 128 select the default.
  These settings do not enable unsupported CPU features. Record actual acceleration and support
  properties in each run, not only the requested environment.

## Triage

- Record the CPU and the ISAs the runtime reports (`X86Base.CpuId`, or the `IsSupported` values
  relevant to the code) and the architecture; most reports reproduce only on some ISA levels.
- Separate JIT from library bugs: rerun with `DOTNET_EnableHWIntrinsic=0` (software fallback), with
  the specific ISA disabled (for example `DOTNET_EnableAVX512=0`), and with `DOTNET_JitMinOpts=1` or
  `DOTNET_TieredCompilation=0`. A result that changes with optimization level or between the
  accelerated path and the fallback narrows the failing path, but does not by itself prove a JIT
  bug: managed code can branch on acceleration too. Check the composition, then the lowering;
  confirmed CoreCLR lowering bugs route to `area-CodeGen-coreclr`.
- Mono-only differences require checking both build-selected PNSE files and the Mono SIMD dispatcher
  (`src/mono/mono/mini/simd-intrinsics.c`). Mono does not implement every CoreCLR ISA or vector width;
  its portable-vector dispatcher falls back to managed implementations for 256/512-bit vectors.
- Floating-point differences between the accelerated path and the scalar reference are bugs unless
  the API documents platform-specific results (for example `*Estimate` APIs and `MultiplyAddEstimate`);
  check the floating-point guidelines.
