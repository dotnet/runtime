// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

public class Runtime_139534
{
    private static int s_overwrites;
    private static int s_copies = 1;
    private static bool s_throws;
    private static int s_seen;
    private static bool s_nulls;

    [ActiveIssue("https://github.com/dotnet/runtime/issues/134949", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasi), nameof(TestLibrary.PlatformDetection.IsReadyToRunCompiled))]
    [Fact]
    public static void OverwrittenAllocation()
    {
        IEnumerable<int> source = new OverwritingSource();

        // While profiling, the enumerator is always a SmallEnumerator.
        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                Assert.Equal(2, SumOverwritten(source));
            }

            Thread.Sleep(10);
        }

        // GetEnumerator may overwrite the allocated enumerator, so uses of the
        // enumerator must not be specialized for SmallEnumerator.
        s_overwrites = 1;
        Assert.Equal(30, SumOverwritten(source));
    }

    [ActiveIssue("https://github.com/dotnet/runtime/issues/134949", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasi), nameof(TestLibrary.PlatformDetection.IsReadyToRunCompiled))]
    [Fact]
    public static void EarlierValue()
    {
        IEnumerable<int> source = new CopyingSource();

        // While profiling, the enumerator is always a SmallEnumerator.
        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                Assert.Equal(2, SumEarlier(source));
            }

            Thread.Sleep(10);
        }

        // GetEnumerator may return an enumerator created before the allocation,
        // so uses of the enumerator must not be specialized for SmallEnumerator.
        s_copies = 0;
        Assert.Equal(30, SumEarlier(source));
    }

    [ActiveIssue("https://github.com/dotnet/runtime/issues/134949", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasi), nameof(TestLibrary.PlatformDetection.IsReadyToRunCompiled))]
    [Fact]
    public static void UserTypeTest()
    {
        IEnumerable<int> source = new AllocatingSource();

        // While profiling, the enumerator is always allocated by AllocatingSource.
        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                Assert.Equal(102, SumTyped(source));
            }

            Thread.Sleep(10);
        }

        // An enumerator of the same type from elsewhere must still pass the
        // user-written type test.
        Assert.Equal(102, SumTyped(new IndirectSource()));
    }

    [ActiveIssue("https://github.com/dotnet/runtime/issues/134949", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasi), nameof(TestLibrary.PlatformDetection.IsReadyToRunCompiled))]
    [Fact]
    public static void ExceptionBeforeCopy()
    {
        IEnumerable<int> source = new AllocatingSource();

        // While profiling, the copy always happens.
        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                Assert.Equal(2, SumThrowing(source));
                Assert.Equal(1, s_seen);
            }

            Thread.Sleep(10);
        }

        // An exception may skip the copy, so the finally must still see the
        // earlier value.
        s_throws = true;
        Assert.Throws<InvalidOperationException>(() => SumThrowing(source));
        Assert.Equal(10, s_seen);
    }

    [ActiveIssue("https://github.com/dotnet/runtime/issues/134949", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsWasi), nameof(TestLibrary.PlatformDetection.IsReadyToRunCompiled))]
    [Fact]
    public static void NullStoreBeforeUse()
    {
        IEnumerable<int> source = new AllocatingSource();

        // While profiling, the enumerator is never nulled out.
        for (int i = 0; i < 200; i++)
        {
            for (int j = 0; j < 1000; j++)
            {
                Assert.Equal(102, SumNulled(source));
            }

            Thread.Sleep(10);
        }

        // A use after a null store must see null.
        s_nulls = true;
        Assert.Equal(2, SumNulled(source));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNulled(IEnumerable<int> from)
    {
        int sum = 0;
        IEnumerator<int> enumerator = from.GetEnumerator();
        while (enumerator.MoveNext())
        {
            sum += enumerator.Current;
        }

        if (s_nulls)
        {
            enumerator = null;
        }

        if (enumerator != null)
        {
            sum += 100;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumThrowing(IEnumerable<int> from)
    {
        int sum = 0;
        IEnumerator<int> copy = Make();
        IEnumerator<int> enumerator = from.GetEnumerator();
        try
        {
            MayThrow();
            copy = enumerator;
        }
        finally
        {
            s_seen = (copy == enumerator) ? 1 : 10;
        }

        while (enumerator.MoveNext())
        {
            sum += enumerator.Current;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MayThrow()
    {
        if (s_throws)
        {
            throw new InvalidOperationException();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumTyped(IEnumerable<int> from)
    {
        int sum = 0;
        IEnumerator<int> enumerator = from.GetEnumerator();
        while (enumerator.MoveNext())
        {
            sum += enumerator.Current;
        }

        if (enumerator.GetType() == typeof(SmallEnumerator))
        {
            sum += 100;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumOverwritten(IEnumerable<int> from)
    {
        int sum = 0;
        IEnumerator<int> enumerator = from.GetEnumerator();
        while (enumerator.MoveNext())
        {
            sum += enumerator.Current;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumEarlier(IEnumerable<int> from)
    {
        int sum = 0;
        IEnumerator<int> enumerator = from.GetEnumerator();
        while (enumerator.MoveNext())
        {
            sum += enumerator.Current;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IEnumerator<int> Make() => new OtherEnumerator();

    private sealed class AllocatingSource : IEnumerable<int>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IEnumerator<int> GetEnumerator() => new SmallEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class IndirectSource : IEnumerable<int>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public IEnumerator<int> GetEnumerator() => new SmallEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class OverwritingSource : IEnumerable<int>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IEnumerator<int> GetEnumerator()
        {
            IEnumerator<int> enumerator = new SmallEnumerator();
            for (int i = 0; i < s_overwrites; i++)
            {
                enumerator = Make();
            }

            return enumerator;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CopyingSource : IEnumerable<int>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IEnumerator<int> GetEnumerator()
        {
            IEnumerator<int> result = Make();
            IEnumerator<int> small = new SmallEnumerator();
            for (int i = 0; i < s_copies; i++)
            {
                result = small;
            }

            return result;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class SmallEnumerator : IEnumerator<int>
    {
        private int _cursor;
        private int _count = 2;

        public int Current => 1;

        object IEnumerator.Current => Current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_cursor < _count)
            {
                _cursor++;
                return true;
            }

            return false;
        }

        public void Reset() => _cursor = 0;

        public void Dispose()
        {
        }
    }

    private sealed class OtherEnumerator : IEnumerator<int>
    {
        private int _index;
        private int _limit = 3;

        public int Current => 10;

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (_index < _limit)
            {
                _index++;
                return true;
            }

            return false;
        }

        public void Reset() => _index = 0;

        public void Dispose()
        {
        }
    }
}
