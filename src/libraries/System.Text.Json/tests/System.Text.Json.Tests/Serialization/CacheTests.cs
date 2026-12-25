// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
#if NET
using System.Reflection.Emit;
using System.Runtime.Loader;
#endif
using System.Text.Encodings.Web;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Xunit;
using Microsoft.DotNet.RemoteExecutor;

namespace System.Text.Json.Serialization.Tests
{
    public static class CacheTests
    {
        [Fact, OuterLoop]
        public static async Task MultipleThreads_SameType_DifferentJson_Looping()
        {
            const int Iterations = 100;

            for (int i = 0; i < Iterations; i++)
            {
                await MultipleThreads_SameType_DifferentJson();
            }
        }

        [Fact]
        public static async Task MultipleThreads_SameType_DifferentJson()
        {
            // Use local options to avoid obtaining already cached metadata from the default options.
            var options = new JsonSerializerOptions();

            // Verify the test class has >64 properties since that is a threshold for using the fallback dictionary.
            Assert.True(typeof(SimpleTestClass).GetProperties(BindingFlags.Instance | BindingFlags.Public).Length > 64);

            void DeserializeObjectMinimal()
            {
                SimpleTestClass obj = JsonSerializer.Deserialize<SimpleTestClass>("""{"MyDecimal" : 3.3}""", options);
            };

            void DeserializeObjectFlipped()
            {
                SimpleTestClass obj = JsonSerializer.Deserialize<SimpleTestClass>(SimpleTestClass.s_json_flipped, options);
                obj.Verify();
            };

            void DeserializeObjectNormal()
            {
                SimpleTestClass obj = JsonSerializer.Deserialize<SimpleTestClass>(SimpleTestClass.s_json, options);
                obj.Verify();
            };

            void SerializeObject()
            {
                var obj = new SimpleTestClass();
                obj.Initialize();
                JsonSerializer.Serialize(obj, options);
            };

            const int ThreadCount = 8;
            const int ConcurrentTestsCount = 4;
            Task[] tasks = new Task[ThreadCount * ConcurrentTestsCount];

            for (int i = 0; i < tasks.Length; i += ConcurrentTestsCount)
            {
                // Create race condition to populate the sorted property cache with different json ordering.
                tasks[i + 0] = Task.Run(() => DeserializeObjectMinimal());
                tasks[i + 1] = Task.Run(() => DeserializeObjectFlipped());
                tasks[i + 2] = Task.Run(() => DeserializeObjectNormal());

                // Ensure no exceptions on serialization
                tasks[i + 3] = Task.Run(() => SerializeObject());
            };

            await Task.WhenAll(tasks);
        }

        [Fact, OuterLoop]
        public static async Task MultipleThreads_DifferentTypes_Looping()
        {
            const int Iterations = 100;

            for (int i = 0; i < Iterations; i++)
            {
                await MultipleThreads_DifferentTypes();
            }
        }

        [Fact]
        public static async Task MultipleThreads_DifferentTypes()
        {
            // Use local options to avoid obtaining already cached metadata from the default options.
            var options = new JsonSerializerOptions();

            const int TestClassCount = 2;

            var testObjects = new ITestClass[TestClassCount]
            {
                new SimpleTestClassWithNulls(),
                new SimpleTestClass(),
            };

            foreach (ITestClass obj in testObjects)
            {
                obj.Initialize();
            }

            void Test(int i)
            {
                Type testClassType = testObjects[i].GetType();

                string json = JsonSerializer.Serialize(testObjects[i], testClassType, options);

                ITestClass obj = (ITestClass)JsonSerializer.Deserialize(json, testClassType, options);
                obj.Verify();
            };

            const int OuterCount = 12;
            Task[] tasks = new Task[OuterCount * TestClassCount];

            for (int i = 0; i < tasks.Length; i += TestClassCount)
            {
                tasks[i + 0] = Task.Run(() => Test(TestClassCount - 1));
                tasks[i + 1] = Task.Run(() => Test(TestClassCount - 2));
            }

            await Task.WhenAll(tasks);
        }

        [Fact]
        public static void PropertyCacheWithMinInputsFirst()
        {
            // Use local options to avoid obtaining already cached metadata from the default options.
            var options = new JsonSerializerOptions();

            string json = "{}";
            JsonSerializer.Deserialize<SimpleTestClass>(json, options);

            SimpleTestClass testObj = new SimpleTestClass();
            testObj.Initialize();
            testObj.Verify();

            json = JsonSerializer.Serialize(testObj, options);
            testObj = JsonSerializer.Deserialize<SimpleTestClass>(json, options);
            testObj.Verify();
        }

        [Fact]
        public static void PropertyCacheWithMinInputsLast()
        {
            // Use local options to avoid obtaining already cached metadata from the default options.
            var options = new JsonSerializerOptions();

            SimpleTestClass testObj = new SimpleTestClass();
            testObj.Initialize();
            testObj.Verify();

            string json = JsonSerializer.Serialize(testObj, options);
            testObj = JsonSerializer.Deserialize<SimpleTestClass>(json, options);
            testObj.Verify();

            json = "{}";
            JsonSerializer.Deserialize<SimpleTestClass>(json, options);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public static void PropertyCache_NamesWithSameKeyButDifferentLength_AreDistinct(int shortNameLength)
        {
            string shortName = new('a', shortNameLength);
            string longName =
                shortName +
                new string('\0', 7 - shortNameLength) +
                new string('b', 249 + shortNameLength);

            Assert.Equal(256, longName.Length - shortName.Length);

            var options = new JsonSerializerOptions
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers =
                    {
                        // Customize the name so the theory can exercise every length with one POCO type.
                        typeInfo =>
                        {
                            if (typeInfo.Type == typeof(PropertyKeyLengthPoco))
                            {
                                typeInfo.Properties[0].Name = shortName;
                            }
                        }
                    }
                }
            };

            string json = JsonSerializer.Serialize(new Dictionary<string, string> { [longName] = "42" });
            Assert.Null(JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);

            json = JsonSerializer.Serialize(new Dictionary<string, string> { [shortName] = "42" });
            Assert.Equal("42", JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
        }

        private class PropertyKeyLengthPoco
        {
            // The declared name is irrelevant because the resolver replaces it.
            public string Value { get; set; }
        }

        [Theory]
        [InlineData(0, 256, false, true)]
        [InlineData(5, 0, false, true)]
        [InlineData(5, 256, false, true)]
        [InlineData(5, 257, false, false)]
        [InlineData(5, 256, true, true)]
        [InlineData(5, 257, true, false)]
        [InlineData(512, 256, false, true)]
        [InlineData(512, 257, false, false)]
        [InlineData(512, 256, true, true)]
        [InlineData(512, 257, true, false)]
        [InlineData(5, 65536, false, false)]
        [InlineData(5, 65536, true, false)]
        public static void PropertyCache_UnmappedNames_AreBounded(
            int declaredNameLength, int unmappedNameLength, bool caseInsensitive, bool expectedCached)
        {
            string declaredName = new('a', declaredNameLength);
            string unmappedName = new('b', unmappedNameLength);
            JsonSerializerOptions options = CreatePropertyNameOptions(declaredName, caseInsensitive);
            string json = JsonSerializer.Serialize(new Dictionary<string, string> { [unmappedName] = "42" });

            for (int i = 0; i < 2; i++)
            {
                Assert.Null(JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
                Array cache = GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyKeyLengthPoco)));
                Assert.Equal(expectedCached ? 1 : 0, cache.Length);
            }

            json = JsonSerializer.Serialize(new Dictionary<string, string> { [declaredName] = "42" });
            Assert.Equal("42", JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
            Assert.Equal(expectedCached ? 2 : 1, GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyKeyLengthPoco))).Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void PropertyCache_LongUnmappedNames_DoNotAccumulate(bool caseInsensitive)
        {
            JsonSerializerOptions options = CreatePropertyNameOptions(nameof(PropertyKeyLengthPoco.Value), caseInsensitive);
            string prefix = new('a', 509);

            for (int i = 0; i < 100; i++)
            {
                string unmappedName = prefix + i.ToString("D3");
                string json = JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    [nameof(PropertyKeyLengthPoco.Value)] = "42",
                    [unmappedName] = "ignored"
                });

                Assert.Equal("42", JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
            }

            Assert.Single(GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyKeyLengthPoco))).Cast<object>());
        }

        [Theory]
        [InlineData('b', 255, true)]
        [InlineData('b', 256, true)]
        [InlineData('b', 257, false)]
        [InlineData('\u00E9', 127, true)]
        [InlineData('\u00E9', 128, true)]
        [InlineData('\u00E9', 129, false)]
        [InlineData('\0', 255, true)]
        [InlineData('\0', 256, true)]
        [InlineData('\0', 257, false)]
        public static void PropertyCache_UnmappedNameBound_UsesUnescapedUtf8(
            char character, int nameLength, bool expectedCached)
        {
            string unmappedName = new(character, nameLength);
            JsonSerializerOptions options = CreatePropertyNameOptions(nameof(PropertyKeyLengthPoco.Value), caseInsensitive: false);
            string json = JsonSerializer.Serialize(new Dictionary<string, string> { [unmappedName] = "42" });

            Assert.Null(JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
            Assert.Equal(expectedCached ? 1 : 0, GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyKeyLengthPoco))).Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void PropertyCache_LongDeclaredNames_AreNotCapped(bool caseInsensitive)
        {
            string declaredName = new('a', 512);
            string incomingName = caseInsensitive ? declaredName.ToUpperInvariant() : declaredName;
            JsonSerializerOptions options = CreatePropertyNameOptions(declaredName, caseInsensitive);
            string json = JsonSerializer.Serialize(new Dictionary<string, string> { [incomingName] = "42" });

            Assert.Equal("42", JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
            Assert.Single(GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyKeyLengthPoco))).Cast<object>());
            Assert.Equal("42", JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options).Value);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static async Task PropertyCache_LongUnmappedNames_PreserveExtensionData(bool async)
        {
            string propertyName = new('a', 1024);
            string json = JsonSerializer.Serialize(new Dictionary<string, int> { [propertyName] = 42 });
            var options = new JsonSerializerOptions
            {
                DefaultBufferSize = 16,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver()
            };

            PropertyCacheExtensionPoco result;
            if (async)
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
                result = await JsonSerializer.DeserializeAsync<PropertyCacheExtensionPoco>(stream, options);
            }
            else
            {
                result = JsonSerializer.Deserialize<PropertyCacheExtensionPoco>(json, options);
            }

            Assert.Equal(42, result.Data[propertyName].GetInt32());
            Assert.Equal(0, GetUtf8PropertyCache(options.GetTypeInfo(typeof(PropertyCacheExtensionPoco))).Length);
        }

        [Fact]
        public static void PropertyCache_LongUnmappedNames_PreserveErrorPaths()
        {
            string propertyName = new('a', 1024);
            string json = JsonSerializer.Serialize(new Dictionary<string, int> { [propertyName] = 42 });
            var options = new JsonSerializerOptions
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver()
            };

            JsonException exception = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PropertyKeyLengthPoco>(json, options));
            Assert.Equal("$." + propertyName, exception.Path);
            Assert.Contains(propertyName, exception.Message);
        }

        [Theory]
        [InlineData(1023, true)]
        [InlineData(1024, true)]
        [InlineData(1025, false)]
        public static void EnumCache_LongCompositeNames_AreBounded(int nameLength, bool expectedCached)
        {
            var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
            options.Converters.Add(new JsonStringEnumConverter<CacheFlags>());
            options.MakeReadOnly();
            string name = nameof(CacheFlags.First) + "," +
                new string(' ', nameLength - nameof(CacheFlags.First).Length - nameof(CacheFlags.Second).Length - 1) +
                nameof(CacheFlags.Second);
            string json = JsonSerializer.Serialize(name);
            JsonConverter converter = options.GetConverter(typeof(CacheFlags));
            FieldInfo cacheField = converter.GetType().GetField("_nameCacheForReading", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(cacheField);
            var cache = Assert.IsType<ConcurrentDictionary<string, ulong>>(cacheField.GetValue(converter));

            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(CacheFlags.First | CacheFlags.Second, JsonSerializer.Deserialize<CacheFlags>(json, options));
                Assert.Equal(expectedCached, cache.ContainsKey(name));
            }
        }

        [Flags]
        private enum CacheFlags
        {
            First = 1,
            Second = 2,
        }

        private class PropertyCacheExtensionPoco
        {
            [JsonExtensionData]
            public Dictionary<string, JsonElement> Data { get; set; }
        }

        private static JsonSerializerOptions CreatePropertyNameOptions(string propertyName, bool caseInsensitive)
            => new()
            {
                PropertyNameCaseInsensitive = caseInsensitive,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers =
                    {
                        typeInfo =>
                        {
                            if (typeInfo.Type == typeof(PropertyKeyLengthPoco))
                            {
                                typeInfo.Properties[0].Name = propertyName;
                            }
                        }
                    }
                }
            };

        private static Array GetUtf8PropertyCache(JsonTypeInfo typeInfo)
        {
            FieldInfo cacheField = typeof(JsonTypeInfo).GetField("_utf8PropertyCache", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(cacheField);
            return (Array)cacheField.GetValue(typeInfo);
        }

        // Use a common options instance to encourage additional metadata collisions across types. Also since
        // this options is not the default options instance the tests will not use previously cached metadata.
        private static JsonSerializerOptions s_options = new JsonSerializerOptions { IncludeFields = true };

        [Theory]
        [MemberData(nameof(WriteSuccessCases))]
        public static async Task MultipleTypes(ITestClass testObj)
        {
            Type type = testObj.GetType();

            // Get the test json with the default options to avoid cache pollution of Deserialize() below.
            testObj.Initialize();
            testObj.Verify();
            var options = new JsonSerializerOptions { IncludeFields = true };
            string json = JsonSerializer.Serialize(testObj, type, options);

            void Serialize()
            {
                ITestClass localTestObj = (ITestClass)Activator.CreateInstance(type);
                localTestObj.Initialize();
                localTestObj.Verify();
                string json = JsonSerializer.Serialize(localTestObj, type, s_options);
            };

            void Deserialize()
            {
                ITestClass obj = (ITestClass)JsonSerializer.Deserialize(json, type, s_options);
                obj.Verify();
            };

            const int ThreadCount = 12;
            const int ConcurrentTestsCount = 2;
            Task[] tasks = new Task[ThreadCount * ConcurrentTestsCount];

            for (int i = 0; i < tasks.Length; i += ConcurrentTestsCount)
            {
                tasks[i + 0] = Task.Run(() => Deserialize());
                tasks[i + 1] = Task.Run(() => Serialize());
            };

            await Task.WhenAll(tasks);
        }

        [SkipOnTargetFramework(TargetFrameworkMonikers.NetFramework)]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void JsonSerializerOptionsUpdateHandler_ClearingDoesntPreventSerialization()
        {
            // This test uses reflection to:
            // - Access JsonSerializerOptions._cachingContext.Count
            // - Access JsonSerializerOptionsUpdateHandler.ClearCache
            //
            // If either of them changes, this test will need to be kept in sync.

            RemoteExecutor.Invoke(static () =>
                {
                    var options = new JsonSerializerOptions();

                    Func<JsonSerializerOptions, int> getCount = CreateCacheCountAccessor();

                    Assert.Equal(0, getCount(options));

                    SimpleTestClass testObj = new SimpleTestClass();
                    testObj.Initialize();
                    JsonSerializer.Serialize<SimpleTestClass>(testObj, options);
                    Assert.NotEqual(0, getCount(options));

                    Type updateHandler = typeof(JsonSerializerOptions).Assembly.GetType("System.Text.Json.JsonSerializerOptionsUpdateHandler", throwOnError: true, ignoreCase: false);
                    MethodInfo clearCache = updateHandler.GetMethod("ClearCache");
                    Assert.NotNull(clearCache);
                    clearCache.Invoke(null, new object[] { null });
                    Assert.Equal(0, getCount(options));

                    JsonSerializer.Serialize<SimpleTestClass>(testObj, options);
                    Assert.NotEqual(0, getCount(options));
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            static Func<JsonSerializerOptions, int> CreateCacheCountAccessor()
            {
                FieldInfo cacheField = typeof(JsonSerializerOptions).GetField("_cachingContext", BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(cacheField);
                PropertyInfo countProperty = cacheField.FieldType.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
                Assert.NotNull(countProperty);
                return options =>
                {
                    object? cache = cacheField.GetValue(options);
                    return cache is null ? 0 : (int)countProperty.GetValue(cache);
                };
            }
        }

#if NET
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(CollectibleTypeScenario.DefaultOptions)]
        [InlineData(CollectibleTypeScenario.WebOptions)]
        [InlineData(CollectibleTypeScenario.TransientOptionsEquivalentToLongLivedOptions)]
        [InlineData(CollectibleTypeScenario.LongLivedOptionsWithCustomResolver)]
        [InlineData(CollectibleTypeScenario.ObjectRootValue)]
        [InlineData(CollectibleTypeScenario.CollectionsOfCollectibleType)]
        [InlineData(CollectibleTypeScenario.PolymorphicFallBackToNearestAncestor)]
        [InlineData(CollectibleTypeScenario.PolymorphicFallBackToBaseType)]
        public static void TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading(CollectibleTypeScenario scenario)
        {
            RemoteExecutor.Invoke(static scenarioName =>
                {
                    CollectibleTypeScenario scenario = Enum.Parse<CollectibleTypeScenario>(scenarioName);
                    JsonSerializerOptions longLivedOptions = CreateLongLivedOptions(scenario);

                    WeakReference loadContext = RoundtripTypeFromCollectibleLoadContext(scenario, longLivedOptions);

                    for (int i = 0; i < 10 && loadContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(loadContext.IsAlive);
                    GC.KeepAlive(longLivedOptions);
                }, scenario.ToString(), new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_AreCachedWhileTheContextIsAlive()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(TypesFromCollectibleAssemblyLoadContext_AreCachedWhileTheContextIsAlive), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    Assert.True(collectibleType.IsCollectible);
                    var options = new JsonSerializerOptions();
                    options.MakeReadOnly(populateMissingResolver: true);

                    JsonTypeInfo typeInfo = options.GetTypeInfo(collectibleType);
                    object value = JsonSerializer.Deserialize("""{"Name":"name","Number":42,"Child":{"Numbers":[1,2]}}""", collectibleType, options)!;

                    Assert.Same(typeInfo, options.GetTypeInfo(collectibleType));
                    Assert.True(options.TryGetTypeInfo(collectibleType, out JsonTypeInfo? cachedTypeInfo));
                    Assert.Same(typeInfo, cachedTypeInfo);
                    Assert.Equal("""{"Name":"name","Number":42,"Child":{"Numbers":[1,2]}}""", JsonSerializer.Serialize(value, collectibleType, options));
                    Assert.Equal("""{"Name":"name","Number":42,"Child":{"Numbers":[1,2]}}""", JsonSerializer.Serialize(value, options));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenTheContextIsOnlyDropped()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    WeakReference collectibleType = SerializeTypeFromCollectibleLoadContextWithoutUnloading();

                    for (int i = 0; i < 20 && collectibleType.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(collectibleType.IsAlive);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference SerializeTypeFromCollectibleLoadContextWithoutUnloading()
            {
                var loadContext = new AssemblyLoadContext(nameof(TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenTheContextIsOnlyDropped), isCollectible: true);
                Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(Activator.CreateInstance(collectibleType), collectibleType));
                return new WeakReference(collectibleType);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_KeepWorkingAfterAnotherContextUnloads()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    const string Json = """{"Name":"name","Number":42,"Child":{"Numbers":[1,2]}}""";
                    var options = new JsonSerializerOptions();
                    var survivingContext = new AssemblyLoadContext("surviving", isCollectible: true);
                    Type survivingType = LoadCollectibleCopy(survivingContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = JsonSerializer.Deserialize(Json, survivingType, options)!;
                    Assert.Equal(Json, JsonSerializer.Serialize(value, survivingType, options));

                    WeakReference unloadedContext = RoundtripTypeFromCollectibleLoadContext(CollectibleTypeScenario.LongLivedOptionsWithCustomResolver, options);
                    for (int i = 0; i < 10 && unloadedContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(unloadedContext.IsAlive);
                    Assert.Equal(Json, JsonSerializer.Serialize(value, survivingType, options));
                    Assert.Equal(Json, JsonSerializer.Serialize(JsonSerializer.Deserialize(Json, survivingType, options), survivingType, options));
                    Assert.Same(options.GetTypeInfo(survivingType), options.GetTypeInfo(survivingType));
                    GC.KeepAlive(survivingContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenSerializedAfterUnloadWasRequested()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    WeakReference loadContext = SerializeTypeAfterUnloadWasRequested();

                    for (int i = 0; i < 10 && loadContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(loadContext.IsAlive);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference SerializeTypeAfterUnloadWasRequested()
            {
                var loadContext = new AssemblyLoadContext(nameof(TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenSerializedAfterUnloadWasRequested), isCollectible: true);
                Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));

                loadContext.Unload();
                Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(Activator.CreateInstance(collectibleType), collectibleType));
                return new WeakReference(loadContext);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenAConverterFactoryReturnsABaseTypeConverter()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var options = new JsonSerializerOptions { Converters = { new BaseTypeConverterFactory() } };
                    WeakReference loadContext = SerializeTypeConvertedByItsBaseTypeConverter(options);

                    for (int i = 0; i < 10 && loadContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(loadContext.IsAlive);
                    GC.KeepAlive(options);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference SerializeTypeConvertedByItsBaseTypeConverter(JsonSerializerOptions options)
            {
                var loadContext = new AssemblyLoadContext(nameof(TypesFromCollectibleAssemblyLoadContext_DoNotPreventUnloading_WhenAConverterFactoryReturnsABaseTypeConverter), isCollectible: true);
                Type collectibleType = LoadCollectibleCopy(loadContext, typeof(CancelEventArgsLoadedIntoCollectibleContext));
                Assert.True(collectibleType.IsCollectible);

                options.MakeReadOnly(populateMissingResolver: true);
                Assert.Equal(collectibleType, options.GetTypeInfo(collectibleType).Type);

                loadContext.Unload();
                return new WeakReference(loadContext);
            }
        }

        public static bool IsRemoteExecutorAndReflectionEmitSupported => RemoteExecutor.IsSupported && PlatformDetection.IsReflectionEmitSupported;

        [ConditionalFact(typeof(CacheTests), nameof(IsRemoteExecutorAndReflectionEmitSupported))]
        public static void TypesFromCollectibleDynamicAssembly_DoNotPreventUnloading()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var longLivedOptions = new JsonSerializerOptions { IncludeFields = true };
                    WeakReference dynamicType = RoundtripTypeFromCollectibleDynamicAssembly(longLivedOptions);

                    for (int i = 0; i < 10 && dynamicType.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(dynamicType.IsAlive);
                    GC.KeepAlive(longLivedOptions);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference RoundtripTypeFromCollectibleDynamicAssembly(JsonSerializerOptions longLivedOptions)
            {
                AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CollectibleDynamicAssembly"), AssemblyBuilderAccess.RunAndCollect);
                TypeBuilder typeBuilder = assembly.DefineDynamicModule("CollectibleDynamicAssembly").DefineType("DynamicClass", TypeAttributes.Public | TypeAttributes.Class);
                typeBuilder.DefineField("Number", typeof(int), FieldAttributes.Public);
                Type dynamicType = typeBuilder.CreateType();
                Assert.True(dynamicType.IsCollectible);

                object value = JsonSerializer.Deserialize("""{"Number":42}""", dynamicType, longLivedOptions)!;
                Assert.Equal("""{"Number":42}""", JsonSerializer.Serialize(value, dynamicType, longLivedOptions));
                Assert.Equal("{}", JsonSerializer.Serialize(value, dynamicType, JsonSerializerOptions.Default));
                Assert.Equal("""[{"Number":42}]""", JsonSerializer.Serialize(new object[] { value }, longLivedOptions));
                return new WeakReference(dynamicType);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void OptionsInstancesUsedWithCollectibleTypes_AreNotKeptAliveByTheTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(OptionsInstancesUsedWithCollectibleTypes_AreNotKeptAliveByTheTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = Activator.CreateInstance(collectibleType)!;

                    var metadataOptions = new List<WeakReference>();
                    WeakReference[] options = SerializeWithNewOptionsInstances(collectibleType, value, count: 100, metadataOptions);

                    for (int i = 0; i < 10 && options.Concat(metadataOptions).Any(o => o.IsAlive); i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.All(options, o => Assert.False(o.IsAlive));
                    Assert.Equal(options.Length, metadataOptions.Count);
                    Assert.All(metadataOptions, o => Assert.False(o.IsAlive));
                    Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, collectibleType));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void EquivalentOptionsInstances_ShareCachingContexts_AfterManyOptionsInstancesCachedCollectibleTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(EquivalentOptionsInstances_ShareCachingContexts_AfterManyOptionsInstancesCachedCollectibleTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = Activator.CreateInstance(collectibleType)!;

                    WeakReference[] options = SerializeWithNewOptionsInstances(collectibleType, value, count: 200);
                    for (int i = 0; i < 10 && options.Any(o => o.IsAlive); i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.All(options, o => Assert.False(o.IsAlive));

                    FieldInfo cacheField = typeof(JsonSerializerOptions).GetField("_cachingContext", BindingFlags.NonPublic | BindingFlags.Instance);
                    Assert.NotNull(cacheField);

                    var options1 = new JsonSerializerOptions { WriteIndented = true, MaxDepth = 17 };
                    var options2 = new JsonSerializerOptions { WriteIndented = true, MaxDepth = 17 };
                    JsonSerializer.Serialize(value, collectibleType, options1);
                    JsonSerializer.Serialize(value, collectibleType, options2);

                    Assert.NotNull(cacheField.GetValue(options1));
                    Assert.Same(cacheField.GetValue(options1), cacheField.GetValue(options2));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TypesFromCollectibleAssemblyLoadContext_MetadataUsesEquivalentReadOnlyOptions()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(TypesFromCollectibleAssemblyLoadContext_MetadataUsesEquivalentReadOnlyOptions), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                    options.MakeReadOnly(populateMissingResolver: true);

                    JsonTypeInfo typeInfo = options.GetTypeInfo(collectibleType);

                    Assert.Same(typeInfo, options.GetTypeInfo(collectibleType));
                    Assert.NotSame(options, typeInfo.Options);
                    Assert.True(typeInfo.Options.IsReadOnly);
                    Assert.True(typeInfo.Options.WriteIndented);
                    Assert.Same(JsonNamingPolicy.CamelCase, typeInfo.Options.PropertyNamingPolicy);
                    Assert.Same(options.TypeInfoResolver, typeInfo.Options.TypeInfoResolver);
                    Assert.Equal("number", typeInfo.Properties.Single(p => p.Name == "number").Name);
                    Assert.Same(options, options.GetTypeInfo(typeof(int)).Options);
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void SelfReferentialCollectibleType_ResolvesThroughMetadataOptionsAfterTheOwningOptionsAreCollected()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(SelfReferentialCollectibleType_ResolvesThroughMetadataOptionsAfterTheOwningOptionsAreCollected), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    Type recursiveType = LoadCollectibleCopy(loadContext, typeof(RecursiveClassLoadedIntoCollectibleContext));

                    (JsonTypeInfo typeInfo, WeakReference options) = GetTypeInfoFromTransientOptions(collectibleType);

                    for (int i = 0; i < 10 && options.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(options.IsAlive);

                    JsonTypeInfo recursiveTypeInfo = typeInfo.Options.GetTypeInfo(recursiveType);
                    Assert.Same(recursiveTypeInfo, typeInfo.Options.GetTypeInfo(recursiveType));

                    object value = JsonSerializer.Deserialize("""{"Next":{"Next":null}}""", recursiveTypeInfo)!;
                    Assert.Equal("""{"Next":{"Next":null}}""", JsonSerializer.Serialize(value, recursiveTypeInfo));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static (JsonTypeInfo, WeakReference) GetTypeInfoFromTransientOptions(Type collectibleType)
            {
                var options = new JsonSerializerOptions { AllowTrailingCommas = true };
                options.MakeReadOnly(populateMissingResolver: true);
                return (options.GetTypeInfo(collectibleType), new WeakReference(options));
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void OptionsWithModifiedResolverChainUsedWithCollectibleTypes_AreNotKeptAliveByTheTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(OptionsWithModifiedResolverChainUsedWithCollectibleTypes_AreNotKeptAliveByTheTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = Activator.CreateInstance(collectibleType)!;

                    WeakReference[] options = SerializeWithNewOptionsInstancesWithModifiedResolverChain(collectibleType, value, count: 50);

                    for (int i = 0; i < 10 && options.Any(o => o.IsAlive); i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.All(options, o => Assert.False(o.IsAlive));
                    Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, collectibleType));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void CollectibleTypes_KeepWorkingAndUnloadAfterOptionsCachesAreCleared()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    WeakReference loadContext = SerializeBeforeAndAfterClearingCaches();

                    for (int i = 0; i < 10 && loadContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(loadContext.IsAlive);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference SerializeBeforeAndAfterClearingCaches()
            {
                const string ExpectedJson = """{"Next":{"Next":null}}""";

                var loadContext = new AssemblyLoadContext(nameof(CollectibleTypes_KeepWorkingAndUnloadAfterOptionsCachesAreCleared), isCollectible: true);
                Type recursiveType = LoadCollectibleCopy(loadContext, typeof(RecursiveClassLoadedIntoCollectibleContext));
                var options = new JsonSerializerOptions();
                options.MakeReadOnly(populateMissingResolver: true);

                JsonTypeInfo typeInfo = options.GetTypeInfo(recursiveType);
                object value = JsonSerializer.Deserialize(ExpectedJson, typeInfo)!;

                Type updateHandler = typeof(JsonSerializerOptions).Assembly.GetType("System.Text.Json.JsonSerializerOptionsUpdateHandler", throwOnError: true, ignoreCase: false);
                MethodInfo clearCache = updateHandler.GetMethod("ClearCache");
                Assert.NotNull(clearCache);
                clearCache.Invoke(null, new object[] { null });

                Assert.Equal(ExpectedJson, JsonSerializer.Serialize(value, typeInfo));
                Assert.Equal(ExpectedJson, JsonSerializer.Serialize(value, recursiveType, options));
                Assert.Equal(ExpectedJson, JsonSerializer.Serialize(JsonSerializer.Deserialize(ExpectedJson, recursiveType, options), recursiveType, options));

                loadContext.Unload();
                return new WeakReference(loadContext);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void Net60GeneratedContext_InCollectibleLoadContext_SerializesThroughContextOptionsAndUnloads()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    WeakReference loadContext = RoundtripNet60ContextFromCollectibleLoadContext();

                    for (int i = 0; i < 10 && loadContext.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(loadContext.IsAlive);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference RoundtripNet60ContextFromCollectibleLoadContext()
            {
                const string WeatherJson = """{"Date":"0001-01-01T00:00:00+00:00","TemperatureCelsius":10,"Summary":"I am a string","DatesAvailable":["0001-01-01T00:00:00+00:00"],"TemperatureRanges":{"key":{"Low":0,"High":5}},"SummaryWords":["word1","word2"]}""";

                var loadContext = new AssemblyLoadContext(nameof(Net60GeneratedContext_InCollectibleLoadContext_SerializesThroughContextOptionsAndUnloads), isCollectible: true);
                Assembly assembly = loadContext.LoadFromAssemblyPath(typeof(CacheTests).Assembly.Location);
                Type contextType = assembly.GetType("System.Text.Json.Tests.SourceGenRegressionTests.Net60.Net60GeneratedContext", throwOnError: true)!;
                Type customConverterType = assembly.GetType("System.Text.Json.Tests.SourceGenRegressionTests.Net60.ClassWithCustomConverter", throwOnError: true)!;
                Type weatherType = assembly.GetType("System.Text.Json.Tests.SourceGenRegressionTests.Net60.WeatherForecastWithPOCOs", throwOnError: true)!;
                Assert.True(contextType.IsCollectible);

                var context = (JsonSerializerContext)contextType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
                JsonSerializerOptions options = context.Options;

                object customConverterValue = JsonSerializer.Deserialize("42", customConverterType, options)!;
                Assert.Equal("42", JsonSerializer.Serialize(customConverterValue, customConverterType, options));

                object weather = JsonSerializer.Deserialize(WeatherJson, weatherType, options)!;
                string json = JsonSerializer.Serialize(weather, weatherType, options);
                Assert.Contains("\"word2\"", json);
                Assert.Contains("\"High\":5", json);
                Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(json, weatherType, options), weatherType, options));

                loadContext.Unload();
                return new WeakReference(loadContext);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void CustomResolverBoundToItsOwnOptions_ResolvesCollectibleTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(CustomResolverBoundToItsOwnOptions_ResolvesCollectibleTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = Activator.CreateInstance(collectibleType)!;

                    var resolver = new OptionsBoundTypeInfoResolver();
                    var options = new JsonSerializerOptions { TypeInfoResolver = resolver };
                    resolver.BoundOptions = options;

                    Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, collectibleType, options));
                    Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, collectibleType, options));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void ResolverReturningMetadataOfUnrelatedOptions_IsStillRejectedForCollectibleTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(ResolverReturningMetadataOfUnrelatedOptions_IsStillRejectedForCollectibleTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    object value = Activator.CreateInstance(collectibleType)!;

                    Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, collectibleType, JsonSerializerOptions.Default));
                    Assert.NotNull(JsonSerializerOptions.Default.GetTypeInfo(collectibleType));

                    var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultOptionsForwardingTypeInfoResolver() };

                    Assert.Throws<InvalidOperationException>(() => options.GetTypeInfo(collectibleType));
                    Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(value, collectibleType, options));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void EquivalentOptionsSharingAContext_DoNotLendBoundMetadataToCollectibleTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(EquivalentOptionsSharingAContext_DoNotLendBoundMetadataToCollectibleTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(EmptyClassLoadedIntoCollectibleContext));

                    var resolver = new OptionsBoundTypeInfoResolver();
                    var first = new JsonSerializerOptions { TypeInfoResolver = resolver };
                    var second = new JsonSerializerOptions { TypeInfoResolver = resolver };
                    resolver.BoundOptions = second;
                    first.MakeReadOnly();
                    second.MakeReadOnly();

                    Assert.Throws<InvalidOperationException>(() => first.GetTypeInfo(typeof(ClassWithObjectProperty)));
                    Assert.Throws<InvalidOperationException>(() => second.GetTypeInfo(typeof(ClassWithObjectProperty)));
                    Assert.Throws<InvalidOperationException>(() => first.GetTypeInfo(collectibleType));
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void JsonSerializerOptionsUpdateHandler_ClearsCopyRetainedByCollectibleTypeMetadata()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(JsonSerializerOptionsUpdateHandler_ClearsCopyRetainedByCollectibleTypeMetadata), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    var options = new JsonSerializerOptions();
                    options.MakeReadOnly(populateMissingResolver: true);

                    JsonSerializerOptions copy = options.GetTypeInfo(collectibleType).Options;
                    Assert.NotSame(options, copy);

                    JsonTypeInfo before = copy.GetTypeInfo(typeof(ClassWithObjectProperty));
                    Assert.Same(before, copy.GetTypeInfo(typeof(ClassWithObjectProperty)));

                    Type updateHandler = typeof(JsonSerializerOptions).Assembly.GetType("System.Text.Json.JsonSerializerOptionsUpdateHandler", throwOnError: true, ignoreCase: false);
                    MethodInfo clearCache = updateHandler.GetMethod("ClearCache");
                    Assert.NotNull(clearCache);
                    clearCache.Invoke(null, new object[] { null });

                    Assert.NotSame(before, copy.GetTypeInfo(typeof(ClassWithObjectProperty)));
                    GC.KeepAlive(loadContext);
                    GC.KeepAlive(options);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void ReleasedCollectibleTypeContext_DoesNotKeepRetainedCopyAliveAfterRewarming()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(ReleasedCollectibleTypeContext_DoesNotKeepRetainedCopyAliveAfterRewarming), isCollectible: true);
                    Type firstType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
                    Type secondType = LoadCollectibleCopy(loadContext, typeof(RecursiveClassLoadedIntoCollectibleContext));

                    JsonTypeInfo?[] holder = new JsonTypeInfo?[1];
                    WeakReference options = StoreTypeInfoFromTransientOptions(holder, firstType);

                    for (int i = 0; i < 10 && options.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(options.IsAlive);

                    for (int i = 0; i < 3; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    WeakReference copy = RewarmThroughRetainedMetadata(holder, secondType);
                    holder[0] = null;

                    for (int i = 0; i < 10 && copy.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(copy.IsAlive);
                    GC.KeepAlive(secondType);
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference StoreTypeInfoFromTransientOptions(JsonTypeInfo?[] holder, Type collectibleType)
            {
                var options = new JsonSerializerOptions { AllowTrailingCommas = true };
                options.MakeReadOnly(populateMissingResolver: true);
                holder[0] = options.GetTypeInfo(collectibleType);
                return new WeakReference(options);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference RewarmThroughRetainedMetadata(JsonTypeInfo?[] holder, Type anotherCollectibleType)
            {
                JsonSerializerOptions copy = holder[0]!.Options;
                Assert.NotNull(copy.GetTypeInfo(anotherCollectibleType));
                return new WeakReference(copy);
            }
        }

        [ConditionalFact(typeof(CacheTests), nameof(IsRemoteExecutorAndReflectionEmitSupported))]
        public static void UnionWithCollectibleSubclassOfCase_DoesNotPreventUnloading()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var options = new JsonSerializerOptions();
                    options.MakeReadOnly(populateMissingResolver: true);
                    JsonTypeInfo unionTypeInfo = options.GetTypeInfo(typeof(UnionOverNonSealedCase));

                    WeakReference dynamicType = SerializeUnionHoldingCollectibleSubclass(options);

                    for (int i = 0; i < 10 && dynamicType.IsAlive; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.False(dynamicType.IsAlive);
                    GC.KeepAlive(unionTypeInfo);
                    GC.KeepAlive(options);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference SerializeUnionHoldingCollectibleSubclass(JsonSerializerOptions options)
            {
                Type dynamicType = CreateCollectibleUnionCaseSubclass();
                var caseValue = (NonSealedUnionCase)Activator.CreateInstance(dynamicType)!;
                caseValue.Id = 7;
                var union = new UnionOverNonSealedCase(caseValue);

                Assert.Equal("""{"Id":7}""", JsonSerializer.Serialize(union, options));
                Assert.Equal("""{"Id":7}""", JsonSerializer.Serialize(union, options));
                return new WeakReference(dynamicType);
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor, typeof(CancelEventArgsLoadedIntoCollectibleContext), """{"$type":"cancel","Cancel":false}""")]
        [InlineData(JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor, typeof(EventArgsLoadedIntoCollectibleContext), "{}")]
        [InlineData(JsonUnknownDerivedTypeHandling.FallBackToBaseType, typeof(CancelEventArgsLoadedIntoCollectibleContext), "{}")]
        public static void CollectibleRuntimeTypes_SerializeConsistentlyThroughPolymorphicBaseTypes(JsonUnknownDerivedTypeHandling unknownDerivedTypeHandling, Type runtimeType, string expectedJson)
        {
            RemoteExecutor.Invoke(static (handling, typeName, expectedJson) =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(CollectibleRuntimeTypes_SerializeConsistentlyThroughPolymorphicBaseTypes), isCollectible: true);
                    Type collectibleType = LoadCollectibleCopy(loadContext, Type.GetType(typeName, throwOnError: true)!);
                    Assert.True(collectibleType.IsCollectible);
                    var value = (EventArgs)Activator.CreateInstance(collectibleType)!;

                    WeakReference[] options = SerializeTwiceWithNewPolymorphicOptionsInstances(Enum.Parse<JsonUnknownDerivedTypeHandling>(handling), value, expectedJson, count: 20);

                    for (int i = 0; i < 10 && options.Any(o => o.IsAlive); i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.All(options, o => Assert.False(o.IsAlive));
                    GC.KeepAlive(value);
                    GC.KeepAlive(loadContext);
                }, unknownDerivedTypeHandling.ToString(), runtimeType.AssemblyQualifiedName!, expectedJson, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference[] SerializeTwiceWithNewPolymorphicOptionsInstances(JsonUnknownDerivedTypeHandling handling, EventArgs value, string expectedJson, int count)
            {
                var result = new WeakReference[count];
                for (int i = 0; i < count; i++)
                {
                    JsonSerializerOptions options = CreatePolymorphicOptions(handling);
                    Assert.Equal(expectedJson, JsonSerializer.Serialize(value, options));
                    Assert.Equal(expectedJson, JsonSerializer.Serialize(value, options));
                    result[i] = new WeakReference(options);
                }

                return result;
            }
        }

        [ConditionalFact(typeof(CacheTests), nameof(IsRemoteExecutorAndReflectionEmitSupported))]
        public static void OptionsInstancesUsedWithCollectibleUnionValues_AreNotKeptAliveByTheTypes()
        {
            RemoteExecutor.Invoke(static () =>
                {
                    var loadContext = new AssemblyLoadContext(nameof(OptionsInstancesUsedWithCollectibleUnionValues_AreNotKeptAliveByTheTypes), isCollectible: true);
                    Type unmatchedType = LoadCollectibleCopy(loadContext, typeof(EmptyClassLoadedIntoCollectibleContext));
                    var matched = new UnionOverNonSealedCase((NonSealedUnionCase)Activator.CreateInstance(CreateCollectibleUnionCaseSubclass())!);
                    var unmatched = new UnionOverNonSealedCase("value") { Value = Activator.CreateInstance(unmatchedType) };

                    WeakReference[] options = SerializeUnionsWithNewOptionsInstances(matched, unmatched, count: 20);

                    for (int i = 0; i < 10 && options.Any(o => o.IsAlive); i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    Assert.All(options, o => Assert.False(o.IsAlive));
                    GC.KeepAlive(matched);
                    GC.KeepAlive(unmatched);
                    GC.KeepAlive(loadContext);
                }, new RemoteInvokeOptions() {
                    TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
                }).Dispose();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference[] SerializeUnionsWithNewOptionsInstances(UnionOverNonSealedCase matched, UnionOverNonSealedCase unmatched, int count)
            {
                var result = new WeakReference[count];
                for (int i = 0; i < count; i++)
                {
                    var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
                    Assert.Equal("""{"Id":0}""", JsonSerializer.Serialize(matched, options));
                    Assert.Equal("""{"Id":0}""", JsonSerializer.Serialize(matched, options));

                    JsonException first = Assert.Throws<JsonException>(() => JsonSerializer.Serialize(unmatched, options));
                    JsonException second = Assert.Throws<JsonException>(() => JsonSerializer.Serialize(unmatched, options));
                    Assert.Contains(nameof(EmptyClassLoadedIntoCollectibleContext), first.Message);
                    Assert.Equal(first.Message, second.Message);
                    result[i] = new WeakReference(options);
                }

                return result;
            }
        }

        private static Type CreateCollectibleUnionCaseSubclass()
        {
            AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CollectibleUnionCaseAssembly"), AssemblyBuilderAccess.RunAndCollect);
            TypeBuilder typeBuilder = assembly.DefineDynamicModule("CollectibleUnionCaseAssembly").DefineType("CollectibleCaseSubclass", TypeAttributes.Public | TypeAttributes.Class, typeof(NonSealedUnionCase));
            typeBuilder.DefineDefaultConstructor(MethodAttributes.Public);
            Type dynamicType = typeBuilder.CreateType();
            Assert.True(dynamicType.IsCollectible);
            return dynamicType;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] SerializeWithNewOptionsInstances(Type type, object value, int count, List<WeakReference>? metadataOptions = null)
        {
            var result = new WeakReference[count];
            for (int i = 0; i < count; i++)
            {
                var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
                Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, type, options));
                result[i] = new WeakReference(options);

                if (metadataOptions is not null)
                {
                    JsonSerializerOptions copy = options.GetTypeInfo(type).Options;
                    Assert.NotSame(options, copy);
                    metadataOptions.Add(new WeakReference(copy));
                }
            }

            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] SerializeWithNewOptionsInstancesWithModifiedResolverChain(Type type, object value, int count)
        {
            var result = new WeakReference[count];
            for (int i = 0; i < count; i++)
            {
                var options = new JsonSerializerOptions();
                options.TypeInfoResolverChain.Add(new DefaultJsonTypeInfoResolver());
                Assert.Equal("""{"Name":null,"Number":0,"Child":null}""", JsonSerializer.Serialize(value, type, options));
                result[i] = new WeakReference(options);
            }

            return result;
        }

        public enum CollectibleTypeScenario
        {
            DefaultOptions,
            WebOptions,
            TransientOptionsEquivalentToLongLivedOptions,
            LongLivedOptionsWithCustomResolver,
            ObjectRootValue,
            CollectionsOfCollectibleType,
            PolymorphicFallBackToNearestAncestor,
            PolymorphicFallBackToBaseType,
        }

        private static JsonSerializerOptions CreateLongLivedOptions(CollectibleTypeScenario scenario)
        {
            switch (scenario)
            {
                case CollectibleTypeScenario.DefaultOptions:
                case CollectibleTypeScenario.ObjectRootValue:
                case CollectibleTypeScenario.CollectionsOfCollectibleType:
                    return JsonSerializerOptions.Default;

                case CollectibleTypeScenario.WebOptions:
                    return JsonSerializerOptions.Web;

                case CollectibleTypeScenario.TransientOptionsEquivalentToLongLivedOptions:
                    var options = new JsonSerializerOptions { IncludeFields = true };
                    JsonSerializer.Serialize(42, options);
                    return options;

                case CollectibleTypeScenario.LongLivedOptionsWithCustomResolver:
                    return new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

                case CollectibleTypeScenario.PolymorphicFallBackToNearestAncestor:
                    return CreatePolymorphicOptions(JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor);

                case CollectibleTypeScenario.PolymorphicFallBackToBaseType:
                    return CreatePolymorphicOptions(JsonUnknownDerivedTypeHandling.FallBackToBaseType);

                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }

        private static JsonSerializerOptions CreatePolymorphicOptions(JsonUnknownDerivedTypeHandling unknownDerivedTypeHandling) =>
            new JsonSerializerOptions
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver
                {
                    Modifiers =
                    {
                        typeInfo =>
                        {
                            if (typeInfo.Type == typeof(EventArgs))
                            {
                                typeInfo.PolymorphismOptions = new JsonPolymorphismOptions
                                {
                                    UnknownDerivedTypeHandling = unknownDerivedTypeHandling,
                                    DerivedTypes = { new JsonDerivedType(typeof(CancelEventArgs), "cancel") },
                                };
                            }
                        }
                    }
                }
            };

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RoundtripTypeFromCollectibleLoadContext(CollectibleTypeScenario scenario, JsonSerializerOptions longLivedOptions)
        {
            const string ExpectedJson = """{"Name":"name","Number":42,"Child":{"Numbers":[1,2]}}""";

            var loadContext = new AssemblyLoadContext(scenario.ToString(), isCollectible: true);
            Type collectibleType = LoadCollectibleCopy(loadContext, typeof(ClassLoadedIntoCollectibleContext));
            Assert.True(collectibleType.IsCollectible);

            switch (scenario)
            {
                case CollectibleTypeScenario.DefaultOptions:
                case CollectibleTypeScenario.WebOptions:
                case CollectibleTypeScenario.LongLivedOptionsWithCustomResolver:
                    object value = JsonSerializer.Deserialize(ExpectedJson, collectibleType, longLivedOptions)!;
                    Assert.Equal(ExpectedJson, JsonSerializer.Serialize(value, collectibleType, JsonSerializerOptions.Default));
                    Assert.NotNull(JsonSerializer.Serialize(value, collectibleType, longLivedOptions));
                    break;

                case CollectibleTypeScenario.TransientOptionsEquivalentToLongLivedOptions:
                    var transientOptions = new JsonSerializerOptions { IncludeFields = true };
                    value = JsonSerializer.Deserialize(ExpectedJson, collectibleType, transientOptions)!;
                    Assert.Equal(ExpectedJson, JsonSerializer.Serialize(value, collectibleType, transientOptions));
                    break;

                case CollectibleTypeScenario.ObjectRootValue:
                    value = JsonSerializer.Deserialize(ExpectedJson, collectibleType, longLivedOptions)!;
                    Assert.Equal(ExpectedJson, JsonSerializer.Serialize<object>(value, longLivedOptions));
                    Assert.Equal($$"""{"Value":{{ExpectedJson}}}""", JsonSerializer.Serialize(new ClassWithObjectProperty { Value = value }, longLivedOptions));
                    break;

                case CollectibleTypeScenario.CollectionsOfCollectibleType:
                    Type listType = typeof(List<>).MakeGenericType(collectibleType);
                    Type dictionaryType = typeof(Dictionary<,>).MakeGenericType(typeof(string), collectibleType);
                    Type arrayType = collectibleType.MakeArrayType();
                    Assert.True(listType.IsCollectible);
                    Assert.Equal($"[{ExpectedJson}]", JsonSerializer.Serialize(JsonSerializer.Deserialize($"[{ExpectedJson}]", listType, longLivedOptions), listType, longLivedOptions));
                    Assert.Equal($"[{ExpectedJson}]", JsonSerializer.Serialize(JsonSerializer.Deserialize($"[{ExpectedJson}]", arrayType, longLivedOptions), arrayType, longLivedOptions));
                    Assert.Equal($$"""{"key":{{ExpectedJson}}}""", JsonSerializer.Serialize(JsonSerializer.Deserialize($$"""{"key":{{ExpectedJson}}}""", dictionaryType, longLivedOptions), dictionaryType, longLivedOptions));
                    break;

                case CollectibleTypeScenario.PolymorphicFallBackToNearestAncestor:
                    Type derivedType = LoadCollectibleCopy(loadContext, typeof(CancelEventArgsLoadedIntoCollectibleContext));
                    Assert.Equal("""{"$type":"cancel","Cancel":false}""", JsonSerializer.Serialize((EventArgs)Activator.CreateInstance(derivedType)!, longLivedOptions));
                    break;

                case CollectibleTypeScenario.PolymorphicFallBackToBaseType:
                    derivedType = LoadCollectibleCopy(loadContext, typeof(CancelEventArgsLoadedIntoCollectibleContext));
                    Assert.Equal("{}", JsonSerializer.Serialize((EventArgs)Activator.CreateInstance(derivedType)!, longLivedOptions));
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario));
            }

            loadContext.Unload();
            return new WeakReference(loadContext);
        }

        private static Type LoadCollectibleCopy(AssemblyLoadContext loadContext, Type type)
        {
            Assembly assembly = loadContext.Assemblies.FirstOrDefault() ?? loadContext.LoadFromAssemblyPath(type.Assembly.Location);
            Type collectibleType = assembly.GetType(type.FullName!, throwOnError: true)!;
            Assert.NotSame(type, collectibleType);
            return collectibleType;
        }

        public class EmptyClassLoadedIntoCollectibleContext
        {
        }

        public class ClassLoadedIntoCollectibleContext
        {
            public string? Name { get; set; }
            public int Number { get; set; }
            public ChildOfClassLoadedIntoCollectibleContext? Child { get; set; }
        }

        public class RecursiveClassLoadedIntoCollectibleContext
        {
            public RecursiveClassLoadedIntoCollectibleContext? Next { get; set; }
        }

        public class ChildOfClassLoadedIntoCollectibleContext
        {
            public int[]? Numbers { get; set; }
        }

        public class CancelEventArgsLoadedIntoCollectibleContext : CancelEventArgs
        {
            public int Number { get; set; }
        }

        public class EventArgsLoadedIntoCollectibleContext : EventArgs
        {
        }

        public class BaseTypeConverterFactory : JsonConverterFactory
        {
            public override bool CanConvert(Type typeToConvert) =>
                typeToConvert.IsCollectible && typeToConvert.BaseType == typeof(CancelEventArgs);

            public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
                options.GetConverter(typeof(CancelEventArgs));
        }

        public class ClassWithObjectProperty
        {
            public object? Value { get; set; }
        }

        public class DefaultOptionsForwardingTypeInfoResolver : IJsonTypeInfoResolver
        {
            public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
                JsonSerializerOptions.Default.GetTypeInfo(type);
        }

        public class OptionsBoundTypeInfoResolver : IJsonTypeInfoResolver
        {
            public JsonSerializerOptions? BoundOptions { get; set; }

            public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
                new DefaultJsonTypeInfoResolver().GetTypeInfo(type, BoundOptions!);
        }

        public class NonSealedUnionCase
        {
            public int Id { get; set; }
        }

        [Union]
        public class UnionOverNonSealedCase
        {
            public UnionOverNonSealedCase(NonSealedUnionCase value) { Value = value; }
            public UnionOverNonSealedCase(string value) { Value = value; }
            public object? Value { get; set; }
        }
#endif

        [ActiveIssue("https://github.com/dotnet/runtime/issues/66232", TargetFrameworkMonikers.NetFramework)]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void JsonSerializerOptions_ReuseConverterCaches()
        {
            // This test uses reflection to:
            // - Access JsonSerializerOptions._cachingContext._options
            // - Access JsonSerializerOptions.EqualityComparer.AreEquivalent
            //
            // If either of them changes, this test will need to be kept in sync.

            RemoteExecutor.Invoke(static () =>
            {
                Func<JsonSerializerOptions, JsonSerializerOptions?> getCacheOptions = CreateCacheOptionsAccessor();
                IEqualityComparer<JsonSerializerOptions> equalityComparer = CreateEqualityComparerAccessor();

                foreach (var args in GetJsonSerializerOptions())
                {
                    var options = (JsonSerializerOptions)args[0];
                    Assert.Null(getCacheOptions(options));

                    JsonSerializer.Serialize(42, options);

                    JsonSerializerOptions originalCacheOptions = getCacheOptions(options);
                    Assert.NotNull(originalCacheOptions);
                    Assert.True(equalityComparer.Equals(options, originalCacheOptions));
                    Assert.Equal(equalityComparer.GetHashCode(options), equalityComparer.GetHashCode(originalCacheOptions));

                    for (int i = 0; i < 5; i++)
                    {
                        var options2 = new JsonSerializerOptions(options);
                        Assert.Null(getCacheOptions(options2));

                        JsonSerializer.Serialize(42, options2);

                        Assert.True(equalityComparer.Equals(options2, originalCacheOptions));
                        Assert.Equal(equalityComparer.GetHashCode(options2), equalityComparer.GetHashCode(originalCacheOptions));
                        Assert.Same(originalCacheOptions, getCacheOptions(options2));
                    }
                }
            }, new RemoteInvokeOptions() {
                TimeOut = RemoteExecutor.FailWaitTimeoutMilliseconds * PlatformDetection.SlowRuntimeTimeoutModifier
            }).Dispose();

            static Func<JsonSerializerOptions, JsonSerializerOptions?> CreateCacheOptionsAccessor()
            {
                FieldInfo cacheField = typeof(JsonSerializerOptions).GetField("_cachingContext", BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(cacheField);
                PropertyInfo optionsField = cacheField.FieldType.GetProperty("Options", BindingFlags.Public | BindingFlags.Instance);
                Assert.NotNull(optionsField);
                return options =>
                {
                    object? cache = cacheField.GetValue(options);
                    return cache is null ? null : (JsonSerializerOptions)optionsField.GetValue(cache);
                };
            }
        }

        public static IEnumerable<object[]> GetJsonSerializerOptions()
        {
            yield return new[] { new JsonSerializerOptions() };
            yield return new[] { new JsonSerializerOptions(JsonSerializerDefaults.Web) };
            yield return new[] { new JsonSerializerOptions { WriteIndented = true } };
            yield return new[] { new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } } };
        }

        [Fact]
        public static void JsonSerializerOptions_EqualityComparer_ChangingAnySettingShouldReturnFalse()
        {
            // This test uses reflection to:
            // - Access JsonSerializerOptions.EqualityComparer.AreEquivalent
            // - All public setters in JsonSerializerOptions
            //
            // If either of them changes, this test will need to be kept in sync.
            IEqualityComparer<JsonSerializerOptions> equalityComparer = CreateEqualityComparerAccessor();

            (PropertyInfo prop, object value)[] propertySettersAndValues = GetPropertiesWithSettersAndNonDefaultValues().ToArray();

            // Ensure we're testing equality for all JsonSerializerOptions settings
            foreach (PropertyInfo prop in GetAllPublicPropertiesWithSetters().Except(propertySettersAndValues.Select(x => x.prop)))
            {
                Assert.Fail($"{nameof(GetPropertiesWithSettersAndNonDefaultValues)} missing property declaration for {prop.Name}, please update the method.");
            }

            Assert.True(equalityComparer.Equals(JsonSerializerOptions.Default, JsonSerializerOptions.Default));
            Assert.Equal(equalityComparer.GetHashCode(JsonSerializerOptions.Default), equalityComparer.GetHashCode(JsonSerializerOptions.Default));

            foreach ((PropertyInfo prop, object? value) in propertySettersAndValues)
            {
                var options = new JsonSerializerOptions();
                prop.SetValue(options, value);

                Assert.True(equalityComparer.Equals(options, options));
                Assert.Equal(equalityComparer.GetHashCode(options), equalityComparer.GetHashCode(options));

                Assert.False(equalityComparer.Equals(JsonSerializerOptions.Default, options));
                Assert.NotEqual(equalityComparer.GetHashCode(JsonSerializerOptions.Default), equalityComparer.GetHashCode(options));
            }

            static IEnumerable<(PropertyInfo, object)> GetPropertiesWithSettersAndNonDefaultValues()
            {
                yield return (GetProp(nameof(JsonSerializerOptions.AllowOutOfOrderMetadataProperties)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.AllowTrailingCommas)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.DefaultBufferSize)), 42);
                yield return (GetProp(nameof(JsonSerializerOptions.Encoder)), JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
                yield return (GetProp(nameof(JsonSerializerOptions.DictionaryKeyPolicy)), JsonNamingPolicy.CamelCase);
                yield return (GetProp(nameof(JsonSerializerOptions.IgnoreNullValues)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.DefaultIgnoreCondition)), JsonIgnoreCondition.WhenWritingDefault);
                yield return (GetProp(nameof(JsonSerializerOptions.NumberHandling)), JsonNumberHandling.AllowReadingFromString);
                yield return (GetProp(nameof(JsonSerializerOptions.PreferredObjectCreationHandling)), JsonObjectCreationHandling.Populate);
                yield return (GetProp(nameof(JsonSerializerOptions.UnmappedMemberHandling)), JsonUnmappedMemberHandling.Disallow);
                yield return (GetProp(nameof(JsonSerializerOptions.IgnoreReadOnlyProperties)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.IgnoreReadOnlyFields)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.IncludeFields)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.MaxDepth)), 11);
                yield return (GetProp(nameof(JsonSerializerOptions.NewLine)), Environment.NewLine.Length is 1 ? "\r\n" : "\n");
                yield return (GetProp(nameof(JsonSerializerOptions.PropertyNamingPolicy)), JsonNamingPolicy.CamelCase);
                yield return (GetProp(nameof(JsonSerializerOptions.PropertyNameCaseInsensitive)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.ReadCommentHandling)), JsonCommentHandling.Skip);
                yield return (GetProp(nameof(JsonSerializerOptions.UnknownTypeHandling)), JsonUnknownTypeHandling.JsonNode);
                yield return (GetProp(nameof(JsonSerializerOptions.WriteIndented)), true);
                yield return (GetProp(nameof(JsonSerializerOptions.RespectNullableAnnotations)), !JsonSerializerOptions.Default.RespectNullableAnnotations);
                yield return (GetProp(nameof(JsonSerializerOptions.RespectRequiredConstructorParameters)), !JsonSerializerOptions.Default.RespectRequiredConstructorParameters);
                yield return (GetProp(nameof(JsonSerializerOptions.IndentCharacter)), '\t');
                yield return (GetProp(nameof(JsonSerializerOptions.IndentSize)), 1);
                yield return (GetProp(nameof(JsonSerializerOptions.ReferenceHandler)), ReferenceHandler.Preserve);
                yield return (GetProp(nameof(JsonSerializerOptions.TypeInfoResolver)), new DefaultJsonTypeInfoResolver());
                yield return (GetProp(nameof(JsonSerializerOptions.AllowDuplicateProperties)), false /* true is default */);
                yield return (GetProp(nameof(JsonSerializerOptions.InferClosedTypePolymorphism)), true);

                static PropertyInfo GetProp(string name)
                {
                    PropertyInfo property = typeof(JsonSerializerOptions).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                    Assert.True(property.CanWrite);
                    return property;
                }
            }

            static IEnumerable<PropertyInfo> GetAllPublicPropertiesWithSetters()
                => typeof(JsonSerializerOptions)
                    .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.CanWrite);
        }

        [Fact]
        public static void JsonSerializerOptions_EqualityComparer_ApplyingJsonSerializerContextShouldReturnFalse()
        {
            // This test uses reflection to:
            // - Access JsonSerializerOptions.EqualityComparer
            //
            // If either of them changes, this test will need to be kept in sync.

            IEqualityComparer<JsonSerializerOptions> equalityComparer = CreateEqualityComparerAccessor();
            var options1 = new JsonSerializerOptions { WriteIndented = true };
            var options2 = new JsonSerializerOptions { WriteIndented = true };

            Assert.True(equalityComparer.Equals(options1, options2));
            Assert.Equal(equalityComparer.GetHashCode(options1), equalityComparer.GetHashCode(options2));

            _ = new MyJsonContext(options1); // Associate copy with a JsonSerializerContext
            Assert.False(equalityComparer.Equals(options1, options2));
            Assert.NotEqual(equalityComparer.GetHashCode(options1), equalityComparer.GetHashCode(options2));
        }

        private class MyJsonContext : JsonSerializerContext
        {
            public MyJsonContext(JsonSerializerOptions options) : base(options) { }

            public override JsonTypeInfo? GetTypeInfo(Type _) => null;

            protected override JsonSerializerOptions? GeneratedSerializerOptions => Options;
        }

        public static IEqualityComparer<JsonSerializerOptions> CreateEqualityComparerAccessor()
        {
            Type equalityComparerType = typeof(JsonSerializerOptions).GetNestedType("EqualityComparer", BindingFlags.NonPublic);
            Assert.NotNull(equalityComparerType);
            return (IEqualityComparer<JsonSerializerOptions>)Activator.CreateInstance(equalityComparerType, nonPublic: true);
        }

        public static IEnumerable<object[]> WriteSuccessCases
        {
            get
            {
                return TestData.WriteSuccessCases;
            }
        }
    }
}
