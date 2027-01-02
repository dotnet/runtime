# Maintaining SIMD and hardware intrinsics

Single instruction, multiple data (SIMD) uses one instruction to operate on several values
at once. .NET's portable vector APIs include geometry types such as `Vector3`, general-purpose
`Vector<T>`, and fixed-width vectors such as `Vector128<T>`. Hardware intrinsics expose
specific instructions or processor capabilities.

Three questions matter when maintaining these APIs: which element types a vector accepts,
whether its width is hardware-accelerated, and whether a particular instruction set is available.
Portable operations must work without acceleration; instruction-specific APIs require
support for their instruction set. Maintainers balance portable behavior and performance
while keeping the library declarations and runtime implementations aligned.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Distinguish the library contracts](#distinguish-the-library-contracts)
- [Geometry conventions](#geometry-conventions)
- [Follow an API across the runtime boundary](#follow-an-api-across-the-runtime-boundary)
- [Review and investigate changes](#review-and-investigate-changes)
- [Walk through a proposed `Vector3` reduction change](#walk-through-a-proposed-vector3-reduction-change)

## Terms and definitions

| Term | Meaning |
|---|---|
| Disassembly | The generated machine instructions shown in readable form. |
| Elementwise operation and horizontal reduction | An elementwise operation treats lanes independently. A horizontal reduction combines the lanes of one vector into one value. |
| Immediate | A constant encoded into an instruction, such as a lane selector. `ConstantExpected` describes the expected argument and can specify its range. |
| Instruction set architecture (ISA) | The interface presented by a processor architecture, including its instructions. Extensions such as AVX2 are only available on some processors. |
| Intrinsic and hardware intrinsic | An intrinsic is an operation the compiler recognizes and can treat specially. A hardware intrinsic exposes an instruction set operation or capability. |
| JIT and AOT compilation | Just-in-time (JIT) compilation turns .NET intermediate language (IL) into native code while the app runs. Ahead-of-time (AOT) compilation, used by NativeAOT and ReadyToRun, produces native code before it runs. |
| Lane and width | A lane is one element slot. The vector's width is its size in bits: 128 bits can hold four 32-bit lanes. |
| ReadyToRun (R2R) | A .NET assembly format that can include precompiled native code alongside IL. The runtime can replace precompiled methods with JIT-compiled code. |
| SIMD and scalar | Single instruction, multiple data (SIMD) applies an instruction to several elements at once. Scalar code processes one value at a time. |

Use the [SIMD API guide](https://learn.microsoft.com/dotnet/standard/simd) for API selection,
the [vectorization guidelines](../../../coding-guidelines/vectorization-guidelines.md) for
loop safety and testing, and the [JIT guide](../../coreclr/jit/hardware-intrinsics.md) for
compiler implementation and ISA dependencies.

## Distinguish the library contracts

| Surface | What maintainers must preserve |
|---|---|
| [`System.Numerics` geometry](/src/libraries/System.Private.CoreLib/src/System/Numerics) | `Vector2`, `Vector3`, and `Vector4` represent geometric values with fixed component counts; matrices and quaternions support transformations. Their contracts are geometric rather than arbitrary lane operations, even when implemented using wider registers. |
| [`Vector<T>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/Vector_1.cs) | A portable vector of numeric elements with a platform-dependent width. `Vector` supplies operations on those values. Do not infer its element count from a fixed-width type. |
| [Portable `Vector64/128/256/512<T>`](/src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics) | Fixed-width vectors and their companion static classes describe lane-level operations independently of a named ISA. Preserve managed fallback, type validation, and observable results for supported types; a width need not be hardware accelerated. |
| ISA-specific classes in `X86`, `Arm`, and `Wasm` | Expose operations tied to processor capabilities and use class-specific `IsSupported` checks. Match the instruction's lane order, control arguments, and memory effects. Do not infer support from vector width or process architecture. |

- **Can the vector hold `T`?** Check `Vector128<T>.IsSupported`.
- **Is the width accelerated?** Check `Vector128.IsHardwareAccelerated`. It does not show
  that any particular operation uses a specific instruction.
- **Is an instruction set available?** Check `IsSupported` on the class exposing that instruction.

Trace portable operations in [`Vector128`](/src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/Vector128.cs)
and its generic counterpart. `VectorMath` shares algorithms across widths; check all callers
and scalar behavior when changing one.

The API surface available to a caller depends on the target framework and reference
assembly; instruction support additionally depends on the runtime and machine actually
running it. A new reference declaration does not add support to an older runtime. See
[release and versioning guidance](README.md#understand-releases-and-versioning).

## Geometry conventions

The geometry types describe values and transformations, not just SIMD registers.
`Vector2`, `Vector3`, and `Vector4` represent two, three, and four components.
`Matrix3x2` represents a two-dimensional affine transformation; `Matrix4x4` supports
three-dimensional and homogeneous transformations. `Quaternion` represents rotations,
and `Plane` describes a plane using a normal and distance term.

- **Matrix order:** Vectors are treated as row vectors. Applying matrix `A` and then
  `B` corresponds to `v * A * B`. In `Vector3.Transform`, translation comes from the
  fourth matrix row; `TransformNormal` omits translation. Do not silently substitute
  column-vector conventions when porting an algorithm.
- **Rotation order:** `Quaternion.Concatenate(a, b)` represents rotation `a` followed
  by `b`; `a * b` calls `Concatenate(b, a)`. Order matters. Compare
  [`Quaternion`](/src/libraries/System.Private.CoreLib/src/System/Numerics/Quaternion.cs)
  and [`Vector3.Transform`](/src/libraries/System.Private.CoreLib/src/System/Numerics/Vector3.cs)
  when changing composition or converting between matrix and quaternion forms.
- **Evidence:** In the [geometry tests](/src/libraries/System.Numerics.Vectors/tests),
  test identity, translation versus normal transformation, and two noncommuting rotations
  in both orders. Compare matrix and quaternion transforms for the same rotation, using
  appropriate floating-point tolerances. An optimization must preserve the observable
  conventions as well as handling NaN, signed zero, and rounding where the contract requires.

## Follow an API across the runtime boundary

1. **Find the declarations.** The [`System.Runtime.Intrinsics` reference source](/src/libraries/System.Runtime.Intrinsics/ref/System.Runtime.Intrinsics.cs)
   describes the API; the [facade](README.md#terms-and-definitions) exposes types implemented
   in CoreLib. For an ISA-specific proposal, use the existing declarations to check names,
   nesting, and `IsSupported` grouping. For example, `System.Runtime.Intrinsics.Arm.AdvSimd`
   has a nested `Arm64` class with its own `IsSupported`. For an approved addition, keep
   reference declarations, supported bodies, and any unsupported variants in sync:
   overloads, nesting, argument types, and `ConstantExpected` bounds.
2. **Check the selected variant.** The
   [CoreLib project items](/src/libraries/System.Private.CoreLib/src/System.Private.CoreLib.Shared.projitems)
   choose the source file. [`Avx2.cs`](/src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/X86/Avx2.cs)
   has self-calls the runtime replaces, not software fallbacks. The
   [unsupported variant](/src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/X86/Avx2.PlatformNotSupported.cs)
   reports no support and throws `PlatformNotSupportedException` from operations.
3. **Check compiler recognition.** Coordinate with runtime owners when needed and inspect
   names and signatures before adding an overload. A portable managed operation need not
   be recognized as an intrinsic to work.
4. **Validate each runtime.** The CoreCLR JIT and
   [NativeAOT's `IsSupported` generation](/src/coreclr/tools/aot/ILCompiler.Compiler/Compiler/HardwareIntrinsicILProvider.cs)
   are separate. NativeAOT can use a constant or a runtime check; verify which bodies can run
   with and without optional instructions. Diagnose release-specific behavior against the
   matching branch and runtime, not `main`.

## Review and investigate changes

- **Portable results:** Compare scalar and vector results for every lane. Include signed
  and unsigned inputs, saturation (clamping) versus wrapping (keeping the bits that fit),
  and [NaN and signed zero](numerics-and-tensors.md#terms-and-definitions) where applicable.
  For example, portable `Shuffle` zeroes lanes with out-of-range indices; `ShuffleNative`
  deliberately leaves out-of-range behavior to the selected implementation. A faster
  instruction is not a valid replacement for `Shuffle` unless it also meets the zeroing rule.
  Use the [library intrinsic tests](/src/libraries/System.Runtime.Intrinsics/tests) or
  [geometry and `Vector<T>` tests](/src/libraries/System.Numerics.Vectors/tests).
- **Instruction bindings:** Use distinct lane values and control argument limits. Check
  nonconstant controls when supported and the alignment and size of memory accesses.
  Use the [JIT hardware intrinsic tests](/src/tests/JIT/HardwareIntrinsics) or inspect
  disassembly when the instruction or encoding matters.
- **CoreLib callers:** Follow the [CoreLib review rules](../../coreclr/botr/vectors-and-intrinsics.md#code-review-and-analyzer-rules-for-code-written-in-systemprivatecorelibdll).
  Guard a platform intrinsic with `IsSupported` in the same method, or declare the
  instruction-set dependency with `CompExactlyDependsOn` as those rules describe. Ordinary
  support branches must agree so that replacing ReadyToRun code with JIT code does not change
  results. If the public contract permits [hardware-dependent results](../../coreclr/botr/vectors-and-intrinsics.md#non-deterministic-intrinsics-in-systemprivatecorelib),
  verify the dependency is tracked and the result stays consistent within a process.
- **Support and performance:** Record runtime and ISA settings. Confirm `IsSupported` and
  which branch ran; test the unsupported case separately. Measure short inputs, inputs
  with partial-vector leftovers, and long inputs against unchanged code.

## Walk through a proposed `Vector3` reduction change

1. **Trace the returned lane.** In [`Vector3.cs`](/src/libraries/System.Private.CoreLib/src/System/Numerics/Vector3.cs),
   `Dot` discards the fourth product before calling `Sum`. `Sum` uses four-lane storage,
   but the returned lane only depends on the three components. A replacement must still
   ignore the fourth lane.
2. **Check the result bits.** Use `SumAndDotTest` in the
   [geometry tests](/src/libraries/System.Numerics.Vectors/tests/Vector3Tests.cs).
   `16,777,216` plus `-16,777,216`, then `1`, gives `1`. Adding `1` to the positive
   value first rounds it away. The all-negative-zero case catches adding an extra `+0`.
3. **Confirm the claimed win.** Check results with and without acceleration on the affected
   architecture. If the change claims fewer instructions, inspect the generated code and measure.
