// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// 'constrained. ldftn' to an interface method implemented by a generic value type resolves at compile time
// to an instantiating stub for the exact method. Crossgen2 imports that stub without the constrained type;
// check that calling through the resulting pointer still runs with the exact generic context.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core {}
.assembly ConstrainedLdftn {}
.module ConstrainedLdftn.dll

.class public auto ansi sealed beforefieldinit Marker
       extends [System.Runtime]System.Object
{
  .method public hidebysig specialname rtspecialname instance void .ctor() cil managed
  {
    ldarg.0
    call instance void [System.Runtime]System.Object::.ctor()
    ret
  }
}

.class public sequential ansi sealed beforefieldinit S
       extends [System.Runtime]System.ValueType
       implements [System.Runtime]System.IDisposable
{
  .field public int32 Value

  .method public hidebysig newslot virtual final instance void Dispose() cil managed noinlining
  {
    ldarg.0
    ldfld int32 S::Value
    stsfld int32 ConstrainedLdftn::s_lastValue
    ldtoken S
    call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
    stsfld class [System.Runtime]System.Type ConstrainedLdftn::s_lastType
    ret
  }
}

.class public sequential ansi sealed beforefieldinit G`1<T>
       extends [System.Runtime]System.ValueType
       implements [System.Runtime]System.IDisposable
{
  .field public int32 Value

  .method public hidebysig newslot virtual final instance void Dispose() cil managed noinlining
  {
    ldarg.0
    ldfld int32 valuetype G`1<!T>::Value
    stsfld int32 ConstrainedLdftn::s_lastValue
    ldtoken !T
    call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
    stsfld class [System.Runtime]System.Type ConstrainedLdftn::s_lastType
    ret
  }
}

.class public auto ansi abstract sealed beforefieldinit ConstrainedLdftn
       extends [System.Runtime]System.Object
{
  .field public static int32 s_lastValue
  .field public static class [System.Runtime]System.Type s_lastType

  // Resolves to S.Dispose.
  .method private hidebysig static void CallS() cil managed noinlining
  {
    .locals init (valuetype S v)
    ldloca.s v
    ldc.i4.s 42
    stfld int32 S::Value
    ldloca.s v
    constrained. S
    ldftn instance void [System.Runtime]System.IDisposable::Dispose()
    calli instance void()
    ret
  }

  // Resolves to an instantiating stub for G`1<Marker>.Dispose, whose code is shared.
  .method private hidebysig static void CallGenericMarker() cil managed noinlining
  {
    .locals init (valuetype G`1<class Marker> v)
    ldloca.s v
    ldc.i4.s 43
    stfld int32 valuetype G`1<class Marker>::Value
    ldloca.s v
    constrained. valuetype G`1<class Marker>
    ldftn instance void [System.Runtime]System.IDisposable::Dispose()
    calli instance void()
    ret
  }

  .method private hidebysig static void CallGenericInt() cil managed noinlining
  {
    .locals init (valuetype G`1<int32> v)
    ldloca.s v
    ldc.i4.s 44
    stfld int32 valuetype G`1<int32>::Value
    ldloca.s v
    constrained. valuetype G`1<int32>
    ldftn instance void [System.Runtime]System.IDisposable::Dispose()
    calli instance void()
    ret
  }

  .method private hidebysig static bool Check(class [System.Runtime]System.Action action, int32 expectedValue, class [System.Runtime]System.Type expectedType) cil managed
  {
    ldc.i4.0
    stsfld int32 ConstrainedLdftn::s_lastValue
    ldnull
    stsfld class [System.Runtime]System.Type ConstrainedLdftn::s_lastType
    ldarg.0
    callvirt instance void [System.Runtime]System.Action::Invoke()
    ldarg.1
    ldsfld int32 ConstrainedLdftn::s_lastValue
    bne.un.s Fail
    ldarg.2
    ldsfld class [System.Runtime]System.Type ConstrainedLdftn::s_lastType
    call bool [System.Runtime]System.Type::op_Equality(class [System.Runtime]System.Type, class [System.Runtime]System.Type)
    ret
  Fail:
    ldc.i4.0
    ret
  }

  .method public hidebysig static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = ( 01 00 00 00 )
    .entrypoint

    ldnull
    ldftn void ConstrainedLdftn::CallS()
    newobj instance void [System.Runtime]System.Action::.ctor(object, native int)
    ldc.i4.s 42
    ldtoken S
    call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
    call bool ConstrainedLdftn::Check(class [System.Runtime]System.Action, int32, class [System.Runtime]System.Type)
    brfalse.s FailS

    ldnull
    ldftn void ConstrainedLdftn::CallGenericMarker()
    newobj instance void [System.Runtime]System.Action::.ctor(object, native int)
    ldc.i4.s 43
    ldtoken Marker
    call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
    call bool ConstrainedLdftn::Check(class [System.Runtime]System.Action, int32, class [System.Runtime]System.Type)
    brfalse.s FailGenericMarker

    ldnull
    ldftn void ConstrainedLdftn::CallGenericInt()
    newobj instance void [System.Runtime]System.Action::.ctor(object, native int)
    ldc.i4.s 44
    ldtoken [System.Runtime]System.Int32
    call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
    call bool ConstrainedLdftn::Check(class [System.Runtime]System.Action, int32, class [System.Runtime]System.Type)
    brfalse.s FailGenericInt

    ldc.i4.s 100
    ret
  FailS:
    ldc.i4.1
    ret
  FailGenericMarker:
    ldc.i4.2
    ret
  FailGenericInt:
    ldc.i4.3
    ret
  }
}
