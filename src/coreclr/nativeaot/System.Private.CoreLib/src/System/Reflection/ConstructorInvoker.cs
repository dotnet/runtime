// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Runtime.MethodInfos;
using System.Runtime.CompilerServices;

using Internal.Reflection.Core.Execution;

namespace System.Reflection
{
    public sealed class ConstructorInvoker
    {
        private readonly MethodBaseInvoker _methodBaseInvoker;
        private readonly int _argCount;

        internal ConstructorInvoker(RuntimeConstructorInfo constructor)
        {
            _methodBaseInvoker = constructor.MethodInvoker;
            _argCount = constructor.GetParametersAsSpan().Length;
        }

        public static ConstructorInvoker Create(ConstructorInfo constructor)
        {
            ArgumentNullException.ThrowIfNull(constructor);

            if (constructor is not RuntimeConstructorInfo runtimeConstructor)
            {
                throw new ArgumentException(SR.Argument_MustBeRuntimeConstructorInfo, nameof(constructor));
            }

            return new ConstructorInvoker(runtimeConstructor);
        }

        [DebuggerGuidedStepThrough]
        public object Invoke()
        {
            if (_argCount != 0)
            {
                ThrowTargetParameterCountException();
            }

            object result = _methodBaseInvoker.CreateInstanceWithFewArgs(default);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object Invoke(object? arg1)
        {
            if (_argCount != 1)
            {
                ThrowTargetParameterCountException();
            }

            object result = _methodBaseInvoker.CreateInstanceWithFewArgs(new Span<object?>(ref arg1));
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object Invoke(object? arg1, object? arg2)
        {
            if (_argCount != 2)
            {
                ThrowTargetParameterCountException();
            }

            InlineArray2<object?> argStorage = default;
            argStorage[0] = arg1;
            argStorage[1] = arg2;
            object result = _methodBaseInvoker.CreateInstanceWithFewArgs(argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object Invoke(object? arg1, object? arg2, object? arg3)
        {
            if (_argCount != 3)
            {
                ThrowTargetParameterCountException();
            }

            InlineArray3<object?> argStorage = default;
            argStorage[0] = arg1;
            argStorage[1] = arg2;
            argStorage[2] = arg3;
            object result = _methodBaseInvoker.CreateInstanceWithFewArgs(argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object Invoke(object? arg1, object? arg2, object? arg3, object? arg4)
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
            object result = _methodBaseInvoker.CreateInstanceWithFewArgs(argStorage);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [DebuggerGuidedStepThrough]
        public object Invoke(Span<object?> arguments)
        {
            if (_argCount != arguments.Length)
            {
                ThrowTargetParameterCountException();
            }

            object result = _methodBaseInvoker.CreateInstance(arguments);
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
