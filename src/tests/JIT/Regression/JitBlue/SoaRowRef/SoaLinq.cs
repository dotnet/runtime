// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime;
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
        CheckGreaterThanScans();
        CheckReferenceFields(expectSoa);
        CheckPaddedSequenceEqual(expectSoa);
        CheckDecimalSequenceEqual(expectSoa);
        Console.WriteLine($"LINQ correctness passed with SoA {(expectSoa ? "enabled" : "disabled")}.");
    }

    private sealed record Payload(int Id);

    private struct ReferenceRow : IEquatable<ReferenceRow>
    {
        public Payload? First;
        public long Id;
        public object? Second;
        [SoaPrototype.Soa] public long Key;
        [SoaPrototype.Soa] public double Rank;

        public readonly bool Equals(ReferenceRow other) =>
            Id == other.Id && Key == other.Key && Rank == other.Rank &&
            ReferenceEquals(First, other.First) && ReferenceEquals(Second, other.Second);
    }

    [StructLayout(LayoutKind.Sequential, Size = 25)]
    private struct NarrowReferenceRow
    {
        public Payload? Value;
        public int Id;
        [SoaPrototype.Soa] public int Key;
    }

    private static void CheckReferenceFields(bool expectSoa)
    {
        // Includes a small object and an array on the LOH. The latter also spans multiple cards.
        foreach (int length in new[] { 17, 4_097 })
        {
            var rows = new ReferenceRow[length];
            var oldDestination = new ReferenceRow[length];
            bool actualSoa = false;
            try { _ = MemoryMarshal.GetArrayDataReference(rows); }
            catch (PlatformNotSupportedException) { actualSoa = true; }
            Require(actualSoa == expectSoa, "reference row array layout");

            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            // The destination is old and the references installed below are young.
            WeakReference<Payload> weak = PopulateReferenceRows(rows);
            GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: true);
            Require(weak.TryGetTarget(out _), "young reference retained through old array");
            WeakReference<Payload> copied = CopyYoungReference(oldDestination);
            GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: true);
            Require(copied.TryGetTarget(out _) && oldDestination[^1].First?.Id == -9, "copy into an old array retained a young reference");
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            CheckReferenceRow(rows[0], 0, length);
            CheckReferenceRow(rows[^1], length - 1, length);

            var clone = (ReferenceRow[])rows.Clone();
            Require(rows.SequenceEqual(clone), "clone and SequenceEqual with references");
            var slice = rows[1..^1];
            Require(slice[0].Equals(rows[1]) && slice[^1].Equals(rows[^2]), "Range with reference fields");
            Array.Clear(slice);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Require(slice.All(static row => row.Equals(default)), "whole-array Clear with references");
            Array.Copy(rows, 0, rows, 1, length - 1);
            Require(rows[1].Equals(clone[0]) && rows[^1].Equals(clone[^2]), "overlapping Array.Copy with references");
            Array.Reverse(rows);
            Require(rows[0].Equals(clone[^2]) && rows[^1].Equals(clone[0]), "Array.Reverse with references");
            Array.Clear(rows, 1, length - 1);
            Require(rows[1].Equals(default) && rows[^1].Equals(default), "Array.Clear with references");
            object[] boxes = new object[length];
            Array.Copy(clone, boxes, length);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Require(((ReferenceRow)boxes[^1]).Equals(clone[^1]), "Array.Copy boxes with references");
            Require(((ReferenceRow)((Array)clone).GetValue(length - 1)!).Equals(clone[^1]), "Array.GetValue with references");
            ((Array)rows).SetValue(boxes[^1], length - 1);
            Require(rows[^1].Equals(clone[^1]), "Array.SetValue with references");

            ReferenceRow contiguous = default;
            clone.AsSpan(1, 1).CopyTo(MemoryMarshal.CreateSpan(ref contiguous, 1));
            Require(contiguous.Equals(clone[1]), "copy from a split span to a contiguous row");
            MemoryMarshal.CreateReadOnlySpan(ref contiguous, 1).CopyTo(rows.AsSpan(1, 1));
            Require(rows[1].Equals(contiguous), "copy from a contiguous row to a split span");

            Span<ReferenceRow> span = clone.AsSpan();
            ref Payload? alias = ref span[0].First;
            alias = new Payload(-1);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Require(ReferenceEquals(alias, clone[0].First) && alias!.Id == -1, "field alias through GC");
            ReplaceReferenceThroughRow(ref clone[0]);
            Require(alias?.Id == -2 && clone[0].Second is Payload { Id: -3 }, "reference stores through a row alias");
            span.Sort(static (a, b) => a.Key.CompareTo(b.Key));
            Require(clone[0].Id == length - 1 && ReferenceEquals(clone[0].First, ((ReferenceRow)boxes[^1]).First),
                "Span.Sort preserved field references");
            var list = new List<ReferenceRow>(clone);
            list.Reverse();
            list.RemoveAt(0);
            Require(list.Count == length - 1 && list[0].Id == 1 && list[0].First!.Id == 1, "List moves retained references");
            Require(clone.Count(static x => x.Key > 1L) == length - 1, "LINQ reads columns with references in ordinary rows");
        }

        // The four-byte column follows a prefix that needs a padding word to keep references aligned.
        NarrowReferenceRow[] narrow = new NarrowReferenceRow[3];
        bool narrowSoa = false;
        try { _ = MemoryMarshal.GetArrayDataReference(narrow); }
        catch (PlatformNotSupportedException) { narrowSoa = true; }
        Require(narrowSoa == expectSoa, "reference row with a four-byte column layout");
        WeakReference<Payload> removed = SetAndClearReference(narrow);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Require(!removed.TryGetTarget(out _) && narrow[0].Value == null, "cleared reference must be collectible");
        Require(narrow[1].Value?.Id == 8 && narrow[1].Id == 8 && narrow[1].Key == 7, "aligned reference row after GC");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReplaceReferenceThroughRow(ref ReferenceRow row)
    {
        row.First = new Payload(-2);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Second = new Payload(-3);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Payload> CopyYoungReference(ReferenceRow[] destination)
    {
        var source = new ReferenceRow[1];
        source[0].First = new Payload(-9);
        var weak = new WeakReference<Payload>(source[0].First!);
        Array.Copy(source, 0, destination, destination.Length - 1, 1);
        return weak;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Payload> SetAndClearReference(NarrowReferenceRow[] rows)
    {
        rows[0].Value = new Payload(1);
        rows[1] = new NarrowReferenceRow { Value = new Payload(8), Id = 8, Key = 7 };
        var weak = new WeakReference<Payload>(rows[0].Value!);
        Array.Clear(rows, 0, 1);
        return weak;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Payload> PopulateReferenceRows(ReferenceRow[] rows)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = new ReferenceRow { First = new Payload(i), Id = i, Key = rows.Length - i, Rank = i + 0.5 };
            rows[i].Second = new Payload(-i - 1);
        }
        return new WeakReference<Payload>(rows[^1].First!);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckReferenceRow(ReferenceRow row, int index, int length) =>
        Require(row.First?.Id == index && ((Payload?)row.Second)?.Id == -index - 1 &&
                row.Id == index && row.Key == length - index && row.Rank == index + 0.5, "reference row contents");

    private struct FloatingScanRow
    {
        public int Id;
        [SoaPrototype.Soa] public float Single;
        [SoaPrototype.Soa] public double Double;
    }

    private struct IntegerScanRow
    {
        public int Id;
        [SoaPrototype.Soa] public int Int;
        [SoaPrototype.Soa] public long Long;
    }

    private static bool s_predicateInitialized;

    private readonly struct InitializingPredicate
    {
        static InitializingPredicate() => s_predicateInitialized = true;

        public bool IsPositive(int value) => value > 0;
    }

    private static void CheckGreaterThanScans()
    {
        Func<int, bool> predicate = default(InitializingPredicate).IsPositive;
        Require(new int[256].Count(predicate) == 0 && s_predicateInitialized,
            "Count must run the struct predicate's type initializer");

        const int length = 513;
        FloatingScanRow[] rows = new FloatingScanRow[length];
        float[] singles = new float[length];
        double[] doubles = new double[length];
        for (int i = 0; i < length; i++)
        {
            float value = (i % 7) switch
            {
                0 => float.NaN,
                1 => -0f,
                2 => 0f,
                3 => float.NegativeInfinity,
                4 => float.PositiveInfinity,
                5 => -1f,
                _ => float.Epsilon,
            };
            singles[i] = value;
            doubles[i] = value;
            rows[i] = new FloatingScanRow { Id = i, Single = value, Double = value };
        }

        CheckGreaterThanScan(singles, static x => x > 0f, 146, 4);
        CheckGreaterThanScan(new List<double>(doubles), static x => x > 0d, 146, 4);
        CheckGreaterThanScan(rows, static x => x.Single > 0f, 146, 4);
        CheckGreaterThanScan(new List<FloatingScanRow>(rows), static x => x.Double > 0d, 146, 4);
        Require(rows.First(static x => x.Double > 0d).Id == 4, "First must return the complete matching row");
        CheckGreaterThanScan(singles, static x => x > 1f, 73, 4);
        CheckGreaterThanScan(new List<double>(doubles), static x => x > 1d, 73, 4);
        CheckGreaterThanScan(rows, static x => x.Single > 1f, 73, 4);
        CheckGreaterThanScan(new List<FloatingScanRow>(rows), static x => x.Double > 1d, 73, 4);
        CheckGreaterThanScan(rows, static x => x.Double > double.NaN, 0, -1);

        double threshold = 1;
        Func<FloatingScanRow, bool> captured = x => x.Double > threshold;
        CheckGreaterThanScan(rows, captured, 73, 4);
        threshold = -0.5;
        CheckGreaterThanScan(rows, captured, 293, 1);

        Array.Fill(doubles, -0d);
        CheckGreaterThanScan(doubles, static x => x > 0d, 0, -1);
        doubles[^1] = double.Epsilon;
        CheckGreaterThanScan(doubles, static x => x > 0d, 1, length - 1);
        Array.Fill(doubles, double.PositiveInfinity);
        CheckGreaterThanScan(doubles, static x => x > 0d, length, 0);

        int calls = 0;
        Require(rows.Any(row => ++calls == 2 && row.Id == 1) && calls == 2,
            "Any must preserve delegate side effects and stop at the first match");

        IntegerScanRow[] integers = new IntegerScanRow[length];
        int[] ints = new int[length];
        long[] longs = new long[length];
        ints[^1] = int.MaxValue;
        longs[^1] = long.MaxValue;
        integers[^1] = new IntegerScanRow { Id = length - 1, Int = ints[^1], Long = longs[^1] };
        CheckGreaterThanScan(ints, static x => x > 128, 1, length - 1);
        CheckGreaterThanScan(new List<long>(longs), static x => x > 4_294_967_295L, 1, length - 1);
        CheckGreaterThanScan(integers, static x => x.Int > 1, 1, length - 1);
        CheckGreaterThanScan(integers, static x => x.Int > -100, length, 0);
        CheckGreaterThanScan(integers, static x => x.Long > 1L, 1, length - 1);
        CheckGreaterThanScan(integers, static x => x.Long > 9_000_000_000L, 1, length - 1);
        Require(integers.First(static x => x.Long > 1L).Id == length - 1, "First must preserve an ordinary row field");
    }

    private static void CheckGreaterThanScan<T>(IEnumerable<T> values, Func<T, bool> predicate, int count, int first)
    {
        Require(values.Count(predicate) == count, "Greater-than Count");
        Require(values.Any(predicate) == (first >= 0), "Greater-than Any");
        Require(values.All(predicate) == (count == values.Count()), "Greater-than All");
        Require(EqualityComparer<T>.Default.Equals(values.FirstOrDefault(predicate), first < 0 ? default : values.ElementAt(first)),
            "Greater-than FirstOrDefault");
    }

    private static void CheckDecimalSequenceEqual(bool expectSoa)
    {
        LinqRow2[] first = MakeRows<LinqRow2>(129, expectSoa);
        LinqRow2[] second = MakeRows<LinqRow2>(129, expectSoa);
        first[^1].Tax = 1.0m;
        second[^1].Tax = 1.00m;
        Require(first.SequenceEqual(second), "SequenceEqual must compare the decimal value");
        second[^1].Tax = 1.01m;
        Require(!first.SequenceEqual(second), "SequenceEqual must report a different decimal value");
    }

    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct PaddedSequenceRow : IEquatable<PaddedSequenceRow>
    {
        internal int Id;
        [SoaPrototype.Soa] internal long Cost;
        [SoaPrototype.Soa] internal long Offset;
        [SoaPrototype.Soa] internal int Units;

        public readonly bool Equals(PaddedSequenceRow other) =>
            Id == other.Id && Cost == other.Cost && Offset == other.Offset && Units == other.Units;
        public override readonly bool Equals(object? other) => other is PaddedSequenceRow row && Equals(row);
        public override readonly int GetHashCode() => HashCode.Combine(Id, Cost, Offset, Units);
    }

    private static void CheckPaddedSequenceEqual(bool expectSoa)
    {
        var rows = new PaddedSequenceRow[129];
        var list = new List<PaddedSequenceRow>(143);
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = new PaddedSequenceRow { Id = i, Cost = i * 8, Offset = 17 - i, Units = i + 1 };
            list.Add(rows[i]);
        }

        bool isSoa = false;
        try
        {
            _ = MemoryMarshal.GetArrayDataReference(rows);
        }
        catch (PlatformNotSupportedException)
        {
            isSoa = true;
        }
        Require(isSoa == expectSoa, "Padded SequenceEqual row layout");
        Require(rows.SequenceEqual(list) && list.SequenceEqual(rows), "SequenceEqual with padding and different capacities");
        rows[^1].Units++;
        Require(!rows.SequenceEqual(list), "SequenceEqual must compare the last field of a padded row");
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

    private sealed class SequenceComparer<T>(int rejectAt = -1) : IEqualityComparer<T>
        where T : struct, ILinqRow<T>
    {
        public int Calls { get; private set; }

        public bool Equals(T left, T right)
        {
            int index = Calls++;
            Require(left.Values.Id == index && right.Values.Id == index, "SequenceEqual comparison order");
            return index != rejectAt;
        }

        public int GetHashCode(T value) => throw new InvalidOperationException("Unexpected hashing");
    }

    private static void CheckSequenceEqual<T>(IEnumerable<T> first, T[] array, List<T> list)
        where T : struct, ILinqRow<T>
    {
        var comparer = new SequenceComparer<T>();
        Require(first.SequenceEqual(list, comparer) && comparer.Calls == array.Length,
            "SequenceEqual custom comparer must visit each pair");
        comparer = new SequenceComparer<T>();
        Require(first.SequenceEqual(array, comparer) && comparer.Calls == array.Length,
            "SequenceEqual custom comparer must support array and list sources");

        comparer = new SequenceComparer<T>(rejectAt: 0);
        Require(first.SequenceEqual(first, comparer) == (array.Length == 0) &&
            comparer.Calls == Math.Min(array.Length, 1), "SequenceEqual must use the comparer even on the same source");

        comparer = new SequenceComparer<T>();
        var shorter = new List<T>(array.Take(Math.Max(0, array.Length - 1)));
        Require(first.SequenceEqual(shorter, comparer) == (array.Length == 0) && comparer.Calls == 0,
            "SequenceEqual with different lengths must skip comparisons");
    }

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
            CheckSequenceEqual(source, array, list);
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
            CheckPredicatesAndContains(source, expected, name);
            var changed = new List<T>(list) { [count - 1] = T.Create(1000) };
            Require(!source.SequenceEqual(changed), $"{name}: unequal final row");
        }

        if (array.Length > 1)
        {
            ReadOnlySpan<T> slice = array.AsSpan(1);
            Require(slice.IndexOf(array[^1], null) == array.Length - 2, "SoA slice IndexOf with comparer");
        }
    }

    private static void CheckPredicatesAndContains<T>(IEnumerable<T> source, LinqValues[] expected, string name)
        where T : struct, ILinqRow<T>
    {
        int seen = 0;
        int count = source.Count(row =>
        {
            Require(row.Values == expected[seen++], $"{name}: Count predicate order");
            return true;
        });
        Require(count == expected.Length && seen == expected.Length, $"{name}: Count predicate calls");

        int stop = expected.Length / 2;
        seen = 0;
        bool all = source.All(row =>
        {
            Require(row.Values == expected[seen], $"{name}: All predicate order");
            return seen++ < stop;
        });
        Require(!all && seen == stop + 1, $"{name}: All short circuit");

        T probe = T.Create(1000);
        seen = 0;
        var comparer = EqualityComparer<T>.Create((row, value) =>
        {
            Require(row.Values == expected[seen] && value.Equals(probe), $"{name}: Contains comparer arguments");
            return seen++ == stop;
        });
        Require(source.Contains(probe, comparer) && seen == stop + 1, $"{name}: Contains short circuit");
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
