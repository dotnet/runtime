// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using Internal.Text;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using Internal.TypeSystem.Interop;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// Options for <see cref="PortableCallHelpersGenerator"/>, mirroring the command line.
    /// </summary>
    public sealed class PortableCallHelpersGeneratorOptions
    {
        public string OutputDirectory { get; init; }
        /// <summary>
        /// The statically linked P/Invoke targets, as <c>--directpinvoke</c> entries and
        /// <c>--directpinvokelist</c> files. See <see cref="DirectPInvokeSet"/>.
        /// </summary>
        public IReadOnlyList<string> PInvokeModules { get; init; } = [];
        public IReadOnlyList<string> PInvokeModuleLists { get; init; } = [];
        public string TargetOS { get; init; }

        /// <summary>The WASI application's runtime config path, empty for an empty table or null to omit it.</summary>
        public string WasiRuntimeConfigPath { get; init; }

        /// <summary>The WASI composite's staging buffer capacity, or zero to omit it.</summary>
        public int WasiR2RImageSize { get; init; }
    }

    /// <summary>
    /// Generates the interop helpers the wasm interpreter needs as a single relocatable WebAssembly object,
    /// including the imports for P/Invokes marked with WasmImportLinkage.
    /// </summary>
    /// <remarks>
    /// This runs inside crossgen2 because the files it writes encode the wasm ABI - struct sizes,
    /// alignment, and how each type is passed - which cannot be derived from metadata alone. Doing
    /// it here means there is exactly one implementation of the lowering (<see cref="WasmLowering"/>,
    /// shared with compiled code) rather than a second one in a build task that would be free to
    /// drift from it.
    ///
    /// Usage:
    ///   crossgen2 --generate-portable-callhelpers &lt;dir&gt; --targetos &lt;browser|wasi&gt; --targetarch wasm \
    ///             --directpinvoke &lt;module[!entrypoint]&gt;... &lt;assembly&gt;...
    /// </remarks>
    public static class PortableCallHelpersGenerator
    {
        public const string CallHelpersObjectFileName = "callhelpers.o";

        private const string CompilationUnitPrefix = "callhelpers";

        public static int Run(ReadyToRunCompilerContext context, PortableCallHelpersGeneratorOptions options, Logger logger)
        {
            var log = new InteropLogger(logger);

            try
            {
                // An empty directory would quietly write the files next to whatever the current
                // directory happens to be, so name it as the error it is.
                if (string.IsNullOrEmpty(options.OutputDirectory))
                    throw new LogAsErrorException("--generate-portable-callhelpers needs a directory to write to.");

                // The scan reads platform attributes against this name, and an empty one matches
                // nothing, which would silently drop every method guarded by SupportedOSPlatform.
                if (string.IsNullOrEmpty(options.TargetOS))
                    throw new LogAsErrorException("--generate-portable-callhelpers needs a target OS to match platform attributes against.");

                Generate(context, options, log, logger);
                return 0;
            }
            catch (LogAsErrorException ex)
            {
                logger.LogMessage($"crossgen2 : error : {ex.Message}");
                return 1;
            }
        }

        private static void Generate(ReadyToRunCompilerContext context, PortableCallHelpersGeneratorOptions options, InteropLogger log, Logger logger)
        {
            ReadyToRunCompilationModuleGroupBase compilationGroup = ConfigureCompilationGroup(context);

            var collector = new PInvokeCollector(log, options.TargetOS);
            var internalCallCollector = new InternalCallSignatureCollector(log);

            List<PInvokeInfo> pinvokes = [];
            List<PInvokeCallback> callbacks = [];
            Dictionary<string, WasmSignature> signatures = [];

            foreach (string simpleName in context.InputFilePaths.Keys)
            {
                EcmaModule module = context.GetModuleForSimpleName(simpleName);

                // Only System.Private.CoreLib is scanned for InternalCall methods: all the ones that
                // are used are defined there, scanning everything is expensive, and doing so can hit
                // failures on assemblies that are not tested for it.
                bool scanInternalCalls = module == context.SystemModule;

                log.Verbose($"Scanning {simpleName} for pinvokes{(scanInternalCalls ? " and InternalCall methods" : "")}");

                int pinvokesFromOtherModules = pinvokes.Count;

                foreach (MetadataType type in module.GetAllTypes())
                {
                    if (type is not EcmaType ecmaType)
                        continue;

                    collector.CollectPInvokes(pinvokes, callbacks, signatures, ecmaType);

                    if (scanInternalCalls)
                        internalCallCollector.ScanType(ecmaType);
                }

                // WASM-TODO: The helpers describe every P/Invoke with the signature the type system
                // reports, which is what native sees only when the module disables runtime
                // marshalling. Make this check per-P/Invoke and marshalling-aware (see
                // Marshaller.IsMarshallingRequired), then raise it to a warning. It stays a message
                // while it names whole framework assemblies, which ship prebuilt and would fail
                // builds nobody can fix. Tracked by https://github.com/dotnet/runtime/issues/133190.
                if (pinvokes.Count != pinvokesFromOtherModules && MarshalHelpers.IsRuntimeMarshallingEnabled(module))
                {
                    log.InfoHigh("WASM0065",
                        $"'{simpleName}' declares P/Invokes without [assembly: DisableRuntimeMarshalling]; the generated helpers assume its signatures cross to native unmarshalled.");
                }
            }

            var generator = new PInvokeTableGenerator(log);

            foreach (PInvokeInfo entry in internalCallCollector.Entrypoints)
                pinvokes.Add(entry);

            PInvokeTableModel pinvokeTable = generator.BuildPInvokeTable(context.Target, context.SystemModule,
                options.PInvokeModules, pinvokes, options.PInvokeModuleLists);
            PInvokeTableGenerator.PrepareCallbacks(callbacks);

            NodeFactory factory = CreateWasmObjectFactory(context, compilationGroup);
            WriteObjectIfDifferent(Path.Combine(options.OutputDirectory, CallHelpersObjectFileName), log,
                s => WasmCallHelpersObject.Emit(s, factory, pinvokes, pinvokeTable, callbacks, signatures.Values,
                    internalCallCollector.Signatures.Values, options, log, logger));
        }

        private static NodeFactory CreateWasmObjectFactory(ReadyToRunCompilerContext context,
            ReadyToRunCompilationModuleGroupBase compilationGroup)
            => new NodeFactory(context, compilationGroup, profileDataManager: null,
                new NativeAotNameMangler { CompilationUnitPrefix = new Utf8String(CompilationUnitPrefix) },
                corHeaderNode: null, debugDirectoryNode: null,
                win32Resources: new Win32Resources.ResourceData((EcmaModule)context.SystemModule, static (_, _, _) => false),
                flags: default, new NodeFactoryOptimizationFlags(),
                format: default, imageBase: 0, associatedModule: null,
                genericCycleDepthCutoff: -1, genericCycleBreadthCutoff: -1);

        /// <summary>
        /// Writes a generated object to <paramref name="path"/> only when it differs from what is
        /// already there, so that an unchanged file keeps its timestamp and does not retrigger the
        /// native link that consumes it.
        /// </summary>
        private static void WriteObjectIfDifferent(string path, InteropLogger log, Action<Stream> emit)
        {
            using var buffer = new MemoryStream();
            emit(buffer);
            ReadOnlySpan<byte> content = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
            if (File.Exists(path) && content.SequenceEqual(File.ReadAllBytes(path)))
            {
                log.Verbose($"{path} is unchanged.");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllBytes(path, content);
            log.Verbose($"Generated {path}.");
        }

        /// <summary>
        /// The ReadyToRun field layout algorithm asks the compilation group whether a derived type
        /// needs its base offset aligned, so a context without a group throws before computing any
        /// layout.
        /// </summary>
        /// <remarks>
        /// Every input goes into a single version bubble. The alignment the group would otherwise
        /// introduce exists to keep offsets baked into precompiled code valid across a version
        /// boundary, and there is no precompiled code here: the interpreter loads these assemblies
        /// and computes their layout itself. One bubble is what reports that layout.
        /// </remarks>
        private static ReadyToRunCompilationModuleGroupBase ConfigureCompilationGroup(ReadyToRunCompilerContext context)
        {
            List<EcmaModule> modules = new(context.InputFilePaths.Count);
            foreach (string simpleName in context.InputFilePaths.Keys)
                modules.Add(context.GetModuleForSimpleName(simpleName));

            var group = new ReadyToRunSingleAssemblyCompilationModuleGroup(new ReadyToRunCompilationModuleGroupConfig
            {
                Context = context,
                // "Many inputs, one output unit" is what composite mode means, and it is what makes
                // the group treat every input as a single compilation unit. Without it the group
                // asserts on a compilation set larger than one assembly.
                IsCompositeBuildMode = true,
                IsInputBubble = true,
                CompilationModuleSet = modules,
                VersionBubbleModuleSet = modules,
                CrossModuleInlineable = [],
                InstructionSetSupport = context.InstructionSetSupport,
            });
            context.SetCompilationGroup(group);
            return group;
        }
    }
}
