// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Buffers
{
    internal sealed class PointerMemoryManager<T> : MemoryManager<T> where T : struct
    {
        private readonly unsafe void* _pointer;
        private readonly int _length;

        internal unsafe PointerMemoryManager(void* pointer, int length)
        {
            // SAFETY: To be audited
            unsafe
            {
                _pointer = pointer;
            }
            _length = length;
        }

        protected override void Dispose(bool disposing)
        {
        }

        public override Span<T> GetSpan()
        {
            // SAFETY: To be audited
            unsafe
            {
                return new Span<T>(_pointer, _length);
            }
        }

        public override MemoryHandle Pin(int elementIndex = 0)
        {
            throw new NotSupportedException();
        }

        public override void Unpin()
        {
        }
    }
}
