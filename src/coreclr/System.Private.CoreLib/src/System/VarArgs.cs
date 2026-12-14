// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System
{
    // Passed by value as the hidden managed varargs argument; the buffer lives in the caller's frame.
    // Layout must match VarArgs in clrvarargs.h and the JIT's field offsets.
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe ref struct VarArgs
    {
        internal TypedReference* _ptr;
        internal int _length;
    }
}
