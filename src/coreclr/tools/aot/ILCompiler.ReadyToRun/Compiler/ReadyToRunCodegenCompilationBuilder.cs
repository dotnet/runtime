// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.ReadyToRun;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.Reflection.ReadyToRun;
using ILCompiler.Win32Resources;
using Internal.IL;
using Internal.JitInterface;
using Internal.ReadyToRunConstants;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler
{
    /// <summary>
    /// Specifies the debug information emitted for WebAssembly ReadyToRun images.
    /// </summary>
    [Flags]
    public enum WasmDebugInfo
    {
        /// <summary>Do not emit WebAssembly debug information.</summary>
        None = 0,
        /// <summary>Emit the standard WebAssembly function name section.</summary>
        NameSection = 1,
        /// <summary>Emit an Emscripten-compatible function symbol map sidecar.</summary>
        SymbolMap = 2,
        /// <summary>Emit all supported WebAssembly debug information.</summary>
        All = NameSection | SymbolMap,
    }

    public sealed class ReadyToRunCodegenCompilationBuilder : CompilationBuilder
    {
        private static bool _isJitInitialized;

        private readonly ReadyToRunCompilerContext _r2rContext;
        private readonly IEnumerable<string> _inputFiles;
        private readonly string _compositeRootPath;
        private string _webcilComponentBundlePath;
        private bool _webcilSharedMemory;
        private bool _generateMapFile;
        private bool _generateMapCsvFile;
        private bool _generatePdbFile;
        private string _pdbPath;
        private bool _generatePerfMapFile;
        private string _perfMapPath;
        private int _perfMapFormatVersion;
        private bool _generateProfileFile;
        private Func<MethodDesc, string> _printReproInstructions;
        private InstructionSetSupport _instructionSetSupport;
        private ProfileDataManager _profileData;
        private MethodLayoutAlgorithm _r2rMethodLayoutAlgorithm;
        private FileLayoutAlgorithm _r2rFileLayoutAlgorithm;
        private int _customPESectionAlignment;
        private bool _verifyTypeAndFieldLayout;
        private bool _hotColdSplitting;
        private bool _verifyGCModeTransitions;
        private WasmDebugInfo _wasmDebugInfo = WasmDebugInfo.NameSection;
        private bool _enableDeferredWasmCalls = true;
        private CompositeImageSettings _compositeImageSettings;
        private ulong _imageBase;
        private NodeFactoryOptimizationFlags _nodeFactoryOptimizationFlags;
        private int _genericCycleDetectionDepthCutoff = -1;
        private int _genericCycleDetectionBreadthCutoff = -1;
        private ReadyToRunContainerFormat _format = ReadyToRunContainerFormat.PE;

        private string _jitPath;
        private string _outputFile;

        // These need to provide reasonable defaults so that the user can optionally skip
        // calling the Use/Configure methods and still get something reasonable back.
        private KeyValuePair<string, string>[] _ryujitOptions = Array.Empty<KeyValuePair<string, string>>();
        private ILProvider _ilProvider;

        public ReadyToRunCodegenCompilationBuilder(
            ReadyToRunCompilerContext context,
            ReadyToRunCompilationModuleGroupBase group,
            IEnumerable<string> inputFiles,
            string compositeRootPath)
            : base(context, group, new NativeAotNameMangler())
        {
            _r2rContext = context;
            _ilProvider = new ReadyToRunILProvider(group);
            _inputFiles = inputFiles;
            _compositeRootPath = compositeRootPath;
        }

        public override CompilationBuilder UseBackendOptions(IEnumerable<string> options)
        {
            var builder = default(ArrayBuilder<KeyValuePair<string, string>>);

            foreach (string param in options ?? Array.Empty<string>())
            {
                int indexOfEquals = param.IndexOf('=');

                // We're skipping bad parameters without reporting.
                // This is not a mainstream feature that would need to be friendly.
                // Besides, to really validate this, we would also need to check that the config name is known.
                if (indexOfEquals < 1)
                    continue;

                string name = param.Substring(0, indexOfEquals);
                string value = param.Substring(indexOfEquals + 1);

                builder.Add(new KeyValuePair<string, string>(name, value));
            }

            if (_context.Target.Abi == TargetAbi.NativeAotArmel)
            {
                builder.Add(new KeyValuePair<string, string>("JitSoftFP", "1"));
            }

            _ryujitOptions = builder.ToArray();

            return this;
        }

        public override CompilationBuilder UseILProvider(ILProvider ilProvider)
        {
            _ilProvider = ilProvider;
            return this;
        }

        protected override ILProvider GetILProvider()
        {
            return _ilProvider;
        }

        public ReadyToRunCodegenCompilationBuilder UseJitPath(string jitPath)
        {
            _jitPath = jitPath;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseProfileData(ProfileDataManager profileData)
        {
            _profileData = profileData;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder FileLayoutAlgorithms(MethodLayoutAlgorithm r2rMethodLayoutAlgorithm, FileLayoutAlgorithm r2rFileLayoutAlgorithm)
        {
            _r2rMethodLayoutAlgorithm = r2rMethodLayoutAlgorithm;
            _r2rFileLayoutAlgorithm = r2rFileLayoutAlgorithm;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseMapFile(bool generateMapFile)
        {
            _generateMapFile = generateMapFile;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseMapCsvFile(bool generateMapCsvFile)
        {
            _generateMapCsvFile = generateMapCsvFile;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UsePdbFile(bool generatePdbFile, string pdbPath)
        {
            _generatePdbFile = generatePdbFile;
            _pdbPath = pdbPath;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UsePerfMapFile(bool generatePerfMapFile, string perfMapPath, int perfMapFormatVersion)
        {
            _generatePerfMapFile = generatePerfMapFile;
            _perfMapPath = perfMapPath;
            _perfMapFormatVersion = perfMapFormatVersion;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseProfileFile(bool generateProfileFile)
        {
            _generateProfileFile = generateProfileFile;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UsePrintReproInstructions(Func<MethodDesc, string> printReproInstructions)
        {
            _printReproInstructions = printReproInstructions;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseInstructionSetSupport(InstructionSetSupport instructionSetSupport)
        {
            _instructionSetSupport = instructionSetSupport;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder GenerateOutputFile(string outputFile)
        {
            _outputFile = outputFile;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseCustomPESectionAlignment(int customPESectionAlignment)
        {
            _customPESectionAlignment = customPESectionAlignment;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseVerifyTypeAndFieldLayout(bool verifyTypeAndFieldLayout)
        {
            _verifyTypeAndFieldLayout = verifyTypeAndFieldLayout;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseVerifyGCModeTransitions(bool verifyGCModeTransitions)
        {
            _verifyGCModeTransitions = verifyGCModeTransitions;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseWasmDebugInfo(WasmDebugInfo wasmDebugInfo)
        {
            _wasmDebugInfo = wasmDebugInfo;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseHotColdSplitting(bool hotColdSplitting)
        {
            _hotColdSplitting = hotColdSplitting;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseDeferredWasmCalls(bool enable)
        {
            _enableDeferredWasmCalls = enable;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseCompositeImageSettings(CompositeImageSettings compositeImageSettings)
        {
            _compositeImageSettings = compositeImageSettings;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseWebcilComponentBundle(string path)
        {
            _webcilComponentBundlePath = path;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseWebcilSharedMemory(bool sharedMemory)
        {
            _webcilSharedMemory = sharedMemory;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseImageBase(ulong imageBase)
        {
            _imageBase = imageBase;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseNodeFactoryOptimizationFlags(NodeFactoryOptimizationFlags flags)
        {
            _nodeFactoryOptimizationFlags = flags;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseGenericCycleDetection(int depthCutoff, int breadthCutoff)
        {
            _genericCycleDetectionDepthCutoff = depthCutoff;
            _genericCycleDetectionBreadthCutoff = breadthCutoff;
            return this;
        }

        public ReadyToRunCodegenCompilationBuilder UseContainerFormat(ReadyToRunContainerFormat format)
        {
            _format = format;
            return this;
        }

        public override ICompilation ToCompilation()
        {
            // TODO: only copy COR headers for single-assembly build and for composite build with embedded MSIL
            IEnumerable<EcmaModule> inputModules = _compilationGroup.CompilationModuleSet;
            EcmaModule singleModule = _compilationGroup.IsCompositeBuildMode ? null : inputModules.First();
            CopiedCorHeaderNode corHeaderNode = new CopiedCorHeaderNode(singleModule);
            // TODO: proper support for multiple input files
            DebugDirectoryNode debugDirectoryNode = new DebugDirectoryNode(singleModule, _outputFile, _generatePdbFile, _generatePerfMapFile, _perfMapFormatVersion);

            // Produce a ResourceData where the IBC PROFILE_DATA entry has been filtered out
            // TODO: proper support for multiple input files
            ResourceData win32Resources = new ResourceData(inputModules.First(), (object type, object name, ushort language) =>
            {
                if (!(type is string) || !(name is string))
                    return true;
                if (language != 0)
                    return true;

                string typeString = (string)type;
                string nameString = (string)name;

                if ((typeString == "IBC") && (nameString == "PROFILE_DATA"))
                    return false;

                return true;
            });

            ReadyToRunFlags flags = ReadyToRunFlags.READYTORUN_FLAG_NonSharedPInvokeStubs;
            if (inputModules.All(module => module.IsPlatformNeutral || module.PEReader.IsReadyToRunPlatformNeutralSource()))
            {
                flags |= ReadyToRunFlags.READYTORUN_FLAG_PlatformNeutralSource;
            }
            bool automaticTypeValidation = _nodeFactoryOptimizationFlags.TypeValidation == TypeValidationRule.Automatic || _nodeFactoryOptimizationFlags.TypeValidation == TypeValidationRule.AutomaticWithLogging;
            if (_nodeFactoryOptimizationFlags.TypeValidation == TypeValidationRule.SkipTypeValidation)
            {
                flags |= ReadyToRunFlags.READYTORUN_FLAG_SkipTypeValidation;
            }
            if (_verifyGCModeTransitions)
            {
                flags |= ReadyToRunFlags.READYTORUN_FLAG_VerifyGCModeTransitions;
            }
            if (_r2rContext.TargetIsSingleThreaded)
            {
                flags |= ReadyToRunFlags.READYTORUN_FLAG_SingleThreaded;
            }
            flags |= _compilationGroup.GetReadyToRunFlags();

            NodeFactory factory = new NodeFactory(
                _context,
                (ReadyToRunCompilationModuleGroupBase)_compilationGroup,
                _profileData,
                _nameMangler,
                corHeaderNode,
                debugDirectoryNode,
                win32Resources,
                flags,
                _nodeFactoryOptimizationFlags,
                _format,
                _imageBase,
                automaticTypeValidation ? singleModule : null,
                genericCycleDepthCutoff: _genericCycleDetectionDepthCutoff,
                genericCycleBreadthCutoff: _genericCycleDetectionBreadthCutoff
                );

            factory.CompositeImageSettings = _compositeImageSettings;

            IComparer<DependencyNodeCore<NodeFactory>> comparer = new SortableDependencyNode.ObjectNodeComparer(CompilerComparer.Instance);
            DependencyAnalyzerBase<NodeFactory> graph = CreateDependencyGraph(factory, comparer);

            List<CorJitFlag> corJitFlags = new List<CorJitFlag>();
            if (!_nodeFactoryOptimizationFlags.StripDebugInfo)
            {
                corJitFlags.Add(CorJitFlag.CORJIT_FLAG_DEBUG_INFO);
            }

            if (_hotColdSplitting)
            {
                corJitFlags.Add(CorJitFlag.CORJIT_FLAG_PROCSPLIT);
            }

            if (_verifyGCModeTransitions)
            {
                corJitFlags.Add(CorJitFlag.CORJIT_FLAG_VERIFY_GC_MODE_TRANSITIONS);
            }

            switch (_optimizationMode)
            {
                case OptimizationMode.None:
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_DEBUG_CODE);
                    break;

                case OptimizationMode.PreferSize:
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_SIZE_OPT);
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_PGO_OPT);
                    break;

                case OptimizationMode.PreferSpeed:
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_SPEED_OPT);
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_PGO_OPT);
                    break;

                default:
                    // Not setting a flag results in BLENDED_CODE.
                    corJitFlags.Add(CorJitFlag.CORJIT_FLAG_PGO_OPT);
                    break;
            }

            // Always allow frozen allocators for R2R (NativeAOT is able to preinitialize objects on
            // frozen segments without JIT's help)
            corJitFlags.Add(CorJitFlag.CORJIT_FLAG_FROZEN_ALLOC_ALLOWED);

            if (!_isJitInitialized)
            {
                JitConfigProvider.Initialize(_context.Target, corJitFlags, _ryujitOptions, _jitPath);
                _isJitInitialized = true;
            }

            List<ICompilationRootProvider> compilationRoots = new(_compilationRoots);
            if (_r2rContext.BubbleIncludesCoreModule)
            {
                compilationRoots.Add(new ReadyToRunJitHelperRootProvider(_r2rContext));
            }

            bool deferredWasmCalls = false;
            if (_enableDeferredWasmCalls &&
                _context.Target.IsWasm && _optimizationMode != OptimizationMode.None)
            {
                foreach (EcmaModule compilationModule in inputModules)
                {
                    if (compilationModule == _r2rContext.SystemModule)
                    {
                        deferredWasmCalls = true;
                        break;
                    }
                }
            }

            factory.DeferredImportPlacement = deferredWasmCalls ? new List<Import>() : null;
            return new ReadyToRunCodegenCompilation(
                graph,
                factory,
                compilationRoots,
                _ilProvider,
                _logger,
                new DependencyAnalysis.ReadyToRun.DevirtualizationManager(_compilationGroup),
                _inputFiles,
                _compositeRootPath,
                _instructionSetSupport,
                resilient: _resilient,
                generateMapFile: _generateMapFile,
                generateMapCsvFile: _generateMapCsvFile,
                generatePdbFile: _generatePdbFile,
                printReproInstructions: _printReproInstructions,
                pdbPath: _pdbPath,
                generatePerfMapFile: _generatePerfMapFile,
                perfMapPath: _perfMapPath,
                perfMapFormatVersion: _perfMapFormatVersion,
                generateProfileFile: _generateProfileFile,
                _parallelism,
                _profileData,
                _r2rMethodLayoutAlgorithm,
                _r2rFileLayoutAlgorithm,
                _customPESectionAlignment,
                _verifyTypeAndFieldLayout,
                _format,
                _wasmDebugInfo,
                deferredWasmCalls,
                _webcilComponentBundlePath,
                _webcilSharedMemory);
        }
    }
}
