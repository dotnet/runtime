// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly RefSafetyRules12 {}
.module RefSafetyRules12.dll
.custom instance void [System.Runtime]System.Runtime.CompilerServices.RefSafetyRulesAttribute::.ctor(int32) = ( 01 00 0C 00 00 00 00 00 )

.class public auto ansi RefSafetyRules12Type extends [System.Runtime]System.Object
{
    .method public hidebysig static int32 ReadVersion12_Valid(int32& input) cil managed
    {
        ldarg.0
        ldind.i4
        ret
    }

    .method public hidebysig static int32& IdentityVersion12_Valid(int32& input) cil managed
    {
        ldarg.0
        ret
    }

    .method public hidebysig static int32& ScopedVersion12_Invalid_ReturnPtrToStack(int32& input) cil managed
    {
        .param [1]
        .custom instance void [System.Runtime]System.Runtime.CompilerServices.ScopedRefAttribute::.ctor() = ( 01 00 00 00 )
        ldarg.0
        ret
    }

    .method public hidebysig static int32& LocalVersion12_Invalid_ReturnPtrToStack() cil managed
    {
        .locals init (int32 local)
        ldloca.s local
        ret
    }
}
