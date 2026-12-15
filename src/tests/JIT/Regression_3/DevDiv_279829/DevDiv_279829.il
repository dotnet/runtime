// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern Microsoft.DotNet.XUnitExtensions { .publickeytoken = (31 BF 38 56 AD 36 4E 35 ) }
.assembly extern TestLibrary { .ver 0:0:0:0 }
.assembly extern mscorlib {}

.assembly DevDiv_279829 {}
.assembly extern xunit.core {}

.class public Test_DevDiv_279829
{
    .method private static int32 JmpTarget(int64)
    {
        .maxstack 1
        ldarg.0
        conv.i4
        ret
    }

    .method private static int32 Jmp(int64)
    {
        .maxstack 1
        jmp int32 Test_DevDiv_279829::JmpTarget(int64)
        ldc.i4 0
        ret
    }

    .method public static int32 Main()
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
            01 00 00 00
        )
        .custom instance void [Microsoft.DotNet.XUnitExtensions]Xunit.ActiveIssueAttribute::.ctor(string, class [mscorlib]System.Type, string[]) = {
            string('https://github.com/dotnet/runtime/issues/69919')
            type([TestLibrary]TestLibrary.PlatformDetection)
            string[1] ('IsWasmNativeAot')
        }
        .entrypoint
        .maxstack 1

        ldc.i8 100
        call int32 Test_DevDiv_279829::Jmp(int64)
        ret
    }
}
