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
}

internal sealed class AddingRowRef : PolymorphicRowRef
{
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
        var openMethod = typeof(FinalRowRefReceiver).GetMethod(nameof(FinalRowRefReceiver.Update))!;
        var openInstance = (OpenMutation)openMethod.CreateDelegate(typeof(OpenMutation));
        if (CallOpenInstance(openInstance, closedA, closedRows) != initial.Cost + 17 ||
            CallOpenInstance(openInstance, closedB, closedRows) != initial.Cost + 46 ||
            closedA.Calls != 4 || closedB.Calls != 3)
            return 87;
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
        foreach (bool useArray in new[] { false, true })
        {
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

        PassRef(rows, 1);
        return rows[1].Cost == 83 ? 0 : 10;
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

    private static Ticket[] multicastOtherRows = Array.Empty<Ticket>();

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
        long result = UpdateArgumentList(GetLeadingValue(), ref left, ref middle, 13, ref right);
        ref SmallTicket selected = ref SelectMiddle(ref left, ref middle, ref right);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        selected.Cost += 5;
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UpdateArgumentList(long first, ref Ticket left, ref SmallTicket middle, long second,
                                           ref Ticket right)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        left.Cost += first;
        middle.Cost += second;
        right.Cost += second;
        return left.Cost + middle.Cost + right.Cost;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref SmallTicket SelectMiddle(ref Ticket left, ref SmallTicket middle, ref Ticket right)
    {
        GC.KeepAlive(left.Id + right.Id);
        return ref middle;
    }

    private abstract class ListReceiver
    {
        public abstract long Update(ref Ticket row, long delta, ref SmallTicket small);
    }

    private sealed class FirstListReceiver : ListReceiver
    {
        public override long Update(ref Ticket row, long delta, ref SmallTicket small)
        {
            row.Cost += delta;
            return row.Cost;
        }
    }

    private sealed class SecondListReceiver : ListReceiver
    {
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
    private static void Mutate(ref Ticket row, long delta, long extra) => row.Cost += delta + extra;
}
