// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;

public partial class MemoryThreadTest
{
    // No larger than the block pthread_create allocates for a thread's stack, TLS and pthread_t, so every free block below 2GB that could hold the next thread is used up first.
    private const int BlockSize = 64 * 1024;
    private const long MaxBallastBytes = 3L * 1024 * 1024 * 1024;
    private const ulong TwoGigabytes = 0x8000_0000;

    // On threaded browser-wasm, this returns pthread_self().
    [LibraryImport("libSystem.Native", EntryPoint = "SystemNative_GetUInt64OSThreadId")]
    private static partial ulong GetNativeThreadId();

    [JSExport]
    internal static async Task StartThreadAboveTwoGigabytesAsync()
    {
        List<nint> ballast = new();
        try
        {
            ulong address = AllocateUntilAboveTwoGigabytes(ballast);
            TestOutput.WriteLine($"Native allocation at 0x{address:X} after {ballast.Count} blocks of {BlockSize} bytes.");
            if (address < TwoGigabytes)
            {
                throw new Exception($"Allocations stayed below the 2GB boundary (0x{address:X}), the test is not exercising >2GB pointers.");
            }

            var started = new TaskCompletionSource<ulong>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => started.SetResult(GetNativeThreadId()));
            // the browser-wasm reference assemblies mark Thread.Start unsupported, but the multithreaded runtime supports it
#pragma warning disable CA1416
            thread.Start();
#pragma warning restore CA1416

            Task completed = await Task.WhenAny(started.Task, Task.Delay(TimeSpan.FromSeconds(30)));
            if (completed != started.Task)
            {
                throw new Exception("The thread started above the 2GB boundary did not run within 30 seconds.");
            }

            ulong threadId = await started.Task;
            if (threadId < TwoGigabytes)
            {
                throw new Exception($"The new thread's pthread_t (0x{threadId:X}) is below the 2GB boundary.");
            }

            TestOutput.WriteLine($"Thread with pthread_t 0x{threadId:X} ran.");
            TestOutput.WriteLine("Great success, MemoryThreadTest finished without errors.");
        }
        finally
        {
            foreach (nint block in ballast)
            {
                unsafe
                {
                    NativeMemory.Free((void*)block);
                }
            }
        }
    }

    private static unsafe ulong AllocateUntilAboveTwoGigabytes(List<nint> ballast)
    {
        ulong address = 0;
        while ((long)ballast.Count * BlockSize < MaxBallastBytes)
        {
            void* block = NativeMemory.Alloc(BlockSize);
            ballast.Add((nint)block);
            address = (ulong)(nuint)block;
            if (address >= TwoGigabytes)
            {
                break;
            }
        }

        return address;
    }
}
