// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SuperPmi.Driver;

/// <summary>CSV reading with Python's <c>csv</c> module semantics (excel dialect).</summary>
internal static class Csv
{
    public static List<string> ReadHeader(string path)
    {
        using StreamReader reader = new(path, Encoding.UTF8);
        return ReadRecord(reader) ?? [];
    }

    /// <summary><c>csv.DictReader</c>: the rows as dictionaries keyed by the header; empty rows are skipped.</summary>
    public static IEnumerable<Dictionary<string, string>> ReadRows(string path)
    {
        using StreamReader reader = new(path, Encoding.UTF8);
        List<string>? header = ReadRecord(reader);
        if (header is null)
        {
            yield break;
        }

        while (ReadRecord(reader) is List<string> fields)
        {
            if (fields.Count == 0)
            {
                continue;
            }

            Dictionary<string, string> row = new(header.Count);
            for (int i = 0; i < header.Count; i++)
            {
                row[header[i]] = i < fields.Count ? fields[i] : "";
            }

            yield return row;
        }
    }

    /// <summary>One row of <c>csv.reader</c> from a single line.</summary>
    public static List<string> ParseLine(string line) => ReadRecord(new StringReader(line)) ?? [];

    /// <summary>
    /// Reads one record, or null at the end. A quote only starts a quoted field at the start of the field; quoted fields
    /// may contain commas, doubled quotes and newlines.
    /// </summary>
    private static List<string>? ReadRecord(TextReader reader)
    {
        int c = reader.Read();
        if (c == -1)
        {
            return null;
        }

        List<string> fields = [];
        StringBuilder field = new();
        bool inQuotes = false;
        bool wasQuoted = false;
        bool any = false;
        for (; c != -1; c = reader.Read())
        {
            char ch = (char)c;
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (reader.Peek() == '"')
                    {
                        field.Append('"');
                        reader.Read();
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }

                continue;
            }

            if (ch == '"' && field.Length == 0 && !wasQuoted)
            {
                inQuotes = wasQuoted = any = true;
            }
            else if (ch == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
                wasQuoted = false;
                any = true;
            }
            else if (ch == '\r')
            {
                if (reader.Peek() == '\n')
                {
                    reader.Read();
                }

                break;
            }
            else if (ch == '\n')
            {
                break;
            }
            else
            {
                field.Append(ch);
                any = true;
            }
        }

        if (any || field.Length != 0)
        {
            fields.Add(field.ToString());
        }

        return fields;
    }
}
