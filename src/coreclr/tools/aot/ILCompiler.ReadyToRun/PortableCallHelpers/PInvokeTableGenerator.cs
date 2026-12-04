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

    /// <summary>The resolution tables <see cref="PInvokeTableGenerator.EmitPInvokeTable"/> emitted.</summary>
    internal sealed class PInvokeTableModel
    {
        public List<(string Module, List<NativeTableEntry> Entries)> Modules { get; } = [];
        public List<NativeTableEntry> QCalls { get; } = [];
    }

    /// <summary>
    /// Emits the static P/Invoke resolution table and the native-to-interpreter reverse thunks.
    /// </summary>
    internal sealed class PInvokeTableGenerator(InteropLogger log)
    {
        public PInvokeTableModel EmitPInvokeTable(TextWriter w, TargetDetails target, ModuleDesc systemModule, IEnumerable<string> pinvokeModules, List<PInvokeInfo> pinvokes, IEnumerable<string> pinvokeModuleLists = null, bool wasmImportsInCpp = false)
        {
            var model = new PInvokeTableModel();
            var linked = new DirectPInvokeSet(target, pinvokeModules, pinvokeModuleLists ?? []);

            // Modules an unresolved P/Invoke has already been reported for, so each is logged once.
            // Only the logging is suppressed: a module a later P/Invoke does resolve - through
            // [WasmImportLinkage], say - still has to make it into the table.
            var skippedModules = new HashSet<string>(StringComparer.Ordinal);
            var modules = new SortedSet<string>(StringComparer.Ordinal);
            var qcallImports = new List<PInvokeInfo>();
            var linkedEntryPoints = new HashSet<PInvokeInfo>();

            foreach (PInvokeInfo pinvoke in pinvokes)
            {
                if (pinvoke.WasmLinkage && !wasmImportsInCpp)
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

                // Handle special modules, and add them to the list of modules otherwise, skip them
                // and throw an exception at runtime if they are called.
                if (pinvoke.WasmLinkage)
                {
                    // WasmLinkage means we need to import the module
                    modules.Add(pinvoke.Module);
                    log.Verbose($"Adding module {pinvoke.Module} for WasmImportLinkage");
                }
                else if (linked.TryGetDirectEntryPoint(pinvoke.Method, out _))
                {
                    linkedEntryPoints.Add(pinvoke);
                }
                else
                {
                    // Unresolved module: not statically linked, [WasmImportLinkage], "*" or QCall.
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
                .Where(pinvoke => (!pinvoke.WasmLinkage || wasmImportsInCpp)
                    && (modules.Contains(pinvoke.Module) || linkedEntryPoints.Contains(pinvoke)))
                .ToList();
            modules.UnionWith(linkedEntryPoints.Select(pinvoke => pinvoke.Module));

            w.WriteLine(
                """
                //
                // GENERATED FILE, DON'T EDIT
                // Generated by coreclr callhelpers generator
                //

                #include <callhelpers.hpp>
                #include <minipal/entrypoints.h>

                extern "C" {
                """);

            var linkedDecls = new List<string>();
            var globalNames = new HashSet<string>(StringComparer.Ordinal);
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

                    continue;
                }

                // The table holds one address per entry point, so declare it once per linkage.
                PInvokeInfo imported = candidates.FirstOrDefault(c => c.WasmLinkage);
                if (imported is not null)
                {
                    w.WriteLine(GenPInvokeDecl(imported));
                    globalNames.Add(CEntryPoint(imported));
                }

                PInvokeInfo linkedEntryPoint = candidates.FirstOrDefault(c => !c.WasmLinkage);
                if (linkedEntryPoint is not null)
                    linkedDecls.Add(GenPInvokeDecl(linkedEntryPoint, CEntryPoint(linkedEntryPoint)));
            }

            w.Write(
                """
                } // extern "C"

                """);

            // Statically linked entry points, such as libc!strlen, are declared with C++ linkage in a
            // namespace and bound by asm label, so they can't conflict with header declarations or with
            // the [WasmImportLinkage] declarations above, whose names the namespace avoids.
            string linkedNamespace = "direct_pinvoke";
            while (globalNames.Contains(linkedNamespace))
                linkedNamespace += "_";

            if (linkedDecls.Count > 0)
            {
                w.WriteLine($"namespace {linkedNamespace} {{");
                foreach (string decl in linkedDecls)
                    w.WriteLine(decl);
                w.WriteLine($"}} // namespace {linkedNamespace}");
            }

            var moduleImports = new Dictionary<string, List<string>>();
            foreach (string module in modules)
            {
                // the order here is not important, because we use hash tables, we want it to be stable though
                var groups = emitted
                    .Where(pinvoke => pinvoke.Module == module && !pinvoke.Skip)
                    .OrderBy(pinvoke => pinvoke.EntryPoint, StringComparer.Ordinal)
                    .GroupBy(pinvoke => pinvoke.EntryPoint, StringComparer.Ordinal)
                    .ToList();
                List<string> imports = groups
                    .Select(group =>
                    {
                        PInvokeInfo p = group.First();
                        // The runtime resolver looks up by managed EntryPoint, which can differ from the
                        // C symbol: [WasmImportLinkage] mangles it per module.
                        string address = p.WasmLinkage ? CEntryPoint(p) : $"{linkedNamespace}::{CEntryPoint(p)}";
                        return $"    {{ \"{EscapeLiteral(p.EntryPoint)}\", (void*)&{address} }}, // {ListRefs(group)}{w.NewLine}";
                    })
                    .ToList();

                // Every import of the module was skipped; an empty array would not compile.
                if (imports.Count == 0)
                    continue;

                model.Modules.Add((module, groups
                    .Select(group => new NativeTableEntry(group.Key, CEntryPoint(group.First()), GetNativeFuncType(group.First())))
                    .ToList()));
                moduleImports[module] = imports;
                w.Write(
                    $$"""

                    static const Entry s_{{FixupSymbolName(module)}} [] = {
                    {{string.Concat(imports)}}};

                    """);
            }

            w.Write(
                $$"""

                typedef struct PInvokeTable {
                    const char* LibraryName;
                    const Entry* Entries;
                    size_t EntryCount;
                } PInvokeTable;

                static PInvokeTable s_PInvokeTables[] = {
                    {{string.Join($",{w.NewLine}    ", modules.Where(moduleImports.ContainsKey).Select(m => $"{{\"{EscapeLiteral(m)}\", s_{FixupSymbolName(m)}, {moduleImports[m].Count}}}"))}}
                };
                const size_t s_PInvokeTablesCount = sizeof(s_PInvokeTables) / sizeof(s_PInvokeTables[0]);

                const void* callhelpers_pinvoke_override(const char* library_name, const char* entry_point_name)
                {
                    for (size_t i = 0; i < s_PInvokeTablesCount; i++)
                    {
                        if (strcmp(library_name, s_PInvokeTables[i].LibraryName) == 0)
                        {
                            LOG((LF_INTEROP, LL_INFO1000, "Wasm callhelpers PInvoke override for: lib: %s, entry: %s \n", library_name, entry_point_name));
                            return minipal_resolve_dllimport(s_PInvokeTables[i].Entries, s_PInvokeTables[i].EntryCount, entry_point_name);
                        }
                    }

                    return nullptr;
                }

                """);

            EmitQCallTable(w, target, qcallImports, model.QCalls);
            return model;

            static string ListImports(PInvokeInfo[] candidates)
                => string.Join(Environment.NewLine, candidates.Select(
                    p => $"    {p.Method} (in [{((EcmaAssembly)p.Method.Module).GetName().Name}] {p.Method.OwningType})"));

            static string ListRefs(IGrouping<string, PInvokeInfo> group)
                => string.Join(", ", group.Select(c => ((EcmaAssembly)c.Method.Module).GetName().Name).Distinct().OrderBy(n => n, StringComparer.Ordinal));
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

        private void EmitQCallTable(TextWriter w, TargetDetails target, List<PInvokeInfo> qcallImports, List<NativeTableEntry> entries)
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

            var qcalls = qcallImports
                .OrderBy(p => p.EntryPoint, StringComparer.Ordinal)
                .DistinctBy(p => p.EntryPoint, StringComparer.Ordinal)
                .ToArray();

            if (qcalls.Length == 0)
            {
                w.WriteLine(
                    """
                    const void* ResolveRuntimeHelperEntrypoint(const char* name)
                    {
                        return nullptr;
                    }
                    """);
                return;
            }

            w.WriteLine("extern \"C\" {");
            foreach (PInvokeInfo qcall in qcalls)
            {
                // string.h already declares the libc functions. Browser uses bulk-memory wrappers instead.
                if (qcall.EntryPoint is "memmove" or "memset")
                {
                    if (target.OperatingSystem == TargetOS.Browser)
                    {
                        w.WriteLine(qcall.EntryPoint == "memmove"
                            ? "    void* RuntimeHelper_memmove(void* dest, const void* src, size_t len) __asm__(\"QCall_memmove\");"
                            : "    void* RuntimeHelper_memset(void* dest, int value, size_t len) __asm__(\"QCall_memset\");");
                    }
                    continue;
                }

                // common.h can already declare runtime helpers with VM types. Use a separate C identifier
                // with the same linker symbol for the metadata-derived ABI declaration.
                w.WriteLine(GenPInvokeDecl(qcall, $"RuntimeHelper_{CEntryPoint(qcall)}"));
            }
            w.WriteLine("} // extern \"C\"");
            w.WriteLine();
            w.WriteLine("static const Entry s_RuntimeHelpers[] = {");
            // void* (void*, const void*/int, size_t), as string.h declares them.
            var memoryFunctionType = new WasmFuncType(
                new WasmResultType([WasmValueType.I32, WasmValueType.I32, WasmValueType.I32]),
                new WasmResultType([WasmValueType.I32]));
            foreach (PInvokeInfo qcall in qcalls)
            {
                if (target.OperatingSystem == TargetOS.Browser && qcall.EntryPoint is "memmove" or "memset")
                {
                    w.WriteLine($"    {{ \"{qcall.EntryPoint}\", (void*)&RuntimeHelper_{qcall.EntryPoint} }},");
                    entries.Add(new NativeTableEntry(qcall.EntryPoint, "QCall_" + qcall.EntryPoint, memoryFunctionType));
                }
                else if (qcall.EntryPoint is "memmove" or "memset")
                {
                    w.WriteLine($"    DllImportEntry({qcall.EntryPoint})");
                    entries.Add(new NativeTableEntry(qcall.EntryPoint, qcall.EntryPoint, memoryFunctionType));
                }
                else
                {
                    w.WriteLine($"    {{ \"{EscapeLiteral(qcall.EntryPoint)}\", (void*)&RuntimeHelper_{CEntryPoint(qcall)} }},");
                    entries.Add(new NativeTableEntry(qcall.EntryPoint, CEntryPoint(qcall), GetNativeFuncType(qcall)));
                }
            }
            w.WriteLine(
                """
                };

                const void* ResolveRuntimeHelperEntrypoint(const char* name)
                {
                    return minipal_resolve_dllimport(s_RuntimeHelpers, sizeof(s_RuntimeHelpers) / sizeof(s_RuntimeHelpers[0]), name);
                }
                """);
        }

        public void EmitNativeToInterp(TextWriter w, List<PInvokeCallback> callbacks)
        {
            // Generate the native->interpreter entry functions. Native code calls these directly, so
            // each one carries the native signature its caller expects, taken from the
            // [UnmanagedCallersOnly] method it wraps. Only blittable parameter and return types are
            // supported.
            //
            // Each wrapper caches the MethodDesc it dispatches to in a static and hands the arguments to
            // ExecuteInterpretedMethodFromUnmanaged. If the method has switched to native code since the
            // wrapper was handed out, that call returns the native entrypoint instead of running the
            // method, and the wrapper calls it with its native signature. The g_ReverseThunks table emitted at the end maps
            // the runtime's key for a method to its wrapper, and the runtime fills that static in as it
            // hands the wrapper out. An export is not handed out that way, so it resolves the static
            // itself, by name, on the first call.
            // The R2R dispatch below is emitted only for callbacks exported by name, so its extern is too:
            // native code reaches those wrappers directly, while every other reverse thunk is handed out by
            // the runtime, which already prefers R2R code before falling back to the interpreter wrapper.
            bool anyExport = callbacks.Any(cb => cb.IsExport);
            string r2rExtern = anyExport
                ? w.NewLine + "extern \"C\" void* GetR2RNativeCodeForUnmanagedCallersOnly(MethodDesc* pMD);"
                : string.Empty;
            w.Write(
                $$"""
                //
                // GENERATED FILE, DON'T EDIT
                // Generated by coreclr callhelpers generator
                //

                #include <callhelpers.hpp>

                // WASM-TODO: The method lookup would ideally be fully qualified assembly and then methodDef token.
                // The current approach has limitations with overloaded methods.
                extern "C" void LookupUnmanagedCallersOnlyMethodByName(const char* fullQualifiedTypeName, const char* methodName, MethodDesc** ppMD);
                extern "C" void* ExecuteInterpretedMethodFromUnmanaged(MethodDesc* pMD, int8_t* args, size_t argSize, int8_t* ret, PCODE callerIp);{{r2rExtern}}

                """);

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

                int parameterCount = cb.Parameters.Length;
                string argsArgs = parameterCount > 0 ? "(int8_t*)args, sizeof(args)" : "nullptr, 0";
                string[] parameterCTypes = ParameterTypes(cb.Parameters).Select(MapType).ToArray();
                // A cast converts a float numerically, while the slot has to carry its bits, so copy
                // those instead. Every other type this emits reaches the slot unchanged through a cast.
                bool CarriesBits(int i) => parameterCTypes[i] is "float" or "double";
                string argsDeclaration = parameterCount > 0
                    ? $"\n\n    int64_t args[{parameterCount}] = {{ {string.Join(", ", Enumerable.Range(0, parameterCount).Select(i => CarriesBits(i) ? "0" : $"(int64_t)arg{i}"))} }};"
                      + string.Concat(Enumerable.Range(0, parameterCount).Where(CarriesBits).Select(i => $"\n    memcpy(&args[{i}], &arg{i}, sizeof(arg{i}));"))
                    : string.Empty;
                // A struct the wasm C ABI returns by reference arrives as a hidden leading pointer to
                // caller-owned storage, with no return value, so the interpreter writes straight into it.
                bool returnsViaBuffer = IsPassedByReference(cb.ReturnType);
                bool hasResult = !cb.IsVoid && !returnsViaBuffer;
                string returnCType = returnsViaBuffer ? "void" : MapType(cb.ReturnType);
                string retArg = returnsViaBuffer ? "(int8_t*)sret" : hasResult ? "(int8_t*)&result" : "nullptr";
                string parametersDeclaration = string.Join(", ",
                    (returnsViaBuffer ? ["void * sret"] : Array.Empty<string>())
                    .Concat(parameterCTypes.Select((p, i) => $"{p} arg{i}")));
                string arguments = string.Join(", ",
                    (returnsViaBuffer ? ["sret"] : Array.Empty<string>())
                    .Concat(Enumerable.Range(0, parameterCount).Select(i => $"arg{i}")));

                // A partial R2R image can compile an UnmanagedCallersOnly callback to native code. That R2R
                // code is the directly-callable native entrypoint (same ABI as this wrapper's parameters), so
                // dispatch to it and skip the interpreter/interp->R2R path entirely.
                //
                // Only callbacks exported by name need this here: native code holds the extern "C" export and
                // calls this wrapper directly, so the wrapper itself has to reach the R2R entrypoint. Every
                // other reverse thunk is handed out by the runtime through GetUnmanagedCallersOnlyThunk, which
                // already returns the R2R native code directly and only falls back to this interpreter wrapper
                // when the method has no native code -- so the dispatch would be dead code there.
                string paramTypesOnly = string.Join(", ",
                    (returnsViaBuffer ? ["void *"] : Array.Empty<string>()).Concat(parameterCTypes));
                string NativeDispatch(string target) => hasResult
                    ? $"return (({returnCType}(*)({paramTypesOnly})){target})({arguments});"
                    : $"((void(*)({paramTypesOnly})){target})({arguments});{w.NewLine}        return;";
                string r2rDispatch = NativeDispatch("r2r");
                // Cache the resolved entrypoint in a per-callback static, published with acquire/release
                // atomics: these are native entry points that can be entered concurrently, and the value is
                // computed identically on every call, so the racing read/write is benign but must not tear.
                string r2rStaticDecl = cb.IsExport
                    ? $"{w.NewLine}static void* R2RCode_{cb.EntrySymbol} = (void*)(intptr_t)-1;"
                    : string.Empty;
                string nativeCacheUpdate = cb.IsExport
                    ? $"{w.NewLine}        __atomic_store_n(&R2RCode_{cb.EntrySymbol}, nativeCode, __ATOMIC_RELEASE);"
                    : string.Empty;
                string r2rSection = cb.IsExport
                    ? w.NewLine + $$"""
                            // Prefer the R2R native entrypoint when this callback was compiled (partial R2R).
                            // Resolve once and cache; if the method gains native code later, the interpreter
                            // fallback below reports it and refreshes the cache.
                            void* r2r = __atomic_load_n(&R2RCode_{{cb.EntrySymbol}}, __ATOMIC_ACQUIRE);
                            if (r2r == (void*)(intptr_t)-1)
                            {
                                r2r = GetR2RNativeCodeForUnmanagedCallersOnly(MD_{{cb.EntrySymbol}});
                                __atomic_store_n(&R2RCode_{{cb.EntrySymbol}}, r2r, __ATOMIC_RELEASE);
                            }
                            if (r2r != nullptr)
                            {
                                {{r2rDispatch}}
                            }
                        """
                    : string.Empty;
                string exportFunction = cb.IsExport ?
                    $$"""


                    extern "C" {{returnCType}} {{cb.EntryPoint}}({{parametersDeclaration}})
                    {
                        {{(hasResult ? "return " : "")}}Call_{{cb.EntrySymbol}}({{arguments}});
                    }
                    """ : string.Empty;
                w.Write(
                    $$"""

                    static MethodDesc* MD_{{cb.EntrySymbol}} = nullptr;{{r2rStaticDecl}}
                    static {{
                    returnCType}} Call_{{cb.EntrySymbol}}({{parametersDeclaration}})
                    {
                        // Lazy lookup of MethodDesc for the function export scenario.
                        if (!MD_{{cb.EntrySymbol}})
                        {
                            LookupUnmanagedCallersOnlyMethodByName("{{cb.TypeFullName}}, {{cb.AssemblyName}}", "{{cb.MethodName}}", &MD_{{cb.EntrySymbol}});
                        }{{r2rSection}}{{argsDeclaration}}{{
                        (hasResult ? $"{w.NewLine}    {returnCType} result;" : "")}}
                        void* nativeCode = ExecuteInterpretedMethodFromUnmanaged(MD_{{cb.EntrySymbol}}, {{argsArgs}}, {{retArg}}, (PCODE)&Call_{{cb.EntrySymbol}});
                        if (nativeCode != nullptr)
                        {{{nativeCacheUpdate}}
                            {{NativeDispatch("nativeCode")}}
                        }{{
                        (hasResult ? $"{w.NewLine}    return result;" : "")}}
                    }{{exportFunction}}

                    """);
            }

            w.Write(
                $$"""

                const ReverseThunkMapEntry g_ReverseThunks[] =
                {
                {{string.Join($",{w.NewLine}", callbacks.Select(ThunkMapEntryLine))}}
                };

                const size_t g_ReverseThunksCount = sizeof(g_ReverseThunks) / sizeof(g_ReverseThunks[0]);

                """);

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

        private string CEntryPoint(PInvokeInfo pinvoke)
        {
            if (pinvoke.WasmLinkage)
            {
                // We mangle the name to avoid collisions with symbols in other modules
                string namespaceName = TypeNames.GetNamespace(pinvoke.Method.OwningType);
                return FixupSymbolName($"{namespaceName}#{pinvoke.Module}#{pinvoke.EntryPoint}");
            }

            return FixupSymbolName(pinvoke.EntryPoint);
        }

        /// <summary>The wasm type of the C declaration <see cref="GenPInvokeDecl"/> emits.</summary>
        private static WasmFuncType GetNativeFuncType(PInvokeInfo pinvoke)
        {
            MethodSignature signature = pinvoke.Method.Signature;
            TypeDesc returnType = signature.ReturnType;
            List<WasmValueType> parameters = [];
            foreach (TypeDesc parameter in ParameterTypes(signature))
                parameters.Add(CTypeToWasmType(MapType(parameter)));

            if (pinvoke.Method.IsInternalCall)
            {
                if (!signature.IsStatic)
                    parameters.Insert(0, WasmValueType.I32);
                parameters.Insert(0, WasmValueType.I32);
                parameters.Add(WasmValueType.I32);
            }

            if (IsPassedByReference(returnType))
            {
                returnType = pinvoke.Method.Context.GetWellKnownType(WellKnownType.Void);
                parameters.Insert(0, WasmValueType.I32);
            }

            string returnCType = MapType(returnType);
            return new WasmFuncType(new WasmResultType(parameters.ToArray()),
                new WasmResultType(returnCType == "void" ? [] : [CTypeToWasmType(returnCType)]));
        }

        /// <summary>The wasm value type a C type that <see cref="MapType"/> produces lowers to.</summary>
        internal static WasmValueType CTypeToWasmType(string cType) => cType switch
        {
            "double" => WasmValueType.F64,
            "float" => WasmValueType.F32,
            "int64_t" or "uint64_t" => WasmValueType.I64,
            _ => WasmValueType.I32,
        };

        private string GenPInvokeDecl(PInvokeInfo pinvoke, string symbolName = null)
        {
            MethodSignature signature = pinvoke.Method.Signature;
            TypeDesc returnType = signature.ReturnType;
            List<string> parameterTypes = [];
            foreach (TypeDesc parameter in ParameterTypes(signature))
                parameterTypes.Add(MapType(parameter));

            if (pinvoke.Method.IsInternalCall)
            {
                if (!signature.IsStatic)
                    parameterTypes.Insert(0, "void *");
                parameterTypes.Insert(0, "uintptr_t");
                parameterTypes.Add("uintptr_t");
            }

            if (IsPassedByReference(returnType))
            {
                returnType = pinvoke.Method.Context.GetWellKnownType(WellKnownType.Void);
                parameterTypes.Insert(0, "void *");
            }

            string importAttributes = pinvoke.WasmLinkage
                ? $"__attribute__((import_module(\"{EscapeLiteral(pinvoke.Module)}\"),import_name(\"{EscapeLiteral(pinvoke.EntryPoint)}\"))) "
                : "";
            string externKeyword = pinvoke.WasmLinkage ? "extern " : "";

            string nativeSymbol = CEntryPoint(pinvoke);
            string symbolAlias = symbolName is null ? "" : $" __asm__(\"{EscapeLiteral(nativeSymbol)}\")";
            return $"    {importAttributes}{externKeyword}{MapType(returnType)} {symbolName ?? nativeSymbol} ({string.Join(", ", parameterTypes)}){symbolAlias};";
        }

        private string FixedSymbolName(PInvokeCallback cb)
        {
            string paramTypes = cb.Parameters.Length > 0
                ? string.Join("_", ParameterTypes(cb.Parameters).Select(TypeToNameType))
                : "Void";

            return FixupSymbolName($"{cb.EntryName}_{paramTypes}_Ret{TypeToNameType(cb.ReturnType)}");
        }

        private string ThunkMapEntryLine(PInvokeCallback cb)
            => $"    {{ {HashString(cb.Key)}, \"{EscapeLiteral(cb.Key)}\", {{ &MD_{FixedSymbolName(cb)}, (void*)&Call_{cb.EntrySymbol} }} }}";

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

        private static string EscapeLiteral(string input)
        {
            if (input is null)
                return string.Empty;

            var sb = new StringBuilder();
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];

                sb.Append(c switch
                {
                    '\\' => "\\\\",
                    '\"' => "\\\"",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    // take special care with surrogate pairs to avoid
                    // potential decoding issues in generated C literals
                    _ when char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1])
                        => $"\\U{char.ConvertToUtf32(c, input[++i]):X8}",
                    _ when char.IsControl(c) || c > 127
                        => $"\\u{(int)c:X4}",
                    _ => c.ToString()
                });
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
