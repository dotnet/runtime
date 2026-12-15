// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

/// <summary>
/// Zero-copy marshaller for <see cref="Span{T}"/> across COM boundaries.
/// </summary>
/// <remarks>
/// For <see cref="MarshalMode.UnmanagedToManagedIn"/>, wraps the caller's native buffer directly in a
/// <see cref="Span{T}"/> without allocating or copying; writes to the span modify the native buffer in place.
/// For <see cref="MarshalMode.ManagedToUnmanagedIn"/>, delegates to <see cref="SpanMarshaller{T, TUnmanagedElement}.ManagedToUnmanagedIn"/>,
/// which pins blittable spans directly via <c>GetPinnableReference</c>.
/// </remarks>
[ContiguousCollectionMarshaller]
[CustomMarshaller(typeof(Span<>), MarshalMode.UnmanagedToManagedIn, typeof(NullableSpanMarshaller<,>.UnmanagedToManaged))]
[CustomMarshaller(typeof(Span<>), MarshalMode.ManagedToUnmanagedIn, typeof(SpanMarshaller<,>.ManagedToUnmanagedIn))]
public static unsafe class NullableSpanMarshaller<T, TUnmanagedElement>
    where T : unmanaged
    where TUnmanagedElement : unmanaged
{
    public struct UnmanagedToManaged
    {
        private TUnmanagedElement* _nativePtr;
        private int _numElements;

        public void FromUnmanaged(TUnmanagedElement* unmanaged) => _nativePtr = unmanaged;

        public ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(int numElements)
        {
            _numElements = numElements;
            return default;
        }

        public Span<T> GetManagedValuesDestination(int numElements) => default;

        public Span<T> ToManaged()
        {
            if (typeof(T) != typeof(TUnmanagedElement))
                throw new NotSupportedException($"{nameof(NullableSpanMarshaller<,>)} requires identical managed and unmanaged element types; use [In, Out] T[] for custom-marshalled elements.");

            if (_nativePtr is null || _numElements < 0)
                return default;

            return MemoryMarshal.CreateSpan(ref Unsafe.AsRef<T>(_nativePtr), _numElements);
        }
    }
}

/// <summary>
/// Marshaller for <see cref="ReadOnlySpan{T}"/> across COM boundaries.
/// </summary>
/// <remarks>
/// Wraps the native buffer zero-copy when <typeparamref name="T"/> and <typeparamref name="TUnmanagedElement"/> are identical;
/// otherwise allocates a managed buffer so the source generator invokes the inner element marshaller for each element.
/// </remarks>
[ContiguousCollectionMarshaller]
[CustomMarshaller(typeof(ReadOnlySpan<>), MarshalMode.UnmanagedToManagedIn, typeof(NullableReadOnlySpanMarshaller<,>.UnmanagedToManaged))]
[CustomMarshaller(typeof(ReadOnlySpan<>), MarshalMode.ManagedToUnmanagedIn, typeof(ReadOnlySpanMarshaller<,>.ManagedToUnmanagedIn))]
public static unsafe class NullableReadOnlySpanMarshaller<T, TUnmanagedElement>
    where T : unmanaged
    where TUnmanagedElement : unmanaged
{
    public struct UnmanagedToManaged
    {
        private TUnmanagedElement* _nativePtr;
        private int _numElements;
        private T[]? _managedBuffer;

        public void FromUnmanaged(TUnmanagedElement* unmanaged) => _nativePtr = unmanaged;

        public ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(int numElements)
        {
            _numElements = numElements;
            if (typeof(T) == typeof(TUnmanagedElement) || _nativePtr is null || numElements <= 0)
                return default;

            return new ReadOnlySpan<TUnmanagedElement>(_nativePtr, numElements);
        }

        public Span<T> GetManagedValuesDestination(int numElements)
        {
            if (typeof(T) == typeof(TUnmanagedElement) || _nativePtr is null || numElements <= 0)
                return default;

            _managedBuffer = new T[numElements];
            return _managedBuffer;
        }

        public ReadOnlySpan<T> ToManaged()
        {
            if (_nativePtr is null || _numElements < 0)
                return default;

            if (typeof(T) == typeof(TUnmanagedElement) || _numElements == 0)
                return MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef<T>(_nativePtr), _numElements);

            return _managedBuffer;
        }
    }
}

internal static class DacSpanExtensions
{
    public static bool IsNull<T>(this Span<T> span) => Unsafe.IsNullRef(ref MemoryMarshal.GetReference(span));
    public static bool IsNull<T>(this ReadOnlySpan<T> span) => Unsafe.IsNullRef(ref MemoryMarshal.GetReference(span));
}
