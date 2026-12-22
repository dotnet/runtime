// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DispatchProxyTestDependency;


// Test types used to make proxies.
public interface TestType_IHelloService
{
    string Hello(string message);
}

public interface TestType_IOut_Ref
{
    void In(in string message);
    void Out(out string message);
    void Ref(ref string message);
    void InAttribute([In] string message);
    void OutAttribute([Out] string message);
    void InAttribute_OutAttribute([In][Out] string message);
    void InAttribute_OutAttribute_Ref([In][Out] ref string message);
    void InAttribute_Ref([In] ref string message);
}

public interface TestType_IRefReadOnlyReturnService
{
    ref readonly int GetInt();
    ref readonly int? GetNullableInt();
    ref readonly Guid GetGuid();
    ref readonly string GetString();
    ref readonly T Echo<T>(T value);
    ref readonly int ReadOnlyProperty { get; }
}

public interface TestType_IRefReturnService
{
    ref int GetInt();
}

public interface TestType_IGoodbyeService
{
    string Goodbye(string message);
}

// Demonstrates interface implementing multiple other interfaces
public interface TestType_IHelloAndGoodbyeService : TestType_IHelloService, TestType_IGoodbyeService
{
}

// Deliberately contains method with same signature of TestType_IHelloService (see TestType_IHelloService1And2).
public interface TestType_IHelloService2
{
    string Hello(string message);
}

// Demonstrates 2 interfaces containing same method name dispatches to the right one
public interface TestType_IHelloService1And2 : TestType_IHelloService, TestType_IHelloService2
{
}

// Demonstrates methods taking multiple parameters as well as a params parameter
public interface TestType_IMultipleParameterService
{
    double TestMethod(int i, string s, double d);
    object ParamsMethod(params object[] parameters);
}

// Demonstrate a void-returning method and parameterless method
public interface TestType_IOneWay
{
    void OneWay();
}

// Demonstrates proxies can be made for static virtual methods.
public interface TestType_IStaticVirtualMethodService
{
    static virtual void TestMethod() { }
}

// Demonstrates proxies can be made for properties.
public interface TestType_IPropertyService
{
    string ReadWrite { get; set; }
}

// Demonstrates proxies can be made for init-only properties.
public interface TestType_IInitPropertyService
{
    string ReadInit { get; init; }
}

// Demonstrates proxies can be made for init-only properties of generic interfaces.
public interface TestType_IGenericInitPropertyService<T>
{
    T ReadInit { get; init; }
}

// Demonstrates proxies can be made for init-only indexed properties.
public interface TestType_IInitIndexerService
{
    string this[string key] { get; init; }
}

// Demonstrates proxies can be made for static virtual properties.
public interface TestType_IStaticVirtualPropertyService
{
    static virtual string TestProperty { get; set; }
}

// Demonstrates proxies can be made for events.
public interface TestType_IEventService
{
    event EventHandler AddRemove;
}

// Demonstrates proxies can be made for indexed properties.
public interface TestType_IIndexerService
{
    string this[string key] { get; set; }
}

// Demonstrates proxies can be made for internal types
internal interface TestType_InternalInterfaceService
{
    string Echo(string message);
}

// Demonstrates proxies can be made for public types implementing internal interfaces
internal interface TestType_PublicInterfaceService_Implements_Internal : TestType_InternalInterfaceService
{
    string Echo2(string message);
}

internal interface TestType_InternalInterfaceImplementsNonPublicExternalType : TestType_IExternalNonPublicHiService
{
    string Hi2(string message);
}

internal interface TestType_ServiceWithGenericArgument<T>
{
    T GetInnerService();
}

internal interface TestType_InternalInterfaceWithNonPublicExternalGenericArgument : TestType_ServiceWithGenericArgument<TestType_IExternalNonPublicHiService>
{
}

public interface TypeType_GenericMethod
{
    T Echo<T>(T messages);
}

public interface TestType_IPointerService
{
    unsafe int* Echo(int* p);
    unsafe void Ref(ref int* p);
    unsafe void Out(out int* p);
    unsafe T* EchoGeneric<T>(T* p) where T : unmanaged;
    unsafe void* EchoVoid(void* p);
    unsafe int** EchoPointerPointer(int** p);
    unsafe void In(in int* p);
}

public class TestType_PointerService : TestType_IPointerService
{
    public unsafe int* Echo(int* p) => p + 1;
    public unsafe void Ref(ref int* p) => p++;
    public unsafe void Out(out int* p) => p = null;
    public unsafe T* EchoGeneric<T>(T* p) where T : unmanaged => p + 1;
    public unsafe void* EchoVoid(void* p) => (byte*)p + 1;
    public unsafe int** EchoPointerPointer(int** p) => p + 1;
    public unsafe void In(in int* p) { }
}

public interface TestType_IPointerReturnService
{
    unsafe int* Get();
}

public interface TestType_IPointerArgumentService
{
    unsafe void Set(int* p);
}

public interface TestType_IPointerRefService
{
    unsafe void Ref(ref int* p);
}

// Negative -- demonstrates trying to use a class for the interface type for the proxy
public class TestType_ConcreteClass
{
    public string Echo(string s) { return null; }
}

class TestType_DipatchProxyGenericConstraint<T> where T : DispatchProxy { }

// Negative -- demonstrates base type that is sealed and should generate exception
public sealed class Sealed_TestDispatchProxy : DispatchProxy
{
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        throw new InvalidOperationException();
    }
}

public class TestType_PrivateProxy
{
    public static T Proxy<T>() => DispatchProxy.Create<T, InvokeProxy<T>>();

    private class InvokeProxy<T> : DispatchProxy
    {
        protected override object Invoke(MethodInfo targetMethod, object[] args) => null;
    }
}

internal class TestType_InternalProxyInternalBaseType : TestType_ExternalNonPublicBaseClassForProxy
{
}

internal class TestType_InternalProxyImplementingInterfaceWithGenericArgumentBeingNonPublicExternalType : DispatchProxy, TestType_InternalInterfaceWithNonPublicExternalGenericArgument
{
    public TestType_IExternalNonPublicHiService GetInnerService() => throw new InvalidOperationException();

    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        throw new InvalidOperationException();
    }
}

internal class InternalInvokeProxy : DispatchProxy
{
    protected override object Invoke(MethodInfo targetMethod, object[] args) => null;
}

// This test double creates a proxy instance for the requested 'ProxyT' type.
// When methods are invoked on that proxy, it will call a registered callback.
public class TestDispatchProxy : DispatchProxy
{
    // Gets or sets the Action to invoke when clients call methods on the proxy.
    public Func<MethodInfo, object[], object> CallOnInvoke { get; set; }

    // Gets the proxy itself (which is always 'this')
    public object GetProxy()
    {
        return this;
    }

    // Implementation of DispatchProxy.Invoke() just calls back to given Action
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        return CallOnInvoke(targetMethod, args);
    }
}

public class TestDispatchProxy2 : TestDispatchProxy
{
}

// Negative test -- demonstrates base type that is abstract
public abstract class Abstract_TestDispatchProxy : DispatchProxy
{
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        throw new InvalidOperationException();
    }
}

abstract class Abstract_GenericDispatchProxy<T> : DispatchProxy { }

// Negative -- demonstrates base type that has no public default ctor
public class NoDefaultCtor_TestDispatchProxy : DispatchProxy
{
    private NoDefaultCtor_TestDispatchProxy()
    {
    }
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        throw new InvalidOperationException();
    }
}
