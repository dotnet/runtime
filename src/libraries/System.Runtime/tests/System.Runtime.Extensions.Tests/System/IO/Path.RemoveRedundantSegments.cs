// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.IO.Tests
{
    public class Path_RemoveRedundantSegments
    {
        [Fact]
        public void Null_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("path", () => Path.RemoveRedundantSegments((string)null!));
        }

        [Fact]
        public void Empty_ReturnsEmpty()
        {
            Assert.Same(string.Empty, Path.RemoveRedundantSegments(string.Empty));
            Assert.Equal(string.Empty, Path.RemoveRedundantSegments(ReadOnlySpan<char>.Empty));
            Assert.True(Path.TryRemoveRedundantSegments(ReadOnlySpan<char>.Empty, Span<char>.Empty, out int charsWritten));
            Assert.Equal(0, charsWritten);
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Windows)]
        [InlineData(@"\", @"\")]
        [InlineData(@"/", @"\")]
        [InlineData(@"//", @"\\")]
        [InlineData(@"C:\", @"C:\")]
        [InlineData(@"c:\", @"C:\")]
        [InlineData(@"C:\a\.\b", @"C:\a\b")]
        [InlineData(@"C:\a\..\b", @"C:\b")]
        [InlineData(@"C:\a\b\..\..", @"C:\")]
        [InlineData(@"C:\..\..\a", @"C:\a")]
        [InlineData(@"C:/a/./b/../c/", @"C:\a\c\")]
        [InlineData(@"a\.\b", @"a\b")]
        [InlineData(@"a\..\b", @"b")]
        [InlineData(@"a\..", @"")]
        [InlineData(@"..\a\.\b", @"..\a\b")]
        [InlineData(@"./a/./b", @".\a\b")]
        [InlineData(@"foo...", @"foo")]
        [InlineData(@"foo\bar...", @"foo\bar")]
        [InlineData(@"\\server\share\a\.\b", @"\\server\share\a\b")]
        [InlineData(@"\\server\share\a\..\b", @"\\server\share\b")]
        [InlineData(@"\\.\C:\\foo", @"\\.\C:\foo")]
        [InlineData(@"\\.\C:\/foo\.\bar", @"\\.\C:\foo\bar")]
        [InlineData(@"\\.\C:\\", @"\\.\C:\")]
        [InlineData(@"//?\C:\\foo", @"\\?\C:\foo")]
        [InlineData(@"//?\C:\\", @"\\?\C:\")]
        [InlineData(@"\\?\C:\\foo", @"\\?\C:\\foo")]
        [InlineData(@"\\.\unc\server\share\a\.\b", @"\\.\UNC\server\share\a\b")]
        [InlineData(@"\\.\Unc\server\share\", @"\\.\UNC\server\share\")]
        [InlineData(@"//?\unc\server\share\a\..\b", @"\\?\UNC\server\share\b")]
        [InlineData(@"\\?\unc\server\share\a\..\b", @"\\?\unc\server\share\a\..\b")]
        [InlineData(@"\??\C:\a\.\b", @"\??\C:\a\b")]
        [InlineData(@"//.\D:\abc..\def.../..///....", @"\\.\D:\abc..\....")]
        public void Windows_BasicAndEdgeCases(string input, string expected)
        {
            Verify(input, expected);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void Windows_LongPathsAndBatchBoundaries()
        {
            string a95 = new string('a', 95);
            Verify(a95 + @"\\a", a95 + @"\a");
            Verify(a95 + @"\.\a", a95 + @"\a");

            string cleanLong = @"C:\" + new string('a', 40) + @"\" + new string('b', 40) + @"\" + new string('c', 40);
            Assert.Same(cleanLong, Path.RemoveRedundantSegments(cleanLong));
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void Windows_TryRemoveRedundantSegments_OverlappingBuffers()
        {
            const string input = @"a\.\b\.\c";
            const string expected = @"a\b\c";

            // In-place (same start)
            char[] sameStart = input.ToCharArray();
            Assert.True(Path.TryRemoveRedundantSegments(sameStart, sameStart, out int written));
            Assert.Equal(expected, new string(sameStart, 0, written));

            // Right-shifted overlap (destination starts after source)
            char[] rightShift = new char[input.Length + 4];
            input.AsSpan().CopyTo(rightShift);
            Span<char> dest = rightShift.AsSpan(4);
            Assert.True(Path.TryRemoveRedundantSegments(rightShift.AsSpan(0, input.Length), dest, out written));
            Assert.Equal(expected, new string(dest.Slice(0, written)));
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [InlineData("/", "/")]
        [InlineData("//", "/")]
        [InlineData("///", "/")]
        [InlineData("/.", "/")]
        [InlineData("/..", "/")]
        [InlineData("/home", "/home")]
        [InlineData("/home/", "/home/")]
        [InlineData("/home/./user", "/home/user")]
        [InlineData("/home/../user", "/user")]
        [InlineData("/home/../../user", "/user")]
        [InlineData("//home//user//", "/home/user/")]
        [InlineData(".", ".")]
        [InlineData("./", "./")]
        [InlineData("..", "..")]
        [InlineData("../", "../")]
        [InlineData("folder/..", "")]
        [InlineData("folder/../", "")]
        [InlineData("folder/../.", ".")]
        [InlineData("folder/./..", "")]
        [InlineData("./folder/..", ".")]
        [InlineData("./folder/../", "./")]
        [InlineData("folder/../../subfolder", "../subfolder")]
        [InlineData("/home/....", "/home/....")]
        [InlineData("/home/dot.", "/home/dot.")]
        [InlineData("/home/folder\\same/subfolder/..", "/home/folder\\same")]
        public void Unix_BasicAndEdgeCases(string input, string expected)
        {
            Verify(input, expected);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public void Unix_LongPathsAndBatchBoundaries()
        {
            string a95 = new string('a', 95);
            Verify(a95 + "//a", a95 + "/a");
            string a94 = new string('a', 94);
            Verify(a94 + "/./a", a94 + "/a");

            string cleanLong = "/" + new string('a', 40) + "/" + new string('b', 40) + "/" + new string('c', 40);
            Assert.Same(cleanLong, Path.RemoveRedundantSegments(cleanLong));
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public void Unix_TryRemoveRedundantSegments_OverlappingBuffers()
        {
            const string input = "a/./b/./c";
            const string expected = "a/b/c";

            // In-place (same start)
            char[] sameStart = input.ToCharArray();
            Assert.True(Path.TryRemoveRedundantSegments(sameStart, sameStart, out int written));
            Assert.Equal(expected, new string(sameStart, 0, written));

            // Right-shifted overlap (destination starts after source)
            char[] rightShift = new char[input.Length + 4];
            input.AsSpan().CopyTo(rightShift);
            Span<char> dest = rightShift.AsSpan(4);
            Assert.True(Path.TryRemoveRedundantSegments(rightShift.AsSpan(0, input.Length), dest, out written));
            Assert.Equal(expected, new string(dest.Slice(0, written)));
        }

        private static void Verify(string input, string expected)
        {
            string actual = Path.RemoveRedundantSegments(input);
            Assert.Equal(expected, actual);
            if (input == expected)
            {
                Assert.Same(input, actual);
            }

            // Idempotency
            Assert.Same(actual, Path.RemoveRedundantSegments(actual));

            // ReadOnlySpan<char> overload
            Assert.Equal(expected, Path.RemoveRedundantSegments(input.AsSpan()));

            // TryRemoveRedundantSegments with exact buffer size
            char[] exact = new char[expected.Length];
            Assert.True(Path.TryRemoveRedundantSegments(input.AsSpan(), exact, out int charsWritten));
            Assert.Equal(expected.Length, charsWritten);
            Assert.Equal(expected, new string(exact, 0, charsWritten));

            // TryRemoveRedundantSegments with buffer 1 char too small
            if (expected.Length > 0)
            {
                char[] tooSmall = new char[expected.Length - 1];
                Assert.False(Path.TryRemoveRedundantSegments(input.AsSpan(), tooSmall, out charsWritten));
                Assert.Equal(0, charsWritten);
            }
        }
    }
}
