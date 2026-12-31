// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class HResult
    {
        [UnmanagedCallersOnly(EntryPoint = "hresult_return")]
        public static int Return(int hr)
        {
            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_int")]
        public static unsafe int ReturnAsOutInt(int hr, int* ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = hr;
            }
            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_ushort")]
        public static unsafe int ReturnAsOutShort(int hr, ushort* ret)
        {
            // SAFETY: To be audited
            unsafe
            {
                *ret = (ushort)hr;
            }
            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_ushort_string")]
        public static unsafe int ReturnAsOutString(int hr, ushort** ret)
        {
            string str = hr.ToString();
            // SAFETY: To be audited
            unsafe
            {
                *ret = (ushort*)Marshal.StringToCoTaskMemUni(str);
            }
            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_int_array")]
        public static unsafe int ReturnAsOutIntArray(int hr, int** ret)
        {
            const int NumBytesInInt = sizeof(int);
            // SAFETY: To be audited
            unsafe
            {
                *ret = (int*)Marshal.AllocCoTaskMem(sizeof(int) * NumBytesInInt);
                new Span<int>(*ret, NumBytesInInt).Fill(hr);
            }
            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_ushort_string_array")]
        public static unsafe int ReturnAsOutStringArray(int hr, ushort*** ret)
        {
            const int NumBytesInInt = sizeof(int);
            string str = hr.ToString();

            // SAFETY: To be audited
            unsafe
            {
                *ret = (ushort**)Marshal.AllocCoTaskMem(sizeof(ushort*) * NumBytesInInt);
            }
            for (int i = 0; i < NumBytesInInt; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    (*ret)[i] = (ushort*)Marshal.StringToCoTaskMemUni(str);
                }
            }

            return hr;
        }

        [UnmanagedCallersOnly(EntryPoint = "hresult_out_handle")]
        public static unsafe int ReturnAsOutHandle(int hr, nint* handle)
        {
            // SAFETY: To be audited
            unsafe
            {
                *handle = hr;
            }
            return hr;
        }
    }
}
