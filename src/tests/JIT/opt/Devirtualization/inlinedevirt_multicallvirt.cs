// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace InlineDevirtMultiCallvirtTest
{
    public interface IMultiCalc
    {
        int A { get; set; }
        int B { get; set; }
        int C { get; set; }
        int Step(int x);
    }

    public sealed class FastCalc : IMultiCalc
    {
        private int _a;
        private int _b;
        private int _c;

        public FastCalc(int a, int b, int c)
        {
            _a = a;
            _b = b;
            _c = c;
        }

        public int A { get => _a; set => _a = value; }
        public int B { get => _b; set => _b = value; }
        public int C { get => _c; set => _c = value; }
        public int Step(int x) => (_a ^ x) + _b - _c;
    }

    public struct ConstrainedCalc : IMultiCalc
    {
        public int A { get; set; }
        public int B { get; set; }
        public int C { get; set; }
        public int Step(int x) => A + B + C + x;
    }

    public class Test_inlinedevirt_multicallvirt
    {
        static int ComputeMultiVirt(IMultiCalc calc, int x)
        {
            int a = calc.A;
            int b = calc.B;
            int c = calc.C;
            calc.A = a + x;
            calc.B = b ^ (x + 1);
            calc.C = c + (a & 7);
            return calc.Step(x) + calc.A + calc.B + calc.C;
        }

        static int ComputeLoopVirt(IMultiCalc calc, int count)
        {
            int sum = 0;
            for (int i = 0; i < count; i++)
            {
                calc.A = calc.A + 1;
                sum += calc.Step(i);
            }
            return sum;
        }

        static int ComputeWithSwitch(IMultiCalc calc, int mode)
        {
            switch (mode)
            {
                case 0: return calc.A + calc.B;
                case 1: return calc.B + calc.C;
                case 2: return calc.C + calc.Step(mode);
                case 3: return calc.A ^ calc.C;
                case 4: return calc.Step(1) + calc.Step(2);
                default: return calc.A + calc.B + calc.C;
            }
        }

        static int ComputeSealedSig(FastCalc calc, int x)
        {
            calc.A = calc.A + x;
            calc.B = calc.B + 1;
            return calc.Step(x) + calc.C;
        }

        static int ComputeConstrained<T>(ref T calc, int x) where T : struct, IMultiCalc
        {
            calc.A = calc.A + x;
            return calc.Step(x) + calc.B + calc.C;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerMultiVirt(int x)
        {
            FastCalc c = new FastCalc(10, 20, 5);
            return ComputeMultiVirt(c, x);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerLoopVirt(int count)
        {
            FastCalc c = new FastCalc(3, 7, 2);
            return ComputeLoopVirt(c, count);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerNullReceiver(FastCalc c, int x)
        {
            return ComputeMultiVirt(c, x);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerSwitch(int mode)
        {
            FastCalc c = new FastCalc(4, 9, 1);
            return ComputeWithSwitch(c, mode);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerSealedSig(int x)
        {
            FastCalc c = new FastCalc(2, 5, 3);
            return ComputeSealedSig(c, x);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CallerConstrained(int x)
        {
            ConstrainedCalc c = new ConstrainedCalc { A = 1, B = 2, C = 3 };
            return ComputeConstrained(ref c, x);
        }

        [Fact]
        public static int TestEntryPoint()
        {
            if (CallerMultiVirt(4) != 58) return 1;
            if (CallerLoopVirt(4) != 36) return 2;

            bool threw = false;
            try
            {
                FastCalc nullCalc = null!;
                CallerNullReceiver(nullCalc, 1);
            }
            catch (NullReferenceException)
            {
                threw = true;
            }
            if (!threw) return 3;

            if (CallerSwitch(2) != 15) return 4;
            if (CallerSealedSig(3) != 12) return 5;
            if (CallerConstrained(5) != 21) return 6;

            return 100;
        }
    }
}
