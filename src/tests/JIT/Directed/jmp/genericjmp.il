.assembly JmpGenericTest {}
.assembly extern System.Console
{
  .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )
  .ver 0:0:0:0
}
.assembly extern System.Runtime
{
  .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )
  .ver 0:0:0:0
}
.assembly extern xunit.core {}
.assembly extern xunit.assert {}

.assembly genericjmp { }

.class public auto ansi beforefieldinit JmpGenericToGeneric extends [System.Runtime]System.Object
{
    .method public static void Target<T>() cil managed
    {
        .maxstack 8
        ldstr "Target<T> called"
        call void [System.Console]System.Console::WriteLine(string)
        ret
    }

    .method public static void Source<T>() cil managed
    {
        jmp void JmpGenericToGeneric::Target<!!0>()
    }

    .method public static void TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
            01 00 00 00
        )
        call void JmpGenericToGeneric::Source<int32>()
        ret
    }
}

.class public auto ansi beforefieldinit JmpGenericToRegular extends [System.Runtime]System.Object
{
    .method public static void Target() cil managed
    {
        .maxstack 8
        ldstr "Regular Target called"
        call void [System.Console]System.Console::WriteLine(string)
        ret
    }

    .method public static void Source<T>() cil managed
    {
        jmp void JmpGenericToRegular::Target()
    }

    .method public static void TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
            01 00 00 00
        )
        .try
        {
            call void JmpGenericToRegular::Source<int32>()
            ldstr "JMP from generic to regular method is not allowed"
			call void [xunit.assert]Xunit.Assert::Fail(string)
            leave END
        }
        catch [System.Runtime]System.InvalidProgramException
        {
            leave END
        }
    END:
        ret
    }
}

.class public auto ansi beforefieldinit JmpRegularToGeneric extends [System.Runtime]System.Object
{
    .method public static void Target<T>() cil managed
    {
        .maxstack 8
        ldstr "Generic Target<T> called"
        call void [System.Console]System.Console::WriteLine(string)
        ret
    }

    .method public static void Source() cil managed
    {
        jmp void JmpRegularToGeneric::Target<int32>()
    }

    .method public static void TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
            01 00 00 00
        )
         .try
        {
            call void JmpRegularToGeneric::Source()
            ldstr "JMP from regular to generic method is not allowed"
 			call void [xunit.assert]Xunit.Assert::Fail(string)
            leave END
        }
        catch [System.Runtime]System.InvalidProgramException
        {
            leave END
        }
    END:
        ret
    }
}

.class public auto ansi beforefieldinit JmpParameterlessWithResult extends [System.Runtime]System.Object
{
    .method public static int32 Target() cil managed
    {
        .maxstack 1
        ldc.i4.s 42
        ret
    }

    .method public static int32 Source() cil managed
    {
        .maxstack 0
        .locals init (int32 V_0)
        jmp int32 JmpParameterlessWithResult::Target()
    }

    .method public static void TestEntryPoint() cil managed
    {
        .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (
            01 00 00 00
        )
        .maxstack 2
        ldc.i4.s 42
        call int32 JmpParameterlessWithResult::Source()
        call void [xunit.assert]Xunit.Assert::Equal<int32>(!!0, !!0)
        ret
    }
}

.method public static int32 Main() il managed
{
    .entrypoint
    call void [genericjmp]JmpGenericToGeneric::TestEntryPoint()
    call void [genericjmp]JmpGenericToRegular::TestEntryPoint()
    call void [genericjmp]JmpRegularToGeneric::TestEntryPoint()
    call void [genericjmp]JmpParameterlessWithResult::TestEntryPoint()
    ldc.i4 100
    ret
}