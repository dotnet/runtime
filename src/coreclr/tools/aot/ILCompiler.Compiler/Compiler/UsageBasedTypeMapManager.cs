// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using Internal.IL;
using Internal.IL.Stubs;
using Internal.Runtime;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using static ILCompiler.TypeMapMetadata;

namespace ILCompiler
{
    public sealed class UsageBasedTypeMapManager : TypeMapManager
    {
        private sealed class AllTypeMapsNode(TypeMapMetadata typeMapState) : DependencyNodeCore<NodeFactory>
        {
            public override bool InterestingForDynamicDependencyAnalysis => false;

            public override bool HasDynamicDependencies => false;

            public override bool HasConditionalStaticDependencies => true;

            public override bool StaticDependenciesAreComputed => true;

            public override void AddConditionalDependencies(DependencySink sink, NodeFactory context)
            {
                foreach ((TypeDesc typeMapGroup, TypeMapMetadata.Map typeMap) in typeMapState.Maps)
                {
                    sink.Add(new CombinedDependencyListEntry(GetExternalTypeMapNode(typeMapGroup, typeMap), context.ExternalTypeMapRequest(typeMapGroup), "ExternalTypeMap"));
                    sink.Add(new CombinedDependencyListEntry(GetProxyTypeMapNode(typeMapGroup, typeMap), context.ProxyTypeMapRequest(typeMapGroup), "ProxyTypeMap"));
                }
            }

            public override void AddStaticDependencies(DependencySink sink, NodeFactory context) { }
            public override void SearchDynamicDependencies(List<DependencyNodeCore<NodeFactory>> markedNodes, int firstNode, DependencySink sink, NodeFactory context) { }
            protected override string GetName(NodeFactory context) => $"Type maps root node: {typeMapState.DiagnosticName}";

            private static IExternalTypeMapNode GetExternalTypeMapNode(TypeDesc typeMapGroup, IExternalTypeMap map)
            {
                return map.ThrowingMethodStub is not null
                    ? new InvalidExternalTypeMapNode(typeMapGroup, map.ThrowingMethodStub)
                    : new ExternalTypeMapNode(typeMapGroup, map.TypeMap);
            }

            private static IProxyTypeMapNode GetProxyTypeMapNode(TypeDesc typeMapGroup, IProxyTypeMap map)
            {
                return map.ThrowingMethodStub is not null
                    ? new InvalidProxyTypeMapNode(typeMapGroup, map.ThrowingMethodStub)
                    : new ProxyTypeMapNode(typeMapGroup, map.TypeMap);
            }
        }

        private readonly HashSet<TypeDesc> _requestedExternalTypeMaps = [];
        private readonly HashSet<TypeDesc> _requestedProxyTypeMaps = [];
        private readonly SortedSet<IExternalTypeMapNode> _externalTypeMaps = new SortedSet<IExternalTypeMapNode>(CompilerComparer.Instance);
        private readonly SortedSet<IProxyTypeMapNode> _proxyTypeMaps = new SortedSet<IProxyTypeMapNode>(CompilerComparer.Instance);
        private readonly SortedSet<IValueExternalTypeMapNode> _valueExternalTypeMaps = new SortedSet<IValueExternalTypeMapNode>(CompilerComparer.Instance);
        private readonly SortedSet<IValueProxyTypeMapNode> _valueProxyTypeMaps = new SortedSet<IValueProxyTypeMapNode>(CompilerComparer.Instance);
        private readonly ConcurrentDictionary<MethodDesc, ValueTypeMapEvaluation> _valueEvaluations = new ConcurrentDictionary<MethodDesc, ValueTypeMapEvaluation>();

        private readonly TypeMapMetadata _typeMaps;
        private readonly Logger _logger;

        public UsageBasedTypeMapManager(TypeMapMetadata state, Logger logger = null)
        {
            _typeMaps = state;
            _logger = logger;
        }

        protected override bool IsEmpty => _typeMaps.IsEmpty;

        internal bool HasValueExternalTypeMaps => _valueExternalTypeMaps.Count > 0;
        internal bool HasValueProxyTypeMaps => _valueProxyTypeMaps.Count > 0;

        internal IEnumerable<IValueExternalTypeMapNode> GetValueExternalTypeMaps() => _valueExternalTypeMaps;
        internal IEnumerable<IValueProxyTypeMapNode> GetValueProxyTypeMaps() => _valueProxyTypeMaps;

        internal ValueTypeMapEvaluation GetValueEvaluation(NodeFactory factory, MethodDesc method)
        {
            return _valueEvaluations.GetOrAdd(method, m =>
            {
                ValueTypeMapEvaluation evaluation = ValueTypeMapSupport.Evaluate(factory, m);
                if (evaluation.FallbackReason is not null && _logger is { IsVerbose: true })
                {
                    _logger.LogMessage($"Type map value method '{m}' is not evaluated at compile time: {evaluation.FallbackReason}");
                }

                return evaluation;
            });
        }

        internal IValueExternalTypeMapNode CreateValueExternalTypeMapNode(NodeFactory factory, TypeDesc targetType, TypeDesc valueType)
        {
            ValueTypeMapScanResult<ValueExternalTypeMapEntry> result = ValueTypeMapScanner.ScanExternal(targetType, valueType, factory.TypeSystemContext.GeneratedAssembly);
            return result.ThrowingMethodStub is not null
                ? new InvalidValueExternalTypeMapNode(targetType, valueType, result.ThrowingMethodStub)
                : new ValueExternalTypeMapNode(this, targetType, valueType, result.Entries);
        }

        internal IValueProxyTypeMapNode CreateValueProxyTypeMapNode(NodeFactory factory, TypeDesc targetType, TypeDesc valueType)
        {
            ValueTypeMapScanResult<ValueProxyTypeMapEntry> result = ValueTypeMapScanner.ScanProxy(targetType, valueType, factory.TypeSystemContext.GeneratedAssembly);
            return result.ThrowingMethodStub is not null
                ? new InvalidValueProxyTypeMapNode(targetType, valueType, result.ThrowingMethodStub)
                : new ValueProxyTypeMapNode(this, targetType, valueType, result.Entries);
        }

        public override void AddToReadyToRunHeader(ReadyToRunHeaderNode header, NodeFactory nodeFactory, INativeFormatTypeReferenceProvider commonFixupsTableNode)
        {
            base.AddToReadyToRunHeader(header, nodeFactory, commonFixupsTableNode);
            header.Add(ReadyToRunSectionType.ValueExternalTypeMaps, new ValueExternalTypeMapObjectNode(GetValueExternalTypeMaps, () => HasValueExternalTypeMaps, commonFixupsTableNode));
            header.Add(ReadyToRunSectionType.ValueProxyTypeMaps, new ValueProxyTypeMapObjectNode(GetValueProxyTypeMaps, () => HasValueProxyTypeMaps, commonFixupsTableNode));
        }

        public override void AttachToDependencyGraph(DependencyAnalyzerBase<NodeFactory> graph)
        {
            base.AttachToDependencyGraph(graph);

            graph.NewMarkedNode += Graph_NewMarkedNode;
        }

        private void Graph_NewMarkedNode(DependencyNodeCore<NodeFactory> obj)
        {
            if (obj is IExternalTypeMapNode externalTypeMapNode)
            {
                _externalTypeMaps.Add(externalTypeMapNode);
            }

            if (obj is IProxyTypeMapNode proxyTypeMapNode)
            {
                _proxyTypeMaps.Add(proxyTypeMapNode);
            }

            if (obj is IValueExternalTypeMapNode valueExternalTypeMapNode)
            {
                _valueExternalTypeMaps.Add(valueExternalTypeMapNode);
            }

            if (obj is IValueProxyTypeMapNode valueProxyTypeMapNode)
            {
                _valueProxyTypeMaps.Add(valueProxyTypeMapNode);
            }

            if (obj is ExternalTypeMapRequestNode externalTypeMapRequestNode)
            {
                _requestedExternalTypeMaps.Add(externalTypeMapRequestNode.TypeMapGroup);
            }

            if (obj is ProxyTypeMapRequestNode proxyTypeMapRequestNode)
            {
                _requestedProxyTypeMaps.Add(proxyTypeMapRequestNode.TypeMapGroup);
            }
        }

        internal override IEnumerable<IExternalTypeMapNode> GetExternalTypeMaps()
        {
            List<IExternalTypeMapNode> typeMaps = [.._externalTypeMaps];
            SortedSet<TypeDesc> generatedMaps = new(TypeSystemComparer.Instance);
            foreach (var generatedMap in typeMaps)
            {
                generatedMaps.Add(generatedMap.TypeMapGroup);
            }

            SortedSet<TypeDesc> emptyMapsToGenerate = new SortedSet<TypeDesc>(_requestedExternalTypeMaps, TypeSystemComparer.Instance);
            emptyMapsToGenerate.ExceptWith(generatedMaps);

            foreach (var emptyMap in emptyMapsToGenerate)
            {
                typeMaps.Add(new ExternalTypeMapNode(emptyMap, []));
            }
            return typeMaps;
        }

        internal override IEnumerable<IProxyTypeMapNode> GetProxyTypeMaps()
        {
            List<IProxyTypeMapNode> typeMaps = [.. _proxyTypeMaps];
            SortedSet<TypeDesc> generatedMaps = new(TypeSystemComparer.Instance);
            foreach (var generatedMap in typeMaps)
            {
                generatedMaps.Add(generatedMap.TypeMapGroup);
            }

            SortedSet<TypeDesc> emptyMapsToGenerate = new SortedSet<TypeDesc>(_requestedProxyTypeMaps, TypeSystemComparer.Instance);
            emptyMapsToGenerate.ExceptWith(generatedMaps);

            foreach (var emptyMap in emptyMapsToGenerate)
            {
                typeMaps.Add(new ProxyTypeMapNode(emptyMap, []));
            }
            return typeMaps;
        }

        public override void AddCompilationRoots(IRootingServiceProvider rootProvider)
        {
            if (_typeMaps.IsEmpty)
            {
                return; // No type maps to process
            }

            rootProvider.AddCompilationRoot(new AllTypeMapsNode(_typeMaps), "TypeMapManager");
        }
    }
}
