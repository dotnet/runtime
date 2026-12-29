// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Advapi32
    {
        [StructLayout(LayoutKind.Sequential)]
        internal sealed class QUERY_SERVICE_CONFIG
        {
            internal int dwServiceType;
            internal int dwStartType;
            internal int dwErrorControl;
            internal unsafe char* lpBinaryPathName;
            internal unsafe char* lpLoadOrderGroup;
            internal int dwTagId;
            internal unsafe char* lpDependencies;
            internal unsafe char* lpServiceStartName;
            internal unsafe char* lpDisplayName;
        }
    }
}
