// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

            if (span.Length >= 16)
            {
                char[]? rental = null;
                Span<char> buffer = path.Length < 256
                    ? stackalloc char[256]
                    : (rental = ArrayPool<char>.Shared.Rent(path.Length + 1)).AsSpan(0, path.Length + 1);
                try
                {
                    int length = UnixRedundantSegmentsInfo.RemoveRedundantSegmentsUnixSimd32(span, startsWithSeparator, endsWithSeparator, buffer);
                    if (length == 1 && buffer[0] == '/')
                    {
                        return PathInternal.DirectorySeparatorCharAsString;
                    }

                    if (length == path.Length && buffer.Slice(0, length).SequenceEqual(path.AsSpan()))
                    {
                        return path;
                    }

                    string result = string.FastAllocateString(length);
                    buffer.Slice(0, length).CopyTo(new Span<char>(ref result.GetRawStringData(), length));
                    return result;
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

            int segmentCapacity = UnixRedundantSegmentsInfo.CalculateMaxSegmentCount(span.Length);
            Span<(int, int)> stackBuffer = stackalloc ValueTuple<int, int>[segmentCapacity < 32 ? segmentCapacity : 32];
            var info = new UnixRedundantSegmentsInfo(span, stackBuffer, startsWithSeparator, endsWithSeparator);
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
                info.Write(ref result.GetRawStringData());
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

            if (span.Length >= 16)
            {
                char[]? rental = null;
                Span<char> buffer = path.Length < 256
                    ? stackalloc char[256]
                    : (rental = ArrayPool<char>.Shared.Rent(path.Length + 1)).AsSpan(0, path.Length + 1);
                try
                {
                    int length = UnixRedundantSegmentsInfo.RemoveRedundantSegmentsUnixSimd32(span, startsWithSeparator, endsWithSeparator, buffer);
                    if (length == 1 && buffer[0] == '/')
                    {
                        return PathInternal.DirectorySeparatorCharAsString;
                    }

                    string result = string.FastAllocateString(length);
                    buffer.Slice(0, length).CopyTo(new Span<char>(ref result.GetRawStringData(), length));
                    return result;
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

            int segmentCapacity = UnixRedundantSegmentsInfo.CalculateMaxSegmentCount(span.Length);
            Span<(int, int)> stackBuffer = stackalloc ValueTuple<int, int>[segmentCapacity < 32 ? segmentCapacity : 32];
            var info = new UnixRedundantSegmentsInfo(span, stackBuffer, startsWithSeparator, endsWithSeparator);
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
                info.Write(ref result.GetRawStringData());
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

            if (span.Length >= 16)
            {
                bool useDestination = !path.Overlaps(destination) && destination.Length > path.Length;
                char[]? rental = null;
                Span<char> buffer = useDestination
                    ? destination.Slice(0, path.Length + 1)
                    : path.Length < 256
                        ? stackalloc char[256]
                        : (rental = ArrayPool<char>.Shared.Rent(path.Length + 1)).AsSpan(0, path.Length + 1);
                try
                {
                    int length = UnixRedundantSegmentsInfo.RemoveRedundantSegmentsUnixSimd32(span, startsWithSeparator, endsWithSeparator, buffer);
                    if (useDestination)
                    {
                        charsWritten = length;
                        return true;
                    }

                    if (length > destination.Length)
                    {
                        charsWritten = 0;
                        return false;
                    }

                    buffer.Slice(0, length).CopyTo(destination);
                    charsWritten = length;
                    return true;
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

            int segmentCapacity = UnixRedundantSegmentsInfo.CalculateMaxSegmentCount(span.Length);
            Span<(int, int)> stackBuffer = stackalloc ValueTuple<int, int>[segmentCapacity < 32 ? segmentCapacity : 32];
            var info = new UnixRedundantSegmentsInfo(span, stackBuffer, startsWithSeparator, endsWithSeparator);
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
                        info.Write(ref MemoryMarshal.GetReference(temp));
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
                    info.Write(ref MemoryMarshal.GetReference(destination));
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
            private bool _useEachFallback;
            private int _segmentCharCount;
            private int _textIndex;
            private int _remainingLength;
            private readonly ref (int Offset, int Length) LastSegment => ref _segmentSpan[_segmentCount - 1];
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

            // a/./a
            public static int CalculateMaxSegmentCount(int charCount) => (charCount + 2) / 3;

            public int Initialize()
            {
                int answerLength;
                if (_textSpan.IsEmpty)
                {
                    return CalculateLength(0);
                }
                else if (_textSpan.Length < 16)
                {
                    return InitializeEach();
                }
                else if (_textSpan.Length <= 32)
                {
                    answerLength = InitializeSimdLTE32();
                }
                else
                {
                    answerLength = InitializeSimdGT32();
                }

                if (_useEachFallback)
                {
                    // A continuing segment contained a '.'/'..' segment or
                    // duplicate separators across a batch boundary, which the
                    // SIMD continuation handling cannot assemble correctly.
                    // Restart from scratch with the per-character scan (any
                    // rented segment storage is reused).
                    _segmentCount = 0;
                    _parentSegmentCount = 0;
                    _hasLeadingCurrentSegment = false;
                    _useEachFallback = false;
                    return InitializeEach();
                }

                return answerLength;
            }

            public int InitializeEach()
            {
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
                ref char textRef = ref MemoryMarshal.GetReference(_textSpan);
                for (int textIndex = _textSpan.Length - 1; textIndex >= 0; --textIndex)
                {
                    char c = Unsafe.Add(ref textRef, textIndex);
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

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void CalculateDotAndDuplicateMasks(
                uint separatorCurrent, uint separatorPrev,
                uint dotCurrent, uint dotPrev,
                uint separatorWall,
                out uint current, out uint parent, out uint separatorDuplicate)
            {
                const int BitCount = 32;
                const int BitMask = BitCount - 1;
                current = dotCurrent & ((separatorCurrent << 1) | (separatorPrev >>> BitMask)) & separatorWall;
                parent = dotCurrent & ((dotCurrent << 1) | (dotPrev >>> BitMask)) & ((separatorCurrent << 2) | (separatorPrev >>> (BitCount - 2))) & separatorWall;
                separatorDuplicate = separatorCurrent & separatorWall;
            }

            private int InitializeSimdLTE32()
            {
                const uint OneBit = 1u;
                uint dot;
                uint separator = _textSpan.Length == 32
                    ? BitScanUnix(_textSpan, out dot)
                    : BitScanUnix(_textSpan, out dot, _textSpan.Length);

                uint separatorWall = CalculateSeparatorWall(separator, _textSpan.Length - 1);
                uint current = dot & ((separator << 1) | OneBit) & separatorWall;
                uint parent = dot & (dot << 1) & ((separator << 2) | (OneBit << 1)) & separatorWall;
                uint separatorDuplicate = separator & separatorWall;
                if (((current | parent | separatorDuplicate) | (separator & 1u)) == 0)
                {
                    AddSegment(0, _textSpan.Length);
                    return _textSpan.Length + (_startsWithSeparator ? 1 : 0) + (_endsWithSeparator ? 1 : 0);
                }

                _segmentCharCount = 0;
                _textIndex = _textSpan.Length - 1;
                int continueLength = ProcessLoop(0, separator, separatorDuplicate, current, parent, 0);
                if (_useEachFallback)
                {
                    return 0;
                }

                if (continueLength > 0)
                {
                    _segmentCharCount = ProcessLastContinuation(_segmentCharCount, continueLength);
                }

                return CalculateLength(_segmentCharCount);
            }

            private int InitializeSimdGT32()
            {
                const int BitShift = 5;
                const int BitCount = 1 << BitShift;
                Debug.Assert(_textSpan.Length >= BitCount + 1);
                const int BitMask = BitCount - 1;
                const uint OneBit = 1u;

                ref ushort sourceRef = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(_textSpan));
                _segmentCharCount = 0;
                _textIndex = _textSpan.Length - 1;
                int batchCount = (_textSpan.Length + BitMask) >>> BitShift;
                int batchIndex = batchCount - 2;

                uint dotCurrent;
                uint separatorCurrent = (_textSpan.Length & BitMask) == default
                    ? BitScanUnix(ref Unsafe.Add(ref sourceRef, batchIndex * BitCount + BitCount), out dotCurrent)
                    : BitScanUnix(ref Unsafe.Add(ref sourceRef, batchIndex * BitCount + BitCount), out dotCurrent, _textSpan.Length & BitMask);

                uint separatorPrev = BitScanUnix(ref Unsafe.Add(ref sourceRef, batchIndex * BitCount), out uint dotPrev);
                uint separatorWall = CalculateSeparatorWall(separatorCurrent, _textSpan.Length - 1);
                CalculateDotAndDuplicateMasks(separatorCurrent, separatorPrev, dotCurrent, dotPrev, separatorWall, out uint current, out uint parent, out uint separatorDuplicate);
                int continueLength = ProcessLoop(0, separatorCurrent, separatorDuplicate, current, parent, batchIndex + 1);
                if (_useEachFallback)
                {
                    return 0;
                }

                while (--batchIndex >= 0)
                {
                    separatorWall = (separatorCurrent << BitMask) | (separatorPrev >>> 1);
                    separatorCurrent = separatorPrev;
                    dotCurrent = dotPrev;
                    separatorPrev = BitScanUnix(ref Unsafe.Add(ref sourceRef, batchIndex * BitCount), out dotPrev);
                    CalculateDotAndDuplicateMasks(separatorCurrent, separatorPrev, dotCurrent, dotPrev, separatorWall, out current, out parent, out separatorDuplicate);
                    continueLength = ProcessLoop(continueLength, separatorCurrent, separatorDuplicate, current, parent, batchIndex + 1);
                    if (_useEachFallback)
                    {
                        return 0;
                    }
                }

                separatorWall = (separatorCurrent << BitMask) | (separatorPrev >>> 1);
                current = dotPrev & ((separatorPrev << 1) | OneBit) & separatorWall;
                parent = dotPrev & (dotPrev << 1) & ((separatorPrev << 2) | (OneBit << 1)) & separatorWall;
                separatorDuplicate = separatorPrev & separatorWall;
                continueLength = ProcessLoop(continueLength, separatorPrev, separatorDuplicate, current, parent, 0);
                if (_useEachFallback)
                {
                    return 0;
                }

                if (continueLength > 0)
                {
                    _segmentCharCount = ProcessLastContinuation(_segmentCharCount, continueLength);
                }

                return CalculateLength(_segmentCharCount);
            }

            private int ProcessLastContinuation(int segmentCharCount, int length)
            {
                if (_parentSegmentCount > 0)
                {
                    --_parentSegmentCount;
                    return segmentCharCount;
                }

                return segmentCharCount + AddOrUniteSegment(0, length, length + 1);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private bool TryProcessContinuation(
                int continueLength,
                uint separator,
                uint separatorDuplicate,
                uint current,
                uint parent,
                int loopLowerLimit,
                int loopUpperLimit)
            {
                int nextSeparatorIndex, length;
                if (GetBit(separator, _textIndex))
                {
                    nextSeparatorIndex = _textIndex;
                    length = continueLength;
                }
                else
                {
                    uint maskedSeparators = ZeroHighBits(separator, _textIndex);
                    nextSeparatorIndex = loopUpperLimit - 1 - BitOperations.LeadingZeroCount(maskedSeparators);
                    length = _textIndex - nextSeparatorIndex + continueLength;
                }

                int boundaryLocal = nextSeparatorIndex & 31;
                uint portionMask = nextSeparatorIndex < loopLowerLimit
                    ? ~0u
                    : boundaryLocal == 31 ? 0u : (~0u << (boundaryLocal + 1));
                uint markers = (current | parent) & portionMask;
                if (markers != 0)
                {
                    int markerLocal = 31 - BitOperations.LeadingZeroCount(markers);
                    int markerPos = loopLowerLimit + markerLocal;
                    bool isParent = GetBit(parent, markerPos);
                    int markerSep = markerPos + 1;
                    int segStart = markerSep + 1;
                    int segLength = _textIndex + continueLength + 1 - segStart;
                    if (markerSep < loopUpperLimit && GetBit(separatorDuplicate, markerSep))
                    {
                        ++segStart;
                        --segLength;
                    }

                    int markerSepLocal = markerSep & 31;
                    uint aboveMarkerMask = markerSep >= loopUpperLimit || markerSepLocal == 31
                        ? 0u
                        : (~0u << (markerSepLocal + 1));
                    if (_parentSegmentCount == 0 && segLength > 0 && (separatorDuplicate & aboveMarkerMask) != 0)
                    {
                        _useEachFallback = true;
                        _remainingLength = 0;
                        return true;
                    }

                    if (_parentSegmentCount > 0)
                    {
                        if (segLength > 0)
                        {
                            --_parentSegmentCount;
                        }
                    }
                    else if (segLength > 0)
                    {
                        _hasLeadingCurrentSegment = false;
                        if (_segmentCount == 0)
                        {
                            AddSegment(segStart, _segmentCharCount = segLength);
                        }
                        else
                        {
                            ref (int Offset, int Length) oldPair = ref LastSegment;
                            int diff = oldPair.Offset - segStart - segLength;
                            switch (diff)
                            {
                                case 0:
                                case 1:
                                    oldPair.Offset = segStart;
                                    oldPair.Length += (segLength += diff);
                                    break;
                                default:
                                    AddSegment(segStart, segLength);
                                    break;
                            }

                            _segmentCharCount += segLength;
                        }
                    }

                    if (isParent)
                    {
                        ++_parentSegmentCount;
                        _textIndex = markerPos - 3;
                    }
                    else
                    {
                        _hasLeadingCurrentSegment = _parentSegmentCount == 0;
                        _textIndex = markerPos - 2;
                    }

                    if (_textIndex >= loopLowerLimit)
                    {
                        _remainingLength = 0;
                        return false;
                    }

                    _remainingLength = _textIndex - loopLowerLimit + 1;
                    if (_remainingLength < 0)
                    {
                        _remainingLength = 0;
                    }

                    _textIndex = loopLowerLimit - 1;
                    return true;
                }

                if ((separatorDuplicate & portionMask) != 0 && _parentSegmentCount == 0)
                {
                    _useEachFallback = true;
                    _remainingLength = 0;
                    return true;
                }

                if (nextSeparatorIndex < loopLowerLimit)
                {
                    _textIndex = nextSeparatorIndex;
                    Debug.Assert(length >= 0);
                    _remainingLength = length;
                    return true;
                }

                int segmentStart = nextSeparatorIndex + 1;
                if (GetBit(separatorDuplicate, nextSeparatorIndex))
                {
                    ++segmentStart;
                    --length;
                }

                if (_parentSegmentCount > 0)
                {
                    --_parentSegmentCount;
                }
                else if (length > 0)
                {
                    _hasLeadingCurrentSegment = false;
                    if (_segmentCount == 0)
                    {
                        AddSegment(segmentStart, _segmentCharCount = length);
                    }
                    else
                    {
                        ref (int Offset, int Length) oldPair = ref LastSegment;
                        int diff = oldPair.Offset - segmentStart - length;
                        switch (diff)
                        {
                            case 0:
                            case 1:
                                oldPair.Offset = segmentStart;
                                oldPair.Length += (length += diff);
                                break;
                            default:
                                AddSegment(segmentStart, length);
                                break;
                        }

                        _segmentCharCount += length;
                    }
                }

                _textIndex = nextSeparatorIndex - 1;
                _remainingLength = 0;
                return _textIndex < loopLowerLimit;
            }

            private int ProcessLoop(int continueLength, uint separator, uint separatorDuplicate, uint current, uint parent, int batchIndex)
            {
                const int BitCount = 32, BitMask = BitCount - 1;
                int loopLowerLimit = batchIndex * BitCount;
                int loopUpperLimit = loopLowerLimit + BitCount;
                int nextSeparatorIndex, length;

                if (continueLength > 0)
                {
                    if (TryProcessContinuation(continueLength, separator, separatorDuplicate, current, parent, loopLowerLimit, loopUpperLimit))
                    {
                        return _remainingLength;
                    }
                }
                else
                {
                    Debug.Assert(continueLength == 0);
                }

                do
                {
                    if ((_textIndex & BitMask) != BitMask)
                    {
                        int clearStartIndex = _textIndex + 1;
                        separator = ZeroHighBits(separator, clearStartIndex);
                        separatorDuplicate = ZeroHighBits(separatorDuplicate, clearStartIndex);
                        parent = ZeroHighBits(parent, clearStartIndex);
                        current = ZeroHighBits(current, clearStartIndex);
                    }

                    uint any = parent | current | separatorDuplicate;
                    if (any == 0)
                    {
                        if (_parentSegmentCount == 0)
                        {
                            continueLength = (_textIndex & BitMask) + 1;
                            _textIndex = loopLowerLimit - 1;
                            Debug.Assert(continueLength >= 0);
                            return continueLength;
                        }
                        else
                        {
                            _parentSegmentCount -= BitOperations.PopCount(ZeroHighBits(separator, _textIndex));
                            if (_parentSegmentCount >= 0)
                            {
                                _textIndex = loopLowerLimit - 1;
                                return BitOperations.TrailingZeroCount(separator);
                            }
                            else
                            {
                                uint tempSeparator = separator;
                                for (; _parentSegmentCount < 0; ++_parentSegmentCount, tempSeparator = ResetLowestSetBit(tempSeparator))
                                {
                                }

                                _textIndex = loopLowerLimit - 1;
                                return BitOperations.TrailingZeroCount(tempSeparator);
                            }
                        }
                    }
                    else if (GetBit(any, _textIndex))
                    {
                        if (GetBit(separatorDuplicate, _textIndex))
                        {
                            uint temp = ZeroHighBits(~separatorDuplicate, _textIndex);
                            _textIndex = loopUpperLimit - 1 - BitOperations.LeadingZeroCount(temp);
                        }
                        else if (GetBit(parent, _textIndex))
                        {
                            ++_parentSegmentCount;
                            _textIndex -= 3;
                        }
                        else
                        {
                            Debug.Assert(GetBit(current, _textIndex));
                            _hasLeadingCurrentSegment = _parentSegmentCount == 0;
                            _textIndex -= 2;
                        }

                        continue;
                    }
                    else if (_parentSegmentCount > 0)
                    {
                        uint temp = ZeroHighBits(separator, _textIndex);
                        nextSeparatorIndex = loopUpperLimit - 1 - BitOperations.LeadingZeroCount(temp);
                        length = _textIndex - nextSeparatorIndex;
                        if (nextSeparatorIndex >= loopLowerLimit)
                        {
                            --_parentSegmentCount;
                            _textIndex = nextSeparatorIndex - 1;
                            continue;
                        }
                    }
                    else
                    {
                        uint temp = ZeroHighBits(any, _textIndex);
                        nextSeparatorIndex = loopUpperLimit - BitOperations.LeadingZeroCount(temp);
                        length = _textIndex - nextSeparatorIndex;
                        if (nextSeparatorIndex >= loopLowerLimit)
                        {
                            _segmentCharCount += AddOrUniteSegment(nextSeparatorIndex + 1, length, _textIndex + 2);
                            _textIndex = nextSeparatorIndex - 1;
                            continue;
                        }
                    }

                    _textIndex = nextSeparatorIndex;
                    Debug.Assert(length >= 0);
                    return length;
                }
                while (_textIndex >= loopLowerLimit);
                return 0;
            }

            public readonly void Write(ref char destination)
            {
                nuint destinationOffset = default;
                if (_startsWithSeparator)
                {
                    if (_segmentCount == 0)
                    {
                        destination = '/';
                        return;
                    }

                    destinationOffset = WriteSegmentsWithStartingSeparator(ref destination);
                }
                else if (_parentSegmentCount > 0)
                {
                    destinationOffset = WriteParentSegments(ref destination);
                    if (_segmentCount != 0)
                    {
                        destinationOffset += WriteSegmentsWithStartingSeparator(ref Unsafe.Add(ref destination, destinationOffset));
                    }
                }
                else if (_hasLeadingCurrentSegment)
                {
                    destination = '.';
                    if (_segmentCount == 0)
                    {
                        destinationOffset = 1;
                    }
                    else
                    {
                        destinationOffset = WriteSegmentsWithStartingSeparator(ref Unsafe.Add(ref destination, 1)) + 1;
                    }
                }
                else if (_segmentCount != 0)
                {
                    destinationOffset = WriteSegmentsWithoutStartingSeparator(ref destination);
                }

                if (_endsWithSeparator)
                {
                    Unsafe.Add(ref destination, destinationOffset) = '/';
                }
            }

            private readonly nuint WriteParentSegments(ref char destination)
            {
                Unsafe.Add(ref destination, 1) = destination = '.';
                for (int i = _parentSegmentCount - 2, offset = 2; i >= 0; --i, offset += 3)
                {
                    Unsafe.Add(ref destination, offset + 2) = '.';
                    Unsafe.Add(ref destination, offset + 1) = '.';
                    Unsafe.Add(ref destination, offset) = '/';
                }

                return (nuint)(_parentSegmentCount * 3 - 1);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static nuint Copy(ref char destination, ref char source, ref (int Offset, int Length) segment)
            {
                Buffer.Memmove(ref destination, ref Unsafe.Add(ref source, segment.Offset), (nuint)segment.Length);
                return (nuint)segment.Length;
            }

            private readonly nuint WriteSegmentsWithStartingSeparator(ref char destination)
            {
                nuint destinationOffset = 0;
                ref (int Offset, int Length) segmentRef = ref MemoryMarshal.GetReference(_segmentSpan);
                ref char sourceRef = ref MemoryMarshal.GetReference(_textSpan);
                for (int segmentIndex = _segmentCount - 1; segmentIndex >= 0; --segmentIndex)
                {
                    Unsafe.Add(ref destination, destinationOffset) = '/';
                    destinationOffset += Copy(ref Unsafe.Add(ref destination, destinationOffset + 1), ref sourceRef, ref Unsafe.Add(ref segmentRef, segmentIndex)) + 1;
                }

                return destinationOffset;
            }

            private readonly nuint WriteSegmentsWithoutStartingSeparator(ref char destination)
            {
                ref char sourceRef = ref MemoryMarshal.GetReference(_textSpan);
                ref (int Offset, int Length) segmentRef = ref MemoryMarshal.GetReference(_segmentSpan);
                int segmentIndex = _segmentCount - 1;
                nuint destinationOffset = Copy(ref destination, ref sourceRef, ref Unsafe.Add(ref segmentRef, segmentIndex));
                for (segmentIndex = _segmentCount - 2; segmentIndex >= 0; --segmentIndex)
                {
                    Unsafe.Add(ref destination, destinationOffset) = '/';
                    destinationOffset += Copy(ref Unsafe.Add(ref destination, destinationOffset + 1), ref sourceRef, ref Unsafe.Add(ref segmentRef, segmentIndex)) + 1;
                }

                return destinationOffset;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool GetBit(uint array, int bitOffset) => ((array >>> bitOffset) & 1u) != default;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool GetBit(ulong array, int bitOffset) => ((array >>> bitOffset) & 1ul) != default;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint CalculateSeparatorWall(uint separator, int length) => (separator >>> 1) | ((uint.MaxValue >>> length) << length);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint ZeroHighBits(uint value, int index)
            {
                if (Bmi2.IsSupported)
                {
                    return Bmi2.ZeroHighBits(value, (uint)(index & 31));
                }

                return value & (~(uint.MaxValue << index));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint ResetLowestSetBit(uint value)
            {
                if (Bmi1.IsSupported)
                {
                    return Bmi1.ResetLowestSetBit(value);
                }

                return value & (value - 1);
            }

            /// <summary>
            /// Scans text backward in 32-character batches and writes the
            /// result backward into buffer, then moves it to the front of
            /// buffer and returns its length. Every redundant segment
            /// (empty, "." or "..") is represented by the separator that
            /// precedes it, so only those separators have to be visited and
            /// everything between two of them is copied as one run. While
            /// ".." segments are pending every separator is visited, because
            /// each normal segment cancels one of them.
            /// </summary>
            public static int RemoveRedundantSegmentsUnixSimd32(ReadOnlySpan<char> text, bool startsWithSeparator, bool endsWithSeparator, Span<char> buffer)
            {
                const int BitCount = 32;
                int textLength = text.Length;
                Debug.Assert(textLength > 0 && text[0] != '/');
                ref ushort textRef = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(text));
                int batchOffset = (textLength - 1) & -BitCount;
                int batchLength = textLength - batchOffset;
                uint separator, dot;
                if (batchLength == BitCount)
                {
                    separator = BitScanUnix(ref Unsafe.Add(ref textRef, batchOffset), out dot);
                }
                else if (batchOffset != 0)
                {
                    separator = BitScanUnix(ref Unsafe.Add(ref textRef, textLength - BitCount), out dot) >>> (BitCount - batchLength);
                    dot >>>= BitCount - batchLength;
                }
                else
                {
                    separator = BitScanUnix(ref textRef, out dot, batchLength);
                }

                ulong separators = separator | (1ul << batchLength);
                ulong dots = dot;

                uint redundant;
                while ((redundant = CalculateRedundant(separators, dots)) == 0 && batchOffset != 0)
                {
                    batchOffset -= BitCount;
                    separator = BitScanUnix(ref Unsafe.Add(ref textRef, batchOffset), out dot);
                    separators = (separators << BitCount) | separator;
                    dots = (dots << BitCount) | dot;
                }

                int firstLength = 0;
                if (textRef == '.')
                {
                    if (textLength == 1 || Unsafe.Add(ref textRef, 1) == '/')
                    {
                        firstLength = 1;
                    }
                    else if (Unsafe.Add(ref textRef, 1) == '.' && (textLength == 2 || Unsafe.Add(ref textRef, 2) == '/'))
                    {
                        firstLength = 2;
                    }
                }

                int bufferLength = buffer.Length;
                ref ushort bufferRef = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(buffer));
                int head = bufferLength;
                if (endsWithSeparator)
                {
                    Unsafe.Add(ref bufferRef, --head) = '/';
                }

                int bodyEnd = head;
                int runEnd = textLength;
                int parentCount = 0;
                bool hasLeadingCurrent = false;
                while (true)
                {
                    uint remaining = separator;
                    while (true)
                    {
                        uint candidates = parentCount == 0 ? remaining & redundant : remaining;
                        if (candidates == 0)
                        {
                            break;
                        }

                        int index = BitOperations.Log2(candidates);
                        int position = batchOffset + index;
                        remaining = ZeroHighBits(remaining, index);
                        if (!GetBit(redundant, index))
                        {
                            --parentCount;
                            runEnd = position;
                            continue;
                        }

                        int redundantLength = GetBit(separators, index + 1) ? 0 : GetBit(separators, index + 2) ? 1 : 2;
                        int runStart = position + redundantLength + 2;
                        if (runStart < runEnd)
                        {
                            Debug.Assert(parentCount == 0);
                            head = PrependRun(ref bufferRef, head, ref textRef, runStart, runEnd - runStart);
                            hasLeadingCurrent = false;
                        }

                        runEnd = position;
                        if (redundantLength == 1)
                        {
                            hasLeadingCurrent = parentCount == 0;
                        }
                        else if (redundantLength == 2)
                        {
                            ++parentCount;
                        }
                    }

                    if (batchOffset == 0)
                    {
                        break;
                    }

                    batchOffset -= BitCount;
                    separator = BitScanUnix(ref Unsafe.Add(ref textRef, batchOffset), out dot);
                    separators = (separators << BitCount) | separator;
                    dots = (dots << BitCount) | dot;
                    redundant = CalculateRedundant(separators, dots);
                }

                if (firstLength == 0 && parentCount > 0)
                {
                    --parentCount;
                }
                else
                {
                    int runStart = firstLength == 0 ? 0 : firstLength + 1;
                    if (runStart < runEnd)
                    {
                        head = PrependRun(ref bufferRef, head, ref textRef, runStart, runEnd - runStart);
                        hasLeadingCurrent = false;
                    }

                    if (firstLength == 1)
                    {
                        hasLeadingCurrent = parentCount == 0;
                    }
                    else if (firstLength == 2)
                    {
                        ++parentCount;
                    }
                }

                if (startsWithSeparator)
                {
                    if (head == bodyEnd)
                    {
                        head = bufferLength - 1;
                        Unsafe.Add(ref bufferRef, head) = '/';
                    }
                }
                else if (parentCount > 0)
                {
                    head -= 2;
                    Unsafe.Add(ref bufferRef, head) = '.';
                    Unsafe.Add(ref bufferRef, head + 1) = '.';
                    while (--parentCount > 0)
                    {
                        head -= 3;
                        Unsafe.Add(ref bufferRef, head) = '.';
                        Unsafe.Add(ref bufferRef, head + 1) = '.';
                        Unsafe.Add(ref bufferRef, head + 2) = '/';
                    }
                }
                else if (hasLeadingCurrent)
                {
                    Unsafe.Add(ref bufferRef, --head) = '.';
                }
                else
                {
                    head = head == bodyEnd ? bufferLength : head + 1;
                }

                int length = bufferLength - head;
                Debug.Assert(head >= 0 && length <= bufferLength);
                buffer.Slice(head, length).CopyTo(buffer);
                return length;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint CalculateRedundant(ulong separators, ulong dots)
            {
                return (uint)(separators & ((separators >>> 1) | ((dots >>> 1) & ((separators >>> 2) | ((dots >>> 2) & (separators >>> 3))))));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int PrependRun(ref ushort buffer, int head, ref ushort text, int runStart, int length)
            {
                head -= length;
                CopyRun(ref Unsafe.Add(ref buffer, head), ref Unsafe.Add(ref text, runStart), (nuint)length);
                Unsafe.Add(ref buffer, --head) = '/';
                return head;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void CopyRun(ref ushort destination, ref ushort source, nuint length)
            {
                if (length > 16)
                {
                    Unsafe.CopyBlockUnaligned(ref Unsafe.As<ushort, byte>(ref destination), ref Unsafe.As<ushort, byte>(ref source), (uint)length << 1);
                }
                else if (length >= 8)
                {
                    var first = Vector128.LoadUnsafe(ref source);
                    var last = Vector128.LoadUnsafe(ref source, length - 8);
                    first.StoreUnsafe(ref destination);
                    last.StoreUnsafe(ref destination, length - 8);
                }
                else if (length >= 4)
                {
                    var first = Vector64.LoadUnsafe(ref source);
                    var last = Vector64.LoadUnsafe(ref source, length - 4);
                    first.StoreUnsafe(ref destination);
                    last.StoreUnsafe(ref destination, length - 4);
                }
                else
                {
                    for (nuint i = 0; i < length; ++i)
                    {
                        Unsafe.Add(ref destination, i) = Unsafe.Add(ref source, i);
                    }
                }
            }

            private static uint BitScanUnix(ReadOnlySpan<char> source, out uint dot)
            {
                Debug.Assert(source.Length >= 32);
                return BitScanUnix(ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source)), out dot);
            }

            private static uint BitScanUnix(ReadOnlySpan<char> source, out uint dot, int length)
            {
                Debug.Assert(source.Length >= length);
                Debug.Assert((uint)(length - 1) < 31u);
                return BitScanUnix(ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source)), out dot, length);
            }

            private static uint BitScanUnix(ref ushort source, out uint dot)
            {
                if (Avx512BW.IsSupported)
                {
                    Vector512<ushort> v = Vector512.LoadUnsafe(ref source);
                    dot = (uint)Avx512BW.MoveMask(Vector512.Equals(v, Vector512.Create((ushort)'.')));
                    return (uint)Avx512BW.MoveMask(Vector512.Equals(v, Vector512.Create((ushort)'/')));
                }
                else if (Vector256.IsHardwareAccelerated)
                {
                    Vector256<ushort> v0 = Vector256.LoadUnsafe(ref source);
                    Vector256<ushort> v1 = Vector256.LoadUnsafe(ref source, 16);
                    Vector256<ushort> d = Vector256.Create((ushort)'.');
                    dot = Vector256.Narrow(Vector256.Equals(v0, d), Vector256.Equals(v1, d)).ExtractMostSignificantBits();
                    Vector256<ushort> s = Vector256.Create((ushort)'/');
                    return Vector256.Narrow(Vector256.Equals(v0, s), Vector256.Equals(v1, s)).ExtractMostSignificantBits();
                }
                else if (Vector128.IsHardwareAccelerated)
                {
                    Vector128<ushort> v0 = Vector128.LoadUnsafe(ref source);
                    Vector128<ushort> v1 = Vector128.LoadUnsafe(ref source, 8);
                    Vector128<ushort> v2 = Vector128.LoadUnsafe(ref source, 16);
                    Vector128<ushort> v3 = Vector128.LoadUnsafe(ref source, 24);
                    Vector128<ushort> d = Vector128.Create((ushort)'.');
                    uint d0 = Vector128.Narrow(Vector128.Equals(v0, d), Vector128.Equals(v1, d)).ExtractMostSignificantBits();
                    uint d1 = Vector128.Narrow(Vector128.Equals(v2, d), Vector128.Equals(v3, d)).ExtractMostSignificantBits();
                    dot = d0 | (d1 << 16);
                    Vector128<ushort> s = Vector128.Create((ushort)'/');
                    uint s0 = Vector128.Narrow(Vector128.Equals(v0, s), Vector128.Equals(v1, s)).ExtractMostSignificantBits();
                    uint s1 = Vector128.Narrow(Vector128.Equals(v2, s), Vector128.Equals(v3, s)).ExtractMostSignificantBits();
                    return s0 | (s1 << 16);
                }
                else
                {
                    uint separator = 0, dotMask = 0;
                    for (int i = 0; i < 32; ++i)
                    {
                        switch (Unsafe.Add(ref source, i))
                        {
                            case '.':
                                dotMask |= 1u << i;
                                break;
                            case '/':
                                separator |= 1u << i;
                                break;
                        }
                    }

                    dot = dotMask;
                    return separator;
                }
            }

            private static uint BitScanUnix(ref ushort source, out uint dot, int length)
            {
                Debug.Assert((uint)(length - 1) < 31u);
                uint separator = 0, dotMask = 0;
                int i = 0;
                if (Vector256.IsHardwareAccelerated && length >= Vector256<ushort>.Count)
                {
                    int tail = length - Vector256<ushort>.Count;
                    ScanVector256Unix(ref source, 0, out uint headSeparator, out uint headDot);
                    if (tail == 0)
                    {
                        dot = headDot;
                        return headSeparator;
                    }

                    ScanVector256Unix(ref source, (nuint)tail, out uint tailSeparator, out uint tailDot);
                    dot = headDot | (tailDot << tail);
                    return headSeparator | (tailSeparator << tail);
                }

                if (Vector128.IsHardwareAccelerated && length >= Vector128<ushort>.Count)
                {
                    if (length <= 2 * Vector128<ushort>.Count)
                    {
                        int tail = length - Vector128<ushort>.Count;
                        ScanVector128Unix(ref source, 0, out uint headSeparator, out uint headDot);
                        if (tail == 0)
                        {
                            dot = headDot;
                            return headSeparator;
                        }

                        ScanVector128Unix(ref source, (nuint)tail, out uint tailSeparator, out uint tailDot);
                        dot = headDot | (tailDot << tail);
                        return headSeparator | (tailSeparator << tail);
                    }

                    for (; i + Vector128<ushort>.Count < length; i += Vector128<ushort>.Count)
                    {
                        ScanVector128Unix(ref source, (nuint)i, out uint chunkSeparator, out uint chunkDot);
                        separator |= chunkSeparator << i;
                        dotMask |= chunkDot << i;
                    }

                    {
                        int offset = length - Vector128<ushort>.Count;
                        ScanVector128Unix(ref source, (nuint)offset, out uint chunkSeparator, out uint chunkDot);
                        dot = dotMask | (chunkDot << offset);
                        return separator | (chunkSeparator << offset);
                    }
                }

                for (; i < length; ++i)
                {
                    switch (Unsafe.Add(ref source, i))
                    {
                        case '/':
                            separator |= 1u << i;
                            break;
                        case '.':
                            dotMask |= 1u << i;
                            break;
                    }
                }

                dot = dotMask;
                return separator;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void ScanVector128Unix(ref ushort source, nuint offset, out uint separator, out uint dot)
            {
                Vector128<ushort> v = Vector128.LoadUnsafe(ref source, offset);
                uint compound = Vector128.Narrow(
                    Vector128.Equals(v, Vector128.Create((ushort)'/')),
                    Vector128.Equals(v, Vector128.Create((ushort)'.'))).ExtractMostSignificantBits();
                separator = (byte)compound;
                dot = compound >>> 8;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void ScanVector256Unix(ref ushort source, nuint offset, out uint separator, out uint dot)
            {
                Vector256<ushort> v = Vector256.LoadUnsafe(ref source, offset);
                uint compound = Vector256.Narrow(
                    Vector256.Equals(v, Vector256.Create((ushort)'/')),
                    Vector256.Equals(v, Vector256.Create((ushort)'.'))).ExtractMostSignificantBits();
                separator = compound & 0xFFFFu;
                dot = compound >>> 16;
            }
        }
    }
}
