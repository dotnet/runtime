// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.IO;

namespace System.Reflection.Internal
{
    /// <summary>
    /// Represents raw memory owned by an external object.
    /// </summary>
    internal sealed class ExternalMemoryBlockProvider : MemoryBlockProvider
    {
        private unsafe byte* _memory;
        private int _size;

        public unsafe ExternalMemoryBlockProvider(byte* memory, int size)
        {
            // SAFETY: To be audited
            unsafe
            {
                _memory = memory;
            }
            _size = size;
        }

        public override int Size
        {
            get
            {
                return _size;
            }
        }

        protected override AbstractMemoryBlock GetMemoryBlockImpl(int start, int size)
        {
            // SAFETY: To be audited
            unsafe
            {
                return new ExternalMemoryBlock(this, _memory + start, size);
            }
        }

        protected override void Dispose(bool disposing)
        {
            Debug.Assert(disposing);

            // we don't own the memory, just null out the pointer.
            // SAFETY: To be audited
            unsafe
            {
                _memory = null;
            }
            _size = 0;
        }

        public unsafe byte* Pointer
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _memory;
                }
            }
        }
    }
}
