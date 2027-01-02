// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SharedTypes;

namespace NativeExports
{
    public static class Arrays
    {
        [UnmanagedCallersOnly(EntryPoint = "sum_int_array")]
        public static unsafe int Sum(int* values, int numValues)
        {
            if (values == null)
            {
                return -1;
            }

            int sum = 0;
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += values[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_int_array_ref")]
        public static unsafe int SumInArray(int** values, int numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*values == null)
                {
                    return -1;
                }
            }

            int sum = 0;
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += (*values)[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "duplicate_int_array")]
        public static unsafe void Duplicate(int** values, int numValues)
        {
            int* newArray = (int*)Marshal.AllocCoTaskMem(sizeof(int) * numValues);
            // SAFETY: To be audited
            unsafe
            {
                new Span<int>(*values, numValues).CopyTo(new Span<int>(newArray, numValues));
                Marshal.FreeCoTaskMem((IntPtr)(*values));
                *values = newArray;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "create_range_array")]
        public static unsafe int* CreateRange(int start, int end, int* numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                return CreateRangeImpl(start, end, numValues);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "create_range_array_out")]
        public static unsafe void CreateRangeAsOut(int start, int end, int* numValues, int** res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = CreateRangeImpl(start, end, numValues);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_int_ptr_array")]
        public static unsafe int SumPointers(int** values, int numValues)
        {
            if (values == null)
                return -1;

            int sum = 0;
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += *values[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_int_ptr_array_ref")]
        public static unsafe int SumInPointers(int*** values, int numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*values == null)
                    return -1;
            }

            int sum = 0;
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += *(*values)[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "duplicate_int_ptr_array")]
        public static unsafe void DuplicatePointers(int*** values, int numValues)
        {
            int sizeInBytes = sizeof(int*) * numValues;
            int** newArray = (int**)Marshal.AllocCoTaskMem(sizeInBytes);
            // SAFETY: To be audited
            unsafe
            {
                new Span<byte>(*values, sizeInBytes).CopyTo(new Span<byte>(newArray, sizeInBytes));
                Marshal.FreeCoTaskMem((IntPtr)(*values));
                *values = newArray;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_duplicate_int_ptr_array")]
        public static unsafe int** ReturnDuplicatePointers(int** values, int numValues)
        {
            int sizeInBytes = sizeof(int*) * numValues;
            int** newArray = (int**)Marshal.AllocCoTaskMem(sizeInBytes);
            // SAFETY: To be audited
            unsafe
            {
                new Span<byte>(values, sizeInBytes).CopyTo(new Span<byte>(newArray, sizeInBytes));
            }
            return newArray;
        }

        [UnmanagedCallersOnly(EntryPoint = "fill_range_array")]
        [DNNE.C99DeclCode("struct int_struct_wrapper;")]
        public static unsafe byte FillRange([DNNE.C99Type("struct int_struct_wrapper*")] IntStructWrapperNative* numValues, int length, int start)
        {
            if (numValues == null)
            {
                return 0;
            }

            for (int i = 0; i < length; i++, start++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    numValues[i] = new IntStructWrapperNative { value = start };
                }
            }

            return 1;
        }

        [UnmanagedCallersOnly(EntryPoint = "fill_range_array_2d")]
        [DNNE.C99DeclCode("struct int_struct_wrapper;")]
        public static unsafe byte FillRange2D([DNNE.C99Type("struct int_struct_wrapper**")] IntStructWrapperNative** numValues, int length, int* widths, int start)
        {
            if (numValues == null)
            {
                return 0;
            }

            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    numValues[i] = (IntStructWrapperNative*)Marshal.AllocCoTaskMem(sizeof(IntStructWrapperNative) * widths[i]);
                    for (int j = 0; j < widths[i]; j++, start++)
                    {
                        numValues[i][j] = new IntStructWrapperNative { value = start };
                    }
                }
            }

            return 1;
        }

        [UnmanagedCallersOnly(EntryPoint = "double_values")]
        [DNNE.C99DeclCode("struct int_struct_wrapper { int value; };")]
        public static unsafe void DoubleValues([DNNE.C99Type("struct int_struct_wrapper*")] IntStructWrapperNative* numValues, int length)
        {
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    numValues[i].value *= 2;
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_char_array")]
        public static unsafe int SumChars(ushort* values, int numValues)
        {
            if (values == null)
            {
                return -1;
            }

            int sum = 0;
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += values[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "fill_char_array")]
        public static unsafe void FillChars(ushort* values, int length, ushort start)
        {
            if (values == null)
            {
                return;
            }

            ushort val = start;
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    values[i] = val++;
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_char_array")]
        public static unsafe void ReverseChars(ushort** values, int numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*values == null)
                {
                    return;
                }

                var span = new Span<ushort>(*values, numValues);
                span.Reverse();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_string_lengths")]
        public static unsafe int SumStringLengths(ushort** strArray)
        {
            if (strArray == null)
            {
                return 0;
            }
            int length = 0;
            // SAFETY: To be audited
            unsafe
            {
                for (int i = 0; (nint)strArray[i] != 0; i++)
                {
                    length += new string((char*)strArray[i]).Length;
                }
            }
            return length;
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_strings_return")]
        public static unsafe ushort** ReverseStrings(ushort** strArray, int* numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReverseStringsImpl(strArray, numValues);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_strings_out")]
        public static unsafe void ReverseStringsAsOut(ushort** strArray, int* numValues, ushort*** res)
        {
            // SAFETY: To be audited
            unsafe
            {
                *res = ReverseStringsImpl(strArray, numValues);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "reverse_strings_replace")]
        public static unsafe void ReverseStringsReplace(ushort*** strArray, int* numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                ushort** res = ReverseStringsImpl(*strArray, numValues);
                Marshal.FreeCoTaskMem((IntPtr)(*strArray));
                *strArray = res;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "get_long_bytes")]
        public static unsafe byte* GetLongBytes(long l)
        {
            const int NumBytesInLong = sizeof(long);

            byte* bytes = (byte*)Marshal.AllocCoTaskMem(NumBytesInLong);
            // SAFETY: To be audited
            unsafe
            {
                MemoryMarshal.Write(new Span<byte>(bytes, NumBytesInLong), in l);
            }
            return bytes;
        }

        [UnmanagedCallersOnly(EntryPoint = "append_int_to_array")]
        public static unsafe void Append(int** values, int numOriginalValues, int newValue)
        {
            int* newArray = (int*)Marshal.AllocCoTaskMem(sizeof(int) * (numOriginalValues + 1));
            // SAFETY: To be audited
            unsafe
            {
                new Span<int>(*values, numOriginalValues).CopyTo(new Span<int>(newArray, numOriginalValues));
                newArray[numOriginalValues] = newValue;
                *values = newArray;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "and_bool_struct_array")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe byte AndBoolStructs([DNNE.C99Type("struct bool_struct*")] BoolStructMarshaller.BoolStructNative* pArray, int length)
        {
            bool result = true;
            for (int i = 0; i < length; i++)
            {
                BoolStruct managed;
                // SAFETY: To be audited
                unsafe
                {
                    managed = BoolStructMarshaller.ConvertToManaged(pArray[i]);
                }
                result &= managed.b1 && managed.b2 && managed.b3;
            }
            return (byte)(result ? 1 : 0);
        }

        [UnmanagedCallersOnly(EntryPoint = "and_bool_struct_array_in")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe byte AndBoolStructsIn([DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** pArray, int length)
        {
            bool result = true;
            for (int i = 0; i < length; i++)
            {
                BoolStruct managed;
                // SAFETY: To be audited
                unsafe
                {
                    managed = BoolStructMarshaller.ConvertToManaged((*pArray)[i]);
                }
                result &= managed.b1 && managed.b2 && managed.b3;
            }
            return (byte)(result ? 1 : 0);
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NegateBoolStructs(
            [DNNE.C99Type("struct bool_struct*")] BoolStructMarshaller.BoolStructNative* array,
            int length)
        {
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    BoolStructMarshaller.BoolStructNative boolStruct = array[i];
                    array[i].b1 = (byte)(boolStruct.b1 != 0 ? 0 : 1);
                    array[i].b2 = (byte)(boolStruct.b2 != 0 ? 0 : 1);
                    array[i].b3 = (byte)(boolStruct.b3 != 0 ? 0 : 1);
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array_ref")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NegateBoolStructsRef(
            [DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** array,
            int length)
        {
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    BoolStructMarshaller.BoolStructNative boolStruct = (*array)[i];
                    (*array)[i].b1 = (byte)(boolStruct.b1 != 0 ? 0 : 1);
                    (*array)[i].b2 = (byte)(boolStruct.b2 != 0 ? 0 : 1);
                    (*array)[i].b3 = (byte)(boolStruct.b3 != 0 ? 0 : 1);
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array_ref_2d")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NegateBoolStructsRef2D(
            [DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative*** array,
            int length,
            int* widths)
        {
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    for (int j = 0; j < widths[i]; j++)
                    {
                        BoolStructMarshaller.BoolStructNative boolStruct = *(array[i][j]);
                        (*array)[i][j].b1 = (byte)(boolStruct.b1 != 0 ? 0 : 1);
                        (*array)[i][j].b2 = (byte)(boolStruct.b2 != 0 ? 0 : 1);
                        (*array)[i][j].b3 = (byte)(boolStruct.b3 != 0 ? 0 : 1);
                    }
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array_out")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NegateBoolStructsOut(
            [DNNE.C99Type("struct bool_struct*")] BoolStructMarshaller.BoolStructNative* array,
            int length,
            [DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** outArray)
        {
            // SAFETY: To be audited
            unsafe
            {
                *outArray = NegateBoolStructsImpl(array, length);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array_out_2d")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NegateBoolStructsOut2D(
            [DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** array,
            int length,
            int* widths,
            [DNNE.C99Type("struct bool_struct***")] BoolStructMarshaller.BoolStructNative*** outArray)
        {
            // SAFETY: To be audited
            unsafe
            {
                *outArray = (BoolStructMarshaller.BoolStructNative**)Marshal.AllocCoTaskMem(sizeof(BoolStructMarshaller.BoolStructNative**) * length);
            }
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    (*outArray)[i] = NegateBoolStructsImpl(array[i], widths[i]);
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "negate_bool_struct_array_return")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        [return: DNNE.C99Type("struct bool_struct*")]
        public static unsafe BoolStructMarshaller.BoolStructNative* NegateBoolStructsReturn(
            [DNNE.C99Type("struct bool_struct*")] BoolStructMarshaller.BoolStructNative* array,
            int length)
        {
            // SAFETY: To be audited
            unsafe
            {
                return NegateBoolStructsImpl(array, length);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "transpose_matrix")]
        public static unsafe int** TransposeMatrix(int** matrix, int* numRows, int numColumns)
        {
            int** newRows = (int**)Marshal.AllocCoTaskMem(numColumns * sizeof(int*));
            for (int i = 0; i < numColumns; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    newRows[i] = (int*)Marshal.AllocCoTaskMem(numRows[i] * sizeof(int));
                    for (int j = 0; j < numRows[i]; j++)
                    {
                        newRows[i][j] = matrix[j][i];
                    }
                }
            }

            return newRows;
        }

        private static unsafe BoolStructMarshaller.BoolStructNative* NegateBoolStructsImpl(BoolStructMarshaller.BoolStructNative* array, int numValues)
        {
            if (array == null)
                return null;

            BoolStructMarshaller.BoolStructNative* retVal = (BoolStructMarshaller.BoolStructNative*)Marshal.AllocCoTaskMem(sizeof(BoolStructMarshaller.BoolStructNative) * numValues);
            for (int i = 0; i < numValues; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    BoolStructMarshaller.BoolStructNative boolStruct = array[i];
                    retVal[i] = new BoolStructMarshaller.BoolStructNative
                    {
                        b1 = (byte)(boolStruct.b1 != 0 ? 0 : 1),
                        b2 = (byte)(boolStruct.b2 != 0 ? 0 : 1),
                        b3 = (byte)(boolStruct.b3 != 0 ? 0 : 1)
                    };
                }
            }

            return retVal;
        }

        private static unsafe int* CreateRangeImpl(int start, int end, int* numValues)
        {
            if (start >= end)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *numValues = 0;
                }
                return null;
            }


            int* retVal;
            // SAFETY: To be audited
            unsafe
            {
                *numValues = end - start;
                retVal = (int*)Marshal.AllocCoTaskMem(sizeof(int) * (*numValues));
            }
            for (int i = start; i < end; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    retVal[i - start] = i;
                }
            }

            return retVal;
        }

        private static unsafe ushort** ReverseStringsImpl(ushort** strArray, int* numValues)
        {
            if (strArray == null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *numValues = 0;
                }
                return null;
            }

            List<IntPtr> newStrings = new List<IntPtr>();
            // SAFETY: To be audited
            unsafe
            {
                for (int i = 0; (nint)strArray[i] != 0; i++)
                {
                    newStrings.Add((IntPtr)Strings.Reverse(strArray[i]));
                }
            }
            newStrings.Add(IntPtr.Zero);

            ushort** res = (ushort**)Marshal.AllocCoTaskMem(sizeof(ushort*) * newStrings.Count);
            // SAFETY: To be audited
            unsafe
            {
                CollectionsMarshal.AsSpan(newStrings).CopyTo(new Span<IntPtr>((IntPtr*)(res), newStrings.Count));
                *numValues = newStrings.Count;
            }
            return res;
        }

        // Null array edge case methods for LibraryImportGenerator tests
        [UnmanagedCallersOnly(EntryPoint = "null_array_blittable_byval")]
        public static unsafe int NullArrayBlittableByVal(int* array, int length)
        {
            if (array == null)
            {
                return -1;
            }

            // If not null, sum the array elements
            int sum = 0;
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += array[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_blittable_in")]
        public static unsafe int NullArrayBlittableIn(int** array, int length)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*array == null)
                {
                    return -1;
                }
            }

            // If not null, sum the array elements
            int sum = 0;
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += (*array)[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_blittable_ref")]
        public static unsafe int NullArrayBlittableRef(int** array, int length)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*array == null)
                {
                    return -1;
                }
            }

            // If not null, sum the array elements
            int sum = 0;
            for (int i = 0; i < length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    sum += (*array)[i];
                }
            }
            return sum;
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_blittable_out")]
        public static unsafe int NullArrayBlittableOut(int length, int** array)
        {
            // Always set the output array to null for testing purposes
            // SAFETY: To be audited
            unsafe
            {
                *array = null;
            }
            return 0;
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_nonblittable_byval")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe byte NullArrayNonBlittableByVal([DNNE.C99Type("struct bool_struct*")] BoolStructMarshaller.BoolStructNative* array, int length)
        {
            if (array == null)
            {
                return 0; // false
            }

            // If not null, check if all members are true
            for (int i = 0; i < length; i++)
            {
                BoolStruct managed;
                // SAFETY: To be audited
                unsafe
                {
                    managed = BoolStructMarshaller.ConvertToManaged(array[i]);
                }
                if (!managed.b1 || !managed.b2 || !managed.b3)
                {
                    return 0; // false
                }
            }
            return 1; // true
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_nonblittable_in")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe byte NullArrayNonBlittableIn([DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** array, int length)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (*array == null)
                {
                    return 0; // false
                }
            }

            // If not null, check if all members are true
            for (int i = 0; i < length; i++)
            {
                BoolStruct managed;
                // SAFETY: To be audited
                unsafe
                {
                    managed = BoolStructMarshaller.ConvertToManaged((*array)[i]);
                }
                if (!managed.b1 || !managed.b2 || !managed.b3)
                {
                    return 0; // false
                }
            }
            return 1; // true
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_nonblittable_ref")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NullArrayNonBlittableRef([DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** array, int length)
        {
            // For testing purposes, just check if array is null and leave it as is
            // SAFETY: To be audited
            unsafe
            {
                if (*array == null)
                {
                    return;
                }
            }

            // If not null, we could do some operation, but for null testing we'll just return
        }

        [UnmanagedCallersOnly(EntryPoint = "null_array_nonblittable_out")]
        [DNNE.C99DeclCode("struct bool_struct;")]
        public static unsafe void NullArrayNonBlittableOut(int length, [DNNE.C99Type("struct bool_struct**")] BoolStructMarshaller.BoolStructNative** array)
        {
            // Always set the output array to null for testing purposes
            // SAFETY: To be audited
            unsafe
            {
                *array = null;
            }
        }
    }
}
