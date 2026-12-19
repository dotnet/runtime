// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class MethodTests
{
    private static TestImage TypeWithMethods()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        return image;
    }

    private static void Ret(InstructionEncoder il) => il.OpCode(ILOpCode.Ret);

    [Fact]
    public void Accessibility()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("PrivateScope", MethodAttributes.PrivateScope | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("Private", MethodAttributes.Private | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("FamANDAssem", MethodAttributes.FamANDAssem | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("Assembly", MethodAttributes.Assembly | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("Family", MethodAttributes.Family | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("FamORAssem", MethodAttributes.FamORAssem | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
        image.AddMethod("Public", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret);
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
              .method privatescope static void  PrivateScope$PST06000001() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::PrivateScope

              .method private static void  Private() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Private

              .method famandassem static void  FamANDAssem() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::FamANDAssem

              .method assembly static void  Assembly() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Assembly

              .method family static void  Family() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Family

              .method famorassem static void  FamORAssem() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::FamORAssem

              .method public static void  Public() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Public

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void VirtualFlags()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.Abstract, image.ObjectType);
        image.AddMethod("Final", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot | MethodAttributes.HideBySig,
            TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
        image.AddMethod("Abstract", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract | MethodAttributes.CheckAccessOnOverride,
            TestImage.VoidMethodSignature(isInstanceMethod: true));
        image.AddMethod("Strict", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.ReuseSlot,
            TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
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

            .class public abstract auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public hidebysig newslot virtual final 
                      instance void  Final() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Final

              .method public abstract strict virtual 
                      instance void  Abstract() cil managed
              {
              } // end of method C::Abstract

              .method public virtual instance void  Strict() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Strict

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void SpecialFlags()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,
            TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
        image.AddMethod("Unmanaged", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.UnmanagedExport | MethodAttributes.RequireSecObject,
            TestImage.VoidMethodSignature(), Ret);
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
              .method public hidebysig specialname rtspecialname 
                      instance void  .ctor() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::.ctor

              .method public static unmanagedexp reqsecobj 
                      void  Unmanaged() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Unmanaged

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ImplementationFlags()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("Native", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            implementation: MethodImplAttributes.Native | MethodImplAttributes.Unmanaged | MethodImplAttributes.PreserveSig);
        image.AddMethod("Runtime", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            implementation: MethodImplAttributes.Runtime | MethodImplAttributes.InternalCall);
        image.AddMethod("Optil", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            implementation: MethodImplAttributes.OPTIL);
        image.AddMethod("Flags", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            image.AddBody(Ret), MethodImplAttributes.IL | MethodImplAttributes.Managed | MethodImplAttributes.Synchronized | MethodImplAttributes.NoInlining
            | MethodImplAttributes.NoOptimization | MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization
            | MethodImplAttributes.ForwardRef);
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
              .method public static void  Native() native unmanaged preservesig
              {
                //  Unmanaged TargetRVA = 0x00000000
              } // end of method C::Native

              .method public static void  Runtime() runtime managed internalcall
              {
              } // end of method C::Runtime

              .method public static void  Optil() optil managed
              {
              } // end of method C::Optil

              .method public static void  Flags() cil managed forwardref synchronized noinlining aggressiveinlining nooptimization aggressiveoptimization
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Flags

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Async()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("Async", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(),
            image.AddBody(Ret), MethodImplAttributes.IL | (MethodImplAttributes)0x2000);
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
              .method public static void  Async() cil managed async
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Async

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void EntryPoint()
    {
        TestImage image = TypeWithMethods();
        MethodDefinitionHandle main = image.AddStaticMethod("Main", Ret);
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
              .method public hidebysig static void  Main() cil managed
              {
                .entrypoint
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Main

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(entryPoint: main));
    }

    [Fact]
    public void MaxStack()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("NoInit", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret,
            maxStack: 100, bodyAttributes: MethodBodyAttributes.None);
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
              .method public static void  NoInit() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  100
                IL_0000:  ret
              } // end of method C::NoInit

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void TinyBody()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("Tiny", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), Ret,
            maxStack: 8, bodyAttributes: MethodBodyAttributes.None);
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
              .method public static void  Tiny() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Tiny

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void CallingConventions()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("Instance", MethodAttributes.Public, TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
        var explicitThis = new BlobBuilder();
        explicitThis.WriteBytes(new byte[] {(byte)(SignatureAttributes.Instance | SignatureAttributes.ExplicitThis), 1, (byte)SignatureTypeCode.Void, (byte)SignatureTypeKind.Class,
            (byte)CodedIndex.TypeDefOrRefOrSpec(MetadataTokens.TypeDefinitionHandle(2)) });
        image.AddMethod("Explicit", MethodAttributes.Public, explicitThis, Ret);
        image.AddMethod("VarArg", MethodAttributes.Public | MethodAttributes.Static, TestImage.Signature(e =>
            e.MethodSignature(SignatureCallingConvention.VarArgs).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())), Ret);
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
              .method public instance void  Instance() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Instance

              .method public explicit instance void  Explicit(class N.C A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Explicit

              .method public static vararg void  VarArg(int32 A_0) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::VarArg

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ReturnAndParameterTypes()
    {
        TestImage image = TypeWithMethods();
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.Signature(e =>
            e.MethodSignature().Parameters(3, r => r.Type().String(), p =>
            {
                p.AddParameter().Type().Int32();
                p.AddParameter().Type(isByRef: true).Object();
                p.AddParameter().Type().SZArray().Byte();
            })), il => { il.OpCode(ILOpCode.Ldnull); il.OpCode(ILOpCode.Ret); });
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
              .method public static string  M(int32 A_0,
                                              object& A_1,
                                              uint8[] A_2) cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldnull
                IL_0001:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodImplOverride()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle disposable = image.CoreType("System", "IDisposable");
        image.Metadata.AddInterfaceImplementation(type, disposable);
        MethodDefinitionHandle body = image.AddMethod("System.IDisposable.Dispose",
            MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot | MethodAttributes.HideBySig,
            TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
        MemberReferenceHandle dispose = image.AddMemberReference(disposable, "Dispose", TestImage.VoidMethodSignature(isInstanceMethod: true));
        image.Metadata.AddMethodImplementation(type, body, dispose);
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
                   implements [System.Runtime]System.IDisposable
            {
              .method private hidebysig newslot virtual final 
                      instance void  System.IDisposable.Dispose() cil managed
              {
                .override [System.Runtime]System.IDisposable::Dispose
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::System.IDisposable.Dispose

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodImplOverride_FromOtherMethod()
    {
        var image = new TestImage();
        TypeDefinitionHandle b = image.AddType("N", "B", TypeAttributes.Public | TypeAttributes.Abstract, image.ObjectType);
        MethodDefinitionHandle baseMethod = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract | MethodAttributes.NewSlot,
            TestImage.VoidMethodSignature(isInstanceMethod: true));
        TypeDefinitionHandle d = image.AddType("N", "D", TypeAttributes.Public, b);
        MethodDefinitionHandle impl = image.AddMethod("Other", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot,
            TestImage.VoidMethodSignature(isInstanceMethod: true), Ret);
        image.Metadata.AddMethodImplementation(d, impl, baseMethod);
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

            .class public abstract auto ansi N.B
                   extends [System.Runtime]System.Object
            {
              .method public newslot abstract virtual 
                      instance void  M() cil managed
              {
              } // end of method B::M

            } // end of class N.B

            .class public auto ansi N.D
                   extends N.B
            {
              .method public newslot virtual instance void 
                      Other() cil managed
              {
                .override N.B::M
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method D::Other

            } // end of class N.D


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MethodCustomAttribute()
    {
        TestImage image = TypeWithMethods();
        MethodDefinitionHandle method = image.AddStaticMethod("M", Ret);
        image.AddAttribute(method, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
    public void NoIL()
    {
        TestImage image = TypeWithMethods();
        image.AddStaticMethod("M", il => { il.OpCode(ILOpCode.Nop); il.OpCode(ILOpCode.Ret); });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING




            """, image.Build(), new Options { NoIL = true });
    }

    [Fact]
    public void ShowBytes()
    {
        TestImage image = TypeWithMethods();
        image.AddStaticMethod("M", il => { il.LoadConstantI4(1000); il.OpCode(ILOpCode.Pop); il.OpCode(ILOpCode.Ret); });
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
              // SIG: 00 00 01
              {
                // Method begins at RVA 0x2050
                // Code size       7 (0x7)
                .maxstack  8
                IL_0000:  /* 20   | 000003E8         */ ldc.i4     0x3e8
                IL_0005:  /* 26   |                  */ pop
                IL_0006:  /* 2A   |                  */ ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ShowBytes = true });
    }

    [Fact]
    public void ShowTokens()
    {
        TestImage image = TypeWithMethods();
        MethodDefinitionHandle callee = image.AddStaticMethod("Callee", Ret);
        image.AddStaticMethod("Caller", il => { il.Call(callee); il.OpCode(ILOpCode.Ret); });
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
                      void  Callee() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Callee

              .method /*06000002*/ public hidebysig static 
                      void  Caller() cil managed
              {
                // Code size       6 (0x6)
                .maxstack  8
                IL_0000:  call       void N.C/*02000002*/::Callee() /* 06000001 */
                IL_0005:  ret
              } // end of method C::Caller

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ShowTokens = true });
    }

    [Fact]
    public void BodyOutsideImage()
    {
        TestImage image = TypeWithMethods();
        image.AddStaticMethod("M", Ret);
        image.AddMethod("Bad", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), 0x7FFF0);
        Disassembly.VerifyErrors("""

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
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

              .method public static void  Bad() cil managed
              {
              } // end of method C::Bad

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, "INVALID METHOD ADDRESS: 0x00000000 (RVA: 0x00082040)" + Environment.NewLine, image.Build(), succeeds: true);
    }
}
