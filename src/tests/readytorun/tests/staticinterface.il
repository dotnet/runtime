// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// V1 resolves the call through covariance. V2 adds an exact match in test.dll.
.class interface public abstract IDefaultOwner`1<+ T>
{
  .method public static virtual class [mscorlib]System.Type GetOwner() cil managed aggressiveinlining
  {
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
    call class [mscorlib]System.Type class IDefaultOwner`1<object>::GetOwner()
    ret
  }
}
