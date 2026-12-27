// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit;

namespace System.Text.Json.Serialization.Tests
{
    public sealed class PolymorphicTests_Span : PolymorphicTests
    {
        public PolymorphicTests_Span() : base(JsonSerializerWrapper.SpanSerializer) { }
    }

    public sealed class PolymorphicTests_String : PolymorphicTests
    {
        public PolymorphicTests_String() : base(JsonSerializerWrapper.StringSerializer) { }
    }

    public sealed class PolymorphicTests_AsyncStream : PolymorphicTests
    {
        public PolymorphicTests_AsyncStream() : base(JsonSerializerWrapper.AsyncStreamSerializer) { }
    }

    public sealed class PolymorphicTests_AsyncStreamWithSmallBuffer : PolymorphicTests
    {
        public PolymorphicTests_AsyncStreamWithSmallBuffer() : base(JsonSerializerWrapper.AsyncStreamSerializerWithSmallBuffer) { }
    }

    public sealed class PolymorphicTests_SyncStream : PolymorphicTests
    {
        public PolymorphicTests_SyncStream() : base(JsonSerializerWrapper.SyncStreamSerializer) { }
    }

    public sealed class PolymorphicTests_Writer : PolymorphicTests
    {
        public PolymorphicTests_Writer() : base(JsonSerializerWrapper.ReaderWriterSerializer) { }
    }

    public sealed class PolymorphicTests_Document : PolymorphicTests
    {
        public PolymorphicTests_Document() : base(JsonSerializerWrapper.DocumentSerializer) { }
    }

    public sealed class PolymorphicTests_Element : PolymorphicTests
    {
        public PolymorphicTests_Element() : base(JsonSerializerWrapper.ElementSerializer) { }
    }

    public sealed class PolymorphicTests_Node : PolymorphicTests
    {
        public PolymorphicTests_Node() : base(JsonSerializerWrapper.NodeSerializer) { }
    }

    public sealed class PolymorphicTests_Pipe : PolymorphicTests
    {
        public PolymorphicTests_Pipe() : base(JsonSerializerWrapper.AsyncPipeSerializer) { }
    }

    public sealed class PolymorphicTests_PipeWithSmallBuffer : PolymorphicTests
    {
        public PolymorphicTests_PipeWithSmallBuffer() : base(JsonSerializerWrapper.AsyncPipeSerializerWithSmallBuffer) { }
    }

    public abstract partial class PolymorphicTests
    {
        [Fact]
        public async Task PolymorphicBasePropertyFollowedByObjectProperty_SameRuntimeType_UsesFallbackBaseContract()
        {
            // A derived type that is registered on the root base but unknown to an intermediate
            // polymorphic base with FallBackToBaseType. Serializing it through the root base leaves
            // the derived contract in the write stack cache, and the following object-typed property
            // holding the same runtime type must still fall back to the intermediate base contract.
            var value = new MixedFallbackHolder
            {
                FromBase = new MixedFallbackDerived { BaseValue = 1, MiddleValue = 2, DerivedValue = 3 },
                FromObject = new MixedFallbackDerived { BaseValue = 1, MiddleValue = 2, DerivedValue = 3 },
            };

            string expectedObject = await Serializer.SerializeWrapper<object>(value.FromObject);
            Assert.Equal("""{"MiddleValue":2,"BaseValue":1}""", expectedObject);

            string json = await Serializer.SerializeWrapper(value);
            JsonTestHelper.AssertJsonEqual(
                """{"FromBase":{"$type":"derived","DerivedValue":3,"MiddleValue":2,"BaseValue":1},"FromObject":{"MiddleValue":2,"BaseValue":1}}""", json);
        }

        [JsonDerivedType(typeof(MixedFallbackDerived), "derived")]
        public class MixedFallbackBase
        {
            public int BaseValue { get; set; }
        }

        [JsonPolymorphic(UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToBaseType)]
        [JsonDerivedType(typeof(MixedFallbackOther), "other")]
        public class MixedFallbackMiddle : MixedFallbackBase
        {
            public int MiddleValue { get; set; }
        }

        public class MixedFallbackDerived : MixedFallbackMiddle
        {
            public int DerivedValue { get; set; }
        }

        public class MixedFallbackOther : MixedFallbackMiddle;

        public class MixedFallbackHolder
        {
            public MixedFallbackBase? FromBase { get; set; }
            public object? FromObject { get; set; }
        }
    }
}
