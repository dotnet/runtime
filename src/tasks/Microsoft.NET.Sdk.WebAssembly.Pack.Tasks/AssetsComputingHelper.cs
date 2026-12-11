// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Sdk.WebAssembly;

public class AssetsComputingHelper
{
    private static readonly string[] monoPackageIds = new[]
    {
        "Microsoft.NETCore.App.Runtime.Mono.browser-wasm",
        "Microsoft.NETCore.App.Runtime.Mono.multithread.browser-wasm",
    };

    private static readonly string[] coreclrPackageIds = new[]
    {
        "Microsoft.NETCore.App.Runtime.browser-wasm",
        "Microsoft.NETCore.App.Runtime.multithread.browser-wasm",
    };

    private static readonly string[] dotnetJsSingleThreadNames = new[]
    {
        "dotnet",
        "dotnet.native",
        "dotnet.runtime"
    };

    private static readonly string[] dotnetJsDiagNames = new[]
    {
        "dotnet.diagnostics",
    };

    private static readonly string[] icuShardsFromRuntimePack = new[]
    {
        "icudt_EFIGS",
        "icudt_CJK",
        "icudt_no_CJK"
    };

    public static bool ShouldFilterCandidate(
        ITaskItem candidate,
        bool timezoneSupport,
        bool invariantGlobalization,
        bool loadFullICUData,
        bool copySymbols,
        string customIcuCandidateFilename,
        bool enableThreads,
        bool enableDiagnostics,
        bool emitSourceMap,
        bool emitSymbolMap,
        out string reason)
    {
        var extension = candidate.GetMetadata("Extension");
        var fileName = candidate.GetMetadata("FileName");
        var assetType = candidate.GetMetadata("AssetType");
        bool fromRuntimePack = IsFromRuntimePack(candidate);

        // A similar logic is in ReadWasmNativeAssetsFromFileSystem target for RuntimeTests
        reason = extension switch
        {
            ".a" when fromRuntimePack => "extension is .a is not supported.",
            ".c" when fromRuntimePack => "extension is .c is not supported.",
            ".h" when fromRuntimePack => "extension is .h is not supported.",
            ".hpp" when fromRuntimePack => "extension is .hpp is not supported.",
            ".s" when fromRuntimePack => "it is a native assembly source file",
            // It is safe to filter out all XML files since we are not interested in any XML file from the list
            // of ResolvedFilesToPublish to become a static web asset. Things like this include XML doc files and
            // so on.
            ".xml" => "it is a documentation file",
            ".rsp" when fromRuntimePack => "extension is .rsp is not supported.",
            ".props" when fromRuntimePack => "extension is .props is not supported.",
            ".blat" when !timezoneSupport => "timezone support is not enabled.",
            ".dat" when invariantGlobalization && fileName.StartsWith("icudt") => "invariant globalization is enabled",
            ".dat" when loadFullICUData && fileName != "icudt" => "full ICU data is enabled",
            ".dat" when !string.IsNullOrEmpty(customIcuCandidateFilename) && fileName != customIcuCandidateFilename => "custom icu file either from absolute path or from runtime pack path will be used",
            ".dat" when IsDefaultIcuMode() && !(icuShardsFromRuntimePack.Any(f => f == fileName)) => "automatic icu shard selection, based on application culture, is enabled",
            ".json" when fromRuntimePack && (fileName == "wasm-props" || fileName == "package") => $"{fileName}{extension} is not used by Blazor",
            ".ts" when fromRuntimePack && fileName == "dotnet.d" => "dotnet type definition is not used by Blazor",
            ".map" when emitSourceMap && fromRuntimePack && (fileName == "dotnet.js" || fileName == "dotnet.runtime.js") => null,
            ".map" when emitSourceMap && fromRuntimePack && enableDiagnostics && fileName == "dotnet.diagnostics.js" => null,
            ".map" when emitSourceMap && fromRuntimePack && !enableDiagnostics && fileName == "dotnet.diagnostics.js" => "perf tracing is not enabled",
            ".map" when !emitSourceMap && fromRuntimePack => "source map file is not published",
            ".ts" when fromRuntimePack && fileName == "dotnet-legacy.d" => "dotnet type definition is not used by Blazor",
            ".js" when assetType == "native" && dotnetJsSingleThreadNames.Contains(fileName) => null,
            ".js" when assetType == "native" && enableDiagnostics && dotnetJsDiagNames.Contains(fileName) => null,
            ".js" when assetType == "native" && !enableDiagnostics && dotnetJsDiagNames.Contains(fileName) => "perf tracing is not enabled",
            ".js" when assetType == "native" => $"{fileName}{extension} is not used by Blazor",
            ".mjs" when assetType == "native" && !(enableThreads && fileName == "dotnet.native.worker") => $"{fileName}{extension} is not used by Blazor",
            ".pdb" when !copySymbols => "copying symbols is disabled",
            ".symbols" when !emitSymbolMap => "emitting wasm symbol map is not enabled",
            _ => null
        };

        return reason != null;

        bool IsDefaultIcuMode() =>
            !invariantGlobalization &&
            !loadFullICUData &&
            string.IsNullOrEmpty(customIcuCandidateFilename);
    }

    private static bool IsFromRuntimePack(ITaskItem candidate)
    {
        string packageId = candidate.GetMetadata("NuGetPackageId");
        return monoPackageIds.Contains(packageId, StringComparer.Ordinal) || coreclrPackageIds.Contains(packageId, StringComparer.Ordinal);
    }

    public static string GetCandidateRelativePath(ITaskItem candidate, bool fingerprintAssets, bool fingerprintDotNetJs)
    {
        const string optionalFingerprint = "#[.{fingerprint}]?";
        const string requiredFingerprint = "#[.{fingerprint}]!";

        string fileName = candidate.GetMetadata("FileName");
        string extension = candidate.GetMetadata("Extension");
        string subPath = string.Empty;

        var destinationSubPath = candidate.GetMetadata("DestinationSubPath");
        if (!string.IsNullOrEmpty(destinationSubPath))
        {
            fileName = Path.GetFileNameWithoutExtension(destinationSubPath);
            extension = Path.GetExtension(destinationSubPath);
            subPath = Path.GetDirectoryName(destinationSubPath);
            if (!string.IsNullOrEmpty(subPath))
                subPath += "/";
        }

        string relativePath;
        if (fingerprintAssets)
        {
            relativePath = (fileName, extension) switch
            {
                ("dotnet", ".js") => string.Concat(fileName, fingerprintDotNetJs ? requiredFingerprint : optionalFingerprint, extension),
                ("dotnet.runtime", ".js") => string.Concat(fileName, requiredFingerprint, extension),
                ("dotnet.diagnostics", ".js") => string.Concat(fileName, requiredFingerprint, extension),
                ("dotnet.native", ".js") => string.Concat(fileName, requiredFingerprint, extension),
                ("dotnet.native.worker", ".mjs") => string.Concat(fileName, requiredFingerprint, extension),
                _ => string.Concat(fileName, extension)
            };
        }
        else
        {
            relativePath = string.Concat(fileName, extension);
        }

        return $"_framework/{subPath}{relativePath}";
    }

    public static ITaskItem GetCustomIcuAsset(ITaskItem candidate, bool fingerprintAssets)
    {
        var customIcuCandidate = new TaskItem(candidate);
        var relativePath = GetCandidateRelativePath(customIcuCandidate, fingerprintAssets, false);
        customIcuCandidate.SetMetadata("RelativePath", relativePath);
        customIcuCandidate.SetMetadata("AssetTraitName", "BlazorWebAssemblyResource");
        customIcuCandidate.SetMetadata("AssetTraitValue", "native");
        customIcuCandidate.SetMetadata("AssetType", "native");
        return customIcuCandidate;
    }

    public static bool TryGetAssetFilename(ITaskItem candidate, out string filename)
    {
        bool candidateIsValid = candidate != null && !string.IsNullOrEmpty(candidate.ItemSpec);
        filename = candidateIsValid ?
            $"{candidate.GetMetadata("FileName")}" :
            "";
        return candidateIsValid;
    }

    internal static ITaskItem[] GetPrelinkedNativeAssets(
        IEnumerable<ITaskItem> candidates, string runtimePackDirectory, string nativeFlavor, bool emitSymbolMap)
    {
        string nativeDirectory = Path.Combine(runtimePackDirectory, "runtimes", "browser-wasm", "native");
        string diagnosticsDirectory = Path.Combine(runtimePackDirectory, "data", "native-flavors", "diagnostics");
        string[] names = emitSymbolMap
            ? ["dotnet.native.wasm", "dotnet.native.js", "dotnet.native.js.symbols"]
            : ["dotnet.native.wasm", "dotnet.native.js"];

        return names.Select(name =>
        {
            // Production Wasm and JS may already have been materialized from gzip-only pack entries.
            ITaskItem original = candidates.FirstOrDefault(c => Path.GetFileName(c.ItemSpec) == name);
            string path = nativeFlavor == "diagnostics" ? Path.Combine(diagnosticsDirectory, name)
                : original?.ItemSpec ?? Path.Combine(nativeDirectory, name);
            if (!File.Exists(path))
                throw new FileNotFoundException($"The CoreCLR browser native flavor is missing '{path}'. Install wasm-tools and set WasmBuildNative=true, or use a runtime pack that contains this flavor.", path);

            var asset = nativeFlavor == "diagnostics" || original is null ? new TaskItem(path) : new TaskItem(original);
            asset.SetMetadata("AssetType", "native");
            asset.SetMetadata("OriginalItemSpec", path);
            return (ITaskItem)asset;
        }).ToArray();
    }
}
