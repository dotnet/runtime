// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System
{
    public static partial class AppContext
    {
        // Keep in sync with IsKnownHostProperty in src/coreclr/dlls/mscoree/exports.cpp.
        private static bool IsKnownHostProperty(string name)
            => name is "TRUSTED_PLATFORM_ASSEMBLIES"
                    or "NATIVE_DLL_SEARCH_DIRECTORIES"
                    or "PLATFORM_RESOURCE_ROOTS"
                    or "APP_PATHS";

        private static bool TryGetHostPropertyValue(string name, out string? value)
        {
            value = null;
            // SAFETY: To be audited
            unsafe
            {
                return TryGetHostPropertyValue(name, new StringHandleOnStack(ref value));
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "AppContext_TryGetHostPropertyValue", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool TryGetHostPropertyValue(string name, StringHandleOnStack retValue);

        [UnmanagedCallersOnly]
        private static unsafe void OnProcessExit(Exception* pException)
        {
            try
            {
                OnProcessExit();
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        private static unsafe void OnUnhandledException(object* pException, Exception* pOutException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    OnUnhandledException(*pException);
                }
            }
            catch
            {
                // The VM does not expect exceptions to propagate out of this callback
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void OnFirstChanceException(Exception* pException, Exception* pOutException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    OnFirstChanceException(*pException);
                }
            }
            catch
            {
                // The VM does not expect exceptions to propagate out of this callback
            }
        }

        static partial void SetFirstChanceExceptionHandler()
        {
            // SAFETY: To be audited
            unsafe
            {
                SetFirstChanceExceptionHandlerInternal();
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "AppContext_SetFirstChanceExceptionHandler")]
        [SuppressGCTransition]
        private static unsafe partial void SetFirstChanceExceptionHandlerInternal();
    }
}
