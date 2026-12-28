// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly filteroffset {}
.assembly extern xunit.core {}
.assembly extern mscorlib {}

.class public auto ansi Test
{
  .method public static int32 Main() cil managed
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
        01 00 00 00
    )
    .entrypoint
    .try
    {
      call void Test::BadFilter()
      leave.s Fail
    }
    catch [mscorlib]System.InvalidProgramException
    {
      pop
      leave.s Pass
    }

  Pass:
    ldc.i4 100
    ret
  Fail:
    ldc.i4.0
    ret
  }

  .method private static void BadFilter() cil managed noinlining
  {
    .maxstack 1

  TryStart:
    leave.s MethodEnd
  HandlerStart:
    pop
    leave.s MethodEnd
  MethodEnd:
    ret
  FilterStart:

    .try TryStart to HandlerStart filter FilterStart handler HandlerStart to MethodEnd
  }
}
