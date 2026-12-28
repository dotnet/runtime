// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Strategies;
using System.Runtime.InteropServices;
using System.Threading;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafeFileHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private const FileOptions UninitializedOptions = (FileOptions)(-1);
        private long _length = -1; // negative means that hasn't been fetched.
        private bool _lengthCanBeCached; // file has been opened for reading and not shared for writing.
        private FileOptions _fileOptions = UninitializedOptions;

        public SafeFileHandle() : base(true)
        {
        }

        internal void DisposeAndCheckForError() => Dispose();

        public static unsafe partial void CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, bool asyncRead, bool asyncWrite)
        {
            Interop.Kernel32.SECURITY_ATTRIBUTES securityAttributes = Interop.Kernel32.SECURITY_ATTRIBUTES.Create();
            SafeFileHandle? tempReadHandle;
            SafeFileHandle? tempWriteHandle;

            // When neither end is async, use the simple CreatePipe API
            if (!asyncRead && !asyncWrite)
            {
                bool ret = Interop.Kernel32.CreatePipe(out tempReadHandle, out tempWriteHandle, ref securityAttributes, 0);
                if (!ret)
                {
                    throw new Win32Exception();
                }

                Debug.Assert(!tempReadHandle.IsInvalid);
                Debug.Assert(!tempWriteHandle.IsInvalid);

                tempReadHandle._fileOptions = FileOptions.None;
                tempWriteHandle._fileOptions = FileOptions.None;
            }
            else
            {
                // When one or both ends are async, use named pipes to support async I/O.

                // From https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-createnamedpipea#remarks:
                // "Windows 10, version 1709:  Pipes are only supported within an app-container; ie,
                // from one UWP process to another UWP process that's part of the same app.
                // Also, named pipes must use the syntax \\.\pipe\LOCAL\ for the pipe name."
                // That is why we use "LOCAL" namespace for the pipe name,
                // so that it works in AppContainer and outside of it.
                string pipeName = $@"\\.\pipe\LOCAL\dotnet_{Guid.NewGuid():N}";

                // Security: CreatePipe passes a NULL security descriptor to NtCreateNamedPipeFile, so the kernel
                // applies the token's TokenDefaultDacl. CreateNamedPipe with a NULL security descriptor ignores
                // TokenDefaultDacl and applies a hardcoded default DACL instead, which can deny Open() below
                // under restricted tokens whose TokenDefaultDacl was configured to allow access.
                // Query the effective token's TokenDefaultDacl and pass it explicitly to match CreatePipe.

                // Determine the open mode for the read end
                int openMode = (int)Interop.Kernel32.PipeOptions.PIPE_ACCESS_INBOUND |
                               Interop.Kernel32.FileOperations.FILE_FLAG_FIRST_PIPE_INSTANCE; // Only one can be created with this name

                if (asyncRead)
                {
                    openMode |= Interop.Kernel32.FileOperations.FILE_FLAG_OVERLAPPED; // Asynchronous I/O
                }

                const int pipeMode = (int)(Interop.Kernel32.PipeOptions.PIPE_TYPE_BYTE | Interop.Kernel32.PipeOptions.PIPE_READMODE_BYTE); // Data is read from the pipe as a stream of bytes

                const int DefaultDaclBufferSize =
#if DEBUG
                    16; // Intentionally small to exercise the ERROR_INSUFFICIENT_BUFFER fallback in Debug builds
#else
                    256;
#endif

                nint* stackBuffer = stackalloc nint[DefaultDaclBufferSize / nint.Size];
                nint* sd = stackalloc nint[Interop.Advapi32.SECURITY_DESCRIPTOR_MIN_LENGTH / nint.Size];
                nint heapBuffer = 0;
                tempReadHandle = null;

                try
                {
                    TryInitializeDefaultDaclSecurityAttributes(stackBuffer, DefaultDaclBufferSize, sd, ref securityAttributes, out heapBuffer);

                    tempReadHandle = Interop.Kernel32.CreateNamedPipeFileHandle(
                        pipeName,
                        openMode,
                        pipeMode,
                        maxInstances: 1, // we don't want anybody else to open this pipe
                        outBufferSize: 0, // unused (we use it only for reading)
                        inBufferSize: 4 * 4096, // CreatePipe uses a 4096 buffer by default, we use bigger buffer for better performance
                        defaultTimeout: (int)TimeSpan.FromSeconds(120).TotalMilliseconds, // same as the default for CreatePipe
                        ref securityAttributes);

                    if (tempReadHandle.IsInvalid)
                    {
                        throw new Win32Exception();
                    }

                    tempReadHandle._fileOptions = asyncRead ? FileOptions.Asynchronous : FileOptions.None;
                    FileOptions writeOptions = asyncWrite ? FileOptions.Asynchronous : FileOptions.None;
                    tempWriteHandle = Open(pipeName, FileMode.Open, FileAccess.Write, FileShare.Read, writeOptions, preallocationSize: 0);
                }
                catch
                {
                    tempReadHandle?.Dispose();

                    throw;
                }
                finally
                {
                    if (heapBuffer != 0)
                    {
                        Marshal.FreeHGlobal(heapBuffer);
                    }
                }
            }

            readHandle = tempReadHandle;
            writeHandle = tempWriteHandle;
        }

        private static unsafe void TryInitializeDefaultDaclSecurityAttributes(
            nint* stackBuffer,
            uint stackBufferByteLength,
            nint* securityDescriptor,
            ref Interop.Kernel32.SECURITY_ATTRIBUTES securityAttributes,
            out nint heapBuffer)
        {
            const nint CurrentThreadEffectiveToken = -6; // GetCurrentThreadEffectiveToken() pseudo-handle

            heapBuffer = 0;

            void* tokenInfo = stackBuffer;
            bool hasDefaultDacl = Interop.Advapi32.GetTokenInformation(
                CurrentThreadEffectiveToken,
                (uint)Interop.Advapi32.TOKEN_INFORMATION_CLASS.TokenDefaultDacl,
                (nint)tokenInfo,
                stackBufferByteLength,
                out uint returnLength);

            if (!hasDefaultDacl && Marshal.GetLastPInvokeError() == Interop.Errors.ERROR_INSUFFICIENT_BUFFER && returnLength > 0)
            {
                heapBuffer = Marshal.AllocHGlobal((nint)returnLength);
                tokenInfo = (void*)heapBuffer;
                hasDefaultDacl = Interop.Advapi32.GetTokenInformation(
                    CurrentThreadEffectiveToken,
                    (uint)Interop.Advapi32.TOKEN_INFORMATION_CLASS.TokenDefaultDacl,
                    (nint)tokenInfo,
                    returnLength,
                    out _);
            }

            if (hasDefaultDacl)
            {
                nint defaultDacl = *(nint*)tokenInfo;
                if (defaultDacl != 0 &&
                    Interop.Advapi32.InitializeSecurityDescriptor((nint)securityDescriptor, Interop.Advapi32.SECURITY_DESCRIPTOR_REVISION) &&
                    Interop.Advapi32.SetSecurityDescriptorDacl((nint)securityDescriptor, bDaclPresent: true, defaultDacl, bDaclDefaulted: false))
                {
                    securityAttributes = Interop.Kernel32.SECURITY_ATTRIBUTES.Create(securityDescriptor);
                }
            }
        }

        public bool IsAsync => (GetFileOptions() & FileOptions.Asynchronous) != 0;

        internal bool IsNoBuffering => (GetFileOptions() & FileStreamHelpers.NoBuffering) != 0;

        internal ThreadPoolBoundHandle? ThreadPoolBinding { get; set; }

        internal bool TryGetCachedLength(out long cachedLength)
        {
            cachedLength = _length;
            return _lengthCanBeCached && cachedLength >= 0;
        }

        internal static SafeFileHandle Open(string fullPath, FileMode mode, FileAccess access, FileShare share, FileOptions options, long preallocationSize, UnixFileMode? unixCreateMode = null)
        {
            Debug.Assert(!unixCreateMode.HasValue);

            using (DisableMediaInsertionPrompt.Create())
            {
                // we don't use NtCreateFile as there is no public and reliable way
                // of converting DOS to NT file paths (RtlDosPathNameToRelativeNtPathName_U_WithStatus is not documented)
                SafeFileHandle fileHandle = CreateFile(fullPath, mode, access, share, options);

                if (preallocationSize > 0)
                {
                    Preallocate(fullPath, preallocationSize, fileHandle);
                }

                if ((options & FileOptions.Asynchronous) != 0)
                {
                    // the handle has not been exposed yet, so we don't need to acquire a lock
                    fileHandle.InitThreadPoolBinding();
                }

                return fileHandle;
            }
        }

        private static unsafe SafeFileHandle CreateFile(string fullPath, FileMode mode, FileAccess access, FileShare share, FileOptions options)
        {
            Interop.Kernel32.SECURITY_ATTRIBUTES secAttrs = Interop.Kernel32.SECURITY_ATTRIBUTES.Create((share & FileShare.Inheritable) != 0);

            int fAccess =
                ((access & FileAccess.Read) == FileAccess.Read ? Interop.Kernel32.GenericOperations.GENERIC_READ : 0) |
                ((access & FileAccess.Write) == FileAccess.Write ? Interop.Kernel32.GenericOperations.GENERIC_WRITE : 0);

            // Our Inheritable bit was stolen from Windows, but should be set in
            // the security attributes class.  Don't leave this bit set.
            share &= ~FileShare.Inheritable;

            // Must use a valid Win32 constant here...
            if (mode == FileMode.Append)
            {
                mode = FileMode.OpenOrCreate;
            }

            int flagsAndAttributes = (int)options;

            // For mitigating local elevation of privilege attack through named pipes
            // make sure we always call CreateFile with SECURITY_ANONYMOUS so that the
            // named pipe server can't impersonate a high privileged client security context
            // (note that this is the effective default on CreateFile2)
            flagsAndAttributes |= (Interop.Kernel32.SecurityOptions.SECURITY_SQOS_PRESENT | Interop.Kernel32.SecurityOptions.SECURITY_ANONYMOUS);

            SafeFileHandle fileHandle = Interop.Kernel32.CreateFile(fullPath, fAccess, share, &secAttrs, mode, flagsAndAttributes, IntPtr.Zero);
            if (fileHandle.IsInvalid)
            {
                // Return a meaningful exception with the full path.

                // NT5 oddity - when trying to open "C:\" as a Win32FileStream,
                // we usually get ERROR_PATH_NOT_FOUND from the OS.  We should
                // probably be consistent w/ every other directory.
                int errorCode = Marshal.GetLastPInvokeError();

                if (errorCode == Interop.Errors.ERROR_PATH_NOT_FOUND && fullPath!.Length == PathInternal.GetRootLength(fullPath))
                {
                    errorCode = Interop.Errors.ERROR_ACCESS_DENIED;
                }

                fileHandle.Dispose();
                throw Win32Marshal.GetExceptionForWin32Error(errorCode, fullPath);
            }

            fileHandle._path = fullPath;
            fileHandle._fileOptions = options;
            fileHandle._lengthCanBeCached = (share & FileShare.Write) == 0 && (access & FileAccess.Write) == 0;
            return fileHandle;
        }

        private static unsafe void Preallocate(string fullPath, long preallocationSize, SafeFileHandle fileHandle)
        {
            var allocationInfo = new Interop.Kernel32.FILE_ALLOCATION_INFO
            {
                AllocationSize = preallocationSize
            };

            if (!Interop.Kernel32.SetFileInformationByHandle(
                fileHandle,
                Interop.Kernel32.FileAllocationInfo,
                &allocationInfo,
                (uint)sizeof(Interop.Kernel32.FILE_ALLOCATION_INFO)))
            {
                int errorCode = Marshal.GetLastPInvokeError();

                // Only throw for errors that indicate there is not enough space or the file is too large.
                // SetFileInformationByHandle fails with ERROR_DISK_FULL when the size is disallowed by filesystem,
                // such as >4GB on a FAT32 volume, and with ERROR_INVALID_PARAMETER on NTFS when the requested
                // allocation size exceeds the maximum file size supported by the filesystem or volume configuration.
                if (errorCode is Interop.Errors.ERROR_DISK_FULL or
                    Interop.Errors.ERROR_FILE_TOO_LARGE or
                    Interop.Errors.ERROR_INVALID_PARAMETER)
                {
                    fileHandle.Dispose();

                    // Delete the file we've created.
                    Interop.Kernel32.DeleteFile(fullPath);

                    throw new IOException(SR.Format(errorCode == Interop.Errors.ERROR_DISK_FULL
                                                        ? SR.IO_DiskFull_Path_AllocationSize
                                                        : SR.IO_FileTooLarge_Path_AllocationSize,
                                            fullPath, preallocationSize), Win32Marshal.MakeHRFromErrorCode(errorCode));
                }
            }
        }

        internal void EnsureThreadPoolBindingInitialized()
        {
            if (IsAsync && ThreadPoolBinding == null)
            {
                Init();
            }

            void Init() // moved to a separate method so EnsureThreadPoolBindingInitialized can be inlined
            {
                lock (this)
                {
                    if (ThreadPoolBinding == null)
                    {
                        InitThreadPoolBinding();
                    }
                }
            }
        }

        private void InitThreadPoolBinding()
        {
            Debug.Assert(IsAsync);

            // This is necessary for async IO using IO Completion ports via our
            // managed Threadpool API's.  This (theoretically) calls the OS's
            // BindIoCompletionCallback method, and passes in a stub for the
            // LPOVERLAPPED_COMPLETION_ROUTINE.  This stub looks at the Overlapped
            // struct for this request and gets a delegate to a managed callback
            // from there, which it then calls on a threadpool thread.  (We allocate
            // our native OVERLAPPED structs 2 pointers too large and store EE state
            // & GC handles there, one to an IAsyncResult, the other to a delegate.)
            try
            {
                ThreadPoolBinding = ThreadPoolBoundHandle.BindHandle(this);
            }
            catch (ArgumentException ex)
            {
                if (OwnsHandle)
                {
                    // We should close the handle so that the handle is not open until SafeFileHandle GC
                    Dispose();
                }

                throw new IOException(SR.IO_BindHandleFailed, ex);
            }
        }

        internal unsafe FileOptions GetFileOptions()
        {
            FileOptions fileOptions = _fileOptions;
            if (fileOptions != UninitializedOptions)
            {
                return fileOptions;
            }

            Interop.NtDll.CreateOptions options;
            int ntStatus = Interop.NtDll.NtQueryInformationFile(
                FileHandle: this,
                IoStatusBlock: out _,
                FileInformation: &options,
                Length: sizeof(uint),
                FileInformationClass: Interop.NtDll.FileModeInformation);

            if (ntStatus != Interop.StatusOptions.STATUS_SUCCESS)
            {
                int error = (int)Interop.NtDll.RtlNtStatusToDosError(ntStatus);
                throw Win32Marshal.GetExceptionForWin32Error(error);
            }

            FileOptions result = FileOptions.None;

            if ((options & (Interop.NtDll.CreateOptions.FILE_SYNCHRONOUS_IO_ALERT | Interop.NtDll.CreateOptions.FILE_SYNCHRONOUS_IO_NONALERT)) == 0)
            {
                result |= FileOptions.Asynchronous;
            }
            if ((options & Interop.NtDll.CreateOptions.FILE_WRITE_THROUGH) != 0)
            {
                result |= FileOptions.WriteThrough;
            }
            if ((options & Interop.NtDll.CreateOptions.FILE_RANDOM_ACCESS) != 0)
            {
                result |= FileOptions.RandomAccess;
            }
            if ((options & Interop.NtDll.CreateOptions.FILE_SEQUENTIAL_ONLY) != 0)
            {
                result |= FileOptions.SequentialScan;
            }
            if ((options & Interop.NtDll.CreateOptions.FILE_DELETE_ON_CLOSE) != 0)
            {
                result |= FileOptions.DeleteOnClose;
            }
            if ((options & Interop.NtDll.CreateOptions.FILE_NO_INTERMEDIATE_BUFFERING) != 0)
            {
                result |= FileStreamHelpers.NoBuffering;
            }

            return _fileOptions = result;
        }

        // We need to figure out whether given file is seekable or not.
        // The options that were considered:
        // 1. Using SetFilePointerEx to move by 0 from current position:
        //  - It can succeed for non-seekable files (pipes, sockets) opened for sync IO,
        //  - It can fail for non-seekable files (pipes, sockets) opened for async IO.
        // 2. Using Type property which internally uses GetFileType and then GetNamedPipeInfo to distinguish pipes from sockets.
        // GetNamedPipeInfo requires GENERIC_READ or GENERIC_WRITE and FILE_READ_ATTRIBUTES access.
        // There are valid scenarios like CreateNamedPipeW(PIPE_ACCESS_OUTBOUND) where GetNamedPipeInfo fails with ERROR_ACCESS_DENIED.
        // 3. Switching from GetNamedPipeInfo to getsockopt to distinguish pipes from sockets. It would add a dependency on ws2_32.dll, which is not desirable.
        // That is why we use GetFileType directly. Using the cached Type value would make the result depend on whether Type was queried first:
        // handles such as symbolic links are FILE_TYPE_DISK, but their refined type is not RegularFile.
        private bool GetCanSeekCore() => Interop.Kernel32.GetFileType(this) == Interop.Kernel32.FileTypes.FILE_TYPE_DISK;

        internal FileHandleType GetFileTypeCore()
        {
            Debug.Assert(Path is null || _fileOptions != UninitializedOptions, "When Path is set, _fileOptions are also provided.");

            int kernelFileType = Interop.Kernel32.GetFileType(this);
            // GetFileType returns FILE_TYPE_UNKNOWN both when the type is unknown and when an error occurs.
            // Check GetLastError to distinguish the two cases.
            if (kernelFileType == Interop.Kernel32.FileTypes.FILE_TYPE_UNKNOWN)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error != Interop.Errors.ERROR_SUCCESS)
                {
                    throw Win32Marshal.GetExceptionForWin32Error(error, Path);
                }
                return FileHandleType.Unknown;
            }

            return kernelFileType switch
            {
                Interop.Kernel32.FileTypes.FILE_TYPE_CHAR => FileHandleType.CharacterDevice,
                Interop.Kernel32.FileTypes.FILE_TYPE_PIPE => GetPipeOrSocketType(),
                // GetFileType can return FILE_TYPE_DISK for regular files, directories and symbolic links.
                // When Path is not null, it means that the handle was created by SafeFileHandle.Open.
                // This method resolves symbolic links, so it can't be a symbolic link.
                // However, it accepts FILE_FLAG_BACKUP_SEMANTICS as an option,
                // which makes it possible to open a directory.
                // So when Path is not null and options don't include FILE_FLAG_BACKUP_SEMANTICS,
                // it's a regular file. In such case, we don't need to call GetDiskBasedType() which would be
                // an extra sys-call.
                Interop.Kernel32.FileTypes.FILE_TYPE_DISK when Path is not null && ((_fileOptions & FileStreamHelpers.BackupOrRestore) == 0) => FileHandleType.RegularFile,
                Interop.Kernel32.FileTypes.FILE_TYPE_DISK => GetDiskBasedType(),
                _ => FileHandleType.Unknown
            };
        }

        private unsafe FileHandleType GetPipeOrSocketType()
        {
            // When GetFileType returns FILE_TYPE_PIPE, the handle can be either a pipe or a socket.
            // Use GetNamedPipeInfo to determine if it's a pipe.
            uint flags;
            if (Interop.Kernel32.GetNamedPipeInfo(this, &flags, null, null, null))
            {
                return FileHandleType.Pipe;
            }

            int error = Marshal.GetLastPInvokeError();
            return error switch
            {
                Interop.Errors.ERROR_PIPE_NOT_CONNECTED => FileHandleType.Pipe,
                Interop.Errors.ERROR_INVALID_FUNCTION => FileHandleType.Socket,
                _ => throw Win32Marshal.GetExceptionForWin32Error(error, Path)
            };
        }

        private unsafe FileHandleType GetDiskBasedType()
        {
            // First check if it's a directory using GetFileInformationByHandle
            if (Interop.Kernel32.GetFileInformationByHandle(this, out Interop.Kernel32.BY_HANDLE_FILE_INFORMATION fileInfo))
            {
                if ((fileInfo.dwFileAttributes & Interop.Kernel32.FileAttributes.FILE_ATTRIBUTE_DIRECTORY) != 0)
                {
                    return FileHandleType.Directory;
                }

                // Check if it's a reparse point - only symlinks should return SymbolicLink
                if ((fileInfo.dwFileAttributes & Interop.Kernel32.FileAttributes.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    // Check the reparse tag to distinguish symlinks from other reparse points (junctions, mount points, etc.)
                    Interop.Kernel32.FILE_ATTRIBUTE_TAG_INFO tagInfo;
                    if (Interop.Kernel32.GetFileInformationByHandleEx(this, Interop.Kernel32.FileAttributeTagInfo, &tagInfo, (uint)sizeof(Interop.Kernel32.FILE_ATTRIBUTE_TAG_INFO)))
                    {
                        if (tagInfo.ReparseTag == Interop.Kernel32.IOReparseOptions.IO_REPARSE_TAG_SYMLINK)
                        {
                            return FileHandleType.SymbolicLink;
                        }
                    }

                    // Other reparse points (junctions, mount points, etc.) are not recognized as of now
                    return FileHandleType.Unknown;
                }
            }

            return FileHandleType.RegularFile;
        }

        internal long GetFileLength()
        {
            if (!_lengthCanBeCached)
            {
                return GetFileLengthCore();
            }

            // On Windows, when the file is locked for writes we can cache file length
            // in memory and avoid subsequent native calls which are expensive.
            if (_length < 0)
            {
                _length = GetFileLengthCore();
            }

            return _length;

            unsafe long GetFileLengthCore()
            {
                Interop.Kernel32.FILE_STANDARD_INFO info;

                if (Interop.Kernel32.GetFileInformationByHandleEx(this, Interop.Kernel32.FileStandardInfo, &info, (uint)sizeof(Interop.Kernel32.FILE_STANDARD_INFO)))
                {
                    return info.EndOfFile;
                }

                // In theory when GetFileInformationByHandleEx fails, then
                // a) IsDevice can modify last error (not true today, but can be in the future),
                // b) DeviceIoControl can succeed (last error set to ERROR_SUCCESS) but return fewer bytes than requested.
                // The error is stored and in such cases exception for the first failure is going to be thrown.
                int lastError = Marshal.GetLastPInvokeError();

                if (Path is null || !PathInternal.IsDevice(Path))
                {
                    throw Win32Marshal.GetExceptionForWin32Error(lastError, Path);
                }

                // Unlike IOCTL_STORAGE_READ_CAPACITY, which reports the whole disk, this gives the length
                // of what was opened: a disk, a partition or a volume.
                Interop.Kernel32.GET_LENGTH_INFORMATION lengthInformation;
                bool success = Interop.Kernel32.DeviceIoControl(
                    this,
                    dwIoControlCode: Interop.Kernel32.IOCTL_DISK_GET_LENGTH_INFO,
                    lpInBuffer: null,
                    nInBufferSize: 0,
                    lpOutBuffer: &lengthInformation,
                    nOutBufferSize: (uint)sizeof(Interop.Kernel32.GET_LENGTH_INFORMATION),
                    out uint bytesReturned,
                    IntPtr.Zero);

                if (!success)
                {
                    throw Win32Marshal.GetExceptionForLastWin32Error(Path);
                }
                else if (bytesReturned != sizeof(Interop.Kernel32.GET_LENGTH_INFORMATION))
                {
                    throw Win32Marshal.GetExceptionForWin32Error(lastError, Path);
                }

                return lengthInformation.Length;
            }
        }
    }
}
