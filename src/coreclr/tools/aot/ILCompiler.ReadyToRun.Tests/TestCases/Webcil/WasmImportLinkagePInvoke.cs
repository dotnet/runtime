// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

public static class WasmImportLinkagePInvoke
{
    [WasmImportLinkage]
    [DllImport("test:module/interface@1.0.0", EntryPoint = "[method]resource.call")]
    private static extern int Imported(int value);

    [WasmImportLinkage]
    [DllImport("test:module/interface@1.0.0", EntryPoint = "[method]resource.call")]
    private static extern double ImportedDouble(double value);

    [DllImport("NotDirect", EntryPoint = "NotDirect_Call")]
    private static extern int NotDirect(int value);

    [DllImport("QCall", EntryPoint = "QCall_Test")]
    private static extern int QCallTarget(int value);

    public static int CallImported(int value) => Imported(value);

    public static double CallImportedDouble(double value) => ImportedDouble(value);

    public static int CallNotDirect(int value) => NotDirect(value);

    public static int CallQCallTarget(int value) => QCallTarget(value);
}
