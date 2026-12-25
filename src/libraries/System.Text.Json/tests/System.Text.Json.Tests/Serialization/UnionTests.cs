// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Xunit;

namespace System.Text.Json.Serialization.Tests
{
    public sealed class UnionTests_String : UnionTests
    {
        public UnionTests_String() : base(JsonSerializerWrapper.StringSerializer) { }

        [Union]
        public class UnionWithInParameterConstructor
        {
            public UnionWithInParameterConstructor(in int value)
            {
                Value = value;
            }

            public object Value { get; }
        }

        [Fact]
        public void UnionWithInParameterConstructor_IsRejected()
        {
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
                () => Serializer.GetTypeInfo<UnionWithInParameterConstructor>());

            Assert.Contains(nameof(UnionWithInParameterConstructor), ex.Message);
        }
    }

    public sealed class UnionTests_AsyncStreamWithSmallBuffer : UnionTests
    {
        public UnionTests_AsyncStreamWithSmallBuffer() : base(JsonSerializerWrapper.AsyncStreamSerializerWithSmallBuffer) { }

        public union UntypedUnion(object);

        public class UntypedUnionEnvelope
        {
            public UntypedUnion? Value { get; set; }
            public int After { get; set; }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task UntypedUnionCase_StreamsCompleteValue(bool useJsonNode, bool useArray)
        {
            string payload = useArray
                ? "[" + new string(' ', 256) + "1,2,3]"
                : "{\"before\":1,\"padding\":\"" + new string('x', 256) + "\",\"after\":2}";
            string json = """{"Value":""" + payload + ""","After":3}""";
            JsonSerializerOptions options = new()
            {
                DefaultBufferSize = 1,
                UnknownTypeHandling = useJsonNode ? JsonUnknownTypeHandling.JsonNode : JsonUnknownTypeHandling.JsonElement
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

            UntypedUnionEnvelope? result = await JsonSerializer.DeserializeAsync<UntypedUnionEnvelope>(stream, options);

            Assert.NotNull(result);
            Assert.Equal(3, result.After);
            object? value = ((IUnion)result.Value!).Value;
            string actual = useJsonNode ? Assert.IsAssignableFrom<JsonNode>(value).ToJsonString() : Assert.IsType<JsonElement>(value).GetRawText();
            JsonTestHelper.AssertJsonEqual(payload, actual);
        }
    }

    public sealed class UnionTests_SyncStreamWithSmallBuffer : UnionTests
    {
        public UnionTests_SyncStreamWithSmallBuffer() : base(JsonSerializerWrapper.SyncStreamSerializerWithSmallBuffer) { }
    }
}
