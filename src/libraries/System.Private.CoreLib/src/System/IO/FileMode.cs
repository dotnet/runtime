// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.IO
{
    // Contains constants for specifying how the OS should open a file.
    // These will control whether you overwrite a file, open an existing
    // file, or some combination thereof.
    //
    // Append opens or creates a file and initially seeks to its end. AppendOnly
    // directs each operating system write to the current end of the file.
    // To truncate a file or create it if it doesn't exist, use Create.
    //
    public enum FileMode
    {
        // Creates a new file. An exception is raised if the file already exists.
        CreateNew = 1,

        // Creates a new file. If the file already exists, it is overwritten.
        Create = 2,

        // Opens an existing file. An exception is raised if the file does not exist.
        Open = 3,

        // Opens the file if it exists. Otherwise, creates a new file.
        OpenOrCreate = 4,

        // Opens an existing file. Once opened, the file is truncated so that its
        // size is zero bytes. The calling process must open the file with at least
        // WRITE access. An exception is raised if the file does not exist.
        Truncate = 5,

        // Opens the file if it exists and seeks to the end.  Otherwise,
        // creates a new file.
        Append = 6,

        /// <summary>
        /// Opens the file for append-only writes, or creates it if it doesn't exist.
        /// </summary>
        /// <remarks>
        /// This mode can be used only with <see cref="FileAccess.Write" />. The operating system directs each write to the
        /// current end of the file. A managed write can be split into multiple operating system writes.
        /// <see cref="FileStream" /> disables user-space buffering by default, but buffering can be enabled explicitly.
        /// <see cref="Stream.CanSeek" /> is <see langword="false" />, while <see cref="Stream.Length" /> and the getter of
        /// <see cref="Stream.Position" /> return the current length, including any bytes buffered by the stream.
        /// </remarks>
        AppendOnly = 7,
    }
}
