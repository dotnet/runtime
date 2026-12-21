# Browser WebAssembly threading

For WebAssembly documentation including building, testing, and debugging, see [WebAssembly Documentation](../../workflow/wasm-documentation.md).

## Building the runtime

Build the runtime with `/p:WasmEnableThreads=true` to enable experimental support for multi-threading.

For the CoreCLR Browser wasm32 interpreter, this property builds a separate
`Microsoft.NETCore.App.Runtime.multithread.browser-wasm` pack. The browser
loader starts an Emscripten owner Worker, which starts managed Main on a
separate pthread. The page must be cross-origin isolated and the browser must
support module Workers and `Atomics.waitAsync`.

The page does not instantiate the native Wasm runtime. It receives the shared
memory and can use `localHeapView*()` to obtain a view of the current buffer.
Obtain a fresh view after memory growth.

After `runMain()` completes, `getAssemblyExports()` exposes asynchronous
`Task<int>` exports with one `int` argument. Binding and invoking an export
use a mailbox with four independently owned binary frames. The page publishes
a request, managed Main claims the frame and publishes a reply, and the page
reclaims the frame after reading the reply. Requests can complete out of order.
When all frames are in use, new requests are rejected. Closing the mailbox
rejects pending requests and prevents frame reuse.
Synchronous exports, other signatures, and `setModuleImports()` across the
Worker boundary are not supported yet.

## Building sample apps

Sample apps use the "public" properties `WasmEnableThreads` to enable the relevant functionality.

## Libraries feature defines

We use the `WasmEnableThreads` property in the libraries projects to conditionally define
`FEATURE_WASM_MANAGED_THREADS` which is used to affect how the libraries are built for the multi-threaded
runtime.

### Ref assemblies

For ref assemblies that have APIs that are related to threading, we use
`[UnsupportedOSPlatform("browser")]` under a `FEATURE_WASM_MANAGED_THREADS` define to mark APIs that are not
supported with the single-threaded runtime.  Each such ref assembly (for example
`System.Threading.Thread`) is defined in two places: `src/libraries/System.Threading.Thread/ref` for
the single-threaded ref assemblies, and
`src/libraries/System.Threading.Thread.WebAssembly.Threading/ref/` for the multi-threaded ref
assemblies.  By default users compile against the single-threaded ref assemblies, but by adding a
`PackageReference` to `Microsoft.NET.WebAssembly.Threading`, they get the multi-threaded ref
assemblies.
This fork of reference assemblies exists just for the experimental support. It will have to be undone if/once wasm threads are supported for real.

### Implementation assemblies

The implementation in `System.Private.CoreLib` checks
`System.Runtime.CompilerServices.RuntimeFeature.IsMultithreadingSupported` or uses
`FEATURE_MULTITHREADING` to guard code paths that depend on
multi-threading. The property is a boolean constant that allows the IL trimmer and JIT to drop the
multi-threaded implementation in the single-threaded CoreLib.

The implementation should not use `[UnsupportedOSPlatform("browser")]`

Synchronous wait APIs can succeed when a semaphore count, task completion, or set state is already
available, and a zero-timeout wait should return its normal result. Both single-threaded and
multi-threaded implementations also honor positive finite timeouts. On the DOM thread, these waits
may spin until the operation succeeds or the timeout expires. They do not pump the JavaScript event
loop or run queued managed work, so they can delay rendering and event processing. Unsatisfied
infinite waits remain unsupported in single-threaded implementations.

Multi-threaded WebAssembly implementations should pass the wait timeout to
`System.Runtime.CompilerServices.RuntimeFeature.ThrowIfBlockingIsNotSupported(millisecondsTimeout)`.
Only infinite waits are subject to the current thread's blocking policy. Operations without a timeout
omit the argument, which defaults to an infinite timeout. The public APIs remain annotated as
unsupported because whether a wait blocks depends on runtime state.

## Running work on other threads

Emscripten provides an API to queue up callbacks to run on the main thread, or on a particular
worker thread.  See
[`emscripten/threading.h`](https://github.com/emscripten-core/emscripten/blob/main/system/include/emscripten/threading.h).

## Background tasks

The runtime has a number of tasks that are scheduled with `SystemJS_ScheduleBackgroundJob`
(pumping the threadpool task queue, running GC finalizers, etc).

The browser host queues these tasks on the JavaScript event loop and invokes
`SystemJS_ExecuteBackgroundJobCallback` when the work is ready to run.

## JS interop on dedicated threads

JavaScript objects have web-worker affinity. DOM objects, WebSockets, and their promises cannot be
used from a different worker. `JSSynchronizationContext` keeps continuations on the worker that owns
those objects instead of allowing an `await` continuation to resume on an arbitrary thread-pool thread.

Browser events, such as an incoming WebSocket message, can arrive after the worker's synchronous code
has completed. A worker used for JavaScript interop therefore has a user-managed lifetime.
[JSWebWorker](../../../src/libraries/System.Runtime.InteropServices.JavaScript/src/System/Runtime/InteropServices/JavaScript/JSWebWorker.cs)
is the API for starting these dedicated workers.
