// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoaPrototype
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class SoaAttribute : Attribute;
}

internal readonly record struct LinqValues(long Id, long Batch, long Route, decimal Tax, long Cost);

internal interface ILinqRow<T> : IEquatable<T> where T : struct, ILinqRow<T>
{
    static abstract T Create(int id);
    LinqValues Values { get; }
    long Key { get; }
}

internal struct LinqRow0 : ILinqRow<LinqRow0>
{
    public long Id, Batch;
    public long Route;
    public decimal Tax;
    public long Cost;

    public static LinqRow0 Create(int id) => new()
    {
        Id = id,
        Batch = id % 101,
        Route = id % 17,
        Tax = id % 97 + 0.125m,
        Cost = (id * 7919L) % 8191,
    };

    public LinqValues Values => new(Id, Batch, Route, Tax, Cost);
    public long Key => Cost;
    public bool Equals(LinqRow0 other) => Values == other.Values;
    public override bool Equals(object? other) => other is LinqRow0 row && Equals(row);
    public override int GetHashCode() => Values.GetHashCode();
}

internal struct LinqRow1 : ILinqRow<LinqRow1>
{
    public long Id, Batch;
    public long Route;
    public decimal Tax;
    [SoaPrototype.Soa] public long Cost;

    public static LinqRow1 Create(int id) => new()
    {
        Id = id,
        Batch = id % 101,
        Route = id % 17,
        Tax = id % 97 + 0.125m,
        Cost = (id * 7919L) % 8191,
    };

    public LinqValues Values => new(Id, Batch, Route, Tax, Cost);
    public long Key => Cost;
    public bool Equals(LinqRow1 other) => Values == other.Values;
    public override bool Equals(object? other) => other is LinqRow1 row && Equals(row);
    public override int GetHashCode() => Values.GetHashCode();
}

internal struct LinqRow2 : ILinqRow<LinqRow2>
{
    public long Id, Batch;
    public long Route;
    [SoaPrototype.Soa] public decimal Tax;
    [SoaPrototype.Soa] public long Cost;

    public static LinqRow2 Create(int id) => new()
    {
        Id = id,
        Batch = id % 101,
        Route = id % 17,
        Tax = id % 97 + 0.125m,
        Cost = (id * 7919L) % 8191,
    };

    public LinqValues Values => new(Id, Batch, Route, Tax, Cost);
    public long Key => Cost;
    public bool Equals(LinqRow2 other) => Values == other.Values;
    public override bool Equals(object? other) => other is LinqRow2 row && Equals(row);
    public override int GetHashCode() => Values.GetHashCode();
}

internal struct LinqRow3 : ILinqRow<LinqRow3>
{
    public long Id, Batch;
    [SoaPrototype.Soa] public long Route;
    [SoaPrototype.Soa] public decimal Tax;
    [SoaPrototype.Soa] public long Cost;

    public static LinqRow3 Create(int id) => new()
    {
        Id = id,
        Batch = id % 101,
        Route = id % 17,
        Tax = id % 97 + 0.125m,
        Cost = (id * 7919L) % 8191,
    };

    public LinqValues Values => new(Id, Batch, Route, Tax, Cost);
    public long Key => Cost;
    public bool Equals(LinqRow3 other) => Values == other.Values;
    public override bool Equals(object? other) => other is LinqRow3 row && Equals(row);
    public override int GetHashCode() => Values.GetHashCode();
}

internal static class SoaLinq
{
    private delegate long Query<T>(IEnumerable<T> source) where T : struct, ILinqRow<T>;
    private static long s_result;
    private static readonly string[] s_operations =
    [
        "Sum", "Sum(field)", "Select.Sum", "Average", "Aggregate", "Count", "All", "Contains",
        "SequenceEqual", "Where.Select.ToArray", "Where.ToList", "OrderBy.ToArray", "GroupBy.Count",
    ];

    public static void Main(string[] args)
    {
        bool rowsOnly = args.Contains("rows-only");
        AppContext.SetSwitch("System.Linq.DisableExperimentalSoaSumProjection", rowsOnly);
        AppContext.SetSwitch("System.Linq.DisableExperimentalSoaSumSimd", args.Contains("scalar-column"));
        if (args.Length != 0 && args[0] == "bench")
        {
            int count = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 262144;
            int samples = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 5;
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 32);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
            Benchmark(count, samples, args.Length > 3 ? args[3] : null);
            return;
        }

        bool expectSoa = !args.Contains("expect-aos");
        foreach (int count in new[] { 0, 1, 7, 131 })
        {
            LinqValues[] expected = MakeRows<LinqRow0>(count, false).Select(static row => row.Values).ToArray();
            Check<LinqRow0>(expected, false);
            Check<LinqRow1>(expected, expectSoa);
            Check<LinqRow2>(expected, expectSoa);
            Check<LinqRow3>(expected, expectSoa);
        }
        CheckDirectSelectors(expectSoa);
        Console.WriteLine($"LINQ correctness passed with SoA {(expectSoa ? "enabled" : "disabled")}.");
    }

    private struct SelectorRow
    {
        internal long Id;
        [SoaPrototype.Soa] internal int Quantity;
        [SoaPrototype.Soa] internal decimal Tax;
        [SoaPrototype.Soa] internal double Weight;
        [SoaPrototype.Soa] internal long Cost;
    }

    private static void CheckDirectSelectors(bool expectSoa)
    {
        var rows = new SelectorRow[301];
        bool isSoa = false;
        try
        {
            _ = MemoryMarshal.GetArrayDataReference(rows);
        }
        catch (PlatformNotSupportedException)
        {
            isSoa = true;
        }
        Require(isSoa == expectSoa, "Sum selector test row layout");
        for (int i = 0; i < rows.Length; i++)
            rows[i] = new SelectorRow { Id = i, Quantity = 2, Tax = 0.5m, Weight = 0.25, Cost = 3 };
        var list = new List<SelectorRow>(333);
        list.AddRange(rows);
        foreach (IEnumerable<SelectorRow> source in new IEnumerable<SelectorRow>[] { rows, list })
        {
            Require(source.Sum(static row => row.Quantity) == 2 * rows.Length, "Sum of a marked int field");
            Require(source.Sum(static row => row.Tax) == 0.5m * rows.Length, "Sum of a marked decimal field");
            Require(source.Sum(static row => row.Weight) == 0.25 * rows.Length, "Sum of a marked double field");
            Require(source.Sum(static row => row.Cost) == 3 * rows.Length, "Sum of a marked long field");
            Require(source.Sum(static row => row.Id) == (long)rows.Length * (rows.Length - 1) / 2, "Sum of an ordinary field");

            int calls = 0;
            Func<SelectorRow, long> selector = row => { calls++; return row.Id; };
            selector += static row => row.Cost;
            Require(source.Sum(selector) == 3 * rows.Length && calls == rows.Length, "Sum must invoke multicast selectors");
        }

        // A small negative column qualifies for SIMD, with a remainder on AVX2.
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].Cost = -3;
            rows[i].Quantity = -2;
        }
        Require(rows.Sum(static row => row.Cost) == -3 * rows.Length, "Sum of negative long values");
        Require(rows.Sum(static row => row.Quantity) == -2 * rows.Length, "Sum of negative int values");

        // The vector prefix is within bounds. The overflow is in the scalar remainder.
        rows[0].Cost = 1;
        for (int i = 1; i < rows.Length - 1; i++)
            rows[i].Cost = 0;
        rows[^1].Cost = long.MaxValue;
        try
        {
            rows.Sum(static row => row.Cost);
            throw new InvalidOperationException("Sum must detect overflow in the final item");
        }
        catch (OverflowException)
        {
        }

        // Reordering these terms into SIMD lanes can overflow even though no
        // prefix in source order overflows.
        Array.Clear(rows);
        rows[0].Cost = rows[16].Cost = long.MaxValue;
        rows[1].Cost = rows[17].Cost = -long.MaxValue;
        rows[0].Quantity = rows[16].Quantity = int.MaxValue;
        rows[1].Quantity = rows[17].Quantity = -int.MaxValue;
        Require(rows.Sum(static row => row.Cost) == 0, "Sum of long must preserve cancellation");
        Require(rows.Sum(static row => row.Quantity) == 0, "Sum of int must preserve cancellation");

        rows[1].Cost = 1;
        rows[2].Cost = -1;
        try
        {
            rows.Sum(static row => row.Cost);
            throw new InvalidOperationException("Sum must detect intermediate overflow");
        }
        catch (OverflowException)
        {
        }

        rows[0].Quantity = int.MinValue;
        rows[1].Quantity = -1;
        rows[2].Quantity = 1;
        try
        {
            rows.Sum(static row => row.Quantity);
            throw new InvalidOperationException("Sum must detect intermediate underflow");
        }
        catch (OverflowException)
        {
        }
    }

    private static T[] MakeRows<T>(int count, bool soa) where T : struct, ILinqRow<T>
    {
        var rows = new T[count];
        bool actualSoa = false;
        try
        {
            _ = MemoryMarshal.GetArrayDataReference(rows);
        }
        catch (PlatformNotSupportedException)
        {
            actualSoa = true;
        }
        Require(actualSoa == soa, $"{typeof(T).Name}: array layout");
        for (int i = 0; i < count; i++)
            rows[i] = T.Create(i);
        return rows;
    }

    private static void Require(bool condition, string operation)
    {
        if (!condition)
            throw new InvalidOperationException(operation);
    }

    private static void EqualRows<T>(IEnumerable<T> actual, IEnumerable<LinqValues> expected, string operation)
        where T : struct, ILinqRow<T> =>
        Require(actual.Select(static row => row.Values).SequenceEqual(expected), operation);

    private static void Check<T>(LinqValues[] expected, bool soa) where T : struct, ILinqRow<T>
    {
        T[] array = MakeRows<T>(expected.Length, soa);
        var list = new List<T>(expected.Length + 11);
        list.AddRange(array);
        foreach (IEnumerable<T> source in new IEnumerable<T>[] { array, list })
        {
            string name = $"{typeof(T).Name}/{source.GetType().Name}/{expected.Length}";
            Require(source.Count() == expected.Length && source.LongCount() == expected.Length, $"{name}: count");
            Require(source.TryGetNonEnumeratedCount(out int count) && count == expected.Length, $"{name}: non-enumerated count");
            Require(source.Any() == (count != 0) && source.All(static row => row.Key >= 0), $"{name}: Any/All");
            Require(source.Any(static row => row.Key != 0) == expected.Any(static row => row.Cost != 0), $"{name}: Any predicate");
            Require(source.Count(static row => (row.Key & 1) == 0) == expected.Count(static row => (row.Cost & 1) == 0), $"{name}: Count predicate");
            EqualRows(source.ToArray(), expected, $"{name}: ToArray");
            EqualRows(source.ToList(), expected, $"{name}: ToList");
            EqualRows(source.Where(static row => row.Key > 0), expected.Where(static row => row.Cost > 0), $"{name}: Where");
            EqualRows(source.Select(static row => row).Where(static row => row.Key > 0).ToArray(), expected.Where(static row => row.Cost > 0), $"{name}: Select/Where/ToArray");
            EqualRows(source.Where(static row => row.Key > 0).ToList(), expected.Where(static row => row.Cost > 0), $"{name}: Where/ToList");
            EqualRows(source.Skip(2).Take(9).ToArray(), expected.Skip(2).Take(9), $"{name}: Skip/Take");
            EqualRows(source.Reverse(), expected.Reverse(), $"{name}: Reverse");
            EqualRows(source.OrderBy(static row => row.Key % 11).ThenByDescending(static row => row.Values.Id).ToArray(),
                expected.OrderBy(static row => row.Cost % 11).ThenByDescending(static row => row.Id), $"{name}: OrderBy/ThenBy");
            EqualRows(source.Concat(source).Distinct().ToArray(), expected, $"{name}: Concat/Distinct");
            EqualRows(source.Chunk(5).SelectMany(static chunk => chunk), expected, $"{name}: Chunk");
            Require(source.SequenceEqual(array) && source.SequenceEqual(list), $"{name}: SequenceEqual");
            Require(!source.SequenceEqual(array.Append(T.Create(1000))), $"{name}: unequal length");
            Require(source.GroupBy(static row => row.Values.Route).Select(static group => (group.Key, group.Count()))
                .SequenceEqual(expected.GroupBy(static row => row.Route).Select(static group => (group.Key, group.Count()))), $"{name}: GroupBy");
            Require(source.ToLookup(static row => row.Values.Route)[3].Count() == expected.Count(static row => row.Route == 3), $"{name}: ToLookup");
            Require(source.ToDictionary(static row => row.Values.Id).Count == expected.Length, $"{name}: ToDictionary");
            Require(source.Join(expected, static row => row.Values.Id, static row => row.Id, static (row, other) => row.Values == other)
                .Count(static same => same) == expected.Length, $"{name}: Join");
            Require(source.Sum(static row => row.Key) == expected.Sum(static row => row.Cost) &&
                source.Sum(static row => row.Values.Tax) == expected.Sum(static row => row.Tax), $"{name}: Sum");
            Require(source.Aggregate(0L, static (sum, row) => sum + row.Key) == expected.Sum(static row => row.Cost), $"{name}: Aggregate");

            if (count == 0)
            {
                EqualRows(source.DefaultIfEmpty(), new LinqValues[] { default }, $"{name}: DefaultIfEmpty");
                Require(!source.Contains(T.Create(0)), $"{name}: Contains empty");
                Require(source.FirstOrDefault().Values == default, $"{name}: FirstOrDefault empty");
                continue;
            }

            Require(source.First().Values == expected[0] && source.Last().Values == expected[^1] &&
                source.ElementAt(count / 2).Values == expected[count / 2], $"{name}: first/last/index");
            Require(source.First(static row => row.Values.Id == 0).Values == expected[0] &&
                source.Last(static row => row.Key >= 0).Values == expected[^1] &&
                source.Single(static row => row.Values.Id == 0).Values == expected[0], $"{name}: First/Last/Single predicate");
            Require(source.Average(static row => row.Key) == expected.Average(static row => row.Cost) &&
                source.Min(static row => row.Key) == expected.Min(static row => row.Cost) &&
                source.Max(static row => row.Key) == expected.Max(static row => row.Cost), $"{name}: Average/Min/Max");
            Require(source.Contains(array[^1]) && source.Contains(array[^1], null) &&
                !source.Contains(T.Create(1000)), $"{name}: Contains");
            var changed = new List<T>(list) { [count - 1] = T.Create(1000) };
            Require(!source.SequenceEqual(changed), $"{name}: unequal final row");
        }
    }

    private static Query<T>[] GetQueries<T>(T[] rows, T[] equalRows, Func<T, long> directSelector) where T : struct, ILinqRow<T>
    {
        T last = rows[^1];
        return
        [
            static source => source.Sum(static row => row.Key),
            source => source.Sum(directSelector),
            static source => source.Select(static row => row.Key).Sum(),
            static source => BitConverter.DoubleToInt64Bits(source.Average(static row => row.Key)),
            static source => source.Aggregate(0L, static (sum, row) => sum + row.Key),
            static source => source.Count(static row => (row.Key & 1) == 0),
            static source => source.All(static row => row.Key >= 0) ? 1 : 0,
            source => source.Contains(last, null) ? 1 : 0,
            source => source.SequenceEqual(equalRows) ? 1 : 0,
            static source => source.Where(static row => (row.Key & 1) == 0).Select(static row => row.Key).ToArray().LongLength,
            static source => source.Where(static row => (row.Key & 1) == 0).ToList().Count,
            static source => source.OrderBy(static row => row.Key).ToArray()[0].Values.Id,
            static source => source.GroupBy(static row => row.Values.Route).Count(),
        ];
    }

    private static Func<int, int, long> Bind<T>(int count, bool soa, bool useList, Func<T, long> directSelector)
        where T : struct, ILinqRow<T>
    {
        T[] rows = MakeRows<T>(count, soa);
        T[] equalRows = (T[])rows.Clone();
        IEnumerable<T> source = rows;
        if (useList)
        {
            var list = new List<T>(count + 31);
            list.AddRange(rows);
            source = list;
        }

        Query<T>[] queries = GetQueries(rows, equalRows, directSelector);
        return (operation, repetitions) =>
        {
            Query<T> query = queries[operation];
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < repetitions; i++)
                s_result = query(source);
            return Stopwatch.GetTimestamp() - start;
        };
    }

    private static void Benchmark(int count, int samples, string? filter)
    {
        int rowSize = Unsafe.SizeOf<LinqRow0>();
        Require(rowSize == Unsafe.SizeOf<LinqRow1>() && rowSize == Unsafe.SizeOf<LinqRow2>() &&
            rowSize == Unsafe.SizeOf<LinqRow3>(), "Benchmark row sizes must match");
        Console.WriteLine($"rows={count},row_bytes={rowSize},samples={samples}");
        Console.WriteLine("source,operation,aos_ms,soa1_ms,soa2_ms,soa3_ms");
        foreach (bool useList in new[] { false, true })
        {
            Func<int, int, long>[] runners =
            [
                Bind<LinqRow0>(count, false, useList, static row => row.Cost),
                Bind<LinqRow1>(count, true, useList, static row => row.Cost),
                Bind<LinqRow2>(count, true, useList, static row => row.Cost),
                Bind<LinqRow3>(count, true, useList, static row => row.Cost),
            ];
            for (int operation = 0; operation < s_operations.Length; operation++)
            {
                if (filter != null && !s_operations[operation].Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                long? expected = null;
                foreach (var runner in runners)
                {
                    _ = runner(operation, 1);
                    expected ??= s_result;
                    Require(s_result == expected, s_operations[operation]);
                }

                var elapsed = new double[4, samples];
                for (int sample = 0; sample < samples; sample++)
                {
                    for (int offset = 0; offset < runners.Length; offset++)
                    {
                        int layout = (sample + offset + operation) % runners.Length;
                        elapsed[layout, sample] = runners[layout](operation, 1) * (1000.0 / Stopwatch.Frequency);
                    }
                }

                Console.Write($"{(useList ? "List" : "Array")},{s_operations[operation]}");
                for (int layout = 0; layout < runners.Length; layout++)
                {
                    var times = new double[samples];
                    for (int sample = 0; sample < samples; sample++)
                        times[sample] = elapsed[layout, sample];
                    Array.Sort(times);
                    Console.Write("," + times[samples / 2].ToString("F4", CultureInfo.InvariantCulture));
                }
                Console.WriteLine();
            }
        }
        GC.KeepAlive(s_result);
    }
}
