// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Threading.Tasks;

[assembly: SupportedOSPlatform("browser")]

await Task.Delay(1);
BrowserInterop.TestOutput($"IsDynamicCodeSupported: {RuntimeFeature.IsDynamicCodeSupported}");
return 42;

internal static partial class BrowserInterop
{
    [JSImport("testOutput", "main.js")]
    internal static partial void TestOutput(string message);

    [JSExport]
    internal static string GetGreeting() => "Hello, Browser!";
}
