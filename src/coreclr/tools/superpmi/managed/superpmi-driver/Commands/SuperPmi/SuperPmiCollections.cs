// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace SuperPmi.Driver;

/// <summary>The MCH collections: Azure Storage listing, download and upload, the local cache, private stores, and merging.</summary>
internal static class SuperPmiCollections
{
    private static string CollectionsUriPrefix => $"{SpmiStorage.SuperPmiContainerUri}/{SpmiStorage.CollectionsRootFolder}/";

    /// <summary>
    /// The collections in Azure Storage accepted by <paramref name="pathFilter"/>, as paths relative to the collections
    /// folder (&lt;jit-ee-guid&gt;/&lt;os&gt;/&lt;architecture&gt;/&lt;filename&gt;), or null on failure.
    /// </summary>
    public static List<string>? ListSuperPmiCollectionsContainer(Func<string, bool> pathFilter)
    {
        // The listing returns at most 5000 results per request; a <NextMarker> continues it with "&marker=...".
        // The anonymous (unversioned) listing includes the blob <Url> elements.
        List<string> paths = [];
        string listUriBase = SpmiStorage.SuperPmiContainerUri + "?restype=container&comp=list&prefix=" + SpmiStorage.CollectionsRootFolder + "/";
        string marker = "";
        while (true)
        {
            string listUri = listUriBase + marker;
            string contents;
            try
            {
                contents = Download.GetString(listUri, authenticate: Download.AuthenticateUsingAzure);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or SpmiException)
            {
                Log.Error($"Didn't find any collections using {listUri}");
                Log.Error($"  Error: {e.Message}");
                return null;
            }

            foreach (string item in contents.Split("<Url>").Skip(1))
            {
                string url = item.Split("</Url>")[0].Trim();
                string path = FileUtil.RemovePrefix(url, CollectionsUriPrefix);
                if (pathFilter(path))
                {
                    paths.Add(path);
                }
            }

            int start = contents.IndexOf("<NextMarker>", StringComparison.Ordinal);
            int end = start < 0 ? -1 : contents.IndexOf("</NextMarker>", start, StringComparison.Ordinal);
            if (end < 0 || end == start + "<NextMarker>".Length)
            {
                break;
            }

            marker = "&marker=" + contents[(start + "<NextMarker>".Length)..end];
        }

        return paths;
    }

    private static bool MatchesFilter(SuperPmiSettings s, string path) =>
        s.Filter is null || s.Filter.Any(filter => path.Contains(filter.ToLowerInvariant(), StringComparison.Ordinal));

    /// <summary>
    /// Resolves MCH file locations (from -mch_files or private stores) to local MCH/MC files: UNC paths (on Windows)
    /// and URLs are downloaded (with any .mct files next to .mch files) into <paramref name="mchCacheDir"/>, and
    /// directories are searched recursively.
    /// </summary>
    public static List<string> ProcessLocalMchFiles(SuperPmiSettings s, IReadOnlyList<string> mchFiles, string mchCacheDir)
    {
        Directory.CreateDirectory(mchCacheDir);

        List<string> urls = [];
        List<string> localMchFiles = [];
        foreach (string item in mchFiles)
        {
            if (s.HostOs == "windows" && item.StartsWith(@"\\", StringComparison.Ordinal))
            {
                string mchFile = Path.GetFullPath(item);
                if (File.Exists(mchFile) && mchFile.EndsWith(".mch", StringComparison.Ordinal))
                {
                    urls.Add(mchFile);
                    string mctFile = mchFile + ".mct";
                    if (File.Exists(mctFile))
                    {
                        urls.Add(mctFile);
                    }
                }
                else
                {
                    urls.AddRange(FileUtil.GetFilesFromPath(mchFile, path => SuperPmiTools.HasExtension(path, ".mch", ".mc", ".mct", ".zip")));
                }
            }
            else if (Download.IsUrl(item))
            {
                urls.Add(item);
            }
            else if (Directory.Exists(item))
            {
                localMchFiles.AddRange(FileUtil.GetFilesFromPath(item, path => SuperPmiTools.HasExtension(path, ".mch", ".mc")));
            }
            else
            {
                localMchFiles.Add(item);
            }
        }

        urls = [.. urls.Where(url => MatchesFilter(s, url.ToLowerInvariant()))];

        if (urls.Count != 0)
        {
            localMchFiles.AddRange(Download.DownloadFiles(urls, mchCacheDir, isAzureStorage: true, displayProgress: !s.NoProgress) ?? []);
        }

        // Also try to get the .mct file of each .mch / .mch.zip file, if it isn't in the list already.
        List<string> mctUrls = [];
        foreach (string url in urls)
        {
            if (url.EndsWith(".mch", StringComparison.Ordinal) || url.EndsWith(".mch.zip", StringComparison.Ordinal))
            {
                string mctUrl = url.Replace(".mch", ".mch.mct", StringComparison.Ordinal);
                if (!urls.Contains(mctUrl))
                {
                    mctUrls.Add(mctUrl);
                }
            }
        }

        if (mctUrls.Count != 0)
        {
            localMchFiles.AddRange(Download.DownloadFiles(mctUrls, mchCacheDir, failIfNotFound: false, isAzureStorage: true, displayProgress: !s.NoProgress) ?? []);
        }

        return [.. localMchFiles.Where(file => SuperPmiTools.HasExtension(file, ".mch", ".mc"))];
    }

    /// <summary>
    /// The local MCH files or directories to use: exactly the -mch_files if given; otherwise the download cache for the
    /// JIT-EE version, target OS and MCH architecture if it exists (unless --force_download), else the collections
    /// downloaded from Azure Storage into it, plus the matching directories of the private stores.
    /// </summary>
    public static List<string> ProcessMchFilesArg(SuperPmiSettings s)
    {
        string mchCacheDir = Path.Combine(s.SpmiLocation, "mch", $"{s.JitEeVersion}.{s.TargetOs}.{s.MchArch}");

        if (s.MchFiles is not null)
        {
            return ProcessLocalMchFiles(s, s.MchFiles, mchCacheDir);
        }

        if (Directory.Exists(mchCacheDir) && !s.ForceDownload)
        {
            Log.Info($"Found download cache directory \"{mchCacheDir}\" and --force_download not set; skipping download");
            return [mchCacheDir];
        }

        string? rootSpaceDirectory = FileUtil.GetDeepestExistingDirectory(s.SpmiLocation);
        (long Total, long Free)? before = rootSpaceDirectory is null ? null : GetDiskUsageGb(rootSpaceDirectory);
        if (before is { } b)
        {
            Log.Debug($"Disk usage ({rootSpaceDirectory}): total {NumberFormat.Int(b.Total)} GB; free {NumberFormat.Int(b.Free)} GB");
        }

        List<string> localMchPaths = DownloadMchFromAzure(s, mchCacheDir);

        if (before is { } b2 && GetDiskUsageGb(rootSpaceDirectory!) is { } after)
        {
            Log.Debug($"Disk usage ({rootSpaceDirectory}): total {NumberFormat.Int(after.Total)} GB; free {NumberFormat.Int(after.Free)} GB; consumed by download {NumberFormat.Int(b2.Free - after.Free)} GB");
        }

        if (s.PrivateStore is not null)
        {
            // Like the Azure Storage collections, only the existing directories for the JIT-EE version, target OS and MCH architecture.
            List<string> filteredStores = [.. s.PrivateStore
                .Select(store => Path.GetFullPath(Path.Combine(store, s.JitEeVersion, s.TargetOs, s.MchArch)))
                .Where(Directory.Exists)];
            localMchPaths.AddRange(ProcessLocalMchFiles(s, filteredStores, mchCacheDir));
        }

        return localMchPaths;
    }

    private static (long Total, long Free)? GetDiskUsageGb(string directory)
    {
        try
        {
            DriveInfo drive = new(directory);
            return (drive.TotalSize / 1024 / 1024 / 1024, drive.AvailableFreeSpace / 1024 / 1024 / 1024);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Downloads the Azure Storage collections for the JIT-EE version, target OS and MCH architecture (matching -filter), with azcopy if it's on the PATH.</summary>
    public static List<string> DownloadMchFromAzure(SuperPmiSettings s, string targetDir)
    {
        string blobFilterString = $"{s.JitEeVersion}/{s.TargetOs}/{s.MchArch}/".ToLowerInvariant();
        string? azcopyPath = FileUtil.FindOnPath(OperatingSystem.IsWindows() ? "azcopy.exe" : "azcopy");

        if (azcopyPath is null || Download.AuthenticateUsingAzure)
        {
            List<string>? paths = ListSuperPmiCollectionsContainer(path =>
            {
                path = path.ToLowerInvariant();
                return path.StartsWith(blobFilterString, StringComparison.Ordinal) && MatchesFilter(s, path);
            });
            if (paths is not { Count: > 0 })
            {
                Console.WriteLine($"No Azure Storage MCH files to download from {blobFilterString}");
                return [];
            }

            return Download.DownloadFiles([.. paths.Select(path => CollectionsUriPrefix + path)], targetDir, isAzureStorage: true, displayProgress: !s.NoProgress) ?? [];
        }

        Log.Info("azcopy was found in PATH; will use azcopy for download");
        List<string> localPaths = [];
        using TempDirectory temp = new();
        List<string> command = [azcopyPath, "cp", $"{CollectionsUriPrefix}{blobFilterString}*", temp.Path];
        if (s.Filter is not null)
        {
            command.Add("--include-pattern");
            command.Add(string.Join(";", s.Filter.Select(filter => "*" + filter + "*")));
        }

        // Logging to a file streams the output to the console.
        string azcopyLogPath = Path.Combine(temp.Path, "azcopy.log");
        ProcessRunner.RunCommand(command, temp.Path, outputFile: azcopyLogPath);
        File.Delete(azcopyLogPath);

        Directory.CreateDirectory(targetDir);
        foreach (string downloadPath in Directory.EnumerateFiles(temp.Path))
        {
            string file = Path.GetFileName(downloadPath);
            if (SuperPmiTools.HasExtension(file, ".zip", ".tar.gz"))
            {
                Log.Info($"Uncompress {downloadPath} => {targetDir}");
                localPaths.AddRange(SuperPmiTools.HasExtension(file, ".zip") ? Download.ExtractZip(downloadPath, targetDir) : Download.ExtractTarGz(downloadPath, targetDir));
            }
            else
            {
                Log.Info($"Copy {downloadPath} => {targetDir}");
                string targetPath = Path.Combine(targetDir, file);
                File.Copy(downloadPath, targetPath, overwrite: true);
                localPaths.Add(targetPath);
            }
        }

        return localPaths;
    }

    /// <summary>The non-empty .mch files under -mch_files, each followed by its non-empty .mct file, if any.</summary>
    private static List<string> GetFilesToUpload(SuperPmiSettings s)
    {
        List<string> files = [.. (s.MchFiles ?? []).SelectMany(item => FileUtil.GetFilesFromPath(item, path => path.EndsWith(".mch", StringComparison.Ordinal)))];
        List<string> filesToUpload = [];
        foreach (string file in files)
        {
            if (file.EndsWith(".mch", StringComparison.Ordinal) && new FileInfo(file).Length > 0)
            {
                filesToUpload.Add(file);
                string mctFile = file + ".mct";
                if (File.Exists(mctFile) && new FileInfo(mctFile).Length > 0)
                {
                    filesToUpload.Add(mctFile);
                }
            }
        }

        Log.Info("Uploading:");
        foreach (string item in filesToUpload)
        {
            Log.Info($"  {item}");
        }

        return filesToUpload;
    }

    /// <summary>Zips each file and passes (file, zip name, zip path) to <paramref name="upload"/>, logging the sizes.</summary>
    private static void ZipAndUpload(List<string> filesToUpload, Action<string, string, string> upload)
    {
        long totalBytesUploaded = 0;
        using (TempDirectory temp = new())
        {
            foreach (string file in filesToUpload)
            {
                string zipName = Path.GetFileName(file) + ".zip";
                string zipPath = Path.Combine(temp.Path, zipName);
                Log.Info($"Compress {file} -> {zipPath}");
                using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
                }

                long originalSize = new FileInfo(file).Length;
                long zipSize = new FileInfo(zipPath).Length;
                Log.Info($"Compressed {originalSize} to {zipSize} bytes");
                totalBytesUploaded += zipSize;
                upload(file, zipName, zipPath);
            }
        }

        Log.Info($"Uploaded {totalBytesUploaded} bytes");
    }

    /// <summary>Uploads the MCH files (and their MCT files), zipped, to the Azure Storage collections for the JIT-EE version, target OS and MCH architecture.</summary>
    public static void UploadMch(SuperPmiSettings s)
    {
        List<string> filesToUpload = GetFilesToUpload(s);
        string blobFolderName = $"{SpmiStorage.CollectionsRootFolder}/{s.JitEeVersion}/{s.TargetOs}/{s.MchArch}";
        ZipAndUpload(filesToUpload, (file, zipName, zipPath) =>
        {
            string blobUri = SpmiStorage.SuperPmiContainerUri + "/" + $"{blobFolderName}/{zipName}";
            Log.Info($"Uploading: {file} ({zipPath}) -> {blobUri}");
            Download.UploadBlob(blobUri, zipPath);
        });
    }

    /// <summary>Copies the MCH files (and their MCT files), zipped, into the private store directory for the JIT-EE version, target OS and MCH architecture.</summary>
    public static void UploadPrivateMch(SuperPmiSettings s)
    {
        List<string> filesToUpload = GetFilesToUpload(s);
        string fileFolderName = Path.Combine(s.PrivateStoreDirectory, s.JitEeVersion, s.TargetOs, s.MchArch);
        Directory.CreateDirectory(fileFolderName);
        ZipAndUpload(filesToUpload, (file, zipName, zipPath) =>
        {
            string targetPath = Path.Combine(fileFolderName, zipName);
            Log.Info($"Uploading: {file} ({zipPath}) -> {targetPath}");
            if (File.Exists(targetPath))
            {
                Log.Warning($"Warning: replacing existing file '{targetPath}'!");
                File.Delete(targetPath);
            }

            File.Copy(zipPath, targetPath);
        });
    }

    /// <summary>Lists the MCH collections in Azure Storage: for the JIT-EE version, target OS and MCH architecture, or all with --all.</summary>
    public static void ListCollections(SuperPmiSettings s)
    {
        string blobFilterString = $"{s.JitEeVersion}/{s.TargetOs}/{s.MchArch}/".ToLowerInvariant();
        List<string>? paths = ListSuperPmiCollectionsContainer(path =>
        {
            path = path.ToLowerInvariant();
            return (path.EndsWith(".mch", StringComparison.Ordinal) || path.EndsWith(".mch.zip", StringComparison.Ordinal))
                && (s.All || path.StartsWith(blobFilterString, StringComparison.Ordinal));
        });
        if (paths is null)
        {
            return;
        }

        Log.Info("SuperPMI list-collections");
        Log.Info("");
        Log.Info(s.All ? $"{paths.Count} collections" : $"{paths.Count} collections for {blobFilterString}");
        Log.Info("");
        foreach (string path in paths)
        {
            Log.Info(CollectionsUriPrefix + path);
        }
    }

    /// <summary>Lists the MCH files in the local download cache: for the JIT-EE version, target OS and MCH architecture, or all with --all.</summary>
    public static void ListCollectionsLocal(SuperPmiSettings s)
    {
        string blobFilterString = $"{s.JitEeVersion}/{s.TargetOs}/{s.MchArch}/";
        string defaultMchRootDir = Path.Combine(s.SpmiLocation, "mch");
        string defaultMchDir = Path.Combine(defaultMchRootDir, $"{s.JitEeVersion}.{s.TargetOs}.{s.MchArch}");
        string directory = s.All ? defaultMchRootDir : defaultMchDir;
        if (!Directory.Exists(directory))
        {
            Log.Error($"Local dir \"{directory}\" not found");
            return;
        }

        List<string> items = [.. FileUtil.GetFilesFromPath(directory).Where(item => item.EndsWith(".mch", StringComparison.OrdinalIgnoreCase))];

        Log.Info("SuperPMI list-collections --local");
        Log.Info("");
        Log.Info(s.All ? $"{items.Count} collections" : $"{items.Count} collections for {blobFilterString}");
        Log.Info("");
        foreach (string item in items)
        {
            Log.Info(item);
        }
    }

    /// <summary>
    /// "mcs -merge &lt;output&gt; &lt;pattern&gt; -recursive -dedup -thin" then "mcs -toc &lt;output&gt;". With --ci, first deletes
    /// the ZEROLENGTH sentinel files that collections leave in place of empty MCH files.
    /// </summary>
    public static bool MergeMch(SuperPmiSettings s)
    {
        if (s.Ci)
        {
            try
            {
                string root = Path.GetDirectoryName(s.Pattern) ?? "";
                if (root.Length != 0 && Directory.Exists(root))
                {
                    foreach (string filePath in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    {
                        if (new FileInfo(filePath).Length < 15 && File.ReadAllText(filePath).Contains("ZEROLENGTH", StringComparison.Ordinal))
                        {
                            Log.Info($"Removing zero-length MCH sentinel file {filePath}");
                            File.Delete(filePath);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        Log.Info($"Merging {s.Pattern} -> {s.OutputMchPath}");
        string mcsPath = SuperPmiTools.DetermineMcsToolPath(s);
        int exitCode = ProcessRunner.RunAndLog([mcsPath, "-merge", s.OutputMchPath!, s.Pattern, "-recursive", "-dedup", "-thin"]);
        if (exitCode != 0)
        {
            Log.Error($"mcs -merge Failed with code {exitCode}");
            return false;
        }

        Log.Info($"Creating MCT file for {s.OutputMchPath}");
        exitCode = ProcessRunner.RunAndLog([mcsPath, "-toc", s.OutputMchPath!]);
        if (exitCode != 0)
        {
            Log.Error($"mcs -toc Failed with code {exitCode}");
            return false;
        }

        return true;
    }

    /// <summary>The MCH/MC files under the given files and directories that match a filter (if any), or null (with an error logged) if there are none.</summary>
    public static List<string>? GetMchFilesForReplay(List<string>? localMchPaths, List<string>? filters)
    {
        if (localMchPaths is null)
        {
            Log.Error("No MCH files specified");
            return null;
        }

        List<string> mchFiles = [.. localMchPaths.SelectMany(item => FileUtil.GetFilesFromPath(item, path =>
            SuperPmiTools.HasExtension(path, ".mch", ".mc")
            && (filters is null || filters.Any(filter => path.Contains(filter.ToLowerInvariant(), StringComparison.Ordinal)))))];

        if (mchFiles.Count == 0)
        {
            Log.Error("No MCH files found to replay");
            return null;
        }

        return mchFiles;
    }
}
