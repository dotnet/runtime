// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    // A Task or a delegate that nests an array, a delegate or a Task, end to end.
    // The tests go through generated code; only what it cannot do is bound by hand.
    public class JSNestedTypesTest : JSInteropTestBase, IAsyncLifetime
    {
        #region Task of an array

        // A completed Task goes to JS, which hands the promise to a JSExport that awaits it and returns a Task, which comes back to C#.
        // Then the same with a Task that completes later.
        private static async Task AssertTaskOfArrayRoundTrips<T>(T[] value, Func<Task<T[]>, string, Task<T[]>> invoke, string exportName)
        {
            Assert.Equal(value, await invoke(Task.FromResult(value), exportName));

            var tcs = new TaskCompletionSource<T[]>();
            Task<T[]> result = invoke(tcs.Task, exportName);
            await Task.Yield();
            tcs.SetResult(value);
            Assert.Equal(value, await result);
        }

        [Fact]
        public Task TaskOfInt32Array() => AssertTaskOfArrayRoundTrips<int>([1, -2, int.MaxValue, int.MinValue],
            JavaScriptTestHelper.invoke1_TaskOfInt32Array, nameof(JavaScriptTestHelper.AwaitTaskOfInt32Array));

        [Fact]
        public Task TaskOfDoubleArray() => AssertTaskOfArrayRoundTrips<double>([1.5, -0.25, double.MaxValue],
            JavaScriptTestHelper.invoke1_TaskOfDoubleArray, nameof(JavaScriptTestHelper.AwaitTaskOfDoubleArray));

        [Fact]
        public Task TaskOfSingleArray() => AssertTaskOfArrayRoundTrips<float>([1.5f, -0.25f, float.MaxValue],
            JavaScriptTestHelper.invoke1_TaskOfSingleArray, nameof(JavaScriptTestHelper.AwaitTaskOfSingleArray));

        [Fact]
        public Task TaskOfByteArray() => AssertTaskOfArrayRoundTrips<byte>([0, 42, byte.MaxValue],
            JavaScriptTestHelper.invoke1_TaskOfByteArray, nameof(JavaScriptTestHelper.AwaitTaskOfByteArray));

        [Fact]
        public Task TaskOfStringArray() => AssertTaskOfArrayRoundTrips<string>(["a", "", null, "nested"],
            JavaScriptTestHelper.invoke1_TaskOfStringArray, nameof(JavaScriptTestHelper.AwaitTaskOfStringArray));

        [Fact]
        public Task TaskOfObjectArray() => AssertTaskOfArrayRoundTrips<object>(["a", 1.5, true, null],
            JavaScriptTestHelper.invoke1_TaskOfObjectArray, nameof(JavaScriptTestHelper.AwaitTaskOfObjectArray));

        [Fact]
        public async Task TaskOfJSObjectArray()
        {
            JSObject[] value = [JavaScriptTestHelper.createData("first"), JavaScriptTestHelper.createData("second")];
            JSObject[] result = await JavaScriptTestHelper.invoke1_TaskOfJSObjectArray(Task.FromResult(value), nameof(JavaScriptTestHelper.AwaitTaskOfJSObjectArray));
            Assert.Equal(new[] { "first", "second" }, result.Select(static data => data.GetPropertyAsString("name")));
        }

        [Fact]
        public async Task TaskOfNullArray()
        {
            Assert.Null(await JavaScriptTestHelper.invoke1_TaskOfInt32Array(Task.FromResult<int[]>(null), nameof(JavaScriptTestHelper.AwaitTaskOfInt32Array)));
        }

        // The JSExport returns a completed Task, which JS settles through the holder it created for the call.
        [Fact]
        public async Task TaskOfInt32ArrayFromCompletedJSExport()
        {
            int[] value = [1, 2, 3];
            Assert.Equal(value, await JavaScriptTestHelper.invoke1_Int32ArrayToTaskOfInt32Array(value, nameof(JavaScriptTestHelper.CompletedTaskOfInt32Array)));
        }

        [Fact]
        public async Task TaskOfStringArrayFromCompletedJSExport()
        {
            string[] value = ["a", "b"];
            Assert.Equal(value, await JavaScriptTestHelper.invoke1_StringArrayToTaskOfStringArray(value, nameof(JavaScriptTestHelper.CompletedTaskOfStringArray)));
        }

        [Fact]
        public async Task TaskOfObjectArrayFromCompletedJSExport()
        {
            object[] value = ["a", 2.5];
            Assert.Equal(value, await JavaScriptTestHelper.invoke1_ObjectArrayToTaskOfObjectArray(value, nameof(JavaScriptTestHelper.CompletedTaskOfObjectArray)));
        }

        [Fact]
        public async Task TaskOfInt32ArrayRejected()
        {
            var expected = new ArgumentException("nested");
            Task<int[]> result = JavaScriptTestHelper.invoke1_TaskOfInt32Array(Task.FromException<int[]>(expected), nameof(JavaScriptTestHelper.AwaitTaskOfInt32Array));
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() => result));

            var tcs = new TaskCompletionSource<int[]>();
            result = JavaScriptTestHelper.invoke1_TaskOfInt32Array(tcs.Task, nameof(JavaScriptTestHelper.AwaitTaskOfInt32Array));
            await Task.Yield();
            tcs.SetException(expected);
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() => result));
        }

        [Fact]
        public async Task TaskOfInt32ArrayEcho()
        {
            Assert.Null(JavaScriptTestHelper.echo1_TaskOfInt32Array(null));

            Task<int[]>? result = JavaScriptTestHelper.echo1_TaskOfInt32Array(Task.FromResult<int[]>([4, 5]));
            Assert.NotNull(result);
            Assert.Equal(new[] { 4, 5 }, await result);
        }

        // JS calls a [JSExport] that returns a Task<int[]>: completed when it returns, or completing later. Both give an Int32Array.
        // An already-completed result must be converted by the converter that the signature binds, not by its slot kind.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ExportedTaskOfInt32ArrayInJS(bool pending)
        {
            Assert.Equal("Int32Array:1,2,3", await JavaScriptTestHelper.describeExportedTaskOfInt32Array(pending));
        }

        #endregion

        #region Array inside a delegate

        // JS calls the Action with a plain JS array
        [Fact]
        public void ActionOfInt32ArrayToJS()
        {
            int[]? received = null;
            JavaScriptTestHelper.callWithNumbers(values => received = values);
            Assert.Equal(new[] { 1, 2, 3 }, received);
        }

        // JS calls the Action with [{ name: "first" }, null]
        [Fact]
        public void ActionOfObjectArrayToJS()
        {
            object[]? received = null;
            JavaScriptTestHelper.callWithNullElementArray_Object(values => received = values);

            Assert.NotNull(received);
            Assert.Equal(2, received.Length);
            Assert.Equal("first", Assert.IsAssignableFrom<JSObject>(received[0]).GetPropertyAsString("name"));
            Assert.Null(received[1]);
        }

        [Fact]
        public void ActionOfJSObjectArrayToJS()
        {
            JSObject[]? received = null;
            JavaScriptTestHelper.callWithNullElementArray_JSObject(values => received = values);

            Assert.NotNull(received);
            Assert.Equal(2, received.Length);
            Assert.Equal("first", received[0].GetPropertyAsString("name"));
            Assert.Null(received[1]);
        }

        // C# calls a JS function with a null element and JS describes what it got
        [Fact]
        public void ActionOfObjectArrayFromJS()
        {
            Action<object[]> recorder = JavaScriptTestHelper.getArrayRecorder_Object();
            recorder(["a", null, JavaScriptTestHelper.createData("first")]);
            Assert.Equal("a,null,first", JavaScriptTestHelper.describeLastArray());
        }

        [Fact]
        public void ActionOfJSObjectArrayFromJS()
        {
            Action<JSObject[]> recorder = JavaScriptTestHelper.getArrayRecorder_JSObject();
            recorder([JavaScriptTestHelper.createData("first"), null]);
            Assert.Equal("first,null", JavaScriptTestHelper.describeLastArray());
        }

        #endregion

        #region ArraySegment inside a Task or a delegate

        // JS awaits the segment, runs a compacting GC in C#, doubles the bytes in place and returns the same segment.
        // C# sees the edit in its own array, so JS worked on the pinned memory, not a copy.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskOfArraySegmentEditedInPlace(bool pending)
        {
            byte[] array = [1, 2, 3, 4, 5, 6, 7, 8];
            var segment = new ArraySegment<byte>(array, 2, 4);
            var tcs = new TaskCompletionSource<ArraySegment<byte>>();
            Task<ArraySegment<byte>> edited = JavaScriptTestHelper.editSegmentOfTask(pending ? tcs.Task : Task.FromResult(segment));
            if (pending)
            {
                await Task.Yield();
                tcs.SetResult(segment);
            }

            ArraySegment<byte> result = await edited;
            Assert.Equal(new byte[] { 1, 2, 6, 8, 10, 12, 7, 8 }, array);
            Assert.Same(array, result.Array);
            Assert.Equal(2, result.Offset);
            Assert.Equal(4, result.Count);
        }

        // C# calls a JS function with a segment, and JS doubles the bytes in place
        [Fact]
        public void ActionOfArraySegmentFromJS()
        {
            Action<ArraySegment<byte>> doubler = JavaScriptTestHelper.getSegmentDoubler();
            byte[] array = [1, 2, 3, 4, 5];
            doubler(new ArraySegment<byte>(array, 1, 3));
            Assert.Equal(new byte[] { 1, 4, 6, 8, 5 }, array);
        }

        // JS calls a C# Func that returns a segment
        [Fact]
        public void FuncOfArraySegmentToJS()
        {
            int sum = JavaScriptTestHelper.sumSegmentFromCallback(static () => new ArraySegment<byte>([1, 2, 3, 4, 5, 6, 7, 8], 2, 4));
            Assert.Equal(3 + 4 + 5 + 6, sum);
        }

        // JS calls a C# async callback whose Task completes later with a segment
        [Fact]
        public async Task FuncOfTaskOfArraySegmentToJS()
        {
            var tcs = new TaskCompletionSource<ArraySegment<byte>>();
            Task<int> sum = JavaScriptTestHelper.sumSegmentFromAsyncCallback(() => tcs.Task);
            await Task.Yield();
            tcs.SetResult(new ArraySegment<byte>([1, 2, 3, 4, 5, 6, 7, 8], 2, 4));
            Assert.Equal(3 + 4 + 5 + 6, await sum);
        }

        // A default segment, one without an array, reaches JS as a live empty view (#138804), and the same holds in
        // nested positions. JS describes the view it got: not disposed, no bytes, and disposed after its own dispose.
        private const string EmptyViewDescription = "false:0:0:true:true";
        private const string TwoBytesDescription = "false:2:2:true:true";

        private static ArraySegment<byte> TwoByteSegment() => new ArraySegment<byte>([1, 2, 3, 4], 2, 2);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskOfDefaultArraySegmentToJS(bool pending)
        {
            Task<ArraySegment<byte>> Complete(ArraySegment<byte> segment) => pending ? JavaScriptTestHelper.Delayed(segment) : Task.FromResult(segment);

            Assert.Equal(EmptyViewDescription, await JavaScriptTestHelper.describeSegmentOfTask(Complete(default)));
            // the same call with a segment over an array, as the control
            Assert.Equal(TwoBytesDescription, await JavaScriptTestHelper.describeSegmentOfTask(Complete(TwoByteSegment())));
        }

        // C# calls a JS function with a default segment
        [Fact]
        public void ActionOfDefaultArraySegmentFromJS()
        {
            Action<ArraySegment<byte>> recorder = JavaScriptTestHelper.getSegmentRecorder();
            recorder(default);
            Assert.Equal(EmptyViewDescription, JavaScriptTestHelper.describeLastSegment());
            recorder(TwoByteSegment());
            Assert.Equal(TwoBytesDescription, JavaScriptTestHelper.describeLastSegment());
        }

        // JS calls a C# Func that returns a default segment
        [Fact]
        public void FuncOfDefaultArraySegmentToJS()
        {
            Assert.Equal(EmptyViewDescription, JavaScriptTestHelper.describeSegmentFromCallback(static () => default));
        }

        // JS calls a C# async callback whose Task completes, now or later, with a default segment
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FuncOfTaskOfDefaultArraySegmentToJS(bool pending)
        {
            Func<Task<ArraySegment<byte>>> producer = pending
                ? static () => JavaScriptTestHelper.Delayed(default(ArraySegment<byte>))
                : static () => Task.FromResult(default(ArraySegment<byte>));
            Assert.Equal(EmptyViewDescription, await JavaScriptTestHelper.describeSegmentFromAsyncCallback(producer));
        }

        #endregion

        #region Task of a delegate

        [Theory]
        [InlineData(0)]
        [InlineData(10)]
        public async Task TaskOfFuncFromJS(int delayMs)
        {
            Func<int, int> adder = await JavaScriptTestHelper.taskOfAdder(40, delayMs);
            Assert.Equal(42, adder(2));
        }

        [Fact]
        public async Task TaskOfNullFuncFromJS()
        {
            Assert.Null(await JavaScriptTestHelper.taskOfNull());
        }

        [Fact]
        public async Task TaskOfActionToJS()
        {
            string? received = null;
            await JavaScriptTestHelper.awaitAndCallAction(Task.FromResult<Action<string>>(value => received = value), "completed");
            Assert.Equal("completed", received);

            var tcs = new TaskCompletionSource<Action<string>>();
            Task done = JavaScriptTestHelper.awaitAndCallAction(tcs.Task, "pending");
            await Task.Yield();
            tcs.SetResult(value => received = value);
            await done;
            Assert.Equal("pending", received);
        }

        [Theory]
        [InlineData(nameof(JavaScriptTestHelper.CompletedTaskOfFunc), 5)]
        [InlineData(nameof(JavaScriptTestHelper.PendingTaskOfFunc), 10)]
        public async Task TaskOfFuncFromJSExport(string exportName, int expected)
        {
            Assert.Equal(expected, await JavaScriptTestHelper.invokeExportedTaskOfFunc(exportName, "hello"));
        }

        // JS resolves a promise with a function, or with null; C# gets an Action and calls it, and JS counts the calls
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskOfActionWithoutArgumentsFromJS(bool isNull)
        {
            Action? action = await JavaScriptTestHelper.promiseOfAction(isNull);
            if (isNull)
            {
                Assert.Null(action);
                return;
            }

            Assert.NotNull(action);
            int before = JavaScriptTestHelper.getActionCalls();
            action();
            action();
            Assert.Equal(before + 2, JavaScriptTestHelper.getActionCalls());
        }

        // JS awaits the Task, and calls the Action if there is one
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task TaskOfActionWithoutArgumentsToJS(bool isNull, bool pending)
        {
            int calls = 0;
            Action? action = isNull ? null : () => calls++;
            Task<Action?> task = pending ? JavaScriptTestHelper.Delayed(action) : Task.FromResult(action);

            Assert.Equal(isNull ? "null" : "called", await JavaScriptTestHelper.awaitAndCallPlainAction(task));
            Assert.Equal(isNull ? 0 : 1, calls);
        }

        #endregion

        #region Delegate with a Task (async callbacks)

        [Fact]
        public async Task FuncOfTaskToJS()
        {
            Assert.Equal(42, await JavaScriptTestHelper.awaitFuncOfTask(static () => Task.FromResult(42)));
            Assert.Equal(43, await JavaScriptTestHelper.awaitFuncOfTask(static async () =>
            {
                await Task.Delay(1);
                return 43;
            }));
            // JS sees null and returns -1
            Assert.Equal(-1, await JavaScriptTestHelper.awaitFuncOfTask(static () => null));
        }

        [Fact]
        public async Task FuncOfTaskToJSRejected()
        {
            var expected = new ArgumentException("nested");
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() => JavaScriptTestHelper.awaitFuncOfTask(() => Task.FromException<int>(expected))));
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() => JavaScriptTestHelper.awaitFuncOfTask(async () =>
            {
                await Task.Delay(1);
                throw expected;
            })));
        }

        [Theory]
        [InlineData("resolved")]
        [InlineData("delayed")]
        public async Task ActionOfTaskFromJS(string mode)
        {
            Task<int>? received = null;
            JavaScriptTestHelper.callActionOfTask(task => received = task, mode, 42);
            Assert.NotNull(received);
            Assert.Equal(42, await received);
        }

        [Fact]
        public async Task ActionOfTaskFromJSRejected()
        {
            Task<int>? received = null;
            JavaScriptTestHelper.callActionOfTask(task => received = task, "rejected", 0);
            Assert.NotNull(received);
            JSException ex = await Assert.ThrowsAsync<JSException>(() => received);
            Assert.Contains("nested-rejected", ex.Message);
        }

        [Fact]
        public void ActionOfTaskFromJSNull()
        {
            bool called = false;
            Task<int>? received = Task.FromResult(0);
            JavaScriptTestHelper.callActionOfTask(task => { called = true; received = task; }, "null", 0);
            Assert.True(called);
            Assert.Null(received);
        }

        [Theory]
        [InlineData(nameof(JavaScriptTestHelper.CompletedFuncOfTask), 42L << 40)]
        [InlineData(nameof(JavaScriptTestHelper.PendingFuncOfTask), (42L << 40) + 1)]
        public async Task FuncOfTaskFromJSExport(string exportName, long expected)
        {
            Assert.Equal(expected, await JavaScriptTestHelper.invokeExportedFuncOfTask(exportName, 42));
        }

        // The JSExport's result and its callback's argument share one type entry, Task(Int32):
        // the result is the position where JS pre-creates the Task, the callback argument is not.
        [Theory]
        [InlineData(nameof(JavaScriptTestHelper.CompletedTaskWithTaskCallback))]
        [InlineData(nameof(JavaScriptTestHelper.PendingTaskWithTaskCallback))]
        public async Task TaskResultAndTaskCallbackArgumentShareATypeEntry(string exportName)
        {
            Assert.Equal(42, await JavaScriptTestHelper.invokeExportWithTaskCallback(exportName));
        }

        // C# holds a JS function as a Func<Task<int>>, and calls it twice; its promise is resolved already or later
        [Theory]
        [InlineData(5, false)]
        [InlineData(5, true)]
        [InlineData(0, false)]
        [InlineData(0, true)]
        public async Task FuncOfTaskFromJS(int value, bool delayed)
        {
            Func<Task<int>> producer = JavaScriptTestHelper.getAsyncProducer_Int32(value, delayed);
            Assert.Equal(value, await producer());
            Assert.Equal(value, await producer());
        }

        #endregion

        #region Composed: a Task of an async callback, and async callbacks of an array or a delegate

        // JS resolves, now or later, to an async function whose promises resolve now or later; C# calls it twice
        [Theory]
        [InlineData("now")]
        [InlineData("outer-later")]
        [InlineData("inner-later")]
        public async Task TaskOfAsyncCallbackFromJS(string mode)
        {
            Func<Task<int>> callback = await JavaScriptTestHelper.getTaskOfAsyncCallback(mode, 42);
            Assert.NotNull(callback);
            Assert.Equal(42, await callback());
            Assert.Equal(42, await callback());
        }

        [Fact]
        public async Task TaskOfAsyncCallbackFromJSRejected()
        {
            JSException outer = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.getTaskOfAsyncCallback("outer-rejected", 0));
            Assert.Contains("outer-rejected", outer.Message);

            Func<Task<int>> callback = await JavaScriptTestHelper.getTaskOfAsyncCallback("inner-rejected", 0);
            JSException inner = await Assert.ThrowsAsync<JSException>(() => callback());
            Assert.Contains("inner-rejected", inner.Message);
        }

        [Fact]
        public async Task TaskOfAsyncCallbackFromJSNull()
        {
            Assert.Null(await JavaScriptTestHelper.getTaskOfAsyncCallback("outer-null", 0));

            // the JS function returns null instead of a promise
            Func<Task<int>> callback = await JavaScriptTestHelper.getTaskOfAsyncCallback("inner-null", 0);
            Assert.Null(callback());
        }

        // JS awaits the Task, calls the C# callback twice and adds what its Tasks resolve to, 21 and 22
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task TaskOfAsyncCallbackToJS(bool outerPending, bool innerPending)
        {
            Func<Task<int>> callback = JavaScriptTestHelper.CountingAsyncCallback(innerPending);
            Task<Func<Task<int>>> task = outerPending ? JavaScriptTestHelper.Delayed(callback) : Task.FromResult(callback);
            Assert.Equal(21 + 22, await JavaScriptTestHelper.sumTaskOfAsyncCallback(task));
        }

        [Fact]
        public async Task TaskOfAsyncCallbackToJSFaulted()
        {
            var expected = new ArgumentException("nested");
            // the outer Task faults
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() =>
                JavaScriptTestHelper.sumTaskOfAsyncCallback(Task.FromException<Func<Task<int>>>(expected))));
            // the callback's Task faults
            Assert.Same(expected, await Assert.ThrowsAsync<ArgumentException>(() =>
                JavaScriptTestHelper.sumTaskOfAsyncCallback(Task.FromResult<Func<Task<int>>>(() => Task.FromException<int>(expected)))));
        }

        // JS sees null instead of a callback, whether the outer Task is completed or pending, and returns -1
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskOfNullAsyncCallbackToJS(bool outerPending)
        {
            Task<Func<Task<int>>> task = outerPending ? JavaScriptTestHelper.Delayed<Func<Task<int>>>(null!) : Task.FromResult<Func<Task<int>>>(null!);
            Assert.Equal(-1, await JavaScriptTestHelper.sumTaskOfAsyncCallback(task));
        }

        // The JSExport's Task is the position where JS pre-creates the promise; the callback's Tasks are not.
        // A completed outer Task goes through the pre-created promise's holder.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task TaskOfAsyncCallbackFromJSExport(bool outerPending, bool innerPending)
        {
            Assert.Equal(21 + 22, await JavaScriptTestHelper.sumExportedTaskOfAsyncCallback(outerPending, innerPending));
        }

        // JS hands a JSExport the same promises as getTaskOfAsyncCallback; the JSExport calls the callback twice and adds the results
        [Theory]
        [InlineData("now")]
        [InlineData("outer-later")]
        [InlineData("inner-later")]
        public async Task TaskOfAsyncCallbackToJSExport(string mode)
        {
            Assert.Equal(42 + 42, await JavaScriptTestHelper.sumTaskOfAsyncCallbackInExport(mode, 42));
        }

        [Fact]
        public async Task TaskOfAsyncCallbackToJSExportRejected()
        {
            JSException ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.sumTaskOfAsyncCallbackInExport("inner-rejected", 0));
            Assert.Contains("inner-rejected", ex.Message);
        }

        // JS calls the C# callback and adds the numbers its Task resolves to
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AsyncCallbackOfArrayToJS(bool pending)
        {
            int[] values = [1, 2, 3];
            Func<Task<int[]>> callback = pending ? () => JavaScriptTestHelper.Delayed(values) : () => Task.FromResult(values);
            Assert.Equal(6, await JavaScriptTestHelper.sumArrayFromAsyncCallback(callback));
        }

        // JS calls the C# callback and calls the Action its Task resolves to
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AsyncCallbackOfActionToJS(bool pending)
        {
            int received = 0;
            Action<int> action = value => received = value;
            Func<Task<Action<int>>> callback = pending ? () => JavaScriptTestHelper.Delayed(action) : () => Task.FromResult(action);
            await JavaScriptTestHelper.callActionFromAsyncCallback(callback, 42);
            Assert.Equal(42, received);
        }

        #endregion

        #region Nullable inside a Task or a delegate

        [Theory]
        [InlineData(5)]
        [InlineData(0)]
        [InlineData(null)]
        public async Task TaskOfNullableFromJS(int? value)
        {
            Assert.Equal(value, await JavaScriptTestHelper.promiseOfValue_NullableInt32(value));
        }

        // beyond 2^53, so the value only survives as a BigInt
        [Theory]
        [InlineData(long.MaxValue)]
        [InlineData(1L << 60)]
        [InlineData(0L)]
        [InlineData(null)]
        public async Task TaskOfNullableBigIntFromJS(long? value)
        {
            Assert.Equal(value, await JavaScriptTestHelper.promiseOfValue_NullableBigInt64(value));
        }

        // C# to JS to a JSExport that awaits it, and the JSExport's Task back to JS and to C#
        [Theory]
        [InlineData(5, false)]
        [InlineData(0, false)]
        [InlineData(null, false)]
        [InlineData(5, true)]
        [InlineData(0, true)]
        [InlineData(null, true)]
        public async Task TaskOfNullableRoundTrips(int? value, bool pending)
        {
            Task<int?> task = pending ? JavaScriptTestHelper.Delayed(value) : Task.FromResult(value);
            Assert.Equal(value, await JavaScriptTestHelper.invoke1_TaskOfNullableInt32(task, nameof(JavaScriptTestHelper.AwaitTaskOfNullableInt32)));
        }

        // C# calls a JS function: the argument goes C# to JS, the result JS to C#
        [Theory]
        [InlineData(null, 0)]
        [InlineData(0, null)]
        [InlineData(5, 6)]
        public void FuncOfNullableFromJS(int? value, int? expected)
        {
            Func<int?, int?> mapper = JavaScriptTestHelper.getNullableMapper();
            Assert.Equal(expected, mapper(value));
        }

        // Maps null to 0 and 0 to null, so a converter that mixes up null and 0 fails in both directions
        private static int? MapNullable(int? value) => value switch
        {
            null => 0,
            0 => null,
            _ => value + 1,
        };

        // JS calls a C# Func: the argument goes JS to C#, the result C# to JS
        [Fact]
        public void FuncOfNullableToJS()
        {
            Assert.Equal("[0,null,6]", JavaScriptTestHelper.callNullableMapper(MapNullable));
        }

        // C# calls a JS Action, which records what it got; JS must see null, not undefined or 0
        [Theory]
        [InlineData(null, "null")]
        [InlineData(0, "number:0")]
        [InlineData(5, "number:5")]
        public void ActionOfNullableFromJS(int? value, string expected)
        {
            Action<int?> recorder = JavaScriptTestHelper.getNullableRecorder();
            recorder(value);
            Assert.Equal(expected, JavaScriptTestHelper.describeLastNullable());
        }

        // JS calls the Action with 5, null and undefined; undefined arrives as null
        [Fact]
        public void ActionOfNullableToJS()
        {
            var received = new List<int?>();
            JavaScriptTestHelper.callWithNullables(received.Add);
            Assert.Equal(new int?[] { 5, null, null }, received);
        }

        // long.MaxValue doesn't fit in an Int52, so a mix-up of the two fails
        [Theory]
        [InlineData(long.MaxValue, false)]
        [InlineData(long.MaxValue, true)]
        [InlineData(null, false)]
        [InlineData(null, true)]
        public async Task TaskOfNullableBigIntToJS(long? value, bool pending)
        {
            Task<long?> task = pending ? JavaScriptTestHelper.Delayed(value) : Task.FromResult(value);
            Assert.Equal(value, await JavaScriptTestHelper.awaitTask_NullableBigInt64(task));
        }

        // The JS function maps null to 7, 7 to null and anything else to the value minus one
        [Theory]
        [InlineData(long.MaxValue, long.MaxValue - 1)]
        [InlineData(null, 7L)]
        [InlineData(7L, null)]
        public void FuncOfNullableBigIntFromJS(long? value, long? expected)
        {
            Func<long?, long?> mapper = JavaScriptTestHelper.getBigIntMapper();
            Assert.Equal(expected, mapper(value));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TaskOfNullableDateTimeFromJS(bool hasValue)
        {
            DateTime? value = hasValue ? new DateTime(2020, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc) : null;
            Assert.Equal(value, await JavaScriptTestHelper.promiseOfValue_NullableDateTime(value));
        }

        // JS calls the C# async callback, awaits its Task and returns the value
        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(null, false)]
        [InlineData(null, true)]
        public async Task FuncOfTaskOfNullableToJS(bool? value, bool pending)
        {
            Func<Task<bool?>> callback = pending ? () => JavaScriptTestHelper.Delayed(value) : () => Task.FromResult(value);
            Assert.Equal(value, await JavaScriptTestHelper.awaitCallbackResult(callback));
        }

        // C# holds a JS function as a Func<Task<int?>>, and calls it twice; its promise is resolved already or later
        [Theory]
        [InlineData(null, false)]
        [InlineData(null, true)]
        [InlineData(0, false)]
        [InlineData(0, true)]
        [InlineData(5, true)]
        public async Task FuncOfTaskOfNullableFromJS(int? value, bool delayed)
        {
            Func<Task<int?>> producer = JavaScriptTestHelper.getAsyncProducer_NullableInt32(value, delayed);
            Assert.Equal(value, await producer());
            Assert.Equal(value, await producer());
        }

        // JS calls a [JSExport] that returns a Task<int?>, and must get exactly null for a null result and exactly 0 for a zero result
        [Theory]
        [InlineData(null, false, "null")]
        [InlineData(null, true, "null")]
        [InlineData(0, false, "number:0")]
        [InlineData(0, true, "number:0")]
        [InlineData(5, false, "number:5")]
        [InlineData(5, true, "number:5")]
        public async Task ExportedTaskOfNullableInJS(int? value, bool pending, string expected)
        {
            Assert.Equal(expected, await JavaScriptTestHelper.describeExportedTaskOfNullable(value, pending));
        }

        #endregion

        #region A Task without a result inside a delegate

        // C# never reads the value that the promise of a Task without a result resolves to, so it must not be marshaled,
        // also where the Task is the result of a delegate that came from JS
        [Theory]
        [InlineData("null")]
        [InlineData("string")]
        [InlineData("object")]
        [InlineData("bigint")]
        [InlineData("int16array")]
        public async Task FuncOfTaskWithoutResultIgnoresResolvedValue(string kind)
        {
            Func<Task> callback = JavaScriptTestHelper.getFunctionOfTaskResolvedWith(kind);
            await callback();
            await callback();
        }

        // JS calls the C# async callback and awaits it; the promise must resolve to undefined, also for a Task that has a result
        [Theory]
        [InlineData("completed")]
        [InlineData("pending")]
        [InlineData("with-result")]
        public async Task FuncOfTaskWithoutResultToJS(string kind)
        {
            Func<Task> callback = kind switch
            {
                "completed" => static () => Task.CompletedTask,
                "pending" => static () => JavaScriptTestHelper.Delayed(0),
                _ => static () => Task.FromResult(42),
            };
            Assert.Equal("undefined", await JavaScriptTestHelper.describeAsyncCallbackResult(callback));
        }

        // JS calls the C# Action with a promise that is resolved, resolved later or rejected
        [Theory]
        [InlineData("resolved")]
        [InlineData("delayed")]
        [InlineData("rejected")]
        public async Task ActionOfTaskWithoutResultToJS(string mode)
        {
            Task? received = null;
            JavaScriptTestHelper.callActionOfTaskWithoutResult(task => received = task, mode, 0);

            Assert.NotNull(received);
            if (mode == "rejected")
            {
                JSException ex = await Assert.ThrowsAsync<JSException>(() => received);
                Assert.Contains("nested-rejected", ex.Message);
            }
            else
            {
                await received;
            }
        }

        // C# calls a JS function with a Task, and JS reports what the promise settled to
        [Theory]
        [InlineData("completed")]
        [InlineData("pending")]
        [InlineData("faulted")]
        [InlineData("faulted-later")]
        public async Task ActionOfTaskWithoutResultFromJS(string mode)
        {
            Action<Task> observer = JavaScriptTestHelper.getTaskObserver();
            var tcs = new TaskCompletionSource();
            observer(mode switch
            {
                "completed" => Task.CompletedTask,
                "faulted" => Task.FromException(new ArgumentException("boom")),
                _ => tcs.Task,
            });
            if (mode == "pending")
            {
                await Task.Yield();
                tcs.SetResult();
            }
            else if (mode == "faulted-later")
            {
                await Task.Yield();
                tcs.SetException(new ArgumentException("boom"));
            }

            string outcome = await JavaScriptTestHelper.getLastTaskOutcome();
            if (mode.StartsWith("faulted", StringComparison.Ordinal))
            {
                Assert.StartsWith("rejected:", outcome);
                Assert.Contains("boom", outcome);
            }
            else
            {
                Assert.Equal("resolved", outcome);
            }
        }

        #endregion

        #region Direct JSFunctionBinding: what generated code cannot do

        // a signature has at least the result type. The manual binding API must refuse an empty one without allocating anything.
        [Fact]
        public void BindJSFunctionWithoutResultTypeThrows()
        {
            Assert.Throws<ArgumentException>(() => JSFunctionBinding.BindJSFunction("promiseOfValue", "JavaScriptTestHelper", ReadOnlySpan<JSMarshalerType>.Empty));
        }

        #endregion
    }

    public partial class JavaScriptTestHelper
    {
        // a compacting GC, for tests that check pinned memory survives
        [JSExport]
        internal static void CollectGarbage()
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        #region Nested types: Task of an array

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<int[]> invoke1_TaskOfInt32Array([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<int[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static async Task<int[]> AwaitTaskOfInt32Array([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<int[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<double[]> invoke1_TaskOfDoubleArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<double[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static async Task<double[]> AwaitTaskOfDoubleArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<double[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<float[]> invoke1_TaskOfSingleArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<float[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static async Task<float[]> AwaitTaskOfSingleArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<float[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<byte[]> invoke1_TaskOfByteArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<byte[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static async Task<byte[]> AwaitTaskOfByteArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<byte[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>]
        internal static partial Task<string[]> invoke1_TaskOfStringArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>] Task<string[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>]
        internal static async Task<string[]> AwaitTaskOfStringArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>] Task<string[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>]
        internal static partial Task<object[]> invoke1_TaskOfObjectArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>] Task<object[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>]
        internal static async Task<object[]> AwaitTaskOfObjectArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>] Task<object[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Object>>>]
        internal static partial Task<JSObject[]> invoke1_TaskOfJSObjectArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Object>>>] Task<JSObject[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Object>>>]
        internal static async Task<JSObject[]> AwaitTaskOfJSObjectArray([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Object>>>] Task<JSObject[]> value) => await value;

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<int[]> invoke1_Int32ArrayToTaskOfInt32Array([JSMarshalAs<JSType.Array<JSType.Number>>] int[] value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static Task<int[]> CompletedTaskOfInt32Array([JSMarshalAs<JSType.Array<JSType.Number>>] int[] value) => Task.FromResult(value);

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>]
        internal static partial Task<string[]> invoke1_StringArrayToTaskOfStringArray([JSMarshalAs<JSType.Array<JSType.String>>] string[] value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>]
        internal static Task<string[]> CompletedTaskOfStringArray([JSMarshalAs<JSType.Array<JSType.String>>] string[] value) => Task.FromResult(value);

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>]
        internal static partial Task<object[]> invoke1_ObjectArrayToTaskOfObjectArray([JSMarshalAs<JSType.Array<JSType.Any>>] object[] value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>]
        internal static Task<object[]> CompletedTaskOfObjectArray([JSMarshalAs<JSType.Array<JSType.Any>>] object[] value) => Task.FromResult(value);

        [JSImport("echo1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static partial Task<int[]>? echo1_TaskOfInt32Array([JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<int[]>? value);

        #endregion

        #region Nested types: Task results of exports, as JS sees them

        [JSImport("describeExportedTaskOfInt32Array", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> describeExportedTaskOfInt32Array([JSMarshalAs<JSType.Boolean>] bool pending);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
        internal static Task<int[]> ExportedTaskOfInt32Array([JSMarshalAs<JSType.Boolean>] bool pending)
            => pending ? Delayed(new[] { 1, 2, 3 }) : Task.FromResult(new[] { 1, 2, 3 });

        [JSImport("describeExportedTaskOfNullable", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> describeExportedTaskOfNullable([JSMarshalAs<JSType.Number>] int? value, [JSMarshalAs<JSType.Boolean>] bool pending);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static Task<int?> ExportedTaskOfNullable([JSMarshalAs<JSType.Number>] int? value, [JSMarshalAs<JSType.Boolean>] bool pending)
            => pending ? Delayed(value) : Task.FromResult(value);

        #endregion

        #region Nested types: array inside a delegate

        [JSImport("callWithNumbers", "JavaScriptTestHelper")]
        internal static partial void callWithNumbers([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Action<int[]> callback);

        [JSImport("callWithNullElementArray", "JavaScriptTestHelper")]
        internal static partial void callWithNullElementArray_Object([JSMarshalAs<JSType.Function<JSType.Array<JSType.Any>>>] Action<object[]> callback);

        [JSImport("callWithNullElementArray", "JavaScriptTestHelper")]
        internal static partial void callWithNullElementArray_JSObject([JSMarshalAs<JSType.Function<JSType.Array<JSType.Object>>>] Action<JSObject[]> callback);

        [JSImport("getArrayRecorder", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Any>>>]
        internal static partial Action<object[]> getArrayRecorder_Object();

        [JSImport("getArrayRecorder", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Object>>>]
        internal static partial Action<JSObject[]> getArrayRecorder_JSObject();

        [JSImport("describeLastArray", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.String>]
        internal static partial string describeLastArray();

        #endregion

        #region Nested types: ArraySegment inside a Task or a delegate

        [JSImport("editSegmentOfTask", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.MemoryView>>]
        internal static partial Task<ArraySegment<byte>> editSegmentOfTask([JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<byte>> value);

        [JSImport("getSegmentDoubler", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Action<ArraySegment<byte>> getSegmentDoubler();

        [JSImport("sumSegmentFromCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Number>]
        internal static partial int sumSegmentFromCallback([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<byte>> callback);

        [JSImport("sumSegmentFromAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> sumSegmentFromAsyncCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.MemoryView>>>] Func<Task<ArraySegment<byte>>> callback);

        [JSImport("describeSegmentOfTask", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> describeSegmentOfTask([JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<byte>> value);

        [JSImport("getSegmentRecorder", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Action<ArraySegment<byte>> getSegmentRecorder();

        [JSImport("describeLastSegment", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.String>]
        internal static partial string describeLastSegment();

        [JSImport("describeSegmentFromCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.String>]
        internal static partial string describeSegmentFromCallback([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<byte>> callback);

        [JSImport("describeSegmentFromAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> describeSegmentFromAsyncCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.MemoryView>>>] Func<Task<ArraySegment<byte>>> callback);

        #endregion

        #region Nested types: a Task without a result inside a delegate

        [JSImport("describeAsyncCallbackResult", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> describeAsyncCallbackResult([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Void>>>] Func<Task> callback);

        [JSImport("callActionOfTask", "JavaScriptTestHelper")]
        internal static partial void callActionOfTaskWithoutResult([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Void>>>] Action<Task> callback, [JSMarshalAs<JSType.String>] string mode, [JSMarshalAs<JSType.Number>] int value);

        [JSImport("getTaskObserver", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Void>>>]
        internal static partial Action<Task> getTaskObserver();

        [JSImport("getLastTaskOutcome", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> getLastTaskOutcome();

        #endregion

        #region Nested types: nullable

        [JSImport("callWithNullables", "JavaScriptTestHelper")]
        internal static partial void callWithNullables([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int?> callback);

        [JSImport("awaitTask", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.BigInt>>]
        internal static partial Task<long?> awaitTask_NullableBigInt64([JSMarshalAs<JSType.Promise<JSType.BigInt>>] Task<long?> value);

        [JSImport("getBigIntMapper", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.BigInt, JSType.BigInt>>]
        internal static partial Func<long?, long?> getBigIntMapper();

        [JSImport("promiseOfValue", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Date>>]
        internal static partial Task<DateTime?> promiseOfValue_NullableDateTime([JSMarshalAs<JSType.Date>] DateTime? value);

        [JSImport("awaitCallbackResult", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>]
        internal static partial Task<bool?> awaitCallbackResult([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Boolean>>>] Func<Task<bool?>> callback);

        [JSImport("getAsyncProducer", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>]
        internal static partial Func<Task<int?>> getAsyncProducer_NullableInt32([JSMarshalAs<JSType.Number>] int? value, [JSMarshalAs<JSType.Boolean>] bool delayed);

        [JSImport("promiseOfValue", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int?> promiseOfValue_NullableInt32([JSMarshalAs<JSType.Number>] int? value);

        [JSImport("promiseOfValue", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.BigInt>>]
        internal static partial Task<long?> promiseOfValue_NullableBigInt64([JSMarshalAs<JSType.BigInt>] long? value);

        [JSImport("invoke1", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int?> invoke1_TaskOfNullableInt32([JSMarshalAs<JSType.Promise<JSType.Number>>] Task<int?> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static async Task<int?> AwaitTaskOfNullableInt32([JSMarshalAs<JSType.Promise<JSType.Number>>] Task<int?> value) => await value;

        [JSImport("getNullableMapper", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>]
        internal static partial Func<int?, int?> getNullableMapper();

        [JSImport("callNullableMapper", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.String>]
        internal static partial string callNullableMapper([JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int?, int?> callback);

        [JSImport("getNullableRecorder", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number>>]
        internal static partial Action<int?> getNullableRecorder();

        [JSImport("describeLastNullable", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.String>]
        internal static partial string describeLastNullable();

        #endregion

        #region Nested types: Task of a delegate

        [JSImport("promiseOfAction", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function>>]
        internal static partial Task<Action> promiseOfAction([JSMarshalAs<JSType.Boolean>] bool isNull);

        [JSImport("getActionCalls", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Number>]
        internal static partial int getActionCalls();

        [JSImport("awaitAndCallPlainAction", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.String>>]
        internal static partial Task<string> awaitAndCallPlainAction([JSMarshalAs<JSType.Promise<JSType.Function>>] Task<Action> task);

        [JSImport("taskOfAdder", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number, JSType.Number>>>]
        internal static partial Task<Func<int, int>> taskOfAdder([JSMarshalAs<JSType.Number>] int value, [JSMarshalAs<JSType.Number>] int delayMs);

        [JSImport("taskOfNull", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number, JSType.Number>>>]
        internal static partial Task<Func<int, int>> taskOfNull();

        [JSImport("awaitAndCallAction", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Void>>]
        internal static partial Task awaitAndCallAction([JSMarshalAs<JSType.Promise<JSType.Function<JSType.String>>>] Task<Action<string>> action, [JSMarshalAs<JSType.String>] string value);

        [JSImport("invokeExportedTaskOfFunc", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> invokeExportedTaskOfFunc([JSMarshalAs<JSType.String>] string name, [JSMarshalAs<JSType.String>] string value);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.String, JSType.Number>>>]
        internal static Task<Func<string, int>> CompletedTaskOfFunc() => Task.FromResult<Func<string, int>>(static value => value.Length);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.String, JSType.Number>>>]
        internal static async Task<Func<string, int>> PendingTaskOfFunc()
        {
            await Task.Delay(1);
            return static value => value.Length * 2;
        }

        #endregion

        #region Nested types: delegate with a Task

        [JSImport("getAsyncProducer", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>]
        internal static partial Func<Task<int>> getAsyncProducer_Int32([JSMarshalAs<JSType.Number>] int value, [JSMarshalAs<JSType.Boolean>] bool delayed);

        [JSImport("awaitFuncOfTask", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> awaitFuncOfTask([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Func<Task<int>> callback);

        [JSImport("callActionOfTask", "JavaScriptTestHelper")]
        internal static partial void callActionOfTask([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Action<Task<int>> callback, [JSMarshalAs<JSType.String>] string mode, [JSMarshalAs<JSType.Number>] int value);

        [JSImport("invokeExportedFuncOfTask", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.BigInt>>]
        internal static partial Task<long> invokeExportedFuncOfTask([JSMarshalAs<JSType.String>] string name, [JSMarshalAs<JSType.Number>] int value);

        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Promise<JSType.BigInt>>>]
        internal static Func<int, Task<long>> CompletedFuncOfTask() => static value => Task.FromResult((long)value << 40);

        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Promise<JSType.BigInt>>>]
        internal static Func<int, Task<long>> PendingFuncOfTask() => static async value =>
        {
            await Task.Delay(1);
            return ((long)value << 40) + 1;
        };

        [JSImport("invokeExportWithTaskCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> invokeExportWithTaskCallback([JSMarshalAs<JSType.String>] string name);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static Task<int> CompletedTaskWithTaskCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Action<Task<int>> callback)
        {
            callback(Task.FromResult(7));
            return Task.FromResult(35);
        }

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static Task<int> PendingTaskWithTaskCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Action<Task<int>> callback)
        {
            callback(DelayedInt32(7));
            return DelayedInt32(35);
        }

        private static async Task<int> DelayedInt32(int value)
        {
            await Task.Delay(1);
            return value;
        }

        #endregion

        #region Nested types: composed

        [JSImport("getTaskOfAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
        internal static partial Task<Func<Task<int>>> getTaskOfAsyncCallback([JSMarshalAs<JSType.String>] string mode, [JSMarshalAs<JSType.Number>] int value);

        [JSImport("getFunctionOfTaskResolvedWith", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Void>>>]
        internal static partial Func<Task> getFunctionOfTaskResolvedWith(string kind);

        [JSImport("sumTaskOfAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> sumTaskOfAsyncCallback([JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>] Task<Func<Task<int>>> task);

        [JSImport("sumExportedTaskOfAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> sumExportedTaskOfAsyncCallback([JSMarshalAs<JSType.Boolean>] bool outerPending, [JSMarshalAs<JSType.Boolean>] bool innerPending);

        [JSImport("sumTaskOfAsyncCallbackInExport", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> sumTaskOfAsyncCallbackInExport([JSMarshalAs<JSType.String>] string mode, [JSMarshalAs<JSType.Number>] int value);

        [JSImport("sumArrayFromAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static partial Task<int> sumArrayFromAsyncCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Task<int[]>> callback);

        [JSImport("callActionFromAsyncCallback", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Void>>]
        internal static partial Task callActionFromAsyncCallback([JSMarshalAs<JSType.Function<JSType.Promise<JSType.Function<JSType.Number>>>>] Func<Task<Action<int>>> callback, [JSMarshalAs<JSType.Number>] int value);

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
        internal static Task<Func<Task<int>>> ExportedTaskOfAsyncCallback([JSMarshalAs<JSType.Boolean>] bool outerPending, [JSMarshalAs<JSType.Boolean>] bool innerPending)
        {
            Func<Task<int>> callback = CountingAsyncCallback(innerPending);
            return outerPending ? Delayed(callback) : Task.FromResult(callback);
        }

        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
        internal static async Task<int> SumTaskOfAsyncCallback([JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>] Task<Func<Task<int>>> task)
        {
            Func<Task<int>> callback = await task;
            return await callback() + await callback();
        }

        // a callback whose Tasks resolve to 21, 22 and so on, right away or after a delay
        internal static Func<Task<int>> CountingAsyncCallback(bool pending)
        {
            int calls = 20;
            if (pending)
            {
                return async () =>
                {
                    await Task.Delay(1);
                    return ++calls;
                };
            }
            return () => Task.FromResult(++calls);
        }

        internal static async Task<T> Delayed<T>(T value)
        {
            await Task.Delay(1);
            return value;
        }

        #endregion
    }
}
