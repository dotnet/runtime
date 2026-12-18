// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Internal.Runtime;

namespace System.Reflection
{
    // caches information required for efficient argument validation and type coercion for reflection Invoke.
    public class DynamicInvokeInfo
    {
        // Public state
        public MethodBase Method { get; }
        public IntPtr InvokeThunk { get; }

        // Private cached information
        private readonly int _argumentCount;
        private readonly bool _isStatic;
        // private readonly bool _isValueTypeInstanceMethod;
        private readonly Transform _returnTransform;
        private readonly unsafe MethodTable* _returnType;
        private readonly ArgumentInfo[] _arguments;

        // We use negative argument count to signal unsupported invoke signatures
        private const int ArgumentCount_NotSupported = -1;
        private const int ArgumentCount_NotSupported_ByRefLike = -2;

        [Flags]
        private enum Transform
        {
            ByRef = 0x0001,
            Nullable = 0x0002,
            Pointer = 0x0004,
            Reference = 0x0008,
            FunctionPointer = 0x0010,
            AllocateReturnBox = 0x0020,
        }

        private readonly struct ArgumentInfo
        {
            internal unsafe ArgumentInfo(Transform transform, MethodTable* type)
            {
                Transform = transform;
                Type = type;
            }

            internal Transform Transform { get; }
            internal unsafe MethodTable* Type { get; }
        }

        public DynamicInvokeInfo(MethodBase method, IntPtr invokeThunk)
        {
            Method = method;
            InvokeThunk = invokeThunk;

            _isStatic = method.IsStatic;

            // _isValueTypeInstanceMethod = method.DeclaringType?.IsValueType ?? false;

            ReadOnlySpan<ParameterInfo> parameters = method.GetParametersAsSpan();

            _argumentCount = parameters.Length;

            if (_argumentCount != 0)
            {
                ArgumentInfo[] arguments = new ArgumentInfo[parameters.Length];
                for (int i = 0; i < parameters.Length; i++)
                {
                    Transform transform = default;

                    Type argumentType = parameters[i].ParameterType;
                    if (argumentType.IsByRef)
                    {
                        transform |= Transform.ByRef;
                        argumentType = argumentType.GetElementType()!;
                    }
                    Debug.Assert(!argumentType.IsByRef);

                    MethodTable* eeArgumentType;
                    // SAFETY: To be audited
                    unsafe
                    {
                        eeArgumentType = argumentType.TypeHandle.ToMethodTable();
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if (eeArgumentType->IsValueType)
                        {
                            Debug.Assert(argumentType.IsValueType);

                            if (eeArgumentType->IsByRefLike)
                                _argumentCount = ArgumentCount_NotSupported_ByRefLike;

                            if (eeArgumentType->IsNullable)
                                transform |= Transform.Nullable;
                        }
                        else if (eeArgumentType->IsPointer)
                        {
                            Debug.Assert(argumentType.IsPointer);

                            transform |= Transform.Pointer;
                        }
                        else if (eeArgumentType->IsFunctionPointer)
                        {
                            Debug.Assert(argumentType.IsFunctionPointer);

                            transform |= Transform.FunctionPointer;
                        }
                        else
                        {
                            transform |= Transform.Reference;
                        }
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        arguments[i] = new ArgumentInfo(transform, eeArgumentType);
                    }
                }
                _arguments = arguments;
            }

            if (method is MethodInfo methodInfo)
            {
                Transform transform = default;

                Type returnType = methodInfo.ReturnType;
                if (returnType.IsByRef)
                {
                    transform |= Transform.ByRef;
                    returnType = returnType.GetElementType()!;
                }
                Debug.Assert(!returnType.IsByRef);

                MethodTable* eeReturnType;
                // SAFETY: To be audited
                unsafe
                {
                    eeReturnType = returnType.TypeHandle.ToMethodTable();
                }

                // SAFETY: To be audited
                unsafe
                {
                    if (eeReturnType->IsValueType)
                    {
                        Debug.Assert(returnType.IsValueType);

                        if (returnType != typeof(void))
                        {
                            if (eeReturnType->IsByRefLike)
                                _argumentCount = ArgumentCount_NotSupported_ByRefLike;

                            if ((transform & Transform.ByRef) == 0)
                                transform |= Transform.AllocateReturnBox;

                            if (eeReturnType->IsNullable)
                                transform |= Transform.Nullable;
                        }
                        else
                        {
                            if ((transform & Transform.ByRef) != 0)
                                _argumentCount = ArgumentCount_NotSupported; // ByRef to void return
                        }
                    }
                    else if (eeReturnType->IsPointer)
                    {
                        Debug.Assert(returnType.IsPointer);

                        transform |= Transform.Pointer;
                        if ((transform & Transform.ByRef) == 0)
                            transform |= Transform.AllocateReturnBox;
                    }
                    else if (eeReturnType->IsFunctionPointer)
                    {
                        Debug.Assert(returnType.IsFunctionPointer);

                        transform |= Transform.FunctionPointer;
                        if ((transform & Transform.ByRef) == 0)
                            transform |= Transform.AllocateReturnBox;
                    }
                    else
                    {
                        transform |= Transform.Reference;
                    }
                }

                _returnTransform = transform;
                // SAFETY: To be audited
                unsafe
                {
                    _returnType = eeReturnType;
                }
            }
        }

        public bool IsSupportedSignature => _argumentCount >= 0;

        [DebuggerGuidedStepThrough]
        public object? Invoke(
            object? thisPtr,
            IntPtr methodToCall,
            object?[]? parameters,
            BinderBundle? binderBundle,
            bool wrapInTargetInvocationException)
        {
            int argCount = parameters?.Length ?? 0;
            if (argCount != _argumentCount)
            {
                ThrowForArgCountMismatch();
            }

            object? returnObject = null;

            scoped ref byte thisArg = ref Unsafe.NullRef<byte>();
            if (!_isStatic)
            {
                // The caller is expected to validate this
                Debug.Assert(thisPtr != null);

                // See TODO comment in DynamicInvokeMethodThunk.NormalizeSignature
                // if (_isValueTypeInstanceMethod)
                // {
                //     // thisArg is a raw data byref for valuetype instance methods
                //     thisArg = ref thisPtr.GetRawData();
                // }
                // else
                {
                    thisArg = ref Unsafe.As<object?, byte>(ref thisPtr);
                }
            }

            scoped ref byte ret = ref Unsafe.As<object?, byte>(ref returnObject);
            if ((_returnTransform & Transform.AllocateReturnBox) != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    returnObject = RuntimeImports.RhNewObject(
                        (_returnTransform & (Transform.Pointer | Transform.FunctionPointer)) != 0 ?
                            MethodTable.Of<IntPtr>() : _returnType);
                }
                ret = ref returnObject.GetRawData();
            }

            if (argCount == 0)
            {
                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, null);
                    }
                    DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
                }
                catch (Exception e) when (wrapInTargetInvocationException)
                {
                    throw new TargetInvocationException(e);
                }
            }
            else if (argCount > MaxStackAllocArgCount)
            {
                return InvokeWithManyArguments(methodToCall, ref thisArg, ref ret, ref returnObject,
                    parameters, binderBundle, wrapInTargetInvocationException);
            }
            else
            {
                return InvokeWithFewArguments(methodToCall, ref thisArg, ref ret, ref returnObject,
                    parameters, binderBundle, wrapInTargetInvocationException);
            }

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException) : returnObject;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(
            object? thisPtr,
            IntPtr methodToCall,
            Span<object?> parameters)
        {
            int argCount = parameters.Length;
            if (argCount != _argumentCount)
            {
                ThrowForArgCountMismatch();
            }

            object? returnObject = null;

            scoped ref byte thisArg = ref Unsafe.NullRef<byte>();
            if (!_isStatic)
            {
                // The caller is expected to validate this
                Debug.Assert(thisPtr != null);

                // See TODO comment in DynamicInvokeMethodThunk.NormalizeSignature
                // if (_isValueTypeInstanceMethod)
                // {
                //     // thisArg is a raw data byref for valuetype instance methods
                //     thisArg = ref thisPtr.GetRawData();
                // }
                // else
                {
                    thisArg = ref Unsafe.As<object?, byte>(ref thisPtr);
                }
            }

            scoped ref byte ret = ref Unsafe.As<object?, byte>(ref returnObject);
            if ((_returnTransform & Transform.AllocateReturnBox) != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    returnObject = RuntimeImports.RhNewObject(
                        (_returnTransform & (Transform.Pointer | Transform.FunctionPointer)) != 0 ?
                            MethodTable.Of<IntPtr>() : _returnType);
                }
                ret = ref returnObject.GetRawData();
            }

            if (argCount == 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, null);
                }
                DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            }
            else if (argCount > MaxStackAllocArgCount)
            {
                return InvokeWithManyArguments(methodToCall, ref thisArg, ref ret, ref returnObject, parameters);
            }
            else
            {
                return InvokeWithFewArguments(methodToCall, ref thisArg, ref ret, ref returnObject, parameters);
            }

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException: false) : returnObject;
        }


        [DebuggerGuidedStepThrough]
        // This method is equivalent to the one above except that it takes 'Span<object>' instead of 'object[]'
        // for the parameters, does not require a copy of the parameters or CopyBack, and does not require
        // re-throw capability.
        public object? InvokeDirectWithFewArgs(
            object? thisPtr,
            IntPtr methodToCall,
            Span<object?> parameters)
        {
            int argCount = parameters.Length;

            if (argCount != _argumentCount)
            {
                ThrowForArgCountMismatch();
            }

            Debug.Assert(_argumentCount <= MaxStackAllocArgCount);

            object? returnObject = null;

            scoped ref byte thisArg = ref Unsafe.NullRef<byte>();
            if (!_isStatic)
            {
                // The caller is expected to validate this
                Debug.Assert(thisPtr != null);

                // See TODO comment in DynamicInvokeMethodThunk.NormalizeSignature
                // if (_isValueTypeInstanceMethod)
                // {
                //     // thisArg is a raw data byref for valuetype instance methods
                //     thisArg = ref thisPtr.GetRawData();
                // }
                // else
                {
                    thisArg = ref Unsafe.As<object?, byte>(ref thisPtr);
                }
            }

            scoped ref byte ret = ref Unsafe.As<object?, byte>(ref returnObject);
            if ((_returnTransform & Transform.AllocateReturnBox) != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    returnObject = RuntimeImports.RhNewObject(
                        (_returnTransform & (Transform.Pointer | Transform.FunctionPointer)) != 0 ?
                            MethodTable.Of<IntPtr>() : _returnType);
                }
                ret = ref returnObject.GetRawData();
            }

            if (argCount == 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, null);
                }
                DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            }
            else if (argCount == 1)
            {
                ByReference br = ByReference.Create(ref parameters[0]);
                void* pByrefStorage = &br;

                // Since no copy of args is required, pass 'parameters' for both arguments.
                // SAFETY: To be audited
                unsafe
                {
                    CheckArguments(parameters, pByrefStorage, parameters);

                    ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByrefStorage);
                }
                DebugAnnotations.PreviousCallContainsDebuggerStepInCode();

                // No need to call CopyBack here since there are no ref values.
            }
            else
            {
                return InvokeDirectWithFewArguments(methodToCall, ref thisArg, ref ret, ref returnObject, parameters);
            }

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException: false) : returnObject;
        }

        // The constructor and argument types are validated by the caller, which also owns GC reporting for the byrefs.
        [DebuggerGuidedStepThrough]
        [CLSCompliant(false)]
        public unsafe void InvokeDirectByRef(object thisObject, IntPtr methodToCall, IntPtr* arguments)
        {
            Debug.Assert(Method.IsConstructor && !_isStatic);
            Debug.Assert(thisObject is not null);
            Debug.Assert(IsSupportedSignature);

            scoped ref byte thisArg = ref Unsafe.As<object, byte>(ref thisObject);
            object? returnObject = null;
            scoped ref byte ret = ref Unsafe.As<object?, byte>(ref returnObject);
            // SAFETY: To be audited
            unsafe
            {
                RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, arguments);
            }
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
        }

        private void ThrowForArgCountMismatch()
        {
            if (_argumentCount < 0)
            {
                if (_argumentCount == ArgumentCount_NotSupported_ByRefLike)
                    throw new NotSupportedException(SR.NotSupported_ByRefLike);

                throw new NotSupportedException();
            }

            throw new TargetParameterCountException(SR.Arg_ParmCnt);
        }

        private object? InvokeWithManyArguments(
            IntPtr methodToCall, ref byte thisArg, ref byte ret, ref object? returnObject,
            object?[] parameters, BinderBundle binderBundle, bool wrapInTargetInvocationException)
        {
            int argCount = _argumentCount;

            // We don't check a max stack size since we are invoking a method which
            // naturally requires a stack size that is dependent on the arg count\size.
            IntPtr* pStorage = stackalloc IntPtr[2 * argCount];
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Clear(pStorage, (nuint)(2 * argCount) * (nuint)sizeof(IntPtr));
            }

            void* pByRefStorage = (ByReference*)(pStorage + argCount);

            GCFrameRegistration regArgStorage;
            GCFrameRegistration regByRefStorage;
            // SAFETY: To be audited
            unsafe
            {
                regArgStorage = new((void**)pStorage, (uint)argCount, areByRefs: false);
                regByRefStorage = new((void**)pByRefStorage, (uint)argCount, areByRefs: true);
            }

            try
            {
                scoped Span<bool> shouldCopyBack;
                bool needsCopyBack;
                // SAFETY: To be audited
                unsafe
                {
                    GCFrameRegistration.RegisterForGCReporting(&regArgStorage);
                    GCFrameRegistration.RegisterForGCReporting(&regByRefStorage);

                    Span<object?> copyOfParameters = new(ref Unsafe.As<IntPtr, object?>(ref *pStorage), argCount);
                    shouldCopyBack = stackalloc bool[argCount];
                    shouldCopyBack.Clear();
                    needsCopyBack = CheckArguments(copyOfParameters, pByRefStorage, parameters, binderBundle, shouldCopyBack);
                }

                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByRefStorage);
                    }
                    DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
                }
                catch (Exception e) when (wrapInTargetInvocationException)
                {
                    throw new TargetInvocationException(e);
                }

                if (needsCopyBack)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        CopyBackToArray(ref Unsafe.As<IntPtr, object?>(ref *pStorage), parameters, shouldCopyBack);
                    }
                }

                return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                    ReturnTransform(ref ret, wrapInTargetInvocationException) : returnObject;
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    GCFrameRegistration.UnregisterForGCReporting(&regByRefStorage);
                    GCFrameRegistration.UnregisterForGCReporting(&regArgStorage);
                }
            }
        }

        // This method is equivalent to the one above except that it takes 'Span<object>' instead of 'object[]'
        // for the parameters and does not require re-throw capability.
        private object? InvokeWithManyArguments(
            IntPtr methodToCall, ref byte thisArg, ref byte ret, ref object? returnObject, Span<object?> parameters)
        {
            int argCount = _argumentCount;

            // We don't check a max stack size since we are invoking a method which
            // naturally requires a stack size that is dependent on the arg count\size.
            IntPtr* pStorage = stackalloc IntPtr[2 * argCount];
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Clear(pStorage, (nuint)(2 * argCount) * (nuint)sizeof(IntPtr));
            }

            void* pByRefStorage = (ByReference*)(pStorage + argCount);

            GCFrameRegistration regArgStorage;
            GCFrameRegistration regByRefStorage;
            // SAFETY: To be audited
            unsafe
            {
                regArgStorage = new((void**)pStorage, (uint)argCount, areByRefs: false);
                regByRefStorage = new((void**)pByRefStorage, (uint)argCount, areByRefs: true);
            }

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    GCFrameRegistration.RegisterForGCReporting(&regArgStorage);
                    GCFrameRegistration.RegisterForGCReporting(&regByRefStorage);

                    Span<object?> copyOfParameters = new(ref Unsafe.As<IntPtr, object?>(ref *pStorage), argCount);
                    Span<bool> shouldCopyBack = stackalloc bool[argCount];
                    shouldCopyBack.Clear();
                    bool needsCopyBack = CheckArguments(copyOfParameters, pByRefStorage, parameters, shouldCopyBack);

                    ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByRefStorage);
                    DebugAnnotations.PreviousCallContainsDebuggerStepInCode();

                    if (needsCopyBack)
                        CopyBackToSpan(copyOfParameters, parameters, shouldCopyBack);
                }

                return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                    ReturnTransform(ref ret, wrapInTargetInvocationException: false) : returnObject;
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    GCFrameRegistration.UnregisterForGCReporting(&regByRefStorage);
                    GCFrameRegistration.UnregisterForGCReporting(&regArgStorage);
                }
            }
        }

        // This is a separate method to localize the overhead of stack allocs for 'StackAllocatedByRefs' and 'StackAllocatedByRefs'.
        private object? InvokeWithFewArguments(
            IntPtr methodToCall, ref byte thisArg, ref byte ret, ref object? returnObject,
            object?[] parameters, BinderBundle? binderBundle, bool wrapInTargetInvocationException)
        {
            Debug.Assert(_argumentCount <= MaxStackAllocArgCount);

            ArgumentData<object?> argStorage = default;
            Span<object?> copyOfParameters = argStorage;
            copyOfParameters = copyOfParameters[.._argumentCount];
            StackAllocatedByRefs byrefStorage = default;
            void* pByRefStorage = (ByReference*)&byrefStorage;
            ArgumentData<bool> copyBackStorage = default;
            Span<bool> shouldCopyBack = ((Span<bool>)copyBackStorage).Slice(0, _argumentCount);

            bool needsCopyBack;
            // SAFETY: To be audited
            unsafe
            {
                needsCopyBack = CheckArguments(copyOfParameters, pByRefStorage, parameters, binderBundle, shouldCopyBack);
            }

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByRefStorage);
                }
                DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            }
            catch (Exception e) when (wrapInTargetInvocationException)
            {
                throw new TargetInvocationException(e);
            }

            if (needsCopyBack)
                CopyBackToArray(ref copyOfParameters[0], parameters, shouldCopyBack);

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException) : returnObject;
        }

        // This method is equivalent to the one above except that it takes 'Span<object>' instead of 'object[]'
        // for the parameters and does not require 'BinderBundle' or re-throw capability.
        private object? InvokeWithFewArguments(
            IntPtr methodToCall, ref byte thisArg, ref byte ret, ref object? returnObject, Span<object?> parameters)
        {
            Debug.Assert(_argumentCount <= MaxStackAllocArgCount);

            ArgumentData<object?> argStorage = default;
            Span<object?> copyOfParameters = ((Span<object?>)argStorage).Slice(0, _argumentCount);
            StackAllocatedByRefs byrefStorage = default;
            void* pByRefStorage = (ByReference*)&byrefStorage;
            ArgumentData<bool> copyBackStorage = default;
            Span<bool> shouldCopyBack = ((Span<bool>)copyBackStorage).Slice(0, _argumentCount);

            bool needsCopyBack;
            // SAFETY: To be audited
            unsafe
            {
                needsCopyBack = CheckArguments(copyOfParameters, pByRefStorage, parameters, shouldCopyBack);

                ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByRefStorage);
            }
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();

            if (needsCopyBack)
                CopyBackToSpan(copyOfParameters, parameters, shouldCopyBack);

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException: false) : returnObject;
        }

        // This method is equivalent to the one above except that it does not require a copy of the args or CopyBack.
        private object? InvokeDirectWithFewArguments(
            IntPtr methodToCall, ref byte thisArg, ref byte ret, ref object? returnObject, Span<object?> parameters)
        {
            Debug.Assert(_argumentCount <= MaxStackAllocArgCount);

            StackAllocatedByRefs byrefStorage = default;
            void* pByRefStorage = (ByReference*)&byrefStorage;

            // Since no copy of args is required, pass 'parameters' for both arguments.
            // SAFETY: To be audited
            unsafe
            {
                CheckArguments(parameters, pByRefStorage, parameters);

                ret = ref RawCalliHelper.Call(InvokeThunk, (void*)methodToCall, ref thisArg, ref ret, pByRefStorage);
            }
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();

            // No need to call CopyBack here since no copy of the arguments was made.

            return ((_returnTransform & (Transform.Nullable | Transform.Pointer | Transform.FunctionPointer | Transform.ByRef)) != 0) ?
                ReturnTransform(ref ret, wrapInTargetInvocationException: false) : returnObject;
        }

        private object? GetCoercedDefaultValue(int index, in ArgumentInfo argumentInfo)
        {
            object? defaultValue = Method.GetParametersAsSpan()[index].DefaultValue;
            if (defaultValue == DBNull.Value)
                throw new ArgumentException(SR.Arg_VarMissNull, "parameters");

            if (defaultValue != null && (argumentInfo.Transform & Transform.Nullable) != 0)
            {
                // In case if the parameter is nullable Enum type the ParameterInfo.DefaultValue returns a raw value which
                // needs to be parsed to the Enum type, for more info: https://github.com/dotnet/runtime/issues/12924
                // SAFETY: To be audited
                unsafe
                {
                    MethodTable* nullableType = argumentInfo.Type->NullableType;
                    if (nullableType->IsEnum)
                    {
                        defaultValue = Enum.ToObject(Type.GetTypeFromMethodTable(nullableType), defaultValue);
                    }
                }
            }

            return defaultValue;
        }

        private unsafe bool CheckArguments(
            Span<object?> copyOfParameters,
            void* byrefParameters,
            object?[] parameters,
            BinderBundle? binderBundle,
            Span<bool> shouldCopyBack)
        {
            bool needsCopyBack = false;

            for (int i = 0; i < parameters.Length; i++)
            {
                object? arg = parameters[i];

                ref readonly ArgumentInfo argumentInfo = ref _arguments[i];
                if ((argumentInfo.Transform & Transform.ByRef) != 0)
                {
                    shouldCopyBack[i] = true;
                    needsCopyBack = true;
                }

            Again:
                if (arg is null)
                {
                    // null is substituded by zero-initialized value for non-reference type
                    if ((argumentInfo.Transform & Transform.Reference) == 0)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            arg = RuntimeImports.RhNewObject(
                                (argumentInfo.Transform & (Transform.Pointer | Transform.FunctionPointer)) != 0 ?
                                    MethodTable.Of<IntPtr>() : argumentInfo.Type);
                        }
                    }
                }
                else
                {
                    // Check for Missing by comparing the type. It will save us from allocating the Missing instance
                    // unless it is needed.
                    if (arg.GetType() == typeof(Missing))
                    {
                        // Missing is substited by metadata default value
                        arg = GetCoercedDefaultValue(i, in argumentInfo);

                        // The metadata default value is written back into the parameters array after invocation.
                        shouldCopyBack[i] = true;
                        needsCopyBack = true;
                        if (arg is null)
                            goto Again; // Redo the argument handling to deal with null
                    }

                    MethodTable* srcEEType;
                    MethodTable* dstEEType;
                    // SAFETY: To be audited
                    unsafe
                    {
                        srcEEType = arg.GetMethodTable();
                        dstEEType = argumentInfo.Type;
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!(srcEEType == dstEEType ||
                            RuntimeImports.AreTypesAssignable(srcEEType, dstEEType) ||
                            (dstEEType->IsInterface && arg is System.Runtime.InteropServices.IDynamicInterfaceCastable castable
                                && castable.IsInterfaceImplemented(new RuntimeTypeHandle(dstEEType), throwIfNotImplemented: false))))
                        {
                            // ByRefs have to be exact match
                            if ((argumentInfo.Transform & Transform.ByRef) != 0)
                                throw InvokeUtils.CreateChangeTypeArgumentException(srcEEType, argumentInfo.Type, destinationIsByRef: true);

                            bool copyBack;
                            arg = InvokeUtils.CheckArgumentConversions(arg, argumentInfo.Type, InvokeUtils.CheckArgumentSemantics.DynamicInvoke, binderBundle, out copyBack);
                            if (copyBack)
                            {
                                shouldCopyBack[i] = true;
                                needsCopyBack = true;
                            }
                        }
                    }

                    if ((argumentInfo.Transform & Transform.Reference) == 0)
                    {
                        if ((argumentInfo.Transform & (Transform.ByRef | Transform.Nullable)) != 0)
                        {
                            // Rebox the value to avoid mutating the original box. This also takes care of
                            // T -> Nullable<T> transformation as side-effect.
                            object box;
                            // SAFETY: To be audited
                            unsafe
                            {
                                box = RuntimeImports.RhNewObject(argumentInfo.Type);
                                RuntimeImports.RhUnbox(arg, ref box.GetRawData(), argumentInfo.Type);
                            }
                            arg = box;
                        }
                    }
                }

                // We need to perform type safety validation against the incoming arguments, but we also need
                // to be resilient against the possibility that some other thread (or even the binder itself!)
                // may mutate the array after we've validated the arguments but before we've properly invoked
                // the method. The solution is to copy the arguments to a different, not-user-visible buffer
                // as we validate them. This separate array is also used to hold default values when 'null'
                // is specified for value types, and also used to hold the results from conversions such as
                // from Int16 to Int32.

                copyOfParameters[i] = arg!;

#pragma warning disable 9094
                // SAFETY: To be audited
                unsafe
                {
                    ((ByReference*)byrefParameters)[i] = new ByReference(ref (argumentInfo.Transform & Transform.Reference) != 0 ?
                        ref Unsafe.As<object?, byte>(ref copyOfParameters[i]) : ref arg.GetRawData());
                }
#pragma warning restore 9094
            }

            return needsCopyBack;
        }

        // This method is equivalent to the one above except that it takes 'Span<object>' instead of 'object[]'
        // for the parameters and does not require the use of 'BinderBundle' or check for 'Type.Missing'.
        private unsafe void CheckArguments(
            Span<object?> copyOfParameters,
            void* byrefParameters,
            Span<object?> parameters)
        {
            Debug.Assert(parameters.Length <= MaxStackAllocArgCount);

            ArgumentData<bool> copyBackStorage = default;
            Span<bool> shouldCopyBack = ((Span<bool>)copyBackStorage).Slice(0, parameters.Length);
            // SAFETY: To be audited
            unsafe
            {
                CheckArguments(copyOfParameters, byrefParameters, parameters, shouldCopyBack);
            }
        }

        private unsafe bool CheckArguments(
            Span<object?> copyOfParameters,
            void* byrefParameters,
            Span<object?> parameters,
            Span<bool> shouldCopyBack)
        {
            bool needsCopyBack = false;

            for (int i = 0; i < parameters.Length; i++)
            {
                object? arg = parameters[i];

                ref readonly ArgumentInfo argumentInfo = ref _arguments[i];
                if ((argumentInfo.Transform & Transform.ByRef) != 0)
                {
                    shouldCopyBack[i] = true;
                    needsCopyBack = true;
                }

                if (arg is null)
                {
                    // null is substituded by zero-initialized value for non-reference type
                    if ((argumentInfo.Transform & Transform.Reference) == 0)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            arg = RuntimeImports.RhNewObject(
                                (argumentInfo.Transform & (Transform.Pointer | Transform.FunctionPointer)) != 0 ?
                                    MethodTable.Of<IntPtr>() : argumentInfo.Type);
                        }
                    }
                }
                else
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        MethodTable* srcEEType = arg.GetMethodTable();
                        MethodTable* dstEEType = argumentInfo.Type;

                        if (!(srcEEType == dstEEType ||
                            RuntimeImports.AreTypesAssignable(srcEEType, dstEEType) ||
                            (dstEEType->IsInterface && arg is System.Runtime.InteropServices.IDynamicInterfaceCastable castable
                                && castable.IsInterfaceImplemented(new RuntimeTypeHandle(dstEEType), throwIfNotImplemented: false))))
                        {
                            // ByRefs have to be exact match
                            if ((argumentInfo.Transform & Transform.ByRef) != 0)
                                throw InvokeUtils.CreateChangeTypeArgumentException(srcEEType, argumentInfo.Type, destinationIsByRef: true);

                            arg = InvokeUtils.CheckArgumentConversions(arg, argumentInfo.Type, InvokeUtils.CheckArgumentSemantics.DynamicInvoke, binderBundle: null);
                        }
                    }

                    if ((argumentInfo.Transform & Transform.Reference) == 0)
                    {
                        if ((argumentInfo.Transform & (Transform.ByRef | Transform.Nullable)) != 0)
                        {
                            // Rebox the value to avoid mutating the original box. This also takes care of
                            // T -> Nullable<T> transformation as side-effect.
                            object box;
                            // SAFETY: To be audited
                            unsafe
                            {
                                box = RuntimeImports.RhNewObject(argumentInfo.Type);
                                RuntimeImports.RhUnbox(arg, ref box.GetRawData(), argumentInfo.Type);
                            }
                            arg = box;
                        }
                    }
                }

                // We need to perform type safety validation against the incoming arguments, but we also need
                // to be resilient against the possibility that some other thread (or even the binder itself!)
                // may mutate the array after we've validated the arguments but before we've properly invoked
                // the method. The solution is to copy the arguments to a different, not-user-visible buffer
                // as we validate them. This separate array is also used to hold default values when 'null'
                // is specified for value types, and also used to hold the results from conversions such as
                // from Int16 to Int32.

                copyOfParameters[i] = arg;

#pragma warning disable 9094
                // SAFETY: To be audited
                unsafe
                {
                    ((ByReference*)byrefParameters)[i] = new ByReference(ref (argumentInfo.Transform & Transform.Reference) != 0 ?
                        ref Unsafe.As<object?, byte>(ref copyOfParameters[i]) : ref arg.GetRawData());
                }
#pragma warning restore 9094
            }

            return needsCopyBack;
        }

        private void CopyBackToArray(ref object? src, object?[] dest, Span<bool> shouldCopyBack)
        {
            ArgumentInfo[] arguments = _arguments;

            for (int i = 0; i < dest.Length; i++)
            {
                if (shouldCopyBack[i])
                {
                    ref readonly ArgumentInfo argumentInfo = ref arguments[i];

                    object? obj = Unsafe.Add(ref src, i);

                    Transform transform = argumentInfo.Transform;
                    if ((transform & (Transform.Pointer | Transform.FunctionPointer | Transform.Nullable)) != 0)
                    {
                        if ((transform & Transform.Pointer) != 0)
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Type type = Type.GetTypeFromMethodTable(argumentInfo.Type);
                                Debug.Assert(type.IsPointer);
                                obj = Pointer.Box((void*)Unsafe.As<byte, IntPtr>(ref obj.GetRawData()), type);
                            }
                        }
                        else
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                obj = RuntimeExports.RhBox(
                                    (transform & Transform.FunctionPointer) != 0 ? MethodTable.Of<IntPtr>() : argumentInfo.Type,
                                    ref obj.GetRawData());
                            }
                        }
                    }

                    dest[i] = obj;
                }
            }
        }

        private void CopyBackToSpan(Span<object?> src, Span<object?> dest, Span<bool> shouldCopyBack)
        {
            ArgumentInfo[] arguments = _arguments;

            for (int i = 0; i < arguments.Length; i++)
            {
                ref readonly ArgumentInfo argumentInfo = ref arguments[i];

                if (shouldCopyBack[i])
                {
                    object? obj = src[i];

                    Transform transform = argumentInfo.Transform;
                    if ((transform & (Transform.Pointer | Transform.FunctionPointer | Transform.Nullable)) != 0)
                    {
                        if ((transform & Transform.Pointer) != 0)
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Type type = Type.GetTypeFromMethodTable(argumentInfo.Type);
                                Debug.Assert(type.IsPointer);
                                obj = Pointer.Box((void*)Unsafe.As<byte, IntPtr>(ref obj.GetRawData()), type);
                            }
                        }
                        else
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                obj = RuntimeExports.RhBox(
                                    (transform & Transform.FunctionPointer) != 0 ? MethodTable.Of<IntPtr>() : argumentInfo.Type,
                                    ref obj.GetRawData());
                            }
                        }
                    }

                    dest[i] = obj;
                }
            }
        }

        private object ReturnTransform(ref byte byref, bool wrapInTargetInvocationException)
        {
            if (Unsafe.IsNullRef(ref byref))
            {
                Debug.Assert((_returnTransform & Transform.ByRef) != 0);
                Exception exception = new NullReferenceException(SR.NullReference_InvokeNullRefReturned);
                if (wrapInTargetInvocationException)
                    exception = new TargetInvocationException(exception);
                throw exception;
            }

            object obj;
            if ((_returnTransform & Transform.Pointer) != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Type type = Type.GetTypeFromMethodTable(_returnType);
                    Debug.Assert(type.IsPointer);
                    obj = Pointer.Box((void*)Unsafe.As<byte, IntPtr>(ref byref), type);
                }
            }
            else if ((_returnTransform & Transform.FunctionPointer) != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(Type.GetTypeFromMethodTable(_returnType).IsFunctionPointer);
                    obj = RuntimeExports.RhBox(MethodTable.Of<IntPtr>(), ref byref);
                }
            }
            else if ((_returnTransform & Transform.Reference) != 0)
            {
                Debug.Assert((_returnTransform & Transform.ByRef) != 0);
                obj = Unsafe.As<byte, object>(ref byref);
            }
            else
            {
                Debug.Assert((_returnTransform & (Transform.ByRef | Transform.Nullable)) != 0);
                // SAFETY: To be audited
                unsafe
                {
                    obj = RuntimeExports.RhBox(_returnType, ref byref);
                }
            }
            return obj;
        }

        private const int MaxStackAllocArgCount = 4;

        [InlineArray(MaxStackAllocArgCount)]
        internal struct ArgumentData<T>
        {
            private T _arg0;
        }

        // Helper struct to avoid intermediate IntPtr[] allocation and RegisterForGCReporting in calls to the native reflection stack.
        [InlineArray(MaxStackAllocArgCount)]
        internal ref struct StackAllocatedByRefs
        {
            // We're intentionally taking advantage of the runtime functionality, even if the language functionality won't work
            // CS9184: 'Inline arrays' language feature is not supported for inline array types with element field which is either a 'ref' field, or has type that is not valid as a type argument.

#pragma warning disable CS9184
            internal ref byte _arg0;
#pragma warning restore CS9184
        }
    }
}
