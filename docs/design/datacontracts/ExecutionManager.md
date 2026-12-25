# Contract ExecutionManager

This contract is for mapping a PC address to information about the
managed method corresponding to that address.


## APIs of contract

```csharp
public struct CodeBlockHandle
{
    public readonly TargetPointer Address;
    public CodeBlockHandle(TargetPointer address) => Address = address;
}
```

```csharp
    // Collect execution engine info for a code block that includes the given instruction pointer.
    // Return a handle for the information, or null if an owning code block cannot be found.
    CodeBlockHandle? GetCodeBlockHandle(TargetCodePointer ip);
    // Get the method descriptor corresponding to the given code block
    TargetPointer GetMethodDesc(CodeBlockHandle codeInfoHandle);
    // Get the instruction pointer address of the start of the code block
    TargetPointer GetStartAddress(CodeBlockHandle codeInfoHandle);
    // Get the instruction pointer address of the start of the funclet containing the code block
    TargetPointer GetFuncletStartAddress(CodeBlockHandle codeInfoHandle);
    // Get the method region info (hot and cold code size, and cold code start address)
    void GetMethodRegionInfo(CodeBlockHandle codeInfoHandle, out uint hotSize, out TargetPointer coldStart, out uint coldSize);
    // Attempt to get the method desc of an entrypoint
    TargetPointer NonVirtualEntry2MethodDesc(TargetCodePointer entrypoint);
    // Map a method entry point to the code start that diagnostics report and that resolves through
    // GetCodeBlockHandle. Other addresses are returned unchanged.
    TargetCodePointer GetDiagnosticCodeStartFromEntryPoint(TargetCodePointer entryPoint);

    // Gets the unwind info of the code block at the specified code pointer
    TargetPointer GetUnwindInfo(CodeBlockHandle codeInfoHandle);
    // Gets the base address the UnwindInfo of codeInfoHandle is relative to
    TargetPointer GetUnwindInfoBaseAddress(CodeBlockHandle codeInfoHandle);
    // Gets the DebugInfo associated with the code block and specifies if the DebugInfo contains
    // the flag byte which modifies how DebugInfo is parsed.
    TargetPointer GetDebugInfo(CodeBlockHandle codeInfoHandle, out bool hasFlagByte);
    // Gets the GCInfo associated with the code block and its version
    void GetGCInfo(CodeBlockHandle codeInfoHandle, out TargetPointer gcInfo, out uint gcVersion);
    // Gets the offset of the codeInfoHandle inside of the code block
    TargetNUInt GetRelativeOffset(CodeBlockHandle codeInfoHandle);
    // Returns true if the instruction pointer is in managed code at a GC-safe point.
    bool IsGcSafe(TargetCodePointer instructionPointer);
    // Gets information about the specified JIT manager, or null when it is not present.
    JitManagerInfo? GetJitManagerInfo(JitManagerKind kind);
    // Walks the linked list of CodeHeapListNodes for the specified JIT manager.
    IEnumerable<ICodeHeapInfo> GetCodeHeapInfos(JitManagerKind kind);

    // Get the exception clause info for the code block
    List<ExceptionClauseInfo> GetExceptionClauses(CodeBlockHandle codeInfoHandle);

    // Get the size (in bytes) of stack-passed parameters at the call to the method
    uint GetStackParameterSize(CodeBlockHandle codeInfoHandle);

    // Extension Methods (implemented in terms of other APIs)
    // Returns true if the code block is a funclet (exception handler, filter, or finally)
    bool IsFunclet(CodeBlockHandle codeInfoHandle);
    // Returns true if the code block is specifically a filter funclet
    bool IsFilterFunclet(CodeBlockHandle codeInfoHandle);

    // Classify a code address as a known code kind (jitted, ReadyToRun, stub, etc.).
    // Returns Unknown if the address is not recognized.
    CodeKind GetCodeKind(TargetCodePointer codeAddress);
    // Finds the ReadyToRun module that contains the given address.
    TargetPointer FindReadyToRunModule(TargetPointer address);
```

```csharp
public struct JitManagerInfo
{
    public TargetPointer ManagerAddress;
    public uint CodeType;
    public TargetPointer HeapListAddress;
}

public enum JitManagerKind
{
    EE,
    Interpreter,
}
```

```csharp
public interface ICodeHeapInfo { }

public sealed class LoaderCodeHeapInfo : ICodeHeapInfo
{
    public TargetPointer HeapAddress { get; }
    public TargetPointer LoaderHeapAddress { get; }
}

public sealed class HostCodeHeapInfo : ICodeHeapInfo
{
    public TargetPointer HeapAddress { get; }
    public TargetPointer BaseAddress { get; }
    public TargetPointer CurrentAddress { get; }
}

public sealed class UnknownCodeHeapInfo : ICodeHeapInfo {}

// mirrors native enum that distinguishes code heap types
private enum CodeHeapType : byte
{
    LoaderCodeHeap = 0,
    HostCodeHeap = 1,
    UnknownCodeHeap = 0xff
}
```

```csharp
public struct ExceptionClauseInfo
{
    public enum ExceptionClauseFlags : uint
    {
        Unknown = 0,
        Fault = 0x1,
        Finally = 0x2,
        Filter = 0x3,
        Typed = 0x4
    }
    // NOTE: This clause type is set based on the JIT lowering of the code. This may not match the original IL flag.
    // For example, it is possible for the JIT to transform a finally into a fault clause.
    public ExceptionClauseFlags ClauseType;
    public bool? IsCatchAllHandler;
    public uint TryStartPC;
    public uint TryEndPC;
    public uint HandlerStartPC;
    public uint HandlerEndPC;
    public uint? FilterOffset;
    public uint? ClassToken;
    public TargetNUInt? TypeHandle;
    public TargetPointer? ModuleAddr;
}

public enum CodeKind : uint
{
    Unknown = 0,
    JumpStub = 1,
    DynamicHelper = 2,
    StubPrecode = 3,
    FixupPrecode = 4,
    VSD_DispatchStub = 5,
    VSD_ResolveStub = 6,
    VSD_LookupStub = 7,
    VSD_VTableStub = 8,
    CallCountingStub = 9,
    MethodCallThunk = 10,
    Jitted = 11,
    ReadyToRun = 12,
    Interpreter = 13,
    ThePreStub = 14,
    WrapperStub = 15,
    ShuffleThunk = 16
}
```

## Version 1

The execution manager uses two data structures to map the entire target address space to native executable code.
The [range section map](#rangesectionmap) is used to partition the address space into large chunks which point to range section fragments.  Each chunk is relatively large.  If there is any executable code in the chunk, the chunk will contain one or more range section fragments that cover subsets of the chunk.  Conversely if a massive method is JITed a single range section fragment may span multiple adjacent chunks.

Within a range section fragment, a [nibble map](#nibblemap) structure is used to map arbitrary IP addresses back to the start of the method (and to the code header which immediately preceeeds the entrypoint to the code).

WebAssembly ReadyToRun code uses encoded virtual IPs rather than linear-memory code addresses.
These ranges are registered in `VirtualIPRangeList`, not the range section map. A virtual-IP
lookup walks the intrusive list with cycle detection and a per-lookup budget of 65,536 nodes.
The budget bounds traversal work and visited-set growth for corrupt chains of distinct nodes;
it is a reader resource policy, not a native registration limit or proof of corruption.
It provides 64 times the headroom of the original 1,024-node budget while remaining finite.
Exactly 65,536 nodes may be traversed successfully. If the last permitted node has a non-null
`Next`, lookup fails closed before dereferencing that next node, even if a matching range has
already been found. This intentionally rejects longer lists, including otherwise valid ones.
Traversal continues after a match to detect ambiguity within the budget. Invalid
range structures, cycles, or multiple ranges containing the requested IP fail closed, and an
encoded virtual IP that is absent from the list does not fall through to the real-address map.
Module and ReadyToRun metadata are validated only for a range containing the requested IP.
In particular, registration publishes a range before assigning its module's `MinVirtualIP`;
an unrelated range in that state must not prevent lookup of already initialized modules.

ReadyToRun hot/cold mapping is optional: targets built without `FEATURE_COLD_R2R_CODE`,
including WebAssembly, omit `NumHotColdMap` and `HotColdMap`. An absent count is treated as
zero for method-index adjustment, relative-offset calculation, and method-region queries,
without reading the absent map. WebAssembly also omits `DelayLoadMethodCallThunks`;
virtual-IP ranges bypass native thunk classification.

<!-- BEGIN GENERATED: usage contract=ExecutionManager version=c1 -->
### Data descriptors used

| Data Descriptor | Field | Type | Meaning |
| --- | --- | --- | --- |
| `Bucket` | *(type size)* | `uint32` | Size of a hash map bucket in bytes |
| `Bucket` | `Keys` | `pointer` | Array of keys of `HashMapSlotsPerBucket` length |
| `Bucket` | `Values` | `pointer` | Array of values of `HashMapSlotsPerBucket` length |
| `CodeHeap` | `HeapType` | `uint8` | `uint8` discriminant identifying the concrete heap type |
| `CodeHeapListNode` | `CLRPersonalityRoutine` | `pointer` | Optional; present only on 64-bit non-WebAssembly targets. When non-null, this is the module base for a Windows dynamic function table; otherwise use `MapBase` |
| `CodeHeapListNode` | `EndAddress` | `pointer` | End address of the used portion of the code heap |
| `CodeHeapListNode` | `HeaderMap` | `pointer` | Bit array used to find the start of methods - relative to `MapBase` |
| `CodeHeapListNode` | `Heap` | `pointer` | Pointer to the `CodeHeap` object managed by this node |
| `CodeHeapListNode` | `MapBase` | `pointer` | Start of the map - start address rounded down based on OS page size |
| `CodeHeapListNode` | `Next` | `pointer` | Next node |
| `CodeHeapListNode` | `StartAddress` | `pointer` | Start address of the used portion of the code heap |
| `CodeRangeMapRangeList` | `RangeListType` | `int32` | Integer identifying the stub code block kind for this range list |
| `DynamicFunctionTable` | `Context` | `pointer` | Tagged pointer to the owning `EEJitManager`; low bits are flags |
| `DynamicFunctionTable` | `MinimumAddress` | `pointer` | Module base address covered by the dynamic function table |
| `EEExceptionClause` | *(type size)* | `uint32` | Size of an exception clause in bytes |
| `EEExceptionClause` | `Flags` | `uint32` | Exception clause flags (`COR_ILEXCEPTION_CLAUSE_*` bit flags) |
| `EEExceptionClause` | `HandlerEndPC` | `uint32` | Native offset of the end of the handler |
| `EEExceptionClause` | `HandlerStartPC` | `uint32` | Native offset of the start of the handler |
| `EEExceptionClause` | `TryEndPC` | `uint32` | Native offset of the end of the try block |
| `EEExceptionClause` | `TryStartPC` | `uint32` | Native offset of the start of the try block |
| `EEExceptionClause` | `TypeHandle` | `nuint` | Union field: TypeHandle (cached), ClassToken, or FilterOffset |
| `EEILException` | `Clauses` | `pointer` | Start address of the inline array of `EE_ILEXCEPTION_CLAUSE` entries |
| `EEJitManager` | `AllCodeHeaps` | `pointer` | Pointer to the head of the linked list of all code heaps managed by the JIT manager. The field is inherited from EECodeGenManager and has the same offset for EEJitManager and InterpreterJitManager. |
| `EEJitManager` | `StoreRichDebugInfo` | `uint8` | Boolean value determining if debug info associated with the JitManager contains rich info. |
| `ExceptionLookupTableEntry` | *(type size)* | `uint32` | Size of an exception lookup table entry in bytes |
| `ExceptionLookupTableEntry` | `ExceptionInfoRVA` | `uint32` | RVA of the exception clause data |
| `ExceptionLookupTableEntry` | `MethodStartRVA` | `uint32` | RVA of the method start |
| `FunctionTableIndexRangeSection` | `MinFunctionTableIndex` | `uint32` | First runtime-global shared function-table index owned by the R2R module |
| `FunctionTableIndexRangeSection` | `Next` | `pointer` | Pointer to the next registered WASM R2R function-table range |
| `FunctionTableIndexRangeSection` | `NumRuntimeFunctions` | `uint32` | Number of consecutive RUNTIME_FUNCTION entries owned by the R2R module |
| `FunctionTableIndexRangeSection` | `R2RModule` | `pointer` | Pointer to the Module that owns this function-table range |
| `HashMap` | `Buckets` | `pointer` | Pointer to the buckets of a `HashMap` |
| `HostCodeHeap` | `BaseAddress` | `pointer` | Pointer to the base of the committed memory region |
| `HostCodeHeap` | `CurrentAddress` | `pointer` | Pointer to the last available committed byte in the region |
| `ImageDataDirectory` | `Size` | `uint32` | Size of the data |
| `ImageDataDirectory` | `VirtualAddress` | `uint32` | Virtual address of the image data directory |
| `InterpreterRealCodeHeader` | `DebugInfo` | `pointer` | Pointer to the DebugInfo for interpreter code |
| `InterpreterRealCodeHeader` | `GCInfo` | `pointer` | Pointer to the GCInfo encoding for interpreter code |
| `InterpreterRealCodeHeader` | `JitEHInfo` | `pointer` | Pointer to the `EE_ILEXCEPTION` containing exception clauses for interpreter code |
| `InterpreterRealCodeHeader` | `MethodDesc` | `pointer` | Pointer to the corresponding `MethodDesc` for interpreter code |
| `LoaderCodeHeap` | `LoaderHeap` | `pointer` | Offset of the embedded `ExplicitControlLoaderHeap` within the `LoaderCodeHeap` object; adding this to the object's base address yields the loader heap address |
| `MethodDesc` | `CodeData` | `pointer` | Pointer to per-method code data containing entry-point and code-versioning state |
| `MethodDesc` | `InterpreterCode` | `pointer` | Pointer to the method's `InterpByteCodeStart`, or the poison value 1 if the method will never be interpreted (only defined if `FEATURE_INTERPRETER` is enabled) |
| `MethodDescCodeData` | `TemporaryEntryPoint` | `CodePointer` | Temporary code entry point used before the method has a stable entry point |
| `Module` | `ReadyToRunInfo` | `pointer` | Pointer to the module's ReadyToRun information |
| `PortableEntryPoint` | `ActualCode` | `pointer` | Native code for the entrypoint; on WebAssembly R2R code this is a function-table index (only defined if `FeaturePortableEntrypoints` is enabled) |
| `PortableEntryPoint` | `Flags` | `int32` | Portable entrypoint flags; `0x4` means the interpreter entrypoint is preferred over `ActualCode` (only defined if `FeaturePortableEntrypoints` is enabled) |
| `PortableEntryPoint` | `MethodDesc` | `pointer` | Method desc of portable entrypoint (only defined if `FeaturePortableEntrypoints` is enabled) |
| `R2RExceptionClause` | *(type size)* | `uint32` | Size of a ReadyToRun exception clause in bytes |
| `R2RExceptionClause` | `ClassToken` | `uint32` | Union field: ClassToken or FilterOffset |
| `R2RExceptionClause` | `Flags` | `uint32` | Exception clause flags |
| `R2RExceptionClause` | `HandlerEndPC` | `uint32` | Native offset of the end of the handler |
| `R2RExceptionClause` | `HandlerStartPC` | `uint32` | Native offset of the start of the handler |
| `R2RExceptionClause` | `TryEndPC` | `uint32` | Native offset of the end of the try block |
| `R2RExceptionClause` | `TryStartPC` | `uint32` | Native offset of the start of the try block |
| `RangeSection` | `Flags` | `int32` | Flags for the range section |
| `RangeSection` | `HeapList` | `pointer` | Pointer to the heap list |
| `RangeSection` | `JitManager` | `pointer` | Pointer to the JIT manager |
| `RangeSection` | `NextForDelete` | `pointer` | Pointer to next range section for deletion |
| `RangeSection` | `R2RModule` | `pointer` | ReadyToRun module |
| `RangeSection` | `RangeBegin` | `pointer` | Begin address of the range section |
| `RangeSection` | `RangeEndOpen` | `pointer` | Exclusive end address of the range section |
| `RangeSection` | `RangeList` | `pointer` | Pointer to the `CodeRangeMapRangeList` associated with this range section |
| `RangeSectionFragment` | `Next` | `pointer` | Tagged pointer to the next fragment (bit 0 is the collectible flag; must be stripped to obtain the address) |
| `RangeSectionFragment` | `RangeBegin` | `pointer` | Begin address of the fragment |
| `RangeSectionFragment` | `RangeEndOpen` | `pointer` | End address of the fragment |
| `RangeSectionFragment` | `RangeSection` | `pointer` | Pointer to the corresponding `RangeSection` |
| `RangeSectionMap` | `TopLevelData` | `pointer` | Pointer to the outermost RangeSection |
| `ReadyToRunCoreHeader` | *(type size)* | `uint32` | Size of the ReadyToRun core header in bytes |
| `ReadyToRunCoreHeader` | `NumberOfSections` | `uint32` | Number of sections following the header |
| `ReadyToRunCoreInfo` | `Header` | `pointer` | Pointer to the `READYTORUN_CORE_HEADER` |
| `ReadyToRunHeader` | `MajorVersion` | `uint16` | ReadyToRun major version |
| `ReadyToRunInfo` | `Composite` | `pointer` | Pointer to the `ReadyToRunCoreInfo` used for section lookup |
| `ReadyToRunInfo` | `CompositeInfo` | `pointer` | Pointer to composite R2R info - or itself for non-composite |
| `ReadyToRunInfo` | `DebugInfoSection` | `pointer` | Pointer to an `ImageDataDirectory` for the debug info |
| `ReadyToRunInfo` | `DelayLoadMethodCallThunks` | `pointer` | Pointer to an `ImageDataDirectory` for the delay load method call thunks; absent on WebAssembly |
| `ReadyToRunInfo` | `EntryPointToMethodDescMap` | `HashMap` | `HashMap` of entry point addresses to `MethodDesc` pointers |
| `ReadyToRunInfo` | `GCInfoBase` | `pointer` | WebAssembly-only base of the WasmGCInfo section containing unwind and GC data |
| `ReadyToRunInfo` | `HotColdMap` | `pointer` | Pointer to an array of 32-bit integers; present only with `FEATURE_COLD_R2R_CODE` - [see R2R format](../coreclr/botr/readytorun-format.md#readytorunsectiontypehotcoldmap-v80) |
| `ReadyToRunInfo` | `LoadedImageBase` | `pointer` | Base address of the loaded R2R image; unset for component assemblies of a composite image, so it is read from the `CompositeInfo` |
| `ReadyToRunInfo` | `MinVirtualIP` | `pointer` | Base virtual IP assigned to the ReadyToRun module on WebAssembly |
| `ReadyToRunInfo` | `NumHotColdMap` | `uint32` | Number of entries in the `HotColdMap`; absent without `FEATURE_COLD_R2R_CODE`, meaning no hot/cold mapping |
| `ReadyToRunInfo` | `NumRuntimeFunctions` | `uint32` | Number of logical `RuntimeFunctions`, including WebAssembly padding entries |
| `ReadyToRunInfo` | `ReadyToRunHeader` | `pointer` | Pointer to the ReadyToRunHeader |
| `ReadyToRunInfo` | `RuntimeFunctions` | `pointer` | Pointer to an array of `RuntimeFunctions` - [see R2R format](../coreclr/botr/readytorun-format.md#readytorunsectiontyperuntimefunctions) |
| `ReadyToRunSection` | *(type size)* | `uint32` | Size of a ReadyToRun section entry in bytes |
| `ReadyToRunSection` | `Section` | `ImageDataDirectory` | `IMAGE_DATA_DIRECTORY` for the section data |
| `ReadyToRunSection` | `Type` | `uint32` | Section type (`ReadyToRunSectionType`) |
| `RealCodeHeader` | `DebugInfo` | `pointer` | Pointer to the DebugInfo |
| `RealCodeHeader` | `EHInfo` | `pointer` | Pointer to the `EE_ILEXCEPTION` containing exception clauses |
| `RealCodeHeader` | `GCInfo` | `pointer` | Pointer to the GCInfo encoding |
| `RealCodeHeader` | `MethodDesc` | `pointer` | Pointer to the corresponding `MethodDesc` |
| `RealCodeHeader` | `NumUnwindInfos` | `uint32` | Number of Unwind Infos |
| `RealCodeHeader` | `UnwindInfos` | `pointer` | Start address of Unwind Infos |
| `RuntimeFunction` | *(type size)* | `uint32` | Size of a runtime function entry in bytes |
| `RuntimeFunction` | `BeginAddress` | `uint32` | Begin address of a flat runtime function; on ARM32, bit 0 is the Thumb bit. Absent on WebAssembly. |
| `RuntimeFunction` | `EndAddress` | `uint32` | End address of the function. Only exists on some platforms |
| `RuntimeFunction` | `UnwindData` | `uint32` | Offset to unwind info for a flat runtime function; absent on WebAssembly |
| `UnwindInfo` | `FunctionLength` | `uint32` | Length of the associated function in bytes. Only exists on some platforms |
| `VirtualIPRangeSection` | `Next` | `pointer` | Pointer to the next registered WebAssembly ReadyToRun virtual-IP range |
| `VirtualIPRangeSection` | `RangeSection` | `pointer` | Address of the embedded synthetic `RangeSection` describing the virtual-IP range |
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
| `EEJitManagerAddress` | `pointer` | Address of the global pointer to the EEJitManager instance (read a TargetPointer from this address to obtain the instance address) |
| `ExecutionManagerCodeRangeMapAddress` | `pointer` | Pointer to the global RangeSectionMap |
| `FunctionTableIndexRangeList` | `pointer` | Pointer to the head pointer of the registered WASM R2R function-table range list |
| `GCInfoVersion` | `uint32` | JITted code GCInfo version |
| `HashMapSlotsPerBucket` | `uint32` | Number of slots in each bucket of a `HashMap` |
| `HashMapValueMask` | `uint64` | Bitmask used when storing values in a `HashMap` |
| `InterpreterJitManagerAddress` | `pointer` | Address of the global pointer to the InterpreterJitManager instance. Present only when interpreter support is enabled. |
| `ObjectMethodTable` | `pointer` | Address of the global variable holding the System.Object MethodTable pointer |
| `StubCodeBlockLast` | `uint8` | Maximum sentinel code header value indentifying a stub code block |
| `ThePreStub` | `pointer` | Address of the global containing the prestub entrypoint |
| `VirtualIPRangeList` | `pointer` | Address of the global pointer to the WebAssembly ReadyToRun virtual-IP range list |

### Contracts used

| Contract Name |
| --- |
| `FeatureFlags` |
| `GCInfo` |
| `Loader` |
| `PlatformMetadata` |
| `PrecodeStubs` |
| `RuntimeInfo` |
| `RuntimeTypeSystem` |
<!-- END GENERATED: usage contract=ExecutionManager version=c1 -->

Contract constants used:
| Name | Type | Purpose | Value |
| --- | --- | --- | --- |
| `CachedClass` | `uint` | Bit flag to indicate exception clause contains a cached TypeHandle | `0x10000000` |

The bulk of the work is done by the `GetCodeBlockHandle` API that maps a code pointer to information about the containing jitted method. This relies the [range section lookup](#rangesectionmap).

```csharp
    private CodeBlock? GetCodeBlock(TargetCodePointer jittedCodeAddress)
    {
        TargetPointer rangeSection = // find range section corresponding to jittedCodeAddress - see RangeSectionMap below
        if (/* no corresponding range section */)
            return null;

        JitManager jitManager = GetJitManager(range.Data);
        if (/* JIT manager corresponding to rangeSection */.GetMethodInfo(range, jittedCodeAddress, out CodeBlock? info))
            return info;
        return null;
    }
    CodeBlockHandle? IExecutionManager.GetCodeBlockHandle(TargetCodePointer ip)
    {
        CodeBlock? info = GetCodeBlock(ip);
        if (info == null)
            return null;
        return new CodeBlockHandle(ip.AsTargetPointer);
    }
```

There are three JIT managers: the "EE JitManager" for jitted code, the "Interpreter JitManager" for interpreted code, and the "R2R JitManager" for ReadyToRun code.

The EE JitManager and Interpreter JitManager both use the same nibble map lookup to find method code.
The only difference is which code header type is read: the EE JitManager reads a `RealCodeHeader` while the Interpreter JitManager reads an `InterpreterRealCodeHeader`.
Their shared `GetMethodInfo` is summarized below:

```csharp
bool GetMethodInfo(TargetPointer rangeSection, TargetCodePointer jittedCodeAddress, [NotNullWhen(true)] out CodeBlock? info)
{
    info = default;
    TargetPointer start = // look up jittedCodeAddress in nibble map for rangeSection - see NibbleMap below
    if (start == TargetPointer.Null)
        return false;

    TargetNUInt relativeOffset = jittedCodeAddress - start;
    int codeHeaderOffset = Target.PointerSize;
    TargetPointer codeHeaderIndirect = start - codeHeaderOffset;

    // Check if address is in a stub code block
    if (codeHeaderIndirect < Target.ReadGlobal<byte>("StubCodeBlockLast"))
        return false;

    TargetPointer codeHeaderAddress = Target.ReadPointer(codeHeaderIndirect);
    // EE JitManager: read RealCodeHeader at codeHeaderAddress
    // Interpreter JitManager: read InterpreterRealCodeHeader at codeHeaderAddress
    TargetPointer methodDesc = // read MethodDesc field from the appropriate code header
    info = new CodeBlock(jittedCodeAddress, methodDesc, relativeOffset);
    return true;
}
```

The R2R JitManager `GetMethodInfo` finds the runtime function corresponding to an address and maps its entry point back to a method. On WebAssembly, runtime functions are 128-byte-aligned groups of 32 logical four-byte entries. For an entry address, align down to its group and use `(address & 127) / 4` as its slot. A virtual-IP residual of `0xff` marks padding; otherwise its begin address is `VirtualIPBase + VirtualIPOffsets[slot] + 4 * slot`, and `IsFuncletBits` supplies the funclet flag. The unwind offset is formed from the corresponding packed high nibble and middle and low bytes. A high nibble of `0xf` instead takes its upper 16 bits from the middle and low bytes of skipped slot 31; an escape without that skipped slot is invalid. The address lookup and backwards method lookup skip padding without changing logical indices.

```csharp
bool GetMethodInfo(TargetPointer rangeSection, TargetCodePointer jittedCodeAddress, [NotNullWhen(true)] out CodeBlock? info)
{
    info = default;

    TargetPointer r2rModule = Target.ReadPointer(/* range section address + RangeSection::R2RModule offset */);
    TargetPointer r2rInfo = Target.ReadPointer(r2rModule + /* Module::ReadyToRunInfo offset */);

    // Check if address is in a thunk
    if (/* jittedCodeAddress is in ReadyToRunInfo::DelayLoadMethodCallThunks */)
        return false;

    // Find the relative address that we are looking for
    TargetCodePointer addr = /* code pointer from jittedCodeAddress using PlatformMetadata.GetCodePointerFlags */
    TargetPointer codeBase = /* RangeSection.RangeBegin, or ReadyToRunInfo.MinVirtualIP on WebAssembly */;
    TargetPointer loadedImageBase = /* LoadedImageBase of r2rInfo.CompositeInfo on WebAssembly, otherwise codeBase */;
    TargetPointer relativeAddr = addr - codeBase;

    TargetPointer runtimeFunctions = Target.ReadPointer(r2rInfo + /* ReadyToRunInfo::RuntimeFunctions offset */);
    int index = // Iterate through runtimeFunctions and find index of function with relativeAddress
    if (index < 0)
        return false;

    index = // look up hot part index in the hot/cold map

    TargetPointer mapAddress = r2rInfo + /* ReadyToRunInfo::EntryPointToMethodDescMap offset */;
    TargetPointer function, startAddress, methodDesc;
    while (true)
    {
        function = runtimeFunctions + (ulong)(index * /* size of RuntimeFunction */);
        if (/* WebAssembly padding entry */)
        {
            if (index == 0)
                return false;
            index--;
            continue;
        }
        uint beginAddress = /* flat or grouped RuntimeFunction begin address */;
        startAddress = codeBase + beginAddress;
        TargetPointer entryPoint = /* code pointer from startAddress using PlatformMetadata.GetCodePointerFlags */;
        methodDesc = /* look up entryPoint in HashMap at mapAddress */;
        if (methodDesc != TargetPointer.Null)
            break;
        if (index == 0)
            return false;
        index--;
    }

    TargetNUInt relativeOffset = new TargetNUInt(code - startAddress);
    if (/* function has cold part and addr is in the cold part*/)
    {
        uint coldIndex = // look up cold part in hot/cold map
        TargetPointer coldFunction = runtimeFunctions + (ulong)(coldIndex * /* size of RuntimeFunction */);
        TargetPointer coldStart = codeBase + /* masked cold RuntimeFunction.BeginAddress */;
        relativeOffset = /* function length of hot part */ + addr - coldStart;
    }

    info = new CodeBlock(startAddress.Value, methodDesc, relativeOffset);
    return true;
}
```

The EE JitManager `GetMethodRegionInfo` determines the method's hot size by decoding the GC info associated with the code block to retrieve the code length. Cold regions are not supported for JIT-compiled code.

```csharp
public override void GetMethodRegionInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress, out uint hotSize, out TargetPointer coldStart, out uint coldSize)
{
    // Cold regions are not supported for JITted code
    coldStart = TargetPointer.Null;
    coldSize = 0;

    IGCInfo gcInfo = Target.Contracts.GCInfo;
    GetGCInfo(rangeSection, jittedCodeAddress, out TargetPointer pGcInfo, out uint gcVersion);
    IGCInfoHandle gcInfoHandle = gcInfo.DecodePlatformSpecificGCInfo(pGcInfo, gcVersion);
    hotSize = gcInfo.GetCodeLength(gcInfoHandle);
}
```

The R2R JitManager `GetMethodRegionInfo` also uses the GC info to retrieve the total code length, then adjusts for hot/cold splitting. If the method is found in the hot/cold map, the cold region size is computed from the cold runtime function bounds and subtracted from the total to get the hot size.

```csharp
public override void GetMethodRegionInfo(RangeSection rangeSection, TargetCodePointer jittedCodeAddress, out uint hotSize, out TargetPointer coldStart, out uint coldSize)
{
    coldSize = 0;
    coldStart = TargetPointer.Null;

    IGCInfo gcInfo = Target.Contracts.GCInfo;
    GetGCInfo(rangeSection, jittedCodeAddress, out TargetPointer pGcInfo, out uint gcVersion);
    IGCInfoHandle gcInfoHandle = gcInfo.DecodePlatformSpecificGCInfo(pGcInfo, gcVersion);
    hotSize = gcInfo.GetCodeLength(gcInfoHandle);

    // Look up hot/cold map in the R2R module
    if (/* found in hot/cold map */)
    {
        // Compute cold region bounds from cold runtime function start/end indices
        coldStart = codeBase + /* masked cold RuntimeFunction.BeginAddress */;
        coldSize = coldEndOffset - coldBeginOffset;
        hotSize -= coldSize;
    }
}

```

`NonVirtualEntry2MethodDesc` attempts to find a method desc from an entrypoint. If portable entrypoints are enabled, we attempt to read the entrypoint data structure to find the method table. We also attempt to find the method desc from a precode stub. Finally, we attempt to find the method desc using `GetMethodInfo` as described above.
```csharp
TargetPointer IExecutionManager.NonVirtualEntry2MethodDesc(TargetCodePointer entrypoint)
{
    TargetPointer rangeSection = // find range section corresponding to jittedCodeAddress - see RangeSectionMap
    if (/* no corresponding range section */)
        return null;

    if (/* range flags indicate RangeList */)
    {
        IPrecodeStubs precodeStubs = _target.Contracts.PrecodeStubs;
        return precodeStubs.GetMethodDescFromStubAddress(entrypoint);
    }
    else
    {
        // get the jit manager
        // attempt to get the method info from a code block
    }
    return TargetPointer.Null;
}
```


`GetDiagnosticCodeStartFromEntryPoint` mirrors the native `GetDiagnosticCodeStartFromEntryPoint` (`src/coreclr/vm/precode.cpp`). Without portable entrypoints it maps an interpreter precode to its bytecode through `PrecodeStubs.GetInterpreterCodeFromInterpreterPrecodeIfPresent`. With portable entrypoints (WebAssembly), an entry point is a `PortableEntryPoint` rather than code: an interpreted method maps to its `InterpByteCodeStart`, and a native ReadyToRun method maps its function-table index to the synthetic virtual IP registered in the virtual-IP range list, so that the result resolves through `GetCodeBlockHandle`.

```csharp
// Constants from native code
const int PortableEntryPointPrefersInterpreterEntryPoint = 0x4; // PortableEntryPoint::kPrefersInterpreterEntryPoint
const ulong InterpreterCodePoison = 1;                          // INTERPRETER_CODE_POISON

TargetCodePointer IExecutionManager.GetDiagnosticCodeStartFromEntryPoint(TargetCodePointer entryPoint)
{
    if (entryPoint == TargetCodePointer.Null)
        return entryPoint;

    if (!FeatureFlags.IsEnabled(RuntimeFeature.PortableEntrypoints))
        return PrecodeStubs.GetInterpreterCodeFromInterpreterPrecodeIfPresent(entryPoint);

    // On any read failure, entryPoint is returned unchanged.
    // An address in a code range (including a Wasm R2R virtual IP) is already a code start.
    if (/* range section found for entryPoint - see RangeSectionMap and the virtual-IP range list */)
        return entryPoint;

    Data.PortableEntryPoint pep = // read PortableEntryPoint at entryPoint
    if (pep.MethodDesc == TargetPointer.Null)
        return entryPoint;

    Data.MethodDesc md = // read MethodDesc at pep.MethodDesc
    if (md.InterpreterCode is TargetPointer interpreterCode && interpreterCode != TargetPointer.Null && interpreterCode != InterpreterCodePoison)
        return new TargetCodePointer(interpreterCode);

    // Native R2R portable entry points store a Wasm function-table index in ActualCode. As in native code,
    // this applies only to the method's own portable entry point, which is currently its temporary entry point.
    if (pep.ActualCode == TargetPointer.Null
        || (pep.Flags & PortableEntryPointPrefersInterpreterEntryPoint) != 0
        || md.CodeData == TargetPointer.Null
        || /* MethodDescCodeData.TemporaryEntryPoint at md.CodeData */ != entryPoint)
    {
        return entryPoint;
    }

    return TryGetWasmVirtualIPFromFunctionTableIndex((uint)pep.ActualCode, out ulong virtualIP)
        ? new TargetCodePointer(virtualIP)
        : entryPoint;
}

// Mirrors ExecutionManager::GetWasmVirtualIPFromFunctionTableIndex. Also used by the WebAssembly stack walk.
bool TryGetWasmVirtualIPFromFunctionTableIndex(uint functionTableIndex, out ulong virtualIP)
{
    // Walk the FunctionTableIndexRangeSection list headed by *FunctionTableIndexRangeList (with cycle
    // detection) to the section where MinFunctionTableIndex <= functionTableIndex < MinFunctionTableIndex + NumRuntimeFunctions.
    // Starting at RuntimeFunctions[functionTableIndex - MinFunctionTableIndex] of the section's
    // R2RModule's ReadyToRunInfo, reject a padding entry. Step back past funclets and padding to
    // the controlling function, then virtualIP = ReadyToRunInfo.MinVirtualIP + its grouped begin address.
}

// Mirrors ExecutionManager::GetWasmVirtualIPFromCoreLibRuntimeFunctionIndex.
bool TryGetWasmVirtualIPFromCoreLibRuntimeFunctionIndex(uint runtimeFunctionIndex, out ulong virtualIP)
{
    // Find the R2R module whose ReadyToRunInfo.MinVirtualIP is the reserved initial WebAssembly
    // virtual IP, 0x80000001. Reject an out-of-range, padding, or funclet entry, then compute
    // virtualIP = ReadyToRunInfo.MinVirtualIP + the entry's grouped begin address.
}
```

The `CodeBlock` encapsulates the `MethodDesc` data from the target runtime together with the start of the jitted method

```csharp
class CodeBlock
{
    private readonly int _codeHeaderOffset;

    public TargetCodePointer StartAddress { get; }
    public TargetPointer MethodDesc { get; }
    public TargetNUInt RelativeOffset { get; }

    public CodeBlock(TargetCodePointer startAddress, TargetPointer methodDesc, TargetNUInt relativeOffset)
    {
        StartAddress = startAddress;
        MethodDesc = methodDesc;
        RelativeOffset = relativeOffset;
    }

    public TargetPointer MethodDescAddress => _codeHeaderData.MethodDesc;
}
```

The `GetMethodDesc`, `GetStartAddress`, and `GetRelativeOffset` APIs extract fields of the `CodeBlock`:

```csharp
    TargetPointer IExecutionManager.GetMethodDesc(CodeBlockHandle codeInfoHandle)
    {
        /* find CodeBlock info for codeInfoHandle.Address*/
        return info.MethodDescAddress;
    }

    TargetCodePointer IExecutionManager.GetStartAddress(CodeBlockHandle codeInfoHandle)
    {
        /* find CodeBlock info for codeInfoHandle.Address*/
        return info.StartAddress;
    }

    TargetNUInt IExecutionManager.GetRelativeOffset(CodeBlockHandle codeInfoHandle)
    {
        /* find CodeBlock info for codeInfoHandle.Address*/
        return info.RelativeOffset;
    }
```

`IExecutionManager.GetUnwindInfo` gets the platform-dependent `RUNTIME_FUNCTION` for an existing `CodeBlockHandle`. The ExecutionManager delegates to the JitManager implementations as the unwind infos are stored differently on jitted and R2R code.

* For jitted code (`EEJitManager`) a list of sorted `RUNTIME_FUNCTION` are stored on the `RealCodeHeader` which is accessed in the same was as `GetMethodInfo` described above. The correct `RUNTIME_FUNCTION` is found by binary searching the list based on IP.

* For R2R code (`ReadyToRunJitManager`), a list of sorted `RUNTIME_FUNCTION` are stored on the module's `ReadyToRunInfo`. This is accessed as described above for `GetMethodInfo`. Again, the relevant `RUNTIME_FUNCTION` is found by binary searching the list based on IP.

* For interpreted code (`InterpreterJitManager`), there is no native unwind info. `GetUnwindInfo` returns null.

Unwind info (`RUNTIME_FUNCTION`) uses relative addressing. For managed code, these values are relative to the beginning of a `CodeHeap` for jitted code or the loaded-image base for ReadyToRun code. On WebAssembly, ReadyToRun entrypoint identity is relative to `MinVirtualIP`, unwind and GC data offsets are relative to `ReadyToRunInfo.GCInfoBase`, and debug and exception data RVAs remain relative to `LoadedImageBase`.
`GetUnwindInfoBaseAddress` finds this base address for a given `CodeBlockHandle`.

`IExecutionManager.GetDebugInfo` gets a pointer to the relevant DebugInfo for a `CodeBlockHandle`. The ExecutionManager delegates to the JitManager implementations as the DebugInfo is stored in different ways on jitted and R2R code.

* For Jitted code (`EEJitManager`) a pointer to the `DebugInfo` is stored on the `RealCodeHeader` which is accessed in the same way as `GetMethodInfo` described above. `hasFlagByte` is `true` if either the global `FeatureOnStackReplacement` is `true` or `StoreRichDebugInfo` is `true` on the `EEJitManager`.

* For R2R code (`ReadyToRunJitManager`) the `DebugInfo` is stored as part of the R2R image. The relevant `ReadyToRunInfo` stores a pointer to the an `ImageDataDirectory` representing the `DebugInfo` directory. If this pointer is null (the image was compiled without debug info, e.g. with `--strip-debug-info`), return `TargetPointer.Null`. Otherwise, read the `VirtualAddress` of this data directory as a `NativeArray` containing the `DebugInfos`. To find the specific `DebugInfo`, index into the array using the `index` of the beginning of the R2R function as found like in `GetMethodInfo` above. This yields an offset `offset` value relative to the image base. Read the first variable length uint at `imageBase + offset`, `lookBack`. If `lookBack != 0`, return `imageBase + offset - lookback`. Otherwise return `offset + size of reading lookback`.
For R2R images, `hasFlagByte` is always `false`.

* For interpreted code (`InterpreterJitManager`), a pointer to the `DebugInfo` is stored on the `InterpreterRealCodeHeader` which is accessed in the same way as the EE JitManager's `GetMethodInfo` (nibble map lookup followed by code header read). `hasFlagByte` is always `false`.

`IExecutionManager.GetGCInfo` gets a pointer to the relevant GCInfo for a `CodeBlockHandle`. The ExecutionManager delegates to the JitManager implementations as the GCInfo is stored differently on jitted and R2R code.

* For jitted code (`EEJitManager`) a pointer to the `GCInfo` is stored on the `RealCodeHeader` which is accessed in the same way as `GetMethodInfo` described above. This can simply be returned as is. The `GCInfoVersion` is defined by the runtime global `GCInfoVersion`.

* For R2R code (`ReadyToRunJitManager`), the `GCInfo` is stored directly after the `UnwindData`. This in turn is found by looking up the `UnwindInfo` (`RUNTIME_FUNCTION`) and reading the `UnwindData` offset. We find the `UnwindInfo` as described above in `IExecutionManager.GetUnwindInfo`. Once we have the relevant unwind data, we calculate the size of the unwind data and return a pointer to the following byte (first byte of the GCInfo). The size of the unwind data is a platform specific. See src/coreclr/vm/codeman.cpp GetUnwindDataBlob for more details.
    * The `GCInfoVersion` of R2R code is mapped from the R2R MajorVersion and MinorVersion which is read from the ReadyToRunHeader which itself is read from the ReadyToRunInfo (can be found as in GetMethodInfo). The current GCInfoVersion mapping is:
        * MajorVersion >= 11 and MajorVersion < 15 => 4

* For interpreted code (`InterpreterJitManager`), a pointer to the `GCInfo` is stored on the `InterpreterRealCodeHeader`, accessed via nibble map lookup as with the EE JitManager. The `GCInfoVersion` is defined by the runtime global `GCInfoVersion`. The GC info is decoded using interpreter-specific decoding (`DecodeInterpreterGCInfo`).


`IExecutionManager.GetFuncletStartAddress` finds the start of the code blocks funclet. This will be different than the methods start address `GetStartAddress` if the current code block is inside of a funclet. To find the funclet start address, we get the unwind info corresponding to the code block using `IExecutionManager.GetUnwindInfo`. We then parse the unwind info to find the begin address (relative to the unwind info base address) and return the unwind info base address + unwind info begin address.

`IsFunclet` is implemented in terms of `IExecutionManager.GetStartAddress` and `IExecutionManager.GetFuncletStartAddress`. If the values are the same, the code block handle is not a funclet. If they are different, it is a funclet.

`IExecutionManager.GetExceptionClauses` enumerates the exception handling clauses for a given code block. The ExecutionManager delegates to the JitManager implementations to obtain the start and end addresses of the clause array, since JIT-compiled and ReadyToRun code store exception clauses in different formats and locations.

There are two distinct clause data types. JIT-compiled code uses `EEExceptionClause` (corresponding to `EE_ILEXCEPTION_CLAUSE`), which has a pointer-sized union field that can hold a `TypeHandle`, `ClassToken`, or `FilterOffset`. ReadyToRun code uses `R2RExceptionClause` (corresponding to `CORCOMPILE_EXCEPTION_CLAUSE`), which has a 4-byte union field containing a type import cell RVA, a legacy `ClassToken`, or a `FilterOffset`. Both types share the same common fields: `Flags`, `TryStartPC`, `TryEndPC`, `HandlerStartPC`, and `HandlerEndPC`.

* For jitted code (`EEJitManager`), the exception clauses are stored in an `EE_ILEXCEPTION` structure pointed to by the `EHInfo` field of the `RealCodeHeader`. The `EEILException` data type wraps this structure: its `Clauses` field gives the address of the first clause (at `offsetof(EE_ILEXCEPTION, Clauses)`, skipping the 4-byte `COR_ILMETHOD_SECT_FAT` header). The number of clauses is stored as a pointer-sized integer immediately before the `EE_ILEXCEPTION` structure (at `EHInfo.Address - sizeof(pointer)`). The clause array is strided using the size of `EEExceptionClause`.

* For R2R code (`ReadyToRunJitManager`), exception clause data is found via the `ExceptionInfo` section (section type 104) of the R2R image. The section is located by traversing `ReadyToRunInfo::Composite` to reach the `ReadyToRunCoreInfo`, then reading its `Header` pointer to the `ReadyToRunCoreHeader`, and iterating through the inline `ReadyToRunSection` array that immediately follows the header. The `ExceptionInfo` section contains an `ExceptionLookupTableEntry` array, where each entry maps a `MethodStartRVA` to an `ExceptionInfoRVA`. A binary search (falling back to linear scan for small ranges) finds the entry matching the method's RVA. The exception clauses span from that entry's `ExceptionInfoRVA` to the next entry's `ExceptionInfoRVA`, both offset from the image base. The clause array is strided using the size of `R2RExceptionClause`.

After obtaining the clause array bounds, the common iteration logic classifies each clause by its flags. The native `COR_ILEXCEPTION_CLAUSE` flags are bit flags: `Filter` (0x1), `Finally` (0x2), `Fault` (0x4). If none are set, the clause is `Typed`. The `CachedClass` flag (0x10000000) indicates that the union field contains a resolved `TypeHandle` pointer. The `R2RTypeImport` flag (0x40) indicates that the union field contains an RVA, relative to the loaded ReadyToRun image, of a cell containing the resolved `TypeHandle`. A clause with a resolved type handle is a catch-all if that handle equals the `ObjectMethodTable` global. Otherwise, the union field is a metadata `ClassToken`. To determine whether a typed clause is a catch-all handler, the `ClassToken` (which may be a `TypeDef` or `TypeRef`) is resolved to a `MethodTable` via the `Loader` contract's module lookup maps (`TypeDefToMethodTable` or `TypeRefToMethodTable`) and compared against the `ObjectMethodTable` global. For token-based clauses, the module address is resolved by walking `CodeBlockHandle` -> `MethodDesc` -> `MethodTable` -> `TypeHandle` -> `Module` via the `RuntimeTypeSystem` contract.

`IsFilterFunclet` first checks `IsFunclet`. If the code block is a funclet, it retrieves the EH clauses for the method. On WebAssembly, `FilterOffset` identifies the executable filter entry, which can follow a synthetic funclet prolog. The reader resolves the code address at `methodStart + FilterOffset` and checks whether its containing runtime function has the same funclet start as the queried code block. On other targets, the filter offset is compared directly with the funclet's relative offset.

`IExecutionManager.GetStackParameterSize` returns the size (in bytes) of stack-passed parameters at the call to the method described by the code block handle. It mirrors the native `EECodeManager::GetStackParameterSize`: it returns 0 for funclets and for non-x86 targets. On x86, it returns 0 for methods using the varargs calling convention (which are caller-popped), otherwise it returns the argument size encoded in the GC info header.

`IExecutionManager.IsGcSafe` returns whether a given instruction pointer is in managed code at a GC-safe point. First it resolves the instruction pointer to a `CodeBlockHandle` via `GetCodeBlockHandle`; if the pointer is not in managed code, it returns `false`. Otherwise it obtains the code block's relative offset and GC info, decodes the GC info via the `GCInfo` contract, and delegates to `GCInfo` `IsGcSafe`.

`GetCodeKind` classifies a code address by finding its owning range section and determining the code kind. It distinguishes between jitted code, stub code blocks (jump stubs, precode stubs, VSD stubs, etc.), ReadyToRun code, interpreter code, and the global prestub entrypoint. If no range section owns the address, it compares the address against the exposed prestub entrypoint. Returns `Unknown` if the address cannot be classified. We depend on the values of the StubCodeBlockKind enum defined in codeman.h; for non-R2R code, we compare either the RangeList type or the code header against the values of this enum.
### FindReadyToRunModule

`FindReadyToRunModule` locates the ReadyToRun module that owns an address. Real addresses use the range section map, whose ReadyToRun ranges cover the full PE image including import tables. Encoded WebAssembly virtual IPs use `VirtualIPRangeList` and never fall through to the real-address map.

```csharp
TargetPointer IExecutionManager.FindReadyToRunModule(TargetPointer address)
{
    // Encoded WebAssembly virtual IPs use VirtualIPRangeList first.
    // All other addresses use the RangeSectionMap.
    RangeSection range = RangeSection.Find(target, topRangeSectionMap, virtualIPRangeList, address);
    if (range.Data is null)
        return TargetPointer.Null;

    return range.Data.R2RModule;
}
```

### JIT Manager and Code Heap Info

The optional `InterpreterJitManagerAddress` global identifies the interpreter JIT manager when
interpreter support is enabled. `InterpreterJitManager` inherits its code-heap list from
`EECodeGenManager`, so the `EEJitManager.AllCodeHeaps` descriptor provides the offset for both
manager types.

```csharp
JitManagerInfo? IExecutionManager.GetJitManagerInfo(JitManagerKind kind)
{
    TargetPointer jitManagerPtr;
    uint codeType;
    switch (kind)
    {
        case JitManagerKind.EE:
            jitManagerPtr = Target.ReadGlobalPointer("EEJitManagerAddress");
            codeType = 0; // miManaged | miIL
            break;
        case JitManagerKind.Interpreter:
            if (!Target.TryReadGlobalPointer("InterpreterJitManagerAddress", out jitManagerPtr))
                return null;
            codeType = 2; // miManaged | miIL | miOPTIL
            break;
        default:
            throw new ArgumentOutOfRangeException(nameof(kind));
    }

    TargetPointer jitManagerAddr = Target.ReadPointer(jitManagerPtr);
    if (jitManagerAddr == TargetPointer.Null)
        return null;

    return new JitManagerInfo
    {
        ManagerAddress = jitManagerAddr,
        CodeType = codeType,
        HeapListAddress = Target.ReadPointer(
            jitManagerAddr + /* EECodeGenManager::AllCodeHeaps offset */),
    };
}

private ICodeHeapInfo GetCodeHeapInfo(TargetPointer codeHeapAddress)
{
    byte heapType = Target.Read<byte>(codeHeapAddress + /* CodeHeap::HeapType offset */);
    return heapType switch
    {
        0 /* CodeHeapType.LoaderCodeHeap */ => new LoaderCodeHeapInfo(
            codeHeapAddress,
            codeHeapAddress + /* LoaderCodeHeap::LoaderHeap offset */),
        1 /* CodeHeapType.HostCodeHeap */ => new HostCodeHeapInfo(
            codeHeapAddress,
            Target.ReadPointer(codeHeapAddress + /* HostCodeHeap::BaseAddress offset */),
            Target.ReadPointer(codeHeapAddress + /* HostCodeHeap::CurrentAddress offset */)),
        _ => new UnknownCodeHeapInfo(),
    };
}

IEnumerable<ICodeHeapInfo> IExecutionManager.GetCodeHeapInfos(JitManagerKind kind)
{
    JitManagerInfo? jitManagerInfo = GetJitManagerInfo(kind);
    if (jitManagerInfo is null)
        yield break;

    TargetPointer nodeAddr = jitManagerInfo.Value.HeapListAddress;
    while (nodeAddr != TargetPointer.Null)
    {
        TargetPointer heapAddr = Target.ReadPointer(nodeAddr + /* CodeHeapListNode::Heap offset */);
        yield return GetCodeHeapInfo(heapAddr);
        nodeAddr = Target.ReadPointer(nodeAddr + /* CodeHeapListNode::Next offset */);
    }
}
```

### Dynamic Function Table Entries

`GetDynamicFunctionTableEntries` returns the target addresses of the
`RUNTIME_FUNCTION` records for a Windows dynamic function table. These records describe
the unwind information for dynamically generated JIT code and are consumed by
out-of-process unwinders.

`tableAddress` identifies a target `DYNAMIC_FUNCTION_TABLE`. Its `Context` identifies
the owning `EEJitManager`, and its `MinimumAddress` identifies the associated code heap.
The result contains the entries for that heap, ordered by descending method start address
and then by ascending entry address within a method. If the table does not identify a
known code heap, or if the target is not Windows non-x86, the result is empty.

### RangeSectionMap

The range section map logically partitions the entire 32-bit or 64-bit addressable space into chunks.
The map is implemented with multiple levels, where the bits of an address are used as indices into an array of pointers.  The upper levels of the map point to the next level down. At the lowest level of the map, the pointers point to the first range section fragment containing addresses in the chunk.

On 32-bit targets a 2 level map is used

| 31-24 | 23-16 | 15-0 |
|:----:|:----:|:----:|
| L2 | L1 | chunk |

That is, level 2 in the map has 256 entries pointing to level 1 maps (or null if there's nothing allocated), each level 1 map has 256 entries covering a 64 KiB chunk and pointing to a linked list of range section fragments that fall within that 64 KiB chunk.

On 64-bit targets, we take advantage of the fact that most architectures don't support a full 64-bit addressable space: arm64 supports 52 bits of addressable memory and x86-64 supports 57 bits.  The runtime ignores the top bits 63-57 and uses 5 levels of mapping

| 63-57 | 56-49 | 48-41 | 40-33 | 32-25 | 24-17 | 16-0 |
|:-----:|:-----:|:-----:|:-----:|:-----:|:-----:|:----:|
| unused | L5 | L4 | L3 | L2 | L1 | chunk |

That is, level 5 has 256 entires pointing to level 4 maps (or nothing if there's no
code allocated in that address range), level 4 entires point to level 3 maps and so on.  Each level 1 map has 256 entries covering a 128 KiB chunk and pointing to a linked list of range section fragments that fall within that 128 KiB chunk.

#### Tagged pointers in the range section map

Both the interior map pointers and the `RangeSectionFragment::Next` linked-list pointers use bit 0 as a collectible flag (see `RangeSectionFragmentPointer` in `codeman.h`). When a range section fragment belongs to a collectible assembly load context, the runtime sets bit 0 on the pointer. Readers must strip this bit (mask with `~1`) before dereferencing the pointer to obtain the actual address.

### Native Format

The ReadyToRun image stores data in a compressed native foramt defined in [nativeformatreader.h](../../../src/coreclr/vm/nativeformatreader.h).

### NibbleMap

The ExecutionManager contract depends on a "nibble map" data structure
that allows mapping of a code address in a contiguous subsection of
the address space to the start of a code block. It stores method starts as
4-bit nibble values and uses encoded relative pointers for regions fully
covered by a method, allowing lookup in constant time.

The covered address range is divided into 32-byte buckets. Code starts are
4-byte aligned, so a start can occupy one of eight offsets within a bucket.
Each bucket is represented by a nibble:

| Nibble Value | Meaning | How to decode |
|:------------:|:--------|:--------------:|
| 0            | empty | |
| 1-8          | Code start | `(value - 1) * 4` is the byte offset within the 32-byte bucket |
| 9-12         | Relative pointer | `(value - 9) << 2` supplies the low four bits of the pointer |
| 13-15        | unused | |

Eight nibbles are packed into each 32-bit map unit, so one map unit
represents 256 bytes of code. A map unit either contains eight bucket
nibbles or contains one encoded relative pointer; values 9-12 in its low
nibble distinguish a pointer from bucket data. The pointer's upper 28 bits
are stored directly. Its low four bits contain only two bits of information
because code starts are 4-byte aligned, so they are encoded as values 9-12.
Adding the decoded relative pointer to the map base gives the method start.

When a code block is added, its start is recorded in the nibble for the
containing bucket. Each subsequent map unit whose entire 256-byte region is
covered by that code block is filled with an encoded relative pointer to the
same start. This increases insertion work with the size of the code block,
but ensures that lookup examines at most two map units.

To find the code block containing an address:

1. Convert the address relative to the map base into a 32-byte bucket index
   and an offset within that bucket.
2. Read the map unit containing the bucket. If it is a relative pointer,
   decode and return it.
3. Otherwise, inspect the nibble for the bucket. It identifies a code start
   only when its decoded offset is at or before the address being queried.
   If it does not, search the preceding nibbles in the same map unit.
4. If the current map unit contains no preceding code start, inspect the
   immediately preceding map unit. Decode it if it is a relative pointer;
   otherwise return its last nonzero code-start nibble. If it is empty,
   return null.

Only the preceding map unit must be examined: if a code block began earlier
and extended across an intervening complete map unit, that unit would contain
its relative pointer.

For example, suppose a code block begins at relative address 304 (`0x130`)
and has length 1024 (`0x400`):

* Its bucket index is `304 / 32 = 9`, and its offset within the bucket is
  `304 % 32 = 16`. The start is therefore encoded as nibble value
  `1 + 16 / 4 = 5`.
* The code block completely covers the map units representing
  `0x200-0x2ff`, `0x300-0x3ff`, and `0x400-0x4ff`, so each contains an
  encoded relative pointer to `0x130`.
* Looking up address 1300 (`0x514`) first examines the map unit for
  `0x500-0x5ff`, which is empty. The immediately preceding map unit contains
  the relative pointer, which decodes to the method start at `0x130`.

Lookup behavior is undefined for addresses outside a managed code block. If
no following method start limits the result, a lookup can appear to extend a
method by several hundred bytes.
