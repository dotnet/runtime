// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

/// <summary>
/// Builds an image with two methods called through a v-table fixup with two slots and exported (one by name, one by
/// ordinal only). The fixup and export tables are written into a section reserved as the native resources.
/// </summary>
internal static class FixupImage
{
    private sealed class ReservedSection : ResourceSectionBuilder
    {
        protected override void Serialize(BlobBuilder builder, SectionLocation location) => builder.WriteBytes(0, 224);
    }

    public static byte[] Build(bool pe64, string mutation = "")
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("First", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        image.AddMethod("Second", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        byte[] bytes = image.Build(flags: pe64 ? CorFlags.ILOnly : CorFlags.ILOnly | CorFlags.Requires32Bit,
            header: new PEHeaderBuilder(machine: pe64 ? Machine.Amd64 : Machine.I386, imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll),
            nativeResources: new ReservedSection());
        using var pe = new PEReader(new MemoryStream(bytes));
        SectionHeader section = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".rsrc");
        int start = section.PointerToRawData;
        uint rva = (uint)section.VirtualAddress;
        void U32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(start + offset), value);
        void U16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(start + offset), value);

        // IMAGE_COR_VTABLEFIXUP: RVA, count, type (32 or 64 bit | from unmanaged | retain app domain | call most derived).
        U32(0, mutation == "rogue-slot" ? 0x7FFFFFF0u : rva + 16);
        U16(4, 2);
        U16(6, pe64 ? (ushort)0x1E : (ushort)0x1D);
        U32(16, mutation switch
        {
            "invalid-token" => 0x06FFFFFFu,
            "wrong-kind" => 0x02000002u,
            _ => 0x06000001u,
        });
        U32(pe64 ? 24 : 20, 0x06000002u);

        // IMAGE_EXPORT_DIRECTORY with two functions (ordinal base 7), one of them named.
        const int Export = 64;
        U32(Export + 16, 7);
        U32(Export + 20, 2);
        U32(Export + 24, 1);
        U32(Export + 28, mutation == "broken-export" ? rva + 223 : rva + 112);
        U32(Export + 32, rva + 120);
        U32(Export + 36, rva + 124);
        U32(112, rva + 144);
        U32(116, rva + 160);
        U32(120, rva + 176);
        U16(124, 0);

        // The export stubs jump through the v-table slots.
        for (int i = 0; i < 2; i++)
        {
            int stub = 144 + (i * 16);
            bytes[start + stub] = 0xFF;
            bytes[start + stub + 1] = 0x25;
            ulong address = pe.PEHeaders.PEHeader!.ImageBase + rva + 16 + (uint)(i * (pe64 ? 8 : 4));
            if (pe64)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(start + stub + 2), address);
            }
            else
            {
                U32(stub + 2, checked((uint)address));
            }
        }

        "Exported\0"u8.CopyTo(bytes.AsSpan(start + 176));

        int fixups = pe.PEHeaders.CorHeaderStartOffset + 48;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(fixups), mutation switch
        {
            "rogue-directory" => 0x7FFFFFF0u,
            "short-directory" => rva + 220,
            _ => rva,
        });
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(fixups + 4), 8);
        int exports = pe.PEHeaders.PEHeaderStartOffset + (pe64 ? 112 : 96);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(exports), rva + Export);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(exports + 4), 40);
        return bytes;
    }
}

public class VTableTests
{
    [Fact]
    public void Pe32() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001d
        //         [0x0000]            (0x06000001)
        //         [0x0001]            (0x06000002)


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 06000001 06000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .vtentry 1 : 1
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         01 00 00 06 02 00 00 06) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false));

    [Fact]
    public void Pe64() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001e
        //         [0x0000]            (0x         6000001)
        //         [0x0001]            (0x         6000002)


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x0000000000400000
        .file alignment 0x00000200
        .stackreserve 0x0000000000100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY
        .vtfixup [2] int64 fromunmanaged callmostderived retainappdomain at D_00004010 // 0000000006000001 0000000006000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .vtentry 1 : 1
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         01 00 00 06 00 00 00 00 02 00 00 06 00 00 00 00) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: true));

    [Fact]
    public void ShowTokens() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001d
        //         [0x0000]            (0x06000001)
        //         [0x0001]            (0x06000002)


        // Metadata version: v4.0.30319
        .assembly extern /*23000001*/ System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly /*20000001*/ test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 06000001 06000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class /*02000002*/ public auto ansi N.C
               extends [System.Runtime/*23000001*/]System.Object/*01000001*/
        {
          .method /*06000001*/ public static void 
                  First() cil managed
          {
            .vtentry 1 : 1
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method /*06000002*/ public static void 
                  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         01 00 00 06 02 00 00 06) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false), new Options { ShowTokens = true });

    [Fact]
    public void SlotWithInvalidToken() => Disassembly.VerifyErrors("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001d
        //         [0x0000]            (0x06ffffff)
        //         [0x0001]            (0x06000002)


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 06FFFFFF 06000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         FF FF FF 06 02 00 00 06) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, """
        error :  invalid token (06ffffff)

        """, FixupImage.Build(pe64: false, "invalid-token"), succeeds: true);

    [Fact]
    public void SlotWithTypeToken() => Disassembly.VerifyErrors("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001d
        //         [0x0000]            (0x02000002)
        //         [0x0001]            (0x06000002)


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 02000002 06000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         02 00 00 02 02 00 00 06) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, """
        error : unexpected token type, expected 06, got 02

        """, FixupImage.Build(pe64: false, "wrong-kind"), succeeds: true);

    [Fact]
    public void SlotsOutsideImage() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x7ffffff0
        //       Count:             0x0002
        //       Type:              0x001d
        // Bogus RVA for entry.


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at 0x7FFFFFF0 /* WARNING: rogue pointer! (size 0x00000008) */ // Bogus RVA for entry.


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false, "rogue-slot"));

    [Fact]
    public void DirectoryOutsideImage() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        // Failed to get vtable fix-up table.


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false, "rogue-directory"));

    [Fact]
    public void DirectoryCutShort() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        // Failed to get vtable fix-up table.


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [0] at 0x00000000 /* WARNING: rogue pointer! (size 0x00000000) */ // Bogus RVA for entry.


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false, "short-directory"));

    [Fact]
    public void ExportAddressTableOutsideSection() => Disassembly.VerifyErrors("""

        //  .NET IL Disassembler.  Version {VERSION}


        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001d
        //         [0x0000]            (0x06000001)
        //         [0x0001]            (0x06000002)


        // Metadata version: v4.0.30319
        .assembly extern System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 06000001 06000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .vtentry 1 : 1
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         01 00 00 06 02 00 00 06) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, """
        // ERROR READING EXPORT ADDRESS TABLE

        """, FixupImage.Build(pe64: false, "broken-export"), succeeds: true);
}
