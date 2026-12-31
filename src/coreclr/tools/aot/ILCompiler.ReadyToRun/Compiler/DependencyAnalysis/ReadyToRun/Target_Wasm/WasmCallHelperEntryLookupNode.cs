// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.JitInterface;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    /// <summary>
    /// <c>void* (const char* name, const Entry* entries, size_t count)</c>: searches one
    /// <c>Entry { const char* name; const void* method; }</c> table of the call helper object, with
    /// the same linear search as <c>minipal_resolve_dllimport</c>.
    /// </summary>
    /// <remarks>The P/Invoke and QCall resolvers share one instance, from <see cref="NodeFactory.WasmCallHelperEntryLookup"/>.</remarks>
    public sealed class WasmCallHelperEntryLookupNode : AssemblyStubNode, INodeWithTypeSignature, ISortableSymbolNode
    {
        private const int Name = 0, Entries = 1, Count = 2;
        private static readonly Utf8String s_name = new Utf8String("__callhelpers_pinvoke_resolve");

        private readonly MethodSignature _signature;
        private readonly MethodSignature _strcmpSignature;

        public WasmCallHelperEntryLookupNode(NodeFactory factory)
        {
            TypeSystemContext context = factory.TypeSystemContext;
            TypeDesc pointer = context.GetWellKnownType(factory.Target.PointerSize == 8 ? WellKnownType.Int64 : WellKnownType.Int32);
            _signature = new MethodSignature(MethodSignatureFlags.Static, 0, pointer, [pointer, pointer, pointer]);
            _strcmpSignature = new MethodSignature(MethodSignatureFlags.Static, 0, context.GetWellKnownType(WellKnownType.Int32), [pointer, pointer]);
        }

        MethodSignature INodeWithTypeSignature.Signature => _signature;
        bool INodeWithTypeSignature.IsUnmanagedCallersOnly => true;
        bool INodeWithTypeSignature.IsAsyncCall => false;
        bool INodeWithTypeSignature.HasGenericContextArg => false;

        public override int ClassCode => 1528410273;

        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb) => sb.Append(s_name);

        protected override string GetName(NodeFactory factory) => s_name.ToString();

        // There is one instance per factory.
        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer) => 0;

        protected override void EmitCode(NodeFactory factory, ref WasmEmitter instructionEncoder, bool relocsOnly)
        {
            var ptr = new WasmPointerType(factory.Target);
            ulong targetOffset = (ulong)ptr.Size;
            int entrySize = ptr.Size * 2;
            ExternFunctionSymbolNode strcmp = factory.ExternFunctionSymbol(new Utf8String("strcmp"), _strcmpSignature);

            instructionEncoder.FunctionBody = new WasmFunctionBody(WasmLowering.GetSignature(this).FuncType,
            [
                Block.Begin(WasmBlockType.Empty),
                Block.Loop(WasmBlockType.Empty),
                Local.Get(Count), ptr.Eqz, Linked.BrIf(1),
                Local.Get(Name), Local.Get(Entries), ptr.Load(0), ControlFlow.Call(strcmp), I32.Eqz,
                Block.If(WasmBlockType.Empty),
                Local.Get(Entries), ptr.Load(targetOffset), Linked.Return,
                Block.End,
                Local.Get(Entries), ptr.Const(entrySize), ptr.Add, Local.Set(Entries),
                Local.Get(Count), ptr.Const(1), ptr.Sub, Local.Set(Count),
                Linked.Br(0),
                Block.End,
                Block.End,
                ptr.Const(0),
            ]);
        }

        protected override void EmitCode(NodeFactory factory, ref X64.X64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref X86.X86Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref ARM.ARMEmitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref ARM64.ARM64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref LoongArch64.LoongArch64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
        protected override void EmitCode(NodeFactory factory, ref RiscV64.RiscV64Emitter instructionEncoder, bool relocsOnly) => throw new NotSupportedException();
    }
}
