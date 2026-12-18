// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ILCompiler.Reflection.ReadyToRun;
using Xunit;
using Xunit.Abstractions;

namespace ILCompiler.ReadyToRun.Tests.TestCasesRunner;

/// <summary>
/// Describes an assembly compiled by Roslyn as part of a test case.
/// </summary>
internal sealed class CompiledAssembly
{
    public required string AssemblyName { get; init; }

    /// <summary>
    /// The name of the string resources that contain the source code for this assembly.
    /// </summary>
    public required string[] SourceResourceNames { get; init; }

    /// <summary>
    /// Roslyn feature flags for this assembly (e.g. runtime-async=on).
    /// </summary>
    public List<KeyValuePair<string, string>> Features { get; init; } = new();

    /// <summary>
    /// References to other assemblies that this assembly depends on.
    /// </summary>
    public List<CompiledAssembly> References { get; init; } = new();

    private string? _outputDir = null;
    public string FilePath => _outputDir != null ? Path.Combine(_outputDir, "IL", AssemblyName + ".dll")
        : throw new InvalidOperationException("Output directory not set");

    public void SetOutputDir(string outputDir)
    {
        _outputDir = outputDir;
    }
}

/// <summary>
/// References a <see cref="CompiledAssembly"/> within a <see cref="CrossgenCompilation"/>,
/// specifying its role and per-assembly options.
/// </summary>
internal sealed class CrossgenAssembly(CompiledAssembly ilAssembly)
{
    public CompiledAssembly ILAssembly => ilAssembly;
    /// <summary>
    /// How this assembly is passed to crossgen2.
    /// Defaults to <see cref="Crossgen2InputKind.InputAssembly"/>.
    /// </summary>
    public Crossgen2InputKind Kind { get; init; } = Crossgen2InputKind.InputAssembly;
    /// <summary>
    /// Per-assembly crossgen2 options (e.g. cross-module optimization targets).
    /// </summary>
    public List<Crossgen2AssemblyOption> Options { get; init; } = new();

    public void SetOutputDir(string outputDir)
    {
        ILAssembly.SetOutputDir(outputDir);
    }
}

/// <summary>
/// A single crossgen2 compilation step.
/// </summary>
internal sealed class CrossgenCompilation(string name, List<CrossgenAssembly> assemblies)
{
    /// <summary>
    /// Assemblies involved in this compilation. Each specifies its role
    /// (<see cref="Crossgen2InputKind"/>) and per-assembly options.
    /// All other Roslyn-compiled assemblies are automatically available as refs.
    /// </summary>
    public List<CrossgenAssembly> Assemblies => assemblies;

    /// <summary>
    /// Image-level crossgen2 options (e.g. Composite, InputBubble, Optimize).
    /// </summary>
    public List<Crossgen2Option> Options { get; init; } = new();

    /// <summary>
    /// Additional raw command-line arguments to pass to crossgen2 (e.g. "--determinism-stress=2").
    /// Use this for options that take a value or are not modeled by <see cref="Crossgen2Option"/>.
    /// </summary>
    public List<string> AdditionalArgs { get; init; } = new();

    /// <summary>
    /// Methods recorded in a MIBC profile that is generated with dotnet-pgo after Roslyn compilation
    /// and passed to crossgen2 with --mibc. No profile is passed when the list is empty.
    /// </summary>
    public List<MibcMethod> MibcMethods { get; init; } = new();

    /// <summary>
    /// Optional validator for this compilation's R2R output image.
    /// </summary>
    public Action<ReadyToRunReader>? Validate { get; init; }

    public string Name => name;

    public bool IsComposite => Options.Contains(Crossgen2Option.Composite);

    private string? _outputDir = null;

    /// <summary>
    /// The output path for this compilation. In composite mode, uses a "-composite" suffix
    /// to avoid colliding with component stubs that crossgen2 creates alongside the composite image.
    /// </summary>
    public string FilePath => _outputDir != null
        ? Path.Combine(_outputDir, "CG2", Name + (IsComposite ? "-composite" : "") + OutputFileExtension)
        : throw new InvalidOperationException("Output directory not set");

    /// <summary>
    /// File extension for the crossgen2 output image.
    /// </summary>
    public string OutputFileExtension { get; init; } = ".dll";

    public void SetOutputDir(string outputDir)
    {
        _outputDir = outputDir;
        foreach (var assembly in assemblies)
        {
            assembly.SetOutputDir(outputDir);
        }
    }
}

/// <summary>
/// A method to record in a generated MIBC profile.
/// </summary>
/// <param name="AssemblyName">Simple name of the assembly that defines the method's owning type.</param>
/// <param name="TypeName">Namespace-qualified name of the owning type.</param>
/// <param name="MethodName">Name of a non-overloaded method.</param>
internal sealed record MibcMethod(string AssemblyName, string TypeName, string MethodName)
{
    public string[]? GenericArguments { get; init; }
}

/// <summary>
/// Describes a test case: assemblies compiled with Roslyn, then crossgen2'd in one or more
/// compilation steps, each optionally validated.
/// </summary>
internal sealed class R2RTestCase(string name, List<CrossgenCompilation> compilations)
{
    public string Name => name;

    /// <summary>
    /// One or more crossgen2 compilation steps, executed after Roslyn compilation.
    /// Each step can independently produce and validate an R2R image.
    /// </summary>
    public List<CrossgenCompilation> Compilations => compilations;

    public IEnumerable<CompiledAssembly> GetAssemblies()
    {
        // Should be a small number of assemblies, so a simple list is fine as an insertion-ordered set
        List<CompiledAssembly> seen = new();
        foreach (var cg2Compilation in compilations)
        {
            foreach(var assembly in cg2Compilation.Assemblies)
            {
                GetDependencies(assembly.ILAssembly, seen);
            }
        }
        return seen;

        IEnumerable<CompiledAssembly> GetDependencies(CompiledAssembly assembly, List<CompiledAssembly> seen)
        {
            foreach(var reference in assembly.References)
            {
                GetDependencies(reference, seen);
            }
            if (!seen.Contains(assembly))
            {
                seen.Add(assembly);
            }
            return seen;
        }
    }

    public void SetOutputDir(string outputDir)
    {
        Compilations.ForEach(c => c.SetOutputDir(outputDir));
        foreach (CompiledAssembly assembly in GetAssemblies())
        {
            assembly.SetOutputDir(outputDir);
        }
    }
}

/// <summary>
/// Orchestrates the full R2R test pipeline: Roslyn compile → crossgen2 → validate.
/// </summary>
internal sealed class R2RTestRunner
{
    private readonly ITestOutputHelper _output;

    public R2RTestRunner(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Runs a test case end-to-end.
    /// </summary>
    public void Run(R2RTestCase testCase)
    {
        var assembliesToCompile = testCase.GetAssemblies();
        Assert.True(assembliesToCompile.Count() > 0, "Test case must have at least one assembly.");
        Assert.True(testCase.Compilations.Count > 0, "Test case must have at least one compilation.");

        string baseOutputDir = Path.Combine(AppContext.BaseDirectory, "R2RTestCases", testCase.Name, Guid.NewGuid().ToString("N")[..8]);
        testCase.SetOutputDir(baseOutputDir);

        _output.WriteLine($"Test '{testCase.Name}': baseOutputDir = {baseOutputDir}");

        try
        {
            // Step 1: Compile all assemblies with Roslyn in order
            var assemblyPaths = CompileAllAssemblies(assembliesToCompile);

            // Step 2: Run each crossgen2 compilation and validate
            var driver = new R2RDriver(_output);
            List<string> refPaths = BuildReferencePaths();
            refPaths.AddRange(assemblyPaths.Values);

            foreach(var compilation in testCase.Compilations)
            {
                string outputPath = RunCrossgenCompilation(
                    testCase.Name, compilation, driver, compilation.FilePath, assemblyPaths);

                if (compilation.Validate is not null)
                {
                    Assert.True(File.Exists(outputPath), $"R2R image not found: {outputPath}");
                    _output.WriteLine($"  Validating R2R image: {outputPath}");
                    var reader = new ReadyToRunReader(new SimpleAssemblyResolver(refPaths), outputPath);
                    compilation.Validate(reader);
                }
            }
        }
        finally
        {
            if (Environment.GetEnvironmentVariable("KEEP_R2R_TESTS") is null)
            {
                try { Directory.Delete(baseOutputDir, true); }
                catch { /* best effort */ }
            }
        }
    }

    private Dictionary<string, string> CompileAllAssemblies(
        IEnumerable<CompiledAssembly> assemblies)
    {
        var paths = new Dictionary<string, string>();

        var defaultReferences = BuildReferencePaths();
        var compiler = new R2RTestCaseCompiler(defaultReferences);
        foreach (var asm in assemblies)
        {
            var sources = asm.SourceResourceNames
                .Select(R2RTestCaseCompiler.ReadEmbeddedSource)
                .ToList();

            EnsureDirectoryExists(Path.GetDirectoryName(asm.FilePath));

            string ilPath = compiler.CompileAssembly(
                asm.AssemblyName,
                sources,
                asm.FilePath,
                additionalReferences: asm.References.Select(r => r.FilePath).ToList(),
                features: asm.Features.Count > 0 ? asm.Features : null);
            paths[asm.AssemblyName] = ilPath;
            _output.WriteLine($"Roslyn compiled '{asm.AssemblyName}' -> {ilPath}");
        }

        return paths;
    }

    private static void EnsureDirectoryExists(string? v)
    {
        if (v is not null && !Directory.Exists(v))
        {
            Directory.CreateDirectory(v);
        }
    }

    private static string RunCrossgenCompilation(
        string testName,
        CrossgenCompilation compilation,
        R2RDriver driver,
        string outputFile,
        Dictionary<string, string> assemblyPaths)
    {
        var args = new List<string>();

        var inputFiles = new List<string>();
        // Per-assembly inputs and options
        foreach (var asm in compilation.Assemblies)
        {
            var ilAssemblyName = asm.ILAssembly.AssemblyName;
            Assert.True(assemblyPaths.ContainsKey(ilAssemblyName),
                $"Assembly '{ilAssemblyName}' not found in compiled assemblies.");

            string ilPath = asm.ILAssembly.FilePath;

            if (asm.Kind == Crossgen2InputKind.InputAssembly)
            {
                inputFiles.Add(ilPath);
            }
            else
            {
                args.Add(asm.Kind.ToArg());
                args.Add(ilPath);
            }

            foreach (var option in asm.Options)
            {
                args.Add(option.ToArg());
                args.Add(ilAssemblyName);
            }
        }

        // Image-level options
        foreach (var option in compilation.Options)
            args.Add(option.ToArg());

        args.AddRange(["--targetos", TestPaths.TargetOS, "--targetarch", TestPaths.TargetArchitecture]);

        // Caller-supplied raw args (for options that take values, e.g. --determinism-stress=N)
        args.AddRange(compilation.AdditionalArgs);

        if (compilation.MibcMethods.Count != 0)
        {
            args.Add("--mibc");
            args.Add(CreateMibcProfile(testName, compilation, outputFile, assemblyPaths));
        }

        // Global refs (shared framework + System.Private.CoreLib)
        AddRefArgs(args);

        EnsureDirectoryExists(Path.GetDirectoryName(outputFile));

        inputFiles.AddRange(args);
        args = inputFiles;
        args.Add($"--out");
        args.Add($"{outputFile}");
        var result = driver.Compile(args);
        Assert.True(result.Success,
            $"crossgen2 failed for '{testName}':\n{result.StandardError}\n{result.StandardOutput}");

        return outputFile;
    }

    /// <summary>
    /// Writes the compilation's MIBC methods to a dotnet-pgo method list and converts it into a MIBC profile.
    /// </summary>
    private static string CreateMibcProfile(
        string testName,
        CrossgenCompilation compilation,
        string outputFile,
        Dictionary<string, string> assemblyPaths)
    {
        string mibcDir = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(outputFile))!, "MIBC");
        EnsureDirectoryExists(mibcDir);
        string methodListPath = Path.Combine(mibcDir, compilation.Name + ".json");
        string mibcPath = Path.Combine(mibcDir, compilation.Name + ".mibc");

        var methodList = new
        {
            runtime = "CoreCLR",
            os = TestPaths.TargetOS,
            architecture = TestPaths.TargetArchitecture,
            methods = compilation.MibcMethods.Select(method => new
            {
                type = $"{method.TypeName}, {method.AssemblyName}",
                name = method.MethodName,
                genericArguments = method.GenericArguments,
            }),
        };
        File.WriteAllText(methodListPath, JsonSerializer.Serialize(methodList));

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(TestPaths.DotnetPgoPath);
        startInfo.ArgumentList.Add("create-mibc-from-method-list");
        startInfo.ArgumentList.Add("--method-list");
        startInfo.ArgumentList.Add(methodListPath);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(mibcPath);
        foreach (string assemblyPath in assemblyPaths.Values)
        {
            startInfo.ArgumentList.Add("-r");
            startInfo.ArgumentList.Add(assemblyPath);
        }
        startInfo.ArgumentList.Add("-r");
        startInfo.ArgumentList.Add(Path.Combine(TestPaths.LibrariesDir, "*.dll"));

        using Process process = Process.Start(startInfo)!;
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        string standardOutput = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0,
            $"dotnet-pgo failed for '{testName}':\n{standardError.Result}\n{standardOutput}");

        return mibcPath;
    }

    /// <summary>
    /// Adds the shared framework references for crossgen2 as a single directory wildcard.
    /// </summary>
    private static void AddRefArgs(List<string> args)
    {
        args.Add("-r");
        args.Add(Path.Combine(TestPaths.LibrariesDir, "*.dll"));
    }

    /// <summary>
    /// Builds the explicit reference paths used for Roslyn compilation and for resolving assemblies
    /// when reading back an R2R image, from the shared framework IL assemblies staged for this
    /// build's target RID. crossgen2 takes the same assemblies as a wildcard; see <see cref="AddRefArgs"/>.
    /// </summary>
    private static List<string> BuildReferencePaths()
    {
        string librariesDir = TestPaths.LibrariesDir;

        List<string> paths = [.. Directory.GetFiles(librariesDir, "*.dll")];
        Assert.True(
            paths.Exists(p => Path.GetFileName(p) == "System.Private.CoreLib.dll"),
            $"System.Private.CoreLib.dll not found in staged references: {librariesDir}");

        return paths;
    }
}
