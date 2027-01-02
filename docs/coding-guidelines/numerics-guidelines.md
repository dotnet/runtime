# Numerics guidelines

The general guidance for .NET numeric types and generic math lives in the official documentation:

- [Numerics in .NET](https://learn.microsoft.com/dotnet/standard/numerics)
- [Generic math](https://learn.microsoft.com/dotnet/standard/generics/math)
- [Work with IEEE 754 floating-point in .NET](https://learn.microsoft.com/dotnet/standard/floating-point),
  including generic floating-point code, `System.Decimal` scale, and complex numbers

**Read them first** and defer to them for general behavior. This document records only the
conventions dotnet/runtime follows when implementing and reviewing the primitive numeric types,
`Int128`/`UInt128`, `Half`, `BFloat16`, the IEEE decimal types, `NFloat`, `BigInteger`, `Complex`,
`Complex<T>`, the `System.Numerics` vector and matrix types, and every type implementing the
`System.Numerics` generic-math interfaces. Floating-point implementation contracts are in
[floating-point-guidelines.md](floating-point-guidelines.md); SIMD implementation guidance is in
[vectorization-guidelines.md](vectorization-guidelines.md).

## Where code lives

| Type or feature | Source | Tests |
| --- | --- | --- |
| Primitive numerics, `Int128`, `UInt128`, `Half`, `Math` | `src/libraries/System.Private.CoreLib/src/System/` | `System.Runtime/tests/System.Runtime.Tests/System/*Tests*.cs` |
| Generic-math interfaces, `BFloat16`, IEEE decimals, `BitOperations`, `Vector2/3/4`, `Matrix3x2`, `Matrix4x4`, `Plane`, `Quaternion`, `Vector<T>` | `src/libraries/System.Private.CoreLib/src/System/Numerics/` | `System.Runtime.Tests`, `System.Numerics.Vectors/tests` |
| `BigInteger`, `Complex`, `Complex<T>` | `src/libraries/System.Runtime.Numerics/src/System/Numerics/` | `System.Runtime.Numerics/tests` |
| `NFloat` | `System.Private.CoreLib/src/System/Runtime/InteropServices/NFloat.cs` | `System.Runtime.InteropServices/tests` |
| Down-level packages | `Microsoft.Bcl.Numerics`, `Microsoft.Bcl.Memory` | Their own `tests` folders |

Reference assemblies live in each library's `ref` folder (`System.Runtime/ref/System.Runtime.cs` for
primitive numerics and generic math, `System.Numerics.Vectors/ref/System.Numerics.Vectors.cs` for
vectors and matrices, `System.Runtime.InteropServices/ref/System.Runtime.InteropServices.cs` for
`NFloat`). Public surface changes update the ref source.

## Interface model

Generic math is a layered set of interfaces. Interface placement weighs two needs: every implementer
must be able to provide the member meaningfully, and generic code constrained to a given interface
must be able to reach it. A query that is only interesting for some types can still belong on a
broader interface so code constrained to that interface can use it for opportunistic light-up or
dispatch. For example, `IsNaN`, `IsInfinity`, and `IsComplexNumber` are on `INumberBase<TSelf>`:
they only vary for floating-point or complex types, but integer implementations return a constant,
and an algorithm constrained to `INumberBase<T>` can still branch on them. Do not move such a member
to a narrower interface to make it "fit"; that removes it from generic code that needs it.

Current placement:

- Operators and identities: `IAdditionOperators`, `IMultiplicativeIdentity`, and similar.
- `INumberBase<TSelf>`: any number, including complex and non-ordered types. Classification
  (`IsNaN`, `IsInteger`, `IsCanonical`), `Abs`, `CreateChecked`/`CreateSaturating`/`CreateTruncating`,
  parsing (including `TryParsePartial`), `MultiplyAddEstimate`.
- `INumber<TSelf>`: ordered numbers. `Clamp`, `Max`, `Min`, `Sign`, `CopySign`, `MaxNumber`.
- `IBinaryNumber<TSelf>`: base-2 numbers. `IsPow2`, `Log2`, `AllBitsSet`.
- `IBinaryInteger<TSelf>`: `DivRem`, `LeadingZeroCount`, `PopCount`, `RotateLeft`, `TrailingZeroCount`,
  `TryReadBigEndian`/`TryWriteLittleEndian`, `GetByteCount`, `GetShortestBitLength`.
- `IFloatingPoint*` and the function interfaces (`IExponentialFunctions`, `ITrigonometricFunctions`,
  and others): see the floating-point guidelines.
- `ISignedNumber<TSelf>` adds `NegativeOne`; `IUnsignedNumber<TSelf>` is a marker interface with no
  members.

Adding a member to an existing interface must be `static virtual` with a correct default
implementation; an abstract member breaks every external implementer. The default must be correct for
all plausible implementers, not only the primitives. Primitives override defaults when a direct
implementation is faster.

Test a changed default through a wrapper that does not override it, as in
[`DimTests.GenericMath.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Numerics/DimTests.GenericMath.cs).
Calling a primitive through a generic constraint can still dispatch to its override and miss a broken
default. Useful counterexamples are `LeadingZeroCount` on negative signed values (zero, not
`Log2(negative)`), `Min` with a first-operand NaN, and `Sign(NaN)` (`ArithmeticException`).

## Implementing an interface on a type

- **Implicit (public) implementation** for members that are meaningful on the concrete type:
  `int.Abs`, `int.Clamp`, `int.IsPow2`, `int.Log2`, `double.Sin`.
- **Explicit implementation** for members that are constant or meaningless for the type
  (`INumberBase<int>.IsNaN`, `IsInfinity`, `IsComplexNumber`), members that duplicate an existing public
  member (`INumber<int>.MaxNumber` forwarding to `Max`, `IMinMaxValue<int>.MaxValue` forwarding to the
  `const`), operators the language already provides on primitives, and the `TryConvert*` hooks.
- The explicit member forwards to the public one; do not duplicate logic.
- Every primitive of the same kind exposes the same public surface. Adding `int.Foo` requires the same
  member on `sbyte`, `short`, `long`, `nint`, `Int128`, and the unsigned counterparts unless the API
  review says otherwise. Do the same for `double`/`float`/`Half`/`BFloat16`/`NFloat`.

## Conversions

`TSelf.CreateChecked/CreateSaturating/CreateTruncating<TOther>(value)` call
`TSelf.TryConvertFrom*(value)` first and then `TOther.TryConvertTo*<TSelf>(value)`, and throw
`NotSupportedException` if neither recognizes the pair. Rules:

- **Semantics (fixed-width integer destinations from real numbers).** `Checked` throws
  `OverflowException` when the value is out of range. `Saturating` clamps to `MinValue`/`MaxValue`.
  `Truncating` wraps for integer-to-integer (keeps the low bits, two's complement) and, for
  floating-point to integer, truncates toward zero and
  saturates. NaN converts to `0` for saturating and truncating and throws for checked.
- **Semantics (binary floating-point destinations from real inputs).** No mode throws for overflow:
  out-of-range values round to infinity under round-to-nearest in all three modes, and NaN stays NaN.
- **Responsibility split between CoreLib primitives.** To avoid duplicating every pair, `ConvertFrom`
  handles types with the same signedness and `ConvertTo` handles the opposite signedness. The unsigned
  side also handles `decimal`. Follow the comment in `Int32.TryConvertFromChecked` when adding a type.
  IEEE decimal types handle the primitive pairs themselves rather than relying on that split.
- **Types outside CoreLib** (`BigInteger`, `Complex`) handle both directions for the CoreLib
  primitives, because the primitives cannot reference them.
- `Complex<T>` conversion hook order depends on direction. Converting a real `TOther` into
  `Complex<T>` first handles `TOther == T` and non-generic `Complex`, then tries
  `T.TryConvertFrom*` before `TOther.TryConvertTo*`. Converting `Complex<T>` to a real `TOther` first
  handles `TOther == T`, non-generic `Complex`, and `BigInteger`; ordinary real-component conversion
  then tries `T.TryConvertTo*` before `TOther.TryConvertFrom*`. For checked conversion with a
  nonzero imaginary component, `TOther == T` returns `T.NaN`, `TOther == BigInteger` throws
  `OverflowException`, and non-generic `Complex` converts both components through checked `double`
  conversions. For other destinations, only `T.TryConvertToChecked(T.NaN, ...)` is tried. If it
  returns `false`, `Complex<T>` throws `OverflowException` and does not try the destination's
  `TryConvertFromChecked`. For example,
  converting `Complex<double>(1, 2)` to `float` throws because `double.TryConvertToChecked<float>`
  returns `false`. This conflicts with the `Complex<T>` source comment that floating-point targets
  return NaN; verify current behavior and tests rather than inferring the contract from the comment
  or ordinary primitive `Create*` dispatch.
- A `TryConvert*` method returns `false` only for an unrecognized `TOther`. A recognized but
  out-of-range value throws (checked) or clamps/wraps; it does not return `false`.
- Every new numeric type supports its intended conversion pairs in all three modes, adding cases to
  existing types only where assembly dependencies permit.

## Integer semantics

- Fixed-width generic-math shifts mask the amount to the type's bit width (`x << 65` equals
  `x << 1` for `long`). C# expressions on types narrower than `int` instead promote to `int`;
  do not apply that promotion's 32-bit mask to their generic-math operators.
  `>>` is arithmetic for signed types, `>>>` is logical. `BigInteger` shifts are not masked.
- `BigInteger` bitwise operators behave as if the value were infinite-precision two's complement.
  `GetByteCount`, `TryWriteBigEndian`, and `GetShortestBitLength` follow the same model.
- `DivRem`, `/`, and `%` truncate toward zero. `IBinaryInteger<TSelf>.Divide`, `DivRem`, and
  `Remainder` overloads taking `DivisionRounding` provide `Floor`, `Ceiling`, `AwayFromZero`, and
  `Euclidean` variants; reuse them rather than hand-rolling adjusted division.
- Fixed-width binary integer arithmetic wraps when unchecked; checked operators
  (`operator checked +`) throw `OverflowException`. Every type with `IAdditionOperators` that can
  overflow implements the checked operators.
- `Abs(MinValue)` throws `OverflowException` for signed fixed-width integers. `MinValue / -1` throws
  for `int`, `long`, `nint`, and `Int128`; `sbyte` and `short` division is performed on promoted `int`
  values, so the C# expression yields the positive promoted result and the generic
  `IDivisionOperators` implementation narrows unchecked to `MinValue`.
- `BitOperations.RoundUpToPowerOf2` returns 0 for an input of 0 and when the result would overflow;
  `LeadingZeroCount`/`TrailingZeroCount` of 0 return the operand's bit width. Generic bitwise and
  shift members behave as if every `IBinaryInteger<TSelf>` value were two's complement.

## Binary integer interchange

`IBinaryInteger<TSelf>.TryReadBigEndian` and `TryReadLittleEndian` decode an integer, not a
fixed-size bit reinterpretation. `isUnsigned` describes the source encoding, not the destination type.
For an `int` destination, the single byte `0x80` represents `128` when unsigned and `-128` when signed.
Short signed inputs are sign-extended. Wider inputs are accepted when the extra bytes are redundant
sign/zero extension and the value fits; nonredundant high bytes or a retained sign bit inconsistent
with the source value must not be silently truncated. Empty input represents zero.

The `TryRead*` methods return `false` on overflow; the interface's `Read*` wrappers throw
`OverflowException`. Keep these rules separate from truncating generic conversions and from
fixed-size `BinaryPrimitives` reads. Start with
[`Int32.TryReadBigEndian`](/src/libraries/System.Private.CoreLib/src/System/Int32.cs) and the signed,
unsigned, short, oversized, and empty cases in
[`Int32Tests.GenericMath.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Int32Tests.GenericMath.cs);
cover both byte orders and destination signedness when changing the shared contract.

## Parsing

- `TryParsePartial` parses a numeric prefix and reports UTF-16 code units or UTF-8 bytes consumed,
  including consumed whitespace; failure reports zero consumed. The `INumberBase<T>` default instead
  calls `TryParse` and consumes the entire input on success. Stopping at invalid text is not a public
  `NumberStyles` flag.
- `AllowLeadingWhite` permits whitespace after an allowed leading sign or opening parenthesis too.
  Custom signs use the longest matching token, preferring the positive sign on equal-length matches.
  Compare the configured sign strings' lengths, not the encoded byte lengths: compatible spaces can
  match in both encodings despite differing byte lengths. Check both leading and exponent signs.
  Test custom `NumberFormatInfo` sign and currency strings that begin with whitespace, in trailing
  as well as leading positions; no built-in culture exercises them, so CI cultures cannot catch the
  regression.
- UTF-8 and UTF-16 parsing match configured symbols consistently, including U+0020/U+00A0/U+202F
  compatibility substitutions. Malformed UTF-8 continuation bytes are not substitute space scalars.

## Color interchange

`System.Numerics.Colors.Argb<T>` and `Rgba<T>` describe component layouts, not a color-management
policy. Reordering channels does not convert color spaces, transfer functions, or component ranges.
The `struct` constraint does not guarantee unmanaged components or compatibility with a particular
native pixel format.

Separate memory order from a packed integer's significance. `Argb<byte>` stores A, R, G, B;
`Argb.CreateBigEndian` and `ToUInt32BigEndian` use `0xAARRGGBB` on either host byte order,
while the little-endian helpers use `0xBBGGRRAA`. The helpers already handle host endianness.
For example, A=`0x11`, R=`0x22`, G=`0x33`, B=`0x44` packs as `0x11223344` with
`ToUInt32BigEndian`, even on a little-endian machine where a raw four-byte reinterpretation is
`0x44332211`. `System.Drawing.Color.FromArgb(int)` expects the former significance; do not choose
the helper based on the host. `Rgba` instead uses `0xRRGGBBAA` and `0xAABBGGRR`.

Start with the [color helpers](/src/libraries/System.Private.CoreLib/src/System/Numerics/Colors)
and the independent channel-shift expectations in
[`Argb.Tests.cs`](/src/libraries/System.Numerics.Vectors/tests/Argb.Tests.cs) and
[`Rgba.Tests.cs`](/src/libraries/System.Numerics.Vectors/tests/Rgba.Tests.cs).
Use distinct channel bytes: all-zero or all-ones cases cannot detect a channel reversal.

## BigInteger

- The value is stored inline in `_sign` when it fits in `int` (excluding `int.MinValue`); otherwise
  `_sign` is `±1` and the magnitude is a `nuint[]` in `_bits`. The compatibility serialization
  fields are `_sign` and `_bits`, but serialized `_bits` is a `uint[]`, not a native-width array.
  Preserve the names and types in `GetObjectData` and the serialization constructor. Invariants
  (no leading zero limbs, inline form when possible) must hold after every operation.
- `LeadingZeroCount`, `PopCount`, `TrailingZeroCount`, and rotations use platform-independent
  32-bit-word semantics, not the native limb width (`PopCount(-1)` and `TrailingZeroCount(0)` are 32).
- Starting in .NET 11, conversions to `double`, `float`, `Half`, and `BFloat16` round to nearest,
  ties to even, at the destination precision, overflowing to infinity. Earlier implementations
  could truncate to `double` or lose accuracy converting through it. Do not round an intermediate
  to `double` precision before rounding to the destination.
  Conversions from finite binary floating-point values truncate toward zero; infinities throw in every
  generic conversion mode, while NaN throws for checked and becomes zero for saturating/truncating.
- Algorithms live in `BigIntegerCalculator.*.cs` and operate on spans. Use the `RentedBuffer`/pool
  helpers for temporary storage. Thresholds for algorithm switches (Karatsuba, Toom-3, Burnikel-Ziegler)
  are measured constants; changes to them need benchmark data across sizes.
- Avoid per-limb allocation. Preserve large-input scaling of parsing and formatting; correctness
  tests alone do not establish complexity.
- Hex and binary parsing are two's complement: a leading digit with the high bit set is negative
  (`BigInteger.Parse("FF", NumberStyles.HexNumber)` is `-1`; `"0FF"` is `255`). `ToString("X")` emits a
  leading `0` when needed to keep a positive value positive.
- `ToByteArray()`/`TryWriteBytes` default to little-endian two's complement; `isUnsigned` and
  `isBigEndian` select the other layouts, and the constructor taking bytes accepts the same flags.
  Round-trip tests cover every combination.

## Complex

- `Complex<T>` (`Complex.Generic.cs`, `where T : IFloatingPointIeee754<T>, IMinMaxValue<T>`) holds the
  implementation; the non-generic `Complex` (`Complex.cs`) wraps `double` components and delegates to
  `Complex<double>`. Fix behavior in `Complex<T>`; keep `Complex` a thin forwarder.
- Starting in .NET 11, special values (signed zeros, infinities, NaNs) follow C23 Annex G except for
  the API-specific zero cases below. `operator *` applies the
  G.5.1 infinity recovery; `operator /` uses Smith's formula plus the G.5.1 recovery and may differ from
  the Annex G reference algorithm only in the sign of a zero quotient component, which Annex G leaves
  unspecified. The elementary functions apply Annex G prologues for non-finite and overflowing inputs.
  Scalar `Complex<T> * T` / `Complex<T> / T` promote to `(right + 0i)` and route through the complex
  path. `Pow` returns `One` for zero power and otherwise returns `Zero` for zero value before
  considering special values; other non-finite or overflowing inputs use `Exp(power * Log(value))`,
  matching `cpow`.
- `Reciprocal(Zero)` returns `Zero`, not an infinity; this is an API-specific exception.
- A change that alters a special-value result is a behavioral change: cite the Annex G clause, update
  the generic harness in `System.Runtime.Numerics/tests/ComplexTests.SpecialValues.cs` (which runs
  `double`, `float`, and `Half` against an independent Annex G reference), and file breaking-change
  documentation.
- Finite-input accuracy is outside Annex G; known accuracy limitations are commented at the affected
  functions. Do not trade Annex G conformance for finite-path accuracy or vice versa without tests for
  both.
- `==` compares components with IEEE `==` (a NaN component makes it false; `+0 == -0`); `Equals`
  uses `T.Equals` (NaN equals NaN), and hashing combines the component hashes consistently with it.
- Interface membership (`INumberBase`, not `INumber`) and whole-value classification follow
  [Work with complex numbers](https://learn.microsoft.com/dotnet/standard/floating-point#work-with-complex-numbers).
  `IsNaN` is defined as neither finite nor infinite; keep `Complex` and `Complex<T>` consistent.
- Checked conversions to real types with a nonzero imaginary component produce NaN when the
  destination is the component type `T` and throw for integer/`decimal` destinations. For other
  destinations, this branch calls only `T.TryConvertToChecked(T.NaN, ...)`, without the destination's
  `TryConvertFromChecked` fallback. Consequently, `Complex<double>` to `float` or `Half` throws
  `OverflowException` even though conversion from `double.NaN` succeeds. This differs from the
  implementation's stated intent to return NaN for floating-point destinations. The zero-imaginary
  branch tries both hooks. Saturating and truncating conversions discard the imaginary component and
  convert the real component.
- Conversions between different `Complex<T>` instantiations do not use the component-wise special
  case for non-generic `Complex`. They can route through a real component: for example,
  `Complex<float>.CreateSaturating(new Complex<double>(1, 2))` currently returns `(1, 0)`, and
  the checked conversion throws. Test nonzero imaginary components and investigate any loss rather
  than assuming the current behavior is the intended complex-to-complex contract.

## decimal

- A `decimal` is a 96-bit unsigned integer, a sign, and a scale of 0 to 28. Scale is preserved, so
  `1.0m + 1.00m` is `2.00m` and formats with two digits; `Equals`, `==`, and `GetHashCode` ignore
  scale. It has no NaN or infinities but represents negative zero (observable through
  `decimal.IsNegative`).
- Default `ToString()` preserves the stored scale, while a precision format such as `G29` can trim
  insignificant trailing zeros (`2.00m.ToString("G29")` produces `"2"`). `G29` is useful for
  round-tripping, not for retaining the original scale.
- Results that need more than 28-29 significant digits are rounded to nearest, ties to even;
  `Math.Round(decimal)` also defaults to `MidpointRounding.ToEven`. Overflow throws
  `OverflowException` in every context.
- Starting in .NET 11, conversions between `decimal` and `double`/`float` round the exact source value
  once to the destination. .NET 10 instead uses a 15/7-digit decimal approximation on the way to
  `decimal`. NaN, infinities, and out-of-range values throw when cast to `decimal`; binary negative
  zero converts to positive decimal zero.
- `decimal.GetBits`/`TryGetBits` expose the layout: three magnitude words and a flags word with the
  scale in bits 16-23 and the sign in bit 31. The constructor taking bits validates the flags word.
- For the `IFloatingPoint<decimal>` exponent and significand convention, see
  [Decode `System.Decimal` scale](https://learn.microsoft.com/dotnet/standard/floating-point#decode-systemdecimal-scale);
  do not equate the reported exponent with the stored scale.
- Implementation is in `Decimal.cs` and `Decimal.DecCalc.cs`; tests in
  `System.Runtime.Tests/System/DecimalTests*.cs`. The IEEE 754 decimal types (`Decimal32`/`64`/`128`)
  are covered by the floating-point guidelines.

## Vector and matrix types

- `Vector2`, `Vector3`, `Vector4`, `Plane`, `Quaternion`, `Matrix3x2`, and `Matrix4x4` are implemented
  over `Vector128<float>` (`AsVector128()`) where possible, so their operations accelerate on every
  platform with 128-bit SIMD. New members follow the same approach rather than per-field scalar code.
- They follow the same floating-point semantics as `float` and their `Vector128` equivalents; for
  example `Vector4.Max` matches `float.Max` lane-wise. `Clamp` follows vector semantics:
  `Min(Max(value, min), max)` without throwing for reversed bounds, unlike scalar `float.Clamp`.
- `Vector2`/`Vector3` comparisons and reductions use only their logical lanes. Padding must not
  contribute to a result, including the sign of a zero reduction.
- `Equals` follows `float.Equals` per lane (NaN equals NaN), while `==` follows IEEE comparison (NaN is
  unequal to itself). The same split applies to `Vector64/128/256/512<T>` and `Vector<T>`.
- `Vector<T>.Count` is hardware- and configuration-dependent (`DOTNET_MaxVectorTBitWidth`); code and
  tests never assume a specific width.
- Matrix conventions are row-major with row vectors (`v * M`), matching the existing API.
  Do not mix conventions within a type.
- `Vector2`/`Vector3`/`Vector4` memory layouts (8, 12, and 16 bytes of sequential `float` fields, with
  `float` alignment) are an interchange contract. Implementations can widen in registers but must
  never read or write past the struct. Algorithms and scope follow DirectXMath; equality is exact per
  component, with no tolerance or normalization.
- `[Intrinsic]` on these types is load-bearing: the JIT uses it for SIMD-type recognition and
  over-budget inlining. Do not remove it as cosmetic.
- `new Vector<T>(T[])` intentionally throws `NullReferenceException` for null input (a historical
  performance choice) and `ArgumentOutOfRangeException` for a short array.

## Generic code inside the libraries

- Use `typeof(T) == typeof(int)` checks for per-type specialization; the JIT removes untaken branches
  for value-type instantiations. Order checks so the common types come first.
- Prefer the generic-math interfaces over `IConvertible` or boxing in new generic code.
- Do not constrain on a broader interface than the algorithm needs; `INumberBase<T>` excludes ordering,
  so do not compare with `<` on it.
- Keep `Number` and similar hot static helpers free of static constructors. Use RVA-backed
  `ReadOnlySpan<byte>` data or a nested lazy holder type (such as `SmallNumberCache`) so unused data
  trims and callers avoid class-initialization checks.

## API proposal bar

- The proposal names the interface the member belongs on and justifies it against the interface
  layering above.
- For `INumberBase<TSelf>` changes, derive the BCL implementer set from
  `System.Runtime/ref/System.Runtime.cs`, `System.Runtime.Numerics/ref/System.Runtime.Numerics.cs`,
  and `System.Runtime.InteropServices/ref/System.Runtime.InteropServices.cs`. The current inventory
  includes `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `nint`, `nuint`,
  `Int128`, `UInt128`, `char`, `Half`, `float`, `double`, `decimal`, `BFloat16`, `Decimal32`,
  `Decimal64`, `Decimal128`, `BigInteger`, `Complex`, `Complex<T>`, and `NFloat`; do not infer the
  set from the `System.Numerics` namespace alone.
- It lists every type that gains the member (primitive parity) and whether each is implicit or
  explicit.
- Behavior is specified for overflow, `MinValue`, zero, negative inputs, and NaN where applicable.
- Names follow existing generic-math naming (`LeadingZeroCount`, not `Clz`; `CreateSaturating`, not
  `ConvertClamped`).

## Testing

- Exercise generic-math interface members through the helpers in
  `src/libraries/Common/tests/System/GenericMathHelpers.cs` (for example
  `NumberBaseHelper<T>.CreateChecked`). Call through the helpers so explicit implementations are
  covered, not only the public members. Most primitive tests use `*Tests.GenericMath.cs`;
  `BFloat16` tests are in `System.Runtime.Tests/System/Numerics/BFloat16Tests.cs`, and IEEE decimal
  tests are in `System.Runtime.Tests/System/Decimal32Tests.cs` (and the `64`/`128` counterparts).
- Cover boundaries: `0`, `1`, `-1`, `MinValue`, `MaxValue`, `MinValue + 1`, `MaxValue - 1`, values at
  each smaller type's range limit, and powers of two around the bit width.
- Conversions are tested for each type pair in checked, saturating, and truncating modes, including
  out-of-range and NaN sources.
- `BigInteger` tests include values on both sides of the inline/array boundary (`int.MinValue`,
  `int.MaxValue`, `±2^31`, `±2^32`, `±2^64`) and sizes on both sides of every algorithm threshold.
