// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;

namespace SuperPmi.Driver;

/// <summary>Runs the selected superpmi command.</summary>
internal static class SuperPmiMain
{
    public static int Run(SuperPmiSettings s)
    {
        bool success = true;
        switch (s.Mode)
        {
            case "collect":
                success = Timed("SuperPMI collect", () => new SuperPmiCollect(s).Collect());
                break;

            case "replay":
            {
                if (GetMchFiles(s) is not List<string> mchFiles)
                {
                    return 1;
                }

                success = Timed("SuperPMI replay", () =>
                {
                    Log.Info($"JIT Path: {s.JitPath}");
                    LogMchFiles(mchFiles);
                    return new SuperPmiReplay(s, mchFiles, s.JitPath).Replay();
                });
                break;
            }

            case "asmdiffs":
            {
                if (GetMchFiles(s) is not List<string> mchFiles)
                {
                    return 1;
                }

                success = Timed("SuperPMI ASM diffs", () =>
                {
                    if (s.DiffWithRelease)
                    {
                        Log.Info("Diff between Checked and Release.");
                    }

                    LogBaseDiffJits(s, mchFiles);
                    return new SuperPmiAsmDiffs(s, mchFiles, s.BaseJitPath!, s.DiffJitPath).ReplayWithAsmDiffs();
                });
                break;
            }

            case "tpdiff":
            {
                if (GetMchFiles(s) is not List<string> mchFiles)
                {
                    return 1;
                }

                success = Timed("SuperPMI throughput diff", () =>
                {
                    LogBaseDiffJits(s, mchFiles);
                    return new SuperPmiThroughputDiff(s, mchFiles, s.BaseJitPath!, s.DiffJitPath).ReplayWithThroughputDiff();
                });
                break;
            }

            case "metricdiff":
            {
                if (GetMchFiles(s) is not List<string> mchFiles)
                {
                    return 1;
                }

                success = Timed("SuperPMI metric diff", () =>
                {
                    LogBaseDiffJits(s, mchFiles);
                    return new SuperPmiMetricDiff(s, mchFiles, s.BaseJitPath!, s.DiffJitPath).ReplayWithMetricDiff();
                });
                break;
            }

            case "upload":
                Timed("SuperPMI upload", () => { SuperPmiCollections.UploadMch(s); return true; });
                break;

            case "upload-private":
                Timed("SuperPMI upload-private", () => { SuperPmiCollections.UploadPrivateMch(s); return true; });
                break;

            case "download":
                Timed("SuperPMI download", () => { SuperPmiCollections.ProcessMchFilesArg(s); return true; });
                break;

            case "list-collections":
                if (s.Local)
                {
                    SuperPmiCollections.ListCollectionsLocal(s);
                }
                else
                {
                    SuperPmiCollections.ListCollections(s);
                }

                break;

            case "merge-mch":
                success = SuperPmiCollections.MergeMch(s);
                break;

            case "summarize":
                SuperPmiSummaries.SummarizeJsonSummaries(s);
                break;

            default:
                throw new NotImplementedException(s.Mode);
        }

        return success ? 0 : 1;
    }

    private static List<string>? GetMchFiles(SuperPmiSettings s) =>
        SuperPmiCollections.GetMchFilesForReplay(SuperPmiCollections.ProcessMchFilesArg(s), s.Filter);

    private static bool Timed(string title, Func<bool> action)
    {
        DateTime beginTime = DateTime.Now;
        Log.Info(title);
        Log.Debug("------------------------------------------------------------");
        Log.Debug($"Start time: {beginTime:HH:mm:ss}");

        bool success = action();

        DateTime endTime = DateTime.Now;
        Log.Debug($"Finish time: {endTime:HH:mm:ss}");
        Log.Debug($"Elapsed time: {FormatElapsed(endTime - beginTime)}");
        return success;
    }

    /// <summary>A time span as Python prints a timedelta, e.g. "0:01:02.345678".</summary>
    public static string FormatElapsed(TimeSpan elapsed)
    {
        string days = elapsed.Days switch { 0 => "", 1 => "1 day, ", var d => $"{d} days, " };
        string text = $"{days}{elapsed.Hours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        long microseconds = elapsed.Ticks % TimeSpan.TicksPerSecond / 10;
        return microseconds == 0 ? text : $"{text}.{microseconds:000000}";
    }

    private static void LogBaseDiffJits(SuperPmiSettings s, List<string> mchFiles)
    {
        Log.Info($"Base JIT Path: {s.BaseJitPath}");
        Log.Info($"Diff JIT Path: {s.DiffJitPath}");
        LogMchFiles(mchFiles);
    }

    private static void LogMchFiles(List<string> mchFiles)
    {
        Log.Info("Using MCH files:");
        foreach (string mchFile in mchFiles)
        {
            Log.Info($"  {mchFile}");
        }
    }
}
