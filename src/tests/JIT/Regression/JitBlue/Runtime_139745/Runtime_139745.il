// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Regression test for https://github.com/dotnet/runtime/issues/139745.
//
// conv.u on a byref only retypes the stack entry to native int, so a following dup must produce a native int
// copy. The interpreter used to produce a byref copy and reject overflow checking arithmetic on it.
//
// ECMA-335 III.1.5 Table III.7 also allows byref operands for add.ovf.un and sub.ovf.un. These cases only run
// under the interpreter, since the checked JIT currently asserts on overflow checking arithmetic with byrefs
// (https://github.com/dotnet/runtime/issues/139822).

.assembly extern xunit.core {}
.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern System.Console { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern TestLibrary { .ver 0:0:0:0 }

.assembly Runtime_139745 { }
.module Runtime_139745.dll

.class public auto ansi abstract sealed beforefieldinit Runtime_139745
       extends [System.Runtime]System.Object
{
  // Returns p - (p + 8).
  .method public hidebysig static native int ConvDupAddOvfUn(uint8& p) cil managed noinlining
  {
    .maxstack 3
    ldarg.0
    conv.u
    dup
    ldc.i4.8
    add.ovf.un
    sub
    ret
  }

  // Returns p - (p - 8).
  .method public hidebysig static native int ConvDupSubOvfUn(uint8& p) cil managed noinlining
  {
    .maxstack 3
    ldarg.0
    conv.u
    dup
    ldc.i4.8
    sub.ovf.un
    sub
    ret
  }

  // Returns (p + 8) - p.
  .method public hidebysig static native int ByRefAddOvfUn(uint8& p) cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldc.i4.8
    add.ovf.un
    ldarg.0
    sub
    ret
  }

  // Returns (p - 8) - p.
  .method public hidebysig static native int ByRefSubOvfUn(uint8& p) cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldc.i4.8
    sub.ovf.un
    ldarg.0
    sub
    ret
  }

  .method private hidebysig static int32 Check(native int actual, int32 expected, string name) cil managed
  {
    .maxstack 2
    ldarg.0
    ldarg.1
    conv.i
    beq.s Ok
    ldarg.2
    call void [System.Console]System.Console::WriteLine(string)
    ldc.i4.1
    ret
  Ok:
    ldc.i4.0
    ret
  }

  .method public hidebysig static int32 TestEntryPoint() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = ( 01 00 00 00 )
    .entrypoint
    .maxstack 4
    .locals init (int32 failures, uint8[] buf)
    ldc.i4.s 16
    newarr [System.Runtime]System.Byte
    stloc.1

    ldloc.1
    ldc.i4.8
    ldelema [System.Runtime]System.Byte
    call native int Runtime_139745::ConvDupAddOvfUn(uint8&)
    ldc.i4.s -8
    ldstr "ConvDupAddOvfUn"
    call int32 Runtime_139745::Check(native int, int32, string)
    ldloc.0
    add
    stloc.0

    ldloc.1
    ldc.i4.8
    ldelema [System.Runtime]System.Byte
    call native int Runtime_139745::ConvDupSubOvfUn(uint8&)
    ldc.i4.8
    ldstr "ConvDupSubOvfUn"
    call int32 Runtime_139745::Check(native int, int32, string)
    ldloc.0
    add
    stloc.0

    call bool [TestLibrary]TestLibrary.Utilities::get_IsInterpreter()
    brfalse.s Done

    ldloc.1
    ldc.i4.8
    ldelema [System.Runtime]System.Byte
    call native int Runtime_139745::ByRefAddOvfUn(uint8&)
    ldc.i4.8
    ldstr "ByRefAddOvfUn"
    call int32 Runtime_139745::Check(native int, int32, string)
    ldloc.0
    add
    stloc.0

    ldloc.1
    ldc.i4.8
    ldelema [System.Runtime]System.Byte
    call native int Runtime_139745::ByRefSubOvfUn(uint8&)
    ldc.i4.s -8
    ldstr "ByRefSubOvfUn"
    call int32 Runtime_139745::Check(native int, int32, string)
    ldloc.0
    add
    stloc.0

  Done:
    ldloc.0
    brtrue.s Failed
    ldc.i4 100
    ret
  Failed:
    ldc.i4 101
    ret
  }
}
