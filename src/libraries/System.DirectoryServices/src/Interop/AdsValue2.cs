// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.DirectoryServices
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Ads_Pointer
    {
        public IntPtr value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Ads_OctetString
    {
        public int length;
        public IntPtr value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Ads_Generic
    {
        public int a;
        public int b;
        public int c;
        public int d;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct AdsValue
    {
        [FieldOffset(0)]
        public unsafe int /*AdsType*/ dwType;
        [FieldOffset(4)]
        internal unsafe int pad;
        [FieldOffset(8)]
        public unsafe Ads_Pointer pointer;
        [FieldOffset(8)]
        public unsafe Ads_OctetString octetString;
        [FieldOffset(8)]
        public unsafe Ads_Generic generic;
    }
}
