---
name: vectorization
description: >
  Guidance for writing and reviewing SIMD / hardware-intrinsics code in
  dotnet/runtime. USE FOR: vectorizing a scalar algorithm, writing or reviewing
  code that uses Vector128/Vector256/Vector512, the generic Vector type, or the platform
  intrinsics in System.Runtime.Intrinsics.X86/Arm/Wasm, and validating remainder
  handling, load/store safety, and hardware-acceleration fallbacks, and adding or
  reviewing System.Runtime.Intrinsics APIs (area-System.Runtime.Intrinsics). DO NOT USE
  FOR: general performance work unrelated to SIMD (use microbenchmark),
  or non-vectorized code review (use code-review).
---

# SIMD and vectorization in dotnet/runtime

The general, cross-cutting guidance for SIMD and hardware intrinsics lives in the official .NET
documentation. **Read it first** and defer to it for anything not specific to this repo:

- [Use SIMD and hardware intrinsics in .NET](https://learn.microsoft.com/dotnet/standard/simd)

The repo-specific nuance is in [`docs/coding-guidelines/vectorization-guidelines.md`](/docs/coding-guidelines/vectorization-guidelines.md).
This skill distills what to actually enforce when authoring or reviewing vectorized changes here.

When the change adds or modifies the `System.Runtime.Intrinsics` API surface itself (ISA classes,
`Vector128` APIs, PNSE stubs, JIT intrinsic tables) rather than consuming it, also follow
[`docs/coding-guidelines/hardware-intrinsics-api-guidelines.md`](/docs/coding-guidelines/hardware-intrinsics-api-guidelines.md).
For floating-point semantics of vector operations, load the `floating-point` skill.

## Core rules

1. **Reach for the highest-level API that already does the job.** `Span<T>`/`string` methods,
   `TensorPrimitives`, and the tensor types already vectorize many operations. LINQ is often vectorized
   too — operators such as `Sum`, `Max`, `Min`, and `Average` accelerate when the source's underlying
   span can be extracted. Don't hand-roll what's already optimized and tested.
2. **Start with `Vector128<T>`.** It's the common denominator accelerated on the broadest hardware, and
   you don't need `Vector256`/`Vector512` for a correct, portable implementation. Add wider widths and
   platform intrinsics only for a *measured* hot path.
3. **Keep platforms consistent.** Prefer the cross-platform APIs on `Vector128`/`Vector256`; they lower
   to target-appropriate instructions (for example `(vector & mask) == Vector128<byte>.Zero` becomes
   `ptest` on x86/x64). Only drop to `System.Runtime.Intrinsics.X86`/`Arm`/`Wasm` when a specific
   instruction measurably beats the portable form, and guard it with the class's `IsSupported`.
4. **Read `IsHardwareAccelerated` and `Count` directly; don't cache them to locals.** Both are JIT-time
   constants, so caching buys nothing, and a local obscures that constant-ness — read them at each use
   so the branches you don't take are eliminated.
5. **Prefer operators over named methods** (`+`, `&`, `<<`) for readability, but mind precedence:
   `a & b == c` parses as `a & (b == c)`, so parenthesize when mixing them.

## Authoring checklist

- **Structure:** widest-supported width first, working down to a scalar fallback for small inputs and
  non-accelerated hardware. Guard each width with `Vector128.IsHardwareAccelerated` **and**
  `Vector128<T>.IsSupported` (the latter matters in generic code), then compare length against `Count`.
- **Loads and stores:** prefer the span-based `Vector128.Create(span)` / `CopyTo` — the JIT keeps them
  efficient and they need no pinning or reference arithmetic. The `unsafe` load/store variants are
  largely no longer needed; when you genuinely must walk a buffer by managed reference, use the
  `LoadUnsafe(ref T, nuint elementOffset)` / `StoreUnsafe` element-offset overloads rather than raw
  pointer or `ref` arithmetic.
- **Empty buffers:** get the starting reference from `MemoryMarshal.GetReference` (or
  `GetArrayDataReference` for arrays), not `ref span[0]`.
- **Reinterpreting unsupported types:** `Vector128<T>` does not support `char` or `bool`. Cast spans
  with `MemoryMarshal.Cast` before loading (for example `char` → `ushort`). The vector's
  `As<TFrom, TTo>` requires supported vector element types on both sides. Reinterpretation preserves
  bits; normalize boolean results to `0`/`1` before storing them as `bool`.
- **Offset arithmetic is unsigned (`nuint`).** Always check the buffer length before computing an offset
  like `buffer.Length - Vector128<int>.Count`; if the buffer is smaller than one vector that subtraction
  underflows to a huge value.
- **Always handle the remainder.** Reprocess the last full vector's worth of elements, overlapping what
  the loop already did. For an **idempotent** operation (a search) fold the overlap in directly; for a
  **non-idempotent** operation (a sum) mask the overlap to the operation's identity with
  `ConditionalSelect` first. Skipping a tail only for exact multiples is not a remainder fix: valid
  overlapping lanes still need to contribute exactly once. Choose test values that expose duplicate
  contributions; for a five-element sum, five ones must produce five, not eight.
- **Reduce horizontally once, after the loop.** Accumulate per lane (widening the accumulator first
  when the element type can overflow) and call `Vector*.Sum` or another cross-lane reduction after
  the loop. A cross-lane reduction in every iteration serializes the loop and defeats vectorization.
- **Watch backwards iteration.** Never let an intermediate `ref` point outside its buffer, even
  transiently — a GC that runs at that moment won't update it, producing a GC hole. See the
  `LastIndexOf` case study ([#73768](https://github.com/dotnet/runtime/pull/73768) /
  [fix](https://github.com/dotnet/runtime/pull/75857)).
- **Account for buffer overlap** when loading from one buffer and storing into another.

## Testing checklist

- **Cover every code path:** the `Vector256` path, the `Vector128` path, and the scalar path — each with
  inputs both large enough and too small to benefit.
- **Exercise extrema special values in both operand orders.** For `Min`/`Max` and `*Native` variants,
  test NaN and signed zero across the relevant accelerated and fallback paths. `Native` results may
  vary by ISA, but the APIs need not differ for every input or on every platform.
- **Toggle acceleration via environment variables** (can't be done at the unit-test level): on
  CoreCLR, run the suite with no overrides, with `DOTNET_EnableAVX2=0` (disables the AVX2 feature group
  and dependents, not the portable `Vector256` APIs), and with `DOTNET_EnableHWIntrinsic=0` (uses
  portable-vector software fallbacks). Use `DOTNET_PreferredVectorBitWidth=128` or `256` to cap which
  fixed widths report acceleration; `DOTNET_MaxVectorTBitWidth` caps only `Vector<T>`. Record actual
  support/acceleration properties. Build the affected library and run its test project per the
  build/test workflow in the `build-and-test` skill, with the relevant `DOTNET_Enable*` variable
  set in the environment.
- **Guard against out-of-bounds reads with `BoundedMemory`.**
  [`BoundedMemory.Allocate<T>(count)`](/src/libraries/Common/tests/TestUtilities/System/Buffers/BoundedMemory.Creation.cs)
  places a no-access page immediately after the buffer (use `PoisonPagePlacement.Before` for
  backwards-iterating algorithms), so on most targets a read past the end faults with an access
  violation instead of silently succeeding. It falls back to an unprotected allocation on Browser/WASI
  and .NET Framework, so don't rely on the guard there. Always include lengths that aren't an exact
  multiple of the vector width.

## Benchmarking

Vectorization adds complexity, so **measure that it pays off before keeping it.** Use BenchmarkDotNet
and the same `DOTNET_Enable*` variables to compare scalar / `Vector128` / `Vector256` in one run. Keep
in mind: larger inputs benefit more (small buffers can be *slower* due to setup), speedups are rarely
the theoretical multiple (memory throughput, alignment, and latency all factor in), and randomized
allocation alignment adds noise — allocate aligned memory or enable BenchmarkDotNet's randomization for
stable/observable results. For non-trivial changes, use the `microbenchmark` skill.

## Review checklist

When reviewing a vectorized change, verify in priority order:

1. **Correctness first** — does it match the scalar contract, including signed-zero/NaN/overflow and
   endianness (`BitConverter.IsLittleEndian`) edge cases? Verify any claim about existing behavior.
2. **Reuse vs duplication** — should this use an existing higher-level API, helper, or shared loop
   instead of an Nth hand-rolled copy?
3. **Remainder handling** — is the tail covered, and is the idempotent-vs-masked choice correct?
4. **Memory safety** — no unguarded `nuint` underflow, no `ref` straying outside its buffer, empty
   buffers handled, overlap considered.
5. **Cross-platform consistency** — does it diverge from other architectures without justification?
   Prefer the portable API unless a per-platform intrinsic is justified by numbers.
6. **Tests** — all paths covered (including AV testing via `BoundedMemory`) and run under the
   acceleration-toggle env vars? Ask for the missing test rather than just rejecting.
7. **Perf claims** — backed by concrete numbers (codegen bytes, throughput, ns with noise context), not
   assertions. A wider vector is not automatically faster.

## Intrinsic API changes

For changes to the intrinsic API surface, additionally verify:

1. Managed ISA class, `.PlatformNotSupported.cs` stub, and ref assembly declare the same members.
2. Every new method recognized directly by the JIT has a table entry for each target that supports it,
   with correct type encodings, special-import handling, and immediate flags. Entries are keyed by
   JIT ISA (`InstructionSetDesc.txt`), so managed classes that share a JIT ISA share entries. Managed
   vector compositions need no entry.
3. Names and overload sets are consistent with the same operation on other ISAs and on `Vector128`.
4. Immediate parameters carry `[ConstantExpected]` with the correct range.
5. Cross-platform APIs have a software fallback meeting the documented contract, including explicit
   `Native`/`Estimate` exceptions, and land on every applicable vector width. ISA-specific APIs have
   no software fallback: when `IsSupported` is false they throw `PlatformNotSupportedException`.
6. Generator inputs in `src/tests/Common/GenerateHWIntrinsicTests/` cover each new ISA method and type;
   templates are in `src/tests/JIT/HardwareIntrinsics/{X86,Arm}/Shared/`. Portable-vector coverage is
   also in `src/libraries/System.Runtime.Intrinsics/tests/Vectors/`. Check the test oracle as well:
   byte offsets are not element indices, distinct scatter offsets can still overlap, and a narrow
   result does not imply a narrow input. Follow
   [operand shape and memory addressing](/docs/coding-guidelines/hardware-intrinsics-api-guidelines.md#operand-shape-and-memory-addressing).
7. When changing an intrinsic fold, check evaluations, exceptions, and ordering as well as result
   lanes. An unused vector result does not make a side-effecting operand dead. Follow the
   [RyuJIT implementation guide](/docs/design/coreclr/jit/hardware-intrinsics.md) and keep a
   [side-effecting regression case](/src/tests/JIT/Regression_ro_2/Runtime_133718.cs) for affected shapes.
