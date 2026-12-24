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

// Records a multi-core JIT profile in one process and plays it back in another one. The profile has two copies of an assembly, one
// in the load context of the profile and one in another load context. The player can only load the first one, and only if it can be
// found by name. Checks that playback goes on without a copy, and that the player uses the copies that the application loads during
// playback.
public static class McjMissingAssembly
{
    private const int Pass = 100;
    private const string LibName = "McjMissingAssemblyLib";

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return RunScenario(args[0], args[1], args[2]);
        }

        string profile = $"McjMissingAssembly.{Environment.ProcessId}.mcj";
        string lib = $"McjMissingAssembly.{Environment.ProcessId}.bin";
        try
        {
            // The name of the file does not match the name of the assembly, so only the Resolving handler can find it by name
            CreateLib(lib);

            bool passed = true;

            // The load context of the profile
            foreach (string context in new[] { "default", "custom" })
            {
                File.Delete(profile);
                passed &= RunProcess(context + "-record", profile, lib);
                passed &= File.Exists(profile);

                // The copies that are loaded during playback
                passed &= RunProcess(context + "-play-none", profile, lib);
                passed &= RunProcess(context + "-play-own", profile, lib);
                passed &= RunProcess(context + "-play-both", profile, lib);
            }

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
        startInfo.ArgumentList.Add(typeof(McjMissingAssembly).Assembly.Location);
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add(profile);
        startInfo.ArgumentList.Add(lib);

        // Don't depend on the number of processors, or on how long the process runs. The values are hexadecimal.
        startInfo.Environment["DOTNET_MultiCoreJitMinNumCpus"] = "1";
        startInfo.Environment["DOTNET_MultiCoreJitProfileWriteDelay"] = "64";
        if (!scenario.EndsWith("-record"))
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
        bool play = !scenario.EndsWith("-record");
        string path = Path.GetFullPath(lib);
        AssemblyLoadContext custom = new("custom");
        bool isDefault = scenario.StartsWith("default");
        AssemblyLoadContext own = isDefault ? AssemblyLoadContext.Default : custom;
        AssemblyLoadContext other = isDefault ? custom : AssemblyLoadContext.Default;
        Func<int> otherRun = null;
        bool resolving = false;

        // The player calls this
        own.Resolving += (context, name) =>
        {
            if (name.Name != LibName)
            {
                return null;
            }

            resolving = true;
            if (scenario.EndsWith("-both"))
            {
                otherRun = LoadLib(other, path);
            }

            return scenario.EndsWith("-none") ? null : context.LoadFromAssemblyPath(path);
        };

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        own.SetProfileOptimizationRoot(Environment.CurrentDirectory);
        own.StartProfileOptimization(profile);

        if (play)
        {
            WaitForPlayback();
        }

        otherRun ??= LoadLib(other, path);
        Func<int> ownRun = LoadLib(own, path);
        long otherMethods = CountCompiledMethods(otherRun, out int otherResult);
        long ownMethods = CountCompiledMethods(ownRun, out int ownResult);
        long appMethods = CountCompiledMethods(AppMethod, out int appResult);

        // Stop, this also writes the recorded profile
        own.StartProfileOptimization(null);

        Console.WriteLine($"{scenario}: the main thread compiled {ownMethods} methods of the copy in the load context of the profile, " +
            $"{otherMethods} methods of the other copy, {appMethods} methods of the app");

        bool passed = ownResult == 4 && otherResult == 4 && appResult == 1 && resolving == play;
        passed &= (ownMethods == 0) == (scenario.EndsWith("-own") || scenario.EndsWith("-both"));
        passed &= (otherMethods == 0) == scenario.EndsWith("-both");
        passed &= (appMethods == 0) == play;
        return passed ? Pass : 1;
    }

    // public struct Struct { }
    // public static int Run() => Generic<int>() + Generic<Struct>() + McjMissingAssembly.AppGeneric<Struct>() + Method();
    private static void CreateLib(string path)
    {
        PersistedAssemblyBuilder assembly = new(new AssemblyName(LibName), typeof(object).Assembly);
        ModuleBuilder module = assembly.DefineDynamicModule(LibName);
        TypeBuilder structType = module.DefineType("Struct", TypeAttributes.Public | TypeAttributes.Sealed, typeof(ValueType), PackingSize.Unspecified, 1);
        TypeBuilder type = module.DefineType(LibName, TypeAttributes.Public);

        MethodBuilder method = type.DefineMethod("Method", MethodAttributes.Private | MethodAttributes.Static, typeof(int), null);
        method.SetImplementationFlags(MethodImplAttributes.NoInlining);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        MethodBuilder generic = type.DefineMethod("Generic", MethodAttributes.Private | MethodAttributes.Static);
        generic.DefineGenericParameters("T");
        generic.SetReturnType(typeof(int));
        generic.SetImplementationFlags(MethodImplAttributes.NoInlining);
        il = generic.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        MethodBuilder run = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(int), null);
        il = run.GetILGenerator();
        il.Emit(OpCodes.Call, generic.MakeGenericMethod(typeof(int)));
        il.Emit(OpCodes.Call, generic.MakeGenericMethod(structType));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Call, typeof(McjMissingAssembly).GetMethod(nameof(AppGeneric)).MakeGenericMethod(structType));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Call, method);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ret);

        structType.CreateType();
        type.CreateType();
        assembly.Save(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<int> LoadLib(AssemblyLoadContext context, string path)
        => context.LoadFromAssemblyPath(path).GetType(LibName).GetMethod("Run").CreateDelegate<Func<int>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AppMethod() => 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int AppGeneric<T>() => 1;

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
