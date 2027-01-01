// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class OptionsTests
{
    /// <summary>
    /// A global method, the class N.C with members of several accessibilities, a nested class and an attribute, and the
    /// class N.D whose method has an overload.
    /// </summary>
    private static TestImage Members()
    {
        var image = new TestImage();
        image.AddStaticMethod("Global", il => il.OpCode(ILOpCode.Ret));
        TypeDefinitionHandle c = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddAttribute(c, image.AttributeConstructor("N", "A"));
        image.AddField("Public", FieldAttributes.Public, t => t.Int32());
        image.AddField("Private", FieldAttributes.Private, t => t.Int32());
        image.AddField("Family", FieldAttributes.Family, t => t.Int32());
        image.AddField("Assembly", FieldAttributes.Assembly, t => t.Int32());
        image.AddField("FamANDAssem", FieldAttributes.FamANDAssem, t => t.Int32());
        image.AddField("FamORAssem", FieldAttributes.FamORAssem, t => t.Int32());
        image.AddField("PrivateScope", FieldAttributes.PrivateScope, t => t.Int32());
        image.AddMethod("PublicMethod", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il =>
        {
            il.LoadString(image.Metadata.GetOrAddUserString("<&>"));
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Ret);
        });
        image.AddMethod("PrivateMethod", MethodAttributes.Private | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        TypeDefinitionHandle nested = image.AddType("", "Nested", TypeAttributes.NestedPrivate, image.ObjectType);
        image.Metadata.AddNestedType(nested, c);
        image.AddType("N", "D", TypeAttributes.NotPublic, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32())), il => il.OpCode(ILOpCode.Ret));
        return image;
    }

    [Fact]
    public void PublicOnly() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING

        // Only shown items having accessibility: Public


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


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  Global() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method Global


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
          .field public int32 Public
          .method public static void  PublicMethod() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::PublicMethod

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Visibility = MemberVisibility.Public });

    [Fact]
    public void PrivateOnly() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING

        // Only shown items having accessibility: Private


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


        // ================== GLOBAL METHODS =========================


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================

        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
        } // end of class N.D


        // =============================================================

        .custom (N.C) instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Visibility = MemberVisibility.Private });

    [Fact]
    public void FamilyAndAssemblyVisibilities() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING

        // Only shown items having accessibility: Family Assembly FamilyANDAssembly PrivateScope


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


        // ================== GLOBAL METHODS =========================


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================


        // =============================================================

        .custom (N.C) instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options
    {
        Visibility = MemberVisibility.Family | MemberVisibility.Assembly | MemberVisibility.FamilyAndAssembly |
            MemberVisibility.FamilyOrAssembly | MemberVisibility.PrivateScope,
    });

    [Fact]
    public void ItemClass() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

          .field public int32 Public
          .field private int32 Private
          .field family int32 Family
          .field assembly int32 Assembly
          .field famandassem int32 FamANDAssem
          .field famorassem int32 FamORAssem
          .field privatescope int32 PrivateScope$PST04000007
          .method public static void  PublicMethod() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::PublicMethod

          .method private static void  PrivateMethod() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::PrivateMethod

        } // end of class N.C

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Item = new ItemFilter("N.C") });

    [Fact]
    public void ItemNestedClass() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

        } // end of class N.C

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Item = new ItemFilter("N.C/Nested") });

    [Fact]
    public void ItemMethod() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

          .method public static void  M(int32 A_0) cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

        } // end of class N.D

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Item = new ItemFilter("N.D", "M") });

    [Fact]
    public void ItemMethodWithSignature() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
          .method public static void  M(int32 A_0) cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

        } // end of class N.D

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Item = new ItemFilter("N.D", "M", "void(int32)") });

    [Fact]
    public void ItemNotFound() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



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


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  Global() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method Global


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================


        // =============================================================

        .custom (N.C) instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { Item = new ItemFilter("N.Missing") });

    [Fact]
    public void NoCustomAttributes() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING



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


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  Global() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method Global


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

          .field public int32 Public
          .field private int32 Private
          .field family int32 Family
          .field assembly int32 Assembly
          .field famandassem int32 FamANDAssem
          .field famorassem int32 FamORAssem
          .field privatescope int32 PrivateScope$PST04000007
          .method public static void  PublicMethod() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::PublicMethod

          .method private static void  PrivateMethod() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::PrivateMethod

        } // end of class N.C

        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

          .method public static void  M(int32 A_0) cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

        } // end of class N.D


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { NoCustomAttributes = true });

    [Fact]
    public void NoIL() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING




        """, Members().Build(), new Options { NoIL = true });

    [Fact]
    public void ForwardDeclarations() => Disassembly.Verify("""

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
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

        } // end of class N.C

        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
        } // end of class N.D


        // =============================================================


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  Global() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method Global


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================
        //   note that class flags, 'extends' and 'implements' clauses
        //          are provided here for information only

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

          .field public int32 Public
          .field private int32 Private
          .field family int32 Family
          .field assembly int32 Assembly
          .field famandassem int32 FamANDAssem
          .field famorassem int32 FamORAssem
          .field privatescope int32 PrivateScope$PST04000007
          .method public static void  PublicMethod() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::PublicMethod

          .method private static void  PrivateMethod() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::PrivateMethod

        } // end of class N.C

        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

          .method public static void  M(int32 A_0) cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

        } // end of class N.D


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { ForwardDeclarations = true });

    [Fact]
    public void QuoteAllNames() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}



        // Metadata version: v4.0.30319
        .assembly extern 'System.Runtime'
        {
          .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
          .ver 10:0:0:0
        }
        .assembly 'test'
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module 'test.dll'
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  'Global'() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method 'Global'


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi 'N'.'C'
               extends ['System.Runtime']'System'.'Object'
        {
          .custom instance void ['System.Runtime']'N'.'A'::.ctor() = ( 01 00 00 00 ) 
          .class auto ansi nested private 'Nested'
                 extends ['System.Runtime']'System'.'Object'
          {
          } // end of class 'Nested'

          .field public int32 'Public'
          .field private int32 'Private'
          .field family int32 'Family'
          .field assembly int32 'Assembly'
          .field famandassem int32 'FamANDAssem'
          .field famorassem int32 'FamORAssem'
          .field privatescope int32 'PrivateScope$PST04000007'
          .method public static void  'PublicMethod'() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method 'C'::'PublicMethod'

          .method private static void  'PrivateMethod'() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method 'C'::'PrivateMethod'

        } // end of class 'N'.'C'

        .class private auto ansi 'N'.'D'
               extends ['System.Runtime']'System'.'Object'
        {
          .method public static void  'M'() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method 'D'::'M'

          .method public static void  'M'(int32 'A_0') cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method 'D'::'M'

        } // end of class 'N'.'D'


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options { QuoteAllNames = true });

    [Fact]
    public void Html() => Disassembly.Verify("""
        <HTML>
        <HEAD>
        <TITLE> in<put>.dll - IL DASM</TITLE>
        </HEAD>
        <BODY>
        <FONT SIZE=3 FACE="Arial">
        <PRE>

        <FONT SIZE=4><B>
        <I><FONT COLOR=GREEN>//  .NET IL Disassembler.  Version {VERSION}</FONT></I>
        </B></FONT>

        <I><FONT COLOR=GREEN>
        </FONT></I>
        // Metadata version: v4.0.30319
        <B><FONT COLOR=NAVY>.assembly extern</FONT></B> <A NAME=A23000001>System.Runtime</A>
        {
          <B><FONT COLOR=NAVY>.publickeytoken</FONT></B> = (B0 3F 5F 7F 11 D5 0A 3A )                         <I><FONT COLOR=GREEN>// .?_....:</FONT></I>
          <B><FONT COLOR=NAVY>.ver</FONT></B> 10:0:0:0
        }
        <B><FONT COLOR=NAVY>.assembly</FONT></B> <A NAME=A20000001>test</A>
        {
          <B><FONT COLOR=NAVY>.hash algorithm</FONT></B> 0x00008004
          <B><FONT COLOR=NAVY>.ver</FONT></B> 0:0:0:0
        }
        <B><FONT COLOR=NAVY>.module</FONT></B> test.dll
        <I><FONT COLOR=GREEN>// MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}</FONT></I>
        <B><FONT COLOR=NAVY>.imagebase</FONT></B> 0x00400000
        <B><FONT COLOR=NAVY>.file alignment</FONT></B> 0x00000200
        <B><FONT COLOR=NAVY>.stackreserve</FONT></B> 0x00100000
        <B><FONT COLOR=NAVY>.subsystem</FONT></B> 0x0003       <I><FONT COLOR=GREEN>// WINDOWS_CUI</FONT></I>
        <B><FONT COLOR=NAVY>.corflags</FONT></B> 0x00000001<I><FONT COLOR=GREEN>    //  ILONLY</FONT></I>


        <I><FONT COLOR=GREEN>// ================== GLOBAL METHODS =========================</FONT></I>

        <A NAME=A06000001><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public hidebysig static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  Global()<B><FONT COLOR=NAVY> cil managed</FONT></B>
        {
          // Code size       1 (0x1)
          <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
          IL_0000:  <B><FONT COLOR=NAVY>ret</FONT></B>
        } <I><FONT COLOR=GREEN>// end of global method Global</FONT></I>


        <I><FONT COLOR=GREEN>// =============================================================</FONT></I>


        <I><FONT COLOR=GREEN>// =============== CLASS MEMBERS DECLARATION ===================</FONT></I>

        <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>public auto ansi </FONT></B>N.<A NAME=A02000002>C</A>
               <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
        {
          <B><FONT COLOR=NAVY>.custom</FONT></B> <B><FONT COLOR=NAVY>instance </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]N.A::.ctor() = ( 01 00 00 00 ) 
          <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>auto ansi nested private </FONT></B><A NAME=A02000003>Nested</A>
                 <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
          {
          } <I><FONT COLOR=GREEN>// end of class Nested</FONT></I>

          <A NAME=A04000001><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>public </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Public
          <A NAME=A04000002><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>private </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Private
          <A NAME=A04000003><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>family </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Family
          <A NAME=A04000004><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>assembly </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Assembly
          <A NAME=A04000005><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>famandassem </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> FamANDAssem
          <A NAME=A04000006><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>famorassem </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> FamORAssem
          <A NAME=A04000007><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>privatescope </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> PrivateScope$PST04000007
          <A NAME=A06000002><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  PublicMethod()<B><FONT COLOR=NAVY> cil managed</FONT></B>
          {
            // Code size       7 (0x7)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <B><FONT COLOR=NAVY>ldstr</FONT></B> "&lt;&&gt;"
            IL_0005:  <B><FONT COLOR=NAVY>pop</FONT></B>
            IL_0006:  <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method C::</FONT></I><I><FONT COLOR=GREEN>PublicMethod</FONT></I>

          <A NAME=A06000003><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>private static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  PrivateMethod()<B><FONT COLOR=NAVY> cil managed</FONT></B>
          {
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method C::</FONT></I><I><FONT COLOR=GREEN>PrivateMethod</FONT></I>

        } <I><FONT COLOR=GREEN>// end of class N.C</FONT></I>

        <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>private auto ansi </FONT></B>N.<A NAME=A02000004>D</A>
               <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
        {
          <A NAME=A06000004><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  M()<B><FONT COLOR=NAVY> cil managed</FONT></B>
          {
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method D::</FONT></I><I><FONT COLOR=GREEN>M</FONT></I>

          <A NAME=A06000005><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  M(<B><FONT COLOR=NAVY>int32</FONT></B> A_0)<B><FONT COLOR=NAVY> cil managed</FONT></B>
          {
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method D::</FONT></I><I><FONT COLOR=GREEN>M</FONT></I>

        } <I><FONT COLOR=GREEN>// end of class N.D</FONT></I>


        <I><FONT COLOR=GREEN>// =============================================================</FONT></I>

        <I><FONT COLOR=GREEN>// *********** DISASSEMBLY COMPLETE ***********************</FONT></I>
        </PRE>
        </BODY>
        </HTML>

        """, Members().Build(), new Options { Formatter = HtmlFormatter.Instance, InputFileName = "in<put>.dll" });

    [Fact]
    public void HtmlWithBytes() => Disassembly.Verify("""
        <HTML>
        <HEAD>
        <TITLE> <stream> - IL DASM</TITLE>
        </HEAD>
        <BODY>
        <FONT SIZE=3 FACE="Arial">
        <PRE>

        <FONT SIZE=4><B>
        <I><FONT COLOR=GREEN>//  .NET IL Disassembler.  Version {VERSION}</FONT></I>
        </B></FONT>

        <I><FONT COLOR=GREEN>
        </FONT></I>
        // Metadata version: v4.0.30319
        <B><FONT COLOR=NAVY>.assembly extern</FONT></B> <A NAME=A23000001>System.Runtime</A>
        {
          <B><FONT COLOR=NAVY>.publickeytoken</FONT></B> = (B0 3F 5F 7F 11 D5 0A 3A )                         <I><FONT COLOR=GREEN>// .?_....:</FONT></I>
          <B><FONT COLOR=NAVY>.ver</FONT></B> 10:0:0:0
        }
        <B><FONT COLOR=NAVY>.assembly</FONT></B> <A NAME=A20000001>test</A>
        {
          <B><FONT COLOR=NAVY>.hash algorithm</FONT></B> 0x00008004
          <B><FONT COLOR=NAVY>.ver</FONT></B> 0:0:0:0
        }
        <B><FONT COLOR=NAVY>.module</FONT></B> test.dll
        <I><FONT COLOR=GREEN>// MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}</FONT></I>
        <B><FONT COLOR=NAVY>.imagebase</FONT></B> 0x00400000
        <B><FONT COLOR=NAVY>.file alignment</FONT></B> 0x00000200
        <B><FONT COLOR=NAVY>.stackreserve</FONT></B> 0x00100000
        <B><FONT COLOR=NAVY>.subsystem</FONT></B> 0x0003       <I><FONT COLOR=GREEN>// WINDOWS_CUI</FONT></I>
        <B><FONT COLOR=NAVY>.corflags</FONT></B> 0x00000001<I><FONT COLOR=GREEN>    //  ILONLY</FONT></I>


        <I><FONT COLOR=GREEN>// ================== GLOBAL METHODS =========================</FONT></I>

        <A NAME=A06000001><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public hidebysig static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  Global()<B><FONT COLOR=NAVY> cil managed</FONT></B>
        <I><FONT COLOR=GREEN>// SIG: 00 00 01</FONT></I>
        {
        <I><FONT COLOR=GREEN>  // Method begins at RVA 0x2050</FONT></I>
          // Code size       1 (0x1)
          <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
          IL_0000:  <I><FONT COLOR=GREEN>/* 2A   |                  */</FONT></I> <B><FONT COLOR=NAVY>ret</FONT></B>
        } <I><FONT COLOR=GREEN>// end of global method Global</FONT></I>


        <I><FONT COLOR=GREEN>// =============================================================</FONT></I>


        <I><FONT COLOR=GREEN>// =============== CLASS MEMBERS DECLARATION ===================</FONT></I>

        <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>public auto ansi </FONT></B>N.<A NAME=A02000002>C</A>
               <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
        {
          <B><FONT COLOR=NAVY>.custom</FONT></B> <B><FONT COLOR=NAVY>instance </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]N.A::.ctor() = ( 01 00 00 00 ) 
          <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>auto ansi nested private </FONT></B><A NAME=A02000003>Nested</A>
                 <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
          {
          } <I><FONT COLOR=GREEN>// end of class Nested</FONT></I>

          <A NAME=A04000001><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>public </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Public
          <A NAME=A04000002><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>private </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Private
          <A NAME=A04000003><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>family </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Family
          <A NAME=A04000004><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>assembly </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> Assembly
          <A NAME=A04000005><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>famandassem </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> FamANDAssem
          <A NAME=A04000006><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>famorassem </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> FamORAssem
          <A NAME=A04000007><B><FONT COLOR=NAVY>.field</FONT></B></A> <B><FONT COLOR=NAVY>privatescope </FONT></B><B><FONT COLOR=NAVY>int32</FONT></B> PrivateScope$PST04000007
          <A NAME=A06000002><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  PublicMethod()<B><FONT COLOR=NAVY> cil managed</FONT></B>
        <I><FONT COLOR=GREEN>  // SIG: 00 00 01</FONT></I>
          {
        <I><FONT COLOR=GREEN>    // Method begins at RVA 0x2052</FONT></I>
            // Code size       7 (0x7)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <I><FONT COLOR=GREEN>/* 72   | (70)000001       */</FONT></I> <B><FONT COLOR=NAVY>ldstr</FONT></B> "&lt;&&gt;"
            IL_0005:  <I><FONT COLOR=GREEN>/* 26   |                  */</FONT></I> <B><FONT COLOR=NAVY>pop</FONT></B>
            IL_0006:  <I><FONT COLOR=GREEN>/* 2A   |                  */</FONT></I> <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method C::</FONT></I><I><FONT COLOR=GREEN>PublicMethod</FONT></I>

          <A NAME=A06000003><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>private static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  PrivateMethod()<B><FONT COLOR=NAVY> cil managed</FONT></B>
        <I><FONT COLOR=GREEN>  // SIG: 00 00 01</FONT></I>
          {
        <I><FONT COLOR=GREEN>    // Method begins at RVA 0x205a</FONT></I>
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <I><FONT COLOR=GREEN>/* 2A   |                  */</FONT></I> <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method C::</FONT></I><I><FONT COLOR=GREEN>PrivateMethod</FONT></I>

        } <I><FONT COLOR=GREEN>// end of class N.C</FONT></I>

        <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>private auto ansi </FONT></B>N.<A NAME=A02000004>D</A>
               <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
        {
          <A NAME=A06000004><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  M()<B><FONT COLOR=NAVY> cil managed</FONT></B>
        <I><FONT COLOR=GREEN>  // SIG: 00 00 01</FONT></I>
          {
        <I><FONT COLOR=GREEN>    // Method begins at RVA 0x205c</FONT></I>
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <I><FONT COLOR=GREEN>/* 2A   |                  */</FONT></I> <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method D::</FONT></I><I><FONT COLOR=GREEN>M</FONT></I>

          <A NAME=A06000005><B><FONT COLOR=NAVY>.method</FONT></B></A> <B><FONT COLOR=NAVY>public static </FONT></B><B><FONT COLOR=NAVY></FONT></B><B><FONT COLOR=NAVY>void</FONT></B>  M(<B><FONT COLOR=NAVY>int32</FONT></B> A_0)<B><FONT COLOR=NAVY> cil managed</FONT></B>
        <I><FONT COLOR=GREEN>  // SIG: 00 01 01 08</FONT></I>
          {
        <I><FONT COLOR=GREEN>    // Method begins at RVA 0x205e</FONT></I>
            // Code size       1 (0x1)
            <B><FONT COLOR=NAVY>.maxstack</FONT></B>  8
            IL_0000:  <I><FONT COLOR=GREEN>/* 2A   |                  */</FONT></I> <B><FONT COLOR=NAVY>ret</FONT></B>
          } <I><FONT COLOR=GREEN>// end of method D::</FONT></I><I><FONT COLOR=GREEN>M</FONT></I>

        } <I><FONT COLOR=GREEN>// end of class N.D</FONT></I>


        <I><FONT COLOR=GREEN>// =============================================================</FONT></I>

        <I><FONT COLOR=GREEN>// *********** DISASSEMBLY COMPLETE ***********************</FONT></I>
        </PRE>
        </BODY>
        </HTML>

        """, Members().Build(), new Options { Formatter = HtmlFormatter.Instance, ShowBytes = true });

    [Fact]
    public void Rtf() => Disassembly.Verify("""
        {\rtf1\ansi
        {\fonttbl{\f0\fmodern\fprq1\fcharset1 Courier New;}{\f1\fswiss\fcharset1 Arial;}}
        {\colortbl ;\red0\green0\blue128;\red0\green128\blue0;\red255\green0\blue0;}
        \viewkind4\uc1\pard\f0\fs20
        \line
        \cf2\i //  .NET IL Disassembler.  Version {VERSION}\i0\cf0 \line
        \line
        \cf2\i \line
        \i0\cf0 \line
        // Metadata version: v4.0.30319\line
        \b\cf1 .assembly extern\cf0\b0  System.Runtime\line
        \{\line
          \b\cf1 .publickeytoken\cf0\b0  = (B0 3F 5F 7F 11 D5 0A 3A )                         \cf2\i // .?_....:\i0\cf0 \line
          \b\cf1 .ver\cf0\b0  10:0:0:0\line
        \}\line
        \b\cf1 .assembly\cf0\b0  test\line
        \{\line
          \b\cf1 .hash algorithm\cf0\b0  0x00008004\line
          \b\cf1 .ver\cf0\b0  0:0:0:0\line
        \}\line
        \b\cf1 .module\cf0\b0  test.dll\line
        \cf2\i // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}\i0\cf0 \line
        \b\cf1 .imagebase\cf0\b0  0x00400000\line
        \b\cf1 .file alignment\cf0\b0  0x00000200\line
        \b\cf1 .stackreserve\cf0\b0  0x00100000\line
        \b\cf1 .subsystem\cf0\b0  0x0003       \cf2\i // WINDOWS_CUI\i0\cf0 \line
        \b\cf1 .corflags\cf0\b0  0x00000001\cf2\i     //  ILONLY\i0\cf0 \line
        \line
        \line
        \cf2\i // ================== GLOBAL METHODS =========================\i0\cf0 \line
        \line
        \b\cf1 .method\cf0\b0  \b\cf1 public hidebysig static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   Global()\b\cf1  cil managed\cf0\b0 \line
        \{\line
          // Code size       1 (0x1)\line
          \b\cf1 .maxstack\cf0\b0   8\line
          IL_0000:  \b\cf1 ret\cf0\b0 \line
        \} \cf2\i // end of global method Global\i0\cf0 \line
        \line
        \line
        \cf2\i // =============================================================\i0\cf0 \line
        \line
        \line
        \cf2\i // =============== CLASS MEMBERS DECLARATION ===================\i0\cf0 \line
        \line
        \b\cf1 .class\cf0\b0  \b\cf1 public auto ansi \cf0\b0 N.C\line
               \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
        \{\line
          \b\cf1 .custom\cf0\b0  \b\cf1 instance \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0  [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) \line
          \b\cf1 .class\cf0\b0  \b\cf1 auto ansi nested private \cf0\b0 Nested\line
                 \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
          \{\line
          \} \cf2\i // end of class Nested\i0\cf0 \line
        \line
          \b\cf1 .field\cf0\b0  \b\cf1 public \cf0\b0 \b\cf1 int32\cf0\b0  Public\line
          \b\cf1 .field\cf0\b0  \b\cf1 private \cf0\b0 \b\cf1 int32\cf0\b0  Private\line
          \b\cf1 .field\cf0\b0  \b\cf1 family \cf0\b0 \b\cf1 int32\cf0\b0  Family\line
          \b\cf1 .field\cf0\b0  \b\cf1 assembly \cf0\b0 \b\cf1 int32\cf0\b0  Assembly\line
          \b\cf1 .field\cf0\b0  \b\cf1 famandassem \cf0\b0 \b\cf1 int32\cf0\b0  FamANDAssem\line
          \b\cf1 .field\cf0\b0  \b\cf1 famorassem \cf0\b0 \b\cf1 int32\cf0\b0  FamORAssem\line
          \b\cf1 .field\cf0\b0  \b\cf1 privatescope \cf0\b0 \b\cf1 int32\cf0\b0  PrivateScope$PST04000007\line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   PublicMethod()\b\cf1  cil managed\cf0\b0 \line
          \{\line
            // Code size       7 (0x7)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \b\cf1 ldstr\cf0\b0  "<&>"\line
            IL_0005:  \b\cf1 pop\cf0\b0 \line
            IL_0006:  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method C::\i0\cf0 \cf2\i PublicMethod\i0\cf0 \line
        \line
          \b\cf1 .method\cf0\b0  \b\cf1 private static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   PrivateMethod()\b\cf1  cil managed\cf0\b0 \line
          \{\line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method C::\i0\cf0 \cf2\i PrivateMethod\i0\cf0 \line
        \line
        \} \cf2\i // end of class N.C\i0\cf0 \line
        \line
        \b\cf1 .class\cf0\b0  \b\cf1 private auto ansi \cf0\b0 N.D\line
               \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
        \{\line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   M()\b\cf1  cil managed\cf0\b0 \line
          \{\line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method D::\i0\cf0 \cf2\i M\i0\cf0 \line
        \line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   M(\b\cf1 int32\cf0\b0  A_0)\b\cf1  cil managed\cf0\b0 \line
          \{\line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method D::\i0\cf0 \cf2\i M\i0\cf0 \line
        \line
        \} \cf2\i // end of class N.D\i0\cf0 \line
        \line
        \line
        \cf2\i // =============================================================\i0\cf0 \line
        \line
        \cf2\i // *********** DISASSEMBLY COMPLETE ***********************\i0\cf0 \line
        }

        """, Members().Build(), new Options { Formatter = RtfFormatter.Instance, InputFileName = "in{put}.dll" });

    [Fact]
    public void RtfWithBytes() => Disassembly.Verify("""
        {\rtf1\ansi
        {\fonttbl{\f0\fmodern\fprq1\fcharset1 Courier New;}{\f1\fswiss\fcharset1 Arial;}}
        {\colortbl ;\red0\green0\blue128;\red0\green128\blue0;\red255\green0\blue0;}
        \viewkind4\uc1\pard\f0\fs20
        \line
        \cf2\i //  .NET IL Disassembler.  Version {VERSION}\i0\cf0 \line
        \line
        \cf2\i \line
        \i0\cf0 \line
        // Metadata version: v4.0.30319\line
        \b\cf1 .assembly extern\cf0\b0  System.Runtime\line
        \{\line
          \b\cf1 .publickeytoken\cf0\b0  = (B0 3F 5F 7F 11 D5 0A 3A )                         \cf2\i // .?_....:\i0\cf0 \line
          \b\cf1 .ver\cf0\b0  10:0:0:0\line
        \}\line
        \b\cf1 .assembly\cf0\b0  test\line
        \{\line
          \b\cf1 .hash algorithm\cf0\b0  0x00008004\line
          \b\cf1 .ver\cf0\b0  0:0:0:0\line
        \}\line
        \b\cf1 .module\cf0\b0  test.dll\line
        \cf2\i // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}\i0\cf0 \line
        \b\cf1 .imagebase\cf0\b0  0x00400000\line
        \b\cf1 .file alignment\cf0\b0  0x00000200\line
        \b\cf1 .stackreserve\cf0\b0  0x00100000\line
        \b\cf1 .subsystem\cf0\b0  0x0003       \cf2\i // WINDOWS_CUI\i0\cf0 \line
        \b\cf1 .corflags\cf0\b0  0x00000001\cf2\i     //  ILONLY\i0\cf0 \line
        \line
        \line
        \cf2\i // ================== GLOBAL METHODS =========================\i0\cf0 \line
        \line
        \b\cf1 .method\cf0\b0  \b\cf1 public hidebysig static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   Global()\b\cf1  cil managed\cf0\b0 \line
        \cf2\i // SIG: 00 00 01\i0\cf0 \line
        \{\line
        \cf2\i   // Method begins at RVA 0x2050\i0\cf0 \line
          // Code size       1 (0x1)\line
          \b\cf1 .maxstack\cf0\b0   8\line
          IL_0000:  \cf2\i /* 2A   |                  */\i0\cf0  \b\cf1 ret\cf0\b0 \line
        \} \cf2\i // end of global method Global\i0\cf0 \line
        \line
        \line
        \cf2\i // =============================================================\i0\cf0 \line
        \line
        \line
        \cf2\i // =============== CLASS MEMBERS DECLARATION ===================\i0\cf0 \line
        \line
        \b\cf1 .class\cf0\b0  \b\cf1 public auto ansi \cf0\b0 N.C\line
               \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
        \{\line
          \b\cf1 .custom\cf0\b0  \b\cf1 instance \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0  [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) \line
          \b\cf1 .class\cf0\b0  \b\cf1 auto ansi nested private \cf0\b0 Nested\line
                 \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
          \{\line
          \} \cf2\i // end of class Nested\i0\cf0 \line
        \line
          \b\cf1 .field\cf0\b0  \b\cf1 public \cf0\b0 \b\cf1 int32\cf0\b0  Public\line
          \b\cf1 .field\cf0\b0  \b\cf1 private \cf0\b0 \b\cf1 int32\cf0\b0  Private\line
          \b\cf1 .field\cf0\b0  \b\cf1 family \cf0\b0 \b\cf1 int32\cf0\b0  Family\line
          \b\cf1 .field\cf0\b0  \b\cf1 assembly \cf0\b0 \b\cf1 int32\cf0\b0  Assembly\line
          \b\cf1 .field\cf0\b0  \b\cf1 famandassem \cf0\b0 \b\cf1 int32\cf0\b0  FamANDAssem\line
          \b\cf1 .field\cf0\b0  \b\cf1 famorassem \cf0\b0 \b\cf1 int32\cf0\b0  FamORAssem\line
          \b\cf1 .field\cf0\b0  \b\cf1 privatescope \cf0\b0 \b\cf1 int32\cf0\b0  PrivateScope$PST04000007\line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   PublicMethod()\b\cf1  cil managed\cf0\b0 \line
        \cf2\i   // SIG: 00 00 01\i0\cf0 \line
          \{\line
        \cf2\i     // Method begins at RVA 0x2052\i0\cf0 \line
            // Code size       7 (0x7)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \cf2\i /* 72   | (70)000001       */\i0\cf0  \b\cf1 ldstr\cf0\b0  "<&>"\line
            IL_0005:  \cf2\i /* 26   |                  */\i0\cf0  \b\cf1 pop\cf0\b0 \line
            IL_0006:  \cf2\i /* 2A   |                  */\i0\cf0  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method C::\i0\cf0 \cf2\i PublicMethod\i0\cf0 \line
        \line
          \b\cf1 .method\cf0\b0  \b\cf1 private static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   PrivateMethod()\b\cf1  cil managed\cf0\b0 \line
        \cf2\i   // SIG: 00 00 01\i0\cf0 \line
          \{\line
        \cf2\i     // Method begins at RVA 0x205a\i0\cf0 \line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \cf2\i /* 2A   |                  */\i0\cf0  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method C::\i0\cf0 \cf2\i PrivateMethod\i0\cf0 \line
        \line
        \} \cf2\i // end of class N.C\i0\cf0 \line
        \line
        \b\cf1 .class\cf0\b0  \b\cf1 private auto ansi \cf0\b0 N.D\line
               \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
        \{\line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   M()\b\cf1  cil managed\cf0\b0 \line
        \cf2\i   // SIG: 00 00 01\i0\cf0 \line
          \{\line
        \cf2\i     // Method begins at RVA 0x205c\i0\cf0 \line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \cf2\i /* 2A   |                  */\i0\cf0  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method D::\i0\cf0 \cf2\i M\i0\cf0 \line
        \line
          \b\cf1 .method\cf0\b0  \b\cf1 public static \cf0\b0 \b\cf1 \cf0\b0 \b\cf1 void\cf0\b0   M(\b\cf1 int32\cf0\b0  A_0)\b\cf1  cil managed\cf0\b0 \line
        \cf2\i   // SIG: 00 01 01 08\i0\cf0 \line
          \{\line
        \cf2\i     // Method begins at RVA 0x205e\i0\cf0 \line
            // Code size       1 (0x1)\line
            \b\cf1 .maxstack\cf0\b0   8\line
            IL_0000:  \cf2\i /* 2A   |                  */\i0\cf0  \b\cf1 ret\cf0\b0 \line
          \} \cf2\i // end of method D::\i0\cf0 \cf2\i M\i0\cf0 \line
        \line
        \} \cf2\i // end of class N.D\i0\cf0 \line
        \line
        \line
        \cf2\i // =============================================================\i0\cf0 \line
        \line
        \cf2\i // *********** DISASSEMBLY COMPLETE ***********************\i0\cf0 \line
        }

        """, Members().Build(), new Options { Formatter = RtfFormatter.Instance, ShowBytes = true });

    private static byte[] NoSignature()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("NoSignature", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, new BlobBuilder());
        return image.Build();
    }

    [Fact]
    public void ErrorsToOutput() => Disassembly.VerifyErrors("""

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
          ERROR: method 'NoSignature' has no signature
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, """
          ERROR: method 'NoSignature' has no signature

        """, NoSignature(), succeeds: true, new Options { WriteErrorsToOutput = true });

    [Fact]
    public void ErrorsInHtml() => Disassembly.VerifyErrors("""
        <HTML>
        <HEAD>
        <TITLE> <stream> - IL DASM</TITLE>
        </HEAD>
        <BODY>
        <FONT SIZE=3 FACE="Arial">
        <PRE>

        <FONT SIZE=4><B>
        <I><FONT COLOR=GREEN>//  .NET IL Disassembler.  Version {VERSION}</FONT></I>
        </B></FONT>

        <I><FONT COLOR=GREEN>
        </FONT></I>
        // Metadata version: v4.0.30319
        <B><FONT COLOR=NAVY>.assembly extern</FONT></B> <A NAME=A23000001>System.Runtime</A>
        {
          <B><FONT COLOR=NAVY>.publickeytoken</FONT></B> = (B0 3F 5F 7F 11 D5 0A 3A )                         <I><FONT COLOR=GREEN>// .?_....:</FONT></I>
          <B><FONT COLOR=NAVY>.ver</FONT></B> 10:0:0:0
        }
        <B><FONT COLOR=NAVY>.assembly</FONT></B> <A NAME=A20000001>test</A>
        {
          <B><FONT COLOR=NAVY>.hash algorithm</FONT></B> 0x00008004
          <B><FONT COLOR=NAVY>.ver</FONT></B> 0:0:0:0
        }
        <B><FONT COLOR=NAVY>.module</FONT></B> test.dll
        <I><FONT COLOR=GREEN>// MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}</FONT></I>
        <B><FONT COLOR=NAVY>.imagebase</FONT></B> 0x00400000
        <B><FONT COLOR=NAVY>.file alignment</FONT></B> 0x00000200
        <B><FONT COLOR=NAVY>.stackreserve</FONT></B> 0x00100000
        <B><FONT COLOR=NAVY>.subsystem</FONT></B> 0x0003       <I><FONT COLOR=GREEN>// WINDOWS_CUI</FONT></I>
        <B><FONT COLOR=NAVY>.corflags</FONT></B> 0x00000001<I><FONT COLOR=GREEN>    //  ILONLY</FONT></I>


        <I><FONT COLOR=GREEN>// =============== CLASS MEMBERS DECLARATION ===================</FONT></I>

        <B><FONT COLOR=NAVY>.class</FONT></B> <B><FONT COLOR=NAVY>public auto ansi </FONT></B>N.<A NAME=A02000002>C</A>
               <B><FONT COLOR=NAVY>extends</FONT></B> [<A HREF=#A23000001>System.Runtime</A>]System.Object
        {
        <I><B><FONT COLOR=RED><I><B><FONT COLOR=RED>  ERROR: method 'NoSignature' has no signature</FONT></B></I></FONT></B></I>
        } <I><FONT COLOR=GREEN>// end of class N.C</FONT></I>


        <I><FONT COLOR=GREEN>// =============================================================</FONT></I>

        <I><FONT COLOR=GREEN>// *********** DISASSEMBLY COMPLETE ***********************</FONT></I>
        </PRE>
        </BODY>
        </HTML>

        """, """
        <I><B><FONT COLOR=RED>  ERROR: method 'NoSignature' has no signature</FONT></B></I>

        """, NoSignature(), succeeds: true, new Options { WriteErrorsToOutput = true, Formatter = HtmlFormatter.Instance });

    [Fact]
    public void ErrorsInRtf() => Disassembly.VerifyErrors("""
        {\rtf1\ansi
        {\fonttbl{\f0\fmodern\fprq1\fcharset1 Courier New;}{\f1\fswiss\fcharset1 Arial;}}
        {\colortbl ;\red0\green0\blue128;\red0\green128\blue0;\red255\green0\blue0;}
        \viewkind4\uc1\pard\f0\fs20
        \line
        \cf2\i //  .NET IL Disassembler.  Version {VERSION}\i0\cf0 \line
        \line
        \cf2\i \line
        \i0\cf0 \line
        // Metadata version: v4.0.30319\line
        \b\cf1 .assembly extern\cf0\b0  System.Runtime\line
        \{\line
          \b\cf1 .publickeytoken\cf0\b0  = (B0 3F 5F 7F 11 D5 0A 3A )                         \cf2\i // .?_....:\i0\cf0 \line
          \b\cf1 .ver\cf0\b0  10:0:0:0\line
        \}\line
        \b\cf1 .assembly\cf0\b0  test\line
        \{\line
          \b\cf1 .hash algorithm\cf0\b0  0x00008004\line
          \b\cf1 .ver\cf0\b0  0:0:0:0\line
        \}\line
        \b\cf1 .module\cf0\b0  test.dll\line
        \cf2\i // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}\i0\cf0 \line
        \b\cf1 .imagebase\cf0\b0  0x00400000\line
        \b\cf1 .file alignment\cf0\b0  0x00000200\line
        \b\cf1 .stackreserve\cf0\b0  0x00100000\line
        \b\cf1 .subsystem\cf0\b0  0x0003       \cf2\i // WINDOWS_CUI\i0\cf0 \line
        \b\cf1 .corflags\cf0\b0  0x00000001\cf2\i     //  ILONLY\i0\cf0 \line
        \line
        \line
        \cf2\i // =============== CLASS MEMBERS DECLARATION ===================\i0\cf0 \line
        \line
        \b\cf1 .class\cf0\b0  \b\cf1 public auto ansi \cf0\b0 N.C\line
               \b\cf1 extends\cf0\b0  [System.Runtime]System.Object\line
        \{\line
        \cf3\i\b \cf3\i\b   ERROR: method 'NoSignature' has no signature\cf0\b0\i0 \cf0\b0\i0 \line
        \} \cf2\i // end of class N.C\i0\cf0 \line
        \line
        \line
        \cf2\i // =============================================================\i0\cf0 \line
        \line
        \cf2\i // *********** DISASSEMBLY COMPLETE ***********************\i0\cf0 \line
        }

        """, """
        \cf3\i\b   ERROR: method 'NoSignature' has no signature\cf0\b0\i0 

        """, NoSignature(), succeeds: true, new Options { WriteErrorsToOutput = true, Formatter = RtfFormatter.Instance });

    /// <summary>
    /// The image of a method with sequence points in a.cs and b.cs and a hidden one, with its portable PDB embedded.
    /// </summary>
    private static byte[] WithLineNumbers()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddStaticMethod("M", il =>
        {
            il.OpCode(ILOpCode.Nop);
            il.OpCode(ILOpCode.Nop);
            il.OpCode(ILOpCode.Nop);
            il.OpCode(ILOpCode.Ret);
        });
        image.AddStaticMethod("NoPoints", il => il.OpCode(ILOpCode.Ret));

        var pdb = new MetadataBuilder();
        DocumentHandle Document(string name) => pdb.AddDocument(pdb.GetOrAddDocumentName(name), default, default, default);
        DocumentHandle a = Document("a.cs");
        DocumentHandle b = Document("b.cs");
        var points = new BlobBuilder();
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(4);
        points.WriteCompressedInteger(10);
        points.WriteCompressedInteger(5);
        points.WriteCompressedInteger(1);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(2);
        points.WriteCompressedSignedInteger(1);
        points.WriteCompressedSignedInteger(0);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(MetadataTokens.GetRowNumber(b));
        points.WriteCompressedInteger(1);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(1);
        points.WriteCompressedSignedInteger(7);
        points.WriteCompressedSignedInteger(-2);
        points.WriteCompressedInteger(1);
        points.WriteCompressedInteger(0);
        points.WriteCompressedInteger(0);
        pdb.AddMethodDebugInformation(a, pdb.GetOrAddBlob(points));
        pdb.AddMethodDebugInformation(default, default);
        var pdbBlob = new BlobBuilder();
        new PortablePdbBuilder(pdb, image.Metadata.GetRowCounts(), default, _ => new BlobContentId(Guid.Empty, 0)).Serialize(pdbBlob);
        var debug = new DebugDirectoryBuilder();
        debug.AddEmbeddedPortablePdbEntry(pdbBlob, 0x0100);
        return image.Build(debugDirectory: debug);
    }

    [Fact]
    public void LineNumbers() => Disassembly.Verify("""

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
            .line 10,10 : 5,9 'a.cs'
            IL_0000:  nop
            .line 11,11 : 5,7 ''
            IL_0001:  nop
            .line 18,18 : 3,4 'b.cs'
            IL_0002:  nop
            .line 16707566,16707566 : 0,0 ''
            IL_0003:  ret
          } // end of method C::M

          .method public hidebysig static void  NoPoints() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::NoPoints

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, WithLineNumbers(), new Options { ShowLineNumbers = true, InputFileName = "test.dll" });

    [Fact]
    public void LineNumbersWithoutInputFileName() => Disassembly.Verify("""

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
            IL_0000:  nop
            IL_0001:  nop
            IL_0002:  nop
            IL_0003:  ret
          } // end of method C::M

          .method public hidebysig static void  NoPoints() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::NoPoints

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, WithLineNumbers(), new Options { ShowLineNumbers = true });

    [Fact]
    public void LineNumbersWithoutPdb() => Disassembly.Verify("""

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


        // ================== GLOBAL METHODS =========================

        .method public hidebysig static void  Global() cil managed
        {
          // Code size       1 (0x1)
          .maxstack  8
          IL_0000:  ret
        } // end of global method Global


        // =============================================================


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
          .class auto ansi nested private Nested
                 extends [System.Runtime]System.Object
          {
          } // end of class Nested

          .field public int32 Public
          .field private int32 Private
          .field family int32 Family
          .field assembly int32 Assembly
          .field famandassem int32 FamANDAssem
          .field famorassem int32 FamORAssem
          .field privatescope int32 PrivateScope$PST04000007
          .method public static void  PublicMethod() cil managed
          {
            // Code size       7 (0x7)
            .maxstack  8
            IL_0000:  ldstr      "<&>"
            IL_0005:  pop
            IL_0006:  ret
          } // end of method C::PublicMethod

          .method private static void  PrivateMethod() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::PrivateMethod

        } // end of class N.C

        .class private auto ansi N.D
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

          .method public static void  M(int32 A_0) cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method D::M

        } // end of class N.D


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Members().Build(), new Options
    {
        ShowLineNumbers = true,
        InputFileName = "test.dll",
        PdbFileStreamProvider = _ => null,
    });

    [Fact]
    public void NoClrHeader()
    {
        var header = new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage);
        var builder = new BlobBuilder();
        new NativeImage(header).Serialize(builder);
        Disassembly.VerifyErrors("""

            //  .NET IL Disassembler.  Version {VERSION}


            """, """
            error : 'native.dll' has no valid CLR header and cannot be disassembled

            """, builder.ToArray(), succeeds: false, new Options { InputFileName = "native.dll" });
    }

    [Fact]
    public void NoClrHeaderWithHeaders()
    {
        var header = new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage);
        var builder = new BlobBuilder();
        new NativeImage(header).Serialize(builder);
        Disassembly.VerifyErrors("""

            //  .NET IL Disassembler.  Version {VERSION}

            // ----- DOS Header:
            // Magic:                      0x5a4d
            // Bytes on last page:         0x0090
            // Pages in file:              0x0003
            // Relocations:                0x0000
            // Size of header (paragraphs):0x0004
            // Min extra paragraphs:       0x0000
            // Max extra paragraphs:       0xffff
            // Initial (relative) SS:      0x0000
            // Initial SP:                 0x00b8
            // Checksum:                   0x0000
            // Initial IP:                 0x0000
            // Initial (relative) CS:      0x0000
            // File addr. of reloc table:  0x0040
            // Overlay number:             0x0000
            // OEM identifier:             0x0000
            // OEM info:                   0x0000
            // File addr. of COFF header:  0x0080
            // ----- COFF/PE Headers:
            // Signature:                  0x00004550
            // ----- COFF Header:
            // Machine:                    0x014c
            // Number of sections:         0x0001
            // Time-date stamp:            0x00000000
            // Ptr to symbol table:        0x00000000
            // Number of symbols:          0x00000000
            // Size of optional header:    0x00e0
            // Characteristics:            0x0002
            // ----- PE Optional Header (32 bit):
            // Magic:                          0x010b
            // Major linker version:           0x30
            // Minor linker version:           0x00
            // Size of code:                   0x00000200
            // Size of init.data:              0x00000000
            // Size of uninit.data:            0x00000000
            // Addr. of entry point:           0x00000000
            // Base of code:                   0x00002000
            // Base of data:                   0x00000000
            // Image base:                     0x00400000
            // Section alignment:              0x00002000
            // File alignment:                 0x00000200
            // Major OS version:               0x0004
            // Minor OS version:               0x0000
            // Major image version:            0x0000
            // Minor image version:            0x0000
            // Major subsystem version:        0x0004
            // Minor subsystem version:        0x0000
            // Size of image:                  0x00004000
            // Size of headers:                0x00000200
            // Checksum:                       0x00000000
            // Subsystem:                      0x0003
            // DLL characteristics:            0x8540
            // Size of stack reserve:          0x00100000
            // Size of stack commit:           0x00001000
            // Size of heap reserve:           0x00100000
            // Size of heap commit:            0x00001000
            // Directories:                    0x00000010
            // 0x00000000 [0x00000000] address [size] of Export Directory:          
            // 0x00000000 [0x00000000] address [size] of Import Directory:          
            // 0x00000000 [0x00000000] address [size] of Resource Directory:        
            // 0x00000000 [0x00000000] address [size] of Exception Directory:       
            // 0x00000000 [0x00000000] address [size] of Security Directory:        
            // 0x00000000 [0x00000000] address [size] of Base Relocation Table:     
            // 0x00000000 [0x00000000] address [size] of Debug Directory:           
            // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
            // 0x00000000 [0x00000000] address [size] of Global Pointer:            
            // 0x00000000 [0x00000000] address [size] of TLS Directory:             
            // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
            // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
            // 0x00000000 [0x00000000] address [size] of Import Address Table:      
            // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
            // 0x00000000 [0x00000000] address [size] of CLR Header:                


            // Image sections:
            //              .text
            //              0x00000001 Virtual Size
            //              0x00002000 Virtual Address
            //              0x00000200 Size of Raw Data
            //              0x00000200 Pointer to Raw Data
            //              0x00000000 Pointer to Relocations
            //              0x00000000 Pointer to Linenumbers
            //                  0x0000 Number of Relocations
            //                  0x0000 Number of Linenumbers
            //              0x60000020 Characteristics
            //                         CNT_CODE
            //                         MEM_EXECUTE
            //                         MEM_READ

            // Base Relocation Table
            // No data.
            // Import Address Table
            // No data.
            // Delay Load Import Address Table
            // No data.


            // Not a CLR image

            """, """
            error : 'native.dll' has no valid CLR header and cannot be disassembled

            """, builder.ToArray(), succeeds: false,
            new Options { InputFileName = "native.dll", MetadataDisassemblers = [new HeadersDisassembler()] });
    }

    /// <summary>A PE image with a single section of code and no CLR header.</summary>
    private sealed class NativeImage(PEHeaderBuilder header) : PEBuilder(header, _ => new BlobContentId(Guid.Empty, 0))
    {
        protected override System.Collections.Immutable.ImmutableArray<Section> CreateSections() =>
            [new Section(".text", SectionCharacteristics.ContainsCode | SectionCharacteristics.MemExecute | SectionCharacteristics.MemRead)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var section = new BlobBuilder();
            section.WriteByte(0xC3);
            return section;
        }

        protected override PEDirectoriesBuilder GetDirectories() => new();
    }
}
