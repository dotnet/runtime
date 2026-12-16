// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

/// <summary>Where each function's dump is in an eager d8 compilation log, and how to name its jump table slots.</summary>
internal static partial class V8DumpIndex
{
    // BuiltinLookup::BuiltinCount() in the pinned V8 16.0.141 wasm-builtin-list.h.
    public const int FarBuiltinSlots = 155;

    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false);

    [GeneratedRegex(@"\A(?:VMem alloc: 0x([0-9a-f]+):0x([0-9a-f]+) \([0-9]+\)[ \t\n\r\f\v]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Reservation();

    [GeneratedRegex(@"\A(?:Code alloc for [a-zA-Z0-9_]+: 0x([0-9a-f]+),\+([0-9]+)[ \t\n\r\f\v]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Allocation();

    private sealed record Reserved(BigInteger Start, BigInteger End, List<(BigInteger Start, BigInteger Size)> Allocations);

    /// <summary>Indexes V8's raw code blocks without holding an entire module's disassembly in memory.</summary>
    public static (Dictionary<long, (long Start, long Length)> Offsets, Func<BigInteger, string> JumpTarget) IndexDumps(string log, IReadOnlyDictionary<long, string> symbols, string tier)
    {
        Dictionary<long, (long Start, long Length)> offsets = [];
        List<Reserved> reservations = [];
        using (LineReader stream = new(log))
        {
            byte[] line;
            while ((line = stream.ReadLine()).Length != 0)
            {
                string text = Encoding.Latin1.GetString(line);
                if (text.StartsWith("VMem alloc:", StringComparison.Ordinal))
                {
                    Match reservation = Reservation().Match(text);
                    if (!reservation.Success)
                    {
                        throw new ComparisonError($"Unrecognized native heap reservation in {log}");
                    }

                    reservations.Add(new Reserved(Py.ParseHex(reservation.Groups[1].Value), Py.ParseHex(reservation.Groups[2].Value), []));
                }
                else if (reservations.Count != 0 && text.StartsWith("Code alloc for ", StringComparison.Ordinal) && reservations[^1].Allocations.Count < 3)
                {
                    Match allocation = Allocation().Match(text);
                    if (!allocation.Success)
                    {
                        throw new ComparisonError($"Unrecognized native heap trace in {log}");
                    }

                    reservations[^1].Allocations.Add((Py.ParseHex(allocation.Groups[1].Value), BigInteger.Parse(allocation.Groups[2].Value, CultureInfo.InvariantCulture)));
                }

                if (RStrip(text) != "--- WebAssembly code ---")
                {
                    continue;
                }

                long start = stream.Position;
                string name = s_utf8.GetString(stream.ReadLine()).TrimEnd('\r', '\n');
                string indexLine = RStrip(Encoding.Latin1.GetString(stream.ReadLine()));
                int separator = indexLine.IndexOf(": ", StringComparison.Ordinal);
                (string indexPrefix, string indexText) = separator < 0 ? (indexLine, "") : (indexLine[..separator], indexLine[(separator + 2)..]);
                string kind = RStrip(Encoding.Latin1.GetString(stream.ReadLine()));
                if (kind != "kind: wasm function")
                {
                    continue;
                }

                bool isDigits = indexText.Length != 0 && indexText.All(char.IsAsciiDigit);
                string expected = isDigits && long.TryParse(indexText, CultureInfo.InvariantCulture, out long parsed) && symbols.TryGetValue(parsed, out string? symbol) ? symbol : "None";
                if (indexPrefix != "index" || !isDigits || name != $"name: {expected}")
                {
                    throw new ComparisonError($"Unexpected function in {log}: {name}, index {Py.BytesRepr(Encoding.Latin1.GetBytes(indexText))}");
                }

                long index = long.Parse(indexText, CultureInfo.InvariantCulture);
                if (RStrip(Encoding.Latin1.GetString(stream.ReadLine())) != $"compiler: {tier}")
                {
                    throw new ComparisonError($"Unexpected tier for function {index} in {log}");
                }

                if (offsets.ContainsKey(index))
                {
                    throw new ComparisonError($"Duplicate dump for function {index} in {log}");
                }

                while ((line = stream.ReadLine()).Length != 0)
                {
                    text = Encoding.Latin1.GetString(line);
                    if (RStrip(text) == "--- End code ---")
                    {
                        offsets[index] = (start, stream.Position - line.Length - start);
                        break;
                    }

                    if (text.StartsWith("---", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                if (!offsets.ContainsKey(index))
                {
                    throw new ComparisonError($"Truncated dump for function {index} in {log}");
                }
            }
        }

        return (offsets, JumpTableTargets(reservations, symbols, log));
    }

    private static Func<BigInteger, string> JumpTableTargets(List<Reserved> reservations, IReadOnlyDictionary<long, string> symbols, string log)
    {
        // V8 16.0.141 allocates an optional Win64 unwind page, the near table, then
        // the far table. The first table has one 8-byte slot per defined function.
        // https://github.com/v8/v8/blob/16.0.141/src/wasm/wasm-code-manager.cc
        int n = symbols.Count;
        if (!symbols.Keys.Order().SequenceEqual(Enumerable.Range(0, n).Select(i => (long)i)))
        {
            throw new ComparisonError($"Expected contiguous WebCIL function definitions in {log}");
        }

        BigInteger nearSize = (8 * (BigInteger)n + 63) & ~(BigInteger)63;
        BigInteger farSize = (16 * ((BigInteger)n + FarBuiltinSlots) + 63) & ~(BigInteger)63;

        List<(BigInteger Near, BigInteger Far)> tables = [];
        for (int ordinal = 0; ordinal < reservations.Count; ordinal++)
        {
            (BigInteger start, BigInteger end, List<(BigInteger Start, BigInteger Size)> allocations) = reservations[ordinal];
            if (allocations.Count != 0 && allocations[0] == (start, 4096))
            {
                start += 4096;
                allocations = allocations[1..];
            }

            BigInteger far = start + nearSize;
            if (allocations.Take(2).SequenceEqual([(start, nearSize), (far, farSize)]) && far + farSize <= end)
            {
                tables.Add((start, far));
            }
            else if (ordinal == 0)
            {
                throw new ComparisonError($"Cannot identify V8's initial jump tables in {log}");
            }
        }

        if (tables.Count == 0)
        {
            throw new ComparisonError($"No V8 jump table reservations in {log}");
        }

        return address =>
        {
            foreach ((BigInteger near, BigInteger far) in tables)
            {
                if (near <= address && address < near + 8 * n && (address - near) % 8 == 0)
                {
                    return symbols[(long)((address - near) / 8)];
                }

                if (far <= address && address < far + 16 * FarBuiltinSlots && (address - far) % 16 == 0)
                {
                    return $"wasm-stub-slot:{(address - far) / 16}";
                }
            }

            throw new ComparisonError($"Unknown V8 jump table target {Py.FormatHex(address)} in {log}");
        };
    }

    /// <summary>Reads and normalizes one indexed dump.</summary>
    public static (long Size, string Code) ReadDump(Stream stream, Dictionary<long, (long Start, long Length)> offsets, long index, string tier, IReadOnlyList<LibraryRange> ranges, Func<BigInteger, string> jumpTarget)
    {
        (long start, long length) = offsets[index];
        stream.Seek(start, SeekOrigin.Begin);
        byte[] block = new byte[length];
        int read = stream.ReadAtLeast(block, block.Length, throwOnEndOfStream: false);
        return WasmNative.NormalizeNativeBlock(Py.SplitLines(s_utf8.GetString(block, 0, read)), index, tier, ranges, jumpTarget);
    }

    /// <summary><c>bytes.rstrip()</c> on Latin-1 text.</summary>
    private static string RStrip(string text) => text.TrimEnd(' ', '\t', '\n', '\r', '\v', '\f');

    /// <summary>Binary <c>readline()</c> (lines end with '\n', which is kept; empty at the end) with <c>tell()</c>.</summary>
    private sealed class LineReader(string path) : IDisposable
    {
        private readonly FileStream _stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        private readonly byte[] _buffer = new byte[1 << 16];
        private long _bufferStart;
        private int _position, _length;

        public long Position => _bufferStart + _position;

        public byte[] ReadLine()
        {
            List<byte>? partial = null;
            while (true)
            {
                if (_position == _length)
                {
                    _bufferStart += _length;
                    _position = 0;
                    _length = _stream.Read(_buffer);
                    if (_length == 0)
                    {
                        return partial?.ToArray() ?? [];
                    }
                }

                int newline = Array.IndexOf(_buffer, (byte)'\n', _position, _length - _position);
                int end = newline < 0 ? _length : newline + 1;
                if (partial is null && newline >= 0)
                {
                    byte[] line = _buffer[_position..end];
                    _position = end;
                    return line;
                }

                (partial ??= []).AddRange(_buffer.AsSpan(_position, end - _position));
                _position = end;
                if (newline >= 0)
                {
                    return partial.ToArray();
                }
            }
        }

        public void Dispose() => _stream.Dispose();
    }
}
