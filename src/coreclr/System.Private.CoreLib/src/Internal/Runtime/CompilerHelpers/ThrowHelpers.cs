// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Internal.Runtime.CompilerHelpers
{
    internal static partial class ThrowHelpers
    {
        [DoesNotReturn]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_ThrowAmbiguousResolutionException")]
        private static unsafe partial void ThrowAmbiguousResolutionException(MethodTable* targetType, MethodTable* interfaceType, void* methodDesc);

        [DoesNotReturn]
        [DebuggerHidden]
        internal static unsafe void ThrowAmbiguousResolutionException(
            void* method,           // MethodDesc*
            void* interfaceType,    // MethodTable*
            void* targetType)       // MethodTable*
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowAmbiguousResolutionException((MethodTable*)targetType, (MethodTable*)interfaceType, method);
            }
        }

        [DoesNotReturn]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_ThrowEntryPointNotFoundException")]
        private static unsafe partial void ThrowEntryPointNotFoundException(MethodTable* targetType, MethodTable* interfaceType, void* methodDesc);

        [DoesNotReturn]
        [DebuggerHidden]
        internal static unsafe void ThrowEntryPointNotFoundException(
            void* method,           // MethodDesc*
            void* interfaceType,    // MethodTable*
            void* targetType)       // MethodTable*
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowEntryPointNotFoundException((MethodTable*)targetType, (MethodTable*)interfaceType, method);
            }
        }

        [DoesNotReturn]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_ThrowMethodAccessException")]
        private static unsafe partial void ThrowMethodAccessExceptionInternal(void* caller, void* callee);

        // implementation of CORINFO_HELP_METHOD_ACCESS_EXCEPTION
        [DoesNotReturn]
        [DebuggerHidden]
        internal static unsafe void ThrowMethodAccessException(
            void* caller,   // MethodDesc*
            void* callee)   // MethodDesc*
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowMethodAccessExceptionInternal(caller, callee);
            }
        }

        [DoesNotReturn]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_ThrowFieldAccessException")]
        private static unsafe partial void ThrowFieldAccessExceptionInternal(void* caller, void* callee);

        // implementation of CORINFO_HELP_FIELD_ACCESS_EXCEPTION
        [DoesNotReturn]
        [DebuggerHidden]
        internal static unsafe void ThrowFieldAccessException(
            void* caller,   // MethodDesc*
            void* callee)   // FieldDesc*
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowFieldAccessExceptionInternal(caller, callee);
            }
        }

        [DoesNotReturn]
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_ThrowClassAccessException")]
        private static unsafe partial void ThrowClassAccessExceptionInternal(void* caller, void* callee);

        // implementation of CORINFO_HELP_CLASS_ACCESS_EXCEPTION
        [DoesNotReturn]
        [DebuggerHidden]
        internal static unsafe void ThrowClassAccessException(
            void* caller,   // MethodDesc*
            void* callee)   // Type handle
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowClassAccessExceptionInternal(caller, callee);
            }
        }
    }
}
