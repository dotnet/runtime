---
name: system-runtime
description: >
  Conventions for core System.Runtime types and System.Runtime.CompilerServices
  in dotnet/runtime: Object, Array, Enum, Attribute, primitive type surface,
  RuntimeInformation, Serialization.Formatters (BinaryFormatter), Unsafe,
  RuntimeHelpers, RuntimeFeature, InlineArray, UnsafeAccessor, interpolated
  string handlers, and compiler-consumed attributes. USE FOR: reviewing or
  writing code in area-System.Runtime or area-System.Runtime.CompilerServices,
  API proposals touching core types or compiler contracts, triaging Array, Enum,
  Random, hash-code, and UnsafeAccessor issues
  in those areas, and checking test coverage. DO NOT USE FOR: numeric
  semantics of primitives (use numerics/floating-point), Span/Memory (use
  memory-and-buffers), Task/async (use tasks), interop marshalling
  (area-System.Runtime.InteropServices), or VM type loading internals.
---

# System.Runtime and CompilerServices

Load `numerics`/`floating-point` for primitive numeric behavior and `Math`/`MathF`, and
`memory-and-buffers` plus [`unsafe-code-guidelines.md`](/docs/coding-guidelines/unsafe-code-guidelines.md) for `Unsafe` usage.

## Scope

| Area | Code |
|---|---|
| `area-System.Runtime` | Core types in `src/libraries/System.Private.CoreLib/src/System/` (`Object`, `Array`, `Enum`, `Attribute`, `Environment`, `Activator`, etc.); runtime-specific partials in `src/coreclr/System.Private.CoreLib/` and `src/coreclr/nativeaot/System.Private.CoreLib/`; `System.Runtime.InteropServices.RuntimeInformation`; `src/libraries/System.Runtime.Serialization.Formatters/` |
| `area-System.Runtime.CompilerServices` | `src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/` (`Unsafe`, `RuntimeHelpers`, `RuntimeFeature`, `InlineArray*`, `UnsafeAccessor*`, `DefaultInterpolatedStringHandler`, compiler attributes) |

Reference assembly: `src/libraries/System.Runtime/ref/System.Runtime.cs`. Tests:
`src/libraries/System.Runtime/tests/System.Runtime.Tests/`,
`System.Runtime.Extensions.Tests/`, `System.Runtime.CompilerServices.Unsafe.Tests/`, and
`System.Runtime.InteropServices.RuntimeInformation.Tests/` under the same folder.

Design docs: [`features/InlineArrayAttribute.md`](/docs/design/features/InlineArrayAttribute.md),
[`features/unsafeaccessors.md`](/docs/design/features/unsafeaccessors.md),
[`workflow/trimming/feature-switches.md`](/docs/workflow/trimming/feature-switches.md),
[`project/breaking-change-process.md`](/docs/project/breaking-change-process.md).

## Contracts

- Audit shared code and runtime-specific partials on CoreCLR and NativeAOT. Do not infer
  behavioral parity from shared source; verify each implementation and identify documented gaps.
- Runtime names do not establish which execution mechanisms or fallbacks exist. Verify them in the
  relevant source and tests; do not infer divergence from file-path differences alone.
- `[Intrinsic]` methods may be replaced by the JIT or NativeAOT compiler. Where the managed
  body is a real implementation, it is the fallback and must have the same semantics. Some bodies are
  stubs for mandatory substitution (for example `Unsafe.AsPointer` throws; the runtime supplies the IL),
  so their behavior lives in the runtime, not the C# body. `RuntimeHelpers.IsKnownConstant` returns
  `false` in managed code; code guarded by it is an optimization only and both branches must be correct.
- Compiler-consumed types (`InlineArrayAttribute`, `InterpolatedStringHandlerAttribute`,
  `CollectionBuilderAttribute`, `ParamCollectionAttribute`, `RequiredMemberAttribute`,
  `IsExternalInit`, `ModuleInitializerAttribute`, async builders, etc.) are contracts with Roslyn and
  other compilers; coordinate shape or semantic changes with the consuming compiler's language design.
- `InlineArray`: applied to a struct with exactly one instance field; `Length` > 0; no explicit layout.
  Invalid layouts are rejected by type loading, typically with `TypeLoadException`. The default
  `ValueType.Equals` and `GetHashCode` implementations throw `NotSupportedException` for inline arrays.
- Default `ValueType.GetHashCode` must be consistent with `Equals`, but its algorithm (which fields
  contribute) is not a cross-runtime or cross-version contract; require `Equals` parity, not hash parity.
- `UnsafeAccessor` kinds: `Constructor`, `Method`, `StaticMethod`, `Field`, `StaticField`. Accessors are
  `extern static` and resolved against the exact owning type; the hierarchy is not walked. Generic
  accessors are supported when generic parameter positions and constraints match the target. An
  unmatched member throws `MissingMethodException` or `MissingFieldException` when called; an
  ambiguous match throws `AmbiguousMatchException`. Invalid signatures can fail for other reasons.
  Constraint mismatches have unspecified behavior in the design doc. Current CoreCLR tests expect
  `InvalidProgramException` for specific mismatches. Verify runtime behavior and preserve existing
  test conditions rather than prescribing one cross-runtime exception. The
  `notnull` constraint is compile-time nullable analysis, not a runtime-enforced generic constraint.
  `UnsafeAccessorTypeAttribute` can describe inaccessible reference types in signatures, but cannot
  describe value types or byref returns involving inaccessible types. This restriction is specific to
  that attribute; `UnsafeAccessor` can access members of value types using a suitably typed signature.
- `BinaryFormatter` in `NetCoreAppCurrent` is the removed implementation
  (`BinaryFormatter.Removed.cs`, throws `PlatformNotSupportedException`); the functioning
  implementation builds only for older TFMs of the out-of-band package. Do not add new
  `BinaryFormatter` functionality.
- `Array` supports multi-dimensional and non-zero-lower-bound arrays, but individual APIs can require
  rank one. `Array.Sort` and `Array.BinarySearch` support rank-one arrays, including non-zero lower
  bounds; generic array overloads take SZ arrays. Covariant stores (for example, storing an object
  into an `object[]` whose runtime type is `string[]`) can throw `ArrayTypeMismatchException`.
- Feature-switch properties may use `[FeatureSwitchDefinition]` and `AppContext`; missing switch
  values do not imply a feature's default is `false`. Check the property's default and whether its
  value is cached. Trimmed code paths must remain correct for both switch settings.

## Core type behavior anchors

Use these as starting evidence, not blanket reasons to close reports as by design. Check the exact
overload, target framework, runtime, configuration, source, and tests. Treat a mismatch as a possible
bug until the current contract establishes otherwise.

- `Random()` is unseeded and its algorithm may change between releases; the base type currently uses
  `XoshiroImpl`, while derived types use `CompatDerivedImpl`. `Random(seed)` uses `CompatSeedImpl` for
  the base type and `CompatDerivedImpl` for derived types. Do not infer cross-version sequence
  guarantees or assume derived sequences match the base implementation. The compat implementations
  exist to preserve existing seeded and derived sequences; a change that alters their output needs
  breaking-change review. `Random.Shared` is thread-safe;
  other instances are not guaranteed thread-safe.
- `HashCode` uses a randomized process seed, and string hash codes are randomized. Do not persist hash
  codes or require them to match across processes or runs. Randomization removes a reproducibility
  guarantee; it does not guarantee that hashes from two processes differ.
- `Array.Sort` and `Span.Sort` use an unstable introsort; equal elements need not retain their order.
  An observed stable order is not a guarantee, and the lack of a stability contract does not by itself
  make a stable implementation a breaking-contract violation.
  A null comparer uses the default comparer, and the comparer must define a consistent ordering.
  Comparer failures from `Sort` are generally wrapped in `InvalidOperationException`; an
  `IndexOutOfRangeException` from a bad comparer is reported as `ArgumentException`.
  `Array.BinarySearch` requires a sorted, rank-one array and the same ordering used to sort it;
  comparer failures are wrapped in `InvalidOperationException`. It returns the bitwise complement
  of the insertion point when absent and may return any matching index for duplicates.
- `Enum.Parse`/`TryParse` accept numeric strings and values not declared by the enum; use
  `Enum.IsDefined` to check for a declared value. Parsing permits surrounding whitespace, so a
  first-character check does not reject all numeric inputs. `Enum.IsDefined` also returns true for an
  explicitly declared composite flags value; it returns false for an unnamed combination. If an API
  accepts names only, reject numeric text explicitly rather than relying on `IsDefined` alone. Default
  parsing is case-sensitive. Flags parsing accepts comma-separated names; general (`G`) formatting
  can combine named flags with `", "` when the value can be represented by named constants, and
  otherwise formats the numeric value.
- `Guid` is a structured value, not a 128-bit integer. Its byte representation encodes three
  multi-byte fields (32, 16, and 16 bits), followed by eight single-byte fields. `Guid.ToByteArray()`
  and `new Guid(byte[])` encode and decode the multi-byte fields in little-endian order. Pass
  `bigEndian: true` to encode or decode those fields in big-endian (network) byte order. The order
  of the eight single-byte fields is unchanged.
  [RFC 9562, section 4](https://www.rfc-editor.org/rfc/rfc9562.html#section-4) uses network byte order
  by default but allows an application or protocol to specify another order.
  Match the byte order required by the format you are reading or writing.
  `Guid.NewGuid()` creates a version 4 UUID. `Guid.CreateVersion7` embeds a Unix-epoch millisecond
  timestamp in the most-significant bits and random data in the remaining fields; it does not promise
  strict monotonicity for calls in the same millisecond. `Guid.Parse` accepts D, N, B, P, and X forms;
  `ParseExact` accepts only the requested form.
- Culture-sensitive behavior depends on the specific API and overload. Numeric parsing/formatting
  that accepts an `IFormatProvider` uses that provider; a null/default provider generally means the
  current culture. UTF-8 overloads do not imply invariant culture. `Convert` hex APIs are not
  culture-sensitive.
- `Version` accepts 2–4 nonnegative components. Unspecified components are `-1`, so
  `new Version(1, 0) != new Version(1, 0, 0)`. Parsing a wrong component count throws
  `ArgumentException`; malformed numeric components throw `FormatException`.
- `Environment.ProcessorCount` is the runtime-reported processor count, not a promise about available
  thread-pool workers. `CurrentDirectory` is process state; `NewLine` is platform-specific.
  Environment-variable targets and availability are platform-dependent.
- `AppContext.TryGetSwitch` returns `false` when a switch has no configured value and sets its out
  value to `false`; feature code can still choose a different default. `SetSwitch` overrides the
  switch value in the process. Many feature properties cache their value when initialized.
- `string.Equals` and `==` use ordinal, case-sensitive equality. Overloads such as `CompareTo`,
  `Compare`, `StartsWith(string)`, and `EndsWith(string)` default to current-culture semantics;
  select an explicit `StringComparison` for stable behavior. `string.GetHashCode` is not a
  culture-sensitive comparison hash.
- `char` is one UTF-16 code unit, not necessarily a Unicode scalar value; use `Rune` for scalar-aware
  operations. `Char.IsDigit` recognizes Unicode decimal digits, while `Char.IsNumber` covers
  additional numeric categories. `Char.ToUpper`/`ToLower` use current culture by default; the
  invariant variants do not.
- Do not infer exception behavior from method names such as `TryParse`. For example,
  `Enum.TryParse` returns `false` for invalid text, but invalid enum type arguments still throw.
  Check argument validation and documented exception behavior for the exact overload.
- Out of scope: `DateTime`/`TimeZoneInfo` (`area-System.DateTime`), GC behavior (`area-GC-*`),
  globalization data and algorithms (`area-System.Globalization`), reflection (`area-System.Reflection`).

## CompilerServices contracts

- `RuntimeHelpers.GetHashCode` returns an identity hash and does not call an object's override.
  `RuntimeHelpers.IsReferenceOrContainsReferences<T>` supports `allows ref struct`; check
  `RuntimeFeature.ByRefLikeGenerics` before assuming that support on a target runtime.
- `Unsafe` operations do not provide general bounds, lifetime, or type-safety checks. Preserve the
  caller's safety invariants and follow `unsafe-code-guidelines.md`; do not treat `Unsafe.As` as a
  value conversion.
- Interpolated-string handlers are compiler protocols. Verify generated call order, argument evaluation,
  and short-circuiting against the consuming compiler's current contract; do not infer them from the
  handler API alone. `DefaultInterpolatedStringHandler` exposes `AppendLiteral`/`AppendFormatted` and
  uses its provider for formatted values; a null provider is not an invariant-culture guarantee.
- `CollectionBuilderAttribute` identifies a static builder method that accepts one
  `ReadOnlySpan<T>` and returns the collection. `ParamCollectionAttribute` marks a parameter for
  compiler-supported variable-argument binding; the attribute alone does not implement call-site
  behavior.
- `OverloadResolutionPriorityAttribute` affects compiler overload resolution (higher values have
  higher priority; the default is zero), not runtime dispatch. `ExtensionMarkerAttribute` identifies
  compiler extension-member metadata and should not be authored directly by application code.
- `allows ref struct` is a generic anti-constraint: it permits ref-like type arguments where the
  API's lifetime and escape rules allow them. Nullable-analysis attributes describe compiler
  contracts; they do not add runtime null checks.

## Review checklist

1. Check shared code and each relevant CoreCLR and NativeAOT partial; verify runtime support
   rather than assuming parity.
2. `[Intrinsic]` fallback body matches the JIT/AOT expansion semantics.
3. Public surface change has an approved API, matching `ref/System.Runtime.cs` entry, and XML docs.
4. Evaluate behavior changes against the current breaking-change process
   ([details](/docs/project/breaking-change-process.md)). It gathers feedback; it does not itself
   approve or reject a change.
5. Trimming/AOT safe: no new unannotated reflection; `[DynamicallyAccessedMembers]`,
   `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]` used where required.
6. Unsafe code meets `unsafe-code-guidelines.md`.
7. Edge types covered: arrays with non-zero lower bounds, covariant arrays, enums with every underlying
   type, nullable value types, generic types over reference and value types.

## Test coverage bar

- Tests in the matching `System.Runtime/tests/*` project, using `[Theory]` data for type variations.
  Core types: `System.Runtime.Tests/System/<Type>Tests.cs` (for example `ArrayTests.cs`,
  `EnumTests.cs`, `GuidTests.cs`, `HashCodeTests.cs`, `VersionTests.cs`); `Random`, `Environment`,
  and `Convert` live under `System.Runtime.Extensions.Tests/System/`. CompilerServices tests include
  `System.Runtime.Tests/System/Runtime/CompilerServices/` and the separate
  `System.Runtime.CompilerServices.Unsafe.Tests` project.
- Type-loader and runtime-resolved features need runtime tests as well as library tests:
  `src/tests/Loader/classloader/InlineArray/` (valid and invalid declarations) and
  `src/tests/baseservices/compilerservices/UnsafeAccessors/` (generic and inaccessible types,
  accessor kinds, missing and ambiguous targets). For generic accessors, cover generic-parameter
  position matching separately from arity and constraint cases. Exercise an inaccessible target type
  and both missing-target and ambiguous-target resolution, not only a successful accessor. Preserve
  existing `ConditionalFact`, `ActiveIssue`, and runtime guards for unsupported or runtime-specific
  cases; do not turn a documented gap into an unconditioned cross-runtime expectation.
- Compiler-consumed types: test the shape the compiler emits (for example call the builder or handler
  methods in the order the consuming compiler generates) and the misuse behavior the API defines.
- Run tests on each supported runtime; use existing `PlatformDetection` conditions for unsupported
  cases rather than broadly disabling tests, and track any `[ActiveIssue]` with an issue.
- Reflection-dependent tests are trimming-safe or marked appropriately for NativeAOT.
- For intrinsics with a real managed fallback (for example code guarded by `IsKnownConstant`), test
  with constant and non-constant inputs so both paths run. Mandatory-substitution stubs are exercised
  on every call and need no separate fallback test.

## API proposal bar

- Core types: consistent with existing members of the type and with the corresponding generic-math
  interfaces; considers all runtimes.
- CompilerServices: identifies the consuming compiler feature and its language-design status; defines
  behavior when the compiler pattern is misused.
- Avoids exposing runtime implementation details that NativeAOT cannot support.

## Triage notes

- Check the current behavior anchors above, then verify the exact contract before classifying a report.
- Behavior differing between CoreCLR and NativeAOT usually points to a runtime-specific partial
  or an intrinsic expansion.
- `TypeLoadException`/`MissingMethodException` with `InlineArray` or `UnsafeAccessor` can indicate
  invalid declarations; verify the declaration, target, and exact failure against the design rules.
- `BinaryFormatter` `PlatformNotSupportedException` on the current .NET target can be expected; refer
  to the BinaryFormatter migration guide.
