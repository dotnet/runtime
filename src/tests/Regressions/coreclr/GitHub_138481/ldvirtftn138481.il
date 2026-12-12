// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// On x86, NativeAOT resolves interface calls with a helper that takes a dispatch cell. A standalone ldvirtftn
// of an interface method must be given a dispatch cell as well for the resulting pointer to be callable.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core {}

.assembly ldvirtftn138481 { }

.class interface private abstract auto ansi IAdder
{
  .method public hidebysig newslot abstract virtual instance int32 Add(int32 a, int32 b) cil managed
  {
  }
}

.class private auto ansi sealed beforefieldinit Adder
       extends [System.Runtime]System.Object
       implements IAdder
{
  .method public hidebysig newslot virtual final instance int32 Add(int32 a, int32 b) cil managed
  {
    ldarg.1
    ldarg.2
    add
    ret
  }

  .method public hidebysig specialname rtspecialname instance void .ctor() cil managed
  {
    ldarg.0
    call instance void [System.Runtime]System.Object::.ctor()
    ret
  }
}

.class public auto ansi beforefieldinit Runtime_138481_Ldvirtftn
       extends [System.Runtime]System.Object
{
  .method private hidebysig static int32 CallThroughPointer(class IAdder adder) cil managed noinlining
  {
    ldarg.0
    ldc.i4.s 40
    ldc.i4.2
    ldarg.0
    ldvirtftn instance int32 IAdder::Add(int32, int32)
    calli instance int32(int32, int32)
    ret
  }

  .method public hidebysig static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
        01 00 00 00
    )
    .entrypoint

    newobj instance void Adder::.ctor()
    call int32 Runtime_138481_Ldvirtftn::CallThroughPointer(class IAdder)
    ldc.i4.s 42
    beq.s Pass

    ldc.i4.1
    ret

  Pass:
    ldc.i4 100
    ret
  }
}
