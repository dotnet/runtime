// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class PropertyTests
{
    private static BlobBuilder Int32PropertySignature(bool isInstance = true, int indexParameters = 0) =>
        TestImage.Signature(e => e.PropertySignature(isInstanceProperty: isInstance).Parameters(indexParameters, r => r.Type().Int32(), p =>
        {
            for (int i = 0; i < indexParameters; i++)
            {
                p.AddParameter().Type().String();
            }
        }));

    private static MethodDefinitionHandle Getter(TestImage image, string name, bool isInstance = true) =>
        image.AddMethod(name, MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig | (isInstance ? 0 : MethodAttributes.Static),
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: isInstance).Parameters(0, r => r.Type().Int32(), p => { })),
            il => { il.LoadConstantI4(0); il.OpCode(ILOpCode.Ret); });

    private static MethodDefinitionHandle Setter(TestImage image, string name) =>
        image.AddMethod(name, MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())),
            il => il.OpCode(ILOpCode.Ret));

    [Fact]
    public void GetterAndSetter()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle get = Getter(image, "get_P");
        MethodDefinitionHandle set = Setter(image, "set_P");
        PropertyDefinitionHandle property = image.Metadata.AddProperty(0, image.String("P"), image.Blob(Int32PropertySignature()));
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, get);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Setter, set);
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
              .method public hidebysig specialname instance int32 
                      get_P() cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::get_P

              .method public hidebysig specialname instance void 
                      set_P(int32 A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::set_P

              .property instance callconv(8) int32 P()
              {
                .get instance int32 N.C::get_P()
                .set instance void N.C::set_P(int32)
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void StaticProperty()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle get = Getter(image, "get_P", isInstance: false);
        PropertyDefinitionHandle property = image.Metadata.AddProperty(0, image.String("P"), image.Blob(Int32PropertySignature(isInstance: false)));
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, get);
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
              .method public hidebysig specialname static 
                      int32  get_P() cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::get_P

              .property callconv(8) int32 P()
              {
                .get int32 N.C::get_P()
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Indexer()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle get = image.AddMethod("get_Item", MethodAttributes.Public | MethodAttributes.SpecialName,
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Type().Int32(), p => p.AddParameter().Type().String())),
            il => { il.LoadConstantI4(0); il.OpCode(ILOpCode.Ret); });
        PropertyDefinitionHandle property = image.Metadata.AddProperty(0, image.String("Item"), image.Blob(Int32PropertySignature(indexParameters: 1)));
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, get);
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
              .method public specialname instance int32 
                      get_Item(string A_1) cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::get_Item

              .property instance callconv(8) int32 Item(string)
              {
                .get instance int32 N.C::get_Item(string)
              } // end of property C::Item
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void FlagsDefaultAndOtherAccessor()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle other = Getter(image, "other_P");
        PropertyDefinitionHandle property = image.Metadata.AddProperty(
            PropertyAttributes.SpecialName | PropertyAttributes.RTSpecialName | PropertyAttributes.HasDefault, image.String("P"), image.Blob(Int32PropertySignature()));
        image.Metadata.AddConstant(property, 7);
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Other, other);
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
              .method public hidebysig specialname instance int32 
                      other_P() cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::other_P

              .property specialname rtspecialname instance callconv(8) int32
                      P() = int32(0x00000007)
              {
                .other instance int32 N.C::other_P()
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void PropertyCustomAttribute()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle get = Getter(image, "get_P");
        PropertyDefinitionHandle property = image.Metadata.AddProperty(0, image.String("P"), image.Blob(Int32PropertySignature()));
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, get);
        image.AddAttribute(property, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
              .method public hidebysig specialname instance int32 
                      get_P() cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::get_P

              .property instance callconv(8) int32 P()
              {
                .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
                .get instance int32 N.C::get_P()
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
