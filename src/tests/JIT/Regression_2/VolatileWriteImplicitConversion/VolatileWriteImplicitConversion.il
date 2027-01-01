// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// IL allows the value passed to Volatile.Write to be implicitly converted to the parameter type: between float32 and
// float64, and between int32 and native int. C# always converts explicitly, so this needs IL.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern System.Threading { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core { }
.assembly VolatileWriteImplicitConversion { }

.class public auto ansi beforefieldinit VolatileWriteImplicitConversion
       extends [System.Runtime]System.Object
{
  .method public static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
        01 00 00 00
    )
    .entrypoint
    .maxstack 2
    .locals init (float64 V_0,
                  float32 V_1,
                  native int V_2,
                  int32 V_3)

    ldloca.s V_0
    ldc.r4 1.5
    call void VolatileWriteImplicitConversion::FloatToDouble(float64&, float32)
    ldloc.0
    ldc.r8 1.5
    bne.un FAIL0

    ldloca.s V_1
    ldc.r8 1.5
    call void VolatileWriteImplicitConversion::DoubleToFloat(float32&, float64)
    ldloc.1
    ldc.r4 1.5
    bne.un FAIL1

    ldloca.s V_2
    ldc.i4.s -5
    call void VolatileWriteImplicitConversion::Int32ToNativeInt(native int&, int32)
    ldloc.2
    ldc.i4.s -5
    conv.i
    bne.un FAIL2

    ldloca.s V_3
    ldc.i4.s -7
    conv.i
    call void VolatileWriteImplicitConversion::NativeIntToInt32(int32&, native int)
    ldloc.3
    ldc.i4.s -7
    bne.un FAIL3

    ldc.i4.s 100
    ret

  FAIL0:
    ldc.i4.s 101
    ret

  FAIL1:
    ldc.i4.s 102
    ret

  FAIL2:
    ldc.i4.s 103
    ret

  FAIL3:
    ldc.i4.s 104
    ret
  }

  .method private hidebysig static void FloatToDouble(float64& location, float32 'value') cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldarg.1
    call void [System.Threading]System.Threading.Volatile::Write(float64&, float64)
    ret
  }

  .method private hidebysig static void DoubleToFloat(float32& location, float64 'value') cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldarg.1
    call void [System.Threading]System.Threading.Volatile::Write(float32&, float32)
    ret
  }

  .method private hidebysig static void Int32ToNativeInt(native int& location, int32 'value') cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldarg.1
    call void [System.Threading]System.Threading.Volatile::Write(native int&, native int)
    ret
  }

  .method private hidebysig static void NativeIntToInt32(int32& location, native int 'value') cil managed noinlining
  {
    .maxstack 2
    ldarg.0
    ldarg.1
    call void [System.Threading]System.Threading.Volatile::Write(int32&, int32)
    ret
  }
}
