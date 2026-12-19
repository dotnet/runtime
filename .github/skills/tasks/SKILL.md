---
name: tasks
description: >
  Conventions for Task, Task<T>, ValueTask, IValueTaskSource,
  ManualResetValueTaskSourceCore, TaskCompletionSource, TaskScheduler,
  TaskFactory, ConfigureAwait/ConfigureAwaitOptions, async method builders,
  Parallel, and runtime-async library support in dotnet/runtime. USE FOR:
  reviewing or writing code in area-System.Threading.Tasks, triaging async cancellation
  and unobserved exceptions, reviewing async code for deadlocks, lost exceptions, or ValueTask misuse,
  Task-related API proposals, investigating hangs, and test coverage
  for async APIs. DO NOT USE FOR: Channels (area-System.Threading.Channels),
  Dataflow, low-level threading primitives (area-System.Threading), or JIT/VM
  runtime-async codegen.
---

# Tasks and async

The general guidance for consuming tasks, context flow, and cancellation lives in the official
documentation. **Read it first** and defer to it for anything not specific to this repo:

- [Consuming the Task-based Asynchronous Pattern](https://learn.microsoft.com/dotnet/standard/asynchronous-programming-patterns/consuming-the-task-based-asynchronous-pattern)
- [ExecutionContext and SynchronizationContext](https://learn.microsoft.com/dotnet/standard/asynchronous-programming-patterns/executioncontext-synchronizationcontext)
- [Cancel non-cancelable async operations](https://learn.microsoft.com/dotnet/standard/asynchronous-programming-patterns/cancel-non-cancelable-async-operations)

This skill covers implementing and reviewing the task infrastructure and library async code here.

## Scope

| Code | Location |
|---|---|
| `Task`, `Task<T>`, `ValueTask`, `TaskCompletionSource`, `TaskFactory`, `TaskScheduler`, `ConcurrentExclusiveSchedulerPair`, `ConfigureAwaitOptions`, `TaskAsyncEnumerableExtensions` | `src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/` |
| `IValueTaskSource`, `ManualResetValueTaskSourceCore` | `.../Threading/Tasks/Sources/` |
| Awaiters, `Async*MethodBuilder`, `PoolingAsyncValueTaskMethodBuilder`, `AsyncMethodBuilderCore`, `AsyncHelpers` | `src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/` |
| `Parallel`, `Parallel.ForEachAsync` | `src/libraries/System.Threading.Tasks.Parallel/` |

CoreCLR runtime-async helpers and continuations:
- `src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/Async*.cs`
- `src/coreclr/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeAsync*.cs`

Tests:
- `src/libraries/System.Runtime/tests/System.Threading.Tasks.Tests/` (`Task/`, `TaskFactory/`,
  `TaskScheduler/`, `System.Runtime.CompilerServices/`).
- Runtime-async library tests: `System.Runtime.CompilerServices/RuntimeAsyncTests.cs` in the
  `System.Threading.Tasks.Tests` project.
- `src/libraries/System.Runtime/tests/System.Threading.Tasks.Extensions.Tests/` (`ValueTask`,
  `ManualResetValueTaskSourceCore`, builders).
- `src/libraries/System.Threading.Tasks.Parallel/tests/`.
- CoreCLR runtime-async tests are under `src/tests/async/`; ReadyToRun tests are under
  `src/coreclr/tools/aot/ILCompiler.ReadyToRun.Tests/TestCases/RuntimeAsync/`.

Runtime-async is a method-level feature marked with `MethodImplOptions.Async`, distinct from the
C#-generated async state machine. See the
[runtime-async spec draft](/docs/design/specs/runtime-async.md) and
[`botr/runtime-async-codegen.md`](/docs/design/coreclr/botr/runtime-async-codegen.md).
CoreCLR has JIT and interpreter implementation paths. NativeAOT has async method variants, thunks, and continuation support via shared AOT compiler/runtime. ReadyToRun emits
async variants.
ReadyToRun tests enable the test-harness `runtime-async` feature; that is not evidence of a
user-facing runtime switch.
Verify the exact runtime and compilation mode under review; do not assume cross-runtime parity. The
linked spec is a draft: use implementation and tests for current behavior rather than treating
unimplemented text as a contract. The draft requires by-ref-like locals to be
cleared at every potential suspension, including synchronous completion; verify that behavior in
each implementation path (JIT and interpreter) under review. Memory ordering:
[`specs/Memory-model.md`](/docs/design/specs/Memory-model.md).

## Contracts

- A `Task` transitions to a final state exactly once. `TaskCompletionSource.TrySet*` supports
  competing completion attempts; `Set*` throws `InvalidOperationException` if completion already
  won.
- `TaskCompletionSource.SetFromTask` / `TrySetFromTask` transfer a **completed** task's outcome,
  including the generic result, all fault dispatch information, or cancellation information.
  They reject an incomplete source; they do not register a continuation. Reuse them when
  forwarding a completed outcome rather than reducing multiple faults to the one seen by `await`.
- Continuations may run synchronously on the completing thread. Code that completes a task while
  holding a lock or on a latency-sensitive thread uses
  `TaskCreationOptions.RunContinuationsAsynchronously` (or
  `ManualResetValueTaskSourceCore.RunContinuationsAsynchronously`).
  When a task with several continuations completes and inlining is allowed, `ContinueWith`
  continuations without `ExecuteSynchronously` are queued first, internal completion actions run
  inline, and only the first `await` continuation runs inline; later ones are queued. Do not assume
  every awaiter resumes on the completing thread.
- Ordinary async-method awaits flow `ExecutionContext`. By default, awaiters capture a non-default
  `SynchronizationContext`, or otherwise a non-default `TaskScheduler.Current`;
  `ConfigureAwait(false)` suppresses that scheduling-context capture, not `ExecutionContext` flow.
  In library code, this avoids unnecessary context hops and the common sync-over-async deadlock
  where a caller blocks the context needed by the continuation. Capture a context only when the
  continuation requires it. `Task.Yield` captures its scheduling context and has no
  `ConfigureAwait` option. `ExecutionContext` changes made inside an async method, including
  `AsyncLocal<T>` sets, do not flow back to its caller. In an async iterator, each `MoveNextAsync`
  restores the consumer's context on return, so a value set before `yield return` is not visible to
  the consumer.
- When reviewing a library await that lacks `ConfigureAwait(false)`, state both relevant reasons:
  avoiding unnecessary context hops and avoiding the common deadlock when a caller blocks a
  single-threaded context needed by the continuation. Do not prescribe a different overload based
  only on a `byte[]` buffer: it can implicitly convert to `Memory<byte>` for `Stream.ReadAsync`.
- `ConfigureAwaitOptions`: `None`, `ContinueOnCapturedContext`, `SuppressThrowing`, `ForceYielding`.
  `None` is equivalent to `ConfigureAwait(false)`;
  `ContinueOnCapturedContext` requests the same capture as `ConfigureAwait(true)`;
  `SuppressThrowing` suppresses fault/cancellation rethrow for non-generic `Task` only; and
  `ForceYielding` prevents an already-completed task from completing the await synchronously.
  Unknown flags throw `ArgumentOutOfRangeException`; `Task<TResult>.ConfigureAwait` rejects
  `SuppressThrowing`.
- `ValueTask`/`ValueTask<T>` should normally be consumed once: retrieve the result once and do not
  register multiple continuations. Repeated consumption may work for task-backed values but is not
  safe for `IValueTaskSource`-backed values. To cache, combine, or consume multiple times, convert
  once with `AsTask()` and reuse that task. Do not read `.Result` or call
  `GetAwaiter().GetResult()` before completion.
- A reusable `IValueTaskSource` uses its opaque token to identify the operation and should reject
  stale tokens consistently in `GetStatus`, `OnCompleted`, and `GetResult`.
  `ManualResetValueTaskSourceCore` validates tokens; reset it only after the prior operation has
  been consumed. It does not arbitrate multiple producers: reserve completion ownership before
  writing a result or error when cancellation can race with success. Snapshot data needed by
  `GetResult` before releasing the source for reuse; signaling can run a consumer inline and
  allow the source to be recycled before the producer returns.
- Faulted tasks whose exceptions are never observed can raise
  `TaskScheduler.UnobservedTaskException` from the finalizable exception holder after the task
  becomes unreachable; timing depends on GC and finalization. The process is not terminated by
  default. Current .NET does not implement .NET Framework's `ThrowUnobservedTaskExceptions`
  escalation switch; the event notification does not itself mark the exception observed.
  `SetObserved()` explicitly marks it, while the default lack of escalation does not. The event is
  raised only after collection/finalization, so its absence before process exit does not rule out an
  unobserved task fault. Exceptions thrown by a `ContinueWith` delegate fault the returned
  continuation task; they do not escape as unhandled exceptions. Exceptions thrown by an event
  handler or `async void` method can escape task fault tracking and terminate the process. `Wait()`
  and `.Result` throw `AggregateException`; `await` and `GetAwaiter().GetResult()` rethrow the
  underlying exception, which can terminate the process if it is unhandled. If a process exits near
  an unobserved task fault, also investigate explicit termination such as `Environment.Exit` or
  `Environment.FailFast`, and request a repro or crash/exit evidence instead of attributing the exit
  to the unobserved fault. Fire-and-forget code must observe or otherwise handle exceptions.
- Cancellation state depends on how the task was produced:
  - Async methods (`Async*MethodBuilder`): any `OperationCanceledException` escaping the method
    completes the task as `Canceled`, regardless of token.
  - Runtime-async methods also map an escaping `OperationCanceledException` to a canceled
    `Task`/`ValueTask`.
  - An `OperationCanceledException` thrown directly by a `Task.Run(Action)`/`Task.Run(Func<T>)` or
    `StartNew` delegate cancels its task only when the exception token equals the task's token and
    that token is signaled; otherwise the task faults (`Task.HandleException`). Task-returning
    `Task.Run` overloads unwrap with OCE detection: an OCE thrown directly by the delegate cancels the
    returned task regardless of its token. A pre-canceled task token can prevent the delegate from
    running.
  - For a `Func<Task>` delegate that returns an inner task, `Task.Run` unwraps and adopts the inner
    outcome; `StartNew` returns `Task<Task>` unless `Unwrap()` is called.
  - `TaskCompletionSource.SetCanceled(token)` records the token; awaiting throws
    `TaskCanceledException` carrying it.
- For a faulted task, `await` rethrows the first exception unwrapped with its original stack;
  `Wait()`/`.Result` throw `AggregateException`; `GetAwaiter().GetResult()` throws unwrapped.
  `task.Exception` holds all fault exceptions. A canceled task instead propagates cancellation.
- `async void` methods have no task: an unhandled exception is posted to the captured
  `SynchronizationContext`, or queued as an unhandled thread-pool exception when there is no
  context. It is not propagated to the caller; if uncaught, the exception can terminate the process.
- Combinators:
  - `WhenAll` faults if any input faults (all inner exceptions on `Exception`), otherwise is
    canceled if any input is canceled; an empty input returns a completed task. Generic results
    are in input order, not completion order. The non-generic singleton fast path can return the
    source task itself; it still rejects a null element synchronously.
  - `WhenAny` returns the first completed task and never faults or cancels itself; the caller awaits
    the returned task to observe its outcome. Losing tasks keep running.
  - `WhenEach` yields each supplied task as it completes, in unspecified order. It yields the tasks
    themselves, so callers must observe each task's outcome. It supports only one enumeration;
    canceling enumeration does not cancel the supplied tasks.
  - `WaitAsync(timeout, token)` completes with `TimeoutException` or `Canceled` without stopping the
    underlying operation; cancellation uses the supplied token, and an already-completed task is
    returned directly.
  - Prefer `WaitAsync` over `WhenAny`-based `WithCancellation` helpers on .NET 6+ when the outcome
    contract matches. Replacing a race against `Task.Delay` is not always behavior-preserving:
    `WhenAny` yields the winner, while `WaitAsync` throws on timeout or rethrows the source fault
    when awaited. The abandoned operation's completion and resources remain the caller's responsibility.
- `Task.Run` uses `TaskScheduler.Default` and `TaskCreationOptions.DenyChildAttach`; async overloads
  unwrap the returned task. `TaskFactory.StartNew` defaults to `TaskScheduler.Current` and does not
  unwrap an async delegate unless the caller uses `Unwrap()`. `AttachedToParent` children of a task
  with `DenyChildAttach` are detached.
- `LongRunning` is a scheduler hint. `ThreadPoolTaskScheduler` uses a dedicated thread for it when
  multithreading is supported; an async delegate typically returns at its first incomplete await, so
  the hint does not dedicate a thread for the rest of the operation.
- `Parallel.For`/`ForEach` default to `MaxDegreeOfParallelism == -1` (no explicit maximum; execution
  is scheduled by the selected scheduler);
  `Parallel.ForEachAsync`/`ForAsync` use `ParallelOptions.EffectiveMaxConcurrencyLevel`: a finite
  scheduler `MaximumConcurrencyLevel` caps `MaxDegreeOfParallelism` (or replaces `-1`), and a
  remaining `-1` becomes `Environment.ProcessorCount`. Synchronous `Parallel`
  methods aggregate body exceptions; when they terminate due to cancellation, they throw
  `OperationCanceledException`. `ForEachAsync`/`ForAsync` report failures and cancellation through
  their returned task. Unlike `WhenAll`, their external cancellation token takes priority over
  recorded faults. An `OperationCanceledException` from a body does not by itself make their
  returned task canceled when that external token is not canceled.
  Follow [parallel worker shutdown](/docs/design/libraries/maintainers/tasks-and-async.md#parallel-worker-shutdown)
  before changing enumeration, worker accounting, or cancellation cleanup.

## Review checklist

1. No sync-over-async (`.Result`, `.Wait()`, `GetAwaiter().GetResult()`) on paths that can run
   under a single-threaded `SynchronizationContext` or a bounded scheduler.
2. `ConfigureAwait(false)` on library awaits; captured context only where required.
3. Every exit path completes the `TaskCompletionSource`/value-task source exactly once, including
   exceptions and cancellation.
4. Inline continuation risk considered where a task is completed under a lock.
5. `ValueTask` results consumed once; pooled sources reset only after the consumer's `GetResult`.
6. `CancellationTokenRegistration`s disposed; no leaked registrations on long-lived tokens.
7. Hot paths avoid allocations: cached completed tasks (`Task.CompletedTask`, `Task.FromResult`,
   internal `TaskCache`), `ValueTask` for frequently synchronous completion. `Task.FromResult` can
   return shared instances (for example, for null results, `bool` results, and small `int` results).
   Never rely on its reference identity, uniqueness, or per-call state.
8. Shared state touched by continuations follows the memory model (`Volatile`, `Interlocked`).
9. Changes to builders or awaiters preserve debugger, `TplEventSource`, and async-causality hooks.
10. Public async APIs validate arguments synchronously in a non-async wrapper when their contract
    requires call-time exceptions, and delegate to an async core; exceptions thrown in an `async`
    body are captured in its returned task. Cancellable operations accept and propagate a
    `CancellationToken` when consistent with the API family.

## Test coverage bar

- Tests for each production mode the API supports: async method, `Task.Run`, TCS-backed, and
  `ValueTask`/`IValueTaskSource`-backed, since their cancellation and exception rules differ.
- Synchronous completion, asynchronous completion, fault, and cancellation where each API supports
  those outcomes.
- Cancellation before the call, during, and after completion.
- Continuations under a custom `SynchronizationContext` and a custom `TaskScheduler`; with and
  without `RunContinuationsAsynchronously`.
- `ValueTask` paths for both `T` and `IValueTaskSource`-backed instances; token misuse throws.
- `WhenEach` enumeration, including completed, faulted, canceled, and concurrently completing tasks.
- Concurrency: racing completions and racing continuation registration. Avoid timing-dependent
  assertions; use explicit synchronization and generous timeouts only as failure guards.
- Mark tests requiring threads with `[ConditionalFact(typeof(PlatformDetection),
  nameof(PlatformDetection.IsMultithreadingSupported))]` where browser/WASI single-threaded builds
  apply.

## API proposal bar

- Matches the existing `Task`/`ValueTask`/`TaskFactory` shape; `Task` and `Task<T>` (and `ValueTask`
  variants) are considered together.
- Public async wrappers for cancellable operations accept and propagate a `CancellationToken`, with
  cancellation behavior defined by the API contract.
- When the API contract requires call-time argument validation, check arguments in a non-async
  wrapper before returning the task. Exceptions thrown inside an `async` method body, even before its
  first `await`, are captured in the returned task rather than thrown synchronously to the caller.
- Defines behavior for fault, cancellation, synchronous completion, and context capture.
- States allocation characteristics for hot-path APIs.
- Considers interaction with runtime-async and existing awaiter patterns.

## Triage notes

- Hangs: look for sync-over-async, a never-completed TCS, or a continuation blocked on a lock it
  completed under. Get a dump and use `dotnet-dump analyze` `dumpasync`.
- Unobserved exceptions: identify the fire-and-forget site and ensure its task is observed or
  handled; finalization timing is nondeterministic. If a process crash is attributed to an unobserved
  task, request a repro or dump and check for a throwing event handler or another unhandled-exception
  path; current .NET does not implement the legacy escalation switch.
- For browser/WASI-only failures, inspect blocking waits and the applicable
  `*.SingleThreading.cs` counterparts.
