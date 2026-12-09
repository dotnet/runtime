// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly RefSafetyRulesUnknown {}
.module RefSafetyRulesUnknown.dll
.custom instance void [System.Runtime]System.Runtime.CompilerServices.RefSafetyRulesAttribute::.ctor(int32) = ( 01 00 0A 00 00 00 00 00 )

.class public auto ansi RefSafetyRulesUnknownType extends [System.Runtime]System.Object
{
    .method public hidebysig static int32& UnknownVersion_Invalid_ReturnPtrToStack_Validation_Valid(int32& input) cil managed
    {
        ldarg.0
        ret
    }

    .method public hidebysig static int32 ReadUnknownVersion_Valid(int32& input) cil managed
    {
        ldarg.0
        ldind.i4
        ret
    }

    .method public hidebysig static int32& UnknownVersionLocalEscape_Invalid_ReturnPtrToStack() cil managed
    {
        .locals init (int32 local)
        ldloca.s local
        ret
    }
}
