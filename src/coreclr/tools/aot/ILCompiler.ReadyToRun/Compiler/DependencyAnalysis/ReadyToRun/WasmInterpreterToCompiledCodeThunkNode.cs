// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.JitInterface;
using Internal.Text;
using Internal.TypeSystem;
using System;
using System.Collections.Generic;
using System.Diagnostics;

using ILCompiler.DependencyAnalysisFramework;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    /// <summary>
    /// A thunk that takes arguments in the interpreter calling convention
    /// (pcode, pArgs, pRet) and calls a function with the appropriate wasm-level calling convention.
    /// For a managed signature, pcode is the portable entry point of a function compiled via R2R; for
    /// an unmanaged signature, it is the native function itself.
    /// </summary>
    public class WasmInterpreterToCompiledCodeThunkNode : StringDiscoverableAssemblyStubNode, INodeWithTypeSignature, ISymbolDefinitionNode, ISortableSymbolNode
    {
        private readonly TypeSystemContext _context;
        private readonly WasmSignature _wasmSignature;
        private readonly WasmTypeNode _targetTypeNode;

        public override bool StaticDependenciesAreComputed => true;
        public override bool IsShareable => false;
        public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.TextSection;

        public override string LookupString => "M" + _wasmSignature.SignatureString;

        // (pcode, pArgs, pRet), each pointer-sized.
        private static readonly WasmSignature s_sigForInterpToR2RThunks32 = new WasmSignature(new WasmFuncType(new WasmResultType(new WasmValueType[]{WasmValueType.I32, WasmValueType.I32, WasmValueType.I32}), new WasmResultType(Array.Empty<WasmValueType>())), "viii");
        private static readonly WasmSignature s_sigForInterpToR2RThunks64 = new WasmSignature(new WasmFuncType(new WasmResultType(new WasmValueType[]{WasmValueType.I64, WasmValueType.I64, WasmValueType.I64}), new WasmResultType(Array.Empty<WasmValueType>())), "vlll");

        private static WasmSignature GetThunkSignature(TargetDetails target)
            => target.PointerSize == 8 ? s_sigForInterpToR2RThunks64 : s_sigForInterpToR2RThunks32;

        MethodSignature INodeWithTypeSignature.Signature => WasmLowering.RaiseSignature(GetThunkSignature(_context.Target), _context);
        bool INodeWithTypeSignature.IsUnmanagedCallersOnly => false;
        bool INodeWithTypeSignature.IsAsyncCall => false;
        bool INodeWithTypeSignature.HasGenericContextArg => false;

        public WasmInterpreterToCompiledCodeThunkNode(NodeFactory factory, WasmSignature wasmSignature)
        {
            _context = factory.TypeSystemContext;
            _wasmSignature = wasmSignature;
            _targetTypeNode = factory.WasmTypeNode(wasmSignature);
        }

        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            sb.Append("WasmInterpreterToCompiledCodeThunk("u8);
            sb.Append(_wasmSignature.SignatureString);
            sb.Append(")"u8);
        }

        protected override string GetName(NodeFactory factory)
        {
            Utf8StringBuilder sb = new Utf8StringBuilder();
            AppendMangledName(factory.NameMangler, sb);
            return sb.ToString();
        }

        public override int ClassCode => 948271450;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            WasmInterpreterToCompiledCodeThunkNode otherNode = (WasmInterpreterToCompiledCodeThunkNode)other;
            return _wasmSignature.CompareTo(otherNode._wasmSignature);
        }

        protected override void ComputeNonRelocationBasedDependencies(DependencySink sink, NodeFactory factory)
        {
            base.ComputeNonRelocationBasedDependencies(sink, factory);
            sink.Add(_targetTypeNode, "Wasm interpreter-to-R2R thunk requires target type node");
            sink.Add(factory.WasmTypeNode(GetThunkSignature(factory.Target)), "Wasm interpreter-to-R2R thunk requires type for the function entry point");
        }

        protected override void EmitCode(NodeFactory factory, ref Wasm.WasmEmitter instructionEncoder, bool relocsOnly)
        {
            ISymbolNode targetTypeIndex = _targetTypeNode;

            WasmThunkArgLayout layout = new WasmThunkArgLayout(_wasmSignature, _context);
            WasmPointerType ptr = layout.Pointer;

            // The interpreter buffer has no TransitionBlock, so pArgs offsets are ArgIterator offsets
            // less SizeOfTransitionBlock.
            int sizeOfTransitionBlock = layout.TransitionBlock.SizeOfTransitionBlock;

            WasmFuncType targetFuncType = _targetTypeNode.Type;
            bool hasWasmReturn = targetFuncType.Returns.Types.Length > 0;

            // Wasm locals for this thunk:
            //   local 0: pcode (pointer) - the portable entry point, or the native function
            //   local 1: pArgs (pointer)
            //   local 2: pRet (pointer)
            //   local 3: savedSp (pointer) - save/restore SP global, managed targets only
            const int LocalPCode = 0;
            const int LocalPArgs = 1;
            const int LocalPRet = 2;
            int localSavedSp = 3;

            // Native code needs no R2R frame, $sp or portable entry point.
            bool isManaged = !layout.IsUnmanaged;

            // Linked through the symbol rather than a fixed index, so the thunk also works in a
            // relocatable object where wasm-ld assigns the global's index.
            ISymbolNode stackPointer = factory.GetWellKnownWasmGlobalSymbol(new Utf8String(WasmWellKnownGlobalSymbolNode.StackPointerName));

            List<WasmExpr> expressions = new List<WasmExpr>();

            if (isManaged)
            {
                // Save the current stack pointer global
                expressions.Add(Linked.GlobalGet(stackPointer));
                expressions.Add(Local.Set(localSavedSp));

                // Allocate the 16-byte aligned framePointer: sp -= StackAlignment
                expressions.Add(Local.Get(localSavedSp));
                ptr.SubConst(expressions, WasmThunkConstants.StackAlignment);
                expressions.Add(Linked.GlobalSet(stackPointer));

                // Write TERMINATE_R2R_STACK_WALK into the framePointer at new SP
                expressions.Add(Linked.GlobalGet(stackPointer));
                expressions.Add(I32.Const(WasmThunkConstants.TerminateR2RStackWalk));
                expressions.Add(I32.Store(0));
            }

            // If there is a wasm return value, push pRet underneath all the call args
            // so that after call_indirect the stack is [pRet, return_value] for the store.
            if (hasWasmReturn)
            {
                expressions.Add(Local.Get(LocalPRet));
            }

            // Param 0: $sp — pointer to the framePointer on the shadow stack
            if (isManaged)
            {
                expressions.Add(Linked.GlobalGet(stackPointer));
            }

            foreach (WasmThunkArg arg in layout.Args)
            {
                int interpOffset = arg.Offset - sizeOfTransitionBlock;

                if (arg.Kind == WasmThunkArgKind.RetBuf)
                {
                    // Pass pRet directly as the retbuf arg
                    expressions.Add(Local.Get(LocalPRet));
                }
                else if (arg.Kind == WasmThunkArgKind.AsyncContinuation)
                {
                    expressions.Add(ptr.Const(0));
                }
                else if (arg.IsIndirectStruct)
                {
                    // Byreference struct — pass a pointer into the incoming pArgs buffer
                    expressions.Add(Local.Get(LocalPArgs));
                    ptr.AddConst(expressions, interpOffset);
                }
                else
                {
                    int slotSize = arg.IsMultiSlot ? WasmLowering.GetMultiSegmentSlotSize(arg.WasmType) : 0;
                    for (int slot = 0; slot < arg.WasmParamCount; slot++)
                    {
                        expressions.Add(Local.Get(LocalPArgs));
                        expressions.Add(Memory.Load(arg.WasmType, (ulong)(interpOffset + (slot * slotSize))));
                    }
                }
            }

            if (isManaged)
            {
                // Last R2R arg: portable entrypoint context
                expressions.Add(Local.Get(LocalPCode));

                // load the actual function index from the portable entrypoint
                expressions.Add(Local.Get(LocalPCode));
                expressions.Add(ptr.Load(0));
            }
            else
            {
                expressions.Add(Local.Get(LocalPCode));
            }

            expressions.Add(ControlFlow.CallIndirect(targetTypeIndex, 0));

            // Handle wasm return value — pRet is already on the stack under the return value
            if (hasWasmReturn)
            {
                Debug.Assert(targetFuncType.Returns.Types.Length == 1, "Expected exactly one wasm return type");
                WasmValueType returnWasmType = targetFuncType.Returns.Types[0];

                // Stack is [pRet, return_value]. Store consumes [addr, value].
                expressions.Add(Memory.Store(returnWasmType, 0));
            }

            // For struct returns via retbuf the R2R function has already written the struct into
            // pRet, and there is nothing more to do.

            if (isManaged)
            {
                // Restore the stack pointer global
                expressions.Add(Local.Get(localSavedSp));
                expressions.Add(Linked.GlobalSet(stackPointer));
            }

            instructionEncoder.FunctionBody = new WasmFunctionBody(
                GetThunkSignature(factory.Target).FuncType,
                isManaged ? new[] { ptr.ValueType } : Array.Empty<WasmValueType>(),
                expressions.ToArray());
        }

        protected override void EmitCode(NodeFactory factory, ref X64.X64Emitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
        protected override void EmitCode(NodeFactory factory, ref X86.X86Emitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
        protected override void EmitCode(NodeFactory factory, ref ARM.ARMEmitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
        protected override void EmitCode(NodeFactory factory, ref ARM64.ARM64Emitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
        protected override void EmitCode(NodeFactory factory, ref LoongArch64.LoongArch64Emitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
        protected override void EmitCode(NodeFactory factory, ref RiscV64.RiscV64Emitter instructionEncoder, bool relocsOnly) { throw new NotSupportedException(); }
    }
}
