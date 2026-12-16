# Floating-point guidelines

The general guidance for .NET floating-point types lives in the official documentation:

- [Work with IEEE 754 floating-point in .NET](https://learn.microsoft.com/dotnet/standard/floating-point)

That article covers type and format selection, binary and IEEE decimal encodings, `System.Decimal`
scale, representation and rounding, special values, the comparison kinds, the min/max family, fused
multiply-add, conversions between floating-point types and to integers, generic floating-point code,
complex numbers, platform variation of math functions, numerical testing, and round-trip and exact
formatting precision. **Read it first** and defer to it for general behavior. This document records
only the contracts dotnet/runtime enforces when implementing, changing, reviewing, or testing
`double`, `float`, `Half`, `BFloat16`, `NFloat`, `Decimal32`/`64`/`128`, and vector and tensor code
over them.

When this document, the public article, or IEEE 754 disagrees with existing code, treat it as a bug to
investigate, not a license to change behavior silently. Any observable change to a floating-point
result is a behavioral change and needs breaking-change consideration.

## Type and interface model

| Interface | Implementers |
| --- | --- |
| `IFloatingPoint<TSelf>` | Every floating-point type, including `System.Decimal`. |
| `IFloatingPointIeee754<TSelf>` | IEEE operations (`NaN`, infinities, `NegativeZero`, `Epsilon`, `FusedMultiplyAdd`, `Ieee754Remainder`, `ScaleB`, `ILogB`, `BitDecrement`/`BitIncrement`, transcendental interfaces). |
| `IBinaryFloatingPointIeee754<TSelf>` | `double`, `float`, `Half`, `BFloat16`, `NFloat`. |
| `IDecimalFloatingPointIeee754<TSelf>` | `Decimal32`, `Decimal64`, `Decimal128`; not `System.Decimal`. |

New floating-point types implement the full interface set of their format, keep parity with the
existing primitive surface (operators, math statics, parsing and formatting, conversions,
`BitConverter`, `BinaryPrimitives`), and reuse the shared implementation in `Number.*` and
`System.Numerics` rather than adding format-specific copies. New math operations are static members
on the numeric types and their generic-math interfaces; do not add members to the legacy `Math` and
`MathF` classes.

## NaN and signed zero

For the comparison kinds and special values, see
[Compare values](https://learn.microsoft.com/dotnet/standard/floating-point#compare-values) and
[Special values](https://learn.microsoft.com/dotnet/standard/floating-point#special-values).
Implementation rules:

- New types preserve the split between unordered operators, `Equals`/`CompareTo` (NaN equals NaN and
  sorts first), and `TotalOrderIeee754Comparer<T>`. `GetHashCode` normalizes every NaN and both zeros.
  For IEEE decimal types, total order also orders numerically equal cohort members by quantum exponent.
- `value == double.NaN` is always false; do not attribute it to CS1718, which concerns comparing an
  expression with itself. Do not use `x < 0` for `IsNegative`, which is true for a negative NaN.
- **Canonical NaN.** `double.NaN` and `float.NaN` are `0.0 / 0.0`, a negative quiet NaN on x86/x64.
  `Half.NaN` (`0xFE00`) and `BFloat16.NaN` (`0xFFC0`) intentionally match that pattern. Do not "fix" the
  sign.
- **Payloads are best-effort.** Arithmetic and conversions propagate a NaN payload where the hardware
  does; narrowing keeps the most significant payload bits and forces the quiet bit. RISC-V and
  WebAssembly canonicalize NaN. Bit casts, `CopySign`, and bitwise vector operations are bit-exact.
  The managed `Half`/`BFloat16` negation paths convert through `float` and can quiet signaling NaNs.
  `AssertExtensions.Equal` for `double`/`float`/`Half` compares bits and relaxes payload checks through
  `PlatformDetection.IsNaNPayloadPreservationExpected`.
- Bitwise equality is not a stronger floating-point equality: it distinguishes zeros but treats
  identical NaN encodings as equal. Use it only for representation contracts.
- Fast paths that replace an operation with an identity preserve signed zero: `x + 0.0` is not an
  identity for `-0.0`; `x - 0.0` and `x * 1.0` are. Operations whose IEEE result depends on a zero's
  sign (`Round(-0.4)`, `-0.0 + -0.0`, `Sqrt(-0.0)`, `Atan2`) must produce it.

## Minimum and maximum

The scalar semantics are in
[Minimum and maximum](https://learn.microsoft.com/dotnet/standard/floating-point#minimum-and-maximum).
Scalar, vector, and tensor forms implement the same IEEE operation:

| .NET API | IEEE 754:2019 operation |
| --- | --- |
| `T.Max`/`Min`, `Math.Max`/`Min`, `Vector128.Max`/`Min` | `maximum`/`minimum` |
| `T.MaxNumber`/`MinNumber`, `Vector128.MaxNumber`/`MinNumber` | `maximumNumber`/`minimumNumber` |
| `T.MaxMagnitude`/`MinMagnitude` | `maximumMagnitude`/`minimumMagnitude` (magnitude ties prefer the positive value for max, negative for min) |
| `T.MaxMagnitudeNumber`/`MinMagnitudeNumber` | `maximumMagnitudeNumber`/`minimumMagnitudeNumber` |
| `T.MaxNative`/`MinNative`, `Vector128.MaxNative`/`MinNative` | None; platform-specific |

`*Native` APIs expose platform-native semantics but do not guarantee a particular instruction or
optimal performance; for example, x86 `maxps` returns the second operand when either is NaN. Never
use them to implement an IEEE-defined API.

Every scalar `Clamp` throws `ArgumentException` when `min > max` (a NaN bound never triggers it), but
result semantics differ by overload:

- `Math.Clamp` and `BFloat16.Clamp` (which forwards to `Math.Clamp` on `float`) use ordered
  comparisons: `Math.Clamp(-0.0, +0.0, 1.0)` returns `-0.0`, and a NaN bound is ignored
  (`Math.Clamp(1.0, double.NaN, 2.0)` returns `1.0`).
- `double`, `float`, `Half`, and `NFloat` `Clamp`, the `INumber<T>.Clamp` default, and the IEEE
  decimal types compose `Min(Max(value, min), max)`: `double.Clamp(-0.0, +0.0, 1.0)` returns `+0.0`,
  and a NaN bound propagates (`double.Clamp(1.0, double.NaN, 2.0)` returns NaN).
- Vector `Clamp` composes `Min(Max(value, min), max)`, including NaN propagation, without validating
  bounds.
  `TensorPrimitives.Clamp` follows the vector contract for vector-supported types and `Half`, including
  its scalar remainder; other types defer to `T.Clamp`. `ClampNative` uses native extrema.

## Rounding and precision

- **Correct-rounding bar.** `+`, `-`, `*`, `/`, `Sqrt`, `FusedMultiplyAdd`, and conversions between
  formats are round-to-nearest, ties-to-even. Verify each type and backend; a wider intermediate is not
  proof. .NET has no dynamic rounding mode; code must not depend on or change it.
- **No implicit contraction.** The JIT does not fuse `a * b + c`. Use `FusedMultiplyAdd` for single
  rounding or `MultiplyAddEstimate` when either result is acceptable; `Lerp` uses `MultiplyAddEstimate`.
- **No extended intermediate precision** unless proven equivalent to rounding once in the declared type
  (see [double rounding](#double-rounding)).
- **Math functions.** On CoreCLR many scalar functions (`Sin`, `Cos`, `Exp`, `Log`, `Pow`, ...) call
  the C runtime and vary by platform; see
  [Math functions and platform differences](https://learn.microsoft.com/dotnet/standard/floating-point#math-functions-and-platform-differences).
  Managed implementations are not automatically bit-identical either: `Lerp` and some `VectorMath`
  kernels depend on FMA availability. A new managed implementation documents its accuracy target,
  special-value behavior, source algorithm, and whether results may vary by platform. Do not infer a
  universal ULP bound, and do not infer determinism from the absence of `Estimate` or `Native` in a name;
  bitwise consistency and correct rounding are separate properties.
- `Round` defaults to `MidpointRounding.ToEven`. `MidpointRounding` overloads handle the half-way case
  exactly, never by adding `0.5` and
  truncating (which double-rounds near `2^52`). Starting in .NET 11, the binary `Math.Round` and
  `MathF.Round` overloads with `digits` round the exact input rather than a prematurely scaled
  `value * 10^digits`. They accept any nonnegative `digits`; negative digits or invalid modes throw.
  In .NET 10 the corresponding digit limits are 15 for `double` and 6 for `float`.
- `DegreesToRadians` and `RadiansToDegrees` are correctly rounded, including subnormal results; a
  single rounded `Pi / 180` factor is not equivalent.
- `IsInteger`/`IsEvenInteger`/`IsOddInteger` reject NaN and infinities; both zeros are even integers,
  and nonzero subnormals are not integers. `RootN(x, n)` determines parity from integer `n`.
- `Ieee754Remainder` rounds the quotient to nearest even; `%` truncates like C `fmod`.

## Double rounding

The general rule, including overflow decided after rounding, is in
[Between floating-point types](https://learn.microsoft.com/dotnet/standard/floating-point#between-floating-point-types).
Implementation paths:

- `(Half)double` and `(BFloat16)double` round directly from `double` bits, not through `float`.
- Integer to `Half` may go through `float`: every integer below `2^24` in magnitude is exact in
  `float`, and larger magnitudes overflow `Half` on either path. Integer to `BFloat16` can double-round
  through `float` for larger integers and uses `RoundFromSigned`/`RoundFromUnsigned`.
- `ulong` (and `long` above `2^53`) to `float` rounds at `float` precision directly; check JIT,
  interpreter, and AOT paths where relevant. Losing bits in an intermediate `double` changes the final
  `float` only near a `float` rounding midpoint: `2^60 + 2^36` is the exact midpoint and rounds to `2^60`
  on both paths, while `2^60 + 2^36 + 1` rounds directly to `2^60 + 2^37` (`0x5D800001`) but through
  `double` to `2^60` (`0x5D800000`). Setting the source integer's low bit is not a sticky-bit fix.
- Starting in .NET 11, `decimal` to `Half`/`BFloat16` rounds directly to the destination; earlier
  paths could double-round through a binary intermediate. `Number.ComputeFloat` cannot be used when
  `-scale < TFloat.MinExponentRoundToEven`.
- Prove that rounding the wider intermediate cannot change the final rounding decision. In
  particular, an exact midpoint is fine; rounding a value just above or below a midpoint to
  the midpoint can lose the direction needed for rounding. For one basic operation (`+`, `-`,
  `*`, `/`, `Sqrt`) on target-exact binary inputs with `p` significand bits, `2p + 2` intermediate
  significand bits suffice with adequate intermediate exponent range. Fused multiply-add has no such precision-only bound:
  the addend can be far smaller than the product. `Half` uses a `double` FMA with a range-specific
  proof in its source. The current [`BFloat16.FusedMultiplyAdd`](/src/libraries/System.Private.CoreLib/src/System/Numerics/BFloat16.cs)
  uses a `float` FMA and can double-round: `1.5 * 1.0234375 + 2^-133` returns `1.53125` rather
  than the single-rounded `1.5390625`. Justify each intermediate width rather than copying
  another type's pattern.

When reviewing a conversion, construct an input exactly half an ULP of the target format away from a
representable value, plus a sticky bit below the intermediate format's precision, and check both paths.

## Conversions to integers

The public contracts are in
[To integers](https://learn.microsoft.com/dotnet/standard/floating-point#to-integers). Implementation
notes:

- CoreCLR saturation is implemented by `src/coreclr/runtime/MathHelpers.cpp` and JIT codegen; do not emit
  raw `cvttsd2si`-style instructions without the fix-up. Distinguish runtime cast behavior from
  generic-math helpers when investigating a release-specific result.
- `BigInteger` has no finite bounds: binary infinity throws in every `Create*` mode; NaN becomes zero
  only for saturating and truncating.

## Parsing and formatting

Format semantics, round-trip digits, exact-digit counts, and precision limits are in
[Format and parse values](https://learn.microsoft.com/dotnet/standard/floating-point#format-and-parse-values).
Implementation rules:

- Changes to `Number.Formatting`, `Number.Parsing`, `Number.NumberToFloatingPointBits`, Grisu, Dragon4,
  or Ryu-style code preserve fewest-significant-digit round-trip formatting for binary types,
  quantum-preserving formatting for IEEE decimal types, and correctly rounded parsing for any number of
  input digits.
- When converting a `NumberBuffer` to binary floating point, distinguish retained digits from a
  nonzero discarded tail (`HasNonZeroTail`). Discarded zeros do not move an exact midpoint; a
  discarded nonzero digit can move it above the midpoint even when no fractional digits remain in
  the buffer. At inputs that construct a temporary buffer for this conversion, remove retained
  fractional trailing zeros only when there is no nonzero discarded tail. Do not apply this
  normalization to decimal output that preserves scale or cohort. Compare exact ties with an
  otherwise identical input that adds a nonzero digit past buffer capacity.
- Tests that assert strings use `CultureInfo.InvariantCulture`.
- Binary types support `"X"`/`"x"` formatting and `NumberStyles.HexFloat` parsing; hex floats require
  `0x`/`0X` and a `p`/`P` binary exponent. Signs and the radix separator are culture-sensitive. See the
  shared parsing contracts in [numerics-guidelines.md](numerics-guidelines.md#parsing), including partial
  parsing and custom signs.
- Round-trip `-0`, NaN, infinities, subnormals, `MaxValue`, `Epsilon`, and exponent-range boundaries in
  tests. Reuse `src/libraries/Common/tests/System/RealParserTestsBase.cs` for new types.

## IEEE decimal types

Encodings, cohorts, and noncanonical patterns are in
[Decode IEEE decimal formats](https://learn.microsoft.com/dotnet/standard/floating-point#decode-ieee-decimal-formats).
Arithmetic is in `Number.DecimalIeee754*.cs`. Implementation rules:

- Operations produce the IEEE 754 preferred exponent; equality and hashing ignore the cohort.
- Default/`G`/`R` formatting preserves the cohort and signed zero; `G` honors precision and `R` ignores
  it. Standard and custom formats round ties to even; do not copy `System.Decimal` or binary custom-format
  away-from-zero tie handling.
- `EncodeBinary`/`DecodeBinary` (BID) and `EncodeDecimal`/`DecodeDecimal` (DPD) tests cover
  noncanonical encodings.
- Transcendental functions use the shared extended-precision `DiyFp128` kernels; add new functions there.

## Vector and tensor code

- Vectorized code meets the contract of the scalar API it accelerates, including NaN, signed zero, and
  the min/max family. Correctly rounded operations match exactly; approximated functions meet their
  documented accuracy and special-value behavior, which some APIs (for example `TensorPrimitives.Sin`)
  allow to vary by platform.
- Reassociating a reduction (`Sum`, `Dot`, `Product`) changes rounding; do not promise sequential-loop
  results or test inexact reductions bit-exactly.
  This does not justify address-dependent grouping: identical logical inputs under the same execution
  path must not change results merely because their buffer alignment changes, including after GC
  relocation. The shared tensor aggregation loops deliberately avoid floating-point alignment peeling.
  Compare the same cancellation-sensitive data at multiple element offsets when changing those loops;
  this is distinct from requiring identical results across vector widths or architectures.
- `VectorMath.cs` hosts the shared vector transcendental kernels used by `Vector64/128/256/512` and
  `TensorPrimitives`. Add new kernels there, generic over the vector type.

## Testing

- Compare exact results bit-for-bit with `AssertExtensions.Equal(expected, actual)`. Use the variance
  overload only for functions without a correctly rounded contract, scaled to the expected result's
  magnitude as the `CrossPlatformMachineEpsilon` pattern in
  `System.Runtime.Extensions.Tests/System/Math.cs` does.
- Validate the oracle as well as the operation. Handle NaN and infinities before subtracting or
  scaling; `!(difference > tolerance)` can silently accept NaN, and `abs(expected) * tolerance`
  can become infinity. Use zero or finite positive variance, scaling only finite values and ensuring
  the computed tolerance remains finite. Exercise
  NaN versus finite values, opposite infinities, and signed zero where required; an approximate
  comparison does not automatically enforce zero's sign. Tensor tests use
  [`Helpers.AssertEqualWithTolerance`](/src/libraries/System.Numerics.Tensors/tests/Helpers.cs),
  which delegates floating-point special cases to `AssertExtensions.Equal`. Expected values must
  be independent of the operation under test; do not round with the same API merely to compare it.
- Cover `NaN` (both signs where relevant), `±Infinity`, `±0`, `±Epsilon`, smallest and largest
  subnormal, smallest normal, `MaxValue`, values adjacent to integer and overflow thresholds, and exact
  half-way cases.
- Shared generic-math test data lives in `src/libraries/Common/tests/System/GenericMathTestMemberData.cs`
  for scalar and vector tests; add corresponding tensor cases separately.
- Primitive generic-math tests usually live in `*Tests.GenericMath.cs` in `System.Runtime.Tests`;
  `BFloat16` and IEEE decimal type tests live in their main `*Tests.cs` files; `NFloat` tests live in
  `System.Runtime.InteropServices/tests`. New interface members need coverage for each implementer.
- Test hardware-dependent paths with `DOTNET_EnableHWIntrinsic=0` as well as enabled.