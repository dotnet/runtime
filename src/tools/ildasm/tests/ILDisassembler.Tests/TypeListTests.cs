// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class TypeListTests
{
    private static readonly Options s_typeList = new() { MetadataDisassemblers = [new TypeListDisassembler()] };

    [Fact]
    public void NoClasses() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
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

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(), s_typeList);

    [Fact]
    public void Classes()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "Outer", TypeAttributes.Public, image.ObjectType);
        image.AddType("", "Global", TypeAttributes.NotPublic, image.ObjectType);
        image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        image.Metadata.AddNestedType(image.AddType("", "Inner", TypeAttributes.NestedPublic, image.ObjectType), outer);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}




            .typelist 
            {
              N.Outer
              Global
              N.I
              N.Outer/Inner
            }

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

            .class public auto ansi N.Outer
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public Inner
                     extends [System.Runtime]System.Object
              {
              } // end of class Inner

            } // end of class N.Outer

            .class private auto ansi Global
                   extends [System.Runtime]System.Object
            {
            } // end of class Global

            .class interface public abstract auto ansi N.I
            {
            } // end of class N.I


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_typeList);
    }
}
