# Unsafe code guidelines

This document states the contracts that `unsafe` code, `Unsafe`, `MemoryMarshal`, and related APIs rely
on in dotnet/runtime, and what reviewers check. For SIMD-specific memory safety (remainder handling,
`BoundedMemory`, backwards iteration) see [vectorization-guidelines.md](vectorization-guidelines.md).
For public API shape around buffers see [api-guidelines/System.Memory.md](api-guidelines/System.Memory.md).
The normative rules for managed pointers are in
[Ecma-335-Augments.md](../design/specs/Ecma-335-Augments.md) (ref fields and managed-pointer sections)
and the memory model in [Memory-model.md](../design/specs/Memory-model.md).

## Default to safe code

- Prefer span indexing, slicing, and `CopyTo` over `Unsafe`/pointer code. The JIT can remove bounds
  checks in simple loops; inspect generated code before assuming a check remains.
- Prefer safe APIs when they express the operation. Use `Unsafe`, `MemoryMarshal`, or pointers only
  when needed for interop or a measured benefit, and keep the unsafe region small with its invariants
  established immediately before it.
- Do not retain redundant `unsafe` modifiers when the code does not perform unsafe operations. The
  unsafe-v2 migration analyzers are disabled by default; enable them with
  `EnableUnsafeMigrationAnalyzers=true` and `ToolsConfiguration=Debug` or `Checked` (see
  `eng/memorySafetyRules.targets`). They are not a repository-wide ban on unsafe code.
- The `System.Runtime/ref` and `System.Memory/ref` projects opt into memory-safety rules version 2;
  preserve those settings when changing their public API declarations.
- Validate at the public boundary. Internal unsafe code can then rely on those invariants without
  re-checking them, but every assumption must trace back to a check or a type guarantee.

## Managed references (byrefs)

- A `ref T` may point to a local, argument, field, array element, static, or the permitted one-past-end
  position of an array or object. A past-the-end ref is only a sentinel: it may be held and compared,
  but must never be dereferenced.
- Never form a ref beyond that one-past-end position. Compute offsets so every intermediate ref stays
  within `[start, end]`; use `nuint` element offsets with `Unsafe.Add(ref r, offset)` and compare
  offsets rather than moving a ref backwards past the start. Do not rely on an out-of-object ref being
  tracked or updated by the GC.
- `Unsafe.NullRef<T>()` and `Unsafe.IsNullRef` represent "no reference"; never dereference a null ref.
- Span and array data references:
  - `MemoryMarshal.GetReference(span)` returns a ref that may be past-the-end or null for an empty span.
    Do not dereference it without checking length; use it (not `ref span[0]`) to get the start.
  - `MemoryMarshal.GetArrayDataReference(array)` works on empty arrays (pointing where element 0
    would be) and skips the array-variance check. Writing through it to a covariant array (for
    example a `string[]` typed as `object[]`) is type-unsafe; callers that write must ensure the
    array's exact type.
- `ref` to `readonly` data (`in` parameters, `ReadOnlySpan<T>`, `Unsafe.AsRef(in x)`) must not be written
  through. Data from `ReadOnlySpan<T>` may be a literal in read-only memory (`"abc"u8`, RVA statics);
  writing faults or corrupts shared data.

## Reinterpretation

- `Unsafe.As<TFrom, TTo>(ref)`, `MemoryMarshal.Cast`, `MemoryMarshal.AsBytes`, and
  `Unsafe.BitCast` reinterpret bits. The caller guarantees that the target type is valid for every bit
  pattern produced. `bool` must hold only `0`/`1`. Any underlying integer value is a valid enum and any
  16-bit value is a valid `char`, so enum definedness and UTF-16 well-formedness are application-level
  invariants: reinterpretation must preserve them only where the surrounding API promises them.
- `MemoryMarshal.Cast` and `AsBytes` throw for types that contain references. Never reinterpret a
  reference-containing type as non-reference data or vice versa; the GC would misread the memory.
- `Unsafe.As<T>(object)` skips the type check. Use it only when the type is proved by construction
  (for example after a `typeof(T) == typeof(X)` check in generic code) and never on user-controlled
  objects.
- `Unsafe.BitCast<TFrom, TTo>` throws `NotSupportedException` unless both are value types of equal
  size; prefer it to `Unsafe.As` for values.

## Alignment and size

- `Unsafe.Read<T>(void*)`, `Unsafe.Write`, and dereferencing `T*` require natural alignment of `T`.
  Use `Unsafe.ReadUnaligned`/`WriteUnaligned` (or `BinaryPrimitives`) for byte buffers. Some Arm32
  instructions fault on misaligned addresses.
- `MemoryMarshal.Read<T>`/`Write<T>` use unaligned access, reject structs containing managed
  references, and require at least `sizeof(T)` bytes. Their `TryRead`/`TryWrite` variants return
  `false` for short spans; `TryRead` sets its output to `default`, and `TryWrite` leaves the
  destination unchanged.
- `MemoryMarshal.Cast<byte, T>` does not check alignment; the resulting span may be misaligned, so
  element access must tolerate that or the caller must align first.
- Length conversions in `Cast` and byte-count computations can overflow `int` for large spans.
  Compute in `nuint`/`ulong` and check before narrowing.

## Endianness

- Multi-byte reinterpretation reads host byte order. Data with a defined wire or file format uses
  `BinaryPrimitives.Read*/Write*{Little,Big}Endian` or checks `BitConverter.IsLittleEndian`.
- `BinaryPrimitives` reads and writes the specified byte order from byte spans and validates that the
  span contains the required number of bytes; do not assume aligned input or host byte order.

## Pinning and native memory

- Pin with `fixed` for the shortest scope that covers native use. Pointers from `fixed` are invalid
  after the block; do not store them.
- Long-lived pins use the pinned object heap (`GC.AllocateArray<T>(length, pinned: true)`) or
  `GCHandle`; every `GCHandle.Alloc` needs a matching `Free`, including on exception paths.
- `MemoryManager<T>` / `IMemoryOwner<T>` own their memory; `Memory<T>.Pin()` returns a `MemoryHandle`
  that must be disposed.
- `NativeMemory.Alloc`/`AlignedAlloc` must be paired with `Free`/`AlignedFree` respectively.

## Uninitialized memory

- By default, `.NETCoreApp` `.csproj` projects marked `IsNETCoreAppSrc` compile with
  `SkipLocalsInit` (see `src/libraries/Directory.Build.targets`). Treat locals and `stackalloc` buffers
  in those projects as uninitialized. Out-of-band packages (for example,
  `System.Numerics.Tensors`) do not get this default; do not rely on zeroing in either case, since
  code can move between projects. Write before reading, or clear explicitly. `Unsafe.SkipInit` has
  the same obligation.
- Rented `ArrayPool<T>` arrays contain arbitrary prior data and may be longer than requested; slice to
  the requested length and never expose the unused tail.

## stackalloc

- Bound stack allocation using an established local threshold and use a suitable fallback for larger
  inputs:
  ```csharp
  Span<byte> buf = length <= Threshold
      ? stackalloc byte[Threshold]
      : (rented = ArrayPool<byte>.Shared.Rent(length));
  ```
  Slice to `length` and return the rented array in `finally`.
- Never `stackalloc` inside a loop or with an unbounded or user-controlled size.

## Lifetime and aliasing

- A span or ref obtained from a mutable owner (`CollectionsMarshal.AsSpan(list)`,
  `CollectionsMarshal.GetValueRefOrNullRef` on a dictionary) is invalidated by structural changes that
  can replace or move the backing storage (adding, removing, resizing, clearing). Writing elements or
  values through the view is its intended use. Do not change the owner's structure while holding it.
- Returned pooled arrays must not be used after return; clear references (`clearArray: true` or
  `Array.Clear` for reference-containing arrays) when they could retain user objects.
  `clearArray: true` does not guarantee clearing arrays the pool drops; clear explicitly before
  returning if data must be erased regardless of retention.
- When source and destination can overlap, use `Buffer.Memmove`/`Span.CopyTo` (which handle overlap)
  or prove the ranges are disjoint. `Unsafe.CopyBlock` does not handle overlap.

## Review checklist

1. Each unsafe operation has an established invariant: length checked, type proved, alignment known.
2. No `ref` leaves its object; no dereference of past-the-end or null refs; empty inputs handled.
3. Reinterpretation preserves validity of the target type and never crosses reference/non-reference
   data.
4. Unaligned access uses the unaligned APIs; byte order is explicit for formatted data.
5. Pins, handles, native allocations, and rented arrays are released on every path.
6. No reads of uninitialized `stackalloc`, locals, or pooled memory.
7. Overflow-free size arithmetic.
8. Tests reach the boundary cases: empty, length one, lengths around any threshold, and
   `BoundedMemory`-guarded buffers for out-of-bounds access.
