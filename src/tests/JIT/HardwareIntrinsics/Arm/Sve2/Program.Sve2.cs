// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

namespace JIT.HardwareIntrinsics.Arm._Sve2
{
    public static partial class Program
    {
        static Program()
        {
            JIT.HardwareIntrinsics.Arm.Program.PrintSupportedIsa();
        }

        public static bool IsSve2Supported => Sve2.IsSupported;

        [ConditionalFact(typeof(Program), nameof(IsSve2Supported))]
        public static void ConditionalSelectMixedWidthConvert()
        {
            float[] evenValues = new float[Vector<float>.Count];
            float[] fallbackFloatValues = new float[Vector<float>.Count];
            float[] oddMaskFloatValues = new float[Vector<float>.Count];

            for (int i = 0; i < evenValues.Length; i++)
            {
                evenValues[i] = 100f * (i + 1);
                fallbackFloatValues[i] = 10f * (i + 1);
                oddMaskFloatValues[i] = (i & 1) != 0 ? 1f : 0f;
            }

            double[] doubleValues = new double[Vector<double>.Count];
            double[] maskDoubleValues = new double[Vector<double>.Count];
            double[] fallbackDoubleValues = new double[Vector<double>.Count];

            for (int i = 0; i < doubleValues.Length; i++)
            {
                doubleValues[i] = 7.5 + i;
                maskDoubleValues[i] = (i & 1) == 0 ? 1.0 : 0.0;
                fallbackDoubleValues[i] = 1000.0 * (i + 1);
            }

            Vector<float> even = new Vector<float>(evenValues);
            Vector<float> fallbackFloat = new Vector<float>(fallbackFloatValues);
            Vector<float> maskOddFloat = new Vector<float>(oddMaskFloatValues);
            Vector<double> inputDouble = new Vector<double>(doubleValues);
            Vector<double> maskDouble = new Vector<double>(maskDoubleValues);
            Vector<double> fallbackDouble = new Vector<double>(fallbackDoubleValues);

            Assert.Equal(
                Sve.ConditionalSelect(maskOddFloat, NoInlineConvertToSingleOdd(even, inputDouble), fallbackFloat),
                SelectConvertToSingleOdd(maskOddFloat, even, inputDouble, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskOddFloat, NoInlineConvertToSingleOddRoundToOdd(even, inputDouble), fallbackFloat),
                SelectConvertToSingleOddRoundToOdd(maskOddFloat, even, inputDouble, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskOddFloat, Vector.AsVectorSingle(NoInlineConvertToDoubleOdd(even)), fallbackFloat),
                SelectConvertToDoubleOddAsFloat(maskOddFloat, even, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskDouble, NoInlineConvertToDoubleOdd(even), fallbackDouble),
                SelectConvertToDoubleOdd(maskDouble, even, fallbackDouble));

            Assert.Equal(
                Sve.ConditionalSelect(maskDouble, Vector.AsVectorDouble(NoInlineConvertToSingleOdd(even, inputDouble)), fallbackDouble),
                SelectConvertToSingleOddAsDouble(maskDouble, even, inputDouble, fallbackDouble));

            Assert.Equal(
                Sve.ConditionalSelect(maskOddFloat, NoInlineConvertToSingleEvenRoundToOdd(inputDouble), fallbackFloat),
                SelectConvertToSingleEvenRoundToOdd(maskOddFloat, inputDouble, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskDouble, Vector.AsVectorDouble(NoInlineConvertToSingleEvenRoundToOdd(inputDouble)), fallbackDouble),
                SelectConvertToSingleEvenRoundToOddAsDouble(maskDouble, inputDouble, fallbackDouble));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> NoInlineConvertToSingleOdd(Vector<float> even, Vector<double> value) =>
            Sve2.ConvertToSingleOdd(even, value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> NoInlineConvertToSingleOddRoundToOdd(Vector<float> even, Vector<double> value) =>
            Sve2.ConvertToSingleOddRoundToOdd(even, value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> NoInlineConvertToDoubleOdd(Vector<float> value) =>
            Sve2.ConvertToDoubleOdd(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> NoInlineConvertToSingleEvenRoundToOdd(Vector<double> value) =>
            Sve2.ConvertToSingleEvenRoundToOdd(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToSingleOdd(Vector<float> mask, Vector<float> even, Vector<double> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Sve2.ConvertToSingleOdd(even, value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToSingleOddRoundToOdd(Vector<float> mask, Vector<float> even, Vector<double> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Sve2.ConvertToSingleOddRoundToOdd(even, value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToDoubleOddAsFloat(Vector<float> mask, Vector<float> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorSingle(Sve2.ConvertToDoubleOdd(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> SelectConvertToDoubleOdd(Vector<double> mask, Vector<float> value, Vector<double> fallback) =>
            Sve.ConditionalSelect(mask, Sve2.ConvertToDoubleOdd(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> SelectConvertToSingleOddAsDouble(Vector<double> mask, Vector<float> even, Vector<double> value, Vector<double> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorDouble(Sve2.ConvertToSingleOdd(even, value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToSingleEvenRoundToOdd(Vector<float> mask, Vector<double> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Sve2.ConvertToSingleEvenRoundToOdd(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> SelectConvertToSingleEvenRoundToOddAsDouble(Vector<double> mask, Vector<double> value, Vector<double> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorDouble(Sve2.ConvertToSingleEvenRoundToOdd(value)), fallback);
    }
}
