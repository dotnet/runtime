---
applyTo: "src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/**,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Async*.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Awaiter*.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Awaitable*.cs,src/libraries/System.Threading.Tasks.Parallel/**,src/libraries/System.Runtime/tests/System.Threading.Tasks.Tests/**,src/libraries/System.Runtime/tests/System.Threading.Tasks.Extensions.Tests/**,src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/Async*.cs,src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeAsync*.cs,src/tests/async/**,src/coreclr/tools/aot/ILCompiler.ReadyToRun.Tests/TestCases/RuntimeAsync/**"
---

# Tasks — Folder-Specific Guidance

- Load the `tasks` skill.
- Every completion path completes a task or value-task source exactly once, including exceptions and
  cancellation; consider inline continuations when completing under a lock.
- `ManualResetValueTaskSourceCore` does not serialize competing producers. Reserve completion before
  writing payloads and do not access operation state after making a pooled source available for reuse.
- Parallel async-loop shutdown must complete even when disposal or cancellation callbacks throw.
  Preserve external-cancellation precedence rather than applying `WhenAll`'s fault-first rule.
- Single-threaded platform variants (`*.SingleThreading.cs`) must be updated alongside
  multithreaded ones.
- Runtime-async support and behavior vary by runtime and compilation mode. Follow the skill's
  implementation notes and test the mode under review; do not infer a runtime contract from the
  draft spec alone.
