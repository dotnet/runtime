// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// A load of a small argument after stores of constants that don't fit its type.

.assembly extern xunit.core {}
.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }

.assembly Runtime_140115 { }

.class public auto ansi abstract sealed beforefieldinit Runtime_140115
       extends [System.Runtime]System.Object
{
  .method private hidebysig static void Nop() cil managed noinlining
  {
    ret
  }

  // The load after the join gets a different constant from each side.
  .method private hidebysig static int32 LoadAfterJoin(uint8 arg, bool cond) cil managed noinlining aggressiveoptimization
  {
    ldarg.1
    brtrue.s One
    call void Runtime_140115::Nop()
    ldc.i4 256
    starg.s arg
    br.s Join
  One:
    ldc.i4 257
    starg.s arg
  Join:
    call void Runtime_140115::Nop()
    call void Runtime_140115::Nop()
    ldarg.0
    ret
  }

  // The JIT expands the remainder, so the constant isn't directly below the store.
  .method private hidebysig static int32 LoadAfterRemainder(uint8 arg, bool cond) cil managed noinlining aggressiveoptimization
  {
    .locals init (int32 V_0)
    ldc.i4 1256
    stloc.0
    ldarg.1
    brtrue.s One
    call void Runtime_140115::Nop()
    ldc.i4.0
    starg.s arg
    br.s Join
  One:
    ldloc.0
    ldc.i4.1
    add
    ldc.i4 1000
    rem
    starg.s arg
  Join:
    call void Runtime_140115::Nop()
    call void Runtime_140115::Nop()
    ldarg.0
    ret
  }

  .method public hidebysig static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = ( 01 00 00 00 )
    .entrypoint
    ldc.i4.5
    ldc.i4.0
    call int32 Runtime_140115::LoadAfterJoin(uint8, bool)
    brtrue.s Failed
    ldc.i4.5
    ldc.i4.1
    call int32 Runtime_140115::LoadAfterJoin(uint8, bool)
    ldc.i4.1
    bne.un.s Failed
    ldc.i4.5
    ldc.i4.1
    call int32 Runtime_140115::LoadAfterRemainder(uint8, bool)
    ldc.i4.1
    bne.un.s Failed
    ldc.i4 100
    ret
  Failed:
    ldc.i4 101
    ret
  }
}
