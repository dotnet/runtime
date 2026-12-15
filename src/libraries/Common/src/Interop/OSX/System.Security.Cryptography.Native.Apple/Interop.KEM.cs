// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.Apple;
using Swift.Runtime;

#pragma warning disable CS3016 // Arrays as attribute arguments are not CLS Compliant

internal static partial class Interop
{
    internal static partial class AppleCrypto
    {
        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial SafeMLKemKeyHandle AppleCryptoNative_MLKemGenerateKey(int parameterSet);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial SafeMLKemKeyHandle AppleCryptoNative_MLKemImportPrivateSeed(
            int parameterSet,
            UnsafeBufferPointer<byte> seed);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial SafeMLKemKeyHandle AppleCryptoNative_MLKemImportEncapsulationKey(
            int parameterSet,
            UnsafeBufferPointer<byte> encapsulationKey);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial int AppleCryptoNative_MLKemExportPrivateSeed(
            SafeMLKemKeyHandle key,
            UnsafeMutableBufferPointer<byte> seed);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial int AppleCryptoNative_MLKemExportEncapsulationKey(
            SafeMLKemKeyHandle key,
            UnsafeMutableBufferPointer<byte> encapsulationKey);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial int AppleCryptoNative_MLKemEncapsulate(
            SafeMLKemKeyHandle key,
            UnsafeMutableBufferPointer<byte> ciphertext,
            UnsafeMutableBufferPointer<byte> sharedSecret);

        [LibraryImport(Libraries.AppleCryptoNative)]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        private static partial int AppleCryptoNative_MLKemDecapsulate(
            SafeMLKemKeyHandle key,
            UnsafeBufferPointer<byte> ciphertext,
            UnsafeMutableBufferPointer<byte> sharedSecret);

        [LibraryImport(Libraries.AppleCryptoNative, EntryPoint = "AppleCryptoNative_MLKemFreeKey")]
        [UnmanagedCallConv(CallConvs = [ typeof(CallConvSwift) ])]
        internal static partial void MLKemFreeKey(IntPtr ptr);

        internal static SafeMLKemKeyHandle MLKemGenerateKey(int parameterSet)
        {
            Debug.Assert(parameterSet is 768 or 1024);
            SafeMLKemKeyHandle key = AppleCryptoNative_MLKemGenerateKey(parameterSet);

            if (key.IsInvalid)
            {
                key.Dispose();
                throw new CryptographicException();
            }

            return key;
        }

        internal static unsafe SafeMLKemKeyHandle MLKemImportPrivateSeed(int parameterSet, ReadOnlySpan<byte> source)
        {
            Debug.Assert(parameterSet is 768 or 1024);
            SafeMLKemKeyHandle key;

            fixed (byte* sourcePtr = source)
            {
                key = AppleCryptoNative_MLKemImportPrivateSeed(
                    parameterSet,
                    new UnsafeBufferPointer<byte>(sourcePtr, source.Length));
            }

            if (key.IsInvalid)
            {
                key.Dispose();
                throw new CryptographicException();
            }

            return key;
        }

        internal static unsafe SafeMLKemKeyHandle MLKemImportEncapsulationKey(int parameterSet, ReadOnlySpan<byte> source)
        {
            Debug.Assert(parameterSet is 768 or 1024);
            SafeMLKemKeyHandle key;

            fixed (byte* sourcePtr = source)
            {
                key = AppleCryptoNative_MLKemImportEncapsulationKey(
                    parameterSet,
                    new UnsafeBufferPointer<byte>(sourcePtr, source.Length));
            }

            if (key.IsInvalid)
            {
                key.Dispose();
                throw new CryptographicException();
            }

            return key;
        }

        internal static unsafe void MLKemExportPrivateSeed(SafeMLKemKeyHandle key, Span<byte> destination)
        {
            int written;

            fixed (byte* destinationPtr = destination)
            {
                written = AppleCryptoNative_MLKemExportPrivateSeed(
                    key,
                    new UnsafeMutableBufferPointer<byte>(destinationPtr, destination.Length));
            }

            if (written != destination.Length)
            {
                CryptographicOperations.ZeroMemory(destination);
                throw new CryptographicException();
            }
        }

        internal static unsafe void MLKemExportEncapsulationKey(SafeMLKemKeyHandle key, Span<byte> destination)
        {
            int written;

            fixed (byte* destinationPtr = destination)
            {
                written = AppleCryptoNative_MLKemExportEncapsulationKey(
                    key,
                    new UnsafeMutableBufferPointer<byte>(destinationPtr, destination.Length));
            }

            if (written != destination.Length)
            {
                throw new CryptographicException();
            }
        }

        internal static unsafe void MLKemEncapsulate(
            SafeMLKemKeyHandle key,
            Span<byte> ciphertext,
            Span<byte> sharedSecret)
        {
            int result;

            fixed (byte* ciphertextPtr = ciphertext)
            fixed (byte* sharedSecretPtr = sharedSecret)
            {
                result = AppleCryptoNative_MLKemEncapsulate(
                    key,
                    new UnsafeMutableBufferPointer<byte>(ciphertextPtr, ciphertext.Length),
                    new UnsafeMutableBufferPointer<byte>(sharedSecretPtr, sharedSecret.Length));
            }

            if (result != 1)
            {
                CryptographicOperations.ZeroMemory(sharedSecret);
                throw new CryptographicException();
            }
        }

        internal static unsafe void MLKemDecapsulate(
            SafeMLKemKeyHandle key,
            ReadOnlySpan<byte> ciphertext,
            Span<byte> sharedSecret)
        {
            int written;

            fixed (byte* ciphertextPtr = ciphertext)
            fixed (byte* sharedSecretPtr = sharedSecret)
            {
                written = AppleCryptoNative_MLKemDecapsulate(
                    key,
                    new UnsafeBufferPointer<byte>(ciphertextPtr, ciphertext.Length),
                    new UnsafeMutableBufferPointer<byte>(sharedSecretPtr, sharedSecret.Length));
            }

            if (written != sharedSecret.Length)
            {
                CryptographicOperations.ZeroMemory(sharedSecret);
                throw new CryptographicException();
            }
        }
    }
}

namespace System.Security.Cryptography.Apple
{
    internal sealed class SafeMLKemKeyHandle : SafeHandle
    {
        public SafeMLKemKeyHandle() : base(IntPtr.Zero, ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle()
        {
            Interop.AppleCrypto.MLKemFreeKey(handle);
            SetHandle(IntPtr.Zero);
            return true;
        }

        public override bool IsInvalid => handle == IntPtr.Zero;
    }
}
