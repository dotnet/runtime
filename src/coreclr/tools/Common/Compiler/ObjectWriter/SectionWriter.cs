// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using ILCompiler.DependencyAnalysis;
using Internal.Text;

namespace ILCompiler.ObjectWriter
{
    internal struct SectionWriter
    {
        private readonly ObjectWriter _objectWriter;
        private readonly SectionData _sectionData;

        public int SectionIndex { get; init; }
        public readonly IBufferWriter<byte> Buffer => _sectionData.BufferWriter;

        internal SectionWriter(
            ObjectWriter objectWriter,
            int sectionIndex,
            SectionData sectionData)
        {
            _objectWriter = objectWriter;
            SectionIndex = sectionIndex;
            _sectionData = sectionData;
        }

        public readonly void EmitData(ReadOnlyMemory<byte> data)
        {
            _sectionData.AppendData(data);
        }

        public readonly void EmitAlignment(int alignment)
        {
            _objectWriter.UpdateSectionAlignment(SectionIndex, alignment);

            long position = Position;
            int padding = (int)(((position + alignment - 1) & ~(alignment - 1)) - position);
            _sectionData.AppendPadding(padding);
        }

        public readonly void EmitRelocation(
            long relativeOffset,
            Span<byte> data,
            RelocType relocType,
            Utf8String symbolName,
            long addend)
        {
            _objectWriter.EmitRelocation(
                SectionIndex,
                Position + relativeOffset,
                data,
                relocType,
                symbolName,
                addend);
        }

        public readonly void EmitSymbolDefinition(
            Utf8String symbolName,
            long relativeOffset = 0,
            int size = 0,
            bool global = false,
            long? objectStart = null)
        {
            _objectWriter.EmitSymbolDefinition(
                SectionIndex,
                symbolName,
                Position + relativeOffset,
                size,
                global,
                objectStart ?? Position);
        }

        public readonly void EmitSymbolReference(
            RelocType relocType,
            Utf8String symbolName,
            long addend = 0)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            int size = relocType == RelocType.IMAGE_REL_BASED_DIR64 ? sizeof(ulong) : sizeof(uint);
            Span<byte> buffer = bufferWriter.GetSpan(size);
            buffer.Slice(0, size).Clear();
            _objectWriter.EmitRelocation(
                SectionIndex,
                Position,
                buffer,
                relocType,
                symbolName,
                addend);
            bufferWriter.Advance(size);
        }

        public readonly void Write(ReadOnlySpan<byte> value)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            value.CopyTo(bufferWriter.GetSpan(value.Length));
            bufferWriter.Advance(value.Length);
        }

        public readonly void WriteUnsigned(uint value)
        {
            if (value < 128)
            {
                WriteByte((byte)(value * 2));
            }
            else if (value < 128 * 128)
            {
                WriteByte((byte)(value * 4 + 1));
                WriteByte((byte)(value >> 6));
            }
            else if (value < 128 * 128 * 128)
            {
                WriteByte((byte)(value * 8 + 3));
                WriteByte((byte)(value >> 5));
                WriteByte((byte)(value >> 13));
            }
            else if (value < 128 * 128 * 128 * 128)
            {
                WriteByte((byte)(value * 16 + 7));
                WriteByte((byte)(value >> 4));
                WriteByte((byte)(value >> 12));
                WriteByte((byte)(value >> 20));
            }
            else
            {
                WriteByte(15);
                WriteLittleEndian(value);
            }
        }

        public readonly void WriteULEB128(ulong value) => DwarfHelper.WriteULEB128(_sectionData.BufferWriter, value);

        public readonly void WriteSLEB128(long value) => DwarfHelper.WriteSLEB128(_sectionData.BufferWriter, value);

        public readonly void WriteByte(byte value)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            bufferWriter.GetSpan(1)[0] = value;
            bufferWriter.Advance(1);
        }

        public readonly void WriteLittleEndian<T>(T value)
            where T : IBinaryInteger<T>
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            Span<byte> buffer = bufferWriter.GetSpan(value.GetByteCount());
            bufferWriter.Advance(value.WriteLittleEndian(buffer));
        }

        public readonly void WriteUtf8String(Utf8String value)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            int size = value.Length + 1;
            Span<byte> buffer = bufferWriter.GetSpan(size);
            value.AsSpan().CopyTo(buffer);
            buffer[size - 1] = 0;
            bufferWriter.Advance(size);
        }

        public readonly void WriteUtf8String(string value)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            int size = Encoding.UTF8.GetByteCount(value) + 1;
            Span<byte> buffer = bufferWriter.GetSpan(size);
            Encoding.UTF8.GetBytes(value, buffer);
            buffer[size - 1] = 0;
            bufferWriter.Advance(size);
        }

        public readonly void WriteUtf8StringNoNull(string value)
        {
            IBufferWriter<byte> bufferWriter = _sectionData.BufferWriter;
            int size = Encoding.UTF8.GetByteCount(value);
            Span<byte> buffer = bufferWriter.GetSpan(size);
            Encoding.UTF8.GetBytes(value, buffer);
            bufferWriter.Advance(size);
        }

        public readonly void WriteUtf8WithLength(string value)
        {
            WriteULEB128((ulong)Encoding.UTF8.GetByteCount(value));
            WriteUtf8StringNoNull(value);
        }

        public readonly void WritePadding(int size) => _sectionData.AppendPadding(size);

        public readonly long Position => _sectionData.Length;
    }
}
