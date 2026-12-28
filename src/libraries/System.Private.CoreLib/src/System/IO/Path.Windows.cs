// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace System.IO
{
    public static unsafe partial class Path
    {
        private static volatile delegate* unmanaged<int, char*, uint> s_GetTempPathWFunc;

        public static char[] GetInvalidFileNameChars() =>
        [
            '\"', '<', '>', '|', '\0',
            (char)1, (char)2, (char)3, (char)4, (char)5, (char)6, (char)7, (char)8, (char)9, (char)10,
            (char)11, (char)12, (char)13, (char)14, (char)15, (char)16, (char)17, (char)18, (char)19, (char)20,
            (char)21, (char)22, (char)23, (char)24, (char)25, (char)26, (char)27, (char)28, (char)29, (char)30,
            (char)31, ':', '*', '?', '\\', '/'
        ];

        public static char[] GetInvalidPathChars() =>
        [
            '|', '\0',
            (char)1, (char)2, (char)3, (char)4, (char)5, (char)6, (char)7, (char)8, (char)9, (char)10,
            (char)11, (char)12, (char)13, (char)14, (char)15, (char)16, (char)17, (char)18, (char)19, (char)20,
            (char)21, (char)22, (char)23, (char)24, (char)25, (char)26, (char)27, (char)28, (char)29, (char)30,
            (char)31
        ];

        private static bool ExistsCore(string fullPath, out bool isDirectory)
        {
            Interop.Kernel32.WIN32_FILE_ATTRIBUTE_DATA data = default;
            int errorCode = FileSystem.FillAttributeInfo(fullPath, ref data, returnErrorOnNotFound: true);
            bool result = (errorCode == Interop.Errors.ERROR_SUCCESS) && (data.dwFileAttributes != -1);
            isDirectory = result && (data.dwFileAttributes & Interop.Kernel32.FileAttributes.FILE_ATTRIBUTE_DIRECTORY) != 0;

            return result;
        }

        // Expands the given path to a fully qualified path.
        public static string GetFullPath(string path)
        {
            ArgumentNullException.ThrowIfNull(path);

            // If the path would normalize to string empty, we'll consider it empty
            if (PathInternal.IsEffectivelyEmpty(path.AsSpan()))
                throw new ArgumentException(SR.Arg_PathEmpty, nameof(path));

            // Embedded null characters are the only invalid character case we truly care about.
            // This is because the nulls will signal the end of the string to Win32 and therefore have
            // unpredictable results.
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

            if (PathInternal.IsEffectivelyEmpty(path.AsSpan()))
                return basePath;

            int length = path.Length;
            string combinedPath;
            if (length >= 1 && PathInternal.IsDirectorySeparator(path[0]))
            {
                // Path is current drive rooted i.e. starts with \:
                // "\Foo" and "C:\Bar" => "C:\Foo"
                // "\Foo" and "\\?\C:\Bar" => "\\?\C:\Foo"
                combinedPath = Join(GetPathRoot(basePath.AsSpan()), path.AsSpan(1)); // Cut the separator to ensure we don't end up with two separators when joining with the root.
            }
            else if (length >= 2 && PathInternal.IsValidDriveChar(path[0]) && path[1] == PathInternal.VolumeSeparatorChar)
            {
                // Drive relative paths
                Debug.Assert(length == 2 || !PathInternal.IsDirectorySeparator(path[2]));

                if (GetVolumeName(path.AsSpan()).EqualsOrdinalIgnoreCase(GetVolumeName(basePath.AsSpan())))
                {
                    // Matching root
                    // "C:Foo" and "C:\Bar" => "C:\Bar\Foo"
                    // "C:Foo" and "\\?\C:\Bar" => "\\?\C:\Bar\Foo"
                    combinedPath = Join(basePath.AsSpan(), path.AsSpan(2));
                }
                else
                {
                    // No matching root, root to specified drive
                    // "D:Foo" and "C:\Bar" => "D:Foo"
                    // "D:Foo" and "\\?\C:\Bar" => "\\?\D:\Foo"
                    combinedPath = !PathInternal.IsDevice(basePath.AsSpan())
                        ? path.Insert(2, @"\")
                        : length == 2
                            ? JoinInternal(basePath.AsSpan(0, 4), path.AsSpan(), @"\".AsSpan())
                            : JoinInternal(basePath.AsSpan(0, 4), path.AsSpan(0, 2), @"\".AsSpan(), path.AsSpan(2));
                }
            }
            else
            {
                // "Simple" relative path
                // "Foo" and "C:\Bar" => "C:\Bar\Foo"
                // "Foo" and "\\?\C:\Bar" => "\\?\C:\Bar\Foo"
                combinedPath = JoinInternal(basePath.AsSpan(), path.AsSpan());
            }

            // Device paths are normalized by definition, so passing something of this format (i.e. \\?\C:\.\tmp, \\.\C:\foo)
            // to Windows APIs won't do anything by design. Additionally, GetFullPathName() in Windows doesn't root
            // them properly. As such we need to manually remove segments and not use GetFullPath().

            return PathInternal.IsDevice(combinedPath.AsSpan())
                ? PathInternal.RemoveRelativeSegments(combinedPath, PathInternal.GetRootLength(combinedPath.AsSpan()))
                : GetFullPathInternal(combinedPath);
        }

        // Gets the full path without argument validation
        private static string GetFullPathInternal(string path)
        {
            Debug.Assert(!string.IsNullOrEmpty(path));
            Debug.Assert(!path.Contains('\0'));

            if (PathInternal.IsExtended(path.AsSpan()))
            {
                // \\?\ paths are considered normalized by definition. Windows doesn't normalize \\?\
                // paths and neither should we. Even if we wanted to GetFullPathName does not work
                // properly with device paths. If one wants to pass a \\?\ path through normalization
                // one can chop off the prefix, pass it to GetFullPath and add it again.
                return path;
            }

            return PathHelper.Normalize(path);
        }

        public static unsafe string GetTempPath()
        {
            var builder = new ValueStringBuilder(stackalloc char[PathInternal.MaxShortPath]);

            GetTempPath(ref builder);

            string path = PathHelper.Normalize(ref builder);
            builder.Dispose();
            return path;
        }

        private static delegate* unmanaged<int, char*, uint> GetGetTempPathWFunc()
        {
            IntPtr kernel32 = Interop.Kernel32.LoadLibraryEx(Interop.Libraries.Kernel32, 0, Interop.Kernel32.LOAD_LIBRARY_SEARCH_SYSTEM32);

            if (!NativeLibrary.TryGetExport(kernel32, "GetTempPath2W", out IntPtr func))
            {
                func = NativeLibrary.GetExport(kernel32, "GetTempPathW");
            }

            return (delegate* unmanaged<int, char*, uint>)func;
        }

        internal static void GetTempPath(ref ValueStringBuilder builder)
        {
            uint result;
            while ((result = GetTempPathW(builder.Capacity, ref builder.GetPinnableReference())) > builder.Capacity)
            {
                // Reported size is greater than the buffer size. Increase the capacity.
                builder.EnsureCapacity(checked((int)result));
            }

            if (result == 0)
                throw Win32Marshal.GetExceptionForLastWin32Error();

            builder.Length = (int)result;

            static uint GetTempPathW(int bufferLen, ref char buffer)
            {
                delegate* unmanaged<int, char*, uint> func = s_GetTempPathWFunc;
#pragma warning disable IDE0074 // Use compound assignment
                if (func == null)
                {
                    func = s_GetTempPathWFunc = GetGetTempPathWFunc();
                }
#pragma warning restore IDE0074

                int lastError;
                uint retVal;
                fixed (char* ptr = &buffer)
                {
                    Marshal.SetLastSystemError(0);
                    retVal = func(bufferLen, ptr);
                    lastError = Marshal.GetLastSystemError();
                }

                Marshal.SetLastPInvokeError(lastError);
                return retVal;
            }
        }

        // Returns a unique temporary file name, and creates a 0-byte file by that
        // name on disk.
        public static unsafe string GetTempFileName()
        {
            // Avoid GetTempFileNameW because it is limited to 0xFFFF possibilities, which both
            // means that it may have to make many attempts to create the file before
            // finding an unused name, and also that if an app "leaks" such temp files,
            // it can prevent GetTempFileNameW succeeding at all.
            //
            // To make this a little more robust, generate our own name with more
            // entropy. We could use GetRandomFileName() here, but for consistency
            // with Unix and to retain the ".tmp" extension we will use the "tmpXXXXXX.tmp" pattern.
            // Using 32 characters for convenience, that gives us 32^^6 ~= 10^^9 possibilities,
            // but we'll still loop to handle the unlikely case the file already exists.

            const int KeyLength = 4;
            byte* bytes = stackalloc byte[KeyLength];

            Span<char> span = stackalloc char[13]; // tmpXXXXXX.tmp
            span[0] = span[10] = 't';
            span[1] = span[11] = 'm';
            span[2] = span[12] = 'p';
            span[9] = '.';

            int i = 0;
            while (true)
            {
                Interop.GetRandomBytes(bytes, KeyLength);  // 4 bytes = more than 6 x 5 bits

                byte b0 = bytes[0];
                byte b1 = bytes[1];
                byte b2 = bytes[2];
                byte b3 = bytes[3];

                span[3] = (char)Base32Char[b0 & 0b0001_1111];
                span[4] = (char)Base32Char[b1 & 0b0001_1111];
                span[5] = (char)Base32Char[b2 & 0b0001_1111];
                span[6] = (char)Base32Char[b3 & 0b0001_1111];
                span[7] = (char)Base32Char[((b0 & 0b1110_0000) >> 5) | ((b1 & 0b1100_0000) >> 3)];
                span[8] = (char)Base32Char[((b2 & 0b1110_0000) >> 5) | ((b3 & 0b1100_0000) >> 3)];

                string path = string.Concat(GetTempPath(), span);

                try
                {
                    File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write).Dispose();
                }
                catch (IOException ex) when (i < 100 && Win32Marshal.TryMakeWin32ErrorCodeFromHR(ex.HResult) == Interop.Errors.ERROR_FILE_EXISTS)
                {
                    i++; // Don't let unforeseen circumstances cause us to loop forever
                    continue; // File already exists: very, very unlikely
                }

                return path;
            }
        }

        // Tests if the given path contains a root. A path is considered rooted
        // if it starts with a backslash ("\") or a valid drive letter and a colon (":").
        public static bool IsPathRooted([NotNullWhen(true)] string? path)
        {
            return path != null && IsPathRooted(path.AsSpan());
        }

        public static bool IsPathRooted(ReadOnlySpan<char> path)
        {
            int length = path.Length;
            return (length >= 1 && PathInternal.IsDirectorySeparator(path[0]))
                || (length >= 2 && PathInternal.IsValidDriveChar(path[0]) && path[1] == PathInternal.VolumeSeparatorChar);
        }

        // Returns the root portion of the given path. The resulting string
        // consists of those rightmost characters of the path that constitute the
        // root of the path. Possible patterns for the resulting string are: An
        // empty string (a relative path on the current drive), "\" (an absolute
        // path on the current drive), "X:" (a relative path on a given drive,
        // where X is the drive letter), "X:\" (an absolute path on a given drive),
        // and "\\server\share" (a UNC path for a given server and share name).
        // The resulting string is null if path is null. If the path is empty or
        // only contains whitespace characters an ArgumentException gets thrown.
        public static string? GetPathRoot(string? path)
        {
            if (PathInternal.IsEffectivelyEmpty(path.AsSpan()))
                return null;

            ReadOnlySpan<char> result = GetPathRoot(path.AsSpan());
            if (path!.Length == result.Length)
                return PathInternal.NormalizeDirectorySeparators(path);

            return PathInternal.NormalizeDirectorySeparators(result.ToString());
        }

        /// <remarks>
        /// Unlike the string overload, this method will not normalize directory separators.
        /// </remarks>
        public static ReadOnlySpan<char> GetPathRoot(ReadOnlySpan<char> path)
        {
            if (PathInternal.IsEffectivelyEmpty(path))
                return ReadOnlySpan<char>.Empty;

            int pathRoot = PathInternal.GetRootLength(path);
            return pathRoot <= 0 ? ReadOnlySpan<char>.Empty : path.Slice(0, pathRoot);
        }

        /// <summary>
        /// Returns the volume name for dos, UNC and device paths.
        /// </summary>
        internal static ReadOnlySpan<char> GetVolumeName(ReadOnlySpan<char> path)
        {
            // 3 cases: UNC ("\\server\share"), Device ("\\?\C:\"), or Dos ("C:\")
            ReadOnlySpan<char> root = GetPathRoot(path);
            if (root.Length == 0)
                return root;

            // Cut from "\\?\UNC\Server\Share" to "Server\Share"
            // Cut from  "\\Server\Share" to "Server\Share"
            int startOffset = GetUncRootLength(path);
            if (startOffset == -1)
            {
                if (PathInternal.IsDevice(path))
                {
                    startOffset = 4; // Cut from "\\?\C:\" to "C:"
                }
                else
                {
                    startOffset = 0; // e.g. "C:"
                }
            }

            ReadOnlySpan<char> pathToTrim = root.Slice(startOffset);
            return EndsInDirectorySeparator(pathToTrim) ? pathToTrim.Slice(0, pathToTrim.Length - 1) : pathToTrim;
        }

        /// <summary>
        /// Returns offset as -1 if the path is not in Unc format, otherwise returns the root length.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        internal static int GetUncRootLength(ReadOnlySpan<char> path)
        {
            bool isDevice = PathInternal.IsDevice(path);

            if (!isDevice && path.Slice(0, 2).EqualsOrdinal(@"\\".AsSpan()))
                return 2;
            else if (isDevice && path.Length >= 8
                && (path.Slice(0, 8).EqualsOrdinalIgnoreCase(PathInternal.UncExtendedPathPrefix.AsSpan())
                || path.Slice(5, 4).EqualsOrdinalIgnoreCase(@"UNC\".AsSpan())))
                return 8;

            return -1;
        }

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsCore(string path)
        {
            if (path.Length == 0)
            {
                return string.Empty;
            }

            if (path.Length == 1)
            {
                return path[0] == '/' ? PathInternal.DirectorySeparatorCharAsString : path;
            }

            ReadOnlySpan<char> span = path.AsSpan();
            WindowsRedundantSegmentsInfo.Prefix prefix = WindowsRedundantSegmentsInfo.CalculateDevicePrefix(span, out bool hasAltSeparator);
            if (prefix == WindowsRedundantSegmentsInfo.Prefix.FullyQualified)
            {
                return path;
            }

            return RemoveRedundantSegmentsWindowsCore(path, span, prefix, hasAltSeparator);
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

            WindowsRedundantSegmentsInfo.Prefix prefix = WindowsRedundantSegmentsInfo.CalculateDevicePrefix(path, out bool hasAltSeparator);
            if (prefix == WindowsRedundantSegmentsInfo.Prefix.FullyQualified)
            {
                return path.ToString();
            }

            return RemoveRedundantSegmentsWindowsCore(path, prefix, hasAltSeparator);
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

                destination[0] = path[0] == '/' ? '\\' : path[0];
                charsWritten = 1;
                return true;
            }

            WindowsRedundantSegmentsInfo.Prefix prefix = WindowsRedundantSegmentsInfo.CalculateDevicePrefix(path, out bool hasAltSeparator);
            if (prefix == WindowsRedundantSegmentsInfo.Prefix.FullyQualified)
            {
                if (path.Length > destination.Length)
                {
                    charsWritten = 0;
                    return false;
                }

                path.CopyTo(destination);
                charsWritten = path.Length;
                return true;
            }

            PrepareWindowsRedundantSegments(
                path,
                prefix,
                ref hasAltSeparator,
                out ReadOnlySpan<char> body,
                out bool startsWithSeparator,
                out bool endsWithSeparator,
                out byte drivePrefix,
                out ReadOnlySpan<char> server,
                out ReadOnlySpan<char> volume);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new WindowsRedundantSegmentsInfo(body, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, hasAltSeparator);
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

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsWindowsCore(
            string path,
            ReadOnlySpan<char> span,
            WindowsRedundantSegmentsInfo.Prefix prefix,
            bool hasAltSeparator)
        {
            PrepareWindowsRedundantSegments(
                span,
                prefix,
                ref hasAltSeparator,
                out ReadOnlySpan<char> body,
                out bool startsWithSeparator,
                out bool endsWithSeparator,
                out byte drivePrefix,
                out ReadOnlySpan<char> server,
                out ReadOnlySpan<char> volume);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new WindowsRedundantSegmentsInfo(body, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, hasAltSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (!info.HasBeenChanged && answerLength >= path.Length)
                {
                    return path;
                }

                if (answerLength <= 0)
                {
                    return string.Empty;
                }

                int resultLength = path.Length < answerLength ? path.Length : answerLength;
                string result = string.FastAllocateString(resultLength);
                info.Write(new Span<char>(ref result.GetRawStringData(), resultLength));
                return result;
            }
            finally
            {
                info.Dispose();
            }
        }

        [SkipLocalsInit]
        private static string RemoveRedundantSegmentsWindowsCore(
            ReadOnlySpan<char> span,
            WindowsRedundantSegmentsInfo.Prefix prefix,
            bool hasAltSeparator)
        {
            PrepareWindowsRedundantSegments(
                span,
                prefix,
                ref hasAltSeparator,
                out ReadOnlySpan<char> body,
                out bool startsWithSeparator,
                out bool endsWithSeparator,
                out byte drivePrefix,
                out ReadOnlySpan<char> server,
                out ReadOnlySpan<char> volume);

            Span<long> stackBuffer = stackalloc long[32];
            var info = new WindowsRedundantSegmentsInfo(body, MemoryMarshal.Cast<long, ValueTuple<int, int>>(stackBuffer), startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, hasAltSeparator);
            try
            {
                int answerLength = info.Initialize();
                if (answerLength <= 0)
                {
                    return string.Empty;
                }

                int resultLength = span.Length < answerLength ? span.Length : answerLength;
                string result = string.FastAllocateString(resultLength);
                info.Write(new Span<char>(ref result.GetRawStringData(), resultLength));
                return result;
            }
            finally
            {
                info.Dispose();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void PrepareWindowsRedundantSegments(
            ReadOnlySpan<char> span,
            WindowsRedundantSegmentsInfo.Prefix prefix,
            ref bool hasAltSeparator,
            out ReadOnlySpan<char> body,
            out bool startsWithSeparator,
            out bool endsWithSeparator,
            out byte drivePrefix,
            out ReadOnlySpan<char> server,
            out ReadOnlySpan<char> volume)
        {
            startsWithSeparator = false;
            drivePrefix = 0;
            span = span[WindowsRedundantSegmentsInfo.CalculateLength(prefix)..];
            server = [];
            volume = [];
            switch (prefix)
            {
                case WindowsRedundantSegmentsInfo.Prefix.Unc:
                case WindowsRedundantSegmentsInfo.Prefix.DevicePathDotUnc:
                case WindowsRedundantSegmentsInfo.Prefix.DevicePathQuestionUnc:
                    server = SplitFirstWindowsSegment(ref span);
                    if (!span.IsEmpty)
                    {
                        volume = SplitFirstWindowsSegment(ref span);
                    }

                    startsWithSeparator = true;
                    break;
                case WindowsRedundantSegmentsInfo.Prefix.DevicePathDot:
                case WindowsRedundantSegmentsInfo.Prefix.DevicePathQuestion:
                    volume = SplitFirstWindowsSegment(ref span);
                    if (volume.Length == 2)
                    {
                        Debug.Assert(drivePrefix == 0);
                        drivePrefix = WindowsRedundantSegmentsInfo.CalculateDrivePrefix(ref volume, ref hasAltSeparator);
                        Debug.Assert(drivePrefix != 0 || volume.IsEmpty);
                    }
                    break;
                default:
                    Debug.Assert(drivePrefix == 0);
                    drivePrefix = WindowsRedundantSegmentsInfo.CalculateDrivePrefix(ref span, ref hasAltSeparator);
                    break;
            }

            const string Separators = @"\/";
            if (!span.IsEmpty && span[0] is '\\' or '/')
            {
                span = span.TrimStart(Separators);
                startsWithSeparator = true;
            }

            endsWithSeparator = false;
            if (!span.IsEmpty && span[^1] is '\\' or '/')
            {
                span = span.TrimEnd(Separators);
                endsWithSeparator = true;
            }

            // Non-device paths ignore trailing sequences of 3 or more dots (e.g., "foo..." -> "foo").
            if (!endsWithSeparator && !span.IsEmpty && span[^1] == '.' && !WindowsRedundantSegmentsInfo.ShouldPreserveTrailingDots(prefix))
            {
                ReadOnlySpan<char> trimmed = span.TrimEnd('.');
                if (span.Length - trimmed.Length >= 3)
                {
                    if (!trimmed.IsEmpty && trimmed[^1] is '\\' or '/')
                    {
                        span = trimmed.TrimEnd(Separators);
                        endsWithSeparator = true;
                    }
                    else
                    {
                        span = trimmed;
                    }
                }
            }

            body = span;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ReadOnlySpan<char> SplitFirstWindowsSegment(scoped ref ReadOnlySpan<char> span)
        {
            int index = span.IndexOfAny('\\', '/');
            if (index < 0)
            {
                ReadOnlySpan<char> segment = span;
                span = [];
                return segment;
            }

            ReadOnlySpan<char> first = span[..index];
            span = span[(index + 1)..];
            return first;
        }

        private ref struct WindowsRedundantSegmentsInfo : IDisposable
        {
            private readonly ReadOnlySpan<char> _textSpan;
            private Span<(int Offset, int Length)> _segmentSpan;
            private int _segmentCount;
            private long[]? _rentalArray;

            private readonly ReadOnlySpan<char> _server;
            private readonly ReadOnlySpan<char> _volume;

            private int _parentSegmentCount;
            private bool _hasLeadingCurrentSegment;
            private bool _hasBeenChanged;
            private int _segmentCharCount;
            private bool _isPreviousSeparatorCanonical;

            public readonly bool HasBeenChanged => _hasBeenChanged;

            private readonly bool _startsWithSeparator;
            private readonly bool _endsWithSeparator;
            private readonly Prefix _prefix;

            public enum Prefix : byte
            {
                None,
                Unc,
                DevicePathDot,
                DevicePathQuestion,
                DevicePathDotUnc,
                DevicePathQuestionUnc,
                FullyQualified = byte.MaxValue,
            }

            private readonly byte _drivePrefix;
            public static bool ShouldPreserveTrailingDots(Prefix prefix) => prefix > Prefix.Unc;

            public WindowsRedundantSegmentsInfo(ReadOnlySpan<char> textSpan, Span<ValueTuple<int, int>> segmentSpan, bool startsWithSeparator, bool endsWithSeparator, Prefix prefix, byte drivePrefix, ReadOnlySpan<char> uncServer, ReadOnlySpan<char> uncVolume, bool hasBeenChanged)
            {
                _textSpan = textSpan;
                _segmentSpan = segmentSpan;
                _segmentCount = 0;
                _rentalArray = default;
                _startsWithSeparator = startsWithSeparator;
                _endsWithSeparator = endsWithSeparator;
                _hasBeenChanged = hasBeenChanged;
                Debug.Assert((byte)prefix <= 5);
                _prefix = prefix;
                _drivePrefix = drivePrefix;
                _server = uncServer;
                _volume = uncVolume;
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
                    _hasBeenChanged |= CleanUp();
                    return CalculateLength(0);
                }

                return InitializeEach();
            }

            public int InitializeEach()
            {
                const int ModeSeparator = 0;
                const int ModeSingleDot = -1;
                const int ModeDoubleDot = -2;

                _isPreviousSeparatorCanonical = false;
                bool preserveTrailingDots = ShouldPreserveTrailingDots(_prefix);
                int mode = ModeSeparator;
                _segmentCharCount = 0;
                for (int textIndex = _textSpan.Length - 1; textIndex >= 0; --textIndex)
                {
                    char c = _textSpan[textIndex];
                    if (mode > 0)
                    {
                        if (c is not ('/' or '\\'))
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
                            _segmentCharCount += AddOrUniteSegment(textIndex + 1, mode, _isPreviousSeparatorCanonical ? (textIndex + mode + 2) : -1);
                        }

                        bool isCanonical = c == '\\';
                        _hasBeenChanged |= !isCanonical;
                        _isPreviousSeparatorCanonical = isCanonical;
                        mode = ModeSeparator;
                    }
                    else if (mode == ModeSeparator)
                    {
                        switch (c)
                        {
                            case '/':
                            case '\\':
                                _hasBeenChanged = true;
                                break;
                            case '.':
                                mode = ModeSingleDot;
                                break;
                            default:
                                mode = 1;
                                break;
                        }
                    }
                    else
                    {
                        switch (c)
                        {
                            case '/':
                            case '\\':
                                ProcessDotSequence(mode, textIndex);
                                bool isCanonical = c == '\\';
                                _hasBeenChanged |= !isCanonical;
                                _isPreviousSeparatorCanonical = isCanonical;
                                mode = ModeSeparator;
                                break;
                            case '.':
                                --mode;
                                break;
                            default:
                                mode = 1 - (preserveTrailingDots ? mode : 0);
                                break;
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
                        _segmentCharCount += AddOrUniteSegment(0, mode, _isPreviousSeparatorCanonical ? mode + 1 : -1);
                    }
                }
                else if (mode < ModeDoubleDot)
                {
                    if (_parentSegmentCount > 0)
                    {
                        --_parentSegmentCount;
                    }
                    else
                    {
                        _hasLeadingCurrentSegment = false;
                        if (preserveTrailingDots || _endsWithSeparator || _segmentCount != 0)
                        {
                            _segmentCharCount += AddOrUniteSegment(0, -mode, _isPreviousSeparatorCanonical ? 1 - mode : -1);
                        }
                    }
                }
                else if (!_startsWithSeparator)
                {
                    if (mode == ModeSingleDot)
                    {
                        _hasLeadingCurrentSegment = _parentSegmentCount == 0;
                    }
                    else if (mode == ModeDoubleDot)
                    {
                        ++_parentSegmentCount;
                    }
                }

                _hasBeenChanged |= CleanUp();
                return CalculateLength(_segmentCharCount);
            }

            private bool CleanUp()
            {
                if (_prefix == Prefix.DevicePathQuestion || _prefix == Prefix.DevicePathDot)
                {
                    _hasLeadingCurrentSegment = false;
                    if (_drivePrefix != 0)
                    {
                        _parentSegmentCount = 0;
                    }
                }

                if (_startsWithSeparator)
                {
                    _parentSegmentCount = 0;
                    _hasLeadingCurrentSegment = false;
                }
                else if (_parentSegmentCount > 0)
                {
                    _hasLeadingCurrentSegment = false;
                }

                return _segmentCount > 1;
            }

            private void ProcessDotSequence(int mode, int textIndex)
            {
                switch (mode)
                {
                    case -2: // ".." (parent)
                        ++_parentSegmentCount;
                        break;
                    case -1: // "." (current)
                        _hasLeadingCurrentSegment = !_startsWithSeparator && _parentSegmentCount == 0;
                        break;
                    default: // 3 or more consecutive dots
                        _hasLeadingCurrentSegment = false;
                        _segmentCharCount += AddOrUniteSegment(textIndex + 1, -mode, _isPreviousSeparatorCanonical ? (textIndex - mode + 1) : -1);
                        break;
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static Prefix CalculateDevicePrefix(ReadOnlySpan<char> span, out bool hasAltSeparator)
            {
                hasAltSeparator = false;
                char first = span[0];
                if (first is not ('\\' or '/'))
                {
                    return Prefix.None;
                }

                char second = span[1];
                // Handle \??\ (NT object namespace prefix), which is always treated as fully qualified.
                if (second == '?')
                {
                    return first == '\\' && span.Length >= 4 && span[2] == '?' && span[3] == '\\' ? Prefix.FullyQualified : Prefix.None;
                }

                if (second is not ('\\' or '/'))
                {
                    return Prefix.None;
                }

                hasAltSeparator = first == '/' || second == '/';
                Prefix devicePrefix = Prefix.Unc;

                if (span.Length >= 4)
                {
                    char third = span[2];
                    char fourth = span[3];
                    if (first == '\\' && second == '\\' && third == '?' && fourth == '\\')
                    {
                        return Prefix.FullyQualified;
                    }

                    if (IsSeparator(fourth, ref hasAltSeparator))
                    {
                        devicePrefix = third switch
                        {
                            '.' => Prefix.DevicePathDot,
                            '?' => Prefix.DevicePathQuestion,
                            _ => Prefix.Unc,
                        };
                    }
                }

                // Promote \\.\UNC\ and \\?\UNC\ to their UNC variants.
                if (devicePrefix is Prefix.DevicePathDot or Prefix.DevicePathQuestion
                    && span.Length >= 8
                    && IsSeparator(span[7], ref hasAltSeparator)
                    && span.Slice(4, 3).EqualsOrdinalIgnoreCase("UNC".AsSpan()))
                {
                    if (!span.Slice(4, 3).SequenceEqual("UNC"))
                    {
                        hasAltSeparator = true;
                    }

                    devicePrefix += 2;
                }

                return devicePrefix;
            }

            private static bool IsSeparator(char c, ref bool hasChanged)
            {
                if (c == '\\')
                {
                    return true;
                }
                else if (c == AltDirectorySeparatorChar)
                {
                    hasChanged = true;
                    return true;
                }
                else
                {
                    return false;
                }
            }

            public static int CalculateLength(Prefix prefix)
            {
                return prefix switch
                {
                    Prefix.Unc => 2,
                    Prefix.DevicePathDot or Prefix.DevicePathQuestion => 4,
                    Prefix.DevicePathDotUnc or Prefix.DevicePathQuestionUnc => 8,
                    _ => 0,
                };
            }

            private readonly int CalculateLength(int segmentCharCount)
            {
                Debug.Assert(_segmentCount != 0 || segmentCharCount == 0);
                if (_prefix is Prefix.Unc or Prefix.DevicePathDotUnc or Prefix.DevicePathQuestionUnc)
                {
                    int uncBase = (_prefix == Prefix.Unc ? 0 : 6) + 4 + _server.Length + _volume.Length;
                    int bodyLength = _segmentCount != 0
                        ? _segmentCount + segmentCharCount - 1 + (_endsWithSeparator ? 1 : 0)
                        : 0;
                    return uncBase + bodyLength;
                }

                int deviceBase = _prefix is Prefix.DevicePathDot or Prefix.DevicePathQuestion
                    ? 5 + _volume.Length
                    : 0;

                if (_startsWithSeparator)
                {
                    int bodyLength;
                    if (_prefix is Prefix.DevicePathDot or Prefix.DevicePathQuestion)
                    {
                        bodyLength = _segmentCount != 0
                            ? _segmentCount + segmentCharCount - 1 + (_endsWithSeparator ? 1 : 0)
                            : 0;
                        return deviceBase + bodyLength + (_drivePrefix != 0 ? 2 : 0);
                    }

                    bodyLength = _segmentCount != 0
                        ? _segmentCount + segmentCharCount + (_endsWithSeparator ? 1 : 0)
                        : 1;
                    return bodyLength + (_drivePrefix != 0 ? 2 : 0);
                }

                int answer = deviceBase + (_drivePrefix != 0 ? 2 : 0) + (_endsWithSeparator ? 1 : 0);
                if (_segmentCount == 0)
                {
                    return answer + (_parentSegmentCount > 0
                        ? (3 * _parentSegmentCount - 1)
                        : (_hasLeadingCurrentSegment
                            ? 1
                            : (_endsWithSeparator ? -1 : 0)));
                }

                return answer + _segmentCount + segmentCharCount - 1 + (_parentSegmentCount > 0
                    ? (3 * _parentSegmentCount)
                    : (_hasLeadingCurrentSegment ? 2 : 0));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private int AddSegment(int offset, int length)
            {
                if (++_segmentCount > _segmentSpan.Length)
                {
                    EnsureCapacity(_segmentCount);
                }

                _segmentSpan[_segmentCount - 1] = new(offset, length);
                return length;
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

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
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

                return AddSegment(offset, length);
            }

            public readonly void Write(Span<char> span)
            {
                switch (_prefix)
                {
                    case Prefix.DevicePathDot:
                        span = WriteDevicePathRoot(span, @"\\.\");
                        break;
                    case Prefix.DevicePathQuestion:
                        span = WriteDevicePathRoot(span, @"\\?\");
                        break;
                    case Prefix.Unc:
                        @"\\".CopyTo(span);
                        span = WriteServerAndVolume(span[2..]);
                        break;
                    case Prefix.DevicePathDotUnc:
                        @"\\.\UNC\".CopyTo(span);
                        span = WriteServerAndVolume(span[8..]);
                        break;
                    case Prefix.DevicePathQuestionUnc:
                        @"\\?\UNC\".CopyTo(span);
                        span = WriteServerAndVolume(span[8..]);
                        break;
                    default:
                        if (_drivePrefix != 0)
                        {
                            span = WriteDrive(span);
                        }

                        if (_startsWithSeparator)
                        {
                            span[0] = '\\';
                            span = span[1..];
                        }
                        break;
                }

                if (_hasLeadingCurrentSegment)
                {
                    span[0] = '.';
                    span = span[1..];
                    if (_segmentCount != 0)
                    {
                        span[0] = '\\';
                        span = span[1..];
                    }
                }
                else if (_parentSegmentCount > 0)
                {
                    span[0] = '.';
                    span[1] = '.';
                    span = span[2..];
                    for (int i = 1; i < _parentSegmentCount; ++i)
                    {
                        span[2] = '.';
                        span[0] = '\\';
                        span[1] = '.';
                        span = span[3..];
                    }

                    if (_segmentCount != 0)
                    {
                        span[0] = '\\';
                        span = span[1..];
                    }
                }

                if (_segmentCount != 0)
                {
                    var (offset, length) = _segmentSpan[_segmentCount - 1];
                    _textSpan.Slice(offset, length).CopyTo(span);
                    span = span[length..];
                    for (int i = _segmentCount - 2; i >= 0; --i)
                    {
                        span[0] = '\\';
                        span = span[1..];
                        (offset, length) = _segmentSpan[i];
                        _textSpan.Slice(offset, length).CopyTo(span);
                        span = span[length..];
                    }
                }

                if (_endsWithSeparator && (_segmentCount != 0 || _parentSegmentCount > 0 || _hasLeadingCurrentSegment))
                {
                    span[0] = '\\';
                    span = span[1..];
                }

                Debug.Assert(span.IsEmpty);
            }

            private readonly Span<char> WriteDevicePathRoot(Span<char> span, ReadOnlySpan<char> prefixLiteral)
            {
                prefixLiteral.CopyTo(span);
                if (_drivePrefix != 0)
                {
                    span = WriteDrive(span[prefixLiteral.Length..]);
                    if (!span.IsEmpty)
                    {
                        span[0] = '\\';
                        span = span[1..];
                    }

                    return span;
                }

                return WriteVolume(span[prefixLiteral.Length..]);
            }

            private readonly Span<char> WriteDrive(Span<char> span)
            {
                span[0] = (char)('A' - 1 + _drivePrefix);
                span[1] = ':';
                return span[2..];
            }

            private readonly Span<char> WriteServerAndVolume(Span<char> span)
            {
                _server.CopyTo(span);
                if (_server.Length == span.Length)
                {
                    return [];
                }

                span[_server.Length] = '\\';
                return WriteVolume(span[(_server.Length + 1)..]);
            }

            private readonly Span<char> WriteVolume(Span<char> span)
            {
                _volume.CopyTo(span);
                if (_volume.Length == span.Length)
                {
                    return [];
                }

                span[_volume.Length] = '\\';
                return span[(_volume.Length + 1)..];
            }

            public static byte CalculateDrivePrefix(ref ReadOnlySpan<char> span, ref bool hasBeenChanged)
            {
                if (span.Length >= 2 && span[1] == ':')
                {
                    int diff = span[0] - 'A';
                    if ((uint)diff < 26u)
                    {
                        span = span[2..];
                        return (byte)(diff + 1);
                    }
                    else if ((uint)(diff - 32) < 26u)
                    {
                        hasBeenChanged = true;
                        span = span[2..];
                        return (byte)(diff - 31);
                    }
                }

                return default;
            }
        }
    }
}
