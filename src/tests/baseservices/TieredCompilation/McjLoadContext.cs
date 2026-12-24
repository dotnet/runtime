// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;

// Records a multi-core JIT profile in one process and plays it back in another one. Checks that the background thread does not
// run code of the application while it holds locks of the runtime, and that it does not run module initializers.
public static class McjLoadContext
{
    private const int Pass = 100;
    private const int TimeoutMilliseconds = 120_000;
    private const string LibName = "McjLoadContextLib";

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return args[0] == "lock" ? RunLock(args[1], args[2] == "play") : RunInitializer(args[1], args[2] == "play");
        }

        bool passed = true;
        foreach (string scenario in new[] { "lock", "initializer" })
        {
            string profile = $"McjLoadContext.{Environment.ProcessId}.{scenario}.mcj";
            try
            {
                passed &= RunProcess(scenario, profile, "record");
                passed &= File.Exists(profile);
                passed &= RunProcess(scenario, profile, "play");
            }
            finally
            {
                File.Delete(profile);
            }
        }

        return passed ? Pass : 1;
    }

    private static bool RunProcess(string scenario, string profile, string mode)
    {
        string corerun = Path.Combine(Environment.GetEnvironmentVariable("CORE_ROOT"), OperatingSystem.IsWindows() ? "corerun.exe" : "corerun");
        ProcessStartInfo startInfo = new(corerun);
        startInfo.ArgumentList.Add(typeof(McjLoadContext).Assembly.Location);
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);
        startInfo.ArgumentList.Add(mode);

        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";

        using Process process = Process.Start(startInfo);
        if (!process.WaitForExit(TimeoutMilliseconds))
        {
            Console.WriteLine($"{scenario} {mode}: timeout");
            process.Kill();
            return false;
        }

        Console.WriteLine($"{scenario} {mode}: exit code {process.ExitCode}");
        return process.ExitCode == Pass;
    }

    // The load context runs the module initializer of the library while it holds the lock that Load needs. The background thread
    // has to call Load for the same methods.
    private static int RunLock(string profile, bool play)
    {
        LockedLoadContext context = new();
        context.LibLoaded = () =>
        {
            StartProfile(profile);
            if (play)
            {
                context.WaitForOtherThread();
            }
        };

        Assembly lib = context.LoadFromAssemblyName(new AssemblyName(LibName));
        bool passed = GetInitializerThreadId(lib) == Environment.CurrentManagedThreadId;

        // Stop, this also writes the recorded profile
        ProfileOptimization.StartProfile(null);

        Console.WriteLine($"lock: Load was called on another thread: {context.CalledOnOtherThread}");
        return passed && context.CalledOnOtherThread == play ? Pass : 1;
    }

    // The library is loaded, but its module initializer has not run before playback
    private static int RunInitializer(string profile, bool play)
    {
        // Compile the code used for the measurement
        CountCompiledMethods(typeof(McjLoadContext).Assembly, out _);

        AssemblyLoadContext context = new("custom");
        Assembly lib = context.LoadFromAssemblyPath(LibPath);

        StartProfile(profile);
        if (play)
        {
            WaitForPlayback();
        }

        long methods = CountCompiledMethods(lib, out int threadId);

        // Stop, this also writes the recorded profile
        ProfileOptimization.StartProfile(null);

        Console.WriteLine($"initializer: ran on thread {threadId}, the main thread {Environment.CurrentManagedThreadId} compiled {methods} methods");
        return threadId == Environment.CurrentManagedThreadId && (methods == 0) == play ? Pass : 1;
    }

    private static string LibPath => Path.Combine(Path.GetDirectoryName(typeof(McjLoadContext).Assembly.Location), LibName + ".dll");

    private static void StartProfile(string profile)
    {
        ProfileOptimization.SetProfileRoot(Environment.CurrentDirectory);
        ProfileOptimization.StartProfile(profile);
    }

    // The library and this assembly have a method with this name
    public static int GetInitializerThreadId() => 0;

    private static int GetInitializerThreadId(Assembly assembly) =>
        assembly.GetType(assembly.GetName().Name).GetMethod("GetInitializerThreadId", Type.EmptyTypes).CreateDelegate<Func<int>>()();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CountCompiledMethods(Assembly assembly, out int initializerThreadId)
    {
        long before = JitInfo.GetCompiledMethodCount(currentThread: true);
        initializerThreadId = GetInitializerThreadId(assembly);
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

    private sealed class LockedLoadContext : AssemblyLoadContext
    {
        private readonly object _lock = new();
        private readonly int _threadId = Environment.CurrentManagedThreadId;
        private readonly ManualResetEventSlim _calledOnOtherThread = new();

        public Action LibLoaded;

        public bool CalledOnOtherThread => _calledOnOtherThread.IsSet;

        // Also returns if the other thread does not call Load
        public void WaitForOtherThread()
        {
            if (_calledOnOtherThread.Wait(10_000))
            {
                Thread.Sleep(100);
            }
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            if (Environment.CurrentManagedThreadId != _threadId)
            {
                _calledOnOtherThread.Set();
            }

            lock (_lock)
            {
                if (assemblyName.Name != LibName)
                {
                    return null;
                }

                Assembly lib = LoadFromAssemblyPath(LibPath);
                LibLoaded();
                RuntimeHelpers.RunModuleConstructor(lib.ManifestModule.ModuleHandle);
                return lib;
            }
        }
    }
}
