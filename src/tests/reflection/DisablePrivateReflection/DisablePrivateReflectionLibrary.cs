// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading.Tasks;

#pragma warning disable CS0169, CS0414, CS0649, CS0067, IDE0051, IDE0052

[assembly: DisablePrivateReflection]
[assembly: InternalsVisibleTo("DisablePrivateReflection")]
[assembly: InternalsVisibleTo("TrimmingBehaviors")]
[assembly: TypeMap<PrivateReflectionUniverse>("Private", typeof(PrivateClass), typeof(PrivateClass))]

public sealed class PrivateReflectionUniverse;

[AttributeUsage(AttributeTargets.All)]
public sealed class MarkerAttribute : Attribute;

[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public sealed class GenericMarkerAttribute<T> : Attribute;

[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public sealed class TypeMarkerAttribute(Type type) : Attribute
{
    public Type Type { get; } = type;

    public Type Other { get; set; }

    private static int Helper() => 1;
}

[AttributeUsage(AttributeTargets.All)]
internal sealed class PrivateMarkerAttribute : Attribute;

[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
internal sealed class PrivateValueAttribute(int value) : Attribute
{
    public int Value = value;
}

[AttributeUsage(AttributeTargets.All)]
public sealed class InternalConstructorAttribute : Attribute
{
    internal InternalConstructorAttribute() { }
}

// Its fields are not available to reflection, but they define when two attributes are equal
[AttributeUsage(AttributeTargets.All)]
public sealed class StateAttribute(int state, string text) : Attribute
{
    private readonly int _state = state;
    private readonly string _text = text;
}

// The compiler embeds attributes like this one in the assemblies that use them, to describe their public surface, so they are not hidden
namespace Microsoft.CodeAnalysis
{
    [Embedded]
    internal sealed class EmbeddedAttribute : Attribute;
}

[Microsoft.CodeAnalysis.Embedded]
internal sealed class EmbeddedType
{
    public int PublicField;
    internal int InternalMethod() => 1;
}

internal static class PrivateContainer
{
    [AttributeUsage(AttributeTargets.All)]
    public sealed class NestedMarkerAttribute : Attribute;

    public delegate int NestedCallback(int value);
}

public interface IPublicInterface;

public class PublicClass : IPublicInterface
{
    private int _privateField = 1;
    public int PublicField = 2;

    private static int PrivateMethod() => 3;

    [Marker]
    public static int PublicMethod() => PrivateMethod();

    // The attributes of an attribute class that is not reflectable are not available, wherever it is declared. Neither are the ones whose
    // constructor is not public.
    [PrivateMarker]
    public void PrivateMarked() { }

    [PrivateContainer.NestedMarker]
    public void NestedMarked() { }

    [InternalConstructor]
    public void InternalConstructorMarked() { }

    public class PublicNested { }
    internal class InternalNested { }
    private class PrivateNested { }

    internal static Type PrivateNestedType => typeof(PrivateNested);
}

public interface IMemberInterface
{
    void Explicit();
    int Implicit();
}

// A public type with members of every accessibility: only the public ones are available to reflection
public class PublicMembers : IMemberInterface
{
    public int PublicField;
    internal int InternalField;
    protected int ProtectedField;
    protected internal int ProtectedInternalField;
    private protected int PrivateProtectedField;
    private int _privateField = 5;
    public static int PublicStaticField;
    internal static int InternalStaticField;
    private static int s_privateStaticField = 6;
    public const int PublicConstant = 1;
    internal const int InternalConstant = 2;

    public PublicMembers() { }
    internal PublicMembers(int value) { _privateField = value; }
    private PublicMembers(string value) { _privateField = value.Length; }
    protected PublicMembers(long value) { }

    public int PublicMethod() => 1;
    internal int InternalMethod() => 2;
    protected int ProtectedMethod() => 3;
    protected internal int ProtectedInternalMethod() => 4;
    private protected int PrivateProtectedMethod() => 5;
    private int PrivateMethod() => 6;
    public static int PublicStaticMethod() => 7;
    internal static int InternalStaticMethod() => 8;
    private static int PrivateStaticMethod() => 9;
    public virtual int PublicVirtualMethod() => 10;
    internal virtual int InternalVirtualMethod() => 11;
    protected virtual int ProtectedVirtualMethod() => 12;
    internal T InternalGenericMethod<T>(T value) => value;
    void IMemberInterface.Explicit() { }
    public int Implicit() => 13;

    public int PublicProperty { get; set; }
    public int PublicWithPrivateSetter { get; private set; }
    public int PublicWithInternalSetter { get; internal set; }
    internal int InternalProperty { get; set; }
    private int PrivateProperty { get; set; }
    protected int ProtectedProperty { get; set; }
    public int this[int index] => index;
    internal int this[string name] => name.Length;

    public event Action PublicEvent;
    internal event Action InternalEvent;
    private event Action PrivateEvent;

    public class PublicNestedType;
    internal class InternalNestedType;
}

public class PublicWithPrivateConstructor
{
    private PublicWithPrivateConstructor() { }
}

public struct PublicStructWithPrivateFields
{
    private int _a;
    private string _s;

    public PublicStructWithPrivateFields(int a, string s)
    {
        _a = a;
        _s = s;
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct PublicBlittableWithPrivateFields
{
    private int _a;
    private int _b;
}

// Generic methods that are hidden from reflection but that the runtime has to know about: a virtual one is identified by its metadata
// in the type loader, and the handle of the others is used in shared generic code
public class PublicWithHiddenGenericVirtualMethod
{
    internal virtual T Get<T>(T value) => default!;
}

internal class PrivateOverridesHiddenGenericVirtualMethod : PublicWithHiddenGenericVirtualMethod
{
    internal override T Get<T>(T value) => value;
}

public class PublicWithHiddenGenericMethod
{
    internal static T Echo<T>(T value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static T CallEcho<T>(T value) => Echo(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object ExpressionOverEcho<T>() where T : class
    {
        System.Linq.Expressions.Expression<Func<T, T>> expression = value => Echo(value);
        return expression;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MethodInfo DelegateMethodOfEcho<T>() where T : class
    {
        Func<T, T> echo = Echo;
        return echo.Method;
    }
}

// Types with members that only [UnsafeAccessor] can get to
internal class PrivateWithSecrets
{
    private int _secret = 11;
    private static int s_secret = 12;

    public PrivateWithSecrets() { }
    private PrivateWithSecrets(int secret) { _secret = secret; }

    private int Secret() => _secret;
    private static int StaticSecret() => s_secret;
    private T GenericSecret<T>(T value) => value;
}

public class PublicWithSecrets
{
    private int _secret = 21;
    private static int s_secret = 22;

    private int Secret() => _secret;
    internal T GenericSecret<T>(T value) => value;
}

public class PublicDerivedMembers : PublicMembers;

public static class UnsafeAccessors
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
    private static extern int Secret(PublicWithSecrets instance);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "s_secret")]
    private static extern ref int StaticSecretField(PublicWithSecrets instance);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GenericSecret")]
    private static extern T GenericSecret<T>(PublicWithSecrets instance, T value);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
    private static extern int Secret(PrivateWithSecrets instance);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "StaticSecret")]
    private static extern int StaticSecret(PrivateWithSecrets instance);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_secret")]
    private static extern ref int SecretField(PrivateWithSecrets instance);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern PrivateWithSecrets CreatePrivateWithSecret(int secret);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GenericSecret")]
    private static extern T GenericSecret<T>(PrivateWithSecrets instance, T value);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
    private static extern int SecretByName([UnsafeAccessorType("PrivateWithSecrets")] object instance);

    // A generic accessor that is called from shared code, so the runtime needs to know about the method
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T CallGenericSecret<T>(PrivateWithSecrets instance, T value) => GenericSecret(instance, value);

    public static void Check()
    {
        PublicWithSecrets publicInstance = new();
        DisablePrivateReflectionTests.Check(Secret(publicInstance) == 21 && StaticSecretField(publicInstance) == 22 && GenericSecret(publicInstance, 5) == 5, "UnsafeAccessor members of a public type");

        PrivateWithSecrets privateInstance = new();
        DisablePrivateReflectionTests.Check(Secret(privateInstance) == 11 && StaticSecret(privateInstance) == 12 && Secret(CreatePrivateWithSecret(14)) == 14, "UnsafeAccessor members of a private type");
        SecretField(privateInstance) = 13;
        DisablePrivateReflectionTests.Check(Secret(privateInstance) == 13 && SecretByName(privateInstance) == 13, "UnsafeAccessor field and name of a private type");
        DisablePrivateReflectionTests.Check(GenericSecret(privateInstance, 5) == 5 && CallGenericSecret(privateInstance, "a") == "a" && CallGenericSecret(privateInstance, new object()) is not null,
            "UnsafeAccessor generic method of a private type");
    }
}

public class PublicGeneric<T> where T : class;

internal static class PrivateThrower
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Throw(PrivateClass value, int count) => throw new InvalidOperationException("private");

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ThrowPrivateException() => throw new PrivateException();
}

internal sealed class PrivateException : Exception;

internal static class PrivateDiagnostics
{
    public static void Nop() { }

    public static Action GetLambda() => () => { };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Action GetThrowingLambda() => () => throw new InvalidOperationException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task ThrowAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task ThrowGenericAsync<T>(T value)
    {
        await Task.Yield();
        throw new InvalidOperationException(value?.ToString());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static DiagnosticMethodInfo GetCurrentMethodInfo() => DiagnosticMethodInfo.Create(new StackTrace().GetFrame(0));

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MethodBase GetCurrentMethod() => MethodBase.GetCurrentMethod();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MethodBase GetCurrentFrameMethod() => new StackTrace().GetFrame(0)?.GetMethod();
}

public class PublicThrower
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int PrivateThrow(string text) => throw new InvalidOperationException(text);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CallPrivate() => PrivateThrow("a");

    internal static async Task PrivateAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException();
    }

    public static Task CallAsync() => PrivateAsync();
}

internal sealed class InternalTypeArgument;

// The attributes take the name of an internal type as a string, so they work with a type that is not available to reflection
[DebuggerTypeProxy(typeof(InternalTypeArgument))]
[DebuggerVisualizer(typeof(InternalTypeArgument))]
[DebuggerDisplay("Display", Target = typeof(InternalTypeArgument))]
[TypeConverter(typeof(InternalTypeArgument))]
[Editor(typeof(InternalTypeArgument), typeof(InternalTypeArgument))]
public class PublicWithInternalTypeArguments;

public class PublicOuter
{
    public class PublicMiddle
    {
        public class PublicInner { }
    }

    internal class InternalMiddle
    {
        public class PublicInner { }
    }
}

internal static class PrivateStatic
{
    internal static int Counter;
    internal static void Hit() => Counter++;
    internal static void GenericHit<T>(T value) => Counter++;
}

internal interface IPrivateInterface;

internal class PrivateClass : IPrivateInterface
{
    public int Value = 42;
    public PrivateClass() { }
    public override int GetHashCode() => Value;
}

internal struct PrivateStruct
{
    public int Value;
}

internal abstract class PrivateAbstractClass;

internal class PrivateFromAbstract : PrivateAbstractClass;

internal sealed class PrivateSealedClass;

internal ref struct PrivateRefStruct
{
    public int Value;
}

// Nested types of different accessibility and kinds, hidden because the type that contains them is
internal class PrivateNestedKinds
{
    private class NestedPrivate;
    protected class NestedFamily;
    private protected class NestedFamAndAssembly;
    protected internal class NestedFamOrAssembly;
    private abstract class NestedAbstract;
    private sealed class NestedSealed;
    private static class NestedStatic;
    public struct NestedStruct;
    protected interface INestedInterface;

    public static (Type Type, string Shape)[] All =>
    [
        (typeof(NestedPrivate), "class"), (typeof(NestedFamily), "class"), (typeof(NestedFamAndAssembly), "class"), (typeof(NestedFamOrAssembly), "class"),
        (typeof(NestedAbstract), "class abstract"), (typeof(NestedSealed), "class sealed"), (typeof(NestedStatic), "class abstract sealed"),
        (typeof(NestedStruct), "struct sealed"), (typeof(INestedInterface), "interface abstract"),
    ];
}

[Marker]
public class PublicMarked;

internal class PrivateDerivedFromMarked : PublicMarked;

internal class PrivateMarkedBox<T> : PublicMarked;

internal interface IRunner
{
    static abstract void Run();
}

internal class PrivateRunner : IRunner
{
    public static void Run() => PrivateStatic.Hit();
}

internal static class UsesStaticAbstract
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Call<T>() where T : IRunner => T.Run();
}

public class PublicVirtualBase
{
    [Marker]
    public virtual int Method() => 1;
}

internal class PrivateVirtualMiddle : PublicVirtualBase
{
    public override int Method() => 2;
}

internal class PrivateWithNested
{
    public class PublicNestedInPrivate { public int Value = 7; }
}

internal class PrivateBase;

internal class PrivateDerived : PrivateBase;

// Types that NativeAOT needs the metadata of, which are hidden all the same
internal enum PrivateEnum { A, B }

[Flags]
internal enum PrivateFlags { None = 0, X = 1, Y = 2, Z = 4 }

internal delegate int PrivateCallback(int value);

internal delegate T PrivateGenericCallback<T>(T value);

internal class PrivateGeneric<T> { public T Value; }

internal sealed class PrivateAttributeWithNestedGeneric : Attribute
{
    public class Nested<T>;
}

internal class PrivateWithNestedEnum
{
    public enum Mode { On, Off }
}

internal class PrivateWithGenericVirtualMethod
{
    public virtual T Get<T>(T value) => value;
}

internal class PrivateWithClosure
{
    public static Type GetClosureType<T>(T value)
    {
        Func<T> closure = () => value;
        return closure.Target.GetType();
    }
}

internal interface IDynamicTarget { int Get(); }

internal sealed class PrivateMarshaler : ICustomMarshaler
{
    private static ICustomMarshaler GetInstance(string cookie) => new PrivateMarshaler();

    public IntPtr MarshalManagedToNative(object managedObj) => (IntPtr)(int)managedObj;
    public object MarshalNativeToManaged(IntPtr pNativeData) => (int)pNativeData;
    public void CleanUpNativeData(IntPtr pNativeData) { }
    public void CleanUpManagedData(object managedObj) { }
    public int GetNativeDataSize() => -1;
}

public delegate int MarshaledDelegate([MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(PrivateMarshaler))] object value);

// Attributes that mention private types as arguments (a generic argument, typeof, a nested generic argument, an array)
[GenericMarker<PrivateClass>]
[GenericMarker<PrivateStruct>]
[GenericMarker<List<PrivateClass>>]
[GenericMarker<PrivateClass[]>]
[TypeMarker(typeof(PrivateClass))]
[TypeMarker(typeof(PrivateStruct))]
[TypeMarker(typeof(List<PrivateClass>))]
[TypeMarker(typeof(PrivateClass[]))]
public class PublicWithPrivateArguments;

// The attributes of a private type are not available, whatever they are
[Marker]
[GenericMarker<PrivateClass>]
[TypeMarker(typeof(PrivateClass))]
internal class PrivateWithAttributes;

// Nothing but the attributes of a member mention these types, so they only have a MethodTable because the attributes mention them
internal sealed class PrivateOnlyInGenericArgument;
internal sealed class PrivateOnlyInTypeof;

public class PublicWithAttributedMember
{
    [GenericMarker<PrivateOnlyInGenericArgument>]
    [GenericMarker<PrivateWithGenericNested.Box<long>>]
    [TypeMarker(typeof(PrivateOnlyInTypeof), Other = typeof(PrivateWithGenericNested.Box<>))]
    public void Method() { }
}

// An attribute that sets a member that is not available to reflection is not available either. A C# attribute can't set such a
// member (the setter is not public), but one written in IL can.
[AttributeUsage(AttributeTargets.All)]
public class SettableAttribute : Attribute
{
    public int Value { get; internal set; }
    internal int InternalField;
}

// A generic type nested in a private type is private too (like the closures that the compiler generates)
internal class PrivateWithGenericNested
{
    public class Box<T> { public T Value; }
    public abstract class AbstractBox<T>;
    public sealed class SealedBox<T>;
}

internal sealed unsafe class PrivateExposedDetails : IComExposedClass
{
    public static ComWrappers.ComInterfaceEntry* GetComInterfaceEntries(out int count)
    {
        count = 7;
        return null;
    }
}

// The shape that the COM source generators use: a generic attribute of the runtime libraries over a private type, on a public type
[ComExposedClass<PrivateExposedDetails>]
public class PublicComClass;

[DynamicInterfaceCastableImplementation]
internal interface IPrivateDynamicImpl : IDynamicTarget
{
    int IDynamicTarget.Get() => 42;
}

internal sealed class DynamicCastable : IDynamicInterfaceCastable
{
    public bool IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented) => interfaceType.Equals(typeof(IDynamicTarget).TypeHandle);
    public RuntimeTypeHandle GetInterfaceImplementation(RuntimeTypeHandle interfaceType) => typeof(IPrivateDynamicImpl).TypeHandle;
}

public static class DisablePrivateReflectionTests
{
    private const BindingFlags AllDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object Make(object o) => o;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Hide(Type t) => t;

    internal static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    internal static void Expect<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new Exception(message + " did not throw " + typeof(TException).Name);
    }

    private static string GetMessage(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            return e.Message;
        }

        return null;
    }

    // What a type that is not available to reflection answers for its identity: the placeholder name, and the exceptions of what needs its metadata
    private static void CheckPlaceholder(Type type, string message)
    {
        Check(type.Name.StartsWith("<PrivateType 0x", StringComparison.Ordinal) && type.Name.Length == 24 && type.Name.EndsWith('>'), message + ": Name");
        Check(type.FullName == type.Name && type.ToString() == type.Name && type.AssemblyQualifiedName == type.Name, message + ": FullName, ToString and AssemblyQualifiedName");
        Check(type.Namespace is null && type.DeclaringType is null && type.StructLayoutAttribute is null, message + ": Namespace, DeclaringType and StructLayoutAttribute");
        Expect<NotSupportedException>(() => _ = type.GUID, message + ": GUID");
        Expect<NotSupportedException>(() => _ = type.Assembly, message + ": Assembly");
        Expect<NotSupportedException>(() => _ = type.Module, message + ": Module");
        Expect<InvalidOperationException>(() => _ = type.MetadataToken, message + ": MetadataToken");
    }

    private static void CheckNoMembers(Type type, string message)
    {
        Check(type.GetMethods(AllDeclared).Length == 0 && type.GetConstructors(AllDeclared & ~BindingFlags.Static).Length == 0 && type.GetFields(AllDeclared).Length == 0 &&
            type.GetProperties(AllDeclared).Length == 0 && type.GetEvents(AllDeclared).Length == 0 && type.GetNestedTypes(AllDeclared).Length == 0, message + ": members");
        Check(type.GetCustomAttributes(inherit: false).Length == 0 && type.GetMethod("Missing", AllDeclared) is null, message + ": custom attributes and members by name");
    }

    private static void CheckHidden(Type type, string message)
    {
        CheckPlaceholder(type, message);
        CheckNoMembers(type, message);
        Check(!type.IsVisible && !type.IsPublic && type.IsNotPublic && !type.IsNestedPublic && !type.IsGenericParameter && type.MemberType == MemberTypes.TypeInfo, message + ": visibility");
    }

    // The kind of type, abstract and sealed of a hidden type are the real ones. NativeAOT does not keep the other attributes of its declaration
    // (the accessibility of a nested type, the layout, ...).
    private static string Describe(Type type)
    {
        string kind = type.IsInterface ? "interface" : type.IsByRefLike ? "refstruct" : type.IsValueType ? "struct" : "class";

        return kind + (type.IsAbstract ? " abstract" : "") + (type.IsSealed ? " sealed" : "");
    }

    // Every kind of hidden type is not named, not listed, not found by name, and has no members, on every runtime. The name is the one that the
    // assembly would find it with.
    private static void CheckHiddenKinds(Assembly assembly)
    {
        (Type Type, string Name, string Shape)[] kinds =
        [
            (typeof(PrivateClass), "PrivateClass", "class"),
            (typeof(PrivateAbstractClass), "PrivateAbstractClass", "class abstract"),
            (typeof(PrivateSealedClass), "PrivateSealedClass", "class sealed"),
            (typeof(PrivateStatic), "PrivateStatic", "class abstract sealed"),
            (typeof(IPrivateInterface), "IPrivateInterface", "interface abstract"),
            (typeof(PrivateStruct), "PrivateStruct", "struct sealed"),
            (typeof(PrivateRefStruct), "PrivateRefStruct", "refstruct sealed"),
            (typeof(PrivateEnum), "PrivateEnum", "struct sealed"),
            (typeof(PrivateFlags), "PrivateFlags", "struct sealed"),
            (typeof(PrivateCallback), "PrivateCallback", "class sealed"),
            (typeof(PrivateGenericCallback<int>), "PrivateGenericCallback`1", "class sealed"),
            (Hide(typeof(PrivateGenericCallback<>)), "PrivateGenericCallback`1", "class sealed"),
            (typeof(PrivateGeneric<int>), "PrivateGeneric`1", "class"),
            (Hide(typeof(PrivateGeneric<>)), "PrivateGeneric`1", "class"),
            (typeof(PrivateMarkerAttribute), "PrivateMarkerAttribute", "class sealed"),
            (typeof(PrivateAttributeWithNestedGeneric), "PrivateAttributeWithNestedGeneric", "class sealed"),
            (typeof(PrivateAttributeWithNestedGeneric.Nested<int>), "PrivateAttributeWithNestedGeneric+Nested`1", "class"),
            (typeof(PrivateWithNestedEnum), "PrivateWithNestedEnum", "class"),
            (typeof(PrivateWithNestedEnum.Mode), "PrivateWithNestedEnum+Mode", "struct sealed"),
            (typeof(PrivateWithGenericVirtualMethod), "PrivateWithGenericVirtualMethod", "class"),
            (typeof(PrivateContainer), "PrivateContainer", "class abstract sealed"),
            (typeof(PrivateContainer.NestedMarkerAttribute), "PrivateContainer+NestedMarkerAttribute", "class sealed"),
            (typeof(PrivateWithNested.PublicNestedInPrivate), "PrivateWithNested+PublicNestedInPrivate", "class"),
            (typeof(PublicClass.InternalNested), "PublicClass+InternalNested", "class"),
            (PublicClass.PrivateNestedType, "PublicClass+PrivateNested", "class"),
            (typeof(PublicOuter.InternalMiddle.PublicInner), "PublicOuter+InternalMiddle+PublicInner", "class"),
            (typeof(PrivateWithGenericNested.Box<int>), "PrivateWithGenericNested+Box`1", "class"),
            (typeof(PrivateWithGenericNested.AbstractBox<int>), "PrivateWithGenericNested+AbstractBox`1", "class abstract"),
            (Hide(typeof(PrivateWithGenericNested.SealedBox<>)), "PrivateWithGenericNested+SealedBox`1", "class sealed"),
            (PrivateWithClosure.GetClosureType(3), null, "class sealed"),
            .. PrivateNestedKinds.All.Select(k => (k.Type, (string)null, k.Shape)),
        ];

        Type[] allTypes = assembly.GetTypes();
        foreach ((Type type, string name, string shape) in kinds)
        {
            string message = "hidden type " + shape + " " + type.Name;
            Check(Describe(type) == shape, message + ": described as " + Describe(type));
            CheckHidden(type, message);
            Check(name is null || assembly.GetType(name) is null, message + ": GetType by name");
            Check(!allTypes.Contains(type), message + ": GetTypes");
        }

        Check(assembly.GetType("PublicClass") == typeof(PublicClass) && allTypes.Contains(typeof(PublicClass)) && allTypes.All(t => !t.Name.StartsWith("<PrivateType", StringComparison.Ordinal)) &&
            assembly.DefinedTypes.All(t => !t.Name.StartsWith("<PrivateType", StringComparison.Ordinal)), "public types are found and listed, hidden types are not");
        Check(assembly.GetType("PublicGeneric`1[[PrivateClass]]") is null && assembly.GetType("PrivateEnum[]") is null, "GetType by name of a constructed type over a hidden type");

        // Types that the compiler embeds describe the public surface, so they are reflectable, but only over their public members.
        Type embedded = typeof(EmbeddedType);
        Check(embedded.Name == "EmbeddedType" && !embedded.IsVisible && embedded.GetFields(AllDeclared).Length == 1 && embedded.GetMethod("InternalMethod", AllDeclared) is null &&
            Hide(typeof(Microsoft.CodeAnalysis.EmbeddedAttribute)).Name == "EmbeddedAttribute", "embedded types");

        // Public types are fully reflectable over their public members, and their nested types are the public ones.
        Type publicType = typeof(PublicClass);
        Type[] nested = publicType.GetNestedTypes(AllMembers);
        Check(publicType.Name == "PublicClass" && publicType.GetFields(AllDeclared).Length == 1 && publicType.GetMethod("PrivateMethod", AllMembers) is null &&
            nested.Length == 1 && nested[0] == typeof(PublicClass.PublicNested) && nested[0].FullName == "PublicClass+PublicNested" &&
            typeof(PublicOuter.PublicMiddle.PublicInner).FullName == "PublicOuter+PublicMiddle+PublicInner", "public types");
        Check(Assembly.GetExecutingAssembly() == assembly, "Assembly.GetExecutingAssembly");
    }

    // What the MethodTable of a hidden type answers, which is the same on every runtime
    private static void CheckMethodTableShape()
    {
        Check(typeof(PrivateClass).BaseType == typeof(object) && typeof(PrivateDerived).BaseType == typeof(PrivateBase) && typeof(PrivateStruct).BaseType == typeof(ValueType) &&
            typeof(PrivateEnum).BaseType == typeof(Enum) && typeof(PrivateCallback).BaseType == typeof(MulticastDelegate) && typeof(IPrivateInterface).BaseType is null, "base types");
        Check(typeof(PrivateClass).GetInterfaces().SequenceEqual([typeof(IPrivateInterface)]) && typeof(PrivateClass).GetInterface(nameof(IPrivateInterface)) is null &&
            typeof(PrivateClass).IsClass && typeof(PrivateStruct).IsValueType && typeof(IPrivateInterface).IsInterface && typeof(PrivateEnum).IsEnum && !typeof(PrivateClass).IsEnum, "kinds and interfaces");
        Check(typeof(object).IsAssignableFrom(typeof(PrivateClass)) && typeof(IPrivateInterface).IsAssignableFrom(typeof(PrivateClass)) && !typeof(PrivateClass).IsAssignableFrom(typeof(object)) &&
            typeof(PrivateBase).IsAssignableFrom(typeof(PrivateDerived)) && typeof(PrivateDerived).IsSubclassOf(typeof(PrivateBase)) && typeof(ValueType).IsAssignableFrom(typeof(PrivateStruct)), "IsAssignableFrom and IsSubclassOf");
        Check(typeof(PrivateClass).IsInstanceOfType(Make(new PrivateClass())) && !typeof(PrivateBase).IsInstanceOfType(Make(new PrivateClass())) && typeof(PrivateStruct).IsInstanceOfType(Make(new PrivateStruct())), "IsInstanceOfType");
        Expect<ArgumentException>(() => typeof(PrivateClass).GetEnumUnderlyingType(), "GetEnumUnderlyingType of a class");
        Check(typeof(PrivateEnum).GetEnumUnderlyingType() == typeof(int), "GetEnumUnderlyingType of a hidden enum");

        // An abstract class can't be allocated even if the program has a vtable for it (because of a class that derives from it).
        Check(Make(new PrivateFromAbstract()) is PrivateAbstractClass, "class that derives from an abstract hidden class");
        Expect<MemberAccessException>(() => RuntimeHelpers.GetUninitializedObject(Hide(typeof(PrivateAbstractClass))), "GetUninitializedObject of an abstract hidden class");
    }

    // A generic hidden type is the same for the instances and the definition on every runtime. Without metadata, a definition has no generic
    // parameters, base type or interfaces to return, and it is only assignable from itself.
    private static void CheckGenericShape()
    {
        Type boxInstance = typeof(PrivateWithGenericNested.Box<int>);
        Type boxOverPrivate = typeof(PrivateWithGenericNested.Box<PrivateClass>);
        Type markedInstance = typeof(PrivateMarkedBox<int>);
        Type boxDefinition = Hide(typeof(PrivateWithGenericNested.Box<>));
        Type markedDefinition = Hide(typeof(PrivateMarkedBox<>));

        foreach (Type definition in new[] { boxDefinition, markedDefinition })
        {
            Check(definition.IsTypeDefinition && definition.IsGenericTypeDefinition && !definition.IsConstructedGenericType && definition.GetGenericTypeDefinition() == definition &&
                definition.ContainsGenericParameters && definition.GenericTypeArguments.Length == 0, "shape of a hidden generic type definition");
            Expect<NotSupportedException>(() => definition.GetGenericArguments(), "GetGenericArguments of a hidden generic type definition");
            Expect<NotSupportedException>(() => definition.MakeGenericType(typeof(int), typeof(int)), "MakeGenericType of a hidden generic type definition");
            Expect<InvalidOperationException>(() => definition.MakeFunctionPointerType(null), "MakeFunctionPointerType of a hidden generic type definition");
            Check(definition.BaseType is null && definition.GetInterfaces().Length == 0 && definition.GetCustomAttributes(inherit: true).Length == 0 && !definition.IsDefined(typeof(MarkerAttribute), inherit: true), "base type and attributes of a hidden generic type definition");
            Check(definition.IsAssignableFrom(definition) && !definition.IsAssignableFrom(boxInstance) && !definition.IsInstanceOfType(Make(new PrivateWithGenericNested.Box<int>())), "assignability of a hidden generic type definition");
        }

        Check(boxInstance.IsConstructedGenericType && !boxInstance.IsTypeDefinition && boxInstance.GetGenericTypeDefinition() == boxDefinition && boxInstance.GetGenericArguments().SequenceEqual([typeof(int)]) &&
            !boxInstance.ContainsGenericParameters && boxOverPrivate.GetGenericArguments().SequenceEqual([Hide(typeof(PrivateClass))]), "shape of an instance of a hidden generic type");
        Expect<InvalidOperationException>(() => boxInstance.MakeGenericType(typeof(int)), "MakeGenericType of an instance of a hidden generic type");
        Check(boxInstance.BaseType == typeof(object) && typeof(object).IsAssignableFrom(boxInstance) && boxInstance.IsInstanceOfType(Make(new PrivateWithGenericNested.Box<int>())) &&
            !boxInstance.IsAssignableFrom(boxOverPrivate), "assignability of an instance of a hidden generic type");
        Check(boxInstance.MakeArrayType().GetElementType() == boxInstance && !boxInstance.MakePointerType().IsVisible, "constructed types over an instance of a hidden generic type");

        // The custom attributes of the public base class are inherited by the instances of a hidden generic type
        Check(markedInstance.BaseType == typeof(PublicMarked) && markedInstance.IsDefined(typeof(MarkerAttribute), inherit: true) && !markedInstance.IsDefined(typeof(MarkerAttribute), inherit: false) &&
            markedInstance.GetCustomAttributes(typeof(MarkerAttribute), inherit: true).Length == 1 && markedInstance.GetCustomAttributes(inherit: false).Length == 0 && !markedInstance.CustomAttributes.Any(),
            "inherited custom attributes of an instance of a hidden generic type");
        Check(typeof(PrivateDerivedFromMarked).GetCustomAttributes(typeof(MarkerAttribute), inherit: true).Length == 1, "inherited custom attribute of a hidden type");
        Expect<NotSupportedException>(() => typeof(List<>).MakeGenericType(boxDefinition), "MakeGenericType over a hidden generic type definition");
        Expect<MissingMethodException>(() => Activator.CreateInstance(boxInstance), "Activator on an instance of a hidden generic type");
    }

    // The placeholder name has the version resilient hash code of the type, so the same type has the same name on every runtime. The types that
    // contain a hidden type only replace it by its placeholder.
    private static void CheckPlaceholderNames()
    {
        Check(typeof(PrivateClass).Name == "<PrivateType 0xB05BD66C>" && typeof(PrivateStruct).Name == "<PrivateType 0xD9E3B436>" &&
            typeof(PublicClass.InternalNested).Name == "<PrivateType 0xDD36BC05>" && typeof(PrivateWithGenericNested.Box<int>).Name == "<PrivateType 0x2E8AD3A8>",
            "placeholder names: " + typeof(PrivateClass).Name + " " + typeof(PrivateStruct).Name + " " + typeof(PublicClass.InternalNested).Name + " " + typeof(PrivateWithGenericNested.Box<int>).Name);
        Check(typeof(PrivateWithGenericNested.Box<int>).Name != typeof(PrivateWithGenericNested.Box<string>).Name && typeof(PrivateClass).Name != typeof(PrivateStruct).Name, "placeholder names of different types differ");

        string name = typeof(PrivateClass).Name;
        string structName = typeof(PrivateStruct).Name;
        Type list = typeof(List<PrivateClass>);
        Check(list.Name == "List`1" && list.FullName == $"System.Collections.Generic.List`1[{name}]" && list.ToString() == list.FullName &&
            list.AssemblyQualifiedName.StartsWith($"System.Collections.Generic.List`1[{name}], System.Private.CoreLib", StringComparison.Ordinal), "name of a list of a hidden type: " + list.FullName);

        Type dictionary = typeof(Dictionary<PrivateClass, PrivateStruct[]>);
        Check(dictionary.FullName == $"System.Collections.Generic.Dictionary`2[{name},{structName}[]]" && dictionary.ToString() == dictionary.FullName, "name of a dictionary of hidden types: " + dictionary.FullName);

        Type privateClass = Hide(typeof(PrivateClass));
        (Type Type, string Suffix)[] constructed = [(privateClass.MakeArrayType(), "[]"), (privateClass.MakeArrayType(2), "[,]"), (privateClass.MakePointerType(), "*"), (privateClass.MakeByRefType(), "&")];
        foreach ((Type type, string suffix) in constructed)
        {
            Check(type.Name == name + suffix && type.FullName == type.Name && type.ToString() == type.Name && type.AssemblyQualifiedName == type.Name && type.Namespace is null, "name of a constructed type over a hidden type: " + type.Name);
            Expect<NotSupportedException>(() => _ = type.Assembly, "Assembly of a constructed type over a hidden type");
            CheckPlaceholder(type.GetElementType(), "element type of a constructed type over a hidden type");
        }

        // The messages of the runtime do not have the real names of the types
        string message = new PrivateException().Message;
        Check(message.Contains(typeof(PrivateException).Name) && !message.Contains(nameof(PrivateException)), "default message of an exception of a hidden type: " + message);
        Check(Make(new PrivateException()).ToString().StartsWith(typeof(PrivateException).Name + ":", StringComparison.Ordinal), "ToString of an exception of a hidden type");
        message = GetMessage(() => _ = (PublicClass)Make(new PrivateClass()));
        Check(message is not null && !message.Contains(nameof(PrivateClass)), "message of a failed cast from a hidden type: " + message);
    }

    private static string Names<T>(IEnumerable<T> members) where T : MemberInfo
        => string.Join(",", members.Select(m => m.Name).Order(StringComparer.Ordinal));

    private static void CheckNames<T>(IEnumerable<T> members, string expected, string message) where T : MemberInfo
        => Check(Names(members) == expected, message + ": [" + Names(members) + "] instead of [" + expected + "]");

    // Only the public members of a type that is externally visible are available to reflection. The non public ones (including the
    // protected ones, the explicit interface implementations, the backing fields and the hidden accessors) are not, but they work for the program.
    internal static void CheckMembers([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type type, string message)
    {
        // The members that the type declares, or all of them if it is a derived type
        if (type == typeof(PublicMembers))
        {
            CheckNames(type.GetFields(AllDeclared), "PublicConstant,PublicField,PublicStaticField", message + ": fields");
            CheckNames(type.GetMethods(AllDeclared),
                "Implicit,PublicMethod,PublicStaticMethod,PublicVirtualMethod,add_PublicEvent,get_Item,get_PublicProperty,get_PublicWithInternalSetter,get_PublicWithPrivateSetter,remove_PublicEvent,set_PublicProperty",
                message + ": methods");
            CheckNames(type.GetConstructors(AllDeclared), ".ctor", message + ": constructors");
            CheckNames(type.GetProperties(AllDeclared), "Item,PublicProperty,PublicWithInternalSetter,PublicWithPrivateSetter", message + ": properties");
            CheckNames(type.GetEvents(AllDeclared), "PublicEvent", message + ": events");
            CheckNames(type.GetNestedTypes(AllDeclared), "PublicNestedType", message + ": nested types");
        }

        foreach (string name in new[]
        {
            "InternalMethod", "ProtectedMethod", "ProtectedInternalMethod", "PrivateProtectedMethod", "PrivateMethod", "InternalStaticMethod", "PrivateStaticMethod", "InternalVirtualMethod",
            "InternalGenericMethod", "get_InternalProperty", "set_PublicWithPrivateSetter", "set_PublicWithInternalSetter", "add_InternalEvent", "InternalField", "ProtectedField", "PrivateProtectedField",
            "_privateField", "s_privateStaticField", "InternalConstant", "<PublicProperty>k__BackingField", "InternalProperty", "PrivateProperty", "InternalEvent", "PrivateEvent", "InternalNestedType",
        })
        {
            Check(type.GetMember(name, AllMembers).Length == 0 && type.GetMethod(name, AllMembers) is null && type.GetField(name, AllMembers) is null && type.GetProperty(name, AllMembers) is null &&
                type.GetEvent(name, AllMembers) is null, message + ": member by name " + name);
        }

        Check(type.GetConstructors(AllMembers).Length == 1 && type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(int)], null) is null &&
            type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(string)], null) is null && type.GetConstructor(Type.EmptyTypes) is not null, message + ": constructors by signature");
        Check(!type.GetMethods(AllMembers).Any(m => m.Name.Contains("Explicit")) && type.GetMembers(AllMembers).All(m => !m.Name.StartsWith("Internal", StringComparison.Ordinal) &&
            !m.Name.StartsWith("Private", StringComparison.Ordinal) && !m.Name.StartsWith("Protected", StringComparison.Ordinal) && m.Name != "_privateField"), message + ": members");

        // Use of the public members
        object instance = Activator.CreateInstance(type);
        Check((int)type.GetMethod("PublicMethod").Invoke(instance, null) == 1 && (int)type.GetMethod("PublicStaticMethod", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Invoke(null, null) == 7, message + ": public methods");
        type.GetField("PublicField").SetValue(instance, 9);
        type.GetProperty("PublicProperty").SetValue(instance, 4);
        Check((int)type.GetField("PublicField").GetValue(instance) == 9 && (int)type.GetProperty("PublicProperty").GetValue(instance) == 4 && (int)type.GetProperty("Item").GetValue(instance, [5]) == 5, message + ": public fields and properties");
        Expect<MissingMemberException>(() => type.InvokeMember("InternalMethod", BindingFlags.InvokeMethod | BindingFlags.NonPublic | BindingFlags.Instance, null, instance, null), message + ": InvokeMember of an internal method");
        Check(Activator.CreateInstance(type, nonPublic: true) is not null, message + ": Activator with nonPublic");

        // A property with a hidden accessor
        PropertyInfo withPrivateSetter = type.GetProperty("PublicWithPrivateSetter");
        PropertyInfo withInternalSetter = type.GetProperty("PublicWithInternalSetter");
        Check(withPrivateSetter.GetMethod is not null && withPrivateSetter.SetMethod is null && withPrivateSetter.GetAccessors(nonPublic: true).Length == 1 &&
            withInternalSetter.GetSetMethod(nonPublic: true) is null && !withInternalSetter.CanWrite, message + ": property with a hidden accessor");

        // The explicit implementation is reachable through the interface
        typeof(IMemberInterface).GetMethod("Explicit").Invoke(instance, null);
        Check((int)typeof(IMemberInterface).GetMethod("Implicit").Invoke(instance, null) == 13, message + ": interface method");
    }

    private static void CheckMemberHandles()
    {
        Type type = typeof(PublicMembers);

        // The handle of a member that is hidden can't be converted to a MethodBase or FieldInfo (the C# compiler emits them for expression trees)
        Expect<NotSupportedException>(() => { System.Linq.Expressions.Expression<Func<PublicMembers, int>> e = m => m.InternalMethod(); GC.KeepAlive(e); }, "ldtoken of a hidden method");
        Expect<NotSupportedException>(() => { System.Linq.Expressions.Expression<Func<PublicMembers, int>> e = m => m.InternalField; GC.KeepAlive(e); }, "ldtoken of a hidden field");

        // Delegates to hidden methods work, but their MethodInfo is not available and they can't be found by name
        Func<int> hiddenMethod = PublicMembers.InternalStaticMethod;
        Check(hiddenMethod() == 8, "delegate to a hidden method");
        Expect<NotSupportedException>(() => _ = hiddenMethod.Method, "Delegate.Method of a hidden method");
        Expect<ArgumentException>(() => Delegate.CreateDelegate(typeof(Func<int>), type, "InternalStaticMethod"), "CreateDelegate by name of a hidden method");
        Check(((Func<int>)Delegate.CreateDelegate(typeof(Func<int>), type, "PublicStaticMethod"))() == 7, "CreateDelegate by name of a public method");

        // The constructor of a type is hidden if it is not public
        Expect<MissingMethodException>(() => Activator.CreateInstance(typeof(PublicWithPrivateConstructor), nonPublic: true), "Activator with a hidden constructor");
        Check(typeof(PublicWithPrivateConstructor).GetConstructors(AllMembers).Length == 0, "hidden constructor");
        Expect<NotSupportedException>(() => type.GetInterfaceMap(typeof(IMemberInterface)), "GetInterfaceMap with a hidden implementation");

        // Types that need their private state for the program work as always
        PublicStructWithPrivateFields a = new(1, "a");
        Check(Make(a).Equals(new PublicStructWithPrivateFields(1, "a")) && !Make(a).Equals(new PublicStructWithPrivateFields(2, "a")) &&
            Make(a).GetHashCode() == Make(new PublicStructWithPrivateFields(1, "a")).GetHashCode(), "ValueType.Equals and GetHashCode over hidden fields");
        Check((int)Marshal.OffsetOf<PublicBlittableWithPrivateFields>("_b") == 4, "Marshal.OffsetOf over a hidden field");

        // Generic methods that are hidden but that the runtime needs
        PublicWithHiddenGenericVirtualMethod gvm = (PublicWithHiddenGenericVirtualMethod)Make(new PrivateOverridesHiddenGenericVirtualMethod());
        Check(gvm.Get(5) == 5 && gvm.Get("a") == "a" && gvm.Get<object>(gvm) == gvm && typeof(PublicWithHiddenGenericVirtualMethod).GetMethod("Get", AllMembers) is null, "hidden generic virtual method");
        Check(PublicWithHiddenGenericMethod.CallEcho("a") == "a" && PublicWithHiddenGenericMethod.CallEcho(3) == 3 && typeof(PublicWithHiddenGenericMethod).GetMethod("Echo", AllMembers) is null, "hidden generic method");
        Expect<NotSupportedException>(() => PublicWithHiddenGenericMethod.ExpressionOverEcho<string>(), "ldtoken of a hidden generic method in shared generic code");
        Expect<NotSupportedException>(() => PublicWithHiddenGenericMethod.DelegateMethodOfEcho<string>(), "Delegate.Method of a hidden generic method in shared generic code");

        // A method that a hidden type overrides is reached through the base type that is reflectable.
        PublicVirtualBase middle = (PublicVirtualBase)Make(new PrivateVirtualMiddle());
        MethodInfo virtualMethod = typeof(PublicVirtualBase).GetMethod("Method");
        Check(middle.Method() == 2 && (int)virtualMethod.Invoke(middle, null) == 2 && virtualMethod.GetBaseDefinition() == virtualMethod && virtualMethod.GetCustomAttributes(typeof(MarkerAttribute), inherit: true).Length == 1,
            "base definition and call of a method that a hidden type overrides");
    }

    private static Type Unwrap(Type type)
    {
        if (type.HasElementType)
            return Unwrap(type.GetElementType());

        return type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? Unwrap(type.GetGenericArguments()[0]) : type;
    }

    // Checks that a type has the custom attributes of PublicWithPrivateArguments, and that the hidden types that they mention
    // are surfaced as hidden types. Public so that a type of another assembly (that can see the hidden types) can be checked as well.
    public static void CheckAttributesWithPrivateArguments(Type type, string message)
    {
        Type[] expected = [typeof(PrivateClass), typeof(PrivateStruct), typeof(List<PrivateClass>), typeof(PrivateClass[])];
        object[] attributes = type.GetCustomAttributes(inherit: false);
        Type[][] argumentSets =
        [
            [.. attributes.Where(a => a.GetType().IsGenericType).Select(a => a.GetType().GetGenericArguments()[0])],
            [.. attributes.OfType<TypeMarkerAttribute>().Select(a => a.Type)],
            [.. type.CustomAttributes.Where(a => a.AttributeType.IsGenericType).Select(a => a.AttributeType.GetGenericArguments()[0])],
            [.. type.CustomAttributes.Where(a => a.AttributeType == typeof(TypeMarkerAttribute)).Select(a => (Type)a.ConstructorArguments[0].Value)],
        ];

        Check(attributes.Length == 8 && type.CustomAttributes.Count() == 8, message + ": number of custom attributes");
        foreach (Type[] arguments in argumentSets)
        {
            Check(arguments.Length == 4 && expected.All(e => arguments.Contains(e)), message + ": attribute arguments");

            foreach (Type argument in arguments)
                CheckHidden(Unwrap(argument), message + ": hidden type of an attribute argument");
        }

        Check(type.IsDefined(typeof(GenericMarkerAttribute<PrivateClass>), inherit: false) && type.GetCustomAttributes(typeof(GenericMarkerAttribute<PrivateStruct>), inherit: false).Length == 1 &&
            type.GetCustomAttributes(typeof(GenericMarkerAttribute<List<PrivateClass>>), inherit: false).Length == 1, message + ": lookup of an attribute that mentions a hidden type");
    }

    private static void CheckAttributes()
    {
        CheckAttributesWithPrivateArguments(typeof(PublicWithPrivateArguments), "public type");

        // The attributes whose class, constructor or named member is hidden are not available, but the other ones are
        Type publicType = typeof(PublicClass);
        Check(publicType.GetMethod("PublicMethod").GetCustomAttributes(typeof(MarkerAttribute), inherit: false).Length == 1, "custom attribute on a method of a public type");
        MethodInfo[] unavailable = [publicType.GetMethod("PrivateMarked"), publicType.GetMethod("NestedMarked"), publicType.GetMethod("InternalConstructorMarked")];
        foreach (MethodInfo method in unavailable)
            Check(method.GetCustomAttributes(inherit: false).Length == 0 && !method.CustomAttributes.Any() && !method.IsDefined(typeof(Attribute), inherit: false), "custom attribute that is not available on " + method.Name);

        Type hiddenAttributes = typeof(PrivateWithAttributes);
        Check(hiddenAttributes.GetCustomAttributes(inherit: true).Length == 0 && !hiddenAttributes.CustomAttributes.Any() && !hiddenAttributes.IsDefined(typeof(MarkerAttribute), inherit: true) &&
            hiddenAttributes.GetCustomAttributes(typeof(TypeMarkerAttribute), inherit: true).Length == 0, "custom attributes of a hidden type");
        Check(typeof(TypeMarkerAttribute).GetMethod("Helper", AllMembers) is null && typeof(TypeMarkerAttribute).GetProperty(nameof(TypeMarkerAttribute.Other)).GetSetMethod() is not null, "members of an attribute class");

        // Attributes equal each other by their fields, which are not available to reflection
        Check(new StateAttribute(1, "a").Equals(new StateAttribute(1, "a")) && !new StateAttribute(1, "a").Equals(new StateAttribute(2, "a")) && !new StateAttribute(1, "a").Equals(new StateAttribute(1, "b")) &&
            new StateAttribute(1, "a").GetHashCode() == new StateAttribute(1, "a").GetHashCode() && new StateAttribute(1, "a").GetHashCode() != new StateAttribute(2, "a").GetHashCode(), "Equals and GetHashCode of an attribute with hidden fields");
        Check(Make(new PrivateValueAttribute(1)).Equals(new PrivateValueAttribute(1)) && !Make(new PrivateValueAttribute(1)).Equals(new PrivateValueAttribute(2)), "Equals of an attribute of a hidden type");

        // Hidden types that only the attributes of a member mention (the definition and an instance of a generic one too)
        object[] memberAttributes = typeof(PublicWithAttributedMember).GetMethod(nameof(PublicWithAttributedMember.Method)).GetCustomAttributes(inherit: false);
        TypeMarkerAttribute typeMarker = memberAttributes.OfType<TypeMarkerAttribute>().Single();
        Type[] mentioned = [typeMarker.Type, typeMarker.Other, .. memberAttributes.Where(a => a.GetType().IsGenericType).Select(a => a.GetType().GetGenericArguments()[0])];
        Type box = mentioned.Single(t => t.IsConstructedGenericType);
        Check(memberAttributes.Length == 3 && mentioned.Distinct().Count() == 4 && typeMarker.Other == Hide(typeof(PrivateWithGenericNested.Box<>)) && box.GetGenericArguments()[0] == typeof(long) &&
            box.GetGenericTypeDefinition() == typeMarker.Other, "attributes of a member that mention a hidden type");
        foreach (Type type in mentioned)
        {
            CheckHidden(type, "hidden type that only attributes mention");
            Check(!type.Name.Contains("PrivateOnlyIn") && type.FullName is not null, "name of a hidden type that only attributes mention");
        }

        object comAttribute = typeof(PublicComClass).GetCustomAttribute(typeof(ComExposedClassAttribute<>));
        Check(comAttribute is IComExposedDetails && comAttribute.GetType().GetGenericArguments()[0] == typeof(PrivateExposedDetails) && GetComInterfaceCount((IComExposedDetails)comAttribute) == 7,
            "attribute of the runtime libraries over a hidden type");

        // The attributes that take the name of a type as a string work with a hidden type
        string name2 = typeof(InternalTypeArgument).Name;
        object[] attributes = typeof(PublicWithInternalTypeArguments).GetCustomAttributes(inherit: false);
        Check(attributes.Length == typeof(PublicWithInternalTypeArguments).CustomAttributes.Count() && attributes.OfType<TypeConverterAttribute>().Single().ConverterTypeName == name2 &&
            attributes.OfType<EditorAttribute>().Single().EditorTypeName == name2 && attributes.OfType<EditorAttribute>().Single().EditorBaseTypeName == name2, "type names of the attributes that take a hidden type");
        Check(new DebuggerTypeProxyAttribute(typeof(InternalTypeArgument)).ProxyTypeName == name2 && new DebuggerVisualizerAttribute(typeof(InternalTypeArgument)).VisualizerTypeName == name2 &&
            new DebuggerDisplayAttribute("Display") { Target = typeof(InternalTypeArgument) }.TargetTypeName == name2, "debugger attributes created with a hidden type");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe int GetComInterfaceCount(IComExposedDetails details)
    {
        details.GetComInterfaceEntries(out int count);
        return count;
    }

    // The names of the values of an enum are program data, so they are available for a hidden enum, and so is its [Flags]. A hidden delegate can be invoked.
    private static void CheckEnumsAndDelegates()
    {
        Check(typeof(PrivateEnum).GetEnumNames().SequenceEqual(["A", "B"]) && typeof(PrivateEnum).IsEnumDefined(PrivateEnum.B) && Enum.GetNames(Hide(typeof(PrivateEnum))).Length == 2 &&
            Enum.GetValues(Hide(typeof(PrivateEnum))).Length == 2 && Enum.Parse(Hide(typeof(PrivateEnum)), "B").Equals(PrivateEnum.B), "Type and Enum APIs by type over a hidden enum");
        Check(PrivateEnum.B.ToString() == "B" && Enum.Parse<PrivateEnum>("A") == PrivateEnum.A && Enum.GetNames<PrivateEnum>().Length == 2 && Enum.GetValues<PrivateEnum>().Length == 2 && Enum.IsDefined(PrivateEnum.B) &&
            !Enum.IsDefined((PrivateEnum)7) && ((PrivateEnum)7).ToString() == "7", "Enum APIs over a hidden enum");
        Check((PrivateFlags.X | PrivateFlags.Z).ToString() == "X, Z" && ((PrivateFlags)8).ToString() == "8" && ((PrivateFlags)9).ToString() == "9" && PrivateFlags.None.ToString() == "None" &&
            Enum.Parse<PrivateFlags>("Y, Z") == (PrivateFlags.Y | PrivateFlags.Z), "[Flags] of a hidden enum");
        Check(Activator.CreateInstance<PrivateEnum>() == PrivateEnum.A && Array.CreateInstance(Hide(typeof(PrivateEnum)), 2).Length == 2 && new Dictionary<PrivateEnum, int> { [PrivateEnum.A] = 1 }[PrivateEnum.A] == 1, "instances of a hidden enum");

        PrivateCallback callback = static value => value + 1;
        PrivateGenericCallback<string> genericCallback = static value => value + "!";
        Check((int)callback.DynamicInvoke(1) == 2 && (string)genericCallback.DynamicInvoke("a") == "a!" && ((Delegate)Make(callback)).DynamicInvoke(3) is 4, "DynamicInvoke of a hidden delegate");
        Delegate combined = Delegate.Combine(callback, callback);
        Check((int)combined.DynamicInvoke(1) == 2 && combined.GetInvocationList().Length == 2 && combined.Equals(Delegate.Combine(callback, callback)), "multicast hidden delegate");
    }

    // The code of hidden types works as always, including instances, casts, GetType, generic arguments and static abstract members.
    private static void CheckProgram()
    {
        PrivateStatic.Hit();
        UsesStaticAbstract.Call<PrivateRunner>();
        Check(PrivateStatic.Counter == 2, "static class and static abstract call");

        object instance = Make(new PrivateClass());
        Check(instance is IPrivateInterface && ((PrivateClass)instance).Value == 42 && instance.GetHashCode() == 42 && instance.GetType() == typeof(PrivateClass) && instance.ToString() == instance.GetType().Name,
            "instance of a hidden class");
        Check(Make(new PrivateStruct { Value = 5 }) is PrivateStruct { Value: 5 } && Make(new PrivateWithNested.PublicNestedInPrivate()) is PrivateWithNested.PublicNestedInPrivate { Value: 7 }, "boxed hidden struct and nested type");
        Check(new PrivateWithGenericVirtualMethod().Get(5) == 5 && new PrivateGeneric<int> { Value = 3 }.Value == 3, "hidden types that NativeAOT needs the metadata of");

        // Activator.CreateInstance(Type) fails for a hidden type, also for a struct, but the generic one works.
        Expect<MissingMethodException>(() => Activator.CreateInstance(Hide(typeof(PrivateClass))), "Activator on a hidden class");
        Expect<MissingMethodException>(() => Activator.CreateInstance(Hide(typeof(PrivateStruct))), "Activator on a hidden struct");
        Check(Activator.CreateInstance<PrivateClass>().Value == 42 && Activator.CreateInstance<PrivateStruct>().Value == 0, "generic Activator on hidden types");

        // A delegate to a method of a hidden type works, but its MethodInfo is not available.
        Action hit = PrivateStatic.Hit;
        hit();
        Action<int> genericHit = PrivateStatic.GenericHit<int>;
        Expect<NotSupportedException>(() => _ = hit.Method, "Delegate.Method of a method of a hidden type");
        Expect<NotSupportedException>(() => _ = genericHit.Method, "Delegate.Method of a generic method of a hidden type");

        // Hidden types can be used as generic arguments, also through the runtime type loader.
        Type made = Hide(typeof(PublicGeneric<>)).MakeGenericType(Hide(typeof(PrivateClass)));
        Check(made == typeof(PublicGeneric<PrivateClass>) && made.GetGenericArguments()[0] == typeof(PrivateClass) && made.FullName is not null &&
            Hide(typeof(PublicGeneric<>)).MakeGenericType(Hide(typeof(PrivateWithGenericNested.Box<int>))) == typeof(PublicGeneric<PrivateWithGenericNested.Box<int>>), "MakeGenericType over hidden types");
        Check(Make(new PrivateClass[1]).GetType().GetElementType() == typeof(PrivateClass) && Make(new List<PrivateClass>()).GetType().GetGenericArguments()[0] == typeof(PrivateClass), "array and list of a hidden type");

        // IDynamicInterfaceCastable implementation types can be hidden.
        Check(((IDynamicTarget)Make(new DynamicCastable())).Get() == 42, "IDynamicInterfaceCastable implementation type that is hidden");
    }

    private static string CaptureStackTrace(Action action, out MethodBase targetSite)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            targetSite = e.TargetSite;
            return e.ToString();
        }

        targetSite = null;
        return null;
    }

    private static string CaptureSource(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            return e.Source;
        }

        return null;
    }

    // The diagnostics are not affected by the attribute: the real names of the types and methods that are not available to reflection are there.
    // What returns a reflection object (the method of a frame) can't return the ones that are not available.
    private static void CheckDiagnostics()
    {
        string trace = CaptureStackTrace(() => PrivateThrower.Throw(null, 1), out MethodBase site);
        Check(trace is not null && trace.Contains("PrivateThrower.Throw(") && trace.Contains("PrivateClass") && !trace.Contains("<PrivateType") && site is null, "stack trace of a method of a hidden type: " + trace);
        trace = CaptureStackTrace(() => PrivateThrower.ThrowPrivateException(), out _);
        Check(trace is not null && trace.Contains("PrivateThrower.ThrowPrivateException(") && trace.StartsWith(typeof(PrivateException).ToString() + ":", StringComparison.Ordinal), "exception of a hidden type: " + trace);
        trace = CaptureStackTrace(() => PublicThrower.CallPrivate(), out site);
        Check(trace is not null && trace.Contains("PublicThrower.PrivateThrow(") && trace.Contains("PublicThrower.CallPrivate(") && site is null, "stack trace of a private method of a public type: " + trace);

        // The frame can be the method or the state machine of the async method
        trace = CaptureStackTrace(() => PublicThrower.CallAsync().GetAwaiter().GetResult(), out _);
        Check(trace is not null && (trace.Contains("PublicThrower.PrivateAsync(") || trace.Contains("PublicThrower.<PrivateAsync>")), "stack trace of a private async method of a public type: " + trace);
        trace = CaptureStackTrace(() => PrivateDiagnostics.ThrowAsync().GetAwaiter().GetResult(), out _);
        Check(trace is not null && (trace.Contains("PrivateDiagnostics.ThrowAsync(") || trace.Contains("PrivateDiagnostics.<ThrowAsync>")), "stack trace of an async method of a hidden type: " + trace);
        // Native AOT does not resolve the state machines to their methods
        trace = CaptureStackTrace(() => PrivateDiagnostics.ThrowGenericAsync(1).GetAwaiter().GetResult(), out _);
        Check(trace is not null && (trace.Contains("PrivateDiagnostics.ThrowGenericAsync[T](") || (!RuntimeFeature.IsDynamicCodeSupported && trace.Contains("PrivateDiagnostics.<ThrowGenericAsync>"))),
            "stack trace of a generic async method of a hidden type: " + trace);
        trace = CaptureStackTrace(PrivateDiagnostics.GetThrowingLambda(), out _);
        Check(trace is not null && trace.Contains("PrivateDiagnostics.") && trace.Contains("<GetThrowingLambda>"), "stack trace of a lambda of a hidden type: " + trace);
        Check(PrivateDiagnostics.GetCurrentFrameMethod() is null, "method of a stack frame of a hidden type");
        Expect<NotSupportedException>(() => PrivateDiagnostics.GetCurrentMethod(), "MethodBase.GetCurrentMethod in a method of a hidden type");

        // The assembly of the method that threw is known whether the method is available to reflection or not
        string assemblyName = typeof(PublicThrower).Assembly.GetName().Name;
        Check(CaptureSource(() => PrivateThrower.Throw(null, 1)) == assemblyName && CaptureSource(() => PublicThrower.CallPrivate()) == assemblyName &&
            CaptureSource(PrivateDiagnostics.GetThrowingLambda()) == assemblyName, "Exception.Source of a method that is not available to reflection");

        DiagnosticMethodInfo info = PrivateDiagnostics.GetCurrentMethodInfo();
        Check(info is not null && info.Name == nameof(PrivateDiagnostics.GetCurrentMethodInfo) && info.DeclaringTypeName == nameof(PrivateDiagnostics) && info.DeclaringAssemblyName.StartsWith(assemblyName, StringComparison.Ordinal),
            "DiagnosticMethodInfo of a stack frame of a hidden type: " + info?.DeclaringTypeName);

        // A delegate to a method of a hidden type has the diagnostic information of the method
        info = DiagnosticMethodInfo.Create(PrivateDiagnostics.Nop);
        Check(info is not null && info.Name == nameof(PrivateDiagnostics.Nop) && info.DeclaringTypeName == nameof(PrivateDiagnostics), "DiagnosticMethodInfo of a delegate to a method of a hidden type");
        info = DiagnosticMethodInfo.Create(PrivateDiagnostics.GetLambda());
        Check(info is not null && info.Name.Contains(nameof(PrivateDiagnostics.GetLambda)) && info.DeclaringTypeName.StartsWith(nameof(PrivateDiagnostics), StringComparison.Ordinal), "DiagnosticMethodInfo of a lambda of a hidden type");
        info = DiagnosticMethodInfo.Create((Action)PrivateDiagnostics.Nop + PrivateDiagnostics.GetLambda());
        Check(info is not null && info.Name.Contains(nameof(PrivateDiagnostics.GetLambda)), "DiagnosticMethodInfo of a multicast delegate to methods of a hidden type");
        Check(DiagnosticMethodInfo.Create(new Func<PrivateClass>(() => null)) is not null, "DiagnosticMethodInfo of a delegate over a hidden type");

        // A delegate of a native function pointer is described by the Invoke method of its type, whose name is the real one
        CheckInvokeDiagnostics<PrivateCallback>(nameof(PrivateCallback));
        CheckInvokeDiagnostics<PrivateContainer.NestedCallback>("PrivateContainer+NestedCallback");
    }

    [UnmanagedCallersOnly]
    private static int NativeCallback(int value) => value + 1;

    private static unsafe void CheckInvokeDiagnostics<T>(string typeName) where T : Delegate
    {
        DiagnosticMethodInfo info = DiagnosticMethodInfo.Create(Marshal.GetDelegateForFunctionPointer<T>((nint)(delegate* unmanaged<int, int>)&NativeCallback));
        Check(info is not null && info.Name == "Invoke" && info.DeclaringTypeName == typeName && info.DeclaringAssemblyName.StartsWith(typeof(PublicThrower).Assembly.GetName().Name, StringComparison.Ordinal),
            "DiagnosticMethodInfo of a native function pointer delegate of a hidden type: " + info?.DeclaringTypeName);
    }

    public static int Run()
    {
        Assembly assembly = typeof(PublicClass).Assembly;

        CheckHiddenKinds(assembly);
        CheckMethodTableShape();
        CheckGenericShape();
        CheckPlaceholderNames();
        CheckMembers(typeof(PublicMembers), "public type");
        CheckMembers(typeof(PublicDerivedMembers), "type derived from a public type");
        CheckMemberHandles();
        CheckAttributes();
        CheckEnumsAndDelegates();
        CheckProgram();
        CheckDiagnostics();
        UnsafeAccessors.Check();

        return 100;
    }

    // Needs the type map of the assembly to be the one of the entry assembly (a TypeMapAssemblyTarget attribute on it, or the
    // TypeMappingEntryAssembly runtime configuration), so it is not part of Run.
    public static int RunTypeMap()
    {
        // A hidden type can be the key and the value of a type map entry.
        Check(TypeMapping.GetOrCreateExternalTypeMapping<PrivateReflectionUniverse>()["Private"] == typeof(PrivateClass), "hidden type as a type map value");

        return 100;
    }

    // The runtime finds the GetInstance method of a custom marshaler by reflection, also if the marshaler is a hidden type.
    public static int RunCustomMarshaler()
    {
        MarshaledDelegate marshaled = static value => (int)value + 1;
        MarshaledDelegate roundTrip = Marshal.GetDelegateForFunctionPointer<MarshaledDelegate>(Marshal.GetFunctionPointerForDelegate(marshaled));
        Check(roundTrip(5) == 6, "custom marshaler that is a hidden type");

        return 100;
    }
}
