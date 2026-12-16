// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime
{
    public static partial class GCSettings
    {
        public static bool IsServerGC => IsServerGCInternal();

        /// <safety>Runtime FCall that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool IsServerGCInternal();

        /// <safety>Runtime FCall that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe GCLatencyMode GetGCLatencyMode();

        /// <safety>Runtime FCall that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe SetLatencyModeStatus SetGCLatencyMode(GCLatencyMode value);

        /// <safety>Runtime FCall that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe GCLargeObjectHeapCompactionMode GetLOHCompactionMode();

        /// <safety>Runtime FCall that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe void SetLOHCompactionMode(GCLargeObjectHeapCompactionMode value);
    }
}
