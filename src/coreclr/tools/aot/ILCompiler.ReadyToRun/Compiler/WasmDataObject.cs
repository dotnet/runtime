// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using ILCompiler.ObjectWriter;

namespace ILCompiler;

public static class WasmDataObject
{
    public static void Write(string outputPath, string symbol, byte[] contents, bool is64Bit)
    {
        using var buffer = new MemoryStream();
        WasmRelocatableObjectWriter.EmitDataObject(buffer, symbol, contents, is64Bit);
        byte[] objectBytes = buffer.ToArray();
        if (File.Exists(outputPath) && objectBytes.AsSpan().SequenceEqual(File.ReadAllBytes(outputPath)))
            return;

        File.WriteAllBytes(outputPath, objectBytes);
    }
}
