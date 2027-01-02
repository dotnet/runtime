---
name: floating-point
description: >
  IEEE 754 float, double, Half, BFloat16, and NFloat contracts for dotnet/runtime. USE FOR: writing,
  reviewing, or testing code that computes with or converts double, float, Half,
  BFloat16, NFloat, or Decimal32/64/128; changes to Math/MathF, Number parsing or
  formatting, VectorMath, or TensorPrimitives floating-point operations; triaging
  issues about NaN, signed zero, Min/Max, rounding, precision, cross-platform
  result differences, or float-to-integer conversion. DO NOT USE FOR: integer-only
  generic math (use numerics), SIMD structure and remainder handling (use
  vectorization), or System.Decimal arithmetic unrelated to IEEE semantics.
---

# Floating-point in dotnet/runtime

The general guidance for .NET floating-point types lives in the official documentation. **Read it
first** and defer to it for anything not specific to this repo:

- [Work with IEEE 754 floating-point in .NET](https://learn.microsoft.com/dotnet/standard/floating-point)

The repo-specific contracts are in
[`docs/coding-guidelines/floating-point-guidelines.md`](/docs/coding-guidelines/floating-point-guidelines.md).
This skill distills what to enforce when authoring or reviewing floating-point changes here.

## Scope

- Area labels: `area-System.Runtime` (primitives, `Math`, `MathF`), `area-System.Numerics`
  (`Half`, `BFloat16`, IEEE decimal types, generic-math interfaces), `area-System.Runtime.Intrinsics`
  (vector floating-point APIs), `area-System.Numerics.Tensors` (`TensorPrimitives`).
- Source: `src/libraries/System.Private.CoreLib/src/System/{Double,Single,Half,Math,MathF}.cs`,
  `Number.Formatting.cs`, `Number.Parsing.cs`, `Number.NumberToFloatingPointBits.cs`,
  `Number.DecimalIeee754*.cs`, `System/Numerics/{BFloat16,Decimal32,Decimal64,Decimal128,IFloatingPoint*,TotalOrderIeee754Comparer}.cs`,
  `System/Runtime/Intrinsics/VectorMath.cs`, `src/coreclr/runtime/MathHelpers.cpp`.
  The shared parser also lives in `src/libraries/Common/src/System/Number.Parsing.Common.cs`.
- Tests: `src/libraries/System.Runtime/tests/System.Runtime.Tests/System/{Double,Single,Half}Tests*.cs`,
  `System.Runtime.Extensions.Tests/System/{Math,MathF}.cs`,
  `src/libraries/Common/tests/System/{GenericMathTestMemberData,RealParserTestsBase}.cs`.

## Review checklist

Check in this order; each item is a correctness bug if violated.

1. **NaN.** Every comparison-based branch handles NaN. `Equals`/`CompareTo`/`GetHashCode` treat NaN
   as equal to itself; operators do not. `value == double.NaN` is always false; use `double.IsNaN`.
   Do not attribute that comparison to CS1718, which concerns comparing an expression with itself.
   Bitwise equality is not a drop-in stronger form of floating-point equality: it distinguishes signed
   zeros but can consider identical NaN encodings equal. Arithmetic results do not depend on a NaN
   payload or sign without a platform guard; bit casts and `CopySign` are bit-exact. The managed
   `Half`/`BFloat16` negation paths can quiet signaling NaNs; do not infer bit preservation from the
   operator name. `CompareTo`/`Equals` also treat `-0.0` and `+0.0` as equal; this is not IEEE
   totalOrder. Use `TotalOrderIeee754Comparer<T>` when `-0` must order before `+0` or NaNs must
   order by sign and signaling/quiet class.
2. **Signed zero.** Identities and fast paths preserve `-0` (`x + 0` is not an identity). Results whose
   IEEE sign depends on zero inputs (`Round`, `Sqrt`, `Atan2`, `CopySign`, `Min`/`Max`) are correct.
3. **Min/Max family.** The implementation matches its documented IEEE operation (`maximum`,
   `maximumNumber`, `maximumMagnitude`, and the min counterparts). Scalar, `Vector*`, and
   `TensorPrimitives` forms agree for those operations. `Clamp` has overload-specific validation,
   NaN-bound, and signed-zero behavior; use the guidelines, not an assumed scalar equivalence.
   `*Native` is never used to implement a non-native extrema API.
4. **Rounding.** One rounding per operation, ties-to-even. No implicit FMA, no wider intermediate
   unless proven equivalent, no add-0.5-and-truncate midpoint rounding. Starting in .NET 11, binary
   `Math.Round`/`MathF.Round` with a digit count round the exact binary input. Degree/radian conversion
   is correctly rounded, not a single rounded factor.
5. **Conversions.** Narrowing rounds once from the source (no `double` → `float` → `Half`, no
   `ulong` → `double` → `float`). CoreCLR binary-float casts to fixed-width integers saturate and map
   NaN to `0`; `checked` throws.
   `ConvertToIntegerNative` explicitly permits platform-dependent overflow and NaN results.
   For a `long`-to-`float` double-rounding repro, `2^60 + 2^36` is the exact midpoint and rounds to
   `2^60` both directly and through `double`; adding one (`2^60 + 2^36 + 1`) makes the exact source
   exceed the midpoint, so direct conversion rounds to `2^60 + 2^37` while conversion through
   `double` first rounds to the midpoint and then to `2^60`. Loss of bits in the intermediate
   `double` alone does not prove a final `float` mismatch; show that the intermediate rounding changes
   the relation to a `float` rounding midpoint. The `float` bit patterns are `0x5D800000` for
   `2^60` and `0x5D800001` for `2^60 + 2^37`.
   Verify proposed halfway/sticky-bit test values and expected results at the destination precision.
   Prefer direct conversion; do not treat setting the source integer's low bit as a sticky-bit fix.
   Any manual rounding path must derive its retained/discarded-bit boundaries and prove them with
   exact halfway and sticky-bit tests.
   When discussing a decimal literal converted to binary floating point, verify whether it is exactly
   representable at the target precision; large decimal values are not automatically inexact (for
   example, `1e22` is exactly representable as `double`).
6. **Determinism.** Correctly rounded operations agree on numerical results and signed zeros across
   platforms; NaN payloads follow item 1. Approximated functions meet their accuracy and special-value
   contract; whether they may vary by platform (C-runtime-backed functions, `*Estimate`/`*Native`, managed
   code using `MultiplyAddEstimate` such as `Lerp`) is documented rather than inferred from the name.
   Do not infer a universal ULP bound for transcendental functions; check the specific API contract.
   Bitwise cross-platform consistency and correct rounding are separate properties: a shared
   approximation can be consistent without being correctly rounded.
   JIT value numbering constant-folds several `Math`/`MathF` intrinsics (for example `Round`,
   `ILogB`, and `Sin`) at compile time. A change to a managed implementation or its special values
   must keep constant and runtime inputs agreeing, or update the folding in the same change; test
   both constant and non-constant arguments.
7. **Parse/format.** Fewest-significant-digit round-trip formatting (binary types), quantum-preserving
   formatting (IEEE decimal types), and correctly rounded parsing are preserved; string assertions use
   `CultureInfo.InvariantCulture`. Cover hex floats, partial-parse consumed counts, overlapping custom
   signs, and UTF-8/UTF-16 parity. For `NumberBuffer` changes, check
   [retained digits versus discarded tails](/docs/coding-guidelines/floating-point-guidelines.md#parsing-and-formatting)
   before changing midpoint logic.
8. **Behavioral change.** Any change to an observable result, including the last bit, needs a
   justification against IEEE 754 and breaking-change consideration.

## Test coverage bar

- Exact operations are asserted bit-exactly with `AssertExtensions.Equal(expected, actual)`.
- Test oracles handle NaN and infinities before subtraction or relative scaling. Variance is zero
  or finite and positive; scaling an infinite expected value must not turn it into infinite tolerance.
  The computed tolerance must also remain finite when scaling finite inputs.
  Reuse `AssertExtensions.Equal`, and check zero's sign separately when the contract requires it.
- Each operation covers `NaN`, `±Infinity`, `±0`, `±Epsilon`, subnormal boundaries, the smallest
  normal, `MaxValue`, overflow and integer thresholds, and exact half-way cases.
- Conversions include a value half an ULP from a target-representable value with and without a
  sticky bit below the intermediate precision.
- Shared scalar/vector expectations go in `GenericMathTestMemberData.cs`; add corresponding tensor
  cases in the tensor tests rather than assuming they consume that file.
- A new type or interface member gets coverage for every implementing type.

Request the specific missing case; do not accept "covered by existing tests" without locating it.

## API proposal bar

- New operations map to a named IEEE 754 operation where one exists and use .NET's existing naming
  (`MaxNumber`, not `FMax`; `Ieee754Remainder`, not `Remainder`).
- An operation is added to the generic-math interface that owns it, then to every implementing
  primitive, `Vector64/128/256/512`, `Vector<T>`, and `TensorPrimitives` where the shape applies.
  Scalar members go on the numeric types, not on the legacy `Math`/`MathF` classes.
- Platform-varying variants are named `*Native` or `*Estimate` and paired with a deterministic API.
- Proposals specify NaN, signed-zero, overflow, and rounding behavior explicitly.

## Triage notes

By-design behavior is explained in the public article; link the relevant section when closing an
issue rather than restating it.

- "Different result on Linux/macOS/Arm64" for `Sin`, `Pow`, `Exp`, and similar is expected C-runtime
  variance unless the difference exceeds the documented accuracy or breaks an IEEE special case
  ([Math functions and platform differences](https://learn.microsoft.com/dotnet/standard/floating-point#math-functions-and-platform-differences)).
- `0.1 + 0.2 != 0.3` and similar representation questions are by design
  ([Round to a representable value](https://learn.microsoft.com/dotnet/standard/floating-point#round-to-a-representable-value)).
- `Math.Max(NaN, x)` returning NaN is by design (IEEE `maximum`); point to `double.MaxNumber` or
  `float.MaxNumber`. There is no `Math.MaxNumber` method
  ([Minimum and maximum](https://learn.microsoft.com/dotnet/standard/floating-point#minimum-and-maximum)).
- A `(int)double` result differing from older .NET on x64 for out-of-range input is the saturating
  conversion behavior, not a regression
  ([To integers](https://learn.microsoft.com/dotnet/standard/floating-point#to-integers)).
- `"G17"`/`"G9"` advice and reports that `"R"` fails to round-trip apply to .NET Framework and .NET Core
  before 3.0; extra `"G"` digits show the stored binary value
  ([Round-trip format specifier](https://learn.microsoft.com/dotnet/standard/base-types/standard-numeric-format-strings#RFormatString)).
- Double rounding, incorrect `-0`, and wrong NaN handling are bugs; confirm with a bit-level repro.
  Integer to `Half` through `float` is safe because integers in the finite rounding range are exact in
  `float` and larger magnitudes round to infinity; `long`/`ulong` to `float` through `double` is not.
  Scalar/vector differences are bugs when the API requires exact agreement, not when its contract
  permits approximations or specifies different clamp behavior.