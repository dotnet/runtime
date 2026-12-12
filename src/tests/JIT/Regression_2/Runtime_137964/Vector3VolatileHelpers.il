// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly extern System.Numerics.Vectors { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly Vector3VolatileHelpers { }

.class public abstract sealed Vector3VolatileHelpers extends [System.Runtime]System.Object
{
    .method public hidebysig static valuetype [System.Numerics.Vectors]System.Numerics.Vector3
        Load(valuetype [System.Numerics.Vectors]System.Numerics.Vector3& source) cil managed aggressiveinlining
    {
        ldarg.0
        volatile.
        ldobj [System.Numerics.Vectors]System.Numerics.Vector3
        ret
    }

    .method public hidebysig static void
        Store(valuetype [System.Numerics.Vectors]System.Numerics.Vector3& destination,
              valuetype [System.Numerics.Vectors]System.Numerics.Vector3 'value') cil managed aggressiveinlining
    {
        ldarg.0
        ldarg.1
        volatile.
        stobj [System.Numerics.Vectors]System.Numerics.Vector3
        ret
    }
}
