// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.CommandLine;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Microsoft.WebAssembly.AppHost;

internal sealed class CommonConfiguration
{
    public string AppPath { get; init; }
    public string[] RuntimeArguments => HostProperties.RuntimeArguments ?? Array.Empty<string>();
    public IEnumerable<string> RemainingArgs { get; init; }
    public WasmHost Host { get; init; }
    public HostConfig HostConfig { get; init; }
    public WasmHostProperties HostProperties { get; init; }
    public IEnumerable<string> HostArguments { get; init; }
    public bool Silent { get; private set; } = true;
    public bool UseStaticWebAssets { get; private set; }
    public bool ApplyCopHeaders { get; private set; }
    public string? RuntimeConfigPath { get; private set; }

    private static readonly JsonSerializerOptions s_jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true
    };

    public static JsonSerializerOptions JsonOptions => s_jsonOptions;
    public static CommonConfiguration FromCommandLineArguments(string[] args) => new CommonConfiguration(args);

    private CommonConfiguration(string[] args)
    {
        var hostOption = new Option<string?>("--host", "-h")
        {
            Description = "Host config name"
        };
        var runtimeConfigOption = new Option<string?>("--runtime-config", "-r")
        {
            Description = "runtimeconfig.json path for the app"
        };
        var extraHostArgumentOption = new Option<string[]>("--extra-host-arg")
        {
            Description = "Extra argument to be passed to the host",
            AllowMultipleArgumentsPerToken = false
        };
        var noSilentOption = new Option<bool>("--no-silent")
        {
            Description = "Verbose output from WasmAppHost"
        };
        var useStaticWebAssetsOption = new Option<bool>("--use-staticwebassets")
        {
            Description = "Use static web assets, needed for projects targeting WebAssembly SDK"
        };
        var applyCopHeadersOption = new Option<bool>("--apply-cop-headers")
        {
            Description = "Apply COOP/COEP headers, required for multi-threaded apps"
        };
        var command = new Command("wasm-app-host")
        {
            TreatUnmatchedTokensAsErrors = false
        };
        command.Options.Add(hostOption);
        command.Options.Add(runtimeConfigOption);
        command.Options.Add(extraHostArgumentOption);
        command.Options.Add(noSilentOption);
        command.Options.Add(useStaticWebAssetsOption);
        command.Options.Add(applyCopHeadersOption);

        ParseResult parseResult = command.Parse(args, new ParserConfiguration
        {
            ResponseFileTokenReplacer = null
        });
        if (parseResult.Errors.Count > 0)
            throw new CommandLineException(string.Join(Environment.NewLine, parseResult.Errors.Select(error => error.Message)));

        string? hostArg = parseResult.GetValue(hostOption);
        RuntimeConfigPath = parseResult.GetValue(runtimeConfigOption);
        string[] hostArgs = parseResult.GetValue(extraHostArgumentOption) ?? Array.Empty<string>();
        RemainingArgs = parseResult.UnmatchedTokens;
        Silent = !parseResult.GetValue(noSilentOption);
        UseStaticWebAssets = parseResult.GetValue(useStaticWebAssetsOption);
        ApplyCopHeaders = parseResult.GetValue(applyCopHeadersOption);

        if (string.IsNullOrEmpty(RuntimeConfigPath))
        {
            string[] configs = Directory.EnumerateFiles(Environment.CurrentDirectory, "*.runtimeconfig.json").ToArray();
            if (configs.Length == 0)
                throw new CommandLineException($"Could not find any runtimeconfig.json in {Environment.CurrentDirectory}. Use --runtime-config= to specify the path");

            if (configs.Length > 1)
                throw new CommandLineException($"Found multiple runtimeconfig.json files: {string.Join(", ", configs)}. Use --runtime-config= to specify one");

            RuntimeConfigPath = Path.GetFullPath(configs[0]);
        }

        AppPath = Path.GetDirectoryName(RuntimeConfigPath) ?? ".";

        if (string.IsNullOrEmpty(RuntimeConfigPath) || !File.Exists(RuntimeConfigPath))
            throw new CommandLineException($"Cannot find runtime config at {RuntimeConfigPath}");

        RuntimeConfig? rconfig = JsonSerializer.Deserialize<RuntimeConfig>(
                                                File.ReadAllText(RuntimeConfigPath),
                                                JsonOptions);
        if (rconfig == null)
            throw new CommandLineException($"Failed to deserialize {RuntimeConfigPath}");

        if (rconfig.RuntimeOptions == null)
            throw new CommandLineException($"Failed to deserialize {RuntimeConfigPath} - rconfig.RuntimeOptions");

        WasmHostProperties? hostProperties = rconfig.RuntimeOptions.WasmHostProperties;
        if (hostProperties is null && UseStaticWebAssets)
            hostProperties = new WasmHostProperties();

        if (hostProperties is null)
            throw new CommandLineException($"Could not find any {nameof(RuntimeOptions.WasmHostProperties)} in {RuntimeConfigPath}");

        List<HostConfig>? hostConfigs = hostProperties.HostConfigs;
        if (hostConfigs is null || hostConfigs.Count == 0)
        {
            if (!UseStaticWebAssets)
                throw new CommandLineException($"no perHostConfigs found");

            hostConfigs = [new HostConfig("browser", "browser")];
            hostProperties = hostProperties with { HostConfigs = hostConfigs };
        }
        HostProperties = hostProperties;

        // read only if it wasn't overridden by command line option
        string? desiredConfig = hostArg ?? HostProperties.DefaultConfig;
        HostConfig? foundConfig = hostConfigs
                                    .Where(hc => string.Equals(hc.Name, desiredConfig, StringComparison.InvariantCultureIgnoreCase))
                                    .FirstOrDefault();
        if (foundConfig is null && !string.IsNullOrEmpty(hostArg))
        {
            string validHosts = string.Join(", ", hostConfigs.Select(hc => hc.Name));
            throw new CommandLineException($"Unknown host '{hostArg}'. Valid options: {validHosts}");
        }

        HostConfig = foundConfig ?? hostConfigs.First();
        if (HostConfig == null)
            throw new CommandLineException("no host config found");

        // FIXME: validate hostconfig
        if (!Enum.TryParse(HostConfig.HostString, ignoreCase: true, out WasmHost wasmHost))
            throw new CommandLineException($"Unknown host {HostConfig.HostString} in config named {HostConfig.Name}");
        Host = wasmHost;

        HostArguments = hostArgs.Concat(HostConfig.HostArguments);
    }

    public static void CheckPathOrInAppPath(string appPath, string? path, string argName)
    {
        if (string.IsNullOrEmpty(path))
            throw new CommandLineException($"Missing value for {argName}");

        if (Path.IsPathRooted(path))
        {
            if (!File.Exists(path))
                throw new CommandLineException($"Cannot find {argName}: {path}");
        }
        else
        {
            string fullPath = Path.Combine(appPath, path);
            if (!File.Exists(fullPath))
                throw new CommandLineException($"Cannot find {argName} {path} in app directory {appPath}");
        }
    }
}
