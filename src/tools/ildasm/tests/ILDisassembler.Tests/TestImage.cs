// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

/// <summary>
/// Builds a small metadata image with the System.Reflection.Metadata emit APIs. The image starts with a module, an
/// assembly named "test" and the &lt;Module&gt; type; members are owned by the type defined most recently before them.
/// </summary>
internal sealed class TestImage
{
    private static readonly Guid s_mvid = new("a1b2c3d4-e5f6-4789-abcd-ef0123456789");
    private static readonly BlobContentId s_contentId = new(new Guid("11223344-5566-7788-99aa-bbccddeeff00"), 0x12345678);

    private readonly Dictionary<(string Namespace, string Name), TypeReferenceHandle> _coreTypes = new();
    private AssemblyReferenceHandle _coreLibrary;

    public TestImage(string name = "test", bool addAssembly = true, string? moduleName = null)
    {
        Metadata.AddModule(0, Metadata.GetOrAddString(moduleName ?? name + ".dll"), Metadata.GetOrAddGuid(s_mvid), default, default);
        if (addAssembly)
        {
            Assembly = Metadata.AddAssembly(Metadata.GetOrAddString(name), new Version(0, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.Sha1);
        }

        Bodies = new MethodBodyStreamEncoder(IL);
        AddType("", "<Module>", 0);
    }

    public MetadataBuilder Metadata { get; } = new();

    public BlobBuilder IL { get; } = new();

    public BlobBuilder MappedFieldData { get; } = new();

    public BlobBuilder ManagedResources { get; } = new();

    public MethodBodyStreamEncoder Bodies { get; }

    public AssemblyDefinitionHandle Assembly { get; }

    /// <summary>The System.Runtime assembly reference, added the first time it is used.</summary>
    public AssemblyReferenceHandle CoreLibrary
    {
        get
        {
            if (_coreLibrary.IsNil)
            {
                _coreLibrary = Metadata.AddAssemblyReference(Metadata.GetOrAddString("System.Runtime"), new Version(10, 0, 0, 0), default,
                    Blob(0xB0, 0x3F, 0x5F, 0x7F, 0x11, 0xD5, 0x0A, 0x3A), 0, default);
            }

            return _coreLibrary;
        }
    }

    public StringHandle String(string value) => Metadata.GetOrAddString(value);

    public BlobHandle Blob(BlobBuilder value) => Metadata.GetOrAddBlob(value);

    public BlobHandle Blob(params byte[] value) => Metadata.GetOrAddBlob(value);

    public static BlobBuilder Signature(Action<BlobEncoder> encode)
    {
        var blob = new BlobBuilder();
        encode(new BlobEncoder(blob));
        return blob;
    }

    public static BlobBuilder VoidMethodSignature(bool isInstanceMethod = false) =>
        Signature(e => e.MethodSignature(isInstanceMethod: isInstanceMethod).Parameters(0, r => r.Void(), p => { }));

    public static BlobBuilder FieldSignature(Action<SignatureTypeEncoder> type) => Signature(e => type(e.Field().Type()));

    /// <summary>Gets a reference to a type in System.Runtime, adding it the first time it is used.</summary>
    public TypeReferenceHandle CoreType(string ns, string name)
    {
        if (!_coreTypes.TryGetValue((ns, name), out TypeReferenceHandle handle))
        {
            handle = Metadata.AddTypeReference(CoreLibrary, String(ns), String(name));
            _coreTypes.Add((ns, name), handle);
        }

        return handle;
    }

    public TypeReferenceHandle ObjectType => CoreType("System", "Object");

    public TypeReferenceHandle ValueType => CoreType("System", "ValueType");

    public TypeDefinitionHandle AddType(string ns, string name, TypeAttributes attributes, EntityHandle baseType = default) =>
        Metadata.AddTypeDefinition(attributes, String(ns), String(name), baseType,
            MetadataTokens.FieldDefinitionHandle(Metadata.GetRowCount(TableIndex.Field) + 1),
            MetadataTokens.MethodDefinitionHandle(Metadata.GetRowCount(TableIndex.MethodDef) + 1));

    public FieldDefinitionHandle AddField(string name, FieldAttributes attributes, Action<SignatureTypeEncoder> type) =>
        Metadata.AddFieldDefinition(attributes, String(name), Blob(FieldSignature(type)));

    /// <summary>Adds a method whose parameter rows are the ones added after it.</summary>
    public MethodDefinitionHandle AddMethod(string name, MethodAttributes attributes, BlobBuilder signature, int bodyOffset = -1,
        MethodImplAttributes implementation = MethodImplAttributes.IL) =>
        Metadata.AddMethodDefinition(attributes, implementation, String(name), Blob(signature), bodyOffset,
            MetadataTokens.ParameterHandle(Metadata.GetRowCount(TableIndex.Param) + 1));

    /// <summary>Adds a method with an IL body.</summary>
    public MethodDefinitionHandle AddMethod(string name, MethodAttributes attributes, BlobBuilder signature, Action<InstructionEncoder> emit,
        int maxStack = 8, StandaloneSignatureHandle localVariables = default, ControlFlowBuilder? controlFlow = null,
        MethodBodyAttributes bodyAttributes = MethodBodyAttributes.InitLocals) =>
        AddMethod(name, attributes, signature, AddBody(emit, maxStack, localVariables, controlFlow, bodyAttributes));

    public int AddBody(Action<InstructionEncoder> emit, int maxStack = 8, StandaloneSignatureHandle localVariables = default,
        ControlFlowBuilder? controlFlow = null, MethodBodyAttributes bodyAttributes = MethodBodyAttributes.InitLocals)
    {
        var encoder = new InstructionEncoder(new BlobBuilder(), controlFlow);
        emit(encoder);
        return Bodies.AddMethodBody(encoder, maxStack, localVariables, bodyAttributes);
    }

    /// <summary>Adds "static void Main()" that only returns, to have a method to put instructions in.</summary>
    public MethodDefinitionHandle AddStaticMethod(string name, Action<InstructionEncoder> emit, StandaloneSignatureHandle localVariables = default,
        ControlFlowBuilder? controlFlow = null) =>
        AddMethod(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, VoidMethodSignature(), emit,
            localVariables: localVariables, controlFlow: controlFlow);

    public MemberReferenceHandle AddMemberReference(EntityHandle parent, string name, BlobBuilder signature) =>
        Metadata.AddMemberReference(parent, String(name), Blob(signature));

    /// <summary>Adds a custom attribute whose constructor takes no arguments.</summary>
    public CustomAttributeHandle AddAttribute(EntityHandle parent, MemberReferenceHandle constructor) =>
        Metadata.AddCustomAttribute(parent, constructor, Blob(0x01, 0x00, 0x00, 0x00));

    public MemberReferenceHandle AttributeConstructor(string ns, string name, Action<ParametersEncoder>? parameters = null, int parameterCount = 0) =>
        AddMemberReference(CoreType(ns, name), ".ctor",
            Signature(e => e.MethodSignature(isInstanceMethod: true).Parameters(parameterCount, r => r.Void(), p => parameters?.Invoke(p))));

    public byte[] Build(MethodDefinitionHandle entryPoint = default, CorFlags flags = CorFlags.ILOnly, PEHeaderBuilder? header = null,
        ResourceSectionBuilder? nativeResources = null, DebugDirectoryBuilder? debugDirectory = null)
    {
        var builder = new ManagedPEBuilder(header ?? new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll),
            new MetadataRootBuilder(Metadata), IL,
            mappedFieldData: MappedFieldData.Count == 0 ? null : MappedFieldData,
            managedResources: ManagedResources.Count == 0 ? null : ManagedResources,
            nativeResources: nativeResources, debugDirectoryBuilder: debugDirectory, entryPoint: entryPoint, flags: flags,
            deterministicIdProvider: _ => s_contentId);
        var image = new BlobBuilder();
        builder.Serialize(image);
        return image.ToArray();
    }
}

internal static class Disassembly
{
    public static (bool Success, string Output, string Errors) Run(byte[] image, Options? options = null)
    {
        options ??= new Options();
        options.NewLine = "\n";
        using var output = new StringWriter();
        using var errors = new StringWriter();
        using var disassembler = new Disassembler(new MemoryStream(image, writable: false), options);
        bool success = disassembler.Disassemble(output, errors);
        return (success, output.ToString(), errors.ToString());
    }

    private static string Normalize(string expected) => expected.ReplaceLineEndings("\n").Replace("{VERSION}", Dasm.ProductVersion);

    /// <summary>Disassembles the image, which must succeed without errors, and checks the whole output.</summary>
    public static void Verify(string expected, byte[] image, Options? options = null)
    {
        var (success, output, errors) = Run(image, options);
        Assert.Equal("", errors);
        Assert.True(success);
        Assert.Equal(Normalize(expected), output);
    }

    /// <summary>Disassembles the image and checks the whole output, the errors and whether disassembly reported success.</summary>
    public static void VerifyErrors(string expected, string expectedErrors, byte[] image, bool succeeds, Options? options = null)
    {
        var (success, output, errors) = Run(image, options);
        Assert.Equal(succeeds, success);
        Assert.Equal(expectedErrors.ReplaceLineEndings(Environment.NewLine), errors);
        Assert.Equal(Normalize(expected), output);
    }
}
