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
using System.Threading.Tasks;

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
            if (ReachedEndOfProfile())
            {
                Console.WriteLine($"{args[0]}: the last assembly was already loaded");
                return 1;
            }

            return args[0] switch
            {
                "plugin-record" or "plugin-play" => RunPluginScenario(args[0], args[1], args[2]),
                "module-record" => RecordProfile(args[1], args[2]),
                "custom-play" or "default-play" or "module-play" or "context-play" => PlayProfile(args[0], args[1], args[2]),
                _ => throw new ArgumentException(args[0]),
            };
        }

        string prefix = $"McjCollectibleAssembly.{Environment.ProcessId}.";
        try
        {
            // Keep the generated files out of normal assembly probing.
            CreateLib(LibName, GetPath(prefix, LibName));
            CreateLib(FirstLibName, GetPath(prefix, FirstLibName));

            bool passed = RecordAndPlay(prefix, "plugin", "plugin-play");

            // Use the same recording for the positive control and all three cases without a custom binder.
            passed &= RecordAndPlay(prefix, "module", "custom-play", "default-play", "module-play", "context-play");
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

    private static bool RecordAndPlay(string prefix, string name, params string[] playbacks)
    {
        string profile = prefix + name + ".mcj";
        if (!RunProcess(name + "-record", profile, prefix))
        {
            return false;
        }

        bool passed = true;
        foreach (string playback in playbacks)
        {
            passed &= RunProcess(playback, profile, prefix);
        }

        return passed;
    }

    private static bool RunProcess(string scenario, string profile, string prefix)
    {
        bool record = scenario.EndsWith("-record");
        try
        {
            if (record)
            {
                File.Delete(profile);
            }
            else if (!HasData(profile))
            {
                Console.WriteLine($"{scenario}: missing or empty profile before playback");
                return false;
            }

            if (!RunChild(scenario, profile, prefix, record))
            {
                return false;
            }

            if (record && !HasData(profile))
            {
                Console.WriteLine($"{scenario}: missing or empty profile after recording");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{scenario}: {ex}");
            return false;
        }
    }

    private static bool RunChild(string scenario, string profile, string prefix, bool record)
    {
        ProcessStartInfo startInfo = new(Environment.ProcessPath);
        startInfo.ArgumentList.Add(typeof(McjCollectibleAssembly).Assembly.Location);
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);
        startInfo.ArgumentList.Add(prefix);

        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";

        // Don't overwrite the profile between playbacks.
        startInfo.Environment["DOTNET_MultiCoreJitNoProfileGather"] = record ? "0" : "1";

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
        if (trace is not null && !HasData(trace))
        {
            Console.WriteLine($"{scenario}: missing or empty trace file");
            return false;
        }

        return process.ExitCode == Pass;
    }

    // Recording in a collectible context must skip the plugin but still record methods in the default context.
    private static int RunPluginScenario(string scenario, string profile, string prefix)
    {
        bool play = scenario.EndsWith("-play");
        bool pluginRequested = false;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            if (string.Equals(name.Name, LibName, StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref pluginRequested, true);
            }

            return null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        AssemblyLoadContext context = play ? AssemblyLoadContext.Default : new AssemblyLoadContext("plugin", isCollectible: true);
        StartProfile(context, profile);
        bool passed;
        if (play)
        {
            // Stop waiting if the player tries to resolve the plugin. Playback cannot continue in that case.
            passed = SpinWait.SpinUntil(() => Volatile.Read(ref pluginRequested) || ReachedEndOfProfile(), TimeSpan.FromMinutes(1));
        }
        else
        {
            passed = LoadLib(context, prefix, LibName)() == 1;
        }

        long appMethods = CountCompiledMethods(AppMethod, out int appResult);
        if (!play)
        {
            UseLastAssembly();
        }

        context.StartProfileOptimization(null);

        if (play)
        {
            passed &= !Volatile.Read(ref pluginRequested);
            if (IsLibLoadedInDefaultContext())
            {
                Console.WriteLine($"{scenario}: the plugin was loaded into the default context");
                return 1;
            }
        }

        Console.WriteLine($"{scenario}: as expected until the measurement: {passed}, Default.Resolving raised for the plugin: {pluginRequested}, the main thread compiled {appMethods} methods of the app");
        return passed && appResult == 1 && (appMethods == 0) == play ? Pass : 1;
    }

    // Record a default-context method, a custom-context dependency and a marker, in that order.
    private static int RecordProfile(string profile, string prefix)
    {
        AssemblyLoadContext context = new("custom");
        CountCompiledMethods(static () => 0, out _);
        StartProfile(context, profile);
        Func<int> first = LoadLib(AssemblyLoadContext.Default, prefix, FirstLibName);
        bool passed = CountCompiledMethods(first, out int result) > 0 && result == 1;
        passed &= LoadLib(context, prefix, LibName)() == 1;
        UseLastAssembly();
        context.StartProfileOptimization(null);
        return passed ? Pass : 1;
    }

    // Only the non-collectible custom context can supply the second assembly. The other players
    // must stop after the first method without asking the default context for the second assembly.
    private static int PlayProfile(string scenario, string profile, string prefix)
    {
        bool custom = scenario == "custom-play";
        bool unload = scenario is "module-play" or "context-play";
        bool requested = false;
        TaskCompletionSource<Thread> resolving = new();
        TaskCompletionSource unloaded = unload ? new() : null;
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name == FirstLibName)
            {
                // The player has looked for loaded assemblies already.
                resolving.TrySetResult(Thread.CurrentThread);
                unloaded?.Task.Wait();
                return context.LoadFromAssemblyPath(GetPath(prefix, FirstLibName));
            }

            if (string.Equals(name.Name, LibName, StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref requested, true);
            }

            return null;
        };

        CountCompiledMethods(static () => 0, out _);
        try
        {
            Func<int> second = null;
            if (unload)
            {
                try
                {
                    if (!WaitForUnload(scenario, prefix, profile, resolving.Task))
                    {
                        return 1;
                    }
                }
                finally
                {
                    unloaded.SetResult();
                }
            }
            else
            {
                AssemblyLoadContext context = custom ? new AssemblyLoadContext("custom") : AssemblyLoadContext.Default;
                if (custom)
                {
                    second = LoadLib(context, prefix, LibName);
                }

                StartProfile(context, profile);
            }

            // Check for unexpected requests only after the player has finished.
            if (!SpinWait.SpinUntil(() => resolving.Task.IsCompleted && !resolving.Task.Result.IsAlive, TimeSpan.FromMinutes(1)))
            {
                Console.WriteLine(!resolving.Task.IsCompleted
                    ? $"{scenario}: the player didn't request the first assembly"
                    : $"{scenario}: the player didn't finish playback");
                return 1;
            }

            Func<int> first = LoadLib(AssemblyLoadContext.Default, prefix, FirstLibName);
            long methods = CountCompiledMethods(first, out int result);
            bool reachedEnd = ReachedEndOfProfile();
            bool defaultRequested = Volatile.Read(ref requested);
            Console.WriteLine($"{scenario}: reached the end: {reachedEnd}, Default.Resolving raised for the second assembly: {defaultRequested}, " +
                $"the main thread compiled {methods} methods of the first assembly");

            if (IsLibLoadedInDefaultContext())
            {
                Console.WriteLine($"{scenario}: the second assembly was loaded into the default context");
                return 1;
            }

            if (second is not null && (CountCompiledMethods(second, out int secondResult) != 0 || secondResult != 1))
            {
                Console.WriteLine($"{scenario}: the player didn't compile the second method");
                return 1;
            }

            return result == 1 && methods == 0 && !defaultRequested && reachedEnd == custom ? Pass : 1;
        }
        finally
        {
            AssemblyLoadContext.Default.StartProfileOptimization(null);
        }
    }

    // A matching assembly on the probing path can load without raising Resolving.
    private static bool IsLibLoadedInDefaultContext()
        => Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a =>
            string.Equals(a.GetName().Name, LibName, StringComparison.OrdinalIgnoreCase) &&
            AssemblyLoadContext.GetLoadContext(a) == AssemblyLoadContext.Default);

    private static void StartProfile(AssemblyLoadContext context, string profile)
    {
        context.SetProfileOptimizationRoot(Environment.CurrentDirectory);
        context.StartProfileOptimization(profile);
    }

    private static bool WaitForUnload(string scenario, string prefix, string profile, Task resolving)
    {
        if (!PlayAndUnload(prefix, profile, scenario == "module-play", resolving, out WeakReference collectible))
        {
            Console.WriteLine($"{scenario}: the player didn't request the first assembly");
            return false;
        }

        for (int i = 0; i < 100 && collectible.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(10);
        }

        if (collectible.IsAlive)
        {
            Console.WriteLine($"{scenario}: the load context didn't unload");
            return false;
        }

        return true;
    }

    // Starts playback, and unloads the collectible load context when the player has looked for loaded assemblies. Until then, the
    // reference in this method keeps it alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool PlayAndUnload(string prefix, string profile, bool preload, Task resolving, out WeakReference collectible)
    {
        AssemblyLoadContext context = new("collectible", isCollectible: true);
        if (preload)
        {
            LoadLib(context, prefix, LibName);
        }

        StartProfile(context, profile);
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
    private static bool ReachedEndOfProfile()
        => Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "System.Collections.Specialized");
}
