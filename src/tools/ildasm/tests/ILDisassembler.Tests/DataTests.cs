// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class DataTests
{
    /// <summary>Adds a static field mapped to data at the current end of the mapped field data, which gets the bytes.</summary>
    private static FieldDefinitionHandle AddDataField(TestImage image, string name, Action<SignatureTypeEncoder> type, params byte[] data)
    {
        FieldDefinitionHandle field = image.AddField(name, FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, type);
        image.Metadata.AddFieldRelativeVirtualAddress(field, image.MappedFieldData.Count);
        image.MappedFieldData.WriteBytes(data);
        return field;
    }

    [Fact]
    public void Int32Field()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "F", t => t.Int32(), new byte[] { 0x01, 0x02, 0x03, 0x04 });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static int32 F at I_000022A8
            } // end of class N.C


            // =============================================================

            .data cil I_000022A8 = bytearray (
                             01 02 03 04) 
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void PrimitiveSizes()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "Bool", t => t.Boolean(), new byte[] { 0x01 });
        AddDataField(image, "Char", t => t.Char(), new byte[] { 0x41, 0x00 });
        AddDataField(image, "Int64", t => t.Int64(), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        AddDataField(image, "Single", t => t.Single(), new byte[] { 0x00, 0x00, 0x80, 0x3F });
        AddDataField(image, "Pointer", t => t.Pointer().Int32(), new byte[] { 0x10, 0x20, 0x30, 0x40 });
        AddDataField(image, "IntPtr", t => t.IntPtr(), new byte[] { 0x50, 0x60, 0x70, 0x7F });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static bool Bool at I_00002318
              .field public static char Char at I_00002319
              .field public static int64 Int64 at I_0000231B
              .field public static float32 Single at I_00002323
              .field public static int32* Pointer at I_00002327
              .field public static native int IntPtr at I_0000232B
            } // end of class N.C


            // =============================================================

            .data cil I_00002318 = bytearray (
                             01) 
            .data cil I_00002319 = bytearray (
                             41 00)                                           // A.
            .data cil I_0000231B = bytearray (
                             01 02 03 04 05 06 07 08) 
            .data cil I_00002323 = bytearray (
                             00 00 80 3F)                                     // ...?
            .data cil I_00002327 = bytearray (
                             10 20 30 40)                                     // . 0@
            .data cil I_0000232B = bytearray (
                             50 60 70 7F)                                     // P`p.
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ModifiedType()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "F", t =>
        {
            t.CustomModifiers().AddModifier(image.CoreType("System.Runtime.CompilerServices", "IsVolatile"), isOptional: false);
            t.Int16();
        }, new byte[] { 0x34, 0x12 });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static int16 modreq([System.Runtime]System.Runtime.CompilerServices.IsVolatile) F at I_000022E0
            } // end of class N.C


            // =============================================================

            .data cil I_000022E0 = bytearray (
                             34 12)                                           // 4.
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ValueTypeWithClassLayout()
    {
        var image = new TestImage();
        TypeDefinitionHandle s = image.AddType("N", "S", TypeAttributes.NotPublic | TypeAttributes.ExplicitLayout | TypeAttributes.Sealed, image.ValueType);
        image.Metadata.AddTypeLayout(s, 1, 6);
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "F", t => t.Type(s, isValueType: true), System.Text.Encoding.ASCII.GetBytes("Hello!"));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class private explicit ansi sealed N.S
                   extends [System.Runtime]System.ValueType
            {
              .pack 1
              .size 6
            } // end of class N.S

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static valuetype N.S F at I_000022D8
            } // end of class N.C


            // =============================================================

            .data cil I_000022D8 = bytearray (
                             48 65 6C 6C 6F 21)                               // Hello!
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ValueTypeWithoutClassLayout()
    {
        var image = new TestImage();
        TypeDefinitionHandle s = image.AddType("N", "S", TypeAttributes.NotPublic | TypeAttributes.SequentialLayout | TypeAttributes.Sealed, image.ValueType);
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "F", t => t.Type(s, isValueType: true), new byte[] { 0xAA, 0xBB, 0xCC });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class private sequential ansi sealed N.S
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.S

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static valuetype N.S F at I_000022C8
            } // end of class N.C


            // =============================================================

            .data cil I_000022C8 = bytearray (
                             AA BB CC) 
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void LongDataWrapsEverySixteenBytes()
    {
        var image = new TestImage();
        TypeDefinitionHandle s = image.AddType("N", "S", TypeAttributes.NotPublic | TypeAttributes.ExplicitLayout | TypeAttributes.Sealed, image.ValueType);
        image.Metadata.AddTypeLayout(s, 1, 40);
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AddDataField(image, "F", t => t.Type(s, isValueType: true), System.Text.Encoding.ASCII.GetBytes("The quick brown fox jumps over the lazy"));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class private explicit ansi sealed N.S
                   extends [System.Runtime]System.ValueType
            {
              .pack 1
              .size 40
            } // end of class N.S

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static valuetype N.S F at I_000022D8
            } // end of class N.C


            // =============================================================

            .data cil I_000022D8 = bytearray (
                             54 68 65 20 71 75 69 63 6B 20 62 72 6F 77 6E 20  // The quick brown 
                             66 6F 78 20 6A 75 6D 70 73 20 6F 76 65 72 20 74  // fox jumps over t
                             68 65 20 6C 61 7A 79)                            // he lazy
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void FieldsSharingData()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        FieldDefinitionHandle a = image.AddField("A", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, t => t.Int16());
        FieldDefinitionHandle b = image.AddField("B", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, t => t.Int32());
        image.Metadata.AddFieldRelativeVirtualAddress(a, 0);
        image.Metadata.AddFieldRelativeVirtualAddress(b, 0);
        image.MappedFieldData.WriteBytes(new byte[] { 0x11, 0x22, 0x33, 0x44 });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static int16 A at I_000022B8
              .field public static int32 B at I_000022B8
            } // end of class N.C


            // =============================================================

            .data cil I_000022B8 = bytearray (
                             11 22 33 44)                                     // ."3D
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void GapBeforeAlignedData()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        FieldDefinitionHandle a = image.AddField("A", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, t => t.Byte());
        FieldDefinitionHandle b = image.AddField("B", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, t => t.Int64());
        image.Metadata.AddFieldRelativeVirtualAddress(a, 0);
        image.Metadata.AddFieldRelativeVirtualAddress(b, 8);
        image.MappedFieldData.WriteBytes(new byte[] { 0x7F, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static uint8 A at I_000022B8
              .field public static int64 B at I_000022C0
            } // end of class N.C


            // =============================================================

            .data cil I_000022B8 = bytearray (
                             7F) 
            .data cil I_000022B9 = int8[7]
            .data cil I_000022C0 = bytearray (
                             01 02 03 04 05 06 07 08) 
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void RvaOutsideSections()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        FieldDefinitionHandle f = AddDataField(image, "F", t => t.Int32(), new byte[] { 0, 0, 0, 0 });
        byte[] bytes = image.Build();
        using (var reader = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes)))
        {
            MetadataReader md = reader.GetMetadataReader();
            int tableOffset = md.GetTableMetadataOffset(TableIndex.FieldRva) + reader.PEHeaders.MetadataStartOffset;
            Assert.Equal(md.GetFieldDefinition(f).GetRelativeVirtualAddress(), System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(tableOffset)));
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(tableOffset), 0x7FFF0000);
        }

        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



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
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static int32 F at 0x7FFF0000 /* WARNING: rogue pointer! (size 0x00000004) */
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, bytes);
    }
}
