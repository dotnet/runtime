// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class CustomAttributeTests
{
    private static Options Verbal => new() { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance };

    /// <summary>An attribute value: the prolog, the fixed arguments that <paramref name="write"/> writes and the named arguments.</summary>
    private static BlobBuilder Value(Action<BlobBuilder> write, ushort namedCount = 0, Action<BlobBuilder>? writeNamed = null)
    {
        var blob = new BlobBuilder();
        blob.WriteUInt16(1);
        write(blob);
        blob.WriteUInt16(namedCount);
        writeNamed?.Invoke(blob);
        return blob;
    }

    /// <summary>
    /// Applies an attribute N.A defined in System.Runtime to the class N.C. <paramref name="prepare"/> can add types
    /// that the constructor parameters refer to.
    /// </summary>
    private static byte[] Attributed(int parameterCount, Action<ParametersEncoder, TestImage> parameters, BlobBuilder value,
        Action<TestImage>? prepare = null)
    {
        var image = new TestImage();
        prepare?.Invoke(image);
        MemberReferenceHandle ctor = image.AddMemberReference(image.CoreType("N", "A"), ".ctor",
            TestImage.Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(parameterCount, r => r.Void(), p => parameters(p, image))));
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddCustomAttribute(type, ctor, image.Blob(value));
        return image.Build();
    }

    /// <summary>Defines the enum N.E with the given underlying type.</summary>
    private static TypeDefinitionHandle AddEnum(TestImage image, Action<SignatureTypeEncoder> underlying)
    {
        TypeDefinitionHandle e = image.AddType("N", "E", TypeAttributes.Public | TypeAttributes.Sealed, image.CoreType("System", "Enum"));
        image.AddField("value__", FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName, underlying);
        return e;
    }

    [Fact]
    public void BytesByDefault() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32) = ( 01 00 2A 00 00 00 00 00 )                         // ..*.....
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Int32(), Value(b => b.WriteInt32(42))));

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


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Int32(), Value(b => b.WriteInt32(42))), new Options { NoCustomAttributes = true });

    [Fact]
    public void NoArguments() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor() = {}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(0, (_, _) => { }, Value(_ => { })), Verbal);

    [Fact]
    public void Boolean() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(bool,
                                                           bool) = {bool(true)
                                                                    bool(false)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(2, (p, _) =>
    {
        p.AddParameter().Type().Boolean();
        p.AddParameter().Type().Boolean();
    }, Value(b =>
    {
        b.WriteBoolean(true);
        b.WriteBoolean(false);
    })), Verbal);

    [Fact]
    public void Char() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(char) = {char(0x20AC)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Char(), Value(b => b.WriteUInt16(0x20AC))), Verbal);

    [Fact]
    public void SignedIntegers() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int8,
                                                           int16,
                                                           int32,
                                                           int64) = {int8(-128)
                                                                     int16(-32768)
                                                                     int32(305419896)
                                                                     int64(-9223372036854775808)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(4, (p, _) =>
    {
        p.AddParameter().Type().SByte();
        p.AddParameter().Type().Int16();
        p.AddParameter().Type().Int32();
        p.AddParameter().Type().Int64();
    }, Value(b =>
    {
        b.WriteSByte(-128);
        b.WriteInt16(short.MinValue);
        b.WriteInt32(0x12345678);
        b.WriteInt64(long.MinValue);
    })), Verbal);

    [Fact]
    public void UnsignedIntegers() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(uint8,
                                                           uint16,
                                                           uint32,
                                                           uint64) = {uint8(255)
                                                                      uint16(65535)
                                                                      uint32(-1)
                                                                      uint64(-1)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(4, (p, _) =>
    {
        p.AddParameter().Type().Byte();
        p.AddParameter().Type().UInt16();
        p.AddParameter().Type().UInt32();
        p.AddParameter().Type().UInt64();
    }, Value(b =>
    {
        b.WriteByte(255);
        b.WriteUInt16(ushort.MaxValue);
        b.WriteUInt32(uint.MaxValue);
        b.WriteUInt64(ulong.MaxValue);
    })), Verbal);

    [Fact]
    public void FloatingPoint() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(float32,
                                                           float64,
                                                           float32,
                                                           float64) = {float32(1.25)
                                                                       float64(-2.5)
                                                                       float32(0x7F800000)
                                                                       float64(0xFFF8000000000000)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(4, (p, _) =>
    {
        p.AddParameter().Type().Single();
        p.AddParameter().Type().Double();
        p.AddParameter().Type().Single();
        p.AddParameter().Type().Double();
    }, Value(b =>
    {
        b.WriteSingle(1.25f);
        b.WriteDouble(-2.5);
        b.WriteSingle(float.PositiveInfinity);
        b.WriteDouble(double.NaN);
    })), Verbal);

    [Fact]
    public void Strings() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(string,
                                                           string,
                                                           string) = {string(nullref)
                                                                      string('')
                                                                      string('A<\'\"\\>é')}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(3, (p, _) =>
    {
        p.AddParameter().Type().String();
        p.AddParameter().Type().String();
        p.AddParameter().Type().String();
    }, Value(b =>
    {
        b.WriteSerializedString(null);
        b.WriteSerializedString("");
        b.WriteSerializedString("A<'\"\\>\u00e9");
    })), Verbal);

    [Fact]
    public void BoxedValues() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(object,
                                                           object,
                                                           object) = {object(int32(42))
                                                                      object(string(nullref))
                                                                      object(float64[1](0.5))}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(3, (p, _) =>
    {
        p.AddParameter().Type().Object();
        p.AddParameter().Type().Object();
        p.AddParameter().Type().Object();
    }, Value(b =>
    {
        b.WriteByte((byte)SerializationTypeCode.Int32);
        b.WriteInt32(42);
        b.WriteByte((byte)SerializationTypeCode.String);
        b.WriteSerializedString(null);
        b.WriteByte((byte)SerializationTypeCode.SZArray);
        b.WriteByte((byte)SerializationTypeCode.Double);
        b.WriteInt32(1);
        b.WriteDouble(0.5);
    })), Verbal);

    [Fact]
    public void Arrays() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32[],
                                                           int32[],
                                                           string[],
                                                           object[]) = {int32[2](1 -1)
                                                                        int32[-1]()
                                                                        string[2]('a' nullref)
                                                                        object[1](bool(true))}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(4, (p, _) =>
    {
        p.AddParameter().Type().SZArray().Int32();
        p.AddParameter().Type().SZArray().Int32();
        p.AddParameter().Type().SZArray().String();
        p.AddParameter().Type().SZArray().Object();
    }, Value(b =>
    {
        b.WriteInt32(2);
        b.WriteInt32(1);
        b.WriteInt32(-1);
        b.WriteInt32(-1);
        b.WriteInt32(2);
        b.WriteSerializedString("a");
        b.WriteSerializedString(null);
        b.WriteInt32(1);
        b.WriteByte((byte)SerializationTypeCode.Boolean);
        b.WriteBoolean(true);
    })), Verbal);

    [Fact]
    public void EmptyArray() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(uint8[]) = {uint8[0]()}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().SZArray().Byte(), Value(b => b.WriteInt32(0))), Verbal);

    [Fact]
    public void TypeArguments() => Disassembly.Verify("""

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
          .class auto ansi nested public Inner
                 extends [System.Runtime]System.Object
          {
          } // end of class Inner

        } // end of class N.Outer

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor(class [System.Runtime]System.Type,
                                                           class [System.Runtime]System.Type,
                                                           class [System.Runtime]System.Type,
                                                           class [System.Runtime]System.Type,
                                                           class [System.Runtime]System.Type)
                   = {type(nullref)
                      type(N.Outer/Inner)
                      type([System.Runtime]System.Object)
                      type(class 'Unknown.Type, Missing')
                      type(N.Outer)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(5, (p, image) =>
    {
        for (int i = 0; i < 5; i++)
        {
            p.AddParameter().Type().Type(image.CoreType("System", "Type"), isValueType: false);
        }
    }, Value(b =>
    {
        b.WriteSerializedString(null);
        b.WriteSerializedString("N.Outer+Inner");
        b.WriteSerializedString("System.Object, System.Runtime, Version=10.0.0.0");
        b.WriteSerializedString("Unknown.Type, Missing");
        b.WriteSerializedString("N.Outer");
    }), image =>
    {
        TypeDefinitionHandle outer = image.AddType("N", "Outer", TypeAttributes.Public, image.ObjectType);
        image.Metadata.AddNestedType(image.AddType("", "Inner", TypeAttributes.NestedPublic, image.ObjectType), outer);
    }), Verbal);

    [Fact]
    public void Int32Enum() => Disassembly.Verify("""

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
        } // end of class N.E

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor(valuetype N.E) = {int32(3)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(1, (p, image) =>
        p.AddParameter().Type().Type(MetadataTokens.TypeDefinitionHandle(2), isValueType: true),
        Value(b => b.WriteInt32(3)), image => AddEnum(image, t => t.Int32())), Verbal);

    [Fact]
    public void ByteEnum() => Disassembly.Verify("""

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
          .field public specialname rtspecialname uint8 value__
        } // end of class N.E

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor(valuetype N.E) = {uint8(255)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(1, (p, image) =>
        p.AddParameter().Type().Type(MetadataTokens.TypeDefinitionHandle(2), isValueType: true),
        Value(b => b.WriteByte(255)), image => AddEnum(image, t => t.Byte())), Verbal);

    [Fact]
    public void Int64Enum() => Disassembly.Verify("""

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
          .field public specialname rtspecialname int64 value__
        } // end of class N.E

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor(valuetype N.E) = {int64(-3)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(1, (p, image) =>
        p.AddParameter().Type().Type(MetadataTokens.TypeDefinitionHandle(2), isValueType: true),
        Value(b => b.WriteInt64(-3)), image => AddEnum(image, t => t.Int64())), Verbal);

    [Fact]
    public void ExternalEnumFallsBackToBytes() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(valuetype [System.Runtime]System.DayOfWeek)
                   = {int32(1)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(1, (p, image) =>
        p.AddParameter().Type().Type(image.CoreType("System", "DayOfWeek"), isValueType: true),
        Value(b => b.WriteInt32(1))), Verbal);

    [Fact]
    public void NamedFieldAndProperty() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor() = {field string 'Label' = string('text')
                                                                property bool 'Enabled' = bool(true)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(0, (_, _) => { }, Value(_ => { }, 2, b =>
    {
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Field);
        b.WriteByte((byte)SerializationTypeCode.String);
        b.WriteSerializedString("Label");
        b.WriteSerializedString("text");
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Property);
        b.WriteByte((byte)SerializationTypeCode.Boolean);
        b.WriteSerializedString("Enabled");
        b.WriteBoolean(true);
    })), Verbal);

    [Fact]
    public void NamedArgumentsOfOtherTypes() => Disassembly.Verify("""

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
        } // end of class N.E

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .custom instance void [System.Runtime]N.A::.ctor() = {property enum N.E[] 'Choices' = int32[2](1 2)
                                                                field object 'Boxed' = object(string(nullref))
                                                                property type 'Target' = type(N.E)
                                                                field enum class 'System.DayOfWeek, System.Runtime' 'Day' = int32(1)}
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, Attributed(0, (_, _) => { }, Value(_ => { }, 4, b =>
    {
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Property);
        b.WriteByte((byte)SerializationTypeCode.SZArray);
        b.WriteByte((byte)SerializationTypeCode.Enum);
        b.WriteSerializedString("N.E");
        b.WriteSerializedString("Choices");
        b.WriteInt32(2);
        b.WriteInt32(1);
        b.WriteInt32(2);
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Field);
        b.WriteByte((byte)SerializationTypeCode.TaggedObject);
        b.WriteSerializedString("Boxed");
        b.WriteByte((byte)SerializationTypeCode.String);
        b.WriteSerializedString(null);
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Property);
        b.WriteByte((byte)SerializationTypeCode.Type);
        b.WriteSerializedString("Target");
        b.WriteSerializedString("N.E");
        b.WriteByte((byte)CustomAttributeNamedArgumentKind.Field);
        b.WriteByte((byte)SerializationTypeCode.Enum);
        b.WriteSerializedString("System.DayOfWeek, System.Runtime");
        b.WriteSerializedString("Day");
        b.WriteInt32(1);
    }), image => AddEnum(image, t => t.Int32())), Verbal);

    [Fact]
    public void ShowBytes() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32) = {int32(42)}
            //     = ( 01 00 2A 00 00 00 00 00 )                         // ..*.....
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Int32(), Value(b => b.WriteInt32(42))),
        new Options { CustomAttributeDisassembler = VerbalCustomAttributeDisassembler.Instance, ShowBytes = true });

    [Fact]
    public void WrongProlog()
    {
        var blob = new BlobBuilder();
        blob.WriteUInt16(2);
        blob.WriteInt32(1);
        blob.WriteUInt16(0);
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
              .custom instance void [System.Runtime]N.A::.ctor(int32) = ( 02 00 01 00 00 00 00 00 ) 
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, Attributed(1, (p, _) => p.AddParameter().Type().Int32(), blob), Verbal);
    }

    [Fact]
    public void TruncatedValue()
    {
        var blob = new BlobBuilder();
        blob.WriteUInt16(1);
        blob.WriteByte(1);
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
              .custom instance void [System.Runtime]N.A::.ctor(int32) = ( 01 00 01 ) 
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, Attributed(1, (p, _) => p.AddParameter().Type().Int32(), blob), Verbal);
    }

    [Fact]
    public void InvalidBoolean() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(bool) = ( 01 00 02 00 00 ) 
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Boolean(), Value(b => b.WriteByte(2))), Verbal);

    [Fact]
    public void StringWithNul() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(string) = ( 01 00 02 41 00 00 00 )                            // ...A...
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().String(), Value(b => b.WriteSerializedString("A\0"))), Verbal);

    [Fact]
    public void InvalidArrayLength() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32[]) = ( 01 00 FE FF FF FF 00 00 ) 
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().SZArray().Int32(), Value(b => b.WriteInt32(-2))), Verbal);

    [Fact]
    public void NestedArray() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32[][]) = ( 01 00 00 00 00 00 00 00 ) 
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().SZArray().SZArray().Int32(), Value(b => b.WriteInt32(0))), Verbal);

    [Fact]
    public void TrailingBytes() => Disassembly.Verify("""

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
          .custom instance void [System.Runtime]N.A::.ctor(int32) = ( 01 00 01 00 00 00 00 00 FF ) 
        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """,
        Attributed(1, (p, _) => p.AddParameter().Type().Int32(), Value(b => b.WriteInt32(1), 0, b => b.WriteByte(0xFF))), Verbal);

    [Fact]
    public void OnEveryOwnerKind()
    {
        var image = new TestImage();
        MemberReferenceHandle ctor = image.AttributeConstructor("N", "A");
        image.AddAttribute(EntityHandle.ModuleDefinition, ctor);
        image.AddAttribute(EntityHandle.AssemblyDefinition, ctor);
        TypeDefinitionHandle type = image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddAttribute(type, ctor);
        FieldDefinitionHandle field = image.AddField("F", FieldAttributes.Public, t => t.Int32());
        image.AddAttribute(field, ctor);
        MethodDefinitionHandle method = image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static,
            TestImage.Signature(e => e.MethodSignature().Parameters(1, r => r.Type().Int32(), p => p.AddParameter().Type().Int32())),
            il =>
            {
                il.LoadArgument(0);
                il.OpCode(ILOpCode.Ret);
            });
        image.AddAttribute(image.Metadata.AddParameter(ParameterAttributes.None, default, 0), ctor);
        image.AddAttribute(image.Metadata.AddParameter(ParameterAttributes.None, image.String("p"), 1), ctor);
        image.AddAttribute(method, ctor);
        PropertyDefinitionHandle property = image.Metadata.AddProperty(PropertyAttributes.None, image.String("P"),
            image.Blob(TestImage.Signature(e => e.PropertySignature().Parameters(0, r => r.Type().Int32(), _ => { }))));
        image.Metadata.AddPropertyMap(type, property);
        image.Metadata.AddMethodSemantics(property, MethodSemanticsAttributes.Getter, method);
        image.AddAttribute(property, ctor);
        EventDefinitionHandle evt = image.Metadata.AddEvent(EventAttributes.None, image.String("E"), image.CoreType("System", "Action"));
        image.Metadata.AddEventMap(type, evt);
        image.Metadata.AddMethodSemantics(evt, MethodSemanticsAttributes.Adder, method);
        image.AddAttribute(evt, ctor);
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
              .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
              .field public int32 F
              .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
              .method public static int32  M(int32 p) cil managed
              {
                .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
                .param [0]
                .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
                .param [1]
                .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
                // Code size       2 (0x2)
                .maxstack  8
                IL_0000:  ldarg.0
                IL_0001:  ret
              } // end of method C::M

              .event [System.Runtime]System.Action E
              {
                .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
                .addon int32 N.C::M(int32)
              } // end of event C::E
              .property callconv(8) int32 P()
              {
                .custom instance void [System.Runtime]N.A::.ctor() = ( 01 00 00 00 ) 
                .get int32 N.C::M(int32)
              } // end of property C::P
            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build());
    }
}
