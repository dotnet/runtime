// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SuperPmi.Driver;

/// <summary>
/// A SuperPMI collection: collect .mc files by running a command / PMI / crossgen2 / ilc with the collector shim,
/// merge them into a thin unique MCH ("mcs -merge -recursive -dedup -thin"), optionally clean it of contexts that
/// fail to replay ("mcs -strip"), create its TOC ("mcs -toc"), and verify that it replays cleanly.
/// </summary>
internal sealed class SuperPmiCollect
{
    private readonly SuperPmiSettings _s;
    private readonly string _coreRoot;
    private readonly string _collectionShimName;
    private readonly string _collectionShimPath;
    private readonly string _jitPath;
    private readonly string _superpmiPath;
    private readonly string _mcsPath;
    private readonly string? _pmiLocation;
    private readonly string? _corerun;
    private readonly string _finalMchFile;
    private readonly string _tocFile;

    private string _tempLocation = "";
    private string _baseFailMclFile = "";
    private string _baseMchFile = "";
    private string _superpmiJitPath = "";

    public SuperPmiCollect(SuperPmiSettings s)
    {
        _s = s;
        _coreRoot = s.CoreRoot!;
        (_collectionShimName, string corerunToolName) = s.HostOs switch
        {
            "osx" => ("libsuperpmi-shim-collector.dylib", "corerun"),
            "linux" => ("libsuperpmi-shim-collector.so", "corerun"),
            "windows" => ("superpmi-shim-collector.dll", "corerun.exe"),
            _ => throw new SpmiException("Unsupported OS."),
        };

        _collectionShimPath = Path.Combine(_coreRoot, _collectionShimName);
        _jitPath = Path.Combine(_coreRoot, SuperPmiTools.GetJitName(s));
        _superpmiPath = SuperPmiTools.DetermineSuperPmiToolPath(s);
        _mcsPath = SuperPmiTools.DetermineMcsToolPath(s);

        if (s.Pmi)
        {
            _pmiLocation = SuperPmiTools.DeterminePmiLocation(s);
        }

        if (s.Pmi || s.Crossgen2)
        {
            _corerun = Path.Combine(_coreRoot, corerunToolName);
        }

        if ((s.Pmi || s.Crossgen2) && (s.TieredCompilation || s.TieredPgo))
        {
            throw new SpmiException("Tiering options have no effect for pmi or crossgen2 collections.");
        }

        if (s.NativeAot && (s.TieredCompilation || s.TieredPgo))
        {
            throw new SpmiException("Tiering options have no effect for nativeaot collections.");
        }

        if (s.TieredCompilation && s.TieredPgo)
        {
            throw new SpmiException("Pass only one tiering option.");
        }

        if (s.OutputMchPath is not null)
        {
            _finalMchFile = Path.GetFullPath(s.OutputMchPath);
            Directory.CreateDirectory(Path.GetDirectoryName(_finalMchFile)!);
        }
        else
        {
            // The current directory (before any temp directory is entered).
            string defaultMchLocation = Path.GetFullPath(Environment.CurrentDirectory);
            _finalMchFile = FileUtil.CreateUniqueFileName(defaultMchLocation, $"{s.HostOs}.{s.Arch}.{s.BuildType}", "mch");
        }

        _tocFile = $"{_finalMchFile}.mct";
    }

    public bool Collect()
    {
        // MCH files are big, so the intermediate ones are deleted as soon as they aren't needed (unless --skip_cleanup).
        bool passed = false;
        try
        {
            using TempDir temp = new(_s.TempDir, _s.SkipCleanup, changeDirectory: false);
            _tempLocation = temp.Path;
            _baseFailMclFile = Path.Combine(_tempLocation, "basefail.mcl");
            _baseMchFile = Path.Combine(_tempLocation, "base.mch");

            _superpmiJitPath = _jitPath;
            if (_s.Crossgen2 || _s.NativeAot)
            {
                // SuperPMI and crossgen2 have issues using the same JIT binary, so SuperPMI uses a copy (if possible).
                string jitName = Path.GetFileName(_jitPath);
                string copyPath = Path.Combine(_tempLocation, Path.GetFileNameWithoutExtension(jitName) + "_superpmi" + Path.GetExtension(jitName));
                try
                {
                    File.Copy(_jitPath, copyPath, overwrite: true);
                    _superpmiJitPath = copyPath;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }

            Log.Info($"SuperPMI JIT Path: {_superpmiJitPath}");

            // The steps can be skipped to continue a collection in progress in -temp_dir.
            if (!_s.SkipCollectionStep)
            {
                CollectMcFiles();
            }

            if (!_s.SkipMergeStep)
            {
                if (!_s.MergeMchFiles)
                {
                    MergeMcFiles();
                }
                else
                {
                    MergeMchFiles();
                }
            }

            if (_s.Clean)
            {
                CreateCleanMchFile();
            }
            else
            {
                CopyToFinalMchFile();
            }

            if (!_s.SkipTocStep)
            {
                CreateToc();
            }

            // There's no point verifying unless the clean step ran.
            if (_s.Clean)
            {
                VerifyFinalMch();
            }

            if (_s.Ci)
            {
                ProcessForCi();
            }

            passed = true;
        }
        catch (Exception e)
        {
            Log.Critical(e.Message);
        }

        if (passed)
        {
            Log.Info($"Generated MCH file: {_finalMchFile}");
        }

        return passed;
    }

    private void CollectMcFiles()
    {
        if (!_s.SkipCollectMcFiles)
        {
            if (!Directory.Exists(_tempLocation))
            {
                throw new SpmiException($"Temp directory {_tempLocation} doesn't exist");
            }

            // crossgen2 and ilc get the DOTNET variables as JIT options (--codegenopt) instead.
            Dictionary<string, string> rootEnv = new()
            {
                ["SuperPMIShimLogPath"] = _tempLocation,
                ["SuperPMIShimPath"] = _superpmiJitPath,
            };

            Dictionary<string, string> dotnetEnv = new() { ["EnableExtraSuperPmiQueries"] = "1" };
            if (_s.TieredCompilation)
            {
                dotnetEnv["TieredCompilation"] = "1";
            }
            else if (_s.TieredPgo)
            {
                dotnetEnv["TieredCompilation"] = "1";
                dotnetEnv["TieredPGO"] = "1";
            }
            else
            {
                dotnetEnv["TieredCompilation"] = "0";
            }

            if (_s.JitOptRepeatAll)
            {
                dotnetEnv["JitOptRepeat"] = "*";
            }

            if (_s.DisableR2r)
            {
                dotnetEnv["ReadyToRun"] = "0";
            }

            Log.Debug("Starting collection.");
            Log.Debug("");

            Dictionary<string, string?> CreateAndReportEnv(Dictionary<string, string> root, Dictionary<string, string>? dotnet = null)
            {
                Dictionary<string, string?> env = [];
                foreach ((string name, string value) in root)
                {
                    env[name] = value;
                    SuperPmiTools.LogEnvironmentVariable(LogLevel.Debug, _s, name, value);
                }

                foreach ((string name, string value) in dotnet ?? [])
                {
                    env["DOTNET_" + name] = value;
                    SuperPmiTools.LogEnvironmentVariable(LogLevel.Debug, _s, "DOTNET_" + name, value);
                }

                return env;
            }

            // The assemblies (or ilc.rsp files) to compile, without those matching -exclude (case-insensitively).
            List<string> assemblies = [];
            List<string> ilcRsps = [];
            if (_s.Pmi || _s.Crossgen2 || _s.NativeAot)
            {
                bool FilterFile(string file)
                {
                    string[] extensions;
                    if (_s.NativeAot)
                    {
                        extensions = [".ilc.rsp"];
                    }
                    else if (Path.GetDirectoryName(file.ToLowerInvariant())!.EndsWith("aotsdk", StringComparison.Ordinal))
                    {
                        // The 'aotsdk' assemblies are only for nativeaot.
                        return false;
                    }
                    else
                    {
                        extensions = [".dll", ".exe"];
                    }

                    return extensions.Any(extension => file.EndsWith(extension, StringComparison.Ordinal))
                        && !_s.Exclude.Any(e => file.Contains(e, StringComparison.OrdinalIgnoreCase));
                }

                if (_s.NativeAot)
                {
                    ilcRsps = [.. _s.IlcRsps.SelectMany(item => FileUtil.GetFilesFromPath(item, FilterFile))];
                    LogInputs(ilcRsps, "No 'ilc.rsp' files found using `-ilc_rsps` and `-exclude` arguments!", "Using ilc_rsps:");
                }
                else
                {
                    assemblies = [.. _s.Assemblies.SelectMany(item => FileUtil.GetFilesFromPath(item, FilterFile))];
                    LogInputs(assemblies, "No assemblies found using `-assemblies` and `-exclude` arguments!", "Using assemblies:");
                }
            }

            if (_s.CollectionCommand is not null)
            {
                Log.Debug("Starting collection using command");
                DateTime beginTime = DateTime.Now;

                // Debug/Checked runtimes prefer JitPath; Release ones need the shim copied next to coreclr for JitName.
                Dictionary<string, string> collectionDotnetEnv = new(dotnetEnv)
                {
                    ["JitPath"] = _collectionShimPath,
                    ["JitName"] = _collectionShimName,
                };
                Dictionary<string, string?> env = CreateAndReportEnv(rootEnv, collectionDotnetEnv);

                Log.Info("Collecting using command:");
                Log.Info($"  {_s.CollectionCommand} {string.Join(" ", _s.CollectionArgs)}");

                (_, string output) = ProcessRunner.RunMerged([_s.CollectionCommand, .. _s.CollectionArgs], null, env);
                foreach (string line in Py.SplitLines(output))
                {
                    Log.Debug(line);
                }

                Log.Debug($"Done. Elapsed time: {SuperPmiMain.FormatElapsed(DateTime.Now - beginTime)}");
            }

            if (_s.Pmi)
            {
                Log.Debug("Starting collection using PMI");

                Dictionary<string, string> pmiDotnetEnv = new(dotnetEnv)
                {
                    ["JitPath"] = _collectionShimPath,
                    ["JitName"] = _collectionShimName,
                };
                Dictionary<string, string> pmiRootEnv = new(rootEnv);
                if (_s.PmiPath is not null)
                {
                    pmiRootEnv["PMIPATH"] = string.Join(";", _s.PmiPath);
                }

                Dictionary<string, string?> env = CreateAndReportEnv(pmiRootEnv, pmiDotnetEnv);
                ProcessRunner.RunToCompletion(assemblies, Environment.ProcessorCount, (prefix, assembly) =>
                    RunCompilerAsync(prefix, [_corerun!, _pmiLocation!, "DRIVEALL", assembly], FileUtil.MakeSafeFilename("pmi_" + assembly + "_"), env), verbose: true);
            }

            if (_s.Crossgen2)
            {
                Log.Debug("Starting collection using crossgen2");
                Dictionary<string, string?> env = CreateAndReportEnv(rootEnv);

                // crossgen2's own parallelism causes sharing violations on the MC file, so it runs with --parallelism:1
                // and there is per-assembly parallelism here instead. Composite mode compiles all the assemblies in one
                // version bubble, trading that parallelism for cross-assembly coverage.
                List<List<string>> workItems;
                if (_s.Crossgen2Composite)
                {
                    // crossgen2 throws on the first duplicate simple name among composite inputs (and partitions keep
                    // their directory structure precisely because some collections have duplicate file names).
                    List<IGrouping<string, string>> duplicates = [.. assemblies.GroupBy(Assemblies.GetSimpleName).Where(group => group.Count() > 1)];
                    if (duplicates.Count > 0)
                    {
                        foreach (IGrouping<string, string> duplicate in duplicates)
                        {
                            Log.Error($"Duplicate assembly simple name '{duplicate.Key}':");
                            foreach (string path in duplicate)
                            {
                                Log.Error($"  {path}");
                            }
                        }

                        throw new SpmiException($"Composite crossgen2 collection requires unique assembly simple names; found {duplicates.Count} duplicate(s)");
                    }

                    workItems = [assemblies];
                }
                else
                {
                    workItems = [.. assemblies.Select(assembly => new List<string> { assembly })];
                }

                ProcessRunner.RunToCompletion(workItems, Environment.ProcessorCount, (prefix, inputs) => RunCrossgen2Async(prefix, inputs, dotnetEnv, env), verbose: true);
            }

            if (_s.NativeAot)
            {
                Log.Debug("Starting collection using nativeaot");
                Dictionary<string, string?> env = CreateAndReportEnv(rootEnv);
                List<string> rsps = [.. ilcRsps.Where(rsp => rsp.EndsWith(".ilc.rsp", StringComparison.Ordinal))];
                ProcessRunner.RunToCompletion(rsps, Environment.ProcessorCount, (prefix, rsp) => RunNativeAotAsync(prefix, rsp, dotnetEnv, env), verbose: true);
            }
        }

        if (!Directory.EnumerateFiles(_tempLocation).Any(item => item.EndsWith(".mc", StringComparison.Ordinal)))
        {
            throw new SpmiException("No .mc files generated.");
        }
    }

    private static void LogInputs(List<string> inputs, string noneMessage, string header)
    {
        if (inputs.Count == 0)
        {
            Log.Error(noneMessage);
            return;
        }

        Log.Debug(header);
        foreach (string item in inputs)
        {
            Log.Debug($"  {item}");
        }

        Log.Debug("");
    }

    /// <summary>Removes the output of a previous run; false (with a warning) if it is in use.</summary>
    private static bool TryDeleteOutput(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch (IOException e)
        {
            Log.Warning($"Skipping file {path}. Got error: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Runs one compilation, saving its stdout and stderr in unique files in the temp directory (kept only if non-empty),
    /// and logging them (stdout only on failure).
    /// </summary>
    private async Task RunCompilerAsync(string printPrefix, List<string> command, string rootOutputFileName, Dictionary<string, string?> env)
    {
        string commandString = string.Join(" ", command);
        Log.Debug($"{printPrefix}{commandString}");
        DateTime beginTime = DateTime.Now;

        CommandResult result = await ProcessRunner.RunCapturedAsync(command, null, env).ConfigureAwait(false);
        string stdoutPath = WriteOutputFile(rootOutputFileName, ".stdout", result.Stdout);
        string stderrPath = WriteOutputFile(rootOutputFileName, ".stderr", result.Stderr);
        if (result.ExitCode != 0)
        {
            Log.Debug($"'{commandString}': Error return code: {result.ExitCode}");
            Log.WriteFile(stdoutPath);
        }

        Log.WriteFile(stderrPath);
        Log.Debug($"{printPrefix}Done. Elapsed time: {SuperPmiMain.FormatElapsed(DateTime.Now - beginTime)}");
    }

    /// <summary>Writes non-empty output to a new uniquely named file (like tempfile.mkstemp) and returns its path.</summary>
    private string WriteOutputFile(string prefix, string suffix, string contents)
    {
        string path = CreateUniqueTempFile(prefix, suffix);
        if (contents.Length == 0)
        {
            File.Delete(path);
        }
        else
        {
            File.WriteAllText(path, contents);
        }

        return path;
    }

    private string CreateUniqueTempFile(string prefix, string suffix)
    {
        while (true)
        {
            string path = Path.Combine(_tempLocation, prefix + Path.GetRandomFileName().Replace(".", "", StringComparison.Ordinal) + suffix);
            try
            {
                using (new FileStream(path, FileMode.CreateNew))
                {
                }

                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
            }
        }
    }

    private async Task RunCrossgen2Async(string printPrefix, List<string> inputAssemblies, Dictionary<string, string> dotnetEnv, Dictionary<string, string?> env)
    {
        // Non-composite: one assembly in its own version bubble. Composite: the inputs root the compilation, and the
        // rest of the references are unrooted (-u) inputs in the same version bubble.
        bool isComposite = _s.Crossgen2Composite;
        string outputTag = isComposite ? "composite" : inputAssemblies[0];
        string outputAssembly = Path.Combine(_tempLocation, FileUtil.MakeSafeFilename("crossgen2_" + outputTag) + ".out.dll");
        if (!TryDeleteOutput(outputAssembly))
        {
            return;
        }

        string rootOutputFileName = FileUtil.MakeSafeFilename("crossgen2_" + outputTag + "_");

        // A response file avoids the command line length limit; each line is one token.
        string referenceDirectory = _s.Crossgen2ReferenceDirectory ?? _coreRoot;
        List<string>? referenceAssemblies = isComposite ? GetCrossgen2ReferenceAssemblies(referenceDirectory) : null;
        List<string> rspLines = Assemblies.Crossgen2CollectionArgs(inputAssemblies, referenceDirectory, referenceAssemblies, _s.Crossgen2ReferenceDirectory is not null);
        rspLines.Add("-o:" + outputAssembly);
        rspLines.Add("--parallelism:1");
        rspLines.Add("--jitpath:" + Path.Combine(_coreRoot, _collectionShimName));
        if (_s.TargetArch != _s.Arch || _s.TargetOs != _s.HostOs)
        {
            rspLines.Add("--targetarch:" + _s.TargetArch);
            rspLines.Add("--targetos:" + _s.TargetOs);
        }

        if (_s.TargetArch == "wasm")
        {
            rspLines.Add("--obj-format:wasm");
        }

        rspLines.AddRange(dotnetEnv.Select(pair => "--codegenopt:" + pair.Key + "=" + pair.Value));

        string rspPath = CreateUniqueTempFile(rootOutputFileName, ".rsp");
        File.WriteAllText(rspPath, string.Concat(rspLines.Select(line => line + "\n")));
        Log.WriteFile(rspPath);

        await RunCompilerAsync(printPrefix, [_s.Crossgen2ToolPath!, "@" + rspPath], rootOutputFileName, env).ConfigureAwait(false);

        if (!_s.SkipCleanup)
        {
            File.Delete(rspPath);
        }
    }

    /// <summary>The managed .dll/.exe files in the crossgen2 reference directory (the composite inputs).</summary>
    private static List<string> GetCrossgen2ReferenceAssemblies(string referenceDirectory)
    {
        List<string> assemblies = [.. Directory.EnumerateFiles(referenceDirectory, "*.dll").Concat(Directory.EnumerateFiles(referenceDirectory, "*.exe"))
            .Order(StringComparer.Ordinal)
            .Where(Assemblies.IsManagedAssembly)];
        if (assemblies.Count == 0)
        {
            throw new SpmiException("No managed assemblies found in crossgen2 reference directory: " + referenceDirectory);
        }

        return assemblies;
    }

    private async Task RunNativeAotAsync(string printPrefix, string originalRspPath, Dictionary<string, string> dotnetEnv, Dictionary<string, string?> env)
    {
        if (!originalRspPath.EndsWith(".ilc.rsp", StringComparison.Ordinal))
        {
            throw new SpmiException($"Expected a '.ilc.rsp' file for nativeaot, but got {originalRspPath}");
        }

        // The .ilc.rsp has the knobs of a customer scenario, but its paths may not exist anymore, so a copy is
        // rewritten with new references, input and output, and with the test's files found next to the .ilc.rsp.
        List<string> rspContents = [.. File.ReadAllLines(originalRspPath)];
        string originalInputPath = rspContents.LastOrDefault(line => line.Length != 0 && !line.StartsWith('-')) ?? "";
        if (originalInputPath.Length == 0)
        {
            throw new SpmiException($"Unable to find input file in {originalRspPath}");
        }

        string inputFileName = Path.GetFileName(originalInputPath);

        // The ilc.rsp files are in the tests' 'native' directories, e.g. 'ComWrappers/ComWrappers/native/ComWrappers.ilc.rsp',
        // and the input assemblies are in the directory above.
        string testNativeDirectory = Path.GetFullPath(Path.Combine(originalRspPath, ".."));
        string testOutputDirectory = Path.Combine(testNativeDirectory, "..");
        string testDirectory = Path.Combine(testOutputDirectory, "..");
        string testInputPath = Path.Combine(testOutputDirectory, inputFileName);

        string MapArgument(string line)
        {
            foreach ((string prefix, string directory) in new[] { ("--exportsfile:", testNativeDirectory), ("--sourcelink:", testNativeDirectory), ("--descriptor:", testDirectory), ("--substitution:", testDirectory) })
            {
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return prefix + Path.Combine(directory, Path.GetFileName(line[prefix.Length..]));
                }
            }

            return line;
        }

        List<string> rspLines = [.. rspContents
            .Where(line => line.StartsWith('-') && !line.StartsWith("-r:", StringComparison.Ordinal) && !line.StartsWith("-o:", StringComparison.Ordinal) && !line.StartsWith("--directpinvokelist:", StringComparison.Ordinal))
            .Select(MapArgument)];

        string outputName = Path.GetFileNameWithoutExtension(inputFileName);
        bool isWindows = _s.HostOs.Equals("windows", StringComparison.OrdinalIgnoreCase);
        string outputAssembly = Path.Combine(_tempLocation, FileUtil.MakeSafeFilename("nativeaot_" + outputName) + (isWindows ? ".out.obj" : ".out.a"));
        if (!TryDeleteOutput(outputAssembly))
        {
            return;
        }

        string rootOutputFileName = FileUtil.MakeSafeFilename("nativeaot_" + outputName + "_");

        rspLines.Add(testInputPath);
        if (isWindows)
        {
            rspLines.Add("--directpinvokelist:" + Path.Combine(_coreRoot, "build", "WindowsAPIs.txt"));
        }

        rspLines.Add("-o:" + outputAssembly);
        rspLines.Add("-r:" + Path.Combine(_s.NativeAotAotsdkPath!, "System.*.dll"));
        rspLines.Add("-r:" + Path.Combine(_coreRoot, "System.*.dll"));
        rspLines.Add("-r:" + Path.Combine(_coreRoot, "Microsoft.*.dll"));
        rspLines.Add("-r:" + Path.Combine(_coreRoot, "mscorlib.dll"));
        rspLines.Add("-r:" + Path.Combine(_coreRoot, "netstandard.dll"));
        rspLines.Add("--jitpath:" + Path.Combine(_coreRoot, _collectionShimName));
        rspLines.AddRange(dotnetEnv.Select(pair => "--codegenopt:" + pair.Key + "=" + pair.Value));

        string rspPath = Path.Combine(_tempLocation, FileUtil.MakeSafeFilename("nativeaot_" + originalRspPath) + ".rsp");
        File.WriteAllText(rspPath, string.Concat(rspLines.Select(line => line + "\n")));
        Log.WriteFile(rspPath);

        await RunCompilerAsync(printPrefix, [_s.NativeAotToolPath!, "@" + rspPath], rootOutputFileName, env).ConfigureAwait(false);

        if (!_s.SkipCleanup)
        {
            File.Delete(rspPath);
        }
    }

    private List<string> McFiles() => [.. Directory.EnumerateFiles(_tempLocation).Where(item => item.EndsWith(".mc", StringComparison.Ordinal))];

    /// <summary>mcs -merge &lt;base.mch&gt; &lt;temp&gt;/*.mc -recursive -dedup -thin</summary>
    private void MergeMcFiles()
    {
        Log.Info("Merging MC files");
        ProcessRunner.RunAndLog([_mcsPath, "-merge", _baseMchFile, Path.Combine(_tempLocation, "*.mc"), "-recursive", "-dedup", "-thin"]);
        if (!File.Exists(_baseMchFile))
        {
            throw new SpmiException($"MCH file failed to be generated at: {_baseMchFile}");
        }

        if (!_s.SkipCleanup)
        {
            foreach (string item in McFiles())
            {
                File.Delete(item);
            }
        }
    }

    /// <summary>mcs -concat &lt;base.mch&gt; &lt;mch file&gt;, for each of the -mch_files (--merge_mch_files).</summary>
    private void MergeMchFiles()
    {
        Log.Info("Merging MCH files");
        foreach (string item in _s.MchFiles ?? [])
        {
            ProcessRunner.RunAndLog([_mcsPath, "-concat", _baseMchFile, item]);
        }

        if (!File.Exists(_baseMchFile))
        {
            throw new SpmiException($"MCH file failed to be generated at: {_baseMchFile}");
        }
    }

    /// <summary>superpmi -p -f &lt;basefail.mcl&gt; &lt;base.mch&gt; &lt;jit&gt;, then mcs -strip the failures (if any) into the final MCH.</summary>
    private void CreateCleanMchFile()
    {
        Log.Info("Cleaning MCH file");
        ProcessRunner.RunAndLog([_superpmiPath, "-p", "-f", _baseFailMclFile, _baseMchFile, _jitPath]);

        if (FileUtil.IsNonzeroLengthFile(_baseFailMclFile))
        {
            ProcessRunner.RunAndLog([_mcsPath, "-strip", _baseFailMclFile, _baseMchFile, _finalMchFile]);
        }
        else
        {
            File.Copy(_baseMchFile, _finalMchFile, overwrite: true);
        }

        if (!File.Exists(_finalMchFile))
        {
            throw new SpmiException("Final mch file failed to be generated.");
        }

        if (!_s.SkipCleanup)
        {
            File.Delete(_baseFailMclFile);
            File.Delete(_baseMchFile);
        }
    }

    private void CopyToFinalMchFile()
    {
        Log.Info("Copy base MCH file to final MCH file");
        File.Copy(_baseMchFile, _finalMchFile, overwrite: true);
        if (!File.Exists(_finalMchFile))
        {
            throw new SpmiException("Final mch file failed to be generated.");
        }

        if (!_s.SkipCleanup)
        {
            File.Delete(_baseMchFile);
        }
    }

    private void CreateToc()
    {
        Log.Info("Creating TOC file");
        ProcessRunner.RunAndLog([_mcsPath, "-toc", _finalMchFile]);
        if (!File.Exists(_tocFile))
        {
            throw new SpmiException($"Error, toc file not created correctly at: {_tocFile}");
        }
    }

    /// <summary>Replays the final MCH with the JIT used for the collection; it must be clean.</summary>
    private void VerifyFinalMch()
    {
        Log.Info("Verifying MCH file");
        if (!new SuperPmiReplay(_s, [_finalMchFile], _jitPath).Replay())
        {
            throw new SpmiException("Error, unclean replay.");
        }
    }

    /// <summary>
    /// Helix doesn't upload zero-sized files, so an empty MCH file becomes a "ZEROLENGTH" sentinel file, which
    /// merge-mch --ci deletes before merging.
    /// </summary>
    private void ProcessForCi()
    {
        Log.Info("Process MCH files for CI");
        if (new FileInfo(_finalMchFile).Length == 0)
        {
            Log.Info($"Converting zero-length MCH file {_finalMchFile} to ZEROLENGTH sentinel file");
            File.WriteAllText(_finalMchFile, "ZEROLENGTH");
        }
    }
}
