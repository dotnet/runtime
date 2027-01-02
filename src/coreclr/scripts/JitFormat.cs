// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Installs and runs jit-format over the JIT sources for all configurations.

#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false

using System.CommandLine;
using System.Diagnostics;

var archOption = new Option<string?>("--arch", "-a") { Description = "architecture to run jit-format on" };
var osOption = new Option<string?>("--os", "-o") { Description = "operating system" };
var runtimeOption = new Option<string?>("--runtime", "-r") { Description = "full path to runtime repo root" };
var crossOption = new Option<bool>("--cross") { Description = "do cross builds on Linux" };
var jitutilsOption = new Option<string?>("--jitutils", "-j")
{
    Description = "full path to built jitutils repo root. Uses this instead of downloading bootstrap.sh/cmd and cloning/building jitutils.",
};

var rootCommand = new RootCommand("Installs and runs jit-format over the JIT sources for all configurations.")
{
    archOption, osOption, runtimeOption, crossOption, jitutilsOption,
};
rootCommand.TreatUnmatchedTokensAsErrors = false;
rootCommand.SetAction(async (result, cancellationToken) =>
{
    if (result.UnmatchedTokens.Count != 0)
    {
        Log($"Ignoring argument(s): {string.Join(",", result.UnmatchedTokens)}");
    }

    string? runtimeArg = result.GetValue(runtimeOption), platform = result.GetValue(osOption), arch = result.GetValue(archOption), jitutilsArg = result.GetValue(jitutilsOption);
    bool cross = result.GetValue(crossOption);
    if (runtimeArg is null)
    {
        Log("Specify --runtime");
        return -1;
    }

    if (platform is null)
    {
        Log("Specify --os");
        return -1;
    }

    if (arch is null)
    {
        Log("Specify --arch");
        return -1;
    }

    if (cross && platform != "linux")
    {
        Log("--cross is only valid with -os linux");
        return -1;
    }

    string? jitutilsRoot = null;
    if (jitutilsArg is not null)
    {
        jitutilsRoot = FullPath(jitutilsArg);
        if (!Directory.Exists(jitutilsRoot))
        {
            Log("Bad path to jitutils");
            return -1;
        }
    }

    string runtime = FullPath(runtimeArg);
    if (!Directory.Exists(runtime))
    {
        Log("Bad runtime path");
        return -1;
    }

    // Download formatting tools clang-format and clang-tidy and add them to PATH
    string formattingScriptFolder = Path.Combine(runtime, "eng", "formatting");
    if (!Directory.Exists(formattingScriptFolder))
    {
        Log("Bad runtime path: eng/formatting directory not found");
        return -1;
    }

    string[] downloadToolsCommand = platform == "windows"
        ? ["powershell", Path.Combine(formattingScriptFolder, "download-tools.ps1")]
        : [Path.Combine(formattingScriptFolder, "download-tools.sh")];
    if (Run(downloadToolsCommand) != 0)
    {
        Log("Formatting tool download failed");
        return -1;
    }

    PrependToPath(Path.Combine(runtime, "artifacts", "tools"));

    DirectoryInfo tempDirectory = Directory.CreateTempSubdirectory();
    try
    {
        if (jitutilsRoot is not null)
        {
            Log("--jitutils passed: not downloading bootstrap.cmd/sh and cloning/building jitutils repo");
        }
        else
        {
            string bootstrapFileName = platform == "windows" ? "bootstrap.cmd" : "bootstrap.sh";
            string bootstrapUrl = "https://raw.githubusercontent.com/dotnet/jitutils/main/" + bootstrapFileName;
            string bootstrapPath = Path.Combine(tempDirectory.FullName, bootstrapFileName);
            Log($"Download: {bootstrapUrl} -> {bootstrapPath}");
            using (var httpClient = new HttpClient())
            {
                await File.WriteAllBytesAsync(bootstrapPath, await httpClient.GetByteArrayAsync(bootstrapUrl, cancellationToken), cancellationToken);
            }

            if (platform == "windows")
            {
                // The script is downloaded with Unix line endings; cmd needs Windows ones.
                Log($"Convert {bootstrapPath} to Windows line endings");
                File.WriteAllText(bootstrapPath, File.ReadAllText(bootstrapPath).Replace("\n", "\r\n"));
            }

            if (platform is "linux" or "osx")
            {
                Log("Making bootstrap executable");
                File.SetUnixFileMode(bootstrapPath, (UnixFileMode)0b111_101_001);
            }

            string[] bootstrapCommand = platform == "windows" ? [bootstrapPath] : ["bash", bootstrapPath];
            Log($"Running: {string.Join(" ", bootstrapCommand)}");
            if (Run(bootstrapCommand, tempDirectory.FullName) != 0)
            {
                Log("Bootstrap failed");
                return -1;
            }

            jitutilsRoot = Path.Combine(tempDirectory.FullName, "jitutils");
        }

        string jitutilsBin = Path.Combine(jitutilsRoot, "bin");
        if (!Directory.Exists(jitutilsBin))
        {
            Log("jitutils not built!");
            return -1;
        }

        PrependToPath(jitutilsBin);

        string jitFormat = Path.Combine(jitutilsBin, platform == "windows" ? "jit-format.exe" : "jit-format");
        if (!File.Exists(jitFormat))
        {
            Log("jit-format not found");
            return -1;
        }

        string errorMessage = "";
        int returnCode = 0;
        foreach (string build in (string[])["Checked", "Debug", "Release"])
        {
            foreach (string project in (string[])["dll", "standalone", "crossgen"])
            {
                string[] options = ["-a", arch, "-b", build, "-o", platform, "-r", runtime, "--verbose", "--projects", project];
                string[] command = [jitFormat, .. options, .. cross ? ["--cross"] : Array.Empty<string>()];
                Log($"Running: {string.Join(" ", command)}");
                int errorCode = Run(command);
                if (errorCode != 0)
                {
                    errorMessage += $"\tjit-format -a {arch} -b {build} -o {platform} -r <absolute-path-to-runtime-root> --verbose --fix --projects {project}\n";
                    returnCode = errorCode;

                    // Fix mode doesn't return an error, so we have to run the build, then run with --fix to generate
                    // the patch. This means that it is likely only the first run of jit-format will return a formatting
                    // failure. With -2, clang-tidy doesn't need to run again.
                    Run(errorCode == -2 ? [jitFormat, "--fix", "--untidy", .. options] : [jitFormat, "--fix", .. options]);
                }
            }
        }

        if (returnCode != 0)
        {
            string patchFilePath = Path.Combine(runtime, "format.patch");
            Log($"Creating patch file {patchFilePath}");
            var startInfo = new ProcessStartInfo("git", ["diff", "--patch", "-U20", "--", Path.Combine(runtime, "src", "coreclr", "jit")])
            {
                WorkingDirectory = runtime,
                RedirectStandardOutput = true,
            };
            using (Process git = Process.Start(startInfo)!)
            using (FileStream patchFile = File.Create(patchFilePath))
            {
                await git.StandardOutput.BaseStream.CopyToAsync(patchFile, cancellationToken);
                await git.WaitForExitAsync(cancellationToken);
            }

            Log("There were errors in formatting. Please run jit-format locally with: \n");
            Log(errorMessage);
            Log("\nOr download and apply generated patch:");
            Log("1. From the GitHub 'Checks' page on the Pull Request, click on the Summary link.");
            Log("2. Scroll to the bottom of the page to the Artifacts section.");
            Log("3. Artifacts are located in alphabetical order, target artifact name is");
            Log("   'format.<OS>.patch.'. Find appropriate format patch artifact.");
            Log("4. Download the artifact.");
            Log("5. Unzip the patch file.");
            Log("6. git apply format.patch");

            if (Environment.GetEnvironmentVariable("GITHUB_RUN_ID") is not null)
            {
                Console.WriteLine("::error ::Format job found errors, please apply the format patch.");
            }
        }

        return returnCode;
    }
    finally
    {
        try
        {
            tempDirectory.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
});

return await rootCommand.Parse(args).InvokeAsync();

static void Log(string message) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

static string FullPath(string path)
{
    if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
    {
        path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
    }

    return Path.GetFullPath(path);
}

static void PrependToPath(string directory) =>
    Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));

static int Run(string[] command, string? workingDirectory = null)
{
    var startInfo = new ProcessStartInfo(command[0], command[1..]) { WorkingDirectory = workingDirectory ?? "" };
    using Process process = Process.Start(startInfo)!;
    process.WaitForExit();
    return process.ExitCode;
}
