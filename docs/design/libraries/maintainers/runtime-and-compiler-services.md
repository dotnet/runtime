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
- [Review compiler and runtime contracts together](#review-compiler-and-runtime-contracts-together)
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

## Review compiler and runtime contracts together

Start in [`System.Runtime.CompilerServices`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices).
For async builders and awaiters, see [Tasks and async infrastructure](tasks-and-async.md).

- **Find the interpreter.** `InlineArrayAttribute` participates in a
  [language and runtime layout contract](../../features/InlineArrayAttribute.md).
  `RuntimeHelpers.InitializeArray` has
  [CoreCLR](/src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.CoreCLR.cs)
  and [NativeAOT](/src/coreclr/nativeaot/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.NativeAot.cs)
  implementations. For intrinsics, check the compiler as well as the method body.
- **Check what callers must prove.** `Unsafe` does not validate the requested type, size,
  offset, or lifetime. Verify bounds, alignment where required, and managed reference
  safety, including [GC write barriers](buffers-and-memory.md#terms-and-definitions).
- **Check compatibility.** For proposals, name the consumers of the call or metadata:
  the language compiler, runtime loader, JIT, or AOT compiler. Verify what older toolchains
  do and how already-compiled callers bind. Constraints, attributes, and exceptions can
  matter even for calls not written by hand.
- **Trace binding on the affected runtime.** [Unsafe accessors](../../features/unsafeaccessors.md)
  bind in the [CoreCLR VM](/src/coreclr/vm/unsafeaccessors.cpp) and the
  [shared AOT type system](/src/coreclr/tools/Common/TypeSystem/IL/UnsafeAccessors.cs).
  A successful JIT test does not establish binding after trimming or AOT. For a report on a
  release that shipped Mono, inspect [its binding implementation](/src/mono/mono/metadata/unsafe-accessor.c)
  on that release branch.

## Test at the boundary that changed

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
