// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*============================================================
**
**
**
** Purpose: Some floating-point math operations
**
**
===========================================================*/

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System
{
    public static partial class Math
    {
        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Acos(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Acosh(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Asin(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Asinh(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Atan(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Atanh(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Atan2(double y, double x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Cbrt(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Ceiling(double a);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Cos(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Cosh(double value);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Exp(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Floor(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double FusedMultiplyAdd(double x, double y, double z);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Log(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Log2(double x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Log10(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Pow(double x, double y);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Sin(double a);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static (double Sin, double Cos) SinCos(double x)
        {
            if (RuntimeHelpers.IsKnownConstant(x))
            {
                return (Sin(x), Cos(x));
            }

            double sin, cos;
            // SAFETY: To be audited
            unsafe
            {
                SinCos(x, &sin, &cos);
            }
            return (sin, cos);
        }

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Sinh(double value);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Sqrt(double d);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Tan(double a);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe double Tanh(double value);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe double ModF(double x, double* intptr);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void SinCos(double x, double* sin, double* cos);
    }
}
