// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using ILCompiler.DependencyAnalysisFramework;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis.ReadyToRun;

internal sealed class DeferredWasmCallNode : SortableDependencyNode, IMethodCodeNodeWithTypeSignature
{
    internal DeferredWasmCallNode(DelayLoadMethodImport fallback, WasmTypeNode signature = null)
    {
        Fallback = fallback;
        Signature = signature;
    }

    internal DelayLoadMethodImport Fallback { get; }
    internal WasmTypeNode Signature { get; }
    internal MethodWithGCInfo Target => Fallback.MethodCodeNode;
    public MethodDesc Method => Target.Method;
    public int Offset => 0;
    public bool RepresentsIndirectionCell => false;
    public override int ClassCode => 1932831984;
    public override bool InterestingForDynamicDependencyAnalysis => false;
    public override bool HasDynamicDependencies => false;
    public override bool HasConditionalStaticDependencies => false;
    public override bool StaticDependenciesAreComputed => true;

    public override void AddStaticDependencies(DependencySink sink, NodeFactory factory)
    {
        sink.Add(Target, "Deferred Wasm call discovery");
        Fallback.Signature.AddStaticDependencies(sink, factory);
    }

    protected override string GetName(NodeFactory factory) => $"Deferred Wasm call: {Method}";
    public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder builder) => Fallback.AppendMangledName(nameMangler, builder);
    public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
    {
        DeferredWasmCallNode otherCall = (DeferredWasmCallNode)other;
        int result = comparer.Compare(Fallback, otherCall.Fallback);
        return result != 0 ? result : comparer.Compare(Signature, otherCall.Signature);
    }
    public override void AddConditionalDependencies(DependencySink sink, NodeFactory factory) { }
    public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> nodes, int firstNode, DependencySink sink, NodeFactory factory) { }
}
