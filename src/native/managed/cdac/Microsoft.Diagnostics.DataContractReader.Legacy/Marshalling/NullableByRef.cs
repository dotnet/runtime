// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

/// <summary>
/// Represents a nullable unmanaged pointer parameter (<c>T*</c>) across COM boundaries.
/// </summary>
/// <remarks>
/// Wraps a raw <c>T*</c> as a managed <c>ref T</c> without heap allocation.
/// When the caller passes <c>NULL</c>, <see cref="IsNullRef"/> is <see langword="true"/>
/// and accessing <see cref="Value"/> throws <see cref="NullReferenceException"/>.
/// </remarks>
/// <typeparam name="T">The unmanaged pointee type.</typeparam>
[NativeMarshalling(typeof(NullableByRefMarshaller<>))]
public ref struct NullableByRef<T> where T : unmanaged
{
    private ref T _value;

    public bool IsNullRef => Unsafe.IsNullRef(ref _value);

    public ref T Value
    {
        get
        {
            if (IsNullRef)
                throw new NullReferenceException();

            return ref _value;
        }
    }

    public NullableByRef(ref T value)
    {
        _value = ref value;
    }

    public static NullableByRef<T> Null => new(ref Unsafe.NullRef<T>());

    public void TrySet(T value)
    {
        if (!IsNullRef)
            _value = value;
    }

    public ref T GetPinnableReference() => ref _value;
}

/// <summary>
/// Stateful marshallers for <see cref="NullableByRef{T}"/>.
/// Native type is <c>T*</c>.
/// </summary>
[CustomMarshaller(typeof(NullableByRef<>), MarshalMode.UnmanagedToManagedIn, typeof(NullableByRefMarshaller<>.UnmanagedToManaged))]
[CustomMarshaller(typeof(NullableByRef<>), MarshalMode.ManagedToUnmanagedIn, typeof(NullableByRefMarshaller<>.ManagedToUnmanaged))]
public static unsafe class NullableByRefMarshaller<T> where T : unmanaged
{
    public struct UnmanagedToManaged
    {
        private T* _nativePtr;

        public void FromUnmanaged(T* nativePtr) => _nativePtr = nativePtr;

        public NullableByRef<T> ToManaged() => _nativePtr is null
            ? NullableByRef<T>.Null
            : new NullableByRef<T>(ref Unsafe.AsRef<T>(_nativePtr));
    }

    public ref struct ManagedToUnmanaged
    {
        private NullableByRef<T> _managed;

        public void FromManaged(NullableByRef<T> managed) => _managed = managed;

        public ref T GetPinnableReference() => ref _managed.GetPinnableReference();

        public T* ToUnmanaged() => (T*)Unsafe.AsPointer(ref _managed.GetPinnableReference());
    }
}
