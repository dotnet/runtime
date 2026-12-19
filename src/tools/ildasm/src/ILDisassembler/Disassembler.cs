// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Disassembles a PE image, or the metadata and IL of a mixed-mode (C++/CLI) object file, into IL assembler source that
/// ilasm can reassemble. Of a library (.lib) of such object files, it shows the metadata of each.
/// </summary>
public sealed class Disassembler : IDisposable
{
    private readonly PEReader? _peReader;
    private readonly Options _options;
    private readonly bool _objectFile;

    /// <summary>The object files of a library, which has no <see cref="_peReader"/>.</summary>
    private readonly List<(string Name, byte[]? Image)>? _archive;

    /// <param name="peStream">
    /// The PE image or, in a seekable stream, the object file or library. The disassembler takes ownership of the stream.
    /// </param>
    /// <param name="options">What to disassemble and how.</param>
    public Disassembler(Stream peStream, Options? options = null)
    {
        _options = options ?? new Options();
        _peReader = Open(peStream, out _objectFile, out _archive);
    }

    private static PEReader? Open(Stream stream, out bool objectFile, out List<(string Name, byte[]? Image)>? archive)
    {
        objectFile = false;
        archive = null;
        if (stream.CanSeek)
        {
            // Anything but a PE image (which starts with "MZ") may be an object file.
            long start = stream.Position;
            Span<byte> magic = stackalloc byte[2];
            if (stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false) == magic.Length && !magic.SequenceEqual("MZ"u8))
            {
                stream.Position = start;
                byte[] file = new byte[stream.Length - start];
                stream.ReadExactly(file);
                if (ObjectFile.TryCreateImage(file, out byte[]? image))
                {
                    stream.Dispose();
                    objectFile = true;
                    return new PEReader(ImmutableCollectionsMarshal.AsImmutableArray(image));
                }

                if (ObjectFile.TryReadArchive(file, out List<(string Name, byte[]? Image)> members))
                {
                    stream.Dispose();
                    archive = members;
                    return null;
                }
            }

            stream.Position = start;
        }

        return new PEReader(stream);
    }

    /// <summary>
    /// Disassembles the image to the specified output, writing error messages to the console.
    /// </summary>
    /// <returns>true on success.</returns>
    public bool Disassemble(TextWriter output) => Disassemble(output, Console.Error);

    /// <summary>
    /// Disassembles the image to the specified output.
    /// </summary>
    /// <returns>true on success.</returns>
    public bool Disassemble(TextWriter output, TextWriter error)
    {
        string inputFileName = _options.InputFileName ?? "<stream>";
        if (_archive is not null)
        {
            return new Dasm(null, _options, inputFileName, output, error, objectFile: true).DumpArchive(_archive);
        }

        bool headers = _options.ShowHeaders;
        foreach (IMetadataDisassembler d in _options.MetadataDisassemblers)
        {
            headers |= d.Phase == DisassemblyPhase.Headers;
        }

        // An image without metadata only has headers to show.
        if (!_peReader!.HasMetadata && !headers)
        {
            output.Write("\n" + "//  .NET IL Disassembler.  Version " + Dasm.ProductVersion + "\n\n");
            error.WriteLine($"error : '{inputFileName}' has no valid CLR header and cannot be disassembled");
            return false;
        }

        return new Dasm(_peReader!, _options, inputFileName, output, error, _objectFile).DumpFile();
    }

    public void Dispose()
    {
        _peReader?.Dispose();
    }
}
