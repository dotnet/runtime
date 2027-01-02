// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Data;
using Microsoft.Diagnostics.DataContractReader.RuntimeTypeSystemHelpers;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Moq;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.Tests;

public class MethodDescTests
{
    private static Dictionary<DataType, Target.TypeInfo> CreateContractTypes(MockDescriptors.MockMethodDescriptorsBuilder methodDescBuilder)
        => new Dictionary<DataType, Target.TypeInfo>()
        {
            [DataType.MethodDesc] = TargetTestHelpers.CreateTypeInfo(methodDescBuilder.MethodDescLayout),
            [DataType.MethodDescChunk] = TargetTestHelpers.CreateTypeInfo(methodDescBuilder.MethodDescChunkLayout),
            [DataType.InstantiatedMethodDesc] = TargetTestHelpers.CreateTypeInfo(methodDescBuilder.InstantiatedMethodDescLayout),
            [DataType.StoredSigMethodDesc] = TargetTestHelpers.CreateTypeInfo(methodDescBuilder.StoredSigMethodDescLayout),
            [DataType.DynamicMethodDesc] = TargetTestHelpers.CreateTypeInfo(methodDescBuilder.DynamicMethodDescLayout),
            [DataType.NonVtableSlot] = new Target.TypeInfo { Size = methodDescBuilder.NonVtableSlotSize },
            [DataType.MethodImpl] = new Target.TypeInfo { Size = methodDescBuilder.MethodImplSize },
            [DataType.NativeCodeSlot] = new Target.TypeInfo { Size = methodDescBuilder.NativeCodeSlotSize },
            [DataType.AsyncMethodData] = new Target.TypeInfo
            {
                Size = methodDescBuilder.AsyncMethodDataSize,
                Fields = new Dictionary<string, Target.FieldInfo>
                {
                    [nameof(Data.AsyncMethodData.Flags)] = new Target.FieldInfo { Offset = 0 },
                    [nameof(Data.AsyncMethodData.Signature)] = new Target.FieldInfo { Offset = (int)methodDescBuilder.TargetTestHelpers.PointerSize, TypeName = nameof(DataType.Signature) },
                },
            },
            [DataType.Signature] = new Target.TypeInfo
            {
                Size = (uint)(methodDescBuilder.TargetTestHelpers.PointerSize * 2),
                Fields = new Dictionary<string, Target.FieldInfo>
                {
                    [nameof(Data.Signature.SignaturePointer)] = new Target.FieldInfo { Offset = 0 },
                    [nameof(Data.Signature.SignatureLength)] = new Target.FieldInfo { Offset = (int)methodDescBuilder.TargetTestHelpers.PointerSize },
                },
            },
            [DataType.ArrayMethodDesc] = new Target.TypeInfo { Size = methodDescBuilder.ArrayMethodDescSize },
            [DataType.FCallMethodDesc] = new Target.TypeInfo { Size = methodDescBuilder.FCallMethodDescSize },
            [DataType.PInvokeMethodDesc] = new Target.TypeInfo { Size = methodDescBuilder.PInvokeMethodDescSize },
            [DataType.EEImplMethodDesc] = new Target.TypeInfo { Size = methodDescBuilder.EEImplMethodDescSize },
            [DataType.CLRToCOMCallMethodDesc] = new Target.TypeInfo { Size = methodDescBuilder.CLRToCOMCallMethodDescSize },
        }
        .Concat(MethodTableTests.CreateContractTypes(methodDescBuilder.RTSBuilder))
        .Concat(LoaderTests.CreateContractTypes(methodDescBuilder.LoaderBuilder))
        .ToDictionary();

    private static (string Name, ulong Value)[] CreateContractGlobals(MockDescriptors.MockMethodDescriptorsBuilder methodDescBuilder)
        => MethodTableTests.CreateContractGlobals(methodDescBuilder.RTSBuilder).Concat(
        [
            (nameof(Constants.Globals.MethodDescTokenRemainderBitCount), methodDescBuilder.MethodDescTokenRemainderBitCount),
        ]).ToArray();

    private static uint GetMethodDescBaseSize(MockDescriptors.MockMethodDescriptorsBuilder methodDescBuilder, DataType methodDescType)
        => methodDescType switch
        {
            DataType.MethodDesc => (uint)methodDescBuilder.MethodDescLayout.Size,
            DataType.FCallMethodDesc => methodDescBuilder.FCallMethodDescSize,
            DataType.PInvokeMethodDesc => methodDescBuilder.PInvokeMethodDescSize,
            DataType.EEImplMethodDesc => methodDescBuilder.EEImplMethodDescSize,
            DataType.ArrayMethodDesc => methodDescBuilder.ArrayMethodDescSize,
            DataType.InstantiatedMethodDesc => (uint)methodDescBuilder.InstantiatedMethodDescLayout.Size,
            DataType.CLRToCOMCallMethodDesc => methodDescBuilder.CLRToCOMCallMethodDescSize,
            DataType.DynamicMethodDesc => (uint)methodDescBuilder.DynamicMethodDescLayout.Size,
            _ => throw new ArgumentOutOfRangeException(nameof(methodDescType))
        };

    private static IRuntimeTypeSystem CreateRuntimeTypeSystemContract(
        MockTarget.Architecture arch,
        Action<MockDescriptors.MockMethodDescriptorsBuilder> configure,
        Mock<IExecutionManager>? mockExecutionManager = null,
        Action<TestPlaceholderTarget.Builder>? configureTarget = null)
    {
        var targetBuilder = new TestPlaceholderTarget.Builder(arch);
        MockDescriptors.RuntimeTypeSystem rtsBuilder = new(targetBuilder.MemoryBuilder);
        MockLoaderBuilder loaderBuilder = new(targetBuilder.MemoryBuilder);
        MockDescriptors.MockMethodDescriptorsBuilder methodDescBuilder = new(rtsBuilder, loaderBuilder);

        configure(methodDescBuilder);

        mockExecutionManager ??= new Mock<IExecutionManager>();
        targetBuilder
            .AddTypes(CreateContractTypes(methodDescBuilder))
            .AddGlobals(CreateContractGlobals(methodDescBuilder))
            .AddContract<IRuntimeTypeSystem>(version: "c1")
            .AddContract<ILoader>(version: "c1")
            .AddMockContract(new Mock<IPlatformMetadata>())
            .AddMockContract(mockExecutionManager);
        configureTarget?.Invoke(targetBuilder);
        return targetBuilder.Build().Contracts.RuntimeTypeSystem;
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void GetMethodDescHandle_ILMethod_GetBasicData(MockTarget.Architecture arch)
    {
        const int MethodDefToken = 0x06 << 24;
        const ushort expectedRidRangeStart = 0x2000;
        Assert.True(expectedRidRangeStart > (1 << MockDescriptors.MockMethodDescriptorsBuilder.TokenRemainderBitCount));
        const ushort expectedRidRemainder = 0x10;
        const uint expectedRid = expectedRidRangeStart | expectedRidRemainder;
        uint expectedToken = MethodDefToken | expectedRid;
        ushort expectedSlotNum = 0x0002;

        TargetPointer testMethodDescAddress = TargetPointer.Null;
        TargetPointer objectMethodTable = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            MockMethodTable objectMethodTableView = methodDescBuilder.RTSBuilder.SystemObjectMethodTable;
            objectMethodTable = objectMethodTableView.Address;
            TargetPointer module = methodDescBuilder.LoaderBuilder.AddModule(simpleName: "testModule").Address;
            MockMethodTableAuxiliaryData auxData = methodDescBuilder.RTSBuilder.AddMethodTableAuxiliaryData();
            objectMethodTableView.AuxiliaryData = auxData.Address;
            auxData.LoaderModule = module;

            const byte count = 10;
            byte methodDescSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
            byte chunkSize = (byte)(count * methodDescSize);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("testMethod", chunkSize);
            chunk.MethodTable = objectMethodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = count;
            chunk.FlagsAndTokenRange = (ushort)(expectedRidRangeStart >> (int)methodDescBuilder.MethodDescTokenRemainderBitCount);

            byte methodDescNum = 3;
            byte methodDescIndex = (byte)(methodDescNum * methodDescSize);
            MockMethodDesc methodDesc = chunk.GetMethodDescAtChunkIndex(methodDescIndex, methodDescBuilder.MethodDescLayout);
            methodDesc.ChunkIndex = methodDescIndex;
            methodDesc.Flags3AndTokenRemainder = expectedRidRemainder;
            methodDesc.Slot = expectedSlotNum;
            testMethodDescAddress = new TargetPointer(methodDesc.Address);
        });

        MethodDescHandle handle = rts.GetMethodDescHandle(testMethodDescAddress);
        Assert.NotEqual(TargetPointer.Null, handle.Address);

        uint token = rts.GetMethodToken(handle);
        Assert.Equal(expectedToken, token);
        ushort slotNum = rts.GetSlotNumber(handle);
        Assert.Equal(expectedSlotNum, slotNum);
        TargetPointer mt = rts.GetMethodTable(handle);
        Assert.Equal(objectMethodTable, mt);
        bool isCollectible = rts.IsCollectibleMethod(handle);
        Assert.False(isCollectible);
        TargetPointer versioning = rts.GetMethodDescVersioningState(handle);
        Assert.Equal(TargetPointer.Null, versioning);
        TargetPointer gcStressCodeCopy = rts.GetGCStressCodeCopy(handle);
        Assert.Equal(TargetPointer.Null, gcStressCodeCopy);

        Assert.False(rts.IsNoMetadataMethod(handle, out _));
        Assert.False(rts.IsDynamicMethod(handle));
        Assert.False(rts.IsILStub(handle));
        Assert.False(rts.IsArrayMethod(handle, out _));
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void IsArrayMethod(MockTarget.Architecture arch)
    {
        const ushort numVirtuals = 1;
        const byte count = 5;
        TargetPointer[] arrayMethods = new TargetPointer[count];

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder, numVirtuals);
            uint methodDescSize = methodDescBuilder.ArrayMethodDescSize;
            uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
            byte chunkSize = (byte)(count * methodDescSizeByAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = count;

            for (byte i = 0; i < count; i++)
            {
                byte index = (byte)(i * methodDescSizeByAlignment);
                ushort slotNum = (ushort)(numVirtuals + i);
                ushort flags = (ushort)MethodClassification.Array | (ushort)MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot;
                MockMethodDesc methodDesc = chunk.GetMethodDescAtChunkIndex(index, methodDescBuilder.MethodDescLayout);
                methodDesc.ChunkIndex = index;
                methodDesc.Flags = flags;
                methodDesc.Slot = slotNum;
                arrayMethods[i] = new TargetPointer(methodDesc.Address);
            }
        });

        for (byte i = 0; i < count; i++)
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(arrayMethods[i]);
            Assert.NotEqual(TargetPointer.Null, handle.Address);
            Assert.True(rts.IsArrayMethod(handle, out ArrayFunctionType functionType));

            ArrayFunctionType expectedFunctionType = i <= (byte)ArrayFunctionType.Constructor
                ? (ArrayFunctionType)i
                : ArrayFunctionType.Constructor;
            Assert.Equal(expectedFunctionType, functionType);
        }
    }

    /// <summary>
    /// The ReJIT contract is advertised only by runtimes built with profiler support. Without it,
    /// native <c>MethodDesc::IsEligibleForReJIT</c> is false, so a method that is not eligible for
    /// tiered compilation is not versionable.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)] // Collectible methods are not eligible for ReJIT
    public void IsVersionable_ReJITContractOptional(bool advertiseReJIT, bool reJITEnabled, bool isCollectible, bool expected)
    {
        MockTarget.Architecture arch = new() { IsLittleEndian = true, Is64Bit = true };
        TargetPointer methodDescAddress = TargetPointer.Null;
        Mock<IReJIT> reJIT = new();
        reJIT.Setup(r => r.IsEnabled()).Returns(reJITEnabled);
        Mock<ICodeVersions> codeVersions = new();
        codeVersions.Setup(c => c.CodeVersionManagerSupportsMethod(It.IsAny<TargetPointer>())).Returns(true);

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(
            arch,
            methodDescBuilder =>
            {
                MockMethodTable objectMethodTable = methodDescBuilder.RTSBuilder.SystemObjectMethodTable;
                MockLoaderModule module = methodDescBuilder.LoaderBuilder.AddModule(simpleName: "testModule");
                methodDescBuilder.LoaderBuilder.GetAssembly(module).IsCollectible = isCollectible;
                MockMethodTableAuxiliaryData auxData = methodDescBuilder.RTSBuilder.AddMethodTableAuxiliaryData();
                objectMethodTable.AuxiliaryData = auxData.Address;
                auxData.LoaderModule = module.Address;

                byte methodDescSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("testMethod", methodDescSize);
                chunk.MethodTable = objectMethodTable.Address;
                chunk.Size = methodDescSize;
                chunk.Count = 1;
                methodDescAddress = new TargetPointer(chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout).Address);
            },
            configureTarget: targetBuilder =>
            {
                targetBuilder.AddMockContract(codeVersions);
                if (advertiseReJIT)
                    targetBuilder.AddMockContract(reJIT);
            });

        Assert.Equal(expected, rts.IsVersionable(rts.GetMethodDescHandle(methodDescAddress)));
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void IsDynamicMethod(MockTarget.Architecture arch)
    {
        TargetPointer dynamicMethod = TargetPointer.Null;
        TargetPointer ilStubMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            const byte count = 2;
            uint methodDescSize = (uint)methodDescBuilder.DynamicMethodDescLayout.Size;
            uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
            byte chunkSize = (byte)(count * methodDescSizeByAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = count;

            ushort flags = (ushort)MethodClassification.Dynamic;
            MockDynamicMethodDesc dynamicMethodDesc = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout);
            dynamicMethodDesc.Flags = flags;
            dynamicMethod = new TargetPointer(dynamicMethodDesc.Address);
            dynamicMethodDesc.ExtendedFlags = (uint)RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsLCGMethod;
            MockDynamicMethodDesc ilStubMethodDesc = chunk.GetMethodDescAtChunkIndex((int)methodDescSizeByAlignment, methodDescBuilder.DynamicMethodDescLayout);
            ilStubMethodDesc.ChunkIndex = (byte)methodDescSizeByAlignment;
            ilStubMethodDesc.Flags = flags;
            ilStubMethodDesc.Slot = 1;
            ilStubMethod = new TargetPointer(ilStubMethodDesc.Address);
            ilStubMethodDesc.ExtendedFlags = (uint)RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsILStub;
        });

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(dynamicMethod);
            Assert.NotEqual(TargetPointer.Null, handle.Address);
            Assert.True(rts.IsNoMetadataMethod(handle, out _));
            Assert.True(rts.IsDynamicMethod(handle));
            Assert.False(rts.IsILStub(handle));
        }
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(ilStubMethod);
            Assert.NotEqual(TargetPointer.Null, handle.Address);
            Assert.True(rts.IsNoMetadataMethod(handle, out _));
            Assert.False(rts.IsDynamicMethod(handle));
            Assert.True(rts.IsILStub(handle));
        }
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void TryGetMethodSignature_StoredSig_ReturnsStoredSignature(MockTarget.Architecture arch)
    {
        byte[] expectedSig = [0x20, 0x01, 0x01, 0x0e];
        TargetPointer dynamicMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            uint methodDescSize = (uint)methodDescBuilder.DynamicMethodDescLayout.Size;
            byte chunkSize = (byte)(methodDescSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("storedSig", chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            MockDynamicMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout);
            md.Flags = (ushort)MethodClassification.Dynamic;
            md.Sig = methodDescBuilder.AddSignatureBuffer(expectedSig).Value;
            md.CSig = (uint)expectedSig.Length;
            dynamicMethod = new TargetPointer(md.Address);
        });

        MethodDescHandle handle = rts.GetMethodDescHandle(dynamicMethod);
        Assert.True(rts.TryGetMethodSignature(handle, out ReadOnlySpan<byte> signature));
        Assert.Equal(expectedSig, signature.ToArray());
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void TryGetMethodSignature_AsyncVariant_ReturnsAsyncSignature(MockTarget.Architecture arch)
    {
        byte[] expectedSig = [0x00, 0x02, 0x08, 0x08, 0x0e];
        TargetPointer asyncVariantMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.TargetTestHelpers;
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
            uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
            byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncVariant", chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
            md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
            asyncVariantMethod = new TargetPointer(md.Address);

            int pointerSize = helpers.PointerSize;
            int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
            TargetPointer sigBuffer = methodDescBuilder.AddSignatureBuffer(expectedSig);
            helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant);
            helpers.WritePointer(chunk.Memory.Span.Slice(asyncDataOffset + pointerSize, pointerSize), sigBuffer.Value);
            helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset + pointerSize * 2, sizeof(uint)), (uint)expectedSig.Length);
        });

        MethodDescHandle handle = rts.GetMethodDescHandle(asyncVariantMethod);
        Assert.True(rts.TryGetMethodSignature(handle, out ReadOnlySpan<byte> signature));
        Assert.Equal(expectedSig, signature.ToArray());
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void GetAsyncVariant_ReturnsLoadedVariant(MockTarget.Architecture arch)
    {
        TargetPointer thunkMethod = TargetPointer.Null;
        TargetPointer asyncVariantMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.TargetTestHelpers;
            MockMethodTable methodTable = methodDescBuilder.RTSBuilder.SystemObjectMethodTable;
            uint methodDescSize = (uint)methodDescBuilder.MethodDescLayout.Size + methodDescBuilder.AsyncMethodDataSize;
            uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
            byte chunkSize = (byte)(3 * methodDescSizeByAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncVariants", chunkSize);
            chunk.MethodTable = methodTable.Address;
            chunk.Size = chunkSize;
            chunk.Count = 2;
            methodDescBuilder.RTSBuilder.SystemObjectEEClass.MethodDescChunk = chunk.Address;

            MockMethodDesc thunk = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
            thunk.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
            thunk.Flags3AndTokenRemainder = 1;
            thunk.Slot = 1;
            thunkMethod = new TargetPointer(thunk.Address);
            int thunkDataOffset = (int)(thunk.Address - chunk.Address) + methodDescBuilder.MethodDescLayout.Size;
            helpers.Write(chunk.Memory.Span.Slice(thunkDataOffset, sizeof(uint)), (uint)(RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk));

            MockMethodDesc unrelatedVariant = chunk.GetMethodDescAtChunkIndex((int)methodDescSizeByAlignment, methodDescBuilder.MethodDescLayout);
            unrelatedVariant.ChunkIndex = (byte)methodDescSizeByAlignment;
            unrelatedVariant.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
            unrelatedVariant.Flags3AndTokenRemainder = 2;
            unrelatedVariant.Slot = thunk.Slot;
            int unrelatedVariantDataOffset = (int)(unrelatedVariant.Address - chunk.Address) + methodDescBuilder.MethodDescLayout.Size;
            helpers.Write(chunk.Memory.Span.Slice(unrelatedVariantDataOffset, sizeof(uint)), (uint)RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant);

            MockMethodDesc asyncVariant = chunk.GetMethodDescAtChunkIndex((int)(2 * methodDescSizeByAlignment), methodDescBuilder.MethodDescLayout);
            asyncVariant.ChunkIndex = (byte)(2 * methodDescSizeByAlignment);
            asyncVariant.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
            asyncVariant.Flags3AndTokenRemainder = thunk.Flags3AndTokenRemainder;
            asyncVariant.Slot = 2;
            asyncVariantMethod = new TargetPointer(asyncVariant.Address);
            int asyncVariantDataOffset = (int)(asyncVariant.Address - chunk.Address) + methodDescBuilder.MethodDescLayout.Size;
            helpers.Write(chunk.Memory.Span.Slice(asyncVariantDataOffset, sizeof(uint)), (uint)(RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant));
        });

        MethodDescHandle thunkHandle = rts.GetMethodDescHandle(thunkMethod);
        Assert.Equal(asyncVariantMethod, rts.GetAsyncVariant(thunkHandle));
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void TryGetMethodSignature_NilToken_ReturnsFalse(MockTarget.Architecture arch)
    {
        TargetPointer ilMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            byte methodDescSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("ilMethod", methodDescSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = methodDescSize;
            chunk.Count = 1;

            // Leave FlagsAndTokenRange / Flags3AndTokenRemainder at 0 so the MethodDef token has rowId 0.
            MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
            md.Flags = (ushort)MethodClassification.IL;
            ilMethod = new TargetPointer(md.Address);
        });

        MethodDescHandle handle = rts.GetMethodDescHandle(ilMethod);
        Assert.False(rts.TryGetMethodSignature(handle, out ReadOnlySpan<byte> signature));
        Assert.True(signature.IsEmpty);
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void IsGenericMethodDefinition(MockTarget.Architecture arch)
    {
        TargetPointer[] typeArgsRawAddrs = [0x1000, 0x2000, 0x3000];
        ulong[] typeArgsHandles = typeArgsRawAddrs.Select(a => GetTypeDescHandlePointer(a).Value).ToArray();
        TargetPointer genericMethodDef = TargetPointer.Null;
        TargetPointer genericWithInst = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            const byte count = 2;
            uint methodDescSize = (uint)methodDescBuilder.InstantiatedMethodDescLayout.Size;
            uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
            byte chunkSize = (byte)(count * methodDescSizeByAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = count;

            ushort flags = (ushort)MethodClassification.Instantiated;
            MockInstantiatedMethodDesc genericMethodDefDesc = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.InstantiatedMethodDescLayout);
            genericMethodDefDesc.Flags = flags;
            genericMethodDefDesc.Flags2 = (ushort)RuntimeTypeSystem_1.InstantiatedMethodDescFlags2.GenericMethodDefinition;
            genericMethodDef = new TargetPointer(genericMethodDefDesc.Address);

            MockInstantiatedMethodDesc genericWithInstDesc = chunk.GetMethodDescAtChunkIndex((int)methodDescSizeByAlignment, methodDescBuilder.InstantiatedMethodDescLayout);
            genericWithInstDesc.ChunkIndex = (byte)methodDescSizeByAlignment;
            genericWithInstDesc.Flags = flags;
            genericWithInstDesc.Slot = 1;
            genericWithInstDesc.Flags2 = (ushort)RuntimeTypeSystem_1.InstantiatedMethodDescFlags2.GenericMethodDefinition;
            genericWithInstDesc.NumGenericArgs = (ushort)typeArgsHandles.Length;
            genericWithInstDesc.PerInstInfo = methodDescBuilder.AddPerInstInfo(typeArgsHandles).Address;
            genericWithInst = new TargetPointer(genericWithInstDesc.Address);
        });

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(genericMethodDef);
            Assert.NotEqual(TargetPointer.Null, handle.Address);
            Assert.True(rts.IsGenericMethodDefinition(handle));
            ReadOnlySpan<ITypeHandle> instantiation = rts.GetGenericMethodInstantiation(handle);
            Assert.Equal(0, instantiation.Length);
        }

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(genericWithInst);
            Assert.NotEqual(TargetPointer.Null, handle.Address);
            Assert.True(rts.IsGenericMethodDefinition(handle));
            ReadOnlySpan<ITypeHandle> instantiation = rts.GetGenericMethodInstantiation(handle);
            Assert.Equal(typeArgsRawAddrs.Length, instantiation.Length);
            for (int i = 0; i < typeArgsRawAddrs.Length; i++)
            {
                Assert.Equal(new TargetPointer(typeArgsHandles[i]), instantiation[i].Address);
                Assert.Equal(typeArgsRawAddrs[i], instantiation[i].TypeDescAddress());
            }
        }
    }

    public static IEnumerable<object[]> StdArchOptionalSlotsData()
    {
        foreach (object[] arr in new MockTarget.StdArch())
        {
            MockTarget.Architecture arch = (MockTarget.Architecture)arr[0];
            yield return [arch, 0];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasMethodImpl];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot | MethodDescFlags_1.MethodDescFlags.HasMethodImpl];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot | MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasMethodImpl | MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot];
            yield return [arch, MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot | MethodDescFlags_1.MethodDescFlags.HasMethodImpl | MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot];
        }
    }

    [Theory]
    [MemberData(nameof(StdArchOptionalSlotsData))]
    public void GetAddressOfNativeCodeSlot_OptionalSlots(MockTarget.Architecture arch, ushort flagsValue)
    {
        MethodDescFlags_1.MethodDescFlags flags = (MethodDescFlags_1.MethodDescFlags)flagsValue;
        TargetPointer methodDescAddress = TargetPointer.Null;
        uint methodDescSize = 0;
        TargetTestHelpers helpers = new(arch);

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);

            methodDescSize = (uint)methodDescBuilder.MethodDescLayout.Size;
            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot))
                methodDescSize += methodDescBuilder.NonVtableSlotSize;

            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasMethodImpl))
                methodDescSize += methodDescBuilder.MethodImplSize;

            if (flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot))
                methodDescSize += methodDescBuilder.NativeCodeSlotSize;

            byte chunkSize = (byte)(methodDescSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;
            MockMethodDesc methodDesc = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
            methodDesc.Flags = (ushort)flags;
            methodDescAddress = new TargetPointer(methodDesc.Address);
        });

        MethodDescHandle handle = rts.GetMethodDescHandle(methodDescAddress);
        Assert.NotEqual(TargetPointer.Null, handle.Address);

        bool hasNativeCodeSlot = rts.HasNativeCodeSlot(handle);
        Assert.Equal(flags.HasFlag(MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot), hasNativeCodeSlot);
        if (hasNativeCodeSlot)
        {
            TargetPointer expectedCodeSlotAddr = methodDescAddress + methodDescSize - (uint)helpers.PointerSize;
            TargetPointer actualNativeCodeSlotAddr = rts.GetAddressOfNativeCodeSlot(handle);
            Assert.Equal(expectedCodeSlotAddr, actualNativeCodeSlotAddr);
        }
    }

    public static IEnumerable<object[]> StdArchMethodDescTypeData()
    {
        foreach (object[] arr in new MockTarget.StdArch())
        {
            MockTarget.Architecture arch = (MockTarget.Architecture)arr[0];
            yield return [arch, DataType.MethodDesc];
            yield return [arch, DataType.FCallMethodDesc];
            yield return [arch, DataType.PInvokeMethodDesc];
            yield return [arch, DataType.EEImplMethodDesc];
            yield return [arch, DataType.ArrayMethodDesc];
            yield return [arch, DataType.InstantiatedMethodDesc];
            yield return [arch, DataType.CLRToCOMCallMethodDesc];
            yield return [arch, DataType.DynamicMethodDesc];
        }
    }

    public static IEnumerable<object[]> StdArchNonFCallMethodDescTypeData()
    {
        foreach (object[] arr in new MockTarget.StdArch())
        {
            MockTarget.Architecture arch = (MockTarget.Architecture)arr[0];
            yield return [arch, DataType.MethodDesc];
            yield return [arch, DataType.PInvokeMethodDesc];
            yield return [arch, DataType.EEImplMethodDesc];
            yield return [arch, DataType.ArrayMethodDesc];
            yield return [arch, DataType.InstantiatedMethodDesc];
            yield return [arch, DataType.CLRToCOMCallMethodDesc];
            yield return [arch, DataType.DynamicMethodDesc];
        }
    }

    [Theory]
    [MemberData(nameof(StdArchMethodDescTypeData))]
    public void GetNativeCode_StableEntryPoint_NonVtableSlot(MockTarget.Architecture arch, DataType methodDescType)
    {
        TargetPointer methodDescAddress = TargetPointer.Null;
        TargetCodePointer nativeCode = new TargetCodePointer(0x0789_abc0);
        Mock<IExecutionManager> mockExecutionManager = new();

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.Builder.TargetTestHelpers;
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);
            MethodClassification classification = methodDescType switch
            {
                DataType.MethodDesc => MethodClassification.IL,
                DataType.FCallMethodDesc => MethodClassification.FCall,
                DataType.PInvokeMethodDesc => MethodClassification.PInvoke,
                DataType.EEImplMethodDesc => MethodClassification.EEImpl,
                DataType.ArrayMethodDesc => MethodClassification.Array,
                DataType.InstantiatedMethodDesc => MethodClassification.Instantiated,
                DataType.CLRToCOMCallMethodDesc => MethodClassification.ComInterop,
                DataType.DynamicMethodDesc => MethodClassification.Dynamic,
                _ => throw new ArgumentOutOfRangeException(nameof(methodDescType))
            };

            uint methodDescBaseSize = GetMethodDescBaseSize(methodDescBuilder, methodDescType);
            uint methodDescSize = methodDescBaseSize + methodDescBuilder.NonVtableSlotSize;
            byte chunkSize = (byte)(methodDescSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            ushort flags = (ushort)((ushort)classification | (ushort)MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot);
            MockMethodDesc methodDesc = methodDescType switch
            {
                DataType.InstantiatedMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.InstantiatedMethodDescLayout),
                DataType.DynamicMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout),
                DataType.EEImplMethodDesc or DataType.ArrayMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.StoredSigMethodDescLayout),
                _ => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout),
            };
            methodDesc.Flags = flags;
            methodDesc.Flags3AndTokenRemainder = (ushort)MethodDescFlags_1.MethodDescFlags3.HasStableEntryPoint;
            methodDescAddress = new TargetPointer(methodDesc.Address);
            helpers.WritePointer(
                methodDescBuilder.Builder.BorrowAddressRange(methodDescAddress + methodDescBaseSize, helpers.PointerSize),
                nativeCode);
        }, mockExecutionManager);

        CodeBlockHandle codeBlock = new(methodDescAddress);
        mockExecutionManager.Setup(em => em.GetCodeBlockHandle(nativeCode)).Returns(codeBlock);
        mockExecutionManager.Setup(em => em.GetMethodDesc(codeBlock)).Returns(methodDescAddress);

        MethodDescHandle handle = rts.GetMethodDescHandle(methodDescAddress);
        Assert.NotEqual(TargetPointer.Null, handle.Address);

        TargetCodePointer actualNativeCode = rts.GetNativeCode(handle);
        Assert.Equal(nativeCode, actualNativeCode);
    }

    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void MethodDescClassificationFlags(MockTarget.Architecture arch)
    {
        TargetPointer normalMethod = TargetPointer.Null;
        TargetPointer ilStubMethod = TargetPointer.Null;
        TargetPointer lcgMethod = TargetPointer.Null;
        TargetPointer hiddenLcgMethod = TargetPointer.Null;
        TargetPointer hiddenNonLcgMethod = TargetPointer.Null;
        TargetPointer hiddenILStubMethod = TargetPointer.Null;
        TargetPointer unboxingStubMethod = TargetPointer.Null;
        TargetPointer instantiatingStubMethod = TargetPointer.Null;
        TargetPointer asyncThunkMethod = TargetPointer.Null;
        TargetPointer asyncNonThunkMethod = TargetPointer.Null;
        TargetPointer asyncThunkWithNativeCodeSlotMethod = TargetPointer.Null;
        TargetPointer asyncVariantThunkMethod = TargetPointer.Null;
        TargetPointer asyncReturnDroppingThunkMethod = TargetPointer.Null;
        TargetPointer asyncCovariantForwardingThunkMethod = TargetPointer.Null;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);
            TargetTestHelpers helpers = methodDescBuilder.TargetTestHelpers;

            // Normal IL method (not diagnostics hidden, not LCG)
            {
                byte methodDescSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("normal", methodDescSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = methodDescSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)MethodClassification.IL;
                normalMethod = new TargetPointer(md.Address);
            }

            // IL stub (diagnostics hidden via IsILStub)
            {
                uint methodDescSize = (uint)methodDescBuilder.DynamicMethodDescLayout.Size;
                uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
                byte chunkSize = (byte)(5 * methodDescSizeByAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("dynamic", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 5;

                MockDynamicMethodDesc ilStub = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout);
                ilStub.Flags = (ushort)MethodClassification.Dynamic;
                ilStub.ExtendedFlags = (uint)RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsILStub;
                ilStubMethod = new TargetPointer(ilStub.Address);

                // LCG method (not diagnostics hidden, is LCG)
                MockDynamicMethodDesc lcg = chunk.GetMethodDescAtChunkIndex((int)methodDescSizeByAlignment, methodDescBuilder.DynamicMethodDescLayout);
                lcg.ChunkIndex = (byte)methodDescSizeByAlignment;
                lcg.Flags = (ushort)MethodClassification.Dynamic;
                lcg.Slot = 1;
                lcg.ExtendedFlags = (uint)RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsLCGMethod;
                lcgMethod = new TargetPointer(lcg.Address);

                MockDynamicMethodDesc hiddenLcg = chunk.GetMethodDescAtChunkIndex((int)(2 * methodDescSizeByAlignment), methodDescBuilder.DynamicMethodDescLayout);
                hiddenLcg.ChunkIndex = (byte)(2 * methodDescSizeByAlignment);
                hiddenLcg.Flags = (ushort)MethodClassification.Dynamic;
                hiddenLcg.Slot = 2;
                hiddenLcg.ExtendedFlags = (uint)(RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsLCGMethod |
                    RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsDiagnosticsHidden);
                hiddenLcgMethod = new TargetPointer(hiddenLcg.Address);

                MockDynamicMethodDesc hiddenNonLcg = chunk.GetMethodDescAtChunkIndex((int)(3 * methodDescSizeByAlignment), methodDescBuilder.DynamicMethodDescLayout);
                hiddenNonLcg.ChunkIndex = (byte)(3 * methodDescSizeByAlignment);
                hiddenNonLcg.Flags = (ushort)MethodClassification.Dynamic;
                hiddenNonLcg.Slot = 3;
                hiddenNonLcg.ExtendedFlags = (uint)RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsDiagnosticsHidden;
                hiddenNonLcgMethod = new TargetPointer(hiddenNonLcg.Address);

                MockDynamicMethodDesc hiddenILStub = chunk.GetMethodDescAtChunkIndex((int)(4 * methodDescSizeByAlignment), methodDescBuilder.DynamicMethodDescLayout);
                hiddenILStub.ChunkIndex = (byte)(4 * methodDescSizeByAlignment);
                hiddenILStub.Flags = (ushort)MethodClassification.Dynamic;
                hiddenILStub.Slot = 4;
                hiddenILStub.ExtendedFlags = (uint)(RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsILStub |
                    RuntimeTypeSystem_1.DynamicMethodDescExtendedFlags.IsDiagnosticsHidden);
                hiddenILStubMethod = new TargetPointer(hiddenILStub.Address);
            }

            // Unboxing stub (diagnostics hidden via IsWrapperStub -> IsUnboxingStub)
            {
                byte methodDescSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("unboxing", methodDescSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = methodDescSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)MethodClassification.IL;
                md.Flags3AndTokenRemainder = (ushort)MethodDescFlags_1.MethodDescFlags3.IsUnboxingStub;
                unboxingStubMethod = new TargetPointer(md.Address);
            }

            // Instantiating stub (diagnostics hidden via IsWrapperStub -> IsInstantiatingStub)
            {
                uint methodDescSize = (uint)methodDescBuilder.InstantiatedMethodDescLayout.Size;
                uint methodDescSizeByAlignment = methodDescSize / methodDescBuilder.MethodDescAlignment;
                byte chunkSize = (byte)methodDescSizeByAlignment;
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("instantiating", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockInstantiatedMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.InstantiatedMethodDescLayout);
                md.Flags = (ushort)MethodClassification.Instantiated;
                md.Flags2 = (ushort)RuntimeTypeSystem_1.InstantiatedMethodDescFlags2.WrapperStubWithInstantiations;
                instantiatingStubMethod = new TargetPointer(md.Address);
            }

            // Async thunk method (Thunk only: classified AsyncThunk, no NativeCodeSlot)
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncThunk", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                asyncThunkMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk);
            }

            // Async non-thunk method (not diagnostics hidden, has async data but not Thunk flag)
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncNonThunk", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                md.Slot = 1;
                asyncNonThunkMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)RuntimeTypeSystem_1.AsyncMethodFlags_1.None);
            }

            // Async thunk method with NativeCodeSlot (Thunk only: classified AsyncThunk, verifies offset calculation with preceding slots)
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.NativeCodeSlotSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncThunkWithNCS", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasNativeCodeSlot | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                md.Slot = 2;
                asyncThunkWithNativeCodeSlotMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize + (int)methodDescBuilder.NativeCodeSlotSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk);
            }

            // Async variant thunk method (not diagnostics hidden: thunk that is an async variant and not return-dropping)
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncVariantThunk", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                md.Slot = 3;
                asyncVariantThunkMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)(RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk | RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant));
            }

            // Async return-dropping thunk method (diagnostics hidden: return-dropping takes precedence over async variant)
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncReturnDroppingThunk", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                md.Slot = 4;
                asyncReturnDroppingThunkMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)(RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk | RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant | RuntimeTypeSystem_1.AsyncMethodFlags_1.ReturnDroppingThunk));
            }

            // Async covariant forwarding thunk method
            {
                uint mdBaseSize = (uint)methodDescBuilder.MethodDescLayout.Size;
                uint totalSize = mdBaseSize + methodDescBuilder.AsyncMethodDataSize;
                byte chunkSize = (byte)(totalSize / methodDescBuilder.MethodDescAlignment);
                MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk("asyncCovariantForwardingThunk", chunkSize);
                chunk.MethodTable = methodTable.Value;
                chunk.Size = chunkSize;
                chunk.Count = 1;
                MockMethodDesc md = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
                md.Flags = (ushort)((ushort)MethodClassification.IL | (ushort)MethodDescFlags_1.MethodDescFlags.HasAsyncMethodData);
                md.Slot = 5;
                asyncCovariantForwardingThunkMethod = new TargetPointer(md.Address);
                int asyncDataOffset = (int)(md.Address - chunk.Address) + (int)mdBaseSize;
                helpers.Write(chunk.Memory.Span.Slice(asyncDataOffset, sizeof(uint)), (uint)(RuntimeTypeSystem_1.AsyncMethodFlags_1.Thunk | RuntimeTypeSystem_1.AsyncMethodFlags_1.IsAsyncVariant | RuntimeTypeSystem_1.AsyncMethodFlags_1.CovariantForwardingThunk));
            }
        });

        // Normal IL method: not hidden by any primitive
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(normalMethod);
            Assert.False(rts.IsDiagnosticsHidden(handle));
            Assert.False(rts.IsILStub(handle));
            Assert.Equal(AsyncMethodFlags.None, rts.GetAsyncMethodFlags(handle));
            Assert.False(rts.IsWrapperStub(handle));
            Assert.False(rts.IsDynamicMethod(handle));
        }

        // IL stub: hidden via IsILStub
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(ilStubMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.True(rts.IsILStub(handle));
            Assert.False(rts.IsDynamicMethod(handle));
        }

        // LCG method: not hidden, is LCG
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(lcgMethod);
            Assert.False(rts.IsDiagnosticsHidden(handle));
            Assert.False(rts.IsILStub(handle));
            Assert.Equal(AsyncMethodFlags.None, rts.GetAsyncMethodFlags(handle));
            Assert.False(rts.IsWrapperStub(handle));
            Assert.True(rts.IsDynamicMethod(handle));
        }

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(hiddenLcgMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.True(rts.IsDiagnosticsHiddenLCGMethod(handle));
            Assert.True(rts.IsDynamicMethod(handle));
            Assert.False(rts.IsILStub(handle));
        }

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(hiddenNonLcgMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.False(rts.IsDynamicMethod(handle));
            Assert.False(rts.IsILStub(handle));
        }

        {
            MethodDescHandle handle = rts.GetMethodDescHandle(hiddenILStubMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.False(rts.IsDynamicMethod(handle));
            Assert.True(rts.IsILStub(handle));
        }

        foreach (TargetPointer method in new[]
        {
            normalMethod, ilStubMethod, lcgMethod, hiddenNonLcgMethod, hiddenILStubMethod,
            unboxingStubMethod, instantiatingStubMethod, asyncThunkMethod, asyncNonThunkMethod,
            asyncThunkWithNativeCodeSlotMethod, asyncVariantThunkMethod, asyncReturnDroppingThunkMethod,
        })
        {
            Assert.False(rts.IsDiagnosticsHiddenLCGMethod(rts.GetMethodDescHandle(method)));
        }

        // Unboxing stub: hidden via IsWrapperStub
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(unboxingStubMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.True(rts.IsWrapperStub(handle));
            Assert.False(rts.IsDynamicMethod(handle));
        }

        // Instantiating stub: hidden via IsWrapperStub
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(instantiatingStubMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.True(rts.IsWrapperStub(handle));
            Assert.False(rts.IsDynamicMethod(handle));
        }

        // Async thunk (not variant, not return-dropping): Thunk only
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncThunkMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.Thunk, rts.GetAsyncMethodFlags(handle));
        }

        // Async non-thunk: has async data but no flags set
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncNonThunkMethod);
            Assert.False(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.None, rts.GetAsyncMethodFlags(handle));
        }

        // Async thunk with NativeCodeSlot: Thunk only (verifies offset calculation)
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncThunkWithNativeCodeSlotMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.Thunk, rts.GetAsyncMethodFlags(handle));
        }

        // Async variant thunk (variant, not return-dropping): Thunk | IsAsyncVariant
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncVariantThunkMethod);
            Assert.False(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.Thunk | AsyncMethodFlags.IsAsyncVariant, rts.GetAsyncMethodFlags(handle));
        }

        // Async return-dropping thunk: Thunk | IsAsyncVariant | ReturnDroppingThunk
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncReturnDroppingThunkMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.Thunk | AsyncMethodFlags.IsAsyncVariant | AsyncMethodFlags.ReturnDroppingThunk, rts.GetAsyncMethodFlags(handle));
        }

        // Async covariant forwarding thunk: Thunk | IsAsyncVariant | CovariantForwardingThunk
        {
            MethodDescHandle handle = rts.GetMethodDescHandle(asyncCovariantForwardingThunkMethod);
            Assert.True(rts.IsDiagnosticsHidden(handle));
            Assert.Equal(AsyncMethodFlags.Thunk | AsyncMethodFlags.IsAsyncVariant | AsyncMethodFlags.CovariantForwardingThunk, rts.GetAsyncMethodFlags(handle));
        }
    }

    [Theory]
    [MemberData(nameof(StdArchMethodDescTypeData))]
    public void Validation_NativeCodeSlot_PrecodeFallback(MockTarget.Architecture arch, DataType methodDescType)
    {
        TargetPointer methodDescAddress = TargetPointer.Null;
        TargetCodePointer nativeCode = new TargetCodePointer(0x0789_abc0);
        Mock<IExecutionManager> mockExecutionManager = new();

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.Builder.TargetTestHelpers;
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);
            MethodClassification classification = methodDescType switch
            {
                DataType.MethodDesc => MethodClassification.IL,
                DataType.FCallMethodDesc => MethodClassification.FCall,
                DataType.PInvokeMethodDesc => MethodClassification.PInvoke,
                DataType.EEImplMethodDesc => MethodClassification.EEImpl,
                DataType.ArrayMethodDesc => MethodClassification.Array,
                DataType.InstantiatedMethodDesc => MethodClassification.Instantiated,
                DataType.CLRToCOMCallMethodDesc => MethodClassification.ComInterop,
                DataType.DynamicMethodDesc => MethodClassification.Dynamic,
                _ => throw new ArgumentOutOfRangeException(nameof(methodDescType))
            };

            uint methodDescBaseSize = GetMethodDescBaseSize(methodDescBuilder, methodDescType);
            uint methodDescSize = methodDescBaseSize + methodDescBuilder.NonVtableSlotSize;
            byte chunkSize = (byte)(methodDescSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            ushort flags = (ushort)((ushort)classification | (ushort)MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot);
            MockMethodDesc methodDesc = methodDescType switch
            {
                DataType.InstantiatedMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.InstantiatedMethodDescLayout),
                DataType.DynamicMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout),
                DataType.EEImplMethodDesc or DataType.ArrayMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.StoredSigMethodDescLayout),
                _ => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout),
            };
            methodDesc.Flags = flags;
            methodDesc.Flags3AndTokenRemainder = (ushort)MethodDescFlags_1.MethodDescFlags3.HasStableEntryPoint;
            methodDescAddress = new TargetPointer(methodDesc.Address);
            helpers.WritePointer(
                methodDescBuilder.Builder.BorrowAddressRange(methodDescAddress + methodDescBaseSize, helpers.PointerSize),
                nativeCode);
        }, mockExecutionManager);

        mockExecutionManager.Setup(em => em.GetCodeBlockHandle(nativeCode)).Returns((CodeBlockHandle?)null);
        mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(nativeCode)).Returns(methodDescAddress);

        MethodDescHandle handle = rts.GetMethodDescHandle(methodDescAddress);
        Assert.NotEqual(TargetPointer.Null, handle.Address);

        TargetCodePointer actualNativeCode = rts.GetNativeCode(handle);
        Assert.Equal(nativeCode, actualNativeCode);
    }

    [Theory]
    [MemberData(nameof(StdArchNonFCallMethodDescTypeData))]
    public void Validation_NativeCodeSlot_PrecodeFallback_WrongMethodDesc_Fails(MockTarget.Architecture arch, DataType methodDescType)
    {
        TargetPointer methodDescAddress = TargetPointer.Null;
        TargetCodePointer nativeCode = new TargetCodePointer(0x0789_abc0);
        TargetPointer wrongMethodDescAddress = new TargetPointer(0xDEAD_BEEF);
        Mock<IExecutionManager> mockExecutionManager = new();

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.Builder.TargetTestHelpers;
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);
            MethodClassification classification = methodDescType switch
            {
                DataType.MethodDesc => MethodClassification.IL,
                DataType.FCallMethodDesc => MethodClassification.FCall,
                DataType.PInvokeMethodDesc => MethodClassification.PInvoke,
                DataType.EEImplMethodDesc => MethodClassification.EEImpl,
                DataType.ArrayMethodDesc => MethodClassification.Array,
                DataType.InstantiatedMethodDesc => MethodClassification.Instantiated,
                DataType.CLRToCOMCallMethodDesc => MethodClassification.ComInterop,
                DataType.DynamicMethodDesc => MethodClassification.Dynamic,
                _ => throw new ArgumentOutOfRangeException(nameof(methodDescType))
            };

            uint methodDescBaseSize = GetMethodDescBaseSize(methodDescBuilder, methodDescType);
            uint methodDescSize = methodDescBaseSize + methodDescBuilder.NonVtableSlotSize;
            byte chunkSize = (byte)(methodDescSize / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            ushort flags = (ushort)((ushort)classification | (ushort)MethodDescFlags_1.MethodDescFlags.HasNonVtableSlot);
            MockMethodDesc methodDesc = methodDescType switch
            {
                DataType.InstantiatedMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.InstantiatedMethodDescLayout),
                DataType.DynamicMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.DynamicMethodDescLayout),
                DataType.EEImplMethodDesc or DataType.ArrayMethodDesc => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.StoredSigMethodDescLayout),
                _ => chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout),
            };
            methodDesc.Flags = flags;
            methodDesc.Flags3AndTokenRemainder = (ushort)MethodDescFlags_1.MethodDescFlags3.HasStableEntryPoint;
            methodDescAddress = new TargetPointer(methodDesc.Address);
            helpers.WritePointer(
                methodDescBuilder.Builder.BorrowAddressRange(methodDescAddress + methodDescBaseSize, helpers.PointerSize),
                nativeCode);
        }, mockExecutionManager);

        mockExecutionManager.Setup(em => em.GetCodeBlockHandle(nativeCode)).Returns((CodeBlockHandle?)null);
        mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(nativeCode)).Returns(wrongMethodDescAddress);

        Assert.Throws<ArgumentException>(() => rts.GetMethodDescHandle(methodDescAddress));
    }

    // A populated vtable slot resolves through ExecutionManager.NonVirtualEntry2MethodDesc, as in native
    // MethodTable::GetMethodDescForSlot_NoThrow, whatever kind of entry point the slot holds.
    [Theory]
    [ClassData(typeof(MockTarget.StdArch))]
    public void GetMethodDescForSlot_PopulatedVtableSlot_ResolvesThroughNonVirtualEntry2MethodDesc(MockTarget.Architecture arch)
    {
        TargetCodePointer precodeEntryPoint = new(0x0789_ab00);
        TargetCodePointer jittedEntryPoint = new(0x0789_cd00);
        TargetPointer precodeMethodDesc = new(0x0101_aaa0);
        TargetPointer jittedMethodDesc = new(0x0101_bbb0);
        TargetPointer methodTable = TargetPointer.Null;
        Mock<IExecutionManager> mockExecutionManager = new();
        mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(precodeEntryPoint)).Returns(precodeMethodDesc);
        mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(jittedEntryPoint)).Returns(jittedMethodDesc);

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            MockDescriptors.RuntimeTypeSystem rtsBuilder = methodDescBuilder.RTSBuilder;
            MockEEClass eeClass = rtsBuilder.AddEEClass(string.Empty);
            eeClass.NumNonVirtualSlots = 0;
            MockMethodTable mt = rtsBuilder.AddMethodTableWithVtable(string.Empty, [precodeEntryPoint.Value, jittedEntryPoint.Value]);
            mt.BaseSize = rtsBuilder.Builder.TargetTestHelpers.ObjectBaseSize;
            eeClass.MethodTable = mt.Address;
            mt.EEClassOrCanonMT = eeClass.Address;
            methodTable = mt.Address;
        }, mockExecutionManager);

        ITypeHandle typeHandle = rts.GetTypeHandle(methodTable);
        Assert.Equal(precodeMethodDesc, rts.GetMethodDescForSlot(typeHandle, 0));
        Assert.Equal(jittedMethodDesc, rts.GetMethodDescForSlot(typeHandle, 1));
    }

    public static IEnumerable<object[]> TemporaryEntryPointValidationData()
    {
        foreach (object[] arch in new MockTarget.StdArch())
        {
            foreach (bool portableEntrypoints in new[] { false, true })
            {
                foreach (bool resolvesToSelf in new[] { true, false })
                {
                    yield return [arch[0], portableEntrypoints, resolvesToSelf];
                }
            }
        }
    }

    // ValidateMethodDescPointer requires a MethodDesc's temporary entry point to resolve back to it.
    // Without portable entry points it decodes the precode directly, like the legacy DAC's DacValidateMD
    // (MethodDesc::GetMethodDescFromPrecode), so it does not depend on the ExecutionManager range lookup.
    // With portable entry points no PrecodeStubs contract is advertised and NonVirtualEntry2MethodDesc is used.
    [Theory]
    [MemberData(nameof(TemporaryEntryPointValidationData))]
    public void Validation_TemporaryEntryPoint_MustResolveToMethodDesc(MockTarget.Architecture arch, bool portableEntrypoints, bool resolvesToSelf)
    {
        TargetPointer methodDescAddress = TargetPointer.Null;
        TargetCodePointer temporaryEntryPoint = new(0x0789_abc0);
        TargetPointer otherMethodDesc = new(0xDEAD_BEE0);
        Mock<IExecutionManager> mockExecutionManager = new();
        Mock<IPrecodeStubs> mockPrecodeStubs = new(MockBehavior.Strict);
        Target.TypeInfo codeDataType = default;

        IRuntimeTypeSystem rts = CreateRuntimeTypeSystemContract(arch, methodDescBuilder =>
        {
            TargetTestHelpers helpers = methodDescBuilder.Builder.TargetTestHelpers;
            TargetPointer methodTable = AddMethodTable(methodDescBuilder.RTSBuilder);
            byte chunkSize = (byte)(methodDescBuilder.MethodDescLayout.Size / methodDescBuilder.MethodDescAlignment);
            MockMethodDescChunk chunk = methodDescBuilder.AddMethodDescChunk(string.Empty, chunkSize);
            chunk.MethodTable = methodTable.Value;
            chunk.Size = chunkSize;
            chunk.Count = 1;

            // MethodDescCodeData holds only the temporary entry point here.
            codeDataType = new Target.TypeInfo
            {
                Fields = new Dictionary<string, Target.FieldInfo> { [nameof(Data.MethodDescCodeData.TemporaryEntryPoint)] = new() { Offset = 0 } },
                Size = (uint)helpers.PointerSize,
            };
            MockMemorySpace.HeapFragment codeData = methodDescBuilder.Builder.CreateAllocator(0x0444_0000, 0x0444_1000)
                .Allocate((ulong)helpers.PointerSize, "MethodDescCodeData");
            helpers.WritePointer(codeData.Data.AsSpan(), temporaryEntryPoint);

            MockMethodDesc methodDesc = chunk.GetMethodDescAtChunkIndex(0, methodDescBuilder.MethodDescLayout);
            methodDesc.Flags = (ushort)MethodClassification.IL;
            methodDesc.EntryPointFlags = (byte)MethodDescFlags_1.MethodDescEntryPointFlags.TemporaryEntryPointAssigned;
            methodDesc.CodeData = codeData.Address;
            methodDescAddress = new TargetPointer(methodDesc.Address);
        }, mockExecutionManager, targetBuilder =>
        {
            targetBuilder.AddTypes(new Dictionary<DataType, Target.TypeInfo> { [DataType.MethodDescCodeData] = codeDataType });
            if (!portableEntrypoints)
                targetBuilder.AddMockContract(mockPrecodeStubs);
        });

        TargetPointer resolved = resolvesToSelf ? methodDescAddress : otherMethodDesc;
        if (portableEntrypoints)
        {
            mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(temporaryEntryPoint)).Returns(resolved);
        }
        else
        {
            // The ExecutionManager reports nothing for this address (for example, its range section is not in a
            // minidump); validation must still succeed through the precode.
            mockExecutionManager.Setup(em => em.NonVirtualEntry2MethodDesc(temporaryEntryPoint)).Returns(TargetPointer.Null);
            mockPrecodeStubs.Setup(p => p.GetMethodDescFromStubAddress(temporaryEntryPoint)).Returns(resolved);
        }

        if (resolvesToSelf)
        {
            Assert.Equal(methodDescAddress, rts.GetMethodDescHandle(methodDescAddress).Address);
        }
        else
        {
            Assert.Throws<ArgumentException>(() => rts.GetMethodDescHandle(methodDescAddress));
        }
    }

    private static TargetPointer AddMethodTable(MockDescriptors.RuntimeTypeSystem rtsBuilder, ushort numVirtuals = 5)
    {
        MockEEClass eeClass = rtsBuilder.AddEEClass(string.Empty);
        eeClass.NumMethods = 2;
        eeClass.NumNonVirtualSlots = 1;

        MockMethodTable methodTable = rtsBuilder.AddMethodTable(string.Empty);
        methodTable.BaseSize = rtsBuilder.Builder.TargetTestHelpers.ObjectBaseSize;
        methodTable.NumVirtuals = numVirtuals;

        eeClass.MethodTable = methodTable.Address;
        methodTable.EEClassOrCanonMT = eeClass.Address;
        return methodTable.Address;
    }

    private static TargetPointer GetTypeDescHandlePointer(TargetPointer addr)
        => addr | (ulong)RuntimeTypeSystem_1.TypeHandleBits.TypeDesc;
}
