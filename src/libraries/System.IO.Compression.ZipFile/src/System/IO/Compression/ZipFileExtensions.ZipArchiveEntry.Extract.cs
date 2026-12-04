// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.IO.Compression
{
    public static partial class ZipFileExtensions
    {
        /// <summary>
        /// Creates a file on the file system with the entry's contents and the specified name. The last write time of the file is set to the
        /// entry's last write time. This method does not allow overwriting of an existing file with the same name. Attempting to extract explicit
        /// directories (entries with names that end in directory separator characters) will not result in the creation of a directory.
        /// </summary>
        ///
        /// <exception cref="UnauthorizedAccessException">The caller does not have the required permission.</exception>
        /// <exception cref="ArgumentException">destinationFileName is a zero-length string, contains only whitespace, or contains one or more
        /// invalid characters as defined by InvalidPathChars. -or- destinationFileName specifies a directory.</exception>
        /// <exception cref="ArgumentNullException">destinationFileName is null.</exception>
        /// <exception cref="PathTooLongException">The specified path, file name, or both exceed the system-defined maximum length.
        /// For example, on Windows-based platforms, paths must be less than 248 characters, and file names must be less than 260 characters.</exception>
        /// <exception cref="DirectoryNotFoundException">The path specified in destinationFileName is invalid (for example, it is on
        /// an unmapped drive).</exception>
        /// <exception cref="IOException">An I/O error has occurred. -or- The entry is currently open for writing.
        /// -or- The entry has been deleted from the archive.</exception>
        /// <exception cref="NotSupportedException">destinationFileName is in an invalid format
        /// -or- The ZipArchive that this entry belongs to was opened in a write-only mode.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read
        /// -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        /// <param name="source">The zip archive entry to extract a file from.</param>
        /// <param name="destinationFileName">The name of the file that will hold the contents of the entry.
        /// The path is permitted to specify relative or absolute path information.
        /// Relative path information is interpreted as relative to the current working directory.</param>
        public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName) =>
            ExtractToFile(source, destinationFileName, false);

        /// <summary>
        /// Creates a file on the file system with the entry's contents and the specified name.
        /// The last write time of the file is set to the entry's last write time.
        /// This method does allows overwriting of an existing file with the same name.
        /// </summary>
        ///
        /// <exception cref="UnauthorizedAccessException">The caller does not have the required permission.</exception>
        /// <exception cref="ArgumentException">destinationFileName is a zero-length string, contains only whitespace,
        /// or contains one or more invalid characters as defined by InvalidPathChars. -or- destinationFileName specifies a directory.</exception>
        /// <exception cref="ArgumentNullException">destinationFileName is null.</exception>
        /// <exception cref="PathTooLongException">The specified path, file name, or both exceed the system-defined maximum length.
        /// For example, on Windows-based platforms, paths must be less than 248 characters, and file names must be less than 260 characters.</exception>
        /// <exception cref="DirectoryNotFoundException">The path specified in destinationFileName is invalid
        /// (for example, it is on an unmapped drive).</exception>
        /// <exception cref="IOException">An I/O error has occurred.
        /// -or- The entry is currently open for writing.
        /// -or- The entry has been deleted from the archive.</exception>
        /// <exception cref="NotSupportedException">destinationFileName is in an invalid format
        /// -or- The ZipArchive that this entry belongs to was opened in a write-only mode.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read
        /// -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        /// <param name="source">The zip archive entry to extract a file from.</param>
        /// <param name="destinationFileName">The name of the file that will hold the contents of the entry.
        /// The path is permitted to specify relative or absolute path information.
        /// Relative path information is interpreted as relative to the current working directory.</param>
        /// <param name="overwrite">True to indicate overwrite.</param>
        public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName, bool overwrite)
        {
            ExtractToFileInitialize(source, destinationFileName, overwrite, useAsync: false, out FileStreamOptions fileStreamOptions);
            ExtractToFileCore(source, destinationFileName, overwrite, fileStreamOptions, password: default, usePassword: false);
        }

        /// <summary>
        /// Creates a file on the file system with the entry's contents using the specified extraction options.
        /// </summary>
        /// <param name="source">The zip archive entry to extract a file from.</param>
        /// <param name="destinationFileName">The name of the file that will hold the contents of the entry.</param>
        /// <param name="options">The extraction options including password and overwrite behavior.</param>
        /// <exception cref="ArgumentNullException"><paramref name="source"/>, <paramref name="destinationFileName"/>, or <paramref name="options"/> is <see langword="null"/>.</exception>
        public static void ExtractToFile(this ZipArchiveEntry source, string destinationFileName, ZipExtractionOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            ExtractToFile(source, destinationFileName, options.OverwriteFiles, options.Password.Span);
        }

        private static void ExtractToFile(ZipArchiveEntry source, string destinationFileName, bool overwrite, ReadOnlySpan<char> password)
        {
            ExtractToFileInitialize(source, destinationFileName, overwrite, useAsync: false, out FileStreamOptions fileStreamOptions);
            ExtractToFileCore(source, destinationFileName, overwrite, fileStreamOptions, password, usePassword: true);
        }

        // Shared implementation for extracting an entry's contents to a file, with or without a password.
        // When overwriting, extraction happens to a temporary file first, so that the destination file isn't
        // corrupted if an exception occurs during extraction (e.g., password-protected archive, corrupted data).
        private static void ExtractToFileCore(ZipArchiveEntry source, string destinationFileName, bool overwrite, FileStreamOptions fileStreamOptions, ReadOnlySpan<char> password, bool usePassword)
        {
            FileStream fs = ExtractToFileCreateFileStream(destinationFileName, overwrite, fileStreamOptions, out string? tempPath);

            try
            {
                using (fs)
                {
                    using (Stream es = usePassword ? source.Open(password) : source.Open(FileAccess.Read))
                        es.CopyTo(fs);
                }

                // Move the temporary file to the destination only after successful extraction
                if (tempPath is not null)
                {
                    File.Move(tempPath, destinationFileName, overwrite: true);
                }

                ExtractToFileFinalize(source, destinationFileName);
            }
            catch
            {
                // Clean up the temporary file if extraction failed
                if (tempPath is not null)
                {
                    // Ignore exceptions during cleanup; the original exception is more important
                    try { File.Delete(tempPath); } catch { }
                }
                throw;
            }
        }

        private static FileStream ExtractToFileCreateFileStream(string destinationFileName, bool overwrite, FileStreamOptions fileStreamOptions, out string? tempPath)
        {
            tempPath = null;
            if (overwrite && File.Exists(destinationFileName))
            {
                // Stage beside the destination to preserve directory access restrictions and avoid cross-filesystem copies.
                string initialPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destinationFileName))!, Path.GetRandomFileName());
                fileStreamOptions.Mode = FileMode.CreateNew;
                return ExtractToFileCreateTemporaryFile(initialPath, fileStreamOptions, out tempPath);
            }

            return new FileStream(destinationFileName, fileStreamOptions);
        }

        private static FileStream ExtractToFileCreateTemporaryFile(string initialPath, FileStreamOptions fileStreamOptions, out string tempPath)
        {
            const int MaxCollisionRetries = 100;
            tempPath = initialPath;

            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return new FileStream(tempPath, fileStreamOptions);
                }
                catch (IOException e) when (attempt < MaxCollisionRetries && IsFileNameCollision(e))
                {
                }
                // An existing directory can be reported as access denied.
                catch (UnauthorizedAccessException) when (attempt < MaxCollisionRetries && Directory.Exists(tempPath))
                {
                }

                tempPath = Path.Combine(Path.GetDirectoryName(tempPath)!, Path.GetRandomFileName());
            }
        }

        private static bool IsFileNameCollision(IOException e)
        {
#if WINDOWS
            const int FileExistsHResult = unchecked((int)0x80070050); // HRESULT_FROM_WIN32(ERROR_FILE_EXISTS)
            const int AlreadyExistsHResult = unchecked((int)0x800700B7); // HRESULT_FROM_WIN32(ERROR_ALREADY_EXISTS)
            return e.HResult is FileExistsHResult or AlreadyExistsHResult;
#else
            return new Interop.ErrorInfo(e.HResult).Error is Interop.Error.EEXIST;
#endif
        }

        private static void ExtractToFileInitialize(ZipArchiveEntry source, string destinationFileName, bool overwrite, bool useAsync, out FileStreamOptions fileStreamOptions)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destinationFileName);

            long preallocationSize = 0;
            try
            {
                // .Length can throw if the entry stream has been opened for write.
                // For archives in Update mode, we have no way to check if the entry
                // was opened for write, so we attempt to get the length and if it fails
                // we just skip preallocation.
                if (source.Archive is ZipArchive archive && archive.Mode != ZipArchiveMode.Create)
                {
                    preallocationSize = source.Length;
                }
            }
            catch (InvalidOperationException) { }

            fileStreamOptions = new()
            {
                Access = FileAccess.Write,
                Mode = overwrite ? FileMode.Create : FileMode.CreateNew,
                Share = FileShare.None,
                BufferSize = ZipFile.FileStreamBufferSize,
                PreallocationSize = preallocationSize,
                Options = useAsync ? FileOptions.Asynchronous : FileOptions.None
            };

            const UnixFileMode OwnershipPermissions =
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

            // Restore Unix permissions.
            // For security, limit to ownership permissions, and respect umask (through UnixCreateMode).
            // We don't apply UnixFileMode.None because .zip files created on Windows and .zip files created
            // with previous versions of .NET don't include permissions.
            UnixFileMode mode = (UnixFileMode)(source.ExternalAttributes >> 16) & OwnershipPermissions;
            // The upper byte of VersionMadeBy identifies the host system (platform). System.IO.Compression treats any non-Windows value as Unix on Unix.
            const byte WindowsMadeByPlatform = 0;
            byte versionMadeByPlatform = (byte)(source.VersionMadeBy >> 8);
            if (mode != UnixFileMode.None && !OperatingSystem.IsWindows() && versionMadeByPlatform != WindowsMadeByPlatform)
            {
                fileStreamOptions.UnixCreateMode = mode;
            }
        }

        private static void ExtractToFileFinalize(ZipArchiveEntry source, string destinationFileName) =>
            ArchivingUtils.AttemptSetLastWriteTime(destinationFileName, source.LastWriteTime);

        private static bool ExtractRelativeToDirectoryCheckIfFile(ZipArchiveEntry source, string destinationDirectoryName, out string fileDestinationPath)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destinationDirectoryName);

            // Note that this will give us a good DirectoryInfo even if destinationDirectoryName exists:
            DirectoryInfo di = Directory.CreateDirectory(destinationDirectoryName);
            string fullDestination = Path.GetFullPath(di.FullName);

            string sanitizedEntryPath = ArchivingUtils.SanitizeEntryFilePath(source.FullName);
            fileDestinationPath = Path.GetFullPath(Path.Combine(fullDestination, sanitizedEntryPath));

            // Build a destination prefix that always ends in a separator, so that the comparison below
            // doesn't produce false positives for roots (e.g. "C:\" or "\\server\share\") that already end
            // in a separator, and doesn't allow a sibling directory with a matching prefix (e.g. "Dest" vs
            // "Destinations") to be treated as being inside the destination.
            string destinationPrefix = fullDestination.EndsWith(Path.DirectorySeparatorChar)
                ? fullDestination
                : fullDestination + Path.DirectorySeparatorChar;

            // Ensure the path stays within the destination directory boundary.
            if (!fileDestinationPath.StartsWith(destinationPrefix, StringComparison.Ordinal))
            {
                throw new IOException(SR.IO_ExtractingResultsInOutside);
            }

            if (Path.GetFileName(fileDestinationPath).Length == 0)
            {
                if (source.Length != 0)
                {
                    throw new IOException(SR.IO_DirectoryNameWithData);
                }

                Directory.CreateDirectory(fileDestinationPath);

                return false; // It is a directory
            }

            return true; // It is a file
        }

        internal static void ExtractRelativeToDirectory(this ZipArchiveEntry source, string destinationDirectoryName, bool overwrite, ReadOnlySpan<char> password = default)
        {
            if (ExtractRelativeToDirectoryCheckIfFile(source, destinationDirectoryName, out string fileDestinationPath))
            {
                // If it is a file:
                // Create containing directory:
                Directory.CreateDirectory(Path.GetDirectoryName(fileDestinationPath)!);
                if (!password.IsEmpty)
                {
                    ExtractToFile(source, fileDestinationPath, overwrite, password);
                }
                else
                {
                    source.ExtractToFile(fileDestinationPath, overwrite: overwrite);
                }
            }
        }
    }
}
