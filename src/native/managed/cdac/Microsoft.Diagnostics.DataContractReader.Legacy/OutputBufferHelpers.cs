// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Text;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

public static class OutputBufferHelpers
{
    public static void CopyStringToBuffer(Span<char> stringBuf, DacNullableByRef<uint> neededBufferSize, string str)
    {
        CopyStringToBuffer(stringBuf, neededBufferSize, str, out _);
    }

    public static void CopyStringToBuffer(Span<char> stringBuf, DacNullableByRef<uint> neededBufferSize, string str, out bool truncated)
    {
        ReadOnlySpan<char> strSpan = str.AsSpan();
        neededBufferSize.TrySet(checked((uint)(strSpan.Length + 1)));

        truncated = false;
        if (!stringBuf.IsEmpty)
        {
            int nullTerminatorLocation = strSpan.Length > stringBuf.Length - 1 ? stringBuf.Length - 1 : strSpan.Length;
            truncated = strSpan.Length + 1 > stringBuf.Length;
            strSpan.Slice(0, nullTerminatorLocation).CopyTo(stringBuf);
            stringBuf[nullTerminatorLocation] = '\0';
        }
    }

    public static void CopyUtf8StringToBuffer(Span<byte> stringBuf, DacNullableByRef<uint> neededBufferSize, string str)
    {
        int byteCount = Encoding.UTF8.GetByteCount(str);
        neededBufferSize.TrySet(checked((uint)(byteCount + 1)));

        if (!stringBuf.IsEmpty)
        {
            int maxBytes = Math.Min(byteCount, stringBuf.Length - 1);
            Encoding.UTF8.GetEncoder().Convert(str.AsSpan(), stringBuf.Slice(0, maxBytes), true, out _, out int bytesWritten, out _);
            stringBuf[bytesWritten] = (byte)'\0';
        }
    }
}
