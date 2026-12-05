// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection.Runtime.General;
using System.Runtime.CompilerServices;

using Internal.Metadata.NativeFormat;
using Internal.Reflection.Core.Execution;

namespace System.Reflection.Runtime.MethodInfos
{
    //
    // The runtime's implementation of ConstructorInfo.
    //
    internal abstract partial class RuntimeConstructorInfo : ConstructorInfo
    {
        public abstract override MethodAttributes Attributes { get; }

        public abstract override CallingConventions CallingConvention { get; }

        public sealed override bool ContainsGenericParameters
        {
            get
            {
                return DeclaringType.ContainsGenericParameters;
            }
        }

        public abstract override Type DeclaringType { get; }

        public sealed override object[] GetCustomAttributes(bool inherit) =>
            RuntimeCustomAttribute.GetCustomAttributes(this, (RuntimeType)typeof(object));

        public sealed override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            ArgumentNullException.ThrowIfNull(attributeType);

            if (attributeType.UnderlyingSystemType is not RuntimeType attributeRuntimeType)
                throw new ArgumentException(SR.Arg_MustBeType, nameof(attributeType));

            return RuntimeCustomAttribute.GetCustomAttributes(this, attributeRuntimeType);
        }

        public sealed override IList<CustomAttributeData> GetCustomAttributesData() => RuntimeCustomAttributeData.GetCustomAttributesInternal(this);

        internal virtual MetadataReader? GetMetadataReader() => null;

        internal virtual CustomAttributeHandleCollection GetCustomAttributeHandles() => default;

        public sealed override bool IsDefined(Type attributeType, bool inherit)
        {
            ArgumentNullException.ThrowIfNull(attributeType);

            if (attributeType.UnderlyingSystemType is not RuntimeType attributeRuntimeType)
                throw new ArgumentException(SR.Arg_MustBeType, nameof(attributeType));

            return RuntimeCustomAttribute.IsDefined(this, attributeRuntimeType);
        }

        [RequiresUnreferencedCode("Trimming may change method bodies. For example it can change some instructions, remove branches or local variables.")]
        public sealed override MethodBody GetMethodBody()
        {
            throw new PlatformNotSupportedException();
        }

        public sealed override ParameterInfo[] GetParameters()
        {
            RuntimeParameterInfo[] parameters = RuntimeParameters;
            if (parameters.Length == 0)
                return Array.Empty<ParameterInfo>();
            ParameterInfo[] result = new ParameterInfo[parameters.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = parameters[i];
            return result;
        }

        public sealed override ReadOnlySpan<ParameterInfo> GetParametersAsSpan()
        {
            return RuntimeParameters;
        }

        internal RuntimeType[] ArgumentTypes
        {
            get
            {
                RuntimeType[]? argumentTypes = _lazyArgumentTypes;
                if (argumentTypes is null)
                {
                    ReadOnlySpan<ParameterInfo> parameters = GetParametersAsSpan();
                    argumentTypes = new RuntimeType[parameters.Length];
                    for (int i = 0; i < argumentTypes.Length; i++)
                    {
                        argumentTypes[i] = (RuntimeType)parameters[i].ParameterType;
                    }
                    _lazyArgumentTypes = argumentTypes;
                }

                return argumentTypes;
            }
        }

        public abstract override bool HasSameMetadataDefinitionAs(MemberInfo other);

        public abstract override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture);

        [DebuggerGuidedStepThrough]
        public sealed override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            parameters ??= Array.Empty<object>();
            MethodBaseInvoker? methodInvoker = _lazyMethodInvoker;
            if (methodInvoker is null)
            {
                if (IsStatic && !ContainsGenericParameters)
                {
                    if (ArgumentTypes.Length != parameters.Length)
                        throw new TargetParameterCountException(SR.Arg_ParmCnt);

                    InvokeClassConstructor();
                    return null;
                }

                methodInvoker = MethodInvoker;
            }

            Debug.Assert(!IsStatic && !ContainsGenericParameters);
            object? result = methodInvoker.Invoke(obj, parameters, binder, invokeAttr, culture);
            DebugAnnotations.PreviousCallContainsDebuggerStepInCode();
            return result;
        }

        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2059:RunClassConstructor",
            Justification = "This ConstructorInfo instance represents the static constructor itself, so if this object was created, the static constructor exists.")]
        private void InvokeClassConstructor()
        {
            // Module constructors are not exposed as ConstructorInfo in NativeAOT and run eagerly.
            Debug.Assert(DeclaringType.Name != "<Module>");
            RuntimeHelpers.RunClassConstructor(DeclaringType.TypeHandle);
        }

        internal abstract override MethodBase MetadataDefinitionMethod { get; }

        public abstract override int MetadataToken
        {
            get;
        }

        public sealed override Module Module
        {
            get
            {
                return DeclaringType.Module;
            }
        }

        public sealed override bool IsConstructedGenericMethod
        {
            get
            {
                return false;
            }
        }

        public sealed override bool IsGenericMethod
        {
            get
            {
                return false;
            }
        }

        public sealed override bool IsGenericMethodDefinition
        {
            get
            {
                return false;
            }
        }

        public abstract override MethodImplAttributes MethodImplementationFlags { get; }

        public abstract override string Name { get; }

        public abstract override bool Equals(object obj);

        public abstract override int GetHashCode();

        public sealed override Type ReflectedType
        {
            get
            {
                // Constructors are always looked up as if BindingFlags.DeclaredOnly were specified. Thus, the ReflectedType will always be the DeclaringType.
                return DeclaringType;
            }
        }

        public abstract override string ToString();

        public abstract override RuntimeMethodHandle MethodHandle { get; }

        protected internal MethodBaseInvoker MethodInvoker
        {
            get
            {
                MethodBaseInvoker? methodInvoker = _lazyMethodInvoker;
                if (methodInvoker is null)
                {
                    if (ContainsGenericParameters)
                        throw new MemberAccessException(SR.Format(SR.Acc_CreateGenericEx, DeclaringType));

                    methodInvoker = UncachedMethodInvoker;
                    Debug.Assert(!IsStatic);
                    _lazyMethodInvoker = methodInvoker;
                }

                return methodInvoker;
            }
        }

        // Open generic invokers must not be cached because invocation needs separate validation.
        internal IntPtr LdFtnResult => (_lazyMethodInvoker ?? UncachedMethodInvoker).LdFtnResult;

        protected abstract RuntimeParameterInfo[] RuntimeParameters { get; }

        protected abstract MethodBaseInvoker UncachedMethodInvoker { get; }

        private volatile MethodBaseInvoker _lazyMethodInvoker;
        private volatile RuntimeType[]? _lazyArgumentTypes;
    }
}
