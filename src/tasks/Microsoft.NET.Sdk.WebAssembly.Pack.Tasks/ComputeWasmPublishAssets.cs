// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Sdk.WebAssembly;

// This target computes the list of publish static web assets based on the changes that happen during publish and the list of build static
// web assets.
// In this target we need to do 2 things:
// * Harmonize the list of dlls produced at build time with the list of resolved files to publish.
//   * We iterate over the list of existing static web assets and do as follows:
//     * If we find the assembly in the resolved files to publish and points to the original assembly (linker disabled or assembly not linked)
//       we create a new "Publish" static web asset for the assembly.
//     * If we find the assembly in the resolved files to publish and points to a new location, we assume this assembly has been updated (as part of linking)
//       and we create a new "Publish" static web asset for the asembly pointing to the new location.
//     * If a resolved assembly has no build static web asset, it was not present in the previous trimmed closure, so we create a publish asset for it.
//     * If we don't find the assembly on the resolved files to publish it has been linked out from the app, so we don't add any new static web asset and we
//       also avoid adding any existing related static web asset (satellite assemblies and compressed versions).
//   * We update static web assets for satellite assemblies and compressed assets accordingly.
// * Look at the list of "native" assets and determine whether we need to create new publish assets for the current build assets or if we need to
//   update the native assets because the app was ahead of time compiled.
public class ComputeWasmPublishAssets : Task
{
    private static readonly string[] s_optionalNativeAssets =
        ["dotnet.diagnostics.js", "dotnet.native.js.symbols"];

    [Required]
    public ITaskItem[] ResolvedFilesToPublish { get; set; }

    public ITaskItem CustomIcuCandidate { get; set; }

    [Required]
    public ITaskItem[] WasmAotAssets { get; set; }

    [Required]
    public ITaskItem[] ExistingAssets { get; set; }

    [Required]
    public bool TimeZoneSupport { get; set; }

    [Required]
    public bool InvariantGlobalization { get; set; }

    [Required]
    public bool LoadFullICUData { get; set; }

    [Required]
    public bool CopySymbols { get; set; }

    [Required]
    public string PublishPath { get; set; }

    [Required]
    public string SourceId { get; set; }

    [Required]
    public string BasePath { get; set; }

    public bool EnableThreads { get; set; }

    public bool EnableDiagnostics { get; set; }

    public bool EmitSourceMap { get; set; }

    public bool EmitSymbolMap { get; set; }

    public bool IsWebcilEnabled { get; set; }

    public bool FingerprintAssets { get; set; }

    // Only assemblies produced by the linker can be missing from build assets that reflect an earlier
    // trimmed closure; other resolved .dll and .wasm files are ordinary publish content.
    public string LinkedAssembliesDirectory { get; set; }

    [Output]
    public ITaskItem[] NewCandidates { get; set; }

    [Output]
    public ITaskItem[] PromotedAssets { get; set; }

    [Output]
    public ITaskItem[] PublishOnlyNativeAssets { get; set; }

    [Output]
    public ITaskItem[] FilesToRemove { get; set; }

    public override bool Execute()
    {
        var filesToRemove = new List<ITaskItem>();
        var newAssets = new List<ITaskItem>();
        var promotedAssets = new List<ITaskItem>();
        var publishOnlyNativeAssets = new List<ITaskItem>();

        try
        {
            // We'll do a first pass over the resolved files to publish to figure out what files need to be removed
            // as well as categorize resolved files into different groups.
            var resolvedFilesToPublishToRemove = new Dictionary<string, ITaskItem>(StringComparer.Ordinal);

            // These assemblies are keyed of the assembly name "computed" based on the relative path, which must be
            // unique.
            var resolvedAssembliesToPublish = new Dictionary<string, ITaskItem>(StringComparer.Ordinal);
            var resolvedSymbolsToPublish = new Dictionary<string, ITaskItem>(StringComparer.Ordinal);
            var satelliteAssemblyToPublish = new Dictionary<(string, string), ITaskItem>(EqualityComparer<(string, string)>.Default);
            var resolvedNativeAssetToPublish = new Dictionary<string, ITaskItem>(StringComparer.Ordinal);
            GroupResolvedFilesToPublish(
                resolvedFilesToPublishToRemove,
                resolvedAssembliesToPublish,
                satelliteAssemblyToPublish,
                resolvedSymbolsToPublish,
                resolvedNativeAssetToPublish);

            // Group candidate static web assets
            var assemblyAssets = new Dictionary<string, ITaskItem>();
            var symbolAssets = new Dictionary<string, ITaskItem>();
            var nativeAssets = new Dictionary<string, ITaskItem>();
            var satelliteAssemblyAssets = new Dictionary<string, ITaskItem>();
            var compressedRepresentations = new Dictionary<string, ITaskItem>();
            GroupExistingStaticWebAssets(
                assemblyAssets,
                nativeAssets,
                satelliteAssemblyAssets,
                symbolAssets,
                compressedRepresentations);

            var assemblyAssetNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var asset in assemblyAssets.Values)
            {
                string fileName = Path.GetFileName(GetItemSpecWithoutFingerprint(asset));
                if (IsWebcilEnabled)
                    fileName = Path.ChangeExtension(fileName, ".dll");
                assemblyAssetNames.Add(fileName);
            }

            ComputeUpdatedAssemblies(
                satelliteAssemblyToPublish,
                filesToRemove,
                resolvedAssembliesToPublish,
                assemblyAssets,
                satelliteAssemblyAssets,
                compressedRepresentations,
                newAssets,
                promotedAssets);

            string linkedAssembliesDirectory = string.IsNullOrEmpty(LinkedAssembliesDirectory)
                ? null
                : Path.GetFullPath(LinkedAssembliesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var assembly in resolvedAssembliesToPublish)
            {
                if (assemblyAssetNames.Contains(assembly.Key) ||
                    linkedAssembliesDirectory is null ||
                    !assembly.Value.GetMetadata("FullPath").StartsWith(linkedAssembliesDirectory, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(assembly.Value.GetMetadata("CopyToPublishDirectory"), "Never", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ITaskItem newAssemblyAsset = CreateNewPublishAsset(assembly.Value, "WasmResource", "runtime");
                newAssets.Add(newAssemblyAsset);
                filesToRemove.Add(assembly.Value);
                Log.LogMessage(MessageImportance.Low, "Creating publish asset '{0}' because it was not present in the build assets.", assembly.Value.ItemSpec);

                string assemblyName = Path.GetFileNameWithoutExtension(assembly.Key);
                string symbolName = $"{assemblyName}.pdb";
                if (resolvedSymbolsToPublish.TryGetValue(symbolName, out var symbol))
                {
                    newAssets.Add(CreateNewPublishAsset(symbol, "WasmResource", "symbol"));
                    filesToRemove.Add(symbol);
                }

                foreach (var satellite in satelliteAssemblyToPublish)
                {
                    string satelliteName = Path.GetFileNameWithoutExtension(satellite.Key.Item2);
                    const string ResourcesSuffix = ".resources";
                    if (!satelliteName.EndsWith(ResourcesSuffix, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals($"{satelliteName.Substring(0, satelliteName.Length - ResourcesSuffix.Length)}.dll", assembly.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    newAssets.Add(CreateNewPublishAsset(satellite.Value, "Culture", satellite.Key.Item1));
                    filesToRemove.Add(satellite.Value);
                }
            }

            ProcessNativeAssets(
                nativeAssets,
                resolvedFilesToPublishToRemove,
                resolvedNativeAssetToPublish,
                compressedRepresentations,
                filesToRemove,
                newAssets,
                promotedAssets,
                publishOnlyNativeAssets);

            ProcessSymbolAssets(
                symbolAssets,
                compressedRepresentations,
                resolvedFilesToPublishToRemove,
                resolvedSymbolsToPublish,
                filesToRemove,
                promotedAssets);

            foreach (var kvp in resolvedFilesToPublishToRemove)
            {
                var resolvedPublishFileToRemove = kvp.Value;
                filesToRemove.Add(resolvedPublishFileToRemove);
            }
        }
        catch (Exception ex)
        {
            Log.LogError(ex.ToString());
            return false;
        }

        FilesToRemove = filesToRemove.ToArray();
        NewCandidates = newAssets.ToArray();
        PromotedAssets = promotedAssets.ToArray();
        PublishOnlyNativeAssets = publishOnlyNativeAssets.ToArray();

        return !Log.HasLoggedErrors;
    }

    private ITaskItem CreateNewPublishAsset(ITaskItem file, string assetTraitName, string assetTraitValue)
    {
        string fullPath = file.GetMetadata("FullPath");
        var newAsset = new TaskItem(fullPath, file.CloneCustomMetadata());
        newAsset.SetMetadata("SourceId", SourceId);
        newAsset.SetMetadata("SourceType", "Computed");
        newAsset.SetMetadata("BasePath", BasePath);
        newAsset.SetMetadata("AssetKind", "Publish");
        newAsset.SetMetadata("AssetMode", "All");
        newAsset.SetMetadata("AssetRole", "Primary");
        newAsset.SetMetadata("AssetTraitName", assetTraitName);
        newAsset.SetMetadata("AssetTraitValue", assetTraitValue);
        newAsset.SetMetadata("ContentRoot", Path.GetDirectoryName(fullPath));
        string relativePath = AssetsComputingHelper.GetCandidateRelativePath(file, FingerprintAssets, fingerprintDotNetJs: false);
        newAsset.SetMetadata("RelativePath", relativePath);
        newAsset.SetMetadata("RelatedAsset", "");
        newAsset.SetMetadata("OriginalItemSpec", file.ItemSpec);
        newAsset.SetMetadata("WasmRecoveredPublishAsset", "true");
        ApplyPublishProperties(newAsset);
        return newAsset;
    }

    private void ProcessNativeAssets(
        Dictionary<string, ITaskItem> nativeAssets,
        IDictionary<string, ITaskItem> resolvedPublishFilesToRemove,
        Dictionary<string, ITaskItem> resolvedNativeAssetToPublish,
        Dictionary<string, ITaskItem> compressedRepresentations,
        List<ITaskItem> filesToRemove,
        List<ITaskItem> newAssets,
        List<ITaskItem> promotedAssets,
        List<ITaskItem> publishOnlyNativeAssets)
    {
        // Keep track of the updated assets to determine what compressed assets we can reuse
        var updateMap = new Dictionary<string, ITaskItem>();
        var excludedAssets = new Dictionary<string, ITaskItem>();
        var missingOptionalAssets = new HashSet<string>(s_optionalNativeAssets);

        // Keep track of not-fingerprinted asset mapped to fingerprinted.
        var mappedFingerprintedAssets = new Dictionary<string, string>();

        foreach (var kvp in nativeAssets)
        {
            var key = kvp.Key;
            var asset = kvp.Value;
            var isDotNetJs = IsAnyDotNetJs(key);
            var isDotNetWasm = IsDotNetWasm(key);
            var fileName = Path.GetFileName(asset.GetMetadata("OriginalItemSpec"));

            if (s_optionalNativeAssets.Contains(fileName))
            {
                missingOptionalAssets.Remove(fileName);
                if (ShouldPublishOptionalNativeAsset(fileName))
                {
                    PublishNativeAsset(asset, FindNativeReplacement(fileName), mayReuseCompressedOnPromotion: true);
                    if (resolvedNativeAssetToPublish.TryGetValue(fileName, out var resolved))
                        filesToRemove.Add(resolved);
                }
                else
                {
                    excludedAssets.Add(asset.ItemSpec, asset);
                }
                continue;
            }

            if (!isDotNetJs && !isDotNetWasm)
            {
                if (resolvedNativeAssetToPublish.TryGetValue(fileName, out var existing))
                {
                    if (!resolvedPublishFilesToRemove.TryGetValue(existing.ItemSpec, out var removed))
                    {
                        PublishNativeAsset(asset, null);
                        filesToRemove.Add(existing);
                    }
                    else
                    {
                        Log.LogMessage(MessageImportance.Low, "Removing asset '{0}'.", existing.ItemSpec);
                        // This was a file that was filtered, so just remove it, we don't need to add any publish static web asset
                        filesToRemove.Add(removed);

                        // Remove the file from the list to avoid double processing later when we process other files we filtered.
                        resolvedPublishFilesToRemove.Remove(existing.ItemSpec);
                    }
                }

                continue;
            }

            if (isDotNetJs)
            {
                var extension = ".js";
                var baseName = Path.GetFileNameWithoutExtension(key);
                if (baseName.StartsWith("dotnet.native.worker")) {
                    baseName = "dotnet.native.worker";
                    extension = ".mjs";
                } else if (baseName.StartsWith("dotnet.native"))
                    baseName = "dotnet.native";
                else if (baseName.StartsWith("dotnet.runtime"))
                    baseName = "dotnet.runtime";
                else if (baseName.StartsWith("dotnet"))
                    baseName = "dotnet";

                var publishName = baseName + extension;
                PublishNativeAsset(asset, FindNativeReplacement(publishName), mayReuseCompressedOnPromotion: true);
                if (resolvedNativeAssetToPublish.TryGetValue(publishName, out var resolved))
                {
                    filesToRemove.Add(resolved);
                }
                continue;
            }

            if (isDotNetWasm)
            {
                PublishNativeAsset(asset, FindNativeReplacement("dotnet.native.wasm", "dotnet.wasm"), mayReuseCompressedOnPromotion: true);

                if (resolvedNativeAssetToPublish.TryGetValue("dotnet.native.wasm", out var resolved))
                {
                    filesToRemove.Add(resolved);
                }
                else if (resolvedNativeAssetToPublish.TryGetValue("dotnet.wasm", out var resolved2))
                {
                    filesToRemove.Add(resolved2);
                }
                continue;
            }
        }

        // Publish can opt in to assets that are absent from the build manifest.
        foreach (string name in missingOptionalAssets)
        {
            if (!ShouldPublishOptionalNativeAsset(name))
                continue;

            resolvedNativeAssetToPublish.TryGetValue(name, out var resolved);
            var source = FindNativeReplacement(name) ?? resolved;
            if (source is null)
                continue;

            var candidate = new TaskItem(source.ItemSpec);
            if (source.GetMetadata("WasmProjectLocal").Equals("true", StringComparison.OrdinalIgnoreCase))
                candidate.SetMetadata("WasmProjectLocal", "true");
            candidate.SetMetadata("OriginalItemSpec", source.ItemSpec);
            candidate.SetMetadata("RelativePath", AssetsComputingHelper.GetCandidateRelativePath(source, FingerprintAssets, fingerprintDotNetJs: false));
            publishOnlyNativeAssets.Add(candidate);

            if (resolved is not null)
                filesToRemove.Add(resolved);
        }

        var compressedUpdatedFiles = ProcessCompressedAssets(compressedRepresentations, nativeAssets, updateMap, excludedAssets);
        foreach (var f in compressedUpdatedFiles)
        {
            var compressed = f;
            if (mappedFingerprintedAssets.TryGetValue(compressed.GetMetadata("RelatedAsset"), out var fingerprintedAsset))
            {
                Log.LogMessage(MessageImportance.Low, "Changing related asset for compressed asset '{0}' to '{1}'.", compressed.ItemSpec, fingerprintedAsset);

                compressed = new TaskItem(compressed);
                compressed.SetMetadata("RelatedAsset", fingerprintedAsset);
            }

            promotedAssets.Add(compressed);
        }

        bool ShouldPublishOptionalNativeAsset(string name) => name == "dotnet.native.js.symbols" ? EmitSymbolMap : EnableDiagnostics;

        ITaskItem FindNativeReplacement(string name, string alternateName = null)
            => WasmAotAssets.SingleOrDefault(a =>
            {
                var candidateName = a.GetMetadata("Filename") + a.GetMetadata("Extension");
                return candidateName == name || candidateName == alternateName;
            });

        void PublishNativeAsset(ITaskItem asset, ITaskItem replacement, bool mayReuseCompressedOnPromotion = false)
        {
            if (replacement is not null)
            {
                var publishedAsset = new TaskItem(Path.GetFullPath(replacement.ItemSpec), asset.CloneCustomMetadata());
                publishedAsset.SetMetadata("OriginalItemSpec", replacement.ItemSpec);
                ApplyPublishProperties(publishedAsset);
                newAssets.Add(publishedAsset);
                updateMap.Add(asset.ItemSpec, publishedAsset);
                Log.LogMessage(MessageImportance.Low, "Replacing asset '{0}' with publish asset '{1}'.", asset.ItemSpec, publishedAsset.ItemSpec);
            }
            else
            {
                var publishedAsset = CreatePromotedAsset(asset);
                if (publishedAsset.ItemSpec != asset.ItemSpec)
                    mappedFingerprintedAssets[asset.ItemSpec] = publishedAsset.ItemSpec;

                if (!mayReuseCompressedOnPromotion)
                    updateMap.Add(asset.ItemSpec, publishedAsset);

                promotedAssets.Add(publishedAsset);
                Log.LogMessage(MessageImportance.Low, "Promoting asset '{0}' to Publish asset.", asset.ItemSpec);
            }
        }

        static bool IsAnyDotNetJs(string key)
        {
            var fileName = Path.GetFileName(key);
            return fileName.StartsWith("dotnet.", StringComparison.Ordinal) && (fileName.EndsWith(".js", StringComparison.Ordinal) || fileName.EndsWith(".mjs", StringComparison.Ordinal));
        }

        static bool IsDotNetWasm(string key)
        {
            var fileName = Path.GetFileName(key);
            return (fileName.StartsWith("dotnet.native", StringComparison.Ordinal) && fileName.EndsWith(".wasm", StringComparison.Ordinal))
                || string.Equals("dotnet.wasm", fileName, StringComparison.Ordinal);
        }
    }

    private TaskItem CreatePromotedAsset(ITaskItem asset)
    {
        // Keep ItemSpec pointing to the actual file on disk.
        // DefineStaticWebAssets will resolve fingerprint placeholders in RelativePath
        // and compute Fingerprint/Integrity from the real file.
        var newAsset = new TaskItem(asset.ItemSpec, asset.CloneCustomMetadata());
        newAsset.SetMetadata("RelativePath", asset.GetMetadata("RelativePath"));

        ApplyPublishProperties(newAsset);
        return newAsset;
    }

    private void ProcessSymbolAssets(
        Dictionary<string, ITaskItem> symbolAssets,
        Dictionary<string, ITaskItem> compressedRepresentations,
        Dictionary<string, ITaskItem> resolvedPublishFilesToRemove,
        Dictionary<string, ITaskItem> resolvedSymbolAssetToPublish,
        List<ITaskItem> filesToRemove,
        List<ITaskItem> promotedAssets)
    {
        var symbolStaticWebAssets = new List<ITaskItem>();
        var updateMap = new Dictionary<string, ITaskItem>();
        var existingToRemove = new Dictionary<string, ITaskItem>();

        var mappedFingerprintedAssets = new Dictionary<string, string>();

        foreach (var kvp in symbolAssets)
        {
            var asset = kvp.Value;
            if (resolvedSymbolAssetToPublish.TryGetValue(Path.GetFileName(asset.GetMetadata("OriginalItemSpec")), out var existing))
            {
                if (!resolvedPublishFilesToRemove.TryGetValue(existing.ItemSpec, out var removed))
                {
                    // Publish symbols must come from the selected publish file, which may have been rewritten by the linker.
                    var newAsset = CreatePromotedAsset(asset);
                    newAsset.ItemSpec = existing.GetMetadata("FullPath");
                    newAsset.SetMetadata("OriginalItemSpec", existing.ItemSpec);
                    if (newAsset.ItemSpec != asset.ItemSpec)
                        mappedFingerprintedAssets[asset.ItemSpec] = newAsset.ItemSpec;

                    symbolStaticWebAssets.Add(newAsset);
                    updateMap.Add(asset.ItemSpec, newAsset);
                    filesToRemove.Add(existing);
                    promotedAssets.Add(newAsset);
                    Log.LogMessage(MessageImportance.Low, "Replacing symbol asset '{0}' with publish version '{1}'.", asset.ItemSpec, newAsset.ItemSpec);
                }
                else
                {
                    // This was a file that was filtered, so just remove it, we don't need to add any publish static web asset
                    filesToRemove.Add(removed);

                    // Remove the file from the list to avoid double processing later when we process other files we filtered.
                    resolvedPublishFilesToRemove.Remove(existing.ItemSpec);
                }
            }
            else
            {
                Log.LogMessage(MessageImportance.Low, "Marking '{0}' as removed for filtering compressed assets.", kvp.Key);
                existingToRemove.Add(kvp.Key, kvp.Value);
            }
        }

        var compressedFiles = ProcessCompressedAssets(compressedRepresentations, symbolAssets, updateMap, existingToRemove);
        foreach (var f in compressedFiles)
        {
            var compressed = f;
            if (mappedFingerprintedAssets.TryGetValue(compressed.GetMetadata("RelatedAsset"), out var fingerprintedAsset))
            {
                Log.LogMessage(MessageImportance.Low, "Changing related asset for compressed asset '{0}' to '{1}'.", compressed.ItemSpec, fingerprintedAsset);

                compressed = new TaskItem(compressed);
                compressed.SetMetadata("RelatedAsset", fingerprintedAsset);
            }

            promotedAssets.Add(compressed);
            symbolStaticWebAssets.Add(compressed);
        }
    }

    private string GetItemSpecWithoutFingerprint(ITaskItem asset)
        => FingerprintAssets ? asset.GetMetadata("OriginalItemSpec") : asset.ItemSpec;

    private static string GetNonFingerprintedAssetItemSpec(ITaskItem asset)
    {
        var fileName = Path.GetFileName(asset.GetMetadata("OriginalItemSpec"));
        var assetToUpdateItemSpec = Path.Combine(Path.GetDirectoryName(asset.ItemSpec), fileName);
        return assetToUpdateItemSpec;
    }

    private void ComputeUpdatedAssemblies(
        IDictionary<(string, string assemblyName), ITaskItem> satelliteAssemblies,
        List<ITaskItem> filesToRemove,
        Dictionary<string, ITaskItem> resolvedAssembliesToPublish,
        Dictionary<string, ITaskItem> assemblyAssets,
        Dictionary<string, ITaskItem> satelliteAssemblyAssets,
        Dictionary<string, ITaskItem> compressedRepresentations,
        List<ITaskItem> newAssets,
        List<ITaskItem> promotedAssets)
    {
        // All assemblies, satellite assemblies and gzip files are initially defined as build assets.
        // We need to update them to publish assets when they haven't changed or when they have been linked.
        // For satellite assemblies and compressed files, we won't include them in the list of assets to update
        // when the original assembly they depend on has been linked out.
        var assetsToUpdate = new Dictionary<string, ITaskItem>();
        var linkedAssets = new Dictionary<string, ITaskItem>();
        // Secondary lookup by normalized filename for satellite matching.
        // RelatedAsset may use a different base path (e.g., OutputPath/wwwroot)
        // than the asset's build-time Identity (e.g., IntermediateOutputPath/webcil).
        var assetsToUpdateByFileName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in assemblyAssets)
        {
            var asset = kvp.Value;
            var fileName = Path.GetFileName(GetItemSpecWithoutFingerprint(asset));
            var assetToUpdateItemSpec = FingerprintAssets ? GetNonFingerprintedAssetItemSpec(asset) : asset.ItemSpec;
            if (IsWebcilEnabled)
                fileName = Path.ChangeExtension(fileName, ".dll");

            if (resolvedAssembliesToPublish.TryGetValue(fileName, out var existing))
            {
                // We found the assembly, so it'll have to be updated.
                assetsToUpdate.Add(assetToUpdateItemSpec, asset);
                if (!assetsToUpdateByFileName.ContainsKey(fileName))
                    assetsToUpdateByFileName[fileName] = assetToUpdateItemSpec;
                filesToRemove.Add(existing);
                if (!string.Equals(asset.ItemSpec, existing.GetMetadata("FullPath"), StringComparison.Ordinal))
                {
                    linkedAssets.Add(asset.ItemSpec, existing);
                }
            }
            else
            {
                Log.LogMessage(MessageImportance.Low, "Asset '{0}' is not present in resolved files to publish and will be omitted from publish",
                    asset.ItemSpec);
            }
        }

        foreach (var kvp in satelliteAssemblyAssets)
        {
            var satelliteAssembly = kvp.Value;
            var relatedAsset = satelliteAssembly.GetMetadata("RelatedAsset");

            // Try exact match first, then fall back to filename-based lookup.
            // Normalize to .dll when webcil is enabled since assetsToUpdateByFileName
            // keys are normalized to .dll (above) but RelatedAsset paths use .wasm.
            var relatedAssetFileName = Path.GetFileName(relatedAsset);
            if (IsWebcilEnabled)
                relatedAssetFileName = Path.ChangeExtension(relatedAssetFileName, ".dll");
            if (!assetsToUpdate.ContainsKey(relatedAsset)
                && assetsToUpdateByFileName.TryGetValue(relatedAssetFileName, out var matchedKey))
            {
                relatedAsset = matchedKey;
            }

            if (assetsToUpdate.ContainsKey(relatedAsset))
            {
                assetsToUpdate.Add(satelliteAssembly.ItemSpec, satelliteAssembly);
                var culture = satelliteAssembly.GetMetadata("AssetTraitValue");
                var fileName = Path.GetFileName(GetItemSpecWithoutFingerprint(satelliteAssembly));
                if (IsWebcilEnabled)
                    fileName = Path.ChangeExtension(fileName, ".dll");

                if (satelliteAssemblies.TryGetValue((culture, fileName), out var existing))
                {
                    filesToRemove.Add(existing);
                }
                else
                {
                    var message = $"Can't find the original satellite assembly in the list of resolved files to " +
                        $"publish for asset '{satelliteAssembly.ItemSpec}'.";
                    throw new InvalidOperationException(message);
                }
            }
        }

        var compressedFiles = ProcessCompressedAssets(compressedRepresentations, assetsToUpdate, linkedAssets);

        foreach (var file in compressedFiles)
        {
            assetsToUpdate.Add(file.ItemSpec, file);
        }

        var updatedAssetsMap = new Dictionary<string, ITaskItem>(StringComparer.Ordinal);
        foreach (var asset in assetsToUpdate.Select(a => a.Value).OrderBy(a => a.GetMetadata("AssetRole"), Comparer<string>.Create(OrderByAssetRole)))
        {
            var assetTraitName = asset.GetMetadata("AssetTraitName");
            switch (assetTraitName)
            {
                case "WasmResource":
                    ITaskItem newAsemblyAsset = null;
                    if (linkedAssets.TryGetValue(asset.ItemSpec, out var linked))
                    {
                        newAsemblyAsset = new TaskItem(linked.GetMetadata("FullPath"), asset.CloneCustomMetadata());
                        newAsemblyAsset.SetMetadata("OriginalItemSpec", linked.ItemSpec);
                        Log.LogMessage(MessageImportance.Low, "Replacing asset '{0}' with linked version '{1}'",
                            asset.ItemSpec,
                            newAsemblyAsset.ItemSpec);
                    }
                    else
                    {
                        Log.LogMessage(MessageImportance.Low, "Linked asset not found for asset '{0}'", asset.ItemSpec);
                        newAsemblyAsset = new TaskItem(asset);
                    }
                    ApplyPublishProperties(newAsemblyAsset);

                    newAssets.Add(newAsemblyAsset);
                    var assetToUpdateItemSpec = FingerprintAssets ? GetNonFingerprintedAssetItemSpec(asset) : asset.ItemSpec;
                    updatedAssetsMap.Add(assetToUpdateItemSpec, newAsemblyAsset);
                    break;
                default:
                    // Satellite assembliess and compressed assets
                    TaskItem newAsset = CreatePromotedAsset(asset);
                    UpdateRelatedAssetProperty(asset, newAsset, updatedAssetsMap, IsWebcilEnabled);
                    Log.LogMessage(MessageImportance.Low, "Promoting asset '{0}' to Publish asset.", asset.ItemSpec);

                    promotedAssets.Add(newAsset);
                    updatedAssetsMap.Add(asset.ItemSpec, newAsset);
                    break;
            }
        }
    }

    private List<ITaskItem> ProcessCompressedAssets(
        Dictionary<string, ITaskItem> compressedRepresentations,
        Dictionary<string, ITaskItem> assetsToUpdate,
        Dictionary<string, ITaskItem> updatedAssets,
        Dictionary<string, ITaskItem> existingToRemove = null)
    {
        var processed = new List<string>();
        var runtimeAssetsToUpdate = new List<ITaskItem>();
        foreach (var kvp in compressedRepresentations)
        {
            var compressedAsset = kvp.Value;
            var relatedAsset = compressedAsset.GetMetadata("RelatedAsset");
            if (assetsToUpdate.ContainsKey(relatedAsset))
            {
                if (existingToRemove?.ContainsKey(relatedAsset) == true)
                {
                    Log.LogMessage(MessageImportance.Low, "Removing compressed '{0}' because related '{1}' is not published.", compressedAsset.ItemSpec, relatedAsset);
                }
                else if (!updatedAssets.ContainsKey(relatedAsset))
                {
                    Log.LogMessage(MessageImportance.Low, "Related assembly for '{0}' was not updated and the compressed asset can be reused.", relatedAsset);
                    var newCompressedAsset = new TaskItem(compressedAsset);
                    ApplyPublishProperties(newCompressedAsset);
                    runtimeAssetsToUpdate.Add(newCompressedAsset);
                }
                else
                {
                    Log.LogMessage(MessageImportance.Low, "Related assembly for '{0}' was updated and the compressed asset will be discarded.", relatedAsset);
                }

                processed.Add(kvp.Key);
            }
        }

        // Remove all the elements we've found to avoid having to iterate over them when we process other assets.
        foreach (var element in processed)
        {
            compressedRepresentations.Remove(element);
        }

        return runtimeAssetsToUpdate;
    }

    private static void UpdateRelatedAssetProperty(ITaskItem asset, TaskItem newAsset, Dictionary<string, ITaskItem> updatedAssetsMap, bool isWebcilEnabled)
    {
        var relatedAsset = asset.GetMetadata("RelatedAsset");
        if (!updatedAssetsMap.TryGetValue(relatedAsset, out var updatedRelatedAsset))
        {
            // Fall back to filename matching when RelatedAsset uses a different base path
            // than the asset's build-time Identity (e.g., OutputPath/wwwroot vs obj/webcil).
            // Match by full filename (with extension) to avoid ambiguity between .dll/.pdb etc.
            // Normalize .wasm → .dll when webcil is enabled since keys use .dll extensions.
            var relatedFileName = Path.GetFileName(relatedAsset);
            if (isWebcilEnabled)
                relatedFileName = Path.ChangeExtension(relatedFileName, ".dll");
            foreach (var kvp in updatedAssetsMap)
            {
                var candidateFileName = Path.GetFileName(kvp.Key);
                if (isWebcilEnabled)
                    candidateFileName = Path.ChangeExtension(candidateFileName, ".dll");
                if (string.Equals(candidateFileName, relatedFileName, StringComparison.OrdinalIgnoreCase))
                {
                    updatedRelatedAsset = kvp.Value;
                    break;
                }
            }
            if (updatedRelatedAsset is null)
            {
                throw new InvalidOperationException(
                    $"Related asset not found for asset '{asset.ItemSpec}' with RelatedAsset '{relatedAsset}' " +
                    $"after filename-based matching (webcil normalization {(isWebcilEnabled ? "enabled" : "disabled")}).");
            }
        }

        newAsset.SetMetadata("RelatedAsset", updatedRelatedAsset.ItemSpec);
    }

    private int OrderByAssetRole(string left, string right)
    {
        var leftScore = GetScore(left);
        var rightScore = GetScore(right);

        return leftScore - rightScore;

        static int GetScore(string candidate) => candidate switch
        {
            "Primary" => 0,
            "Related" => 1,
            "Alternative" => 2,
            _ => throw new InvalidOperationException("Invalid asset role"),
        };
    }

    private void ApplyPublishProperties(ITaskItem newAsemblyAsset)
    {
        newAsemblyAsset.SetMetadata("AssetKind", "Publish");
        newAsemblyAsset.SetMetadata("ContentRoot", Path.Combine(PublishPath, "wwwroot"));
        newAsemblyAsset.SetMetadata("CopyToOutputDirectory", "Never");
        newAsemblyAsset.SetMetadata("CopyToPublishDirectory", "PreserveNewest");
    }

    private void GroupExistingStaticWebAssets(
        Dictionary<string, ITaskItem> assemblyAssets,
        Dictionary<string, ITaskItem> nativeAssets,
        Dictionary<string, ITaskItem> satelliteAssemblyAssets,
        Dictionary<string, ITaskItem> symbolAssets,
        Dictionary<string, ITaskItem> compressedRepresentations)
    {
        foreach (var asset in ExistingAssets)
        {
            var traitName = asset.GetMetadata("AssetTraitName");
            if (IsWebAssemblyResource(traitName))
            {
                var traitValue = asset.GetMetadata("AssetTraitValue");
                if (IsRuntimeAsset(traitValue))
                {
                    assemblyAssets.Add(asset.ItemSpec, asset);
                }
                else if (IsNativeAsset(traitValue))
                {
                    nativeAssets.Add(asset.ItemSpec, asset);
                }
                else if (IsSymbolAsset(traitValue))
                {
                    symbolAssets.Add(asset.ItemSpec, asset);
                }
            }
            else if (IsCulture(traitName))
            {
                satelliteAssemblyAssets.Add(asset.ItemSpec, asset);
            }
            else if (IsAlternative(asset))
            {
                compressedRepresentations.Add(asset.ItemSpec, asset);
            }
        }
    }

    private void GroupResolvedFilesToPublish(
        Dictionary<string, ITaskItem> resolvedFilesToPublishToRemove,
        Dictionary<string, ITaskItem> resolvedAssemblyToPublish,
        Dictionary<(string, string), ITaskItem> satelliteAssemblyToPublish,
        Dictionary<string, ITaskItem> resolvedSymbolsToPublish,
        Dictionary<string, ITaskItem> resolvedNativeAssetToPublish)
    {
        var resolvedFilesToPublish = ResolvedFilesToPublish.ToList();
        if (AssetsComputingHelper.TryGetAssetFilename(CustomIcuCandidate, out string customIcuCandidateFilename))
        {
            var customIcuCandidate = AssetsComputingHelper.GetCustomIcuAsset(CustomIcuCandidate, FingerprintAssets);
            resolvedFilesToPublish.Add(customIcuCandidate);
        }

        foreach (var candidate in resolvedFilesToPublish)
        {
#pragma warning disable CA1864 // Prefer the 'IDictionary.TryAdd(TKey, TValue)' method. Dictionary.TryAdd() not available in .Net framework.
            if (AssetsComputingHelper.ShouldFilterCandidate(candidate, TimeZoneSupport, InvariantGlobalization, LoadFullICUData, CopySymbols, customIcuCandidateFilename, EnableThreads, EnableDiagnostics, EmitSourceMap, EmitSymbolMap, out var reason))
            {
                Log.LogMessage(MessageImportance.Low, "Skipping asset '{0}' because '{1}'", candidate.ItemSpec, reason);
                if (!resolvedFilesToPublishToRemove.ContainsKey(candidate.ItemSpec))
                {
                    resolvedFilesToPublishToRemove.Add(candidate.ItemSpec, candidate);
                }
                else
                {
                    Log.LogMessage(MessageImportance.Low, "Duplicate candidate '{0}' found in ResolvedFilesToPublish", candidate.ItemSpec);
                }
                continue;
            }

            var fileName = candidate.GetMetadata("FileName");
            var extension = candidate.GetMetadata("Extension");
            if (string.Equals(candidate.GetMetadata("AssetType"), "native", StringComparison.Ordinal) && extension == ".wasm")
            {
                ResolveAsNativeAsset(Log, resolvedNativeAssetToPublish, candidate, extension);
                continue;
            }

            if (string.Equals(extension, ".dll", StringComparison.Ordinal) || string.Equals(extension, Utils.WebcilInWasmExtension, StringComparison.Ordinal))
            {
                var culture = candidate.GetMetadata("Culture");
                var inferredCulture = candidate.GetMetadata("DestinationSubDirectory").Replace("\\", "/").Trim('/');
                if (!string.IsNullOrEmpty(culture) || !string.IsNullOrEmpty(inferredCulture))
                {
                    var finalCulture = !string.IsNullOrEmpty(culture) ? culture : inferredCulture;
                    var assemblyName = Path.GetFileName(candidate.GetMetadata("RelativePath").Replace("\\", "/"));
                    if (!satelliteAssemblyToPublish.ContainsKey((finalCulture, assemblyName)))
                    {
                        satelliteAssemblyToPublish.Add((finalCulture, assemblyName), candidate);
                    }
                    else
                    {
                        Log.LogMessage(MessageImportance.Low, "Duplicate candidate '{0}' found in ResolvedFilesToPublish", candidate.ItemSpec);
                    }
                    continue;
                }

                var candidateName = Path.GetFileName(candidate.GetMetadata("RelativePath"));
                if (!resolvedAssemblyToPublish.ContainsKey(candidateName))
                {
                    resolvedAssemblyToPublish.Add(candidateName, candidate);
                }
                else
                {
                    Log.LogMessage(MessageImportance.Low, "Duplicate candidate '{0}' found in ResolvedFilesToPublish", candidate.ItemSpec);
                }

                continue;
            }

            if (string.Equals(extension, ".pdb", StringComparison.Ordinal))
            {
                var candidateName = Path.GetFileName(candidate.GetMetadata("RelativePath"));
                if (!resolvedSymbolsToPublish.ContainsKey(candidateName))
                {
                    resolvedSymbolsToPublish.Add(candidateName, candidate);
                }
                else
                {
                    Log.LogMessage(MessageImportance.Low, "Duplicate candidate '{0}' found in ResolvedFilesToPublish", candidate.ItemSpec);
                }

                continue;
            }

            // Capture all the native unfiltered assets since we need to process them to determine what static web assets need to get
            // upgraded
            if (string.Equals(candidate.GetMetadata("AssetType"), "native", StringComparison.Ordinal))
            {
                ResolveAsNativeAsset(Log, resolvedNativeAssetToPublish, candidate, extension);
                continue;
            }

            static void ResolveAsNativeAsset(TaskLoggingHelper log, Dictionary<string, ITaskItem> resolvedNativeAssetToPublish, ITaskItem candidate, string extension)
            {
                var candidateName = $"{candidate.GetMetadata("FileName")}{extension}";
                if (!resolvedNativeAssetToPublish.ContainsKey(candidateName))
                {
                    resolvedNativeAssetToPublish.Add(candidateName, candidate);
                }
                else
                {
                    log.LogMessage(MessageImportance.Low, "Duplicate candidate '{0}' found in ResolvedFilesToPublish", candidate.ItemSpec);
                }
            }
#pragma warning restore CA1864
        }
    }

    private static bool IsNativeAsset(string traitValue) => string.Equals(traitValue, "native", StringComparison.Ordinal);

    private static bool IsRuntimeAsset(string traitValue) => string.Equals(traitValue, "runtime", StringComparison.Ordinal);
    private static bool IsSymbolAsset(string traitValue) => string.Equals(traitValue, "symbol", StringComparison.Ordinal);

    private static bool IsAlternative(ITaskItem asset) => string.Equals(asset.GetMetadata("AssetRole"), "Alternative", StringComparison.Ordinal);

    private static bool IsCulture(string traitName) => string.Equals(traitName, "Culture", StringComparison.Ordinal);

    private static bool IsWebAssemblyResource(string traitName) => string.Equals(traitName, "WasmResource", StringComparison.Ordinal);
}
