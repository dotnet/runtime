// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class EventTests
{
    private static MethodDefinitionHandle Accessor(TestImage image, string name, EntityHandle handlerType) =>
        image.AddMethod(name, MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Type(handlerType, false))),
            il => il.OpCode(ILOpCode.Ret));

    [Fact]
    public void AddAndRemove()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle handler = image.CoreType("System", "EventHandler");
        MethodDefinitionHandle add = Accessor(image, "add_E", handler);
        MethodDefinitionHandle remove = Accessor(image, "remove_E", handler);
        EventDefinitionHandle e = image.Metadata.AddEvent(0, image.String("E"), handler);
        image.Metadata.AddEventMap(type, e);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Adder, add);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Remover, remove);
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
              .method public hidebysig specialname instance void 
                      add_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::add_E

              .method public hidebysig specialname instance void 
                      remove_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::remove_E

              .event [System.Runtime]System.EventHandler E
              {
                .addon instance void N.C::add_E(class [System.Runtime]System.EventHandler)
                .removeon instance void N.C::remove_E(class [System.Runtime]System.EventHandler)
              } // end of event C::E
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void FireAndOther()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle handler = image.CoreType("System", "EventHandler");
        MethodDefinitionHandle fire = Accessor(image, "raise_E", handler);
        MethodDefinitionHandle other = Accessor(image, "other_E", handler);
        EventDefinitionHandle e = image.Metadata.AddEvent(EventAttributes.SpecialName | EventAttributes.RTSpecialName, image.String("E"), handler);
        image.Metadata.AddEventMap(type, e);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Raiser, fire);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Other, other);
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
              .method public hidebysig specialname instance void 
                      raise_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::raise_E

              .method public hidebysig specialname instance void 
                      other_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::other_E

              .event specialname rtspecialname [System.Runtime]System.EventHandler E
              {
                .fire instance void N.C::raise_E(class [System.Runtime]System.EventHandler)
                .other instance void N.C::other_E(class [System.Runtime]System.EventHandler)
              } // end of event C::E
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void EventTypeDefinedInModule()
    {
        var image = new TestImage();
        TypeDefinitionHandle d = image.AddType("N", "D", TypeAttributes.Public | TypeAttributes.Sealed, image.CoreType("System", "MulticastDelegate"));
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle add = Accessor(image, "add_E", d);
        EventDefinitionHandle e = image.Metadata.AddEvent(0, image.String("E"), d);
        image.Metadata.AddEventMap(type, e);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Adder, add);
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

            .class public auto ansi sealed N.D
                   extends [System.Runtime]System.MulticastDelegate
            {
            } // end of class N.D

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public hidebysig specialname instance void 
                      add_E(class N.D A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::add_E

              .event N.D E
              {
                .addon instance void N.C::add_E(class N.D)
              } // end of event C::E
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void EventCustomAttribute()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle handler = image.CoreType("System", "EventHandler");
        MethodDefinitionHandle add = Accessor(image, "add_E", handler);
        EventDefinitionHandle e = image.Metadata.AddEvent(0, image.String("E"), handler);
        image.Metadata.AddEventMap(type, e);
        image.Metadata.AddMethodSemantics(e, MethodSemanticsAttributes.Adder, add);
        image.AddAttribute(e, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
              .method public hidebysig specialname instance void 
                      add_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::add_E

              .event [System.Runtime]System.EventHandler E
              {
                .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
                .addon instance void N.C::add_E(class [System.Runtime]System.EventHandler)
              } // end of event C::E
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
