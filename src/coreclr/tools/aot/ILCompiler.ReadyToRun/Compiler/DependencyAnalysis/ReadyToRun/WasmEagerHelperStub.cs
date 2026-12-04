// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;

using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.JitInterface;
using Internal.ReadyToRunConstants;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    /// <summary>
    /// Directly callable stub for a runtime helper that is reached through an eager import cell.
    /// Call sites pass a null portable entrypoint and call the stub directly; the stub loads the
    /// helper's portable entrypoint from the cell and dispatches through it, which is the sequence
    /// that would otherwise be emitted at every call site.
    /// </summary>
    public class WasmEagerHelperStub : AssemblyStubNode, INodeWithTypeSignature, ISymbolDefinitionNode, ISortableSymbolNode
    {
        private readonly TypeSystemContext _context;
        private readonly ReadyToRunHelper _helper;
        private readonly Import _helperCell;
        private readonly WasmSignature _signature;
        private readonly WasmTypeNode _typeNode;

        public WasmEagerHelperStub(NodeFactory factory, ReadyToRunHelper helper, WasmSignature signature)
        {
            _context = factory.TypeSystemContext;
            _helper = helper;
            _helperCell = factory.GetReadyToRunHelperCell(helper);
            _signature = signature;
            _typeNode = factory.WasmTypeNode(signature);
        }

        public override bool StaticDependenciesAreComputed => true;

        public override bool IsShareable => false;

        public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.TextSection;

        MethodSignature INodeWithTypeSignature.Signature => WasmLowering.RaiseSignature(_signature, _context);
        bool INodeWithTypeSignature.IsUnmanagedCallersOnly => false;
        bool INodeWithTypeSignature.IsAsyncCall => false;
        bool INodeWithTypeSignature.HasGenericContextArg => false;

        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            sb.Append("WasmEagerHelperStub->"u8);
            _helperCell.AppendMangledName(nameMangler, sb);
        }

        protected override string GetName(NodeFactory factory)
        {
            Utf8StringBuilder sb = new Utf8StringBuilder();
            AppendMangledName(factory.NameMangler, sb);
            return sb.ToString();
        }

        public override int ClassCode => 1209384712;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            return ((int)_helper).CompareTo((int)((WasmEagerHelperStub)other)._helper);
        }

        protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
        {
            Debug.Assert(!instructionEncoder.Is64Bit);

            ReadOnlySpan<WasmValueType> parameters = _signature.FuncType.Params.Types;
            int portableEntrypointIndex = parameters.Length - 1;

            List<WasmExpr> expressions = new List<WasmExpr>(parameters.Length + 8);

            // Forward $sp and the helper arguments.
            for (int i = 0; i < portableEntrypointIndex; i++)
            {
                expressions.Add(Local.Get(i));
            }

            // The incoming portable entrypoint is null; pass the helper's instead, and
            // dispatch through it.
            expressions.Add(Global.Get(WebCilObjectWriter.ImageBaseGlobalIndex));
            expressions.Add(I32.LoadWithRVAOffset(_helperCell));
            expressions.Add(Local.Tee(portableEntrypointIndex));
            expressions.Add(Local.Get(portableEntrypointIndex));
            expressions.Add(I32.Load(0));
            expressions.Add(ControlFlow.CallIndirect(_typeNode, 0));

            instructionEncoder.FunctionBody = new WasmFunctionBody(_typeNode.Type, expressions.ToArray());
        }

        protected override void EmitCode(NodeFactory factory, ref X64.X64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref X86.X86Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref ARM.ARMEmitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref ARM64.ARM64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref LoongArch64.LoongArch64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref RiscV64.RiscV64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
    }
}
