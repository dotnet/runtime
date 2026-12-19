// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ModuleTests
{
    [Fact]
    public void NetModule()
    {
        var image = new TestImage("test", addAssembly: false, moduleName: "test.netmodule");
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .module test.netmodule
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
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void QuotedModuleName() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module 'my module.dll'
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage("test", moduleName: "my module.dll").Build());

    [Fact]
    public void ModuleCustomAttribute()
    {
        var image = new TestImage();
        image.AddAttribute(EntityHandle.ModuleDefinition, image.AttributeConstructor("N", "A"));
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
            .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ModuleReferences()
    {
        var image = new TestImage();
        image.Metadata.AddModuleReference(image.String("a.netmodule"));
        image.Metadata.AddModuleReference(image.String("b.netmodule"));
        image.Metadata.AddAssemblyFile(image.String("a.netmodule"), image.Blob(0xAB, 0xCD), containsMetadata: true);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .module extern a.netmodule
            .module extern b.netmodule
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file a.netmodule
                .hash = (AB CD ) 
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Required32Bit() => Disassembly.Verify("""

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
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(flags: CorFlags.ILOnly | CorFlags.Requires32Bit));

    [Fact]
    public void Prefers32Bit() => Disassembly.Verify("""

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
        .corflags 0x00020003    //  ILONLY 32BITPREFERRED

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        new TestImage().Build(flags: CorFlags.ILOnly | CorFlags.Requires32Bit | CorFlags.Prefers32Bit));

    [Fact]
    public void StrongNameSigned() => Disassembly.Verify("""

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
        .corflags 0x00000009    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(flags: CorFlags.ILOnly | CorFlags.StrongNameSigned));

    [Fact]
    public void NotILOnly() => Disassembly.Verify("""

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
        .corflags 0x00000000

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(flags: 0));

    [Fact]
    public void Pe64() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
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

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(header: new PEHeaderBuilder(
        machine: Machine.Amd64,
        imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll | Characteristics.LargeAddressAware)));

    [Fact]
    public void ImageLayout() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x10000000
        .file alignment 0x00001000
        .stackreserve 0x00200000
        .subsystem 0x0002       // WINDOWS_GUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(header: new PEHeaderBuilder(
        imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll,
        fileAlignment: 0x1000,
        imageBase: 0x10000000,
        sizeOfStackReserve: 0x200000,
        subsystem: Subsystem.WindowsGui)));

    [Fact]
    public void ExecutableEntryPoint()
    {
        var image = new TestImage();
        image.AddType("N", "Program", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle main = image.AddStaticMethod("Main", il => il.OpCode(ILOpCode.Ret));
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

            .class public auto ansi N.Program
                   extends [System.Runtime]System.Object
            {
              .method public hidebysig static void  Main() cil managed
              {
                .entrypoint
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method Program::Main

            } // end of class N.Program


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(entryPoint: main, header: new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage)));
    }
}
