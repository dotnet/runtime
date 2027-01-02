// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class AssemblyTests
{
    internal static readonly byte[] PublicKey =
    [
        0x00, 0x24, 0x00, 0x00, 0x04, 0x80, 0x00, 0x00, 0x14, 0x00, 0x00, 0x00, 0x06, 0x02, 0x00, 0x00,
        0x00, 0x24, 0x00, 0x00, 0x52, 0x53, 0x41, 0x31, 0x00, 0x04, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00,
        0x07, 0xD1, 0xFA, 0x57, 0xC4, 0xAE, 0xD9, 0xF0,
    ];

    [Fact]
    public void EmptyAssembly()
    {
        var image = new TestImage();
        Disassembly.Verify("""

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

            """, image.Build());
    }

    [Fact]
    public void AssemblyVersionAndCulture()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 2, 3, 4), image.String("de-DE"), default, 0, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 1:2:3:4
              .locale = (64 00 65 00 2D 00 44 00 45 00 00 00 )             // d.e.-.D.E...
            }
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
    public void AssemblyPublicKey()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, image.Blob(PublicKey),
            AssemblyFlags.PublicKey, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .publickey = (00 24 00 00 04 80 00 00 14 00 00 00 06 02 00 00   // .$..............
                            00 24 00 00 52 53 41 31 00 04 00 00 01 00 01 00   // .$..RSA1........
                            07 D1 FA 57 C4 AE D9 F0 )                         // ...W....
              .hash algorithm 0x00008004
              .ver 1:0:0:0
            }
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
    public void AssemblyFlags_Retargetable()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, default, AssemblyFlags.Retargetable, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly retargetable test
            {
              .hash algorithm 0x00008004
              .ver 1:0:0:0
            }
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
    public void AssemblyFlags_WindowsRuntime()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, default, AssemblyFlags.WindowsRuntime, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly windowsruntime test
            {
              .hash algorithm 0x00008004
              .ver 1:0:0:0
            }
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
    public void AssemblyFlags_JitTracking()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, default,
            AssemblyFlags.EnableJitCompileTracking | AssemblyFlags.DisableJitCompileOptimizer, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 1:0:0:0
            }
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
    public void AssemblyHashAlgorithm_Sha256()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.Sha256);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x0000800C
              .ver 1:0:0:0
            }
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
    public void AssemblyHashAlgorithm_None()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.None);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .ver 1:0:0:0
            }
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
    public void AssemblyName_NeedsQuotes()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("my test-assembly"), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.Sha1);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly 'my test-assembly'
            {
              .hash algorithm 0x00008004
              .ver 1:0:0:0
            }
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
    public void AssemblyCustomAttribute()
    {
        var image = new TestImage();
        image.AddAttribute(EntityHandle.AssemblyDefinition, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
              .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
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

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_PublicKeyToken()
    {
        var image = new TestImage();
        _ = image.CoreLibrary;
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_FullPublicKey()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyReference(image.String("Signed"), new Version(2, 0, 0, 0), default, image.Blob(PublicKey),
            AssemblyFlags.PublicKey, default);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern Signed
            {
              .publickey = (00 24 00 00 04 80 00 00 14 00 00 00 06 02 00 00   // .$..............
                            00 24 00 00 52 53 41 31 00 04 00 00 01 00 01 00   // .$..RSA1........
                            07 D1 FA 57 C4 AE D9 F0 )                         // ...W....
              .ver 2:0:0:0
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_Culture()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyReference(image.String("Strings.resources"), new Version(1, 0, 0, 0), image.String("fr"), default, 0, default);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern Strings.resources
            {
              .ver 1:0:0:0
              .locale = (66 00 72 00 00 00 )                               // f.r...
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_Retargetable()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyReference(image.String("Portable"), new Version(1, 0, 0, 0), default,
            image.Blob(0x7C, 0xEC, 0x85, 0xD7, 0xBE, 0xA7, 0x79, 0x8E), AssemblyFlags.Retargetable, default);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern retargetable Portable
            {
              .publickeytoken = (7C EC 85 D7 BE A7 79 8E )                         // |.....y.
              .ver 1:0:0:0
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_WindowsRuntime()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyReference(image.String("Windows"), new Version(255, 255, 255, 255), default, default,
            AssemblyFlags.WindowsRuntime, default);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern windowsruntime Windows
            {
              .ver 255:255:255:255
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_HashValue()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyReference(image.String("Hashed"), new Version(1, 0, 0, 0), default, default, 0,
            image.Blob(0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x14));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern Hashed
            {
              .hash = (01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 
                       11 12 13 14 ) 
              .ver 1:0:0:0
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_DuplicateNamesGetAliases()
    {
        var image = new TestImage();
        AssemblyReferenceHandle first = image.Metadata.AddAssemblyReference(image.String("Lib"), new Version(1, 0, 0, 0), default, default, 0, default);
        AssemblyReferenceHandle second = image.Metadata.AddAssemblyReference(image.String("Lib"), new Version(2, 0, 0, 0), default, default, 0, default);
        TypeReferenceHandle a = image.Metadata.AddTypeReference(first, image.String("N"), image.String("A"));
        TypeReferenceHandle b = image.Metadata.AddTypeReference(second, image.String("N"), image.String("B"));
        image.AddType("", "C", TypeAttributes.Public, image.ObjectType);
        image.AddField("a", FieldAttributes.Public, t => t.Type(a, isValueType: false));
        image.AddField("b", FieldAttributes.Public, t => t.Type(b, isValueType: false));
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

            .class public auto ansi C
                   extends [System.Runtime]System.Object
            {
              .field public class [Lib]N.A a
              .field public class [Lib_1]N.B b
            } // end of class C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void AssemblyReference_CustomAttribute()
    {
        var image = new TestImage();
        image.AddAttribute(image.CoreLibrary, image.AttributeConstructor("System", "ObsoleteAttribute"));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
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

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void File_WithHashAndMetadata()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyFile(image.String("part.netmodule"), image.Blob(0xAA, 0xBB, 0xCC, 0xDD), containsMetadata: true);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file part.netmodule
                .hash = (AA BB CC DD ) 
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
    public void File_NoMetadata()
    {
        var image = new TestImage();
        image.Metadata.AddAssemblyFile(image.String("data.bin"), default, containsMetadata: false);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file nometadata data.bin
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
    public void File_CustomAttribute()
    {
        var image = new TestImage();
        AssemblyFileHandle file = image.Metadata.AddAssemblyFile(image.String("part.netmodule"), default, containsMetadata: true);
        image.AddAttribute(file, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
            .file part.netmodule
            .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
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
}
