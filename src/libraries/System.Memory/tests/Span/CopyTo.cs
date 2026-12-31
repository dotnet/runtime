// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.SpanTests
{
    public static partial class SpanTests
    {
        [Fact]
        public static void TryCopyTo()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = { 99, 100, 101 };

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(dst);
            Assert.True(success);
            Assert.Equal<int>(src, dst);
        }

        [Fact]
        public static void TryCopyToSingle()
        {
            int[] src = { 1 };
            int[] dst = { 99 };

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(dst);
            Assert.True(success);
            Assert.Equal<int>(src, dst);
        }

        [Fact]
        public static void TryCopyToArraySegmentImplicit()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = { 5, 99, 100, 101, 10 };
            var segment = new ArraySegment<int>(dst, 1, 3);

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(segment);
            Assert.True(success);
            Assert.Equal(src.AsSpan(), segment);
        }

        [Fact]
        public static void TryCopyToEmpty()
        {
            int[] src = { };
            int[] dst = { 99, 100, 101 };

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(dst);
            Assert.True(success);
            int[] expected = { 99, 100, 101 };
            Assert.Equal<int>(expected, dst);
        }

        [Fact]
        public static void TryCopyToLonger()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = { 99, 100, 101, 102 };

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(dst);
            Assert.True(success);
            int[] expected = { 1, 2, 3, 102 };
            Assert.Equal<int>(expected, dst);
        }

        [Fact]
        public static void TryCopyToShorter()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = { 99, 100 };

            Span<int> srcSpan = new Span<int>(src);
            bool success = srcSpan.TryCopyTo(dst);
            Assert.False(success);
            int[] expected = { 99, 100 };
            Assert.Equal<int>(expected, dst);  // TryCopyTo() checks for sufficient space before doing any copying.
        }

        [Fact]
        public static void CopyToShorter()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = { 99, 100 };

            Span<int> srcSpan = new Span<int>(src);
            TestHelpers.AssertThrows<ArgumentException, int>(srcSpan, (_srcSpan) => _srcSpan.CopyTo(dst));
            int[] expected = { 99, 100 };
            Assert.Equal<int>(expected, dst);  // CopyTo() checks for sufficient space before doing any copying.
        }

        [Fact]
        public static void Overlapping1()
        {
            int[] a = { 90, 91, 92, 93, 94, 95, 96, 97 };

            Span<int> src = new Span<int>(a, 1, 6);
            Span<int> dst = new Span<int>(a, 2, 6);
            src.CopyTo(dst);

            int[] expected = { 90, 91, 91, 92, 93, 94, 95, 96 };
            Assert.Equal<int>(expected, a);
        }

        [Fact]
        public static void Overlapping2()
        {
            int[] a = { 90, 91, 92, 93, 94, 95, 96, 97 };

            Span<int> src = new Span<int>(a, 2, 6);
            Span<int> dst = new Span<int>(a, 1, 6);
            src.CopyTo(dst);

            int[] expected = { 90, 92, 93, 94, 95, 96, 97, 97 };
            Assert.Equal<int>(expected, a);
        }

        [Fact]
        public static void CopyToArray()
        {
            int[] src = { 1, 2, 3 };
            Span<int> dst = new int[3] { 99, 100, 101 };

            src.CopyTo(dst);
            Assert.Equal<int>(src, dst.ToArray());
        }

        [Fact]
        public static void CopyToSingleArray()
        {
            int[] src = { 1 };
            Span<int> dst = new int[1] { 99 };

            src.CopyTo(dst);
            Assert.Equal<int>(src, dst.ToArray());
        }

        [Fact]
        public static void CopyToEmptyArray()
        {
            int[] src = { };
            Span<int> dst = new int[3] { 99, 100, 101 };

            src.CopyTo(dst);
            int[] expected = { 99, 100, 101 };
            Assert.Equal<int>(expected, dst.ToArray());

            Span<int> dstEmpty = new int[0] { };

            src.CopyTo(dstEmpty);
            int[] expectedEmpty = { };
            Assert.Equal<int>(expectedEmpty, dstEmpty.ToArray());
        }

        [Fact]
        public static void CopyToLongerArray()
        {
            int[] src = { 1, 2, 3 };
            Span<int> dst = new int[4] { 99, 100, 101, 102 };

            src.CopyTo(dst);
            int[] expected = { 1, 2, 3, 102 };
            Assert.Equal<int>(expected, dst.ToArray());
        }

        [Fact]
        public static void CopyToShorterArray()
        {
            int[] src = { 1, 2, 3 };
            int[] dst = new int[2] { 99, 100 };

            TestHelpers.AssertThrows<ArgumentException, int>(src, (_src) => _src.CopyTo(dst));
            int[] expected = { 99, 100 };
            Assert.Equal<int>(expected, dst);  // CopyTo() checks for sufficient space before doing any copying.
        }

        [Fact]
        public static void CopyToCovariantArray()
        {
            string[] src = new string[] { "Hello" };
            Span<object> dst = new object[] { "world" };

            src.CopyTo<object>(dst);
            Assert.Equal("Hello", dst[0]);
        }

        // Verifies that Span.CopyTo does not truncate the byte count when it exceeds uint.MaxValue.
        // For a >4GB span, the element count times sizeof(T) must stay a 64-bit value all the way
        // down to the native memmove; a 32-bit truncation would copy far fewer bytes. A single
        // overlapping buffer is used so only one >4GB block is needed instead of two.
        [Theory]
        [OuterLoop]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.OSX)]
        [InlineData(4L * 1024L * 1024L * 1024L)]
        public static void CopyToLargeSizeTest(long bufferSize)
        {
            // If this test is run in a 32-bit process, the large allocation will fail.
            if (sizeof(IntPtr) != sizeof(long))
            {
                return;
            }

            int guidCount = (int)(bufferSize / sizeof(Guid));
            const int Gap = 1; // Offset source and destination so the copy is a real move, not a self-copy.

            if (!AllocationHelper.TryAllocNative((IntPtr)(bufferSize + (Gap * sizeof(Guid))), out IntPtr memBlock))
            {
                return;
            }

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    var buffer = new Span<Guid>((void*)memBlock, guidCount + Gap);
                    Span<Guid> source = buffer.Slice(0, guidCount);
                    Span<Guid> destination = buffer.Slice(Gap, guidCount);

                    Guid fill = Guid.Parse("900DBAD9-00DB-AD90-00DB-AD900DBADBAD");
                    Guid tail = Guid.Parse("2B2B2B2B-2B2B-2B2B-2B2B-2B2B2B2B2B2B");

                    // Only the boundaries are initialized and checked. Filling all 4GB would add a full
                    // extra memory pass on top of the copy for no additional coverage.
                    source[0] = fill;
                    source[guidCount - 1] = tail;
                    destination[guidCount - 1] = fill; // A truncated copy leaves this as 'fill' rather than 'tail'.

                    source.CopyTo(destination);

                    Assert.Equal(fill, destination[0]);
                    Assert.Equal(tail, destination[guidCount - 1]);
                }
            }
            finally
            {
                AllocationHelper.ReleaseNative(ref memBlock);
            }
        }

        [Fact]
        public static void CopyToVaryingSizes()
        {
            const int MaxLength = 2048;

            var rng = new Random();
            byte[] inputArray = new byte[MaxLength];
            Span<byte> inputSpan = inputArray;
            Span<byte> outputSpan = new byte[MaxLength];
            Span<byte> allZerosSpan = new byte[MaxLength];

            // Test all inputs from size 0 .. MaxLength (inclusive) to make sure we don't have
            // gaps in our Memmove logic.
            for (int i = 0; i <= MaxLength; i++)
            {
                // Arrange

                rng.NextBytes(inputArray);
                outputSpan.Clear();

                // Act

                inputSpan.Slice(0, i).CopyTo(outputSpan);

                // Assert

                Assert.True(inputSpan.Slice(0, i).SequenceEqual(outputSpan.Slice(0, i))); // src successfully copied to dst
                Assert.True(outputSpan.Slice(i).SequenceEqual(allZerosSpan.Slice(i))); // no other part of dst was overwritten
            }
        }

        // The copy strategy can depend on the length, on whether the buffers overlap, and on the distance between
        // them modulo the page size.
        [Theory]
        [InlineData(2048)]
        [InlineData(2049)]
        [InlineData(2080)]
        [InlineData(2113)]
        [InlineData(4096)]
        [InlineData(16384)]
        [InlineData(65536)]
        [InlineData(65537)]
        [InlineData(1572864)]
        [InlineData(1572865)]
        public static void CopyToLargeSizesAndVaryingDistances(int length)
        {
            const int PageSize = 4096;
            const int Padding = 64;

            int pages = (length + PageSize - 1) / PageSize * PageSize;
            int[] distances =
            [
                1, 31, 32, 128, PageSize + 8, PageSize + 48, length - 1, length,
                pages, pages + 1, pages + 15, pages + 31, pages + 32, pages + 48, pages + 63, pages + 64, pages + PageSize - 1
            ];

            // Keep the largest sizes fast on slower configurations.
            int[] starts = length > 1024 * 1024 ? [1] : [0, 1, 24, 33];

            byte[] initial = new byte[pages + PageSize + length + 2 * Padding];
            byte[] expected = new byte[initial.Length];
            byte[] actual = new byte[initial.Length];
            new Random(42).NextBytes(initial);

            foreach (int distance in distances)
            {
                foreach (int start in starts)
                {
                    foreach (bool forward in new[] { false, true })
                    {
                        int source = start + (forward ? 0 : distance);
                        int destination = start + (forward ? distance : 0);

                        // Avoid the bulk copy APIs here because they share the implementation being tested.
                        for (int i = 0; i < initial.Length; i++)
                        {
                            actual[i] = initial[i];
                            expected[i] = i >= destination && i < destination + length ? initial[source + i - destination] : initial[i];
                        }

                        actual.AsSpan(source, length).CopyTo(actual.AsSpan(destination, length));

                        Assert.True(expected.AsSpan().SequenceEqual(actual), $"distance: {distance}, start: {start}, forward: {forward}");
                    }
                }
            }
        }
    }
}
