# Maintaining tasks and async infrastructure

The tasks area covers how .NET represents, schedules, and combines operations that may
finish later. `Task` represents completion, not a thread. `ValueTask` can represent a result
without allocating a `Task`. The async infrastructure connects `await` to these operations
so a suspended method can resume when they complete.

Completing an operation and resuming the code that waits for it are separate steps.
Maintainers preserve completion, scheduling, cancellation, exception, and context
contracts across those steps, including races between completion and continuation registration.

## Table of contents

- [Terms and definitions](#terms-and-definitions)
- [Completion and async type relationships](#completion-and-async-type-relationships)
- [Follow the layers](#follow-the-layers)
- [Review the races, not just the fast path](#review-the-races-not-just-the-fast-path)
- [Parallel worker shutdown](#parallel-worker-shutdown)
- [Investigate and validate](#investigate-and-validate)
- [Walk through a wait that never finishes](#walk-through-a-wait-that-never-finishes)
- [Choose the relevant tests](#choose-the-relevant-tests)

## Terms and definitions

| Term | Meaning |
|---|---|
| Combinator | An API that composes operations, such as `Task.WhenAll`. |
| Continuation | Work scheduled to run after an operation completes, such as resuming a suspended `await`. |
| Execution context | `ExecutionContext` carries ambient state, such as `AsyncLocal<T>` values, across asynchronous work even when the thread changes. It does not decide which thread runs the work. |
| Inline execution | Running work directly in the current call rather than queuing it for later. |
| Runtime async | A way to compile async methods that lets the runtime handle suspension and resumption. |
| Scheduler and synchronization context | A `TaskScheduler` schedules tasks. A `SynchronizationContext` can route callbacks to a particular environment, such as a UI thread. |
| State machine and builder | In the compiler-generated state machine path, the state machine holds local state and tracks where to resume. A builder helps run it and supply the method's result. |
| Value task source and token | An `IValueTaskSource` or `IValueTaskSource<T>` implementation can back a `ValueTask` and may be reused for later operations. The token is an opaque value the source uses to identify which operation a call refers to. |

## Completion and async type relationships

The goal is composable asynchronous work with explicit completion, result, cancellation,
and failure semantics. A task represents an operation's outcome; it does not imply a
dedicated thread or that the work was started by `Task.Run`.

| Family | Role and relationship |
|---|---|
| `Task` and `Task<T>` | Represent completion and, for `Task<T>`, a result. Callers can await or combine tasks; `WhenAll` and `WhenAny` describe relationships between operations, not a way to cancel the operations themselves. |
| `TaskCompletionSource` and `TaskCompletionSource<T>` | Let a producer expose a task while completing it from an external event or callback. Consumers receive the task rather than the ability to set its outcome. |
| `ValueTask` and `ValueTask<T>` | Can represent a completed result, a task, or a source-backed operation. They can avoid allocation in measured hot paths, but unlike a task must not be assumed safe to consume repeatedly or concurrently. Convert to a task when the documented usage requires task-style sharing. |
| `IValueTaskSource` and `IValueTaskSource<T>` | Let a producer provide completion and continuation handling to a value task. A reusable source must distinguish successive operations and cannot be reset while an earlier consumer still needs it. `ManualResetValueTaskSourceCore<T>` helps implement the protocol; it is not itself a complete synchronization policy. |
| Awaiters, builders, and state machines | An awaiter connects `await` to completion and continuation registration. An async method builder cooperates with a compiler-generated state machine and produces the method's result; [runtime async](../../specs/runtime-async.md) uses a different implementation path. These layers must agree even if the caller sees only a `Task` or `ValueTask`. |
| Scheduling and context | `TaskScheduler` schedules tasks, `SynchronizationContext` can route callbacks, and `ExecutionContext` carries ambient state. They solve different problems; `ConfigureAwait(false)` changes context capture for continuation scheduling, not ambient-state flow. |
| Parallel APIs | `Parallel` and `Parallel.ForEachAsync` coordinate concurrent iterations; tasks represent their completion. Application-specific workflows and policies need not become task primitives. |

For versioning, a compiler-generated call, the reference assembly, and the runtime
implementation can come from different releases. Check the actual target and generated
calls, not just whether a type exists in the source tree. See
[release and versioning guidance](README.md#understand-releases-and-versioning).

## Follow the layers

| Layer | Where to start |
|---|---|
| Task state, completion, scheduling, and combinators | CoreLib's [`System.Threading.Tasks`](/src/libraries/System.Private.CoreLib/src/System/Threading/Tasks) sources. `Task.Run` schedules work; `TaskCompletionSource` exposes a task another component completes. |
| Awaiting and async method support | CoreLib's [`TaskAwaiter`](/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/TaskAwaiter.cs), `AsyncTaskMethodBuilder`, `AsyncValueTaskMethodBuilder`, and other builders |
| `ValueTask` operations that can avoid allocating a `Task` | [`ValueTask`](/src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/ValueTask.cs) and [`IValueTaskSource<T>` and its helpers](/src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/Sources) |
| Parallel loops and async input | [`System.Threading.Tasks.Parallel`](/src/libraries/System.Threading.Tasks.Parallel/src). Message-passing pipelines live in a [separate library](/src/libraries/System.Threading.Tasks.Dataflow/README.md). |

The [`System.Threading.Tasks`](/src/libraries/shims/System.Threading.Tasks/src/System.Threading.Tasks.cs)
and [`System.Threading.Tasks.Extensions`](/src/libraries/shims/System.Threading.Tasks.Extensions/src/System.Threading.Tasks.Extensions.cs)
compatibility assemblies [forward their types](README.md#terms-and-definitions).

For an async method bug, distinguish the state-machine and builder path from
[runtime async](../../specs/runtime-async.md). Both use task completion but wire up
continuations differently; see the [runtime async code generation design](../../coreclr/botr/runtime-async-codegen.md).

## Review the races, not just the fast path

- **Completion versus registration:** One producer wins completion. Publish the outcome before
  consumers read it. A continuation must run whether registration wins or completion takes
  the list first.
- **Inline execution:** `RunContinuationsAsynchronously` prevents normal inlining of user
  continuations at task completion. Internal `ITaskCompletionAction` instances that cannot
  run arbitrary code can still run inline. The option does not force plain `await` to
  suspend if the task is already complete.
- **Context:** `ConfigureAwait(false)` opts out of using the captured scheduling context,
  not `ExecutionContext` flow. Check the awaiter, continuation, and builder together.
  `ContinueWith` does not have the same scheduling and exception rules as `await`.
  In a runtime-async context-dispatch regression, count pool work and actual posts to the
  captured context separately. Use a pending task with one and multiple awaiters, with and
  without `RunContinuationsAsynchronously`. A redundant pool hop is a cost; the calling
  thread of `SynchronizationContext.Post` is not a general API guarantee. Test that the
  captured context is used once and `ExecutionContext` still flows; drain the posted
  callbacks without making the captured context current, so duplicate posts are visible.
  See the [runtime-async synchronization-context tests](/src/tests/async/synchronization-context/synchronization-context.cs).
- **Cancellation and exceptions:** Canceling `WaitAsync` does not cancel the underlying task.
  `WhenAll` gives faults priority over cancellation, which takes priority over success.
  Awaiting `WhenAny` returns the winning task even if it failed. `Wait` reports task faults
  as `AggregateException`; the task awaiter rethrows a stored exception. Canceling the wait
  itself can throw `OperationCanceledException` directly. For combinators, test outcome
  precedence and who removes continuations, disposes registrations and timers, and observes
  exceptions.
- **Reuse:** A `ValueTask<T>` can hold a result, a task, or a source with a token. Do not
  assume repeated or concurrent awaits are valid. In
  [`ManualResetValueTaskSourceCore<T>`](/src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/Sources/ManualResetValueTaskSourceCore.cs),
  `Reset` advances the token but does not make access by an old operation safe. Check
  retained state and context. Prefer `Task` unless callers can honor the lifetime rule
  and measurements justify reuse. A version token is not a producer lock: if cancellation and
  success compete, reserve ownership before writing either outcome. The core's `SetResult`
  writes its payload before signaling; a completion exception is not rollback. Once a source
  signals a consumer or returns itself to a pool, do not read operation-specific fields that
  another operation can already change.
- **Parallel loops:** In [`Parallel.ForEachAsync`](/src/libraries/System.Threading.Tasks.Parallel/src/System/Threading/Tasks/Parallel.ForEachAsync.cs),
  workers can execute concurrently but take input from the enumerator one at a time.
  Follow faults and cancellation through disposal and task completion by the last worker.

## Parallel worker shutdown

For changes to `ForEachAsync` or `ForAsync`, trace the
[worker state](/src/libraries/System.Threading.Tasks.Parallel/src/System/Threading/Tasks/Parallel.ForEachAsync.cs),
not just the body delegate:

The loop's worker limit comes from `ParallelOptions.EffectiveMaxConcurrencyLevel`, not just the
requested degree. A positive, finite scheduler limit replaces `-1` or caps an explicit degree;
if `-1` remains, the async loop uses `Environment.ProcessorCount`. The
`Dop_WorkersCreatedRespectingLimitAndTaskScheduler_*` cases in the parallel tests exercise this
boundary with a scheduler that reports a limit without enforcing it itself.

1. Increment the outstanding-worker count before queueing. Do not pass a cancellation token to
   worker scheduling that could prevent its accounting and cleanup from running.
2. Serialize enumerator access, including `Current`. Both synchronous and asynchronous
   enumerables use an asynchronous lock so workers waiting for ownership do not block threads.
   The internal lock wait deliberately uses `CancellationToken.None`: every lock holder must
   finish before the overall task can complete. Check cancellation after acquiring the lock;
   do not mechanically pass tokens to every internal wait.
3. Keep the last-worker disposal and completion path reachable when disposal or cancellation
   callbacks throw. `RecordException` stores cancellation-callback failures rather than letting
   them escape before completion. Cancellation does not mean outstanding bodies have stopped.
4. Preserve outcome precedence: external-token cancellation wins over recorded exceptions;
   otherwise recorded exceptions fault the task. This differs from `WhenAll`. A body's
   `OperationCanceledException` alone is not sufficient to make the loop task canceled.

Use `Cancellation_HasPriorityOverExceptions_*`, `Cancellation_FaultsForOceForNonCancellation*`,
and `Exception_FromDisposeAndCancellationCallback_*` in the
[parallel tests](/src/libraries/System.Threading.Tasks.Parallel/tests/ParallelForEachAsyncTests.cs).
For source reuse, the [value-task-source tests](/src/libraries/System.Runtime/tests/System.Threading.Tasks.Extensions.Tests/ManualResetValueTaskSourceTests.cs)
cover version checks, repeated completion, and registration before and after completion. These
checks do not establish that racing multiple producers is supported.

## Investigate and validate

- **Hang:** Check task status, scheduler, and continuation chain. Distinguish an operation
  still pending, missing registration, queued work unable to run, and a blocked caller context.
- **Diagnostics:** Correlate scheduling, execution, and waits with
  [`TplEventSource`](/src/libraries/System.Private.CoreLib/src/System/Threading/Tasks/TplEventSource.cs).
  Preserve debugger dependencies; `Task.cs` identifies fields and state values SOS
  `DumpAsync` relies on.
- **Retention:** Check what the operation still keeps alive after timeout or completion.

## Walk through a wait that never finishes

Suppose a UI thread stops in `LoadAsync().GetAwaiter().GetResult()`.

1. **Find both tasks.** Inspect the task returned by `LoadAsync` and the one it awaits.
   If the inner task is pending, investigate what should complete it.
2. **Locate the continuation.** If the inner task is complete but the continuation is
   queued to the blocked UI thread, let the caller await rather than block the queue.
   A queued continuation is not evidence that the runtime lost it.
3. **Test a wrong-context report.** Start with the
   [awaiter context tests](/src/libraries/System.Runtime/tests/System.Threading.Tasks.Tests/System.Runtime.CompilerServices/TaskAwaiterTests.cs).
   Register on a pending task with a context that records posts, then complete from outside
   that context. An already-complete task does not exercise suspension. Check how the
   method was compiled before choosing an implementation to fix.

## Choose the relevant tests

Use [`System.Threading.Tasks.Tests`](/src/libraries/System.Runtime/tests/System.Threading.Tasks.Tests)
for task and builder contracts, [`System.Threading.Tasks.Extensions.Tests`](/src/libraries/System.Runtime/tests/System.Threading.Tasks.Extensions.Tests)
for value tasks and reusable sources, and the
[Parallel tests](/src/libraries/System.Threading.Tasks.Parallel/tests) for parallel loops.

- **Control timing:** Complete before `await`, after registration, or during registration
  when the failure depends on that race. Use `TimeProvider` where available instead of sleeps.
  Exercise custom scheduling or `AsyncLocal<T>` when relevant. Assert the effect of the
  continuation rather than the thread ID unless the contract promises a specific thread.
- **Confirm the implementation:** Exercise the affected `Task.MultiThreading.cs` or
  `Task.SingleThreading.cs` variant, both when the change affects both. Check
  [`eng/testing/tests.targets`](/eng/testing/tests.targets) and project overrides for runtime
  async; C# `async` syntax alone does not establish that the mode ran.
- **Separate performance cases:** Measure both an already-complete task and an operation
  that suspends. Cached completed tasks miss work done when another component completes the task.
