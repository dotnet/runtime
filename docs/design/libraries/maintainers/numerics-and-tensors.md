# Maintaining numerics and tensors

Numerics covers arithmetic, conversions, parsing, and formatting for types ranging from
built-in integers and floating-point numbers to `BigInteger` and `Complex`. Generic math
interfaces let callers write the same algorithm for different numeric types. The tensor
library applies numeric operations to many values: `TensorPrimitives` works on flat spans,
while `Tensor<T>` and tensor spans describe how dimensions map onto storage.

Maintain a coherent design across numeric types and interfaces, while respecting the
precision and special-value rules of each type. Review arithmetic separately from tensor
layout and traversal: either can change observable results. See the
[SIMD guide](simd-and-intrinsics.md) for vector instructions and geometry types such as `Vector3`.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Numeric type families](#numeric-type-families)
- [Scalar numerics](#scalar-numerics)
- [Standards and compatibility](#standards-and-compatibility)
- [Investigate a finite math discrepancy](#investigate-a-finite-math-discrepancy)
- [Tensor type families](#tensor-type-families)
- [Span kernels and shaped operations](#span-kernels-and-shaped-operations)
- [Walk through a copy that repeats a row](#walk-through-a-copy-that-repeats-a-row)

## Terms and definitions

| Term | Meaning |
|---|---|
| Branch cut | A boundary across which the chosen value of a complex function can jump, such as the negative real axis for square root. |
| Broadcasting | Treating an input as if its values were repeated along compatible dimensions. For example, the same row of three values can supply both rows of a 2-by-3 result. |
| C23 Annex G | The annex of the C23 language standard that specifies IEC 60559-compatible complex arithmetic. |
| Default interface method | An interface member with an implementation that a type uses unless it provides its own. |
| Generic math | Numeric operations made available on a type parameter through interface constraints, such as `INumber<TSelf>`. |
| IEEE 754 | A standard for floating-point formats and operations. |
| Limb | One chunk of a large integer's magnitude. |
| NaN | Not a number, a floating-point value that can represent an invalid numeric result. |
| Reduction | Combines elements into one result, such as a sum or the index of a maximum. |
| Scalar and span kernel | A scalar operation handles individual numbers. Here, a span kernel is an operation over spans, which are flat views of adjacent elements. |
| Signed zero | Floating-point zero with distinct positive and negative representations. |
| Subnormal | A nonzero floating-point value with magnitude below the smallest normal magnitude for that format. |
| Tensor, shape, and stride | A tensor groups values into dimensions. Its shape gives their lengths. A stride describes how far to move in storage to reach the next element along a dimension; in these APIs it is measured in elements. |

## Numeric type families

The goal is a coherent set of numeric building blocks, from individual values to
generic algorithms. Types differ in range, precision, and behavior; a similar name does
not imply identical overflow or special-value rules.

| Family | Role and relationships |
|---|---|
| Integer primitives | `byte` through `Int128` and their unsigned counterparts have fixed widths. `nint` and `nuint` have the process's pointer width. `BigInteger` supports arbitrarily large integers subject to available resources. Check checked and unchecked arithmetic, conversions, and byte representation separately. |
| Real numbers | `Half`, `float`, and `double` are binary floating-point formats; `decimal` is a distinct decimal type. `Math` and `MathF` offer operations for `double` and `float` respectively, while the numeric types also expose operations through generic math. Match rounding and exceptional-value behavior rather than assuming every type has the same range or precision. |
| Complex numbers | `Complex` is the established double-based complex type; `Complex<T>` uses an IEEE floating-point component. A complex number is a pair of real and imaginary values, not an ordered real number. Consider existing `Complex` behavior before applying a generic implementation to it. |
| Generic math interfaces | Small interfaces such as [`IAdditionOperators<TSelf, TOther, TResult>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/IAdditionOperators.cs) express individual operations. [`INumberBase<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/INumberBase.cs) combines arithmetic, identities, parsing, and formatting; [`INumber<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/INumber.cs) adds ordering-related operations. [`IBinaryInteger<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/IBinaryInteger.cs) and [`IFloatingPointIeee754<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/IFloatingPointIeee754.cs) describe more specific capabilities. An algorithm should constrain the capability it needs, not assume all numbers implement the most specific interface. |
| Bit and geometry operations | `BitOperations` works with bit patterns; `Vector2`, `Vector3`, `Vector4`, matrices, quaternions, and `Vector<T>` serve geometry and SIMD workloads. See the [SIMD guide](simd-and-intrinsics.md) for their distinct contracts. |

When extending the family, compare concrete types, generic interfaces, and existing
`Math`/`MathF` APIs. Decide whether an operation applies to every implementer of an
interface and whether existing implementations and callers remain compatible. The
[shared proposal guidance](README.md#review-a-proposal-or-change) covers design fit and approval.

For example, an algorithm that only adds two values can depend on an addition-operator
interface instead of requiring `INumber<T>`. A proposal for a new ordering operation
must instead consider which types have an ordering and how NaN and signed zero behave.
An interface can be implemented outside this repository, so a change must work for
those implementations too; testing only the built-in primitives is insufficient.

## Scalar numerics

| Implementation | Start here |
|---|---|
| Built-in numbers and generic math | [CoreLib (`System.Private.CoreLib`)](/src/libraries/System.Private.CoreLib/src/System) |
| `BigInteger`, `Complex`, and `Complex<T>` | [`System.Runtime.Numerics`](/src/libraries/System.Runtime.Numerics/src/System/Numerics); its [project file](/src/libraries/System.Runtime.Numerics/src/System.Runtime.Numerics.csproj) also links shared number-buffer, parsing, and formatting code. |

- **Parsing and formatting:** Isolate reading the sign or exponent, preserving digits,
  rounding, handling overflow, or writing the result. Check string, UTF-16, and UTF-8 overloads
  that share code, plus culture and short destinations where supported.
- **Generic conversions:** Require only the interface you need. After the same-type case,
  [`Int32.CreateChecked`](/src/libraries/System.Private.CoreLib/src/System/Int32.cs) tries the
  destination's `TryConvertFromChecked` and the source's `TryConvertToChecked`. One `false`
  does not establish that the conversion is unsupported. Test both types' boundaries,
  infinities, and NaN as applicable. Checked conversion throws on overflow; saturating
  conversion clamps; truncating conversion can discard bits, depending on the types.
- **Default interface methods:** `Int32.Clamp` calls `Math.Clamp`; `INumber<TSelf>.Clamp` has a
  default implementation that calls other operations on the implementing type. Test both using the
  [wrapper pattern that exercises the default](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Numerics/DimTests.GenericMath.cs).
  Adding a required static member to a shipped interface breaks existing implementers.
  Use a default only if existing members can supply the operation's contract; see the
  [interface compatibility rules](../../../coding-guidelines/breaking-change-rules.md#members).
- **Binary integer reads:** Separate the source encoding's signedness from the destination type.
  A short input can need sign extension; a longer input can fit because of redundant extension.
  Follow [binary integer interchange](../../../coding-guidelines/numerics-guidelines.md#binary-integer-interchange)
  before replacing a checked integer decode with a fixed-width read or a truncating conversion.
- **Color interchange:** Trace [component layout and packed integer significance](../../../coding-guidelines/numerics-guidelines.md#color-interchange)
  separately. `Argb` helpers already account for host byte order; do not reverse channels again
  before passing their big-endian packed value to `System.Drawing.Color.FromArgb(int)`.
- **Large integers:** [`BigInteger`](/src/libraries/System.Runtime.Numerics/src/System/Numerics/BigInteger.cs)
  stores small values compactly and larger ones as a sign and magnitude limbs the size of a
  processor word (32 or 64 bits). Trace the calculator
  and temporary buffers. Test that representation switches, word size, and buffer capacity do
  not change results; cover carries, borrows, both signs, and byte encoding.
- **Bit operations:** [`BitOperations.Log2(0)`](/src/libraries/System.Private.CoreLib/src/System/Numerics/BitOperations.cs)
  returns zero regardless of instruction; setting the low bit avoids different instruction
  behavior at zero. Use the
  [bit operations tests](/src/libraries/System.Runtime/tests/System.Runtime.Extensions.Tests/System/Numerics/BitOperationsTests.cs)
  for 32-bit, 64-bit, and process-sized `nuint` cases around zero, powers of two, and the highest bit.

## Standards and compatibility

- **Real floating point:** State the operation and standard revision. IEEE 754-2019 `maximum`
  and `maximumNumber` both prefer positive zero to negative zero. For one NaN input,
  `maximum` propagates it and `maximumNumber` returns the other input. Check
  [`INumber<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/Numerics/INumber.cs)
  before using a platform function or instruction with different rules.
- **Decimal:** Do not conflate `System.Decimal` with the IEEE `Decimal32`, `Decimal64`, and
  `Decimal128` types. Follow representation, preferred exponents, conversions, and rounding
  in [`Number.DecimalIeee754`](/src/libraries/System.Private.CoreLib/src/System/Number.DecimalIeee754.cs).
- **Complex arithmetic:** [`Complex<T>`](/src/libraries/System.Runtime.Numerics/src/System/Numerics/Complex.Generic.cs)
  uses an IEEE floating-point component type and, starting in .NET 11, implements Annex G
  special-value rules for operations including multiplication, division, and square root. Non-generic
  [`Complex`](/src/libraries/System.Runtime.Numerics/src/System/Numerics/Complex.cs) delegates
  `*`, `/`, and `Sqrt` to `Complex<double>` but preserves behavior such as reciprocal of zero
  returning zero. Special-value coverage does not guarantee correctly rounded finite results:
  the generic `Sin` documents intermediate overflow on some finite inputs.

Separate required results, unspecified results, and behavior .NET preserves for compatibility.
Test NaN, zero's sign bit, infinities, subnormals, and both sides of branch cuts where relevant.
For finite values, use independent or precomputed results and a justified error bound. Include
cases near overflow and where nearly equal quantities cancel. A tolerance must not hide an
incorrect sign of zero.

Use [`ComplexTests.SpecialValues.cs`](/src/libraries/System.Runtime.Numerics/tests/ComplexTests.SpecialValues.cs)
for Annex G cases. Add scalar coverage to
[`System.Runtime.Numerics.Tests`](/src/libraries/System.Runtime.Numerics/tests/System.Runtime.Numerics.Tests.csproj)
or the primitive and generic math suites in
[`System.Runtime.Tests`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System.Runtime.Tests.csproj)
according to the declaring type. Match the affected word sizes and platforms.

## Investigate a finite math discrepancy

If `Math.Sin` differs on one operating system:

1. **Isolate:** Record exact input and output bits, operating system, architecture, and
   runtime. Reproduce the scalar call before investigating a vector or tensor caller.
2. **Trace:** In CoreCLR, start with the
   [intrinsic declaration](/src/coreclr/System.Private.CoreLib/src/System/Math.CoreCLR.cs);
   if it calls into the runtime, follow the [native math helpers](/src/coreclr/runtime/MathHelpers.cpp).
   [NativeAOT's `Math.Sin`](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Math.NativeAot.cs)
   calls `RuntimeImports.sin`. Use the reported runtime and version.
3. **Decide:** Start with the [`Math`](/src/libraries/System.Runtime/tests/System.Runtime.Extensions.Tests/System/Math.cs)
   and [`MathF`](/src/libraries/System.Runtime/tests/System.Runtime.Extensions.Tests/System/MathF.cs)
   tests. Compare with a higher-precision reference and a known-good build. Justify the
   bound for the input range, including near zero. A last-bit difference within the bound
   is not by itself a regression; isolate a result outside it instead of widening tolerance.

## Tensor type families

The tensor APIs aim to make numeric operations over buffers and multidimensional data
available without requiring each caller to implement traversal or vectorization. They
offer different levels of abstraction; a flat span operation does not carry shape.

| Surface | Role and relationships |
|---|---|
| `TensorPrimitives` | Static elementwise operations and reductions over flat spans. Callers supply the inputs and, for operations that write elements, destination storage. Generic overloads use numeric interfaces; the available overloads depend on the target framework. |
| `Tensor<T>` and `Tensor` | `Tensor<T>` is an array-backed, shaped tensor. The static `Tensor` class provides creation and operations on tensors. A tensor or slice can share an array with another view; shape does not imply exclusive storage. |
| `TensorSpan<T>` and `ReadOnlyTensorSpan<T>` | Ref-like writable and read-only shaped views over existing managed, stack, or native storage. They carry lengths and strides as well as a starting location. Their logical elements need not occupy one dense run, and the backing storage must remain valid while the view is used. |
| `IReadOnlyTensor` and `ITensor` families | Interfaces describe shape and tensor capabilities for implementations such as `Tensor<T>` and tensor spans. The generic forms expose typed access and views; `ITensor` adds writable operations to the read-only contract. Adding required interface members affects external implementers as well as the built-in types. |
| Dimension views and indexing | `TensorDimensionSpan<T>` and its read-only counterpart expose tensor slices for a tracked dimension. `NIndex` and `NRange` represent native-sized indexes and ranges for tensor slicing. Shape and strides determine which storage each logical index addresses. |

For example, `Tensor<T>.AsTensorSpan()` creates a writable view of the tensor's existing
storage, while `AsReadOnlyTensorSpan()` limits writes through that view. Operations on a
shape-aware view must honor its layout; a `TensorPrimitives` call over a span is suitable
only for an appropriate contiguous run. Neither a read-only view nor a new shape implies a copy.
See the [tensor README](/src/libraries/System.Numerics.Tensors/README.md) for layout and
overlap rules and differences from NumPy.

The package and its target-specific surface are described in
[release and versioning guidance](README.md#understand-releases-and-versioning).
Check its reference and implementation projects for the particular release and target;
do not assume the flat `float` APIs imply the generic and shaped APIs are also available.
For example, the [shared reference](/src/libraries/System.Numerics.Tensors/ref/System.Numerics.Tensors.cs)
includes `TensorPrimitives` operations on `float` spans; the
[.NET-specific reference](/src/libraries/System.Numerics.Tensors/ref/System.Numerics.Tensors.netcore.cs)
adds shaped APIs and generic operations. The
[reference project](/src/libraries/System.Numerics.Tensors/ref/System.Numerics.Tensors.csproj)
includes a separate file for frameworks compatible with .NET 9 containing
`ConvertToInteger` overloads. Check these conditions in the release under investigation;
they describe the assets built from that release, not every published package.

## Span kernels and shaped operations

| Layer | Where to start |
|---|---|
| Flat spans | [`TensorPrimitives`](/src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors). An operator such as the one for `Abs<T>` supplies the scalar and vector math; shared loops validate buffers, choose widths, and handle leftovers. |
| Shaped views | [`TensorShape`](/src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors/netcore/TensorShape.cs) holds layout for the array-backed `Tensor<T>` and [ref-like](buffers-and-memory.md#terms-and-definitions) `TensorSpan<T>` and `ReadOnlyTensorSpan<T>`. [`TensorOperation`](/src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors/netcore/TensorOperation.cs) walks and copies those layouts. |

- **Reuse loops:** Start with an existing unary (one input), binary (two inputs), or reduction
  pattern. Test overlap and input and destination lengths as well as the math.
- **Prove the span is valid:** Keep the logical element count (product of dimension lengths),
  available storage, and length of a run of adjacent elements separate. A span kernel needs
  an adjacent run whose length fits in `int`; native-backed views can exceed `int.MaxValue`.
- **Check overlap before writing:** Dense layouts have no gaps or repeats and can sometimes
  copy overlapping chunks safely. A strided or broadcast layout may require staging the input
  or rejecting the operation. See the [tensor library README](/src/libraries/System.Numerics.Tensors/README.md)
  for the rules and differences from NumPy.
  For span conversions that support same-origin narrowing, prove the loads before any
  overlapping store. In the
  [shared two-to-one loop](/src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors/netcore/Common/TensorPrimitives.IUnaryTwoToOneOperator.cs),
  compute the final vector result before the main stores: a tail load can otherwise read
  source elements already overwritten by the first iteration. Exercise lengths just above
  one full iteration with genuinely aliased storage and differing input values.
- **Test the shaped entry point separately:** Include dense and strided layouts, empty dimensions,
  repeated values, and views starting partway into storage. For reductions, check empty input,
  intermediate precision, NaN or ties, and ordering: regrouping a floating-point sum can
  change its result. For index results, distinguish the index in the view from the storage
  offset; include equal maxima in different runs.
- **Investigate reductions in two dimensions:** For a value discrepancy, first validate the
  [special-value-safe oracle](../../../coding-guidelines/floating-point-guidelines.md#testing), then
  separate permitted SIMD reassociation from changes caused only by buffer alignment. For a wrong
  index, inspect
  [index-lane widening](/src/libraries/System.Numerics.Tensors/src/System/Numerics/Tensors/netcore/Common/TensorPrimitives.IIndexOfMinMaxOperator.cs)
  and the `IndexOf*_IndexAboveMaxValue` cases in
  [`TensorPrimitivesTests.cs`](/src/libraries/System.Numerics.Tensors/tests/TensorPrimitivesTests.cs).
  Inputs longer than 256 or 65536 elements can expose bugs hidden by the ordinary length sweep.
- **Check package targets:** Compare the [reference project](/src/libraries/System.Numerics.Tensors/ref/System.Numerics.Tensors.csproj)
  with the [implementation project](/src/libraries/System.Numerics.Tensors/src/System.Numerics.Tensors.csproj).
  Compatible .NET targets also get generic and shaped APIs. Run the relevant
  [`System.Numerics.Tensors.Tests`](/src/libraries/System.Numerics.Tensors/tests/System.Numerics.Tensors.Tests.csproj)
  target: current .NET does not exercise the portable `float` implementation used by .NET
  Standard and .NET Framework.

## Walk through a copy that repeats a row

1. **Read the case:** In
   [`ReadOnlyTensorSpanOverlappingBroadcastThrowsBeforeWriting`](/src/libraries/System.Numerics.Tensors/tests/ReadOnlyTensorSpanTests.cs),
   one row contains `2, 3` from `[1, 2, 3, 4]`. The two-row destination shares that array.
2. **Trace the risk:** Writing the first row can overwrite an input for the second row.
   Inspect overlap validation and row expansion in `TensorOperation` before changing the kernel.
3. **Compare outcomes:** A separate destination gets two rows of `2, 3`. The shared
   destination must throw and leave all four elements unchanged.
