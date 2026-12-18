// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;

namespace System.Reflection
{
    [CLSCompliant(false)]
    public sealed class Pointer : ISerializable
    {
        // CoreCLR: Do not add or remove fields without updating the ReflectionPointer class in runtimehandles.h
        private readonly unsafe void* _ptr;
        private readonly RuntimeType _ptrType;

        private unsafe Pointer(void* ptr, RuntimeType ptrType)
        {
            // SAFETY: To be audited
            unsafe
            {
                _ptr = ptr;
            }
            _ptrType = ptrType;
        }

        public static unsafe object Box(void* ptr, Type type)
        {
            ArgumentNullException.ThrowIfNull(type);

            if (!type.IsPointer)
                throw new ArgumentException(SR.Arg_MustBePointer, nameof(ptr));
            if (type is not RuntimeType rtType)
                throw new ArgumentException(SR.Arg_MustBeType, nameof(type));

            // SAFETY: To be audited
            unsafe
            {
                return new Pointer(ptr, rtType);
            }
        }

        /// <safety>Returns the pointer value previously stored in the boxed Pointer instance; it reads only a managed field and performs no dereference of the pointer.</safety>
        public static void* Unbox(object ptr)
        {
            if (ptr is Pointer p)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return p._ptr;
                }
            }

            throw new ArgumentException(SR.Arg_MustBePointer, nameof(ptr));
        }

        /// <summary>Gets the type of the pointer stored in this instance.</summary>
        /// <value>A pointer type, for example <c>int*</c>.</value>
        public Type PointerType => _ptrType;

        /// <summary>Gets the pointer stored in this instance.</summary>
        /// <value>The address stored in this instance.</value>
        /// <safety>Returns the pointer value stored in this instance; it reads only a managed field and performs no dereference of the pointer.</safety>
        public void* Value
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _ptr;
                }
            }
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is Pointer pointer)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _ptr == pointer._ptr;
                }
            }

            return false;
        }

        public override int GetHashCode()
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((nuint)_ptr).GetHashCode();
            }
        }

        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }
    }
}
