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

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// Writes the call helper tables as relocatable WebAssembly objects that define the symbols and
    /// data layouts the runtime declares in <c>callhelpers.hpp</c>, so that a relink can link them directly.
    /// </summary>
    internal static class WasmCallHelperObjects
    {
        // Symbols the runtime declares with C++ linkage.
        private const string PInvokeOverrideSymbol = "_Z28callhelpers_pinvoke_overridePKcS0_";
        private const string RuntimeHelperResolverSymbol = "_Z30ResolveRuntimeHelperEntrypointPKc";

        private const string PortableCallHelperThunksSymbol = "g_portableCallHelperThunks";
        private const string ReverseThunksSymbol = "g_ReverseThunks";

        private const int TerminateR2RStackWalk = 1;
        private const int WasmPointerSize = 4;
        private const int EntryTargetOffset = WasmPointerSize;
        private const int EntrySize = WasmPointerSize * 2;
        private const int PInvokeModuleEntriesOffset = WasmPointerSize;
        private const int PInvokeModuleEntryCountOffset = WasmPointerSize * 2;
        private const int PInvokeModuleRecordSize = WasmPointerSize * 3;
        private const int InterpStackSlotSize = 8;
        private const int StackAlignment = 16;
        private const int StackAlignmentMask = StackAlignment - 1;
        private const int UninitializedR2RCode = -1;

        /// <summary>
        /// Writes the WasmImportLinkage import table, the P/Invoke and QCall resolvers, the
        /// native-to-interpreter callbacks and the interpreter-to-native thunks as a single object.
        /// </summary>
        /// <remarks>
        /// <paramref name="callbacks"/> must have gone through <see cref="PInvokeTableGenerator.PrepareCallbacks"/>,
        /// which validates them, sorts them and assigns their symbols.
        /// </remarks>
        public static void Emit(Stream output, ReadyToRunCompilerContext context, NodeFactory factory,
            List<PInvokeInfo> pinvokes, PInvokeTableModel model, List<PInvokeCallback> callbacks,
            IReadOnlyDictionary<string, MethodDesc> cookies, InteropLogger log, Logger logger)
        {
            var builder = new Builder(context, factory);
            var strings = new StringPoolNode("__callhelpers_strings");

            WasmImportTableGenerator.AddImportTable(builder.Root, context, pinvokes, log);
            AddPInvokeResolvers(builder, strings, model);
            AddReverseThunks(builder, strings, callbacks);
            AddInterpToNativeThunks(builder, strings, cookies);
            builder.Write(output, logger);
        }

        /// <summary>Adds the P/Invoke and QCall resolvers for the tables in <paramref name="model"/>.</summary>
        private static void AddPInvokeResolvers(Builder builder, StringPoolNode strings, PInvokeTableModel model)
        {
            FunctionNode resolve = builder.DefineFunction("__callhelpers_pinvoke_resolve", Type([WasmValueType.I32, WasmValueType.I32, WasmValueType.I32], [WasmValueType.I32]), []);
            ExternFunctionSymbolNode strcmp = builder.Extern("strcmp", Type([WasmValueType.I32, WasmValueType.I32], [WasmValueType.I32]));
            const int Name = 0, Entries = 1, Count = 2;
            resolve.Body = _ =>
            [
                // (name, entries, count): the same linear search as minipal_resolve_dllimport.
                Block.Begin(WasmBlockType.Empty),
                Block.Loop(WasmBlockType.Empty),
                Local.Get(Count), I32.Eqz, Linked.BrIf(1),
                Local.Get(Name), Local.Get(Entries), I32.Load(0), ControlFlow.Call(strcmp), I32.Eqz,
                Block.If(WasmBlockType.Empty),
                Local.Get(Entries), I32.Load(EntryTargetOffset), Linked.Return,
                Block.End,
                Local.Get(Entries), I32.Const(EntrySize), I32.Add, Local.Set(Entries),
                Local.Get(Count), I32.Const(1), I32.Sub, Local.Set(Count),
                Linked.Br(0),
                Block.End,
                Block.End,
                I32.Const(0),
            ];

            // PInvokeTable { const char* LibraryName; const Entry* Entries; size_t EntryCount; }
            DataNode modules = null;
            if (model.Modules.Count != 0)
            {
                var moduleEntries = new List<(int Name, DataTableNode Entries, int Count)>();
                foreach ((string module, List<NativeTableEntry> entries) in model.Modules)
                    moduleEntries.Add((strings.Add(module), EntryTable(builder, strings, "__callhelpers_pinvoke_" + moduleEntries.Count, entries), entries.Count));

                modules = new PInvokeModulesNode("__callhelpers_pinvoke_tables", strings, moduleEntries);
            }

            const int PInvokeName = 0, EntryPoint = 1, CurrentTable = 2, TablesLeft = 3;
            FunctionNode pinvokeOverride = builder.DefineFunction(PInvokeOverrideSymbol, Type([WasmValueType.I32, WasmValueType.I32], [WasmValueType.I32]), [WasmValueType.I32, WasmValueType.I32]);
            pinvokeOverride.Body = _ => modules is null
                ? [I32.Const(0)]
                :
                [
                    Linked.I32ConstAddress(modules), Local.Set(CurrentTable),
                    I32.Const(model.Modules.Count), Local.Set(TablesLeft),
                    Block.Begin(WasmBlockType.Empty),
                    Block.Loop(WasmBlockType.Empty),
                    Local.Get(TablesLeft), I32.Eqz, Linked.BrIf(1),
                    Local.Get(PInvokeName), Local.Get(CurrentTable), I32.Load(0), ControlFlow.Call(strcmp), I32.Eqz,
                    Block.If(WasmBlockType.Empty),
                    Local.Get(EntryPoint), Local.Get(CurrentTable), I32.Load(PInvokeModuleEntriesOffset), Local.Get(CurrentTable), I32.Load(PInvokeModuleEntryCountOffset), ControlFlow.Call(resolve), Linked.Return,
                    Block.End,
                    Local.Get(CurrentTable), I32.Const(PInvokeModuleRecordSize), I32.Add, Local.Set(CurrentTable),
                    Local.Get(TablesLeft), I32.Const(1), I32.Sub, Local.Set(TablesLeft),
                    Linked.Br(0),
                    Block.End,
                    Block.End,
                    I32.Const(0),
                ];

            DataNode qcalls = model.QCalls.Count != 0 ? EntryTable(builder, strings, "__callhelpers_qcalls", model.QCalls) : null;
            FunctionNode qcallResolver = builder.DefineFunction(RuntimeHelperResolverSymbol, Type([WasmValueType.I32], [WasmValueType.I32]), []);
            qcallResolver.Body = _ => qcalls is null
                ? [I32.Const(0)]
                : [Local.Get(0), Linked.I32ConstAddress(qcalls), I32.Const(model.QCalls.Count), ControlFlow.Call(resolve)];

            builder.Root(pinvokeOverride);
            builder.Root(qcallResolver);
        }

        /// <summary>Adds <c>g_portableCallHelperThunks</c> and the thunks it lists.</summary>
        private static void AddInterpToNativeThunks(Builder builder, StringPoolNode strings, IReadOnlyDictionary<string, MethodDesc> cookies)
        {
            string[] signatures = cookies.Keys.ToArray();
            Array.Sort(signatures, StringComparer.Ordinal);

            var thunks = new Dictionary<string, FunctionNode>(StringComparer.Ordinal);
            var entries = new List<(int Key, FunctionNode Thunk)>(signatures.Length);
            foreach (string signature in signatures)
            {
                FunctionNode thunk;
                try
                {
                    List<string> tokens = InteropSignature.ParseSignatureTokens(signature);
                    bool isPortableEntryPointCall = InterpToNativeSignatures.IsPortableEntryPointCall(tokens);
                    if (isPortableEntryPointCall)
                        tokens.RemoveAt(tokens.Count - 1);
                    InterpToNativeSignatures.RemoveAsyncCallMarker(tokens);

                    string returnToken = tokens[0];
                    List<string> args = InterpToNativeSignatures.Args(tokens);
                    string name = InterpToNativeSignatures.CallFuncName(args, InteropSignature.TokenToNameType(returnToken), isPortableEntryPointCall);
                    if (!thunks.TryGetValue(name, out thunk))
                    {
                        thunk = InterpToNativeThunk(builder, "__callhelpers_" + name, returnToken, args, isPortableEntryPointCall);
                        thunks.Add(name, thunk);
                    }
                }
                catch (InvalidSignatureCharException e)
                {
                    throw new LogAsErrorException(
                        $"Cannot generate an interop thunk for '{cookies[signature]}': its signature '{signature}' contains {WasmLowering.DescribeSigChar(e.Char)}, " +
                        "which interop thunks cannot pass. Take it by reference, or wrap it in a blittable struct.");
                }
                catch (LogAsErrorException e)
                {
                    // The only place that still knows which method the signature came from.
                    throw new LogAsErrorException($"Cannot generate an interop thunk for '{cookies[signature]}': {e.Message}");
                }

                entries.Add((strings.Add("M" + signature), thunk));
            }

            // StringToPortableSigThunk { const char* key; void* value; }
            var tableEntries = new List<(int Key, ISymbolNode Target)>(entries.Count);
            foreach ((int key, FunctionNode thunk) in entries)
                tableEntries.Add((key, thunk));

            builder.Root(new DataTableNode(PortableCallHelperThunksSymbol, writable: false, strings, tableEntries));
            builder.Root(CountNode(PortableCallHelperThunksSymbol + "Count", entries.Count));
        }

        /// <summary>Adds the native-to-interpreter wrappers and the <c>g_ReverseThunks</c> table that lists them.</summary>
        private static void AddReverseThunks(Builder builder, StringPoolNode strings, List<PInvokeCallback> callbacks)
        {
            ExternFunctionSymbolNode lookup = builder.Extern("LookupUnmanagedCallersOnlyMethodByName", Type([WasmValueType.I32, WasmValueType.I32, WasmValueType.I32], []));
            ExternFunctionSymbolNode execute = builder.Extern("ExecuteInterpretedMethodFromUnmanaged", Type([WasmValueType.I32, WasmValueType.I32, WasmValueType.I32, WasmValueType.I32, WasmValueType.I32], [WasmValueType.I32]));
            ExternFunctionSymbolNode getR2RCode = callbacks.Any(cb => cb.IsExport)
                ? builder.Extern("GetR2RNativeCodeForUnmanagedCallersOnly", Type([WasmValueType.I32], [WasmValueType.I32]))
                : null;

            var entries = new List<(uint Hash, int Key, DataNode State, FunctionNode Thunk)>(callbacks.Count);
            foreach (PInvokeCallback cb in callbacks)
            {
                Debug.Assert(cb.EntrySymbol is not null);
                (DataNode state, FunctionNode thunk) = ReverseThunk(builder, strings, cb, lookup, execute, getR2RCode);
                entries.Add((PInvokeTableGenerator.HashString(cb.Key), strings.Add(cb.Key), state, thunk));
            }

            // ReverseThunkMapEntry { ULONG key; const char* name; { MethodDesc** Target; void* EntryPoint; } }
            builder.Root(new ReverseThunksTableNode(ReverseThunksSymbol, strings, entries));
            builder.Root(CountNode(ReverseThunksSymbol + "Count", entries.Count));
        }

        private static DataTableNode EntryTable(Builder builder, StringPoolNode strings, string name, List<NativeTableEntry> entries)
        {
            // Entry { const char* name; const void* method; }
            var resolved = new List<(int Key, ISymbolNode Target)>(entries.Count);
            foreach (NativeTableEntry entry in entries)
            {
                resolved.Add((strings.Add(entry.Name), builder.Extern(entry.Symbol, entry.Type)));
            }
            return new DataTableNode(name, writable: false, strings, resolved);
        }

        private static DataNode CountNode(string name, int count)
            => new CountDataNode(name, count);

        /// <summary>A <c>CallFunc_*</c> function: calls native code with arguments read from interpreter stack slots.</summary>
        private static FunctionNode InterpToNativeThunk(Builder builder, string name, string returnToken, List<string> args, bool isPortableEntryPointCall)
        {
            // A struct return is a struct { char d[N]; }, which the C ABI returns directly only when it
            // is a single char.
            bool returnsStruct = returnToken[0] == 'S' && returnToken.Length > 1;
            int returnStructSize = returnsStruct ? InteropSignature.GetStructSize(returnToken) : 0;
            bool returnsViaBuffer = returnsStruct && returnStructSize != 1;
            bool hasResult = returnToken != "v" && !returnsViaBuffer;
            WasmValueType resultType = hasResult ? TokenToWasmType(returnsStruct ? "i" : returnToken) : default;

            List<WasmValueType> calleeParameters = [];
            if (returnsViaBuffer)
                calleeParameters.Add(WasmValueType.I32);
            if (isPortableEntryPointCall)
                calleeParameters.Add(WasmValueType.I32);
            foreach (string arg in args)
                calleeParameters.Add(TokenToWasmType(arg));
            if (isPortableEntryPointCall)
                calleeParameters.Add(WasmValueType.I32);
            WasmTypeNode calleeType = builder.TypeNode(new WasmFuncType(
                new WasmResultType(calleeParameters.ToArray()),
                new WasmResultType(hasResult ? [resultType] : [])));

            // (PCODE pcode, int8_t* pArgs, int8_t* pRet); a portable entrypoint call also saves the
            // stack pointer in local 3.
            const int PCode = 0, PArgs = 1, PRet = 2, SavedSp = 3;
            FunctionNode thunk = builder.DefineFunction(name, Type([WasmValueType.I32, WasmValueType.I32, WasmValueType.I32], []),
                isPortableEntryPointCall ? [WasmValueType.I32] : [], calleeType);
            ISymbolNode sp = builder.StackPointer;
            thunk.Body = _ =>
            {
                List<WasmExpr> body = [];
                if (isPortableEntryPointCall)
                {
                    // alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
                    body.AddRange([Linked.GlobalGet(sp), Local.Tee(SavedSp), I32.Const(StackAlignment), I32.Sub, Linked.GlobalSet(sp)]);
                    body.AddRange([Linked.GlobalGet(sp), I32.Const(TerminateR2RStackWalk), I32.Store(0)]);
                }

                if (hasResult || returnsViaBuffer)
                    body.Add(Local.Get(PRet));
                if (isPortableEntryPointCall)
                    body.Add(Linked.GlobalGet(sp));

                int slot = 0;
                foreach (string arg in args)
                {
                    if (arg[0] == 'A')
                        slot = (slot + 1) & ~1;

                    int offset = slot * InterpStackSlotSize;
                    body.Add(Local.Get(PArgs));
                    if (arg[0] is 'S' or 'A')
                        body.AddRange([I32.Const(offset), I32.Add]);
                    else
                        body.Add(Memory.Load(TokenToWasmType(arg), (ulong)offset));
                    slot += InteropSignature.TokenToSlotCount(arg);
                }

                if (isPortableEntryPointCall)
                    body.AddRange([Local.Get(PCode), Local.Get(PCode), I32.Load(0)]);
                else
                    body.Add(Local.Get(PCode));
                body.Add(ControlFlow.CallIndirect(calleeType, 0));

                if (hasResult)
                    body.Add(returnsStruct ? I32.Store8(0) : Memory.Store(resultType, 0));

                if (isPortableEntryPointCall)
                    body.AddRange([Local.Get(SavedSp), Linked.GlobalSet(sp)]);
                return body;
            };
            return thunk;
        }

        /// <summary>A <c>Call_*</c> wrapper: a native entry point that runs an [UnmanagedCallersOnly] method.</summary>
        private static (DataNode State, FunctionNode Thunk) ReverseThunk(Builder builder, StringPoolNode strings, PInvokeCallback cb,
            ExternFunctionSymbolNode lookup, ExternFunctionSymbolNode execute, ExternFunctionSymbolNode getR2RCode)
        {
            const int MethodDescOffset = 0;
            ulong r2rCodeOffset = (ulong)builder.PointerSize;

            // MethodDesc* MD; and, for an export, void* R2RCode = (void*)-1;
            var state = new ReverseThunkStateNode("__callhelpers_reverse_state_" + cb.EntrySymbol, cb.IsExport);

            int typeName = strings.Add($"{cb.TypeFullName}, {cb.AssemblyName}");
            int methodName = strings.Add(cb.MethodName);

            bool returnsViaBuffer = PInvokeTableGenerator.IsPassedByReference(cb.ReturnType);
            bool hasResult = !cb.IsVoid && !returnsViaBuffer;
            string[] parameterCTypes = PInvokeTableGenerator.ParameterTypes(cb.Parameters).Select(PInvokeTableGenerator.MapType).ToArray();
            int parameterCount = parameterCTypes.Length;
            int firstParameter = returnsViaBuffer ? 1 : 0;

            List<WasmValueType> parameters = [];
            if (returnsViaBuffer)
                parameters.Add(WasmValueType.I32);
            foreach (string cType in parameterCTypes)
                parameters.Add(PInvokeTableGenerator.CTypeToWasmType(cType));
            WasmValueType resultType = hasResult ? PInvokeTableGenerator.CTypeToWasmType(PInvokeTableGenerator.MapType(cb.ReturnType)) : default;
            var funcType = new WasmFuncType(new WasmResultType(parameters.ToArray()), new WasmResultType(hasResult ? [resultType] : []));
            WasmTypeNode thunkType = builder.TypeNode(funcType);

            int locals = parameters.Count;
            int savedSp = locals, nativeCode = savedSp + 1, r2r = nativeCode + 1;
            WasmValueType[] extraLocals = cb.IsExport ? [WasmValueType.I32, WasmValueType.I32, WasmValueType.I32] : [WasmValueType.I32, WasmValueType.I32];

            // The arguments go to ExecuteInterpretedMethodFromUnmanaged as an int64_t array, followed by
            // the result, on the shadow stack.
            int argsSize = parameterCount * InterpStackSlotSize;
            int frameSize = (argsSize + InterpStackSlotSize + StackAlignmentMask) & ~StackAlignmentMask;

            FunctionNode thunk = builder.DefineFunction("__callhelpers_reverse_Call_" + cb.EntrySymbol, funcType, extraLocals, thunkType);
            ISymbolNode sp = builder.StackPointer;
            thunk.Body = self =>
            {
                List<WasmExpr> body = [];

                // Lazy lookup of the MethodDesc, for the function export scenario.
                body.AddRange([Linked.I32ConstAddress(state), I32.Load(MethodDescOffset), I32.Eqz, Block.If(WasmBlockType.Empty)]);
                body.AddRange(StringAddress(strings, typeName));
                body.AddRange(StringAddress(strings, methodName));
                body.AddRange([Linked.I32ConstAddress(state), ControlFlow.Call(lookup), Block.End]);

                if (cb.IsExport)
                {
                    // Prefer the R2R native entrypoint when the callback was compiled; resolve it once.
                    body.AddRange([Linked.I32ConstAddress(state), I32.Load(r2rCodeOffset), Local.Tee(r2r), I32.Const(UninitializedR2RCode), Linked.I32Eq, Block.If(WasmBlockType.Empty)]);
                    body.AddRange([Linked.I32ConstAddress(state), I32.Load(MethodDescOffset), ControlFlow.Call(getR2RCode), Local.Set(r2r)]);
                    body.AddRange([Linked.I32ConstAddress(state), Local.Get(r2r), I32.Store(r2rCodeOffset), Block.End]);
                    body.AddRange([Local.Get(r2r), Block.If(WasmBlockType.Empty)]);
                    AddForwardedCall(body, Local.Get(r2r));
                    body.AddRange([Linked.Return, Block.End]);
                }

                body.AddRange([Linked.GlobalGet(sp), Local.Tee(savedSp), I32.Const(frameSize), I32.Sub, Linked.GlobalSet(sp)]);
                for (int i = 0; i < parameterCount; i++)
                {
                    ulong offset = (ulong)(i * InterpStackSlotSize);
                    WasmExpr value = Local.Get(firstParameter + i);
                    switch (parameterCTypes[i])
                    {
                        case "float" or "double":
                            // The slot carries the value's bits, not a numeric conversion of it.
                            body.AddRange([Linked.GlobalGet(sp), I64.Const(0), I64.Store(offset)]);
                            body.AddRange([Linked.GlobalGet(sp), value, Memory.Store(parameters[firstParameter + i], offset)]);
                            break;
                        case "int64_t" or "uint64_t":
                            body.AddRange([Linked.GlobalGet(sp), value, I64.Store(offset)]);
                            break;
                        case "int32_t":
                            body.AddRange([Linked.GlobalGet(sp), value, Linked.I64ExtendI32_s, I64.Store(offset)]);
                            break;
                        default:
                            body.AddRange([Linked.GlobalGet(sp), value, Linked.I64ExtendI32_u, I64.Store(offset)]);
                            break;
                    }
                }

                body.AddRange([Linked.I32ConstAddress(state), I32.Load(MethodDescOffset)]);
                body.AddRange(parameterCount > 0 ? [Linked.GlobalGet(sp), I32.Const(argsSize)] : [I32.Const(0), I32.Const(0)]);
                if (returnsViaBuffer)
                    body.Add(Local.Get(0));
                else if (hasResult)
                    body.AddRange([Linked.GlobalGet(sp), I32.Const(argsSize), I32.Add]);
                else
                    body.Add(I32.Const(0));
                body.AddRange([Linked.I32ConstTableIndex(self), ControlFlow.Call(execute), Local.Tee(nativeCode)]);

                // The method switched to native code since this wrapper was handed out: call that instead.
                body.Add(Block.If(WasmBlockType.Empty));
                if (cb.IsExport)
                    body.AddRange([Linked.I32ConstAddress(state), Local.Get(nativeCode), I32.Store(r2rCodeOffset)]);
                body.AddRange([Local.Get(savedSp), Linked.GlobalSet(sp)]);
                AddForwardedCall(body, Local.Get(nativeCode));
                body.AddRange([Linked.Return, Block.End]);

                if (hasResult)
                    body.AddRange([Linked.GlobalGet(sp), Memory.Load(resultType, (ulong)argsSize)]);
                body.AddRange([Local.Get(savedSp), Linked.GlobalSet(sp)]);
                return body;
            };

            if (cb.IsExport)
            {
                FunctionNode export = builder.DefineFunction(cb.EntryPoint, funcType, []);
                export.Body = _ =>
                {
                    List<WasmExpr> body = [];
                    for (int i = 0; i < parameters.Count; i++)
                        body.Add(Local.Get(i));
                    body.Add(ControlFlow.Call(thunk));
                    return body;
                };
                builder.Root(export);
            }

            builder.Root(thunk);
            return (state, thunk);

            void AddForwardedCall(List<WasmExpr> body, WasmExpr target)
            {
                for (int i = 0; i < parameters.Count; i++)
                    body.Add(Local.Get(i));
                body.AddRange([target, ControlFlow.CallIndirect(thunkType, 0)]);
            }
        }

        private static WasmExpr[] StringAddress(StringPoolNode strings, int offset)
            => [Linked.I32ConstAddress(strings), I32.Const(offset), I32.Add];

        private static WasmValueType TokenToWasmType(string token) => token[0] switch
        {
            'l' => WasmValueType.I64,
            'f' => WasmValueType.F32,
            'd' => WasmValueType.F64,
            _ => WasmValueType.I32,
        };

        private static WasmFuncType Type(WasmValueType[] parameters, WasmValueType[] results)
            => new WasmFuncType(new WasmResultType(parameters), new WasmResultType(results));

        /// <summary>The node factory, dependency graph and imports the object is built from.</summary>
        private sealed class Builder
        {
            private readonly ReadyToRunCompilerContext _context;
            private readonly NodeFactory _factory;
            private readonly List<DependencyNodeCore<NodeFactory>> _roots = [];
            private readonly Dictionary<string, ExternFunctionSymbolNode> _externs = new(StringComparer.Ordinal);

            public Builder(ReadyToRunCompilerContext context, NodeFactory factory)
            {
                _context = context;
                _factory = factory;
            }

            public int PointerSize => _context.Target.PointerSize;

            public ISymbolNode StackPointer => _factory.GetWellKnownWasmGlobalSymbol(new Utf8String(WasmWellKnownGlobalSymbolNode.StackPointerName));

            public WasmTypeNode TypeNode(WasmFuncType type)
                => _factory.WasmTypeNode(new WasmSignature(type, SignatureString(type)));

            /// <summary>A function defined outside this object, imported by its linker symbol.</summary>
            public ExternFunctionSymbolNode Extern(string name, WasmFuncType type)
            {
                // Several table entries can resolve to the same symbol; an import is declared once, with
                // the first entry's type.
                if (!_externs.TryGetValue(name, out ExternFunctionSymbolNode node))
                {
                    var symbol = new Utf8String(name);
                    node = new ExternFunctionSymbolNode(symbol, RaiseSignature(type), isUnmanagedCallersOnly: true,
                        isAsyncCall: false, hasGenericContextArg: false, new LinkageMetadata(symbol));
                    _externs.Add(name, node);
                }
                return node;
            }

            public FunctionNode DefineFunction(string name, WasmFuncType type, WasmValueType[] locals, params WasmTypeNode[] indirectCallTypes)
                => new FunctionNode(name, type, RaiseSignature(type), TypeNode(type), locals, indirectCallTypes);

            public void Root(DependencyNodeCore<NodeFactory> node) => _roots.Add(node);

            public void Write(Stream output, Logger logger)
            {
                var graph = new DependencyAnalyzer<NoLogStrategy<NodeFactory>, NodeFactory>(_factory,
                    new SortableDependencyNode.ObjectNodeComparer(CompilerComparer.Instance));
                foreach (DependencyNodeCore<NodeFactory> root in _roots)
                    graph.AddRoot(root, "Wasm call helper");
                graph.ComputeMarkedNodes();
                _factory.SetMarkingComplete();

                // Link these objects like compiled C++ sources, without exporting every
                // function from the final module.
                var writer = new WasmRelocatableObjectWriter(_factory, ObjectWritingOptions.None, _context.InstructionSetSupport)
                {
                    ExportDefinedFunctions = false,
                };
                writer.EmitObject(output, graph.MarkedNodeList, dumper: null, logger);
            }

            /// <summary>A static, unmanaged signature that lowers to exactly <paramref name="type"/>.</summary>
            private MethodSignature RaiseSignature(WasmFuncType type)
            {
                TypeDesc[] parameters = new TypeDesc[type.Params.Types.Length];
                for (int i = 0; i < parameters.Length; i++)
                    parameters[i] = Raise(type.Params.Types[i]);
                TypeDesc returnType = type.Returns.Types.Length == 0
                    ? _context.GetWellKnownType(WellKnownType.Void)
                    : Raise(type.Returns.Types[0]);
                return new MethodSignature(MethodSignatureFlags.Static, 0, returnType, parameters);
            }

            private TypeDesc Raise(WasmValueType type) => _context.GetWellKnownType(type switch
            {
                WasmValueType.I32 => WellKnownType.Int32,
                WasmValueType.I64 => WellKnownType.Int64,
                WasmValueType.F32 => WellKnownType.Single,
                WasmValueType.F64 => WellKnownType.Double,
                _ => throw new NotSupportedException(type.ToString()),
            });

            private static string SignatureString(WasmFuncType type)
            {
                var builder = new Utf8StringBuilder();
                type.Returns.AppendMangledName(builder, isReturn: true);
                type.Params.AppendMangledName(builder);
                return builder.ToString();
            }
        }

        /// <summary>A wasm function whose body is built when the object is written.</summary>
        private sealed class FunctionNode : AssemblyStubNode, INodeWithTypeSignature, ISortableSymbolNode
        {
            private readonly string _name;
            private readonly WasmFuncType _type;
            private readonly MethodSignature _signature;
            private readonly WasmTypeNode _typeNode;
            private readonly WasmValueType[] _locals;
            private readonly WasmTypeNode[] _indirectCallTypes;

            public FunctionNode(string name, WasmFuncType type, MethodSignature signature, WasmTypeNode typeNode,
                WasmValueType[] locals, WasmTypeNode[] indirectCallTypes)
            {
                _name = name;
                _type = type;
                _signature = signature;
                _typeNode = typeNode;
                _locals = locals;
                _indirectCallTypes = indirectCallTypes;
            }

            /// <summary>Builds the instructions, given this node; the final <c>end</c> is implicit.</summary>
            public Func<FunctionNode, IEnumerable<WasmExpr>> Body { get; set; }

            MethodSignature INodeWithTypeSignature.Signature => _signature;
            bool INodeWithTypeSignature.IsUnmanagedCallersOnly => true;
            bool INodeWithTypeSignature.IsAsyncCall => false;
            bool INodeWithTypeSignature.HasGenericContextArg => false;

            public override int ClassCode => 1528410273;
            public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(_name);
            protected override string GetName(NodeFactory factory) => _name;
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((FunctionNode)other)._name);

            protected override void ComputeNonRelocationBasedDependencies(DependencySink sink, NodeFactory factory)
            {
                base.ComputeNonRelocationBasedDependencies(sink, factory);
                sink.Add(_typeNode, "Wasm call helper function type");
                foreach (WasmTypeNode type in _indirectCallTypes)
                    sink.Add(type, "Wasm call helper indirect call type");
            }

            protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
            {
                Debug.Assert(_typeNode.Type.Equals(_type));
                instructionEncoder.FunctionBody = new WasmFunctionBody(_type, _locals, Body(this).ToArray());
            }

            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.X64.X64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.X86.X86Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.ARM.ARMEmitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.ARM64.ARM64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.LoongArch64.LoongArch64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
            protected override void EmitCode(NodeFactory factory, ref DependencyAnalysis.RiscV64.RiscV64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        }

        /// <summary>A named, pointer-aligned data object.</summary>
        private abstract class DataNode : ObjectNode, ISymbolDefinitionNode
        {
            private readonly string _name;
            private readonly bool _writable;

            protected DataNode(string name, bool writable)
            {
                _name = name;
                _writable = writable;
            }

            public override bool IsShareable => false;
            public override bool StaticDependenciesAreComputed => true;
            public abstract override int ClassCode { get; }
            public int Offset => 0;
            public override ObjectNodeSection GetSection(NodeFactory factory)
                => _writable ? ObjectNodeSection.DataSection : ObjectNodeSection.ReadOnlyDataSection;
            protected override string GetName(NodeFactory factory) => _name;
            public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder builder) => builder.Append(_name);
            public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
                => string.CompareOrdinal(_name, ((DataNode)other)._name);

            protected abstract void EmitData(ref ObjectDataBuilder builder);

            public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
            {
                var builder = new ObjectDataBuilder(factory, relocsOnly);
                builder.RequireInitialPointerAlignment();
                builder.AddSymbol(this);
                EmitData(ref builder);

                // An empty table still needs an address.
                if (builder.CountBytes == 0)
                    builder.EmitZeroPointer();
                return builder.ToObjectData();
            }
        }

        /// <summary>A table of string offsets and function pointers.</summary>
        private sealed class DataTableNode : DataNode
        {
            private readonly StringPoolNode _strings;
            private readonly List<(int Key, ISymbolNode Target)> _entries;

            public DataTableNode(string name, bool writable, StringPoolNode strings, List<(int Key, ISymbolNode Target)> entries)
                : base(name, writable)
            {
                _strings = strings;
                _entries = entries;
            }

            public override int ClassCode => 1528410276;

            protected override void EmitData(ref ObjectDataBuilder builder)
            {
                foreach ((int key, ISymbolNode target) in _entries)
                {
                    builder.EmitPointerReloc(_strings, key);
                    builder.EmitPointerReloc(target);
                }
            }
        }

        /// <summary>A table of P/Invoke modules and their entrypoint tables.</summary>
        private sealed class PInvokeModulesNode : DataNode
        {
            private readonly StringPoolNode _strings;
            private readonly List<(int Name, DataTableNode Entries, int Count)> _modules;

            public PInvokeModulesNode(string name, StringPoolNode strings, List<(int Name, DataTableNode Entries, int Count)> modules)
                : base(name, writable: false)
            {
                _strings = strings;
                _modules = modules;
            }

            public override int ClassCode => 1528410277;

            protected override void EmitData(ref ObjectDataBuilder builder)
            {
                foreach ((int name, DataTableNode entries, int count) in _modules)
                {
                    builder.EmitPointerReloc(_strings, name);
                    builder.EmitPointerReloc(entries);
                    builder.EmitInt(count);
                }
            }
        }

        /// <summary>The native-to-interpreter callback table.</summary>
        private sealed class ReverseThunksTableNode : DataNode
        {
            private readonly StringPoolNode _strings;
            private readonly List<(uint Hash, int Key, DataNode State, FunctionNode Thunk)> _entries;

            public ReverseThunksTableNode(string name, StringPoolNode strings,
                List<(uint Hash, int Key, DataNode State, FunctionNode Thunk)> entries)
                : base(name, writable: false)
            {
                _strings = strings;
                _entries = entries;
            }

            public override int ClassCode => 1528410278;

            protected override void EmitData(ref ObjectDataBuilder builder)
            {
                foreach ((uint hash, int key, DataNode state, FunctionNode thunk) in _entries)
                {
                    builder.EmitInt(unchecked((int)hash));
                    builder.EmitPointerReloc(_strings, key);
                    builder.EmitPointerReloc(state);
                    builder.EmitPointerReloc(thunk);
                }
            }
        }

        /// <summary>A scalar data node containing a table's element count.</summary>
        private sealed class CountDataNode : DataNode
        {
            private readonly int _count;

            public CountDataNode(string name, int count)
                : base(name, writable: false)
                => _count = count;

            public override int ClassCode => 1528410279;

            protected override void EmitData(ref ObjectDataBuilder builder) => builder.EmitInt(_count);
        }

        /// <summary>The mutable MethodDesc and optional R2R entrypoint state for a callback thunk.</summary>
        private sealed class ReverseThunkStateNode : DataNode
        {
            private readonly bool _isExport;

            public ReverseThunkStateNode(string name, bool isExport)
                : base(name, writable: true)
                => _isExport = isExport;

            public override int ClassCode => 1528410280;

            protected override void EmitData(ref ObjectDataBuilder builder)
            {
                builder.EmitInt(0);
                if (_isExport)
                    builder.EmitInt(-1);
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
