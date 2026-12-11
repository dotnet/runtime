// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Sdk.WebAssembly
{
    public class BootJsonBuilderHelper(TaskLoggingHelper Log, string DebugLevel, bool IsMultiThreaded, bool IsPublish, Version TargetFrameworkVersion, bool IsMonoRuntime)
    {
#pragma warning disable SYSLIB1045 // Convert to 'GeneratedRegexAttribute'.
        internal static readonly Regex mergeWithPlaceholderRegex = new Regex(@"/\*!\s*dotnetBootConfig\s*\*/\s*{}");
        internal static readonly Regex bundlerFriendlyImportsRegex = new Regex(@"/\*!\s*bundlerFriendlyImports\s*\*/");
#pragma warning restore SYSLIB1045 // Convert to 'GeneratedRegexAttribute'.

        private static readonly string[] coreAssemblyNames = [
            "System.Private.CoreLib",
        ];

        // These assemblies are needed to start the Mono runtime, but are not required to start the CoreCLR runtime.
        private static readonly string[] monoCoreAssemblyNames = [
            "System.Runtime.InteropServices.JavaScript",
        ];

        private static readonly string[] extraMultiThreadedCoreAssemblyName = [
            "System.Threading.Channels",
            "System.Threading.ThreadPool",
            "System.Threading",
            "System.Collections",
            "System.Collections.Concurrent",
        ];

        public static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true
        };

        public bool IsCoreAssembly(string fileName)
        {
            var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
            if (coreAssemblyNames.Contains(fileNameWithoutExtension))
                return true;

            if (IsMonoRuntime && monoCoreAssemblyNames.Contains(fileNameWithoutExtension))
                return true;

            if (IsMultiThreaded && extraMultiThreadedCoreAssemblyName.Contains(fileNameWithoutExtension))
                return true;

            return false;
        }

        public void WriteConfigToFile(BootJsonData config, string outputPath, string? outputFileExtension = null, string? mergeWith = null, string? imports = null)
        {
            var output = JsonSerializer.Serialize(config, JsonOptions);

            // Remove the $#[ and ]#$" that are used to mark JS variable usage.
            output = output
                .Replace("\"$#[", string.Empty)
                .Replace("]#$\"", string.Empty);

            outputFileExtension ??= Path.GetExtension(outputPath);
            Log.LogMessage($"Write config in format '{outputFileExtension}'");
            if (mergeWith != null)
            {
                string existingContent = File.ReadAllText(mergeWith);
                output = ReplaceWithAssert(
                    mergeWithPlaceholderRegex,
                    existingContent,
                    $"/*json-start*/{output}/*json-end*/",
                    $"Merging boot config into '{mergeWith}' failed to find the placeholder."
                );

                output = ReplaceWithAssert(
                    bundlerFriendlyImportsRegex,
                    output,
                    imports ?? string.Empty,
                    $"Failed to find the placeholder for bundler friendly imports."
                );
            }
            else if (outputFileExtension == ".js")
            {
                output = $"export const config = /*json-start*/{output}/*json-end*/;";
            }

            ArtifactWriter.PersistFileIfChanged(Log, Encoding.UTF8.GetBytes(output), outputPath);
        }

        private string ReplaceWithAssert(Regex regex, string content, string replacement, string errorMessage)
        {
            string existingContent = content;
            content = regex.Replace(content, e => replacement);
            if (existingContent.Equals(content))
                Log.LogError(errorMessage);

            return content;
        }

        public void ComputeResourcesHash(BootJsonData bootConfig)
        {
            ResourcesData resources = (ResourcesData)bootConfig.resources;

            var sb = new StringBuilder();

            static void AddDictionary(StringBuilder sb, Dictionary<string, string>? res)
            {
                if (res == null)
                    return;

                foreach (var assetHash in res.Values.OrderBy(v => v))
                    sb.Append(assetHash);
            }

            AddDictionary(sb, resources.assembly);
            AddDictionary(sb, resources.coreAssembly);

            AddDictionary(sb, resources.jsModuleWorker);
            AddDictionary(sb, resources.jsModuleDiagnostics);
            AddDictionary(sb, resources.jsModuleNative);
            AddDictionary(sb, resources.jsModuleRuntime);
            AddDictionary(sb, resources.wasmNative);
            AddDictionary(sb, resources.wasmSymbols);
            AddDictionary(sb, resources.icu);
            AddDictionary(sb, resources.runtime);
            AddDictionary(sb, resources.lazyAssembly);

            if (resources.satelliteResources != null)
            {
                foreach (var culture in resources.satelliteResources)
                    AddDictionary(sb, culture.Value);
            }

            if (resources.vfs != null)
            {
                foreach (var entry in resources.vfs)
                    AddDictionary(sb, entry.Value);
            }

            if (resources.coreVfs != null)
            {
                foreach (var entry in resources.coreVfs)
                    AddDictionary(sb, entry.Value);
            }

            resources.hash = Utils.ComputeTextIntegrity(sb.ToString());
        }

        public Dictionary<string, string>? GetNativeResourceTargetInBootConfig(BootJsonData bootConfig, string resourceName)
        {
            ResourcesData resources = (ResourcesData)bootConfig.resources;

            string resourceExtension = Path.GetExtension(resourceName);
            if (TargetFrameworkVersion < version110 && resourceName.StartsWith("dotnet.native.worker", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".mjs", StringComparison.OrdinalIgnoreCase))
                return resources.jsModuleWorker ??= new();
            else if (resourceName.StartsWith("dotnet.diagnostics", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".js", StringComparison.OrdinalIgnoreCase))
                return resources.jsModuleDiagnostics ??= new();
            else if (resourceName.StartsWith("dotnet.native", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".js", StringComparison.OrdinalIgnoreCase))
                return resources.jsModuleNative ??= new();
            else if (resourceName.StartsWith("dotnet.runtime", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".js", StringComparison.OrdinalIgnoreCase))
                return resources.jsModuleRuntime ??= new();
            else if (resourceName.StartsWith("dotnet.native", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".wasm", StringComparison.OrdinalIgnoreCase))
                return resources.wasmNative ??= new();
            else if (resourceName.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".js", StringComparison.OrdinalIgnoreCase))
                return null;
            else if (resourceName.StartsWith("dotnet.native", StringComparison.OrdinalIgnoreCase) && string.Equals(resourceExtension, ".symbols", StringComparison.OrdinalIgnoreCase))
                return resources.wasmSymbols ??= new();
            else if (resourceName.StartsWith("icudt", StringComparison.OrdinalIgnoreCase))
                return resources.icu ??= new();
            else
                Log.LogError($"The resource '{resourceName}' is not recognized as any native asset");

            return null;
        }

        public int GetDebugLevel(bool hasPdb)
        {
            int? debugLevel = ParseOptionalInt(DebugLevel);

            // If user didn't give us a value, check if we have any PDB.
            if (debugLevel == null && hasPdb)
                debugLevel = -1;

            // Fallback to -1 for build, or 0 for publish
            debugLevel ??= IsPublish ? 0 : -1;

            return debugLevel.Value;
        }

        public bool? ParseOptionalBool(string value)
        {
            if (string.IsNullOrEmpty(value) || !bool.TryParse(value, out var boolValue))
                return null;

            return boolValue;
        }

        public int? ParseOptionalInt(string value)
        {
            if (string.IsNullOrEmpty(value) || !int.TryParse(value, out var intValue))
                return null;

            return intValue;
        }

        public string TransformResourcesToAssets(BootJsonData config, bool bundlerFriendly = false, Dictionary<string, (int tableSize, int payloadSize)>? webcilSizes = null, HashSet<string>? compositeImages = null, bool useAppSettingsAssets = false, bool filesystemUsageDetected = false)
        {
            List<string> imports = [];

            ResourcesData resources = (ResourcesData)config.resources;
            var assets = new AssetsData();

            assets.hash = resources.hash;
            assets.jsModuleRuntime = MapJsAssets(resources.jsModuleRuntime);
            assets.jsModuleNative = MapJsAssets(resources.jsModuleNative, workerOnly: config.runInWorker == true);
            assets.jsModuleWorker = MapJsAssets(resources.jsModuleWorker);
            assets.jsModuleDiagnostics = MapJsAssets(resources.jsModuleDiagnostics);

            assets.wasmNative = resources.wasmNative?.Select(a =>
            {
                var asset = new WasmAsset()
                {
                    name = a.Key,
                    hash = a.Value,
                    cache = GetCacheControl(a.Key, resources)
                };

                if (bundlerFriendly)
                {
                    string escaped = EscapeName(a.Key);
                    imports.Add($"import {escaped} from \"./{a.Key}\";");
                    asset.resolvedUrl = EncodeJavascriptVariableInJson(escaped);
                }

                return asset;
            }).ToList();
            assets.wasmSymbols = resources.wasmSymbols?.Select(a => new SymbolsAsset()
            {
                name = a.Key,
                hash = a.Value,
                cache = GetCacheControl(a.Key, resources)
            }).ToList();

            assets.icu = MapGeneralAssets(resources.icu);
            assets.coreAssembly = MapWebcilAssets(resources.coreAssembly);
            assets.assembly = MapWebcilAssets(resources.assembly);
            assets.corePdb = MapGeneralAssets(resources.corePdb);
            assets.pdb = MapGeneralAssets(resources.pdb);
            assets.lazyAssembly = MapWebcilAssets(resources.lazyAssembly);

            if (resources.satelliteResources != null)
            {
                assets.satelliteResources = resources.satelliteResources.ToDictionary(
                    kvp => kvp.Key,
                    kvp => MapWebcilAssets(kvp.Value, variableNamePrefix: kvp.Key, subFolder: kvp.Key)
                );
            }

            assets.libraryInitializers = MapJsAssets(resources.libraryInitializers, subFolder: "..", uiOnly: config.runInWorker == true);
            assets.modulesAfterConfigLoaded = MapJsAssets(resources.modulesAfterConfigLoaded, uiOnly: config.runInWorker == true);
            assets.modulesAfterRuntimeReady = MapJsAssets(resources.modulesAfterRuntimeReady, uiOnly: config.runInWorker == true);

            assets.extensions = resources.extensions;

            assets.coreVfs = MapVfsAssets(resources.coreVfs);
            assets.vfs = MapVfsAssets(resources.vfs);

            if (useAppSettingsAssets && config.appsettings != null)
            {
                assets.appsettings = config.appsettings.Select(name =>
                {
                    var asset = new AppSettings
                    {
                        name = name,
                        virtualPath = Path.GetFileName(name),
                        loadIntoVfs = filesystemUsageDetected,
                        cache = "no-cache"
                    };
                    if (bundlerFriendly)
                    {
                        string escaped = EscapeName(name);
                        imports.Add($"import {escaped} from \"./{name}\";");
                        asset.resolvedUrl = EncodeJavascriptVariableInJson(escaped);
                    }
                    return asset;
                }).ToList();
                config.appsettings = null;
            }

            if (bundlerFriendly && config.appsettings != null)
            {
                config.appsettings = config.appsettings.Select(a =>
                {
                    string escaped = EscapeName(a);
                    imports.Add($"import {escaped} from \"./{a}\";");
                    return EncodeJavascriptVariableInJson(escaped);
                }).ToList();
            }

            string EscapeName(string name) => Utils.FixupSymbolName(name);
            string EncodeJavascriptVariableInJson(string name) => $"$#[{name}]#$";

            List<GeneralAsset>? MapGeneralAssets(Dictionary<string, string>? assets, string? variableNamePrefix = null, string? subFolder = null) => assets?.Select(a =>
            {
                var asset = new GeneralAsset()
                {
                    virtualPath = resources.fingerprinting?[a.Key] ?? a.Key,
                    name = a.Key,
                    hash = a.Value,
                    cache = GetCacheControl(a.Key, resources)
                };

                if (bundlerFriendly)
                {
                    string escaped = EscapeName(string.Concat(subFolder, a.Key));
                    string subFolderWithSeparator = subFolder != null ? $"{subFolder}/" : string.Empty;
                    imports.Add($"import {escaped} from \"./{subFolderWithSeparator}{a.Key}\";");
                    asset.resolvedUrl = EncodeJavascriptVariableInJson(escaped);
                }

                return asset;
            }).ToList();

            List<WebcilAsset>? MapWebcilAssets(Dictionary<string, string>? assets, string? variableNamePrefix = null, string? subFolder = null) => assets?.Select(a =>
            {
                var asset = new WebcilAsset()
                {
                    virtualPath = resources.fingerprinting?[a.Key] ?? a.Key,
                    name = a.Key,
                    hash = a.Value,
                    cache = GetCacheControl(a.Key, resources)
                };

                // Webcil payload/table sizes. For satellites (subFolder == culture) the key is
                // culture-qualified to match GenerateWasmBootJson's store key and disambiguate
                // same-named satellites across cultures.
                if (webcilSizes != null)
                {
                    string r2rKey = subFolder != null ? subFolder + "/" + a.Key : a.Key;
                    if (webcilSizes.TryGetValue(r2rKey, out var sizes))
                    {
                        asset.payloadSize = sizes.payloadSize;
                        if (sizes.tableSize > 0)
                            asset.tableSize = sizes.tableSize;
                    }
                }

                if (subFolder is null && compositeImages?.Contains(a.Key) == true)
                    asset.isCompositeImage = true;

                if (bundlerFriendly)
                {
                    string escaped = EscapeName(string.Concat(subFolder, a.Key));
                    string subFolderWithSeparator = subFolder != null ? $"{subFolder}/" : string.Empty;
                    imports.Add($"import {escaped} from \"./{subFolderWithSeparator}{a.Key}\";");
                    asset.resolvedUrl = EncodeJavascriptVariableInJson(escaped);
                }

                return asset;
            }).ToList();

            List<JsAsset>? MapJsAssets(Dictionary<string, string>? assets, string? variableNamePrefix = null, string? subFolder = null,
                bool workerOnly = false, bool uiOnly = false) => assets?.Select(a =>
            {
                var asset = new JsAsset()
                {
                    name = a.Key
                };

                if (bundlerFriendly)
                {
                    string escaped = EscapeName(string.Concat(subFolder, a.Key));
                    string subFolderWithSeparator = subFolder != null ? $"{subFolder}/" : string.Empty;
                    if (workerOnly || uiOnly)
                    {
                        // Application-owned workers can initialize their own runtime; only the runtime's worker skips UI initializers.
                        string condition = workerOnly ? "typeof importScripts === \"function\"" :
                            "!(typeof importScripts === \"function\" && typeof globalThis.dotnetSidecar === \"undefined\" && new URL(import.meta.url).hash === \"#dotnet-runtime-worker\")";
                        string url = JsonSerializer.Serialize($"./{subFolderWithSeparator}{a.Key}", JsonOptions);
                        imports.Add($"const {escaped} = {condition} ? import({url}) : undefined;");
                        asset.moduleExports = EncodeJavascriptVariableInJson(escaped);
                    }
                    else
                    {
                        imports.Add($"import * as {escaped} from \"./{subFolderWithSeparator}{a.Key}\";");
                        asset.moduleExports = EncodeJavascriptVariableInJson(escaped);
                    }
                }

                return asset;
            }).ToList();

            List<VfsAsset>? MapVfsAssets(Dictionary<string, Dictionary<string, string>>? assets) => assets?.Select(a =>
            {
                string assetName = a.Value.Keys.First();
                var asset = new VfsAsset()
                {
                    virtualPath = a.Key,
                    name = $"../{assetName}",
                    hash = a.Value.Values.First(),
                    cache = GetCacheControl(assetName, resources)
                };

                if (bundlerFriendly)
                {
                    string escaped = EscapeName(string.Concat(asset.name));
                    imports.Add($"import {escaped} from \"./{asset.name}\";");
                    asset.resolvedUrl = EncodeJavascriptVariableInJson(escaped);
                }

                return asset;
            }).ToList();

            config.resources = assets;

            return string.Join(Environment.NewLine, imports);
        }

        private static readonly Version version110 = new Version(11, 0);
        private static string? GetCacheControl(string endpoint, ResourcesData resources) => resources.fingerprinting?.ContainsKey(endpoint) ?? false ? "force-cache" : null;
    }
}
