// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

if (args is ["latched-exit"])
{
    System.Environment.ExitCode = 37;
    return;
}

System.Console.WriteLine("WasmBasicTestApp");
System.Console.Error.WriteLine("WasmBasicTestApp stderr");
