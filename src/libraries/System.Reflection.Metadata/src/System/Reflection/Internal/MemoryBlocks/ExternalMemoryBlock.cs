// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Reflection.Internal
{
    /// <summary>
    /// Class representing raw memory but not owning the memory.
    /// </summary>
    internal sealed class ExternalMemoryBlock : AbstractMemoryBlock
    {
        // keeps the owner of the memory alive as long as the block is alive:
        private readonly object _memoryOwner;

        private unsafe byte* _buffer;
        private int _size;

        public unsafe ExternalMemoryBlock(object memoryOwner, byte* buffer, int size)
        {
            _memoryOwner = memoryOwner;
            // SAFETY: To be audited
            unsafe
            {
                _buffer = buffer;
            }
            _size = size;
        }

        public override void Dispose()
        {
            // SAFETY: To be audited
            unsafe
            {
                _buffer = null;
            }
            _size = 0;
        }

        public override unsafe byte* Pointer
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _buffer;
                }
            }
        }
        public override int Size => _size;
    }
}
