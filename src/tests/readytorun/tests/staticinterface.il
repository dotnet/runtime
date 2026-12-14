// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// The implementation stays in this version bubble. The constraint in test.dll
// changes which instantiation of IDefaultOwner supplies it.
.class interface public abstract IOwner
{
  .method public static virtual abstract class [mscorlib]System.Type GetOwner() cil managed {}
}

.class interface public abstract IDefaultOwner`1<T> implements IOwner
{
  .method private static class [mscorlib]System.Type GetOwner() cil managed aggressiveinlining
  {
    .override method class [mscorlib]System.Type IOwner::GetOwner()
    ldtoken !T
    call class [mscorlib]System.Type [mscorlib]System.Type::GetTypeFromHandle(valuetype [mscorlib]System.RuntimeTypeHandle)
    ret
  }
}

.class public abstract sealed StaticInterfaceCalls extends [mscorlib]System.Object
{
  .method public static class [mscorlib]System.Type ReadOwner() cil managed noinlining
  {
    constrained. [test]StaticOwner
    call class [mscorlib]System.Type IOwner::GetOwner()
    ret
  }
}
