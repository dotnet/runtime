// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

if (System.Array.IndexOf(args, "MainThreadExportTest") >= 0)
    MainThreadExportTest.MarkMain();

System.Console.WriteLine("WasmBasicTestApp");
System.Console.Error.WriteLine("WasmBasicTestApp stderr");
