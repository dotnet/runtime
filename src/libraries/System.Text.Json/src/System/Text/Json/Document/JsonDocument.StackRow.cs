// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Text.Json
{
    public sealed partial class JsonDocument
    {
        // SizeOrLength - offset - 0 - size - 4
        // NumberOfRows - offset - 4 - size - 4
        [StructLayout(LayoutKind.Sequential)]
        private readonly struct StackRow
        {
            internal const int Size = 8;
            private const int NumberOfRowsOffset = 4;

            internal readonly int SizeOrLength;
            internal readonly int NumberOfRows;

            internal StackRow(int sizeOrLength = 0, int numberOfRows = -1)
            {
                Debug.Assert(sizeOrLength >= 0);
                Debug.Assert(numberOfRows >= -1);

                SizeOrLength = sizeOrLength;
                NumberOfRows = numberOfRows;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static StackRow Read(ReadOnlySpan<byte> source)
            {
                source = source.Slice(0, Size);
                return new StackRow(
                    BinaryPrimitives.ReadInt32LittleEndian(source),
                    BinaryPrimitives.ReadInt32LittleEndian(source.Slice(NumberOfRowsOffset)));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void Write(Span<byte> destination)
            {
                destination = destination.Slice(0, Size);
                BinaryPrimitives.WriteInt32LittleEndian(destination, SizeOrLength);
                BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(NumberOfRowsOffset), NumberOfRows);
            }
        }
    }
}
