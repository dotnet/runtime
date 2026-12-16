// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

public class ThreadStaticPublication
{
    [Fact]
    public static void TestEntryPoint()
    {
        Type[] types =
        [
            typeof(string), typeof(object), typeof(Exception), typeof(Thread),
            typeof(int), typeof(long), typeof(double), typeof(Guid),
            typeof(int[]), typeof(string[]), typeof(byte[]), typeof(char[])
        ];

        var touches = new List<Action<int>>();
        foreach (Type first in types)
        {
            foreach (Type second in types)
            {
                Type holder = typeof(Holder<,>).MakeGenericType(first, second);
                touches.Add(holder.GetMethod(nameof(Holder<int, int>.Touch)).CreateDelegate<Action<int>>());
            }
        }

        const int ThreadCount = 6;
        using var barrier = new Barrier(ThreadCount);
        var threads = new Thread[ThreadCount];
        for (int i = 0; i < threads.Length; i++)
        {
            int value = i + 1;
            threads[i] = new Thread(() =>
            {
                foreach (Action<int> touch in touches)
                {
                    barrier.SignalAndWait();
                    touch(value);
                    barrier.SignalAndWait();
                }
            });
            threads[i].Start();
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }
    }

    private static class Holder<TFirst, TSecond>
    {
        [ThreadStatic]
        private static object s_gc;
        [ThreadStatic]
        private static int s_nonGc;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Touch(int value)
        {
            if (s_gc is not null || s_nonGc != 0)
            {
                throw new InvalidOperationException("Thread statics were not initially empty.");
            }

            s_gc = Thread.CurrentThread;
            s_nonGc = value;
            Thread.Yield();

            if (!ReferenceEquals(s_gc, Thread.CurrentThread) || s_nonGc != value)
            {
                throw new InvalidOperationException("Thread static values were not preserved.");
            }
        }
    }
}
