// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests;

/// <summary>
/// The relocatable wasm object (<c>callhelpers.o</c>) that crossgen2 generates for a CoreCLR relink.
/// </summary>
public sealed class CallHelpersObject
{
    public const string FileName = "callhelpers.o";

    private const byte TypeSectionId = 1;
    private const byte ImportSectionId = 2;
    private const byte DataSectionId = 11;
    private const byte FunctionImportKind = 0;
    private const byte TableImportKind = 1;
    private const byte MemoryImportKind = 2;
    private const byte GlobalImportKind = 3;

    /// <summary>The functions the object imports, with their wasm signatures, for example <c>(f64)-&gt;(f32)</c>.</summary>
    public List<(string Module, string Name, string Signature)> ImportedFunctions { get; } = [];

    /// <summary>
    /// The strings in the object's data, which include the name of every module and entrypoint in its
    /// P/Invoke, QCall and <c>WasmImportLinkage</c> tables.
    /// </summary>
    public HashSet<string> Strings { get; } = new(StringComparer.Ordinal);

    public static CallHelpersObject Read(string directory)
    {
        string path = Path.Combine(directory, FileName);
        Assert.True(File.Exists(path), $"Expected the generated call helpers object at {path}");
        return new CallHelpersObject(File.ReadAllBytes(path));
    }

    private CallHelpersObject(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Assert.Equal(new byte[] { 0, 0x61, 0x73, 0x6d, 1, 0, 0, 0 }, reader.ReadBytes(8));
        List<string> types = [];
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            byte id = reader.ReadByte();
            int size = reader.Read7BitEncodedInt();
            using var section = new BinaryReader(new MemoryStream(reader.ReadBytes(size)));
            switch (id)
            {
                case TypeSectionId:
                    ReadTypes(section, types);
                    break;
                case ImportSectionId:
                    ReadFunctionImports(section, types);
                    break;
                case DataSectionId:
                    ReadStrings(section);
                    break;
            }
        }
    }

    private static void ReadTypes(BinaryReader reader, List<string> types)
    {
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            Assert.Equal(0x60, reader.ReadByte()); // func
            string parameters = ReadValueTypes(reader);
            types.Add($"({parameters})->({ReadValueTypes(reader)})");
        }

        static string ReadValueTypes(BinaryReader reader)
        {
            var names = new List<string>();
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
            {
                names.Add(reader.ReadByte() switch
                {
                    0x7f => "i32",
                    0x7e => "i64",
                    0x7d => "f32",
                    0x7c => "f64",
                    0x7b => "v128",
                    byte other => $"0x{other:x2}",
                });
            }
            return string.Join(",", names);
        }
    }

    // Besides functions, the object imports its memory, the indirect function table and globals such as the
    // stack pointer; those are skipped.
    private void ReadFunctionImports(BinaryReader reader, List<string> types)
    {
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            string module = ReadName(reader);
            string name = ReadName(reader);
            switch (reader.ReadByte())
            {
                case FunctionImportKind:
                    ImportedFunctions.Add((module, name, types[reader.Read7BitEncodedInt()]));
                    break;
                case TableImportKind:
                    reader.ReadByte(); // element type
                    ReadLimits(reader);
                    break;
                case MemoryImportKind:
                    ReadLimits(reader);
                    break;
                case GlobalImportKind:
                    reader.ReadByte(); // value type
                    reader.ReadByte(); // mutability
                    break;
                default:
                    Assert.Fail("Unexpected import kind");
                    break;
            }
        }

        static void ReadLimits(BinaryReader reader)
        {
            int flags = reader.Read7BitEncodedInt();
            reader.Read7BitEncodedInt(); // minimum
            if ((flags & 1) != 0)
                reader.Read7BitEncodedInt(); // maximum
        }
    }

    private void ReadStrings(BinaryReader reader)
    {
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            Assert.Equal(0, reader.Read7BitEncodedInt()); // active, memory 0
            Assert.Equal(0x41, reader.ReadByte()); // i32.const
            reader.Read7BitEncodedInt(); // offset (a signed LEB, but only skipped here)
            Assert.Equal(0x0b, reader.ReadByte()); // end
            byte[] segment = reader.ReadBytes(reader.Read7BitEncodedInt());
            Strings.UnionWith(Encoding.UTF8.GetString(segment).Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }
    }

    private static string ReadName(BinaryReader reader)
        => Encoding.UTF8.GetString(reader.ReadBytes(reader.Read7BitEncodedInt()));
}