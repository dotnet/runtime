// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Internal.Runtime;

internal static class WasmUnwindData
{
    // Keep in sync with DecodeWasmUnwindInfo in clrnt.h.
    public static uint GetFrameSize(ulong encoded)
        => (uint)((encoded & 0xF) | (((encoded >> 8) & 0xF) << 4) |
                  (((encoded >> 16) & 0xFFFF) << 8)) * 16;

    public static uint GetVirtualIPCount(ulong encoded)
        => (uint)(((encoded >> 4) & 0xF) | (((encoded >> 12) & 0xF) << 4) |
                  (((encoded >> 32) & 0xFFFF) << 8)) * 2;
}
