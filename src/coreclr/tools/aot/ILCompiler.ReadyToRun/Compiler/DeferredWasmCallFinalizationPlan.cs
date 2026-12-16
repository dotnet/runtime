// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.ReadyToRun;

using Internal.TypeSystem;

namespace ILCompiler
{
    // Order deferred-call finalization using the emitted call graph. Recursive
    // components share a level; their callees occupy lower levels. The eager
    // subset includes cold callees only when their activation is safe during
    // CoreLib startup. The non-eager remainder is releveled after eager methods
    // become available. See #DeferredWasmCallFinalization.
    internal sealed class DeferredWasmCallFinalizationPlan
    {
        private readonly MethodDesc[][] _methodsByLevel;
        private readonly MethodWithGCInfo[] _methodNodes;
        private readonly int[][] _adjacency;
        private readonly NodeFactory _factory;
        private readonly Func<MethodWithGCInfo, DeferredWasmCallNode, bool> _includeEagerCall;

        private DeferredWasmCallFinalizationPlan(
            MethodWithGCInfo[] methodNodes, int[][] adjacency, NodeFactory factory,
            Func<MethodWithGCInfo, DeferredWasmCallNode, bool> includeEagerCall, bool includeColdCalls)
        {
            _methodNodes = methodNodes;
            _adjacency = adjacency;
            _factory = factory;
            _includeEagerCall = includeEagerCall;
            MethodDesc[] methods = new MethodDesc[methodNodes.Length];
            for (int i = 0; i < methods.Length; i++)
            {
                methods[i] = methodNodes[i].Method;
            }
            _methodsByLevel = ComputeMethodsByLevel(methods, adjacency, includeColdCalls);
        }

        internal int LevelCount => _methodsByLevel.Length;

        internal IReadOnlyList<MethodDesc> GetMethodsAtLevel(int level)
        {
            return _methodsByLevel[level];
        }

        // Every method finalized in the eager stage is rooted for module activation
        // and has its precode fixups promoted, even if a candidate call to it is
        // ultimately indirect. Do not follow a deferred edge whose activation
        // signature is unsafe during CoreLib loading; its fallback resolves lazily.
        //
        // _adjacency merges edges by target, losing their call tokens and whether
        // they were already direct. Revisit relocations in the reachable closure so
        // the filter can use the same caller-specific token as rewriting. Keep
        // already-direct edges, which cannot be rewritten to the lazy fallback.
        //
        // Filter the edges used for ordering as well as reachability: rejected
        // calls must not introduce cycles or ordering constraints between methods
        // reached by other paths. The non-eager plan retains the full graph: calls
        // between non-eager methods may remain direct with lazy activation.
        internal DeferredWasmCallFinalizationPlan CreateEagerPlan(HashSet<MethodDesc> roots)
        {
            bool[] included = new bool[_methodNodes.Length];
            int[][] eagerAdjacency = new int[_methodNodes.Length][];
            var methodIndices = new Dictionary<MethodDesc, int>(_methodNodes.Length);
            var pending = new Stack<int>();
            for (int i = 0; i < _methodNodes.Length; i++)
            {
                methodIndices.Add(_methodNodes[i].Method, i);
                if (roots.Contains(_methodNodes[i].Method))
                {
                    pending.Push(i);
                }
            }

            var calleeIndices = new HashSet<int>();
            while (pending.TryPop(out int method))
            {
                if (included[method])
                {
                    continue;
                }

                included[method] = true;
                calleeIndices.Clear();
                MethodWithGCInfo caller = _methodNodes[method];
                foreach (Relocation relocation in caller.GetData(_factory, relocsOnly: false).Relocs.AsSpan())
                {
                    MethodWithGCInfo target = GetCallTarget(caller, relocation);
                    if (target is not null && methodIndices.TryGetValue(target.Method, out int callee) &&
                        (relocation.Target is not DeferredWasmCallNode deferredCall || _includeEagerCall is null ||
                            _includeEagerCall(caller, deferredCall)))
                    {
                        calleeIndices.Add(callee);
                    }
                }
                int[] callees = new int[calleeIndices.Count];
                calleeIndices.CopyTo(callees);
                Array.Sort(callees);
                eagerAdjacency[method] = callees;
                foreach (int callee in callees)
                {
                    pending.Push(callee);
                }
            }

            return CreateSubset(included, eagerAdjacency, includeColdCalls: true);
        }

        internal DeferredWasmCallFinalizationPlan CreateNonEagerPlan(HashSet<MethodDesc> finalizedEagerMethods)
        {
            bool[] included = new bool[_methodNodes.Length];
            for (int i = 0; i < _methodNodes.Length; i++)
            {
                included[i] = !finalizedEagerMethods.Contains(_methodNodes[i].Method);
            }

            return CreateSubset(included, _adjacency, includeColdCalls: false);
        }

        private DeferredWasmCallFinalizationPlan CreateSubset(bool[] included, int[][] sourceAdjacency, bool includeColdCalls)
        {
            var methods = new List<MethodWithGCInfo>();
            int[] indices = new int[_methodNodes.Length];
            Array.Fill(indices, -1);
            for (int i = 0; i < _methodNodes.Length; i++)
            {
                if (included[i])
                {
                    indices[i] = methods.Count;
                    methods.Add(_methodNodes[i]);
                }
            }

            int[][] adjacency = new int[methods.Count][];
            for (int i = 0; i < _methodNodes.Length; i++)
            {
                if (!included[i])
                {
                    continue;
                }

                var callees = new List<int>();
                foreach (int callee in sourceAdjacency[i])
                {
                    if (included[callee])
                    {
                        callees.Add(indices[callee]);
                    }
                }

                adjacency[indices[i]] = callees.ToArray();
            }

            return new DeferredWasmCallFinalizationPlan(methods.ToArray(), adjacency, _factory, _includeEagerCall, includeColdCalls);
        }

        internal static int[] ComputeLevelsForTest(int[][] adjacency)
        {
            int[] components = ComputeStronglyConnectedComponents(adjacency, out int[] componentLevels);
            int[] levels = new int[adjacency.Length];
            for (int i = 0; i < levels.Length; i++)
            {
                levels[i] = componentLevels[components[i]];
            }

            return levels;
        }

        internal static DeferredWasmCallFinalizationPlan Create(
            List<MethodWithGCInfo> methodNodes, NodeFactory factory,
            Func<MethodWithGCInfo, DeferredWasmCallNode, bool> includeEagerCall = null)
        {
            methodNodes.Sort(static (left, right) => TypeSystemComparer.Instance.Compare(left.Method, right.Method));

            MethodDesc[] methods = new MethodDesc[methodNodes.Count];
            var methodIndices = new Dictionary<MethodDesc, int>(methods.Length);
            for (int i = 0; i < methods.Length; i++)
            {
                methods[i] = methodNodes[i].Method;
                methodIndices.Add(methods[i], i);
            }

            int[][] adjacency = new int[methods.Length][];
            var calleeIndices = new HashSet<int>();
            for (int i = 0; i < methods.Length; i++)
            {
                MethodWithGCInfo caller = methodNodes[i];
                calleeIndices.Clear();
                foreach (Relocation relocation in caller.GetData(factory, relocsOnly: false).Relocs.AsSpan())
                {
                    MethodWithGCInfo target = GetCallTarget(caller, relocation);
                    if (target is not null && methodIndices.TryGetValue(target.Method, out int calleeIndex))
                    {
                        calleeIndices.Add(calleeIndex);
                    }
                }

                int[] callees = calleeIndices.Count == 0 ? Array.Empty<int>() : new int[calleeIndices.Count];
                calleeIndices.CopyTo(callees);
                Array.Sort(callees);
                adjacency[i] = callees;
            }

            return new DeferredWasmCallFinalizationPlan(
                methodNodes.ToArray(), adjacency, factory, includeEagerCall, includeColdCalls: false);
        }

        private static MethodWithGCInfo GetCallTarget(MethodWithGCInfo caller, Relocation relocation)
        {
            if (relocation.RelocType != RelocType.WASM_FUNCTION_INDEX_LEB)
            {
                return null;
            }

            MethodWithGCInfo target = relocation.Target switch
            {
                DeferredWasmCallNode call => call.Target,
                MethodWithGCInfo method => method,
                _ => null,
            };
            // The eager closure starts in the primary module and must not reach auxiliary bodies.
            return target is not null && (caller.IsAuxiliary || !target.IsAuxiliary) ? target : null;
        }

        private static MethodDesc[][] ComputeMethodsByLevel(MethodDesc[] methods, int[][] adjacency, bool includeColdCalls)
        {
            if (!includeColdCalls)
            {
                int[][] hotAdjacency = new int[adjacency.Length][];
                for (int i = 0; i < adjacency.Length; i++)
                {
                    var callees = new List<int>();
                    foreach (int callee in adjacency[i])
                    {
                        if (!methods[callee].IsNoInlining && !methods[callee].IsNoOptimization)
                        {
                            callees.Add(callee);
                        }
                    }

                    hotAdjacency[i] = callees.ToArray();
                }

                adjacency = hotAdjacency;
            }

            int[] components = ComputeStronglyConnectedComponents(adjacency, out int[] componentLevels);

            int maxLevel = 0;
            for (int i = 0; i < componentLevels.Length; i++)
            {
                maxLevel = Math.Max(maxLevel, componentLevels[i]);
            }

            var methodsByLevel = new List<MethodDesc>[maxLevel + 1];
            for (int i = 0; i < methodsByLevel.Length; i++)
            {
                methodsByLevel[i] = new List<MethodDesc>();
            }

            for (int i = 0; i < methods.Length; i++)
            {
                int level = componentLevels[components[i]];
                methodsByLevel[level].Add(methods[i]);
            }

            var resultLevels = new MethodDesc[methodsByLevel.Length][];
            for (int i = 0; i < methodsByLevel.Length; i++)
            {
                resultLevels[i] = methodsByLevel[i].ToArray();
            }

            return resultLevels;
        }

        // Iterative Tarjan traversal avoids compiler-stack exhaustion on long call chains.
        // traversal holds DFS frames, with NextEdge recording where each caller resumes;
        // inProgress holds vertices awaiting SCC assignment, which can outlive their DFS frames.
        // Discovery indices never change. An edge to an active vertex lowers the current low
        // link using that vertex's discovery index; returning from a DFS child instead propagates
        // the child's low link. Equality of a low link and discovery index identifies an SCC root.
        // Traversal and level computation together use O(V + E) time and O(V) workspace.
        private static int[] ComputeStronglyConnectedComponents(int[][] adjacency, out int[] componentLevels)
        {
            int currentIndex = 0;
            int[] indices = new int[adjacency.Length];
            int[] lowLinks = new int[adjacency.Length];
            int[] components = new int[adjacency.Length];
            bool[] onStack = new bool[adjacency.Length];
            Array.Fill(indices, -1);
            Array.Fill(components, -1);

            var inProgress = new Stack<int>();
            var traversal = new List<TraversalFrame>();
            var levels = new List<int>();
            var members = new List<int>();

            for (int root = 0; root < adjacency.Length; root++)
            {
                if (indices[root] != -1)
                {
                    continue;
                }

                InitializeVertex(root);
                traversal.Add(new TraversalFrame(root));

                while (traversal.Count > 0)
                {
                    int frameIndex = traversal.Count - 1;
                    TraversalFrame frame = traversal[frameIndex];
                    int vertex = frame.Vertex;

                    if (frame.NextEdge < adjacency[vertex].Length)
                    {
                        int destination = adjacency[vertex][frame.NextEdge];
                        frame.NextEdge++;
                        traversal[frameIndex] = frame;

                        if (indices[destination] == -1)
                        {
                            InitializeVertex(destination);
                            traversal.Add(new TraversalFrame(destination));
                        }
                        else if (onStack[destination])
                        {
                            lowLinks[vertex] = Math.Min(lowLinks[vertex], indices[destination]);
                        }

                        continue;
                    }

                    traversal.RemoveAt(frameIndex);
                    if (traversal.Count > 0)
                    {
                        int parent = traversal[traversal.Count - 1].Vertex;
                        lowLinks[parent] = Math.Min(lowLinks[parent], lowLinks[vertex]);
                    }

                    if (lowLinks[vertex] == indices[vertex])
                    {
                        int component = levels.Count;
                        members.Clear();
                        int componentVertex;
                        do
                        {
                            componentVertex = inProgress.Pop();
                            onStack[componentVertex] = false;
                            components[componentVertex] = component;
                            members.Add(componentVertex);
                        }
                        while (componentVertex != vertex);

                        // Tarjan completes external callees before callers. Label every member
                        // before scanning edges so internal calls do not contribute to the level.
                        int level = 0;
                        foreach (int member in members)
                        {
                            foreach (int callee in adjacency[member])
                            {
                                int calleeComponent = components[callee];
                                Debug.Assert(calleeComponent >= 0 && calleeComponent <= component);
                                if (calleeComponent != component)
                                {
                                    level = Math.Max(level, levels[calleeComponent] + 1);
                                }
                            }
                        }
                        levels.Add(level);
                    }
                }
            }

            componentLevels = levels.ToArray();
            return components;

            void InitializeVertex(int vertex)
            {
                indices[vertex] = currentIndex;
                lowLinks[vertex] = currentIndex;
                currentIndex++;
                inProgress.Push(vertex);
                onStack[vertex] = true;
            }
        }

        private struct TraversalFrame
        {
            public TraversalFrame(int vertex)
            {
                Vertex = vertex;
                NextEdge = 0;
            }

            public int Vertex;
            public int NextEdge;
        }
    }
}
