// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SuperPmi.Driver;

/// <summary>
/// A temporary directory (or the given one), removed on dispose unless <c>skipCleanup</c>. It makes
/// itself the current directory while it's alive unless <c>changeDirectory</c> is false.
/// </summary>
internal sealed class TempDir : IDisposable
{
    private readonly string? _previousDirectory;
    private readonly bool _skipCleanup;

    public TempDir(string? path = null, bool skipCleanup = false, bool changeDirectory = true)
    {
        Path = path ?? Directory.CreateTempSubdirectory().FullName;
        _skipCleanup = skipCleanup;
        if (changeDirectory)
        {
            _previousDirectory = Environment.CurrentDirectory;
            Environment.CurrentDirectory = Path;
        }
    }

    public string Path { get; }

    public void Dispose()
    {
        if (_previousDirectory is not null)
        {
            Environment.CurrentDirectory = _previousDirectory;
        }

        if (_skipCleanup)
        {
            return;
        }

        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Warning: failed to remove directory \"{Path}\": {e.Message}");
            try
            {
                foreach (string directory in Directory.EnumerateDirectories(Path, "*", SearchOption.AllDirectories))
                {
                    Log.Warning($"  Remaining directory: \"{directory}\"");
                }

                foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    Log.Warning($"  Remaining file: \"{file}\"");
                }
            }
            catch (Exception)
            {
            }
        }
    }
}

/// <summary>Changes the current directory for its lifetime.</summary>
internal sealed class ChangeDir : IDisposable
{
    private readonly string _previousDirectory = Environment.CurrentDirectory;

    public ChangeDir(string directory) => Environment.CurrentDirectory = directory;

    public void Dispose() => Environment.CurrentDirectory = _previousDirectory;
}

/// <summary>File system helpers.</summary>
internal static class FileUtil
{
    /// <summary>Copies the files accepted by <paramref name="match"/> from source into destination, keeping the directory structure.</summary>
    public static void CopyDirectory(string source, string destination, bool verboseOutput = false, bool verboseCopy = false, bool verboseSkip = false, Func<string, bool>? match = null)
    {
        bool displayCopy = verboseOutput || verboseCopy;
        bool displaySkip = verboseOutput || verboseSkip;
        foreach (string item in Directory.EnumerateFileSystemEntries(source))
        {
            string destinationItem = Path.Combine(destination, Path.GetFileName(item));
            if (Directory.Exists(item))
            {
                CopyDirectory(item, destinationItem, verboseOutput, verboseCopy, verboseSkip, match);
            }
            else if (match is null || match(item))
            {
                if (displayCopy)
                {
                    Console.WriteLine($"> copy {item} => {destinationItem}");
                }

                try
                {
                    Directory.CreateDirectory(destination);
                    File.Copy(item, destinationItem, overwrite: true);
                }
                catch (UnauthorizedAccessException e)
                {
                    Console.WriteLine($"Ignoring PermissionError: {e.Message}");
                }
            }
            else if (displaySkip)
            {
                Console.WriteLine($"> skipping {item}");
            }
        }
    }

    public static string RemovePrefix(string text, string prefix) =>
        text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : text;

    public static bool IsNonzeroLengthFile(string path) => File.Exists(path) && new FileInfo(path).Length != 0;

    /// <summary>Replaces non-alphanumeric characters with '_' and keeps the last 150 characters.</summary>
    public static string MakeSafeFilename(string s)
    {
        const int MaxLength = 150;
        StringBuilder safe = new(s.Length);
        foreach (char c in s)
        {
            safe.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        string result = safe.ToString();
        return result.Length > MaxLength ? result[^MaxLength..] : result;
    }

    public static string? FindFile(string name, IEnumerable<string> directories) =>
        directories.Select(directory => Path.Combine(directory, name)).FirstOrDefault(File.Exists);

    /// <summary>The file in the first PATH directory that has it (the name is used as is; no PATHEXT), or null.</summary>
    public static string? FindOnPath(string fileName) =>
        Environment.GetEnvironmentVariable("PATH") is string path ? FindFile(fileName, path.Split(Path.PathSeparator)) : null;

    /// <summary>Prepends a directory to the PATH of this process (and so of the processes it starts).</summary>
    public static void PrependToPath(string directory) =>
        Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));

    /// <summary>Creates and returns root/base_name, or root/base_name.N for the first N that doesn't exist yet.</summary>
    public static string CreateUniqueDirectoryName(string root, string baseName)
    {
        root = Path.GetFullPath(root);
        string fullPath = Path.Combine(root, baseName);
        for (int count = 1; Directory.Exists(fullPath); count++)
        {
            fullPath = Path.Combine(root, $"{baseName}.{count}");
        }

        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    /// <summary>Returns directory/base_name.extension, or directory/base_name.N.extension for the first N that doesn't exist yet.</summary>
    public static string CreateUniqueFileName(string directory, string baseName, string extension)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        string fullPath = Path.Combine(directory, $"{baseName}.{extension}");
        for (int count = 1; File.Exists(fullPath); count++)
        {
            fullPath = Path.Combine(directory, $"{baseName}.{count}.{extension}");
        }

        return fullPath;
    }

    /// <summary>All files under <paramref name="path"/> (or the file itself) accepted by <paramref name="match"/>, as full paths.</summary>
    public static List<string> GetFilesFromPath(string path, Func<string, bool>? match = null)
    {
        if (!Directory.Exists(path) && !File.Exists(path))
        {
            Log.Warning($"Warning: \"{path}\" is not a file or directory");
            return [];
        }

        path = Path.GetFullPath(path);
        if (Directory.Exists(path))
        {
            List<string> files = [];
            foreach (string item in Directory.EnumerateFileSystemEntries(path))
            {
                files.AddRange(GetFilesFromPath(item, match));
            }

            return files;
        }

        return match is null || match(path) ? [path] : [];
    }

    /// <summary>The path itself, or its deepest ancestor that exists, or null.</summary>
    public static string? GetDeepestExistingDirectory(string path)
    {
        path = Path.GetFullPath(path);
        string? current = path;
        while (current is not null && !Directory.Exists(current))
        {
            current = Path.GetDirectoryName(current);
        }

        return current;
    }

    /// <summary>Prints the ##vso command that sets an Azure DevOps pipeline variable.</summary>
    public static void SetPipelineVariable(string name, string value)
    {
        Console.WriteLine($"{name} -> {value}");
        Console.WriteLine($"##vso[task.setvariable variable={name}]{value}");
    }
}
