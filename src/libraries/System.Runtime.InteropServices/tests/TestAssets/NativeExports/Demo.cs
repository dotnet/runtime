// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class Demo
    {
        [UnmanagedCallersOnly(EntryPoint = "sumi")]
        public static int Sum(int a, int b)
        {
            return a + b;
        }

        [UnmanagedCallersOnly(EntryPoint = "sumouti")]
        public static unsafe void SumOut(int a, int b, int* c)
        {
            // SAFETY: To be audited
            unsafe
            {
                *c = a + b;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sumrefi")]
        public static unsafe void SumRef(int a, int* b)
        {
            // SAFETY: To be audited
            unsafe
            {
                *b += a;
            }
        }
    }
}
