// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class SecurityTests
{
    private static Options Verbal => new() { PermissionSetDisassembler = VerbalCustomAttributeDisassembler.Instance };

    private static byte[] Secured(DeclarativeSecurityAction action, byte[] permissionSet)
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.HasSecurity, image.ObjectType);
        image.Metadata.AddDeclarativeSecurityAttribute(type, action, image.Blob(permissionSet));
        return image.Build();
    }

    /// <summary>A binary permission set with N.Permission and N.Other, each with a string field and a boolean property.</summary>
    private static byte[] BinaryPermissionSet()
    {
        var set = new BlobBuilder();
        set.WriteByte((byte)'.');
        set.WriteCompressedInteger(2);
        foreach (string name in new[] { "N.Permission, N", "N.Other" })
        {
            var named = new BlobBuilder();
            named.WriteCompressedInteger(2);
            named.WriteByte((byte)CustomAttributeNamedArgumentKind.Field);
            named.WriteByte((byte)SerializationTypeCode.String);
            named.WriteSerializedString("Label");
            named.WriteSerializedString("text");
            named.WriteByte((byte)CustomAttributeNamedArgumentKind.Property);
            named.WriteByte((byte)SerializationTypeCode.Boolean);
            named.WriteSerializedString("Enabled");
            named.WriteBoolean(true);
            set.WriteSerializedString(name);
            set.WriteCompressedInteger(named.Count);
            set.LinkSuffix(named);
        }

        return set.ToArray();
    }

    [Fact]
    public void BinaryPermissionSetAsBytes() => Disassembly.Verify("""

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
          .permissionset demand
                    bytearray (2E 02 0F 4E 2E 50 65 72 6D 69 73 73 69 6F 6E 2C   // ...N.Permission,
                               20 4E 19 02 53 0E 05 4C 61 62 65 6C 04 74 65 78   //  N..S..Label.tex
                               74 54 02 07 45 6E 61 62 6C 65 64 01 07 4E 2E 4F   // tT..Enabled..N.O
                               74 68 65 72 19 02 53 0E 05 4C 61 62 65 6C 04 74   // ther..S..Label.t
                               65 78 74 54 02 07 45 6E 61 62 6C 65 64 01 )       // extT..Enabled.
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Secured(DeclarativeSecurityAction.Demand, BinaryPermissionSet()),
        new Options { PermissionSetDisassembler = ByteArrayCustomAttributeDisassembler.Instance });

    [Fact]
    public void BinaryPermissionSetVerbal() => Disassembly.Verify("""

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
          .permissionset demand
                     = {class 'N.Permission, N' = {field string 'Label' = string('text')
        property bool 'Enabled' = bool(true)},
                        class 'N.Other' = {field string 'Label' = string('text')
        property bool 'Enabled' = bool(true)}}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Secured(DeclarativeSecurityAction.Demand, BinaryPermissionSet()), Verbal);

    [Fact]
    public void XmlPermissionSet() => Disassembly.Verify("""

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
          .permissionset assert
                    bytearray (3C 00 50 00 65 00 72 00 6D 00 69 00 73 00 73 00   // <.P.e.r.m.i.s.s.
                               69 00 6F 00 6E 00 53 00 65 00 74 00 2F 00 3E 00 ) // i.o.n.S.e.t./.>.
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Secured(DeclarativeSecurityAction.Assert, System.Text.Encoding.Unicode.GetBytes("<PermissionSet/>")), Verbal);

    [Fact]
    public void EmptyPermissionSet() => Disassembly.Verify("""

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
          .permissionset deny = ()
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Secured(DeclarativeSecurityAction.Deny, []), Verbal);

    [Fact]
    public void TruncatedPermissionSet() => Disassembly.Verify("""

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
          .permissionset demand
                    bytearray (2E 01 )                                           // ..
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Secured(DeclarativeSecurityAction.Demand, [(byte)'.', 1]), Verbal);

    [Fact]
    public void PermissionWithoutProperties() => Disassembly.Verify("""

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
          .permissionset demand
                     = {class 'P' = {}}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Secured(DeclarativeSecurityAction.Demand, [(byte)'.', 1, 1, (byte)'P', 1, 0]), Verbal);

    [Fact]
    public void Actions()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.HasSecurity, image.ObjectType);
        DeclarativeSecurityAction[] actions =
        [
            DeclarativeSecurityAction.Demand,
            DeclarativeSecurityAction.Assert,
            DeclarativeSecurityAction.Deny,
            DeclarativeSecurityAction.PermitOnly,
            DeclarativeSecurityAction.LinkDemand,
            DeclarativeSecurityAction.InheritanceDemand,
            DeclarativeSecurityAction.RequestMinimum,
            DeclarativeSecurityAction.RequestOptional,
            DeclarativeSecurityAction.RequestRefuse,
            (DeclarativeSecurityAction)1,
            (DeclarativeSecurityAction)13,
            (DeclarativeSecurityAction)14,
            (DeclarativeSecurityAction)15,
            (DeclarativeSecurityAction)16,
            (DeclarativeSecurityAction)17,
            (DeclarativeSecurityAction)18,
            (DeclarativeSecurityAction)0x40,
        ];
        foreach (DeclarativeSecurityAction action in actions)
        {
            image.Metadata.AddDeclarativeSecurityAttribute(type, action, image.Blob(new byte[] { 0x3C, 0x00 }));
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
              .permissionset demand
                        bytearray (3C 00 )                                           // <.
              .permissionset assert
                        bytearray (3C 00 )                                           // <.
              .permissionset deny
                        bytearray (3C 00 )                                           // <.
              .permissionset permitonly
                        bytearray (3C 00 )                                           // <.
              .permissionset linkcheck
                        bytearray (3C 00 )                                           // <.
              .permissionset inheritcheck
                        bytearray (3C 00 )                                           // <.
              .permissionset reqmin
                        bytearray (3C 00 )                                           // <.
              .permissionset reqopt
                        bytearray (3C 00 )                                           // <.
              .permissionset reqrefuse
                        bytearray (3C 00 )                                           // <.
              .permissionset request
                        bytearray (3C 00 )                                           // <.
              .permissionset noncasdemand
                        bytearray (3C 00 )                                           // <.
              .permissionset noncaslinkdemand
                        bytearray (3C 00 )                                           // <.
              .permissionset noncasinheritance
                        bytearray (3C 00 )                                           // <.
              .permissionset <UNKNOWN_ACTION>
                        bytearray (3C 00 )                                           // <.
              .permissionset <UNKNOWN_ACTION>
                        bytearray (3C 00 )                                           // <.
              .permissionset <UNKNOWN_ACTION>
                        bytearray (3C 00 )                                           // <.
              .permissionset <UNKNOWN_ACTION>
                        bytearray (3C 00 )                                           // <.
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void OnAssemblyAndMethod()
    {
        var image = new TestImage();
        image.Metadata.AddDeclarativeSecurityAttribute(EntityHandle.AssemblyDefinition, DeclarativeSecurityAction.RequestMinimum, image.Blob(BinaryPermissionSet()));
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HasSecurity,
            TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        image.Metadata.AddDeclarativeSecurityAttribute(method, DeclarativeSecurityAction.LinkDemand, image.Blob(BinaryPermissionSet()));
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
              .permissionset reqmin
                         = {class 'N.Permission, N' = {field string 'Label' = string('text')
            property bool 'Enabled' = bool(true)},
                            class 'N.Other' = {field string 'Label' = string('text')
            property bool 'Enabled' = bool(true)}}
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
              .method public static void  M() cil managed
              {
                .permissionset linkcheck
                           = {class 'N.Permission, N' = {field string 'Label' = string('text')
            property bool 'Enabled' = bool(true)},
                              class 'N.Other' = {field string 'Label' = string('text')
            property bool 'Enabled' = bool(true)}}
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), Verbal);
    }
}
