// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class StatisticsTests
{
    private static readonly Options s_statistics = new() { MetadataDisassemblers = [new StatisticsDisassembler()] };

    [Fact]
    public void ModuleOnly() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // File size            : 2048
        // PE header size       : 512 (456 used)    (25.00%)
        // PE additional info   : 127               ( 6.20%)
        // Num.of PE sections   : 2
        // CLR header size     : 72                 ( 3.52%)
        // CLR meta-data size  : 212                (10.35%)
        // CLR additional info : 128                ( 6.25%)
        // CLR method headers  : 0                  ( 0.00%)
        // Managed code         : 0                 ( 0.00%)
        // Data                 : 512               (25.00%)
        // Unaccounted          : 485               (23.68%)

        // Num.of PE sections   : 2
        //   .text    - 1024
        //   .reloc   - 512

        // CLR meta-data size  : 212
        //   Module        -    1 (10 bytes)
        //   TypeDef       -    1 (14 bytes)
        //   Strings       -    19 bytes
        //   Blobs         -     4 bytes
        //   UserStrings   -     4 bytes
        //   Guids         -    16 bytes
        //   Uncategorized -   145 bytes

        // CLR additional info : 128

        // CLR method headers : 0
        //   Num.of method bodies  - 0
        //   Num.of fat headers    - 0
        //   Num.of tiny headers   - 0

        // Managed code : 0

        // Metadata version: v4.0.30319
        // Module contains no Manifest data
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage(addAssembly: false).Build(), s_statistics);

    [Fact]
    public void TypesFieldsAndMethods()
    {
        var image = new TestImage();
        image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        image.AddMethod("Abstract", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract | MethodAttributes.NewSlot,
            TestImage.VoidMethodSignature(isInstanceMethod: true));
        image.AddType("N", "S", TypeAttributes.Public | TypeAttributes.ExplicitLayout | TypeAttributes.Sealed, image.ValueType);
        image.AddField("ReadOnly", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, t => t.Int32());
        image.AddField("Instance", FieldAttributes.Public, t => t.Int32());
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddField("Static", FieldAttributes.Public | FieldAttributes.Static, t => t.String());
        image.AddMethod("Tiny", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // File size            : 2048
            // PE header size       : 512 (456 used)    (25.00%)
            // PE additional info   : 127               ( 6.20%)
            // Num.of PE sections   : 2
            // CLR header size     : 72                 ( 3.52%)
            // CLR meta-data size  : 484                (23.63%)
            // CLR additional info : 128                ( 6.25%)
            // CLR method headers  : 1                  ( 0.05%)
            // Managed code         : 1                 ( 0.05%)
            // Data                 : 512               (25.00%)
            // Unaccounted          : 211               (10.30%)

            // Num.of PE sections   : 2
            //   .text    - 1024
            //   .reloc   - 512

            // CLR meta-data size  : 484
            //   Module        -    1 (10 bytes)
            //   TypeDef       -    4 (56 bytes)      1 interfaces, 1 explicit layout
            //   TypeRef       -    2 (12 bytes)
            //   MethodDef     -    2 (28 bytes)      1 abstract, 0 native, 1 bodies
            //   FieldDef      -    3 (18 bytes)      1 constant
            //   Assembly      -    1 (22 bytes)
            //   AssemblyRef   -    1 (20 bytes)
            //   Strings       -   110 bytes
            //   Blobs         -    24 bytes
            //   UserStrings   -     4 bytes
            //   Guids         -    16 bytes
            //   Uncategorized -   164 bytes

            // CLR additional info : 128

            // CLR method headers : 1
            //   Num.of method bodies  - 1
            //   Num.of fat headers    - 0
            //   Num.of tiny headers   - 1

            // Managed code : 1
            //   Ave method size - 1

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

            .class interface public abstract auto ansi N.I
            {
              .method public newslot abstract virtual 
                      instance void  Abstract() cil managed
              {
              } // end of method I::Abstract

            } // end of class N.I

            .class public explicit ansi sealed N.S
                   extends [System.Runtime]System.ValueType
            {
              .field public static initonly int32 ReadOnly
              .field public int32 Instance
            } // end of class N.S

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .field public static string Static
              .method public static void  Tiny() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Tiny

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_statistics);
    }

    [Fact]
    public void MethodBodies()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("Tiny", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        StandaloneSignatureHandle locals = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e => e.LocalVariableSignature(1).AddVariable().Type().Int32())));
        image.AddMethod("Fat", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il =>
        {
            il.LoadConstantI4(1);
            il.StoreLocal(0);
            il.OpCode(ILOpCode.Ret);
        }, localVariables: locals);
        image.AddMethod("WithExceptionHandling", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il =>
        {
            LabelHandle tryStart = il.DefineLabel(), tryEnd = il.DefineLabel(), handlerEnd = il.DefineLabel(), end = il.DefineLabel();
            il.ControlFlowBuilder!.AddFinallyRegion(tryStart, tryEnd, tryEnd, handlerEnd);
            il.MarkLabel(tryStart);
            il.OpCode(ILOpCode.Nop);
            il.Branch(ILOpCode.Leave_s, end);
            il.MarkLabel(tryEnd);
            il.OpCode(ILOpCode.Endfinally);
            il.MarkLabel(handlerEnd);
            il.MarkLabel(end);
            il.OpCode(ILOpCode.Ret);
        }, controlFlow: new ControlFlowBuilder());
        image.AddMethod("Abstract", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl, TestImage.VoidMethodSignature());
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // File size            : 2048
            // PE header size       : 512 (456 used)    (25.00%)
            // PE additional info   : 127               ( 6.20%)
            // Num.of PE sections   : 2
            // CLR header size     : 72                 ( 3.52%)
            // CLR meta-data size  : 448                (21.88%)
            // CLR additional info : 128                ( 6.25%)
            // CLR method headers  : 44                 ( 2.15%)
            // Managed code         : 9                 ( 0.44%)
            // Data                 : 512               (25.00%)
            // Unaccounted          : 196               ( 9.57%)

            // Num.of PE sections   : 2
            //   .text    - 1024
            //   .reloc   - 512

            // CLR meta-data size  : 448
            //   Module        -    1 (10 bytes)
            //   TypeDef       -    2 (28 bytes)      0 interfaces, 0 explicit layout
            //   TypeRef       -    1 (6 bytes)
            //   MethodDef     -    4 (56 bytes)      0 abstract, 0 native, 3 bodies
            //   StandAloneSig -    1 (2 bytes)
            //   Assembly      -    1 (22 bytes)
            //   AssemblyRef   -    1 (20 bytes)
            //   Strings       -    97 bytes
            //   Blobs         -    20 bytes
            //   UserStrings   -     4 bytes
            //   Guids         -    16 bytes
            //   Uncategorized -   167 bytes

            // CLR additional info : 128

            // CLR method headers : 44
            //   Num.of method bodies  - 3
            //   Num.of fat headers    - 2
            //   Num.of tiny headers   - 1
            //   Num.of fat sections   - 0
            //   Num.of small sections - 1

            // Managed code : 9
            //   Ave method size - 3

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
              .method public static void  Tiny() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Tiny

              .method public static void  Fat() cil managed
              {
                // Code size       3 (0x3)
                .maxstack  8
                .locals init (int32 V_0)
                IL_0000:  ldc.i4.1
                IL_0001:  stloc.0
                IL_0002:  ret
              } // end of method C::Fat

              .method public static void  WithExceptionHandling() cil managed
              {
                // Code size       5 (0x5)
                .maxstack  8
                .try
                {
                  IL_0000:  nop
                  IL_0001:  leave.s    IL_0004

                }  // end .try
                finally
                {
                  IL_0003:  endfinally
                }  // end handler
                IL_0004:  ret
              } // end of method C::WithExceptionHandling

              .method public static pinvokeimpl(/* No map */) 
                      void  Abstract() cil managed
              {
              }
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_statistics);
    }

    [Fact]
    public void ResourcesAndVTableFixups()
    {
        byte[] image = FixupImage.Build(pe64: false);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // VTableFixup Directory:
            //   IMAGE_COR_VTABLEFIXUP[0]:
            //       RVA:               0x00004010
            //       Count:             0x0002
            //       Type:              0x001d
            //         [0x0000]            (0x06000001)
            //         [0x0001]            (0x06000002)

            // File size            : 2560
            // PE header size       : 512 (496 used)    (20.00%)
            // PE additional info   : 391               (15.27%)
            // Num.of PE sections   : 3
            // CLR header size     : 72                 ( 2.81%)
            // CLR meta-data size  : 380                (14.84%)
            // CLR additional info : 136                ( 5.31%)
            // CLR method headers  : 2                  ( 0.08%)
            // Managed code         : 2                 ( 0.08%)
            // Data                 : 1024              (40.00%)
            // Unaccounted          : 41                ( 1.60%)

            // Num.of PE sections   : 3
            //   .text    - 1024
            //   .rsrc    - 512
            //   .reloc   - 512

            // CLR meta-data size  : 380
            //   Module        -    1 (10 bytes)
            //   TypeDef       -    2 (28 bytes)      0 interfaces, 0 explicit layout
            //   TypeRef       -    1 (6 bytes)
            //   MethodDef     -    2 (28 bytes)      0 abstract, 0 native, 2 bodies
            //   Assembly      -    1 (22 bytes)
            //   AssemblyRef   -    1 (20 bytes)
            //   Strings       -    70 bytes
            //   Blobs         -    16 bytes
            //   UserStrings   -     4 bytes
            //   Guids         -    16 bytes
            //   Uncategorized -   160 bytes

            // CLR additional info : 136
            //   VTableFixups      - 8

            // CLR method headers : 2
            //   Num.of method bodies  - 2
            //   Num.of fat headers    - 0
            //   Num.of tiny headers   - 2

            // Managed code : 2
            //   Ave method size - 1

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
            .corflags 0x00000003    //  ILONLY 32BITREQUIRED
            .vtfixup [2] int32 fromunmanaged callmostderived retainappdomain at D_00004010 // 06000001 06000002


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public static void  First() cil managed
              {
                .vtentry 1 : 1
                .export [7] as Exported
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::First

              .method public static void  Second() cil managed
              {
                .vtentry 1 : 2
                .export [8]
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Second

            } // end of class N.C


            // =============================================================

            .data D_00004010 = bytearray (
                             01 00 00 06 02 00 00 06) 
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image, s_statistics);
    }

    [Fact]
    public void ManagedResources()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.ManagedResources.WriteInt32(4);
        image.ManagedResources.WriteInt32(0x01020304);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("r"), default, 0);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // File size            : 2048
            // PE header size       : 512 (456 used)    (25.00%)
            // PE additional info   : 127               ( 6.20%)
            // Num.of PE sections   : 2
            // CLR header size     : 72                 ( 3.52%)
            // CLR meta-data size  : 348                (16.99%)
            // CLR additional info : 136                ( 6.64%)
            // CLR method headers  : 0                  ( 0.00%)
            // Managed code         : 0                 ( 0.00%)
            // Data                 : 512               (25.00%)
            // Unaccounted          : 341               (16.65%)

            // Num.of PE sections   : 2
            //   .text    - 1024
            //   .reloc   - 512

            // CLR meta-data size  : 348
            //   Module        -    1 (10 bytes)
            //   TypeDef       -    2 (28 bytes)      0 interfaces, 0 explicit layout
            //   TypeRef       -    1 (6 bytes)
            //   Assembly      -    1 (22 bytes)
            //   AssemblyRef   -    1 (20 bytes)
            //   ManifestResource-    1 (12 bytes)
            //   Strings       -    59 bytes
            //   Blobs         -    12 bytes
            //   UserStrings   -     4 bytes
            //   Guids         -    16 bytes
            //   Uncategorized -   159 bytes

            // CLR additional info : 136
            //   Resources         - 8

            // CLR method headers : 0
            //   Num.of method bodies  - 0
            //   Num.of fat headers    - 0
            //   Num.of tiny headers   - 0

            // Managed code : 0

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
            .mresource public r
            {
              // Offset: 0x00000000 Length: 0x00000004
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
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_statistics);
    }
}
