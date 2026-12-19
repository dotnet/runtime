// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.WebAssembly.Build.Tasks;

public sealed class GenerateWasmTimezoneData : Task
{
    [Required]
    public string TimezoneDataDirectory { get; set; } = "";

    [Required]
    public string ProjectDirectory { get; set; } = "";

    [Required]
    public string OutputFile { get; set; } = "";

    [Output]
    public ITaskItem[] DataFiles { get; private set; } = Array.Empty<ITaskItem>();

    public override bool Execute()
    {
        try
        {
            string directory = Path.GetFullPath(Path.Combine(ProjectDirectory, TimezoneDataDirectory));
            if (!Directory.Exists(directory))
                throw new LogAsErrorException($"WasmCustomTimezoneDataDirectory '{directory}' does not exist.");

            if (directory.IndexOfAny(new[] { '"', ';', '\r', '\n' }) >= 0 ||
                (Path.DirectorySeparatorChar != '\\' && directory.IndexOf('\\') >= 0))
                throw new LogAsErrorException($"WasmCustomTimezoneDataDirectory '{directory}' contains characters that cannot be embedded in the timezone configuration.");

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
                throw new LogAsErrorException($"WasmCustomTimezoneDataDirectory '{directory}' must contain zone.tab and compiled TZif files.");

            var dataIndexByHash = new Dictionary<string, int>(files.Length, StringComparer.Ordinal);
            var uniqueNames = new List<string>();
            int[] fileIndices = new int[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                string hash = Utils.ComputeHashEx(files[i], Utils.HashAlgorithmType.SHA256);
                if (!dataIndexByHash.TryGetValue(hash, out int dataIndex))
                {
                    dataIndex = uniqueNames.Count;
                    dataIndexByHash.Add(hash, dataIndex);
                    uniqueNames.Add(names[i]);
                }

                fileIndices[i] = dataIndex;
            }

            using TempFileName temporaryFile = new();
            using (var writer = new StreamWriter(temporaryFile.Path, false, new UTF8Encoding(false)))
            {
                writer.WriteLine($"#define TZ_FILES_DIR \"{directory.Replace('\\', '/')}\"");
                writer.WriteLine($"#define TZ_FILES {string.Join(", ", names.Select(name => $"\"{name}\""))}");
                writer.WriteLine($"#define TZ_UNIQUE_FILES {string.Join(", ", uniqueNames.Select(name => $"\"{name}\""))}");
                writer.WriteLine($"#define TZ_FILE_INDICES {string.Join(", ", fileIndices)}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(OutputFile))!);
            Utils.CopyIfDifferent(temporaryFile.Path, OutputFile, useHash: false);
            DataFiles = files.Select(file => (ITaskItem)new TaskItem(file)).ToArray();

            return true;
        }
        catch (Exception ex) when (ex is LogAsErrorException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.LogError($"Could not generate custom timezone data: {ex.Message}");
            return false;
        }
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
