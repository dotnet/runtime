// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

internal static class SoaPriorityQueueBench
{
    private static readonly int[] s_sizes = [16, 256, 4096, 65536, 262144];

    private sealed record Payload(int Id);

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private readonly record struct LargePayload(int Id);

    public static void Main(string[] args)
    {
        bool crossover = args.Length == 3 && args[2] == "crossover";
        if ((args.Length != 2 && !crossover) || (args[0] != "aos" && args[0] != "soa") ||
            !long.TryParse(args[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long mask) || mask <= 0)
            throw new ArgumentException("Usage: SoaPriorityQueueBench aos|soa P-core-mask-in-hex [crossover]");

        using Process process = Process.GetCurrentProcess();
        process.ProcessorAffinity = (nint)mask;
        if (process.ProcessorAffinity != (nint)mask)
            throw new InvalidOperationException("Process affinity does not match the requested P-core mask.");

        AppContext.SetSwitch("System.Collections.ExperimentalPriorityQueueColumns", args[0] == "soa");
        Console.Error.WriteLine($"mode={args[0]} affinity={mask:X}");
        Console.WriteLine("element,priority,count,operation,ns");
        int[] sizes = crossover ? MakeCrossoverSizes() : s_sizes;
        Run<int, int>(static i => i, sizes, crossover);
        Run<long, int>(static i => i, sizes, crossover);
        Run<float, int>(static i => i, sizes, crossover);
        Run<double, int>(static i => i, sizes, crossover);
        Run<Payload, int>(static i => new(i), sizes, crossover);
        Run<LargePayload, int>(static i => new(i), sizes, crossover);
        Run<int, long>(static i => i, sizes, crossover);
        Run<LargePayload, long>(static i => new(i), sizes, crossover);
        Run<int, double>(static i => i, sizes, crossover);
    }

    private static int[] MakeCrossoverSizes()
    {
        int[] sizes = new int[35];
        sizes[0] = 16;
        sizes[1] = 64;
        for (int i = 2; i < sizes.Length; i++)
            sizes[i] = (i - 1) * 128;
        return sizes;
    }

    private static void Run<TElement, TPriority>(Func<int, TElement> create, int[] sizes, bool crossover)
        where TPriority : INumber<TPriority>
    {
        foreach (int count in sizes)
        {
            var queue = new PriorityQueue<TElement, TPriority>(count);
            var data = new (TElement Element, TPriority Priority)[count];
            var random = new Random(1234);
            long expected = 0;
            for (int i = 0; i < data.Length; i++)
            {
                int priority = random.Next(count);
                data[i] = (create(i), TPriority.CreateChecked(priority));
                expected += priority;
            }

            queue.EnqueueRange(data);
            TPriority previous = TPriority.Zero;
            while (queue.TryDequeue(out _, out TPriority priority))
            {
                if (priority < previous)
                    throw new InvalidOperationException("Priorities were dequeued out of order.");
                previous = priority;
            }

            string label = $"{typeof(TElement).Name},{typeof(TPriority).Name},{count}";
            Measure(label, "EnqueueDequeue", Math.Max(2, (crossover ? 32768 : 131072) / count),
                () => EnqueueDequeue(queue, data), expected);
            Measure(label, "GrowEnqueueDequeue", Math.Max(1, 32768 / count),
                () => EnqueueDequeue(new PriorityQueue<TElement, TPriority>(), data), expected);

            if (crossover)
                continue;

            queue.EnqueueRange(data);
            TElement missing = create(-1);
            Measure(label, "RemoveMiss", Math.Max(8, 1048576 / count),
                () => queue.Remove(missing, out _, out _) ? 1 : 0, 0);
        }
    }

    private static long EnqueueDequeue<TElement, TPriority>(PriorityQueue<TElement, TPriority> queue,
        (TElement Element, TPriority Priority)[] data) where TPriority : INumber<TPriority>
    {
        foreach (var item in data)
            queue.Enqueue(item.Element, item.Priority);

        long sum = 0;
        while (queue.TryDequeue(out _, out TPriority priority))
            sum += long.CreateChecked(priority);
        return sum;
    }

    private static void Measure(string label, string operation, int iterations, Func<long> run, long expected)
    {
        for (int i = 0; i < 5; i++)
        {
            if (run() != expected)
                throw new InvalidOperationException($"Incorrect {operation} result for {label}.");
        }

        var samples = new double[7];
        for (int i = 0; i < samples.Length; i++)
        {
            long result = 0;
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < iterations; j++)
                result += run();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations;
            if (result != expected * iterations)
                throw new InvalidOperationException($"Incorrect {operation} result for {label}.");
        }

        Array.Sort(samples);
        Console.WriteLine($"{label},{operation},{samples[3].ToString("F1", CultureInfo.InvariantCulture)}");
    }
}
