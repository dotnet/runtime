// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Crypt32
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct CERT_CONTEXT
        {
            internal MsgEncodingType dwCertEncodingType;
            internal unsafe byte* pbCertEncoded;
            internal int cbCertEncoded;
            internal unsafe CERT_INFO* pCertInfo;
            internal IntPtr hCertStore;
        }
    }
}
