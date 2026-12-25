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
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

// Disassembly that must reassemble to the original, from reported issues and review findings.
public class RegressionTests
{
    private const string Prolog = """
        .assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) .ver 10:0:0:0 }
        .assembly test { }
        .module test.dll

        """;

    private static string RoundTrip(string body, Options? options = null)
    {
        byte[] original = RoundTripTests.Assemble(Prolog + body);
        string il = RoundTripTests.Disassemble(original, options);
        byte[] reassembled = RoundTripTests.Assemble(il);
        Assert.Equal(DescribeBodies(original), DescribeBodies(reassembled));
        return il;
    }

    // The IL bytes and EH clauses of every method, in order.
    private static string DescribeBodies(byte[] image)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        System.Text.StringBuilder sb = new();
        foreach (MethodDefinitionHandle h in md.MethodDefinitions)
        {
            MethodDefinition m = md.GetMethodDefinition(h);
            sb.Append(md.GetString(m.Name)).Append(':');
            if (m.RelativeVirtualAddress != 0)
            {
                MethodBodyBlock body = pe.GetMethodBody(m.RelativeVirtualAddress);
                sb.Append(Convert.ToHexString(body.GetILBytes()!));
                foreach (ExceptionRegion r in body.ExceptionRegions)
                {
                    sb.Append($" [{r.Kind} {r.TryOffset}+{r.TryLength} {r.HandlerOffset}+{r.HandlerLength} {r.FilterOffset} {(r.CatchType.IsNil ? "" : md.GetString(md.GetTypeReference((TypeReferenceHandle)r.CatchType).Name))}]");
                }
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    // dotnet/runtime#4873: two catch clauses on one try whose handlers are out of order were swapped.
    [Fact]
    public void CatchClausesKeepTheirOrder()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static int32 M(int32 a, int32 b) cil managed
              {
                .locals (class [System.Runtime]System.Exception, int32)
                .maxstack 3
              try_start:
                ldarg 0
                ldarg 1
                div
                stloc.1
                leave.s try_end
              try_end:
                ldloc.1
                ret
              arithmetic:
                isinst [System.Runtime]System.ArithmeticException
                stloc 0
                leave AEEnd
              AEEnd:
                ldc.i4 0xAE
                ret
              divbyzero:
                isinst [System.Runtime]System.DivideByZeroException
                stloc 0
                leave DBZEnd
              DBZEnd:
                ldc.i4 0xDB0E
                ret
                .try try_start to try_end catch [System.Runtime]System.DivideByZeroException handler divbyzero to DBZEnd
                .try try_start to try_end catch [System.Runtime]System.ArithmeticException handler arithmetic to AEEnd
              }
            }
            """);
        Assert.Contains("catch [System.Runtime]System.DivideByZeroException handler", il);
    }

    // dotnet/runtime#4873 with a catch and a filter (JIT/Directed/leave/filter3.il, f26): the catch clause comes first in
    // the EH table but its handler follows the filter's in the code. Nesting them in the code would emit the filter
    // first on reassembly, so the clauses are listed after the code to keep their order.
    [Fact]
    public void CatchBeforeFilterKeepsItsOrder()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static int32 M() cil managed
              {
                .maxstack 2
              try_start:
                ldc.i4.0
                pop
                leave.s done
              try_end:
              filter_start:
                pop
                ldc.i4.1
                endfilter
              filter_handler:
                pop
                leave.s done
              filter_handler_end:
              catch_handler:
                pop
                leave.s done
              catch_handler_end:
              done:
                ldc.i4.0
                ret
                .try try_start to try_end catch [System.Runtime]System.Object handler catch_handler to catch_handler_end
                .try try_start to try_end filter filter_start handler filter_handler to filter_handler_end
              }
            }
            """);
        Assert.Contains("// Exception count 2", il);
        Assert.Contains("catch [System.Runtime]System.Object handler", il);
    }

    // Unmanaged exports without a name (NONAME): the name and name-ordinal arrays have NumberOfNames entries,
    // fewer than NumberOfFunctions, and an unnamed export prints without "as".
    [Fact]
    public void UnnamedExportHasNoName()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + """
            .data VT = int32(0) int32(0)
            .vtfixup [2] int32 fromunmanaged at VT
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void A() cil managed
              {
                .vtentry 1 : 1
                .export [1] as A
                ret
              }
              .method public static void B() cil managed
              {
                .vtentry 1 : 2
                .export [2] as B
                ret
              }
            }
            """);

        // Keep only the first name ("A", the names are sorted), which makes export 2 unnamed.
        using (PEReader pe = new(new MemoryStream(image)))
        {
            Assert.True(pe.PEHeaders.TryGetDirectoryOffset(pe.PEHeaders.PEHeader!.ExportTableDirectory, out int exportDirectory));
            const int NumberOfNamesOffset = 24;
            BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(exportDirectory + NumberOfNamesOffset), 1);
        }

        string[] lines = RoundTripTests.Disassemble(image).Split('\n').Select(l => l.Trim()).ToArray();
        Assert.Contains(".export [1] as A", lines);
        Assert.Contains(".export [2]", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith(".export [2] as", StringComparison.Ordinal));
    }

    [Fact]
    public void NestedStructuredHandlersStayStructured()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void M() cil managed
              {
                .try
                {
                  .try
                  {
                    leave.s L
                  }
                  catch [System.Runtime]System.Exception
                  {
                    pop
                    leave.s L
                  }
                }
                finally
                {
                  endfinally
                }
              L:
                ret
              }
            }
            """);
        Assert.Contains("  // end handler", il);
        Assert.DoesNotContain("// Exception count", il);
    }

    // dotnet/runtime#38506: a branch into the middle of an instruction has no label to refer to.
    [Fact]
    public void BranchIntoAnInstructionUsesAnOffset()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void M() cil managed
              {
                ldc.i4 1
                pop
                br -7
                ret
              }
            }
            """);
        Assert.Contains("br         -7", il);
    }

    [Fact]
    public void UndefinedOpcodesAreEmittedAsBytes()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void M() cil managed
              {
                .emitbyte 0xee
                .emitbyte 0xfe
                .emitbyte 0x30
                ret
              }
            }
            """);
        Assert.Contains("IL_0000:  .emitbyte 0xee", il);
        Assert.Contains("IL_0001:  .emitbyte 0xfe .emitbyte 0x30", il);
    }

    // dotnet/runtime#72695
    [Fact]
    public void NoPrefixRoundTrips()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static uint8 M(uint8[] a) cil managed
              {
                ldarg.0
                ldc.i4.0
                no. 6
                ldelem.u1
                ret
              }
            }
            """);
        Assert.Contains("no.        6", il);
    }

    // dotnet/runtime#53822
    [Fact]
    public void LineNumbersComeFromThePortablePdb()
    {
        string path = typeof(RegressionTests).Assembly.Location;
        Options options = new()
        {
            ShowLineNumbers = true,
            InputFileName = path,
            PdbFileStreamProvider = pdbPath => File.Exists(pdbPath) ? File.OpenRead(pdbPath) : null,
        };
        using Disassembler disassembler = new(File.OpenRead(path), options);
        StringWriter writer = new();
        Assert.True(disassembler.Disassemble(writer, TextWriter.Null));
        string il = writer.ToString();
        Assert.Contains(".line ", il);
        Assert.Contains("RegressionTests.cs'", il);
    }
    // dotnet/runtime#38507 (JIT/opt/Inline/regression/badcallee): a branch past the end of the code has no label to refer to.
    [Fact]
    public void BranchPastTheEndUsesAnOffset()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static int32 M() cil managed
              {
                ldc.i4.0
                br.s 100
                ret
              }
            }
            """);
        Assert.Contains("br.s       100", il);
    }

    // JIT/Directed/RVAInit: the data of a struct field includes the padding of the struct.
    [Fact]
    public void FieldDataOfAPaddedStructKeepsItsSize()
    {
        byte[] original = RoundTripTests.Assemble(Prolog + """
            .class public sequential ansi sealed S extends [System.Runtime]System.ValueType
            {
              .field public uint8 a
              .field public int32 b
              .field public int64 c
            }
            .class public auto ansi C extends [System.Runtime]System.Object
            {
              .field public static valuetype S D at D_1
            }
            .data D_1 = bytearray(01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10)
            """);
        string il = RoundTripTests.Disassemble(original);
        Assert.Contains("01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10", il);
        byte[] reassembled = RoundTripTests.Assemble(il);
        Assert.Equal(FieldData(original, 16), FieldData(reassembled, 16));
    }

    // A custom-attribute string with an embedded NUL cannot be written verbally; the raw blob is kept instead.
    [Fact]
    public void VerbalCustomAttributeStringWithNulKeepsTheBlob()
    {
        byte[] original = RoundTripTests.Assemble(Prolog + """
            .class public A extends [System.Runtime]System.Attribute
            {
              .method public specialname rtspecialname instance void .ctor(string s) cil managed { ret }
            }
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance void A::.ctor(string) = ( 01 00 03 61 00 62 00 00 )
            }
            """);
        string il = RoundTripTests.Disassemble(original, new Options { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance });
        Assert.DoesNotContain("string('a')", il);
        Assert.Equal(CustomAttributeValues(original), CustomAttributeValues(RoundTripTests.Assemble(il)));
    }

    public static TheoryData<string, string, string> VerbalCustomAttributes { get; } = new()
    {
        { "fixed and named", "void A::.ctor(int32, string, bool) = { int32(5) string('a') bool(true) property int32 'P' = int32(7) field string 'F' = string('b') }",
          "property int32 'P' = int32(7)" },
        { "boxed fixed", "void A::.ctor(object) = { object(int32(5)) }", "object(int32(5))" },
        { "boxed named", "void A::.ctor() = { property object 'O' = object(string('x')) }", "property object 'O' = object(string('x'))" },
        { "arrays", "void A::.ctor(int32[], string[]) = { int32[2](1 2) string[2]('a' nullref) }", "int32[2](1 2)" },
        { "empty and null arrays", "void A::.ctor(int32[], string[]) = { int32[0]() string[-1]() }", "string[-1]()" },
        { "object array", "void A::.ctor(object[]) = { object[2](int32(1) string('s')) }", "object[2](int32(1) string('s'))" },
        { "local enum", "void A::.ctor(valuetype E) = { int16(3) }", "int16(3)" },
        { "local enum array", "void A::.ctor(valuetype E[]) = { int16[2](1 2) }", "int16[2](1 2)" },
        { "external enum", "void A::.ctor(valuetype [System.Runtime]System.AttributeTargets) = { int32(4) }", "int32(4)" },
        { "named enum", "void A::.ctor() = { property enum class 'E' 'P' = int16(2) }", "property enum " },
        { "type", "void A::.ctor(class [System.Runtime]System.Type) = { type(class 'C') }", "type(C)" },
    };

    [Theory]
    [MemberData(nameof(VerbalCustomAttributes))]
    public void VerbalCustomAttributeRoundTrips(string name, string attribute, string expected)
    {
        _ = name;
        byte[] original = RoundTripTests.Assemble(Prolog + $$"""
            .class public sealed E extends [System.Runtime]System.Enum
            {
              .field public specialname rtspecialname int16 value__
            }
            .class public A extends [System.Runtime]System.Attribute
            {
              .method public specialname rtspecialname instance void .ctor() cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(int32 a, string b, bool c) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(object a) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(int32[] a, string[] b) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(object[] a) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(valuetype E a) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(valuetype E[] a) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(valuetype [System.Runtime]System.AttributeTargets a) cil managed { ret }
              .method public specialname rtspecialname instance void .ctor(class [System.Runtime]System.Type a) cil managed { ret }
            }
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance {{attribute}}
            }
            """);
        string il = RoundTripTests.Disassemble(original, new Options { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance });
        Assert.Contains(expected, il);
        Assert.DoesNotContain(il.Split('\n'), l => l.Contains("A::.ctor") && l.Contains("= ( ")); // not dumped as bytes
        Assert.Equal(CustomAttributeValues(original), CustomAttributeValues(RoundTripTests.Assemble(il)));
    }

    [Fact]
    public void PermissionSetRoundTrips()
    {
        byte[] original = RoundTripTests.Assemble(Prolog + """
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void M() cil managed
              {
                .permissionset demand = {[System.Runtime]System.Security.Permissions.SecurityPermissionAttribute = {property bool 'UnmanagedCode' = bool(true) property int32 'Flags' = int32(2)}}
                ret
              }
            }
            """);
        string il = RoundTripTests.Disassemble(original);
        Assert.Contains("property bool 'UnmanagedCode' = bool(true)", il);
        Assert.Equal(PermissionSets(original), PermissionSets(RoundTripTests.Assemble(il)));
    }

    private static string[] PermissionSets(byte[] image)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        return md.DeclarativeSecurityAttributes.Select(h => Convert.ToHexString(md.GetBlobBytes(md.GetDeclarativeSecurityAttribute(h).PermissionSet))).ToArray();
    }

    // A comma in a quoted name after an escaped quote is not a parameter separator for the long-signature split.
    [Fact]
    public void SignatureSplitSkipsEscapesInQuotedNames()
    {
        string il = RoundTrip("""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void Callee(class [System.Runtime]'it\'s,a' x, int32 y) cil managed { ret }
              .method public static void M() cil managed
              {
                ldnull
                ldc.i4.0
                call void C::Callee(class [System.Runtime]'it\'s,a', int32)
                ret
              }
            }
            """);
        Assert.Contains("'it\\'s,a'", il);
    }

    // A long P/Invoke name is split into chunks on a UTF-8 character boundary.
    [Fact]
    public void LongPInvokeNameIsNotSplitInsideACharacter()
    {
        string name = new string('x', 79) + "\u00e9abc";
        string il = RoundTrip($$"""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static pinvokeimpl("lib" as "{{name}}" winapi) void M() cil managed preservesig { }
            }
            """);
        Assert.DoesNotContain("\uFFFD", il);
        using PEReader pe = new(new MemoryStream(RoundTripTests.Assemble(il)));
        MetadataReader md = pe.GetMetadataReader();
        Assert.Equal(name, md.MethodDefinitions.Select(h => md.GetString(md.GetMethodDefinition(h).GetImport().Name)).Single());
    }

    // Exported types forwarded to a duplicate assembly reference use the alias of that reference.
    [Fact]
    public void ExportedTypeUsesTheAssemblyReferenceAlias()
    {
        byte[] original = RoundTripTests.Assemble(Prolog + """
            .assembly extern Lib { .ver 1:0:0:0 }
            .assembly extern Lib as Lib2 { .ver 2:0:0:0 }
            .class extern forwarder N.T { .assembly extern Lib2 }
            """);
        string il = RoundTripTests.Disassemble(original);
        Assert.Contains(".assembly extern Lib_2", il);
        byte[] reassembled = RoundTripTests.Assemble(il);
        Assert.Equal(ExportedTypeTargets(original), ExportedTypeTargets(reassembled));
    }

    // /HEADERS dumps the headers of a PE file without metadata.
    [Fact]
    public void HeadersOfAFileWithoutMetadata()
    {
        BlobBuilder image = new();
        new NoMetadataPEBuilder().Serialize(image);
        Options options = new() { MetadataDisassemblers = [new HeadersDisassembler()] };
        using Disassembler disassembler = new(new MemoryStream(image.ToArray()), options);
        StringWriter writer = new();
        StringWriter error = new();
        Assert.False(disassembler.Disassemble(writer, error));
        Assert.Contains("// ----- DOS Header:", writer.ToString());
        Assert.Contains("has no valid CLR header", error.ToString());
    }

    // Invalid IL or metadata is disassembled as far as possible: a method body that cannot be decoded yields a
    // diagnostic, and the rest of the module is still disassembled.
    [Fact]
    public void MalformedMethodBodyYieldsADiagnostic()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + """
            .class public C extends [System.Runtime]System.Object
            {
              .method public static int32 Bad() cil managed
              {
                .locals init (int32)
                .maxstack 1
                ldc.i4.1
                ret
              }

              .method public static void Good() cil managed
              {
                ret
              }
            }
            """);

        int rva;
        int fileOffset;
        using (PEReader pe = new(new MemoryStream(image)))
        {
            MetadataReader md = pe.GetMetadataReader();
            rva = md.MethodDefinitions.Select(md.GetMethodDefinition).Single(m => md.GetString(m.Name) == "Bad").RelativeVirtualAddress;
            SectionHeader section = pe.PEHeaders.SectionHeaders.Single(s => rva >= s.VirtualAddress && rva < s.VirtualAddress + s.VirtualSize);
            fileOffset = rva - section.VirtualAddress + section.PointerToRawData;
        }

        // A local signature token that is not a StandAloneSig token.
        BitConverter.GetBytes(0x7F000001).CopyTo(image, fileOffset + 8);
        string il = RoundTripTests.Disassemble(image);
        Assert.Contains($"// ERROR: bad method body at RVA 0x{rva:X8}", il);
        Assert.Contains("end of method C::Good", il);
    }

    // The R2R manifest metadata size comes from the image and is checked against the data before it is read.
    [Fact]
    public void R2RManifestMetadataWithAnInvalidSizeIsAnError()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + """
            .class public C extends [System.Runtime]System.Object
            {
              .field public static int64 F at D_1
            }
            .data D_1 = bytearray(00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00)
            """);

        using (PEReader pe = new(new MemoryStream(image)))
        {
            MetadataReader md = pe.GetMetadataReader();
            int headerRva = md.GetFieldDefinition(md.FieldDefinitions.Single()).GetRelativeVirtualAddress();
            int header = FileOffset(pe, headerRva);

            // A READYTORUN_HEADER with one section, the manifest metadata (pointing at the metadata of the image) with a
            // size past the end of the image.
            Span<byte> h = image.AsSpan(header);
            BinaryPrimitives.WriteUInt32LittleEndian(h, 0x00525452); // 'RTR'
            BinaryPrimitives.WriteUInt16LittleEndian(h.Slice(4), 9);
            BinaryPrimitives.WriteUInt32LittleEndian(h.Slice(12), 1);
            BinaryPrimitives.WriteInt32LittleEndian(h.Slice(16), 112); // ReadyToRunSectionType.ManifestMetadata
            BinaryPrimitives.WriteInt32LittleEndian(h.Slice(20), pe.PEHeaders.CorHeader!.MetadataDirectory.RelativeVirtualAddress);
            BinaryPrimitives.WriteInt32LittleEndian(h.Slice(24), 0x10000000);

            const int ManagedNativeHeaderOffset = 64;
            Span<byte> directory = image.AsSpan(pe.PEHeaders.CorHeaderStartOffset + ManagedNativeHeaderOffset);
            BinaryPrimitives.WriteInt32LittleEndian(directory, headerRva);
            BinaryPrimitives.WriteInt32LittleEndian(directory.Slice(4), 28);
        }

        using Disassembler disassembler = new(new MemoryStream(image), new Options { R2RNativeMetadata = true });
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => disassembler.Disassemble(new StringWriter(), new StringWriter()));
        Assert.Contains("invalid R2R manifest metadata size", e.Message);
    }

    // Manifest resources in a duplicate assembly reference use the alias of that reference.
    [Fact]
    public void ManifestResourceUsesTheAssemblyReferenceAlias()
    {
        byte[] original = RoundTripTests.Assemble(Prolog + """
            .assembly extern Lib { .ver 1:0:0:0 }
            .assembly extern Lib as Lib2 { .ver 2:0:0:0 }
            .mresource public R { .assembly extern Lib2 }
            """);
        string il = RoundTripTests.Disassemble(original);
        Assert.Contains(".assembly extern Lib_2", il);
        Assert.Equal(ManifestResourceTargets(original), ManifestResourceTargets(RoundTripTests.Assemble(il)));
    }

    // The header size of a Win32 resource with a string type includes the padding after the name, so the extracted
    // .res file is accepted by ilasm.
    [Fact]
    public void Win32ResourceHeaderSizeIncludesThePadding()
    {
        // A .res file: the empty leading resource, then type "AB", name 1 and 3 bytes of data.
        MemoryStream res = new();
        BinaryWriter w = new(res);
        w.Write(0u);
        w.Write(32u);
        w.Write(0xFFFFu);
        w.Write(0xFFFFu);
        w.Write(new byte[16]);
        w.Write(3u);
        w.Write(36u);
        w.Write(System.Text.Encoding.Unicode.GetBytes("AB\0"));
        w.Write(0x0001FFFFu);
        w.Write((ushort)0);
        w.Write(new byte[16]);
        w.Write(new byte[] { 1, 2, 3, 0 });

        byte[] extracted = ExtractWin32Resources(AssembleWithWin32Resources(Prolog, res.ToArray()));
        const int SecondHeaderSizeOffset = 32 + 4;
        Assert.Equal(36u, BinaryPrimitives.ReadUInt32LittleEndian(extracted.AsSpan(SecondHeaderSizeOffset)));
        Assert.Equal(extracted, ExtractWin32Resources(AssembleWithWin32Resources(Prolog, extracted)));
    }

    // The PDB opened for /LINENUM is closed when the disassembly ends.
    [Fact]
    public void PdbIsClosedAfterDisassembly()
    {
        string path = typeof(RegressionTests).Assembly.Location;
        List<DisposeTrackingStream> pdbs = new();
        Options options = new()
        {
            ShowLineNumbers = true,
            InputFileName = path,
            PdbFileStreamProvider = pdbPath =>
            {
                if (!File.Exists(pdbPath))
                {
                    return null;
                }

                DisposeTrackingStream s = new(File.ReadAllBytes(pdbPath));
                pdbs.Add(s);
                return s;
            },
        };
        using Disassembler disassembler = new(File.OpenRead(path), options);
        StringWriter writer = new();
        Assert.True(disassembler.Disassemble(writer, TextWriter.Null));
        Assert.Contains(".line ", writer.ToString());
        Assert.NotEmpty(pdbs);
        Assert.All(pdbs, s => Assert.True(s.Disposed));
    }

    private sealed class DisposeTrackingStream(byte[] data) : MemoryStream(data, writable: false)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private const string VerbalAttributeClass = """
        .class public A extends [System.Runtime]System.Attribute
        {
          .method public specialname rtspecialname instance void .ctor() cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(bool a) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(int32 a) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(string a) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(int32 a, int32[] b) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(valuetype [System.Runtime]System.AttributeTargets a) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(valuetype [System.Runtime]System.AttributeTargets[] a) cil managed { ret }
        }
        """;

    // Blobs that verbal syntax cannot reproduce are shown as bytes.
    public static TheoryData<string, string> VerbalCustomAttributeFallbacks { get; } = new()
    {
        { "bool other than 0 or 1", "void A::.ctor(bool) = ( 01 00 02 00 00 )" },
        { "prolog other than 0x0001", "void A::.ctor(int32) = ( 02 00 05 00 00 00 00 00 )" },
        { "trailing data after the named arguments", "void A::.ctor() = ( 01 00 00 00 FF )" },
        { "invalid UTF-8 string", "void A::.ctor(string) = ( 01 00 01 FF 00 00 )" },
        { "array of an enum from another assembly", "void A::.ctor(valuetype [System.Runtime]System.AttributeTargets[]) = ( 01 00 01 00 00 00 04 00 00 00 00 00 )" },
        { "enum from another assembly of 3 bytes", "void A::.ctor(valuetype [System.Runtime]System.AttributeTargets) = ( 01 00 01 02 03 00 00 )" },
    };

    [Theory]
    [MemberData(nameof(VerbalCustomAttributeFallbacks))]
    public void VerbalCustomAttributeFallsBackToBytes(string name, string attribute)
    {
        _ = name;
        byte[] original = RoundTripTests.Assemble(Prolog + VerbalAttributeClass + $$"""
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance {{attribute}}
            }
            """);
        string il = RoundTripTests.Disassemble(original, new Options { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance });
        Assert.Contains(il.Split('\n'), l => l.Contains("A::.ctor") && l.Contains("= ( "));
        Assert.Equal(CustomAttributeValues(original), CustomAttributeValues(RoundTripTests.Assemble(il)));
    }

    // The size of an enum value of another assembly is inferred from the rest of the blob; a trailing empty array is
    // shown verbally.
    public static TheoryData<string, string, string> VerbalCustomAttributesFromBytes { get; } = new()
    {
        { "enum from another assembly of 2 bytes", "void A::.ctor(valuetype [System.Runtime]System.AttributeTargets) = ( 01 00 03 00 00 00 )", "int16(3)" },
        { "enum from another assembly of 8 bytes", "void A::.ctor(valuetype [System.Runtime]System.AttributeTargets) = ( 01 00 03 00 00 00 00 00 00 00 00 00 )", "int64(3)" },
        { "trailing empty array", "void A::.ctor(int32, int32[]) = ( 01 00 01 00 00 00 00 00 00 00 00 00 )", "int32[0]()" },
    };

    [Theory]
    [MemberData(nameof(VerbalCustomAttributesFromBytes))]
    public void VerbalCustomAttributeFromBytesRoundTrips(string name, string attribute, string expected)
    {
        _ = name;
        byte[] original = RoundTripTests.Assemble(Prolog + VerbalAttributeClass + $$"""
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance {{attribute}}
            }
            """);
        string il = RoundTripTests.Disassemble(original, new Options { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance });
        Assert.Contains(expected, il);
        Assert.DoesNotContain(il.Split('\n'), l => l.Contains("A::.ctor") && l.Contains("= ( "));
        Assert.Equal(CustomAttributeValues(original), CustomAttributeValues(RoundTripTests.Assemble(il)));
    }

    // /BYTES shows the EH clauses as stored in the image, in the small or the fat format, including the class token
    // field of a finally clause, which has no meaning.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShowBytesPrintsEHClausesAsStored(bool fat)
    {
        string handler = fat ? string.Concat(Enumerable.Repeat("nop\n", 300)) : "";
        byte[] image = RoundTripTests.Assemble(Prolog + $$"""
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void M() cil managed
              {
                .maxstack 1
                .try
                {
                  leave L
                }
                finally
                {
                  {{handler}}
                  endfinally
                }
              L:
                ret
              }
            }
            """);

        byte[] clause;
        using (PEReader pe = new(new MemoryStream(image)))
        {
            MetadataReader md = pe.GetMetadataReader();
            int body = FileOffset(pe, md.GetMethodDefinition(md.MethodDefinitions.Single()).RelativeVirtualAddress);
            Assert.Equal(3, image[body] & 3); // a fat header, which has the EH section
            int ehSection = (body + (image[body + 1] >> 4) * 4 + BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(body + 4)) + 3) & ~3;
            const byte FatFormat = 0x40;
            Assert.Equal(fat, (image[ehSection] & FatFormat) != 0);
            int clauseSize = fat ? 24 : 12;
            Span<byte> c = image.AsSpan(ehSection + 4, clauseSize);
            BinaryPrimitives.WriteUInt32LittleEndian(c.Slice(clauseSize - 4), 0x12345678);
            clause = c.ToArray();
        }

        string il = RoundTripTests.Disassemble(image, new Options { ShowBytes = true });
        Assert.Contains("// HEX: " + string.Join(" ", clause.Select(b => b.ToString("X2"))), il);
    }

    // The size of RVA field data: the size of a primitive type, the ClassLayout size of a value type, or else up to the
    // next label.
    [Theory]
    [InlineData("int64", " 01 02 03 04 05 06 07 08)")]
    [InlineData("valuetype S6", " 01 02 03 04 05 06)")]
    [InlineData("valuetype SNoSize", " 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10)")]
    public void FieldDataSizeFollowsTheFieldType(string type, string expected)
    {
        byte[] original = RoundTripTests.Assemble(Prolog + $$"""
            .class public explicit ansi sealed S6 extends [System.Runtime]System.ValueType
            {
              .size 6
              .field [0] public uint8 a
            }
            .class public sequential ansi sealed SNoSize extends [System.Runtime]System.ValueType
            {
              .field public int32 a
              .field public uint8 b
            }
            .class public auto ansi C extends [System.Runtime]System.Object
            {
              .field public static {{type}} F at D_1
              .field public static int32 G at D_2
            }
            .data D_1 = bytearray(01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10)
            .data D_2 = int32(0x11223344)
            """);
        string il = RoundTripTests.Disassemble(original);
        Assert.Contains(expected, il);
        RoundTripTests.Assemble(il);
    }

    // /HEADERS does not show the reserved loader flags.
    [Fact]
    public void HeadersDoNotShowLoaderFlags()
    {
        byte[] image = RoundTripTests.Assemble(Prolog);
        string il = RoundTripTests.Disassemble(image, new Options { MetadataDisassemblers = [new HeadersDisassembler()] });
        Assert.Contains("// Directories:", il);
        Assert.DoesNotContain("Loader flags", il, StringComparison.OrdinalIgnoreCase);
    }

    private const string MetadataAttributes = """
        .class public A extends [System.Runtime]System.Attribute
        {
          .method public specialname rtspecialname instance void .ctor(int32 a, string b) cil managed { ret }
          .method public specialname rtspecialname instance void .ctor(valuetype [System.Runtime]System.AttributeTargets a) cil managed { ret }
        }
        """;

    // /METADATA shows the custom attribute arguments decoded by CustomAttribute.DecodeValue.
    [Fact]
    public void MetadataDumpDecodesCustomAttributeArguments()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + MetadataAttributes + """
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance void A::.ctor(int32, string) = { int32(5) string('a') property int32 'P' = int32(7) }
            }
            """);
        string il = RoundTripTests.Disassemble(image, new Options { MetadataDisassemblers = [new MetaInfoDisassembler([])] });
        Assert.Contains("ctor args: (5, \"a\")", il);
        Assert.Contains("named args: (P = 7)", il);
    }

    // A custom attribute blob that CustomAttribute.DecodeValue cannot decode (the underlying type of an enum of another
    // assembly is not known) is reported, and the dump goes on.
    [Fact]
    public void MetadataDumpReportsAnUndecodableCustomAttribute()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + MetadataAttributes + """
            .class public C extends [System.Runtime]System.Object
            {
              .custom instance void A::.ctor(valuetype [System.Runtime]System.AttributeTargets) = ( 01 00 04 00 00 00 00 00 )
            }
            .class public D extends [System.Runtime]System.Object
            {
            }
            """);
        string il = RoundTripTests.Disassemble(image, new Options { MetadataDisassemblers = [new MetaInfoDisassembler([])] });
        Assert.Contains("ctor args: <can not decode: ", il);
        Assert.Contains("TypDefName: D ", il);
    }

    // Text with several newlines is printed as several lines at once: a name with newlines in the string heap dump does
    // not delay the following lines, so the last lines of the /METADATA dump are not lost.
    [Fact]
    public void MetadataDumpKeepsItsLastLines()
    {
        string name = string.Concat(Enumerable.Repeat("x\\n", 40));
        byte[] image = RoundTripTests.Assemble(Prolog + $$"""
            .class public '{{name}}' extends [System.Runtime]System.Object
            {
            }
            """);
        string il = RoundTripTests.Disassemble(image, new Options { MetadataDisassemblers = [new MetaInfoDisassembler(["HEAPS"])] });
        Assert.Contains("String Heap:", il);
        const string Separator = "// ===========================================================";
        Assert.Contains(Separator + "\n" + Separator + "\n", il);
    }

    // An array shape that cannot be read makes the signature an error; the rest of the class is still disassembled.
    [Fact]
    public void InvalidArrayShapeYieldsASignatureError()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + """
            .class public C extends [System.Runtime]System.Object
            {
              .field public static int32[0...2] F
              .field public static int32 G
            }
            """);

        using (PEReader pe = new(new MemoryStream(image)))
        {
            MetadataReader md = pe.GetMetadataReader();
            FieldDefinition f = md.FieldDefinitions.Select(md.GetFieldDefinition).Single(f => md.GetString(f.Name) == "F");
            byte[] sig = md.GetBlobBytes(f.Signature);
            Assert.Equal("0614080101030100", Convert.ToHexString(sig)); // FIELD ARRAY I4, rank 1, size 3, lower bound 0
            // The number of sizes, past the end of the blob.
            int numSizes = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(f.Signature) + 1 + 4;
            image[numSizes] = 0x7F;
        }

        string il = RoundTripTests.Disassemble(image);
        Assert.Contains("ERROR PARSING THE SIGNATURE", il);
        Assert.Contains(".field public static int32 G", il);
    }

    // An invalid token in the code is printed with its value.
    [Fact]
    public void InvalidTokensPrintTheirValue()
    {
        byte[] image = RoundTripTests.Assemble(Prolog + """
            .class public C extends [System.Runtime]System.Object
            {
              .method public static void Callee() cil managed { ret }
              .method public static void M() cil managed
              {
                ldnull
                calli void()
                call void C::Callee()
                ret
              }
            }
            """);

        using (PEReader pe = new(new MemoryStream(image)))
        {
            MetadataReader md = pe.GetMetadataReader();
            MethodDefinition m = md.MethodDefinitions.Select(md.GetMethodDefinition).Single(m => md.GetString(m.Name) == "M");
            int body = FileOffset(pe, m.RelativeVirtualAddress);
            int code = body + ((image[body] & 3) == 2 ? 1 : (image[body + 1] >> 4) * 4);
            Assert.Equal("14", Convert.ToHexString(image, code, 1));
            BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(code + 2), 0x11000099); // calli: no such StandAloneSig
            BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(code + 7), 0x06000099); // call: no such MethodDef
        }

        string il = RoundTripTests.Disassemble(image);
        Assert.Contains("0x11000099 // ERROR: invalid token", il);
        Assert.Contains("[ERROR: INVALID TOKEN 0x06000099]", il);
    }

    private static int FileOffset(PEReader pe, int rva)
    {
        SectionHeader section = pe.PEHeaders.SectionHeaders.Single(s => rva >= s.VirtualAddress && rva < s.VirtualAddress + s.VirtualSize);
        return rva - section.VirtualAddress + section.PointerToRawData;
    }

    private static byte[] AssembleWithWin32Resources(string source, byte[] res)
    {
        Microsoft.DotNet.ILAssembler.DocumentCompiler compiler = new();
        (System.Collections.Immutable.ImmutableArray<Microsoft.DotNet.ILAssembler.Diagnostic> diagnostics, Microsoft.DotNet.ILAssembler.CompilationResult? result) = compiler.Compile(
            new Microsoft.DotNet.ILAssembler.SourceText(source, "test.il"),
            _ => throw new InvalidOperationException("no includes"),
            path => path == "test.res" ? res : null,
            new Microsoft.DotNet.ILAssembler.Options { Dll = true, Deterministic = true, Win32ResourceFile = "test.res" });
        Assert.True(result is not null && diagnostics.All(d => d.Severity != Microsoft.DotNet.ILAssembler.DiagnosticSeverity.Error),
            "Assembly failed:\n" + string.Join("\n", diagnostics.Select(d => d.ToString())));
        BlobBuilder builder = new();
        result!.Serialize(builder);
        return builder.ToArray();
    }

    // The .res file that the resource extractor saves next to the output.
    private static byte[] ExtractWin32Resources(byte[] image)
    {
        Dictionary<string, MemoryStream> files = new();
        string output = Path.Combine("out", "test.il");
        Options options = new() { MetadataDisassemblers = [new ResourceExtractor(output, path => files[path] = new MemoryStream())] };
        RoundTripTests.Disassemble(image, options);
        return files[Path.Combine("out", "test.res")].ToArray();
    }

    private sealed class NoMetadataPEBuilder() : PEBuilder(PEHeaderBuilder.CreateLibraryHeader(), deterministicIdProvider: null)
    {
        protected override System.Collections.Immutable.ImmutableArray<Section> CreateSections()
            => [new Section(".text", SectionCharacteristics.ContainsCode | SectionCharacteristics.MemRead | SectionCharacteristics.MemExecute)];

        protected override PEDirectoriesBuilder GetDirectories() => new();

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            BlobBuilder b = new();
            b.WriteBytes(0xCC, 16);
            return b;
        }
    }

    private static string FieldData(byte[] image, int size)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        FieldDefinition f = md.FieldDefinitions.Select(md.GetFieldDefinition).Single(f => f.GetRelativeVirtualAddress() != 0);
        return Convert.ToHexString(pe.GetSectionData(f.GetRelativeVirtualAddress()).GetContent(0, size).AsSpan());
    }

    private static string[] CustomAttributeValues(byte[] image)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        return md.CustomAttributes.Select(h => Convert.ToHexString(md.GetBlobBytes(md.GetCustomAttribute(h).Value))).ToArray();
    }

    private static string[] ManifestResourceTargets(byte[] image)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        List<string> targets = new();
        foreach (ManifestResourceHandle h in md.ManifestResources)
        {
            ManifestResource r = md.GetManifestResource(h);
            AssemblyReference a = md.GetAssemblyReference((AssemblyReferenceHandle)r.Implementation);
            targets.Add($"{md.GetString(r.Name)} -> {md.GetString(a.Name)} {a.Version}");
        }

        return targets.ToArray();
    }

    private static string[] ExportedTypeTargets(byte[] image)
    {
        using PEReader pe = new(new MemoryStream(image));
        MetadataReader md = pe.GetMetadataReader();
        List<string> targets = new();
        foreach (ExportedTypeHandle h in md.ExportedTypes)
        {
            ExportedType t = md.GetExportedType(h);
            AssemblyReference r = md.GetAssemblyReference((AssemblyReferenceHandle)t.Implementation);
            targets.Add($"{md.GetString(t.Namespace)}.{md.GetString(t.Name)} -> {md.GetString(r.Name)} {r.Version}");
        }

        return targets.ToArray();
    }
}
