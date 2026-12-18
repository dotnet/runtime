// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime
{
    public static partial class GCSettings
    {
        public static bool IsServerGC => IsServerGCInternal();

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool IsServerGCInternal();

        // SAFETY: Reads GC settings.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe GCLatencyMode GetGCLatencyMode();

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe SetLatencyModeStatus SetGCLatencyMode(GCLatencyMode value);

        // SAFETY: Reads GC settings.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe GCLargeObjectHeapCompactionMode GetLOHCompactionMode();

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void SetLOHCompactionMode(GCLargeObjectHeapCompactionMode value);
    }
}
