// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A) }
.assembly ClassReceivers {}
.module ClassReceivers.dll

.class interface public abstract IOperation
{
    .method public static virtual void M<T>() cil managed { ret }
}

.class interface public abstract ILeft implements IOperation
{
    .method private static void M<T>() cil managed
    {
        .override IOperation::M
        ret
    }
}

.class interface public abstract IRight implements IOperation
{
    .method private static void M<T>() cil managed
    {
        .override IOperation::M
        ret
    }
}

.class interface public abstract IReabstract implements IOperation
{
    .method private final static virtual abstract void M<T>() cil managed
    {
        .override IOperation::M
    }
}

// C# requires both classes to provide an implementation.
.class public sealed DiamondClass extends [System.Runtime]System.Object implements ILeft, IRight {}
.class public sealed ReabstractClass extends [System.Runtime]System.Object implements IReabstract {}
