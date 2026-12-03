// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using TestLibrary;
using Xunit;

public class Runtime_138604
{
    private static bool s_simpleInitialized;
    private static bool s_dereferenceInitialized;
    private static bool s_simpleValueInitialized;
    private static bool s_dereferenceValueInitialized;
    private static bool s_isinstValueInitialized;
    private static bool s_simpleCtorInitialized;
    private static bool s_dereferenceCtorInitialized;
    private static bool s_constrainedValueInitialized;

    private delegate int RefInvoke<T>(ref T value);

    private interface ISimple
    {
        static ISimple() => s_simpleInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Get() => 42;
    }

    private interface IDereference
    {
        static IDereference() => s_dereferenceInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Get() => Count();

        int Count();
    }

    private interface IValueGet
    {
        int Get();
    }

    private sealed class Implementation : ISimple, IDereference
    {
        public int Count() => 42;
    }

    private struct SimpleValue
    {
        static SimpleValue() => s_simpleValueInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => 42;
    }

    private struct DereferenceValue
    {
        public int Field;

        static DereferenceValue() => s_dereferenceValueInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => Field;
    }

    private struct IsinstBoxedValue : IValueGet
    {
        static IsinstBoxedValue() => s_isinstValueInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => 42;
    }

    private struct ConstrainedValue : IValueGet
    {
        static ConstrainedValue() => s_constrainedValueInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => 42;
    }

    private sealed class SimpleCtorRefType
    {
        static SimpleCtorRefType() => s_simpleCtorInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SimpleCtorRefType()
        {
        }
    }

    private sealed class DereferenceCtorRefType
    {
        public int Field;

        static DereferenceCtorRefType() => s_dereferenceCtorInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DereferenceCtorRefType(int value) => Field = value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InvokeSimple(ISimple receiver) => receiver.Get();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InvokeDereference(IDereference receiver) => receiver.Get();

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Throws<NullReferenceException>(() => InvokeSimple(null));
        Assert.False(s_simpleInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeDereference(null));
        Assert.False(s_dereferenceInitialized);

        Implementation implementation = new();

        Assert.Equal(42, InvokeSimple(implementation));
        Assert.True(s_simpleInitialized);

        Assert.Equal(42, InvokeDereference(implementation));
        Assert.True(s_dereferenceInitialized);
    }

    [ConditionalFact(typeof(Utilities), nameof(Utilities.IsReflectionEmitSupported))]
    public static void TestNonInterfaceInitClassCallvirtOrdering()
    {
        RefInvoke<SimpleValue> invokeSimpleValue = CreateValueCallvirt<SimpleValue>(nameof(SimpleValue.Get));
        Assert.Throws<NullReferenceException>(() => invokeSimpleValue(ref Unsafe.NullRef<SimpleValue>()));
        Assert.False(s_simpleValueInitialized);
        SimpleValue simpleValue = default;
        Assert.Equal(42, invokeSimpleValue(ref simpleValue));
        Assert.True(s_simpleValueInitialized);

        RefInvoke<DereferenceValue> invokeDereferenceValue = CreateValueCallvirt<DereferenceValue>(nameof(DereferenceValue.Get));
        Assert.Throws<NullReferenceException>(() => invokeDereferenceValue(ref Unsafe.NullRef<DereferenceValue>()));
        Assert.False(s_dereferenceValueInitialized);
        DereferenceValue dereferenceValue = new() { Field = 42 };
        Assert.Equal(42, invokeDereferenceValue(ref dereferenceValue));
        Assert.True(s_dereferenceValueInitialized);

        Func<object, int> invokeIsinstValue = CreateIsinstValueCallvirt();
        Assert.Throws<NullReferenceException>(() => invokeIsinstValue(null));
        Assert.False(s_isinstValueInitialized);
        Assert.Equal(42, invokeIsinstValue(new IsinstBoxedValue()));
        Assert.True(s_isinstValueInitialized);

        Action<SimpleCtorRefType> invokeSimpleCtor = CreateCallvirtCtor<SimpleCtorRefType>(Type.EmptyTypes);
        Assert.Throws<NullReferenceException>(() => invokeSimpleCtor(null));
        Assert.False(s_simpleCtorInitialized);
        invokeSimpleCtor(new SimpleCtorRefType());
        Assert.True(s_simpleCtorInitialized);

        Action<DereferenceCtorRefType, int> invokeDereferenceCtor = CreateCallvirtIntCtor<DereferenceCtorRefType>();
        Assert.Throws<NullReferenceException>(() => invokeDereferenceCtor(null, 42));
        Assert.False(s_dereferenceCtorInitialized);
        DereferenceCtorRefType instance = new(0);
        invokeDereferenceCtor(instance, 42);
        Assert.Equal(42, instance.Field);
        Assert.True(s_dereferenceCtorInitialized);

        RefInvoke<ConstrainedValue> invokeConstrainedValue = CreateConstrainedValueCallvirt();
        Assert.Equal(42, invokeConstrainedValue(ref Unsafe.NullRef<ConstrainedValue>()));
        Assert.True(s_constrainedValueInitialized);
    }

    private static RefInvoke<T> CreateValueCallvirt<T>(string methodName) where T : struct
    {
        MethodInfo target = typeof(T).GetMethod(methodName)!;
        DynamicMethod method = new("Callvirt_" + typeof(T).Name, typeof(int), new[] { typeof(T).MakeByRefType() }, typeof(Runtime_138604).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, target);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<RefInvoke<T>>();
    }

    private static Func<object, int> CreateIsinstValueCallvirt()
    {
        MethodInfo target = typeof(IValueGet).GetMethod(nameof(IValueGet.Get))!;
        DynamicMethod method = new("Callvirt_IsinstValue", typeof(int), new[] { typeof(object) }, typeof(Runtime_138604).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Isinst, typeof(IsinstBoxedValue));
        il.Emit(OpCodes.Callvirt, target);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Func<object, int>>();
    }

    private static Action<T> CreateCallvirtCtor<T>(Type[] parameterTypes)
    {
        ConstructorInfo ctor = typeof(T).GetConstructor(parameterTypes)!;
        DynamicMethod method = new("Callvirt_Ctor_" + typeof(T).Name, typeof(void), new[] { typeof(T) }, typeof(Runtime_138604).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, ctor);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Action<T>>();
    }

    private static Action<T, int> CreateCallvirtIntCtor<T>()
    {
        ConstructorInfo ctor = typeof(T).GetConstructor(new[] { typeof(int) })!;
        DynamicMethod method = new("Callvirt_IntCtor_" + typeof(T).Name, typeof(void), new[] { typeof(T), typeof(int) }, typeof(Runtime_138604).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, ctor);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Action<T, int>>();
    }

    private static RefInvoke<ConstrainedValue> CreateConstrainedValueCallvirt()
    {
        MethodInfo target = typeof(IValueGet).GetMethod(nameof(IValueGet.Get))!;
        DynamicMethod method = new("Callvirt_ConstrainedValue", typeof(int), new[] { typeof(ConstrainedValue).MakeByRefType() }, typeof(Runtime_138604).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Constrained, typeof(ConstrainedValue));
        il.Emit(OpCodes.Callvirt, target);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<RefInvoke<ConstrainedValue>>();
    }
}
