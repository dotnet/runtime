// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ResourceExtractorTests
{
    private sealed class Files
    {
        public Dictionary<string, MemoryStream> Created { get; } = new();

        public Stream Create(string path)
        {
            var stream = new MemoryStream();
            Created.Add(path, stream);
            return stream;
        }

        public string Content(string path) => Convert.ToHexString(Created[path].ToArray());
    }

    private static Options Extract(Files files) => new() { MetadataDisassemblers = [new ResourceExtractor("test.il", files.Create)] };

    // The public constructor saves the resources as files next to the output, as /OUT does.
    [Fact]
    public void SavesResourcesNextToOutputFile()
    {
        var image = new TestImage();
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("a.bin"), default, 0);
        image.ManagedResources.WriteInt32(2);
        image.ManagedResources.WriteBytes(new byte[] { 0xAB, 0xCD });

        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string il = RoundTripTests.Disassemble(image.Build(), new Options { MetadataDisassemblers = [new ResourceExtractor(Path.Combine(directory.FullName, "test.il"))] });
            Assert.Contains("// WARNING: managed resource file a.bin created", il);
            Assert.Equal(new byte[] { 0xAB, 0xCD }, File.ReadAllBytes(Path.Combine(directory.FullName, "a.bin")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void NoResources()
    {
        var files = new Files();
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

            """, new TestImage().Build(), Extract(files));
        Assert.Empty(files.Created);
    }

    [Fact]
    public void ManagedResources()
    {
        var image = new TestImage();
        string[] names = ["a.bin", "test.il", "TEST.res"];
        foreach (string name in names)
        {
            image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String(name), default, (uint)image.ManagedResources.Count);
            image.ManagedResources.WriteInt32(2);
            image.ManagedResources.WriteBytes(new byte[] { 0xAB, 0xCD });
        }

        var files = new Files();
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .mresource public a.bin
            {
              // Offset: 0x00000000 Length: 0x00000002
              // WARNING: managed resource file a.bin created
            }
            .mresource public test.il as test.il1
            {
              // Offset: 0x00000006 Length: 0x00000002
              // WARNING: managed resource file test.il1 created
            }
            .mresource public TEST.res as TEST.res1
            {
              // Offset: 0x0000000C Length: 0x00000002
              // WARNING: managed resource file TEST.res1 created
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), Extract(files));
        Assert.Equal(["a.bin", "test.il1", "TEST.res1"], files.Created.Keys);
        Assert.Equal("ABCD", files.Content("a.bin"));
    }

    [Fact]
    public void ManagedResourceCutShort()
    {
        var image = new TestImage();
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("a.bin"), default, 0);
        image.ManagedResources.WriteInt32(100);
        image.ManagedResources.WriteBytes(new byte[] { 1, 2 });
        var files = new Files();
        Disassembly.VerifyErrors("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .mresource public a.bin
            {
              // Offset: 0x00000000 Length: 0x00000064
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
              // ERROR: reading managed resource a.bin at offset 0x0

            """, image.Build(), succeeds: true, Extract(files));
    }

    [Fact]
    public void Win32ResourcesWithIds()
    {
        var files = new Files();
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
            // WARNING: Created Win32 resource file test.res

            """, new TestImage().Build(nativeResources: new NativeResources()), Extract(files));
        Assert.Equal(["test.res"], files.Created.Keys);
        Assert.Equal(
            "0000000020000000FFFF0000FFFF0000" + "00000000000000000000000000000000" +
            "0500000020000000FFFF0A00FFFF0700" + "00000000" + "0000" + "0904" + "00000000" + "00000000" +
            "1020304050000000",
            files.Content("test.res"));
    }

    [Fact]
    public void Win32ResourcesWithNames()
    {
        var files = new Files();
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
            // WARNING: Created Win32 resource file test.res

            """, new TestImage().Build(nativeResources: new NativeResources(named: true)), Extract(files));
        Assert.Equal(["test.res"], files.Created.Keys);
        Assert.Equal(
            "0000000020000000FFFF0000FFFF0000" + "00000000000000000000000000000000" +
            "050000002C000000" + "540059005000450000004E0041004D0045000000" + "00000000" + "0000" + "0904" + "00000000" + "00000000" +
            "1020304050000000",
            files.Content("test.res"));
    }

    [Fact]
    public void CorruptWin32Resources()
    {
        var files = new Files();
        Disassembly.VerifyErrors("""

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

            """, """
            // ERROR: Corrupt Win32 resources

            """, new TestImage().Build(nativeResources: new NativeResources(corrupt: true)),
            succeeds: true, Extract(files));
        Assert.Empty(files.Created);
    }

    [Fact]
    public void CannotCreateFile()
    {
        var options = new Options { MetadataDisassemblers = [new ResourceExtractor("test.il", _ => throw new IOException())] };
        Disassembly.VerifyErrors("""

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

            """, """
            // ERROR: Unable to open file test.res

            """, new TestImage().Build(nativeResources: new NativeResources()), succeeds: true, options);
    }
}
