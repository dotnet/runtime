// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

namespace System.Formats.Cbor
{
    public partial class CborWriter
    {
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

            // Only transcode directly when the worst-case encoding already fits in the buffer,
            // so that the buffer is never grown for an encoding that would have fit.
            if (value.Length <= 256 && _buffer.Length - _offset >= 3 + value.Length * 3)
            {
                int predictedHeaderLength = value.Length < (byte)CborAdditionalInfo.Additional8BitData
                    ? 1
                    : (value.Length <= byte.MaxValue ? 2 : 3);
                int maxByteCount = value.Length * 3;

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

            WriteTextStringIncremental(value);
        }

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

        private void WriteTextStringIncremental(ReadOnlySpan<char> value)
        {
            int predictedHeaderLength = GetIntegerEncodingLength((ulong)value.Length);
            EnsureWriteCapacity(checked(predictedHeaderLength + value.Length));

            int payloadStart = _offset + predictedHeaderLength;
            OperationStatus status = Ascii.FromUtf16(value, _buffer.AsSpan(payloadStart, value.Length), out int totalBytesWritten);
            if (status == OperationStatus.Done)
            {
                WriteTextStringHeader(value.Length);
                RecordIndefiniteLengthTextStringChunk(value.Length);
                _offset += value.Length;
                AdvanceDataItemCounters();
                return;
            }

            ReadOnlySpan<char> remaining = value.Slice(totalBytesWritten);
            bool replaceInvalidSequences = !_requiresUtf8Validation;

            while (true)
            {
                Span<byte> destination = _buffer.AsSpan(payloadStart + totalBytesWritten);
                OperationStatus utf8Status = Utf8.FromUtf16(
                    remaining,
                    destination,
                    out int charsRead,
                    out int bytesWritten,
                    replaceInvalidSequences: replaceInvalidSequences,
                    isFinalBlock: true);

                totalBytesWritten = checked(totalBytesWritten + bytesWritten);

                if (utf8Status == OperationStatus.Done)
                {
                    break;
                }

                if (utf8Status == OperationStatus.InvalidData)
                {
                    _buffer.AsSpan(payloadStart, totalBytesWritten).Clear();
                    ThrowInvalidUtf8String(value);
                }

                Debug.Assert(utf8Status == OperationStatus.DestinationTooSmall);
                remaining = remaining.Slice(charsRead);

                long maxRemainingBytes = (long)remaining.Length * 3;
                int minExtra = maxRemainingBytes <= int.MaxValue - predictedHeaderLength - totalBytesWritten
                    ? (int)maxRemainingBytes
                    : Math.Max(remaining.Length, 4);
                int requiredPending = checked(predictedHeaderLength + totalBytesWritten + minExtra);
                EnsureWriteCapacityAndRelocatePrefix(requiredPending, payloadStart, payloadStart, totalBytesWritten);
            }

            int actualHeaderLength = GetIntegerEncodingLength((ulong)totalBytesWritten);
            if (actualHeaderLength != predictedHeaderLength)
            {
                EnsureWriteCapacityAndRelocatePrefix(
                    checked(actualHeaderLength + totalBytesWritten),
                    payloadStart,
                    _offset + actualHeaderLength,
                    totalBytesWritten);
            }

            WriteTextStringHeader(totalBytesWritten);
            RecordIndefiniteLengthTextStringChunk(totalBytesWritten);
            _offset += totalBytesWritten;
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
    }
}
