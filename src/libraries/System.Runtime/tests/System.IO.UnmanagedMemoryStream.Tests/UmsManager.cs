// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Xunit;

namespace System.IO.Tests
{
    // this class holds managed native memory used by UnmanagedMemoryStream
    internal class UmsManager : IDisposable
    {
        private readonly UnmanagedMemoryStream _stream;
        private IntPtr _memory;
        private bool _isDisposed;

        public UmsManager(FileAccess access, int capacity)
        {
            int memorySizeInBytes = capacity;
            _memory = Marshal.AllocHGlobal(memorySizeInBytes);
            byte* bytes = (byte*)_memory.ToPointer();
            byte* currentByte = bytes;
            for (int index = 0; index < memorySizeInBytes; index++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *currentByte = 0;
                }
                currentByte++;
            }
            // SAFETY: To be audited
            unsafe
            {
                _stream = new UnmanagedMemoryStream(bytes, memorySizeInBytes, memorySizeInBytes, access);
            }
        }

        public UmsManager(FileAccess access, byte[] seedData)
        {
            int memorySizeInBytes = seedData.Length;
            _memory = Marshal.AllocHGlobal(memorySizeInBytes);
            byte* destination = (byte*)_memory.ToPointer();
            fixed (byte* source = seedData)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Buffer.MemoryCopy(source, destination, memorySizeInBytes, memorySizeInBytes);
                }
            }
            // SAFETY: To be audited
            unsafe
            {
                _stream = new UnmanagedMemoryStream(destination, memorySizeInBytes, memorySizeInBytes, access);
            }
        }

        public UnmanagedMemoryStream Stream
        {
            get
            {
                return _stream;
            }
        }

        public byte[] ToArray()
        {
            long count = _stream.Length;
            var array = new byte[count];
            // SAFETY: To be audited
            unsafe
            {
                byte* source = (byte*)_memory.ToPointer();
                fixed (byte* destination = array)
                {
                    Buffer.MemoryCopy(source, destination, array.Length, count);
                }
            }

            return array;
        }

        #region IDisposable
        protected void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stream.Dispose();
            }
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal(_memory);
            }
        }

        public void Dispose()
        {
            Dispose(true);
            _isDisposed = true;
        }

        ~UmsManager()
        {
            Assert.True(_isDisposed); // please dispose the context
        }
        #endregion
    }
}
