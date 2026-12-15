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
[NativeMarshalling(typeof(DacNullableByRefMarshaller<>))]
public ref struct DacNullableByRef<T> where T : unmanaged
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

    public DacNullableByRef(ref T value)
    {
        _value = ref value;
    }

    public static DacNullableByRef<T> Null => new(ref Unsafe.NullRef<T>());

    public void TrySet(T value)
    {
        if (!IsNullRef)
            _value = value;
    }

    public ref T GetPinnableReference() => ref _value;
}

/// <summary>
/// Stateful marshallers for <see cref="DacNullableByRef{T}"/>.
/// Native type is <c>T*</c>.
/// </summary>
[CustomMarshaller(typeof(DacNullableByRef<>), MarshalMode.UnmanagedToManagedIn, typeof(DacNullableByRefMarshaller<>.UnmanagedToManaged))]
[CustomMarshaller(typeof(DacNullableByRef<>), MarshalMode.ManagedToUnmanagedIn, typeof(DacNullableByRefMarshaller<>.ManagedToUnmanaged))]
public static unsafe class DacNullableByRefMarshaller<T> where T : unmanaged
{
    public struct UnmanagedToManaged
    {
        private T* _nativePtr;

        public void FromUnmanaged(T* nativePtr) => _nativePtr = nativePtr;

        public DacNullableByRef<T> ToManaged() => _nativePtr is null
            ? DacNullableByRef<T>.Null
            : new DacNullableByRef<T>(ref Unsafe.AsRef<T>(_nativePtr));
    }

    public ref struct ManagedToUnmanaged
    {
        private DacNullableByRef<T> _managed;

        public void FromManaged(DacNullableByRef<T> managed) => _managed = managed;

        public ref T GetPinnableReference() => ref _managed.GetPinnableReference();

        public T* ToUnmanaged() => (T*)Unsafe.AsPointer(ref _managed.GetPinnableReference());
    }
}
