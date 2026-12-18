// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace System.Text.Json
{
    public sealed partial class JsonDocument
    {
        [StructLayout(LayoutKind.Sequential)]
        internal readonly struct DbRow
        {
            internal const int Size = 12;
            internal const int SizeOrLengthOffset = 4;
            internal const int NumberOfRowsOffset = 8;

            // Sign bit is currently unassigned
            private readonly int _location;

            // Sign bit is used for "HasComplexChildren" (StartArray)
            private readonly int _sizeOrLengthUnion;

            // Top nybble is JsonTokenType
            // remaining nybbles are the number of rows to skip to get to the next value
            // This isn't limiting on the number of rows, since Span.MaxLength / sizeof(DbRow) can't
            // exceed that range.
            private readonly int _numberOfRowsAndTypeUnion;

            /// <summary>
            /// Index into the payload
            /// </summary>
            internal int Location => _location;

            /// <summary>
            /// length of text in JSON payload (or number of elements if its a JSON array)
            /// </summary>
            internal int SizeOrLength => _sizeOrLengthUnion & int.MaxValue;

            internal bool IsUnknownSize => _sizeOrLengthUnion == UnknownSize;

            /// <summary>
            /// String/PropertyName: Unescaping is required.
            /// Array: At least one element is an object/array.
            /// Otherwise; false
            /// </summary>
            internal bool HasComplexChildren => _sizeOrLengthUnion < 0;

            internal int NumberOfRows =>
                _numberOfRowsAndTypeUnion & 0x0FFFFFFF; // Number of rows that the current JSON element occupies within the database

            internal JsonTokenType TokenType => (JsonTokenType)(unchecked((uint)_numberOfRowsAndTypeUnion) >> 28);

            internal const int UnknownSize = -1;

            internal DbRow(JsonTokenType jsonTokenType, int location, int sizeOrLength)
            {
                Debug.Assert(jsonTokenType is > JsonTokenType.None and <= JsonTokenType.Null);
                Debug.Assert((byte)jsonTokenType < 1 << 4);
                Debug.Assert(location >= 0);
                Debug.Assert(sizeOrLength >= UnknownSize);
                Debug.Assert(sizeof(DbRow) == Size);

                _location = location;
                _sizeOrLengthUnion = sizeOrLength;
                _numberOfRowsAndTypeUnion = (int)jsonTokenType << 28;
            }

            private DbRow(int location, int sizeOrLengthUnion, int numberOfRowsAndTypeUnion)
            {
                _location = location;
                _sizeOrLengthUnion = sizeOrLengthUnion;
                _numberOfRowsAndTypeUnion = numberOfRowsAndTypeUnion;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static DbRow Read(ReadOnlySpan<byte> source)
            {
                source = source.Slice(0, Size);
                return new DbRow(
                    BinaryPrimitives.ReadInt32LittleEndian(source),
                    BinaryPrimitives.ReadInt32LittleEndian(source.Slice(SizeOrLengthOffset)),
                    BinaryPrimitives.ReadInt32LittleEndian(source.Slice(NumberOfRowsOffset)));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void Write(Span<byte> destination)
            {
                destination = destination.Slice(0, Size);
                BinaryPrimitives.WriteInt32LittleEndian(destination, _location);
                BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(SizeOrLengthOffset), _sizeOrLengthUnion);
                BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(NumberOfRowsOffset), _numberOfRowsAndTypeUnion);
            }

            internal bool IsSimpleValue => TokenType >= JsonTokenType.PropertyName;
        }
    }
}
