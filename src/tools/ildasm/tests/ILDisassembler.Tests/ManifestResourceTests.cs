// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

/// <summary>
/// Win32 resources with one entry (type 10 or "TYPE", name 7 or "NAME", language 0x409) whose data is 10 20 30 40 50.
/// The offset of the name directory can be corrupt.
/// </summary>
internal sealed class NativeResources(bool named = false, bool corrupt = false) : ResourceSectionBuilder
{
    protected override void Serialize(BlobBuilder builder, SectionLocation location)
    {
        void Directory(bool isNamed)
        {
            builder.WriteUInt32(0);
            builder.WriteUInt32(0);
            builder.WriteUInt16(0);
            builder.WriteUInt16(0);
            builder.WriteUInt16(isNamed ? (ushort)1 : (ushort)0);
            builder.WriteUInt16(isNamed ? (ushort)0 : (ushort)1);
        }

        Directory(named);
        builder.WriteUInt32(named ? 0x80000058u : 10u);
        builder.WriteUInt32(corrupt ? 0xFFFFFFF0u : 0x80000018u);
        Directory(named);
        builder.WriteUInt32(named ? 0x80000062u : 7u);
        builder.WriteUInt32(0x80000030u);
        Directory(false);
        builder.WriteUInt32(0x409);
        builder.WriteUInt32(72);
        builder.WriteUInt32((uint)location.RelativeVirtualAddress + 112);
        builder.WriteUInt32(5);
        builder.WriteUInt32(0);
        builder.WriteUInt32(0);
        builder.WriteUInt16(4);
        builder.WriteUTF16("TYPE");
        builder.WriteUInt16(4);
        builder.WriteUTF16("NAME");
        builder.WriteBytes(0, 4);
        builder.WriteBytes(new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50 });
    }
}

public class ManifestResourceTests
{
    private static TestImage WithResource(string name, byte[] data, ManifestResourceAttributes attributes = ManifestResourceAttributes.Public)
    {
        var image = new TestImage();
        image.Metadata.AddManifestResource(attributes, image.String(name), default, (uint)image.ManagedResources.Count);
        image.ManagedResources.WriteInt32(data.Length);
        image.ManagedResources.WriteBytes(data);
        return image;
    }

    [Fact]
    public void Embedded() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .mresource public data.bin
        {
          // Offset: 0x00000000 Length: 0x00000003
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, WithResource("data.bin", [1, 2, 3]).Build());

    [Fact]
    public void Private() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .mresource private data.bin
        {
          // Offset: 0x00000000 Length: 0x00000001
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, WithResource("data.bin", [1], ManifestResourceAttributes.Private).Build());

    [Fact]
    public void ShowTokens() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly /*20000001*/ test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .mresource /*28000001*/ public data.bin
        {
          // Offset: 0x00000000 Length: 0x00000001
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, WithResource("data.bin", [1]).Build(), new Options { ShowTokens = true });

    [Fact]
    public void Several()
    {
        TestImage image = WithResource("a", [1]);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("b"), default, (uint)image.ManagedResources.Count);
        image.ManagedResources.WriteInt32(2);
        image.ManagedResources.WriteBytes(new byte[] { 2, 3 });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .mresource public a
            {
              // Offset: 0x00000000 Length: 0x00000001
            }
            .mresource public b
            {
              // Offset: 0x00000005 Length: 0x00000002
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
    public void NamesThatAreNotLegalFileNames()
    {
        var image = new TestImage();
        string[] names = ["CON", "com1.txt", "LPT", "nul.x", "a:b\\c,d;e<f>g\"h/i|j*k?l", "tab\tname", "dup", "DUP", ""];
        foreach (string name in names)
        {
            image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String(name), default, (uint)image.ManagedResources.Count);
            image.ManagedResources.WriteInt32(0);
        }

        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .mresource public CON as _ON
            {
              // Offset: 0x00000000 Length: 0x00000000
            }
            .mresource public com1.txt as _om1.txt
            {
              // Offset: 0x00000004 Length: 0x00000000
            }
            .mresource public LPT
            {
              // Offset: 0x00000008 Length: 0x00000000
            }
            .mresource public nul.x as _ul.x
            {
              // Offset: 0x0000000C Length: 0x00000000
            }
            .mresource public 'a:b\\c,d;e<f>g\"h/i|j*k?l' as 'a!b$c&d@e(f)g`h_i-j+k=l'
            {
              // Offset: 0x00000010 Length: 0x00000000
            }
            .mresource public 'tab\tname' as 'tab~name'
            {
              // Offset: 0x00000014 Length: 0x00000000
            }
            .mresource public 'dup'
            {
              // Offset: 0x00000018 Length: 0x00000000
            }
            .mresource public DUP as DUP1
            {
              // Offset: 0x0000001C Length: 0x00000000
            }
            .mresource public  as '1'
            {
              // Offset: 0x00000020 Length: 0x00000000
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
    public void OffsetOutsideResources()
    {
        TestImage image = WithResource("a", [1]);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("b"), default, 0x100);
        Disassembly.VerifyErrors("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .mresource public a
            {
              // Offset: 0x00000000 Length: 0x00000001
            }
            .mresource public b
            {
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY

            // *********** DISASSEMBLY COMPLETE ***********************

            """, """
            ERROR retrieving/saving embedded managed resource 'b' at offset 0x00000100

            """, image.Build(), succeeds: true);
    }

    [Fact]
    public void InAnotherFile()
    {
        var image = new TestImage();
        AssemblyFileHandle file = image.Metadata.AddAssemblyFile(image.String("res.bin"), image.Blob(1, 2, 3, 4), containsMetadata: false);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("r"), file, 0);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file nometadata res.bin
                .hash = (01 02 03 04 ) 
            .mresource public r
            {
              .file res.bin at 0x00000000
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
    public void InAnotherAssembly()
    {
        var image = new TestImage();
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Private, image.String("r"), image.CoreLibrary, 0);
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
            .mresource private r
            {
              .assembly extern System.Runtime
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
    public void WithCustomAttribute()
    {
        TestImage image = WithResource("data.bin", [1]);
        image.AddAttribute(MetadataTokens.ManifestResourceHandle(1), image.AttributeConstructor("N", "A"));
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
            .mresource public data.bin
            {
              .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
              // Offset: 0x00000000 Length: 0x00000001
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
}
