// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

// The ReadyToRun code of the library requires an instruction set that is disabled when the test runs, so the runtime must not use that
// code. Records a multi-core JIT profile in one process, plays it back in another one, and checks that the multi-core JIT thread
// doesn't use it either.
public static class McjInstructionSets
{
    private const int Pass = 100;

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return RunScenario(args[0], args[1]);
        }

        string profile = $"McjInstructionSets.{Environment.ProcessId}.mcj";
        try
        {
            bool passed = RunProcess("record", profile);
            passed &= File.Exists(profile);
            passed &= RunProcess("play", profile);
            return passed ? Pass : 1;
        }
        finally
        {
            File.Delete(profile);
        }
    }

    private static bool RunProcess(string scenario, string profile)
    {
        string corerun = Path.Combine(Environment.GetEnvironmentVariable("CORE_ROOT"), OperatingSystem.IsWindows() ? "corerun.exe" : "corerun");
        ProcessStartInfo startInfo = new(corerun);
        // The project file compiles the library in this directory with ReadyToRun
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "r2r", "McjInstructionSets.dll"));
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);

        startInfo.Environment[RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "DOTNET_EnableArm64Dp" : "DOTNET_EnableAVX2"] = "0";
        // Some test runs disable ReadyToRun code
        startInfo.Environment["DOTNET_ReadyToRun"] = "1";
        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";

        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        Console.WriteLine($"{scenario}: exit code {process.ExitCode}");
        return process.ExitCode == Pass;
    }

    private static int RunScenario(string scenario, string profile)
    {
        bool play = scenario == "play";

        // Compile the code used for the measurement
        CountCompiledMethods(static () => false, out _);

        ProfileOptimization.SetProfileRoot(Environment.CurrentDirectory);
        ProfileOptimization.StartProfile(profile);

        if (play && !WaitForPlayback())
        {
            Console.WriteLine($"{scenario}: the multi-core JIT thread didn't get to the end of the profile");
            return 1;
        }

        long methods = CountCompiledMethods(UseLibrary, out bool isSupported);
        if (!play)
        {
            UseLastAssembly();
        }

        // Stop, this also writes the recorded profile
        ProfileOptimization.StartProfile(null);

        Console.WriteLine($"{scenario}: the main thread compiled {methods} methods, the code of the library {(isSupported ? "uses" : "doesn't use")} the disabled instruction set");

        // While recording, the main thread compiles UseLibrary and the three methods of the library
        return !isSupported && (play ? methods == 0 : methods >= 4) ? Pass : 1;
    }

    // Use the results of all methods: if the runtime checks the image only before the eager fixups run, only the first method is wrong
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UseLibrary()
        => McjInstructionSetsLib.Method1() | McjInstructionSetsLib.Method2() | McjInstructionSetsLib.Method3();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CountCompiledMethods(Func<bool> func, out bool result)
    {
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        result = func();
        return JitInfo.GetCompiledMethodCount(currentThread: true) - before;
    }

    // Nothing else in this test uses the assembly of NameValueCollection. The runtime loads it when it compiles this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type UseLastAssembly() => typeof(NameValueCollection);

    // The multi-core JIT thread goes through the profile in the recorded order. UseLastAssembly is called at the end of the recording,
    // so when the thread loads that assembly, it is done with the methods of the library.
    private static bool WaitForPlayback()
        => SpinWait.SpinUntil(
            () => Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "System.Collections.Specialized"),
            TimeSpan.FromMinutes(1));
}
