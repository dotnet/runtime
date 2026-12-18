// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Runtime
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct GCFrameRegistration
    {
        private nuint _reserved1;
        private nuint _reserved2;
        private unsafe void** _pObjRefs;
        private uint _numObjRefs;
        private int _maybeInterior;
#if FEATURE_INTERPRETER
        private nuint _osStackLocation;
#endif

        public unsafe GCFrameRegistration(void** allocation, uint elemCount, bool areByRefs = true)
        {
            _reserved1 = 0;
            _reserved2 = 0;
            // SAFETY: To be audited
            unsafe
            {
                _pObjRefs = allocation;
            }
            _numObjRefs = elemCount;
            _maybeInterior = areByRefs ? 1 : 0;
#if FEATURE_INTERPRETER
            _osStackLocation = 0;
#endif
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static unsafe extern void RegisterForGCReporting(GCFrameRegistration* pRegistration);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static unsafe extern void UnregisterForGCReporting(GCFrameRegistration* pRegistration);
    }
}
