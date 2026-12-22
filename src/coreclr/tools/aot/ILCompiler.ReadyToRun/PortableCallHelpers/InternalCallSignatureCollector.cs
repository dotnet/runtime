// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;

using ILCompiler.DependencyAnalysis.Wasm;
using Internal.JitInterface;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// Reports a condition that should fail the build, with a message that is complete on its own.
    /// </summary>
    internal sealed class LogAsErrorException(string message) : Exception(message);

    /// <summary>
    /// Emits generator diagnostics in the canonical MSBuild format, so that a build driving
    /// crossgen2 through Exec still reports them with their codes.
    /// </summary>
    internal sealed class InteropLogger(Logger logger)
    {
        private readonly HashSet<string> _reportedInfo = [];

        public void Warning(string code, string message)
            => logger.LogMessage($"crossgen2 : warning {code}: {message}");

        /// <summary>
        /// Reports an informational diagnostic once per distinct message, so that a type used by
        /// many signatures does not produce the same line repeatedly.
        /// </summary>
        public void InfoHigh(string code, string message)
        {
            if (_reportedInfo.Add($"{code}:{message}"))
                logger.LogMessage($"crossgen2 : message {code}: {message}");
        }

        public void Verbose(string message)
        {
            if (logger.IsVerbose)
                logger.LogMessage(message);
        }
    }

    /// <summary>
    /// Scans assemblies for methods marked with <c>MethodImplAttributes.InternalCall</c> and
    /// collects the portable entry point signatures the interpreter calls them through.
    /// </summary>
    internal sealed class InternalCallSignatureCollector(InteropLogger log)
    {
        private readonly Dictionary<string, WasmSignature> _signatures = [];
        private readonly List<PInvokeInfo> _entrypoints = [];

        /// <summary>The lowered managed signatures, keyed by their signature string.</summary>
        public IReadOnlyDictionary<string, WasmSignature> Signatures => _signatures;
        public IReadOnlyList<PInvokeInfo> Entrypoints => _entrypoints;

        public void ScanType(EcmaType type)
        {
            foreach (MethodDesc method in type.GetMethods())
            {
                if (!method.IsInternalCall)
                    continue;

                if (HasStaticEntrypoint(type, method))
                {
                    string name = $"{type.Name.ToString()}_{method.Name.ToString()}";
                    foreach (char character in name)
                    {
                        if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                            throw new LogAsErrorException($"InternalCall '{method}' has an unsupported native entrypoint name '{name}'.");
                    }
                    _entrypoints.Add(new PInvokeInfo(name, "QCall", (EcmaMethod)method, wasmLinkage: false));
                }

                // String constructors run as static factories, so they are keyed on that lowered signature.
                bool isStringConstructor = method.IsConstructor && method.OwningType.IsWellKnownType(WellKnownType.String);

                // A generic has no single signature to generate a thunk from, so the interpreter
                // would find none at call time - and a release build does not even assert on the
                // miss, it takes the null cookie. CoreLib declares no such method today.
                if (method.HasInstantiation || method.OwningType.HasInstantiation)
                {
                    throw new LogAsErrorException(
                        $"Generic InternalCall method '{type}::{method.Name.ToString()}' has no single signature to generate a thunk from.");
                }

                try
                {
                    // A managed signature: the lowering adds the 'T' for an instance method and the
                    // trailing 'p' for the portable entry point parameter.
                    WasmSignature signature = WasmLowering.GetSignature(
                        isStringConstructor ? WasmLowering.GetStringCtorActualSignature(method.Signature) : method.Signature,
                        WasmLowering.LoweringFlags.None);
                    if (_signatures.TryAdd(signature.SignatureString, signature))
                        log.Verbose($"Adding InternalCall signature {signature.SignatureString} for method '{type}.{method.Name.ToString()}'");
                }
                catch (Exception ex) when (ex is not LogAsErrorException)
                {
                    // Every non-generic InternalCall has a signature the lowering can describe, so a
                    // failure here is a bug in the generator rather than something the assembly did.
                    // Skipping it would silently drop a thunk and only fail once the interpreter tries
                    // to call the method.
                    throw new LogAsErrorException($"Could not get the signature for InternalCall method '{type}::{method.Name.ToString()}': {ex.Message}");
                }
            }

        }

        private static bool HasStaticEntrypoint(EcmaType type, MethodDesc method)
        {
            if (method.IsConstructor && type.IsDelegate)
                return false;
            if (type.IsWellKnownType(WellKnownType.String)
                && (method.IsConstructor || method.Name == "FastAllocateString"u8))
                return false;

            return !(type.Namespace == "System.Runtime.CompilerServices"u8
                && type.Name == "RuntimeHelpers"u8
                && method.Name == "NewobjHelperDummy"u8);
        }
    }
}
