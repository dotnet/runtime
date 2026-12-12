// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using Xunit;

namespace System.Formats.Tar.Tests
{
    // Tests specific to Ustar format.
    // The shared Write* tests (RegularFile, HardLink, SymbolicLink, Directory, CharacterDevice,
    // BlockDevice, Fifo) live in TarWriter_WriteEntry_Base and TarWriter_WriteEntry_Posix_Base.
    public class TarWriter_WriteEntry_Ustar_Tests : TarWriter_WriteEntry_Posix_Base
    {
        protected override TarEntryFormat TestFormat => TarEntryFormat.Ustar;

        [Theory]
        [InlineData(154, 2, 8)]
        [InlineData(153, 3, 8)]
        [InlineData(100, 2, 8)]
        [InlineData(154, 2, 97)]
        public void WriteEntry_ConsecutiveSeparators_RoundTrips(int directoryLength, int separatorCount, int fileNameLength)
        {
            string name = new string('a', directoryLength) + new string('/', separatorCount) + "b/" + new string('c', fileNameLength);
            using MemoryStream archive = new();
            using (TarWriter writer = new(archive, TarEntryFormat.Ustar, leaveOpen: true))
            {
                writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name));
            }

            archive.Position = 0;
            using TarReader reader = new(archive);
            Assert.Equal(name, reader.GetNextEntry().Name);
        }

        [Theory]
        [InlineData(8)]
        [InlineData(98)]
        public void WriteEntry_LongPathWithSeparatorBeyondPrefixLimit_RoundTrips(int fileNameLength)
        {
            string name = new string('a', 155) + "/b/" + new string('c', fileNameLength);
            using MemoryStream archive = new();
            using (TarWriter writer = new(archive, TarEntryFormat.Ustar, leaveOpen: true))
            {
                writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name));
            }

            archive.Position = 0;
            using TarReader reader = new(archive);
            Assert.Equal(name, reader.GetNextEntry().Name);
        }
    }
}
