// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.DirectoryServices
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct AdsSearchColumn
    {
        public IntPtr pszAttrName;
        public int/*AdsType*/ dwADsType;
        public unsafe AdsValue* pADsValues;
        public int dwNumValues;
        public IntPtr hReserved;
    }
}
