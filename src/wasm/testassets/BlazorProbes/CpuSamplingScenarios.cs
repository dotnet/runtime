// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BlazorBasicTestApp
{
    internal static unsafe class CpuSamplingScenarios
    {
        private struct References
        {
            public object First, Second, Third, Fourth;
        }

        private sealed class Holder
        {
            public References Value;
        }

        public static void Run(int value)
        {
            var marker = new object();
            var source = new Holder { Value = new References { First = marker, Second = marker, Third = marker, Fourth = marker } };
            var destination = new Holder();
            if (!ReferenceEquals(CopyReferences(destination, source, value != 0), marker) ||
                !ReferenceEquals(destination.Value.Second, marker) ||
                !ReferenceEquals(destination.Value.Third, marker))
                throw new InvalidOperationException("NoGC reference copy failed");

            if (FinallyAndFilter() != 11)
                throw new InvalidOperationException("Nested finally/filter failed");

            delegate* unmanaged<int, int> callback = &ReversePInvokeTarget;
            if (callback(value) != unchecked(value + 1))
                throw new InvalidOperationException("Reverse P/Invoke callback failed");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object CopyReferences(Holder destination, Holder source, bool first)
        {
            destination.Value = source.Value;
            if (first)
                return destination.Value.First;
            return destination.Value.Fourth;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int FinallyAndFilter()
        {
            int state = 0;
            try
            {
                try
                {
                    throw new InvalidOperationException();
                }
                finally
                {
                    state++;
                }
            }
            catch (InvalidOperationException exception) when (Filter(exception, ref state))
            {
                return state;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Filter(Exception exception, ref int state)
        {
            state += 10;
            return exception is InvalidOperationException;
        }

        [UnmanagedCallersOnly]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReversePInvokeTarget(int value) => unchecked(value + 1);
    }
}

namespace BlazorBasicTestApp.Pages
{
    public partial class Counter
    {
        static partial void RunCpuSamplingScenarios(int value) => CpuSamplingScenarios.Run(value);
    }
}
