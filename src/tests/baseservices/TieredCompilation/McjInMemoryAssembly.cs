// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;

// Records a multi-core JIT profile in one process and plays it back in another one. Checks that the methods of an assembly that
// was loaded from memory are compiled by the background thread, and that playback goes on if that assembly is not loaded.
public static class McjInMemoryAssembly
{
    private const int Pass = 100;
    private const string LibName = "McjInMemoryAssemblyLib";

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return RunScenario(args[0], args[1], args[2]);
        }

        string profile = $"McjInMemoryAssembly.{Environment.ProcessId}.mcj";
        string lib = $"McjInMemoryAssembly.{Environment.ProcessId}.bin";
        try
        {
            // The name of the file does not match the name of the assembly, so the assembly can't be found by name
            CreateLib(lib);

            bool passed = true;

            // An assembly loaded from memory, in the default and in a custom load context
            foreach (string scenario in new[] { "default", "custom" })
            {
                File.Delete(profile);
                passed &= RunProcess(scenario + "-record", profile, lib);
                passed &= File.Exists(profile);
                passed &= RunProcess(scenario + "-play", profile, lib);
            }

            // The assembly in the profile is loaded after playback, or it is collectible this time
            passed &= RunProcess("late-play", profile, lib);
            passed &= RunProcess("collectible-play", profile, lib);

            // The recording has a collectible assembly
            File.Delete(profile);
            passed &= RunProcess("collectible-record", profile, lib);
            passed &= RunProcess("collectible-play", profile, lib);

            return passed ? Pass : 1;
        }
        finally
        {
            File.Delete(lib);
            File.Delete(profile);
        }
    }

    private static bool RunProcess(string scenario, string profile, string lib)
    {
        string corerun = Path.Combine(Environment.GetEnvironmentVariable("CORE_ROOT"), OperatingSystem.IsWindows() ? "corerun.exe" : "corerun");
        ProcessStartInfo startInfo = new(corerun);
        startInfo.ArgumentList.Add(typeof(McjInMemoryAssembly).Assembly.Location);
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);
        startInfo.ArgumentList.Add(lib);

        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";
        if (scenario.EndsWith("-play"))
        {
            // Don't replace the profile, so that later scenarios play back the recorded one
            startInfo.Environment["DOTNET_MultiCoreJitNoProfileGather"] = "1";
        }

        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        Console.WriteLine($"{scenario}: exit code {process.ExitCode}");
        return process.ExitCode == Pass;
    }

    private static int RunScenario(string scenario, string profile, string lib)
    {
        bool play = scenario.EndsWith("-play");
        bool late = scenario.StartsWith("late");
        AssemblyLoadContext context = scenario.StartsWith("default")
            ? AssemblyLoadContext.Default
            : new AssemblyLoadContext("custom", isCollectible: scenario.StartsWith("collectible"));

        bool libResolving = false;
        context.Resolving += (_, name) =>
        {
            libResolving |= name.Name == LibName;
            return null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        Func<int> libRun = late ? null : LoadLib(context, lib);

        ProfileOptimization.SetProfileRoot(Environment.CurrentDirectory);
        ProfileOptimization.StartProfile(profile);

        if (play)
        {
            WaitForPlayback();
        }

        libRun ??= LoadLib(context, lib);
        long libMethods = CountCompiledMethods(libRun, out int libResult);
        long appMethods = CountCompiledMethods(AppMethod, out int appResult);

        // Stop, this also writes the recorded profile
        ProfileOptimization.StartProfile(null);

        Console.WriteLine($"{scenario}: the main thread compiled {libMethods} methods of the library, {appMethods} methods of the app");

        bool libPlayedBack = scenario is "default-play" or "custom-play";
        bool passed = libResult == 3 && appResult == 1 && !libResolving;
        passed &= libPlayedBack ? libMethods == 0 : libMethods != 0;
        passed &= !play || appMethods == 0;
        return passed ? Pass : 1;
    }

    // public static int Run() => Generic<int>(1) + Generic<string>(null) + Method();
    private static void CreateLib(string path)
    {
        PersistedAssemblyBuilder assembly = new(new AssemblyName(LibName), typeof(object).Assembly);
        TypeBuilder type = assembly.DefineDynamicModule(LibName).DefineType(LibName, TypeAttributes.Public);

        MethodBuilder method = type.DefineMethod("Method", MethodAttributes.Private | MethodAttributes.Static, typeof(int), null);
        method.SetImplementationFlags(MethodImplAttributes.NoInlining);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        MethodBuilder generic = type.DefineMethod("Generic", MethodAttributes.Private | MethodAttributes.Static);
        generic.SetParameters(generic.DefineGenericParameters("T"));
        generic.SetReturnType(typeof(int));
        generic.SetImplementationFlags(MethodImplAttributes.NoInlining);
        il = generic.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        MethodBuilder run = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(int), null);
        il = run.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Call, generic.MakeGenericMethod(typeof(int)));
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Call, generic.MakeGenericMethod(typeof(string)));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Call, method);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ret);

        type.CreateType();
        assembly.Save(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<int> LoadLib(AssemblyLoadContext context, string path)
    {
        Assembly assembly = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(path)));
        return assembly.GetType(LibName).GetMethod("Run").CreateDelegate<Func<int>>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AppMethod() => 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CountCompiledMethods(Func<int> func, out int result)
    {
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        result = func();
        return JitInfo.GetCompiledMethodCount(currentThread: true) - before;
    }

    // Waits until the other threads have not compiled anything for a while
    private static void WaitForPlayback()
    {
        long last = -1;
        for (int i = 0; i < 60; i++)
        {
            Thread.Sleep(500);
            long current = JitInfo.GetCompiledMethodCount() - JitInfo.GetCompiledMethodCount(currentThread: true);
            if (current != 0 && current == last)
            {
                return;
            }

            last = current;
        }
    }
}
