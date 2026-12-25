// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;

namespace Microsoft.Diagnostics.DataContractReader.Tests;

internal sealed class MockLoaderHeap : TypedView
{
    private const string FirstBlockFieldName = "FirstBlock";

    public static Layout<MockLoaderHeap> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("LoaderHeap", architecture)
            .AddPointerField(FirstBlockFieldName)
            .Build<MockLoaderHeap>();

    public ulong FirstBlock
    {
        get => ReadPointerField(FirstBlockFieldName);
        set => WritePointerField(FirstBlockFieldName, value);
    }
}

internal sealed class MockLoaderHeapBlock : TypedView
{
    private const string NextFieldName = "Next";
    private const string VirtualAddressFieldName = "VirtualAddress";
    private const string VirtualSizeFieldName = "VirtualSize";

    public static Layout<MockLoaderHeapBlock> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("LoaderHeapBlock", architecture)
            .AddPointerField(NextFieldName)
            .AddPointerField(VirtualAddressFieldName)
            .AddNUIntField(VirtualSizeFieldName)
            .Build<MockLoaderHeapBlock>();

    public ulong Next
    {
        get => ReadPointerField(NextFieldName);
        set => WritePointerField(NextFieldName, value);
    }

    public ulong VirtualAddress
    {
        get => ReadPointerField(VirtualAddressFieldName);
        set => WritePointerField(VirtualAddressFieldName, value);
    }

    public ulong VirtualSize
    {
        get => ReadPointerField(VirtualSizeFieldName);
        set => WritePointerField(VirtualSizeFieldName, value);
    }
}

internal sealed class MockLoaderModule : TypedView
{
    private const string AssemblyFieldName = "Assembly";
    private const string PEAssemblyFieldName = "PEAssembly";
    private const string BaseFieldName = "Base";
    private const string FlagsFieldName = "Flags";
    private const string LoaderAllocatorFieldName = "LoaderAllocator";
    private const string DynamicMetadataFieldName = "DynamicMetadata";
    private const string MetadataGenerationFieldName = "MetadataGeneration";
    private const string SimpleNameFieldName = "SimpleName";
    private const string PathFieldName = "Path";
    private const string FileNameFieldName = "FileName";
    private const string ReadyToRunInfoFieldName = "ReadyToRunInfo";
    private const string GrowableSymbolStreamFieldName = "GrowableSymbolStream";
    private const string AvailableTypeParamsFieldName = "AvailableTypeParams";
    private const string InstMethodHashTableFieldName = "InstMethodHashTable";
    private const string FieldDefToDescMapFieldName = "FieldDefToDescMap";
    private const string ManifestModuleReferencesMapFieldName = "ManifestModuleReferencesMap";
    private const string MemberRefToDescMapFieldName = "MemberRefToDescMap";
    private const string MethodDefToDescMapFieldName = "MethodDefToDescMap";
    private const string TypeDefToMethodTableMapFieldName = "TypeDefToMethodTableMap";
    private const string TypeRefToMethodTableMapFieldName = "TypeRefToMethodTableMap";
    private const string MethodDefToILCodeVersioningStateMapFieldName = "MethodDefToILCodeVersioningStateMap";
    private const string DynamicILBlobTableFieldName = "DynamicILBlobTable";

    public static Layout<MockLoaderModule> CreateLayout(MockTarget.Architecture architecture, bool includeCodeVersioning = true)
    {
        SequentialLayoutBuilder builder = new SequentialLayoutBuilder("Module", architecture)
            .AddPointerField(AssemblyFieldName)
            .AddPointerField(PEAssemblyFieldName)
            .AddPointerField(BaseFieldName)
            .AddUInt32Field(FlagsFieldName)
            .AddPointerField(LoaderAllocatorFieldName)
            .AddPointerField(DynamicMetadataFieldName)
            .AddUInt32Field(MetadataGenerationFieldName)
            .AddPointerField(SimpleNameFieldName)
            .AddPointerField(PathFieldName)
            .AddPointerField(FileNameFieldName)
            .AddPointerField(ReadyToRunInfoFieldName)
            .AddPointerField(GrowableSymbolStreamFieldName)
            .AddPointerField(AvailableTypeParamsFieldName)
            .AddPointerField(InstMethodHashTableFieldName)
            .AddPointerField(FieldDefToDescMapFieldName)
            .AddPointerField(ManifestModuleReferencesMapFieldName)
            .AddPointerField(MemberRefToDescMapFieldName)
            .AddPointerField(MethodDefToDescMapFieldName)
            .AddPointerField(TypeDefToMethodTableMapFieldName)
            .AddPointerField(TypeRefToMethodTableMapFieldName);

        // MethodDefToILCodeVersioningStateMap is only emitted when the target was built with
        // code versioning (FEATURE_CODE_VERSIONING). Builds where it is disabled (e.g. WASM)
        // omit it from the Module layout entirely.
        if (includeCodeVersioning)
        {
            builder = builder.AddPointerField(MethodDefToILCodeVersioningStateMapFieldName);
        }

        return builder
            .AddPointerField(DynamicILBlobTableFieldName)
            .Build<MockLoaderModule>();
    }

    public ulong Assembly
    {
        get => ReadPointerField(AssemblyFieldName);
        set => WritePointerField(AssemblyFieldName, value);
    }

    public ulong PEAssembly
    {
        get => ReadPointerField(PEAssemblyFieldName);
        set => WritePointerField(PEAssemblyFieldName, value);
    }

    public ulong SimpleName
    {
        get => ReadPointerField(SimpleNameFieldName);
        set => WritePointerField(SimpleNameFieldName, value);
    }

    public ulong Path
    {
        get => ReadPointerField(PathFieldName);
        set => WritePointerField(PathFieldName, value);
    }

    public ulong FileName
    {
        get => ReadPointerField(FileNameFieldName);
        set => WritePointerField(FileNameFieldName, value);
    }

    public uint Flags
    {
        get => ReadUInt32Field(FlagsFieldName);
        set => WriteUInt32Field(FlagsFieldName, value);
    }

    public ulong ReadyToRunInfo
    {
        get => ReadPointerField(ReadyToRunInfoFieldName);
        set => WritePointerField(ReadyToRunInfoFieldName, value);
    }

    public ulong GrowableSymbolStream
    {
        get => ReadPointerField(GrowableSymbolStreamFieldName);
        set => WritePointerField(GrowableSymbolStreamFieldName, value);
    }

    public ulong DynamicILBlobTable
    {
        get => ReadPointerField(DynamicILBlobTableFieldName);
        set => WritePointerField(DynamicILBlobTableFieldName, value);
    }

    public ulong AvailableTypeParams
    {
        get => ReadPointerField(AvailableTypeParamsFieldName);
        set => WritePointerField(AvailableTypeParamsFieldName, value);
    }

    public int MemberRefToDescMapOffset => Layout.GetField(MemberRefToDescMapFieldName).Offset;
}

internal sealed class MockModuleLookupMap : TypedView
{
    private const string TableDataFieldName = "TableData";
    private const string NextFieldName = "Next";
    private const string CountFieldName = "Count";
    private const string SupportedFlagsMaskFieldName = "SupportedFlagsMask";

    public static Layout<MockModuleLookupMap> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("ModuleLookupMap", architecture)
            .AddPointerField(TableDataFieldName)
            .AddPointerField(NextFieldName)
            .AddUInt32Field(CountFieldName)
            .AddNUIntField(SupportedFlagsMaskFieldName)
            .Build<MockModuleLookupMap>();

    public ulong TableData
    {
        get => ReadPointerField(TableDataFieldName);
        set => WritePointerField(TableDataFieldName, value);
    }

    public ulong Next
    {
        get => ReadPointerField(NextFieldName);
        set => WritePointerField(NextFieldName, value);
    }

    public uint Count
    {
        get => ReadUInt32Field(CountFieldName);
        set => WriteUInt32Field(CountFieldName, value);
    }

    public ulong SupportedFlagsMask
    {
        get => ReadPointerField(SupportedFlagsMaskFieldName);
        set => WritePointerField(SupportedFlagsMaskFieldName, value);
    }
}

internal sealed class MockLoaderAssembly : TypedView
{
    private const string ModuleFieldName = "Module";
    private const string IsCollectibleFieldName = "IsCollectible";
    private const string IsDynamicFieldName = "IsDynamic";
    private const string ErrorFieldName = "Error";
    private const string NotifyFlagsFieldName = "NotifyFlags";
    private const string IsLoadedFieldName = "IsLoaded";

    public static Layout<MockLoaderAssembly> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("Assembly", architecture)
            .AddPointerField(ModuleFieldName)
            .AddField(IsCollectibleFieldName, sizeof(byte))
            .AddField(IsDynamicFieldName, sizeof(byte))
            .AddPointerField(ErrorFieldName)
            .AddUInt32Field(NotifyFlagsFieldName)
            .AddField(IsLoadedFieldName, sizeof(byte))
            .Build<MockLoaderAssembly>();

    public ulong Module
    {
        get => ReadPointerField(ModuleFieldName);
        set => WritePointerField(ModuleFieldName, value);
    }

    public bool IsCollectible
    {
        get => ReadByteField(IsCollectibleFieldName) != 0;
        set => WriteByteField(IsCollectibleFieldName, value ? (byte)1 : (byte)0);
    }

    public uint NotifyFlags
    {
        get => ReadUInt32Field(NotifyFlagsFieldName);
        set => WriteUInt32Field(NotifyFlagsFieldName, value);
    }

    public bool IsLoaded
    {
        get => ReadByteField(IsLoadedFieldName) != 0;
        set => WriteByteField(IsLoadedFieldName, value ? (byte)1 : (byte)0);
    }
}

internal sealed class MockEEConfig : TypedView
{
    private const string ModifiableAssembliesFieldName = "ModifiableAssemblies";

    public static Layout<MockEEConfig> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("EEConfig", architecture)
            .AddUInt32Field(ModifiableAssembliesFieldName)
            .Build<MockEEConfig>();

    public uint ModifiableAssemblies
    {
        get => ReadUInt32Field(ModifiableAssembliesFieldName);
        set => WriteUInt32Field(ModifiableAssembliesFieldName, value);
    }
}

internal sealed class MockCGrowableSymbolStream : TypedView
{
    private const string BufferFieldName = "Buffer";
    private const string SizeFieldName = "Size";

    public static Layout<MockCGrowableSymbolStream> CreateLayout(MockTarget.Architecture architecture)
        => new SequentialLayoutBuilder("CGrowableSymbolStream", architecture)
            .AddPointerField(BufferFieldName)
            .AddUInt32Field(SizeFieldName)
            .Build<MockCGrowableSymbolStream>();

    public ulong Buffer
    {
        get => ReadPointerField(BufferFieldName);
        set => WritePointerField(BufferFieldName, value);
    }

    public uint Size
    {
        get => ReadUInt32Field(SizeFieldName);
        set => WriteUInt32Field(SizeFieldName, value);
    }
}

internal sealed class MockLoaderBuilder
{
    private const ulong DefaultAllocationRangeStart = 0x0001_0000;
    private const ulong DefaultAllocationRangeEnd = 0x0002_0000;

    internal MockMemorySpace.Builder Builder { get; }
    internal Layout<MockLoaderModule> ModuleLayout { get; }
    internal Layout<MockLoaderAssembly> AssemblyLayout { get; }
    internal Layout<MockEEConfig> EEConfigLayout { get; }
    internal Layout<MockLoaderHeap> LoaderHeapLayout { get; }
    internal Layout<MockLoaderHeapBlock> LoaderHeapBlockLayout { get; }
    internal Layout<MockCGrowableSymbolStream> CGrowableSymbolStreamLayout { get; }
    internal Layout<MockModuleLookupMap> ModuleLookupMapLayout { get; }
    internal Layout DynamicILBlobTableLayout { get; }
    internal Layout EETypeHashTableLayout { get; }
    internal Layout AppDomainLayout { get; }
    internal Layout ArrayListBaseLayout { get; }
    internal Layout ArrayListBlockLayout { get; }

    private readonly MockMemorySpace.BumpAllocator _allocator;
    private readonly Layout _dynamicILBlobTableHeaderLayout;
    private readonly Dictionary<ulong, MockLoaderAssembly> _assemblies = new();

    public MockLoaderBuilder(MockMemorySpace.Builder builder)
        : this(builder, (DefaultAllocationRangeStart, DefaultAllocationRangeEnd))
    {
    }

    public MockLoaderBuilder(MockMemorySpace.Builder builder, (ulong Start, ulong End) allocationRange, bool includeCodeVersioning = true)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Builder = builder;
        _allocator = Builder.CreateAllocator(allocationRange.Start, allocationRange.End);

        ModuleLayout = MockLoaderModule.CreateLayout(builder.TargetTestHelpers.Arch, includeCodeVersioning);
        AssemblyLayout = MockLoaderAssembly.CreateLayout(builder.TargetTestHelpers.Arch);
        EEConfigLayout = MockEEConfig.CreateLayout(builder.TargetTestHelpers.Arch);
        LoaderHeapLayout = MockLoaderHeap.CreateLayout(builder.TargetTestHelpers.Arch);
        LoaderHeapBlockLayout = MockLoaderHeapBlock.CreateLayout(builder.TargetTestHelpers.Arch);
        CGrowableSymbolStreamLayout = MockCGrowableSymbolStream.CreateLayout(builder.TargetTestHelpers.Arch);
        ModuleLookupMapLayout = MockModuleLookupMap.CreateLayout(builder.TargetTestHelpers.Arch);

        _dynamicILBlobTableHeaderLayout = new SequentialLayoutBuilder("DynamicILBlobTable header", builder.TargetTestHelpers.Arch)
            .AddPointerField("Table")
            .AddUInt32Field("TableSize")
            .Build();
        Layout entryLayout = new SequentialLayoutBuilder("DynamicILBlobTable entry", builder.TargetTestHelpers.Arch)
            .AddUInt32Field("EntryMethodToken")
            .AddPointerField("EntryIL")
            .Build();
        // The descriptor combines container offsets with entry offsets and the entry size.
        DynamicILBlobTableLayout = new Layout(
            "DynamicILBlobTable",
            builder.TargetTestHelpers.Arch,
            entryLayout.Size,
            [.. _dynamicILBlobTableHeaderLayout.Fields, .. entryLayout.Fields]);

        Layout typeHashHeader = new SequentialLayoutBuilder("EETypeHashTable header", builder.TargetTestHelpers.Arch)
            .AddPointerField("Buckets").AddUInt32Field("Count").Build();
        int pointerSize = builder.TargetTestHelpers.PointerSize;
        EETypeHashTableLayout = new Layout("EETypeHashTable", builder.TargetTestHelpers.Arch, typeHashHeader.Size,
            [.. typeHashHeader.Fields, new("VolatileEntryValue", 0, pointerSize), new("VolatileEntryNextEntry", pointerSize, pointerSize)]);

        // An ArrayListBase embeds its first block, and a block's elements start at ArrayStart.
        // AssemblyList is last so that the first block's elements can follow the AppDomain.
        ArrayListBlockLayout = new SequentialLayoutBuilder("ArrayListBlock", builder.TargetTestHelpers.Arch)
            .AddPointerField("Next")
            .AddUInt32Field("Size")
            .AddPointerField("ArrayStart")
            .Build();
        ArrayListBaseLayout = new SequentialLayoutBuilder("ArrayListBase", builder.TargetTestHelpers.Arch)
            .AddUInt32Field("Count")
            .AddField("FirstBlock", ArrayListBlockLayout.Size)
            .Build();
        AppDomainLayout = new SequentialLayoutBuilder("AppDomain", builder.TargetTestHelpers.Arch)
            .AddPointerField("RootAssembly")
            .AddPointerField("FriendlyName")
            .AddField("AssemblyList", ArrayListBaseLayout.Size)
            .Build();
    }

    internal MockLoaderHeap AddLoaderHeap(ulong firstBlockAddress = 0)
    {
        MockLoaderHeap heap = LoaderHeapLayout.Create(_allocator.Allocate((ulong)LoaderHeapLayout.Size, "LoaderHeap"));
        heap.FirstBlock = firstBlockAddress;
        return heap;
    }

    internal MockLoaderHeapBlock AddLoaderHeapBlock(ulong virtualAddress, ulong virtualSize, ulong nextBlockAddress = 0)
    {
        MockLoaderHeapBlock block = LoaderHeapBlockLayout.Create(_allocator.Allocate((ulong)LoaderHeapBlockLayout.Size, "LoaderHeapBlock"));
        block.VirtualAddress = virtualAddress;
        block.VirtualSize = virtualSize;
        block.Next = nextBlockAddress;
        return block;
    }

    internal MockLoaderModule AddModule(
        string? fileName = null,
        string? simpleName = null,
        byte[]? simpleNameBytes = null,
        string? path = null,
        uint flags = 0)
    {
        MockLoaderModule module = ModuleLayout.Create(_allocator.Allocate((ulong)ModuleLayout.Size, "Module"));

        if (flags != 0)
        {
            module.Flags = flags;
        }

        if (path is not null)
        {
            module.Path = AddUtf16String(path, $"Module path = {path}");
        }

        byte[]? rawSimpleName = simpleName is not null ? Encoding.UTF8.GetBytes(simpleName) : simpleNameBytes;
        if (rawSimpleName is not null)
        {
            module.SimpleName = AddNullTerminatedUtf8(rawSimpleName, "Module simple name");
        }

        if (fileName is not null)
        {
            module.FileName = AddUtf16String(fileName, $"Module file name = {fileName}");
        }

        MockLoaderAssembly assembly = AssemblyLayout.Create(_allocator.Allocate((ulong)AssemblyLayout.Size, "Assembly"));
        assembly.Module = module.Address;
        module.Assembly = assembly.Address;
        _assemblies[assembly.Address] = assembly;
        return module;
    }

    internal MockLoaderAssembly GetAssembly(MockLoaderModule module) => _assemblies[module.Assembly];

    // Adds an AppDomain whose assembly list holds the modules' assemblies, in order, in its first block.
    // A null module leaves an empty slot, as AppDomain::RemoveAssembly does.
    internal ulong AddAppDomain(params MockLoaderModule?[] modules)
    {
        TargetTestHelpers helpers = Builder.TargetTestHelpers;
        int assemblyList = AppDomainLayout.GetField("AssemblyList").Offset;
        int firstBlock = assemblyList + ArrayListBaseLayout.GetField("FirstBlock").Offset;
        int arrayStart = firstBlock + ArrayListBlockLayout.GetField("ArrayStart").Offset;
        int size = Math.Max(AppDomainLayout.Size, arrayStart + (modules.Length * helpers.PointerSize));
        MockMemorySpace.HeapFragment appDomain = _allocator.Allocate((ulong)size, "AppDomain");

        helpers.Write(appDomain.Data.AsSpan(assemblyList + ArrayListBaseLayout.GetField("Count").Offset), (uint)modules.Length);
        helpers.Write(appDomain.Data.AsSpan(firstBlock + ArrayListBlockLayout.GetField("Size").Offset), (uint)modules.Length);
        for (int i = 0; i < modules.Length; i++)
        {
            helpers.WritePointer(appDomain.Data.AsSpan(arrayStart + (i * helpers.PointerSize)), modules[i]?.Assembly ?? 0);
        }

        return appDomain.Address;
    }

    internal MockEEConfig AddEEConfig(uint modifiableAssemblies)
    {
        MockEEConfig config = EEConfigLayout.Create(_allocator.Allocate((ulong)EEConfigLayout.Size, "EEConfig"));
        config.ModifiableAssemblies = modifiableAssemblies;
        return config;
    }

    internal void SetMemberRefToDescMap(MockLoaderModule module, params ulong[] entries)
    {
        int pointerSize = Builder.TargetTestHelpers.PointerSize;
        var table = _allocator.Allocate((ulong)((entries.Length + 1) * pointerSize), "MemberRefToDescMap entries");
        for (int i = 0; i < entries.Length; i++)
        {
            Builder.TargetTestHelpers.WritePointer(
                table.Data.AsSpan().Slice((i + 1) * pointerSize, pointerSize),
                entries[i]);
        }

        var map = new MockModuleLookupMap();
        map.Init(
            module.Memory.Slice(module.MemberRefToDescMapOffset, ModuleLookupMapLayout.Size),
            module.Address + (ulong)module.MemberRefToDescMapOffset,
            ModuleLookupMapLayout);
        map.TableData = table.Address;
        map.Count = (uint)entries.Length + 1;
        map.SupportedFlagsMask = 3;
    }

    // Entries are supplied in SHash bucket order, including empty slots.
    internal void SetDynamicILBlobTable(MockLoaderModule module, params (uint Token, ulong IL)[] entries)
    {
        TargetTestHelpers helpers = Builder.TargetTestHelpers;
        MockMemorySpace.HeapFragment header = _allocator.Allocate((ulong)_dynamicILBlobTableHeaderLayout.Size, "DynamicILBlobTable");
        helpers.Write(header.Data.AsSpan(_dynamicILBlobTableHeaderLayout.GetField("TableSize").Offset), (uint)entries.Length);

        if (entries.Length > 0)
        {
            int entrySize = DynamicILBlobTableLayout.Size;
            MockMemorySpace.HeapFragment table = _allocator.Allocate(checked((ulong)entries.Length * (ulong)entrySize), "DynamicILBlobTable entries");
            helpers.WritePointer(header.Data.AsSpan(_dynamicILBlobTableHeaderLayout.GetField("Table").Offset), table.Address);

            for (int i = 0; i < entries.Length; i++)
            {
                Span<byte> entry = table.Data.AsSpan(i * entrySize, entrySize);
                helpers.Write(entry.Slice(DynamicILBlobTableLayout.GetField("EntryMethodToken").Offset), entries[i].Token);
                helpers.WritePointer(entry.Slice(DynamicILBlobTableLayout.GetField("EntryIL").Offset), entries[i].IL);
            }
        }

        module.DynamicILBlobTable = header.Address;
    }

    internal ulong SetAvailableTypeParams(MockLoaderModule module, int bucketCount, params (uint Hash, ulong TypeHandle)[] entries)
    {
        const int SpecialSlots = 3;
        TargetTestHelpers helpers = Builder.TargetTestHelpers;
        int pointerSize = helpers.PointerSize;
        MockMemorySpace.HeapFragment header = _allocator.Allocate((ulong)EETypeHashTableLayout.Size, "EETypeHashTable");
        MockMemorySpace.HeapFragment buckets = _allocator.Allocate(checked((ulong)(bucketCount + SpecialSlots) * (ulong)pointerSize), "EETypeHashTable buckets");
        helpers.WritePointer(header.Data.AsSpan(EETypeHashTableLayout.GetField("Buckets").Offset), buckets.Address);
        helpers.Write(header.Data.AsSpan(EETypeHashTableLayout.GetField("Count").Offset), (uint)entries.Length);
        helpers.WritePointer(buckets.Data, (ulong)bucketCount);
        helpers.WritePointer(buckets.Data.AsSpan(2 * pointerSize), 1);
        for (int i = 0; i < bucketCount; i++)
            helpers.WritePointer(buckets.Data.AsSpan((i + SpecialSlots) * pointerSize), ((ulong)(i + SpecialSlots) << 6) | 1);
        foreach ((uint hash, ulong typeHandle) in entries)
        {
            int bucketOffset = ((int)(hash % (uint)bucketCount) + SpecialSlots) * pointerSize;
            MockMemorySpace.HeapFragment entry = _allocator.Allocate((ulong)(3 * pointerSize), "EETypeHashTable entry");
            helpers.WritePointer(entry.Data, typeHandle);
            helpers.WritePointer(entry.Data.AsSpan(pointerSize), helpers.ReadPointer(buckets.Data.AsSpan(bucketOffset)));
            helpers.Write(entry.Data.AsSpan(2 * pointerSize), hash);
            helpers.WritePointer(buckets.Data.AsSpan(bucketOffset), entry.Address);
        }
        module.AvailableTypeParams = header.Address;
        return buckets.Address;
    }

    /// <summary>
    /// Allocates a CGrowableSymbolStream with an associated symbol byte buffer and attaches it
    /// to <paramref name="module"/> via the GrowableSymbolStream field.
    /// </summary>
    /// <param name="module">Module to attach the symbol stream to.</param>
    /// <param name="symbols">Symbol bytes to allocate in the target. If null, only the stream object is created.</param>
    /// <returns>The stream allocation, with Buffer/Size populated.</returns>
    internal MockCGrowableSymbolStream AddInMemorySymbolStream(MockLoaderModule module, byte[]? symbols)
    {
        MockCGrowableSymbolStream stream = CGrowableSymbolStreamLayout.Create(_allocator.Allocate((ulong)CGrowableSymbolStreamLayout.Size, "CGrowableSymbolStream"));
        if (symbols is not null && symbols.Length > 0)
        {
            MockMemorySpace.HeapFragment bufferFragment = _allocator.Allocate((ulong)symbols.Length, "CGrowableSymbolStream buffer");
            symbols.CopyTo(bufferFragment.Data);
            stream.Buffer = bufferFragment.Address;
            stream.Size = (uint)symbols.Length;
        }
        else
        {
            stream.Buffer = 0;
            stream.Size = 0;
        }
        module.GrowableSymbolStream = stream.Address;
        return stream;
    }

    private ulong AddNullTerminatedUtf8(ReadOnlySpan<byte> bytes, string name)
    {
        MockMemorySpace.HeapFragment fragment = _allocator.Allocate((ulong)bytes.Length + 1, name);
        bytes.CopyTo(fragment.Data);
        fragment.Data[^1] = 0;
        return fragment.Address;
    }

    private ulong AddUtf16String(string value, string name)
    {
        TargetTestHelpers helpers = Builder.TargetTestHelpers;
        Encoding encoding = helpers.Arch.IsLittleEndian ? Encoding.Unicode : Encoding.BigEndianUnicode;
        MockMemorySpace.HeapFragment fragment = _allocator.Allocate((ulong)encoding.GetByteCount(value) + sizeof(char), name);
        helpers.WriteUtf16String(fragment.Data, value);
        return fragment.Address;
    }
}
