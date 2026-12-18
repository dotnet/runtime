// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;


namespace System
{
    /// <summary>
    /// Math helpers for generated code. The helpers here are referenced by the runtime.
    /// </summary>
    public static partial class Math
    {
        [StackTraceHidden]
        internal static int DivInt32(int dividend, int divisor)
        {
            if ((uint)(divisor + 1) <= 1) // Unsigned test for divisor in [-1 .. 0]
            {
                if (divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }
                else if (divisor == -1)
                {
                    if (dividend == int.MinValue)
                    {
                        ThrowHelper.ThrowOverflowException();
                    }
                    return -dividend;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return DivInt32Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static uint DivUInt32(uint dividend, uint divisor)
        {
            if (divisor == 0)
            {
                ThrowHelper.ThrowDivideByZeroException();
            }

            // SAFETY: To be audited
            unsafe
            {
                return DivUInt32Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static long DivInt64(long dividend, long divisor)
        {
            if ((int)((ulong)divisor >> 32) == (int)(((ulong)(int)divisor) >> 32))
            {
                if ((int)divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }

                if ((int)divisor == -1)
                {
                    if (dividend == long.MinValue)
                    {
                        ThrowHelper.ThrowOverflowException();
                    }
                    return -dividend;
                }

                // Check for -ive or +ive numbers in the range -2**31 to 2**31
                if ((int)((ulong)dividend >> 32) == (int)(((ulong)(int)dividend) >> 32))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return DivInt32Internal((int)dividend, (int)divisor);
                    }
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return DivInt64Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static ulong DivUInt64(ulong dividend, ulong divisor)
        {
            if ((int)(divisor >> 32) == 0)
            {
                if ((uint)divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }

                if ((int)(dividend >> 32) == 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return DivUInt32Internal((uint)dividend, (uint)divisor);
                    }
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return DivUInt64Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static int ModInt32(int dividend, int divisor)
        {
            if ((uint)(divisor + 1) <= 1) // Unsigned test for divisor in [-1 .. 0]
            {
                if (divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }
                else if (divisor == -1)
                {
                    if (dividend == int.MinValue)
                    {
                        ThrowHelper.ThrowOverflowException();
                    }
                    return 0;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return ModInt32Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static uint ModUInt32(uint dividend, uint divisor)
        {
            if (divisor == 0)
            {
                ThrowHelper.ThrowDivideByZeroException();
            }

            // SAFETY: To be audited
            unsafe
            {
                return ModUInt32Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static long ModInt64(long dividend, long divisor)
        {
            if ((int)((ulong)divisor >> 32) == (int)(((ulong)(int)divisor) >> 32))
            {
                if ((int)divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }

                if ((int)divisor == -1)
                {
                    if (dividend == long.MinValue)
                    {
                        ThrowHelper.ThrowOverflowException();
                    }
                    return 0;
                }

                if ((int)((ulong)dividend >> 32) == (int)(((ulong)(int)dividend) >> 32))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return ModInt32Internal((int)dividend, (int)divisor);
                    }
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return ModInt64Internal(dividend, divisor);
            }
        }

        [StackTraceHidden]
        internal static ulong ModUInt64(ulong dividend, ulong divisor)
        {
            if ((int)(divisor >> 32) == 0)
            {
                if ((uint)divisor == 0)
                {
                    ThrowHelper.ThrowDivideByZeroException();
                }

                if ((int)(dividend >> 32) == 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return ModUInt32Internal((uint)dividend, (uint)divisor);
                    }
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return ModUInt64Internal(dividend, divisor);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int DivInt32Internal(int dividend, int divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe uint DivUInt32Internal(uint dividend, uint divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe long DivInt64Internal(long dividend, long divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe ulong DivUInt64Internal(ulong dividend, ulong divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int ModInt32Internal(int dividend, int divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe uint ModUInt32Internal(uint dividend, uint divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe long ModInt64Internal(long dividend, long divisor);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe ulong ModUInt64Internal(ulong dividend, ulong divisor);
    }
}
