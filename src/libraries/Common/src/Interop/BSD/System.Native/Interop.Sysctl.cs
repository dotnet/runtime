// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// This implements shim for sysctl calls.
// They are available on BSD systems - FreeBSD, OSX and others.
// Linux has sysctl() but it is deprecated as well as it is missing sysctlbyname()

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_Sysctl", SetLastError = true)]
        private static unsafe partial int Sysctl(int* name, uint namelen, void* value, nuint* len);

        internal static unsafe void Sysctl(ReadOnlySpan<int> name, ref byte* value, ref uint len, bool allowMissingProcess = false)
        {
            fixed (int* name_ptr = &MemoryMarshal.GetReference(name))
            {
                uint name_len = (uint)name.Length;
                nuint bytesLength = len;
                int ret;
                int errno;
                bool autoSize = (value == null && len == 0);
                Debug.Assert(!allowMissingProcess || autoSize, "allowMissingProcess requires the auto-size path");

                if (autoSize)
                {
                    // do one try to see how much data we need
                    // SAFETY: To be audited
                    unsafe
                    {
                        ret = Sysctl(name_ptr, name_len, value, &bytesLength);
                    }
                    if (ret != 0)
                    {
                        errno = Marshal.GetLastPInvokeError();
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (allowMissingProcess && ConvertErrorPlatformToPal(errno) == Error.ESRCH)
                            {
                                len = 0;
                                return;
                            }
                        }

                        ThrowInvalidSysctlException(name, errno);
                    }

                    // A process may have disappeared before the size query completed.
                    if (allowMissingProcess && bytesLength == 0)
                    {
                        len = 0;
                        return;
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        value = (byte*)NativeMemory.Alloc(bytesLength);
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    ret = Sysctl(name_ptr, name_len, value, &bytesLength);
                }
                errno = ret != 0 ? Marshal.GetLastPInvokeError() : 0;
                // SAFETY: To be audited
                unsafe
                {
                    while (autoSize && ret != 0 && ConvertErrorPlatformToPal(errno) == Error.ENOMEM)
                    {
                        // Do not realloc here: we don't care about
                        // previous contents, and proper checking of value returned
                        // will make code more complex.
                        NativeMemory.Free(value);
                        value = null;
                        if ((int)bytesLength == int.MaxValue)
                        {
                            throw new OutOfMemoryException();
                        }
                        if ((int)bytesLength >= int.MaxValue / 2)
                        {
                            bytesLength = int.MaxValue;
                        }
                        else
                        {
                            bytesLength *= 2;
                        }
                        value = (byte*)NativeMemory.Alloc(bytesLength);
                        ret = Sysctl(name_ptr, name_len, value, &bytesLength);
                        errno = ret != 0 ? Marshal.GetLastPInvokeError() : 0;
                    }
                }
                if (ret != 0)
                {
                    if (autoSize)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            NativeMemory.Free(value);
                        }
                        value = null;

                        // SAFETY: To be audited
                        unsafe
                        {
                            if (allowMissingProcess && ConvertErrorPlatformToPal(errno) == Error.ESRCH)
                            {
                                len = 0;
                                return;
                            }
                        }
                    }
                    ThrowInvalidSysctlException(name, errno);
                }

                len = (uint)bytesLength;
            }

            static void ThrowInvalidSysctlException(ReadOnlySpan<int> name, nint errno)
            {
                throw new InvalidOperationException(SR.Format(SR.InvalidSysctl,
                                                              string.Join(",", name.ToArray()),
                                                              errno));
            }
        }
    }
}
