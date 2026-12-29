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

// Records a multi-core JIT profile in one process and plays it back in another one. The application has two copies of a library, one
// in the load context of the profile and one in another load context. Checks that only copies in the load context of the profile and in
// the default one are recorded and played back, and that the other one doesn't stop playback.
public static class McjLoadContexts
{
    private const int Pass = 100;
    private const string LibName = "McjLoadContextsLib";

    // Run, Method, Generic<int>, Generic<Struct>, AppGeneric<Struct>
    private const int LibMethods = 5;

    // RunOther, OtherMethod
    private const int OtherLibMethods = 2;

    public static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            return RunScenario(args[0], args[1], args[2]);
        }

        string profile = $"McjLoadContexts.{Environment.ProcessId}.mcj";
        string lib = $"McjLoadContexts.{Environment.ProcessId}.bin";
        try
        {
            // The name of the file does not match the name of the library, so only the Resolving handler can find it by name
            CreateLib(lib);

            bool passed = true;

            // The profile is started for the default load context
            passed &= RunProcess("default-record", profile, lib);
            passed &= File.Exists(profile);
            // The player loads its copy, the other one is loaded after playback
            passed &= RunProcess("default-play", profile, lib);
            // The other copy is loaded before playback
            passed &= RunProcess("default-play-otherfirst", profile, lib);

            // The profile is started for a custom load context
            File.Delete(profile);
            passed &= RunProcess("custom-record", profile, lib);
            passed &= File.Exists(profile);
            // Both copies are loaded before playback
            passed &= RunProcess("custom-play-otherfirst", profile, lib);

            // The same, but the other copy is in the default load context, so both are recorded and played back. The application calls
            // other methods of that copy, so this fails if the player confuses the copies.
            File.Delete(profile);
            passed &= RunProcess("both-record", profile, lib);
            passed &= File.Exists(profile);
            passed &= RunProcess("both-play-otherfirst", profile, lib);
            passed &= RunProcess("both-play-ownfirst", profile, lib);
            // The player has to load the copy in the default load context, although the copy in the load context of the profile has the
            // same name and is already loaded
            passed &= RunProcess("both-play-ownonly", profile, lib);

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
        startInfo.ArgumentList.Add(typeof(McjLoadContexts).Assembly.Location);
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
        bool both = scenario.StartsWith("both");
        AssemblyLoadContext own = scenario.StartsWith("default") ? AssemblyLoadContext.Default : new AssemblyLoadContext("own");
        AssemblyLoadContext other = both ? AssemblyLoadContext.Default : new AssemblyLoadContext("other");
        string otherMethod = both ? "RunOther" : "Run";
        if (!scenario.StartsWith("custom"))
        {
            // The player can load the copy that belongs to the default load context
            AssemblyLoadContext.Default.Resolving += (context, name) => name.Name == LibName ? context.LoadFromAssemblyPath(path) : null;
        }

        // Compile the code used for the measurement
        CountCompiledMethods(static () => 0, out _);

        Func<int> otherRun = null;
        Func<int> ownRun = null;
        if (scenario.EndsWith("-ownfirst"))
        {
            // The opposite order of the recording
            ownRun = LoadLib(own, path);
            otherRun = LoadLib(other, path, otherMethod);
        }
        else if (scenario.EndsWith("-ownonly"))
        {
            ownRun = LoadLib(own, path);
        }
        else if (scenario.EndsWith("-otherfirst"))
        {
            otherRun = LoadLib(other, path, otherMethod);
            if (own != AssemblyLoadContext.Default)
            {
                ownRun = LoadLib(own, path);
            }
        }

        own.SetProfileOptimizationRoot(Environment.CurrentDirectory);
        own.StartProfileOptimization(profile);

        if (play && !WaitForPlayback())
        {
            Console.WriteLine($"{scenario}: the multi-core JIT thread didn't get to the end of the profile");
            return 1;
        }

        otherRun ??= LoadLib(other, path, otherMethod);
        ownRun ??= LoadLib(own, path);
        long otherMethods = CountCompiledMethods(otherRun, out int otherResult);
        long ownMethods = CountCompiledMethods(ownRun, out int ownResult);
        long appMethods = CountCompiledMethods(AppMethod, out int appResult);
        if (!play)
        {
            UseLastAssembly();
        }

        // Stop, this also writes the recorded profile
        own.StartProfileOptimization(null);

        Console.WriteLine($"{scenario}: the main thread compiled {ownMethods} methods of the copy in the load context of the profile, " +
            $"{otherMethods} methods of the other copy, {appMethods} methods of the app");

        bool passed = ownResult == 4 && otherResult == (both ? 1 : 4) && appResult == 1;
        passed &= play ? ownMethods == 0 : ownMethods >= LibMethods;
        passed &= play && both ? otherMethods == 0 : otherMethods >= (both ? OtherLibMethods : LibMethods);
        passed &= (appMethods == 0) == play;
        return passed ? Pass : 1;
    }

    // public struct Struct { }
    // public static int Run() => Generic<int>() + Generic<Struct>() + McjLoadContexts.AppGeneric<Struct>() + Method();
    // public static int RunOther() => OtherMethod();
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

        MethodBuilder otherMethod = type.DefineMethod("OtherMethod", MethodAttributes.Private | MethodAttributes.Static, typeof(int), null);
        otherMethod.SetImplementationFlags(MethodImplAttributes.NoInlining);
        il = otherMethod.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        MethodBuilder runOther = type.DefineMethod("RunOther", MethodAttributes.Public | MethodAttributes.Static, typeof(int), null);
        il = runOther.GetILGenerator();
        il.Emit(OpCodes.Call, otherMethod);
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
        il.Emit(OpCodes.Call, typeof(McjLoadContexts).GetMethod(nameof(AppGeneric)).MakeGenericMethod(structType));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Call, method);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ret);

        structType.CreateType();
        type.CreateType();
        assembly.Save(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<int> LoadLib(AssemblyLoadContext context, string path, string method = "Run")
        => context.LoadFromAssemblyPath(path).GetType(LibName).GetMethod(method).CreateDelegate<Func<int>>();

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
