// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class TypeDefinitionTests
{
    private static byte[] SingleType(TypeAttributes attributes, string ns = "N", string name = "C", bool valueType = false)
    {
        var image = new TestImage();
        image.AddType(ns, name, attributes, valueType ? image.ValueType : image.ObjectType);
        return image.Build();
    }

    [Fact]
    public void PublicClass()
    {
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

            .class public auto ansi beforefieldinit N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.BeforeFieldInit));
    }

    [Fact]
    public void PrivateClass_NoNamespace()
    {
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

            .class private auto ansi C
                   extends [System.Runtime]System.Object
            {
            } // end of class C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.NotPublic, ns: ""));
    }

    [Fact]
    public void AbstractSealedClass()
    {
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

            .class public abstract auto ansi sealed N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed));
    }

    [Fact]
    public void Interface()
    {
        var image = new TestImage();
        image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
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

            .class interface public abstract auto ansi N.I
            {
            } // end of class N.I


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Layout_Sequential()
    {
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

            .class public sequential ansi sealed N.C
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed, valueType: true));
    }

    [Fact]
    public void Layout_Explicit()
    {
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

            .class public explicit ansi sealed N.C
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.ExplicitLayout | TypeAttributes.Sealed, valueType: true));
    }

    [Fact]
    public void Layout_PackAndSize()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "S", TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed, image.ValueType);
        image.Metadata.AddTypeLayout(type, 4, 16);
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

            .class public sequential ansi sealed N.S
                   extends [System.Runtime]System.ValueType
            {
              .pack 4
              .size 16
            } // end of class N.S


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void StringFormat_Ansi()
    {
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
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.AnsiClass));
    }

    [Fact]
    public void StringFormat_Unicode()
    {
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

            .class public auto unicode N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.UnicodeClass));
    }

    [Fact]
    public void StringFormat_Auto()
    {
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

            .class public auto autochar N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.AutoClass));
    }

    [Fact]
    public void StringFormat_Custom()
    {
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

            .class public auto N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.CustomFormatClass));
    }

    [Fact]
    public void SpecialFlags()
    {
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

            .class public auto ansi import windowsruntime serializable specialname rtspecialname N.C
                   extends [System.Runtime]System.Object
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public | TypeAttributes.SpecialName | TypeAttributes.RTSpecialName
            | TypeAttributes.Import | TypeAttributes.Serializable | TypeAttributes.WindowsRuntime));
    }

    [Fact]
    public void Enum()
    {
        var image = new TestImage();
        image.AddType("N", "E", TypeAttributes.Public | TypeAttributes.Sealed, image.CoreType("System", "Enum"));
        image.AddField("value__", FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName, t => t.Int32());
        FieldDefinitionHandle a = image.AddField("A", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
            t => t.Type(MetadataTokens.TypeDefinitionHandle(2), isValueType: true));
        image.Metadata.AddConstant(a, 1);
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

            .class public auto ansi sealed N.E
                   extends [System.Runtime]System.Enum
            {
              .field public specialname rtspecialname int32 value__
              .field public static literal valuetype N.E A = int32(0x00000001)
            } // end of class N.E


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void Interfaces()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddInterfaceImplementation(type, image.CoreType("System", "IDisposable"));
        image.Metadata.AddInterfaceImplementation(type, image.CoreType("System.Collections", "IEnumerable"));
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
                   implements [System.Runtime]System.IDisposable,
                              [System.Runtime]System.Collections.IEnumerable
            {
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void InterfaceImplementationCustomAttribute()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        InterfaceImplementationHandle impl = image.Metadata.AddInterfaceImplementation(type, image.CoreType("System", "IDisposable"));
        image.AddAttribute(impl, image.AttributeConstructor("System", "ObsoleteAttribute"));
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
              .interfaceimpl type [System.Runtime]System.IDisposable
              .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void BaseTypeDefinedInModule()
    {
        var image = new TestImage();
        TypeDefinitionHandle b = image.AddType("N", "B", TypeAttributes.Public, image.ObjectType);
        image.AddType("N", "D", TypeAttributes.Public, b);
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

            .class public auto ansi N.B
                   extends [System.Runtime]System.Object
            {
            } // end of class N.B

            .class public auto ansi N.D
                   extends N.B
            {
            } // end of class N.D


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void NestedTypes()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "Outer", TypeAttributes.Public, image.ObjectType);
        TypeAttributes[] visibilities =
        [
            TypeAttributes.NestedPublic, TypeAttributes.NestedPrivate, TypeAttributes.NestedFamily,
            TypeAttributes.NestedAssembly, TypeAttributes.NestedFamANDAssem, TypeAttributes.NestedFamORAssem,
        ];
        foreach (TypeAttributes visibility in visibilities)
        {
            TypeDefinitionHandle nested = image.AddType("", visibility.ToString(), visibility, image.ObjectType);
            image.Metadata.AddNestedType(nested, outer);
        }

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

            .class public auto ansi N.Outer
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public NestedPublic
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedPublic

              .class auto ansi nested private NestedPrivate
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedPrivate

              .class auto ansi nested family NestedFamily
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamily

              .class auto ansi nested assembly NestedAssembly
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedAssembly

              .class auto ansi nested famandassem NestedFamANDAssem
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamANDAssem

              .class auto ansi nested famorassem NestedFamORAssem
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamORAssem

            } // end of class N.Outer


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void DeeplyNestedType()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "A", TypeAttributes.Public, image.ObjectType);
        TypeDefinitionHandle middle = image.AddType("", "B", TypeAttributes.NestedPublic, image.ObjectType);
        TypeDefinitionHandle inner = image.AddType("", "C", TypeAttributes.NestedPublic, image.ObjectType);
        image.Metadata.AddNestedType(middle, outer);
        image.Metadata.AddNestedType(inner, middle);
        image.AddField("f", FieldAttributes.Public, t => t.Type(inner, isValueType: false));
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

            .class public auto ansi N.A
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public B
                     extends [System.Runtime]System.Object
              {
                .class auto ansi nested public C
                       extends [System.Runtime]System.Object
                {
                  .field public class N.A/B/C f
                } // end of class C

              } // end of class B

            } // end of class N.A


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void NameNeedsQuotes()
    {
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

            .class public auto ansi 'My.Name space'.'class'
                   extends [System.Runtime]System.Object
            {
            } // end of class 'My.Name space'.'class'


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public, ns: "My.Name space", name: "class"));
    }

    [Fact]
    public void NameWithEscapes()
    {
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

            .class public auto ansi 'a\'b\\c\td'
                   extends [System.Runtime]System.Object
            {
            } // end of class 'a\'b\\c\td'


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, SingleType(TypeAttributes.Public, ns: "", name: "a'b\\c\td"));
    }

    [Fact]
    public void GlobalField()
    {
        var image = new TestImage();
        image.AddField("g", FieldAttributes.Public | FieldAttributes.Static, t => t.Int32());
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


            // ================== GLOBAL FIELDS ==========================

            .field public static int32 g

            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void GlobalMethod()
    {
        var image = new TestImage();
        image.AddStaticMethod("M", il => il.OpCode(ILOpCode.Ret));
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


            // ================== GLOBAL METHODS =========================

            .method public hidebysig static void  M() cil managed
            {
              // Code size       1 (0x1)
              .maxstack  8
              IL_0000:  ret
            } // end of global method M


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void TypeCustomAttribute()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddAttribute(type, image.AttributeConstructor("System", "SerializableAttribute"));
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
              .custom instance void [System.Runtime]System.SerializableAttribute::.ctor() = ( 01 00 00 00 ) 
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void MultipleTypesInNamespaces()
    {
        var image = new TestImage();
        image.AddType("A", "X", TypeAttributes.Public, image.ObjectType);
        image.AddType("A", "Y", TypeAttributes.Public, image.ObjectType);
        image.AddType("B", "Z", TypeAttributes.Public, image.ObjectType);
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

            .class public auto ansi A.X
                   extends [System.Runtime]System.Object
            {
            } // end of class A.X

            .class public auto ansi A.Y
                   extends [System.Runtime]System.Object
            {
            } // end of class A.Y

            .class public auto ansi B.Z
                   extends [System.Runtime]System.Object
            {
            } // end of class B.Z


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }

    [Fact]
    public void ForwardDeclarations()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddField("f", FieldAttributes.Public, t => t.Int32());
        TypeDefinitionHandle nested = image.AddType("", "D", TypeAttributes.NestedPublic, image.ObjectType);
        image.Metadata.AddNestedType(nested, outer);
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

            //
            // ============== CLASS STRUCTURE DECLARATION ==================
            //
            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public D
                     extends [System.Runtime]System.Object
              {
              } // end of class D

            } // end of class N.C


            // =============================================================


            // =============== CLASS MEMBERS DECLARATION ===================
            //   note that class flags, 'extends' and 'implements' clauses
            //          are provided here for information only

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public D
                     extends [System.Runtime]System.Object
              {
              } // end of class D

              .field public int32 f
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), new Options { ForwardDeclarations = true });
    }
}
