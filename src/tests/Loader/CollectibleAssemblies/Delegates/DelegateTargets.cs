// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public interface IHasName
{
    static abstract string Name();
}

public static class Holder<T>
{
    public static string Name() => "Holder:" + typeof(T).Name;
}

public static class Util
{
    public static string Name<T>() => "Util:" + typeof(T).Name;

    public static string Describe<T>(this string prefix) => prefix + typeof(T).Name;
}

public class InstanceUtil
{
    public string Name<T>() => "Inst:" + typeof(T).Name;

    public virtual string VirtualName<T>() => "Virtual:" + typeof(T).Name;

    public T Default<T>() => default;
}

public class GenericInstance<T>
{
    public virtual string VirtualName() => "GenericVirtual:" + typeof(T).Name;
}

public struct GenericValue<T>
{
    public readonly string Name() => "GenericValue:" + typeof(T).Name;
}

// Creates delegates from shared generic code. When T is a reference type, the exact delegate type
// or target may only be known at run time.
public static class Factories
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> OpenStaticInGenericType<T>() => Holder<T>.Name;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> OpenGenericStaticMethod<T>() => Util.Name<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedGenericStaticMethod<T>(string prefix) => prefix.Describe<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> StaticVirtualMethod<T>() where T : IHasName => T.Name;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<T> GenericDelegateType<T>() => new InstanceUtil().Default<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedGenericInstanceMethod<T>(InstanceUtil target) => target.Name<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedGenericVirtualMethod<T>(InstanceUtil target) => target.VirtualName<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedVirtualMethodOnGenericType<T>(GenericInstance<T> target) => target.VirtualName;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Func<string> ClosedValueTypeMethod<T>(GenericValue<T> target) => target.Name;
}
