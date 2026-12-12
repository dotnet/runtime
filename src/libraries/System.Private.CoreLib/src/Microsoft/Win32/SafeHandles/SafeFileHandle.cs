// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafeFileHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private string? _path;
        private int _cachedFileType = -1;
        // not using bool? as it's not thread safe
        private NullableBool _canSeek /* = NullableBool.Undefined */;

        /// <summary>
        /// Creates an anonymous pipe.
        /// </summary>
        /// <param name="readHandle">When this method returns, contains the read end of the pipe.</param>
        /// <param name="writeHandle">When this method returns, contains the write end of the pipe.</param>
        /// <param name="asyncRead"><see langword="true"/> to enable asynchronous IO for the read end of the pipe; otherwise, <see langword="false"/>.</param>
        /// <param name="asyncWrite"><see langword="true"/> to enable asynchronous IO for the write end of the pipe; otherwise, <see langword="false"/>.</param>
        /// <remarks>
        /// <para>
        /// The created handles are not inheritable by design to avoid accidental handle leaks to child processes.
        /// </para>
        /// <para>
        /// On Windows, async handles are created with the FILE_FLAG_OVERLAPPED flag.
        /// On Unix, async handles are created with the O_NONBLOCK flag.
        /// </para>
        /// </remarks>
        public static partial void CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, bool asyncRead = false, bool asyncWrite = false);

        /// <summary>
        /// Creates a temporary file opened for reading and writing that is automatically deleted when no longer in use.
        /// </summary>
        /// <param name="useAsync"><see langword="true"/> to enable asynchronous I/O on Windows; otherwise, <see langword="false"/>. The default is <see langword="false"/>. This parameter is ignored on Unix.</param>
        /// <returns>An owned handle to an empty, seekable temporary file.</returns>
        /// <remarks>
        /// <para>
        /// Dispose the returned handle when it is no longer needed. The operating system automatically deletes the file
        /// when its last handle is closed; callers do not need to delete it explicitly. The handle is not inheritable by default.
        /// </para>
        /// <para>
        /// Memory-backed storage is used when available, but the file's contents are not guaranteed to remain in memory.
        /// </para>
        /// </remarks>
        /// <exception cref="System.IO.IOException">An I/O error occurred while creating the file.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the temporary directory is denied.</exception>
        public static partial SafeFileHandle CreateTemporaryFile(bool useAsync = false);

        /// <summary>
        /// Creates a <see cref="T:Microsoft.Win32.SafeHandles.SafeFileHandle" /> around a file handle.
        /// </summary>
        /// <param name="preexistingHandle">Handle to wrap</param>
        /// <param name="ownsHandle">Whether to control the handle lifetime</param>
        public SafeFileHandle(IntPtr preexistingHandle, bool ownsHandle) : base(ownsHandle)
        {
            SetHandle(preexistingHandle);
        }

        internal string? Path => _path;

        internal bool CanSeek
        {
            get
            {
                if (IsClosed)
                {
                    return false;
                }

                NullableBool canSeek = _canSeek;
                if (canSeek == NullableBool.Undefined)
                {
                    _canSeek = canSeek = GetCanSeekCore() ? NullableBool.True : NullableBool.False;
                }

                return canSeek == NullableBool.True;
            }
        }

        /// <summary>
        /// Gets the type of the file that this handle represents.
        /// </summary>
        /// <value>The type of the file.</value>
        /// <exception cref="ObjectDisposedException">The handle is closed.</exception>
        public System.IO.FileHandleType Type
        {
            get
            {
                ObjectDisposedException.ThrowIf(IsClosed, this);

                int cachedType = _cachedFileType;
                if (cachedType == -1)
                {
                    _cachedFileType = cachedType = (int)GetFileTypeCore();
                }

                return (System.IO.FileHandleType)cachedType;
            }
        }
    }
}
