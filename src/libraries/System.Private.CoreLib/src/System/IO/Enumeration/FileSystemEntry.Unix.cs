// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace System.IO.Enumeration
{
    /// <summary>
    /// Lower level view of FileSystemInfo used for processing and filtering find results.
    /// </summary>
    public unsafe ref partial struct FileSystemEntry
    {
        // A reasonable size for a decoding buffer. If it's not enough, we fall back to allocating a string.
        // Some filesystem can have filenames larger than that.
        private const int DecodedNameBufferLength = 256;
        private Interop.Sys.DirectoryEntry _directoryEntry;
        private IntPtr _directoryHandle;
        private bool _isDirectory;
        private FileStatus _status;
        private Span<char> _pathBuffer;
        private ReadOnlySpan<char> _fullPath;
        private ReadOnlySpan<char> _fileName;
        private FileNameBuffer _fileNameBuffer;

        [InlineArray(DecodedNameBufferLength)]
        private struct FileNameBuffer
        {
            internal char _char0;
        }

        internal static FileAttributes Initialize(
            ref FileSystemEntry entry,
            IntPtr directoryHandle,
            Interop.Sys.DirectoryEntry directoryEntry,
            ReadOnlySpan<char> directory,
            ReadOnlySpan<char> rootDirectory,
            ReadOnlySpan<char> originalRootDirectory,
            Span<char> pathBuffer)
        {
            entry._directoryHandle = directoryHandle;
            entry._directoryEntry = directoryEntry;
            entry.Directory = directory;
            entry.RootDirectory = rootDirectory;
            entry.OriginalRootDirectory = originalRootDirectory;
            entry._pathBuffer = pathBuffer;
            entry._fullPath = ReadOnlySpan<char>.Empty;
            entry._fileName = ReadOnlySpan<char>.Empty;
            entry._isDirectory = false;
            entry._status.InvalidateCaches();

            bool isDirectory = directoryEntry.InodeType == Interop.Sys.NodeType.DT_DIR;
            bool isSymlink   = directoryEntry.InodeType == Interop.Sys.NodeType.DT_LNK;
            bool isUnknown   = directoryEntry.InodeType == Interop.Sys.NodeType.DT_UNKNOWN;

            if (isDirectory)
            {
                entry._isDirectory = true;
            }
            else if (isSymlink)
            {
                entry.EnsureStatusInitialized();
                entry._isDirectory = entry._status.IsDirectory(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
            else if (isUnknown)
            {
                entry.EnsureStatusInitialized();
                entry._isDirectory = entry._status.IsDirectory(ReadOnlySpan<char>.Empty, continueOnError: true);
                if (entry._status.IsSymbolicLink(ReadOnlySpan<char>.Empty, continueOnError: true))
                {
                    entry._directoryEntry.InodeType = Interop.Sys.NodeType.DT_LNK;
                }
            }

            FileAttributes attributes = default;
            if (entry.IsSymbolicLink)
                attributes |= FileAttributes.ReparsePoint;
            if (entry.IsDirectory)
                attributes |= FileAttributes.Directory;

            return attributes;
        }

        private void EnsureStatusInitialized()
        {
            if (!_status.IsInitialized && _directoryHandle != IntPtr.Zero && _directoryEntry.Name != null)
            {
                _status.RefreshCaches(_directoryHandle, _directoryEntry.Name);
            }
        }

        private ReadOnlySpan<char> FullPath
        {
            get
            {
                if (_fullPath.Length == 0)
                {
                    Debug.Assert(Directory.Length + FileName.Length < _pathBuffer.Length,
                        $"directory ({Directory.Length} chars) & name ({Directory.Length} chars) too long for buffer ({_pathBuffer.Length} chars)");
                    Path.TryJoin(Directory, FileName, _pathBuffer, out int charsWritten);
                    Debug.Assert(charsWritten > 0, "didn't write any chars to buffer");
                    _fullPath = _pathBuffer.Slice(0, charsWritten);
                }
                return _fullPath;
            }
        }

        public ReadOnlySpan<char> FileName
        {
            get
            {
                if (_directoryEntry.NameLength != 0 && _fileName.Length == 0)
                {
                    // Use unsafe API to create the Span to allow it to escape. It is safe as long as
                    // the whole FileSystemEntry is never copied.
                    Span<char> buffer = MemoryMarshal.CreateSpan(ref _fileNameBuffer._char0, DecodedNameBufferLength);
                    _fileName = _directoryEntry.GetName(buffer);
                }

                return _fileName;
            }
        }

        /// <summary>
        /// The full path of the directory this entry resides in.
        /// </summary>
        public ReadOnlySpan<char> Directory { get; private set; }

        /// <summary>
        /// The full path of the root directory used for the enumeration.
        /// </summary>
        public ReadOnlySpan<char> RootDirectory { get; private set; }

        /// <summary>
        /// The root directory for the enumeration as specified in the constructor.
        /// </summary>
        public ReadOnlySpan<char> OriginalRootDirectory { get; private set; }

        // Windows never fails getting attributes, length, or time as that information comes back
        // with the native enumeration struct. As such we must not throw here.
        public FileAttributes Attributes
        {
            get
            {
                EnsureStatusInitialized();
                FileAttributes attributes = _status.GetAttributes(ReadOnlySpan<char>.Empty, FileName, continueOnError: true);
                if (attributes != (FileAttributes)(-1))
                {
                    return attributes;
                }

                // File was removed before we retrieved attributes.
                // Return what we know.
                attributes = default;

                if (IsSymbolicLink)
                    attributes |= FileAttributes.ReparsePoint;

                if (IsDirectory)
                    attributes |= FileAttributes.Directory;

                if (FileStatus.IsNameHidden(FileName))
                    attributes |= FileAttributes.Hidden;

                return attributes != default ? attributes : FileAttributes.Normal;
            }
        }

        public long Length
        {
            get
            {
                EnsureStatusInitialized();
                return _status.GetLength(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
        }

        public DateTimeOffset CreationTimeUtc
        {
            get
            {
                EnsureStatusInitialized();
                return _status.GetCreationTime(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
        }

        public DateTimeOffset LastAccessTimeUtc
        {
            get
            {
                EnsureStatusInitialized();
                return _status.GetLastAccessTime(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
        }

        public DateTimeOffset LastWriteTimeUtc
        {
            get
            {
                EnsureStatusInitialized();
                return _status.GetLastWriteTime(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
        }

        public bool IsHidden => _status.IsFileSystemEntryHidden(_directoryHandle, _directoryEntry.Name, FileName);

        internal bool IsReadOnly
        {
            get
            {
                EnsureStatusInitialized();
                return _status.IsReadOnly(ReadOnlySpan<char>.Empty, continueOnError: true);
            }
        }

        public bool IsDirectory => _isDirectory;
        internal bool IsSymbolicLink => _directoryEntry.InodeType == Interop.Sys.NodeType.DT_LNK;

        public FileSystemInfo ToFileSystemInfo()
        {
            EnsureStatusInitialized();
            string fullPath = ToFullPath();
            return FileSystemInfo.Create(fullPath, new string(FileName), _isDirectory, ref _status);
        }

        /// <summary>
        /// Returns the full path of the find result.
        /// </summary>
        public string ToFullPath() =>
            new string(FullPath);

        private static string Join(
            ReadOnlySpan<char> originalRootDirectory,
            ReadOnlySpan<char> relativePath,
            ReadOnlySpan<char> fileName) =>
            Path.Join(originalRootDirectory, relativePath, fileName);
    }
}
