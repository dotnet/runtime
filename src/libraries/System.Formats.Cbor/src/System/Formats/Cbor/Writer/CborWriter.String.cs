// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if NET
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text.Unicode;
#endif
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace System.Formats.Cbor
{
    public partial class CborWriter
    {
        // Implements major type 2,3 encoding per https://tools.ietf.org/html/rfc7049#section-2.1

        // keeps track of chunk offsets for written indefinite-length string ranges
        private List<(int Offset, int Length)>? _currentIndefiniteLengthStringRanges;

        /// <summary>Writes a buffer as a byte string encoding (major type 2).</summary>
        /// <param name="value">The value to write.</param>
        /// <exception cref="ArgumentNullException">The provided value cannot be <see langword="null" />.</exception>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        public void WriteByteString(byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);

            WriteByteString(value.AsSpan());
        }

        /// <summary>Writes a buffer as a byte string encoding (major type 2).</summary>
        /// <param name="value">The value to write.</param>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        public void WriteByteString(ReadOnlySpan<byte> value)
        {
            WriteUnsignedInteger(CborMajorType.ByteString, (ulong)value.Length);
            EnsureWriteCapacity(value.Length);

            if (ConvertIndefiniteLengthEncodings && _currentMajorType == CborMajorType.ByteString)
            {
                // operation is writing chunk of an indefinite-length string
                // the string will be converted to a definite-length encoding later,
                // so we need to record the ranges of each chunk
                Debug.Assert(_currentIndefiniteLengthStringRanges != null);
                _currentIndefiniteLengthStringRanges.Add((_offset, value.Length));
            }

            value.CopyTo(_buffer.AsSpan(_offset));
            _offset += value.Length;
            AdvanceDataItemCounters();
        }

        /// <summary>Writes the start of an indefinite-length byte string (major type 2).</summary>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        /// <remarks>
        /// Pushes a context where definite-length chunks of the same major type can be written.
        /// In canonical conformance modes, the writer will reject indefinite-length writes unless
        /// the <see cref="ConvertIndefiniteLengthEncodings" /> flag is enabled.
        /// </remarks>
        public void WriteStartIndefiniteLengthByteString()
        {
            if (!ConvertIndefiniteLengthEncodings && _requiresDefiniteLengthItems)
            {
                throw new InvalidOperationException(SR.Format(SR.Cbor_ConformanceMode_IndefiniteLengthItemsNotSupported, ConformanceMode));
            }

            EnsureMaxDepthNotExceeded();

            if (ConvertIndefiniteLengthEncodings)
            {
                // Writer does not allow indefinite-length encodings.
                // We need to keep track of chunk offsets to convert to
                // a definite-length encoding once writing is complete.
                _currentIndefiniteLengthStringRanges ??= new List<(int, int)>();
            }

            EnsureWriteCapacity(1);
            WriteInitialByte(new CborInitialByte(CborMajorType.ByteString, CborAdditionalInfo.IndefiniteLength));
            PushDataItem(CborMajorType.ByteString, definiteLength: NoDefiniteLength);
        }

        /// <summary>Writes the end of an indefinite-length byte string (major type 2).</summary>
        /// <exception cref="InvalidOperationException">The written data is not accepted under the current conformance mode.</exception>
        public void WriteEndIndefiniteLengthByteString()
        {
            PopDataItem(CborMajorType.ByteString);
            AdvanceDataItemCounters();
        }

        /// <summary>Writes a buffer as a UTF-8 string encoding (major type 3).</summary>
        /// <param name="value">The value to write.</param>
        /// <exception cref="ArgumentNullException">The provided value cannot be <see langword="null" />.</exception>
        /// <exception cref="ArgumentException">The supplied string is not a valid UTF-8 encoding, which is not permitted under the current conformance mode.</exception>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        public void WriteTextString(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            WriteTextString(value.AsSpan());
        }

        /// <summary>Writes a buffer as a UTF-8 string encoding (major type 3).</summary>
        /// <param name="value">The value to write.</param>
        /// <exception cref="ArgumentException">The supplied string is not a valid UTF-8 encoding, which is not permitted under the current conformance mode.</exception>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        public void WriteTextString(ReadOnlySpan<char> value)
        {
#if NET
            if (_definiteLength == _itemsWritten || _currentMajorType == CborMajorType.ByteString)
            {
                ThrowInvalidWriteTextStringState(value);
            }

            if (value.IsEmpty)
            {
                EnsureWriteCapacity(1);
                _buffer[_offset++] = new CborInitialByte(CborMajorType.TextString, 0).InitialByte;
                RecordIndefiniteLengthTextStringChunk(0);
                AdvanceDataItemCounters();
                return;
            }

            if (value.Length <= 256)
            {
                int predictedHeaderLength = value.Length < (byte)CborAdditionalInfo.Additional8BitData
                    ? 1
                    : (value.Length <= byte.MaxValue ? 2 : 3);
                int maxByteCount = value.Length * 3;
                EnsureWriteCapacity(3 + maxByteCount);

                int payloadStart = _offset + predictedHeaderLength;
                OperationStatus status = Ascii.FromUtf16(value, _buffer.AsSpan(payloadStart, value.Length), out int asciiBytesWritten);
                if (status == OperationStatus.Done)
                {
                    if (value.Length < (byte)CborAdditionalInfo.Additional8BitData)
                    {
                        _buffer[_offset++] = (byte)(((int)CborMajorType.TextString << 5) | value.Length);
                    }
                    else
                    {
                        WriteTextStringHeader(value.Length);
                    }

                    RecordIndefiniteLengthTextStringChunk(value.Length);
                    _offset += value.Length;
                    AdvanceDataItemCounters();
                    return;
                }

                WriteNonAsciiSmallTextString(value, asciiBytesWritten, predictedHeaderLength, maxByteCount);
                return;
            }

            WriteLargeTextString(value);
#else
            Encoding utf8Encoding = _encoding;

            int length;
            try
            {
                length = utf8Encoding.GetByteCount(value);
            }
            catch (EncoderFallbackException e)
            {
                throw new ArgumentException(SR.Cbor_Writer_InvalidUtf8String, e);
            }

            WriteUnsignedInteger(CborMajorType.TextString, (ulong)length);
            EnsureWriteCapacity(length);

            if (ConvertIndefiniteLengthEncodings && _currentMajorType == CborMajorType.TextString)
            {
                // operation is writing chunk of an indefinite-length string
                // the string will be converted to a definite-length encoding later,
                // so we need to record the ranges of each chunk
                Debug.Assert(_currentIndefiniteLengthStringRanges != null);
                _currentIndefiniteLengthStringRanges.Add((_offset, length));
            }

            utf8Encoding.GetBytes(value, _buffer.AsSpan(_offset, length));
            _offset += length;
            AdvanceDataItemCounters();
#endif
        }

#if NET
        private void WriteNonAsciiSmallTextString(ReadOnlySpan<char> value, int asciiBytesWritten, int predictedHeaderLength, int maxByteCount)
        {
            int payloadStart = _offset + predictedHeaderLength;
            OperationStatus utf8Status = Utf8.FromUtf16(
                value.Slice(asciiBytesWritten),
                _buffer.AsSpan(payloadStart + asciiBytesWritten, maxByteCount - asciiBytesWritten),
                out _,
                out int remainingBytesWritten,
                replaceInvalidSequences: !_requiresUtf8Validation,
                isFinalBlock: true);

            if (utf8Status == OperationStatus.InvalidData)
            {
                _buffer.AsSpan(payloadStart, asciiBytesWritten + remainingBytesWritten).Clear();
                ThrowInvalidUtf8String(value);
            }

            Debug.Assert(utf8Status == OperationStatus.Done);
            int totalLength = asciiBytesWritten + remainingBytesWritten;
            int actualHeaderLength = totalLength < (byte)CborAdditionalInfo.Additional8BitData
                ? 1
                : (totalLength <= byte.MaxValue ? 2 : 3);
            if (actualHeaderLength != predictedHeaderLength)
            {
                _buffer.AsSpan(payloadStart, totalLength).CopyTo(_buffer.AsSpan(_offset + actualHeaderLength));
            }

            WriteTextStringHeader(totalLength);
            RecordIndefiniteLengthTextStringChunk(totalLength);
            _offset += totalLength;
            AdvanceDataItemCounters();
        }

        private void WriteLargeTextString(ReadOnlySpan<char> value)
        {
            int predictedHeaderLength = GetIntegerEncodingLength((ulong)value.Length);
            EnsureWriteCapacity(checked(predictedHeaderLength + value.Length));

            int payloadStart = _offset + predictedHeaderLength;
            OperationStatus status = Ascii.FromUtf16(value, _buffer.AsSpan(payloadStart, value.Length), out int asciiBytesWritten);
            if (status == OperationStatus.Done)
            {
                WriteTextStringHeader(value.Length);
                RecordIndefiniteLengthTextStringChunk(value.Length);
                _offset += value.Length;
                AdvanceDataItemCounters();
                return;
            }

            ReadOnlySpan<char> remaining = value.Slice(asciiBytesWritten);
            Encoding utf8Encoding = _encoding;
            int remainingLength;
            try
            {
                remainingLength = utf8Encoding.GetByteCount(remaining);
            }
            catch (EncoderFallbackException e)
            {
                _buffer.AsSpan(payloadStart, asciiBytesWritten).Clear();
                throw new ArgumentException(SR.Cbor_Writer_InvalidUtf8String, e);
            }

            int totalLength = checked(asciiBytesWritten + remainingLength);
            int actualHeaderLength = GetIntegerEncodingLength((ulong)totalLength);
            EnsureWriteCapacityAndRelocatePrefix(
                checked(actualHeaderLength + totalLength),
                payloadStart,
                _offset + actualHeaderLength,
                asciiBytesWritten);

            utf8Encoding.GetBytes(remaining, _buffer.AsSpan(_offset + actualHeaderLength + asciiBytesWritten, remainingLength));
            WriteTextStringHeader(totalLength);
            RecordIndefiniteLengthTextStringChunk(totalLength);
            _offset += totalLength;
            AdvanceDataItemCounters();
        }

        private void EnsureWriteCapacityAndRelocatePrefix(int pendingCount, int sourceOffset, int targetOffset, int length)
        {
            if (pendingCount < 0)
            {
                throw new OverflowException();
            }

            byte[] oldBuffer = _buffer;
            EnsureWriteCapacity(pendingCount);

            if (length > 0 && (!ReferenceEquals(oldBuffer, _buffer) || sourceOffset != targetOffset))
            {
                oldBuffer.AsSpan(sourceOffset, length).CopyTo(_buffer.AsSpan(targetOffset));
            }
        }

        private void WriteTextStringHeader(int length)
        {
            Debug.Assert(length >= 0);

            if (length < (byte)CborAdditionalInfo.Additional8BitData)
            {
                _buffer[_offset++] = new CborInitialByte(CborMajorType.TextString, (CborAdditionalInfo)length).InitialByte;
            }
            else if (length <= byte.MaxValue)
            {
                _buffer[_offset++] = new CborInitialByte(CborMajorType.TextString, CborAdditionalInfo.Additional8BitData).InitialByte;
                _buffer[_offset++] = (byte)length;
            }
            else if (length <= ushort.MaxValue)
            {
                _buffer[_offset++] = new CborInitialByte(CborMajorType.TextString, CborAdditionalInfo.Additional16BitData).InitialByte;
                BinaryPrimitives.WriteUInt16BigEndian(_buffer.AsSpan(_offset), (ushort)length);
                _offset += sizeof(ushort);
            }
            else
            {
                _buffer[_offset++] = new CborInitialByte(CborMajorType.TextString, CborAdditionalInfo.Additional32BitData).InitialByte;
                BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(_offset), (uint)length);
                _offset += sizeof(uint);
            }
        }

        private void RecordIndefiniteLengthTextStringChunk(int length)
        {
            if (ConvertIndefiniteLengthEncodings && _currentMajorType == CborMajorType.TextString)
            {
                // operation is writing chunk of an indefinite-length string
                // the string will be converted to a definite-length encoding later,
                // so we need to record the ranges of each chunk
                Debug.Assert(_currentIndefiniteLengthStringRanges != null);
                _currentIndefiniteLengthStringRanges.Add((_offset, length));
            }
        }

        [DoesNotReturn]
        private void ThrowInvalidWriteTextStringState(ReadOnlySpan<char> value)
        {
            try
            {
                _ = _encoding.GetByteCount(value);
            }
            catch (EncoderFallbackException e)
            {
                throw new ArgumentException(SR.Cbor_Writer_InvalidUtf8String, e);
            }

            WriteInitialByte(new CborInitialByte(CborMajorType.TextString, 0));
            Debug.Fail("Expected WriteInitialByte to throw for invalid text string state.");
            throw new InvalidOperationException();
        }

        [DoesNotReturn]
        private void ThrowInvalidUtf8String(ReadOnlySpan<char> value)
        {
            try
            {
                _ = _encoding.GetByteCount(value);
            }
            catch (EncoderFallbackException e)
            {
                throw new ArgumentException(SR.Cbor_Writer_InvalidUtf8String, e);
            }

            Debug.Fail("Expected _encoding.GetByteCount to throw EncoderFallbackException for invalid UTF-16 input.");
            throw new ArgumentException(SR.Cbor_Writer_InvalidUtf8String);
        }
#endif

        /// <summary>Writes the start of an indefinite-length UTF-8 string (major type 3).</summary>
        /// <exception cref="InvalidOperationException"><para>Writing a new value exceeds the definite length of the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The major type of the encoded value is not permitted in the parent data item.</para>
        /// <para>-or-</para>
        /// <para>The written data is not accepted under the current conformance mode.</para></exception>
        /// <remarks>
        /// Pushes a context where definite-length chunks of the same major type can be written.
        /// In canonical conformance modes, the writer will reject indefinite-length writes unless
        /// the <see cref="ConvertIndefiniteLengthEncodings" /> flag is enabled.
        /// </remarks>
        public void WriteStartIndefiniteLengthTextString()
        {
            if (!ConvertIndefiniteLengthEncodings && _requiresDefiniteLengthItems)
            {
                throw new InvalidOperationException(SR.Format(SR.Cbor_ConformanceMode_IndefiniteLengthItemsNotSupported, ConformanceMode));
            }

            EnsureMaxDepthNotExceeded();

            if (ConvertIndefiniteLengthEncodings)
            {
                // Writer does not allow indefinite-length encodings.
                // We need to keep track of chunk offsets to convert to
                // a definite-length encoding once writing is complete.
                _currentIndefiniteLengthStringRanges ??= new List<(int, int)>();
            }

            EnsureWriteCapacity(1);
            WriteInitialByte(new CborInitialByte(CborMajorType.TextString, CborAdditionalInfo.IndefiniteLength));
            PushDataItem(CborMajorType.TextString, definiteLength: NoDefiniteLength);
        }

        /// <summary>Writes the end of an indefinite-length UTF-8 string (major type 3).</summary>
        /// <exception cref="InvalidOperationException">The written data is not accepted under the current conformance mode.</exception>
        public void WriteEndIndefiniteLengthTextString()
        {
            PopDataItem(CborMajorType.TextString);
            AdvanceDataItemCounters();
        }

        // perform an in-place conversion of an indefinite-length encoding into an equivalent definite-length
        private void PatchIndefiniteLengthString(CborMajorType type)
        {
            Debug.Assert(type == CborMajorType.ByteString || type == CborMajorType.TextString);
            Debug.Assert(_currentIndefiniteLengthStringRanges != null);

            int initialOffset = _offset;

            // calculate the definite length of the concatenated string
            int definiteLength = 0;
            foreach ((int _, int length) in _currentIndefiniteLengthStringRanges)
            {
                definiteLength += length;
            }

            Span<byte> buffer = _buffer.AsSpan();

            // copy chunks to a temporary buffer
            byte[] tempBuffer = s_bufferPool.Rent(definiteLength);
            Span<byte> tempSpan = tempBuffer.AsSpan(0, definiteLength);

            Span<byte> s = tempSpan;
            foreach ((int offset, int length) in _currentIndefiniteLengthStringRanges)
            {
                buffer.Slice(offset, length).CopyTo(s);
                s = s.Slice(length);
            }
            Debug.Assert(s.IsEmpty);

            // write back to the original buffer
            _offset = _frameOffset - 1;
            WriteUnsignedInteger(type, (ulong)definiteLength);
            tempSpan.CopyTo(buffer.Slice(_offset, definiteLength));
            _offset += definiteLength;

            // clean up
            s_bufferPool.Return(tempBuffer);
            _currentIndefiniteLengthStringRanges.Clear();
            buffer.Slice(_offset, initialOffset - _offset).Clear();
        }
    }
}
