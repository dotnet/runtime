// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using ILCompiler.DependencyAnalysis.Wasm;
using Internal.JitInterface;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>A native function the P/Invoke or QCall table resolves a name to.</summary>
    internal readonly record struct NativeTableEntry(string Name, string Symbol, WasmFuncType Type);

    /// <summary>The resolution tables <see cref="PInvokeTableGenerator.BuildPInvokeTable"/> settles on.</summary>
    internal sealed class PInvokeTableModel
    {
        public List<(string Module, List<NativeTableEntry> Entries)> Modules { get; } = [];
        public List<NativeTableEntry> QCalls { get; } = [];
    }

    /// <summary>
    /// Computes the static P/Invoke and QCall resolution tables and validates the native-to-interpreter callbacks.
    /// </summary>
    internal sealed class PInvokeTableGenerator(InteropLogger log)
    {
        public PInvokeTableModel BuildPInvokeTable(TargetDetails target, ModuleDesc systemModule, IEnumerable<string> pinvokeModules, List<PInvokeInfo> pinvokes, IEnumerable<string> pinvokeModuleLists = null)
        {
            var model = new PInvokeTableModel();
            var pointer = new WasmPointerType(target);
            var linked = new DirectPInvokeSet(target, pinvokeModules, pinvokeModuleLists ?? []);

            // Modules an unresolved P/Invoke has already been reported for, so each is logged once.
            var skippedModules = new HashSet<string>(StringComparer.Ordinal);
            var modules = new SortedSet<string>(StringComparer.Ordinal);
            var qcallImports = new List<PInvokeInfo>();
            var linkedEntryPoints = new HashSet<PInvokeInfo>();

            foreach (PInvokeInfo pinvoke in pinvokes)
            {
                // [WasmImportLinkage] P/Invokes resolve through the import table object instead.
                if (pinvoke.WasmLinkage)
                    continue;

                if (pinvoke.Module == "QCall")
                {
                    if (pinvoke.Method.Module == systemModule)
                        qcallImports.Add(pinvoke);
                    continue;
                }

                if (modules.Contains(pinvoke.Module))
                    continue;

                // Linkage accepts module name variations; the table keys on the exact managed name.
                if (linked.ContainsModule(pinvoke.Module))
                {
                    modules.Add(pinvoke.Module);
                    continue;
                }

                if (linked.TryGetDirectEntryPoint(pinvoke.Method, out _))
                {
                    linkedEntryPoints.Add(pinvoke);
                }
                else
                {
                    // Unresolved module: not statically linked, "*" or QCall.
                    // Skip it and throw at runtime if it is ever called.
                    // Deliberately not a warning: assemblies routinely carry P/Invokes for platforms they
                    // are not running on - a NuGet package with Windows and Linux entry points, say - and
                    // those are never reached on wasm. P/Invoke resolution failure is a runtime condition,
                    // so reporting it at build time produces false positives that have to be suppressed.
                    if (skippedModules.Add(pinvoke.Module))
                        log.Verbose($"Skipping unresolved PInvoke '{pinvoke.Module}!{pinvoke.EntryPoint}' for method '{pinvoke.Method.OwningType}::{pinvoke.Method.Name.ToString()}' (not statically linked on wasm; will throw if called).");
                }
            }

            // Whole-module linkage includes every P/Invoke of the module.
            List<PInvokeInfo> emitted = pinvokes
                .Where(pinvoke => !pinvoke.WasmLinkage
                    && (modules.Contains(pinvoke.Module) || linkedEntryPoints.Contains(pinvoke)))
                .ToList();
            modules.UnionWith(linkedEntryPoints.Select(pinvoke => pinvoke.Module));

            var pinvokesGroupedByEntryPoint = emitted
                                                .OrderBy(pinvoke => pinvoke.EntryPoint, StringComparer.Ordinal)
                                                .GroupBy(CEntryPoint, StringComparer.Ordinal);

            foreach (IGrouping<string, PInvokeInfo> group in pinvokesGroupedByEntryPoint)
            {
                PInvokeInfo[] candidates = group.Distinct().ToArray();
                PInvokeInfo first = candidates[0];
                // A P/Invoke failing to bind is a runtime error, so skip what can't be declared rather than failing
                // the build. ReadyToRun doesn't bind these directly either (see IsDirectPInvoke).
                MethodDesc[] methods = candidates.Select(c => (MethodDesc)c.Method).ToArray();
                bool variadic = IsVariadic(methods);
                if (variadic || LowerToDifferentSignatures(methods))
                {
                    string problem = variadic ? "with varargs" : "with signatures that lower to different WebAssembly signatures";
                    log.Warning("WASM0001", $"Found a native function ({first.EntryPoint}) {problem} in {first.Module}." +
                                     " Calling such functions is not supported, and will fail at runtime." +
                                    $" Managed DllImports: {Environment.NewLine}{ListImports(candidates)}");

                    foreach (PInvokeInfo candidate in candidates)
                        candidate.Skip = true;
                }
            }

            foreach (string module in modules)
            {
                // The order here is not important to the runtime, but it has to be stable.
                var groups = emitted
                    .Where(pinvoke => pinvoke.Module == module && !pinvoke.Skip)
                    .OrderBy(pinvoke => pinvoke.EntryPoint, StringComparer.Ordinal)
                    .GroupBy(pinvoke => pinvoke.EntryPoint, StringComparer.Ordinal)
                    .ToList();

                if (groups.Count == 0)
                    continue;

                model.Modules.Add((module, groups
                    .Select(group => new NativeTableEntry(group.Key, CEntryPoint(group.First()), GetNativeFuncType(group.First(), pointer)))
                    .ToList()));
            }

            BuildQCallTable(target, pointer, qcallImports, model.QCalls);
            return model;

            static string ListImports(PInvokeInfo[] candidates)
                => string.Join(Environment.NewLine, candidates.Select(
                    p => $"    {p.Method} (in [{((EcmaAssembly)p.Method.Module).GetName().Name}] {p.Method.OwningType})"));
        }

        /// <summary>
        /// Whether the P/Invokes of one native entry point can't share the single declaration the table holds:
        /// they differ in arity, which suggests C varargs, or lower to different WebAssembly signatures.
        /// </summary>
        internal static bool HasIncompatibleSignatures(IReadOnlyList<MethodDesc> methods)
            => IsVariadic(methods) || LowerToDifferentSignatures(methods);

        private static bool IsVariadic(IReadOnlyList<MethodDesc> methods)
        {
            for (int i = 1; i < methods.Count; i++)
            {
                if (methods[i].Signature.Length != methods[0].Signature.Length)
                    return true;
            }

            return false;
        }

        private static bool LowerToDifferentSignatures(IReadOnlyList<MethodDesc> methods)
        {
            if (methods.Count < 2)
                return false;

            // Compare the native function types: the richer interpreter signature also records
            // struct sizes that don't change how the struct is passed.
            WasmFuncType first = WasmLowering.GetSignature(methods[0].Signature, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly).FuncType;
            for (int i = 1; i < methods.Count; i++)
            {
                if (!WasmLowering.GetSignature(methods[i].Signature, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly).FuncType.Equals(first))
                    return true;
            }

            return false;
        }

        private static void BuildQCallTable(TargetDetails target, WasmPointerType pointer, List<PInvokeInfo> qcallImports, List<NativeTableEntry> entries)
        {
            var identities = new Dictionary<string, PInvokeInfo>(StringComparer.Ordinal);
            foreach (PInvokeInfo entry in qcallImports)
            {
                if (identities.TryGetValue(entry.EntryPoint, out PInvokeInfo previous)
                    && (entry.Method.IsInternalCall || previous.Method.IsInternalCall)
                    && entry.Method != previous.Method)
                {
                    throw new LogAsErrorException(
                        $"Native entrypoint '{entry.EntryPoint}' conflicts between '{previous.Method}' and '{entry.Method}'.");
                }
                identities[entry.EntryPoint] = entry;
            }

            // void* memmove(void*, const void*, size_t) and void* memset(void*, int, size_t), as string.h declares them.
            WasmValueType p = pointer.ValueType;
            var memmoveType = new WasmFuncType(new WasmResultType([p, p, p]), new WasmResultType([p]));
            var memsetType = new WasmFuncType(new WasmResultType([p, WasmValueType.I32, p]), new WasmResultType([p]));
            foreach (PInvokeInfo qcall in qcallImports
                .OrderBy(p => p.EntryPoint, StringComparer.Ordinal)
                .DistinctBy(p => p.EntryPoint, StringComparer.Ordinal))
            {
                if (qcall.EntryPoint is "memmove" or "memset")
                {
                    // Browser uses bulk-memory wrappers rather than the libc functions.
                    string symbol = target.OperatingSystem == TargetOS.Browser ? "QCall_" + qcall.EntryPoint : qcall.EntryPoint;
                    entries.Add(new NativeTableEntry(qcall.EntryPoint, symbol, qcall.EntryPoint == "memmove" ? memmoveType : memsetType));
                }
                else
                {
                    entries.Add(new NativeTableEntry(qcall.EntryPoint, CEntryPoint(qcall), GetNativeFuncType(qcall, pointer)));
                }
            }
        }

        /// <summary>
        /// Sorts and validates the native-to-interpreter callbacks and assigns the symbols their wrappers use.
        /// </summary>
        public static void PrepareCallbacks(List<PInvokeCallback> callbacks)
        {
            var callbackNames = new HashSet<string>();
            var keys = new HashSet<string>();
            callbacks.Sort(new PInvokeCallbackComparer());
            foreach (PInvokeCallback cb in callbacks)
            {
                RejectUnsupportedCallbackSignature(cb);
                cb.EntrySymbol = FixedSymbolName(cb);

                if (!callbackNames.Add(cb.EntrySymbol))
                    throw new LogAsErrorException($"Two callbacks with the same symbol '{cb.EntrySymbol}' are not supported.");

                if (!keys.Add(cb.Key))
                    throw new LogAsErrorException($"Two callbacks with the same Name and number of arguments '{cb.Key}' are not supported.");

                // That check only catches overloads of the same arity, which collide outright. Different
                // arities produce distinct keys and distinct symbols, yet the export wrapper resolves its
                // MethodDesc through LookupUnmanagedCallersOnlyMethodByName, which matches on the
                // declaring type and the method name alone. Overloads are indistinguishable to it, so an
                // export sharing its name with another callback would be handed whichever MethodDesc the
                // walk reached first and would then call it with its own arguments.
                //
                // This is a stopgap for a lookup that cannot express what it means to ask. If the runtime
                // ever resolves these unambiguously, this rejection should go away with it.
                if (cb.IsExport)
                    RejectAmbiguousExport(cb);
            }

            // The runtime walks every [UnmanagedCallersOnly] method the type declares, so match that.
            static void RejectAmbiguousExport(PInvokeCallback cb)
            {
                List<string> ambiguous = [];
                foreach (MethodDesc candidate in cb.Method.OwningType.GetMethods())
                {
                    if (candidate != cb.Method
                        && candidate.Name.StringEquals(cb.MethodName)
                        && candidate.HasCustomAttribute("System.Runtime.InteropServices", "UnmanagedCallersOnlyAttribute"))
                    {
                        ambiguous.Add(candidate.ToString());
                    }
                }

                if (ambiguous.Count == 0)
                    return;

                ambiguous.Add(cb.Method.ToString());
                ambiguous.Sort(StringComparer.Ordinal);

                throw new LogAsErrorException(
                    $"Exported callback '{cb.EntryPoint}' cannot be resolved at run time: '{cb.TypeFullName}' declares more than one [UnmanagedCallersOnly] method named '{cb.MethodName}', and the runtime looks them up by name alone. Give them distinct names: {string.Join(", ", ambiguous)}");
            }

            static void RejectUnsupportedCallbackSignature(PInvokeCallback cb)
            {
                List<string> loweredTokens = InteropSignature.ParseSignatureTokens(
                    InteropSignature.GetMethodSignature(cb.Method, WasmLowering.LoweringFlags.IsUnmanagedCallersOnly));
                string token = null;
                for (int i = 1; i < loweredTokens.Count; i++)
                {
                    if (IsUnsupportedToken(loweredTokens[i]))
                    {
                        token = loweredTokens[i];
                        break;
                    }
                }

                if (token is null && !cb.IsVoid)
                {
                    string returnToken = InteropSignature.GetAbiToken(cb.ReturnType);
                    if (IsUnsupportedToken(returnToken))
                        token = returnToken;
                }

                if (token is not null)
                {
                    throw new LogAsErrorException(
                        $"UnmanagedCallersOnly callback '{cb.Method}' has unsupported signature token '{token}', which the generated native wrapper does not support.");
                }

                static bool IsUnsupportedToken(string token) =>
                    token is "V" || InteropSignature.IsMultiSlotToken(token);
            }
        }

        private static string CEntryPoint(PInvokeInfo pinvoke) => FixupSymbolName(pinvoke.EntryPoint);

        /// <summary>The wasm type of the native function a P/Invoke or QCall binds to.</summary>
        private static WasmFuncType GetNativeFuncType(PInvokeInfo pinvoke, WasmPointerType pointer)
        {
            MethodSignature signature = pinvoke.Method.Signature;
            TypeDesc returnType = signature.ReturnType;
            List<WasmValueType> parameters = [];
            foreach (TypeDesc parameter in ParameterTypes(signature))
                parameters.Add(CTypeToWasmType(MapType(parameter), pointer));

            if (pinvoke.Method.IsInternalCall)
            {
                if (!signature.IsStatic)
                    parameters.Insert(0, pointer.ValueType);
                parameters.Insert(0, pointer.ValueType);
                parameters.Add(pointer.ValueType);
            }

            if (IsPassedByReference(returnType))
            {
                returnType = pinvoke.Method.Context.GetWellKnownType(WellKnownType.Void);
                parameters.Insert(0, pointer.ValueType);
            }

            string returnCType = MapType(returnType);
            return new WasmFuncType(new WasmResultType(parameters.ToArray()),
                new WasmResultType(returnCType == "void" ? [] : [CTypeToWasmType(returnCType, pointer)]));
        }

        /// <summary>The wasm value type a C type that <see cref="MapType"/> produces lowers to.</summary>
        internal static WasmValueType CTypeToWasmType(string cType, WasmPointerType pointer) => cType switch
        {
            "double" => WasmValueType.F64,
            "float" => WasmValueType.F32,
            "int64_t" or "uint64_t" => WasmValueType.I64,
            "void *" => pointer.ValueType,
            _ => WasmValueType.I32,
        };

        private static string FixedSymbolName(PInvokeCallback cb)
        {
            string paramTypes = cb.Parameters.Length > 0
                ? string.Join("_", ParameterTypes(cb.Parameters).Select(TypeToNameType))
                : "Void";

            return FixupSymbolName($"{cb.EntryName}_{paramTypes}_Ret{TypeToNameType(cb.ReturnType)}");
        }

        /// <summary>
        /// Whether the wasm ABI moves a struct by reference instead of as a bare value. Padding,
        /// several fields, or a type too wide for one slot all force the hidden-pointer form, so the
        /// C declaration has to say <c>void *</c> rather than unwrap to the field's type.
        /// </summary>
        internal static bool IsPassedByReference(TypeDesc type)
        {
            if (!type.IsValueType || type.IsPrimitive || type.IsEnum || type is FunctionPointerType)
                return false;

            return InteropSignature.GetAbiToken(type)[0] is 'S' or 'A';
        }

        private static string TypeToNameType(TypeDesc type)
        {
            if (!type.IsValueType || type.IsPointer || type.IsByRef || type is FunctionPointerType)
                return "I32";

            if (type.IsEnum)
                return TypeToNameType(type.UnderlyingType);

            return InteropSignature.TokenToNameType(InteropSignature.GetAbiToken(type));
        }

        internal static string MapType(TypeDesc type) => type.Category switch
        {
            TypeFlags.Void => "void",
            TypeFlags.Double => "double",
            TypeFlags.Single => "float",
            TypeFlags.Int64 => "int64_t",
            TypeFlags.UInt64 => "uint64_t",
            TypeFlags.Int32 or TypeFlags.Int16 or TypeFlags.Char or TypeFlags.Boolean or TypeFlags.SByte => "int32_t",
            TypeFlags.UInt32 or TypeFlags.UInt16 or TypeFlags.Byte => "uint32_t",
            TypeFlags.IntPtr or TypeFlags.UIntPtr => "void *",
            _ => PickCTypeNameForUnknownType(type)
        };

        private static string PickCTypeNameForUnknownType(TypeDesc type)
        {
            // Pass objects by-reference (their address by-value), and pointers and function pointers
            // by-value.
            if (!type.IsValueType || type.IsPointer || type is FunctionPointerType)
                return "void *";

            if (type.IsEnum)
                return MapType(type.UnderlyingType);

            // The wasm C ABI hands a struct over as a bare scalar only when it recursively contains a
            // single scalar that fills it. Padding or extra fields make it travel by reference, so ask
            // the same lowering the runtime encodes into the signature instead of unwrapping blindly:
            // otherwise a `[StructLayout(Size = 16)] struct { long V; }` parameter is declared int64_t
            // while the caller passes a pointer.
            if (IsPassedByReference(type))
                return "void *";

            // https://github.com/WebAssembly/tool-conventions/blob/main/BasicCABI.md#function-signatures
            // Any struct or union that recursively (including through nested structs, unions, and arrays)
            //  contains just a single scalar value and is not specified to have greater than natural alignment.
            // FIXME: Handle the scenario where there are fields of struct types that contain no members
            FieldDesc singleField = null;
            foreach (FieldDesc field in ((MetadataType)type).GetFields())
            {
                if (field.IsStatic)
                    continue;

                if (singleField is not null)
                    return "void *";

                singleField = field;
            }

            return singleField is not null ? MapType(singleField.FieldType) : "void *";
        }

        private static readonly char[] s_charsToReplace = ['.', '-', '+', '<', '>'];

        /// <summary><see cref="MethodSignature"/> is indexable but not enumerable; this makes it LINQ-friendly.</summary>
        internal static IEnumerable<TypeDesc> ParameterTypes(MethodSignature signature)
        {
            for (int i = 0; i < signature.Length; i++)
                yield return signature[i];
        }

        // Keep in sync with Utils.FixupSymbolName in src/tasks/Common/Utils.cs
        /// <summary>
        /// Rewrites a name into something that can be used as a C identifier, reversibly enough that
        /// two different names cannot collide.
        /// </summary>
        private static string FixupSymbolName(string name)
        {
            var sb = new StringBuilder();
            foreach (byte b in Encoding.UTF8.GetBytes(name))
            {
                if (b is (>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'z') or (>= (byte)'A' and <= (byte)'Z') or (byte)'_')
                    sb.Append((char)b);
                else if (Array.IndexOf(s_charsToReplace, (char)b) >= 0)
                    sb.Append('_');
                else
                    sb.Append(CultureInfo.InvariantCulture, $"_{b:X}_");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Equivalent to <c>ULONG HashString(LPCWSTR szStr)</c> in the CoreCLR runtime,
        /// src/coreclr/inc/utilcode.h.
        /// </summary>
        internal static uint HashString(string str)
        {
            uint hash = 5381;
            foreach (char c in str)
                hash = ((hash << 5) + hash) ^ c;

            return hash;
        }
    }
}
