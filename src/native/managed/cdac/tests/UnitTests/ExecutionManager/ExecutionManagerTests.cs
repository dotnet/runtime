// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Moq;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.Tests.ExecutionManager;

public class ExecutionManagerTests
{
    internal static Dictionary<DataType, Target.TypeInfo> CreateContractTypes(MockExecutionManagerBuilder emBuilder)
    {
        TargetTestHelpers helpers = emBuilder.Builder.TargetTestHelpers;
        var types = new Dictionary<DataType, Target.TypeInfo>
        {
            [DataType.RangeSectionMap] = TargetTestHelpers.CreateTypeInfo(emBuilder.RangeSectionMapLayout),
            [DataType.RangeSectionFragment] = TargetTestHelpers.CreateTypeInfo(emBuilder.RangeSectionFragmentLayout),
            [DataType.RangeSection] = TargetTestHelpers.CreateTypeInfo(emBuilder.RangeSectionLayout),
            [DataType.VirtualIPRangeSection] = TargetTestHelpers.CreateTypeInfo(emBuilder.VirtualIPRangeSectionLayout),
            [DataType.CodeHeapListNode] = TargetTestHelpers.CreateTypeInfo(emBuilder.CodeHeapListNodeLayout),
            [DataType.CodeHeap] = TargetTestHelpers.CreateTypeInfo(emBuilder.CodeHeapLayout),
            [DataType.LoaderCodeHeap] = TargetTestHelpers.CreateTypeInfo(emBuilder.LoaderCodeHeapLayout),
            [DataType.HostCodeHeap] = TargetTestHelpers.CreateTypeInfo(emBuilder.HostCodeHeapLayout),
            [DataType.RealCodeHeader] = TargetTestHelpers.CreateTypeInfo(emBuilder.RealCodeHeaderLayout),
            [DataType.InterpreterRealCodeHeader] = TargetTestHelpers.CreateTypeInfo(emBuilder.InterpreterRealCodeHeaderLayout),
            [DataType.ReadyToRunInfo] = TargetTestHelpers.CreateTypeInfo(emBuilder.ReadyToRunInfoLayout),
            [DataType.ReadyToRunHeader] = TargetTestHelpers.CreateTypeInfo(emBuilder.ReadyToRunHeaderLayout),
            [DataType.EEJitManager] = TargetTestHelpers.CreateTypeInfo(emBuilder.EEJitManagerLayout),
            [DataType.DynamicFunctionTable] = TargetTestHelpers.CreateTypeInfo(emBuilder.DynamicFunctionTableLayout),
            [DataType.Module] = TargetTestHelpers.CreateTypeInfo(emBuilder.ModuleLayout),
            [DataType.CodeRangeMapRangeList] = TargetTestHelpers.CreateTypeInfo(emBuilder.CodeRangeMapRangeListLayout),
            [DataType.ImageDataDirectory] = TargetTestHelpers.CreateTypeInfo(emBuilder.ImageDataDirectoryLayout),
            [DataType.HashMap] = TargetTestHelpers.CreateTypeInfo(MockHashMap.CreateLayout(helpers.Arch)),
            [DataType.Bucket] = TargetTestHelpers.CreateTypeInfo(MockHashMapBucket.CreateLayout(helpers.Arch)),
        };

        types[DataType.RuntimeFunction] = TargetTestHelpers.CreateTypeInfo(emBuilder.RuntimeFunctionLayout);
        if (emBuilder.WasmRuntimeFunctionGroupLayout is Layout groupLayout)
            types[DataType.WasmRuntimeFunctionGroup] = TargetTestHelpers.CreateTypeInfo(groupLayout);
        types[DataType.UnwindInfo] = TargetTestHelpers.CreateTypeInfo(emBuilder.UnwindInfoLayout);

        return types;
    }

    internal static Target CreateTarget(
        MockExecutionManagerBuilder emBuilder,
        params (string Name, ulong Value)[] additionalGlobals)
        => CreateTarget(
            emBuilder,
            RuntimeInfoOperatingSystem.Windows,
            targetArchitecture: null,
            additionalGlobals);

    internal static Target CreateTarget(
        MockExecutionManagerBuilder emBuilder,
        RuntimeInfoOperatingSystem operatingSystem = RuntimeInfoOperatingSystem.Windows,
        RuntimeInfoArchitecture? targetArchitecture = null,
        Action<TestPlaceholderTarget.Builder>? configureTarget = null)
        => CreateTarget(
            emBuilder,
            operatingSystem,
            targetArchitecture,
            [],
            configureTarget);

    private static Target CreateTarget(
        MockExecutionManagerBuilder emBuilder,
        RuntimeInfoOperatingSystem operatingSystem,
        RuntimeInfoArchitecture? targetArchitecture,
        (string Name, ulong Value)[] additionalGlobals,
        Action<TestPlaceholderTarget.Builder>? configureTarget = null)
    {
        var arch = emBuilder.Builder.TargetTestHelpers.Arch;
        RuntimeInfoArchitecture architecture = targetArchitecture ?? (arch.Is64Bit
            ? RuntimeInfoArchitecture.X64
            : RuntimeInfoArchitecture.Arm);
        Mock<IRuntimeInfo> runtimeInfo = new();
        runtimeInfo.Setup(r => r.GetTargetOperatingSystem()).Returns(operatingSystem);
        runtimeInfo.Setup(r => r.GetTargetArchitecture()).Returns(architecture);

        var targetBuilder = new TestPlaceholderTarget.Builder(arch)
            .UseReader(emBuilder.Builder.GetMemoryContext().ReadFromTarget)
            .AddTypes(CreateContractTypes(emBuilder))
            .AddGlobals(emBuilder.Globals)
            .AddGlobals(additionalGlobals)
            .AddContract<IExecutionManager>(version: emBuilder.Version)
            .AddMockContract<IPlatformMetadata>(Mock.Of<IPlatformMetadata>())
            .AddMockContract(runtimeInfo);
        configureTarget?.Invoke(targetBuilder);
        return targetBuilder.Build();
    }

    private static IExecutionManager CreateExecutionManagerContract(
        string version,
        MockTarget.Architecture arch,
        Action<MockExecutionManagerBuilder>? configure = null,
        ulong allCodeHeaps = 0,
        RuntimeInfoArchitecture? targetArchitecture = null)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange, allCodeHeaps,
            isWasm: targetArchitecture == RuntimeInfoArchitecture.Wasm);
        configure?.Invoke(emBuilder);
        Target target = CreateTarget(emBuilder, RuntimeInfoOperatingSystem.Windows, targetArchitecture);
        return target.Contracts.ExecutionManager;
    }

    private static void LinkHeapIntoAllCodeHeaps(MockExecutionManagerBuilder emBuilder, ulong heapAddress)
    {
        const ulong CodeRangeStart = 0x1000_0000;
        const uint CodeRangeSize = 0x1000;

        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(CodeRangeStart, CodeRangeSize);
        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: CodeRangeStart,
            endAddress: CodeRangeStart + CodeRangeSize,
            mapBase: CodeRangeStart,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            heap: heapAddress);
        emBuilder.SetAllCodeHeaps(node.Address);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeBlockHandle_Null(string version, MockTarget.Architecture arch)
    {
        IExecutionManager em = CreateExecutionManagerContract(version, arch);
        var eeInfo = em.GetCodeBlockHandle(TargetCodePointer.Null);
        Assert.Null(eeInfo);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeBlockHandle_NoRangeSections(string version, MockTarget.Architecture arch)
    {
        IExecutionManager em = CreateExecutionManagerContract(version, arch);
        var eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(0x0a0a_0000));
        Assert.Null(eeInfo);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_OneRangeOneMethod(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const uint methodSize = 0x450; // arbitrary
        ulong methodStart = 0;

        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        const ulong expectedMethodDescAddress = 0x0101_aaa0;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                methodStart = emBuilder.AddJittedMethod(jittedCode, methodSize, expectedMethodDescAddress).CodeAddress;

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        // test at method start
        var eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart));
        Assert.NotNull(eeInfo);
        TargetPointer actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);

        // test middle of method
        eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart + methodSize / 2));
        Assert.NotNull(eeInfo);
        actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);

        // test end of method
        eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart + methodSize - 1));
        Assert.NotNull(eeInfo);
        actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeBlockHandle_OneRangeZeroMethod(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary

        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        // test at code range start
        var eeInfo = em.GetCodeBlockHandle(codeRangeStart);
        Assert.Null(eeInfo);

        // test middle of code range
        eeInfo = em.GetCodeBlockHandle(codeRangeStart + codeRangeSize / 2);
        Assert.Null(eeInfo);

        // test end of code range
        eeInfo = em.GetCodeBlockHandle(codeRangeStart + codeRangeSize - 1);
        Assert.Null(eeInfo);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetUnwindInfoBaseAddress_OneRangeOneMethod(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const uint methodSize = 0x450; // arbitrary
        ulong methodStart = 0;

        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                methodStart = emBuilder.AddJittedMethod(jittedCode, methodSize, 0x0101_aaa0).CodeAddress;

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        // Get CodeBlockHandle
        var eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart));
        Assert.NotNull(eeInfo);
        TargetPointer actualBaseAddress = em.GetUnwindInfoBaseAddress(eeInfo.Value);
        Assert.Equal(new TargetPointer(codeRangeStart), actualBaseAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeBlockHandle_R2R_NoRuntimeFunctionMatch(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary
        uint runtimeFunction = 0x100;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([runtimeFunction], []);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    []);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        // Before any functions
        var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunction - 1);
        Assert.Null(handle);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_R2R_OneRuntimeFunction(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        const ulong expectedMethodDescAddress = 0x0101_aaa0;

        uint expectedRuntimeFunction = 0x100;
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([expectedRuntimeFunction], []);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    [(jittedCode.RangeStart + expectedRuntimeFunction, expectedMethodDescAddress)]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        {
            // Function start
            var handle = em.GetCodeBlockHandle(codeRangeStart + expectedRuntimeFunction);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
        }
        {
            // Past function start
            var handle = em.GetCodeBlockHandle(codeRangeStart + expectedRuntimeFunction * 2);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
        }
    }

    /// <summary>
    /// Variable offsets are relative to the code that a method's entry point starts, as native
    /// <c>ClrDataAccess::GetMethodVarInfo</c> computes with <c>GetInterpreterCodeFromEntryPointIfPresent</c>:
    /// an interpreter precode or portable entry point maps to the code it runs (interpreter bytecode
    /// or the R2R virtual IP), while a JIT entry point is already the code start.
    /// </summary>
    [Theory]
    [InlineData(0x0040_0000ul, 0x0040_0000ul)]
    [InlineData(0x0040_0000ul, 0x8001_0100ul)]
    public void GetMethodVarInfo_CodeOffsetIsRelativeToDiagnosticCodeStart(ulong entryPoint, ulong codeStart)
    {
        const uint CodeOffset = 0x2;
        TargetCodePointer pCode = new(codeStart + CodeOffset);
        CodeBlockHandle codeBlock = new(new TargetPointer(0x7000));
        NativeCodeVersionHandle nativeCodeVersion = NativeCodeVersionHandle.CreateSynthetic(new TargetPointer(0x1000));

        Mock<IExecutionManager> executionManager = new();
        executionManager.Setup(e => e.GetCodeBlockHandle(pCode)).Returns(codeBlock);
        executionManager.Setup(e => e.GetDebugInfo(codeBlock, out It.Ref<bool>.IsAny)).Returns(TargetPointer.Null);
        executionManager
            .Setup(e => e.GetDiagnosticCodeStartFromEntryPoint(new TargetCodePointer(entryPoint)))
            .Returns(new TargetCodePointer(codeStart));
        Mock<ICodeVersions> codeVersions = new();
        codeVersions.Setup(c => c.GetNativeCodeVersionForIP(pCode)).Returns(nativeCodeVersion);
        codeVersions.Setup(c => c.GetNativeCode(nativeCodeVersion)).Returns(new TargetCodePointer(entryPoint));

        Target target = new TestPlaceholderTarget.Builder(new MockTarget.Architecture { IsLittleEndian = true, Is64Bit = false })
            .AddMockContract(executionManager)
            .AddMockContract(codeVersions)
            .AddMockContract(new Mock<IPlatformMetadata>())
            .AddContract<IDebugInfo>(version: "c1")
            .Build();

        Assert.Empty(target.Contracts.DebugInfo.GetMethodVarInfo(pCode, out uint codeOffset));
        Assert.Equal(CodeOffset, codeOffset);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetDebugInfo_R2R_NoDebugInfoSection_ReturnsNull(string version, MockTarget.Architecture arch)
    {
        const ulong CodeRangeStart = 0x0a0a_0000u;
        const uint CodeRangeSize = 0xc000u;
        const ulong JitManagerAddress = 0x000b_ff00;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const uint RuntimeFunction = 0x100;
        const uint CodeOffset = 4;
        // Make the low addresses readable, as linear address 0 is on wasm, so that dereferencing
        // a null DebugInfoSection decodes zeros instead of failing the read.
        const ulong ReadableZeroPageSize = 0x1000;

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(CodeRangeStart, CodeRangeSize);
        MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([RuntimeFunction], []);
        new MockHashMapBuilder(emBuilder.Builder).PopulatePtrMap(
            r2rInfo.EntryPointToMethodDescMapAddress,
            [(jittedCode.RangeStart + RuntimeFunction, MethodDescAddress)]);
        MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
        MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, JitManagerAddress, r2rModule.Address);
        _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
        Assert.Equal(0ul, r2rInfo.DebugInfoSection);

        TargetCodePointer methodStart = new(CodeRangeStart + RuntimeFunction);
        TargetCodePointer pCode = new(CodeRangeStart + RuntimeFunction + CodeOffset);
        NativeCodeVersionHandle nativeCodeVersion = NativeCodeVersionHandle.CreateSynthetic(new TargetPointer(MethodDescAddress));
        Mock<ICodeVersions> codeVersions = new();
        codeVersions.Setup(c => c.GetNativeCodeVersionForIP(pCode)).Returns(nativeCodeVersion);
        codeVersions.Setup(c => c.GetNativeCode(nativeCodeVersion)).Returns(methodStart);

        MockMemorySpace.MemoryContext memoryContext = emBuilder.Builder.GetMemoryContext();
        Mock<IPrecodeStubs> precodeStubs = new();
        precodeStubs.Setup(p => p.GetInterpreterCodeFromInterpreterPrecodeIfPresent(methodStart)).Returns(methodStart);
        Target target = CreateTarget(emBuilder, configureTarget: targetBuilder => targetBuilder
            .UseReader(ReadWithReadableZeroPage)
            .AddGlobals((Constants.Globals.FeaturePortableEntrypoints, 0ul))
            .AddContract<IFeatureFlags>(version: "c1")
            .AddContract<IDebugInfo>(version: "c1")
            .AddMockContract(codeVersions)
            .AddMockContract(precodeStubs));
        IExecutionManager em = target.Contracts.ExecutionManager;

        CodeBlockHandle? handle = em.GetCodeBlockHandle(pCode);
        Assert.NotNull(handle);
        TargetPointer debugInfo = em.GetDebugInfo(handle.Value, out bool hasFlagByte);
        Assert.Equal(TargetPointer.Null, debugInfo);
        Assert.False(hasFlagByte);

        IDebugInfo debugInfoContract = target.Contracts.DebugInfo;
        Assert.False(debugInfoContract.HasDebugInfo(pCode));
        Assert.Empty(debugInfoContract.GetMethodVarInfo(pCode, out uint varInfoCodeOffset));
        Assert.Equal(CodeOffset, varInfoCodeOffset);
        Assert.Empty(debugInfoContract.GetMethodNativeMap(pCode, preferUninstrumented: false, out uint nativeMapCodeOffset));
        Assert.Equal(CodeOffset, nativeMapCodeOffset);

        int ReadWithReadableZeroPage(ulong address, Span<byte> buffer)
        {
            if (address < ReadableZeroPageSize)
            {
                if (address + (ulong)buffer.Length > ReadableZeroPageSize)
                    return -1;

                buffer.Clear();
                return 0;
            }

            return memoryContext.ReadFromTarget(address, buffer);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetMethodDesc_R2R_WasmVirtualIPRangeList_ResolvesCapturedShape(bool compositeComponent)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint VirtualIPRangeSize = 0x400;
        const uint FunctionBeginAddress = 0x108;
        const ulong CapturedVirtualIP = 0x8001_0109;
        const ulong LoadedImageBase = 0x0090_0000;
        const ulong JitManagerAddress = 0x000b_ff00;
        const ulong ExpectedMethodDescAddress = 0x0101_aaa0;
        ulong moduleAddress = 0;
        ulong runtimeFunctionsAddress = 0;
        int runtimeFunctionSize = 0;

        IExecutionManager em = CreateExecutionManagerContract(
            "c1",
            wasmArch,
            emBuilder =>
            {
                MockExecutionManagerBuilder.JittedCodeRange virtualIPRange =
                    emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, VirtualIPRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([0x80, FunctionBeginAddress, 0x170], []);
                r2rInfo.MinVirtualIP = VirtualIPRangeStart;

                // A component assembly of a composite image leaves LoadedImageBase unset; the image base
                // and entry point map belong to the composite image's ReadyToRunInfo.
                MockReadyToRunInfo compositeInfo = r2rInfo;
                if (compositeComponent)
                {
                    compositeInfo = emBuilder.AddReadyToRunInfo([0x80, FunctionBeginAddress, 0x170], []);
                    r2rInfo.CompositeInfo = compositeInfo.Address;
                }
                compositeInfo.LoadedImageBase = LoadedImageBase;
                runtimeFunctionsAddress = r2rInfo.RuntimeFunctions;
                runtimeFunctionSize = emBuilder.RuntimeFunctionLayout.Size;
                Assert.Equal(MockWasmRuntimeFunctions.EntrySize, runtimeFunctionSize);
                Assert.DoesNotContain(emBuilder.RuntimeFunctionLayout.Fields, field => field.Name == "EndAddress");
                Assert.DoesNotContain(emBuilder.ReadyToRunInfoLayout.Fields,
                    field => field.Name is "NumHotColdMap" or "HotColdMap" or "DelayLoadMethodCallThunks");

                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    compositeInfo.EntryPointToMethodDescMapAddress,
                    [(CapturedVirtualIP, ExpectedMethodDescAddress)]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                moduleAddress = r2rModule.Address;
                _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);
            },
            targetArchitecture: RuntimeInfoArchitecture.Wasm);

        TargetCodePointer virtualIP = new(CapturedVirtualIP);
        CodeBlockHandle? handle = em.GetCodeBlockHandle(virtualIP);

        Assert.NotNull(handle);
        Assert.Equal(new TargetPointer(ExpectedMethodDescAddress), em.GetMethodDesc(handle.Value));
        Assert.Equal(new TargetPointer(CapturedVirtualIP), em.GetStartAddress(handle.Value));
        Assert.Equal(new TargetPointer(MockWasmRuntimeFunctions.DefaultGCInfoBase), em.GetUnwindInfoBaseAddress(handle.Value));
        Assert.Equal(new TargetPointer(runtimeFunctionsAddress + (ulong)runtimeFunctionSize), em.GetUnwindInfo(handle.Value));
        Assert.Equal(new TargetPointer(moduleAddress), em.FindReadyToRunModule(new TargetPointer(CapturedVirtualIP)));
        Assert.Equal(CodeKind.ReadyToRun, em.GetCodeKind(virtualIP));
    }

    [Fact]
    public void ReadyToRunInfo_WasmMissingOptionalFields_TryReadAllFields()
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        MockExecutionManagerBuilder emBuilder = new(
            "c1",
            wasmArch,
            MockExecutionManagerBuilder.DefaultAllocationRange,
            isWasm: true);
        MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([0x100], []);
        r2rInfo.MinVirtualIP = 0x8001_0001;
        r2rInfo.LoadedImageBase = 0x0090_0000;
        Target target = CreateTarget(
            emBuilder,
            RuntimeInfoOperatingSystem.Windows,
            RuntimeInfoArchitecture.Wasm);

        Data.ReadyToRunInfo data =
            target.ProcessedData.GetOrAdd<Data.ReadyToRunInfo>(r2rInfo.Address);
        Assert.True(data.TryReadAllFields());

        Assert.Null(data.NumHotColdMap);
        Assert.Null(data.DelayLoadMethodCallThunks);
    }

    [Theory]
    [InlineData(10, 3u)]
    [InlineData(11, 4u)]
    [InlineData(20, 4u)]
    [InlineData(21, 5u)]
    [InlineData(32, 5u)]
    [InlineData(33, 5u)]
    [InlineData(34, 5u)]
    [InlineData(35, 6u)]
    public void GetGCInfo_R2R_WasmVirtualIPUsesGCInfoBase(ushort majorVersion, uint expectedGCVersion)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint FunctionBeginAddress = 0x108;
        const ulong LoadedImageBase = 0x0090_0000;
        const ulong GCInfoBase = MockWasmRuntimeFunctions.DefaultGCInfoBase;
        const uint UnwindDataRva = 0x80;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const ulong JitManagerAddress = 0x000b_ff00;
        const byte ExpectedGCInfoByte = 0xa5;

        MockExecutionManagerBuilder emBuilder = new(
            "c1",
            wasmArch,
            MockExecutionManagerBuilder.DefaultAllocationRange,
            isWasm: true);
        MockExecutionManagerBuilder.JittedCodeRange virtualIPRange =
            emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, 0x400);
        MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([FunctionBeginAddress], []);
        r2rInfo.MinVirtualIP = VirtualIPRangeStart;
        r2rInfo.LoadedImageBase = LoadedImageBase;
        r2rInfo.ReadyToRunHeader = emBuilder.AddReadyToRunHeader(majorVersion: majorVersion).Address;
        emBuilder.SetRuntimeFunctionUnwindData(r2rInfo, index: 0, UnwindDataRva);
        emBuilder.Builder.AddHeapFragment(new MockMemorySpace.HeapFragment
        {
            Address = GCInfoBase + UnwindDataRva,
            // Frame size 128, function length 32, followed by the GC info.
            Data = [0x88, 0x20, ExpectedGCInfoByte],
            Name = "WASM unwind and GC info",
        });

        MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
        hashMapBuilder.PopulatePtrMap(
            r2rInfo.EntryPointToMethodDescMapAddress,
            [(VirtualIPRangeStart + FunctionBeginAddress, MethodDescAddress)]);
        MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
        _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);

        IGCInfoHandle gcInfoHandle = Mock.Of<IGCInfoHandle>();
        Mock<IGCInfo> gcInfoContract = new(MockBehavior.Strict);
        gcInfoContract.Setup(c => c.DecodePlatformSpecificGCInfo(new TargetPointer(GCInfoBase + UnwindDataRva + 2), expectedGCVersion))
            .Returns(gcInfoHandle);
        gcInfoContract.Setup(c => c.GetCodeLength(gcInfoHandle)).Returns(32u);
        Target target = CreateTarget(
            emBuilder,
            RuntimeInfoOperatingSystem.Windows,
            RuntimeInfoArchitecture.Wasm,
            targetBuilder => targetBuilder.AddMockContract(gcInfoContract));
        IExecutionManager em = target.Contracts.ExecutionManager;
        CodeBlockHandle? handle =
            em.GetCodeBlockHandle(new TargetCodePointer(VirtualIPRangeStart + FunctionBeginAddress));

        Assert.NotNull(handle);
        em.GetGCInfo(handle.Value, out TargetPointer gcInfo, out uint gcVersion);
        Assert.Equal(new TargetPointer(GCInfoBase + UnwindDataRva + 2), gcInfo);
        Assert.Equal(expectedGCVersion, gcVersion);
        Assert.Equal(ExpectedGCInfoByte, target.Read<byte>(gcInfo));
        em.GetMethodRegionInfo(handle.Value, out uint hotSize, out TargetPointer coldStart, out uint coldSize);
        Assert.Equal(32u, hotSize);
        Assert.Equal(TargetPointer.Null, coldStart);
        Assert.Equal(0u, coldSize);
    }

    [Fact]
    public void GetUnwindInfoBaseAddress_R2R_WasmRejectsNullGCInfoBase()
    {
        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint FunctionBeginAddress = 0x100;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const ulong JitManagerAddress = 0x000b_ff00;
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        MockExecutionManagerBuilder emBuilder = new(
            "c1", wasmArch, MockExecutionManagerBuilder.DefaultAllocationRange, isWasm: true);
        MockExecutionManagerBuilder.JittedCodeRange virtualIPRange =
            emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, 0x400);
        MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([FunctionBeginAddress], []);
        r2rInfo.MinVirtualIP = VirtualIPRangeStart;
        r2rInfo.LoadedImageBase = 0x0090_0000;
        r2rInfo.GCInfoBase = 0;
        new MockHashMapBuilder(emBuilder.Builder).PopulatePtrMap(
            r2rInfo.EntryPointToMethodDescMapAddress,
            [(VirtualIPRangeStart + FunctionBeginAddress, MethodDescAddress)]);
        MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
        emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);
        IExecutionManager em = CreateTarget(emBuilder, targetArchitecture: RuntimeInfoArchitecture.Wasm).Contracts.ExecutionManager;
        CodeBlockHandle? handle = em.GetCodeBlockHandle(new TargetCodePointer(VirtualIPRangeStart + FunctionBeginAddress));

        Assert.NotNull(handle);
        Assert.Throws<InvalidOperationException>(() => em.GetUnwindInfoBaseAddress(handle.Value));
        Assert.Throws<InvalidOperationException>(() => em.GetGCInfo(handle.Value, out _, out _));
    }

    [Fact]
    public void GetCodeKind_R2R_WasmVirtualIPRangeList_RejectsBoundariesAndKeepsAdjacentRangesSeparate()
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong FirstRangeStart = 0x8001_0001;
        const ulong SecondRangeStart = 0x8001_0201;
        const uint RangeSize = 0x200;
        const ulong JitManagerAddress = 0x000b_ff00;
        ulong firstModuleAddress = 0;
        ulong secondModuleAddress = 0;

        IExecutionManager em = CreateExecutionManagerContract(
            "c1",
            wasmArch,
            emBuilder =>
            {
                MockExecutionManagerBuilder.JittedCodeRange firstRange =
                    emBuilder.AllocateJittedCodeRange(FirstRangeStart, RangeSize);
                MockReadyToRunInfo firstInfo = emBuilder.AddReadyToRunInfo([0], []);
                firstInfo.MinVirtualIP = FirstRangeStart;
                firstInfo.LoadedImageBase = 0x0090_0000;
                MockLoaderModule firstModule = emBuilder.AddReadyToRunModule(firstInfo.Address);
                firstModuleAddress = firstModule.Address;
                MockVirtualIPRangeSection firstNode =
                    emBuilder.AddVirtualIPRangeSection(firstRange, JitManagerAddress, firstModule.Address, registerAsHead: false);

                MockExecutionManagerBuilder.JittedCodeRange secondRange =
                    emBuilder.AllocateJittedCodeRange(SecondRangeStart, RangeSize);
                MockReadyToRunInfo secondInfo = emBuilder.AddReadyToRunInfo([0], []);
                secondInfo.MinVirtualIP = SecondRangeStart;
                secondInfo.LoadedImageBase = 0x00a0_0000;
                MockLoaderModule secondModule = emBuilder.AddReadyToRunModule(secondInfo.Address);
                secondModuleAddress = secondModule.Address;
                _ = emBuilder.AddVirtualIPRangeSection(secondRange, JitManagerAddress, secondModule.Address, firstNode.Address);
            },
            targetArchitecture: RuntimeInfoArchitecture.Wasm);

        Assert.Equal(CodeKind.Unknown, em.GetCodeKind(new TargetCodePointer(FirstRangeStart - 2)));
        Assert.Equal(new TargetPointer(firstModuleAddress), em.FindReadyToRunModule(new TargetPointer(FirstRangeStart)));
        Assert.Equal(new TargetPointer(secondModuleAddress), em.FindReadyToRunModule(new TargetPointer(SecondRangeStart)));
        Assert.Equal(CodeKind.Unknown, em.GetCodeKind(new TargetCodePointer(SecondRangeStart + RangeSize)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GetDebugInfoAndExceptionClauses_R2R_WasmUsesLoadedImageBase(bool funclet, bool filter)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint RootBeginAddress = 0x100;
        const uint FuncletBeginAddress = 0x120;
        const uint LoadedImageBase = 0x0090_0000;
        const uint DebugInfoRva = 0x80;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const ulong JitManagerAddress = 0x000b_ff00;
        const byte ExpectedDebugInfoByte = 0xa5;

        MockExecutionManagerBuilder emBuilder = new(
            "c1", wasmArch, MockExecutionManagerBuilder.DefaultAllocationRange, isWasm: true);
        var range = emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, 0x400);
        MockReadyToRunInfo info = emBuilder.AddReadyToRunInfo([0x80, RootBeginAddress, 0x8000_0000 | FuncletBeginAddress], []);
        info.MinVirtualIP = VirtualIPRangeStart;
        info.LoadedImageBase = LoadedImageBase;
        new MockHashMapBuilder(emBuilder.Builder).PopulatePtrMap(
            info.EntryPointToMethodDescMapAddress, [(VirtualIPRangeStart + RootBeginAddress, MethodDescAddress)]);
        MockLoaderModule module = emBuilder.AddReadyToRunModule(info.Address);
        emBuilder.AddVirtualIPRangeSection(range, JitManagerAddress, module.Address);
        emBuilder.SetDebugInfoSection(info, DebugInfoRva, 5);
        emBuilder.Builder.AddHeapFragment(new MockMemorySpace.HeapFragment
        {
            Address = LoadedImageBase + DebugInfoRva,
            // NativeArray: three entries, one-byte block offset, leaf for index 1, no lookback.
            Data = [0x18, 0x01, 0x08, 0x00, ExpectedDebugInfoByte],
            Name = "WASM debug info",
        });
        Dictionary<DataType, Target.TypeInfo> exceptionTypes =
            AddWasmExceptionInfo(
                emBuilder,
                info,
                LoadedImageBase,
                RootBeginAddress,
                filter,
                FuncletBeginAddress - RootBeginAddress);

        MethodDescHandle methodHandle = new(new TargetPointer(MethodDescAddress));
        TargetPointer methodTable = new(0x0102_0000);
        ITypeHandle typeHandle = new TargetTypeHandle(methodTable);
        Mock<IRuntimeTypeSystem> rts = new(MockBehavior.Strict);
        rts.Setup(r => r.GetMethodDescHandle(new TargetPointer(MethodDescAddress))).Returns(methodHandle);
        rts.Setup(r => r.GetMethodTable(methodHandle)).Returns(methodTable);
        rts.Setup(r => r.GetTypeHandle(methodTable)).Returns(typeHandle);
        rts.Setup(r => r.GetModule(typeHandle)).Returns(new TargetPointer(module.Address));
        Target target = CreateTarget(emBuilder, RuntimeInfoOperatingSystem.Windows, RuntimeInfoArchitecture.Wasm,
            targetBuilder => targetBuilder.AddTypes(exceptionTypes).AddMockContract(rts));
        IExecutionManager em = target.Contracts.ExecutionManager;

        CodeBlockHandle? handle = em.GetCodeBlockHandle(
            new TargetCodePointer(VirtualIPRangeStart + (funclet ? FuncletBeginAddress : RootBeginAddress)));
        Assert.NotNull(handle);
        TargetPointer debugInfo = em.GetDebugInfo(handle.Value, out bool hasFlagByte);
        Assert.False(hasFlagByte);
        Assert.Equal(new TargetPointer(LoadedImageBase + DebugInfoRva + 4), debugInfo);
        Assert.Equal(ExpectedDebugInfoByte, target.Read<byte>(debugInfo));
        ExceptionClauseInfo clause = Assert.Single(em.GetExceptionClauses(handle.Value));
        Assert.Equal(
            filter ? ExceptionClauseInfo.ExceptionClauseFlags.Filter : ExceptionClauseInfo.ExceptionClauseFlags.Finally,
            clause.ClauseType);
        Assert.Equal(2u, clause.TryStartPC);
        Assert.Equal(16u, clause.TryEndPC);
        Assert.Equal(filter ? 48u : FuncletBeginAddress - RootBeginAddress, clause.HandlerStartPC);
        Assert.Equal(filter ? 64u : 48u, clause.HandlerEndPC);
        Assert.Null(clause.ClassToken);
        Assert.Equal(filter ? FuncletBeginAddress - RootBeginAddress + 2 : null, clause.FilterOffset);
        Assert.Equal(filter, em.IsFilterFunclet(handle.Value));
    }

    private static Dictionary<DataType, Target.TypeInfo> AddWasmExceptionInfo(
        MockExecutionManagerBuilder emBuilder,
        MockReadyToRunInfo info,
        uint imageBase,
        uint methodRva,
        bool filter,
        uint funcletOffset)
    {
        const uint CoreInfoRva = 0x200;
        const uint CoreHeaderRva = 0x210;
        const uint ExceptionTableRva = 0x300;
        const uint ClauseRva = 0x340;
        const uint ClauseSize = 24;
        Dictionary<DataType, Target.TypeInfo> types = [];
        info.Composite = imageBase + CoreInfoRva;
        AddWords(imageBase + CoreInfoRva, DataType.ReadyToRunCoreInfo,
            [new("Header", DataType.pointer)], [imageBase + CoreHeaderRva]);
        AddWords(imageBase + CoreHeaderRva, DataType.ReadyToRunCoreHeader,
            [new("NumberOfSections", DataType.uint32)], [1]);
        AddWords(imageBase + CoreHeaderRva + 4, DataType.ReadyToRunSection,
            [new("Type", DataType.uint32), new("Section", DataType.ImageDataDirectory, 8)],
            [104, ExceptionTableRva, 16]);
        AddWords(imageBase + ExceptionTableRva, DataType.ExceptionLookupTableEntry,
            [new("MethodStartRVA", DataType.uint32), new("ExceptionInfoRVA", DataType.uint32)],
            [methodRva, ClauseRva, uint.MaxValue, ClauseRva + ClauseSize]);
        AddWords(imageBase + ClauseRva, DataType.R2RExceptionClause,
            [new("Flags", DataType.uint32), new("TryStartPC", DataType.uint32), new("TryEndPC", DataType.uint32),
             new("HandlerStartPC", DataType.uint32), new("HandlerEndPC", DataType.uint32), new("ClassToken", DataType.uint32)],
            filter
                ? [1, 2, 16, 48, 64, funcletOffset + 2]
                : [2, 2, 16, funcletOffset, 48, 0]);
        return types;

        void AddWords(uint address, DataType type, TargetTestHelpers.Field[] fields, uint[] words)
        {
            TargetTestHelpers helpers = emBuilder.Builder.TargetTestHelpers;
            var layout = helpers.LayoutFields(TargetTestHelpers.FieldLayout.Packed, fields);
            types[type] = new Target.TypeInfo { Fields = layout.Fields, Size = layout.Stride };
            byte[] data = new byte[words.Length * sizeof(uint)];
            for (int i = 0; i < words.Length; i++)
                helpers.Write(data.AsSpan(i * sizeof(uint), sizeof(uint)), words[i]);
            emBuilder.Builder.AddHeapFragment(new MockMemorySpace.HeapFragment
            {
                Address = address,
                Data = data,
                Name = type.ToString(),
            });
        }
    }

    [Fact]
    public void GetCodeKind_R2R_WasmVirtualIPMissingFromList_DoesNotUseRangeSectionMap()
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint VirtualIPRangeSize = 0x400;
        const ulong JitManagerAddress = 0x000b_ff00;

        IExecutionManager em = CreateExecutionManagerContract(
            "c1",
            wasmArch,
            emBuilder =>
            {
                MockExecutionManagerBuilder.JittedCodeRange falseMappedRange =
                    emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, VirtualIPRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([0x100], []);
                r2rInfo.MinVirtualIP = VirtualIPRangeStart;
                r2rInfo.LoadedImageBase = 0x0090_0000;
                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection =
                    emBuilder.AddReadyToRunRangeSection(falseMappedRange, JitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(falseMappedRange, rangeSection.Address);
            },
            targetArchitecture: RuntimeInfoArchitecture.Wasm);

        TargetCodePointer virtualIP = new(VirtualIPRangeStart + 0x100);
        Assert.Null(em.GetCodeBlockHandle(virtualIP));
        Assert.Equal(CodeKind.Unknown, em.GetCodeKind(virtualIP));
        Assert.Equal(TargetPointer.Null, em.FindReadyToRunModule(virtualIP.AsTargetPointer));
    }

    [Theory]
    [InlineData("self-cycle")]
    [InlineData("two-node-cycle")]
    [InlineData("inverted-range")]
    [InlineData("null-module")]
    [InlineData("overlap")]
    public void GetCodeKind_R2R_WasmVirtualIPCorruptList_FailsClosed(string corruption)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint VirtualIPRangeSize = 0x200;
        const ulong ProbeVirtualIP = VirtualIPRangeStart + 0x10;
        const ulong JitManagerAddress = 0x000b_ff00;

        IExecutionManager em = CreateExecutionManagerContract(
            "c1",
            wasmArch,
            emBuilder =>
            {
                MockExecutionManagerBuilder.JittedCodeRange virtualIPRange =
                    emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, VirtualIPRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([0], []);
                r2rInfo.MinVirtualIP = VirtualIPRangeStart;
                r2rInfo.LoadedImageBase = 0x0090_0000;
                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);

                switch (corruption)
                {
                    case "self-cycle":
                    {
                        MockVirtualIPRangeSection node =
                            emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);
                        node.Next = node.Address;
                        break;
                    }
                    case "two-node-cycle":
                    {
                        MockVirtualIPRangeSection first =
                            emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address, registerAsHead: false);
                        MockVirtualIPRangeSection second =
                            emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address, first.Address, registerAsHead: false);
                        first.Next = second.Address;
                        emBuilder.SetVirtualIPRangeListHead(first.Address);
                        break;
                    }
                    case "inverted-range":
                    {
                        MockVirtualIPRangeSection node =
                            emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);
                        MockRangeSection range = emBuilder.GetRangeSection(node);
                        range.RangeBegin = range.RangeEndOpen;
                        break;
                    }
                    case "null-module":
                        _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModuleAddress: 0);
                        break;
                    case "overlap":
                    {
                        MockVirtualIPRangeSection first =
                            emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address, registerAsHead: false);
                        _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address, first.Address);
                        break;
                    }
                    default:
                        throw new InvalidOperationException(corruption);
                }
            },
            targetArchitecture: RuntimeInfoArchitecture.Wasm);

        Assert.Null(em.GetCodeBlockHandle(new TargetCodePointer(ProbeVirtualIP)));
        Assert.Equal(CodeKind.Unknown, em.GetCodeKind(new TargetCodePointer(ProbeVirtualIP)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetMethodDesc_R2R_WasmVirtualIPUnrelatedRegistration(bool registrationComplete)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        const ulong InitializedRangeStart = 0x8001_0001;
        const ulong PendingRangeStart = 0x8002_0001;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const ulong JitManagerAddress = 0x000b_ff00;
        ulong initializedModule = 0;

        IExecutionManager em = CreateExecutionManagerContract("c1", wasmArch, emBuilder =>
        {
            var initializedRange = emBuilder.AllocateJittedCodeRange(InitializedRangeStart, 0x200);
            MockReadyToRunInfo initializedInfo = emBuilder.AddReadyToRunInfo([0], []);
            initializedInfo.MinVirtualIP = InitializedRangeStart;
            initializedInfo.LoadedImageBase = 0x0090_0000;
            new MockHashMapBuilder(emBuilder.Builder).PopulatePtrMap(
                initializedInfo.EntryPointToMethodDescMapAddress, [(InitializedRangeStart, MethodDescAddress)]);
            initializedModule = emBuilder.AddReadyToRunModule(initializedInfo.Address).Address;
            MockVirtualIPRangeSection tail = emBuilder.AddVirtualIPRangeSection(
                initializedRange, JitManagerAddress, initializedModule, registerAsHead: false);

            var pendingRange = emBuilder.AllocateJittedCodeRange(PendingRangeStart, 0x200);
            MockReadyToRunInfo pendingInfo = emBuilder.AddReadyToRunInfo([0], []);
            pendingInfo.MinVirtualIP = registrationComplete ? PendingRangeStart : 0;
            pendingInfo.LoadedImageBase = 0x00a0_0000;
            MockLoaderModule pendingModule = emBuilder.AddReadyToRunModule(pendingInfo.Address);
            emBuilder.AddVirtualIPRangeSection(pendingRange, JitManagerAddress, pendingModule.Address, tail.Address);
        }, targetArchitecture: RuntimeInfoArchitecture.Wasm);

        CodeBlockHandle? handle = em.GetCodeBlockHandle(new TargetCodePointer(InitializedRangeStart));
        Assert.NotNull(handle);
        Assert.Equal(new TargetPointer(MethodDescAddress), em.GetMethodDesc(handle.Value));
        Assert.Equal(new TargetPointer(initializedModule), em.FindReadyToRunModule(new TargetPointer(InitializedRangeStart)));
        Assert.Equal(registrationComplete ? CodeKind.ReadyToRun : CodeKind.Unknown,
            em.GetCodeKind(new TargetCodePointer(PendingRangeStart)));
    }

    [Theory]
    [InlineData(1024, false)]
    [InlineData(1025, false)]
    [InlineData(2, true)]
    [InlineData(1025, true)]
    public void FindReadyToRunModule_WasmVirtualIPLongList(int count, bool cycle)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        const ulong FirstRangeStart = 0x8001_0001;
        const uint RangeSize = 0x200;
        const ulong JitManagerAddress = 0x000b_ff00;
        ulong firstModule = 0;
        ulong lastModule = 0;

        IExecutionManager em = CreateExecutionManagerContract("c1", wasmArch, emBuilder =>
        {
            ulong head = 0;
            MockVirtualIPRangeSection? tail = null;
            for (int i = 0; i < count; i++)
            {
                ulong rangeStart = FirstRangeStart + (ulong)i * RangeSize;
                var range = emBuilder.AllocateJittedCodeRange(rangeStart, RangeSize);
                MockReadyToRunInfo info = emBuilder.AddReadyToRunInfo([0], []);
                info.MinVirtualIP = rangeStart;
                info.LoadedImageBase = 0x0090_0000 + (ulong)i * RangeSize;
                MockLoaderModule module = emBuilder.AddReadyToRunModule(info.Address);
                MockVirtualIPRangeSection node = emBuilder.AddVirtualIPRangeSection(
                    range, JitManagerAddress, module.Address, head, registerAsHead: false);
                head = node.Address;
                if (i == 0)
                {
                    tail = node;
                    firstModule = module.Address;
                }
                lastModule = module.Address;
            }
            if (cycle)
                tail!.Next = head;
            emBuilder.SetVirtualIPRangeListHead(head);
        }, targetArchitecture: RuntimeInfoArchitecture.Wasm);

        Assert.Equal(new TargetPointer(cycle ? 0 : lastModule),
            em.FindReadyToRunModule(new TargetPointer(FirstRangeStart + (ulong)(count - 1) * RangeSize)));
        Assert.Equal(new TargetPointer(cycle ? 0 : firstModule),
            em.FindReadyToRunModule(new TargetPointer(FirstRangeStart)));
        Assert.Equal(TargetPointer.Null,
            em.FindReadyToRunModule(new TargetPointer(FirstRangeStart + (ulong)count * RangeSize)));
    }

    [Fact]
    public void GetMethodDesc_R2R_WasmFuncletUsesGroupedBeginAddressAndControllingMethodDesc()
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };

        const ulong VirtualIPRangeStart = 0x8001_0001;
        const uint RootBeginAddress = 0x100;
        const uint FuncletBeginAddress = 0x120;
        const uint FlaggedFuncletBeginAddress = 0x8000_0120;
        const ulong MethodDescAddress = 0x0101_aaa0;
        const ulong JitManagerAddress = 0x000b_ff00;
        ulong runtimeFunctionsAddress = 0;
        int runtimeFunctionSize = 0;

        IExecutionManager em = CreateExecutionManagerContract(
            "c1",
            wasmArch,
            emBuilder =>
            {
                MockExecutionManagerBuilder.JittedCodeRange virtualIPRange =
                    emBuilder.AllocateJittedCodeRange(VirtualIPRangeStart, 0x400);
                uint[] functions = new uint[34];
                Array.Fill(functions, uint.MaxValue);
                functions[0] = RootBeginAddress;
                functions[32] = FlaggedFuncletBeginAddress;
                functions[33] = 0x180;
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo(functions, []);
                r2rInfo.MinVirtualIP = VirtualIPRangeStart;
                r2rInfo.LoadedImageBase = 0x0090_0000;
                runtimeFunctionsAddress = r2rInfo.RuntimeFunctions;
                runtimeFunctionSize = emBuilder.RuntimeFunctionLayout.Size;
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    [(VirtualIPRangeStart + RootBeginAddress, MethodDescAddress)]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, JitManagerAddress, r2rModule.Address);
            },
            targetArchitecture: RuntimeInfoArchitecture.Wasm);

        CodeBlockHandle? root = em.GetCodeBlockHandle(new TargetCodePointer(VirtualIPRangeStart + RootBeginAddress));
        CodeBlockHandle? funclet = em.GetCodeBlockHandle(new TargetCodePointer(VirtualIPRangeStart + FuncletBeginAddress + 2));

        Assert.NotNull(root);
        Assert.NotNull(funclet);
        Assert.Equal(new TargetPointer(MethodDescAddress), em.GetMethodDesc(root.Value));
        Assert.Equal(new TargetPointer(MethodDescAddress), em.GetMethodDesc(funclet.Value));
        Assert.False(em.IsFunclet(root.Value));
        Assert.True(em.IsFunclet(funclet.Value));
        Assert.Equal(em.GetStartAddress(root.Value), em.GetStartAddress(funclet.Value));
        Assert.Equal(new TargetPointer(VirtualIPRangeStart + FuncletBeginAddress), em.GetFuncletStartAddress(funclet.Value));
        Assert.Equal(new TargetPointer(runtimeFunctionsAddress + 32 * (ulong)runtimeFunctionSize), em.GetUnwindInfo(funclet.Value));
    }

    [Theory]
    [InlineData(65_536, true)]
    [InlineData(65_537, false)]
    public void FindReadyToRunModule_WasmVirtualIPTraversalBudget(int count, bool withinBudget)
    {
        const int NodeBudget = 65_536;
        const ulong FirstRangeStart = 0x8001_0001;
        const uint RangeSize = 0x200;
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        var allocationRange = MockExecutionManagerBuilder.DefaultAllocationRange with
        {
            ExecutionManagerStart = 0x0100_0000,
            ExecutionManagerEnd = 0x0400_0000,
        };
        MockExecutionManagerBuilder emBuilder = new("c1", wasmArch, allocationRange, isWasm: true);
        (ulong nodes, ulong firstModule, ulong lastModule) =
            emBuilder.AddVirtualIPRangeSectionArray(count, FirstRangeStart, RangeSize, 0x000b_ff00);
        int nodeSize = emBuilder.VirtualIPRangeSectionLayout.Size;
        int highestNodeRead = -1;
        MockMemorySpace.MemoryContext memory = emBuilder.Builder.GetMemoryContext();
        Target target = CreateTarget(emBuilder, RuntimeInfoOperatingSystem.Windows, RuntimeInfoArchitecture.Wasm,
            targetBuilder => targetBuilder.UseReader((address, buffer) =>
            {
                if (address >= nodes && address < nodes + (ulong)(count * nodeSize))
                    highestNodeRead = Math.Max(highestNodeRead, (int)((address - nodes) / (ulong)nodeSize));
                return memory.ReadFromTarget(address, buffer);
            }));
        IExecutionManager em = target.Contracts.ExecutionManager;

        TargetPointer firstResult = em.FindReadyToRunModule(new TargetPointer(FirstRangeStart));
        Assert.Equal(NodeBudget - 1, highestNodeRead);
        Assert.Equal(new TargetPointer(withinBudget ? firstModule : 0), firstResult);
        Assert.Equal(new TargetPointer(withinBudget ? lastModule : 0),
            em.FindReadyToRunModule(new TargetPointer(FirstRangeStart + (ulong)(count - 1) * RangeSize)));
        Assert.Equal(NodeBudget - 1, highestNodeRead);
        Assert.Equal(withinBudget ? CodeKind.ReadyToRun : CodeKind.Unknown,
            em.GetCodeKind(new TargetCodePointer(FirstRangeStart)));
        Assert.Equal(NodeBudget - 1, highestNodeRead);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_R2R_MultipleRuntimeFunctions(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        TargetPointer[] methodDescAddresses = [0x0101_aaa0, 0x0201_aaa0];

        uint[] runtimeFunctions = [0x100, 0xc00];
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo(runtimeFunctions, []);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    [
                        (jittedCode.RangeStart + runtimeFunctions[0], methodDescAddresses[0].Value),
                        (jittedCode.RangeStart + runtimeFunctions[1], methodDescAddresses[1].Value),
                    ]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        {
            // Match first function
            var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunctions[0]);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[0], actualMethodDesc);
        }
        {
            // After first function, before second - match first function
            uint betweenFirstAndSecond = runtimeFunctions[0] + (runtimeFunctions[1] - runtimeFunctions[0]) / 2;
            var handle = em.GetCodeBlockHandle(codeRangeStart + betweenFirstAndSecond);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[0], actualMethodDesc);
        }
        {
            // Match second function
            var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunctions[1]);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[1], actualMethodDesc);
        }
        {
            // After second/last function - match second/last function
            var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunctions[1] * 2);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[1], actualMethodDesc);
        }
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_R2R_HotColdBlock(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        TargetPointer[] methodDescAddresses = [0x0101_aaa0, 0x0201_aaa0];

        uint[] runtimeFunctions = [0x100, 0x200, 0x300, 0x400, 0x500];
        uint[] hotColdMap = [3, 0, 4, 1];
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo(runtimeFunctions, hotColdMap);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    [
                        (jittedCode.RangeStart + runtimeFunctions[hotColdMap[1]], methodDescAddresses[0].Value),
                        (jittedCode.RangeStart + runtimeFunctions[hotColdMap[3]], methodDescAddresses[1].Value),
                    ]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        // Hot and cold parts should map to the same method desc
        for (int i = 0; i < hotColdMap.Length; i++)
        {
            // Function start
            var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunctions[hotColdMap[i]]);
            Assert.NotNull(handle);
            TargetPointer actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[i / 2], actualMethodDesc);

            // Past function start
            handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunctions[hotColdMap[i]] + 8);
            Assert.NotNull(handle);
            actualMethodDesc = em.GetMethodDesc(handle.Value);
            Assert.Equal(methodDescAddresses[i / 2], actualMethodDesc);
        }
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetUnwindInfoBaseAddress_R2R_ManyRuntimeFunction(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u; // arbitrary
        const uint codeRangeSize = 0xc000u; // arbitrary
        const ulong jitManagerAddress = 0x000b_ff00; // arbitrary

        uint runtimeFunction = 0x100;
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([runtimeFunction], []);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(
                    r2rInfo.EntryPointToMethodDescMapAddress,
                    [(jittedCode.RangeStart + runtimeFunction, 0x0101_aaa0)]);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        var handle = em.GetCodeBlockHandle(codeRangeStart + runtimeFunction);
        Assert.NotNull(handle);
        TargetPointer actualBaseAddress = em.GetUnwindInfoBaseAddress(handle.Value);
        Assert.Equal(new TargetPointer(codeRangeStart), actualBaseAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_CollectibleFragmentNext(string version, MockTarget.Architecture arch)
    {
        // Regression test: RangeSectionFragment.Next uses bit 0 as a collectible flag (see
        // RangeSectionFragmentPointer in codeman.h). If the cDAC fails to strip this bit before
        // following the pointer, it reads from a misaligned address and produces garbage data.
        // This test creates a two-fragment chain where the head fragment (in the map) has an empty
        // range and its Next pointer has the collectible tag bit set. The tail fragment (not in the
        // map) covers the actual code range. The lookup must traverse the chain to find the method.
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x450;

        const ulong jitManagerAddress = 0x000b_ff00;
        const ulong expectedMethodDescAddress = 0x0101_aaa0;

        ulong methodStart = 0;
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                methodStart = emBuilder.AddJittedMethod(jittedCode, methodSize, expectedMethodDescAddress).CodeAddress;

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                MockRangeSectionFragment tailFragment = emBuilder.AddUnmappedRangeSectionFragment(jittedCode, rangeSection.Address);
                _ = emBuilder.AddRangeSectionFragmentWithCollectibleNext(jittedCode, rangeSection.Address, tailFragment.Address);
            });

        var eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart));
        Assert.NotNull(eeInfo);
        TargetPointer actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetJitManagerInfo_EE_ReturnsManagerAddress(string version, MockTarget.Architecture arch)
    {
        ulong expectedManagerAddress = 0;
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder => expectedManagerAddress = emBuilder.EEJitManagerAddress);
        JitManagerInfo info = em.GetJitManagerInfo(JitManagerKind.EE)!.Value;
        Assert.Equal(new TargetPointer(expectedManagerAddress), info.ManagerAddress);
        Assert.Equal(0u, info.CodeType);
        Assert.Equal(TargetPointer.Null, info.HeapListAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetJitManagerInfo_EE_WithCodeHeaps(string version, MockTarget.Architecture arch)
    {
        const ulong expectedHeapList = 0x0099_aa00;
        ulong expectedManagerAddress = 0;
        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder => expectedManagerAddress = emBuilder.EEJitManagerAddress,
            allCodeHeaps: expectedHeapList);
        JitManagerInfo info = em.GetJitManagerInfo(JitManagerKind.EE)!.Value;
        Assert.Equal(new TargetPointer(expectedManagerAddress), info.ManagerAddress);
        Assert.Equal(0u, info.CodeType);
        Assert.Equal(new TargetPointer(expectedHeapList), info.HeapListAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapInfo_LoaderCodeHeap(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockLoaderCodeHeap heap = emBuilder.AddLoaderCodeHeap();
        LinkHeapIntoAllCodeHeaps(emBuilder, heap.Address);
        var target = CreateTarget(emBuilder);

        var em = target.Contracts.ExecutionManager;
        ICodeHeapInfo info = em.GetCodeHeapInfos(JitManagerKind.EE).Single();
        Assert.IsType<LoaderCodeHeapInfo>(info);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapInfo_HostCodeHeap(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        TargetPointer baseAddr    = new(0x0001_0000);
        TargetPointer currentAddr = new(0x0001_8000);
        MockHostCodeHeap heap = emBuilder.AddHostCodeHeap(baseAddr.Value, currentAddr.Value);
        LinkHeapIntoAllCodeHeaps(emBuilder, heap.Address);
        var target = CreateTarget(emBuilder);

        var em = target.Contracts.ExecutionManager;
        ICodeHeapInfo info = em.GetCodeHeapInfos(JitManagerKind.EE).Single();
        Assert.IsType<HostCodeHeapInfo>(info);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapInfo_LoaderCodeHeap_ReturnsLoaderHeapAddress(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockLoaderCodeHeap heap = emBuilder.AddLoaderCodeHeap();
        LinkHeapIntoAllCodeHeaps(emBuilder, heap.Address);
        var target = CreateTarget(emBuilder);

        var em = target.Contracts.ExecutionManager;
        LoaderCodeHeapInfo loader = Assert.IsType<LoaderCodeHeapInfo>(em.GetCodeHeapInfos(JitManagerKind.EE).Single());
        Target.TypeInfo loaderCodeHeapType = TargetTestHelpers.CreateTypeInfo(emBuilder.LoaderCodeHeapLayout);
        ulong loaderHeapFieldOffset = (ulong)loaderCodeHeapType.Fields[nameof(Data.LoaderCodeHeap.LoaderHeap)].Offset;
        Assert.Equal(new TargetPointer(heap.Address + loaderHeapFieldOffset), loader.LoaderHeapAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapInfo_HostCodeHeap_ReturnsAddresses(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        TargetPointer expectedBase    = new(0x0002_0000);
        TargetPointer expectedCurrent = new(0x0002_4000);
        MockHostCodeHeap heap = emBuilder.AddHostCodeHeap(expectedBase.Value, expectedCurrent.Value);
        LinkHeapIntoAllCodeHeaps(emBuilder, heap.Address);
        var target = CreateTarget(emBuilder);

        var em = target.Contracts.ExecutionManager;
        HostCodeHeapInfo host = Assert.IsType<HostCodeHeapInfo>(em.GetCodeHeapInfos(JitManagerKind.EE).Single());
        Assert.Equal(expectedBase, host.BaseAddress);
        Assert.Equal(expectedCurrent, host.CurrentAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapList_SingleNode(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockLoaderCodeHeap heap = emBuilder.AddLoaderCodeHeap();

        TargetPointer codeRangeStart = new(0x1000_0000);
        uint codeRangeSize = 0x1000;
        var nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart.Value, codeRangeSize);

        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart.Value,
            endAddress: codeRangeStart.Value + codeRangeSize,
            mapBase: codeRangeStart.Value,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            heap: heap.Address);

        emBuilder.SetAllCodeHeaps(node.Address);

        var target = CreateTarget(emBuilder);
        var em = target.Contracts.ExecutionManager;

        List<ICodeHeapInfo> heapInfos = em.GetCodeHeapInfos(JitManagerKind.EE).ToList();
        Assert.Single(heapInfos);
        Assert.IsType<LoaderCodeHeapInfo>(heapInfos[0]);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapList_LinkedList_TwoNodes(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockLoaderCodeHeap loaderHeap = emBuilder.AddLoaderCodeHeap();

        TargetPointer baseAddr    = new(0x0003_0000);
        TargetPointer currentAddr = new(0x0003_8000);
        MockHostCodeHeap hostHeap = emBuilder.AddHostCodeHeap(baseAddr.Value, currentAddr.Value);

        TargetPointer codeRangeStart1 = new(0x1000_0000);
        TargetPointer codeRangeStart2 = new(0x2000_0000);
        uint codeRangeSize = 0x1000;

        var nib1 = emBuilder.CreateNibbleMap(codeRangeStart1.Value, codeRangeSize);
        var nib2 = emBuilder.CreateNibbleMap(codeRangeStart2.Value, codeRangeSize);

        // Build list: node2 -> null, node1 -> node2
        MockCodeHeapListNode node2 = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart2.Value,
            endAddress: codeRangeStart2.Value + codeRangeSize,
            mapBase: codeRangeStart2.Value,
            headerMap: nib2.NibbleMapFragment.Address,
            heap: hostHeap.Address);

        MockCodeHeapListNode node1 = emBuilder.AddCodeHeapListNode(
            next: node2.Address,
            startAddress: codeRangeStart1.Value,
            endAddress: codeRangeStart1.Value + codeRangeSize,
            mapBase: codeRangeStart1.Value,
            headerMap: nib1.NibbleMapFragment.Address,
            heap: loaderHeap.Address);

        emBuilder.SetAllCodeHeaps(node1.Address);

        var target = CreateTarget(emBuilder);
        var em = target.Contracts.ExecutionManager;

        List<ICodeHeapInfo> heapInfos = em.GetCodeHeapInfos(JitManagerKind.EE).ToList();
        Assert.Equal(2, heapInfos.Count);

        // First heap (from node1) is a LoaderCodeHeap
        LoaderCodeHeapInfo loaderInfo = Assert.IsType<LoaderCodeHeapInfo>(heapInfos[0]);
        Assert.Equal(loaderHeap.Address, loaderInfo.HeapAddress.Value);
        Target.TypeInfo loaderCodeHeapType = TargetTestHelpers.CreateTypeInfo(emBuilder.LoaderCodeHeapLayout);
        ulong loaderHeapFieldOffset = (ulong)loaderCodeHeapType.Fields[nameof(Data.LoaderCodeHeap.LoaderHeap)].Offset;
        Assert.Equal(new TargetPointer(loaderHeap.Address + loaderHeapFieldOffset), loaderInfo.LoaderHeapAddress);

        // Second heap (from node2) is a HostCodeHeap
        HostCodeHeapInfo hostInfo = Assert.IsType<HostCodeHeapInfo>(heapInfos[1]);
        Assert.Equal(hostHeap.Address, hostInfo.HeapAddress.Value);
        Assert.Equal(baseAddr, hostInfo.BaseAddress);
        Assert.Equal(currentAddr, hostInfo.CurrentAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetJitManagerInfo_Interpreter(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        const ulong HeapListAddress = 0x0012_3400;
        emBuilder.SetInterpreterCodeHeaps(HeapListAddress);

        IExecutionManager executionManager = CreateTarget(emBuilder).Contracts.ExecutionManager;
        JitManagerInfo info = Assert.IsType<JitManagerInfo>(
            executionManager.GetJitManagerInfo(JitManagerKind.Interpreter));

        Assert.Equal(new TargetPointer(emBuilder.InterpreterJitManagerAddress), info.ManagerAddress);
        Assert.Equal(2u, info.CodeType);
        Assert.Equal(new TargetPointer(HeapListAddress), info.HeapListAddress);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetJitManagerInfo_NoInterpreter(string version, MockTarget.Architecture arch)
    {
        IExecutionManager executionManager = CreateExecutionManagerContract(version, arch);

        Assert.Null(executionManager.GetJitManagerInfo(JitManagerKind.Interpreter));
        Assert.Empty(executionManager.GetCodeHeapInfos(JitManagerKind.Interpreter));
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeHeapInfos_SelectsJitManager(string version, MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockLoaderCodeHeap eeHeap = emBuilder.AddLoaderCodeHeap();
        MockHostCodeHeap interpreterHeap = emBuilder.AddHostCodeHeap(0x0005_0000, 0x0005_8000);

        MockCodeHeapListNode eeNode = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: 0x1000_0000,
            endAddress: 0x1000_1000,
            mapBase: 0,
            headerMap: 0,
            heap: eeHeap.Address);
        MockCodeHeapListNode interpreterNode = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: 0x2000_0000,
            endAddress: 0x2000_1000,
            mapBase: 0,
            headerMap: 0,
            heap: interpreterHeap.Address);
        emBuilder.SetAllCodeHeaps(eeNode.Address);
        emBuilder.SetInterpreterCodeHeaps(interpreterNode.Address);

        IExecutionManager executionManager = CreateTarget(emBuilder).Contracts.ExecutionManager;

        LoaderCodeHeapInfo eeHeapInfo = Assert.IsType<LoaderCodeHeapInfo>(
            executionManager.GetCodeHeapInfos(JitManagerKind.EE).Single());
        HostCodeHeapInfo interpreterHeapInfo = Assert.IsType<HostCodeHeapInfo>(
            executionManager.GetCodeHeapInfos(JitManagerKind.Interpreter).Single());

        Assert.Equal(eeHeap.Address, eeHeapInfo.HeapAddress.Value);
        Assert.Equal(interpreterHeap.Address, interpreterHeapInfo.HeapAddress.Value);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_NoRangeSection(string version, MockTarget.Architecture arch)
    {
        IExecutionManager em = CreateExecutionManagerContract(version, arch);

        Assert.Equal(CodeKind.Unknown, em.GetCodeKind(new TargetCodePointer(0x00aa_9000)));
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_GlobalStub(string version, MockTarget.Architecture arch)
    {
        (string Name, ulong Address, CodeKind Kind)[] stubs =
        [
            (Constants.Globals.ThePreStub, 0x00aa_1000, CodeKind.ThePreStub),
        ];
        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        Target target = CreateTarget(
            emBuilder,
            stubs.Select(stub => (stub.Name, emBuilder.AddPointerGlobal(stub.Address, stub.Name))).ToArray());

        foreach ((_, ulong address, CodeKind kind) in stubs)
        {
            Assert.Equal(kind, target.Contracts.ExecutionManager.GetCodeKind(new TargetCodePointer(address)));
        }
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_RangeListStubs(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0x4000u;
        const ulong jitManagerAddress = 0x000b_ff00;
        const int stubCodeBlockKindPrecode = 3; // STUB_CODE_BLOCK_STUBPRECODE

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockRangeSection rangeSection = emBuilder.AddRangeListRangeSection(jittedCode, jitManagerAddress, stubCodeBlockKindPrecode);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        CodeKind kind = em.GetCodeKind(new TargetCodePointer(codeRangeStart + 0x100));
        Assert.Equal(CodeKind.StubPrecode, kind);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_CodeHeapStubs(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint stubSize = 0x20;
        const ulong jitManagerAddress = 0x000b_ff00;
        const int stubCodeBlockKindJumpStub = 1; // STUB_CODE_BLOCK_JUMPSTUB
        const int stubCodeBlockKindWrapperStub = 10; // STUB_CODE_BLOCK_WRAPPER_STUB
        const int stubCodeBlockKindShuffleThunk = 11; // STUB_CODE_BLOCK_SHUFFLE_THUNK
        (int StubCodeBlockKind, CodeKind CodeKind, ulong CodeAddress)[] stubs =
        [
            (stubCodeBlockKindJumpStub, CodeKind.JumpStub, 0),
            (stubCodeBlockKindWrapperStub, CodeKind.WrapperStub, 0),
            (stubCodeBlockKindShuffleThunk, CodeKind.ShuffleThunk, 0),
        ];

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                for (int i = 0; i < stubs.Length; i++)
                {
                    MockJittedMethod stub = emBuilder.AddStubCodeBlock(jittedCode, stubSize, stubs[i].StubCodeBlockKind);
                    stubs[i].CodeAddress = stub.CodeAddress;
                    nibBuilder.AllocateCodeChunk(new TargetCodePointer(stub.CodeAddress), stubSize);
                }

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        foreach ((_, CodeKind expected, ulong codeAddress) in stubs)
        {
            CodeKind kind = em.GetCodeKind(new TargetCodePointer(codeAddress));
            Assert.Equal(expected, kind);
        }
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_ManagedCode(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x450;
        const ulong jitManagerAddress = 0x000b_ff00;
        const ulong expectedMethodDescAddress = 0x0101_aaa0;
        ulong methodStart = 0;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                methodStart = emBuilder.AddJittedMethod(jittedCode, methodSize, expectedMethodDescAddress).CodeAddress;

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        CodeKind kind = em.GetCodeKind(new TargetCodePointer(methodStart));
        Assert.Equal(CodeKind.Jitted, kind);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_R2R_MethodCallThunk(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const ulong jitManagerAddress = 0x000b_ff00;
        const uint thunkRva = 0x2000;
        const uint thunkSize = 0x100;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([], []);
                emBuilder.SetDelayLoadMethodCallThunks(r2rInfo, thunkRva, thunkSize);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(r2rInfo.EntryPointToMethodDescMapAddress, []);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        CodeKind kind = em.GetCodeKind(new TargetCodePointer(codeRangeStart + thunkRva + 0x10));
        Assert.Equal(CodeKind.MethodCallThunk, kind);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetStubKind_R2R_OutsideThunkRange(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const ulong jitManagerAddress = 0x000b_ff00;
        const uint thunkRva = 0x2000;
        const uint thunkSize = 0x100;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
                MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([], []);
                emBuilder.SetDelayLoadMethodCallThunks(r2rInfo, thunkRva, thunkSize);
                MockHashMapBuilder hashMapBuilder = new(emBuilder.Builder);
                hashMapBuilder.PopulatePtrMap(r2rInfo.EntryPointToMethodDescMapAddress, []);

                MockLoaderModule r2rModule = emBuilder.AddReadyToRunModule(r2rInfo.Address);
                MockRangeSection rangeSection = emBuilder.AddReadyToRunRangeSection(jittedCode, jitManagerAddress, r2rModule.Address);
                _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);
            });

        CodeKind kind = em.GetCodeKind(new TargetCodePointer(codeRangeStart + thunkRva + thunkSize + 0x10));
        Assert.Equal(CodeKind.ReadyToRun, kind);
    }

    public static IEnumerable<object[]> StdArchAllVersions()
    {
        foreach (object[] arr in new MockTarget.StdArch())
        {
            MockTarget.Architecture arch = (MockTarget.Architecture)arr[0];
            yield return new object[] { "c1", arch };
        }
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetMethodDesc_InterpreterOneMethod(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x200;

        const ulong jitManagerAddress = 0x000b_ff00;
        const ulong expectedMethodDescAddress = 0x0101_bbb0;

        ulong methodStart = 0;

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var interpCodeRange = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);

                methodStart = emBuilder.AddInterpretedMethod(interpCodeRange, methodSize, expectedMethodDescAddress).CodeAddress;

                NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
                nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);

                MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
                MockRangeSection rangeSection = emBuilder.AddInterpreterRangeSection(interpCodeRange, jitManagerAddress, codeHeapListNode.Address);
                _ = emBuilder.AddRangeSectionFragment(interpCodeRange, rangeSection.Address);
            });

        var eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart));
        Assert.NotNull(eeInfo);
        TargetPointer actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
        Assert.Equal(CodeKind.Interpreter, em.GetCodeKind(new TargetCodePointer(methodStart)));

        eeInfo = em.GetCodeBlockHandle(new TargetCodePointer(methodStart + methodSize / 2));
        Assert.NotNull(eeInfo);
        actualMethodDesc = em.GetMethodDesc(eeInfo.Value);
        Assert.Equal(new TargetPointer(expectedMethodDescAddress), actualMethodDesc);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetCodeBlockHandle_InterpreterPrecode_ReturnsNull(string version, MockTarget.Architecture arch)
    {
        const ulong precodeRangeStart = 0x0b0b_0000u;
        const uint precodeRangeSize = 0x1000u;
        const ulong jitManagerAddress = 0x000b_ff00;
        const int stubCodeBlockKindPrecode = 4; // STUB_CODE_BLOCK_STUBPRECODE

        IExecutionManager em = CreateExecutionManagerContract(
            version,
            arch,
            emBuilder =>
            {
                var precodeRange = emBuilder.AllocateJittedCodeRange(precodeRangeStart, precodeRangeSize);
                MockRangeSection precodeRangeSection = emBuilder.AddRangeListRangeSection(precodeRange, jitManagerAddress, stubCodeBlockKindPrecode);
                _ = emBuilder.AddRangeSectionFragment(precodeRange, precodeRangeSection.Address);
            });

        // GetCodeBlockHandle should return null for a precode address.
        // Callers are responsible for resolving interpreter precodes via
        // GetDiagnosticCodeStartFromEntryPoint before calling GetCodeBlockHandle.
        TargetCodePointer precodeAddress = new(precodeRangeStart + 0x100);
        var eeInfo = em.GetCodeBlockHandle(precodeAddress);
        Assert.Null(eeInfo);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetDynamicFunctionTableEntries_MultipleMethods(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x100;
        const ulong personalityRoutine = 0x00cc_0000u;

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);

        // Three methods with varying unwind info counts, allocated in ascending address order.
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m0 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_0000, [0x10]);
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m1 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_1000, [0x20, 0x40]);
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m2 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_2000, [0x80]);

        foreach (MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m in new[] { m0, m1, m2 })
            nibBuilder.AllocateCodeChunk(new TargetCodePointer(m.CodeAddress), methodSize);

        ulong endAddress = m2.CodeAddress + methodSize;
        ulong moduleBase = arch.Is64Bit ? personalityRoutine : codeRangeStart;

        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart,
            endAddress: endAddress,
            mapBase: codeRangeStart,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            clrPersonalityRoutine: personalityRoutine);
        emBuilder.SetAllCodeHeaps(node.Address);

        // Context carries flags in its low bits; the contract must strip them to find the JIT manager.
        MockDynamicFunctionTable table = emBuilder.AddDynamicFunctionTable(moduleBase, emBuilder.EEJitManagerAddress | 2);

        Target target = CreateTarget(emBuilder);
        IExecutionManager em = target.Contracts.ExecutionManager;

        uint rfSize = (uint)emBuilder.RuntimeFunctionLayout.Size;
        IReadOnlyList<TargetPointer> entries = em.GetDynamicFunctionTableEntries(new TargetPointer(table.Address));

        // Entries are ordered by descending method start address, ascending within each method.
        List<TargetPointer> expected = [];
        foreach (MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m in new[] { m2, m1, m0 })
        {
            for (uint i = 0; i < m.NumUnwindInfos; i++)
                expected.Add(new TargetPointer(m.UnwindInfosAddress + i * rfSize));
        }

        Assert.Equal(expected, entries);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetDynamicFunctionTableEntries_SkipsStubCodeBlocks(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x100;
        const ulong personalityRoutine = 0x00cc_0000u;
        const int stubCodeBlockKind = 4; // STUB_CODE_BLOCK_STUBPRECODE (<= StubCodeBlockLast)

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);

        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m0 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_0000, [0x10]);
        MockJittedMethod stub = emBuilder.AddStubCodeBlock(jittedCode, methodSize, stubCodeBlockKind);
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m1 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_1000, [0x20]);

        nibBuilder.AllocateCodeChunk(new TargetCodePointer(m0.CodeAddress), methodSize);
        nibBuilder.AllocateCodeChunk(new TargetCodePointer(stub.CodeAddress), methodSize);
        nibBuilder.AllocateCodeChunk(new TargetCodePointer(m1.CodeAddress), methodSize);

        ulong endAddress = m1.CodeAddress + methodSize;
        ulong moduleBase = arch.Is64Bit ? personalityRoutine : codeRangeStart;

        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart,
            endAddress: endAddress,
            mapBase: codeRangeStart,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            clrPersonalityRoutine: personalityRoutine);
        emBuilder.SetAllCodeHeaps(node.Address);

        MockDynamicFunctionTable table = emBuilder.AddDynamicFunctionTable(moduleBase, emBuilder.EEJitManagerAddress);

        Target target = CreateTarget(emBuilder);
        IExecutionManager em = target.Contracts.ExecutionManager;

        uint rfSize = (uint)emBuilder.RuntimeFunctionLayout.Size;
        IReadOnlyList<TargetPointer> entries = em.GetDynamicFunctionTableEntries(new TargetPointer(table.Address));

        // The stub in the middle contributes no entries; only the two real methods do.
        List<TargetPointer> expected =
        [
            new TargetPointer(m1.UnwindInfosAddress),
            new TargetPointer(m0.UnwindInfosAddress),
        ];
        Assert.Equal(expected, entries);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetDynamicFunctionTableEntries_NoMatchingHeap_ReturnsEmpty(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x100;
        const ulong personalityRoutine = 0x00cc_0000u;

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m0 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_0000, [0x10]);
        nibBuilder.AllocateCodeChunk(new TargetCodePointer(m0.CodeAddress), methodSize);

        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart,
            endAddress: m0.CodeAddress + methodSize,
            mapBase: codeRangeStart,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            clrPersonalityRoutine: personalityRoutine);
        emBuilder.SetAllCodeHeaps(node.Address);

        // MinimumAddress matches no code heap's module base.
        MockDynamicFunctionTable table = emBuilder.AddDynamicFunctionTable(0xdead_0000, emBuilder.EEJitManagerAddress);

        Target target = CreateTarget(emBuilder);
        IExecutionManager em = target.Contracts.ExecutionManager;

        IReadOnlyList<TargetPointer> entries = em.GetDynamicFunctionTableEntries(new TargetPointer(table.Address));
        Assert.Empty(entries);
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void GetDynamicFunctionTableEntries_NullPersonalityRoutine_FallsBackToMapBase(string version, MockTarget.Architecture arch)
    {
        // When the personality routine is null (e.g. an interpreter code heap on 64-bit, or any
        // 32-bit heap where the field is absent), the module base falls back to the map base -
        // matching HeapList::GetModuleBase and the value used to register the function table.
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x100;

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);

        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
        MockExecutionManagerBuilder.JittedMethodWithUnwindInfo m0 = emBuilder.AddJittedMethodWithUnwindInfo(jittedCode, methodSize, 0x0101_0000, [0x10]);
        nibBuilder.AllocateCodeChunk(new TargetCodePointer(m0.CodeAddress), methodSize);

        // Explicit zero personality routine; module base must resolve to MapBase (codeRangeStart).
        MockCodeHeapListNode node = emBuilder.AddCodeHeapListNode(
            next: 0,
            startAddress: codeRangeStart,
            endAddress: m0.CodeAddress + methodSize,
            mapBase: codeRangeStart,
            headerMap: nibBuilder.NibbleMapFragment.Address,
            clrPersonalityRoutine: 0);
        emBuilder.SetAllCodeHeaps(node.Address);

        MockDynamicFunctionTable table = emBuilder.AddDynamicFunctionTable(codeRangeStart, emBuilder.EEJitManagerAddress);

        Target target = CreateTarget(emBuilder);
        IExecutionManager em = target.Contracts.ExecutionManager;

        IReadOnlyList<TargetPointer> entries = em.GetDynamicFunctionTableEntries(new TargetPointer(table.Address));
        Assert.Equal([new TargetPointer(m0.UnwindInfosAddress)], entries);
    }

    [Theory]
    [InlineData(RuntimeInfoOperatingSystem.Unix, RuntimeInfoArchitecture.X64)]
    [InlineData(RuntimeInfoOperatingSystem.Windows, RuntimeInfoArchitecture.X86)]
    public void GetDynamicFunctionTableEntries_UnsupportedPlatform_ReturnsEmpty(
        RuntimeInfoOperatingSystem operatingSystem,
        RuntimeInfoArchitecture architecture)
    {
        MockTarget.Architecture targetArchitecture = new() { IsLittleEndian = true, Is64Bit = true };
        MockExecutionManagerBuilder emBuilder = new("c1", targetArchitecture, MockExecutionManagerBuilder.DefaultAllocationRange);
        Target target = CreateTarget(emBuilder, operatingSystem, architecture);

        IReadOnlyList<TargetPointer> entries =
            target.Contracts.ExecutionManager.GetDynamicFunctionTableEntries(new TargetPointer(0xdead_beef));

        Assert.Empty(entries);
    }

    private const int PortableEntryPointPrefersInterpreterEntryPoint = 0x4;
    private const ulong PortableVirtualIPRangeStart = 0x8001_0001;
    private const uint PortableRootBeginAddress = 0x100;
    private const uint PortableMinFunctionTableIndex = 5;
    // Local index 1 is the controlling function; local index 2 is its funclet.
    private const uint PortableRootFunctionTableIndex = PortableMinFunctionTableIndex + 1;
    private const uint PortableFuncletFunctionTableIndex = PortableMinFunctionTableIndex + 2;
    private const ulong PortableMethodDescAddress = 0x0101_aaa0;
    private const ulong PortableInterpreterCode = 0x0061_0000;
    private const ulong PortableCodeRangeStart = 0x0a0a_0000;

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void NonVirtualEntry2MethodDesc_PortableEntryPoint_ReturnsOwningMethodDesc(MockTarget.Architecture arch)
    {
        MockExecutionManagerBuilder emBuilder = new("c1", arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        TargetTestHelpers helpers = emBuilder.Builder.TargetTestHelpers;
        TargetTestHelpers.LayoutResult layout = helpers.LayoutFields([
            new(nameof(Data.PortableEntryPoint.ActualCode), DataType.pointer),
            new(nameof(Data.PortableEntryPoint.MethodDesc), DataType.pointer),
            new(nameof(Data.PortableEntryPoint.Flags), DataType.int32),
        ]);
        TargetPointer expectedMethodDesc = new(PortableMethodDescAddress);
        MockMemorySpace.BumpAllocator allocator = emBuilder.Builder.CreateAllocator(0x0060_0000, 0x0061_0000);
        MockMemorySpace.HeapFragment entryPoint = allocator.Allocate(layout.Stride, "PortableEntryPoint");
        helpers.WritePointer(entryPoint.Data.AsSpan(layout.Fields[nameof(Data.PortableEntryPoint.MethodDesc)].Offset, helpers.PointerSize), expectedMethodDesc);

        Target target = CreateTarget(emBuilder, configureTarget: targetBuilder => targetBuilder
            .AddTypes(new Dictionary<DataType, Target.TypeInfo>
            {
                [DataType.PortableEntryPoint] = new() { Fields = layout.Fields, Size = layout.Stride },
            })
            .AddGlobals((Constants.Globals.FeaturePortableEntrypoints, 1))
            .AddContract<IFeatureFlags>(version: "c1"));

        Assert.Equal(expectedMethodDesc, target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(new TargetCodePointer(entryPoint.Address)));
    }

    // The non-portable paths of NonVirtualEntry2MethodDesc, mirroring native NonVirtualEntry2MethodDesc
    // (src/coreclr/vm/method.cpp): jitted code resolves through the jit manager, a precode range list
    // resolves through the precode, and an address in no range section resolves to null.

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void NonVirtualEntry2MethodDesc_JittedCode_ReturnsMethodDesc(string version, MockTarget.Architecture arch)
    {
        const ulong codeRangeStart = 0x0a0a_0000u;
        const uint codeRangeSize = 0xc000u;
        const uint methodSize = 0x450;
        const ulong jitManagerAddress = 0x000b_ff00;
        const ulong expectedMethodDescAddress = 0x0101_aaa0;

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockExecutionManagerBuilder.JittedCodeRange jittedCode = emBuilder.AllocateJittedCodeRange(codeRangeStart, codeRangeSize);
        ulong methodStart = emBuilder.AddJittedMethod(jittedCode, methodSize, expectedMethodDescAddress).CodeAddress;
        NibbleMapTestBuilderBase nibBuilder = emBuilder.CreateNibbleMap(codeRangeStart, codeRangeSize);
        nibBuilder.AllocateCodeChunk(new TargetCodePointer(methodStart), methodSize);
        MockCodeHeapListNode codeHeapListNode = emBuilder.AddCodeHeapListNode(0, codeRangeStart, codeRangeStart + codeRangeSize, codeRangeStart, nibBuilder.NibbleMapFragment.Address);
        MockRangeSection rangeSection = emBuilder.AddRangeSection(jittedCode, jitManagerAddress, codeHeapListNode.Address);
        _ = emBuilder.AddRangeSectionFragment(jittedCode, rangeSection.Address);

        // Strict: resolving jitted code must not consult the precode decoder.
        Mock<IPrecodeStubs> precodeStubs = new(MockBehavior.Strict);
        Target target = CreateTarget(emBuilder, configureTarget: targetBuilder => targetBuilder
            .AddContract<IFeatureFlags>(version: "c1")
            .AddMockContract(precodeStubs));

        Assert.Equal(
            new TargetPointer(expectedMethodDescAddress),
            target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(new TargetCodePointer(methodStart)));
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void NonVirtualEntry2MethodDesc_PrecodeRangeList_ReturnsPrecodeMethodDesc(string version, MockTarget.Architecture arch)
    {
        TargetCodePointer precode = new(PrecodeRangeStart + 0x100);
        TargetPointer expectedMethodDesc = new(0x0101_aaa0);
        Mock<IPrecodeStubs> precodeStubs = new(MockBehavior.Strict);
        precodeStubs.Setup(p => p.GetMethodDescFromStubAddress(precode)).Returns(expectedMethodDesc);

        Target target = CreatePrecodeRangeListTarget(version, arch, precodeStubs);

        Assert.Equal(expectedMethodDesc, target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(precode));
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void NonVirtualEntry2MethodDesc_RangeListAddressThatIsNotAPrecode_ReturnsNull(string version, MockTarget.Architecture arch)
    {
        TargetCodePointer notAPrecode = new(PrecodeRangeStart + 0x100);
        Mock<IPrecodeStubs> precodeStubs = new(MockBehavior.Strict);
        precodeStubs.Setup(p => p.GetMethodDescFromStubAddress(notAPrecode)).Throws(new InvalidOperationException("Invalid precode type"));

        Target target = CreatePrecodeRangeListTarget(version, arch, precodeStubs);

        Assert.Equal(TargetPointer.Null, target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(notAPrecode));
    }

    [Theory]
    [MemberData(nameof(StdArchAllVersions))]
    public void NonVirtualEntry2MethodDesc_AddressInNoRangeSection_ReturnsNullWithoutDecoding(string version, MockTarget.Architecture arch)
    {
        // Strict with no setups: native returns NULL here without reading the address as a precode.
        Mock<IPrecodeStubs> precodeStubs = new(MockBehavior.Strict);

        Target target = CreatePrecodeRangeListTarget(version, arch, precodeStubs);

        Assert.Equal(TargetPointer.Null, target.Contracts.ExecutionManager.NonVirtualEntry2MethodDesc(new TargetCodePointer(PrecodeRangeStart + PrecodeRangeSize + 0x100)));
    }

    private const ulong PrecodeRangeStart = 0x0b0b_0000u;
    private const uint PrecodeRangeSize = 0x1000u;

    private static Target CreatePrecodeRangeListTarget(string version, MockTarget.Architecture arch, Mock<IPrecodeStubs> precodeStubs)
    {
        const ulong jitManagerAddress = 0x000b_ff00;
        const int stubCodeBlockKindFixupPrecode = 4; // STUB_CODE_BLOCK_FIXUPPRECODE

        MockExecutionManagerBuilder emBuilder = new(version, arch, MockExecutionManagerBuilder.DefaultAllocationRange);
        MockExecutionManagerBuilder.JittedCodeRange precodeRange = emBuilder.AllocateJittedCodeRange(PrecodeRangeStart, PrecodeRangeSize);
        MockRangeSection rangeSection = emBuilder.AddRangeListRangeSection(precodeRange, jitManagerAddress, stubCodeBlockKindFixupPrecode);
        _ = emBuilder.AddRangeSectionFragment(precodeRange, rangeSection.Address);

        return CreateTarget(emBuilder, configureTarget: targetBuilder => targetBuilder
            .AddContract<IFeatureFlags>(version: "c1")
            .AddMockContract(precodeStubs));
    }

    private sealed class PortableEntryPointFixture
    {
        public required Target Target { get; init; }
        public required TargetCodePointer EntryPoint { get; init; }
        public required TargetCodePointer EntryPointInCodeRange { get; init; }
        public required Mock<IPrecodeStubs> PrecodeStubs { get; init; }
    }

    // Builds a Wasm target with a ReadyToRun virtual-IP range, a FunctionTableIndexRangeSection for the
    // same module, and a PortableEntryPoint for a MethodDesc. The same PortableEntryPoint bytes are also
    // placed inside a registered code range, where they must not be interpreted as a portable entry point.
    private static PortableEntryPointFixture CreatePortableEntryPointFixture(
        ulong interpreterCode,
        ulong actualCode,
        int flags = 0,
        bool isTemporaryEntryPoint = true,
        bool portableEntrypointsEnabled = true,
        bool cyclicFunctionTableIndexRangeList = false)
    {
        MockTarget.Architecture wasmArch = new() { IsLittleEndian = true, Is64Bit = false };
        MockExecutionManagerBuilder emBuilder = new("c1", wasmArch, MockExecutionManagerBuilder.DefaultAllocationRange, isWasm: true);
        TargetTestHelpers helpers = emBuilder.Builder.TargetTestHelpers;
        MockMemorySpace.BumpAllocator allocator = emBuilder.Builder.CreateAllocator(0x0060_0000, 0x0061_0000);

        MockExecutionManagerBuilder.JittedCodeRange virtualIPRange = emBuilder.AllocateJittedCodeRange(PortableVirtualIPRangeStart, 0x400);
        MockReadyToRunInfo r2rInfo = emBuilder.AddReadyToRunInfo([0x80, PortableRootBeginAddress, 0x8000_0000 | 0x120], []);
        r2rInfo.MinVirtualIP = PortableVirtualIPRangeStart;
        r2rInfo.LoadedImageBase = 0x0090_0000;
        new MockHashMapBuilder(emBuilder.Builder).PopulatePtrMap(
            r2rInfo.EntryPointToMethodDescMapAddress,
            [(PortableVirtualIPRangeStart + PortableRootBeginAddress, PortableMethodDescAddress)]);
        MockLoaderModule module = emBuilder.AddReadyToRunModule(r2rInfo.Address);
        _ = emBuilder.AddVirtualIPRangeSection(virtualIPRange, jitManagerAddress: 0x000b_ff00, module.Address);

        MockExecutionManagerBuilder.JittedCodeRange codeRange = emBuilder.AllocateJittedCodeRange(PortableCodeRangeStart, 0x1000);
        MockRangeSection codeRangeSection = emBuilder.AddRangeSection(codeRange, jitManagerAddress: 0x000b_ff00, codeHeapListNodeAddress: 0);
        _ = emBuilder.AddRangeSectionFragment(codeRange, codeRangeSection.Address);

        TargetTestHelpers.LayoutResult sectionLayout = helpers.LayoutFields([
            new(nameof(Data.FunctionTableIndexRangeSection.MinFunctionTableIndex), DataType.uint32),
            new(nameof(Data.FunctionTableIndexRangeSection.NumRuntimeFunctions), DataType.uint32),
            new(nameof(Data.FunctionTableIndexRangeSection.R2RModule), DataType.pointer),
            new(nameof(Data.FunctionTableIndexRangeSection.Next), DataType.pointer),
        ]);
        TargetTestHelpers.LayoutResult portableEntryPointLayout = helpers.LayoutFields([
            new(nameof(Data.PortableEntryPoint.ActualCode), DataType.pointer),
            new(nameof(Data.PortableEntryPoint.MethodDesc), DataType.pointer),
            new(nameof(Data.PortableEntryPoint.Flags), DataType.int32),
        ]);
        TargetTestHelpers.LayoutResult methodDescLayout = helpers.LayoutFields([
            new(nameof(Data.MethodDesc.CodeData), DataType.pointer),
            new(nameof(Data.MethodDesc.InterpreterCode), DataType.pointer),
        ]);
        // TemporaryEntryPoint is a CodePointer-typed field, so it is declared without a pointer type name.
        Target.TypeInfo codeDataType = new()
        {
            Fields = new Dictionary<string, Target.FieldInfo> { [nameof(Data.MethodDescCodeData.TemporaryEntryPoint)] = new() { Offset = 0 } },
            Size = (uint)helpers.PointerSize,
        };

        MockMemorySpace.HeapFragment section = allocator.Allocate(sectionLayout.Stride, "FunctionTableIndexRangeSection");
        helpers.Write(section.Data.AsSpan(sectionLayout.Fields[nameof(Data.FunctionTableIndexRangeSection.MinFunctionTableIndex)].Offset, sizeof(uint)), PortableMinFunctionTableIndex);
        helpers.Write(section.Data.AsSpan(sectionLayout.Fields[nameof(Data.FunctionTableIndexRangeSection.NumRuntimeFunctions)].Offset, sizeof(uint)), r2rInfo.NumRuntimeFunctions);
        helpers.WritePointer(section.Data.AsSpan(sectionLayout.Fields[nameof(Data.FunctionTableIndexRangeSection.R2RModule)].Offset, helpers.PointerSize), module.Address);
        helpers.WritePointer(
            section.Data.AsSpan(sectionLayout.Fields[nameof(Data.FunctionTableIndexRangeSection.Next)].Offset, helpers.PointerSize),
            cyclicFunctionTableIndexRangeList ? section.Address : 0);
        MockMemorySpace.HeapFragment listSlot = allocator.Allocate((ulong)helpers.PointerSize, "FunctionTableIndexRangeListSlot");
        helpers.WritePointer(listSlot.Data.AsSpan(), section.Address);

        emBuilder.Builder.AddHeapFragment(new MockMemorySpace.HeapFragment
        {
            Address = PortableMethodDescAddress,
            Data = new byte[methodDescLayout.Stride],
            Name = "MethodDesc",
        });
        Span<byte> methodDesc = emBuilder.Builder.BorrowAddressRange(PortableMethodDescAddress, (int)methodDescLayout.Stride);
        MockMemorySpace.HeapFragment codeData = allocator.Allocate(codeDataType.Size!.Value, "MethodDescCodeData");
        helpers.WritePointer(methodDesc.Slice(methodDescLayout.Fields[nameof(Data.MethodDesc.CodeData)].Offset, helpers.PointerSize), codeData.Address);
        helpers.WritePointer(methodDesc.Slice(methodDescLayout.Fields[nameof(Data.MethodDesc.InterpreterCode)].Offset, helpers.PointerSize), interpreterCode);

        void WritePortableEntryPoint(Span<byte> pep)
        {
            helpers.WritePointer(pep.Slice(portableEntryPointLayout.Fields[nameof(Data.PortableEntryPoint.ActualCode)].Offset, helpers.PointerSize), actualCode);
            helpers.WritePointer(pep.Slice(portableEntryPointLayout.Fields[nameof(Data.PortableEntryPoint.MethodDesc)].Offset, helpers.PointerSize), PortableMethodDescAddress);
            helpers.Write(pep.Slice(portableEntryPointLayout.Fields[nameof(Data.PortableEntryPoint.Flags)].Offset, sizeof(int)), flags);
        }

        MockMemorySpace.HeapFragment portableEntryPoint = allocator.Allocate(portableEntryPointLayout.Stride, "PortableEntryPoint");
        WritePortableEntryPoint(portableEntryPoint.Data);
        MockMemorySpace.HeapFragment portableEntryPointInCodeRange = codeRange.Allocator.Allocate(portableEntryPointLayout.Stride, "PortableEntryPoint-shaped code");
        WritePortableEntryPoint(portableEntryPointInCodeRange.Data);

        ulong temporaryEntryPoint = isTemporaryEntryPoint ? portableEntryPoint.Address : portableEntryPoint.Address + 0x100;
        helpers.WritePointer(codeData.Data.AsSpan(), temporaryEntryPoint);

        Mock<IPrecodeStubs> precodeStubs = new(MockBehavior.Strict);
        Target target = CreateTarget(
            emBuilder,
            RuntimeInfoOperatingSystem.Windows,
            RuntimeInfoArchitecture.Wasm,
            targetBuilder => targetBuilder
                .AddTypes(new Dictionary<DataType, Target.TypeInfo>
                {
                    [DataType.FunctionTableIndexRangeSection] = new() { Fields = sectionLayout.Fields, Size = sectionLayout.Stride },
                    [DataType.PortableEntryPoint] = new() { Fields = portableEntryPointLayout.Fields, Size = portableEntryPointLayout.Stride },
                    [DataType.MethodDesc] = new() { Fields = methodDescLayout.Fields, Size = methodDescLayout.Stride },
                    [DataType.MethodDescCodeData] = codeDataType,
                })
                .AddGlobals(
                    (Constants.Globals.FunctionTableIndexRangeList, listSlot.Address),
                    (Constants.Globals.FeaturePortableEntrypoints, portableEntrypointsEnabled ? 1ul : 0ul))
                .AddContract<IFeatureFlags>(version: "c1")
                .AddMockContract(precodeStubs));

        return new PortableEntryPointFixture
        {
            Target = target,
            EntryPoint = new TargetCodePointer(portableEntryPoint.Address),
            EntryPointInCodeRange = new TargetCodePointer(portableEntryPointInCodeRange.Address),
            PrecodeStubs = precodeStubs,
        };
    }

    public static IEnumerable<object[]> PortableEntryPointDiagnosticCodeStartCases()
    {
        const ulong Unchanged = 0;
        ulong virtualIP = PortableVirtualIPRangeStart + PortableRootBeginAddress;

        // interpreterCode, actualCode, flags, isTemporaryEntryPoint, expected
        yield return [PortableInterpreterCode, 0ul, PortableEntryPointPrefersInterpreterEntryPoint, true, PortableInterpreterCode];
        yield return [PortableInterpreterCode, (ulong)PortableRootFunctionTableIndex, 0, true, PortableInterpreterCode];
        // Like native, the interpreter mapping does not require the address to be the temporary entry point.
        yield return [PortableInterpreterCode, 0ul, 0, false, PortableInterpreterCode];
        yield return [0ul, (ulong)PortableRootFunctionTableIndex, 0, true, virtualIP];
        yield return [1ul /* INTERPRETER_CODE_POISON */, (ulong)PortableRootFunctionTableIndex, 0, true, virtualIP];
        yield return [0ul, (ulong)PortableFuncletFunctionTableIndex, 0, true, virtualIP];
        yield return [0ul, (ulong)PortableRootFunctionTableIndex, PortableEntryPointPrefersInterpreterEntryPoint, true, Unchanged];
        yield return [0ul, (ulong)PortableRootFunctionTableIndex, 0, false, Unchanged];
        yield return [0ul, (ulong)PortableMinFunctionTableIndex + 100, 0, true, Unchanged];
        yield return [0ul, 0ul, 0, true, Unchanged];
    }

    [Theory]
    [MemberData(nameof(PortableEntryPointDiagnosticCodeStartCases))]
    public void GetDiagnosticCodeStartFromEntryPoint_PortableEntryPoint(
        ulong interpreterCode,
        ulong actualCode,
        int flags,
        bool isTemporaryEntryPoint,
        ulong expected)
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(interpreterCode, actualCode, flags, isTemporaryEntryPoint);
        IExecutionManager em = fixture.Target.Contracts.ExecutionManager;

        TargetCodePointer actual = em.GetDiagnosticCodeStartFromEntryPoint(fixture.EntryPoint);

        Assert.Equal(expected == 0 ? fixture.EntryPoint : new TargetCodePointer(expected), actual);
    }

    [Fact]
    public void GetDiagnosticCodeStartFromEntryPoint_WasmR2RPortableEntryPoint_ResolvesToCodeBlock()
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(interpreterCode: 0, actualCode: PortableRootFunctionTableIndex);
        IExecutionManager em = fixture.Target.Contracts.ExecutionManager;

        Assert.Null(em.GetCodeBlockHandle(fixture.EntryPoint));
        TargetCodePointer codeStart = em.GetDiagnosticCodeStartFromEntryPoint(fixture.EntryPoint);
        CodeBlockHandle? handle = em.GetCodeBlockHandle(codeStart);

        Assert.NotNull(handle);
        Assert.Equal(new TargetPointer(PortableMethodDescAddress), em.GetMethodDesc(handle.Value));
        Assert.Equal(new TargetPointer(codeStart.Value), em.GetStartAddress(handle.Value));
    }

    [Fact]
    public void GetDiagnosticCodeStartFromEntryPoint_AddressInCodeRange_ReturnsOriginalAddress()
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(PortableInterpreterCode, PortableRootFunctionTableIndex);
        IExecutionManager em = fixture.Target.Contracts.ExecutionManager;

        // The readable, PortableEntryPoint-shaped bytes in a registered code range are code, not an entry point.
        Assert.Equal(fixture.EntryPointInCodeRange, em.GetDiagnosticCodeStartFromEntryPoint(fixture.EntryPointInCodeRange));

        TargetCodePointer virtualIP = new(PortableVirtualIPRangeStart + PortableRootBeginAddress);
        Assert.Equal(virtualIP, em.GetDiagnosticCodeStartFromEntryPoint(virtualIP));
    }

    [Fact]
    public void GetDiagnosticCodeStartFromEntryPoint_UnreadableAddress_ReturnsOriginalAddress()
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(PortableInterpreterCode, PortableRootFunctionTableIndex);
        TargetCodePointer unreadable = new(0x0070_0000);

        Assert.Equal(unreadable, fixture.Target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(unreadable));
    }

    [Fact]
    public void GetDiagnosticCodeStartFromEntryPoint_WithoutPortableEntryPoints_UsesPrecodeStubs()
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(
            PortableInterpreterCode, PortableRootFunctionTableIndex, portableEntrypointsEnabled: false);
        TargetCodePointer precode = new(0x0a0b_0000);
        TargetCodePointer byteCode = new(0x0a0c_0000);
        fixture.PrecodeStubs.Setup(p => p.GetInterpreterCodeFromInterpreterPrecodeIfPresent(precode)).Returns(byteCode);
        IExecutionManager em = fixture.Target.Contracts.ExecutionManager;

        Assert.Equal(byteCode, em.GetDiagnosticCodeStartFromEntryPoint(precode));
        Assert.Equal(TargetCodePointer.Null, em.GetDiagnosticCodeStartFromEntryPoint(TargetCodePointer.Null));
    }

    [Fact]
    public void WasmFunctionTableIndexLookup_CyclicRangeList_ReturnsFalse()
    {
        PortableEntryPointFixture fixture = CreatePortableEntryPointFixture(
            interpreterCode: 0, actualCode: PortableMinFunctionTableIndex + 100, cyclicFunctionTableIndexRangeList: true);
        ExecutionManagerHelpers.WasmFunctionTableIndexLookup lookup = new(fixture.Target);

        Assert.True(lookup.TryGetVirtualIPBase(PortableRootFunctionTableIndex, out _));
        Assert.False(lookup.TryGetVirtualIPBase(PortableMinFunctionTableIndex + 100, out _));
        Assert.Equal(fixture.EntryPoint, fixture.Target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(fixture.EntryPoint));
    }
}
