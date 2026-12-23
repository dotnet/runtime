// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.DumpTests;

/// <summary>
/// Dump-based integration tests for DacDbiImpl loader, assembly, and module methods.
/// Uses the StackRefs debuggee (full dump).
/// </summary>
public class DacDbiLoaderDumpTests : DumpTestBase
{
    protected override string DebuggeeName => "StackRefs";
    private DacDbiImpl CreateDacDbi() => new DacDbiImpl(Target, legacyObj: null, new());

    private IEnumerable<ModuleHandle> GetAllModules()
    {
        ILoader loader = Target.Contracts.Loader;
        TargetPointer appDomainPtr = Target.ReadGlobalPointer(Constants.Globals.AppDomain);
        ulong appDomain = Target.ReadPointer(appDomainPtr);
        return loader.GetModuleHandles(new TargetPointer(appDomain),
            AssemblyIterationFlags.IncludeLoaded | AssemblyIterationFlags.IncludeExecution);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public void GetAppDomainFullName_ReturnsNonEmpty(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        TargetPointer appDomainPtr = Target.ReadGlobalPointer(Constants.Globals.AppDomain);
        ulong appDomain = Target.ReadPointer(appDomainPtr);

        using var holder = new NativeStringHolder();
        int hr = dbi.GetAppDomainFullName(appDomain, holder.Ptr);
        Assert.Equal(System.HResults.S_OK, hr);
        Assert.False(string.IsNullOrEmpty(holder.Value), "AppDomain name should not be empty");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetModuleForAssembly_ReturnsExpectedModule(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        ILoader loader = Target.Contracts.Loader;

        bool testedAtLeastOne = false;
        foreach (ModuleHandle module in GetAllModules())
        {
            TargetPointer assemblyPtr = loader.GetAssembly(module);
            TargetPointer expectedModulePtr = loader.GetModule(module);
            bool expectedIsLoaded = loader.IsAssemblyLoaded(module);

            ulong resultModule = default;
            Interop.BOOL resultIsLoaded = default;
            int hr = dbi.GetModuleForAssembly(assemblyPtr.Value, new(ref resultModule), new(ref resultIsLoaded));
            Assert.Equal(System.HResults.S_OK, hr);
            Assert.NotEqual(0UL, resultModule);
            Assert.Equal(expectedModulePtr.Value, resultModule);
            Assert.Equal(expectedIsLoaded ? Interop.BOOL.TRUE : Interop.BOOL.FALSE, resultIsLoaded);
            testedAtLeastOne = true;
        }
        Assert.True(testedAtLeastOne, "Expected at least one module in the dump");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetModuleForAssembly_InvalidAssembly(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        ulong resultModule = ulong.MaxValue;
        Interop.BOOL resultIsLoaded = Interop.BOOL.TRUE;
        int hr = dbi.GetModuleForAssembly(0, new(ref resultModule), new(ref resultIsLoaded));
        Assert.NotEqual(System.HResults.S_OK, hr);
        Assert.Equal(0UL, resultModule);
        Assert.Equal(Interop.BOOL.FALSE, resultIsLoaded);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetAssemblyFromModule_RoundtripsWithGetModuleForAssembly(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        ILoader loader = Target.Contracts.Loader;

        bool testedAtLeastOne = false;
        foreach (ModuleHandle module in GetAllModules())
        {
            TargetPointer expectedAssemblyPtr = loader.GetAssembly(module);
            TargetPointer modulePtr = loader.GetModule(module);

            ulong resultAssembly = default;
            int hr = dbi.GetAssemblyFromModule(modulePtr.Value, new(ref resultAssembly));
            Assert.Equal(System.HResults.S_OK, hr);
            Assert.Equal(expectedAssemblyPtr.Value, resultAssembly);

            // Roundtrip: feeding the assembly back into GetModuleForAssembly should
            // produce the original module pointer.
            ulong roundtripModule = default;
            Interop.BOOL roundtripIsLoaded = default;
            hr = dbi.GetModuleForAssembly(resultAssembly, new(ref roundtripModule), new(ref roundtripIsLoaded));
            Assert.Equal(System.HResults.S_OK, hr);
            Assert.Equal(modulePtr.Value, roundtripModule);

            testedAtLeastOne = true;
        }
        Assert.True(testedAtLeastOne, "Expected at least one module in the dump");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetAssemblyFromModule_InvalidModule(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        ulong resultAssembly = ulong.MaxValue;
        int hr = dbi.GetAssemblyFromModule(0, new(ref resultAssembly));
        Assert.NotEqual(System.HResults.S_OK, hr);
        Assert.Equal(0UL, resultAssembly);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetTypeHandle_ReturnsMethodTableForTypeDef(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        IRuntimeTypeSystem rts = Target.Contracts.RuntimeTypeSystem;

        // Get the well-known System.Object MethodTable
        TargetPointer objectMTGlobal = Target.ReadGlobalPointer("ObjectMethodTable");
        TargetPointer objectMT = Target.ReadPointer(objectMTGlobal);
        ITypeHandle objectHandle = rts.GetTypeHandle(objectMT);

        // Get its TypeDef token and module pointer
        uint token = rts.GetTypeDefToken(objectHandle);
        Assert.Equal(0x02000000u, token & 0xFF000000u);

        TargetPointer modulePtr = rts.GetModule(objectHandle);
        Assert.NotEqual(TargetPointer.Null, modulePtr);

        // DacDbi GetTypeHandle should resolve the same token back to the same MethodTable
        ulong result = default;
        int hr = dbi.GetTypeHandle(modulePtr.Value, token, new(ref result));
        Assert.Equal(System.HResults.S_OK, hr);
        Assert.Equal(objectMT.Value, result);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetModuleData_ReturnsValidFields(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        ILoader loader = Target.Contracts.Loader;

        bool testedAtLeastOne = false;
        foreach (ModuleHandle module in GetAllModules())
        {
            TargetPointer moduleAddr = loader.GetModule(module);

            DacDbiModuleInfo data = default;
            int hr = dbi.GetModuleData(moduleAddr, new(ref data));
            Assert.Equal(System.HResults.S_OK, hr);

            Assert.NotEqual(0UL, data.vmAssembly);
            Assert.NotEqual(0UL, data.vmPEAssembly);

            if (data.fIsDynamic == Interop.BOOL.FALSE && data.fInMemory == Interop.BOOL.FALSE)
            {
                Assert.NotEqual(0UL, data.pPEBaseAddress);
                Assert.NotEqual(0u, data.nPESize);
            }

            testedAtLeastOne = true;
        }
        Assert.True(testedAtLeastOne, "Expected at least one module in the dump");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public void GetModuleSimpleName_ReturnsNonEmpty(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        ILoader loader = Target.Contracts.Loader;

        bool testedAtLeastOne = false;
        foreach (ModuleHandle module in GetAllModules())
        {
            TargetPointer moduleAddr = loader.GetModule(module);

            using var holder = new NativeStringHolder();
            int hr = dbi.GetModuleSimpleName(moduleAddr.Value, holder.Ptr);
            Assert.Equal(System.HResults.S_OK, hr);
            Assert.False(string.IsNullOrEmpty(holder.Value), "Module simple name should not be empty");
            Assert.Equal(loader.GetSimpleName(module), holder.Value);

            testedAtLeastOne = true;
        }
        Assert.True(testedAtLeastOne, "Expected at least one module in the dump");
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void IsModuleMapped_ReturnsValidResult(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();
        ILoader loader = Target.Contracts.Loader;

        bool testedAtLeastOne = false;
        foreach (ModuleHandle module in GetAllModules())
        {
            TargetPointer moduleAddr = loader.GetModule(module);

            Interop.BOOL isMapped = default;
            int hr = dbi.IsModuleMapped(moduleAddr, new(ref isMapped));

            Assert.True(hr == System.HResults.S_OK || hr == System.HResults.S_FALSE,
                $"Expected S_OK or S_FALSE, got 0x{hr:X8}");

            if (hr == System.HResults.S_OK)
            {
                Assert.True(isMapped == Interop.BOOL.TRUE || isMapped == Interop.BOOL.FALSE,
                    "isModuleMapped should be TRUE or FALSE");
            }

            testedAtLeastOne = true;
        }
        Assert.True(testedAtLeastOne, "Expected at least one module in the dump");
    }
}
