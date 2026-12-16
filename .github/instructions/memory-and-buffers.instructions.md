---
applyTo: "src/libraries/System.Private.CoreLib/src/System/Span.cs,src/libraries/System.Private.CoreLib/src/System/ReadOnlySpan.cs,src/libraries/System.Private.CoreLib/src/System/Memory.cs,src/libraries/System.Private.CoreLib/src/System/ReadOnlyMemory.cs,src/libraries/System.Private.CoreLib/src/System/MemoryExtensions*.cs,src/libraries/System.Private.CoreLib/src/System/SpanHelpers*.cs,src/libraries/System.Private.CoreLib/src/System/SearchValues/**,src/libraries/System.Private.CoreLib/src/System/Buffers/**,src/libraries/System.Private.CoreLib/src/System/Text/Ascii*.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/InteropServices/MemoryMarshal.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/Unsafe.cs,src/libraries/System.Memory/**,src/libraries/Common/src/System/Buffers/**,src/libraries/System.Runtime/tests/System.Buffers.Tests/**,src/libraries/System.Runtime/tests/System.Runtime.CompilerServices.Unsafe.Tests/**,src/libraries/System.Runtime/tests/System.Text.Encoding.Tests/Ascii/**,src/libraries/Microsoft.Bcl.Memory/**"
---

# Memory and Buffers — Folder-Specific Guidance

- Load the `memory-and-buffers` skill and follow [`unsafe-code-guidelines.md`](/docs/coding-guidelines/unsafe-code-guidelines.md); load `vectorization` for SIMD loops.
- Every `Unsafe`/`MemoryMarshal` access must be provably in bounds, including for empty inputs; tests use `BoundedMemory` and cover lengths around each vector width.
- Generic `T` fast paths must preserve `T`'s equality semantics; `float`/`double` are not bitwise-equatable.
- For ASCII, manager-backed slices/pins, and shared downlevel decoders, follow the [contract and investigation paths](/docs/design/libraries/maintainers/buffers-and-memory.md); an error result is not proof that preceding unchecked accesses were safe.
