// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class MetaInfoTests
{
    private static Options MetaInfo(params string[] filters) => new() { MetadataDisassemblers = [new MetaInfoDisassembler(filters)] };

    private static byte[] MinimalImage()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        return image.Build();
    }

    [Fact]
    public void ModuleOnly() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // ScopeName : test.dll
        // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        // ===========================================================
        // Global functions
        // -------------------------------------------------------
        // 
        // Global fields
        // -------------------------------------------------------
        // 
        // Global MemberRefs
        // -------------------------------------------------------
        // 
        // 
        // 
        // Coff symbol name overhead:  0
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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

        """, new TestImage(addAssembly: false).Build(), MetaInfo());

    [Fact]
    public void TypeDefinitions()
    {
        var image = new TestImage();
        TypeDefinitionHandle iface = image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout
            | TypeAttributes.BeforeFieldInit | TypeAttributes.Serializable, image.ValueType);
        image.Metadata.AddTypeLayout(type, 4, 16);
        image.Metadata.AddInterfaceImplementation(type, iface);
        TypeDefinitionHandle nested = image.AddType("", "Nested", TypeAttributes.NestedPrivate | TypeAttributes.Abstract | TypeAttributes.ExplicitLayout | TypeAttributes.UnicodeClass, image.ObjectType);
        image.Metadata.AddNestedType(nested, type);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.I  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Interface] [Abstract] [AnsiClass]  (000000a1)
            // 	Extends   : 01000000 [TypeRef] 
            // 
            // TypeDef #2 (02000003)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000003)
            // 	Flags     : [Public] [SequentialLayout] [Class] [Sealed] [Serializable] [AnsiClass] [BeforeFieldInit]  (00102109)
            // 	Extends   : 01000001 [TypeRef] System.ValueType
            // 	Layout    : Packing:4, Size:16
            // 	InterfaceImpl #1 (09000001)
            // 	-------------------------------------------------------
            // 		Class     : N.C
            // 		Token     : 02000002 [TypeDef] N.I
            // 
            // 
            // TypeDef #3 (02000004)
            // -------------------------------------------------------
            // 	TypDefName: Nested  (02000004)
            // 	Flags     : [NestedPrivate] [ExplicitLayout] [Class] [Abstract] [UnicodeClass]  (00010093)
            // 	Extends   : 01000002 [TypeRef] System.Object
            // 	EnclosingClass : N.C (02000003)
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.ValueType
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
            } // end of class N.I

            .class public sequential ansi serializable sealed beforefieldinit N.C
                   extends [System.Runtime]System.ValueType
                   implements N.I
            {
              .pack 4
              .size 16
              .class abstract explicit unicode nested private Nested
                     extends [System.Runtime]System.Object
              {
              } // end of class Nested

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void MethodImplementations()
    {
        var image = new TestImage();
        TypeDefinitionHandle iface = image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        MethodDefinitionHandle declaration = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract
            | MethodAttributes.NewSlot | MethodAttributes.HideBySig, TestImage.VoidMethodSignature(isInstanceMethod: true));
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddInterfaceImplementation(type, iface);
        MethodDefinitionHandle body = image.AddMethod("N.I.M", MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final
            | MethodAttributes.NewSlot | MethodAttributes.HideBySig, TestImage.VoidMethodSignature(isInstanceMethod: true), il => il.OpCode(ILOpCode.Ret));
        image.Metadata.AddMethodImplementation(type, body, declaration);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.I  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Interface] [Abstract] [AnsiClass]  (000000a1)
            // 	Extends   : 01000000 [TypeRef] 
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Virtual] [HideBySig] [NewSlot] [Abstract]  (000005c6)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeDef #2 (02000003)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000003)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000002) 
            // 	-------------------------------------------------------
            // 		MethodName: N.I.M (06000002)
            // 		Flags     : [Private] [Final] [Virtual] [HideBySig] [NewSlot]  (000001e1)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // 	MethodImpl #1 (00000001)
            // 	-------------------------------------------------------
            // 		Method Body Token : 0x06000002
            // 		Method Declaration Token : 0x06000001
            // 
            // 	InterfaceImpl #1 (09000001)
            // 	-------------------------------------------------------
            // 		Class     : N.C
            // 		Token     : 02000002 [TypeDef] N.I
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .method public hidebysig newslot abstract virtual 
                      instance void  M() cil managed
              {
              } // end of method I::M

            } // end of class N.I

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
                   implements N.I
            {
              .method private hidebysig newslot virtual final 
                      instance void  N.I.M() cil managed
              {
                .override N.I::M
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::N.I.M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void Fields()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.ExplicitLayout, image.ValueType);
        FieldDefinitionHandle constant = image.AddField("Constant", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault, t => t.Int32());
        image.Metadata.AddConstant(constant, 42);
        FieldDefinitionHandle text = image.AddField("Text", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault, t => t.String());
        image.Metadata.AddConstant(text, "hello");
        FieldDefinitionHandle marshalled = image.AddField("Marshalled", FieldAttributes.Public | FieldAttributes.HasFieldMarshal, t => t.Int32());
        image.Metadata.AddFieldLayout(marshalled, 0);
        image.Metadata.AddMarshallingDescriptor(marshalled, image.Blob(0x14, 0x08));
        FieldDefinitionHandle data = image.AddField("Data", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.HasFieldRVA | FieldAttributes.InitOnly, t => t.Int64());
        image.Metadata.AddFieldRelativeVirtualAddress(data, image.MappedFieldData.Count);
        image.MappedFieldData.WriteInt64(0x0102030405060708);
        FieldDefinitionHandle other = image.AddField("Other", FieldAttributes.Private | FieldAttributes.NotSerialized | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName, t => t.Object());
        image.Metadata.AddFieldLayout(other, 8);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [ExplicitLayout] [Class] [AnsiClass]  (00000011)
            // 	Extends   : 01000001 [TypeRef] System.ValueType
            // 	Field #1 (04000001)
            // 	-------------------------------------------------------
            // 		Field Name: Constant (04000001)
            // 		Flags     : [Public] [Static] [Literal] [HasDefault]  (00008056)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  I4
            // 		Offset : 0xffffffff
            // 
            // 	Field #2 (04000002)
            // 	-------------------------------------------------------
            // 		Field Name: Text (04000002)
            // 		Flags     : [Public] [Static] [Literal] [HasDefault]  (00008056)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  String
            // 		Offset : 0xffffffff
            // 
            // 	Field #3 (04000003)
            // 	-------------------------------------------------------
            // 		Field Name: Marshalled (04000003)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  I4
            // 				NATIVE_TYPE_LPSTR 
            // 				NATIVE_TYPE_U4 
            // 		Offset : 0x00000000
            // 
            // 	Field #4 (04000004)
            // 	-------------------------------------------------------
            // 		Field Name: Data (04000004)
            // 		Flags     : [Assembly] [Static] [InitOnly]  (00000133)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  I8
            // 		Offset : 0xffffffff
            // 
            // 	Field #5 (04000005)
            // 	-------------------------------------------------------
            // 		Field Name: Other (04000005)
            // 		Flags     : [Private] [NotSerialized] [SpecialName] [RTSpecialName]  (00000681)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 		Offset : 0x00000008
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.ValueType
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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

            .class public explicit ansi N.C
                   extends [System.Runtime]System.ValueType
            {
              .field public static literal int32 Constant = int32(0x0000002A)
              .field public static literal string Text = "hello"
              .field [0] public  marshal( lpstr unsigned int32) int32 Marshalled
              .field static assembly initonly int64 Data at I_00002328
              .field [8] private notserialized specialname rtspecialname object Other
            } // end of class N.C


            // =============================================================

            .data cil I_00002328 = bytearray (
                             08 07 06 05 04 03 02 01) 
            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void FieldMarshalDescriptors()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        void Field(string name, params byte[] descriptor)
        {
            FieldDefinitionHandle field = image.AddField(name, FieldAttributes.Public | FieldAttributes.HasFieldMarshal, t => t.Object());
            image.Metadata.AddMarshallingDescriptor(field, image.Blob(descriptor));
        }

        Field("Bool", 0x02);
        Field("LPStr", 0x14);
        Field("FixedString", 0x17, 0x10);
        Field("Array", 0x2A, 0x03, 0x01, 0x04);
        Field("FixedArray", 0x1E, 0x08, 0x03);
        Field("SafeArray", 0x1D, 0x08, 0x03, 0x41, 0x42, 0x43);
        Field("Interface", 0x1C, 0x01);
        Field("Custom", 0x2C, 0x01, 0x67, 0x01, 0x6E, 0x04, 0x54, 0x79, 0x70, 0x65, 0x06, 0x63, 0x6F, 0x6F, 0x6B, 0x69, 0x65);
        Field("ByValTStr", 0x17);
        Field("Unknown", 0x7F);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Field #1 (04000001)
            // 	-------------------------------------------------------
            // 		Field Name: Bool (04000001)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_BOOLEAN 
            // 
            // 	Field #2 (04000002)
            // 	-------------------------------------------------------
            // 		Field Name: LPStr (04000002)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_LPSTR 
            // 
            // 	Field #3 (04000003)
            // 	-------------------------------------------------------
            // 		Field Name: FixedString (04000003)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_FIXEDSYSSTRING {StringElementCount: 16} 
            // 
            // 	Field #4 (04000004)
            // 	-------------------------------------------------------
            // 		Field Name: Array (04000004)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_ARRAY {ArrayElementType(NT): 3, SizeParamIndex: 1, SizeParamMultiplier: 4}
            // 
            // 	Field #5 (04000005)
            // 	-------------------------------------------------------
            // 		Field Name: FixedArray (04000005)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_FIXEDARRAY {ArrayElementCount: 8, ArrayElementType(NT): 3}
            // 
            // 	Field #6 (04000006)
            // 	-------------------------------------------------------
            // 		Field Name: SafeArray (04000006)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_SAFEARRAY {SafeArraySubType(VT): 8, ElementTypeName: ABC}
            // 
            // 	Field #7 (04000007)
            // 	-------------------------------------------------------
            // 		Field Name: Interface (04000007)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_INTF 
            // 				NATIVE_TYPE_VOID(DEPRECATED!) 
            // 
            // 	Field #8 (04000008)
            // 	-------------------------------------------------------
            // 		Field Name: Custom (04000008)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_CUSTOMMARSHALER {Typelib: g, Native: n, Marshaler: Type, Cookie: cookie}
            // 
            // 	Field #9 (04000009)
            // 	-------------------------------------------------------
            // 		Field Name: ByValTStr (04000009)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				NATIVE_TYPE_FIXEDSYSSTRING 
            // 
            // 	Field #10 (0400000a)
            // 	-------------------------------------------------------
            // 		Field Name: Unknown (0400000A)
            // 		Flags     : [Public]  (00001006)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  Object
            // 				{ 7F }
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .field public  marshal( bool) object Bool
              .field public  marshal( lpstr) object LPStr
              .field public  marshal( fixed sysstring [16]) object FixedString
              .field public  marshal( int8[4 + 1]) object Array
              .field public  marshal( fixed array [8] int8) object FixedArray
              .field public  marshal( safearray bstr, "ABC") object SafeArray
              .field public  marshal( interface(iidparam = 1) ) object Interface
              .field public  marshal( custom ("g","n","Type","cookie")) object Custom
              .field public  marshal( fixed sysstring []) object ByValTStr
              .field public  marshal({ 7F }) object Unknown
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void Methods()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.Abstract, image.ObjectType);
        image.AddMethod("Static", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            TestImage.Signature(e => e.MethodSignature().Parameters(2, r => r.Type().Int32(), p =>
            {
                p.AddParameter().Type().String();
                p.AddParameter().Type(isByRef: true).Double();
            })), il => { il.LoadConstantI4(0); il.OpCode(ILOpCode.Ret); });
        image.AddMethod("Abstract", MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.Abstract | MethodAttributes.NewSlot,
            TestImage.VoidMethodSignature(isInstanceMethod: true));
        image.AddMethod(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            TestImage.VoidMethodSignature(isInstanceMethod: true), il => il.OpCode(ILOpCode.Ret));
        MethodDefinitionHandle runtime = image.Metadata.AddMethodDefinition(MethodAttributes.Assembly | MethodAttributes.PinvokeImpl | MethodAttributes.Static,
            MethodImplAttributes.InternalCall | MethodImplAttributes.PreserveSig | MethodImplAttributes.NoInlining, image.String("Runtime"),
            image.Blob(TestImage.Signature(e => e.MethodSignature(SignatureCallingConvention.VarArgs).Parameters(0, r => r.Void(), p => { }))), -1, default);
        _ = runtime;
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [Abstract] [AnsiClass]  (00000081)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: Static (06000001)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: I4
            // 		2 Arguments
            // 			Argument #1:  String
            // 			Argument #2:  ByRef R8
            // 
            // 	Method #2 (06000002) 
            // 	-------------------------------------------------------
            // 		MethodName: Abstract (06000002)
            // 		Flags     : [Family] [Virtual] [NewSlot] [Abstract]  (00000544)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 	Method #3 (06000003) 
            // 	-------------------------------------------------------
            // 		MethodName: .ctor (06000003)
            // 		Flags     : [Public] [ReuseSlot] [SpecialName] [RTSpecialName] [.ctor]  (00001806)
            // 		RVA       : 0x00002053
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 		-1 Parameters
            // 
            // 	Method #4 (06000004) 
            // 	-------------------------------------------------------
            // 		MethodName: Runtime (06000004)
            // 		Flags     : [Assem] [Static] [ReuseSlot] [PinvokeImpl]  (00002013)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [PreserveSig] [InternalCall] [NoInlining]  (00001088)
            // 		CallCnvntn: [VARARG]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .method public hidebysig static int32  Static(string A_0,
                                                            float64& A_1) cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::Static

              .method family newslot abstract virtual 
                      instance void  Abstract() cil managed
              {
              } // end of method C::Abstract

              .method public specialname rtspecialname 
                      instance void  .ctor() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::.ctor

              .method assembly static pinvokeimpl(/* No map */) 
                      vararg void  Runtime() cil managed preservesig internalcall noinlining
              {
              }
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void Parameters()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        ParameterHandle returnValue = image.Metadata.AddParameter(ParameterAttributes.HasFieldMarshal, default, 0);
        image.Metadata.AddMarshallingDescriptor(returnValue, image.Blob(0x02));
        image.Metadata.AddParameter(ParameterAttributes.In, image.String("a"), 1);
        ParameterHandle optional = image.Metadata.AddParameter(ParameterAttributes.Out | ParameterAttributes.Optional | ParameterAttributes.HasDefault, image.String("b"), 2);
        image.Metadata.AddConstant(optional, 5);
        image.Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, image.String("M"),
            image.Blob(TestImage.Signature(e => e.MethodSignature().Parameters(2, r => r.Type().Boolean(), p =>
            {
                p.AddParameter().Type().Int32();
                p.AddParameter().Type(isByRef: true).Int32();
            }))), image.AddBody(il => { il.LoadConstantI4(0); il.OpCode(ILOpCode.Ret); }), returnValue);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Boolean
            // 		2 Arguments
            // 			Argument #1:  I4
            // 			Argument #2:  ByRef I4
            // 		3 Parameters
            // 			(0) ParamToken : (08000001) Name :  flags: [HasFieldMarshal]  (00002000)
            // 				NATIVE_TYPE_BOOLEAN 
            // 			(1) ParamToken : (08000002) Name : a flags: [In]  (00000001)
            // 			(2) ParamToken : (08000003) Name : b flags: [Out] [Optional] [HasDefault]  (00001012)
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .method public static bool 
                      marshal( bool) 
                      M([in] int32 a,
                        [out][opt] int32& b) cil managed
              {
                .param [2] = int32(0x00000005)
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void PlatformInvoke()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        ModuleReferenceHandle kernel32 = image.Metadata.AddModuleReference(image.String("kernel32.dll"));
        MethodDefinitionHandle method = image.AddMethod("GetTickCount", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            TestImage.Signature(e => e.MethodSignature().Parameters(0, r => r.Type().UInt32(), p => { })));
        image.Metadata.AddMethodImport(method, MethodImportAttributes.CallingConventionWinApi | MethodImportAttributes.CharSetUnicode
            | MethodImportAttributes.SetLastError | MethodImportAttributes.ExactSpelling, image.String("GetTickCount"), kernel32);
        MethodDefinitionHandle other = image.AddMethod("Other", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            TestImage.VoidMethodSignature());
        image.Metadata.AddMethodImport(other, MethodImportAttributes.CallingConventionCDecl | MethodImportAttributes.CharSetAnsi
            | MethodImportAttributes.BestFitMappingDisable | MethodImportAttributes.ThrowOnUnmappableCharEnable, image.String("other"), kernel32);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: GetTickCount (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot] [PinvokeImpl]  (00002016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: UI4
            // 		No arguments.
            // 		Pinvoke Map Data:
            // 		Entry point:      GetTickCount
            // 		Module ref:       1a000001
            // 		Mapping flags:    [NoMangle] [CharSetUnicode] [SupportsLastError] [CallConvWinapi] [BestFitUseAssem] [ThrowOnUnmappableCharUseAssem]  (00000145)
            // 
            // 	Method #2 (06000002) 
            // 	-------------------------------------------------------
            // 		MethodName: Other (06000002)
            // 		Flags     : [Public] [Static] [ReuseSlot] [PinvokeImpl]  (00002016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 		Pinvoke Map Data:
            // 		Entry point:      other
            // 		Module ref:       1a000001
            // 		Mapping flags:    [CharSetAnsi] [CallConvCdecl] [BestFitDisabled] [ThrowOnUnmappableCharEnabled]  (00001222)
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // ModuleRef #1 (1a000001)
            // -------------------------------------------------------
            // 		ModuleRef: (1a000001) kernel32.dll: 
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .module extern kernel32.dll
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
              .method public static pinvokeimpl("kernel32.dll" nomangle unicode lasterr winapi) 
                      uint32  GetTickCount() cil managed
              {
              }
              .method public static pinvokeimpl("kernel32.dll" as "other" ansi cdecl bestfit:off charmaperror:on) 
                      void  Other() cil managed
              {
              }
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void GenericParameters()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C`1", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature(genericParameterCount: 1).Parameters(1, r => r.Void(), p => p.AddParameter().Type().GenericMethodTypeParameter(0))),
            il => il.OpCode(ILOpCode.Ret));
        GenericParameterHandle u = image.Metadata.AddGenericParameter(method, GenericParameterAttributes.NotNullableValueTypeConstraint, image.String("U"), 0);
        GenericParameterHandle t = image.Metadata.AddGenericParameter(type, GenericParameterAttributes.Covariant | GenericParameterAttributes.ReferenceTypeConstraint
            | GenericParameterAttributes.DefaultConstructorConstraint, image.String("T"), 0);
        image.Metadata.AddGenericParameterConstraint(u, image.ValueType);
        image.Metadata.AddGenericParameterConstraint(t, image.CoreType("System", "IDisposable"));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C`1  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	1 Generic Parameters
            // 		(0) GenericParamToken : (2a000002) Name : T flags: 00000015 Owner: 02000002
            // 			1 Constraint(s)
            // 			01000003  
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		generic 
            // 		Type Arity:1 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  MVar!!0
            // 		1 Generic Parameters
            // 			(0) GenericParamToken : (2a000001) Name : U flags: 00000008 Owner: 06000001
            // 				1 Constraint(s)
            // 				01000002  
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.ValueType
            // 
            // TypeRef #3 (01000003)
            // -------------------------------------------------------
            // Token:             0x01000003
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.IDisposable
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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

            .class public auto ansi N.C`1<+ class .ctor ([System.Runtime]System.IDisposable) T>
                   extends [System.Runtime]System.Object
            {
              .method public static void  M<valuetype ([System.Runtime]System.ValueType) U>(!!U A_0) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C`1::M

            } // end of class N.C`1


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void PropertiesAndEvents()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle get = image.AddMethod("get_P", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().Int32(), p => { })),
            il => { il.LoadConstantI4(0); il.OpCode(ILOpCode.Ret); });
        TypeReferenceHandle handler = image.CoreType("System", "EventHandler");
        BlobBuilder handlerSignature = TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().Type(handler, false)));
        MethodDefinitionHandle add = image.AddMethod("add_E", MethodAttributes.Public | MethodAttributes.SpecialName, handlerSignature, il => il.OpCode(ILOpCode.Ret));
        MethodDefinitionHandle remove = image.AddMethod("remove_E", MethodAttributes.Public | MethodAttributes.SpecialName, handlerSignature, il => il.OpCode(ILOpCode.Ret));
        PropertyDefinitionHandle property = image.Metadata.AddProperty(PropertyAttributes.HasDefault | PropertyAttributes.SpecialName, image.String("P"),
            image.Blob(TestImage.Signature(e => e.PropertySignature(isInstanceProperty: true).Parameters(0, r => r.Type().Int32(), p => { }))));
        image.Metadata.AddConstant(property, 3);
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, get);
        EventDefinitionHandle @event = image.Metadata.AddEvent(EventAttributes.SpecialName, image.String("E"), handler);
        image.Metadata.AddEventMap(type, @event);
        image.Metadata.AddMethodSemantics(@event, MethodSemanticsAttributes.Adder, add);
        image.Metadata.AddMethodSemantics(@event, MethodSemanticsAttributes.Remover, remove);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: get_P (06000001)
            // 		Flags     : [Public] [HideBySig] [ReuseSlot] [SpecialName]  (00000886)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: I4
            // 		No arguments.
            // 
            // 	Method #2 (06000002) 
            // 	-------------------------------------------------------
            // 		MethodName: add_E (06000002)
            // 		Flags     : [Public] [ReuseSlot] [SpecialName]  (00000806)
            // 		RVA       : 0x00002053
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  Class System.EventHandler
            // 
            // 	Method #3 (06000003) 
            // 	-------------------------------------------------------
            // 		MethodName: remove_E (06000003)
            // 		Flags     : [Public] [ReuseSlot] [SpecialName]  (00000806)
            // 		RVA       : 0x00002055
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  Class System.EventHandler
            // 
            // 	Property #1 (17000001)
            // 	-------------------------------------------------------
            // 		Prop.Name : P (17000001)
            // 		Flags     : [SpecialName] [HasDefault]  (00001200)
            // 		CallCnvntn: [PROPERTY]
            // 		hasThis 
            // 		ReturnType: I4
            // 		No arguments.
            // 		Setter    : (06000000) 
            // 		Getter    : (06000001) get_P
            // 		0 Others
            // 
            // 	Event #1 (14000001)
            // 	-------------------------------------------------------
            // 		Name      : E (14000001)
            // 		Flags     : [SpecialName]  (00000200)
            // 		EventType : 01000002 [TypeRef]
            // 		AddOnMethd: (06000002) add_E
            // 		RmvOnMethd: (06000003) remove_E
            // 		FireMethod: (06000000) 
            // 		0 OtherMethods
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.EventHandler
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .method public hidebysig specialname instance int32 
                      get_P() cil managed
              {
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldc.i4.0
                IL_0001:  ret
              } // end of method C::get_P

              .method public specialname instance void 
                      add_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::add_E

              .method public specialname instance void 
                      remove_E(class [System.Runtime]System.EventHandler A_1) cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::remove_E

              .event specialname [System.Runtime]System.EventHandler E
              {
                .addon instance void N.C::add_E(class [System.Runtime]System.EventHandler)
                .removeon instance void N.C::remove_E(class [System.Runtime]System.EventHandler)
              } // end of event C::E
              .property specialname instance callconv(8) int32
                      P() = int32(0x00000003)
              {
                .get instance int32 N.C::get_P()
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void MemberReferences()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle console = image.CoreType("System", "Console");
        MemberReferenceHandle writeLine = image.AddMemberReference(console, "WriteLine",
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Void(), p => p.AddParameter().Type().String())));
        MemberReferenceHandle empty = image.AddMemberReference(image.CoreType("System", "String"), "Empty", TestImage.FieldSignature(t => t.String()));
        ModuleReferenceHandle module = image.Metadata.AddModuleReference(image.String("other.dll"));
        MemberReferenceHandle global = image.AddMemberReference(module, "Global", TestImage.VoidMethodSignature());
        MemberReferenceHandle varargs = image.AddMemberReference(console, "Write",
            TestImage.Signature(e => e.MethodSignature(SignatureCallingConvention.VarArgs).Parameters(1, r => r.Void(), p => p.AddParameter().Type().String())));
        image.AddStaticMethod("Use", il =>
        {
            il.LoadString(image.Metadata.GetOrAddUserString("x"));
            il.Call(writeLine);
            il.OpCode(ILOpCode.Ldsfld);
            il.Token(empty);
            il.OpCode(ILOpCode.Pop);
            il.Call(global);
            il.LoadString(image.Metadata.GetOrAddUserString("y"));
            il.Call(varargs);
            il.OpCode(ILOpCode.Ret);
        });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: Use (06000001)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Console
            // 	MemberRef #1 (0a000001)
            // 	-------------------------------------------------------
            // 		Member: (0a000001) WriteLine: 
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  String
            // 	MemberRef #2 (0a000004)
            // 	-------------------------------------------------------
            // 		Member: (0a000004) Write: 
            // 		CallCnvntn: [VARARG]
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  String
            // 
            // TypeRef #3 (01000003)
            // -------------------------------------------------------
            // Token:             0x01000003
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.String
            // 	MemberRef #1 (0a000002)
            // 	-------------------------------------------------------
            // 		Member: (0a000002) Empty: 
            // 		CallCnvntn: [FIELD]
            // 		Field type:  String
            // 
            // ModuleRef #1 (1a000001)
            // -------------------------------------------------------
            // 		ModuleRef: (1a000001) other.dll: 
            // 	MemberRef #1 (0a000003)
            // 	-------------------------------------------------------
            // 		Member: (0a000003) Global: 
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // User Strings
            // -------------------------------------------------------
            // 70000001 : ( 1) L"x"
            // 70000005 : ( 1) L"y"
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .module extern other.dll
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
              .method public hidebysig static void  Use() cil managed
              {
                // Code size       32 (0x20)
                .maxstack  8
                IL_0000:  ldstr      "x"
                IL_0005:  call       void [System.Runtime]System.Console::WriteLine(string)
                IL_000a:  ldsfld     string [System.Runtime]System.String::Empty
                IL_000f:  pop
                IL_0010:  call       void [.module other.dll]::Global()
                IL_0015:  ldstr      "y"
                IL_001a:  call       vararg void [System.Runtime]System.Console::Write(string)
                IL_001f:  ret
              } // end of method C::Use

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void CustomAttributes()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle kind = image.CoreType("System", "AttributeTargets");
        MemberReferenceHandle usage = image.AttributeConstructor("System", "AttributeUsageAttribute", p => p.AddParameter().Type().Type(kind, true), 1);
        var value = new BlobBuilder();
        new BlobEncoder(value).CustomAttributeSignature(
            fixedArguments => fixedArguments.AddArgument().Scalar().Constant(4),
            named =>
            {
                NamedArgumentsEncoder arguments = named.Count(3);
                arguments.AddArgument(isField: false, out NamedArgumentTypeEncoder t1, out NameEncoder n1, out LiteralEncoder l1);
                t1.ScalarType().Boolean();
                n1.Name("AllowMultiple");
                l1.Scalar().Constant(true);
                arguments.AddArgument(isField: true, out NamedArgumentTypeEncoder t2, out NameEncoder n2, out LiteralEncoder l2);
                t2.SZArray().ElementType().String();
                n2.Name("Names");
                LiteralsEncoder items = l2.Vector().Count(2);
                items.AddLiteral().Scalar().Constant("a");
                items.AddLiteral().Scalar().Constant(null);
                arguments.AddArgument(isField: true, out NamedArgumentTypeEncoder t3, out NameEncoder n3, out LiteralEncoder l3);
                t3.ScalarType().SystemType();
                n3.Name("Type");
                l3.Scalar().SystemType("System.Int32");
            });
        image.Metadata.AddCustomAttribute(type, usage, image.Blob(value));
        image.Metadata.AddCustomAttribute(image.Assembly, image.AttributeConstructor("System", "CLSCompliantAttribute", p => p.AddParameter().Type().Boolean(), 1),
            image.Blob(0x01, 0x00, 0x01, 0x00, 0x00));
        image.Metadata.AddCustomAttribute(EntityHandle.ModuleDefinition, image.AttributeConstructor("System", "ObsoleteAttribute"), image.Blob(0x01, 0x00, 0x00, 0x00));
        image.Metadata.AddCustomAttribute(type, image.AttributeConstructor("System", "BrokenAttribute"), image.Blob(0x02, 0x00));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // 	CustomAttribute #1 (0c000001)
            // 	-------------------------------------------------------
            // 		CustomAttribute Type: 0a000003
            // 		CustomAttributeName: System.ObsoleteAttribute :: instance void .ctor()
            // 		Length: 4
            // 		Value : 01 00 00 00                                      >                <
            // 		ctor args: ()
            // 
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	CustomAttribute #1 (0c000003)
            // 	-------------------------------------------------------
            // 		CustomAttribute Type: 0a000001
            // 		CustomAttributeName: System.AttributeUsageAttribute :: instance void .ctor(value class System.AttributeTargets)
            // 		Length: 61
            // 		Value : 01 00 04 00 00 00 03 00  54 02 0d 41 6c 6c 6f 77 >        T  Allow<
            //                       : 4d 75 6c 74 69 70 6c 65  01 53 1d 0e 05 4e 61 6d >Multiple S   Nam<
            //                       : 65 73 02 00 00 00 01 61  ff 53 50 04 54 79 70 65 >es     a SP Type<
            //                       : 0c 53 79 73 74 65 6d 2e  49 6e 74 33 32          > System.Int32   <
            // 		ctor args: <can not decode: The underlying type of enum System.AttributeTargets is unknown.>
            // 
            // 	CustomAttribute #2 (0c000004)
            // 	-------------------------------------------------------
            // 		CustomAttribute Type: 0a000004
            // 		CustomAttributeName: System.BrokenAttribute :: instance void .ctor()
            // 		Length: 2
            // 		Value : 02 00                                            >                <
            // 		ctor args: <can not decode: Format of the executable (.exe) or library (.dll) is invalid.>
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.AttributeTargets
            // 
            // TypeRef #3 (01000003)
            // -------------------------------------------------------
            // Token:             0x01000003
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.AttributeUsageAttribute
            // 	MemberRef #1 (0a000001)
            // 	-------------------------------------------------------
            // 		Member: (0a000001) .ctor: 
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  ValueClass System.AttributeTargets
            // 
            // TypeRef #4 (01000004)
            // -------------------------------------------------------
            // Token:             0x01000004
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.CLSCompliantAttribute
            // 	MemberRef #1 (0a000002)
            // 	-------------------------------------------------------
            // 		Member: (0a000002) .ctor: 
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  Boolean
            // 
            // TypeRef #5 (01000005)
            // -------------------------------------------------------
            // Token:             0x01000005
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.ObsoleteAttribute
            // 	MemberRef #1 (0a000003)
            // 	-------------------------------------------------------
            // 		Member: (0a000003) .ctor: 
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // TypeRef #6 (01000006)
            // -------------------------------------------------------
            // Token:             0x01000006
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.BrokenAttribute
            // 	MemberRef #1 (0a000004)
            // 	-------------------------------------------------------
            // 		Member: (0a000004) .ctor: 
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 	CustomAttribute #1 (0c000002)
            // 	-------------------------------------------------------
            // 		CustomAttribute Type: 0a000002
            // 		CustomAttributeName: System.CLSCompliantAttribute :: instance void .ctor(bool)
            // 		Length: 5
            // 		Value : 01 00 01 00 00                                   >                <
            // 		ctor args: (true)
            // 
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly test
            {
              .custom instance void [System.Runtime]System.CLSCompliantAttribute::.ctor(bool) = ( 01 00 01 00 00 ) 
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .custom instance void [System.Runtime]System.ObsoleteAttribute::.ctor() = ( 01 00 00 00 ) 
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .custom instance void [System.Runtime]System.AttributeUsageAttribute::.ctor(valuetype [System.Runtime]System.AttributeTargets) = ( 01 00 04 00 00 00 03 00 54 02 0D 41 6C 6C 6F 77   // ........T..Allow
                                                                                                                                                 4D 75 6C 74 69 70 6C 65 01 53 1D 0E 05 4E 61 6D   // Multiple.S...Nam
                                                                                                                                                 65 73 02 00 00 00 01 61 FF 53 50 04 54 79 70 65   // es.....a.SP.Type
                                                                                                                                                 0C 53 79 73 74 65 6D 2E 49 6E 74 33 32 )          // .System.Int32
              .custom instance void [System.Runtime]System.BrokenAttribute::.ctor() = ( 02 00 ) 
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void DeclarativeSecurity()
    {
        var image = new TestImage();
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public | TypeAttributes.HasSecurity, image.ObjectType);
        MethodDefinitionHandle method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HasSecurity,
            TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        image.Metadata.AddDeclarativeSecurityAttribute(type, DeclarativeSecurityAction.Demand, image.Blob(System.Text.Encoding.Unicode.GetBytes("<PermissionSet/>")));
        var binary = new BlobBuilder();
        binary.WriteByte((byte)'.');
        binary.WriteCompressedInteger(1);
        binary.WriteSerializedString("System.Security.Permissions.SecurityPermissionAttribute, System.Runtime");
        var properties = new BlobBuilder();
        properties.WriteCompressedInteger(1);
        properties.WriteByte(0x54);
        properties.WriteByte(0x02);
        properties.WriteSerializedString("UnmanagedCode");
        properties.WriteBoolean(true);
        binary.WriteCompressedInteger(properties.Count);
        binary.LinkSuffix(properties);
        image.Metadata.AddDeclarativeSecurityAttribute(method, DeclarativeSecurityAction.LinkDemand, image.Blob(binary));
        image.Metadata.AddDeclarativeSecurityAttribute(image.Assembly, DeclarativeSecurityAction.RequestMinimum, image.Blob((byte)'.', 0x01, 0x05));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass] [HasSecurity]  (00040001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot] [HasSecurity]  (00004016)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 		Permission #1 (0e000001)
            // 		-------------------------------------------------------
            // 			Action    : LinktimeCheck
            // 			BlobLen   : 93
            // 		Blob: 2e 01 47 53 79 73 74 65  6d 2e 53 65 63 75 72 69  74 79 2e 50 65 72 6d 69 
            //                     : 73 73 69 6f 6e 73 2e 53  65 63 75 72 69 74 79 50  65 72 6d 69 73 73 69 6f 
            //                     : 6e 41 74 74 72 69 62 75  74 65 2c 20 53 79 73 74  65 6d 2e 52 75 6e 74 69 
            //                     : 6d 65 12 01 54 02 0d 55  6e 6d 61 6e 61 67 65 64  43 6f 64 65 01 
            // 
            // 
            // 	Permission #1 (0e000003)
            // 	-------------------------------------------------------
            // 		Action    : Demand
            // 		BlobLen   : 32
            // 	Blob: 3c 00 50 00 65 00 72 00  6d 00 69 00 73 00 73 00  69 00 6f 00 6e 00 53 00 
            //             : 65 00 74 00 2f 00 3e 00 
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 		Permission #1 (0e000002)
            // 		-------------------------------------------------------
            // 			Action    : RequestMinimum
            // 			BlobLen   : 3
            // 		Blob: 2e 01 05 
            // 
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly test
            {
              .permissionset reqmin
                        bytearray (2E 01 05 )                                        // ...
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
              .permissionset demand
                        bytearray (3C 00 50 00 65 00 72 00 6D 00 69 00 73 00 73 00   // <.P.e.r.m.i.s.s.
                                   69 00 6F 00 6E 00 53 00 65 00 74 00 2F 00 3E 00 ) // i.o.n.S.e.t./.>.
              .method public static void  M() cil managed
              {
                .permissionset linkcheck
                           = {class 'System.Security.Permissions.SecurityPermissionAttribute, System.Runtime' = {property bool 'UnmanagedCode' = bool(true)}}
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void TypeAndMethodSpecifications()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        TypeReferenceHandle list = image.CoreType("System.Collections.Generic", "List`1");
        TypeSpecificationHandle listOfInt = image.Metadata.AddTypeSpecification(image.Blob(TestImage.Signature(e =>
            e.TypeSpecificationSignature().GenericInstantiation(list, 1, false).AddArgument().Int32())));
        image.Metadata.AddTypeSpecification(image.Blob(TestImage.Signature(e =>
        {
            e.TypeSpecificationSignature().Array(out SignatureTypeEncoder element, out ArrayShapeEncoder shape);
            element.Pointer().Char();
            shape.Shape(2, [3], [0, -1]);
        })));
        image.Metadata.AddTypeSpecification(image.Blob(TestImage.Signature(e => e.TypeSpecificationSignature().FunctionPointer().Parameters(1, r => r.Void(), p => p.AddParameter().Type().SZArray().Object()))));
        MemberReferenceHandle add = image.AddMemberReference(listOfInt, "Add", TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(1, r => r.Void(), p => p.AddParameter().Type().GenericTypeParameter(0))));
        MemberReferenceHandle empty = image.AddMemberReference(image.CoreType("System", "Array"), "Empty",
            TestImage.Signature(e => e.MethodSignature(genericParameterCount: 1).Parameters(0, r => r.Type().SZArray().GenericMethodTypeParameter(0), p => { })));
        MethodSpecificationHandle emptyOfString = image.Metadata.AddMethodSpecification(empty, image.Blob(TestImage.Signature(e => e.MethodSpecificationSignature(1).AddArgument().String())));
        image.AddStaticMethod("Use", il =>
        {
            il.OpCode(ILOpCode.Ldnull);
            il.LoadConstantI4(1);
            il.Call(add);
            il.Call(emptyOfString);
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Ret);
        });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: Use (06000001)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Collections.Generic.List`1
            // 
            // TypeRef #3 (01000003)
            // -------------------------------------------------------
            // Token:             0x01000003
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Array
            // 	MemberRef #1 (0a000002)
            // 	-------------------------------------------------------
            // 		Member: (0a000002) Empty: 
            // 		CallCnvntn: [DEFAULT]
            // 		generic 
            // 		Type Arity:1 
            // 		ReturnType: SZArray MVar!!0
            // 		No arguments.
            // 
            // TypeSpec #1 (1b000001)
            // -------------------------------------------------------
            // 	TypeSpec : GenericInst Class System.Collections.Generic.List`1< I4>
            // 	MemberRef #1 (0a000001)
            // 	-------------------------------------------------------
            // 		Member: (0a000001) Add: 
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		1 Arguments
            // 			Argument #1:  Var!0
            // 
            // TypeSpec #2 (1b000002)
            // -------------------------------------------------------
            // 	TypeSpec : MDArray Ptr Char 2 1 3 2 0 -1
            // 
            // TypeSpec #3 (1b000003)
            // -------------------------------------------------------
            // 	TypeSpec : FNPTR [DEFAULT] Void( SZArray Object )
            // 
            // MethodSpec #1 (2b000001)
            // 	Parent   : 0x0a000002
            // 		CallCnvntn: [GENERICINST]
            // 		1 Arguments
            // 			Argument #1:  String
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
              .method public hidebysig static void  Use() cil managed
              {
                // Code size       14 (0xe)
                .maxstack  8
                IL_0000:  ldnull
                IL_0001:  ldc.i4.1
                IL_0002:  call       instance void class [System.Runtime]System.Collections.Generic.List`1<int32>::Add(!0)
                IL_0007:  call       !!0[] [System.Runtime]System.Array::Empty<string>()
                IL_000c:  pop
                IL_000d:  ret
              } // end of method C::Use

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void StandaloneSignatures()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        StandaloneSignatureHandle locals = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
        {
            LocalVariablesEncoder l = e.LocalVariableSignature(2);
            l.AddVariable().Type(isPinned: true).Object();
            LocalVariableTypeEncoder modified = l.AddVariable();
            modified.CustomModifiers().AddModifier(image.CoreType("System.Runtime.CompilerServices", "IsVolatile"), false);
            modified.Type().Int32();
        })));
        StandaloneSignatureHandle callSite = image.Metadata.AddStandaloneSignature(image.Blob(TestImage.Signature(e =>
            e.MethodSignature(SignatureCallingConvention.StdCall).Parameters(1, r => r.Type().IntPtr(), p => p.AddParameter().Type().UIntPtr()))));
        image.AddStaticMethod("M", il =>
        {
            il.OpCode(ILOpCode.Ldc_i4_0);
            il.OpCode(ILOpCode.Ldc_i4_0);
            il.OpCode(ILOpCode.Calli);
            il.Token(callSite);
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Ret);
        }, localVariables: locals);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // TypeRef #2 (01000002)
            // -------------------------------------------------------
            // Token:             0x01000002
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Runtime.CompilerServices.IsVolatile
            // 
            // Signature #1 (0x11000001)
            // -------------------------------------------------------
            // 		CallCnvntn: [LOCALSIG]
            // 		2 Arguments
            // 			Argument #1: PINNED Object
            // 			Argument #2:  CMOD_REQD System.Runtime.CompilerServices.IsVolatile I4
            // 
            // Signature #2 (0x11000002)
            // -------------------------------------------------------
            // 		CallCnvntn: [STDCALL]
            // 		ReturnType: I
            // 		1 Arguments
            // 			Argument #1:  U
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
                // Code size       9 (0x9)
                .maxstack  8
                .locals init (object pinned V_0,
                         int32 modreq([System.Runtime]System.Runtime.CompilerServices.IsVolatile) V_1)
                IL_0000:  ldc.i4.0
                IL_0001:  ldc.i4.0
                IL_0002:  calli      unmanaged stdcall native int(native uint)
                IL_0007:  pop
                IL_0008:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void ManifestTables()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        AssemblyReferenceHandle other = image.Metadata.AddAssemblyReference(image.String("Other"), new Version(1, 2, 3, 4), image.String("en-US"),
            image.Blob(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16), AssemblyFlags.PublicKey | AssemblyFlags.Retargetable, image.Blob(0xAA, 0xBB));
        AssemblyFileHandle file = image.Metadata.AddAssemblyFile(image.String("data.bin"), image.Blob(0x01, 0x02, 0x03), containsMetadata: false);
        image.Metadata.AddExportedType(TypeAttributes.Public | TypeAttributes.Forwarder, image.String("N"), image.String("Forwarded"), other, 0);
        image.Metadata.AddExportedType(TypeAttributes.Public, image.String("N"), image.String("InFile"), file, 0x02000005);
        image.ManagedResources.WriteInt32(3);
        image.ManagedResources.WriteBytes(new byte[] { 1, 2, 3 });
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("embedded.txt"), default, 0);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Private, image.String("linked.txt"), file, 0);
        image.Metadata.AddManifestResource(ManifestResourceAttributes.Public, image.String("elsewhere.txt"), other, 0);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // AssemblyRef #2 (23000002)
            // -------------------------------------------------------
            // 	Token: 0x23000002
            // 	Public Key or Token: 01 02 03 04 05 06 07 08  09 0a 0b 0c 0d 0e 0f 10 
            // 	Name: Other
            // 	Version: 1.2.3.4
            // 	Major Version: 0x00000001
            // 	Minor Version: 0x00000002
            // 	Build Number: 0x00000003
            // 	Revision Number: 0x00000004
            // 	Locale: en-US
            // 	HashValue Blob: aa bb 
            // 	Flags: [PublicKey] [Retargetable]  (00000101)
            // 
            // 
            // File #1 (26000001)
            // -------------------------------------------------------
            // 	Token: 0x26000001
            // 	Name : data.bin
            // 	HashValue Blob : 01 02 03 
            // 	Flags : [ContainsNoMetaData]  (00000001)
            // 
            // 
            // ExportedType #1 (27000001)
            // -------------------------------------------------------
            // 	Token: 0x27000001
            // 	Name: N.Forwarded
            // 	Implementation token: 0x23000002
            // 	TypeDef token: 0x00000000
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass] [Forwarder]  (00200001)
            // 
            // 
            // ExportedType #2 (27000002)
            // -------------------------------------------------------
            // 	Token: 0x27000002
            // 	Name: N.InFile
            // 	Implementation token: 0x26000001
            // 	TypeDef token: 0x02000005
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 
            // 
            // ManifestResource #1 (28000001)
            // -------------------------------------------------------
            // 	Token: 0x28000001
            // Name: embedded.txt
            // Implementation token: 0x26000000
            // Offset: 0x00000000
            // 	Flags: [Public]  (00000001)
            // 
            // 
            // ManifestResource #2 (28000002)
            // -------------------------------------------------------
            // 	Token: 0x28000002
            // Name: linked.txt
            // Implementation token: 0x26000001
            // Offset: 0x00000000
            // 	Flags: [Private]  (00000002)
            // 
            // 
            // ManifestResource #3 (28000003)
            // -------------------------------------------------------
            // 	Token: 0x28000003
            // Name: elsewhere.txt
            // Implementation token: 0x23000002
            // Offset: 0x00000000
            // 	Flags: [Public]  (00000001)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly extern retargetable Other
            {
              .publickey = (01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 ) 
              .hash = (AA BB ) 
              .ver 1:2:3:4
              .locale = (65 00 6E 00 2D 00 55 00 53 00 00 00 )             // e.n.-.U.S...
            }
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .file nometadata data.bin
                .hash = (01 02 03 ) 
            .class extern public forwarder N.Forwarded
            {
              .assembly extern Other
            }
            .class extern public N.InFile
            {
              .file data.bin
              .class 0x02000005
            }
            .mresource public embedded.txt
            {
              // Offset: 0x00000000 Length: 0x00000003
            }
            .mresource private linked.txt
            {
              .file data.bin at 0x00000000
            }
            .mresource public elsewhere.txt
            {
              .assembly extern Other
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

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void AssemblyWithPublicKey()
    {
        var image = new TestImage(addAssembly: false);
        image.Metadata.AddAssembly(image.String("test"), new Version(1, 0, 0, 0), image.String("fr"), image.Blob(0x00, 0x24, 0x00, 0x00),
            AssemblyFlags.PublicKey | AssemblyFlags.EnableJitCompileTracking | AssemblyFlags.DisableJitCompileOptimizer, AssemblyHashAlgorithm.Sha256);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    : 00 24 00 00 
            // 	Hash Algorithm : 0x0000800c
            // 	Version: 1.0.0.0
            // 	Major Version: 0x00000001
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: fr
            // 	Flags : [PublicKey]  (0000c001)
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


            // Metadata version: v4.0.30319
            .assembly test
            {
              .publickey = (00 24 00 00 )                                     // .$..
              .hash algorithm 0x0000800C
              .ver 1:0:0:0
              .locale = (66 00 72 00 00 00 )                               // f.r...
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void UserStrings()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddStaticMethod("M", il =>
        {
            il.LoadString(image.Metadata.GetOrAddUserString("hello"));
            il.LoadString(image.Metadata.GetOrAddUserString(""));
            il.LoadString(image.Metadata.GetOrAddUserString("tab\tnew\nline \u00e9\u4e2d"));
            il.LoadString(image.Metadata.GetOrAddUserString(new string('x', 100)));
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Pop);
            il.OpCode(ILOpCode.Ret);
        });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: M (06000001)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // User Strings
            // -------------------------------------------------------
            // 70000001 : ( 5) L"hello"
            // 7000000d : ( 0) L""
            // 7000000f : (15) L"tab\tnew\nline .."
            // 		User string has unprintables, hex format below:
            // 		0074 0061 0062 0009 006e 0065 0077 000a 006c 0069 006e 0065 0020 00e9 4e2d 
            // 7000002f : (100) L"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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
                // Code size       25 (0x19)
                .maxstack  8
                IL_0000:  ldstr      "hello"
                IL_0005:  ldstr      ""
                IL_000a:  ldstr      bytearray (74 00 61 00 62 00 09 00 6E 00 65 00 77 00 0A 00   // t.a.b...n.e.w...
                                                6C 00 69 00 6E 00 65 00 20 00 E9 00 2D 4E )       // l.i.n.e. ...-N
                IL_000f:  ldstr      "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"
                + "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"
                IL_0014:  pop
                IL_0015:  pop
                IL_0016:  pop
                IL_0017:  pop
                IL_0018:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void GlobalMembers()
    {
        var image = new TestImage();
        image.AddType("", "<Module>", 0);
        image.AddField("s_global", FieldAttributes.Public | FieldAttributes.Static, t => t.Int32());
        image.AddMethod("GlobalMethod", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: <Module>  (02000002)
            // 	Flags     : [NotPublic] [AutoLayout] [Class] [AnsiClass]  (00000000)
            // 	Extends   : 01000000 [TypeRef] 
            // 	Field #1 (04000001)
            // 	-------------------------------------------------------
            // 		Field Name: s_global (04000001)
            // 		Flags     : [Public] [Static]  (00000016)
            // 		CallCnvntn: [FIELD]
            // 		Field type:  I4
            // 
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: GlobalMethod (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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

            .class private auto ansi $TD$2
            {
              .field public static int32 s_global
              .method public static void  GlobalMethod() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method $TD$2::GlobalMethod

            } // end of class $TD$2


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo());
    }

    [Fact]
    public void Unresolved()
    {
        var image = new TestImage();
        image.AddMethod("Global", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        image.Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract, MethodImplAttributes.ForwardRef,
            image.String("InInterface"), image.Blob(TestImage.VoidMethodSignature(isInstanceMethod: true)), -1, default);
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.ForwardRef,
            image.String("Forwarded"), image.Blob(TestImage.VoidMethodSignature()), -1, default);
        image.Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl, MethodImplAttributes.ForwardRef,
            image.String("Imported"), image.Blob(TestImage.VoidMethodSignature()), -1, default);
        image.Metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.ForwardRef | MethodImplAttributes.InternalCall,
            image.String("Intrinsic"), image.Blob(TestImage.VoidMethodSignature()), -1, default);
        MemberReferenceHandle missing = image.AddMemberReference(MetadataTokens.TypeDefinitionHandle(1), "Missing", TestImage.VoidMethodSignature());
        MemberReferenceHandle global = image.AddMemberReference(MetadataTokens.TypeDefinitionHandle(1), "Global", TestImage.VoidMethodSignature());
        image.AddStaticMethod("Use", il =>
        {
            il.Call(missing);
            il.Call(global);
            il.OpCode(ILOpCode.Ret);
        });
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ================================= M E T A I N F O ================================================

            // ===========================================================
            // ScopeName : test.dll
            // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            // ===========================================================
            // Global functions
            // -------------------------------------------------------
            // 	Method #1 (06000001) 
            // 	-------------------------------------------------------
            // 		MethodName: Global (06000001)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00002050
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 		-1 Parameters
            // 
            // 
            // Global fields
            // -------------------------------------------------------
            // 
            // Global MemberRefs
            // -------------------------------------------------------
            // 	MemberRef #1 (0a000001)
            // 	-------------------------------------------------------
            // 		Member: (0a000001) Missing: 
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 	MemberRef #2 (0a000002)
            // 	-------------------------------------------------------
            // 		Member: (0a000002) Global: 
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // TypeDef #1 (02000002)
            // -------------------------------------------------------
            // 	TypDefName: N.I  (02000002)
            // 	Flags     : [Public] [AutoLayout] [Interface] [Abstract] [AnsiClass]  (000000a1)
            // 	Extends   : 01000000 [TypeRef] 
            // 	Method #1 (06000002) 
            // 	-------------------------------------------------------
            // 		MethodName: InInterface (06000002)
            // 		Flags     : [Public] [Virtual] [ReuseSlot] [Abstract]  (00000446)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [ForwardRef]  (00000010)
            // 		CallCnvntn: [DEFAULT]
            // 		hasThis 
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeDef #2 (02000003)
            // -------------------------------------------------------
            // 	TypDefName: N.C  (02000003)
            // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
            // 	Extends   : 01000001 [TypeRef] System.Object
            // 	Method #1 (06000003) 
            // 	-------------------------------------------------------
            // 		MethodName: Forwarded (06000003)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [ForwardRef]  (00000010)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 	Method #2 (06000004) 
            // 	-------------------------------------------------------
            // 		MethodName: Imported (06000004)
            // 		Flags     : [Public] [Static] [ReuseSlot] [PinvokeImpl]  (00002016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [ForwardRef]  (00000010)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 	Method #3 (06000005) 
            // 	-------------------------------------------------------
            // 		MethodName: Intrinsic (06000005)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [ForwardRef] [InternalCall]  (00001010)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 	Method #4 (06000006) 
            // 	-------------------------------------------------------
            // 		MethodName: Use (06000006)
            // 		Flags     : [Public] [Static] [HideBySig] [ReuseSlot]  (00000096)
            // 		RVA       : 0x00002052
            // 		ImplFlags : [IL] [Managed]  (00000000)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 
            // 
            // TypeRef #1 (01000001)
            // -------------------------------------------------------
            // Token:             0x01000001
            // ResolutionScope:   0x23000001
            // TypeRefName:       System.Object
            // 
            // Assembly
            // -------------------------------------------------------
            // 	Token: 0x20000001
            // 	Name : test
            // 	Public Key    :
            // 	Hash Algorithm : 0x00008004
            // 	Version: 0.0.0.0
            // 	Major Version: 0x00000000
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	Flags : [none] (00000000)
            // 
            // AssemblyRef #1 (23000001)
            // -------------------------------------------------------
            // 	Token: 0x23000001
            // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
            // 	Name: System.Runtime
            // 	Version: 10.0.0.0
            // 	Major Version: 0x0000000a
            // 	Minor Version: 0x00000000
            // 	Build Number: 0x00000000
            // 	Revision Number: 0x00000000
            // 	Locale: <null>
            // 	HashValue Blob:
            // 	Flags: [none] (00000000)
            // 
            // 
            // 
            // 
            // Coff symbol name overhead:  0
            // ===========================================================
            // 
            // Unresolved Externals
            // ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
            // 		MethodName: Forwarded (06000003)
            // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
            // 		RVA       : 0x00000000
            // 		ImplFlags : [IL] [Managed] [ForwardRef]  (00000010)
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // 		Member: (0a000001) Missing: 
            // 		CallCnvntn: [DEFAULT]
            // 		ReturnType: Void
            // 		No arguments.
            // ===========================================================
            // ================================= END OF METAINFO ================================================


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

            .method public static void  Global() cil managed
            {
              // Code size       1 (0x1)
              .maxstack  8
              IL_0000:  ret
            } // end of global method Global


            // =============================================================


            // =============== CLASS MEMBERS DECLARATION ===================

            .class interface public abstract auto ansi N.I
            {
              .method public abstract virtual instance void 
                      InInterface() cil managed forwardref
              {
              } // end of method I::InInterface

            } // end of class N.I

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public static void  Forwarded() cil managed forwardref
              {
              } // end of method C::Forwarded

              .method public static pinvokeimpl(/* No map */) 
                      void  Imported() cil managed forwardref
              {
              }
              .method public static void  Intrinsic() cil managed forwardref internalcall
              {
              } // end of method C::Intrinsic

              .method public hidebysig static void  Use() cil managed
              {
                // Code size       11 (0xb)
                .maxstack  8
                IL_0000:  call       void Missing()
                IL_0005:  call       void Global()
                IL_000a:  ret
              } // end of method C::Use

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), MetaInfo("UNREX"));
    }

    [Fact]
    public void MoreHex() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // ScopeName : test.dll
        // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        // ===========================================================
        // Global functions
        // -------------------------------------------------------
        // 
        // Global fields
        // -------------------------------------------------------
        // 
        // Global MemberRefs
        // -------------------------------------------------------
        // 
        // TypeDef #1 (02000002)
        // -------------------------------------------------------
        // 	TypDefName: N.C  (02000002)
        // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
        // 	Extends   : 01000001 [TypeRef] System.Object
        // 	Method #1 (06000001) 
        // 	-------------------------------------------------------
        // 		MethodName: M (06000001)
        // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
        // 		RVA       : 0x00002050
        // 		ImplFlags : [IL] [Managed]  (00000000)
        // 		CallCnvntn: [DEFAULT]
        // 		ReturnType: Void
        // 		No arguments.
        // 		Signature : 00 00 01 
        // 
        // 
        // TypeRef #1 (01000001)
        // -------------------------------------------------------
        // Token:             0x01000001
        // ResolutionScope:   0x23000001
        // TypeRefName:       System.Object
        // 
        // Assembly
        // -------------------------------------------------------
        // 	Token: 0x20000001
        // 	Name : test
        // 	Public Key    :
        // 	Hash Algorithm : 0x00008004
        // 	Version: 0.0.0.0
        // 	Major Version: 0x00000000
        // 	Minor Version: 0x00000000
        // 	Build Number: 0x00000000
        // 	Revision Number: 0x00000000
        // 	Locale: <null>
        // 	Flags : [none] (00000000)
        // 
        // AssemblyRef #1 (23000001)
        // -------------------------------------------------------
        // 	Token: 0x23000001
        // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
        // 	Name: System.Runtime
        // 	Version: 10.0.0.0
        // 	Major Version: 0x0000000a
        // 	Minor Version: 0x00000000
        // 	Build Number: 0x00000000
        // 	Revision Number: 0x00000000
        // 	Locale: <null>
        // 	HashValue Blob:
        // 	Flags: [none] (00000000)
        // 
        // 
        // 
        // 
        // Coff symbol name overhead:  0
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("hex"));

    [Fact]
    public void MetadataHeader() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // Metadata section: 0x424a5342, version: 1.1, extra: 0, version len: 12, version: v4.0.30319
        //            flags: 0x00, streams: 5
        // Stream 0: name: #~, size 152
        // Stream 1: name: #Strings, size 60
        // Stream 2: name: #US, size 4
        // Stream 3: name: #GUID, size 16
        // Stream 4: name: #Blob, size 16
        // Metadata header: 2.0, heaps: 0x00, rid: 0x01, valid: 0x0000000900000047, sorted: 0x000016003301fa00
        // 
        // Strings: 59(0x3b), Blobs: 16(0x10), Guids: 16(0x10), User strings: 4(0x4)
        //  0(0): Module               cRecs:    1(0x1), cbRec: 10(0xa), cbTable:    10(0xa)
        //  1(0x1): TypeRef              cRecs:    1(0x1), cbRec:  6(0x6), cbTable:     6(0x6)
        //  2(0x2): TypeDef              cRecs:    2(0x2), cbRec: 14(0xe), cbTable:    28(0x1c)
        //  3(0x3): FieldPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //  4(0x4): Field                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //  5(0x5): MethodPtr            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //  6(0x6): Method               cRecs:    1(0x1), cbRec: 14(0xe), cbTable:    14(0xe)
        //  7(0x7): ParamPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //  8(0x8): Param                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //  9(0x9): InterfaceImpl        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 10(0xa): MemberRef            cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 11(0xb): Constant             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 12(0xc): CustomAttribute      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 13(0xd): FieldMarshal         cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 14(0xe): DeclSecurity         cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 15(0xf): ClassLayout          cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 16(0x10): FieldLayout          cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 17(0x11): StandAloneSig        cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 18(0x12): EventMap             cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 19(0x13): EventPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 20(0x14): Event                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 21(0x15): PropertyMap          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 22(0x16): PropertyPtr          cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 23(0x17): Property             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 24(0x18): MethodSemantics      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 25(0x19): MethodImpl           cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 26(0x1a): ModuleRef            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 27(0x1b): TypeSpec             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 28(0x1c): ImplMap              cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 29(0x1d): FieldRVA             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 30(0x1e): ENCLog               cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 31(0x1f): ENCMap               cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 32(0x20): Assembly             cRecs:    1(0x1), cbRec: 22(0x16), cbTable:    22(0x16)
        // 33(0x21): AssemblyProcessor    cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 34(0x22): AssemblyOS           cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        // 35(0x23): AssemblyRef          cRecs:    1(0x1), cbRec: 20(0x14), cbTable:    20(0x14)
        // 36(0x24): AssemblyRefProcessor cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 37(0x25): AssemblyRefOS        cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        // 38(0x26): File                 cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 39(0x27): ExportedType         cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        // 40(0x28): ManifestResource     cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        // 41(0x29): NestedClass          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 42(0x2a): GenericParam         cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 43(0x2b): MethodSpec           cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 44(0x2c): GenericParamConstraint cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 45(0x2d): Dummy1               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 46(0x2e): Dummy2               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 47(0x2f): Dummy3               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        // 48(0x30): Document             cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        // 49(0x31): MethodDebugInformation cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 50(0x32): LocalScope           cRecs:    0(0), cbRec: 16(0x10), cbTable:     0(0)
        // 51(0x33): LocalVariable        cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        // 52(0x34): LocalConstant        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // 53(0x35): ImportScope          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("mdheader"));

    [Fact]
    public void Csv() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // Name,Size,cRecs,cbRec
        // Strings,59
        // Blobs,16
        // Guids,16
        // Module,10,1,10
        // TypeRef,6,1,6
        // TypeDef,28,2,14
        // FieldPtr,0,0,2
        // Field,0,0,6
        // MethodPtr,0,0,2
        // Method,14,1,14
        // ParamPtr,0,0,2
        // Param,0,0,6
        // InterfaceImpl,0,0,4
        // MemberRef,0,0,6
        // Constant,0,0,6
        // CustomAttribute,0,0,6
        // FieldMarshal,0,0,4
        // DeclSecurity,0,0,6
        // ClassLayout,0,0,8
        // FieldLayout,0,0,6
        // StandAloneSig,0,0,2
        // EventMap,0,0,4
        // EventPtr,0,0,2
        // Event,0,0,6
        // PropertyMap,0,0,4
        // PropertyPtr,0,0,2
        // Property,0,0,6
        // MethodSemantics,0,0,6
        // MethodImpl,0,0,6
        // ModuleRef,0,0,2
        // TypeSpec,0,0,2
        // ImplMap,0,0,8
        // FieldRVA,0,0,6
        // ENCLog,0,0,8
        // ENCMap,0,0,4
        // Assembly,22,1,22
        // AssemblyProcessor,0,0,4
        // AssemblyOS,0,0,12
        // AssemblyRef,20,1,20
        // AssemblyRefProcessor,0,0,6
        // AssemblyRefOS,0,0,14
        // File,0,0,8
        // ExportedType,0,0,14
        // ManifestResource,0,0,12
        // NestedClass,0,0,4
        // GenericParam,0,0,8
        // MethodSpec,0,0,4
        // GenericParamConstraint,0,0,4
        // Dummy1,0,0,2
        // Dummy2,0,0,2
        // Dummy3,0,0,2
        // Document,0,0,8
        // MethodDebugInformation,0,0,4
        // LocalScope,0,0,16
        // LocalVariable,0,0,6
        // LocalConstant,0,0,4
        // ImportScope,0,0,4
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("csv"));

    [Fact]
    public void Schema() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // Metadata section: 0x424a5342, version: 1.1, extra: 0, version len: 12, version: v4.0.30319
        //            flags: 0x00, streams: 5
        // Stream 0: name: #~, size 152
        // Stream 1: name: #Strings, size 60
        // Stream 2: name: #US, size 4
        // Stream 3: name: #GUID, size 16
        // Stream 4: name: #Blob, size 16
        // Metadata header: 2.0, heaps: 0x00, rid: 0x01, valid: 0x0000000900000047, sorted: 0x000016003301fa00
        // 
        // Strings: 59(0x3b), Blobs: 16(0x10), Guids: 16(0x10), User strings: 4(0x4)
        //  0(0): Module               cRecs:    1(0x1), cbRec: 10(0xa), cbTable:    10(0xa)
        //   col  0:  Generation   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Mvid         oCol: 4, cbCol:2, GUID   
        //   col  3:  EncId        oCol: 6, cbCol:2, GUID   
        //   col  4:  EncBaseId    oCol: 8, cbCol:2, GUID   
        //  1(0x1): TypeRef              cRecs:    1(0x1), cbRec:  6(0x6), cbTable:     6(0x6)
        //   col  0:  ResolutionScope oCol: 0, cbCol:2, ResolutionScope
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Namespace    oCol: 4, cbCol:2, string 
        //  2(0x2): TypeDef              cRecs:    2(0x2), cbRec: 14(0xe), cbTable:    28(0x1c)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string 
        //   col  2:  Namespace    oCol: 6, cbCol:2, string 
        //   col  3:  Extends      oCol: 8, cbCol:2, TypeDefOrRef
        //   col  4:  FieldList    oCol: a, cbCol:2, Field  
        //   col  5:  MethodList   oCol: c, cbCol:2, Method 
        //  3(0x3): FieldPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Field        oCol: 0, cbCol:2, Field  
        //  4(0x4): Field                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        //  5(0x5): MethodPtr            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        //  6(0x6): Method               cRecs:    1(0x1), cbRec: 14(0xe), cbTable:    14(0xe)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:  ImplFlags    oCol: 4, cbCol:2, USHORT 
        //   col  2:  Flags        oCol: 6, cbCol:2, USHORT 
        //   col  3:  Name         oCol: 8, cbCol:2, string 
        //   col  4:  Signature    oCol: a, cbCol:2, blob   
        //   col  5:  ParamList    oCol: c, cbCol:2, Param  
        //  7(0x7): ParamPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Param        oCol: 0, cbCol:2, Param  
        //  8(0x8): Param                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Sequence     oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        //  9(0x9): InterfaceImpl        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  Interface    oCol: 2, cbCol:2, TypeDefOrRef
        // 10(0xa): MemberRef            cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Class        oCol: 0, cbCol:2, MemberRefParent
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        // 11(0xb): Constant             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Type         oCol: 0, cbCol:1, BYTE   
        //   col  1:* Parent       oCol: 2, cbCol:2, HasConstant
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // 12(0xc): CustomAttribute      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasCustomAttribute
        //   col  1:  Type         oCol: 2, cbCol:2, CustomAttributeType
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // 13(0xd): FieldMarshal         cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasFieldMarshal
        //   col  1:  NativeType   oCol: 2, cbCol:2, blob   
        // 14(0xe): DeclSecurity         cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Action       oCol: 0, cbCol:2, short  
        //   col  1:* Parent       oCol: 2, cbCol:2, HasDeclSecurity
        //   col  2:  PermissionSet oCol: 4, cbCol:2, blob   
        // 15(0xf): ClassLayout          cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  PackingSize  oCol: 0, cbCol:2, USHORT 
        //   col  1:  ClassSize    oCol: 2, cbCol:4, ULONG  
        //   col  2:* Parent       oCol: 6, cbCol:2, TypeDef
        // 16(0x10): FieldLayout          cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  OffSet       oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // 17(0x11): StandAloneSig        cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // 18(0x12): EventMap             cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  EventList    oCol: 2, cbCol:2, Event  
        // 19(0x13): EventPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Event        oCol: 0, cbCol:2, Event  
        // 20(0x14): Event                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  EventFlags   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  EventType    oCol: 4, cbCol:2, TypeDefOrRef
        // 21(0x15): PropertyMap          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  PropertyList oCol: 2, cbCol:2, Property
        // 22(0x16): PropertyPtr          cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Property     oCol: 0, cbCol:2, Property
        // 23(0x17): Property             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  PropFlags    oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Type         oCol: 4, cbCol:2, blob   
        // 24(0x18): MethodSemantics      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Semantic     oCol: 0, cbCol:2, USHORT 
        //   col  1:  Method       oCol: 2, cbCol:2, Method 
        //   col  2:* Association  oCol: 4, cbCol:2, HasSemantic
        // 25(0x19): MethodImpl           cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  MethodBody   oCol: 2, cbCol:2, MethodDefOrRef
        //   col  2:  MethodDeclaration oCol: 4, cbCol:2, MethodDefOrRef
        // 26(0x1a): ModuleRef            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        // 27(0x1b): TypeSpec             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // 28(0x1c): ImplMap              cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  MappingFlags oCol: 0, cbCol:2, USHORT 
        //   col  1:* MemberForwarded oCol: 2, cbCol:2, MemberForwarded
        //   col  2:  ImportName   oCol: 4, cbCol:2, string 
        //   col  3:  ImportScope  oCol: 6, cbCol:2, ModuleRef
        // 29(0x1d): FieldRVA             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // 30(0x1e): ENCLog               cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        //   col  1:  FuncCode     oCol: 4, cbCol:4, ULONG  
        // 31(0x1f): ENCMap               cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        // 32(0x20): Assembly             cRecs:    1(0x1), cbRec: 22(0x16), cbTable:    22(0x16)
        //   col  0:  HashAlgId    oCol: 0, cbCol:4, ULONG  
        //   col  1:  MajorVersion oCol: 4, cbCol:2, USHORT 
        //   col  2:  MinorVersion oCol: 6, cbCol:2, USHORT 
        //   col  3:  BuildNumber  oCol: 8, cbCol:2, USHORT 
        //   col  4:  RevisionNumber oCol: a, cbCol:2, USHORT 
        //   col  5:  Flags        oCol: c, cbCol:4, ULONG  
        //   col  6:  PublicKey    oCol:10, cbCol:2, blob   
        //   col  7:  Name         oCol:12, cbCol:2, string 
        //   col  8:  Locale       oCol:14, cbCol:2, string 
        // 33(0x21): AssemblyProcessor    cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        // 34(0x22): AssemblyOS           cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        // 35(0x23): AssemblyRef          cRecs:    1(0x1), cbRec: 20(0x14), cbTable:    20(0x14)
        //   col  0:  MajorVersion oCol: 0, cbCol:2, USHORT 
        //   col  1:  MinorVersion oCol: 2, cbCol:2, USHORT 
        //   col  2:  BuildNumber  oCol: 4, cbCol:2, USHORT 
        //   col  3:  RevisionNumber oCol: 6, cbCol:2, USHORT 
        //   col  4:  Flags        oCol: 8, cbCol:4, ULONG  
        //   col  5:  PublicKeyOrToken oCol: c, cbCol:2, blob   
        //   col  6:  Name         oCol: e, cbCol:2, string 
        //   col  7:  Locale       oCol:10, cbCol:2, string 
        //   col  8:  HashValue    oCol:12, cbCol:2, blob   
        // 36(0x24): AssemblyRefProcessor cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        //   col  1:  AssemblyRef  oCol: 4, cbCol:2, AssemblyRef
        // 37(0x25): AssemblyRefOS        cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        //   col  3:  AssemblyRef  oCol: c, cbCol:2, AssemblyRef
        // 38(0x26): File                 cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string 
        //   col  2:  HashValue    oCol: 6, cbCol:2, blob   
        // 39(0x27): ExportedType         cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  TypeDefId    oCol: 4, cbCol:4, ULONG  
        //   col  2:  TypeName     oCol: 8, cbCol:2, string 
        //   col  3:  TypeNamespace oCol: a, cbCol:2, string 
        //   col  4:  Implementation oCol: c, cbCol:2, Implementation
        // 40(0x28): ManifestResource     cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  Offset       oCol: 0, cbCol:4, ULONG  
        //   col  1:  Flags        oCol: 4, cbCol:4, ULONG  
        //   col  2:  Name         oCol: 8, cbCol:2, string 
        //   col  3:  Implementation oCol: a, cbCol:2, Implementation
        // 41(0x29): NestedClass          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* NestedClass  oCol: 0, cbCol:2, TypeDef
        //   col  1:  EnclosingClass oCol: 2, cbCol:2, TypeDef
        // 42(0x2a): GenericParam         cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Number       oCol: 0, cbCol:2, USHORT 
        //   col  1:  Flags        oCol: 2, cbCol:2, USHORT 
        //   col  2:* Owner        oCol: 4, cbCol:2, TypeOrMethodDef
        //   col  3:  Name         oCol: 6, cbCol:2, string 
        // 43(0x2b): MethodSpec           cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, MethodDefOrRef
        //   col  1:  Instantiation oCol: 2, cbCol:2, blob   
        // 44(0x2c): GenericParamConstraint cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Owner        oCol: 0, cbCol:2, GenericParam
        //   col  1:  Constraint   oCol: 2, cbCol:2, TypeDefOrRef
        // 45(0x2d): Dummy1               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // 46(0x2e): Dummy2               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // 47(0x2f): Dummy3               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // 48(0x30): Document             cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, blob   
        //   col  1:  HashAlgorithm oCol: 2, cbCol:2, GUID   
        //   col  2:  Hash         oCol: 4, cbCol:2, blob   
        //   col  3:  Language     oCol: 6, cbCol:2, GUID   
        // 49(0x31): MethodDebugInformation cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Document     oCol: 0, cbCol:2, Document
        //   col  1:  SequencePoints oCol: 2, cbCol:2, blob   
        // 50(0x32): LocalScope           cRecs:    0(0), cbRec: 16(0x10), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        //   col  1:  ImportScope  oCol: 2, cbCol:2, ImportScope
        //   col  2:  VariableList oCol: 4, cbCol:2, LocalVariable
        //   col  3:  ConstantList oCol: 6, cbCol:2, LocalConstant
        //   col  4:  StartOffset  oCol: 8, cbCol:4, ULONG  
        //   col  5:  Length       oCol: c, cbCol:4, ULONG  
        // 51(0x33): LocalVariable        cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Attributes   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Index        oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        // 52(0x34): LocalConstant        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        //   col  1:  Signature    oCol: 2, cbCol:2, blob   
        // 53(0x35): ImportScope          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, ImportScope
        //   col  1:  Imports      oCol: 2, cbCol:2, blob   
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("schema"));

    [Fact]
    public void Raw() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // Metadata section: 0x424a5342, version: 1.1, extra: 0, version len: 12, version: v4.0.30319
        //            flags: 0x00, streams: 5
        // Stream 0: name: #~, size 152
        // Stream 1: name: #Strings, size 60
        // Stream 2: name: #US, size 4
        // Stream 3: name: #GUID, size 16
        // Stream 4: name: #Blob, size 16
        // Metadata header: 2.0, heaps: 0x00, rid: 0x01, valid: 0x0000000900000047, sorted: 0x000016003301fa00
        // 
        // Strings: 59(0x3b), Blobs: 16(0x10), Guids: 16(0x10), User strings: 4(0x4)
        // =================================================
        //  0(0): Module               cRecs:    1(0x1), cbRec: 10(0xa), cbTable:    10(0xa)
        //   col  0:  Generation   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Mvid         oCol: 4, cbCol:2, GUID   
        //   col  3:  EncId        oCol: 6, cbCol:2, GUID   
        //   col  4:  EncBaseId    oCol: 8, cbCol:2, GUID   
        // -------------------------------------------------
        //    1 == 0:0000, 1:string#1f, 2:guid#1, 3:guid#0, 4:guid#0
        // =================================================
        //  1(0x1): TypeRef              cRecs:    1(0x1), cbRec:  6(0x6), cbTable:     6(0x6)
        //   col  0:  ResolutionScope oCol: 0, cbCol:2, ResolutionScope
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Namespace    oCol: 4, cbCol:2, string 
        // -------------------------------------------------
        //    1 == 0:ResolutionScope[23000001], 1:string#2f, 2:string#28
        // =================================================
        //  2(0x2): TypeDef              cRecs:    2(0x2), cbRec: 14(0xe), cbTable:    28(0x1c)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string 
        //   col  2:  Namespace    oCol: 6, cbCol:2, string 
        //   col  3:  Extends      oCol: 8, cbCol:2, TypeDefOrRef
        //   col  4:  FieldList    oCol: a, cbCol:2, Field  
        //   col  5:  MethodList   oCol: c, cbCol:2, Method 
        // -------------------------------------------------
        //    1 == 0:00000000, 1:string#1, 2:string#0, 3:TypeDefOrRef[02000000], 4:Field[4000001], 5:Method[6000001]
        //    2 == 0:00000001, 1:string#a, 2:string#e, 3:TypeDefOrRef[01000001], 4:Field[4000001], 5:Method[6000001]
        // =================================================
        //  3(0x3): FieldPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Field        oCol: 0, cbCol:2, Field  
        // =================================================
        //  4(0x4): Field                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        // =================================================
        //  5(0x5): MethodPtr            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        // =================================================
        //  6(0x6): Method               cRecs:    1(0x1), cbRec: 14(0xe), cbTable:    14(0xe)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:  ImplFlags    oCol: 4, cbCol:2, USHORT 
        //   col  2:  Flags        oCol: 6, cbCol:2, USHORT 
        //   col  3:  Name         oCol: 8, cbCol:2, string 
        //   col  4:  Signature    oCol: a, cbCol:2, blob   
        //   col  5:  ParamList    oCol: c, cbCol:2, Param  
        // -------------------------------------------------
        //    1 == 0:00002050, 1:0000, 2:0016, 3:string#c, 4:blob#a, 5:Param[8000001]
        // =================================================
        //  7(0x7): ParamPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Param        oCol: 0, cbCol:2, Param  
        // =================================================
        //  8(0x8): Param                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Sequence     oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        // =================================================
        //  9(0x9): InterfaceImpl        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  Interface    oCol: 2, cbCol:2, TypeDefOrRef
        // =================================================
        // 10(0xa): MemberRef            cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Class        oCol: 0, cbCol:2, MemberRefParent
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        // =================================================
        // 11(0xb): Constant             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Type         oCol: 0, cbCol:1, BYTE   
        //   col  1:* Parent       oCol: 2, cbCol:2, HasConstant
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // =================================================
        // 12(0xc): CustomAttribute      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasCustomAttribute
        //   col  1:  Type         oCol: 2, cbCol:2, CustomAttributeType
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // =================================================
        // 13(0xd): FieldMarshal         cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasFieldMarshal
        //   col  1:  NativeType   oCol: 2, cbCol:2, blob   
        // =================================================
        // 14(0xe): DeclSecurity         cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Action       oCol: 0, cbCol:2, short  
        //   col  1:* Parent       oCol: 2, cbCol:2, HasDeclSecurity
        //   col  2:  PermissionSet oCol: 4, cbCol:2, blob   
        // =================================================
        // 15(0xf): ClassLayout          cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  PackingSize  oCol: 0, cbCol:2, USHORT 
        //   col  1:  ClassSize    oCol: 2, cbCol:4, ULONG  
        //   col  2:* Parent       oCol: 6, cbCol:2, TypeDef
        // =================================================
        // 16(0x10): FieldLayout          cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  OffSet       oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // =================================================
        // 17(0x11): StandAloneSig        cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // =================================================
        // 18(0x12): EventMap             cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  EventList    oCol: 2, cbCol:2, Event  
        // =================================================
        // 19(0x13): EventPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Event        oCol: 0, cbCol:2, Event  
        // =================================================
        // 20(0x14): Event                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  EventFlags   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  EventType    oCol: 4, cbCol:2, TypeDefOrRef
        // =================================================
        // 21(0x15): PropertyMap          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  PropertyList oCol: 2, cbCol:2, Property
        // =================================================
        // 22(0x16): PropertyPtr          cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Property     oCol: 0, cbCol:2, Property
        // =================================================
        // 23(0x17): Property             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  PropFlags    oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Type         oCol: 4, cbCol:2, blob   
        // =================================================
        // 24(0x18): MethodSemantics      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Semantic     oCol: 0, cbCol:2, USHORT 
        //   col  1:  Method       oCol: 2, cbCol:2, Method 
        //   col  2:* Association  oCol: 4, cbCol:2, HasSemantic
        // =================================================
        // 25(0x19): MethodImpl           cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  MethodBody   oCol: 2, cbCol:2, MethodDefOrRef
        //   col  2:  MethodDeclaration oCol: 4, cbCol:2, MethodDefOrRef
        // =================================================
        // 26(0x1a): ModuleRef            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        // =================================================
        // 27(0x1b): TypeSpec             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // =================================================
        // 28(0x1c): ImplMap              cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  MappingFlags oCol: 0, cbCol:2, USHORT 
        //   col  1:* MemberForwarded oCol: 2, cbCol:2, MemberForwarded
        //   col  2:  ImportName   oCol: 4, cbCol:2, string 
        //   col  3:  ImportScope  oCol: 6, cbCol:2, ModuleRef
        // =================================================
        // 29(0x1d): FieldRVA             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // =================================================
        // 30(0x1e): ENCLog               cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        //   col  1:  FuncCode     oCol: 4, cbCol:4, ULONG  
        // =================================================
        // 31(0x1f): ENCMap               cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        // =================================================
        // 32(0x20): Assembly             cRecs:    1(0x1), cbRec: 22(0x16), cbTable:    22(0x16)
        //   col  0:  HashAlgId    oCol: 0, cbCol:4, ULONG  
        //   col  1:  MajorVersion oCol: 4, cbCol:2, USHORT 
        //   col  2:  MinorVersion oCol: 6, cbCol:2, USHORT 
        //   col  3:  BuildNumber  oCol: 8, cbCol:2, USHORT 
        //   col  4:  RevisionNumber oCol: a, cbCol:2, USHORT 
        //   col  5:  Flags        oCol: c, cbCol:4, ULONG  
        //   col  6:  PublicKey    oCol:10, cbCol:2, blob   
        //   col  7:  Name         oCol:12, cbCol:2, string 
        //   col  8:  Locale       oCol:14, cbCol:2, string 
        // -------------------------------------------------
        //    1 == 0:00008004, 1:0000, 2:0000, 3:0000, 4:0000, 5:00000000, 6:blob#0, 7:string#36, 8:string#0
        // =================================================
        // 33(0x21): AssemblyProcessor    cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        // =================================================
        // 34(0x22): AssemblyOS           cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        // =================================================
        // 35(0x23): AssemblyRef          cRecs:    1(0x1), cbRec: 20(0x14), cbTable:    20(0x14)
        //   col  0:  MajorVersion oCol: 0, cbCol:2, USHORT 
        //   col  1:  MinorVersion oCol: 2, cbCol:2, USHORT 
        //   col  2:  BuildNumber  oCol: 4, cbCol:2, USHORT 
        //   col  3:  RevisionNumber oCol: 6, cbCol:2, USHORT 
        //   col  4:  Flags        oCol: 8, cbCol:4, ULONG  
        //   col  5:  PublicKeyOrToken oCol: c, cbCol:2, blob   
        //   col  6:  Name         oCol: e, cbCol:2, string 
        //   col  7:  Locale       oCol:10, cbCol:2, string 
        //   col  8:  HashValue    oCol:12, cbCol:2, blob   
        // -------------------------------------------------
        //    1 == 0:000a, 1:0000, 2:0000, 3:0000, 4:00000000, 5:blob#1, 6:string#10, 7:string#0, 8:blob#0
        // =================================================
        // 36(0x24): AssemblyRefProcessor cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        //   col  1:  AssemblyRef  oCol: 4, cbCol:2, AssemblyRef
        // =================================================
        // 37(0x25): AssemblyRefOS        cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        //   col  3:  AssemblyRef  oCol: c, cbCol:2, AssemblyRef
        // =================================================
        // 38(0x26): File                 cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string 
        //   col  2:  HashValue    oCol: 6, cbCol:2, blob   
        // =================================================
        // 39(0x27): ExportedType         cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  TypeDefId    oCol: 4, cbCol:4, ULONG  
        //   col  2:  TypeName     oCol: 8, cbCol:2, string 
        //   col  3:  TypeNamespace oCol: a, cbCol:2, string 
        //   col  4:  Implementation oCol: c, cbCol:2, Implementation
        // =================================================
        // 40(0x28): ManifestResource     cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  Offset       oCol: 0, cbCol:4, ULONG  
        //   col  1:  Flags        oCol: 4, cbCol:4, ULONG  
        //   col  2:  Name         oCol: 8, cbCol:2, string 
        //   col  3:  Implementation oCol: a, cbCol:2, Implementation
        // =================================================
        // 41(0x29): NestedClass          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* NestedClass  oCol: 0, cbCol:2, TypeDef
        //   col  1:  EnclosingClass oCol: 2, cbCol:2, TypeDef
        // =================================================
        // 42(0x2a): GenericParam         cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Number       oCol: 0, cbCol:2, USHORT 
        //   col  1:  Flags        oCol: 2, cbCol:2, USHORT 
        //   col  2:* Owner        oCol: 4, cbCol:2, TypeOrMethodDef
        //   col  3:  Name         oCol: 6, cbCol:2, string 
        // =================================================
        // 43(0x2b): MethodSpec           cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, MethodDefOrRef
        //   col  1:  Instantiation oCol: 2, cbCol:2, blob   
        // =================================================
        // 44(0x2c): GenericParamConstraint cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Owner        oCol: 0, cbCol:2, GenericParam
        //   col  1:  Constraint   oCol: 2, cbCol:2, TypeDefOrRef
        // =================================================
        // 45(0x2d): Dummy1               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 46(0x2e): Dummy2               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 47(0x2f): Dummy3               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 48(0x30): Document             cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, blob   
        //   col  1:  HashAlgorithm oCol: 2, cbCol:2, GUID   
        //   col  2:  Hash         oCol: 4, cbCol:2, blob   
        //   col  3:  Language     oCol: 6, cbCol:2, GUID   
        // =================================================
        // 49(0x31): MethodDebugInformation cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Document     oCol: 0, cbCol:2, Document
        //   col  1:  SequencePoints oCol: 2, cbCol:2, blob   
        // =================================================
        // 50(0x32): LocalScope           cRecs:    0(0), cbRec: 16(0x10), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        //   col  1:  ImportScope  oCol: 2, cbCol:2, ImportScope
        //   col  2:  VariableList oCol: 4, cbCol:2, LocalVariable
        //   col  3:  ConstantList oCol: 6, cbCol:2, LocalConstant
        //   col  4:  StartOffset  oCol: 8, cbCol:4, ULONG  
        //   col  5:  Length       oCol: c, cbCol:4, ULONG  
        // =================================================
        // 51(0x33): LocalVariable        cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Attributes   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Index        oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        // =================================================
        // 52(0x34): LocalConstant        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        //   col  1:  Signature    oCol: 2, cbCol:2, blob   
        // =================================================
        // 53(0x35): ImportScope          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, ImportScope
        //   col  1:  Imports      oCol: 2, cbCol:2, blob   
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("raw"));

    [Fact]
    public void RawWithStatistics() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // Metadata section: 0x424a5342, version: 1.1, extra: 0, version len: 12, version: v4.0.30319
        //            flags: 0x00, streams: 5
        // Stream 0: name: #~, size 152
        // Stream 1: name: #Strings, size 60
        // Stream 2: name: #US, size 4
        // Stream 3: name: #GUID, size 16
        // Stream 4: name: #Blob, size 16
        // Metadata header: 2.0, heaps: 0x00, rid: 0x01, valid: 0x0000000900000047, sorted: 0x000016003301fa00
        // 
        // Strings: 59(0x3b), Blobs: 16(0x10), Guids: 16(0x10), User strings: 4(0x4)
        // =================================================
        //  0(0): Module               cRecs:    1(0x1), cbRec: 10(0xa), cbTable:    10(0xa)
        //   col  0:  Generation   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string (9)
        //   col  2:  Mvid         oCol: 4, cbCol:2, GUID   (16)
        //   col  3:  EncId        oCol: 6, cbCol:2, GUID   
        //   col  4:  EncBaseId    oCol: 8, cbCol:2, GUID   
        // -------------------------------------------------
        //    1 == 0:0000, 1:string#1f(9), 2:guid#1(16), 3:guid#0, 4:guid#0
        // =================================================
        //  1(0x1): TypeRef              cRecs:    1(0x1), cbRec:  6(0x6), cbTable:     6(0x6)
        //   col  0:  ResolutionScope oCol: 0, cbCol:2, ResolutionScope
        //   col  1:  Name         oCol: 2, cbCol:2, string (7)
        //   col  2:  Namespace    oCol: 4, cbCol:2, string (7)
        // -------------------------------------------------
        //    1 == 0:ResolutionScope[23000001], 1:string#2f(7), 2:string#28(7)
        // =================================================
        //  2(0x2): TypeDef              cRecs:    2(0x2), cbRec: 14(0xe), cbTable:    28(0x1c)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string (11)
        //   col  2:  Namespace    oCol: 6, cbCol:2, string (2)
        //   col  3:  Extends      oCol: 8, cbCol:2, TypeDefOrRef
        //   col  4:  FieldList    oCol: a, cbCol:2, Field  
        //   col  5:  MethodList   oCol: c, cbCol:2, Method 
        // -------------------------------------------------
        //    1 == 0:00000000, 1:string#1(9), 2:string#0, 3:TypeDefOrRef[02000000], 4:Field[4000001], 5:Method[6000001]
        //    2 == 0:00000001, 1:string#a(2), 2:string#e(2), 3:TypeDefOrRef[01000001], 4:Field[4000001], 5:Method[6000001]
        // =================================================
        //  3(0x3): FieldPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Field        oCol: 0, cbCol:2, Field  
        // =================================================
        //  4(0x4): Field                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        // =================================================
        //  5(0x5): MethodPtr            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        // =================================================
        //  6(0x6): Method               cRecs:    1(0x1), cbRec: 14(0xe), cbTable:    14(0xe)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:  ImplFlags    oCol: 4, cbCol:2, USHORT 
        //   col  2:  Flags        oCol: 6, cbCol:2, USHORT 
        //   col  3:  Name         oCol: 8, cbCol:2, string (2)
        //   col  4:  Signature    oCol: a, cbCol:2, blob   (4)
        //   col  5:  ParamList    oCol: c, cbCol:2, Param  
        // -------------------------------------------------
        //    1 == 0:00002050, 1:0000, 2:0016, 3:string#c(2), 4:blob#a(4), 5:Param[8000001]
        // =================================================
        //  7(0x7): ParamPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Param        oCol: 0, cbCol:2, Param  
        // =================================================
        //  8(0x8): Param                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:2, USHORT 
        //   col  1:  Sequence     oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        // =================================================
        //  9(0x9): InterfaceImpl        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  Interface    oCol: 2, cbCol:2, TypeDefOrRef
        // =================================================
        // 10(0xa): MemberRef            cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Class        oCol: 0, cbCol:2, MemberRefParent
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Signature    oCol: 4, cbCol:2, blob   
        // =================================================
        // 11(0xb): Constant             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Type         oCol: 0, cbCol:1, BYTE   
        //   col  1:* Parent       oCol: 2, cbCol:2, HasConstant
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // =================================================
        // 12(0xc): CustomAttribute      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasCustomAttribute
        //   col  1:  Type         oCol: 2, cbCol:2, CustomAttributeType
        //   col  2:  Value        oCol: 4, cbCol:2, blob   
        // =================================================
        // 13(0xd): FieldMarshal         cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Parent       oCol: 0, cbCol:2, HasFieldMarshal
        //   col  1:  NativeType   oCol: 2, cbCol:2, blob   
        // =================================================
        // 14(0xe): DeclSecurity         cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Action       oCol: 0, cbCol:2, short  
        //   col  1:* Parent       oCol: 2, cbCol:2, HasDeclSecurity
        //   col  2:  PermissionSet oCol: 4, cbCol:2, blob   
        // =================================================
        // 15(0xf): ClassLayout          cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  PackingSize  oCol: 0, cbCol:2, USHORT 
        //   col  1:  ClassSize    oCol: 2, cbCol:4, ULONG  
        //   col  2:* Parent       oCol: 6, cbCol:2, TypeDef
        // =================================================
        // 16(0x10): FieldLayout          cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  OffSet       oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // =================================================
        // 17(0x11): StandAloneSig        cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // =================================================
        // 18(0x12): EventMap             cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  EventList    oCol: 2, cbCol:2, Event  
        // =================================================
        // 19(0x13): EventPtr             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Event        oCol: 0, cbCol:2, Event  
        // =================================================
        // 20(0x14): Event                cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  EventFlags   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  EventType    oCol: 4, cbCol:2, TypeDefOrRef
        // =================================================
        // 21(0x15): PropertyMap          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, TypeDef
        //   col  1:  PropertyList oCol: 2, cbCol:2, Property
        // =================================================
        // 22(0x16): PropertyPtr          cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Property     oCol: 0, cbCol:2, Property
        // =================================================
        // 23(0x17): Property             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  PropFlags    oCol: 0, cbCol:2, USHORT 
        //   col  1:  Name         oCol: 2, cbCol:2, string 
        //   col  2:  Type         oCol: 4, cbCol:2, blob   
        // =================================================
        // 24(0x18): MethodSemantics      cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Semantic     oCol: 0, cbCol:2, USHORT 
        //   col  1:  Method       oCol: 2, cbCol:2, Method 
        //   col  2:* Association  oCol: 4, cbCol:2, HasSemantic
        // =================================================
        // 25(0x19): MethodImpl           cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:* Class        oCol: 0, cbCol:2, TypeDef
        //   col  1:  MethodBody   oCol: 2, cbCol:2, MethodDefOrRef
        //   col  2:  MethodDeclaration oCol: 4, cbCol:2, MethodDefOrRef
        // =================================================
        // 26(0x1a): ModuleRef            cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        // =================================================
        // 27(0x1b): TypeSpec             cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:  Signature    oCol: 0, cbCol:2, blob   
        // =================================================
        // 28(0x1c): ImplMap              cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  MappingFlags oCol: 0, cbCol:2, USHORT 
        //   col  1:* MemberForwarded oCol: 2, cbCol:2, MemberForwarded
        //   col  2:  ImportName   oCol: 4, cbCol:2, string 
        //   col  3:  ImportScope  oCol: 6, cbCol:2, ModuleRef
        // =================================================
        // 29(0x1d): FieldRVA             cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  RVA          oCol: 0, cbCol:4, ULONG  
        //   col  1:* Field        oCol: 4, cbCol:2, Field  
        // =================================================
        // 30(0x1e): ENCLog               cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        //   col  1:  FuncCode     oCol: 4, cbCol:4, ULONG  
        // =================================================
        // 31(0x1f): ENCMap               cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Token        oCol: 0, cbCol:4, ULONG  
        // =================================================
        // 32(0x20): Assembly             cRecs:    1(0x1), cbRec: 22(0x16), cbTable:    22(0x16)
        //   col  0:  HashAlgId    oCol: 0, cbCol:4, ULONG  
        //   col  1:  MajorVersion oCol: 4, cbCol:2, USHORT 
        //   col  2:  MinorVersion oCol: 6, cbCol:2, USHORT 
        //   col  3:  BuildNumber  oCol: 8, cbCol:2, USHORT 
        //   col  4:  RevisionNumber oCol: a, cbCol:2, USHORT 
        //   col  5:  Flags        oCol: c, cbCol:4, ULONG  
        //   col  6:  PublicKey    oCol:10, cbCol:2, blob   
        //   col  7:  Name         oCol:12, cbCol:2, string (5)
        //   col  8:  Locale       oCol:14, cbCol:2, string 
        // -------------------------------------------------
        //    1 == 0:00008004, 1:0000, 2:0000, 3:0000, 4:0000, 5:00000000, 6:blob#0, 7:string#36(5), 8:string#0
        // =================================================
        // 33(0x21): AssemblyProcessor    cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        // =================================================
        // 34(0x22): AssemblyOS           cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        // =================================================
        // 35(0x23): AssemblyRef          cRecs:    1(0x1), cbRec: 20(0x14), cbTable:    20(0x14)
        //   col  0:  MajorVersion oCol: 0, cbCol:2, USHORT 
        //   col  1:  MinorVersion oCol: 2, cbCol:2, USHORT 
        //   col  2:  BuildNumber  oCol: 4, cbCol:2, USHORT 
        //   col  3:  RevisionNumber oCol: 6, cbCol:2, USHORT 
        //   col  4:  Flags        oCol: 8, cbCol:4, ULONG  
        //   col  5:  PublicKeyOrToken oCol: c, cbCol:2, blob   (9)
        //   col  6:  Name         oCol: e, cbCol:2, string (15)
        //   col  7:  Locale       oCol:10, cbCol:2, string 
        //   col  8:  HashValue    oCol:12, cbCol:2, blob   
        // -------------------------------------------------
        //    1 == 0:000a, 1:0000, 2:0000, 3:0000, 4:00000000, 5:blob#1(9), 6:string#10(15), 7:string#0, 8:blob#0
        // =================================================
        // 36(0x24): AssemblyRefProcessor cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Processor    oCol: 0, cbCol:4, ULONG  
        //   col  1:  AssemblyRef  oCol: 4, cbCol:2, AssemblyRef
        // =================================================
        // 37(0x25): AssemblyRefOS        cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  OSPlatformId oCol: 0, cbCol:4, ULONG  
        //   col  1:  OSMajorVersion oCol: 4, cbCol:4, ULONG  
        //   col  2:  OSMinorVersion oCol: 8, cbCol:4, ULONG  
        //   col  3:  AssemblyRef  oCol: c, cbCol:2, AssemblyRef
        // =================================================
        // 38(0x26): File                 cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  Name         oCol: 4, cbCol:2, string 
        //   col  2:  HashValue    oCol: 6, cbCol:2, blob   
        // =================================================
        // 39(0x27): ExportedType         cRecs:    0(0), cbRec: 14(0xe), cbTable:     0(0)
        //   col  0:  Flags        oCol: 0, cbCol:4, ULONG  
        //   col  1:  TypeDefId    oCol: 4, cbCol:4, ULONG  
        //   col  2:  TypeName     oCol: 8, cbCol:2, string 
        //   col  3:  TypeNamespace oCol: a, cbCol:2, string 
        //   col  4:  Implementation oCol: c, cbCol:2, Implementation
        // =================================================
        // 40(0x28): ManifestResource     cRecs:    0(0), cbRec: 12(0xc), cbTable:     0(0)
        //   col  0:  Offset       oCol: 0, cbCol:4, ULONG  
        //   col  1:  Flags        oCol: 4, cbCol:4, ULONG  
        //   col  2:  Name         oCol: 8, cbCol:2, string 
        //   col  3:  Implementation oCol: a, cbCol:2, Implementation
        // =================================================
        // 41(0x29): NestedClass          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* NestedClass  oCol: 0, cbCol:2, TypeDef
        //   col  1:  EnclosingClass oCol: 2, cbCol:2, TypeDef
        // =================================================
        // 42(0x2a): GenericParam         cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Number       oCol: 0, cbCol:2, USHORT 
        //   col  1:  Flags        oCol: 2, cbCol:2, USHORT 
        //   col  2:* Owner        oCol: 4, cbCol:2, TypeOrMethodDef
        //   col  3:  Name         oCol: 6, cbCol:2, string 
        // =================================================
        // 43(0x2b): MethodSpec           cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, MethodDefOrRef
        //   col  1:  Instantiation oCol: 2, cbCol:2, blob   
        // =================================================
        // 44(0x2c): GenericParamConstraint cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:* Owner        oCol: 0, cbCol:2, GenericParam
        //   col  1:  Constraint   oCol: 2, cbCol:2, TypeDefOrRef
        // =================================================
        // 45(0x2d): Dummy1               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 46(0x2e): Dummy2               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 47(0x2f): Dummy3               cRecs:    0(0), cbRec:  2(0x2), cbTable:     0(0)
        //   col  0:               oCol: 0, cbCol:2, Module 
        // =================================================
        // 48(0x30): Document             cRecs:    0(0), cbRec:  8(0x8), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, blob   
        //   col  1:  HashAlgorithm oCol: 2, cbCol:2, GUID   
        //   col  2:  Hash         oCol: 4, cbCol:2, blob   
        //   col  3:  Language     oCol: 6, cbCol:2, GUID   
        // =================================================
        // 49(0x31): MethodDebugInformation cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Document     oCol: 0, cbCol:2, Document
        //   col  1:  SequencePoints oCol: 2, cbCol:2, blob   
        // =================================================
        // 50(0x32): LocalScope           cRecs:    0(0), cbRec: 16(0x10), cbTable:     0(0)
        //   col  0:  Method       oCol: 0, cbCol:2, Method 
        //   col  1:  ImportScope  oCol: 2, cbCol:2, ImportScope
        //   col  2:  VariableList oCol: 4, cbCol:2, LocalVariable
        //   col  3:  ConstantList oCol: 6, cbCol:2, LocalConstant
        //   col  4:  StartOffset  oCol: 8, cbCol:4, ULONG  
        //   col  5:  Length       oCol: c, cbCol:4, ULONG  
        // =================================================
        // 51(0x33): LocalVariable        cRecs:    0(0), cbRec:  6(0x6), cbTable:     0(0)
        //   col  0:  Attributes   oCol: 0, cbCol:2, USHORT 
        //   col  1:  Index        oCol: 2, cbCol:2, USHORT 
        //   col  2:  Name         oCol: 4, cbCol:2, string 
        // =================================================
        // 52(0x34): LocalConstant        cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Name         oCol: 0, cbCol:2, string 
        //   col  1:  Signature    oCol: 2, cbCol:2, blob   
        // =================================================
        // 53(0x35): ImportScope          cRecs:    0(0), cbRec:  4(0x4), cbTable:     0(0)
        //   col  0:  Parent       oCol: 0, cbCol:2, ImportScope
        //   col  1:  Imports      oCol: 2, cbCol:2, blob   
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("raw", "stats"));

    [Fact]
    public void Heaps() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // 
        // Blob Heap:  16(0x10) bytes
        //     0,0 :                                                  >                <
        //     1,8 : b0 3f 5f 7f 11 d5 0a 3a                          > ?_    :        <
        //     a,3 : 00 00 01                                         >                <
        //     e,0 :                                                  >                <
        //     f,0 :                                                  >                <
        // 
        // String Heap:  59(0x3b) bytes
        // 00000001: <Module>
        // 0000000a: C
        // 0000000c: M
        // 0000000e: N
        // 00000010: System.Runtime
        // 0000001f: test.dll
        // 00000028: System
        // 0000002f: Object
        // 00000036: test
        // 
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("heaps"));

    [Fact]
    public void ValidateAndUnknownSpecifiersShowTheDeclarations() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ================================= M E T A I N F O ================================================

        // ===========================================================
        // ScopeName : test.dll
        // MVID      : {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        // ===========================================================
        // Global functions
        // -------------------------------------------------------
        // 
        // Global fields
        // -------------------------------------------------------
        // 
        // Global MemberRefs
        // -------------------------------------------------------
        // 
        // TypeDef #1 (02000002)
        // -------------------------------------------------------
        // 	TypDefName: N.C  (02000002)
        // 	Flags     : [Public] [AutoLayout] [Class] [AnsiClass]  (00000001)
        // 	Extends   : 01000001 [TypeRef] System.Object
        // 	Method #1 (06000001) 
        // 	-------------------------------------------------------
        // 		MethodName: M (06000001)
        // 		Flags     : [Public] [Static] [ReuseSlot]  (00000016)
        // 		RVA       : 0x00002050
        // 		ImplFlags : [IL] [Managed]  (00000000)
        // 		CallCnvntn: [DEFAULT]
        // 		ReturnType: Void
        // 		No arguments.
        // 
        // 
        // TypeRef #1 (01000001)
        // -------------------------------------------------------
        // Token:             0x01000001
        // ResolutionScope:   0x23000001
        // TypeRefName:       System.Object
        // 
        // Assembly
        // -------------------------------------------------------
        // 	Token: 0x20000001
        // 	Name : test
        // 	Public Key    :
        // 	Hash Algorithm : 0x00008004
        // 	Version: 0.0.0.0
        // 	Major Version: 0x00000000
        // 	Minor Version: 0x00000000
        // 	Build Number: 0x00000000
        // 	Revision Number: 0x00000000
        // 	Locale: <null>
        // 	Flags : [none] (00000000)
        // 
        // AssemblyRef #1 (23000001)
        // -------------------------------------------------------
        // 	Token: 0x23000001
        // 	Public Key or Token: b0 3f 5f 7f 11 d5 0a 3a 
        // 	Name: System.Runtime
        // 	Version: 10.0.0.0
        // 	Major Version: 0x0000000a
        // 	Minor Version: 0x00000000
        // 	Build Number: 0x00000000
        // 	Revision Number: 0x00000000
        // 	Locale: <null>
        // 	HashValue Blob:
        // 	Flags: [none] (00000000)
        // 
        // 
        // 
        // 
        // Coff symbol name overhead:  0
        // ===========================================================
        // ===========================================================
        // ================================= END OF METAINFO ================================================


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
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, MinimalImage(), MetaInfo("validate", "xy", "unknown"));
}
