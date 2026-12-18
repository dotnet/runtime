// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ConstrainedExecution;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.IO.Enumeration
{
    /// <summary>Enumerates the file system elements of the provided type that are being searched and filtered by a <see cref="FileSystemEnumerable{T}" />.</summary>
    public abstract partial class FileSystemEnumerator<TResult> : CriticalFinalizerObject, IEnumerator<TResult>
    {
        private const int StandardBufferSize = 4096;

        // We need to have enough room for at least a single entry. The filename alone can be 512 bytes, we'll ensure we have
        // a reasonable buffer for all of the other metadata as well.
        private const int MinimumBufferSize = 1024;

        private readonly string _originalRootDirectory;
        private readonly string _rootDirectory;
        private readonly EnumerationOptions _options;
        private readonly string? _expression;

        private readonly object _lock = new object();

        private unsafe Interop.NtDll.FILE_FULL_DIR_INFORMATION* _entry;
        private TResult? _current;

        private unsafe void* _buffer;
        private int _bufferLength;
        private IntPtr _directoryHandle;
        private string? _currentPath;
        private bool _lastEntryFound;
        private Queue<(IntPtr Handle, string Path, int RemainingDepth)>? _pending;
        private bool _isFirstGetData = true;

        /// <summary>
        /// Encapsulates a find operation.
        /// </summary>
        /// <param name="directory">The directory to search in.</param>
        /// <param name="isNormalized">Whether the directory path is already normalized or not.</param>
        /// <param name="options">Enumeration options to use.</param>
        /// <param name="expression">The search expression to potentially use for OS-level filtering (Windows only).</param>
        internal FileSystemEnumerator(string directory, bool isNormalized, EnumerationOptions? options, string? expression) :
            this(directory, isNormalized, options)
        {
            if (_options.RecurseSubdirectories)
            {
                // We can never filter when recursing, as we need to find all subdirectories to recurse into them.
                expression = null;
            }
            else if (expression is not null)
            {
                // We need to ensure that the expression is prepped to be used as an NtQueryDirectoryFile filter.
                // If the match type is simple, we need to escape the special DOS wildcard characters. If it is
                // DOS style, the characters have already been escaped in the FileSystemEnumerableFactory.

                if (expression.Length > 255 || expression is "*" or "." or "..")
                {
                    // Don't allow expressions longer than the maximum filename length. This comes back as
                    // STATUS_INVALID_PARAMETER from NtQueryDirectoryFile. We could catch that there, but
                    // don't want to mask other bad parameter issues.
                    //
                    // Also, an expression of "*" is pointless as a filter- it matches everything. "*.*"
                    // should have been converted to "*" already in the case of MatchType.Win32.
                    //
                    // Finally, "." and ".." are invalid filter names on their own, but we allow you to see
                    // these entries if you specifically ask via EnumerationOptions.ReturnSpecialDirectories.
                    expression = null;
                }
                else if (_options.MatchType == MatchType.Simple)
                {
                    expression = FileSystemName.EscapeExpression(expression);
                }
            }

            _expression = expression;
        }

        private void Init()
        {
            // We need to initialize the directory handle up front to ensure
            // we immediately throw IO exceptions for missing directory/etc.
            _directoryHandle = CreateDirectoryHandle(_rootDirectory);
            if (_directoryHandle == IntPtr.Zero)
                _lastEntryFound = true;

            _currentPath = _rootDirectory;

            int requestedBufferSize = _options.BufferSize;
            _bufferLength = requestedBufferSize <= 0 ? StandardBufferSize
                : Math.Max(MinimumBufferSize, requestedBufferSize);

            try
            {
                // NtQueryDirectoryFile needs its buffer to be 64bit aligned to work
                // successfully with FileFullDirectoryInformation.
                // SAFETY: To be audited
                unsafe
                {
                    _buffer = NativeMemory.Alloc((nuint)_bufferLength);
                }
            }
            catch
            {
                // Close the directory handle right away if we fail to allocate
                CloseDirectoryHandle();
                throw;
            }
        }

        /// <summary>
        /// Fills the buffer with the next set of data.
        /// </summary>
        /// <returns>'true' if new data was found</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool GetData()
        {
            Debug.Assert(_directoryHandle != (IntPtr)(-1) && _directoryHandle != IntPtr.Zero && !_lastEntryFound);

            Interop.NtDll.IO_STATUS_BLOCK statusBlock;
            int status;
            fixed (char* pBuffer = _expression)
            {
                Interop.UNICODE_STRING* fileNamePtr = null;
                Interop.UNICODE_STRING fileNameStruct = default;

                // On the first call for each directory, check if we can use the expression as an OS-level filter hint.
                // All results will still be validated in managed code, as the OS filtering may be looser than what .NET expects.
                // We cannot use OS filtering when recursing, as the filter would exclude subdirectories that don't match the pattern.
                if (_isFirstGetData)
                {
                    _isFirstGetData = false;
                    if (_expression is not null)
                    {
                        fileNameStruct.Length = fileNameStruct.MaximumLength = (ushort)(_expression.Length * sizeof(char));
                        fileNameStruct.Buffer = (IntPtr)pBuffer;
                        fileNamePtr = &fileNameStruct;
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    status = Interop.NtDll.NtQueryDirectoryFile(
                        FileHandle: _directoryHandle,
                        Event: IntPtr.Zero,
                        ApcRoutine: IntPtr.Zero,
                        ApcContext: IntPtr.Zero,
                        IoStatusBlock: &statusBlock,
                        FileInformation: _buffer,
                        Length: (uint)_bufferLength,
                        FileInformationClass: Interop.NtDll.FILE_INFORMATION_CLASS.FileFullDirectoryInformation,
                        ReturnSingleEntry: Interop.BOOLEAN.FALSE,
                        FileName: fileNamePtr,
                        RestartScan: Interop.BOOLEAN.FALSE);
                }
            }

            switch ((uint)status)
            {
                case Interop.StatusOptions.STATUS_SUCCESS:
                    Debug.Assert(statusBlock.Information.ToInt64() != 0);
                    return true;
                case Interop.StatusOptions.STATUS_NO_MORE_FILES:
                // FILE_NOT_FOUND can occur when there are NO files in a volume root (usually there are hidden system files).
                case Interop.StatusOptions.STATUS_FILE_NOT_FOUND:
                // STATUS_OBJECT_NAME_NOT_FOUND occurs when an OS-level filter (FileName) is passed to NtQueryDirectoryFile
                // and nothing matches. Most file systems report this as STATUS_NO_SUCH_FILE (handled above as
                // STATUS_FILE_NOT_FOUND), but some- particularly read-only or virtual file systems- report it as
                // STATUS_OBJECT_NAME_NOT_FOUND instead. We can't know which file system driver a given directory is on. The
                // directory handle was already opened successfully, so this can only mean the filter matched nothing; treat
                // it the same as no matches.
                case Interop.StatusOptions.STATUS_OBJECT_NAME_NOT_FOUND:
                // STATUS_OBJECT_NAME_INVALID is returned when the FileName has characters the filesystem doesn't like. They
                // never would have matched manually filtering the current directory, so we'll return no matches. It is
                // better to let Windows tell us that we have an invalid name as opposed to guessing. We can't know which
                // file system driver a given directory is going to be on- could even be a Unix type file system.
                //
                // This is also the error given back when trying to filter for "." or "..".
                case Interop.StatusOptions.STATUS_OBJECT_NAME_INVALID:
                    DirectoryFinished();
                    return false;
                default:
                    int error = (int)Interop.NtDll.RtlNtStatusToDosError(status);

                    // Note that there are many NT status codes that convert to ERROR_ACCESS_DENIED.
                    if ((error == Interop.Errors.ERROR_ACCESS_DENIED && _options.IgnoreInaccessible) || ContinueOnError(error))
                    {
                        DirectoryFinished();
                        return false;
                    }
                    throw Win32Marshal.GetExceptionForWin32Error(error, _currentPath);
            }
        }

        private IntPtr CreateRelativeDirectoryHandle(ReadOnlySpan<char> relativePath, string fullPath)
        {
            uint status;
            IntPtr handle;
            // SAFETY: To be audited
            unsafe
            {
                (status, handle) = Interop.NtDll.CreateFile(
                    relativePath,
                    _directoryHandle,
                    Interop.NtDll.CreateDisposition.FILE_OPEN,
                    Interop.NtDll.DesiredAccess.FILE_LIST_DIRECTORY | Interop.NtDll.DesiredAccess.SYNCHRONIZE,
                    createOptions: Interop.NtDll.CreateOptions.FILE_SYNCHRONOUS_IO_NONALERT | Interop.NtDll.CreateOptions.FILE_DIRECTORY_FILE
                        | Interop.NtDll.CreateOptions.FILE_OPEN_FOR_BACKUP_INTENT);
            }

            switch (status)
            {
                case Interop.StatusOptions.STATUS_SUCCESS:
                    return handle;
                default:
                    // Note that there are numerous cases where multiple NT status codes convert to a single Win32 System Error codes,
                    // such as ERROR_ACCESS_DENIED. As we want to replicate Win32 handling/reporting and the mapping isn't documented,
                    // we should always do our logic on the converted code, not the NTSTATUS.

                    int error = (int)Interop.NtDll.RtlNtStatusToDosError((int)status);

                    if (ContinueOnDirectoryError(error, ignoreNotFound: true))
                    {
                        return IntPtr.Zero;
                    }

                    throw Win32Marshal.GetExceptionForWin32Error(error, fullPath);
            }
        }

        private void CloseDirectoryHandle()
        {
            // As handles can be reused we want to be extra careful to close handles only once
            IntPtr handle = Interlocked.Exchange(ref _directoryHandle, IntPtr.Zero);
            if (handle != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Kernel32.CloseHandle(handle);
                }
            }
        }

        /// <summary>
        /// Simple wrapper to allow creating a file handle for an existing directory.
        /// </summary>
        private IntPtr CreateDirectoryHandle(string path, bool ignoreNotFound = false)
        {
            IntPtr handle = Interop.Kernel32.CreateFile_IntPtr(
                path,
                Interop.Kernel32.FileOperations.FILE_LIST_DIRECTORY,
                FileShare.ReadWrite | FileShare.Delete,
                FileMode.Open,
                Interop.Kernel32.FileOperations.FILE_FLAG_BACKUP_SEMANTICS);

            if (handle == IntPtr.Zero || handle == (IntPtr)(-1))
            {
                int error = Marshal.GetLastPInvokeError();

                if (ContinueOnDirectoryError(error, ignoreNotFound))
                {
                    return IntPtr.Zero;
                }

                if (error == Interop.Errors.ERROR_FILE_NOT_FOUND)
                {
                    // Historically we throw directory not found rather than file not found
                    error = Interop.Errors.ERROR_PATH_NOT_FOUND;
                }

                throw Win32Marshal.GetExceptionForWin32Error(error, path);
            }

            return handle;
        }

        private bool ContinueOnDirectoryError(int error, bool ignoreNotFound)
        {
            // Directories can be removed (ERROR_FILE_NOT_FOUND) or replaced with a file of the same name (ERROR_DIRECTORY) while
            // we are enumerating. The only reasonable way to handle this is to simply move on. There is no such thing as a "true"
            // snapshot of filesystem state- our "snapshot" will consider the name non-existent in this rare case.

            return (ignoreNotFound && (error == Interop.Errors.ERROR_FILE_NOT_FOUND || error == Interop.Errors.ERROR_PATH_NOT_FOUND || error == Interop.Errors.ERROR_DIRECTORY))
                || (error == Interop.Errors.ERROR_ACCESS_DENIED && _options.IgnoreInaccessible)
                || ContinueOnError(error);
        }

        /// <summary>Advances the enumerator to the next item of the <see cref="FileSystemEnumerator{T}" />.</summary>
        /// <returns><see langword="true" /> if the enumerator successfully advanced to the next item; <see langword="false" /> if the end of the enumerator has been passed.</returns>
        public bool MoveNext()
        {
            if (_lastEntryFound)
                return false;

            FileSystemEntry entry = default;

            lock (_lock)
            {
                if (_lastEntryFound)
                    return false;

                do
                {
                    FindNextEntry();
                    if (_lastEntryFound)
                        return false;

                    // Calling the constructor inside the try block would create a second instance on the stack.
                    // SAFETY: To be audited
                    unsafe
                    {
                        FileSystemEntry.Initialize(ref entry, _entry, _currentPath.AsSpan(), _rootDirectory.AsSpan(), _originalRootDirectory.AsSpan());
                    }

                    // Skip specified attributes
                    // SAFETY: To be audited
                    unsafe
                    {
                        if ((_entry->FileAttributes & _options.AttributesToSkip) != 0)
                            continue;
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if ((_entry->FileAttributes & FileAttributes.Directory) != 0)
                        {
                            // Subdirectory found
                            if (!(_entry->FileName.Length > 2 || _entry->FileName[0] != '.' || (_entry->FileName.Length == 2 && _entry->FileName[1] != '.')))
                            {
                                // "." or "..", don't process unless the option is set
                                if (!_options.ReturnSpecialDirectories)
                                    continue;
                            }
                            else if (_options.RecurseSubdirectories && _remainingRecursionDepth > 0 && ShouldRecurseIntoEntry(ref entry))
                            {
                                // Recursion is on and the directory was accepted, Queue it
                                string subDirectory = Path.Join(_currentPath.AsSpan(), _entry->FileName);
                                IntPtr subDirectoryHandle = CreateRelativeDirectoryHandle(_entry->FileName, subDirectory);
                                if (subDirectoryHandle != IntPtr.Zero)
                                {
                                    try
                                    {
                                        _pending ??= new Queue<(IntPtr, string, int)>();
                                        _pending.Enqueue((subDirectoryHandle, subDirectory, _remainingRecursionDepth - 1));
                                    }
                                    catch
                                    {
                                        // Couldn't queue the handle, close it and rethrow
                                        Interop.Kernel32.CloseHandle(subDirectoryHandle);
                                        throw;
                                    }
                                }
                            }
                        }
                    }

                    if (ShouldIncludeEntry(ref entry))
                    {
                        _current = TransformEntry(ref entry);
                        return true;
                    }
                } while (true);
            }
        }

        private void FindNextEntry()
        {
            // SAFETY: To be audited
            unsafe
            {
                _entry = Interop.NtDll.FILE_FULL_DIR_INFORMATION.GetNextInfo(_entry);
            }
            // SAFETY: To be audited
            unsafe
            {
                if (_entry != null)
                    return;
            }

            // We need more data
            if (GetData())
            {
                // SAFETY: To be audited
                unsafe
                {
                    _entry = (Interop.NtDll.FILE_FULL_DIR_INFORMATION*)_buffer;
                }
            }
        }

        private bool DequeueNextDirectory()
        {
            if (_pending == null || _pending.Count == 0)
                return false;

            (_directoryHandle, _currentPath, _remainingRecursionDepth) = _pending.Dequeue();
            _isFirstGetData = true;
            return true;
        }

        private void InternalDispose(bool disposing)
        {
            // It is possible to fail to allocate the lock, but the finalizer will still run
            if (_lock != null)
            {
                lock (_lock)
                {
                    _lastEntryFound = true;

                    CloseDirectoryHandle();

                    if (_pending != null)
                    {
                        while (_pending.Count > 0)
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Interop.Kernel32.CloseHandle(_pending.Dequeue().Handle);
                            }
                        }
                        _pending = null;
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if (_buffer != null)
                        {
                            NativeMemory.Free(_buffer);
                        }

                        _buffer = null;
                    }
                }
            }

            Dispose(disposing);
        }
    }
}
