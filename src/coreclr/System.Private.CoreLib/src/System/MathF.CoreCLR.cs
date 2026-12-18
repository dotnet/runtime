// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*============================================================
**
** Purpose: Some single-precision floating-point math operations
**
===========================================================*/

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System
{
    public static partial class MathF
    {
        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Acos(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Acosh(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Asin(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Asinh(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Atan(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Atanh(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Atan2(float y, float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Cbrt(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Ceiling(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Cos(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Cosh(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Exp(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Floor(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float FusedMultiplyAdd(float x, float y, float z);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Log(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Log2(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Log10(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Pow(float x, float y);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Sin(float x);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static (float Sin, float Cos) SinCos(float x)
        {
            if (RuntimeHelpers.IsKnownConstant(x))
            {
                return (Sin(x), Cos(x));
            }

            float sin, cos;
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
        public static extern safe float Sinh(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Sqrt(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Tan(float x);

        // SAFETY: No memory access or side-effects.
        [Intrinsic]
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe float Tanh(float x);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe float ModF(float x, float* intptr);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void SinCos(float x, float* sin, float* cos);
    }
}
