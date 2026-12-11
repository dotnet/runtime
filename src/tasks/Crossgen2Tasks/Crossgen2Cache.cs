// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Build.Tasks;

// Port together with RunReadyToRunCompiler to dotnet/sdk.
internal static class Crossgen2Cache
{
    private static readonly SearchValues<char> s_unsupportedPathCharacters = SearchValues.Create("\"\r\n*?");

    internal static StringComparer PathComparer { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static void Report(TaskLoggingHelper log, string message)
        => log.LogMessage(MessageImportance.Normal, $"Crossgen2 cache {message}");

    internal static bool IsCacheFailure(Exception ex)
        => ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or BadImageFormatException or FormatException;

    internal static string InputPath(string path)
    {
        // These strings are embedded in a response file, not passed as an argv array.
        if (!Path.IsPathFullyQualified(path) || path.AsSpan().ContainsAny(s_unsupportedPathCharacters) ||
            char.IsWhiteSpace(path[^1]))
        {
            throw new InvalidDataException($"Unsupported response-file path: '{path}'.");
        }
        string fullPath = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            string relative = path.Substring(Path.GetPathRoot(path)!.Length).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                fullPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                relative.Contains(':') ||
                relative.Split(Path.DirectorySeparatorChar).Any(part => part is not ("." or "..") && (part.EndsWith('.') || part.EndsWith(' '))))
            {
                throw new InvalidDataException($"Unsupported Windows path alias: '{path}'.");
            }
        }
        return fullPath;
    }

    internal static InvocationDescription DescribeInvocation(string[] compilerDependencies, string input, ITaskItem[] references,
        ITaskItem[]? profiles, string[] outputs, string response, string command, string workingDirectory)
    {
#pragma warning disable IL3000 // MSBuild tasks are loaded from assemblies on disk.
        string taskAssemblyPath = typeof(RunReadyToRunCompiler).Assembly.Location;
#pragma warning restore IL3000
        if (string.IsNullOrEmpty(taskAssemblyPath))
        {
            throw new InvalidDataException("The task assembly has no on-disk location.");
        }
        return DescribeInvocation(taskAssemblyPath,
            compilerDependencies,
            references.Select(reference => reference.ItemSpec).Prepend(input),
            outputs, response, command, workingDirectory, [], profiles?.Select(profile => profile.ItemSpec) ?? []);
    }

    internal static InvocationDescription DescribeInvocation(string taskIdentity, IEnumerable<string> compilerDependencies,
        IEnumerable<string> assemblyInputs, string[] outputs, string response, string command, string workingDirectory,
        IEnumerable<string> additionalContext, IEnumerable<string> profiles)
    {
        var files = new List<string>();
        AddFile(taskIdentity);
        foreach (string dependency in compilerDependencies)
        {
            AddFile(dependency);
        }
        foreach (string assembly in assemblyInputs)
        {
            AddAssembly(assembly);
        }
        foreach (string profile in profiles)
        {
            AddFile(profile);
        }
        return new InvocationDescription(InvocationInputs.FromFiles(files.Distinct(PathComparer).ToArray()), new[]
        {
            Path.GetFullPath(workingDirectory),
            Environment.GetEnvironmentVariable("DOTNET_PROCESSOR_COUNT") ?? "",
            response ?? "",
            command ?? ""
        }.Concat(additionalContext).ToArray(), InvocationOutputs.FromFiles(outputs));

        void AddFile(string path)
        {
            path = InputPath(path);
            files.Add(path);
        }

        void AddAssembly(string path)
        {
            path = InputPath(path);
            AddFile(path);
            using FileStream stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                // The compiler ignores native PE files; their content is already part of the key.
                return;
            }
            MetadataReader metadata = pe.GetMetadataReader();
            if (metadata.AssemblyFiles.Count != 0)
            {
                throw new InvalidDataException($"Multi-file assemblies are not supported: '{path}'.");
            }
            foreach ((string symbolPath, BlobContentId identity) in GetSymbolCandidates(pe, path, workingDirectory))
            {
                AddSymbols(symbolPath, identity);
            }
        }

        void AddSymbols(string path, BlobContentId identity)
        {
            AddFile(path);
            try
            {
                using FileStream file = File.OpenRead(path);
                Crossgen2CacheInvocation.ValidateInputSymbols(file, identity);
            }
            catch (FileNotFoundException)
            {
                // Missing symbol candidates are declared so their absence participates in the key.
            }
            catch (DirectoryNotFoundException)
            {
                // Missing symbol candidates are declared so their absence participates in the key.
            }
        }
    }

    private static IEnumerable<(string Path, BlobContentId Identity)> GetSymbolCandidates(PEReader pe, string assembly, string workingDirectory)
    {
        // The compiler tries rooted CodeView paths before candidates beside the PE.
        // Include absence too, so creating a previously missing PDB invalidates the key.
        var entries = pe.ReadDebugDirectory();
        for (int i = 0; i < entries.Length; i++)
        {
            DebugDirectoryEntry entry = entries[i];
            if (entry.Type != DebugDirectoryEntryType.CodeView)
            {
                continue;
            }
            CodeViewDebugDirectoryData codeView = pe.ReadCodeViewDebugDirectoryData(entry);
            string pdb = codeView.Path;
            var identity = new BlobContentId(codeView.Guid, entry.Stamp);
            if (Path.IsPathRooted(pdb))
            {
                if (!Path.IsPathFullyQualified(pdb) && Path.GetPathRoot(pdb)!.Length != 1)
                {
                    // Preserve per-drive resolution for normal execution; AddFile rejects this for caching.
                    yield return (pdb, identity);
                }
                else
                {
                    // Unix-style CodeView paths in Windows assemblies are rooted on the compiler's current drive.
                    string rootedPdb = Path.GetFullPath(pdb, Path.GetFullPath(workingDirectory));
                    // A path on a drive that doesn't exist (such as the build machine's) cannot be opened
                    // by the compiler, and opening it throws an IOException rather than FileNotFoundException.
                    if (Directory.Exists(Path.GetPathRoot(rootedPdb)))
                    {
                        yield return (rootedPdb, identity);
                    }
                }
            }
            yield return (Path.Combine(Path.GetDirectoryName(assembly)!, Path.GetFileName(pdb)), identity);
        }
    }
}
