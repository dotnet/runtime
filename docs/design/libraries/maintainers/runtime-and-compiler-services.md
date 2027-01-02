# Maintaining core runtime libraries and compiler services

The `System.Runtime` area covers foundational APIs such as `Array` and `RuntimeInformation`.
`System.Runtime.CompilerServices` includes low-level helpers such as `Unsafe` and attributes
that compilers and runtimes interpret. A single feature can span both layers: `Array.Copy`
uses shared library code and relies on the runtime for information about the array's type
and layout.

Maintainers protect both caller-visible behavior and the agreements between compilers,
libraries, and runtimes. Trace each public declaration to the implementation used by the
affected configuration; not every API in `System` is owned by this area. Use the
[owner list](../../../area-owners.md#areas) to check scope.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Foundations and compiler-service families](#foundations-and-compiler-service-families)
- [Identify who owns the behavior](#identify-who-owns-the-behavior)
- [Preserve foundational behavior](#preserve-foundational-behavior)
- [Review compiler and runtime contracts together](#review-compiler-and-runtime-contracts-together)
- [Change compiler-facing metadata](#change-compiler-facing-metadata)
- [Move a runtime-recognized type](#move-a-runtime-recognized-type)
- [Initialization and dependent lifetimes](#initialization-and-dependent-lifetimes)
- [Test at the boundary that changed](#test-at-the-boundary-that-changed)
- [Walk through an array copy that can fail partway](#walk-through-an-array-copy-that-can-fail-partway)

## Terms and definitions

| Term | Meaning |
|---|---|
| Array covariance | An array of one reference type can be treated as an array of a compatible base type. An `object[]` variable can refer to a `string[]`; the actual array still accepts only strings and `null`. |
| Binding | Resolving a reference to the type or member it denotes. |
| Lowering | A compiler transformation that expresses an operation in a simpler or more concrete form. A language compiler and a just-in-time compiler can lower different representations. |
| Metadata | Structured information in an assembly, such as type and member definitions. |
| Process architecture | The architecture the application runs as. It can differ from the operating system's architecture, such as a 32-bit x86 process on a 64-bit x64 operating system. |
| Trimming | Removing code that appears unused when publishing an application. |
| Virtual machine (VM) | The runtime component that loads types and provides services for executing .NET code. |

See the [shared library terms](README.md#terms-and-definitions) for facades and type forwards,
and the [SIMD guide](simd-and-intrinsics.md#terms-and-definitions) for intrinsics, just-in-time
(JIT) compilation, and ahead-of-time (AOT) compilation.

## Foundations and compiler-service families

These areas provide broadly reusable building blocks and the contracts connecting
languages, libraries, and runtimes. Their namespace is not an ownership map: check
the public declaration and area list before changing a type.

| Family | Role and relationships |
|---|---|
| Fundamental values and objects | `Object`, `String`, primitive value types, `Enum`, and `Nullable<T>` provide the common type-system and value contracts that other libraries consume. Their implementation may cooperate with the runtime; representation alone is not the public contract. Numeric types and generic math are covered in the [numerics guide](numerics-and-tensors.md). |
| Arrays and basic operations | `Array` describes array shape, copying, and creation, while `T[]` is the language's single-dimensional, zero-based array form. Copy semantics interact with element types, covariance, and memory safety. Spans provide views over array storage without replacing arrays; see [buffers and memory](buffers-and-memory.md). |
| Environment and runtime information | APIs such as `Environment`, `AppContext`, and `RuntimeInformation` expose process, application, or platform information for different purposes. Do not equate process architecture, OS architecture, runtime identity, and a deployment identifier. |
| Compiler-recognized metadata | Attributes can tell a compiler or runtime how to interpret a declaration. For example, `InlineArrayAttribute` participates in a layout contract; changing an attribute or its interpretation can affect already-compiled code and tools, not just library callers. |
| Low-level helpers | `Unsafe` provides operations such as reference reinterpretation and arithmetic; it does not prove that the caller's access is valid. `RuntimeHelpers` exposes operations that can require runtime support. Determine which guarantees the caller must establish and which runtime implements the operation. |
| Async compiler support | Awaiters, async method builders, and state-machine interfaces connect language-generated code to task completion. They are compiler-facing contracts as well as library APIs; the [tasks guide](tasks-and-async.md#completion-and-async-type-relationships) follows the relationship. |

Favor stable, broadly useful contracts over exposing a current runtime mechanism. When
adding or changing a compiler-facing API, coordinate the compiler, runtime, and library
owners; check old compiled callers and supported deployment modes. Consult
[release and versioning guidance](README.md#understand-releases-and-versioning) before
assuming a reference declaration is available on an older target.

## Identify who owns the behavior

The [`System.Runtime` reference source](/src/libraries/System.Runtime/ref/System.Runtime.cs)
contains the public declarations. At runtime, the
[`System.Runtime` implementation assembly](/src/libraries/System.Runtime/src/System.Runtime.csproj)
is a partial facade that forwards types to their implementations in CoreLib or `System.Private.Uri`.
Those private assemblies are implementation details, not the public contract. Check
[shared CoreLib project items](/src/libraries/System.Private.CoreLib/src/System.Private.CoreLib.Shared.projitems)
and runtime projects for the source a configuration builds.

- **Shared code with runtime calls:** [`Array`](/src/libraries/System.Private.CoreLib/src/System/Array.cs)
  implements copy logic but relies on runtime type and layout information. Compare
  [`Array.CoreCLR.cs`](/src/coreclr/System.Private.CoreLib/src/System/Array.CoreCLR.cs) and
  [`Array.NativeAot.cs`](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Array.NativeAot.cs).
  Distinguish exact types, covariance, and element-by-element conversions.
- **Platform-specific code:** [`RuntimeInformation`](/src/libraries/System.Private.CoreLib/src/System/Runtime/InteropServices/RuntimeInformation.cs)
  has Windows, Unix, browser, and WebAssembly System Interface (WASI) support. Test the
  affected OS and process architecture. Treat `RuntimeIdentifier` from `AppContext` as
  an opaque identifier, not an OS version.
- **Compatibility components:** `System.Runtime.Serialization.Formatters` has its
  [own project](/src/libraries/System.Runtime.Serialization.Formatters/src/System.Runtime.Serialization.Formatters.csproj).
  Check whether the API is present but throws, and whether the caller uses the assembly
  shipped with .NET or the unsupported compatibility package. Follow the
  [BinaryFormatter migration guidance](https://learn.microsoft.com/dotnet/standard/serialization/binaryformatter-migration-guide/).

## Preserve foundational behavior

These are investigation boundaries, not reasons to classify a report as by design without checking
the exact overload, affected release, public contract, implementation, and tests.

### Array shape and covariant sorting

`LongLength` and long-argument overloads do not establish support for arbitrary 64-bit element
counts. The long `Copy` and `CreateInstance` overloads in
[`Array.cs`](/src/libraries/System.Private.CoreLib/src/System/Array.cs) reject arguments that
cannot round-trip through `int`. `MaxLength` is an SZ-array element-count ceiling, not a byte
limit, an exact multidimensional total-length bound, or a promise that an allocation will succeed.
The [array tests](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/ArrayTests.cs)
exercise invalid long lengths without attempting enormous allocations.

For native-count multidimensional copy/clear regressions, cross `int.MaxValue` flattened
**elements**, not merely bytes. The byte-array case `new byte[2, (int.MaxValue / 2) + 2]`
preserves that boundary with about 2 GiB of storage. Keep the existing OuterLoop,
isolated-process, memory-headroom, and explicit OOM/SIGKILL handling in the array tests.
Skipping an allocation is not evidence that the native-count path ran.

Preserve the distinction between an array operation and a public writable span. An actual
`string[]` viewed as `object[]` cannot become a public `Span<object>`, which could store a
non-string. Internally, array sorting can safely permute existing elements using a byref span
after validation. Replacing that path with `array.AsSpan().Sort()` changes covariance behavior.
This exception is not permission to expose the span or store arbitrary new values.
Check the runtime array type in a regression test: casting each element to `object` before
`ToArray()` creates an actual `object[]`, not a covariant array. Compare
[span construction tests](/src/libraries/System.Memory/tests/Span/CtorArray.cs) with the actual
inputs in [sort tests](/src/libraries/System.Memory/tests/Span/Sort.cs), not just their names.

For multidimensional arrays, `Array.Copy` indexes flattened row-major storage and subtracts only
`GetLowerBound(0)` from the supplied index; it does not translate per-dimension coordinates.
Its argument-exception types are compatibility behavior. A flattened-index accessor API was
declined; do not add one as an incidental helper.

When an array `Type` is already available, prefer `Array.CreateInstanceFromArrayType` over
extracting the element type and reconstructing the allocation with `CreateInstance` or
`MakeArrayType`. Pass the array type, not the element type, with a dimension count matching its
rank. A rank-one variable-bound array type with zero lower bounds can be normalized to an SZ array,
and NativeAOT rejects nonzero lower bounds. See `CreateInstanceFromTemplate_Rank1` in
[`ArrayTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/ArrayTests.cs)
for the zero-bound and platform-gated nonzero-bound cases.

### Enum storage and flags

[`Enum.cs`](/src/libraries/System.Private.CoreLib/src/System/Enum.cs) separates signed numeric
interpretation from unsigned storage order. Metadata values are sorted by their unsigned bit
representation, including signed-underlying enums. Name lookup and flags decomposition share
that storage; changing it to signed numeric order can change formatting or produce numeric
fallback. Exercise generic and nongeneric names/values APIs, zero, negative named flags, and
overlapping negative flags in
[`EnumTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/EnumTests.cs).
Positive-only cases do not establish the ordering invariant.

Keep implementation sharing at the underlying/storage-type boundary rather than carrying each
`TEnum` instantiation through every helper. Review native-code/static-state growth and startup
cost as well as boxing and steady-state throughput.

### Random call sequences

Seeded reproducibility depends on the seed, implementation/type, ordered API calls, and arguments.
Changing bounds, replacing `Next` with `NextInt64`, or inserting a call need not consume the same
state or preserve later outputs. The legacy large-range `Next(min, max)` already takes an extra
sample. Preserve the seeded compatibility path and derived-class virtual-call behavior when
refactoring; do not turn their existing compatibility tests into an unconditional public
cross-version promise.

Inspect [`Random.CompatImpl.cs`](/src/libraries/System.Private.CoreLib/src/System/Random.CompatImpl.cs)
and the fixed-sequence, seeded-derived/base, and explicit override-dispatch cases in the
[`Random` tests](/src/libraries/System.Runtime/tests/System.Runtime.Extensions.Tests/System/Random.cs).
A subclass producing the same values without overriding generation does not establish that the
right virtual methods were called. Dispatch differs by overload; not every API calls `Sample`.

`Random.NextInteger<T>()` can return `T.MaxValue`, unlike `Next()` and `NextInt64()`; its
explicit-bound overloads keep exclusive upper bounds, and zero or equal bounds return that bound.
The generic methods are nonvirtual but generate through existing virtual members such as
`NextBytes`, so preserve derived overrides. Switching between generic and nongeneric overloads is
not a sequence-preserving substitution.

### Nullable storage and presence

`Nullable.GetValueRefOrDefaultRef` takes and returns `ref readonly` aliases to the input's embedded
value field, including when `HasValue` is false. A temporary or defensive copy changes the observed
storage. Do not replace it with `Value`, synthesize a fresh `default(T)`, or assume absence
guarantees zero bits in that field; an unsafe write to the field does not set `HasValue`. See
[`Nullable.cs`](/src/libraries/System.Private.CoreLib/src/System/Nullable.cs) and
[`NullableTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/NullableTests.cs).

### Hash construction and equality

Use static `HashCode.Combine` for a fixed set of up to eight fields, or one mutable local with
`Add` and `ToHashCode` for longer or conditional inputs. `HashCode.GetHashCode` and `Equals`
are intentionally obsolete-with-error and throwing, including through boxing; they do not
retrieve or compare the accumulated result.

`Add(value)` and `Combine` combine component hash codes, not object representations or collection
elements. An array argument does not imply structural hashing. Match the component comparer to
the owning type's equality semantics. Check null/default/custom-comparer paths separately:
`Add(value, comparer)` maps a null value to zero before invoking the comparer. Unequal values
can collide, including null and values whose component hash is zero.

Built-in culture and ordinal `StringComparer` instances throw `ArgumentNullException` from
`GetHashCode(null)` even though `Equals(null, null)` succeeds; this is compatibility behavior.
There is no process-wide switch to disable randomized string hashing. Non-randomized hashing is a
per-collection decision, such as `Dictionary<string, TValue>`'s collision-triggered comparer
fallback. Serializable CoreLib comparers call `SerializationInfo.SetType` to redirect to stable
payload types (for example `NonRandomizedStringEqualityComparer` serializes as
`GenericEqualityComparer<string>`); those redirects are payload schema, not dead code.

The process-local seed and noncryptographic algorithm are not a persistent digest, a supported
caller-controlled seed, or a universal HashDoS guarantee. Historical fluent builders and claims
that `ToHashCode` resets state are not the current API. Its current implementation does not
mutate state, but its source explicitly withholds a repeated-finalization contract.
When changing [`HashCode.cs`](/src/libraries/System.Private.CoreLib/src/System/HashCode.cs),
inspect all eight static/streaming equivalence tests in
[`HashCodeTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/HashCodeTests.cs),
including the four-value initialization boundary. Conditional fixed vectors are not ordinary
executed coverage, and current algorithm equivalence is not a cross-version output guarantee.

### Guid fields, generation, and ordering

Keep serialization, generation, and comparison contracts separate. `Guid` has three multi-byte
fields of 32, 16, and 16 bits followed by eight single-byte fields. Parameterless byte APIs
serialize those multi-byte fields in little-endian order; `bigEndian: true` uses network byte
order for those fields without reversing the last eight bytes. A raw memory view is not a
portable substitute. Test non-symmetric bytes in both directions and follow the protocol's
chosen encoding; [RFC 9562, section 4](https://www.rfc-editor.org/rfc/rfc9562.html#section-4)
permits application/protocol-specific alternatives to its default.

`Version` and `Variant` expose raw nibbles, not validation of the whole UUID; `Variant` retains
its don't-care bits. `CreateVersion7(DateTimeOffset)` rejects pre-Unix-epoch timestamps and embeds
millisecond timestamp bits, but has no same-millisecond counter or cross-call clock-rollback
state. Do not promise strictly increasing values. `NewGuid()` remains the v4 generation API.
Guid value ordering, serialized-byte ordering, and a database's comparison/index policy need not
match; selecting v7 alone does not establish SQL index locality.
See [`Guid.cs`](/src/libraries/System.Private.CoreLib/src/System/Guid.cs) and the generation,
raw-nibble, and exact-byte cases in
[`GuidTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/GuidTests.cs).

### Text scalars and matched lengths

`Rune` represents one valid Unicode scalar, not a UTF-16 code unit, grapheme cluster, or glyph.
Construction rejects surrogate code points and out-of-range values. Incremental decoding
instead reports `OperationStatus` and consumed counts; replacement-character enumeration is
another policy. Do not interchange those failure/recovery contracts.

String Rune overloads still use UTF-16 indices/counts. Search the requested haystack slice,
then translate a successful slice-relative index back to the original string; do not slice
the encoded Rune using a string index. Default Rune prefix/suffix comparisons are ordinal,
unlike default string-argument overloads. Cover supplementary-plane values, nonzero start/count,
overflow-sized arguments, and conditioned culture cases in
[`StringTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/StringTests.cs)
and [`RuneTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Text/RuneTests.cs).

For linguistic prefix/suffix matching, the matched source length can differ from the pattern's
length, and an ignorable pattern can match while consuming zero characters. Use the `matchLength`
returned by the corresponding
[`CompareInfo` overload](/src/libraries/System.Private.CoreLib/src/System/Globalization/CompareInfo.cs)
when slicing, and explicitly handle zero progress in repeated-removal loops.
Invariant culture is still linguistic, not ordinal. Preserve backend/platform conditions from
the [prefix tests](/src/libraries/System.Runtime/tests/System.Globalization.Tests/CompareInfo/CompareInfoTests.IsPrefix.cs);
route collation changes to Globalization rather than inventing uniform backend behavior.

Two-pass sizing does not authorize later unchecked writes if a caller can mutate an input array
between passes. In
[`String.Join`'s `JoinCore`](/src/libraries/System.Private.CoreLib/src/System/String.Manipulation.cs),
validate each reread value **and separator** against remaining destination capacity, including
the single-character separator fast path. Detect underfill too; the current implementation
retries with a defensive array copy when the first pass no longer describes the input.
This preserves memory safety, not an atomic-snapshot guarantee under concurrent mutation.
The `Join_StringArray_ConcurrencySafe` theory in
[`StringTests.cs`](/src/libraries/Common/tests/Tests/System/StringTests.cs) covers one- and
multi-character separators and mutation at different indices, with conditioned execution and
mutator cleanup.

`StringBuilder.MoveChunks(source)` transfers existing chunks to a new builder without copying
characters. The source's `Length` and `Capacity` become zero; it keeps `MaxCapacity` and remains
usable. Do not substitute `Clear` or treat the source as disposed. Test multi-chunk storage
identity and later reuse of the source, not only equal text; see
[`StringBuilder.cs`](/src/libraries/System.Private.CoreLib/src/System/Text/StringBuilder.cs).
The builder indexer walks chunks and is slow on large builders; use `GetChunks()` or `ToString()`
for sequential access.

### Runtime identity and numeric versions

Treat `RuntimeInformation.RuntimeIdentifier` as opaque host-supplied data, not a live OS inventory,
SDK identifier, compatibility graph, or feature test. The standard host now defaults to its build
platform; a portable build can return `linux-x64` on Ubuntu or `win-x64` on Windows 11.
The managed property caches `AppContext`'s `RUNTIME_IDENTIFIER`, falling back to `"unknown"` for
missing/non-string data. Diagnose custom-host/configuration inputs and first-access caching;
do not restore old distro-version assertions. Inspect
[`RuntimeInformation.cs`](/src/libraries/System.Private.CoreLib/src/System/Runtime/InteropServices/RuntimeInformation.cs)
and the isolated-process
[`RuntimeIdentifierTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.InteropServices.RuntimeInformation.Tests/RuntimeIdentifierTests.cs).

`ProcessArchitecture` reflects the process target; `OSArchitecture` attempts to identify the
underlying OS ISA, including supported translation cases. It is not a general physical-host
probe through arbitrary emulators/VMs. Preserve native-query fallback behavior rather than
unconditionally returning process architecture. The host-conditional
[`CheckArchitectureTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.InteropServices.RuntimeInformation.Tests/CheckArchitectureTests.cs)
is not a Rosetta/WOW64/QEMU coverage matrix.

`OSDescription` is a cached display string, not a parseable version or capability test. On Linux it
prefers `/etc/os-release`'s `PRETTY_NAME`, so in a container it describes the image userland, not
the host kernel. Use `OperatingSystem.Is*`/`Is*VersionAtLeast` for checks; see
[`RuntimeInformation.Unix.cs`](/src/libraries/System.Private.CoreLib/src/System/Runtime/InteropServices/RuntimeInformation.Unix.cs).

`Environment.CpuUsage` contains accumulated current-process user/kernel CPU durations;
`TotalTime` is their sum, not utilization percentage or elapsed wall time. Preserve unit
conversion: the Unix path converts native nanoseconds to TimeSpan ticks by dividing by 100,
while Windows consumes `GetProcessTimes`' 100-nanosecond units. Keep platform/failure behavior
separate from units; an unsupported annotation does not establish that an emulated run always returns zero.
See [`Environment.UnixOrBrowser.cs`](/src/libraries/System.Private.CoreLib/src/System/Environment.UnixOrBrowser.cs),
[`Environment.Windows.cs`](/src/libraries/System.Private.CoreLib/src/System/Environment.Windows.cs),
and `TestCpuUsage` in
[`EnvironmentTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Extensions.Tests/System/EnvironmentTests.cs).

`Version` identity preserves all specified components; unspecified build/revision are `-1`, not
wildcards or zero. The source comment's loose "matches anything" description does not override
equality/comparison bodies. A historical SemanticVersion proposal does not change current parsing,
unseal the type, or establish package resolution policy. Use
[`Version.cs`](/src/libraries/System.Private.CoreLib/src/System/Version.cs) and
[`VersionTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/VersionTests.cs).

### Delegate enumeration

`Delegate.EnumerateInvocationList<TDelegate>` uses a typed struct enumerator following the
`foreach` pattern, not `IEnumerable<T>`/`IEnumerator<T>` for LINQ. Null produces an empty
enumeration; targets appear in invocation order. Do not expose a span over presumed private
multicast storage: representations can change, have spare capacity, or contain an array as an
ordinary target object. Preserve the typed pattern contract rather than copying an earlier
interface-based proposal. See
[`Delegate.cs`](/src/libraries/System.Private.CoreLib/src/System/Delegate.cs) and
[`MulticastDelegateTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/MulticastDelegateTests.cs).

### Serialization boundaries and exception diagnostics

Separate compile-time formatter obsoletion, runtime disabling, and removal of the shared-framework
implementation. Suppressing diagnostics or setting an old enable switch cannot restore bodies
that unconditionally throw. Check the actual target/assembly and
[project conditions](/src/libraries/System.Runtime.Serialization.Formatters/src/System.Runtime.Serialization.Formatters.csproj).
Removal does not make every private field freely renameable: other serializers can observe a
schema. For example, `ReadOnlyDictionary` retains `m_dictionary`, which its
[DataContractSerializer baseline](/src/libraries/System.Runtime.Serialization.Xml/tests/DataContractSerializer.cs)
expects. Preserve such contracts without adding new BinaryFormatter functionality.

`ExceptionDispatchInfo.SetRemoteStackTrace` preserves diagnostic text on an unthrown exception
without an existing trace. It does not parse that text into frames in `new StackTrace(exception)`,
restore arbitrary private state/graph identity, validate remote text, or settle the general
exception-transport design. Distinguish intended construction plus diagnostics from arbitrary
polymorphic deserialization. Inspect the setter and validation in
[`ExceptionDispatchInfo.cs`](/src/libraries/System.Private.CoreLib/src/System/Runtime/ExceptionServices/ExceptionDispatchInfo.cs),
the relevant runtime partial, and
[`ExceptionDispatchInfoTests.cs`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Runtime/ExceptionServices/ExceptionDispatchInfoTests.cs).

## Review compiler and runtime contracts together

Start in [`System.Runtime.CompilerServices`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices).
For async builders and awaiters, see [Tasks and async infrastructure](tasks-and-async.md).

- **Find the interpreter.** `InlineArrayAttribute` participates in a
  [language and runtime layout contract](../../features/InlineArrayAttribute.md).
  `RuntimeHelpers.InitializeArray` has
  [CoreCLR](/src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.CoreCLR.cs)
  and [NativeAOT](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.NativeAot.cs)
  implementations. For intrinsics, check the compiler as well as the method body.
- **Check what callers must prove.** Do not assume `Unsafe` validates the requested type,
  size, offset, or lifetime. Verify bounds, alignment where required, and managed reference
  safety, including [GC write barriers](buffers-and-memory.md#terms-and-definitions).
  [`Unsafe.BitCast`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/Unsafe.cs)
  is a by-value reinterpretation, not a borrowed alias like the byref `Unsafe.As` overload.
  Current `BitCast` rejects reference-type arguments and size mismatches at run time, even
  though the signature has no `struct` constraint. Equal size does not prove that the bits
  or managed references are valid in the destination type. Check the fallback and the
  [`UnsafeTests.BitCast` cases](/src/libraries/System.Runtime/tests/System.Runtime.CompilerServices.Unsafe.Tests/UnsafeTests.cs).
  Current equal-sized nullable value types are supported; do not restore the older
  `default(T) is null` rejection when changing generic dispatch.
- **Check compatibility.** For proposals, name the consumers of the call or metadata:
  the language compiler, runtime loader, JIT, or AOT compiler. Verify what older toolchains
  do and how already-compiled callers bind. Constraints, attributes, and exceptions can
  matter even for calls not written by hand.
- **Trace binding on the affected runtime.** [Unsafe accessors](../../features/unsafeaccessors.md)
  bind in the [CoreCLR VM](/src/coreclr/vm/unsafeaccessors.cpp) and the
  [shared AOT type system](/src/coreclr/tools/Common/TypeSystem/IL/UnsafeAccessors.cs).
  A successful JIT test does not establish binding after trimming or AOT. For release-specific
  behavior, inspect the implementation on the matching release branch.

`UnsafeAccessorType` substitutes signature types, not just names. The VM's
`EmitTypeCheck` in the
[`accessor implementation`](/src/coreclr/vm/unsafeaccessors.cpp) uses a checked,
typed local for substituted byref reference arguments, then copies back on normal return
except for `in` parameters. Forwarding the original `ref object` after one type check
would be unsafe: another alias can change that location to an incompatible object
before the target uses it, even on one thread. Do not promise ordinary byref identity
for this adapter or extend it to byref returns. Compare the
[`AOT stub generator`](/src/coreclr/tools/Common/TypeSystem/IL/UnsafeAccessors.cs)
and the
[`type-substitution tests`](/src/tests/baseservices/compilerservices/UnsafeAccessors/UnsafeAccessorsTests.Types.cs).
Cover invalid as well as valid replacement values, `in`/`ref`/`out`, class/interface
types, jagged and multidimensional arrays, and `!N` versus `!!N` generic variables.
Positive array tests alone do not establish that invalid values receive the same checks
in every compilation mode.

For an instance accessor on a struct, keep the byref receiver calling convention but emit
the member's owning type as `T`, not `T&`. Do not strip arrays or generic instantiations
from that identity. Exercise a target that consumes its generic context, such as
`typeof(T)` in the [generic accessor tests](/src/tests/baseservices/compilerservices/UnsafeAccessors/UnsafeAccessorsTests.Generics.cs);
an empty target can miss a malformed dictionary lookup. Fix the emitting boundary rather
than hiding the incorrect owner behind downstream null checks.

## Change compiler-facing metadata

Treat source compatibility, binary binding, and compiler recognition as separate checks.
A change from `in` to `ref readonly` can preserve binary binding while breaking an existing
F# `inref` call or a supported older compiler. Conversely, reverting after callers have
adopted newly permitted syntax can introduce another source break.

Identify the actual consumer languages and supported compiler versions, including C++/CLI
where applicable and the toolset used by source-build. Compile representative existing
source against the new reference pack and run already-compiled callers against the new implementation. Inspect
the emitted custom modifiers, attributes, ref-safety metadata, and call forms rather than
equating C# spelling with CLI signature identity. Include generic, virtual, and
function-pointer forms when the changed protocol supports them. Coordinate a compiler fix,
library change, and release rollout when one layer cannot preserve the contract alone.

A type used only by a compiler still has reference-pack and deployment requirements.
Adding its implementation in a servicing release does not make an unchanged TFM imply
that older installations or reference packs contain it. Decide with the compiler owner
whether an internal synthesized attribute is sufficient or runtime recognition requires
a platform type; do not assume that every compiler attribute can be polyfilled.

[`RuntimeFeature`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeFeature.cs)
also crosses a compiler boundary. Recognized constant fields in target reference metadata
advertise features that a compiler can target; copying a marker into an arbitrary package
does not add runtime support. Runtime capability properties are different:
`IsDynamicCodeSupported` can be true while `IsDynamicCodeCompiled` is false. Use
[`RuntimeFeatureTests`](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Runtime/CompilerServices/RuntimeFeatureTests.cs)
to distinguish constant-name probing, dynamic capability, and feature-switch behavior.

## Move a runtime-recognized type

A type move can preserve a public name while changing the assembly identity seen by the
loader, JIT, AOT compiler, linker, source generators, and debugger. Before moving a type
such as `Unsafe`, trace these edges:

| Edge | Required check |
|---|---|
| Public identity | Reference declarations, implementation forwards, targeting-pack shims, package conflict resolution, and callers compiled against the old assembly. Do not expose CoreLib as the public assembly identity. |
| Shared and downlevel source | Every project importing the source, including generators and older-TFM package builds; use the existing public/internal polyfill pattern for compiler attributes where appropriate. |
| Runtime recognition | Intrinsic lookup and generated IL in each affected compilation mode. Check stack order, operand widths, and noncommutative operations, not just matching method names. |
| Trimming and tooling | The roots actually required by that compiler/runtime and consumers such as debuggers. Do not globally retain a type to conceal a missing intrinsic-recognition dependency. |

The current
[`Unsafe` shim](/src/libraries/shims/System.Runtime.CompilerServices.Unsafe/src/System.Runtime.CompilerServices.Unsafe.cs)
forwards the public type. Compare its
[`CoreLib` implementation](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/Unsafe.cs)
with the
[`AOT IL provider`](/src/coreclr/tools/Common/TypeSystem/IL/Stubs/UnsafeIntrinsics.cs)
and runtime recognition. For example, subtraction must load the base and scaled offset
in the correct order; copying an addition sequence can reverse a result while looking
structurally similar. Exercise the affected intrinsic tests across JIT/AOT, architecture,
and tiering configurations; a normal tiered run alone can miss a recognition failure.

## Initialization and dependent lifetimes

Do not build plugin discovery on the assumption that merely loading an assembly runs
its module initializer. CoreCLR can defer execution, while NativeAOT runs module
constructors eagerly. Check both
[`RuntimeHelpers` implementations](/src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.CoreCLR.cs)
and the
[`NativeAOT` counterpart](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.NativeAot.cs).
For ordering-sensitive registration, prefer an explicit host/entry-point contract.
Initialization can involve locks and recursive initialization; `RunModuleConstructor`
is not an unconditional completion guarantee in a constructor cycle. Start with the
[`module-constructor` test](/src/tests/baseservices/compilerservices/modulector/runmoduleconstructor.cs),
and test discovery separately from execution and trimmed reachability.

[`ConditionalWeakTable`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/ConditionalWeakTable.cs)
is not a dictionary with independently weak keys: its dependent handle lets the value
refer back to the key without that table entry alone making the key live. Its factory
overloads are thread-safe but invoke user code outside the internal lock to avoid deadlocks.
Racing factories can produce losing values; callers must not assume exactly-once side
effects or automatic disposal of losing candidates. A refactor must retain the locked
recheck and return the stored winner. Use the
[`ConditionalWeakTable` tests](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Runtime/CompilerServices/ConditionalWeakTableTests.cs)
for concurrent insertion/removal and collection; keep test-only roots and JIT-extended
local lifetimes out of conclusions about leaks.

A value referring back to the table/handle owner while the key stays live is a different
graph from a value referring back to an otherwise unrooted key. In the former, the
dependent can keep the owner alive and prevent its handle-cleanup finalizer from running.
Inspect the root graph and explicit removal/clearing boundaries; do not assume that
dropping the table variable releases all entries. A replacement using a weak key and a
strongly retained value breaks the latter graph's collection semantics.

For direct [`DependentHandle` use](/src/coreclr/System.Private.CoreLib/src/System/Runtime/DependentHandle.cs),
also compare the [NativeAOT implementation](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Runtime/DependentHandle.cs)
and [dedicated tests](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Runtime/DependentHandleTests.cs).
Define one cleanup owner; a struct copy does not acquire an independent handle.
Repeated disposal of the same variable is not permission to dispose copies or race disposal
against reads. `IsAllocated` describes handle allocation, not target liveness. `Target = null`
stops tracking but still requires disposal, and the target cannot be reset to another
non-null object. Preserve `TargetAndDependent` when an atomic pair is required: retaining
a separately read target with `GC.KeepAlive` does not prevent another thread from clearing
the handle before the dependent read.

When refactoring an FCall boundary, an `out` parameter is not necessarily a stack slot:
the caller can pass a managed field, including a hoisted async local. A native helper
accepting a stack-only `Object**` must not write straight through that arbitrary byref
without a GC write barrier. Keep the local intermediate and managed assignment in the
table lookup unless the native contract is changed correctly. A shorter forwarding path
can introduce intermittent GC corruption despite producing plausible ordinary-call codegen.

## Test at the boundary that changed

Different underlying allocators do not themselves authorize different public guarantees.
For example, aligned `RuntimeHelpers.AllocateTypeAssociatedMemory` must honor the requested
positive power-of-two alignment and zero the memory; its
[tests](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Runtime/CompilerServices/RuntimeHelpersTests.cs)
check both properties through 262144-byte alignment. Do not replace those checks with a
non-null allocation assertion or impose an arbitrary platform-specific alignment cap.

| Boundary | Test choice |
|---|---|
| Library | Start with [`System.Runtime.Tests`](/src/libraries/System.Runtime/tests/System.Runtime.Tests), [`Unsafe.Tests`](/src/libraries/System.Runtime/tests/System.Runtime.CompilerServices.Unsafe.Tests), or the [RuntimeInformation suite](/src/libraries/System.Runtime/tests/System.Runtime.InteropServices.RuntimeInformation.Tests). |
| Language or runtime | Use [compiler-services runtime tests](/src/tests/baseservices/compilerservices) or the relevant JIT or AOT suite. Use source that exercises lowering, or direct calls or generated IL when a rule must hold independently of the language compiler. |
| Public declaration | Follow the [reference-source workflow](../../../coding-guidelines/updating-ref-source.md#for-systemruntime). Build a caller against the reference assembly and run it against the implementation. |

For binding changes, pair a valid case with the invalid type definition or signature that
distinguishes the rule. Verify the test used the intended type arguments, layout, and mode.

## Walk through an array copy that can fail partway

1. **Compare inputs.** A `string[]` can copy directly to another `string[]`. An `object[]`
   containing a string followed by a non-string could write the first value before a cast fails.
2. **Trace the difference.** `ConstrainedCopy` must not change the destination on failure.
   Follow `CanAssignArrayType` in the runtime-specific file and `reliable` in `Array.cs`
   to see why it rejects a copy that needs per-element casts.
3. **Check more than the exception.** Start with distinct destination values and assert
   they are unchanged. Use the
   [array tests](/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/ArrayTests.cs)
   for expected exceptions. Cover nonzero lower bounds, multiple dimensions, overlap, and
   elements with managed references when they affect the changed path.
