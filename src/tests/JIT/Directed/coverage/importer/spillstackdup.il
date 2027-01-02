// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests that SPILLSTACK preserves higher stack entries referencing a spill temp
// before overwriting that temp at a lower stack level (e.g. after CEE_DUP clones
// an ADD/SUB expression in unoptimized code).

.assembly extern xunit.core {}
.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern System.Console { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }

.assembly spillstackdup {}
.module spillstackdup.dll

.class public auto ansi abstract sealed beforefieldinit SpillStackDup
       extends [System.Runtime]System.Object
{
  // Pre-existing loop back-edge case: re-entering the same spill clique [V02, V03]
  // after dup clones ADD(V02, 1) into both stack slots.
  .method public hidebysig static int32 LoopDup(int32 a, bool again) cil managed noinlining nooptimization
  {
    .maxstack 3
    ldarg.0
    ldc.i4.0
  Loop:
    ldarg.1
    brfalse.s Done
    ldc.i4.0
    starg.s 1
    pop
    ldc.i4.1
    add
    dup
    br.s Loop
  Done:
    add
    ret
  }

  // Branch/join reuse case: BB_Keep is imported first so the join clique reuses V02
  // at slot 0; BB_Dup then overwrites V02 while slot 1 still references V02 via dup.
  .method public hidebysig static int32 BranchReuseDup(int32 a, bool cond) cil managed noinlining nooptimization
  {
    .maxstack 3
    ldarg.0
    ldarg.1
    brtrue.s BB_Keep

  BB_Dup:
    ldc.i4.1
    add
    dup
    br.s BB_Join

  BB_Keep:
    ldc.i4.5

  BB_Join:
    add
    ret
  }

  // Two-level deferred spill case: both level 0 and level 1 are referenced by level 2.
  .method public hidebysig static int32 MultiLevelDup(int32 a, int32 b, bool cond) cil managed noinlining nooptimization
  {
    .maxstack 4
    ldarg.0
    ldarg.1
    ldarg.2
    brtrue.s BB_Keep

  BB_Dup:
    pop
    ldc.i4.1
    add
    dup
    dup
    br.s BB_Join

  BB_Keep:
    ldc.i4.5

  BB_Join:
    add
    add
    ret
  }

  .method private hidebysig static int32 Check(int32 actual, int32 expected, string name) cil managed noinlining
  {
    .maxstack 3
    ldarg.0
    ldarg.1
    beq.s Ok
    ldstr "FAIL "
    ldarg.2
    call string [System.Runtime]System.String::Concat(string, string)
    call void [System.Console]System.Console::WriteLine(string)
    ldc.i4.1
    ret
  Ok:
    ldc.i4.0
    ret
  }

  .method public hidebysig static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = ( 01 00 00 00 )
    .entrypoint
    .maxstack 4
    .locals init (int32 failures)
    ldc.i4.0
    stloc.0

    ldc.i4.s 10
    ldc.i4.1
    call int32 SpillStackDup::LoopDup(int32, bool)
    ldc.i4.s 22
    ldstr "LoopDup"
    call int32 SpillStackDup::Check(int32, int32, string)
    ldloc.0
    add
    stloc.0

    ldc.i4.s 10
    ldc.i4.0
    call int32 SpillStackDup::BranchReuseDup(int32, bool)
    ldc.i4.s 22
    ldstr "BranchReuseDup(false)"
    call int32 SpillStackDup::Check(int32, int32, string)
    ldloc.0
    add
    stloc.0

    ldc.i4.s 10
    ldc.i4.1
    call int32 SpillStackDup::BranchReuseDup(int32, bool)
    ldc.i4.s 15
    ldstr "BranchReuseDup(true)"
    call int32 SpillStackDup::Check(int32, int32, string)
    ldloc.0
    add
    stloc.0

    ldc.i4.s 10
    ldc.i4.s 20
    ldc.i4.0
    call int32 SpillStackDup::MultiLevelDup(int32, int32, bool)
    ldc.i4.s 33
    ldstr "MultiLevelDup(false)"
    call int32 SpillStackDup::Check(int32, int32, string)
    ldloc.0
    add
    stloc.0

    ldc.i4.s 10
    ldc.i4.s 20
    ldc.i4.1
    call int32 SpillStackDup::MultiLevelDup(int32, int32, bool)
    ldc.i4.s 35
    ldstr "MultiLevelDup(true)"
    call int32 SpillStackDup::Check(int32, int32, string)
    ldloc.0
    add
    stloc.0

    ldloc.0
    brtrue.s Failed
    ldc.i4 100
    ret
  Failed:
    ldc.i4 101
    ret
  }
}
