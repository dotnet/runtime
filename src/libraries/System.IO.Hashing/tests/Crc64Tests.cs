// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Text;
using Xunit;

namespace System.IO.Hashing.Tests
{
    public class Crc64Tests : NonCryptoHashTestDriver
    {
        private static readonly byte[] s_emptyHashValue = new byte[8];

        public Crc64Tests()
            : base(s_emptyHashValue)
        {
        }

        public static IEnumerable<object[]> TestCases
        {
            get
            {
                object[] arr = new object[1];

                foreach (TestCase testCase in TestCaseDefinitions)
                {
                    arr[0] = testCase;
                    yield return arr;
                }
            }
        }

        protected static IEnumerable<TestCase> TestCaseDefinitions { get; } =
            new[]
            {
                new TestCase(
                    "Empty",
                    "",
                    "0000000000000000"),
                new TestCase(
                    "One",
                    "01",
                    "42F0E1EBA9EA3693"),
                // Because CRC-64 has an initial state of 0, any input that is all
                // zero-valued bytes will always produce 0x0ul as the output, since it
                // never leaves state 0.
                new TestCase(
                    "{ 0x00 }",
                    "00",
                    "0000000000000000"),
                // Once it has left the initial state, zero-value bytes matter.
                new TestCase(
                    "{ 0x01, 0x00 }",
                    "0100",
                    "AF052A6B538EDF09"),
                new TestCase(
                    "Zero-Residue",
                    "0000000000000000",
                    "0000000000000000"),
                new TestCase(
                    "Self-test 123456789",
                    "123456789"u8.ToArray(),
                    "6C40DF5F0B497347"),
                new TestCase(
                    "Self-test residue",
                    "3132333435363738396C40DF5F0B497347",
                    "0000000000000000"),
                new TestCase(
                    "The quick brown fox jumps over the lazy dog",
                    "The quick brown fox jumps over the lazy dog"u8.ToArray(),
                    "41E05242FFA9883B"),
                // Test 256 bytes for vector optimizations
                new TestCase(
                    "Lorem ipsum 256",
                    "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Praesent non ipsum quis mauris euismod hendrerit id sed lacus. Duis quam neque, porta et volutpat nec, tempor eget nisl. Nunc quis leo quis nisi mattis molestie. Donec a diam velit. Sed a tempus nec."u8.ToArray(),
                    "DA70046E6B79DD83"),
                // Test a multiple of 128 bytes greater than 256 bytes + 16 bytes for vector optimizations
                new TestCase(
                    "Lorem ipsum 272",
                    "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Praesent non ipsum quis mauris euismod hendrerit id sed lacus. Duis quam neque, porta et volutpat nec, tempor eget nisl. Nunc quis leo quis nisi mattis molestie. Donec a diam velit. Sed a tempus nec1234567890abcdef."u8.ToArray(),
                    "A94F5E9C5557F65A"),
                // Test a multiple of 128 bytes greater than 256 bytes for vector optimizations
                new TestCase(
                    "Lorem ipsum 384",
                    "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Nullam lobortis non felis et pretium. Suspendisse commodo dignissim sagittis. Etiam vestibulum luctus mollis. Ut finibus, nisl in sodales sagittis, leo mauris sollicitudin odio, id sodales nisl ante vitae quam. Nunc ut mi at lacus ultricies efficitur vitae eu ligula. Donec tincidunt, nisi suscipit facilisis auctor, metus non."u8.ToArray(),
                    "5768E3F2E9A63829"),
                // Test data that is > 256 bytes but not a multiple of 16 for vector optimizations
                new TestCase(
                     "Lorem ipsum 1001",
                     "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Integer ac urna vitae nibh sagittis porttitor et vel ante. Ut molestie sit amet velit ac mattis. Sed ullamcorper nunc non neque imperdiet, vehicula bibendum sapien efficitur. Vestibulum ante ipsum primis in faucibus orci luctus et ultrices posuere cubilia curae; Suspendisse potenti. Duis sem dui, malesuada non pharetra at, feugiat id mi. Nulla facilisi. Fusce a scelerisque magna. Ut leo justo, auctor quis nisi et, sollicitudin pretium odio. Sed eu nibh mollis, pretium lectus nec, posuere nulla. Morbi ac euismod purus. Morbi rhoncus leo est, at volutpat nunc pretium in. Aliquam erat volutpat. Curabitur eu lacus mollis, varius lectus ut, tincidunt eros. Nullam a velit hendrerit, euismod magna id, fringilla sem. Phasellus scelerisque hendrerit est, vel imperdiet enim auctor a. Aenean vel ultricies nunc. Suspendisse ac tincidunt urna. Nulla tempor dolor ut ligula accumsan, tempus auctor massa gravida. Aenean non odio et augue pellena."u8.ToArray(),
                     "3ECF3A363FC5BD59"),
            };

        protected override NonCryptographicHashAlgorithm CreateInstance() => new Crc64();
        protected override NonCryptographicHashAlgorithm Clone(NonCryptographicHashAlgorithm instance) => ((Crc64)instance).Clone();

        protected override byte[] StaticOneShot(byte[] source) => Crc64.Hash(source);

        protected override byte[] StaticOneShot(ReadOnlySpan<byte> source) => Crc64.Hash(source);

        protected override int StaticOneShot(ReadOnlySpan<byte> source, Span<byte> destination) =>
            Crc64.Hash(source, destination);

        protected override bool TryStaticOneShot(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) =>
            Crc64.TryHash(source, destination, out bytesWritten);

        [Theory]
        [MemberData(nameof(TestCases))]
        public void InstanceAppendAllocate(TestCase testCase)
        {
            InstanceAppendAllocateDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void InstanceAppendAllocateAndReset(TestCase testCase)
        {
            InstanceAppendAllocateAndResetDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void InstanceMultiAppendGetCurrentHash(TestCase testCase)
        {
            InstanceMultiAppendGetCurrentHashDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void InstanceVerifyEmptyState(TestCase testCase)
        {
            InstanceVerifyEmptyStateDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void InstanceVerifyResetState(TestCase testCase)
        {
            InstanceVerifyResetStateDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void StaticVerifyOneShotArray(TestCase testCase)
        {
            StaticVerifyOneShotArrayDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void StaticVerifyOneShotSpanToArray(TestCase testCase)
        {
            StaticVerifyOneShotSpanToArrayDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void StaticVerifyOneShotSpanToSpan(TestCase testCase)
        {
            StaticVerifyOneShotSpanToSpanDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void StaticVerifyTryOneShot(TestCase testCase)
        {
            StaticVerifyTryOneShotDriver(testCase);
        }

        [Theory]
        [MemberData(nameof(TestCases))]
        public void VerifyHashToUInt64(TestCase testCase)
        {
            var alg = new Crc64();
            alg.Append(testCase.Input);
            AssertEqualHashNumber(testCase.OutputHex, alg.GetCurrentHashAsUInt64());

            AssertEqualHashNumber(testCase.OutputHex, Crc64.HashToUInt64(testCase.Input));
        }

        [Fact]
        public void ParameterSetIsRequired()
        {
            byte[] array = new byte[4];
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => new Crc64((Crc64ParameterSet)null!));
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => Crc64.Hash((Crc64ParameterSet)null!, array));
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => Crc64.Hash((Crc64ParameterSet)null!, array.AsSpan()));
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => Crc64.Hash((Crc64ParameterSet)null!, array, array));
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => Crc64.HashToUInt64((Crc64ParameterSet)null!, array));

            int integer = 823;
            AssertExtensions.Throws<ArgumentNullException>("parameterSet", () => Crc64.TryHash((Crc64ParameterSet)null!, array, array, out integer));
            Assert.Equal(823, integer);
        }

        [Fact]
        public void ForwardCrc64MatchesBitwiseReferenceAcrossFoldingBoundaries()
        {
            Crc64ParameterSet[] parameterSets =
            {
                Crc64ParameterSet.Crc64,
                Crc64ParameterSet.Create(
                    polynomial: 0xAD93D23594C935A9ul,
                    initialValue: 0x0123456789ABCDEFul,
                    finalXorValue: 0xFEDCBA9876543210ul,
                    reflectValues: false),
            };

            byte[] source = new byte[1087];

            for (int i = 0; i < source.Length; i++)
            {
                source[i] = (byte)(i * 37 + (i >> 3) + 0x5B);
            }

            foreach (Crc64ParameterSet parameterSet in parameterSets)
            {
                // Exercise the transition into the Vector512 path and every
                // possible remainder after processing 64-byte folding blocks.
                for (int length = 255; length <= 319; length++)
                {
                    AssertForwardCrcMatchesBitwiseReference(parameterSet, source, length);
                }

                // Repeat all remainders after multiple Vector512 folding iterations.
                for (int tail = 0; tail < 64; tail++)
                {
                    AssertForwardCrcMatchesBitwiseReference(parameterSet, source, 1024 + tail);
                }
            }
        }

        private static void AssertForwardCrcMatchesBitwiseReference(
            Crc64ParameterSet parameterSet,
            byte[] source,
            int length)
        {
            ReadOnlySpan<byte> data = source.AsSpan(0, length);
            ulong expected = ComputeForwardCrcReference(parameterSet, data);

            Assert.Equal(expected, Crc64.HashToUInt64(parameterSet, data));

            // A one-byte prefix gives the second append a non-zero CRC state.
            // At length 257, the second append is exactly the 256-byte wide-path threshold.
            Crc64 hash = new Crc64(parameterSet);
            hash.Append(data.Slice(0, 1));
            hash.Append(data.Slice(1));

            Assert.Equal(expected, hash.GetCurrentHashAsUInt64());

            // Also split after a complete wide-path update. For longer inputs,
            // the second append re-enters the Vector512 path using the CRC
            // produced by the first Vector512 update.
            int split = Math.Min(256, length);
            Crc64 multiAppendHash = new Crc64(parameterSet);
            multiAppendHash.Append(data.Slice(0, split));
            multiAppendHash.Append(data.Slice(split));

            Assert.Equal(expected, multiAppendHash.GetCurrentHashAsUInt64());
        }

        private static ulong ComputeForwardCrcReference(
            Crc64ParameterSet parameterSet,
            ReadOnlySpan<byte> source)
        {
            ulong crc = parameterSet.InitialValue;

            for (int i = 0; i < source.Length; i++)
            {
                crc ^= (ulong)source[i] << 56;

                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 0x8000000000000000ul) != 0
                        ? (crc << 1) ^ parameterSet.Polynomial
                        : crc << 1;
                }
            }

            return crc ^ parameterSet.FinalXorValue;
        }
    }
}
