// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.IO
{
    public static partial class Path
    {
        public static char[] GetInvalidFileNameChars() => new char[] { '\0', '/' };

        public static char[] GetInvalidPathChars() => new char[] { '\0' };

        // Checks if the given path is available for use.
        private static bool ExistsCore(string fullPath, out bool isDirectory)
        {
            bool result = Interop.Sys.LStat(fullPath, out Interop.Sys.FileStatus fileInfo) == Interop.Errors.ERROR_SUCCESS;
            isDirectory = result && (fileInfo.Mode & Interop.Sys.FileTypes.S_IFMT) == Interop.Sys.FileTypes.S_IFDIR;

            return result;
        }

        // Expands the given path to a fully qualified path.
        public static string GetFullPath(string path)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);

            if (path.Contains('\0'))
                throw new ArgumentException(SR.Argument_NullCharInPath, nameof(path));

            return GetFullPathInternal(path);
        }

        public static string GetFullPath(string path, string basePath)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(basePath);

            if (!IsPathFullyQualified(basePath))
                throw new ArgumentException(SR.Arg_BasePathNotFullyQualified, nameof(basePath));

            if (basePath.Contains('\0') || path.Contains('\0'))
                throw new ArgumentException(SR.Argument_NullCharInPath);

            if (IsPathFullyQualified(path))
                return GetFullPathInternal(path);

            return GetFullPathInternal(CombineInternal(basePath, path));
        }

        // Gets the full path without argument validation
        private static string GetFullPathInternal(string path)
        {
            Debug.Assert(!string.IsNullOrEmpty(path));
            Debug.Assert(!path.Contains('\0'));

            // Expand with current directory if necessary
            if (!IsPathRooted(path))
            {
                path = Combine(Interop.Sys.GetCwd(), path);
            }

            // We would ideally use realpath to do this, but it resolves symlinks and requires that the file actually exist.
            string collapsedString = PathInternal.RemoveRelativeSegments(path, PathInternal.GetRootLength(path));

            Debug.Assert(collapsedString.Length < path.Length || collapsedString.ToString() == path,
                "Either we've removed characters, or the string should be unmodified from the input path.");

            string result = collapsedString.Length == 0 ? PathInternal.DirectorySeparatorCharAsString : collapsedString;

            return result;
        }

        private static string RemoveLongPathPrefix(string path)
        {
            return path; // nop.  There's nothing special about "long" paths on Unix.
        }

        public static string GetTempPath()
        {
            const string TempEnvVar = "TMPDIR";

            // Get the temp path from the TMPDIR environment variable.
            // If it's not set, just return the default path.
            // If it is, return it, ensuring it ends with a slash.
            string? path = Environment.GetEnvironmentVariable(TempEnvVar);
            return
                string.IsNullOrEmpty(path) ? DefaultTempPath :
                PathInternal.IsDirectorySeparator(path[path.Length - 1]) ? path :
                path + PathInternal.DirectorySeparatorChar;
        }

        public static unsafe string GetTempFileName()
        {
            const int SuffixByteLength = 4; // ".tmp"
            ReadOnlySpan<byte> fileTemplate = "tmpXXXXXX.tmp"u8;

            // mkstemps takes a char* and overwrites the XXXXXX with six characters
            // that'll result in a unique file name.
            string tempPath = Path.GetTempPath();
            int tempPathByteCount = Encoding.UTF8.GetByteCount(tempPath);
            int totalByteCount = checked(tempPathByteCount + fileTemplate.Length + 1);

            Span<byte> path = (uint)totalByteCount <= 256 ? stackalloc byte[totalByteCount] : new byte[totalByteCount];
            int pos = Encoding.UTF8.GetBytes(tempPath, path);
            fileTemplate.CopyTo(path.Slice(pos));
            path[^1] = 0;

            // Create, open, and close the temp file.
            fixed (byte* pPath = path)
            {
                // if this returns ENOENT it's because TMPDIR doesn't exist, so isDirError:true
                IntPtr fd = Interop.CheckIo(Interop.Sys.MksTemps(pPath, SuffixByteLength), tempPath, isDirError: true);
                Interop.Sys.Close(fd); // ignore any errors from close; nothing to do if cleanup isn't possible
            }

            // 'path' is now the name of the file
            Debug.Assert(path[^1] == 0);
            return Encoding.UTF8.GetString(path.Slice(0, path.Length - 1)); // trim off the trailing '\0'
        }

        public static bool IsPathRooted([NotNullWhen(true)] string? path)
        {
            if (path == null)
                return false;

            return IsPathRooted(path.AsSpan());
        }

        public static bool IsPathRooted(ReadOnlySpan<char> path)
        {
            return path.StartsWith(PathInternal.DirectorySeparatorChar);
        }

        /// <summary>
        /// Returns the path root or null if path is empty or null.
        /// </summary>
        public static string? GetPathRoot(string? path)
        {
            if (PathInternal.IsEffectivelyEmpty(path)) return null;
            return IsPathRooted(path) ? PathInternal.DirectorySeparatorCharAsString : string.Empty;
        }

        public static ReadOnlySpan<char> GetPathRoot(ReadOnlySpan<char> path)
        {
            return IsPathRooted(path) ? PathInternal.DirectorySeparatorCharAsString.AsSpan() : ReadOnlySpan<char>.Empty;
        }

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsCore(string path)
        {
            if (path.Length <= 1)
            {
                return path;
            }

            if (path.Length == 2)
            {
                return path[0] == '/' && (path[1] == '/' || path[1] == '.') ? PathInternal.DirectorySeparatorCharAsString : path;
            }

            ReadOnlySpan<char> span = path.AsSpan();
            int start = 0;
            while (start < span.Length && span[start] == '/')
            {
                ++start;
            }

            int end = span.Length;
            while (end > start && span[end - 1] == '/')
            {
                --end;
            }

            bool startsWithSeparator = start > 0;
            bool endsWithSeparator = end < span.Length;
            span = span.Slice(start, end - start);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new UnixRedundantSegmentsInfo(span, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (answerLength >= path.Length)
                {
                    return path;
                }

                if (answerLength <= 0)
                {
                    return string.Empty;
                }

                if (info.IsSlashOnly)
                {
                    return PathInternal.DirectorySeparatorCharAsString;
                }

                string result = string.FastAllocateString(answerLength);
                info.Write(new Span<char>(ref result.GetRawStringData(), answerLength));
                return result;
            }
            finally
            {
                info.Dispose();
            }
        }

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsCore(ReadOnlySpan<char> path)
        {
            if (path.IsEmpty)
            {
                return string.Empty;
            }

            if (path.Length == 1)
            {
                return path[0] == '/' ? PathInternal.DirectorySeparatorCharAsString : path.ToString();
            }

            if (path.Length == 2)
            {
                return path[0] == '/' && (path[1] == '/' || path[1] == '.') ? PathInternal.DirectorySeparatorCharAsString : path.ToString();
            }

            int start = 0;
            while (start < path.Length && path[start] == '/')
            {
                ++start;
            }

            int end = path.Length;
            while (end > start && path[end - 1] == '/')
            {
                --end;
            }

            bool startsWithSeparator = start > 0;
            bool endsWithSeparator = end < path.Length;
            ReadOnlySpan<char> span = path.Slice(start, end - start);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new UnixRedundantSegmentsInfo(span, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (answerLength <= 0)
                {
                    return string.Empty;
                }

                if (info.IsSlashOnly)
                {
                    return PathInternal.DirectorySeparatorCharAsString;
                }

                string result = string.FastAllocateString(answerLength);
                info.Write(new Span<char>(ref result.GetRawStringData(), answerLength));
                return result;
            }
            finally
            {
                info.Dispose();
            }
        }

        [SkipLocalsInit]
        private static bool TryRemoveRedundantSegmentsCore(ReadOnlySpan<char> path, Span<char> destination, out int charsWritten)
        {
            if (path.IsEmpty)
            {
                charsWritten = 0;
                return true;
            }

            if (path.Length == 1)
            {
                if (destination.IsEmpty)
                {
                    charsWritten = 0;
                    return false;
                }

                destination[0] = path[0];
                charsWritten = 1;
                return true;
            }

            if (path.Length == 2)
            {
                if (path[0] == '/' && (path[1] == '/' || path[1] == '.'))
                {
                    if (destination.IsEmpty)
                    {
                        charsWritten = 0;
                        return false;
                    }

                    destination[0] = '/';
                    charsWritten = 1;
                    return true;
                }

                if (destination.Length < 2)
                {
                    charsWritten = 0;
                    return false;
                }

                path.CopyTo(destination);
                charsWritten = 2;
                return true;
            }

            int start = 0;
            while (start < path.Length && path[start] == '/')
            {
                ++start;
            }

            int end = path.Length;
            while (end > start && path[end - 1] == '/')
            {
                --end;
            }

            bool startsWithSeparator = start > 0;
            bool endsWithSeparator = end < path.Length;
            ReadOnlySpan<char> span = path.Slice(start, end - start);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new UnixRedundantSegmentsInfo(span, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (answerLength <= 0)
                {
                    charsWritten = 0;
                    return true;
                }

                if (answerLength > destination.Length)
                {
                    charsWritten = 0;
                    return false;
                }

                if (info.IsSlashOnly)
                {
                    destination[0] = '/';
                    charsWritten = 1;
                    return true;
                }

                if (path.Overlaps(destination))
                {
                    char[]? rented = null;
                    Span<char> temp = answerLength <= 260
                        ? stackalloc char[answerLength]
                        : (rented = ArrayPool<char>.Shared.Rent(answerLength)).AsSpan(0, answerLength);
                    try
                    {
                        info.Write(temp);
                        temp.CopyTo(destination);
                    }
                    finally
                    {
                        if (rented is not null)
                        {
                            ArrayPool<char>.Shared.Return(rented);
                        }
                    }
                }
                else
                {
                    info.Write(destination.Slice(0, answerLength));
                }

                charsWritten = answerLength;
                return true;
            }
            finally
            {
                info.Dispose();
            }
        }

        private ref struct UnixRedundantSegmentsInfo : IDisposable
        {
            private readonly ReadOnlySpan<char> _textSpan;
            private Span<(int Offset, int Length)> _segmentSpan;
            private long[]? _rentalArray;
            private int _segmentCount;
            private readonly bool _startsWithSeparator;
            private readonly bool _endsWithSeparator;
            private int _parentSegmentCount;
            private bool _hasLeadingCurrentSegment;
            private int _segmentCharCount;
            public readonly bool IsSlashOnly => _startsWithSeparator && _segmentCount == 0;

            public UnixRedundantSegmentsInfo(ReadOnlySpan<char> textSpan, Span<ValueTuple<int, int>> segmentSpan, bool startsWithSeparator, bool endsWithSeparator)
            {
                _textSpan = textSpan;
                _segmentSpan = segmentSpan;
                _startsWithSeparator = startsWithSeparator;
                _endsWithSeparator = endsWithSeparator;
                _segmentCount = 0;
                _parentSegmentCount = 0;
                _hasLeadingCurrentSegment = false;
            }

            private void AddSegment(int offset, int length)
            {
                if (++_segmentCount > _segmentSpan.Length)
                {
                    EnsureCapacity(_segmentCount);
                }

                _segmentSpan[_segmentCount - 1] = new(offset, length);
            }

            private void EnsureCapacity(int minCapacity)
            {
                long[]? oldRental = _rentalArray;
                long[] newRental = ArrayPool<long>.Shared.Rent((int)BitOperations.RoundUpToPowerOf2((uint)minCapacity));
                Span<(int, int)> newSpan = MemoryMarshal.Cast<long, ValueTuple<int, int>>(newRental.AsSpan());
                _segmentSpan.CopyTo(newSpan);
                if (oldRental is not null)
                {
                    ArrayPool<long>.Shared.Return(oldRental);
                }

                _rentalArray = newRental;
                _segmentSpan = newSpan;
            }

            private int AddOrUniteSegment(int offset, int length, int expectedOffset)
            {
                _hasLeadingCurrentSegment = false;
                if (_segmentCount > 0)
                {
                    ref (int Offset, int Length) last = ref _segmentSpan[_segmentCount - 1];
                    if (last.Offset == expectedOffset)
                    {
                        last.Offset = offset;
                        last.Length += ++length;
                        return length;
                    }
                }

                AddSegment(offset, length);
                return length;
            }

            public void Dispose()
            {
                if (_rentalArray is not null)
                {
                    ArrayPool<long>.Shared.Return(_rentalArray);
                    _rentalArray = default;
                }
            }

            public int Initialize()
            {
                if (_textSpan.IsEmpty)
                {
                    return CalculateLength(0);
                }

                // mode tracks the current backward-scan state:
                //   0  : just after '/' (between segments)
                //  -1  : saw "."
                //  -2  : saw ".."
                //  > 0 : reading a normal segment of length `mode`
                const int ModeSeparator = 0;
                const int ModeSingleDot = -1;
                const int ModeDoubleDot = -2;

                int mode = ModeSeparator;
                _segmentCharCount = 0;
                for (int textIndex = _textSpan.Length - 1; textIndex >= 0; --textIndex)
                {
                    char c = _textSpan[textIndex];
                    if (mode > 0)
                    {
                        if (c != '/')
                        {
                            ++mode;
                            continue;
                        }

                        if (_parentSegmentCount > 0)
                        {
                            --_parentSegmentCount;
                        }
                        else
                        {
                            _segmentCharCount += AddOrUniteSegment(textIndex + 1, mode, textIndex + 1 + mode);
                        }

                        mode = ModeSeparator;
                    }
                    else if (mode == ModeSeparator)
                    {
                        if (c != '/')
                        {
                            mode = c == '.' ? ModeSingleDot : 1;
                        }
                    }
                    else if (mode == ModeSingleDot)
                    {
                        if (c == '/')
                        {
                            _hasLeadingCurrentSegment = _parentSegmentCount == 0;
                            mode = ModeSeparator;
                        }
                        else
                        {
                            mode = c == '.' ? ModeDoubleDot : 2;
                        }
                    }
                    else
                    {
                        Debug.Assert(mode == ModeDoubleDot);
                        if (c == '/')
                        {
                            ++_parentSegmentCount;
                            mode = ModeSeparator;
                        }
                        else
                        {
                            mode = 3;
                        }
                    }
                }

                if (mode > 0)
                {
                    if (_parentSegmentCount > 0)
                    {
                        --_parentSegmentCount;
                    }
                    else
                    {
                        _segmentCharCount += AddOrUniteSegment(0, mode, mode + 1);
                    }
                }
                else if (!_startsWithSeparator)
                {
                    if (mode == ModeSingleDot)
                    {
                        _hasLeadingCurrentSegment = _parentSegmentCount == 0;
                    }
                    else
                    {
                        Debug.Assert(mode == ModeDoubleDot);
                        ++_parentSegmentCount;
                    }
                }

                return CalculateLength(_segmentCharCount);
            }

            private readonly int CalculateLength(int segmentCharCount)
            {
                Debug.Assert(_segmentCount != 0 || segmentCharCount == 0);
                int sum = _segmentCount + segmentCharCount + (_endsWithSeparator ? 1 : 0);
                if (_startsWithSeparator)
                {
                    return _segmentCount == 0 ? 1 : sum;
                }
                else if (_parentSegmentCount == 0)
                {
                    return sum + (_hasLeadingCurrentSegment ? 1 : -1);
                }
                else
                {
                    return sum + (3 * _parentSegmentCount) - 1;
                }
            }

            public readonly void Write(Span<char> destination)
            {
                if (_startsWithSeparator)
                {
                    if (_segmentCount == 0)
                    {
                        destination[0] = '/';
                        return;
                    }

                    destination = WriteSegmentsWithStartingSeparator(destination);
                }
                else if (_parentSegmentCount > 0)
                {
                    destination = WriteParentSegments(destination);
                    if (_segmentCount != 0)
                    {
                        destination = WriteSegmentsWithStartingSeparator(destination);
                    }
                }
                else if (_hasLeadingCurrentSegment)
                {
                    destination[0] = '.';
                    destination = destination.Slice(1);
                    if (_segmentCount != 0)
                    {
                        destination = WriteSegmentsWithStartingSeparator(destination);
                    }
                }
                else if (_segmentCount != 0)
                {
                    destination = WriteSegmentsWithoutStartingSeparator(destination);
                }

                if (_endsWithSeparator)
                {
                    destination[0] = '/';
                }
            }

            private readonly Span<char> WriteParentSegments(Span<char> destination)
            {
                destination[0] = '.';
                destination[1] = '.';
                destination = destination.Slice(2);
                for (int i = _parentSegmentCount - 2; i >= 0; --i)
                {
                    destination[0] = '/';
                    destination[1] = '.';
                    destination[2] = '.';
                    destination = destination.Slice(3);
                }

                return destination;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private readonly Span<char> CopySegment(Span<char> destination, (int Offset, int Length) segment)
            {
                _textSpan.Slice(segment.Offset, segment.Length).CopyTo(destination);
                return destination.Slice(segment.Length);
            }

            private readonly Span<char> WriteSegmentsWithStartingSeparator(Span<char> destination)
            {
                for (int segmentIndex = _segmentCount - 1; segmentIndex >= 0; --segmentIndex)
                {
                    destination[0] = '/';
                    destination = CopySegment(destination.Slice(1), _segmentSpan[segmentIndex]);
                }

                return destination;
            }

            private readonly Span<char> WriteSegmentsWithoutStartingSeparator(Span<char> destination)
            {
                destination = CopySegment(destination, _segmentSpan[_segmentCount - 1]);
                for (int segmentIndex = _segmentCount - 2; segmentIndex >= 0; --segmentIndex)
                {
                    destination[0] = '/';
                    destination = CopySegment(destination.Slice(1), _segmentSpan[segmentIndex]);
                }

                return destination;
            }
        }
    }
}
