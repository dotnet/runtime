// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

using Internal.TypeSystem;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.Metadata;

using Debug = System.Diagnostics.Debug;
using ReadyToRunSectionType = Internal.Runtime.ReadyToRunSectionType;
using ReflectionMapBlob = Internal.Runtime.ReflectionMapBlob;
using DependencyList = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.DependencyList;
using DependencySink = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.DependencySink;
using IDependencySink = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.IDependencySink;
using IConditionalDependencySink = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.IConditionalDependencySink;
using CombinedDependencyList = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.CombinedDependencyList;
using CombinedDependencyListEntry = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.CombinedDependencyListEntry;
using MethodIL = Internal.IL.MethodIL;
using CustomAttributeValue = System.Reflection.Metadata.CustomAttributeValue<Internal.TypeSystem.TypeDesc>;
using MethodSignature = Internal.TypeSystem.MethodSignature;
using FlowAnnotations = ILLink.Shared.TrimAnalysis.FlowAnnotations;

using MetadataRecord = Internal.Metadata.NativeFormat.Writer.MetadataRecord;
using Method = Internal.Metadata.NativeFormat.Writer.Method;
using MetadataWriter = Internal.Metadata.NativeFormat.Writer.MetadataWriter;
using TypeReference = Internal.Metadata.NativeFormat.Writer.TypeReference;
using Field = Internal.Metadata.NativeFormat.Writer.Field;
using TypeSpecification = Internal.Metadata.NativeFormat.Writer.TypeSpecification;
using ConstantStringValue = Internal.Metadata.NativeFormat.Writer.ConstantStringValue;
using CorElementType = System.Reflection.CorElementType;
using ConstantStringArray = Internal.Metadata.NativeFormat.Writer.ConstantStringArray;

namespace ILCompiler
{
    /// <summary>
    /// This class is responsible for managing native metadata to be emitted into the compiled
    /// module. It also helps facilitate mappings between generated runtime structures or code,
    /// and the native metadata.
    /// </summary>
    public abstract class MetadataManager : ICompilationRootProvider
    {
        internal const int MetadataOffsetMask = 0x1FFFFFF;

        protected readonly MetadataManagerOptions _options;

        private byte[] _metadataBlob;
        private List<MetadataMapping<MetadataType>> _typeMappings;
        private List<MetadataMapping<FieldDesc>> _fieldMappings;
        private Dictionary<FieldDesc, int> _fieldHandleMap;
        private List<MetadataMapping<MethodDesc>> _methodMappings;
        private Dictionary<MethodDesc, int> _methodHandleMap;
        private List<StackTraceMapping> _stackTraceMappings;
        private List<ReflectionStackTraceMapping> _reflectionStackTraceMappings;
        protected readonly string _metadataLogFile;
        protected readonly StackTraceEmissionPolicy _stackTraceEmissionPolicy;

        protected readonly CompilerTypeSystemContext _typeSystemContext;
        protected readonly MetadataBlockingPolicy _blockingPolicy;
        protected readonly ManifestResourceBlockingPolicy _resourceBlockingPolicy;
        protected readonly DynamicInvokeThunkGenerationPolicy _dynamicInvokeThunkGenerationPolicy;

        private readonly List<DispatchCellNode> _dispatchCells = new List<DispatchCellNode>();
        private readonly SortedSet<NonGCStaticsNode> _cctorContextsGenerated = new SortedSet<NonGCStaticsNode>(CompilerComparer.Instance);
        private readonly SortedSet<MetadataType> _typesWithGCStaticsGenerated = new SortedSet<MetadataType>(CompilerComparer.Instance);
        private readonly SortedSet<MetadataType> _typesWithNonGCStaticsGenerated = new SortedSet<MetadataType>(CompilerComparer.Instance);
        private readonly SortedSet<MetadataType> _typesWithThreadStaticsGenerated = new SortedSet<MetadataType>(CompilerComparer.Instance);
        private readonly SortedSet<TypeDesc> _typesWithEETypesGenerated = new SortedSet<TypeDesc>(TypeSystemComparer.Instance);
        private readonly SortedSet<TypeDesc> _typesWithConstructedEETypesGenerated = new SortedSet<TypeDesc>(TypeSystemComparer.Instance);
        private readonly SortedSet<MethodDesc> _reflectableMethods = new SortedSet<MethodDesc>(TypeSystemComparer.Instance);

        // Methods that are not available to reflection (see MetadataBlockingPolicy.IsStripped) but have a metadata record that the runtime type loader needs
        private readonly SortedSet<MethodDesc> _detachedMethods = new SortedSet<MethodDesc>(TypeSystemComparer.Instance);
        private readonly SortedSet<IMethodBodyNode> _methodBodiesGenerated = new SortedSet<IMethodBodyNode>(CompilerComparer.Instance);
        private readonly SortedSet<UnboxingStubNode> _unboxingStubsGenerated = new SortedSet<UnboxingStubNode>(CompilerComparer.Instance);
        private readonly SortedSet<FrozenObjectNode> _frozenObjects = new SortedSet<FrozenObjectNode>(CompilerComparer.Instance);
        private readonly SortedSet<TypeGVMEntriesNode> _typeGVMEntries
            = new SortedSet<TypeGVMEntriesNode>(Comparer<TypeGVMEntriesNode>.Create((a, b) => TypeSystemComparer.Instance.Compare(a.AssociatedType, b.AssociatedType)));
        private readonly SortedSet<DefType> _typesWithDelegateMarshalling = new SortedSet<DefType>(TypeSystemComparer.Instance);
        private readonly SortedSet<DefType> _typesWithStructMarshalling = new SortedSet<DefType>(TypeSystemComparer.Instance);
        private HashSet<NativeLayoutTemplateMethodSignatureVertexNode> _templateMethodEntries = new HashSet<NativeLayoutTemplateMethodSignatureVertexNode>();
        private readonly SortedSet<TypeDesc> _typeTemplates = new SortedSet<TypeDesc>(TypeSystemComparer.Instance);
        private readonly SortedSet<MetadataType> _typesWithGenericStaticBaseInfo = new SortedSet<MetadataType>(TypeSystemComparer.Instance);
        private readonly SortedSet<MethodDesc> _genericMethodHashtableEntries = new SortedSet<MethodDesc>(TypeSystemComparer.Instance);
        private readonly SortedSet<MethodDesc> _exactMethodHashtableEntries = new SortedSet<MethodDesc>(TypeSystemComparer.Instance);
        private readonly HashSet<TypeDesc> _usedInterfaces = new HashSet<TypeDesc>();

        private List<(DehydratableObjectNode Node, ObjectNode.ObjectData Data)> _dehydratableData = new List<(DehydratableObjectNode Node, ObjectNode.ObjectData data)>();

        internal FlowAnnotations FlowAnnotations { get; }

        internal StackTraceEmissionPolicy StackTracePolicy => _stackTraceEmissionPolicy;

        internal NativeLayoutInfoNode NativeLayoutInfo { get; private set; }

        public MetadataManager(CompilerTypeSystemContext typeSystemContext, MetadataBlockingPolicy blockingPolicy,
            ManifestResourceBlockingPolicy resourceBlockingPolicy, string logFile, StackTraceEmissionPolicy stackTracePolicy,
            DynamicInvokeThunkGenerationPolicy dynamicInvokeThunkGenerationPolicy,
            MetadataManagerOptions options, FlowAnnotations flowAnnotations)
        {
            _typeSystemContext = typeSystemContext;
            _blockingPolicy = blockingPolicy;
            _resourceBlockingPolicy = resourceBlockingPolicy;
            _dynamicInvokeThunkGenerationPolicy = dynamicInvokeThunkGenerationPolicy;
            _options = options;
            _metadataLogFile = logFile;
            _stackTraceEmissionPolicy = stackTracePolicy;

            FlowAnnotations = flowAnnotations;
        }

        public bool IsDataDehydrated => (_options & MetadataManagerOptions.DehydrateData) != 0;

        internal ObjectNode.ObjectData PrepareForDehydration(DehydratableObjectNode node, ObjectNode.ObjectData hydratedData)
        {
            _dehydratableData.Add((node, hydratedData));

            return new ObjectNode.ObjectData(new byte[hydratedData.Data.Length],
                Array.Empty<Relocation>(),
                hydratedData.Alignment,
                hydratedData.DefinedSymbols);
        }

        public IEnumerable<ObjectNode.ObjectData> GetDehydratableData()
        {
#if DEBUG
            // We're making an assumption that PrepareForDehydration was called in the emission order.
            // Double check that here.
            var comparer = new CompilerComparer();
            for (int i = 1; i < _dehydratableData.Count; i++)
                Debug.Assert(comparer.Compare(_dehydratableData[i - 1].Node, _dehydratableData[i].Node) < 0);
#endif

            foreach (var entry in _dehydratableData)
                yield return entry.Data;
        }

        public void AttachToDependencyGraph(DependencyAnalyzerBase<NodeFactory> graph)
        {
            graph.NewMarkedNode += Graph_NewMarkedNode;
        }

        internal static ReadyToRunSectionType BlobIdToReadyToRunSection(ReflectionMapBlob blobId)
        {
            var result = (ReadyToRunSectionType)((int)blobId + (int)ReadyToRunSectionType.ReadonlyBlobRegionStart);
            Debug.Assert(result <= ReadyToRunSectionType.ReadonlyBlobRegionEnd);
            return result;
        }

        public virtual void AddToReadyToRunHeader(ReadyToRunHeaderNode header, NodeFactory nodeFactory, ExternalReferencesTableNode commonFixupsTableNode)
        {
            var metadataNode = new MetadataNode();
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.EmbeddedMetadata), metadataNode);

            var nativeReferencesTableNode = new ExternalReferencesTableNode("NativeReferences", nodeFactory);
            var nativeStaticsTableNode = new ExternalReferencesTableNode("NativeStatics", nodeFactory);

            var resourceDataNode = new ResourceDataNode();
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.BlobIdResourceData), resourceDataNode);

            var resourceIndexNode = new ResourceIndexNode(resourceDataNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.BlobIdResourceIndex), resourceIndexNode);

            var typeMapNode = new TypeMetadataMapNode(commonFixupsTableNode);

            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.TypeMap), typeMapNode);

            var cctorContextMapNode = new ClassConstructorContextMap(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.CCtorContextMap), cctorContextMapNode);

            var invokeMapNode = new ReflectionInvokeMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.InvokeMap), invokeMapNode);

            var arrayMapNode = new ArrayMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.ArrayMap), arrayMapNode);

            var byRefMapNode = new ByRefTypeMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.ByRefTypeMap), byRefMapNode);

            var pointerMapNode = new PointerTypeMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.PointerTypeMap), pointerMapNode);

            var functionPointerMapNode = new FunctionPointerMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.FunctionPointerTypeMap), functionPointerMapNode);

            var fieldMapNode = new ReflectionFieldMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.FieldAccessMap), fieldMapNode);

            NativeLayoutInfo = new NativeLayoutInfoNode(nativeReferencesTableNode, nativeStaticsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.NativeLayoutInfo), NativeLayoutInfo);

            var exactMethodInstantiations = new ExactMethodInstantiationsNode(nativeReferencesTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.ExactMethodInstantiationsHashtable), exactMethodInstantiations);

            var genericsTypesHashtableNode = new GenericTypesHashtableNode(nativeReferencesTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.GenericsHashtable), genericsTypesHashtableNode);

            var genericMethodsHashtableNode = new GenericMethodsHashtableNode(nativeReferencesTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.GenericMethodsHashtable), genericMethodsHashtableNode);

            var genericVirtualMethodTableNode = new GenericVirtualMethodTableNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.GenericVirtualMethodTable), genericVirtualMethodTableNode);

            var interfaceGenericVirtualMethodTableNode = new InterfaceGenericVirtualMethodTableNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.InterfaceGenericVirtualMethodTable), interfaceGenericVirtualMethodTableNode);

            var genericMethodsTemplatesMapNode = new GenericMethodsTemplateMap(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.GenericMethodsTemplateMap), genericMethodsTemplatesMapNode);

            var genericTypesTemplatesMapNode = new GenericTypesTemplateMap(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.TypeTemplateMap), genericTypesTemplatesMapNode);

            var staticsInfoHashtableNode = new StaticsInfoHashtableNode(nativeReferencesTableNode, nativeStaticsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.StaticsInfoHashtable), staticsInfoHashtableNode);

            var virtualInvokeMapNode = new ReflectionVirtualInvokeMapNode(commonFixupsTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.VirtualInvokeMap), virtualInvokeMapNode);

            var stackTraceMethodMappingNode = new StackTraceMethodMappingNode();
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.BlobIdStackTraceMethodRvaToTokenMapping), stackTraceMethodMappingNode);

            var stackTraceDocumentsNode = new StackTraceDocumentsNode();
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.BlobIdStackTraceDocuments), stackTraceDocumentsNode);

            var stackTraceLineNumbersNode = new StackTraceLineNumbersNode(commonFixupsTableNode, stackTraceDocumentsNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.BlobIdStackTraceLineNumbers), stackTraceLineNumbersNode);

            if (nodeFactory.Target.IsWasm)
                header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.UnboxingStubMap), new UnboxingStubMapNode());

            var interfaceDispatchCellInfoNode = new InterfaceDispatchCellInfoSectionNode(nativeReferencesTableNode);
            header.Add(ReadyToRunSectionType.InterfaceDispatchCellInfoRegion, interfaceDispatchCellInfoNode);

            var interfaceDispatchCellNode = new InterfaceDispatchCellSectionNode();
            header.Add(ReadyToRunSectionType.InterfaceDispatchCellRegion, interfaceDispatchCellNode);

            var gvmDispatchCellInfoNode = new GvmDispatchCellInfoSectionNode(nativeReferencesTableNode);
            header.Add(ReadyToRunSectionType.GvmDispatchCellInfoRegion, gvmDispatchCellInfoNode);

            var gvmDispatchCellNode = new GvmDispatchCellSectionNode();
            header.Add(ReadyToRunSectionType.GvmDispatchCellRegion, gvmDispatchCellNode);

            // The external references tables should go last
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.NativeReferences), nativeReferencesTableNode);
            header.Add(BlobIdToReadyToRunSection(ReflectionMapBlob.NativeStatics), nativeStaticsTableNode);

            if (IsDataDehydrated)
            {
                var dehydratedDataNode = new DehydratedDataNode();
                header.Add(ReadyToRunSectionType.DehydratedData, dehydratedDataNode);
            }
        }

        protected virtual void Graph_NewMarkedNode(DependencyNodeCore<NodeFactory> obj)
        {
            var eetypeNode = obj as EETypeNode;
            if (eetypeNode != null)
            {
                _typesWithEETypesGenerated.Add(eetypeNode.Type);

                if (eetypeNode is ConstructedEETypeNode)
                {
                    _typesWithConstructedEETypesGenerated.Add(eetypeNode.Type);
                }

                return;
            }

            IMethodBodyNode methodBodyNode = obj as IMethodBodyNode;
            if (methodBodyNode != null)
            {
                _methodBodiesGenerated.Add(methodBodyNode);
            }

            if (obj is UnboxingStubNode unboxingStub)
                _unboxingStubsGenerated.Add(unboxingStub);

            IMethodNode methodNode = methodBodyNode;
            if (methodNode != null)
            {
                if (AllMethodsCanBeReflectable && !IsReflectionBlocked(methodNode.Method))
                    _reflectableMethods.Add(methodNode.Method);
            }

            var reflectedMethodNode = obj as ReflectedMethodNode;
            if (reflectedMethodNode != null)
            {
                _reflectableMethods.Add(reflectedMethodNode.Method);
            }

            if (obj is DetachedMethodMetadataNode detachedMethodNode)
            {
                _detachedMethods.Add(detachedMethodNode.Method);
            }

            if (obj is NonGCStaticsNode nonGcStaticSectionNode)
            {
                if (nonGcStaticSectionNode.HasLazyStaticConstructor)
                    _cctorContextsGenerated.Add(nonGcStaticSectionNode);

                _typesWithNonGCStaticsGenerated.Add(nonGcStaticSectionNode.Type);
            }

            if (obj is GCStaticsNode gcStaticsNode)
            {
                _typesWithGCStaticsGenerated.Add(gcStaticsNode.Type);
            }

            if (obj is TypeThreadStaticIndexNode threadStaticsNode)
            {
                _typesWithThreadStaticsGenerated.Add(threadStaticsNode.Type);
            }

            var gvmEntryNode = obj as TypeGVMEntriesNode;
            if (gvmEntryNode != null)
            {
                _typeGVMEntries.Add(gvmEntryNode);
            }

            if (obj is DispatchCellNode dispatchCell)
            {
                _dispatchCells.Add(dispatchCell);
            }

            if (obj is StructMarshallingDataNode structMarshallingDataNode)
            {
                _typesWithStructMarshalling.Add(structMarshallingDataNode.Type);
            }

            if (obj is DelegateMarshallingDataNode delegateMarshallingDataNode)
            {
                _typesWithDelegateMarshalling.Add(delegateMarshallingDataNode.Type);
            }

            if (obj is NativeLayoutTemplateMethodSignatureVertexNode templateMethodEntry)
            {
                _templateMethodEntries.Add(templateMethodEntry);
            }

            if (obj is NativeLayoutTemplateTypeLayoutVertexNode typeTemplate)
            {
                _typeTemplates.Add(typeTemplate.CanonType);
            }

            if (obj is FrozenObjectNode frozenObj)
            {
                _frozenObjects.Add(frozenObj);
            }

            if (obj is GenericStaticBaseInfoNode genericStaticBaseInfo)
            {
                _typesWithGenericStaticBaseInfo.Add(genericStaticBaseInfo.Type);
            }

            if (obj is GenericMethodsHashtableEntryNode genericMethodsHashtableEntryNode)
            {
                _genericMethodHashtableEntries.Add(genericMethodsHashtableEntryNode.Method);
            }

            if (obj is ExactMethodInstantiationsEntryNode exactMethodsHashtableEntryNode)
            {
                _exactMethodHashtableEntries.Add(exactMethodsHashtableEntryNode.Method);
            }

            if (obj is InterfaceUseNode interfaceUse)
            {
                _usedInterfaces.Add(interfaceUse.Type);
            }
        }

        protected virtual bool AllMethodsCanBeReflectable => false;

        public bool IsTypeInstantiationReflectionVisible(TypeDesc type)
        {
            if (FlowAnnotations == null)
                return false;

            if (FlowAnnotations.HasGenericParameterAnnotation(type))
                return true;

            foreach (TypeDesc instArg in type.Instantiation)
            {
                if (IsTypeInstantiationReflectionVisible(instArg))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Is a method that is reflectable a method which should be placed into the invoke map as invokable?
        /// </summary>
        public virtual bool IsReflectionInvokable(MethodDesc method)
        {
            return IsMethodSupportedInReflectionInvoke(method);
        }

        public static bool IsMethodSupportedInReflectionInvoke(MethodDesc method)
        {
            TypeDesc owningType = method.OwningType;

            // Methods on nullable are special cased in the runtime reflection
            if (owningType.IsNullable)
                return false;

            // Methods on arrays are special cased in the runtime reflection
            if (owningType.IsArray)
                return false;

            // Finalizers are not reflection invokable
            if (method.IsFinalizer)
                return false;

            // Static constructors are not reflection invokable
            if (method.IsStaticConstructor)
                return false;

            // Non-task returning async methods have special calling convention
            if (method.IsAsync && !method.GetTypicalMethodDefinition().Signature.ReturnsTaskOrValueTask())
                return false;

            // And so do async variants but we shouldn't even see them here
            Debug.Assert(!method.IsAsyncVariant());

            if (method.IsConstructor)
            {
                // Delegate construction is only allowed through specific IL sequences
                if (owningType.IsDelegate)
                    return false;

                // String constructors are intrinsic and special cased in runtime reflection
                if (owningType.IsString)
                    return false;
            }

            // Everything else can go in the mapping table.
            return true;
        }

        /// <summary>
        /// Is there a reflection invoke stub for a method that is invokable?
        /// </summary>
        public bool HasReflectionInvokeStub(MethodDesc method)
        {
            if (!IsReflectionInvokable(method))
                return false;

            return HasReflectionInvokeStubForInvokableMethod(method);
        }

        /// <summary>
        /// Is there a reflection invoke stub for a method that is invokable?
        /// </summary>
        public bool ShouldMethodBeInInvokeMap(MethodDesc method)
        {
            // The current format requires us to have an MethodTable for the owning type. We might want to lift this.
            if (!TypeGeneratesEEType(method.OwningType))
                return false;

            // We have a method body, we have a metadata token, but we can't get an invoke stub. Bail.
            if (!IsReflectionInvokable(method))
                return false;

            return true;
        }

        public void GetDependenciesDueToGenericDictionary(DependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            if (method.Signature.IsStatic && method.IsSynchronized)
            {
                dependencies.Add(factory.GenericMethodsHashtableEntry(method), "Will need to look up owning type from dictionary");
            }
        }

        public void AddConditionalDependenciesDueToGenericDictionary(DependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            // If there's a template for this method, we need to keep track of the dictionary so that we
            // don't accidentally create a new dictionary for the same method at runtime.
            dependencies.Add(new CombinedDependencyListEntry(
                factory.GenericMethodsHashtableEntry(method),
                factory.NativeLayout.TemplateMethodEntry(method.GetCanonMethodTarget(CanonicalFormKind.Specific)),
                "Runtime-constructable dictionary"));
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to compiled method bodies.
        /// </summary>
        public void GetDependenciesDueToReflectability(IDependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            MetadataCategory category = GetMetadataCategory(method);

            if ((category & MetadataCategory.Description) != 0)
            {
                GetMetadataDependenciesDueToReflectability(dependencies, factory, method);
            }

            if ((category & MetadataCategory.RuntimeMapping) != 0)
            {
                if (IsReflectionInvokable(method))
                {
                    // We're going to generate a mapping table entry for this. Collect dependencies.
                    ReflectionInvokeMapNode.AddDependenciesDueToReflectability(dependencies, factory, method);

                    ReflectionInvokeSupportDependencyAlgorithm.GetDependenciesFromParamsArray(dependencies, factory, method);
                }

                if (!method.IsCanonicalMethod(CanonicalFormKind.Any) && method.IsStaticConstructor)
                {
                    // Information about the static constructor prefixes the non-GC static base
                    dependencies.Add(factory.TypeNonGCStaticsSymbol((MetadataType)method.OwningType), "Static constructor is reflection-callable");
                }

                GenericMethodsTemplateMap.AddTemplateMethodDependencies(dependencies, factory, method);
                GenericTypesTemplateMap.AddTemplateTypeDependencies(dependencies, factory, method.OwningType);
            }
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to generated fields.
        /// </summary>
        public void GetDependenciesDueToReflectability(DependencySink dependencies, NodeFactory factory, FieldDesc field)
        {
            MetadataCategory category = GetMetadataCategory(field);

            if ((category & MetadataCategory.Description) != 0)
            {
                GetMetadataDependenciesDueToReflectability(dependencies, factory, field);
            }

            if ((category & MetadataCategory.RuntimeMapping) != 0)
            {
                TypeDesc owningCanonicalType = field.OwningType.ConvertToCanonForm(CanonicalFormKind.Specific);
                GenericTypesTemplateMap.AddTemplateTypeDependencies(dependencies, factory, owningCanonicalType);
            }
        }

#nullable enable
        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies on a virtual method.
        /// </summary>
        public virtual void AddDependenciesDueToVirtualMethodReflectability(
            DependencySink dependencies,
            NodeFactory factory,
            MethodDesc method,
            DependencyNodeCore<NodeFactory>? otherReasonNode = null)
        {
        }
#nullable restore

        protected virtual void GetMetadataDependenciesDueToReflectability(IDependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the emission of metadata
            // (E.g. dependencies caused by the method having custom attributes applied to it: making sure we compile the attribute constructor
            // and property setters)
        }

        public virtual void AddNativeLayoutMetadataDependencies(DependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the emission of metadata
        }

        protected virtual void GetMetadataDependenciesDueToReflectability(DependencySink dependencies, NodeFactory factory, FieldDesc field)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the emission of metadata
            // (E.g. dependencies caused by the field having custom attributes applied to it: making sure we compile the attribute constructor
            // and property setters)
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to generated EETypes.
        /// </summary>
        public virtual void GetDependenciesDueToEETypePresence(DependencySink dependencies, NodeFactory factory, TypeDesc type)
        {
            MetadataCategory category = GetMetadataCategory(type);

            if ((category & MetadataCategory.Description) != 0)
            {
                GetMetadataDependenciesDueToReflectability(dependencies, factory, type);
            }
            else if (type is MetadataType { IsInterface: true } dynamicInterfaceCastableImplementation && IsStripped(dynamicInterfaceCastableImplementation) && dynamicInterfaceCastableImplementation.IsDynamicInterfaceCastableImplementation())
            {
                // The runtime only needs the MethodTable of the implementation type that IDynamicInterfaceCastable returns,
                // so it needs to be constructed even if it has no metadata (see TypeMetadataNode.GetMetadataDependencies). Only the types that have no
                // metadata because they are stripped need this, the other ones get their MethodTable together with their metadata.
                dependencies.Add(factory.ReflectedType(type), "Reflected IDynamicInterfaceCastableImplementation");
            }
        }

        internal virtual void GetDependenciesDueToModuleUse(IDependencySink dependencies, NodeFactory factory, ModuleDesc module)
        {
            // MetadataManagers can override this to provide additional dependencies caused by using a module
        }

        protected virtual void GetMetadataDependenciesDueToReflectability(DependencySink dependencies, NodeFactory factory, TypeDesc type)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the emission of metadata
            // (E.g. dependencies caused by the type having custom attributes applied to it: making sure we compile the attribute constructor
            // and property setters)
        }

        public virtual void GetConditionalDependenciesDueToEETypePresence(DependencySink dependencies, NodeFactory factory, TypeDesc type, bool allocated)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the presence of
            // an MethodTable.
        }

        public virtual bool HasConditionalDependenciesDueToEETypePresence(TypeDesc type)
        {
            return false;
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to generated RuntimeMethodHandles.
        /// </summary>
        public virtual void GetDependenciesDueToLdToken(DependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the presence of a
            // RuntimeMethodHandle data structure.
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to generated RuntimeFieldHandles.
        /// </summary>
        public virtual void GetDependenciesDueToLdToken(DependencySink dependencies, NodeFactory factory, FieldDesc field)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the presence of a
            // RuntimeFieldHandle data structure.
        }

        public void GetDependenciesDueToDelegateCreation(DependencySink dependencies, NodeFactory factory, TypeDesc delegateType, MethodDesc target)
        {
            if (target.IsVirtual)
            {
                dependencies.Add(factory.DelegateTargetVirtualMethod(target), "Delegate to a virtual method created");
            }
        }

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to delegate targets.
        /// </summary>
        public virtual void GetConditionalDependenciesDueToDelegateCreation(DependencySink dependencies, NodeFactory factory, TypeDesc delegateType, MethodDesc target)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the construction
            // of a delegate to a method.
        }

        /// <summary>
        /// This method is an extension point that can provide additional dependencies for overridden methods on constructed types.
        /// </summary>
        public virtual void GetDependenciesForOverridingMethod(DependencySink dependencies, NodeFactory factory, MethodDesc decl, MethodDesc impl)
        {
        }

        /// <summary>
        /// Gets a list of fields that got "compiled" and are eligible for a runtime mapping.
        /// </summary>
        /// <returns></returns>
        protected abstract IEnumerable<FieldDesc> GetFieldsWithRuntimeMapping();

        /// <summary>
        /// This method is an extension point that can provide additional metadata-based dependencies to generated method bodies.
        /// </summary>
        public void GetDependenciesDueToMethodCodePresence(IDependencySink dependencies, NodeFactory factory, MethodDesc method, MethodIL methodIL)
        {
            InlineableStringsResourceNode.AddDependenciesDueToResourceStringUse(dependencies, factory, method);

            GetDependenciesDueToMethodCodePresenceInternal(dependencies, factory, method, methodIL);
        }

        public virtual void GetConditionalDependenciesDueToMethodCodePresence(IConditionalDependencySink dependencies, NodeFactory factory, MethodDesc method)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the presence of
            // method code.
        }

        protected virtual void GetDependenciesDueToMethodCodePresenceInternal(IDependencySink dependencies, NodeFactory factory, MethodDesc method, MethodIL methodIL)
        {
            // MetadataManagers can override this to provide additional dependencies caused by the presence of a
            // compiled method body.
        }

        /// <summary>
        /// Given that a method is invokable, does there exist a reflection invoke stub?
        /// </summary>
        public bool HasReflectionInvokeStubForInvokableMethod(MethodDesc method)
        {
            Debug.Assert(IsReflectionInvokable(method));
            return _dynamicInvokeThunkGenerationPolicy.HasStaticInvokeThunk(method);
        }

        /// <summary>
        /// Given that a method is invokable, if it is inserted into the reflection invoke table
        /// will it use a method token to be referenced, or not?
        /// </summary>
        public bool WillUseMetadataTokenToReferenceMethod(MethodDesc method)
        {
            return (GetMetadataCategory(method) & MetadataCategory.Description) != 0;
        }

        /// <summary>
        /// Given that a method is invokable, if it is inserted into the reflection invoke table
        /// will it use a field token to be referenced, or not?
        /// </summary>
        public bool WillUseMetadataTokenToReferenceField(FieldDesc field)
        {
            return (GetMetadataCategory(field) & MetadataCategory.Description) != 0;
        }

        /// <summary>
        /// Gets a stub that can be used to reflection-invoke a method with a given signature.
        /// </summary>
        public MethodDesc GetReflectionInvokeStub(MethodDesc method)
        {
            return _typeSystemContext.GetDynamicInvokeThunk(method.Signature,
                !method.Signature.IsStatic && method.OwningType.IsValueType);
        }

        protected void EnsureMetadataGenerated(NodeFactory factory)
        {
            if (_metadataBlob != null)
                return;

            ComputeMetadata(factory, out _metadataBlob, out _typeMappings, out _methodMappings, out _methodHandleMap, out _fieldMappings, out _fieldHandleMap, out _stackTraceMappings, out _reflectionStackTraceMappings);
        }

        void ICompilationRootProvider.AddCompilationRoots(IRootingServiceProvider rootProvider)
        {
            // MetadataManagers can override this to provide metadata compilation roots that need to be added to the graph ahead of time.
            // (E.g. reflection roots computed by IL analyzers, or non-compilation-based roots)
        }

        protected abstract void ComputeMetadata(NodeFactory factory,
                                                out byte[] metadataBlob,
                                                out List<MetadataMapping<MetadataType>> typeMappings,
                                                out List<MetadataMapping<MethodDesc>> methodMappings,
                                                out Dictionary<MethodDesc, int> methodMetadataMappings,
                                                out List<MetadataMapping<FieldDesc>> fieldMappings,
                                                out Dictionary<FieldDesc, int> fieldMetadataMappings,
                                                out List<StackTraceMapping> stackTraceMapping,
                                                out List<ReflectionStackTraceMapping> reflectionStackTraceMapping);

        protected void ComputeMetadata<TPolicy>(
            TPolicy policy,
            NodeFactory factory,
            out byte[] metadataBlob,
            out List<MetadataMapping<MetadataType>> typeMappings,
            out List<MetadataMapping<MethodDesc>> methodMappings,
            out Dictionary<MethodDesc, int> methodMetadataMappings,
            out List<MetadataMapping<FieldDesc>> fieldMappings,
            out Dictionary<FieldDesc, int> fieldMetadataMappings,
            out List<StackTraceMapping> stackTraceMapping,
            out List<ReflectionStackTraceMapping> reflectionBasedStackTraceMapping) where TPolicy : struct, IMetadataPolicy
        {
            var transformed = MetadataTransform.Run(policy, GetCompilationModulesWithMetadata());
            MetadataTransform transform = transformed.Transform;

            // Generate metadata blob
            var writer = new MetadataWriter();
            writer.ScopeDefinitions.AddRange(transformed.Scopes);

            var methodsWithMappings = new HashSet<MethodDesc>();
            foreach (var method in GetReflectableMethods())
            {
                if ((GetMetadataCategory(method) & MetadataCategory.RuntimeMapping) == 0)
                    continue;

                methodsWithMappings.Add(method);
            }

            // Generate entries in the blob for methods that will be necessary for stack trace purposes.
            var stackTraceRecords = new List<StackTraceRecordData>();
            var methodsWithStackTraceRecords = new HashSet<MethodDesc>();
            var methodBodies = new HashSet<MethodDesc>();
            foreach (var methodBody in GetCompiledMethodBodies())
            {
                MethodDesc method = methodBody.Method;

                // If the method will be folded, no need to emit stack trace info for this one
                ISymbolNode internedBody = factory.ObjectInterner.GetDeduplicatedSymbol(factory, methodBody);
                if (internedBody != methodBody)
                    continue;

                methodBodies.Add(method);

                // Methods that will end up in the reflection invoke table should not have an entry in stack trace table
                // We'll try looking them up in reflection data at runtime. The exception is a method that mentions a type that is not
                // available to reflection, as the reflection data has a placeholder for it.
                if (methodsWithMappings.Contains(method) && !transform.SignatureContainsStrippedType(method.GetTypicalMethodDefinition().Signature))
                    continue;

                MethodStackTraceVisibilityFlags stackVisibility = _stackTraceEmissionPolicy.GetMethodVisibility(method);

                StackTraceRecordFlags flags = 0;
                if ((stackVisibility & MethodStackTraceVisibilityFlags.IsHidden) != 0)
                    flags |= StackTraceRecordFlags.IsHidden;
                if ((stackVisibility & MethodStackTraceVisibilityFlags.HasLineNumbers) != 0)
                    flags |= StackTraceRecordFlags.HasLineNumbers;

                if ((stackVisibility & MethodStackTraceVisibilityFlags.HasMetadata) != 0)
                {
                    StackTraceRecordData record = CreateStackTraceRecord(transform, method, flags);

                    stackTraceRecords.Add(record);
                    methodsWithStackTraceRecords.Add(method);

                    writer.AdditionalRootRecords.Add(record.OwningType);
                    writer.AdditionalRootRecords.Add(record.MethodName);
                    writer.AdditionalRootRecords.Add(record.MethodSignature);
                    writer.AdditionalRootRecords.Add(record.MethodInstantiationArgumentCollection);
                }
                else if ((stackVisibility & MethodStackTraceVisibilityFlags.IsHidden) != 0)
                {
                    stackTraceRecords.Add(new StackTraceRecordData(method, null, null, null, null, flags));
                    methodsWithStackTraceRecords.Add(method);
                }
            }

            var ms = new MemoryStream();

            // Methods that are not available to reflection but that the type loader needs to identify get a record that is not part of any type
            var detachedMethodRecords = new List<KeyValuePair<MethodDesc, Method>>();
            foreach (MethodDesc detachedMethod in _detachedMethods)
            {
                Method detachedRecord = transform.HandleDetachedMethod(detachedMethod);
                detachedMethodRecords.Add(new KeyValuePair<MethodDesc, Method>(detachedMethod, detachedRecord));
                writer.AdditionalRootRecords.Add(detachedRecord);
            }

            // .NET metadata is UTF-16 and UTF-16 contains code points that don't translate to UTF-8.
            var noThrowUtf8Encoding = new UTF8Encoding(false, false);

            using (var logWriter = _metadataLogFile != null ? new StreamWriter(File.Open(_metadataLogFile, FileMode.Create, FileAccess.Write, FileShare.Read), noThrowUtf8Encoding) : null)
            {
                writer.LogWriter = logWriter;
                writer.Write(ms);
            }

            metadataBlob = ms.ToArray();

            const int MaxAllowedMetadataOffset = 0x1FFFFFF;
            if (metadataBlob.Length > MaxAllowedMetadataOffset)
            {
                // Offset portion of metadata handles is limited to 32 MB.
                throw new InvalidOperationException($"Metadata blob exceeded the addressing range (allowed: {MaxAllowedMetadataOffset}, actual: {metadataBlob.Length})");
            }

            typeMappings = new List<MetadataMapping<MetadataType>>();
            methodMappings = new List<MetadataMapping<MethodDesc>>();
            methodMetadataMappings = new Dictionary<MethodDesc, int>();
            fieldMappings = new List<MetadataMapping<FieldDesc>>();
            fieldMetadataMappings = new Dictionary<FieldDesc, int>();
            stackTraceMapping = new List<StackTraceMapping>();
            reflectionBasedStackTraceMapping = new List<ReflectionStackTraceMapping>();

            // Generate type definition mappings
            foreach (var type in factory.MetadataManager.GetTypesWithEETypes())
            {
                MetadataType definition = type.IsTypeDefinition ? type as MetadataType : null;
                if (definition == null)
                    continue;

                MetadataRecord record = transformed.GetTransformedTypeDefinition(definition);

                // Reflection requires that we maintain type identity. Even if we only generated a TypeReference record,
                // if there is an MethodTable for it, we also need a mapping table entry for it.
                record ??= transformed.GetTransformedTypeReference(definition);

                if (record != null)
                    typeMappings.Add(new MetadataMapping<MetadataType>(definition, writer.GetRecordHandle(record)));
            }

            foreach (var methodMapping in transformed.GetTransformedMethodDefinitions())
                methodMetadataMappings[methodMapping.Key] = writer.GetRecordHandle(methodMapping.Value);

            foreach (var detachedMapping in detachedMethodRecords)
                methodMetadataMappings[detachedMapping.Key] = writer.GetRecordHandle(detachedMapping.Value);

            foreach (var method in GetReflectableMethods())
            {
                MethodDesc typicalMethod = method.GetTypicalMethodDefinition();

                if ((GetMetadataCategory(method) & MetadataCategory.Description) == 0)
                {
                    // If we're in multifile compilation, we could end up with methods that should get runtime mapping here.
                    // But multifile reflection is broken, so just don't crash the compiler.
                    Debug.Assert(!factory.CompilationModuleGroup.IsSingleFileCompilation);
                    continue;
                }

                Method record = transformed.GetTransformedMethodDefinition(typicalMethod);
                Debug.Assert(record != null);
                Debug.Assert(method.GetCanonMethodTarget(CanonicalFormKind.Specific) == method);

                if ((GetMetadataCategory(method) & MetadataCategory.RuntimeMapping) == 0)
                    continue;

                Debug.Assert(!method.IsGenericMethodDefinition && !method.OwningType.IsGenericDefinition);
                Debug.Assert(!IsReflectionBlocked(method));

                if (methodBodies.Contains(method)
                    && !methodsWithStackTraceRecords.Contains(method)
                    && (_stackTraceEmissionPolicy.GetMethodVisibility(method) & (MethodStackTraceVisibilityFlags.HasMetadata | MethodStackTraceVisibilityFlags.HasLineNumbers))
                    == (MethodStackTraceVisibilityFlags.HasMetadata | MethodStackTraceVisibilityFlags.HasLineNumbers))
                {
                    ReflectionStackTraceMapping mapping = new ReflectionStackTraceMapping(
                        method,
                        writer.GetRecordHandle(transformed.GetTransformedTypeDefinition((MetadataType)method.OwningType.GetTypeDefinition())),
                        writer.GetRecordHandle(record));
                    reflectionBasedStackTraceMapping.Add(mapping);
                }

                methodMappings.Add(new MetadataMapping<MethodDesc>(method, writer.GetRecordHandle(record)));
            }

            HashSet<FieldDesc> canonicalFields = new HashSet<FieldDesc>();
            foreach (var field in GetFieldsWithRuntimeMapping())
            {
                Field record = transformed.GetTransformedFieldDefinition(field.GetTypicalFieldDefinition());
                if (record == null)
                    continue;

                fieldMetadataMappings[field.GetTypicalFieldDefinition()] = writer.GetRecordHandle(record);

                FieldDesc fieldToAdd = field;
                TypeDesc canonOwningType = field.OwningType.ConvertToCanonForm(CanonicalFormKind.Specific);
                if (canonOwningType.IsCanonicalSubtype(CanonicalFormKind.Any))
                {
                    FieldDesc canonField = _typeSystemContext.GetFieldForInstantiatedType(field.GetTypicalFieldDefinition(), (InstantiatedType)canonOwningType);

                    // If we already added a canonically equivalent field, skip this one.
                    if (!canonicalFields.Add(canonField))
                        continue;

                    fieldToAdd = canonField;
                }

                fieldMappings.Add(new MetadataMapping<FieldDesc>(fieldToAdd, writer.GetRecordHandle(record)));
            }

            // Generate stack trace metadata mapping
            foreach (var stackTraceRecord in stackTraceRecords)
            {
                if (stackTraceRecord.OwningType != null)
                {
                    StackTraceMapping mapping = new StackTraceMapping(
                        stackTraceRecord.Method,
                        writer.GetRecordHandle(stackTraceRecord.OwningType),
                        writer.GetRecordHandle(stackTraceRecord.MethodSignature),
                        writer.GetRecordHandle(stackTraceRecord.MethodName),
                        stackTraceRecord.MethodInstantiationArgumentCollection != null ? writer.GetRecordHandle(stackTraceRecord.MethodInstantiationArgumentCollection) : 0,
                        stackTraceRecord.Flags);
                    stackTraceMapping.Add(mapping);
                }
                else
                {
                    Debug.Assert((stackTraceRecord.Flags & StackTraceRecordFlags.IsHidden) != 0);
                    stackTraceMapping.Add(new StackTraceMapping(stackTraceRecord.Method, 0, 0, 0, 0, stackTraceRecord.Flags));
                }
            }
        }

        protected StackTraceRecordData CreateStackTraceRecord(Metadata.MetadataTransform transform, MethodDesc method, StackTraceRecordFlags flags)
        {
            // In the metadata, we only represent the generic definition
            MethodDesc methodToGenerateMetadataFor = method.GetTypicalMethodDefinition();

            ConstantStringValue name = (ConstantStringValue)methodToGenerateMetadataFor.GetName();
            MetadataRecord signature = transform.HandleMethodSignatureWithRealNames(methodToGenerateMetadataFor.Signature);
            MetadataRecord owningType = transform.HandleTypeWithRealNames(methodToGenerateMetadataFor.OwningType);

            // If we're generating record for a method on a generic type, the owning type
            // should appear as if instantiated over its formals
            TypeDesc owningTypeToGenerateMetadataFor = methodToGenerateMetadataFor.OwningType;
            if (owningTypeToGenerateMetadataFor.HasInstantiation
                && owningType is TypeReference)
            {
                List<MetadataRecord> genericArgs = new List<MetadataRecord>();
                foreach (Internal.TypeSystem.Ecma.EcmaGenericParameter genericParam in owningTypeToGenerateMetadataFor.Instantiation)
                {
                    genericArgs.Add(new TypeReference
                    {
                        TypeName = (ConstantStringValue)genericParam.Name,
                    });
                }

                TypeSpecification specification = new TypeSpecification();
                specification.Blob.WriteByte((byte)CorElementType.ELEMENT_TYPE_GENERICINST);
                specification.Blob.WriteByte((byte)(owningTypeToGenerateMetadataFor.IsValueType
                    ? CorElementType.ELEMENT_TYPE_VALUETYPE : CorElementType.ELEMENT_TYPE_CLASS));
                specification.Blob.WriteType(owningType);
                specification.Blob.WriteCompressedInteger(genericArgs.Count);
                foreach (MetadataRecord argument in genericArgs)
                {
                    specification.Blob.WriteByte((byte)CorElementType.ELEMENT_TYPE_CLASS);
                    specification.Blob.WriteType(argument);
                }
                owningType = specification;
            }

            // Generate metadata for the method instantiation arguments
            ConstantStringArray methodInst;
            if (methodToGenerateMetadataFor.HasInstantiation)
            {
                methodInst = new ConstantStringArray();
                foreach (Internal.TypeSystem.Ecma.EcmaGenericParameter typeArgument in methodToGenerateMetadataFor.Instantiation)
                {
                    methodInst.Value.Add((ConstantStringValue)typeArgument.Name);
                }
            }
            else
            {
                methodInst = null;
            }

            return new StackTraceRecordData(method, owningType, signature, name, methodInst, flags);
        }

        /// <summary>
        /// Returns a set of modules that will get some metadata emitted into the output module
        /// </summary>
        public abstract IEnumerable<ModuleDesc> GetCompilationModulesWithMetadata();

        public byte[] GetMetadataBlob(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _metadataBlob;
        }

        public IEnumerable<MetadataMapping<MetadataType>> GetTypeDefinitionMapping(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _typeMappings;
        }

        public IEnumerable<MetadataMapping<MethodDesc>> GetMethodMapping(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _methodMappings;
        }

        public int GetMetadataHandleForMethod(NodeFactory factory, MethodDesc method)
        {
            if (!CanGenerateMetadata(method))
            {
                // We can end up here with reflection disabled or multifile compilation.
                // If we ever productize either, we'll need to do something different.
                // Scenarios that currently need this won't work in these modes.
                return 0;
            }

            EnsureMetadataGenerated(factory);
            return _methodHandleMap[method];
        }

        /// <summary>
        /// Gets the metadata handle of a method for the use of the runtime type loader (generic methods, generic virtual methods
        /// and so on), which identifies methods by their metadata. Unlike <see cref="GetMetadataHandleForMethod"/>, this returns
        /// a handle also for a method that is not available to reflection (see <see cref="MetadataBlockingPolicy.IsStripped(MethodDesc)"/>).
        /// The handle is not part of the type, so the reflection APIs don't find the method; the runtime rejects it when it is used
        /// to create a <c>MethodBase</c> (for example for the ldtoken in shared generic code).
        /// </summary>
        public int GetMetadataHandleForNativeLayout(NodeFactory factory, MethodDesc method)
        {
            if (_detachedMethods.Contains(method))
            {
                EnsureMetadataGenerated(factory);
                return _methodHandleMap[method];
            }

            // The detached methods are collected when the dependency analysis marks a stripped generic method as needing native layout.
            Debug.Assert(!method.HasInstantiation || !IsStripped(method));
            return GetMetadataHandleForMethod(factory, method);
        }

        public IEnumerable<MethodDesc> GetDetachedMethods() => _detachedMethods;

        protected void AddDetachedMethod(MethodDesc method) => _detachedMethods.Add(method);

        public IEnumerable<MetadataMapping<FieldDesc>> GetFieldMapping(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _fieldMappings;
        }

        public int GetMetadataHandleForField(NodeFactory factory, FieldDesc field)
        {
            if (!CanGenerateMetadata(field))
            {
                // We can end up here with reflection disabled or multifile compilation.
                // If we ever productize either, we'll need to do something different.
                // Scenarios that currently need this won't work in these modes.
                return 0;
            }

            EnsureMetadataGenerated(factory);
            return _fieldHandleMap[field];
        }

        public IEnumerable<StackTraceMapping> GetStackTraceMapping(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _stackTraceMappings;
        }

        public IEnumerable<ReflectionStackTraceMapping> GetReflectionStackTraceMappings(NodeFactory factory)
        {
            EnsureMetadataGenerated(factory);
            return _reflectionStackTraceMappings;
        }

        internal IEnumerable<DispatchCellNode> GetDispatchCells()
        {
            return _dispatchCells;
        }

        internal IEnumerable<NonGCStaticsNode> GetCctorContextMapping()
        {
            return _cctorContextsGenerated;
        }

        internal IEnumerable<MetadataType> GetTypesWithStaticBases()
        {
            var allTypes = new SortedSet<MetadataType>(CompilerComparer.Instance);
            allTypes.UnionWith(_typesWithNonGCStaticsGenerated);
            allTypes.UnionWith(_typesWithGCStaticsGenerated);
            allTypes.UnionWith(_typesWithThreadStaticsGenerated);
            return allTypes;
        }

        internal bool HasNonGcStaticBase(MetadataType type) => _typesWithNonGCStaticsGenerated.Contains(type);
        internal bool HasGcStaticBase(MetadataType type) => _typesWithGCStaticsGenerated.Contains(type);
        internal bool HasThreadStaticBase(MetadataType type) => _typesWithThreadStaticsGenerated.Contains(type);
        internal bool HasConstructedEEType(TypeDesc type) => _typesWithConstructedEETypesGenerated.Contains(type);

        internal IEnumerable<TypeGVMEntriesNode> GetTypeGVMEntries()
        {
            return _typeGVMEntries;
        }

        internal IEnumerable<DefType> GetTypesWithStructMarshalling()
        {
            return _typesWithStructMarshalling;
        }

        internal IEnumerable<DefType> GetTypesWithDelegateMarshalling()
        {
            return _typesWithDelegateMarshalling;
        }

        public IEnumerable<MethodDesc> GetReflectableMethods()
        {
            return _reflectableMethods;
        }

        public IEnumerable<TypeDesc> GetTypeTemplates()
        {
            return _typeTemplates;
        }

        public IEnumerable<FrozenObjectNode> GetFrozenObjects()
        {
            return _frozenObjects;
        }

        public IEnumerable<MetadataType> GetTypesWithGenericStaticBaseInfos()
        {
            return _typesWithGenericStaticBaseInfo;
        }

        public IEnumerable<MethodDesc> GetGenericMethodHashtableEntries()
        {
            return _genericMethodHashtableEntries;
        }

        public IEnumerable<MethodDesc> GetExactMethodHashtableEntries()
        {
            return _exactMethodHashtableEntries;
        }

        public bool IsInterfaceUsed(TypeDesc type)
        {
            Debug.Assert(type.IsTypeDefinition);
            return _usedInterfaces.Contains(type);
        }

        internal IEnumerable<IMethodBodyNode> GetCompiledMethodBodies()
        {
            return _methodBodiesGenerated;
        }

        internal IEnumerable<UnboxingStubNode> GetUnboxingStubs() => _unboxingStubsGenerated;

        internal bool TypeGeneratesEEType(TypeDesc type)
        {
            return _typesWithEETypesGenerated.Contains(type);
        }

        internal IEnumerable<TypeDesc> GetTypesWithEETypes()
        {
            return _typesWithEETypesGenerated;
        }

        internal IEnumerable<TypeDesc> GetTypesWithConstructedEETypes()
        {
            return _typesWithConstructedEETypesGenerated;
        }

        internal IEnumerable<NativeLayoutTemplateMethodSignatureVertexNode> GetTemplateMethodEntries()
        {
            return _templateMethodEntries;
        }

        /// <summary>
        /// Returns true if the type has no reflection metadata. Types that disable private reflection ("stripped") don't make
        /// the types that merely mention them (generic instantiations over them, arrays of them, ...) blocked.
        /// Types that are blocked for other reasons still do.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="mentioned">True if the type is only mentioned (for example as the argument of a custom attribute), so
        /// it is not blocked if it is stripped.</param>
        public bool IsReflectionBlocked(TypeDesc type, bool mentioned = false)
        {
            switch (type.Category)
            {
                case TypeFlags.SzArray:
                case TypeFlags.Array:
                case TypeFlags.Pointer:
                case TypeFlags.ByRef:
                    TypeDesc parameterType = ((ParameterizedType)type).ParameterType;

                    if (parameterType.IsCanonicalDefinitionType(CanonicalFormKind.Any))
                        return false;

                    return IsReflectionBlocked(parameterType, mentioned: true);

                case TypeFlags.FunctionPointer:
                    MethodSignature pointerSignature = ((FunctionPointerType)type).Signature;

                    for (int i = 0; i < pointerSignature.Length; i++)
                        if (IsReflectionBlocked(pointerSignature[i], mentioned: true))
                            return true;

                    return IsReflectionBlocked(pointerSignature.ReturnType, mentioned: true);

                default:
                    Debug.Assert(type.IsDefType);

                    TypeDesc typeDefinition = type.GetTypeDefinition();
                    if (type != typeDefinition)
                    {
                        if (IsDefinitionBlocked((MetadataType)typeDefinition, mentioned))
                            return true;

                        foreach (TypeDesc argument in type.Instantiation)
                        {
                            if (IsReflectionBlocked(argument, mentioned: true) && !argument.IsCanonicalDefinitionType(CanonicalFormKind.Any))
                                return true;
                        }

                        return false;
                    }

                    return IsDefinitionBlocked((MetadataType)type, mentioned);
            }

            bool IsDefinitionBlocked(MetadataType definition, bool ignoreStripped)
                => ignoreStripped ? _blockingPolicy.IsHardBlocked(definition) : _blockingPolicy.IsBlocked(definition);
        }

        protected bool IsReflectionBlocked(Instantiation instantiation)
        {
            foreach (TypeDesc type in instantiation)
            {
                if (IsReflectionBlocked(type, mentioned: true) && !type.IsCanonicalDefinitionType(CanonicalFormKind.Any))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns true if the type is stripped, that is if it is not public in an assembly that disables private reflection.
        /// </summary>
        public bool IsStripped(MetadataType type) => _blockingPolicy.IsStripped(type);

        /// <summary>
        /// Returns true if the type is not available to reflection because it is not externally visible in an assembly that disables private reflection.
        /// </summary>
        public bool IsHidden(MetadataType type) => _blockingPolicy.IsHidden(type);

        /// <summary>
        /// Returns true if the method is not available to reflection because it is not public in an assembly that disables private reflection.
        /// </summary>
        public bool IsStripped(MethodDesc method) => _blockingPolicy.IsStripped(method.GetTypicalMethodDefinition());

        public bool IsReflectionBlocked(FieldDesc field)
        {
            FieldDesc typicalFieldDefinition = field.GetTypicalFieldDefinition();
            if (typicalFieldDefinition != field && IsReflectionBlocked(field.OwningType.Instantiation))
            {
                return true;
            }

            return _blockingPolicy.IsBlocked(typicalFieldDefinition);
        }

        public bool IsReflectionBlocked(MethodDesc method)
        {
            MethodDesc methodDefinition = method.GetMethodDefinition();
            if (method != methodDefinition && IsReflectionBlocked(method.Instantiation))
            {
                return true;
            }

            MethodDesc typicalMethodDefinition = methodDefinition.GetTypicalMethodDefinition();
            if (typicalMethodDefinition != methodDefinition && IsReflectionBlocked(method.OwningType.Instantiation))
            {
                return true;
            }

            return _blockingPolicy.IsBlocked(typicalMethodDefinition);
        }

        public bool IsManifestResourceBlocked(NodeFactory factory, Internal.TypeSystem.Ecma.EcmaModule module, string resourceName)
        {
            if (_resourceBlockingPolicy.IsManifestResourceBlocked(module, resourceName))
                return true;

            // If this is a resource strings resource but we don't actually need it, block it.
            if (InlineableStringsResourceNode.IsInlineableStringsResource(module, resourceName)
                && !factory.InlineableStringResource(module).Marked)
                return true;

            return false;
        }

        public bool CanGenerateMetadata(MetadataType type)
        {
            return (GetMetadataCategory(type) & MetadataCategory.Description) != 0;
        }

        public bool CanGenerateMetadata(MethodDesc method)
        {
            Debug.Assert(method.IsTypicalMethodDefinition);
            return (GetMetadataCategory(method) & MetadataCategory.Description) != 0;
        }

        public bool CanGenerateMetadata(FieldDesc field)
        {
            Debug.Assert(field.IsTypicalFieldDefinition);
            return (GetMetadataCategory(field) & MetadataCategory.Description) != 0;
        }

        /// <summary>
        /// Gets the metadata category for a compiled method body in the current compilation.
        /// The method will only get called with '<paramref name="method"/>' that has a compiled method body
        /// in this compilation.
        /// Note that if this method doesn't return <see cref="MetadataCategory.Description"/>, it doesn't mean
        /// that the method never has metadata. The metadata might just be generated in a different compilation.
        /// </summary>
        protected abstract MetadataCategory GetMetadataCategory(MethodDesc method);

        /// <summary>
        /// Gets the metadata category for a generated type in the current compilation.
        /// The method can assume it will only get called with '<paramref name="type"/>' that has an MethodTable generated
        /// in the current compilation.
        /// Note that if this method doesn't return <see cref="MetadataCategory.Description"/>, it doesn't mean
        /// that the method never has metadata. The metadata might just be generated in a different compilation.
        /// </summary>
        protected abstract MetadataCategory GetMetadataCategory(TypeDesc type);
        protected abstract MetadataCategory GetMetadataCategory(FieldDesc field);

        public virtual void GetDependenciesDueToAccess(IDependencySink dependencies, NodeFactory factory, MethodIL methodIL, TypeDesc accessedType)
        {
        }

        public virtual void GetDependenciesDueToAccess(IDependencySink dependencies, NodeFactory factory, MethodIL methodIL, MethodDesc calledMethod)
        {
        }

        public virtual void GetDependenciesDueToAccess(IDependencySink dependencies, NodeFactory factory, MethodIL methodIL, FieldDesc writtenField)
        {
        }

        public virtual DependencyList GetDependenciesForCustomAttribute(NodeFactory factory, MethodDesc attributeCtor, CustomAttributeValue decodedValue, TypeSystemEntity parent)
        {
            return null;
        }

        public virtual void NoteOverridingMethod(MethodDesc baseMethod, MethodDesc overridingMethod, TypeSystemEntity origin = null)
        {
        }
    }

    public readonly struct MetadataMapping<TEntity>
    {
        public readonly TEntity Entity;
        public readonly int MetadataHandle;

        public MetadataMapping(TEntity entity, int metadataHandle)
            => (Entity, MetadataHandle) = (entity, metadataHandle);
    }

    public readonly struct StackTraceMapping
    {
        public readonly MethodDesc Method;
        public readonly int OwningTypeHandle;
        public readonly int MethodSignatureHandle;
        public readonly int MethodNameHandle;
        public readonly int MethodInstantiationArgumentCollectionHandle;
        public readonly StackTraceRecordFlags Flags;

        public StackTraceMapping(MethodDesc method, int owningTypeHandle, int methodSignatureHandle, int methodNameHandle, int methodInstantiationArgumentCollectionHandle, StackTraceRecordFlags flags)
            => (Method, OwningTypeHandle, MethodSignatureHandle, MethodNameHandle, MethodInstantiationArgumentCollectionHandle, Flags)
            = (method, owningTypeHandle, methodSignatureHandle, methodNameHandle, methodInstantiationArgumentCollectionHandle, flags);
    }

    public readonly struct ReflectionStackTraceMapping
    {
        public readonly MethodDesc Method;
        public readonly int OwningTypeHandle;
        public readonly int MethodHandle;

        public ReflectionStackTraceMapping(MethodDesc method, int owningTypeHandle, int methodHandle)
            => (Method, OwningTypeHandle, MethodHandle) = (method, owningTypeHandle, methodHandle);
    }

    [Flags]
    public enum StackTraceRecordFlags
    {
        None = 0,
        IsHidden = 1,
        HasLineNumbers = 2,
    }

    public readonly struct StackTraceRecordData
    {
        public readonly MethodDesc Method;
        public readonly MetadataRecord OwningType;
        public readonly MetadataRecord MethodSignature;
        public readonly MetadataRecord MethodName;
        public readonly MetadataRecord MethodInstantiationArgumentCollection;
        public readonly StackTraceRecordFlags Flags;

        public StackTraceRecordData(MethodDesc method, MetadataRecord owningType, MetadataRecord methodSignature, MetadataRecord methodName, MetadataRecord methodInstantiationArgumentCollection, StackTraceRecordFlags flags)
            => (Method, OwningType, MethodSignature, MethodName, MethodInstantiationArgumentCollection, Flags)
            = (method, owningType, methodSignature, methodName, methodInstantiationArgumentCollection, flags);
    }

    [Flags]
    public enum MetadataCategory
    {
        None = 0x00,
        Description = 0x01,
        RuntimeMapping = 0x02,
    }

    [Flags]
    public enum MetadataManagerOptions
    {
        DehydrateData = 0x01,
    }
}
