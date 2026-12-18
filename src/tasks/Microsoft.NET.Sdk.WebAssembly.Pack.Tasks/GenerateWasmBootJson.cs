// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using ResourceHashesByNameDictionary = System.Collections.Generic.Dictionary<string, string>;

namespace Microsoft.NET.Sdk.WebAssembly;

public class GenerateWasmBootJson : Task
{
    private static readonly string[] jiterpreterOptions = [
        "jiterpreter-traces-enabled",
        "jiterpreter-interp-entry-enabled",
        "jiterpreter-jit-call-enabled"
    ];

    [Required]
    public string AssemblyPath { get; set; }

    [Required]
    public ITaskItem[] Resources { get; set; }

    [Required]
    public ITaskItem[] Endpoints { get; set; }

    [Required]
    public bool DebugBuild { get; set; }

    public string DebugLevel { get; set; }

    [Required]
    public bool CacheBootResources { get; set; }

    public bool LoadFullICUData { get; set; }

    public bool LoadCustomIcuData { get; set; }

    public string InvariantGlobalization { get; set; }

    public ITaskItem[] ConfigurationFiles { get; set; }

    public bool FilesystemUsageDetected { get; set; }

    public ITaskItem[] EnvVariables { get; set; }

    public ITaskItem[] Extensions { get; set; }

    public string[]? Profilers { get; set; }

    public string? RuntimeConfigJsonPath { get; set; }
    public ITaskItem[] HostConfigurationOptions { get; set; } = Array.Empty<ITaskItem>();

    public string? RuntimeConfigDevJsonPath { get; set; }

    public string Jiterpreter { get; set; }

    public string RuntimeOptions { get; set; }

    [Required]
    public string TargetFrameworkVersion { get; set; }

    public ITaskItem[] ModuleAfterConfigLoaded { get; set; }

    public ITaskItem[] ModuleAfterRuntimeReady { get; set; }

    [Required]
    public string OutputPath { get; set; }

    public ITaskItem[] LazyLoadedAssemblies { get; set; }

    public bool IsPublish { get; set; }

    public bool EnableDeferredR2R { get; set; }

    public bool IsAot { get; set; }  // legacy, only used when targeting net11.0 and earlier

    public bool IsMultiThreaded { get; set; }

    public string? UseMonoRuntime { get; set; }

    public bool FingerprintAssets { get; set; }

    public string? EnableIntegrityCheck { get; set; }

    public string ApplicationEnvironment { get; set; }

    public string MergeWith { get; set; }

    public bool BundlerFriendly { get; set; }

    public bool ExitOnUnhandledError { get; set; }

    public bool AppendElementOnExit { get; set; }

    public bool LogExitCode { get; set; }

    public bool AsyncFlushOnExit { get; set; }

    public bool DevToolsInstrumentation { get; set; }

    public override bool Execute()
    {
        try
        {
            bool targetingNet12OrLater = IsTargeting120OrLater();
            bool isMonoRuntime = string.IsNullOrEmpty(UseMonoRuntime)
                ? !targetingNet12OrLater
                : string.Equals(UseMonoRuntime, "true", StringComparison.OrdinalIgnoreCase);

            if (isMonoRuntime && targetingNet12OrLater)
            {
                Log.LogError("Mono runtime is no longer supported when targeting .NET 12 or later.");
                return false;
            }

            var entryAssemblyName = AssemblyName.GetAssemblyName(AssemblyPath).Name;
            WriteBootConfig(entryAssemblyName, isMonoRuntime);
        }
        catch (Exception ex)
        {
            Log.LogError(ex.ToString());
        }

        return !Log.HasLoggedErrors;
    }

    private void WriteBootConfig(string entryAssemblyName, bool isMonoRuntime)
    {
        if (EnableDeferredR2R && (!IsPublish || isMonoRuntime || IsMultiThreaded || !IsTargeting110OrLater()))
            throw new InvalidOperationException("Deferred ReadyToRun requires publishing a single-threaded CoreCLR browser application targeting .NET 11 or later.");
        var helper = new BootJsonBuilderHelper(Log, DebugLevel, IsMultiThreaded, IsPublish, ParsedTargetFrameworkVersion, isMonoRuntime);

        // ReadyToRun webcil-in-wasm images carry payload/table sizes that the loader needs before
        // instantiation. Record them (keyed by fingerprinted route) so they can be emitted into the
        // boot config, letting the loader stream-instantiate instead of buffering and parsing. The
        // AttachWebcilSizes task attaches these as PayloadSize/TableSize metadata on the resources.
        var webcilSizes = new Dictionary<string, (int tableSize, int payloadSize)>();
        // Routes of composite ReadyToRun owner images, flagged isCompositeImage in the boot config.
        var compositeImages = new HashSet<string>(StringComparer.Ordinal);
        var webcilBundles = new HashSet<string>(StringComparer.Ordinal);

        var result = new BootJsonData
        {
            resources = new ResourcesData(),
        };

        if (!string.IsNullOrEmpty(EnableIntegrityCheck))
        {
            result.disableIntegrityCheck = !bool.Parse(EnableIntegrityCheck);
        }
        else if (!isMonoRuntime && IsTargeting120OrLater())
        {
            result.disableIntegrityCheck = true;
        }

        if (IsTargeting100OrLater())
        {
            result.applicationEnvironment = ApplicationEnvironment;
        }

        if (IsTargeting110OrLater())
        {
            if (ExitOnUnhandledError) result.exitOnUnhandledError = true;
            if (AppendElementOnExit) result.appendElementOnExit = true;
            if (LogExitCode) result.logExitCode = true;
            if (AsyncFlushOnExit) result.asyncFlushOnExit = true;
            if (DevToolsInstrumentation) result.devToolsInstrumentation = true;
        }

        if (IsTargeting80OrLater())
        {
            result.mainAssemblyName = entryAssemblyName;
            result.globalizationMode = GetGlobalizationMode().ToString().ToLowerInvariant();

            if (!IsTargeting100OrLater())
            {
                if (CacheBootResources)
                    result.cacheBootResources = CacheBootResources;
            }
        }
        else
        {
            result.cacheBootResources = CacheBootResources;
            result.config = new();
            result.debugBuild = DebugBuild;
            result.entryAssembly = entryAssemblyName;
            result.icuDataMode = GetGlobalizationMode();
        }

        if (!string.IsNullOrEmpty(RuntimeOptions))
        {
            string[] runtimeOptions = RuntimeOptions.Split(' ');
            result.runtimeOptions = runtimeOptions;
        }

        bool? jiterpreter = helper.ParseOptionalBool(Jiterpreter);
        if (jiterpreter != null)
        {
            var runtimeOptions = result.runtimeOptions?.ToHashSet() ?? new HashSet<string>(3);
            foreach (var jiterpreterOption in jiterpreterOptions)
            {
                if (jiterpreter == true)
                {
                    if (!runtimeOptions.Contains($"--no-{jiterpreterOption}"))
                        runtimeOptions.Add($"--{jiterpreterOption}");
                }
                else
                {
                    if (!runtimeOptions.Contains($"--{jiterpreterOption}"))
                        runtimeOptions.Add($"--no-{jiterpreterOption}");
                }
            }

            result.runtimeOptions = runtimeOptions.ToArray();
        }

        string[] moduleAfterConfigLoadedFullPaths = ModuleAfterConfigLoaded?.Select(s => s.GetMetadata("FullPath")).ToArray() ?? Array.Empty<string>();
        string[] moduleAfterRuntimeReadyFullPaths = ModuleAfterRuntimeReady?.Select(s => s.GetMetadata("FullPath")).ToArray() ?? Array.Empty<string>();

        // Build a two-level dictionary of the form:
        // - assembly:
        //   - UriPath (e.g., "System.Text.Json.dll")
        //     - ContentHash (e.g., "4548fa2e9cf52986")
        // - runtime:
        //   - UriPath (e.g., "dotnet.js")
        //     - ContentHash (e.g., "3448f339acf512448")
        ResourcesData resourceData = (ResourcesData)result.resources;
        if (Resources != null)
        {
            var endpointByAsset = Endpoints.ToDictionary(e => e.GetMetadata("AssetFile"));

            var lazyLoadAssembliesWithoutExtension = (LazyLoadedAssemblies ?? Array.Empty<ITaskItem>()).ToDictionary(l =>
            {
                var extension = Path.GetExtension(l.ItemSpec);
                if (extension == ".dll" || extension == Utils.WebcilInWasmExtension)
                    return Path.GetFileNameWithoutExtension(l.ItemSpec);

                return l.ItemSpec;
            });

            var remainingLazyLoadAssemblies = new List<ITaskItem>(LazyLoadedAssemblies ?? Array.Empty<ITaskItem>());

            if (FingerprintAssets)
                resourceData.fingerprinting = new();

            foreach (var resource in Resources)
            {
                ResourceHashesByNameDictionary resourceList = null;

                string behavior = null;
                var fileName = resource.GetMetadata("FileName");
                var fileExtension = resource.GetMetadata("Extension");
                var assetTraitName = resource.GetMetadata("AssetTraitName");
                var assetTraitValue = resource.GetMetadata("AssetTraitValue");
                var resourceName = Path.GetFileName(resource.GetMetadata("OriginalItemSpec"));
                var resourceEndpoint = endpointByAsset[resource.ItemSpec].ItemSpec;
                var resourceRoute = Path.GetFileName(resourceEndpoint);

                // Store key for the webcil payload/table sizes: satellites share a file name across
                // cultures, so qualify by culture to avoid collisions. It matches how
                // BootJsonBuilderHelper resolves webcilSizes per (culture subfolder, route).
                string webcilCulture = string.Equals("Culture", assetTraitName, StringComparison.OrdinalIgnoreCase) ? assetTraitValue : null;
                string r2rSizeStoreKey = webcilCulture != null ? webcilCulture + "/" + resourceRoute : resourceRoute;

                if (TryGetLazyLoadedAssembly(lazyLoadAssembliesWithoutExtension, resourceName, out var lazyLoad))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as a lazy loaded assembly.", resource.ItemSpec);
                    remainingLazyLoadAssemblies.Remove(lazyLoad);
                    resourceData.lazyAssembly ??= new ResourceHashesByNameDictionary();
                    resourceList = resourceData.lazyAssembly;
                }
                else if (string.Equals("Culture", assetTraitName, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as satellite assembly with culture '{1}'.", resource.ItemSpec, assetTraitValue);
                    resourceData.satelliteResources ??= new Dictionary<string, ResourceHashesByNameDictionary>(StringComparer.OrdinalIgnoreCase);

                    if (!IsTargeting80OrLater())
                        resourceRoute = assetTraitValue + "/" + resourceRoute;

                    if (!resourceData.satelliteResources.TryGetValue(assetTraitValue, out resourceList))
                    {
                        resourceList = new ResourceHashesByNameDictionary();
                        resourceData.satelliteResources.Add(assetTraitValue, resourceList);
                    }
                }
                else if (string.Equals("symbol", assetTraitValue, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    if (TryGetLazyLoadedAssembly(lazyLoadAssembliesWithoutExtension, fileName, out _))
                    {
                        Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as a lazy loaded symbols file.", resource.ItemSpec);
                        resourceData.lazyAssembly ??= new ResourceHashesByNameDictionary();
                        resourceList = resourceData.lazyAssembly;
                    }
                    else
                    {
                        if (IsTargeting90OrLater() && (IsAot || helper.IsCoreAssembly(resourceName)))
                        {
                            Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as core symbols file.", resource.ItemSpec);
                            resourceData.corePdb ??= new ResourceHashesByNameDictionary();
                            resourceList = resourceData.corePdb;
                        }
                        else
                        {
                            Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as symbols file.", resource.ItemSpec);
                            resourceData.pdb ??= new ResourceHashesByNameDictionary();
                            resourceList = resourceData.pdb;
                        }
                    }
                }
                else if (string.Equals("WasmResource", assetTraitName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals("readyToRunComposite", assetTraitValue, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as a composite ReadyToRun image.", resource.ItemSpec);
                    compositeImages.Add(resourceRoute);
                    if (EnableDeferredR2R)
                    {
                        resourceData.r2rAssembly ??= new ResourceHashesByNameDictionary();
                        resourceList = resourceData.r2rAssembly;
                    }
                    else
                    {
                        resourceList = resourceData.coreAssembly;
                    }
                }
                else if (string.Equals("WasmResource", assetTraitName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals("readyToRunAuxiliary", assetTraitValue, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as an auxiliary ReadyToRun module.", resource.ItemSpec);
                    resourceData.r2rAuxiliary ??= new ResourceHashesByNameDictionary();
                    resourceList = resourceData.r2rAuxiliary;
                }
                else if (string.Equals("WasmResource", assetTraitName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals("webcilBundle", assetTraitValue, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    webcilBundles.Add(resourceRoute);
                    resourceList = resourceData.coreAssembly;
                }
                else if (string.Equals("runtime", assetTraitValue, StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    if (IsTargeting90OrLater() && (IsAot || helper.IsCoreAssembly(resourceName)))
                    {
                        Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as core assembly.", resource.ItemSpec);
                        resourceList = resourceData.coreAssembly;
                    }
                    else
                    {
                        Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as an app assembly.", resource.ItemSpec);
                        resourceList = resourceData.assembly;
                    }
                }
                else if (string.Equals(assetTraitName, "WasmResource", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(assetTraitValue, "native", StringComparison.OrdinalIgnoreCase))
                {
                    MapFingerprintedAsset(resourceData, resourceRoute, resourceName);
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as a native application resource.", resource.ItemSpec);

                    if (IsTargeting80OrLater())
                    {
                        resourceList = helper.GetNativeResourceTargetInBootConfig(result, resourceName);
                    }
                    else
                    {
                        if (fileName.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase) && string.Equals(fileExtension, ".wasm", StringComparison.OrdinalIgnoreCase))
                        {
                            behavior = "dotnetwasm";
                        }

                        resourceList = resourceData.runtime ??= new();
                    }
                }
                else if (string.Equals("JSModule", assetTraitName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(assetTraitValue, "JSLibraryModule", StringComparison.OrdinalIgnoreCase))
                {
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as a library initializer resource.", resource.ItemSpec);

                    var targetPath = endpointByAsset[resource.ItemSpec].ItemSpec;
                    Debug.Assert(!string.IsNullOrEmpty(targetPath), "Target path for '{0}' must exist.", resource.ItemSpec);

                    resourceList = resourceData.libraryInitializers ??= new ResourceHashesByNameDictionary();
                    AddResourceToList(resource, resourceList, targetPath);

                    if (IsTargeting80OrLater())
                    {
                        if (moduleAfterConfigLoadedFullPaths.Contains(resource.ItemSpec))
                        {
                            resourceList = resourceData.modulesAfterConfigLoaded ??= new();
                        }
                        else if (moduleAfterRuntimeReadyFullPaths.Contains(resource.ItemSpec))
                        {
                            resourceList = resourceData.modulesAfterRuntimeReady ??= new();
                        }
                        else if (File.Exists(resource.ItemSpec))
                        {
                            string fileContent = File.ReadAllText(resource.ItemSpec);
                            if (fileContent.Contains("onRuntimeConfigLoaded") || fileContent.Contains("beforeStart") || fileContent.Contains("afterStarted"))
                                resourceList = resourceData.modulesAfterConfigLoaded ??= new();
                            else
                                resourceList = resourceData.modulesAfterRuntimeReady ??= new();
                        }
                        else
                        {
                            resourceList = resourceData.modulesAfterConfigLoaded ??= new();
                        }

                        string newTargetPath = "../" + targetPath;
                        AddResourceToList(resource, resourceList, newTargetPath);
                    }

                    continue;
                }
                else if (string.Equals("WasmResource", assetTraitName, StringComparison.OrdinalIgnoreCase) &&
                            assetTraitValue.StartsWith("extension:", StringComparison.OrdinalIgnoreCase))
                {
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as an extension resource '{1}'.", resource.ItemSpec, assetTraitValue);
                    var extensionName = assetTraitValue.Substring("extension:".Length);
                    resourceData.extensions ??= new();
                    if (!resourceData.extensions.TryGetValue(extensionName, out resourceList))
                    {
                        resourceList = new();
                        resourceData.extensions[extensionName] = resourceList;
                    }
                    var targetPath = endpointByAsset[resource.ItemSpec].ItemSpec;
                    Debug.Assert(!string.IsNullOrEmpty(targetPath), "Target path for '{0}' must exist.", resource.ItemSpec);
                    AddResourceToList(resource, resourceList, targetPath);
                    continue;
                }
                else if (string.Equals("WasmResource", assetTraitName, StringComparison.OrdinalIgnoreCase) && assetTraitValue.StartsWith("vfs:", StringComparison.OrdinalIgnoreCase))
                {
                    Log.LogMessage(MessageImportance.Low, "Candidate '{0}' is defined as VFS resource '{1}'.", resource.ItemSpec, assetTraitValue);

                    var targetPath = assetTraitValue.Substring("vfs:".Length).Replace("\\", "/");

                    resourceData.vfs ??= [];
                    resourceData.vfs[targetPath] = [];
                    AddResourceToList(resource, resourceData.vfs[targetPath], resourceEndpoint.Replace("\\", "/"));
                }
                else
                {
                    Log.LogMessage(MessageImportance.Low, "Skipping resource '{0}' since it doesn't belong to a defined category.", resource.ItemSpec);
                    // This should include items such as XML doc files, which do not need to be recorded in the manifest.
                    continue;
                }

                if (resourceList != null)
                {
                    AddResourceToList(resource, resourceList, resourceRoute);

                    // Webcil-in-wasm assemblies (startup, lazy, satellite) carry payload/table sizes
                    // so the runtime loader can instantiate without parsing the wasm. payloadSize is
                    // emitted for every webcil; tableSize only for R2R. Identify them by the produced
                    // ".wasm" extension, excluding native wasm (dotnet.native.wasm) which is handled
                    // separately and is not a webcil module, and auxiliary ReadyToRun modules, which hold only
                    // code. The AttachWebcilSizes task has already
                    // read the sizes off disk and attached them as PayloadSize/TableSize metadata.
                    bool isWebcilInWasmAssembly = IsTargeting110OrLater()
                        && string.Equals(fileExtension, ".wasm", StringComparison.OrdinalIgnoreCase)
                        && !(string.Equals(assetTraitName, "WasmResource", StringComparison.OrdinalIgnoreCase)
                             && (string.Equals(assetTraitValue, "native", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(assetTraitValue, "readyToRunAuxiliary", StringComparison.OrdinalIgnoreCase)));

                    if (isWebcilInWasmAssembly)
                    {
                        if (!int.TryParse(resource.GetMetadata("PayloadSize"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ps) || ps <= 0)
                        {
                            Log.LogError($"Webcil asset '{resourceName}' is missing the PayloadSize metadata produced by AttachWebcilSizes; the runtime loader requires payloadSize for every webcil-in-wasm assembly.");
                            continue;
                        }

                        int.TryParse(resource.GetMetadata("TableSize"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ts);
                        webcilSizes[r2rSizeStoreKey] = (ts, ps);
                    }
                }

                if (!string.IsNullOrEmpty(behavior))
                {
                    resourceData.runtimeAssets ??= new Dictionary<string, AdditionalAsset>();
                    AddToAdditionalResources(resource, resourceData.runtimeAssets, resourceRoute, behavior);
                }
            }

            if (remainingLazyLoadAssemblies.Count > 0)
            {
                const string message = "Unable to find '{0}' to be lazy loaded later. Confirm that project or " +
                    "package references are included and the reference is used in the project.";

                Log.LogError(
                    subcategory: null,
                    errorCode: "BLAZORSDK1001",
                    helpKeyword: null,
                    file: null,
                    lineNumber: 0,
                    columnNumber: 0,
                    endLineNumber: 0,
                    endColumnNumber: 0,
                    message: message,
                    string.Join(";", remainingLazyLoadAssemblies.Select(a => a.ItemSpec)));

                return;
            }
        }

        if (IsTargeting80OrLater())
        {
            result.debugLevel = helper.GetDebugLevel(resourceData.pdb?.Count > 0);
        }

        if (ConfigurationFiles != null)
        {
            foreach (var configFile in ConfigurationFiles)
            {
                string configUrl = Path.GetFileName(configFile.ItemSpec);
                if (IsTargeting80OrLater())
                {
                    result.appsettings ??= new();

                    configUrl = "../" + configUrl;
                    result.appsettings.Add(configUrl);
                }
                else
                {
                    result.config.Add(configUrl);
                }
            }
        }

        if (EnvVariables != null && EnvVariables.Length > 0)
        {
            result.environmentVariables = new Dictionary<string, string>();
            foreach (var env in EnvVariables)
            {
                string name = env.ItemSpec;
                result.environmentVariables[name] = env.GetMetadata("Value");
            }
        }

        if (Extensions != null && Extensions.Length > 0)
        {
            result.extensions = new Dictionary<string, Dictionary<string, object>>();
            foreach (var configExtension in Extensions)
            {
                var key = configExtension.GetMetadata("key");
                using var fs = File.OpenRead(configExtension.ItemSpec);
                var config = JsonSerializer.Deserialize<Dictionary<string, object>>(fs, BootJsonBuilderHelper.JsonOptions);
                result.extensions[key] = config;
            }
        }

        result.runtimeConfig = ReadRuntimeConfigFiles(RuntimeConfigJsonPath, IsPublish ? null : RuntimeConfigDevJsonPath);
        // Publish can change host options after the build runtimeconfig was written.
        if (HostConfigurationOptions.Length > 0 && result.runtimeConfig is not null)
        {
            result.runtimeConfig.runtimeOptions ??= new RuntimeOptionsData();
            var properties = result.runtimeConfig.runtimeOptions.configProperties ??= new Dictionary<string, object>();
            foreach (var option in HostConfigurationOptions)
            {
                string value = option.GetMetadata("Value");
                properties[option.ItemSpec] = bool.TryParse(value, out bool boolValue) ? boolValue : int.TryParse(value, out int intValue) ? (object)intValue : value;
            }
        }

        Profilers ??= Array.Empty<string>();
        var browserProfiler = Profilers.FirstOrDefault(p => p.StartsWith("browser:"));
        if (browserProfiler != null)
        {
            result.environmentVariables ??= new();
            result.environmentVariables["DOTNET_WasmPerformanceInstrumentation"] = browserProfiler.Substring("browser:".Length);
        }

        helper.ComputeResourcesHash(result);

        string? imports = null;
        if (IsTargeting100OrLater())
            imports = helper.TransformResourcesToAssets(result, BundlerFriendly, webcilSizes, compositeImages, webcilBundles, !isMonoRuntime && IsTargeting120OrLater(), FilesystemUsageDetected);

        if (EnableDeferredR2R && compositeImages.Count != 1)
            throw new InvalidOperationException("Deferred ReadyToRun requires exactly one composite image.");

        helper.WriteConfigToFile(result, OutputPath, mergeWith: MergeWith, imports: imports);

        void AddResourceToList(ITaskItem resource, ResourceHashesByNameDictionary resourceList, string resourceKey)
        {
            if (!resourceList.ContainsKey(resourceKey))
            {
                Log.LogMessage(MessageImportance.Low, "Added resource '{0}' with key '{1}' to the manifest.", resource.ItemSpec, resourceKey);
                resourceList.Add(resourceKey, $"sha256-{resource.GetMetadata("Integrity")}");
            }
        }
    }

    private void MapFingerprintedAsset(ResourcesData resources, string resourceRoute, string resourceName)
    {
        if (!FingerprintAssets || !IsTargeting90OrLater())
            return;

        resources.fingerprinting[resourceRoute] = resourceName;
    }

    private GlobalizationMode GetGlobalizationMode()
    {
        if (string.Equals(InvariantGlobalization, "true", StringComparison.OrdinalIgnoreCase))
            return GlobalizationMode.Invariant;
        else if (LoadFullICUData)
            return GlobalizationMode.All;
        else if (LoadCustomIcuData)
            return GlobalizationMode.Custom;

        return GlobalizationMode.Sharded;
    }

    private void AddToAdditionalResources(ITaskItem resource, Dictionary<string, AdditionalAsset> additionalResources, string resourceName, string behavior)
    {
        if (!additionalResources.ContainsKey(resourceName))
        {
            Log.LogMessage(MessageImportance.Low, "Added resource '{0}' to the list of additional assets in the manifest.", resource.ItemSpec);
            additionalResources.Add(resourceName, new AdditionalAsset
            {
                hash = $"sha256-{resource.GetMetadata("FileHash")}",
                behavior = behavior
            });
        }
    }

    private static bool TryGetLazyLoadedAssembly(Dictionary<string, ITaskItem> lazyLoadAssembliesNoExtension, string fileName, out ITaskItem lazyLoadedAssembly)
    {
        var extension = Path.GetExtension(fileName);
        if (extension == ".dll" || extension == Utils.WebcilInWasmExtension)
            fileName = Path.GetFileNameWithoutExtension(fileName);

        return lazyLoadAssembliesNoExtension.TryGetValue(fileName, out lazyLoadedAssembly);
    }

    private static readonly Version version80 = new Version(8, 0);
    private static readonly Version version90 = new Version(9, 0);
    private static readonly Version version100 = new Version(10, 0);
    private static readonly Version version110 = new Version(11, 0);
    private static readonly Version version120 = new Version(12, 0);

    private Version? parsedTargetFrameworkVersion;
    private Version ParsedTargetFrameworkVersion
    {
        get
        {
            if (parsedTargetFrameworkVersion == null)
            {
                string tfv = TargetFrameworkVersion;
#if NET
                if (tfv.StartsWith('v'))
#else
                if (tfv.StartsWith("v", StringComparison.Ordinal))
#endif
                    tfv = tfv.Substring(1);

                parsedTargetFrameworkVersion = Version.Parse(tfv);
            }

            return parsedTargetFrameworkVersion;
        }
    }

    private bool IsTargeting80OrLater() => ParsedTargetFrameworkVersion >= version80;
    private bool IsTargeting90OrLater() => ParsedTargetFrameworkVersion >= version90;
    private bool IsTargeting100OrLater() => ParsedTargetFrameworkVersion >= version100;
    private bool IsTargeting110OrLater() => ParsedTargetFrameworkVersion >= version110;
    private bool IsTargeting120OrLater() => ParsedTargetFrameworkVersion >= version120;

    /// <summary>
    /// Reads the main runtimeconfig.json and merges <c>configProperties</c> from the companion
    /// runtimeconfig.dev.json (when it exists) into the result. Dev config values take precedence.
    /// </summary>
    internal static RuntimeConfigData? ReadRuntimeConfigFiles(string? mainConfigPath, string? devConfigPath)
    {
        if (!File.Exists(mainConfigPath))
            return null;

        using var fs = File.OpenRead(mainConfigPath);
        var runtimeConfig = JsonSerializer.Deserialize<RuntimeConfigData>(fs, BootJsonBuilderHelper.JsonOptions);

        if (File.Exists(devConfigPath))
        {
            // Merge overrides from runtimeconfig.dev.json (e.g. Hot Reload switches set by the SDK in debug builds).
            using var devFs = File.OpenRead(devConfigPath);
            var devRuntimeConfig = JsonSerializer.Deserialize<RuntimeConfigData>(devFs, BootJsonBuilderHelper.JsonOptions);
            if (devRuntimeConfig?.runtimeOptions?.configProperties is { } devProps && devProps.Count > 0)
            {
                runtimeConfig ??= new RuntimeConfigData();
                runtimeConfig.runtimeOptions ??= new RuntimeOptionsData();
                runtimeConfig.runtimeOptions.configProperties ??= new Dictionary<string, object>();
                foreach (var kvp in devProps)
                {
                    runtimeConfig.runtimeOptions.configProperties[kvp.Key] = kvp.Value;
                }
            }
        }

        return runtimeConfig;
    }
}
