// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using Xunit;

namespace System.Text.Json.Nodes.Tests
{
    // Regression tests for https://github.com/dotnet/runtime/issues/138469.
    // When a JsonObject or JsonArray mutator throws, the collection, the node passed in
    // and any replaced value must be left unchanged.
    public static class JsonNodeMutationFailureTests
    {
        private static JsonNode CreateNodeWithParent(out JsonArray owner)
        {
            JsonNode node = JsonValue.Create(42);
            owner = new JsonArray { node };
            return node;
        }

        private static void AssertJson(string expected, JsonNode node) =>
            Assert.Equal(expected, node.ToJsonString());

        [Fact]
        public static void JsonObject_Add_NodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => target.Add("name", node));

            Assert.Equal(0, target.Count);
            Assert.Same(owner, node.Parent);

            // The natural recovery of retrying with a clone now succeeds.
            target.Add("name", node.DeepClone());
            AssertJson("""{"name":42}""", target);
        }

        [Fact]
        public static void JsonObject_Add_KeyValuePair_NodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => target.Add(new KeyValuePair<string, JsonNode?>("name", node)));

            Assert.Equal(0, target.Count);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Add_Self_LeavesObjectUnchanged()
        {
            var obj = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => obj.Add("self", obj));

            Assert.Equal(0, obj.Count);
            AssertJson("{}", obj);
        }

        [Fact]
        public static void JsonObject_Add_DuplicateKey_TakesPrecedenceAndLeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["name"] = 1 };

            Assert.Throws<ArgumentException>(() => target.Add("name", node));

            AssertJson("""{"name":1}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_TryAdd_NodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => target.TryAdd("name", node));
            Assert.Throws<InvalidOperationException>(() => target.TryAdd("name", node, out _));

            Assert.Equal(0, target.Count);
            Assert.Same(owner, node.Parent);

            Assert.True(target.TryAdd("name", node.DeepClone()));
        }

        [Fact]
        public static void JsonObject_TryAdd_Self_LeavesObjectUnchanged()
        {
            var obj = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => obj.TryAdd("self", obj));

            Assert.Equal(0, obj.Count);
        }

        [Fact]
        public static void JsonObject_TryAdd_ExistingKey_NodeAlreadyHasParent_ReturnsFalse()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["name"] = 1 };

            Assert.False(target.TryAdd("name", node));

            AssertJson("""{"name":1}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Indexer_AddNodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["other"] = 1 };

            Assert.Throws<InvalidOperationException>(() => target["name"] = node);

            AssertJson("""{"other":1}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Indexer_ReplaceWithNodeAlreadyHasParent_RestoresPreviousValue()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(1);
            var target = new JsonObject { ["name"] = previous };

            Assert.Throws<InvalidOperationException>(() => target["name"] = node);

            Assert.Same(previous, target["name"]);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
            AssertJson("""{"name":1}""", target);
        }

        [Fact]
        public static void JsonObject_Indexer_ReplaceWithNullPreviousValue_RestoresNull()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["name"] = null };

            Assert.Throws<InvalidOperationException>(() => target["name"] = node);

            Assert.True(target.ContainsKey("name"));
            Assert.Null(target["name"]);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Indexer_Self_LeavesObjectUnchanged()
        {
            var obj = new JsonObject();

            Assert.Throws<InvalidOperationException>(() => obj["self"] = obj);

            Assert.Equal(0, obj.Count);

            JsonNode previous = JsonValue.Create(1);
            obj["self"] = previous;
            Assert.Throws<InvalidOperationException>(() => obj["self"] = obj);
            Assert.Same(previous, obj["self"]);
            Assert.Same(obj, previous.Parent);
        }

        [Fact]
        public static void JsonObject_Indexer_DescendantCycle_RestoresPreviousValue()
        {
            var child = new JsonObject { ["leaf"] = 1 };
            var root = new JsonObject { ["child"] = child };
            JsonNode previous = child["leaf"];

            Assert.Throws<InvalidOperationException>(() => child["leaf"] = root);

            Assert.Same(previous, child["leaf"]);
            Assert.Same(child, previous.Parent);
            Assert.Same(root, child.Parent);
        }

        [Fact]
        public static void JsonObject_Indexer_SameNode_Succeeds()
        {
            JsonNode value = JsonValue.Create(1);
            var obj = new JsonObject { ["name"] = value };

            obj["name"] = value;

            Assert.Same(value, obj["name"]);
            Assert.Same(obj, value.Parent);
        }

        [Fact]
        public static void JsonObject_SetAt_NodeAlreadyHasParent_RestoresPreviousValue()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = previous };

            Assert.Throws<InvalidOperationException>(() => target.SetAt(1, node));

            Assert.Same(previous, target["b"]);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
            AssertJson("""{"a":1,"b":2}""", target);
        }

        [Fact]
        public static void JsonObject_SetAt_WithPropertyName_NodeAlreadyHasParent_RestoresPreviousProperty()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = previous };

            Assert.Throws<InvalidOperationException>(() => target.SetAt(1, "c", node));

            Assert.Equal("b", target.GetAt(1).Key);
            Assert.Same(previous, target["b"]);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
            AssertJson("""{"a":1,"b":2}""", target);
        }

        [Fact]
        public static void JsonObject_SetAt_Self_RestoresPreviousValue()
        {
            JsonNode previous = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = previous };

            Assert.Throws<InvalidOperationException>(() => target.SetAt(1, target));
            Assert.Throws<InvalidOperationException>(() => target.SetAt(1, "c", target));

            Assert.Equal("b", target.GetAt(1).Key);
            Assert.Same(previous, target["b"]);
            Assert.Same(target, previous.Parent);
        }

        [Fact]
        public static void JsonObject_SetAt_SameNode_Succeeds()
        {
            JsonNode value = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = value };

            target.SetAt(1, value);
            Assert.Same(value, target["b"]);
            Assert.Same(target, value.Parent);

            target.SetAt(1, "c", value);
            Assert.Equal("c", target.GetAt(1).Key);
            Assert.Same(value, target["c"]);
            Assert.Same(target, value.Parent);
        }

        [Fact]
        public static void JsonObject_SetAt_InvalidArguments_LeaveObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = previous };

            Assert.Throws<ArgumentOutOfRangeException>(() => target.SetAt(5, node));
            Assert.Throws<ArgumentOutOfRangeException>(() => target.SetAt(-1, "c", null));
            Assert.Throws<ArgumentException>(() => target.SetAt(1, "a", node));
            Assert.Throws<ArgumentNullException>(() => target.SetAt(1, null, node));

            AssertJson("""{"a":1,"b":2}""", target);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_IListIndexer_NodeAlreadyHasParent_RestoresPreviousProperty()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(2);
            var target = new JsonObject { ["a"] = 1, ["b"] = previous };
            IList<KeyValuePair<string, JsonNode?>> list = target;

            Assert.Throws<InvalidOperationException>(() => list[1] = new KeyValuePair<string, JsonNode?>("c", node));

            Assert.Equal("b", target.GetAt(1).Key);
            Assert.Same(previous, target["b"]);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Insert_NodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["a"] = 1, ["b"] = 2 };

            Assert.Throws<InvalidOperationException>(() => target.Insert(1, "name", node));

            AssertJson("""{"a":1,"b":2}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Insert_Self_LeavesObjectUnchanged()
        {
            var target = new JsonObject { ["a"] = 1 };

            Assert.Throws<InvalidOperationException>(() => target.Insert(0, "self", target));

            AssertJson("""{"a":1}""", target);
        }

        [Fact]
        public static void JsonObject_Insert_InvalidArguments_LeaveObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["a"] = 1 };

            Assert.Throws<ArgumentOutOfRangeException>(() => target.Insert(5, "name", node));
            Assert.Throws<ArgumentException>(() => target.Insert(0, "a", node));
            Assert.Throws<ArgumentNullException>(() => target.Insert(0, null, node));

            AssertJson("""{"a":1}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_IListInsert_NodeAlreadyHasParent_LeavesObjectUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var target = new JsonObject { ["a"] = 1 };
            IList<KeyValuePair<string, JsonNode?>> list = target;

            Assert.Throws<InvalidOperationException>(() => list.Insert(0, new KeyValuePair<string, JsonNode?>("name", node)));

            AssertJson("""{"a":1}""", target);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_ReplaceWith_NodeAlreadyHasParent_RestoresPreviousValue()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            JsonNode previous = JsonValue.Create(1);
            var target = new JsonObject { ["name"] = previous };

            Assert.Throws<InvalidOperationException>(() => previous.ReplaceWith(node));

            Assert.Same(previous, target["name"]);
            Assert.Same(target, previous.Parent);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonObject_Constructor_Throws_DetachesAlreadyAttachedNodes()
        {
            JsonNode first = JsonValue.Create(1);
            JsonNode second = CreateNodeWithParent(out JsonArray owner);

            Assert.Throws<InvalidOperationException>(() => new JsonObject(new Dictionary<string, JsonNode?>
            {
                ["first"] = first,
                ["second"] = second,
            }));

            Assert.Null(first.Parent);
            Assert.Same(owner, second.Parent);

            JsonNode third = JsonValue.Create(3);
            Assert.Throws<ArgumentException>(() => new JsonObject(new[]
            {
                new KeyValuePair<string, JsonNode?>("third", third),
                new KeyValuePair<string, JsonNode?>("third", null),
            }));

            Assert.Null(third.Parent);
        }

        [Fact]
        public static void JsonArray_Insert_InvalidIndex_LeavesNodeUnchanged()
        {
            var array = new JsonArray();
            JsonNode value = JsonValue.Create(42);

            Assert.Throws<ArgumentOutOfRangeException>(() => array.Insert(1, value));
            Assert.Throws<ArgumentOutOfRangeException>(() => array.Insert(-1, value));

            Assert.Equal(0, array.Count);
            Assert.Null(value.Parent);

            array.Add(value);
            Assert.Same(array, value.Parent);
        }

        [Fact]
        public static void JsonArray_Insert_InvalidIndex_NullNode_Throws()
        {
            var array = new JsonArray { 1 };

            Assert.Throws<ArgumentOutOfRangeException>(() => array.Insert(5, null));

            AssertJson("[1]", array);
        }

        [Fact]
        public static void JsonArray_Insert_NodeAlreadyHasParent_TakesPrecedenceAndLeavesNodeUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var array = new JsonArray();

            Assert.Throws<InvalidOperationException>(() => array.Insert(5, node));

            Assert.Equal(0, array.Count);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonArray_Insert_Self_InvalidIndex_LeavesArrayUnchanged()
        {
            var array = new JsonArray();

            Assert.Throws<InvalidOperationException>(() => array.Insert(3, array));

            Assert.Equal(0, array.Count);
            Assert.Null(array.Parent);
        }

        [Fact]
        public static void JsonArray_Indexer_InvalidIndex_LeavesNodeUnchanged()
        {
            var array = new JsonArray { 1 };
            JsonNode value = JsonValue.Create(42);
            JsonNode first = array[0];

            Assert.Throws<ArgumentOutOfRangeException>(() => array[1] = value);
            Assert.Throws<ArgumentOutOfRangeException>(() => array[-1] = value);
            Assert.Throws<ArgumentOutOfRangeException>(() => array[5] = value);

            AssertJson("[1]", array);
            Assert.Same(first, array[0]);
            Assert.Same(array, first.Parent);
            Assert.Null(value.Parent);

            array.Add(value);
            Assert.Same(array, value.Parent);
        }

        [Fact]
        public static void JsonArray_Indexer_DisposedDocument_LeavesNodeUnchanged()
        {
            JsonDocument document = JsonDocument.Parse("[1]");
            JsonArray array = JsonArray.Create(document.RootElement)!;
            document.Dispose();
            JsonNode value = JsonValue.Create(42);

            Assert.Throws<ObjectDisposedException>(() => array[0] = value);

            Assert.Null(value.Parent);

            JsonNode listValue = JsonValue.Create(43);

            Assert.Throws<ObjectDisposedException>(() => ((IList<JsonNode?>)array)[0] = listValue);

            Assert.Null(listValue.Parent);
        }

        [Fact]
        public static void JsonArray_Indexer_InvalidIndex_NullNode_Throws()
        {
            var array = new JsonArray { 1 };

            Assert.Throws<ArgumentOutOfRangeException>(() => array[3] = null);

            AssertJson("[1]", array);
        }

        [Fact]
        public static void JsonArray_Indexer_NodeAlreadyHasParent_TakesPrecedenceAndLeavesNodeUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var array = new JsonArray { 1 };
            JsonNode first = array[0];

            Assert.Throws<InvalidOperationException>(() => array[0] = node);
            Assert.Throws<InvalidOperationException>(() => array[5] = node);

            Assert.Same(first, array[0]);
            Assert.Same(array, first.Parent);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonArray_Indexer_Replace_DetachesPreviousValue()
        {
            var array = new JsonArray { 1 };
            JsonNode first = array[0];
            JsonNode value = JsonValue.Create(42);

            array[0] = value;

            Assert.Same(value, array[0]);
            Assert.Same(array, value.Parent);
            Assert.Null(first.Parent);
        }

        [Fact]
        public static void JsonArray_ReplaceWith_InvalidIndexNotPossible_NodeAlreadyHasParent_LeavesArrayUnchanged()
        {
            JsonNode node = CreateNodeWithParent(out JsonArray owner);
            var array = new JsonArray { 1 };
            JsonNode first = array[0];

            Assert.Throws<InvalidOperationException>(() => first.ReplaceWith(node));

            Assert.Same(first, array[0]);
            Assert.Same(array, first.Parent);
            Assert.Same(owner, node.Parent);
        }

        [Fact]
        public static void JsonArray_Constructor_Throws_DetachesAlreadyAttachedNodes()
        {
            JsonNode first = JsonValue.Create(1);
            JsonNode second = CreateNodeWithParent(out JsonArray owner);

            Assert.Throws<InvalidOperationException>(() => new JsonArray(first, second));
            Assert.Null(first.Parent);
            Assert.Same(owner, second.Parent);

            JsonNode third = JsonValue.Create(3);
            Assert.Throws<InvalidOperationException>(() => new JsonArray(new JsonNode?[] { third, third }));
            Assert.Null(third.Parent);

            JsonNode fourth = JsonValue.Create(4);
            JsonNode fifth = CreateNodeWithParent(out JsonArray owner2);
            Assert.Throws<InvalidOperationException>(() => new JsonArray(new JsonNodeOptions(), fourth, fifth));
            Assert.Null(fourth.Parent);
            Assert.Same(owner2, fifth.Parent);
        }
    }
}
