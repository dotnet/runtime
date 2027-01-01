// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class GenericTests
{
    [Fact]
    public void GenericType()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C`2", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddGenericParameter(type, 0, image.String("T"), 0);
        image.Metadata.AddGenericParameter(type, 0, image.String("U"), 1);
        image.AddField("t", FieldAttributes.Public, t => t.GenericTypeParameter(0));
        image.AddField("u", FieldAttributes.Public, t => t.GenericTypeParameter(1));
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

            .class public auto ansi N.C`2<T,U>
                   extends [System.Runtime]System.Object
            {
              .field public !T t
              .field public !U u
            } // end of class N.C`2


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Variance()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "I`2", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        image.Metadata.AddGenericParameter(type, GenericParameterAttributes.Covariant, image.String("TOut"), 0);
        image.Metadata.AddGenericParameter(type, GenericParameterAttributes.Contravariant, image.String("TIn"), 1);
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


            // =============== CLASS MEMBERS DECLARATION ===================

            .class interface public abstract auto ansi N.I`2<+ TOut,- TIn>
            {
            } // end of class N.I`2


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void SpecialConstraints()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C`3", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddGenericParameter(type, GenericParameterAttributes.ReferenceTypeConstraint | GenericParameterAttributes.DefaultConstructorConstraint, image.String("R"), 0);
        image.Metadata.AddGenericParameter(type, GenericParameterAttributes.NotNullableValueTypeConstraint | GenericParameterAttributes.DefaultConstructorConstraint, image.String("V"), 1);
        image.Metadata.AddGenericParameter(type, (GenericParameterAttributes)0x20, image.String("S"), 2);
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

            .class public auto ansi N.C`3<class .ctor R,valuetype .ctor V,byreflike S>
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C`3


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void TypeConstraints()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C`1", TypeAttributes.Public, image.ObjectType);
        GenericParameterHandle t = image.Metadata.AddGenericParameter(type, 0, image.String("T"), 0);
        image.Metadata.AddGenericParameterConstraint(t, image.CoreType("System", "IDisposable"));
        image.Metadata.AddGenericParameterConstraint(t, image.CoreType("System", "ICloneable"));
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

            .class public auto ansi N.C`1<([System.Runtime]System.IDisposable, [System.Runtime]System.ICloneable) T>
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C`1


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void GenericParameterCustomAttributes()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C`1", TypeAttributes.Public, image.ObjectType);
        GenericParameterHandle t = image.Metadata.AddGenericParameter(type, 0, image.String("T"), 0);
        GenericParameterConstraintHandle constraint = image.Metadata.AddGenericParameterConstraint(t, image.CoreType("System", "IDisposable"));
        image.AddAttribute(t, image.AttributeConstructor("System", "ObsoleteAttribute"));
        image.AddAttribute(constraint, image.AttributeConstructor("System", "CLSCompliantAttribute"));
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

            .class public auto ansi N.C`1<([System.Runtime]System.IDisposable) T>
                   extends [System.Runtime]System.Object
            {
              .param type T 
                .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
              .param constraint   T, [System.Runtime]System.IDisposable
                .custom instance void [System.Runtime]System.CLSCompliantAttribute::.ctor() = ( 01 00 00 00 ) 
            } // end of class N.C`1


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void GenericMethod()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.Signature(e =>
            e.MethodSignature(genericParameterCount: 1).Parameters(1, r => r.Type().GenericMethodTypeParameter(0), p => p.AddParameter().Type().GenericMethodTypeParameter(0))),
            il => { il.LoadArgument(0); il.OpCode(ILOpCode.Ret); });
        GenericParameterHandle t = image.Metadata.AddGenericParameter(method, GenericParameterAttributes.NotNullableValueTypeConstraint, image.String("T"), 0);
        image.Metadata.AddGenericParameterConstraint(t, image.ValueType);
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
              .method public static !!T  M<valuetype ([System.Runtime]System.ValueType) T>(!!T A_0) cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldarg.0
                IL_0001:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void GenericInstanceBaseType()
    {
        var image = new TestImage();
        TypeReferenceHandle list = image.Metadata.AddTypeReference(image.CoreLibrary, image.String("System.Collections.Generic"), image.String("List`1"));
        var spec = new BlobBuilder();
        new BlobEncoder(spec).TypeSpecificationSignature().GenericInstantiation(list, 1, isValueType: false).AddArgument().Int32();
        TypeSpecificationHandle instance = image.Metadata.AddTypeSpecification(image.Blob(spec));
        image.AddType("N", "C", TypeAttributes.Public, instance);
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
                   extends class [System.Runtime]System.Collections.Generic.List`1<int32>
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodSpecification()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle generic = image.AddMethod("Id", MethodAttributes.Public | MethodAttributes.Static, TestImage.Signature(e =>
            e.MethodSignature(genericParameterCount: 1).Parameters(1, r => r.Type().GenericMethodTypeParameter(0), p => p.AddParameter().Type().GenericMethodTypeParameter(0))),
            il => { il.LoadArgument(0); il.OpCode(ILOpCode.Ret); });
        image.Metadata.AddGenericParameter(generic, 0, image.String("T"), 0);
        var instantiation = new BlobBuilder();
        new BlobEncoder(instantiation).MethodSpecificationSignature(1).AddArgument().String();
        MethodSpecificationHandle spec = image.Metadata.AddMethodSpecification(generic, image.Blob(instantiation));
        image.AddStaticMethod("Caller", il => { il.OpCode(ILOpCode.Ldnull); il.Call(spec); il.OpCode(ILOpCode.Pop); il.OpCode(ILOpCode.Ret); });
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
              .method public static !!T  Id<T>(!!T A_0) cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldarg.0
                IL_0001:  ret
              } // end of method C::Id

              .method public hidebysig static void  Caller() cil managed
              {
                // Code size       8 (0x8)
                .maxstack  8
                IL_0000:  ldnull
                IL_0001:  call       !!0 N.C::Id<string>(!!0)
                IL_0006:  pop
                IL_0007:  ret
              } // end of method C::Caller

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void NestedGenericType()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "Outer`1", TypeAttributes.Public, image.ObjectType);
        TypeDefinitionHandle inner = image.AddType("", "Inner", TypeAttributes.NestedPublic, image.ObjectType);
        image.AddField("f", FieldAttributes.Public, t => t.GenericTypeParameter(0));
        image.Metadata.AddNestedType(inner, outer);
        image.Metadata.AddGenericParameter(outer, 0, image.String("T"), 0);
        image.Metadata.AddGenericParameter(inner, 0, image.String("T"), 0);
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

            .class public auto ansi N.Outer`1<T>
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public Inner<T>
                     extends [System.Runtime]System.Object
              {
                .field public !T f
              } // end of class Inner

            } // end of class N.Outer`1


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
