// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime {}
.assembly RefSafetyRulesDuplicate {}
.module RefSafetyRulesDuplicate.dll
.custom instance void [System.Runtime]System.Runtime.CompilerServices.RefSafetyRulesAttribute::.ctor(int32) = ( 01 00 0B 00 00 00 00 00 )
.custom instance void [System.Runtime]System.Runtime.CompilerServices.RefSafetyRulesAttribute::.ctor(int32) = ( 01 00 0B 00 00 00 00 00 )

.class public auto ansi RefSafetyRulesDuplicateType extends [System.Runtime]System.Object
{
    .method public hidebysig static int32& DuplicateVersion_Invalid_ReturnPtrToStack_Validation_Valid(int32& input) cil managed
    {
        ldarg.0
        ret
    }

    .method public hidebysig static int32 ReadDuplicateVersion_Valid(int32& input) cil managed
    {
        ldarg.0
        ldind.i4
        ret
    }

    .method public hidebysig static int32& DuplicateVersionLocalEscape_Invalid_ReturnPtrToStack() cil managed
    {
        .locals init (int32 local)
        ldloca.s local
        ret
    }

    .method public hidebysig static void DuplicateVersionOutputMissing_Invalid_Unverifiable_Validation_Valid([out] valuetype DuplicateCarrier& output) cil managed
    {
        ret
    }

    .method public hidebysig static void DuplicateVersionOutputInitialized_Valid([out] valuetype DuplicateCarrier& output) cil managed
    {
        ldarg.0
        initobj DuplicateCarrier
        ret
    }

    .method public hidebysig static void DuplicateVersionCapture_Invalid_Unverifiable_Validation_Valid(valuetype DuplicateCarrier& output, int32& input) cil managed
    {
        ldarg.0
        ldarg.1
        stfld int32& DuplicateCarrier::Item
        ret
    }

    .method public hidebysig static int32& DuplicateVersionContents_Invalid_Unverifiable.ReturnPtrToStack_Validation_Valid(valuetype DuplicateCarrier input) cil managed
    {
        ldarg.0
        ldfld int32& DuplicateCarrier::Item
        ret
    }
}

.class public sequential ansi sealed beforefieldinit DuplicateCarrier extends [System.Runtime]System.ValueType
{
    .custom instance void [System.Runtime]System.Runtime.CompilerServices.IsByRefLikeAttribute::.ctor() = ( 01 00 00 00 )
    .field public int32& Item
}
