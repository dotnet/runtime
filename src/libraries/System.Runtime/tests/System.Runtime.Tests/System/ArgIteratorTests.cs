// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace System.Tests
{
    public static class ArgIteratorTests
    {
        [ActiveIssue("https://github.com/dotnet/runtime/issues/39343", TestPlatforms.Browser | TestPlatforms.Wasi)]
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        public static void ArgIterator_GetRemainingCount_GetNextArg()
        {
            object[] result = GetAllArgs("a", "r", "g", "s", __arglist(true, "hello", 0.42));
            Assert.Equal(new object[] {"a", "r", "g", "s", true, "hello", 0.42}, result);
        }

        private static object[] GetAllArgs(Object arg0, Object arg1, Object arg2, Object arg3, __arglist)
        {
            ArgIterator args = new ArgIterator(__arglist);
            int argCount = args.GetRemainingCount() + 4;
            object[] objArgs = new Object[argCount];

            // Handle the hard-coded arguments
            objArgs[0] = arg0;
            objArgs[1] = arg1;
            objArgs[2] = arg2;
            objArgs[3] = arg3;

            // Walk all of the args in the variable part of the argument list.
            for (int i = 4; i < argCount; i++)
            {
                objArgs[i] = TypedReference.ToObject(args.GetNextArg());
            }
            args.End();

            return objArgs;
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        public static void ArgIterator_GetNextArgType()
        {
            var types = new Type[]
            {
                typeof(string),
                typeof(byte),
                typeof(short),
                typeof(long),
                typeof(int),
                typeof(float),
                typeof(double),
                typeof(DummyClass),
                typeof(DummyStruct)
            };

            VerifyTypes(types, __arglist(
                default(string),
                default(byte),
                default(short),
                default(long),
                default(int),
                default(float),
                default(double),
                default(DummyClass),
                default(DummyStruct)
            ));
        }

        private class DummyClass { }
        private struct DummyStruct { }

        private static void VerifyTypes(Type[] types, __arglist)
        {
            ArgIterator args = new ArgIterator(__arglist);
            int argCount = args.GetRemainingCount();
            Assert.Equal(types.Length, argCount);

            object[] objArgs = new Object[argCount];
            for (int i = 0; i < argCount; i++)
            {
                RuntimeTypeHandle handle = args.GetNextArgType();
                Type type = Type.GetTypeFromHandle(handle);
                Assert.Equal(types[i], type);
                args.GetNextArg(handle);
            }
        }

        private enum DummyEnum { A = 1, B = 2 }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        public static unsafe void ArgIterator_Enum_Pointer_And_TypedReference()
        {
            int local = 42;
            int value = 7;
            int* ptr = &value;
            TypedReference tr = __makeref(local);

            VerifySpecialArgs(ptr, __arglist(DummyEnum.B, ptr, tr));
            Assert.Equal(99, local);
        }

        private static unsafe void VerifySpecialArgs(int* expectedPtr, __arglist)
        {
            ArgIterator args = new ArgIterator(__arglist);
            Assert.Equal(3, args.GetRemainingCount());

            Assert.Equal(typeof(DummyEnum), Type.GetTypeFromHandle(args.GetNextArgType()));
            Assert.Equal(DummyEnum.B, __refvalue(args.GetNextArg(), DummyEnum));

            Assert.Equal(typeof(int*), Type.GetTypeFromHandle(args.GetNextArgType()));
            Assert.Equal((IntPtr)expectedPtr, (IntPtr)__refvalue(args.GetNextArg(), int*));

            Assert.Equal(typeof(int), Type.GetTypeFromHandle(args.GetNextArgType()));
            TypedReference localRef = args.GetNextArg();
            Assert.Equal(42, __refvalue(localRef, int));
            __refvalue(localRef, int) = 99;

            Assert.Equal(0, args.GetRemainingCount());
        }

        private delegate void ByRefVarArgsInvoker(ref DummyEnum enumArg, ref int intArg);

        // C# disallows ref arguments in __arglist(...), so use DynamicMethod and ILGenerator.EmitCall
        // to emit ELEMENT_TYPE_BYREF optional varargs. Verify legacy behavior: byref arguments are
        // unwrapped directly into a TypedReference pointing at the caller's variable, with the
        // referent type rather than a byref type.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported), nameof(PlatformDetection.IsReflectionEmitSupported))]
        public static void ArgIterator_ByRef_Enum_And_Primitive()
        {
            MethodInfo callee = typeof(ArgIteratorTests).GetMethod(nameof(VerifyByRefArgs), BindingFlags.NonPublic | BindingFlags.Static)!;
            var dm = new DynamicMethod(
                "InvokeByRefVarArgs",
                typeof(void),
                [typeof(DummyEnum).MakeByRefType(), typeof(int).MakeByRefType()],
                typeof(ArgIteratorTests).Module);

            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.EmitCall(OpCodes.Call, callee, [typeof(DummyEnum).MakeByRefType(), typeof(int).MakeByRefType()]);
            il.Emit(OpCodes.Ret);

            var invoker = (ByRefVarArgsInvoker)dm.CreateDelegate(typeof(ByRefVarArgsInvoker));
            DummyEnum enumVal = DummyEnum.A;
            int intVal = 123;
            invoker(ref enumVal, ref intVal);

            Assert.Equal(DummyEnum.B, enumVal);
            Assert.Equal(456, intVal);
        }

        private static void VerifyByRefArgs(__arglist)
        {
            ArgIterator args = new ArgIterator(__arglist);
            Assert.Equal(2, args.GetRemainingCount());

            Assert.Equal(typeof(DummyEnum), Type.GetTypeFromHandle(args.GetNextArgType()));
            TypedReference enumRef = args.GetNextArg();
            Assert.Equal(DummyEnum.A, __refvalue(enumRef, DummyEnum));
            __refvalue(enumRef, DummyEnum) = DummyEnum.B;

            Assert.Equal(typeof(int), Type.GetTypeFromHandle(args.GetNextArgType()));
            TypedReference intRef = args.GetNextArg();
            Assert.Equal(123, __refvalue(intRef, int));
            __refvalue(intRef, int) = 456;

            Assert.Equal(0, args.GetRemainingCount());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorNotSupported))]
        public static unsafe void ArgIterator_Throws_PlatformNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator(new RuntimeArgumentHandle()));
            Assert.Throws<PlatformNotSupportedException>(() => {
                fixed (void* p = "test")
                {
                    new ArgIterator(new RuntimeArgumentHandle(), p);
                }
            });
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().End());
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().Equals(new object()));
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().GetHashCode());
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().GetNextArg());
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().GetNextArg(new RuntimeTypeHandle()));
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().GetNextArgType());
            Assert.Throws<PlatformNotSupportedException>(() => new ArgIterator().GetRemainingCount());
        }
    }
}
