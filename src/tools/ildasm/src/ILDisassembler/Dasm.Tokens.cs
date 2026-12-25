// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>Token pretty printing.</summary>
internal sealed partial class Dasm
{
    /// <summary>IsGenericInst: whether a TypeSpec is a (possibly decorated) generic instantiation.</summary>
    private bool IsGenericInst(EntityHandle h)
    {
        if (h.Kind != HandleKind.TypeSpecification || !IsValid(h))
        {
            return false;
        }

        byte[] sig = Blob(_md.GetTypeSpecification((TypeSpecificationHandle)h).Signature);
        foreach (byte b in sig)
        {
            switch ((SignatureTypeCode)b)
            {
                case SignatureTypeCode.Pointer:
                case SignatureTypeCode.SZArray:
                case SignatureTypeCode.Array:
                case SignatureTypeCode.ByReference:
                    continue;
                default:
                    return (SignatureTypeCode)b == SignatureTypeCode.GenericTypeInstance;
            }
        }

        return false;
    }

    private static bool IsPrivateScope(MethodAttributes a) => (a & MethodAttributes.MemberAccessMask) == MethodAttributes.PrivateScope;

    private static bool IsPrivateScope(FieldAttributes a) => (a & FieldAttributes.FieldAccessMask) == FieldAttributes.PrivateScope;

    /// <summary>The name of a privatescope member, which is made unique with its token.</summary>
    private static string PrivateScopeName(string name, EntityHandle h) => $"{name}$PST{Token(h):X8}";


    private static int ComputeIndent(string tail, string cur)
    {
        int pos = tail.IndexOf(cur, StringComparison.Ordinal);
        if (pos < 0)
        {
            pos = 0;
        }

        return Encoding.UTF8.GetByteCount(tail.AsSpan(0, pos)) + Encoding.UTF8.GetByteCount(cur) + 1;
    }

    private static int ByteOffsetToCharIndex(string s, int byteOffset)
    {
        int bytes = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (bytes >= byteOffset)
            {
                return i;
            }

            int cp = s[i];
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length)
            {
                bytes += 4;
                i++;
                continue;
            }

            bytes += cp < 0x80 ? 1 : cp < 0x800 ? 2 : 3;
        }

        return s.Length;
    }


    /// <summary>A user string (ldstr).</summary>
    private void PrettyPrintUserString(StringBuilder line, UserStringHandle h)
    {
        string s = _md.GetUserString(h);
        byte[] bytes = new byte[s.Length * 2];
        for (int i = 0; i < s.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2 * i), s[i]);
        }

        DumpUnicodeString(line, bytes);
        if (_options.ShowTokens)
        {
            line.Append(COMMENT($" /* {Token(h):X8} */"));
        }
    }

    /// <summary>Whether a MemberRef refers to a field (used to pick the 'field' or 'method' keyword).</summary>
    private bool IsFieldMemberRef(MemberReferenceHandle h)
    {
        BlobReader sig = _md.GetBlobReader(_md.GetMemberReference(h).Signature);
        return sig.Length > 0 && sig.ReadSignatureHeader().Kind == SignatureKind.Field;
    }
}
