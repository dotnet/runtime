// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

// The first two tests cover reusing a CSE definition's store local when the local has other
// definitions. Uses of each local are separated by control flow because
// consecutive reads let Roslyn forward the value through a stack dup, which
// the importer spills to a fresh lone-definition temp, and the shape under
// test never forms.

namespace StoreLocalTempReuse
{
    public class StoreLocalTempReuse
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Consume(int value)
        {
        }

        // The store of a * a + a kills the earlier definition of x on every
        // path to every use, so x is reusable as the CSE temp even though it
        // has another definition.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static int PriorDefKilledByStore(bool t, int a, int b)
        {
            int x = b + 1;
            if (t)
            {
                Consume(x);
            }
            Consume(x);
            x = a * a + a;
            if (t)
            {
                Consume(x);
            }
            Consume(x);
            return a * a + a;
        }

        // The later definition of x sits on a path that does not dominate the
        // final expression, and x is dead at the join, so pruned SSA has no
        // phi there. x must not become the CSE temp: on the taken path it
        // holds b + 3 when the final expression is evaluated.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static int NonDominatingDefReachesUse(bool t, bool u, int a, int b)
        {
            int x = a * a + a;
            if (t)
            {
                Consume(x);
            }
            Consume(x);
            if (t)
            {
                x = b + 3;
                if (u)
                {
                    Consume(x);
                }
                Consume(x);
            }
            return a * a + a;
        }

        // Math.Min prevents loop cloning from hiding the CSE across the loop exit.
        // When CSE reuses i for prior + 1, IV widening must preserve i on exit.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static int SpanDoWhile(Span<int> span, int start, int limit)
        {
            int i = start;
            int prior;
            do
            {
                Consume(span[i]);
                prior = i;
                i++;
                Consume(prior + 1);
            } while (i < Math.Min(limit, span.Length));

            return prior + 1;
        }

        private static class Fields
        {
            public static int A;
            public static int B;

            static Fields()
            {
                A = 12;
                B = 34;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Add(int x, int y) => x + y;

        // The first pass shares the class initialization helper. On the second
        // pass the load of B and its enclosing comma can be the same CSE.
        // The comma must not read the argument temp before it is assigned.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static int EnclosingCommaUse() => Add(Fields.A, Fields.B);

        [Fact]
        public static void TestEntryPoint()
        {
            const int expected = 5 * 5 + 5;
            Assert.Equal(expected, PriorDefKilledByStore(false, 5, 9));
            Assert.Equal(expected, PriorDefKilledByStore(true, 5, 9));
            Assert.Equal(expected, NonDominatingDefReachesUse(false, false, 5, 1000));
            Assert.Equal(expected, NonDominatingDefReachesUse(true, false, 5, 1000));
            Assert.Equal(expected, NonDominatingDefReachesUse(true, true, 5, 1000));
            Assert.Equal(5, SpanDoWhile(new int[8], 1, 5));
            Assert.Equal(46, EnclosingCommaUse());
        }
    }
}
