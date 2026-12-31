// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class Error
    {
        private class Kernel32
        {
            [DllImport(nameof(Kernel32))]
            public static extern unsafe void SetLastError(int error);

            [DllImport(nameof(Kernel32))]
            public static extern unsafe int GetLastError();
        }

        private class @libc
        {
            [DllImport("libc")]
            internal static unsafe extern int* __errno_location();

            [DllImport("libc")]
            internal static unsafe extern int* __error();
        }

        [UnmanagedCallersOnly(EntryPoint = "set_error")]
        public static int SetError(int error, byte shouldSetError)
        {
            if (shouldSetError != 0)
                SetLastError(error);

            return error;
        }

        [UnmanagedCallersOnly(EntryPoint = "return_error")]
        public static int ReturnError(int error) => error;

        [UnmanagedCallersOnly(EntryPoint = "set_error_out")]
        public static unsafe void SetErrorOut(int error, int* errorValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                *errorValue = error;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "set_error_ref")]
        public static unsafe void SetErrorRef(int error, int* errorValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                *errorValue += error;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "set_constant_error_out")]
        public static unsafe void SetConstantErrorOut(int* errorValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                *errorValue = 0;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_error_with_output")]
        public static unsafe int ReturnErrorWithOutput(int error, int* output)
        {
            // SAFETY: To be audited
            unsafe
            {
                *output = 42;
            }
            return error;
        }

        [UnmanagedCallersOnly(EntryPoint = "return_error_with_input")]
        public static unsafe int ReturnErrorWithInput(int error, int* input)
        {
            // SAFETY: To be audited
            unsafe
            {
                return *input == 42 ? error : -1;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "return_error_with_hidden_return")]
        public static unsafe int ReturnErrorWithHiddenReturn(int error, int* value)
        {
            // SAFETY: To be audited
            unsafe
            {
                *value = 42;
            }
            return error;
        }

        [UnmanagedCallersOnly(EntryPoint = "set_output_and_error_out")]
        public static unsafe void SetOutputAndErrorOut(int error, int* output, int* errorValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                *output = 42;
                *errorValue = error;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "set_error_return_string")]
        public static unsafe ushort* SetErrorReturnString(int error, byte shouldSetError, ushort* errorString)
        {
            ushort* ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = (ushort*)Marshal.StringToCoTaskMemUni(new string((char*)errorString));
            }

            if (shouldSetError != 0)
                SetLastError(error);

            return ret;
        }

        private static void SetLastError(int error)
        {
            if (OperatingSystem.IsWindows())
            {
                // SAFETY: To be audited
                unsafe
                {
                    Kernel32.SetLastError(error);
                }
            }
            else if (OperatingSystem.IsMacOS())
            {
                // SAFETY: To be audited
                unsafe
                {
                    *libc.__error() = error;
                }
            }
            else if (OperatingSystem.IsLinux())
            {
                // SAFETY: To be audited
                unsafe
                {
                    *libc.__errno_location() = error;
                }
            }
            else
            {
                throw new NotImplementedException();
            }
        }
    }
}
