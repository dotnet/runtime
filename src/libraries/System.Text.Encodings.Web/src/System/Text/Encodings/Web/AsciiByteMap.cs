// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace System.Text.Encodings.Web
{
    /// <summary>
    /// A lookup map that maps individual ASCII chars to a single byte.
    /// Storing a 0 byte indicates that no mapping exists for this input.
    /// </summary>
    internal struct AsciiByteMap
    {
        private const int BufferSize = 128;
#if NET
        private ByteBuffer Buffer;

        [InlineArray(BufferSize)]
        private struct ByteBuffer
        {
            private byte _element0;
        }
#else
        private fixed byte Buffer[BufferSize];
#endif

        internal void InsertAsciiChar(char key, byte value)
        {
            Debug.Assert(key < BufferSize);
            Debug.Assert(value != 0);

            if (key < BufferSize)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Buffer[key] = value;
                }
            }
        }

        /// <summary>
        /// Returns false if <paramref name="key"/> is non-ASCII or if it
        /// maps to a zero value.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly bool TryLookup(Rune key, out byte value)
        {
            if (key.IsAscii)
            {
                byte entry;
                // SAFETY: To be audited
                unsafe
                {
                    entry = Buffer[key.Value];
                }
                if (entry != 0)
                {
                    value = entry;
                    return true;
                }
            }

            value = default;
            return false;
        }
    }
}
