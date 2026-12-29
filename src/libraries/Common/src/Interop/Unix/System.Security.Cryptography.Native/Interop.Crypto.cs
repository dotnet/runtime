// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

using TrackedAllocationDelegate = System.Action<System.IntPtr, ulong, System.IntPtr, int>;

internal static partial class Interop
{
    internal static partial class Crypto
    {
        internal delegate int NegativeSizeReadMethod<in THandle>(THandle handle, byte[]? buf, int cBuf);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioTell")]
        internal static unsafe partial int CryptoNative_BioTell(SafeBioHandle bio);

        internal static int BioTell(SafeBioHandle bio)
        {
            int ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = CryptoNative_BioTell(bio);
            }
            if (ret < 0)
            {
                throw CreateOpenSslCryptographicException();
            }

            return ret;
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_BioSeek")]
        internal static unsafe partial int BioSeek(SafeBioHandle bio, int pos);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509Thumbprint")]
        private static unsafe partial int GetX509Thumbprint(SafeX509Handle x509, byte[]? buf, int cBuf);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509NameRawBytes")]
        private static unsafe partial int GetX509NameRawBytes(IntPtr x509Name, byte[]? buf, int cBuf);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_ReadX509AsDerFromBio")]
        internal static unsafe partial SafeX509Handle ReadX509AsDerFromBio(SafeBioHandle bio);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509CrlNextUpdate")]
        internal static unsafe partial IntPtr GetX509CrlNextUpdate(SafeX509CrlHandle crl);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509Version")]
        internal static unsafe partial int GetX509Version(SafeX509Handle x509);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509PublicKeyParameterBytes")]
        private static unsafe partial int GetX509PublicKeyParameterBytes(SafeX509Handle x509, byte[]? buf, int cBuf);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509NameInfo")]
        internal static unsafe partial SafeBioHandle GetX509NameInfo(SafeX509Handle x509, int nameType, [MarshalAs(UnmanagedType.Bool)] bool forIssuer);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetAsn1StringBytes")]
        private static unsafe partial int GetAsn1StringBytes(IntPtr asn1, byte[]? buf, int cBuf);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_PushX509StackField")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool PushX509StackField(SafeX509StackHandle stack, SafeX509Handle x509);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_PushX509StackField")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool PushX509StackField(SafeSharedX509StackHandle stack, SafeX509Handle x509);

        internal static string? GetX509RootStorePath(out bool defaultPath)
        {
            byte usedDefault;
            byte* ptr;
            // SAFETY: To be audited
            unsafe
            {
                ptr = GetX509RootStorePath_private(&usedDefault);
            }
            defaultPath = (usedDefault != 0);
            return Utf8StringMarshaller.ConvertToManaged(ptr);
        }

        internal static string? GetX509RootStoreFile()
        {
            byte unused;
            // SAFETY: To be audited
            unsafe
            {
                return Utf8StringMarshaller.ConvertToManaged(GetX509RootStoreFile_private(&unused));
            }
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509RootStorePath")]
        private static unsafe partial byte* GetX509RootStorePath_private(byte* defaultPath);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetX509RootStoreFile")]
        private static unsafe partial byte* GetX509RootStoreFile_private(byte* defaultPath);

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial int CryptoNative_X509StoreSetVerifyTime(
            SafeX509StoreHandle ctx,
            long unixTime);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_CheckX509IpAddress", StringMarshalling = StringMarshalling.Utf8)]
        internal static unsafe partial int CheckX509IpAddress(SafeX509Handle x509, byte[] addressBytes, int addressLen, string hostname, int cchHostname);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_CheckX509Hostname", StringMarshalling = StringMarshalling.Utf8)]
        internal static unsafe partial int CheckX509Hostname(SafeX509Handle x509, string hostname, int cchHostname);

        [LibraryImport(Libraries.CryptoNative, StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial int CryptoNative_IsSignatureAlgorithmAvailable(string algorithm);

        internal static string? IsSignatureAlgorithmAvailable(string algorithm)
        {
            const int Available = 1;
            const int NotAvailable = 0;

            int ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = CryptoNative_IsSignatureAlgorithmAvailable(algorithm);
            }
            return ret switch
            {
                Available => algorithm,
                NotAvailable => null,
                int other => throw Fail(other),
            };

            static CryptographicException Fail(int result)
            {
                Debug.Fail($"Unexpected result {result} from {nameof(CryptoNative_IsSignatureAlgorithmAvailable)}");
                return new CryptographicException();
            }
        }

        internal static byte[] GetAsn1StringBytes(IntPtr asn1)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetDynamicBuffer(GetAsn1StringBytes, asn1);
            }
        }

        internal static byte[] GetX509Thumbprint(SafeX509Handle x509)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetDynamicBuffer(GetX509Thumbprint, x509);
            }
        }

        internal static X500DistinguishedName LoadX500Name(IntPtr namePtr)
        {
            CheckValidOpenSslHandle(namePtr);

            byte[] buf;
            // SAFETY: To be audited
            unsafe
            {
                buf = GetDynamicBuffer(GetX509NameRawBytes, namePtr);
            }
            return new X500DistinguishedName(buf);
        }

        internal static byte[]? GetX509PublicKeyParameterBytes(SafeX509Handle x509)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetNullableDynamicBuffer(GetX509PublicKeyParameterBytes, x509);
            }
        }

        internal static void X509StoreSetVerifyTime(SafeX509StoreHandle ctx, DateTimeOffset verifyTime)
        {
            int succeeded;
            // SAFETY: To be audited
            unsafe
            {
                succeeded = CryptoNative_X509StoreSetVerifyTime(ctx, verifyTime.ToUnixTimeSeconds());
            }

            if (succeeded != 1)
            {
                throw Interop.Crypto.CreateOpenSslCryptographicException();
            }
        }

        internal static byte[] GetDynamicBuffer<THandle>(NegativeSizeReadMethod<THandle> method, THandle handle)
        {
            int negativeSize = method(handle, null, 0);

            if (negativeSize > 0)
            {
                throw Interop.Crypto.CreateOpenSslCryptographicException();
            }

            byte[] bytes = new byte[-negativeSize];

            int ret = method(handle, bytes, bytes.Length);

            if (ret != 1)
            {
                throw Interop.Crypto.CreateOpenSslCryptographicException();
            }

            return bytes;
        }

        internal static byte[]? GetNullableDynamicBuffer<THandle>(NegativeSizeReadMethod<THandle> method, THandle handle)
        {
            const int MissingData = 2;
            const int DataCopied = 1;
            int returnValue = method(handle, null, 0);

            if (returnValue == MissingData)
            {
                return null;
            }

            if (returnValue > 0)
            {
                throw Interop.Crypto.CreateOpenSslCryptographicException();
            }

            byte[] bytes = new byte[-returnValue];

            int ret = method(handle, bytes, bytes.Length);

            if (ret != DataCopied)
            {
                throw Interop.Crypto.CreateOpenSslCryptographicException();
            }

            return bytes;
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_GetMemoryUse")]
        private static unsafe partial void GetMemoryUse(ref long memoryUse, ref long allocationCount);

        internal static long GetOpenSslAllocatedMemory()
        {
            long used = 0;
            long count = 0;
            // SAFETY: To be audited
            unsafe
            {
                GetMemoryUse(ref used, ref count);
            }
            return used;
        }

        internal static long GetOpenSslAllocationCount()
        {
            long used = 0;
            long count = 0;
            // SAFETY: To be audited
            unsafe
            {
                GetMemoryUse(ref used, ref count);
            }
            return count;
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EnableMemoryTracking")]
        internal static unsafe partial void EnableMemoryTracking(int enable);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_ForEachTrackedAllocation")]
        private static unsafe partial void ForEachTrackedAllocation(delegate* unmanaged<IntPtr, ulong, char*, int, IntPtr, void> callback, IntPtr ctx);

        internal static void ForEachTrackedAllocation(TrackedAllocationDelegate callback)
        {
            // SAFETY: To be audited
            unsafe
            {
                ForEachTrackedAllocation(&MemoryTrackingCallback, (IntPtr)(&callback));
            }
        }

        [UnmanagedCallersOnly]
        private static unsafe void MemoryTrackingCallback(IntPtr ptr, ulong size, char* file, int line, IntPtr ctx)
        {
            TrackedAllocationDelegate callback;
            // SAFETY: To be audited
            unsafe
            {
                callback = *(TrackedAllocationDelegate*)ctx;
            }
            callback(ptr, size, (IntPtr)file, line);
        }

        internal static void EnableMemoryTracking()
        {
            // SAFETY: To be audited
            unsafe
            {
                EnableMemoryTracking(1);
            }
        }

        internal static void DisableMemoryTracking()
        {
            // SAFETY: To be audited
            unsafe
            {
                EnableMemoryTracking(0);
            }
        }
    }
}
