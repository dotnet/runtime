// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection.Metadata;
using ILCompiler.DependencyAnalysis;
#if READYTORUN
using ILCompiler.DependencyAnalysis.ReadyToRun;
#endif
using ILCompiler.DependencyAnalysisFramework;
using Internal.Runtime;
using Internal.TypeSystem;

namespace ILCompiler
{

    /// <summary>
    /// This class is responsible for managing emitted data for type maps.
    /// </summary>
    public abstract class TypeMapManager : ICompilationRootProvider
    {
        public virtual ModuleDesc AssociatedModule => null;

        public virtual void AttachToDependencyGraph(DependencyAnalyzerBase<NodeFactory> graph)
        {
        }

        internal abstract IEnumerable<IExternalTypeMapNode> GetExternalTypeMaps();

        internal abstract IEnumerable<IProxyTypeMapNode> GetProxyTypeMaps();

        public abstract void AddCompilationRoots(IRootingServiceProvider rootProvider);

        protected abstract bool IsEmpty { get; }

#if !READYTORUN
        internal abstract bool HasValueExternalTypeMaps { get; }

        internal abstract bool HasValueProxyTypeMaps { get; }

        internal abstract IEnumerable<IValueExternalTypeMapNode> GetValueExternalTypeMaps();

        internal abstract IEnumerable<IValueProxyTypeMapNode> GetValueProxyTypeMaps();

        internal abstract IValueExternalTypeMapNode CreateValueExternalTypeMapNode(NodeFactory factory, TypeDesc targetType, TypeDesc valueType);

        internal abstract IValueProxyTypeMapNode CreateValueProxyTypeMapNode(NodeFactory factory, TypeDesc targetType, TypeDesc valueType);
#endif

        public virtual void AddToReadyToRunHeader(ReadyToRunHeaderNode header, NodeFactory nodeFactory, INativeFormatTypeReferenceProvider commonFixupsTableNode)
        {
            if (!IsEmpty)
            {
                header.Add(ReadyToRunSectionType.ExternalTypeMaps, new ExternalTypeMapObjectNode(this, commonFixupsTableNode));
                header.Add(ReadyToRunSectionType.ProxyTypeMaps, new ProxyTypeMapObjectNode(this, commonFixupsTableNode));
            }

#if !READYTORUN
            header.Add(ReadyToRunSectionType.ValueExternalTypeMaps, new ValueExternalTypeMapObjectNode(this, commonFixupsTableNode));
            header.Add(ReadyToRunSectionType.ValueProxyTypeMaps, new ValueProxyTypeMapObjectNode(this, commonFixupsTableNode));
#endif
        }
    }
}
