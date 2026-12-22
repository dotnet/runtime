// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Unicode;

namespace System
{
    /// <summary>
    /// Represents a boolean (<see langword="true"/> or <see langword="false"/>) value.
    /// </summary>
    [Serializable]
    [TypeForwardedFrom("mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")]
    public readonly struct Boolean
        : IComparable,
          IConvertible,
          IComparable<bool>,
          IEquatable<bool>,
          IFormattable,
          ISpanFormattable,
          IUtf8SpanFormattable,
          ISpanParsable<bool>,
          IUtf8SpanParsable<bool>
    {
        //
        // Member Variables
        //
        private readonly bool m_value; // Do not rename (binary serialization)

        // The true value.
        //
        internal const int True = 1;

        // The false value.
        //
        internal const int False = 0;

        //
        // Internal Constants are real consts for performance.
        //

        // The internal string representation of true.
        //
        internal const string TrueLiteral = "True";

        // The internal string representation of false.
        //
        internal const string FalseLiteral = "False";

        //
        // Public Constants
        //

        // The public string representation of true.
        //
        public static readonly string TrueString = TrueLiteral;

        // The public string representation of false.
        //
        public static readonly string FalseString = FalseLiteral;

        //
        // Overridden Instance Methods
        //
        /*=================================GetHashCode==================================
        **Args:  None
        **Returns: 1 or 0 depending on whether this instance represents true or false.
        **Exceptions: None
        **Overridden From: Value
        ==============================================================================*/
        // Provides a hash code for this instance.
        public override int GetHashCode()
        {
            return (m_value) ? True : False;
        }

        /*===================================ToString===================================
        **Args: None
        **Returns:  "True" or "False" depending on the state of the boolean.
        **Exceptions: None.
        ==============================================================================*/
        // Converts the boolean value of this instance to a String.
        public override string ToString()
        {
            if (!m_value)
            {
                return FalseLiteral;
            }
            return TrueLiteral;
        }

        public string ToString(IFormatProvider? provider)
        {
            return ToString();
        }

        public string ToString([StringSyntax(StringSyntaxAttribute.NumericFormat)] string? format)
        {
            ReadOnlySpan<char> fmt = format.AsSpan();
            if (TryGetStandardLiteral(m_value, fmt, out string? literal))
            {
                return literal;
            }

            ReadOnlySpan<char> section = GetCustomSection(m_value, fmt);
            if (!section.ContainsAny('\\', '\'', '"'))
            {
                return section.ToString();
            }

            var sb = new ValueStringBuilder(stackalloc char[64]);
            for (int i = 0; i < section.Length; i++)
            {
                char c = section[i];
                if (c == '\\')
                {
                    if (++i < section.Length)
                    {
                        sb.Append(section[i]);
                    }
                }
                else if (c is '\'' or '"')
                {
                    char quote = c;
                    while (++i < section.Length && section[i] != quote)
                    {
                        sb.Append(section[i]);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        string IFormattable.ToString(string? format, IFormatProvider? provider) => ToString(format);

        public bool TryFormat(Span<char> destination, out int charsWritten)
        {
            if (m_value)
            {
                if (TrueLiteral.TryCopyTo(destination))
                {
                    charsWritten = TrueLiteral.Length;
                    return true;
                }
            }
            else
            {
                if (FalseLiteral.TryCopyTo(destination))
                {
                    charsWritten = FalseLiteral.Length;
                    return true;
                }
            }

            charsWritten = 0;
            return false;
        }

        public bool TryFormat(
            Span<char> destination,
            out int charsWritten,
            [StringSyntax(StringSyntaxAttribute.NumericFormat)] ReadOnlySpan<char> format)
        {
            if (TryGetStandardLiteral(m_value, format, out string? literal))
            {
                if (literal.TryCopyTo(destination))
                {
                    charsWritten = literal.Length;
                    return true;
                }

                charsWritten = 0;
                return false;
            }

            ReadOnlySpan<char> section = GetCustomSection(m_value, format);
            int pos = 0;
            for (int i = 0; i < section.Length; i++)
            {
                char c = section[i];
                if (c == '\\')
                {
                    if (++i < section.Length)
                    {
                        if ((uint)pos >= (uint)destination.Length)
                        {
                            charsWritten = 0;
                            return false;
                        }

                        destination[pos++] = section[i];
                    }
                }
                else if (c is '\'' or '"')
                {
                    char quote = c;
                    while (++i < section.Length && section[i] != quote)
                    {
                        if ((uint)pos >= (uint)destination.Length)
                        {
                            charsWritten = 0;
                            return false;
                        }

                        destination[pos++] = section[i];
                    }
                }
                else
                {
                    if ((uint)pos >= (uint)destination.Length)
                    {
                        charsWritten = 0;
                        return false;
                    }

                    destination[pos++] = c;
                }
            }

            charsWritten = pos;
            return true;
        }

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => TryFormat(destination, out charsWritten, format);

        public bool TryFormat(
            Span<byte> utf8Destination,
            out int bytesWritten,
            [StringSyntax(StringSyntaxAttribute.NumericFormat)] ReadOnlySpan<char> format)
        {
            if (TryGetStandardLiteralUtf8(m_value, format, out ReadOnlySpan<byte> literal))
            {
                if (literal.TryCopyTo(utf8Destination))
                {
                    bytesWritten = literal.Length;
                    return true;
                }

                bytesWritten = 0;
                return false;
            }

            ReadOnlySpan<char> section = GetCustomSection(m_value, format);
            int pos = 0;
            for (int i = 0; i < section.Length; i++)
            {
                char c = section[i];
                if (c == '\\')
                {
                    if (++i < section.Length)
                    {
                        if (!TryWriteUtf8Char(section, ref i, utf8Destination, ref pos))
                        {
                            bytesWritten = 0;
                            return false;
                        }
                    }
                }
                else if (c is '\'' or '"')
                {
                    char quote = c;
                    while (++i < section.Length && section[i] != quote)
                    {
                        if (!TryWriteUtf8Char(section, ref i, utf8Destination, ref pos))
                        {
                            bytesWritten = 0;
                            return false;
                        }
                    }
                }
                else
                {
                    if (!TryWriteUtf8Char(section, ref i, utf8Destination, ref pos))
                    {
                        bytesWritten = 0;
                        return false;
                    }
                }
            }

            bytesWritten = pos;
            return true;

            static bool TryWriteUtf8Char(ReadOnlySpan<char> source, ref int index, Span<byte> destination, ref int pos)
            {
                char ch = source[index];
                if (char.IsAscii(ch))
                {
                    if ((uint)pos >= (uint)destination.Length)
                    {
                        return false;
                    }

                    destination[pos++] = (byte)ch;
                    return true;
                }

                int charCount = 1;
                if (char.IsHighSurrogate(ch) && index + 1 < source.Length && char.IsLowSurrogate(source[index + 1]))
                {
                    charCount = 2;
                }

                if (Utf8.FromUtf16(source.Slice(index, charCount), destination.Slice(pos), out _, out int bytesWrittenNow, replaceInvalidSequences: false) != System.Buffers.OperationStatus.Done)
                {
                    return false;
                }

                pos += bytesWrittenNow;
                index += charCount - 1;
                return true;
            }
        }

        bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => TryFormat(utf8Destination, out bytesWritten, format);

        private static bool TryGetStandardLiteral(bool value, ReadOnlySpan<char> format, [NotNullWhen(true)] out string? literal)
        {
            if (format.IsEmpty)
            {
                literal = value ? TrueLiteral : FalseLiteral;
                return true;
            }

            if (format.Length == 1)
            {
                char c = format[0];
                if (c is 'G' or 'g')
                {
                    literal = value ? TrueLiteral : FalseLiteral;
                    return true;
                }

                if (c is 'L' or 'l')
                {
                    literal = value ? "true" : "false";
                    return true;
                }

                if (char.IsAsciiLetter(c))
                {
                    throw new FormatException(SR.Format_InvalidString);
                }
            }

            literal = null;
            return false;
        }

        private static bool TryGetStandardLiteralUtf8(bool value, ReadOnlySpan<char> format, out ReadOnlySpan<byte> literal)
        {
            if (format.IsEmpty)
            {
                literal = value ? "True"u8 : "False"u8;
                return true;
            }

            if (format.Length == 1)
            {
                char c = format[0];
                if (c is 'G' or 'g')
                {
                    literal = value ? "True"u8 : "False"u8;
                    return true;
                }

                if (c is 'L' or 'l')
                {
                    literal = value ? "true"u8 : "false"u8;
                    return true;
                }

                if (char.IsAsciiLetter(c))
                {
                    throw new FormatException(SR.Format_InvalidString);
                }
            }

            literal = default;
            return false;
        }

        private static ReadOnlySpan<char> GetCustomSection(bool value, ReadOnlySpan<char> format)
        {
            int section0End = -1;
            int section1Start = -1;
            int section1End = format.Length;

            for (int i = 0; i < format.Length; i++)
            {
                char c = format[i];
                if (c == '\\')
                {
                    i++;
                }
                else if (c is '\'' or '"')
                {
                    char quote = c;
                    while (++i < format.Length && format[i] != quote)
                    {
                    }
                }
                else if (c == ';')
                {
                    if (section0End < 0)
                    {
                        section0End = i;
                        section1Start = i + 1;
                    }
                    else
                    {
                        section1End = i;
                        break;
                    }
                }
            }

            if (section0End < 0)
            {
                return format;
            }

            return value
                ? format.Slice(0, section0End)
                : format.Slice(section1Start, section1End - section1Start);
        }

        // Determines whether two Boolean objects are equal.
        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            // If it's not a boolean, we're definitely not equal
            if (!(obj is bool))
            {
                return false;
            }

            return m_value == ((bool)obj).m_value;
        }

        [NonVersionable]
        public bool Equals(bool obj)
        {
            return m_value == obj;
        }

        // Compares this object to another object, returning an integer that
        // indicates the relationship. For booleans, false sorts before true.
        // null is considered to be less than any instance.
        // If object is not of type boolean, this method throws an ArgumentException.
        //
        // Returns a value less than zero if this  object
        //
        public int CompareTo(object? obj)
        {
            if (obj == null)
            {
                return 1;
            }
            if (!(obj is bool))
            {
                throw new ArgumentException(SR.Arg_MustBeBoolean);
            }

            if (m_value == ((bool)obj).m_value)
            {
                return 0;
            }
            else if (!m_value)
            {
                return -1;
            }
            return 1;
        }

        public int CompareTo(bool value)
        {
            if (m_value == value)
            {
                return 0;
            }
            else if (!m_value)
            {
                return -1;
            }
            return 1;
        }

        //
        // Static Methods
        //

        // Custom string compares for early application use by config switches, etc
        //
        internal static bool IsTrueStringIgnoreCase(ReadOnlySpan<char> value)
        {
            // JIT inlines and unrolls this, see https://github.com/dotnet/runtime/pull/77398
            return value.Equals(TrueLiteral, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsFalseStringIgnoreCase(ReadOnlySpan<char> value)
        {
            return value.Equals(FalseLiteral, StringComparison.OrdinalIgnoreCase);
        }

        // Determines whether a String represents true or false.
        //
        public static bool Parse(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            return Parse(value.AsSpan());
        }

        public static bool Parse(ReadOnlySpan<char> value)
        {
            if (!TryParse(value, out bool result))
            {
                ThrowHelper.ThrowFormatException_BadBoolean(value);
            }
            return result;
        }

        // Determines whether a String represents true or false.
        //
        public static bool TryParse([NotNullWhen(true)] string? value, out bool result) =>
            TryParse(value.AsSpan(), out result);

        public static bool TryParse(ReadOnlySpan<char> value, out bool result)
        {
            // Boolean.{Try}Parse allows for optional whitespace/null values before and
            // after the case-insensitive "true"/"false", but we don't expect those to
            // be the common case. We check for "true"/"false" case-insensitive in the
            // fast, inlined call path, and then only if neither match do we fall back
            // to trimming and making a second post-trimming attempt at matching those
            // same strings.

            if (IsTrueStringIgnoreCase(value))
            {
                result = true;
                return true;
            }

            if (IsFalseStringIgnoreCase(value))
            {
                result = false;
                return true;
            }

            return TryParseUncommon(value, out result);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static bool TryParseUncommon(ReadOnlySpan<char> value, out bool result)
            {
                // With "true" being 4 characters, even if we trim something from <= 4 chars,
                // it can't possibly match "true" or "false".
                int originalLength = value.Length;
                if (originalLength >= 5)
                {
                    value = TrimWhiteSpaceAndNull(value);
                    if (value.Length != originalLength)
                    {
                        // Something was trimmed.  Try matching again.
                        if (IsTrueStringIgnoreCase(value))
                        {
                            result = true;
                            return true;
                        }

                        result = false;
                        return IsFalseStringIgnoreCase(value);
                    }
                }

                result = false;
                return false;
            }
        }

        private static ReadOnlySpan<char> TrimWhiteSpaceAndNull(ReadOnlySpan<char> value)
        {
            int start = 0;
            while (start < value.Length)
            {
                if (!char.IsWhiteSpace(value[start]) && value[start] != '\0')
                {
                    break;
                }
                start++;
            }

            int end = value.Length - 1;
            while (end >= start)
            {
                if (!char.IsWhiteSpace(value[end]) && value[end] != '\0')
                {
                    break;
                }
                end--;
            }

            return value.Slice(start, end - start + 1);
        }

        //
        // IConvertible implementation
        //

        public TypeCode GetTypeCode()
        {
            return TypeCode.Boolean;
        }

        bool IConvertible.ToBoolean(IFormatProvider? provider)
        {
            return m_value;
        }

        char IConvertible.ToChar(IFormatProvider? provider)
        {
            throw new InvalidCastException(SR.Format(SR.InvalidCast_FromTo, "Boolean", "Char"));
        }

        sbyte IConvertible.ToSByte(IFormatProvider? provider)
        {
            return Convert.ToSByte(m_value);
        }

        byte IConvertible.ToByte(IFormatProvider? provider)
        {
            return Convert.ToByte(m_value);
        }

        short IConvertible.ToInt16(IFormatProvider? provider)
        {
            return Convert.ToInt16(m_value);
        }

        ushort IConvertible.ToUInt16(IFormatProvider? provider)
        {
            return Convert.ToUInt16(m_value);
        }

        int IConvertible.ToInt32(IFormatProvider? provider)
        {
            return Convert.ToInt32(m_value);
        }

        uint IConvertible.ToUInt32(IFormatProvider? provider)
        {
            return Convert.ToUInt32(m_value);
        }

        long IConvertible.ToInt64(IFormatProvider? provider)
        {
            return Convert.ToInt64(m_value);
        }

        ulong IConvertible.ToUInt64(IFormatProvider? provider)
        {
            return Convert.ToUInt64(m_value);
        }

        float IConvertible.ToSingle(IFormatProvider? provider)
        {
            return Convert.ToSingle(m_value);
        }

        double IConvertible.ToDouble(IFormatProvider? provider)
        {
            return Convert.ToDouble(m_value);
        }

        decimal IConvertible.ToDecimal(IFormatProvider? provider)
        {
            return Convert.ToDecimal(m_value);
        }

        DateTime IConvertible.ToDateTime(IFormatProvider? provider)
        {
            throw new InvalidCastException(SR.Format(SR.InvalidCast_FromTo, "Boolean", "DateTime"));
        }

        object IConvertible.ToType(Type type, IFormatProvider? provider)
        {
            return Convert.DefaultToType((IConvertible)this, type, provider);
        }

        //
        // IParsable
        //

        static bool IParsable<bool>.Parse(string s, IFormatProvider? provider) => Parse(s);

        static bool IParsable<bool>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out bool result) => TryParse(s, out result);

        //
        // ISpanParsable
        //

        static bool ISpanParsable<bool>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

        static bool ISpanParsable<bool>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out bool result) => TryParse(s, out result);

        //
        // IUtf8SpanParsable
        //

        public static bool Parse(ReadOnlySpan<byte> utf8Text)
        {
            if (!TryParse(utf8Text, out bool result))
            {
                throw new FormatException(SR.Format(SR.Format_BadBoolean, Encoding.UTF8.GetString(utf8Text)));
            }

            return result;
        }

        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out bool result)
        {
            if (Ascii.EqualsIgnoreCase(utf8Text, "true"u8))
            {
                result = true;
                return true;
            }

            if (Ascii.EqualsIgnoreCase(utf8Text, "false"u8))
            {
                result = false;
                return true;
            }

            return TryParseUncommonUtf8(utf8Text, out result);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static bool TryParseUncommonUtf8(ReadOnlySpan<byte> utf8Text, out bool result)
            {
                if (utf8Text.Length >= 5)
                {
                    ReadOnlySpan<byte> trimmed = TrimWhiteSpaceAndNullUtf8(utf8Text);
                    if (trimmed.Length != utf8Text.Length)
                    {
                        if (Ascii.EqualsIgnoreCase(trimmed, "true"u8))
                        {
                            result = true;
                            return true;
                        }

                        if (Ascii.EqualsIgnoreCase(trimmed, "false"u8))
                        {
                            result = false;
                            return true;
                        }
                    }
                }

                result = false;
                return false;
            }
        }

        private static ReadOnlySpan<byte> TrimWhiteSpaceAndNullUtf8(ReadOnlySpan<byte> value)
        {
            int start = 0;
            while (start < value.Length)
            {
                byte b = value[start];
                if (b == 0 || (b <= 0x7F && char.IsWhiteSpace((char)b)))
                {
                    start++;
                }
                else if (b > 0x7F && Rune.DecodeFromUtf8(value.Slice(start), out Rune r, out int bytesConsumed) == System.Buffers.OperationStatus.Done && Rune.IsWhiteSpace(r))
                {
                    start += bytesConsumed;
                }
                else
                {
                    break;
                }
            }

            int end = value.Length;
            while (end > start)
            {
                byte b = value[end - 1];
                if (b == 0 || (b <= 0x7F && char.IsWhiteSpace((char)b)))
                {
                    end--;
                }
                else if (b > 0x7F && Rune.DecodeLastFromUtf8(value.Slice(start, end - start), out Rune r, out int bytesConsumed) == System.Buffers.OperationStatus.Done && Rune.IsWhiteSpace(r))
                {
                    end -= bytesConsumed;
                }
                else
                {
                    break;
                }
            }

            return value.Slice(start, end - start);
        }

        static bool IUtf8SpanParsable<bool>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

        static bool IUtf8SpanParsable<bool>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out bool result) => TryParse(utf8Text, out result);
    }
}
