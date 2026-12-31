// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

using SharedTypes;

using Xunit;

namespace LibraryImportGenerator.IntegrationTests
{
    partial class NativeExportsNE
    {
        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_return_instance")]
        public static unsafe partial IntFields DoubleIntFields(IntFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_double_intfields_byref")]
        public static unsafe partial void DoubleIntFieldsByRef(ref IntFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_double_intfields_byref")]
        public static unsafe partial void DoubleIntFieldsByRefIn(in IntFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_double_intfields_refreturn")]
        public static unsafe partial void DoubleIntFieldsRefReturn(
            IntFields input,
            ref IntFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_double_intfields_refreturn")]
        public static unsafe partial void DoubleIntFieldsOutReturn(
            IntFields input,
            out IntFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_increment_invert_ptrfields_byref")]
        public static unsafe partial void IncrementInvertPointerFieldsByRef(ref PointerFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_increment_invert_ptrfields_byref")]
        public static unsafe partial void IncrementInvertPointerFieldsByRefIn(in PointerFields result);

        [LibraryImport(NativeExportsNE_Binary, EntryPoint = "blittablestructs_increment_invert_ptrfields_refreturn")]
        public static unsafe partial void IncrementInvertPointerFieldsRefReturn(
            PointerFields input,
            ref PointerFields result);
    }
    public static partial class IntStructExtensions
    {
        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "blittablestructs_return_instance")]
        public static unsafe partial IntFields DoubleIntFields(this IntFields result);
        
        [LibraryImport(NativeExportsNE.NativeExportsNE_Binary, EntryPoint = "blittablestructs_double_intfields_refreturn")]
        public static unsafe partial void DoubleIntFieldsOutReturn(
            this IntFields input,
            out IntFields result);
    }

    public class BlittableStructTests
    {
        [Fact]
        public void ValidateIntFields()
        {
            const int A = 24, B = 37, C = 59;
            var initial = new IntFields()
            {
                a = A,
                b = B,
                c = C,
            };
            var expected = new IntFields()
            {
                a = initial.a * 2,
                b = initial.b * 2,
                c = initial.c * 2,
            };

            var input = initial;
            {
                IntFields result;
                // SAFETY: To be audited
                unsafe
                {
                    result = NativeExportsNE.DoubleIntFields(input);
                }
                Assert.Equal(initial, input);
                Assert.Equal(expected, result);
            }
            {
                IntFields result;
                // SAFETY: To be audited
                unsafe
                {
                    result = input.DoubleIntFields();
                }
                Assert.Equal(initial, input);
                Assert.Equal(expected, result);
            }
            {
                var result = new IntFields();
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.DoubleIntFieldsRefReturn(input, ref result);
                }
                Assert.Equal(initial, input);
                Assert.Equal(expected, result);
            }

            {
                IntFields result;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.DoubleIntFieldsOutReturn(input, out result);
                }
                Assert.Equal(initial, input);
                Assert.Equal(expected, result);
            }
            {
                IntFields result;
                // SAFETY: To be audited
                unsafe
                {
                    input.DoubleIntFieldsOutReturn(out result);
                }
                Assert.Equal(initial, input);
                Assert.Equal(expected, result);
            }

            {
                input = initial;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.DoubleIntFieldsByRef(ref input);
                }
                Assert.Equal(expected, input);
            }

            {
                input = initial;
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.DoubleIntFieldsByRefIn(in input);
                }
                Assert.Equal(expected, input); // Updated even when passed with in keyword (matches built-in system)
            }
        }

        [Fact]
        public void ValidatePointerFields()
        {
            int iInitial = 31;
            bool bInitial = false;
            char cInitial = 'A';

            int iExpected = iInitial + 1;
            bool bExpected = !bInitial;
            char cExpected = (char)(cInitial + 1);

            int i = iInitial;
            bool b = bInitial;
            char c = cInitial;
            PointerFields initial;
            // SAFETY: To be audited
            unsafe
            {
                initial = new PointerFields()
                {
                    i = &i,
                    b = &b,
                    c = &c,
                };
            }

            PointerFields input = initial;
            {
                int iResult;
                bool bResult;
                char cResult;
                PointerFields result;
                // SAFETY: To be audited
                unsafe
                {
                    result = new PointerFields()
                    {
                        i = &iResult,
                        b = &bResult,
                        c = &cResult
                    };
                    NativeExportsNE.IncrementInvertPointerFieldsRefReturn(input, ref result);
                }
                Assert.Equal(initial, input);
                ValidateFieldValues(result);
            }

            {
                ResetFieldValues(input);
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.IncrementInvertPointerFieldsByRef(ref input);
                }
                Assert.Equal(initial, input);
                ValidateFieldValues(input);
            }

            {
                ResetFieldValues(input);
                // SAFETY: To be audited
                unsafe
                {
                    NativeExportsNE.IncrementInvertPointerFieldsByRefIn(in input);
                }
                Assert.Equal(initial, input);
                ValidateFieldValues(input);
            }

            void ResetFieldValues(PointerFields input)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *(input.i) = iInitial;
                    *(input.b) = bInitial;
                    *(input.c) = cInitial;
                }
            }

            void ValidateFieldValues(PointerFields result)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(iExpected, *result.i);
                    Assert.Equal(bExpected, *result.b);
                    Assert.Equal(cExpected, *result.c);
                }
            }
        }
    }
}
