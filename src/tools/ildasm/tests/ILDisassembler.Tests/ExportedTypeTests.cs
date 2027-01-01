// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ExportedTypeTests
{
    [Fact]
    public void ForwardedToAssembly()
    {
        var image = new TestImage();
        image.Metadata.AddExportedType(TypeAttributes.Forwarder, image.String("N"), image.String("C"), image.CoreLibrary, 0);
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
            .class extern forwarder N.C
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
    public void InFile()
    {
        var image = new TestImage();
        AssemblyFileHandle file = image.Metadata.AddAssemblyFile(image.String("other.netmodule"), image.Blob(0x01, 0x02), containsMetadata: true);
        image.Metadata.AddExportedType(TypeAttributes.Public, image.String("N"), image.String("C"), file, 0x02000002);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file other.netmodule
                .hash = (01 02 ) 
            .class extern public N.C
            {
              .file other.netmodule
              .class 0x02000002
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
    public void Nested()
    {
        var image = new TestImage();
        AssemblyFileHandle file = image.Metadata.AddAssemblyFile(image.String("other.netmodule"), default, containsMetadata: true);
        ExportedTypeHandle outer = image.Metadata.AddExportedType(TypeAttributes.Public, image.String("N"), image.String("Outer"), file, 0x02000002);
        image.Metadata.AddExportedType(TypeAttributes.NestedPublic, default, image.String("Inner"), outer, 0x02000003);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file other.netmodule
            .class extern public N.Outer
            {
              .file other.netmodule
              .class 0x02000002
            }
            .class extern nested public Inner
            {
              .class extern N.Outer
              .class 0x02000003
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
        var image = new TestImage();
        ExportedTypeHandle exported = image.Metadata.AddExportedType(TypeAttributes.Forwarder, image.String("N"), image.String("C"), image.CoreLibrary, 0);
        image.AddAttribute(exported, image.AttributeConstructor("N", "A"));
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
            .class extern forwarder N.C
            {
              .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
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
    public void ForwardedToAssemblyWithQuotedName()
    {
        var image = new TestImage();
        AssemblyReferenceHandle other = image.Metadata.AddAssemblyReference(image.String("other lib"), new Version(1, 2, 3, 4), default, default, 0, default);
        image.Metadata.AddExportedType(TypeAttributes.Forwarder, image.String("My Namespace"), image.String("C`1"), other, 0);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}



            // Metadata version: v4.0.30319
            .assembly extern 'other lib'
            {
              .ver 1:2:3:4
            }
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .class extern forwarder 'My Namespace.C`1'
            {
              .assembly extern 'other lib'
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
