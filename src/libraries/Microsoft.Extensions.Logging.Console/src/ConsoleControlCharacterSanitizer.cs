// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
#if NET
using System.Buffers;
using System.Diagnostics;
#endif

namespace Microsoft.Extensions.Logging.Console
{
    internal static class ConsoleControlCharacterSanitizer
    {
#if NET
        // Populated from ShouldSanitize over its candidate ranges; full-BMP parity is verified by unit tests.
        private static readonly SearchValues<char> s_charsToSanitize = CreateSearchValues();
#endif

        public static void WriteSanitized(TextWriter writer, string? value, string newLineReplacement)
        {
            if (value is null || value.Length == 0)
            {
                return;
            }

            ReadOnlySpan<char> remaining = value.AsSpan();
            int firstSanitizedCharacterIndex = IndexOfFirstCharToSanitize(remaining);
            if (firstSanitizedCharacterIndex < 0)
            {
                writer.Write(value);
                return;
            }

            WriteSanitizedSlow(writer, remaining, firstSanitizedCharacterIndex, newLineReplacement);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteSanitizedSlow(TextWriter writer, ReadOnlySpan<char> remaining, int firstSanitizedCharacterIndex, string newLineReplacement)
        {
            const int MaxStackallocChars = 256;
            var sanitized = remaining.Length <= MaxStackallocChars
                ? new ValueStringBuilder(stackalloc char[MaxStackallocChars])
                : new ValueStringBuilder(remaining.Length);
            try
            {
                sanitized.Append(remaining.Slice(0, firstSanitizedCharacterIndex));
                remaining = remaining.Slice(firstSanitizedCharacterIndex);

                while (true)
                {
                    // remaining[0] is always a character that must be escaped or replaced.
                    char c = remaining[0];
                    if (c == '\r')
                    {
                        sanitized.Append(newLineReplacement);
                        remaining = remaining.Length > 1 && remaining[1] == '\n'
                            ? remaining.Slice(2)
                            : remaining.Slice(1);
                    }
                    else if (c == '\n')
                    {
                        sanitized.Append(newLineReplacement);
                        remaining = remaining.Slice(1);
                    }
                    else
                    {
                        AppendEscaped(ref sanitized, c);
                        remaining = remaining.Slice(1);
                    }

                    int next = IndexOfFirstCharToSanitize(remaining);
                    if (next < 0)
                    {
                        sanitized.Append(remaining);
                        break;
                    }

                    sanitized.Append(remaining.Slice(0, next));
                    remaining = remaining.Slice(next);
                }

                writer.Write(sanitized.AsSpan());
            }
            finally
            {
                sanitized.Dispose();
            }
        }

        private static void AppendEscaped(ref ValueStringBuilder builder, char c)
        {
            Span<char> escaped = builder.AppendSpan(6);
            escaped[0] = '\\';
            escaped[1] = 'u';
            escaped[2] = ToHexChar(c >> 12);
            escaped[3] = ToHexChar(c >> 8);
            escaped[4] = ToHexChar(c >> 4);
            escaped[5] = ToHexChar(c);
        }

        private static char ToHexChar(int nibble)
        {
            nibble &= 0xF;
            return (char)(nibble < 10 ? '0' + nibble : 'A' + nibble - 10);
        }

        private static int IndexOfFirstCharToSanitize(ReadOnlySpan<char> value)
        {
#if NET
            return value.IndexOfAny(s_charsToSanitize);
#else
            for (int i = 0; i < value.Length; i++)
            {
                if (ShouldSanitize(value[i]))
                {
                    return i;
                }
            }

            return -1;
#endif
        }

#if NET
        private static SearchValues<char> CreateSearchValues()
        {
            // 31 C0 controls (U+0000-U+001F excluding \t) + DEL (U+007F) + 32 C1 controls (U+0080-U+009F)
            // + 2 Unicode line/paragraph separators (U+2028-U+2029).
            const int SanitizedCharCount = 66;
            Span<char> chars = stackalloc char[SanitizedCharCount];
            int count = 0;
            for (int c = 0; c <= 0x9F; c++)
            {
                if (ShouldSanitize((char)c))
                {
                    chars[count++] = (char)c;
                }
            }

            for (int c = 0x2028; c <= 0x2029; c++)
            {
                if (ShouldSanitize((char)c))
                {
                    chars[count++] = (char)c;
                }
            }

            Debug.Assert(count == chars.Length);
            return SearchValues.Create(chars);
        }
#endif

        private static bool ShouldSanitize(char c)
        {
            // Replace standard line breaks (\r, \n, \r\n) with the caller's replacement, and escape as \uXXXX:
            // C0 controls (U+0000-U+001F, including \v and \f, except \t and \r/\n), DEL (U+007F),
            // C1 controls (U+0080-U+009F, including NEL U+0085), and Unicode line/paragraph separators (U+2028, U+2029).
            // Tab (\t) is preserved for horizontal formatting.
            if (c < '\u007F')
            {
                return c <= '\u001F' && c != '\t';
            }

            return c <= '\u009F' || c is '\u2028' or '\u2029';
        }
    }
}
