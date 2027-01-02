// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using System.Diagnostics.CodeAnalysis;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;

namespace System.Text.Json.Serialization.Tests
{
    public abstract partial class PolymorphicTests : SerializerTests
    {
        public PolymorphicTests(JsonSerializerWrapper serializer) : base(serializer)
        {
        }

        [Theory]
        [InlineData(1, "1")]
        [InlineData("stringValue", """
            "stringValue"
            """)]
        [InlineData(true, "true")]
        [InlineData(null, "null")]
        [InlineData(new int[] { 1, 2, 3}, "[1,2,3]")]
        public async Task PrimitivesAsRootObject(object? value, string expectedJson)
        {
            string json = await Serializer.SerializeWrapper(value);
            Assert.Equal(expectedJson, json);
            json = await Serializer.SerializeWrapper(value, typeof(object));
            Assert.Equal(expectedJson, json);

            JsonTypeInfo<object> objectTypeInfo = Serializer.DefaultOptions.GetTypeInfo<object>();
            json = await Serializer.SerializeWrapper(value, objectTypeInfo);
            Assert.Equal(expectedJson, json);
        }

        [Fact]
        public async Task ReadPrimitivesFail()
        {
            await Assert.ThrowsAnyAsync<JsonException>(() => Serializer.DeserializeWrapper<object>(@""));
            await Assert.ThrowsAnyAsync<JsonException>(() => Serializer.DeserializeWrapper<object>(@"a"));
        }

        [Fact]
        public async Task ParseUntyped()
        {
            object obj = await Serializer.DeserializeWrapper<object>("""
                "hello"
                """);
            Assert.IsType<JsonElement>(obj);
            JsonElement element = (JsonElement)obj;
            Assert.Equal(JsonValueKind.String, element.ValueKind);
            Assert.Equal("hello", element.GetString());

            obj = await Serializer.DeserializeWrapper<object>(@"true");
            element = (JsonElement)obj;
            Assert.Equal(JsonValueKind.True, element.ValueKind);
            Assert.True(element.GetBoolean());

            obj = await Serializer.DeserializeWrapper<object>(@"null");
            Assert.Null(obj);

            obj = await Serializer.DeserializeWrapper<object>("[]");
            element = (JsonElement)obj;
            Assert.Equal(JsonValueKind.Array, element.ValueKind);
        }

        [Fact]
        public async Task ArrayAsRootObject()
        {
            const string ExpectedJson = """[1,true,{"City":"MyCity"},null,"foo"]""";
            const string ReversedExpectedJson = """["foo",null,{"City":"MyCity"},true,1]""";

            string[] expectedObjects = { """
                "foo"
                """, @"null", """{"City":"MyCity"}""", @"true", @"1" };

            var address = new Address();
            address.Initialize();

            var array = new object[] { 1, true, address, null, "foo" };
            string json = await Serializer.SerializeWrapper(array);
            Assert.Equal(ExpectedJson, json);

            var dictionary = new Dictionary<string, string> { { "City", "MyCity" } };
            var arrayWithDictionary = new object[] { 1, true, dictionary, null, "foo" };
            json = await Serializer.SerializeWrapper(arrayWithDictionary);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(array);
            Assert.Equal(ExpectedJson, json);

            List<object> list = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(list);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(list);
            Assert.Equal(ExpectedJson, json);

            IEnumerable ienumerable = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(ienumerable);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(ienumerable);
            Assert.Equal(ExpectedJson, json);

            IList ilist = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(ilist);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(ilist);
            Assert.Equal(ExpectedJson, json);

            ICollection icollection = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(icollection);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(icollection);
            Assert.Equal(ExpectedJson, json);

            IEnumerable<object> genericIEnumerable = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(genericIEnumerable);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(genericIEnumerable);
            Assert.Equal(ExpectedJson, json);

            IList<object> genericIList = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(genericIList);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(genericIList);
            Assert.Equal(ExpectedJson, json);

            ICollection<object> genericICollection = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(genericICollection);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(genericICollection);
            Assert.Equal(ExpectedJson, json);

            IReadOnlyCollection<object> genericIReadOnlyCollection = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(genericIReadOnlyCollection);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(genericIReadOnlyCollection);
            Assert.Equal(ExpectedJson, json);

            IReadOnlyList<object> genericIReadonlyList = new List<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(genericIReadonlyList);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(genericIReadonlyList);
            Assert.Equal(ExpectedJson, json);

            ISet<object> iset = new HashSet<object> { 1, true, address, null, "foo" };
            json = await Serializer.SerializeWrapper(iset);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(iset);
            Assert.Equal(ExpectedJson, json);

            Stack<object> stack = new Stack<object>(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(stack);
            Assert.Equal(ReversedExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(stack);
            Assert.Equal(ReversedExpectedJson, json);

            Queue<object> queue = new Queue<object>(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(queue);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(queue);
            Assert.Equal(ExpectedJson, json);

            HashSet<object> hashset = new HashSet<object>(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(hashset);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(hashset);
            Assert.Equal(ExpectedJson, json);

            LinkedList<object> linkedlist = new LinkedList<object>(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(linkedlist);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(linkedlist);
            Assert.Equal(ExpectedJson, json);

            ImmutableArray<object> immutablearray = ImmutableArray.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(immutablearray);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(immutablearray);
            Assert.Equal(ExpectedJson, json);

            IImmutableList<object> iimmutablelist = ImmutableList.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(iimmutablelist);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(iimmutablelist);
            Assert.Equal(ExpectedJson, json);

            IImmutableStack<object> iimmutablestack = ImmutableStack.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(iimmutablestack);
            Assert.Equal(ReversedExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(iimmutablestack);
            Assert.Equal(ReversedExpectedJson, json);

            IImmutableQueue<object> iimmutablequeue = ImmutableQueue.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(iimmutablequeue);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(iimmutablequeue);
            Assert.Equal(ExpectedJson, json);

            IImmutableSet<object> iimmutableset = ImmutableHashSet.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(iimmutableset);
            foreach (string obj in expectedObjects)
            {
                Assert.Contains(obj, json);
            }

            json = await Serializer.SerializeWrapper<object>(iimmutableset);
            foreach (string obj in expectedObjects)
            {
                Assert.Contains(obj, json);
            }

            ImmutableHashSet<object> immutablehashset = ImmutableHashSet.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(immutablehashset);
            foreach (string obj in expectedObjects)
            {
                Assert.Contains(obj, json);
            }

            json = await Serializer.SerializeWrapper<object>(immutablehashset);
            foreach (string obj in expectedObjects)
            {
                Assert.Contains(obj, json);
            }

            ImmutableList<object> immutablelist = ImmutableList.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(immutablelist);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(immutablelist);
            Assert.Equal(ExpectedJson, json);

            ImmutableStack<object> immutablestack = ImmutableStack.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(immutablestack);
            Assert.Equal(ReversedExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(immutablestack);
            Assert.Equal(ReversedExpectedJson, json);

            ImmutableQueue<object> immutablequeue = ImmutableQueue.CreateRange(new List<object> { 1, true, address, null, "foo" });
            json = await Serializer.SerializeWrapper(immutablequeue);
            Assert.Equal(ExpectedJson, json);

            json = await Serializer.SerializeWrapper<object>(immutablequeue);
            Assert.Equal(ExpectedJson, json);
        }

        [Fact]
        public async Task SimpleTestClassAsRootObject()
        {
            // Sanity checks on test type.
            Assert.Equal(typeof(object), typeof(SimpleTestClassWithObject).GetProperty("MyInt16").PropertyType);
            Assert.Equal(typeof(object), typeof(SimpleTestClassWithObject).GetProperty("MyBooleanTrue").PropertyType);
            Assert.Equal(typeof(object), typeof(SimpleTestClassWithObject).GetProperty("MyInt16Array").PropertyType);

            var obj = new SimpleTestClassWithObject();
            obj.Initialize();

            // Verify with actual type.
            string json = await Serializer.SerializeWrapper(obj);
            Assert.Contains("""
                "MyInt16":1
                """, json);
            Assert.Contains("""
                "MyBooleanTrue":true
                """, json);
            Assert.Contains("""
                "MyInt16Array":[1]
                """, json);

            // Verify with object type.
            json = await Serializer.SerializeWrapper<object>(obj);
            Assert.Contains("""
                "MyInt16":1
                """, json);
            Assert.Contains("""
                "MyBooleanTrue":true
                """, json);
            Assert.Contains("""
                "MyInt16Array":[1]
                """, json);
        }

        [Fact]
        public async Task NestedObjectAsRootObject()
        {
            void Verify(string json)
            {
                Assert.Contains("""
                    "Address":{"City":"MyCity"}
                    """, json);
                Assert.Contains("""
                    "List":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "Array":["Hello","Again"]
                    """, json);
                Assert.Contains("""
                    "IEnumerable":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IList":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ICollection":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IEnumerableT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IListT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ICollectionT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IReadOnlyCollectionT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IReadOnlyListT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ISetT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IReadOnlySetT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "StackT":["World","Hello"]
                    """, json);
                Assert.Contains("""
                    "QueueT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "HashSetT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "LinkedListT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "SortedSetT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ImmutableArrayT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IImmutableListT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "IImmutableStackT":["World","Hello"]
                    """, json);
                Assert.Contains("""
                    "IImmutableQueueT":["Hello","World"]
                    """, json);
                Assert.True(json.Contains("""
                    "IImmutableSetT":["Hello","World"]
                    """) || json.Contains("""
                    "IImmutableSetT":["World","Hello"]
                    """));
                Assert.True(json.Contains("""
                    "ImmutableHashSetT":["Hello","World"]
                    """) || json.Contains("""
                    "ImmutableHashSetT":["World","Hello"]
                    """));
                Assert.Contains("""
                    "ImmutableListT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ImmutableStackT":["World","Hello"]
                    """, json);
                Assert.Contains("""
                    "ImmutableQueueT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "ImmutableSortedSetT":["Hello","World"]
                    """, json);
                Assert.Contains("""
                    "NullableInt":42
                    """, json);
                Assert.Contains("""
                    "Object":{}
                    """, json);
                Assert.Contains("""
                    "NullableIntArray":[null,42,null]
                    """, json);
            }

            // Sanity checks on test type.
            Assert.Equal(typeof(object), typeof(ObjectWithObjectProperties).GetProperty("Address").PropertyType);
            Assert.Equal(typeof(object), typeof(ObjectWithObjectProperties).GetProperty("List").PropertyType);
            Assert.Equal(typeof(object), typeof(ObjectWithObjectProperties).GetProperty("Array").PropertyType);
            Assert.Equal(typeof(object), typeof(ObjectWithObjectProperties).GetProperty("NullableInt").PropertyType);
            Assert.Equal(typeof(object), typeof(ObjectWithObjectProperties).GetProperty("NullableIntArray").PropertyType);

            var obj = new ObjectWithObjectProperties();

            string json = await Serializer.SerializeWrapper(obj);
            Verify(json);

            json = await Serializer.SerializeWrapper<object>(obj);
            Verify(json);
        }

        [Fact]
        public async Task NestedObjectAsRootObjectIgnoreNullable()
        {
            // Ensure that null properties are properly written and support ignore.
            var obj = new ObjectWithObjectProperties();
            obj.NullableInt = null;

            string json = await Serializer.SerializeWrapper(obj);
            Assert.Contains("""
                "NullableInt":null
                """, json);

            JsonSerializerOptions options = new JsonSerializerOptions();
            options.IgnoreNullValues = true;
            json = await Serializer.SerializeWrapper(obj, options);
            Assert.DoesNotContain("""
                "NullableInt":null
                """, json);
        }

        [Fact]
        public async Task StaticAnalysisBaseline()
        {
            Customer customer = new Customer();
            customer.Initialize();
            customer.Verify();

            string json = await Serializer.SerializeWrapper(customer);
            Customer deserializedCustomer = await Serializer.DeserializeWrapper<Customer>(json);
            deserializedCustomer.Verify();
        }

        [Fact]
        public async Task StaticAnalysis()
        {
            Customer customer = new Customer();
            customer.Initialize();
            customer.Verify();

            Person person = customer;

            // Generic inference used <TValue> = <Person>
            string json = await Serializer.SerializeWrapper(person);

            Customer deserializedCustomer = await Serializer.DeserializeWrapper<Customer>(json);

            // We only serialized the Person base class, so the Customer fields should be default.
            Assert.Equal(typeof(Customer), deserializedCustomer.GetType());
            Assert.Equal(0, deserializedCustomer.CreditLimit);
            ((Person)deserializedCustomer).VerifyNonVirtual();
        }

        [Fact]
        public async Task WriteStringWithRuntimeType()
        {
            Customer customer = new Customer();
            customer.Initialize();
            customer.Verify();

            Person person = customer;

            string json = await Serializer.SerializeWrapper(person, person.GetType());

            Customer deserializedCustomer = await Serializer.DeserializeWrapper<Customer>(json);

            // We serialized the Customer
            Assert.Equal(typeof(Customer), deserializedCustomer.GetType());
            deserializedCustomer.Verify();
        }

        [Fact]
        public async Task StaticAnalysisWithRelationship()
        {
            UsaCustomer usaCustomer = new UsaCustomer();
            usaCustomer.Initialize();
            usaCustomer.Verify();

            // Note: this could be typeof(UsaAddress) if we preserve objects created in the ctor. Currently we only preserve IEnumerables.
            Assert.Equal(typeof(Address), usaCustomer.Address.GetType());

            Customer customer = usaCustomer;

            // Generic inference used <TValue> = <Customer>
            string json = await Serializer.SerializeWrapper(customer);

            UsaCustomer deserializedCustomer = await Serializer.DeserializeWrapper<UsaCustomer>(json);

            // We only serialized the Customer base class
            Assert.Equal(typeof(UsaCustomer), deserializedCustomer.GetType());
            Assert.Equal(typeof(Address), deserializedCustomer.Address.GetType());
            ((Customer)deserializedCustomer).VerifyNonVirtual();
        }

        [Fact]
        public async Task PolymorphicInterface_NotSupported()
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => Serializer.DeserializeWrapper<MyClass>("""{ "Value": "A value", "Thing": { "Number": 123 } }"""));
        }

        [Fact]
        public async Task GenericListOfInterface_WithInvalidJson_ThrowsJsonException()
        {
            await Assert.ThrowsAsync<JsonException>(() => Serializer.DeserializeWrapper<MyThingCollection>("false"));
            await Assert.ThrowsAsync<JsonException>(() => Serializer.DeserializeWrapper<MyThingCollection>("{}"));
        }

        [Fact]
        public async Task GenericListOfInterface_WithValidJson_ThrowsNotSupportedException()
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => Serializer.DeserializeWrapper<MyThingCollection>("[{}]"));
        }

        [Fact]
        public async Task GenericDictionaryOfInterface_WithInvalidJson_ThrowsJsonException()
        {
            await Assert.ThrowsAsync<JsonException>(() => Serializer.DeserializeWrapper<MyThingDictionary>("""{"":1}"""));
        }

        [Fact]
        public async Task GenericDictionaryOfInterface_WithValidJson_ThrowsNotSupportedException()
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => Serializer.DeserializeWrapper<MyThingDictionary>("""{"":{}}"""));
        }

        [ConditionalFact]
        public async Task AnonymousType()
        {
            if (Serializer.IsSourceGeneratedSerializer)
            {
                throw new SkipTestException("Anonymous types are unspeakable and cannot be registered with the source generator.");
            }

            const string Expected = """{"x":1,"y":true}""";
            var value = new { x = 1, y = true };

            // Strongly-typed.
            string json = await Serializer.SerializeWrapper(value);
            Assert.Equal(Expected, json);

            // Boxed.
            object objValue = value;
            json = await Serializer.SerializeWrapper(objValue);
            Assert.Equal(Expected, json);
        }

        [Fact]
        public async Task CustomResolverWithFailingAncestorType_DoesNotSurfaceException()
        {
            JsonSerializerOptions options = Serializer.GetDefaultOptionsWithMetadataModifier(static typeInfo =>
            {
                if (typeInfo.Type == typeof(MyThing) ||
                    typeInfo.Type == typeof(IList))
                {
                    throw new InvalidOperationException("some latent custom resolution bug");
                }
            });

            object value = new MyDerivedThing { Number = 42 };
            string json = await Serializer.SerializeWrapper(value, options);
            Assert.Equal("""{"Number":42}""", json);

            value = new int[] { 1, 2, 3 };
            json = await Serializer.SerializeWrapper(value, options);
            Assert.Equal("[1,2,3]", json);
        }

        internal class MyClass
        {
            public string Value { get; set; }
            public IThing Thing { get; set; }
        }

        internal interface IThing
        {
            int Number { get; set; }
        }

        internal class MyThing : IThing
        {
            public int Number { get; set; }
        }

        internal class MyDerivedThing : MyThing
        {
        }

        internal class MyThingCollection : List<IThing> { }

        internal class MyThingDictionary : Dictionary<string, IThing> { }

        [Theory]
        [InlineData(typeof(PolymorphicTypeWithConflictingPropertyNameAtBase), typeof(PolymorphicTypeWithConflictingPropertyNameAtBase.Derived))]
        [InlineData(typeof(PolymorphicTypeWithConflictingPropertyNameAtDerived), typeof(PolymorphicTypeWithConflictingPropertyNameAtDerived.Derived))]
        public async Task PolymorphicTypesWithConflictingPropertyNames_ThrowsInvalidOperationException(Type baseType, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type derivedType)
        {
            InvalidOperationException ex;
            object value = Activator.CreateInstance(derivedType);

            ex = Assert.Throws<InvalidOperationException>(() => Serializer.GetTypeInfo(baseType));
            ValidateException(ex);

            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Serializer.SerializeWrapper(value, baseType));
            ValidateException(ex);

            ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Serializer.DeserializeWrapper("{}", baseType));
            ValidateException(ex);

            void ValidateException(InvalidOperationException ex)
            {
                Assert.Contains($"The type '{derivedType}' contains property 'Type' that conflicts with an existing metadata property name.", ex.Message);
            }
        }

        [JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
        [JsonDerivedType(typeof(Derived), nameof(Derived))]
        public abstract class PolymorphicTypeWithConflictingPropertyNameAtBase
        {
            public string Type { get; set; }

            public class Derived : PolymorphicTypeWithConflictingPropertyNameAtBase
            {
                public string Name { get; set; }
            }
        }

        [JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
        [JsonDerivedType(typeof(Derived), nameof(Derived))]
        public abstract class PolymorphicTypeWithConflictingPropertyNameAtDerived
        {
            public class Derived : PolymorphicTypeWithConflictingPropertyNameAtDerived
            {
                public string Type { get; set; }
            }
        }

        [Fact]
        public async Task PolymorphicTypeWithIgnoredConflictingPropertyName_Supported()
        {
            PolymorphicTypeWithIgnoredConflictingPropertyName value = new PolymorphicTypeWithIgnoredConflictingPropertyName.Derived();

            JsonTypeInfo typeInfo = Serializer.GetTypeInfo(typeof(PolymorphicTypeWithIgnoredConflictingPropertyName));
            Assert.NotNull(typeInfo);

            string json = await Serializer.SerializeWrapper(value);
            Assert.Equal("""{"Type":"Derived"}""", json);

            value = await Serializer.DeserializeWrapper<PolymorphicTypeWithIgnoredConflictingPropertyName>(json);
            Assert.IsType<PolymorphicTypeWithIgnoredConflictingPropertyName.Derived>(value);
        }

        [JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
        [JsonDerivedType(typeof(Derived), nameof(Derived))]
        public abstract class PolymorphicTypeWithIgnoredConflictingPropertyName
        {
            [JsonIgnore]
            public string Type { get; set; }

            public class Derived : PolymorphicTypeWithIgnoredConflictingPropertyName;
        }

        [Fact]
        public async Task PolymorphicTypeWithExtensionDataConflictingPropertyName_Supported()
        {
            PolymorphicTypeWithExtensionDataConflictingPropertyName value = new PolymorphicTypeWithExtensionDataConflictingPropertyName.Derived();

            JsonTypeInfo typeInfo = Serializer.GetTypeInfo(typeof(PolymorphicTypeWithExtensionDataConflictingPropertyName));
            Assert.NotNull(typeInfo);

            string json = await Serializer.SerializeWrapper(value);
            Assert.Equal("""{"Type":"Derived"}""", json);

            value = await Serializer.DeserializeWrapper<PolymorphicTypeWithExtensionDataConflictingPropertyName>("""{"Type":"Derived","extraProp":null}""");
            Assert.IsType<PolymorphicTypeWithExtensionDataConflictingPropertyName.Derived>(value);
            Assert.Equal(1, value.Type.Count);
            Assert.Contains("extraProp", value.Type);
        }

        [JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
        [JsonDerivedType(typeof(Derived), nameof(Derived))]
        public abstract class PolymorphicTypeWithExtensionDataConflictingPropertyName
        {
            [JsonExtensionData]
            public JsonObject Type { get; set; }

            public class Derived : PolymorphicTypeWithExtensionDataConflictingPropertyName;
        }

        [Fact]
        public async Task PolymorphicObjectArray_RepeatedRuntimeType_WritesDiscriminatorForEachElement()
        {
            // Regression test for https://github.com/dotnet/runtime/issues/138202.
            // The write stack caches the JsonTypeInfo of the previous object-typed element; once a
            // polymorphic dispatch completes, that cache holds the derived contract, which must not
            // prevent the discriminator from being written for the next element of the same runtime type.
            PolymorphicClass first = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 1 };
            PolymorphicClass second = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 2 };
            PolymorphicClass other = new PolymorphicClass.DerivedClass_IntegerTypeDiscriminator { Number = 3 };

            string json = await Serializer.SerializeWrapper<object?[]>([first, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass2","Number":1,"Boolean":false},{"$type":"derivedClass2","Number":2,"Boolean":false}]""", json);

            json = await Serializer.SerializeWrapper<object?[]>([first, null, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass2","Number":1,"Boolean":false},null,{"$type":"derivedClass2","Number":2,"Boolean":false}]""", json);

            json = await Serializer.SerializeWrapper<object?[]>([first, null, null, second, null, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass2","Number":1,"Boolean":false},null,null,{"$type":"derivedClass2","Number":2,"Boolean":false},null,{"$type":"derivedClass2","Number":2,"Boolean":false}]""", json);

            json = await Serializer.SerializeWrapper<object?[]>([first, other, second, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass2","Number":1,"Boolean":false},{"$type":-1,"Number":3,"String":null},{"$type":"derivedClass2","Number":2,"Boolean":false},{"$type":"derivedClass2","Number":2,"Boolean":false}]""", json);
        }

        [Fact]
        public async Task PolymorphicObjectList_RepeatedRuntimeType_WritesDiscriminatorForEachElement()
        {
            PolymorphicClass first = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 1 };
            PolymorphicClass second = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 2 };

            string json = await Serializer.SerializeWrapper(new List<object?> { first, null, second, second }, typeof(List<object>));
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass2","Number":1,"Boolean":false},null,{"$type":"derivedClass2","Number":2,"Boolean":false},{"$type":"derivedClass2","Number":2,"Boolean":false}]""", json);

            json = await Serializer.SerializeWrapper(new Dictionary<string, object?> { ["a"] = first, ["b"] = null, ["c"] = second }, typeof(Dictionary<string, object>));
            JsonTestHelper.AssertJsonEqual(
                """{"a":{"$type":"derivedClass2","Number":1,"Boolean":false},"b":null,"c":{"$type":"derivedClass2","Number":2,"Boolean":false}}""", json);
        }

        [Fact]
        public async Task PolymorphicObjectProperties_RepeatedRuntimeType_WritesDiscriminatorForEachProperty()
        {
            PolymorphicClass first = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 1 };
            PolymorphicClass second = new PolymorphicClass.DerivedClass2_TypeDiscriminator { Number = 2 };

            var value = new ObjectWithObjectProperties { Address = first, List = null, Array = second };
            string json = await Serializer.SerializeWrapper(value);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            Assert.Equal("derivedClass2", root.GetProperty("Address").GetProperty("$type").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("List").ValueKind);
            Assert.Equal("derivedClass2", root.GetProperty("Array").GetProperty("$type").GetString());
            Assert.Equal(2, root.GetProperty("Array").GetProperty("Number").GetInt32());
        }

        [Fact]
        public async Task PolymorphicInterfaceObjectArray_RepeatedRuntimeType_WritesDiscriminatorForEachElement()
        {
            PolymorphicInterface first = new PolymorphicInterface.DerivedClass_TypeDiscriminator { Number = 1 };
            PolymorphicInterface second = new PolymorphicInterface.DerivedClass_TypeDiscriminator { Number = 2 };

            string json = await Serializer.SerializeWrapper<object?[]>([first, null, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$type":"derivedClass","Number":1,"String":null},null,{"$type":"derivedClass","Number":2,"String":null}]""", json);
        }

        [Fact]
        public async Task NestedPolymorphicObjectArray_RepeatedRuntimeType_WritesDiscriminatorForEachElement()
        {
            // The derived type declares its own polymorphic configuration with a custom discriminator property.
            PolymorphicClass first = new PolymorphicClass.DerivedClass1_TypeDiscriminator.DerivedClass { Number = 1 };
            PolymorphicClass second = new PolymorphicClass.DerivedClass1_TypeDiscriminator.DerivedClass { Number = 2 };

            string json = await Serializer.SerializeWrapper<object?[]>([first, null, second]);
            JsonTestHelper.AssertJsonEqual(
                """[{"$case":"derivedClassOfDerivedClass1","ExtraProperty":null,"String":null,"Number":1},null,{"$case":"derivedClassOfDerivedClass1","ExtraProperty":null,"String":null,"Number":2}]""", json);

            json = await Serializer.SerializeWrapper<object?[]>([new object?[] { first, null, second }, first]);
            JsonTestHelper.AssertJsonEqual(
                """[[{"$case":"derivedClassOfDerivedClass1","ExtraProperty":null,"String":null,"Number":1},null,{"$case":"derivedClassOfDerivedClass1","ExtraProperty":null,"String":null,"Number":2}],{"$case":"derivedClassOfDerivedClass1","ExtraProperty":null,"String":null,"Number":1}]""", json);
        }
    }
}
