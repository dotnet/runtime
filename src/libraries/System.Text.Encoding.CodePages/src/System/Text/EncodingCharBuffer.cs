// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace System.Text
{
    internal sealed class EncodingCharBuffer
    {
        private unsafe char* _chars;
        private readonly unsafe char* _charStart;
        private readonly unsafe char* _charEnd;
        private int _charCountResult;
        private readonly EncodingNLS _enc;
        private readonly DecoderNLS? _decoder;
        private readonly unsafe byte* _byteStart;
        private readonly unsafe byte* _byteEnd;
        private unsafe byte* _bytes;
        private readonly DecoderFallbackBuffer _fallbackBuffer;
        private DecoderFallbackBufferHelper _fallbackBufferHelper;

        internal unsafe EncodingCharBuffer(EncodingNLS enc, DecoderNLS? decoder, char* charStart, int charCount, byte* byteStart, int byteCount)
        {
            _enc = enc;
            _decoder = decoder;

            // SAFETY: To be audited
            unsafe
            {
                _chars = charStart;
                _charStart = charStart;
                _charEnd = charStart + charCount;

                _byteStart = byteStart;
                _bytes = byteStart;
                _byteEnd = byteStart + byteCount;

                if (_decoder == null)
                    _fallbackBuffer = enc.DecoderFallback.CreateFallbackBuffer();
                else
                    _fallbackBuffer = _decoder.FallbackBuffer;

                // If we're getting chars or getting char count we don't expect to have
                // to remember fallbacks between calls (so it should be empty)
                Debug.Assert(_fallbackBuffer.Remaining == 0,
                    "[Encoding.EncodingCharBuffer.EncodingCharBuffer]Expected empty fallback buffer for getchars/charcount");
                _fallbackBufferHelper = new DecoderFallbackBufferHelper(_fallbackBuffer);
                _fallbackBufferHelper.InternalInitialize(_bytes, _charEnd);
            }
        }

        internal bool AddChar(char ch, int numBytes)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_chars != null)
                {
                    if (_chars >= _charEnd)
                    {
                        // Throw maybe
                        _bytes -= numBytes;                                        // Didn't encode these bytes
                        _enc.ThrowCharsOverflow(_decoder, _chars == _charStart);    // Throw?
                        return false;                                           // No throw, but no store either
                    }

                    *(_chars++) = ch;
                }
            }
            _charCountResult++;
            return true;
        }

        internal bool AddChar(char ch)
        {
            return AddChar(ch, 1);
        }

        internal bool AddChar(char ch1, char ch2, int numBytes)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_chars is null)
                {
                    _charCountResult += 2;
                    return true;
                }
            }

            // Need room for 2 chars
            // SAFETY: To be audited
            unsafe
            {
                if (_charEnd - _chars < 2)
                {
                    // Throw maybe
                    _bytes -= numBytes;                                        // Didn't encode these bytes
                    _enc.ThrowCharsOverflow(_decoder, _chars == _charStart);    // Throw?
                    return false;                                           // No throw, but no store either
                }
            }
            return AddChar(ch1, numBytes) && AddChar(ch2, numBytes);
        }

        internal void AdjustBytes(int count)
        {
            // SAFETY: To be audited
            unsafe
            {
                _bytes = unchecked(_bytes + count);
            }
        }

        internal bool MoreData
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return _bytes < _byteEnd;
                }
            }
        }

        // Do we have count more bytes?
        internal bool EvenMoreData(int count)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (_bytes <= _byteEnd - count);
            }
        }

        // GetNextByte shouldn't be called unless the caller's already checked more data or even more data,
        // but we'll double check just to make sure.
        internal byte GetNextByte()
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(_bytes < _byteEnd, "[EncodingCharBuffer.GetNextByte]Expected more date");
                if (_bytes >= _byteEnd)
                    return 0;
                return *(_bytes++);
            }
        }

        internal int BytesUsed
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return unchecked((int)(_bytes - _byteStart));
                }
            }
        }

        internal bool Fallback(byte fallbackByte)
        {
            // Build our buffer
            byte[] byteBuffer = new byte[] { fallbackByte };

            // Do the fallback and add the data.
            return Fallback(byteBuffer);
        }

        internal bool Fallback(byte byte1, byte byte2)
        {
            // Build our buffer
            byte[] byteBuffer = new byte[] { byte1, byte2 };

            // Do the fallback and add the data.
            return Fallback(byteBuffer);
        }

        internal bool Fallback(byte byte1, byte byte2, byte byte3, byte byte4)
        {
            // Build our buffer
            byte[] byteBuffer = new byte[] { byte1, byte2, byte3, byte4 };

            // Do the fallback and add the data.
            return Fallback(byteBuffer);
        }

        internal bool Fallback(byte[] byteBuffer)
        {
            // Do the fallback and add the data.
            // SAFETY: To be audited
            unsafe
            {
                if (_chars != null)
                {
                    char* pTemp = _chars;
                    if (!_fallbackBufferHelper.InternalFallback(byteBuffer, _bytes, ref _chars))
                    {
                        // Throw maybe
                        _bytes -= byteBuffer.Length;                             // Didn't use how many ever bytes we're falling back
                        _fallbackBufferHelper.InternalReset();                         // We didn't use this fallback.
                        _enc.ThrowCharsOverflow(_decoder, _chars == _charStart);    // Throw?
                        return false;                                           // No throw, but no store either
                    }
                    _charCountResult += unchecked((int)(_chars - pTemp));
                }
                else
                {
                    _charCountResult += _fallbackBufferHelper.InternalFallback(byteBuffer, _bytes);
                }
            }

            return true;
        }

        internal int Count
        {
            get
            {
                return _charCountResult;
            }
        }
    }
}
