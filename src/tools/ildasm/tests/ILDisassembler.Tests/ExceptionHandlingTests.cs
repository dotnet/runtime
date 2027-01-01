// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ExceptionHandlingTests
{
    /// <summary>An image with a class N.C and a static method M whose body and exception regions are <paramref name="emit"/>.</summary>
    private static byte[] Method(Action<TestImage, InstructionEncoder, ControlFlowBuilder> emit)
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        var controlFlow = new ControlFlowBuilder();
        image.AddStaticMethod("M", il => emit(image, il, controlFlow), controlFlow: controlFlow);
        return image.Build();
    }

    /// <summary>Emits "try { nop; leave end } handler { [pop]; endOfHandler } end: ret" and returns the labels.</summary>
    private static (LabelHandle TryStart, LabelHandle TryEnd, LabelHandle HandlerStart, LabelHandle HandlerEnd) TryBlock(
        InstructionEncoder il, ILOpCode endOfHandler, bool pop = false)
    {
        LabelHandle tryStart = il.DefineLabel(), tryEnd = il.DefineLabel(), handlerStart = il.DefineLabel(), handlerEnd = il.DefineLabel();
        LabelHandle end = il.DefineLabel();
        il.MarkLabel(tryStart);
        il.OpCode(ILOpCode.Nop);
        il.Branch(ILOpCode.Leave_s, end);
        il.MarkLabel(tryEnd);
        il.MarkLabel(handlerStart);
        if (pop)
        {
            il.OpCode(ILOpCode.Pop);
        }

        if (endOfHandler == ILOpCode.Leave_s)
        {
            il.Branch(ILOpCode.Leave_s, end);
        }
        else
        {
            il.OpCode(endOfHandler);
        }

        il.MarkLabel(handlerEnd);
        il.MarkLabel(end);
        il.OpCode(ILOpCode.Ret);
        return (tryStart, tryEnd, handlerStart, handlerEnd);
    }

    [Fact]
    public void Catch() => Disassembly.Verify("""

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
            .try
            {
              IL_0000:  nop
              IL_0001:  leave.s    IL_0006

            }  // end .try
            catch [System.Runtime]System.Exception 
            {
              IL_0003:  pop
              IL_0004:  leave.s    IL_0006

            }  // end handler
            IL_0006:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        var (ts, te, hs, he) = TryBlock(il, ILOpCode.Leave_s, pop: true);
        cf.AddCatchRegion(ts, te, hs, he, image.CoreType("System", "Exception"));
    }));

    [Fact]
    public void Finally() => Disassembly.Verify("""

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
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        var (ts, te, hs, he) = TryBlock(il, ILOpCode.Endfinally);
        cf.AddFinallyRegion(ts, te, hs, he);
    }));

    [Fact]
    public void Fault() => Disassembly.Verify("""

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
            // Code size       5 (0x5)
            .maxstack  8
            .try
            {
              IL_0000:  nop
              IL_0001:  leave.s    IL_0004

            }  // end .try
            fault
            {
              IL_0003:  endfinally
            }  // end handler
            IL_0004:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        var (ts, te, hs, he) = TryBlock(il, ILOpCode.Endfinally);
        cf.AddFaultRegion(ts, te, hs, he);
    }));

    [Fact]
    public void Filter() => Disassembly.Verify("""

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
            .try
            {
              IL_0000:  nop
              IL_0001:  leave.s    IL_000a

            }  // end .try
            filter
            {
              IL_0003:  pop
              IL_0004:  ldc.i4.1
              IL_0005:  endfilter
            }  // end filter
            {  // handler
              IL_0007:  pop
              IL_0008:  leave.s    IL_000a

            }  // end handler
            IL_000a:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle tryStart = il.DefineLabel(), tryEnd = il.DefineLabel(), filterStart = il.DefineLabel(), handlerStart = il.DefineLabel();
        LabelHandle handlerEnd = il.DefineLabel();
        il.MarkLabel(tryStart);
        il.OpCode(ILOpCode.Nop);
        il.Branch(ILOpCode.Leave_s, handlerEnd);
        il.MarkLabel(tryEnd);
        il.MarkLabel(filterStart);
        il.OpCode(ILOpCode.Pop);
        il.OpCode(ILOpCode.Ldc_i4_1);
        il.OpCode(ILOpCode.Endfilter);
        il.MarkLabel(handlerStart);
        il.OpCode(ILOpCode.Pop);
        il.Branch(ILOpCode.Leave_s, handlerEnd);
        il.MarkLabel(handlerEnd);
        il.OpCode(ILOpCode.Ret);
        cf.AddFilterRegion(tryStart, tryEnd, handlerStart, handlerEnd, filterStart);
    }));

    [Fact]
    public void TypeSpecificationCatch() => Disassembly.Verify("""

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
            .try
            {
              IL_0000:  nop
              IL_0001:  leave.s    IL_0006

            }  // end .try
            catch class [System.Runtime]System.Collections.Generic.KeyNotFoundException`1<int32> 
            {
              IL_0003:  pop
              IL_0004:  leave.s    IL_0006

            }  // end handler
            IL_0006:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        var (ts, te, hs, he) = TryBlock(il, ILOpCode.Leave_s, pop: true);
        TypeSpecificationHandle spec = image.Metadata.AddTypeSpecification(image.Blob(TestImage.Signature(e =>
            e.TypeSpecificationSignature().GenericInstantiation(image.CoreType("System.Collections.Generic", "KeyNotFoundException`1"), 1, false)
                .AddArgument().Int32())));
        cf.AddCatchRegion(ts, te, hs, he, spec);
    }));

    [Fact]
    public void MultipleHandlersForOneTry() => Disassembly.Verify("""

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
            .try
            {
              IL_0000:  nop
              IL_0001:  leave.s    IL_0009

            }  // end .try
            catch [System.Runtime]System.ArgumentException 
            {
              IL_0003:  pop
              IL_0004:  leave.s    IL_0009

            }  // end handler
            catch [System.Runtime]System.Exception 
            {
              IL_0006:  pop
              IL_0007:  leave.s    IL_0009

            }  // end handler
            IL_0009:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle tryStart = il.DefineLabel(), tryEnd = il.DefineLabel(), first = il.DefineLabel(), second = il.DefineLabel();
        LabelHandle secondEnd = il.DefineLabel();
        il.MarkLabel(tryStart);
        il.OpCode(ILOpCode.Nop);
        il.Branch(ILOpCode.Leave_s, secondEnd);
        il.MarkLabel(tryEnd);
        il.MarkLabel(first);
        il.OpCode(ILOpCode.Pop);
        il.Branch(ILOpCode.Leave_s, secondEnd);
        il.MarkLabel(second);
        il.OpCode(ILOpCode.Pop);
        il.Branch(ILOpCode.Leave_s, secondEnd);
        il.MarkLabel(secondEnd);
        il.OpCode(ILOpCode.Ret);
        cf.AddCatchRegion(tryStart, tryEnd, first, second, image.CoreType("System", "ArgumentException"));
        cf.AddCatchRegion(tryStart, tryEnd, second, secondEnd, image.CoreType("System", "Exception"));
    }));

    [Fact]
    public void NestedTry() => Disassembly.Verify("""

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
            .try
            {
              .try
              {
                IL_0000:  nop
                IL_0001:  leave.s    IL_0007

              }  // end .try
              finally
              {
                IL_0003:  endfinally
              }  // end handler
            }  // end .try
            catch [System.Runtime]System.Object 
            {
              IL_0004:  pop
              IL_0005:  leave.s    IL_0007

            }  // end handler
            IL_0007:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle outerStart = il.DefineLabel(), innerStart = il.DefineLabel(), innerEnd = il.DefineLabel(), innerHandler = il.DefineLabel();
        LabelHandle outerEnd = il.DefineLabel(), outerHandler = il.DefineLabel(), outerHandlerEnd = il.DefineLabel();
        il.MarkLabel(outerStart);
        il.MarkLabel(innerStart);
        il.OpCode(ILOpCode.Nop);
        il.Branch(ILOpCode.Leave_s, outerHandlerEnd);
        il.MarkLabel(innerEnd);
        il.MarkLabel(innerHandler);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(outerEnd);
        il.MarkLabel(outerHandler);
        il.OpCode(ILOpCode.Pop);
        il.Branch(ILOpCode.Leave_s, outerHandlerEnd);
        il.MarkLabel(outerHandlerEnd);
        il.OpCode(ILOpCode.Ret);
        cf.AddFinallyRegion(innerStart, innerEnd, innerHandler, outerEnd);
        cf.AddCatchRegion(outerStart, outerEnd, outerHandler, outerHandlerEnd, image.ObjectType);
    }));

    [Fact]
    public void RawExceptionHandling()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        var controlFlow = new ControlFlowBuilder();
        image.AddStaticMethod("M", il =>
        {
            var (ts, te, hs, he) = TryBlock(il, ILOpCode.Leave_s, pop: true);
            controlFlow.AddCatchRegion(ts, te, hs, he, image.CoreType("System", "Exception"));
        }, controlFlow: controlFlow);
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
                // Code size       7 (0x7)
                .maxstack  8
                IL_0000:  nop
                IL_0001:  leave.s    IL_0006

                IL_0003:  pop
                IL_0004:  leave.s    IL_0006

                IL_0006:  ret
                IL_0007:  
                // Exception count 1
                .try IL_0000 to IL_0003 catch [System.Runtime]System.Exception handler IL_0003 to IL_0006
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { RawExceptionHandling = true });
    }

    [Fact]
    public void RegionsThatDoNotNest() => Disassembly.Verify("""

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
            // Code size       5 (0x5)
            .maxstack  8
            .try
            {
              IL_0000:  nop
              .try
              {
                IL_0001:  nop
              }  // end .try
              finally
              {
                IL_0002:  endfinally
              }  // end handler
            }  // end .try
            finally
            {
              IL_0003:  endfinally
            }  // end handler
            IL_0004:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle a = il.DefineLabel(), b = il.DefineLabel(), c = il.DefineLabel(), d = il.DefineLabel(), end = il.DefineLabel();
        il.MarkLabel(a);
        il.OpCode(ILOpCode.Nop);
        il.MarkLabel(b);
        il.OpCode(ILOpCode.Nop);
        il.MarkLabel(c);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(d);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(end);
        il.OpCode(ILOpCode.Ret);
        cf.AddFinallyRegion(a, c, c, d);
        cf.AddFinallyRegion(b, d, d, end);
    }));

    [Fact]
    public void RegionBoundaryInsideInstruction() => Disassembly.Verify("""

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
            IL_0000:  ldc.i4     0x0
            IL_0005:  pop
            IL_0006:  endfinally
            IL_0007:  ret
            IL_0008:  
            // Exception count 1
            .try IL_0000 to 1 finally handler IL_0006 to IL_0007
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle start = il.DefineLabel(), middle = il.DefineLabel(), handler = il.DefineLabel(), end = il.DefineLabel();
        il.MarkLabel(start);
        il.OpCode(ILOpCode.Ldc_i4);
        il.MarkLabel(middle);
        il.CodeBuilder.WriteInt32(0);
        il.OpCode(ILOpCode.Pop);
        il.MarkLabel(handler);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(end);
        il.OpCode(ILOpCode.Ret);
        cf.AddFinallyRegion(start, middle, handler, end);
    }));

    [Fact]
    public void HandlerAtEndOfCode() => Disassembly.Verify("""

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
            // Code size       3 (0x3)
            .maxstack  8
            .try
            {
              IL_0000:  nop
              IL_0001:  ret

            }  // end .try
            finally
            {
              IL_0002:  endfinally
            }  // end handler
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Method((image, il, cf) =>
    {
        LabelHandle start = il.DefineLabel(), handler = il.DefineLabel(), end = il.DefineLabel();
        il.MarkLabel(start);
        il.OpCode(ILOpCode.Nop);
        il.OpCode(ILOpCode.Ret);
        il.MarkLabel(handler);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(end);
        cf.AddFinallyRegion(start, handler, handler, end);
    }));

    [Fact]
    public void ShowTokens()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        var controlFlow = new ControlFlowBuilder();
        image.AddStaticMethod("M", il =>
        {
            var (ts, te, hs, he) = TryBlock(il, ILOpCode.Leave_s, pop: true);
            controlFlow.AddCatchRegion(ts, te, hs, he, image.CoreType("System", "Exception"));
        }, controlFlow: controlFlow);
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
              .method /*06000001*/ public hidebysig static 
                      void  M() cil managed
              {
                // Code size       7 (0x7)
                .maxstack  8
                IL_0000:  nop
                IL_0001:  leave.s    IL_0006

                IL_0003:  pop
                IL_0004:  leave.s    IL_0006

                IL_0006:  ret
                IL_0007:  
                // Exception count 1
                .try IL_0000 to IL_0003 catch [System.Runtime/*23000001*/]System.Exception/*01000002*/ handler IL_0003 to IL_0006
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ShowTokens = true, RawExceptionHandling = true });
    }
}
