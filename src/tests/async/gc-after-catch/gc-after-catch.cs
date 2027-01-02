// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

// An async method that was resumed catches an exception, and then a garbage collection moves the object that receives its
// result. The interpreter still has to write the result to the right place.
public class GCAfterCatch
{
    private static readonly List<object> s_survivors = new List<object>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new InvalidOperationException();

    private static void MoveObjects()
    {
        for (int i = 0; i < 2000; i++)
        {
            byte[] array = new byte[40 + i % 90];
            if (i % 50 == 0)
            {
                s_survivors.Add(array);
            }
        }
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        // Overwrite the memory in which the objects were before
        for (int i = 0; i < 20000; i++)
        {
            Array.Fill(new long[4], -1);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> GetString(int value)
    {
        await Task.Yield();
        try
        {
            Throw();
        }
        catch (InvalidOperationException)
        {
            value++;
        }
        MoveObjects();
        return "a" + value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> GetInt(int value)
    {
        await Task.Yield();
        try
        {
            Throw();
        }
        catch (InvalidOperationException)
        {
            value++;
        }
        MoveObjects();
        return value * 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(string, long, object)> GetStruct(int value)
    {
        await Task.Yield();
        try
        {
            Throw();
        }
        catch (InvalidOperationException)
        {
            value++;
        }
        MoveObjects();
        return ("b" + value, value, "c" + value);
    }

    [Fact]
    [SkipOnCoreClr("Allocates too many objects for GC stress.", RuntimeTestModes.AnyGCStress)]
    public static async Task TestEntryPoint()
    {
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 50; j++)
            {
                _ = new byte[100];
            }
            Assert.Equal("a" + (i + 1), await GetString(i));
            Assert.Equal((i + 1) * 3, await GetInt(i));
            Assert.Equal(("b" + (i + 1), i + 1L, (object)("c" + (i + 1))), await GetStruct(i));
            s_survivors.Clear();
        }
    }
}
