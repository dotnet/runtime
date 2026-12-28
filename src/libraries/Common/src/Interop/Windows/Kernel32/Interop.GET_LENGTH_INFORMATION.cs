// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Kernel32
    {
        // https://learn.microsoft.com/windows/win32/api/winioctl/ns-winioctl-get_length_information
        [StructLayout(LayoutKind.Sequential)]
        internal struct GET_LENGTH_INFORMATION
        {
            internal long Length;
        }
    }
}
