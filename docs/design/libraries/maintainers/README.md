# Core library maintainer guides

Start with [Taking ownership of an area](owning-an-area.md) to set up your build, route work,
and choose what to test. Use the topical guides to understand the public type families,
their goals and relationships, source boundaries, and review and investigation practices.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Guides by area](#guides-by-area)
- [Understand releases and versioning](#understand-releases-and-versioning)
- [Find the implementation that runs](#find-the-implementation-that-runs)
- [Investigate a report](#investigate-a-report)
- [Review a proposal or change](#review-a-proposal-or-change)
- [Check design fit by area](#check-design-fit-by-area)

## Terms and definitions

| Term | Meaning |
|---|---|
| Area | A group of issues and pull requests routed by a GitHub `area-*` label. The [owner list](../../../area-owners.md#areas) identifies who to ask, not which code runs. |
| Assembly | A compiled .NET unit, such as a DLL. A namespace groups type names and can span assemblies. |
| Compile item and linked source | A compile item names an input to the build. Linked source resides elsewhere in the tree but is compiled into the project. |
| Contribution bar | The kinds of changes a library considers, such as new features or only fixes. |
| CoreCLR and NativeAOT | CoreCLR is the runtime that loads intermediate language (IL) and compiles it just in time, optionally starting from ReadyToRun code. NativeAOT compiles a whole application ahead of time into a native executable. They share library sources but can include different implementations. |
| CoreLib | `System.Private.CoreLib`, a runtime implementation detail, not a public contract assembly. It implements public types such as `object` and `string`, which callers compile against through framework reference assemblies such as `System.Runtime`. |
| Facade | An assembly that exposes types by forwarding them to another assembly. A partial facade also defines some types itself. |
| Public API and public contract | The API is the types and members available to callers. The contract is what callers can rely on, including results, exceptions, and side effects. |
| Reference source and implementation assembly | Reference source (usually `ref/`) describes what callers can compile against. The implementation assembly supplies the code they run. |
| Regression | A change that makes previously working behavior fail or otherwise get worse. |
| Reproduction (repro) | The steps and inputs needed to observe a result. |
| Target framework moniker (TFM) | An identifier such as `netstandard2.0` for the framework a project builds against. Packages can supply different code and APIs for different TFMs. |
| Type forward | Assembly metadata that directs a type reference to another assembly. The destination can itself forward the type. |

See the [repository glossary](../../../project/glossary.md) for other runtime and build terms.

## Guides by area

| Guide | Areas | Start with |
|---|---|---|
| [Buffers and memory](buffers-and-memory.md) | `area-System.Buffers`, `area-System.Memory` | [Storage and API relationships](buffers-and-memory.md#storage-and-api-relationships) |
| [Numerics and tensors](numerics-and-tensors.md) | `area-System.Numerics`, `area-System.Numerics.Tensors` | [Numeric type families](numerics-and-tensors.md#numeric-type-families) and [tensor type families](numerics-and-tensors.md#tensor-type-families) |
| [SIMD and hardware intrinsics](simd-and-intrinsics.md) | `area-System.Numerics` vector types, `area-System.Runtime.Intrinsics` | [Distinguish the library contracts](simd-and-intrinsics.md#distinguish-the-library-contracts) |
| [Core runtime libraries and compiler services](runtime-and-compiler-services.md) | `area-System.Runtime`, `area-System.Runtime.CompilerServices` | [Foundations and compiler-service families](runtime-and-compiler-services.md#foundations-and-compiler-service-families) |
| [Tasks and async infrastructure](tasks-and-async.md) | `area-System.Threading.Tasks`, async infrastructure in `area-System.Runtime.CompilerServices` | [Completion and async type relationships](tasks-and-async.md#completion-and-async-type-relationships) |

## Understand releases and versioning

A namespace, an assembly, a NuGet package, and a .NET release are different things. Do not
infer when an API is available from its namespace or from the version of the repository alone.

| What changes | How to determine availability and compatibility |
|---|---|
| .NET release and shared framework | A reference assembly in the targeting pack determines what a caller can compile against; the runtime pack supplies the implementation. A new API in the next release does not automatically appear on an older installed runtime. The [packaging guide](../../../coding-guidelines/libraries-packaging.md#netcoreapp-shared-framework) explains what ships in the shared framework. |
| NuGet package | A package version selects a set of assets. The consuming target framework and NuGet asset selection determine the applicable reference and implementation; different targets can expose different APIs or use different code. Inspect the package and its project conditions instead of assuming package version equals assembly version or installed runtime version. |
| Assembly identity | An assembly's name and version participate in binding, but do not by themselves tell you the package version or the full API surface. A facade or type forward can preserve a public type reference while its implementation resides elsewhere. Check the target's reference and runtime assets rather than treating a private assembly name as the public API identity. |
| Public API and behavior | Once shipped, callers can depend on signatures and observable behavior. Additions go through [API review](../../../project/api-review-process.md); changes to existing surface or behavior require a [compatibility assessment](../../../coding-guidelines/breaking-change-rules.md). Source location and private implementation assemblies are not public contracts. |
| Servicing | A release branch is a separate shipped baseline. A change on `main` does not fix that release until an approved backport ships. Check impact, release-specific code and tests, and whether a shared framework or package needs servicing; follow the [servicing process](../../../project/library-servicing.md). |

For example, [`System.Numerics.Tensors` is packable](/src/libraries/System.Numerics.Tensors/src/System.Numerics.Tensors.csproj)
and has different .NET and older-target assets. Compare its
[reference project](/src/libraries/System.Numerics.Tensors/ref/System.Numerics.Tensors.csproj)
with its implementation project before deciding whether an API or fix applies to a reported
target. [Package baseline validation](../../../coding-guidelines/project-guidelines.md#packable-projects)
can detect API incompatibilities; it does not establish behavioral compatibility.

For a version-specific report, capture the app's target framework, installed runtime,
deployment mode, and any package version. Then compare the appropriate release branch's
reference and project files with the selected assets. A package update may change the
implementation used by an older target without changing that target's framework;
conversely, a new runtime or package is not proof that the app compiled against a new API.

To trace the version actually used:

1. **Find the compile assets.** For a `PackageReference` project, inspect the target,
   resolved package version, and selected compile assets in `obj/project.assets.json`.
   A .NET Framework project using `packages.config` instead needs its package list and
   project references inspected. For a shared-framework API, inspect the targeting pack
   as well. Compare the selected reference with the release branch's `ref` project and
   conditional files.
2. **Find the runtime assets.** For modern .NET, inspect the app's `.deps.json`, runtime configuration and
   deployment output, then confirm the loaded assembly path in the running process when
   possible. Framework-dependent apps can load from an installed shared framework;
   self-contained deployments carry their own runtime assets. Single-file and NativeAOT
   deployments need their own inspection because an assembly may not have a normal file path.
   The requested framework version can differ from the selected version due to
   [roll-forward](../../features/framework-version-resolution.md).
   The [host resolution design](../../features/assembly-conflict-resolution.md) explains
   dependency and framework selection.
   For .NET Framework, inspect the deployed application files, applicable global assembly
   cache entries, and application configuration, including binding redirects. Its
   [strong-name binding policy](../../../project/strong-name-signing.md)
   differs from modern .NET; do not assume `.deps.json` or modern roll-forward applies.
3. **Distinguish versions.** For a managed DLL on disk, PowerShell can read its assembly
   identity with `[Reflection.AssemblyName]::GetAssemblyName($path).FullName` and its file
   version with `[Diagnostics.FileVersionInfo]::GetVersionInfo($path).FileVersion`. Neither
   is necessarily the NuGet package version. Check the release's
   [`eng/Versions.props`](/eng/Versions.props) and project overrides rather than assuming
   every version changes on each patch.
4. **Decide where a fix must ship.** A framework-dependent consumer needs the fixed shared
   framework or applicable package asset; a self-contained consumer must redeploy with
   fixed runtime assets. For a separately distributed package, validate the built package
   on affected targets and identify the version consumers must install. Backport and
   approval are governed by the [servicing process](../../../project/library-servicing.md),
   not by the presence of the fix on `main`.

## Find the implementation that runs

1. Find the public declaration in the reference source. Editing it alone does not change behavior.
2. Read the implementation project (`.csproj`) and its imports. Follow compile items that point
   to source elsewhere instead of assuming there is a separate implementation.
3. Follow type forwards. For example, `System.Memory` implements `ReadOnlySequence<T>`.
   Its [reference assembly forwards `Span<T>`](/src/libraries/System.Memory/ref/System.Memory.Forwards.cs)
   to the public declaration in [`System.Runtime`](/src/libraries/System.Runtime/ref/System.Runtime.cs).
   The [implementation](/src/libraries/System.Private.CoreLib/src/System/Span.cs) is in CoreLib.
4. Confirm the target framework, operating system, architecture, and compilation mode. Each
   can change what code gets built or run.

## Investigate a report

- **Capture:** Record the smallest reproduction, expected and actual results, runtime
  version, platform, and relevant settings. Compare versions in the same environment.
- **Confirm:** Separate the symptom from your explanation. Check that the reported configuration
  builds the suspected implementation and that the reproduction reaches it.
- **Use history carefully:** When an older issue or review drives a decision, read its final
  disposition and follow reverts or successor fixes. Compare the public contract, merged source,
  and tests on the affected release and current branch. Early API snapshots and review suggestions
  can be superseded; a closed issue or merged PR is not proof that a fix shipped.
- **Test the contract:** A `Span<T>.CopyTo` test using two arrays cannot establish correctness
  for copies within one array. Assert results callers can observe, not a choice of temporary buffer.
- **Route:** Use the [issue guide](../../../project/issue-guide.md) to identify the owner and
  decide what evidence they need.

## Review a proposal or change

| Decision | Check |
|---|---|
| Does it belong in this area? | Apply the library README's [contribution bar](/src/libraries/README.md#contribution-bar), or start with the repository's assumed bars if none is declared. Use the [area scope checks](#check-design-fit-by-area) and confirm unclear direction with the area lead. |
| Should we pursue it? | Before queuing review, [weigh impact, capacity, and alternatives](owning-an-area.md#decide-what-to-keep-open). A useful API may belong in a community package rather than the core libraries. |
| Does the design fit? | Follow the [Framework Design Guidelines](../../../coding-guidelines/framework-design-guidelines-digest.md). Compare the proposed types, names, signatures, overloads, and behavior with related APIs so callers can apply what they already know. Explain any intentional differences. |
| Is it ready for review? | Require a real scenario, alternatives using existing APIs, declarations, usage examples, and observable edge cases. `api-ready-for-review` queues the proposal for [API review](../../../project/api-review-process.md). |
| Is it approved? | `api-approved` records approval; verify that the addition matches the final approved shape, not just the label or an earlier issue-body snapshot. A prototype can inform review; submit the new public API upstream only after approval. |

- For changes to existing behavior, including correctness fixes, check related types and overloads
  for compatibility and follow the [breaking change rules](../../../coding-guidelines/breaking-change-rules.md).
- For approved additions, follow the
  [API implementation guidelines](../../../coding-guidelines/adding-api-guidelines.md) and
  [reference-source workflow](../../../coding-guidelines/updating-ref-source.md).

## Check design fit by area

These are lasting design goals, not release commitments. Check current milestones, active
design issues, and [API review decisions](../../../project/api-review-process.md#api-review-notes).
Ask the area lead to resolve unclear scope or priority before sponsoring a proposal. The
API review process approves the public design; a contribution bar only says what to consider.

| Area | What to favor and what to check |
|---|---|
| `System.Buffers` | Favor reusable buffering, pooling, and binary data APIs. Fit existing acquire/release and request/advance patterns; define what is written or retained on failure. Keep protocol-specific handling with the protocol. |
| `System.Memory` | Favor safe views and operations that avoid unnecessary copies. Choose read-only or writable spans for immediate access, and memory for access retained beyond the call. Avoid redundant overloads for values that already convert to the chosen parameter type. |
| `System.Numerics` | Preserve consistent arithmetic across formats. Compare the relevant primitive types, `Math`/`MathF`, and generic math interfaces. Specify rounding, overflow, and special values. Interface placement balances the mathematical contract with reach from intended generic contexts; callers still use narrowly sufficient constraints. |
| `System.Numerics.Tensors` | Use `TensorPrimitives` for operations over flat spans and the tensor types for shape-aware operations. Match the [layout rules](numerics-and-tensors.md#span-kernels-and-shaped-operations), even when another library such as NumPy makes a different choice. |
| `System.Runtime` | Favor fundamental types and broadly useful contracts. Check the owning area before adding to a type in `System`. Keep implementation details, such as a helper's location in CoreLib, out of the public contract. |
| `System.Runtime.Intrinsics` | Prefer portable vector APIs when behavior is portable. For an API specific to an instruction set, match the instruction and its support group. Compare relevant vector widths and element types without adding overloads solely for symmetry. |
| `System.Threading.Tasks` | Favor general-purpose completion, cancellation, and composition. Use `Task` as the default; justify `ValueTask` with measured benefit and a lifetime callers can honor. Keep application-specific scheduling or orchestration policy outside these primitives. |
| `System.Runtime.CompilerServices` | Identify what consumes the API: a language compiler, the runtime, or low-level library code. Match existing attributes and helpers, and account for older tools and already-compiled callers. Don't turn a runtime implementation hook into a public dependency for convenience. |
