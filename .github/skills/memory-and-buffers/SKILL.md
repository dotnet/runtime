---
name: memory-and-buffers
description: >
  Conventions for Span<T>, Memory<T>, MemoryExtensions, MemoryMarshal, Unsafe,
  SearchValues, ArrayPool, MemoryPool, ReadOnlySequence, SequenceReader,
  IBufferWriter, BinaryPrimitives, Base64, Ascii, and UTF-8 span formatting and parsing
  (IUtf8SpanFormattable and IUtf8SpanParsable<TSelf>) in dotnet/runtime.
  USE FOR: reviewing or writing code in area-System.Memory or
  area-System.Buffers, triaging pooled-buffer and span bugs, reviewing any unsafe
  or Unsafe/MemoryMarshal-based code, span-based API proposals, buffer-pool lifetime issues, and test coverage for
  span/buffer APIs. DO NOT USE FOR: SIMD loop structure (use vectorization),
  Stream or pipelines APIs (System.IO / System.IO.Pipelines areas).
---

# Memory and buffers

The general guidance for span, memory, and buffer ownership lives in the official documentation.
**Read it first** and defer to it for anything not specific to this repo:

- [Memory\<T> and Span\<T> usage guidelines](https://learn.microsoft.com/dotnet/standard/memory-and-spans/memory-t-usage-guidelines)
- [Work with buffers in .NET](https://learn.microsoft.com/dotnet/standard/io/buffers)
- [Cancel non-cancelable async operations](https://learn.microsoft.com/dotnet/standard/asynchronous-programming-patterns/cancel-non-cancelable-async-operations)
  (pooled buffers used by abandoned operations)

Backing docs: [`unsafe-code-guidelines.md`](/docs/coding-guidelines/unsafe-code-guidelines.md) for
`Unsafe`/`MemoryMarshal`/pointer contracts, and
[`api-guidelines/System.Memory.md`](/docs/coding-guidelines/api-guidelines/System.Memory.md) for public
API shape. The [maintainer guide](/docs/design/libraries/maintainers/buffers-and-memory.md) explains
implementation boundaries and investigation paths. Load `vectorization` when the change contains a SIMD loop.

## Scope

| Area | Code |
|---|---|
| `area-System.Memory` | `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `MemoryExtensions*.cs`, `SpanHelpers*.cs`, `MemoryMarshal`, `SearchValues` (`System/SearchValues/`) in CoreLib; `src/libraries/System.Memory/` |
| `area-System.Buffers` | `System/Buffers/` in CoreLib (`ArrayPool`, `SharedArrayPool`, `ConfigurableArrayPool`, `MemoryManager`, `Binary/BinaryPrimitives`, `Text/Base64*`, legacy `Utf8Formatter` and `Utf8Parser`, `OperationStatus`); `System.Memory/src/System/Buffers/` (`ReadOnlySequence`, `SequenceReader`, `MemoryPool`, `ArrayMemoryPool`); `src/libraries/Common/src/System/Buffers/ArrayBufferWriter.cs` |
| `Unsafe` | `System/Runtime/CompilerServices/Unsafe.cs` (CoreLib) |
| Downlevel | `src/libraries/Microsoft.Bcl.Memory/` (ships `Base64Url` and related CoreLib sources to older TFMs; changes to the shared files must compile there) |
| ASCII | `System/Text/Ascii*.cs` in CoreLib; tests in `src/libraries/System.Runtime/tests/System.Text.Encoding.Tests/Ascii/` |

Tests:
- `src/libraries/System.Memory/tests/` (`Span/`, `ReadOnlySpan/`, `Memory/`, `MemoryMarshal/`,
  `Base64/`, `Binary/`, `ParsersAndFormatters/`, `SequenceReader/`, `ReadOnlyBuffer/`), including
  `Span/SearchValues.cs`.
- `src/libraries/System.Runtime/tests/System.Buffers.Tests/` (`ArrayPool`).
- `src/libraries/System.Runtime/tests/System.Runtime.CompilerServices.Unsafe.Tests/`.
- `BoundedMemory`: `src/libraries/Common/tests/TestUtilities/System/Buffers/`.

## API shape

- Synchronous inputs take `ReadOnlySpan<T>`/`Span<T>`; asynchronous or stored inputs take
  `ReadOnlyMemory<T>`/`Memory<T>`. Do not add array or pointer overloads that duplicate a span
  overload.
- `Span<T>` and `ReadOnlySpan<T>` are byref-like views, not owners. A live span over a managed array
  keeps its backing array reachable to the GC, but does not own the array or preserve an exclusive
  pool lease. `ReadOnlySpan<T>` prevents writes through that view; it does not make aliased storage
  immutable. `Memory<T>` and `ReadOnlyMemory<T>` are storable views, not owners, and do not by
  themselves guarantee the lifetime of externally managed or manager-backed storage.
- `MemoryExtensions` often uses names also found on `string`/`Array` (`IndexOf`, `SequenceEqual`,
  `Trim`, `Split`), but overload shapes and semantics are not interchangeable. Character span
  searches are ordinal unless a `StringComparison` is passed: `span.IndexOf(otherSpan)` is ordinal
  while `string.IndexOf(string)` is culture-sensitive. An empty search sequence has index 0;
  `IndexOfAny` with an empty set finds nothing. `IndexOfAnyExcept` with an empty exclusion set
  matches every element: it returns 0 for nonempty input and -1 for empty input, and
  `LastIndexOfAnyExcept` returns `Length - 1`. Generic `IEquatable<T>` overloads use
  `IEquatable<T>.Equals`; comparer overloads use the supplied `IEqualityComparer<T>` or
  `EqualityComparer<T>.Default` when it is null. Preserve each overload's empty-input behavior.
- For new `Try*` APIs, either avoid unreported partial writes on failure or report and document them.
  Progress-reporting APIs use `OperationStatus` (`Done`, `DestinationTooSmall`, `NeedMoreData`,
  `InvalidData`) with `bytesConsumed`/`bytesWritten` and an `isFinalBlock` parameter where streaming
  applies. These counts can report partial progress, including on `InvalidData`; callers must use
  them to identify valid output.
- `SearchValues.Create` picks a specialized implementation by analyzing the values; new strategies must
  match the generic implementation's results exactly and be tested for every selection path.
- `MemoryExtensions.Split` overloads returning a `SpanSplitEnumerator<T>` yield ranges into the
  original input. The `char` overloads writing `Span<Range>` instead take `StringSplitOptions` and
  put the remainder in the last slot when the destination limits the result. An empty delimiter span
  is not uniformly "split on nothing": `SplitAny<char>` with an empty span splits on whitespace,
  whereas `Split` treating the span as a single delimiter does not split on an empty delimiter.
  Check the exact overload; cover empty delimiters, adjacent/trailing separators, and destination
  capacities of zero and one; start with [the split tests](/src/libraries/System.Memory/tests/ReadOnlySpan/Split.T.cs).

## Implementation rules

- Reuse existing `MemoryExtensions`, `SpanHelpers`, and `SearchValues` operations for common searches
  and comparisons rather than adding duplicate loops. Generic equality fast paths may use
  `RuntimeHelpers.IsBitwiseEquatable<T>()` only when bitwise equality matches the API's semantics.
- Bitwise fast paths must respect `T`'s equality: `float`/`double` are not bitwise-equatable because
  `NaN.Equals(NaN)` is `true` and `-0.0.Equals(0.0)` is `true` while their bits differ.
- `ArrayPool<T>`:
  - `Rent` returns an array of at least the requested length; callers slice to the requested length.
    Passing the entire rented array to `ReadExactly` can consume extra stream input or throw at
    end-of-stream. If it succeeds, the extra bytes were read from the stream, not left over from the pool.
  - `SharedArrayPool.Return` throws `ArgumentException` for arrays whose length is not a pool bucket
    size when the length maps to a supported bucket, and silently drops arrays above the largest
    bucket.
  - Return exactly once; never use an array after returning it. A live span may keep the returned
    array GC-reachable, but `Return` ends the caller's exclusive lease and the pool may immediately
    rent that same array to another caller. Use `clearArray: true` to clear data
    or references from retained arrays. When erasure must be guaranteed, clear explicitly before
    returning; do not rely on `clearArray: true`, because a pool may drop an array without clearing it.
- `ArrayPool<T>.Shared` is a shared pool with per-thread caches and per-processor partitions.
  `ArrayPool<T>.Create(...)` returns an independent configurable pool with its own limits. The built-in
  Shared and configurable pools return an empty array for `Rent(0)` without pooling; negative lengths
  throw.
- `MemoryPool<T>.Shared.Rent()` returns an `IMemoryOwner<T>` of at least the requested length
  (default about 4 KB worth of elements when the size is `-1`). The owner, not the pool, controls
  lifetime: dispose the owner when done. After disposal, the Shared pool owner's `Memory` getter
  throws `ObjectDisposedException`; previously retrieved `Memory<T>` still aliases the returned
  array and must not be used.
- `IBufferWriter<T>`: `GetMemory`/`GetSpan(sizeHint)` return a non-empty buffer of at least `sizeHint`
  (any non-empty size when `0`) or throw; successive calls may return different buffers. After
  `Advance(count)`, previously returned buffers are invalid and must be requested again. `count` must
  not exceed the last buffer's length. `ArrayBufferWriter<T>` is the reference implementation.
- Base64 (`Base64`) and Base64Url (`Base64Url`) decoders ignore ASCII space, tab, carriage return,
  and line feed. Standard Base64 requires the final encoded input to form complete four-character
  quanta, using `=` padding where needed. Padding is valid only in a final block, and decoders reject
  nonzero unused bits in a padded final quantum. Base64Url uses `-`/`_`, permits omitted padding, and
  accepts `=` or `%` as explicit padding; its encoders omit padding. Final remainders of two or three
  symbols decode, while one is invalid. With `isFinalBlock: false`, a trailing partial quantum is
  left unconsumed with `NeedMoreData`. On any non-`Done` status, use `bytesConsumed` and
  `bytesWritten`; partial output may already have been written.
  Encoders with `isFinalBlock: false` process only complete three-byte groups and report
  `NeedMoreData` for a remainder; final Base64 output pads as needed, while Base64Url output omits
  padding. The `TryDecode*` wrappers throw `FormatException` for invalid encoded input rather than
  returning `false`.
  Encoders and decoders must produce identical results across scalar and vector paths for every input
  length. In character decoders, reject an out-of-range character before using it as an unchecked
  byte-table index, including after a helper reports invalid input. A later `InvalidData` result
  cannot make an earlier out-of-bounds read safe.
- `System.Text.Ascii` accepts the entire `0x00`–`0x7F` range, including NUL and DEL; it does not
  validate a protocol's permitted characters. `Equals`/`EqualsIgnoreCase` return false for equal
  non-ASCII input, not Unicode equality. Transcoding and casing report valid-prefix progress through
  `OperationStatus` and the written count; they do not replace invalid characters. Two-buffer
  `ToUpper`/`ToLower` reject overlap; use their explicit in-place variants for in-place casing.
  Do not replace Unicode whitespace or casing behavior with ASCII-only operations.
- Prefer the type's UTF-8 span overloads or `IUtf8SpanFormattable` and `IUtf8SpanParsable<TSelf>` in
  generic code. These are the UTF-8 counterparts of the UTF-16 span APIs: preserve the type's
  corresponding format strings, culture, and type-specific parsing styles in both encodings.
  Use the type's `TryParsePartial` where available when parsing a prefix and reporting consumption.
- Preserve the contracts of existing `Utf8Formatter`/`Utf8Parser` callers: the legacy helpers are
  culture-invariant and support a limited set of standard formats. `Utf8Parser.TryParse` reports
  `bytesConsumed`; callers that require the entire input must check it against the input length.
  Formatters return `false` when the destination is too small; callers must ignore destination
  contents on failure.
- `ReadOnlySequence<T>.First` and `FirstSpan` expose only the first segment. A `SequencePosition` is an
  opaque segment/index token, not a sequence identity; use it with the sequence that produced it and
  do not assume positions from another sequence are interchangeable. `SequenceReader<T>.UnreadSpan`
  covers only the current segment; use `UnreadSequence` for all remaining data. `TryPeek` does not
  advance, and `TryRead` advances only when it succeeds. Multi-segment paths need tests with segment
  boundaries at every interesting offset.
- `ReadOnlySequence<T>.GetPosition(offset)` takes a sequence-relative offset but `GetOffset(position)`
  can return a nonzero offset for `Start`. For a relative offset use
  `GetOffset(position) - GetOffset(Start)` on that sequence. Test slices with a nonzero origin; tests
  using only a full array hide this difference. For mixed numeric/position `Slice` overloads,
  test a foreign backing object with an otherwise in-range index as well as index bounds.
- For manager-backed memory slices, preserve the origin as well as the length when constructing a
  sequence: the backing end index is `start + length`, not `length`. A valid empty slice at the
  manager's end can call `Pin(length)`; do not tighten its boundary check to reject equality.
  The resulting end pointer is not dereferenceable.
- `BinaryPrimitives.Read*/Write*LittleEndian` and `Read*/Write*BigEndian` use their named byte order,
  not host endianness.
- Follow linked source and test compile items into downlevel projects, not just the current CoreLib
  build. Confirm a regression exercises the packaged implementation rather than a framework
  forward; a passing result does not itself prove an unchecked access was in bounds.

## Review checklist

1. Unsafe contracts in [`unsafe-code-guidelines.md`](/docs/coding-guidelines/unsafe-code-guidelines.md)
   hold: in-bounds refs, empty-input handling, valid reinterpretation, alignment, overflow-free sizes.
   `Memory<T>.Span` keeps bounds checks for torn struct values; see
   [torn memory](/docs/design/libraries/maintainers/buffers-and-memory.md#preserve-storage-and-ownership-contracts).
2. Semantics match the existing overload family and the scalar or `string` equivalent.
3. Reuses `SpanHelpers`, `SearchValues`, or existing `MemoryExtensions` rather than duplicating.
4. Pooled and pinned resources released exactly once on every path.
5. Overlapping source and destination handled or documented.
6. Generic `T` paths are correct for reference types, non-bitwise-equatable types, and custom
   comparers.

## Test coverage bar

- Empty, length 1, lengths around each vector width, and large inputs; matches at the first, last, and
  every position across vector boundaries.
- `BoundedMemory` with poison page after (and before, for backward searches).
- Overlapping and aliasing spans where the API accepts two buffers.
- Reference-type and custom-`IEquatable<T>` element types for generic APIs.
- For `SequenceReader`/`ReadOnlySequence`, single-segment and multi-segment with splits at each
  offset.
- For `OperationStatus` APIs, every status, `isFinalBlock` true and false, and destination exactly
  one element too small.
- For Base64/Base64Url, every input length modulo 4, embedded and trailing whitespace, invalid
  characters at each position, padding variants, and inputs long enough to take the vector path.
- For pool and writer APIs, `Rent(0)`, maximum sizes, return/dispose twice, and `Advance` beyond the
  buffer.

## API proposal bar

- Span overloads come first; `Memory<T>` only when the data outlives the call.
- Mirrors existing names and overload sets in `MemoryExtensions`, `string`, or `Array`.
- States empty-input, overlap, and partial-write behavior.

## Triage notes

- `ArgumentException` from `ArrayPool<T>.Shared.Return` means the array length does not match a
  supported bucket size. The pool does not track array provenance; a same-sized array from elsewhere
  may be accepted, while arrays above its largest bucket are dropped. Double return is not detected:
  the same array can be handed to two renters, which surfaces as unrelated data corruption.
- A span over a pooled array that escapes after `Return` is a use-after-return: the array can remain
  GC-reachable while the pool reissues it, so the defect is loss of exclusive ownership, not
  collection of the array.
- Crashes in span/unsafe code: suspect out-of-bounds refs or GC holes; reproduce with `BoundedMemory`
  and `DOTNET_GCStress`.
