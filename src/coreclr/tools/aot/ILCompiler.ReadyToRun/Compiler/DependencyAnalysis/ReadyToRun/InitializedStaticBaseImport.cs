// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Internal.Text;
using Internal.TypeSystem;

using Internal.ReadyToRunConstants;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    /// <summary>
    /// Method precode cell holding the static base of a type whose class constructor the runtime runs when
    /// the method is prepared. See #InitializedStaticBases.
    /// </summary>
    public sealed class InitializedStaticBaseImport : PrecodeHelperImport
    {
        public InitializedStaticBaseImport(NodeFactory factory, TypeDesc type, bool isGCStatic)
            : base(factory, factory.TypeSignature(isGCStatic ? ReadyToRunFixupKind.StaticBaseGCCctored : ReadyToRunFixupKind.StaticBaseNonGCCctored, type))
        {
            Type = type;
            IsGCStatic = isGCStatic;
        }

        public TypeDesc Type { get; }

        public bool IsGCStatic { get; }

        protected override string GetName(NodeFactory factory)
        {
            return "InitializedStaticBaseImport->" + ImportSignature.GetMangledName(factory.NameMangler);
        }

        public override int ClassCode => 1309741553;
    }
}
