// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

namespace JIT.HardwareIntrinsics.Arm._Sve
{
    public static partial class Program
    {
        static Program()
        {
            JIT.HardwareIntrinsics.Arm.Program.PrintSupportedIsa();
        }

        public static bool IsSveSupported => Sve.IsSupported;

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void NestedConditionalSelectDifferentElementSize()
        {
            int[] input = new int[Vector<int>.Count];
            int[] fallback = new int[Vector<int>.Count];
            int[] expected = new int[Vector<int>.Count];

            for (int i = 0; i < input.Length; i++)
            {
                input[i] = -(i + 1);
                fallback[i] = 10 * (i + 1);
                expected[i] = i % 2 == 0 ? i + 1 : fallback[i];
            }

            Assert.Equal(new Vector<int>(expected), SelectNestedInt(CreateOuterMask(), new Vector<int>(input), new Vector<int>(fallback)));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void NestedConditionalSelectDifferentElementSizeWithAllTrueInnerMask()
        {
            int[] input = new int[Vector<int>.Count];
            int[] fallback = new int[Vector<int>.Count];
            int[] expected = new int[Vector<int>.Count];

            for (int i = 0; i < input.Length; i++)
            {
                input[i] = i % 2 == 0 ? -(i + 1) : i + 1;
                fallback[i] = 10 * (i + 1);
                expected[i] = Math.Abs(input[i]);
            }

            Assert.Equal(new Vector<int>(expected), SelectNestedIntAllTrue(CreateOuterMask(), new Vector<int>(input), new Vector<int>(fallback)));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void NestedConditionalSelectDifferentElementSizeFloat()
        {
            float[] input = new float[Vector<float>.Count];
            float[] fallback = new float[Vector<float>.Count];
            float[] expected = new float[Vector<float>.Count];

            for (int i = 0; i < input.Length; i++)
            {
                input[i] = -(i + 1);
                fallback[i] = 10 * (i + 1);
                expected[i] = i % 2 == 0 ? i + 1 : fallback[i];
            }

            Assert.Equal(new Vector<float>(expected), SelectNestedFloat(CreateOuterMask(), new Vector<float>(input), new Vector<float>(fallback)));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void ConditionalSelectWideningConvert()
        {
            float[] inputValues = new float[Vector<float>.Count];
            float[] fallbackFloatValues = new float[Vector<float>.Count];
            float[] oddMaskFloatValues = new float[Vector<float>.Count];
            int[] fallbackIntValues = new int[Vector<int>.Count];
            int[] oddMaskIntValues = new int[Vector<int>.Count];
            uint[] fallbackUIntValues = new uint[Vector<uint>.Count];
            uint[] oddMaskUIntValues = new uint[Vector<uint>.Count];

            for (int i = 0; i < inputValues.Length; i++)
            {
                inputValues[i] = (i + 1) + 0.5f;
                fallbackFloatValues[i] = 10f * (i + 1);
                oddMaskFloatValues[i] = (i & 1) != 0 ? 1f : 0f;
                fallbackIntValues[i] = 10 * (i + 1);
                oddMaskIntValues[i] = (i & 1) != 0 ? 1 : 0;
                fallbackUIntValues[i] = (uint)(10 * (i + 1));
                oddMaskUIntValues[i] = (i & 1) != 0 ? 1u : 0u;
            }

            Vector<float> input = new Vector<float>(inputValues);
            Vector<float> maskFloat = new Vector<float>(oddMaskFloatValues);
            Vector<float> fallbackFloat = new Vector<float>(fallbackFloatValues);
            Vector<int> maskInt = new Vector<int>(oddMaskIntValues);
            Vector<int> fallbackInt = new Vector<int>(fallbackIntValues);
            Vector<uint> maskUInt = new Vector<uint>(oddMaskUIntValues);
            Vector<uint> fallbackUInt = new Vector<uint>(fallbackUIntValues);

            Assert.Equal(
                Sve.ConditionalSelect(maskFloat, Vector.AsVectorSingle(NoInlineConvertToDouble(input)), fallbackFloat),
                SelectConvertToDoubleAsFloat(maskFloat, input, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskInt, Vector.AsVectorInt32(NoInlineConvertToInt64(input)), fallbackInt),
                SelectConvertToInt64AsInt(maskInt, input, fallbackInt));

            Assert.Equal(
                Sve.ConditionalSelect(maskUInt, Vector.AsVectorUInt32(NoInlineConvertToUInt64(input)), fallbackUInt),
                SelectConvertToUInt64AsUInt(maskUInt, input, fallbackUInt));

            double[] maskDoubleValues = new double[Vector<double>.Count];
            double[] fallbackDoubleValues = new double[Vector<double>.Count];
            for (int i = 0; i < maskDoubleValues.Length; i++)
            {
                maskDoubleValues[i] = (i & 1) == 0 ? 1.0 : 0.0;
                fallbackDoubleValues[i] = 100.0 * (i + 1);
            }

            Vector<double> maskDouble = new Vector<double>(maskDoubleValues);
            Vector<double> fallbackDouble = new Vector<double>(fallbackDoubleValues);
            Assert.Equal(
                Sve.ConditionalSelect(maskDouble, NoInlineConvertToDouble(input), fallbackDouble),
                SelectConvertToDouble(maskDouble, input, fallbackDouble));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void ConditionalSelectNarrowingConvert()
        {
            double[] inputValues = new double[Vector<double>.Count];
            double[] maskDoubleValues = new double[Vector<double>.Count];
            double[] fallbackDoubleValues = new double[Vector<double>.Count];
            long[] maskLongValues = new long[Vector<long>.Count];
            long[] fallbackLongValues = new long[Vector<long>.Count];
            ulong[] maskULongValues = new ulong[Vector<ulong>.Count];
            ulong[] fallbackULongValues = new ulong[Vector<ulong>.Count];

            for (int i = 0; i < inputValues.Length; i++)
            {
                inputValues[i] = 10.5 + i;
                maskDoubleValues[i] = (i & 1) == 0 ? 1.0 : 0.0;
                fallbackDoubleValues[i] = 100.0 * (i + 1);
                maskLongValues[i] = (i & 1) == 0 ? 1L : 0L;
                fallbackLongValues[i] = 100L * (i + 1);
                maskULongValues[i] = (i & 1) == 0 ? 1UL : 0UL;
                fallbackULongValues[i] = (ulong)(100 * (i + 1));
            }

            float[] oddMaskFloatValues = new float[Vector<float>.Count];
            float[] fallbackFloatValues = new float[Vector<float>.Count];
            int[] oddMaskIntValues = new int[Vector<int>.Count];
            int[] fallbackIntValues = new int[Vector<int>.Count];
            uint[] oddMaskUIntValues = new uint[Vector<uint>.Count];
            uint[] fallbackUIntValues = new uint[Vector<uint>.Count];

            for (int i = 0; i < oddMaskFloatValues.Length; i++)
            {
                oddMaskFloatValues[i] = (i & 1) != 0 ? 1f : 0f;
                fallbackFloatValues[i] = 10f * (i + 1);
                oddMaskIntValues[i] = (i & 1) != 0 ? 1 : 0;
                fallbackIntValues[i] = 10 * (i + 1);
                oddMaskUIntValues[i] = (i & 1) != 0 ? 1u : 0u;
                fallbackUIntValues[i] = (uint)(10 * (i + 1));
            }

            Vector<double> input = new Vector<double>(inputValues);
            Vector<double> maskDouble = new Vector<double>(maskDoubleValues);
            Vector<double> fallbackDouble = new Vector<double>(fallbackDoubleValues);
            Vector<long> maskLong = new Vector<long>(maskLongValues);
            Vector<long> fallbackLong = new Vector<long>(fallbackLongValues);
            Vector<ulong> maskULong = new Vector<ulong>(maskULongValues);
            Vector<ulong> fallbackULong = new Vector<ulong>(fallbackULongValues);
            Vector<float> maskOddFloat = new Vector<float>(oddMaskFloatValues);
            Vector<float> fallbackFloat = new Vector<float>(fallbackFloatValues);
            Vector<int> maskOddInt = new Vector<int>(oddMaskIntValues);
            Vector<int> fallbackInt = new Vector<int>(fallbackIntValues);
            Vector<uint> maskOddUInt = new Vector<uint>(oddMaskUIntValues);
            Vector<uint> fallbackUInt = new Vector<uint>(fallbackUIntValues);

            Assert.Equal(
                Sve.ConditionalSelect(maskOddFloat, NoInlineConvertToSingle(input), fallbackFloat),
                SelectConvertToSingle(maskOddFloat, input, fallbackFloat));

            Assert.Equal(
                Sve.ConditionalSelect(maskDouble, Vector.AsVectorDouble(NoInlineConvertToSingle(input)), fallbackDouble),
                SelectConvertToSingleAsDouble(maskDouble, input, fallbackDouble));

            Assert.Equal(
                Sve.ConditionalSelect(maskOddInt, NoInlineConvertToInt32(input), fallbackInt),
                SelectConvertToInt32(maskOddInt, input, fallbackInt));

            Assert.Equal(
                Sve.ConditionalSelect(maskLong, Vector.AsVectorInt64(NoInlineConvertToInt32(input)), fallbackLong),
                SelectConvertToInt32AsLong(maskLong, input, fallbackLong));

            Assert.Equal(
                Sve.ConditionalSelect(maskOddUInt, NoInlineConvertToUInt32(input), fallbackUInt),
                SelectConvertToUInt32(maskOddUInt, input, fallbackUInt));

            Assert.Equal(
                Sve.ConditionalSelect(maskULong, Vector.AsVectorUInt64(NoInlineConvertToUInt32(input)), fallbackULong),
                SelectConvertToUInt32AsULong(maskULong, input, fallbackULong));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void ConditionalSelectReinterpretedOptionalEmbeddedOp()
        {
            Vector<byte> mask = new Vector<byte>(0xFF);
            Vector<int> a = new Vector<int>(1);
            Vector<int> b = new Vector<int>(2);

            Assert.Equal(
                Vector.AsVectorByte(new Vector<int>(3)),
                SelectReinterpretedAdd(mask, a, b));
        }

        [ConditionalFact(typeof(Program), nameof(IsSveSupported))]
        public static void ReductionAcrossReinterpretedConditionalSelect()
        {
            byte[] byteMaskValues = new byte[Vector<byte>.Count];
            for (int i = 1; i < byteMaskValues.Length; i += 2)
            {
                byteMaskValues[i] = 0xFF;
            }

            Vector<byte> byteMask = new Vector<byte>(byteMaskValues);
            Vector<byte> byteData = new Vector<byte>(1);
            Vector<byte> selectedBytes = NoInlineSelectZeroByte(byteMask, byteData);
            Assert.Equal(
                Sve.AddAcross(Vector.AsVectorUInt32(selectedBytes))[0],
                AddAcrossReinterpretedByteSelect(byteMask, byteData));

            int[] intMaskValues = new int[Vector<int>.Count];
            int[] intDataValues = new int[Vector<int>.Count];
            for (int i = 0; i < intDataValues.Length; i++)
            {
                intMaskValues[i] = i & 1;
                intDataValues[i] = i + 1;
            }

            Vector<int> intMask = new Vector<int>(intMaskValues);
            Vector<int> intData = new Vector<int>(intDataValues);
            Vector<int> selectedInts = NoInlineSelectZeroInt(intMask, intData);

            Assert.Equal(
                Sve.AddAcross(Vector.AsVectorInt64(selectedInts))[0],
                AddAcrossReinterpretedIntSelect(intMask, intData));
            Assert.Equal(
                Sve.OrAcross(Vector.AsVectorInt64(selectedInts))[0],
                OrAcrossReinterpretedIntSelect(intMask, intData));
            Assert.Equal(
                Sve.XorAcross(Vector.AsVectorInt64(selectedInts))[0],
                XorAcrossReinterpretedIntSelect(intMask, intData));
            Assert.Equal(
                Sve.MaxAcross(Vector.AsVectorUInt64(selectedInts))[0],
                MaxAcrossReinterpretedIntSelect(intMask, intData));
        }

        private static Vector<long> CreateOuterMask()
        {
            long[] outerMaskValues = new long[Vector<long>.Count];
            Array.Fill(outerMaskValues, 1L);
            return Sve.CompareGreaterThan(new Vector<long>(outerMaskValues), Vector<long>.Zero);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> SelectNestedInt(Vector<long> outerMask, Vector<int> value, Vector<int> fallback)
        {
            Vector<int> innerMask = Vector.AsVectorInt32(Vector<long>.One);
            Vector<int> inner = Sve.ConditionalSelect(innerMask, Sve.Abs(value), fallback);
            Vector<long> outer = Sve.ConditionalSelect(outerMask, Vector.AsVectorInt64(inner), Vector<long>.Zero);
            return Vector.AsVectorInt32(outer);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> SelectNestedIntAllTrue(Vector<long> outerMask, Vector<int> value, Vector<int> fallback)
        {
            Vector<int> inner = Sve.ConditionalSelect(Vector<int>.AllBitsSet, Sve.Abs(value), fallback);
            Vector<long> outer = Sve.ConditionalSelect(outerMask, Vector.AsVectorInt64(inner), Vector<long>.Zero);
            return Vector.AsVectorInt32(outer);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectNestedFloat(Vector<long> outerMask, Vector<float> value, Vector<float> fallback)
        {
            Vector<float> innerMask = Vector.AsVectorSingle(Vector<long>.One);
            Vector<float> inner = Sve.ConditionalSelect(innerMask, Sve.Abs(value), fallback);
            Vector<long> outer = Sve.ConditionalSelect(outerMask, Vector.AsVectorInt64(inner), Vector<long>.Zero);
            return Vector.AsVectorSingle(outer);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> NoInlineConvertToDouble(Vector<float> value) => Sve.ConvertToDouble(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<long> NoInlineConvertToInt64(Vector<float> value) => Sve.ConvertToInt64(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<ulong> NoInlineConvertToUInt64(Vector<float> value) => Sve.ConvertToUInt64(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToDoubleAsFloat(Vector<float> mask, Vector<float> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorSingle(Sve.ConvertToDouble(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> SelectConvertToInt64AsInt(Vector<int> mask, Vector<float> value, Vector<int> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorInt32(Sve.ConvertToInt64(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<uint> SelectConvertToUInt64AsUInt(Vector<uint> mask, Vector<float> value, Vector<uint> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorUInt32(Sve.ConvertToUInt64(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> SelectConvertToDouble(Vector<double> mask, Vector<float> value, Vector<double> fallback) =>
            Sve.ConditionalSelect(mask, Sve.ConvertToDouble(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> NoInlineConvertToSingle(Vector<double> value) => Sve.ConvertToSingle(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> NoInlineConvertToInt32(Vector<double> value) => Sve.ConvertToInt32(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<uint> NoInlineConvertToUInt32(Vector<double> value) => Sve.ConvertToUInt32(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<float> SelectConvertToSingle(Vector<float> mask, Vector<double> value, Vector<float> fallback) =>
            Sve.ConditionalSelect(mask, Sve.ConvertToSingle(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<double> SelectConvertToSingleAsDouble(Vector<double> mask, Vector<double> value, Vector<double> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorDouble(Sve.ConvertToSingle(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> SelectConvertToInt32(Vector<int> mask, Vector<double> value, Vector<int> fallback) =>
            Sve.ConditionalSelect(mask, Sve.ConvertToInt32(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<long> SelectConvertToInt32AsLong(Vector<long> mask, Vector<double> value, Vector<long> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorInt64(Sve.ConvertToInt32(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<uint> SelectConvertToUInt32(Vector<uint> mask, Vector<double> value, Vector<uint> fallback) =>
            Sve.ConditionalSelect(mask, Sve.ConvertToUInt32(value), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<ulong> SelectConvertToUInt32AsULong(Vector<ulong> mask, Vector<double> value, Vector<ulong> fallback) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorUInt64(Sve.ConvertToUInt32(value)), fallback);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<byte> SelectReinterpretedAdd(Vector<byte> mask, Vector<int> a, Vector<int> b) =>
            Sve.ConditionalSelect(mask, Vector.AsVectorByte(Sve.Add(a, b)), Vector<byte>.Zero);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<byte> NoInlineSelectZeroByte(Vector<byte> mask, Vector<byte> value) =>
            Sve.ConditionalSelect(mask, value, Vector<byte>.Zero);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector<int> NoInlineSelectZeroInt(Vector<int> mask, Vector<int> value) =>
            Sve.ConditionalSelect(mask, value, Vector<int>.Zero);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddAcrossReinterpretedByteSelect(Vector<byte> mask, Vector<byte> value) =>
            Sve.AddAcross(Vector.AsVectorUInt32(Sve.ConditionalSelect(mask, value, Vector<byte>.Zero)))[0];

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddAcrossReinterpretedIntSelect(Vector<int> mask, Vector<int> value) =>
            Sve.AddAcross(Vector.AsVectorInt64(Sve.ConditionalSelect(mask, value, Vector<int>.Zero)))[0];

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long OrAcrossReinterpretedIntSelect(Vector<int> mask, Vector<int> value) =>
            Sve.OrAcross(Vector.AsVectorInt64(Sve.ConditionalSelect(mask, value, Vector<int>.Zero)))[0];

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long XorAcrossReinterpretedIntSelect(Vector<int> mask, Vector<int> value) =>
            Sve.XorAcross(Vector.AsVectorInt64(Sve.ConditionalSelect(mask, value, Vector<int>.Zero)))[0];

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong MaxAcrossReinterpretedIntSelect(Vector<int> mask, Vector<int> value) =>
            Sve.MaxAcross(Vector.AsVectorUInt64(Sve.ConditionalSelect(mask, value, Vector<int>.Zero)))[0];
    }
}
