// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using Xunit;

namespace DispatchProxyTests
{
    public static class DispatchProxyTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Proxy_Derives_From_DispatchProxy_BaseType(bool useGenericCreate)
        {
            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);

            Assert.NotNull(proxy);
            Assert.IsAssignableFrom<TestDispatchProxy>(proxy);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Proxy_Implements_All_Interfaces(bool useGenericCreate)
        {
            TestType_IHelloAndGoodbyeService proxy = CreateHelper<TestType_IHelloAndGoodbyeService, TestDispatchProxy>(useGenericCreate);

            Assert.NotNull(proxy);
            Type[] implementedInterfaces = typeof(TestType_IHelloAndGoodbyeService).GetTypeInfo().ImplementedInterfaces.ToArray();
            foreach (Type t in implementedInterfaces)
            {
                Assert.IsAssignableFrom(t, proxy);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Proxy_Internal_Interface(bool useGenericCreate)
        {
            TestType_InternalInterfaceService proxy = CreateHelper<TestType_InternalInterfaceService, TestDispatchProxy>(useGenericCreate);
            Assert.NotNull(proxy);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Proxy_Implements_Internal_Interfaces(bool useGenericCreate)
        {
            TestType_InternalInterfaceService proxy = CreateHelper<TestType_PublicInterfaceService_Implements_Internal, TestDispatchProxy>(useGenericCreate);
            Assert.NotNull(proxy);

            // ensure we emit a valid attribute definition
            Type iactAttributeType = proxy.GetType().Assembly.GetType("System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute");
            Assert.NotNull(iactAttributeType);
            ConstructorInfo constructor = iactAttributeType.GetConstructor(new[] { typeof(string) });
            Assert.NotNull(constructor);
            PropertyInfo propertyInfo = iactAttributeType.GetProperty("AssemblyName");
            Assert.NotNull(propertyInfo);
            Assert.NotNull(propertyInfo.GetMethod);

            string name = "anAssemblyName";
            object attributeInstance = constructor.Invoke(new object[] { name });
            Assert.NotNull(attributeInstance);
            object actualName = propertyInfo.GetMethod.Invoke(attributeInstance, null);
            Assert.Equal(name, actualName);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Same_Proxy_Type_And_Base_Type_Reuses_Same_Generated_Type(bool useGenericCreate)
        {
            TestType_IHelloService proxy1 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            TestType_IHelloService proxy2 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);

            Assert.NotNull(proxy1);
            Assert.NotNull(proxy2);
            Assert.IsType(proxy1.GetType(), proxy2);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Proxy_Instances_Of_Same_Proxy_And_Base_Type_Are_Unique(bool useGenericCreate)
        {
            TestType_IHelloService proxy1 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            TestType_IHelloService proxy2 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);

            Assert.NotNull(proxy1);
            Assert.NotNull(proxy2);
            Assert.False(object.ReferenceEquals(proxy1, proxy2),
                        string.Format("First and second instance of proxy type {0} were the same instance", proxy1.GetType().ToString()));
        }


        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Same_Proxy_Type_With_Different_BaseType_Uses_Different_Generated_Type(bool useGenericCreate)
        {
            TestType_IHelloService proxy1 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            TestType_IHelloService proxy2 = CreateHelper<TestType_IHelloService, TestDispatchProxy2>(useGenericCreate);

            Assert.NotNull(proxy1);
            Assert.NotNull(proxy2);
            Assert.False(proxy1.GetType() == proxy2.GetType(),
                        string.Format("Proxy generated for base type {0} used same for base type {1}", typeof(TestDispatchProxy).Name, typeof(TestDispatchProxy).Name));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Created_Proxy_With_Different_Proxy_Type_Use_Different_Generated_Type(bool useGenericCreate)
        {
            TestType_IHelloService proxy1 = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            TestType_IGoodbyeService proxy2 = CreateHelper<TestType_IGoodbyeService, TestDispatchProxy>(useGenericCreate);

            Assert.NotNull(proxy1);
            Assert.NotNull(proxy2);
            Assert.False(proxy1.GetType() == proxy2.GetType(),
                        string.Format("Proxy generated for type {0} used same for type {1}", typeof(TestType_IHelloService).Name, typeof(TestType_IGoodbyeService).Name));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_Concrete_Proxy_Type_Throws_ArgumentException(bool useGenericCreate)
        {
            AssertExtensions.Throws<ArgumentException>(useGenericCreate ? "T" : "interfaceType", () => CreateHelper<TestType_ConcreteClass, TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_Sealed_BaseType_Throws_ArgumentException(bool useGenericCreate)
        {
            AssertExtensions.Throws<ArgumentException>(useGenericCreate ? "TProxy" : "proxyType", () => CreateHelper<TestType_IHelloService, Sealed_TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_Abstract_BaseType_Throws_ArgumentException(bool useGenericCreate)
        {
            AssertExtensions.Throws<ArgumentException>(useGenericCreate ? "TProxy" : "proxyType", () => CreateHelper<TestType_IHelloService, Abstract_TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_Abstract_Generic_BaseType_Throws_ArgumentException(bool useGenericCreate)
        {
            AssertExtensions.Throws<ArgumentException>(useGenericCreate ? "TProxy" : "proxyType", () => CreateHelper<TestType_IHelloService, Abstract_GenericDispatchProxy<TestDispatchProxy>>(useGenericCreate));
        }

        [Fact]
        public static void Create_Using__Generic_BaseType_Throws_ArgumentException()
        {
            AssertExtensions.Throws<ArgumentException>("proxyType", () => DispatchProxy.Create(typeof(TestType_IHelloService), typeof(TestType_DipatchProxyGenericConstraint<TestDispatchProxy>)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_BaseType_Without_Default_Ctor_Throws_ArgumentException(bool useGenericCreate)
        {
            AssertExtensions.Throws<ArgumentException>(useGenericCreate ? "TProxy" : "proxyType", () => CreateHelper<TestType_IHelloService, NoDefaultCtor_TestDispatchProxy>(useGenericCreate));
        }

        [Fact]
        public static void Non_Generic_Create_With_Null_InterfaceType_Throws_ArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("interfaceType", () => DispatchProxy.Create(null, typeof(NoDefaultCtor_TestDispatchProxy)));
        }

        [Fact]
        public static void Non_Generic_Create_With_Null_ProxyType_Throws_ArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("proxyType", () => DispatchProxy.Create(typeof(TestType_IHelloService), null));
        }

        [Fact]
        public static void Non_Generic_Create_With_ProxyType_That_Is_Not_Assignable_To_DispatchProxy_Throws_ArgumentException()
        {
            AssertExtensions.Throws<ArgumentException>("proxyType", () => DispatchProxy.Create(typeof(TestType_IHelloService), typeof(object)));
        }

        [Fact]
        public static void Create_Using_PrivateProxy()
        {
            Assert.NotNull(TestType_PrivateProxy.Proxy<TestType_IHelloService>());
        }

        [Fact]
        public static void Create_Using_PrivateProxyAndInternalService()
        {
            Assert.NotNull(TestType_PrivateProxy.Proxy<TestType_InternalInterfaceService>());
        }

        [Fact]
        public static void Create_Using_PrivateProxyAndInternalServiceWithExternalGenericArgument()
        {
            Assert.NotNull(TestType_PrivateProxy.Proxy<TestType_InternalInterfaceWithNonPublicExternalGenericArgument>());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_InternalProxy(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<TestType_InternalInterfaceService, InternalInvokeProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_ExternalNonPublicService(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<DispatchProxyTestDependency.TestType_IExternalNonPublicHiService, TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_InternalProxyWithExternalNonPublicBaseType(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<TestType_IHelloService, TestType_InternalProxyInternalBaseType>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_InternalServiceImplementingNonPublicExternalService(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<TestType_InternalInterfaceImplementsNonPublicExternalType, TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_InternalServiceWithGenericArgumentBeingNonPublicExternalService(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<TestType_InternalInterfaceWithNonPublicExternalGenericArgument, TestDispatchProxy>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Create_Using_InternalProxyWithBaseTypeImplementingServiceWithgenericArgumentBeingNonPublicExternalService(bool useGenericCreate)
        {
            Assert.NotNull(CreateHelper<TestType_IHelloService, TestType_InternalProxyImplementingInterfaceWithGenericArgumentBeingNonPublicExternalType>(useGenericCreate));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Receives_Correct_MethodInfo_And_Arguments(bool useGenericCreate)
        {
            bool wasInvoked = false;
            StringBuilder errorBuilder = new StringBuilder();

            // This Func is called whenever we call a method on the proxy.
            // This is where we validate it received the correct arguments and methods
            Func<MethodInfo, object[], object> invokeCallback = (method, args) =>
            {
                wasInvoked = true;

                if (method == null)
                {
                    string error = string.Format("Proxy for {0} was called with null method", typeof(TestType_IHelloService).Name);
                    errorBuilder.AppendLine(error);
                    return null;
                }
                else
                {
                    MethodInfo expectedMethod = typeof(TestType_IHelloService).GetTypeInfo().GetDeclaredMethod("Hello");
                    if (expectedMethod != method)
                    {
                        string error = string.Format("Proxy for {0} was called with incorrect method.  Expected = {1}, Actual = {2}",
                                                    typeof(TestType_IHelloService).Name, expectedMethod, method);
                        errorBuilder.AppendLine(error);
                        return null;
                    }
                }

                return "success";
            };

            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            Assert.NotNull(proxy);

            TestDispatchProxy dispatchProxy = proxy as TestDispatchProxy;
            Assert.NotNull(dispatchProxy);

            // Redirect Invoke to our own Func above
            dispatchProxy.CallOnInvoke = invokeCallback;

            // Calling this method now will invoke the Func above which validates correct method
            proxy.Hello("testInput");

            Assert.True(wasInvoked, "The invoke method was not called");
            Assert.True(errorBuilder.Length == 0, errorBuilder.ToString());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Receives_Correct_MethodInfo(bool useGenericCreate)
        {
            MethodInfo invokedMethod = null;

            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethod = method;
                return string.Empty;
            };

            proxy.Hello("testInput");

            MethodInfo expectedMethod = typeof(TestType_IHelloService).GetTypeInfo().GetDeclaredMethod("Hello");
            Assert.True(invokedMethod != null && expectedMethod == invokedMethod, string.Format("Invoke expected method {0} but actual was {1}", expectedMethod, invokedMethod));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Receives_Correct_Arguments(bool useGenericCreate)
        {
            object[] actualArgs = null;

            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                actualArgs = args;
                return string.Empty;
            };

            proxy.Hello("testInput");

            object[] expectedArgs = new object[] { "testInput" };
            Assert.True(actualArgs != null && actualArgs.Length == expectedArgs.Length,
                string.Format("Invoked expected object[] of length {0} but actual was {1}",
                                expectedArgs.Length, (actualArgs == null ? "null" : actualArgs.Length.ToString())));
            for (int i = 0; i < expectedArgs.Length; ++i)
            {
                Assert.True(expectedArgs[i].Equals(actualArgs[i]),
                    string.Format("Expected arg[{0}] = '{1}' but actual was '{2}'",
                    i, expectedArgs[i], actualArgs[i]));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Returns_Correct_Value(bool useGenericCreate)
        {
            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                return "testReturn";
            };

            string expectedResult = "testReturn";
            string actualResult = proxy.Hello(expectedResult);
            Assert.Equal(expectedResult, actualResult);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Multiple_Parameters_Receives_Correct_Arguments(bool useGenericCreate)
        {
            object[] invokedArgs = null;
            object[] expectedArgs = new object[] { (int)42, "testString", (double)5.0 };

            TestType_IMultipleParameterService proxy = CreateHelper<TestType_IMultipleParameterService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedArgs = args;
                return 0.0;
            };

            proxy.TestMethod((int)expectedArgs[0], (string)expectedArgs[1], (double)expectedArgs[2]);

            Assert.True(invokedArgs != null && invokedArgs.Length == expectedArgs.Length,
                        string.Format("Expected {0} arguments but actual was {1}",
                        expectedArgs.Length, invokedArgs == null ? "null" : invokedArgs.Length.ToString()));

            for (int i = 0; i < expectedArgs.Length; ++i)
            {
                Assert.True(expectedArgs[i].Equals(invokedArgs[i]),
                    string.Format("Expected arg[{0}] = '{1}' but actual was '{2}'",
                    i, expectedArgs[i], invokedArgs[i]));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Multiple_Parameters_Via_Params_Receives_Correct_Arguments(bool useGenericCreate)
        {
            object[] actualArgs = null;
            object[] invokedArgs = null;
            object[] expectedArgs = new object[] { 42, "testString", 5.0 };

            TestType_IMultipleParameterService proxy = CreateHelper<TestType_IMultipleParameterService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedArgs = args;
                return string.Empty;
            };

            proxy.ParamsMethod((int)expectedArgs[0], (string)expectedArgs[1], (double)expectedArgs[2]);

            // All separate params should have become a single object[1] array
            Assert.True(invokedArgs != null && invokedArgs.Length == 1,
                        string.Format("Expected single element object[] but actual was {0}",
                        invokedArgs == null ? "null" : invokedArgs.Length.ToString()));

            // That object[1] should contain an object[3] containing the args
            actualArgs = invokedArgs[0] as object[];
            Assert.True(actualArgs != null && actualArgs.Length == expectedArgs.Length,
                string.Format("Invoked expected object[] of length {0} but actual was {1}",
                                expectedArgs.Length, (actualArgs == null ? "null" : actualArgs.Length.ToString())));
            for (int i = 0; i < expectedArgs.Length; ++i)
            {
                Assert.True(expectedArgs[i].Equals(actualArgs[i]),
                    string.Format("Expected arg[{0}] = '{1}' but actual was '{2}'",
                    i, expectedArgs[i], actualArgs[i]));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Void_Returning_Method_Accepts_Null_Return(bool useGenericCreate)
        {
            MethodInfo invokedMethod = null;

            TestType_IOneWay proxy = CreateHelper<TestType_IOneWay, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethod = method;
                return null;
            };

            proxy.OneWay();

            MethodInfo expectedMethod = typeof(TestType_IOneWay).GetTypeInfo().GetDeclaredMethod("OneWay");
            Assert.True(invokedMethod != null && expectedMethod == invokedMethod, string.Format("Invoke expected method {0} but actual was {1}", expectedMethod, invokedMethod));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Same_Method_Multiple_Interfaces_Calls_Correct_Method(bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();

            TestType_IHelloService1And2 proxy = CreateHelper<TestType_IHelloService1And2, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                return null;
            };

            ((TestType_IHelloService)proxy).Hello("calling 1");
            ((TestType_IHelloService2)proxy).Hello("calling 2");

            Assert.True(invokedMethods.Count == 2, string.Format("Expected 2 method invocations but received {0}", invokedMethods.Count));

            MethodInfo expectedMethod = typeof(TestType_IHelloService).GetTypeInfo().GetDeclaredMethod("Hello");
            Assert.True(invokedMethods[0] != null && expectedMethod == invokedMethods[0], string.Format("First invoke should have been TestType_IHelloService.Hello but actual was {0}", invokedMethods[0]));

            expectedMethod = typeof(TestType_IHelloService2).GetTypeInfo().GetDeclaredMethod("Hello");
            Assert.True(invokedMethods[1] != null && expectedMethod == invokedMethods[1], string.Format("Second invoke should have been TestType_IHelloService2.Hello but actual was {0}", invokedMethods[1]));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Thrown_Exception_Rethrown_To_Caller(bool useGenericCreate)
        {
            Exception actualException = null;
            InvalidOperationException expectedException = new InvalidOperationException("testException");

            TestType_IHelloService proxy = CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                throw expectedException;
            };

            try
            {
                proxy.Hello("testCall");
            }
            catch (Exception e)
            {
                actualException = e;
            }

            Assert.Equal(expectedException, actualException);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Property_Setter_And_Getter_Invokes_Correct_Methods(bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();

            TestType_IPropertyService proxy = CreateHelper<TestType_IPropertyService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                return null;
            };


            proxy.ReadWrite = "testValue";
            string actualValue = proxy.ReadWrite;

            Assert.True(invokedMethods.Count == 2, string.Format("Expected 2 method invocations but received {0}", invokedMethods.Count));

            PropertyInfo propertyInfo = typeof(TestType_IPropertyService).GetTypeInfo().GetDeclaredProperty("ReadWrite");
            Assert.NotNull(propertyInfo);

            MethodInfo expectedMethod = propertyInfo.SetMethod;
            Assert.True(invokedMethods[0] != null && expectedMethod == invokedMethods[0], string.Format("First invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[0]));

            expectedMethod = propertyInfo.GetMethod;
            Assert.True(invokedMethods[1] != null && expectedMethod == invokedMethods[1], string.Format("Second invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[1]));

            Assert.Null(actualValue);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Init_Property_Setter_And_Getter_Invokes_Correct_Methods(bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();
            object[] invokedArgs = null;

            TestType_IInitPropertyService proxy = CreateHelper<TestType_IInitPropertyService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                invokedArgs ??= args;
                return "getterValue";
            };

            PropertyInfo propertyInfo = typeof(TestType_IInitPropertyService).GetProperty(nameof(TestType_IInitPropertyService.ReadInit));
            propertyInfo.SetValue(proxy, "testValue");
            string actualValue = proxy.ReadInit;

            Assert.Equal(new[] { propertyInfo.SetMethod, propertyInfo.GetMethod }, invokedMethods);
            Assert.Equal(new object[] { "testValue" }, invokedArgs);
            Assert.Equal("getterValue", actualValue);

            MethodInfo proxySetter = proxy.GetType().GetProperty(nameof(TestType_IInitPropertyService.ReadInit)).SetMethod;
            Assert.Equal(new[] { typeof(IsExternalInit) }, proxySetter.ReturnParameter.GetRequiredCustomModifiers());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Init_Property_Of_Generic_Interface_Invokes_Correct_Methods(bool useGenericCreate)
        {
            TestGenericInitPropertyRoundTrip(42, 43, useGenericCreate);
            TestGenericInitPropertyRoundTrip("testValue", "getterValue", useGenericCreate);
        }

        static void TestGenericInitPropertyRoundTrip<T>(T setValue, T getValue, bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();
            object[] invokedArgs = null;

            TestType_IGenericInitPropertyService<T> proxy = CreateHelper<TestType_IGenericInitPropertyService<T>, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                invokedArgs ??= args;
                return getValue;
            };

            PropertyInfo propertyInfo = typeof(TestType_IGenericInitPropertyService<T>).GetProperty(nameof(TestType_IGenericInitPropertyService<T>.ReadInit));
            propertyInfo.SetValue(proxy, setValue);
            T actualValue = proxy.ReadInit;

            Assert.Equal(new[] { propertyInfo.SetMethod, propertyInfo.GetMethod }, invokedMethods);
            Assert.Equal(new object[] { setValue }, invokedArgs);
            Assert.Equal(getValue, actualValue);

            MethodInfo proxySetter = proxy.GetType().GetProperty(nameof(TestType_IGenericInitPropertyService<T>.ReadInit)).SetMethod;
            Assert.Equal(new[] { typeof(IsExternalInit) }, proxySetter.ReturnParameter.GetRequiredCustomModifiers());
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public static void Invoke_Method_With_Optional_Custom_Modifier_Invokes_Correct_Method(bool onReturn, bool useGenericCreate)
        {
            // System.Reflection.Emit generates the method so that an optional custom modifier sits on its return type or parameter.
            Type[] modifiers = new[] { typeof(IsConst) };
            // A distinct assembly name per case: with a shared name, a proxy implemented an earlier case's interface.
            AssemblyBuilder ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"OptionalModifierBuilder_{onReturn}_{useGenericCreate}"), AssemblyBuilderAccess.Run);
            ModuleBuilder modb = ab.DefineDynamicModule("mod");
            TypeBuilder tb = modb.DefineType("TestType_IOptionalModifierService", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            tb.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.HasThis,
                typeof(int), null, onReturn ? modifiers : null,
                new[] { typeof(int) }, null, new[] { onReturn ? null : modifiers });
            Type interfaceType = tb.CreateType();
            MethodInfo interfaceMethod = interfaceType.GetMethod("Echo");

            object proxy = useGenericCreate ?
                typeof(DispatchProxy).GetRuntimeMethod("Create", Type.EmptyTypes).MakeGenericMethod(interfaceType, typeof(TestDispatchProxy)).Invoke(null, null) :
                DispatchProxy.Create(interfaceType, typeof(TestDispatchProxy));

            MethodInfo invokedMethod = null;
            object[] invokedArgs = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethod = method;
                invokedArgs = args;
                return 42;
            };

            object result = interfaceMethod.Invoke(proxy, new object[] { 7 });

            Assert.Equal(interfaceMethod, invokedMethod);
            Assert.Equal(new object[] { 7 }, invokedArgs);
            Assert.Equal(42, result);

            MethodInfo proxyMethod = proxy.GetType().GetMethod("Echo");
            Assert.Equal(onReturn ? modifiers : Type.EmptyTypes, proxyMethod.ReturnParameter.GetOptionalCustomModifiers());
            Assert.Equal(onReturn ? Type.EmptyTypes : modifiers, proxyMethod.GetParameters()[0].GetOptionalCustomModifiers());
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public static void Invoke_Method_With_Two_Custom_Modifiers_Of_One_Kind_Invokes_Correct_Method(bool isOptional, bool onReturn)
        {
            // System.Reflection.Emit generates the method so that two required or two optional custom modifiers sit on its return type or parameter.
            Type[] modifiers = new[] { typeof(IsVolatile), typeof(IsConst) };
            Type[] returnModifiers = onReturn ? modifiers : null;
            Type[][] parameterModifiers = new[] { onReturn ? null : modifiers };
            AssemblyBuilder ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"TwoModifiersBuilder_{isOptional}_{onReturn}"), AssemblyBuilderAccess.Run);
            ModuleBuilder modb = ab.DefineDynamicModule("mod");
            TypeBuilder tb = modb.DefineType("TestType_ITwoModifiersService", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            tb.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.HasThis,
                typeof(int), isOptional ? null : returnModifiers, isOptional ? returnModifiers : null,
                new[] { typeof(int) }, isOptional ? null : parameterModifiers, isOptional ? parameterModifiers : null);
            Type interfaceType = tb.CreateType();
            MethodInfo interfaceMethod = interfaceType.GetMethod("Echo");
            ParameterInfo interfaceModified = onReturn ? interfaceMethod.ReturnParameter : interfaceMethod.GetParameters()[0];
            Assert.Equal(2, (isOptional ? interfaceModified.GetOptionalCustomModifiers() : interfaceModified.GetRequiredCustomModifiers()).Length);

            object proxy = DispatchProxy.Create(interfaceType, typeof(TestDispatchProxy));

            AssertEchoInvokesProxy(interfaceMethod, proxy, new object[] { 7 });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Method_With_Custom_Modifiers_On_Return_And_Parameters_Invokes_Correct_Method(bool useGenericCreate)
        {
            // System.Reflection.Emit generates the method so that required and optional custom modifiers sit on its return type and its second parameter, and none on its first.
            AssemblyBuilder ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"MixedModifiersBuilder_{useGenericCreate}"), AssemblyBuilderAccess.Run);
            ModuleBuilder modb = ab.DefineDynamicModule("mod");
            TypeBuilder tb = modb.DefineType("TestType_IMixedModifiersService", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            tb.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.HasThis,
                typeof(int), new[] { typeof(IsVolatile) }, new[] { typeof(IsConst) },
                new[] { typeof(int), typeof(int) },
                new[] { null, new[] { typeof(IsVolatile) } },
                new[] { null, new[] { typeof(IsConst), typeof(IsLong) } });
            Type interfaceType = tb.CreateType();
            MethodInfo interfaceMethod = interfaceType.GetMethod("Echo");
            Assert.Equal(2, interfaceMethod.GetParameters()[1].GetOptionalCustomModifiers().Length);

            object proxy = useGenericCreate ?
                typeof(DispatchProxy).GetRuntimeMethod("Create", Type.EmptyTypes).MakeGenericMethod(interfaceType, typeof(TestDispatchProxy)).Invoke(null, null) :
                DispatchProxy.Create(interfaceType, typeof(TestDispatchProxy));

            AssertEchoInvokesProxy(interfaceMethod, proxy, new object[] { 7, 8 });
        }

        [Fact]
        public static void Invoke_Method_With_Custom_Modifiers_From_PersistedAssemblyBuilder_Invokes_Correct_Method()
        {
            // PersistedAssemblyBuilder writes the interface, so the proxy's signature must match one the runtime's AssemblyBuilder didn't write.
            Type[] required = new[] { typeof(IsConst), typeof(IsVolatile) };
            Type[] optional = new[] { typeof(IsLong), typeof(IsBoxed) };
            PersistedAssemblyBuilder ab = new PersistedAssemblyBuilder(new AssemblyName("PersistedModifiersBuilder"), typeof(object).Assembly);
            TypeBuilder tb = ab.DefineDynamicModule("mod").DefineType("TestType_IPersistedModifiersService", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            tb.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.HasThis,
                typeof(int), required, optional,
                new[] { typeof(int) }, new[] { required }, new[] { optional });
            tb.CreateType();
            using MemoryStream stream = new MemoryStream();
            ab.Save(stream);
            stream.Position = 0;
            Type interfaceType = AssemblyLoadContext.Default.LoadFromStream(stream).GetType("TestType_IPersistedModifiersService");
            MethodInfo interfaceMethod = interfaceType.GetMethod("Echo");
            foreach (ParameterInfo parameter in new[] { interfaceMethod.ReturnParameter, interfaceMethod.GetParameters()[0] })
            {
                Assert.Equal(required, parameter.GetRequiredCustomModifiers());
                Assert.Equal(optional, parameter.GetOptionalCustomModifiers());
            }

            object proxy = DispatchProxy.Create(interfaceType, typeof(TestDispatchProxy));

            AssertEchoInvokesProxy(interfaceMethod, proxy, new object[] { 7 });
        }

        private static void AssertEchoInvokesProxy(MethodInfo interfaceMethod, object proxy, object[] args)
        {
            MethodInfo invokedMethod = null;
            object[] invokedArgs = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, actualArgs) =>
            {
                invokedMethod = method;
                invokedArgs = actualArgs;
                return 42;
            };

            object result = interfaceMethod.Invoke(proxy, args);

            Assert.Equal(interfaceMethod, invokedMethod);
            Assert.Equal(args, invokedArgs);
            Assert.Equal(42, result);

            MethodInfo proxyMethod = proxy.GetType().GetMethod(interfaceMethod.Name);
            ParameterInfo[] interfaceParameters = interfaceMethod.GetParameters();
            ParameterInfo[] proxyParameters = proxyMethod.GetParameters();
            Assert.Equal(interfaceMethod.ReturnParameter.GetRequiredCustomModifiers(), proxyMethod.ReturnParameter.GetRequiredCustomModifiers());
            Assert.Equal(interfaceMethod.ReturnParameter.GetOptionalCustomModifiers(), proxyMethod.ReturnParameter.GetOptionalCustomModifiers());
            for (int i = 0; i < interfaceParameters.Length; i++)
            {
                Assert.Equal(interfaceParameters[i].GetRequiredCustomModifiers(), proxyParameters[i].GetRequiredCustomModifiers());
                Assert.Equal(interfaceParameters[i].GetOptionalCustomModifiers(), proxyParameters[i].GetOptionalCustomModifiers());
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Proxy_Declares_Interface_Properties(bool useGenericCreate)
        {
            TestType_IPropertyService proxy = CreateHelper<TestType_IPropertyService, TestDispatchProxy>(useGenericCreate);
            PropertyInfo propertyInfo = proxy.GetType().GetTypeInfo().GetDeclaredProperty("ReadWrite");
            Assert.NotNull(propertyInfo);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Proxy_Declares_Interface_Static_Virtual_Properties(bool useGenericCreate)
        {
            TestType_IStaticVirtualPropertyService proxy = CreateHelper<TestType_IStaticVirtualPropertyService, TestDispatchProxy>(useGenericCreate);
            PropertyInfo? propertyInfo = proxy.GetType().GetTypeInfo().GetDeclaredProperty(nameof(TestType_IStaticVirtualPropertyService.TestProperty));
            Assert.NotNull(propertyInfo);
            Assert.True(propertyInfo.GetMethod!.IsStatic);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Proxy_Declares_Interface_Static_Virtual_Methods(bool useGenericCreate)
        {
            TestType_IStaticVirtualMethodService proxy = CreateHelper<TestType_IStaticVirtualMethodService, TestDispatchProxy>(useGenericCreate);
            MethodInfo? methodInfo = proxy.GetType().GetTypeInfo().GetDeclaredMethod(nameof(TestType_IStaticVirtualMethodService.TestMethod));
            Assert.NotNull(methodInfo);
            Assert.True(methodInfo.IsStatic);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Static_Virtual_Method_Throws_NotSupportedException(bool useGenericCreate)
        {
            TestType_IStaticVirtualMethodService proxy = CreateHelper<TestType_IStaticVirtualMethodService, TestDispatchProxy>(useGenericCreate);
            MethodInfo? methodInfo = proxy.GetType().GetTypeInfo().GetDeclaredMethod(nameof(TestType_IStaticVirtualMethodService.TestMethod));
            Assert.NotNull(methodInfo);
            Assert.Throws<NotSupportedException>(() => methodInfo.Invoke(proxy, BindingFlags.DoNotWrapExceptions, null, null, null));
        }

#if NET
        [Fact]
        public static void Invoke_Event_Add_And_Remove_And_Raise_Invokes_Correct_Methods_Generic_And_Non_Generic_Tests()
        {
            // C# cannot emit raise_Xxx method for the event, so we must use System.Reflection.Emit to generate such event.
            AssemblyBuilder ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("EventBuilder"), AssemblyBuilderAccess.Run);
            ModuleBuilder modb = ab.DefineDynamicModule("mod");
            TypeBuilder tb = modb.DefineType($"TestType_IEventService", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            EventBuilder eb = tb.DefineEvent("AddRemoveRaise", EventAttributes.None, typeof(EventHandler));
            eb.SetAddOnMethod(tb.DefineMethod("add_AddRemoveRaise", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), new Type[] { typeof(EventHandler) }));
            eb.SetRemoveOnMethod(tb.DefineMethod("remove_AddRemoveRaise", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), new Type[] { typeof(EventHandler) }));
            eb.SetRaiseMethod(tb.DefineMethod("raise_AddRemoveRaise", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), new Type[] { typeof(EventArgs) }));
            TypeInfo ieventServiceTypeInfo = tb.CreateTypeInfo();

            Invoke_Event_Add_And_Remove_And_Raise_Invokes_Correct_Methods(ieventServiceTypeInfo, true);
            Invoke_Event_Add_And_Remove_And_Raise_Invokes_Correct_Methods(ieventServiceTypeInfo, false);
        }

        static void Invoke_Event_Add_And_Remove_And_Raise_Invokes_Correct_Methods(TypeInfo ieventServiceTypeInfo, bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();
            object proxy;
            if (useGenericCreate)
            {
                proxy =
                    typeof(DispatchProxy)
                    .GetRuntimeMethod("Create", Type.EmptyTypes).MakeGenericMethod(ieventServiceTypeInfo.AsType(), typeof(TestDispatchProxy))
                    .Invoke(null, null);
            }
            else
            {
                proxy = typeof(DispatchProxy)
                    .GetRuntimeMethod("Create", new Type[] { typeof(Type), typeof(Type) })!
                    .Invoke(null, new object[] { ieventServiceTypeInfo.AsType(), typeof(TestDispatchProxy) });
            }

            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                return null;
            };

            EventHandler handler = new EventHandler((sender, e) => { });

            proxy.GetType().GetRuntimeMethods().Single(m => m.Name == "add_AddRemoveRaise").Invoke(proxy, new object[] { handler });
            proxy.GetType().GetRuntimeMethods().Single(m => m.Name == "raise_AddRemoveRaise").Invoke(proxy, new object[] { EventArgs.Empty });
            proxy.GetType().GetRuntimeMethods().Single(m => m.Name == "remove_AddRemoveRaise").Invoke(proxy, new object[] { handler });

            Assert.True(invokedMethods.Count == 3, String.Format("Expected 3 method invocations but received {0}", invokedMethods.Count));

            EventInfo eventInfo = ieventServiceTypeInfo.GetDeclaredEvent("AddRemoveRaise");
            Assert.NotNull(eventInfo);

            MethodInfo expectedMethod = eventInfo.AddMethod;
            Assert.True(invokedMethods[0] != null && expectedMethod == invokedMethods[0], String.Format("First invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[0]));

            expectedMethod = eventInfo.RaiseMethod;
            Assert.True(invokedMethods[1] != null && expectedMethod == invokedMethods[1], String.Format("Second invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[1]));

            expectedMethod = eventInfo.RemoveMethod;
            Assert.True(invokedMethods[2] != null && expectedMethod == invokedMethods[2], String.Format("Third invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[1]));
        }
#endif

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Proxy_Declares_Interface_Events(bool useGenericCreate)
        {
            TestType_IEventService proxy = CreateHelper<TestType_IEventService, TestDispatchProxy>(useGenericCreate);
            EventInfo eventInfo = proxy.GetType().GetTypeInfo().GetDeclaredEvent("AddRemove");
            Assert.NotNull(eventInfo);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Indexer_Setter_And_Getter_Invokes_Correct_Methods(bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();

            TestType_IIndexerService proxy = CreateHelper<TestType_IIndexerService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                return null;
            };

            proxy["key"] = "testValue";
            string actualValue = proxy["key"];

            Assert.True(invokedMethods.Count == 2, string.Format("Expected 2 method invocations but received {0}", invokedMethods.Count));

            PropertyInfo propertyInfo = typeof(TestType_IIndexerService).GetTypeInfo().GetDeclaredProperty("Item");
            Assert.NotNull(propertyInfo);

            MethodInfo expectedMethod = propertyInfo.SetMethod;
            Assert.True(invokedMethods[0] != null && expectedMethod == invokedMethods[0], string.Format("First invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[0]));

            expectedMethod = propertyInfo.GetMethod;
            Assert.True(invokedMethods[1] != null && expectedMethod == invokedMethods[1], string.Format("Second invoke should have been {0} but actual was {1}",
                            expectedMethod.Name, invokedMethods[1]));

            Assert.Null(actualValue);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Proxy_Declares_Interface_Indexers(bool useGenericCreate)
        {
            TestType_IIndexerService proxy = CreateHelper<TestType_IIndexerService, TestDispatchProxy>(useGenericCreate);
            PropertyInfo propertyInfo = proxy.GetType().GetTypeInfo().GetDeclaredProperty("Item");
            Assert.NotNull(propertyInfo);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Init_Indexer_Setter_And_Getter_Invokes_Correct_Methods(bool useGenericCreate)
        {
            List<MethodInfo> invokedMethods = new List<MethodInfo>();
            List<object[]> invokedArgs = new List<object[]>();

            TestType_IInitIndexerService proxy = CreateHelper<TestType_IInitIndexerService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethods.Add(method);
                invokedArgs.Add(args);
                return "getterValue";
            };

            PropertyInfo propertyInfo = typeof(TestType_IInitIndexerService).GetProperty("Item");
            propertyInfo.SetValue(proxy, "testValue", new object[] { "key" });
            string actualValue = proxy["key"];

            Assert.Equal(new[] { propertyInfo.SetMethod, propertyInfo.GetMethod }, invokedMethods);
            Assert.Equal(new object[] { "key", "testValue" }, invokedArgs[0]);
            Assert.Equal(new object[] { "key" }, invokedArgs[1]);
            Assert.Equal("getterValue", actualValue);

            MethodInfo proxySetter = proxy.GetType().GetProperty("Item").SetMethod;
            Assert.Equal(new[] { typeof(IsExternalInit) }, proxySetter.ReturnParameter.GetRequiredCustomModifiers());
        }

        static void TestGenericMethodRoundTrip<T>(T testValue, bool useGenericCreate)
        {
            var proxy = CreateHelper<TypeType_GenericMethod, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (mi, a) =>
            {
                Assert.True(mi.IsGenericMethod);
                Assert.False(mi.IsGenericMethodDefinition);
                Assert.Equal(1, mi.GetParameters().Length);
                Assert.Equal(typeof(T), mi.GetParameters()[0].ParameterType);
                Assert.Equal(typeof(T), mi.ReturnType);
                return a[0];
            };
            Assert.Equal(proxy.Echo(testValue), testValue);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Generic_Method(bool useGenericCreate)
        {
            //string
            TestGenericMethodRoundTrip("asdf", useGenericCreate);
            //reference type
            TestGenericMethodRoundTrip(new Version(1, 0, 0, 0), useGenericCreate);
            //value type
            TestGenericMethodRoundTrip(42, useGenericCreate);
            //enum type
            TestGenericMethodRoundTrip(DayOfWeek.Monday, useGenericCreate);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Ref_Out_In_Method(bool useGenericCreate)
        {
            string value = "Hello";

            TestRefOutInInvocation(p => p.InAttribute(value), "Hello", useGenericCreate);
            TestRefOutInInvocation(p => p.InAttribute_OutAttribute(value), "Hello", useGenericCreate);
            TestRefOutInInvocation(p => p.InAttribute_Ref(ref value), "Hello", useGenericCreate);
            TestRefOutInInvocation(p => p.Out(out _), null, useGenericCreate);
            TestRefOutInInvocation(p => p.OutAttribute(value), "Hello", useGenericCreate);
            TestRefOutInInvocation(p => p.Ref(ref value), "Hello", useGenericCreate);
            TestRefOutInInvocation(p => p.In(in value), "Hello", useGenericCreate);
        }

        private static void TestRefOutInInvocation(Action<TestType_IOut_Ref> invocation, string expected, bool useGenericCreate)
        {
            var proxy = CreateHelper<TestType_IOut_Ref, TestDispatchProxy>(useGenericCreate);

            string result = "Failed";

            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                result = args[0] as string;
                return null;
            };

            invocation(proxy);

            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Pointer_Parameter_Receives_Pointer(bool useGenericCreate)
        {
            int value = 42;
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);

            object received = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                received = args[0];
                return null;
            };

            // SAFETY: To be audited
            unsafe
            {
                proxy.Echo(&value);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)(&value), (nint)Pointer.Unbox(received));
            }

            long longValue = 42;
            // SAFETY: To be audited
            unsafe
            {
                proxy.EchoGeneric(&longValue);
                Assert.Equal(typeof(long*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)(&longValue), (nint)Pointer.Unbox(received));

                proxy.EchoGeneric<long>(null);
                Assert.Equal(typeof(long*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));

                received = "Failed";
                proxy.Echo(null);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Pointer_Return_Accepts_Pointer_IntPtr_And_Null(bool useGenericCreate)
        {
            int value = 42;
            int* p = &value;
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);

            object result = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) => result;

            // SAFETY: To be audited
            unsafe
            {
                result = Pointer.Box(p, typeof(int*));
                Assert.Equal((nint)p, (nint)proxy.Echo(null));

                result = (IntPtr)p;
                Assert.Equal((nint)p, (nint)proxy.Echo(null));

                result = null;
                Assert.Equal(0, (nint)proxy.Echo(null));

                result = Pointer.Box(null, typeof(int*));
                Assert.Equal(0, (nint)proxy.Echo(p));

                result = IntPtr.Zero;
                Assert.Equal(0, (nint)proxy.Echo(p));

                result = Pointer.Box((uint*)p, typeof(uint*));
                Assert.Equal((nint)p, (nint)proxy.Echo(null));

                result = Pointer.Box((long*)p, typeof(long*));
            }
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Echo(null);
                }
            });

            // SAFETY: To be audited
            unsafe
            {
                result = Pointer.Box(p, typeof(void*));
            }
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Echo(null);
                }
            });

            result = 42;
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Echo(null);
                }
            });

            result = "42";
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Echo(null);
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Ref_Out_Pointer_Parameter(bool useGenericCreate)
        {
            int* values = stackalloc int[3];
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);

            object received = "Failed";
            object written = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                received = args[0];
                args[0] = written;
                return null;
            };

            int* p = values;
            // SAFETY: To be audited
            unsafe
            {
                written = Pointer.Box(values + 1, typeof(int*));
                proxy.Ref(ref p);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)values, (nint)Pointer.Unbox(received));
                Assert.Equal((nint)(values + 1), (nint)p);

                written = (IntPtr)(values + 2);
                proxy.Ref(ref p);
                Assert.Equal((nint)(values + 1), (nint)Pointer.Unbox(received));
                Assert.Equal((nint)(values + 2), (nint)p);

                written = null;
                proxy.Ref(ref p);
                Assert.Equal(0, (nint)p);

                proxy.Ref(ref p);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));

                written = Pointer.Box((long*)values, typeof(long*));
            }
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Ref(ref p);
                }
            });

            written = 42;
            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    proxy.Ref(ref p);
                }
            });

            written = (IntPtr)(values + 1);
            // SAFETY: To be audited
            unsafe
            {
                proxy.Out(out p);
                Assert.Equal((nint)(values + 1), (nint)p);

                written = Pointer.Box(values, typeof(int*));
                proxy.Out(out p);
                Assert.Null(received);
                Assert.Equal((nint)values, (nint)p);

                written = null;
                proxy.Out(out p);
            }
            Assert.Equal(0, (nint)p);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Pointer_Method_Forwarded_To_MethodInfo_Invoke(bool useGenericCreate)
        {
            int* ints = stackalloc int[2];
            long* longs = stackalloc long[2];
            var target = new TestType_PointerService();
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) => method.Invoke(target, args);

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal((nint)(ints + 1), (nint)proxy.Echo(ints));
                Assert.Equal((nint)(longs + 1), (nint)proxy.EchoGeneric(longs));
                Assert.Equal(sizeof(int), (nint)proxy.Echo(null));
                Assert.Equal((nint)((byte*)ints + 1), (nint)proxy.EchoVoid(ints));
                Assert.Equal((nint)(&ints + 1), (nint)proxy.EchoPointerPointer(&ints));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Void_Pointer_Double_Pointer_And_In_Pointer(bool useGenericCreate)
        {
            int value = 42;
            int* p = &value;
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);

            object received = null;
            object result = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                received = args[0];
                return result;
            };

            // SAFETY: To be audited
            unsafe
            {
                result = Pointer.Box(p, typeof(void*));
                Assert.Equal((nint)p, (nint)proxy.EchoVoid(p));
                Assert.Equal(typeof(void*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)p, (nint)Pointer.Unbox(received));

                result = Pointer.Box(p, typeof(int*));
                Assert.Equal((nint)p, (nint)proxy.EchoVoid(null));
                Assert.Equal(typeof(void*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));

                result = Pointer.Box(&p, typeof(int**));
                Assert.Equal((nint)(&p), (nint)proxy.EchoPointerPointer(&p));
                Assert.Equal(typeof(int**), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)(&p), (nint)Pointer.Unbox(received));

                proxy.EchoPointerPointer(null);
                Assert.Equal(typeof(int**), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));

                result = null;
                proxy.In(in p);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)(&value), (nint)Pointer.Unbox(received));
            }
            Assert.Equal((nint)(&value), (nint)p);

            int* nullPointer = null;
            // SAFETY: To be audited
            unsafe
            {
                proxy.In(in nullPointer);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal(0, (nint)Pointer.Unbox(received));
            }
            Assert.Equal(0, (nint)nullPointer);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Pointer_Parameter_In_Another_AssemblyLoadContext(bool useGenericCreate)
        {
            EchoPointerThroughProxy(useGenericCreate);

            // Each new load context gets its own proxy assembly. Of the three proxies below, the first only
            // boxes a pointer, which needs no access to UnboxPointer; the second unboxes only a returned pointer
            // and the third only a ref pointer written back, so each must add that access to its own assembly.
            InvokeInNewAssemblyLoadContext(nameof(PassPointerThroughProxy), useGenericCreate);
            InvokeInNewAssemblyLoadContext(nameof(ReturnPointerThroughProxy), useGenericCreate);
            InvokeInNewAssemblyLoadContext(nameof(WriteBackPointerThroughProxy), useGenericCreate);
        }

        private static void InvokeInNewAssemblyLoadContext(string methodName, bool useGenericCreate) =>
            new AssemblyLoadContext(methodName)
                .LoadFromAssemblyPath(typeof(DispatchProxyTests).Assembly.Location)
                .GetType(typeof(DispatchProxyTests).FullName, true)
                .GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { useGenericCreate });

        private static void EchoPointerThroughProxy(bool useGenericCreate)
        {
            int value = 42;
            TestType_IPointerService proxy = CreateHelper<TestType_IPointerService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) => args[0];
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal((nint)(&value), (nint)proxy.Echo(&value));
            }
        }

        private static void PassPointerThroughProxy(bool useGenericCreate)
        {
            int value = 42;
            object received = null;
            TestType_IPointerArgumentService proxy = CreateHelper<TestType_IPointerArgumentService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                received = args[0];
                return null;
            };
            // SAFETY: To be audited
            unsafe
            {
                proxy.Set(&value);
                Assert.Equal(typeof(int*), Assert.IsType<Pointer>(received).PointerType);
                Assert.Equal((nint)(&value), (nint)Pointer.Unbox(received));
            }
        }

        private static void ReturnPointerThroughProxy(bool useGenericCreate)
        {
            int value = 42;
            object result;
            // SAFETY: To be audited
            unsafe
            {
                result = Pointer.Box(&value, typeof(int*));
            }
            TestType_IPointerReturnService proxy = CreateHelper<TestType_IPointerReturnService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) => result;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal((nint)(&value), (nint)proxy.Get());
            }
        }

        private static void WriteBackPointerThroughProxy(bool useGenericCreate)
        {
            int value = 42;
            int* p = null;
            object written;
            // SAFETY: To be audited
            unsafe
            {
                written = Pointer.Box(&value, typeof(int*));
            }
            TestType_IPointerRefService proxy = CreateHelper<TestType_IPointerRefService, TestDispatchProxy>(useGenericCreate);
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                args[0] = written;
                return null;
            };
            // SAFETY: To be audited
            unsafe
            {
                proxy.Ref(ref p);
            }
            Assert.Equal((nint)(&value), (nint)p);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_RefReadOnly_Return_Method(bool useGenericCreate)
        {
            TestType_IRefReadOnlyReturnService proxy = CreateHelper<TestType_IRefReadOnlyReturnService, TestDispatchProxy>(useGenericCreate);
            object returnValue = null;
            bool echoArgument = true;
            MethodInfo invokedMethod = null;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethod = method;
                return method.IsGenericMethod && echoArgument ? args[0] : returnValue;
            };

            returnValue = 42;
            ref readonly int intRef = ref proxy.GetInt();
            Assert.Equal(nameof(TestType_IRefReadOnlyReturnService.GetInt), invokedMethod.Name);
            Assert.Equal(42, intRef);

            returnValue = 43;
            Assert.Equal(43, proxy.GetInt());
            Assert.Equal(42, intRef);

            Assert.Equal(43, proxy.ReadOnlyProperty);
            Assert.Equal("get_" + nameof(TestType_IRefReadOnlyReturnService.ReadOnlyProperty), invokedMethod.Name);

            Assert.Equal(43, proxy.GetNullableInt());
            returnValue = null;
            Assert.Null(proxy.GetNullableInt());

            Guid guid = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e");
            returnValue = guid;
            Assert.Equal(guid, proxy.GetGuid());

            returnValue = "Hello";
            Assert.Equal("Hello", proxy.GetString());
            returnValue = null;
            Assert.Null(proxy.GetString());

            Assert.Equal("Hello", proxy.Echo("Hello"));
            Assert.Equal(42, proxy.Echo(42));
            Assert.Equal(DayOfWeek.Monday, proxy.Echo(DayOfWeek.Monday));

            returnValue = "Hello";
            Assert.Throws<InvalidCastException>(() => proxy.GetInt());
            returnValue = 42;
            Assert.Throws<InvalidCastException>(() => proxy.GetString());
            returnValue = null;
            Assert.Throws<NullReferenceException>(() => proxy.GetInt());

            echoArgument = false;
            returnValue = "Hello";
            Assert.Throws<InvalidCastException>(() => proxy.Echo(42));
            returnValue = 42;
            Assert.Throws<InvalidCastException>(() => proxy.Echo("Hello"));
            returnValue = null;
            Assert.Throws<NullReferenceException>(() => proxy.Echo(42));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Invoke_Ref_Return_Method(bool useGenericCreate)
        {
            TestType_IRefReturnService proxy = CreateHelper<TestType_IRefReturnService, TestDispatchProxy>(useGenericCreate);
            MethodInfo invokedMethod = null;
            object returnValue = 42;
            ((TestDispatchProxy)proxy).CallOnInvoke = (method, args) =>
            {
                invokedMethod = method;
                return returnValue;
            };

            ref int intRef = ref proxy.GetInt();
            Assert.Equal(nameof(TestType_IRefReturnService.GetInt), invokedMethod.Name);
            Assert.Equal(42, intRef);

            intRef = 5;
            Assert.Equal(42, (int)returnValue);
            ref int secondRef = ref proxy.GetInt();
            Assert.Equal(42, secondRef);
            Assert.Equal(5, intRef);
        }

        private static TestType_IHelloService CreateTestHelloProxy(bool useGenericCreate) =>
            CreateHelper<TestType_IHelloService, TestDispatchProxy>(useGenericCreate);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Test_Unloadability(bool useGenericCreate)
        {
            if (typeof(DispatchProxyTests).Assembly.Location == "")
                return;

            WeakReference wr = CreateProxyInUnloadableAlc(useGenericCreate);

            for (int i = 0; i < 10 && wr.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(wr.IsAlive, "The ALC could not be unloaded.");

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference CreateProxyInUnloadableAlc(bool useGenericCreate)
            {
                var alc = new AssemblyLoadContext(nameof(Test_Unloadability), true);
                alc.LoadFromAssemblyPath(typeof(DispatchProxyTests).Assembly.Location)
                    .GetType(typeof(DispatchProxyTests).FullName, true)
                    .GetMethod(nameof(CreateTestHelloProxy), BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { useGenericCreate });
                return new WeakReference(alc);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public static void Test_Unloadability_Collects_Proxy_Base_Type(bool interfaceFromDefaultAlc, bool useGenericCreate)
        {
            // Track a type of the collectible ALC with resurrection: a short weak reference to the ALC
            // clears when the ALC becomes finalizer-reachable, before its types are collected.
            WeakReference wr = CreateProxyInUnloadableAlc(interfaceFromDefaultAlc, useGenericCreate);

            for (int i = 0; i < 10 && wr.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(wr.IsAlive, "The proxy base type could not be collected.");

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference CreateProxyInUnloadableAlc(bool interfaceFromDefaultAlc, bool useGenericCreate)
            {
                Assembly assembly = new AssemblyLoadContext(nameof(Test_Unloadability_Collects_Proxy_Base_Type), true)
                    .LoadFromAssemblyPath(typeof(DispatchProxyTests).Assembly.Location);
                Type proxyType = assembly.GetType(typeof(TestDispatchProxy).FullName, true);
                Type interfaceType = interfaceFromDefaultAlc
                    ? typeof(IDisposable)
                    : assembly.GetType(typeof(TestType_IHelloService).FullName, true);

                CreateProxyFromTypes(interfaceType, proxyType, useGenericCreate);
                return new WeakReference(proxyType, trackResurrection: true);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void Test_Multiple_AssemblyLoadContexts(bool useGenericCreate)
        {
            if (typeof(DispatchProxyTests).Assembly.Location == "")
                return;

            object proxyDefaultAlc = CreateTestDispatchProxy(typeof(TestDispatchProxy), useGenericCreate);
            Assert.True(proxyDefaultAlc.GetType().IsAssignableTo(typeof(TestDispatchProxy)));

            Type proxyCustomAlcType =
                new AssemblyLoadContext(nameof(Test_Multiple_AssemblyLoadContexts))
                    .LoadFromAssemblyPath(typeof(DispatchProxyTests).Assembly.Location)
                    .GetType(typeof(TestDispatchProxy).FullName, true);

            object proxyCustomAlc = CreateTestDispatchProxy(proxyCustomAlcType, useGenericCreate);
            Assert.True(proxyCustomAlc.GetType().IsAssignableTo(proxyCustomAlcType));

            static object CreateTestDispatchProxy(Type type, bool useGenericCreate)
            {
                if (useGenericCreate)
                {
                    return typeof(DispatchProxy)
                           // It has to be a type shared in both ALCs.
                           .GetMethod("Create", Type.EmptyTypes).MakeGenericMethod(typeof(IDisposable), type)
                           .Invoke(null, null);
                }
                else
                {
                    return typeof(DispatchProxy)
                           .GetMethod("Create", new Type[] { typeof(Type), typeof(Type) })!
                           .Invoke(null, new object[] { typeof(IDisposable), type });
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [InlineData(false)]
        [InlineData(true)]
        public static void Test_Interface_From_Multiple_AssemblyLoadContexts(bool useGenericCreate)
        {
            string interfaceAssemblyPath = typeof(DispatchProxyTestDependency.TestType_IExternalNonPublicHiService).Assembly.Location;

            Type interfaceType1 = LoadInterfaceType(new AssemblyLoadContext(nameof(Test_Interface_From_Multiple_AssemblyLoadContexts) + "1"));
            Type interfaceType2 = LoadInterfaceType(new AssemblyLoadContext(nameof(Test_Interface_From_Multiple_AssemblyLoadContexts) + "2"));
            Assert.NotSame(interfaceType1, interfaceType2);

            object proxy1 = CreateProxyFromTypes(interfaceType1, typeof(TestDispatchProxy), useGenericCreate);
            object proxy2 = CreateProxyFromTypes(interfaceType2, typeof(TestDispatchProxy), useGenericCreate);

            Assert.True(interfaceType1.IsInstanceOfType(proxy1));
            Assert.False(interfaceType2.IsInstanceOfType(proxy1));
            Assert.True(interfaceType2.IsInstanceOfType(proxy2));
            Assert.False(interfaceType1.IsInstanceOfType(proxy2));

            ((TestDispatchProxy)proxy2).CallOnInvoke = (method, args) => method.Name + " " + args[0];
            Assert.Equal("Hi there", interfaceType2.GetMethod("Hi").Invoke(proxy2, new object[] { "there" }));

            Type LoadInterfaceType(AssemblyLoadContext alc) =>
                alc.LoadFromAssemblyPath(interfaceAssemblyPath)
                    .GetType(typeof(DispatchProxyTestDependency.TestType_IExternalNonPublicHiService).FullName, true);
        }

        private static object CreateProxyFromTypes(Type interfaceType, Type proxyType, bool useGenericCreate)
        {
            if (useGenericCreate)
            {
                return typeof(DispatchProxy)
                       .GetMethod("Create", Type.EmptyTypes).MakeGenericMethod(interfaceType, proxyType)
                       .Invoke(null, null);
            }

            return DispatchProxy.Create(interfaceType, proxyType);
        }

        [Fact]
        public static void Test_Multiple_AssemblyLoadContextsWithBadName()
        {
            if (typeof(DispatchProxyTests).Assembly.Location == "")
                return;

            Assembly assembly = Assembly.LoadFile(typeof(DispatchProxyTests).Assembly.Location);
            Type type = assembly.GetType(typeof(DispatchProxyTests).FullName);
            MethodInfo method = type.GetMethod(nameof(Demo), BindingFlags.NonPublic | BindingFlags.Static);
            Assert.True((bool)method.Invoke(null, null));
        }

        internal static bool Demo()
        {
            TestType_IHelloService proxy = DispatchProxy.Create<TestType_IHelloService, InternalInvokeProxy>();
            proxy.Hello("Hello");
            return true;
        }

        private static TInterface CreateHelper<TInterface, TProxy>(bool useGenericCreate) where TProxy : DispatchProxy
        {
            if (useGenericCreate)
            {
                return DispatchProxy.Create<TInterface, TProxy>();
            }

            return (TInterface)DispatchProxy.Create(typeof(TInterface), typeof(TProxy));
        }
    }
}
