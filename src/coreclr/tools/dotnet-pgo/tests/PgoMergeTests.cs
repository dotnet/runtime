// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;

using ILCompiler;
using ILCompiler.IBC;

using Internal.Pgo;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using Xunit;

namespace DotNetPgo.Tests
{
    public sealed class PgoMergeTests
    {
        private const int TypeSiteOffset = 3;
        private const int ValueSiteOffset = 8;

        [Fact]
        public void HistogramsAreWeightedByCounts()
        {
            string[] hotTypes = [.. Enumerable.Repeat("Hot", 30), null, null];
            PgoSchemaElem[] hot = Schema(edgeCount: 990, hotTypes, Enumerable.Repeat(7, 32).ToArray());
            PgoSchemaElem[] cold = Schema(edgeCount: 10, Enumerable.Repeat("Cold", 32).ToArray(), Enumerable.Repeat(9, 32).ToArray());

            PgoSchemaElem[] merged = PgoProcessor.Merge<string, string>([hot, cold]);

            Assert.Equal(1000, Find(merged, PgoInstrumentationKind.EdgeIntCount, 0).DataLong);

            PgoSchemaElem types = Find(merged, PgoInstrumentationKind.HandleHistogramTypes, TypeSiteOffset);
            string[] typeTable = Assert.IsType<string[]>(types.DataObject);
            Assert.Equal(64, types.Count);
            Assert.Equal(64, typeTable.Length);
            Assert.Equal(61, typeTable.Count(type => type == "Hot"));
            Assert.Equal(1, typeTable.Count(type => type == "Cold"));
            Assert.Equal(2, typeTable.Count(type => type is null));

            int[] valueTable = Assert.IsType<int[]>(Find(merged, PgoInstrumentationKind.ValueHistogram, ValueSiteOffset).DataObject);
            Assert.Equal(64, valueTable.Length);
            Assert.Equal(63, valueTable.Count(value => value == 7));
            Assert.Equal(1, valueTable.Count(value => value == 9));
        }

        [Fact]
        public void HistogramsAreConcatenatedWhenAnInputHasNoCounts()
        {
            PgoSchemaElem[] first = Schema(edgeCount: 990, ["A", "A"], [1, 1]);
            PgoSchemaElem[] second = Schema(edgeCount: 0, ["B", "C"], [2, 3]);

            PgoSchemaElem[] merged = PgoProcessor.Merge<string, string>([first, second]);

            Assert.Equal(["A", "A", "B", "C"], (string[])Find(merged, PgoInstrumentationKind.HandleHistogramTypes, TypeSiteOffset).DataObject);
            Assert.Equal([1, 1, 2, 3], (int[])Find(merged, PgoInstrumentationKind.ValueHistogram, ValueSiteOffset).DataObject);
        }

        [Fact]
        public void ProfilesAreMergedInOnePass()
        {
            using var peReader = new PEReader(File.OpenRead(typeof(object).Assembly.Location));
            var context = new TestTypeSystemContext();
            context.SetSystemModule(EcmaModule.Create(context, peReader, containingAssembly: null));
            MethodDesc method = context.GetWellKnownType(WellKnownType.Object).GetMethod("ToString"u8, null);

            ProfileData[] profiles =
            [
                Profile(method, ValueSchema(edgeCount: 10, Enumerable.Repeat(1, 32).ToArray())),
                Profile(method, ValueSchema(edgeCount: 990, new int[32])),
                Profile(method, ValueSchema(edgeCount: 10, Enumerable.Repeat(2, 32).ToArray())),
            ];
            var merged = new Dictionary<MethodDesc, MethodProfileData>();

            ProfileData.MergeProfileData(merged, profiles);

            int[] valueTable = Assert.IsType<int[]>(Find(merged[method].SchemaData, PgoInstrumentationKind.ValueHistogram, ValueSiteOffset).DataObject);
            Assert.Equal(32, valueTable.Count(value => value == 1));
            Assert.Equal(32, valueTable.Count(value => value == 2));
            Assert.Equal(32, valueTable.Count(value => value == 0));
        }

        private static ProfileData Profile(MethodDesc method, PgoSchemaElem[] schema)
        {
            return new IBCProfileData(new MibcConfig(), false, [new MethodProfileData(method, default, 0, null, 0, schema)]);
        }

        private static PgoSchemaElem[] ValueSchema(long edgeCount, int[] values)
        {
            return
            [
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.EdgeIntCount, ILOffset = 0, Other = 1, Count = 1, DataLong = edgeCount },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.ValueHistogramIntCount, ILOffset = ValueSiteOffset, Count = 1, DataLong = values.Length },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.ValueHistogram, ILOffset = ValueSiteOffset, Count = values.Length, DataObject = values },
            ];
        }

        private static PgoSchemaElem[] Schema(long edgeCount, string[] types, int[] values)
        {
            return
            [
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.EdgeIntCount, ILOffset = 0, Other = 1, Count = 1, DataLong = edgeCount },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.HandleHistogramIntCount, ILOffset = TypeSiteOffset, Count = 1, DataLong = types.Length },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.HandleHistogramTypes, ILOffset = TypeSiteOffset, Count = types.Length, DataObject = types },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.ValueHistogramIntCount, ILOffset = ValueSiteOffset, Count = 1, DataLong = values.Length },
                new PgoSchemaElem { InstrumentationKind = PgoInstrumentationKind.ValueHistogram, ILOffset = ValueSiteOffset, Count = values.Length, DataObject = values },
            ];
        }

        private static PgoSchemaElem Find(PgoSchemaElem[] schema, PgoInstrumentationKind kind, int ilOffset)
        {
            return Assert.Single(schema, elem => elem.InstrumentationKind == kind && elem.ILOffset == ilOffset);
        }

        private sealed class TestTypeSystemContext : MetadataTypeSystemContext
        {
            public override bool SupportsCanon => false;

            public override bool SupportsUniversalCanon => false;
        }
    }
}
