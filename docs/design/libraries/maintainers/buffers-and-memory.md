# Maintaining buffers and memory

Buffers and memory APIs let callers read, write, and reuse storage without unnecessary
copies. `Span<T>` and `Memory<T>` describe ranges within one block; `Memory<T>` can be stored
for later use, but only used while the caller has permission to access the buffer.
`ReadOnlySequence<T>` describes input that can span several blocks,
`IBufferWriter<T>` provides writable space on request, and pools such as `ArrayPool<T>`
lend storage for reuse.

Viewing storage is not the same as owning it: keeping a view does not extend the right to
use a rented buffer. Maintainers preserve lifetime, bounds, overlap, and data-format
contracts while improving throughput and reducing allocations across shared code paths.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Storage and API relationships](#storage-and-api-relationships)
- [Implementation boundaries](#implementation-boundaries)
- [Preserve storage and ownership contracts](#preserve-storage-and-ownership-contracts)
- [Trace changes through shared fast paths](#trace-changes-through-shared-fast-paths)
- [Keep ASCII validation separate from protocol policy](#keep-ascii-validation-separate-from-protocol-policy)
- [Select regression coverage](#select-regression-coverage)
- [Walk through a copy across segments](#walk-through-a-copy-across-segments)
- [Investigate a pool retention report](#investigate-a-pool-retention-report)

## Terms and definitions

| Term | Meaning |
|---|---|
| Alignment | How an address falls relative to a required boundary, such as a multiple of four bytes. |
| Buffer | A region of memory used to hold data. |
| Consumer | A component allowed to read or, when permitted, write a buffer. It need not own the buffer. |
| Endianness | The byte order of a multi-byte value. |
| GC write barrier | [Bookkeeping for the garbage collector](../../coreclr/botr/readytorun-overview.md#gc-write-barrier) associated with writing a managed reference. |
| Generation 2 (Gen2) | The oldest generation tracked by the garbage collector. |
| Lease | The period during which a consumer may use a buffer, whether pooled or not. |
| Memory | Here, `Memory<T>` or `ReadOnlyMemory<T>`: a contiguous view of elements that can be stored for later use. |
| Memory barrier | A constraint on the [ordering of memory operations](../../specs/Memory-model.md#order-of-memory-operations). APIs such as `Volatile.WriteBarrier` are memory barriers, not GC write barriers. |
| Overlap | Two ranges overlap when they cover some of the same memory. A write to the shared portion through either range is visible through both. |
| Owner | The component responsible for managing a buffer's lifetime. Ownership can be transferred. |
| Pinning | Preventing the garbage collector from moving managed storage, for example while native code holds a pointer to it. |
| Pool | A provider that rents out buffers and can reuse them after callers release them. |
| Ref-like | A type declared as a `ref struct`, such as `Span<T>`. Its values can't be boxed or stored in fields of classes or other non-ref-like types. |
| Segment | One block of a sequence. |
| Sequence position | A location in a particular sequence, represented by `SequencePosition`, not an integer offset. |
| Span | `Span<T>` or `ReadOnlySpan<T>`: a contiguous, ref-like view of elements. |
| View | A way to access existing storage without copying it. A view doesn't itself confer ownership or guarantee that storage is still valid. Only some views, such as spans, require contiguous storage. |
| Working set | The process's memory currently resident in RAM; it does not identify what holds any particular array. |

See [.NET's buffer lifetime guidance](https://learn.microsoft.com/dotnet/standard/memory-and-spans/memory-t-usage-guidelines#owners-consumers-and-lifetime-management)
for the owner, consumer, and lease model.

## Storage and API relationships

The design goal is to let independent components exchange data efficiently while making
the permitted access and lifetime clear. The view, the storage, and the component that
owns or lends that storage are separate concepts.

| Family | Role and relationship |
|---|---|
| `Span<T>` and `ReadOnlySpan<T>` | Views of contiguous elements, writable or read-only through the view. Slicing creates another view, not another buffer. Ref-like restrictions prevent storing a span in an ordinary object field or keeping it across an `await`. |
| `Memory<T>` and `ReadOnlyMemory<T>` | Storable views of contiguous elements, useful across asynchronous boundaries. A consumer can obtain a span for immediate access, but must stop using all views when its lease ends. |
| `ArrayPool<T>`, `MemoryPool<T>`, `IMemoryOwner<T>` | Pools rent reusable storage. Array rentals are returned to their pool; a memory-pool rental is represented by an owner whose `Memory` can be passed to consumers and whose disposal ends the rental. Neither an array nor a `Memory<T>` value proves the lease is still valid. |
| `MemoryManager<T>` and `MemoryHandle` | A custom memory manager implements `IMemoryOwner<T>` and supplies a span and pinning for its storage. A `Memory<T>` backed by the manager delegates access to it. A pin returns a `MemoryHandle` that must be disposed to release the pin; disposing the owner and disposing a pin are distinct responsibilities. |
| `ReadOnlySequence<T>` and `SequenceReader<T>` | A sequence represents data in one or more segments without requiring a contiguous copy. The reader tracks a position while reading a sequence; a position belongs to the sequence that produced it. |
| `ReadOnlySequenceSegment<T>` | A provider can derive segments to link `ReadOnlyMemory<T>` blocks into a sequence. Each segment's `RunningIndex` is the number of elements in preceding segments. The provider remains responsible for keeping the blocks valid for consumers; a sequence does not own them. |
| `IBufferWriter<T>` and `ArrayBufferWriter<T>` | The interface lets a producer request writable space, write, then advance by the amount used. `ArrayBufferWriter<T>` is an array-backed implementation; callers must reacquire space after advancing. |
| `BinaryPrimitives` and parsing/formatting APIs | Operate on spans to interpret or produce binary or text representations. Their contracts include byte order, destination capacity, and success or failure behavior; they do not own the supplied storage. |

For an asynchronous pipeline, a producer can rent an owner, give a `Memory<T>` slice
to an operation, await its completion, and then dispose the owner. A segmented receiver
can instead expose a `ReadOnlySequence<T>` and use a `SequenceReader<T>` while the
underlying buffers remain valid. Choose the abstraction for the actual lifetime and
layout rather than adding all variants of an API for symmetry.

## Implementation boundaries

| Concern | Where to start |
|---|---|
| Views of one contiguous block of storage | [`Span<T>`](/src/libraries/System.Private.CoreLib/src/System/Span.cs), [`Memory<T>`](/src/libraries/System.Private.CoreLib/src/System/Memory.cs), their read-only counterparts, and [`MemoryExtensions`](/src/libraries/System.Private.CoreLib/src/System/MemoryExtensions.cs) in `System.Private.CoreLib` (CoreLib) |
| Input split into multiple blocks, and storage a writer can request | [`System.Memory` implementation project](/src/libraries/System.Memory/src/System.Memory.csproj): `ReadOnlySequence<T>`, `SequenceReader<T>`, `IBufferWriter<T>`, `MemoryPool<T>`, and the linked `ArrayBufferWriter<T>` source |
| Array rental, storage management, and binary data | CoreLib's [`System.Buffers` sources](/src/libraries/System.Private.CoreLib/src/System/Buffers): `ArrayPool<T>`, `MemoryManager<T>`, `MemoryHandle`, `BinaryPrimitives`, and the legacy `Utf8Parser` and `Utf8Formatter` |

`System.Memory` implements some types itself and [forwards others](README.md#find-the-implementation-that-runs)
to CoreLib. The [`System.Buffers` shim](/src/libraries/shims/System.Buffers/src/System.Buffers.cs)
is a compatibility assembly that forwards `ArrayPool<T>`, not a second pool. For new APIs, check
the public declarations of the type you want to extend. See the
[System.Memory API design guidance](../../../coding-guidelines/api-guidelines/System.Memory.md)
for choosing between span and memory parameters.

For new UTF-8 text code, start with the type's byte-span overloads rather than the legacy
`System.Buffers.Text` helpers. Generic code can use
[`IUtf8SpanFormattable`](/src/libraries/System.Private.CoreLib/src/System/IUtf8SpanFormattable.cs)
and [`IUtf8SpanParsable<TSelf>`](/src/libraries/System.Private.CoreLib/src/System/IUtf8SpanParsable.cs).
The byte-span APIs are the UTF-8 counterparts of the UTF-16 span APIs, including the type's
format strings, culture support, and type-specific parsing styles. When migrating a legacy caller,
preserve invariant culture and distinguish parsing a complete value from consuming a prefix.

## Preserve storage and ownership contracts

- **Views and pins:** Neither `Span<T>` nor `Memory<T>` tracks or extends a lease.
  Keeping a view reachable does not pin the storage.
  `ReadOnlyMemory<T>` blocks writes through that view, not through all views. Trace who
  releases a pin and who disposes the owner through `MemoryHandle` and `MemoryManager<T>`.
  An empty slice at the end of manager-backed memory is valid: `manager.Memory.Slice(length).Pin()`
  forwards the end index to the manager. Preserve that boundary without dereferencing the end
  pointer. The [native test manager](/src/libraries/Common/tests/System/Buffers/NativeMemoryManager.cs)
  documents the inclusive check; [pin tests](/src/libraries/System.Memory/tests/Memory/Pin.cs)
  cover the array and manager paths.
- **Torn memory:** Constructor validation does not make the `Memory<T>.Span` and
  `ReadOnlyMemory<T>.Span` checks redundant. Concurrent writes can tear the struct, combining
  object, index, and length from different values; `Slice` over such a value can then store a
  negative length. A racy read need not return the intended slice, but it must not manufacture an
  out-of-bounds span. Keep the unsigned start/length checks against the captured backing object, and
  prove unsigned range and overflow reasoning before simplifying them. This floor does not make
  concurrent mutation supported. The `TornMemory_*` cases in
  [`Memory/Span.cs`](/src/libraries/System.Memory/tests/Memory/Span.cs) and
  [`ReadOnlyMemory/Span.cs`](/src/libraries/System.Memory/tests/ReadOnlyMemory/Span.cs) forge
  out-of-range values.
- **Copying:** [`Buffer.Memmove<T>`](/src/libraries/System.Private.CoreLib/src/System/Buffer.cs)
  uses a GC write barrier for values containing references, including structs with reference fields.
  This GC bookkeeping does not replace synchronization between threads.
  Preserve element bounds and overlap behavior even when calling a byte-oriented helper. For
  a different view of the same bytes, check
  [`MemoryMarshal`](/src/libraries/System.Private.CoreLib/src/System/Runtime/InteropServices/MemoryMarshal.cs)
  for type, length, and lifetime restrictions.
- **Renting:** `Rent` can return a larger array and does not promise initialized data. Return it
  once to the original `ArrayPool<T>` and stop using every view before returning it.
  `Return(clearArray: true)` promises clearing if the pool retains the array.
  For a `MemoryPool<T>` rental, end consumption before disposing the `IMemoryOwner<T>`
  returned by `Rent`.
- **Writing:** [`IBufferWriter<T>`](/src/libraries/System.Memory/src/System/Buffers/IBufferWriter.cs)
  provides nonempty storage even with a zero size hint. `Advance` by the count actually written,
  then reacquire storage before writing again.
- **Reading sequences:** `RunningIndex` counts elements in preceding blocks. Preserve empty
  blocks, the exact end position, and whether an operation advances the reader.
  `TryCopyTo` never advances; check other `Try` methods individually.
  `GetPosition(offset)` measures from the view's start, but `GetOffset(position)` uses the
  backing coordinate. For example, in an array-backed view starting at array index 5,
  `GetOffset(GetPosition(2))` returns 7; subtract `GetOffset(Start)` to obtain 2. In
  [`ReadOnlySequenceTests.Common.cs`](/src/libraries/System.Memory/tests/ReadOnlyBuffer/ReadOnlySequenceTests.Common.cs),
  see the mixed-argument `Slice` cases: a foreign position can have an in-range numeric index
  and still be invalid. A sequence constructed from `manager.Memory.Slice(32, 29)` must have
  length 29, not -3: its backing end is 61, not 29. Exercise nonzero origins for array-, string-,
  and manager-backed memory, not just linked segments. The
  [sequence factories](/src/libraries/System.Memory/tests/ReadOnlyBuffer/ReadOnlySequenceFactory.byte.cs)
  deliberately vary representations and use sliced manager memory in Debug builds.

## Trace changes through shared fast paths

- **Search and comparison:** Follow `MemoryExtensions` into `SpanHelpers` or
  [`SearchValues`](/src/libraries/System.Private.CoreLib/src/System/SearchValues/SearchValues.cs).
  Equal element widths do not guarantee equal comparison semantics.
- **Binary input and output:** Follow `BinaryPrimitives` through the native-order access and
  any byte reversal. Check both byte orders and what each short-buffer path returns, throws, or writes.
- **Base64 decoding:** Input validity, reported progress, and room for the kernel's actual store
  are separate checks. Test tight destination slices for each accelerated kernel, not just a
  maximum-size destination. Cover both byte and character input, the final remainder, and trailing
  whitespace. Use the
  [Base64Url decoder tests](/src/libraries/System.Memory/tests/Base64Url/Base64UrlDecoderUnitTests.cs)
  and guarded memory when validating short destinations. For UTF-16 input, prove each unchecked
  lookup index fits the decoding table before the access. In
  [`DecodeFrom`](/src/libraries/System.Private.CoreLib/src/System/Buffers/Text/Base64Helper/Base64DecoderHelper.cs),
  `DecodeRemaining` can reject a character above 255 while its output variables still contain
  the raw character values; the caller must branch on failure before indexing with them.
  Returning `InvalidData` later does not undo an invalid read.
- **Shared helpers:** Review writable and read-only overloads together. Reuse a helper only
  when its bounds, equality, and ordering match. Use the
  [SIMD guide](simd-and-intrinsics.md) for vector selection and memory safety.
- **Downlevel closure:** The
  [`Microsoft.Bcl.Memory` project](/src/libraries/Microsoft.Bcl.Memory/src/Microsoft.Bcl.Memory.csproj)
  compiles shared decoder sources on older targets and forwards types on newer ones. Follow its
  conditions and the [test project's explicit links](/src/libraries/Microsoft.Bcl.Memory/tests/Microsoft.Bcl.Memory.Tests.csproj)
  when changing shared source or test utilities. Not every `System.Memory` test is linked there.
  An out-of-bounds table read can land in mapped memory in CoreLib but fault in a smaller package
  assembly; output assertions alone do not prove safety. Review the bound and reproduce against
  the implementation and package asset the report actually uses.

## Keep ASCII validation separate from protocol policy

[`System.Text.Ascii`](/src/libraries/System.Private.CoreLib/src/System/Text/Ascii.cs) is a building
block for ASCII text, not an HTTP, identifier, or printable-text validator. The entire range
`0x00` through `0x7F` is ASCII, including NUL and DEL. A protocol that excludes controls must
validate its own narrower set; do not change `Ascii.IsValid` to enforce that policy.

The APIs also differ from general text operations:

- `Ascii.Equals` and `EqualsIgnoreCase` require ASCII input. Even identical non-ASCII inputs
  compare false; this is not a replacement for ordinal or Unicode case-insensitive equality.
- [Transcoding](/src/libraries/System.Private.CoreLib/src/System/Text/Ascii.Transcoding.cs)
  stops on invalid input instead of inserting replacement characters. The written count also
  identifies how many source elements were consumed, including when a valid prefix was written
  before `InvalidData` or the destination filled.
- Two-buffer [casing](/src/libraries/System.Private.CoreLib/src/System/Text/Ascii.CaseConversion.cs)
  rejects overlap; the explicit `ToUpperInPlace` and `ToLowerInPlace` methods handle in-place casing.
  Do not generalize that overlap rule to unrelated overloads.
- Replacing Unicode whitespace detection or casing with ASCII operations narrows behavior.
  Confirm the caller's existing domain before substituting a faster helper.

Start with the [ASCII tests](/src/libraries/System.Runtime/tests/System.Text.Encoding.Tests/Ascii):
`FromUtf16Tests` checks valid-prefix counts and untouched trailing output, `EqualsTests`
checks equal non-ASCII inputs, and `CaseConversionTests` checks overlapping buffers.

## Select regression coverage

| Concern | Tests and cases |
|---|---|
| Views, searches, sequences, and writers | [`System.Memory.Tests`](/src/libraries/System.Memory/tests/System.Memory.Tests.csproj). Vary storage type, split points, and empty segments; inspect state as well as results after failure. |
| Copies and scans | Include zero length, lengths around algorithm switches, different alignments, and both overlap directions. Use [guarded allocations](../../../coding-guidelines/vectorization-guidelines.md#testing-for-access-violations) where supported to catch out-of-range accesses. |
| Array rental | [`System.Buffers.Tests`](/src/libraries/System.Runtime/tests/System.Buffers.Tests/System.Buffers.Tests.csproj). Check the lease and clearing rules, not eviction timing or array identity. |

## Walk through a copy across segments

1. Start with the [reader's copy tests](/src/libraries/System.Memory/tests/SequenceReader/CopyTo.cs).
   Compare `ABC` in one block with `A`, an empty block, and `BC`. A two-element destination
   should receive `AB` in both cases without advancing the reader.
2. Trace [`TryCopyTo`](/src/libraries/System.Memory/src/System/Buffers/SequenceReader.cs).
   The first case uses `UnreadSpan`; the second uses `TryCopyMultisegment`. If only the
   second fails, inspect the traversal before changing the shared span copy.
3. Request four elements. Check `false`, the unchanged position, and the unchanged
   destination: the multi-block path checks the remaining length before writing.

## Investigate a pool retention report

A high working set after a burst does not show whether callers failed to return arrays.

1. **Capture the burst and recovery.** Use representative buffer sizes and concurrency.
   Correlate verbose rents and returns, allocations, trim polls, trims, and drops from
   [`ArrayPoolEventSource`](/src/libraries/System.Private.CoreLib/src/System/Buffers/ArrayPoolEventSource.cs)
   with garbage collections. A trim poll checks whether to evict cached arrays; a trim
   records an eviction, and a drop records a returned array the pool did not keep.
2. **Find what holds the arrays.** Inspect the reference chains to distinguish callers from
   pool caches. [`SharedArrayPool<T>`](/src/libraries/System.Private.CoreLib/src/System/Buffers/SharedArrayPool.cs)
   keeps per-thread caches and shared per-core partitions. Trim polls are tied to Gen2
   collections, and eviction policy depends on memory pressure. At normal pressure a per-thread
   entry starts aging at its first trim observation, not at `Return`. Observe the relevant
   polls, not just one collection.
3. **Evaluate the tradeoff.** Compare reuse, burst allocations, competition for shared
   storage, and memory held afterward. A smaller cache can make the next burst more expensive.
