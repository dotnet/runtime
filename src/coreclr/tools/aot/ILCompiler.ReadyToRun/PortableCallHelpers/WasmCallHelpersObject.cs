// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.ObjectWriter;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.IL;
using Internal.JitInterface;
using Internal.Text;
using Internal.TypeSystem;

using WasmInterpreterToCompiledCodeThunkNode = ILCompiler.DependencyAnalysis.ReadyToRun.WasmInterpreterToCompiledCodeThunkNode;
using WasmThunkArgLayout = ILCompiler.DependencyAnalysis.ReadyToRun.WasmThunkArgLayout;
using WasmThunkConstants = ILCompiler.DependencyAnalysis.ReadyToRun.WasmThunkConstants;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// Writes the call helpers as a single relocatable WebAssembly object, <c>callhelpers.o</c>, that
    /// defines the symbols and data layouts the runtime declares in <c>callhelpers.hpp</c>, so that a
    /// relink can link it directly.
    /// </summary>
    internal static class WasmCallHelpersObject
    {
        // Symbols the runtime declares with C++ linkage.
        private const string PInvokeOverrideSymbol = "_Z28callhelpers_pinvoke_overridePKcS0_";
        private const string RuntimeHelperResolverSymbol = "_Z30ResolveRuntimeHelperEntrypointPKc";

        private const string PortableCallHelperThunksSymbol = "g_portableCallHelperThunks";
        private const string ReverseThunksSymbol = "g_ReverseThunks";

        private const int UninitializedR2RCode = -1;

        /// <summary>
        /// Writes the WasmImportLinkage import table, the P/Invoke and QCall resolvers, the
        /// native-to-interpreter callbacks and the interpreter-to-native thunks as a single object.
        /// </summary>
        /// <remarks>
        /// <paramref name="callbacks"/> must have gone through <see cref="PInvokeTableGenerator.PrepareCallbacks"/>,
        /// which validates them, sorts them and assigns their symbols. <paramref name="nativeSignatures"/> are the
        /// native signatures, and <paramref name="managedSignatures"/> the portable entry point
        /// signatures of the methods the runtime implements natively.
        /// </remarks>
        public static void Emit(Stream output, NodeFactory factory,
            List<PInvokeInfo> pinvokes, PInvokeTableModel model, List<PInvokeCallback> callbacks,
            IEnumerable<WasmSignature> nativeSignatures, IEnumerable<WasmSignature> managedSignatures,
            PortableCallHelpersGeneratorOptions options, InteropLogger log, Logger logger)
        {
            var builder = new Builder(factory);
            var strings = new StringPoolNode("__callhelpers_strings");

            WasmImportTableGenerator.AddImportTable(builder.Root, factory, pinvokes, log);
            AddPInvokeResolvers(builder, factory, strings, model);
            AddReverseThunks(builder, factory, strings, callbacks);
            AddInterpToNativeThunks(builder, factory, strings, nativeSignatures, managedSignatures);
            if (options.WasiRuntimeConfigPath is not null)
                AddWasiRuntimeConfig(builder, options.WasiRuntimeConfigPath);
            if (options.WasiR2RImageSize > 0)
            {
                builder.Root(new WasiR2RImageBufferNode(options.WasiR2RImageSize));
                builder.Root(new WasiR2RImageCapacityNode(factory, options.WasiR2RImageSize));
            }
            builder.Write(output, logger);
        }

        private static void AddWasiRuntimeConfig(Builder builder, string path)
        {
            Dictionary<string, string> properties;
            try
            {
                properties = path.Length == 0 ? [] : RuntimeConfigProperties.ReadFile(path,
                    "RUNTIME_IDENTIFIER",
                    "APP_CONTEXT_BASE_DIRECTORY",
                    "TRUSTED_PLATFORM_ASSEMBLIES",
                    "APP_PATHS",
                    "HOST_RUNTIME_CONTRACT");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new LogAsErrorException($"Could not read runtime configuration '{path}': {ex.Message}");
            }

            string[] keys = new string[properties.Count];
            properties.Keys.CopyTo(keys, 0);
            Array.Sort(keys, StringComparer.Ordinal);

            var strings = new StringPoolNode("__runtimeconfig_strings");
            int[] keyOffsets = new int[keys.Length];
            int[] valueOffsets = new int[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                keyOffsets[i] = strings.Add(keys[i]);
                valueOffsets[i] = strings.Add(properties[keys[i]]);
            }

            builder.Root(new StringPointerArrayNode("g_runtimeconfig_keys", strings, keyOffsets));
            builder.Root(new StringPointerArrayNode("g_runtimeconfig_values", strings, valueOffsets));
            builder.Root(CountNode("g_runtimeconfig_property_count", keys.Length));
        }

        /// <summary>Adds the P/Invoke and QCall resolvers for the tables in <paramref name="model"/>.</summary>
        private static void AddPInvokeResolvers(Builder builder, NodeFactory factory, StringPoolNode strings, PInvokeTableModel model)
        {
            PInvokeModulesNode modules = null;
            if (model.Modules.Count != 0)
            {
                var moduleEntries = new List<(int Name, DataTableNode Entries, int Count)>();
                foreach ((string module, List<NativeTableEntry> entries) in model.Modules)
                    moduleEntries.Add((strings.Add(module), EntryTable(factory, strings, "__callhelpers_pinvoke_" + moduleEntries.Count, entries), entries.Count));

                modules = new PInvokeModulesNode("__callhelpers_pinvoke_tables", strings, moduleEntries);
            }

            DataTableNode qcalls = model.QCalls.Count != 0 ? EntryTable(factory, strings, "__callhelpers_qcalls", model.QCalls) : null;

            builder.Root(new PInvokeResolverFunctionNode(factory, modules, model.Modules.Count));
            builder.Root(new QCallResolverFunctionNode(factory, qcalls, model.QCalls.Count));
        }

        /// <summary>Adds <c>g_portableCallHelperThunks</c> and the thunks it lists.</summary>
        private static void AddInterpToNativeThunks(Builder builder, NodeFactory factory, StringPoolNode strings,
            IEnumerable<WasmSignature> nativeSignatures, IEnumerable<WasmSignature> managedSignatures)
        {
            // These are the same thunks the R2R images register. A portable entry point signature is keyed
            // the same way in both, and the runtime takes whichever it finds first, so both must be the
            // same code.
            var entries = new List<(string Key, ISymbolNode Thunk)>();
            foreach (WasmSignature signature in managedSignatures.Concat(nativeSignatures))
            {
                WasmInterpreterToCompiledCodeThunkNode thunk = factory.WasmInterpreterToCompiledCodeThunk(signature);
                entries.Add((thunk.LookupString, thunk));
            }

            // StringToPortableSigThunk { const char* key; void* value; }
            entries.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
            var tableEntries = new List<(int Key, ISymbolNode Target)>(entries.Count);
            foreach ((string key, ISymbolNode thunk) in entries)
                tableEntries.Add((strings.Add(key), thunk));

            builder.Root(new DataTableNode(PortableCallHelperThunksSymbol, strings, tableEntries));
            builder.Root(CountNode(PortableCallHelperThunksSymbol + "Count", entries.Count));
        }

        /// <summary>Adds the native-to-interpreter wrappers and the <c>g_ReverseThunks</c> table that lists them.</summary>
        private static void AddReverseThunks(Builder builder, NodeFactory factory, StringPoolNode strings, List<PInvokeCallback> callbacks)
        {
            var entries = new List<(uint Hash, int Key, ReverseThunkStateNode State, FunctionNode Thunk)>(callbacks.Count);
            foreach (PInvokeCallback cb in callbacks)
            {
                Debug.Assert(cb.EntrySymbol is not null);

                // The native signature, laid out the way the interpreter reads its arguments.
                WasmSignature signature = WasmLowering.GetSignature(cb.Method);
                Debug.Assert(cb.Method.IsUnmanagedCallersOnly && WasmThunkArgLayout.IsUnmanagedSignature(signature));

                var state = new ReverseThunkStateNode("__callhelpers_reverse_state_" + cb.EntrySymbol, cb.IsExport);
                var thunk = new ReverseThunkFunctionNode(factory, strings, cb, signature, state);
                builder.Root(thunk);
                if (cb.IsExport)
                    builder.Root(new ReverseThunkExportFunctionNode(factory, cb.EntryPoint, thunk));

                entries.Add((PInvokeTableGenerator.HashString(cb.Key), strings.Add(cb.Key), state, thunk));
            }

            // ReverseThunkMapEntry { ULONG key; const char* name; { MethodDesc** Target; void* EntryPoint; } }
            builder.Root(new ReverseThunksTableNode(ReverseThunksSymbol, strings, entries));
            builder.Root(CountNode(ReverseThunksSymbol + "Count", entries.Count));
        }

        private static DataTableNode EntryTable(NodeFactory factory, StringPoolNode strings, string name, List<NativeTableEntry> entries)
        {
            // Entry { const char* name; const void* method; }
            var resolved = new List<(int Key, ISymbolNode Target)>(entries.Count);
            foreach (NativeTableEntry entry in entries)
            {
                resolved.Add((strings.Add(entry.Name), FunctionNode.ExternFunction(factory, entry.Symbol, entry.Type)));
            }
            return new DataTableNode(name, strings, resolved);
        }

        private static CountDataNode CountNode(string name, int count)
            => new CountDataNode(name, count);

        private static WasmExpr[] StringAddress(WasmPointerType ptr, StringPoolNode strings, int offset)
            => [ptr.ConstAddress(strings), ptr.Const(offset), ptr.Add];

        /// <summary>The roots of the object, and the dependency graph and object writer that produce it.</summary>
        private sealed class Builder
        {
            private readonly NodeFactory _factory;
            private readonly List<DependencyNodeCore<NodeFactory>> _roots = [];

            public Builder(NodeFactory factory) => _factory = factory;

            public void Root(DependencyNodeCore<NodeFactory> node) => _roots.Add(node);

            public void Write(Stream output, Logger logger)
            {
                var graph = new DependencyAnalyzer<NoLogStrategy<NodeFactory>, NodeFactory>(_factory,
                    new SortableDependencyNode.ObjectNodeComparer(CompilerComparer.Instance));
                foreach (DependencyNodeCore<NodeFactory> root in _roots)
                    graph.AddRoot(root, "Wasm call helper");
                graph.ComputeMarkedNodes();
                _factory.SetMarkingComplete();

                var writer = new WasmRelocatableObjectWriter(_factory, ObjectWritingOptions.None,
                    ((ReadyToRunCompilerContext)_factory.TypeSystemContext).InstructionSetSupport);
                writer.EmitObject(output, graph.MarkedNodeList, dumper: null, logger);
            }
        }

        /// <summary>A wasm function defined by the call helper object.</summary>
        private abstract class FunctionNode : AssemblyStubNode, INodeWithTypeSignature, ISortableSymbolNode
        {
            private readonly string _name;
            private readonly MethodSignature _signature;

            protected FunctionNode(NodeFactory factory, string name, WasmFuncType type)
            {
                _name = name;
                FuncType = type;
                _signature = RaiseSignature(factory.TypeSystemContext, type);
            }

            public WasmFuncType FuncType { get; }

            public static WasmPointerType PointerType(NodeFactory factory) => new WasmPointerType(factory.Target);

            public static ISymbolNode StackPointer(NodeFactory factory)
                => factory.GetWellKnownWasmGlobalSymbol(new Utf8String(WasmWellKnownGlobalSymbolNode.StackPointerName));

            public static WasmFuncType Type(WasmValueType[] parameters, WasmValueType[] results)
                => new WasmFuncType(new WasmResultType(parameters), new WasmResultType(results));

            /// <summary>A function that takes <paramref name="parameterCount"/> pointers and returns a pointer.</summary>
            public static WasmFuncType PointerFunctionType(NodeFactory factory, int parameterCount)
            {
                WasmValueType p = PointerType(factory).ValueType;
                return Type(Enumerable.Repeat(p, parameterCount).ToArray(), [p]);
            }

            /// <summary>An unmanaged function defined outside this object, imported by its linker symbol.</summary>
            /// <remarks>
            /// Several table entries can resolve to the same symbol; an import is declared once, with the
            /// type it was first requested with.
            /// </remarks>
            public static ExternFunctionSymbolNode ExternFunction(NodeFactory factory, string name, WasmFuncType type)
                => factory.ExternFunctionSymbol(new Utf8String(name), RaiseSignature(factory.TypeSystemContext, type));

            /// <summary><c>int strcmp(const char*, const char*)</c>.</summary>
            protected static ExternFunctionSymbolNode Strcmp(NodeFactory factory, WasmPointerType ptr)
                => ExternFunction(factory, "strcmp", Type([ptr.ValueType, ptr.ValueType], [WasmValueType.I32]));

            /// <summary>A static, unmanaged signature that lowers to exactly <paramref name="type"/>.</summary>
            private static MethodSignature RaiseSignature(TypeSystemContext context, WasmFuncType type)
            {
                TypeDesc[] parameters = new TypeDesc[type.Params.Types.Length];
                for (int i = 0; i < parameters.Length; i++)
                    parameters[i] = Raise(context, type.Params.Types[i]);
                TypeDesc returnType = type.Returns.Types.Length == 0
                    ? context.GetWellKnownType(WellKnownType.Void)
                    : Raise(context, type.Returns.Types[0]);
                return new MethodSignature(MethodSignatureFlags.Static, 0, returnType, parameters);
            }

            private static TypeDesc Raise(TypeSystemContext context, WasmValueType type) => context.GetWellKnownType(type switch
            {
                WasmValueType.I32 => WellKnownType.Int32,
                WasmValueType.I64 => WellKnownType.Int64,
                WasmValueType.F32 => WellKnownType.Single,
                WasmValueType.F64 => WellKnownType.Double,
                _ => throw new NotSupportedException(type.ToString()),
            });

            MethodSignature INodeWithTypeSignature.Signature => _signature;
            bool INodeWithTypeSignature.IsUnmanagedCallersOnly => true;
            bool INodeWithTypeSignature.IsAsyncCall => false;
            bool INodeWithTypeSignature.HasGenericContextArg => false;

            public abstract override int ClassCode { get; }
            public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            protected override string GetName(NodeFactory factory) => _name;
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((FunctionNode)other)._name);

            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.X64.X64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.X86.X86Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.ARM.ARMEmitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.ARM64.ARM64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.LoongArch64.LoongArch64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.RiscV64.RiscV64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        }

        /// <summary><c>callhelpers_pinvoke_override</c>: finds a library's entry table, then the entry point in it.</summary>
        private sealed class PInvokeResolverFunctionNode : FunctionNode
        {
            private const int PInvokeName = 0, EntryPoint = 1, CurrentTable = 2, TablesLeft = 3;
            private readonly PInvokeModulesNode _modules;
            private readonly int _moduleCount;

            public PInvokeResolverFunctionNode(NodeFactory factory, PInvokeModulesNode modules, int moduleCount)
                : base(factory, PInvokeOverrideSymbol, PointerFunctionType(factory, 2))
            {
                _modules = modules;
                _moduleCount = moduleCount;
            }

            public override int ClassCode => 1528410281;

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
            {
                WasmPointerType ptr = PointerType(factory);
                if (_modules is null)
                {
                    instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, [ptr.Const(0)]);
                    return;
                }

                // PInvokeTable { const char* LibraryName; const Entry* Entries; size_t EntryCount; }
                ulong entriesOffset = (ulong)ptr.Size;
                ulong entryCountOffset = (ulong)ptr.Size * 2;
                int recordSize = ptr.Size * 3;
                ExternFunctionSymbolNode strcmp = Strcmp(factory, ptr);

                instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, [ptr.ValueType, WasmValueType.I32],
                [
                    ptr.ConstAddress(_modules), Local.Set(CurrentTable),
                    I32.Const(_moduleCount), Local.Set(TablesLeft),
                    Block.Begin(WasmBlockType.Empty),
                    Block.Loop(WasmBlockType.Empty),
                    Local.Get(TablesLeft), I32.Eqz, Linked.BrIf(1),
                    Local.Get(PInvokeName), Local.Get(CurrentTable), ptr.Load(0), ControlFlow.Call(strcmp), I32.Eqz,
                    Block.If(WasmBlockType.Empty),
                    Local.Get(EntryPoint), Local.Get(CurrentTable), ptr.Load(entriesOffset), Local.Get(CurrentTable), ptr.Load(entryCountOffset), ControlFlow.Call(factory.WasmCallHelperEntryLookup), Linked.Return,
                    Block.End,
                    Local.Get(CurrentTable), ptr.Const(recordSize), ptr.Add, Local.Set(CurrentTable),
                    Local.Get(TablesLeft), I32.Const(1), I32.Sub, Local.Set(TablesLeft),
                    Linked.Br(0),
                    Block.End,
                    Block.End,
                    ptr.Const(0),
                ]);
            }
        }

        /// <summary><c>ResolveRuntimeHelperEntrypoint</c>: looks up a QCall entry point.</summary>
        private sealed class QCallResolverFunctionNode : FunctionNode
        {
            private readonly DataTableNode _qcalls;
            private readonly int _qcallCount;

            public QCallResolverFunctionNode(NodeFactory factory, DataTableNode qcalls, int qcallCount)
                : base(factory, RuntimeHelperResolverSymbol, PointerFunctionType(factory, 1))
            {
                _qcalls = qcalls;
                _qcallCount = qcallCount;
            }

            public override int ClassCode => 1528410282;

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
            {
                WasmPointerType ptr = PointerType(factory);
                instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, _qcalls is null
                    ? [ptr.Const(0)]
                    : [Local.Get(0), ptr.ConstAddress(_qcalls), ptr.Const(_qcallCount), ControlFlow.Call(factory.WasmCallHelperEntryLookup)]);
            }
        }

        /// <summary>A <c>Call_*</c> wrapper: a native entry point that runs an [UnmanagedCallersOnly] method.</summary>
        private sealed class ReverseThunkFunctionNode : FunctionNode
        {
            private const int MethodDescOffset = 0;

            private readonly StringPoolNode _strings;
            private readonly bool _isExport;
            private readonly ReverseThunkStateNode _state;
            private readonly WasmThunkArgLayout _layout;
            private readonly int _typeName;
            private readonly int _methodName;

            public ReverseThunkFunctionNode(NodeFactory factory, StringPoolNode strings, PInvokeCallback cb, WasmSignature signature,
                ReverseThunkStateNode state)
                : base(factory, "__callhelpers_reverse_Call_" + cb.EntrySymbol, signature.FuncType)
            {
                _strings = strings;
                _isExport = cb.IsExport;
                _state = state;

                // The same layout and spill the R2R-to-interpreter thunks use, without their TransitionBlock.
                _layout = new WasmThunkArgLayout(signature, factory.TypeSystemContext);
                _typeName = strings.Add($"{cb.TypeFullName}, {cb.AssemblyName}");
                _methodName = strings.Add(cb.MethodName);
            }

            public override int ClassCode => 1528410283;

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
            {
                WasmPointerType ptr = PointerType(factory);
                ulong r2rCodeOffset = (ulong)ptr.Size;
                int parameterCount = FuncType.Params.Types.Length;
                int savedSp = parameterCount, nativeCode = savedSp + 1, r2r = nativeCode + 1;
                bool hasResult = FuncType.Returns.Types.Length > 0;
                WasmValueType resultType = hasResult ? FuncType.Returns.Types[0] : default;

                // The arguments go to ExecuteInterpretedMethodFromUnmanaged on the shadow stack, followed
                // by the buffer the result comes back in.
                int argsSize = _layout.SizeOfFrameArgumentArray;
                int resultOffset = AlignmentHelper.AlignUp(argsSize, WasmThunkConstants.StackAlignment);
                int resultSize = hasResult ? WasmThunkArgLayout.ReturnBufferSize(resultType) : 0;
                int frameSize = AlignmentHelper.AlignUp(resultOffset + resultSize, WasmThunkConstants.StackAlignment);
                ISymbolNode sp = StackPointer(factory);

                // A recompiled callback is called through the table with this wrapper's own type.
                WasmTypeNode ownType = factory.WasmTypeNode(this);
                WasmValueType p = ptr.ValueType;
                ExternFunctionSymbolNode lookup = ExternFunction(factory, "LookupUnmanagedCallersOnlyMethodByName", Type([p, p, p], []));
                ExternFunctionSymbolNode execute = ExternFunction(factory, "ExecuteInterpretedMethodFromUnmanaged", Type([p, p, p, p, p], [p]));

                List<WasmExpr> body = [];

                // Lazy lookup of the MethodDesc, for the function export scenario.
                body.AddRange([ptr.ConstAddress(_state), ptr.Load(MethodDescOffset), ptr.Eqz, Block.If(WasmBlockType.Empty)]);
                body.AddRange(StringAddress(ptr, _strings, _typeName));
                body.AddRange(StringAddress(ptr, _strings, _methodName));
                body.AddRange([ptr.ConstAddress(_state), ControlFlow.Call(lookup), Block.End]);

                if (_isExport)
                {
                    ExternFunctionSymbolNode getR2RCode = ExternFunction(factory, "GetR2RNativeCodeForUnmanagedCallersOnly", Type([p], [p]));

                    // Prefer the R2R native entrypoint when the callback was compiled; resolve it once.
                    body.AddRange([ptr.ConstAddress(_state), ptr.Load(r2rCodeOffset), Local.Tee(r2r), ptr.Const(UninitializedR2RCode), ptr.Eq, Block.If(WasmBlockType.Empty)]);
                    body.AddRange([ptr.ConstAddress(_state), ptr.Load(MethodDescOffset), ControlFlow.Call(getR2RCode), Local.Set(r2r)]);
                    body.AddRange([ptr.ConstAddress(_state), Local.Get(r2r), ptr.Store(r2rCodeOffset), Block.End]);
                    body.Add(Local.Get(r2r));
                    body.AddRange(ptr.IsNotNull);
                    body.Add(Block.If(WasmBlockType.Empty));
                    AddForwardedCall(body, ownType, Local.Get(r2r));
                    body.AddRange([Linked.Return, Block.End]);
                }

                body.AddRange([Linked.GlobalGet(sp), Local.Tee(savedSp), ptr.Const(frameSize), ptr.Sub, Linked.GlobalSet(sp)]);
                int? retBufParam = _layout.EmitArgumentSpill(body, () => Linked.GlobalGet(sp), -_layout.TransitionBlock.SizeOfTransitionBlock);
                if (hasResult)
                    _layout.EmitZeroReturnBuffer(body, () => Linked.GlobalGet(sp), resultOffset, resultSize);

                body.AddRange([ptr.ConstAddress(_state), ptr.Load(MethodDescOffset)]);
                body.AddRange(argsSize > 0 ? [Linked.GlobalGet(sp), ptr.Const(argsSize)] : [ptr.Const(0), ptr.Const(0)]);
                if (retBufParam is int retBuf)
                    body.Add(Local.Get(retBuf));
                else if (hasResult)
                    body.AddRange([Linked.GlobalGet(sp), ptr.Const(resultOffset), ptr.Add]);
                else
                    body.Add(ptr.Const(0));
                body.AddRange([ptr.ConstTableIndex(this), ControlFlow.Call(execute), Local.Tee(nativeCode)]);

                // The method switched to native code since this wrapper was handed out: call that instead.
                body.AddRange(ptr.IsNotNull);
                body.Add(Block.If(WasmBlockType.Empty));
                if (_isExport)
                    body.AddRange([ptr.ConstAddress(_state), Local.Get(nativeCode), ptr.Store(r2rCodeOffset)]);
                body.AddRange([Local.Get(savedSp), Linked.GlobalSet(sp)]);
                AddForwardedCall(body, ownType, Local.Get(nativeCode));
                body.AddRange([Linked.Return, Block.End]);

                if (hasResult)
                    body.AddRange([Linked.GlobalGet(sp), Memory.Load(resultType, (ulong)resultOffset)]);
                body.AddRange([Local.Get(savedSp), Linked.GlobalSet(sp)]);

                WasmValueType[] locals = Enumerable.Repeat(ptr.ValueType, _isExport ? 3 : 2).ToArray();
                instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, locals, body.ToArray());
            }

            private void AddForwardedCall(List<WasmExpr> body, WasmTypeNode type, WasmExpr target)
            {
                for (int i = 0; i < FuncType.Params.Types.Length; i++)
                    body.Add(Local.Get(i));
                body.AddRange([target, ControlFlow.CallIndirect(type, 0)]);
            }
        }

        /// <summary>The named export of an exported [UnmanagedCallersOnly] method, which calls its <c>Call_*</c> wrapper.</summary>
        private sealed class ReverseThunkExportFunctionNode : FunctionNode
        {
            private readonly ReverseThunkFunctionNode _thunk;

            public ReverseThunkExportFunctionNode(NodeFactory factory, string name, ReverseThunkFunctionNode thunk)
                : base(factory, name, thunk.FuncType)
                => _thunk = thunk;

            public override int ClassCode => 1528410284;

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
            {
                List<WasmExpr> body = [];
                for (int i = 0; i < FuncType.Params.Types.Length; i++)
                    body.Add(Local.Get(i));
                body.Add(ControlFlow.Call(_thunk));
                instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, body.ToArray());
            }
        }

        private sealed class WasiR2RImageCapacityNode(NodeFactory factory, int capacity)
            : FunctionNode(factory, "wasi_r2r_image_cap", Type([], [WasmValueType.I32]))
        {
            public override int ClassCode => 1528410286;

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
                => instructionEncoder.FunctionBody = new WasmFunctionBody(FuncType, [I32.Const(capacity)]);
        }

        private sealed class WasiR2RImageBufferNode(int capacity) : ObjectNode, ISymbolDefinitionNode
        {
            private const string SymbolName = "g_wasi_r2r_image";
            private const int ImageAlignment = 128;

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410287;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.BssSection;
            protected override string GetName(NodeFactory factory) => SymbolName;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(SymbolName);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer) => 0;

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
                => new ObjectData(relocsOnly ? [] : new byte[capacity], [], ImageAlignment, [this]);
        }

        private sealed class StringPointerArrayNode(string name, StringPoolNode strings, int[] offsets)
            : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name = name;

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410288;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((StringPointerArrayNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                foreach (int offset in offsets)
                    builder.EmitPointerReloc(strings, offset);
                builder.EmitZeroPointer();
                return builder.ToObjectData();
            }
        }

        /// <summary>A table of string offsets and function pointers.</summary>
        private sealed class DataTableNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly StringPoolNode _strings;
            private readonly List<(int Key, ISymbolNode Target)> _entries;

            public DataTableNode(string name, StringPoolNode strings, List<(int Key, ISymbolNode Target)> entries)
            {
                _name = name;
                _strings = strings;
                _entries = entries;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410276;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((DataTableNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                foreach ((int key, ISymbolNode target) in _entries)
                {
                    builder.EmitPointerReloc(_strings, key);
                    builder.EmitPointerReloc(target);
                }

                // An empty table still needs an address.
                if (builder.CountBytes == 0)
                    builder.EmitZeroPointer();
                return builder.ToObjectData();
            }
        }

        /// <summary>A table of P/Invoke modules and their entrypoint tables.</summary>
        private sealed class PInvokeModulesNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly StringPoolNode _strings;
            private readonly List<(int Name, DataTableNode Entries, int Count)> _modules;

            public PInvokeModulesNode(string name, StringPoolNode strings, List<(int Name, DataTableNode Entries, int Count)> modules)
            {
                _name = name;
                _strings = strings;
                _modules = modules;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410277;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((PInvokeModulesNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                foreach ((int name, DataTableNode entries, int count) in _modules)
                {
                    builder.EmitPointerReloc(_strings, name);
                    builder.EmitPointerReloc(entries);
                    builder.EmitNaturalInt(count);
                }
                return builder.ToObjectData();
            }
        }

        /// <summary>The native-to-interpreter callback table.</summary>
        private sealed class ReverseThunksTableNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly StringPoolNode _strings;
            private readonly List<(uint Hash, int Key, ReverseThunkStateNode State, FunctionNode Thunk)> _entries;

            public ReverseThunksTableNode(string name, StringPoolNode strings, List<(uint Hash, int Key, ReverseThunkStateNode State, FunctionNode Thunk)> entries)
            {
                _name = name;
                _strings = strings;
                _entries = entries;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410278;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((ReverseThunksTableNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                foreach ((uint hash, int key, ReverseThunkStateNode state, FunctionNode thunk) in _entries)
                {
                    builder.EmitInt(unchecked((int)hash));
                    builder.PadAlignment(builder.TargetPointerSize);
                    builder.EmitPointerReloc(_strings, key);
                    builder.EmitPointerReloc(state);
                    builder.EmitPointerReloc(thunk);
                }

                // An empty table still needs an address.
                if (builder.CountBytes == 0)
                    builder.EmitZeroPointer();
                return builder.ToObjectData();
            }
        }

        /// <summary>A <c>size_t</c> data node containing a table's element count.</summary>
        private sealed class CountDataNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly int _count;

            public CountDataNode(string name, int count)
            {
                _name = name;
                _count = count;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410279;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((CountDataNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                builder.EmitNaturalInt(_count);
                return builder.ToObjectData();
            }
        }

        /// <summary>The mutable MethodDesc and optional R2R entrypoint state for a callback thunk.</summary>
        private sealed class ReverseThunkStateNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly bool _isExport;

            public ReverseThunkStateNode(string name, bool isExport)
            {
                _name = name;
                _isExport = isExport;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410280;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.DataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((ReverseThunkStateNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                builder.EmitZeroPointer();
                if (_isExport)
                    builder.EmitNaturalInt(UninitializedR2RCode);
                return builder.ToObjectData();
            }
        }

        /// <summary>NUL-terminated UTF-8 strings, addressed by offset.</summary>
        private sealed class StringPoolNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly Dictionary<string, int> _offsets = new(StringComparer.Ordinal);
            private readonly List<byte[]> _strings = [];
            private int _size;

            public StringPoolNode(string name) => _name = name;

            public int Add(string value)
            {
                if (!_offsets.TryGetValue(value, out int offset))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(value);
                    offset = _size;
                    _size = checked(_size + bytes.Length + 1);
                    _strings.Add(bytes);
                    _offsets.Add(value, offset);
                }
                return offset;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public override int ClassCode => 1528410275;
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder builder) => builder.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((StringPoolNode)other)._name);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.AddSymbol(this);
                foreach (byte[] bytes in _strings)
                {
                    builder.EmitBytes(bytes);
                    builder.EmitByte(0);
                }
                if (builder.CountBytes == 0)
                    builder.EmitByte(0);
                return builder.ToObjectData();
            }
        }
    }
}
