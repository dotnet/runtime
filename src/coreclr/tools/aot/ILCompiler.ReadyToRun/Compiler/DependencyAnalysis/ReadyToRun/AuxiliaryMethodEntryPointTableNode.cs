// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ILCompiler.ObjectWriter;
using Internal.TypeSystem.Ecma;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    internal sealed class AuxiliaryMethodEntryPointTableNode(EcmaModule module)
        : MethodEntryPointTableNode(module, auxiliary: true)
    {
        protected override string ModuleSpecificName => "__AuxiliaryReadyToRunMethodEntryPointTable__";

        public override ObjectNodeSection GetSection(NodeFactory factory) => WasmObjectNodeSection.AuxiliaryWebCilSection;

        public override int ClassCode => 193275843;
    }
}
