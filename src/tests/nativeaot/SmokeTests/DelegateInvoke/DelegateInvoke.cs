// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// The Invoke method of delegate types is only made reflectable if something in the program needs it.
// The pattern being tested must be the only one in this test.
class Program
{
    static int Main()
    {
#if GETTYPE_ON_DELEGATE
        Delegate del = GetDelegate();
        MethodInfo invokeMethod = del.GetType().GetMethod("Invoke");
        if ((int)invokeMethod.Invoke(del, [41]) != 42)
            throw new Exception("GetType");
#elif CREATEDELEGATE_UNKNOWN_TYPE
        IncrementDelegate del = (IncrementDelegate)typeof(Program).GetMethod(nameof(Increment)).CreateDelegate(GetDelegateType());
        if (del(41) != 42)
            throw new Exception("CreateDelegate");
#elif CREATEDELEGATE_METHOD_GROUP
        Func<Type, Delegate> createDelegate = typeof(Program).GetMethod(nameof(Increment)).CreateDelegate;
        IncrementDelegate del = (IncrementDelegate)createDelegate(GetDelegateType());
        if (del(41) != 42)
            throw new Exception("CreateDelegate");
#elif CREATEDELEGATE_FUNCTION_POINTER
        IncrementDelegate del = (IncrementDelegate)CreateDelegate(GetDelegateType(), typeof(Program).GetMethod(nameof(Increment)));
        if (del(41) != 42)
            throw new Exception("CreateDelegate");
#elif FUNCTION_POINTER
        IncrementDelegate del = Marshal.GetDelegateForFunctionPointer<IncrementDelegate>(GetFunctionPointer());
        if (del(41) != 42 || del.Method.Name != "Invoke")
            throw new Exception("FunctionPointer");
#else
        Delegate del = GetDelegate();
        if ((int)del.DynamicInvoke(41) != 42)
            throw new Exception("DynamicInvoke");
#endif

        return 100;
    }

    public static int Increment(int value) => value + 1;

#if CREATEDELEGATE_FUNCTION_POINTER
    static unsafe Delegate CreateDelegate(Type type, MethodInfo method)
    {
        delegate*<Type, MethodInfo, Delegate> createDelegate = &Delegate.CreateDelegate;
        return createDelegate(type, method);
    }
#endif

#if FUNCTION_POINTER
    [UnmanagedCallersOnly]
    static int IncrementUnmanaged(int value) => value + 1;

    static unsafe IntPtr GetFunctionPointer() => (IntPtr)(delegate* unmanaged<int, int>)&IncrementUnmanaged;
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Delegate GetDelegate() => new IncrementDelegate(value => value + 1);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Type GetDelegateType() => typeof(IncrementDelegate);
}

delegate int IncrementDelegate(int value);
