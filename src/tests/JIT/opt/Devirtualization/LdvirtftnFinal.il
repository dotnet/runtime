// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly extern xunit.core {}
.assembly LdvirtftnFinal {}

.class public Target extends [System.Runtime]System.Object
{
    .method public specialname rtspecialname instance void .ctor() cil managed
    {
        ldarg.0
        call instance void [System.Runtime]System.Object::.ctor()
        ret
    }

    .method public final virtual newslot instance void M() cil managed { ret }
}

.class public LdvirtftnFinal extends [System.Runtime]System.Object
{
    .method private static native int Lookup(class Target receiver) cil managed noinlining
    {
        ldarg.0
        ldvirtftn instance void Target::M()
        conv.i
        ret
    }

    .method public static int32 TestEntryPoint() cil managed
    {
        .entrypoint
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
        newobj instance void Target::.ctor()
        call native int LdvirtftnFinal::Lookup(class Target)
        brfalse FAIL
        .try
        {
            ldnull
            call native int LdvirtftnFinal::Lookup(class Target)
            pop
            leave FAIL
        }
        catch [System.Runtime]System.NullReferenceException
        {
            pop
            leave PASS
        }
      FAIL:
        ldc.i4.1
        ret
      PASS:
        ldc.i4.s 100
        ret
    }
}
