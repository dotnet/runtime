// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Swift.Runtime
{
    // <summary>
    // Represents Swift UnsafeBufferPointer in C#.
    // </summary>
    internal readonly struct UnsafeBufferPointer<T> where T : unmanaged
    {
        private readonly unsafe T* _baseAddress;
        private readonly nint _count;
        public unsafe UnsafeBufferPointer(T* baseAddress, nint count)
        {
            // SAFETY: To be audited
            unsafe
            {
                _baseAddress = baseAddress;
            }
            _count = count;
        }

        public unsafe T* BaseAddress
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _baseAddress;
                }
            }
        }
        public nint Count => _count;
    }

    // <summary>
    // Represents Swift UnsafeMutableBufferPointer in C#.
    // </summary>
    internal readonly struct UnsafeMutableBufferPointer<T> where T : unmanaged
    {
        private readonly unsafe T* _baseAddress;
        private readonly nint _count;
        public unsafe UnsafeMutableBufferPointer(T* baseAddress, nint count)
        {
            // SAFETY: To be audited
            unsafe
            {
                _baseAddress = baseAddress;
            }
            _count = count;
        }

        public unsafe T* BaseAddress
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _baseAddress;
                }
            }
        }
        public nint Count => _count;
    }
}
