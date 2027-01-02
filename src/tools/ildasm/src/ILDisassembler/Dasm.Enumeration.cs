// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// The enumeration of the classes, their nesting, method implementations and duplicate names.
/// </summary>
internal sealed partial class Dasm
{
    private void EnumClasses()
    {
        bool first = true;
        foreach (TypeDefinitionHandle h in _md.TypeDefinitions)
        {
            // COMPAT: skip the global <Module> type (the first row).
            if (!first)
            {
                _classList.Add(h);
            }

            first = false;
        }

        foreach (TypeDefinitionHandle cl in _classList)
        {
            if (_mode is DumpMode.Class or DumpMode.ClassMethod or DumpMode.ClassMethodSig)
            {
                bool tokens = _options.ShowTokens;
                _options.ShowTokens = false;
                try
                {
                    if (_signatureWriter.PrettyPrintClass(cl) == _classToDumpName)
                    {
                        _classToDump = cl;
                    }
                }
                finally
                {
                    _options.ShowTokens = tokens;
                }
            }

            TypeDefinition td = _md.GetTypeDefinition(cl);
            _classEnclosing.Add(td.GetDeclaringType());

            foreach (MethodImplementationHandle mih in td.GetMethodImplementations())
            {
                MethodImplementation mi = _md.GetMethodImplementation(mih);
                _methodImpls.Add(new MethodImplRecord
                {
                    Class = cl,
                    Body = mi.MethodBody,
                    Decl = mi.MethodDeclaration,
                    BodyParent = GetParent(mi.MethodBody),
                });
            }
        }

        // Nesting consistency: a class nested in itself or in a missing class is shown as a top level class.
        for (int i = 0; i < _classList.Count; i++)
        {
            TypeDefinitionHandle tkThis = _classList[i];
            TypeDefinitionHandle tkEncloser = _classEnclosing[i];
            TypeDefinitionHandle tkPrevLevel = tkThis;
            while (!tkEncloser.IsNil)
            {
                if (tkThis == tkEncloser)
                {
                    PrintError($"error : class {Token(tkThis):X8} is nested in itself");
                    _classEnclosing[i] = default;
                    break;
                }

                int j = _classList.IndexOf(tkEncloser);
                if (j < 0)
                {
                    PrintError($"error : class {Token(tkPrevLevel):X8} is nested in missing class {Token(tkEncloser):x8}");
                    _classEnclosing[i] = default;
                    break;
                }

                tkPrevLevel = tkEncloser;
                tkEncloser = _classEnclosing[j];
            }
        }

        if (_classList.Count == 0)
        {
            return;
        }

        // Duplicate classes.
        (string n0, string ns0) = GetNameOfTypeDef(_classList[0]);
        if (_classEnclosing[0].IsNil && n0 == "<Module>" && ns0.Length == 0)
        {
            _dups.Add(_classList[0]);
        }

        Dictionary<(TypeDefinitionHandle, string, string), int> seen = new();
        seen[(_classEnclosing[0], n0, ns0)] = 0;
        for (int i = 1; i < _classList.Count; i++)
        {
            (string n, string ns) = GetNameOfTypeDef(_classList[i]);
            if (!seen.TryAdd((_classEnclosing[i], n, ns), i))
            {
                _dups.Add(_classList[i]);
            }
        }

        // Duplicate fields and methods, including the global ones.
        for (int i = 0; i <= _classList.Count; i++)
        {
            TypeDefinition td = i == 0 ? GlobalType() : _md.GetTypeDefinition(_classList[i - 1]);
            if (i == 0 && RowCount(TableIndex.TypeDef) == 0)
            {
                continue;
            }

            HashSet<(string, ImmutableArray<byte>)> methods = new(s_nameAndSignatureComparer);
            foreach (MethodDefinitionHandle h in td.GetMethods())
            {
                MethodDefinition m = _md.GetMethodDefinition(h);
                if (!methods.Add((Str(m.Name), _md.GetBlobContent(m.Signature))))
                {
                    _dups.Add(h);
                }
            }

            HashSet<(string, ImmutableArray<byte>)> fields = new(s_nameAndSignatureComparer);
            foreach (FieldDefinitionHandle h in td.GetFields())
            {
                FieldDefinition f = _md.GetFieldDefinition(h);
                if (!fields.Add((Str(f.Name), _md.GetBlobContent(f.Signature))))
                {
                    _dups.Add(h);
                }
            }
        }
    }

    /// <summary>Members are duplicates when they have the same name and signature bytes.</summary>
    private static readonly IEqualityComparer<(string Name, ImmutableArray<byte> Signature)> s_nameAndSignatureComparer =
        new NameAndSignatureComparer();

    private sealed class NameAndSignatureComparer : IEqualityComparer<(string Name, ImmutableArray<byte> Signature)>
    {
        public bool Equals((string Name, ImmutableArray<byte> Signature) a, (string Name, ImmutableArray<byte> Signature) b) =>
            a.Name == b.Name && a.Signature.AsSpan().SequenceEqual(b.Signature.AsSpan());

        public int GetHashCode((string Name, ImmutableArray<byte> Signature) x) => HashCode.Combine(x.Name, x.Signature.Length);
    }
}
