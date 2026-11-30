// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly RefSafetyRulesMalformed {}
.module RefSafetyRulesMalformed.dll
.custom instance void [System.Runtime]System.Runtime.CompilerServices.RefSafetyRulesAttribute::.ctor(int32) = ( 01 00 0B )

.class public auto ansi RefSafetyRulesMalformedType extends [System.Runtime]System.Object
{
    .method public hidebysig static int32 ReadMalformedVersion_Valid(int32& input) cil managed
    {
        ldarg.0
        ldind.i4
        ret
    }

    .method public hidebysig static int32& IdentityMalformedVersion_Invalid_ReturnPtrToStack_Validation_Valid(int32& input) cil managed
    {
        ldarg.0
        ret
    }

    .method public hidebysig static int32& LocalMalformedVersion_Invalid_ReturnPtrToStack() cil managed
    {
        .locals init (int32 local)
        ldloca.s local
        ret
    }

    .method public hidebysig static int32& CallMalformedVersion_Invalid_Unverifiable.ReturnPtrToStack_Validation_Valid(int32& input) cil managed
    {
        ldarg.0
        call int32& RefSafetyRulesMalformedType::IdentityMalformedVersion_Invalid_ReturnPtrToStack_Validation_Valid(int32&)
        ret
    }
}
