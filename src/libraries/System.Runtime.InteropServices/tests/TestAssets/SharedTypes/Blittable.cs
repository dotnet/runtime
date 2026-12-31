// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace SharedTypes
{
    public struct IntFields
    {
        public int a;
        public int b;
        public int c;
    }

    public struct PointerFields
    {
        public unsafe int* i;
        public unsafe bool* b;
        public unsafe char* c;
    }

    public struct BlittableIntWrapper
    {
        public int i;
    }
}
