// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    public class RuntimeFunctionsGCInfoNode : ArrayOfEmbeddedDataNode<MethodGCInfoNode>
    {
        public RuntimeFunctionsGCInfoNode()
            : base("RuntimeFunctionsGCInfo", new EmbeddedObjectNodeComparer(CompilerComparer.Instance))
        {
        }

        public HashSet<MethodGCInfoNode> Deduplicator;
        private ObjectData _wasmData;

        // Deduplicated GC info blobs that the primary module must contain; see SortNodes.
        private HashSet<MethodGCInfoNode> _primaryReferencedBlobs;

        // Offset of the first blob referenced only by auxiliary methods.
        private int _auxiliaryOnlyBlobsStart;

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly)
        {
            if (!factory.Target.IsWasm || relocsOnly)
            {
                return base.GetData(factory, relocsOnly);
            }

            // RuntimeFunctionsTableNode materializes this data early to assign GC-info offsets;
            // the object writer requests it again for emission.
            if (_wasmData is null)
            {
                _wasmData = base.GetData(factory, relocsOnly);
                _auxiliaryOnlyBlobsStart = _wasmData.Data.Length;
                foreach (MethodGCInfoNode node in NodesList)
                {
                    if (!_primaryReferencedBlobs.Contains(node))
                    {
                        _auxiliaryOnlyBlobsStart = node.OffsetFromBeginningOfArray;
                        break;
                    }
                }
            }

            return _wasmData;
        }

        /// <summary>
        /// Returns the byte range of this node's data that an auxiliary module may supply on activation
        /// instead of the primary module: the blobs referenced only by auxiliary methods, which
        /// <see cref="SortNodes"/> places at the end.
        /// </summary>
        public (int Offset, int Length) GetWasmAuxiliaryDeferredRange()
        {
            Debug.Assert(_wasmData is not null);
            return (_auxiliaryOnlyBlobsStart, _wasmData.Data.Length - _auxiliaryOnlyBlobsStart);
        }

        protected override void SortNodes(List<MethodGCInfoNode> nodes, NodeFactory factory)
        {
            // The relocation-only pass during marking does not depend on the order of the blobs.
            if (!factory.Target.IsWasm || !factory.MarkingComplete)
            {
                base.SortNodes(nodes, factory);
                return;
            }

            // Blobs referenced by primary methods must stay in the primary module, as must the blob of
            // the last compiled method: ReadyToRunInfo::RegisterVirtualIPRange decodes the last runtime
            // function's unwind info before any auxiliary module is activated.
            MethodWithGCInfo lastCompiledMethod = factory.EnumerateCompiledMethods().LastOrDefault();
            // Deduplicator is created by the first MethodGCInfoNode, so it is null when no methods are compiled.
            _primaryReferencedBlobs = new HashSet<MethodGCInfoNode>(Deduplicator?.Comparer);
            foreach (MethodGCInfoNode node in nodes)
            {
                if (!node.Method.IsAuxiliary || node.Method == lastCompiledMethod)
                {
                    _primaryReferencedBlobs.Add(node);
                }
            }

            if (nodes.Count < 2)
            {
                return;
            }

            // Frequently reused blobs need small offsets to avoid escape entries and padding in the
            // grouped runtime-functions table. Prefer smaller blobs when reuse counts are equal.
            Dictionary<MethodGCInfoNode, int> duplicationCounts = new Dictionary<MethodGCInfoNode, int>(nodes.Count, Deduplicator.Comparer);
            foreach (MethodGCInfoNode node in nodes)
            {
                duplicationCounts.TryGetValue(node, out int count);
                duplicationCounts[node] = count + 1;
            }

            Dictionary<MethodGCInfoNode, int> frequencies = new Dictionary<MethodGCInfoNode, int>(nodes.Count);
            Dictionary<MethodGCInfoNode, int> sizes = new Dictionary<MethodGCInfoNode, int>(nodes.Count);
            foreach (MethodGCInfoNode node in nodes)
            {
                frequencies.Add(node, duplicationCounts[node]);
                sizes.Add(node, node.GetWasmDataSize());
            }

            // Place the blobs that only auxiliary methods use last so that they form one deferrable range.
            nodes.MergeSort((x, y) =>
            {
                int result = _primaryReferencedBlobs.Contains(y).CompareTo(_primaryReferencedBlobs.Contains(x));
                if (result == 0)
                {
                    result = frequencies[y].CompareTo(frequencies[x]);
                }
                if (result == 0)
                {
                    result = sizes[x].CompareTo(sizes[y]);
                }
                return result != 0 ? result : CompilerComparer.Instance.Compare(x, y);
            });
        }

        protected internal override int Phase => (int)ObjectNodePhase.Ordered;

        public override int ClassCode => (int)ObjectNodeOrder.RuntimeFunctionsGCInfoNode;

        public override ObjectNodeSection GetSection(NodeFactory factory)
        {
            return ObjectNodeSection.ReadOnlyDataSection;
        }

        public override bool StaticDependenciesAreComputed => true;

        public override bool IsShareable => false;
    }
}
