// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class MemberReferenceTests
{
    /// <summary>The image of N.C::M, whose body is the given instructions followed by ret.</summary>
    private static byte[] Body(Func<TestImage, Action<InstructionEncoder>> emit)
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        Action<InstructionEncoder> instructions = emit(image);
        image.AddStaticMethod("M", il =>
        {
            instructions(il);
            il.OpCode(ILOpCode.Ret);
        });
        return image.Build();
    }

    [Fact]
    public void MethodOnTypeReference() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       11 (0xb)
            .maxstack  8
            IL_0000:  ldstr      "hi"
            IL_0005:  call       void [System.Runtime]System.Console::WriteLine(string)
            IL_000a:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        MemberReferenceHandle m = image.AddMemberReference(image.CoreType("System", "Console"), "WriteLine",
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Void(), p => p.AddParameter().Type().String())));
        return il =>
        {
            il.LoadString(image.Metadata.GetOrAddUserString("hi"));
            il.Call(m);
        };
    }));

    [Fact]
    public void InstanceMethodOnTypeReference() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       8 (0x8)
            .maxstack  8
            IL_0000:  ldnull
            IL_0001:  callvirt   instance string [System.Runtime]System.Object::ToString()
            IL_0006:  pop
            IL_0007:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        MemberReferenceHandle m = image.AddMemberReference(image.ObjectType, "ToString",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().String(), p => { })));
        return il =>
        {
            il.OpCode(ILOpCode.Ldnull);
            il.OpCode(ILOpCode.Callvirt);
            il.Token(m);
            il.OpCode(ILOpCode.Pop);
        };
    }));

    [Fact]
    public void FieldOnTypeReference() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldsfld     string [System.Runtime]System.String::Empty
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        MemberReferenceHandle f = image.AddMemberReference(image.CoreType("System", "String"), "Empty",
            TestImage.FieldSignature(t => t.String()));
        return il =>
        {
            il.OpCode(ILOpCode.Ldsfld);
            il.Token(f);
            il.OpCode(ILOpCode.Pop);
        };
    }));

    [Fact]
    public void MethodOnGenericInstance() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       8 (0x8)
            .maxstack  8
            IL_0000:  ldnull
            IL_0001:  ldc.i4.1
            IL_0002:  callvirt   instance void class [System.Runtime]System.Collections.Generic.List`1<int32>::Add(!0)
            IL_0007:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        var spec = new BlobBuilder();
        new BlobEncoder(spec).TypeSpecificationSignature().GenericInstantiation(image.CoreType("System.Collections.Generic", "List`1"), 1, false)
            .AddArgument().Int32();
        TypeSpecificationHandle list = image.Metadata.AddTypeSpecification(image.Blob(spec));
        MemberReferenceHandle add = image.AddMemberReference(list, "Add",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().GenericTypeParameter(0))));
        return il =>
        {
            il.OpCode(ILOpCode.Ldnull);
            il.LoadConstantI4(1);
            il.OpCode(ILOpCode.Callvirt);
            il.Token(add);
        };
    }));

    [Fact]
    public void MethodOnArray() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       10 (0xa)
            .maxstack  8
            IL_0000:  ldnull
            IL_0001:  ldc.i4.0
            IL_0002:  ldc.i4.1
            IL_0003:  call       instance int32 int32[,]::Get(int32,
                                                              int32)
            IL_0008:  pop
            IL_0009:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        var spec = new BlobBuilder();
        new BlobEncoder(spec).TypeSpecificationSignature().Array(t => t.Int32(), s => s.Shape(2, [], []));
        TypeSpecificationHandle array = image.Metadata.AddTypeSpecification(image.Blob(spec));
        MemberReferenceHandle get = image.AddMemberReference(array, "Get",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(2, r => r.Type().Int32(), p =>
            {
                p.AddParameter().Type().Int32();
                p.AddParameter().Type().Int32();
            })));
        return il =>
        {
            il.OpCode(ILOpCode.Ldnull);
            il.LoadConstantI4(0);
            il.LoadConstantI4(1);
            il.Call(get);
            il.OpCode(ILOpCode.Pop);
        };
    }));

    [Fact]
    public void GlobalMethodOnModuleReference() => Disassembly.Verify("""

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
          .method public hidebysig static void  M() cil managed
          {
            // Code size       6 (0x6)
            .maxstack  8
            IL_0000:  call       void [.module other.netmodule]::Global()
            IL_0005:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        ModuleReferenceHandle module = image.Metadata.AddModuleReference(image.String("other.netmodule"));
        MemberReferenceHandle m = image.AddMemberReference(module, "Global", TestImage.VoidMethodSignature());
        return il => il.Call(m);
    }));

    [Fact]
    public void VarargCallSite()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle target = image.AddMethod("V", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature(SignatureCallingConvention.VarArgs).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())),
            il => il.OpCode(ILOpCode.Ret));
        var callSite = new BlobBuilder();
        callSite.WriteByte((byte)SignatureCallingConvention.VarArgs);
        callSite.WriteCompressedInteger(2);
        callSite.WriteByte((byte)SignatureTypeCode.Void);
        callSite.WriteByte((byte)SignatureTypeCode.Int32);
        callSite.WriteByte((byte)SignatureTypeCode.Sentinel);
        callSite.WriteByte((byte)SignatureTypeCode.String);
        MemberReferenceHandle m = image.AddMemberReference(target, "V", callSite);
        image.AddStaticMethod("M", il =>
        {
            il.LoadConstantI4(1);
            il.LoadString(image.Metadata.GetOrAddUserString("x"));
            il.Call(m);
            il.OpCode(ILOpCode.Ret);
        });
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
              .method public static vararg void  V(int32 A_0) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::V

              .method public hidebysig static void  M() cil managed
              {
                // Code size       12 (0xc)
                .maxstack  8
                IL_0000:  ldc.i4.1
                IL_0001:  ldstr      "x"
                IL_0006:  call       vararg void N.C::V(int32,
                                                        ...,
                                                        string)
                IL_000b:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodOnTypeDefinition()
    {
        var image = new TestImage();
        TypeDefinitionHandle c = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MemberReferenceHandle m = image.AddMemberReference(c, "Missing", TestImage.VoidMethodSignature());
        image.AddStaticMethod("M", il =>
        {
            il.Call(m);
            il.OpCode(ILOpCode.Ret);
        });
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
              .method public hidebysig static void  M() cil managed
              {
                // Code size       6 (0x6)
                .maxstack  8
                IL_0000:  call       void N.C::Missing()
                IL_0005:  ret
              } // end of method C::M

            } // end of class N.C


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
          .method /*06000001*/ public hidebysig static 
                  void  M() cil managed
          {
            // Code size       12 (0xc)
            .maxstack  8
            IL_0000:  ldsfld     string [System.Runtime/*23000001*/]System.String/*01000002*/::Empty /* 0A000001 */
            IL_0005:  callvirt   instance int32 [System.Runtime/*23000001*/]System.Object/*01000001*/::GetHashCode() /* 0A000002 */
            IL_000a:  pop
            IL_000b:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Body(image =>
    {
        MemberReferenceHandle f = image.AddMemberReference(image.CoreType("System", "String"), "Empty", TestImage.FieldSignature(t => t.String()));
        MemberReferenceHandle m = image.AddMemberReference(image.ObjectType, "GetHashCode",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().Int32(), p => { })));
        return il =>
        {
            il.OpCode(ILOpCode.Ldsfld);
            il.Token(f);
            il.OpCode(ILOpCode.Callvirt);
            il.Token(m);
            il.OpCode(ILOpCode.Pop);
        };
    }), new Options { ShowTokens = true });
}
