// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

using Internal.JitInterface;
using Internal.TypeSystem;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// Shapes interpreter signatures into the <c>CallFunc_*</c> thunks that the CoreCLR interpreter
    /// uses to call native code on wasm.
    /// </summary>
    internal static class InterpToNativeSignatures
    {
        internal static List<string> Args(List<string> tokens)
            => tokens.Count > 1 ? tokens.GetRange(1, tokens.Count - 1) : [];

        internal static bool IsPortableEntryPointCall(List<string> tokens)
            => tokens.Count > 0 && tokens[^1] == "p";

        internal static void RemoveAsyncCallMarker(List<string> tokens)
        {
            int asyncMarkerIndex = tokens.IndexOf("a");
            if (asyncMarkerIndex >= 0)
                tokens.RemoveAt(asyncMarkerIndex);
        }

        internal static string CallFuncName(List<string> args, string result, bool isPortableEntryPointCall)
        {
            string paramTypes = args.Count > 0
                ? string.Join("_", args.Select(InteropSignature.TokenToNameType))
                : "Void";

            return $"CallFunc_{paramTypes}_Ret{result}{(isPortableEntryPointCall ? "_PE" : "")}";
        }
    }
}
