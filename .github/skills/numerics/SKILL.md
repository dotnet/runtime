---
name: numerics
description: >
  Generic math, BigInteger, Complex, and numeric-type conventions for dotnet/runtime. USE FOR:
  adding or reviewing members of the System.Numerics generic-math interfaces,
  primitive integer types, Int128/UInt128, BigInteger, Complex, BitOperations,
  Vector2/3/4, Matrix3x2/4x4, Plane, Quaternion; CreateChecked/CreateSaturating/
  CreateTruncating and TryConvertFrom/TryConvertTo; API proposals or issues in
  area-System.Numerics. DO NOT USE FOR: IEEE 754 floating-point semantics (use
  floating-point), TensorPrimitives or Tensor<T> (use tensors), Vector128/256/512
  or platform intrinsics (use vectorization).
---

# Numerics in dotnet/runtime

The general guidance for .NET numeric types and generic math lives in the official documentation.
**Read it first** and defer to it for anything not specific to this repo:

- [Numerics in .NET](https://learn.microsoft.com/dotnet/standard/numerics)
- [Generic math](https://learn.microsoft.com/dotnet/standard/generics/math)

The repo-specific conventions are in
[`docs/coding-guidelines/numerics-guidelines.md`](/docs/coding-guidelines/numerics-guidelines.md).
Load the `floating-point` skill too when the change touches a floating-point type.

## Scope

- Area labels: `area-System.Numerics`, and `area-System.Runtime` for the primitive types.
- Source: `src/libraries/System.Private.CoreLib/src/System/{Int*,UInt*,Byte,SByte,IntPtr,UIntPtr,Int128,UInt128}.cs`,
  `System.Private.CoreLib/src/System/Numerics/`, `src/libraries/System.Runtime.Numerics/src/`,
  `src/libraries/Microsoft.Bcl.Numerics/`.
- Ref sources: `src/libraries/System.Runtime/ref/System.Runtime.cs`,
  `src/libraries/System.Runtime.Numerics/ref/System.Runtime.Numerics.cs`,
  `src/libraries/System.Runtime.InteropServices/ref/System.Runtime.InteropServices.cs`,
  `src/libraries/System.Numerics.Vectors/ref/System.Numerics.Vectors.cs`.
- Tests: `System.Runtime/tests/System.Runtime.Tests/System/*Tests.GenericMath.cs`,
  `System.Runtime.Numerics/tests`, `System.Numerics.Vectors/tests`,
  `src/libraries/Common/tests/System/GenericMathHelpers.cs`.

## Review checklist

1. **Interface placement.** The member's interface balances a contract every implementer can satisfy
   against reach from generic code: a member can belong on a broader interface than its interesting
   cases so code constrained to that interface can light up or dispatch (`IsNaN` is on
   `INumberBase<TSelf>`, constant for integers). New members on existing interfaces are
   `static virtual` with a default that is correct for every implementer.
2. **Parity.** All primitives of the same kind gain the member. Implicit vs explicit implementation
   follows the guidelines (explicit for constant, duplicate, or operator members; explicit forwards to
   public).
3. **Conversions.** For integer destinations: checked throws, saturating clamps, truncating wraps for
   integers and truncates-then-saturates for real floating-point sources to fixed-width integers.
   Binary floating-point destinations from real inputs overflow to infinity and keep NaN in every mode.
   CoreLib primitive `ConvertFrom` handles same signedness, `ConvertTo` the opposite. Types outside
   CoreLib handle both directions. The default `Create*` dispatch tries the destination's
   `TryConvertFrom*` first, then the source's `TryConvertTo*` if needed; one helper returning `false`
   does not establish that the overall conversion is unsupported. `Complex<T>` hook order depends on
   direction: converting a real `TOther` into `Complex<T>` first handles `TOther == T` and non-generic
   `Complex`, then tries `T.TryConvertFrom*` before `TOther.TryConvertTo*`. Converting `Complex<T>` to
   a real `TOther` first handles `TOther == T`, non-generic `Complex`, and `BigInteger`; ordinary
   real-component conversion then tries `T.TryConvertTo*` before `TOther.TryConvertFrom*`. For checked
   conversion with a nonzero imaginary component, `TOther == T` returns `T.NaN`, `TOther == BigInteger`
   throws, and non-generic `Complex` converts both components through checked `double` conversions.
   For other destinations, only `T.TryConvertToChecked(T.NaN, ...)` is tried; if it returns `false`,
   `Complex<T>` throws `OverflowException` without trying the destination's `TryConvertFromChecked`.
   For example, converting `Complex<double>(1, 2)` to `float` throws because
   `double.TryConvertToChecked<float>` returns `false`, despite the source comment saying floating-point
   targets return NaN. Verify implementation and tests rather than inferring behavior from that comment
   or ordinary primitive `Create*` dispatch.
4. **Integer edge cases.** `MinValue / -1` (throws for `int`/`long`/`nint`/`Int128`, not for promoted
   `sbyte`/`short`), `Abs(MinValue)`, shift-amount masking, signed vs unsigned
   right shift, checked operators.
5. **BigInteger invariants.** Inline vs array representation normalized; no leading zero limbs;
   [serialized field names and types unchanged](/docs/coding-guidelines/numerics-guidelines.md#biginteger);
   temporary buffers pooled; no per-limb allocation; algorithm threshold changes backed by
   measurements across sizes.
6. **Vector/matrix types.** Implemented via `Vector128<float>`; lane-wise semantics match `float`;
   row-vector convention preserved. `Clamp` composes extrema without scalar bound validation;
   `Vector2`/`Vector3` comparisons and reductions ignore padding lanes.
7. **Ref and docs.** Ref source updated; XML docs specify overflow and special-value behavior.

## Test coverage bar

- Interface members are tested through `GenericMathHelpers` so explicit implementations run.
- Default implementations also need wrapper-based tests in `DimTests.GenericMath.cs`; primitive
  overrides do not exercise the default. Include negative `LeadingZeroCount` inputs and NaN in
  `Min`/`Sign` when changing those defaults.
- Boundaries: `0`, `±1`, `MinValue`, `MaxValue`, neighbors of each, and the range limits of every
  narrower type.
- Conversions: each type pair in all three modes, including NaN and out-of-range sources.
- `Complex<T>` conversions between different component types, including nonzero imaginary components;
  distinguish the current real-only path from the intended complex-to-complex behavior. Its component
  type must satisfy `IFloatingPointIeee754<T>` and `IMinMaxValue<T>`; use valid floating-point
  component types, not integer types, in generic `Complex<T>` tests.
- `BigInteger`: both representations and both sides of every algorithm threshold.
- Parsing: `TryParsePartial` consumed counts (UTF-16 units vs UTF-8 bytes), whitespace after signs
  and parentheses, overlapping custom signs, and valid/malformed UTF-8 separators.
- Binary integer reads: source signedness, short inputs, redundant sign/zero extension, and overflow
  in both byte orders; see [binary integer interchange](/docs/coding-guidelines/numerics-guidelines.md#binary-integer-interchange).
- Missing coverage for any implementing type is a blocking finding.

## API proposal bar

- States the owning interface and the full list of implementing types.
- For a new member on an existing shipped generic-math interface, block approval unless it is
  `static virtual` with a correct default for existing implementers, or the proposal instead places
  it on a new interface. Do not phrase this as an optional preference. Formal approval comes from API
  review; a skill or implementation review is not approval.
- For `INumberBase<TSelf>`, derive the current BCL implementer list from the `System.Runtime`,
  `System.Runtime.Numerics`, and `System.Runtime.InteropServices` ref sources; do not infer it from
  namespace membership or omit `char`, `NFloat`, `BFloat16`, or `Decimal32`/`64`/`128`. Distinguish
  direct implementers from types that inherit the interface through a derived interface; do not
  claim that every implementer reaches it through a derived interface.
- Specifies overflow, zero, negative, `MinValue`, and NaN behavior.
- Uses existing generic-math naming. Rejects synonyms of existing members.
- Considers `Vector128`/`Vector<T>`/`TensorPrimitives` counterparts when the operation is element-wise.
- Must follow `docs/project/api-review-process.md`; approval comes from API review, not this skill.

## Triage notes

- `NotSupportedException` from `CreateChecked<TOther>` usually means neither type recognizes the
  other. Check the intended conversion matrix before diagnosing a missing `TryConvert*` case;
  membership in the BCL alone does not establish support for a type pair.
- Overflow-behavior questions are answered by the checked/unchecked contract; confirm whether the user
  is in a `checked` context.
- By design: `Vector2/3/4.Equals` treats NaN as equal while `==` does not; `BigInteger` hex parsing is
  two's complement (`"FF"` is `-1`); `decimal` keeps trailing zeros from its scale. See the matching
  sections of [`numerics-guidelines.md`](/docs/coding-guidelines/numerics-guidelines.md).
- Default `decimal.ToString()` preserves the stored scale, while a precision format such as `G29`
  can trim insignificant trailing zeros. Distinguish scale-preserving output from round-trip formatting.
  A negative-zero `decimal` keeps its sign (`decimal.IsNegative` is true) but formats as `0`, unlike
  binary and IEEE decimal floating-point types, which format `-0`.
- `nint`/`nuint` formatting forwards to the underlying `int`/`long`: `ToString()` uses the current
  culture like other integers. Pass an explicit provider for culture-stable text.
- `ISpanFormattable.TryFormat` produces the same text as `ToString(format, provider)` and returns
  `false` only when the destination is too small; callers use `charsWritten`, not the destination
  length. `IUtf8SpanFormattable.TryFormat` writes the UTF-8 encoding of that same text.
- Starting in .NET 11, `BigInteger` to binary floating-point rounds to nearest, ties to even, not
  toward zero, and `double`/`float` to `decimal` rounds the exact binary value rather than a 15/7-digit
  decimal approximation. Check the reported release before classifying a conversion discrepancy.
- In .NET 11 and later, `Complex<T>` and `Complex` implement C23 Annex G special-value rules. Check
  the operation and release before classifying infinity, NaN, or signed-zero results. See the
  API-specific exceptions in the guidelines, including `Reciprocal(Zero)`.
- `BigInteger` performance reports need input sizes; compare against the algorithm thresholds before
  treating them as regressions.
- Color interchange: distinguish A/R/G/B memory order from packed `0xAARRGGBB` significance.
  `Argb` endian helpers handle the host internally; `Color.FromArgb(int)` always needs the
  big-endian helper's significance. See [color interchange](/docs/coding-guidelines/numerics-guidelines.md#color-interchange);
  raw layouts do not imply color-space conversion or native compatibility for every `T`.
