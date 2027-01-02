// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Verifies object graphs while compacting ephemeral GCs keep interrupting background GC marking.
//
// Background marking holds references to objects it has marked but not looked at yet, in its mark stack and
// in its prefetch queue. A foreground GC can move those objects, so it has to update these references too.
// If it doesn't, marking continues with stale pointers, which crashes or leaves live objects unmarked.

using System;
using System.Diagnostics;
using System.Threading;
using TestLibrary;
using Xunit;

public class ForegroundGCDuringMark
{
    private const int MutatorCount = 3;
    private const int TreeCount = 40;
    private const int TreeDepth = 9;
    private static readonly TimeSpan s_duration = TimeSpan.FromSeconds(10);

    private static volatile bool s_stop;
    private static Exception s_failure;

    private sealed class Node
    {
        public Node Left;
        public Node Right;
        public Node LeftAgain;
        public long Value;
    }

    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void TestEntryPoint()
    {
        Thread[] threads = new Thread[MutatorCount + 1];
        for (int i = 0; i < MutatorCount; i++)
        {
            int seed = i + 1;
            threads[i] = new Thread(() => Run(() => ReplaceAndVerifyTrees(seed)));
        }
        threads[MutatorCount] = new Thread(() => Run(CompactEphemeralGenerations));

        int gen2Before = GC.CollectionCount(2);
        foreach (Thread thread in threads)
        {
            thread.Start();
        }

        // Keep background GCs running back to back.
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!s_stop && stopwatch.Elapsed < s_duration)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: false);
            Thread.Sleep(1);
        }

        s_stop = true;
        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        Console.WriteLine($"gen0: {GC.CollectionCount(0)}, gen1: {GC.CollectionCount(1)}, gen2: {GC.CollectionCount(2)}");
        Assert.Null(s_failure);
        Assert.True(GC.CollectionCount(2) > gen2Before);
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            s_failure = e;
            s_stop = true;
        }
    }

    private static void CompactEphemeralGenerations()
    {
        for (int i = 0; !s_stop; i++)
        {
            GC.Collect(i % 2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
    }

    private static void ReplaceAndVerifyTrees(int seed)
    {
        Random random = new Random(seed);
        Node[] trees = new Node[TreeCount];
        long[] values = new long[TreeCount];

        // Old array that keeps getting references to new objects, so that marking gets to objects that can still move.
        object[] references = new object[20_000];

        while (!s_stop)
        {
            int index = random.Next(TreeCount);
            if (trees[index] != null)
            {
                VerifyTree(trees[index], TreeDepth, values[index]);
            }

            values[index] = random.Next();
            trees[index] = CreateTree(TreeDepth, values[index]);

            for (int i = 0; i < 200; i++)
            {
                references[random.Next(references.Length)] =
                    new object[] { trees[random.Next(TreeCount)], new byte[random.Next(200)] };
            }
        }

        GC.KeepAlive(references);
    }

    private static Node CreateTree(int depth, long value)
    {
        Node node = new Node { Value = value };
        if (depth > 0)
        {
            node.Left = CreateTree(depth - 1, value * 3 + 1);
            node.Right = CreateTree(depth - 1, value * 3 + 2);
            node.LeftAgain = node.Left;
        }
        return node;
    }

    private static void VerifyTree(Node node, int depth, long value)
    {
        Assert.NotNull(node);
        Assert.Equal(value, node.Value);
        Assert.Same(node.Left, node.LeftAgain);
        if (depth > 0)
        {
            VerifyTree(node.Left, depth - 1, value * 3 + 1);
            VerifyTree(node.Right, depth - 1, value * 3 + 2);
        }
        else
        {
            Assert.Null(node.Left);
            Assert.Null(node.Right);
        }
    }
}
