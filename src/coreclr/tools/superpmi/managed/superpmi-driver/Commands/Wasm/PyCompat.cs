// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using PyDict = System.Collections.Generic.OrderedDictionary<string, object?>;

namespace SuperPmi.Driver;

/// <summary>
/// The Python semantics that the wasm tools' files and reports depend on: text-mode file I/O,
/// <c>json.dumps(indent=2)</c>, path suffixes and orderings.
/// </summary>
internal static partial class Py
{
    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary><c>Path.read_text(encoding="utf-8")</c>: universal newlines, a BOM is kept as U+FEFF.</summary>
    public static string ReadText(string path) => UniversalNewlines(s_utf8.GetString(File.ReadAllBytes(path)));

    /// <summary><c>Path.write_text(text, encoding="utf-8")</c>: "\n" becomes the platform line separator.</summary>
    public static void WriteText(string path, string text) => File.WriteAllText(path, TextModeNewlines(text), s_utf8);

    public static string TextModeNewlines(string text) => Environment.NewLine == "\n" ? text : text.Replace("\n", Environment.NewLine);

    public static string UniversalNewlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    public static void WriteJson(string path, object? value) => WriteText(path, JsonDumps(value) + "\n");

    /// <summary><c>str.isdecimal()</c>.</summary>
    public static bool IsDecimal(string text) => text.Length != 0 && text.All(char.IsDigit);

    /// <summary><c>int(text)</c> for a string of decimal digits (any script).</summary>
    public static long ParseDecimal(string text)
    {
        long value = 0;
        foreach (char c in text)
        {
            value = checked(value * 10 + (long)char.GetNumericValue(c));
        }

        return value;
    }

    /// <summary><c>int(text, 16)</c> for a string of hex digits.</summary>
    public static BigInteger ParseHex(string text) => BigInteger.Parse("0" + text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    /// <summary><c>f"{value:#x}"</c>; with <paramref name="sign"/>, <c>f"{value:+#x}"</c>.</summary>
    public static string FormatHex(BigInteger value, bool sign = false)
    {
        string digits = BigInteger.Abs(value).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        string prefix = value.Sign < 0 ? "-" : sign ? "+" : "";
        return prefix + "0x" + (digits.Length == 0 ? "0" : digits);
    }

    /// <summary><c>f"{value:+}"</c>.</summary>
    public static string FormatSigned(long value) => value >= 0 ? "+" + value.ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>PurePath.suffix</c> of a file name.</summary>
    public static string Suffix(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[dot..] : "";
    }

    /// <summary><c>PurePath.stem</c> of a file name.</summary>
    public static string Stem(string name) => name[..(name.Length - Suffix(name).Length)];

    /// <summary><c>PurePath.with_suffix(suffix)</c>.</summary>
    public static string WithSuffix(string path, string suffix)
    {
        string name = Path.GetFileName(path);
        return Path.Combine(Path.GetDirectoryName(path) ?? "", Stem(name) + suffix);
    }

    /// <summary><c>PurePath(name).name == name</c>: a plain file name, not a path.</summary>
    public static bool IsPlainName(string name) => name != "." && Path.GetFileName(name) == name;

    /// <summary><c>ntpath.basename(path)</c>.</summary>
    public static string NtBasename(string path)
    {
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
        {
            path = path[2..];
        }

        return path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
    }

    /// <summary>The order of <c>sorted()</c> on <c>Path</c> objects: case-folded components on Windows, components elsewhere.</summary>
    public static int ComparePaths(string a, string b)
    {
        static string[] Parts(string path) => (OperatingSystem.IsWindows() ? path.Replace('/', '\\').ToLowerInvariant() : path).Split(Path.DirectorySeparatorChar);
        string[] x = Parts(a), y = Parts(b);
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            int result = CompareStrings(x[i], y[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return x.Length.CompareTo(y.Length);
    }

    /// <summary>Python's string order: by code point, not by UTF-16 code unit.</summary>
    public static int CompareStrings(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return string.CompareOrdinal(a, b);
        }

        static int Fix(char c) => c >= 0xE000 ? c - 0x800 : c >= 0xD800 ? c + 0x2000 : c;
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (a[i] != b[i])
            {
                return Fix(a[i]) - Fix(b[i]);
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    public static readonly Comparer<string> StringOrder = Comparer<string>.Create(CompareStrings);

    /// <summary><c>repr(data)</c> for <c>bytes</c>.</summary>
    public static string BytesRepr(ReadOnlySpan<byte> data)
    {
        char quote = data.Contains((byte)'\'') && !data.Contains((byte)'"') ? '"' : '\'';
        StringBuilder text = new("b");
        text.Append(quote);
        foreach (byte b in data)
        {
            text.Append(b switch
            {
                (byte)'\\' => @"\\",
                (byte)'\t' => @"\t",
                (byte)'\n' => @"\n",
                (byte)'\r' => @"\r",
                _ when b == quote => "\\" + quote,
                < 0x20 or >= 0x7f => $"\\x{b:x2}",
                _ => ((char)b).ToString(),
            });
        }

        return text.Append(quote).ToString();
    }

    /// <summary><c>repr(text)</c> for an ASCII <c>str</c>, as <c>str(KeyError(text))</c> shows it.</summary>
    public static string StrRepr(string text) =>
        text.Contains('\'') && !text.Contains('"') ? $"\"{text}\"" : $"'{text.Replace("'", "\\'")}'";

    /// <summary><c>value[key]</c> on a JSON object, raising what Python's <c>KeyError</c> would show.</summary>
    public static object? Get(object? value, string key) =>
        value is PyDict dict && dict.TryGetValue(key, out object? item) ? item
        : value is PyDict ? throw new KeyNotFoundException(StrRepr(key))
        : throw new InvalidDataException($"Expected a JSON object with {StrRepr(key)}, found {JsonDumps(value)}");

    /// <summary><c>key in value</c> for a JSON object.</summary>
    public static bool Contains(object? value, string key) =>
        value is PyDict dict ? dict.ContainsKey(key) : throw new InvalidDataException($"Expected a JSON object, found {JsonDumps(value)}");

    /// <summary>Python truthiness of a JSON value.</summary>
    public static bool Truthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        long l => l != 0,
        BigInteger i => !i.IsZero,
        double d => d != 0,
        string s => s.Length != 0,
        ICollection c => c.Count != 0,
        _ => true,
    };

    /// <summary>Python <c>==</c> on JSON values (numbers compare by value, <c>True == 1</c>).</summary>
    public static bool JsonEquals(object? a, object? b)
    {
        static object? Number(object? value) => value switch
        {
            bool v => (BigInteger)(v ? 1 : 0),
            int v => (BigInteger)v,
            long v => (BigInteger)v,
            _ => value,
        };

        a = Number(a);
        b = Number(b);
        switch (a, b)
        {
            case (null, null):
                return true;
            case (BigInteger x, BigInteger y):
                return x == y;
            case (BigInteger x, double y):
                return (double)x == y;
            case (double x, BigInteger y):
                return x == (double)y;
            case (double x, double y):
                return x == y;
            case (string x, string y):
                return x == y;
            case (PyDict x, PyDict y):
                return x.Count == y.Count && x.All(pair => y.TryGetValue(pair.Key, out object? value) && JsonEquals(pair.Value, value));
            case (IList x and not PyDict, IList y and not PyDict):
                return x.Count == y.Count && Enumerable.Range(0, x.Count).All(i => JsonEquals(x[i], y[i]));
            default:
                return false;
        }
    }

    /// <summary><c>json.loads(text)</c>: objects become <see cref="PyDict"/>, arrays <c>List&lt;object?&gt;</c>, integers <c>long</c>.</summary>
    public static object? JsonLoads(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return Convert(document.RootElement);

        static object? Convert(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().Aggregate(new PyDict(), (dict, property) =>
            {
                dict[property.Name] = Convert(property.Value);
                return dict;
            }),
            JsonValueKind.Array => element.EnumerateArray().Select(Convert).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out long value) => value,
            JsonValueKind.Number when element.GetRawText().All(c => char.IsAsciiDigit(c) || c == '-') =>
                BigInteger.Parse(element.GetRawText(), CultureInfo.InvariantCulture),
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    /// <summary><c>json.dumps(value, indent=2)</c> (with <c>ensure_ascii</c>), keeping dictionary insertion order.</summary>
    public static string JsonDumps(object? value)
    {
        StringBuilder text = new();
        Write(text, value, 0);
        return text.ToString();

        static void Write(StringBuilder text, object? value, int depth)
        {
            switch (value)
            {
                case null:
                    text.Append("null");
                    break;
                case bool b:
                    text.Append(b ? "true" : "false");
                    break;
                case string s:
                    WriteString(text, s);
                    break;
                case int or long or BigInteger:
                    text.Append(System.Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
                case double d:
                    text.Append(FormatFloat(d));
                    break;
                case IDictionary dict:
                    WriteItems(text, '{', '}', Entries(dict), depth);
                    break;
                case IEnumerable items:
                    WriteItems(text, '[', ']', items.Cast<object?>().Select(item => (Key: (object?)null, Value: item)), depth);
                    break;
                default:
                    throw new InvalidOperationException($"Object of type {value.GetType().Name} is not JSON serializable");
            }
        }

        static IEnumerable<(object? Key, object? Value)> Entries(IDictionary dict)
        {
            for (IDictionaryEnumerator entries = dict.GetEnumerator(); entries.MoveNext();)
            {
                yield return (entries.Key, entries.Value);
            }
        }

        static void WriteItems(StringBuilder text, char open, char close, IEnumerable<(object? Key, object? Value)> items, int depth)
        {
            text.Append(open);
            bool first = true;
            foreach ((object? key, object? value) in items)
            {
                text.Append(first ? "\n" : ",\n").Append(' ', 2 * (depth + 1));
                first = false;
                if (key is not null)
                {
                    WriteString(text, System.Convert.ToString(key, CultureInfo.InvariantCulture)!);
                    text.Append(": ");
                }

                Write(text, value, depth + 1);
            }

            if (!first)
            {
                text.Append('\n').Append(' ', 2 * depth);
            }

            text.Append(close);
        }

        static void WriteString(StringBuilder text, string value)
        {
            text.Append('"');
            foreach (char c in value)
            {
                text.Append(c switch
                {
                    '"' => "\\\"",
                    '\\' => @"\\",
                    '\n' => @"\n",
                    '\r' => @"\r",
                    '\t' => @"\t",
                    '\b' => @"\b",
                    '\f' => @"\f",
                    < ' ' or > '~' => $"\\u{(int)c:x4}",
                    _ => c.ToString(),
                });
            }

            text.Append('"');
        }

        static string FormatFloat(double value)
        {
            if (double.IsNaN(value))
            {
                return "NaN";
            }

            if (double.IsInfinity(value))
            {
                return value > 0 ? "Infinity" : "-Infinity";
            }

            return FloatRepr(value);
        }
    }
}
