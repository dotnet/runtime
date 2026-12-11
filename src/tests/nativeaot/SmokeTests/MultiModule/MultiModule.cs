// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

public class ReflectionTest
{
    const int Pass = 100;
    const int Fail = -1;

    public static int Main()
    {
        if (TestStaticBases() == Fail)
            return Fail;

        if (TestSharedGenerics() == Fail)
            return Fail;

        if (TestGenericTLS() == Fail)
            return Fail;

        if (TestInjectedEnumMethods() == Fail)
            return Fail;

        if (!TestStaticDefaultInterfaceContext.Run())
            return Fail;

        return Pass;
    }
    
    public static int TestStaticBases()
    {
        Console.WriteLine("Testing static bases in library code are available..");
        MultiModuleLibrary.ReturnValue = 50;
        MultiModuleLibrary.ThreadStaticInt = 50;
        
        MultiModuleLibrary.StaticString = MultiModuleLibrary.ReturnValue.ToString() + MultiModuleLibrary.ThreadStaticInt.ToString();
        if (MultiModuleLibrary.StaticString != "5050")
            return Fail;
        
        if (MultiModuleLibrary.ReturnValue + MultiModuleLibrary.ThreadStaticInt != 100)
            return Fail;
        
        return Pass;
    }

    public static int TestSharedGenerics()
    {
        Console.WriteLine("Testing generic dictionaries can be folded properly..");

        // Use a generic dictionary that also exists in the library
        if (!MultiModuleLibrary.GenericClass<string>.IsT("Hello"))
            return Fail;
        if (!MultiModuleLibrary.GenericClass<string>.IsMdArrayOfT(new string[0, 0]))
            return Fail;

        if (!MultiModuleLibrary.GenericClass<MultiModuleLibrary.GenericStruct<string>>.IsArrayOfT(new MultiModuleLibrary.GenericStruct<string>[0]))
            return Fail;
        if (!MultiModuleLibrary.GenericClass<MultiModuleLibrary.GenericStruct<string>>.IsT(new MultiModuleLibrary.GenericStruct<string>()))
            return Fail;

        if (!MultiModuleLibrary.MethodThatUsesGenerics())
            return Fail;

        return Pass;
    }

    public static int TestGenericTLS()
    {
        Console.WriteLine("Testing thread statics on generic types shared between modules are shared properly..");

        if (!MultiModuleLibrary.MethodThatUsesGenericWithTLS())
            return Fail;

        MultiModuleLibrary.GenericClassWithTLS<int>.ThreadStaticInt += 1;
        if (MultiModuleLibrary.GenericClassWithTLS<int>.ThreadStaticInt != 2)
            return Fail;

        return Pass;
    }

    public static int TestInjectedEnumMethods()
    {
        Console.WriteLine("Testing context-injected methods on enums..");
        if (!MultiModuleLibrary.MyEnum.One.Equals(MultiModuleLibrary.MyEnum.One))
            return Fail;

        return Pass;
    }
}

internal static class TestStaticDefaultInterfaceContext
{
    private interface IOperation { static abstract Type Owner(); }
    private interface IUnused { }
    private interface IDefault<T> : IOperation
    {
        static Type IOperation.Owner() => typeof(T);
    }
    private interface ITarget<A, B> : IUnused, IDefault<B> { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Call<T>() where T : class, IOperation => T.Owner();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Callback<T>() where T : class, IOperation => ((Func<Type>)T.Owner)();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Check<A, B>() where A : class where B : class =>
        Call<ITarget<A, B>>() == typeof(B) && Callback<ITarget<A, B>>() == typeof(B);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Hide(Type type) => type;

    public static bool Run()
    {
        if (!Check<object, string>() || !Check<string, object>())
            return false;

        // The sealed vtable encodes the provider's interface-map index. Keep the
        // preceding interfaces even when their methods are never called.
        return Hide(typeof(ITarget<object, string>)).GetInterfaces().Length == 3;
    }
}
