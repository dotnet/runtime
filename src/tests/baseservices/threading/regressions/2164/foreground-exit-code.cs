// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using TestLibrary;

public class Test_foreground_exit_code
{
    public static void Main()
    {
        if (!PlatformDetection.IsMultithreadingSupported)
        {
            Environment.ExitCode = 100;
            return;
        }

        Environment.ExitCode = 101;
        new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(100));
            Environment.ExitCode = 100;
        }).Start();
    }
}
