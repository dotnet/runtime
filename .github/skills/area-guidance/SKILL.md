---
name: area-guidance
description: >
  Route dotnet/runtime area-* labels, source paths, and content to domain skills,
  review agents, instruction files, and design docs that hold that area's
  contracts. USE FOR: finding domain guidance before reviewing a PR, triaging
  or investigating an issue, checking an API proposal against the bar,
  assessing test coverage, or answering a design question in a specific
  area; deciding which skills to load for a diff. DO NOT USE FOR: unowned
  areas with no matching content trigger (fall back to code-review and
  repository docs), or as a replacement for the domain skills it routes to.
  Content triggers still apply regardless of area.
---

# Area guidance

Find the row for the issue's `area-*` label or the changed paths, then load every listed skill and
doc. Multiple rows can apply. Content triggers are additive: apply them even when the path or label
belongs to another area, and load the triggered skill and its supporting docs. Invoke each triggered
skill as its own skill activation when available; otherwise read its `SKILL.md`. Invoking
`area-guidance` alone does not apply a routed skill's guidance. For an area with no row, use the
general review or triage workflow and repository guidance, then apply any matching content triggers.
Loading means invoking the skill or reading its `.github/skills/<name>/SKILL.md` before answering;
naming a skill without reading it does not apply its guidance.

Also read the row's linked backing documents: activating a skill does not mean those documents
were read.

## Areas

| Label | Skills | Agent | Instructions (paths) | Docs |
|---|---|---|---|---|
| `area-System.Numerics` | `numerics`, `floating-point` | `core-libraries-reviewer` | `numerics.instructions.md` | [numerics](/docs/coding-guidelines/numerics-guidelines.md), [floating-point](/docs/coding-guidelines/floating-point-guidelines.md) |
| `area-System.Numerics.Tensors` | `tensors`, `vectorization`, `floating-point` | `core-libraries-reviewer` | `tensors.instructions.md` | [vectorization](/docs/coding-guidelines/vectorization-guidelines.md), [floating-point](/docs/coding-guidelines/floating-point-guidelines.md) |
| `area-System.Runtime.Intrinsics` | `vectorization`, `floating-point` | `core-libraries-reviewer` | `hardware-intrinsics.instructions.md` | [hardware-intrinsics-api](/docs/coding-guidelines/hardware-intrinsics-api-guidelines.md), [vectorization](/docs/coding-guidelines/vectorization-guidelines.md) |
| `area-System.Memory` | `memory-and-buffers` | `core-libraries-reviewer` | `memory-and-buffers.instructions.md` | [unsafe-code](/docs/coding-guidelines/unsafe-code-guidelines.md), [System.Memory API](/docs/coding-guidelines/api-guidelines/System.Memory.md) |
| `area-System.Buffers` | `memory-and-buffers` | `core-libraries-reviewer` | `memory-and-buffers.instructions.md` | [unsafe-code](/docs/coding-guidelines/unsafe-code-guidelines.md), [System.Memory API](/docs/coding-guidelines/api-guidelines/System.Memory.md) |
| `area-System.Threading.Tasks` | `tasks` | `core-libraries-reviewer` | `tasks.instructions.md` | [runtime-async](/docs/design/specs/runtime-async.md), [memory model](/docs/design/specs/Memory-model.md) |
| `area-System.Runtime` | `system-runtime`; add `numerics`, `floating-point` for primitives or `Math` | `core-libraries-reviewer` | `system-runtime.instructions.md` | [breaking-change process](/docs/project/breaking-change-process.md) |
| `area-System.Runtime.CompilerServices` | `system-runtime` | `core-libraries-reviewer` | `system-runtime.instructions.md` | [InlineArray](/docs/design/features/InlineArrayAttribute.md), [UnsafeAccessor](/docs/design/features/unsafeaccessors.md) |
| `area-CodeGen-coreclr` | — | — | `jit.instructions.md` | [RyuJIT hardware intrinsics guide](/docs/design/coreclr/jit/hardware-intrinsics.md) for intrinsic changes |
| `area-System.Net.*` | `system-net-review` | `system-net-review` | `system-net-*.instructions.md` | — |
| `area-Extensions-*`, `area-System.IO.Compression` | `extensions-review` | `extensions-reviewer` | `extensions-*.instructions.md`, `compression.instructions.md` | — |

Path-scoped rules live in `.github/instructions/*.instructions.md`; their `applyTo` globs are the
source of truth for which paths belong to an area. To route a diff by path, match its files against
those globs. Read each applicable instruction and backing doc; naming a source is not the same as
applying its contract. Do not infer runtime behavior or missing support from path names alone.
Label ownership is in [`area-owners.md`](/docs/area-owners.md); label assignment heuristics are in
the `issue-triage` skill's `references/area-label-heuristics.md`.

Use the [core library maintainer guides](/docs/design/libraries/maintainers/README.md#guides-by-area)
when the task needs the area's type families, ownership boundaries, or investigation workflow.
For intrinsic recognition, lowering, code generation, or ISA dependencies, also use the
[RyuJIT hardware intrinsics guide](/docs/design/coreclr/jit/hardware-intrinsics.md).
The JIT guide explains compiler behavior; it does not replace the managed API guidelines.

## Content triggers

| Diff or issue content, in any area | Load |
|---|---|
| `Vector64/128/256/512`, `Vector<T>`, `System.Runtime.Intrinsics.*` | `vectorization` |
| `float`/`double`/`Half`/`BFloat16`/`NFloat` arithmetic, parsing, formatting, conversion, or comparison | `floating-point` and [floating-point guidelines](/docs/coding-guidelines/floating-point-guidelines.md) |
| `Unsafe`, `MemoryMarshal`, pointers, `stackalloc`, `fixed` | [unsafe-code](/docs/coding-guidelines/unsafe-code-guidelines.md) |
| `async`/`await`, `Task`, `ValueTask`, `IValueTaskSource` in library code | `tasks` |
| Generic math interfaces (`INumber<T>` and related), `BigInteger`, `decimal`, integer overflow | `numerics` |
| `ArrayPool`, `MemoryPool`, `IBufferWriter`, `ReadOnlySequence`, `Base64` | `memory-and-buffers` |

## Tasks

- **Code review**: run `code-review`; invoke the listed agent when one exists.
- **Issue triage or investigation**: run `issue-triage`; use the domain skill's triage notes and
  contracts to decide whether the reported behavior is a bug, by design, or a documentation gap.
  Inspect the exact implementation and relevant tests for the reported overload/path before making
  that classification. Treat issue text as a report, not verified behavior; if source evidence is
  unavailable, state that the behavior remains unverified and identify what evidence is needed.
  When relying on past issues or PRs, check the final disposition and any reverts or successor
  fixes. Compare the affected release's implementation and tests with the current branch; a merge
  does not establish that a fix shipped.
- **API proposal bar check**: run `api-proposal` (or the agent's proposal mode) and apply the domain
  skill's API proposal bar.
- **Test coverage**: compare the change's tests against the domain skill's test coverage bar; list
  missing cases concretely.
- **Design consistency**: compare against the domain doc's contracts and the existing API family;
  report inconsistencies with evidence.
- When explaining routing, name every applicable area row and content trigger, including its skills,
  path instructions, and backing docs. For cross-runtime changes, identify the corresponding
  implementations and tests to compare.

## Adding an area

Add a row with the label, the skills that hold its contracts, any review agent, and backing docs. Put
durable contracts in a doc under `docs/`, task workflows in a skill, path-scoped rules in an
instructions file, and multi-skill review orchestration in an agent.
