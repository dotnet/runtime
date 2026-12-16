// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace SuperPmi.Driver;

/// <summary>Python semantics that output files, reports and log messages depend on.</summary>
internal static partial class Py
{
    /// <summary><c>str.splitlines()</c>.</summary>
    public static List<string> SplitLines(string text)
    {
        List<string> lines = [];
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '\n' or '\r' or '\v' or '\f' or '\x1c' or '\x1d' or '\x1e' or '\x85' or '\u2028' or '\u2029')
            {
                lines.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    /// <summary><c>repr()</c>/<c>str()</c> of a float: the shortest round-tripping digits, scientific outside [1e-4, 1e16).</summary>
    public static string FloatRepr(double value)
    {
        if (double.IsNaN(value))
        {
            return "nan";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        if (value == 0)
        {
            return double.IsNegative(value) ? "-0.0" : "0.0";
        }

        (string digits, int exponent) = SplitDigits(Math.Abs(value).ToString("R", CultureInfo.InvariantCulture));
        string sign = value < 0 ? "-" : "";
        if (exponent < -4 || exponent >= 16)
        {
            string mantissa = digits.Length == 1 ? digits : digits[0] + "." + digits[1..];
            return $"{sign}{mantissa}e{(exponent < 0 ? "-" : "+")}{Math.Abs(exponent):00}";
        }

        if (exponent < 0)
        {
            return sign + "0." + new string('0', -exponent - 1) + digits;
        }

        if (digits.Length <= exponent + 1)
        {
            return sign + digits + new string('0', exponent + 1 - digits.Length) + ".0";
        }

        return sign + digits[..(exponent + 1)] + "." + digits[(exponent + 1)..];
    }

    /// <summary>Splits a formatted positive number into its significant digits and decimal exponent.</summary>
    private static (string Digits, int Exponent) SplitDigits(string formatted)
    {
        int exponent = 0;
        int e = formatted.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(formatted[(e + 1)..], CultureInfo.InvariantCulture);
            formatted = formatted[..e];
        }

        int dot = formatted.IndexOf('.');
        string integerPart = dot >= 0 ? formatted[..dot] : formatted;
        string fractionPart = dot >= 0 ? formatted[(dot + 1)..] : "";
        string allDigits = integerPart + fractionPart;
        int leadingZeros = 0;
        while (leadingZeros < allDigits.Length && allDigits[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        string digits = allDigits[leadingZeros..].TrimEnd('0');
        exponent += integerPart.Length - 1 - leadingZeros;
        return (digits, exponent);
    }
}
