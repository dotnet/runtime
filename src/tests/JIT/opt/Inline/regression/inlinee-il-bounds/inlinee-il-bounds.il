// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core {}

.assembly inlinee_il_bounds {}

.class public auto ansi beforefieldinit InlineeILBounds
       extends [System.Runtime]System.Object
{
  .method public hidebysig static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
        01 00 00 00
    )
    .entrypoint
    .maxstack 2

    call int32 InlineeILBounds::RunBadLdarg()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadLdarg0()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadLdarga()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadStarg()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadLdloca()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadStloc()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadGenericLdarg()
    ldc.i4.s 100
    bne.un.s Failure

    call int32 InlineeILBounds::RunBadStlocLdloc()
    ldc.i4.s 100
    bne.un.s Failure

    ldc.i4.s 100
    ret

  Failure:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadGenericLdarg() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      call void InlineeILBounds::BadGenericLdarg<string>()
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  // Not inlined: shared generic code has a hidden generic context argument, so the
  // IL argument index must be validated against the IL-visible argument count.
  .method private hidebysig static void BadGenericLdarg<T>() cil managed noinlining
  {
    .maxstack 1
    ldarg.0
    pop
    ret
  }

  .method private hidebysig static int32 RunBadLdarg() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      ldc.i4.0
      call void InlineeILBounds::BadLdarg(int32)
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadLdarga() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      ldc.i4.0
      call void InlineeILBounds::BadLdarga(int32)
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadLdarg0() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      call void InlineeILBounds::BadLdarg0()
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadStarg() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      ldc.i4.0
      call void InlineeILBounds::BadStarg(int32)
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadLdloca() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      call void InlineeILBounds::BadLdloca()
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static int32 RunBadStloc() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      call void InlineeILBounds::BadStloc()
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static void BadLdarg(int32 arg0) cil managed aggressiveinlining
  {
    .maxstack 1
    ldarg 65535
    brtrue.s Done
  Done:
    ret
  }

  .method private hidebysig static void BadLdarga(int32 arg0) cil managed aggressiveinlining
  {
    .maxstack 1
    ldarga 65535
    pop
    ret
  }

  .method private hidebysig static void BadLdarg0() cil managed aggressiveinlining
  {
    .maxstack 1
    ldarg.0
    brtrue.s Done
  Done:
    ret
  }

  .method private hidebysig static void BadStarg(int32 arg0) cil managed aggressiveinlining
  {
    .maxstack 1
    ldc.i4.0
    starg 65535
    ret
  }

  .method private hidebysig static void BadLdloca() cil managed aggressiveinlining
  {
    .maxstack 1
    .locals init (int32 V_0)
    ldloca 65535
    pop
    ret
  }

  .method private hidebysig static void BadStloc() cil managed aggressiveinlining
  {
    .maxstack 1
    .locals init (int32 V_0)
    ldc.i4.0
    stloc 65535
    ret
  }

  .method private hidebysig static int32 RunBadStlocLdloc() cil managed noinlining
  {
    .maxstack 1
    .try
    {
      call void InlineeILBounds::BadStlocLdloc()
      leave.s Failed
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s Passed
    }

  Passed:
    ldc.i4.s 100
    ret

  Failed:
    ldc.i4.0
    ret
  }

  .method private hidebysig static void BadStlocLdloc() cil managed aggressiveinlining
  {
    .maxstack 1
    .locals init (int32 V_0)
    ldc.i4.0
    stloc 65535
    ldloc 65535
    pop
    ret
  }
}
