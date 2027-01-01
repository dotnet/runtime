// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices.JavaScript;

public partial class LocalTimeZoneTest
{
    // Reports how the runtime sees the local time zone of the browser that runs it.
    [JSExport]
    public static void Run()
    {
        TimeZoneInfo local = TimeZoneInfo.Local;
        TestOutput.WriteLine($"TZ is {Environment.GetEnvironmentVariable("TZ") ?? "<unset>"}");
        TestOutput.WriteLine($"Local time zone is {local.Id}");
        TestOutput.WriteLine($"Local BaseUtcOffset is {local.BaseUtcOffset}");
    }
}
