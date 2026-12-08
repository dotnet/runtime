// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

using ILCompiler.DependencyAnalysis;

using Internal.TypeSystem;

namespace ILCompiler
{
    /// <summary>
    /// Crossgen2 does not do trim analysis, so no member requires dataflow analysis.
    /// </summary>
    public sealed class ReadyToRunPreinitFlowAnnotations
    {
        public bool RequiresDataflowAnalysisDueToSignature(FieldDesc field) => false;
        public bool RequiresDataflowAnalysisDueToSignature(MethodDesc method) => false;
    }

    /// <summary>
    /// Placeholders for the NativeAOT data emission entry points used by <see cref="TypePreinit"/>.
    /// Crossgen2 only runs the static constructor interpreter for now; it does not emit the results.
    /// </summary>
    internal static class ReadyToRunPreinitSerializationPlaceholders
    {
        public static ISymbolNode ConstructedTypeSymbol(this NodeFactory factory, TypeDesc type) => throw new NotSupportedException();
        public static ISymbolNode SerializedFrozenObject(this NodeFactory factory, MetadataType owningType, int allocationSiteId, TypePreinit.ISerializableReference data) => throw new NotSupportedException();
        public static ISymbolNode SerializedStringObject(this NodeFactory factory, string data) => throw new NotSupportedException();
        public static ISymbolNode SerializedMetadataRuntimeTypeObject(this NodeFactory factory, TypeDesc type) => throw new NotSupportedException();
        public static ISymbolNode TypeNonGCStaticsSymbol(this NodeFactory factory, MetadataType type) => throw new NotSupportedException();
        public static ISymbolNode ExactCallableAddressTakenAddress(this NodeFactory factory, MethodDesc method, bool isUnboxingStub) => throw new NotSupportedException();
    }
}
