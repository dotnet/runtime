// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Security.Cryptography.Apple;

namespace System.Security.Cryptography
{
    internal sealed partial class MLKemImplementation : MLKem
    {
        private readonly SafeMLKemKeyHandle _key;
        private readonly bool _hasPrivate;

        internal static new bool IsSupported =>
            OperatingSystem.IsMacOSVersionAtLeast(26) ||
            OperatingSystem.IsIOSVersionAtLeast(26) ||
            OperatingSystem.IsTvOSVersionAtLeast(26) ||
            OperatingSystem.IsMacCatalystVersionAtLeast(26);

        internal static bool ExpandedPrivateKeySupported => false;

        internal static bool IsAlgorithmSupported(MLKemAlgorithm algorithm)
        {
            return IsSupported && (algorithm == MLKemAlgorithm.MLKem768 || algorithm == MLKemAlgorithm.MLKem1024);
        }

        private MLKemImplementation(MLKemAlgorithm algorithm, SafeMLKemKeyHandle key, bool hasPrivate) : base(algorithm)
        {
            _key = key;
            _hasPrivate = hasPrivate;
        }

        internal static MLKemImplementation GenerateKeyImpl(MLKemAlgorithm algorithm)
        {
            int identifier = MapAlgorithmToIdentifier(algorithm);
            SafeMLKemKeyHandle key = Interop.AppleCrypto.MLKemGenerateKey(identifier);
            return new MLKemImplementation(algorithm, key, hasPrivate: true);
        }

        internal static MLKemImplementation ImportPrivateSeedImpl(MLKemAlgorithm algorithm, ReadOnlySpan<byte> source)
        {
            Debug.Assert(source.Length == algorithm.PrivateSeedSizeInBytes);
            int identifier = MapAlgorithmToIdentifier(algorithm);
            SafeMLKemKeyHandle key = Interop.AppleCrypto.MLKemImportPrivateSeed(identifier, source);
            return new MLKemImplementation(algorithm, key, hasPrivate: true);
        }

        internal static MLKemImplementation ImportDecapsulationKeyImpl(MLKemAlgorithm algorithm, ReadOnlySpan<byte> source)
        {
            // Reject unsupported algorithms first.
            _ = MapAlgorithmToIdentifier(algorithm);
            _ = source;

            // CryptoKit does not permit importing decapsulation keys, only private seeds.
            throw new CryptographicException(SR.Cryptography_KemDecapsulationKeyFormatNotSupported);
        }

        internal static MLKemImplementation ImportEncapsulationKeyImpl(MLKemAlgorithm algorithm, ReadOnlySpan<byte> source)
        {
            Debug.Assert(source.Length == algorithm.EncapsulationKeySizeInBytes);
            int identifier = MapAlgorithmToIdentifier(algorithm);
            SafeMLKemKeyHandle key = Interop.AppleCrypto.MLKemImportEncapsulationKey(identifier, source);
            return new MLKemImplementation(algorithm, key, hasPrivate: false);
        }

        protected override void DecapsulateCore(ReadOnlySpan<byte> ciphertext, Span<byte> sharedSecret)
        {
            Debug.Assert(ciphertext.Length == Algorithm.CiphertextSizeInBytes);
            Debug.Assert(sharedSecret.Length == Algorithm.SharedSecretSizeInBytes);
            ThrowIfNoDecapsulationKey(_hasPrivate);
            Interop.AppleCrypto.MLKemDecapsulate(_key, ciphertext, sharedSecret);
        }

        protected override void EncapsulateCore(Span<byte> ciphertext, Span<byte> sharedSecret)
        {
            Debug.Assert(ciphertext.Length == Algorithm.CiphertextSizeInBytes);
            Debug.Assert(sharedSecret.Length == Algorithm.SharedSecretSizeInBytes);
            Interop.AppleCrypto.MLKemEncapsulate(_key, ciphertext, sharedSecret);
        }

        protected override void ExportPrivateSeedCore(Span<byte> destination)
        {
            Debug.Assert(destination.Length == Algorithm.PrivateSeedSizeInBytes);
            ThrowIfNoSeed(_hasPrivate);
            Interop.AppleCrypto.MLKemExportPrivateSeed(_key, destination);
        }

        protected override void ExportDecapsulationKeyCore(Span<byte> destination)
        {
            // CryptoKit does not permit exporting decapsulation keys.
            throw new CryptographicException(SR.Cryptography_KemDecapsulationKeyFormatNotSupported);
        }

        protected override void ExportEncapsulationKeyCore(Span<byte> destination)
        {
            Debug.Assert(destination.Length == Algorithm.EncapsulationKeySizeInBytes);
            Interop.AppleCrypto.MLKemExportEncapsulationKey(_key, destination);
        }

        protected override bool TryExportPkcs8PrivateKeyCore(Span<byte> destination, out int bytesWritten)
        {
            return MLKemPkcs8.TryExportPkcs8PrivateKey(
                this,
                hasSeed: _hasPrivate,
                hasDecapsulationKey: false,
                destination,
                out bytesWritten);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _key.Dispose();
            }

            base.Dispose(disposing);
        }

        private static int MapAlgorithmToIdentifier(MLKemAlgorithm algorithm)
        {
            if (algorithm == MLKemAlgorithm.MLKem768)
            {
                return 768;
            }

            if (algorithm == MLKemAlgorithm.MLKem1024)
            {
                return 1024;
            }

            throw new CryptographicException(SR.Format(SR.Cryptography_AlgorithmNotSupported, algorithm.Name));
        }
    }
}
