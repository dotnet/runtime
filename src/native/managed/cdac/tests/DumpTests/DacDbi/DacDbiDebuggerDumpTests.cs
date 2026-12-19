// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Microsoft.Diagnostics.DataContractReader.TestInfrastructure;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.DumpTests;

/// <summary>
/// Dump-based integration tests for DacDbiImpl IDebugger contract methods.
/// Uses the BasicThreads debuggee (heap dump).
/// </summary>
public class DacDbiDebuggerDumpTests : DumpTestBase
{
    protected override string DebuggeeName => "BasicThreads";
    protected override string DumpType => "full";

    private DacDbiImpl CreateDacDbi() => new DacDbiImpl(Target, legacyObj: null, new());

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void IsLeftSideInitialized_ReturnsNonZero(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        Interop.BOOL result = default;
        int hr = dbi.IsLeftSideInitialized(new(ref result));
        Assert.Equal(System.HResults.S_OK, hr);
        Assert.NotEqual(Interop.BOOL.FALSE, result);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void GetAttachStateFlags_Succeeds(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        int flags = default;
        int hr = dbi.GetAttachStateFlags(new(ref flags));
        Assert.Equal(System.HResults.S_OK, hr);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void MetadataUpdatesApplied_Succeeds(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        Interop.BOOL result = default;
        int hr = dbi.MetadataUpdatesApplied(new(ref result));
        Assert.Equal(System.HResults.S_OK, hr);
        Assert.True(result == Interop.BOOL.TRUE || result == Interop.BOOL.FALSE);
    }

    [ConditionalTheory]
    [MemberData(nameof(TestConfigurations))]
    public unsafe void IsLeftSideInitialized_CrossValidateWithContract(TestConfiguration config)
    {
        InitializeDumpTest(config);
        DacDbiImpl dbi = CreateDacDbi();

        Interop.BOOL dbiResult = default;
        int hr = dbi.IsLeftSideInitialized(new(ref dbiResult));
        Assert.Equal(System.HResults.S_OK, hr);

        bool contractResult = Target.Contracts.Debugger.TryGetDebuggerData(out Contracts.DebuggerData data);
        Assert.Equal(contractResult && data.IsLeftSideInitialized, dbiResult != Interop.BOOL.FALSE);
    }

}
