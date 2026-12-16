---
name: tensors
description: >
  Conventions for System.Numerics.Tensors in dotnet/runtime: TensorPrimitives,
  Tensor<T>, TensorSpan<T>, ReadOnlyTensorSpan<T>, TensorShape, NIndex/NRange, and
  TensorMarshal. USE FOR: adding or reviewing TensorPrimitives operations or
  operator structs, tensor shape/stride/broadcasting and reduction behavior, tensor API proposals,
  test coverage for tensor code, and triaging area-System.Numerics.Tensors issues.
  DO NOT USE FOR: Vector128/256/512 or platform-intrinsic APIs themselves (use
  vectorization), scalar generic math (use numerics).
---

# System.Numerics.Tensors

The general guidance for tensor shapes, storage, broadcasting, and views lives in the official
documentation. **Read it first** and defer to it for anything not specific to this repo:

- [Tensor shapes, storage, and NumPy differences](https://learn.microsoft.com/dotnet/standard/tensor-shapes-and-storage)

Load `vectorization` for SIMD structure and `floating-point` for element semantics; this skill covers
what is specific to implementing and reviewing the tensors library.

## Scope

- Area label: `area-System.Numerics.Tensors`.
- Source: `src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors/`:
  - `netcore/TensorPrimitives.<Operation>.cs`: generic operations grouped by operation family.
  - `netcore/Common/TensorPrimitives.I*Operator.cs`: operator interfaces and the shared
    `Invoke*` loops (unary, binary, ternary, aggregation, index-of-min/max, one-to-two, and others).
  - `TensorPrimitives.Single.cs`, `netcore/TensorPrimitives.Single.netcore.cs`,
    `netstandard/TensorPrimitives.Single.netstandard.cs`: the `float`-only surface shipped for
    `netstandard2.0` and .NET Framework.
  - `netcore/Tensor*.cs` (including `TensorShape.cs` and `TensorOperation.cs`).
- Related sources, relative to the project's `src/`: `System/Buffers/NIndex.cs`, `NRange.cs` beside
  it, and `System/Runtime/InteropServices/TensorMarshal.cs`.
- The package targets `$(NetCoreAppCurrent)`, `$(NetCoreAppPrevious)`, `$(NetCoreAppMinimum)`,
  `netstandard2.0`, and `$(NetFrameworkMinimum)`. Changes must build for all of them.
- `Tensor<T>`, tensor spans, `NIndex`/`NRange`, and `TensorMarshal` are stable public APIs on the
  .NET targets, not experimental APIs or part of the `netstandard2.0` surface. `TensorShape` and
  `TensorOperation` are internal implementation types.
- Tests: `src/libraries/System.Numerics.Tensors/tests/` (`TensorPrimitives.Generic.cs`,
  `TensorPrimitivesTests.cs`, `TensorPrimitives.NonGeneric.Single.cs`, `TensorTests.cs`,
  `TensorSpanTests.cs`, `ReadOnlyTensorSpanTests.cs`).

## TensorPrimitives contracts

- **Shape.** Ordinary element-wise operations take `ReadOnlySpan<T>` inputs (or a scalar) and a
  `Span<T>` destination. Input spans must have equal length; the destination must be at least that
  long, and its unused suffix is not written. Invalid lengths throw `ArgumentException`. Operations
  changing element counts or types have their own documented length rules.
- **Overlap.** Ordinary same-type element-wise inputs may alias the destination only if both begin at
  the same address (in-place); other overlap throws. Use shared `Invoke*` validation. Multi-output
  operations also require their written output regions not to overlap. Type-changing and
  count-changing operations must be checked against their specific contracts, not assumed in-place.
  Empty spans do not overlap; overlap validation alone must not be expected to reject them, though an
  operation's separate empty-input contract still applies.
- **Element semantics.** Follow the operation's scalar contract, including NaN, signed zero, and
  documented exceptions; do not require bitwise scalar equality for approximated functions or
  reordered reductions. Broad platform-variation remarks do not waive explicit special-value rules.
- **Min/max.** `Min`/`Max` and `MinMagnitude`/`MaxMagnitude` follow IEEE 754:2019 and propagate NaN.
  `-0` is less than `+0`; equal magnitudes select the negative value for minimum and the positive
  value for maximum. Element-wise `*Number` variants select the number when exactly one operand is NaN.
  NaN-propagating min/max reductions return the first NaN. `IndexOfMin`/`IndexOfMax` and their
  magnitude forms return the first NaN's index, otherwise the first index attaining the result under
  the operation's signed-zero and magnitude tie rules. For signed integers, `IndexOfMaxMagnitude`
  chooses `+x` over `-x` for equal nonzero magnitudes, even when `-x` occurs first. It must also
  account for the overflowing vector absolute value of `MinValue`, whose magnitude is the largest.
- **Clamp.** For `Vector128<T>.IsSupported` types and `Half`, every path computes
  `T.Min(T.Max(x, min), max)` without rejecting `min > max`, even when hardware acceleration is off.
  Other types use `T.Clamp`, including its validation. Do not infer this contract from `T.Clamp`
  alone or make behavior depend on whether an element falls in a SIMD block.
- **Estimates.** `ReciprocalEstimate` and `ReciprocalSqrtEstimate` vector kernels use ISA estimates
  where available and division/square-root fallbacks otherwise; scalar execution calls the type's
  estimate API. They need not equal full-precision reciprocal operations or produce identical bits
  across scalar, vector-width, and architecture paths.
- **Reductions.** Empty-input behavior is part of each API's contract and differs per method:
  `TensorPrimitives.Sum` returns zero, while `TensorPrimitives.Average`, `Product`, `Min`, and `Max`
  throw `ArgumentException` via `ThrowArgument_SpansMustBeNonEmpty`. `IndexOf*` returns `-1` for empty
  input. New reductions follow the closest existing method and document the choice with `<exception>`.
  Permitted reassociation is not permission for address-dependent results: floating-point aggregation
  loops avoid alignment peeling so GC relocation does not change arithmetic grouping. Test identical
  logical inputs at different offsets, separately from cross-width accuracy checks.
- **Index width.** A byte or short element does not imply a byte or short index. Shared index kernels
  widen comparison masks and track indexes in wider lanes; preserve first-match and tail rules when
  changing them.
- **Implementation pattern.** A public method is a thin wrapper that calls an `Invoke*` loop with an
  internal `readonly struct` operator implementing `Invoke` for scalar, `Vector128`, `Vector256`, and
  `Vector512`, plus `Vectorizable`. Do not write a bespoke loop when an existing `Invoke*` shape fits;
  add a new operator interface only for a genuinely new shape.
- **Vector kernels.** Reuse CoreLib's vector APIs (`Vector128.Sin`, `Vector128.MaxNumber`) instead of
  duplicating their math in the tensors library. `VectorMath` is internal to CoreLib; shared math
  belongs behind the appropriate CoreLib vector API, not a direct tensors-library call to it.
- **Type coverage.** Shared loops check both `Vector*<T>.IsSupported` and the operator's
  `Vectorizable`; the latter alone does not establish type support. Unsupported types use scalar
  execution. Many `Half` operations use `*HalfAsInt16` adapters to widen to `float` and narrow to
  `Half`; others operate directly on bits. Preserve each operation's rounding and special values.
- **Down-level.** Preserve the `float` surface's documented contracts on `netstandard2.0` and .NET
  Framework, which use `System.Numerics.Vector<T>` rather than `Vector128<T>`. Approximate results
  and reduction rounding need not be bitwise identical to .NET's implementation.

## Tensor and TensorSpan contracts

- `TensorShape` holds lengths and strides, logical `FlattenedLength`, and required backing extent
  `LinearLength`; neither length is interchangeable with the other. Lengths and strides are
  nonnegative, with validated storage extent and layout. Omitted strides for any shape containing
  a zero-length dimension are all zero, with zero logical length and storage requirement, without
  overflowing products of unreachable dimensions.
- General broadcasting rules are in
  [Broadcasting](https://learn.microsoft.com/dotnet/standard/tensor-shapes-and-storage#broadcasting).
  Directional broadcasting can discard excess leading singleton axes (for example `[1, 1, 3]` to
  `[3]`), but not zero-length or non-singleton axes. Bidirectional broadcasting selects the compatible
  length, including `0` with `1` producing `0`. Broadcasting views uses zero strides; `Tensor.Broadcast`
  allocates and copies rather than returning a view.
- Default tensor spans and `Tensor<T>.Empty` have rank-zero empty metadata, not one scalar element.
  Computations normalize these to effective shape `[0]` without changing their stored metadata.
  Creating from an empty shape produces `[0]`; squeezing all singleton axes retains `[1]`.
  Shape equality ignores only leading singleton padding, without broadcasting other axes. Stack and
  concatenate interpret axes using the first input's effective shape and retain significant axes.
- Dense and non-dense (strided, sliced, broadcast) inputs take different paths. Every operation must
  be correct for non-dense inputs, not only contiguous ones.
- Rank above `TensorShape.MaxInlineRank` uses one persistent lengths/strides metadata buffer;
  validation and traversal can also rent scratch buffers. Avoid per-dimension allocation.
- A zero stride aliases output elements only on axes with length greater than one. Elementwise
  destinations must be compatible with every source, including their zero strides. `ResizeTo` and
  concatenation reject self-overlapping nonempty destinations before writing; empty and singleton
  zero-stride dimensions are not such conflicts.
- Equal-length dense copies are overlap-safe, including native-width copies spanning multiple chunks.
  Elementwise operations permit identical non-self-overlapping source/destination views. Other
  overlapping layouts throw `ArgumentException` before writing; do not treat all same-origin strided
  views as safe. Dense in-place reversal is supported.
- Preserve native-sized logical lengths and offsets. Native-backed spans can exceed `int.MaxValue`;
  use bounded spans/chunks or native-width traversal, not narrowing casts. Empty slices and dimension
  views retain their storage origin, including endpoint ranges.
- `Reshape` permits unchanged lengths without relayout. Shape-changing requests accept dense input
  and a restricted set of zero-stride layouts; see `Tensor.GetReshapeStrides` for the rules. Other
  non-dense inputs throw.
- `Reshape` preserves storage and element count; at most one `-1` dimension is inferred. `Slice`
  creates a view, while `Resize` allocates; `ResizeTo` fills unwritten logical elements with
  `default(T)`, not repeated source values.
- `Tensor.Sum` currently uses `TensorOperation.ReduceDense` for dense input and
  `InvokeStridedReduction` for strided input; both traverse elements with the scalar operator in logical
  order. This implementation detail is not automatically a public ordering guarantee, and must not be
  generalized to `TensorPrimitives` reductions, which can reorder arithmetic. Check each value
  reduction's implementation and documented contract before requiring exact evaluation order. Do not
  confuse those `Tensor.Sum` paths with the sum operator's separate span overload, which calls
  `TensorPrimitives.Sum`. Index-of-min/max uses primitive kernels while preserving logical indexes,
  first-NaN, and tie rules across strided layouts and native-width chunks.
- `TensorMarshal` APIs are unsafe escape hatches. `TensorShape` validates lengths and strides against
  the supplied extent, but the caller is responsible for the backing storage's actual extent,
  lifetime, and pinning; document those obligations.

## Review checklist

1. Length, destination, and overlap validation present and documented.
2. Scalar, each vector width, and the selected tail path meet the same element-wise contract.
   Tail handling is operation- and loop-specific: it may use scalar elements, an overlapping vector,
   or a masked vector. Inspect the specific `Invoke*` implementation; do not assume every path has a
   scalar remainder or call an overlapping vector a scalar tail. Approximated functions meet
   documented accuracy and reductions retain their required order.
3. Element semantics match the scalar `T` API or an explicit exception such as `Clamp`, including
   floating-point special values.
4. Reuses an existing `Invoke*` shape and CoreLib vector API.
5. Correct for strided, sliced, broadcast, rank-0, empty, and high-rank tensors.
6. Appropriate ref source (`ref/System.Numerics.Tensors.cs`, `.netcore.cs`, or `.net9.cs`) and
   `CompatibilitySuppressions.xml` updated only when needed; no accidental surface on `netstandard2.0`.

## Test coverage bar

- Generic tests run over the shared `Generic*TensorPrimitivesTests<T>` base classes, which cover the
  floating-point, signed, and unsigned element types. Add new operations to the base class so every
  type runs.
- Lengths `0`, `1`, every value up to a few vector widths, and non-multiples of `Vector512<T>.Count`.
  Inputs at `BoundedMemory` boundaries to catch over-reads.
- Index reductions also need winners beyond the element-width index range: the existing
  `IndexOf*_IndexAboveMaxValue` tests use lengths 260 and 65540 for one- and two-byte types.
  Tiny shared length sweeps alone cannot catch index wraparound.
- In-place (aliasing) and invalid-overlap cases, mismatched lengths, short destination.
- Floating-point special values (NaN, ±0, ±infinity, subnormals) and tolerance only where the scalar
  contract is approximate. For arithmetic reductions, check that NaN is returned where required,
  not its sign or payload; still compare non-NaN results according to the operation's order and
  precision contract. For first-NaN index operations, assert the exact index.
- `Tensor<T>` tests include non-dense and broadcast inputs, every rank path, default/ranked empties,
  leading singleton padding, native-width lengths, overlap rejection before writes, and
  ordering-sensitive reductions.

## API proposal bar

- Name, shape, and semantics mirror the scalar generic-math or `Vector128` API it lifts.
- Not a synonym of an existing operation (for example, `TensorPrimitives.Mean` duplicates
  `TensorPrimitives.Average`); extend the existing name with missing overloads or counterparts instead.
- Includes the span, span-scalar, and scalar-span overloads that apply, and the `Tensor<T>` /
  `TensorSpan<T>` counterparts.
- States behavior for empty input, NaN, and overlap.
- `float`-only additions to the `netstandard2.0` surface need explicit justification.

## Triage notes

- `TensorPrimitives` reductions may reorder arithmetic, so rounding can differ from a sequential loop;
  this does not justify dropped NaNs or incorrect min/max ties. Tensor value reductions preserve
  scalar order; a difference there needs investigation, not dismissal as SIMD rounding.
- For a reported scalar/SIMD mismatch, inspect the exact operation's scalar implementation and every
  accelerated-width and tail path before classifying it. In reductions, check whether a final vector
  overlaps earlier elements and how duplicate or tail lanes are handled. State the source evidence
  and ask for the exact input, runtime, and ISA when the report does not include them.
- Check the individual operation's documented special-value contract and explicit exceptions such as
  `Clamp` before classifying a scalar mismatch. Incorrect NaN propagation or signed-zero handling in
  the IEEE min/max family is a bug, not an ISA-specific allowance.
- Performance reports need element type, length, and hardware (ISA) to be actionable.
