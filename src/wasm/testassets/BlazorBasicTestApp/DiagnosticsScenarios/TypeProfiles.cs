// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

namespace BlazorBasicTestApp;

public static partial class WasmPgoScenarios
{
    private interface ITarget { }
    private sealed class CastHot : ITarget { }
    private sealed class CastCold : ITarget { }

    private interface IReceiver { int Run(); }
    private abstract class Receiver : IReceiver { public abstract int Run(); }
    private sealed class ReceiverHot : Receiver
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public override int Run() => 10;
    }
    private sealed class ReceiverCold : Receiver
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public override int Run() => 20;
    }

    private sealed class DelegateReceiver
    {
        private readonly int _offset;
        public int Calls { get; private set; }

        public DelegateReceiver(int offset) => _offset = offset;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int DelegateHot(int value)
        {
            Calls++;
            return _offset + value + 731;
        }

        public int DelegateCold(int value)
        {
            Calls++;
            return _offset - value;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ITarget? ProfiledCast(object? input) => input as ITarget;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ProfiledInterface(IReceiver input) => input.Run() + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ProfiledVirtual(Receiver input) => input.Run() + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ProfiledDelegate(Func<int, int> target, int value) => target(value) ^ 1;

    private static int StaticDelegateTarget(int value) => 2 * value;

    public static void CheckTypes(int iteration)
    {
        bool hot = iteration < 4;
        Receiver receiver = hot ? new ReceiverHot() : new ReceiverCold();
        int expected = hot ? 11 : 21;
        if (ProfiledInterface(receiver) != expected || ProfiledVirtual(receiver) != expected)
            throw new Exception("Dispatch returned the wrong result.");

        var target = new DelegateReceiver(200);
        Func<int, int> callback = hot ? target.DelegateHot : target.DelegateCold;
        if (ProfiledDelegate(callback, iteration) != ((hot ? 931 + iteration : 200 - iteration) ^ 1))
            throw new Exception("Delegate dispatch returned the wrong result.");

        if (iteration >= 5)
        {
            if (ProfiledCast(null) is not null || ProfiledCast(new object()) is not null)
                throw new Exception("Cast did not preserve the null or miss path.");

            var multicastHot = new DelegateReceiver(200);
            var multicastCold = new DelegateReceiver(200);
            Func<int, int> multicast = multicastHot.DelegateHot;
            multicast += multicastCold.DelegateCold;
            if (ProfiledDelegate(multicast, iteration) != ((200 - iteration) ^ 1) ||
                multicastHot.Calls != 1 || multicastCold.Calls != 1 ||
                ProfiledDelegate(StaticDelegateTarget, iteration) != (2 * iteration ^ 1))
                throw new Exception("Delegate dispatch did not preserve the multicast or static fallback.");

            try
            {
                ProfiledDelegate(null!, iteration);
                throw new Exception("A null delegate did not throw.");
            }
            catch (NullReferenceException)
            {
            }
        }
        else
        {
            object input = hot ? new CastHot() : new CastCold();
            if (!ReferenceEquals(input, ProfiledCast(input)))
                throw new Exception("Cast did not return the input object.");
        }
    }
}
