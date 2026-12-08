// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.ReadyToRun;
using ILCompiler.DependencyAnalysisFramework;

using Internal.IL;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler
{
    // #InitializedStaticBases
    //
    // A static field access normally goes through a lazily bound static base helper which runs the class
    // constructor on first access. For types whose initialization is proven to be unobservable except for
    // the possibility of an OutOfMemoryException, crossgen2 instead emits a StaticBase*Cctored precode fixup.
    // The runtime initializes the class while preparing the method and stores the static base address into
    // the cell, so the method body reads static fields through the cell without calling a helper.
    //
    // Running the class constructor when a method is prepared may run it before, or without, any access on
    // an executed path. That is only permitted for beforefieldinit types, and only unobservable when:
    // - everything the static constructor executes is in the version bubble, so the compile time analysis
    //   matches the runtime code, and no module initializer can run as a side effect of activation;
    // - the static constructor interpreter executes it completely, proving it is deterministic, does not
    //   throw, and only writes its own statics and newly allocated objects;
    // - it does not read the statics of any other type with a static constructor (the leaf rule). Eagerly
    //   initializing a type can then never observe another type in the middle of its initialization;
    // - it does not depend on hardware specific behavior that may differ from the compilation machine.
    // Types without a static constructor have no managed initialization code, so they are always eligible.
    //
    // The runtime rejects the precompiled code of a method if a fixup cannot guarantee that the class is
    // fully initialized (recursive or deadlocked initialization), so a cyclic use of these fixups costs
    // performance but not correctness. To avoid that cost in common cases, methods executed by the static
    // constructor of a type never use the fixup for that type.
    internal sealed class ReadyToRunInitializedStaticsAnalysis
    {
        private readonly ReadyToRunCompilationModuleGroupBase _moduleGroup;
        private readonly string _reportDirectory;
        private readonly ILProvider _ilProvider;
        private readonly TypePreinit.TypePreinitializationPolicy _policy = new TypePreinit.TypeLoaderAwarePreinitializationPolicy();
        private readonly ReadOnlyFieldPolicy _readOnlyPolicy = new ReadOnlyFieldPolicy();
        private readonly ReadyToRunPreinitFlowAnnotations _flowAnnotations = new ReadyToRunPreinitFlowAnnotations();
        private readonly ConcurrentDictionary<TypeDesc, Lazy<TypeResult>> _types = new ConcurrentDictionary<TypeDesc, Lazy<TypeResult>>();
        private readonly ConcurrentDictionary<TypeDesc, string> _typeChecks = new ConcurrentDictionary<TypeDesc, string>();
        private readonly ConcurrentDictionary<MethodDesc, string> _methodChecks = new ConcurrentDictionary<MethodDesc, string>();
        private readonly ConcurrentDictionary<string, int> _accessCounts = new ConcurrentDictionary<string, int>();

        public ReadyToRunInitializedStaticsAnalysis(ReadyToRunCompilationModuleGroupBase moduleGroup, ILProvider ilProvider, string reportDirectory)
        {
            _moduleGroup = moduleGroup;
            _reportDirectory = reportDirectory;
            _ilProvider = ilProvider;
        }

        public sealed class TypeResult
        {
            public TypeResult(bool isEligible, string reason, HashSet<MethodDesc> executedMethods)
            {
                IsEligible = isEligible;
                Reason = reason;
                ExecutedMethods = executedMethods;
            }

            public bool IsEligible { get; }
            public string Reason { get; }

            /// <summary>Canonical forms of the methods executed by the static constructor.</summary>
            public HashSet<MethodDesc> ExecutedMethods { get; }
        }

        public TypeResult GetResult(TypeDesc type)
            => _types.GetOrAdd(type, t => new Lazy<TypeResult>(() => ComputeResult(t))).Value;

        /// <summary>
        /// Returns true if code compiled for <paramref name="caller"/> may access the statics of
        /// <paramref name="type"/> through an initialized static base fixup.
        /// </summary>
        public bool CanUseInitializedStaticBase(MethodDesc caller, TypeDesc type)
        {
            TypeResult result = GetResult(type);
            if (!result.IsEligible)
            {
                RecordAccess("Helper: " + ReasonCategory(result.Reason));
                return false;
            }

            if (result.ExecutedMethods.Contains(caller.GetCanonMethodTarget(CanonicalFormKind.Specific)))
            {
                RecordAccess("Helper: caller executed by static constructor");
                return false;
            }

            RecordAccess("Initialized: " + result.Reason);
            return true;
        }

        /// <summary>
        /// Records how a static field access candidate was compiled. Counts are per getFieldInfo query, so they
        /// include accesses in inlinees that were later abandoned.
        /// </summary>
        public void RecordAccess(string category)
        {
            if (_reportDirectory is not null)
                _accessCounts.AddOrUpdate(category, 1, (_, count) => count + 1);
        }

        private static string ReasonCategory(string reason)
        {
            if (reason.StartsWith("Method ", StringComparison.Ordinal))
                return "Interpreter failure";

            int separator = reason.IndexOf(':');
            return separator < 0 ? reason : reason.Substring(0, separator);
        }

        private TypeResult ComputeResult(TypeDesc type)
        {
            if (type is not MetadataType mdType)
                return Ineligible("Not a metadata type");

            if (mdType.IsGenericDefinition || mdType.ContainsSignatureVariables() || mdType.IsCanonicalSubtype(CanonicalFormKind.Any))
                return Ineligible("Shared or open type");

            if (mdType.IsModuleType)
                return Ineligible("Module type");

            if (CheckType(mdType) is string typeFailure)
                return Ineligible(typeFailure);

            if (!mdType.HasStaticConstructor)
                return new TypeResult(true, "No static constructor", new HashSet<MethodDesc>());

            if (!mdType.IsBeforeFieldInit)
                return Ineligible("Precise static constructor");

            var constraints = new ReadyToRunPreinitConstraints(this);
            TypePreinit.PreinitializationInfo info;
            try
            {
                info = TypePreinit.ScanType(_moduleGroup, _ilProvider, _policy, _readOnlyPolicy, _flowAnnotations, mdType, constraints);
            }
            catch (TypeSystemException ex)
            {
                return Ineligible("Type system exception: " + ex.Message);
            }

            if (!info.IsPreinitialized)
            {
                string reason = constraints.NestedStaticConstructor is TypeDesc nested
                    ? "Nested static constructor: " + nested
                    : info.FailureReason;
                return Ineligible(reason);
            }

            return new TypeResult(true, "Static constructor interpreted", constraints.GetCanonicalExecutedMethods());

            static TypeResult Ineligible(string reason) => new TypeResult(false, reason, null);
        }

        /// <summary>
        /// Checks that a type referenced by an analyzed static constructor versions with the compilation and
        /// that using it cannot run code the analysis did not observe. Returns the failure reason, or null.
        /// </summary>
        internal string CheckType(TypeDesc type)
        {
            if (_typeChecks.TryGetValue(type, out string cached))
                return cached;

            string result = ComputeTypeCheck(type);
            _typeChecks.TryAdd(type, result);
            return result;
        }

        private string ComputeTypeCheck(TypeDesc type)
        {
            switch (type)
            {
                case ParameterizedType parameterized:
                    return CheckType(parameterized.ParameterType);
                case FunctionPointerType functionPointer:
                    return CheckSignature(functionPointer.Signature);
                case SignatureVariable or GenericParameterDesc:
                    return "Open type";
            }

            // The layout and identity of these types are part of the runtime contract.
            if (type.IsPrimitive || type.IsVoid || type.IsObject || type.IsString)
                return null;

            if (!_moduleGroup.VersionsWithType(type))
                return "Outside version bubble: " + type;

            if (type is MetadataType mdType)
            {
                // Using a type activates its module, which runs the module initializer.
                if (mdType.Module is EcmaModule module && module.GetGlobalModuleType().HasStaticConstructor)
                    return "Module initializer: " + module;

                // Hardware intrinsic support and Vector<T> may differ between compilation and execution.
                if (mdType.Namespace.StartsWith("System.Runtime.Intrinsics"u8)
                    || (mdType.Namespace == "System.Numerics"u8 && (mdType.Name == "Vector`1"u8 || mdType.Name == "Vector"u8)))
                {
                    return "Hardware dependent type: " + type;
                }
            }

            foreach (TypeDesc instantiationType in type.Instantiation)
            {
                if (CheckType(instantiationType) is string failure)
                    return failure;
            }

            return null;
        }

        private string CheckSignature(MethodSignature signature)
        {
            if (CheckType(signature.ReturnType) is string returnFailure)
                return returnFailure;

            for (int i = 0; i < signature.Length; i++)
            {
                if (CheckType(signature[i]) is string parameterFailure)
                    return parameterFailure;
            }

            return null;
        }

        private string CheckMethodReference(MethodDesc method)
        {
            if (CheckType(method.OwningType) is string owningTypeFailure)
                return owningTypeFailure;

            foreach (TypeDesc instantiationType in method.Instantiation)
            {
                if (CheckType(instantiationType) is string failure)
                    return failure;
            }

            return CheckSignature(method.Signature);
        }

        /// <summary>
        /// Checks the body of a method executed by an analyzed static constructor, including every entity it
        /// references. Returns the failure reason, or null.
        /// </summary>
        internal string CheckMethodBody(MethodIL methodIL)
        {
            MethodDesc method = methodIL.OwningMethod;
            if (_methodChecks.TryGetValue(method, out string cached))
                return cached;

            string result = ComputeMethodBodyCheck(methodIL);
            _methodChecks.TryAdd(method, result);
            return result;
        }

        private string ComputeMethodBodyCheck(MethodIL methodIL)
        {
            MethodDesc method = methodIL.OwningMethod;
            if (!_moduleGroup.VersionsWithMethodBody(method))
                return "Method body outside version bubble: " + method;

            if (CheckMethodReference(method) is string methodFailure)
                return methodFailure;

            foreach (LocalVariableDefinition local in methodIL.GetLocals())
            {
                if (CheckType(local.Type) is string localFailure)
                    return localFailure;
            }

            var reader = new ILReader(methodIL.GetILBytes());
            while (reader.HasNext)
            {
                ILOpcode opcode = reader.ReadILOpcode();
                if (!HasEntityToken(opcode))
                {
                    reader.Skip(opcode);
                    continue;
                }

                object entity;
                try
                {
                    entity = methodIL.GetObject(reader.ReadILToken());
                }
                catch (TypeSystemException ex)
                {
                    return "Unresolvable token: " + ex.Message;
                }

                string failure = entity switch
                {
                    TypeDesc type => CheckType(type),
                    MethodDesc referencedMethod => CheckMethodReference(referencedMethod),
                    FieldDesc field => CheckType(field.OwningType) ?? CheckType(field.FieldType),
                    MethodSignature signature => CheckSignature(signature),
                    _ => null,
                };

                if (failure is not null)
                    return failure;
            }

            return null;
        }

        private static bool HasEntityToken(ILOpcode opcode)
        {
            switch (opcode)
            {
                case ILOpcode.jmp:
                case ILOpcode.call:
                case ILOpcode.calli:
                case ILOpcode.callvirt:
                case ILOpcode.cpobj:
                case ILOpcode.ldobj:
                case ILOpcode.newobj:
                case ILOpcode.castclass:
                case ILOpcode.isinst:
                case ILOpcode.unbox:
                case ILOpcode.ldfld:
                case ILOpcode.ldflda:
                case ILOpcode.stfld:
                case ILOpcode.ldsfld:
                case ILOpcode.ldsflda:
                case ILOpcode.stsfld:
                case ILOpcode.stobj:
                case ILOpcode.box:
                case ILOpcode.newarr:
                case ILOpcode.ldelema:
                case ILOpcode.ldelem:
                case ILOpcode.stelem:
                case ILOpcode.unbox_any:
                case ILOpcode.refanyval:
                case ILOpcode.mkrefany:
                case ILOpcode.ldtoken:
                case ILOpcode.ldftn:
                case ILOpcode.ldvirtftn:
                case ILOpcode.initobj:
                case ILOpcode.constrained:
                case ILOpcode.sizeof_:
                    return true;
                default:
                    return false;
            }
        }

        public void WriteReport(IEnumerable<DependencyNodeCore<NodeFactory>> markedNodes)
        {
            if (_reportDirectory is not string directory)
                return;

            var imports = new HashSet<InitializedStaticBaseImport>();
            int methodsWithFixups = 0;
            int methodFixups = 0;
            foreach (DependencyNodeCore<NodeFactory> node in markedNodes)
            {
                if (node is InitializedStaticBaseImport import)
                {
                    imports.Add(import);
                }
                else if (node is MethodWithGCInfo method && !method.IsEmpty)
                {
                    int count = method.Fixups.Count(f => f is InitializedStaticBaseImport);
                    if (count > 0)
                    {
                        methodsWithFixups++;
                        methodFixups += count;
                    }
                }
            }

            var importedTypes = new HashSet<TypeDesc>(imports.Select(i => i.Type));

            Directory.CreateDirectory(directory);
            using (var writer = new StreamWriter(Path.Combine(directory, "types.tsv")))
            {
                writer.WriteLine("Type\tModule\tGeneric\tHasCctor\tBeforeFieldInit\tEligible\tUsed\tExecutedMethods\tReason");
                foreach (KeyValuePair<TypeDesc, Lazy<TypeResult>> entry in _types.OrderBy(e => e.Key.ToString(), StringComparer.Ordinal))
                {
                    TypeDesc type = entry.Key;
                    TypeResult result = entry.Value.Value;
                    var mdType = type as MetadataType;
                    writer.WriteLine(string.Join('\t',
                        Sanitize(type.ToString()),
                        (mdType?.Module as EcmaModule)?.Assembly.GetName().Name ?? "",
                        type.HasInstantiation,
                        type.HasStaticConstructor,
                        mdType?.IsBeforeFieldInit ?? false,
                        result.IsEligible,
                        importedTypes.Contains(type),
                        result.ExecutedMethods?.Count ?? 0,
                        Sanitize(result.Reason ?? "")));
                }
            }

            File.WriteAllText(Path.Combine(directory, "summary.txt"),
                $"Queried types: {_types.Count}{Environment.NewLine}" +
                $"Eligible types: {_types.Values.Count(v => v.Value.IsEligible)}{Environment.NewLine}" +
                $"Initialized static base imports: {imports.Count} (GC: {imports.Count(i => i.IsGCStatic)}, NonGC: {imports.Count(i => !i.IsGCStatic)}){Environment.NewLine}" +
                $"Types with imports: {importedTypes.Count}{Environment.NewLine}" +
                $"Methods with initialized static base fixups: {methodsWithFixups}{Environment.NewLine}" +
                $"Initialized static base method fixups: {methodFixups}{Environment.NewLine}" +
                $"{Environment.NewLine}Static field access queries (getFieldInfo, includes abandoned inlinees):{Environment.NewLine}" +
                string.Concat(_accessCounts.OrderByDescending(e => e.Value).ThenBy(e => e.Key, StringComparer.Ordinal)
                    .Select(e => $"  {e.Value,8}  {e.Key}{Environment.NewLine}")) +
                $"{Environment.NewLine}Ineligible types by reason:{Environment.NewLine}" +
                string.Concat(_types.Values.Where(v => !v.Value.IsEligible)
                    .GroupBy(v => ReasonCategory(v.Value.Reason)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => $"  {g.Count(),8}  {g.Key}{Environment.NewLine}")));

            static string Sanitize(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        }
    }

    /// <summary>
    /// Restrictions applied to a single static constructor interpretation. See #InitializedStaticBases.
    /// </summary>
    internal sealed class ReadyToRunPreinitConstraints
    {
        private readonly ReadyToRunInitializedStaticsAnalysis _analysis;
        private readonly HashSet<MethodDesc> _executedMethods = new HashSet<MethodDesc>();

        public ReadyToRunPreinitConstraints(ReadyToRunInitializedStaticsAnalysis analysis)
        {
            _analysis = analysis;
        }

        public bool AllowNestedStaticConstructors => false;

        public TypeDesc NestedStaticConstructor { get; private set; }

        public void RecordNestedStaticConstructor(TypeDesc type) => NestedStaticConstructor ??= type;

        public void RecordExecutedMethod(MethodDesc method) => _executedMethods.Add(method);

        public string CheckMethod(MethodIL methodIL)
        {
            RecordExecutedMethod(methodIL.OwningMethod);
            return _analysis.CheckMethodBody(methodIL);
        }

        public HashSet<MethodDesc> GetCanonicalExecutedMethods()
        {
            var result = new HashSet<MethodDesc>();
            foreach (MethodDesc method in _executedMethods)
                result.Add(method.GetCanonMethodTarget(CanonicalFormKind.Specific));
            return result;
        }
    }
}
