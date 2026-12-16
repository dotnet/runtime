// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace UnmanagedCallbackAotProfile
{
    public unsafe class Test
    {
        public static int Main() => InvokeCallback(41);

        // The only method in the AOT profile.
        public static int InvokeCallback(int value) => invoke_callback(&Callback, value);

        [UnmanagedCallersOnly]
        private static int Callback(int value)
        {
            Console.WriteLine($"TestOutput -> Callback({value})");
            return value + 1;
        }

        [DllImport("callback")]
        private static extern int invoke_callback(delegate* unmanaged<int, int> callback, int value);
    }
}
