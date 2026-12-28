// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using System.Threading;

namespace System.Text
{
    // DBCSCodePageEncoding
    //
    internal class DBCSCodePageEncoding : BaseCodePageEncoding
    {
        // Pointers to our memory section parts
        protected unsafe char* mapBytesToUnicode = null;      // char 65536
        protected unsafe ushort* mapUnicodeToBytes = null;      // byte 65536

        protected const char UNKNOWN_CHAR_FLAG = (char)0x0;
        protected const char UNICODE_REPLACEMENT_CHAR = (char)0xFFFD;
        protected const char LEAD_BYTE_CHAR = (char)0xFFFE;   // For lead bytes

        // Note that even though we provide bytesUnknown and byteCountUnknown,
        // They aren't actually used because of the fallback mechanism. (char is though)
        private ushort _bytesUnknown;
        private int _byteCountUnknown;
        protected char charUnknown;

        public DBCSCodePageEncoding(int codePage) : this(codePage, codePage)
        {
        }

        internal DBCSCodePageEncoding(int codePage, int dataCodePage) : base(codePage, dataCodePage)
        {
        }

        internal DBCSCodePageEncoding(int codePage, int dataCodePage, EncoderFallback enc, DecoderFallback dec) : base(codePage, dataCodePage, enc, dec)
        {
        }

        internal static unsafe char ReadChar(char *pChar)
        {
            if (BitConverter.IsLittleEndian)
            {
              // SAFETY: To be audited
              unsafe
              {
                  return *pChar;
              }
            }
            else
            {
              // SAFETY: To be audited
              unsafe
              {
                  return (char)BinaryPrimitives.ReverseEndianness((ushort)*pChar);
              }
            }
        }

        // MBCS data section:
        //
        // We treat each multibyte pattern as 2 bytes in our table.  If it's a single byte, then the high byte
        // for that position will be 0.  When the table is loaded, leading bytes are flagged with 0xFFFE, so
        // when reading the table look up with each byte.  If the result is 0xFFFE, then use 2 bytes to read
        // further data.  FFFF is a special value indicating that the Unicode code is the same as the
        // character code (this helps us support code points < 0x20).  FFFD is used as replacement character.
        //
        // Normal table:
        // WCHAR*     -  Starting with MB code point 0.
        //               FFFF indicates we are to use the multibyte value for our code point.
        //               FFFE is the lead byte mark.  (This should only appear in positions < 0x100)
        //               FFFD is the replacement (unknown character) mark.
        //               2-20 means to advance the pointer 2-0x20 characters.
        //               1 means to advance to the multibyte position contained in the next char.
        //               0 has no specific meaning (May not be possible.)
        //
        // Table ends when multibyte position has advanced to 0xFFFF.
        //
        // Bytes->Unicode Best Fit table:
        // WCHAR*     -  Same as normal table, except first wchar is byte position to start at.
        //
        // Unicode->Bytes Best Fit Table:
        // WCHAR*     -  Same as normal table, except first wchar is char position to start at and
        //               we loop through unicode code points and the table has the byte points that
        //               correspond to those unicode code points.
        // We have a managed code page entry, so load our tables
        //
        protected override void LoadManagedCodePage()
        {
            Debug.Assert(m_codePageHeader?.Length > 0);

            fixed (byte* pBytes = &m_codePageHeader![0])
            {
                CodePageHeader* pCodePage = (CodePageHeader*)pBytes;

                // Should be loading OUR code page
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(pCodePage->CodePage == dataTableCodePage,
                        "[DBCSCodePageEncoding.LoadManagedCodePage]Expected to load data table code page");

                    // Make sure we're really a 1-byte code page
                    if (pCodePage->ByteCount != 2)
                        throw new NotSupportedException(SR.Format(SR.NotSupported_NoCodepageData, CodePage));
                    // Remember our unknown bytes & chars
                    _bytesUnknown = pCodePage->ByteReplace;
                    charUnknown = pCodePage->UnicodeReplace;
                }

                // Need to make sure the fallback buffer's fallback char is correct
                if (DecoderFallback is InternalDecoderBestFitFallback)
                {
                    ((InternalDecoderBestFitFallback)(DecoderFallback)).cReplacement = charUnknown;
                }

                // Is our replacement bytesUnknown a single or double byte character?
                _byteCountUnknown = 1;
                if (_bytesUnknown > 0xff)
                    _byteCountUnknown++;

                // We use fallback encoder, which uses ?, which so far all of our tables do as well
                Debug.Assert(_bytesUnknown == 0x3f,
                    "[DBCSCodePageEncoding.LoadManagedCodePage]Expected 0x3f (?) as unknown byte character");

                // Get our mapped section (bytes to allocate = 2 bytes per 65536 Unicode chars + 2 bytes per 65536 DBCS chars)
                // Plus 4 byte to remember CP # when done loading it. (Don't want to get IA64 or anything out of alignment)
                int sizeToAllocate = 65536 * 2 * 2 + 4 + iExtraBytes;
                // SAFETY: To be audited
                unsafe
                {
                    byte* pNativeMemory = GetNativeMemory(sizeToAllocate);
                    Unsafe.InitBlockUnaligned(pNativeMemory, 0, (uint)sizeToAllocate);

                    mapBytesToUnicode = (char*)pNativeMemory;
                    mapUnicodeToBytes = (ushort*)(pNativeMemory + 65536 * 2);
                }

                // Need to read our data file and fill in our section.
                // WARNING: Multiple code pieces could do this at once (so we don't have to lock machine-wide)
                //          so be careful here.  Only stick legal values in here, don't stick temporary values.

                // Move to the beginning of the data section

                byte[] buffer = new byte[m_dataSize];
                lock (s_streamLock)
                {
                    s_codePagesEncodingDataStream.Seek(m_firstDataWordOffset, SeekOrigin.Begin);
                    int bytesRead = s_codePagesEncodingDataStream.Read(buffer, 0, m_dataSize);
                    Debug.Assert(bytesRead == m_dataSize, "s_codePagesEncodingDataStream.Read should have read a full buffer.");
                }

                fixed (byte* pBuffer = buffer)
                {
                    char* pData = (char*)pBuffer;

                    // We start at bytes position 0
                    int bytePosition = 0;
                    int useBytes = 0;

                    while (bytePosition < 0x10000)
                    {
                        // Get the next byte
                        char input;
                        // SAFETY: To be audited
                        unsafe
                        {
                            input = ReadChar(pData);
                        }
                        pData++;

                        // build our table:
                        if (input == 1)
                        {
                            // Use next data as our byte position
                            // SAFETY: To be audited
                            unsafe
                            {
                                bytePosition = (int)ReadChar(pData);
                            }
                            pData++;
                            continue;
                        }
                        else if (input < 0x20 && input > 0)
                        {
                            // Advance input characters
                            bytePosition += input;
                            continue;
                        }
                        else if (input == 0xFFFF)
                        {
                            // Same as our bytePosition
                            useBytes = bytePosition;
                            input = unchecked((char)bytePosition);
                        }
                        else if (input == LEAD_BYTE_CHAR) // 0xfffe
                        {
                            // Lead byte mark
                            Debug.Assert(bytePosition < 0x100, "[DBCSCodePageEncoding.LoadManagedCodePage]expected lead byte to be < 0x100");
                            useBytes = bytePosition;
                            // input stays 0xFFFE
                        }
                        else if (input == UNICODE_REPLACEMENT_CHAR)
                        {
                            // Replacement char is already done
                            bytePosition++;
                            continue;
                        }
                        else
                        {
                            // Use this character
                            useBytes = bytePosition;
                            // input == input;
                        }

                        // We may need to clean up the selected character & position
                        if (CleanUpBytes(ref useBytes))
                        {
                            // Use this selected character at the selected position, don't do this if not supposed to.
                            if (input != LEAD_BYTE_CHAR)
                            {
                                // Don't do this for lead byte marks.
                                // SAFETY: To be audited
                                unsafe
                                {
                                    mapUnicodeToBytes[input] = unchecked((ushort)useBytes);
                                }
                            }
                            // SAFETY: To be audited
                            unsafe
                            {
                                mapBytesToUnicode[useBytes] = input;
                            }
                        }
                        bytePosition++;
                    }
                }

                // See if we have any clean up to do
                // SAFETY: To be audited
                unsafe
                {
                    CleanUpEndBytes(mapBytesToUnicode);
                }
            }
        }

        // Any special processing for this code page
        protected virtual bool CleanUpBytes(ref int bytes)
        {
            return true;
        }

        // Any special processing for this code page
        protected virtual unsafe void CleanUpEndBytes(char* chars)
        {
        }

        // Private object for locking instead of locking on a public type for SQL reliability work.
        private static object InternalSyncObject =>
            field ?? Interlocked.CompareExchange(ref field, new object(), null) ?? field;

        // Read in our best fit table
        protected override void ReadBestFitTable()
        {
            // Lock so we don't confuse ourselves.
            lock (InternalSyncObject)
            {
                // If we got a best fit array already then don't do this
                if (arrayUnicodeBestFit == null)
                {
                    //
                    // Read in Best Fit table.
                    //

                    // First we have to advance past original character mapping table
                    // Move to the beginning of the data section
                    byte[] buffer = new byte[m_dataSize];
                    lock (s_streamLock)
                    {
                        s_codePagesEncodingDataStream.Seek(m_firstDataWordOffset, SeekOrigin.Begin);
                        int bytesRead = s_codePagesEncodingDataStream.Read(buffer, 0, m_dataSize);
                        Debug.Assert(bytesRead == m_dataSize, "s_codePagesEncodingDataStream.Read should have read a full buffer.");
                    }

                    fixed (byte* pBuffer = buffer)
                    {
                        char* pData = (char*)pBuffer;


                        // We start at bytes position 0
                        int bytesPosition = 0;

                        while (bytesPosition < 0x10000)
                        {
                            // Get the next byte
                            char input;
                            // SAFETY: To be audited
                            unsafe
                            {
                                input = ReadChar(pData);
                            }
                            pData++;

                            // build our table:
                            if (input == 1)
                            {
                                // Use next data as our byte position
                                // SAFETY: To be audited
                                unsafe
                                {
                                    bytesPosition = (int)ReadChar(pData);
                                }
                                pData++;
                            }
                            else if (input < 0x20 && input > 0)
                            {
                                // Advance input characters
                                bytesPosition += input;
                            }
                            else
                            {
                                // All other cases add 1 to bytes position
                                bytesPosition++;
                            }
                        }

                        // Now bytesPosition is at start of bytes->unicode best fit table
                        char* pBytes2Unicode = pData;

                        // Now pData should be pointing to first word of bytes -> unicode best fit table
                        // (which we're also not using at the moment)
                        int iBestFitCount = 0;
                        // SAFETY: To be audited
                        unsafe
                        {
                            bytesPosition = ReadChar(pData);
                        }
                        pData++;

                        while (bytesPosition < 0x10000)
                        {
                            // Get the next byte
                            char input;
                            // SAFETY: To be audited
                            unsafe
                            {
                                input = ReadChar(pData);
                            }
                            pData++;

                            // build our table:
                            if (input == 1)
                            {
                                // Use next data as our byte position
                                // SAFETY: To be audited
                                unsafe
                                {
                                    bytesPosition = (int)ReadChar(pData);
                                }
                                pData++;
                            }
                            else if (input < 0x20 && input > 0)
                            {
                                // Advance input characters
                                bytesPosition += input;
                            }
                            else
                            {
                                // Use this character (unless it's unknown, unk just skips 1)
                                if (input != UNICODE_REPLACEMENT_CHAR)
                                {
                                    int correctedChar = bytesPosition;
                                    if (CleanUpBytes(ref correctedChar))
                                    {
                                        // Sometimes correction makes them the same as no best fit, skip those.
                                        // SAFETY: To be audited
                                        unsafe
                                        {
                                            if (mapBytesToUnicode[correctedChar] != input)
                                            {
                                                iBestFitCount++;
                                            }
                                        }
                                    }
                                }

                                // Position gets incremented in any case.
                                bytesPosition++;
                            }
                        }

                        // Now we know how big the best fit table has to be
                        char[] arrayTemp = new char[iBestFitCount * 2];

                        // Now we know how many best fits we have, so go back & read them in
                        iBestFitCount = 0;
                        pData = pBytes2Unicode;
                        // SAFETY: To be audited
                        unsafe
                        {
                            bytesPosition = ReadChar(pData);
                        }
                        pData++;
                        bool bOutOfOrder = false;

                        // Read it all in again
                        while (bytesPosition < 0x10000)
                        {
                            // Get the next byte
                            char input;
                            // SAFETY: To be audited
                            unsafe
                            {
                                input = ReadChar(pData);
                            }
                            pData++;

                            // build our table:
                            if (input == 1)
                            {
                                // Use next data as our byte position
                                // SAFETY: To be audited
                                unsafe
                                {
                                    bytesPosition = (int)ReadChar(pData);
                                }
                                pData++;
                            }
                            else if (input < 0x20 && input > 0)
                            {
                                // Advance input characters
                                bytesPosition += input;
                            }
                            else
                            {
                                // Use this character (unless its unknown, unk just skips 1)
                                if (input != UNICODE_REPLACEMENT_CHAR)
                                {
                                    int correctedChar = bytesPosition;
                                    if (CleanUpBytes(ref correctedChar))
                                    {
                                        // Sometimes correction makes them same as no best fit, skip those.
                                        // SAFETY: To be audited
                                        unsafe
                                        {
                                            if (mapBytesToUnicode[correctedChar] != input)
                                            {
                                                if (correctedChar != bytesPosition)
                                                    bOutOfOrder = true;

                                                arrayTemp[iBestFitCount++] = unchecked((char)correctedChar);
                                                arrayTemp[iBestFitCount++] = input;
                                            }
                                        }
                                    }
                                }

                                // Position gets incremented in any case.
                                bytesPosition++;
                            }
                        }

                        // If they're out of order we need to sort them.
                        if (bOutOfOrder)
                        {
                            Debug.Assert((arrayTemp.Length / 2) < 20,
                                $"[DBCSCodePageEncoding.ReadBestFitTable]Expected small best fit table < 20 for code page {CodePage}, not {arrayTemp.Length / 2}");

                            for (int i = 0; i < arrayTemp.Length - 2; i += 2)
                            {
                                int iSmallest = i;
                                char cSmallest = arrayTemp[i];

                                for (int j = i + 2; j < arrayTemp.Length; j += 2)
                                {
                                    // Find smallest one for front
                                    if (cSmallest > arrayTemp[j])
                                    {
                                        cSmallest = arrayTemp[j];
                                        iSmallest = j;
                                    }
                                }

                                // If smallest one is something else, switch them
                                if (iSmallest != i)
                                {
                                    char temp = arrayTemp[iSmallest];
                                    arrayTemp[iSmallest] = arrayTemp[i];
                                    arrayTemp[i] = temp;
                                    temp = arrayTemp[iSmallest + 1];
                                    arrayTemp[iSmallest + 1] = arrayTemp[i + 1];
                                    arrayTemp[i + 1] = temp;
                                }
                            }
                        }

                        // Remember our array
                        arrayBytesBestFit = arrayTemp;

                        // Now were at beginning of Unicode -> Bytes best fit table, need to count them
                        char* pUnicode2Bytes = pData;
                        int unicodePosition;
                        // SAFETY: To be audited
                        unsafe
                        {
                            unicodePosition = ReadChar(pData++);
                        }
                        iBestFitCount = 0;

                        while (unicodePosition < 0x10000)
                        {
                            // Get the next byte
                            char input;
                            // SAFETY: To be audited
                            unsafe
                            {
                                input = ReadChar(pData);
                            }
                            pData++;

                            // build our table:
                            if (input == 1)
                            {
                                // Use next data as our byte position
                                // SAFETY: To be audited
                                unsafe
                                {
                                    unicodePosition = (int)ReadChar(pData);
                                }
                                pData++;
                            }
                            else if (input < 0x20 && input > 0)
                            {
                                // Advance input characters
                                unicodePosition += input;
                            }
                            else
                            {
                                // Same as our unicodePosition or use this character
                                if (input > 0)
                                    iBestFitCount++;
                                unicodePosition++;
                            }
                        }

                        // Allocate our table
                        arrayTemp = new char[iBestFitCount * 2];

                        // Now do it again to fill the array with real values
                        pData = pUnicode2Bytes;
                        // SAFETY: To be audited
                        unsafe
                        {
                            unicodePosition = ReadChar(pData++);
                        }
                        iBestFitCount = 0;

                        while (unicodePosition < 0x10000)
                        {
                            // Get the next byte
                            char input;
                            // SAFETY: To be audited
                            unsafe
                            {
                                input = ReadChar(pData);
                            }
                            pData++;

                            // build our table:
                            if (input == 1)
                            {
                                // Use next data as our byte position
                                // SAFETY: To be audited
                                unsafe
                                {
                                    unicodePosition = (int)ReadChar(pData);
                                }
                                pData++;
                            }
                            else if (input < 0x20 && input > 0)
                            {
                                // Advance input characters
                                unicodePosition += input;
                            }
                            else
                            {
                                if (input > 0)
                                {
                                    // Use this character, may need to clean it up
                                    int correctedChar = (int)input;
                                    if (CleanUpBytes(ref correctedChar))
                                    {
                                        arrayTemp[iBestFitCount++] = unchecked((char)unicodePosition);
                                        // Have to map it to Unicode because best fit will need Unicode value of best fit char.
                                        // SAFETY: To be audited
                                        unsafe
                                        {
                                            arrayTemp[iBestFitCount++] = mapBytesToUnicode[correctedChar];
                                        }
                                    }
                                }
                                unicodePosition++;
                            }
                        }

                        // Remember our array
                        arrayUnicodeBestFit = arrayTemp;
                    }
                }
            }
        }

        // GetByteCount
        // Note: We start by assuming that the output will be the same as count.  Having
        // an encoder or fallback may change that assumption
        public override unsafe int GetByteCount(char* chars, int count, EncoderNLS? encoder)
        {
            // Just need to ASSERT, this is called by something else internal that checked parameters already
            Debug.Assert(count >= 0, "[DBCSCodePageEncoding.GetByteCount]count is negative");
            Debug.Assert(chars != null, "[DBCSCodePageEncoding.GetByteCount]chars is null");

            // Assert because we shouldn't be able to have a null encoder.
            Debug.Assert(EncoderFallback != null, "[DBCSCodePageEncoding.GetByteCount]Attempting to use null fallback");

            CheckMemorySection();

            // Get any left over characters
            char charLeftOver = (char)0;
            if (encoder != null)
            {
                charLeftOver = encoder.charLeftOver;

                // Only count if encoder.m_throwOnOverflow
                if (encoder.InternalHasFallbackBuffer && encoder.FallbackBuffer.Remaining > 0)
                    throw new ArgumentException(SR.Format(SR.Argument_EncoderFallbackNotEmpty, EncodingName, encoder.Fallback.GetType()));
            }

            // prepare our end
            int byteCount = 0;
            char* charEnd = chars + count;

            // For fallback we will need a fallback buffer
            EncoderFallbackBuffer? fallbackBuffer = null;

            EncoderFallbackBufferHelper fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);

            // We may have a left over character from last time, try and process it.
            if (charLeftOver > 0)
            {
                Debug.Assert(char.IsHighSurrogate(charLeftOver), "[DBCSCodePageEncoding.GetByteCount]leftover character should be high surrogate");
                Debug.Assert(encoder != null,
                    "[DBCSCodePageEncoding.GetByteCount]Expect to have encoder if we have a charLeftOver");

                // Since left over char was a surrogate, it'll have to be fallen back.
                // Get Fallback
                fallbackBuffer = encoder!.FallbackBuffer;
                fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);
                // SAFETY: To be audited
                unsafe
                {
                    fallbackHelper.InternalInitialize(chars, charEnd, encoder, false);
                    // This will fallback a pair if *chars is a low surrogate
                    fallbackHelper.InternalFallback(charLeftOver, ref chars);
                }
            }

            // Now we may have fallback char[] already (from the encoder)

            // We have to use fallback method.
            char ch;
            while ((ch = (fallbackBuffer == null) ? '\0' : fallbackHelper.InternalGetNextChar()) != 0 ||
                    chars < charEnd)
            {
                // First unwind any fallback
                if (ch == 0)
                {
                    // No fallback, just get next char
                    // SAFETY: To be audited
                    unsafe
                    {
                        ch = *chars;
                    }
                    chars++;
                }

                // get byte for this char
                ushort sTemp;
                // SAFETY: To be audited
                unsafe
                {
                    sTemp = mapUnicodeToBytes[ch];
                }

                // Check for fallback, this'll catch surrogate pairs too.
                if (sTemp == 0 && ch != (char)0)
                {
                    if (fallbackBuffer == null)
                    {
                        // Initialize the buffer
                        if (encoder == null)
                            fallbackBuffer = EncoderFallback!.CreateFallbackBuffer();
                        else
                            fallbackBuffer = encoder.FallbackBuffer;

                        fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);
                        // SAFETY: To be audited
                        unsafe
                        {
                            fallbackHelper.InternalInitialize(charEnd - count, charEnd, encoder, false);
                        }
                    }


                    // Get Fallback
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalFallback(ch, ref chars);
                    }
                    continue;
                }

                // We'll use this one
                byteCount++;
                if (sTemp >= 0x100)
                    byteCount++;
            }

            return (int)byteCount;
        }

        public override unsafe int GetBytes(char* chars, int charCount,
                                                byte* bytes, int byteCount, EncoderNLS? encoder)
        {
            // Just need to ASSERT, this is called by something else internal that checked parameters already
            Debug.Assert(bytes != null, "[DBCSCodePageEncoding.GetBytes]bytes is null");
            Debug.Assert(byteCount >= 0, "[DBCSCodePageEncoding.GetBytes]byteCount is negative");
            Debug.Assert(chars != null, "[DBCSCodePageEncoding.GetBytes]chars is null");
            Debug.Assert(charCount >= 0, "[DBCSCodePageEncoding.GetBytes]charCount is negative");

            // Assert because we shouldn't be able to have a null encoder.
            Debug.Assert(EncoderFallback != null, "[DBCSCodePageEncoding.GetBytes]Attempting to use null encoder fallback");

            CheckMemorySection();

            // For fallback we will need a fallback buffer
            EncoderFallbackBuffer? fallbackBuffer = null;

            // prepare our end
            char* charEnd = chars + charCount;
            char* charStart = chars;
            byte* byteStart = bytes;
            byte* byteEnd = bytes + byteCount;

            EncoderFallbackBufferHelper fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);

            // Get any left over characters
            char charLeftOver = (char)0;
            if (encoder != null)
            {
                charLeftOver = encoder.charLeftOver;
                Debug.Assert(charLeftOver == 0 || char.IsHighSurrogate(charLeftOver),
                    "[DBCSCodePageEncoding.GetBytes]leftover character should be high surrogate");

                // Go ahead and get the fallback buffer (need leftover fallback if converting)
                fallbackBuffer = encoder.FallbackBuffer;
                fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);
                // SAFETY: To be audited
                unsafe
                {
                    fallbackHelper.InternalInitialize(chars, charEnd, encoder, true);
                }

                // If we're not converting we must not have a fallback buffer
                if (encoder.m_throwOnOverflow && fallbackBuffer.Remaining > 0)
                    throw new ArgumentException(SR.Format(SR.Argument_EncoderFallbackNotEmpty, EncodingName, encoder.Fallback.GetType()));

                // We may have a left over character from last time, try and process it.
                if (charLeftOver > 0)
                {
                    Debug.Assert(encoder != null,
                        "[DBCSCodePageEncoding.GetBytes]Expect to have encoder if we have a charLeftOver");

                    // Since left over char was a surrogate, it'll have to be fallen back.
                    // Get Fallback
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalFallback(charLeftOver, ref chars);
                    }
                }
            }

            // Now we may have fallback char[] already from the encoder

            // Go ahead and do it, including the fallback.
            char ch;
            while ((ch = (fallbackBuffer == null) ? '\0' : fallbackHelper.InternalGetNextChar()) != 0 ||
                    chars < charEnd)
            {
                // First unwind any fallback
                if (ch == 0)
                {
                    // No fallback, just get next char
                    // SAFETY: To be audited
                    unsafe
                    {
                        ch = *chars;
                    }
                    chars++;
                }

                // get byte for this char
                ushort sTemp;
                // SAFETY: To be audited
                unsafe
                {
                    sTemp = mapUnicodeToBytes[ch];
                }

                // Check for fallback, this'll catch surrogate pairs too.
                if (sTemp == 0 && ch != (char)0)
                {
                    if (fallbackBuffer == null)
                    {
                        // Initialize the buffer
                        Debug.Assert(encoder == null,
                            "[DBCSCodePageEncoding.GetBytes]Expected delayed create fallback only if no encoder.");
                        fallbackBuffer = EncoderFallback!.CreateFallbackBuffer();
                        fallbackHelper = new EncoderFallbackBufferHelper(fallbackBuffer);
                        // SAFETY: To be audited
                        unsafe
                        {
                            fallbackHelper.InternalInitialize(charEnd - charCount, charEnd, encoder, true);
                        }
                    }

                    // Get Fallback
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalFallback(ch, ref chars);
                    }
                    continue;
                }

                // We'll use this one (or two)
                // Bounds check

                // Go ahead and add it, lead byte 1st if necessary
                if (sTemp >= 0x100)
                {
                    if (bytes + 1 >= byteEnd)
                    {
                        // didn't use this char, we'll throw or use buffer
                        if (fallbackBuffer == null || !fallbackHelper.bFallingBack)
                        {
                            Debug.Assert(chars > charStart,
                                "[DBCSCodePageEncoding.GetBytes]Expected chars to have advanced (double byte case)");
                            chars--;                                        // don't use last char
                        }
                        else
                            fallbackBuffer.MovePrevious();                  // don't use last fallback
                        ThrowBytesOverflow(encoder, chars == charStart);    // throw ?
                        break;                                              // don't throw, stop
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        *bytes = unchecked((byte)(sTemp >> 8));
                    }
                    bytes++;
                }
                // Single byte
                else if (bytes >= byteEnd)
                {
                    // didn't use this char, we'll throw or use buffer
                    if (fallbackBuffer == null || !fallbackHelper.bFallingBack)
                    {
                        Debug.Assert(chars > charStart,
                            "[DBCSCodePageEncoding.GetBytes]Expected chars to have advanced (single byte case)");
                        chars--;                                        // don't use last char
                    }
                    else
                        fallbackBuffer.MovePrevious();                  // don't use last fallback
                    ThrowBytesOverflow(encoder, chars == charStart);    // throw ?
                    break;                                              // don't throw, stop
                }

                // SAFETY: To be audited
                unsafe
                {
                    *bytes = unchecked((byte)(sTemp & 0xff));
                }
                bytes++;
            }

            // encoder stuff if we have one
            if (encoder != null)
            {
                // Fallback stuck it in encoder if necessary, but we have to clear MustFlush cases
                if (fallbackBuffer != null && !fallbackHelper.bUsedEncoder)
                    // Clear it in case of MustFlush
                    encoder.charLeftOver = (char)0;

                // Set our chars used count
                encoder.m_charsUsed = (int)(chars - charStart);
            }

            return (int)(bytes - byteStart);
        }

        // This is internal and called by something else,
        public override unsafe int GetCharCount(byte* bytes, int count, DecoderNLS? baseDecoder)
        {
            // Just assert, we're called internally so these should be safe, checked already
            Debug.Assert(bytes != null, "[DBCSCodePageEncoding.GetCharCount]bytes is null");
            Debug.Assert(count >= 0, "[DBCSCodePageEncoding.GetCharCount]byteCount is negative");

            CheckMemorySection();

            // Fix our decoder
            DBCSDecoder? decoder = (DBCSDecoder?)baseDecoder;

            // Get our fallback
            DecoderFallbackBuffer? fallbackBuffer = null;

            // We'll need to know where the end is
            byte* byteEnd = bytes + count;
            int charCount = count;  // Assume 1 char / byte

            // Shouldn't have anything in fallback buffer for GetCharCount
            // (don't have to check m_throwOnOverflow for count)
            Debug.Assert(decoder == null ||
                !decoder.InternalHasFallbackBuffer || decoder.FallbackBuffer.Remaining == 0,
                "[DBCSCodePageEncoding.GetCharCount]Expected empty fallback buffer at start");

            DecoderFallbackBufferHelper fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);

            // If we have a left over byte, use it
            if (decoder != null && decoder.bLeftOver > 0)
            {
                // We have a left over byte?
                if (count == 0)
                {
                    // No input though
                    if (!decoder.MustFlush)
                    {
                        // Don't have to flush
                        return 0;
                    }


                    Debug.Assert(fallbackBuffer == null,
                        "[DBCSCodePageEncoding.GetCharCount]Expected empty fallback buffer");
                    fallbackBuffer = decoder.FallbackBuffer;
                    fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalInitialize(bytes, null);
                    }

                    byte[] byteBuffer = new byte[] { unchecked((byte)decoder.bLeftOver) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        return fallbackHelper.InternalFallback(byteBuffer, bytes);
                    }
                }

                // Get our full info
                int iBytes = decoder.bLeftOver << 8;

                // This is either 1 known char or fallback
                // Already counted 1 char
                // Look up our bytes
                char cDecoder;
                // SAFETY: To be audited
                unsafe
                {
                    iBytes |= (*bytes);
                    bytes++;
                    cDecoder = mapBytesToUnicode[iBytes];
                }
                if (cDecoder == 0 && iBytes != 0)
                {
                    // Deallocate preallocated one
                    charCount--;

                    // We'll need a fallback
                    Debug.Assert(fallbackBuffer == null,
                        "[DBCSCodePageEncoding.GetCharCount]Expected empty fallback buffer for unknown pair");
                    fallbackBuffer = decoder.FallbackBuffer;
                    fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalInitialize(byteEnd - count, null);
                    }

                    // Do fallback, we know there are 2 bytes
                    byte[] byteBuffer = new byte[] { unchecked((byte)(iBytes >> 8)), unchecked((byte)iBytes) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        charCount += fallbackHelper.InternalFallback(byteBuffer, bytes);
                    }
                }
                // else we already reserved space for this one.
            }

            // Loop, watch out for fallbacks
            while (bytes < byteEnd)
            {
                // Faster if don't use *bytes++;
                int iBytes;
                char c;
                // SAFETY: To be audited
                unsafe
                {
                    iBytes = *bytes;
                    bytes++;
                    c = mapBytesToUnicode[iBytes];
                }

                // See if it was a double byte character
                if (c == LEAD_BYTE_CHAR)
                {
                    // It's a lead byte
                    charCount--; // deallocate preallocated lead byte
                    if (bytes < byteEnd)
                    {
                        // Have another to use, so use it
                        iBytes <<= 8;
                        // SAFETY: To be audited
                        unsafe
                        {
                            iBytes |= *bytes;
                            bytes++;
                            c = mapBytesToUnicode[iBytes];
                        }
                    }
                    else
                    {
                        // No input left
                        if (decoder == null || decoder.MustFlush)
                        {
                            // have to flush anyway, set to unknown so we use fallback
                            charCount++; // reallocate deallocated lead byte
                            c = UNKNOWN_CHAR_FLAG;
                        }
                        else
                        {
                            // We'll stick it in decoder
                            break;
                        }
                    }
                }

                // See if it was unknown.
                // Unknown and known chars already allocated, but fallbacks aren't
                if (c == UNKNOWN_CHAR_FLAG && iBytes != 0)
                {
                    if (fallbackBuffer == null)
                    {
                        if (decoder == null)
                            fallbackBuffer = DecoderFallback.CreateFallbackBuffer();
                        else
                            fallbackBuffer = decoder.FallbackBuffer;
                        fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                        // SAFETY: To be audited
                        unsafe
                        {
                            fallbackHelper.InternalInitialize(byteEnd - count, null);
                        }
                    }

                    // Do fallback
                    charCount--;    // Get rid of preallocated extra char
                    byte[] byteBuffer = iBytes < 0x100 ?
                        new byte[] { unchecked((byte)iBytes) } :
                        new byte[] { unchecked((byte)(iBytes >> 8)), unchecked((byte)iBytes) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        charCount += fallbackHelper.InternalFallback(byteBuffer, bytes);
                    }
                }
            }

            // Shouldn't have anything in fallback buffer for GetChars
            Debug.Assert(decoder == null || !decoder.m_throwOnOverflow ||
                !decoder.InternalHasFallbackBuffer || decoder.FallbackBuffer.Remaining == 0,
                "[DBCSCodePageEncoding.GetCharCount]Expected empty fallback buffer at end");

            // Return our count
            return charCount;
        }

        public override unsafe int GetChars(byte* bytes, int byteCount,
                                                char* chars, int charCount, DecoderNLS? baseDecoder)
        {
            // Just need to ASSERT, this is called by something else internal that checked parameters already
            Debug.Assert(bytes != null, "[DBCSCodePageEncoding.GetChars]bytes is null");
            Debug.Assert(byteCount >= 0, "[DBCSCodePageEncoding.GetChars]byteCount is negative");
            Debug.Assert(chars != null, "[DBCSCodePageEncoding.GetChars]chars is null");
            Debug.Assert(charCount >= 0, "[DBCSCodePageEncoding.GetChars]charCount is negative");

            CheckMemorySection();

            // Fix our decoder
            DBCSDecoder? decoder = (DBCSDecoder?)baseDecoder;

            // We'll need to know where the end is
            byte* byteStart = bytes;
            byte* byteEnd = bytes + byteCount;
            char* charStart = chars;
            char* charEnd = chars + charCount;
            bool bUsedDecoder = false;

            // Get our fallback
            DecoderFallbackBuffer? fallbackBuffer = null;

            // Shouldn't have anything in fallback buffer for GetChars
            Debug.Assert(decoder == null || !decoder.m_throwOnOverflow ||
                !decoder.InternalHasFallbackBuffer || decoder.FallbackBuffer.Remaining == 0,
                "[DBCSCodePageEncoding.GetChars]Expected empty fallback buffer at start");

            DecoderFallbackBufferHelper fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);

            // If we have a left over byte, use it
            if (decoder != null && decoder.bLeftOver > 0)
            {
                // We have a left over byte?
                if (byteCount == 0)
                {
                    // No input though
                    if (!decoder.MustFlush)
                    {
                        // Don't have to flush
                        return 0;
                    }

                    // Well, we're flushing, so use '?' or fallback
                    // fallback leftover byte
                    Debug.Assert(fallbackBuffer == null,
                        "[DBCSCodePageEncoding.GetChars]Expected empty fallback");
                    fallbackBuffer = decoder.FallbackBuffer;
                    fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalInitialize(bytes, charEnd);
                    }

                    // If no room, it's hopeless, this was 1st fallback
                    byte[] byteBuffer = new byte[] { unchecked((byte)decoder.bLeftOver) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!fallbackHelper.InternalFallback(byteBuffer, bytes, ref chars))
                            ThrowCharsOverflow(decoder, true);
                    }

                    decoder.bLeftOver = 0;

                    // Done, return it
                    return (int)(chars - charStart);
                }

                // Get our full info
                int iBytes = decoder.bLeftOver << 8;

                // Look up our bytes
                char cDecoder;
                // SAFETY: To be audited
                unsafe
                {
                    iBytes |= (*bytes);
                    bytes++;
                    cDecoder = mapBytesToUnicode[iBytes];
                }
                if (cDecoder == UNKNOWN_CHAR_FLAG && iBytes != 0)
                {
                    Debug.Assert(fallbackBuffer == null,
                        "[DBCSCodePageEncoding.GetChars]Expected empty fallback for two bytes");
                    fallbackBuffer = decoder.FallbackBuffer;
                    fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                    // SAFETY: To be audited
                    unsafe
                    {
                        fallbackHelper.InternalInitialize(byteEnd - byteCount, charEnd);
                    }

                    byte[] byteBuffer = new byte[] { unchecked((byte)(iBytes >> 8)), unchecked((byte)iBytes) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!fallbackHelper.InternalFallback(byteBuffer, bytes, ref chars))
                            ThrowCharsOverflow(decoder, true);
                    }
                }
                else
                {
                    // Do we have output room?, hopeless if not, this is first char
                    if (chars >= charEnd)
                        ThrowCharsOverflow(decoder, true);

                    // SAFETY: To be audited
                    unsafe
                    {
                        *(chars++) = cDecoder;
                    }
                }
            }

            // Loop, paying attention to our fallbacks.
            while (bytes < byteEnd)
            {
                // Faster if don't use *bytes++;
                int iBytes;
                char c;
                // SAFETY: To be audited
                unsafe
                {
                    iBytes = *bytes;
                    bytes++;
                    c = mapBytesToUnicode[iBytes];
                }

                // See if it was a double byte character
                if (c == LEAD_BYTE_CHAR)
                {
                    // Its a lead byte
                    if (bytes < byteEnd)
                    {
                        // Have another to use, so use it
                        iBytes <<= 8;
                        // SAFETY: To be audited
                        unsafe
                        {
                            iBytes |= *bytes;
                            bytes++;
                            c = mapBytesToUnicode[iBytes];
                        }
                    }
                    else
                    {
                        // No input left
                        if (decoder == null || decoder.MustFlush)
                        {
                            // have to flush anyway, set to unknown so we use fallback
                            c = UNKNOWN_CHAR_FLAG;
                        }
                        else
                        {
                            // Stick it in decoder
                            bUsedDecoder = true;
                            decoder.bLeftOver = (byte)iBytes;
                            break;
                        }
                    }
                }

                // See if it was unknown
                if (c == UNKNOWN_CHAR_FLAG && iBytes != 0)
                {
                    if (fallbackBuffer == null)
                    {
                        if (decoder == null)
                            fallbackBuffer = DecoderFallback.CreateFallbackBuffer();
                        else
                            fallbackBuffer = decoder.FallbackBuffer;
                        fallbackHelper = new DecoderFallbackBufferHelper(fallbackBuffer);
                        // SAFETY: To be audited
                        unsafe
                        {
                            fallbackHelper.InternalInitialize(byteEnd - byteCount, charEnd);
                        }
                    }

                    // Do fallback
                    byte[] byteBuffer = iBytes < 0x100 ?
                        new byte[] { unchecked((byte)iBytes) } :
                        new byte[] { unchecked((byte)(iBytes >> 8)), unchecked((byte)iBytes) };
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!fallbackHelper.InternalFallback(byteBuffer, bytes, ref chars))
                        {
                            // May or may not throw, but we didn't get these byte(s)
                            Debug.Assert(bytes >= byteStart + byteBuffer.Length,
                                "[DBCSCodePageEncoding.GetChars]Expected bytes to have advanced for fallback");
                            bytes -= byteBuffer.Length;                           // didn't use these byte(s)
                            fallbackHelper.InternalReset();                     // Didn't fall this back
                            ThrowCharsOverflow(decoder, bytes == byteStart);    // throw?
                            break;                                              // don't throw, but stop loop
                        }
                    }
                }
                else
                {
                    // Do we have buffer room?
                    if (chars >= charEnd)
                    {
                        // May or may not throw, but we didn't get these byte(s)
                        Debug.Assert(bytes > byteStart,
                            "[DBCSCodePageEncoding.GetChars]Expected bytes to have advanced for lead byte");
                        bytes--;                                            // unused byte
                        if (iBytes >= 0x100)
                        {
                            Debug.Assert(bytes > byteStart,
                                "[DBCSCodePageEncoding.GetChars]Expected bytes to have advanced for trail byte");
                            bytes--;                                        // 2nd unused byte
                        }
                        ThrowCharsOverflow(decoder, bytes == byteStart);    // throw?
                        break;                                              // don't throw, but stop loop
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        *(chars++) = c;
                    }
                }
            }

            // We already stuck it in encoder if necessary, but we have to clear cases where nothing new got into decoder
            if (decoder != null)
            {
                // Clear it in case of MustFlush
                if (!bUsedDecoder)
                {
                    decoder.bLeftOver = 0;
                }

                // Remember our count
                decoder.m_bytesUsed = (int)(bytes - byteStart);
            }

            // Shouldn't have anything in fallback buffer for GetChars
            Debug.Assert(decoder == null || !decoder.m_throwOnOverflow ||
                !decoder.InternalHasFallbackBuffer || decoder.FallbackBuffer.Remaining == 0,
                "[DBCSCodePageEncoding.GetChars]Expected empty fallback buffer at end");

            // Return length of our output
            return (int)(chars - charStart);
        }

        public override int GetMaxByteCount(int charCount)
        {
            if (charCount < 0)
                throw new ArgumentOutOfRangeException(nameof(charCount), SR.ArgumentOutOfRange_NeedNonNegNum);

            // Characters would be # of characters + 1 in case high surrogate is ? * max fallback
            long byteCount = (long)charCount + 1;

            if (EncoderFallback.MaxCharCount > 1)
                byteCount *= EncoderFallback.MaxCharCount;

            // 2 to 1 is worst case.  Already considered surrogate fallback
            byteCount *= 2;

            if (byteCount > 0x7fffffff)
                throw new ArgumentOutOfRangeException(nameof(charCount), SR.ArgumentOutOfRange_GetByteCountOverflow);

            return (int)byteCount;
        }

        public override int GetMaxCharCount(int byteCount)
        {
            if (byteCount < 0)
                throw new ArgumentOutOfRangeException(nameof(byteCount), SR.ArgumentOutOfRange_NeedNonNegNum);

            // DBCS is pretty much the same, but could have hanging high byte making extra ? and fallback for unknown
            long charCount = ((long)byteCount + 1);

            // 1 to 1 for most characters.  Only surrogates with fallbacks have less, unknown fallbacks could be longer.
            if (DecoderFallback.MaxCharCount > 1)
                charCount *= DecoderFallback.MaxCharCount;

            if (charCount > 0x7fffffff)
                throw new ArgumentOutOfRangeException(nameof(byteCount), SR.ArgumentOutOfRange_GetCharCountOverflow);

            return (int)charCount;
        }

        public override Decoder GetDecoder()
        {
            return new DBCSDecoder(this);
        }

        internal sealed class DBCSDecoder : DecoderNLS
        {
            // Need a place for the last left over byte
            internal byte bLeftOver;

            public DBCSDecoder(DBCSCodePageEncoding encoding) : base(encoding)
            {
                // Base calls reset
            }

            public override void Reset()
            {
                bLeftOver = 0;
                m_fallbackBuffer?.Reset();
            }

            // Anything left in our decoder?
            internal override bool HasState
            {
                get
                {
                    return (bLeftOver != 0);
                }
            }
        }
    }
}
