// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// The interpreter didn't report some temporaries of a filter to the GC.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_137662
{
    private static WeakReference s_object;
    private static bool s_isAlive;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object CreateObject()
    {
        object obj = new object();
        s_object = new WeakReference(obj);
        return obj;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Collect()
    {
        GC.Collect();
        return 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CheckObject(object obj, int x)
    {
        s_isAlive = s_object.IsAlive;
        GC.KeepAlive(obj);
        return true;
    }

    // The result of the conditional expression is live in several basic blocks of the filter.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CollectInFilter(bool flag)
    {
        try
        {
            throw new Exception();
        }
        catch (Exception) when (CheckObject(flag ? CreateObject() : null, Collect()))
        {
        }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        CollectInFilter(true);
        Assert.True(s_isAlive);
    }
}
