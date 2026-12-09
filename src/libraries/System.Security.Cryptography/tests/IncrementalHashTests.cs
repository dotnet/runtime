// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using Test.Cryptography;
using Xunit;

namespace System.Security.Cryptography.Tests
{
    public class IncrementalHashTests
    {
        // Some arbitrarily chosen OID segments
        private static readonly byte[] s_hmacKey = { 2, 5, 29, 54, 1, 2, 84, 113, 54, 91, 1, 1, 2, 5, 29, 10, };
        private static readonly byte[] s_inputBytes = ByteUtils.RepeatByte(0xA5, 512);

        public static IEnumerable<object[]> GetHashAlgorithms()
        {
            if (PlatformDetection.IsNotBrowser)
            {
                // MD5 is not supported on Browser
                yield return new object[] { MD5.Create(), HashAlgorithmName.MD5 };
            }

            yield return new object[] { SHA1.Create(), HashAlgorithmName.SHA1 };
            yield return new object[] { SHA256.Create(), HashAlgorithmName.SHA256 };
            yield return new object[] { SHA384.Create(), HashAlgorithmName.SHA384 };
            yield return new object[] { SHA512.Create(), HashAlgorithmName.SHA512 };

            if (PlatformDetection.SupportsSha3)
            {
                yield return new object[] { SHA3_256.Create(), HashAlgorithmName.SHA3_256 };
                yield return new object[] { SHA3_384.Create(), HashAlgorithmName.SHA3_384 };
                yield return new object[] { SHA3_512.Create(), HashAlgorithmName.SHA3_512 };
            }
        }

        public static IEnumerable<object[]> GetHMACs()
        {
            if (!PlatformDetection.IsBrowser)
            {
                yield return new object[] { new HMACMD5(), HashAlgorithmName.MD5 };
            }

            yield return new object[] { new HMACSHA1(), HashAlgorithmName.SHA1 };
            yield return new object[] { new HMACSHA256(), HashAlgorithmName.SHA256 };
            yield return new object[] { new HMACSHA384(), HashAlgorithmName.SHA384 };
            yield return new object[] { new HMACSHA512(), HashAlgorithmName.SHA512 };

            if (PlatformDetection.SupportsSha3)
            {
                yield return new object[] { new HMACSHA3_256(), HashAlgorithmName.SHA3_256 };
                yield return new object[] { new HMACSHA3_384(), HashAlgorithmName.SHA3_384 };
                yield return new object[] { new HMACSHA3_512(), HashAlgorithmName.SHA3_512 };
            }
        }

        [Fact]
        public static void InvalidArguments_Throw()
        {
            AssertExtensions.Throws<ArgumentNullException>("hashAlgorithm", () => IncrementalHash.CreateHash(new HashAlgorithmName(null)));
            AssertExtensions.Throws<ArgumentException>("hashAlgorithm", () => IncrementalHash.CreateHash(new HashAlgorithmName("")));

            if (PlatformDetection.IsNotBrowser)
            {
                // HMAC is not supported on Browser
                AssertExtensions.Throws<ArgumentNullException>("hashAlgorithm", () => IncrementalHash.CreateHMAC(new HashAlgorithmName(null), new byte[1]));
                AssertExtensions.Throws<ArgumentException>("hashAlgorithm", () => IncrementalHash.CreateHMAC(new HashAlgorithmName(""), new byte[1]));

                AssertExtensions.Throws<ArgumentNullException>("key", () => IncrementalHash.CreateHMAC(HashAlgorithmName.SHA512, null));
            }

            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
            {
                AssertExtensions.Throws<ArgumentNullException>("data", () => incrementalHash.AppendData(null));
                AssertExtensions.Throws<ArgumentNullException>("data", () => incrementalHash.AppendData(null, 0, 0));

                AssertExtensions.Throws<ArgumentOutOfRangeException>("offset", () => incrementalHash.AppendData(new byte[1], -1, 1));

                AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => incrementalHash.AppendData(new byte[1], 0, -1));
                AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => incrementalHash.AppendData(new byte[1], 0, 2));

                Assert.Throws<ArgumentException>(() => incrementalHash.AppendData(new byte[2], 1, 2));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyIncrementalHash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                Assert.Equal(hashAlgorithm, incrementalHash.AlgorithmName);
                VerifyIncrementalResult(referenceAlgorithm, incrementalHash);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyIncrementalHMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;

                VerifyIncrementalResult(referenceAlgorithm, incrementalHash);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyIncrementalHMAC_SpanKey(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, new ReadOnlySpan<byte>(s_hmacKey)))
            {
                referenceAlgorithm.Key = s_hmacKey;

                VerifyIncrementalResult(referenceAlgorithm, incrementalHash);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        [SkipOnPlatform(TestPlatforms.Android, "Android doesn't support cloning the current state for HMAC, so it doesn't support Clone.")]
        public static void Verify_Clone_HMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithmName)
        {
            referenceAlgorithm.Key = s_hmacKey;
            VerifyCloneResult(referenceAlgorithm, () => IncrementalHash.CreateHMAC(hashAlgorithmName, s_hmacKey));
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void Verify_Clone_Hash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithmName)
        {
            VerifyCloneResult(referenceAlgorithm, () => IncrementalHash.CreateHash(hashAlgorithmName));
        }

        private static void VerifyCloneResult(HashAlgorithm reference, Func<IncrementalHash> originalFactory)
        {
            IncrementalHash original = originalFactory();
            IncrementalHash clone = original.Clone();
            byte[] originalHash;
            byte[] cloneHash;
            byte[] referenceHash;

            // Simple case for starting from nothing, appending to same, should get the same.
            original.AppendData("potato"u8);
            clone.AppendData("potato"u8);
            originalHash = original.GetHashAndReset();
            cloneHash = clone.GetHashAndReset();
            Assert.Equal(originalHash, cloneHash);
            clone.Dispose();

            // Clone with something appended to the original.
            original.AppendData("tomato"u8);
            clone = original.Clone();
            originalHash = original.GetHashAndReset();
            cloneHash = clone.GetHashAndReset();
            Assert.Equal(originalHash, cloneHash);
            clone.Dispose();

            // Clone with something appended to the original and same appended after the clone.
            original.AppendData("tomato"u8);
            clone = original.Clone();
            original.AppendData("carrot"u8);
            clone.AppendData("carrot"u8);
            originalHash = original.GetHashAndReset();
            cloneHash = clone.GetHashAndReset();
            Assert.Equal(originalHash, cloneHash);
            clone.Dispose();

            // Clone with something appended to the original and different appended after the clone.
            original.AppendData("tomato"u8);
            clone = original.Clone();
            original.AppendData("carrot"u8);
            clone.AppendData("banana"u8);
            originalHash = original.GetHashAndReset();
            cloneHash = clone.GetHashAndReset();
            Assert.NotEqual(originalHash, cloneHash);
            clone.Dispose();

            // Independent life, clone disposed.
            clone = original.Clone();
            clone.Dispose();
            original.AppendData("orange"u8);
            referenceHash = reference.ComputeHash("orange"u8.ToArray());
            originalHash = original.GetHashAndReset();
            Assert.Equal(referenceHash, originalHash);

            // Independent life, original disposed.
            clone = original.Clone();
            original.Dispose();
            clone.AppendData("orange"u8);
            referenceHash = reference.ComputeHash("orange"u8.ToArray());
            cloneHash = clone.GetHashAndReset();
            Assert.Equal(referenceHash, cloneHash);
        }

        private static void VerifyIncrementalResult(HashAlgorithm referenceAlgorithm, IncrementalHash incrementalHash)
        {
            byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
            const int StepA = 13;
            const int StepB = 7;

            int position = 0;

            while (position < s_inputBytes.Length - StepA)
            {
                incrementalHash.AppendData(s_inputBytes, position, StepA);
                position += StepA;
            }

            incrementalHash.AppendData(s_inputBytes, position, s_inputBytes.Length - position);

            byte[] incrementalA = incrementalHash.GetHashAndReset();
            Assert.Equal(referenceHash, incrementalA);

            // Now try again, verifying both immune to step size behaviors, and that GetHashAndReset resets.
            position = 0;

            while (position < s_inputBytes.Length - StepB)
            {
                incrementalHash.AppendData(s_inputBytes, position, StepB);
                position += StepB;
            }

            incrementalHash.AppendData(s_inputBytes, position, s_inputBytes.Length - position);

            byte[] incrementalB = incrementalHash.GetHashAndReset();
            Assert.Equal(referenceHash, incrementalB);
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyEmptyHash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                for (int i = 0; i < 10; i++)
                {
                    incrementalHash.AppendData(Array.Empty<byte>());
                }

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = incrementalHash.GetHashAndReset();

                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyEmptyHMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;

                for (int i = 0; i < 10; i++)
                {
                    incrementalHash.AppendData(Array.Empty<byte>());
                }

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = incrementalHash.GetHashAndReset();

                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyTrivialHash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = incrementalHash.GetHashAndReset();

                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyTrivialHMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = incrementalHash.GetHashAndReset();

                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Fact]
        public static void AppendDataAfterHashClose()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] firstHash = hash.GetHashAndReset();

                hash.AppendData(Array.Empty<byte>());
                byte[] secondHash = hash.GetHashAndReset();

                Assert.Equal(firstHash, secondHash);
            }
        }

        [Fact]
        public static void AppendDataAfterHMACClose()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, s_hmacKey))
            {
                byte[] firstHash = hash.GetHashAndReset();

                hash.AppendData(Array.Empty<byte>());
                byte[] secondHash = hash.GetHashAndReset();

                Assert.Equal(firstHash, secondHash);
            }
        }

        [Fact]
        public static void GetHashTwice()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] firstHash = hash.GetHashAndReset();
                byte[] secondHash = hash.GetHashAndReset();

                Assert.Equal(firstHash, secondHash);
            }
        }

        [Fact]
        public static void GetHMACTwice()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, s_hmacKey))
            {
                byte[] firstHash = hash.GetHashAndReset();
                byte[] secondHash = hash.GetHashAndReset();

                Assert.Equal(firstHash, secondHash);
            }
        }

        [Fact]
        public static void ModifyAfterHashDispose()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                hash.Dispose();
                Assert.Throws<ObjectDisposedException>(() => hash.AppendData(Array.Empty<byte>()));
                Assert.Throws<ObjectDisposedException>(() => hash.GetHashAndReset());
            }
        }

        [Fact]
        public static void ModifyAfterHMACDispose()
        {
            using (IncrementalHash hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, s_hmacKey))
            {
                hash.Dispose();
                Assert.Throws<ObjectDisposedException>(() => hash.AppendData(Array.Empty<byte>()));
                Assert.Throws<ObjectDisposedException>(() => hash.GetHashAndReset());
            }
        }

        [Fact]
        public static void UnknownDigestAlgorithm()
        {
            Assert.ThrowsAny<CryptographicException>(
                () => IncrementalHash.CreateHash(new HashAlgorithmName("SHA0")));
        }

        [Fact]
        public static void UnknownHmacAlgorithm()
        {
            Assert.ThrowsAny<CryptographicException>(
                () => IncrementalHash.CreateHMAC(new HashAlgorithmName("SHA0"), Array.Empty<byte>()));
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Linux)]
        [InlineData("SHAKE128")]
        [InlineData("SHAKE256")]
        public static void CreateHash_RejectsShakeAsUnknownAlgorithm(string algorithmName)
        {
            CryptographicException exception = Assert.Throws<CryptographicException>(
                () => IncrementalHash.CreateHash(new HashAlgorithmName(algorithmName)));

            Assert.Contains(algorithmName, exception.Message);
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Linux)]
        [InlineData("SHAKE128")]
        [InlineData("SHAKE256")]
        public static void CreateHMAC_RejectsShakeAsUnknownAlgorithm(string algorithmName)
        {
            CryptographicException exception = Assert.Throws<CryptographicException>(
                () => IncrementalHash.CreateHMAC(new HashAlgorithmName(algorithmName), Array.Empty<byte>()));

            Assert.Contains(algorithmName, exception.Message);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.DoesNotSupportSha3))]
        [InlineData("SHA3-256")]
        [InlineData("SHA3-384")]
        [InlineData("SHA3-512")]
        public static void UnsupportedAlgorithms(string algorithmName)
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
                IncrementalHash.CreateHMAC(new HashAlgorithmName(algorithmName), ReadOnlySpan<byte>.Empty));

            Assert.Throws<PlatformNotSupportedException>(() =>
                IncrementalHash.CreateHMAC(new HashAlgorithmName(algorithmName), Array.Empty<byte>()));

            Assert.Throws<PlatformNotSupportedException>(() =>
                IncrementalHash.CreateHash(new HashAlgorithmName(algorithmName)));
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyIncrementalHash_Span(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                VerifyIncrementalResult_Span(referenceAlgorithm, incrementalHash);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyIncrementalHMAC_Span(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;
                VerifyIncrementalResult_Span(referenceAlgorithm, incrementalHash);
            }
        }

        private static void VerifyIncrementalResult_Span(HashAlgorithm referenceAlgorithm, IncrementalHash incrementalHash)
        {
            int referenceHashLength;
            byte[] referenceHash = new byte[1];
            while (!referenceAlgorithm.TryComputeHash(s_inputBytes, referenceHash, out referenceHashLength))
            {
                referenceHash = new byte[referenceHash.Length * 2];
            }

            const int StepA = 13;
            const int StepB = 7;
            int position = 0;

            while (position < s_inputBytes.Length - StepA)
            {
                incrementalHash.AppendData(new ReadOnlySpan<byte>(s_inputBytes, position, StepA));
                position += StepA;
            }

            incrementalHash.AppendData(new ReadOnlySpan<byte>(s_inputBytes, position, s_inputBytes.Length - position));

            byte[] incrementalA = new byte[referenceHashLength];
            int bytesWritten;
            Assert.True(incrementalHash.TryGetHashAndReset(incrementalA, out bytesWritten));
            Assert.Equal(referenceHashLength, bytesWritten);
            Assert.Equal<byte>(new Span<byte>(referenceHash, 0, referenceHashLength).ToArray(), new Span<byte>(incrementalA).Slice(0, bytesWritten).ToArray());

            // Now try again, verifying both immune to step size behaviors, and that GetHashAndReset resets.
            position = 0;

            while (position < s_inputBytes.Length - StepB)
            {
                incrementalHash.AppendData(new ReadOnlySpan<byte>(s_inputBytes, position, StepB));
                position += StepB;
            }

            incrementalHash.AppendData(new ReadOnlySpan<byte>(s_inputBytes, position, s_inputBytes.Length - position));

            byte[] incrementalB = new byte[referenceHashLength];
            Assert.True(incrementalHash.TryGetHashAndReset(incrementalB, out bytesWritten));
            Assert.Equal(referenceHashLength, bytesWritten);
            Assert.Equal<byte>(new Span<byte>(referenceHash, 0, referenceHashLength).ToArray(), incrementalB);
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyEmptyHash_Span(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                for (int i = 0; i < 10; i++)
                {
                    incrementalHash.AppendData(ReadOnlySpan<byte>.Empty);
                }

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = new byte[referenceHash.Length];
                Assert.True(incrementalHash.TryGetHashAndReset(incrementalResult, out int bytesWritten));
                Assert.Equal(referenceHash.Length, bytesWritten);
                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyEmptyHMAC_Span(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;

                for (int i = 0; i < 10; i++)
                {
                    incrementalHash.AppendData(ReadOnlySpan<byte>.Empty);
                }

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = new byte[referenceHash.Length];
                Assert.True(incrementalHash.TryGetHashAndReset(incrementalResult, out int bytesWritten));
                Assert.Equal(referenceHash.Length, bytesWritten);
                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotAndroid))]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyEmptyHMACKey_Cloned(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, Array.Empty<byte>()))
            using (IncrementalHash cloned = incrementalHash.Clone())
            {
                referenceAlgorithm.Key = Array.Empty<byte>();
                cloned.AppendData([1, 2, 3]);
                byte[] referenceHash = referenceAlgorithm.ComputeHash([1, 2, 3]);
                byte[] clonedResult = new byte[referenceHash.Length];
                Assert.True(cloned.TryGetHashAndReset(clonedResult, out int bytesWritten));
                Assert.Equal(referenceHash.Length, bytesWritten);
                Assert.Equal(referenceHash, clonedResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyTrivialHash_Span(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm))
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = new byte[referenceHash.Length];
                Assert.True(incrementalHash.TryGetHashAndReset(incrementalResult, out int bytesWritten));
                Assert.Equal(referenceHash.Length, bytesWritten);
                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyTrivialHMAC_Span(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;

                byte[] referenceHash = referenceAlgorithm.ComputeHash(Array.Empty<byte>());
                byte[] incrementalResult = new byte[referenceHash.Length];
                Assert.True(incrementalHash.TryGetHashAndReset(incrementalResult, out int bytesWritten));
                Assert.Equal(referenceHash.Length, bytesWritten);
                Assert.Equal(referenceHash, incrementalResult);
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void Dispose_HashAlgorithm_ThrowsException(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();
            IncrementalHash incrementalHash = IncrementalHash.CreateHash(hashAlgorithm);
            incrementalHash.Dispose();

            byte[] tmpDest = new byte[1];
            byte[] hash = new byte[incrementalHash.HashLengthInBytes];

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(tmpDest, 0, 0));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(new ReadOnlySpan<byte>(tmpDest)));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetHashAndReset());
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetHashAndReset(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.TryGetHashAndReset(tmpDest, out int _));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetCurrentHash());
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetCurrentHash(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.TryGetCurrentHash(tmpDest, out int _));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.Clone());

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyHashAndReset(hash));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyHashAndReset(new ReadOnlySpan<byte>(hash)));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyCurrentHash(hash));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyCurrentHash(new ReadOnlySpan<byte>(hash)));
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void Dispose_HMAC_ThrowsException(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();
            var incrementalHash = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey);
            incrementalHash.Dispose();

            byte[] tmpDest = new byte[1];
            byte[] hash = new byte[incrementalHash.HashLengthInBytes];

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(tmpDest, 0, 0));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.AppendData(new ReadOnlySpan<byte>(tmpDest)));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetHashAndReset());
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetHashAndReset(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.TryGetHashAndReset(tmpDest, out int _));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetCurrentHash());
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.GetCurrentHash(tmpDest));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.TryGetCurrentHash(tmpDest, out int _));

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.Clone());

            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyHashAndReset(hash));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyHashAndReset(new ReadOnlySpan<byte>(hash)));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyCurrentHash(hash));
            Assert.Throws<ObjectDisposedException>(() => incrementalHash.VerifyCurrentHash(new ReadOnlySpan<byte>(hash)));
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyGetCurrentHash_Digest(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();

            using (IncrementalHash single = IncrementalHash.CreateHash(hashAlgorithm))
            using (IncrementalHash accumulated = IncrementalHash.CreateHash(hashAlgorithm))
            {
                VerifyGetCurrentHash(single, accumulated);
            }
        }

        [Theory]
        [SkipOnPlatform(TestPlatforms.Android, "Android doesn't support cloning the current state for HMAC, so it doesn't support GetCurrentHash.")]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyGetCurrentHash_HMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();

            using (IncrementalHash single = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (IncrementalHash accumulated = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                VerifyGetCurrentHash(single, accumulated);
            }
        }

        [Theory]
        [SkipOnPlatform(TestPlatforms.Android, "Android doesn't support cloning the current state for HMAC, so it doesn't support GetCurrentHash.")]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyBounds_GetCurrentHash_HMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] comparison = referenceAlgorithm.ComputeHash(Array.Empty<byte>());

                VerifyBounds(
                    comparison,
                    incremental,
                    inc => inc.GetCurrentHash(),
                    (inc, dest) => inc.GetCurrentHash(dest),
                    (IncrementalHash inc, Span<byte> dest, out int bytesWritten) =>
                        inc.TryGetCurrentHash(dest, out bytesWritten));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyBounds_GetHashAndReset_HMAC(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] comparison = referenceAlgorithm.ComputeHash(Array.Empty<byte>());

                VerifyBounds(
                    comparison,
                    incremental,
                    inc => inc.GetHashAndReset(),
                    (inc, dest) => inc.GetHashAndReset(dest),
                    (IncrementalHash inc, Span<byte> dest, out int bytesWritten) =>
                        inc.TryGetHashAndReset(dest, out bytesWritten));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyBounds_GetCurrentHash_Hash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            {
                byte[] comparison = referenceAlgorithm.ComputeHash(Array.Empty<byte>());

                VerifyBounds(
                    comparison,
                    incremental,
                    inc => inc.GetCurrentHash(),
                    (inc, dest) => inc.GetCurrentHash(dest),
                    (IncrementalHash inc, Span<byte> dest, out int bytesWritten) =>
                        inc.TryGetCurrentHash(dest, out bytesWritten));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyBounds_GetHashAndReset_Hash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (referenceAlgorithm)
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            {
                byte[] comparison = referenceAlgorithm.ComputeHash(Array.Empty<byte>());

                VerifyBounds(
                    comparison,
                    incremental,
                    inc => inc.GetHashAndReset(),
                    (inc, dest) => inc.GetHashAndReset(dest),
                    (IncrementalHash inc, Span<byte> dest, out int bytesWritten) =>
                        inc.TryGetHashAndReset(dest, out bytesWritten));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyHashAndReset_ArgValidation_Hash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();
            using IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm);
            byte[] tooShort = new byte[incremental.HashLengthInBytes - 1];
            byte[] tooLong = new byte[incremental.HashLengthInBytes + 1];
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(tooShort));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(tooLong));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(tooShort)));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(tooLong)));

            Assert.Throws<ArgumentNullException>("hash", () => incremental.VerifyHashAndReset((byte[])null));
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyCurrentHash_ArgValidation_Hash(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            referenceAlgorithm.Dispose();
            using IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm);
            byte[] tooShort = new byte[incremental.HashLengthInBytes - 1];
            byte[] tooLong = new byte[incremental.HashLengthInBytes + 1];
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyCurrentHash(tooShort));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyCurrentHash(tooLong));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(tooShort)));
            Assert.Throws<ArgumentException>("hash", () => incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(tooLong)));

            Assert.Throws<ArgumentNullException>("hash", () => incremental.VerifyCurrentHash((byte[])null));
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyCurrentHash_Hash_Verifies(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            using (referenceAlgorithm)
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                incremental.AppendData(s_inputBytes);

                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(referenceHash));
                // Verifies previous did not reset the state.
                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(referenceHash));

                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
                // Verifies previous did not reset the state.
                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        [SkipOnPlatform(TestPlatforms.Android, "Android doesn't support cloning the current state for HMAC, so it doesn't support GetCurrentHash.")]
        public static void VerifyCurrentHash_HMAC_Verifies(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (referenceAlgorithm)
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                incremental.AppendData(s_inputBytes);

                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(referenceHash));
                // Verifies previous did not reset the state.
                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(referenceHash));

                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
                // Verifies previous did not reset the state.
                AssertExtensions.TrueExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyHashAndReset_Hash_Verifies(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            using (referenceAlgorithm)
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);

                incremental.AppendData(s_inputBytes);
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes); // Verifies previous call reset hash.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));

                incremental.AppendData(s_inputBytes); // Verifies previous call reset hash.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyHashAndReset_HMAC_Verifies(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (referenceAlgorithm)
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);

                incremental.AppendData(s_inputBytes);
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes); // Verifies previous call reset hash.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));

                incremental.AppendData(s_inputBytes); // Verifies previous call reset hash.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyCurrentHash_Hash_DoesNotVerify(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            using (referenceAlgorithm)
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                FlipRandomBit(referenceHash);

                incremental.AppendData(s_inputBytes);

                AssertExtensions.FalseExpression(incremental.VerifyCurrentHash(referenceHash));
                AssertExtensions.FalseExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        [SkipOnPlatform(TestPlatforms.Android, "Android doesn't support cloning the current state for HMAC, so it doesn't support GetCurrentHash.")]
        public static void VerifyCurrentHash_HMAC_DoesNotVerify(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (referenceAlgorithm)
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                FlipRandomBit(referenceHash);

                incremental.AppendData(s_inputBytes);

                AssertExtensions.FalseExpression(incremental.VerifyCurrentHash(referenceHash));
                AssertExtensions.FalseExpression(incremental.VerifyCurrentHash(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyHashAndReset_Hash_DoesNotVerify(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            using (referenceAlgorithm)
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                FlipRandomBit(referenceHash);

                incremental.AppendData(s_inputBytes);
                AssertExtensions.FalseExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                AssertExtensions.FalseExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHashAlgorithms))]
        public static void VerifyHashAndReset_Hash_InvalidSizeDoesNotReset(HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHash(hashAlgorithm))
            using (referenceAlgorithm)
            {
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);

                incremental.AppendData(s_inputBytes);
                Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(Array.Empty<byte>()));

                // Verify previous throw should not have reset, so appended bytes should still verify.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(ReadOnlySpan<byte>.Empty));

                // Verify previous throw should not have reset, so appended bytes should still verify.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyHashAndReset_HMAC_DoesNotVerify(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (referenceAlgorithm)
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);
                FlipRandomBit(referenceHash);

                incremental.AppendData(s_inputBytes);
                AssertExtensions.FalseExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                AssertExtensions.FalseExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [Theory]
        [MemberData(nameof(GetHMACs))]
        public static void VerifyHashAndReset_HMAC_InvalidSizeDoesNotReset(HMAC referenceAlgorithm, HashAlgorithmName hashAlgorithm)
        {
            using (IncrementalHash incremental = IncrementalHash.CreateHMAC(hashAlgorithm, s_hmacKey))
            using (referenceAlgorithm)
            {
                referenceAlgorithm.Key = s_hmacKey;
                byte[] referenceHash = referenceAlgorithm.ComputeHash(s_inputBytes);

                incremental.AppendData(s_inputBytes);
                Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(Array.Empty<byte>()));

                // Verify previous throw should not have reset, so appended bytes should still verify.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(referenceHash));

                incremental.AppendData(s_inputBytes);
                Assert.Throws<ArgumentException>("hash", () => incremental.VerifyHashAndReset(ReadOnlySpan<byte>.Empty));

                // Verify previous throw should not have reset, so appended bytes should still verify.
                AssertExtensions.TrueExpression(incremental.VerifyHashAndReset(new ReadOnlySpan<byte>(referenceHash)));
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void Hash_GetHashAndReset_ConcurrentUseDoesNotCrashProcess()
        {
            static void ThreadWork(object obj)
            {
                try
                {
                    IncrementalHash hash = (IncrementalHash)obj;

                    for (int i = 0; i < 10_000; i++)
                    {
                        hash.AppendData("potatos and carrots make for a fine stew."u8);
                        hash.GetHashAndReset();
                    }
                }
                catch
                {
                    // Ignore all managed exceptions. IncrementalHash is not thread safe, but we don't want process
                    // crashes.
                }
            }

            RemoteExecutor.Invoke(static () =>
            {
                foreach(object[] items in GetHashAlgorithms())
                {
                    if (items is [HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm])
                    {
                        referenceAlgorithm.Dispose();

                        using (IncrementalHash hash = IncrementalHash.CreateHash(hashAlgorithm))
                        {
                            Thread thread1 = new(ThreadWork);
                            Thread thread2 = new(ThreadWork);
                            thread1.Start(hash);
                            thread2.Start(hash);
                            thread1.Join();
                            thread2.Join();
                        }
                    }
                    else
                    {
                        Assert.Fail("Test is not set up correctly.");
                    }
                }

                return RemoteExecutor.SuccessExitCode;
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void HMAC_GetHashAndReset_ConcurrentUseDoesNotCrashProcess()
        {
            static void ThreadWork(object obj)
            {
                try
                {
                    IncrementalHash hash = (IncrementalHash)obj;

                    for (int i = 0; i < 10_000; i++)
                    {
                        hash.AppendData("potatos and carrots make for a fine stew."u8);
                        hash.GetHashAndReset();
                    }
                }
                catch
                {
                    // Ignore all managed exceptions. IncrementalHash is not thread safe, but we don't want process
                    // crashes.
                }
            }

            RemoteExecutor.Invoke(static () =>
            {
                foreach(object[] items in GetHMACs())
                {
                    if (items is [HashAlgorithm referenceAlgorithm, HashAlgorithmName hashAlgorithm])
                    {
                        referenceAlgorithm.Dispose();

                        using (IncrementalHash hash = IncrementalHash.CreateHMAC(hashAlgorithm, [1, 2, 3, 4]))
                        {
                            Thread thread1 = new(ThreadWork);
                            Thread thread2 = new(ThreadWork);
                            thread1.Start(hash);
                            thread2.Start(hash);
                            thread1.Join();
                            thread2.Join();
                        }
                    }
                    else
                    {
                        Assert.Fail("Test is not set up correctly.");
                    }
                }

                return RemoteExecutor.SuccessExitCode;
            }).Dispose();
        }

        private static void VerifyGetCurrentHash(IncrementalHash single, IncrementalHash accumulated)
        {
            Span<byte> buf = stackalloc byte[2048];
            Span<byte> fullDigest = stackalloc byte[512 / 8];
            Span<byte> curDigest = stackalloc byte[fullDigest.Length];
            SequenceFill(buf);

            int count = 0;
            const int Step = 13;
            int writtenA;
            int writtenB;

            while (count + Step < buf.Length)
            {
                // Accumulate only the current slice
                accumulated.AppendData(buf.Slice(count, Step));

                // The comparison needs the whole thing, since we're
                // comparing GetHashAndReset vs GetCurrentHash.
                count += Step;
                single.AppendData(buf.Slice(0, count));

                writtenA = single.GetHashAndReset(fullDigest);
                writtenB = accumulated.GetCurrentHash(curDigest);

                Assert.Equal(
                    fullDigest.Slice(0, writtenA).ByteArrayToHex(),
                    curDigest.Slice(0, writtenB).ByteArrayToHex());
            }

            accumulated.AppendData(buf.Slice(count));
            single.AppendData(buf);

            writtenA = single.GetHashAndReset(fullDigest);

            // Drain/reset accumulated with this last call
            writtenB = accumulated.GetHashAndReset(curDigest);

            Assert.Equal(
                fullDigest.Slice(0, writtenA).ByteArrayToHex(),
                curDigest.Slice(0, writtenB).ByteArrayToHex());
        }

        private delegate int SpanWriter(
            IncrementalHash incremental,
            Span<byte> destination);

        private delegate bool TrySpanWriter(
            IncrementalHash incremental,
            Span<byte> destination,
            out int bytesWritten);

        private static void VerifyBounds(
            byte[] comparison,
            IncrementalHash incremental,
            Func<IncrementalHash, byte[]> oneShot,
            SpanWriter spanWriter,
            TrySpanWriter trySpanWriter)
        {
            string comparisonHex = comparison.ByteArrayToHex();
            Span<byte> dest = stackalloc byte[512 / 8 + 1];

            // Empty
            Assert.False(trySpanWriter(incremental, Span<byte>.Empty, out int written));
            Assert.Equal(0, written);

            AssertExtensions.Throws<ArgumentException>(
                "destination",
                () => spanWriter(incremental, Array.Empty<byte>()));

            // HashLengthInBytes - 1
            Assert.False(
                trySpanWriter(incremental, comparison.AsSpan(0, comparison.Length - 1), out written));
            Assert.Equal(0, written);

            AssertExtensions.Throws<ArgumentException>(
                "destination",
                () => spanWriter(incremental, comparison.AsSpan(0, comparison.Length - 1)));

            // Ensure comparison wasn't overwritten
            Assert.Equal(comparisonHex, comparison.ByteArrayToHex());

            // > HashLengthInBytes
            Assert.True(trySpanWriter(incremental, dest, out written));
            Assert.Equal(comparison.Length, written);
            Assert.Equal(incremental.HashLengthInBytes, written);
            Assert.Equal(comparisonHex, dest.Slice(0, written).ByteArrayToHex());

            dest.Clear();
            written = spanWriter(incremental, dest);
            Assert.Equal(comparison.Length, written);
            Assert.Equal(incremental.HashLengthInBytes, written);
            Assert.Equal(comparisonHex, dest.Slice(0, written).ByteArrayToHex());

            // == HashLengthInBytes
            dest = dest.Slice(0, written);
            dest.Clear();

            Assert.True(trySpanWriter(incremental, dest, out written));
            Assert.Equal(comparison.Length, written);
            Assert.Equal(incremental.HashLengthInBytes, written);
            Assert.Equal(comparisonHex, dest.Slice(0, written).ByteArrayToHex());

            dest.Clear();
            written = spanWriter(incremental, dest);
            Assert.Equal(comparison.Length, written);
            Assert.Equal(incremental.HashLengthInBytes, written);
            Assert.Equal(comparisonHex, dest.Slice(0, written).ByteArrayToHex());

            byte[] returned = oneShot(incremental);
            Assert.Equal(comparison.Length, returned.Length);
            Assert.Equal(incremental.HashLengthInBytes, returned.Length);
            Assert.Equal(comparisonHex, returned.ByteArrayToHex());
        }

        private static void SequenceFill(Span<byte> span)
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = (byte)i;
            }
        }

        private static void FlipRandomBit(Span<byte> input)
        {
            int index = Random.Shared.Next(0, input.Length);
            input[index] = (byte)(input[index] ^ 0b_10000000);
        }
    }
}
