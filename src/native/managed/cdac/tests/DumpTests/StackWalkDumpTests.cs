// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Xunit;
using static Microsoft.Diagnostics.DataContractReader.TestInfrastructure.TestHelpers;

namespace Microsoft.Diagnostics.DataContractReader.DumpTests;

/// <summary>
/// Dump-based integration tests for the StackWalk contract and related stack frame APIs.
/// Tests cover multiple debuggees: StackWalk, PInvokeStub, and VarargPInvoke.
/// </summary>
public class StackWalkDumpTests : DumpTestBase
{
    protected override string DebuggeeName => "StackWalk";

    // ========== StackWalk debuggee ==========

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_CanWalkCrashingThread(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);
        List<IStackDataFrameHandle> frameList = frames.ToList();

        Assert.True(frameList.Count > 0, "Expected at least one stack frame on the crashing thread");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_HasMultipleFrames(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);
        List<IStackDataFrameHandle> frameList = frames.ToList();

        // The debuggee has Main → MethodA → MethodB → MethodC → FailFast,
        // but the stack walk may include runtime helper frames and native transitions.
        // We just assert there are multiple frames visible.
        Assert.True(frameList.Count >= 5,
            $"Expected multiple stack frames from the crashing thread, got {frameList.Count}");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_ManagedFramesHaveValidMethodDescs(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        foreach (IStackDataFrameHandle frame in frames)
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            uint token = rts.GetMethodToken(mdHandle);
            Assert.Equal(0x06000000u, token & 0xFF000000u);
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_FramesHaveRawContext(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);
        IStackDataFrameHandle? firstFrame = frames.FirstOrDefault();
        Assert.NotNull(firstFrame);

        ReadOnlySpan<byte> context = stackWalk.GetRawContext(firstFrame);
        Assert.True(context.Length > 0, "Expected non-empty raw context for stack frame");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_FrameAccessorsMatchContext(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        IStackDataFrameHandle frame = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread)
            .First(frame => stackWalk.GetMethodDescPtr(frame) != TargetPointer.Null);
        IPlatformAgnosticContext context = IPlatformAgnosticContext.GetContextForPlatform(Target);
        context.FillFromBuffer(stackWalk.GetRawContext(frame).ToArray());

        Assert.Equal(context.StackPointer, stackWalk.GetStackPointer(frame));
        Assert.Equal(context.FramePointer, stackWalk.GetContextFramePointer(frame));
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void StackWalk_ContainsExpectedFrames(TestConfiguration config)
    {
        InitializeDumpTest(config);

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        DumpTestStackWalker.Walk(Target, crashingThread)
            .ExpectFrame("MethodC")
            .ExpectAdjacentFrame("MethodB")
            .ExpectAdjacentFrame("MethodA")
            .ExpectAdjacentFrame("Main")
            .Verify();
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void MethodInstance_EnumExtents_ReturnsSingleRangeContainingInstructionPointer(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;
        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        foreach (IStackDataFrameHandle frame in DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread))
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle methodDesc = rts.GetMethodDescHandle(methodDescPtr);
            if (DumpTestHelpers.GetMethodName(Target, methodDesc) is not "MethodC")
                continue;

            IXCLRDataMethodInstance methodInstance = new ClrDataMethodInstance(
                Target, methodDesc, TargetPointer.Null, legacyImpl: null, new());
            ulong handle = 0;
            int hr = methodInstance.StartEnumExtents(new(ref handle));

            try
            {
                AssertHResult(HResults.S_OK, hr);
                Assert.NotEqual(0ul, handle);

                ClrDataAddressRange extent = default;
                hr = methodInstance.EnumExtent(new(ref handle), new(ref extent));
                AssertHResult(HResults.S_OK, hr);
                Assert.True(extent.endAddress.Value > extent.startAddress.Value);

                ClrDataAddress instructionPointer = stackWalk.GetInstructionPointer(frame).ToClrDataAddress(Target);
                Assert.InRange(instructionPointer.Value, extent.startAddress.Value, extent.endAddress.Value - 1);

                hr = methodInstance.EnumExtent(new(ref handle), new(ref extent));
                AssertHResult(HResults.S_FALSE, hr);
            }
            finally
            {
                if (handle != 0)
                {
                    hr = methodInstance.EndEnumExtents(handle);
                    AssertHResult(HResults.S_OK, hr);
                }
            }

            return;
        }

        Assert.Fail("MethodC not found on the crashing thread's stack");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void MethodInstance_GetDefinition_ReturnsMatchingDefinition(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IXCLRDataMethodInstance methodInstance = GetMethodInstanceFromStack("MethodC");

        DacComNullableByRef<IXCLRDataMethodDefinition> definitionOut = new(isNullRef: false);
        int hr = methodInstance.GetDefinition(definitionOut);
        AssertHResult(HResults.S_OK, hr);

        IXCLRDataMethodDefinition methodDefinition = Assert.IsAssignableFrom<IXCLRDataMethodDefinition>(definitionOut.Interface);
        DacComNullableByRef<IXCLRDataModule> nullModule = new(isNullRef: true);
        uint instanceToken = 0;
        hr = methodInstance.GetTokenAndScope(new(ref instanceToken), nullModule);
        AssertHResult(HResults.S_OK, hr);

        uint definitionToken = 0;
        hr = methodDefinition.GetTokenAndScope(new(ref definitionToken), nullModule);
        AssertHResult(HResults.S_OK, hr);
        Assert.Equal(instanceToken, definitionToken);

        uint nameLength = 0;
        hr = methodDefinition.GetName(0, 0, new(ref nameLength), default);
        AssertHResult(HResults.S_OK, hr);

        char[] name = new char[nameLength];
        hr = methodDefinition.GetName(0, nameLength, new(ref nameLength), name);
        AssertHResult(HResults.S_OK, hr);
        Assert.Contains("MethodC", new string(name, 0, (int)nameLength - 1));
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void MethodInstance_GetAddressRangesByILOffset_ReturnsMatchingMapEntries(TestConfiguration config)
    {
        InitializeDumpTest(config);
        IXCLRDataMethodInstance methodInstance = GetMethodInstanceFromStack("MethodC");

        uint mapNeeded = 0;
        int hr = methodInstance.GetILAddressMap(0, new(ref mapNeeded), default);
        AssertHResult(HResults.S_OK, hr);
        Assert.NotEqual(0u, mapNeeded);

        ClrDataILAddressMap[] maps = new ClrDataILAddressMap[mapNeeded];
        hr = methodInstance.GetILAddressMap(mapNeeded, new(ref mapNeeded), maps);
        AssertHResult(HResults.S_OK, hr);

        ClrDataILAddressMap selectedMap = maps.First(map => unchecked((int)map.ilOffset) >= 0);
        ClrDataILAddressMap[] expectedMaps = maps.Where(map => map.ilOffset == selectedMap.ilOffset).ToArray();

        uint rangesNeeded = 0;
        hr = methodInstance.GetAddressRangesByILOffset(selectedMap.ilOffset, 0, new(ref rangesNeeded), default);
        AssertHResult(HResults.S_OK, hr);
        Assert.Equal((uint)expectedMaps.Length, rangesNeeded);

        ClrDataAddressRange[] ranges = new ClrDataAddressRange[rangesNeeded];
        hr = methodInstance.GetAddressRangesByILOffset(selectedMap.ilOffset, rangesNeeded, new(ref rangesNeeded), ranges);
        AssertHResult(HResults.S_OK, hr);
        Assert.Equal((uint)expectedMaps.Length, rangesNeeded);

        for (int i = 0; i < expectedMaps.Length; i++)
        {
            Assert.Equal(expectedMaps[i].startAddress, ranges[i].startAddress);
            Assert.Equal(expectedMaps[i].endAddress, ranges[i].endAddress);
        }

        rangesNeeded = uint.MaxValue;
        hr = methodInstance.GetAddressRangesByILOffset(int.MaxValue, 0, new(ref rangesNeeded), default);
        AssertHResult(HResults.COR_E_INVALIDCAST, hr);
        Assert.Equal(0u, rangesNeeded);
    }

    // ========== PInvokeStub debuggee ==========

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "PInvokeStub debuggee uses msvcrt.dll (Windows only)")]
    public void PInvokeStub_CanWalkCrashingThread(TestConfiguration config)
    {
        InitializeDumpTest(config, "PInvokeStub", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);
        List<IStackDataFrameHandle> frameList = frames.ToList();

        Assert.True(frameList.Count > 0, "Expected at least one stack frame on the crashing thread");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "PInvokeStub debuggee uses msvcrt.dll (Windows only)")]
    public void PInvokeStub_ContainsExpectedFrames(TestConfiguration config)
    {
        InitializeDumpTest(config, "PInvokeStub", "full");

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");

        DumpTestStackWalker.Walk(Target, crashingThread)
            .ExpectFrame("memcpy")
            .ExpectAdjacentFrame("CrashInILStubPInvoke")
            .ExpectAdjacentFrame("Main")
            .Verify();
    }

    // ========== VarargPInvoke debuggee ==========

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_CanWalkCrashingThread(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);
        List<IStackDataFrameHandle> frameList = frames.ToList();

        Assert.True(frameList.Count > 0, "Expected at least one stack frame on the crashing thread");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_ContainsExpectedFrames(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");

        DumpTestStackWalker.Walk(Target, crashingThread)
            .ExpectFrameWhere(
                f => f.MethodDescPtr != TargetPointer.Null && rts.IsILStub(rts.GetMethodDescHandle(f.MethodDescPtr)),
                "ILStub frame")
            .ExpectAdjacentFrame("CrashInVarargPInvoke")
            .ExpectAdjacentFrame("Main")
            .Verify();
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_HasILStubFrame(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        bool foundILStub = false;
        foreach (IStackDataFrameHandle frame in frames)
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            if (rts.IsILStub(mdHandle))
            {
                foundILStub = true;
                break;
            }
        }

        Assert.True(foundILStub, "Expected to find an ILStub MethodDesc on the crashing thread stack");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_GetMethodTableDataForILStubFrame(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;
        ISOSDacInterface sosDac = new SOSDacImpl(Target, legacyObj: null, new());

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        foreach (IStackDataFrameHandle frame in frames)
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            if (!rts.IsILStub(mdHandle))
                continue;

            TargetPointer mt = rts.GetMethodTable(mdHandle);
            DacpMethodTableData mtData = default;
            int hr = sosDac.GetMethodTableData(new ClrDataAddress(mt), new(ref mtData));
            AssertHResult(HResults.S_OK, hr);

            return;
        }

        Assert.Fail("Expected to find an ILStub MethodDesc on the crashing thread stack");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_GetILAddressMapForILStub_ReturnsFailure(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        foreach (IStackDataFrameHandle frame in frames)
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            if (!rts.IsILStub(mdHandle))
                continue;

            IXCLRDataMethodInstance methodInstance = new ClrDataMethodInstance(
                Target, mdHandle, TargetPointer.Null, legacyImpl: null, new());
            uint mapNeeded = 0;
            int hr = methodInstance.GetILAddressMap(0, new(ref mapNeeded), default);
            Assert.True(hr < 0, $"Expected failure HRESULT for ILStub GetILAddressMap, got 0x{hr:X8}");

            return;
        }

        Assert.Fail("Expected to find an ILStub MethodDesc on the crashing thread stack");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_GetCodeHeaderDataWithInvalidPrecodeAddress(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;
        ISOSDacInterface sosDac = new SOSDacImpl(Target, legacyObj: null, new());

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        foreach (IStackDataFrameHandle frame in frames)
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            TargetCodePointer entryPoint = rts.GetMethodEntryPointIfExists(mdHandle);
            if (entryPoint == TargetCodePointer.Null)
                continue;

            DacpCodeHeaderData codeHeaderData = default;
            int hr = sosDac.GetCodeHeaderData(new ClrDataAddress(entryPoint.Value), new(ref codeHeaderData));
            if (hr != 0)
                continue;

            DacpCodeHeaderData invalidCodeHeaderData = default;
            hr = sosDac.GetCodeHeaderData(new ClrDataAddress(entryPoint.Value + 1), new(ref invalidCodeHeaderData));
            Assert.True(hr < 0, $"Expected failure HRESULT for invalid precode address, got 0x{hr:X8}");

            return;
        }

        Assert.Fail("Expected to find a frame with a valid entry point");
    }

    /// <summary>
    /// Exercises <see cref="ISOSDacInterface.GetCodeHeaderData"/> for the IL stub MethodDesc
    /// that ships a vararg P/Invoke, passing the live instruction pointer of an executing
    /// IL stub frame. This is the path SOS <c>!clru</c> uses after <c>!IP2MD</c>: the IP is
    /// inside the JIT-emitted code body, so <c>GetCodeHeaderData</c> takes the full path
    /// through <c>IGCInfo.GetCodeLength</c> rather than the precode/stub fallback. Regression
    /// coverage for the x86 cDAC GetCodeHeaderData failure where the IGCInfo contract had no
    /// x86 implementation and threw NotImplementedException, breaking <c>!clru</c> on .NET 11.
    /// </summary>
    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    [SkipOnOS(IncludeOnly = "windows", Reason = "VarargPInvoke debuggee uses msvcrt.dll (Windows only)")]
    public void VarargPInvoke_GetCodeHeaderDataForILStub_ReturnsMethodSize(TestConfiguration config)
    {
        InitializeDumpTest(config, "VarargPInvoke", "full");
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;
        ISOSDacInterface sosDac = new SOSDacImpl(Target, legacyObj: null, new());

        ThreadData crashingThread = DumpTestHelpers.FindThreadWithMethod(Target, "Main");
        IEnumerable<IStackDataFrameHandle> frames = DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread);

        foreach (IStackDataFrameHandle frame in frames)
        {
            if (frame.State != StackWalkState.Frameless)
                continue;

            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle mdHandle = rts.GetMethodDescHandle(methodDescPtr);
            if (!rts.IsILStub(mdHandle))
                continue;

            TargetCodePointer ip = stackWalk.GetInstructionPointer(frame);
            Assert.NotEqual(TargetCodePointer.Null, ip);

            DacpCodeHeaderData codeHeaderData = default;
            int hr = sosDac.GetCodeHeaderData(new ClrDataAddress(ip.Value), new(ref codeHeaderData));
            AssertHResult(HResults.S_OK, hr);

            Assert.Equal(JitTypes.TYPE_JIT, codeHeaderData.JITType);
            Assert.Equal(methodDescPtr.ToClrDataAddress(Target), codeHeaderData.MethodDescPtr);
            Assert.True(codeHeaderData.MethodSize > 0,
                $"Expected non-zero MethodSize for IL stub (was {codeHeaderData.MethodSize}). " +
                "On x86 this asserts that the GCInfo contract returns a valid X86GCInfo decoder " +
                "rather than the default IGCInfo whose GetCodeLength throws NotImplementedException.");
            Assert.NotEqual(default, codeHeaderData.MethodStart);

            return;
        }

        Assert.Fail("Expected to find an IL stub Frameless frame on the crashing thread stack");
    }

    // ========== GetContext API tests ==========

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    [SkipOnVersion("net10.0", "InlinedCallFrame.Datum was added after net10.0")]
    public void GetContext_ReturnsNonEmptyContext(TestConfiguration config)
    {
        InitializeDumpTest(config);

        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);
        uint allFlags = Contracts.StackWalkHelpers.IPlatformAgnosticContext.GetContextForPlatform(Target).AllContextFlags;
        byte[] context = Target.Contracts.StackWalk.GetContext(crashingThread, ThreadContextSource.None, allFlags);

        Assert.NotNull(context);
        Assert.True(context.Length > 0, "Expected non-empty context");

        var ctx = Contracts.StackWalkHelpers.IPlatformAgnosticContext.GetContextForPlatform(Target);
        ctx.FillFromBuffer(context);
        Assert.NotEqual(TargetCodePointer.Null, ctx.InstructionPointer);
    }

    private IXCLRDataMethodInstance GetMethodInstanceFromStack(string methodName)
    {
        IStackWalk stackWalk = Target.Contracts.StackWalk;
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;
        ThreadData crashingThread = DumpTestHelpers.FindFailFastThread(Target);

        foreach (IStackDataFrameHandle frame in DumpTestStackWalker.LegacyVisibleFrames(stackWalk, crashingThread))
        {
            TargetPointer methodDescPtr = stackWalk.GetMethodDescPtr(frame);
            if (methodDescPtr == TargetPointer.Null)
                continue;

            MethodDescHandle methodDesc = rts.GetMethodDescHandle(methodDescPtr);
            if (DumpTestHelpers.GetMethodName(Target, methodDesc) == methodName)
                return new ClrDataMethodInstance(Target, methodDesc, TargetPointer.Null, legacyImpl: null, new());
        }

        Assert.Fail($"{methodName} not found on the crashing thread's stack");
        return null!;
    }
}
