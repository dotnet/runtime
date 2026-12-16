---
applyTo: "src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/**,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Async*.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Awaiter*.cs,src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/*Awaitable*.cs,src/libraries/System.Threading.Tasks.Parallel/**,src/libraries/System.Runtime/tests/System.Threading.Tasks.Tests/**,src/libraries/System.Runtime/tests/System.Threading.Tasks.Extensions.Tests/**,src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/Async*.cs,src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeAsync*.cs,src/tests/async/**,src/coreclr/tools/aot/ILCompiler.ReadyToRun.Tests/TestCases/RuntimeAsync/**"
---

# Tasks — Folder-Specific Guidance

- Load the `tasks` skill.
- Every completion path completes a task or value-task source exactly once, including exceptions and
  cancellation; consider inline continuations when completing under a lock.
- Single-threaded platform variants (`*.SingleThreading.cs`) must be updated alongside
  multithreaded ones.
- Runtime-async support and behavior vary by runtime and compilation mode. Follow the skill's
  implementation notes and test the mode under review; do not infer a runtime contract from the
  draft spec alone.
