// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// A GC in an exception filter, while a catch or finally handler of the same method has thrown the exception.
// The handler and the filter have the same parent then.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class CollectInFilter
{
    [Fact]
    public static void ParentIsHandler()
    {
        for (int i = 0; i < 20; i++)
        {
            CatchInCatch(i);
            FinallyInCatch(i);
            FinallyInFinally(i);
        }
    }

    [Fact]
    public static void CalledFromFilter()
    {
        for (int i = 0; i < 20; i++)
        {
            FilterCalls(CatchInTry, i);
            FilterCalls(FinallyInTry, i);
            FilterCalls(CatchInCatch, i);
            FilterCalls(FinallyInCatch, i);
            FilterCalls(FinallyInFinally, i);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CatchInCatch(int value)
    {
        try
        {
            Throw();
        }
        catch
        {
            object o = Allocate(value);
            try
            {
                try
                {
                    Throw();
                }
                catch
                {
                    Check(o, value);
                    Throw();
                }
            }
            catch when (Collect())
            {
                Check(o, value);
            }
            Check(o, value);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FinallyInCatch(int value)
    {
        try
        {
            Throw();
        }
        catch
        {
            object o = Allocate(value);
            try
            {
                try
                {
                    Throw();
                }
                finally
                {
                    Check(o, value);
                    Throw();
                }
            }
            catch when (Collect())
            {
                Check(o, value);
            }
            Check(o, value);
        }
    }

    // No exception is thrown before the outer finally here
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FinallyInFinally(int value)
    {
        object o = Allocate(value);
        try
        {
            Check(o, value);
        }
        finally
        {
            try
            {
                try
                {
                    Check(o, value);
                }
                finally
                {
                    Throw();
                }
            }
            catch when (Collect())
            {
                Check(o, value);
            }
            Check(o, value);
        }
        Check(o, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CatchInTry(int value)
    {
        object o = Allocate(value);
        try
        {
            try
            {
                Throw();
            }
            catch
            {
                Throw();
            }
        }
        catch when (Collect())
        {
            Check(o, value);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FinallyInTry(int value)
    {
        object o = Allocate(value);
        try
        {
            try
            {
                Throw();
            }
            finally
            {
                Throw();
            }
        }
        catch when (Collect())
        {
            Check(o, value);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FilterCalls(Action<int> action, int value)
    {
        object o = Allocate(value + 1);
        try
        {
            Throw();
        }
        catch when (Call(action, value))
        {
            Check(o, value + 1);
        }
        Check(o, value + 1);
    }

    private static bool Call(Action<int> action, int value)
    {
        action(value);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new Exception();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object Allocate(int value)
    {
        // Garbage in front of the object, so that the GC moves the object
        for (int i = 0; i < 100; i++)
            GC.KeepAlive(new int[10]);
        return new int[] { value, value + 1 };
    }

    private static bool Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        Allocate(-1);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Check(object o, int value)
    {
        int[] array = (int[])o;
        Assert.Equal(2, array.Length);
        Assert.Equal(value, array[0]);
        Assert.Equal(value + 1, array[1]);
    }
}
