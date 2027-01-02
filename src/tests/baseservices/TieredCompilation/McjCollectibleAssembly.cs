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
            return args[0] switch
            {
                "plugin-record" or "plugin-play" => RunPluginScenario(args[0], args[1], args[2]),
                "player-control" or "player-play" => RunPlayerScenario(args[0], args[1], args[2]),
                _ => RunUnloadScenario(args[0], args[1], args[2]),
            };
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
                    passed = false;
                    continue;
                }

                if (!HasData(profile))
                {
                    Console.WriteLine($"{scenario}: missing or empty profile after recording");
                    passed = false;
                    continue;
                }

                if (scenario == "module")
                {
                    // Play the same profile with a live non-collectible and a live collectible context.
                    passed &= RunProcess("player-control", profile, prefix);
                    passed &= RunProcess("player-play", profile, prefix);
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

        // Don't overwrite the profile between playbacks.
        startInfo.Environment["DOTNET_MultiCoreJitNoProfileGather"] = scenario.EndsWith("-record") ? "0" : "1";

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

    // StartProfileOptimization substitutes the default binder for a collectible context. To exercise
    // the native checks, pass the actual binder and keep its context alive for the whole child process.
    private static AssemblyLoadContext s_profileContext;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nativeAssemblyLoadContext")]
    private static extern ref IntPtr GetBinder(AssemblyLoadContext context);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "StartProfile")]
    private static extern void StartNativeProfile(AssemblyLoadContext _, string profile, IntPtr binder);

    private static void StartProfileWithBinder(AssemblyLoadContext context, string profile)
    {
        s_profileContext = context;
        IntPtr binder = GetBinder(s_profileContext);
        if (binder == IntPtr.Zero)
        {
            throw new InvalidOperationException("Expected a live assembly binder");
        }

        context.SetProfileOptimizationRoot(Environment.CurrentDirectory);
        StartNativeProfile(null, profile, binder);
    }

    // Record in the plugin's own load context. Other contexts would already be filtered out.
    // Playback must still reach AppMethod when the plugin isn't loaded.
    private static int RunPluginScenario(string scenario, string profile, string prefix)
    {
        bool play = scenario.EndsWith("-play");
        bool pluginRequested = false;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            if (name.Name == LibName)
            {
                Volatile.Write(ref pluginRequested, true);
            }

            return null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        AssemblyLoadContext context = play ? AssemblyLoadContext.Default : new AssemblyLoadContext("plugin", isCollectible: true);
        bool passed;
        if (play)
        {
            StartProfile(context, profile);
            // Stop waiting if the player tries to resolve the plugin. Playback cannot continue in that case.
            passed = SpinWait.SpinUntil(() => Volatile.Read(ref pluginRequested) || ReachedEndOfProfile(), TimeSpan.FromMinutes(1))
                && !Volatile.Read(ref pluginRequested);
        }
        else
        {
            StartProfileWithBinder(context, profile);
            passed = LoadLib(context, prefix, LibName)() == 1;
        }

        long appMethods = CountCompiledMethods(AppMethod, out int appResult);
        if (!play)
        {
            UseLastAssembly();
        }

        context.StartProfileOptimization(null);

        Console.WriteLine($"{scenario}: as expected until the measurement: {passed}, the player needed the assembly: {pluginRequested}, the main thread compiled {appMethods} methods of the app");
        return passed && appResult == 1 && (appMethods == 0) == play ? Pass : 1;
    }

    // The second assembly is already loaded in the profile's context. The player should match it
    // and reach the end of the profile only if it isn't collectible.
    private static int RunPlayerScenario(string scenario, string profile, string prefix)
    {
        bool collectible = scenario == "player-play";
        AssemblyLoadContext context = new("player", isCollectible: collectible);
        LoadLib(context, prefix, LibName);
        Thread player = null;
        AssemblyLoadContext.Default.Resolving += (alc, name) =>
        {
            if (name.Name == FirstLibName)
            {
                Assembly assembly = alc.LoadFromAssemblyPath(GetPath(prefix, FirstLibName));
                Volatile.Write(ref player, Thread.CurrentThread);
                return assembly;
            }

            return null;
        };

        CountCompiledMethods(static () => 0, out _);
        StartProfileWithBinder(context, profile);
        try
        {
            // Wait for the player to exit before checking how far it got through the profile.
            if (!SpinWait.SpinUntil(() => Volatile.Read(ref player) is { IsAlive: false }, TimeSpan.FromMinutes(1)))
            {
                Console.WriteLine(player is null
                    ? $"{scenario}: the player didn't request the first assembly"
                    : $"{scenario}: the player didn't finish playback");
                return 1;
            }

            Func<int> run = LoadLib(AssemblyLoadContext.Default, prefix, FirstLibName);
            long methods = CountCompiledMethods(run, out int result);
            bool reachedEnd = ReachedEndOfProfile();
            Console.WriteLine($"{scenario}: reached the end: {reachedEnd}, the main thread compiled {methods} methods of the first assembly");
            return result == 1 && methods == 0 && reachedEnd != collectible ? Pass : 1;
        }
        finally
        {
            context.StartProfileOptimization(null);
        }
    }

    // Record the first assembly in the default context and the second in a custom context.
    // Play back the profile in a collectible context, with ("module") or without ("context") a copy of
    // the second assembly. After unloading, the player must try to resolve it without using the old module or binder.
    private static int RunUnloadScenario(string scenario, string profile, string prefix)
    {
        bool play = scenario.EndsWith("-play");
        using ManualResetEventSlim resolving = new();
        using ManualResetEventSlim unloaded = new();
        using ManualResetEventSlim requested = new();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name == FirstLibName)
            {
                // The player has looked for loaded assemblies already.
                resolving.Set();
                unloaded.Wait();
                return context.LoadFromAssemblyPath(GetPath(prefix, FirstLibName));
            }

            if (name.Name == LibName && unloaded.IsSet)
            {
                requested.Set();
            }

            return null;
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        AssemblyLoadContext recording = null;
        if (play)
        {
            try
            {
                if (!PlayAndUnload(prefix, profile, scenario.StartsWith("module"), resolving, out WeakReference collectible))
                {
                    Console.WriteLine($"{scenario}: the player didn't request the first assembly");
                    return 1;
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
                    return 1;
                }
            }
            finally
            {
                unloaded.Set();
            }

            // The second assembly isn't available in the default context, so playback stops at this request.
            if (!requested.Wait(TimeSpan.FromMinutes(1)))
            {
                Console.WriteLine($"{scenario}: the player didn't request the second assembly");
                return 1;
            }
        }
        else
        {
            recording = new AssemblyLoadContext("custom");
            StartProfile(recording, profile);
        }

        Func<int> run = LoadLib(AssemblyLoadContext.Default, prefix, FirstLibName);
        long libMethods = CountCompiledMethods(run, out int libResult);
        bool passed = true;
        if (!play)
        {
            // This dependency must follow the first method, so we can verify that playback reached it.
            passed = LoadLib(recording, prefix, LibName)() == 1;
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
    private static bool PlayAndUnload(string prefix, string profile, bool preload, ManualResetEventSlim resolving, out WeakReference collectible)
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
