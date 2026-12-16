// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>Assembly and JIT naming helpers.</summary>
internal static class Assemblies
{
    private static readonly string[] s_referencePatterns = ["System.*.dll", "Microsoft.*.dll", "mscorlib.dll", "netstandard.dll"];

    /// <summary>The file name without extension, lower-cased.</summary>
    public static string GetSimpleName(string fileName) => Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();

    /// <summary>The crossgen2 arguments for compiling <paramref name="inputs"/> in a collection.</summary>
    public static List<string> Crossgen2CollectionArgs(IReadOnlyList<string> inputs, string references, IReadOnlyList<string>? compositeReferences, bool crossTarget)
    {
        List<string> args = [.. inputs];
        if (compositeReferences is not null)
        {
            args.AddRange(["--composite", "-O"]);
            HashSet<string> rooted = [.. inputs.Select(GetSimpleName)];
            args.AddRange(compositeReferences.Where(path => !rooted.Contains(GetSimpleName(path))).Select(path => $"-u:\"{path}\""));
        }

        args.AddRange(s_referencePatterns.Select(pattern => "-r:" + Path.Combine(references, pattern)));
        if (crossTarget && compositeReferences is null)
        {
            args.AddRange(new[] { references, Path.GetDirectoryName(inputs[0])! }.Select(directory => "-r:" + Path.Combine(directory, "*.dll")));
        }

        return args;
    }

    /// <summary>Whether the file is a PE image with a CLI header.</summary>
    public static bool IsManagedAssembly(string fileName)
    {
        try
        {
            using FileStream file = File.OpenRead(fileName);
            Span<byte> buffer = stackalloc byte[8];
            if (ReadAt(file, 0, buffer[..2]) != 2 || buffer[0] != 'M' || buffer[1] != 'Z')
            {
                return false;
            }

            if (ReadAt(file, 0x3C, buffer[..4]) != 4)
            {
                return false;
            }

            long peHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
            if (ReadAt(file, peHeaderOffset, buffer[..4]) != 4 || !buffer[..4].SequenceEqual("PE\0\0"u8))
            {
                return false;
            }

            long optionalHeaderOffset = peHeaderOffset + 4 + 20;
            if (ReadAt(file, optionalHeaderOffset, buffer[..2]) != 2)
            {
                return false;
            }

            long dataDirectoryOffset = BinaryPrimitives.ReadUInt16LittleEndian(buffer) switch
            {
                0x10B => optionalHeaderOffset + 96,
                0x20B => optionalHeaderOffset + 112,
                _ => -1,
            };
            return dataDirectoryOffset >= 0
                && ReadAt(file, dataDirectoryOffset + 14 * 8, buffer) == 8
                && BinaryPrimitives.ReadUInt32LittleEndian(buffer) != 0
                && BinaryPrimitives.ReadUInt32LittleEndian(buffer[4..]) != 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The JIT file name for the host OS: clrjit.dll / libclrjit.so / libclrjit.dylib, or the cross-compiling
    /// clrjit_{universal|win|unix}_{target_arch}_{host_arch} flavor when targeting a different OS or architecture.
    /// </summary>
    public static string DetermineJitName(string hostOs, string? targetOs = null, string? hostArch = null, string? targetArch = null, bool useCrossCompileJit = false)
    {
        string baseName = "clrjit";
        if (useCrossCompileJit || hostArch != targetArch || (targetOs is not null && hostOs != targetOs))
        {
            string osName = targetArch!.StartsWith("arm", StringComparison.Ordinal) || targetArch.StartsWith("wasm", StringComparison.Ordinal) ? "universal"
                : targetOs == "windows" ? "win"
                : targetOs is "osx" or "linux" ? "unix"
                : throw new SpmiException("Unknown target OS.");
            baseName = $"clrjit_{osName}_{targetArch}_{hostArch}";
        }

        return hostOs switch
        {
            "osx" => $"lib{baseName}.dylib",
            "linux" => $"lib{baseName}.so",
            "windows" => $"{baseName}.dll",
            _ => throw new SpmiException("Unknown host OS."),
        };
    }

    private static int ReadAt(FileStream file, long offset, Span<byte> buffer)
    {
        if (offset >= file.Length)
        {
            return 0;
        }

        file.Position = offset;
        return file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
    }
}
