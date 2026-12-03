// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace System.Runtime.InteropServices
{
    // Marshal COM APIs for runtimes without built-in COM support. Behavior matches CoreCLR:
    //  - Native AOT on Windows matches CoreCLR with built-in COM disabled. APIs throw
    //    NotSupportedException, except those that can be serviced by the global ComWrappers instance.
    //  - Other platforms match CoreCLR without COM support. APIs throw PlatformNotSupportedException.
    public static partial class Marshal
    {
        internal static bool IsBuiltInComSupported => false;

#if NATIVEAOT && TARGET_WINDOWS
        private static NotSupportedException CreateComNotSupportedException() => new NotSupportedException(SR.NotSupported_COM);
#else
        private static PlatformNotSupportedException CreateComNotSupportedException() => new PlatformNotSupportedException(SR.PlatformNotSupported_ComInterop);
#endif

        public static int GetHRForException(Exception? e)
        {
            return e?.HResult ?? 0;
        }

        public static bool AreComObjectsAvailableForCleanup() => false;

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IntPtr CreateAggregatedObject(IntPtr pOuter, object o)
        {
            throw CreateComNotSupportedException();
        }

        [RequiresUnreferencedCode("Built-in COM support is not trim compatible", Url = "https://aka.ms/dotnet-illink/com")]
        [SupportedOSPlatform("windows")]
        public static object BindToMoniker(string monikerName)
        {
            throw CreateComNotSupportedException();
        }

        public static void CleanupUnusedObjectsInCurrentContext()
        {
        }

        [SupportedOSPlatform("windows")]
        public static IntPtr CreateAggregatedObject<T>(IntPtr pOuter, T o) where T : notnull
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [return: NotNullIfNotNull(nameof(o))]
        public static object? CreateWrapperOfType(object? o, Type t)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static TWrapper CreateWrapperOfType<T, TWrapper>(T? o)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static void ChangeWrapperHandleStrength(object otp, bool fIsWeak)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static int FinalReleaseComObject(object o)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IntPtr GetComInterfaceForObject(object o, Type T)
        {
#if NATIVEAOT && TARGET_WINDOWS
            ArgumentNullException.ThrowIfNull(o);
            ArgumentNullException.ThrowIfNull(T);

            return ComWrappers.ComInterfaceForObject(o, T.GUID);
#else
            throw CreateComNotSupportedException();
#endif
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IntPtr GetComInterfaceForObject(object o, Type T, CustomQueryInterfaceMode mode)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static IntPtr GetComInterfaceForObject<T, TInterface>([DisallowNull] T o)
        {
#if NATIVEAOT && TARGET_WINDOWS
            return GetComInterfaceForObject(o!, typeof(T));
#else
            throw CreateComNotSupportedException();
#endif
        }

        [SupportedOSPlatform("windows")]
        public static object? GetComObjectData(object obj, object key)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static IntPtr GetIDispatchForObject(object o)
        {
#if NATIVEAOT && TARGET_WINDOWS
            ArgumentNullException.ThrowIfNull(o);

            return ComWrappers.ComInterfaceForObject(o, new Guid(0x00020400, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46) /* IID_IDispatch */);
#else
            throw CreateComNotSupportedException();
#endif
        }

        [SupportedOSPlatform("windows")]
        public static IntPtr GetIUnknownForObject(object o)
        {
#if NATIVEAOT && TARGET_WINDOWS
            return ComWrappers.ComInterfaceForObject(o);
#else
            throw CreateComNotSupportedException();
#endif
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void GetNativeVariantForObject(object? obj, IntPtr pDstNativeVariant)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void GetNativeVariantForObject<T>(T? obj, IntPtr pDstNativeVariant)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static object GetTypedObjectForIUnknown(IntPtr pUnk, Type t)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static object GetObjectForIUnknown(IntPtr pUnk)
        {
#if NATIVEAOT && TARGET_WINDOWS
            return ComWrappers.ComObjectForInterface(pUnk, CreateObjectFlags.TrackerObject | CreateObjectFlags.Unwrap);
#else
            throw CreateComNotSupportedException();
#endif
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object? GetObjectForNativeVariant(IntPtr pSrcNativeVariant)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static T? GetObjectForNativeVariant<T>(IntPtr pSrcNativeVariant)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object?[] GetObjectsForNativeVariants(IntPtr aSrcNativeVariant, int cVars)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static T[] GetObjectsForNativeVariants<T>(IntPtr aSrcNativeVariant, int cVars)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static int GetStartComSlot(Type t)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static int GetEndComSlot(Type t)
        {
            throw CreateComNotSupportedException();
        }

#pragma warning disable IDE0060
        internal static Type? GetTypeFromCLSID(Guid clsid, string? server, bool throwOnError)
        {
#if NATIVEAOT && TARGET_WINDOWS
            // Matches CoreCLR, where throwOnError doesn't apply when built-in COM is disabled.
            throw CreateComNotSupportedException();
#else
            if (throwOnError)
                throw CreateComNotSupportedException();

            return null;
#endif
        }
#pragma warning restore IDE0060

        [SupportedOSPlatform("windows")]
        public static string GetTypeInfoName(ITypeInfo typeInfo)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static object GetUniqueObjectForIUnknown(IntPtr unknown)
        {
            throw CreateComNotSupportedException();
        }

        public static bool IsComObject(object o)
        {
            ArgumentNullException.ThrowIfNull(o);

            return false;
        }

        public static bool IsTypeVisibleFromCom(Type t)
        {
            ArgumentNullException.ThrowIfNull(t);

            return false;
        }

        [SupportedOSPlatform("windows")]
        public static int ReleaseComObject(object o)
        {
            throw CreateComNotSupportedException();
        }

        [SupportedOSPlatform("windows")]
        public static bool SetComObjectData(object obj, object key, object? data)
        {
            throw CreateComNotSupportedException();
        }
    }
}
