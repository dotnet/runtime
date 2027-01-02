// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
#if NET
using System.Runtime.Intrinsics;
#endif
using System.Text.Encodings.Web;

namespace System.Text.Json
{
    internal static partial class JsonWriterHelper
    {
        // Only allow ASCII characters between ' ' (0x20) and '~' (0x7E), inclusively,
        // but exclude characters that need to be escaped as hex: '"', '\'', '&', '+', '<', '>', '`'
        // and exclude characters that need to be escaped by adding a backslash: '\n', '\r', '\t', '\\', '\b', '\f'
        //
        // non-zero = allowed, 0 = disallowed
        // This exactly matches the set used by JavaScriptEncoder.Default.
        // SearchValues instances below also represent the same ASCII set, validated to match in the debug static ctor below.
        public const int LastAsciiCharacter = 0x7F;
        private static ReadOnlySpan<byte> AllowList => // byte.MaxValue + 1
        [
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // U+0000..U+000F
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // U+0010..U+001F
            1, 1, 0, 1, 1, 1, 0, 0, 1, 1, 1, 0, 1, 1, 1, 1, // U+0020..U+002F
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 1, // U+0030..U+003F
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // U+0040..U+004F
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 1, 1, // U+0050..U+005F
            0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // U+0060..U+006F
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, // U+0070..U+007F

            // Also include the ranges from U+0080 to U+00FF for performance to avoid UTF8 code from checking boundary.
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // U+00F0..U+00FF
        ];

#if DEBUG && NET
        static JsonWriterHelper()
        {
            for (int i = 0; i < 128; i++)
            {
                bool needsEscaping = AllowList[i] == 0;
                Debug.Assert(needsEscaping == JavaScriptEncoder.Default.WillEncode(i));
                Debug.Assert(needsEscaping == !s_allowedBytes.Contains((byte)i));
                Debug.Assert(needsEscaping == !s_allowedChars.Contains((char)i));
            }
        }
#endif

        private static bool NeedsEscaping(byte value) => AllowList[value] == 0;

        private static bool NeedsEscapingNoBoundsCheck(char value) => AllowList[value] == 0;

#if NET
        // The characters allowed by AllowList, used to vectorize the default (no custom encoder) escaping
        // scan directly instead of routing through System.Text.Encodings.Web.
        // Validated to match the AllowList and JavaScriptEncoder.Default in the static ctor above.
        private static readonly SearchValues<byte> s_allowedBytes = SearchValues.Create(
            " !#$%()*,-./0123456789:;=?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{|}~"u8);
        private static readonly SearchValues<char> s_allowedChars = SearchValues.Create(
            " !#$%()*,-./0123456789:;=?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[]^_abcdefghijklmnopqrstuvwxyz{|}~");
#endif

        public static int NeedsEscaping(ReadOnlySpan<byte> value, JavaScriptEncoder? encoder)
        {
#if NET
            if (encoder is null || ReferenceEquals(encoder, JavaScriptEncoder.Default))
            {
                return value.IndexOfAnyExcept(s_allowedBytes);
            }
#endif

            return (encoder ?? JavaScriptEncoder.Default).FindFirstCharacterToEncodeUtf8(value);
        }

        public static int NeedsEscaping(ReadOnlySpan<char> value, JavaScriptEncoder? encoder)
        {
#if NET
            if (encoder is null || ReferenceEquals(encoder, JavaScriptEncoder.Default))
            {
                return value.IndexOfAnyExcept(s_allowedChars);
            }
#endif

            // Some implementations of JavaScriptEncoder.FindFirstCharacterToEncode may not accept
            // null pointers and guard against that. Hence, check up-front to return -1.
            if (value.IsEmpty)
            {
                return -1;
            }

            // No public FindFirstCharacterToEncode(ReadOnlySpan<char>) API yet (see https://github.com/dotnet/runtime/issues/114423).
            // SAFETY: value is checked non-empty above, pinned by fixed for the call, and its exact length is passed.
            unsafe
            {
                fixed (char* ptr = value)
                {
                    return (encoder ?? JavaScriptEncoder.Default).FindFirstCharacterToEncode(ptr, value.Length);
                }
            }
        }

        public static int GetMaxEscapedLength(int textLength, int firstIndexToEscape)
        {
            Debug.Assert(textLength > 0);
            Debug.Assert(firstIndexToEscape >= 0 && firstIndexToEscape < textLength);
            return firstIndexToEscape + JsonConstants.MaxExpansionFactorWhileEscaping * (textLength - firstIndexToEscape);
        }

        private static void EscapeString(ReadOnlySpan<byte> value, Span<byte> destination, JavaScriptEncoder encoder, ref int consumed, ref int written, bool isFinalBlock)
        {
            Debug.Assert(encoder is not null);

            OperationStatus result = encoder.EncodeUtf8(value, destination, out int encoderBytesConsumed, out int encoderBytesWritten, isFinalBlock);

            Debug.Assert(result != OperationStatus.DestinationTooSmall);
            Debug.Assert(result != OperationStatus.NeedMoreData || !isFinalBlock);

            if (!(result == OperationStatus.Done || (result == OperationStatus.NeedMoreData && !isFinalBlock)))
            {
                ThrowHelper.ThrowArgumentException_InvalidUTF8(value.Slice(encoderBytesWritten));
            }

            Debug.Assert(encoderBytesConsumed == value.Length || (result == OperationStatus.NeedMoreData && !isFinalBlock));

            written += encoderBytesWritten;
            consumed += encoderBytesConsumed;
        }

        public static void EscapeString(ReadOnlySpan<byte> value, Span<byte> destination, int indexOfFirstByteToEscape, JavaScriptEncoder? encoder, out int written)
            => EscapeString(value, destination, indexOfFirstByteToEscape, encoder, out _, out written, isFinalBlock: true);

        public static void EscapeString(ReadOnlySpan<byte> value, Span<byte> destination, int indexOfFirstByteToEscape, JavaScriptEncoder? encoder, out int consumed, out int written, bool isFinalBlock = true)
        {
            Debug.Assert(indexOfFirstByteToEscape >= 0 && indexOfFirstByteToEscape < value.Length);

            value.Slice(0, indexOfFirstByteToEscape).CopyTo(destination);

            if (encoder is not null && !ReferenceEquals(encoder, JavaScriptEncoder.Default))
            {
                written = indexOfFirstByteToEscape;
                consumed = indexOfFirstByteToEscape;
                EscapeString(value.Slice(indexOfFirstByteToEscape), destination.Slice(indexOfFirstByteToEscape), encoder, ref consumed, ref written, isFinalBlock);
                return;
            }

            // For performance when the default encoder is used, perform escaping here for ASCII and on the
            // first occurrence of a non-ASCII character, fall back to JavaScriptEncoder.Default.
            int index = indexOfFirstByteToEscape;
            int writtenLocal = indexOfFirstByteToEscape;

            Debug.Assert(NeedsEscaping(value[index]));

#if NET
            const int InlineScanLength = 16;
#endif

            while (true)
            {
                byte val = value[index];
                if (!IsAsciiValue(val))
                {
                    break;
                }

                writtenLocal += EscapeNextBytes(val, destination, writtenLocal);
                index++;

#if NET
                // Keep short runs and sub-Vector128 tails inline to avoid SearchValues call overhead.
                int inlineEnd = value.Length - index < InlineScanLength + Vector128<byte>.Count ? value.Length : index + InlineScanLength;
#else
                int inlineEnd = value.Length;
#endif
                while (index < inlineEnd)
                {
                    byte next = value[index];
                    if (NeedsEscaping(next))
                    {
                        break;
                    }

                    destination[writtenLocal++] = next;
                    index++;
                }

                if (index == value.Length)
                {
                    consumed = index;
                    written = writtenLocal;
                    return;
                }

#if NET
                if (index == inlineEnd)
                {
                    ReadOnlySpan<byte> remaining = value.Slice(index);
                    int nextSafeLength = remaining.IndexOfAnyExcept(s_allowedBytes);
                    if (nextSafeLength < 0)
                    {
                        remaining.CopyTo(destination.Slice(writtenLocal));
                        consumed = value.Length;
                        written = writtenLocal + remaining.Length;
                        return;
                    }

                    if (nextSafeLength > 0)
                    {
                        remaining.Slice(0, nextSafeLength).CopyTo(destination.Slice(writtenLocal));
                        writtenLocal += nextSafeLength;
                        index += nextSafeLength;
                    }
                }
#endif
            }

            consumed = index;
            written = writtenLocal;
            EscapeString(value.Slice(index), destination.Slice(writtenLocal), JavaScriptEncoder.Default, ref consumed, ref written, isFinalBlock);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int EscapeNextBytes(byte value, Span<byte> destination, int totalWritten)
        {
            Debug.Assert(IsAsciiValue(value));
            Debug.Assert(NeedsEscaping(value));

            // Slice the span so the JIT can see that no bounds checks are needed below
            destination = destination.Slice(totalWritten, JsonConstants.MaxExpansionFactorWhileEscaping);

            destination[0] = (byte)'\\';
            switch (value)
            {
                case JsonConstants.Quote:
                    // Optimize for the common quote case.
                    destination[1] = (byte)'u';
                    destination[2] = (byte)'0';
                    destination[3] = (byte)'0';
                    destination[4] = (byte)'2';
                    destination[5] = (byte)'2';
                    return 6;
                case JsonConstants.LineFeed:
                    destination[1] = (byte)'n';
                    return 2;
                case JsonConstants.CarriageReturn:
                    destination[1] = (byte)'r';
                    return 2;
                case JsonConstants.Tab:
                    destination[1] = (byte)'t';
                    return 2;
                case JsonConstants.BackSlash:
                    destination[1] = (byte)'\\';
                    return 2;
                case JsonConstants.BackSpace:
                    destination[1] = (byte)'b';
                    return 2;
                case JsonConstants.FormFeed:
                    destination[1] = (byte)'f';
                    return 2;
                default:
                    destination[1] = (byte)'u';
                    destination[2] = (byte)'0';
                    destination[3] = (byte)'0';
                    HexConverter.ToBytesBuffer(value, destination, 4);
                    return 6;
            }
        }

        private static bool IsAsciiValue(byte value) => value <= LastAsciiCharacter;

        private static bool IsAsciiValue(char value) => value <= LastAsciiCharacter;

        private static void EscapeString(ReadOnlySpan<char> value, Span<char> destination, JavaScriptEncoder encoder, ref int consumed, ref int written, bool isFinalBlock)
        {
            Debug.Assert(encoder is not null);

            OperationStatus result = encoder.Encode(value, destination, out int encoderBytesConsumed, out int encoderCharsWritten, isFinalBlock);

            Debug.Assert(result != OperationStatus.DestinationTooSmall);
            Debug.Assert(result != OperationStatus.NeedMoreData || !isFinalBlock);

            if (!(result == OperationStatus.Done || (result == OperationStatus.NeedMoreData && !isFinalBlock)))
            {
                ThrowHelper.ThrowArgumentException_InvalidUTF16(value[encoderCharsWritten]);
            }

            Debug.Assert(encoderBytesConsumed == value.Length || (result == OperationStatus.NeedMoreData && !isFinalBlock));

            written += encoderCharsWritten;
            consumed += encoderBytesConsumed;
        }

        public static void EscapeString(ReadOnlySpan<char> value, Span<char> destination, int indexOfFirstByteToEscape, JavaScriptEncoder? encoder, out int written)
            => EscapeString(value, destination, indexOfFirstByteToEscape, encoder, out _, out written, isFinalBlock: true);

        public static void EscapeString(ReadOnlySpan<char> value, Span<char> destination, int indexOfFirstByteToEscape, JavaScriptEncoder? encoder, out int consumed, out int written, bool isFinalBlock = true)
        {
            Debug.Assert(indexOfFirstByteToEscape >= 0 && indexOfFirstByteToEscape < value.Length);

            value.Slice(0, indexOfFirstByteToEscape).CopyTo(destination);

            if (encoder is not null && !ReferenceEquals(encoder, JavaScriptEncoder.Default))
            {
                written = indexOfFirstByteToEscape;
                consumed = indexOfFirstByteToEscape;
                EscapeString(value.Slice(indexOfFirstByteToEscape), destination.Slice(indexOfFirstByteToEscape), encoder, ref consumed, ref written, isFinalBlock);
                return;
            }

            // For performance when the default encoder is used, perform escaping here for ASCII and on the
            // first occurrence of a non-ASCII character, fall back to JavaScriptEncoder.Default.
            int index = indexOfFirstByteToEscape;
            int writtenLocal = indexOfFirstByteToEscape;

            Debug.Assert(!IsAsciiValue(value[index]) || NeedsEscapingNoBoundsCheck(value[index]));

#if NET
            const int InlineScanLength = 16;
#endif

            while (true)
            {
                char val = value[index];
                if (!IsAsciiValue(val))
                {
                    break;
                }

                writtenLocal += EscapeNextChars(val, destination, writtenLocal);
                index++;

#if NET
                // Keep short runs and sub-Vector128 tails inline to avoid SearchValues call overhead.
                int inlineEnd = value.Length - index < InlineScanLength + Vector128<ushort>.Count ? value.Length : index + InlineScanLength;
#else
                int inlineEnd = value.Length;
#endif
                while (index < inlineEnd)
                {
                    char next = value[index];
                    if (!IsAsciiValue(next) || NeedsEscapingNoBoundsCheck(next))
                    {
                        break;
                    }

                    destination[writtenLocal++] = next;
                    index++;
                }

                if (index == value.Length)
                {
                    consumed = index;
                    written = writtenLocal;
                    return;
                }

#if NET
                if (index == inlineEnd)
                {
                    ReadOnlySpan<char> remaining = value.Slice(index);
                    int nextSafeLength = remaining.IndexOfAnyExcept(s_allowedChars);
                    if (nextSafeLength < 0)
                    {
                        remaining.CopyTo(destination.Slice(writtenLocal));
                        consumed = value.Length;
                        written = writtenLocal + remaining.Length;
                        return;
                    }

                    if (nextSafeLength > 0)
                    {
                        remaining.Slice(0, nextSafeLength).CopyTo(destination.Slice(writtenLocal));
                        writtenLocal += nextSafeLength;
                        index += nextSafeLength;
                    }
                }
#endif
            }

            consumed = index;
            written = writtenLocal;
            EscapeString(value.Slice(index), destination.Slice(writtenLocal), JavaScriptEncoder.Default, ref consumed, ref written, isFinalBlock);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int EscapeNextChars(char value, Span<char> destination, int totalWritten)
        {
            Debug.Assert(IsAsciiValue(value));
            Debug.Assert(NeedsEscapingNoBoundsCheck(value));

            // Slice the span so the JIT can see that no bounds checks are needed below
            destination = destination.Slice(totalWritten, JsonConstants.MaxExpansionFactorWhileEscaping);

            destination[0] = '\\';
            switch ((byte)value)
            {
                case JsonConstants.Quote:
                    // Optimize for the common quote case.
                    destination[1] = 'u';
                    destination[2] = '0';
                    destination[3] = '0';
                    destination[4] = '2';
                    destination[5] = '2';
                    return 6;
                case JsonConstants.LineFeed:
                    destination[1] = 'n';
                    return 2;
                case JsonConstants.CarriageReturn:
                    destination[1] = 'r';
                    return 2;
                case JsonConstants.Tab:
                    destination[1] = 't';
                    return 2;
                case JsonConstants.BackSlash:
                    destination[1] = '\\';
                    return 2;
                case JsonConstants.BackSpace:
                    destination[1] = 'b';
                    return 2;
                case JsonConstants.FormFeed:
                    destination[1] = 'f';
                    return 2;
                default:
                    destination[1] = 'u';
                    destination[2] = '0';
                    destination[3] = '0';
                    HexConverter.ToCharsBuffer((byte)value, destination, 4);
                    return 6;
            }
        }
    }
}
