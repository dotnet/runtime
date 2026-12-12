// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

public class Async2PushAwait
{
    private struct BigStruct
    {
        public long A, B, C, D;

        public BigStruct(long a, long b, long c, long d)
        {
            A = a;
            B = b;
            C = c;
            D = d;
        }
    }

    private sealed class RecordingSyncContext : SynchronizationContext
    {
        public int PostCount;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref PostCount);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SynchronizationContext? prev = Current;
                SetSynchronizationContext(this);
                try
                {
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(prev);
                }
            });
        }
    }

    private static int s_sideEffect;
    private static Task<int>? s_savedTask;

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public static async Task TernaryTask(bool condition, int expected)
    {
        Assert.Equal(expected, await TestTernary(condition));
        Assert.Equal(expected, await TestTernaryConfigFalse(condition));
        await TestTernaryVoid(condition);
    }

    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 20)]
    public static async Task TernaryValueTask(bool condition, int expected)
    {
        Assert.Equal(expected, await TestTernaryValueTask(condition));
        Assert.Equal(expected, await TestTernaryValueTaskNoConfig(condition));
        await TestTernaryValueTaskVoid(condition);
    }

    [Fact]
    public static async Task MixedPhi()
    {
        Task<int> cached = Task.FromResult(99);
        Assert.Equal(99, await TestMixedPhi(true, cached));
        Assert.Equal(1, await TestMixedPhi(false, cached));
        Assert.Equal(99, await TestMixedPhiConfigFalse(true, cached));
        Assert.Equal(1, await TestMixedPhiConfigFalse(false, cached));

        TaskCompletionSource<int> tcs = new TaskCompletionSource<int>();
        Task<int> pending = TestMixedPhiConfigFalse(true, tcs.Task);
        tcs.SetResult(77);
        Assert.Equal(77, await pending);

        await Assert.ThrowsAsync<NullReferenceException>(() => TestMixedPhiConfigFalse(true, null!));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public static async Task SwitchBranches(int selector, int expected)
    {
        Assert.Equal(expected, await TestSwitch(selector));
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 3)]
    public static async Task MultiLevelInlineCopy(bool a, bool b, int expected)
    {
        Assert.Equal(expected, await TestMultiLevelInlineCopy(a, b));
    }

    [Theory]
    [InlineData(true, 42)]
    [InlineData(false, 1)]
    public static async Task FoldCompleted(bool fast, int expected)
    {
        Assert.Equal(expected, await TestFoldCompleted(fast));
        await TestFoldCompletedVoid(fast);
    }

    [Fact]
    public static async Task BigStructReturn()
    {
        BigStruct bs1 = await TestBigStruct(true);
        Assert.Equal(1L, bs1.A);
        Assert.Equal(4L, bs1.D);

        BigStruct bs2 = await TestBigStruct(false);
        Assert.Equal(5L, bs2.A);
        Assert.Equal(8L, bs2.D);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static async Task CovariantVoidAwait(bool condition)
    {
        await TestCovariantVoid(condition);
    }

    [Fact]
    public static async Task SideEffectsAndExceptions()
    {
        s_sideEffect = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => TestSyncThrowBeforeAwait(true));
        Assert.Equal(1, s_sideEffect);

        s_savedTask = null;
        Assert.Equal(1, await TestMultiUse(true));
        Assert.NotNull(s_savedTask);

        await Assert.ThrowsAsync<ApplicationException>(() => TestAsyncThrow(true));
    }

    [Fact]
    public static async Task SynchronizationContextHandling()
    {
        RecordingSyncContext ctx = new RecordingSyncContext();
        SynchronizationContext? prev = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ctx);
        try
        {
            Assert.True(await TestSyncCtxPreserved(true));
            Assert.False(await TestSyncCtxConfigFalse(true));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prev);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> M1()
    {
        await Task.Yield();
        return 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> M2()
    {
        await Task.Yield();
        return 2;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> M3()
    {
        await Task.Yield();
        return 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task MVoid1() => await Task.Yield();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task MVoid2() => await Task.Yield();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<int> V1()
    {
        await Task.Yield();
        return 10;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<int> V2()
    {
        await Task.Yield();
        return 20;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask VVoid1() => await Task.Yield();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask VVoid2() => await Task.Yield();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<BigStruct> Big1()
    {
        await Task.Yield();
        return new BigStruct(1, 2, 3, 4);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<BigStruct> Big2()
    {
        await Task.Yield();
        return new BigStruct(5, 6, 7, 8);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> M1SideEffect()
    {
        s_sideEffect++;
        await Task.Yield();
        return 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> MThrowAsync()
    {
        await Task.Yield();
        throw new ApplicationException("boom");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> MDelay1()
    {
        await Task.Delay(1).ConfigureAwait(false);
        return 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> MDelay2()
    {
        await Task.Delay(1).ConfigureAwait(false);
        return 2;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestTernary(bool b)
    {
        Task<int> t = b ? M1() : M2();
        return await t;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestTernaryConfigFalse(bool b)
    {
        Task<int> t = b ? M1() : M2();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task TestTernaryVoid(bool b)
    {
        Task t = b ? MVoid1() : MVoid2();
        await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<int> TestTernaryValueTask(bool b)
    {
        ValueTask<int> t = b ? V1() : V2();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<int> TestTernaryValueTaskNoConfig(bool b)
    {
        ValueTask<int> t = b ? V1() : V2();
        return await t;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask TestTernaryValueTaskVoid(bool b)
    {
        ValueTask t = b ? VVoid1() : VVoid2();
        await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestMixedPhi(bool useCached, Task<int> existing)
    {
        Task<int> t = useCached ? existing : M1();
        return await t;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestMixedPhiConfigFalse(bool useCached, Task<int> existing)
    {
        Task<int> t = useCached ? existing : M1();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestSwitch(int x)
    {
        Task<int> t = x switch
        {
            0 => M1(),
            1 => M2(),
            2 => M3(),
            _ => throw new ArgumentOutOfRangeException(nameof(x))
        };
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestMultiLevelInlineCopy(bool a, bool b)
    {
        Task<int> t1 = a ? M1() : M2();
        Task<int> t2 = PickTask(t1, b);
        return await IdentityTask(t2).ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<int> PickTask(Task<int> first, bool useFirst) => useFirst ? first : M3();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<int> IdentityTask(Task<int> task) => task;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestFoldCompleted(bool fast)
    {
        Task<int> t = fast ? Task.FromResult(42) : M1();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task TestFoldCompletedVoid(bool fast)
    {
        Task t = fast ? Task.CompletedTask : MVoid1();
        await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<BigStruct> TestBigStruct(bool b)
    {
        Task<BigStruct> t = b ? Big1() : Big2();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task TestCovariantVoid(bool b)
    {
        Task t = b ? M1() : M2();
        await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestSyncThrowBeforeAwait(bool doThrow)
    {
        Task<int> t = M1SideEffect();
        if (doThrow)
        {
            throw new InvalidOperationException();
        }

        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestMultiUse(bool b)
    {
        Task<int> t = b ? M1() : M2();
        s_savedTask = t;
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> TestAsyncThrow(bool b)
    {
        Task<int> t = b ? MThrowAsync() : M1();
        return await t.ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<bool> TestSyncCtxPreserved(bool b)
    {
        Task<int> t = b ? MDelay1() : MDelay2();
        await t;
        return SynchronizationContext.Current is RecordingSyncContext;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<bool> TestSyncCtxConfigFalse(bool b)
    {
        Task<int> t = b ? MDelay1() : MDelay2();
        await t.ConfigureAwait(false);
        return SynchronizationContext.Current is RecordingSyncContext;
    }
}
