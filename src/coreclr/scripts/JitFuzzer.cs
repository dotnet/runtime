// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Runs the Antigen and Fuzzlyn JIT fuzzers in the exploratory pipeline:
//   setup     (build agent) builds the fuzzer and this tool, and lays out the Helix correlation payload.
//   run       (Helix) runs the fuzzer against CORE_ROOT and collects the issues it found.
//   summarize (build agent) merges the issues from all partitions into a markdown summary.

#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false
#:property AllowUnsafeBlocks=true

using System.CommandLine;
using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var toolNameOption = new Option<string>("-tool_name") { Description = "Name of the fuzzer.", Required = true };
toolNameOption.AcceptOnlyFromAmong("Antigen", "Fuzzlyn");

var archOption = new Option<string>("-arch") { Description = "Architecture.", Required = true };
var platformOption = new Option<string>("-platform") { Description = "OS platform.", Required = true };
var sourceDirectoryOption = new Option<DirectoryInfo>("-source_directory") { Description = "Path to the runtime repo.", Required = true };
var coreRootDirectoryOption = new Option<DirectoryInfo>("-core_root_directory") { Description = "Path to the CORE_ROOT directory.", Required = true };
var setupCommand = new Command("setup", "Build the fuzzer and this tool, and lay out the Helix correlation payload.")
{
    toolNameOption, archOption, platformOption, sourceDirectoryOption, coreRootDirectoryOption,
};
setupCommand.SetAction(result => Fuzzer.Setup(
    result.GetValue(toolNameOption)!, result.GetValue(archOption)!, result.GetValue(platformOption)!,
    result.GetValue(sourceDirectoryOption)!.FullName, result.GetValue(coreRootDirectoryOption)!.FullName));

var runConfigurationOption = new Option<string>("-run_configuration") { Description = "Run configuration (RID).", Required = true };
var toolDirectoryOption = new Option<DirectoryInfo>("-tool_directory") { Description = "Path to the fuzzer.", Required = true };
var outputDirectoryOption = new Option<string>("-output_directory") { Description = "Path to the output directory.", Required = true };
var partitionOption = new Option<string>("-partition") { Description = "Partition name.", Required = true };
var coreRootOption = new Option<DirectoryInfo>("-core_root") { Description = "Path to the CORE_ROOT directory.", Required = true };
var runDurationOption = new Option<int?>("-run_duration") { Description = "Run duration in minutes (default: 60)." };
var runtimeAsyncOption = new Option<bool>("-runtime_async") { Description = "Test runtime async (Fuzzlyn only)." };
var runCommand = new Command("run", "Run the fuzzer against CORE_ROOT and collect the issues it found.")
{
    toolNameOption, runConfigurationOption, toolDirectoryOption, outputDirectoryOption, partitionOption, coreRootOption, runDurationOption, runtimeAsyncOption,
};
runCommand.SetAction(result =>
{
    string tagName = $"{result.GetValue(runConfigurationOption)}-{result.GetValue(partitionOption)}";
    string toolDirectory = result.GetValue(toolDirectoryOption)!.FullName;
    string coreRoot = result.GetValue(coreRootOption)!.FullName;
    string outputDirectory = result.GetValue(outputDirectoryOption)!;
    int runDuration = result.GetValue(runDurationOption) ?? 60;
    return result.GetValue(toolNameOption) == "Antigen"
        ? Fuzzer.RunAntigen(result.GetValue(runConfigurationOption)!, tagName, toolDirectory, coreRoot, outputDirectory, runDuration)
        : Fuzzer.RunFuzzlyn(tagName, toolDirectory, coreRoot, outputDirectory, runDuration, result.GetValue(runtimeAsyncOption));
});

var issuesDirectoryOption = new Option<DirectoryInfo>("-issues_directory") { Description = "Path to the issues directory.", Required = true };
var summarizeArchOption = new Option<string?>("-arch") { Description = "Architecture." };
var summarizePlatformOption = new Option<string?>("-platform") { Description = "OS platform." };
var buildConfigOption = new Option<string?>("-build_config") { Description = "Build configuration of the runtime under test." };
var summarizeCommand = new Command("summarize", "Merge the issues of all partitions into a markdown summary.")
{
    toolNameOption, issuesDirectoryOption, summarizeArchOption, summarizePlatformOption, buildConfigOption,
};
summarizeCommand.SetAction(result =>
{
    string issuesDirectory = result.GetValue(issuesDirectoryOption)!.FullName;
    string? platform = result.GetValue(summarizePlatformOption), arch = result.GetValue(summarizeArchOption), buildConfig = result.GetValue(buildConfigOption);
    return result.GetValue(toolNameOption) == "Antigen"
        ? Fuzzer.SummarizeAntigen(issuesDirectory, platform, arch, buildConfig)
        : Fuzzer.SummarizeFuzzlyn(issuesDirectory, platform, arch, buildConfig);
});

var rootCommand = new RootCommand("Runs the Antigen and Fuzzlyn JIT fuzzers.");
rootCommand.Subcommands.Add(setupCommand);
rootCommand.Subcommands.Add(runCommand);
rootCommand.Subcommands.Add(summarizeCommand);
return rootCommand.Parse(args).Invoke();

static partial class Fuzzer
{
    private static readonly bool s_isWindows = OperatingSystem.IsWindows();

    private static readonly Regex[] s_assertionPatterns =
    [
        new(@"Assertion failed '(.*)' in '.*' during '(.*)'"),
        new(@"Assert failure\(PID [0-9]+ \[0x[0-9a-f]+], Thread: [0-9]+ \[0x[0-9a-f]+]\):(.*)"),
    ];

    // ---------------------------------------------------------------------------------------------
    // setup (build agent)
    // ---------------------------------------------------------------------------------------------

    public static int Setup(string toolName, string arch, string platform, string sourceDirectory, string coreRootDirectory)
    {
        string osName = platform.ToLowerInvariant();
        if (osName == "windows")
        {
            osName = "win";
        }

        string runConfiguration = $"{osName}-{arch}";

        // Correlation payload directories
        string correlationPayloadDirectory = Path.Combine(sourceDirectory, "payload");
        string coreRootPayloadDirectory = Path.Combine(correlationPayloadDirectory, "CoreRoot");
        string toolPayloadDirectory = Path.Combine(correlationPayloadDirectory, "exploratory");
        string runnerPayloadDirectory = Path.Combine(correlationPayloadDirectory, "runner");

        (string repoUrl, string projectPath) = toolName == "Antigen"
            ? ("https://github.com/dotnet/jitutils.git", "src/Antigen/Antigen/Antigen.csproj")
            : ("https://github.com/jakobbotsch/Fuzzlyn.git", "Fuzzlyn/Fuzzlyn.csproj");

        // Executables have no extension outside Windows.
        Func<string, bool> acceptableCopy = s_isWindows
            ? path => HasExtension(path, ".dll", ".exe", ".json")
            : path => !Path.GetFileName(path).Contains('.') || HasExtension(path, ".dll", ".so", ".dylib", ".json", ".a");

        Console.WriteLine($"Copying {coreRootDirectory} -> {coreRootPayloadDirectory}");
        CopyDirectory(coreRootDirectory, coreRootPayloadDirectory, acceptableCopy);

        string dotnet = Path.Combine(sourceDirectory, s_isWindows ? "dotnet.cmd" : "dotnet.sh");

        // This tool runs the fuzzer on Helix, which has no .NET SDK, so publish it self-contained. The repo's props
        // default TargetArchitecture (and so PlatformTarget) to the host's, which must match the RID.
        string thisTool = Path.Combine(sourceDirectory, "src", "coreclr", "scripts", "JitFuzzer.cs");
        RunCommand([dotnet, "publish", thisTool, "-c", "Release", "--self-contained", "-r", runConfiguration, $"-p:TargetArchitecture={arch}", "-o", runnerPayloadDirectory], exitOnFail: true);

        using (var toolCodeDirectory = new TempDirectory())
        {
            try
            {
                RunCommand(["git", "clone", "--quiet", "--depth", "1", repoUrl, toolCodeDirectory.Path]);

                string publishDirectory = Path.Combine(toolCodeDirectory.Path, "publish");
                RunCommand([dotnet, "publish", projectPath.Replace('/', Path.DirectorySeparatorChar), "-c", "Release", "--self-contained", "-r", runConfiguration, "-o", publishDirectory],
                    workingDirectory: toolCodeDirectory.Path, exitOnFail: true);

                string dllName = toolName + ".dll";
                if (!File.Exists(Path.Combine(publishDirectory, dllName)))
                {
                    throw new FileNotFoundException($"{dllName} not present at {publishDirectory}");
                }

                Console.WriteLine($"Copying {publishDirectory} -> {toolPayloadDirectory}");
                CopyDirectory(publishDirectory, toolPayloadDirectory, acceptableCopy);
            }
            catch (UnauthorizedAccessException e)
            {
                Console.WriteLine($"Skipping file. Got error: {e.Message}");
            }
        }

        // Create a dummy file in the work item directory, otherwise Helix complains.
        string workItemDirectory = Path.Combine(sourceDirectory, "workitem");
        Directory.CreateDirectory(workItemDirectory);
        File.WriteAllText(Path.Combine(workItemDirectory, "foo.txt"), "hello world!");

        Console.WriteLine("Setting pipeline variables:");
        SetPipelineVariable("CorrelationPayloadDirectory", correlationPayloadDirectory);
        SetPipelineVariable("WorkItemDirectory", workItemDirectory);
        SetPipelineVariable("RunConfiguration", runConfiguration);
        SetPipelineVariable("Creator", "");
        SetPipelineVariable("HelixSourcePrefix", "official");
        return 0;
    }

    // ---------------------------------------------------------------------------------------------
    // run (Helix)
    // ---------------------------------------------------------------------------------------------

    public static int RunAntigen(string runConfiguration, string tagName, string antigenDirectory, string coreRoot, string outputDirectory, int runDuration)
    {
        string corerun = ExecutablePath(coreRoot, "corerun");
        string antigen = ExecutablePath(antigenDirectory, "Antigen");
        DisableCoreDumps();

        using var tempDirectory = new TempDirectory();
        try
        {
            // Run the tool such that issues are placed in a temp folder
            string antigenLog = Path.Combine(tempDirectory.Path, AntigenLogName(tagName));
            var environment = new Dictionary<string, string>();
            if (runConfiguration.Contains("x86", StringComparison.Ordinal) || runConfiguration.Contains("x64", StringComparison.Ordinal))
            {
                // Give the Antigen process AVX-512 hardware acceleration, so it generates code that uses
                // AVX-512 specific intrinsics.
                environment["DOTNET_PreferredVectorBitWidth"] = "512";
            }

            RunCommand([antigen, "-c", corerun, "-o", tempDirectory.Path, "-d", runDuration.ToString()], exitOnFail: true, outputFile: antigenLog, environment: environment);

            Console.WriteLine("Copying issues to " + outputDirectory);
            CopyAntigenIssues(tempDirectory.Path, outputDirectory, tagName);
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine($"Got error: {e.Message}");
        }

        return 0;
    }

    private static string AntigenLogName(string tagName) => $"Antigen-{tagName}.log";

    // Copies the issues (at most the 5 smallest files from each folder) to the upload directory.
    private static void CopyAntigenIssues(string issuesDirectory, string uploadDirectory, string tagName)
    {
        Directory.CreateDirectory(uploadDirectory);

        // Collect the issues in a separate temp directory: a sub-folder of issuesDirectory would be included twice.
        using var prepDirectory = new TempDirectory();
        var summaryOfSummary = new List<string>();
        foreach ((string directory, List<string> fileNames) in Walk(issuesDirectory))
        {
            var filesWithSize = fileNames
                .Where(name => name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
                .Select(name => Path.Combine(directory, name))
                .Select(path => (Path: path, Size: new FileInfo(path).Length))
                .ToList();
            if (filesWithSize.Count == 0)
            {
                continue;
            }

            string summaryFile = Path.Combine(directory, "summary.txt");
            summaryOfSummary.Add("**** " + directory);
            summaryOfSummary.Add(File.ReadAllText(summaryFile));
            filesWithSize.Add((summaryFile, 0)); // always copy summary.txt

            List<string> sortedFiles = [.. filesWithSize.OrderBy(file => file.Size).Take(6).Select(file => file.Path)];
            Console.WriteLine($"### Copying below files from {issuesDirectory} to {prepDirectory.Path}:");
            Console.WriteLine();
            Console.WriteLine(string.Join(Environment.NewLine, sortedFiles));
            foreach (string sourceFile in sortedFiles)
            {
                string destinationFile = sourceFile.Replace(issuesDirectory, prepDirectory.Path, StringComparison.Ordinal);
                Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
                CopyFile(sourceFile, destinationFile);
            }
        }

        string issuesSummaryFileName = $"issues-summary-{tagName}.txt";
        Console.WriteLine($"Creating {issuesSummaryFileName} in {uploadDirectory}");
        string issuesSummaryFile = Path.Combine(uploadDirectory, issuesSummaryFileName);
        File.WriteAllText(issuesSummaryFile, string.Join(Environment.NewLine, summaryOfSummary));

        // Also include the issues summary in the zip
        CopyFile(issuesSummaryFile, Path.Combine(prepDirectory.Path, issuesSummaryFileName));

        string zipPath = Path.Combine(uploadDirectory, $"AllIssues-{tagName}.zip");
        Console.WriteLine("Creating archive: " + zipPath);
        File.Delete(zipPath);
        ZipFile.CreateFromDirectory(prepDirectory.Path, zipPath);

        string sourceLog = Path.Combine(issuesDirectory, AntigenLogName(tagName));
        string destinationLog = Path.Combine(uploadDirectory, AntigenLogName(tagName));
        Console.WriteLine($"Copying {sourceLog} to {destinationLog}");
        CopyFile(sourceLog, destinationLog);
    }

    public static int RunFuzzlyn(string tagName, string fuzzlynDirectory, string coreRoot, string outputDirectory, int runDurationMinutes, bool runtimeAsync)
    {
        string corerun = ExecutablePath(coreRoot, "corerun");
        string fuzzlyn = ExecutablePath(fuzzlynDirectory, "Fuzzlyn");
        Directory.CreateDirectory(outputDirectory);
        DisableCoreDumps();

        using var tempDirectory = new TempDirectory();
        string summaryFileName = $"issues-summary-{tagName}.txt";
        string summaryFile = Path.Combine(tempDirectory.Path, summaryFileName);
        File.WriteAllText(summaryFile, "");

        string uploadFuzzerLog = Path.Combine(outputDirectory, $"Fuzzlyn-{tagName}.log");

        using var stopReducing = new ManualResetEventSlim();
        using (var events = new StreamReader(new FileStream(summaryFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            var reducer = new Thread(() => ReduceExamples(events, tempDirectory.Path, fuzzlyn, corerun, stopReducing));
            reducer.Start();

            List<string> command =
            [
                fuzzlyn,
                "--seconds-to-run", (runDurationMinutes * 60).ToString(),
                "--output-events-to", summaryFile,
                "--host", corerun,
                "--parallelism", "-1",
                "--known-errors", "dotnet/runtime",
            ];
            if (runtimeAsync)
            {
                command.AddRange(["--gen-extensions", "default,async,runtimeasync"]);
            }

            int exitCode = RunCommand(command, outputFile: uploadFuzzerLog).ExitCode;

            stopReducing.Set();
            reducer.Join();
            if (exitCode != 0)
            {
                Console.WriteLine("Command failed. Exiting.");
                return 1;
            }
        }

        string uploadSummaryFile = Path.Combine(outputDirectory, summaryFileName);
        Console.WriteLine($"Copying summary: {summaryFile} -> {uploadSummaryFile}");
        File.Copy(summaryFile, uploadSummaryFile, overwrite: true);

        string uploadIssuesZip = Path.Combine(outputDirectory, $"AllIssues-{tagName}.zip");
        Console.WriteLine($"Creating zip {uploadIssuesZip}");
        File.Delete(uploadIssuesZip);
        ZipFile.CreateFromDirectory(tempDirectory.Path, uploadIssuesZip);
        return 0;
    }

    // Follows the events Fuzzlyn writes and reduces (at most 5) bad-result and new JIT assert examples.
    // Crash examples are not reduced since that takes very long; they're still reported unreduced.
    private static void ReduceExamples(StreamReader events, string examplesDirectory, string fuzzlyn, string host, ManualResetEventSlim stop)
    {
        var reducedJitAsserts = new HashSet<string>();
        int reducedCount = 0;
        while (!stop.Wait(TimeSpan.FromSeconds(0.5)))
        {
            string? line = events.ReadLine();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement evt = document.RootElement;
            if (evt.GetProperty("Kind").GetString() != "ExampleFound")
            {
                continue;
            }

            JsonElement example = evt.GetProperty("Example");
            string? assertError = null;
            bool reduce = false;
            switch (example.GetProperty("Kind").GetString())
            {
                case "BadResult":
                    reduce = true;
                    break;
                case "HitsJitAssert":
                    assertError = ExtractAssertionError(example.GetProperty("Message").GetString() ?? "", s_assertionPatterns[..1]);
                    reduce = assertError is not null && !reducedJitAsserts.Contains(assertError);
                    break;
            }

            if (!reduce)
            {
                continue;
            }

            string seed = JsonText(example.GetProperty("Seed"));
            Console.WriteLine($"Reducing {seed}");
            string fileName = seed.Split('-')[0];
            string outputPath = Path.Combine(examplesDirectory, fileName + ".cs");
            string spmiCollectionsPath = Path.Combine(examplesDirectory, fileName + "_spmi");
            Directory.CreateDirectory(spmiCollectionsPath);
            RunCommand([fuzzlyn, "--host", host, "--reduce", "--seed", seed, "--collect-spmi-to", spmiCollectionsPath, "--output", outputPath],
                timeout: TimeSpan.FromMinutes(25));
            if (!File.Exists(outputPath))
            {
                Console.WriteLine("  Reduction failed, output file not present");
                continue;
            }

            if (++reducedCount >= 5)
            {
                Console.WriteLine("Skipping reduction of remaining examples (reached limit of 5)");
                return;
            }

            if (assertError is not null)
            {
                reducedJitAsserts.Add(assertError);
            }
        }
    }

    // Disable core dumps. The fuzzers have their own graceful handling for runtime crashes. Especially on
    // macOS we can quickly fill up the drive with dumps if we find lots of crashes since dumps there are big.
    private static void DisableCoreDumps()
    {
        if (!s_isWindows)
        {
            const int RLIMIT_CORE = 4;
            var limit = new RLimit();
            setrlimit(RLIMIT_CORE, ref limit);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RLimit
    {
        public ulong Current;
        public ulong Maximum;
    }

    [LibraryImport("libc", SetLastError = true)]
    private static partial int setrlimit(int resource, ref RLimit limit);

    // ---------------------------------------------------------------------------------------------
    // summarize (build agent)
    // ---------------------------------------------------------------------------------------------

    public static int SummarizeAntigen(string issuesDirectory, string? platform, string? arch, string? buildConfig)
    {
        var uniqueIssueSeparator = new Regex(@"\*\*\*\* .*UniqueIssue[0-9]+");
        var issuesByAssert = new Dictionary<string, List<(string Partition, string Issue)>>();
        var remainingIssues = new Dictionary<string, int>();
        foreach ((string directory, List<string> fileNames) in Walk(issuesDirectory))
        {
            foreach (string fileName in fileNames.Where(name => name.StartsWith("issues-summary-", StringComparison.Ordinal) && name.Contains("Partition", StringComparison.Ordinal)))
            {
                string partitionName = directory.Split(Path.DirectorySeparatorChar)[^1];
                foreach (string uniqueIssue in uniqueIssueSeparator.Split(ReadText(Path.Combine(directory, fileName))).Where(issue => issue.Length != 0))
                {
                    if (ExtractAssertionError(uniqueIssue, s_assertionPatterns) is { } assertionError)
                    {
                        GetOrAdd(issuesByAssert, assertionError).Add((partitionName, uniqueIssue));
                    }
                    else
                    {
                        remainingIssues[uniqueIssue] = remainingIssues.GetValueOrDefault(uniqueIssue) + 1;
                    }
                }
            }
        }

        var markdown = new StringBuilder();
        markdown.Append("# General info about run\n");
        AppendRunInfo(markdown, platform, arch, buildConfig);
        markdown.Append($"* Number of unique examples found: {issuesByAssert.Count + remainingIssues.Count}\n");
        markdown.Append('\n');

        if (issuesByAssert.Count != 0)
        {
            markdown.Append($"# {issuesByAssert.Count} distinct assertion errors seen\n");
            foreach ((string message, List<(string Partition, string Issue)> issues) in issuesByAssert.OrderByDescending(pair => pair.Value.Count))
            {
                markdown.Append($"## ({issues.Count} occurrences) {message}\n");
                markdown.Append($"Example occurrence from {issues[0].Partition}:\n");
                markdown.Append("```scala\n");
                markdown.Append(issues[0].Issue.Trim() + "\n");
                markdown.Append("```\n\n");
            }
        }

        if (remainingIssues.Count != 0)
        {
            markdown.Append($"# {remainingIssues.Count} uncategorized issues found\n");
        }

        WriteSummary(issuesDirectory, "Antigen", platform, arch, buildConfig, markdown.ToString());
        return issuesByAssert.Count + remainingIssues.Count > 0 ? 1 : 0;
    }

    public static int SummarizeFuzzlyn(string issuesDirectory, string? platform, string? arch, string? buildConfig)
    {
        var partitions = new Dictionary<string, FuzzlynPartition>();
        FuzzlynPartition Partition(string fileName) =>
            GetOrAdd(partitions, Path.GetFileNameWithoutExtension(fileName).Split('-')[^1]);

        var documents = new List<JsonDocument>();
        try
        {
            foreach ((string directory, List<string> fileNames) in Walk(issuesDirectory))
            {
                foreach (string fileName in fileNames.Where(name => name.Contains("Partition", StringComparison.Ordinal)))
                {
                    if (fileName.StartsWith("issues-summary-", StringComparison.Ordinal))
                    {
                        FuzzlynPartition partition = Partition(fileName);
                        var events = new List<JsonElement>();
                        foreach (string line in File.ReadAllLines(Path.Combine(directory, fileName)).Where(line => line.Trim().Length != 0))
                        {
                            JsonDocument document = JsonDocument.Parse(line);
                            documents.Add(document);
                            events.Add(document.RootElement);
                        }

                        if (events.FirstOrDefault(e => e.GetProperty("Kind").GetString() == "RunSummary") is { ValueKind: JsonValueKind.Object } summaryEvent)
                        {
                            partition.Summary = summaryEvent.GetProperty("RunSummary");
                        }

                        partition.Examples.AddRange(events.Where(e => e.GetProperty("Kind").GetString() == "ExampleFound").Select(e => e.GetProperty("Example")));
                    }
                    else if (fileName.StartsWith("AllIssues-", StringComparison.Ordinal))
                    {
                        FuzzlynPartition partition = Partition(fileName);
                        using ZipArchive zip = ZipFile.OpenRead(Path.Combine(directory, fileName));
                        foreach (ZipArchiveEntry entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".cs", StringComparison.Ordinal)))
                        {
                            // x/y/12345.cs -> 12345
                            BigInteger seed = BigInteger.Parse(Path.GetFileNameWithoutExtension(entry.FullName.Split('/')[^1]));
                            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                            partition.ReducedExamples.Add((seed, reader.ReadToEnd().Trim()));
                        }
                    }
                }
            }

            long totalGenerated = 0, totalWithKnownErrors = 0;
            var allReducedExamples = new List<(BigInteger Seed, string Source)>();
            var allExamples = new List<JsonElement>();
            foreach (FuzzlynPartition partition in partitions.Values)
            {
                if (partition.Summary is JsonElement summary)
                {
                    totalGenerated += summary.GetProperty("TotalProgramsGenerated").GetInt64();
                    totalWithKnownErrors += summary.GetProperty("TotalProgramsWithKnownErrors").GetInt64();
                }

                allReducedExamples.AddRange(partition.ReducedExamples);
                allExamples.AddRange(partition.Examples);
            }

            var crashesByAssert = new Dictionary<string, List<JsonElement>>();
            var remaining = new List<JsonElement>();
            foreach (JsonElement example in allExamples)
            {
                BigInteger seed = BigInteger.Parse(JsonText(example.GetProperty("Seed")));
                if (allReducedExamples.Any(reduced => reduced.Seed == seed))
                {
                    continue;
                }

                string kind = example.GetProperty("Kind").GetString()!;
                if ((kind == "Crash" || kind == "HitsJitAssert")
                    && ExtractAssertionError(example.GetProperty("Message").GetString() ?? "", s_assertionPatterns) is { } assertionError)
                {
                    GetOrAdd(crashesByAssert, assertionError).Add(example);
                }
                else
                {
                    remaining.Add(example);
                }
            }

            var markdown = new StringBuilder();
            markdown.Append("# General information about run\n");
            AppendRunInfo(markdown, platform, arch, buildConfig);
            markdown.Append($"* Total programs generated: {totalGenerated}\n");
            markdown.Append($"* Number of examples found: {allExamples.Count}\n");
            markdown.Append($"* Number of known errors hit: {totalWithKnownErrors}\n");
            markdown.Append('\n');

            if (allReducedExamples.Count != 0)
            {
                markdown.Append($"# {allReducedExamples.Count} reduced examples are available\n");
                foreach ((_, string source) in allReducedExamples.OrderBy(reduced => reduced.Source.Length))
                {
                    markdown.Append("```csharp\n");
                    markdown.Append(source.Replace("\r", "") + "\n");
                    markdown.Append("```\n\n");
                }
            }

            if (crashesByAssert.Count != 0)
            {
                markdown.Append($"# {crashesByAssert.Count} distinct assertion errors seen\n");
                foreach ((string error, List<JsonElement> examples) in crashesByAssert.OrderByDescending(pair => pair.Value.Count))
                {
                    markdown.Append($"## ({examples.Count} occurrences) {error}\n");
                    if (examples.Count > 1)
                    {
                        markdown.Append("Example occurrence:\n");
                    }

                    markdown.Append("```scala\n");
                    markdown.Append(examples[0].GetProperty("Message").GetString()!.Trim() + "\n");
                    markdown.Append("```\n");
                    markdown.Append($"Affected seeds{(examples.Count > 10 ? " (10 shown)" : "")}:\n");
                    markdown.Append(string.Join("\n", examples.Take(10)
                        .OrderBy(example => BigInteger.Parse(JsonText(example.GetProperty("Seed"))))
                        .Select(example => $"* `{JsonText(example.GetProperty("Seed"))}`")));
                    markdown.Append("\n\n");
                }
            }

            if (remaining.Count != 0)
            {
                markdown.Append($"# {remaining.Count} uncategorized/unreduced examples remain{(remaining.Count > 10 ? " (10 shown)" : "")}\n");
                foreach (JsonElement example in remaining.Take(10))
                {
                    markdown.Append($"* `{JsonText(example.GetProperty("Seed"))}`: {example.GetProperty("Kind").GetString()}\n");
                    if (example.GetProperty("Message").GetString() is { } message && message.Trim().Length != 0)
                    {
                        markdown.Append("```scala\n");
                        markdown.Append(message.Trim() + "\n");
                        markdown.Append("```\n");
                    }
                }

                markdown.Append('\n');
            }

            if (partitions.Count != 0)
            {
                markdown.Append("# Run summaries per partition\n");
                markdown.Append("|Partition|# Programs generated|# Examples found|# Examples with known errors|Run time|Degree of parallelism|\n");
                markdown.Append("|---|---|---|---|---|---|\n");
                foreach ((string name, FuzzlynPartition partition) in partitions.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (partition.Summary is JsonElement summary)
                    {
                        markdown.Append($"|{name}|{JsonText(summary.GetProperty("TotalProgramsGenerated"))}|{partition.Examples.Count}|{JsonText(summary.GetProperty("TotalProgramsWithKnownErrors"))}|{JsonText(summary.GetProperty("TotalRunTime"))}|{JsonText(summary.GetProperty("DegreeOfParallelism"))}|\n");
                    }
                }
            }

            WriteSummary(issuesDirectory, "Fuzzlyn", platform, arch, buildConfig, markdown.ToString());
            return allExamples.Count > 0 ? -1 : 0;
        }
        finally
        {
            foreach (JsonDocument document in documents)
            {
                document.Dispose();
            }
        }
    }

    private sealed class FuzzlynPartition
    {
        public JsonElement? Summary { get; set; }
        public List<JsonElement> Examples { get; } = [];
        public List<(BigInteger Seed, string Source)> ReducedExamples { get; } = [];
    }

    private static void AppendRunInfo(StringBuilder markdown, string? platform, string? arch, string? buildConfig)
    {
        if (!string.IsNullOrEmpty(platform))
        {
            markdown.Append($"* Platform: {platform}\n");
        }

        if (!string.IsNullOrEmpty(arch))
        {
            markdown.Append($"* Architecture: {arch}\n");
        }

        if (!string.IsNullOrEmpty(buildConfig))
        {
            markdown.Append($"* Build config: {buildConfig}\n");
        }
    }

    // Writes "Summary of <tool> run[ on <platform> <arch> <config>].md", uploads it as the pipeline summary, and prints it.
    private static void WriteSummary(string issuesDirectory, string toolName, string? platform, string? arch, string? buildConfig, string markdown)
    {
        string name = $"Summary of {toolName} run";
        string[] details = [.. new[] { platform, arch, buildConfig }.OfType<string>().Where(detail => detail.Length != 0)];
        if (details.Length != 0)
        {
            name += " on " + string.Join(" ", details);
        }

        string path = Path.Combine(issuesDirectory, name + ".md");
        File.WriteAllText(path, markdown);
        Console.WriteLine($"##vso[task.uploadsummary]{path}");
        Console.WriteLine(markdown);
    }

    // Returns the assertion in the text (the matched groups, joined by spaces), or null if there is none.
    private static string? ExtractAssertionError(string text, Regex[] patterns)
    {
        foreach (Regex pattern in patterns)
        {
            Match match = pattern.Match(text);
            if (match.Success)
            {
                return string.Join(" ", match.Groups.Values.Skip(1).Select(group => group.Value)).Trim();
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    private static string ExecutablePath(string directory, string name) => Path.Combine(directory, s_isWindows ? name + ".exe" : name);

    private static bool HasExtension(string path, params string[] extensions) =>
        extensions.Any(extension => path.EndsWith(extension, StringComparison.Ordinal));

    private static TValue GetOrAdd<TValue>(Dictionary<string, TValue> dictionary, string key) where TValue : new()
    {
        if (!dictionary.TryGetValue(key, out TValue? value))
        {
            dictionary[key] = value = new TValue();
        }

        return value;
    }

    // The JSON value as text: strings unquoted, numbers as written.
    private static string JsonText(JsonElement element) => element.ValueKind == JsonValueKind.String ? element.GetString()! : element.GetRawText();

    private static string ReadText(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

    // Top-down directory walk: each directory with its file names, then its subdirectories.
    private static IEnumerable<(string Directory, List<string> FileNames)> Walk(string root)
    {
        yield return (root, [.. Directory.EnumerateFiles(root).Select(path => Path.GetFileName(path))]);
        foreach (string subdirectory in Directory.EnumerateDirectories(root))
        {
            foreach ((string Directory, List<string> FileNames) entry in Walk(subdirectory))
            {
                yield return entry;
            }
        }
    }

    private static void CopyFile(string source, string destination)
    {
        try
        {
            File.Copy(source, destination, overwrite: true);
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine($"Ignoring permission error: {e.Message}");
        }
    }

    // Copies the files accepted by match into destination, keeping the directory structure.
    private static void CopyDirectory(string source, string destination, Func<string, bool> match)
    {
        foreach (string item in Directory.EnumerateFileSystemEntries(source))
        {
            string destinationItem = Path.Combine(destination, Path.GetFileName(item));
            if (Directory.Exists(item))
            {
                CopyDirectory(item, destinationItem, match);
            }
            else if (match(item))
            {
                Console.WriteLine($"> copy {item} => {destinationItem}");
                Directory.CreateDirectory(destination);
                CopyFile(item, destinationItem);
            }
            else
            {
                Console.WriteLine($"> skipping {item}");
            }
        }
    }

    private static void SetPipelineVariable(string name, string value)
    {
        Console.WriteLine($"{name} -> {value}");
        Console.WriteLine($"##vso[task.setvariable variable={name}]{value}");
    }

    // Runs a command, echoing its output (and appending it to outputFile, with stderr merged, if given).
    private static (string Stdout, string Stderr, int ExitCode) RunCommand(
        IList<string> command, string? workingDirectory = null, bool exitOnFail = false, string? outputFile = null,
        Dictionary<string, string>? environment = null, TimeSpan? timeout = null)
    {
        Console.WriteLine("Running: " + string.Join(" ", command));
        var startInfo = new ProcessStartInfo(command[0])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? "",
        };
        foreach (string argument in command.Skip(1))
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is { Count: > 0 })
        {
            Console.WriteLine("  with environment:");
            foreach ((string name, string value) in environment)
            {
                Console.WriteLine($"    {name}={value}");
                startInfo.Environment[name] = value;
            }
        }

        using Process process = Process.Start(startInfo)!;
        using var timer = timeout is { } t
            ? new Timer(_ =>
            {
                Console.WriteLine("  Timeout reached; killing process");
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }, null, t, Timeout.InfiniteTimeSpan)
            : null;

        string stdout = "", stderr = "";
        if (outputFile is not null)
        {
            using var log = new StreamWriter(outputFile, append: true) { AutoFlush = true };
            var gate = new object();
            void Echo(string? line)
            {
                if (line is null)
                {
                    return;
                }

                lock (gate)
                {
                    Console.WriteLine(line.Trim());
                    log.Write(line.Trim() + "\n");
                }
            }

            process.OutputDataReceived += (_, e) => Echo(e.Data);
            process.ErrorDataReceived += (_, e) => Echo(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
        }
        else
        {
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            stdout = stdoutTask.Result;
            stderr = stderrTask.Result;
            if (stdout.Length != 0)
            {
                Console.WriteLine(stdout);
            }

            if (stderr.Length != 0)
            {
                Console.WriteLine(stderr);
            }
        }

        if (exitOnFail && process.ExitCode != 0)
        {
            Console.WriteLine("Command failed. Exiting.");
            Environment.Exit(1);
        }

        return (stdout, stderr, process.ExitCode);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
