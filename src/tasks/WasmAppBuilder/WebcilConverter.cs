// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Collections.Immutable;
using System.Reflection.PortableExecutable;

using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.WebAssembly.Build.Tasks;

/// <summary>
/// Reads a .NET assembly in a normal PE COFF file and writes it out as a Webcil file
/// </summary>
public class WebcilConverter
{
    private readonly string _inputPath;
    private readonly string _outputPath;

    private readonly NET.WebAssembly.Webcil.WebcilConverter _converter;

    private LogAdapter Log { get; }
    private WebcilConverter(NET.WebAssembly.Webcil.WebcilConverter converter, string inputPath, string outputPath, LogAdapter logger)
    {
        _converter = converter;
        _inputPath = inputPath;
        _outputPath = outputPath;
        Log = logger;
    }

    public static WebcilConverter FromPortableExecutable(string inputPath, string outputPath, LogAdapter logger, int webcilVersion = 0, bool memory64 = false)
        => FromPortableExecutable(inputPath, outputPath, logger, webcilVersion, memory64, sharedMemory: false);

    internal static WebcilConverter FromPortableExecutable(string inputPath, string outputPath, LogAdapter logger, int webcilVersion, bool memory64, bool sharedMemory)
    {
        var converter = NET.WebAssembly.Webcil.WebcilConverter.FromPortableExecutable(inputPath, outputPath, webcilVersion, memory64, sharedMemory);
        return new WebcilConverter(converter, inputPath, outputPath, logger);
    }

    /// <summary>Whether to emit producers and build_id sections in the wrapped module.</summary>
    public bool EmitMetadataSections
    {
        get => _converter.EmitMetadataSections;
        set => _converter.EmitMetadataSections = value;
    }

    public void ConvertToWebcil()
    {
        Log.LogMessage(MessageImportance.Low, $"Converting to Webcil: input {_inputPath} output: {_outputPath}");
        _converter.ConvertToWebcil();
    }

}
