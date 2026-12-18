// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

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

        // Deduplicated GC info blobs, with the number of methods that share each blob and whether the
        // primary module must contain it; see SortNodes.
        private Dictionary<MethodGCInfoNode, (int Count, bool IsPrimary)> _deduplicatedBlobs;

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
                    if (!_deduplicatedBlobs[node].IsPrimary)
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
            _deduplicatedBlobs = new Dictionary<MethodGCInfoNode, (int Count, bool IsPrimary)>(nodes.Count, Deduplicator?.Comparer);
            foreach (MethodGCInfoNode node in nodes)
            {
                ref (int Count, bool IsPrimary) blob = ref CollectionsMarshal.GetValueRefOrAddDefault(_deduplicatedBlobs, node, out _);
                blob.Count++;
                blob.IsPrimary |= !node.Method.IsAuxiliary || node.Method == lastCompiledMethod;
            }

            if (nodes.Count < 2)
            {
                return;
            }

            // Look up each node's content-keyed blob data once; comparisons then use node identity rather than
            // rehashing blob contents.
            Dictionary<MethodGCInfoNode, (int Frequency, int Size, bool IsPrimary)> sortKeys =
                new Dictionary<MethodGCInfoNode, (int Frequency, int Size, bool IsPrimary)>(nodes.Count, ReferenceEqualityComparer.Instance);
            foreach (MethodGCInfoNode node in nodes)
            {
                (int count, bool isPrimary) = _deduplicatedBlobs[node];
                sortKeys.Add(node, (count, node.GetWasmDataSize(), isPrimary));
            }

            // Place the blobs that only auxiliary methods use last so that they form one deferrable range.
            // Frequently reused blobs need small offsets to avoid escape entries and padding in the
            // grouped runtime-functions table. Prefer smaller blobs when reuse counts are equal.
            nodes.MergeSort((x, y) =>
            {
                (int Frequency, int Size, bool IsPrimary) xKey = sortKeys[x];
                (int Frequency, int Size, bool IsPrimary) yKey = sortKeys[y];
                int result = yKey.IsPrimary.CompareTo(xKey.IsPrimary);
                if (result == 0)
                {
                    result = yKey.Frequency.CompareTo(xKey.Frequency);
                }
                if (result == 0)
                {
                    result = xKey.Size.CompareTo(yKey.Size);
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
