// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Tests that a PGO text file written with DOTNET_WritePGOData=1 is used, and kept, by a run with DOTNET_ReadPGOData=1.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

using Xunit;

public static class ReadTextProfile
{
    private const int Pass = 100;

    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            // Subprocess
            for (int i = 0; i < 100; i++)
                ProfiledMethod(i);
            return Pass;
        }

        string directory = Directory.CreateTempSubdirectory(nameof(ReadTextProfile)).FullName;
        try
        {
            string profile = Path.Combine(directory, "pgo.txt");
            string jitOutput = Path.Combine(directory, "jit.txt");

            RunSubprocess(profile,
                ("DOTNET_WritePGOData", "1"),
                ("DOTNET_TieredCompilation", "1"),
                ("DOTNET_TieredPGO_InstrumentOnlyHotCode", "0"));
            string written = File.ReadAllText(profile);
            Assert.Contains(nameof(ProfiledMethod), written);

            // The file is not read when dynamic PGO is enabled
            RunSubprocess(profile,
                ("DOTNET_ReadPGOData", "1"),
                ("DOTNET_TieredPGO", "0"),
                ("DOTNET_TieredCompilation", "0"),
                ("DOTNET_JitStdOutFile", jitOutput),
                ("DOTNET_JitDisasmSummary", "1"));
            Assert.Equal(written, File.ReadAllText(profile));
            Assert.Contains("Textual PGO", File.ReadLines(jitOutput).First(line => line.Contains(nameof(ProfiledMethod))));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        return Pass;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ProfiledMethod(int value) => value % 3 == 0 ? value * 2 : value + 1;

    private static void RunSubprocess(string profile, params (string Name, string Value)[] variables)
    {
        var startInfo = new ProcessStartInfo(Environment.ProcessPath, [typeof(ReadTextProfile).Assembly.Location, "subprocess"]);
        startInfo.Environment["DOTNET_PGODataPath"] = profile;
        foreach ((string name, string value) in variables)
            startInfo.Environment[name] = value;

        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        Assert.Equal(Pass, process.ExitCode);
    }
}
