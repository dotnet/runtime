// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.DependencyAnalysis.ReadyToRun;
using ILCompiler.DependencyAnalysisFramework;
using ILCompiler.Win32Resources;

using Internal.IL;
using Internal.JitInterface;
using Internal.TypeSystem;
using Internal.Text;
using Internal.TypeSystem.Ecma;
using Internal.CorConstants;
using Internal.ReadyToRunConstants;
using ILCompiler.ReadyToRun.TypeSystem;
using ILCompiler.ReadyToRun;

using DependencyList = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.DependencyList;
using DependencySink = ILCompiler.DependencyAnalysisFramework.DependencyNodeCore<ILCompiler.DependencyAnalysis.NodeFactory>.DependencySink;

namespace ILCompiler.DependencyAnalysis
{
    public struct NodeCache<TKey, TValue>
    {
        private Func<TKey, TValue> _creator;
        private ConcurrentDictionary<TKey, TValue> _cache;

        public NodeCache(Func<TKey, TValue> creator, IEqualityComparer<TKey> comparer)
        {
            _creator = creator;
            _cache = new ConcurrentDictionary<TKey, TValue>(comparer);
        }

        public NodeCache(Func<TKey, TValue> creator)
        {
            _creator = creator;
            _cache = new ConcurrentDictionary<TKey, TValue>();
        }

        public TValue GetOrAdd(TKey key)
        {
            return _cache.GetOrAdd(key, _creator);
        }

        public ICollection<TValue> Values => _cache.Values;
    }

    public enum TypeValidationRule
    {
        Automatic,
        AutomaticWithLogging,
        AlwaysValidate,
        SkipTypeValidation
    }

    public struct NodeFactoryOptimizationFlags
    {
        public bool OptimizeAsyncMethods;
        public TypeValidationRule TypeValidation;
        public int DeterminismStress;
        public bool PrintReproArgs;
        public bool EnableCachedInterfaceDispatchSupport;
        public bool GenerateUnboxingStubs;
        public bool AuxiliaryModules;
        public bool IsComponentModule;
        public bool StripInliningInfo;
        public bool StripDebugInfo;
        public bool StripILBodies;
        public bool PgoInstrumentation;
        public HashSet<MethodDesc> CompiledMethodDefs;
    }

    // To make the code future compatible to the composite R2R story
    // do NOT attempt to pass and store _inputModule here
    public sealed partial class NodeFactory
    {
        private bool _markingComplete;

        internal List<Import> DeferredImportPlacement { get; set; }

        internal void CompleteDeferredImportPlacement()
        {
            List<Import> imports = DeferredImportPlacement;
            DeferredImportPlacement = null;
            foreach (Import import in imports)
            {
                import.CompleteDeferredPlacement(this);
            }
        }

        public CompilerTypeSystemContext TypeSystemContext { get; }

        public TargetDetails Target { get; }

        public ReadyToRunContainerFormat Format { get; }

        public ReadyToRunCompilationModuleGroupBase CompilationModuleGroup { get; }

        public ProfileDataManager ProfileDataManager { get; }

        public NameMangler NameMangler { get; }

        public MetadataManager MetadataManager { get; }

        public ObjectDataInterner ObjectInterner { get; }

        public CompositeImageSettings CompositeImageSettings { get; set; }

        public readonly NodeFactoryOptimizationFlags OptimizationFlags;

        public ulong ImageBase;

        private List<ILBodyFixupSignature> _markedILBodyFixupSignatures = new List<ILBodyFixupSignature>();

        public bool MarkingComplete => _markingComplete;

        public void GenerateHotColdMap(DependencyAnalyzerBase<NodeFactory> dependencyGraph)
        {
            if (HotColdMap == null)
            {
                HotColdMap = new HotColdMapNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.HotColdMap, HotColdMap);
                dependencyGraph.AddRoot(HotColdMap, "HotColdMap is generated because there is cold code");
            }
        }

        public void SetMarkingComplete()
        {
            _markingComplete = true;
            ILCompiler.DependencyAnalysis.ReadyToRun.ILBodyFixupSignature.NotifyComplete(this, _markedILBodyFixupSignatures);
            _markedILBodyFixupSignatures = null;
        }

        public void AddMarkedILBodyFixupSignature(ILBodyFixupSignature sig)
        {
            _markedILBodyFixupSignatures.Add(sig);
        }

        private NodeCache<MethodDesc, MethodWithGCInfo> _localMethodCache;

        public MethodWithGCInfo CompiledMethodNode(MethodDesc method)
        {
            Debug.Assert(CompilationModuleGroup.ContainsMethodBody(method, false));
            Debug.Assert(method == method.GetCanonMethodTarget(CanonicalFormKind.Specific));
            return _localMethodCache.GetOrAdd(method);
        }

        private bool CanPrecompileUnboxingStub(MethodDesc targetMethod)
        {
            if (!CompilationModuleGroup.ContainsMethodBody(targetMethod, false))
                return false;

            // The IL implementation of the generic unboxing thunk does not support a MethodDesc
            // generic context. Wasm uses a generated assembly stub for this case instead.
            if (targetMethod.RequiresInstMethodDescArg() && Target.Architecture != TargetArchitecture.Wasm32)
                return false;

            // TODO See comment in UnboxingThunk.EmitIL
            if (targetMethod.IsAsyncCall())
                return false;

            return true;
        }

        /// <summary>
        /// Does an instance method on a value type need an unboxing thunk, i.e. can it be entered
        /// with a boxed 'this'? Interface implementations and virtual overrides are both emitted as
        /// virtual by compilers, so IsVirtual covers both.
        /// </summary>
        public bool NeedsUnboxingStub(MethodDesc method)
        {
            return OptimizationFlags.GenerateUnboxingStubs
                && method.OwningType.IsValueType
                && !method.Signature.IsStatic
                && method.IsVirtual
                && CanPrecompileUnboxingStub(method);
        }

        public DependencyNodeCore<NodeFactory> UnboxingStub(MethodDesc targetMethod)
        {
            Debug.Assert(NeedsUnboxingStub(targetMethod));

            if (Target.Architecture == TargetArchitecture.Wasm32)
            {
                return _wasmUnboxingStubTargets.GetOrAdd(targetMethod);
            }

            ModuleDesc ownerModule = ((MetadataType)targetMethod.GetTypicalMethodDefinition().OwningType).Module;
            MethodDesc thunk = targetMethod.IsSharedByGenericInstantiations && !targetMethod.HasInstantiation
                ? TypeSystemContext.GetSpecialUnboxingThunk(targetMethod, ownerModule)
                : TypeSystemContext.GetUnboxingThunk(targetMethod, ownerModule);

            return _localMethodCache.GetOrAdd(thunk);
        }

        private WasmUnboxingStubTargetNode CreateWasmUnboxingStubTargetNode(MethodDesc targetMethod)
        {
            ModuleDesc ownerModule = ((MetadataType)targetMethod.GetTypicalMethodDefinition().OwningType).Module;
            MethodDesc thunk = targetMethod.IsSharedByGenericInstantiations && !targetMethod.HasInstantiation
                ? TypeSystemContext.GetSpecialUnboxingThunk(targetMethod, ownerModule)
                : TypeSystemContext.GetUnboxingThunk(targetMethod, ownerModule);
            UnboxingStubKind kind = targetMethod.RequiresInstMethodDescArg()
                ? UnboxingStubKind.MethodDesc
                : (targetMethod.RequiresInstMethodTableArg() ? UnboxingStubKind.MethodTable : UnboxingStubKind.Normal);
            WasmSignature signature = WasmLowering.GetSignature(thunk.Signature, WasmLowering.LoweringFlags.None);
            WasmSignature targetSignature = WasmLowering.GetSignature(targetMethod);
            WasmTypeNode targetType = WasmTypeNode(targetSignature);
            bool hasReturnBuffer = kind != UnboxingStubKind.Normal && signature.SignatureString[0] == 'S';
            WasmUnboxingStubNode stub = _wasmUnboxingStubs.GetOrAdd(
                new WasmUnboxingStubKey(signature, targetType, kind, hasReturnBuffer));
            return new WasmUnboxingStubTargetNode(targetMethod, signature, stub);
        }

        private NodeCache<TypeDesc, AllMethodsOnTypeNode> _allMethodsOnType;

        public AllMethodsOnTypeNode AllMethodsOnType(TypeDesc type)
        {
            return _allMethodsOnType.GetOrAdd(type.ConvertToCanonForm(CanonicalFormKind.Specific));
        }

        private NodeCache<TypeDesc, InheritedVirtualMethodsNode> _inheritedVirtualMethods;

        private InheritedVirtualMethodsNode InheritedVirtualMethods(TypeDesc type)
        {
            return _inheritedVirtualMethods.GetOrAdd(type);
        }

        private NodeCache<ArrayType, ArrayInterfaceMethodsNode> _arrayInterfaceMethods;

        public ArrayInterfaceMethodsNode ArrayInterfaceMethods(ArrayType arrayType)
        {
            return _arrayInterfaceMethods.GetOrAdd((ArrayType)arrayType.ConvertToCanonForm(CanonicalFormKind.Specific));
        }

        public void AddVirtualMethodDiscoveryDependencies(DependencySink dependencies, TypeDesc type)
        {
            if (CompilationCurrentPhase != 0)
                return;

            type = type.ConvertToCanonForm(CanonicalFormKind.Specific);

            // We record the usage of this type, so that virtual method dependency analysis can resolve implementations.
            // GVMDependenciesNode uses this for generic virtual methods (dynamic dependencies).
            // InheritedVirtualMethodsNode uses conditional static dependencies for non-GVM virtual methods.
            if (!type.IsGenericDefinition &&
                !type.IsInterface &&
                type.IsDefType &&
                CompilationModuleGroup.VersionsWithType(type))
            {
                dependencies.Add(InheritedVirtualMethods(type), "Inherited virtual/interface methods on type");
            }
            // Arrays implement the generic collection interfaces through SZArrayHelper. Discover those
            // implementations so that e.g. ((ICollection<int>)intArray).Count gets discovered.
            else if (type.IsSzArray)
            {
                dependencies.Add(ArrayInterfaceMethods((ArrayType)type), "Array generic interface methods");
            }
        }

        private NodeCache<MethodDesc, GVMDependenciesNode> _gvmDependenciesNode;

        public GVMDependenciesNode GVMDependencies(MethodDesc method)
        {
            Debug.Assert(method.IsVirtual);
            MethodDesc canonMethod = method.GetCanonMethodTarget(CanonicalFormKind.Specific);
            MethodDesc canonSlotMethodDefinition = MetadataVirtualMethodAlgorithm.FindSlotDefiningMethodForVirtualMethod(canonMethod.GetMethodDefinition());
            return _gvmDependenciesNode.GetOrAdd(canonSlotMethodDefinition.MakeInstantiatedMethod(canonMethod.Instantiation));
        }

        private NodeCache<MethodDesc, VirtualMethodUseNode> _virtualMethodUseNodes;

        public VirtualMethodUseNode VirtualMethodUse(MethodDesc method)
        {
            Debug.Assert(method.IsVirtual);
            Debug.Assert(!method.HasInstantiation);
            MethodDesc canonMethod = method.GetCanonMethodTarget(CanonicalFormKind.Specific);
            canonMethod = MetadataVirtualMethodAlgorithm.FindSlotDefiningMethodForVirtualMethod(canonMethod);
            return _virtualMethodUseNodes.GetOrAdd(canonMethod);
        }

        private NodeCache<ReadyToRunGenericHelperKey, ISymbolNode> _genericReadyToRunHelpersFromDict;

        public ISymbolNode ReadyToRunHelperFromDictionaryLookup(ReadyToRunHelperId id, object target, TypeSystemEntity dictionaryOwner)
        {
            return _genericReadyToRunHelpersFromDict.GetOrAdd(new ReadyToRunGenericHelperKey(id, target, dictionaryOwner));
        }

        private NodeCache<ReadyToRunGenericHelperKey, ISymbolNode> _genericReadyToRunHelpersFromType;

        public ISymbolNode ReadyToRunHelperFromTypeLookup(ReadyToRunHelperId id, object target, TypeSystemEntity dictionaryOwner)
        {
            return _genericReadyToRunHelpersFromType.GetOrAdd(new ReadyToRunGenericHelperKey(id, target, dictionaryOwner));
        }

        private struct ReadyToRunGenericHelperKey : IEquatable<ReadyToRunGenericHelperKey>
        {
            public readonly object Target;
            public readonly TypeSystemEntity DictionaryOwner;
            public readonly ReadyToRunHelperId HelperId;

            public ReadyToRunGenericHelperKey(ReadyToRunHelperId helperId, object target, TypeSystemEntity dictionaryOwner)
            {
                HelperId = helperId;
                Target = target;
                DictionaryOwner = dictionaryOwner;
            }

            public bool Equals(ReadyToRunGenericHelperKey other)
                => HelperId == other.HelperId && DictionaryOwner == other.DictionaryOwner && Target.Equals(other.Target);
            public override bool Equals(object obj) => obj is ReadyToRunGenericHelperKey && Equals((ReadyToRunGenericHelperKey)obj);
            public override int GetHashCode()
            {
                int hashCode = (int)HelperId * 0x5498341 + 0x832424;
                hashCode = hashCode * 23 + Target.GetHashCode();
                hashCode = hashCode * 23 + DictionaryOwner.GetHashCode();
                return hashCode;
            }
        }

        private struct ModuleAndIntValueKey : IEquatable<ModuleAndIntValueKey>
        {
            public readonly int IntValue;
            public readonly EcmaModule Module;

            public ModuleAndIntValueKey(int integer, EcmaModule module)
            {
                IntValue = integer;
                Module = module;
            }

            public bool Equals(ModuleAndIntValueKey other) => IntValue == other.IntValue && Module == other.Module;
            public override bool Equals(object obj) => obj is ModuleAndIntValueKey && Equals((ModuleAndIntValueKey)obj);
            public override int GetHashCode()
            {
                int hashCode = IntValue * 0x5498341 + 0x832424;
                if (Module == null)
                    return hashCode;
                return hashCode * 23 + Module.GetHashCode();
            }
        }

        public NodeFactory(
            CompilerTypeSystemContext context,
            ReadyToRunCompilationModuleGroupBase compilationModuleGroup,
            ProfileDataManager profileDataManager,
            NameMangler nameMangler,
            CopiedCorHeaderNode corHeaderNode,
            DebugDirectoryNode debugDirectoryNode,
            ResourceData win32Resources,
            ReadyToRunFlags flags,
            NodeFactoryOptimizationFlags nodeFactoryOptimizationFlags,
            ReadyToRunContainerFormat format,
            ulong imageBase,
            EcmaModule associatedModule,
            int genericCycleDepthCutoff, int genericCycleBreadthCutoff)
        {
            OptimizationFlags = nodeFactoryOptimizationFlags;
            TypeSystemContext = context;
            CompilationModuleGroup = compilationModuleGroup;
            ProfileDataManager = profileDataManager;
            Target = context.Target;
            NameMangler = nameMangler;
            MetadataManager = new ReadyToRunTableManager(context);
            CopiedCorHeaderNode = corHeaderNode;
            DebugDirectoryNode = debugDirectoryNode;
            Resolver = compilationModuleGroup.Resolver;
            Format = format;

            Header = new GlobalHeaderNode(flags, associatedModule);
            ImageBase = imageBase;
            if (!win32Resources.IsEmpty)
                Win32ResourcesNode = new Win32ResourcesNode(win32Resources);

            if (CompilationModuleGroup.IsCompositeBuildMode)
            {
                // Create a null top-level signature context to force producing module overrides for all signaturess
                SignatureContext = new SignatureContext(null, Resolver);
            }
            else
            {
                SignatureContext = new SignatureContext(CompilationModuleGroup.CompilationModuleSet.Single(), Resolver);
            }

            CreateNodeCaches();

            ObjectInterner = new ObjectDataInterner(new CopiedMethodILDeduplicator(() => _copiedMethodIL.Values));

            if (genericCycleBreadthCutoff >= 0 || genericCycleDepthCutoff >= 0)
            {
                _genericCycleDetector = new LazyGenericsSupport.GenericCycleDetector(
                    depthCutoff: genericCycleDepthCutoff,
                    breadthCutoff: genericCycleBreadthCutoff);
            }
        }

        private void CreateNodeCaches()
        {
            _allMethodsOnType = new NodeCache<TypeDesc, AllMethodsOnTypeNode>(type =>
            {
                return new AllMethodsOnTypeNode(type);
            });

            _inheritedVirtualMethods = new NodeCache<TypeDesc, InheritedVirtualMethodsNode>(type =>
            {
                return new InheritedVirtualMethodsNode(type);
            });

            _gvmDependenciesNode = new NodeCache<MethodDesc, GVMDependenciesNode>(method =>
            {
                return new GVMDependenciesNode(method);
            });

            _arrayInterfaceMethods = new NodeCache<ArrayType, ArrayInterfaceMethodsNode>(arrayType =>
            {
                return new ArrayInterfaceMethodsNode(arrayType);
            });

            _virtualMethodUseNodes = new NodeCache<MethodDesc, VirtualMethodUseNode>(method =>
            {
                return new VirtualMethodUseNode(method);
            });

            _genericReadyToRunHelpersFromDict = new NodeCache<ReadyToRunGenericHelperKey, ISymbolNode>(helperKey =>
            {
                return new DelayLoadHelperImport(
                    this,
                    HelperImports,
                    GetGenericStaticHelper(helperKey.HelperId),
                    TypeSignature(
                        ReadyToRunFixupKind.Invalid,
                        (TypeDesc)helperKey.Target));
            });

            _genericReadyToRunHelpersFromType = new NodeCache<ReadyToRunGenericHelperKey, ISymbolNode>(helperKey =>
            {
                return new DelayLoadHelperImport(
                    this,
                    HelperImports,
                    GetGenericStaticHelper(helperKey.HelperId),
                    TypeSignature(
                        ReadyToRunFixupKind.Invalid,
                        (TypeDesc)helperKey.Target));
            });

            _constructedHelpers = new NodeCache<ReadyToRunHelper, Import>(helperId =>
            {
                return new Import(EagerImports, new ReadyToRunHelperSignature(helperId));
            });

            _wasmHelperImports = new NodeCache<ReadyToRunHelper, ExternFunctionSymbolNode>(helperId =>
            {
                (string Name, int ArgumentCount, bool ReturnsValue, bool IsUnmanaged) helper = helperId switch
                {
                    ReadyToRunHelper.NewObject => ("RhpNew", 1, true, false),
                    ReadyToRunHelper.NewArray => ("RhpNewVariableSizeObject", 2, true, false),
                    // Hosts bind the fast allocation helpers to RhpNew/RhpNewVariableSizeObject when the runtime
                    // configuration requires the general helpers (see WasmAllowFastAllocationHelpers).
                    ReadyToRunHelper.NewFast => ("RhpNewFast", 1, true, false),
                    ReadyToRunHelper.NewFastAlign8 => ("RhpNewFastAlign8", 1, true, false),
                    ReadyToRunHelper.NewFastMisalign => ("RhpNewFastMisalign", 1, true, false),
                    ReadyToRunHelper.NewArrayFast => ("RhpNewArrayFast", 2, true, false),
                    ReadyToRunHelper.NewPtrArrayFast => ("RhpNewPtrArrayFast", 2, true, false),
                    ReadyToRunHelper.NewArrayFastAlign8 => ("RhpNewArrayFastAlign8", 2, true, false),
                    ReadyToRunHelper.NewMaybeFrozenArray => ("RhpNewArrayMaybeFrozen", 2, true, false),
                    ReadyToRunHelper.Throw => ("IL_Throw", 1, false, false),
                    ReadyToRunHelper.ThrowExact => ("IL_ThrowExact", 1, false, false),
                    ReadyToRunHelper.Rethrow => ("IL_Rethrow", 0, false, false),
                    ReadyToRunHelper.PInvokeBegin => ("JIT_PInvokeBegin", 1, false, false),
                    ReadyToRunHelper.PInvokeEnd => ("JIT_PInvokeEnd", 1, false, false),
                    ReadyToRunHelper.WriteBarrier => ("RhpAssignRef", 2, false, true),
                    ReadyToRunHelper.CheckedWriteBarrier => ("RhpCheckedAssignRef", 2, false, true),
                    _ => (null, 0, false, false),
                };
                if (helper.Name is null)
                {
                    return null;
                }

                TypeDesc intPtrType = TypeSystemContext.GetWellKnownType(WellKnownType.IntPtr);
                TypeDesc[] parameters = new TypeDesc[helper.ArgumentCount];
                Array.Fill(parameters, intPtrType);
                MethodSignature signature = new MethodSignature(MethodSignatureFlags.Static, 0,
                    helper.ReturnsValue ? intPtrType : TypeSystemContext.GetWellKnownType(WellKnownType.Void), parameters);
                Utf8String name = new Utf8String(helper.Name);

                // The FCALLs and P/Invoke helpers use the managed Wasm ABI but ignore the portable-entrypoint context.
                // Write barriers use the stackless native ABI instead.
                return new ExternFunctionSymbolNode(name, signature,
                    isUnmanagedCallersOnly: helper.IsUnmanaged, isAsyncCall: false, hasGenericContextArg: false,
                    linkageMetadata: new WasmLinkageMetadata(name, new Utf8String("webcil")));
            });

            _importThunks = new NodeCache<ImportThunkKey, ISymbolDefinitionNode>(key =>
            {
                return new ImportThunk(this, key.Helper, key.ContainingImportSection, key.UseVirtualCall, key.UseJumpableStub);
            });

            _wasmImportThunks = new NodeCache<WasmImportThunkKey, ISymbolDefinitionNode>(key =>
            {
                return new WasmImportThunk(this, key.Signature, key.Helper, key.UseJumpableStub);
            });

            _wasmImportThunkPortableEntrypoints = new NodeCache<WasmImportThunkPortableEntrypointKey, ISymbolDefinitionNode>(key =>
            {
                return new WasmImportThunkPortableEntrypoint(this, key.Import);
            });

            _wasmR2RToInterpreterThunks = new NodeCache<WasmSignature, WasmR2RToInterpreterThunkNode>(key =>
            {
                return new WasmR2RToInterpreterThunkNode(this, key);
            });

            _wasmInterpreterToCompiledCodeThunks = new NodeCache<WasmSignature, WasmInterpreterToCompiledCodeThunkNode>(key =>
            {
                return new WasmInterpreterToCompiledCodeThunkNode(this, key);
            });

            _wasmClosedStaticRetBufThunks = new NodeCache<WasmClosedStaticRetBufThunkKey, WasmClosedStaticRetBufThunkNode>(key =>
            {
                return new WasmClosedStaticRetBufThunkNode(this, key.Signature);
            });

            _wasmVirtualDispatchThunks = new NodeCache<WasmVirtualDispatchThunkKey, WasmVirtualDispatchThunkNode>(key =>
            {
                return new WasmVirtualDispatchThunkNode(this, key.Signature);
            });

            _wasmUnboxingStubs = new NodeCache<WasmUnboxingStubKey, WasmUnboxingStubNode>(key =>
            {
                return new WasmUnboxingStubNode(this, key.Signature, key.TargetType, key.Kind, key.HasReturnBuffer);
            });

            _wasmUnboxingStubTargets = new NodeCache<MethodDesc, WasmUnboxingStubTargetNode>(CreateWasmUnboxingStubTargetNode);

            _importMethods = new NodeCache<TypeAndMethod, IMethodNode>(CreateMethodEntrypoint);

            _localMethodCache = new NodeCache<MethodDesc, MethodWithGCInfo>(key =>
            {
                return new MethodWithGCInfo(key);
            });

            _methodSignatures = new NodeCache<MethodFixupKey, MethodFixupSignature>(key =>
            {
                return new MethodFixupSignature(
                    key.FixupKind,
                    key.TypeAndMethod.Method,
                    key.TypeAndMethod.IsInstantiatingStub
                );
            });

            _typeSignatures = new NodeCache<TypeFixupKey, TypeFixupSignature>(key =>
            {
                return new TypeFixupSignature(key.FixupKind, key.TypeDesc);
            });

            _virtualResolutionSignatures = new NodeCache<VirtualResolutionFixupSignatureFixupKey, VirtualResolutionFixupSignature>(key =>
            {
                return new ReadyToRun.VirtualResolutionFixupSignature(key.FixupKind, key.DeclMethod, key.ImplType, key.ImplMethod);
            });

            _dynamicHelperCellCache = new NodeCache<DynamicHelperCellKey, ISymbolNode>(key =>
            {
                return new DelayLoadHelperMethodImport(
                    this,
                    HelperImports,
                    ReadyToRunHelper.DelayLoad_Helper_Obj,
                    key.Method,
                    useVirtualCall: false,
                    useInstantiatingStub: true,
                    MethodSignature(
                        ReadyToRunFixupKind.VirtualEntry,
                        key.Method,
                        isInstantiatingStub: key.IsInstantiatingStub));
            });

            _copiedCorHeaders = new NodeCache<EcmaModule, CopiedCorHeaderNode>(module =>
            {
                return new CopiedCorHeaderNode(module);
            });

            _debugDirectoryEntries = new NodeCache<ModuleAndIntValueKey, DebugDirectoryEntryNode>(key =>
            {
                return new CopiedDebugDirectoryEntryNode(key.Module, key.IntValue);
            });

            _copiedMetadataBlobs = new NodeCache<EcmaModule, CopiedMetadataBlobNode>(module =>
            {
                return new CopiedMetadataBlobNode(module);
            });

            _copiedMethodIL = new NodeCache<MethodDesc, CopiedMethodILNode>(method =>
            {
                return new CopiedMethodILNode((EcmaMethod)method);
            });

            _copiedFieldRvas = new NodeCache<ModuleAndIntValueKey, CopiedFieldRvaNode>(key =>
            {
                return new CopiedFieldRvaNode(key.Module, key.IntValue);
            });

            _copiedStrongNameSignatures = new NodeCache<EcmaModule, CopiedStrongNameSignatureNode>(module =>
            {
                return new CopiedStrongNameSignatureNode(module);
            });

            _copiedManagedResources = new NodeCache<EcmaModule, CopiedManagedResourcesNode>(module =>
            {
                return new CopiedManagedResourcesNode(module);
            });

            _wasmTypeNodes = new(key =>
            {
                return new WasmTypeNode(key);
            });

            _externFunctionSymbols = new(key =>
            {
                return new ExternFunctionSymbolNode(key.Name, key.Signature, isUnmanagedCallersOnly: true,
                    isAsyncCall: false, hasGenericContextArg: false, new LinkageMetadata(key.Name));
            });

            _wasmMethodRelativeVirtualIPs = new(method =>
            {
                return new WasmMethodRelativeVirtualIPNode(this, method);
            });
            _wasmMethodFrameIdentities = new(method =>
            {
                return new WasmMethodFrameIdentityNode(this, method);
            });
        }

        public int CompilationCurrentPhase { get; private set; }

        public SignatureContext SignatureContext;

        public ModuleTokenResolver Resolver;

        public CopiedCorHeaderNode CopiedCorHeaderNode;

        public DebugDirectoryNode DebugDirectoryNode;

        public Win32ResourcesNode Win32ResourcesNode;

        public GlobalHeaderNode Header;

        public RuntimeFunctionsTableNode RuntimeFunctionsTable;

        internal WasmAsyncResumeInfoFixupsNode WasmAsyncResumeInfoFixups;

        public HotColdMapNode HotColdMap;

        public RuntimeFunctionsGCInfoNode RuntimeFunctionsGCInfo;

        public SymbolNodeRange DelayLoadMethodCallThunks;

        public InstanceEntryPointTableNode InstanceEntryPointTable;

        public ManifestMetadataTableNode ManifestMetadataTable;

        public ImportSectionsTableNode ImportSectionsTable;

        public InstrumentationDataTableNode InstrumentationDataTable;
        public PgoInstrumentationSchemaTableNode PgoInstrumentationSchemas { get; private set; }
        public InliningInfoNode CrossModuleInlningInfo;
        public ImportReferenceProvider ImportReferenceProvider;

        public Import ModuleImport;

        public ISymbolNode PersonalityRoutine;

        public ISymbolNode FilterFuncletPersonalityRoutine;

        public DebugInfoTableNode DebugInfoTable;

        public ImportSectionNode EagerImports;

        public ImportSectionNode EagerMethodImports;

        public ImportSectionNode EagerStringImports;

        public ImportSectionNode MethodImports;

        public ImportSectionNode DispatchImports;

        public ImportSectionNode StringImports;

        public ImportSectionNode HelperImports;
        public ImportSectionNode DelegateCtorImports;

        public ImportSectionNode PrecodeImports;

        public ImportSectionNode ILBodyPrecodeImports;

        private readonly ConcurrentBag<StringDiscoverableAssemblyStubNode> _stringDiscoverableStubs = new ConcurrentBag<StringDiscoverableAssemblyStubNode>();

        /// <summary>
        /// The eager import for the InjectStringThunks fixup. Created lazily when the first
        /// StringDiscoverableAssemblyStubNode is registered. Each such stub depends on this import.
        /// </summary>
        public Import InjectStringThunksImport;

        /// <summary>
        /// Register a StringDiscoverableAssemblyStubNode for inclusion in the InjectStringThunks fixup.
        /// Called by StringDiscoverableAssemblyStubNode.OnMarked.
        /// </summary>
        public void RegisterStringDiscoverableStub(StringDiscoverableAssemblyStubNode stub)
        {
            _stringDiscoverableStubs.Add(stub);
        }

        /// <summary>
        /// Get all registered string-discoverable stubs. Should only be called after marking is complete.
        /// </summary>
        public List<StringDiscoverableAssemblyStubNode> GetStringDiscoverableStubs()
        {
            return new List<StringDiscoverableAssemblyStubNode>(_stringDiscoverableStubs);
        }

        private NodeCache<ReadyToRunHelper, Import> _constructedHelpers;

        private NodeCache<ReadyToRunHelper, ExternFunctionSymbolNode> _wasmHelperImports;

        public ExternFunctionSymbolNode GetWasmHelperImport(ReadyToRunHelper helperId)
        {
            return _wasmHelperImports.GetOrAdd(helperId);
        }

        private LazyGenericsSupport.GenericCycleDetector _genericCycleDetector;

        public Import GetReadyToRunHelperCell(ReadyToRunHelper helperId)
        {
            return _constructedHelpers.GetOrAdd(helperId);
        }

        private NodeCache<TypeAndMethod, IMethodNode> _importMethods;

        private IMethodNode CreateMethodEntrypoint(TypeAndMethod key)
        {
            MethodWithToken method = key.Method;
            bool isInstantiatingStub = key.IsInstantiatingStub;
            bool isPrecodeImportRequired = key.IsPrecodeImportRequired;
            MethodDesc compilableMethod = method.Method.GetCanonMethodTarget(CanonicalFormKind.Specific);
            MethodWithGCInfo methodWithGCInfo = null;

            if (CompilationModuleGroup.ContainsMethodBody(compilableMethod, false))
            {
                methodWithGCInfo = CompiledMethodNode(compilableMethod);
            }

            if (isPrecodeImportRequired)
            {
                Debug.Assert(!key.IsJumpableImportRequired);
                return new PrecodeMethodImport(
                    this,
                    ReadyToRunFixupKind.MethodEntry,
                    method,
                    methodWithGCInfo,
                    isInstantiatingStub);
            }
            else
            {
                return new DelayLoadMethodImport(
                    this,
                    ReadyToRunFixupKind.MethodEntry,
                    method,
                    methodWithGCInfo,
                    isInstantiatingStub,
                    isJump: key.IsJumpableImportRequired);
            }
        }

        public IMethodNode MethodEntrypoint(MethodWithToken method, bool isInstantiatingStub, bool isPrecodeImportRequired, bool isJumpableImportRequired)
        {
            Debug.Assert(!isJumpableImportRequired || !isPrecodeImportRequired);
            TypeAndMethod key = new TypeAndMethod(method.ConstrainedType, method, isInstantiatingStub, isPrecodeImportRequired, isJumpableImportRequired);
            return _importMethods.GetOrAdd(key);
        }

        public IEnumerable<MethodWithGCInfo> EnumerateCompiledMethods()
        {
            return EnumerateCompiledMethods(null, CompiledMethodCategory.All);
        }

        public IEnumerable<MethodWithGCInfo> EnumerateCompiledMethods(EcmaModule moduleToEnumerate, CompiledMethodCategory methodCategory)
        {
            foreach (IMethodNode methodNode in MetadataManager.GetCompiledMethods(moduleToEnumerate, methodCategory))
            {
                MethodDesc method = methodNode.Method;
                MethodWithGCInfo methodCodeNode = methodNode as MethodWithGCInfo;
#if DEBUG
                if ((!methodCodeNode.IsEmpty || CompilationModuleGroup.VersionsWithMethodBody(method)) && method.IsPrimaryMethodDesc())
                {
                    EcmaModule module = ((EcmaMethod)method.GetTypicalMethodDefinition()).Module;
                    ModuleToken moduleToken = Resolver.GetModuleTokenForMethod(method, allowDynamicallyCreatedReference: true, throwIfNotFound: true);

                    IMethodNode methodNodeDebug = MethodEntrypoint(new MethodWithToken(method, moduleToken, constrainedType: null, unboxing: false, genericContextObject: null), false, false, false);
                    MethodWithGCInfo methodCodeNodeDebug = methodNodeDebug as MethodWithGCInfo;
                    if (methodCodeNodeDebug == null && methodNodeDebug is DelayLoadMethodImport DelayLoadMethodImport)
                    {
                        methodCodeNodeDebug = DelayLoadMethodImport.MethodCodeNode;
                    }
                    if (methodCodeNodeDebug == null && methodNodeDebug is PrecodeMethodImport precodeMethodImport)
                    {
                        methodCodeNodeDebug = precodeMethodImport.MethodCodeNode;
                    }
                    Debug.Assert(methodCodeNodeDebug == methodCodeNode);
                }
#endif

                if (methodCodeNode != null && !methodCodeNode.IsEmpty)
                {
                    yield return methodCodeNode;
                }
            }
        }

        public HashSet<MethodDesc> BuildCompiledMethodDefsSet()
        {
            Debug.Assert(MarkingComplete);

            var set = new HashSet<MethodDesc>();
            foreach (MethodWithGCInfo compiled in EnumerateCompiledMethods())
            {
                set.Add(compiled.Method.GetTypicalMethodDefinition());
            }

            return set;
        }

        private struct MethodFixupKey : IEquatable<MethodFixupKey>
        {
            public readonly ReadyToRunFixupKind FixupKind;
            public readonly TypeAndMethod TypeAndMethod;

            public MethodFixupKey(ReadyToRunFixupKind fixupKind, TypeAndMethod typeAndMethod)
            {
                FixupKind = fixupKind;
                TypeAndMethod = typeAndMethod;
            }

            public bool Equals(MethodFixupKey other)
            {
                return FixupKind == other.FixupKind && TypeAndMethod.Equals(other.TypeAndMethod);
            }

            public override bool Equals(object obj)
            {
                return obj is MethodFixupKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return FixupKind.GetHashCode() ^ TypeAndMethod.GetHashCode();
            }
        }

        private NodeCache<MethodFixupKey, MethodFixupSignature> _methodSignatures;

        public MethodFixupSignature MethodSignature(
            ReadyToRunFixupKind fixupKind,
            MethodWithToken method,
            bool isInstantiatingStub)
        {
            TypeAndMethod key = new TypeAndMethod(method.ConstrainedType, method, isInstantiatingStub, false, false);
            return _methodSignatures.GetOrAdd(new MethodFixupKey(fixupKind, key));
        }

        private struct TypeFixupKey : IEquatable<TypeFixupKey>
        {
            public readonly ReadyToRunFixupKind FixupKind;
            public readonly TypeDesc TypeDesc;

            public TypeFixupKey(ReadyToRunFixupKind fixupKind, TypeDesc typeDesc)
            {
                FixupKind = fixupKind;
                TypeDesc = typeDesc;
            }

            public bool Equals(TypeFixupKey other)
            {
                return FixupKind == other.FixupKind && TypeDesc == other.TypeDesc;
            }

            public override bool Equals(object obj)
            {
                return obj is TypeFixupKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return FixupKind.GetHashCode() ^ (31 * TypeDesc.GetHashCode());
            }
        }

        private NodeCache<TypeFixupKey, TypeFixupSignature> _typeSignatures;

        public TypeFixupSignature TypeSignature(ReadyToRunFixupKind fixupKind, TypeDesc typeDesc)
        {
            TypeFixupKey fixupKey = new TypeFixupKey(fixupKind, typeDesc);
            return _typeSignatures.GetOrAdd(fixupKey);
        }

        private struct VirtualResolutionFixupSignatureFixupKey : IEquatable<VirtualResolutionFixupSignatureFixupKey>
        {
            public readonly ReadyToRunFixupKind FixupKind;
            public readonly MethodWithToken DeclMethod;
            public readonly TypeDesc ImplType;
            public readonly MethodWithToken ImplMethod;

            public VirtualResolutionFixupSignatureFixupKey(ReadyToRunFixupKind fixupKind, MethodWithToken declMethod, TypeDesc implType, MethodWithToken implMethod)
            {
                FixupKind = fixupKind;
                DeclMethod = declMethod;
                ImplType = implType;
                ImplMethod = implMethod;
            }

            public bool Equals(VirtualResolutionFixupSignatureFixupKey other)
            {
                return FixupKind == other.FixupKind && DeclMethod.Equals(other.DeclMethod) && ImplType == other.ImplType &&
                    ((ImplMethod == null && other.ImplMethod == null) || (ImplMethod != null && ImplMethod.Equals(other.ImplMethod)));
            }

            public override bool Equals(object obj)
            {
                return obj is VirtualResolutionFixupSignatureFixupKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                if (ImplMethod != null)
                    return HashCode.Combine(FixupKind, DeclMethod, ImplType, ImplMethod);
                else
                    return HashCode.Combine(FixupKind, DeclMethod, ImplType);
            }

            public override string ToString() => $"'{FixupKind}' '{DeclMethod}' on '{ImplType}' results in '{(ImplMethod != null ? ImplMethod.ToString() : "null")}'";
        }

        private NodeCache<VirtualResolutionFixupSignatureFixupKey, VirtualResolutionFixupSignature> _virtualResolutionSignatures;

        public VirtualResolutionFixupSignature VirtualResolutionFixupSignature(ReadyToRunFixupKind fixupKind, MethodWithToken declMethod, TypeDesc implType, MethodWithToken implMethod)
        {
            return _virtualResolutionSignatures.GetOrAdd(new VirtualResolutionFixupSignatureFixupKey(fixupKind, declMethod, implType, implMethod));
        }

        private struct ILBodyFixupSignatureFixupKey : IEquatable<ILBodyFixupSignatureFixupKey>
        {
            public readonly ReadyToRunFixupKind FixupKind;
            public readonly MethodDesc Method;

            public ILBodyFixupSignatureFixupKey(ReadyToRunFixupKind fixupKind, MethodDesc method)
            {
                FixupKind = fixupKind;
                Debug.Assert(method.IsTypicalMethodDefinition);
                Method = method;
            }
            public bool Equals(ILBodyFixupSignatureFixupKey other) => FixupKind == other.FixupKind && Method.Equals(other.Method);
            public override bool Equals(object obj) => obj is ILBodyFixupSignatureFixupKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(FixupKind, Method);
            public override string ToString() => $"'{FixupKind}' '{Method}'";
        }

        private NodeCache<ILBodyFixupSignatureFixupKey, ILBodyFixupSignature> _ilBodySignatures =
            new NodeCache<ILBodyFixupSignatureFixupKey, ILBodyFixupSignature>((key) => new ILBodyFixupSignature(key.FixupKind, key.Method));

        public ILBodyFixupSignature ILBodyFixupSignature(ReadyToRunFixupKind fixupKind, MethodDesc method)
        {
            return _ilBodySignatures.GetOrAdd(new ILBodyFixupSignatureFixupKey(fixupKind, method));
        }

        private struct ImportThunkKey : IEquatable<ImportThunkKey>
        {
            public readonly ReadyToRunHelper Helper;
            public readonly ImportSectionNode ContainingImportSection;
            public readonly bool UseVirtualCall;
            public readonly bool UseJumpableStub;

            public ImportThunkKey(ReadyToRunHelper helper, ImportSectionNode containingImportSection, bool useVirtualCall, bool useJumpableStub)
            {
                Helper = helper;
                ContainingImportSection = containingImportSection;
                UseVirtualCall = useVirtualCall;
                UseJumpableStub = useJumpableStub;
            }

            public bool Equals(ImportThunkKey other)
            {
                return Helper == other.Helper &&
                    ContainingImportSection == other.ContainingImportSection &&
                    UseVirtualCall == other.UseVirtualCall &&
                    UseJumpableStub == other.UseJumpableStub;
            }

            public override bool Equals(object obj)
            {
                return obj is ImportThunkKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(Helper, ContainingImportSection, UseVirtualCall, UseJumpableStub);
            }
        }

        private NodeCache<ImportThunkKey, ISymbolDefinitionNode> _importThunks;

        public ISymbolDefinitionNode ImportThunk(ReadyToRunHelper helper, ImportSectionNode containingImportSection, bool useVirtualCall, bool useJumpableStub)
        {
            ImportThunkKey thunkKey = new ImportThunkKey(helper, containingImportSection, useVirtualCall, useJumpableStub);
            return _importThunks.GetOrAdd(thunkKey);
        }
        private struct WasmImportThunkKey : IEquatable<WasmImportThunkKey>
        {
            public readonly WasmSignature Signature;
            public readonly ReadyToRunHelper Helper;
            public readonly bool UseJumpableStub;

            public WasmImportThunkKey(WasmSignature signature, ReadyToRunHelper helper, bool useJumpableStub)
            {
                Signature = signature;
                Helper = helper;
                UseJumpableStub = useJumpableStub;
            }

            public bool Equals(WasmImportThunkKey other)
            {
                return Signature.Equals(other.Signature) &&
                    Helper == other.Helper &&
                    UseJumpableStub == other.UseJumpableStub;
            }

            public override bool Equals(object obj)
            {
                return obj is WasmImportThunkKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(Helper.GetHashCode(),
                    Signature.GetHashCode(),
                    UseJumpableStub.GetHashCode());
            }
        }

        private NodeCache<WasmImportThunkKey, ISymbolDefinitionNode> _wasmImportThunks;

        public ISymbolDefinitionNode WasmImportThunk(WasmSignature signature, ReadyToRunHelper helper, bool useJumpableStub)
        {
            WasmImportThunkKey thunkKey = new WasmImportThunkKey(signature, helper, useJumpableStub);
            return _wasmImportThunks.GetOrAdd(thunkKey);
        }

        private struct WasmImportThunkPortableEntrypointKey : IEquatable<WasmImportThunkPortableEntrypointKey>
        {
            public readonly DelayLoadHelperImport Import;

            public WasmImportThunkPortableEntrypointKey(DelayLoadHelperImport import)
            {
                Import = import;
            }

            public bool Equals(WasmImportThunkPortableEntrypointKey other)
            {
                return Import == other.Import;
            }

            public override bool Equals(object obj)
            {
                return obj is WasmImportThunkPortableEntrypointKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return Import.GetHashCode();
            }
        }


        private NodeCache<WasmImportThunkPortableEntrypointKey, ISymbolDefinitionNode> _wasmImportThunkPortableEntrypoints;
        public ISymbolDefinitionNode WasmImportThunkPortableEntrypoint(DelayLoadHelperImport import)
        {
            WasmImportThunkPortableEntrypointKey thunkKey = new WasmImportThunkPortableEntrypointKey(import);
            return _wasmImportThunkPortableEntrypoints.GetOrAdd(thunkKey);
        }

        private NodeCache<WasmSignature, WasmR2RToInterpreterThunkNode> _wasmR2RToInterpreterThunks;
        public WasmR2RToInterpreterThunkNode WasmR2RToInterpreterThunk(WasmSignature wasmSignature)
        {
            return _wasmR2RToInterpreterThunks.GetOrAdd(wasmSignature);
        }

        private NodeCache<WasmSignature, WasmInterpreterToCompiledCodeThunkNode> _wasmInterpreterToCompiledCodeThunks;
        public WasmInterpreterToCompiledCodeThunkNode WasmInterpreterToCompiledCodeThunk(WasmSignature wasmSignature)
        {
            return _wasmInterpreterToCompiledCodeThunks.GetOrAdd(wasmSignature);
        }

        private readonly struct WasmClosedStaticRetBufThunkKey : IEquatable<WasmClosedStaticRetBufThunkKey>
        {
            public WasmSignature Signature { get; }

            public WasmClosedStaticRetBufThunkKey(WasmSignature signature)
            {
                Signature = signature;
            }

            public bool Equals(WasmClosedStaticRetBufThunkKey other) =>
                Signature.FuncType.Equals(other.Signature.FuncType);

            public override bool Equals(object obj) =>
                obj is WasmClosedStaticRetBufThunkKey other && Equals(other);

            public override int GetHashCode() => Signature.FuncType.GetHashCode();
        }

        private NodeCache<WasmClosedStaticRetBufThunkKey, WasmClosedStaticRetBufThunkNode> _wasmClosedStaticRetBufThunks;
        public WasmClosedStaticRetBufThunkNode WasmClosedStaticRetBufThunk(WasmSignature wasmSignature)
        {
            return _wasmClosedStaticRetBufThunks.GetOrAdd(new WasmClosedStaticRetBufThunkKey(wasmSignature));
        }

        private readonly struct WasmVirtualDispatchThunkKey : IEquatable<WasmVirtualDispatchThunkKey>
        {
            public WasmSignature Signature { get; }

            public WasmVirtualDispatchThunkKey(WasmSignature signature)
            {
                Signature = signature;
            }

            public bool Equals(WasmVirtualDispatchThunkKey other)
            {
                return Signature.FuncType.Equals(other.Signature.FuncType);
            }

            public override bool Equals(object obj)
            {
                return obj is WasmVirtualDispatchThunkKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return Signature.FuncType.GetHashCode();
            }
        }

        private NodeCache<WasmVirtualDispatchThunkKey, WasmVirtualDispatchThunkNode> _wasmVirtualDispatchThunks;
        public WasmVirtualDispatchThunkNode WasmVirtualDispatchThunk(WasmSignature wasmSignature)
        {
            return _wasmVirtualDispatchThunks.GetOrAdd(new WasmVirtualDispatchThunkKey(wasmSignature));
        }

        public void AttachToDependencyGraph(DependencyAnalyzerBase<NodeFactory> graph, ILProvider ilProvider)
        {
            graph.ComputingDependencyPhaseChange += Graph_ComputingDependencyPhaseChange;

            var compilerIdentifierNode = new CompilerIdentifierNode();
            Header.Add(Internal.Runtime.ReadyToRunSectionType.CompilerIdentifier, compilerIdentifierNode);

            RuntimeFunctionsTable = new RuntimeFunctionsTableNode(this);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.RuntimeFunctions, RuntimeFunctionsTable);

            if (OptimizationFlags.AuxiliaryModules &&
                Target.Architecture == TargetArchitecture.Wasm32 &&
                Target.OperatingSystem == TargetOS.Browser)
            {
                AuxiliaryModuleMetadataNode auxiliaryModuleMetadata = new AuxiliaryModuleMetadataNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.AuxiliaryModuleMetadata, auxiliaryModuleMetadata);
            }

            if (Target.IsWasm)
            {
                WasmAsyncResumeInfoFixups = new WasmAsyncResumeInfoFixupsNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.WasmAsyncResumeInfo, WasmAsyncResumeInfoFixups);
            }

            RuntimeFunctionsGCInfo = new RuntimeFunctionsGCInfoNode();
            graph.AddRoot(RuntimeFunctionsGCInfo, "GC info is always generated");

            if (Target.IsWasm)
            {
                Header.Add(Internal.Runtime.ReadyToRunSectionType.WasmGCInfo, RuntimeFunctionsGCInfo);
            }

            if (!Target.IsWasm)
            {
                DelayLoadMethodCallThunks = new SymbolNodeRange("DelayLoadMethodCallThunkNodeRange");
                graph.AddRoot(DelayLoadMethodCallThunks, "DelayLoadMethodCallThunks header entry is always generated");
                Header.Add(Internal.Runtime.ReadyToRunSectionType.DelayLoadMethodCallThunks, DelayLoadMethodCallThunks);
            }

            ExceptionInfoLookupTableNode exceptionInfoLookupTableNode = new ExceptionInfoLookupTableNode(this);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.ExceptionInfo, exceptionInfoLookupTableNode);
            graph.AddRoot(exceptionInfoLookupTableNode, "ExceptionInfoLookupTable is always generated");

            ManifestMetadataTable = new ManifestMetadataTableNode(this);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.ManifestMetadata, ManifestMetadataTable);
            Resolver.SetModuleIndexLookup(ManifestMetadataTable.ModuleToIndex);
            ((ReadyToRunILProvider)ilProvider).InitManifestMutableModule(ManifestMetadataTable._mutableModule);
            Resolver.InitManifestMutableModule(ManifestMetadataTable._mutableModule);

            ManifestAssemblyMvidHeaderNode mvidTableNode = new ManifestAssemblyMvidHeaderNode(ManifestMetadataTable);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.ManifestAssemblyMvids, mvidTableNode);

            AssemblyTableNode assemblyTable = null;

            if (CompilationModuleGroup.IsCompositeBuildMode)
            {
                assemblyTable = new AssemblyTableNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.ComponentAssemblies, assemblyTable);
            }

            // Generate per assembly header tables
            int assemblyIndex = -1;
            foreach (EcmaModule inputModule in CompilationModuleGroup.CompilationModuleSet)
            {
                assemblyIndex++;
                ReadyToRunHeaderNode tableHeader = Header;
                if (assemblyTable != null)
                {
                    AssemblyHeaderNode perAssemblyHeader = new AssemblyHeaderNode(ReadyToRunFlags.READYTORUN_FLAG_Component, assemblyIndex);
                    assemblyTable.Add(perAssemblyHeader);
                    tableHeader = perAssemblyHeader;
                }

                MethodEntryPointTableNode methodEntryPointTable = new MethodEntryPointTableNode(inputModule);
                tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.MethodDefEntryPoints, methodEntryPointTable);

                TypesTableNode typesTable = new TypesTableNode(inputModule);
                tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.AvailableTypes, typesTable);

                if (CompilationModuleGroup.IsCompositeBuildMode && !OptimizationFlags.StripInliningInfo)
                {
                    InliningInfoNode inliningInfoTable = new InliningInfoNode(inputModule, InliningInfoNode.InfoType.InliningInfo2);
                    tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.InliningInfo2, inliningInfoTable);
                }

                // Core library attributes are checked FAR more often than other dlls
                // attributes, so produce a highly efficient table for determining if they are
                // present. Other assemblies *MAY* benefit from this feature, but it doesn't show
                // as useful at this time.
                if (inputModule == TypeSystemContext.SystemModule)
                {
                    AttributePresenceFilterNode attributePresenceTable = new AttributePresenceFilterNode(inputModule);
                    tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.AttributePresence, attributePresenceTable);
                }

                if (EnclosingTypeMapNode.IsSupported(inputModule.MetadataReader))
                {
                    var node = new EnclosingTypeMapNode(inputModule);
                    tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.EnclosingTypeMap, node);
                }

                if (TypeGenericInfoMapNode.IsSupported(inputModule.MetadataReader))
                {
                    var node = new TypeGenericInfoMapNode(inputModule);
                    tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.TypeGenericInfoMap, node);
                }

                if (MethodIsGenericMapNode.IsSupported(inputModule.MetadataReader))
                {
                    var node = new MethodIsGenericMapNode(inputModule);
                    tableHeader.Add(Internal.Runtime.ReadyToRunSectionType.MethodIsGenericMap, node);
                }
                ImportReferenceProvider ??= new ImportReferenceProvider();

                TypeMapMetadata metadata = TypeMapMetadata.CreateFromAssembly((EcmaAssembly)inputModule.Assembly, TypeSystemContext.SystemModule, TypeMapAssemblyTargetsMode.Record);

                ReadyToRunTypeMapManager typeMapManager = new(inputModule, metadata);
                typeMapManager.AddToReadyToRunHeader(tableHeader, this, ImportReferenceProvider);
                typeMapManager.AttachToDependencyGraph(graph);
            }

            if (!OptimizationFlags.StripInliningInfo)
            {
                InliningInfoNode crossModuleInliningInfoTable = new InliningInfoNode(null,
                    CompilationModuleGroup.IsCompositeBuildMode ? InliningInfoNode.InfoType.CrossModuleInliningForCrossModuleDataOnly : InliningInfoNode.InfoType.CrossModuleAllMethods);
                Header.Add(Internal.Runtime.ReadyToRunSectionType.CrossModuleInlineInfo, crossModuleInliningInfoTable);
                this.CrossModuleInlningInfo = crossModuleInliningInfoTable;
            }

            InstanceEntryPointTable = new InstanceEntryPointTableNode(this);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.InstanceMethodEntryPoints, InstanceEntryPointTable);

            ImportSectionsTable = new ImportSectionsTableNode(this);
            Header.Add(Internal.Runtime.ReadyToRunSectionType.ImportSections, ImportSectionsTable);
            if (OptimizationFlags.PgoInstrumentation)
            {
                PgoInstrumentationSchemas = new PgoInstrumentationSchemaTableNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.PgoInstrumentationSchemas, PgoInstrumentationSchemas);
            }

            if (!OptimizationFlags.StripDebugInfo)
            {
                DebugInfoTable = new DebugInfoTableNode();
                Header.Add(Internal.Runtime.ReadyToRunSectionType.DebugInfo, DebugInfoTable);
            }

            EagerImports = new ImportSectionNode(
                "EagerImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.Eager,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(EagerImports);

            EagerStringImports = new ImportSectionNode(
                "EagerStringImports",
                ReadyToRunImportSectionType.StringHandle,
                ReadyToRunImportSectionFlags.Eager,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(EagerStringImports);

            // All eager validation and data-cell fixups must precede method activation,
            // which can permanently publish R2R code and consume those cells.
            EagerMethodImports = new ImportSectionNode(
                "Z_EagerMethodImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.Eager,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(EagerMethodImports);

            // All ready-to-run images have a module import helper which gets patched by the runtime on image load
            ModuleImport = new Import(EagerImports, new ReadyToRunHelperSignature(
                ReadyToRunHelper.Module));
            graph.AddRoot(ModuleImport, "Module import is required by the R2R format spec");

            // Create the InjectStringThunks import but don't root it. It gets pulled in
            // as a dependency of any StringDiscoverableAssemblyStubNode that gets marked.
            InjectStringThunksImport = new Import(EagerImports, new InjectStringThunksSignature());

            if ((Target.Architecture != TargetArchitecture.X86) && (Target.Architecture != TargetArchitecture.Wasm32))
            {
                Import personalityRoutineImport = new Import(EagerImports, new ReadyToRunHelperSignature(
                    ReadyToRunHelper.PersonalityRoutine));
                PersonalityRoutine = new ImportThunk(this,
                    ReadyToRunHelper.PersonalityRoutine, EagerImports, useVirtualCall: false, useJumpableStub: false);
                graph.AddRoot(PersonalityRoutine, "Personality routine is faster to root early rather than referencing it from each unwind info");

                Import filterFuncletPersonalityRoutineImport = new Import(EagerImports, new ReadyToRunHelperSignature(
                    ReadyToRunHelper.PersonalityRoutineFilterFunclet));
                FilterFuncletPersonalityRoutine = new ImportThunk(this,
                    ReadyToRunHelper.PersonalityRoutineFilterFunclet, EagerImports, useVirtualCall: false, useJumpableStub: false);
                graph.AddRoot(FilterFuncletPersonalityRoutine, "Filter funclet personality routine is faster to root early rather than referencing it from each unwind info");
            }

            if ((ProfileDataManager != null) && (ProfileDataManager.EmbedPgoDataInR2RImage))
            {
                // Profile instrumentation data attaches here

                bool HasAnyProfileDataForInput()
                {
                    foreach (EcmaModule inputModule in CompilationModuleGroup.CompilationModuleSet)
                    {
                        foreach (MethodDesc method in ProfileDataManager.GetInputProfileDataMethodsForModule(inputModule))
                        {
                            if (ProfileDataManager[method].SchemaData != null)
                            {
                                return true;
                            }
                        }
                    }

                    return false;
                }

                if (ProfileDataManager.SynthesizeRandomPgoData || HasAnyProfileDataForInput())
                {
                    InstrumentationDataTable = new InstrumentationDataTableNode(this, ProfileDataManager);
                    Header.Add(Internal.Runtime.ReadyToRunSectionType.PgoInstrumentationData, InstrumentationDataTable);
                }
            }

            ILBodyPrecodeImports = new ImportSectionNode(
                "A_ILBodyPrecodeImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.None,
                (byte)Target.PointerSize,
                emitPrecode: true,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(ILBodyPrecodeImports);

            MethodImports = new ImportSectionNode(
                "MethodImports",
                ReadyToRunImportSectionType.StubDispatch,
                ReadyToRunImportSectionFlags.PCode,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: true);
            ImportSectionsTable.AddEmbeddedObject(MethodImports);

            DispatchImports = new ImportSectionNode(
                "DispatchImports",
                ReadyToRunImportSectionType.StubDispatch,
                ReadyToRunImportSectionFlags.PCode,
                (this.OptimizationFlags.EnableCachedInterfaceDispatchSupport && !Target.IsWasm) ? (byte)(2 * Target.PointerSize) : (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: true);
            ImportSectionsTable.AddEmbeddedObject(DispatchImports);

            HelperImports = new ImportSectionNode(
                "HelperImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.PCode,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(HelperImports);

            DelegateCtorImports = new ImportSectionNode(
                "DelegateCtorImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.PCode,
                (byte)Target.PointerSize,
                emitPrecode: false,
                emitGCRefMap: true);
            ImportSectionsTable.AddEmbeddedObject(DelegateCtorImports);

            PrecodeImports = new ImportSectionNode(
                "PrecodeImports",
                ReadyToRunImportSectionType.Unknown,
                ReadyToRunImportSectionFlags.PCode,
                (byte)Target.PointerSize,
                emitPrecode: true,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(PrecodeImports);

            StringImports = new ImportSectionNode(
                "StringImports",
                ReadyToRunImportSectionType.StringHandle,
                ReadyToRunImportSectionFlags.None,
                (byte)Target.PointerSize,
                emitPrecode: true,
                emitGCRefMap: false);
            ImportSectionsTable.AddEmbeddedObject(StringImports);

            graph.AddRoot(ImportSectionsTable, "Import sections table is always generated");
            graph.AddRoot(ModuleImport, "Module import is always generated");
            graph.AddRoot(EagerImports, "Eager imports are always generated");
            graph.AddRoot(EagerStringImports, "Eager string imports are always generated");
            graph.AddRoot(EagerMethodImports, "Eager method imports are always generated");
            graph.AddRoot(MethodImports, "Method imports are always generated");
            graph.AddRoot(DispatchImports, "Dispatch imports are always generated");
            graph.AddRoot(HelperImports, "Helper imports are always generated");
            graph.AddRoot(DelegateCtorImports, "Delegate constructor imports are always generated");
            graph.AddRoot(PrecodeImports, "Precode helper imports are always generated");
            graph.AddRoot(ILBodyPrecodeImports, "IL body precode imports are always generated");
            graph.AddRoot(StringImports, "String imports are always generated");
            graph.AddRoot(Header, "ReadyToRunHeader is always generated");
            graph.AddRoot(CopiedCorHeaderNode, "MSIL COR header is always generated for R2R files");
            graph.AddRoot(DebugDirectoryNode, "Debug Directory will always contain at least one entry");

            if (Win32ResourcesNode != null)
                graph.AddRoot(Win32ResourcesNode, "Win32 Resources are placed if not empty");

            MetadataManager.AttachToDependencyGraph(graph, this);
        }

        private void Graph_ComputingDependencyPhaseChange(int newPhase)
        {
            CompilationCurrentPhase = newPhase;
        }

        private static ReadyToRunHelper GetGenericStaticHelper(ReadyToRunHelperId helperId)
        {
            ReadyToRunHelper r2rHelper;

            switch (helperId)
            {
                case ReadyToRunHelperId.GetGCStaticBase:
                    r2rHelper = ReadyToRunHelper.GenericGcStaticBase;
                    break;

                case ReadyToRunHelperId.GetNonGCStaticBase:
                    r2rHelper = ReadyToRunHelper.GenericNonGcStaticBase;
                    break;

                case ReadyToRunHelperId.GetThreadStaticBase:
                    r2rHelper = ReadyToRunHelper.GenericGcTlsBase;
                    break;

                case ReadyToRunHelperId.GetThreadNonGcStaticBase:
                    r2rHelper = ReadyToRunHelper.GenericNonGcTlsBase;
                    break;

                default:
                    throw new NotImplementedException();
            }

            return r2rHelper;
        }

        private struct DynamicHelperCellKey : IEquatable<DynamicHelperCellKey>
        {
            public readonly MethodWithToken Method;
            public readonly bool IsUnboxingStub;
            public readonly bool IsInstantiatingStub;

            public DynamicHelperCellKey(MethodWithToken method, bool isUnboxingStub, bool isInstantiatingStub)
            {
                Method = method;
                IsUnboxingStub = isUnboxingStub;
                IsInstantiatingStub = isInstantiatingStub;
            }

            public bool Equals(DynamicHelperCellKey other)
            {
                return Method.Equals(other.Method)
                    && IsUnboxingStub == other.IsUnboxingStub
                    && IsInstantiatingStub == other.IsInstantiatingStub;
            }

            public override bool Equals(object obj)
            {
                return obj is DynamicHelperCellKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return Method.GetHashCode()
                     ^ (IsUnboxingStub ? -0x80000000 : 0)
                     ^ (IsInstantiatingStub ? -0x40000000 : 0);
            }
        }

        private NodeCache<DynamicHelperCellKey, ISymbolNode> _dynamicHelperCellCache;

        public ISymbolNode DynamicHelperCell(MethodWithToken methodWithToken, bool isInstantiatingStub)
        {
            DynamicHelperCellKey key = new DynamicHelperCellKey(methodWithToken, isUnboxingStub: false, isInstantiatingStub);
            return _dynamicHelperCellCache.GetOrAdd(key);
        }

        private NodeCache<EcmaModule, CopiedCorHeaderNode> _copiedCorHeaders;

        public CopiedCorHeaderNode CopiedCorHeader(EcmaModule module)
        {
            return _copiedCorHeaders.GetOrAdd(module);
        }

        private NodeCache<ModuleAndIntValueKey, DebugDirectoryEntryNode> _debugDirectoryEntries;

        public DebugDirectoryEntryNode DebugDirectoryEntry(EcmaModule module, int debugDirEntryIndex)
        {
            return _debugDirectoryEntries.GetOrAdd(new ModuleAndIntValueKey(debugDirEntryIndex, module));
        }

        private NodeCache<EcmaModule, CopiedMetadataBlobNode> _copiedMetadataBlobs;

        public CopiedMetadataBlobNode CopiedMetadataBlob(EcmaModule module)
        {
            return _copiedMetadataBlobs.GetOrAdd(module);
        }

        private NodeCache<MethodDesc, CopiedMethodILNode> _copiedMethodIL;

        public CopiedMethodILNode CopiedMethodIL(EcmaMethod method)
        {
            return _copiedMethodIL.GetOrAdd(method);
        }

        private NodeCache<ModuleAndIntValueKey, CopiedFieldRvaNode> _copiedFieldRvas;

        public CopiedFieldRvaNode CopiedFieldRva(FieldDesc field)
        {
            Debug.Assert(field.HasRva);
            EcmaField ecmaField = (EcmaField)field.GetTypicalFieldDefinition();

            if (!CompilationModuleGroup.ContainsType(ecmaField.OwningType))
            {
                // TODO: cross-bubble RVA field
                throw new NotSupportedException($"{ecmaField} ... {ecmaField.Module.Assembly}");
            }

            return _copiedFieldRvas.GetOrAdd(new ModuleAndIntValueKey(ecmaField.GetFieldRvaValue(), ecmaField.Module));
        }

        private NodeCache<EcmaModule, CopiedStrongNameSignatureNode> _copiedStrongNameSignatures;

        public CopiedStrongNameSignatureNode CopiedStrongNameSignature(EcmaModule module)
        {
            return _copiedStrongNameSignatures.GetOrAdd(module);
        }

        private NodeCache<EcmaModule, CopiedManagedResourcesNode> _copiedManagedResources;

        public CopiedManagedResourcesNode CopiedManagedResources(EcmaModule module)
        {
            return _copiedManagedResources.GetOrAdd(module);
        }

        public void DetectGenericCycles(TypeSystemEntity caller, TypeSystemEntity callee)
        {
            _genericCycleDetector?.DetectCycle(caller, callee);
        }

        public bool CanBeInGenericCycle(MethodDesc method)
        {
            if (_genericCycleDetector is null)
                return false;

            MethodDesc methodDefinition = method.GetTypicalMethodDefinition();
            return _genericCycleDetector.CanBeInCycle(methodDefinition);
        }

        public Utf8String GetSymbolAlternateName(ISymbolNode node, out bool isHidden)
        {
            isHidden = false;
            if (node == Header)
            {
                string symbolName = CompositeImageSettings?.ReadyToRunHeaderSymbolName;
                return new Utf8String(string.IsNullOrEmpty(symbolName) ? "RTR_HEADER" : symbolName);
            }
            return default;
        }

        private NodeCache<WasmFuncType, WasmTypeNode> _wasmTypeNodes;

        private readonly struct ExternFunctionSymbolKey : IEquatable<ExternFunctionSymbolKey>
        {
            public readonly Utf8String Name;
            public readonly MethodSignature Signature;

            public ExternFunctionSymbolKey(Utf8String name, MethodSignature signature)
            {
                Name = name;
                Signature = signature;
            }

            // A symbol is imported once, so the key is the name alone and the first signature wins.
            public bool Equals(ExternFunctionSymbolKey other) => Name.Equals(other.Name);
            public override bool Equals(object obj) => obj is ExternFunctionSymbolKey other && Equals(other);
            public override int GetHashCode() => Name.GetHashCode();
        }

        private NodeCache<ExternFunctionSymbolKey, ExternFunctionSymbolNode> _externFunctionSymbols;

        /// <summary>
        /// An unmanaged function defined outside the image and imported by its linker symbol,
        /// <paramref name="name"/>. A symbol has one node, with the signature it was first requested with.
        /// </summary>
        public ExternFunctionSymbolNode ExternFunctionSymbol(Utf8String name, MethodSignature signature)
        {
            return _externFunctionSymbols.GetOrAdd(new ExternFunctionSymbolKey(name, signature));
        }

        private WasmCallHelperEntryLookupNode _wasmCallHelperEntryLookup;

        /// <summary>The entry table search that the call helper object's P/Invoke and QCall resolvers share.</summary>
        public WasmCallHelperEntryLookupNode WasmCallHelperEntryLookup
        {
            get
            {
                if (_wasmCallHelperEntryLookup is null)
                    Interlocked.CompareExchange(ref _wasmCallHelperEntryLookup, new WasmCallHelperEntryLookupNode(this), null);
                return _wasmCallHelperEntryLookup;
            }
        }

        private NodeCache<MethodWithGCInfo, WasmMethodRelativeVirtualIPNode> _wasmMethodRelativeVirtualIPs;
        private NodeCache<MethodWithGCInfo, WasmMethodFrameIdentityNode> _wasmMethodFrameIdentities;

        private readonly struct WasmUnboxingStubKey : IEquatable<WasmUnboxingStubKey>
        {
            public readonly WasmSignature Signature;
            public readonly WasmTypeNode TargetType;
            public readonly UnboxingStubKind Kind;
            public readonly bool HasReturnBuffer;

            public WasmUnboxingStubKey(WasmSignature signature, WasmTypeNode targetType, UnboxingStubKind kind, bool hasReturnBuffer)
            {
                Signature = signature;
                TargetType = targetType;
                Kind = kind;
                HasReturnBuffer = hasReturnBuffer;
            }

            public bool Equals(WasmUnboxingStubKey other) =>
                Signature.FuncType.Equals(other.Signature.FuncType) &&
                TargetType == other.TargetType &&
                Kind == other.Kind &&
                HasReturnBuffer == other.HasReturnBuffer;
            public override bool Equals(object obj) => obj is WasmUnboxingStubKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Signature.FuncType, TargetType, Kind, HasReturnBuffer);
        }

        private NodeCache<WasmUnboxingStubKey, WasmUnboxingStubNode> _wasmUnboxingStubs;
        private NodeCache<MethodDesc, WasmUnboxingStubTargetNode> _wasmUnboxingStubTargets;

        public WasmTypeNode WasmTypeNode(CorInfoWasmType[] types)
        {
            WasmFuncType funcType = WasmFuncType.FromCorInfoSignature(types);
            return _wasmTypeNodes.GetOrAdd(funcType);
        }

        public WasmTypeNode WasmTypeNode(WasmSignature signature)
        {
            return _wasmTypeNodes.GetOrAdd(signature.FuncType);
        }

        // TODO-Wasm: Do not use WasmFuncType directly as the key for better
        // memory efficiency on lookup
        public WasmTypeNode WasmTypeNode(MethodDesc method)
        {
            WasmFuncType funcType = WasmLowering.GetSignature(method).FuncType;
            return _wasmTypeNodes.GetOrAdd(funcType);
        }

        public WasmTypeNode WasmTypeNode(INodeWithTypeSignature node)
        {
            return _wasmTypeNodes.GetOrAdd(WasmLowering.GetSignature(node).FuncType);
        }

        internal WasmMethodRelativeVirtualIPNode WasmMethodRelativeVirtualIP(MethodWithGCInfo method)
        {
            return _wasmMethodRelativeVirtualIPs.GetOrAdd(method);
        }

        internal WasmMethodFrameIdentityNode WasmMethodFrameIdentity(MethodWithGCInfo method)
        {
            return _wasmMethodFrameIdentities.GetOrAdd(method);
        }
    }
}
