// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Reflection
{
    // Shared, precompilable thunks avoid emitting a method-specific stub for cold invocations.
    // This type is included in SystemDomain::IsReflectionInvocationMethod for caller stack walks.
    internal static class IntrinsicInvokeHelper
    {
        private const int CachedTargetSpecializationThreshold = 10_000;
        private const int ClassVirtualSpecializationThreshold = 3_000;
        private const int InterfaceOrGenericVirtualSpecializationThreshold = 1_000;
        private const MethodBase.InvokerStrategy StrategyDetermined =
            MethodBase.InvokerStrategy.StrategyDetermined_Obj4Args |
            MethodBase.InvokerStrategy.StrategyDetermined_ObjSpanArgs |
            MethodBase.InvokerStrategy.StrategyDetermined_RefArgs;

        internal struct InvokeState
        {
            internal IntPtr Thunk;
            internal IntPtr FunctionPointer;
            internal RuntimeType? DeclaringType;
            // Counts down from the specialization threshold to zero. A plain decrement is used instead of
            // Interlocked.Decrement: this is a heuristic trigger, so occasionally dropped decrements under
            // concurrent invocation are acceptable and simply delay specialization slightly.
            internal int InvocationsUntilSpecialization;
        }

        internal static unsafe object? Invoke(
            ref InvokeState state,
            ref MethodBase.InvokerStrategy strategy,
            ref InvokerEmitUtil.InvokeFunc_RefArgs? invokeFunc,
            MethodBase method,
            RuntimeType[] argumentTypes,
            object? obj,
            IntPtr* args,
            bool backwardsCompat)
        {
            // SAFETY: To be audited
            unsafe
            {
                var thunk = (delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?>)Volatile.Read(ref state.Thunk);
                if (thunk is null)
                {
                    if (!TryGetShape(method, argumentTypes, out thunk, out IntPtr functionPointer))
                    {
                        return InvokeEmitted(ref strategy, ref invokeFunc, method, obj, args, backwardsCompat);
                    }

                    state.FunctionPointer = functionPointer;
                    state.DeclaringType = (RuntimeType?)method.DeclaringType;
                    state.InvocationsUntilSpecialization = GetSpecializationThreshold(method, functionPointer);
                    strategy |= StrategyDetermined;
                    Volatile.Write(ref state.Thunk, (IntPtr)thunk);
                }

                if (RuntimeFeature.IsDynamicCodeCompiled &&
                    !LocalAppContextSwitches.ForceInterpretedInvoke &&
                    --state.InvocationsUntilSpecialization <= 0)
                {
                    // Let the normal strategy selection specialize the next invocation's argument path.
                    strategy &= ~StrategyDetermined;
                }

                IntPtr target = state.FunctionPointer;
                if (target == IntPtr.Zero)
                {
                    // The same MethodInfo can be invoked on different implementations.
                    target = RuntimeMethodHandle.GetVirtualFunctionPointer((RuntimeMethodInfo)method, state.DeclaringType!, obj!);
                }

                object? result = thunk(target, obj, args, state.DeclaringType);
                GC.KeepAlive(method);
                return result;
            }
        }

        private static int GetSpecializationThreshold(MethodBase method, IntPtr functionPointer)
        {
            if (functionPointer != IntPtr.Zero)
            {
                return CachedTargetSpecializationThreshold;
            }

            RuntimeMethodInfo runtimeMethod = (RuntimeMethodInfo)method;
            return runtimeMethod.DeclaringType!.IsInterface || runtimeMethod.IsGenericMethod
                ? InterfaceOrGenericVirtualSpecializationThreshold
                : ClassVirtualSpecializationThreshold;
        }

        private static unsafe object? InvokeEmitted(
            ref MethodBase.InvokerStrategy strategy,
            ref InvokerEmitUtil.InvokeFunc_RefArgs? invokeFunc,
            MethodBase method, object? obj, IntPtr* args, bool backwardsCompat)
        {
            // SAFETY: To be audited
            unsafe
            {
                InvokerEmitUtil.InvokeFunc_RefArgs emitDelegate;
                using (AssemblyBuilder.ForceAllowDynamicCode())
                {
                    emitDelegate = InvokerEmitUtil.CreateInvokeDelegate_RefArgs(method, backwardsCompat);
                }

                Volatile.Write(ref invokeFunc, emitDelegate);
                strategy |= MethodBase.InvokerStrategy.StrategyDetermined_RefArgs;
                return emitDelegate(obj, args);
            }
        }

        private static unsafe bool TryGetShape(
            MethodBase method,
            ReadOnlySpan<RuntimeType> argumentTypes,
            out delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> thunk,
            out IntPtr functionPointer)
        {
            // SAFETY: To be audited
            unsafe
            {
                thunk = null;
                functionPointer = IntPtr.Zero;

                if (method is System.Reflection.Emit.DynamicMethod ||
                    method.ContainsGenericParameters ||
                    (method.CallingConvention & CallingConventions.VarArgs) != 0)
                {
                    return false;
                }

                int argCount = argumentTypes.Length;

                bool referenceArguments = true;
                for (int i = 0; i < argCount; i++)
                {
                    if (!IsReferenceType(argumentTypes[i]))
                    {
                        referenceArguments = false;
                        break;
                    }
                }

                if (method is ConstructorInfo)
                {
                    if (method.IsStatic ||
                        method.DeclaringType is not Type declaringType ||
                        !IsReferenceType(declaringType) ||
                        declaringType.IsAbstract ||
                        declaringType.IsArray ||
                        declaringType == typeof(string))
                    {
                        return false;
                    }

                    // ActivatorUtilities.CreateInstance reaches StaticFileMiddleware (4), SessionMiddleware and
                    // RateLimitingMiddleware (5), OutputCacheMiddleware (6), and EndpointRoutingMiddleware (8).
                    thunk = referenceArguments ? argCount switch
                    {
                        0 => &Ctor_0,
                        1 => &Ctor_1,
                        2 => &Ctor_2,
                        3 => &Ctor_3,
                        4 => &Ctor_4,
                        5 => &Ctor_5,
                        6 => &Ctor_6,
                        7 => &Ctor_7,
                        8 => &Ctor_8,
                        _ => null,
                    } : ClassifyConstructor(argumentTypes);
                }
                else if (method is MethodInfo methodInfo)
                {
                    Type returnType = methodInfo.ReturnType;
                    if (method.IsStatic)
                    {
                        if (referenceArguments)
                        {
                            thunk = ClassifyStaticReferenceArguments(argCount, returnType);
                        }
                        else if (argCount == 1 && GetInputType(argumentTypes[0]) == typeof(int) && IsReferenceType(returnType))
                        {
                            // SignalR BuildStream<T>(int streamBufferCapacity).
                            thunk = &Static_Object_Int;
                        }
                        else if (argCount == 2 && IsReferenceType(argumentTypes[0]) &&
                            argumentTypes[1].IsByRef && IsReferenceType(argumentTypes[1].GetElementType()!) &&
                            returnType == typeof(bool))
                        {
                            // Thunk for the .NET TryParse pattern with reference-type results.
                            // Typed-header TryParse(string, out T) and TryParseList(IList<string>, out IList<T>).
                            thunk = &Static_Bool_ObjByRefObj;
                        }
                    }
                    else if (method.DeclaringType is Type declaringType && IsReferenceType(declaringType))
                    {
                        if (referenceArguments)
                        {
                            thunk = ClassifyInstanceReferenceArguments(argCount, returnType);
                        }
                        else if (returnType == typeof(void))
                        {
                            if (argCount == 1)
                            {
                                // Named attribute setters (Duration, NoStore, Location, CaptureUnmatchedValues)
                                // and Blazor RemoveRootComponent(int).
                                thunk = ClassifyInstancePrimitive(GetInputType(argumentTypes[0]));
                            }
                            else if (argCount == 4 &&
                                argumentTypes[0] == typeof(float) && argumentTypes[1] == typeof(float) &&
                                argumentTypes[2] == typeof(float) && GetInputType(argumentTypes[3]) == typeof(int))
                            {
                                // Blazor VirtualizeJsInterop.OnSpacerBeforeVisible and OnSpacerAfterVisible.
                                thunk = &Instance_Void_FloatFloatFloatInt;
                            }
                        }
                    }
                }

                if (thunk is null)
                {
                    return false;
                }

                if (method.IsStatic || !method.IsVirtual || method.IsFinal)
                {
                    functionPointer = method.MethodHandle.GetFunctionPointer();
                }

                return true;
            }
        }

        private static bool IsReferenceType(Type type) =>
            !type.IsValueType && !type.IsByRef && !type.IsPointer && !type.IsFunctionPointer;

        private static Type GetInputType(RuntimeType type) =>
            type.IsActualEnum ? type.GetEnumUnderlyingType() : type;

        private static unsafe delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> ClassifyConstructor(ReadOnlySpan<RuntimeType> arguments)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (arguments.Length == 1)
                {
                    Type type = GetInputType(arguments[0]);
                    // StreamRenderingAttribute and RequireAntiforgeryTokenAttribute.
                    if (type == typeof(bool)) return &Ctor_Bool;
                    // Length-based route constraints and BindingBehaviorAttribute's enum constructor.
                    if (type == typeof(int)) return &Ctor_Int;
                    // Min/Max route constraints and RequestSizeLimitAttribute.
                    if (type == typeof(long)) return &Ctor_Long;
                }
                else if (arguments.Length == 2)
                {
                    Type first = GetInputType(arguments[0]);
                    Type second = GetInputType(arguments[1]);
                    // LengthRouteConstraint(int, int) and RangeRouteConstraint(long, long).
                    if (first == typeof(int) && second == typeof(int)) return &Ctor_IntInt;
                    if (first == typeof(long) && second == typeof(long)) return &Ctor_LongLong;
                    // ProducesResponseTypeAttribute(Type, int).
                    if (IsReferenceType(first) && second == typeof(int)) return &Ctor_ObjInt;
                }
                else if (arguments.Length == 4 && IsReferenceType(arguments[0]) && IsReferenceType(arguments[3]))
                {
                    // ProducesResponseTypeAttribute(Type, int, string, string[]).
                    if (GetInputType(arguments[1]) == typeof(int) && IsReferenceType(arguments[2])) return &Ctor_ObjIntObjObj;
                    // MVC ArrayModelBinder<TElement> and CollectionModelBinder<TElement>.
                    if (IsReferenceType(arguments[1]) && GetInputType(arguments[2]) == typeof(bool)) return &Ctor_ObjObjBoolObj;
                }
                else if (arguments.Length == 5 &&
                    IsReferenceType(arguments[0]) && IsReferenceType(arguments[1]) && IsReferenceType(arguments[2]) &&
                    GetInputType(arguments[3]) == typeof(bool) && IsReferenceType(arguments[4]))
                {
                    // MVC DictionaryModelBinder<TKey, TValue>.
                    return &Ctor_ObjObjObjBoolObj;
                }

                return null;
            }
        }

        private static unsafe delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> ClassifyStaticReferenceArguments(int count, Type returnType)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (count == 0)
                {
                    return ClassifyStatic0Return(returnType);
                }

                if (returnType == typeof(void))
                {
                    return count switch
                    {
                        1 => &Static_Void_1Obj,
                        2 => &Static_Void_2Obj,
                        3 => &Static_Void_3Obj,
                        4 => &Static_Void_4Obj,
                        _ => null,
                    };
                }

                return IsReferenceType(returnType) ? count switch
                {
                    1 => &Static_Object_1Obj,
                    2 => &Static_Object_2Obj,
                    3 => &Static_Object_3Obj,
                    4 => &Static_Object_4Obj,
                    _ => null,
                } : null;
            }
        }

        private static unsafe delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> ClassifyInstanceReferenceArguments(int count, Type returnType)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (returnType == typeof(void))
                {
                    return count switch
                    {
                        0 => &Instance_Void_0,
                        1 => &Instance_Void_1Obj,
                        2 => &Instance_Void_2Obj,
                        3 => &Instance_Void_3Obj,
                        4 => &Instance_Void_4Obj,
                        _ => null,
                    };
                }

                if (IsReferenceType(returnType))
                {
                    return count switch
                    {
                        0 => &Instance_Object_0,
                        1 => &Instance_Object_1Obj,
                        2 => &Instance_Object_2Obj,
                        3 => &Instance_Object_3Obj,
                        4 => &Instance_Object_4Obj,
                        _ => null,
                    };
                }

                if (count == 2 && returnType == typeof(int))
                {
                    // Blazor AddRootComponent(string, string).
                    return &Instance_Int_2Obj;
                }

                if (count == 0)
                {
                    if (returnType == typeof(bool)) return &Instance_Bool_0;
                    if (returnType == typeof(byte)) return &Instance_Byte_0;
                    if (returnType == typeof(sbyte)) return &Instance_SByte_0;
                    if (returnType == typeof(char)) return &Instance_Char_0;
                    if (returnType == typeof(short)) return &Instance_Short_0;
                    if (returnType == typeof(ushort)) return &Instance_UShort_0;
                    if (returnType == typeof(int)) return &Instance_Int_0;
                    if (returnType == typeof(uint)) return &Instance_UInt_0;
                    if (returnType == typeof(long)) return &Instance_Long_0;
                    if (returnType == typeof(ulong)) return &Instance_ULong_0;
                    if (returnType == typeof(float)) return &Instance_Float_0;
                    if (returnType == typeof(double)) return &Instance_Double_0;
                    if (returnType == typeof(nint)) return &Instance_NInt_0;
                    if (returnType == typeof(nuint)) return &Instance_NUInt_0;
                }

                return null;
            }
        }

        private static unsafe delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> ClassifyInstancePrimitive(Type type)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (type == typeof(bool)) return &Instance_Void_Bool;
                if (type == typeof(byte)) return &Instance_Void_Byte;
                if (type == typeof(sbyte)) return &Instance_Void_SByte;
                if (type == typeof(char)) return &Instance_Void_Char;
                if (type == typeof(short)) return &Instance_Void_Short;
                if (type == typeof(ushort)) return &Instance_Void_UShort;
                if (type == typeof(int)) return &Instance_Void_Int;
                if (type == typeof(uint)) return &Instance_Void_UInt;
                if (type == typeof(long)) return &Instance_Void_Long;
                if (type == typeof(ulong)) return &Instance_Void_ULong;
                if (type == typeof(float)) return &Instance_Void_Float;
                if (type == typeof(double)) return &Instance_Void_Double;
                if (type == typeof(nint)) return &Instance_Void_NInt;
                if (type == typeof(nuint)) return &Instance_Void_NUInt;
                return null;
            }
        }

        // Classifiers return a fn pointer (not invoking it) so the JIT doesn't pull thunks into
        // the classifier's compiled body.

        private static unsafe delegate*<IntPtr, object?, IntPtr*, RuntimeType?, object?> ClassifyStatic0Return(Type returnType)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (returnType == typeof(void)) return &Static_Void_0;
                if (returnType == typeof(bool)) return &Static_Bool_0;
                if (returnType == typeof(byte)) return &Static_Byte_0;
                if (returnType == typeof(sbyte)) return &Static_SByte_0;
                if (returnType == typeof(char)) return &Static_Char_0;
                if (returnType == typeof(short)) return &Static_Short_0;
                if (returnType == typeof(ushort)) return &Static_UShort_0;
                if (returnType == typeof(int)) return &Static_Int_0;
                if (returnType == typeof(uint)) return &Static_UInt_0;
                if (returnType == typeof(long)) return &Static_Long_0;
                if (returnType == typeof(ulong)) return &Static_ULong_0;
                if (returnType == typeof(float)) return &Static_Float_0;
                if (returnType == typeof(double)) return &Static_Double_0;
                if (returnType == typeof(nint) || returnType.IsFunctionPointer) return &Static_NInt_0;
                if (returnType == typeof(nuint)) return &Static_NUInt_0;

                if (!returnType.IsValueType && !returnType.IsByRef && !returnType.IsPointer && !returnType.IsFunctionPointer)
                    return &Static_Object_0;

                return null;
            }
        }

        // Per-shape thunks. JIT compiles only the ones used.

        private static unsafe object? Static_Void_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                ((delegate*<void>)fn)();
                return null;
            }
        }

        private static unsafe object? Static_Bool_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<bool>)fn)();
            }
        }

        private static unsafe object? Static_Byte_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<byte>)fn)();
            }
        }

        private static unsafe object? Static_SByte_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<sbyte>)fn)();
            }
        }

        private static unsafe object? Static_Char_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<char>)fn)();
            }
        }

        private static unsafe object? Static_Short_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<short>)fn)();
            }
        }

        private static unsafe object? Static_UShort_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<ushort>)fn)();
            }
        }

        private static unsafe object? Static_Int_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<int>)fn)();
            }
        }

        private static unsafe object? Static_UInt_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<uint>)fn)();
            }
        }

        private static unsafe object? Static_Long_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<long>)fn)();
            }
        }

        private static unsafe object? Static_ULong_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<ulong>)fn)();
            }
        }

        private static unsafe object? Static_Float_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<float>)fn)();
            }
        }

        private static unsafe object? Static_Double_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<double>)fn)();
            }
        }

        private static unsafe object? Static_NInt_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<nint>)fn)();
            }
        }

        private static unsafe object? Static_NUInt_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<nuint>)fn)();
            }
        }

        private static unsafe object? Static_Object_0(IntPtr fn, object? _, IntPtr* __, RuntimeType? ___)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<object?>)fn)();
            }
        }

        private static unsafe object? Static_Void_1Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                ((delegate*<object?, void>)fn)(*(object?*)(void*)args[0]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Object_1Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return ((delegate*<object?, object?>)fn)(*(object?*)(void*)args[0]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Void_2Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                ((delegate*<object?, object?, void>)fn)(
                    *(object?*)(void*)args[0],
                    *(object?*)(void*)args[1]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Object_2Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return ((delegate*<object?, object?, object?>)fn)(*(object?*)(void*)args[0], *(object?*)(void*)args[1]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Object_3Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return ((delegate*<object?, object?, object?, object?>)fn)(*(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Object_4Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return ((delegate*<object?, object?, object?, object?, object?>)fn)(*(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Void_3Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                ((delegate*<object?, object?, object?, void>)fn)(*(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Void_4Obj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                ((delegate*<object?, object?, object?, object?, void>)fn)(*(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Static_Object_Int(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<int, object?>)fn)(*(int*)(void*)args[0]);
            }
        }

        private static unsafe object? Static_Bool_ObjByRefObj(IntPtr fn, object? _, IntPtr* args, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return ((delegate*<object?, ref object?, bool>)fn)(*(object?*)(void*)args[0], ref Unsafe.AsRef<object?>((void*)args[1]));
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Object_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, object?>)fn, obj!);
            }
        }

#pragma warning disable CA1859 // These thunks must match the shared object-returning function-pointer signature.
        private static unsafe object? Instance_Bool_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, bool>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Byte_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, byte>)fn, obj!);
            }
        }

        private static unsafe object? Instance_SByte_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, sbyte>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Char_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, char>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Short_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, short>)fn, obj!);
            }
        }

        private static unsafe object? Instance_UShort_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, ushort>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Int_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, int>)fn, obj!);
            }
        }

        private static unsafe object? Instance_UInt_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, uint>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Long_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, long>)fn, obj!);
            }
        }

        private static unsafe object? Instance_ULong_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, ulong>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Float_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, float>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Double_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, double>)fn, obj!);
            }
        }

        private static unsafe object? Instance_NInt_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, nint>)fn, obj!);
            }
        }

        private static unsafe object? Instance_NUInt_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InstanceCalliHelper.Call((delegate*<object, nuint>)fn, obj!);
            }
        }

        private static unsafe object? Instance_Int_2Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return InstanceCalliHelper.Call((delegate*<object, object?, object?, int>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1]);
#pragma warning restore CS8500
            }
        }
#pragma warning restore CA1859

        private static unsafe object? Instance_Object_1Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return InstanceCalliHelper.Call((delegate*<object, object?, object?>)fn, obj!, *(object?*)(void*)args[0]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Object_2Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return InstanceCalliHelper.Call((delegate*<object, object?, object?, object?>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Object_3Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Object_4Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                return InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, object?>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3]);
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Void_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? __)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, void>)fn, obj!);
                return null;
            }
        }

        private static unsafe object? Instance_Void_1Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                InstanceCalliHelper.Call((delegate*<object, object?, void>)fn, obj!, *(object?*)(void*)args[0]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Void_2Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                InstanceCalliHelper.Call((delegate*<object, object?, object?, void>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Void_3Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, void>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Void_4Obj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, void>)fn, obj!, *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3]);
                return null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Instance_Void_Bool(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, bool, void>)fn, obj!, *(bool*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Byte(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, byte, void>)fn, obj!, *(byte*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_SByte(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, sbyte, void>)fn, obj!, *(sbyte*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Char(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, char, void>)fn, obj!, *(char*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Short(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, short, void>)fn, obj!, *(short*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_UShort(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, ushort, void>)fn, obj!, *(ushort*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Int(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, int, void>)fn, obj!, *(int*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_UInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, uint, void>)fn, obj!, *(uint*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Long(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, long, void>)fn, obj!, *(long*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_ULong(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, ulong, void>)fn, obj!, *(ulong*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Float(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, float, void>)fn, obj!, *(float*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_Double(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, double, void>)fn, obj!, *(double*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_NInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, nint, void>)fn, obj!, *(nint*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_NUInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, nuint, void>)fn, obj!, *(nuint*)(void*)args[0]);
                return null;
            }
        }

        private static unsafe object? Instance_Void_FloatFloatFloatInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? _)
        {
            // SAFETY: To be audited
            unsafe
            {
                InstanceCalliHelper.Call((delegate*<object, float, float, float, int, void>)fn, obj!,
                    *(float*)(void*)args[0], *(float*)(void*)args[1], *(float*)(void*)args[2], *(int*)(void*)args[3]);
                return null;
            }
        }

        // When calling a constructor, we can be in one of two scenarios:
        // 1. The user has specified an instance and we are calling the constructor like a regular method
        //    on such instance.
        // 2. The user has not specified an instance and we need to allocate one and then call the constructor.
        //
        // This method unifies the two paths so our shared constructor thunks will always have a "this" instance
        // when they go to invoke the constructor.
        private static object GetConstructorInstance(object? obj, RuntimeType? declaringType)
        {
            Debug.Assert(declaringType != typeof(string));
            Debug.Assert(!declaringType!.IsArray);
            return obj ?? declaringType!.GetUninitializedObject();
        }

        private static unsafe object? Ctor_0(IntPtr fn, object? obj, IntPtr* _, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, void>)fn, instance);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_1(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call(
                    (delegate*<object, object?, void>)fn,
                    instance,
                    *(object?*)(void*)args[0]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_2(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call(
                    (delegate*<object, object?, object?, void>)fn,
                    instance,
                    *(object?*)(void*)args[0],
                    *(object?*)(void*)args[1]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_3(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call(
                    (delegate*<object, object?, object?, object?, void>)fn,
                    instance,
                    *(object?*)(void*)args[0],
                    *(object?*)(void*)args[1],
                    *(object?*)(void*)args[2]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_4(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                Instance_Void_4Obj(fn, instance, args, declaringType);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_5(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3], *(object?*)(void*)args[4]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_6(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, object?, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3], *(object?*)(void*)args[4], *(object?*)(void*)args[5]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_7(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, object?, object?, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3], *(object?*)(void*)args[4], *(object?*)(void*)args[5], *(object?*)(void*)args[6]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_8(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, object?, object?, object?, object?, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3], *(object?*)(void*)args[4], *(object?*)(void*)args[5], *(object?*)(void*)args[6], *(object?*)(void*)args[7]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_Bool(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                Instance_Void_Bool(fn, instance, args, declaringType);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_Int(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                Instance_Void_Int(fn, instance, args, declaringType);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_Long(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                Instance_Void_Long(fn, instance, args, declaringType);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_IntInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, int, int, void>)fn, instance, *(int*)(void*)args[0], *(int*)(void*)args[1]);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_LongLong(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, long, long, void>)fn, instance, *(long*)(void*)args[0], *(long*)(void*)args[1]);
                return obj is null ? instance : null;
            }
        }

        private static unsafe object? Ctor_ObjInt(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, int, void>)fn, instance, *(object?*)(void*)args[0], *(int*)(void*)args[1]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_ObjIntObjObj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, int, object?, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(int*)(void*)args[1], *(object?*)(void*)args[2], *(object?*)(void*)args[3]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_ObjObjBoolObj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, bool, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(bool*)(void*)args[2], *(object?*)(void*)args[3]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }

        private static unsafe object? Ctor_ObjObjObjBoolObj(IntPtr fn, object? obj, IntPtr* args, RuntimeType? declaringType)
        {
            // SAFETY: To be audited
            unsafe
            {
#pragma warning disable CS8500
                object instance = GetConstructorInstance(obj, declaringType);
                InstanceCalliHelper.Call((delegate*<object, object?, object?, object?, bool, object?, void>)fn, instance,
                    *(object?*)(void*)args[0], *(object?*)(void*)args[1], *(object?*)(void*)args[2], *(bool*)(void*)args[3], *(object?*)(void*)args[4]);
                return obj is null ? instance : null;
#pragma warning restore CS8500
            }
        }
    }
}
