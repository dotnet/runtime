// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using crossgen2::ILCompiler;
using crossgen2::Internal.JitInterface;
using Internal.TypeSystem;
using Xunit;

namespace ILCompiler.ReadyToRun.Tests;

public class InstructionSetSupportTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("sm4", true)]
    [InlineData("sve", false)]
    public void SveSm4Dependencies(string? disabledInstructionSet, bool expectedValid)
    {
        InstructionSetSupportBuilder builder = new(TargetArchitecture.ARM64);
        Assert.True(builder.AddSupportedInstructionSet("sve_sm4"));
        if (disabledInstructionSet is not null)
        {
            Assert.True(builder.RemoveInstructionSetSupport(disabledInstructionSet));
        }

        bool valid = builder.ComputeInstructionSetFlags(0, true, out InstructionSetFlags supported,
            out InstructionSetFlags unsupported, (_, _) => { });

        Assert.Equal(expectedValid, valid);
        if (valid)
        {
            Assert.True(supported.HasInstructionSet(InstructionSet.ARM64_SveSm4));
            Assert.True(supported.HasInstructionSet(InstructionSet.ARM64_Sve));
            Assert.False(supported.HasInstructionSet(InstructionSet.ARM64_Sm4));
            Assert.Equal(disabledInstructionSet is not null, unsupported.HasInstructionSet(InstructionSet.ARM64_Sm4));
            Assert.False(unsupported.HasInstructionSet(InstructionSet.ARM64_SveSm4));
        }
    }
}
