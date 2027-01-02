using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoaPrototype
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class SoaAttribute : Attribute;

}

internal interface IFareRow
{
    long Fare { get; }
    Ticket AddFare(long amount);
}

internal struct Ticket : IFareRow
{
    public long Id;
    public DateTime Date;
    public int From;
    public int To;
    [SoaPrototype.Soa]
    public long Cost;
    [SoaPrototype.Soa]
    public decimal Tax;

    public readonly long Fare => Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public Ticket AddFare(long amount)
    {
        Cost += amount;
        Id++;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return this;
    }

    [System.Diagnostics.CodeAnalysis.UnscopedRef]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ref long GetFareRef() => ref Cost;
}

internal struct SmallTicket
{
    [SoaPrototype.Soa]
    public long Cost;
}

internal sealed class TicketHolder
{
    public Ticket Value;
    public SmallTicket Small;
}

internal ref struct TicketRefField
{
    internal ref Ticket Row;
}

internal ref struct GenericRefField<T>
{
    internal ref T Row;
}

internal static class CrossTypeSoaRefCalls
{
    internal static void Mutate(ref Ticket row)
    {
        row.Cost += 17;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Id += 4;
    }

    internal static ref Ticket Forward(ref Ticket row) => ref row;
}

internal interface IVirtualRowRef
{
    ref Ticket Update(ref Ticket row);
}

internal sealed class FinalRowRefReceiver : IVirtualRowRef
{
    private readonly long delta;
    public int Calls;

    public FinalRowRefReceiver(long delta) => this.delta = delta;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public ref Ticket Update(ref Ticket row)
    {
        Calls++;
        row.Cost += delta;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ref row;
    }
}

internal abstract class PolymorphicRowRef : IVirtualRowRef
{
    public int Calls;
    public abstract ref Ticket Update(ref Ticket row);
    public virtual ref Ticket UpdateWithDelta(ref Ticket row, int delta)
    {
        row.Cost += delta;
        return ref row;
    }
    public ref Ticket UpdateNonVirtual(ref Ticket row, int delta)
    {
        row.Cost += delta * 3;
        return ref row;
    }
    public virtual void Touch(ref Ticket row) => Update(ref row);
    public virtual Ticket Snapshot(ref Ticket row) => Update(ref row);
    public virtual ref Ticket SelectForReflection(ref Ticket row, Ticket[] rows) => ref rows[0];
}

internal sealed class AddingRowRef : PolymorphicRowRef
{
    public override ref Ticket SelectForReflection(ref Ticket row, Ticket[] rows) => ref rows[1];

    public override ref Ticket UpdateWithDelta(ref Ticket row, int delta)
    {
        row.Cost += delta * 2;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override ref Ticket Update(ref Ticket row)
    {
        Calls++;
        row.Cost += 5;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ref row;
    }
}

internal sealed class SubtractingRowRef : PolymorphicRowRef
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public override ref Ticket Update(ref Ticket row)
    {
        Calls++;
        row.Cost -= 3;
        return ref row;
    }
}

internal sealed class UnsupportedRowRef : PolymorphicRowRef
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.Synchronized)]
    public override ref Ticket Update(ref Ticket row)
    {
        Calls++;
        row.Cost = 0;
        return ref row;
    }
}

internal static class SoaRowRefSmoke
{
    private static int captures;
    private static int bridgeCallbacks;
    private static Ticket[] bridgeOtherRows = null;
    private static int ehFinallyCalls;
    private static bool throwFromFinally = false;
    private static int computedArgumentCalls;
    private static int swaps;

    public static int Main(string[] args)
    {
        CheckReferenceInSmallArray();
        var initial = new Ticket { Id = 2, Date = new DateTime(2025, 1, 13), From = 3, To = 8, Cost = 11, Tax = 0.25m };
        CheckReflectionRowRefs(initial);
        CheckInstanceMemberRefs(initial);
        CheckMixedRefLoops(initial);
        CheckVirtualRefLoopCache(initial);
        CheckInPlaceSort(args.Length == 0);
        CheckSortOverloads();
        CheckSoaAttributeValidation(args.Length == 0);
        CheckCoreLibSpan(args.Length == 0);
        CheckArrayDataViews(args.Length == 0);
        CheckArrayAndListCopy();
        CheckRangesAndPrefixes();
        CheckVolatileFields();
        CheckMutableBinarySearch();
        CheckListFind();
        CheckArrayInitialize();
        if (args.Length == 0)
            CheckColumnMetadata();
#if SOA_STRIDED_ACCESS
        CheckMetadataStrides();
#endif
#if SOA_MANAGED_CALLI
        CheckManagedFunctionPointers(initial);
#endif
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

        if (CallAcrossFrame(flow, second: true) != replacement.Cost + 43 ||
            flow[1].Cost != replacement.Cost + 43 || flow[1].Id != replacement.Id + 203 ||
            bridgeCallbacks != 1)
            return 13;

        try
        {
            CallAcrossFrame([], second: false);
            return 14;
        }
        catch (IndexOutOfRangeException)
        {
        }
        if (bridgeCallbacks != 1)
            return 15;

        try
        {
            CallAcrossFrame(null!, second: false);
            return 16;
        }
        catch (NullReferenceException)
        {
            if (bridgeCallbacks != 1)
                return 17;
        }

        try
        {
            var other = new Ticket[2];
            other[0] = initial;
            other[1] = replacement;
            bridgeOtherRows = other;
            long previous = flow[0].Cost;
            if (CallAcrossFrame(flow, second: false) != replacement.Cost + 3 ||
                flow[0].Cost != previous + 13 || other[0].Cost != initial.Cost ||
                other[1].Cost != replacement.Cost + 3)
                return 18;
        }
        finally
        {
            bridgeOtherRows = null;
        }

        if (CallWithOrdinaryRef(initial, twice: true) != initial.Cost + 26)
            return 19;

        var cross = new Ticket[2];
        cross[1] = replacement;
        if (CallAcrossTypes(cross, second: true) != replacement.Cost + 18 ||
            cross[1].Cost != replacement.Cost + 18 || cross[1].Id != replacement.Id + 4)
            return 20;

        if (CallGeneric(cross, second: true) != replacement.Cost + 20 ||
            cross[1].Cost != replacement.Cost + 20 || cross[1].Id != replacement.Id + 4)
            return 21;

        var small = new SmallTicket[2];
        small[1] = new SmallTicket { Cost = 110 };
        if (CallSmallGeneric(small, second: true) != 113 || small[1].Cost != 113)
            return 22;

        var receiver = new FinalRowRefReceiver(41);
        if (CallFinalVirtual(cross, receiver, second: true) != replacement.Cost + 62 ||
            cross[1].Cost != replacement.Cost + 62 || receiver.Calls != 1)
            return 23;

        try
        {
            CallFinalVirtual(cross, null!, second: true);
            return 24;
        }
        catch (NullReferenceException)
        {
            if (cross[1].Cost != replacement.Cost + 62 || receiver.Calls != 1)
                return 25;
        }

        PolymorphicRowRef add = new AddingRowRef();
        PolymorphicRowRef subtract = new SubtractingRowRef();
        if (CallRuntimeVirtual(cross, add, second: true) != replacement.Cost + 68 ||
            CallRuntimeVirtual(cross, subtract, second: true) != replacement.Cost + 66 ||
            CallRuntimeInterface(cross, add, second: true) != replacement.Cost + 72 ||
            cross[1].Cost != replacement.Cost + 72 || add.Calls != 2 || subtract.Calls != 1)
            return 26;

        try
        {
            CallRuntimeVirtual(cross, null!, second: true);
            return 27;
        }
        catch (NullReferenceException)
        {
            if (cross[1].Cost != replacement.Cost + 72)
                return 28;
        }

        if (args.Length == 0)
        {
            var unsupported = new UnsupportedRowRef();
            try
            {
                CallRuntimeVirtual(cross, unsupported, second: true);
                return 29;
            }
            catch (PlatformNotSupportedException)
            {
                if (unsupported.Calls != 0 || cross[1].Cost != replacement.Cost + 72)
                    return 30;
            }
        }

        OrdinaryMutation ordinary = add.Update;
        Ticket standalone = replacement;
        ref Ticket ordinaryResult = ref ordinary(ref standalone);
        ordinaryResult.Cost++;
        if (standalone.Cost != replacement.Cost + 6 || add.Calls != 3)
            return 31;

        OrdinaryMutation first = AddThroughDelegate;
        OrdinaryMutation second = SubtractThroughDelegate;
        Ticket[] delegateRows = [initial];
        var delegateHolder = new TicketHolder { Value = initial };
        if (CallMixedDelegate(delegateRows, delegateHolder, first, false) != initial.Cost + 10 ||
            CallMixedDelegate(delegateRows, delegateHolder, second, true) != initial.Cost - 3 ||
            CallMixedDelegate(delegateRows, delegateHolder, first, true) != initial.Cost + 7 ||
            CallMixedDelegate(delegateRows, delegateHolder, first + second, false) != initial.Cost + 16 ||
            delegateHolder.Value.Cost != initial.Cost + 16 || delegateRows[0].Cost != initial.Cost + 7)
            return 74;
        if (CallSoaDelegate(cross, first, second: true) != replacement.Cost + 82 ||
            CallSoaDelegate(cross, second, second: true) != replacement.Cost + 79 ||
            CallSoaDelegate(cross, first, second: true) != replacement.Cost + 89 ||
            cross[1].Cost != replacement.Cost + 89)
            return 32;
        Ticket[] closedRows = [initial, replacement];
        var closedA = new FinalRowRefReceiver(17);
        var closedB = new FinalRowRefReceiver(29);
        if (CallSoaDelegate(closedRows, closedA.Update, second: true) != replacement.Cost + 18 ||
            CallSoaDelegate(closedRows, closedB.Update, second: true) != replacement.Cost + 48 ||
            CallSoaDelegate(closedRows, closedA.Update, second: true) != replacement.Cost + 66 ||
            closedA.Calls != 2 || closedB.Calls != 1)
            return 81;
        OrdinaryMutation closedTarget = closedB.Update;
        if (CallSoaDelegate(closedRows, first + closedTarget + second, second: true) != replacement.Cost + 101 ||
            closedB.Calls != 2)
            return 82;
        multicastOtherRows = [initial];
        OrdinaryMutation returnOther = ReturnOtherThroughDelegate;
        if (CallSoaDelegate(closedRows, first + returnOther, second: true) != initial.Cost + 1 ||
            closedRows[1].Cost != replacement.Cost + 112 || multicastOtherRows[0].Cost != initial.Cost + 1)
            return 83;
        RunPairMulticast(initial);
        RunValueMulticast(initial);
        OrdinaryMutation throwFromDelegate = ThrowThroughDelegate;
        try
        {
            CallSoaDelegate(closedRows, first + throwFromDelegate + closedTarget, second: true);
            return 84;
        }
        catch (FormatException)
        {
            if (closedRows[1].Cost != replacement.Cost + 121 || closedB.Calls != 2)
                return 85;
        }
        var boundMethod = typeof(SoaRowRefSmoke).GetMethod(nameof(ClosedStaticThroughDelegate))!;
        var bound = (OrdinaryMutation)Delegate.CreateDelegate(typeof(OrdinaryMutation), closedA, boundMethod);
        var boundNull = (OrdinaryMutation)Delegate.CreateDelegate(typeof(OrdinaryMutation), null, boundMethod);
        if (CallSoaDelegate(closedRows, bound + boundNull, second: true) != replacement.Cost + 126 ||
            closedA.Calls != 3)
            return 86;
        var openState = (OpenStateMutation)boundMethod.CreateDelegate(typeof(OpenStateMutation));
        Ticket[] openStateRows = [initial];
        if (CallOpenState(openState, new FinalRowRefReceiver(0), openStateRows) != initial.Cost + 3)
            throw new Exception("Open static delegate lost its explicit state argument");
        var openMethod = typeof(FinalRowRefReceiver).GetMethod(nameof(FinalRowRefReceiver.Update))!;
        var openInstance = (OpenMutation)openMethod.CreateDelegate(typeof(OpenMutation));
        if (CallOpenInstance(openInstance, closedA, closedRows) != initial.Cost + 17 ||
            CallOpenInstance(openInstance, closedB, closedRows) != initial.Cost + 46 ||
            closedA.Calls != 4 || closedB.Calls != 3)
            return 87;
        CheckOpenVirtualDelegates(initial, args.Length == 0);
        Ticket[] ordinaryDelegateResults = [initial];
        VoidMutation increment = IncrementThroughDelegate;
        VoidMutation twice = DoubleThroughDelegate;
        CallVoidDelegate(increment + twice, ordinaryDelegateResults);
        if (ordinaryDelegateResults[0].Cost != (initial.Cost + 1) * 2)
            return 92;
        SnapshotMutation snapshot = SnapshotThroughDelegate;
        Ticket beforeLast = CallSnapshotDelegate(snapshot + snapshot, ordinaryDelegateResults);
        if (beforeLast.Cost != (initial.Cost + 1) * 2 + 3 ||
            ordinaryDelegateResults[0].Cost != beforeLast.Cost + 3)
            return 93;
        try
        {
            CallSoaDelegate(cross, null!, second: true);
            return 35;
        }
        catch (NullReferenceException)
        {
            if (cross[1].Cost != replacement.Cost + 89)
                return 36;
        }
        if (args.Length == 0)
        {
            OrdinaryMutation unsupported = new UnsupportedRowRef().Update;
            foreach (OrdinaryMutation rejected in new[] { first + unsupported, ordinary + unsupported })
            {
                try
                {
                    CallSoaDelegate(cross, rejected, second: true);
                    return 33;
                }
                catch (PlatformNotSupportedException)
                {
                    if (cross[1].Cost != replacement.Cost + 89 || add.Calls != 3)
                        return 34;
                }
            }
        }

        var valueRows = new Ticket[2];
        valueRows[1] = replacement;
        if (!CallWithValueResults(valueRows, second: true, replacement) ||
            valueRows[1].Cost != replacement.Cost + 8 || valueRows[1].Id != replacement.Id)
            return 37;

        var ehRows = new Ticket[2];
        ehRows[0] = initial;
        ehRows[1] = replacement;
        var invalidTarget = new Ticket[1];
        throwFromFinally = true;
        if (CallWithHandlers(ehRows, invalidTarget) != replacement.Cost + 8 ||
            ehRows[1].Cost != replacement.Cost + 8 || ehRows[1].Id != replacement.Id + 3 ||
            ehRows[0].Cost != initial.Cost || invalidTarget[0].Cost != 0 || ehFinallyCalls != 2)
            return 38;

        var argumentRows = new Ticket[2];
        argumentRows[0] = initial;
        argumentRows[1] = replacement;
        if (CallWithOrdinaryArgument(argumentRows, second: true, 101, 28) != 130 ||
            argumentRows[0].Cost != initial.Cost || argumentRows[1].Cost != 130)
            return 39;

        if (CallWithComputedArgument(argumentRows, second: true, fail: false) != replacement.Id + 7 ||
            CallWithComputedArgument(argumentRows, second: true, fail: true) != replacement.Id + 10 ||
            argumentRows[0].Cost != initial.Cost || argumentRows[1].Id != replacement.Id + 4 ||
            computedArgumentCalls != 2)
            return 40;

        var left = new Ticket[2];
        var right = new Ticket[2];
        left[0] = initial;
        left[1] = replacement;
        right[0] = replacement;
        right[1] = initial;
        if (CallWithTwoRefs(left, 0, right, 0, reselect: false) != initial.Cost + replacement.Cost ||
            !Matches(left[0], replacement) || !Matches(right[0], initial) || swaps != 1)
            return 41;

        left[1] = initial;
        if (CallWithTwoRefs(left, 0, left, 1, reselect: false) != initial.Cost + replacement.Cost ||
            !Matches(left[0], initial) || !Matches(left[1], replacement) || swaps != 2)
            return 42;

        if (CallWithTwoRefs(left, 0, left, 0, reselect: true) != 2 * replacement.Cost ||
            !Matches(left[1], replacement) || swaps != 3)
            return 43;

        try
        {
            CallWithTwoRefs(left, 0, right, right.Length, reselect: false);
            return 44;
        }
        catch (IndexOutOfRangeException)
        {
            if (!Matches(left[0], initial) || !Matches(right[0], initial) || swaps != 3)
                return 45;
        }
        foreach (bool reverse in new[] { false, true })
        {
            left[0] = initial;
            var holder = new TicketHolder { Value = replacement };
            int before = swaps;
            CallWithMixedRefs(left, holder, reverse, index: 0);
            if (!Matches(left[0], replacement) || !Matches(holder.Value, initial) || swaps != before + 1)
                return 46;
            try
            {
                CallWithMixedRefs(left, holder, reverse, index: left.Length);
                return 47;
            }
            catch (IndexOutOfRangeException)
            {
                if (!Matches(left[0], replacement) || !Matches(holder.Value, initial) || swaps != before + 1)
                    return 54;
            }
        }
        foreach (bool leftArray in new[] { false, true })
        {
            foreach (bool rightArray in new[] { false, true })
            {
                left[0] = initial;
                right[0] = replacement;
                var a = new TicketHolder { Value = initial };
                var b = new TicketHolder { Value = replacement };
                CallWithTwoMixedRefs(left, a, leftArray, right, b, rightArray, rightIndex: 0);
                if (!Matches(left[0], leftArray ? replacement : initial) ||
                    !Matches(right[0], rightArray ? initial : replacement) ||
                    !Matches(a.Value, leftArray ? initial : replacement) ||
                    !Matches(b.Value, rightArray ? replacement : initial))
                    return 55;
            }
        }
        var firstHolder = new TicketHolder { Value = initial };
        var secondHolder = new TicketHolder { Value = replacement };
        int previousSwaps = swaps;
        try
        {
            CallWithTwoMixedRefs(left, firstHolder, false, right, secondHolder, true, rightIndex: right.Length);
            return 56;
        }
        catch (IndexOutOfRangeException)
        {
            if (swaps != previousSwaps || !Matches(firstHolder.Value, initial))
                return 57;
        }
#endif
        foreach (bool leftArray in new[] { false, true })
        {
            foreach (bool rightArray in new[] { false, true })
            {
                foreach (bool chooseLeft in new[] { false, true })
                {
                    Ticket firstCandidate = initial;
                    Ticket secondCandidate = replacement;
                    secondCandidate.Cost = firstCandidate.Cost + (chooseLeft ? 1 : -1);
                    Ticket secondOriginal = secondCandidate;
                    Ticket[] a = [firstCandidate];
                    Ticket[] b = [secondCandidate];
                    var aHolder = new TicketHolder { Value = firstCandidate };
                    var bHolder = new TicketHolder { Value = secondCandidate };
                    try
                    {
                        if (ChangeSelectedRow(a, aHolder, leftArray, b, bHolder, rightArray) != (chooseLeft ? firstCandidate.Id : secondCandidate.Id))
                            return 69;
                    }
                    catch (PlatformNotSupportedException)
                    {
                        return 71;
                    }
                    catch (InvalidProgramException)
                    {
                        return 72;
                    }
                    if (chooseLeft)
                        firstCandidate.Cost += 100;
                    else
                        secondCandidate.Cost += 100;
                    if (!Matches(a[0], leftArray ? firstCandidate : initial) ||
                        !Matches(aHolder.Value, leftArray ? initial : firstCandidate) ||
                        !Matches(b[0], rightArray ? secondCandidate : secondOriginal) ||
                        !Matches(bHolder.Value, rightArray ? secondOriginal : secondCandidate))
                        return 70;
                }
            }
        }
        Ticket[] pureLeft = [initial];
        Ticket[] pureRight = [replacement];
        ChangeSelectedArrayRow(pureLeft, pureRight);
        if (pureLeft[0].Cost != initial.Cost + 100 || !Matches(pureRight[0], replacement))
            return 73;
        Ticket[] sharedGenericRows = [initial];
        if (CallSharedGeneric(sharedGenericRows) != initial.Cost * 2 + 12 ||
            sharedGenericRows[0].Cost != initial.Cost + 9)
            return 88;
        try
        {
            if (CallFromSharedGeneric<string>(sharedGenericRows) != initial.Cost + 12 ||
                CallFromSharedGeneric<object>(sharedGenericRows) != initial.Cost + 18 ||
                sharedGenericRows[0].Cost != initial.Cost + 18)
                return 89;
        }
        catch (PlatformNotSupportedException)
        {
            return 90;
        }
        if (CallSharedRefResult<string>(sharedGenericRows) != initial.Cost + 22 ||
            CallSharedRefResult<object>(sharedGenericRows) != initial.Cost + 29 ||
            sharedGenericRows[0].Cost != initial.Cost + 29)
            return 91;
        for (int mask = 0; mask < 4; mask++)
        {
            Ticket[] sharedListRows = [initial];
            SmallTicket[] sharedListSmall = [new SmallTicket { Cost = 50 }];
            var holder = new TicketHolder { Value = initial, Small = new SmallTicket { Cost = 50 } };
            if (CallSharedList<string>(sharedListRows, sharedListSmall, holder, mask) != initial.Cost + 3 ||
                CallSharedList<object>(sharedListRows, sharedListSmall, holder, mask) != initial.Cost + 9 ||
                sharedListRows[0].Cost != initial.Cost + ((mask & 1) != 0 ? 9 : 0) ||
                holder.Value.Cost != initial.Cost + ((mask & 1) == 0 ? 9 : 0) ||
                sharedListRows[0].From != initial.From + ((mask & 1) != 0 ? 2 : 0) ||
                holder.Value.From != initial.From + ((mask & 1) == 0 ? 2 : 0) ||
                sharedListSmall[0].Cost != 50 + ((mask & 2) != 0 ? 16 : 0) ||
                holder.Small.Cost != 50 + ((mask & 2) == 0 ? 16 : 0))
                throw new Exception("Shared generic argument list lost an alias");
        }
        foreach (bool useArray in new[] { false, true })
        {
            Ticket[] mixedGenericRows = [initial];
            var mixedGenericHolder = new TicketHolder { Value = initial };
            if (CallMixedFromSharedGeneric<string>(mixedGenericRows, mixedGenericHolder, useArray) != initial.Cost * 2 + 10 ||
                CallMixedFromSharedGeneric<object>(mixedGenericRows, mixedGenericHolder, useArray) != initial.Cost * 2 + 33 ||
                mixedGenericRows[0].Cost != initial.Cost + (useArray ? 20 : 0) ||
                mixedGenericHolder.Value.Cost != initial.Cost + (useArray ? 0 : 20))
                throw new Exception("Shared generic call lost its selected ref");
            Ticket[] orderedRows = [initial];
            var orderedHolder = new TicketHolder { Value = initial };
            if (CallWithLeadingValue(orderedRows, orderedHolder, useArray) != initial.Cost + 11 ||
                orderedRows[0].Cost != initial.Cost + (useArray ? 11 : 0) ||
                orderedHolder.Value.Cost != initial.Cost + (useArray ? 0 : 11))
                return 76;
        }
        Ticket[] leadingValueRows = [initial];
        int initialLeadingValueCount = leadingValueCount;
        try
        {
            CallArrayWithLeadingValue(leadingValueRows, leadingValueRows.Length);
            return 77;
        }
        catch (IndexOutOfRangeException)
        {
            if (leadingValueCount != initialLeadingValueCount + 1 || !Matches(leadingValueRows[0], initial))
                return 78;
        }
        for (int mask = 0; mask < 8; mask++)
        {
            Ticket[] fullRows = [initial, replacement];
            SmallTicket[] smallRows = [new SmallTicket { Cost = 17 }];
            var leftHolder = new TicketHolder { Value = initial };
            var rightHolder = new TicketHolder { Value = replacement, Small = new SmallTicket { Cost = 17 } };
            long total = CallWithArgumentList(fullRows, smallRows, leftHolder, rightHolder, mask);
            if (total != initial.Cost + replacement.Cost + 17 + 37 ||
                fullRows[0].Cost != initial.Cost + ((mask & 1) != 0 ? 11 : 0) ||
                leftHolder.Value.Cost != initial.Cost + ((mask & 1) == 0 ? 11 : 0) ||
                smallRows[0].Cost != 17 + ((mask & 2) != 0 ? 18 : 0) ||
                rightHolder.Small.Cost != 17 + ((mask & 2) == 0 ? 18 : 0) ||
                fullRows[1].Cost != replacement.Cost + ((mask & 4) != 0 ? 13 : 0) ||
                rightHolder.Value.Cost != replacement.Cost + ((mask & 4) == 0 ? 13 : 0))
                return 79;
        }
        Ticket[] virtualListRows = [initial];
        SmallTicket[] virtualListSmall = [new SmallTicket { Cost = 30 }];
        if (CallVirtualArgumentList(new FirstListReceiver(), virtualListRows, virtualListSmall) != initial.Cost + 7 ||
            CallVirtualArgumentList(new SecondListReceiver(), virtualListRows, virtualListSmall) != 37 ||
            virtualListRows[0].Cost != initial.Cost + 7 || virtualListSmall[0].Cost != 37)
            return 80;
        foreach (bool useLeftArray in new[] { false, true })
        {
            foreach (bool useRightArray in new[] { false, true })
            {
                Ticket[] full = [initial];
                SmallTicket[] compactRows = [new SmallTicket { Cost = 17 }];
                var holder = new TicketHolder { Value = initial, Small = new SmallTicket { Cost = 17 } };
                ChangeDifferentRows(full, compactRows, holder, useLeftArray, useRightArray);
                if (full[0].Cost != initial.Cost + (useLeftArray ? 22 : 0) ||
                    holder.Value.Cost != initial.Cost + (useLeftArray ? 0 : 22) ||
                    compactRows[0].Cost != (useRightArray ? 20 : 17) ||
                    holder.Small.Cost != (useRightArray ? 17 : 20))
                    return 75;
                Ticket[] virtualPair = [initial, initial];
                var leftHolder = new TicketHolder { Value = initial };
                var rightHolder = new TicketHolder { Value = initial };
                foreach (bool interfaceCall in new[] { false, true })
                {
                    CallVirtualRefPair(new FirstListReceiver(), virtualPair, leftHolder, rightHolder,
                                       useLeftArray, useRightArray, interfaceCall);
                    CallVirtualRefPair(new SecondListReceiver(), virtualPair, leftHolder, rightHolder,
                                       useLeftArray, useRightArray, interfaceCall);
                }
                if (virtualPair[0].Cost != initial.Cost + (useLeftArray ? 2 : 0) ||
                    virtualPair[1].Cost != initial.Cost + (useRightArray ? 2 : 0) ||
                    leftHolder.Value.Cost != initial.Cost + (useLeftArray ? 0 : 2) ||
                    rightHolder.Value.Cost != initial.Cost + (useRightArray ? 0 : 2))
                    throw new Exception("Virtual two-ref call lost its selected alias");

                Ticket[] delegateListRows = [initial];
                SmallTicket[] delegateSmall = [new SmallTicket { Cost = 30 }];
                var delegateListHolder = new TicketHolder { Value = initial, Small = new SmallTicket { Cost = 30 } };
                var delegateReceiver = new GeneralDelegateReceiver(4);
                CallDelegateArgumentList(SelectDelegateArgument, delegateListRows, delegateSmall, delegateListHolder,
                                         useLeftArray, useRightArray);
                CallDelegateArgumentList(delegateReceiver.Select, delegateListRows, delegateSmall, delegateListHolder,
                                         useLeftArray, useRightArray);
                var boundListMethod = typeof(SoaRowRefSmoke).GetMethod(nameof(SelectBoundDelegateArgument))!;
                var boundList = (ListMutation)Delegate.CreateDelegate(typeof(ListMutation), (object)5, boundListMethod);
                var nullList = (ListMutation)Delegate.CreateDelegate(typeof(ListMutation), null, boundListMethod);
                CallDelegateArgumentList(boundList, delegateListRows, delegateSmall, delegateListHolder,
                                         useLeftArray, useRightArray);
                CallDelegateArgumentList(nullList, delegateListRows, delegateSmall, delegateListHolder,
                                         useLeftArray, useRightArray);
                ListMutation firstList = SelectDelegateArgument;
                ListMutation instanceList = delegateReceiver.Select;
                CallDelegateArgumentList(firstList + instanceList + boundList, delegateListRows, delegateSmall,
                                         delegateListHolder, useLeftArray, useRightArray);
                try
                {
                    ListMutation throwingList = ThrowListMutation;
                    CallDelegateArgumentList(firstList + throwingList + boundList, delegateListRows, delegateSmall,
                                             delegateListHolder, useLeftArray, useRightArray);
                    throw new Exception("Multicast continued after a throwing target");
                }
                catch (FormatException)
                {
                }
                if (delegateListRows[0].Cost != initial.Cost + (useLeftArray ? 42 : 0) ||
                    delegateListHolder.Value.Cost != initial.Cost + (useLeftArray ? 0 : 42) ||
                    delegateSmall[0].Cost != 30 + (useRightArray ? 5 : 0) ||
                    delegateListHolder.Small.Cost != 30 + (useRightArray ? 0 : 5))
                    throw new Exception("Three-argument delegate lost a selected alias");
                ShortListMutation shortList = SelectShortDelegateArgument;
                CallShortListMulticast(shortList + shortList, delegateListRows, delegateSmall);
                if (delegateListRows[0].Cost != initial.Cost + (useLeftArray ? 44 : 2) ||
                    delegateSmall[0].Cost != 30 + (useRightArray ? 6 : 1))
                    throw new Exception("Short multicast argument list lost its result alias");
            }
        }

        foreach (bool selectArray in new[] { false, true })
        {
            Ticket[] mixed = [initial];
            var holder = new TicketHolder { Value = initial };
            if (!Matches(UseMixed(mixed, holder, selectArray, replacement), initial))
                return 48;
            Ticket expected = replacement;
            expected.Cost += 10;
            expected.Id++;
            expected.From++;
            if (!Matches(mixed[0], selectArray ? expected : initial) ||
                !Matches(holder.Value, selectArray ? initial : expected))
                return 49;
#if SOA_REF_ACCESSORS
            if (args.Length == 0)
            {
                s_mixedReturnRows = [initial];
                s_mixedReturnHolder = new TicketHolder { Value = initial };
                if (UseMixedReturn(mixed, holder, selectArray, selectArray) != initial.Cost + 4 ||
                    s_mixedReturnRows[0].Cost != initial.Cost + (selectArray ? 4 : 0) ||
                    s_mixedReturnHolder.Value.Cost != initial.Cost + (selectArray ? 0 : 4) ||
                    !Matches(mixed[0], selectArray ? expected : initial) ||
                    !Matches(holder.Value, selectArray ? initial : expected))
                    return 50;
                if (selectArray)
                {
                    Ticket returned = initial;
                    returned.Cost += 4;
                    returned.Id += 6;
                    if (UseMixedReturn(mixed, holder, selectArray, false) != returned.Cost ||
                        !Matches(s_mixedReturnHolder.Value, returned) || !Matches(mixed[0], expected))
                        return 51;
                    if (UsePureInputMixedResult(mixed, holder, true) != returned.Cost ||
                        UsePureInputMixedResult(mixed, holder, false) != initial.Cost)
                        return 52;
                    if (UseFreshMixedResult(mixed, false) != returned.Cost + 1 ||
                        UseFreshMixedResult(mixed, true) != returned.Cost + 1 ||
                        s_mixedReturnHolder.Value.Cost != returned.Cost + 1 ||
                        s_mixedReturnRows[0].Cost != returned.Cost + 1)
                        return 53;
                    foreach (bool returnArray in new[] { false, true })
                    {
                        s_mixedReturnRows[0] = initial;
                        s_mixedReturnHolder.Value = initial;
                        if (!UseStackMixedResult(mixed, returnArray, replacement, initial))
                            return 58;
                        Ticket stackExpected = replacement;
                        stackExpected.Cost += 3;
                        if (!Matches(s_mixedReturnRows[0], returnArray ? stackExpected : initial) ||
                            !Matches(s_mixedReturnHolder.Value, returnArray ? initial : stackExpected))
                            return 59;
                    }
                }
            }
#endif
        }

#if SOA_REF_ACCESSORS
        foreach (bool selectArray in new[] { false, true })
        {
            Ticket[] conditional = [initial];
            var holder = new TicketHolder { Value = initial };
            if (UseConditionalRef(conditional, holder, selectArray, selectArray ? 0 : 10) != initial.Cost + 5 ||
                UseConditionalRefReverse(conditional, holder, selectArray, selectArray ? 0 : 10) != initial.Cost + 10 ||
                conditional[0].Cost != initial.Cost + (selectArray ? 10 : 0) ||
                holder.Value.Cost != initial.Cost + (selectArray ? 0 : 10))
                return 65;
            if (UseConditionalRefLocal(conditional, holder, selectArray) != initial.Cost + 11)
                return 68;
            Ticket[] reassigned = [initial];
            var reassignedHolder = new TicketHolder { Value = initial };
            if (ReassignConditionalRefLocal(reassigned, reassignedHolder, selectArray) != initial.Cost * 2 + 1 ||
                reassigned[0].Cost != initial.Cost + (selectArray ? 1 : 0) ||
                reassignedHolder.Value.Cost != initial.Cost + (selectArray ? 0 : 1))
                throw new Exception("Repeated conditional ref local lost its selected alias");
            try
            {
                UseConditionalRef(conditional, holder, true, conditional.Length);
                return 66;
            }
            catch (IndexOutOfRangeException)
            {
                if (conditional[0].Cost != initial.Cost + (selectArray ? 11 : 0) ||
                    holder.Value.Cost != initial.Cost + (selectArray ? 0 : 11))
                    return 67;
            }
        }
        foreach (bool selectArray in new[] { false, true })
        {
            foreach (bool useInterface in new[] { false, true })
            {
                Ticket[] mixed = [initial];
                var holder = new TicketHolder { Value = initial };
                var adds = new AddingRowRef();
                var subtracts = new SubtractingRowRef();
                if (UseMixedVirtual(mixed, holder, selectArray, adds, useInterface) != initial.Cost + 6 ||
                    UseMixedVirtual(mixed, holder, selectArray, subtracts, useInterface) != initial.Cost + 4 ||
                    adds.Calls != 1 || subtracts.Calls != 1 ||
                    mixed[0].Cost != initial.Cost + (selectArray ? 4 : 0) ||
                    holder.Value.Cost != initial.Cost + (selectArray ? 0 : 4))
                    return 60;

                if (UseMixedExactGeneric(mixed, holder, selectArray) != initial.Cost + 5)
                    return 61;
                try
                {
                    UseMixedVirtual(mixed, holder, selectArray, null!, useInterface);
                    return 62;
                }
                catch (NullReferenceException)
                {
                }
                var unsupported = new UnsupportedRowRef();
                try
                {
                    if (UseMixedVirtual(mixed, holder, selectArray, unsupported, useInterface) != 1 ||
                        unsupported.Calls != 1 || (selectArray && args.Length == 0))
                        return 63;
                }
                catch (PlatformNotSupportedException)
                {
                    if (!selectArray || args.Length != 0 || unsupported.Calls != 0)
                        return 64;
                }
            }
        }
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

        ref Ticket returnedByGetter = ref ReturnRef(rows, 1);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        returnedByGetter.Cost = 100;
        PassRef(rows, 1);
        var getterHolder = new TicketHolder { Value = initial };
        SelectArrayGetter(rows, getterHolder, false).Cost += 5;
        SelectArrayGetter(rows, getterHolder, true).Cost += 7;
        UseRefField(rows, getterHolder);
        Ticket[] returnedHolderRows = [initial];
        var returnedHolderOrdinary = new TicketHolder { Value = initial };
        UseReturnedRefHolder(returnedHolderRows, returnedHolderOrdinary, false);
        UseReturnedRefHolder(returnedHolderRows, returnedHolderOrdinary, true);
        if (returnedHolderRows[0].Cost != initial.Cost + 4 || returnedHolderOrdinary.Value.Cost != initial.Cost + 4)
            throw new Exception("Returned ref holder did not preserve its ref field");
        Ticket[] fieldResultRows = [initial];
        SmallTicket[] smallResultRows = [new SmallTicket { Cost = initial.Cost }];
        var fieldResultHolder = new TicketHolder { Value = initial };
        UseDifferentRefResult(fieldResultRows, smallResultRows, fieldResultHolder, false);
        UseDifferentRefResult(fieldResultRows, smallResultRows, fieldResultHolder, true);
        if (fieldResultRows[0].Cost != initial.Cost + 2 || fieldResultHolder.Value.Cost != initial.Cost + 2 ||
            smallResultRows[0].Cost != initial.Cost + 6)
            throw new Exception("Calls returning different ref types lost an alias");
        Ticket[] reboundRows = [initial, initial];
        var reboundHolder = new TicketHolder { Value = initial };
        UseReboundRow(reboundRows, reboundHolder, false);
        UseReboundRow(reboundRows, reboundHolder, true);
        UseShortReboundRow(reboundRows, reboundHolder);
        if (reboundRows[0].Cost != initial.Cost || reboundRows[1].Cost != initial.Cost + 1 ||
            reboundHolder.Value.Cost != initial.Cost + 2)
            throw new Exception("Reassigning a ref parameter changed the original alias");
        CheckRefIdentity(reboundRows, reboundHolder);
        UseReadonlyIdentity(in reboundRows[1]);
        if (reboundRows[1].Cost != initial.Cost + 2)
            throw new Exception("Readonly ref conversion lost the row alias");
        return rows[1].Cost == 117 && getterHolder.Value.Cost == initial.Cost + 9 ? 0 : 10;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket UseMixed(Ticket[] rows, TicketHolder holder, bool selectArray, Ticket replacement)
    {
        ref Ticket row = ref holder.Value;
        if (selectArray)
        {
            row = ref rows[0];
            ObserveFlow();
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Ticket snapshot = row;
        ref long cost = ref row.Cost;
        row = replacement;
        cost++;
        try
        {
            row = ref rows[rows.Length];
        }
        catch (IndexOutOfRangeException)
        {
            row.Cost++;
        }
        try
        {
            TicketHolder missing = null!;
            row = ref missing.Value;
        }
        catch (NullReferenceException)
        {
            row.Cost++;
        }
        row.Id = NextMixedId(replacement.Id);
        MutateMixed(ref row);
        long loadedCost = AddAndReadMixed(ref row, NextMixedId(6));
        if (loadedCost != replacement.Cost + 10)
            throw new InvalidOperationException();
        return snapshot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MutateMixed(ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.From++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddAndReadMixed(ref Ticket row, long delta)
    {
        row.Cost += delta;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long NextMixedId(long id) => id + 1;

#if SOA_REF_ACCESSORS
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseConditionalRef(Ticket[] rows, TicketHolder holder, bool selectArray, int index)
        => ChangeAfterCollection(ref (selectArray ? ref rows[index] : ref holder.Value));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseConditionalRefReverse(Ticket[] rows, TicketHolder holder, bool selectArray, int index)
        => ChangeAfterCollection(ref (!selectArray ? ref holder.Value : ref rows[index]));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseConditionalRefLocal(Ticket[] rows, TicketHolder holder, bool selectArray)
    {
        ref Ticket row = ref (selectArray ? ref rows[0] : ref holder.Value);
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            row.Cost++;
        }
        finally
        {
            ObserveFlow();
        }
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReassignConditionalRefLocal(Ticket[] rows, TicketHolder holder, bool selectArray)
    {
        ref Ticket row = ref holder.Value;
        long before = row.Cost;
        row = ref (selectArray ? ref rows[0] : ref holder.Value);
        try
        {
            row = ref (selectArray ? ref rows[rows.Length] : ref rows[~rows.Length]);
        }
        catch (IndexOutOfRangeException)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            row.Cost++;
        }
        return before + row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ChangeAfterCollection(ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += 5;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseMixedVirtual(Ticket[] rows, TicketHolder holder, bool selectArray,
                                        PolymorphicRowRef receiver, bool useInterface)
    {
        ref Ticket row = ref holder.Value;
        if (selectArray)
        {
            row = ref rows[0];
            ObserveFlow();
        }
        if (useInterface)
            row = ref ((IVirtualRowRef)receiver).Update(ref row);
        else
            row = ref receiver.Update(ref row);
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseMixedExactGeneric(Ticket[] rows, TicketHolder holder, bool selectArray)
    {
        ref Ticket row = ref holder.Value;
        if (selectArray)
        {
            row = ref rows[0];
            ObserveFlow();
        }
        row = ref GenericForward(ref row);
        row.Cost++;
        return row.Cost;
    }

    private static Ticket[] s_mixedReturnRows = null!;
    private static TicketHolder s_mixedReturnHolder = null!;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SelectMixedReturn(ref Ticket row, bool selectArray)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (!selectArray)
            return ref s_mixedReturnHolder.Value;
        ref Ticket result = ref s_mixedReturnRows[0];
        if (row.Id == 0)
        {
            result = ref s_mixedReturnRows[1];
            ObserveFlow();
        }
        return ref result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ThrowMixedReturn(ref Ticket row)
    {
        if (row.Cost >= 0)
            throw new InvalidOperationException();
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseMixedReturn(Ticket[] rows, TicketHolder holder, bool selectArray, bool returnArray)
    {
        ref Ticket row = ref holder.Value;
        if (selectArray)
        {
            row = ref rows[0];
            ObserveFlow();
        }
        row = ref SelectMixedReturn(ref row, returnArray);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Ticket replacement = row;
        replacement.Id += 6;
        row = replacement;
        try
        {
            row = ref ThrowMixedReturn(ref row);
        }
        catch (InvalidOperationException)
        {
            row.Cost += 4;
        }
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UsePureInputMixedResult(Ticket[] rows, TicketHolder holder, bool redirect)
    {
        ref Ticket source = ref rows[0];
        if (source.Id == 0)
        {
            source = ref rows[1];
            ObserveFlow();
        }
        ref Ticket result = ref holder.Value;
        if (redirect)
        {
            bool returnArray = false;
            result = ref SelectMixedReturn(ref source, returnArray);
            ObserveFlow();
        }
        return result.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UseFreshMixedResult(Ticket[] rows, bool returnArray)
    {
        ref Ticket source = ref rows[0];
        if (source.Id == 0)
        {
            source = ref rows[1];
            ObserveFlow();
        }
        ref Ticket result = ref SelectMixedReturn(ref source, returnArray);
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
        finally
        {
            ObserveFlow();
        }
        Swap(ref result, ref result);
        result.Cost++;
        return result.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UseStackMixedResult(Ticket[] rows, bool returnArray, Ticket replacement, Ticket expected)
    {
        ref Ticket source = ref rows[0];
        if (source.Id == 0)
        {
            source = ref rows[1];
            ObserveFlow();
        }
        long cost = SelectMixedReturn(ref source, returnArray).Cost;
        Ticket snapshot = SelectMixedReturn(ref source, returnArray);
        SelectMixedReturn(ref source, returnArray) = replacement;
        long incremented = AddAndReadMixed(ref SelectMixedReturn(ref source, returnArray), 2);
        ref Ticket result = ref SelectMixedReturn(ref source, returnArray);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
        return result.Cost == incremented + 1 && cost == expected.Cost && Matches(snapshot, expected);
    }
#endif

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

    private static void CheckMixedRefLoops(Ticket initial)
    {
        Ticket ordinary = initial;
        Ticket[] rows = [initial];
        rows[0].Cost += 2;
        const int iterations = 32;

        if (SumSelectedRowCost(rows, ref ordinary, false, iterations) != initial.Cost * iterations ||
            SumSelectedRowCost(rows, ref ordinary, true, iterations) != rows[0].Cost * iterations ||
            SumSelectedRowCost(rows, ref ordinary, true, 0) != 0 ||
            SumReturnedRowCost(rows, ref ordinary, false, iterations) != initial.Cost * iterations ||
            SumReturnedRowCost(rows, ref ordinary, true, iterations) != rows[0].Cost * iterations ||
            SumRowCostsBySelection(rows, ref ordinary, [true, false, true]) != 2 * rows[0].Cost + initial.Cost ||
            SumRowCostsBySelection(null, ref ordinary, [false, false]) != 2 * initial.Cost ||
            SumAlternatingRowCost(rows, ref ordinary, iterations) != (initial.Cost + rows[0].Cost) * (iterations / 2))
        {
            throw new Exception("A loop used the wrong ABI for a mixed row reference");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumSelectedRowCost(Ticket[] rows, ref Ticket ordinary, bool useArray, int iterations)
    {
        ref Ticket row = ref ordinary;
        if (useArray)
            row = ref rows[0];

        long sum = 0;
        for (int i = 0; i < iterations; i++)
            sum += ReadLoopRowCost(ref row);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumAlternatingRowCost(Ticket[] rows, ref Ticket ordinary, int iterations)
    {
        ref Ticket row = ref ordinary;
        long sum = 0;
        for (int i = 0; i < iterations; i++)
        {
            sum += ReadLoopRowCost(ref row);
            if ((i & 1) == 0)
                row = ref rows[0];
            else
                row = ref ordinary;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadLoopRowCost(ref Ticket row) => row.Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumReturnedRowCost(Ticket[] rows, ref Ticket ordinary, bool useArray, int iterations)
    {
        ref Ticket row = ref ordinary;
        if (useArray)
            row = ref rows[0];

        long sum = 0;
        for (int i = 0; i < iterations; i++)
            sum += ForwardLoopRow(ref row).Cost;
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ForwardLoopRow(ref Ticket row) => ref row;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumRowCostsBySelection(Ticket[] rows, ref Ticket ordinary, bool[] selections)
    {
        long sum = 0;
        for (int i = 0; i < selections.Length; i++)
        {
            ref Ticket row = ref ordinary;
            if (selections[i])
                row = ref rows[0];
            sum += ReadLoopRowCost(ref row);
        }
        return sum;
    }

    private class VirtualLoopReader(long adjustment)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public virtual long Read(ref Ticket row)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            return row.Cost + adjustment;
        }
    }

    private sealed class OtherVirtualLoopReader() : VirtualLoopReader(0)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public override long Read(ref Ticket row) => 2 * row.Cost;
    }

    private static void CheckVirtualRefLoopCache(Ticket initial)
    {
        Ticket ordinary = initial;
        Ticket[] rows = [initial];
        rows[0].Cost += 2;
        var first = new VirtualLoopReader(3);
        var sameType = new VirtualLoopReader(5);
        var differentType = new OtherVirtualLoopReader();
        VirtualLoopReader[] readers = [first, first, sameType, differentType, differentType, first];

        long cost = rows[0].Cost;
        if (SumVirtualRowCosts(rows, ref ordinary, true, readers) != 8 * cost + 14 ||
            SumVirtualRowCosts(rows, ref ordinary, false, readers) != 8 * ordinary.Cost + 14 ||
            SumVirtualRowCosts(rows, ref ordinary, true, []) != 0)
        {
            throw new Exception("A mixed virtual loop reused the wrong receiver");
        }

        try
        {
            SumVirtualRowCosts(rows, ref ordinary, true, [first, first, null]);
            throw new Exception("A mixed virtual loop accepted a null receiver after a cache hit");
        }
        catch (NullReferenceException)
        {
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumVirtualRowCosts(Ticket[] rows, ref Ticket ordinary, bool useArray, VirtualLoopReader[] readers)
    {
        ref Ticket row = ref ordinary;
        if (useArray)
            row = ref rows[0];

        long sum = 0;
        for (int i = 0; i < readers.Length; i++)
            sum += readers[i].Read(ref row);
        return sum;
    }

    private static long ReadCost(ref Ticket row) => row.Cost;
    private static ref long CostReference(ref Ticket row) => ref row.Cost;
    private static ref Ticket Forward(ref Ticket row) => ref row;
    private static Ticket ReadRow(ref Ticket row) => row;
    private static void WriteCost(ref Ticket row, long cost) => row.Cost = cost;
    private static void WriteRow(ref Ticket row, Ticket value) => row = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallAcrossFrame(Ticket[] rows, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref Rewrite(ref row);
        ObserveFlow();
        row.Cost += 3;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket Rewrite(ref Ticket row)
    {
        BridgeCheckpoint();
        row.Cost += 13;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Id += 3;
        var other = bridgeOtherRows;
        if (other != null)
        {
            ref Ticket redirected = ref other[0];
            ObserveFlow();
            if (other.Length > 1)
            {
                redirected = ref other[1];
                ObserveFlow();
            }
            return ref redirected;
        }
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BridgeCheckpoint() => bridgeCallbacks++;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithOrdinaryRef(Ticket value, bool twice)
    {
        ref Ticket row = ref value;
        ObserveFlow();
        if (twice)
        {
            row = ref Rewrite(ref row);
            ObserveFlow();
        }
        row = ref Rewrite(ref row);
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallAcrossTypes(Ticket[] rows, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        CrossTypeSoaRefCalls.Mutate(ref row);
        row = ref CrossTypeSoaRefCalls.Forward(ref row);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallGeneric(Ticket[] rows, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref GenericForward(ref row);
        ObserveFlow();
        row.Cost += 2;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref T GenericForward<T>(ref T row)
    {
        if (typeof(T) != typeof(Ticket) && typeof(T) != typeof(SmallTicket))
            throw new ArgumentException();

        T saved = row;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row = saved;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallSmallGeneric(SmallTicket[] rows, bool second)
    {
        ref SmallTicket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref GenericForward(ref row);
        ObserveFlow();
        row.Cost += 3;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallFinalVirtual(Ticket[] rows, FinalRowRefReceiver receiver, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref receiver.Update(ref row);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallRuntimeVirtual(Ticket[] rows, PolymorphicRowRef receiver, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref receiver.Update(ref row);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallRuntimeInterface(Ticket[] rows, IVirtualRowRef receiver, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref receiver.Update(ref row);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    private delegate ref Ticket OrdinaryMutation(ref Ticket row);
    private delegate ref Ticket OpenMutation(FinalRowRefReceiver receiver, ref Ticket row);
    private delegate ref Ticket OpenStateMutation(object state, ref Ticket row);
    private delegate ref Ticket OpenVirtualMutation(PolymorphicRowRef receiver, ref Ticket row);
    private delegate ref Ticket OpenInterfaceMutation(IVirtualRowRef receiver, ref Ticket row);
    private delegate void OpenVirtualVoid(PolymorphicRowRef receiver, ref Ticket row);
    private delegate Ticket OpenVirtualValue(PolymorphicRowRef receiver, ref Ticket row);
    private delegate ref Ticket OpenListMutation(PolymorphicRowRef receiver, ref Ticket row, int delta);
    private delegate void VoidMutation(ref Ticket row);
    private delegate Ticket SnapshotMutation(ref Ticket row);
    private delegate ref Ticket PairMutation(ref Ticket left, ref SmallTicket right);
    private delegate void PairVoidMutation(ref Ticket left, ref SmallTicket right);
    private delegate Ticket PairSnapshotMutation(ref Ticket left, ref SmallTicket right);
    private delegate ref Ticket ValueRefMutation(int delta, ref Ticket row);
    private delegate void ValueVoidMutation(ref Ticket row, object delta);
    private delegate Ticket ValueSnapshotMutation(ref Ticket row, int delta);

    private static Ticket[] multicastOtherRows = Array.Empty<Ticket>();

    private static void RunValueMulticast(Ticket initial)
    {
        Ticket[] rows = [initial];
        ValueRefMutation byref = MutateWithValue;
        multicastOtherRows = [initial];
        CallValueRefMulticast(byref + ReturnOtherWithValue, rows);
        if (rows[0].Cost != initial.Cost + 6 || multicastOtherRows[0].Cost != initial.Cost + 1)
            throw new Exception("Value multicast lost its final ref result");

        ValueVoidMutation noResult = MutateWithObject;
        CallValueVoidMulticast(noResult + noResult, rows);
        ValueSnapshotMutation snapshot = SnapshotWithValue;
        if (CallValueSnapshotMulticast(snapshot + snapshot, rows).Cost != initial.Cost + 18 ||
            rows[0].Cost != initial.Cost + 22)
            throw new Exception("Value multicast lost its argument or call order");
    }

    private static ref Ticket MutateWithValue(int delta, ref Ticket row)
    {
        row.Cost += delta;
        return ref row;
    }

    private static ref Ticket ReturnOtherWithValue(int delta, ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += delta;
        return ref multicastOtherRows[0];
    }

    private static void MutateWithObject(ref Ticket row, object delta) => row.Cost += (int)delta;

    private static Ticket SnapshotWithValue(ref Ticket row, int delta)
    {
        Ticket snapshot = row;
        row.Cost += delta;
        return snapshot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallValueRefMulticast(ValueRefMutation mutation, Ticket[] rows)
    {
        ref Ticket selected = ref mutation(3, ref rows[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallValueVoidMulticast(ValueVoidMutation mutation, Ticket[] rows) => mutation(ref rows[0], 4);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket CallValueSnapshotMulticast(ValueSnapshotMutation mutation, Ticket[] rows) =>
        mutation(ref rows[0], 4);

    private static void RunPairMulticast(Ticket initial)
    {
        Ticket[] left = [initial];
        SmallTicket[] right = [new SmallTicket { Cost = 10 }];
        PairMutation first = PairReturnFirst;
        PairMutation last = PairReturnOther;
        multicastOtherRows = [initial];
        CallPairReturn(first + last, left, right);
        if (left[0].Cost != initial.Cost + 3 || right[0].Cost != 22 ||
            multicastOtherRows[0].Cost != initial.Cost + 1)
            throw new Exception("Pair multicast did not return the final alias");

        PairVoidMutation increment = PairIncrement;
        CallPairVoid(increment + increment, left, right);
        PairSnapshotMutation snapshot = PairSnapshot;
        if (CallPairSnapshot(snapshot + snapshot, left, right).Cost != initial.Cost + 6 ||
            left[0].Cost != initial.Cost + 7 || right[0].Cost != 26)
            throw new Exception("Pair multicast did not pass both aliases in order");

        for (int mask = 0; mask != 4; mask++)
        {
            left[0] = initial;
            right[0].Cost = 10;
            var holder = new TicketHolder { Value = initial, Small = new SmallTicket { Cost = 10 } };
            CallPairMixed(first + first, left, right, holder, mask);
            if (left[0].Cost != initial.Cost + ((mask & 1) != 0 ? 3 : 0) ||
                holder.Value.Cost != initial.Cost + ((mask & 1) == 0 ? 3 : 0) ||
                right[0].Cost != 10 + ((mask & 2) != 0 ? 2 : 0) ||
                holder.Small.Cost != 10 + ((mask & 2) == 0 ? 2 : 0))
                throw new Exception("Pair multicast lost an ordinary or split alias");
            var receiver = new PairClosedReceiver();
            PairMutation closed = receiver.Update;
            CallPairMixed(first + closed, left, right, holder, mask);
            CallPairMixed(closed, left, right, holder, mask);
            if (receiver.Calls != 2 ||
                left[0].Cost != initial.Cost + ((mask & 1) != 0 ? 14 : 0) ||
                holder.Value.Cost != initial.Cost + ((mask & 1) == 0 ? 14 : 0) ||
                right[0].Cost != 10 + ((mask & 2) != 0 ? 13 : 0) ||
                holder.Small.Cost != 10 + ((mask & 2) == 0 ? 13 : 0))
                throw new Exception("Pair delegate lost its closed receiver");
        }
    }

    private sealed class PairClosedReceiver
    {
        public int Calls;

        public ref Ticket Update(ref Ticket left, ref SmallTicket right)
        {
            Calls++;
            left.Cost += 4;
            right.Cost += 5;
            return ref left;
        }
    }

    private static ref Ticket PairReturnFirst(ref Ticket left, ref SmallTicket right)
    {
        PairIncrement(ref left, ref right);
        return ref left;
    }

    private static ref Ticket PairReturnOther(ref Ticket left, ref SmallTicket right)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        left.Cost += 2;
        right.Cost *= 2;
        return ref multicastOtherRows[0];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PairIncrement(ref Ticket left, ref SmallTicket right)
    {
        left.Cost++;
        right.Cost++;
    }

    private static Ticket PairSnapshot(ref Ticket left, ref SmallTicket right)
    {
        Ticket snapshot = left;
        PairIncrement(ref left, ref right);
        return snapshot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallPairReturn(PairMutation callback, Ticket[] left, SmallTicket[] right)
    {
        ref Ticket result = ref callback(ref left[0], ref right[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallPairMixed(PairMutation callback, Ticket[] left, SmallTicket[] right,
                                      TicketHolder holder, int mask)
    {
        ref Ticket first = ref holder.Value;
        if ((mask & 1) != 0)
            first = ref left[0];
        ref SmallTicket second = ref holder.Small;
        if ((mask & 2) != 0)
            second = ref right[0];
        ref Ticket result = ref callback(ref first, ref second);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallPairVoid(PairVoidMutation callback, Ticket[] left, SmallTicket[] right) =>
        callback(ref left[0], ref right[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket CallPairSnapshot(PairSnapshotMutation callback, Ticket[] left, SmallTicket[] right) =>
        callback(ref left[0], ref right[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ReturnOtherThroughDelegate(ref Ticket row)
    {
        row.Cost += 2;
        ref Ticket other = ref multicastOtherRows[0];
        ObserveFlow();
        return ref other;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ThrowThroughDelegate(ref Ticket row) => throw new FormatException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ref Ticket ClosedStaticThroughDelegate(object state, ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (state is FinalRowRefReceiver receiver)
        {
            receiver.Calls++;
            row.Cost += 3;
        }
        else
        {
            row.Cost++;
        }
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallOpenInstance(OpenMutation callback, FinalRowRefReceiver receiver, Ticket[] rows) =>
        callback(receiver, ref rows[0]).Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallOpenState(OpenStateMutation callback, object state, Ticket[] rows) =>
        callback(state, ref rows[0]).Cost;

    private static void CheckOpenVirtualDelegates(Ticket initial, bool expectSoa)
    {
        var adding = new AddingRowRef();
        var subtracting = new SubtractingRowRef();
        var classMethod = typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.Update))!;
        var interfaceMethod = typeof(IVirtualRowRef).GetMethod(nameof(IVirtualRowRef.Update))!;
        var openClass = (OpenVirtualMutation)classMethod.CreateDelegate(typeof(OpenVirtualMutation));
        var openInterface = (OpenInterfaceMutation)interfaceMethod.CreateDelegate(typeof(OpenInterfaceMutation));
        Ticket[] rows = [initial];
        if (CallOpenVirtual(openClass, adding, rows) != initial.Cost + 6 ||
            CallOpenVirtual(openClass, subtracting, rows) != initial.Cost + 4 ||
            CallOpenInterface(openInterface, subtracting, rows) != initial.Cost + 2 ||
            CallOpenInterface(openInterface, adding, rows) != initial.Cost + 8 ||
            adding.Calls != 2 || subtracting.Calls != 2)
            throw new Exception("Open delegate resolved the wrong override or returned a detached ref");
        try
        {
            CallOpenVirtual(openClass, null, rows);
            throw new Exception("Open virtual delegate accepted a null receiver");
        }
        catch (NullReferenceException)
        {
            if (rows[0].Cost != initial.Cost + 8)
                throw new Exception("Open virtual delegate mutated the row before its null check");
        }
        var openVoid = (OpenVirtualVoid)typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.Touch))!
            .CreateDelegate(typeof(OpenVirtualVoid));
        var openValue = (OpenVirtualValue)typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.Snapshot))!
            .CreateDelegate(typeof(OpenVirtualValue));
        CallOpenVirtualVoid(openVoid, adding, rows);
        if (CallOpenVirtualValue(openValue, subtracting, rows).Cost != initial.Cost + 10 ||
            rows[0].Cost != initial.Cost + 10)
            throw new Exception("Open virtual delegate lost its void or struct-returning invocation");
        var holder = new TicketHolder { Value = initial };
        if (CallMixedOpenVirtual(openClass, adding, rows, holder, false) != initial.Cost + 6 ||
            CallMixedOpenVirtual(openClass, subtracting, rows, holder, true) != initial.Cost + 8 ||
            holder.Value.Cost != initial.Cost + 6 || rows[0].Cost != initial.Cost + 8)
            throw new Exception("Open virtual delegate lost its ordinary or split alias");
        var virtualList = (OpenListMutation)typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.UpdateWithDelta))!
            .CreateDelegate(typeof(OpenListMutation));
        var nonVirtualList = (OpenListMutation)typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.UpdateNonVirtual))!
            .CreateDelegate(typeof(OpenListMutation));
        Ticket[] wideRows = [initial];
        if (CallOpenList(virtualList, adding, wideRows) != initial.Cost + 5 ||
            CallOpenList(virtualList, subtracting, wideRows) != initial.Cost + 8 ||
            CallOpenList(nonVirtualList, adding, wideRows) != initial.Cost + 15 ||
            CallOpenList(virtualList + nonVirtualList, adding, wideRows) != initial.Cost + 26)
            throw new Exception("Open delegate argument list used the wrong receiver or row alias");
        var unsupported = new UnsupportedRowRef();
        try
        {
            if (CallOpenVirtual(openClass, unsupported, rows) != 1 || unsupported.Calls != 1 || expectSoa)
                throw new Exception("Open virtual delegate used the wrong override path");
        }
        catch (PlatformNotSupportedException)
        {
            if (!expectSoa || unsupported.Calls != 0 || rows[0].Cost != initial.Cost + 8)
                throw new Exception("Open virtual delegate entered the unsupported override");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallOpenVirtual(OpenVirtualMutation callback, PolymorphicRowRef receiver, Ticket[] rows)
    {
        ref Ticket row = ref callback(receiver, ref rows[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ++row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallMixedOpenVirtual(OpenVirtualMutation callback, PolymorphicRowRef receiver,
                                             Ticket[] rows, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        ref Ticket result = ref callback(receiver, ref row);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ++result.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallOpenList(OpenListMutation callback, PolymorphicRowRef receiver, Ticket[] rows)
    {
        ref Ticket result = ref callback(receiver, ref rows[0], 2);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ++result.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallOpenInterface(OpenInterfaceMutation callback, IVirtualRowRef receiver, Ticket[] rows)
    {
        ref Ticket row = ref callback(receiver, ref rows[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ++row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallOpenVirtualVoid(OpenVirtualVoid callback, PolymorphicRowRef receiver, Ticket[] rows) =>
        callback(receiver, ref rows[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket CallOpenVirtualValue(OpenVirtualValue callback, PolymorphicRowRef receiver, Ticket[] rows) =>
        callback(receiver, ref rows[0]);

    private static void IncrementThroughDelegate(ref Ticket row) => row.Cost++;

    private static void DoubleThroughDelegate(ref Ticket row) => row.Cost *= 2;

    private static Ticket SnapshotThroughDelegate(ref Ticket row)
    {
        Ticket snapshot = row;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += 3;
        return snapshot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallVoidDelegate(VoidMutation callback, Ticket[] rows) =>
        callback(ref rows[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket CallSnapshotDelegate(SnapshotMutation callback, Ticket[] rows) =>
        callback(ref rows[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket AddThroughDelegate(ref Ticket row)
    {
        row.Cost += 9;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SubtractThroughDelegate(ref Ticket row)
    {
        row.Cost -= 4;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallSoaDelegate(Ticket[] rows, OrdinaryMutation callback, bool second)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        row = ref callback(ref row);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallMixedDelegate(Ticket[] rows, TicketHolder holder, OrdinaryMutation callback, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        row = ref callback(ref row);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CallWithValueResults(Ticket[] rows, bool second, Ticket expected)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        Ticket snapshot = SnapshotAndMutate(ref row);
        long loaded = ReadScalar(ref row);
        row.Cost++;
        return snapshot.Cost == expected.Cost && snapshot.Id == expected.Id &&
            snapshot.Tax == expected.Tax && loaded == expected.Cost + expected.Id + 7;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket SnapshotAndMutate(ref Ticket row)
    {
        Ticket result = row;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += 7;
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadScalar(ref Ticket row) => row.Cost + row.Id;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithHandlers(Ticket[] rows, Ticket[] invalidTarget)
    {
        ref Ticket row = ref rows[1];
        ObserveFlow();
        try
        {
            row = ref invalidTarget[invalidTarget.Length];
        }
        catch (IndexOutOfRangeException)
        {
            row.Cost++;
        }

        row = ref ThroughHandlers(ref row);
        try
        {
            row = ref ThrowingFinally(ref row);
        }
        catch (InvalidOperationException)
        {
            row.Cost += 5;
        }
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ThroughHandlers(ref Ticket row)
    {
        try
        {
            ThrowFormat();
        }
        catch (FormatException)
        {
            row.Cost += 2;
        }
        finally
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            ehFinallyCalls++;
        }
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ThrowingFinally(ref Ticket row)
    {
        try
        {
            row.Id += 3;
        }
        finally
        {
            ehFinallyCalls++;
            if (throwFromFinally)
                throw new InvalidOperationException();
        }
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowFormat() => throw new FormatException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithOrdinaryArgument(Ticket[] rows, bool second, long value, long increment)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        SetCost(ref row, value);
        long adjustment = increment / 2;
        row = ref AddCost(ref row, adjustment);
        row = ref AddCost(ref row, adjustment);
        ObserveFlow();
        row.Cost++;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetCost(ref Ticket row, long value) => row.Cost = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket AddCost(ref Ticket row, long amount)
    {
        row.Cost += amount;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithComputedArgument(Ticket[] rows, bool second, bool fail)
    {
        ref Ticket row = ref rows[0];
        ObserveFlow();
        if (second)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        try
        {
            SetCost(ref row, NextArgument(rows, fail));
        }
        catch (FormatException)
        {
            row.Cost += 3;
        }
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long NextArgument(Ticket[] rows, bool fail)
    {
        computedArgumentCalls++;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        rows[1].Id += 2;
        if (fail)
            throw new FormatException();
        return rows[1].Id + 5;
    }

#if SOA_MANAGED_CALLI
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CheckManagedFunctionPointers(Ticket initial)
    {
        Ticket[] rows = [initial, initial];
        var holder = new TicketHolder { Value = initial };
        CallManagedRowPointer(&AddThroughPointer, rows, holder, true);
        CallManagedRowPointer(&AddThroughPointer, rows, holder, false);
        CallManagedRowPointer(&SubtractThroughPointer, rows, holder, true);
        if (rows[0].Cost != initial.Cost || rows[1].Cost != initial.Cost + 5 || holder.Value.Cost != initial.Cost + 6)
            throw new Exception("Managed function pointer lost a row alias");
        SmallTicket[] small = [new SmallTicket { Cost = 20 }];
        CallManagedListPointer(&SelectDelegateArgument, rows, small);
        if (rows[1].Cost != initial.Cost + 8 || small[0].Cost != 21)
            throw new Exception("Managed function pointer lost an argument or a different row result type");
        globalGetterRows = [initial];
        CallManagedGetterPointer(&GetGlobalRow);
        if (globalGetterRows[0].Cost != initial.Cost + 1)
            throw new Exception("Managed function pointer getter lost its row alias");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CallManagedRowPointer(delegate* managed<ref Ticket, ref Ticket> callback,
                                                     Ticket[] rows, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[1];
        ref Ticket result = ref callback(ref row);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket AddThroughPointer(ref Ticket row)
    {
        row.Cost += 5;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SubtractThroughPointer(ref Ticket row)
    {
        row.Cost -= 2;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CallManagedListPointer(delegate* managed<ref Ticket, long, ref SmallTicket, ref SmallTicket> callback,
                                                      Ticket[] rows, SmallTicket[] small)
    {
        ref SmallTicket result = ref callback(ref rows[1], 3, ref small[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CallManagedGetterPointer(delegate* managed<ref Ticket> callback)
    {
        ref Ticket result = ref callback();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }
#endif

    private static Ticket[] globalGetterRows = Array.Empty<Ticket>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket GetGlobalRow() => ref globalGetterRows[0];

    private sealed class RowSource(Ticket[] rows)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public ref Ticket GetRow() => ref rows[0];
    }

    private static void CheckInstanceMemberRefs(Ticket initial)
    {
        Ticket[] rows = [initial];
        var holder = new TicketHolder { Value = initial };
        CallTicketMembers(rows, holder, false);
        CallTicketMembers(rows, holder, true);
        if (rows[0].Cost != initial.Cost + 7 || holder.Value.Cost != initial.Cost + 7 ||
            rows[0].Id != initial.Id + 1 || holder.Value.Id != initial.Id + 1)
            throw new Exception("Struct instance method lost its receiver alias");
        var source = new RowSource(rows);
        source.GetRow().Cost++;
        globalGetterRows = rows;
        GetGlobalRow().Cost++;
        if (rows[0].Cost != initial.Cost + 9)
            throw new Exception("Getter without an array parameter lost its row alias");
        Ticket after = AddConstrainedFare(ref rows[0]);
        if (rows[0].Cost != initial.Cost + 12 || rows[0].Id != initial.Id + 2 || !Matches(after, rows[0]))
            throw new Exception("Constrained interface call lost its struct receiver");
        CheckRefEnumeration(initial);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Ticket AddConstrainedFare<T>(ref T row) where T : struct, IFareRow => row.AddFare(3);

    private struct TicketEnumerator(Ticket[] rows)
    {
        private int index = -1;

        public bool MoveNext() => ++index < rows.Length;

        public ref Ticket Current
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => ref rows[index];
        }
    }

    private sealed class EnumerableTickets(Ticket[] rows)
    {
        public TicketEnumerator GetEnumerator() => new(rows);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckRefEnumeration(Ticket initial)
    {
        Ticket[] rows = [initial, initial];
        foreach (ref Ticket row in new EnumerableTickets(rows))
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            row.Cost++;
        }
        if (rows[0].Cost != initial.Cost + 1 || rows[1].Cost != initial.Cost + 1)
            throw new Exception("The struct enumerator did not return live row refs");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallTicketMembers(Ticket[] rows, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        Ticket snapshot = row.AddFare(5);
        ref long cost = ref row.GetFareRef();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        cost += 2;
        if (snapshot.Id != row.Id || snapshot.Cost + 2 != row.Cost)
            throw new Exception("Struct instance method lost its snapshot or field ref");
    }

    private static void CheckReflectionRowRefs(Ticket initial)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static;
        Ticket[] rows = [default, initial];
        var getter = typeof(SoaRowRefSmoke).GetMethod(nameof(ReturnRef), flags)!;
        object[] args = [rows, 1];
        object snapshot = getter.Invoke(null, args)!;
        rows[1].Cost++;
        if (!Matches((Ticket)snapshot, initial) || !Matches((Ticket)getter.Invoke(null, args)!, rows[1]))
            throw new Exception("Reflection did not box the selected row value");
        var nullGetter = typeof(SoaRowRefSmoke).GetMethod(nameof(ReturnNullRef), flags)!;
        try
        {
            nullGetter.Invoke(null, [rows]);
            throw new Exception("Reflection boxed a null ref");
        }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException is NullReferenceException)
        {
        }

        var update = typeof(CrossTypeSoaRefCalls).GetMethod(nameof(CrossTypeSoaRefCalls.Mutate), flags)!;
        object[] byrefs = [initial];
        update.Invoke(null, byrefs);
        if (((Ticket)byrefs[0]).Cost != initial.Cost + 17 || rows[1].Cost != initial.Cost + 1)
            throw new Exception("Reflection did not copy the boxed ref argument back");
        var rebind = typeof(SoaRowRefSmoke).GetMethod(nameof(RebindRow), flags)!;
        var holder = new TicketHolder { Value = initial };
        object[] rebindArgs = [initial, rows, holder, true];
        if (!Matches((Ticket)rebind.Invoke(null, rebindArgs)!, rows[1]) ||
            !Matches((Ticket)rebindArgs[0], initial))
            throw new Exception("Reflection lost the rebound ref or changed boxed argument copy-back");
        var virtualGetter = typeof(PolymorphicRowRef).GetMethod(nameof(PolymorphicRowRef.SelectForReflection))!;
        if (!Matches((Ticket)virtualGetter.Invoke(new AddingRowRef(), [initial, rows])!, rows[1]))
            throw new Exception("Reflection did not box a row from the resolved override");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ReturnNullRef(Ticket[] rows) => ref Unsafe.NullRef<Ticket>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UpdateCoreLibSpan(Span<Ticket> span)
    {
        ref Ticket row = ref span[0];
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += 100;
        row.Tax += 1m;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Span<Ticket> MakeOnlyArrayView()
    {
        Ticket[] rows = new Ticket[4];
        rows[2] = MakeSortTicket(2);
        return rows.AsSpan(1, 3).Slice(1, 1);
    }

#pragma warning disable CS0649 // These fields are used only by the type loader.
    private sealed class InvalidSoaClass
    {
        [SoaPrototype.Soa] public long Cost;
    }

    private struct InvalidSoaStatic
    {
        [SoaPrototype.Soa] public static long Cost;
    }

    private struct InvalidSoaFieldType
    {
        [SoaPrototype.Soa] public string Cost;
    }

    private enum CostKind : int { Unset }

    private struct InvalidSoaEnum
    {
        [SoaPrototype.Soa] public CostKind Cost;
    }
#pragma warning restore CS0649

    private static void CheckSoaAttributeValidation(bool expectSoa)
    {
        Type owner = typeof(SoaRowRefSmoke);
        foreach (string name in new[]
                 {
                     nameof(InvalidSoaClass), nameof(InvalidSoaStatic), nameof(InvalidSoaFieldType),
                     nameof(InvalidSoaEnum),
                 })
        {
            try
            {
                owner.Assembly.GetType(owner.FullName + "+" + name, throwOnError: true);
                if (expectSoa)
                    throw new Exception("Type loader accepted an invalid SoA field on " + name);
            }
            catch (TypeLoadException) when (expectSoa)
            {
            }
        }
    }

    private struct ColumnMetadataRow
    {
        public int Id;
        [SoaPrototype.Soa] private long _cost;
        [SoaPrototype.Soa] private decimal _tax;

        public ColumnMetadataRow(int id, long cost, decimal tax) => (Id, _cost, _tax) = (id, cost, tax);
        public readonly long Cost => _cost;
        public readonly decimal Tax => _tax;
    }

    private delegate Span<T> ColumnByIndex<T>(Array array, int index) where T : unmanaged;
    private delegate Span<T> ColumnByName<T>(Array array, string name) where T : unmanaged;

    private static void CheckColumnMetadata()
    {
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var byIndex = typeof(Array).GetMethod("GetSoaPrototypeColumn", flags);
        var byName = typeof(Array).GetMethod("GetSoaPrototypeColumnByField", flags);
        var costs = byIndex.MakeGenericMethod(typeof(long)).CreateDelegate<ColumnByIndex<long>>();
        var taxes = byName.MakeGenericMethod(typeof(decimal)).CreateDelegate<ColumnByName<decimal>>();
        ColumnMetadataRow[] rows = [new(1, 11, 0.25m), new(2, 22, 0.50m)];

        costs(rows, 0)[1] = 33;
        taxes(rows, "_tax")[1] = 0.75m;
        var copy = new ColumnMetadataRow[2];
        Array.Copy(rows, 1, copy, 0, 1);
        var row = (ColumnMetadataRow)((Array)copy).GetValue(0);
        if (row.Id != 2 || row.Cost != 33 || row.Tax != 0.75m)
            throw new Exception("Native column metadata lost a private field or changed its ordering");

        try
        {
            costs(rows, 1);
            throw new Exception("A SoA column accepted the wrong field type");
        }
        catch (ArgumentException)
        {
        }
    }

    private struct PrefixRow
    {
        public int Id;
        [SoaPrototype.Soa] public int Cost;
    }

    private static void CheckRangesAndPrefixes()
    {
        PrefixRow[] rows = [new() { Id = 1, Cost = 2 }, new() { Id = 3, Cost = 4 }, new() { Id = 5, Cost = 6 }];
        PrefixRow[] slice = rows[1..^0];
        if (slice.Length != 2 || slice[0].Id != 3 || slice[0].Cost != 4 || slice[1].Id != 5 ||
            slice[1].Cost != 6 || rows[1..1].Length != 0 || rows[..^1][1].Cost != 4)
            throw new Exception("Range lost a field when copying rows into a shorter array");

        ReadOnlySpan<PrefixRow> source = rows.AsSpan(1);
        if (source.CommonPrefixLength(slice) != 2 || source.CommonPrefixLength(slice, null) != 2)
            throw new Exception("CommonPrefixLength did not compare the complete slice");
        slice[1].Cost++;
        Span<PrefixRow> contiguous = stackalloc PrefixRow[2];
        slice.AsSpan().CopyTo(contiguous);
        if (source.CommonPrefixLength(slice) != 1 || source.CommonPrefixLength(contiguous) != 1 ||
            contiguous.CommonPrefixLength(source) != 1 || source.CommonPrefixLength(slice.AsSpan(2)) != 0)
            throw new Exception("CommonPrefixLength missed a mismatch in a column");
    }

    private struct VolatileRow
    {
        public volatile int Id;
        [SoaPrototype.Soa] public volatile int State;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckVolatileFields()
    {
        var rows = new VolatileRow[3];
        rows[1].Id = 18;
        rows[1].State = 42;
        if (rows[1].Id != 18 || rows[1].State != 42 || rows[0].State != 0 || rows[2].Id != 0)
            throw new Exception("Volatile access did not preserve row and column addressing");
    }

    private struct MutableRow : IComparable<MutableRow>
    {
        public int Calls;
        [SoaPrototype.Soa] public int Key;

        public int CompareTo(MutableRow other)
        {
            Calls++;
            return Key.CompareTo(other.Key);
        }
    }

    private static void CheckMutableBinarySearch()
    {
        MutableRow[] rows = [default, new() { Key = 1 }, new() { Key = 2 }];
        var list = new List<MutableRow>(rows);
        if (Array.BinarySearch(rows, rows[1]) != 1 || rows[1].Calls != 1 ||
            list.BinarySearch(list[1]) != 1 || list[1].Calls != 1)
            throw new Exception("BinarySearch invoked CompareTo on a copy of the array element");
    }

    private static void CheckListFind()
    {
        Ticket first = MakeSortTicket(1);
        Ticket second = MakeSortTicket(2);
        var list = new List<Ticket> { first };
        Ticket match = list.Find(row =>
        {
            if (!Matches(row, first))
                throw new Exception("List.Find did not pass all fields to its predicate");

            row.Cost++;
            row.Tax++;
            if (Matches(row, list[0]) || !Matches(list[0], first))
                throw new Exception("The predicate changed the row in the list through its by-value argument");

            list.Capacity *= 2;
            list[0] = second;
            return true;
        });
        if (!Matches(match, second))
            throw new Exception("List.Find did not reread the matched element after the predicate grew the list");
    }

    private static void CheckArrayAndListCopy()
    {
        Ticket first = MakeSortTicket(1);
        Ticket second = MakeSortTicket(2);
        Ticket[] rows = [first, second, default];
        object[] boxed = ["prefix", "empty", "empty", "suffix"];
        Array.Copy(rows, 0, boxed, 1, 2);
        if (!Matches((Ticket)boxed[1], first) || !Matches((Ticket)boxed[2], second) ||
            (string)boxed[0] != "prefix" || (string)boxed[3] != "suffix")
            throw new Exception("Array.Copy did not box the requested rows");

        IFareRow[] interfaces = new IFareRow[2];
        rows.CopyTo(boxed, 0);
        Array.Copy(rows, interfaces, 2);
        Array.Copy(interfaces, 0, rows, 1, 2);
        if (!Matches(rows[0], first) || !Matches(rows[1], first) || !Matches(rows[2], second))
            throw new Exception("Array.Copy did not round-trip through an interface array");

        Array ordinary = Array.CreateInstance(typeof(Ticket), [3], [-2]);
        Array.ConstrainedCopy(rows, 1, ordinary, -2, 2);
        Array.ConstrainedCopy(ordinary, -2, rows, 0, 2);
        if (!Matches(rows[0], first) || !Matches(rows[1], second) ||
            !Matches((Ticket)ordinary.GetValue(-2), first) || !Matches((Ticket)ordinary.GetValue(-1), second))
            throw new Exception("Array.ConstrainedCopy failed between vector and nonzero-based arrays");

        foreach (object invalid in new object[] { null, "wrong type" })
        {
            rows[0] = default;
            rows[1] = second;
            try
            {
                Array.Copy(new object[] { first, invalid }, rows, 2);
                throw new Exception("Array.Copy accepted an invalid unboxing conversion");
            }
            catch (InvalidCastException)
            {
                if (!Matches(rows[0], first) || !Matches(rows[1], second))
                    throw new Exception("Array.Copy did not preserve the expected partial update");
            }
        }

        try
        {
            Array.ConstrainedCopy(new object[] { second }, 0, rows, 0, 1);
            throw new Exception("Array.ConstrainedCopy accepted an unboxing conversion");
        }
        catch (ArrayTypeMismatchException)
        {
            if (!Matches(rows[0], first))
                throw new Exception("Array.ConstrainedCopy wrote a row before rejecting the conversion");
        }

        var list = new List<Ticket> { first, second };
        ((ICollection)list).CopyTo(boxed, 1);
        if (!Matches((Ticket)boxed[1], first) || !Matches((Ticket)boxed[2], second))
            throw new Exception("ICollection.CopyTo did not box the list's rows");
        var interfaceDestination = new IFareRow[3];
        ((ICollection)list).CopyTo(interfaceDestination, 1);
        if (interfaceDestination[0] != null || !Matches((Ticket)interfaceDestination[1], first) ||
            !Matches((Ticket)interfaceDestination[2], second))
            throw new Exception("ICollection.CopyTo did not box the list's rows into an interface array");

        object[] tooShort = ["unchanged"];
        try
        {
            ((ICollection)list).CopyTo(tooShort, 0);
            throw new Exception("ICollection.CopyTo accepted an insufficient destination");
        }
        catch (ArgumentException)
        {
            if ((string)tooShort[0] != "unchanged")
                throw new Exception("ICollection.CopyTo modified an insufficient destination");
        }

        list.InsertRange(1, list);
        list.RemoveRange(0, 1);
        list.TrimExcess();
        Ticket[] remaining = list.GetRange(0, 3).ToArray();
        if (!Matches(remaining[0], first) || !Matches(remaining[1], second) || !Matches(remaining[2], second))
            throw new Exception("List range operations lost a field during in-place or backing-array copies");
    }

    private struct SmallReferenceRow
    {
        internal int Key;
        internal object Reference;
        [SoaPrototype.Soa] internal int Value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AllocateGcGap() => GC.KeepAlive(new byte[4096]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckReferenceInSmallArray()
    {
        AllocateGcGap();
        // Keep the array local so it is a candidate for stack allocation.
        var rows = new SmallReferenceRow[11];
        object target = new();
        rows[4] = new SmallReferenceRow { Key = -17, Reference = target, Value = 99 };
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (rows[4].Key != -17 || rows[4].Value != 99 || !ReferenceEquals(rows[4].Reference, target))
            throw new Exception("Compaction did not preserve a reference in a small array row");
    }

    private struct InitializedSoaRow
    {
        internal static InitializedSoaRow[] Active;
        internal static int Index;
        internal static long Observed;

        internal long Id;
        [SoaPrototype.Soa] internal long Cost;

        public InitializedSoaRow()
        {
            Id = Index + 1;
            Cost = 100 + Id;
            Observed = Active[Index].Cost;
            if (Index++ == 1)
                throw new InvalidOperationException();
        }
    }

    private static void CheckArrayInitialize()
    {
        var rows = new InitializedSoaRow[3];
        InitializedSoaRow.Active = rows;
        InitializedSoaRow.Index = 0;
        try
        {
            rows.Initialize();
            throw new Exception("Array.Initialize did not propagate the constructor exception");
        }
        catch (InvalidOperationException)
        {
            if (InitializedSoaRow.Observed != 102 ||
                rows[0].Id != 1 || rows[0].Cost != 101 ||
                rows[1].Id != 2 || rows[1].Cost != 102 ||
                rows[2].Id != 0 || rows[2].Cost != 0)
                throw new Exception("Array.Initialize did not construct the live rows in order");
        }
        finally
        {
            InitializedSoaRow.Active = null;
        }
    }

    private static void CheckArrayDataViews(bool expectSoa)
    {
        Ticket first = MakeSortTicket(1);
        Ticket second = MakeSortTicket(2);
        Ticket third = MakeSortTicket(3);
        Ticket[] rows = [first, second, third];

        Array.Reverse<Ticket>(rows, 1, 2);
        if (!Matches(rows[0], first) || !Matches(rows[1], third) || !Matches(rows[2], second))
            throw new Exception("Array.Reverse changed a row outside the range or lost a field");

        Array.Fill(rows, second, 1, 1);
        if (!Matches(rows[0], first) || !Matches(rows[1], second) || !Matches(rows[2], second))
            throw new Exception("Array.Fill changed a row outside the range or lost a field");

        var list = new List<Ticket>(4) { first, second, third };
        list.Reverse();
        Span<Ticket> view = CollectionsMarshal.AsSpan(list);
        if (view.Length != 3 || !Matches(view[0], third) || !Matches(view[1], second) || !Matches(view[2], first))
            throw new Exception("CollectionsMarshal.AsSpan exposed the wrong rows after List.Reverse");
        view[1] = third;
        if (!Matches(list[1], third))
            throw new Exception("CollectionsMarshal.AsSpan did not write through to the list");

        Span<Ticket> ordinary = stackalloc Ticket[2];
        ordinary[1] = second;
        CheckSpanFieldReads(view.Slice(1, 1), third);
        CheckSpanFieldReads(ordinary.Slice(1, 1), second);
        if (ReadListFare(list, 2) != first.Cost)
            throw new Exception("Constrained list span getter did not read the requested column");

        try
        {
            ref Ticket raw = ref MemoryMarshal.GetArrayDataReference(rows);
            if (expectSoa || !Matches(raw, first))
                throw new Exception("MemoryMarshal.GetArrayDataReference returned an unexpected row");
        }
        catch (PlatformNotSupportedException) when (expectSoa)
        {
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadSpanCost(Span<Ticket> span, int index) => span[index].Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static decimal ReadSpanTax(ReadOnlySpan<Ticket> span, int index) => span[index].Tax;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadListFare<T>(List<T> list, int index) where T : struct, IFareRow =>
        CollectionsMarshal.AsSpan(list)[index].Fare;

    private static void CheckSpanFieldReads(Span<Ticket> slice, Ticket expected)
    {
        if (ReadSpanCost(slice, 0) != expected.Cost || ReadSpanTax(slice, 0) != expected.Tax)
            throw new Exception("Field reads did not respect the span slice and layout");
        try
        {
            _ = ReadSpanCost(slice, slice.Length);
            throw new Exception("Field read outside the span did not throw");
        }
        catch (IndexOutOfRangeException)
        {
        }
    }

    private static void CheckCoreLibSpan(bool expectSoa)
    {
        if (IntPtr.Size == 8 &&
            (Unsafe.SizeOf<Span<int>>() != 16 || Unsafe.SizeOf<ReadOnlySpan<int>>() != 16 ||
             Unsafe.SizeOf<Span<Ticket>>() != 16 || Unsafe.SizeOf<ReadOnlySpan<Ticket>>() != 16))
            throw new Exception("Array-backed spans changed the x64 Span ABI size");

        Span<Ticket> onlyView = MakeOnlyArrayView();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (!Matches(onlyView[0], MakeSortTicket(2)))
            throw new Exception("A span did not keep its backing array alive across compaction");

        Ticket[] rows = new Ticket[8];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = MakeSortTicket(i);

        Span<Ticket> span = rows.AsSpan(1..^1).Slice(2, 3);
        UpdateCoreLibSpan(span);
        Ticket expected = MakeSortTicket(3);
        expected.Cost += 100;
        expected.Tax += 1m;
        if (!Matches(span[0], expected) || !Matches(rows[3], expected))
            throw new Exception("Span did not preserve its logical row reference");

        ref Ticket first = ref rows[3];
        Span<Ticket> single = new Span<Ticket>(ref first);
        ReadOnlySpan<Ticket> singleReadOnly = new ReadOnlySpan<Ticket>(in first);
        Span<Ticket> fromRef = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref first, 2);
        ReadOnlySpan<Ticket> readOnlyFromRef = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in first, 2);
        if (single.Length != 1 || fromRef.Length != 2 ||
            !Matches(single[0], expected) || !Matches(singleReadOnly[0], expected) ||
            !Matches(fromRef[1], rows[4]) || !Matches(readOnlyFromRef[1], rows[4]))
            throw new Exception("A span created from a row reference lost its backing storage");

        ReadOnlySpan<Ticket> readOnly = span;
        int next = 3;
        foreach (ref readonly Ticket row in readOnly)
        {
            if (!Matches(row, rows[next++]))
                throw new Exception("ReadOnlySpan enumerated the wrong row");
        }
        if (next != 6)
            throw new Exception("ReadOnlySpan enumerated the wrong number of rows");

        rows.AsSpan(0, 4).CopyTo(rows.AsSpan(1, 4));
        for (int i = 0; i < 4; i++)
            if (!Matches(rows[i + 1], i == 3 ? expected : MakeSortTicket(i)))
                throw new Exception("Span copy corrupted a row when ranges overlapped");

        Span<Ticket> contiguous = stackalloc Ticket[3];
        span.CopyTo(contiguous);
        if (!((ReadOnlySpan<Ticket>)span).SequenceEqual(contiguous, comparer: null))
            throw new Exception("Span did not copy from an array to stack storage");
        contiguous.Reverse();
        contiguous.CopyTo(span);
        if (!((ReadOnlySpan<Ticket>)span).SequenceEqual(contiguous, comparer: null))
            throw new Exception("Span did not copy from stack storage to the array");
        if (!span.Overlaps(rows.AsSpan(4, 2), out int offset) || offset != 1 ||
            span.Overlaps(contiguous) || span.Overlaps(rows.AsSpan(0, 1)))
            throw new Exception("Span reported incorrect overlap");

        Memory<Ticket> memory = rows;
        ReadOnlyMemory<Ticket> readOnlyMemory = memory;
        if (!Matches(memory.Slice(3, 3).Span[0], span[0]) ||
            !Matches(readOnlyMemory.Slice(4, 2).Span[0], span[1]))
            throw new Exception("Memory returned the wrong span over an array");

        span.Fill(expected);
        for (int i = 3; i < 6; i++)
            if (!Matches(rows[i], expected))
                throw new Exception("Span fill did not update a row");

        span.Clear();
        foreach (Ticket row in span)
            if (!Matches(row, default))
                throw new Exception("Span clear did not clear a row");

        var comparer = System.Collections.Generic.Comparer<Ticket>.Create(
            static (left, right) => left.Cost.CompareTo(right.Cost));
        Ticket[] sortable = new Ticket[128];
        int[] items = new int[sortable.Length];
        for (int i = 0; i < sortable.Length; i++)
        {
            sortable[i] = MakeSortTicket(i);
            items[i] = i;
        }

        Span<Ticket> range = sortable.AsSpan(1, sortable.Length - 2);
        range.Sort(items.AsSpan(1, range.Length), comparer);
        CheckSortedTickets(sortable, 1, range.Length);
        for (int i = 0; i < sortable.Length; i++)
            if (items[i] != sortable[i].Id)
                throw new Exception("Span pair sort separated a row from its payload");

        range.Reverse();
        int comparisons = 0;
        range.Sort((left, right) =>
        {
            if (++comparisons == 40)
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            return comparer.Compare(left, right);
        });
        CheckSortedTickets(sortable, 1, range.Length);
        Ticket sought = range[range.Length / 2];
        if (range.BinarySearch(sought, comparer) < 0 || ((ReadOnlySpan<Ticket>)range).IndexOf(sought, comparer: null) < 0)
            throw new Exception("Span search did not find the row");

        ReadOnlySpan<Ticket> sorted = range;
        int found = sorted.IndexOfAny(sought, sought, comparer: null);
        if (found < 0 || !Matches(sorted[found], sought) ||
            sorted.IndexOfAny(sorted.Slice(found, 1), comparer: null) != found ||
            sorted.LastIndexOf(sorted.Slice(found, 1), comparer: null) < found ||
            sorted.Count(sought, comparer: null) != 1)
            throw new Exception("Span search did not preserve complete logical rows");

        Span<Ticket> replaced = new Ticket[range.Length];
        sorted.Replace(replaced, sought, default, comparer: null);
        for (int i = 0; i < sorted.Length; i++)
            if (!Matches(replaced[i], i == found ? default : sorted[i]))
                throw new Exception("Span replacement changed the wrong row");

        if (expectSoa)
        {
            range.Reverse();
            range.Sort(range, comparer);
            CheckSortedTickets(sortable, 1, range.Length);

            try
            {
                _ = span.GetPinnableReference();
                throw new Exception("A populated SoA span exposed a contiguous address");
            }
            catch (PlatformNotSupportedException) { }
        }
    }

#if SOA_STRIDED_ACCESS
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckMetadataStrides()
    {
        Ticket[] array = new Ticket[8];
        for (int i = 0; i < array.Length; i++)
            array[i] = MakeSortTicket(i);

        Span<Ticket> aos = stackalloc Ticket[8];
        array.AsSpan().CopyTo(aos);
        var splitRows = new Array.SoaStridedView<Ticket>(array.AsSpan(2, 4).Slice(1, 2));
        var ordinaryRows = new Array.SoaStridedView<Ticket>(aos.Slice(3, 2));

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        Ticket splitFirst = splitRows[0];
        Ticket ordinaryLast = ordinaryRows[1];
        splitRows[1] = splitFirst;
        ordinaryRows[0] = ordinaryLast;

        for (int i = 0; i < array.Length; i++)
        {
            if (!Matches(array[i], MakeSortTicket(i == 4 ? 3 : i)) ||
                !Matches(aos[i], MakeSortTicket(i == 3 ? 4 : i)))
                throw new Exception("A metadata-driven strided access changed the wrong row or field");
        }

        var empty = new Array.SoaStridedView<Ticket>(array.AsSpan(array.Length));
        try
        {
            _ = empty[0];
            throw new Exception("An empty strided view returned a row");
        }
        catch (IndexOutOfRangeException) { }
    }
#endif

    private static void CheckSortOverloads()
    {
        CheckPrimitiveSort();

        string[] covariant = ["c", "a", "b"];
        Array.Sort<object>(covariant);
        if (covariant[0] != "a" || covariant[1] != "b" || covariant[2] != "c")
            throw new Exception("Array.Sort failed on a covariant array");

        Array offsetKeys = Array.CreateInstance(typeof(int), [5], [-3]);
        Array offsetItems = Array.CreateInstance(typeof(string), [5], [-3]);
        for (int i = -3; i <= 1; i++)
        {
            offsetKeys.SetValue(-i, i);
            offsetItems.SetValue((-i).ToString(), i);
        }
        Array.Sort(offsetKeys, offsetItems, -2, 3);
        for (int i = -3; i <= 1; i++)
        {
            int expected = i is -3 or 1 ? -i : i + 2;
            if ((int)offsetKeys.GetValue(i) != expected || (string)offsetItems.GetValue(i) != expected.ToString())
                throw new Exception("Array.Sort corrupted a pair with a nonzero lower bound");
        }

        const int count = 64;
        Ticket[] keys = new Ticket[count];
        Ticket[] values = new Ticket[count];
        for (int i = 0; i < count; i++)
        {
            keys[i] = MakeSortTicket(i);
            values[i] = MakeSortTicket(count - 1 - i);
        }
        keys.AsSpan().Sort(values.AsSpan(), static (left, right) => left.Cost.CompareTo(right.Cost));
        CheckSortedTickets(keys, 0, count);
        for (int i = 0; i < count; i++)
        {
            Ticket expected = MakeSortTicket(count - 1 - (int)keys[i].Id);
            if (!Matches(values[i], expected))
                throw new Exception("Span.Sort separated a key from its SoA payload");
        }

        for (int i = 0; i < count; i++)
        {
            keys[i] = MakeSortTicket(i);
            values[i] = MakeSortTicket(count - 1 - i);
        }
        Array.Sort((Array)keys, (Array)values, new BoxedTicketComparer());
        CheckSortedTickets(keys, 0, count);
        for (int i = 0; i < count; i++)
        {
            Ticket expected = MakeSortTicket(count - 1 - (int)keys[i].Id);
            if (!Matches(values[i], expected))
                throw new Exception("Array.Sort separated a boxed key from its SoA payload");
        }

        int[] seen = new int[1];
        for (int i = 0; i < count; i++)
        {
            keys[i] = MakeSortTicket(i);
            values[i] = MakeSortTicket(count - 1 - i);
        }
        keys.AsSpan().Sort(values.AsSpan(), new CountingTicketComparer(seen));
        CheckSortedTickets(keys, 0, count);
        for (int i = 0; i < count; i++)
        {
            Ticket expected = MakeSortTicket(count - 1 - (int)keys[i].Id);
            if (!Matches(values[i], expected))
                throw new Exception("Span.Sort with a value comparer separated a key from its payload");
        }

        seen[0] = 0;
        for (int i = 0; i < count; i++)
            keys[i] = MakeSortTicket(i);
        keys.AsSpan().Sort(new CountingTicketComparer(seen));
        CheckSortedTickets(keys, 0, count);
    }

    private struct CountingTicketComparer(int[] seen) : IComparer<Ticket>
    {
        private int _calls;

        public int Compare(Ticket left, Ticket right)
        {
            if (++_calls != ++seen[0])
                throw new Exception("Span.Sort copied a stateful value comparer");
            return left.Cost.CompareTo(right.Cost);
        }
    }

    private sealed class BoxedTicketComparer : System.Collections.IComparer
    {
        public int Compare(object left, object right) => ((Ticket)left).Cost.CompareTo(((Ticket)right).Cost);
    }

    private static void CheckPrimitiveSort()
    {
        int[] ints = new int[66];
        long[] longs = new long[66];
        double[] doubles = new double[66];
        for (int i = 0; i < ints.Length; i++)
        {
            ints[i] = (i * 37) % 17 - 8;
            longs[i] = ints[i] * (1L << 33);
            doubles[i] = i % 7 == 0 ? double.NaN : ints[i];
        }
        longs[1] = long.MaxValue;
        longs[2] = long.MinValue;
        doubles[1] = double.PositiveInfinity;
        doubles[2] = double.NegativeInfinity;
        doubles[3] = -0.0;
        doubles[4] = +0.0;

        CheckPrimitiveSort(ints);
        CheckPrimitiveSort(longs);
        CheckPrimitiveSort(doubles);
    }

    private static void CheckPrimitiveSort<T>(T[] input)
    {
        T[] expected = (T[])input.Clone();
        T[] spanSorted = (T[])input.Clone();
        T[] arraySorted = (T[])input.Clone();
        var comparer = System.Collections.Generic.Comparer<T>.Default;
        Array.Sort(expected, 1, expected.Length - 2,
            System.Collections.Generic.Comparer<T>.Create(comparer.Compare));
        spanSorted.AsSpan(1, input.Length - 2).Sort();
        Array.Sort(arraySorted, 1, input.Length - 2);

        for (int i = 0; i < input.Length; i++)
        {
            if (comparer.Compare(spanSorted[i], expected[i]) != 0 ||
                comparer.Compare(arraySorted[i], expected[i]) != 0)
                throw new Exception("Primitive sort did not preserve default ordering and subrange boundaries");
        }
    }

    private static void CheckInPlaceSort(bool expectSoa)
    {
        Comparison<Ticket> comparison = static (left, right) => left.Cost.CompareTo(right.Cost);
        Ticket[] warmup = [new Ticket { Cost = 2 }, new Ticket { Cost = 1 }];
        Array.Sort(warmup, comparison);

        const int count = 1024;
        Ticket[] rows = new Ticket[count];
        for (int i = 0; i < count; i++)
            rows[i] = MakeSortTicket(i);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Array.Sort(rows, comparison);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (expectSoa && allocated >= count)
            throw new Exception("SoA sort allocated storage proportional to the number of rows");
        CheckSortedTickets(rows, 0, count);

        var comparer = System.Collections.Generic.Comparer<Ticket>.Create(comparison);
        string[] items = new string[count];
        string[] labels = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight"];
        for (int i = 0; i < count; i++)
        {
            rows[i] = MakeSortTicket(i);
            items[i] = labels[i % labels.Length];
        }
        Array.Sort(rows, items, 1, count - 2, comparer);
        CheckSortedTickets(rows, 1, count - 2);
        if (rows[0].Id != 0 || rows[^1].Id != count - 1)
            throw new Exception("SoA subrange sort modified elements outside its range");
        for (int i = 0; i < count; i++)
            if (!ReferenceEquals(items[i], labels[rows[i].Id % labels.Length]))
                throw new Exception("SoA sort moved a key separately from its payload");

        if (expectSoa)
        {
            Ticket[] indexed = new Ticket[count + 2];
            var contiguous = new ValueTuple<Ticket>[count];
            for (int i = 0; i < count; i++)
            {
                Ticket value = MakeSortTicket(i);
                value.Cost = Math.Min(i, count - 1 - i);
                indexed[i + 1] = value;
                contiguous[i] = new ValueTuple<Ticket>(value);
            }
            int indexedComparisons = 0;
            int spanComparisons = 0;
            Array.Sort(indexed, 1, count, System.Collections.Generic.Comparer<Ticket>.Create((left, right) =>
            {
                indexedComparisons++;
                return comparison(left, right);
            }));
            contiguous.AsSpan().Sort((left, right) =>
            {
                spanComparisons++;
                return comparison(left.Item1, right.Item1);
            });
            if (indexedComparisons != spanComparisons)
                throw new Exception("Indexed introsort compared keys differently from span introsort");
            for (int i = 0; i < count; i++)
                if (!Matches(indexed[i + 1], contiguous[i].Item1))
                    throw new Exception("Indexed introsort partitioned rows differently from span introsort");

            Array.Sort(rows, rows, comparer);
            CheckSortedTickets(rows, 0, count);

            for (int i = 0; i < count; i++)
                items[i] = labels[rows[i].Id % labels.Length];
            int comparisons = 0;
            try
            {
                var throwingComparer = System.Collections.Generic.Comparer<Ticket>.Create((left, right) => ++comparisons == 40
                    ? throw new FormatException()
                    : comparison(right, left));
                Array.Sort(rows, items, throwingComparer);
                throw new Exception("SoA sort swallowed the comparer exception");
            }
            catch (InvalidOperationException e) when (e.InnerException is FormatException)
            {
                CheckTicketPermutation(rows, 0, count);
                for (int i = 0; i < count; i++)
                    if (!ReferenceEquals(items[i], labels[rows[i].Id % labels.Length]))
                        throw new Exception("An interrupted SoA sort separated a payload from its key");
            }

            Ticket[] small = [MakeSortTicket(1), MakeSortTicket(2), MakeSortTicket(0), MakeSortTicket(3)];
            comparisons = 0;
            try
            {
                Array.Sort(small, (left, right) => ++comparisons == 3
                    ? throw new FormatException()
                    : comparison(left, right));
                throw new Exception("SoA insertion sort swallowed the comparer exception");
            }
            catch (InvalidOperationException e) when (e.InnerException is FormatException)
            {
                CheckTicketPermutation(small, 0, small.Length);
            }
        }
    }

    private static Ticket MakeSortTicket(int index) =>
        new Ticket { Id = index, Cost = (index * 37) % 29, From = index + 10, To = -index, Tax = index / 10m };

    private static void CheckSortedTickets(Ticket[] rows, int index, int length)
    {
        CheckTicketPermutation(rows, index, length);
        for (int i = index + 1; i < index + length; i++)
            if (rows[i - 1].Cost > rows[i].Cost)
                throw new Exception("SoA sort produced unordered keys");
    }

    private static void CheckTicketPermutation(Ticket[] rows, int index, int length)
    {
        bool[] seen = new bool[rows.Length];
        for (int i = index; i < index + length; i++)
        {
            Ticket row = rows[i];
            if (row.Id < index || row.Id >= index + length || seen[row.Id] || !Matches(row, MakeSortTicket((int)row.Id)))
                throw new Exception("SoA sort lost or split a row");
            seen[row.Id] = true;
        }
    }

    private static bool Matches(Ticket actual, Ticket expected) =>
        actual.Id == expected.Id && actual.Date == expected.Date && actual.From == expected.From &&
        actual.To == expected.To && actual.Cost == expected.Cost && actual.Tax == expected.Tax;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithTwoRefs(Ticket[] left, int i, Ticket[] right, int j, bool reselect)
    {
        ref Ticket a = ref left[i];
        ref Ticket b = ref right[j];
        ObserveFlow();
        if (reselect)
        {
            a = ref left[1];
            b = ref right[1];
            ObserveFlow();
        }
        Swap(ref a, ref b);
        return a.Cost + b.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Swap(ref Ticket a, ref Ticket b)
    {
        swaps++;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Ticket snapshot = a;
        a = b;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        b = snapshot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SelectRow(ref Ticket a, ref Ticket b)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (a.Cost < b.Cost)
            return ref a;
        return ref b;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ChangeSelectedRow(Ticket[] a, TicketHolder aHolder, bool leftArray,
                                          Ticket[] b, TicketHolder bHolder, bool rightArray)
    {
        ref Ticket left = ref aHolder.Value;
        if (leftArray)
            left = ref a[0];
        ref Ticket right = ref bHolder.Value;
        if (rightArray)
            right = ref b[0];
        ref Ticket selected = ref SelectRow(ref left, ref right);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost += 100;
        return selected.Id;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ChangeSelectedArrayRow(Ticket[] a, Ticket[] b) =>
        SelectRow(ref a[0], ref b[0]).Cost += 100;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallSharedGeneric(Ticket[] rows)
    {
        ref Ticket row = ref rows[0];
        return UpdateSharedGeneric<string>(ref row) + UpdateSharedGeneric<object>(ref row);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallFromSharedGeneric<T>(Ticket[] rows) where T : class =>
        UpdateSharedGeneric<T>(ref rows[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallSharedList<T>(Ticket[] rows, SmallTicket[] small, TicketHolder holder, int mask) where T : class
    {
        ref Ticket left = ref holder.Value;
        if ((mask & 1) != 0)
            left = ref rows[0];
        ref SmallTicket right = ref holder.Small;
        if ((mask & 2) != 0)
            right = ref small[0];
        long value = UpdateSharedList<T>(ref left, 7, ref right);
        ref SmallTicket selected = ref SelectSharedList<T>(ref left, 7, ref right);
        ref Ticket selectedPair = ref SelectSharedRowPair<T>(ref left, ref right);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost++;
        selectedPair.From++;
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UpdateSharedList<T>(ref Ticket left, long delta, ref SmallTicket right) where T : class
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        right.Cost += delta;
        return left.Cost += typeof(T) == typeof(string) ? 3 : 6;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref SmallTicket SelectSharedList<T>(ref Ticket left, long delta, ref SmallTicket right) where T : class
    {
        GC.KeepAlive(left.Id + delta);
        GC.KeepAlive(typeof(T));
        return ref right;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SelectSharedRowPair<T>(ref Ticket left, ref SmallTicket right) where T : class
    {
        GC.KeepAlive(typeof(T));
        GC.KeepAlive(right.Cost);
        return ref left;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallMixedFromSharedGeneric<T>(Ticket[] rows, TicketHolder holder, bool useArray) where T : class
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        long value = UpdateSharedWithValue<T>(24, ref row);
        ref Ticket selected = ref ForwardSharedWithValue<T>(ref row, 77);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return value + ++selected.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UpdateSharedWithValue<T>(int marker, ref Ticket row) where T : class
    {
        if (marker != 24)
            throw new Exception("Shared generic call lost its leading value");
        return UpdateSharedGeneric<T>(ref row);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ForwardSharedWithValue<T>(ref Ticket row, int marker) where T : class
    {
        if (marker != 77)
            throw new Exception("Shared generic call lost its trailing value");
        return ref ForwardShared<T>(ref row);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallSharedRefResult<T>(Ticket[] rows) where T : class
    {
        ref Ticket selected = ref ForwardShared<T>(ref rows[0]);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return ++selected.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket ForwardShared<T>(ref Ticket row) where T : class
    {
        UpdateSharedGeneric<T>(ref row);
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UpdateSharedGeneric<T>(ref Ticket row) where T : class
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += typeof(T) == typeof(string) ? 3 : 6;
        return row.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithLeadingValue(Ticket[] rows, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        return UpdateWithLeadingValue(GetLeadingValue(), ref row).Cost;
    }

    private static int leadingValueCount;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long GetLeadingValue()
    {
        leadingValueCount++;
        return 11;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallArrayWithLeadingValue(Ticket[] rows, int index) =>
        UpdateWithLeadingValue(GetLeadingValue(), ref rows[index]).Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket UpdateWithLeadingValue(long value, ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += value;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallWithArgumentList(Ticket[] rows, SmallTicket[] small, TicketHolder leftHolder,
                                             TicketHolder rightHolder, int mask)
    {
        ref Ticket left = ref leftHolder.Value;
        if ((mask & 1) != 0)
            left = ref rows[0];
        ref SmallTicket middle = ref rightHolder.Small;
        if ((mask & 2) != 0)
            middle = ref small[0];
        ref Ticket right = ref rightHolder.Value;
        if ((mask & 4) != 0)
            right = ref rows[1];
        int[] deltas = { 12 };
        long result = UpdateArgumentList(GetLeadingValue(), ref left, ref middle, ref deltas[0], ref right);
        if (deltas[0] != 13)
            throw new Exception("Ordinary ref argument did not preserve its alias");
        CheckShortArgumentList(ref deltas[0], ref left);
        if (deltas[0] != 14)
            throw new Exception("Short mixed argument list did not preserve its alias");
        var argument = new ListValue { Deltas = deltas, Expected = 14, Increment = 8 };
        if (ReadListValue(ref left, argument) != left.Cost + argument.Increment)
            throw new Exception("Struct value argument did not survive the call");
        ref SmallTicket selected = ref SelectMiddle(ref left, ref middle, ref right);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost += 5;
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UpdateArgumentList(long first, ref Ticket left, ref SmallTicket middle, ref int delta,
                                           ref Ticket right)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        int second = ++delta;
        left.Cost += first;
        middle.Cost += second;
        right.Cost += second;
        return left.Cost + middle.Cost + right.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckShortArgumentList(ref int delta, ref Ticket row)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (row.Cost != 0)
            ++delta;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadListValue(ref Ticket row, ListValue value)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (value.Deltas[0] != value.Expected)
            throw new Exception("Struct value argument lost its managed reference");
        return row.Cost + value.Increment;
    }

    private struct ListValue
    {
        public int[] Deltas;
        public int Expected;
        public long Increment;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref SmallTicket SelectMiddle(ref Ticket left, ref SmallTicket middle, ref Ticket right)
    {
        GC.KeepAlive(left.Id + right.Id);
        return ref middle;
    }

    private interface IRefPairReceiver
    {
        ref Ticket Choose(ref Ticket left, ref Ticket right);
    }

    private delegate ref SmallTicket ListMutation(ref Ticket row, long delta, ref SmallTicket small);
    private delegate ref SmallTicket ShortListMutation(ref Ticket row, ref SmallTicket small);

    public static ref SmallTicket SelectBoundDelegateArgument(object state, ref Ticket row, long delta, ref SmallTicket small)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost += delta + (state is int value ? value : 0);
        return ref small;
    }

    private sealed class GeneralDelegateReceiver(long value)
    {
        public ref SmallTicket Select(ref Ticket row, long delta, ref SmallTicket small)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            row.Cost += delta + value;
            return ref small;
        }
    }

    private static ref SmallTicket SelectDelegateArgument(ref Ticket row, long delta, ref SmallTicket small)
    {
        row.Cost += delta;
        return ref small;
    }

    private static ref SmallTicket ThrowListMutation(ref Ticket row, long delta, ref SmallTicket small) =>
        throw new FormatException();

    private static ref SmallTicket SelectShortDelegateArgument(ref Ticket row, ref SmallTicket small)
    {
        row.Cost++;
        return ref small;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallShortListMulticast(ShortListMutation callback, Ticket[] rows, SmallTicket[] small) =>
        callback(ref rows[0], ref small[0]).Cost++;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallDelegateArgumentList(ListMutation callback, Ticket[] rows, SmallTicket[] small,
                                                 TicketHolder holder, bool useArray, bool useSmallArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        ref SmallTicket second = ref holder.Small;
        if (useSmallArray)
            second = ref small[0];
        ref SmallTicket result = ref callback(ref row, 3, ref second);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    private abstract class ListReceiver : IRefPairReceiver
    {
        public abstract long Update(ref Ticket row, long delta, ref SmallTicket small);
        public abstract ref Ticket Choose(ref Ticket left, ref Ticket right);
    }

    private sealed class FirstListReceiver : ListReceiver
    {
        public override ref Ticket Choose(ref Ticket left, ref Ticket right) => ref left;

        public override long Update(ref Ticket row, long delta, ref SmallTicket small)
        {
            row.Cost += delta;
            return row.Cost;
        }
    }

    private sealed class SecondListReceiver : ListReceiver
    {
        public override ref Ticket Choose(ref Ticket left, ref Ticket right)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            return ref right;
        }

        public override long Update(ref Ticket row, long delta, ref SmallTicket small)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            small.Cost += delta;
            return small.Cost;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CallVirtualArgumentList(ListReceiver receiver, Ticket[] rows, SmallTicket[] small) =>
        receiver.Update(ref rows[0], 7, ref small[0]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallVirtualRefPair(ListReceiver receiver, Ticket[] rows, TicketHolder leftHolder,
                                           TicketHolder rightHolder, bool useLeftArray, bool useRightArray,
                                           bool interfaceCall)
    {
        ref Ticket left = ref leftHolder.Value;
        if (useLeftArray)
            left = ref rows[0];
        ref Ticket right = ref rightHolder.Value;
        if (useRightArray)
            right = ref rows[1];
        ref Ticket selected = ref (interfaceCall
            ? ref ((IRefPairReceiver)receiver).Choose(ref left, ref right)
            : ref receiver.Choose(ref left, ref right));
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ChangeDifferentRows(Ticket[] full, SmallTicket[] small, TicketHolder holder,
                                            bool useLeftArray, bool useRightArray)
    {
        ref Ticket left = ref holder.Value;
        if (useLeftArray)
            left = ref full[0];
        ref SmallTicket right = ref holder.Small;
        if (useRightArray)
            right = ref small[0];
        AddDifferentRows(ref left, ref right);
        SelectDifferentRows(ref left, ref right).Cost += 5;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddDifferentRows(ref Ticket left, ref SmallTicket right)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        left.Cost += right.Cost;
        right.Cost += 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref TLeft SelectDifferentRows<TLeft, TRight>(ref TLeft left, ref TRight right)
    {
        TRight snapshot = right;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        right = snapshot;
        return ref left;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallWithMixedRefs(Ticket[] rows, TicketHolder holder, bool reverse, int index)
    {
        ref Ticket row = ref rows[index];
        if (index == 1)
        {
            row = ref rows[1];
            ObserveFlow();
        }
        if (reverse)
            Swap(ref holder.Value, ref row);
        else
            Swap(ref row, ref holder.Value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CallWithTwoMixedRefs(Ticket[] left, TicketHolder leftHolder, bool leftArray,
                                             Ticket[] right, TicketHolder rightHolder, bool rightArray, int rightIndex)
    {
        ref Ticket a = ref leftHolder.Value;
        if (leftArray)
        {
            a = ref left[0];
            ObserveFlow();
        }
        ref Ticket b = ref rightHolder.Value;
        if (rightArray)
        {
            b = ref right[rightIndex];
            ObserveFlow();
        }
        Swap(ref a, ref b);
    }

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
        Mutate(ref row, 1, 0);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket SelectArrayGetter(Ticket[] rows, TicketHolder holder, bool useArray)
    {
        if (useArray)
            return ref rows[1];
        return ref holder.Value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseReadonlyIdentity(in Ticket row)
    {
        ref Ticket mutable = ref Unsafe.AsRef(in row);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        mutable.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckRefIdentity(Ticket[] rows, TicketHolder holder)
    {
        Ticket[] otherRows = [rows[0]];
        for (int mask = 0; mask < 4; mask++)
            CheckRefIdentityPair(rows, otherRows, holder, mask);
        ref Ticket nullable = ref rows[0];
        if (Unsafe.IsNullRef(ref nullable))
            throw new Exception("A captured row ref cannot be null");
        nullable = ref Unsafe.NullRef<Ticket>();
        if (!Unsafe.IsNullRef(ref nullable) || !Unsafe.AreSame(ref nullable, ref Unsafe.NullRef<Ticket>()))
            throw new Exception("An ordinary null byref lost its identity");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckRefIdentityPair(Ticket[] rows, Ticket[] otherRows, TicketHolder holder, int mask)
    {
        bool leftInArray = (mask & 1) != 0;
        bool rightInArray = (mask & 2) != 0;
        ref Ticket left = ref holder.Value;
        if (leftInArray)
            left = ref rows[0];
        ref Ticket right = ref holder.Value;
        if (rightInArray)
            right = ref rows[0];
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (Unsafe.AreSame(ref left, ref right) != (leftInArray == rightInArray) ||
            Unsafe.AreSame(ref left, ref rows[1]) ||
            Unsafe.AreSame(ref left, ref otherRows[0]) ||
            Unsafe.IsNullRef(ref right))
            throw new Exception("Incorrect identity for a managed row ref");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseReboundRow(Ticket[] rows, TicketHolder holder, bool selectArray)
    {
        ref Ticket result = ref RebindRow(ref rows[0], rows, holder, selectArray);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket RebindRow(ref Ticket row, Ticket[] rows, TicketHolder holder, bool selectArray)
    {
        row = ref (selectArray ? ref rows[1] : ref holder.Value);
        try
        {
            row = ref rows[rows.Length];
        }
        catch (IndexOutOfRangeException)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseShortReboundRow(Ticket[] rows, TicketHolder holder)
    {
        ref Ticket result = ref RebindShortRow(ref rows[0], holder);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        result.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Ticket RebindShortRow(ref Ticket row, TicketHolder holder)
    {
        row = ref holder.Value;
        return ref row;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseDifferentRefResult(Ticket[] rows, SmallTicket[] small, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        ref long cost = ref ReturnCostField(ref row);
        ref SmallTicket otherRow = ref ReturnSmallRow(ref row, small);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        cost += 2;
        otherRow.Cost += 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref long ReturnCostField(ref Ticket row) => ref row.Cost;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref SmallTicket ReturnSmallRow(ref Ticket row, SmallTicket[] small)
    {
        GC.KeepAlive(row.Id);
        return ref small[0];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseReturnedRefHolder(Ticket[] rows, TicketHolder holder, bool useArray)
    {
        ref Ticket row = ref holder.Value;
        if (useArray)
            row = ref rows[0];
        TicketRefField value = MakeRefHolder(ref row);
        AdvanceWithHolder(ref row, value);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        value.Row.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TicketRefField MakeRefHolder(ref Ticket row) => new TicketRefField { Row = ref row };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AdvanceWithHolder(ref Ticket row, TicketRefField value)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        row.Cost++;
        value.Row.Cost += 2;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UseRefField(Ticket[] rows, TicketHolder holder)
    {
        TicketRefField slot = default;
        slot.Row = ref rows[1];
        TicketRefField copy = slot;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        ChangeFieldAcrossCall(copy);
        slot.Row = ref holder.Value;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        slot.Row.Cost += 4;
        GenericRefField<Ticket> generic = default;
        generic.Row = ref copy.Row;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        generic.Row.Cost++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ChangeFieldAcrossCall(TicketRefField value)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        value.Row.Cost += 8;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Mutate(ref Ticket row, long delta, long extra) => row.Cost += delta + extra;
}
