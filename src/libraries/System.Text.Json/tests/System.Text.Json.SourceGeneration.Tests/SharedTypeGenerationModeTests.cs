// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace System.Text.Json.SourceGeneration.Tests
{
    public partial class SharedTypeGenerationModeTests
    {
        [Fact]
        public void ImplicitSharedType_MergesModesRegardlessOfRegistrationOrder()
        {
            VerifyModes(ReadFirstContext.Default.Snapshot, ReadFirstContext.Default.Report,
                ReadFirstContext.Default.Settings, ReadFirstContext.Default.Detail);
            VerifyModes(WriteFirstContext.Default.Snapshot, WriteFirstContext.Default.Report,
                WriteFirstContext.Default.Settings, WriteFirstContext.Default.Detail);

            static void VerifyModes(JsonTypeInfo<Snapshot> snapshotInfo, JsonTypeInfo<Report> reportInfo,
                JsonTypeInfo<Settings> settingsInfo, JsonTypeInfo<Detail> detailInfo)
            {
                const string Json = """{"Settings":{"Unit":"C","Details":[{"Value":1}]}}""";

                Snapshot snapshot = JsonSerializer.Deserialize(Json, snapshotInfo);
                Assert.Equal("C", snapshot.Settings.Unit);
                Assert.Equal(1, Assert.Single(snapshot.Settings.Details).Value);

                Assert.Null(snapshotInfo.SerializeHandler);
                Assert.NotNull(reportInfo.SerializeHandler);
                Assert.NotNull(settingsInfo.SerializeHandler);
                Assert.NotNull(detailInfo.SerializeHandler);
                Assert.Equal(Json, JsonSerializer.Serialize(new Report(snapshot.Settings), reportInfo));
            }
        }

        [Fact]
        public void DefaultMode_MergesWithOtherModes()
        {
            const string Json = """{"Settings":{"Unit":"C","Details":[{"Value":1}]}}""";
            Snapshot snapshot = JsonSerializer.Deserialize(Json, DefaultAndSerializationContext.Default.Snapshot);
            Assert.Equal(1, Assert.Single(snapshot.Settings.Details).Value);
            Assert.NotNull(DefaultAndSerializationContext.Default.Settings.SerializeHandler);
            Assert.NotNull(DefaultAndSerializationContext.Default.Detail.SerializeHandler);
        }

        [Fact]
        public void ExplicitSharedType_RetainsRequestedMode()
        {
            const string Json = """{"Settings":{"Unit":"C","Details":[{"Value":1}]}}""";
            Assert.Null(ExplicitSharedTypeContext.Default.Settings.SerializeHandler);
            Assert.Null(ExplicitSharedTypeContext.Default.Detail.SerializeHandler);
            Snapshot snapshot = JsonSerializer.Deserialize(Json, ExplicitSharedTypeContext.Default.Snapshot);
            Assert.Equal("C", snapshot.Settings.Unit);
            Assert.Equal(1, Assert.Single(snapshot.Settings.Details).Value);
        }

        public record Snapshot(Settings Settings);
        public record Report(Settings Settings);
        public record Settings(string Unit, Detail[] Details);
        public record Detail(int Value);

        [JsonSerializable(typeof(Snapshot), GenerationMode = JsonSourceGenerationMode.Metadata)]
        [JsonSerializable(typeof(Report), GenerationMode = JsonSourceGenerationMode.Serialization)]
        internal partial class ReadFirstContext : JsonSerializerContext { }

        [JsonSerializable(typeof(Report), GenerationMode = JsonSourceGenerationMode.Serialization)]
        [JsonSerializable(typeof(Snapshot), GenerationMode = JsonSourceGenerationMode.Metadata)]
        internal partial class WriteFirstContext : JsonSerializerContext { }

        [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
        [JsonSerializable(typeof(Report), GenerationMode = JsonSourceGenerationMode.Serialization)]
        [JsonSerializable(typeof(Snapshot), GenerationMode = JsonSourceGenerationMode.Default)]
        internal partial class DefaultAndSerializationContext : JsonSerializerContext { }

        [JsonSerializable(typeof(Report), GenerationMode = JsonSourceGenerationMode.Serialization)]
        [JsonSerializable(typeof(Snapshot), GenerationMode = JsonSourceGenerationMode.Metadata)]
        [JsonSerializable(typeof(Settings), GenerationMode = JsonSourceGenerationMode.Metadata)]
        internal partial class ExplicitSharedTypeContext : JsonSerializerContext { }
    }
}
