// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Specialized;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public static class BasicTest
{
    public class MCJTestClass
    {
    }

    public struct MCJTestStruct
    {
    }

    public static async Task<int> Main()
    {
        const int Pass = 100;

        ProfileOptimization.SetProfileRoot(Environment.CurrentDirectory);
        ProfileOptimization.StartProfile("profile.mcj");

        // Let multi-core JIT start jitting
        Thread.Sleep(100);

        MCJTestStruct s;
        PromoteToTier1(Foo, () => FooWithLoop(2), () => FooWithGeneric<int>(3),
                       () => FooWithGeneric<string>("MCJ"),
                       () => FooWithGeneric<MCJTestClass>(null),
                       () => FooWithGeneric<MCJTestStruct>(s),
                       () => FooWithGeneric<Regex>(null),
                       () => FooWithGeneric(RegexOptions.IgnoreCase));

        await PromoteToTier1Async(
            () => FooAsync(2),
            () => FooAsyncWithGeneric(3),
            () => FooAsyncWithGeneric("MCJ"));

        Foo();
        FooWithLoop(2);
        FooWithGeneric<int>(3);
        FooWithGeneric<string>("MCJ");
        FooWithGeneric<MCJTestClass>(null);
        FooWithGeneric<MCJTestStruct>(s);
        FooWithGeneric<Regex>(null);
        FooWithGeneric(RegexOptions.IgnoreCase);

        if (await FooAsync(2) != 2 ||
            await FooAsyncWithGeneric(3) != 3 ||
            await FooAsyncWithGeneric("MCJ") != "MCJ")
        {
            return 1;
        }

        UseOtherAssembly();

        ProfileOptimization.StartProfile(null);

        return Pass;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Foo()
    {
        Foo2();
    }

    private static void Foo2()
    {
    }

    // Nothing else in this test uses the assembly of NameValueCollection. During playback, the multi-core JIT thread loads the
    // assembly and gets the code of its methods before the main thread activates the assembly.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseOtherAssembly()
    {
        new NameValueCollection().Add("name", "value");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FooWithLoop(int n)
    {
        int sum = 0;
        for (int i = 0; i < n; ++i)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FooWithGeneric<T>(T n)
    {
        FooWithGeneric2();
    }

    private static void FooWithGeneric2()
    {
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> FooAsync(int n)
    {
        await Task.Yield();
        return n;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<T> FooAsyncWithGeneric<T>(T n)
    {
        await Task.Yield();
        return n;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PromoteToTier1(params Action[] actions)
    {
        // Call the methods once to register a call each for call counting
        foreach (Action action in actions)
        {
            action();
        }

        // Allow time for call counting to begin
        Thread.Sleep(500);

        // Call the methods enough times to trigger tier 1 promotion
        for (int i = 0; i < 100; ++i)
        {
            foreach (Action action in actions)
            {
                action();
            }
        }

        // Allow time for the methods to be jitted at tier 1
        Thread.Sleep(500);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task PromoteToTier1Async(params Func<Task>[] actions)
    {
        // Call the methods once to register a call each for call counting
        foreach (Func<Task> action in actions)
        {
            await action();
        }

        // Allow time for call counting to begin
        Thread.Sleep(500);

        // Call the methods enough times to trigger tier 1 promotion
        for (int i = 0; i < 100; ++i)
        {
            foreach (Func<Task> action in actions)
            {
                await action();
            }
        }

        // Allow time for the methods to be jitted at tier 1
        Thread.Sleep(500);
    }
}
