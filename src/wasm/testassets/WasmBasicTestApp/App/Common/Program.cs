// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

if (System.Array.IndexOf(args, "MainThreadExportTest") >= 0)
    MainThreadExportTest.MarkMain();

#if TEST_DEFERRED_MAIN_INTEROP
if (System.Array.IndexOf(args, "DeferredMainThreadExportTest") >= 0)
    await MainThreadExportTest.WaitForMainRelease();
#endif

System.Console.WriteLine("WasmBasicTestApp");
System.Console.Error.WriteLine("WasmBasicTestApp stderr");
