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
  Some `Unsafe` members do have real fallbacks: the inclusive address comparisons negate the
  opposite strict comparison. Do not classify every member of that type as a substitution stub.
- Compiler-consumed types (`InlineArrayAttribute`, `InterpolatedStringHandlerAttribute`,
  `CollectionBuilderAttribute`, `ParamCollectionAttribute`, `RequiredMemberAttribute`,
  `IsExternalInit`, `ModuleInitializerAttribute`, async builders, etc.) are contracts with Roslyn and
  other compilers; coordinate shape or semantic changes with the consuming compiler's language design.
  Binary compatibility does not establish source compatibility: a ref-kind or metadata change can
  break another language or an older compiler. Check actual supported consumers and source-build
  toolchains, reference and implementation metadata, and already-compiled callers. Reverting a
  shipped change can also break callers that adopted its newly permitted syntax.
- `InlineArray`: applied to a struct with exactly one instance field; `Length` > 0; no explicit layout.
  Invalid layouts are rejected by type loading, typically with `TypeLoadException`. The default
  `ValueType.Equals` and `GetHashCode` implementations throw `NotSupportedException` for inline arrays.
  The struct owns replicated storage (including GC tracking), not an array reference; copying it
  copies that storage. A span conversion is instead a view whose lifetime must follow the backing
  storage. Prefer compiler-supported conversions over hand-written `MemoryMarshal.CreateSpan`
  projections that can bypass escape analysis.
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
  describe value types or byref returns involving inaccessible types. Arrays are reference types
  even when their elements are value types. This restriction is specific to
  that attribute; `UnsafeAccessor` can access members of value types using a suitably typed signature.
  Substituted byref reference arguments are not ordinary alias-preserving forwarding: the VM checks
  into a typed local and copies back on normal return unless the parameter is `in`. A one-time cast
  followed by forwarding the original `ref object` would allow later alias writes to violate type
  safety. Check each runtime's generated stub, including array and interface replacements.
- `BinaryFormatter` in `NetCoreAppCurrent` is the removed implementation
  (`BinaryFormatter.Removed.cs`, throws `PlatformNotSupportedException`); the functioning
  implementation builds only for older TFMs of the out-of-band package. Do not add new
  `BinaryFormatter` functionality. Removal does not erase private-field schemas observed by other
  serializers; see [serialization boundaries](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#serialization-boundaries-and-exception-diagnostics).
- `Array` supports multi-dimensional and non-zero-lower-bound arrays, but individual APIs can require
  rank one. `Array.Sort` and `Array.BinarySearch` support rank-one arrays, including non-zero lower
  bounds; generic array overloads take SZ arrays. Covariant stores (for example, storing an object
  into an `object[]` whose runtime type is `string[]`) can throw `ArrayTypeMismatchException`.
  Long-shaped APIs do not promise arbitrary 64-bit counts; `MaxLength` is an SZ-array element
  ceiling, not a byte limit or allocation guarantee. Array sorting's validated internal byref span
  can permute covariant arrays that public `array.AsSpan()` rejects; do not replace one with the
  other. See [array boundaries](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#array-shape-and-covariant-sorting).
  Native-count multidimensional regression tests must cross `int.MaxValue` flattened elements;
  exceeding that many bytes alone does not exercise the count boundary.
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
  other instances are not guaranteed thread-safe. Reproducibility holds the ordered methods and
  arguments constant as well as the seed/type; changing bounds or overloads can consume different
  state. Preserve explicit derived-override dispatch, not just output equality.
  `NextInteger<T>()` includes `T.MaxValue`; its explicit-bound overloads keep exclusive maxima.
- `Nullable.GetValueRefOrDefaultRef` aliases the input's stored value field even when `HasValue` is
  false; it is not `Value` or a fresh default. See
  [nullable storage](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#nullable-storage-and-presence).
- `HashCode` uses a randomized process seed, and string hash codes are randomized. Do not persist hash
  codes or require them to match across processes or runs. Randomization removes a reproducibility
  guarantee; it does not guarantee that hashes from two processes differ. There is no process-wide
  opt-out of randomized string hashing; non-randomized hashing is a per-collection comparer decision.
  Finalize a mutable builder with `ToHashCode`, not its intentionally throwing `GetHashCode`/`Equals`,
  including through boxing. `Add(value)`/`Combine` combine component hashes, not collection contents.
  See [hash construction](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#hash-construction-and-equality)
  for comparer/null handling and finalization boundaries.
- `Array.Sort` and `Span.Sort` use an unstable introsort; equal elements need not retain their order.
  An observed stable order is not a guarantee, and the lack of a stability contract does not by itself
  make a stable implementation a breaking-contract violation.
  A null comparer uses the default comparer, and the comparer must define a consistent ordering.
  Detecting an inconsistent comparer is best effort: bounds guards keep a bad comparer from
  corrupting memory, but it need not throw or produce a sorted result.
  Comparer failures from `Sort` are generally wrapped in `InvalidOperationException`; an
  `IndexOutOfRangeException` from a bad comparer is reported as `ArgumentException`.
  `Array.BinarySearch` requires a sorted, rank-one array and the same ordering used to sort it;
  comparer failures are wrapped in `InvalidOperationException`. It returns the bitwise complement
  of the insertion point when absent and may return any matching index for duplicates.
  The default floating-point comparer sorts NaNs before numbers; ordered hardware comparisons
  alone cannot implement it. In paired sort, every key move must move its item as well. Exercise
  the concrete struct comparer overload separately from the `IComparer<T>` overload and cross the
  insertion-sort threshold: include lengths 16 and 17 in [the span sort tests](/src/libraries/System.Memory/tests/Span/Sort.cs).
- `Enum.Parse`/`TryParse` accept numeric strings and values not declared by the enum; use
  `Enum.IsDefined` to check for a declared value. Parsing permits surrounding whitespace, so a
  first-character check does not reject all numeric inputs. `Enum.IsDefined` also returns true for an
  explicitly declared composite flags value; it returns false for an unnamed combination. If an API
  accepts names only, reject numeric text explicitly rather than relying on `IsDefined` alone. Default
  parsing is case-sensitive. Flags parsing accepts comma-separated names; general (`G`) formatting
  can combine named flags with `", "` when the value can be represented by named constants, and
  otherwise formats the numeric value.
  Metadata values use unsigned-bit storage ordering even for signed-underlying enums; names and
  flags decomposition depend on it. Do not substitute signed numeric sorting. Test zero, negative
  named flags, and overlapping negative flags, not only positive values.
  `GetNames`/`GetValues` lengths count declared names, including aliases; they are not a distinct-value
  count or a dense-index bound. Size enum-indexed storage from the values actually used.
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
  `ParseExact` accepts only the requested layout, not strictly hex digits: `D`, `B`, and `P` keep a
  compatibility path accepting `+`, `0x`, or `0X` prefixes inside each component's fixed width, and
  `X` is looser. Only `N` is strict hex. A successful parse is not syntax validation; do not remove
  that path as an optimization.
  `Version` and `Variant` expose raw nibbles, not whole-value validation. Serialized order, Guid
  comparison, and database UUID ordering need not match; v7 alone proves no SQL locality guarantee.
- Culture-sensitive behavior depends on the specific API and overload. Numeric parsing/formatting
  that accepts an `IFormatProvider` uses that provider; a null/default provider generally means the
  current culture. UTF-8 overloads do not imply invariant culture. `Convert` hex APIs are not
  culture-sensitive.
- `Version` accepts 2–4 nonnegative components. Unspecified components are `-1`, so
  `new Version(1, 0) != new Version(1, 0, 0)`. Parsing a wrong component count throws
  `ArgumentException`; a negative component throws `ArgumentOutOfRangeException`, `Int32` overflow
  throws `OverflowException`, and other malformed components throw `FormatException`. Comparison
  operators order `null` before any instance and do not throw.
- `ArgumentOutOfRangeException.ThrowIfZero`/`ThrowIfNegative`/`ThrowIfNegativeOrZero` use
  `T.IsZero`/`T.IsNegative`: `-0.0` is zero and negative, and NaN's result follows its sign bit. The
  relational helpers use `CompareTo`, which orders NaN below every number. `ThrowIf*` helpers return
  `void` and take no custom message; a second string argument binds to the
  `CallerArgumentExpression` parameter name, not a message.
- `Environment.ProcessorCount` is the runtime-reported processor count, not a promise about available
  thread-pool workers. `CurrentDirectory` is process state; `NewLine` is platform-specific.
  Environment-variable targets and availability are platform-dependent: `User`/`Machine` targets use
  the registry on Windows and behave as an empty store elsewhere. `UserInteractive` reports a visible
  Windows window station and is always true on Unix; it is not a TTY, CI, or redirection test.
  `ProcessPath` is the cached path of the executable that started the process (`dotnet` for
  `dotnet app.dll`) or `null` when unavailable; use `AppContext.BaseDirectory` for the app directory.
  `CpuUsage` reports cumulative current-process user/kernel durations, not utilization percentage
  or elapsed wall time; preserve native unit conversion and platform/failure behavior.
- `RuntimeInformation.RuntimeIdentifier` is opaque host-supplied data, not a live OS version, SDK
  identifier, compatibility graph, or feature test. Standard portable builds can report
  `linux-x64`/`win-x64` across distro/OS versions. Check custom-host inputs and first-access caching;
  see [runtime identity](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#runtime-identity-and-numeric-versions).
  `ProcessArchitecture`, best-effort `OSArchitecture`, and physical-host ISA under arbitrary
  emulation are different questions; host-conditional tests do not establish a translation matrix.
- `AppContext.TryGetSwitch` returns `false` when a switch has no configured value and sets its out
  value to `false`; feature code can still choose a different default. `SetSwitch` overrides the
  switch value in the process. Many feature properties cache their value when initialized.
- `string.Equals` and `==` use ordinal, case-sensitive equality. Overloads such as `CompareTo`,
  `Compare`, `IndexOf(string)`, `LastIndexOf(string)`, `StartsWith(string)`, and `EndsWith(string)`
  default to current-culture semantics, while `Contains(string)`, `Replace(string, string)`, and every
  `char` overload default to ordinal. New `char`/`Rune` overloads follow the ordinal family and can
  rebind recompiled callers that previously converted to `string`;
  select an explicit `StringComparison` for stable behavior. `string.GetHashCode` is not a
  culture-sensitive comparison hash.
  In a two-pass `Join` over mutable array inputs, validate reread values and separators against
  remaining capacity, including fast paths, and handle underfill. Memory safety does not require
  promising atomic input snapshots; see [text boundaries](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#text-scalars-and-matched-lengths).
- `char` is one UTF-16 code unit, not necessarily a Unicode scalar value; use `Rune` for scalar-aware
  operations. `Rune` implements the parsing interfaces explicitly for generic contexts and is not a
  numeric type; do arithmetic on `Value` and construct a new `Rune`, which validates the scalar. `Char.IsDigit` recognizes Unicode decimal digits, while `Char.IsNumber` covers
  additional numeric categories. `Char.ToUpper`/`ToLower` use current culture by default; the
  invariant variants do not.
  String Rune overloads still use UTF-16 indices/counts, and default Rune prefix/suffix comparisons
  are ordinal. Linguistic matches can consume a different source length from the pattern, including
  zero; use returned `matchLength` when slicing and prevent zero-progress loops. See
  [text boundaries](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#text-scalars-and-matched-lengths).
- `Delegate.EnumerateInvocationList<TDelegate>` has a typed struct, pattern-only enumerator, not LINQ
  enumeration interfaces. Do not expose a span over presumed multicast storage or mistake an ordinary
  array target for that storage; see [delegate enumeration](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#delegate-enumeration).
- Do not infer exception behavior from method names such as `TryParse`. For example,
  `Enum.TryParse` returns `false` for invalid text, but invalid enum type arguments still throw.
  Check argument validation and documented exception behavior for the exact overload.
- Out of scope: `DateTime`/`TimeZoneInfo` (`area-System.DateTime`), GC behavior (`area-GC-*`),
  globalization data and algorithms (`area-System.Globalization`), reflection (`area-System.Reflection`).

## CompilerServices contracts

- `RuntimeFeature` has two distinct uses: recognized constant fields in target reference metadata
  advertise compiler/runtime features, while capability properties describe the executing runtime.
  `IsDynamicCodeSupported` does not imply `IsDynamicCodeCompiled`; interpretation can support dynamic
  code without compiling it. A package-local marker or a compiler attribute does not implement a
  runtime feature. Use the exact target's reference surface and runtime implementation.
- `RuntimeHelpers.GetHashCode` returns an identity hash and does not call an object's override.
  `RuntimeHelpers.IsReferenceOrContainsReferences<T>` supports `allows ref struct`; check
  `RuntimeFeature.ByRefLikeGenerics` before assuming that support on a target runtime.
  `RuntimeHelpers.SizeOf(RuntimeTypeHandle)` returns IL `sizeof` for the runtime type (pointer size
  for reference types). `Box(ref byte, RuntimeTypeHandle)` mirrors IL `box` over caller-supplied
  bytes without length validation: a reference type returns the reference stored there, and a byref-like
  type throws `NotSupportedException`. Use `Unsafe.SizeOf<T>`/ordinary boxing when `T` is static.
- `Unsafe` operations do not provide general bounds, lifetime, or type-safety checks. Preserve the
  caller's safety invariants and follow `unsafe-code-guidelines.md`; do not treat `Unsafe.As` as a
  value conversion. `Unsafe.BitCast` is a by-value reinterpretation with equal-size/value-type
  checks; current code permits nullable value types, unlike older releases. Check the target
  implementation rather than inferring the accepted types from removed generic constraints.
- `Unsafe.SkipInit` bypasses definite-assignment requirements; `SkipLocalsInitAttribute` asks the
  compiler to omit the method-header locals-init flag. Neither promises that generated code performs
  no initialization, nor permits reading unwritten data. A type/module annotation affects nested
  methods; it is not an inherited runtime switch or a per-member on/off setting.
- Interpolated-string handlers are compiler protocols. Verify generated call order, argument evaluation,
  and short-circuiting against the consuming compiler's current contract; do not infer them from the
  handler API alone. `DefaultInterpolatedStringHandler` exposes `AppendLiteral`/`AppendFormatted` and
  uses its provider for formatted values; a null provider is not an invariant-culture guarantee.
  Its `Text` is a borrowed span, not a snapshot. Consume it before further appends (which can grow
  and return pooled storage) or terminal cleanup. Do not use a handler copy or a borrowed span
  after calling `Clear` or `ToStringAndClear` on the handler.
- `CollectionBuilderAttribute` identifies a static builder method that accepts one
  `ReadOnlySpan<T>` and returns the collection. `ParamCollectionAttribute` marks a parameter for
  compiler-supported variable-argument binding; the attribute alone does not implement call-site
  behavior.
- `OverloadResolutionPriorityAttribute` affects compiler overload resolution (higher values have
  higher priority; the default is zero), not runtime dispatch. `ExtensionMarkerAttribute` identifies
  compiler extension-member metadata and should not be authored directly by application code.
- `allows ref struct` is a generic anti-constraint: it permits ref-like type arguments where the
  API's lifetime and escape rules allow them. Adding it to a shipped API is a one-way door:
  removing it later breaks callers that adopted ref-like arguments. A ref struct must implement every
  interface member, so adding a default interface member to an interface ref structs implement is
  source breaking. Nullable-analysis attributes describe compiler
  contracts; they do not add runtime null checks.
- `ConditionalWeakTable` uses object identity for keys and dependent lifetimes: a value referring
  back to its key does not by itself keep that key alive through the table. `GetOrAdd` and `GetValue`
  factories execute outside the table lock and can run multiple times for the same key in a race;
  thread safety does not promise exactly-once factory side effects. Preserve the in-lock lookup
  before insertion and return the winning stored value.
  Distinguish that graph from a live key whose value refers back to the table/handle owner:
  dropping the table variable need not release that cycle through finalization. A proposed fix must
  preserve both graph cases, not replace dependent tracking with a weak key and a strongly held value.
- `DependentHandle` owns a handle that must be disposed without concurrent access or independently
  disposing value copies. `IsAllocated` does not mean the target is live; clearing `Target` to null
  does not free the handle, and assigning a new non-null target is forbidden. `TargetAndDependent`
  is an atomic pair with respect to target clearing; separate reads plus `GC.KeepAlive` do not
  preserve that concurrency guarantee.
- Aligned `RuntimeHelpers.AllocateTypeAssociatedMemory` validates a positive power-of-two alignment
  and returns zeroed memory honoring it. Do not invent a natural-alignment cap from one allocator's
  implementation; preserve the cross-runtime tests covering alignments from 1 through 262144 bytes.
- Module initialization is not an assembly-discovery callback. On CoreCLR, loading an assembly or
  enumerating its types need not execute its module initializer; NativeAOT executes module
  constructors eagerly. Check the deployment mode before prescribing registration or ordering.
  See [compiler-boundary maintenance](/docs/design/libraries/maintainers/runtime-and-compiler-services.md#initialization-and-dependent-lifetimes).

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
  For array covariance, assert the actual runtime array type: casting elements before `ToArray()`
  can silently turn the intended covariant test into an ordinary `object[]` test.
- Type-loader and runtime-resolved features need runtime tests as well as library tests:
  `src/tests/Loader/classloader/InlineArray/` (valid and invalid declarations) and
  `src/tests/baseservices/compilerservices/UnsafeAccessors/` (generic and inaccessible types,
  accessor kinds, missing and ambiguous targets). For generic accessors, cover generic-parameter
  position matching separately from arity and constraint cases. Exercise an inaccessible target type
  and both missing-target and ambiguous-target resolution, not only a successful accessor. Preserve
  existing `ConditionalFact`, `ActiveIssue`, and runtime guards for unsupported or runtime-specific
  cases; do not turn a documented gap into an unconditioned cross-runtime expectation.
  For byref struct receivers, test a target that actually consumes its generic context
  (such as `typeof(T)`), not just an empty method. The member's owning-type token must describe
  `T`, not receiver type `T&`; stripping the byref must not strip generic instantiations.
- Compiler-consumed types: test the shape the compiler emits (for example call the builder or handler
  methods in the order the consuming compiler generates) and the misuse behavior the API defines.
  For signature changes, compile existing source with the affected languages and supported older
  toolchains; running old binaries and compiling with only the newest C# compiler are not substitutes.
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
- Checks source rebinding of existing calls: a new overload beside `params T[]` or `object` can change
  what `M(null)`, a new struct argument, or a recompiled `char`-to-`string` call binds to. Avoid
  pairing a generic `params T[]` overload with `IEnumerable<T>`.

## Triage notes

- Check the current behavior anchors above, then verify the exact contract before classifying a report.
- Behavior differing between CoreCLR and NativeAOT usually points to a runtime-specific partial
  or an intrinsic expansion.
- `TypeLoadException`/`MissingMethodException` with `InlineArray` or `UnsafeAccessor` can indicate
  invalid declarations; verify the declaration, target, and exact failure against the design rules.
- `BinaryFormatter` `PlatformNotSupportedException` on the current .NET target can be expected; refer
  to the BinaryFormatter migration guide.
