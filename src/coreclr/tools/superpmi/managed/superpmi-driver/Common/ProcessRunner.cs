// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SuperPmi.Driver;

internal readonly record struct CommandResult(int ExitCode, string Stdout, string Stderr);

/// <summary>Running processes: echoing, logging or capturing their output.</summary>
internal static class ProcessRunner
{
    /// <summary>
    /// Runs a command, echoing its output to the console. With <paramref name="outputFile"/>, stderr is merged into
    /// stdout and every line is also appended to the file (and the returned output is empty).
    /// <paramref name="environment"/> entries are added to (or, with a null value, removed from) the inherited environment.
    /// </summary>
    public static CommandResult RunCommand(
        IReadOnlyList<string> command,
        string? workingDirectory = null,
        bool exitOnFail = false,
        string? outputFile = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        TimeSpan? timeout = null)
    {
        Console.WriteLine("Running: " + string.Join(" ", command));
        if (environment is { Count: > 0 })
        {
            Console.WriteLine("  with environment:");
            foreach ((string name, string? value) in environment)
            {
                Console.WriteLine($"    {name}={value}");
            }
        }

        ProcessStartInfo startInfo = CreateStartInfo(command, workingDirectory, environment);
        using Process process = Process.Start(startInfo)!;
        using Timer? timer = timeout is { } t ? new Timer(_ => Kill(process), null, t, Timeout.InfiniteTimeSpan) : null;

        string stdout = "", stderr = "";
        if (outputFile is not null)
        {
            using StreamWriter log = new(outputFile, append: true) { AutoFlush = true };
            object gate = new();
            void Echo(string? line)
            {
                if (line is null)
                {
                    return;
                }

                lock (gate)
                {
                    string trimmed = line.Trim();
                    Console.WriteLine(trimmed);
                    log.Write(trimmed + "\n");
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

        return new CommandResult(process.ExitCode, stdout, stderr);
    }

    /// <summary>Runs a command with stderr merged into stdout, logging "Invoking: ..." and each output line at <paramref name="level"/>.</summary>
    public static int RunAndLog(IReadOnlyList<string> command, LogLevel level = LogLevel.Debug, string? workingDirectory = null) =>
        RunAndLogReturnOutput(command, level, workingDirectory).ExitCode;

    /// <summary>Like <see cref="RunAndLog"/>, also returning the output lines.</summary>
    public static (int ExitCode, List<string> Output) RunAndLogReturnOutput(
        IReadOnlyList<string> command,
        LogLevel level = LogLevel.Debug,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        Log.Write(level, "Invoking: " + string.Join(" ", command));
        (int exitCode, string output) = RunMerged(command, workingDirectory, environment);
        List<string> lines = [.. output.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];
        foreach (string line in lines)
        {
            Log.Write(level, line);
        }

        return (exitCode, lines);
    }

    /// <summary>Runs a command quietly, returning its exit code and its stdout and stderr interleaved as they were written.</summary>
    public static (int ExitCode, string Output) RunMerged(
        IReadOnlyList<string> command,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        ProcessStartInfo startInfo = CreateStartInfo(command, workingDirectory, environment);
        using Process process = Process.Start(startInfo)!;
        StringBuilder output = new();
        object gate = new();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) output.Append(e.Data).Append('\n'); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) output.Append(e.Data).Append('\n'); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        return (process.ExitCode, output.ToString());
    }

    /// <summary>Runs a command asynchronously, capturing stdout and stderr separately (for the parallel replays).</summary>
    public static async Task<CommandResult> RunCapturedAsync(
        IReadOnlyList<string> command,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(command, workingDirectory, environment);
        using Process process = Process.Start(startInfo)!;
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return new CommandResult(process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    /// <summary>Runs <paramref name="action"/> over the items with at most <paramref name="parallelism"/> running at once.</summary>
    public static void RunToCompletion<T>(IReadOnlyList<T> items, int parallelism, Func<string, T, Task> action, bool verbose = false)
    {
        using SemaphoreSlim slots = new(Math.Max(1, parallelism));
        Task[] tasks = items.Select(async (item, index) =>
        {
            await slots.WaitAsync().ConfigureAwait(false);
            try
            {
                await action(verbose ? $"[{index + 1}:{items.Count}]: " : "", item).ConfigureAwait(false);
            }
            finally
            {
                slots.Release();
            }
        }).ToArray();
        Task.WaitAll(tasks);
    }

    /// <summary>Runs a command capturing stdout; stderr goes to the console's stderr.</summary>
    public static (int ExitCode, string Stdout) RunForStdout(IReadOnlyList<string> command, string? workingDirectory = null)
    {
        CommandResult result = RunCapturedAsync(command, workingDirectory).GetAwaiter().GetResult();
        if (result.Stderr.Length != 0)
        {
            Console.Error.Write(result.Stderr);
        }

        return (result.ExitCode, result.Stdout);
    }

    private static ProcessStartInfo CreateStartInfo(IReadOnlyList<string> command, string? workingDirectory, IReadOnlyDictionary<string, string?>? environment)
    {
        ProcessStartInfo startInfo = new(command[0])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? "",
        };
        foreach (string argument in command.Skip(1))
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach ((string name, string? value) in environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(name);
                }
                else
                {
                    startInfo.Environment[name] = value;
                }
            }
        }

        return startInfo;
    }

    private static void Kill(Process process)
    {
        Console.WriteLine("  Timeout reached; killing process");
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
    }
}
