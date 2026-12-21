// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;

using Internal.IL;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using ILCompiler.Reflection.ReadyToRun;
using ILCompiler.DependencyAnalysis;
using ILCompiler.IBC;

namespace ILCompiler
{
    internal sealed class Program
    {
        private readonly Crossgen2RootCommand _command;

        // Modules and their names after loading
        private Dictionary<string, string> _allInputFilePaths = new();
        private List<ModuleDesc> _referenceableModules = new();

        private ReadyToRunCompilerContext _typeSystemContext;
        private ulong _imageBase;

        private readonly bool _inputBubble;
        private readonly bool _singleFileCompilation;
        private readonly bool _outNearInput;
        private readonly string _outputFilePath;
        private readonly string _generatePortableCallHelpers;
        private readonly bool _pgoInstrumentation;

        public Program(Crossgen2RootCommand command)
        {
            _command = command;
            _inputBubble = Get(command.InputBubble);
            _singleFileCompilation = Get(command.SingleFileCompilation);
            _outNearInput = Get(command.OutNearInput);
            _outputFilePath = Get(command.OutputFilePath);
            _generatePortableCallHelpers = Get(command.GeneratePortableCallHelpers);
            _pgoInstrumentation = Get(command.PgoInstrumentation);

            if (Get(command.WaitForDebugger))
            {
                Console.WriteLine("Waiting for debugger to attach. Press ENTER to continue");
                Console.ReadLine();
            }
        }

        private void ConfigureImageBase(TargetDetails targetDetails)
        {
            bool is64BitTarget = targetDetails.PointerSize == sizeof(long);

            string imageBaseArg = Get(_command.ImageBase);
            if (imageBaseArg != null)
                _imageBase = is64BitTarget ? Convert.ToUInt64(imageBaseArg, 16) : Convert.ToUInt32(imageBaseArg, 16);
            else
                _imageBase = is64BitTarget ? PEWriter.PE64HeaderConstants.DllImageBase : PEWriter.PE32HeaderConstants.ImageBase;
        }

        public int Run()
        {
            if (_outputFilePath == null && !_outNearInput && _generatePortableCallHelpers is null)
                throw new CommandLineException(SR.MissingOutputFile);

            if (_singleFileCompilation && !_outNearInput)
                throw new CommandLineException(SR.MissingOutNearInput);

            var logger = new Logger(Console.Out, Get(_command.IsVerbose));

            (TargetArchitecture targetArchitecture, TargetOS targetOS, TargetAbi targetAbi) =
                Helpers.GetTargetSpec(Get(_command.TargetArchitecture), Get(_command.TargetOS));

            bool supportsPortableCallHelpers = (targetArchitecture, targetOS) is
                (TargetArchitecture.Wasm32, TargetOS.Browser or TargetOS.Wasi) or
                (TargetArchitecture.Wasm64, TargetOS.Browser);
            if (_generatePortableCallHelpers is not null && !supportsPortableCallHelpers)
            {
                throw new CommandLineException(SR.GeneratePortableCallHelpersRequiresWasmTarget);
            }
            string wasiRuntimeConfigPath = _command.Result.GetResult(_command.WasiRuntimeConfig) is null
                ? null
                : Get(_command.WasiRuntimeConfig) ?? "";
            int? wasiR2RImageSize = Get(_command.WasiR2RImageSize);
            if ((wasiRuntimeConfigPath is not null || wasiR2RImageSize is not null) &&
                (_generatePortableCallHelpers is null || targetOS != TargetOS.Wasi))
            {
                throw new CommandLineException(SR.WasiRelinkOptionsRequireWasi);
            }
            if (wasiR2RImageSize <= 0)
            {
                throw new CommandLineException(SR.WasiR2RImageSizeMustBePositive);
            }
            if (Get(_command.GenerateWasmDataObject) is string symbol)
            {
                if (targetArchitecture is not (TargetArchitecture.Wasm32 or TargetArchitecture.Wasm64) ||
                    string.IsNullOrEmpty(symbol) || _outputFilePath is null || _generatePortableCallHelpers is not null ||
                    _command.Result.GetValue(_command.InputFilePaths) is not { Count: 1 } inputFiles)
                {
                    throw new CommandLineException(SR.GenerateWasmDataObjectInvalidArguments);
                }

                foreach (string input in inputFiles.Values)
                    WasmDataObject.Write(_outputFilePath, symbol, File.ReadAllBytes(input), new TargetDetails(targetArchitecture, targetOS, targetAbi), logger);

                return 0;
            }

            if (targetArchitecture == TargetArchitecture.Wasm64 && _generatePortableCallHelpers is null &&
                (targetOS != TargetOS.Browser || Get(_command.OutputFormat) != ReadyToRunContainerFormat.Wasm))
            {
                throw new CommandLineException(SR.Wasm64ReadyToRunUnsupported);
            }
            bool targetAllowsRuntimeCodeGeneration = Get(_command.TargetAllowsRuntimeCodeGeneration)
                ?? GetTargetAllowsRuntimeCodeGeneration(targetOS, targetArchitecture);
            bool targetIsSingleThreaded = Get(_command.TargetSingleThreaded)
                ?? GetTargetIsSingleThreaded(targetArchitecture);

            if (_pgoInstrumentation &&
                (targetOS != TargetOS.Browser || targetArchitecture != TargetArchitecture.Wasm32 || !targetIsSingleThreaded))
                throw new CommandLineException(SR.ErrorPgoInstrumentationRequiresBrowserWasm);

            // Crossgen2 is partial AOT and its pre-compiled methods can be thrown away at runtime if
            // they mismatch in required ISAs or computed layouts of structs. On targets that allow
            // runtime code generation we keep Vector<T> usage optimistic so we never hard code a
            // dependency that could invalidate the entire image. On targets that do not allow
            // runtime code generation, we do not want an ISA mismatch to invalidate any code
            // in the image. There we make Vector<T> non-optimistic and hard code the ISA support
            // to avoid falling back to the interpreter.
            bool isVectorTOptimistic = targetAllowsRuntimeCodeGeneration;
            bool allowOptimistic = _command.OptimizationMode != OptimizationMode.PreferSize;

            if (!targetAllowsRuntimeCodeGeneration)
            {
                allowOptimistic = false;
            }

            InstructionSetSupport instructionSetSupport = Helpers.ConfigureInstructionSetSupport(Get(_command.InstructionSet), Get(_command.MaxVectorTBitWidth), isVectorTOptimistic, targetArchitecture, targetOS,
                SR.InstructionSetMustNotBe, SR.InstructionSetInvalidImplication, logger,
                allowOptimistic: allowOptimistic,
                isReadyToRun: true);
            if (!targetAllowsRuntimeCodeGeneration)
            {
                instructionSetSupport = Helpers.GetFixedInstructionSetSupport(instructionSetSupport);
            }

            SharedGenericsMode genericsMode = SharedGenericsMode.CanonicalReferenceTypes;
            var targetDetails = new TargetDetails(targetArchitecture, targetOS, targetAbi, instructionSetSupport.GetVectorTSimdVector());

            ConfigureImageBase(targetDetails);

            bool versionBubbleIncludesCoreLib = false;
            Dictionary<string, string> inputFilePathsArg = _command.Result.GetValue(_command.InputFilePaths);
            Dictionary<string, string> unrootedInputFilePathsArg = Get(_command.UnrootedInputFilePaths);

            if (_inputBubble)
            {
                versionBubbleIncludesCoreLib = true;
            }
            else
            {
                if (!_singleFileCompilation)
                {
                    foreach (var inputFile in inputFilePathsArg)
                    {
                        if (string.Equals(inputFile.Key, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase))
                        {
                            versionBubbleIncludesCoreLib = true;
                            break;
                        }
                    }
                }
                if (!versionBubbleIncludesCoreLib)
                {
                    foreach (var inputFile in unrootedInputFilePathsArg)
                    {
                        if (string.Equals(inputFile.Key, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase))
                        {
                            versionBubbleIncludesCoreLib = true;
                            break;
                        }
                    }
                }
            }

            //
            // Initialize type system context
            //
            _typeSystemContext = new ReadyToRunCompilerContext(targetDetails, genericsMode, versionBubbleIncludesCoreLib,
                targetAllowsRuntimeCodeGeneration,
                targetIsSingleThreaded,
                instructionSetSupport,
                oldTypeSystemContext: null);

            string compositeRootPath = Get(_command.CompositeRootPath);

            // Collections for already loaded modules
            Dictionary<string, string> inputFilePaths = new Dictionary<string, string>();
            Dictionary<string, string> unrootedInputFilePaths = new Dictionary<string, string>();
            HashSet<ModuleDesc> versionBubbleModulesHash = new HashSet<ModuleDesc>();
            Dictionary<string, string> referenceFilePaths = Get(_command.ReferenceFilePaths);

            using (PerfEventSource.StartStopEvents.LoadingEvents())
            {
                //
                // TODO: To support our pre-compiled test tree, allow input files that aren't managed assemblies since
                // some tests contain a mixture of both managed and native binaries.
                //
                // See: https://github.com/dotnet/corert/issues/2785
                //
                // When we undo this hack, replace the foreach with
                //  typeSystemContext.InputFilePaths = inFilePaths;
                //

                foreach (var inputFile in inputFilePathsArg)
                {
                    try
                    {
                        var module = _typeSystemContext.GetModuleFromPath(inputFile.Value);
                        if ((module.PEReader.PEHeaders.CorHeader.Flags & (CorFlags.ILLibrary | CorFlags.ILOnly)) == (CorFlags)0
                            && module.PEReader.TryGetCompositeReadyToRunHeader(out int _))
                        {
                            Console.WriteLine(SR.IgnoringCompositeImage, inputFile.Value);
                            continue;
                        }
                        _allInputFilePaths.Add(inputFile.Key, inputFile.Value);
                        inputFilePaths.Add(inputFile.Key, inputFile.Value);
                        _referenceableModules.Add(module);
                        compositeRootPath ??= Path.GetDirectoryName(inputFile.Value);
                    }
                    catch (TypeSystemException.BadImageFormatException)
                    {
                        // Keep calm and carry on.
                    }
                }

                foreach (var unrootedInputFile in unrootedInputFilePathsArg)
                {
                    try
                    {
                        var module = _typeSystemContext.GetModuleFromPath(unrootedInputFile.Value);
                        if (!_allInputFilePaths.ContainsKey(unrootedInputFile.Key))
                        {
                            _allInputFilePaths.Add(unrootedInputFile.Key, unrootedInputFile.Value);
                            unrootedInputFilePaths.Add(unrootedInputFile.Key, unrootedInputFile.Value);
                            _referenceableModules.Add(module);
                            compositeRootPath ??= Path.GetDirectoryName(unrootedInputFile.Value);
                        }
                    }
                    catch (TypeSystemException.BadImageFormatException)
                    {
                        // Keep calm and carry on.
                    }
                }

                CheckManagedCppInputFiles(_allInputFilePaths.Values);

                _typeSystemContext.InputFilePaths = _allInputFilePaths;
                _typeSystemContext.ReferenceFilePaths = referenceFilePaths;

                if (_typeSystemContext.InputFilePaths.Count == 0)
                {
                    if (inputFilePathsArg.Count > 0)
                    {
                        Console.WriteLine(SR.InputWasNotLoadable);
                        return 2;
                    }
                    throw new CommandLineException(SR.NoInputFiles);
                }

                Dictionary<string, string> inputBubbleReferenceFilePaths = Get(_command.InputBubbleReferenceFilePaths);
                foreach (var referenceFile in referenceFilePaths.Values)
                {
                    try
                    {
                        EcmaModule module = _typeSystemContext.GetModuleFromPath(referenceFile, throwOnFailureToLoad: false);
                        if (module == null)
                            continue;

                        _referenceableModules.Add(module);
                        if (_inputBubble && inputBubbleReferenceFilePaths.Count == 0)
                        {
                            // In large version bubble mode add reference paths to the compilation group
                            // Consider bubble as large if no explicit bubble references were passed
                            versionBubbleModulesHash.Add(module);
                        }
                    }
                    catch { } // Ignore non-managed pe files
                }

                if (_inputBubble)
                {
                    foreach (var referenceFile in inputBubbleReferenceFilePaths.Values)
                    {
                        try
                        {
                            EcmaModule module = _typeSystemContext.GetModuleFromPath(referenceFile, throwOnFailureToLoad: false);

                            if (module == null)
                                continue;

                            versionBubbleModulesHash.Add(module);
                        }
                        catch { } // Ignore non-managed pe files
                    }
                }
            }

            string systemModuleName = Get(_command.SystemModuleName) ?? Helpers.DefaultSystemModule;
            _typeSystemContext.SetSystemModule((EcmaModule)_typeSystemContext.GetModuleForSimpleName(systemModuleName));
            ReadyToRunCompilerContext typeSystemContext = _typeSystemContext;

            if (_generatePortableCallHelpers is not null)
            {
                return PortableCallHelpers.PortableCallHelpersGenerator.Run(typeSystemContext, new PortableCallHelpers.PortableCallHelpersGeneratorOptions
                {
                    OutputDirectory = _generatePortableCallHelpers,
                    PInvokeModules = Get(_command.DirectPInvoke),
                    PInvokeModuleLists = Get(_command.DirectPInvokeList),
                    // The normalized name, so that platform attributes match regardless of how
                    // --targetos was spelled on the command line.
                    TargetOS = targetOS.ToString().ToLowerInvariant(),
                    WasiRuntimeConfigPath = wasiRuntimeConfigPath,
                    WasiR2RImageSize = wasiR2RImageSize.GetValueOrDefault(),
                }, logger);
            }

            if (_singleFileCompilation)
            {
                var singleCompilationInputFilePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (var inputFile in inputFilePaths)
                {
                    var singleCompilationVersionBubbleModulesHash = new HashSet<ModuleDesc>(versionBubbleModulesHash);

                    singleCompilationInputFilePaths.Clear();
                    singleCompilationInputFilePaths.Add(inputFile.Key, inputFile.Value);
                    typeSystemContext.InputFilePaths = singleCompilationInputFilePaths;

                    if (!_inputBubble)
                    {
                        bool singleCompilationVersionBubbleIncludesCoreLib = versionBubbleIncludesCoreLib || string.Equals(inputFile.Key, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase);

                        typeSystemContext = new ReadyToRunCompilerContext(targetDetails, genericsMode, singleCompilationVersionBubbleIncludesCoreLib,
                            targetAllowsRuntimeCodeGeneration,
                            targetIsSingleThreaded,
                            _typeSystemContext.InstructionSetSupport,
                            _typeSystemContext);
                        typeSystemContext.InputFilePaths = singleCompilationInputFilePaths;
                        typeSystemContext.ReferenceFilePaths = referenceFilePaths;
                        typeSystemContext.SetSystemModule((EcmaModule)typeSystemContext.GetModuleForSimpleName(systemModuleName));
                    }

                    RunSingleCompilation(singleCompilationInputFilePaths, instructionSetSupport, compositeRootPath, unrootedInputFilePaths, singleCompilationVersionBubbleModulesHash, typeSystemContext, logger);
                }

                // In case of inputbubble ni.dll are created as ni.dll.tmp in order to not interfere with crossgen2, move them all to ni.dll
                // See https://github.com/dotnet/runtime/issues/55663#issuecomment-898161751 for more details
                if (_inputBubble)
                {
                    foreach (var inputFile in inputFilePaths)
                    {
                        var tmpOutFile = GetNearOutputFilePath(inputFile.Value, temporary: true);
                        var outFile = GetNearOutputFilePath(inputFile.Value, temporary: false);
                        Console.WriteLine($@"Moving R2R PE file: {tmpOutFile} to {outFile}");
                        System.IO.File.Move(tmpOutFile, outFile);
                    }
                }
            }
            else
            {
                RunSingleCompilation(inputFilePaths, instructionSetSupport, compositeRootPath, unrootedInputFilePaths, versionBubbleModulesHash, typeSystemContext, logger);
            }

            return 0;
        }

        private static string GetNearOutputFilePath(string inFilePath, bool temporary)
        {
            string inputFileExtension = Path.GetExtension(inFilePath);
            if (inputFileExtension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return Path.ChangeExtension(inFilePath, temporary ? ".ni.dll.tmp" : ".ni.dll");
            }
            else if (inputFileExtension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return Path.ChangeExtension(inFilePath, temporary ? ".ni.exe.tmp" : ".ni.exe");
            }
            else
            {
                throw new CommandLineException(string.Format(SR.UnsupportedInputFileExtension, inputFileExtension));
            }
        }

        private void RunSingleCompilation(Dictionary<string, string> inFilePaths, InstructionSetSupport instructionSetSupport, string compositeRootPath, Dictionary<string, string> unrootedInputFilePaths, HashSet<ModuleDesc> versionBubbleModulesHash, ReadyToRunCompilerContext typeSystemContext, Logger logger)
        {
            //
            // Initialize output filename
            //
            var e = inFilePaths.GetEnumerator();
            e.MoveNext();
            string inFilePath = e.Current.Value;
            string nearOutFilePath = GetNearOutputFilePath(inFilePath, temporary: _singleFileCompilation && _inputBubble);

            string outFile = _outNearInput ? nearOutFilePath : _outputFilePath;
            string dgmlLogFileName = Get(_command.DgmlLogFileName);

            using (PerfEventSource.StartStopEvents.CompilationEvents())
            {
                ReadyToRunCodegenCompilation compilation;
                using (PerfEventSource.StartStopEvents.LoadingEvents())
                {
                    List<EcmaModule> inputModules = new List<EcmaModule>();
                    List<EcmaModule> rootingModules = new List<EcmaModule>();
                    HashSet<EcmaModule> crossModuleInlineableCode = new HashSet<EcmaModule>();

                    foreach (var inputFile in inFilePaths)
                    {
                        EcmaModule module = typeSystemContext.GetModuleFromPath(inputFile.Value);
                        inputModules.Add(module);
                        rootingModules.Add(module);
                        versionBubbleModulesHash.Add(module);


                        if (!_command.CompositeOrInputBubble)
                        {
                            break;
                        }
                    }

                    foreach (var unrootedInputFile in unrootedInputFilePaths)
                    {
                        EcmaModule module = typeSystemContext.GetModuleFromPath(unrootedInputFile.Value);
                        inputModules.Add(module);
                        versionBubbleModulesHash.Add(module);
                    }

                    string[] crossModuleInlining = Get(_command.CrossModuleInlining);
                    if (crossModuleInlining.Length > 0)
                    {
                        foreach (var crossModulePgoAssemblyName in crossModuleInlining)
                        {
                            foreach (var module in _referenceableModules)
                            {
                                if (!versionBubbleModulesHash.Contains(module))
                                {
                                    if (crossModulePgoAssemblyName == "*" ||
                                            string.Equals(crossModulePgoAssemblyName, module.Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
                                    {
                                        crossModuleInlineableCode.Add((EcmaModule)module);
                                    }
                                }
                            }
                        }
                    }

                    //
                    // Initialize compilation group and compilation roots
                    //

                    // Single method mode?
                    MethodDesc singleMethod = CheckAndParseSingleMethodModeArguments(typeSystemContext);

                    List<string> mibcFiles = new List<string>();
                    foreach (var file in Get(_command.MibcFilePaths))
                    {
                        mibcFiles.Add(file);
                    }

                    List<ModuleDesc> versionBubbleModules = new List<ModuleDesc>(versionBubbleModulesHash);
                    bool composite = Get(_command.Composite);
                    if (!composite && inputModules.Count != 1)
                    {
                        throw new Exception(string.Format(SR.ErrorMultipleInputFilesCompositeModeOnly, string.Join("; ", inputModules)));
                    }

                    string rtrHeaderSymbolName = Get(_command.ReadyToRunHeaderSymbolName);

                    ReadyToRunContainerFormat format = Get(_command.OutputFormat);
                    if (format == ReadyToRunContainerFormat.PE && typeSystemContext.Target.Architecture == TargetArchitecture.Wasm32)
                    {
                        format = ReadyToRunContainerFormat.Wasm;
                    }
                    if (!composite && format != ReadyToRunContainerFormat.PE && format != ReadyToRunContainerFormat.Wasm)
                    {
                        throw new Exception(string.Format(SR.ErrorContainerFormatRequiresComposite, format));
                    }

                    string webcilComponentBundle = Get(_command.WebcilComponentBundle);
                    if (webcilComponentBundle is not null)
                    {
                        if (!composite || format != ReadyToRunContainerFormat.Wasm || _singleFileCompilation ||
                            typeSystemContext.Target.Architecture != TargetArchitecture.Wasm32)
                        {
                            throw new CommandLineException(SR.ErrorWebcilComponentBundleRequiresWasmComposite);
                        }
                        if (string.IsNullOrWhiteSpace(webcilComponentBundle))
                        {
                            throw new CommandLineException(SR.ErrorWebcilComponentBundlePathEmpty);
                        }

                        string bundlePath = Path.GetFullPath(webcilComponentBundle);
                        StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                        if (string.Equals(bundlePath, Path.GetFullPath(outFile), pathComparison))
                        {
                            throw new CommandLineException(SR.ErrorWebcilComponentBundlePathCollision);
                        }

                        foreach (string inputFile in _allInputFilePaths.Values)
                        {
                            string relativePath = Path.GetRelativePath(compositeRootPath, inputFile);
                            if (relativePath == inputFile || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                            {
                                relativePath = Path.GetFileName(inputFile);
                            }
                            string componentPath = Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outFile)), relativePath), ".wasm");
                            if (string.Equals(bundlePath, Path.GetFullPath(inputFile), pathComparison) ||
                                string.Equals(bundlePath, componentPath, pathComparison))
                            {
                                throw new CommandLineException(SR.ErrorWebcilComponentBundlePathCollision);
                            }
                        }
                    }
                    if (rtrHeaderSymbolName is not null)
                    {
                        if (!composite)
                        {
                            throw new Exception(SR.ErrorReadyToRunHeaderSymbolNameRequiresComposite);
                        }

                        if (string.IsNullOrWhiteSpace(rtrHeaderSymbolName))
                        {
                            throw new Exception(SR.ErrorReadyToRunHeaderSymbolNameEmpty);
                        }
                    }

                    bool stripILBodies = Get(_command.StripILBodies);
                    if (!composite && stripILBodies)
                    {
                        throw new Exception(SR.ErrorStripILBodiesRequiresComposite);
                    }

                    bool compileBubbleGenerics = Get(_command.CompileBubbleGenerics);
                    ReadyToRunCompilationModuleGroupBase compilationGroup;
                    List<ICompilationRootProvider> compilationRoots = new List<ICompilationRootProvider>();
                    ReadyToRunCompilationModuleGroupConfig groupConfig = new ReadyToRunCompilationModuleGroupConfig();
                    groupConfig.Context = typeSystemContext;
                    groupConfig.IsCompositeBuildMode = composite;
                    groupConfig.IsInputBubble = _inputBubble;
                    groupConfig.CompilationModuleSet = inputModules;
                    groupConfig.VersionBubbleModuleSet = versionBubbleModules;
                    groupConfig.CompileGenericDependenciesFromVersionBubbleModuleSet = compileBubbleGenerics;
                    groupConfig.CrossModuleGenericCompilation = crossModuleInlineableCode.Count > 0;
                    groupConfig.CrossModuleInlining = groupConfig.CrossModuleGenericCompilation; // Currently we set these flags to the same values
                    groupConfig.CrossModuleInlineable = crossModuleInlineableCode;
                    groupConfig.CompileAllPossibleCrossModuleCode = false;
                    groupConfig.InstructionSetSupport = instructionSetSupport;
                    groupConfig.DirectPInvokes = new DirectPInvokeSet(typeSystemContext.Target, Get(_command.DirectPInvoke), Get(_command.DirectPInvokeList));

                    // Handle non-local generics command line option
                    ModuleDesc nonLocalGenericsHome = compileBubbleGenerics ? inputModules[0] : null;
                    string nonLocalGenericsModule = Get(_command.NonLocalGenericsModule);
                    if (nonLocalGenericsModule == "*")
                    {
                        groupConfig.CompileAllPossibleCrossModuleCode = true;
                        nonLocalGenericsHome = inputModules[0];
                    }
                    else if (nonLocalGenericsModule == "")
                    {
                        // Nothing was specified
                    }
                    else
                    {
                        bool matchFound = false;

                        // Allow module to be specified by assembly name or by filename
                        if (nonLocalGenericsModule.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            nonLocalGenericsModule = Path.GetFileNameWithoutExtension(nonLocalGenericsModule);
                        foreach (var module in inputModules)
                        {
                            if (string.Equals(module.Assembly.GetName().Name, nonLocalGenericsModule, StringComparison.OrdinalIgnoreCase))
                            {
                                matchFound = true;
                                nonLocalGenericsHome = module;
                                groupConfig.CompileAllPossibleCrossModuleCode = true;
                                break;
                            }
                        }

                        if (!matchFound)
                        {
                            foreach (var module in _referenceableModules)
                            {
                                if (string.Equals(module.Assembly.GetName().Name, nonLocalGenericsModule, StringComparison.OrdinalIgnoreCase))
                                {
                                    matchFound = true;
                                    break;
                                }
                            }

                            if (!matchFound)
                            {
                                throw new CommandLineException(string.Format(SR.ErrorNonLocalGenericsModule, nonLocalGenericsModule));
                            }
                        }
                    }

                    bool compileNoMethods = Get(_command.CompileNoMethods);
                    if (singleMethod != null)
                    {
                        // Compiling just a single method
                        compilationGroup = new SingleMethodCompilationModuleGroup(
                            groupConfig,
                            singleMethod);
                        compilationRoots.Add(new SingleMethodRootProvider(singleMethod));
                    }
                    else if (compileNoMethods)
                    {
                        compilationGroup = new NoMethodsCompilationModuleGroup(groupConfig);
                    }
                    else
                    {
                        // Single assembly compilation.
                        compilationGroup = new ReadyToRunSingleAssemblyCompilationModuleGroup(groupConfig);
                    }

                    // R2R field layout needs compilation group information
                    typeSystemContext.SetCompilationGroup(compilationGroup);

                    // Load any profiles generated by method call chain analyis
                    CallChainProfile jsonProfile = null;
                    string callChainProfileFile = Get(_command.CallChainProfileFile);
                    if (!string.IsNullOrEmpty(callChainProfileFile))
                    {
                        jsonProfile = new CallChainProfile(callChainProfileFile, typeSystemContext, _referenceableModules);
                    }

                    // Examine profile guided information as appropriate
                    MIbcProfileParser.MibcGroupParseRules parseRule;
                    if (nonLocalGenericsHome != null)
                    {
                        parseRule = MIbcProfileParser.MibcGroupParseRules.VersionBubbleWithCrossModule2;
                    }
                    else
                    {
                        parseRule = MIbcProfileParser.MibcGroupParseRules.VersionBubbleWithCrossModule1;
                    }

                    ProfileDataManager profileDataManager =
                        new ProfileDataManager(logger,
                        _referenceableModules,
                        inputModules,
                        versionBubbleModules,
                        crossModuleInlineableCode,
                        nonLocalGenericsHome,
                        mibcFiles,
                        parseRule,
                        jsonProfile,
                        typeSystemContext,
                        compilationGroup,
                        Get(_command.EmbedPgoData),
                        Get(_command.SupportIbc),
                        crossModuleInlineableCode.Count == 0 ? compilationGroup.VersionsWithMethodBody : compilationGroup.CrossModuleInlineable,
                        Get(_command.SynthesizeRandomMibc));

                    bool partial = Get(_command.Partial);
                    compilationGroup.ApplyProfileGuidedOptimizationData(profileDataManager, partial);

                    if ((singleMethod == null) && !compileNoMethods)
                    {
                        // For normal compilations add compilation roots.
                        foreach (var module in rootingModules)
                        {
                            compilationRoots.Add(new ReadyToRunProfilingRootProvider(module, profileDataManager));
                            // If we're doing partial precompilation, only use profile data.
                            if (!partial)
                            {
                                if (ReadyToRunVisibilityRootProvider.UseVisibilityBasedRootProvider(module))
                                {
                                    compilationRoots.Add(new ReadyToRunVisibilityRootProvider(module));

                                    if (ReadyToRunXmlRootProvider.TryCreateRootProviderFromEmbeddedDescriptorFile(module, out ReadyToRunXmlRootProvider xmlProvider))
                                    {
                                        compilationRoots.Add(xmlProvider);
                                    }
                                }
                                else
                                {
                                    compilationRoots.Add(new ReadyToRunLibraryRootProvider(module));
                                }
                            }

                            if (!_command.CompositeOrInputBubble)
                            {
                                break;
                            }
                        }
                    }

                    if (!typeSystemContext.TargetAllowsRuntimeCodeGeneration && typeSystemContext.BubbleIncludesCoreModule)
                    {
                        // For some platforms, we cannot JIT.
                        // As a result, we need to ensure that we have a fallback implementation for all hardware intrinsics
                        // that are marked as supported.
                        // Otherwise, the interpreter won't have an implementation it can call for any non-ReadyToRun code.
                        compilationRoots.Add(new ReadyToRunHardwareIntrinsicRootProvider(typeSystemContext));
                    }

                    // In single-file compilation mode, use the assembly's DebuggableAttribute to determine whether to optimize
                    // or produce debuggable code if an explicit optimization level was not specified on the command line
                    OptimizationMode optimizationMode = _command.OptimizationMode;
                    if (optimizationMode == OptimizationMode.None && !Get(_command.OptimizeDisabled) && !composite)
                    {
                        System.Diagnostics.Debug.Assert(inputModules.Count == 1);
                        optimizationMode = ((EcmaAssembly)inputModules[0].Assembly).HasOptimizationsDisabled() ? OptimizationMode.None : OptimizationMode.Blended;
                    }

                    CompositeImageSettings compositeImageSettings = new CompositeImageSettings();
                    string compositeKeyFile = Get(_command.CompositeKeyFile);
                    if (compositeKeyFile != null)
                    {
                        byte[] compositeStrongNameKey = File.ReadAllBytes(compositeKeyFile);
                        if (!IsValidPublicKey(compositeStrongNameKey))
                        {
                            throw new Exception(string.Format(SR.ErrorCompositeKeyFileNotPublicKey));
                        }

                        compositeImageSettings.PublicKey = compositeStrongNameKey.ToImmutableArray();
                    }

                    if (rtrHeaderSymbolName != null)
                    {
                        compositeImageSettings.ReadyToRunHeaderSymbolName = rtrHeaderSymbolName;
                    }

                    //
                    // Compile
                    //

                    ReadyToRunCodegenCompilationBuilder builder = new ReadyToRunCodegenCompilationBuilder(
                        typeSystemContext, compilationGroup, _allInputFilePaths.Values, compositeRootPath);
                    string compilationUnitPrefix = "";
                    builder.UseCompilationUnitPrefix(compilationUnitPrefix);

                    ILProvider ilProvider = new ReadyToRunILProvider(compilationGroup);

                    DependencyTrackingLevel trackingLevel = dgmlLogFileName == null ?
                        DependencyTrackingLevel.None : (Get(_command.GenerateFullDgmlLog) ? DependencyTrackingLevel.All : DependencyTrackingLevel.First);

                    NodeFactoryOptimizationFlags nodeFactoryFlags = default(NodeFactoryOptimizationFlags);
                    nodeFactoryFlags.OptimizeAsyncMethods = Get(_command.AsyncMethodOptimization);
                    nodeFactoryFlags.TypeValidation = Get(_command.TypeValidation);
                    nodeFactoryFlags.DeterminismStress = Get(_command.DeterminismStress);
                    nodeFactoryFlags.PrintReproArgs = Get(_command.PrintReproInstructions);
                    nodeFactoryFlags.EnableCachedInterfaceDispatchSupport = Get(_command.EnableCachedInterfaceDispatchSupport) ?? !typeSystemContext.TargetAllowsRuntimeCodeGeneration;
                    nodeFactoryFlags.GenerateUnboxingStubs = Get(_command.GenerateUnboxingStubs) ?? !typeSystemContext.TargetAllowsRuntimeCodeGeneration;
                    nodeFactoryFlags.AuxiliaryModules = Get(_command.AuxiliaryModules);
                    nodeFactoryFlags.StripInliningInfo = Get(_command.StripInliningInfo);
                    nodeFactoryFlags.StripDebugInfo = Get(_command.StripDebugInfo);
                    nodeFactoryFlags.PgoInstrumentation = _pgoInstrumentation;
                    nodeFactoryFlags.StripILBodies = stripILBodies && !_pgoInstrumentation;

                    builder
                        .UseMapFile(Get(_command.Map))
                        .UseMapCsvFile(Get(_command.MapCsv))
                        .UsePdbFile(Get(_command.Pdb), Get(_command.PdbPath))
                        .UsePerfMapFile(Get(_command.PerfMap), Get(_command.PerfMapPath), Get(_command.PerfMapFormatVersion))
                        .UseWasmDebugInfo(Get(_command.WasmDebugInfoOption))
                        .UseDeferredWasmCalls(!Get(_command.DisableDeferredWasmCalls))
                        .UseProfileFile(jsonProfile != null)
                        .UseProfileData(profileDataManager)
                        .UseNodeFactoryOptimizationFlags(nodeFactoryFlags)
                        .FileLayoutAlgorithms(Get(_command.MethodLayout), Get(_command.FileLayout))
                        .UseCompositeImageSettings(compositeImageSettings)
                        .UseWebcilComponentBundle(webcilComponentBundle)
                        .UseJitPath(Get(_command.JitPath))
                        .UseInstructionSetSupport(instructionSetSupport)
                        .UseCustomPESectionAlignment(Get(_command.CustomPESectionAlignment))
                        .UseVerifyTypeAndFieldLayout(Get(_command.VerifyTypeAndFieldLayout))
                        .UseHotColdSplitting(Get(_command.HotColdSplitting))
                        .UseVerifyGCModeTransitions(Get(_command.VerifyGCModeTransitions))
                        .GenerateOutputFile(outFile)
                        .UseImageBase(_imageBase)
                        .UseContainerFormat(format)
                        .UseILProvider(ilProvider)
                        .UseBackendOptions(Get(_command.CodegenOptions))
                        .UseLogger(logger)
                        .UseParallelism(Get(_command.Parallelism))
                        .UseResilience(Get(_command.Resilient))
                        .UseDependencyTracking(trackingLevel)
                        .UseCompilationRoots(compilationRoots)
                        .UseOptimizationMode(optimizationMode);

                    builder.UseGenericCycleDetection(
                        depthCutoff: Get(_command.GenericCycleDepthCutoff),
                        breadthCutoff: Get(_command.GenericCycleBreadthCutoff));

                    builder.UsePrintReproInstructions(CreateReproArgumentString);

                    compilation = (ReadyToRunCodegenCompilation)builder.ToCompilation();

                }
                using (compilation)
                {
                    compilation.Compile(outFile);

                    if (dgmlLogFileName != null)
                        compilation.WriteDependencyLog(dgmlLogFileName);

                    if (compilation.DeterminismCheckFailed)
                        throw new Exception("Determinism Check Failed");
                }
            }
        }

        private static bool GetTargetAllowsRuntimeCodeGeneration(TargetOS operatingSystem, TargetArchitecture architecture)
        {
            return operatingSystem is not (TargetOS.iOS or TargetOS.iOSSimulator or TargetOS.MacCatalyst or TargetOS.tvOS or TargetOS.tvOSSimulator or TargetOS.Browser or TargetOS.Wasi)
                && architecture is not TargetArchitecture.Wasm32;
        }

        // CoreCLR on WebAssembly is built without FEATURE_MULTITHREADING by default.
        private static bool GetTargetIsSingleThreaded(TargetArchitecture architecture)
        {
            return architecture is TargetArchitecture.Wasm32 or TargetArchitecture.Wasm64;
        }

        private void CheckManagedCppInputFiles(IEnumerable<string> inputPaths)
        {
            foreach (string inputFilePath in inputPaths)
            {
                EcmaModule module = _typeSystemContext.GetModuleFromPath(inputFilePath);
                if ((module.PEReader.PEHeaders.CorHeader.Flags & (CorFlags.ILLibrary | CorFlags.ILOnly)) == (CorFlags)0)
                {
                    throw new CommandLineException(string.Format(SR.ManagedCppNotSupported, inputFilePath));
                }
            }
        }

        private static TypeDesc FindType(CompilerTypeSystemContext context, string typeName)
        {
            ModuleDesc systemModule = context.SystemModule;

            TypeDesc foundType = systemModule.GetTypeByCustomAttributeTypeName(typeName, false,
                (module, typeDefName) => (MetadataType)module.Context.GetCanonType(typeDefName));

            if (foundType == null)
                throw new CommandLineException(string.Format(SR.TypeNotFound, typeName));

            return foundType;
        }

        private MethodDesc CheckAndParseSingleMethodModeArguments(CompilerTypeSystemContext context)
        {
            string[] singleMethodGenericArgs = Get(_command.SingleMethodGenericArgs);
            string singleMethodName = Get(_command.SingleMethodName);
            string singleMethodTypeName = Get(_command.SingleMethodTypeName);
            if (singleMethodName == null && singleMethodTypeName == null && singleMethodGenericArgs.Length == 0)
                return null;

            if (singleMethodName == null || singleMethodTypeName == null)
                throw new CommandLineException(SR.TypeAndMethodNameNeeded);

            TypeDesc owningType = FindType(context, singleMethodTypeName);

            // TODO: allow specifying signature to distinguish overloads
            MethodDesc method = null;
            bool printMethodList = false;
            int curIndex = 0;
            foreach (var searchMethod in owningType.GetMethods())
            {
                if (searchMethod.GetName() != singleMethodName)
                    continue;

                curIndex++;
                if (Get(_command.SingleMethodIndex) != 0)
                {
                    if (curIndex == Get(_command.SingleMethodIndex))
                    {
                        method = searchMethod;
                        break;
                    }
                }
                else
                {
                    if (method == null)
                    {
                        method = searchMethod;
                    }
                    else
                    {
                        printMethodList = true;
                    }
                }
            }

            if (printMethodList)
            {
                curIndex = 0;
                foreach (var searchMethod in owningType.GetMethods())
                {
                    if (searchMethod.GetName() != singleMethodName)
                        continue;

                    curIndex++;
                    Console.WriteLine($"{curIndex} - {searchMethod}");
                }
                throw new CommandLineException(SR.SingleMethodIndexNeeded);
            }

            if (method == null)
                throw new CommandLineException(string.Format(SR.MethodNotFoundOnType, singleMethodName, singleMethodTypeName));

            if (method.Instantiation.Length != singleMethodGenericArgs.Length)
            {
                throw new CommandLineException(
                    string.Format(SR.GenericArgCountMismatch, method.Instantiation.Length, singleMethodName, singleMethodTypeName));
            }

            if (method.HasInstantiation)
            {
                List<TypeDesc> genericArguments = new List<TypeDesc>();
                foreach (var argString in singleMethodGenericArgs)
                    genericArguments.Add(FindType(context, argString));
                method = method.MakeInstantiatedMethod(genericArguments.ToArray());
            }

            return method;
        }

        internal static string CreateReproArgumentString(MethodDesc method)
        {
            StringBuilder sb = new StringBuilder();

            var formatter = new CustomAttributeTypeNameFormatter((IAssemblyDesc)method.Context.SystemModule);

            sb.Append($"--singlemethodtypename \"{formatter.FormatName(method.OwningType, true)}\"");
            sb.Append($" --singlemethodname \"{method.GetName()}\"");
            {
                int curIndex = 0;
                foreach (var searchMethod in method.OwningType.GetMethods())
                {
                    if (searchMethod.Name != method.Name)
                        continue;

                    curIndex++;
                    if (searchMethod == method.GetMethodDefinition())
                    {
                        sb.Append($" --singlemethodindex {curIndex}");
                    }
                }
            }

            for (int i = 0; i < method.Instantiation.Length; i++)
                sb.Append($" --singlemethodgenericarg \"{formatter.FormatName(method.Instantiation[i], true)}\"");

            return sb.ToString();
        }

        private static bool DumpReproArguments(CodeGenerationFailedException ex)
        {
            Console.WriteLine(SR.DumpReproInstructions);

            MethodDesc failingMethod = ex.Method;
            Console.WriteLine(CreateReproArgumentString(failingMethod));
            return false;
        }

        private enum AlgorithmClass
        {
            Signature = 1,
            Hash = 4,
        }

        private enum AlgorithmSubId
        {
            Sha1Hash = 4,
            MacHash = 5,
            RipeMdHash = 6,
            RipeMd160Hash = 7,
            Ssl3ShaMD5Hash = 8,
            HmacHash = 9,
            Tls1PrfHash = 10,
            HashReplacOwfHash = 11,
            Sha256Hash = 12,
            Sha384Hash = 13,
            Sha512Hash = 14,
        }

        private struct AlgorithmId
        {
            // From wincrypt.h
            private const int AlgorithmClassOffset = 13;
            private const int AlgorithmClassMask = 0x7;
            private const int AlgorithmSubIdOffset = 0;
            private const int AlgorithmSubIdMask = 0x1ff;

            private readonly uint _flags;

            public const int RsaSign = 0x00002400;
            public const int Sha = 0x00008004;

            public bool IsSet
            {
                get { return _flags != 0; }
            }

            public AlgorithmClass Class
            {
                get { return (AlgorithmClass)((_flags >> AlgorithmClassOffset) & AlgorithmClassMask); }
            }

            public AlgorithmSubId SubId
            {
                get { return (AlgorithmSubId)((_flags >> AlgorithmSubIdOffset) & AlgorithmSubIdMask); }
            }

            public AlgorithmId(uint flags)
            {
                _flags = flags;
            }
        }

        private static ReadOnlySpan<byte> s_ecmaKey => new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0 };

        private const int SnPublicKeyBlobSize = 13;

        // From wincrypt.h
        private const byte PublicKeyBlobId = 0x06;

        // internal for testing
        internal const int s_publicKeyHeaderSize = SnPublicKeyBlobSize - 1;

        // From StrongNameInternal.cpp
        // Checks to see if a public key is a valid instance of a PublicKeyBlob as
        // defined in StongName.h
        internal static bool IsValidPublicKey(byte[] blob)
        {
            // The number of public key bytes must be at least large enough for the header and one byte of data.
            if (blob.Length < s_publicKeyHeaderSize + 1)
            {
                return false;
            }

            // Check for the ECMA key, which does not obey the invariants checked below.
            if (blob.AsSpan().SequenceEqual(s_ecmaKey))
            {
                return true;
            }

            var blobReader = new BinaryReader(new MemoryStream(blob, writable: false));

            // Signature algorithm ID
            var sigAlgId = blobReader.ReadUInt32();
            // Hash algorithm ID
            var hashAlgId = blobReader.ReadUInt32();
            // Size of public key data in bytes, not including the header
            var publicKeySize = blobReader.ReadUInt32();
            // publicKeySize bytes of public key data
            var publicKey = blobReader.ReadByte();

            // The number of public key bytes must be the same as the size of the header plus the size of the public key data.
            if (blob.Length != s_publicKeyHeaderSize + publicKeySize)
            {
                return false;
            }

            // The public key must be in the wincrypto PUBLICKEYBLOB format
            if (publicKey != PublicKeyBlobId)
            {
                return false;
            }

            var signatureAlgorithmId = new AlgorithmId(sigAlgId);
            if (signatureAlgorithmId.IsSet && signatureAlgorithmId.Class != AlgorithmClass.Signature)
            {
                return false;
            }

            var hashAlgorithmId = new AlgorithmId(hashAlgId);
            if (hashAlgorithmId.IsSet && (hashAlgorithmId.Class != AlgorithmClass.Hash || hashAlgorithmId.SubId < AlgorithmSubId.Sha1Hash))
            {
                return false;
            }

            return true;
        }

        private T Get<T>(Option<T> option) => _command.Result.GetValue(option);

        private static int Main(string[] args) =>
            new Crossgen2RootCommand(args)
                .UseVersion()
                .UseExtendedHelp(Crossgen2RootCommand.PrintExtendedHelp)
                .Parse(args, new()
                {
                    ResponseFileTokenReplacer = Helpers.TryReadResponseFile,
                })
                .Invoke(new()
                {
                    EnableDefaultExceptionHandler = false
                });
    }
}
