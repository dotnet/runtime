// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly extern xunit.core {}
.assembly BoxedGenericVirtualTailCall {}
.module BoxedGenericVirtualTailCall.dll
.class interface public abstract IReader {
    .method public virtual newslot abstract instance object Read<T>() cil managed {}
}
.class public sequential ansi sealed Reader extends [System.Runtime]System.ValueType implements IReader {
    .method public final virtual newslot instance object Read<T>() cil managed noinlining {
        ldtoken !!T
        call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
        ret
    }
}
.class public Program extends [System.Runtime]System.Object {
    .method public static object Tail<T>(valuetype Reader r) cil managed noinlining {
        ldarg.0
        box Reader
        tail.
        callvirt instance object IReader::Read<!!T>()
        ret
    }
    .method public static object Ordinary<T>(valuetype Reader r) cil managed noinlining {
        ldarg.0
        box Reader
        callvirt instance object IReader::Read<!!T>()
        ret
    }
    .method public static int32 Main() cil managed {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
        .entrypoint
        .locals init ([0] valuetype Reader)
        ldloc.0
        call object Program::Tail<string>(valuetype Reader)
        ldtoken [System.Runtime]System.String
        call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
        bne.un FAIL
        ldloc.0
        call object Program::Ordinary<object>(valuetype Reader)
        ldtoken [System.Runtime]System.Object
        call class [System.Runtime]System.Type [System.Runtime]System.Type::GetTypeFromHandle(valuetype [System.Runtime]System.RuntimeTypeHandle)
        bne.un FAIL
        ldc.i4.s 100
        ret
        FAIL: ldc.i4.1
        ret
    }
}
