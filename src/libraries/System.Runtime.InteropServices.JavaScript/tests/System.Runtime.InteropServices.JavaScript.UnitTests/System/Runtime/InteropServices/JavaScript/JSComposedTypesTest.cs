// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    // Arrays, ArraySegments, delegates and Tasks composed in every position, end to end through the generator.
    // JS wraps what it is given in new functions and promises (deepWrap), so a call crosses the boundary in both directions.
    // A wrapX import covers the generated code of the import: the wrapper calls the original. An invokeX import covers the code of the export: JS passes the wrapped value to ExportX and wraps what it returns.
    public class JSComposedTypesTest : JSInteropTestBase, IAsyncLifetime
    {
        #region Arrays in delegates

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfInt32Arrays(bool throughExport)
        {
            Func<int[], int[]> original = static values => values.Select(static value => value * 2).ToArray();
            Func<int[], int[]> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfInt32Arrays(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfInt32Arrays))
                : JavaScriptTestHelper.ComposedWrapFuncOfInt32Arrays(original);

            Assert.Equal(new[] { 2, -4, 6 }, wrapped([1, -2, 3]));
            Assert.Empty(wrapped([]));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfStringArrays(bool throughExport)
        {
            // a null element stays null, in the argument and in the result
            Func<string[], string[]> original = static values => values.Select(static value => value is null ? null! : value + "!").ToArray();
            Func<string[], string[]> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfStringArrays(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfStringArrays))
                : JavaScriptTestHelper.ComposedWrapFuncOfStringArrays(original);

            Assert.Equal(new[] { "a!", null!, "!" }, wrapped(["a", null!, ""]));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ActionOfDoubleArray(bool throughExport)
        {
            double[]? received = null;
            Action<double[]> original = value => received = value;
            Action<double[]> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeActionOfDoubleArray(original, nameof(JavaScriptTestHelper.ComposedExportActionOfDoubleArray))
                : JavaScriptTestHelper.ComposedWrapActionOfDoubleArray(original);

            wrapped([1.5, -0.25, double.MaxValue]);
            Assert.Equal(new[] { 1.5, -0.25, double.MaxValue }, received);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncReturningByteArray(bool throughExport)
        {
            Func<byte[]> original = static () => [0, 42, byte.MaxValue];
            Func<byte[]> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncReturningByteArray(original, nameof(JavaScriptTestHelper.ComposedExportFuncReturningByteArray))
                : JavaScriptTestHelper.ComposedWrapFuncReturningByteArray(original);

            Assert.Equal(new byte[] { 0, 42, byte.MaxValue }, wrapped());
        }

        #endregion

        #region Delegates in delegates

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ActionOfAction(bool throughExport)
        {
            Action<Action<int>> original = static callback => callback(42);
            Action<Action<int>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeActionOfAction(original, nameof(JavaScriptTestHelper.ComposedExportActionOfAction))
                : JavaScriptTestHelper.ComposedWrapActionOfAction(original);

            var received = new List<int>();
            wrapped(received.Add);
            Assert.Equal(new[] { 42 }, received);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfFuncResult(bool throughExport)
        {
            Func<Func<int>> original = static () => static () => 7;
            Func<Func<int>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfFuncResult(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfFuncResult))
                : JavaScriptTestHelper.ComposedWrapFuncOfFuncResult(original);

            Assert.Equal(7, wrapped()());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfFuncArgument(bool throughExport)
        {
            Func<Func<int, int>, int> original = static callback => callback(20) + 1;
            Func<Func<int, int>, int> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfFuncArgument(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfFuncArgument))
                : JavaScriptTestHelper.ComposedWrapFuncOfFuncArgument(original);

            Assert.Equal(41, wrapped(static value => value * 2));
        }

        #endregion

        #region Nullables in delegates

        // null and 0 swap, so a converter that mixes them up fails in both directions
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfNullable(bool throughExport)
        {
            Func<int?, int?> original = static value => value switch { null => 0, 0 => null, _ => value + 1 };
            Func<int?, int?> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfNullable(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfNullable))
                : JavaScriptTestHelper.ComposedWrapFuncOfNullable(original);

            Assert.Equal(0, wrapped(null));
            Assert.Null(wrapped(0));
            Assert.Equal(6, wrapped(5));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ActionOfNullable(bool throughExport)
        {
            var received = new List<int?>();
            Action<int?> original = received.Add;
            Action<int?> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeActionOfNullable(original, nameof(JavaScriptTestHelper.ComposedExportActionOfNullable))
                : JavaScriptTestHelper.ComposedWrapActionOfNullable(original);

            wrapped(null);
            wrapped(0);
            wrapped(5);
            Assert.Equal(new int?[] { null, 0, 5 }, received);
        }

        #endregion

        #region Several nested arguments

        // every argument is another kind of type, so a mix-up of two positions fails
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FuncOfMixedArguments(bool throughExport)
        {
            Func<int[], Action<string>, int?, Task<string>> original = static (values, callback, extra) =>
            {
                callback("called");
                return Task.FromResult($"{values.Sum()}:{extra?.ToString() ?? "null"}");
            };
            Func<int[], Action<string>, int?, Task<string>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfMixedArguments(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfMixedArguments))
                : JavaScriptTestHelper.ComposedWrapFuncOfMixedArguments(original);

            var received = new List<string>();
            Assert.Equal("6:null", await wrapped([1, 2, 3], received.Add, null));
            Assert.Equal("6:4", await wrapped([1, 2, 3], received.Add, 4));
            Assert.Equal(new[] { "called", "called" }, received);
        }

        #endregion

        #region ArraySegments in Tasks and delegates

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task TaskOfArraySegment(bool throughExport, bool pending)
        {
            byte[] array = [1, 2, 3, 4, 5, 6, 7, 8];
            var segment = new ArraySegment<byte>(array, 2, 4);
            var tcs = new TaskCompletionSource<ArraySegment<byte>>();
            Task<ArraySegment<byte>> original = pending ? tcs.Task : Task.FromResult(segment);
            Task<ArraySegment<byte>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeTaskOfArraySegment(original, nameof(JavaScriptTestHelper.ComposedExportTaskOfArraySegment))
                : JavaScriptTestHelper.ComposedWrapTaskOfArraySegment(original);
            if (pending)
            {
                await Task.Yield();
                tcs.SetResult(segment);
            }

            ArraySegment<byte> result = await wrapped;
            // JS only hands back a segment that C# created: it is the same window on the same array
            Assert.Same(array, result.Array);
            Assert.Equal(2, result.Offset);
            Assert.Equal(4, result.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ActionOfArraySegment(bool throughExport)
        {
            byte[] array = [1, 2, 3, 4, 5];
            ArraySegment<byte> received = default;
            Action<ArraySegment<byte>> original = value => received = value;
            Action<ArraySegment<byte>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeActionOfArraySegment(original, nameof(JavaScriptTestHelper.ComposedExportActionOfArraySegment))
                : JavaScriptTestHelper.ComposedWrapActionOfArraySegment(original);

            wrapped(new ArraySegment<byte>(array, 1, 3));
            Assert.Same(array, received.Array);
            Assert.Equal(1, received.Offset);
            Assert.Equal(3, received.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncReturningArraySegment(bool throughExport)
        {
            double[] array = [1, 2, 3, 4, 5];
            Func<ArraySegment<double>> original = () => new ArraySegment<double>(array, 2, 3);
            Func<ArraySegment<double>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncReturningArraySegment(original, nameof(JavaScriptTestHelper.ComposedExportFuncReturningArraySegment))
                : JavaScriptTestHelper.ComposedWrapFuncReturningArraySegment(original);

            ArraySegment<double> result = wrapped();
            Assert.Same(array, result.Array);
            Assert.Equal(2, result.Offset);
            Assert.Equal(3, result.Count);
        }

        #endregion

        #region Deep trees

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, true)]
        public async Task TaskOfFuncOfTaskOfArray(bool throughExport, bool outerPending, bool innerPending)
        {
            var outer = new TaskCompletionSource<Func<Task<int[]>>>();
            var inner = new TaskCompletionSource<int[]>();
            Func<Task<int[]>> producer = () => innerPending ? inner.Task : Task.FromResult(new[] { 1, 2, 3 });
            Task<Func<Task<int[]>>> original = outerPending ? outer.Task : Task.FromResult(producer);
            Task<Func<Task<int[]>>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeTaskOfFuncOfTaskOfArray(original, nameof(JavaScriptTestHelper.ComposedExportTaskOfFuncOfTaskOfArray))
                : JavaScriptTestHelper.ComposedWrapTaskOfFuncOfTaskOfArray(original);
            if (outerPending)
            {
                await Task.Yield();
                outer.SetResult(producer);
            }

            Func<Task<int[]>> function = await wrapped;
            Task<int[]> result = function();
            if (innerPending)
            {
                await Task.Yield();
                inner.SetResult([1, 2, 3]);
            }
            Assert.Equal(new[] { 1, 2, 3 }, await result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FuncOfFuncOfFuncOfArray(bool throughExport)
        {
            Func<Func<Func<int[]>>> original = static () => static () => static () => [1, 2, 3];
            Func<Func<Func<int[]>>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfFuncOfFuncOfArray(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfFuncOfFuncOfArray))
                : JavaScriptTestHelper.ComposedWrapFuncOfFuncOfFuncOfArray(original);

            Assert.Equal(new[] { 1, 2, 3 }, wrapped()()());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FuncOfActionOfArrayReturningTaskOfArray(bool throughExport)
        {
            Func<Action<int[]>, Task<int[]>> original = static async callback =>
            {
                callback([4, 5]);
                await Task.Yield();
                return [6];
            };
            Func<Action<int[]>, Task<int[]>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfActionOfArray(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfActionOfArray))
                : JavaScriptTestHelper.ComposedWrapFuncOfActionOfArray(original);

            int[]? recorded = null;
            int[] result = await wrapped(value => recorded = value);
            Assert.Equal(new[] { 4, 5 }, recorded);
            Assert.Equal(new[] { 6 }, result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FuncOfFuncOfTaskOfArraySegment(bool throughExport)
        {
            Func<Func<Task<ArraySegment<byte>>>, Task<int>> original = static async producer => (await producer()).Count;
            Func<Func<Task<ArraySegment<byte>>>, Task<int>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeFuncOfFuncOfTaskOfArraySegment(original, nameof(JavaScriptTestHelper.ComposedExportFuncOfFuncOfTaskOfArraySegment))
                : JavaScriptTestHelper.ComposedWrapFuncOfFuncOfTaskOfArraySegment(original);

            byte[] array = [1, 2, 3, 4, 5, 6];
            Assert.Equal(4, await wrapped(() => Task.FromResult(new ArraySegment<byte>(array, 1, 4))));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskOfActionOfArraySegment(bool throughExport)
        {
            ArraySegment<byte> received = default;
            Task<Action<ArraySegment<byte>>> original = Task.FromResult<Action<ArraySegment<byte>>>(value => received = value);
            Task<Action<ArraySegment<byte>>> wrapped = throughExport
                ? JavaScriptTestHelper.ComposedInvokeTaskOfActionOfArraySegment(original, nameof(JavaScriptTestHelper.ComposedExportTaskOfActionOfArraySegment))
                : JavaScriptTestHelper.ComposedWrapTaskOfActionOfArraySegment(original);

            byte[] array = [9, 8, 7, 6];
            (await wrapped)(new ArraySegment<byte>(array, 1, 2));
            Assert.Same(array, received.Array);
            Assert.Equal(1, received.Offset);
            Assert.Equal(2, received.Count);
        }

        #endregion
    }

    public partial class JavaScriptTestHelper
    {
        #region Composed types

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>]
        internal static partial Func<int[], int[]> ComposedWrapFuncOfInt32Arrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>] Func<int[], int[]> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>]
        internal static partial Func<int[], int[]> ComposedInvokeFuncOfInt32Arrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>] Func<int[], int[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>]
        internal static Func<int[], int[]> ComposedExportFuncOfInt32Arrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>] Func<int[], int[]> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>]
        internal static partial Func<string[], string[]> ComposedWrapFuncOfStringArrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>] Func<string[], string[]> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>]
        internal static partial Func<string[], string[]> ComposedInvokeFuncOfStringArrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>] Func<string[], string[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>]
        internal static Func<string[], string[]> ComposedExportFuncOfStringArrays([JSMarshalAs<JSType.Function<JSType.Array<JSType.String>, JSType.Array<JSType.String>>>] Func<string[], string[]> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static partial Action<double[]> ComposedWrapActionOfDoubleArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Action<double[]> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static partial Action<double[]> ComposedInvokeActionOfDoubleArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Action<double[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static Action<double[]> ComposedExportActionOfDoubleArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Action<double[]> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static partial Func<byte[]> ComposedWrapFuncReturningByteArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Func<byte[]> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static partial Func<byte[]> ComposedInvokeFuncReturningByteArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Func<byte[]> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>]
        internal static Func<byte[]> ComposedExportFuncReturningByteArray([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Func<byte[]> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static partial Action<Action<int>> ComposedWrapActionOfAction([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Action<Action<int>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static partial Action<Action<int>> ComposedInvokeActionOfAction([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Action<Action<int>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static Action<Action<int>> ComposedExportActionOfAction([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Action<Action<int>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static partial Func<Func<int>> ComposedWrapFuncOfFuncResult([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Func<Func<int>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static partial Func<Func<int>> ComposedInvokeFuncOfFuncResult([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Func<Func<int>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
        internal static Func<Func<int>> ComposedExportFuncOfFuncResult([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Func<Func<int>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>]
        internal static partial Func<Func<int, int>, int> ComposedWrapFuncOfFuncArgument([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>] Func<Func<int, int>, int> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>]
        internal static partial Func<Func<int, int>, int> ComposedInvokeFuncOfFuncArgument([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>] Func<Func<int, int>, int> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>]
        internal static Func<Func<int, int>, int> ComposedExportFuncOfFuncArgument([JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>] Func<Func<int, int>, int> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>]
        internal static partial Func<int?, int?> ComposedWrapFuncOfNullable([JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int?, int?> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>]
        internal static partial Func<int?, int?> ComposedInvokeFuncOfNullable([JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int?, int?> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>]
        internal static Func<int?, int?> ComposedExportFuncOfNullable([JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int?, int?> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number>>]
        internal static partial Action<int?> ComposedWrapActionOfNullable([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int?> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Number>>]
        internal static partial Action<int?> ComposedInvokeActionOfNullable([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int?> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Number>>]
        internal static Action<int?> ComposedExportActionOfNullable([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int?> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>]
        internal static partial Func<int[], Action<string>, int?, Task<string>> ComposedWrapFuncOfMixedArguments([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>] Func<int[], Action<string>, int?, Task<string>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>]
        internal static partial Func<int[], Action<string>, int?, Task<string>> ComposedInvokeFuncOfMixedArguments([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>] Func<int[], Action<string>, int?, Task<string>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>]
        internal static Func<int[], Action<string>, int?, Task<string>> ComposedExportFuncOfMixedArguments([JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Function<JSType.String>, JSType.Number, JSType.Promise<JSType.String>>>] Func<int[], Action<string>, int?, Task<string>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.MemoryView>>]
        internal static partial Task<ArraySegment<byte>> ComposedWrapTaskOfArraySegment([JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<byte>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.MemoryView>>]
        internal static partial Task<ArraySegment<byte>> ComposedInvokeTaskOfArraySegment([JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<byte>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.MemoryView>>]
        internal static Task<ArraySegment<byte>> ComposedExportTaskOfArraySegment([JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<byte>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Action<ArraySegment<byte>> ComposedWrapActionOfArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Action<ArraySegment<byte>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Action<ArraySegment<byte>> ComposedInvokeActionOfArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Action<ArraySegment<byte>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static Action<ArraySegment<byte>> ComposedExportActionOfArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Action<ArraySegment<byte>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Func<ArraySegment<double>> ComposedWrapFuncReturningArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<double>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static partial Func<ArraySegment<double>> ComposedInvokeFuncReturningArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<double>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
        internal static Func<ArraySegment<double>> ComposedExportFuncReturningArraySegment([JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<double>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>]
        internal static partial Task<Func<Task<int[]>>> ComposedWrapTaskOfFuncOfTaskOfArray([JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>] Task<Func<Task<int[]>>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>]
        internal static partial Task<Func<Task<int[]>>> ComposedInvokeTaskOfFuncOfTaskOfArray([JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>] Task<Func<Task<int[]>>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>]
        internal static Task<Func<Task<int[]>>> ComposedExportTaskOfFuncOfTaskOfArray([JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>] Task<Func<Task<int[]>>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>]
        internal static partial Func<Func<Func<int[]>>> ComposedWrapFuncOfFuncOfFuncOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>] Func<Func<Func<int[]>>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>]
        internal static partial Func<Func<Func<int[]>>> ComposedInvokeFuncOfFuncOfFuncOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>] Func<Func<Func<int[]>>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>]
        internal static Func<Func<Func<int[]>>> ComposedExportFuncOfFuncOfFuncOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>] Func<Func<Func<int[]>>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>]
        internal static partial Func<Action<int[]>, Task<int[]>> ComposedWrapFuncOfActionOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Action<int[]>, Task<int[]>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>]
        internal static partial Func<Action<int[]>, Task<int[]>> ComposedInvokeFuncOfActionOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Action<int[]>, Task<int[]>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>]
        internal static Func<Action<int[]>, Task<int[]>> ComposedExportFuncOfActionOfArray([JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Action<int[]>, Task<int[]>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>]
        internal static partial Func<Func<Task<ArraySegment<byte>>>, Task<int>> ComposedWrapFuncOfFuncOfTaskOfArraySegment([JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>] Func<Func<Task<ArraySegment<byte>>>, Task<int>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>]
        internal static partial Func<Func<Task<ArraySegment<byte>>>, Task<int>> ComposedInvokeFuncOfFuncOfTaskOfArraySegment([JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>] Func<Func<Task<ArraySegment<byte>>>, Task<int>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>]
        internal static Func<Func<Task<ArraySegment<byte>>>, Task<int>> ComposedExportFuncOfFuncOfTaskOfArraySegment([JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>] Func<Func<Task<ArraySegment<byte>>>, Task<int>> value) => value;

        [JSImport("deepWrap", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>]
        internal static partial Task<Action<ArraySegment<byte>>> ComposedWrapTaskOfActionOfArraySegment([JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>] Task<Action<ArraySegment<byte>>> value);
        [JSImport("invokeWrapped", "JavaScriptTestHelper")]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>]
        internal static partial Task<Action<ArraySegment<byte>>> ComposedInvokeTaskOfActionOfArraySegment([JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>] Task<Action<ArraySegment<byte>>> value, [JSMarshalAs<JSType.String>] string name);
        [JSExport]
        [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>]
        internal static Task<Action<ArraySegment<byte>>> ComposedExportTaskOfActionOfArraySegment([JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>] Task<Action<ArraySegment<byte>>> value) => value;

        #endregion
    }
}
