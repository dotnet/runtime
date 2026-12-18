// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System
{
    internal sealed partial class Signature
    {
        //
        // Keep the layout in sync with SignatureNative in the VM
        //
        private RuntimeType[]? _arguments;
        private RuntimeType _declaringType;
        private RuntimeType _returnTypeORfieldType;
#pragma warning disable CA1823, 169
        private object? _keepAlive;
#pragma warning restore CA1823, 169
        private unsafe void* _sig;
        private int _csig;
        private int _managedCallingConventionAndArgIteratorFlags; // lowest byte is CallingConvention, upper 3 bytes are ArgIterator flags
#pragma warning disable CA1823, 169
        private int _nSizeOfArgStack;
#pragma warning restore CA1823, 169
        private RuntimeMethodHandleInternal _pMethod;

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Signature_Init")]
        private static unsafe partial void Init(
            ObjectHandleOnStack _this,
            void* pCorSig, int cCorSig,
            RuntimeFieldHandleInternal fieldHandle,
            RuntimeMethodHandleInternal methodHandle);

        [MemberNotNull(nameof(_returnTypeORfieldType))]
        private unsafe void Init(
            void* pCorSig, int cCorSig,
            RuntimeFieldHandleInternal fieldHandle,
            RuntimeMethodHandleInternal methodHandle)
        {
            Signature _this = this;
            // SAFETY: To be audited
            unsafe
            {
                Init(ObjectHandleOnStack.Create(ref _this),
                    pCorSig, cCorSig,
                    fieldHandle,
                    methodHandle);
            }
            Debug.Assert(_returnTypeORfieldType != null);
        }

        public Signature(
            IRuntimeMethodInfo methodHandle,
            RuntimeType[] arguments,
            RuntimeType returnType,
            CallingConventions callingConvention)
        {
            _arguments = arguments;
            _returnTypeORfieldType = returnType;
            _managedCallingConventionAndArgIteratorFlags = (int)callingConvention;
            Debug.Assert((_managedCallingConventionAndArgIteratorFlags & 0xffffff00) == 0);
            _pMethod = IRuntimeMethodInfo.GetValue(methodHandle);

            _declaringType = RuntimeMethodHandle.GetDeclaringType(_pMethod);
            // SAFETY: To be audited
            unsafe
            {
                Init(null, 0, default, _pMethod);
            }
            GC.KeepAlive(methodHandle);
        }

        public Signature(IRuntimeMethodInfo methodHandle, RuntimeType declaringType)
        {
            _declaringType = declaringType;
            // SAFETY: To be audited
            unsafe
            {
                Init(null, 0, default, IRuntimeMethodInfo.GetValue(methodHandle));
            }
            GC.KeepAlive(methodHandle);
        }

        public Signature(IRuntimeFieldInfo fieldHandle, RuntimeType declaringType)
        {
            _declaringType = declaringType;
            // SAFETY: To be audited
            unsafe
            {
                Init(null, 0, fieldHandle.Value, default);
            }
            GC.KeepAlive(fieldHandle);
        }

        public unsafe Signature(void* pCorSig, int cCorSig, RuntimeType declaringType)
        {
            _declaringType = declaringType;
            // SAFETY: To be audited
            unsafe
            {
                Init(pCorSig, cCorSig, default, default);
            }
        }

        internal CallingConventions CallingConvention => (CallingConventions)(_managedCallingConventionAndArgIteratorFlags & 0xff);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Signature_AreEqual")]
        private static unsafe partial Interop.BOOL AreEqual(
            void* sig1, int csig1, QCallTypeHandle type1,
            void* sig2, int csig2, QCallTypeHandle type2);

        internal static bool AreEqual(Signature sig1, Signature sig2)
        {
            // SAFETY: To be audited
            unsafe
            {
                return AreEqual(
                    sig1._sig, sig1._csig, new QCallTypeHandle(ref sig1._declaringType),
                    sig2._sig, sig2._csig, new QCallTypeHandle(ref sig2._declaringType)) != Interop.BOOL.FALSE;
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Signature_ResolveCustomModifier")]
        private static unsafe partial void ResolveCustomModifier(
            ObjectHandleOnStack sigObj,
            int token,
            ObjectHandleOnStack result);

        private RuntimeType ResolveCustomModifier(SignatureTypeHandle modifierType)
        {
            if (modifierType.IsInternal)
                return RuntimeTypeHandle.GetRuntimeTypeFromHandle(modifierType.Value);

            Signature _this = this;
            RuntimeType? result = null;
            // SAFETY: To be audited
            unsafe
            {
                ResolveCustomModifier(
                    ObjectHandleOnStack.Create(ref _this),
                    (int)modifierType.Value,
                    ObjectHandleOnStack.Create(ref result));
            }
            Debug.Assert(result is not null);
            return result;
        }
    }
}
