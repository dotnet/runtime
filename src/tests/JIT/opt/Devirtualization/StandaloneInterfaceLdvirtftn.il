// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly extern xunit.core {}
.assembly StandaloneInterfaceLdvirtftn {}
.module StandaloneInterfaceLdvirtftn.dll

.class interface public abstract IValue`1<T>
{
    .method public abstract virtual newslot instance int32 Read() cil managed {}
}

.class public Receiver extends [System.Runtime]System.Object implements class IValue`1<object>, class IValue`1<string>
{
    .method public specialname rtspecialname instance void .ctor() cil managed
    {
        ldarg.0
        call instance void [System.Runtime]System.Object::.ctor()
        ret
    }

    .method private final virtual newslot instance int32 ObjectValue() cil managed
    {
        .override method instance int32 class IValue`1<object>::Read()
        ldc.i4.1
        ret
    }

    .method private final virtual newslot instance int32 StringValue() cil managed
    {
        .override method instance int32 class IValue`1<string>::Read()
        ldc.i4.2
        ret
    }
}

.class public Program extends [System.Runtime]System.Object
{
    .method private static native int GetPointer<T>(class IValue`1<!!T> receiver) cil managed noinlining
    {
        ldarg.0
        ldvirtftn instance int32 class IValue`1<!!T>::Read()
        ret
    }

    .method private static native int GetStringPointer(class IValue`1<string> receiver) cil managed noinlining
    {
        ldarg.0
        ldvirtftn instance int32 class IValue`1<string>::Read()
        ret
    }

    .method public static int32 Main() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
        .entrypoint
        .locals init (class Receiver receiver)
        newobj instance void Receiver::.ctor()
        stloc.0
        ldloc.0
        ldloc.0
        call native int Program::GetPointer<object>(class IValue`1<!!0>)
        calli instance int32()
        ldc.i4.1
        bne.un Fail
        ldloc.0
        ldloc.0
        call native int Program::GetPointer<string>(class IValue`1<!!0>)
        calli instance int32()
        ldc.i4.2
        bne.un Fail
        ldloc.0
        ldloc.0
        call native int Program::GetStringPointer(class IValue`1<string>)
        calli instance int32()
        ldc.i4.2
        bne.un Fail

        .try
        {
            ldnull
            call native int Program::GetPointer<string>(class IValue`1<!!0>)
            pop
            leave Fail
        }
        catch [System.Runtime]System.NullReferenceException
        {
            pop
            leave Pass
        }
    Fail:
        ldc.i4.1
        ret
    Pass:
        ldc.i4.s 100
        ret
    }
}
