// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TestLibrary
{
    public static class PlatformDetection
    {
        public static bool Is32BitProcess => IntPtr.Size == 4;
        public static bool Is64BitProcess => IntPtr.Size == 8;

        public static bool IsX86Process => RuntimeInformation.ProcessArchitecture == Architecture.X86;
        public static bool IsX64Process => RuntimeInformation.ProcessArchitecture == Architecture.X64;
        public static bool IsNotX86Process => !IsX86Process;
        public static bool IsArmProcess => RuntimeInformation.ProcessArchitecture == Architecture.Arm;
        public static bool IsArm64Process => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        public static bool IsRiscv64Process => RuntimeInformation.ProcessArchitecture == Architecture.RiscV64;

        public static bool IsWindows => OperatingSystem.IsWindows();

        public static bool IsNotWindows => !OperatingSystem.IsWindows();

        public static bool IsOSX => OperatingSystem.IsMacOS();

        public static bool IsAndroid => OperatingSystem.IsAndroid();

        public static bool IsSimulator => RuntimeInformation.RuntimeIdentifier.StartsWith("iossimulator") || RuntimeInformation.RuntimeIdentifier.StartsWith("tvossimulator");

        public static bool IsBuiltInComEnabled => IsWindows && IsCoreCLR && !Utilities.IsCoreClrInterpreter
                                            && (AppContext.TryGetSwitch("System.Runtime.InteropServices.BuiltInComInterop.IsSupported", out bool isEnabled)
                                                ? isEnabled
                                                : true);

        public static bool IsICorProfilerEnabled => !Utilities.IsNativeAot && !IsMonoRuntime;
        public static bool IsICorProfilerEnterLeaveHooksEnabled => IsICorProfilerEnabled && !Utilities.IsCoreClrInterpreter;

        public static bool IsRareEnumsSupported => !Utilities.IsNativeAot;

        public static bool IsCollectibleAssembliesSupported => !Utilities.IsNativeAot;

        private static volatile Tuple<bool> s_lazyNonZeroLowerBoundArraySupported;
        public static bool IsNonZeroLowerBoundArraySupported
        {
            get
            {
                if (s_lazyNonZeroLowerBoundArraySupported == null)
                {
                    bool nonZeroLowerBoundArraysSupported = false;
                    try
                    {
                        Array.CreateInstance(typeof(int), new int[] { 5 }, new int[] { 5 });
                        nonZeroLowerBoundArraysSupported = true;
                    }
                    catch (PlatformNotSupportedException)
                    {
                    }
                    s_lazyNonZeroLowerBoundArraySupported = Tuple.Create<bool>(nonZeroLowerBoundArraysSupported);
                }
                return s_lazyNonZeroLowerBoundArraySupported.Item1;
            }
        }

        public static bool IsNonZeroLowerBoundArrayNotSupported => !IsNonZeroLowerBoundArraySupported;

        public static bool IsTypeEquivalenceSupported => IsWindows && !Utilities.IsNativeAot && !Utilities.IsMonoRuntime;
        public static bool IsVarArgSupported => IsWindows && !Utilities.IsNativeAot && !Utilities.IsMonoRuntime && !Utilities.IsCoreClrInterpreter;

        public static bool IsExceptionInteropSupported => IsWindows && !Utilities.IsNativeAot && !Utilities.IsMonoRuntime && !Utilities.IsCoreClrInterpreter;

        public static bool IsMonoRuntime => Type.GetType("Mono.RuntimeStructs") != null;
        public static bool IsCoreCLR => !IsMonoRuntime && Utilities.IsNotNativeAot;

        static string _variant = Environment.GetEnvironmentVariable("DOTNET_RUNTIME_VARIANT");

        public static bool IsMonoMiniJIT => _variant == "minijit";
        public static bool IsMonoLLVMAOT => _variant == "llvmaot";
        public static bool IsMonoLLVMFULLAOT => _variant == "llvmfullaot";
        public static bool IsMonoMINIFULLAOT => _variant == "minifullaot";
        public static bool IsMonoFULLAOT => IsMonoLLVMFULLAOT || IsMonoMINIFULLAOT;
        public static bool IsMonoAnyAOT => IsMonoFULLAOT || IsMonoLLVMAOT;
        public static bool IsMonoInterpreter
        {
            get
            {
                // If DOTNET_RUNTIME_VARIANT is not set,
                // use the same logic as the libraries tests to detect the interpreter.
                // This is useful for XHarness-based targets where we don't pass through our custom environment variables.
                if (_variant is null)
                {
                    return IsMonoRuntime && RuntimeFeature.IsDynamicCodeSupported && !RuntimeFeature.IsDynamicCodeCompiled;
                }
                return _variant == "monointerpreter";
            }
        }

        // These platforms have not had their infrastructure updated to support native test assets.
        // WebAssembly has no dynamic loading, so a test only gets its native assets when the build
        // produced a test-specific corerun with them linked in; the run script tells us when that
        // happened.
        public static bool PlatformDoesNotSupportNativeTestAssets =>
            OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsAndroid()
            || ((OperatingSystem.IsBrowser() || OperatingSystem.IsWasi()) && !s_nativeTestAssetsLinked);

        private static readonly bool s_nativeTestAssetsLinked = IsEnvironmentVariableTrue("__TestNativeAssetsLinked");
        public static bool IsAppleMobile => OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst();

        // wasm properties
        public static bool IsBrowser => OperatingSystem.IsBrowser();
        public static bool IsBrowserWithoutMultithreading => IsBrowser && !IsMultithreadingSupported;
        public static bool IsWasi => OperatingSystem.IsWasi();
        public static bool IsWasm => IsBrowser || IsWasi;
        public static bool IsReadyToRunCompiled => Environment.GetEnvironmentVariable("TEST_READY_TO_RUN_MODE") == "1";
        public static bool IsWasmReadyToRun => IsWasm && IsReadyToRunCompiled;
        // The test assemblies and CoreLib were compiled into one composite image.
        public static bool IsWholeProgramComposite => IsReadyToRunCompiled && Environment.GetEnvironmentVariable("WholeProgramCompositeBuildMode") is not null;
        public static bool IsNotWholeProgramComposite => !IsWholeProgramComposite;

        // CoreCLR on WebAssembly (FEATURE_PORTABLE_ENTRYPOINTS) cannot create native-callable entrypoints at run time,
        // e.g. for Marshal.GetFunctionPointerForDelegate or a delegate passed to a P/Invoke.
        public static bool IsDynamicEntrypointSupported => !(IsWasm && IsCoreCLR);
        public static bool IsNotMultithreadingSupported => !IsMultithreadingSupported;
        public static bool IsMultithreadingSupported => RuntimeFeature.IsMultithreadingSupported;

        private static bool IsEnvironmentVariableTrue(string variableName) =>
            Environment.GetEnvironmentVariable(variableName) is "true";

        public static bool IsUsingSynthesizedPgoData => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CrossGen2SynthesizePgo"));
    }
}
