// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;

namespace System
{
    // Note that we make a T[] (single-dimensional w/ zero as the lower bound) implement both
    // IList<U> and IReadOnlyList<U>, where T : U dynamically.  See the SZArrayHelper class for details.
    public abstract partial class Array : ICloneable, IList, IStructuralComparable, IStructuralEquatable
    {
        internal static unsafe bool HasSoaLayout(Array array) =>
            RuntimeHelpers.GetMethodTable(array)->IsSoaPrototypeArray;

        [Intrinsic]
        internal static bool MayHaveSoaLayout<T>() => typeof(T).IsValueType;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Intrinsic]
        internal static bool HasSoaLayout<T>(T[] array) => MayHaveSoaLayout<T>() && HasSoaLayout((Array)array);

        // The anchor is a managed byref at the first byte after the method table.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern Array GetSoaSpanArray(ref byte anchor);

        [Intrinsic]
        internal static bool CanSortStrided<T>() => false;

        [Intrinsic]
        private static T ReadSoaStrided<T>(ref byte data, int index, int columnScale, int rowMask) =>
            throw new PlatformNotSupportedException();

        [Intrinsic]
        private static void WriteSoaStrided<T>(ref byte data, int index, int columnScale, int rowMask, T value) =>
            throw new PlatformNotSupportedException();

        [Intrinsic]
        private static T ReadSoaPrepared<T>(int index, ref byte first, ref byte second, ref byte third, ref byte fourth) =>
            throw new PlatformNotSupportedException();

        internal static bool? SequenceEqualSoa<T>(T[] first, int firstStart, T[] second, int secondStart, int length,
                                                  IEqualityComparer<T>? comparer)
        {
            Debug.Assert(HasSoaLayout(first) && HasSoaLayout(second));
            Debug.Assert((uint)firstStart <= first.Length && (uint)length <= first.Length - firstStart);
            Debug.Assert((uint)secondStart <= second.Length && (uint)length <= second.Length - secondStart);
            if (length < 128 || (comparer != null && comparer != EqualityComparer<T>.Default))
                return null;

            // Cache the segment bases across the comparison loop. Larger layouts use
            // indexed array loads instead of carrying more byrefs through each comparison.
            SoaPrototypeSegment[] segments = first.GetSoaPrototypeFieldLayout().Segments;
            if (segments.Length > 4)
                return null;

            ref byte a0 = ref GetSoaPrototypeSegment(first, segments[0], firstStart);
            ref byte b0 = ref GetSoaPrototypeSegment(second, segments[0], secondStart);
            ref byte a1 = ref GetSegmentOrNull(first, segments, 1, firstStart);
            ref byte b1 = ref GetSegmentOrNull(second, segments, 1, secondStart);
            ref byte a2 = ref GetSegmentOrNull(first, segments, 2, firstStart);
            ref byte b2 = ref GetSegmentOrNull(second, segments, 2, secondStart);
            ref byte a3 = ref GetSegmentOrNull(first, segments, 3, firstStart);
            ref byte b3 = ref GetSegmentOrNull(second, segments, 3, secondStart);
            return SequenceEqualPrepared<T>(length, ref a0, ref a1, ref a2, ref a3, ref b0, ref b1, ref b2, ref b3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SequenceEqualPrepared<T>(int length, ref byte a0, ref byte a1, ref byte a2, ref byte a3,
                                                     ref byte b0, ref byte b1, ref byte b2, ref byte b3)
        {
            for (int i = 0; i < length; i++)
            {
                T left = ReadSoaPrepared<T>(i, ref a0, ref a1, ref a2, ref a3);
                T right = ReadSoaPrepared<T>(i, ref b0, ref b1, ref b2, ref b3);
                if (!EqualityComparer<T>.Default.Equals(left, right))
                    return false;
            }
            return true;
        }

        private static ref byte GetSegmentOrNull(Array array, SoaPrototypeSegment[] segments, int segment, int start) =>
            ref (segment < segments.Length ? ref GetSoaPrototypeSegment(array, segments[segment], start) : ref Unsafe.NullRef<byte>());

        // Describe either layout with the same data reference and two scalar parameters.
        // The JIT uses this mask to split the logical index into an AoS index and a column index.
        internal readonly ref struct SoaStridedView<T>
        {
            private readonly ref byte _data;
            private readonly int _start;
            private readonly int _columnScale;
            private readonly int _rowMask;
            public int Length { get; }

            public SoaStridedView(Span<T> span)
            {
                Length = span.Length;
                _columnScale = 1;
                _rowMask = -1;
                _start = 0;
                _data = ref Unsafe.As<T, byte>(ref span._reference);
                if (Length != 0 && span._soaArray is T[] array)
                {
                    _columnScale = array.Length;
                    _rowMask = 0;
                    _start = span._soaStart;
                    _data = ref Unsafe.As<RawArrayData>(array).Data;
                }
            }

            public T this[int index]
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get
                {
                    if ((uint)index >= (uint)Length)
                        ThrowHelper.ThrowIndexOutOfRangeException();

                    if (CanSortStrided<T>())
                        return ReadSoaStrided<T>(ref _data, _start + index, _columnScale, _rowMask);

                    return Unsafe.Add(ref Unsafe.As<byte, T>(ref _data), index);
                }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                set
                {
                    if ((uint)index >= (uint)Length)
                        ThrowHelper.ThrowIndexOutOfRangeException();

                    if (CanSortStrided<T>())
                        WriteSoaStrided(ref _data, _start + index, _columnScale, _rowMask, value);
                    else
                        Unsafe.Add(ref Unsafe.As<byte, T>(ref _data), index) = value;
                }
            }
        }

        private static Span<T> GetArraySortSpan<T>(T[] array, int index, int length)
        {
            if (HasSoaLayout(array))
                return new Span<T>(array, index, length);
            // Array.Sort has historically allowed covariant reference arrays.
            return new Span<T>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), index), length);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Array_CreateInstance")]
        private static unsafe partial void CreateInstance(QCallTypeHandle type, int rank, int* pLengths, int* pLowerBounds,
            [MarshalAs(UnmanagedType.Bool)] bool fromArrayType, ObjectHandleOnStack retArray);

        private static unsafe Array InternalCreate(RuntimeType elementType, int rank, int* pLengths, int* pLowerBounds)
        {
            Array? retArray = null;
            CreateInstance(new QCallTypeHandle(ref elementType), rank, pLengths, pLowerBounds,
                fromArrayType: false, ObjectHandleOnStack.Create(ref retArray));
            return retArray!;
        }

        private static unsafe Array InternalCreateFromArrayType(RuntimeType arrayType, int rank, int* pLengths, int* pLowerBounds)
        {
            Array? retArray = null;
            CreateInstance(new QCallTypeHandle(ref arrayType), rank, pLengths, pLowerBounds,
                fromArrayType: true, ObjectHandleOnStack.Create(ref retArray));
            return retArray!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Array_Ctor")]
        private static unsafe partial void CtorInternal(MethodTable* pArrayMT, uint dwNumArgs, int* pArgList, ObjectHandleOnStack retArray);

        // implementation of CORINFO_HELP_NEW_MDARR and CORINFO_HELP_NEW_MDARR_RARE.
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static unsafe Array Ctor(MethodTable* pArrayMT, uint dwNumArgs, int* pArgList)
        {
            Array? arr = null;
            CtorInternal(pArrayMT, dwNumArgs, pArgList, ObjectHandleOnStack.Create(ref arr));
            return arr!;
        }

        private static bool SupportsNonZeroLowerBound => true;

        private static CorElementType GetNormalizedIntegralArrayElementType(CorElementType elementType)
        {
            Debug.Assert(elementType.IsPrimitiveType());

            // Array Primitive types such as E_T_I4 and E_T_U4 are interchangeable
            // Enums with interchangeable underlying types are interchangeable
            // BOOL is NOT interchangeable with I1/U1, neither CHAR -- with I2/U2

            // U1/U2/U4/U8/U
            int shift = (0b0010_0000_0000_0000_1010_1010_0000 >> (int)elementType) & 1;
            return (CorElementType)((int)elementType - shift);
        }

        private static unsafe ArrayAssignType CanAssignArrayType(Array sourceArray, Array destinationArray)
        {
            TypeHandle srcTH = RuntimeHelpers.GetMethodTable(sourceArray)->GetArrayElementTypeHandle();
            TypeHandle destTH = RuntimeHelpers.GetMethodTable(destinationArray)->GetArrayElementTypeHandle();

            if (TypeHandle.AreSameType(srcTH, destTH)) // This check kicks for different array kind or dimensions
                return ArrayAssignType.SimpleCopy;

            if (srcTH.IsTypeDesc || destTH.IsTypeDesc)
            {
                // Only pointers are valid for TypeDesc in array element

                // Compatible pointers
                if (srcTH.CanCastTo(destTH))
                    return ArrayAssignType.SimpleCopy;
                else
                    return ArrayAssignType.WrongType;
            }

            MethodTable* pMTsrc = srcTH.AsMethodTable();
            MethodTable* pMTdest = destTH.AsMethodTable();

            // Value class boxing
            if (pMTsrc->IsValueType && !pMTdest->IsValueType)
            {
                if (srcTH.CanCastTo(destTH))
                    return ArrayAssignType.BoxValueClassOrPrimitive;
                else
                    return ArrayAssignType.WrongType;
            }

            // Value class unboxing.
            if (!pMTsrc->IsValueType && pMTdest->IsValueType)
            {
                if (srcTH.CanCastTo(destTH))
                    return ArrayAssignType.UnboxValueClass;
                else if (destTH.CanCastTo(srcTH))   // V extends IV. Copying from IV to V, or Object to V.
                    return ArrayAssignType.UnboxValueClass;
                else
                    return ArrayAssignType.WrongType;
            }

            // Copying primitives from one type to another
            if (pMTsrc->IsPrimitive && pMTdest->IsPrimitive)
            {
                CorElementType srcElType = pMTsrc->GetPrimitiveCorElementType();
                CorElementType destElType = pMTdest->GetPrimitiveCorElementType();

                if (GetNormalizedIntegralArrayElementType(srcElType) == GetNormalizedIntegralArrayElementType(destElType))
                    return ArrayAssignType.SimpleCopy;
                else if (RuntimeHelpers.CanPrimitiveWiden(srcElType, destElType))
                    return ArrayAssignType.PrimitiveWiden;
                else
                    return ArrayAssignType.WrongType;
            }

            // src Object extends dest
            if (srcTH.CanCastTo(destTH))
                return ArrayAssignType.SimpleCopy;

            // dest Object extends src
            if (destTH.CanCastTo(srcTH))
                return ArrayAssignType.MustCast;

            // class X extends/implements src and implements dest.
            if (pMTdest->IsInterface)
                return ArrayAssignType.MustCast;

            // class X implements src and extends/implements dest
            if (pMTsrc->IsInterface)
                return ArrayAssignType.MustCast;

            return ArrayAssignType.WrongType;
        }

        internal unsafe object? InternalGetValue(nint flattenedIndex)
        {
            MethodTable* pMethodTable = RuntimeHelpers.GetMethodTable(this);

            TypeHandle arrayElementTypeHandle = pMethodTable->GetArrayElementTypeHandle();

            // Legacy behavior (none of the cases where the element type is a type descriptor are supported).
            // That is, this happens when the element type is either a pointer or a function pointer type.
            if (arrayElementTypeHandle.IsTypeDesc)
            {
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.Arg_TypeNotSupported);
            }

            Debug.Assert((nuint)flattenedIndex < NativeLength);

            MethodTable* pElementMethodTable = arrayElementTypeHandle.AsMethodTable();
            if (pMethodTable->IsSoaPrototypeArray)
            {
                Span<byte> fields = stackalloc byte[pMethodTable->ComponentSize];
                MoveSoaPrototypeValue((int)flattenedIndex, ref fields[0], store: false);
                object? boxed = RuntimeHelpers.Box(pElementMethodTable, ref fields[0]);
                GC.KeepAlive(this);
                return boxed;
            }

            ref byte arrayDataRef = ref MemoryMarshal.GetArrayDataReference(this);
            object? result;


            if (pElementMethodTable->IsValueType)
            {
                // If the element is a value type, shift to the right offset using the component size, then box
                ref byte offsetDataRef = ref Unsafe.Add(ref arrayDataRef, flattenedIndex * pMethodTable->ComponentSize);

                result = RuntimeHelpers.Box(pElementMethodTable, ref offsetDataRef);
            }
            else
            {
                // The element is a reference type, so no need to retrieve the component size.
                // Just offset with object size as element type, since it's the same regardless of T.
                ref object elementRef = ref Unsafe.As<byte, object>(ref arrayDataRef);
                ref object offsetElementRef = ref Unsafe.Add(ref elementRef, (nuint)flattenedIndex);

                result = offsetElementRef;
            }

            GC.KeepAlive(this); // Keep the method table alive

            return result;
        }

        private unsafe void InternalSetValue(object? value, nint flattenedIndex)
        {
            MethodTable* pMethodTable = RuntimeHelpers.GetMethodTable(this);

            TypeHandle arrayElementTypeHandle = pMethodTable->GetArrayElementTypeHandle();

            // Legacy behavior (this handles pointers and function pointers)
            if (arrayElementTypeHandle.IsTypeDesc)
            {
                ThrowHelper.ThrowNotSupportedException(ExceptionResource.Arg_TypeNotSupported);
            }

            Debug.Assert((nuint)flattenedIndex < NativeLength);

            MethodTable* pElementMethodTable = arrayElementTypeHandle.AsMethodTable();
            if (pMethodTable->IsSoaPrototypeArray)
            {
                if (value == null)
                {
                    ClearSoaPrototype(this, (int)flattenedIndex, 1);
                    return;
                }

                if (CastHelpers.IsInstanceOfAny(pElementMethodTable, value) == null)
                    throw new InvalidCastException(SR.InvalidCast_StoreArrayElement);

                MoveSoaPrototypeValue((int)flattenedIndex, ref value.GetRawData(), store: true);
                return;
            }

            ref byte arrayDataRef = ref MemoryMarshal.GetArrayDataReference(this);

            if (value == null)
            {
                // Null is the universal zero...
                if (pElementMethodTable->IsValueType)
                {
                    ref byte offsetDataRef = ref Unsafe.Add(ref arrayDataRef, flattenedIndex * pMethodTable->ComponentSize);
                    if (pElementMethodTable->ContainsGCPointers)
                    {
                        nuint elementSize = pElementMethodTable->GetNumInstanceFieldBytesIfContainsGCPointers();
                        SpanHelpers.ClearWithReferences(ref Unsafe.As<byte, nint>(ref offsetDataRef), elementSize / (nuint)sizeof(IntPtr));
                    }
                    else
                    {
                        nuint elementSize = pElementMethodTable->GetNumInstanceFieldBytes();
                        SpanHelpers.ClearWithoutReferences(ref offsetDataRef, elementSize);
                    }
                }
                else
                {
                    Unsafe.Add(ref Unsafe.As<byte, object?>(ref arrayDataRef), (nuint)flattenedIndex) = null;
                }
            }
            else if (!pElementMethodTable->IsValueType)
            {
                if (pElementMethodTable != TypeHandle.TypeHandleOf<object>().AsMethodTable() //  Everything is compatible with Object
                    && CastHelpers.IsInstanceOfAny(pElementMethodTable, value) == null)
                    throw new InvalidCastException(SR.InvalidCast_StoreArrayElement);

                Unsafe.Add(ref Unsafe.As<byte, object?>(ref arrayDataRef), (nuint)flattenedIndex) = value;
            }
            else
            {
                // value class or primitive type

                ref byte offsetDataRef = ref Unsafe.Add(ref arrayDataRef, flattenedIndex * pMethodTable->ComponentSize);
                if (CastHelpers.IsInstanceOfAny(pElementMethodTable, value) != null)
                {
                    if (pElementMethodTable->IsNullable)
                    {
                        CastHelpers.Unbox_Nullable(ref offsetDataRef, pElementMethodTable, value);
                    }
                    else
                    {
                        if (pElementMethodTable->ContainsGCPointers)
                        {
                            nuint elementSize = pElementMethodTable->GetNumInstanceFieldBytesIfContainsGCPointers();
                            Buffer.BulkMoveWithWriteBarrier(ref offsetDataRef, ref value.GetRawData(), elementSize);
                        }
                        else
                        {
                            nuint elementSize = pElementMethodTable->GetNumInstanceFieldBytes();
                            SpanHelpers.Memmove(ref offsetDataRef, ref value.GetRawData(), elementSize);
                        }
                    }
                }
                else
                {
                    // Allow enum -> primitive conversion, disallow primitive -> enum conversion
                    MethodTable* pValueMethodTable = RuntimeHelpers.GetMethodTable(value);

                    // Array.SetValue() does *not* permit conversion from a primitive to an Enum.
                    if (!pValueMethodTable->IsPrimitive || !pElementMethodTable->IsTruePrimitive)
                        throw new InvalidCastException(SR.InvalidCast_StoreArrayElement);

                    CorElementType srcType = pValueMethodTable->GetPrimitiveCorElementType();
                    CorElementType targetType = pElementMethodTable->GetPrimitiveCorElementType();

                    // Get a properly widened type
                    if (!RuntimeHelpers.CanPrimitiveWiden(srcType, targetType))
                        throw new ArgumentException(SR.Arg_PrimWiden);

                    if (srcType == targetType)
                    {
                        // Primitive types are always tightly packed in array, using ComponentSize is sufficient.
                        SpanHelpers.Memmove(ref offsetDataRef, ref value.GetRawData(), pMethodTable->ComponentSize);
                    }
                    else
                    {
                        InvokeUtils.PrimitiveWiden(ref value.GetRawData(), ref offsetDataRef, srcType, targetType);
                    }
                }
            }

            GC.KeepAlive(this); // Keep the method table alive
        }

        public int Length => checked((int)Unsafe.As<RawArrayData>(this).Length);

        // This could return a length greater than int.MaxValue
        internal nuint NativeLength => Unsafe.As<RawArrayData>(this).Length;

        public long LongLength => (long)NativeLength;

        public int Rank
        {
            get
            {
                int rank = RuntimeHelpers.GetMultiDimensionalArrayRank(this);
                return (rank != 0) ? rank : 1;
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal extern CorElementType GetCorElementTypeOfElementType();

        private unsafe MethodTable* ElementMethodTable => RuntimeHelpers.GetMethodTable(this)->GetArrayElementTypeHandle().AsMethodTable();

        private unsafe bool IsValueOfElementType(object value)
        {
            MethodTable* thisMT = RuntimeHelpers.GetMethodTable(this);
            return (IntPtr)thisMT->ElementType == (IntPtr)RuntimeHelpers.GetMethodTable(value);
        }

        // if this is an array of value classes and that value class has a default constructor
        // then this calls this default constructor on every element in the value class array.
        // otherwise this is a no-op.  Generally this method is called automatically by the compiler
        public unsafe void Initialize()
        {
            MethodTable* pArrayMT = RuntimeHelpers.GetMethodTable(this);
            TypeHandle thElem = pArrayMT->GetArrayElementTypeHandle();
            if (thElem.IsTypeDesc)
            {
                return;
            }

            MethodTable* pElemMT = thElem.AsMethodTable();
            if (!pElemMT->HasDefaultConstructor || !pElemMT->IsValueType)
            {
                return;
            }

            RuntimeType arrayType = (RuntimeType)GetType();

            ArrayInitializeCache cache = arrayType.GetOrCreateCacheEntry<ArrayInitializeCache>();

            if (pArrayMT->IsSoaPrototypeArray)
            {
                // The constructor's receiver is the live row, including while the constructor runs.
                var initializeRow = (delegate*<Array, nint, ref byte, void>)cache.ConstructorEntrypoint;
                for (int i = 0; i < Length; i++)
                    initializeRow(this, i, ref Unsafe.NullRef<byte>());
                return;
            }

            var constructorFtn = (delegate*<ref byte, void>)cache.ConstructorEntrypoint;
            ref byte arrayRef = ref MemoryMarshal.GetArrayDataReference(this);
            nuint elementSize = pArrayMT->ComponentSize;

            for (nuint i = 0; i < NativeLength; i++)
            {
                constructorFtn(ref arrayRef);
                arrayRef = ref Unsafe.Add(ref arrayRef, elementSize);
            }
        }

        private static void CopySoaPrototype(Array source, int sourceIndex, Array destination, int destinationIndex, int length)
        {
            foreach (var segment in source.GetSoaPrototypeFieldLayout().Segments)
            {
                ref byte src = ref GetSoaPrototypeSegment(source, segment, sourceIndex);
                ref byte dst = ref GetSoaPrototypeSegment(destination, segment, destinationIndex);
                MoveSoaSegment(ref dst, ref src, (nuint)(uint)length * segment.Width, segment.ReferenceSlots);
            }
        }

        private static void ClearSoaPrototype(Array array, int index, int length)
        {
            foreach (var segment in array.GetSoaPrototypeFieldLayout().Segments)
            {
                ref byte start = ref GetSoaPrototypeSegment(array, segment, index);
                nuint bytes = (nuint)(uint)length * segment.Width;
                if (segment.ReferenceSlots != 0)
                    SpanHelpers.ClearWithReferences(ref Unsafe.As<byte, IntPtr>(ref start), bytes / (uint)IntPtr.Size);
                else
                    SpanHelpers.ClearWithoutReferences(ref start, bytes);
            }
        }

        internal static void ReverseSoaPrototype(Array array, int index, int length)
        {
            Debug.Assert(length > 1);

            // Each segment contains one fixed-width piece of every row. Reversing
            // those pieces independently preserves the correspondence of the rows.
            foreach (var segment in array.GetSoaPrototypeFieldLayout().Segments)
            {
                ref byte first = ref GetSoaPrototypeSegment(array, segment, index);
                if (segment.ReferenceSlots != 0)
                {
                    ReverseSoaSegment(ref first, segment.Width, length, segment.ReferenceSlots);
                    continue;
                }
                switch (segment.Width)
                {
                    case sizeof(int):
                        SpanHelpers.Reverse(ref Unsafe.As<byte, int>(ref first), (nuint)length);
                        break;
                    case sizeof(long):
                        SpanHelpers.Reverse(ref Unsafe.As<byte, long>(ref first), (nuint)length);
                        break;
                    case 16:
                        SpanHelpers.Reverse(ref Unsafe.As<byte, Vector128<byte>>(ref first), (nuint)length);
                        break;
                    case 24:
                        SpanHelpers.Reverse(ref Unsafe.As<byte, InlineArray3<ulong>>(ref first), (nuint)length);
                        break;
                    case 32:
                        SpanHelpers.Reverse(ref Unsafe.As<byte, Vector256<byte>>(ref first), (nuint)length);
                        break;
                    default:
                        ReverseSoaSegment(ref first, segment.Width, length);
                        break;
                }
            }
        }

        private static void ReverseSoaSegment(ref byte first, uint width, int length, uint referenceSlots = 0)
        {
            Debug.Assert(width % sizeof(int) == 0);

            ref byte last = ref Unsafe.AddByteOffset(ref first, (nuint)(length - 1) * width);
            do
            {
                uint offset = 0;
                while (offset < width)
                {
                    ref byte left = ref Unsafe.Add(ref first, offset);
                    ref byte right = ref Unsafe.Add(ref last, offset);
                    if ((referenceSlots & (1u << (int)(offset / sizeof(int)))) != 0)
                    {
                        ref object? leftRef = ref Unsafe.As<byte, object?>(ref left);
                        ref object? rightRef = ref Unsafe.As<byte, object?>(ref right);
                        object? value = leftRef;
                        leftRef = rightRef;
                        rightRef = value;
                        offset += (uint)IntPtr.Size;
                    }
                    else if (offset + sizeof(ulong) <= width &&
                             (referenceSlots & (1u << (int)(offset / sizeof(int) + 1))) == 0)
                    {
                        ulong value = Unsafe.ReadUnaligned<ulong>(ref left);
                        Unsafe.WriteUnaligned(ref left, Unsafe.ReadUnaligned<ulong>(ref right));
                        Unsafe.WriteUnaligned(ref right, value);
                        offset += sizeof(ulong);
                    }
                    else
                    {
                        uint value = Unsafe.ReadUnaligned<uint>(ref left);
                        Unsafe.WriteUnaligned(ref left, Unsafe.ReadUnaligned<uint>(ref right));
                        Unsafe.WriteUnaligned(ref right, value);
                        offset += sizeof(uint);
                    }
                }
                first = ref Unsafe.AddByteOffset(ref first, (nuint)width);
                last = ref Unsafe.Subtract(ref last, width);
            } while (Unsafe.IsAddressLessThan(ref first, ref last));
        }

        private static unsafe void CopySoaBoxedRows(Array source, int sourceIndex, Array destination,
                                                    int destinationIndex, int length, MethodTable* elementType)
        {
            // SoA layouts cannot be nullable. Gather directly
            // into each box before making it visible in the destination.
            Debug.Assert(!elementType->IsNullable);
            Debug.Assert(RuntimeHelpers.GetMethodTable(source)->ComponentSize == elementType->GetNumInstanceFieldBytes());
            SoaPrototypeSegment[] segments = source.GetSoaPrototypeFieldLayout().Segments;
            Span<nuint> positions = stackalloc nuint[segments.Length];
            nuint sourceLength = source.NativeLength;
            for (int s = 0; s < segments.Length; s++)
                positions[s] = sourceLength * segments[s].Offset + (nuint)(uint)sourceIndex * segments[s].Width;
            ref nuint firstPosition = ref MemoryMarshal.GetReference(positions);
            ref byte sourceData = ref Unsafe.As<RawArrayData>(source).Data;
            ref object? destData = ref Unsafe.Add(ref Unsafe.As<byte, object?>(ref MemoryMarshal.GetArrayDataReference(destination)), destinationIndex);
            for (int i = 0; i < length; i++)
            {
                object boxed = RuntimeTypeHandle.AllocNoChecks(elementType);
                for (int s = 0; s < segments.Length; s++)
                {
                    SoaPrototypeSegment segment = segments[s];
                    ref nuint position = ref Unsafe.Add(ref firstPosition, s);
                    ref byte data = ref Unsafe.AddByteOffset(ref sourceData, position);
                    position += segment.Width;
                    ref byte field = ref Unsafe.Add(ref boxed.GetRawData(), segment.Offset);

                    if (segment.ReferenceSlots != 0)
                    {
                        Buffer.BulkMoveWithWriteBarrier(ref field, ref data, segment.Width);
                        continue;
                    }

                    // The newly allocated box is disjoint from the source.
                    switch (segment.Width)
                    {
                        case 4:
                            Unsafe.WriteUnaligned(ref field, Unsafe.ReadUnaligned<uint>(ref data));
                            break;
                        case 8:
                            Unsafe.WriteUnaligned(ref field, Unsafe.ReadUnaligned<ulong>(ref data));
                            break;
                        case 16:
                            Unsafe.WriteUnaligned(ref field, Unsafe.ReadUnaligned<Vector128<byte>>(ref data));
                            break;
                        case 32:
                            Unsafe.WriteUnaligned(ref field, Unsafe.ReadUnaligned<Vector256<byte>>(ref data));
                            break;
                        default:
                            SpanHelpers.Memmove(ref field, ref data, segment.Width);
                            break;
                    }
                }
                Unsafe.Add(ref destData, i) = boxed;
            }
            GC.KeepAlive(source);
        }

        private static unsafe void CopyBetweenSoaAndOrdinary(Array soa, int soaIndex, Array ordinary, int ordinaryIndex, int length, bool store)
        {
            SoaPrototypeSegment[] segments = soa.GetSoaPrototypeFieldLayout().Segments;
            nuint rowSize = RuntimeHelpers.GetMethodTable(ordinary)->ComponentSize;
            ref byte row = ref Unsafe.AddByteOffset(ref MemoryMarshal.GetArrayDataReference(ordinary), (nuint)(uint)ordinaryIndex * rowSize);
            for (int i = 0; i < length; i++)
            {
                soa.MoveSoaPrototypeValue(segments, soaIndex + i, ref row, store);
                row = ref Unsafe.AddByteOffset(ref row, rowSize);
            }
        }

        private static ref byte GetSoaPrototypeSegment(Array array, SoaPrototypeSegment segment, int index)
        {
            nuint offset = array.NativeLength * segment.Offset + (nuint)(uint)index * segment.Width;
            return ref Unsafe.AddByteOffset(ref Unsafe.As<RawArrayData>(array).Data, offset);
        }

        private void MoveSoaPrototypeValue(int index, ref byte value, bool store) =>
            MoveSoaPrototypeValue(GetSoaPrototypeFieldLayout().Segments, index, ref value, store);

        private void MoveSoaPrototypeValue(SoaPrototypeSegment[] segments, int index, ref byte value, bool store)
        {
            foreach (var segment in segments)
            {
                ref byte data = ref GetSoaPrototypeSegment(this, segment, index);
                ref byte rowBytes = ref Unsafe.Add(ref value, segment.Offset);
                if (store)
                    MoveSoaSegment(ref data, ref rowBytes, segment.Width, segment.ReferenceSlots);
                else
                    MoveSoaSegment(ref rowBytes, ref data, segment.Width, segment.ReferenceSlots);
            }
        }

        private static void MoveSoaSegment(ref byte destination, ref byte source, nuint bytes, uint referenceSlots)
        {
            if (referenceSlots != 0)
                Buffer.BulkMoveWithWriteBarrier(ref destination, ref source, bytes);
            else
                SpanHelpers.Memmove(ref destination, ref source, bytes);
        }

        private SoaPrototypeFieldLayout GetSoaPrototypeFieldLayout() =>
            ((RuntimeType)GetType()).GetOrCreateCacheEntry<SoaPrototypeFieldLayout>();

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Array_GetNextSoaColumn")]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        private static partial int GetNextSoaColumn(QCallTypeHandle arrayType, ref int fieldIndex, out uint offset,
                                                    out uint width, ref uint referenceSlots, StringHandleOnStack name, ObjectHandleOnStack type);

        internal readonly record struct SoaPrototypeSegment(uint Offset, uint Width, uint ReferenceSlots = 0);

        internal sealed class SoaPrototypeFieldLayout(
            (string Name, RuntimeType Type, SoaPrototypeSegment Segment)[] columns,
            SoaPrototypeSegment[] segments) : RuntimeType.IGenericCacheEntry<SoaPrototypeFieldLayout>
        {
            internal (string Name, RuntimeType Type, SoaPrototypeSegment Segment)[] Columns { get; } = columns;
            internal SoaPrototypeSegment[] Segments { get; } = segments;

            public static unsafe SoaPrototypeFieldLayout Create(RuntimeType arrayType)
            {
                var columns = new List<(string Name, RuntimeType Type, SoaPrototypeSegment Segment)>();
                int fieldIndex = 0;
                uint referenceSlots = 0;
                while (true)
                {
                    string? name = null;
                    RuntimeType? type = null;
                    if (GetNextSoaColumn(new QCallTypeHandle(ref arrayType), ref fieldIndex, out uint offset, out uint width, ref referenceSlots,
                                         new StringHandleOnStack(ref name), ObjectHandleOnStack.Create(ref type)) == 0)
                    {
                        break;
                    }

                    Debug.Assert(name != null && type != null);
                    columns.Add((name, type, new(offset, width)));
                }

                columns.Sort(static (left, right) => left.Segment.Offset.CompareTo(right.Segment.Offset));
                var segments = new List<SoaPrototypeSegment>();
                uint end = 0;
                foreach (var (_, _, column) in columns)
                {
                    if (column.Offset > end)
                        segments.Add(new(end, column.Offset - end, end == 0 ? referenceSlots : 0));
                    segments.Add(column);
                    end = column.Offset + column.Width;
                }

                uint rowSize = arrayType.GetNativeTypeHandle().AsMethodTable()->ComponentSize;
                if (rowSize > end)
                    segments.Add(new(end, rowSize - end));

                return new(columns.ToArray(), segments.ToArray());
            }

            public void InitializeCompositeCache(RuntimeType.CompositeCacheEntry compositeEntry) =>
                compositeEntry._soaPrototypeFieldLayout = this;

            public static ref SoaPrototypeFieldLayout? GetStorageRef(RuntimeType.CompositeCacheEntry compositeEntry) =>
                ref compositeEntry._soaPrototypeFieldLayout;
        }

        internal static unsafe Span<T> GetSoaPrototypeColumn<T>(Array array, int column) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(array);
            if (!RuntimeHelpers.GetMethodTable(array)->IsSoaPrototypeArray)
                throw new PlatformNotSupportedException();

            var columns = array.GetSoaPrototypeFieldLayout().Columns;
            if ((uint)column >= (uint)columns.Length)
                throw new ArgumentOutOfRangeException(nameof(column));
            var (_, fieldType, segment) = columns[column];
            if (typeof(T) != fieldType)
                throw new ArgumentException("The requested type does not match the field type.");

            ref byte start = ref GetSoaPrototypeSegment(array, segment, 0);
            return MemoryMarshal.CreateSpan(ref Unsafe.As<byte, T>(ref start), array.Length);
        }

        internal static bool TryGetSoaSelectorColumn<T, TResult>(T[] rows, Func<T, TResult> selector,
                                                                 out ReadOnlySpan<TResult> column)
        {
            column = default;
            if (RuntimeHelpers.IsReferenceOrContainsReferences<TResult>() ||
                !TryReadSelectorArgument<T>(selector, out RuntimeMethodInfo? method, out byte[]? il, out int fieldInstruction) ||
                il.Length != fieldInstruction + 6 || il[fieldInstruction] != 0x7B || il[^1] != 0x2A)
                return false;

            return TryGetSelectorFieldColumn(rows, method, il.AsSpan(fieldInstruction + 1), out column);
        }

        internal static unsafe bool CanUseDeclaredMethodBody =>
            Volatile.Read(ref *ReJITRequestFlag.Address) == 0;

        private static unsafe class ReJITRequestFlag
        {
            internal static readonly int* Address = GetReJITRequestFlag();
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Array_GetReJITRequestFlag")]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        private static unsafe partial int* GetReJITRequestFlag();

        [UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "The recognizer inspects the actual method body after trimming. Unrecognized bodies use the original delegate.")]
        [UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "Only a type initializer present in the running assembly prevents bypassing the call. The check does not invoke any constructor.")]
        private static bool TryReadSelectorArgument<T>(Delegate selector, [NotNullWhen(true)] out RuntimeMethodInfo? target,
                                                       [NotNullWhen(true)] out byte[]? il, out int next)
        {
            target = null;
            il = null;
            next = 0;
            if (!CanUseDeclaredMethodBody || !selector.HasSingleTarget ||
                selector.Method is not RuntimeMethodInfo method || method.IsVirtual || method.IsGenericMethod ||
                (method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
            {
                return false;
            }

            if (method.IsStatic && selector.Target != null)
                return false;

            // Invoking an instance method on a boxed default struct may be the first
            // operation that runs its type initializer. Preserve the call in that case.
            Type? declaringType = method.DeclaringType;
            if (declaringType != null && (method.IsStatic || declaringType.IsValueType) && declaringType.TypeInitializer != null)
                return false;
            if (method.GetParameters() is not { Length: 1 } parameters || parameters[0].ParameterType != typeof(T))
                return false;

            MethodBody? body = method.GetMethodBody();
            il = body?.GetILAsByteArray();
            if (il == null || il.Length < 2 || body!.ExceptionHandlingClauses.Count != 0)
                return false;

            int argument = method.IsStatic ? 0 : 1;
            next = il[0] == 0x02 + argument ? 1 :
                il.Length > 1 && il[0] == 0x0F && il[1] == argument ? 2 : 0;
            target = method;
            return next != 0;
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "The field token is resolved from the actual method body in its own module after trimming.")]
        private static bool TryGetSelectorFieldColumn<T, TResult>(T[] rows, RuntimeMethodInfo method,
            ReadOnlySpan<byte> token, out ReadOnlySpan<TResult> column)
        {
            column = default;
            int fieldToken = BinaryPrimitives.ReadInt32LittleEndian(token);
            FieldInfo? field = method.Module.ResolveField(fieldToken, method.DeclaringType?.GenericTypeArguments, null);
            if (field == null || field.IsStatic || field.DeclaringType != typeof(T) || field.FieldType != typeof(TResult))
                return false;

            foreach (var (name, type, segment) in rows.GetSoaPrototypeFieldLayout().Columns)
            {
                if (name == field.Name && type == typeof(TResult))
                {
                    ref byte first = ref GetSoaPrototypeSegment(rows, segment, 0);
                    column = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<byte, TResult>(ref first), rows.Length);
                    return true;
                }
            }

            return false;
        }

        internal static TypeCode ReadGreaterThanPredicate<T>(Func<T, bool> predicate, bool hasRows,
            out MethodInfo? selector, out byte[]? il, out int constantOffset)
        {
            selector = null;
            constantOffset = 0;
            if (!TryReadSelectorArgument<T>(predicate, out RuntimeMethodInfo? method, out il, out int next))
                return TypeCode.Empty;

            if (hasRows)
            {
                if (next >= il.Length || il[next] != 0x7B) // ldfld
                    return TypeCode.Empty;
                next += 5;
            }
            else if (il[0] == 0x0F)
            {
                return TypeCode.Empty;
            }

            // Match only a literal followed by cgt (ordered) and ret.
            if (next >= il.Length - 3 || il[^3] != 0xFE || il[^2] != 0x02 || il[^1] != 0x2A)
                return TypeCode.Empty;

            selector = method;
            constantOffset = next;
            return il[next] switch
            {
                0x22 => TypeCode.Single,
                0x23 => TypeCode.Double,
                0x21 => TypeCode.Int64,
                _ => il[^4] is 0x6A or 0x6E && !TryReadInt32Constant(il.AsSpan(next, il.Length - next - 3), out _)
                    ? TypeCode.Int64 : TypeCode.Int32,
            };
        }

        internal static bool TryGetGreaterThanPredicateColumn<T, TValue>(ReadOnlySpan<T> span, MethodInfo selector,
            byte[] il, int constantOffset, T[]? rows, int start, out ReadOnlySpan<TValue> column, out TValue threshold)
        {
            column = default;
            threshold = default!;
            if ((rows == null && typeof(T) != typeof(TValue)) ||
                !TryReadComparisonConstant(il.AsSpan(constantOffset, il.Length - constantOffset - 3), out threshold))
                return false;

            if (rows == null)
            {
                column = Unsafe.BitCast<ReadOnlySpan<T>, ReadOnlySpan<TValue>>(span);
                return true;
            }

            if (!TryGetSelectorFieldColumn(rows, (RuntimeMethodInfo)selector, il.AsSpan(constantOffset - 4), out ReadOnlySpan<TValue> wholeColumn))
                return false;

            column = wholeColumn.Slice(start, span.Length);
            return true;
        }

        private static bool TryReadComparisonConstant<T>(ReadOnlySpan<byte> il, out T value)
        {
            value = default!;
            if (typeof(T) == typeof(float) && il is [0x22, _, _, _, _]) // ldc.r4
                value = Unsafe.BitCast<float, T>(BinaryPrimitives.ReadSingleLittleEndian(il[1..]));
            else if (typeof(T) == typeof(double) && il.Length == 9 && il[0] == 0x23) // ldc.r8
                value = Unsafe.BitCast<double, T>(BinaryPrimitives.ReadDoubleLittleEndian(il[1..]));
            else if (typeof(T) == typeof(int) && TryReadInt32Constant(il, out int intValue))
                value = Unsafe.BitCast<int, T>(intValue);
            else if (typeof(T) == typeof(long) && il.Length == 9 && il[0] == 0x21) // ldc.i8
                value = Unsafe.BitCast<long, T>(BinaryPrimitives.ReadInt64LittleEndian(il[1..]));
            else if (typeof(T) == typeof(long) && il.Length > 1 && il[^1] is 0x6A or 0x6E &&
                     TryReadInt32Constant(il[..^1], out int operand)) // conv.i8 or conv.u8
                value = Unsafe.BitCast<long, T>(il[^1] == 0x6A ? operand : (long)(uint)operand);
            else
                return false;

            return true;
        }

        private static bool TryReadInt32Constant(ReadOnlySpan<byte> il, out int value)
        {
            switch (il)
            {
                case [>= 0x15 and <= 0x1E]: // ldc.i4.m1 through ldc.i4.8
                    value = il[0] - 0x16;
                    return true;
                case [0x1F, byte operand]: // ldc.i4.s
                    value = (sbyte)operand;
                    return true;
                case [0x20, _, _, _, _]: // ldc.i4
                    value = BinaryPrimitives.ReadInt32LittleEndian(il[1..]);
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Tokens are resolved from the actual method body after trimming.")]
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "The field is referenced by the surviving comparison body.")]
        internal static SoaPrototypeSegment? FindSoaDecimalComparisonColumn<T>(MethodInfo comparison)
        {
            if (comparison.DeclaringType != typeof(T) ||
                (comparison.GetMethodImplementationFlags() & (MethodImplAttributes.Synchronized | MethodImplAttributes.NoInlining)) != 0 ||
                comparison.GetMethodBody() is not { } body || body.ExceptionHandlingClauses.Count != 0 ||
                body.GetILAsByteArray() is not [0x02, 0x7C, _, _, _, _, 0x03, 0x7B, _, _, _, _, 0x28, _, _, _, _, 0x2A] il)
                return null;

            // ldarg.0; ldflda field; ldarg.1; ldfld field; call decimal.CompareTo(decimal); ret
            int receiverField = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(2));
            int keyField = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(8));
            if (receiverField != keyField ||
                comparison.Module.ResolveField(receiverField) is not { IsStatic: false } field ||
                field.DeclaringType != typeof(T) || field.FieldType != typeof(decimal) ||
                comparison.Module.ResolveMethod(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(13))) is not MethodInfo target ||
                target.DeclaringType != typeof(decimal) || target.IsStatic || target.Name != nameof(decimal.CompareTo) ||
                target.GetParameters() is not [{ ParameterType: var parameterType }] || parameterType != typeof(decimal))
                return null;

            // The layout currently identifies columns by field name. Decline ambiguous metadata.
            int matchingFields = 0;
            foreach (FieldInfo candidate in typeof(T).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (candidate.Name == field.Name && ++matchingFields > 1)
                    return null;
            }

            foreach (var (name, type, segment) in Empty<T>().GetSoaPrototypeFieldLayout().Columns)
            {
                if (name == field.Name && type == typeof(decimal))
                    return segment;
            }

            return null;
        }

        internal static int BinarySearchSoaDecimalColumn<T>(T[] array, int index, int length, T value, SoaPrototypeSegment segment)
        {
            decimal key = Unsafe.ReadUnaligned<decimal>(
                ref Unsafe.AddByteOffset(ref Unsafe.As<T, byte>(ref value), (nuint)segment.Offset));
            ref byte first = ref GetSoaPrototypeSegment(array, segment, index);
            ReadOnlySpan<decimal> column = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<byte, decimal>(ref first), length);
            int result = column.BinarySearch(key);
            return result >= 0 ? index + result : ~(index + ~result);
        }

        internal static unsafe Span<T> GetSoaPrototypeColumnByField<T>(Array array, string fieldName) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(array);
            ArgumentNullException.ThrowIfNull(fieldName);
            if (!RuntimeHelpers.GetMethodTable(array)->IsSoaPrototypeArray)
                throw new PlatformNotSupportedException();

            var columns = array.GetSoaPrototypeFieldLayout().Columns;
            for (int i = 0; i < columns.Length; i++)
            {
                if (columns[i].Name == fieldName)
                    return GetSoaPrototypeColumn<T>(array, i);
            }

            throw new ArgumentException("The selected field is not a SoA column.", nameof(fieldName));
        }

        internal sealed unsafe partial class ArrayInitializeCache : RuntimeType.IGenericCacheEntry<ArrayInitializeCache>
        {
            internal readonly nint ConstructorEntrypoint;

            [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Array_GetElementConstructorEntrypoint")]
            private static partial nint GetElementConstructorEntrypoint(QCallTypeHandle arrayType);

            private ArrayInitializeCache(nint constructorEntrypoint)
            {
                ConstructorEntrypoint = constructorEntrypoint;
            }

            public static ArrayInitializeCache Create(RuntimeType arrayType) => new(GetElementConstructorEntrypoint(new QCallTypeHandle(ref arrayType)));
            public void InitializeCompositeCache(RuntimeType.CompositeCacheEntry compositeEntry) => compositeEntry._arrayInitializeCache = this;
            public static ref ArrayInitializeCache? GetStorageRef(RuntimeType.CompositeCacheEntry compositeEntry) => ref compositeEntry._arrayInitializeCache;
        }
    }

#pragma warning disable CA1822 // Mark members as static
    //----------------------------------------------------------------------------------------
    // ! READ THIS BEFORE YOU WORK ON THIS CLASS.
    //
    // The methods on this class must be written VERY carefully to avoid introducing security holes.
    // That's because they are invoked with special "this"! The "this" object
    // for all of these methods are not SZArrayHelper objects. Rather, they are of type U[]
    // where U[] is castable to T[]. No actual SZArrayHelper object is ever instantiated. Thus, you will
    // see a lot of expressions that cast "this" "T[]".
    //
    // This class is needed to allow an SZ array of type T[] to expose IList<T>,
    // IList<T.BaseType>, etc., etc. all the way up to IList<Object>. When the following call is
    // made:
    //
    //   ((IList<T>) (new U[n])).SomeIListMethod()
    //
    // the interface stub dispatcher treats this as a special case, loads up SZArrayHelper,
    // finds the corresponding generic method (matched simply by method name), instantiates
    // it for type <T> and executes it.
    //
    // The "T" will reflect the interface used to invoke the method. The actual runtime "this" will be
    // array that is castable to "T[]" (i.e. for primitives and valuetypes, it will be exactly
    // "T[]" - for orefs, it may be a "U[]" where U derives from T.)
    //----------------------------------------------------------------------------------------
    [Intrinsic]
    internal sealed class SZArrayHelper
    {
        // It is never legal to instantiate this class.
        private SZArrayHelper()
        {
            Debug.Fail("Hey! How'd I get here?");
        }

        [Intrinsic]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal IEnumerator<T> GetEnumerator<T>()
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            int length = @this.Length;
            return length == 0 ? SZGenericArrayEnumerator<T>.Empty : new SZGenericArrayEnumerator<T>(@this, length);
        }

        private void CopyTo<T>(T[] array, int index)
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!

            T[] @this = Unsafe.As<T[]>(this);
            Array.Copy(@this, 0, array, index, @this.Length);
        }

        internal int get_Count<T>()
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            return @this.Length;
        }

        internal T get_Item<T>(int index)
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            if ((uint)index >= (uint)@this.Length)
            {
                ThrowHelper.ThrowArgumentOutOfRange_IndexMustBeLessException();
            }

            return @this[index];
        }

        internal void set_Item<T>(int index, T value)
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            if ((uint)index >= (uint)@this.Length)
            {
                ThrowHelper.ThrowArgumentOutOfRange_IndexMustBeLessException();
            }

            @this[index] = value;
        }

        private void Add<T>(T _)
        {
            // Not meaningful for arrays.
            ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_FixedSizeCollection);
        }

        private bool Contains<T>(T value)
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            return Array.IndexOf(@this, value, 0, @this.Length) >= 0;
        }

        private bool get_IsReadOnly<T>()
        {
            return true;
        }

        private void Clear<T>()
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!

            ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_ReadOnlyCollection);
        }

        private int IndexOf<T>(T value)
        {
            // ! Warning: "this" is an array, not an SZArrayHelper. See comments above
            // ! or you may introduce a security hole!
            T[] @this = Unsafe.As<T[]>(this);
            return Array.IndexOf(@this, value, 0, @this.Length);
        }

        private void Insert<T>(int _, T _1)
        {
            // Not meaningful for arrays
            ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_FixedSizeCollection);
        }

        private bool Remove<T>(T _)
        {
            // Not meaningful for arrays
            ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_FixedSizeCollection);
            return default;
        }

        private void RemoveAt<T>(int _)
        {
            // Not meaningful for arrays
            ThrowHelper.ThrowNotSupportedException(ExceptionResource.NotSupported_FixedSizeCollection);
        }
    }
#pragma warning restore CA1822
}
