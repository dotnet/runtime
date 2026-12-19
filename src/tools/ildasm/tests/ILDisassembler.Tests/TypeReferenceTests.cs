// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class TypeReferenceTests
{
    /// <summary>The image of a static field N.C::F of the type reference.</summary>
    private static byte[] FieldOf(Func<TestImage, EntityHandle> type)
    {
        var image = new TestImage();
        EntityHandle reference = type(image);
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddField("F", FieldAttributes.Public | FieldAttributes.Static, t => t.Type(reference, isValueType: false));
        return image.Build();
    }

    [Fact]
    public void InAssemblyReference() => Disassembly.Verify("""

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
          .field public static class [System.Runtime]System.String F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        FieldOf(image => image.CoreType("System", "String")));

    [Fact]
    public void WithoutNamespace() => Disassembly.Verify("""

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
          .field public static class [System.Runtime]Global F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        FieldOf(image => image.Metadata.AddTypeReference(image.CoreLibrary, default, image.String("Global"))));

    [Fact]
    public void Nested() => Disassembly.Verify("""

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
          .field public static class [System.Runtime]N.Outer/Middle/Inner F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FieldOf(image =>
    {
        TypeReferenceHandle outer = image.CoreType("N", "Outer");
        TypeReferenceHandle middle = image.Metadata.AddTypeReference(outer, default, image.String("Middle"));
        return image.Metadata.AddTypeReference(middle, default, image.String("Inner"));
    }));

    [Fact]
    public void InModuleReference() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .module extern other.netmodule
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
          .field public static class [.module other.netmodule]N.D F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FieldOf(image =>
    {
        ModuleReferenceHandle module = image.Metadata.AddModuleReference(image.String("other.netmodule"));
        return image.Metadata.AddTypeReference(module, image.String("N"), image.String("D"));
    }));

    [Fact]
    public void InThisModule() => Disassembly.Verify("""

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
          .field public static class N.Self F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        FieldOf(image => image.Metadata.AddTypeReference(EntityHandle.ModuleDefinition, image.String("N"), image.String("Self"))));

    [Fact]
    public void WithoutResolutionScope() => Disassembly.Verify("""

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
          .field public static class [*]N.Exported F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        FieldOf(image => image.Metadata.AddTypeReference(default, image.String("N"), image.String("Exported"))));

    [Fact]
    public void NamesThatNeedQuotes() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly extern 'other-lib'
        {
          .ver 1:0:0:0
        }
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
          .field public static class ['other-lib']'My.Name space'.'class' F
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FieldOf(image =>
    {
        AssemblyReferenceHandle other = image.Metadata.AddAssemblyReference(image.String("other-lib"), new Version(1, 0, 0, 0), default, default, 0, default);
        return image.Metadata.AddTypeReference(other, image.String("My.Name space"), image.String("class"));
    }));

    [Fact]
    public void AssemblyReferenceAliases()
    {
        var image = new TestImage();
        AssemblyReferenceHandle first = image.Metadata.AddAssemblyReference(image.String("Lib"), new Version(1, 0, 0, 0), default, default, 0, default);
        AssemblyReferenceHandle second = image.Metadata.AddAssemblyReference(image.String("Lib"), new Version(2, 0, 0, 0), default, default, 0, default);
        TypeReferenceHandle a = image.Metadata.AddTypeReference(first, image.String("N"), image.String("T"));
        TypeReferenceHandle b = image.Metadata.AddTypeReference(second, image.String("N"), image.String("T"));
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddField("A", FieldAttributes.Public | FieldAttributes.Static, t => t.Type(a, isValueType: false));
        image.AddField("B", FieldAttributes.Public | FieldAttributes.Static, t => t.Type(b, isValueType: false));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern Lib
            {
              .ver 1:0:0:0
            }
            .assembly extern Lib as Lib_1
            {
              .ver 2:0:0:0
            }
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
              .field public static class [Lib]N.T A
              .field public static class [Lib_1]N.T B
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
