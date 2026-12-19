// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.WebAssembly.Build.Tasks;

public sealed class GenerateWasmTimezoneDataBlob : Task
{
    [Required]
    public string TimezoneDataDirectory { get; set; } = "";

    [Required]
    public string ProjectDirectory { get; set; } = "";

    [Required]
    public string OutputFile { get; set; } = "";

    public override bool Execute()
    {
        try
        {
            string directory = Path.GetFullPath(Path.Combine(ProjectDirectory, TimezoneDataDirectory));
            if (!Directory.Exists(directory))
                throw new LogAsErrorException($"Timezone data directory '{directory}' does not exist.");

            directory = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
            string[] names = files.Select(file => file.Substring(directory.Length).Replace(Path.DirectorySeparatorChar, '/')).ToArray();
            Array.Sort(names, files, StringComparer.Ordinal);
            foreach (string name in names)
            {
                if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_+./-]+\z"))
                    throw new LogAsErrorException($"Timezone data file '{name}' must use only letters, digits, '_', '+', '.', '-' and directory separators.");
            }

            int zoneTabIndex = Array.BinarySearch(names, "zone.tab", StringComparer.Ordinal);
            if (zoneTabIndex < 0 || !HasTzifFile(files, zoneTabIndex))
                throw new LogAsErrorException($"Timezone data directory '{directory}' must contain zone.tab and compiled TZif files.");

            using TempFileName temporaryFile = new();
            File.WriteAllBytes(temporaryFile.Path, BuildData(names, files));

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(OutputFile))!);
            Utils.CopyIfDifferent(temporaryFile.Path, OutputFile, useHash: false);

            return true;
        }
        catch (Exception ex) when (ex is LogAsErrorException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            Log.LogError($"Could not generate Wasm timezone data: {ex.Message}");
            return false;
        }
    }

    private static byte[] BuildData(string[] names, string[] files)
    {
        // See pal_datetime_time_zone_data.c for the layout. Offsets are relative to the
        // start of the blob, so the object needs no data relocations or native pointers.
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(names.Length);
        const int EntrySize = 2 * sizeof(int);
        int namesOffset = checked(2 * sizeof(int) + names.Length * EntrySize);
        data.Position = namesOffset;
        foreach (string name in names)
        {
            writer.Write(Encoding.ASCII.GetBytes(name));
            writer.Write((byte)0);
        }

        for (int i = 0; i < files.Length; i++)
        {
            int dataOffset = checked((int)data.Position);
            using (FileStream file = File.OpenRead(files[i]))
                file.CopyTo(data);

            data.Position = sizeof(int) + i * EntrySize;
            writer.Write(dataOffset);
            writer.Write(namesOffset);
            data.Position = data.Length;
            namesOffset += names[i].Length + 1;
        }

        int dataEnd = checked((int)data.Length);
        data.Position = sizeof(int) + names.Length * EntrySize;
        writer.Write(dataEnd);

        return data.ToArray();
    }

    private static bool HasTzifFile(string[] files, int zoneTabIndex)
    {
        for (int i = 0; i < files.Length; i++)
        {
            if (i != zoneTabIndex && IsTzifFile(files[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTzifFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return stream.ReadByte() == 'T' && stream.ReadByte() == 'Z' &&
            stream.ReadByte() == 'i' && stream.ReadByte() == 'f';
    }
}
