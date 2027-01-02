// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;

namespace System.Security.Cryptography.Tests
{
    [ConditionalClass(typeof(MLKem), nameof(MLKem.IsSupported))]
    public class MLKemImplementationTests : MLKemBaseTests
    {
        public override MLKem GenerateKey(MLKemAlgorithm algorithm)
        {
            return MLKem.GenerateKey(algorithm);
        }

        public override MLKem ImportPrivateSeed(MLKemAlgorithm algorithm, ReadOnlySpan<byte> seed)
        {
            return MLKem.ImportPrivateSeed(algorithm, seed);
        }

        public override MLKem ImportDecapsulationKey(MLKemAlgorithm algorithm, ReadOnlySpan<byte> source)
        {
            return MLKem.ImportDecapsulationKey(algorithm, source);
        }

        public override MLKem ImportEncapsulationKey(MLKemAlgorithm algorithm, ReadOnlySpan<byte> source)
        {
            return MLKem.ImportEncapsulationKey(algorithm, source);
        }
    }

    public static class MLKemImplementationSupportedTests
    {
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsApplePlatform26OrLater))]
        public static void MLKem512_UnsupportedAlgorithm_Apple()
        {
            MLKemAlgorithm algorithm = MLKemAlgorithm.MLKem512;
            AssertUnsupportedAlgorithm(() => MLKem.GenerateKey(algorithm));
            AssertUnsupportedAlgorithm(() => MLKem.ImportPrivateSeed(algorithm, MLKemTestData.MLKem512PrivateSeed));
            AssertUnsupportedAlgorithm(() => MLKem.ImportEncapsulationKey(algorithm, MLKemTestData.MLKem512EncapsulationKey));
            AssertUnsupportedAlgorithm(() => MLKem.ImportDecapsulationKey(algorithm, MLKemTestData.MLKem512DecapsulationKey));
            AssertUnsupportedAlgorithm(() => MLKem.ImportSubjectPublicKeyInfo(MLKemTestData.IetfMlKem512Spki));
            AssertUnsupportedAlgorithm(() => MLKem.ImportPkcs8PrivateKey(MLKemTestData.IetfMlKem512PrivateKeySeed));

            static void AssertUnsupportedAlgorithm(Func<MLKem> operation)
            {
                CryptographicException exception = Assert.Throws<CryptographicException>(operation);
                Assert.Contains(MLKemAlgorithm.MLKem512.Name, exception.Message, StringComparison.Ordinal);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsApplePlatform26OrLater))]
        public static void DecapsulationKey_UnsupportedFormat_Apple()
        {
            MLKemAlgorithm algorithm = MLKemAlgorithm.MLKem768;

            CryptographicException importException = Assert.Throws<CryptographicException>(() =>
                MLKem.ImportDecapsulationKey(algorithm, MLKemTestData.MLKem768DecapsulationKey));

            CryptographicException pkcs8Exception = Assert.Throws<CryptographicException>(() =>
                MLKem.ImportPkcs8PrivateKey(MLKemTestData.IetfMlKem768PrivateKeyExpandedKey));

            Assert.Equal(importException.Message, pkcs8Exception.Message);

            CryptographicException encryptedPemException = Assert.Throws<CryptographicException>(() =>
                MLKem.ImportFromEncryptedPem(
                    MLKemTestData.IetfMlKem768EncryptedPrivateKeyExpandedKeyPem,
                    MLKemTestData.EncryptedPrivateKeyPassword));
            Assert.Equal(importException.Message, encryptedPemException.Message);

            using (MLKem key = MLKem.ImportPrivateSeed(algorithm, MLKemTestData.MLKem768PrivateSeed))
            {
                CryptographicException exportException = Assert.Throws<CryptographicException>(() =>
                    key.ExportDecapsulationKey());
                CryptographicException spanException = Assert.Throws<CryptographicException>(() =>
                    key.ExportDecapsulationKey(new byte[algorithm.DecapsulationKeySizeInBytes]));
                Assert.Equal(importException.Message, exportException.Message);
                Assert.Equal(importException.Message, spanException.Message);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void IsSupported_InitializesCrypto()
        {
            if (!MLKem.IsSupported)
            {
                throw new SkipTestException("Algorithm is not supported on current platform.");
            }

            // This ensures that ML-KEM is the first cryptographic algorithm touched in the process, which kicks off
            // the initialization of the crypto layer on some platforms. Running in a remote executor ensures no other
            // test has pre-initialized anything.
            RemoteExecutor.Invoke(static () =>
            {
                return MLKem.IsSupported ? RemoteExecutor.SuccessExitCode : 0;
            }).Dispose();
        }

        [Fact]
        public static void IsSupported_AgreesWithPlatform()
        {
            if (PlatformDetection.IsSymCryptOpenSsl && !PlatformDetection.IsAzureLinux4OrHigher)
            {
                // Azure Linux backported ML-KEM SymCrypt-OpenSSL in 1.10 so either true or false is acceptable
                // currently. Azure Linux 4 and later have OpenSSL 3.5, so that should always be true and fall in to the
                // IsOpenSsl3_5 check.
                return;
            }

            Assert.Equal(
                PlatformDetection.IsOpenSsl3_5 || PlatformDetection.IsWindows10Version26100OrGreater || PlatformDetection.IsApplePlatform26OrLater,
                MLKem.IsSupported);
        }
    }
}
