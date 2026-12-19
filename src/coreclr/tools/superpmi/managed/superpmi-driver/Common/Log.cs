// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace SuperPmi.Driver;

internal enum LogLevel
{
    Debug = 10,
    Info = 20,
    Warning = 30,
    Error = 40,
    Critical = 50,
}

/// <summary>
/// Logging: "[HH:MM:SS] message" lines on stdout at the console level
/// (INFO by default), and every line (DEBUG and up) in the log file, if there is one.
/// </summary>
internal static class Log
{
    private static readonly object s_gate = new();
    private static StreamWriter? s_file;

    public static LogLevel ConsoleLevel { get; set; } = LogLevel.Info;

    public static string? FilePath { get; private set; }

    public static void Debug(string message) => Write(LogLevel.Debug, message);
    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warning(string message) => Write(LogLevel.Warning, message);
    public static void Error(string message) => Write(LogLevel.Error, message);
    public static void Critical(string message) => Write(LogLevel.Critical, message);

    public static void Write(LogLevel level, string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (s_gate)
        {
            if (level >= ConsoleLevel)
            {
                Console.Out.WriteLine(line);
            }

            s_file?.WriteLine(line);
        }
    }

    /// <summary>Parses a -log_level value (CRITICAL, ERROR, WARNING, INFO, DEBUG), case-insensitively.</summary>
    public static LogLevel ParseLevel(string? value) => value?.ToUpperInvariant() switch
    {
        null or "" => LogLevel.Info,
        "CRITICAL" => LogLevel.Critical,
        "ERROR" => LogLevel.Error,
        "WARNING" => LogLevel.Warning,
        "INFO" => LogLevel.Info,
        "DEBUG" => LogLevel.Debug,
        _ => throw new SpmiException($"Unknown log_level {value}. Supported: CRITICAL, ERROR, WARNING, INFO, DEBUG"),
    };

    public static void OpenFile(string path)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        lock (s_gate)
        {
            s_file?.Dispose();
            s_file = new StreamWriter(path, append: true) { AutoFlush = true };
            FilePath = path;
        }
    }

    /// <summary>Writes the file's (trimmed) lines to the log between markers; nothing if the file doesn't exist.</summary>
    public static void WriteFile(string path, LogLevel level = LogLevel.Debug)
    {
        if (!File.Exists(path))
        {
            return;
        }

        Write(level, $"============== Contents of {path}");
        foreach (string line in File.ReadLines(path))
        {
            Write(level, line.Trim());
        }

        Write(level, $"============== End contents of {path}");
    }
}
