// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ParameterTests
{
    private static TestImage MethodWithInt32Parameters(int count, out MethodDefinitionHandle method)
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.Signature(e =>
            e.MethodSignature().Parameters(count, r => r.Void(), p =>
            {
                for (int i = 0; i < count; i++)
                {
                    p.AddParameter().Type().Int32();
                }
            })), il => il.OpCode(ILOpCode.Ret));
        return image;
    }

    [Fact]
    public void Names()
    {
        TestImage image = MethodWithInt32Parameters(2, out _);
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
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void UnnamedParameters()
    {
        TestImage image = MethodWithInt32Parameters(2, out _);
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
              .method public static void  M(int32 A_0,
                                            int32 A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Attributes()
    {
        TestImage image = MethodWithInt32Parameters(4, out _);
        image.Metadata.AddParameter(ParameterAttributes.In, image.String("a"), 1);
        image.Metadata.AddParameter(ParameterAttributes.Out, image.String("b"), 2);
        image.Metadata.AddParameter(ParameterAttributes.Optional, image.String("c"), 3);
        image.Metadata.AddParameter(ParameterAttributes.In | ParameterAttributes.Out | ParameterAttributes.Optional, image.String("d"), 4);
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
              .method public static void  M([in] int32 a,
                                            [out] int32 b,
                                            [opt] int32 c,
                                            [in][out][opt] int32 d) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void DefaultValues()
    {
        TestImage image = MethodWithInt32Parameters(2, out _);
        ParameterHandle a = image.Metadata.AddParameter(ParameterAttributes.Optional | ParameterAttributes.HasDefault, image.String("a"), 1);
        ParameterHandle b = image.Metadata.AddParameter(ParameterAttributes.Optional | ParameterAttributes.HasDefault, image.String("b"), 2);
        image.Metadata.AddConstant(a, 42);
        image.Metadata.AddConstant(b, null);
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
              .method public static void  M([opt] int32 a,
                                            [opt] int32 b) cil managed
              {
                .param [1] = int32(0x0000002A)
                .param [2] = nullref
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ReturnValueParameter()
    {
        TestImage image = MethodWithInt32Parameters(0, out _);
        ParameterHandle ret = image.Metadata.AddParameter(ParameterAttributes.HasFieldMarshal, default, 0);
        image.Metadata.AddMarshallingDescriptor(ret, image.Blob(0x02));
        image.AddAttribute(ret, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
              .method public static void 
                      marshal( bool) 
                      M() cil managed
              {
                .param [0]
                .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ParameterCustomAttribute()
    {
        TestImage image = MethodWithInt32Parameters(1, out _);
        ParameterHandle p = image.Metadata.AddParameter(0, image.String("p"), 1);
        image.AddAttribute(p, image.AttributeConstructor("System", "ParamArrayAttribute"));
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
              .method public static void  M(int32 p) cil managed
              {
                .param [1]
                .custom instance void [System.Runtime]System.ParamArrayAttribute::.ctor() = ( 01 00 00 00 ) 
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ParameterMarshal()
    {
        TestImage image = MethodWithInt32Parameters(1, out _);
        ParameterHandle p = image.Metadata.AddParameter(ParameterAttributes.HasFieldMarshal, image.String("p"), 1);
        image.Metadata.AddMarshallingDescriptor(p, image.Blob(0x04));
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
              .method public static void  M(int32  marshal( unsigned int8) p) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void KeywordNames()
    {
        TestImage image = MethodWithInt32Parameters(2, out _);
        image.Metadata.AddParameter(0, image.String("value"), 1);
        image.Metadata.AddParameter(0, image.String("int32"), 2);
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
              .method public static void  M(int32 'value',
                                            int32 'int32') cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
