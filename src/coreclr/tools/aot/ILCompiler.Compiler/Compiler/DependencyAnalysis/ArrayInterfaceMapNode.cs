// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

using Internal.Text;
using Internal.TypeSystem;

using Debug = System.Diagnostics.Debug;

namespace ILCompiler.DependencyAnalysis
{
    /// <summary>
    /// Interface map shared by all array MethodTables. Array MethodTables don't have an inline interface map.
    /// Generic interfaces are represented by their definitions and the runtime supplies the element type
    /// as the type argument. Arrays without generic interfaces (multidimensional arrays and arrays of pointers)
    /// use a prefix of the map that holds the non-generic interfaces.
    /// </summary>
    public sealed class ArrayInterfaceMapNode : ObjectNode, ISymbolDefinitionNode
    {
        internal const string SymbolName = "__ArrayInterfaceMap";

        private readonly DefType[] _interfaces;
        private readonly int _nonGenericInterfaceCount;

        // In a single file compilation, interfaces that are never used are left out of the map.
        // Other compilations need to agree on the shape of the map so all interfaces are kept.
        private readonly bool _omitsUnusedInterfaces;

        public ArrayInterfaceMapNode(NodeFactory factory)
        {
            TypeSystemContext context = factory.TypeSystemContext;
            MetadataType arrayOfT = context.SystemModule.GetType("System"u8, "Array`1"u8, throwIfNotFound: false);
            DefType[] runtimeInterfaces = arrayOfT?.RuntimeInterfaces ?? context.GetWellKnownType(WellKnownType.Array).RuntimeInterfaces;

            _interfaces = new DefType[runtimeInterfaces.Length];
            for (int i = 0; i < runtimeInterfaces.Length; i++)
            {
                DefType interfaceDefinition = (DefType)runtimeInterfaces[i].GetTypeDefinition();
                if (interfaceDefinition.HasInstantiation)
                {
                    ValidateGenericArrayInterface(arrayOfT, (InstantiatedType)runtimeInterfaces[i]);
                }
                else
                {
                    if (_nonGenericInterfaceCount != i)
                        throw new NotSupportedException("Non-generic array interfaces must come first");
                    _nonGenericInterfaceCount++;
                }

                _interfaces[i] = interfaceDefinition;
            }

            Debug.Assert(_nonGenericInterfaceCount == context.GetWellKnownType(WellKnownType.Array).RuntimeInterfaces.Length);

            _omitsUnusedInterfaces = factory.CompilationModuleGroup.IsSingleFileCompilation;
        }

        /// <summary>
        /// Ensures arrays never dispatch to a default implementation on <paramref name="interfaceType"/>.
        /// Default implementations get their generic context from the interface map entry, which is a generic
        /// definition shared by all arrays. Implementations on Array&lt;T&gt; don't need that entry.
        /// </summary>
        [System.Diagnostics.Conditional("DEBUG")]
        private static void ValidateGenericArrayInterface(MetadataType arrayOfT, InstantiatedType interfaceType)
        {
            TypeSystemContext context = arrayOfT.Context;
            foreach (MethodDesc methodDefinition in interfaceType.GetTypeDefinition().GetAllVirtualMethods())
            {
                // Generic virtual methods are resolved through a different mechanism that wasn't validated with this layout.
                if (methodDefinition.HasInstantiation)
                    throw new NotSupportedException($"'{methodDefinition}' is not supported on an interface implemented by arrays");

                MethodDesc method = context.GetMethodForInstantiatedType(methodDefinition, interfaceType);
                MethodDesc impl = method.Signature.IsStatic
                    ? arrayOfT.ResolveInterfaceMethodToStaticVirtualMethodOnType(method)
                    : arrayOfT.ResolveInterfaceMethodToVirtualMethodOnType(method);
                if (impl is null &&
                    arrayOfT.ResolveInterfaceMethodToDefaultImplementationOnType(method, out _) == DefaultInterfaceMethodResolution.DefaultImplementation)
                {
                    throw new NotSupportedException($"'{method}' needs to be implemented on '{arrayOfT}' because arrays cannot use default interface implementations");
                }
            }
        }

        public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            sb.Append(nameMangler.NodeMangler.ExternVariable(new Utf8String(SymbolName)));
        }

        public int Offset => 0;

        public override bool IsShareable => false;

        public override bool StaticDependenciesAreComputed => true;

        public override int ClassCode => 1183436521;

        protected override string GetName(NodeFactory factory) => this.GetMangledName(factory.NameMangler);

        public override ObjectNodeSection GetSection(NodeFactory factory)
        {
            if (factory.Target.IsWindows)
                return ObjectNodeSection.ReadOnlyDataSection;
            else
                return ObjectNodeSection.DataSection;
        }

        /// <summary>
        /// Gets a value indicating whether the interface at <paramref name="index"/> in the runtime interface
        /// list of an array is present in the shared map.
        /// </summary>
        public bool IsInterfacePresent(NodeFactory factory, int index)
        {
            return !_omitsUnusedInterfaces || factory.InterfaceUse(_interfaces[index]).Marked;
        }

        /// <summary>
        /// Gets the number of interfaces <paramref name="arrayType"/> uses from the shared map.
        /// </summary>
        public int GetInterfaceCount(NodeFactory factory, TypeDesc arrayType)
        {
            Debug.Assert(arrayType.IsArray);

            int limit = arrayType.IsArrayTypeWithoutGenericInterfaces() ? _nonGenericInterfaceCount : _interfaces.Length;
            Debug.Assert(limit == arrayType.RuntimeInterfaces.Length);

            int count = 0;
            for (int i = 0; i < limit; i++)
            {
                if (IsInterfacePresent(factory, i))
                    count++;
            }

            return count;
        }

        public override bool HasConditionalStaticDependencies => _omitsUnusedInterfaces;

        public override void AddConditionalDependencies(DependencySink sink, NodeFactory factory)
        {
            foreach (DefType interfaceType in _interfaces)
            {
                sink.Add(new CombinedDependencyListEntry(
                    factory.MetadataTypeSymbol(interfaceType),
                    factory.InterfaceUse(interfaceType),
                    "Interface implemented by arrays is used"));
            }
        }

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            ObjectDataBuilder builder = new ObjectDataBuilder(factory, relocsOnly);
            builder.RequireInitialPointerAlignment();
            builder.AddSymbol(this);

            // Presence of interfaces is only known after the dependency analysis completes.
            if (!relocsOnly || !_omitsUnusedInterfaces)
            {
                for (int i = 0; i < _interfaces.Length; i++)
                {
                    if (IsInterfacePresent(factory, i))
                        builder.EmitPointerReloc(factory.MetadataTypeSymbol(_interfaces[i]));
                }
            }

            // Avoid emitting a zero-length symbol
            if (builder.CountBytes == 0)
                builder.EmitZeroPointer();

            return builder.ToObjectData();
        }
    }
}
