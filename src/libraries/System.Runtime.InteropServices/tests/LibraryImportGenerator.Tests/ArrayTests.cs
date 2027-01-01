// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SharedTypes;
using Xunit;

namespace LibraryImportGenerator.IntegrationTests
{
    partial class NativeExportsNE
    {
        public partial class Arrays
        {
            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_int_array")]
            public static unsafe partial int Sum(int[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_int_array")]
            public static unsafe partial int Sum(ref int values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_int_array_ref")]
            public static unsafe partial int SumInArray(in int[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "duplicate_int_array")]
            public static unsafe partial void Duplicate([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] ref int[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "create_range_array")]
            [return: MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)]
            public static unsafe partial int[] CreateRange(int start, int end, out int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "create_range_array_out")]
            public static unsafe partial void CreateRange_Out(int start, int end, out int numValues, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] out int[] res);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_char_array", StringMarshalling = StringMarshalling.Utf16)]
            public static unsafe partial int SumChars(char[] chars, int numElements);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "fill_char_array", StringMarshalling = StringMarshalling.Utf16)]
            public static unsafe partial void FillChars([Out] char[] chars, int length, ushort start);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "reverse_char_array", StringMarshalling = StringMarshalling.Utf16)]
            public static unsafe partial void ReverseChars([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] ref char[] chars, int numElements);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_string_lengths")]
            public static unsafe partial int SumStringLengths([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] strArray);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "reverse_strings_replace")]
            public static unsafe partial void ReverseStrings_Ref([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 1)] ref string[] strArray, out int numElements);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "reverse_strings_return")]
            [return: MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 1)]
            public static unsafe partial string[] ReverseStrings_Return([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] strArray, out int numElements);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "reverse_strings_out")]
            public static unsafe partial void ReverseStrings_Out([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] strArray, out int numElements, [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 1)] out string[] res);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "get_long_bytes")]
            [return: MarshalAs(UnmanagedType.LPArray, SizeConst = sizeof(long))]
            public static unsafe partial byte[] GetLongBytes(long l);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "append_int_to_array")]
            public static unsafe partial void Append([MarshalAs(UnmanagedType.LPArray, SizeConst = 1, SizeParamIndex = 1)] ref int[] values, int numOriginalValues, int newValue);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "fill_range_array")]
            [return: MarshalAs(UnmanagedType.U1)]
            public static unsafe partial bool FillRangeArray([Out] IntStructWrapper[] array, int length, int start);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "double_values")]
            public static unsafe partial void DoubleValues([In, Out] IntStructWrapper[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "and_bool_struct_array")]
            [return: MarshalAs(UnmanagedType.U1)]
            public static unsafe partial bool AndAllMembers(BoolStruct[] pArray, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "and_bool_struct_array_in")]
            [return: MarshalAs(UnmanagedType.U1)]
            public static unsafe partial bool AndAllMembersIn(in BoolStruct[] pArray, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "negate_bool_struct_array_ref")]
            public static unsafe partial void NegateBools(
                [MarshalUsing(CountElementName = "numValues")] ref BoolStruct[] boolStruct,
                int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "negate_bool_struct_array_out")]
            public static unsafe partial void NegateBools(
                BoolStruct[] boolStruct,
                int numValues,
                [MarshalUsing(CountElementName = "numValues")] out BoolStruct[] pBoolStructOut);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "negate_bool_struct_array_return")]
            [return: MarshalUsing(CountElementName = "numValues")]
            public static unsafe partial BoolStruct[] NegateBools(
                BoolStruct[] boolStruct,
                int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "transpose_matrix")]
            [return: MarshalUsing(CountElementName = "numColumns")]
            [return: MarshalUsing(CountElementName = "numRows", ElementIndirectionDepth = 1)]
            public static unsafe partial int[][] TransposeMatrix(int[][] matrix, int[] numRows, int numColumns);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_int_ptr_array")]
            public static unsafe partial int Sum(int*[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "sum_int_ptr_array_ref")]
            public static unsafe partial int SumInArray(in int*[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "duplicate_int_ptr_array")]
            public static unsafe partial void Duplicate([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] ref int*[] values, int numValues);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "return_duplicate_int_ptr_array")]
            [return: MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)]
            public static unsafe partial int*[] ReturnDuplicate(int*[] values, int numValues);

            // Null array edge case methods
            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_blittable_byval")]
            public static unsafe partial int NullArrayBlittableByVal(int[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_blittable_in")]
            public static unsafe partial int NullArrayBlittableIn(in int[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_blittable_ref")]
            public static unsafe partial int NullArrayBlittableRef([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] ref int[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_blittable_out")]
            public static unsafe partial int NullArrayBlittableOut(int length, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] out int[] array);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_nonblittable_byval")]
            [return: MarshalAs(UnmanagedType.U1)]
            public static unsafe partial bool NullArrayNonBlittableByVal(BoolStruct[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_nonblittable_in")]
            [return: MarshalAs(UnmanagedType.U1)]
            public static unsafe partial bool NullArrayNonBlittableIn(in BoolStruct[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_nonblittable_ref")]
            public static unsafe partial void NullArrayNonBlittableRef([MarshalUsing(CountElementName = "length")] ref BoolStruct[] array, int length);

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "null_array_nonblittable_out")]
            public static unsafe partial void NullArrayNonBlittableOut(int length, [MarshalUsing(CountElementName = "length")] out BoolStruct[] array);
        }
    }

    public static partial class ArrayNativeExtensions
    {
        // The first parameter of a 'ref' extension method must be a value type or a generic type constrained to struct.
        // The first 'in' or 'ref readonly' parameter of the extension method must be a concrete (non-generic) value type.

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "sum_int_array")]
        public static unsafe partial int Sum(this int[] values, int numValues);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "sum_int_array")]
        public static unsafe partial int Sum(this ref int values, int numValues);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "sum_char_array", StringMarshalling = StringMarshalling.Utf16)]
        public static unsafe partial int SumChars(this char[] chars, int numElements);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "fill_char_array", StringMarshalling = StringMarshalling.Utf16)]
        public static unsafe partial void FillChars([Out] this char[] chars, int length, ushort start);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "sum_string_lengths")]
        public static unsafe partial int SumStringLengths([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] this string[] strArray);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "reverse_strings_return")]
        [return: MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 1)]
        public static unsafe partial string[] ReverseStrings_Return([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] this string[] strArray, out int numElements);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "reverse_strings_out")]
        public static unsafe partial void ReverseStrings_Out([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] this string[] strArray, out int numElements, [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 1)] out string[] res);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "get_long_bytes")]
        [return: MarshalAs(UnmanagedType.LPArray, SizeConst = sizeof(long))]
        public static unsafe partial byte[] GetLongBytes(this long l);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "fill_range_array")]
        [return: MarshalAs(UnmanagedType.U1)]
        public static unsafe partial bool FillRangeArray([Out] this IntStructWrapper[] array, int length, int start);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "double_values")]
        public static unsafe partial void DoubleValues([In, Out] this IntStructWrapper[] array, int length);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "and_bool_struct_array")]
        [return: MarshalAs(UnmanagedType.U1)]
        public static unsafe partial bool AndAllMembers(this BoolStruct[] pArray, int length);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "negate_bool_struct_array_out")]
        public static unsafe partial void NegateBools(
            this BoolStruct[] boolStruct,
            int numValues,
            [MarshalUsing(CountElementName = "numValues")] out BoolStruct[] pBoolStructOut);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "negate_bool_struct_array_return")]
        [return: MarshalUsing(CountElementName = "numValues")]
        public static unsafe partial BoolStruct[] NegateBools(
            this BoolStruct[] boolStruct,
            int numValues);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "transpose_matrix")]
        [return: MarshalUsing(CountElementName = "numColumns")]
        [return: MarshalUsing(CountElementName = "numRows", ElementIndirectionDepth = 1)]
        public static unsafe partial int[][] TransposeMatrix(this int[][] matrix, int[] numRows, int numColumns);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "sum_int_ptr_array")]
        public static unsafe partial int Sum(this int*[] values, int numValues);

        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "return_duplicate_int_ptr_array")]
        [return: MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)]
        public static unsafe partial int*[] ReturnDuplicate(this int*[] values, int numValues);
    }

    public class ArrayTests
    {
        private int[] GetIntArray() => new[] { 1, 5, 79, 165, 32, 3 };

        [Fact]
        public void IntArray_ByValue()
        {
            int[] array = GetIntArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(array.Sum(), NativeExportsNE.Arrays.Sum(array, array.Length));
            }
        }

        [Fact]
        public void IntArray_ByValue_This()
        {
            int[] array = GetIntArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(array.Sum(), array.Sum(array.Length));
            }
        }

        [Fact]
        public void IntArray_RefToFirstElement()
        {
            int[] array = GetIntArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(array.Sum(), NativeExportsNE.Arrays.Sum(ref array[0], array.Length));
            }
        }

        [Fact]
        public void IntArray_RefToFirstElement_This()
        {
            int[] array = GetIntArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(array.Sum(), array[0].Sum(array.Length));
            }
        }

        [Fact]
        public void NullIntArray_ByValue()
        {
            int[] array = null;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(-1, NativeExportsNE.Arrays.Sum(array, 0));
            }
        }

        [Fact]
        public void ZeroLengthArray_MarshalledAsNonNull()
        {
            var array = new int[0];
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, NativeExportsNE.Arrays.Sum(array, array.Length));
            }
        }

        [Fact]
        public void ZeroLengthArray_MarshalledAsNonNull_This()
        {
            var array = new int[0];
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, array.Sum(array.Length));
            }
        }

        [Fact]
        public void IntArray_In()
        {
            int[] array = GetIntArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(array.Sum(), NativeExportsNE.Arrays.SumInArray(array, array.Length));
            }
        }

        [Fact]
        public void IntArray_Ref()
        {
            int[] array = GetIntArray();
            var newArray = array;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.Duplicate(ref newArray, array.Length);
            }
            Assert.Equal((IEnumerable<int>)array, newArray);
        }

        [Fact]
        public void CharArray_ByValue()
        {
            char[] array = CharacterTests.CharacterMappings().Select(o => (char)o[0]).ToArray();
            Assert.Equal(array.Sum(c => c), /* SAFETY: To be audited */ unsafe(NativeExportsNE.Arrays.SumChars(array, array.Length)));
        }

        [Fact]
        public void CharArray_ByValue_This()
        {
            char[] array = CharacterTests.CharacterMappings().Select(o => (char)o[0]).ToArray();
            Assert.Equal(array.Sum(c => c), /* SAFETY: To be audited */ unsafe(array.SumChars(array.Length)));
        }

        [Fact]
        public void CharArray_Ref()
        {
            char[] array = CharacterTests.CharacterMappings().Select(o => (char)o[0]).ToArray();
            var newArray = array;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.ReverseChars(ref newArray, array.Length);
            }
            Assert.Equal(array.Reverse(), newArray);
        }

        [Fact]
        public void IntArray_Return()
        {
            int start = 5;
            int end = 20;

            IEnumerable<int> expected = Enumerable.Range(start, end - start);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, NativeExportsNE.Arrays.CreateRange(start, end, out _));
            }

            int[] res;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.CreateRange_Out(start, end, out _, out res);
            }
            Assert.Equal(expected, res);
        }

        [Fact]
        public void NullArray_Return()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Null(NativeExportsNE.Arrays.CreateRange(1, 0, out _));
            }

            int[] res;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.CreateRange_Out(1, 0, out _, out res);
            }
            Assert.Null(res);
        }

        [Fact]
        public void PointerArray_ByValue()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(array.Sum(), NativeExportsNE.Arrays.Sum(pointerArray, pointerArray.Length));
                }
            }
        }

        [Fact]
        public void PointerArray_ByValue_This()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(array.Sum(), pointerArray.Sum(pointerArray.Length));
                }
            }
        }

        [Fact]
        public void PointerArray_In()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(array.Sum(), NativeExportsNE.Arrays.SumInArray(pointerArray, pointerArray.Length));
                }
            }
        }

        [Fact]
        public void PointerArray_Ref()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                int*[] newArray = pointerArray;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.Arrays.Duplicate(ref newArray, newArray.Length);
                }

                Assert.Equal(pointerArray.Length, newArray.Length);
                for (int i = 0; i < pointerArray.Length; i++)
                {
                    Assert.Equal((IntPtr)pointerArray[i], (IntPtr)newArray[i]);
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(*pointerArray[i], *newArray[i]);
                    }
                }
            }
        }

        [Fact]
        public void PointerArray_Return()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                int*[] res;
                // SAFETY: To be audited
                unsafe
                {
                    res = NativeExportsNE.Arrays.ReturnDuplicate(pointerArray, pointerArray.Length);
                }
                Assert.Equal(pointerArray.Length, res.Length);
                for (int i = 0; i < pointerArray.Length; i++)
                {
                    Assert.Equal((IntPtr)pointerArray[i], (IntPtr)res[i]);
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(*pointerArray[i], *res[i]);
                    }
                }
            }
        }

        [Fact]
        public void PointerArray_Return_This()
        {
            int[] array = GetIntArray();
            fixed (int* arrayPointer = array)
            {
                int*[] pointerArray = new int*[array.Length];
                for (int i = 0; i < array.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        pointerArray[i] = &arrayPointer[i];
                    }
                }

                int*[] res;
                // SAFETY: To be audited
                unsafe
                {
                    res = pointerArray.ReturnDuplicate(pointerArray.Length);
                }
                Assert.Equal(pointerArray.Length, res.Length);
                for (int i = 0; i < pointerArray.Length; i++)
                {
                    Assert.Equal((IntPtr)pointerArray[i], (IntPtr)res[i]);
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(*pointerArray[i], *res[i]);
                    }
                }
            }
        }

        private static string[] GetStringArray()
        {
            return new[]
            {
                "ABCdef 123$%^",
                "\uD83C\uDF5C !! \uD83C\uDF5C !!",
                "\uD83C\uDF32 \u6728 \uD83D\uDD25 \u706B \uD83C\uDF3E \u571F \uD83D\uDEE1 \u91D1 \uD83C\uDF0A \u6C34" ,
                "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed vitae posuere mauris, sed ultrices leo. Suspendisse potenti. Mauris enim enim, blandit tincidunt consequat in, varius sit amet neque. Morbi eget porttitor ex. Duis mattis aliquet ante quis imperdiet. Duis sit.",
                string.Empty,
                null
            };
        }

        [Fact]
        public void ArrayWithElementMarshalling_ByValue()
        {
            var strings = GetStringArray();
            Assert.Equal(strings.Sum(str => str?.Length ?? 0), /* SAFETY: To be audited */ unsafe(NativeExportsNE.Arrays.SumStringLengths(strings)));
        }

        [Fact]
        public void ArrayWithElementMarshalling_ByValue_This()
        {
            var strings = GetStringArray();
            Assert.Equal(strings.Sum(str => str?.Length ?? 0), /* SAFETY: To be audited */ unsafe(strings.SumStringLengths()));
        }

        [Fact]
        public void NullArrayWithElementMarshalling_ByValue()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, NativeExportsNE.Arrays.SumStringLengths(null));
            }
        }

        [Fact]
        public void NullArrayWithElementMarshalling_ByValue_This()
        {
            string[] strings = null;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, strings.SumStringLengths());
            }
        }

        [Fact]
        public void ArrayWithElementMarshalling_Ref()
        {
            var strings = GetStringArray();
            var expectedStrings = strings.Select(s => ReverseChars(s)).ToArray();
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.ReverseStrings_Ref(ref strings, out _);
            }

            Assert.Equal((IEnumerable<string>)expectedStrings, strings);
        }

        [Fact]
        public void ArrayWithElementMarshalling_Return()
        {
            var strings = GetStringArray();
            var expectedStrings = strings.Select(s => ReverseChars(s)).ToArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expectedStrings, NativeExportsNE.Arrays.ReverseStrings_Return(strings, out _));
            }

            string[] res;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.ReverseStrings_Out(strings, out _, out res);
            }
            Assert.Equal(expectedStrings, res);
        }

        [Fact]
        public void ArrayWithElementMarshalling_Return_This()
        {
            var strings = GetStringArray();
            var expectedStrings = strings.Select(s => ReverseChars(s)).ToArray();
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expectedStrings, strings.ReverseStrings_Return(out _));
            }

            string[] res;
            // SAFETY: To be audited
            unsafe
            {
                strings.ReverseStrings_Out(out _, out res);
            }
            Assert.Equal(expectedStrings, res);
        }

        [Fact]
        public void NullArrayWithElementMarshalling_Ref()
        {
            string[] strings = null;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.ReverseStrings_Ref(ref strings, out _);
            }

            Assert.Null(strings);
        }

        [Fact]
        public void NullArrayWithElementMarshalling_Return()
        {
            string[] strings = null;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Null(NativeExportsNE.Arrays.ReverseStrings_Return(strings, out _));
            }

            string[] res;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.ReverseStrings_Out(strings, out _, out res);
            }
            Assert.Null(res);
        }

        [Fact]
        public void NullArrayWithElementMarshalling_Return_This()
        {
            string[] strings = null;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Null(strings.ReverseStrings_Return(out _));
            }

            string[] res;
            // SAFETY: To be audited
            unsafe
            {
                strings.ReverseStrings_Out(out _, out res);
            }
            Assert.Null(res);
        }

        [Fact]
        public void ConstantSizeArray()
        {
            var longVal = 0x12345678ABCDEF10L;

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(longVal, MemoryMarshal.Read<long>(NativeExportsNE.Arrays.GetLongBytes(longVal)));
            }
        }

        [Fact]
        public void ConstantSizeArray_This()
        {
            var longVal = 0x12345678ABCDEF10L;

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(longVal, MemoryMarshal.Read<long>(longVal.GetLongBytes()));
            }
        }

        [Fact]
        public void DynamicSizedArrayWithConstantComponent()
        {
            var array = new[] { 1, 5, 79, 165, 32, 3 };
            int newValue = 42;
            var newArray = array;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.Append(ref newArray, array.Length, newValue);
            }
            Assert.Equal(array.Concat(new[] { newValue }), newArray);
        }

        [Fact]
        public void Array_ByValueOut()
        {
            {
                var testArray = new IntStructWrapper[10];
                int start = 5;

                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.Arrays.FillRangeArray(testArray, testArray.Length, start);
                }
                Assert.Equal(Enumerable.Range(start, testArray.Length), testArray.Select(wrapper => wrapper.Value));

                // Any items not populated by the invoke target should be initialized to default
                testArray = new IntStructWrapper[10];
                int lengthToFill = testArray.Length / 2;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.Arrays.FillRangeArray(testArray, lengthToFill, start);
                }
                Assert.Equal(Enumerable.Range(start, lengthToFill), testArray[..lengthToFill].Select(wrapper => wrapper.Value));
                Assert.All(testArray[lengthToFill..], wrapper => Assert.Equal(0, wrapper.Value));
            }
            {
                var testArray = new char[10];
                ushort start = 65;

                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.Arrays.FillChars(testArray, testArray.Length, start);
                }
                Assert.Equal(Enumerable.Range(start, testArray.Length), testArray.Select(c => (int)c));

                // Any items not populated by the invoke target should be initialized to default
                testArray = new char[10];
                int lengthToFill = testArray.Length / 2;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.Arrays.FillChars(testArray, lengthToFill, start);
                }
                Assert.Equal(Enumerable.Range(start, lengthToFill), testArray[..lengthToFill].Select(c => (int)c));
                Assert.All(testArray[lengthToFill..], c => Assert.Equal(0, c));
            }
        }

        [Fact]
        public void Array_ByValueOut_This()
        {
            {
                var testArray = new IntStructWrapper[10];
                int start = 5;

                // SAFETY: To be audited
                unsafe
                {
                    testArray.FillRangeArray(testArray.Length, start);
                }
                Assert.Equal(Enumerable.Range(start, testArray.Length), testArray.Select(wrapper => wrapper.Value));

                // Any items not populated by the invoke target should be initialized to default
                testArray = new IntStructWrapper[10];
                int lengthToFill = testArray.Length / 2;
                // SAFETY: To be audited
                unsafe
                {
                    testArray.FillRangeArray(lengthToFill, start);
                }
                Assert.Equal(Enumerable.Range(start, lengthToFill), testArray[..lengthToFill].Select(wrapper => wrapper.Value));
                Assert.All(testArray[lengthToFill..], wrapper => Assert.Equal(0, wrapper.Value));
            }
            {
                var testArray = new char[10];
                ushort start = 65;

                // SAFETY: To be audited
                unsafe
                {
                    testArray.FillChars(testArray.Length, start);
                }
                Assert.Equal(Enumerable.Range(start, testArray.Length), testArray.Select(c => (int)c));

                // Any items not populated by the invoke target should be initialized to default
                testArray = new char[10];
                int lengthToFill = testArray.Length / 2;
                // SAFETY: To be audited
                unsafe
                {
                    testArray.FillChars(lengthToFill, start);
                }
                Assert.Equal(Enumerable.Range(start, lengthToFill), testArray[..lengthToFill].Select(c => (int)c));
                Assert.All(testArray[lengthToFill..], c => Assert.Equal(0, c));
            }
        }

        [Fact]
        public void Array_ByValueInOut()
        {
            var testValues = Enumerable.Range(42, 15).Select(i => new IntStructWrapper { Value = i });

            var testArray = testValues.ToArray();

            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.DoubleValues(testArray, testArray.Length);
            }

            Assert.Equal(testValues.Select(wrapper => wrapper.Value * 2), testArray.Select(wrapper => wrapper.Value));
        }

        [Fact]
        public void Array_ByValueInOut_This()
        {
            var testValues = Enumerable.Range(42, 15).Select(i => new IntStructWrapper { Value = i });

            var testArray = testValues.ToArray();

            // SAFETY: To be audited
            unsafe
            {
                testArray.DoubleValues(testArray.Length);
            }

            Assert.Equal(testValues.Select(wrapper => wrapper.Value * 2), testArray.Select(wrapper => wrapper.Value));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NonBlittableElementArray_ByValue(bool result)
        {
            BoolStruct[] array = GetBoolStructsToAnd(result);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(result, NativeExportsNE.Arrays.AndAllMembers(array, array.Length));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NonBlittableElementArray_ByValue_This(bool result)
        {
            BoolStruct[] array = GetBoolStructsToAnd(result);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(result, array.AndAllMembers(array.Length));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NonBlittableElementArray_In(bool result)
        {
            BoolStruct[] array = GetBoolStructsToAnd(result);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(result, NativeExportsNE.Arrays.AndAllMembersIn(array, array.Length));
            }
        }

        [Fact]
        public void NonBlittableElementArray_Ref()
        {
            BoolStruct[] array = GetBoolStructsToNegate();
            BoolStruct[] expected = GetNegatedBoolStructs(array);

            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NegateBools(ref array, array.Length);
            }
            Assert.Equal(expected, array);
        }

        [Fact]
        public void NonBlittableElementArray_Out()
        {
            BoolStruct[] array = GetBoolStructsToNegate();
            BoolStruct[] expected = GetNegatedBoolStructs(array);

            BoolStruct[] result;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NegateBools(array, array.Length, out result);
            }
            Assert.Equal(expected, result);
        }

        [Fact]
        public void NonBlittableElementArray_Out_This()
        {
            BoolStruct[] array = GetBoolStructsToNegate();
            BoolStruct[] expected = GetNegatedBoolStructs(array);

            BoolStruct[] result;
            // SAFETY: To be audited
            unsafe
            {
                array.NegateBools(array.Length, out result);
            }
            Assert.Equal(expected, result);
        }

        [Fact]
        public void NonBlittableElementArray_Return()
        {
            BoolStruct[] array = GetBoolStructsToNegate();
            BoolStruct[] expected = GetNegatedBoolStructs(array);

            BoolStruct[] result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NegateBools(array, array.Length);
            }
            Assert.Equal(expected, result);
        }

        [Fact]
        public void NonBlittableElementArray_Return_This()
        {
            BoolStruct[] array = GetBoolStructsToNegate();
            BoolStruct[] expected = GetNegatedBoolStructs(array);

            BoolStruct[] result;
            // SAFETY: To be audited
            unsafe
            {
                result = array.NegateBools(array.Length);
            }
            Assert.Equal(expected, result);
        }

        private static BoolStruct[] GetBoolStructsToAnd(bool result) => new BoolStruct[]
            {
                new BoolStruct
                {
                    b1 = true,
                    b2 = true,
                    b3 = true,
                },
                new BoolStruct
                {
                    b1 = true,
                    b2 = true,
                    b3 = true,
                },
                new BoolStruct
                {
                    b1 = true,
                    b2 = true,
                    b3 = result,
                },
            };

        private static BoolStruct[] GetBoolStructsToNegate() => new BoolStruct[]
            {
                new BoolStruct
                {
                    b1 = true,
                    b2 = false,
                    b3 = true
                },
                new BoolStruct
                {
                    b1 = false,
                    b2 = true,
                    b3 = false
                },
                new BoolStruct
                {
                    b1 = true,
                    b2 = true,
                    b3 = true
                },
                new BoolStruct
                {
                    b1 = false,
                    b2 = false,
                    b3 = false
                }
            };

        private static BoolStruct[] GetNegatedBoolStructs(BoolStruct[] toNegate)
            => toNegate.Select(b => new BoolStruct() { b1 = !b.b1, b2 = !b.b2, b3 = !b.b3 }).ToArray();

        [Fact]
        public void ArraysOfArrays()
        {
            var random = new Random(42);
            int numRows = random.Next(1, 5);
            int numColumns = random.Next(1, 5);
            int[][] matrix = new int[numRows][];
            for (int i = 0; i < numRows; i++)
            {
                matrix[i] = new int[numColumns];
                for (int j = 0; j < numColumns; j++)
                {
                    matrix[i][j] = random.Next();
                }
            }

            int[] numRowsArray = new int[numColumns];
            numRowsArray.AsSpan().Fill(numRows);

            int[][] transposed;
            // SAFETY: To be audited
            unsafe
            {
                transposed = NativeExportsNE.Arrays.TransposeMatrix(matrix, numRowsArray, numColumns);
            }

            for (int i = 0; i < numRows; i++)
            {
                for (int j = 0; j < numColumns; j++)
                {
                    Assert.Equal(matrix[i][j], transposed[j][i]);
                }
            }
        }

        [Fact]
        public void ArraysOfArrays_This()
        {
            var random = new Random(42);
            int numRows = random.Next(1, 5);
            int numColumns = random.Next(1, 5);
            int[][] matrix = new int[numRows][];
            for (int i = 0; i < numRows; i++)
            {
                matrix[i] = new int[numColumns];
                for (int j = 0; j < numColumns; j++)
                {
                    matrix[i][j] = random.Next();
                }
            }

            int[] numRowsArray = new int[numColumns];
            numRowsArray.AsSpan().Fill(numRows);

            int[][] transposed;
            // SAFETY: To be audited
            unsafe
            {
                transposed = matrix.TransposeMatrix(numRowsArray, numColumns);
            }

            for (int i = 0; i < numRows; i++)
            {
                for (int j = 0; j < numColumns; j++)
                {
                    Assert.Equal(matrix[i][j], transposed[j][i]);
                }
            }
        }

        private static string ReverseChars(string value)
        {
            if (value == null)
                return null;

            var chars = value.ToCharArray();
            Array.Reverse(chars);
            return new string(chars);
        }

        [Fact]
        public void NullArrayBlittable_ByVal_WithNonZeroLength()
        {
            // Test null array with non-zero length parameter - should not crash
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableByVal(nullArray, 5);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
        }

        [Fact]
        public void NullArrayBlittable_ByVal_WithZeroLength()
        {
            // Test null array with zero length parameter - should work normally
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableByVal(nullArray, 0);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
        }

        [Fact]
        public void NullArrayBlittable_In_WithNonZeroLength()
        {
            // Test null array with 'in' parameter and non-zero length
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableIn(nullArray, 3);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
        }

        [Fact]
        public void NullArrayBlittable_In_WithZeroLength()
        {
            // Test null array with 'in' parameter and zero length
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableIn(nullArray, 0);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
        }

        [Fact]
        public void NullArrayBlittable_Ref_WithNonZeroLength()
        {
            // Test null array with 'ref' parameter and non-zero length
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableRef(ref nullArray, 4);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
            Assert.Null(nullArray); // Array should remain null
        }

        [Fact]
        public void NullArrayBlittable_Ref_WithZeroLength()
        {
            // Test null array with 'ref' parameter and zero length
            int[] nullArray = null;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableRef(ref nullArray, 0);
            }
            Assert.Equal(-1, result); // Native method should return -1 for null array
            Assert.Null(nullArray); // Array should remain null
        }

        [Fact]
        public void NullArrayBlittable_Out_WithNonZeroLength()
        {
            // Test 'out' parameter that should set array to null with non-zero length
            int[] array;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableOut(3, out array);
            }
            Assert.Equal(0, result); // Native method should return 0 when setting null
            Assert.Null(array); // Array should be null
        }

        [Fact]
        public void NullArrayBlittable_Out_WithZeroLength()
        {
            // Test 'out' parameter that should set array to null with zero length
            int[] array;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableOut(0, out array);
            }
            Assert.Equal(0, result); // Native method should return 0 when setting null
            Assert.Null(array); // Array should be null
        }

        [Fact]
        public void NullArrayNonBlittable_ByVal_WithNonZeroLength()
        {
            // Test null array with non-blittable elements and non-zero length
            BoolStruct[] nullArray = null;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableByVal(nullArray, 2);
            }
            Assert.False(result); // Native method should return false for null array
        }

        [Fact]
        public void NullArrayNonBlittable_ByVal_WithZeroLength()
        {
            // Test null array with non-blittable elements and zero length
            BoolStruct[] nullArray = null;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableByVal(nullArray, 0);
            }
            Assert.False(result); // Native method should return false for null array
        }

        [Fact]
        public void NullArrayNonBlittable_In_WithNonZeroLength()
        {
            // Test null array with 'in' parameter, non-blittable elements, and non-zero length
            BoolStruct[] nullArray = null;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableIn(nullArray, 1);
            }
            Assert.False(result); // Native method should return false for null array
        }

        [Fact]
        public void NullArrayNonBlittable_In_WithZeroLength()
        {
            // Test null array with 'in' parameter, non-blittable elements, and zero length
            BoolStruct[] nullArray = null;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableIn(nullArray, 0);
            }
            Assert.False(result); // Native method should return false for null array
        }

        [Fact]
        public void NullArrayNonBlittable_Ref_WithNonZeroLength()
        {
            // Test null array with 'ref' parameter, non-blittable elements, and non-zero length
            BoolStruct[] nullArray = null;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NullArrayNonBlittableRef(ref nullArray, 2);
            }
            Assert.Null(nullArray); // Array should remain null
        }

        [Fact]
        public void NullArrayNonBlittable_Ref_WithZeroLength()
        {
            // Test null array with 'ref' parameter, non-blittable elements, and zero length
            BoolStruct[] nullArray = null;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NullArrayNonBlittableRef(ref nullArray, 0);
            }
            Assert.Null(nullArray); // Array should remain null
        }

        [Fact]
        public void NullArrayNonBlittable_Out_WithNonZeroLength()
        {
            // Test 'out' parameter that should set array to null with non-zero length
            BoolStruct[] array;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NullArrayNonBlittableOut(1, out array);
            }
            Assert.Null(array); // Array should be null
        }

        [Fact]
        public void NullArrayNonBlittable_Out_WithZeroLength()
        {
            // Test 'out' parameter that should set array to null with zero length
            BoolStruct[] array;
            // SAFETY: To be audited
            unsafe
            {
                NativeExportsNE.Arrays.NullArrayNonBlittableOut(0, out array);
            }
            Assert.Null(array); // Array should be null
        }

        [Fact]
        public void ValidArrayBlittable_WithNullArrayMethods()
        {
            // Test that valid arrays work correctly with our null array methods
            int[] validArray = new[] { 1, 2, 3, 4, 5 };

            // Test ByVal with valid array
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayBlittableByVal(validArray, validArray.Length);
                Assert.Equal(15, result); // Sum should be 1+2+3+4+5 = 15

                // Test In with valid array
                result = NativeExportsNE.Arrays.NullArrayBlittableIn(validArray, validArray.Length);
                Assert.Equal(15, result); // Sum should be 1+2+3+4+5 = 15

                // Test Ref with valid array
                result = NativeExportsNE.Arrays.NullArrayBlittableRef(ref validArray, validArray.Length);
            }
            Assert.Equal(15, result); // Sum should be 1+2+3+4+5 = 15
            Assert.NotNull(validArray); // Array should still be valid
        }

        [Fact]
        public void ValidArrayNonBlittable_WithNullArrayMethods()
        {
            // Test that valid arrays work correctly with our null array non-blittable methods
            BoolStruct[] validArray = new[]
            {
                new BoolStruct { b1 = true, b2 = true, b3 = true },
                new BoolStruct { b1 = true, b2 = true, b3 = true }
            };

            // Test ByVal with valid array - should return true since all fields are true
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableByVal(validArray, validArray.Length);
                Assert.True(result);

                // Test In with valid array - should return true since all fields are true
                result = NativeExportsNE.Arrays.NullArrayNonBlittableIn(validArray, validArray.Length);
            }
            Assert.True(result);

            // Test with array containing false values
            BoolStruct[] mixedArray = new[]
            {
                new BoolStruct { b1 = true, b2 = true, b3 = true },
                new BoolStruct { b1 = true, b2 = false, b3 = true } // b2 is false
            };

            // SAFETY: To be audited
            unsafe
            {
                result = NativeExportsNE.Arrays.NullArrayNonBlittableByVal(mixedArray, mixedArray.Length);
            }
            Assert.False(result); // Should return false due to b2 being false
        }
    }
}
