# Taking ownership of a core library area

An area owner routes reports, reviews changes, sponsors proposals, and makes release
recommendations. You do not have to implement every fix or decide for another component.
Use the [area map](README.md#guides-by-area) for technical guides and the
[owner list](../../../area-owners.md) for leads, experts, and platform contacts.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Set up your working view](#set-up-your-working-view)
- [Establish a build and test baseline](#establish-a-build-and-test-baseline)
- [Keep the area moving](#keep-the-area-moving)
- [Decide what to keep open](#decide-what-to-keep-open)
- [Work through a new report](#work-through-a-new-report)
- [Choose validation by what changed](#choose-validation-by-what-changed)

## Terms and definitions

| Term | Meaning |
|---|---|
| Area | A group of related work tracked under a GitHub label such as `area-System.Memory`. |
| Backlog | Open issues tracking work the area would take, even if it is not scheduled for a release. |
| Backport | Applying a change from a newer branch to an older release branch. |
| Baseline and regression test | A baseline is a known build or result for comparison. A regression test reproduces behavior that fails without the fix. |
| In-box and out-of-band | An in-box library ships in the .NET shared framework. Out-of-band delivery ships a library separately as a NuGet package. |
| PR and CI | A pull request (PR) proposes changes. Continuous integration (CI) runs automated builds and tests. |
| SDK and testhost | The .NET software development kit (SDK) supplies build tools. The repository testhost is the built runtime and library layout the tests load; it is not the installed SDK. |
| Servicing | Updating a shipped release. |
| `untriaged` | The GitHub label for an issue that still needs an initial decision from its area. |

See also the [shared library terms](README.md#terms-and-definitions).

## Set up your working view

1. **Confirm scope and access:** Find the area lead, other reviewers, and platform contacts
   in the [owner list](../../../area-owners.md#areas). Confirm you can manage issue labels
   and milestones. If you cannot merge, agree who will land approved changes with you.
   The [PR guide](../../../workflow/ci/pr-guide.md#contributing-rules) explains write access
   and who can request it.
2. **Build:** Follow the [machine requirements](../../../workflow/README.md#introduction)
   and use the SDK selected by [`global.json`](/global.json). Establish the baseline below.
3. **Subscribe:** Follow [area notifications](../../../infra/automation.md#notifications)
   to update `mentionees`. Editing the owner list does not subscribe you.
4. **Track existing work:** Save searches for open issues, open PRs, and issues needing an
   initial decision. Start with
   `repo:dotnet/runtime is:issue is:open label:area-System.Memory label:untriaged`.
   Remove `label:untriaged` for all open issues; then change `is:issue` to `is:pr` for open PRs.
5. **Find the current priorities:** Check the area's issues in the current release milestone,
   open PRs, and recent proposal decisions. Confirm commitments and unresolved scope with
   the area lead. Record decisions on the relevant issues so contributors know what to work on.
6. **Learn the surface and its consumers:** Read the type-family and design-goal sections
   of the topical guide. Identify the reference source, implementation projects, supported
   targets, tests, and dependent areas. Read an accepted proposal and a recent consequential
   fix to see the decisions and compatibility evidence the area expects.

## Establish a build and test baseline

Build and run a test for the area you own, rather than treating a test from another area
as evidence for yours. From a clean checkout of `main`, the following Windows command builds
Release CoreCLR and Debug libraries (the default). On Unix use `./build.sh`. Stop if the
build fails; a test against an older testhost is not a baseline.

```powershell
.\build.cmd -subset clr+libs -rc Release
```

1. Select an existing test project and a meaningful case from your topical guide. Follow
   the [library test instructions](../../../workflow/testing/libraries/testing.md) to run it.
2. Trace the public API through the project to the implementation that test exercises.
   For CoreLib edits, rebuild CoreLib and refresh the testhost using the
   [build guide](../../../workflow/building/libraries/README.md#iterating-on-systemprivatecorelib-changes);
   rebuilding only the test project does not update the runtime implementation.
3. Confirm the named case ran and passed in the fresh
   [test log](../../../workflow/testing/libraries/testing.md#viewing-xunit-logs).
   A skipped test or empty filter is not evidence. Record the target and configuration.

One case establishes that the local workflow works, not coverage of the area. When fixing
a regression, compare the affected configuration on failing and fixed builds.

## Keep the area moving

- **Issue intake:** Use one area label and request cross-component review when needed.
  Remove `untriaged` after making the initial decision. When transferring to a different area,
  add it back and hand off the reproduction, configuration, and evidence for the new owner.
  Follow [issue triage](../../../project/issue-guide.md) and
  [PR and issue management](../../../issues-pr-management.md). Use
  [private reporting](/SECURITY.md) for suspected security issues.
- **Backlog:** Use the same criteria to [triage new issues and revisit open ones](#decide-what-to-keep-open).
  Use `help wanted` for well-scoped changes the area would accept. Give contributors a
  starting point, acceptance criteria, and a test location.
- **PRs and CI:** Accept, request a concrete revision, bring in another reviewer, or close
  with a reason. [Identify the failing configuration](../../../workflow/ci/triaging-failures.md).
  Fix regressions in the PR; use [Build Analysis and Known Build Errors](../../../workflow/ci/failure-analysis.md)
  for unrelated failures. A known failure does not establish coverage. Before landing a PR,
  confirm the required approval, resolved objections, and [current CI results](../../../workflow/ci/pr-guide.md#merging-pull-requests).
- **API proposals:** Check fit with the area's goals and existing APIs before assessing
  [review readiness](README.md#review-a-proposal-or-change). Help resolve open behavior questions
  and verify the implementation against the approved contract. Approval is not a release commitment.
- **Direction:** Periodically review recurring customer problems, compatibility and performance
  risks, and dependencies with adjacent areas. Identify a small set of work the area can
  realistically maintain, document goals and tradeoffs on the relevant issues, and revisit
  priorities when evidence or capacity changes. Do not equate activity or an open issue count
  with customer impact.
- **Release and servicing:** Revisit regressions, dependencies, and milestones before release.
  For a backport, take a minimal fix, regression evidence, and the affected release and
  deployment model to the lead. Weigh customer impact and workarounds against risk to shipped code.
  Follow [servicing approval and package validation](../../../project/library-servicing.md).

## Decide what to keep open

- **Weigh impact and capacity.** A useful idea is not necessarily work the area will get to.
  Weigh affected users and versions, the public contract, workarounds, and fix risk against
  competing priorities. Consider who could implement the change and whether maintainers can
  realistically review, test, and support it. A contributor can write the change, but the
  area still owns it after merge.
- **Keep work you would take.** Lack of a release slot alone is not a reason to close actionable
  work the area would accept. For deferred work, record what would change its priority, such as
  stronger evidence of impact, an unblocked dependency, or available capacity.
- **Close work you don't expect to take.** Explain when an issue is too low a priority to
  pursue in the foreseeable future or the benefit doesn't justify adding it to the core
  libraries. If existing public APIs can support the idea, point to a suitable
  community-maintained NuGet package or suggest shipping one outside `dotnet/runtime`.

For example, for a `Span<T>.CopyTo` overload that takes a destination offset, start with
`source.CopyTo(destination.Slice(offset))`. It already copies into a range of the destination,
including when the ranges overlap. If the proposal only saves the caller from writing `Slice`,
explain why that doesn't justify a new public contract; suggest a helper or a community package.

## Work through a new report

Suppose a copy corrupts data after an update, but only on one architecture.

1. **Reproduce:** Ask for both outputs and the version and architecture. Reduce the input
   without removing overlap. Compare against a known-good version; record missing evidence
   if you cannot yet establish a regression.
2. **Locate:** String and tensor callers may share a helper. Confirm with a trace or a test
   before grouping reports or accepting a diagnosis from a tool or reviewer.
3. **Decide:** Prioritize shipped corruption without a workaround. Hand off the failing case,
   affected versions, responsible layer, and next check. Fix the shared helper on `main`
   if it owns the failure; track a smaller backport if necessary.

## Choose validation by what changed

Start with a focused test of what the caller can rely on. Add the configurations below
that can change which code runs or what it does; do not run every combination by default.

| Changed boundary | Evidence to obtain |
|---|---|
| Managed implementation or shared CoreLib helper | Check included source and callers. Add configurations for differences such as single-threaded waits, OS-specific calls, and 32-bit arithmetic. Use a runtime test for services such as type loading. |
| [Reference declaration or type forward](README.md#find-the-implementation-that-runs) | Build a caller against the reference for each affected target and run it with the corresponding implementation. Inspection at runtime alone misses what callers can compile against. |
| [Compiler services](runtime-and-compiler-services.md) or [runtime async](tasks-and-async.md#follow-the-layers) | Use a compiler-generated call or declaration that distinguishes the behavior. Confirm the async mode used and check NativeAOT separately from just-in-time compilation. |
| [Portable vectors or processor-specific intrinsics](simd-and-intrinsics.md) | Check types and results with and without acceleration on affected architectures. Confirm the intended `IsSupported` branch ran and test the unsupported case separately. |
| Out-of-band package | Use the locally built package in an app targeting the affected framework. For example, .NET Framework tensor tests use the portable implementation; current .NET tests do not. |

- **Close coverage gaps:** Check [which CI jobs run](../../../workflow/ci/pipelines-overview.md#pipelines-used-in-dotnetruntime).
  For missing configurations, use an optional job or a focused reproduction. A skipped
  case, different TFM, or unexercised branch does not count.
- **Record evidence:** Keep the revision, runtime, architecture, TFM, feature settings,
  and result together.
- **Measure performance:** Compare with unchanged code using equivalent inputs and build
  settings. Check for regressions outside the optimized path; see the
  [performance guidelines](../../../project/performance-guidelines.md).
