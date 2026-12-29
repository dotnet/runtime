// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Reflection;
using Microsoft.Diagnostics.DataContractReader.Data;
using Microsoft.Diagnostics.DataContractReader.Data.GeneratorTests;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.DataGeneratorTests;

/// <summary>
/// End-to-end tests for the IData source generator's emitted code. Test types
/// live in <see cref="TestNative"/> et al; <see cref="TestTarget"/> provides a
/// minimal Target subclass that doesn't depend on the production cdac mocking
/// framework.
/// </summary>
public class DataGeneratorTests
{
    // --- Helpers -----------------------------------------------------

    private const ulong InstanceAddr = 0x1000;

    private static byte[] U32(uint value) => BitConverter.GetBytes(value);
    private static byte[] U64(ulong value) => BitConverter.GetBytes(value);

    private static T Materialize<T>(TestTarget target, ulong address) where T : IData<T>
        => target.ProcessedData.GetOrAdd<T>(new TargetPointer(address));

    private static DataDescriptorDependencyAttribute[] Dependencies(MemberInfo member) =>
        member.GetCustomAttributes<DataDescriptorDependencyAttribute>().ToArray();

    private static bool UsesTypeSize(MemberInfo member) =>
        member.GetCustomAttribute<UsesDataDescriptorTypeSizeAttribute>() is not null;

    [Fact]
    public void GeneratedPropertiesDeclareDescriptorDependencies()
    {
        PropertyInfo field = typeof(TestNative).GetProperty(nameof(TestNative.A))!;
        Assert.Equal(
            [(FieldName: "A", NativeType: "uint32")],
            Dependencies(field).Select(attribute => (attribute.FieldName, attribute.NativeType)));
        Assert.False(UsesTypeSize(field));

        PropertyInfo alias = typeof(TestNativeAlias).GetProperty(nameof(TestNativeAlias.A))!;
        Assert.Equal(
            [(FieldName: "A", NativeType: "uint32")],
            Dependencies(alias).Select(attribute => (attribute.FieldName, attribute.NativeType)));

        PropertyInfo address = typeof(TestFieldAddr).GetProperty(nameof(TestFieldAddr.AnchorAddress))!;
        Assert.Equal(
            [(FieldName: "Anchor", NativeType: "pointer")],
            Dependencies(address).Select(attribute => (attribute.FieldName, attribute.NativeType)));

        PropertyInfo instanceData =
            typeof(TestInstanceDataStart).GetProperty(nameof(TestInstanceDataStart.Data))!;
        Assert.Empty(Dependencies(instanceData));
        Assert.True(UsesTypeSize(instanceData));

        PropertyInfo rawOffset = typeof(TestRawOffset).GetProperty(nameof(TestRawOffset.Value))!;
        Assert.Empty(Dependencies(rawOffset));
        Assert.False(UsesTypeSize(rawOffset));
    }

    [Fact]
    public void GeneratedHelpersDeclareDescriptorDependencies()
    {
        MethodInfo getSize = typeof(TestNative).GetMethod(nameof(TestNative.GetSize))!;
        Assert.Empty(Dependencies(getSize));
        Assert.True(UsesTypeSize(getSize));

        MethodInfo getOffset = typeof(TestNative).GetMethod(nameof(TestNative.GetAOffset))!;
        Assert.Equal(
            [(FieldName: "A", NativeType: "uint32")],
            Dependencies(getOffset).Select(attribute => (attribute.FieldName, attribute.NativeType)));

        MethodInfo write = typeof(TestWriteNative).GetMethod(nameof(TestWriteNative.WriteFlags))!;
        Assert.Equal(
            [(FieldName: "Flags", NativeType: "uint32")],
            Dependencies(write).Select(attribute => (attribute.FieldName, attribute.NativeType)));

        MethodInfo rawOffset =
            typeof(TestRawOffset).GetMethod(nameof(TestRawOffset.GetValueOffset))!;
        Assert.Empty(Dependencies(rawOffset));
        Assert.False(UsesTypeSize(rawOffset));
    }

    [Fact]
    public void ReadAllFieldsDeclaresGeneratedPropertyDependencies()
    {
        MethodInfo readAllFields = typeof(TestNative).GetMethod(
            "ReadAllFields",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.Equal(
            [
                (FieldName: "A", NativeType: "uint32"),
                (FieldName: "B", NativeType: "pointer"),
            ],
            Dependencies(readAllFields)
                .Select(attribute => (attribute.FieldName, attribute.NativeType)));
        Assert.False(UsesTypeSize(readAllFields));
    }

    [Fact]
    public void ReadAllFieldsWithCustomInitHasNoShortCircuitingDependencies()
    {
        MethodInfo readAllFields = typeof(TestCustomInit).GetMethod(
            "ReadAllFields",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.Empty(Dependencies(readAllFields));
        Assert.False(UsesTypeSize(readAllFields));
    }

    [Fact]
    public void ReadAllFields_UnmappedMemoryThrowsVirtualReadException()
    {
        TestTarget target = new TestTarget()
            .AddNativeType("TestNative", size: 16, ("A", 0), ("B", 8))
            .Allocate(InstanceAddr, 4, (0, U32(1u))); // B at offset 8 is unmapped

        TestNative t = Materialize<TestNative>(target, InstanceAddr);
        Assert.Throws<VirtualReadException>(() => t.ReadAllFields());
    }

    [Fact]
    public void CustomInitNamesInitializerWithDependencyMetadata()
    {
        PropertyInfo property = typeof(TestCustomInit).GetProperty(nameof(TestCustomInit.Doubled))!;
        CustomInitAttribute customInit = property.GetCustomAttribute<CustomInitAttribute>()!;
        Assert.Equal("InitDoubled", customInit.MethodName);

        MethodInfo initializer = typeof(TestCustomInit).GetMethod(
            "InitDoubled",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(
            [(FieldName: "CustomValue", NativeType: "uint32", TypeName: "CustomDescriptor")],
            Dependencies(initializer)
                .Select(attribute => (attribute.FieldName, attribute.NativeType, attribute.TypeName)));
        Assert.True(UsesTypeSize(initializer));
    }

    // ================================================================
    // Single-source baselines
    // ================================================================

    [Fact]
    public void Native_Baseline_Reads()
    {
        TestTarget target = new TestTarget()
            .AddNativeType("TestNative", size: 16,
                ("A", 0),
                ("B", 8))
            .Allocate(InstanceAddr, 16,
                (0, U32(42)),
                (8, U64(0xDEAD_BEEFul)));

        TestNative t = Materialize<TestNative>(target, InstanceAddr);

        Assert.Equal(42u, t.A);
        Assert.Equal((TargetPointer)0xDEAD_BEEFul, t.B);
        Assert.Equal((TargetPointer)InstanceAddr, t.Address);
    }

    [Fact]
    public void GetSize_UsesNativeLayoutSize()
    {
        var target = new TestTarget()
            .AddNativeType("TestCross", size: 16, ("A", 0), ("B", 8))
            .AddManagedType("Test.Cross", size: 32, ("A", 16), ("B", 20));

        Assert.Equal(16u, TestCross.GetSize(target));
        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
    }

    [Fact]
    public void GetSize_NativeSizeAbsent_DoesNotFallBackToManaged()
    {
        var target = new TestTarget()
            .AddNativeType("TestCross", size: null, ("A", 0))
            .AddManagedType("Test.Cross", size: 32, ("A", 16));

        Assert.Throws<InvalidOperationException>(() => TestCross.GetSize(target));
        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
    }

    [Fact]
    public void GetSize_ThrowsWhenNoLayoutHasSize()
    {
        var target = new TestTarget();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => TestNative.GetSize(target));

        Assert.Equal("No layout source has a known instance size.", exception.Message);
    }

    [Fact]
    public void GetFieldOffset_UsesResolvedFieldName()
    {
        var target = new TestTarget()
            .AddNativeType("TestNativeAlias", size: 4, ("A_old", 12));

        Assert.Equal(12, TestNativeAlias.GetAOffset(target));
    }

    [Fact]
    public void GetFieldOffset_UsesManagedFallback()
    {
        var target = new TestTarget()
            .AddManagedType("Test.FieldAddr", size: 16, ("A", 4), ("Anchor", 8));

        Assert.Equal(8, TestFieldAddr.GetAnchorAddressOffset(target));
    }

    [Fact]
    public void GetFieldOffset_ThrowsWhenFieldIsMissing()
    {
        var target = new TestTarget()
            .AddNativeType("TestNative", size: 16);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => TestNative.GetAOffset(target));

        Assert.Equal("Field not found in any layout (names=[A]).", exception.Message);
    }

    [Fact]
    public void Managed_Baseline_Reads()
    {
        var target = new TestTarget()
            .AddManagedType("Test.Managed.Ref", size: 4, ("_a", 0))
            .Allocate(InstanceAddr, 4, (0, U32(0xABCDu)));

        TestManagedRef t = Materialize<TestManagedRef>(target, InstanceAddr);

        Assert.Equal(0xABCDu, t.A);
    }

    // ================================================================
    // Whole-layout selection (native preferred over managed)
    // ================================================================

    [Fact]
    public void Cross_NativeAvailableHasField_UsesNative()
    {
        // Both sources have the same field names; native should win.
        var target = new TestTarget()
            .AddNativeType("TestCross", size: 16, ("A", 0), ("B", 8))
            .AddManagedType("Test.Cross", size: 32, ("A", 16), ("B", 20))
            .Allocate(InstanceAddr, 16,
                (0, U32(0xAAAAu)),
                (8, U64(0xBBBBu)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Equal(0xAAAAu, t.A); // native won
    }

    [Fact]
    public void Cross_NativeMissingField_DoesNotFallBackToManaged()
    {
        var target = new TestTarget()
            .AddNativeType("TestCross", size: 20, ("B", 12))
            .AddManagedType("Test.Cross", size: 8, ("A", 0), ("B", 4))
            .Allocate(InstanceAddr, 20,
                (0, U32(0xCAFEu)),
                (12, U64(0x4444u)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Throws<InvalidOperationException>(() => TestCross.GetAOffset(target));
        Assert.Throws<InvalidOperationException>(() => t.A);
        Assert.Equal((TargetPointer)0x4444u, t.B);
        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
    }

    [Theory]
    [InlineData("TestCross")]
    [InlineData("Test.Cross")]
    public void Cross_NativeTypeAlias_TakesPrecedenceOverManaged(string nativeTypeName)
    {
        var target = new TestTarget()
            .AddNativeType(nativeTypeName, size: 16, ("A", 0), ("B", 8))
            .AddManagedType("TestCross", size: 32, ("A", 16), ("B", 24))
            .Allocate(InstanceAddr, 32, (0, U32(42u)), (8, U64(0x1234u)), (16, U32(99u)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Equal(42u, t.A);
        Assert.Equal((TargetPointer)0x1234u, t.B);
        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
    }

    [Fact]
    public void Cross_ManagedTypeAlias_DoesNotMixLayouts()
    {
        var target = new TestTarget()
            .AddManagedType("TestCross", size: 4, ("A", 0))
            .AddManagedType("Test.Cross", size: 16, ("A", 0), ("B", 8))
            .Allocate(InstanceAddr, 16, (0, U32(42u)), (8, U64(0x1234u)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
        Assert.Equal(42u, t.A);
        Assert.Throws<InvalidOperationException>(() => t.B);
        Assert.Equal("TestCross", Assert.Single(target.ManagedTypeSourceMock.Invocations).Arguments[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Managed_LayoutResolution_IsLazyAndMemoized(bool typeExists)
    {
        var target = new TestTarget().Allocate(InstanceAddr, 4, (0, U32(42u)));
        if (typeExists)
            target.AddManagedType("Test.Managed.Ref", size: 4, ("_a", 0));

        TestManagedRef t = Materialize<TestManagedRef>(target, InstanceAddr);

        Assert.Empty(target.ManagedTypeSourceMock.Invocations);
        for (int i = 0; i < 2; i++)
        {
            if (typeExists)
                Assert.Equal(42u, t.A);
            else
                Assert.Throws<InvalidOperationException>(() => t.A);
        }
        Assert.Single(target.ManagedTypeSourceMock.Invocations);
    }

    [Fact]
    public void Cross_NativeDescriptorAbsent_UsesManaged()
    {
        // Only managed registered.
        var target = new TestTarget()
            .AddManagedType("Test.Cross", size: 12, ("A", 0), ("B", 4))
            .Allocate(InstanceAddr, 12,
                (0, U32(0xDEEDu)),
                (4, U64(0xFEEDu)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Equal(0xDEEDu, t.A);
        Assert.Equal((TargetPointer)0xFEEDu, t.B);
    }

    [Fact]
    public void Cross_BothMissingField_ThrowsOnRead()
    {
        // Neither source has "A". Construction succeeds (lazy); the read throws
        // the same exception the eager path threw, just deferred to first access.
        var target = new TestTarget()
            .AddNativeType("TestCross", size: 16, ("B", 8))
            .AddManagedType("Test.Cross", size: 8, ("B", 0))
            .Allocate(InstanceAddr, 32);

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Throws<InvalidOperationException>(() => t.A);
    }

    [Fact]
    public void MissingField_ConstructionSucceeds_OtherFieldsReadable()
    {
        // The descriptor omits "A" but has "B". Constructing the object must
        // not throw (versioning: an absent field only fails when read), and the
        // present field "B" must still be readable.
        var target = new TestTarget()
            .AddNativeType("TestCross", size: 16, ("B", 8))
            .AddManagedType("Test.Cross", size: 16, ("B", 8))
            .Allocate(InstanceAddr, 16, (8, U64(0x1234u)));

        TestCross t = Materialize<TestCross>(target, InstanceAddr);

        Assert.Equal((TargetPointer)0x1234u, t.B);              // present field reads fine
        Assert.Throws<InvalidOperationException>(() => t.A);    // absent field fails on read
    }

    // ================================================================
    // Name fallback (multiple candidate names tried in order)
    // ================================================================

    [Fact]
    public void Native_AliasFallback()
    {
        // Primary "A" missing; alias "A_old" present.
        var target = new TestTarget()
            .AddNativeType("TestNativeAlias", size: 4, ("A_old", 0))
            .Allocate(InstanceAddr, 4, (0, U32(99u)));

        TestNativeAlias t = Materialize<TestNativeAlias>(target, InstanceAddr);

        Assert.Equal(99u, t.A);
    }

    [Fact]
    public void Managed_AliasFallback()
    {
        // Primary "_a" missing; alias "_a_old" present.
        var target = new TestTarget()
            .AddManagedType("Test.ManagedAlias", size: 4, ("_a_old", 0))
            .Allocate(InstanceAddr, 4, (0, U32(123u)));

        TestManagedAlias t = Materialize<TestManagedAlias>(target, InstanceAddr);

        Assert.Equal(123u, t.A);
    }

    [Fact]
    public void Cross_NativeAliasOnly()
    {
        // Native has only the alias "A_old"; managed not registered.
        var target = new TestTarget()
            .AddNativeType("TestCrossAlias", size: 4, ("A_old", 0))
            .Allocate(InstanceAddr, 4, (0, U32(0x1111u)));

        TestCrossAlias t = Materialize<TestCrossAlias>(target, InstanceAddr);

        Assert.Equal(0x1111u, t.A);
    }

    [Fact]
    public void Cross_ManagedAliasOnly()
    {
        // No native descriptor; managed has only the alias "_a_old".
        var target = new TestTarget()
            .AddManagedType("Test.CrossAlias", size: 4, ("_a_old", 0))
            .Allocate(InstanceAddr, 4, (0, U32(0x2222u)));

        TestCrossAlias t = Materialize<TestCrossAlias>(target, InstanceAddr);

        Assert.Equal(0x2222u, t.A);
    }

    // ================================================================
    // Writable
    // ================================================================

    [Fact]
    public void WriteNative_RoundTrip()
    {
        var target = new TestTarget()
            .AddNativeType("TestWriteNative", size: 4, ("Flags", 0))
            .Allocate(InstanceAddr, 4, (0, U32(1u)));

        TestWriteNative t = Materialize<TestWriteNative>(target, InstanceAddr);
        Assert.Equal(1u, t.Flags);

        t.WriteFlags(0xFEED_FACEu);

        Assert.Equal(0xFEED_FACEu, t.Flags);
        Assert.Equal(0xFEED_FACEu, BitConverter.ToUInt32(target.Bytes(InstanceAddr)));
    }

    [Fact]
    public void WriteManaged_RoundTrip()
    {
        var target = new TestTarget()
            .AddManagedType("Test.WriteManaged", size: 4, ("_flags", 0))
            .Allocate(InstanceAddr, 4, (0, U32(1u)));

        TestWriteManaged t = Materialize<TestWriteManaged>(target, InstanceAddr);

        t.WriteFlags(0xABCDu);

        Assert.Equal(0xABCDu, t.Flags);
        Assert.Equal(0xABCDu, BitConverter.ToUInt32(target.Bytes(InstanceAddr)));
    }

    [Fact]
    public void WriteCross_NativeResolves_WritesNative()
    {
        var target = new TestTarget()
            .AddNativeType("TestWriteCross", size: 8, ("Flags", 0))
            .AddManagedType("Test.WriteCross", size: 4, ("Flags", 4))
            .Allocate(InstanceAddr, 8, (0, U32(0u)), (4, U32(0u)));

        TestWriteCross t = Materialize<TestWriteCross>(target, InstanceAddr);
        t.WriteFlags(0x33u);

        Assert.Equal(0x33u, BitConverter.ToUInt32(target.Bytes(InstanceAddr).Slice(0, 4)));
        Assert.Equal(0u, BitConverter.ToUInt32(target.Bytes(InstanceAddr).Slice(4, 4)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteCross_UsesManagedOnlyWhenNativeDescriptorAbsent(bool nativeDescriptorPresent)
    {
        var target = new TestTarget()
            .AddManagedType("Test.WriteCross", size: 4, ("Flags", 4))
            .Allocate(InstanceAddr, 8, (4, U32(0u)));

        if (nativeDescriptorPresent)
            target.AddNativeType("TestWriteCross", size: 8);

        TestWriteCross t = Materialize<TestWriteCross>(target, InstanceAddr);
        if (nativeDescriptorPresent)
        {
            Assert.Throws<InvalidOperationException>(() => t.WriteFlags(0x44u));
            Assert.Equal(0u, BitConverter.ToUInt32(target.Bytes(InstanceAddr).Slice(4, 4)));
            Assert.Empty(target.ManagedTypeSourceMock.Invocations);
            return;
        }

        t.WriteFlags(0x44u);

        Assert.Equal(0x44u, BitConverter.ToUInt32(target.Bytes(InstanceAddr).Slice(4, 4)));
    }

    // ================================================================
    // Optional T?
    // ================================================================

    [Fact]
    public void Optional_FieldPresent_ReturnsValue()
    {
        var target = new TestTarget()
            .AddNativeType("TestOptional", size: 8, ("Required", 0), ("Optional", 4))
            .Allocate(InstanceAddr, 8, (0, U32(1u)), (4, U32(2u)));

        TestOptional t = Materialize<TestOptional>(target, InstanceAddr);

        Assert.Equal(1u, t.Required);
        Assert.Equal(2u, t.Optional);
    }

    [Fact]
    public void Optional_FieldAbsent_ReturnsNull()
    {
        var target = new TestTarget()
            .AddNativeType("TestOptional", size: 4, ("Required", 0))
            .Allocate(InstanceAddr, 4, (0, U32(5u)));

        TestOptional t = Materialize<TestOptional>(target, InstanceAddr);

        Assert.Equal(5u, t.Required);
        Assert.Null(t.Optional);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Optional_UsesManagedOnlyWhenNativeDescriptorAbsent(bool nativeDescriptorPresent)
    {
        var target = new TestTarget()
            .AddManagedType("TestOptional", size: 8, ("Required", 0), ("Optional", 4))
            .Allocate(InstanceAddr, 8, (0, U32(5u)), (4, U32(9u)));

        if (nativeDescriptorPresent)
            target.AddNativeType("TestOptional", size: 4, ("Required", 0));

        TestOptional t = Materialize<TestOptional>(target, InstanceAddr);

        t.ReadAllFields();
        Assert.Equal(5u, t.Required);
        Assert.Equal(nativeDescriptorPresent ? null : (uint?)9u, t.Optional);
        if (nativeDescriptorPresent)
            Assert.Empty(target.ManagedTypeSourceMock.Invocations);
    }

    // ================================================================
    // CustomInit -- author-provided lazy initializer
    // ================================================================

    [Fact]
    public void CustomInit_ComputesLazilyAndMemoizes()
    {
        TestTarget target = new TestTarget()
            .AddNativeType("TestCustomInit", size: 4, ("Raw", 0))
            .Allocate(InstanceAddr, 4, (0, U32(21u)));

        TestCustomInit.InitDoubledCallCount = 0;
        TestCustomInit t = Materialize<TestCustomInit>(target, InstanceAddr);

        // Constructing does not run the initializer (it is lazy).
        Assert.Equal(0, TestCustomInit.InitDoubledCallCount);

        Assert.Equal(42u, t.Doubled);
        Assert.Equal(1, TestCustomInit.InitDoubledCallCount);

        // Second access is memoized -- the initializer does not run again.
        Assert.Equal(42u, t.Doubled);
        Assert.Equal(1, TestCustomInit.InitDoubledCallCount);
    }

    // ================================================================
    // FieldAddress under fallback
    // ================================================================

    [Fact]
    public void FieldAddress_NativeResolves()
    {
        var target = new TestTarget()
            .AddNativeType("TestFieldAddr", size: 16, ("A", 0), ("Anchor", 12))
            .Allocate(InstanceAddr, 16, (0, U32(1u)));

        TestFieldAddr t = Materialize<TestFieldAddr>(target, InstanceAddr);

        Assert.Equal((TargetPointer)(InstanceAddr + 12), t.AnchorAddress);
    }

    [Fact]
    public void FieldAddress_ManagedResolves()
    {
        var target = new TestTarget()
            .AddManagedType("Test.FieldAddr", size: 16, ("A", 0), ("Anchor", 12))
            .Allocate(InstanceAddr, 16, (0, U32(1u)));

        TestFieldAddr t = Materialize<TestFieldAddr>(target, InstanceAddr);

        Assert.Equal((TargetPointer)(InstanceAddr + 12), t.AnchorAddress);
    }

    [Fact]
    public void FieldAddress_OptionalPresent()
    {
        var target = new TestTarget()
            .AddNativeType("TestOptionalFieldAddr", size: 8, ("Required", 0), ("OptionalAddress", 4))
            .Allocate(InstanceAddr, 8, (0, U32(7u)));

        TestOptionalFieldAddr t = Materialize<TestOptionalFieldAddr>(target, InstanceAddr);

        Assert.Equal(7u, t.Required);
        Assert.Equal((TargetPointer)(InstanceAddr + 4), t.OptionalAddress);
    }

    [Fact]
    public void FieldAddress_OptionalAbsent()
    {
        var target = new TestTarget()
            .AddNativeType("TestOptionalFieldAddr", size: 4, ("Required", 0))
            .Allocate(InstanceAddr, 4, (0, U32(9u)));

        TestOptionalFieldAddr t = Materialize<TestOptionalFieldAddr>(target, InstanceAddr);

        Assert.Equal(9u, t.Required);
        Assert.Null(t.OptionalAddress);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldAddress_UsesManagedOnlyWhenNativeDescriptorAbsent(bool nativeDescriptorPresent)
    {
        var target = new TestTarget()
            .AddManagedType("TestOptionalFieldAddr", size: 8, ("Required", 0), ("OptionalAddress", 4))
            .Allocate(InstanceAddr, 8, (0, U32(7u)));

        if (nativeDescriptorPresent)
            target.AddNativeType("TestOptionalFieldAddr", size: 4, ("Required", 0));

        TestOptionalFieldAddr t = Materialize<TestOptionalFieldAddr>(target, InstanceAddr);

        t.ReadAllFields();
        Assert.Equal(nativeDescriptorPresent ? null : (TargetPointer?)(InstanceAddr + 4), t.OptionalAddress);
        if (nativeDescriptorPresent)
        {
            Assert.Throws<InvalidOperationException>(() => TestOptionalFieldAddr.GetOptionalAddressOffset(target));
            Assert.Empty(target.ManagedTypeSourceMock.Invocations);
        }
        else
        {
            Assert.Equal(4, TestOptionalFieldAddr.GetOptionalAddressOffset(target));
        }
    }

    // ================================================================
    // UsePropertyName = false
    // ================================================================

    [Fact]
    public void UsePropertyName_False_OnlyExplicitNamesUsed()
    {
        var target = new TestTarget()
            .AddNativeType("TestNoPropertyName", size: 4, ("m_flags", 0))
            .Allocate(InstanceAddr, 4, (0, U32(0xBEEFu)));

        TestNoPropertyName t = Materialize<TestNoPropertyName>(target, InstanceAddr);

        Assert.Equal(0xBEEFu, t.Flags);
    }

    [Fact]
    public void UsePropertyName_False_PropertyNameNotUsed()
    {
        var target = new TestTarget()
            .AddNativeType("TestNoPropertyName", size: 4, ("Flags", 0))
            .Allocate(InstanceAddr, 4, (0, U32(0xBEEFu)));

        TestNoPropertyName t = Materialize<TestNoPropertyName>(target, InstanceAddr);

        Assert.Throws<InvalidOperationException>(() => t.Flags);
    }

    // ================================================================
    // DataPointer (IData<T> with Pointer = true)
    // ================================================================

    [Fact]
    public void DataPointer_ReadsPointerThenMaterializesIData()
    {
        const ulong innerAddr = 0x2000;
        var target = new TestTarget()
            .AddNativeType("TestDataPointer", size: 8, ("Inner", 0))
            .AddNativeType("TestNative", size: 16, ("A", 0), ("B", 8))
            .Allocate(InstanceAddr, 8, (0, U64(innerAddr)))
            .Allocate(innerAddr, 16, (0, U32(42u)), (8, U64(0xCAFEul)));

        TestDataPointer t = Materialize<TestDataPointer>(target, InstanceAddr);

        Assert.NotNull(t.Inner);
        Assert.Equal(42u, t.Inner.A);
        Assert.Equal((TargetPointer)0xCAFEul, t.Inner.B);
    }

    // ================================================================
    // Static field accessors (native globals + managed fallback)
    // ================================================================

    [Fact]
    public void StaticAddress_NativeGlobal_Resolves()
    {
        const ulong slotAddr = 0x5000;
        var target = new TestTarget()
            .AddNativeType("TestStaticAddr", size: 0)
            .AddGlobal("TestStaticAddr.s_instance", slotAddr);

        TargetPointer result = TestStaticAddr.Instance(target);

        Assert.Equal((TargetPointer)slotAddr, result);
    }

    [Fact]
    public void StaticAddress_ManagedFallback_Resolves()
    {
        const ulong slotAddr = 0x6000;
        var target = new TestTarget()
            .AddManagedStaticField("Test.StaticAddr", "s_instance", slotAddr);

        TargetPointer result = TestStaticAddr.Instance(target);

        Assert.Equal((TargetPointer)slotAddr, result);
    }

    [Fact]
    public void StaticAddress_NativeGlobalTakesPrecedence()
    {
        const ulong nativeAddr = 0x7000;
        const ulong managedAddr = 0x8000;
        var target = new TestTarget()
            .AddNativeType("TestStaticAddr", size: 0)
            .AddGlobal("TestStaticAddr.s_instance", nativeAddr)
            .AddManagedStaticField("Test.StaticAddr", "s_instance", managedAddr);

        TargetPointer result = TestStaticAddr.Instance(target);

        Assert.Equal((TargetPointer)nativeAddr, result);
    }

    [Fact]
    public void StaticReference_NativeGlobal_DereferencesSlot()
    {
        const ulong slotAddr = 0x9000;
        const ulong objAddr = 0xBEEF;
        var target = new TestTarget()
            .AddNativeType("TestStaticRef", size: 0)
            .AddGlobal("TestStaticRef.s_cache", slotAddr)
            .Allocate(slotAddr, 8, (0, U64(objAddr)));

        TargetPointer? result = TestStaticRef.Cache(target);

        Assert.Equal((TargetPointer)objAddr, result);
    }

    [Fact]
    public void StaticReference_NoGlobalOrManaged_ReturnsNull()
    {
        var target = new TestTarget()
            .AddNativeType("TestStaticRef", size: 0);

        TargetPointer? result = TestStaticRef.Cache(target);

        Assert.Null(result);
    }

}
