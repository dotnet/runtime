// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Text;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class DisassemblerTests
{
    [Fact]
    public void CanDisassembleSelf()
    {
        // Disassemble this test assembly itself
        var assemblyPath = typeof(DisassemblerTests).Assembly.Location;

        using var disassembler = new Disassembler(File.OpenRead(assemblyPath));

        var output = new StringBuilder();
        using var writer = new StringWriter(output);

        disassembler.Disassemble(writer);

        var result = output.ToString();

        // Basic sanity checks
        Assert.Contains(".assembly", result);
        Assert.Contains(".module", result);
        Assert.Contains(".class", result);
        Assert.Contains("ILDisassembler.Tests", result);
    }

    [Fact]
    public void DisassemblyContainsAssemblyReferences()
    {
        var assemblyPath = typeof(DisassemblerTests).Assembly.Location;

        using var disassembler = new Disassembler(File.OpenRead(assemblyPath));

        var output = new StringBuilder();
        using var writer = new StringWriter(output);

        disassembler.Disassemble(writer);

        var result = output.ToString();

        // Should reference System.Runtime
        Assert.Contains(".assembly extern", result);
    }

    [Fact]
    public void DisassemblyContainsMethods()
    {
        var assemblyPath = typeof(DisassemblerTests).Assembly.Location;

        using var disassembler = new Disassembler(File.OpenRead(assemblyPath));

        var output = new StringBuilder();
        using var writer = new StringWriter(output);

        disassembler.Disassemble(writer);

        var result = output.ToString();

        // Should have methods
        Assert.Contains(".method", result);
        Assert.Contains("cil managed", result);
    }

    // ShowHeaders, ShowStatistics and ShowClassList give library callers what /ALL shows, in the same order.
    [Fact]
    public void SummaryOptionsMatchCommandLineOrder()
    {
        static string Disassemble(Options options)
        {
            using var disassembler = new Disassembler(File.OpenRead(typeof(DisassemblerTests).Assembly.Location), options);
            var writer = new StringWriter();
            Assert.True(disassembler.Disassemble(writer, TextWriter.Null));
            return writer.ToString();
        }

        string expected = Disassemble(new Options
        {
            MetadataDisassemblers = [new HeadersDisassembler(), new StatisticsDisassembler(), new ClassListDisassembler(), new MetaInfoDisassembler([])],
        });
        string actual = Disassemble(new Options
        {
            ShowHeaders = true,
            ShowStatistics = true,
            ShowClassList = true,
            MetadataDisassemblers = [new MetaInfoDisassembler([])],
        });

        Assert.Equal(expected, actual);
        Assert.Contains("// Directories:", actual);
        Assert.Contains("// File size", actual);
        Assert.Contains("// Classes defined in this module:", actual);
    }
}
