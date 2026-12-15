// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.DumpTests;

/// <summary>
/// Dump-based integration tests for DacDbiImpl thread methods.
/// Uses the BasicThreads debuggee (heap dump), which spawns 5 named threads then crashes.
/// </summary>
public class DacDbiThreadDumpTests : DumpTestBase
{
    protected override string DebuggeeName => "BasicThreads";
    protected override string DumpType => "full";

    private DacDbiImpl CreateDacDbi() => new DacDbiImpl(Target, legacyObj: null, new());

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void EnumerateThreads_CountMatchesContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        int dbiCount = 0;
        delegate* unmanaged<ulong, nint, void> callback = &CountThreadCallback;
        int hr = dbi.EnumerateThreads((nint)callback, (nint)(&dbiCount));
        Assert.Equal(System.HResults.S_OK, hr);

        int expectedCount = 0;
        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            ThreadData data = threadContract.GetThreadData(current);
            bool isStopped = (data.State & Contracts.ThreadState.Stopped) != 0;
            bool isUnstarted = (data.State & Contracts.ThreadState.Unstarted) != 0;
            if (!isStopped && !isUnstarted)
            {
                expectedCount++;
            }

            current = data.NextThread;
        }

        Assert.Equal(expectedCount, dbiCount);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void IsThreadMarkedDead_CrossValidateWithContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            Interop.BOOL isDead = default;
            int hr = dbi.IsThreadMarkedDead(current, new(ref isDead));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            bool contractSaysDead = (data.State & Contracts.ThreadState.Stopped) != 0;
            Assert.Equal(contractSaysDead, isDead == Interop.BOOL.TRUE);

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void IsThreadSuspendedOrHijacked_CrossValidateWithContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            Interop.BOOL isSuspendedOrHijacked = default;
            int hr = dbi.IsThreadSuspendedOrHijacked(current, new(ref isSuspendedOrHijacked));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            bool contractSaysSuspendedOrHijacked = (data.State & (Contracts.ThreadState.DebugSyncSuspended | Contracts.ThreadState.Hijacked)) != 0;
            Assert.Equal(contractSaysSuspendedOrHijacked, isSuspendedOrHijacked == Interop.BOOL.TRUE);

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void TryGetVolatileOSThreadID_MatchesContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            uint osId = default;
            int hr = dbi.TryGetVolatileOSThreadID(current, new(ref osId));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            // DacDbi normalizes SWITCHED_OUT_FIBER_OSID (0xbaadf00d) to 0
            const uint SWITCHED_OUT_FIBER_OSID = 0xbaadf00d;
            uint expectedOsId = (uint)data.OSId.Value;
            if (expectedOsId == SWITCHED_OUT_FIBER_OSID)
                expectedOsId = 0;
            Assert.Equal(expectedOsId, osId);

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetThreadObject_MatchesContractAndThreadStateRules(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            ThreadData data = threadContract.GetThreadData(current);

            ulong threadObject = default;
            int hr = dbi.GetThreadObject(current, new(ref threadObject));

            bool shouldReturnBadThreadState = (data.State & (Contracts.ThreadState.Stopped | Contracts.ThreadState.Unstarted | Contracts.ThreadState.Detached)) != 0;
            if (shouldReturnBadThreadState)
            {
                Assert.Equal(CorDbgHResults.CORDBG_E_BAD_THREAD_STATE, hr);
            }
            else
            {
                Assert.Equal(System.HResults.S_OK, hr);
                Assert.Equal(data.ExposedObjectHandle.Value, threadObject);
            }

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void HasUnhandledException_MatchesContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            Interop.BOOL hasUnhandled = default;
            int hr = dbi.HasUnhandledException(current, new(ref hasUnhandled));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            Assert.Equal(data.HasUnhandledException, hasUnhandled == Interop.BOOL.TRUE);

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetCurrentCustomDebuggerNotification_MatchesContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            ulong notificationHandle = default;
            int hr = dbi.GetCurrentCustomDebuggerNotification(current, new(ref notificationHandle));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            Assert.Equal(data.CurrentCustomDebuggerNotificationHandle.Value, notificationHandle);

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetUniqueThreadID_MatchesContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        HashSet<uint> seenIds = new();

        while (current != TargetPointer.Null)
        {
            uint uniqueId = default;
            int hr = dbi.GetUniqueThreadID(current, new(ref uniqueId));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);
            Assert.Equal((uint)data.OSId.Value, uniqueId);
            Assert.True(seenIds.Add(uniqueId), $"Duplicate thread ID: {uniqueId}");

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetCurrentException_AtLeastOneThreadHasException(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        Assert.NotEqual(TargetPointer.Null, current);

        bool foundException = false;
        while (current != TargetPointer.Null)
        {
            ulong exception = default;
            int hr = dbi.GetCurrentException(current, new(ref exception));
            Assert.Equal(System.HResults.S_OK, hr);
            if (exception != 0ul)
                foundException = true;

            ThreadData data = threadContract.GetThreadData(current);
            current = data.NextThread;
        }

        Assert.True(foundException, "Expected at least one thread to have a current exception in the FailFast dump.");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetPartialUserState_CrossValidateWithContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            CorDebugUserState userState = default;
            int hr = dbi.GetPartialUserState(current, new(ref userState));
            Assert.Equal(System.HResults.S_OK, hr);

            ThreadData data = threadContract.GetThreadData(current);

            Assert.Equal((data.State & ThreadState.Background) != 0, userState.HasFlag(CorDebugUserState.USER_BACKGROUND));
            Assert.Equal((data.State & ThreadState.Unstarted) != 0, userState.HasFlag(CorDebugUserState.USER_UNSTARTED));
            Assert.Equal((data.State & ThreadState.Stopped) != 0, userState.HasFlag(CorDebugUserState.USER_STOPPED));
            Assert.Equal((data.State & ThreadState.WaitSleepJoin) != 0, userState.HasFlag(CorDebugUserState.USER_WAIT_SLEEP_JOIN));
            Assert.Equal((data.State & ThreadState.ThreadPoolWorker) != 0, userState.HasFlag(CorDebugUserState.USER_THREADPOOL));

            current = data.NextThread;
        }
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetUserState_CrossValidateWithContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        IThread threadContract = Target.Contracts.Thread;
        IStackWalk stackWalkContract = Target.Contracts.StackWalk;
        IExecutionManager emanContract = Target.Contracts.ExecutionManager;
        ThreadStoreData storeData = threadContract.GetThreadStoreData();

        TargetPointer current = storeData.FirstThread;
        while (current != TargetPointer.Null)
        {
            int userState = default;
            int hr = dbi.GetUserState(current, new(ref userState));
            Assert.Equal(System.HResults.S_OK, hr);

            CorDebugUserState partialState = default;
            int partialHr = dbi.GetPartialUserState(current, new(ref partialState));
            Assert.Equal(System.HResults.S_OK, partialHr);

            // The full user state is the partial user state plus the GC-safe-point bit.
            CorDebugUserState fullState = (CorDebugUserState)userState;
            Assert.Equal(partialState, fullState & ~CorDebugUserState.USER_UNSAFE_POINT);

            ThreadData data = threadContract.GetThreadData(current);
            IPlatformAgnosticContext context = IPlatformAgnosticContext.GetContextForPlatform(Target);
            byte[] contextBytes = stackWalkContract.GetContext(data, ThreadContextSource.Debugger, context.FullContextFlags);
            context.FillFromBuffer(contextBytes);
            bool atGCSafePlace = emanContract.IsGcSafe(context.InstructionPointer);
            Assert.Equal(!atGCSafePlace, fullState.HasFlag(CorDebugUserState.USER_UNSAFE_POINT));

            current = data.NextThread;
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe void CountThreadCallback(ulong addr, nint userData)
    {
        (*(int*)userData)++;
    }
}
