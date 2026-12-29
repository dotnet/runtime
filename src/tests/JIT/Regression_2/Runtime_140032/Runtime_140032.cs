// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

// Each guarded call looks up a type in a dictionary that only the derived class has. With JitOptRepeat, the lookup
// must stay inside its guard after CSE and copy prop replace the load of its context.
//
// Every test has its own classes, because lookups from one test can hide a bad lookup in another.
public class Runtime_140032
{
    [Fact]
    public static void ClassLookup()
    {
        Assert.Equal(3, new ClassLookupBase<string>().Guarded(false, 3, 2));
        Assert.Equal(9, new ClassLookupDerived<string>().Guarded(true, 3, 2));
    }

    [Fact]
    public static void MethodLookup()
    {
        Assert.Equal(3, new MethodLookupBase<string>().Guarded(false, 3, 2));
        Assert.Equal(9, new MethodLookupDerived<string>().Guarded(true, 3, 2));
    }

    [Fact]
    public static void SharedContext()
    {
        Assert.Equal(3, new SharedContextBase<string>().Guarded(false, 3, 2));
        Assert.Equal(15, new SharedContextDerived<string>().Guarded(true, 3, 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Use(Type type) => type is null ? 0 : 1;

    private class ClassLookupBase<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Guarded(bool isDerived, int n, int m)
        {
            int sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += Use(typeof(List<T>));
                if (isDerived)
                {
                    for (int j = 0; j < m; j++)
                    {
                        sum += Unsafe.As<ClassLookupDerived<T>>(this).Lookup();
                    }
                }
            }

            return sum;
        }
    }

    private sealed class ClassLookupDerived<T> : ClassLookupBase<T>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Lookup() => Use(typeof(Dictionary<T, HashSet<T>>));
    }

    private class MethodLookupBase<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Guarded(bool isDerived, int n, int m)
        {
            int sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += Use(typeof(List<T>));
                if (isDerived)
                {
                    for (int j = 0; j < m; j++)
                    {
                        sum += Unsafe.As<MethodLookupDerived<T>>(this).Lookup();
                    }
                }
            }

            return sum;
        }
    }

    private sealed class MethodLookupDerived<T> : MethodLookupBase<T>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Lookup() => GenericMethod<Stack<T>>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int GenericMethod<U>() => Use(typeof(Dictionary<U, Queue<U>>));
    }

    private class SharedContextBase<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Guarded(bool isDerived, int n, int m)
        {
            int sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += Use(typeof(List<T>));
                if (isDerived)
                {
                    for (int j = 0; j < m; j++)
                    {
                        sum += Unsafe.As<SharedContextDerived<T>>(this).Lookup();
                    }
                }
            }

            return sum;
        }
    }

    private sealed class SharedContextDerived<T> : SharedContextBase<T>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Lookup() => TwoLookups();

        // Inlining this puts the context of both lookups in a temp.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int TwoLookups() => Use(typeof(Dictionary<T, Queue<T>>)) + Use(typeof(Dictionary<T, Stack<T>>));
    }
}
