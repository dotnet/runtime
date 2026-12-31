// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Internal.Text;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    internal sealed class AuxiliaryModuleMetadataNode : HeaderTableNode
    {
        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder builder)
        {
            builder.Append(nameMangler.CompilationUnitPrefix);
            builder.Append("__ReadyToRunAuxiliaryModuleMetadata"u8);
        }

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            // Method counts are only final after graph analysis, and enumerating compiled methods
            // during marking would fix the RuntimeFunctions order too early.
            if (relocsOnly)
                return new ObjectData([], [], 1, [this]);

            int primaryMethodCount = 0;
            foreach (MethodWithGCInfo method in factory.EnumerateCompiledMethods())
            {
                primaryMethodCount = checked(primaryMethodCount + factory.RuntimeFunctionsTable.GetWasmTableSlotCount(method));
            }

            ObjectDataBuilder builder = new ObjectDataBuilder(factory, relocsOnly);
            builder.RequireInitialAlignment(sizeof(uint));
            builder.AddSymbol(this);
            builder.EmitUInt(0); // EntryPointsFileNameRVA
            builder.EmitUInt(0); // EntryPointsModuleActivationStatus
            builder.EmitInt(primaryMethodCount); // PrimaryModuleMethodCount
            builder.EmitInt(0); // AuxiliaryModuleCount

            return builder.ToObjectData();
        }

        public override int ClassCode => 193275842;
    }
}
