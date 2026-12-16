using System;
using System.Runtime.CompilerServices;

namespace SoaPrototype
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class SoaAttribute : Attribute;
}

internal struct Ticket
{
    public long Id;
    public DateTime Date;
    public int From;
    public int To;
    [SoaPrototype.Soa]
    public long Cost;
    [SoaPrototype.Soa]
    public decimal Tax;
}

internal static class SoaRowRefSmoke
{
    private static int captures;

    public static int Main(string[] args)
    {
        var initial = new Ticket { Id = 2, Date = new DateTime(2025, 1, 13), From = 3, To = 8, Cost = 11, Tax = 0.25m };
        var replacement = new Ticket { Id = 37, Date = new DateTime(2025, 2, 20), From = 7, To = 19, Cost = 23, Tax = 0.75m };
        var rows = new Ticket[3];
        rows[1] = initial;
        ObserveAlias(rows, 1, replacement, out Ticket observed);
        Ticket changed = rows[1];
        if (observed.Id != 37 || observed.Date != replacement.Date || observed.From != 7 || observed.To != 19 ||
            observed.Cost != 23 || observed.Tax != 0.75m || changed.Id != 55 || changed.Cost != 82 ||
            changed.Date != replacement.Date || changed.From != 7 || changed.To != 19 || changed.Tax != 0.75m ||
            rows[0].Cost != 0 || rows[2].Cost != 0)
            return 1;

        if (captures != 1)
            return 2;

        var flow = new Ticket[3];
        flow[0] = initial;
        flow[1] = replacement;
        if (FollowBranches(flow, leaveFirst: true) != initial.Cost + 4 ||
            FollowBranches(flow, leaveFirst: false) != replacement.Cost + 4 ||
            flow[0].Cost != initial.Cost + 4 || flow[1].Cost != replacement.Cost + 4)
            return 11;

#if SOA_REF_ACCESSORS
        if (ForwardThroughAccessors(flow, second: true) != replacement.Cost + 29 ||
            flow[1].Cost != replacement.Cost + 27 || flow[1].Id != replacement.Id + 200)
            return 12;
#endif

        WriteTwoFields(rows, 2, 47);
        ReadTwoFields(rows, 2, out long sum);
        if (sum != 94 || rows[2].Id != 47 || rows[2].Cost != 47 || rows[2].Tax != 0)
            return 11;

        try
        {
            ObserveAlias(rows, 3, replacement, out _);
            return 3;
        }
        catch (IndexOutOfRangeException)
        {
            if (captures != 1)
                return 4;
        }

        try
        {
            ObserveAlias(null!, 0, replacement, out _);
            return 5;
        }
        catch (NullReferenceException)
        {
            if (captures != 1)
                return 6;
        }

        if (args.Length != 0 && args[0] == "expect-aos")
        {
            ReturnRef(rows, 1).Cost = 100;
            PassRef(rows, 1);
            return rows[1].Cost == 101 ? 0 : 7;
        }

        try
        {
            ReturnRef(rows, 1).Cost = 100;
            return 8;
        }
        catch (PlatformNotSupportedException)
        {
        }

        try
        {
            PassRef(rows, 1);
            return 9;
        }
        catch (PlatformNotSupportedException)
        {
            return rows[1].Cost == 82 ? 0 : 10;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ObserveAlias(Ticket[] rows, int index, Ticket replacement, out Ticket observed)
    {
        ref Ticket row = ref rows[index];
        Capture();
        rows[index] = replacement;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        observed = row;
        ref long cost = ref row.Cost;
        cost = 71;
        replacement.Cost = cost + 11;
        row = replacement;
        long id = 55;
        row.Id = id;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Capture() => captures++;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long FollowBranches(Ticket[] rows, bool leaveFirst)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (!leaveFirst)
        {
            row = ref rows[1];
            ObserveFlow();
        }

        for (int i = 0; i < 4; i++)
        {
            if (i == 2)
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            row.Cost++;
        }

        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ObserveFlow() => GC.KeepAlive(null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ForwardThroughAccessors(Ticket[] rows, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        long before = ReadCost(ref row);
        ref long field = ref CostReference(ref Forward(ref row));
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Ticket copy = ReadRow(ref Forward(ref Forward(ref row)));
        copy.Id += 200;
        copy.Cost = before + 25;
        WriteRow(ref row, copy);
        long observed = field;
        long adjusted = observed - 2;
        WriteCost(ref Forward(ref row), adjusted);
        return field + 2;
    }

    private static long ReadCost(ref Ticket row) => row.Cost;
    private static ref long CostReference(ref Ticket row) => ref row.Cost;
    private static ref Ticket Forward(ref Ticket row) => ref row;
    private static Ticket ReadRow(ref Ticket row) => row;
    private static void WriteCost(ref Ticket row, long cost) => row.Cost = cost;
    private static void WriteRow(ref Ticket row, Ticket value) => row = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteTwoFields(Ticket[] rows, int index, long value)
    {
        ref Ticket row = ref rows[index];
        row.Id = value;
        row.Cost = value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadTwoFields(Ticket[] rows, int index, out long sum)
    {
        ref Ticket row = ref rows[index];
        sum = row.Id + row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ReturnRef(Ticket[] rows, int index)
    {
        ref Ticket row = ref rows[index];
        GC.KeepAlive(row.Id);
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PassRef(Ticket[] rows, int index)
    {
        ref Ticket row = ref rows[index];
        GC.KeepAlive(row.Id);
        Mutate(ref row);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Mutate(ref Ticket row) => row.Cost++;
}
