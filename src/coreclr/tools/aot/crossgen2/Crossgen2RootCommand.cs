// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ILCompiler.DependencyAnalysis;
using Internal.TypeSystem;

namespace ILCompiler
{
    internal sealed class Crossgen2RootCommand : RootCommand
    {
        private static readonly string[] s_reproInputOptions = ["-r", "--reference", "-u", "--unrooted-input-file-paths", "-m", "--mibc", "--inputbubbleref", "--directpinvokelist"];

        public Argument<Dictionary<string, string>> InputFilePaths { get; } =
            new("input-file-path") { CustomParser = result => Helpers.BuildPathDictionary(result.Tokens, true), Description = "Input file(s)", Arity = ArgumentArity.OneOrMore };
        public Option<Dictionary<string, string>> UnrootedInputFilePaths { get; } =
            new("--unrooted-input-file-paths", "-u") { CustomParser = result => Helpers.BuildPathDictionary(result.Tokens, true), DefaultValueFactory = result => Helpers.BuildPathDictionary(result.Tokens, true), Description = SR.UnrootedInputFilesToCompile };
        public Option<Dictionary<string, string>> ReferenceFilePaths { get; } =
            new("--reference", "-r") { CustomParser = result => Helpers.BuildPathDictionary(result.Tokens, false), DefaultValueFactory = result => Helpers.BuildPathDictionary(result.Tokens, false), Description = SR.ReferenceFiles };
        public Option<string> InstructionSet { get; } =
            new("--instruction-set") { Description = SR.InstructionSets };
        public Option<int> MaxVectorTBitWidth { get; } =
            new("--max-vectort-bitwidth") { Description = SR.MaxVectorTBitWidths };
        public Option<string[]> MibcFilePaths { get; } =
            new("--mibc", "-m") { DefaultValueFactory = _ => Array.Empty<string>(), Description = SR.MibcFiles };
        public Option<string> OutputFilePath { get; } =
            new("--out", "-o") { Description = SR.OutputFilePath };
        public Option<ReadyToRunContainerFormat> OutputFormat { get; } =
            new("--obj-format", "-f") { CustomParser = MakeOutputFormat, DefaultValueFactory = MakeOutputFormat, Description = SR.OutputFormat, HelpName = "arg" };
        public Option<string> CompositeRootPath { get; } =
            new("--compositerootpath", "--crp") { Description = SR.CompositeRootPath };
        public Option<string> WebcilComponentBundle { get; } =
            new("--webcil-component-bundle") { Description = SR.WebcilComponentBundle };
        public Option<bool> Optimize { get; } =
            new("--optimize", "-O") { Description = SR.EnableOptimizationsOption };
        public Option<bool> OptimizeDisabled { get; } =
            new("--optimize-disabled", "--Od") { Description = SR.DisableOptimizationsOption };
        public Option<bool> OptimizeSpace { get; } =
            new("--optimize-space", "--Os") { Description = SR.OptimizeSpaceOption };
        public Option<bool> OptimizeTime { get; } =
            new("--optimize-time", "--Ot") { Description = SR.OptimizeSpeedOption };
        public Option<bool?> EnableCachedInterfaceDispatchSupport { get; } =
            new("--enable-cached-interface-dispatch-support", "--CID") { Description = SR.EnableCachedInterfaceDispatchSupport };
        public Option<bool?> GenerateUnboxingStubs { get; } =
            new("--generate-unboxing-stubs") { Description = SR.GenerateUnboxingStubsOption };
        public Option<TypeValidationRule> TypeValidation { get; } =
            new("--type-validation") { DefaultValueFactory = _ => TypeValidationRule.Automatic, Description = SR.TypeValidation, HelpName = "arg" };
        public Option<bool> InputBubble { get; } =
            new("--inputbubble") { Description = SR.InputBubbleOption };
        public Option<Dictionary<string, string>> InputBubbleReferenceFilePaths { get; } =
            new("--inputbubbleref") { CustomParser = result => Helpers.BuildPathDictionary(result.Tokens, false), DefaultValueFactory = result => Helpers.BuildPathDictionary(result.Tokens, false), Description = SR.InputBubbleReferenceFiles };
        public Option<bool> Composite { get; } =
            new("--composite") { Description = SR.CompositeBuildMode };
        public Option<string> CompositeKeyFile { get; } =
            new("--compositekeyfile") { Description = SR.CompositeKeyFile };
        public Option<string> ReadyToRunHeaderSymbolName { get; } =
            new("--rtr-header-symbol-name") { Description = SR.ReadyToRunHeaderSymbolName };
        public Option<bool> CompileNoMethods { get; } =
            new("--compile-no-methods") { Description = SR.CompileNoMethodsOption };
        public Option<bool> OutNearInput { get; } =
            new("--out-near-input") { Description = SR.OutNearInputOption };
        public Option<bool> SingleFileCompilation { get; } =
            new("--single-file-compilation") { Description = SR.SingleFileCompilationOption };
        public Option<bool> Partial { get; } =
            new("--partial") { Description = SR.PartialImageOption };
        public Option<bool> CompileBubbleGenerics { get; } =
            new("--compilebubblegenerics") { Description = SR.BubbleGenericsOption };
        public Option<bool> EmbedPgoData { get; } =
            new("--embed-pgo-data") { Description = SR.EmbedPgoDataOption };
        public Option<string> DgmlLogFileName { get; } =
            new("--dgmllog") { Description = SR.SaveDependencyLogOption };
        public Option<bool> GenerateFullDgmlLog { get; } =
            new("--fulllog") { Description = SR.SaveDetailedLogOption };
        public Option<bool> IsVerbose { get; } =
            new("--verbose") { Description = SR.VerboseLoggingOption };
        public Option<string> SystemModuleName { get; } =
            new("--systemmodule") { DefaultValueFactory = _ => Helpers.DefaultSystemModule, Description = SR.SystemModuleOverrideOption };
        public Option<bool> WaitForDebugger { get; } =
            new("--waitfordebugger") { Description = SR.WaitForDebuggerOption };
        public Option<string[]> CodegenOptions { get; } =
            new("--codegenopt") { DefaultValueFactory = _ => Array.Empty<string>(), Description = SR.CodeGenOptions };
        public Option<bool> SupportIbc { get; } =
            new("--support-ibc") { Description = SR.SupportIbc };
        public Option<bool> Resilient { get; } =
            new("--resilient") { Description = SR.ResilientOption };
        public Option<string> ImageBase { get; } =
            new("--imagebase") { Description = SR.ImageBase };
        public Option<string> TargetArchitecture { get; } =
            new("--targetarch") { Description = SR.TargetArchOption };
        public Option<int> GenericCycleDepthCutoff { get; } =
            new("--maxgenericcycle") { DefaultValueFactory = _ => ReadyToRunCompilerContext.DefaultGenericCycleDepthCutoff, Description = SR.GenericCycleDepthCutoff };
        public Option<int> GenericCycleBreadthCutoff { get; } =
            new("--maxgenericcyclebreadth") { DefaultValueFactory = _ => ReadyToRunCompilerContext.DefaultGenericCycleBreadthCutoff, Description = SR.GenericCycleBreadthCutoff };
        public Option<string> TargetOS { get; } =
            new("--targetos") { Description = SR.TargetOSOption };
        public Option<bool?> TargetAllowsRuntimeCodeGeneration { get; } =
            new("--target-allows-runtime-code-generation") { Description = SR.TargetAllowsRuntimeCodeGenerationOption };
        public Option<string> JitPath { get; } =
            new("--jitpath") { Description = SR.JitPathOption };
        public Option<bool> PrintReproInstructions { get; } =
            new("--print-repro-instructions") { Description = SR.PrintReproInstructionsOption };
        public Option<string> GeneratePortableCallHelpers { get; } =
            new("--generate-portable-callhelpers") { Description = SR.GeneratePortableCallHelpersOption };
        public Option<string> GenerateWasmDataObject { get; } =
            new("--generate-wasm-data-object") { Description = SR.GenerateWasmDataObjectOption };
        public Option<string[]> DirectPInvoke { get; } =
            new("--directpinvoke") { DefaultValueFactory = _ => Array.Empty<string>(), Description = SR.DirectPInvokeOption };
        public Option<string[]> DirectPInvokeList { get; } =
            new("--directpinvokelist") { DefaultValueFactory = _ => Array.Empty<string>(), Description = SR.DirectPInvokeListOption };
        public Option<string> SingleMethodTypeName { get; } =
            new("--singlemethodtypename") { Description = SR.SingleMethodTypeName };
        public Option<string> SingleMethodName { get; } =
            new("--singlemethodname") { Description = SR.SingleMethodMethodName };
        public Option<int> SingleMethodIndex { get; } =
            new("--singlemethodindex") { Description = SR.SingleMethodIndex };
        public Option<string[]> SingleMethodGenericArgs { get; } =
            new("--singlemethodgenericarg") { Description = SR.SingleMethodGenericArgs };
        public Option<int> Parallelism { get; } =
            new("--parallelism") { CustomParser = MakeParallelism, DefaultValueFactory = MakeParallelism, Description = SR.ParalellismOption };
        public Option<int> CustomPESectionAlignment { get; } =
            new("--custom-pe-section-alignment") { Description = SR.CustomPESectionAlignmentOption };
        public Option<bool> Map { get; } =
            new("--map") { Description = SR.MapFileOption };
        public Option<bool> MapCsv { get; } =
            new("--mapcsv") { Description = SR.MapCsvFileOption };
        public Option<bool> Pdb { get; } =
            new("--pdb") { Description = SR.PdbFileOption };
        public Option<string> PdbPath { get; } =
            new("--pdb-path") { Description = SR.PdbFilePathOption };
        public Option<bool> PerfMap { get; } =
            new("--perfmap") { Description = SR.PerfMapFileOption };
        public Option<string> PerfMapPath { get; } =
            new("--perfmap-path") { Description = SR.PerfMapFilePathOption };
        public Option<int> PerfMapFormatVersion { get; } =
            new("--perfmap-format-version") { DefaultValueFactory = _ => 0, Description = SR.PerfMapFormatVersionOption };
        public Option<WasmDebugInfo> WasmDebugInfoOption { get; } =
            new("--wasm-debug-info") { CustomParser = MakeWasmDebugInfo, DefaultValueFactory = MakeWasmDebugInfo, Description = SR.WasmDebugInfoOption, HelpName = "formats" };
        public Option<bool> DisableDeferredWasmCalls { get; } =
            new("--disable-deferred-wasm-calls") { Description = SR.DisableDeferredWasmCallsOption };
        public Option<string> AuxiliaryModules { get; } =
            new("--auxiliary-modules") { Description = SR.AuxiliaryModulesOption, HelpName = "filename" };
        public Option<string[]> CrossModuleInlining { get; } =
            new("--opt-cross-module") { Description = SR.CrossModuleInlining };
        public Option<bool> AsyncMethodOptimization { get; } =
            new("--opt-async-methods") { Description = SR.AsyncModuleOptimization };
        public Option<string> NonLocalGenericsModule { get; } =
            new("--non-local-generics-module") { DefaultValueFactory = _ => string.Empty, Description = SR.NonLocalGenericsModule };
        public Option<MethodLayoutAlgorithm> MethodLayout { get; } =
            new("--method-layout") { CustomParser = MakeMethodLayoutAlgorithm, DefaultValueFactory = MakeMethodLayoutAlgorithm, Description = SR.MethodLayoutOption, HelpName = "arg" };
        public Option<FileLayoutAlgorithm> FileLayout { get; } =
            new("--file-layout") { CustomParser = MakeFileLayoutAlgorithm, DefaultValueFactory = MakeFileLayoutAlgorithm, Description = SR.FileLayoutOption, HelpName = "arg" };
        public Option<bool> VerifyTypeAndFieldLayout { get; } =
            new("--verify-type-and-field-layout") { Description = SR.VerifyTypeAndFieldLayoutOption };
        public Option<string> CallChainProfileFile { get; } =
            new("--callchain-profile") { Description = SR.CallChainProfileFile };
        public Option<string> MakeReproPath { get; } =
            new("--make-repro-path") { Description = "Path where to place a repro package" };
        public Option<bool> HotColdSplitting { get; } =
            new("--hot-cold-splitting") { Description = SR.HotColdSplittingOption };
        public Option<bool> VerifyGCModeTransitions { get; } =
            new("--verify-gc-mode-transitions") { Description = SR.VerifyGCModeTransitionsOption };
        public Option<bool?> TargetSingleThreaded { get; } =
            new("--target-single-threaded") { Description = SR.TargetSingleThreadedOption };
        public Option<bool> StripInliningInfo { get; } =
            new("--strip-inlining-info") { Description = SR.StripInliningInfoOption };
        public Option<bool> StripDebugInfo { get; } =
            new("--strip-debug-info") { Description = SR.StripDebugInfoOption };
        public Option<bool> StripILBodies { get; } =
            new("--strip-il-bodies") { Description = SR.StripILBodiesOption };
        public Option<bool> PgoInstrumentation { get; } =
            new("--pgo-instrumentation") { Description = SR.PgoInstrumentationOption };
        public Option<bool> SynthesizeRandomMibc { get; } =
            new("--synthesize-random-mibc");

        public Option<int> DeterminismStress { get; } =
            new("--determinism-stress");

        public bool CompositeOrInputBubble { get; private set; }
        public OptimizationMode OptimizationMode { get; private set; }
        public ParseResult Result { get; private set; }

        public Crossgen2RootCommand(string[] args) : base(SR.Crossgen2BannerText)
        {
            Arguments.Add(InputFilePaths);
            Options.Add(UnrootedInputFilePaths);
            Options.Add(ReferenceFilePaths);
            Options.Add(InstructionSet);
            Options.Add(MaxVectorTBitWidth);
            Options.Add(MibcFilePaths);
            Options.Add(OutputFilePath);
            Options.Add(OutputFormat);
            Options.Add(CompositeRootPath);
            Options.Add(WebcilComponentBundle);
            Options.Add(Optimize);
            Options.Add(OptimizeDisabled);
            Options.Add(OptimizeSpace);
            Options.Add(OptimizeTime);
            Options.Add(DisableDeferredWasmCalls);
            Options.Add(AuxiliaryModules);
            Options.Add(EnableCachedInterfaceDispatchSupport);
            Options.Add(GenerateUnboxingStubs);
            Options.Add(TypeValidation);
            Options.Add(InputBubble);
            Options.Add(InputBubbleReferenceFilePaths);
            Options.Add(Composite);
            Options.Add(CompositeKeyFile);
            Options.Add(ReadyToRunHeaderSymbolName);
            Options.Add(CompileNoMethods);
            Options.Add(OutNearInput);
            Options.Add(SingleFileCompilation);
            Options.Add(Partial);
            Options.Add(CompileBubbleGenerics);
            Options.Add(EmbedPgoData);
            Options.Add(DgmlLogFileName);
            Options.Add(GenerateFullDgmlLog);
            Options.Add(IsVerbose);
            Options.Add(SystemModuleName);
            Options.Add(WaitForDebugger);
            Options.Add(CodegenOptions);
            Options.Add(SupportIbc);
            Options.Add(Resilient);
            Options.Add(ImageBase);
            Options.Add(GenericCycleDepthCutoff);
            Options.Add(GenericCycleBreadthCutoff);
            Options.Add(TargetArchitecture);
            Options.Add(TargetOS);
            Options.Add(TargetAllowsRuntimeCodeGeneration);
            Options.Add(JitPath);
            Options.Add(PrintReproInstructions);
            Options.Add(GeneratePortableCallHelpers);
            Options.Add(GenerateWasmDataObject);
            Options.Add(DirectPInvoke);
            Options.Add(DirectPInvokeList);
            Options.Add(SingleMethodTypeName);
            Options.Add(SingleMethodName);
            Options.Add(SingleMethodIndex);
            Options.Add(SingleMethodGenericArgs);
            Options.Add(Parallelism);
            Options.Add(CustomPESectionAlignment);
            Options.Add(Map);
            Options.Add(MapCsv);
            Options.Add(Pdb);
            Options.Add(PdbPath);
            Options.Add(PerfMap);
            Options.Add(PerfMapPath);
            Options.Add(PerfMapFormatVersion);
            Options.Add(WasmDebugInfoOption);
            Options.Add(CrossModuleInlining);
            Options.Add(AsyncMethodOptimization);
            Options.Add(NonLocalGenericsModule);
            Options.Add(MethodLayout);
            Options.Add(FileLayout);
            Options.Add(VerifyTypeAndFieldLayout);
            Options.Add(VerifyGCModeTransitions);
            Options.Add(TargetSingleThreaded);
            Options.Add(CallChainProfileFile);
            Options.Add(MakeReproPath);
            Options.Add(HotColdSplitting);
            Options.Add(StripInliningInfo);
            Options.Add(StripDebugInfo);
            Options.Add(StripILBodies);
            Options.Add(PgoInstrumentation);
            Options.Add(SynthesizeRandomMibc);
            Options.Add(DeterminismStress);

            Validators.Add(result =>
            {
                if (result.GetValue(AuxiliaryModules) is not string auxiliaryFileName)
                    return;

                if (string.IsNullOrWhiteSpace(auxiliaryFileName) ||
                    auxiliaryFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    auxiliaryFileName.AsSpan().ContainsAny('/', '\\', ':') ||
                    auxiliaryFileName.EndsWith('.') || auxiliaryFileName.EndsWith(' '))
                {
                    result.AddError(SR.AuxiliaryModulesRequiresFileName);
                }
                else if (!result.GetValue(Composite))
                {
                    result.AddError(SR.AuxiliaryModulesRequiresComposite);
                }
                else if (result.GetValue(SingleFileCompilation))
                {
                    result.AddError(SR.AuxiliaryModulesDisallowsSingleFileCompilation);
                }
                else if (!result.GetValue(OutNearInput) && result.GetValue(OutputFilePath) is string outputPath &&
                    AuxiliaryFileNameConflictsWithOutput(auxiliaryFileName, outputPath))
                {
                    result.AddError(SR.AuxiliaryModulesRequiresDistinctFileName);
                }
            });

            this.SetAction(result =>
            {
                Result = result;
                CompositeOrInputBubble = result.GetValue(Composite) | result.GetValue(InputBubble);
                if (result.GetValue(OptimizeSpace))
                {
                    OptimizationMode = OptimizationMode.PreferSize;
                }
                else if (result.GetValue(OptimizeTime))
                {
                    OptimizationMode = OptimizationMode.PreferSpeed;
                }
                else if (result.GetValue(Optimize))
                {
                    OptimizationMode = OptimizationMode.Blended;
                }
                else
                {
                    OptimizationMode = OptimizationMode.None;
                }

                try
                {
                    int alignment = result.GetValue(CustomPESectionAlignment);
                    if (alignment != 0)
                    {
                        // Must be a power of two and >= 4096
                        if (alignment < 4096 || (alignment & (alignment - 1)) != 0)
                            throw new CommandLineException(SR.InvalidCustomPESectionAlignment);
                    }

                    string makeReproPath = result.GetValue(MakeReproPath);
                    if (makeReproPath != null)
                    {
                        // Create a repro package in the specified path
                        // This package will have the set of input files needed for compilation
                        // + the original command line arguments
                        // + a rsp file that should work to directly run out of the zip file

                        Helpers.MakeReproPackage(makeReproPath, result.GetValue(OutputFilePath), args,
                            result, s_reproInputOptions);
                    }

                    return new Program(this).Run();
                }
#if DEBUG
                catch (CodeGenerationFailedException ex) when (DumpReproArguments(ex))
                {
                    throw new NotSupportedException(); // Unreachable
                }
#else
                catch (Exception e)
                {
                    Console.ResetColor();
                    Console.ForegroundColor = ConsoleColor.Red;

                    Console.Error.WriteLine("Error: " + e.Message);
                    Console.Error.WriteLine(e.ToString());

                    Console.ResetColor();
                }

                return 1;
#endif
            });
        }

        internal static bool AuxiliaryFileNameConflictsWithOutput(string auxiliaryFileName, string outputPath)
        {
            string outputFileName = Path.GetFileName(outputPath);
            if (OperatingSystem.IsWindows())
                outputFileName = outputFileName.TrimEnd(' ', '.');

            return string.Equals(Path.GetFileNameWithoutExtension(auxiliaryFileName),
                Path.GetFileNameWithoutExtension(outputFileName), StringComparison.OrdinalIgnoreCase);
        }

        public static void PrintExtendedHelp(ParseResult _)
        {
            Console.WriteLine(SR.OptionPassingHelp);
            Console.WriteLine();
            Console.WriteLine(SR.DashDashHelp);
            Console.WriteLine();

            Console.WriteLine(string.Format(SR.SwitchWithDefaultHelp, "--targetos", string.Join("', '", Helpers.ValidOS), Helpers.GetTargetOS(null).ToString().ToLowerInvariant()));
            Console.WriteLine();
            Console.WriteLine(string.Format(SR.SwitchWithDefaultHelp, "--targetarch", string.Join("', '", Helpers.ValidArchitectures), Helpers.GetTargetArchitecture(null).ToString().ToLowerInvariant()));
            Console.WriteLine();

            string[] ValidObjFormats = ["pe", "macho", "wasm"];
            Console.WriteLine(string.Format(SR.SwitchWithDefaultHelp, "--obj-format", string.Join("', '", ValidObjFormats), "pe"));
            Console.WriteLine();

            Console.WriteLine(string.Format(SR.SwitchWithDefaultHelp, "--type-validation", string.Join("', '", Enum.GetNames<TypeValidationRule>()), nameof(TypeValidationRule.Automatic)));
            Console.WriteLine();

            Console.WriteLine(SR.CrossModuleInliningExtraHelp);
            Console.WriteLine();
            Console.WriteLine(string.Format(SR.LayoutOptionExtraHelp, "--method-layout", string.Join("', '", Enum.GetNames<MethodLayoutAlgorithm>())));
            Console.WriteLine();
            Console.WriteLine(string.Format(SR.LayoutOptionExtraHelp, "--file-layout", string.Join("', '", Enum.GetNames<FileLayoutAlgorithm>())));
            Console.WriteLine();

            Console.WriteLine(SR.InstructionSetHelp);
            foreach (string arch in Helpers.ValidArchitectures)
            {
                TargetArchitecture targetArch = Helpers.GetTargetArchitecture(arch);
                bool first = true;
                foreach (var instructionSet in Internal.JitInterface.InstructionSetFlags.ArchitectureToValidInstructionSets(targetArch).DistinctBy((instructionSet) => instructionSet.Name, StringComparer.OrdinalIgnoreCase))
                {
                    // Only instruction sets with are specifiable should be printed to the help text
                    if (instructionSet.Specifiable)
                    {
                        if (first)
                        {
                            Console.Write(arch);
                            Console.Write(": ");
                            first = false;
                        }
                        else
                        {
                            Console.Write(", ");
                        }
                        Console.Write(instructionSet.Name);
                    }
                }

                if (first) continue; // no instruction-set found for this architecture

                Console.WriteLine();
            }

            Console.WriteLine();
            Console.WriteLine(SR.CpuFamilies);
            Console.WriteLine(string.Join(", ", Internal.JitInterface.InstructionSetFlags.AllCpuNames));
        }

        private static int MakeParallelism(ArgumentResult result)
        {
            if (result.Tokens.Count > 0)
                return int.Parse(result.Tokens[0].Value);

            // Limit parallelism to 24 wide at most by default, more parallelism is unlikely to improve compilation speed
            // as many portions of the process are single threaded, and is known to use excessive memory.
            var parallelism = Math.Min(24, Environment.ProcessorCount);

            // On 32bit platforms restrict it more, as virtual address space is quite limited
            if (!Environment.Is64BitProcess)
                parallelism = Math.Min(4, parallelism);

            return parallelism;
        }

        private static MethodLayoutAlgorithm MakeMethodLayoutAlgorithm(ArgumentResult result)
        {
            if (result.Tokens.Count == 0 )
                return MethodLayoutAlgorithm.DefaultSort;

            return result.Tokens[0].Value.ToLowerInvariant() switch
            {
                "defaultsort" => MethodLayoutAlgorithm.DefaultSort,
                "exclusiveweight" => MethodLayoutAlgorithm.ExclusiveWeight,
                "hotcold" => MethodLayoutAlgorithm.HotCold,
                "instrumentedhotcold" => MethodLayoutAlgorithm.InstrumentedHotCold,
                "hotwarmcold" => MethodLayoutAlgorithm.HotWarmCold,
                "callfrequency" => MethodLayoutAlgorithm.CallFrequency,
                "pettishansen" => MethodLayoutAlgorithm.PettisHansen,
                "random" => MethodLayoutAlgorithm.Random,
                _ => throw new CommandLineException(SR.InvalidMethodLayout)
            };
        }

        private static FileLayoutAlgorithm MakeFileLayoutAlgorithm(ArgumentResult result)
        {
            if (result.Tokens.Count == 0 )
                return FileLayoutAlgorithm.DefaultSort;

            return result.Tokens[0].Value.ToLowerInvariant() switch
            {
                "defaultsort" => FileLayoutAlgorithm.DefaultSort,
                "methodorder" => FileLayoutAlgorithm.MethodOrder,
                _ => throw new CommandLineException(SR.InvalidFileLayout)
            };
        }

        private static ReadyToRunContainerFormat MakeOutputFormat(ArgumentResult result)
        {
            if (result.Tokens.Count == 0)
                return ReadyToRunContainerFormat.PE;

            return result.Tokens[0].Value.ToLowerInvariant() switch
            {
                "pe" => ReadyToRunContainerFormat.PE,
                "macho" => ReadyToRunContainerFormat.MachO,
                "wasm" => ReadyToRunContainerFormat.Wasm,
                _ => throw new CommandLineException(SR.InvalidOutputFormat)
            };
        }

        private static WasmDebugInfo MakeWasmDebugInfo(ArgumentResult result)
        {
            if (result.Tokens.Count == 0)
                return WasmDebugInfo.NameSection;

            string value = result.Tokens[0].Value;
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
                return WasmDebugInfo.None;
            if (value.Equals("all", StringComparison.OrdinalIgnoreCase))
                return WasmDebugInfo.All;

            WasmDebugInfo debugInfo = WasmDebugInfo.None;
            foreach (string format in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                debugInfo |= format.ToLowerInvariant() switch
                {
                    "name" => WasmDebugInfo.NameSection,
                    "symbol-map" => WasmDebugInfo.SymbolMap,
                    _ => throw new CommandLineException(SR.InvalidWasmDebugInfo)
                };
            }

            if (debugInfo == WasmDebugInfo.None)
                throw new CommandLineException(SR.InvalidWasmDebugInfo);

            return debugInfo;
        }

#if DEBUG
        private static bool DumpReproArguments(CodeGenerationFailedException ex)
        {
            Console.WriteLine(SR.DumpReproInstructions);

            MethodDesc failingMethod = ex.Method;
            Console.WriteLine(Program.CreateReproArgumentString(failingMethod));
            return false;
        }
#endif
    }
}
