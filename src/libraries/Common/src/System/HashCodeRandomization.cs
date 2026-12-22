// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System
{
    // Contains helpers for calculating randomized hash codes of common types.
    // Since these hash codes are randomized, callers must not persist them between
    // AppDomain restarts. There's still the potential for limited collisions
    // if two distinct types have the same bit pattern (e.g., "\0\0" and (int)0).
    // This should be acceptable because the number of practical collisions is
    // limited by the number of distinct types used here, and we expect callers to
    // have a small, fixed set of accepted types for any hash-based collection.
    // If we really do need to address this in the future, we can use a seed per type
    // rather than a global seed for the entire AppDomain.
    internal static class HashCodeRandomization
    {
        public static int GetRandomizedOrdinalHashCode(this string value)
        {
#if NET
            // String hash codes are already randomized with Marvin on .NET.
            return value.GetHashCode();
#else
            return Marvin.ComputeHash32(MemoryMarshal.AsBytes(value.AsSpan()), Marvin.DefaultSeed);
#endif
        }

        public static int GetRandomizedHashCode(this int value)
        {
            ReadOnlySpan<int> data = [value];
            // SAFETY: To be audited
            unsafe
            {
                return Marvin.ComputeHash32(MemoryMarshal.AsBytes(data), Marvin.DefaultSeed);
            }
        }
    }
}
