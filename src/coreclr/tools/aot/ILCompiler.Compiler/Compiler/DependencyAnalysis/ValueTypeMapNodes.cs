// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;

using ILCompiler.DependencyAnalysisFramework;
using Internal.NativeFormat;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis
{
    internal interface IValueExternalTypeMapNode : IDependencyNode<NodeFactory>, ISortableNode
    {
        TypeDesc TargetType { get; }
        TypeDesc ValueType { get; }
        Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences);
        IValueExternalTypeMapNode ToAnalysisBasedNode(NodeFactory factory);
    }

    internal interface IValueProxyTypeMapNode : IDependencyNode<NodeFactory>, ISortableNode
    {
        TypeDesc TargetType { get; }
        TypeDesc ValueType { get; }
        Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences);
        IValueProxyTypeMapNode ToAnalysisBasedNode(NodeFactory factory);
    }

    internal sealed class ValueExternalTypeMapObjectNode(
        TypeMapManager manager,
        INativeFormatTypeReferenceProvider externalReferences) : ObjectNode, ISymbolDefinitionNode
    {
        public override bool ShouldSkipEmittingObjectNode(NodeFactory factory) => !manager.HasValueExternalTypeMaps;

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            if (relocsOnly)
                return new ObjectData(Array.Empty<byte>(), Array.Empty<Relocation>(), 1, [this]);

            NativeWriter writer = new NativeWriter();
            VertexHashtable mapHashTable = new VertexHashtable();
            Section section = writer.NewSection();
            section.Place(mapHashTable);

            foreach (IValueExternalTypeMapNode mapNode in manager.GetValueExternalTypeMaps())
            {
                uint hash = (uint)ValueTypeMapSupport.ComputeValueMapHashCode(mapNode.TargetType, mapNode.ValueType);
                mapHashTable.Append(hash, mapNode.CreateTypeMap(factory, writer, section, externalReferences));
            }

            return new ObjectData(writer.Save(), Array.Empty<Relocation>(), 1, [this]);
        }

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer) => 0;

        public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
            => sb.Append(nameMangler.CompilationUnitPrefix).Append("__value_external_type_map__"u8);

        public int Offset => 0;
        public override bool IsShareable => false;
        public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
        protected internal override int Phase => (int)ObjectNodePhase.Ordered;
        public override int ClassCode => (int)ObjectNodeOrder.ValueExternalTypeMapObjectNode;
        public override bool StaticDependenciesAreComputed => true;
        protected override string GetName(NodeFactory context) => "Value External Type Map Hash Table";
    }

    internal sealed class ValueProxyTypeMapObjectNode(
        TypeMapManager manager,
        INativeFormatTypeReferenceProvider externalReferences) : ObjectNode, ISymbolDefinitionNode
    {
        public override bool ShouldSkipEmittingObjectNode(NodeFactory factory) => !manager.HasValueProxyTypeMaps;

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            if (relocsOnly)
                return new ObjectData(Array.Empty<byte>(), Array.Empty<Relocation>(), 1, [this]);

            NativeWriter writer = new NativeWriter();
            VertexHashtable mapHashTable = new VertexHashtable();
            Section section = writer.NewSection();
            section.Place(mapHashTable);

            foreach (IValueProxyTypeMapNode mapNode in manager.GetValueProxyTypeMaps())
            {
                uint hash = (uint)ValueTypeMapSupport.ComputeValueMapHashCode(mapNode.TargetType, mapNode.ValueType);
                mapHashTable.Append(hash, mapNode.CreateTypeMap(factory, writer, section, externalReferences));
            }

            return new ObjectData(writer.Save(), Array.Empty<Relocation>(), 1, [this]);
        }

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer) => 0;

        public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
            => sb.Append(nameMangler.CompilationUnitPrefix).Append("__value_proxy_type_map__"u8);

        public int Offset => 0;
        public override bool IsShareable => false;
        public override ObjectNodeSection GetSection(NodeFactory factory) => ObjectNodeSection.ReadOnlyDataSection;
        protected internal override int Phase => (int)ObjectNodePhase.Ordered;
        public override int ClassCode => (int)ObjectNodeOrder.ValueProxyTypeMapObjectNode;
        public override bool StaticDependenciesAreComputed => true;
        protected override string GetName(NodeFactory context) => "Value Proxy Type Map Hash Table";
    }

    internal sealed class ValueTypeMapClauseGateNode(IEETypeNode[] conditionNodes, object targetDependency, int conditionIndex)
        : DependencyNodeCore<NodeFactory>
    {
        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => true;
        public override bool StaticDependenciesAreComputed => true;

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context) { }

        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context)
        {
            IEETypeNode currentCondition = conditionNodes[conditionIndex];
            object nextNode = conditionIndex + 1 < conditionNodes.Length
                ? new ValueTypeMapClauseGateNode(conditionNodes, targetDependency, conditionIndex + 1)
                : targetDependency;

            sink.Add(new CombinedDependencyListEntry(nextNode, currentCondition, "Multi-target type map clause gate"));
        }

        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Value type map clause gate ({conditionIndex}/{conditionNodes.Length})";
    }

    internal sealed class ValueExternalTypeMapNode(
        UsageBasedTypeMapManager manager,
        TypeDesc targetType,
        TypeDesc valueType,
        IReadOnlyList<ValueExternalTypeMapEntry> entries) : SortableDependencyNode, IValueExternalTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => true;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827351;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueExternalTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Value external type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Value external type map value type");

            for (int i = 0; i < entries.Count; i++)
            {
                ValueExternalTypeMapEntry entry = entries[i];
                if (HasUnconditionalClause(entry.TrimTargetClauses))
                {
                    object dep = manager.GetValueEvaluation(context, entry.Method).GetDependencyNode(context, TargetType, ValueType, isProxy: false);
                    sink.Add(dep, "Unconditional value external type map entry");
                }
            }
        }

        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                ValueExternalTypeMapEntry entry = entries[i];
                if (HasUnconditionalClause(entry.TrimTargetClauses))
                {
                    continue;
                }

                object dep = manager.GetValueEvaluation(context, entry.Method).GetDependencyNode(context, TargetType, ValueType, isProxy: false);
                for (int c = 0; c < entry.TrimTargetClauses.Count; c++)
                {
                    TypeDesc[] clause = entry.TrimTargetClauses[c];
                    Debug.Assert(clause.Length > 0);

                    IEETypeNode[] conditionNodes = new IEETypeNode[clause.Length];
                    for (int t = 0; t < clause.Length; t++)
                    {
                        IEETypeNode condNode = RuntimeConstructableTypeDependencies.GetEffectiveTrimTargetType(context, clause[t], conditionConstructed: false);
                        conditionNodes[t] = condNode;
                        RuntimeConstructableTypeDependencies.AddTypeLoaderDependencies(sink, context, condNode, "Value external type map trim target");
                    }

                    object firstTarget = conditionNodes.Length == 1
                        ? dep
                        : new ValueTypeMapClauseGateNode(conditionNodes, dep, conditionIndex: 1);

                    sink.Add(new CombinedDependencyListEntry(firstTarget, conditionNodes[0], "Conditional value external type map entry"));
                }
            }
        }

        private static bool HasUnconditionalClause(List<TypeDesc[]> clauses)
        {
            for (int i = 0; i < clauses.Count; i++)
            {
                if (clauses[i].Length == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsEntryMarked(NodeFactory factory, List<TypeDesc[]> clauses)
        {
            for (int c = 0; c < clauses.Count; c++)
            {
                TypeDesc[] clause = clauses[c];
                bool allMarked = true;
                for (int t = 0; t < clause.Length; t++)
                {
                    if (!RuntimeConstructableTypeDependencies.GetEffectiveTrimTargetType(factory, clause[t], conditionConstructed: false).Marked)
                    {
                        allMarked = false;
                        break;
                    }
                }

                if (allMarked)
                {
                    return true;
                }
            }

            return false;
        }

        private ImmutableArray<(string Key, ValueTypeMapEvaluation Evaluation)> GetMarkedEvaluations(NodeFactory factory)
        {
            var builder = ImmutableArray.CreateBuilder<(string, ValueTypeMapEvaluation)>();
            for (int i = 0; i < entries.Count; i++)
            {
                ValueExternalTypeMapEntry entry = entries[i];
                if (IsEntryMarked(factory, entry.TrimTargetClauses))
                {
                    builder.Add((entry.Key, manager.GetValueEvaluation(factory, entry.Method)));
                }
            }

            return builder.ToImmutable();
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
        {
            VertexHashtable hashTable = new VertexHashtable();
            Dictionary<MethodDesc, int> ranks = ValueTypeMapSupport.GetRanks(factory, TargetType, ValueType, isProxy: false);

            foreach ((string key, ValueTypeMapEvaluation evaluation) in GetMarkedEvaluations(factory))
            {
                Vertex keyVertex = writer.GetStringConstant(key);
                Vertex dataVertex = writer.GetUnsignedConstant(ValueTypeMapSupport.EncodeEntryValue(factory, evaluation, ranks));
                Vertex entryVertex = writer.GetTuple(keyVertex, dataVertex);
                hashTable.Append((uint)TypeHashingAlgorithms.ComputeNameHashCode(key), section.Place(entryVertex));
            }

            return section.Place(ValueTypeMapSupport.CreateMapHeader(factory, writer, externalReferences, TargetType, ValueType, isProxy: false, hashTable));
        }

        public IValueExternalTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new AnalyzedValueExternalTypeMapNode(TargetType, ValueType, GetMarkedEvaluations(factory));

        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Value external type map: ({TargetType}, {ValueType})";
    }

    internal sealed class AnalyzedValueExternalTypeMapNode(
        TypeDesc targetType,
        TypeDesc valueType,
        ImmutableArray<(string Key, ValueTypeMapEvaluation Evaluation)> entries) : SortableDependencyNode, IValueExternalTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => false;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827352;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueExternalTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Analyzed value external type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Analyzed value external type map value type");

            foreach ((_, ValueTypeMapEvaluation evaluation) in entries)
            {
                sink.Add(evaluation.GetDependencyNode(context, TargetType, ValueType, isProxy: false), "Analyzed value external type map entry");
            }
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
        {
            VertexHashtable hashTable = new VertexHashtable();
            Dictionary<MethodDesc, int> ranks = ValueTypeMapSupport.GetRanks(factory, TargetType, ValueType, isProxy: false);

            foreach ((string key, ValueTypeMapEvaluation evaluation) in entries)
            {
                Vertex keyVertex = writer.GetStringConstant(key);
                Vertex dataVertex = writer.GetUnsignedConstant(ValueTypeMapSupport.EncodeEntryValue(factory, evaluation, ranks));
                Vertex entryVertex = writer.GetTuple(keyVertex, dataVertex);
                hashTable.Append((uint)TypeHashingAlgorithms.ComputeNameHashCode(key), section.Place(entryVertex));
            }

            return section.Place(ValueTypeMapSupport.CreateMapHeader(factory, writer, externalReferences, TargetType, ValueType, isProxy: false, hashTable));
        }

        public IValueExternalTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new AnalyzedValueExternalTypeMapNode(TargetType, ValueType, entries);
        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context) { }
        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Analyzed value external type map: ({TargetType}, {ValueType})";
    }

    internal sealed class InvalidValueExternalTypeMapNode(TypeDesc targetType, TypeDesc valueType, MethodDesc throwingMethodStub)
        : SortableDependencyNode, IValueExternalTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => false;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827353;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueExternalTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Invalid value external type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Invalid value external type map value type");
            sink.Add(context.MethodEntrypoint(throwingMethodStub), "Invalid value external type map stub");
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
            => section.Place(ValueTypeMapSupport.CreateInvalidMapHeader(writer, externalReferences, TargetType, ValueType, throwingMethodStub));

        public IValueExternalTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new InvalidValueExternalTypeMapNode(TargetType, ValueType, throwingMethodStub);
        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context) { }
        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Invalid value external type map: ({TargetType}, {ValueType})";
    }

    internal sealed class ValueProxyTypeMapNode(
        UsageBasedTypeMapManager manager,
        TypeDesc targetType,
        TypeDesc valueType,
        IReadOnlyList<ValueProxyTypeMapEntry> entries) : SortableDependencyNode, IValueProxyTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => true;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827354;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueProxyTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Value proxy type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Value proxy type map value type");
        }

        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                ValueProxyTypeMapEntry entry = entries[i];
                IEETypeNode sourceNode = context.MaximallyConstructableType(entry.SourceType);
                RuntimeConstructableTypeDependencies.AddTypeLoaderDependencies(sink, context, sourceNode, "Value proxy type map source");

                object dep = manager.GetValueEvaluation(context, entry.Method).GetDependencyNode(context, TargetType, ValueType, isProxy: true);

                if (HasUnconditionalClause(entry.TrimTargetClauses))
                {
                    sink.Add(new CombinedDependencyListEntry(dep, sourceNode, "Value proxy type map entry"));
                    continue;
                }

                for (int c = 0; c < entry.TrimTargetClauses.Count; c++)
                {
                    TypeDesc[] clause = entry.TrimTargetClauses[c];
                    IEETypeNode[] conditionNodes = new IEETypeNode[clause.Length + 1];
                    conditionNodes[0] = sourceNode;
                    for (int t = 0; t < clause.Length; t++)
                    {
                        IEETypeNode condNode = RuntimeConstructableTypeDependencies.GetEffectiveTrimTargetType(context, clause[t], conditionConstructed: false);
                        conditionNodes[t + 1] = condNode;
                        RuntimeConstructableTypeDependencies.AddTypeLoaderDependencies(sink, context, condNode, "Value proxy type map trim target");
                    }

                    var gate = new ValueTypeMapClauseGateNode(conditionNodes, dep, conditionIndex: 1);
                    sink.Add(new CombinedDependencyListEntry(gate, sourceNode, "Conditional value proxy type map entry"));
                }
            }
        }

        private static bool HasUnconditionalClause(List<TypeDesc[]> clauses)
        {
            for (int i = 0; i < clauses.Count; i++)
            {
                if (clauses[i].Length == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsEntryMarked(NodeFactory factory, TypeDesc sourceType, List<TypeDesc[]> clauses)
        {
            if (!factory.MaximallyConstructableType(sourceType).Marked)
            {
                return false;
            }

            for (int c = 0; c < clauses.Count; c++)
            {
                TypeDesc[] clause = clauses[c];
                bool allMarked = true;
                for (int t = 0; t < clause.Length; t++)
                {
                    if (!RuntimeConstructableTypeDependencies.GetEffectiveTrimTargetType(factory, clause[t], conditionConstructed: false).Marked)
                    {
                        allMarked = false;
                        break;
                    }
                }

                if (allMarked)
                {
                    return true;
                }
            }

            return false;
        }

        private ImmutableArray<(TypeDesc SourceType, ValueTypeMapEvaluation Evaluation)> GetMarkedEvaluations(NodeFactory factory)
        {
            var builder = ImmutableArray.CreateBuilder<(TypeDesc, ValueTypeMapEvaluation)>();
            for (int i = 0; i < entries.Count; i++)
            {
                ValueProxyTypeMapEntry entry = entries[i];
                if (IsEntryMarked(factory, entry.SourceType, entry.TrimTargetClauses))
                {
                    builder.Add((entry.SourceType, manager.GetValueEvaluation(factory, entry.Method)));
                }
            }

            return builder.ToImmutable();
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
        {
            VertexHashtable hashTable = new VertexHashtable();
            Dictionary<MethodDesc, int> ranks = ValueTypeMapSupport.GetRanks(factory, TargetType, ValueType, isProxy: true);

            foreach ((TypeDesc sourceType, ValueTypeMapEvaluation evaluation) in GetMarkedEvaluations(factory))
            {
                Vertex keyVertex = externalReferences.EncodeReferenceToType(writer, sourceType, null);
                Vertex dataVertex = writer.GetUnsignedConstant(ValueTypeMapSupport.EncodeEntryValue(factory, evaluation, ranks));
                Vertex entryVertex = writer.GetTuple(keyVertex, dataVertex);
                hashTable.Append((uint)sourceType.GetHashCode(), section.Place(entryVertex));
            }

            return section.Place(ValueTypeMapSupport.CreateMapHeader(factory, writer, externalReferences, TargetType, ValueType, isProxy: true, hashTable));
        }

        public IValueProxyTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new AnalyzedValueProxyTypeMapNode(TargetType, ValueType, GetMarkedEvaluations(factory));

        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Value proxy type map: ({TargetType}, {ValueType})";
    }

    internal sealed class AnalyzedValueProxyTypeMapNode(
        TypeDesc targetType,
        TypeDesc valueType,
        ImmutableArray<(TypeDesc SourceType, ValueTypeMapEvaluation Evaluation)> entries) : SortableDependencyNode, IValueProxyTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => false;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827355;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueProxyTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Analyzed value proxy type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Analyzed value proxy type map value type");

            foreach ((TypeDesc sourceType, ValueTypeMapEvaluation evaluation) in entries)
            {
                sink.Add(context.MaximallyConstructableType(sourceType), "Analyzed value proxy type map source");
                sink.Add(evaluation.GetDependencyNode(context, TargetType, ValueType, isProxy: true), "Analyzed value proxy type map entry");
            }
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
        {
            VertexHashtable hashTable = new VertexHashtable();
            Dictionary<MethodDesc, int> ranks = ValueTypeMapSupport.GetRanks(factory, TargetType, ValueType, isProxy: true);

            foreach ((TypeDesc sourceType, ValueTypeMapEvaluation evaluation) in entries)
            {
                Vertex keyVertex = externalReferences.EncodeReferenceToType(writer, sourceType, null);
                Vertex dataVertex = writer.GetUnsignedConstant(ValueTypeMapSupport.EncodeEntryValue(factory, evaluation, ranks));
                Vertex entryVertex = writer.GetTuple(keyVertex, dataVertex);
                hashTable.Append((uint)sourceType.GetHashCode(), section.Place(entryVertex));
            }

            return section.Place(ValueTypeMapSupport.CreateMapHeader(factory, writer, externalReferences, TargetType, ValueType, isProxy: true, hashTable));
        }

        public IValueProxyTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new AnalyzedValueProxyTypeMapNode(TargetType, ValueType, entries);
        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context) { }
        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Analyzed value proxy type map: ({TargetType}, {ValueType})";
    }

    internal sealed class InvalidValueProxyTypeMapNode(TypeDesc targetType, TypeDesc valueType, MethodDesc throwingMethodStub)
        : SortableDependencyNode, IValueProxyTypeMapNode
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;

        public override bool InterestingForDynamicDependencyAnalysis => false;
        public override bool HasDynamicDependencies => false;
        public override bool HasConditionalStaticDependencies => false;
        public override bool StaticDependenciesAreComputed => true;
        public override int ClassCode => -1194827356;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (IValueProxyTypeMapNode)other;
            int cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(context.NecessaryTypeSymbol(TargetType), "Invalid value proxy type map target type");
            sink.Add(context.NecessaryTypeSymbol(ValueType), "Invalid value proxy type map value type");
            sink.Add(context.MethodEntrypoint(throwingMethodStub), "Invalid value proxy type map stub");
        }

        public Vertex CreateTypeMap(NodeFactory factory, NativeWriter writer, Section section, INativeFormatTypeReferenceProvider externalReferences)
            => section.Place(ValueTypeMapSupport.CreateInvalidMapHeader(writer, externalReferences, TargetType, ValueType, throwingMethodStub));

        public IValueProxyTypeMapNode ToAnalysisBasedNode(NodeFactory factory)
            => new InvalidValueProxyTypeMapNode(TargetType, ValueType, throwingMethodStub);
        public override void AddConditionalDependencies(DependencySink sink, NodeFactory context) { }
        public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
        protected override string GetName(NodeFactory context) => $"Invalid value proxy type map: ({TargetType}, {ValueType})";
    }

    internal sealed class TypeMapValueArrayNode(TypeDesc targetType, TypeDesc valueType, bool isProxy)
        : ArrayOfEmbeddedDataNode<TypeMapValueDataNode>(mangledName: null, new Comparer())
    {
        public TypeDesc TargetType => targetType;
        public TypeDesc ValueType => valueType;
        public bool IsProxy => isProxy;

        public override int ClassCode => 1295347712;

        protected internal override int Phase => (int)ObjectNodePhase.Unordered;

        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            Utf8String targetName = nameMangler.GetMangledTypeName(TargetType);
            Utf8String valueName = nameMangler.GetMangledTypeName(ValueType);
            sb.Append(nameMangler.CompilationUnitPrefix)
              .Append(IsProxy ? "__type_map_values_proxy_"u8 : "__type_map_values_external_"u8)
              .Append(targetName.Length)
              .Append('_')
              .Append(targetName)
              .Append('_')
              .Append(valueName.Length)
              .Append('_')
              .Append(valueName);
        }

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            var otherNode = (TypeMapValueArrayNode)other;
            int cmp = IsProxy.CompareTo(otherNode.IsProxy);
            if (cmp != 0)
                return cmp;
            cmp = comparer.Compare(TargetType, otherNode.TargetType);
            return cmp != 0 ? cmp : comparer.Compare(ValueType, otherNode.ValueType);
        }

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly)
        {
            ObjectData data = base.GetData(factory, relocsOnly);
            int valueAlignment = ValueType.IsValueType ? ((DefType)ValueType).InstanceFieldAlignment.AsInt : factory.Target.PointerSize;
            int alignment = Math.Max(data.Alignment, valueAlignment);
            return alignment == data.Alignment
                ? data
                : new ObjectData(data.Data, data.Relocs, alignment, data.DefinedSymbols);
        }

        public override ObjectNodeSection GetSection(NodeFactory factory)
            => factory.Target.IsWindows ? ObjectNodeSection.ReadOnlyDataSection : ObjectNodeSection.DataSection;

        public List<TypeMapValueDataNode> GetSortedNodes()
        {
            List<TypeMapValueDataNode> nodes = new List<TypeMapValueDataNode>();
            foreach (TypeMapValueDataNode node in NodesList)
            {
                nodes.Add(node);
            }

            nodes.Sort(new Comparer());
            return nodes;
        }

        private sealed class Comparer : IComparer<TypeMapValueDataNode>
        {
            public int Compare(TypeMapValueDataNode x, TypeMapValueDataNode y)
                => CompilerComparer.Instance.Compare(x.Method, y.Method);
        }
    }

    internal sealed class TypeMapValueDataNode(TypeMapValueArrayNode array, ValueTypeMapEvaluation evaluation) : EmbeddedObjectNode
    {
        private readonly TypeMapValueArrayNode _array = array;

        public MethodDesc Method => evaluation.Method;

        public override bool StaticDependenciesAreComputed => true;

        protected override string GetName(NodeFactory factory) => $"Type map value data of {evaluation.ValueType} for {evaluation.Method} in {_array.GetMangledName(factory.NameMangler)}";

        public override void AddStaticDependencies(DependencySink sink, NodeFactory factory)
        {
            sink.Add(_array, "Array of type map values");

            ObjectDataBuilder builder = new ObjectDataBuilder(factory, relocsOnly: true);
            evaluation.Data.WriteFieldData(ref builder, factory);
            foreach (Relocation reloc in builder.ToObjectData().Relocs)
            {
                sink.Add(reloc.Target, "Reference in type map value data");
            }
        }

        protected override void OnMarked(NodeFactory factory)
        {
            _array.AddEmbeddedObject(this);
        }

        public override void EncodeData(ref ObjectDataBuilder dataBuilder, NodeFactory factory, bool relocsOnly)
        {
            int start = dataBuilder.CountBytes;
            evaluation.Data.WriteFieldData(ref dataBuilder, factory);
            Debug.Assert(dataBuilder.CountBytes - start == evaluation.ValueType.GetElementSize().AsInt);
        }

        public override int ClassCode => 1730182549;

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            TypeMapValueDataNode otherNode = (TypeMapValueDataNode)other;
            int result = comparer.Compare(_array, otherNode._array);
            return result != 0 ? result : comparer.Compare(Method, otherNode.Method);
        }
    }
}
