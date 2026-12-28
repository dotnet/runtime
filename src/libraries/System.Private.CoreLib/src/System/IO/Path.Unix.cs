// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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

        private static ReadOnlySpan<char> TrimUnixSeparators(ReadOnlySpan<char> path, out bool startsWithSeparator, out bool endsWithSeparator)
        {
            int start = 0;
            while (start < path.Length && PathInternal.IsDirectorySeparator(path[start]))
            {
                ++start;
            }

            int end = path.Length;
            while (end > start && PathInternal.IsDirectorySeparator(path[end - 1]))
            {
                --end;
            }

            startsWithSeparator = start > 0;
            endsWithSeparator = end < path.Length;
            return path.Slice(start, end - start);
        }

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsCore(ReadOnlySpan<char> path, string? originalPath)
        {
            if (path.IsEmpty)
            {
                return string.Empty;
            }

            ReadOnlySpan<char> body = TrimUnixSeparators(path, out bool startsWithSeparator, out bool endsWithSeparator);
            Span<long> stackBuffer = stackalloc long[32];
            var info = new UnixRedundantSegmentsInfo(body, stackBuffer, startsWithSeparator, endsWithSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (originalPath is not null && answerLength >= originalPath.Length)
                {
                    return originalPath;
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
        private static bool TryRemoveRedundantSegmentsCore(ReadOnlySpan<char> path, Span<char> destination, out int charsWritten)
        {
            if (path.IsEmpty)
            {
                charsWritten = 0;
                return true;
            }

            ReadOnlySpan<char> body = TrimUnixSeparators(path, out bool startsWithSeparator, out bool endsWithSeparator);
            Span<long> stackBuffer = stackalloc long[32];
            var info = new UnixRedundantSegmentsInfo(body, stackBuffer, startsWithSeparator, endsWithSeparator);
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
            private RedundantSegmentBuffer _segments;
            private readonly bool _startsWithSeparator;
            private readonly bool _endsWithSeparator;
            private int _parentSegmentCount;
            private bool _hasLeadingCurrentSegment;
            private int _segmentCharCount;
            public readonly bool IsSlashOnly => _startsWithSeparator && _segments.Count == 0;

            public UnixRedundantSegmentsInfo(ReadOnlySpan<char> textSpan, Span<long> stackBuffer, bool startsWithSeparator, bool endsWithSeparator)
            {
                _textSpan = textSpan;
                _segments = new RedundantSegmentBuffer(stackBuffer);
                _startsWithSeparator = startsWithSeparator;
                _endsWithSeparator = endsWithSeparator;
                _parentSegmentCount = 0;
                _hasLeadingCurrentSegment = false;
            }

            public void Dispose() => _segments.Dispose();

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
                        if (!PathInternal.IsDirectorySeparator(c))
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
                            _hasLeadingCurrentSegment = false;
                            _segmentCharCount += _segments.AddOrUnite(textIndex + 1, mode, textIndex + 1 + mode);
                        }

                        mode = ModeSeparator;
                    }
                    else if (mode == ModeSeparator)
                    {
                        if (!PathInternal.IsDirectorySeparator(c))
                        {
                            mode = c == '.' ? ModeSingleDot : 1;
                        }
                    }
                    else if (mode == ModeSingleDot)
                    {
                        if (PathInternal.IsDirectorySeparator(c))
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
                        if (PathInternal.IsDirectorySeparator(c))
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
                        _hasLeadingCurrentSegment = false;
                        _segmentCharCount += _segments.AddOrUnite(0, mode, mode + 1);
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
                Debug.Assert(_segments.Count != 0 || segmentCharCount == 0);
                int sum = _segments.Count + segmentCharCount + (_endsWithSeparator ? 1 : 0);
                if (_startsWithSeparator)
                {
                    return _segments.Count == 0 ? 1 : sum;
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
                bool needSeparator = false;
                if (_startsWithSeparator)
                {
                    if (_segments.Count == 0)
                    {
                        destination[0] = '/';
                        return;
                    }

                    needSeparator = true;
                }
                else if (_parentSegmentCount > 0)
                {
                    destination[0] = '.';
                    destination[1] = '.';
                    destination = destination.Slice(2);
                    for (int i = 1; i < _parentSegmentCount; ++i)
                    {
                        destination[0] = '/';
                        destination[1] = '.';
                        destination[2] = '.';
                        destination = destination.Slice(3);
                    }

                    needSeparator = true;
                }
                else if (_hasLeadingCurrentSegment)
                {
                    destination[0] = '.';
                    destination = destination.Slice(1);
                    needSeparator = true;
                }

                if (_segments.Count != 0)
                {
                    if (needSeparator)
                    {
                        destination[0] = '/';
                        destination = destination.Slice(1);
                    }

                    destination = _segments.WriteTo(_textSpan, destination, '/');
                }

                if (_endsWithSeparator)
                {
                    destination[0] = '/';
                }
            }
        }
    }
}
