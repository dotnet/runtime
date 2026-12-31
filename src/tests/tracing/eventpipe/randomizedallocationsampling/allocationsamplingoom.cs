// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Tracing.Tests.Common;
using Xunit;

namespace Tracing.Tests;

public class AllocationSamplingOutOfMemoryValidation
{
    // Larger than the GCHeapHardLimit set by the project, so these allocations always fail
    private const int HugeArrayLength = 0x40000000;
    private const int FailedAllocationCount = 4;
    private const int SmallArrayCount = 1000000;

    private static int s_outOfMemoryCount;
    private static byte[] s_array;

    [SkipOnCoreClr("Tracing tests routinely time out with JIT stress and GC stress.", RuntimeTestModes.AnyGCStress)]
    [Fact]
    public static int TestEntryPoint()
    {
        // check that failed allocations don't generate AllocationSampled events
        // and that allocations still work after the failures
        return IpcTraceTest.RunAndValidateEventCounts(
            new Dictionary<string, ExpectedEventCount>() { { "Microsoft-Windows-DotNETRuntime", -1 } },
            AllocateWithFailures,
            // AllocationSamplingKeyword (0x80000000000): 0b1000_0000_0000_0000_0000_0000_0000_0000_0000_0000_0000
            new List<EventPipeProvider>() { new EventPipeProvider("Microsoft-Windows-DotNETRuntime", EventLevel.Informational, 0x80000000000) },
            1024, ValidateNoEventsForFailedAllocations, enableRundownProvider: false);
    }

    private static void AllocateWithFailures()
    {
        AllocateSmallArrays();

        for (int i = 0; i < FailedAllocationCount; i++)
        {
            try
            {
                s_array = new byte[HugeArrayLength];
            }
            catch (OutOfMemoryException)
            {
                s_outOfMemoryCount++;
            }
        }

        Logger.logger.Log($"{s_outOfMemoryCount} allocations failed with OutOfMemoryException");

        AllocateSmallArrays();
    }

    private static void AllocateSmallArrays()
    {
        for (int i = 0; i < SmallArrayCount; i++)
        {
            s_array = new byte[100];
        }
    }

    private static Func<int> ValidateNoEventsForFailedAllocations(EventPipeEventSource source)
    {
        int allocationSampledEvents = 0;
        int failedAllocationEvents = 0;
        source.Dynamic.All += (eventData) =>
        {
            if (eventData.ProviderName == "Microsoft-Windows-DotNETRuntime" &&
                eventData.ID == (TraceEventID)303)  // AllocationSampled is not defined in TraceEvent yet
            {
                allocationSampledEvents++;

                // The payload ends with the Address (pointer), ObjectSize (UInt64) and SampledByteOffset (UInt64) fields
                ReadOnlySpan<byte> data = eventData.EventData();
                int addressOffset = data.Length - 8 - 8 - source.PointerSize;
                ulong address = (source.PointerSize == 4) ?
                    BitConverter.ToUInt32(data.Slice(addressOffset, 4)) :
                    BitConverter.ToUInt64(data.Slice(addressOffset, 8));
                long objectSize = BitConverter.ToInt64(data.Slice(addressOffset + source.PointerSize, 8));

                if (address == 0 || objectSize >= HugeArrayLength)
                {
                    failedAllocationEvents++;
                    Logger.logger.Log($"AllocationSampled event for a failed allocation: Address = 0x{address:x}, ObjectSize = {objectSize}");
                }
            }
        };

        return () =>
        {
            Logger.logger.Log("AllocationSampled failed allocations validation");
            Logger.logger.Log("Nb OutOfMemoryException: " + s_outOfMemoryCount);
            Logger.logger.Log("Nb events: " + allocationSampledEvents);
            Logger.logger.Log("Nb events for failed allocations: " + failedAllocationEvents);
            return (s_outOfMemoryCount == FailedAllocationCount) && (allocationSampledEvents != 0) && (failedAllocationEvents == 0) ? 100 : -1;
        };
    }
}
