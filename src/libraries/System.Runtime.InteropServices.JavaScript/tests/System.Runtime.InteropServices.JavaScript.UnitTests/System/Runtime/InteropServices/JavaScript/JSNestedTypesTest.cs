// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    // Task and delegate types that nest arrays, delegates, Nullables and Tasks, bound by hand through JSFunctionBinding.
    // The generator doesn't accept these shapes yet; the runtime does.
    public class JSNestedTypesTest : JSInteropTestBase, IAsyncLifetime
    {
        #region Hand-bound: shapes the generator doesn't accept yet

        private static JSFunctionBinding? s_promiseOfValue;
        private static JSFunctionBinding? s_callWithNumbers;
        private static JSFunctionBinding? s_mapNumbers;
        private static JSFunctionBinding? s_callWithCallback;

        [Theory]
        [InlineData(5)]
        [InlineData(null)]
        public async Task HandBoundTaskOfNullable(int? value)
        {
            Assert.Equal(value, await InvokeTaskOfNullable(value));
        }

        private static Task<int?> InvokeTaskOfNullable(int? value)
        {
            s_promiseOfValue ??= JSFunctionBinding.BindJSFunction("promiseOfValue", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Int32)), JSMarshalerType.Nullable(JSMarshalerType.Int32)]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value);
            JSFunctionBinding.InvokeJS(s_promiseOfValue, arguments);
            arguments[1].ToManaged(out Task<int?>? result, static (ref JSMarshalerArgument argument, out int? item) => argument.ToManaged(out item));
            return result!;
        }

        // JS calls the Action with an array
        [Fact]
        public void HandBoundActionOfArray()
        {
            s_callWithNumbers ??= JSFunctionBinding.BindJSFunction("callWithNumbers", Utils.TestHelperModule,
                [JSMarshalerType.Discard, JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.Int32))]);

            int[]? received = null;
            Action<int[]?> callback = values => received = values;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, out int[]? values) => argument.ToManaged(out values));
            JSFunctionBinding.InvokeJS(s_callWithNumbers, arguments);
            Assert.Equal(new[] { 1, 2, 3 }, received);
        }

        // JS calls the Func with the array it got and returns what the Func returns
        [Fact]
        public void HandBoundFuncOfArrays()
        {
            s_mapNumbers ??= JSFunctionBinding.BindJSFunction("mapNumbers", Utils.TestHelperModule,
                [JSMarshalerType.Array(JSMarshalerType.Int32),
                    JSMarshalerType.Function(JSMarshalerType.Array(JSMarshalerType.Int32), JSMarshalerType.Array(JSMarshalerType.Int32)),
                    JSMarshalerType.Array(JSMarshalerType.Int32)]);

            Func<int[]?, int[]?> doubler = static values => values?.Select(static value => value * 2).ToArray();
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(doubler,
                static (ref JSMarshalerArgument argument, out int[]? values) => argument.ToManaged(out values),
                static (ref JSMarshalerArgument argument, int[]? values) => argument.ToJS(values));
            arguments[3].ToJS(new[] { 1, 2, 3 });
            JSFunctionBinding.InvokeJS(s_mapNumbers, arguments);
            arguments[1].ToManaged(out int[]? result);
            Assert.Equal(new[] { 2, 4, 6 }, result);
        }

        // Depth 3, with the direction flipping at two levels: JS calls the outer Action with a JS function,
        // which C# calls with an array, which JS returns.
        [Fact]
        public void HandBoundActionOfActionOfArray()
        {
            s_callWithCallback ??= JSFunctionBinding.BindJSFunction("callWithCallback", Utils.TestHelperModule,
                [JSMarshalerType.Array(JSMarshalerType.Int32), JSMarshalerType.Action(JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.Int32)))]);

            Action<Action<int[]?>?> outer = static inner => inner!([1, 2, 3]);
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(outer, static (ref JSMarshalerArgument argument, out Action<int[]?>? inner) =>
                argument.ToManaged(out inner, static (ref JSMarshalerArgument innerArgument, int[]? values) => innerArgument.ToJS(values)));
            JSFunctionBinding.InvokeJS(s_callWithCallback, arguments);
            arguments[1].ToManaged(out int[]? result);
            Assert.Equal(new[] { 1, 2, 3 }, result);
        }

        #endregion

        #region Hand-bound: ArraySegment inside a Task or delegate

        private static JSFunctionBinding? s_editSegmentOfTask;
        private static JSFunctionBinding? s_getSegmentDoubler;
        private static JSFunctionBinding? s_sumSegmentFromCallback;
        private static JSFunctionBinding? s_sumSegmentFromAsyncCallback;
        private static JSFunctionBinding? s_describeSegmentOfTask;
        private static JSFunctionBinding? s_getSegmentRecorder;
        private static JSFunctionBinding? s_describeLastSegment;
        private static JSFunctionBinding? s_describeSegmentFromCallback;
        private static JSFunctionBinding? s_describeSegmentFromAsyncCallback;

        // JS awaits the segment, runs a compacting GC in C#, doubles the bytes in place and returns the same segment.
        // C# sees the edit in its own array, so JS worked on the pinned memory, not a copy.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundTaskOfArraySegment(bool pending)
        {
            byte[] array = [1, 2, 3, 4, 5, 6, 7, 8];
            ArraySegment<byte> segment = new ArraySegment<byte>(array, 2, 4);

            ArraySegment<byte> result;
            if (pending)
            {
                var tcs = new TaskCompletionSource<ArraySegment<byte>>();
                Task<ArraySegment<byte>> resultTask = InvokeEditSegmentOfTask(tcs.Task);
                await Task.Yield();
                tcs.SetResult(segment);
                result = await resultTask;
            }
            else
            {
                result = await InvokeEditSegmentOfTask(Task.FromResult(segment));
            }

            Assert.Equal(new byte[] { 1, 2, 6, 8, 10, 12, 7, 8 }, array);
            Assert.Same(array, result.Array);
            Assert.Equal(2, result.Offset);
            Assert.Equal(4, result.Count);
        }

        private static Task<ArraySegment<byte>> InvokeEditSegmentOfTask(Task<ArraySegment<byte>> value)
        {
            s_editSegmentOfTask ??= JSFunctionBinding.BindJSFunction("editSegmentOfTask", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.ArraySegment(JSMarshalerType.Byte)), JSMarshalerType.Task(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));
            JSFunctionBinding.InvokeJS(s_editSegmentOfTask, arguments);
            arguments[1].ToManaged(out Task<ArraySegment<byte>>? result, static (ref JSMarshalerArgument argument, out ArraySegment<byte> item) => argument.ToManaged(out item));
            return result!;
        }

        // C# calls a JS function with a segment, and JS doubles the bytes in place
        [Fact]
        public void HandBoundActionOfArraySegmentFromJS()
        {
            s_getSegmentDoubler ??= JSFunctionBinding.BindJSFunction("getSegmentDoubler", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getSegmentDoubler, arguments);
            arguments[1].ToManaged(out Action<ArraySegment<byte>>? doubler, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));

            byte[] array = [1, 2, 3, 4, 5];
            doubler!(new ArraySegment<byte>(array, 1, 3));
            Assert.Equal(new byte[] { 1, 4, 6, 8, 5 }, array);
        }

        // JS calls a C# Func that returns a segment
        [Fact]
        public void HandBoundFuncOfArraySegmentToJS()
        {
            s_sumSegmentFromCallback ??= JSFunctionBinding.BindJSFunction("sumSegmentFromCallback", Utils.TestHelperModule,
                [JSMarshalerType.Int32, JSMarshalerType.Function(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Func<ArraySegment<byte>> producer = static () => new ArraySegment<byte>(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, 2, 4);
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(producer, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));
            JSFunctionBinding.InvokeJS(s_sumSegmentFromCallback, arguments);
            arguments[1].ToManaged(out int sum);
            Assert.Equal(3 + 4 + 5 + 6, sum);
        }

        // Depth 3: JS calls a C# async callback whose Task completes later with a segment
        [Fact]
        public async Task HandBoundFuncOfTaskOfArraySegmentToJS()
        {
            s_sumSegmentFromAsyncCallback ??= JSFunctionBinding.BindJSFunction("sumSegmentFromAsyncCallback", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Int32), JSMarshalerType.Function(JSMarshalerType.Task(JSMarshalerType.ArraySegment(JSMarshalerType.Byte)))]);

            var tcs = new TaskCompletionSource<ArraySegment<byte>>();
            Func<Task<ArraySegment<byte>>> producer = () => tcs.Task;

            Task<int> InvokeSum()
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(producer, static (ref JSMarshalerArgument argument, Task<ArraySegment<byte>> task) =>
                    argument.ToJS(task, static (ref JSMarshalerArgument taskArgument, ArraySegment<byte> item) => taskArgument.ToJS(item)));
                JSFunctionBinding.InvokeJS(s_sumSegmentFromAsyncCallback, arguments);
                arguments[1].ToManaged(out Task<int>? result, static (ref JSMarshalerArgument argument, out int item) => argument.ToManaged(out item));
                return result!;
            }

            Task<int> sum = InvokeSum();
            await Task.Yield();
            tcs.SetResult(new ArraySegment<byte>(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, 2, 4));
            Assert.Equal(3 + 4 + 5 + 6, await sum);
        }

        // A default segment, one without an array, reaches JS as a live empty view (#138804), and the same holds in
        // nested positions. JS describes the view it got: not disposed, no bytes, and disposed after its own dispose.
        private const string LiveEmptyViewDescription = "false:0:0:true:true";
        private const string TwoByteViewDescription = "false:2:2:true:true";

        private static ArraySegment<byte> TwoBytes() => new ArraySegment<byte>(new byte[] { 1, 2, 3, 4 }, 2, 2);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundTaskOfDefaultArraySegment(bool pending)
        {
            Task<ArraySegment<byte>> Complete(ArraySegment<byte> segment) => pending ? JavaScriptTestHelper.Delayed(segment) : Task.FromResult(segment);

            Assert.Equal(LiveEmptyViewDescription, await InvokeDescribeSegmentOfTask(Complete(default)));
            // the same call with a segment over an array, as the control
            Assert.Equal(TwoByteViewDescription, await InvokeDescribeSegmentOfTask(Complete(TwoBytes())));
        }

        private static Task<string?> InvokeDescribeSegmentOfTask(Task<ArraySegment<byte>> value)
        {
            s_describeSegmentOfTask ??= JSFunctionBinding.BindJSFunction("describeSegmentOfTask", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Task(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));
            JSFunctionBinding.InvokeJS(s_describeSegmentOfTask, arguments);
            arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
            return result!;
        }

        // C# calls a JS function with a default segment
        [Fact]
        public void HandBoundActionOfDefaultArraySegmentFromJS()
        {
            s_getSegmentRecorder ??= JSFunctionBinding.BindJSFunction("getSegmentRecorder", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getSegmentRecorder, arguments);
            arguments[1].ToManaged(out Action<ArraySegment<byte>>? recorder, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));

            recorder!(default);
            Assert.Equal(LiveEmptyViewDescription, DescribeLastSegment());
            recorder(TwoBytes());
            Assert.Equal(TwoByteViewDescription, DescribeLastSegment());
        }

        private static string? DescribeLastSegment()
        {
            s_describeLastSegment ??= JSFunctionBinding.BindJSFunction("describeLastSegment", Utils.TestHelperModule, [JSMarshalerType.String]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_describeLastSegment, arguments);
            arguments[1].ToManaged(out string? description);
            return description;
        }

        // JS calls a C# Func that returns a default segment
        [Fact]
        public void HandBoundFuncOfDefaultArraySegmentToJS()
        {
            s_describeSegmentFromCallback ??= JSFunctionBinding.BindJSFunction("describeSegmentFromCallback", Utils.TestHelperModule,
                [JSMarshalerType.String, JSMarshalerType.Function(JSMarshalerType.ArraySegment(JSMarshalerType.Byte))]);

            Func<ArraySegment<byte>> producer = static () => default;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(producer, static (ref JSMarshalerArgument argument, ArraySegment<byte> item) => argument.ToJS(item));
            JSFunctionBinding.InvokeJS(s_describeSegmentFromCallback, arguments);
            arguments[1].ToManaged(out string? description);
            Assert.Equal(LiveEmptyViewDescription, description);
        }

        // Depth 3: JS calls a C# async callback whose Task completes, now or later, with a default segment
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundFuncOfTaskOfDefaultArraySegmentToJS(bool pending)
        {
            s_describeSegmentFromAsyncCallback ??= JSFunctionBinding.BindJSFunction("describeSegmentFromAsyncCallback", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Function(JSMarshalerType.Task(JSMarshalerType.ArraySegment(JSMarshalerType.Byte)))]);

            Func<Task<ArraySegment<byte>>> producer = pending ? static () => JavaScriptTestHelper.Delayed(default(ArraySegment<byte>)) : static () => Task.FromResult(default(ArraySegment<byte>));

            Task<string?> InvokeDescribe()
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(producer, static (ref JSMarshalerArgument argument, Task<ArraySegment<byte>> task) =>
                    argument.ToJS(task, static (ref JSMarshalerArgument taskArgument, ArraySegment<byte> item) => taskArgument.ToJS(item)));
                JSFunctionBinding.InvokeJS(s_describeSegmentFromAsyncCallback, arguments);
                arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
                return result!;
            }

            Assert.Equal(LiveEmptyViewDescription, await InvokeDescribe());
        }

        #endregion

        #region Hand-bound: Nullable children of a Task or delegate

        private static JSFunctionBinding? s_awaitTaskOfNullableInt32;
        private static JSFunctionBinding? s_promiseOfNullableBigInt;
        private static JSFunctionBinding? s_awaitTaskOfNullableBigInt;
        private static JSFunctionBinding? s_promiseOfNullableDateTime;
        private static JSFunctionBinding? s_callWithNullables;
        private static JSFunctionBinding? s_getBigIntMapper;
        private static JSFunctionBinding? s_awaitCallbackOfTaskOfNullableBool;

        [Theory]
        [InlineData(5, false)]
        [InlineData(5, true)]
        [InlineData(null, false)]
        [InlineData(null, true)]
        public async Task HandBoundTaskOfNullableToJS(int? value, bool pending)
        {
            s_awaitTaskOfNullableInt32 ??= JSFunctionBinding.BindJSFunction("awaitTask", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Int32)), JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Int32))]);

            var tcs = new TaskCompletionSource<int?>();
            Task<int?> result = InvokeAwait(pending ? tcs.Task : Task.FromResult(value));
            if (pending)
            {
                await Task.Yield();
                tcs.SetResult(value);
            }
            Assert.Equal(value, await result);

            static Task<int?> InvokeAwait(Task<int?> task)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(task, static (ref JSMarshalerArgument argument, int? item) => argument.ToJS(item));
                JSFunctionBinding.InvokeJS(s_awaitTaskOfNullableInt32!, arguments);
                arguments[1].ToManaged(out Task<int?>? result, static (ref JSMarshalerArgument argument, out int? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        // long.MaxValue doesn't fit in an Int52, so a mix-up of the two fails
        [Theory]
        [InlineData(long.MaxValue)]
        [InlineData(null)]
        public async Task HandBoundTaskOfNullableBigIntFromJS(long? value)
        {
            s_promiseOfNullableBigInt ??= JSFunctionBinding.BindJSFunction("promiseOfValue", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.BigInt64)), JSMarshalerType.Nullable(JSMarshalerType.BigInt64)]);

            Assert.Equal(value, await InvokePromise(value));

            static Task<long?> InvokePromise(long? value)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJSBig(value);
                JSFunctionBinding.InvokeJS(s_promiseOfNullableBigInt!, arguments);
                arguments[1].ToManaged(out Task<long?>? result, static (ref JSMarshalerArgument argument, out long? item) => argument.ToManagedBig(out item));
                return result!;
            }
        }

        [Theory]
        [InlineData(long.MaxValue, false)]
        [InlineData(long.MaxValue, true)]
        [InlineData(null, false)]
        [InlineData(null, true)]
        public async Task HandBoundTaskOfNullableBigIntToJS(long? value, bool pending)
        {
            s_awaitTaskOfNullableBigInt ??= JSFunctionBinding.BindJSFunction("awaitTask", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.BigInt64)), JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.BigInt64))]);

            var tcs = new TaskCompletionSource<long?>();
            Task<long?> result = InvokeAwait(pending ? tcs.Task : Task.FromResult(value));
            if (pending)
            {
                await Task.Yield();
                tcs.SetResult(value);
            }
            Assert.Equal(value, await result);

            static Task<long?> InvokeAwait(Task<long?> task)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(task, static (ref JSMarshalerArgument argument, long? item) => argument.ToJSBig(item));
                JSFunctionBinding.InvokeJS(s_awaitTaskOfNullableBigInt!, arguments);
                arguments[1].ToManaged(out Task<long?>? result, static (ref JSMarshalerArgument argument, out long? item) => argument.ToManagedBig(out item));
                return result!;
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HandBoundTaskOfNullableDateTimeFromJS(bool hasValue)
        {
            s_promiseOfNullableDateTime ??= JSFunctionBinding.BindJSFunction("promiseOfValue", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.DateTime)), JSMarshalerType.Nullable(JSMarshalerType.DateTime)]);

            DateTime? value = hasValue ? new DateTime(2020, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc) : null;
            Assert.Equal(value, await InvokePromise(value));

            static Task<DateTime?> InvokePromise(DateTime? value)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(value);
                JSFunctionBinding.InvokeJS(s_promiseOfNullableDateTime!, arguments);
                arguments[1].ToManaged(out Task<DateTime?>? result, static (ref JSMarshalerArgument argument, out DateTime? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        // JS calls the Action with 5, null and undefined; undefined arrives as null
        [Fact]
        public void HandBoundActionOfNullableToJS()
        {
            s_callWithNullables ??= JSFunctionBinding.BindJSFunction("callWithNullables", Utils.TestHelperModule,
                [JSMarshalerType.Discard, JSMarshalerType.Action(JSMarshalerType.Nullable(JSMarshalerType.Int32))]);

            var received = new System.Collections.Generic.List<int?>();
            Action<int?> callback = received.Add;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, out int? item) => argument.ToManaged(out item));
            JSFunctionBinding.InvokeJS(s_callWithNullables, arguments);
            Assert.Equal(new int?[] { 5, null, null }, received);
        }

        // The JS function maps null to 7, 7 to null and anything else to the value minus one
        [Theory]
        [InlineData(long.MaxValue, long.MaxValue - 1)]
        [InlineData(null, 7L)]
        [InlineData(7L, null)]
        public void HandBoundFuncOfNullableBigIntFromJS(long? value, long? expected)
        {
            s_getBigIntMapper ??= JSFunctionBinding.BindJSFunction("getBigIntMapper", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Nullable(JSMarshalerType.BigInt64), JSMarshalerType.Nullable(JSMarshalerType.BigInt64))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getBigIntMapper, arguments);
            arguments[1].ToManaged(out Func<long?, long?>? mapper,
                static (ref JSMarshalerArgument argument, long? item) => argument.ToJSBig(item),
                static (ref JSMarshalerArgument argument, out long? item) => argument.ToManagedBig(out item));

            Assert.Equal(expected, mapper!(value));
        }

        // JS calls the C# async callback, awaits its Task and returns the value
        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(null, false)]
        [InlineData(null, true)]
        public async Task HandBoundFuncOfTaskOfNullableToJS(bool? value, bool pending)
        {
            s_awaitCallbackOfTaskOfNullableBool ??= JSFunctionBinding.BindJSFunction("awaitCallbackResult", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Boolean)), JSMarshalerType.Function(JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Boolean)))]);

            Func<Task<bool?>> callback = pending ? () => JavaScriptTestHelper.Delayed(value) : () => Task.FromResult(value);
            Assert.Equal(value, await InvokeAwait(callback));

            static Task<bool?> InvokeAwait(Func<Task<bool?>> callback)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, Task<bool?> task) =>
                    argument.ToJS(task, static (ref JSMarshalerArgument taskArgument, bool? item) => taskArgument.ToJS(item)));
                JSFunctionBinding.InvokeJS(s_awaitCallbackOfTaskOfNullableBool!, arguments);
                arguments[1].ToManaged(out Task<bool?>? result, static (ref JSMarshalerArgument argument, out bool? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        #endregion

        #region Hand-bound: arrays with null elements in delegates

        private static JSFunctionBinding? s_mapStrings;
        private static JSFunctionBinding? s_getStringMapper;
        private static JSFunctionBinding? s_callWithObjectArray;
        private static JSFunctionBinding? s_callWithJSObjectArray;
        private static JSFunctionBinding? s_getObjectArrayRecorder;
        private static JSFunctionBinding? s_getJSObjectArrayRecorder;
        private static JSFunctionBinding? s_describeLastArray;

        // JS calls the C# Func with the array it got and returns what the Func returns
        [Fact]
        public void HandBoundFuncOfStringArraysToJS()
        {
            s_mapStrings ??= JSFunctionBinding.BindJSFunction("mapNumbers", Utils.TestHelperModule,
                [JSMarshalerType.Array(JSMarshalerType.String),
                    JSMarshalerType.Function(JSMarshalerType.Array(JSMarshalerType.String), JSMarshalerType.Array(JSMarshalerType.String)),
                    JSMarshalerType.Array(JSMarshalerType.String)]);

            Func<string?[]?, string?[]?> upper = static values => values?.Select(static value => value?.ToUpperInvariant()).ToArray();
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(upper,
                static (ref JSMarshalerArgument argument, out string?[]? values) => argument.ToManaged(out values),
                static (ref JSMarshalerArgument argument, string?[]? values) => argument.ToJS(values));
            arguments[3].ToJS(new string?[] { "a", null, "c" });
            JSFunctionBinding.InvokeJS(s_mapStrings, arguments);
            arguments[1].ToManaged(out string?[]? result);
            Assert.Equal(new string?[] { "A", null, "C" }, result);
        }

        // C# calls a JS function that appends "!" to every element that isn't null
        [Fact]
        public void HandBoundFuncOfStringArraysFromJS()
        {
            s_getStringMapper ??= JSFunctionBinding.BindJSFunction("getStringMapper", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Array(JSMarshalerType.String), JSMarshalerType.Array(JSMarshalerType.String))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getStringMapper, arguments);
            arguments[1].ToManaged(out Func<string?[]?, string?[]?>? mapper,
                static (ref JSMarshalerArgument argument, string?[]? values) => argument.ToJS(values),
                static (ref JSMarshalerArgument argument, out string?[]? values) => argument.ToManaged(out values));

            Assert.Equal(new string?[] { "a!", null, "c!" }, mapper!(new string?[] { "a", null, "c" }));
        }

        // JS calls the Action with [{ name: "first" }, null]
        [Fact]
        public void HandBoundActionOfObjectArrayToJS()
        {
            s_callWithObjectArray ??= JSFunctionBinding.BindJSFunction("callWithNullElementArray", Utils.TestHelperModule,
                [JSMarshalerType.Discard, JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.Object))]);

            object?[]? received = null;
            Action<object?[]?> callback = values => received = values;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, out object?[]? values) => argument.ToManaged(out values));
            JSFunctionBinding.InvokeJS(s_callWithObjectArray, arguments);

            Assert.NotNull(received);
            Assert.Equal(2, received.Length);
            Assert.Equal("first", Assert.IsAssignableFrom<JSObject>(received[0]).GetPropertyAsString("name"));
            Assert.Null(received[1]);
        }

        [Fact]
        public void HandBoundActionOfJSObjectArrayToJS()
        {
            s_callWithJSObjectArray ??= JSFunctionBinding.BindJSFunction("callWithNullElementArray", Utils.TestHelperModule,
                [JSMarshalerType.Discard, JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.JSObject))]);

            JSObject?[]? received = null;
            Action<JSObject?[]?> callback = values => received = values;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, out JSObject?[]? values) => argument.ToManaged(out values));
            JSFunctionBinding.InvokeJS(s_callWithJSObjectArray, arguments);

            Assert.NotNull(received);
            Assert.Equal(2, received.Length);
            Assert.Equal("first", received[0]!.GetPropertyAsString("name"));
            Assert.Null(received[1]);
        }

        // C# calls a JS function with a null element and JS describes what it got
        [Fact]
        public void HandBoundActionOfObjectArrayFromJS()
        {
            s_getObjectArrayRecorder ??= JSFunctionBinding.BindJSFunction("getArrayRecorder", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.Object))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getObjectArrayRecorder, arguments);
            arguments[1].ToManaged(out Action<object?[]?>? recorder, static (ref JSMarshalerArgument argument, object?[]? values) => argument.ToJS(values));

            recorder!(new object?[] { "a", null, JavaScriptTestHelper.createData("first") });
            Assert.Equal("a,null,first", DescribeLastArray());
        }

        [Fact]
        public void HandBoundActionOfJSObjectArrayFromJS()
        {
            s_getJSObjectArrayRecorder ??= JSFunctionBinding.BindJSFunction("getArrayRecorder", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.Array(JSMarshalerType.JSObject))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getJSObjectArrayRecorder, arguments);
            arguments[1].ToManaged(out Action<JSObject?[]?>? recorder, static (ref JSMarshalerArgument argument, JSObject?[]? values) => argument.ToJS(values));

            recorder!(new JSObject?[] { JavaScriptTestHelper.createData("first"), null });
            Assert.Equal("first,null", DescribeLastArray());
        }

        private static string? DescribeLastArray()
        {
            s_describeLastArray ??= JSFunctionBinding.BindJSFunction("describeLastArray", Utils.TestHelperModule, [JSMarshalerType.String]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_describeLastArray, arguments);
            arguments[1].ToManaged(out string? description);
            return description;
        }

        #endregion

        #region Hand-bound: a Task of an Action, and a Task in a delegate

        private static JSFunctionBinding? s_promiseOfAction;
        private static JSFunctionBinding? s_getActionCalls;
        private static JSFunctionBinding? s_awaitAndCallPlainAction;
        private static JSFunctionBinding? s_callActionOfPlainTask;
        private static JSFunctionBinding? s_getTaskObserver;
        private static JSFunctionBinding? s_getLastTaskOutcome;
        private static JSFunctionBinding? s_describeAsyncCallbackResult;

        private static int GetActionCalls()
        {
            s_getActionCalls ??= JSFunctionBinding.BindJSFunction("getActionCalls", Utils.TestHelperModule, [JSMarshalerType.Int32]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getActionCalls, arguments);
            arguments[1].ToManaged(out int calls);
            return calls;
        }

        // JS resolves a promise with a function, or with null; C# gets an Action and calls it, and JS counts the calls
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundTaskOfActionFromJS(bool isNull)
        {
            s_promiseOfAction ??= JSFunctionBinding.BindJSFunction("promiseOfAction", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Action()), JSMarshalerType.Boolean]);

            Action? action = await InvokePromise(isNull);
            if (isNull)
            {
                Assert.Null(action);
                return;
            }

            Assert.NotNull(action);
            int before = GetActionCalls();
            action();
            action();
            Assert.Equal(before + 2, GetActionCalls());

            static Task<Action?> InvokePromise(bool isNull)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(isNull);
                JSFunctionBinding.InvokeJS(s_promiseOfAction!, arguments);
                arguments[1].ToManaged(out Task<Action?>? result, static (ref JSMarshalerArgument argument, out Action? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        // JS awaits the Task, and calls the Action if there is one
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task HandBoundTaskOfActionToJS(bool isNull, bool pending)
        {
            s_awaitAndCallPlainAction ??= JSFunctionBinding.BindJSFunction("awaitAndCallPlainAction", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Task(JSMarshalerType.Action())]);

            int calls = 0;
            Action? action = isNull ? null : () => calls++;
            var tcs = new TaskCompletionSource<Action?>();
            Task<string?> result = InvokeAwait(pending ? tcs.Task : Task.FromResult(action));
            if (pending)
            {
                await Task.Yield();
                tcs.SetResult(action);
            }

            Assert.Equal(isNull ? "null" : "called", await result);
            Assert.Equal(isNull ? 0 : 1, calls);

            static Task<string?> InvokeAwait(Task<Action?> task)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(task, static (ref JSMarshalerArgument argument, Action? item) => argument.ToJS(item));
                JSFunctionBinding.InvokeJS(s_awaitAndCallPlainAction!, arguments);
                arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        // JS calls the C# Action with a promise that is resolved, resolved later or rejected
        [Theory]
        [InlineData("resolved")]
        [InlineData("delayed")]
        [InlineData("rejected")]
        public async Task HandBoundActionOfTaskToJS(string mode)
        {
            s_callActionOfPlainTask ??= JSFunctionBinding.BindJSFunction("callActionOfTask", Utils.TestHelperModule,
                [JSMarshalerType.Discard, JSMarshalerType.Action(JSMarshalerType.Task()), JSMarshalerType.String, JSMarshalerType.Int32]);

            Task? received = null;
            Action<Task?> callback = task => received = task;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[5];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, out Task? task) => argument.ToManaged(out task));
            arguments[3].ToJS(mode);
            arguments[4].ToJS(0);
            JSFunctionBinding.InvokeJS(s_callActionOfPlainTask, arguments);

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
        public async Task HandBoundActionOfTaskFromJS(string mode)
        {
            s_getTaskObserver ??= JSFunctionBinding.BindJSFunction("getTaskObserver", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.Task())]);
            s_getLastTaskOutcome ??= JSFunctionBinding.BindJSFunction("getLastTaskOutcome", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String)]);

            Action<Task?> observer = GetObserver();
            var tcs = new TaskCompletionSource();
            Task task = mode switch
            {
                "completed" => Task.CompletedTask,
                "faulted" => Task.FromException(new ArgumentException("boom")),
                _ => tcs.Task,
            };
            observer(task);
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

            string? outcome = await GetLastOutcome();
            if (mode.StartsWith("faulted", StringComparison.Ordinal))
            {
                Assert.StartsWith("rejected:", outcome);
                Assert.Contains("boom", outcome);
            }
            else
            {
                Assert.Equal("resolved", outcome);
            }

            static Action<Task?> GetObserver()
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
                arguments[0].Initialize();
                arguments[1].Initialize();
                JSFunctionBinding.InvokeJS(s_getTaskObserver!, arguments);
                arguments[1].ToManaged(out Action<Task?>? observer, static (ref JSMarshalerArgument argument, Task? task) => argument.ToJS(task));
                return observer!;
            }

            static Task<string?> GetLastOutcome()
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
                arguments[0].Initialize();
                arguments[1].Initialize();
                JSFunctionBinding.InvokeJS(s_getLastTaskOutcome!, arguments);
                arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        // JS calls the C# async callback and awaits it; the promise must resolve to undefined, also for a Task that has a result
        [Theory]
        [InlineData("completed")]
        [InlineData("pending")]
        [InlineData("with-result")]
        public async Task HandBoundFuncOfTaskToJS(string kind)
        {
            s_describeAsyncCallbackResult ??= JSFunctionBinding.BindJSFunction("describeAsyncCallbackResult", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Function(JSMarshalerType.Task())]);

            Func<Task> callback = kind switch
            {
                "completed" => static () => Task.CompletedTask,
                "pending" => static () => JavaScriptTestHelper.Delayed(0),
                _ => static () => Task.FromResult(42),
            };
            Assert.Equal("undefined", await InvokeDescribe(callback));

            static Task<string?> InvokeDescribe(Func<Task> callback)
            {
                Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
                arguments[0].Initialize();
                arguments[1].Initialize();
                arguments[2].ToJS(callback, static (ref JSMarshalerArgument argument, Task task) => argument.ToJS(task));
                JSFunctionBinding.InvokeJS(s_describeAsyncCallbackResult!, arguments);
                arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
                return result!;
            }
        }

        #endregion

        #region Hand-bound: delegates with a Nullable argument or result

        private static JSFunctionBinding? s_getNullableMapper;
        private static JSFunctionBinding? s_callNullableMapper;
        private static JSFunctionBinding? s_getNullableRecorder;
        private static JSFunctionBinding? s_describeLastNullable;

        // Maps null to 0 and 0 to null, so a converter that mixes up null and 0 fails in both directions
        private static int? MapNullable(int? value) => value switch
        {
            null => 0,
            0 => null,
            _ => value + 1,
        };

        // C# calls a JS function: the argument goes C# to JS, the result JS to C#
        [Theory]
        [InlineData(null, 0)]
        [InlineData(0, null)]
        [InlineData(5, 6)]
        public void HandBoundFuncOfNullableFromJS(int? value, int? expected)
        {
            s_getNullableMapper ??= JSFunctionBinding.BindJSFunction("getNullableMapper", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Nullable(JSMarshalerType.Int32), JSMarshalerType.Nullable(JSMarshalerType.Int32))]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getNullableMapper, arguments);
            arguments[1].ToManaged(out Func<int?, int?>? mapper,
                static (ref JSMarshalerArgument argument, int? item) => argument.ToJS(item),
                static (ref JSMarshalerArgument argument, out int? item) => argument.ToManaged(out item));

            Assert.Equal(expected, mapper!(value));
        }

        // JS calls a C# Func: the argument goes JS to C#, the result C# to JS
        [Fact]
        public void HandBoundFuncOfNullableToJS()
        {
            s_callNullableMapper ??= JSFunctionBinding.BindJSFunction("callNullableMapper", Utils.TestHelperModule,
                [JSMarshalerType.String, JSMarshalerType.Function(JSMarshalerType.Nullable(JSMarshalerType.Int32), JSMarshalerType.Nullable(JSMarshalerType.Int32))]);

            Func<int?, int?> mapper = MapNullable;
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(mapper,
                static (ref JSMarshalerArgument argument, out int? item) => argument.ToManaged(out item),
                static (ref JSMarshalerArgument argument, int? item) => argument.ToJS(item));
            JSFunctionBinding.InvokeJS(s_callNullableMapper, arguments);
            arguments[1].ToManaged(out string? result);
            Assert.Equal("[0,null,6]", result);
        }

        // C# calls a JS Action, which records what it got; JS must see null, not undefined or 0
        [Theory]
        [InlineData(null, "null")]
        [InlineData(0, "number:0")]
        [InlineData(5, "number:5")]
        public void HandBoundActionOfNullableFromJS(int? value, string expected)
        {
            s_getNullableRecorder ??= JSFunctionBinding.BindJSFunction("getNullableRecorder", Utils.TestHelperModule,
                [JSMarshalerType.Action(JSMarshalerType.Nullable(JSMarshalerType.Int32))]);
            s_describeLastNullable ??= JSFunctionBinding.BindJSFunction("describeLastNullable", Utils.TestHelperModule,
                [JSMarshalerType.String]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[2];
            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_getNullableRecorder, arguments);
            arguments[1].ToManaged(out Action<int?>? recorder, static (ref JSMarshalerArgument argument, int? item) => argument.ToJS(item));

            recorder!(value);

            arguments[0].Initialize();
            arguments[1].Initialize();
            JSFunctionBinding.InvokeJS(s_describeLastNullable, arguments);
            arguments[1].ToManaged(out string? description);
            Assert.Equal(expected, description);
        }

        #endregion

        #region Hand-bound: Task results of exports, and async callbacks that came from JS

        private static JSFunctionBinding? s_callExportOfIntArray;
        private static JSFunctionBinding? s_callExportOfNullable;
        private static JSFunctionBinding? s_promiseOfStringArray;
        private static JSFunctionBinding? s_getFunctionOfTaskResolvedWith;
        private static JSFunctionBinding? s_getAsyncProducerOfInt;
        private static JSFunctionBinding? s_getAsyncProducerOfNullable;

        // JS calls a [JSExport] that returns a Task<int[]>: completed when it returns, or completing later. Both give an Int32Array.
        // An already-completed result must be converted by the converter that the signature binds, not by its slot kind.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundExportOfTaskOfIntArray(bool pending)
        {
            HandBoundExports.EnsureBound();
            s_callExportOfIntArray ??= JSFunctionBinding.BindJSFunction("callHandBoundExportOfIntArray", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Boolean]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(pending);
            JSFunctionBinding.InvokeJS(s_callExportOfIntArray, arguments);
            arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
            Assert.Equal("Int32Array:1,2,3", await result!);
        }

        // the same for a Task<int?>, where JS must get exactly null for a null result and exactly 0 for a zero result
        [Theory]
        [InlineData(null, false, "null")]
        [InlineData(null, true, "null")]
        [InlineData(0, false, "number:0")]
        [InlineData(0, true, "number:0")]
        [InlineData(5, false, "number:5")]
        [InlineData(5, true, "number:5")]
        public async Task HandBoundExportOfTaskOfNullable(int? value, bool pending, string expected)
        {
            HandBoundExports.EnsureBound();
            s_callExportOfNullable ??= JSFunctionBinding.BindJSFunction("callHandBoundExportOfNullable", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.String), JSMarshalerType.Nullable(JSMarshalerType.Int32), JSMarshalerType.Boolean]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value);
            arguments[3].ToJS(pending);
            JSFunctionBinding.InvokeJS(s_callExportOfNullable, arguments);
            arguments[1].ToManaged(out Task<string?>? result, static (ref JSMarshalerArgument argument, out string? item) => argument.ToManaged(out item));
            Assert.Equal(expected, await result!);
        }

        // JS resolves a promise with an array that has a null element, now or later; C# gets it as a Task<string?[]>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HandBoundTaskOfStringArrayFromJS(bool delayed)
        {
            s_promiseOfStringArray ??= JSFunctionBinding.BindJSFunction("promiseOfValueMaybeDelayed", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Array(JSMarshalerType.String)), JSMarshalerType.Array(JSMarshalerType.String), JSMarshalerType.Boolean]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(new string?[] { "a", null, "c" });
            arguments[3].ToJS(delayed);
            JSFunctionBinding.InvokeJS(s_promiseOfStringArray, arguments);
            arguments[1].ToManaged(out Task<string?[]?>? result, static (ref JSMarshalerArgument argument, out string?[]? item) => argument.ToManaged(out item));
            Assert.Equal(new string?[] { "a", null, "c" }, await result!);
        }

        // C# holds a JS function as a Func<Task>. C# never reads the value that its promise resolves to, so it must not be marshaled,
        // also not when the dynamic marshaler can't handle it (a bigint, an Int16Array).
        [Theory]
        [InlineData("null")]
        [InlineData("string")]
        [InlineData("object")]
        [InlineData("bigint")]
        [InlineData("int16array")]
        public async Task HandBoundFuncOfTaskWithoutResultFromJS(string kind)
        {
            Func<Task> callback = GetFunctionOfTaskResolvedWith(kind);
            await callback();
            await callback();
        }

        internal static Func<Task> GetFunctionOfTaskResolvedWith(string kind)
        {
            s_getFunctionOfTaskResolvedWith ??= JSFunctionBinding.BindJSFunction("getFunctionOfTaskResolvedWith", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Task()), JSMarshalerType.String]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(kind);
            JSFunctionBinding.InvokeJS(s_getFunctionOfTaskResolvedWith, arguments);
            arguments[1].ToManaged(out Func<Task>? callback, static (ref JSMarshalerArgument argument, out Task task) => argument.ToManaged(out task));
            return callback!;
        }

        // C# holds a JS function as a Func<Task<int>>, and calls it twice; its promise is resolved already or later
        [Theory]
        [InlineData(5, false)]
        [InlineData(5, true)]
        [InlineData(0, false)]
        [InlineData(0, true)]
        public async Task HandBoundFuncOfTaskOfIntFromJS(int value, bool delayed)
        {
            s_getAsyncProducerOfInt ??= JSFunctionBinding.BindJSFunction("getAsyncProducer", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Task(JSMarshalerType.Int32)), JSMarshalerType.Int32, JSMarshalerType.Boolean]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value);
            arguments[3].ToJS(delayed);
            JSFunctionBinding.InvokeJS(s_getAsyncProducerOfInt, arguments);
            arguments[1].ToManaged(out Func<Task<int>>? producer,
                static (ref JSMarshalerArgument argument, out Task<int> task) => argument.ToManaged(out task, static (ref JSMarshalerArgument item, out int result) => item.ToManaged(out result)));

            Assert.Equal(value, await producer!());
            Assert.Equal(value, await producer());
        }

        // the same for a Func<Task<int?>>, with a null result
        [Theory]
        [InlineData(null, false)]
        [InlineData(null, true)]
        [InlineData(0, false)]
        [InlineData(0, true)]
        [InlineData(5, true)]
        public async Task HandBoundFuncOfTaskOfNullableFromJS(int? value, bool delayed)
        {
            s_getAsyncProducerOfNullable ??= JSFunctionBinding.BindJSFunction("getAsyncProducer", Utils.TestHelperModule,
                [JSMarshalerType.Function(JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Int32))), JSMarshalerType.Nullable(JSMarshalerType.Int32), JSMarshalerType.Boolean]);

            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[4];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(value);
            arguments[3].ToJS(delayed);
            JSFunctionBinding.InvokeJS(s_getAsyncProducerOfNullable, arguments);
            arguments[1].ToManaged(out Func<Task<int?>>? producer,
                static (ref JSMarshalerArgument argument, out Task<int?> task) => argument.ToManaged(out task, static (ref JSMarshalerArgument item, out int? result) => item.ToManaged(out result)));

            Assert.Equal(value, await producer!());
            Assert.Equal(value, await producer());
        }

        // a signature has at least the result type. The manual binding API must refuse an empty one without allocating anything.
        [Fact]
        public void BindJSFunctionWithoutResultTypeThrows()
        {
            Assert.Throws<ArgumentException>(() => JSFunctionBinding.BindJSFunction("promiseOfValue", Utils.TestHelperModule, ReadOnlySpan<JSMarshalerType>.Empty));
        }

        #endregion
    }

    // [JSExport]s bound by hand, the way the generated registration does it, for shapes the generator doesn't accept yet.
    // BindManagedFunction looks for the wrapper under the name __Wrapper_{method}_{signature hash}.
    internal static class HandBoundExports
    {
        private const string ClassName = "[System.Runtime.InteropServices.JavaScript.Tests]System.Runtime.InteropServices.JavaScript.Tests.HandBoundExports";
        private const int TaskOfIntArrayHash = 1001;
        private const int TaskOfNullableHash = 1002;
        private static bool s_bound;

        internal static void EnsureBound()
        {
            if (s_bound)
            {
                return;
            }

            JSFunctionBinding.BindManagedFunction(ClassName + ":TaskOfIntArray", TaskOfIntArrayHash,
                [JSMarshalerType.Task(JSMarshalerType.Array(JSMarshalerType.Int32)), JSMarshalerType.Boolean]);
            JSFunctionBinding.BindManagedFunction(ClassName + ":TaskOfNullable", TaskOfNullableHash,
                [JSMarshalerType.Task(JSMarshalerType.Nullable(JSMarshalerType.Int32)), JSMarshalerType.Nullable(JSMarshalerType.Int32), JSMarshalerType.Boolean]);
            s_bound = true;
        }

        public static Task<int[]> TaskOfIntArray(bool pending)
            => pending ? JavaScriptTestHelper.Delayed(new[] { 1, 2, 3 }) : Task.FromResult(new[] { 1, 2, 3 });

        public static Task<int?> TaskOfNullable(int? value, bool pending)
            => pending ? JavaScriptTestHelper.Delayed(value) : Task.FromResult(value);

        internal static unsafe void __Wrapper_TaskOfIntArray_1001(JSMarshalerArgument* __arguments_buffer)
        {
            ref JSMarshalerArgument exception = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[0]);
            ref JSMarshalerArgument result = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[1]);
            ref JSMarshalerArgument arg1 = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[2]);
            try
            {
                arg1.ToManaged(out bool pending);
                result.ToJS(TaskOfIntArray(pending), static (ref JSMarshalerArgument item, int[] value) => item.ToJS(value));
            }
            catch (Exception ex)
            {
                exception.ToJS(ex);
            }
        }

        internal static unsafe void __Wrapper_TaskOfNullable_1002(JSMarshalerArgument* __arguments_buffer)
        {
            ref JSMarshalerArgument exception = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[0]);
            ref JSMarshalerArgument result = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[1]);
            ref JSMarshalerArgument arg1 = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[2]);
            ref JSMarshalerArgument arg2 = ref /* SAFETY: To be audited */ unsafe(__arguments_buffer[3]);
            try
            {
                arg1.ToManaged(out int? value);
                arg2.ToManaged(out bool pending);
                result.ToJS(TaskOfNullable(value, pending), static (ref JSMarshalerArgument item, int? resolved) => item.ToJS(resolved));
            }
            catch (Exception ex)
            {
                exception.ToJS(ex);
            }
        }
    }

    public partial class JavaScriptTestHelper
    {
        // a compacting GC, for tests that check pinned memory survives
        [JSExport]
        internal static void CollectGarbage()
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        internal static async Task<T> Delayed<T>(T value)
        {
            await Task.Delay(1);
            return value;
        }
    }
}
