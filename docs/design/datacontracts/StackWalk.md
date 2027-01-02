# Contract StackWalk

This contract encapsulates support for walking the stack of managed threads.

## APIs of contract

```csharp
public interface IStackDataFrameHandle
{
    // Describes what the current Context/FrameIter of this handle represents.
    StackWalkState State { get; }

    // True when the current managed frame was interrupted by an exception frame.
    bool IsInterrupted { get; }

    // True when the interrupting frame represents an active hardware fault.
    bool HasFaulted { get; }

    // True when the current Frame is either a SoftwareExceptionFrame or FaultingExceptionFrame
    bool IsExceptionFrame { get; }

    // True when this is the active stack frame.
    bool IsActiveFrame { get; }
}

public enum StackWalkState
{
    Complete,
    Error,
    // Current Context represents a managed method.
    Frameless,
    // Current Context is the seed native context from init (the thread's saved
    // CONTEXT). FrameIter may or may not be on a Frame.
    InitialNativeContext,
    // Current Context is native, produced by unwinding a managed frame down to
    // an M2U boundary. FrameIter is on the explicit Frame at the transition.
    NativeMarker,
    // FrameIter is on an explicit Frame (FrameAddress is valid), but the
    // current Context has not yet been bridged through that Frame. Bridging
    // occurs via UpdateContextFromCurrentFrame; the next step advances past
    // this Frame.
    Frame,
    SkippedFrame,
}
```

```csharp
// Creates a stack walk and returns a handle
IEnumerable<IStackDataFrameHandle> CreateStackWalk(ThreadData threadData);

// Creates a stack walk and returns a handle, using a caller-provided seed CONTEXT.
// `contextBuffer` must be at least `IPlatformAgnosticContext.Size` bytes.
// `isFirst` indicates whether the seed frame should be treated as the active leaf.
IEnumerable<IStackDataFrameHandle> CreateStackWalk(
    ThreadData threadData,
    byte[] contextBuffer,
    bool isFirst = true);

// Gets a read-only view of the context snapshot retained by the given stack dataframe.
ReadOnlySpan<byte> GetRawContext(IStackDataFrameHandle stackDataFrameHandle);

// Gets the Frame address at the given stack dataframe. Returns TargetPointer.Null if the current dataframe does not have a valid Frame.
TargetPointer GetFrameAddress(IStackDataFrameHandle stackDataFrameHandle);

// Gets the computed debugger frame pointer for the current stack dataframe.
TargetPointer GetRuntimeFramePointer(IStackDataFrameHandle stackDataFrameHandle);

// Gets the base pointer register from the current frame's context.
TargetPointer GetContextFramePointer(IStackDataFrameHandle stackDataFrameHandle);

// Gets the stack pointer from the current frame's context.
TargetPointer GetStackPointer(IStackDataFrameHandle stackDataFrameHandle);

// Gets the Frame name associated with the given Frame identifier. If no matching Frame name found returns an empty string.
string GetFrameName(TargetPointer frameIdentifier);

// Gets the method desc pointer associated with the given Frame.
TargetPointer GetMethodDescPtr(TargetPointer framePtr);

// Gets the method desc pointer associated with a given IStackDataFrameHandle
TargetPointer GetMethodDescPtr(IStackDataFrameHandle stackDataFrameHandle);

// Gets the instruction pointer from the current frame's context.
TargetCodePointer GetInstructionPointer(IStackDataFrameHandle stackDataFrameHandle);

// Walks the Thread's explicit (capital "F") Frame chain and yields a StackFrameData per Frame.
IEnumerable<StackFrameData> GetFrames(TargetPointer threadPointer);

// Returns true if the Frame at the given address is an InlinedCallFrame
// installed by the new EH helpers (Datum tagged with ExceptionHandlingHelper).
bool IsExceptionHandlingHelperInlinedCallFrame(TargetPointer frameAddress);

// Reads the DebuggerEval associated with a FuncEvalFrame at the given address
// and returns the metadata token and Assembly* the eval is rooted in.
DebuggerEvalData GetDebuggerEvalData(TargetPointer funcEvalFrameAddress);

// Walks the stack and returns all GC references found on each frame.
// This is the primary API for GC reference enumeration, used by SOSDacImpl.GetStackReferences.
IReadOnlyList<StackReferenceData> WalkStackReferences(
    ThreadData threadData,
    bool resolveInteriorPointers);

// Returns a context for the thread, trying (in order): the debugger filter context,
// the OS thread context, or a context derived from the explicit Frame chain.
byte[] GetContext(ThreadData threadData, ThreadContextSource contextSource, uint contextFlags);

// Returns the saved TargetContext pointer carried by the head Frame, if applicable.
TargetPointer GetRedirectedContextPointer(ThreadData threadData);

// Returns an opaque identifier that represents the root of a funclet tree and
// uniquely distinguishes it from any other tree. Every non-funclet frame is the root
// of a tree which may have 0 or more child funclets in it.
TargetPointer GetFuncletRootId(
    IStackDataFrameHandle stackDataFrameHandle,
    out uint parentNativeOffset);

// Returns the exact generic instantiation context token for the current frameless managed frame,
// or TargetPointer.Null if it can't be recovered.
TargetPointer GetExactGenericArgsToken(IStackDataFrameHandle stackDataFrameHandle);
```

## Version 1

Version 1 targets prepare signature layouts before using signature-scanning transition frames.
Version 2 retains the algorithms below, with the cached-map extensions described in
[Version 2](#version-2). The reader shares their implementation and treats the cached-map field
as optional when inspecting a Version 1 target.

To create a full walk of the managed stack, two types of 'stacks' must be read.

1. True call frames on the thread's stack
2. Capital "F" Frames (referred to as Frames as opposed to frames) which are used by the runtime for book keeping purposes.

Capital "F" Frames are pushed and popped to a singly-linked list on the runtime's Thread object and are accessible using the [IThread](./Thread.md) contract. These capital "F" Frames are allocated within a functions call frame, meaning they also live on the stack. A subset of Frame types store extra data allowing us to recover a portion of the context from when they were created For our purposes, these are relevant because they mark every transition where managed code calls native code. For more information about Frames see: [BOTR Stack Walking](https://github.com/dotnet/runtime/blob/44b7251f94772c69c2efb9daa7b69979d7ddd001/docs/design/coreclr/botr/stackwalking.md).

Unwinding call frames on the stack usually requires an OS specific implementation. However, in our particular circumstance of unwinding only **managed function** call frames, the runtime uses Windows style unwind logic/codes for all platforms (this isn't true for NativeAOT). Therefore we can delegate to the existing native unwinding code located in `src/coreclr/unwinder/`. For more information on the Windows unwinding algorithm and unwind codes see the following docs:

* [Windows x64](https://learn.microsoft.com/en-us/cpp/build/exception-handling-x64)
* [Windows ARM64](https://learn.microsoft.com/en-us/cpp/build/arm64-exception-handling)

On ARM64, the `pac` unwind opcode strips pointer authentication bits from `Lr` using the target's [PlatformMetadata](./PlatformMetadata.md) pointer-authentication mask before `Lr` is copied to `Pc`. The same mask is applied to return addresses recovered from explicit Frames, both when reporting the return address and when updating the context's instruction pointer.  Since pointer authentication keys are not available via the data contract, return addresses cannot be authenticated.

<!-- BEGIN GENERATED: usage contract=StackWalk version=c1 -->
### Data descriptors used

| Data Descriptor | Field | Type | Meaning |
| --- | --- | --- | --- |
| `Array` | `m_NumComponents` | `uint32` | Number of items in the array |
| `DebuggerEval` | `AssemblyPtr` | `pointer` | Pointer to the Assembly the eval is rooted in |
| `DebuggerEval` | `EvalUsesHijack` | `uint8` | Flag used in processing FuncEvalFrame |
| `DebuggerEval` | `MethodToken` | `uint32` | Metadata token of the method being evaluated |
| `DebuggerEval` | `TargetContext` | `pointer` | Context saved inside DebuggerEval |
| `DynamicHelperFrame` | `DynamicHelperFrameFlags` | `int32` | Flags indicating which argument registers contain GC references |
| `ExceptionInfo` | `CallerOfActualHandlerFrame` | `pointer` | Stack frame of the caller of the catch handler |
| `ExceptionInfo` | `ClauseForCatchHandlerEndPC` | `uint32` | End PC offset of the catch handler clause, used for interruptible offset override |
| `ExceptionInfo` | `ClauseForCatchHandlerStartPC` | `uint32` | Start PC offset of the catch handler clause, used for interruptible offset override |
| `ExceptionInfo` | `CSFEHClause` | `pointer` | Caller stack frame of the current EH clause |
| `ExceptionInfo` | `CSFEnclosingClause` | `pointer` | Caller stack frame of the enclosing clause |
| `ExceptionInfo` | `ExceptionFlags` | `uint32` | Exception state flags |
| `ExceptionInfo` | `PreviousNestedInfo` | `pointer` | Pointer to previous nested exception info |
| `ExceptionInfo` | `StackHighBound` | `pointer` | High bound of the stack range unwound by this exception |
| `ExceptionInfo` | `StackLowBound` | `pointer` | Low bound of the stack range unwound by this exception |
| `ExternalMethodFrame` | `Indirection` | `pointer` | Import slot pointer for GCRefMap resolution via FindReadyToRunModule |
| `FaultingExceptionFrame` | `TargetContext` | `pointer` | Frame's Target Context |
| `Frame` | `Next` | `pointer` | Pointer to next from on linked list |
| `FramedMethodFrame` | `CachedGCRefMap` | `pointer` | Saved method-entry or declaration-map lookup result: null if unexamined, an all-ones pointer if no map was found |
| `FramedMethodFrame` | `MethodDescPtr` | `pointer` | Pointer to Frame's method desc |
| `FramedMethodFrame` | `TransitionBlockPtr` | `pointer` | Pointer to Frame's TransitionBlock |
| `FuncEvalFrame` | `DebuggerEvalPtr` | `pointer` | Pointer to the Frame's DebuggerEval object |
| `FuncEvalFrame` | `ReturnAddress` | `CodePointer` | Return address of the frame |
| `FunctionTableIndexRangeSection` | `MinFunctionTableIndex` | `uint32` | First runtime-global shared function-table index owned by the R2R module |
| `FunctionTableIndexRangeSection` | `Next` | `pointer` | Pointer to the next registered WASM R2R function-table range |
| `FunctionTableIndexRangeSection` | `NumRuntimeFunctions` | `uint32` | Number of consecutive RUNTIME_FUNCTION entries owned by the R2R module |
| `FunctionTableIndexRangeSection` | `R2RModule` | `pointer` | Pointer to the Module that owns this function-table range |
| `GCFrame` | `GCFlags` | `uint32` | GC_CALL_* promotion flags applied when reporting the protected slots |
| `GCFrame` | `Next` | `pointer` | Pointer to the next GCFrame toward the top of the chain |
| `GCFrame` | `NumObjRefs` | `uint32` | Count of protected object reference slots starting at ObjRefs |
| `GCFrame` | `ObjRefs` | `pointer` | Pointer to the array of protected object reference slots |
| `HijackArgs` | *(type size)* | `uint32` | Size in bytes of the platform-specific hijack argument save area |
| `HijackArgs` | `CalleeSavedRegisters` | `pointer` | Address of the embedded nonvolatile-register values saved for the hijacked thread |
| `HijackArgs` | `Rsp` | `pointer` | Stack pointer saved when the thread was hijacked on Windows x64 |
| `HijackFrame` | `HijackArgsPtr` | `pointer` | Pointer to the Frame's stored HijackArgs |
| `HijackFrame` | `ReturnAddress` | `CodePointer` | Frame's stored instruction pointer |
| `InlinedCallFrame` | *(type size)* | `uint32` | Size in bytes of the frame; a reportable MethodDesc pointer may immediately follow it |
| `InlinedCallFrame` | `CalleeSavedFP` | `pointer` | FP saved in Frame |
| `InlinedCallFrame` | `CallerReturnAddress` | `CodePointer` | Return address saved in Frame |
| `InlinedCallFrame` | `CallSiteSP` | `pointer` | SP saved in Frame |
| `InlinedCallFrame` | `Datum` | `pointer` | Non-x86: MethodDesc ptr (after masking any InlinedCallFrameMarker bits); x86: argument stack size when the masked value is <64k, otherwise a MethodDesc ptr |
| `InlinedCallFrame` | `SPAfterProlog` | `pointer` | Stack pointer after the managed method prolog, used to unwind frames with stack allocation |
| `InterpMethodContextFrame` | `Ip` | `pointer` | The actual instruction pointer within the method (null if frame is inactive/reusable) |
| `InterpMethodContextFrame` | `NextPtr` | `pointer` | Pointer to the next InterpMethodContextFrame toward the top of the stack |
| `InterpMethodContextFrame` | `ParentPtr` | `pointer` | Pointer to the parent InterpMethodContextFrame in the call chain (null for outermost frame) |
| `InterpMethodContextFrame` | `Stack` | `pointer` | Pointer to the stack base for this interpreted method, used as the frame pointer when interpreter GC info uses a stack-base register |
| `InterpreterFrame` | `Continuation` | `pointer` | Optional runtime-async continuation object held by the frame; its address is reported as a GC root. Not present on all runtimes that support StackWalk version 1 |
| `InterpreterFrame` | `IsFaulting` | `uint8` | Boolean indicating whether the topmost interpreted frame has thrown an exception. When set, the context for the top interpreted frame must include CONTEXT_EXCEPTION_ACTIVE so exception unwinders treat the IP as a faulting instruction rather than a return-from-call |
| `InterpreterFrame` | `TopInterpMethodContextFrame` | `pointer` | Pointer to the InterpreterFrame's top InterpMethodContextFrame |
| `MethodDesc` | `CodeData` | `pointer` | Pointer to per-method code data containing entry-point and code-versioning state |
| `MethodDesc` | `Flags` | `uint16` | The method's flags |
| `MethodDescCodeData` | `GCRefMap` | `pointer` | Optional cached ReadyToRun method-entry GC reference map used by prestub and call-counting frames |
| `MethodTable` | `AuxiliaryData` | `pointer` | Pointer to the AuxiliaryData of a method table |
| `MethodTable` | `InterfaceMap` | `pointer` | Optional pointer to the array of interface MethodTable pointers used for contextual virtual argument-map lookup |
| `MethodTable` | `MTFlags` | `uint32` | One of the flags fields on MethodTable |
| `MethodTable` | `MTFlags2` | `uint32` | One of the flags fields on MethodTable |
| `MethodTable` | `NumInterfaces` | `uint16` | Number of interfaces of MethodTable |
| `MethodTable` | `NumVirtuals` | `uint16` | Number of virtual methods in MethodTable |
| `MethodTable` | `ParentMethodTable` | `pointer` | Parent type pointer of MethodTable |
| `Module` | `ReadyToRunInfo` | `pointer` | Pointer to the module's ReadyToRun information |
| `Object` | `m_pMethTab` | `pointer` | Method table for the object |
| `PInvokeCalliFrame` | `VASigCookiePtr` | `pointer` | Pointer to the varargs signature cookie for the unmanaged call |
| `PortableEntryPoint` | `ActualCode` | `pointer` | Native code for the entrypoint; on WebAssembly R2R code this is a function-table index (only defined if `FeaturePortableEntrypoints` is enabled) |
| `ReadyToRunInfo` | `CompositeInfo` | `pointer` | Pointer to composite R2R info - or itself for non-composite |
| `ReadyToRunInfo` | `GCInfoBase` | `pointer` | WebAssembly-only base of the WasmGCInfo section containing unwind and GC data |
| `ReadyToRunInfo` | `ImportSections` | `pointer` | Pointer to the array of ReadyToRun import sections |
| `ReadyToRunInfo` | `LoadedImageBase` | `pointer` | Base address of the loaded R2R image; unset for component assemblies of a composite image, so it is read from the `CompositeInfo` |
| `ReadyToRunInfo` | `MinVirtualIP` | `pointer` | Base virtual IP assigned to the ReadyToRun module on WebAssembly |
| `ReadyToRunInfo` | `NumImportSections` | `uint32` | Number of ReadyToRun import sections |
| `ReadyToRunInfo` | `NumRuntimeFunctions` | `uint32` | Number of logical `RuntimeFunctions`, including WebAssembly padding entries |
| `ReadyToRunInfo` | `RuntimeFunctions` | `pointer` | Pointer to an array of `RuntimeFunctions` - [see R2R format](../coreclr/botr/readytorun-format.md#readytorunsectiontyperuntimefunctions) |
| `ResumableFrame` | `TargetContextPtr` | `pointer` | Pointer to the Frame's Target Context |
| `RuntimeFunction` | *(type size)* | `uint32` | Size of a runtime function entry in bytes |
| `RuntimeFunction` | `BeginAddress` | `uint32` | Begin address of a flat runtime function; on ARM32, bit 0 is the Thumb bit. Absent on WebAssembly. |
| `RuntimeFunction` | `UnwindData` | `uint32` | Offset to unwind info for a flat runtime function; absent on WebAssembly |
| `SoftwareExceptionFrame` | `ReturnAddress` | `CodePointer` | Return address saved in Frame |
| `SoftwareExceptionFrame` | `TargetContext` | `pointer` | Context object saved in Frame |
| `String` | `m_StringLength` | `uint32` | Length of the string in UTF-16 characters |
| `StubDispatchFrame` | `Indirection` | `pointer` | Import slot pointer for GCRefMap resolution via FindReadyToRunModule |
| `StubDispatchFrame` | `MethodDescPtr` | `pointer` | Pointer to Frame's method desc |
| `StubDispatchFrame` | `RepresentativeMTPtr` | `pointer` | Pointer to Frame's method table pointer |
| `StubDispatchFrame` | `RepresentativeSlot` | `uint32` | Frame's method table slot |
| `TailCallFrame` | *(type size)* | `uint32` | Size in bytes of the tailcall frame, used to restore the caller's stack pointer |
| `TailCallFrame` | `CalleeSavedRegisters` | `pointer` | Address of the embedded nonvolatile-register values saved in the tailcall frame |
| `TailCallFrame` | `ReturnAddress` | `CodePointer` | Return address saved in the tailcall frame |
| `Thread` | `ExceptionTracker` | `pointer` | Pointer to exception tracking information |
| `TransitionBlock` | *(type size)* | `uint32` | Size in bytes of the transition block, used to restore the caller's stack pointer |
| `TransitionBlock` | `ArgumentRegisters` | `pointer` | Byte offset of the argument registers area within the TransitionBlock |
| `TransitionBlock` | `CalleeSavedRegisters` | `pointer` | Platform specific CalleeSavedRegisters struct associated with the TransitionBlock |
| `TransitionBlock` | `FirstGCRefMapSlot` | `pointer` | Byte offset where GCRefMap slot enumeration begins. ARM64: RetBuffArgReg offset; others: ArgumentRegisters offset |
| `TransitionBlock` | `ReturnAddress` | `CodePointer` | Return address associated with the TransitionBlock |
| `TransitionBlock` | `StackPointer` | `pointer` | WASM only: R2R linear-stack pointer of the caller, saved by the transition helper |
| `VASigCookie` | `SizeOfArgs` | `uint32` | Total size in bytes of the varargs argument area; used on x86 to locate the argument base |
| `WasmRuntimeFunctionGroup` | *(type size)* | `uint32` | Size of a 32-entry WebAssembly runtime-function group (128 bytes) |
| `WasmRuntimeFunctionGroup` | `HighBitsOfUnwindOffset` | `uint8[]` | Packed upper unwind-offset nibbles, two entries per byte; 0xf denotes a shared-upper-bits escape |
| `WasmRuntimeFunctionGroup` | `IsFuncletBits` | `uint32` | Bit mask identifying funclet entries in the group |
| `WasmRuntimeFunctionGroup` | `LowBitsOfUnwindOffset` | `uint8[]` | Low byte of each unwind offset; skipped slot 31 supplies escape bits 16-23 |
| `WasmRuntimeFunctionGroup` | `MidBitsOfUnwindOffset` | `uint8[]` | Middle byte of each unwind offset; skipped slot 31 supplies escape bits 24-31 |
| `WasmRuntimeFunctionGroup` | `VirtualIPBase` | `uint32` | Base added to each virtual-IP residual and slot offset |
| `WasmRuntimeFunctionGroup` | `VirtualIPOffsets` | `uint8[]` | Per-entry virtual-IP residuals; 0xff marks a padding slot |

### Global variables used

| Global | Type | Meaning |
| --- | --- | --- |
| `<FrameType>Identifier` *(name pattern)* | `pointer` | Per-frame-type sentinel address used to identify and classify runtime frames |
| `Architecture` | `string` | Target architecture |
| `FunctionTableIndexRangeList` | `pointer` | Pointer to the head pointer of the registered WASM R2R function-table range list |
| `ObjectToMethodTableUnmask` | `uint8` | Bits to clear when converting an object header value to a method table address |

### Contracts used

| Contract Name |
| --- |
| `CallingConvention` |
| `Debugger` |
| `EcmaMetadata` |
| `Exception` |
| `ExecutionManager` |
| `GC` |
| `GCInfo` |
| `Loader` |
| `Object` |
| `PlatformMetadata` |
| `RuntimeInfo` |
| `RuntimeTypeSystem` |
| `Thread` |
<!-- END GENERATED: usage contract=StackWalk version=c1 -->

Constants used:
| Source | Name | Value | Purpose |
| --- | --- | --- | --- |
| `ExceptionFlags` (`exstatecommon.h`) | `Ex_UnwindHasStarted` | `0x00000004` | Bit flag in `ExceptionInfo.ExceptionFlags` indicating exception unwinding (2nd pass) has started. Used by `IsInStackRegionUnwoundBySpecifiedException` to skip ExInfo trackers still in the 1st pass. |
| `InlinedCallFrameMarker` (`exceptionhandling.h`) | `ExceptionHandlingHelper` | `1` | Used to determine whether an active call on an InlinedCallFrame is an EH helper. |
| N/A | `REDIRECTSTUB_ESTABLISHER_OFFSET_RBP` | 0 | AMD64 offset for redirect stubs. |
| N/A | `REDIRECTSTUB_SP_OFFSET_CONTEXT` | 0 | ARM, ARM64, Loongarch & RISCV64 offset for redirect stubs. |
| N/A | `REDIRECTSTUB_EBP_OFFSET_CONTEXT` | -4 | X86 offset for redirect stubs. |


### Stackwalk Algorithm
The intuition for walking a managed stack is relatively simply: unwind managed portions of the stack until we hit native code then use capital "F" Frames as checkpoints to get into new sections of managed code. Because Frames are added at each point before managed code (higher SP value) calls native code (lower SP values), we are guaranteed that a Frame exists at the top (lower SP value) of each managed call frame run.

In reality, the actual algorithm is a little more complex fow two reasons. It requires pausing to return the current context and Frame at certain points and it checks for "skipped Frames" which can occur if an capital "F" Frame is allocated in a managed stack frame (e.g. an inlined P/Invoke call).

1. Setup
    1. Set the current context `currContext` to be the thread's context. Fetched as part of the [ICorDebugDataTarget](https://learn.microsoft.com/en-us/dotnet/framework/unmanaged-api/debugging/icordebugdatatarget-getthreadcontext-method) COM interface.
    2. Create a stack of the thread's capital "F" Frames `frameStack`.
2. **Return the current context**.
3. While the `currContext` is in managed code or `frameStack` is not empty:
    1. If `currContext` is native code, pop the top Frame from `frameStack` update the context using the popped Frame. **Return the updated context** and **go to step 3**.
    2. If `frameStack` is not empty, check for skipped Frames. Peek `frameStack` to find a Frame `frame`. Compare the address of `frame` (allocated on the stack) with the caller of the current context's stack pointer (found by unwinding current context one iteration).
    If the address of the `frame` is less than the caller's stack pointer, **return the current context**, pop the top Frame from `frameStack`, and **go to step 3**.
    3. Unwind `currContext` using the Windows style unwinder. **Return the current context**.

#### Interpreter Frame Expansion

When the stack walker encounters an `InterpreterFrame`, it expands it into multiple logical frames by walking the `InterpMethodContextFrame` chain. The runtime maintains a linked list of `InterpMethodContextFrame` nodes representing each interpreted method currently on the call stack within a single `InterpreterFrame`.

The `TopInterpMethodContextFrame` field is an approximate hint that may point to a stale frame during dump or native debugging. The actual top frame must be resolved using the `Ip` and `NextPtr`/`ParentPtr` fields, replicating `InterpreterFrame::GetTopInterpMethodContextFrame()`:

- If the hinted frame's `Ip` is non-null (active): seek upward via `NextPtr` while the next frame's `Ip` is also non-null.
- If the hinted frame's `Ip` is null (inactive/reusable): seek downward via `ParentPtr` until finding a frame with non-null `Ip`.

Only frames with non-null `Ip` (active frames) are yielded during the walk. Each node's `ParentPtr` points to its caller.

For each active `InterpMethodContextFrame` in the chain, the stack walker yields a separate frame. The `MethodDesc` for each frame is resolved by following:
`InterpMethodContextFrame.StartIp` -> `InterpByteCodeStart.Method` -> `InterpMethod.MethodDesc`

```
InterpreterFrame
  └-> TopInterpMethodContextFrame (hint, may be stale)
        └-> ResolveTop() -> InterpMethodContextFrame (method C, Ip != null)
                              └-> ParentPtr -> InterpMethodContextFrame (method B, Ip != null)
                                                 └-> ParentPtr -> InterpMethodContextFrame (method A, Ip != null)
                                                                    └-> ParentPtr -> null
```

This produces three frames in order: C, B, A (innermost to outermost).

When the stack walk starts with a context in interpreted code (e.g., from a debugger breakpoint, or a context seeded from an interpreted P/Invoke's `InlinedCallFrame`), the interpreted frames are already yielded from the initial context as frameless frames. Like native `StackFrameIterator::Init`, the walker reads the owning `InterpreterFrame` from the context's first-argument register and sets the Frame iterator to that Frame's `Next`, so the same frames are not walked twice. If the first-argument register is null or does not name an `InterpreterFrame`, the walk fails (native asserts both).

An interpreted P/Invoke pushes an active `InlinedCallFrame` whose `CallSiteSP` is the top `InterpMethodContextFrame` of the `InterpreterFrame` that immediately follows it (native `InlinedCallFrame::IsInInterpreter`). When the walker reaches such a Frame, it moves to that `InterpreterFrame` without updating the context; the `InterpreterFrame` then switches into the interpreted chain.

The caller context of an interpreted frame (used for caller SPs, funclet parent lookup and the unwound-by-exception checks) mirrors native `VirtualUnwindInterpreterCallFrame`: it is the parent `InterpMethodContextFrame` when there is one, otherwise a non-managed IP with the owning `InterpreterFrame` as SP. Interpreted EH funclets run in their own `InterpreterFrame`, whose address the runtime records as the `ExInfo`'s `CSFEHClause`, so a funclet's caller SP identifies its clause the same way as for compiled code. An interpreted IP is a funclet when it falls in an EH clause's handler or filter range (native `InterpreterJitManager::GetFuncletStartAddress`).


#### Simple Example

In this example we walk through the algorithm without instances of skipped Frames.

Given the following call stack and capital "F" Frames linked list, we can apply the above algorithm.
<table>
<tr>
<th> Call Stack (growing down)</th>
<th> Capital "F" Frames Linked List </th>
</tr>
<tr>
<td>

```
Managed Call:   -----------

   |  Native   | <- <A>'s SP
 - |           |
   |-----------| <- <B>'s SP
   |           |
   |  Managed  |
   |           |
   |-----------| <- <C>'s SP
   |           |
   |  Native   |
 + |           |
   | StackBase |
```
</td>
<td>

```
SoftwareExceptionFrame
   (Context = <B>)

          ||
          \/

   NULL TERMINATOR
```

</td>
</tr>
</table>

1. (1) Set `currContext` to the thread context `<A>`. Create a stack of Frames `frameStack`.
2. (2) Return the `currContext` which has the threads context.
3. (3) `currContext` is in unmanaged code (native) however, because `frameStack` is not empty, we begin processing the context.
4. (3.1) Since `currContext` is unmanaged. We pop the SoftwareExceptionFrame from `frameStack` and use it to update `currContext`. The SoftwareExceptionFrame is holding context `<B>` which we set `currContext` to. Return the current context and go back to step 3.
5. (3) Now `currContext` is in managed code as shown by `<B>`'s SP. Therefore, we begin to process the context.
6. (3.1) Since `currContext` is managed, skip step 3.1.
7. (3.2) Since `frameStack` is empty, we do not check for skipped Frames.
8. (3.3) Unwind `currContext` a single iteration to `<C>` and return the current context.
9. (3) `currContext` is now at unmanaged (native) code and `frameStack` is empty. Therefore we are done.

The following C# code could yield a stack similar to the example above:
```csharp
void foo()
{
    // Call native code or function that calls down to native.
    Console.ReadLine();
    // Capture stack trace while inside native code.
}
```

#### Skipped Frame Example
The skipped Frame check is important when managed code calls managed code through an unmanaged boundary.
This occurs when calling a function marked with `[UnmanagedCallersOnly]` as an unmanaged delegate from a managed caller.
In this case, if we ignored the skipped Frame check we would miss the unmanaged boundary.

Given the following call stack and capital "F" Frames linked list, we can apply the above algorithm.
<table>
<tr>
<th> Call Stack (growing down)</th>
<th> Capital "F" Frames Linked List </th>
</tr>
<tr>
<td>

```
Unmanaged Call: -X-X-X-X-X-
Managed Call:   -----------
InlinedCallFrame location: [ICF]

   |  Managed  | <- <A>'s SP
 - |           |
   |           |
   |-X-X-X-X-X-| <- <B>'s SP
   |   [ICF]   |
   |  Managed  |
   |           |
   |-----------| <- <C>'s SP
   |           |
   |  Native   |
 + |           |
   | StackBase |
```
</td>
<td>

```
InlinedCallFrame
 (Context = <B>)

      ||
      \/

 NULL TERMINATOR
```

</td>
</tr>
</table>

1. (1) Set `currContext` to the thread context `<A>`. Create a stack of Frames `frameStack`.
2. (2) Return the `currContext` which has the threads context.
3. (3) Since `currContext` is in managed code, we begin to process the context.
4. (3.1) Since `currContext` is managed, skip step 3.1.
5. (3.2) Check for skipped Frames. Copy `currContext` into `parentContext` and unwind `parentContext` once using the Windows style unwinder. As seen from the call stack, unwinding `currContext=<A>` will yield `<C>`. We peek the top of `frameStack` and find an InlinedCallFrame (shown in call stack above as `[ICF]`). Since `parentContext`'s SP is greater than the address of `[ICF]` there are no skipped Frames.
6. (3.3) Unwind `currContext` a single iteration to `<B>` and return the current context.
7. (3) Since `currContext` is still in managed code, we continue processing the context.
8. (3.1) Since `currContext` is managed, skip step 3.1.
9. (3.2) Check for skipped Frames. Copy `currContext` into `parentContext` and unwind `parentContext` once using the Windows style unwinder. As seen from the call stack, unwinding `currContext=<B>` will yield `<C>`. We peek the top of `frameStack` and find an InlinedCallFrame (shown in call stack above as `[ICF]`). This time the the address of `[ICF]` is less than `parentContext`'s SP. Therefore we return the current context then pop the InlinedCallFrame from `frameStack` which is now empty and return to step 3.
10. (3) Since `currContext` is still in managed code, we continue processing the context.
11. (3.1) Since `currContext` is managed, skip step 3.1.
12. (3.2) Since `frameStack` is empty, we do not check for skipped Frames.
13. (3.3) Unwind `currContext` a single iteration to `<C>` and return the current context.
14. (3) `currContext` is now at unmanaged (native) code and `frameStack` is empty. Therefore we are done.

The following C# code could yield a stack similar to the example above:
```csharp
void foo()
{
    var fptr = (delegate* unmanaged<void>)&bar;
    fptr();
}

[UnmanagedCallersOnly]
private static void bar()
{
    // Do something
    // Capture stack trace while in here
}
```

### Capital 'F' Frame Handling

Capital 'F' Frame's store context data in a number of different ways. Of the couple dozen Frame types defined in `src/coreclr/vm/frames.h` several do not store any context data or update the context, signified by `NeedsUpdateRegDisplay_Impl() == false`. Of that Frames that do update the context, several share implementations of `UpdateRegDisplay_Impl` through inheritance. This leaves us with 9 distinct mechanisms to update the context that will be detailed below. Each mechanism is referred to using the Frame class that implements the mechanism and may be used by subclasses.

Most of the handlers are implemented in `BaseFrameHandler`. Platform specific components are implemented/overridden in `<arch>FrameHandler`.

#### InlinedCallFrame

InlinedCallFrames store and update only the IP, SP, and FP of a given context. If the stored IP (CallerReturnAddress) is 0 then the InlinedCallFrame does not have an active call and should not update the context. On WASM this includes recording the following `InterpreterFrame` for the interpreter unwind.

* On ARM, the InlinedCallFrame stores the value of the SP after the prolog (`SPAfterProlog`) to allow unwinding for functions with stackalloc. When a function uses stackalloc, the CallSiteSP can already have been adjusted. This value should be placed in R9.
* On WASM, a `CallerReturnAddress` of `INLINED_PINVOKE_FROM_R2R` (`1`) marks an active inlined P/Invoke from ReadyToRun code rather than an address. SP is taken from `CallSiteSP`, IP is the R2R virtual IP of the shadow frame at `CallSiteSP`, and FP is the WASM logical frame pointer at `CallSiteSP` (see below). If no virtual IP can be recovered, IP is set to null.

An active InlinedCallFrame stays the current Frame after its context update so the skipped-Frame check can step past it once the walk reaches the managed caller. If the updated IP is not managed code (for example, no WASM R2R virtual IP could be recovered), the walk fails, matching native `StackFrameIterator::NextRaw`; otherwise it would never advance past the Frame.

**Return Address**: `CallerReturnAddress`, but only when the frame has an active call (i.e., `CallerReturnAddress != 0`). Returns null otherwise.

#### SoftwareExceptionFrame

SoftwareExceptionFrames store a copy of the context struct. The IP, SP, and all ABI specified (platform specific) callee-saved registers are copied from the stored context to the working context.

On WASM the only callee-saved register is the frame pointer (`InterpreterFP`), and the `CalleeSavedRegisters` data descriptor is empty, so the IP, SP and FP are copied explicitly from the stored context (native `SoftwareExceptionFrame::UpdateRegDisplay_Impl`).

**Return Address**: Read from the `ReturnAddress` field on the frame.

#### TransitionFrame

TransitionFrames hold a pointer to a `TransitionBlock`. The TransitionBlock holds a return address along with a `CalleeSavedRegisters` struct which has values for all ABI specified callee-saved registers. The SP can be found using the address of the TransitionBlock. Since the TransitionBlock will be the lowest element on the stack, the SP is the address of the TransitionBlock + sizeof(TransitionBlock).

When updating the context from a TransitionFrame, the IP, SP, and all ABI specified callee-saved registers are copied over.

* On ARM, the additional register values stored in `ArgumentRegisters` are copied over. The `TransitionBlock` holds a pointer to the `ArgumentRegister` struct containing these values.
* On x86, the caller SP also skips callee-popped stack arguments. For `ExternalMethodFrame` and `StubDispatchFrame`, the argument size comes from the frame's GCRefMap, including when its MethodDesc is null. `PrestubMethodFrame` and `CallCountingHelperFrame` instead use `MethodDescCodeData.GCRefMap` when available. `ReadStackPop()` gives the number of pointer-sized slots to add to the SP. If no GCRefMap is available, MethodDesc-backed frames use the argument map computed from their signature. `PInvokeCalliFrame` instead uses `VASigCookie.SizeOfArgs`.
* For an x86 `StubDispatchFrame` without a GCRefMap, resolve its method from the stored MethodDesc or its representative MethodTable and slot. If no method is available, the SP stays at the end of the transition block and the IP is adjusted to the call instruction by subtracting five bytes from the saved return address.
* On WASM, a transition helper called from R2R code records the caller's R2R linear-stack pointer in `TransitionBlock.StackPointer`, and may leave `ReturnAddress` 0. When `ReturnAddress` is 0 and `StackPointer` is set, the return address is the R2R virtual IP of the frame at `StackPointer` (native `FramedMethodFrame::GetTransitionBlock_Impl`). When `StackPointer` is set and a return address is known, the caller's SP is `StackPointer` and its FP is the WASM logical frame pointer at `StackPointer` (native `TransitionFrame::GetSP`); otherwise the SP is the end of the TransitionBlock and the FP is null. This also applies when the interpreted chain under an `InterpreterFrame` is exhausted and the walker applies the `InterpreterFrame`'s transition.

**WASM R2R frame records.** An unwindable R2R frame records a 32-bit frame identity at offset 0 and half of its function-local virtual IP at offset 4. Stack pointers at or below the first linear-memory page do not identify an R2R frame. Identity `0` (`STACK_WALK_INDIRECT_TO_FRAMEPOINTER`) identifies a localloc slot; the actual frame pointer is stored one pointer-sized slot later. Identity `1` (`TERMINATE_R2R_STACK_WALK`) terminates the R2R walk.

Root-method frame identities have three forms:

* An aligned identity is a `PortableEntryPoint`; its `ActualCode` is the method's function-table index.
* A negative odd identity identifies a directly called CoreLib managed helper. The CoreLib runtime-function index is `(~identity) >> 1` and is resolved against the CoreLib R2R image whose `MinVirtualIP` is `0x80000001`.
* A positive odd identity identifies a reverse-P/Invoke root. Its function-table index is `identity >> 1`. Because only reverse-P/Invoke roots are emitted without a portable-entrypoint argument, this identity also records that the caller is native.

A funclet instead stores its establishing-frame pointer plus two, giving the identity low bits `10`. These tags are followed until the root-method frame is reached. The physical funclet frame supplies the function-local virtual IP, while the root frame supplies the identity used to find the controlling method's base virtual IP. cDAC requires each establishing-frame link to move toward the caller and bounds the traversal so corrupt target memory cannot create an unbounded walk.

**WASM R2R unwinding.** The controlling method's unwind blob contains its fixed frame size followed by its virtual IP extent, both uint32 ULEB128 values. When the extent is 2, the only observable function-local IP is 1: the virtual IP is the identity-derived method base plus 2, without reading the physical frame's IP slot, which may be uninitialized. Otherwise the virtual IP is the method base plus twice the physical frame's stored function-local value. `WasmContext.Unwind` resolves its current virtual IP through `IExecutionManager.GetCodeBlockHandle`, then uses `GetUnwindInfo` and `GetUnwindInfoBaseAddress` to locate the unwind data. The latter is the module's `ReadyToRunInfo.GCInfoBase`; the unwind offset is decoded from the grouped runtime-function entry as described in [ExecutionManager](ExecutionManager.md). It reads the fixed frame size as a uint32 ULEB128 value from their sum and adds that size to the physical frame base. A zero frame size terminates the R2R walk because it would make no progress; malformed uint32 ULEB128 data is invalid.

For a managed caller, the resulting stack pointer identifies the caller's R2R frame record; its virtual IP and logical frame pointer are resolved as above. When the current frame has a positive odd reverse-P/Invoke identity, unwinding still preserves the advanced caller SP for the explicit `Frame` chain, but leaves IP and FP null because the caller is native. When the resulting stack pointer has no R2R frame record (a terminator, an interpreter transition or the stack top), the caller is not R2R code: the advanced SP is kept, IP and FP are null, and walking continues through the explicit `Frame` or interpreter frame chain. The R2R walk is cleared (SP, IP and FP all null) only when the current frame cannot be unwound at all: no R2R frame at SP, no unwind data, or a zero frame size.

```csharp
// WasmContext.Unwind: one R2R frame, mirroring native RtlVirtualUnwind / WasmUnwindStackFrameCore.
void Unwind()
{
    TargetPointer frameBase = /* frame base of the R2R frame at SP */;
    uint identity = target.Read<uint>(frameBase + FrameIdentityOffset);
    uint frameSize = /* ULEB128 in the unwind data of the function containing IP */;
    if (/* no frame at SP, no unwind data, or frameSize == 0 */)
    {
        SP = IP = FP = null;
        return;
    }

    SP = frameBase + frameSize;
    bool callerIsNative = identity is odd && (int)identity > 0;    // reverse P/Invoke root
    IP = callerIsNative ? null : /* R2R virtual IP at SP, or null when SP has no R2R frame record */;
    FP = IP != null ? /* WASM logical frame pointer at SP */ : null;
}
```

**Return Address**: Read from `TransitionBlock.ReturnAddress`. On WASM, it is derived from `TransitionBlock.StackPointer` when it is 0, as above. For an x86 `StubDispatchFrame` with neither a method nor a GCRefMap, subtract five bytes to return the adjusted call address, matching the context update.

The following Frame types also use this mechanism:
* FramedMethodFrame
* PInvokeCallIFrame
* PrestubMethodFrame
* StubDispatchFrame
* CallCountingHelperFrame
* ExternalMethodFrame
* DynamicHelperFrame

#### FuncEvalFrame

FuncEvalFrames hold a pointer to a `DebuggerEval`. The DebuggerEval holds a full context which is completely copied over to the working context when updating.

**Return Address**: Returns null when using hijack evaluation (`EvalUsesHijack`). Otherwise, read from `TransitionBlock.ReturnAddress` like other TransitionFrame types.

#### ResumableFrame

ResumableFrames hold a pointer to a context object (Note this is different from SoftwareExceptionFrames which hold the context directly). The entire context object is copied over to the working context when updating.

RedirectedThreadFrames also use this mechanism.

**Return Address**: Extracted from the saved context's instruction pointer (`TargetContextPtr` -> context IP).

#### FaultingExceptionFrame

FaultingExceptionFrames have two different implementations. One for Windows x86 and another for all other builds (with funclets).

Given the cDAC does not yet support Windows x86, this version is not supported.

The other version stores a context struct. To update the working context, the entire stored context is copied over. In addition the `ContextFlags` are updated to ensure the `CONTEXT_XSTATE` bit is not set given the debug version of the contexts can not store extended state. This bit is architecture specific.

**Return Address**: Extracted from the saved context's instruction pointer (`TargetContext` -> context IP).

#### HijackFrame

HijackFrames carry a IP (ReturnAddress) and a pointer to `HijackArgs`. All platforms update the IP and use the platform specific HijackArgs to update further registers. The following details currently implemented platforms.

**Return Address**: Read from the `ReturnAddress` field directly.

* x64 - On x64, HijackArgs contains a CalleeSavedRegister struct. The saved registers values contained in the struct are copied over to the working context.
    * Windows - On Windows, HijackArgs also contains the SP value directly which is copied over to the working context.
    * Non-Windows - On OS's other than Windows, HijackArgs does not contain an SP value. Instead since the HijackArgs struct lives on the stack, the SP is `&hijackArgs + sizeof(HijackArgs)`. This value is also copied over.
* x86 - On x86, HijackArgs contains a list of register values instead of the CalleeSavedRegister struct. These values are copied over to the working context. The SP copied over to the working context and found using `SP = &hijackArgs + sizeof(HijackArgs)`.
* arm64 - Unlike on x64, on arm64 HijackArgs contains a list of register values instead of the CalleeSavedRegister struct. These values are copied over to the working context. The SP is fetched using the same technique as on x64 non-Windows where `SP = &hijackArgs + sizeof(HijackArgs) + (hijackArgsSize % 16)` and is copied over to the working context. Note: `HijackArgs` may be padded to maintain 16 byte stack alignment.
* arm - Similar to arm64, HijackArgs contains a list of register values. These values are copied over to the working context. The SP is fetched using the same technique as arm64 where `SP = &hijackArgs + sizeof(HijackArgs) + (hijackArgsSize % 8)` and is copied over to the working context. Note: `HijackArgs` may be padded to maintain 8 byte stack alignment.

#### TailCallFrame

TailCallFrames only appear on x86 Windows. They hold a `CalleeSavedRegisters` struct as well as a `ReturnAddress`. While the stack pointer is not directly contained in the TailCallFrame structure, it will be on the stack immediately following the Frame (found at the address of the Frame + size of the Frame). To process these Frames, update all of the registers in `CalleeSavedRegisters`, the instruction pointer from the stored return address, and the stack pointer from the address saved on the stack.

**Return Address**: Read from the `ReturnAddress` field directly.

### APIs

The majority of the contract's complexity is the stack walking algorithm (detailed above) implemented as part of `CreateStackWalk`.
The `IEnumerable<IStackDataFrame>` return value is computed lazily.

```csharp
IEnumerable<IStackDataFrameHandle> CreateStackWalk(ThreadData threadData);
```

The rest of the APIs convey state about the stack walk at a given point which fall out of the stack walking algorithm relatively simply.

`GetRawContext` retrieves the raw Windows style thread context of the current frame as a read-only span.
The size and shape of the context is platform dependent.

* On Windows the context is defined directly in Windows header `winnt.h`. See [CONTEXT structure](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-context) for more info.
* On non-Windows platform the context's are defined in `src/coreclr/pal/inc/pal.h` and should mimic the Windows structure.

This context is not guaranteed to be complete. Not all capital "F" Frames store the entire context, some only store the IP/SP/FP. Therefore, at points where the context is based on these Frames it will be incomplete.
```csharp
ReadOnlySpan<byte> GetRawContext(IStackDataFrameHandle stackDataFrameHandle);
```

`GetFrameAddress` gets the address of the current capital "F" Frame. This is only valid if the `IStackDataFrameHandle` is at a point where the context is based on a capital "F" Frame. For example, it is not valid when when the current context was created by using the stack frame unwinder.
If the Frame is not valid, returns `TargetPointer.Null`.

```csharp
TargetPointer GetFrameAddress(IStackDataFrameHandle stackDataFrameHandle);
```


`GetFrameName` gets the name associated with a `nuint` FrameIdentifier from the Globals stored in the contract descriptor. If no associated Frame name is found, it returns an empty string.
```csharp
string GetFrameName(TargetPointer frameIdentifier);
```

`GetMethodDescPtr(TargetPointer framePtr)` returns the method desc pointer associated with a Frame. If not applicable, it returns TargetPointer.Null.
* For FramedMethodFrame and most of its subclasses the methoddesc is accessible as a pointer field on the object (MethodDescPtr). The two exceptions are PInvokeCalliFrame (no valid method desc) and StubDispatchFrame.
  * StubDispatchFrame's MD may be either found on MethodDescPtr, or if this field is null, we look it up using a method table (RepresentativeMTPtr) and MT slot (RepresentativeSlot).
* InlinedCallFrame also has a field from which we draw the method desc; however, we must first do some validation that the data in this field is valid.
* MD is not applicable for other types of frames.
```csharp
TargetPointer GetMethodDescPtr(TargetPointer framePtr)
```

`GetMethodDescPtr(IStackDataFrameHandle stackDataFrameHandle)` returns the method desc pointer associated with a `IStackDataFrameHandle`. Note there are two major differences between this API and the one above that operates on a TargetPointer.
* This API can either be at a capital 'F' frame or a managed frame unlike the TargetPointer overload which only works at capital 'F' frames.
* This API handles the special ReportInteropMD case which happens under the following conditions
    1. The dataFrame is at an `InlinedCallFrame`
    2. The dataFrame is in a `SkippedFrame` state
    3. The InlinedCallFrame's return address is managed code
    4. The InlinedCallFrame's return address method has a MDContext arg

  In this case, we report the actual interop MethodDesc. A pointer to the MethodDesc immediately follows the InlinedCallFrame in memory.
This API is implemented as follows:
1. Try to get the current frame address `framePtr` with `GetFrameAddress`.
2. If the address is not null, compute `reportInteropMD` as listed above. Otherwise skip to step 5.
3. If `reportInteropMD`, dereference the pointer immediately following the InlinedCallFrame and return that value.
4. If `!reportInteropMD`, return `GetMethodDescPtr(framePtr)`.
5. Check if the current context IP is a managed context using the ExecutionManager contract. If it is a managed context, use the ExecutionManager context to find the related MethodDesc and return the pointer to it.
```csharp
TargetPointer GetMethodDescPtr(IStackDataFrameHandle stackDataFrameHandle)
```

`GetFrames(TargetPointer threadPointer)` walks the thread's explicit (capital "F") Frame chain and yields a `StackFrameData` describing each Frame.

```csharp
public enum InternalFrameType
{
    None,
    M2U,
    U2M,
    FuncEval,
    InternalCall,
    ClassInit,
    Exception,
    JitCompilation,
}

public record struct StackFrameData(
    TargetPointer FrameAddress,
    TargetPointer FrameIdentifier,
    InternalFrameType InternalFrameType);
```

`GetFrames` yields one entry for every Frame in the chain.

`InternalFrameType` is computed per Frame based on the FrameType.

| Frame subclass | `InternalFrameType` |
| --- | --- |
| `FaultingExceptionFrame`, `SoftwareExceptionFrame` | `Exception` |
| `DebuggerClassInitMarkFrame` | `ClassInit` |
| `PrestubMethodFrame` | `JitCompilation` |
| `FuncEvalFrame` | `FuncEval` |
| `DebuggerU2MCatchHandlerFrame` | `U2M` |
| `DynamicHelperFrame` | `InternalCall` |
| `FramedMethodFrame`, `DebuggerExitFrame`, `PInvokeCalliFrame`, `CallCountingHelperFrame`, `ExternalMethodFrame`, `InterpreterFrame` | `M2U` |
| `InlinedCallFrame` with `FrameHasActiveCall` | `M2U` |
| `InlinedCallFrame` without an active call, `StubDispatchFrame`, all other Frame types | `None` |

```csharp
IEnumerable<StackFrameData> GetFrames(TargetPointer threadPointer)
```

`IsExceptionHandlingHelperInlinedCallFrame(TargetPointer frameAddress)` returns `true` if the Frame at the given address is an `InlinedCallFrame` that was installed by the new exception handling helpers.

A Frame qualifies when all of the following hold:
1. The Frame's identifier identifies it as an `InlinedCallFrame`.
2. `InlinedCallFrame::FrameHasActiveCall` is true (the frame's `CallerReturnAddress` is non-null and, on x86, `CallSiteSP` is non-null).
3. The low bits of the `Datum` field match `InlinedCallFrameMarker::ExceptionHandlingHelper` (`1`). The marker shares the low bits used by `InlinedCallFrameMarker::Mask`.

```csharp
bool IsExceptionHandlingHelperInlinedCallFrame(TargetPointer frameAddress)
```

`GetDebuggerEvalData(TargetPointer funcEvalFrameAddress)` reads the `DebuggerEval` referenced by a `FuncEvalFrame` and returns the metadata token and Assembly pointer the eval is rooted in. This is the data the debugger needs to populate `cStubFrame` entries for `FuncEval`.

```csharp
public record struct DebuggerEvalData(
    uint MethodToken,
    TargetPointer AssemblyPtr);
```

The implementation is:
1. Read the `FuncEvalFrame` at `funcEvalFrameAddress` and follow `DebuggerEvalPtr` to the underlying `DebuggerEval`.
2. Return `(DebuggerEval.MethodToken, DebuggerEval.AssemblyPtr)`.

```csharp
DebuggerEvalData GetDebuggerEvalData(TargetPointer funcEvalFrameAddress)
```

`GetInstructionPointer` returns the instruction pointer (IP) from the current frame's context. This is the address of the instruction being executed (or about to be executed) in the method associated with this frame.
```csharp
TargetCodePointer GetInstructionPointer(IStackDataFrameHandle stackDataFrameHandle)
```

`GetRuntimeFramePointer` returns the debugger frame pointer that uniquely identifies the current frame. On x64 it is the current stack pointer. On ARM, ARM64, RISCV64, and LoongArch64 it is the caller stack pointer; for interpreted frames the caller stack pointer is the parent `InterpMethodContextFrame` (including the zeroed root frame of an interpreter activation), or the owning `InterpreterFrame` when there is no parent, matching native `VirtualUnwindInterpreterCallFrame`. On x86, frameless managed methods use the unwound stack pointer minus the callee-popped argument size and one pointer, while runtime-unwindable native markers use the return-address slot from the recovered hijacked context.

```csharp
TargetPointer GetRuntimeFramePointer(IStackDataFrameHandle stackDataFrameHandle)
```

`GetStackPointer` returns the stack pointer from the current frame's context.

```csharp
TargetPointer GetStackPointer(IStackDataFrameHandle stackDataFrameHandle)
```

`GetContextFramePointer` returns the base pointer register from the current frame's context: EBP on x86, RBP on x64, and the platform frame-pointer register on other architectures.

```csharp
TargetPointer GetContextFramePointer(IStackDataFrameHandle stackDataFrameHandle)
```

Each `IStackDataFrameHandle` also exposes `IsInterrupted` and `HasFaulted`. `IsInterrupted` is true when the current managed frame was reached through an exception Frame. `HasFaulted` is true when that exception Frame is a `FaultingExceptionFrame` whose saved context still has `CONTEXT_EXCEPTION_ACTIVE` set.

`WalkStackReferences` walks the entire managed stack and enumerates all live GC references at each frame. It returns a list of `StackReferenceData` describing each GC-tracked slot (its address, whether it's an interior pointer, and the register/stack location). When `resolveInteriorPointers` is true, interior references are resolved to their containing objects. This API is the primary consumer for `SOSDacImpl.GetStackReferences`.

```csharp
IReadOnlyList<StackReferenceData> WalkStackReferences(
    ThreadData threadData,
    bool resolveInteriorPointers)
```

The implementation uses the same stack walk algorithm as `CreateStackWalk`, but integrates the GC-aware `Filter` directly (rather than consuming pre-generated frames) and performs GC reference enumeration at each frame. See [GC Stack Reference Scanning](#gc-stack-reference-scanning) for details.

`GetContext` returns a thread context by trying three sources in order: (1) the debugger filter context from `ThreadData.DebuggerFilterContext` (when `ThreadContextSource.Debugger` is requested), (2) the OS thread context via `TryGetThreadContext`, or (3) a context derived from walking the explicit Frame chain (`Thread::Frame` linked list), returning the first frame that yields a usable context:
* If the current Frame is an `InterpreterFrame`, clear the context and update it from the Frame. Return the resulting bytes.
* Otherwise, clear the context and update it from the current Frame; accept the context when both the stack pointer and instruction pointer are non-zero (e.g. `RedirectedThreadFrame`, `InlinedCallFrame`, `DynamicHelperFrame`). Mark `RawContextFlags = FullContextFlags` so callers know SP/PC/FP are valid.

If no Frame in the chain produces a usable context (thread is not running managed code), a zeroed context of the target architecture's size is returned.

`GetRedirectedContextPointer` returns the saved `TargetContext` pointer carried by the head Frame when that Frame is a `RedirectedThreadFrame` (a `ResumableFrame`). Otherwise it returns `TargetPointer.Null`.

`GetFuncletRootId` returns the caller stack pointer for a non-funclet frame and sets `parentNativeOffset` to zero. For a funclet, it performs a secondary stack walk that skips intervening funclets and returns the caller stack pointer and relative native offset of the parent method frame. If that parent cannot be located because it has already been unwound, the method returns the current frame's caller stack pointer and sets `parentNativeOffset` to zero.

`GetExactGenericArgsToken` recovers the exact generic instantiation context for the current frameless managed frame, mirroring native `CrawlFrame::GetExactGenericArgsToken`. It returns `TargetPointer.Null` unless the frame is `Frameless`, has a `MethodDesc`, and that method is shared by generic instantiations (`GetGenericContextLoc != None`). When applicable it:

1. Selects the platform GC-info decoder, or the interpreter GC-info decoder for `CodeKind.Interpreter`, and requests the location through `IGCInfo.TryGetGenericContextStorage`.
2. Reads the returned location through one common path:
   * `Register`: read the register identified by `RegisterName` or `RegisterNumber` and use its value directly.
   * `StackPointerRelative`: read memory at SP plus the signed offset.
   * `RegisterRelative`: read the base register identified by `RegisterName` or `RegisterNumber` and then memory at that value plus the signed offset.
   * `InterpreterArgumentRelative`: read memory at `InterpMethodContextFrame.Stack` plus the signed offset. The stack walker exposes that argument-block base as the synthetic context frame pointer.
3. For a `ThisPtr` context, treats the recovered value as the object reference and returns its `MethodTable`. For `InstArgMethodDesc` and `InstArgMethodTable`, the recovered value is already the exact token.

The architecture-specific storage lookup preserves the native paths:

* Non-x86 JIT code uses the generic-context stack slot decoded from GC info, relative to the decoded numeric stack-base register or SP.
* x86 rejects prolog and epilog offsets. Explicit instantiation arguments use the named EBP-relative native `GetParamTypeArgOffset` calculation. Context-from-`this` replays the fully or partially interruptible transition stream to recover `thisPtrResult`; if a register currently describes `this`, its numeric x86 register identifier is returned. Otherwise, it uses the first untracked slot and the same EBP/ESP plus pushed-depth address calculation as `EECodeManager::GetInstance`.
* Interpreted explicit contexts use the GC-info offset relative to the interpreter argument block. Context-from-`this` uses offset zero, matching `InterpreterCodeManager::GetInstance`'s `*(OBJECTREF*)frame->pStack`.

Explicit runtime `FramedMethodFrame` recovery remains outside this API. Native uses `FramedMethodFrame::GetThis` / `GetParamTypeArg`, whose signature-dependent `ArgIterator` placement is not currently represented by the cDAC contracts.


#### CreateStackWalk with a caller-provided CONTEXT

`CreateStackWalk(ThreadData, byte[], bool isFirst)` seeds the walker from `contextBuffer` rather than from the thread's saved CONTEXT. `isFirst` (default `true`) is used to determine whether the walker starts with internal state `isFirst` set to true.

1. Compute the caller SP by cloning the seed context and unwinding the clone.
2. Iterate the explicit Frame chain; update context from the first Frame `>= callerSP` (on non-x86) or after the additional ReturnAddress/FP cross-check See [text](https://github.com/dotnet/runtime/blob/ad50b412069ee7f274c585d191df797ac5548525/src/coreclr/vm/stackwalk.cpp#L1238). Do not update if no Frame meets these criteria.
3. For every Frame whose `GetCurrentReturnAddress() == seedIP`, rewrite the seed context via `UpdateContextFromCurrentFrame` and record the matched Frame type.
4. After the loop, if a match was found, override the first walker state `IsFirst` (true for `ResumableFrame`/`RedirectedThreadFrame`, and for `HijackFrame` on non-x86), `IsInterrupted` (true for `FaultingExceptionFrame`/`SoftwareExceptionFrame`), and `HasFaulted` (true only for a `FaultingExceptionFrame` whose rewritten context still has `CONTEXT_EXCEPTION_ACTIVE` set).

The frame iterator is left positioned at the first Frame `>= callerSP`, if such a frame exists.

#### Hijack-stub recovery in `Next()`

The runtime installs a small set of redirect/hijack stubs whose code blocks are tracked in `Debugger::s_hijackFunction`. When the walker is stopped at one of these stubs (state is `InitialNativeContext` or `NativeMarker` and the IP falls inside one of the tracked ranges), the on-thread CONTEXT does not represent the real pre-hijack execution state — the real CONTEXT was stashed on the stack by the stub at entry. `Next()` recovers it before continuing.

The recovery step is driven by `IDebugger.GetHijackKind(controlPC)`, which returns a `HijackKind`:

* `HijackKind.None` — the IP is not inside any tracked stub; `Next()` does nothing special. WASM has no hijack stubs; its `Debugger` contract reports `HijackKind.None` for every IP.
* `HijackKind.UnhandledException` — the IP is inside the `ExceptionHijack` stub. The saved `PT_CONTEXT*` is at `*SP` (the stub pushed it directly), so the implementation reads `*context.StackPointer`.
* `HijackKind.Other` — the IP is inside another redirect stub. The saved `PT_CONTEXT*` is at a fixed offset from SP or FP, matching the `REDIRECTSTUB_*` constants.

When a non-`None` `HijackKind` is returned, the walker:

1. Reads the saved CONTEXT pointer from the appropriate stack slot, then materializes a fresh `IPlatformAgnosticContext` from target memory at that address.
2. Reclassifies the walker state from the recovered IP.
3. Re-runs the CONTEXT/Frame-chain reconciliation step (see [CreateStackWalk with a caller-provided CONTEXT](#createstackwalk-with-a-caller-provided-context)) against the freshly created `FrameIterator`, then writes back the updated walker state.

### GC Stack Reference Scanning

`WalkStackReferences` scans the stack for GC references by walking through each frame and reporting live object references and interior pointers, then reporting the thread's GCFrame (GCPROTECT) chain and in-flight exception (ExInfo) chain. This mirrors the GC's own root enumeration, `ScanStackRoots`.

#### Stack Walk Integration

The GC reference walk uses the `Filter` function to drive the stack walk. `Filter` is a port of native `StackFrameIterator::Filter` (with `GC_FUNCLET_REFERENCE_REPORTING` mode) that handles funclet-to-parent frame transitions, exception tracker correlation, and determines whether each frame should report GC references. Unlike `CreateStackWalk` which yields all frames, `Filter` calls `Next()` directly and may skip frames that don't contribute GC roots.

Key state tracked during the walk:

- **IsInterrupted**: Set when transitioning to a managed frame from a `FaultingExceptionFrame` or `SoftwareExceptionFrame` (frames with `FRAME_ATTR_EXCEPTION`). When true, the managed frame's GC enumeration uses `ExecutionAborted` mode, which causes the GcInfoDecoder to skip live slot reporting at non-interruptible offsets.
- **LastProcessedFrameType**: Records the frame type when processing `Frame` state, so `UpdateState` can detect exception frames during the transition to `Frameless`.
- **IsFirst**: Preserved during skipped frame processing (native `SFITER_SKIPPED_FRAME_FUNCTION` does not modify `IsFirst`), ensuring the subsequent managed frame is still treated as the leaf/active frame.
- **GetReturnAddress gating**: In `Frame` state, `UpdateContextFromFrame` is only called when `GetReturnAddress()` returns a non-null value. This matches native behavior where the context is only updated when the frame has a valid return address.

#### Per-Frame GC Enumeration

At each frame yielded by `Filter`, the walk determines whether to scan for GC references:

**Managed (frameless) frames** use `EnumGcRefsForManagedFrame`:

1. Get the code block handle and relative offset from the `ExecutionManager` contract.
2. Decode the GCInfo for the code block via the `GCInfo` contract, with the interpreter encoding for interpreted code and the platform encoding otherwise. Interpreted stack slots are always frame-register relative, where the frame pointer is the `InterpMethodContextFrame`'s `Stack`. A slot at or above the `Stack` of an active callee (`NextPtr` with a non-null `Ip`) belongs to the callee and is not reported.
3. Determine `GcSlotEnumerationOptions`: set `IsActiveFrame` if this is the leaf frame (`IsFirst`), `IsExecutionAborted` if the frame was interrupted, `IsParentOfFuncletStackFrame` if funclet GC reporting was delegated to the parent, `SuppressUntrackedSlots` if the code block is a filter funclet of compiled code. An interpreted filter runs in its own data stack frame, so its untracked slots are reported.
4. **Catch handler offset override**: When `ShouldParentFrameUseUnwindTargetPCforGCReporting` is set (parent frame resuming from a catch handler), the GC liveness offset is overridden to the first interruptible point within the catch handler clause range. This uses `GetInterruptibleRanges` from the `GCInfo` contract. See [How EH affects GC info/reporting](../coreclr/botr/clr-abi.md#how-eh-affects-gc-inforeporting) for background on why this override is needed.
5. Call `GcInfoDecoder.EnumerateLiveSlots` with the computed offset and flags to report all live register and stack slots. See the [GCInfo contract — EnumerateLiveSlots](./GCInfo.md#enumerateliveslots) for details on the algorithm.

**Capital "F" Frames** use `GcScanRoots`, which dispatches based on frame type:

- **StubDispatchFrame / ExternalMethodFrame**: Resolve GCRefMap via `FindGCRefMap` using the frame's `Indirection` pointer, otherwise fall back to signature-based scanning.
- **DynamicHelperFrame**: Use flag-based scanning (`DynamicHelperFrameFlags`).
- **PrestubMethodFrame / CallCountingHelperFrame**: Read `MethodDesc.CodeData` from the frame's `MethodDescPtr`, then use `MethodDescCodeData.GCRefMap` if both pointers are non-null. If no map is available, use signature-based scanning.
- **InterpreterFrame**: Report the address of the frame's `Continuation` field. If the target's data descriptor has no `InterpreterFrame.Continuation` field, nothing is reported for the frame, so the continuation root is missed on those runtimes.
- Other frame types: No GC roots to report.

See [GCRefMap Format and Resolution](#gcrefmap-format-and-resolution) for the GCRefMap scanning path. The signature-based scanning fallback (`PromoteCallerStack`) uses `CallingConvention.TryComputeArgGCRefMapBlob`. If the target data does not provide enough signature layout information, the frame is marked as deferred.

#### GCFrame and Exception Tracker Roots

After walking the thread's frames, `WalkStackReferences` reports two additional sets of roots that the GC keeps alive but that are not surfaced by per-frame GC info (matching native `gcenv.ee.cpp` `ScanStackRoots`):

- **GCFrame (GCPROTECT) chain**: starting from `Thread.GCFrame` (obtained via the `Thread` contract's `GetThreadData`), each `GCFrame` is walked via its `Next` pointer until TargetPointer.Null is reached. For each node, the `NumObjRefs` slots starting at `ObjRefs` are reported, applying the node's `GCFlags` (`GC_CALL_INTERIOR` / `GC_CALL_PINNED`) as the promotion flags. This mirrors native `GCFrame::GcScanRoots`.
- **Exception tracker (ExInfo) chain**: starting from the thread's exception tracker, each in-flight exception object (the current one and any superseded/nested ones reached via `PreviousNestedInfo`) is reported through its thrown-object slot.

Both sets carry a non-zero, stack-resident `Source` and `StackPointer` set to the GCFrame / ExInfo node address (the node lives on the stack). A `GCFrame` node belongs to a separate chain from the explicit `Frame` chain, and an ExInfo node is likewise not a capital-F `Frame`, so neither is reported with the `Frame` source type. Both use the `Other` source type, which marks a root reported outside the per-frame walk.

### GCRefMap Format and Resolution

A **GCRefMap** is a compact per-callsite encoding that describes which stack slots in a `TransitionBlock` contain GC references. GCRefMaps are pre-computed by the ReadyToRun compiler and stored in the PE image's import section auxiliary data.

Lazy method-entry resolution can cache an import's map in the target's `MethodDescCodeData.GCRefMap`.
The cached pointer remains valid because collectible modules do not participate in ReadyToRun.
It describes the exact, non-wrapper method's incoming calling convention and can be reused by
prestub and call-counting frames, including after code-version transitions. It must not be reused
for dispatch frames, which can suppress a hidden instantiation argument. A cached map does not
imply that the method's signature value types have been loaded for ABI lowering or signature-based
scanning. If the field is absent or null, readers retain the signature-based fallback.

The GCRefMap encoding format — including token values, bit encoding, lookup table structure, and per-architecture position semantics — is documented in the [ReadyToRun format specification](../coreclr/botr/readytorun-format.md#readytorun_import_sectionsauxiliarydata).

#### Resolution Flow

GCRefMap resolution from a frame's `Indirection` pointer proceeds as follows:

1. Call `FindReadyToRunModule(indirection)` (see [ExecutionManager contract](./ExecutionManager.md)) to find the ReadyToRun module containing the import slot.
2. Load the module's `ReadyToRunInfo` to access the import section array.
3. Compute the RVA of the indirection address: `rva = indirection - imageBase`, where `imageBase` is the `LoadedImageBase` of the `ReadyToRunInfo`'s `CompositeInfo`.
4. Search through `READYTORUN_IMPORT_SECTION` entries to find the section containing the RVA.
5. Compute the slot index within the section: `index = (rva - sectionVA) / entrySize`.
6. If the section has the `GCRefMap` flag (`0x0008`), read the DWORD at `imageBase + Signatures + index * 4`. This RVA points directly to the GCRefMap prefix of the import signature.
7. Otherwise, for older images, use the section's `AuxiliaryData` RVA to locate the GCRefMap lookup table, then use stride-based lookup (stride = 1024) plus linear scan to find the specific entry.

#### Slot Mapping

GCRefMap positions map to `TransitionBlock` offsets using the formula:

```csharp
slotAddress = transitionBlockPtr + FirstGCRefMapSlot + (position * pointerSize)
```

Where `FirstGCRefMapSlot` is the byte offset in the `TransitionBlock` where GCRefMap slot enumeration begins (platform-dependent: on ARM64 it is the return buffer argument register offset; on other platforms it is the argument registers offset).

### x86 Specifics

The x86 platform has some major differences to other platforms. In general this stems from the platform being older and not having a defined unwinding codes. Instead, to unwind managed frames, we rely on GCInfo associated with JITted code. For the unwind, we do not defer to a 'Windows like' native unwinder, instead the custom unwinder implementation was ported to managed code.

#### GCInfo Parsing
The GCInfo structure is encoded using a variety of formats to optimize for speed of decoding and size on disk. For information on decoding and parsing refer to [GC Information Encoding for x86](../coreclr/jit/jit-gc-info-x86.md).

The x86 GCInfo decoder lives under the [GCInfo contract](GCInfo.md) at `src/native/managed/cdac/Microsoft.Diagnostics.DataContractReader.Contracts/Contracts/GCInfo/X86/` (`X86GCInfo` and the supporting `InfoHdr`, `GCArgTable`, `GCTransition`, `CallPattern`, `GCInfoTargetExtensions` types). It is shared between the GCInfo contract (which exposes the offset-independent queries `GetCodeLength` / `GetStackBaseRegister` / `GetCalleePoppedArgumentsSize` for SOS callers) and the x86 stack walker (which constructs `X86GCInfo` directly with a `relativeOffset` to access offset-bound state — `IsInProlog`, `IsInEpilog`, `PrologOffset`, `EpilogOffset`, `PushedArgSize` — that is not exposed through `IGCInfoDecoder`).

#### Unwinding Algorithm

The x86 architecture uses a custom unwinding algorithm defined in `gc_unwind_x86.inl`. The cDAC uses a copy of this algorithm ported to managed code in `X86Unwinder.cs`.

Currently there isn't great documentation on the algorithm, beyond inspecting the implementations.

## Version 2

Version 2 supports cached method-entry and virtual declaration-map lookup for
`PrestubMethodFrame`, `CallCountingHelperFrame`, and `StubDispatchFrame`. Compatible maps
supply argument roots and, on x86, the stack-pop count without resolving the method signature.
If no compatible map is available, the signature-based path is retained. GC root enumeration
and x86 frame unwinding first use the frame's saved lookup result, if complete.
Otherwise they use the same metadata-only lookup. Import maps on
`ExternalMethodFrame` and `StubDispatchFrame` take precedence over method-entry maps.

The runtime publishes Version 2 when ReadyToRun imports can leave signature layouts unloaded.
An older reader must not apply Version 1's signature-only algorithm to such a target.

Version 2 also changes how x64 HijackFrames are read. The runtime's x64 `HijackArgs` mirrors the
frame that the GC suspension hijack targets of both CoreCLR and NativeAOT push, so it no longer
embeds a `CalleeSavedRegisters` struct or, on Windows, an `Rsp` field. Instead it describes each
saved nonvolatile register with its own field, in the same way as arm64. The reader copies these
register values to the working context. HijackArgs ends with the return address on the stack on
all x64 platforms, so the SP is `&hijackArgs + sizeof(HijackArgs)`.

The API surface and all other stack-walking algorithms are unchanged.

### Contextual receiver token

`GCRefMap` tokens `THIS_REF` (value 5) and `THIS_BYREF` (value 6) describe whether the original
call site's receiver was an object reference or an interior pointer. They use the two-bit
escape followed by extended integer 5 or 7 respectively; neither consumes an extra bit.
`VASIG_COOKIE` moves from value 5 to value 7, whose extended integer 9 takes two groups.
Tokens 0 through 4 retain their encoding. A target publishing Version 1 retains the old
value 5 for `VASIG_COOKIE`; the reader normalizes this token when decoding target maps.
The receiver interpretation can be overridden by the frame:

- `ExternalMethodFrame` uses the encoded fallback.
- `StubDispatchFrame` always reports an object reference.
- `PrestubMethodFrame` and `CallCountingHelperFrame` report an interior pointer only when
  the method's owning type is a value type and the method is not an unboxing stub.

All supported ReadyToRun instance import maps use `THIS_REF` or `THIS_BYREF`: the runtime's minimum supported
ReadyToRun major version is 33. No per-map receiver-format flag or receiver-token validation is needed.
Signature-synthesized maps may continue to use concrete `REF` and `INTERIOR` tokens; synthetic
maps for explicit-context shared bodies are not eligible for declaration-map borrowing.
Signature-synthesized blobs retain the target's cookie encoding and are decoded accordingly.

### Loaded virtual declaration lookup

First try the method's own cached map. Non-dispatch method-entry frames can use an exact
map even for instantiated generic methods and bodies with an explicit method-descriptor
or method-table argument. Dispatch frames suppress hidden instantiation arguments, so their
own-map lookup requires the same eligibility as declaration-map borrowing below.
If no compatible own map exists, reject methods with a method instantiation and, for
non-dispatch bodies, methods whose generic context is an explicit argument. For an instance method,
enumerate the owning type's method definitions for the same slot, excluding unboxing stubs.
Try every matching definition until a shareable map is found, then search ancestors in
nearest-to-farthest order while the slot remains virtual in each type. An interface searches
only its own definitions. Do not use the current vtable entry or restrict the search to the
ultimate slot introducer: publication can attach a map to an overriding call declaration.

Declaration-map eligibility is determined from loaded method metadata: reject method
instantiations and methods requiring an explicit method-descriptor or method-table argument.
Return an eligible method's raw cached map without decoding its contents. Skip missing or
ineligible maps and continue searching same-slot definitions and eligible ancestors.
Publication attaches an import map directly to the already-resolved call declaration,
without traversing the hierarchy, decoding maps, or checking an image-format flag during
preparation. The runtime rejects images predating the contextual-receiver format; legacy
concrete import-map rejection is not part of Version 2 lookup.
If lookup in the method's owning type fails during root enumeration, obtain the actual receiver
type from the saved `this` object for reference types, boxed wrappers, and dispatch frames. Do not dereference
`this` for object-returning constructors (String constructors and synthetic array
constructors), static methods, excluded generic bodies, or unboxed value-type bodies.
Ordinary instance constructors have a receiver and are eligible for receiver-based lookup.
The live runtime saves successful lookups and completed misses on the frame before
reporting argument roots. A single pointer field holds null for an uninitialized lookup,
an all-ones target pointer for a completed miss, or the map address for a successful lookup.
The runtime uses volatile loads and stores to publish the complete result in one operation
to concurrent walkers. Changing the frame's method or representative dispatch slot
invalidates the saved result by resetting the pointer to null.
Both root scanning and native x86 unwinding complete the lookup on the first walk.
The marking walk precedes relocation, so subsequent walks reuse the saved result even if
the receiver root now contains its future address.
An uninitialized lookup during native relocation violates this ordering invariant and
asserts in checked builds; retail builds still restrict such a lookup to method metadata.
Relocation can update a root before the object has moved, so it must not repeat receiver
lookup. Diagnostic readers never write this cache. They consume a completed saved result,
including null, before looking for another map. If the lookup is uninitialized, a
diagnostic unwind may perform the same metadata and receiver lookup as the first live
walk: relocation that needed this lookup would already have completed it during marking.
This lets x86 unwind before the first GC without requiring signature layouts that
map-based preparation deliberately left unloaded. A completed miss retains signature fallback.
For diagnostic receiver eligibility, recognize String constructors from their String owning
type and instance-initializer metadata (`RTSpecialName` and `.ctor`), and synthetic array
constructors from their array-method kind. Missing String method metadata prevents receiver
lookup for that method; it does not prevent receiver lookup for methods on other types.
A String constructor frame can retain the instance constructor MethodDesc even though its
actual static-factory ABI supplies no receiver.

When the method belongs to an interface, first find its exact interface method-table pointer
and source slot in the receiver hierarchy's dispatch maps. Normalize the matching target slot
through the final receiver's vtable to obtain the actual implementation MethodDesc, then search
its owning type and eligible ancestors for same-slot declaration maps. Interface and class
slot ordinals are not interchangeable. If resolution fails, no map can be shared.

For subsequent dispatch-map comparisons, match methods by defining module and metadata token,
async-variant and return-dropping-variant identity, and canonical owning MethodTable identity.
Do not compare slot ordinals alone or blindly search the receiver's raw target slot: an
inherited nonvirtual method can have the same ordinal as an unrelated derived virtual method.

For the receiver and each parent:

1. Locate its dispatch map at `AuxiliaryData + sizeof(MethodTableAuxiliaryData)` when
   `MTFlags2 & 0x4` is set; otherwise consult its canonical method table. Interpret the encoded
   map in the original, actual method-table context.
2. For each class alias `(source, target)`, normalize both endpoints through the final receiver's
   vtable. If either method matches the implementation's definition and canonical owner, try
   shareable maps from both same-slot declaration searches beginning at the map-owning type,
   including overriding declarations on eligible ancestors.
3. For each interface entry whose target normalizes to the same implementation definition and
   canonical owner, read the interface pointer from the map owner's `InterfaceMap[typeID - 1]`,
   then try the interface's source-slot declaration map. Each interface array element is one
   target pointer.

Missing final receiver vtable methods do not match. If lookup finds no map, retain the
signature-based fallback and deferred-frame behavior described above.

The native runtime can memoize a successful complex lookup in the target method's existing
`MethodDescCodeData.GCRefMap` when the method requires no instantiation argument, without
allocating code data. cDAC and DAC do not write this cache.
The reader consumes a preexisting native memoized map through the own-cached-map path above.

### Dispatch-map encoding

Dispatch integers are MSB-first: count leading ones before a zero, at most five. Read
`(1 << ones) - 1` payload bits and add the corresponding base from
`[0, 1, 3, 11, 139, 32907]`. Invalid prefixes are rejected.

The Version 2 header is `(numberOfInterfaceTypes << 1) | hasClassAliases`. When the low bit
is set, read an alias count and that many absolute `(sourceSlot, targetSlot)` pairs.
The interface portion is unchanged: each type group encodes a type-ID delta plus one,
entry count, and a `hasNegatives` bit. Type IDs start at -1. Source and target slots start
at -1 within each group and use deltas plus one. If negative target deltas are enabled,
decode `0 -> 0, 1 -> +1, 2 -> -1, 3 -> +2, ...`. Version 1 does not perform virtual
declaration-map lookup.

### Data descriptor and dependency changes from `c1`

<!-- BEGIN GENERATED: usage contract=StackWalk version=c2 diff-from=c1 -->
### Data descriptor changes from `c1`

| Change | Data Descriptor | Field | Type | Meaning |
| --- | --- | --- | --- | --- |
| Added | `MethodTableAuxiliaryData` | *(type size)* | `uint32` | Size of the auxiliary data before the inline encoded dispatch map |

### Global variable changes from `c1`

_No changes._

### Contract dependency changes from `c1`

_No changes._
<!-- END GENERATED: usage contract=StackWalk version=c2 diff-from=c1 -->
