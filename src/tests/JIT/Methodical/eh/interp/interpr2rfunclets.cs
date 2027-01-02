// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Exercises exception handling that interleaves interpreter and R2R (or JIT) frames and
// funclets. InterpretedFunctionThatThrows is forced to be interpreted (via BypassReadyToRun)
// when the test is R2R compiled, so unwinding crosses the interpreter/compiled boundary
// repeatedly: a throw out of interpreted code propagates through a compiled finally, which
// itself calls interpreted code that throws and is caught inside the funclet, before the
// original exception is finally caught in the outer compiled frame.

using System;
using System.Collections.Generic;
using System.Runtime;
using System.Runtime.CompilerServices;
using Xunit;

namespace Test_interp_r2r_funclets
{
    public static class InterpR2RFunclets
    {
        private const int ExpectedValue = 0x1234567;

        private static int s_staticValue;

        [Fact]
        public static void TestInterleavedInterpreterAndR2RFunclets()
        {
            s_staticValue = 0;
            Assert.Equal(ExpectedValue, R2RFunction());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int R2RFunction()
        {
            try
            {
                try
                {
                    InterpretedFunctionThatThrows();
                }
                finally
                {
                    try
                    {
                        // Throw and catch entirely within the finally funclet, which itself
                        // runs while the exception from the inner try is in flight.
                        InterpretedFunctionThatThrows();
                    }
                    catch
                    {
                        // Swallowed inside the funclet.
                    }
                }
            }
            catch
            {
                return s_staticValue;
            }

            return -1;
        }

        // Forced to be interpreted when the test is R2R compiled so that the throw originates
        // in interpreted code and must unwind through compiled funclets.
        [BypassReadyToRun]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InterpretedFunctionThatThrows()
        {
            s_staticValue = ExpectedValue;
            throw new Exception();
        }

        // Exceptions that the runtime raises for the interpreted code itself (null checks, overflow, division,
        // array access) take a different path into exception handling than an explicit throw.
        public enum Fault
        {
            NullReference,
            Overflow,
            DivideByZero,
            IndexOutOfRange,
            ArrayTypeMismatch,
        }

        private static readonly List<string> s_events = new();
        private static object s_null;
        private static int s_zero;
        private static int s_max = int.MaxValue;
        private static readonly int[] s_ints = new int[1];
        private static readonly object[] s_strings = new string[1];

        public static IEnumerable<object[]> Faults()
        {
            yield return new object[] { Fault.NullReference, typeof(NullReferenceException) };
            yield return new object[] { Fault.Overflow, typeof(OverflowException) };
            yield return new object[] { Fault.DivideByZero, typeof(DivideByZeroException) };
            yield return new object[] { Fault.IndexOutOfRange, typeof(IndexOutOfRangeException) };
            yield return new object[] { Fault.ArrayTypeMismatch, typeof(ArrayTypeMismatchException) };
        }

        [Theory]
        [MemberData(nameof(Faults))]
        public static void TestFaultInInterpretedCodeUnderR2RFrames(Fault fault, Type expected)
        {
            s_events.Clear();
            Exception fromR2R = R2RCatch(fault);
            Assert.IsType(expected, fromR2R);
            Assert.Contains(nameof(InterpretedFault), fromR2R.StackTrace);
            Assert.Contains(nameof(R2RFinally), fromR2R.StackTrace);
            Assert.Equal("filter,nested,r2r-finally,interp-finally,r2r-catch", string.Join(",", s_events));

            s_events.Clear();
            Exception fromInterpreter = InterpretedCatch(fault);
            Assert.IsType(expected, fromInterpreter);
            Assert.Contains(nameof(InterpretedFault), fromInterpreter.StackTrace);
            Assert.Equal("nested,r2r-finally,rethrow,interp-catch", string.Join(",", s_events));
        }

        [BypassReadyToRun]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int InterpretedFault(Fault fault)
        {
            switch (fault)
            {
                case Fault.NullReference:
                    return ((int[])s_null).Length;
                case Fault.Overflow:
                    return checked(s_max + s_max);
                case Fault.DivideByZero:
                    return s_max / s_zero;
                case Fault.IndexOutOfRange:
                    return s_ints[s_max];
                case Fault.ArrayTypeMismatch:
                    s_strings[0] = new object();
                    break;
            }

            return 0;
        }

        // The finally raises and catches a second fault while the first one is in flight.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int R2RFinally(Fault fault)
        {
            try
            {
                return InterpretedFault(fault);
            }
            finally
            {
                try
                {
                    InterpretedFault(Fault.DivideByZero);
                }
                catch (DivideByZeroException)
                {
                    s_events.Add("nested");
                }

                s_events.Add("r2r-finally");
            }
        }

        [BypassReadyToRun]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int InterpretedFinally(Fault fault)
        {
            try
            {
                return R2RFinally(fault);
            }
            finally
            {
                s_events.Add("interp-finally");
            }
        }

        [BypassReadyToRun]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool InterpretedFilter()
        {
            s_events.Add("filter");
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception R2RCatch(Fault fault)
        {
            try
            {
                InterpretedFinally(fault);
            }
            catch (Exception e) when (InterpretedFilter())
            {
                s_events.Add("r2r-catch");
                return e;
            }

            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void R2RRethrow(Fault fault)
        {
            try
            {
                R2RFinally(fault);
            }
            catch
            {
                s_events.Add("rethrow");
                throw;
            }
        }

        [BypassReadyToRun]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception InterpretedCatch(Fault fault)
        {
            try
            {
                R2RRethrow(fault);
            }
            catch (Exception e)
            {
                s_events.Add("interp-catch");
                return e;
            }

            return null;
        }
    }
}
