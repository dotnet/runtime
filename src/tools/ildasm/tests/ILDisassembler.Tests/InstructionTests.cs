// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class InstructionTests
{
    /// <summary>An image with a class N.C and a static method M whose body is <paramref name="emit"/>.</summary>
    private static byte[] Method(Action<TestImage, InstructionEncoder> emit, bool controlFlow = false)
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddStaticMethod("M", il => emit(image, il), controlFlow: controlFlow ? new ControlFlowBuilder() : null);
        return image.Build();
    }

    private static void Ops(InstructionEncoder il, params ILOpCode[] opcodes)
    {
        foreach (ILOpCode opcode in opcodes)
        {
            il.OpCode(opcode);
        }
    }

    [Fact]
    public void Arithmetic() => Disassembly.Verify("""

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
            // Code size       15 (0xf)
            .maxstack  8
            IL_0000:  add
            IL_0001:  sub
            IL_0002:  mul
            IL_0003:  div
            IL_0004:  div.un
            IL_0005:  rem
            IL_0006:  rem.un
            IL_0007:  neg
            IL_0008:  add.ovf
            IL_0009:  add.ovf.un
            IL_000a:  sub.ovf
            IL_000b:  sub.ovf.un
            IL_000c:  mul.ovf
            IL_000d:  mul.ovf.un
            IL_000e:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Add, ILOpCode.Sub, ILOpCode.Mul, ILOpCode.Div, ILOpCode.Div_un, ILOpCode.Rem, ILOpCode.Rem_un, ILOpCode.Neg,
        ILOpCode.Add_ovf, ILOpCode.Add_ovf_un, ILOpCode.Sub_ovf, ILOpCode.Sub_ovf_un, ILOpCode.Mul_ovf, ILOpCode.Mul_ovf_un, ILOpCode.Ret)));

    [Fact]
    public void Bitwise() => Disassembly.Verify("""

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
            IL_0000:  and
            IL_0001:  or
            IL_0002:  xor
            IL_0003:  not
            IL_0004:  shl
            IL_0005:  shr
            IL_0006:  shr.un
            IL_0007:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.And, ILOpCode.Or, ILOpCode.Xor, ILOpCode.Not, ILOpCode.Shl, ILOpCode.Shr, ILOpCode.Shr_un, ILOpCode.Ret)));

    [Fact]
    public void Comparisons() => Disassembly.Verify("""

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
            // Code size       12 (0xc)
            .maxstack  8
            IL_0000:  ceq
            IL_0002:  cgt
            IL_0004:  cgt.un
            IL_0006:  clt
            IL_0008:  clt.un
            IL_000a:  ckfinite
            IL_000b:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Ceq, ILOpCode.Cgt, ILOpCode.Cgt_un, ILOpCode.Clt, ILOpCode.Clt_un, ILOpCode.Ckfinite, ILOpCode.Ret)));

    [Fact]
    public void Conversions() => Disassembly.Verify("""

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
            // Code size       34 (0x22)
            .maxstack  8
            IL_0000:  conv.i1
            IL_0001:  conv.i2
            IL_0002:  conv.i4
            IL_0003:  conv.i8
            IL_0004:  conv.r4
            IL_0005:  conv.r8
            IL_0006:  conv.u1
            IL_0007:  conv.u2
            IL_0008:  conv.u4
            IL_0009:  conv.u8
            IL_000a:  conv.i
            IL_000b:  conv.u
            IL_000c:  conv.r.un
            IL_000d:  conv.ovf.i1
            IL_000e:  conv.ovf.u1
            IL_000f:  conv.ovf.i2
            IL_0010:  conv.ovf.u2
            IL_0011:  conv.ovf.i4
            IL_0012:  conv.ovf.u4
            IL_0013:  conv.ovf.i8
            IL_0014:  conv.ovf.u8
            IL_0015:  conv.ovf.i
            IL_0016:  conv.ovf.u
            IL_0017:  conv.ovf.i1.un
            IL_0018:  conv.ovf.i2.un
            IL_0019:  conv.ovf.i4.un
            IL_001a:  conv.ovf.i8.un
            IL_001b:  conv.ovf.u1.un
            IL_001c:  conv.ovf.u2.un
            IL_001d:  conv.ovf.u4.un
            IL_001e:  conv.ovf.u8.un
            IL_001f:  conv.ovf.i.un
            IL_0020:  conv.ovf.u.un
            IL_0021:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Conv_i1, ILOpCode.Conv_i2, ILOpCode.Conv_i4, ILOpCode.Conv_i8, ILOpCode.Conv_r4, ILOpCode.Conv_r8, ILOpCode.Conv_u1,
        ILOpCode.Conv_u2, ILOpCode.Conv_u4, ILOpCode.Conv_u8, ILOpCode.Conv_i, ILOpCode.Conv_u, ILOpCode.Conv_r_un,
        ILOpCode.Conv_ovf_i1, ILOpCode.Conv_ovf_u1, ILOpCode.Conv_ovf_i2, ILOpCode.Conv_ovf_u2, ILOpCode.Conv_ovf_i4, ILOpCode.Conv_ovf_u4,
        ILOpCode.Conv_ovf_i8, ILOpCode.Conv_ovf_u8, ILOpCode.Conv_ovf_i, ILOpCode.Conv_ovf_u,
        ILOpCode.Conv_ovf_i1_un, ILOpCode.Conv_ovf_i2_un, ILOpCode.Conv_ovf_i4_un, ILOpCode.Conv_ovf_i8_un, ILOpCode.Conv_ovf_u1_un,
        ILOpCode.Conv_ovf_u2_un, ILOpCode.Conv_ovf_u4_un, ILOpCode.Conv_ovf_u8_un, ILOpCode.Conv_ovf_i_un, ILOpCode.Conv_ovf_u_un, ILOpCode.Ret)));

    [Fact]
    public void StackAndMiscellaneous() => Disassembly.Verify("""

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
            // Code size       22 (0x16)
            .maxstack  8
            IL_0000:  nop
            IL_0001:  break
            IL_0002:  dup
            IL_0003:  pop
            IL_0004:  ldnull
            IL_0005:  arglist
            IL_0007:  localloc
            IL_0009:  cpblk
            IL_000b:  initblk
            IL_000d:  ldlen
            IL_000e:  refanytype
            IL_0010:  endfilter
            IL_0012:  endfinally
            IL_0013:  rethrow
            IL_0015:  throw
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Nop, ILOpCode.Break, ILOpCode.Dup, ILOpCode.Pop, ILOpCode.Ldnull, ILOpCode.Arglist, ILOpCode.Localloc, ILOpCode.Cpblk,
        ILOpCode.Initblk, ILOpCode.Ldlen, ILOpCode.Refanytype, ILOpCode.Endfilter, ILOpCode.Endfinally, ILOpCode.Rethrow, ILOpCode.Throw)));

    [Fact]
    public void IndirectLoadsAndStores() => Disassembly.Verify("""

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
            // Code size       20 (0x14)
            .maxstack  8
            IL_0000:  ldind.i1
            IL_0001:  ldind.u1
            IL_0002:  ldind.i2
            IL_0003:  ldind.u2
            IL_0004:  ldind.i4
            IL_0005:  ldind.u4
            IL_0006:  ldind.i8
            IL_0007:  ldind.i
            IL_0008:  ldind.r4
            IL_0009:  ldind.r8
            IL_000a:  ldind.ref
            IL_000b:  stind.ref
            IL_000c:  stind.i1
            IL_000d:  stind.i2
            IL_000e:  stind.i4
            IL_000f:  stind.i8
            IL_0010:  stind.r4
            IL_0011:  stind.r8
            IL_0012:  stind.i
            IL_0013:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Ldind_i1, ILOpCode.Ldind_u1, ILOpCode.Ldind_i2, ILOpCode.Ldind_u2, ILOpCode.Ldind_i4, ILOpCode.Ldind_u4, ILOpCode.Ldind_i8,
        ILOpCode.Ldind_i, ILOpCode.Ldind_r4, ILOpCode.Ldind_r8, ILOpCode.Ldind_ref, ILOpCode.Stind_ref, ILOpCode.Stind_i1, ILOpCode.Stind_i2,
        ILOpCode.Stind_i4, ILOpCode.Stind_i8, ILOpCode.Stind_r4, ILOpCode.Stind_r8, ILOpCode.Stind_i, ILOpCode.Ret)));

    [Fact]
    public void ArrayElements() => Disassembly.Verify("""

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
            // Code size       20 (0x14)
            .maxstack  8
            IL_0000:  ldelem.i1
            IL_0001:  ldelem.u1
            IL_0002:  ldelem.i2
            IL_0003:  ldelem.u2
            IL_0004:  ldelem.i4
            IL_0005:  ldelem.u4
            IL_0006:  ldelem.i8
            IL_0007:  ldelem.i
            IL_0008:  ldelem.r4
            IL_0009:  ldelem.r8
            IL_000a:  ldelem.ref
            IL_000b:  stelem.i
            IL_000c:  stelem.i1
            IL_000d:  stelem.i2
            IL_000e:  stelem.i4
            IL_000f:  stelem.i8
            IL_0010:  stelem.r4
            IL_0011:  stelem.r8
            IL_0012:  stelem.ref
            IL_0013:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Ldelem_i1, ILOpCode.Ldelem_u1, ILOpCode.Ldelem_i2, ILOpCode.Ldelem_u2, ILOpCode.Ldelem_i4, ILOpCode.Ldelem_u4,
        ILOpCode.Ldelem_i8, ILOpCode.Ldelem_i, ILOpCode.Ldelem_r4, ILOpCode.Ldelem_r8, ILOpCode.Ldelem_ref, ILOpCode.Stelem_i,
        ILOpCode.Stelem_i1, ILOpCode.Stelem_i2, ILOpCode.Stelem_i4, ILOpCode.Stelem_i8, ILOpCode.Stelem_r4, ILOpCode.Stelem_r8,
        ILOpCode.Stelem_ref, ILOpCode.Ret)));

    [Fact]
    public void IntegerConstants() => Disassembly.Verify("""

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
            // Code size       43 (0x2b)
            .maxstack  8
            IL_0000:  ldc.i4.m1
            IL_0001:  ldc.i4.0
            IL_0002:  ldc.i4.1
            IL_0003:  ldc.i4.2
            IL_0004:  ldc.i4.3
            IL_0005:  ldc.i4.4
            IL_0006:  ldc.i4.5
            IL_0007:  ldc.i4.6
            IL_0008:  ldc.i4.7
            IL_0009:  ldc.i4.8
            IL_000a:  ldc.i4.s   -128
            IL_000c:  ldc.i4.s   127
            IL_000e:  ldc.i4     0x80000000
            IL_0013:  ldc.i4     0x12345678
            IL_0018:  ldc.i8     0xffffffffffffffff
            IL_0021:  ldc.i8     0x123456789abcdef0
            IL_002a:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        Ops(il, ILOpCode.Ldc_i4_m1, ILOpCode.Ldc_i4_0, ILOpCode.Ldc_i4_1, ILOpCode.Ldc_i4_2, ILOpCode.Ldc_i4_3, ILOpCode.Ldc_i4_4,
            ILOpCode.Ldc_i4_5, ILOpCode.Ldc_i4_6, ILOpCode.Ldc_i4_7, ILOpCode.Ldc_i4_8);
        il.OpCode(ILOpCode.Ldc_i4_s);
        il.CodeBuilder.WriteSByte(-128);
        il.OpCode(ILOpCode.Ldc_i4_s);
        il.CodeBuilder.WriteSByte(127);
        il.OpCode(ILOpCode.Ldc_i4);
        il.CodeBuilder.WriteInt32(int.MinValue);
        il.OpCode(ILOpCode.Ldc_i4);
        il.CodeBuilder.WriteInt32(0x12345678);
        il.OpCode(ILOpCode.Ldc_i8);
        il.CodeBuilder.WriteInt64(-1);
        il.OpCode(ILOpCode.Ldc_i8);
        il.CodeBuilder.WriteInt64(0x123456789ABCDEF0);
        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void Float32Constants() => Disassembly.Verify("""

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
            // Code size       46 (0x2e)
            .maxstack  8
            IL_0000:  ldc.r4     0.0
            IL_0005:  ldc.r4     -0.0
            IL_000a:  ldc.r4     1.5
            IL_000f:  ldc.r4     -3.2500001e+10
            IL_0014:  ldc.r4     1.4012985e-45
            IL_0019:  ldc.r4     3.4028235e+38
            IL_001e:  ldc.r4     (00 00 C0 FF)
            IL_0023:  ldc.r4     (00 00 80 7F)
            IL_0028:  ldc.r4     (00 00 80 FF)
            IL_002d:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        foreach (float value in new[] { 0.0f, -0.0f, 1.5f, -3.25e10f, float.Epsilon, float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            il.LoadConstantR4(value);
        }

        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void Float64Constants() => Disassembly.Verify("""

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
            // Code size       82 (0x52)
            .maxstack  8
            IL_0000:  ldc.r8     0.0
            IL_0009:  ldc.r8     -0.0
            IL_0012:  ldc.r8     0.10000000000000001
            IL_001b:  ldc.r8     -2.5e-300
            IL_0024:  ldc.r8     4.9406564584124654e-324
            IL_002d:  ldc.r8     1.7976931348623157e+308
            IL_0036:  ldc.r8     (00 00 00 00 00 00 F8 FF)
            IL_003f:  ldc.r8     (00 00 00 00 00 00 F0 7F)
            IL_0048:  ldc.r8     (00 00 00 00 00 00 F0 FF)
            IL_0051:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        foreach (double value in new[] { 0.0, -0.0, 0.1, -2.5e-300, double.Epsilon, double.MaxValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            il.LoadConstantR8(value);
        }

        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void StaticMethodArguments()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature().Parameters(2, r => r.Void(), p =>
            {
                p.AddParameter().Type().Int32();
                p.AddParameter().Type().Int32();
            })),
            il =>
            {
                Ops(il, ILOpCode.Ldarg_0, ILOpCode.Ldarg_1);
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(1);
                il.OpCode(ILOpCode.Ldarga_s);
                il.CodeBuilder.WriteByte(0);
                il.OpCode(ILOpCode.Starg_s);
                il.CodeBuilder.WriteByte(1);
                il.OpCode(ILOpCode.Ldarg);
                il.CodeBuilder.WriteUInt16(0);
                il.OpCode(ILOpCode.Ldarga);
                il.CodeBuilder.WriteUInt16(1);
                il.OpCode(ILOpCode.Starg);
                il.CodeBuilder.WriteUInt16(0);
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(5);
                il.OpCode(ILOpCode.Ret);
            });
        image.Metadata.AddParameter(0, image.String("first"), 1);
        image.Metadata.AddParameter(0, image.String("second"), 2);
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
              .method public static void  M(int32 first,
                                            int32 second) cil managed
              {
                // Code size       23 (0x17)
                .maxstack  8
                IL_0000:  ldarg.0
                IL_0001:  ldarg.1
                IL_0002:  ldarg.s    second
                IL_0004:  ldarga.s   first
                IL_0006:  starg.s    second
                IL_0008:  ldarg      first
                IL_000c:  ldarga     second
                IL_0010:  starg      first
                IL_0014:  ldarg.s    5 // ERROR: invalid arg index (>=3)
                IL_0016:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void InstanceMethodArguments()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public,
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())),
            il =>
            {
                Ops(il, ILOpCode.Ldarg_0, ILOpCode.Ldarg_1);
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(0);
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(1);
                il.OpCode(ILOpCode.Ldarg);
                il.CodeBuilder.WriteUInt16(2);
                il.OpCode(ILOpCode.Ret);
            });
        image.Metadata.AddParameter(0, image.String("value"), 1);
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
              .method public instance void  M(int32 'value') cil managed
              {
                // Code size       11 (0xb)
                .maxstack  8
                IL_0000:  ldarg.0
                IL_0001:  ldarg.1
                IL_0002:  ldarg.s    0
                IL_0004:  ldarg.s    'value'
                IL_0006:  ldarg      A_2
                IL_000a:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void UnnamedArguments()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())),
            il =>
            {
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(0);
                il.OpCode(ILOpCode.Ldarg);
                il.CodeBuilder.WriteUInt16(300);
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
              .method public static void  M(int32 A_0) cil managed
              {
                // Code size       7 (0x7)
                .maxstack  8
                IL_0000:  ldarg.s    A_0
                IL_0002:  ldarg      300 // ERROR: invalid arg index (>=2)
                IL_0006:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Locals()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle locals = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
        {
            LocalVariablesEncoder variables = e.LocalVariableSignature(5);
            for (int i = 0; i < 5; i++)
            {
                variables.AddVariable().Type().Int32();
            }
        })));
        image.AddStaticMethod("M", il =>
        {
            Ops(il, ILOpCode.Ldloc_0, ILOpCode.Ldloc_1, ILOpCode.Ldloc_2, ILOpCode.Ldloc_3, ILOpCode.Stloc_0, ILOpCode.Stloc_1, ILOpCode.Stloc_2,
                ILOpCode.Stloc_3);
            il.OpCode(ILOpCode.Ldloc_s);
            il.CodeBuilder.WriteByte(4);
            il.OpCode(ILOpCode.Ldloca_s);
            il.CodeBuilder.WriteByte(4);
            il.OpCode(ILOpCode.Stloc_s);
            il.CodeBuilder.WriteByte(4);
            il.OpCode(ILOpCode.Ldloc);
            il.CodeBuilder.WriteUInt16(4);
            il.OpCode(ILOpCode.Ldloca);
            il.CodeBuilder.WriteUInt16(4);
            il.OpCode(ILOpCode.Stloc);
            il.CodeBuilder.WriteUInt16(4);
            il.OpCode(ILOpCode.Ret);
        }, locals);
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
                // Code size       27 (0x1b)
                .maxstack  8
                .locals init (int32 V_0,
                         int32 V_1,
                         int32 V_2,
                         int32 V_3,
                         int32 V_4)
                IL_0000:  ldloc.0
                IL_0001:  ldloc.1
                IL_0002:  ldloc.2
                IL_0003:  ldloc.3
                IL_0004:  stloc.0
                IL_0005:  stloc.1
                IL_0006:  stloc.2
                IL_0007:  stloc.3
                IL_0008:  ldloc.s    V_4
                IL_000a:  ldloca.s   V_4
                IL_000c:  stloc.s    V_4
                IL_000e:  ldloc      V_4
                IL_0012:  ldloca     V_4
                IL_0016:  stloc      V_4
                IL_001a:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ShortBranches() => Disassembly.Verify("""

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
            // Code size       28 (0x1c)
            .maxstack  8
            IL_0000:  brfalse.s  IL_001a

            IL_0002:  brtrue.s   IL_001a

            IL_0004:  beq.s      IL_001a

            IL_0006:  bge.s      IL_001a

            IL_0008:  bgt.s      IL_001a

            IL_000a:  ble.s      IL_001a

            IL_000c:  blt.s      IL_001a

            IL_000e:  bne.un.s   IL_001a

            IL_0010:  bge.un.s   IL_001a

            IL_0012:  bgt.un.s   IL_001a

            IL_0014:  ble.un.s   IL_001a

            IL_0016:  blt.un.s   IL_001a

            IL_0018:  br.s       IL_0000

            IL_001a:  leave.s    IL_001a
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        LabelHandle start = il.DefineLabel();
        LabelHandle end = il.DefineLabel();
        il.MarkLabel(start);
        foreach (ILOpCode branch in new[] { ILOpCode.Brfalse_s, ILOpCode.Brtrue_s, ILOpCode.Beq_s, ILOpCode.Bge_s, ILOpCode.Bgt_s,
            ILOpCode.Ble_s, ILOpCode.Blt_s, ILOpCode.Bne_un_s, ILOpCode.Bge_un_s, ILOpCode.Bgt_un_s, ILOpCode.Ble_un_s, ILOpCode.Blt_un_s })
        {
            il.Branch(branch, end);
        }

        il.Branch(ILOpCode.Br_s, start);
        il.MarkLabel(end);
        il.Branch(ILOpCode.Leave_s, end);
    }, controlFlow: true));

    [Fact]
    public void LongBranches() => Disassembly.Verify("""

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
            // Code size       70 (0x46)
            .maxstack  8
            IL_0000:  brfalse    IL_0041

            IL_0005:  brtrue     IL_0041

            IL_000a:  beq        IL_0041

            IL_000f:  bge        IL_0041

            IL_0014:  bgt        IL_0041

            IL_0019:  ble        IL_0041

            IL_001e:  blt        IL_0041

            IL_0023:  bne.un     IL_0041

            IL_0028:  bge.un     IL_0041

            IL_002d:  bgt.un     IL_0041

            IL_0032:  ble.un     IL_0041

            IL_0037:  blt.un     IL_0041

            IL_003c:  br         IL_0000

            IL_0041:  leave      IL_0041
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        LabelHandle start = il.DefineLabel();
        LabelHandle end = il.DefineLabel();
        il.MarkLabel(start);
        foreach (ILOpCode branch in new[] { ILOpCode.Brfalse, ILOpCode.Brtrue, ILOpCode.Beq, ILOpCode.Bge, ILOpCode.Bgt, ILOpCode.Ble,
            ILOpCode.Blt, ILOpCode.Bne_un, ILOpCode.Bge_un, ILOpCode.Bgt_un, ILOpCode.Ble_un, ILOpCode.Blt_un })
        {
            il.Branch(branch, end);
        }

        il.Branch(ILOpCode.Br, start);
        il.MarkLabel(end);
        il.Branch(ILOpCode.Leave, end);
    }, controlFlow: true));

    [Fact]
    public void BranchesToOffsetsWithoutInstructions() => Disassembly.Verify("""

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
            // Code size       13 (0xd)
            .maxstack  8
            IL_0000:  br.s       1

            IL_0002:  br         -100

            IL_0007:  ldc.i4     0x0
            IL_000c:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        il.OpCode(ILOpCode.Br_s);
        il.CodeBuilder.WriteSByte(1);
        il.OpCode(ILOpCode.Br);
        il.CodeBuilder.WriteInt32(-100);
        il.OpCode(ILOpCode.Ldc_i4);
        il.CodeBuilder.WriteInt32(0);
        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void Switch() => Disassembly.Verify("""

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
            // Code size       20 (0x14)
            .maxstack  8
            IL_0000:  ldarg.0
            IL_0001:  switch     ( 
                                  IL_0012,
                                  IL_0013,
                                  IL_0012)
            IL_0012:  ret

            IL_0013:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        LabelHandle first = il.DefineLabel();
        LabelHandle second = il.DefineLabel();
        il.OpCode(ILOpCode.Ldarg_0);
        SwitchInstructionEncoder cases = il.Switch(3);
        cases.Branch(first);
        cases.Branch(second);
        cases.Branch(first);
        il.MarkLabel(first);
        il.OpCode(ILOpCode.Ret);
        il.MarkLabel(second);
        il.OpCode(ILOpCode.Ret);
    }, controlFlow: true));

    [Fact]
    public void SwitchWithoutCasesAndRawTargets() => Disassembly.Verify("""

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
            // Code size       21 (0x15)
            .maxstack  8
            IL_0000:  ldc.i4.0
            IL_0001:  switch     ( )
            IL_0006:  ldc.i4.0
            IL_0007:  switch     ( 
                                  IL_0014,
                                  3)
            IL_0014:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        il.OpCode(ILOpCode.Ldc_i4_0);
        il.OpCode(ILOpCode.Switch);
        il.CodeBuilder.WriteUInt32(0);
        il.OpCode(ILOpCode.Ldc_i4_0);
        il.OpCode(ILOpCode.Switch);
        il.CodeBuilder.WriteUInt32(2);
        il.CodeBuilder.WriteInt32(0);
        il.CodeBuilder.WriteInt32(3);
        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void FieldInstructions()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        FieldDefinitionHandle instance = image.AddField("i", FieldAttributes.Public, t => t.Int32());
        FieldDefinitionHandle @static = image.AddField("s", FieldAttributes.Public | FieldAttributes.Static, t => t.String());
        MemberReferenceHandle external = image.AddMemberReference(image.CoreType("System", "String"), "Empty", TestImage.FieldSignature(t => t.String()));
        image.AddStaticMethod("M", il =>
        {
            foreach ((ILOpCode opcode, EntityHandle field) in new (ILOpCode, EntityHandle)[] { (ILOpCode.Ldfld, instance),
                (ILOpCode.Ldflda, instance), (ILOpCode.Stfld, instance), (ILOpCode.Ldsfld, @static), (ILOpCode.Ldsflda, @static),
                (ILOpCode.Stsfld, @static), (ILOpCode.Ldsfld, external) })
            {
                il.OpCode(opcode);
                il.Token(field);
            }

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
              .field public int32 i
              .field public static string s
              .method public hidebysig static void  M() cil managed
              {
                // Code size       36 (0x24)
                .maxstack  8
                IL_0000:  ldfld      int32 N.C::i
                IL_0005:  ldflda     int32 N.C::i
                IL_000a:  stfld      int32 N.C::i
                IL_000f:  ldsfld     string N.C::s
                IL_0014:  ldsflda    string N.C::s
                IL_0019:  stsfld     string N.C::s
                IL_001e:  ldsfld     string [System.Runtime]System.String::Empty
                IL_0023:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodInstructions()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle local = image.AddStaticMethod("Local", il => il.OpCode(ILOpCode.Ret));
        MemberReferenceHandle toString = image.AddMemberReference(image.ObjectType, "ToString",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().String(), p => { })));
        MemberReferenceHandle ctor = image.AddMemberReference(image.ObjectType, ".ctor", TestImage.VoidMethodSignature(isInstanceMethod: true));
        image.AddStaticMethod("M", il =>
        {
            il.Call(local);
            il.OpCode(ILOpCode.Newobj);
            il.Token(ctor);
            il.OpCode(ILOpCode.Callvirt);
            il.Token(toString);
            il.OpCode(ILOpCode.Ldftn);
            il.Token(local);
            il.OpCode(ILOpCode.Ldvirtftn);
            il.Token(toString);
            il.OpCode(ILOpCode.Jmp);
            il.Token(local);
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
              .method public hidebysig static void  Local() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Local

              .method public hidebysig static void  M() cil managed
              {
                // Code size       32 (0x20)
                .maxstack  8
                IL_0000:  call       void N.C::Local()
                IL_0005:  newobj     instance void [System.Runtime]System.Object::.ctor()
                IL_000a:  callvirt   instance string [System.Runtime]System.Object::ToString()
                IL_000f:  ldftn      void N.C::Local()
                IL_0015:  ldvirtftn  instance string [System.Runtime]System.Object::ToString()
                IL_001b:  jmp        void N.C::Local()
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void TypeInstructions()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle int32 = image.CoreType("System", "Int32");
        image.AddStaticMethod("M", il =>
        {
            foreach (ILOpCode opcode in new[] { ILOpCode.Box, ILOpCode.Unbox, ILOpCode.Unbox_any, ILOpCode.Castclass, ILOpCode.Isinst,
                ILOpCode.Newarr, ILOpCode.Ldelema, ILOpCode.Ldelem, ILOpCode.Stelem, ILOpCode.Ldobj, ILOpCode.Stobj, ILOpCode.Cpobj,
                ILOpCode.Initobj, ILOpCode.Sizeof, ILOpCode.Mkrefany, ILOpCode.Refanyval })
            {
                il.OpCode(opcode);
                il.Token(int32);
            }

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
                // Code size       83 (0x53)
                .maxstack  8
                IL_0000:  box        [System.Runtime]System.Int32
                IL_0005:  unbox      [System.Runtime]System.Int32
                IL_000a:  unbox.any  [System.Runtime]System.Int32
                IL_000f:  castclass  [System.Runtime]System.Int32
                IL_0014:  isinst     [System.Runtime]System.Int32
                IL_0019:  newarr     [System.Runtime]System.Int32
                IL_001e:  ldelema    [System.Runtime]System.Int32
                IL_0023:  ldelem     [System.Runtime]System.Int32
                IL_0028:  stelem     [System.Runtime]System.Int32
                IL_002d:  ldobj      [System.Runtime]System.Int32
                IL_0032:  stobj      [System.Runtime]System.Int32
                IL_0037:  cpobj      [System.Runtime]System.Int32
                IL_003c:  initobj    [System.Runtime]System.Int32
                IL_0042:  sizeof     [System.Runtime]System.Int32
                IL_0048:  mkrefany   [System.Runtime]System.Int32
                IL_004d:  refanyval  [System.Runtime]System.Int32
                IL_0052:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Ldtoken()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        FieldDefinitionHandle field = image.AddField("f", FieldAttributes.Public, t => t.Int32());
        MethodDefinitionHandle generic = image.AddMethod("G", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature(genericParameterCount: 1).Parameters(0, r => r.Void(), p => { })), il => il.OpCode(ILOpCode.Ret));
        image.Metadata.AddGenericParameter(generic, GenericParameterAttributes.None, image.String("T"), 0);
        MethodSpecificationHandle instantiation = image.Metadata.AddMethodSpecification(generic,
            image.Blob(TestImage.Signature(e => e.MethodSpecificationSignature(1).AddArgument().Int32())));
        TypeSpecificationHandle array = image.Metadata.AddTypeSpecification(image.Blob(TestImage.Signature(e => e.TypeSpecificationSignature().SZArray().Int32())));
        MemberReferenceHandle fieldReference = image.AddMemberReference(image.CoreType("System", "String"), "Empty", TestImage.FieldSignature(t => t.String()));
        MemberReferenceHandle methodReference = image.AddMemberReference(image.ObjectType, "GetType",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().Type(image.CoreType("System", "Type"), false), p => { })));
        image.AddStaticMethod("M", il =>
        {
            foreach (EntityHandle token in new EntityHandle[] { type, image.ObjectType, array, field, fieldReference, generic, instantiation, methodReference })
            {
                il.OpCode(ILOpCode.Ldtoken);
                il.Token(token);
            }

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
              .field public int32 f
              .method public static void  G<T>() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::G

              .method public hidebysig static void  M() cil managed
              {
                // Code size       41 (0x29)
                .maxstack  8
                IL_0000:  ldtoken    N.C
                IL_0005:  ldtoken    [System.Runtime]System.Object
                IL_000a:  ldtoken    int32[]
                IL_000f:  ldtoken    field int32 N.C::f
                IL_0014:  ldtoken    field string [System.Runtime]System.String::Empty
                IL_0019:  ldtoken    method void N.C::G<[1]>()
                IL_001e:  ldtoken    method void N.C::G<int32>()
                IL_0023:  ldtoken    method instance class [System.Runtime]System.Type [System.Runtime]System.Object::GetType()
                IL_0028:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Ldstr()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddStaticMethod("M", il =>
        {
            foreach (string value in new[] { "", "hello", "tab\tnew line\ncarriage\rquote\"backslash\\", "?\u0001\u007F", "caf\u00E9 \u4E2D" })
            {
                il.LoadString(image.Metadata.GetOrAddUserString(value));
            }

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
                // Code size       26 (0x1a)
                .maxstack  8
                IL_0000:  ldstr      ""
                IL_0005:  ldstr      "hello"
                IL_000a:  ldstr      "tab\tnew line\ncarriage\rquote\"backslash\\"
                IL_000f:  ldstr      bytearray (3F 00 01 00 7F 00 )                               // ?.....
                IL_0014:  ldstr      bytearray (63 00 61 00 66 00 E9 00 20 00 2D 4E )             // c.a.f... .-N
                IL_0019:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Prefixes()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle callee = image.AddStaticMethod("Callee", il => il.OpCode(ILOpCode.Ret));
        TypeReferenceHandle int32 = image.CoreType("System", "Int32");
        MemberReferenceHandle toString = image.AddMemberReference(image.ObjectType, "ToString",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().String(), p => { })));
        image.AddStaticMethod("M", il =>
        {
            il.OpCode(ILOpCode.Volatile);
            il.OpCode(ILOpCode.Ldind_i4);
            il.OpCode(ILOpCode.Unaligned);
            il.CodeBuilder.WriteByte(2);
            il.OpCode(ILOpCode.Ldind_i4);
            il.OpCode(ILOpCode.Readonly);
            il.OpCode(ILOpCode.Ldelema);
            il.Token(int32);
            il.OpCode(ILOpCode.Constrained);
            il.Token(int32);
            il.OpCode(ILOpCode.Callvirt);
            il.Token(toString);
            il.CodeBuilder.WriteBytes(new byte[] { 0xFE, 0x19, 0x07 });
            il.OpCode(ILOpCode.Ldind_i4);
            il.OpCode(ILOpCode.Tail);
            il.Call(callee);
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
              .method public hidebysig static void  Callee() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Callee

              .method public hidebysig static void  M() cil managed
              {
                // Code size       37 (0x25)
                .maxstack  8
                IL_0000:  volatile.
                IL_0002:  ldind.i4
                IL_0003:  unaligned. 2
                IL_0006:  ldind.i4
                IL_0007:  readonly.
                IL_0009:  ldelema    [System.Runtime]System.Int32
                IL_000e:  constrained. [System.Runtime]System.Int32
                IL_0014:  callvirt   instance string [System.Runtime]System.Object::ToString()
                IL_0019:  no.        7
                IL_001c:  ldind.i4
                IL_001d:  tail.
                IL_001f:  call       void N.C::Callee()
                IL_0024:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void UndefinedOpcodes() => Disassembly.Verify("""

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
            IL_0000:  .emitbyte 0x24
            IL_0001:  .emitbyte 0xa6
            IL_0002:  .emitbyte 0xfe .emitbyte 0x1f
            IL_0004:  .emitbyte 0xf8
            IL_0005:  nop
            IL_0006:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        il.CodeBuilder.WriteBytes(new byte[] { 0x24, 0xA6, 0xFE, 0x1F, 0xF8, 0x00 });
        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void InvalidTokens() => Disassembly.Verify("""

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
            // Code size       26 (0x1a)
            .maxstack  8
            IL_0000:  ldstr       [ERROR: INVALID TOKEN 0x70000FFF] 
            IL_0005:  call        [ERROR: INVALID TOKEN 0x06000099] 
            IL_000a:  ldtoken    0 
            IL_000f:  ldtoken    0x1 
            IL_0014:  calli      0x11000005 // ERROR: invalid token
            IL_0019:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) =>
    {
        il.OpCode(ILOpCode.Ldstr);
        il.CodeBuilder.WriteInt32(0x70000FFF);
        il.OpCode(ILOpCode.Call);
        il.CodeBuilder.WriteInt32(0x06000099);
        il.OpCode(ILOpCode.Ldtoken);
        il.CodeBuilder.WriteInt32(0x00000000);
        il.OpCode(ILOpCode.Ldtoken);
        il.CodeBuilder.WriteInt32(0x00000001);
        il.OpCode(ILOpCode.Calli);
        il.CodeBuilder.WriteInt32(0x11000005);
        il.OpCode(ILOpCode.Ret);
    }));

    [Fact]
    public void CodeAfterReturnAndThrow() => Disassembly.Verify("""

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
            // Code size       4 (0x4)
            .maxstack  8
            IL_0000:  ret

            IL_0001:  ldnull
            IL_0002:  throw

            IL_0003:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((_, il) => Ops(il,
        ILOpCode.Ret, ILOpCode.Ldnull, ILOpCode.Throw, ILOpCode.Ret)));

    [Fact]
    public void ShowBytes()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle locals = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
            e.LocalVariableSignature(1).AddVariable().Type().Int32())));
        StandaloneSignatureHandle callSite = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.VoidMethodSignature()));
        var controlFlow = new ControlFlowBuilder();
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())),
            il =>
            {
                LabelHandle target = il.DefineLabel();
                il.MarkLabel(target);
                il.OpCode(ILOpCode.Nop);
                il.OpCode(ILOpCode.Ldarg_s);
                il.CodeBuilder.WriteByte(0);
                il.OpCode(ILOpCode.Ldloc);
                il.CodeBuilder.WriteUInt16(0);
                il.LoadConstantI4(0x1234);
                il.LoadConstantI8(0x0102030405060708);
                il.LoadConstantR4(1.5f);
                il.LoadConstantR8(2.5);
                il.LoadString(image.Metadata.GetOrAddUserString("s"));
                il.OpCode(ILOpCode.Ldnull);
                il.CallIndirect(callSite);
                il.Branch(ILOpCode.Br_s, target);
                il.Branch(ILOpCode.Br, target);
                SwitchInstructionEncoder cases = il.Switch(1);
                cases.Branch(target);
                il.OpCode(ILOpCode.Ret);
            }, localVariables: locals, controlFlow: controlFlow);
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
              .method public static void  M(int32 A_0) cil managed
              // SIG: 00 01 01 08
              {
                // Method begins at RVA 0x2050
                // Code size       63 (0x3f)
                .maxstack  8
                .locals init (int32 V_0)
                IL_0000:  /* 00   |                  */ nop
                IL_0001:  /* 0E   | 00               */ ldarg.s    A_0
                IL_0003:  /* FE0C | 0000             */ ldloc      V_0
                IL_0007:  /* 20   | 00001234         */ ldc.i4     0x1234
                IL_000c:  /* 21   | 0102030405060708 */ ldc.i8     0x102030405060708
                IL_0015:  /* 22   | 3FC00000         */ ldc.r4     1.5
                IL_001a:  /* 23   | 4004000000000000 */ ldc.r8     2.5
                IL_0023:  /* 72   | (70)000001       */ ldstr      "s"
                IL_0028:  /* 14   |                  */ ldnull
                IL_0029:  /* 29   | 11000002         */ calli      void()
                IL_002e:  /* 2B   | D0               */ br.s       IL_0000

                IL_0030:  /* 38   | FFFFFFCB         */ br         IL_0000

                IL_0035:  /* 45   | 00000001         */ switch     ( 
                          /*      | FFFFFFC2         */             IL_0000)
                IL_003e:  /* 2A   |                  */ ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ShowBytes = true });
    }

    [Fact]
    public void ShowTokens()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle callSite = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.VoidMethodSignature()));
        StandaloneSignatureHandle locals = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
            e.LocalVariableSignature(1).AddVariable().Type().Int32())));
        FieldDefinitionHandle field = image.AddField("f", FieldAttributes.Public | FieldAttributes.Static, t => t.Int32());
        image.AddStaticMethod("M", il =>
        {
            il.LoadString(image.Metadata.GetOrAddUserString("s"));
            il.OpCode(ILOpCode.Ldsfld);
            il.Token(field);
            il.OpCode(ILOpCode.Ldnull);
            il.CallIndirect(callSite);
            il.OpCode(ILOpCode.Ret);
        }, locals);
        Disassembly.Verify("""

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
              .field /*04000001*/ public static int32 f
              .method /*06000001*/ public hidebysig static 
                      void  M() cil managed
              {
                // Code size       17 (0x11)
                .maxstack  8
                .locals /*11000002*/ init (int32 V_0)
                IL_0000:  ldstr      "s" /* 70000001 */
                IL_0005:  ldsfld     int32 N.C/*02000002*/::f /* 04000001 */
                IL_000a:  ldnull
                IL_000b:  calli      void() /*11000001*/
                IL_0010:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ShowTokens = true });
    }

    [Fact]
    public void NoIL() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING




        """, Method((_, il) => Ops(il, ILOpCode.Ldnull, ILOpCode.Pop, ILOpCode.Ret)), new Options { NoIL = true });
}
