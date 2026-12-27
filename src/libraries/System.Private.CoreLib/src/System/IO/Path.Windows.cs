// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

            if (body.Length >= 32 && !WindowsRedundantSegmentsInfo.HasSegmentTrailingDots(body, WindowsRedundantSegmentsInfo.ShouldPreserveTrailingDots(prefix)))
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
                    int length = WindowsRedundantSegmentsInfo.RemoveRedundantSegmentsWindowsSimd32(body, startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, buffer);
                    if (length >= 0)
                    {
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
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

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

            if (body.Length >= 32 && !WindowsRedundantSegmentsInfo.HasSegmentTrailingDots(body, WindowsRedundantSegmentsInfo.ShouldPreserveTrailingDots(prefix)))
            {
                char[]? rental = null;
                Span<char> buffer = path.Length < 256
                    ? stackalloc char[256]
                    : (rental = ArrayPool<char>.Shared.Rent(path.Length + 1)).AsSpan(0, path.Length + 1);
                try
                {
                    int length = WindowsRedundantSegmentsInfo.RemoveRedundantSegmentsWindowsSimd32(body, startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, buffer);
                    if (length >= 0)
                    {
                        if (length == path.Length && buffer.Slice(0, length).SequenceEqual(path.AsSpan()))
                        {
                            return path;
                        }

                        string result = string.FastAllocateString(length);
                        buffer.Slice(0, length).CopyTo(new Span<char>(ref result.GetRawStringData(), length));
                        return result;
                    }
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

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

            if (body.Length >= 32 && !WindowsRedundantSegmentsInfo.HasSegmentTrailingDots(body, WindowsRedundantSegmentsInfo.ShouldPreserveTrailingDots(prefix)))
            {
                char[]? rental = null;
                Span<char> buffer = span.Length < 256
                    ? stackalloc char[256]
                    : (rental = ArrayPool<char>.Shared.Rent(span.Length + 1)).AsSpan(0, span.Length + 1);
                try
                {
                    int length = WindowsRedundantSegmentsInfo.RemoveRedundantSegmentsWindowsSimd32(body, startsWithSeparator, endsWithSeparator, prefix, drivePrefix, server, volume, buffer);
                    if (length >= 0)
                    {
                        string result = string.FastAllocateString(length);
                        buffer.Slice(0, length).CopyTo(new Span<char>(ref result.GetRawStringData(), length));
                        return result;
                    }
                }
                finally
                {
                    if (rental is not null)
                    {
                        ArrayPool<char>.Shared.Return(rental);
                    }
                }
            }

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
            private int _textIndex;
            private int _remainingLength;
            private bool _isPreviousSeparatorCanonical;
            private bool _continueIsAllDots;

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
                else if (_textSpan.Length < 16)
                {
                    return InitializeEach();
                }
                else if (_textSpan.Length <= 32)
                {
                    return InitializeSimdLTE32();
                }
                else
                {
                    return InitializeSimdGT32();
                }
            }

            private int InitializeSimdGT32()
            {
                const int MaxStackBatches = 32;
                int batchCount = (_textSpan.Length + 31) >> 5;
                if (batchCount <= MaxStackBatches)
                {
                    return InitializeSimdGT32Core(stackalloc uint[batchCount * 3]);
                }

                uint[] rented = ArrayPool<uint>.Shared.Rent(batchCount * 3);
                try
                {
                    return InitializeSimdGT32Core(rented.AsSpan(0, batchCount * 3));
                }
                finally
                {
                    ArrayPool<uint>.Shared.Return(rented);
                }
            }

            private int InitializeSimdGT32Core(scoped Span<uint> masks)
            {
                const int BitCount = 32;
                bool preserveTrailingDots = ShouldPreserveTrailingDots(_prefix);
                int batchCount = masks.Length / 3;
                ref ushort sourceRef = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(_textSpan));

                uint altAny = 0;
                int separatorTotal = 0;
                for (int b = 0; b < batchCount; ++b)
                {
                    int offset = b * BitCount;
                    int batchLength = Math.Min(BitCount, _textSpan.Length - offset);
                    uint separator;
                    uint dot, alt;
                    if (batchLength == BitCount)
                    {
                        separator = BitScanWindows(ref Unsafe.Add(ref sourceRef, offset), out dot, out alt);
                    }
                    else
                    {
                        separator = BitScanWindows(ref Unsafe.Add(ref sourceRef, offset), out dot, out alt, batchLength);
                    }

                    masks[b * 3] = separator;
                    masks[(b * 3) + 1] = dot;
                    masks[(b * 3) + 2] = alt;
                    altAny |= alt;
                    separatorTotal += BitOperations.PopCount(separator);
                }

                uint dirty = altAny;
                for (int b = 0; b < batchCount; ++b)
                {
                    ComputeBatchMasks(
                        masks[b * 3], masks[(b * 3) + 1],
                        b > 0 ? masks[(b - 1) * 3] : 0u, b > 0 ? masks[((b - 1) * 3) + 1] : 0u,
                        b + 1 < batchCount ? masks[(b + 1) * 3] & 1u : 0u,
                        b == batchCount - 1, Math.Min(BitCount, _textSpan.Length - b * BitCount),
                        b > 0, preserveTrailingDots,
                        out uint current, out uint parent, out uint separatorDuplicate, out uint trailingDot);
                    dirty |= current | parent | separatorDuplicate | trailingDot;
                }

                if (dirty == 0)
                {
                    AddSegment(0, _textSpan.Length);
                    return CalculateLength(_textSpan.Length);
                }

                _hasBeenChanged |= altAny != default;

                // The per-batch loop wins only when segments are long enough to
                // amortize its per-segment bit operations; with an average
                // segment length below ~16 chars the per-char scan is faster.
                if (separatorTotal + 1 > (_textSpan.Length >> 4))
                {
                    return InitializeEach();
                }

                int estimatedSegments = separatorTotal + 2;
                if (estimatedSegments > _segmentSpan.Length)
                {
                    EnsureCapacity(estimatedSegments);
                }

                _segmentCharCount = 0;
                _textIndex = _textSpan.Length - 1;
                _isPreviousSeparatorCanonical = false;
                _continueIsAllDots = false;
                int continueLength = 0;
                for (int b = batchCount - 1; b >= 0; --b)
                {
                    uint separator = masks[b * 3];
                    ComputeBatchMasks(
                        separator, masks[(b * 3) + 1],
                        b > 0 ? masks[(b - 1) * 3] : 0u, b > 0 ? masks[((b - 1) * 3) + 1] : 0u,
                        b + 1 < batchCount ? masks[(b + 1) * 3] & 1u : 0u,
                        b == batchCount - 1, Math.Min(BitCount, _textSpan.Length - b * BitCount),
                        b > 0, preserveTrailingDots,
                        out uint current, out uint parent, out _, out _);
                    continueLength = ProcessLoop(continueLength, separator, masks[(b * 3) + 2], masks[(b * 3) + 1], current, parent, preserveTrailingDots, b);
                }

                if (continueLength != 0)
                {
                    _segmentCharCount = ProcessLastContinuation(_segmentCharCount, continueLength, _isPreviousSeparatorCanonical);
                }

                _hasBeenChanged |= CleanUp();
                return CalculateLength(_segmentCharCount);
            }

            private static void ComputeBatchMasks(
                uint separator, uint dot,
                uint prevSeparator, uint prevDot,
                uint nextSeparatorBit0,
                bool isLastBatch, int batchLength, bool hasPrev,
                bool preserveTrailingDots,
                out uint current, out uint parent, out uint separatorDuplicate, out uint trailingDot)
            {
                uint separatorWall = separator >>> 1;
                if (isLastBatch)
                {
                    separatorWall |= uint.MaxValue << (batchLength - 1);
                }
                else
                {
                    separatorWall |= nextSeparatorBit0 << 31;
                }

                uint sepCarry = hasPrev ? prevSeparator >>> 31 : 1u;
                current = dot & ((separator << 1) | sepCarry) & separatorWall;
                uint dotCarry = hasPrev ? prevDot >>> 31 : 0u;
                uint sepCarry2 = hasPrev ? prevSeparator >>> 30 : 1u << 1;
                parent = dot & ((dot << 1) | dotCarry) & ((separator << 2) | sepCarry2) & separatorWall;
                separatorDuplicate = separator & separatorWall;
                trailingDot = preserveTrailingDots ? 0u : dot & separatorWall;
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
                ref char textRef = ref MemoryMarshal.GetReference(_textSpan);
                for (int textIndex = _textSpan.Length - 1; textIndex >= 0; --textIndex)
                {
                    char c = Unsafe.Add(ref textRef, textIndex);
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

            private int InitializeSimdLTE32()
            {
                _isPreviousSeparatorCanonical = false;
                bool preserveTrailingDots = ShouldPreserveTrailingDots(_prefix);
                const uint OneBit = 1u;
                uint dot, altSeparator;
                uint separator = _textSpan.Length == 32
                    ? BitScanWindows(_textSpan, out dot, out altSeparator)
                    : BitScanWindows(_textSpan, out dot, out altSeparator, _textSpan.Length);

                uint separatorWall = CalculateSeparatorWall(separator, _textSpan.Length - 1);
                uint current = dot & ((separator << 1) | OneBit) & separatorWall;
                uint parent = dot & (dot << 1) & ((separator << 2) | (OneBit << 1)) & separatorWall;
                uint trailingDot = preserveTrailingDots ? 0u : (dot & separatorWall);
                if ((altSeparator | current | parent | (separator & separatorWall) | trailingDot) == 0)
                {
                    AddSegment(0, _textSpan.Length);
                    return CalculateLength(_textSpan.Length);
                }

                _hasBeenChanged |= altSeparator != default;

                _segmentCharCount = 0;
                _textIndex = _textSpan.Length - 1;
                _continueIsAllDots = false;
                int continueLength = ProcessLoop(0, separator, altSeparator, dot, current, parent, preserveTrailingDots, 0);
                if (continueLength != 0)
                {
                    _segmentCharCount = ProcessLastContinuation(_segmentCharCount, continueLength, _isPreviousSeparatorCanonical);
                }

                _hasBeenChanged |= CleanUp();
                return CalculateLength(_segmentCharCount);
            }

            private int ProcessLastContinuation(int segmentCharCount, int continueLength, bool isPreviousSeparatorCanonical)
            {
                if (_parentSegmentCount > 0)
                {
                    --_parentSegmentCount;
                    return segmentCharCount;
                }
                else
                {
                    _hasLeadingCurrentSegment = false;
                    if (continueLength < 0)
                    {
                        if (_endsWithSeparator || _segmentCount != 0)
                        {
                            return segmentCharCount + AddOrUniteSegment(0, -continueLength, isPreviousSeparatorCanonical ? -continueLength + 1 : -1);
                        }
                        else
                        {
                            return segmentCharCount;
                        }
                    }
                    else
                    {
                        Debug.Assert(continueLength > 0);
                        return segmentCharCount + AddOrUniteSegment(0, continueLength, isPreviousSeparatorCanonical ? continueLength + 1 : -1);
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool AreAllDots(uint dot, int loIndex, int hiIndex)
            {
                if (loIndex > hiIndex)
                {
                    return true;
                }

                uint mask = (~0u << loIndex) & (hiIndex == 31 ? ~0u : (1u << (hiIndex + 1)) - 1u);
                return (dot & mask) == mask;
            }

            private bool TryProcessContinuation(
                int continueLength,
                uint separator,
                uint altSeparator,
                uint dot,
                int loopLowerLimit)
            {
                const int BitCount = 32, BitMask = BitCount - 1;
                if (continueLength > 0)
                {
                    int topIndex = _textIndex & BitMask;
                    int separatorIndex;
                    if (GetBit(separator, _textIndex))
                    {
                        separatorIndex = topIndex;
                    }
                    else
                    {
                        uint cleared = ZeroHighBits(separator, _textIndex);
                        separatorIndex = BitMask - BitOperations.LeadingZeroCount(cleared);
                        continueLength += topIndex - separatorIndex;
                        if (separatorIndex < 0)
                        {
                            _continueIsAllDots &= AreAllDots(dot, 0, topIndex);
                            _textIndex = loopLowerLimit - 1;
                            _remainingLength = continueLength;
                            return true;
                        }
                    }

                    bool segmentIsAllDots = _continueIsAllDots && AreAllDots(dot, separatorIndex + 1, topIndex);
                    _textIndex = loopLowerLimit + separatorIndex - 1;
                    if (_parentSegmentCount > 0 && !segmentIsAllDots)
                    {
                        --_parentSegmentCount;
                    }
                    else
                    {
                        int segmentStart = _textIndex + 2;
                        _segmentCharCount += AddOrUniteSegment(segmentStart, continueLength, _isPreviousSeparatorCanonical ? segmentStart + continueLength + 1 : -1);
                    }

                    _isPreviousSeparatorCanonical = !GetBit(altSeparator, _textIndex + 1);
                }
                else
                {
                    Debug.Assert((_textIndex & BitMask) == BitMask);
                    int preDotIndex = BitMask - BitOperations.LeadingZeroCount(~dot);
                    if (preDotIndex < 0)
                    {
                        _continueIsAllDots = true;
                        _textIndex = loopLowerLimit - 1;
                        _remainingLength = continueLength - BitCount;
                        return true;
                    }
                    else if (GetBit(separator, preDotIndex))
                    {
                        int dotSegmentStart = loopLowerLimit + preDotIndex + 1;
                        int dotSegmentLength = -continueLength + (_textIndex - loopLowerLimit - preDotIndex);
                        _segmentCharCount += AddOrUniteSegment(dotSegmentStart, dotSegmentLength, _isPreviousSeparatorCanonical ? _textIndex + 2 - continueLength : -1);

                        _textIndex = loopLowerLimit + preDotIndex - 1;
                        _isPreviousSeparatorCanonical = !GetBit(altSeparator, preDotIndex);
                    }
                    else
                    {
                        _textIndex = loopLowerLimit + preDotIndex;
                    }
                }

                _remainingLength = 0;
                return false;
            }

            private int ProcessLoop(int continueLength, uint separator, uint altSeparator, uint dot, uint current, uint parent, bool preserveTrailingDots, int batchIndex)
            {
                const int BitCount = 32, BitMask = BitCount - 1;
                int loopLowerLimit = batchIndex * BitCount;
                int loopUpperLimit = loopLowerLimit + BitCount;
                uint any = separator | current | parent;
                if (continueLength == 0)
                {
                    _continueIsAllDots = false;
                }

                if (continueLength != 0 &&
                    TryProcessContinuation(continueLength, separator, altSeparator, dot, loopLowerLimit))
                {
                    return _remainingLength;
                }

                do
                {
                    if (GetBit(any, _textIndex))
                    {
                        if (GetBit(parent, _textIndex))
                        {
                            _isPreviousSeparatorCanonical = !GetBit(altSeparator, _textIndex + 1);
                            ++_parentSegmentCount;
                            _textIndex -= 3;
                        }
                        else if (GetBit(separator, _textIndex))
                        {
                            _isPreviousSeparatorCanonical = false;
                            uint cleared = ZeroHighBits(~separator, _textIndex);
                            _textIndex = loopUpperLimit - BitOperations.LeadingZeroCount(cleared) - 1;
                            continue;
                        }
                        else
                        {
                            _isPreviousSeparatorCanonical = !GetBit(altSeparator, _textIndex + 1);
                            _hasLeadingCurrentSegment = !_startsWithSeparator && _parentSegmentCount == 0;
                            _textIndex -= 2;
                        }
                    }
                    else
                    {
                        uint separatorCleared = ZeroHighBits(separator, _textIndex);
                        int separatorIndex = BitMask - BitOperations.LeadingZeroCount(separatorCleared);
                        if (separatorIndex < 0)
                        {
                            if (preserveTrailingDots || !GetBit(dot, _textIndex))
                            {
                                _continueIsAllDots = preserveTrailingDots && AreAllDots(dot, 0, _textIndex & BitMask);
                                int answer = (_textIndex & BitMask) + 1;
                                _textIndex = loopLowerLimit - 1;
                                return answer;
                            }
                            else
                            {
                                uint dotCleared = ZeroHighBits(~dot, _textIndex);
                                int noSeparatorPreDotIndex = BitMask - BitOperations.LeadingZeroCount(dotCleared);
                                if (noSeparatorPreDotIndex < 0)
                                {
                                    _continueIsAllDots = true;
                                    int answer = -1 - (_textIndex & BitMask);
                                    _textIndex = loopLowerLimit - 1;
                                    return answer;
                                }

                                _continueIsAllDots = false;
                                _textIndex = loopLowerLimit - 1;
                                return noSeparatorPreDotIndex + 1;
                            }
                        }

                        bool segmentIsAllDots = false;
                        int preDotIndex = -1;
                        if (GetBit(dot, _textIndex))
                        {
                            uint dotCleared = ZeroHighBits(~dot, _textIndex);
                            preDotIndex = BitMask - BitOperations.LeadingZeroCount(dotCleared);
                            segmentIsAllDots = preDotIndex == separatorIndex;
                        }

                        if (_parentSegmentCount > 0 && !segmentIsAllDots)
                        {
                            --_parentSegmentCount;
                        }
                        else
                        {
                            _hasLeadingCurrentSegment = false;
                            if (segmentIsAllDots)
                            {
                                _segmentCharCount += AddOrUniteSegment(loopLowerLimit + separatorIndex + 1, _textIndex - loopLowerLimit - separatorIndex, _isPreviousSeparatorCanonical ? _textIndex + 2 : -1);
                            }
                            else if (preserveTrailingDots || !GetBit(dot, _textIndex))
                            {
                                _segmentCharCount += AddOrUniteSegment(loopLowerLimit + separatorIndex + 1, _textIndex - loopLowerLimit - separatorIndex, _isPreviousSeparatorCanonical ? _textIndex + 2 : -1);
                            }
                            else
                            {
                                _segmentCharCount += AddSegment(loopLowerLimit + separatorIndex + 1, preDotIndex - separatorIndex);
                            }
                        }

                        _isPreviousSeparatorCanonical = !GetBit(altSeparator, separatorIndex);
                        _textIndex = loopLowerLimit + separatorIndex - 1;
                    }
                }
                while (_textIndex >= loopLowerLimit);

                return 0;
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
                    ref char destRef = ref MemoryMarshal.GetReference(span);
                    ref char sourceRef = ref MemoryMarshal.GetReference(_textSpan);
                    ref (int Offset, int Length) segmentRef = ref MemoryMarshal.GetReference(_segmentSpan);
                    var (offset, length) = Unsafe.Add(ref segmentRef, _segmentCount - 1);
                    Buffer.Memmove(ref destRef, ref Unsafe.Add(ref sourceRef, offset), (nuint)length);
                    nuint destOffset = (nuint)length;
                    for (int i = _segmentCount - 2; i >= 0; --i)
                    {
                        Unsafe.Add(ref destRef, destOffset) = '\\';
                        (offset, length) = Unsafe.Add(ref segmentRef, i);
                        Buffer.Memmove(ref Unsafe.Add(ref destRef, destOffset + 1), ref Unsafe.Add(ref sourceRef, offset), (nuint)length);
                        destOffset += (nuint)length + 1;
                    }

                    span = span[(int)destOffset..];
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
            /// Returns true when a segment longer than "." or ".." ends with
            /// a dot (non-device paths strip such trailing dots), or when a
            /// segment of 3+ dots is present on a device path (such segments
            /// are kept and do not cancel a pending ".."). The direct-buffer
            /// scan does not express either case, so those bodies use the
            /// segment-table scan.
            /// </summary>
            public static bool HasSegmentTrailingDots(ReadOnlySpan<char> body, bool preserveTrailingDots)
            {
                const int BitCount = 32;
                ref ushort source = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(body));
                for (int offset = 0; offset < body.Length; offset += BitCount)
                {
                    int batchLength = Math.Min(BitCount, body.Length - offset);
                    uint separator, dot;
                    if (batchLength == BitCount)
                    {
                        separator = BitScanWindows(ref Unsafe.Add(ref source, offset), out dot, out _);
                    }
                    else
                    {
                        separator = BitScanWindows(ref Unsafe.Add(ref source, offset), out dot, out _, batchLength);
                    }

                    uint wall = separator >>> 1;
                    if (offset + batchLength >= body.Length)
                    {
                        wall |= uint.MaxValue << (batchLength - 1);
                    }
                    else if (body[offset + batchLength] is '\\' or '/')
                    {
                        wall |= 1u << 31;
                    }

                    uint trailing = dot & wall;
                    while (trailing != 0)
                    {
                        int index = BitOperations.TrailingZeroCount(trailing);
                        trailing = ResetLowestSetBit(trailing);
                        int position = offset + index;
                        int runStart = position;
                        while (runStart > 0 && body[runStart - 1] == '.')
                        {
                            --runStart;
                        }

                        int segmentStart = body[..runStart].LastIndexOfAny('\\', '/') + 1;
                        int segmentLength = position - segmentStart + 1;
                        int dotRunLength = position - runStart + 1;
                        if (segmentLength > 2 && (!preserveTrailingDots || dotRunLength == segmentLength))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            /// <summary>
            /// Windows counterpart of the Unix SIMD32 scan: scans the body
            /// backward in 32-character batches and writes the result
            /// backward into buffer, converting alternate separators to '\',
            /// then writes the prefix (drive/server/volume) at the front of
            /// buffer. Returns the total length written, or -1 when it does
            /// not fit in buffer (the caller then uses the segment-table scan).
            /// The caller has already split off the prefix and trimmed
            /// leading/trailing separators from body.
            /// </summary>
            public static int RemoveRedundantSegmentsWindowsSimd32(
                ReadOnlySpan<char> body,
                bool startsWithSeparator,
                bool endsWithSeparator,
                Prefix prefix,
                byte drivePrefix,
                ReadOnlySpan<char> server,
                ReadOnlySpan<char> volume,
                Span<char> buffer)
            {
                const int BitCount = 32;
                int textLength = body.Length;
                Debug.Assert(textLength >= 32 && body[0] is not ('\\' or '/'));
                ref ushort text = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(body));
                int batchOffset = (textLength - 1) & -BitCount;
                int batchLength = textLength - batchOffset;
                uint separator, dot;
                if (batchLength == BitCount)
                {
                    separator = BitScanWindows(ref Unsafe.Add(ref text, batchOffset), out dot, out _);
                }
                else if (batchOffset != 0)
                {
                    separator = BitScanWindows(ref Unsafe.Add(ref text, textLength - BitCount), out dot, out _) >>> (BitCount - batchLength);
                    dot >>>= BitCount - batchLength;
                }
                else
                {
                    separator = BitScanWindows(ref text, out dot, out _, batchLength);
                }

                ulong separators = separator | (1ul << batchLength);
                ulong dots = dot;

                uint redundant;
                while ((redundant = CalculateRedundant(separators, dots)) == 0 && batchOffset != 0)
                {
                    batchOffset -= BitCount;
                    separator = BitScanWindows(ref Unsafe.Add(ref text, batchOffset), out dot, out _);
                    separators = (separators << BitCount) | separator;
                    dots = (dots << BitCount) | dot;
                }

                int firstLength = 0;
                if (text == '.')
                {
                    if (Unsafe.Add(ref text, 1) is '\\' or '/')
                    {
                        firstLength = 1;
                    }
                    else if (Unsafe.Add(ref text, 1) == '.' && Unsafe.Add(ref text, 2) is '\\' or '/')
                    {
                        firstLength = 2;
                    }
                }

                // Mirrors CleanUp: parents reaching the root are dropped
                // when the body is rooted (including UNC and device-drive
                // bodies), and a leading "." is kept only for relative,
                // non-device bodies.
                bool dropParents = startsWithSeparator
                    || prefix is Prefix.Unc or Prefix.DevicePathDotUnc or Prefix.DevicePathQuestionUnc
                    || ((prefix is Prefix.DevicePathDot or Prefix.DevicePathQuestion) && drivePrefix != 0);
                bool preserveLeadingCurrent = !startsWithSeparator
                    && prefix is not (Prefix.DevicePathDot or Prefix.DevicePathQuestion);

                int bufferLength = buffer.Length;
                ref ushort bufferRef = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(buffer));
                int bodyEnd = bufferLength - (endsWithSeparator ? 1 : 0);
                int head = bodyEnd;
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
                            head = PrependRunWindows(ref bufferRef, head, ref text, runStart, runEnd - runStart);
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
                    separator = BitScanWindows(ref Unsafe.Add(ref text, batchOffset), out dot, out _);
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
                        head = PrependRunWindows(ref bufferRef, head, ref text, runStart, runEnd - runStart);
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

                if (!dropParents && parentCount > 0)
                {
                    head -= 2;
                    Unsafe.Add(ref bufferRef, head) = '.';
                    Unsafe.Add(ref bufferRef, head + 1) = '.';
                    while (--parentCount > 0)
                    {
                        head -= 3;
                        Unsafe.Add(ref bufferRef, head) = '.';
                        Unsafe.Add(ref bufferRef, head + 1) = '.';
                        Unsafe.Add(ref bufferRef, head + 2) = '\\';
                    }
                }
                else if (preserveLeadingCurrent && hasLeadingCurrent)
                {
                    Unsafe.Add(ref bufferRef, --head) = '.';
                }
                else if (head != bodyEnd)
                {
                    ++head;
                }

                int bodyLength = bodyEnd - head;
                int trailingPiece = endsWithSeparator && bodyLength > 0 ? 1 : 0;

                int prefixLength;
                ref char bufferChars = ref Unsafe.As<ushort, char>(ref bufferRef);
                Span<char> dest = MemoryMarshal.CreateSpan(ref bufferChars, bufferLength);
                switch (prefix)
                {
                    case Prefix.DevicePathDot:
                        prefixLength = WriteWindowsDeviceRoot(dest, @"\\.\", drivePrefix, volume);
                        break;
                    case Prefix.DevicePathQuestion:
                        prefixLength = WriteWindowsDeviceRoot(dest, @"\\?\", drivePrefix, volume);
                        break;
                    case Prefix.Unc:
                        @"\\".CopyTo(dest);
                        prefixLength = 2 + WriteWindowsServerAndVolume(dest[2..], server, volume);
                        break;
                    case Prefix.DevicePathDotUnc:
                        @"\\.\UNC\".CopyTo(dest);
                        prefixLength = 8 + WriteWindowsServerAndVolume(dest[8..], server, volume);
                        break;
                    case Prefix.DevicePathQuestionUnc:
                        @"\\?\UNC\".CopyTo(dest);
                        prefixLength = 8 + WriteWindowsServerAndVolume(dest[8..], server, volume);
                        break;
                    default:
                        prefixLength = 0;
                        if (drivePrefix != 0)
                        {
                            dest[0] = (char)('A' - 1 + drivePrefix);
                            dest[1] = ':';
                            prefixLength = 2;
                        }

                        if (startsWithSeparator)
                        {
                            dest[prefixLength] = '\\';
                            ++prefixLength;
                        }

                        break;
                }

                int totalLength = prefixLength + bodyLength + trailingPiece;
                if (totalLength > bufferLength || head < prefixLength)
                {
                    return -1;
                }

                if (head > prefixLength)
                {
                    Unsafe.CopyBlockUnaligned(
                        ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref bufferRef, prefixLength)),
                        ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref bufferRef, head)),
                        (uint)bodyLength << 1);
                }

                if (trailingPiece != 0)
                {
                    Unsafe.Add(ref bufferChars, prefixLength + bodyLength) = '\\';
                }

                return totalLength;
            }

            private static int WriteWindowsDeviceRoot(Span<char> dest, string literal, byte drivePrefix, ReadOnlySpan<char> volume)
            {
                literal.AsSpan().CopyTo(dest);
                int offset = literal.Length;
                if (drivePrefix != 0)
                {
                    dest[offset] = (char)('A' - 1 + drivePrefix);
                    dest[offset + 1] = ':';
                    offset += 2;
                }
                else
                {
                    volume.CopyTo(dest[offset..]);
                    offset += volume.Length;
                }

                dest[offset] = '\\';
                return offset + 1;
            }

            private static int WriteWindowsServerAndVolume(Span<char> dest, ReadOnlySpan<char> server, ReadOnlySpan<char> volume)
            {
                server.CopyTo(dest);
                int offset = server.Length;
                dest[offset] = '\\';
                ++offset;
                volume.CopyTo(dest[offset..]);
                offset += volume.Length;
                dest[offset] = '\\';
                return offset + 1;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint CalculateRedundant(ulong separators, ulong dots)
            {
                return (uint)(separators & ((separators >>> 1) | ((dots >>> 1) & ((separators >>> 2) | ((dots >>> 2) & (separators >>> 3))))));
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int PrependRunWindows(ref ushort buffer, int head, ref ushort text, int runStart, int length)
            {
                head -= length;
                CopyRunWindows(ref Unsafe.Add(ref buffer, head), ref Unsafe.Add(ref text, runStart), (nuint)length);
                Unsafe.Add(ref buffer, --head) = '\\';
                return head;
            }

            /// <summary>
            /// Copies a run, converting alternate separators ('/') to '\'.
            /// </summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void CopyRunWindows(ref ushort destination, ref ushort source, nuint length)
            {
                if (length >= 8)
                {
                    var slash = Vector128.Create((ushort)'/');
                    var backslash = Vector128.Create((ushort)'\\');
                    nuint offset = 0;
                    for (; offset + 8 <= length; offset += 8)
                    {
                        var v = Vector128.LoadUnsafe(ref source, offset);
                        v = Vector128.ConditionalSelect(Vector128.Equals(v, slash), backslash, v);
                        v.StoreUnsafe(ref destination, offset);
                    }

                    if (offset < length)
                    {
                        var v = Vector128.LoadUnsafe(ref source, length - 8);
                        v = Vector128.ConditionalSelect(Vector128.Equals(v, slash), backslash, v);
                        v.StoreUnsafe(ref destination, length - 8);
                    }
                }
                else
                {
                    for (nuint i = 0; i < length; ++i)
                    {
                        ushort c = Unsafe.Add(ref source, i);
                        Unsafe.Add(ref destination, i) = c == '/' ? (ushort)'\\' : c;
                    }
                }
            }

            private static uint BitScanWindows(ReadOnlySpan<char> source, out uint dot, out uint altSeparator)
            {
                Debug.Assert(source.Length >= 32);
                return BitScanWindows(ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source)), out dot, out altSeparator);
            }

            private static uint BitScanWindows(ReadOnlySpan<char> source, out uint dot, out uint altSeparator, int length)
            {
                Debug.Assert(source.Length >= length);
                Debug.Assert((uint)(length - 1) < 31u);
                return BitScanWindows(ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source)), out dot, out altSeparator, length);
            }

            private static uint BitScanWindows(ref ushort source, out uint dot, out uint altSeparator)
            {
                if (Avx512BW.IsSupported)
                {
                    Vector512<ushort> v = Vector512.LoadUnsafe(ref source);
                    uint slash = (uint)Avx512BW.MoveMask(Vector512.Equals(v, Vector512.Create((ushort)'/')));
                    uint backslash = (uint)Avx512BW.MoveMask(Vector512.Equals(v, Vector512.Create((ushort)'\\')));
                    dot = (uint)Avx512BW.MoveMask(Vector512.Equals(v, Vector512.Create((ushort)'.')));
                    altSeparator = slash;
                    return slash | backslash;
                }
                else if (Vector256.IsHardwareAccelerated)
                {
                    Vector256<ushort> v0 = Vector256.LoadUnsafe(ref source);
                    Vector256<ushort> v1 = Vector256.LoadUnsafe(ref source, 16);
                    Vector256<ushort> vSlash = Vector256.Create((ushort)'/');
                    Vector256<ushort> vBackslash = Vector256.Create((ushort)'\\');
                    Vector256<ushort> vDot = Vector256.Create((ushort)'.');
                    Vector256<byte> narrowedSlash = Vector256.Narrow(Vector256.Equals(v0, vSlash), Vector256.Equals(v1, vSlash));
                    Vector256<byte> narrowedBackslash = Vector256.Narrow(Vector256.Equals(v0, vBackslash), Vector256.Equals(v1, vBackslash));
                    altSeparator = narrowedSlash.ExtractMostSignificantBits();
                    dot = Vector256.Narrow(Vector256.Equals(v0, vDot), Vector256.Equals(v1, vDot)).ExtractMostSignificantBits();
                    return (narrowedSlash | narrowedBackslash).ExtractMostSignificantBits();
                }
                else if (Vector128.IsHardwareAccelerated)
                {
                    Vector128<ushort> v0 = Vector128.LoadUnsafe(ref source);
                    Vector128<ushort> v1 = Vector128.LoadUnsafe(ref source, 8);
                    Vector128<ushort> v2 = Vector128.LoadUnsafe(ref source, 16);
                    Vector128<ushort> v3 = Vector128.LoadUnsafe(ref source, 24);
                    Vector128<ushort> vSlash = Vector128.Create((ushort)'/');
                    Vector128<ushort> vBackslash = Vector128.Create((ushort)'\\');
                    Vector128<ushort> vDot = Vector128.Create((ushort)'.');
                    Vector128<byte> narrowedSlash0 = Vector128.Narrow(Vector128.Equals(v0, vSlash), Vector128.Equals(v1, vSlash));
                    Vector128<byte> narrowedBackslash0 = Vector128.Narrow(Vector128.Equals(v0, vBackslash), Vector128.Equals(v1, vBackslash));
                    uint separator0 = Vector128.BitwiseOr(narrowedSlash0, narrowedBackslash0).ExtractMostSignificantBits();
                    Vector128<byte> narrowedSlash1 = Vector128.Narrow(Vector128.Equals(v2, vSlash), Vector128.Equals(v3, vSlash));
                    Vector128<byte> narrowedBackslash1 = Vector128.Narrow(Vector128.Equals(v2, vBackslash), Vector128.Equals(v3, vBackslash));
                    uint separator1 = (narrowedSlash1 | narrowedBackslash1).ExtractMostSignificantBits();
                    uint dot0 = Vector128.Narrow(Vector128.Equals(v0, vDot), Vector128.Equals(v1, vDot)).ExtractMostSignificantBits();
                    uint dot1 = Vector128.Narrow(Vector128.Equals(v2, vDot), Vector128.Equals(v3, vDot)).ExtractMostSignificantBits();
                    dot = dot0 | (dot1 << 16);
                    altSeparator = narrowedSlash0.ExtractMostSignificantBits() | (narrowedSlash1.ExtractMostSignificantBits() << 16);
                    return separator0 | (separator1 << 16);
                }

                uint separator = 0, dotMask = 0, altSeparatorMask = 0;
                for (int i = 0; i < 32; i++)
                {
                    switch (Unsafe.Add(ref source, i))
                    {
                        case '\\':
                            separator |= 1u << i;
                            break;
                        case '/':
                            altSeparatorMask |= 1u << i;
                            separator |= 1u << i;
                            break;
                        case '.':
                            dotMask |= 1u << i;
                            break;
                    }
                }

                dot = dotMask;
                altSeparator = altSeparatorMask;
                return separator;
            }

            private static uint BitScanWindows(ref ushort source, out uint dot, out uint altSeparator, int length)
            {
                Debug.Assert((uint)(length - 1) < 31u);
                uint separator = 0, dotMask = 0, altSeparatorMask = 0;
                if (Vector256.IsHardwareAccelerated && length >= Vector256<ushort>.Count)
                {
                    int tail = length - Vector256<ushort>.Count;
                    ScanVector256Windows(ref source, 0, out uint headSeparator, out uint headDot, out uint headAlt);
                    if (tail == 0)
                    {
                        dot = headDot;
                        altSeparator = headAlt;
                        return headSeparator;
                    }

                    ScanVector256Windows(ref source, (nuint)tail, out uint tailSeparator, out uint tailDot, out uint tailAlt);
                    altSeparator = headAlt | (tailAlt << tail);
                    dot = headDot | (tailDot << tail);
                    return headSeparator | (tailSeparator << tail);
                }

                if (Vector128.IsHardwareAccelerated && length >= Vector128<ushort>.Count)
                {
                    if (length <= 2 * Vector128<ushort>.Count)
                    {
                        int tail = length - Vector128<ushort>.Count;
                        ScanVector128Windows(ref source, 0, out uint headSeparator, out uint headDot, out uint headAlt);
                        if (tail == 0)
                        {
                            dot = headDot;
                            altSeparator = headAlt;
                            return headSeparator;
                        }

                        ScanVector128Windows(ref source, (nuint)tail, out uint tailSeparator, out uint tailDot, out uint tailAlt);
                        altSeparator = headAlt | (tailAlt << tail);
                        dot = headDot | (tailDot << tail);
                        return headSeparator | (tailSeparator << tail);
                    }

                    for (int i = 0; i + Vector128<ushort>.Count < length; i += Vector128<ushort>.Count)
                    {
                        ScanVector128Windows(ref source, (nuint)i, out uint chunkSeparator, out uint chunkDot, out uint chunkAlt);
                        altSeparatorMask |= chunkAlt << i;
                        dotMask |= chunkDot << i;
                        separator |= chunkSeparator << i;
                    }

                    {
                        int offset = length - Vector128<ushort>.Count;
                        ScanVector128Windows(ref source, (nuint)offset, out uint chunkSeparator, out uint chunkDot, out uint chunkAlt);
                        altSeparator = altSeparatorMask | (chunkAlt << offset);
                        dot = dotMask | (chunkDot << offset);
                        return separator | (chunkSeparator << offset);
                    }
                }

                for (int i = 0; i < length; i++)
                {
                    switch (Unsafe.Add(ref source, i))
                    {
                        case '\\':
                            separator |= 1u << i;
                            break;
                        case '/':
                            altSeparatorMask |= 1u << i;
                            separator |= 1u << i;
                            break;
                        case '.':
                            dotMask |= 1u << i;
                            break;
                    }
                }

                altSeparator = altSeparatorMask;
                dot = dotMask;
                return separator;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void ScanVector128Windows(ref ushort source, nuint offset, out uint separator, out uint dot, out uint altSeparator)
            {
                Vector128<ushort> v = Vector128.LoadUnsafe(ref source, offset);
                Vector128<ushort> vSlash = Vector128.Equals(v, Vector128.Create((ushort)'/'));
                Vector128<ushort> vBackslash = Vector128.Equals(v, Vector128.Create((ushort)'\\'));
                Vector128<ushort> vDot = Vector128.Equals(v, Vector128.Create((ushort)'.'));
                uint compound = Vector128.Narrow(vSlash | vBackslash, vDot).ExtractMostSignificantBits();
                altSeparator = vSlash.ExtractMostSignificantBits();
                dot = compound >>> 8;
                separator = (byte)compound;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void ScanVector256Windows(ref ushort source, nuint offset, out uint separator, out uint dot, out uint altSeparator)
            {
                Vector256<ushort> v = Vector256.LoadUnsafe(ref source, offset);
                Vector256<ushort> vSlash = Vector256.Equals(v, Vector256.Create((ushort)'/'));
                Vector256<ushort> vBackslash = Vector256.Equals(v, Vector256.Create((ushort)'\\'));
                Vector256<ushort> vDot = Vector256.Equals(v, Vector256.Create((ushort)'.'));
                uint compound = Vector256.Narrow(vSlash | vBackslash, vDot).ExtractMostSignificantBits();
                altSeparator = vSlash.ExtractMostSignificantBits();
                dot = compound >>> 16;
                separator = compound & 0xFFFFu;
            }
        }
    }
}
