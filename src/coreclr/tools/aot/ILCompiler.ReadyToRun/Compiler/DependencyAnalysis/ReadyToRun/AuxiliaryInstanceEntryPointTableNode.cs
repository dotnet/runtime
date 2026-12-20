// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ILCompiler.ObjectWriter;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    internal sealed class AuxiliaryInstanceEntryPointTableNode(NodeFactory factory)
        : InstanceEntryPointTableNode(factory, auxiliary: true)
    {
        public override ObjectNodeSection GetSection(NodeFactory factory) => WasmObjectNodeSection.AuxiliaryWebCilSection;

        public override int ClassCode => -348722539;
    }
}
