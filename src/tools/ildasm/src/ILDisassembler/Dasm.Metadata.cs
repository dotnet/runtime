// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Metadata access helpers.
/// </summary>
internal sealed partial class Dasm
{
    /// <summary>The token of a handle, as printed in comments and compared with tokens read from the image; 0 for any nil handle.</summary>
    private static int Token(EntityHandle h) => h.IsNil ? 0 : MetadataTokens.GetToken(h);

    private static int Token(Handle h) => h.IsNil ? 0 : MetadataTokens.GetToken(h);

    /// <summary>Whether the handle refers to an existing row.</summary>
    internal bool IsValid(EntityHandle h)
        => !h.IsNil && MetadataTokens.TryGetTableIndex(h.Kind, out TableIndex table) && MetadataTokens.GetRowNumber(h) <= _md.GetTableRowCount(table);

    internal bool IsValid(UserStringHandle h) => MetadataTokens.GetHeapOffset(h) < _md.GetHeapSize(HeapIndex.UserString);

    /// <summary>
    /// A token read from the image (IL, signatures, the CLR header, vtable fixups, exports) as a handle, if it refers to
    /// an existing row. Tokens that do not are only printed.
    /// </summary>
    private bool TryGetHandle(int token, out EntityHandle h)
    {
        bool valid = TryGetHandle(token, out Handle handle) && handle.Kind != HandleKind.UserString;
        h = valid ? (EntityHandle)handle : default;
        return valid;
    }

    /// <summary>Like <see cref="TryGetHandle(int, out EntityHandle)"/>, accepting user strings too (ldstr).</summary>
    private bool TryGetHandle(int token, out Handle h)
    {
        // The high bit of a handle marks a virtual one, which no image token refers to; MetadataTokens.Handle rejects
        // the heap token types.
        if (token >= 0)
        {
            try
            {
                h = MetadataTokens.Handle(token);
                return h.Kind == HandleKind.UserString ? IsValid((UserStringHandle)h) : IsValid((EntityHandle)h);
            }
            catch (ArgumentException)
            {
            }
        }

        h = default;
        return false;
    }

    internal int RowCount(TableIndex t) => _md.GetTableRowCount(t);

    /// <summary>The global &lt;Module&gt; type: the first TypeDef row. COMPAT: its members are printed without their class.</summary>
    private static readonly TypeDefinitionHandle s_moduleType = MetadataTokens.TypeDefinitionHandle(1);

    internal byte[] Blob(BlobHandle h) => h.IsNil ? Array.Empty<byte>() : _md.GetBlobBytes(h);

    internal string Str(StringHandle h) => h.IsNil ? "" : _md.GetString(h);

    internal (string Name, string Namespace) GetNameOfTypeDef(TypeDefinitionHandle h)
    {
        TypeDefinition td = _md.GetTypeDefinition(h);
        return (Str(td.Name), Str(td.Namespace));
    }

    private (string Name, string Namespace) GetNameOfTypeRef(TypeReferenceHandle h)
    {
        TypeReference tr = _md.GetTypeReference(h);
        return (Str(tr.Name), Str(tr.Namespace));
    }

    /// <summary>The name of a TypeDef or TypeRef; empty for anything else.</summary>
    internal (string Name, string Namespace) GetNameOfType(EntityHandle h) => h.Kind switch
    {
        HandleKind.TypeDefinition => GetNameOfTypeDef((TypeDefinitionHandle)h),
        HandleKind.TypeReference => GetNameOfTypeRef((TypeReferenceHandle)h),
        _ => ("", ""),
    };

    private bool FindTypeDefByName(string ns, string name, out TypeDefinitionHandle found)
    {
        foreach (TypeDefinitionHandle h in _md.TypeDefinitions)
        {
            TypeDefinition td = _md.GetTypeDefinition(h);
            if (td.GetDeclaringType().IsNil && _md.StringComparer.Equals(td.Name, name) && _md.StringComparer.Equals(td.Namespace, ns))
            {
                found = h;
                return true;
            }
        }

        found = default;
        return false;
    }

    /// <summary>The signature of a MethodDef or MemberRef, or null for anything else.</summary>
    internal byte[]? GetMethodSig(EntityHandle h) => h.Kind switch
    {
        HandleKind.MethodDefinition => Blob(_md.GetMethodDefinition((MethodDefinitionHandle)h).Signature),
        HandleKind.MemberReference => Blob(_md.GetMemberReference((MemberReferenceHandle)h).Signature),
        _ => null,
    };

    /// <summary>A nil handle of any table as the nil token (0), which prints as [*] where a type is expected.</summary>
    private static EntityHandle NilAsDefault(EntityHandle h) => h.IsNil ? default : h;

    /// <summary>The parent of a member; a nil MemberRef parent stays a (nil) TypeRef, unlike the other nil parents.</summary>
    private EntityHandle GetParent(EntityHandle h)
    {
        if (h.IsNil)
        {
            return default;
        }

        switch (h.Kind)
        {
            case HandleKind.MethodDefinition:
                return NilAsDefault(_md.GetMethodDefinition((MethodDefinitionHandle)h).GetDeclaringType());
            case HandleKind.FieldDefinition:
                return NilAsDefault(_md.GetFieldDefinition((FieldDefinitionHandle)h).GetDeclaringType());
            case HandleKind.MemberReference:
            {
                EntityHandle parent = _md.GetMemberReference((MemberReferenceHandle)h).Parent;
                return parent.IsNil ? default(TypeReferenceHandle) : parent;
            }

            case HandleKind.MethodSpecification:
                return NilAsDefault(_md.GetMethodSpecification((MethodSpecificationHandle)h).Method);

            case HandleKind.Parameter:
                foreach (MethodDefinitionHandle mh in _md.MethodDefinitions)
                {
                    foreach (ParameterHandle ph in _md.GetMethodDefinition(mh).GetParameters())
                    {
                        if (ph == (ParameterHandle)h)
                        {
                            return mh;
                        }
                    }
                }

                return default;
            default:
                return default;
        }
    }

    private bool IsDup(EntityHandle h) => _dups.Contains(h);

    /// <summary>
    /// MAKE_NAME_IF_NONE: unnamed and duplicate items get synthetic names, from the table and the row number. This table
    /// defines the prefixes for duplicates in specific tables, indexed by <see cref="TableIndex"/>.
    /// </summary>
    private static readonly string[] s_stdNamePrefix =
    [
        "MO",  // Module
        "TR",  // TypeRef
        "TD",  // TypeDef
        "",    // FieldPtr
        "FD",  // Field
        "",    // MethodPtr
        "MD",  // MethodDef
        "",    // ParamPtr
        "PA",  // Param
        "II",  // InterfaceImpl
        "MR",  // MemberRef
        "",    // Constant
        "CA",  // CustomAttribute
        "",    // FieldMarshal
        "PE",  // DeclSecurity
        "",    // ClassLayout
        "",    // FieldLayout
        "SG",  // StandAloneSig
        "",    // EventMap
        "",    // EventPtr
        "EV",  // Event
        "",    // PropertyMap
        "",    // PropertyPtr
        "PR",  // Property
        "",    // MethodSemantics
        "",    // MethodImpl
        "MOR", // ModuleRef
        "TS",  // TypeSpec
        "",    // ImplMap
        "",    // FieldRva
        "",    // EncLog
        "",    // EncMap
        "AS",  // Assembly
        "",    // AssemblyProcessor
        "",    // AssemblyOS
        "AR",  // AssemblyRef
        "",    // AssemblyRefProcessor
        "",    // AssemblyRefOS
        "FL",  // File
        "ET",  // ExportedType
        "MAR", // ManifestResource
    ];

    internal string MakeNameIfNone(string? name, EntityHandle h)
    {
        if (string.IsNullOrEmpty(name) || IsDup(h))
        {
            int table = (int)h.Kind;
            string prefix = table < s_stdNamePrefix.Length ? s_stdNamePrefix[table] : "";
            return $"${prefix}${MetadataTokens.GetRowNumber(h):X}";
        }

        return name;
    }

    /// <summary>
    /// The generic parameters of each owner. default(...HandleCollection) values are not safe to enumerate, hence the
    /// arrays. The owner map is built from every row because TypeDefinition/MethodDefinition.GetGenericParameters()
    /// truncate the count of more than 65535 parameters and need a sorted table.
    /// </summary>
    private Dictionary<EntityHandle, List<GenericParameterHandle>>? _genericParamsByOwner;

    private ImmutableArray<GenericParameterHandle> GetGenericParams(EntityHandle owner)
    {
        if (_genericParamsByOwner is null)
        {
            _genericParamsByOwner = new Dictionary<EntityHandle, List<GenericParameterHandle>>();
            int n = RowCount(TableIndex.GenericParam);
            for (int i = 1; i <= n; i++)
            {
                GenericParameterHandle h = MetadataTokens.GenericParameterHandle(i);
                EntityHandle o = _md.GetGenericParameter(h).Parent;
                if (!_genericParamsByOwner.TryGetValue(o, out List<GenericParameterHandle>? list))
                {
                    _genericParamsByOwner[o] = list = new List<GenericParameterHandle>();
                }

                list.Add(h);
            }
        }

        return _genericParamsByOwner.TryGetValue(owner, out List<GenericParameterHandle>? l)
            ? ImmutableArray.CreateRange(l)
            : ImmutableArray<GenericParameterHandle>.Empty;
    }

    private ImmutableArray<CustomAttributeHandle> GetCustomAttributes(EntityHandle owner)
    {
        if (!IsValid(owner))
        {
            return ImmutableArray<CustomAttributeHandle>.Empty;
        }

        return [.. _md.GetCustomAttributes(owner)];
    }

    private byte[]? GetMarshalBlob(EntityHandle h)
    {
        if (h.IsNil)
        {
            return null;
        }

        BlobHandle blob = h.Kind switch
        {
            HandleKind.FieldDefinition => _md.GetFieldDefinition((FieldDefinitionHandle)h).GetMarshallingDescriptor(),
            HandleKind.Parameter => _md.GetParameter((ParameterHandle)h).GetMarshallingDescriptor(),
            _ => default,
        };
        return blob.IsNil ? null : _md.GetBlobBytes(blob);
    }

    private ConstantHandle GetConstant(EntityHandle h) => h.Kind switch
    {
        HandleKind.FieldDefinition => _md.GetFieldDefinition((FieldDefinitionHandle)h).GetDefaultValue(),
        HandleKind.Parameter => _md.GetParameter((ParameterHandle)h).GetDefaultValue(),
        HandleKind.PropertyDefinition => _md.GetPropertyDefinition((PropertyDefinitionHandle)h).GetDefaultValue(),
        _ => default,
    };

    private ImmutableArray<DeclarativeSecurityAttributeHandle> GetDeclSecurity(EntityHandle owner)
    {
        if (!IsValid(owner))
        {
            return ImmutableArray<DeclarativeSecurityAttributeHandle>.Empty;
        }

        return owner.Kind switch
        {
            HandleKind.TypeDefinition => [.. _md.GetTypeDefinition((TypeDefinitionHandle)owner).GetDeclarativeSecurityAttributes()],
            HandleKind.MethodDefinition => [.. _md.GetMethodDefinition((MethodDefinitionHandle)owner).GetDeclarativeSecurityAttributes()],
            HandleKind.AssemblyDefinition => [.. _md.GetAssemblyDefinition().GetDeclarativeSecurityAttributes()],
            _ => ImmutableArray<DeclarativeSecurityAttributeHandle>.Empty,
        };
    }

    private (MethodImportAttributes Flags, string Name, ModuleReferenceHandle ModuleRef)? GetPinvokeMap(EntityHandle h)
    {
        if (h.Kind != HandleKind.MethodDefinition)
        {
            return GetFieldPinvokeMap((FieldDefinitionHandle)h);
        }

        MethodImport mi = _md.GetMethodDefinition((MethodDefinitionHandle)h).GetImport();
        if (mi.Module.IsNil && mi.Name.IsNil && mi.Attributes == 0)
        {
            return null;
        }

        return (mi.Attributes, Str(mi.Name), mi.Module);
    }

    /// <summary>The first ImplMap row of each field.</summary>
    private Dictionary<FieldDefinitionHandle, ImplMapRow>? _fieldImplMaps;

    /// <summary>
    /// The ImplMap row of a field. SRM exposes the ImplMap row of methods only (MethodDefinition.GetImport()).
    /// </summary>
    private (MethodImportAttributes Flags, string Name, ModuleReferenceHandle ModuleRef)? GetFieldPinvokeMap(FieldDefinitionHandle field)
    {
        if (_fieldImplMaps is null)
        {
            _fieldImplMaps = new Dictionary<FieldDefinitionHandle, ImplMapRow>();
            foreach (ImplMapRow row in _md.GetImplMapRows())
            {
                if (row.MemberForwarded.Kind == HandleKind.FieldDefinition)
                {
                    _fieldImplMaps.TryAdd((FieldDefinitionHandle)row.MemberForwarded, row);
                }
            }
        }

        if (field.IsNil || !_fieldImplMaps.TryGetValue(field, out ImplMapRow map))
        {
            return null;
        }

        return (map.Flags, _md.GetString(map.ImportName), map.ImportScope);
    }

    /// <summary>The types that have a ClassLayout row.</summary>
    private HashSet<TypeDefinitionHandle>? _classLayoutParents;

    /// <summary>
    /// Whether the type has a ClassLayout row: TypeDefinition.GetLayout() returns the same (default) layout for a row
    /// with zero packing and size and for no row, which print differently (.pack 0 .size 0, or nothing).
    /// </summary>
    private bool HasClassLayoutRow(TypeDefinitionHandle cl)
    {
        if (_classLayoutParents is null)
        {
            _classLayoutParents = new HashSet<TypeDefinitionHandle>();
            foreach (ClassLayoutRow row in _md.GetClassLayoutRows())
            {
                _classLayoutParents.Add(row.Parent);
            }
        }

        return !cl.IsNil && _classLayoutParents.Contains(cl);
    }

    /// <summary>The MethodSemantics rows of each event and property, in table order.</summary>
    private Dictionary<EntityHandle, List<(MethodDefinitionHandle Method, MethodSemanticsAttributes Semantics)>>? _associates;

    /// <summary>
    /// The accessors of an event or property in table order: the output has every MethodSemantics row, which
    /// EventDefinition/PropertyDefinition.GetAccessors() do not give.
    /// </summary>
    private List<(MethodDefinitionHandle Method, MethodSemanticsAttributes Semantics)> GetAssociates(EntityHandle association)
    {
        if (_associates is null)
        {
            _associates = new Dictionary<EntityHandle, List<(MethodDefinitionHandle, MethodSemanticsAttributes)>>();
            foreach (MethodSemanticsRow row in _md.GetMethodSemanticsRows())
            {
                if (row.Association.IsNil)
                {
                    continue;
                }

                if (!_associates.TryGetValue(row.Association, out List<(MethodDefinitionHandle, MethodSemanticsAttributes)>? list))
                {
                    _associates[row.Association] = list = new List<(MethodDefinitionHandle, MethodSemanticsAttributes)>();
                }

                list.Add((row.Method, row.Semantics));
            }
        }

        return _associates.TryGetValue(association, out List<(MethodDefinitionHandle, MethodSemanticsAttributes)>? l)
            ? l
            : new List<(MethodDefinitionHandle, MethodSemanticsAttributes)>();
    }
}
