// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Runtime.MethodInfos;
using System.Runtime.CompilerServices;

using Internal.Reflection.Core.Execution;

namespace System.Reflection
{
    public sealed class MethodInvoker
    {
        private readonly MethodBaseInvoker _methodBaseInvoker;
        private readonly int _argCount;

        internal MethodInvoker(RuntimeMethodInfo method)
        {
            _methodBaseInvoker = method.MethodInvoker;
            _argCount = method.GetParametersAsSpan().Length;
        }

        internal MethodInvoker(RuntimeConstructorInfo constructor)
        {
            _methodBaseInvoker = constructor.MethodInvoker;
            _argCount = constructor.GetParametersAsSpan().Length;
        }

        public static MethodInvoker Create(MethodBase method)
        {
            ArgumentNullException.ThrowIfNull(method);

            if (method is RuntimeMethodInfo rmi)
            {
                return new MethodInvoker(rmi);
            }

            if (method is RuntimeConstructorInfo rci)
            {
                // This is useful for calling a constructor on an already-initialized object
                // such as created from RuntimeHelpers.GetUninitializedObject(Type).
                return new MethodInvoker(rci);
            }

            throw new ArgumentException(SR.Argument_MustBeRuntimeMethod, nameof(method));
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj)
        {
            if (_argCount != 0)
            {
                ThrowTargetParameterCountException();
            }

            object? result = _methodBaseInvoker.InvokeDirectWithFewArgs(obj, default);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj, object? arg1)
        {
            if (_argCount != 1)
            {
                ThrowTargetParameterCountException();
            }

            object? result = _methodBaseInvoker.InvokeDirectWithFewArgs(obj, new Span<object?>(ref arg1));
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj, object? arg1, object? arg2)
        {
            if (_argCount != 2)
            {
                ThrowTargetParameterCountException();
            }

            InlineArray2<object?> argStorage = default;
            argStorage[0] = arg1;
            argStorage[1] = arg2;

            object? result = _methodBaseInvoker.InvokeDirectWithFewArgs(obj, argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj, object? arg1, object? arg2, object? arg3)
        {
            if (_argCount != 3)
            {
                ThrowTargetParameterCountException();
            }

            InlineArray3<object?> argStorage = default;
            argStorage[0] = arg1;
            argStorage[1] = arg2;
            argStorage[2] = arg3;

            object? result = _methodBaseInvoker.InvokeDirectWithFewArgs(obj, argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj, object? arg1, object? arg2, object? arg3, object? arg4)
        {
            if (_argCount != 4)
            {
                ThrowTargetParameterCountException();
            }

            InlineArray4<object?> argStorage = default;
            argStorage[0] = arg1;
            argStorage[1] = arg2;
            argStorage[2] = arg3;
            argStorage[3] = arg4;

            object? result = _methodBaseInvoker.InvokeDirectWithFewArgs(obj, argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object? Invoke(object? obj, Span<object?> arguments)
        {
            if (_argCount != arguments.Length)
            {
                ThrowTargetParameterCountException();
            }

            object? result = _methodBaseInvoker.Invoke(obj, arguments);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DoesNotReturn]
        private static void ThrowTargetParameterCountException()
        {
            throw new TargetParameterCountException(SR.Arg_ParmCnt);
        }
    }
}
