.assembly extern System.Private.CoreLib {}
.assembly SoaReadonlyRowRefSmoke {}

.class private sealed SoaPrototype.SoaAttribute extends [System.Private.CoreLib]System.Attribute
{
    .method public hidebysig specialname rtspecialname instance void .ctor() cil managed
    {
        ldarg.0
        call instance void [System.Private.CoreLib]System.Attribute::.ctor()
        ret
    }
}

.class private sequential ansi sealed Ticket extends [System.Private.CoreLib]System.ValueType
{
    .field public int64 Id
    .field public int64 Cost
    .custom instance void SoaPrototype.SoaAttribute::.ctor() = (01 00 00 00)
}

.class private Program extends [System.Private.CoreLib]System.Object
{
    .method public static int32 Main() cil managed
    {
        .entrypoint
        .maxstack 4
        .locals init ([0] valuetype Ticket[] rows, [1] valuetype Ticket& row)
        ldc.i4.2
        newarr Ticket
        stloc.0

        ldloc.0
        ldc.i4.1
        readonly.
        ldelema Ticket
        stloc.1

        ldloc.0
        ldc.i4.1
        ldelema Ticket
        ldc.i4.s 43
        conv.i8
        stfld int64 Ticket::Cost

        ldloc.1
        ldfld int64 Ticket::Cost
        ldc.i4.s 43
        conv.i8
        ceq
        ldc.i4.1
        xor
        ret
    }
}
