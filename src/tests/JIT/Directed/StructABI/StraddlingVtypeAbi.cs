// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace JitTest_Directed_StructABI_StraddlingVtypeAbi;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

// Regression coverage for the calling convention of small (<= 16 byte) value types whose fields
// straddle an 8-byte boundary when passed by value through shared generic code.
//
// A Nullable<T> built around an 8-byte, 4-aligned struct packs its value field at offset 4, so the
// 8-byte value spans bytes 4..11 and crosses the boundary. A generic caller handles the value
// through an opaque type parameter while a concrete callee, such as a box/unbox helper, sees the
// flattened layout. Both views must agree on the calling convention.
public class StraddlingVtypeAbi
{
    // Generic constrained struct: GenQ<int> is { int? Field } == { bool, int } == 8 bytes, 4-aligned.
    // Its Nullable is therefore 12 bytes with the value at offset 4, straddling the 8-byte boundary.
    // Being generic exercises the opaque/concrete generic handling split.
    public struct GenQ<T> where T : struct
    {
        public T? Field;
    }

    // Plain 8-byte, 4-aligned all-integer struct -> straddling Nullable.
    public struct Int8
    {
        public int A;
        public int B;
    }

    // 8-byte, 4-aligned struct with a float field -> straddling Nullable. On ABIs that classify
    // this shape into integer slots, the float field rides along in those slots.
    public struct Float8
    {
        public int A;
        public float B;
    }

    // 16-byte, 8-aligned struct that contains an object reference at offset 0 (whole, not split).
    // Used to confirm that passing a reference-containing value type through generic code is
    // GC-safe.
    public struct RefHolder
    {
        public object O;
        public int A;
        public int B;
    }

    // 8-byte struct holding only an object reference. Its Nullable is 16 bytes, 8-aligned, with the
    // HasValue flag in the low 8-byte slot and the reference at offset 8 in the high slot. Used to
    // confirm that the collector tracks the reference while the value is passed through generic code.
    public struct RefOnly
    {
        public object O;
    }

    // Box a Nullable<T> and unbox it back through shared generic code.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool BoxUnboxGeneric<T>(T? value, T expected, bool hasValue) where T : struct
    {
        object boxed = value;
        if (!hasValue)
            return boxed is null;
        if (boxed is null)
            return false;
        T unboxed = (T)boxed;
        return EqualityComparer<T>.Default.Equals(unboxed, expected);
    }

    // Concrete baseline for the same operation.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool BoxUnboxConcrete(GenQ<int>? value, GenQ<int> expected, bool hasValue)
    {
        object boxed = value;
        if (!hasValue)
            return boxed is null;
        if (boxed is null)
            return false;
        GenQ<int> unboxed = (GenQ<int>)boxed;
        return unboxed.Field.HasValue == expected.Field.HasValue
            && (!unboxed.Field.HasValue || unboxed.Field.Value == expected.Field.Value);
    }

    // Pass a value type by value through shared generic code and return it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T IdentityGeneric<T>(T value) => value;

    [Fact]
    public static int TestEntryPoint()
    {
        // 1. Nested nullable generic shape: Nullable<GenQ<int>> box/unbox through generic code.
        GenQ<int> g = new GenQ<int> { Field = 0x12345678 };
        if (!BoxUnboxGeneric<GenQ<int>>(g, g, hasValue: true))
            return 101;
        if (!BoxUnboxGeneric<GenQ<int>>(default(GenQ<int>?), default, hasValue: false))
            return 102;

        // A GenQ<int> whose inner nullable has no value must round-trip with HasValue false;
        // corruption of this byte would be observable as a value appearing unexpectedly.
        GenQ<int> gEmptyInner = new GenQ<int> { Field = null };
        if (!BoxUnboxGeneric<GenQ<int>>(gEmptyInner, gEmptyInner, hasValue: true))
            return 103;

        // 2. Concrete baseline of the same operation.
        if (!BoxUnboxConcrete(g, g, hasValue: true))
            return 111;
        if (!BoxUnboxConcrete(gEmptyInner, gEmptyInner, hasValue: true))
            return 112;
        if (!BoxUnboxConcrete(default(GenQ<int>?), default, hasValue: false))
            return 113;

        // 3. All-integer straddling Nullable.
        Int8 i8 = new Int8 { A = unchecked((int)0xAABBCCDD), B = unchecked((int)0xEEFF0011) };
        if (!BoxUnboxGeneric<Int8>(i8, i8, hasValue: true))
            return 121;
        if (!BoxUnboxGeneric<Int8>(default(Int8?), default, hasValue: false))
            return 122;

        // 4. Float-field straddling Nullable.
        Float8 f8 = new Float8 { A = 0x0BADF00D, B = 3.1415927f };
        if (!BoxUnboxGeneric<Float8>(f8, f8, hasValue: true))
            return 131;
        if (!BoxUnboxGeneric<Float8>(default(Float8?), default, hasValue: false))
            return 132;

        // 5. Direct by-value pass-through of straddling Nullables through shared generic code.
        GenQ<int>? ng = g;
        GenQ<int>? backNg = IdentityGeneric<GenQ<int>?>(ng);
        if (backNg.HasValue != ng.HasValue || backNg.Value.Field.Value != ng.Value.Field.Value)
            return 141;
        Int8? ni = i8;
        Int8? backNi = IdentityGeneric<Int8?>(ni);
        if (backNi.HasValue != ni.HasValue || backNi.Value.A != ni.Value.A || backNi.Value.B != ni.Value.B)
            return 142;

        // 6. A reference-containing <= 16 byte value type passed through generic code is GC-safe:
        //    the reference survives a collection that happens while the value is in flight.
        object marker = new object();
        RefHolder rh = new RefHolder { O = marker, A = 7, B = 9 };
        RefHolder backRh = IdentityWithGc<RefHolder>(rh);
        if (!ReferenceEquals(backRh.O, marker) || backRh.A != 7 || backRh.B != 9)
            return 151;

        // 7. The same GC-safety check with the reference wrapped in a Nullable, placing it in the
        //    high 8-byte slot after the HasValue field and padding.
        object nullableMarker = new object();
        RefOnly? nrh = new RefOnly { O = nullableMarker };
        RefOnly? backNrh = IdentityWithGc<RefOnly?>(nrh);
        if (!backNrh.HasValue || !ReferenceEquals(backNrh.Value.O, nullableMarker))
            return 161;

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T IdentityWithGc<T>(T value)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return value;
    }
}
