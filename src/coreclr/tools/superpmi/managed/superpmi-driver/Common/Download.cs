// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;

namespace SuperPmi.Driver;

/// <summary>Downloads and Azure Storage access with the Azure CLI's credentials.</summary>
internal static class Download
{
    private static readonly HttpClient s_httpClient = new() { Timeout = TimeSpan.FromMinutes(60) };
    private static string? s_storageToken;

    /// <summary>When set, Azure Storage downloads authenticate with the Azure CLI's credentials.</summary>
    public static bool AuthenticateUsingAzure { get; set; }

    public static bool IsUrl(string path) =>
        path.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Downloads (or copies) each URL or path into <paramref name="targetDirectory"/>, extracting .zip and .tar.gz files there.
    /// Returns the local paths of the resulting files, or null if there was nothing to download.
    /// </summary>
    public static List<string>? DownloadFiles(IReadOnlyList<string> paths, string targetDirectory, bool verbose = true, bool failIfNotFound = true, bool isAzureStorage = false, bool displayProgress = true)
    {
        if (paths.Count == 0)
        {
            Log.Warning("No files specified to download");
            return null;
        }

        if (verbose)
        {
            Log.Info("Downloading:");
            foreach (string path in paths)
            {
                Log.Info($"  {path}");
            }
        }

        targetDirectory = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(targetDirectory);
        List<string> localPaths = [];
        using TempDir temp = new(changeDirectory: false);
        foreach (string itemPath in paths)
        {
            bool isItemUrl = IsUrl(itemPath);
            string itemName = isItemUrl ? itemPath.Split('/')[^1] : Path.GetFileName(itemPath);
            bool isZip = itemPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            bool isArchive = isZip || itemPath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);
            string downloadPath = isArchive ? Path.Combine(temp.Path, itemName) : Path.Combine(targetDirectory, itemName);
            if (isArchive)
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(temp.Path))
                {
                    if (Directory.Exists(entry))
                    {
                        Directory.Delete(entry, recursive: true);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }
            }

            if (isItemUrl)
            {
                if (!DownloadOneUrl(itemPath, downloadPath, failIfNotFound, isAzureStorage, displayProgress))
                {
                    continue;
                }
            }
            else if (failIfNotFound || File.Exists(itemPath))
            {
                if (verbose)
                {
                    Log.Info($"Download: {itemPath} -> {downloadPath}");
                }

                File.Copy(itemPath, downloadPath, overwrite: true);
            }

            if (!isArchive)
            {
                localPaths.Add(downloadPath);
                continue;
            }

            if (verbose)
            {
                Log.Info($"Uncompress {downloadPath} => {targetDirectory}");
            }

            localPaths.AddRange(isZip ? ExtractZip(downloadPath, targetDirectory) : ExtractTarGz(downloadPath, targetDirectory));
        }

        return localPaths;
    }

    /// <summary>Downloads one URL, retrying up to 5 times except on 404. Returns false on failure when not <paramref name="failIfNotFound"/>.</summary>
    public static bool DownloadOneUrl(string uri, string targetPath, bool failIfNotFound = true, bool isAzureStorage = false, bool displayProgress = true)
    {
        if (isAzureStorage && AuthenticateUsingAzure)
        {
            return DownloadWithAzure(uri, targetPath, failIfNotFound);
        }

        Log.Info($"Download: {uri} -> {targetPath}");
        const int NumTries = 5;
        for (int tryNumber = 1; ; tryNumber++)
        {
            try
            {
                using HttpResponseMessage response = s_httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    if (failIfNotFound)
                    {
                        Log.Error("HTTP 404 error");
                        throw new SpmiException($"HTTP 404 error downloading {uri}");
                    }

                    return false;
                }

                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;
                using Stream source = response.Content.ReadAsStream();
                using FileStream target = File.Create(targetPath);
                CopyWithProgress(source, target, total, displayProgress);
                return true;
            }
            catch (HttpRequestException e) when (tryNumber < NumTries)
            {
                if (displayProgress)
                {
                    Console.WriteLine();
                }

                Log.Error($"Try {tryNumber}/{NumTries} got error: {e.Message}");
                double sleepSeconds = tryNumber * 2.0;
                Log.Info($"Sleeping for {sleepSeconds} seconds before next try");
                Thread.Sleep(TimeSpan.FromSeconds(sleepSeconds));
            }
        }
    }

    /// <summary>Downloads an Azure Storage blob with the Azure CLI's credentials.</summary>
    public static bool DownloadWithAzure(string uri, string targetPath, bool failIfNotFound = true)
    {
        Log.Info($"Download: {uri} -> {targetPath}");
        try
        {
            using HttpRequestMessage request = CreateStorageRequest(HttpMethod.Get, uri);
            using HttpResponseMessage response = s_httpClient.Send(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            using Stream source = response.Content.ReadAsStream();
            using FileStream target = File.Create(targetPath);
            source.CopyTo(target);
            return true;
        }
        catch (HttpRequestException e)
        {
            Log.Error($"Azure error downloading {uri}: {e.Message}");
            if (failIfNotFound)
            {
                throw new SpmiException("Azure failed to download");
            }

            return false;
        }
    }

    /// <summary>Uploads a file to the blob URI with the Azure CLI's credentials, replacing an existing blob.</summary>
    public static void UploadBlob(string blobUri, string file)
    {
        using (HttpRequestMessage head = CreateStorageRequest(HttpMethod.Head, blobUri))
        using (HttpResponseMessage response = s_httpClient.Send(head))
        {
            if (response.IsSuccessStatusCode)
            {
                Log.Warning("Warning: replacing existing blob!");
                using HttpRequestMessage delete = CreateStorageRequest(HttpMethod.Delete, blobUri);
                using HttpResponseMessage deleteResponse = s_httpClient.Send(delete);
                deleteResponse.EnsureSuccessStatusCode();
            }
        }

        using FileStream stream = File.OpenRead(file);
        using HttpRequestMessage put = CreateStorageRequest(HttpMethod.Put, blobUri);
        put.Headers.Add("x-ms-blob-type", "BlockBlob");
        put.Content = new StreamContent(stream);
        put.Content.Headers.ContentLength = stream.Length;
        using HttpResponseMessage putResponse = s_httpClient.Send(put);
        if (!putResponse.IsSuccessStatusCode)
        {
            throw new SpmiException($"Upload of {blobUri} failed: {(int)putResponse.StatusCode} {putResponse.ReasonPhrase}");
        }
    }

    /// <summary>GETs a URL as a string (e.g. an Azure Storage container listing), with the Azure CLI's credentials if requested.</summary>
    public static string GetString(string uri, bool authenticate = false)
    {
        using HttpRequestMessage request = authenticate ? CreateStorageRequest(HttpMethod.Get, uri) : new HttpRequestMessage(HttpMethod.Get, uri);
        using HttpResponseMessage response = s_httpClient.Send(request);
        response.EnsureSuccessStatusCode();
        using StreamReader reader = new(response.Content.ReadAsStream());
        return reader.ReadToEnd();
    }

    private static HttpRequestMessage CreateStorageRequest(HttpMethod method, string uri)
    {
        HttpRequestMessage request = new(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s_storageToken ??= GetStorageAccessToken());
        request.Headers.Add("x-ms-version", "2021-08-06");
        return request;
    }

    private static string GetStorageAccessToken()
    {
        string[] command = ["az", "account", "get-access-token", "--resource", "https://storage.azure.com/", "--query", "accessToken", "--output", "tsv"];
        ProcessStartInfo startInfo = OperatingSystem.IsWindows() ? new("cmd.exe", ["/c", .. command]) : new(command[0], command[1..]);
        startInfo.RedirectStandardOutput = true;
        using Process process = Process.Start(startInfo)!;
        string token = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0 || token.Length == 0)
        {
            throw new SpmiException("Couldn't get an Azure Storage access token with the Azure CLI ('az login' first).");
        }

        return token;
    }

    private static void CopyWithProgress(Stream source, Stream target, long? totalBytes, bool displayProgress)
    {
        byte[] buffer = new byte[1 << 20];
        long copied = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            target.Write(buffer, 0, read);
            copied += read;
            if (displayProgress && totalBytes is long total)
            {
                Console.Write($"\rDownloading {Math.Min(copied, total) / 1024.0 / 1024.0:F1}/{total / 1024.0 / 1024.0:F1} MB...");
            }
        }

        if (displayProgress)
        {
            Console.WriteLine();
        }
    }

    /// <summary>Extracts the files of a .zip into the directory, returning their paths.</summary>
    public static List<string> ExtractZip(string archive, string targetDirectory)
    {
        List<string> paths = [];
        using ZipArchive zip = ZipFile.OpenRead(archive);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/'))
            {
                continue;
            }

            string targetPath = Path.Combine(targetDirectory, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            entry.ExtractToFile(targetPath, overwrite: true);
            paths.Add(targetPath);
        }

        return paths;
    }

    /// <summary>Extracts the files of a .tar.gz into the directory, returning their paths.</summary>
    public static List<string> ExtractTarGz(string archive, string targetDirectory)
    {
        List<string> paths = [];
        using FileStream file = File.OpenRead(archive);
        using GZipStream gzip = new(file, CompressionMode.Decompress);
        using TarReader reader = new(gzip);
        while (reader.GetNextEntry() is TarEntry entry)
        {
            if (entry.EntryType is TarEntryType.Directory)
            {
                continue;
            }

            string targetPath = Path.Combine(targetDirectory, entry.Name.TrimStart('.', '/').Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            entry.ExtractToFile(targetPath, overwrite: true);
            paths.Add(targetPath);
        }

        return paths;
    }
}
