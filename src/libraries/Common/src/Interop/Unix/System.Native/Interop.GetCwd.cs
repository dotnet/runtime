// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_GetCwd", SetLastError = true)]
        private static unsafe partial byte* GetCwd(byte* buffer, int bufferLength);

        internal static string GetCwd()
        {
            // First try to get the path into a buffer on the stack
            byte* stackBuf = stackalloc byte[DefaultPathBufferSize];
            string? result;
            // SAFETY: To be audited
            unsafe
            {
                result = GetCwdHelper(stackBuf, DefaultPathBufferSize);
            }
            if (result != null)
            {
                return result;
            }

            // If that was too small, try increasing large buffer sizes
            int bufferSize = DefaultPathBufferSize;
            while (true)
            {
                checked { bufferSize *= 2; }
                byte[] buf = ArrayPool<byte>.Shared.Rent(bufferSize);
                try
                {
                    fixed (byte* ptr = &buf[0])
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            result = GetCwdHelper(ptr, buf.Length);
                        }
                        if (result != null)
                        {
                            return result;
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buf);
                }
            }
        }

        private static unsafe string? GetCwdHelper(byte* ptr, int bufferSize)
        {
            // Call the real getcwd
            byte* result;
            // SAFETY: To be audited
            unsafe
            {
                result = GetCwd(ptr, bufferSize);
            }

            // If it returned non-null, the null-terminated path is in the buffer
            if (result != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Utf8StringMarshaller.ConvertToManaged(ptr);
                }
            }

            // Otherwise, if it failed due to the buffer being too small, return null;
            // for anything else, throw.
            ErrorInfo errorInfo = Interop.Sys.GetLastErrorInfo();
            if (errorInfo.Error == Interop.Error.ERANGE)
            {
                return null;
            }
            throw Interop.GetExceptionForIoErrno(errorInfo);
        }
    }
}
