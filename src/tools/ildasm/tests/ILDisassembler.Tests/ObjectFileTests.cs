// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

// Object files of mixed-mode (C++/CLI) compilations, laid out like the MSVC ones: the metadata is in .cormeta with
// zero RVAs, each method body is in its own section found through the "CLR token" symbol of its MethodDef, and the
// tokens in the IL are zero with a TOKEN relocation.
public class ObjectFileTests
{
    private const string Source = """
        .assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) .ver 10:0:0:0 }
        .assembly test { }
        .module test.obj
        .data D = int64(0x1122334455667788)
        .class public C extends [System.Runtime]System.Object
        {
          .field public static int64 F at D
          .method public static string Name() cil managed
          {
            ldstr "widget"
            ret
          }
          .method public static int32 Sum(int32 a, int32 b) cil managed
          {
            .locals init (int32 r)
            .maxstack 2
            .try
            {
              ldarg.0
              ldarg.1
              add
              stloc.0
              leave.s done
            }
            finally
            {
              endfinally
            }
          done:
            ldloc.0
            ret
          }
          .method public abstract virtual instance void Abstract() cil managed { }
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObjectFileDisassemblesLikeTheImage(bool bigObj)
    {
        byte[] image = RoundTripTests.Assemble(Source);
        string fromImage = RoundTripTests.Disassemble(image);
        string fromObject = RoundTripTests.Disassemble(ToObjectFile(image, bigObj));

        Assert.Contains("ldstr      \"widget\"", fromObject);
        Assert.Contains("88 77 66 55 44 33 22 11)", fromObject);
        Assert.DoesNotContain(".imagebase", fromObject);
        Assert.Equal(Members(fromImage), Members(fromObject));
    }

    [Fact]
    public void FileWithoutMetadataIsNotAnObjectFile()
    {
        byte[] file = ToObjectFile(RoundTripTests.Assemble(Source), bigObj: false);
        // Rename .cormeta.
        int name = file.AsSpan().IndexOf(".cormeta"u8);
        file[name + 1] = (byte)'x';

        using Disassembler disassembler = new(new MemoryStream(file));
        StringWriter error = new();
        Assert.False(disassembler.Disassemble(TextWriter.Null, error));
        Assert.Contains("has no valid CLR header", error.ToString());
    }

    // The fields whose data the linker adds (the unmanaged entry points of methods) have an RVA but no data.
    [Fact]
    public void FieldWithoutDataInTheObjectFile()
    {
        string il = RoundTripTests.Disassemble(ToObjectFile(RoundTripTests.Assemble(Source), bigObj: false, fieldData: false));
        Assert.Contains(".field public static int64 F at 0x00000000 /* the data is not in the object file */", il);
        Assert.DoesNotContain("rogue pointer", il);
    }

    // Like native ildasm, the metadata of each object file of a library, or of the one of /OBJ.
    [Theory]
    [InlineData(null)]
    [InlineData("with_a_long_member_name.obj")]
    [InlineData(@"C:\build\with_a_long_member_name.obj")]
    [InlineData("native.obj")]
    public void LibraryShowsTheMetadataOfItsObjectFiles(string? objectFileName)
    {
        byte[] obj = ToObjectFile(RoundTripTests.Assemble(Source), bigObj: false);
        byte[] native = WriteObjectFile([new Section(".text$mn", [0xC3], 0x60500020, [])], [], bigObj: false);
        byte[] library = WriteArchive([("native.obj", native), (@"C:\build\with_a_long_member_name.obj", obj), ("readme.txt", [0])]);

        using Disassembler disassembler = new(new MemoryStream(library), new Options { InputFileName = "test.lib", ObjectFileName = objectFileName });
        StringWriter output = new();
        Assert.True(disassembler.Disassemble(output, TextWriter.Null));
        string[] lines = output.ToString().Split('\n');

        Assert.Contains("// File test.lib: ", lines);
        bool showsNative = objectFileName is null or "native.obj";
        bool showsManaged = objectFileName is not "native.obj";
        Assert.Equal(showsNative, lines.Contains("// MetaData not found for object file native.obj!"));
        Assert.Equal(showsManaged, lines.Contains(@"// MetaData for object file C:\build\with_a_long_member_name.obj:"));
        Assert.Equal(showsManaged, lines.Contains("// ScopeName : test.obj"));
        // The RVAs as they are in the object file.
        Assert.Equal(showsManaged, lines.Any(l => l.Contains("RVA       : 0x00000000", StringComparison.Ordinal)));
        Assert.DoesNotContain(lines, l => l.Contains("RVA       : 0x0000", StringComparison.Ordinal) && !l.Contains("0x00000000", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("readme", StringComparison.Ordinal));
    }

    // An archive with a linker member, long names (MSVC style, ending with NUL) and the members.
    private static byte[] WriteArchive(List<(string Name, byte[] Data)> members)
    {
        MemoryStream o = new();
        void Member(string name, byte[] data)
        {
            o.Write(Encoding.ASCII.GetBytes($"{name,-16}{"0",-12}{"",-6}{"",-6}{"100666",-8}{data.Length,-10}`\n"));
            o.Write(data);
            if (data.Length % 2 != 0)
            {
                o.WriteByte((byte)'\n');
            }
        }

        o.Write("!<arch>\n"u8);
        Member("/", new byte[4]);
        MemoryStream longNames = new();
        List<string> names = new();
        foreach ((string name, _) in members)
        {
            if (name.Length < 16)
            {
                names.Add(name + "/");
            }
            else
            {
                names.Add($"/{longNames.Length}");
                longNames.Write(Encoding.ASCII.GetBytes(name + "\0"));
            }
        }

        Member("//", longNames.ToArray());
        for (int i = 0; i < members.Count; i++)
        {
            Member(names[i], members[i].Data);
        }

        return o.ToArray();
    }

    // The classes and the data, with the data labels (from the RVAs) numbered in order.
    private static string Members(string il)
    {
        string members = il.Substring(il.IndexOf(".class", StringComparison.Ordinal));
        Dictionary<string, string> labels = new();
        return Regex.Replace(members, @"\bD_[0-9A-F]{8}\b", m =>
            labels.TryGetValue(m.Value, out string? l) ? l : labels[m.Value] = $"D_{labels.Count}");
    }

    private sealed record Section(string Name, byte[] Data, uint Characteristics, List<(uint Offset, int Symbol)> Relocations);

    private sealed record Symbol(uint Token, int Section);

    private static byte[] ToObjectFile(byte[] image, bool bigObj, bool fieldData = true)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        byte[] metadata = pe.GetMetadata().GetContent().ToArray();
        List<Section> sections = [new(".cormeta", metadata, 0x00100040, [])];
        List<Symbol> symbols = new();

        // A symbol for each string token, for the relocations.
        Dictionary<uint, int> stringSymbols = new();

        int methodTable = md.GetTableMetadataOffset(TableIndex.MethodDef);
        int methodRow = md.GetTableRowSize(TableIndex.MethodDef);
        foreach (MethodDefinitionHandle h in md.MethodDefinitions)
        {
            int rva = md.GetMethodDefinition(h).RelativeVirtualAddress;
            int row = MetadataTokens.GetRowNumber(h);
            BinaryPrimitives.WriteInt32LittleEndian(metadata.AsSpan(methodTable + (row - 1) * methodRow), 0);
            if (rva == 0)
            {
                continue;
            }

            byte[] body = pe.GetSectionData(rva).GetContent(0, pe.GetMethodBody(rva).Size).ToArray();
            List<(uint, int)> relocations = new();
            for (int i = 0; i + 5 <= body.Length; i++)
            {
                uint token = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i + 1));
                if (body[i] == 0x72 && token >> 24 == 0x70)
                {
                    // ldstr: the token comes from the relocation.
                    if (!stringSymbols.TryGetValue(token, out int s))
                    {
                        stringSymbols[token] = s = symbols.Count;
                        symbols.Add(new Symbol(token, 0));
                    }

                    body.AsSpan(i + 1, 4).Clear();
                    relocations.Add(((uint)i + 1, s));
                }
            }

            sections.Add(new Section(".text$mn", body, 0x60501020, relocations));
            symbols.Add(new Symbol((uint)MetadataTokens.GetToken(h), sections.Count));
        }

        int fieldTable = md.GetTableMetadataOffset(TableIndex.FieldRva);
        int fieldRow = md.GetTableRowSize(TableIndex.FieldRva);
        int fieldRvas = 0;
        foreach (FieldDefinitionHandle h in md.FieldDefinitions)
        {
            int rva = md.GetFieldDefinition(h).GetRelativeVirtualAddress();
            if (rva != 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(metadata.AsSpan(fieldTable + fieldRvas++ * fieldRow), 0);
                if (!fieldData)
                {
                    continue;
                }

                sections.Add(new Section(".data", pe.GetSectionData(rva).GetContent(0, sizeof(long)).ToArray(), 0xC0400040, []));
                symbols.Add(new Symbol((uint)MetadataTokens.GetToken(h), sections.Count));
            }
        }

        return WriteObjectFile(sections, symbols, bigObj);
    }

    private static byte[] WriteObjectFile(List<Section> sections, List<Symbol> symbols, bool bigObj)
    {
        const ushort Amd64 = 0x8664;
        int headerSize = bigObj ? 56 : 20;
        int symbolSize = bigObj ? 20 : 18;
        MemoryStream o = new();
        BinaryWriter w = new(o);
        w.Write(new byte[headerSize + sections.Count * 40]);

        List<(int Data, int Relocations)> offsets = new();
        foreach (Section s in sections)
        {
            int data = (int)o.Position;
            w.Write(s.Data);
            int relocations = (int)o.Position;
            foreach ((uint offset, int symbol) in s.Relocations)
            {
                w.Write(offset);
                w.Write(symbol);
                w.Write((ushort)0x000D); // IMAGE_REL_AMD64_TOKEN
            }

            offsets.Add((data, relocations));
        }

        int symbolTable = (int)o.Position;
        foreach (Symbol s in symbols)
        {
            w.Write(Encoding.ASCII.GetBytes(s.Token.ToString("X8")));
            w.Write(0u);
            if (bigObj)
            {
                w.Write(s.Section);
            }
            else
            {
                w.Write((short)s.Section);
            }

            w.Write((ushort)0x20);
            w.Write((byte)0x6B); // IMAGE_SYM_CLASS_CLR_TOKEN
            w.Write((byte)0);
        }

        Assert.Equal(symbolTable + symbols.Count * symbolSize, o.Position);
        w.Write(4); // the empty string table

        o.Position = 0;
        if (bigObj)
        {
            w.Write((ushort)0);
            w.Write((ushort)0xFFFF);
            w.Write((ushort)2);
            w.Write(Amd64);
            w.Write(0u);
            w.Write(new Guid("D1BAA1C7-BAEE-4ba9-AF20-FAF66AA4DCB8").ToByteArray());
            w.Write(new byte[16]);
            w.Write(sections.Count);
            w.Write(symbolTable);
            w.Write(symbols.Count);
        }
        else
        {
            w.Write(Amd64);
            w.Write((ushort)sections.Count);
            w.Write(0u);
            w.Write(symbolTable);
            w.Write(symbols.Count);
            w.Write((ushort)0);
            w.Write((ushort)0);
        }

        for (int i = 0; i < sections.Count; i++)
        {
            Section s = sections[i];
            w.Write(Encoding.ASCII.GetBytes(s.Name.PadRight(8, '\0')));
            w.Write(0u);
            w.Write(0u);
            w.Write(s.Data.Length);
            w.Write(offsets[i].Data);
            w.Write(s.Relocations.Count == 0 ? 0 : offsets[i].Relocations);
            w.Write(0u);
            w.Write((ushort)s.Relocations.Count);
            w.Write((ushort)0);
            w.Write(s.Characteristics);
        }

        return o.ToArray();
    }
}
