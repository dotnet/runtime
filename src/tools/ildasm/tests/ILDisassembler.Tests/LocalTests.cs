// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class LocalTests
{
    private static byte[] MethodWithLocals(Action<TestImage, LocalVariablesEncoder> locals, int count,
        MethodBodyAttributes bodyAttributes = MethodBodyAttributes.InitLocals, Options? options = null)
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle signature = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
            locals(image, e.LocalVariableSignature(count)))));
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            il => il.OpCode(ILOpCode.Ret), localVariables: signature, bodyAttributes: bodyAttributes);
        return image.Build();
    }

    [Fact]
    public void SingleLocal() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals init (int32 V_0)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((_, l) => l.AddVariable().Type().Int32(), 1));

    [Fact]
    public void MultipleLocals() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals init (int32 V_0,
                     string V_1,
                     valuetype [System.Runtime]System.Guid V_2)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((image, l) =>
    {
        l.AddVariable().Type().Int32();
        l.AddVariable().Type().String();
        l.AddVariable().Type().Type(image.CoreType("System", "Guid"), isValueType: true);
    }, 3));

    [Fact]
    public void WithoutInit() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals (int32 V_0,
                     float64 V_1)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((_, l) =>
    {
        l.AddVariable().Type().Int32();
        l.AddVariable().Type().Double();
    }, 2, MethodBodyAttributes.None));

    [Fact]
    public void GenericArgumentsAreNotSplit() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals init (class [System.Runtime]System.Collections.Generic.Dictionary`2<int32,string> V_0,
                     bool V_1)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((image, l) =>
    {
        GenericTypeArgumentsEncoder arguments = l.AddVariable().Type().GenericInstantiation(image.CoreType("System.Collections.Generic", "Dictionary`2"), 2, false);
        arguments.AddArgument().Int32();
        arguments.AddArgument().String();
        l.AddVariable().Type().Boolean();
    }, 2));

    [Fact]
    public void ArrayBoundsAreNotSplit() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals init (int32[,,] V_0,
                     char V_1)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((_, l) =>
    {
        l.AddVariable().Type().Array(out SignatureTypeEncoder element, out ArrayShapeEncoder shape);
        element.Int32();
        shape.Shape(3, [], []);
        l.AddVariable().Type().Char();
    }, 2));

    [Fact]
    public void ByRefAndPinned() => Disassembly.Verify("""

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
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals init (int32& V_0,
                     uint8& pinned V_1,
                     typedref V_2)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((_, l) =>
    {
        l.AddVariable().Type(isByRef: true).Int32();
        l.AddVariable().Type(isByRef: true, isPinned: true).Byte();
        l.AddVariable().TypedReference();
    }, 3));

    [Fact]
    public void QuotedTypeNamesAreNotSplit()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C,D", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle signature = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
        {
            LocalVariablesEncoder l = e.LocalVariableSignature(2);
            l.AddVariable().Type().Type(type, false);
            l.AddVariable().Type().Int32();
        })));
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            il => il.OpCode(ILOpCode.Ret), localVariables: signature);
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

            .class public auto ansi N.'C,D'
                   extends [System.Runtime]System.Object
            {
              .method public static void  M() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                .locals init (class N.'C,D' V_0,
                         int32 V_1)
                IL_0000:  ret
              } // end of method 'C,D'::M

            } // end of class N.'C,D'


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ShowTokens() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly extern /*23000001*/ System.Runtime
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly /*20000001*/ test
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

        .class /*02000002*/ public auto ansi N.C
               extends [System.Runtime/*23000001*/]System.Object/*01000001*/
        {
          .method /*06000001*/ public static void 
                  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            .locals /*11000001*/ init (int32 V_0)
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MethodWithLocals((_, l) => l.AddVariable().Type().Int32(), 1), new Options { ShowTokens = true });

    [Fact]
    public void InvalidLocalSignatureToken()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            il => il.OpCode(ILOpCode.Ret), localVariables: MetadataTokens.StandaloneSignatureHandle(7));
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
              .method public static void  M() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                // ERROR: invalid local signature token 0x11000007
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
