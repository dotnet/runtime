// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;

namespace System.Reflection.Internal
{
    /// <summary>
    /// Provides helpers to decode strings from unmanaged memory to System.String while avoiding
    /// intermediate allocation.
    /// </summary>
    internal static class EncodingHelper
    {
        public static unsafe string DecodeUtf8(byte* bytes, int byteCount, byte[]? prefix, MetadataStringDecoder utf8Decoder)
        {
            Debug.Assert(utf8Decoder != null);

            if (prefix != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return DecodeUtf8Prefixed(bytes, byteCount, prefix, utf8Decoder);
                }
            }

            if (byteCount == 0)
            {
                return string.Empty;
            }

            // SAFETY: To be audited
            unsafe
            {
                return utf8Decoder.GetString(bytes, byteCount);
            }
        }

        private static unsafe string DecodeUtf8Prefixed(byte* bytes, int byteCount, byte[] prefix, MetadataStringDecoder utf8Decoder)
        {
            Debug.Assert(utf8Decoder != null);

            int prefixedByteCount = byteCount + prefix.Length;

            if (prefixedByteCount == 0)
            {
                return string.Empty;
            }

            byte[] buffer = ArrayPool<byte>.Shared.Rent(prefixedByteCount);

            prefix.CopyTo(buffer, 0);
            // SAFETY: To be audited
            unsafe
            {
                Marshal.Copy((IntPtr)bytes, buffer, prefix.Length, byteCount);
            }

            string result;
            fixed (byte* prefixedBytes = &buffer[0])
            {
                // SAFETY: To be audited
                unsafe
                {
                    result = utf8Decoder.GetString(prefixedBytes, prefixedByteCount);
                }
            }

            ArrayPool<byte>.Shared.Return(buffer);
            return result;
        }
    }
}
