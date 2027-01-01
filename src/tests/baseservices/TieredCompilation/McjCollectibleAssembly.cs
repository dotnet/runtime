// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;

// Records multi-core JIT profiles and plays them back in other processes, while assemblies are loaded into collectible load contexts
public static class McjCollectibleAssembly
{
    private const int Pass = 100;
    private const string LibName = "McjCollectibleAssemblyLib";
    private const string FirstLibName = "McjCollectibleAssemblyFirstLib";

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return args[0].StartsWith("plugin") ? RunPluginScenario(args[0], args[1], args[2]) : RunUnloadScenario(args[0], args[1], args[2]);
        }

        string prefix = $"McjCollectibleAssembly.{Environment.ProcessId}.";
        try
        {
            // The names of the files do not match the names of the assemblies, so only the Resolving handlers can find them by name
            CreateLib(LibName, GetPath(prefix, LibName));
            CreateLib(FirstLibName, GetPath(prefix, FirstLibName));

            bool passed = true;
            foreach (string scenario in new[] { "plugin", "module", "context" })
            {
                string profile = prefix + scenario + ".mcj";
                File.Delete(profile);
                if (!RunProcess(scenario + "-record", profile, prefix))
                {
                    Console.WriteLine($"{scenario}: recording failed");
                    passed = false;
                    continue;
                }

                if (!HasData(profile))
                {
                    Console.WriteLine($"{scenario}: recording succeeded but the profile is missing or empty");
                    passed = false;
                    continue;
                }

                passed &= RunProcess(scenario + "-play", profile, prefix);
            }

            return passed ? Pass : 1;
        }
        finally
        {
            foreach (string file in Directory.GetFiles(Environment.CurrentDirectory, prefix + "*"))
            {
                File.Delete(file);
            }
        }
    }

    private static string GetPath(string prefix, string name) => Path.GetFullPath(prefix + name + ".bin");

    private static bool HasData(string path) => new FileInfo(path) is { Exists: true, Length: > 0 };

    private static bool RunProcess(string scenario, string profile, string prefix)
    {
        ProcessStartInfo startInfo = new(Environment.ProcessPath);
        startInfo.ArgumentList.Add(typeof(McjCollectibleAssembly).Assembly.Location);
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);
        startInfo.ArgumentList.Add(prefix);

        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";

        string trace = null;
        if (scenario == "context-play")
        {
            // The events of the assembly loader have the name of the load context
            trace = prefix + "nettrace";
            File.Delete(trace);
            startInfo.Environment["DOTNET_EnableEventPipe"] = "1";
            startInfo.Environment["DOTNET_EventPipeBufferingMode"] = "0";
            startInfo.Environment["DOTNET_EventPipeOutputPath"] = trace;
            startInfo.Environment["DOTNET_EventPipeConfig"] = "Microsoft-Windows-DotNETRuntime:4:5";
        }

        Console.WriteLine($"{scenario}: starting");
        using Process process = Process.Start(startInfo);
        // Let the test harness collect a dump of the child if it hangs.
        process.WaitForExit();
        Console.WriteLine($"{scenario}: exit code {process.ExitCode}");
        if (trace != null && !HasData(trace))
        {
            Console.WriteLine($"{scenario}: missing or empty trace file");
            return false;
        }

        return process.ExitCode == Pass;
    }

    // The application loads an assembly only into a collectible load context. The profile must not depend on it.
    private static int RunPluginScenario(string scenario, string profile, string prefix)
    {
        bool play = scenario.EndsWith("-play");
        bool resolving = false;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            resolving |= name.Name == LibName;
            return null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        StartProfile(AssemblyLoadContext.Default, profile);
        bool passed = true;
        if (play)
        {
            passed = WaitForPlayback();
        }
        else
        {
            passed = LoadLib(new AssemblyLoadContext("plugin", isCollectible: true), prefix, LibName)() == 1;
        }

        long appMethods = CountCompiledMethods(AppMethod, out int appResult);
        if (!play)
        {
            UseLastAssembly();
        }

        AssemblyLoadContext.Default.StartProfileOptimization(null);

        Console.WriteLine($"{scenario}: as expected until the measurement: {passed}, the player needed the assembly: {resolving}, the main thread compiled {appMethods} methods of the app");
        return passed && !resolving && appResult == 1 && (appMethods == 0) == play ? Pass : 1;
    }

    // The profile has the methods of an assembly in the default load context. A collectible load context is unloaded before the player
    // gets to these methods. "module": it has a copy of the assembly. "context": it has started the profile. The player must load the
    // assembly itself.
    private static int RunUnloadScenario(string scenario, string profile, string prefix)
    {
        bool play = scenario.EndsWith("-play");
        bool isStartedByCollectible = scenario.StartsWith("context");
        using ManualResetEventSlim resolving = new();
        using ManualResetEventSlim unloaded = new();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name == FirstLibName)
            {
                // The player has looked for loaded assemblies already
                resolving.Set();
                unloaded.Wait();
            }

            return name.Name is FirstLibName or LibName ? context.LoadFromAssemblyPath(GetPath(prefix, name.Name)) : null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        bool passed;
        if (play)
        {
            passed = PlayAndUnload(prefix, profile, isStartedByCollectible, resolving, out WeakReference collectible);
            for (int i = 0; i < 100 && collectible.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(10);
            }

            passed &= !collectible.IsAlive;
            unloaded.Set();
            passed &= WaitForPlayback();
        }
        else
        {
            StartProfile(isStartedByCollectible ? new AssemblyLoadContext("collectible", isCollectible: true) : AssemblyLoadContext.Default, profile);
            passed = LoadLib(AssemblyLoadContext.Default, prefix, FirstLibName)() == 1;
        }

        Func<int> run = LoadLib(AssemblyLoadContext.Default, prefix, LibName);
        long libMethods = CountCompiledMethods(run, out int libResult);
        if (!play)
        {
            UseLastAssembly();
        }

        AssemblyLoadContext.Default.StartProfileOptimization(null);

        Console.WriteLine($"{scenario}: as expected until the measurement: {passed}, the main thread compiled {libMethods} methods of the assembly");
        return passed && libResult == 1 && (libMethods == 0) == play ? Pass : 1;
    }

    private static void StartProfile(AssemblyLoadContext context, string profile)
    {
        context.SetProfileOptimizationRoot(Environment.CurrentDirectory);
        context.StartProfileOptimization(profile);
    }

    // Starts playback, and unloads the collectible load context when the player has looked for loaded assemblies. Until then, the
    // reference in this method keeps it alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool PlayAndUnload(string prefix, string profile, bool isStartedByCollectible, ManualResetEventSlim resolving, out WeakReference collectible)
    {
        AssemblyLoadContext context = new("collectible", isCollectible: true);
        if (!isStartedByCollectible)
        {
            LoadLib(context, prefix, LibName);
        }

        StartProfile(isStartedByCollectible ? context : AssemblyLoadContext.Default, profile);
        bool passed = resolving.Wait(TimeSpan.FromSeconds(50));
        collectible = new WeakReference(context, trackResurrection: true);
        context.Unload();
        return passed;
    }

    // public static int Run() => 1;
    private static void CreateLib(string name, string path)
    {
        PersistedAssemblyBuilder assembly = new(new AssemblyName(name), typeof(object).Assembly);
        TypeBuilder type = assembly.DefineDynamicModule(name).DefineType(name, TypeAttributes.Public);
        MethodBuilder run = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(int), null);
        ILGenerator il = run.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        assembly.Save(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<int> LoadLib(AssemblyLoadContext context, string prefix, string name)
        => context.LoadFromAssemblyPath(GetPath(prefix, name)).GetType(name).GetMethod("Run").CreateDelegate<Func<int>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AppMethod() => 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CountCompiledMethods(Func<int> func, out int result)
    {
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        result = func();
        return JitInfo.GetCompiledMethodCount(currentThread: true) - before;
    }

    // Nothing else in this test uses the assembly of NameValueCollection. The runtime loads it when it compiles this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type UseLastAssembly() => typeof(NameValueCollection);

    // The multi-core JIT thread goes through the profile in the recorded order. UseLastAssembly is called at the end of the recording,
    // so when the thread loads that assembly, it is done with all other methods.
    private static bool WaitForPlayback()
        => SpinWait.SpinUntil(
            () => Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "System.Collections.Specialized"),
            TimeSpan.FromMinutes(1));
}
