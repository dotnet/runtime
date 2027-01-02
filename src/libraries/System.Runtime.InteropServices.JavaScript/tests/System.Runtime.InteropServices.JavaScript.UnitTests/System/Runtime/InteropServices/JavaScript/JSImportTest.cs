// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Threading;
using Xunit;
using System.Diagnostics.CodeAnalysis;
#pragma warning disable xUnit1026 // Theory methods should use all of their parameters

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    public class JSImportTest : JSInteropTestBase, IAsyncLifetime
    {
        [Fact]
        public void StructSize()
        {
            Assert.Equal(IntPtr.Size == 8 ? 56 : 32, sizeof(JSMarshalerArgument));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBrowserDomSupportedOrNodeJS))] // not V8 shell
        public void PrototypeNotEqual()
        {
            using var temp1 = JSHost.GlobalThis.GetPropertyAsJSObject("EventTarget");
            using var temp2 = JSHost.GlobalThis.GetPropertyAsJSObject("Window");
            Assert.NotEqual(temp1, temp2);
        }

        [Fact]
        public void InvokeJSUsesCurrentRuntimeWithoutAppGlobal()
        {
            using var globalThis = JSHost.GlobalThis;
            Assert.False(globalThis.HasProperty("App"));
            Assert.True(globalThis.HasProperty("runtime0"));
            Assert.Equal("true", Utils.InvokeJS("""
                Module === runtime0.Module && INTERNAL === runtime0.INTERNAL
                """));
            Assert.Null(Utils.InvokeJS("'ignored'"));
        }

        [Fact]
        public async Task MultipleImportAsync()
        {
            var first = await JSHost.ImportAsync(Utils.TestHelperModule, "../JavaScriptTestHelper.mjs");
            var second = await JSHost.ImportAsync(Utils.TestHelperModule, "../JavaScriptTestHelper.mjs");
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal("object", first.GetTypeOfProperty("instance"));
            var instance1 = first.GetPropertyAsJSObject("instance");
            var instance2 = second.GetPropertyAsJSObject("instance");
            Assert.Same(instance1, instance2);
            first.Dispose();
            second.Dispose();
            instance1.Dispose();
        }

        [Fact]
        public void MissingImport()
        {
            var ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.IntentionallyMissingImport());
            Assert.Contains("intentionallyMissingImport must be a Function but was undefined", ex.Message);
        }

        [Fact]
        public async Task MissingImportAsync()
        {
            var ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.IntentionallyMissingImportAsync());
            Assert.Contains("intentionallyMissingImportAsync must be a Function but was undefined", ex.Message);
        }

        // because in MT JSHost.ImportAsync is really async, it will finish before the caller could cancel it
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public async Task CancelableImportAsync()
        {
            var cts = new CancellationTokenSource();
            var exTask = Assert.ThrowsAsync<JSException>(async () => await JSHost.ImportAsync(Utils.TestHelperModule, "../JavaScriptTestHelper.mjs", cts.Token));
            cts.Cancel();
            var actualEx2 = await exTask;
            Assert.Equal("Error: OperationCanceledException", actualEx2.Message);

            var actualEx = await Assert.ThrowsAsync<JSException>(async () => await JSHost.ImportAsync(Utils.TestHelperModule, "../JavaScriptTestHelper.mjs", new CancellationToken(true)));
            Assert.Equal("Error: OperationCanceledException", actualEx.Message);
        }

        [Fact]
        public void GlobalThis()
        {
            var globalThis = JSHost.GlobalThis;
            Assert.Null(globalThis.GetPropertyAsString("dummy"));
            Assert.False(globalThis.HasProperty("dummy"));
            Assert.Equal("undefined", globalThis.GetTypeOfProperty("dummy"));
            Assert.Equal("function", globalThis.GetTypeOfProperty("Array"));
            var javaScriptTestHelper = globalThis.GetPropertyAsJSObject("javaScriptTestHelper");
            Assert.NotNull(javaScriptTestHelper);
            globalThis.Dispose();
            javaScriptTestHelper.Dispose();
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public void JSObjectReacquiredBeforeFinalization(bool disposeExplicitly)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            int handlesBefore = JavaScriptTestHelper.GetProxyCounts()[0];

            WeakReference<JSObject> reference = GetUnrootedProxy();
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                ReacquireProxy(reference, disposeExplicitly && i == 2);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(reference.TryGetTarget(out _));
            Assert.True(JavaScriptTestHelper.GetProxyCounts()[0] <= handlesBefore);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference<JSObject> GetUnrootedProxy()
            {
                return new WeakReference<JSObject>(JSHost.GlobalThis, trackResurrection: true);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static void ReacquireProxy(WeakReference<JSObject> reference, bool dispose)
            {
                JSObject proxy = JSHost.GlobalThis;
                Assert.True(reference.TryGetTarget(out JSObject original));
                Assert.Same(original, proxy);

                GC.WaitForPendingFinalizers();

                Assert.False(proxy.IsDisposed);
                Assert.True(proxy.HasProperty("Array"));
                if (dispose)
                {
                    proxy.Dispose();
                    Assert.True(proxy.IsDisposed);
                    Assert.Throws<ObjectDisposedException>(() => proxy.HasProperty("Array"));
                    proxy.Dispose();
                }
                GC.KeepAlive(proxy);
            }
        }

        [Fact]
        public void DotnetInstance()
        {
            JSHost.DotnetInstance.SetProperty("testBool", true);
            Assert.Equal("boolean", JSHost.DotnetInstance.GetTypeOfProperty("testBool"));

            JSHost.DotnetInstance.SetProperty("testInt", 42);
            Assert.Equal("number", JSHost.DotnetInstance.GetTypeOfProperty("testInt"));
            Assert.Equal(42, JSHost.DotnetInstance.GetPropertyAsInt32("testInt"));

            JSHost.DotnetInstance.SetProperty("testDouble", 3.14);
            Assert.Equal("number", JSHost.DotnetInstance.GetTypeOfProperty("testDouble"));
            Assert.Equal(3.14, JSHost.DotnetInstance.GetPropertyAsDouble("testDouble"));

            JSHost.DotnetInstance.SetProperty("testString", "Yoda");
            Assert.Equal("string", JSHost.DotnetInstance.GetTypeOfProperty("testString"));
            Assert.Equal("Yoda", JSHost.DotnetInstance.GetPropertyAsString("testString"));
        }

        [Fact]
        public async Task RejectString()
        {
            var ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.Reject("noodles"));
            Assert.Contains("noodles", ex.Message);
        }

        [Fact]
        public async Task RejectException()
        {
            var expected = new Exception("noodles");
            var actual = await Assert.ThrowsAsync<Exception>(() => JavaScriptTestHelper.Reject(expected));
            Assert.Equal(expected, actual);
        }

        [Fact]
        public async Task RejectNull()
        {
            var ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.Reject(null));
        }

        // JS can throw, or reject a Promise with, a value that is not an Error. The text is what the value stringifies to.
        // C# gets a JSException for an Error that wraps the value, so the message is "Error: " followed by the text.
        public static IEnumerable<object[]> ThrownValueCases => new[]
        {
            new object[] { "null", "null" },
            new object[] { "undefined", "undefined" },
            new object[] { "zero", "0" },
            new object[] { "false", "false" },
            new object[] { "number", "42" },
            new object[] { "true", "true" },
            new object[] { "bigint", "1" },
            new object[] { "zero-bigint", "0" },
            new object[] { "symbol", "Symbol(thrown)" },
            new object[] { "nan", "NaN" },
            new object[] { "empty-string", "" },
            new object[] { "empty-array", "" },
            new object[] { "string", "boom" },
            new object[] { "object", "[object Object]" },
            new object[] { "function", "thrownFunction" },
            new object[] { "error", "thrown" },
            // String() cannot read these: the text comes from Object.prototype.toString, or from the fallback when that throws too
            new object[] { "no-prototype", "[object Object]" },
            new object[] { "throwing-tostring", "[object Object]" },
            new object[] { "revoked-proxy", "object failed to convert to string" },
        };

        public static IEnumerable<object[]> ThrownValueKinds
        {
            get
            {
                foreach (object[] thrownCase in ThrownValueCases)
                {
                    yield return new object[] { thrownCase[0] };
                }
            }
        }

        private static void AssertThrownMessage(string text, string message)
        {
            // an empty text leaves just the name of the Error
            Assert.StartsWith(text.Length == 0 ? "Error" : "Error: ", message);
            Assert.Contains(text, message);
        }

        [Theory]
        [MemberData(nameof(ThrownValueCases))]
        public void ThrowNonError(string kind, string text)
        {
            var ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.ThrowValue(kind));
            AssertThrownMessage(text, ex.Message);
            // reads the stack of the JS value behind the exception, which used to throw for 0, false, NaN and ""
            _ = ex.StackTrace;
        }

        [Theory]
        [MemberData(nameof(ThrownValueCases))]
        public async Task RejectNonError(string kind, string text)
        {
            var ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.RejectValue(kind));
            AssertThrownMessage(text, ex.Message);
            _ = ex.StackTrace;
        }

        [Theory]
        [MemberData(nameof(ThrownValueCases))]
        public void ThrowNonErrorFromDelegate(string kind, string text)
        {
            Func<int> thrower = JavaScriptTestHelper.ThrowingFunction(kind);
            var ex = Assert.Throws<JSException>(() => thrower());
            AssertThrownMessage(text, ex.Message);
        }

        // C# creates the Task before the call, so a throw before JS returns a promise must fault the call, not leave a Task pending
        [Theory]
        [InlineData("null", "null")]
        [InlineData("undefined", "undefined")]
        [InlineData("zero", "0")]
        [InlineData("number", "42")]
        [InlineData("string", "boom")]
        public async Task ThrowNonErrorBeforePromise(string kind, string text)
        {
            var ex = await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.ThrowValueBeforePromise(kind));
            AssertThrownMessage(text, ex.Message);
        }

        // rethrown by C# into JS, an Error comes back as itself and any other value as an Error that has it as its cause
        [Theory]
        [MemberData(nameof(ThrownValueKinds))]
        public void ThrownValueRoundTrip(string kind)
        {
            var ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.ThrowValue(kind));
            Assert.True(JavaScriptTestHelper.IsThrownValue(kind, ex));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBrowserDomSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CrossRealmErrorRoundTrip(bool reject)
        {
            using JSObject frame = JavaScriptTestHelper.CreateErrorFrame();
            try
            {
                using JSObject error = frame.GetPropertyAsJSObject("testError")!;
                await AssertErrorRoundTrip(error, reject, "TypeError: cross-realm error");
            }
            finally
            {
                JavaScriptTestHelper.RemoveErrorFrame(frame);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ErrorWithCustomPrototypeRoundTrip(bool reject)
        {
            using JSObject error = JavaScriptTestHelper.CreateErrorWithCustomPrototype();
            await AssertErrorRoundTrip(error, reject, "TypeError: branded error");
        }

        private static async Task AssertErrorRoundTrip(JSObject error, bool reject, string expectedMessage)
        {
            JSException ex = reject
                ? await Assert.ThrowsAsync<JSException>(() => JavaScriptTestHelper.Reject(error))
                : Assert.Throws<JSException>(() => JavaScriptTestHelper.ThrowJSObject(error));

            Assert.Equal(expectedMessage, ex.Message);
            Assert.True(JavaScriptTestHelper.IsSameError(error, ex));
        }

        // a falsy result is a result, not a rejection
        [Theory]
        [InlineData("zero", 0.0)]
        [InlineData("false", false)]
        [InlineData("empty-string", "")]
        [InlineData("null", null)]
        public async Task ResolveFalsyValue(string kind, object? expected)
        {
            Assert.Equal(expected, await JavaScriptTestHelper.ResolveValue(kind));
        }

        // only a throw or a rejection is wrapped in an Error: a null result stays null
        [Theory]
        [InlineData("null")]
        [InlineData("undefined")]
        public async Task ResolveNullException(string kind)
        {
            Assert.Null(await JavaScriptTestHelper.ResolveValueAsException(kind));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void OptimizedPaths()
        {
            JavaScriptTestHelper.optimizedReached = 0;
            JavaScriptTestHelper.invoke0V();
            Assert.Equal(1, JavaScriptTestHelper.optimizedReached);
            JavaScriptTestHelper.invoke1V(42);
            Assert.Equal(43, JavaScriptTestHelper.optimizedReached);
            Assert.Equal(124, JavaScriptTestHelper.invoke1R(123));
            Assert.Equal(43 + 123, JavaScriptTestHelper.optimizedReached);
            Assert.Equal(32, JavaScriptTestHelper.invoke2R(15, 16));
            Assert.Equal(43 + 123 + 31, JavaScriptTestHelper.optimizedReached);
        }

        #region Assertion Errors
        [Fact]
        public void BadCast()
        {
            JSException ex;
            JSHost.DotnetInstance.SetProperty("testBool", true);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsInt32("testBool"));
            Assert.Contains("Value is not an integer", ex.Message);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsDouble("testBool"));
            Assert.Contains("Value is not a Number", ex.Message);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsString("testBool"));
            Assert.Contains("Value is not a String", ex.Message);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsJSObject("testBool"));
            Assert.Contains("JSObject proxy of boolean is not supported", ex.Message);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsByteArray("testBool"));
            Assert.Contains("Value is not an Array or Uint8Array", ex.Message);
            JSHost.DotnetInstance.SetProperty("testInt", 42);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsBoolean("testInt"));
            Assert.Contains("Value is not a Boolean", ex.Message);
        }

        [Fact]
        public void OutOfRange()
        {
            JSException ex;
            JSHost.DotnetInstance.SetProperty("testDouble", 9007199254740991L);
            ex = Assert.Throws<JSException>(() => JSHost.DotnetInstance.GetPropertyAsInt32("testDouble"));
            Assert.Contains("Overflow: value 9007199254740991 is out of -2147483648 2147483647 range", ex.Message);
        }

        [Fact]
        public async Task TaskOfShortOutOfRange_ThrowsAssertionInTaskContinuation()
        {
            Task<short> res = JavaScriptTestHelper.ReturnResolvedPromiseWithIntMaxValue_AsShortToBeOutOfRange();
            JSException ex = await Assert.ThrowsAsync<JSException>(() => res);
            Assert.Equal("Error: Assert failed: Overflow: value 2147483647 is out of -32768 32767 range", ex.Message);
        }

        [Fact]
        public async Task TaskOfByteOutOfRange_ThrowsAssertionInTaskContinuation()
        {
            Task<byte> res = JavaScriptTestHelper.ReturnResolvedPromiseWithIntMaxValue_AsByteToBeOutOfRange();
            JSException ex = await Assert.ThrowsAsync<JSException>(() => res);
            Assert.Equal("Error: Assert failed: Overflow: value 2147483647 is out of 0 255 range", ex.Message);
        }

        [Fact]
        public async Task TaskOfDateTimeOutOfRange_ThrowsAssertionInTaskContinuation()
        {
            Task<DateTime> res = JavaScriptTestHelper.ReturnResolvedPromiseWithDateMaxValue();
            JSException ex = await Assert.ThrowsAsync<JSException>(() => res);
            Assert.Equal("Error: Assert failed: Overflow: value +275760-09-13T00:00:00.000Z is out of 0001-01-01T00:00:00.000Z 9999-12-31T23:59:59.999Z range", ex.Message);
        }

        [Fact]
        public async Task DateTimeMaxValueBoundaryCondition()
        {
            DateTime t = JavaScriptTestHelper.ReturnDateTimeWithOffset(DateTime.MaxValue, 0);
            Assert.Equal(DateTime.MaxValue.AddTicks(-9_999), t); // Microseconds are lost during marshalling
            JSException ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.ReturnDateTimeWithOffset(DateTime.MaxValue, 1));
            Assert.Equal("Error: Assert failed: Overflow: value +010000-01-01T00:00:00.000Z is out of 0001-01-01T00:00:00.000Z 9999-12-31T23:59:59.999Z range", ex.Message);
        }

        [Fact]
        public async Task DateTimeMinValueBoundaryCondition()
        {
            DateTime t = JavaScriptTestHelper.ReturnDateTimeWithOffset(DateTime.MinValue, 0);
            Assert.Equal(DateTime.MinValue, t);
            JSException ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.ReturnDateTimeWithOffset(DateTime.MinValue, -1));
            Assert.Equal("Error: Assert failed: Overflow: value 0000-12-31T23:59:59.999Z is out of 0001-01-01T00:00:00.000Z 9999-12-31T23:59:59.999Z range", ex.Message);
        }

        [Fact]
        public async Task Int32ArrayWithOutOfRangeValues()
        {
            int[] arr = JavaScriptTestHelper.getInt32ArrayWithOutOfRangeValues();
            Assert.Equal(0, arr[0]);
            Assert.Equal(1, arr[1]);
            Assert.Equal(-2147483648, arr[2]);
            Assert.Equal(-1147483648, arr[3]);
            Assert.Equal(-1, arr[4]);
            Assert.Equal(0, arr[5]);
            // Currently, values > int32.MaxValue are wrapped around when marshaled from JS to C#.
            // TODO: Instead throw OverflowException when out of range value is encountered.
        }

        #endregion

        #region Get/Set Property

        [Fact]
        public void JSObjectGetSet()
        {
            Func<double, JSObject> createObject = Utils.CreateFunctionDoubleJSObject("a", @"
                var x = {a, x:42 };
                return x;
                ");
            JSObject obj = createObject(1);
            Assert.NotNull(obj);
            double? a = obj.GetPropertyAsDouble("a");
            Assert.Equal(1, a);

            double? x = obj.GetPropertyAsDouble("x");
            Assert.Equal(42, x);

            int? xi = obj.GetPropertyAsInt32("x");
            Assert.Equal(42, xi);

            /*
            obj.GetProperty("x", out string? xs);
            Assert.Equal("42", xs);
            */

            obj.SetProperty("b", 3);
            double? b = obj.GetPropertyAsDouble("b");
            Assert.Equal(3, b);

            obj.SetProperty("c", "test");
            string? c = obj.GetPropertyAsString("c");
            Assert.Equal("test", c);

            obj.SetProperty("c", (string)null);
            string? d = obj.GetPropertyAsString("c");
            Assert.Null(d);
        }

        #endregion

        #region CreateFunction

        [Fact]
        public void CreateFunctionDouble()
        {
            Func<double, double, double> doublePlus = Utils.CreateFunctionDoubleDoubleDouble("a", "b", "return a+b");
            Assert.Equal(3, doublePlus(1, 2));
            Assert.Equal(Math.PI * 2, doublePlus(Math.PI, Math.PI));
        }

        [Fact]
        public void CreateFunctionDoubleThrow()
        {
            Func<double, double, double> doubleThrows = Utils.CreateFunctionDoubleDoubleDouble("a", "b", "throw Error('test '+a+' '+b);");
            var ex = Assert.Throws<JSException>(() => doubleThrows(1, 2));
            Assert.Equal("Error: test 1 2", ex.Message);

            if (!PlatformDetection.IsMultithreadingSupported)
            {
                Assert.Contains("createFunction", ex.StackTrace);
            }
            else
            {
                Assert.Contains("omitted JavaScript stack trace", ex.StackTrace);
            }
        }

        [Fact]
        public void CreateFunctionString()
        {
            Func<string, string, string> stringPlus = Utils.CreateFunctionStringStringString("a", "b", "return a+b");
            Assert.Equal("hello world", stringPlus("hello ", "world"));
            Assert.Equal("hellonull", stringPlus("hello", null));
        }

        [Fact]
        public void CreateFunctionInternal()
        {
            Func<bool> internals = Utils.CreateFunctionBool("return INTERNAL.getGlobalThis() === globalThis;");
            Assert.True(internals());
        }

        #endregion

        #region Arrays

        [Theory]
        [MemberData(nameof(MarshalByteArrayCases))]
        public void JsImportByteArray(byte[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_ByteArray(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_ByteArray(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalIntArrayCases))]
        public void JsImportIntArray(int[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_Int32Array(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_Int32Array(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalDoubleArrayCases))]
        public void JsImportDoubleArray(double[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_DoubleArray(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_DoubleArray(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalDoubleArrayCases))]
        public void JsImportDoubleArray_NoAttributes(double[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_DoubleArray_NoAttributes(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_DoubleArray_NoAttributes(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalSingleArrayCases))]
        public void JsImportSingleArray(float[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_SingleArray(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_SingleArray(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalSingleArrayCases))]
        public void JsImportSingleArray_NoAttributes(float[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_SingleArray_NoAttributes(expected);
            Assert.Equal(expected, actual);
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_SingleArray_NoAttributes(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalStringArrayCases))]
        public void JsImportStringArray(string[]? expected)
        {
            var actual = JavaScriptTestHelper.echo1_StringArray(expected);
            Assert.Equal(expected, actual);

            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_StringArray(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalObjectArrayCases))]
        public void JsImportObjectArray(object[]? expected)
        {
            if (expected?.Length == 1 && expected[0] is string s && s == "JSData")
            {
                expected = new object[] { new object[] { JavaScriptTestHelper.createData("test"), JavaScriptTestHelper.createException("test") } };
            }
            var actual = JavaScriptTestHelper.echo1_ObjectArray(expected);
            Assert.Equal(expected, actual);

            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_ObjectArray(expected, i);
                    Assert.Equal(expected[i], actualI);
                }
        }

        [Theory]
        [MemberData(nameof(MarshalObjectArrayCasesToDouble))]
        public void JsImportObjectArrayToDouble(object[]? expected)
        {
            if (expected != null) for (int i = 0; i < expected.Length; i++)
                {
                    var actualI = JavaScriptTestHelper.store_ObjectArray(expected, i);
                    if (expected[i].GetType() == typeof(char))
                    {
                        Assert.Equal((double)(int)(char)expected[i], actualI);
                    }
                    else
                    {
                        Assert.Equal(Convert.ToDouble(expected[i]), actualI);
                    }
                }
        }

        [Theory]
        [MemberData(nameof(MarshalObjectArrayCasesThrow))]
        public void JsImportObjectArrayThrows(object[]? expected)
        {
            Assert.Throws<NotSupportedException>(() => JavaScriptTestHelper.echo1_ObjectArray(expected));
        }

        [Fact]
        public async Task JsImportObjectArrayTask()
        {
            object[] expected = new object[] { Task.CompletedTask };
            var actual = JavaScriptTestHelper.echo1_ObjectArray(expected);
            Assert.True(typeof(Task).IsAssignableFrom(actual[0].GetType()));
            await Task.Delay(100);
            await Task.Yield();
            var actual0 = actual[0] as Task;
            Assert.True(actual0.IsCompleted);
            Assert.True(actual0.IsCompletedSuccessfully);
            var actualT = JavaScriptTestHelper.store_ObjectArray(expected, 0);
            await Task.Delay(100);
            await Task.Yield();
            var actualT0 = actualT as Task;
            Assert.True(actualT0.IsCompletedSuccessfully);
        }

        [Fact]
        public async Task JsImportObjectArrayTaskObject()
        {
            object[] expected = new object[] { Task.FromResult((object)42) };
            var actual = JavaScriptTestHelper.echo1_ObjectArray(expected);
            var actual0 = Assert.IsType<Task<object>>(actual[0]);
            await Task.Delay(100);
            await Task.Yield();
            Assert.True(actual0.IsCompleted);
            Assert.True(actual0.IsCompletedSuccessfully);
            Assert.Equal(42.0d, actual0.Result);
        }

        [Fact]
        public async Task JsImportObjectArrayTaskObjectFail()
        {
            var exex = new Exception("test");
            object[] expected = new object[] { Task.FromException(exex) };
            var actual = JavaScriptTestHelper.echo1_ObjectArray(expected);
            var actual0 = Assert.IsType<Task<object>>(actual[0]);
            await Task.Delay(100);
            await Task.Yield();
            Assert.True(actual0.IsCompleted);
            Assert.True(actual0.IsFaulted);
            var actualEx = await Assert.ThrowsAsync<Exception>(async () => await actual0);
            Assert.Same(exex, actualEx);
        }

        [Fact]
        public async Task JsImportObjectArrayPendingTaskObjectWithArrayResult()
        {
            // C# completes the Task after JS got it, so JS learns the result's element type from the result's own slot
            var tcs = new TaskCompletionSource<object>();
            var actual = JavaScriptTestHelper.echo1_ObjectArray(new object[] { tcs.Task });
            var actual0 = Assert.IsType<Task<object>>(actual[0]);
            Assert.False(actual0.IsCompleted);
            tcs.SetResult(new int[] { 1, 2 });
            Assert.Equal(new int[] { 1, 2 }, Assert.IsType<int[]>(await actual0));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task JsImportObjectArrayTaskObjectWithNullResult(bool completed)
        {
            // a Task<object> that JS doesn't know the result type of: null goes through the dynamic converter, both ways
            var tcs = new TaskCompletionSource<object?>();
            if (completed)
            {
                tcs.SetResult(null);
            }
            var actual = JavaScriptTestHelper.echo1_ObjectArray(new object[] { tcs.Task });
            var actual0 = Assert.IsType<Task<object>>(actual[0]);
            tcs.TrySetResult(null);
            Assert.Null(await actual0);
        }

        [Fact]
        public void JsImportJSObjectArrayWithNullElement()
        {
            JSObject data = JavaScriptTestHelper.createData("test");
            JSObject[] expected = new JSObject[] { null!, data };
            var actual = JavaScriptTestHelper.echo1_JSObjectArray(expected);
            Assert.NotNull(actual);
            Assert.Equal(2, actual.Length);
            Assert.Null(actual[0]);
            Assert.Same(data, actual[1]);
            Assert.Null(JavaScriptTestHelper.store_JSObjectArray(expected, 0));
        }

        [Fact]
        public void JsImportObjectArrayOfArraysWithNullElements()
        {
            // the inner arrays have no type in the signature, so their elements go through the dynamic array converters
            object[] expected = new object[] { new object[] { null!, "a" }, new string[] { null!, "b" } };
            var actual = JavaScriptTestHelper.echo1_ObjectArray(expected);
            Assert.NotNull(actual);
            Assert.Equal(new object[] { null!, "a" }, Assert.IsType<object[]>(actual[0]));
            Assert.Equal(new object[] { null!, "b" }, Assert.IsType<object[]>(actual[1]));
        }

        #endregion

        #region Views

        [Fact]
        public void JsImportSpanByteLength()
        {
            Span<byte> bytes = stackalloc byte[3];
            Span<int> integers = stackalloc int[3];
            Span<float> singles = stackalloc float[3];
            Span<double> doubles = stackalloc double[3];

            Assert.Equal(3, JavaScriptTestHelper.GetMemoryViewByteLength(bytes));
            Assert.Equal(12, JavaScriptTestHelper.GetMemoryViewByteLength(integers));
            Assert.Equal(12, JavaScriptTestHelper.GetMemoryViewByteLength(singles));
            Assert.Equal(24, JavaScriptTestHelper.GetMemoryViewByteLength(doubles));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(3, 12)]
        public void JsImportArraySegmentOfSingleByteLength(int count, int expectedByteLength)
        {
            ArraySegment<float> segment = new ArraySegment<float>(new float[5], 1, count);

            Assert.Equal(expectedByteLength, JavaScriptTestHelper.GetMemoryViewByteLength(segment));
        }

        [Fact]
        public void JsImportSpanOfByte()
        {
            var expectedBytes = stackalloc byte[] { 1, 2, 42, 0, 127, 255 };
            // SAFETY: To be audited
            unsafe
            {
                Span<byte> expected = new Span<byte>(expectedBytes, 6);
                Assert.True(Unsafe.AsPointer(ref expected.GetPinnableReference()) == expectedBytes);
                Span<byte> actual = JavaScriptTestHelper.echo1_SpanOfByte(expected, false);
                Assert.Equal(expected.Length, actual.Length);
                Assert.NotEqual(expected[0], expected[1]);
                Assert.Equal(expected.GetPinnableReference(), actual.GetPinnableReference());
                Assert.True(actual.SequenceCompareTo(expected) == 0);
                Assert.Equal(expected.ToArray(), actual.ToArray());
                actual = JavaScriptTestHelper.echo1_SpanOfByte(expected, true);
                Assert.Equal(expected[0], expected[1]);
                Assert.Equal(actual[0], actual[1]);
            }
        }

        [Fact]
        public void JsImportSpanOfInt32()
        {
            var expectedBytes = stackalloc int[] { 0, 1, -2, 42, int.MaxValue, int.MinValue };
            // SAFETY: To be audited
            unsafe
            {
                Span<int> expected = new Span<int>(expectedBytes, 6);
                Assert.True(Unsafe.AsPointer(ref expected.GetPinnableReference()) == expectedBytes);
                Span<int> actual = JavaScriptTestHelper.echo1_SpanOfInt32(expected, false);
                Assert.Equal(expected.Length, actual.Length);
                Assert.NotEqual(expected[0], expected[1]);
                Assert.Equal(expected.GetPinnableReference(), actual.GetPinnableReference());
                Assert.True(actual.SequenceCompareTo(expected) == 0);
                Assert.Equal(expected.ToArray(), actual.ToArray());
                actual = JavaScriptTestHelper.echo1_SpanOfInt32(expected, true);
                Assert.Equal(expected[0], expected[1]);
                Assert.Equal(actual[0], actual[1]);
            }
        }

        [Fact]
        public void JsImportSpanOfDouble()
        {
            var expectedBytes = stackalloc double[] { 0, 1, -1, double.Pi, 42, double.MaxValue, double.MinValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
            // SAFETY: To be audited
            unsafe
            {
                Span<double> expected = new Span<double>(expectedBytes, 10);
                Assert.True(Unsafe.AsPointer(ref expected.GetPinnableReference()) == expectedBytes);
                Span<double> actual = JavaScriptTestHelper.echo1_SpanOfDouble(expected, false);
                Assert.Equal(expected.Length, actual.Length);
                Assert.NotEqual(expected[0], expected[1]);
                Assert.Equal(expected.GetPinnableReference(), actual.GetPinnableReference());
                Assert.True(actual.SequenceCompareTo(expected) == 0);
                Assert.Equal(expected.ToArray(), actual.ToArray());
                actual = JavaScriptTestHelper.echo1_SpanOfDouble(expected, true);
                Assert.Equal(expected[0], expected[1]);
                Assert.Equal(actual[0], actual[1]);
            }
        }

        [Fact]
        public void JsImportSpanOfSingle()
        {
            var expectedFloats = stackalloc float[] { 0, 1, -1, float.Pi, 42, float.MaxValue, float.MinValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            // SAFETY: To be audited
            unsafe
            {
                Span<float> expected = new Span<float>(expectedFloats, 10);
                Assert.True(Unsafe.AsPointer(ref expected.GetPinnableReference()) == expectedFloats);
                Span<float> actual = JavaScriptTestHelper.echo1_SpanOfSingle(expected, false);
                Assert.Equal(expected.Length, actual.Length);
                Assert.NotEqual(expected[0], expected[1]);
                Assert.Equal(expected.GetPinnableReference(), actual.GetPinnableReference());
                Assert.True(actual.SequenceCompareTo(expected) == 0);
                Assert.Equal(expected.ToArray(), actual.ToArray());
                actual = JavaScriptTestHelper.echo1_SpanOfSingle(expected, true);
                Assert.Equal(expected[0], expected[1]);
                Assert.Equal(actual[0], actual[1]);
            }
        }

        [Fact]
        public void JsImportArraySegmentOfByte()
        {
            var expectedBytes = new byte[] { 88, 1, 2, 42, 0, 127, 255 };
            ArraySegment<byte> expected = new ArraySegment<byte>(expectedBytes, 1, 6);
            ArraySegment<byte> actual = JavaScriptTestHelper.echo1_ArraySegmentOfByte(expected, false);
            Assert.Equal(expected.Count, actual.Count);
            Assert.NotEqual(expected[0], expected[1]);
            Assert.Equal(expected.Array, actual.Array);
            actual = JavaScriptTestHelper.echo1_ArraySegmentOfByte(expected, true);
            Assert.Equal(expected[0], expected[1]);
            Assert.Equal(actual[0], actual[1]);
        }

        [Fact]
        public void JsImportArraySegmentOfInt32()
        {
            var expectedInts = new int[] { 88, 0, 1, -2, 42, int.MaxValue, int.MinValue };
            ArraySegment<int> expected = new ArraySegment<int>(expectedInts, 1, 6);
            ArraySegment<int> actual = JavaScriptTestHelper.echo1_ArraySegmentOfInt32(expected, false);
            Assert.Equal(expected.Count, actual.Count);
            Assert.NotEqual(expected[0], expected[1]);
            Assert.Equal(expected.Array, actual.Array);
            actual = JavaScriptTestHelper.echo1_ArraySegmentOfInt32(expected, true);
            Assert.Equal(expected[0], expected[1]);
            Assert.Equal(actual[0], actual[1]);
        }

        [Fact]
        public void JsImportArraySegmentsOfSameArrayAreDisposedIndependently()
        {
            int[] array = [1, 2, 3];
            Assert.True(JavaScriptTestHelper.DisposeArraySegmentsIndependently(
                new ArraySegment<int>(array, 0, 2),
                new ArraySegment<int>(array, 1, 2)));
        }

        [Fact]
        public void JsImportArraySegmentOfDouble()
        {
            var expectedDoubles = new double[] { 88.88, 0, 1, -1, double.Pi, 42, double.MaxValue, double.MinValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
            ArraySegment<double> expected = new ArraySegment<double>(expectedDoubles, 1, 10);
            ArraySegment<double> actual = JavaScriptTestHelper.echo1_ArraySegmentOfDouble(expected, false);
            Assert.Equal(expected.Count, actual.Count);
            Assert.NotEqual(expected[0], expected[1]);
            Assert.Equal(expected.Array, actual.Array);
            actual = JavaScriptTestHelper.echo1_ArraySegmentOfDouble(expected, true);
            Assert.Equal(expected[0], expected[1]);
            Assert.Equal(actual[0], actual[1]);
        }

        [Fact]
        public void JsImportArraySegmentOfSingle()
        {
            var expectedFloats = new float[] { 88.88F, 0, 1, -1, float.Pi, 42, float.MaxValue, float.MinValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            ArraySegment<float> expected = new ArraySegment<float>(expectedFloats, 1, 10);
            ArraySegment<float> actual = JavaScriptTestHelper.echo1_ArraySegmentOfSingle(expected, false);
            Assert.Equal(expected.Count, actual.Count);
            Assert.NotEqual(expected[0], expected[1]);
            Assert.Equal(expected.Array, actual.Array);
            actual = JavaScriptTestHelper.echo1_ArraySegmentOfSingle(expected, true);
            Assert.Equal(expected[0], expected[1]);
            Assert.Equal(actual[0], actual[1]);
        }

        #endregion

        #region Default ArraySegment

        const string LiveEmptyViewDescription = "false:0:0:true:true";

        [Theory]
        [InlineData("Byte")]
        [InlineData("Int32")]
        [InlineData("Double")]
        [InlineData("Single")]
        public void JsImportDefaultArraySegmentIsLiveEmptyView(string elementType)
        {
            string actual = elementType switch
            {
                "Byte" => JavaScriptTestHelper.describeSegment_ArraySegmentOfByte(default),
                "Int32" => JavaScriptTestHelper.describeSegment_ArraySegmentOfInt32(default),
                "Double" => JavaScriptTestHelper.describeSegment_ArraySegmentOfDouble(default),
                "Single" => JavaScriptTestHelper.describeSegment_ArraySegmentOfSingle(default),
                _ => throw new ArgumentException(elementType),
            };
            Assert.Equal(LiveEmptyViewDescription, actual);
        }

        [Theory]
        [InlineData("Byte")]
        [InlineData("Int32")]
        [InlineData("Double")]
        [InlineData("Single")]
        public void JsImportDefaultArraySegmentRoundTripsAsDefault(string elementType)
        {
            static (Array? Array, int Count) Unpack<T>(ArraySegment<T> segment) => (segment.Array, segment.Count);

            (Array? array, int count) = elementType switch
            {
                "Byte" => Unpack(JavaScriptTestHelper.echo1_ArraySegmentOfByte(default, false)),
                "Int32" => Unpack(JavaScriptTestHelper.echo1_ArraySegmentOfInt32(default, false)),
                "Double" => Unpack(JavaScriptTestHelper.echo1_ArraySegmentOfDouble(default, false)),
                "Single" => Unpack(JavaScriptTestHelper.echo1_ArraySegmentOfSingle(default, false)),
                _ => throw new ArgumentException(elementType),
            };
            Assert.Null(array);
            Assert.Equal(0, count);
        }

        [Fact]
        public void JsImportDefaultArraySegmentIgnoresUnsetSlotFields()
        {
            JSFunctionBinding binding = JSFunctionBinding.BindJSFunction("describeSegment", Utils.TestHelperModule,
                [JSMarshalerType.String, JSMarshalerType.ArraySegment(JSMarshalerType.Byte)]);
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            MemoryMarshal.AsBytes(arguments).Fill(0xAB);
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(default(ArraySegment<byte>));
            JSFunctionBinding.InvokeJS(binding, arguments);
            arguments[1].ToManaged(out string? actual);
            Assert.Equal(LiveEmptyViewDescription, actual);
        }

        [Fact]
        public void JsImportEmptyArraySegmentOverArrayKeepsItsArray()
        {
            ArraySegment<byte> expected = new ArraySegment<byte>(new byte[] { 1, 2, 3 }, 1, 0);
            ArraySegment<byte> actual = JavaScriptTestHelper.echo1_ArraySegmentOfByte(expected, false);
            Assert.Same(expected.Array, actual.Array);
            Assert.Equal(0, actual.Count);
            Assert.Equal(LiveEmptyViewDescription, JavaScriptTestHelper.describeSegment_ArraySegmentOfByte(expected));
        }

        #endregion

        #region Boolean

        [Theory]
        [MemberData(nameof(MarshalBooleanCases))]
        public void JsImportBoolean(bool value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Boolean,
                JavaScriptTestHelper.retrieve1_Boolean,
                JavaScriptTestHelper.echo1_Boolean,
                JavaScriptTestHelper.throw1_Boolean,
                JavaScriptTestHelper.identity1_Boolean,
                "boolean");
        }

        #endregion Boolean

        #region Char
        [Theory]
        [MemberData(nameof(MarshalCharCases))]
        public void JsImportChar(char value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Char,
                JavaScriptTestHelper.retrieve1_Char,
                JavaScriptTestHelper.echo1_Char,
                JavaScriptTestHelper.throw1_Char,
                JavaScriptTestHelper.identity1_Char,
                "number");
        }

        #endregion Char

        #region Byte
        [Theory]
        [MemberData(nameof(MarshalByteCases))]
        public void JsImportByte(byte value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Byte,
                JavaScriptTestHelper.retrieve1_Byte,
                JavaScriptTestHelper.echo1_Byte,
                JavaScriptTestHelper.throw1_Byte,
                JavaScriptTestHelper.identity1_Byte,
                "number");
        }

        [Theory]
        [MemberData(nameof(OutOfRangeCases))]
        public void ByteOutOfRange(double value, string message)
        {
            JavaScriptTestHelper.store1_Double(value);
            var ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.retrieve1_Byte());
            Assert.Contains(message, ex.Message);
        }

        #endregion Byte

        #region Int16
        [Theory]
        [MemberData(nameof(MarshalInt16Cases))]
        public void JsImportInt16(short value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Int16,
                JavaScriptTestHelper.retrieve1_Int16,
                JavaScriptTestHelper.echo1_Int16,
                JavaScriptTestHelper.throw1_Int16,
                JavaScriptTestHelper.identity1_Int16,
                "number");
        }

        #endregion Int16

        #region Int32
        [Theory]
        [MemberData(nameof(MarshalInt32Cases))]
        public async Task JsImportInt32DiscardNoWait(int value)
        {
            JavaScriptTestHelper.store1DiscardNoWait_Int32(value);
            await JavaScriptTestHelper.Delay(0);
            Assert.Equal(value, JavaScriptTestHelper.retrieve1_Int32());
        }

        [Theory]
        [MemberData(nameof(MarshalInt32Cases))]
        public void JsImportInt32(int value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Int32,
                JavaScriptTestHelper.retrieve1_Int32,
                JavaScriptTestHelper.echo1_Int32,
                JavaScriptTestHelper.throw1_Int32,
                JavaScriptTestHelper.identity1_Int32,
                "number");
        }

        [Theory]
        [MemberData(nameof(OutOfRangeCases))]
        public void Int32OutOfRange(double value, string message)
        {
            JavaScriptTestHelper.store1_Double(value);
            var ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.retrieve1_Int32());
            Assert.Contains(message, ex.Message);
        }

        #endregion Int32

        #region Int52

        [Theory]
        [MemberData(nameof(MarshalInt52Cases))]
        public void JsImportInt52(long value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Int52,
                JavaScriptTestHelper.retrieve1_Int52,
                JavaScriptTestHelper.echo1_Int52,
                JavaScriptTestHelper.throw1_Int52,
                JavaScriptTestHelper.identity1_Int52,
                "number");
        }

        #endregion Int52

        #region BigInt64
        [Theory]
        [MemberData(nameof(MarshalBigInt64Cases))]
        public void JsImportBigInt64(long value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_BigInt64,
                JavaScriptTestHelper.retrieve1_BigInt64,
                JavaScriptTestHelper.echo1_BigInt64,
                JavaScriptTestHelper.throw1_BigInt64,
                JavaScriptTestHelper.identity1_BigInt64,
                "bigint");
        }

        #endregion BigInt64

        #region Double
        [Theory]
        [MemberData(nameof(MarshalDoubleCases))]
        public void JsImportDouble(double value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Double,
                JavaScriptTestHelper.retrieve1_Double,
                JavaScriptTestHelper.echo1_Double,
                JavaScriptTestHelper.throw1_Double,
                JavaScriptTestHelper.identity1_Double,
                "number");
        }

        #endregion Double

        #region Single
        [Theory]
        [MemberData(nameof(MarshalSingleCases))]
        public void JsImportSingle(float value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Single,
                JavaScriptTestHelper.retrieve1_Single,
                JavaScriptTestHelper.echo1_Single,
                JavaScriptTestHelper.throw1_Single,
                JavaScriptTestHelper.identity1_Single,
                "number");
        }

        #endregion Single

        #region IntPtr
        [Theory]
        [MemberData(nameof(MarshalIntPtrCases))]
        public void JsImportIntPtr(IntPtr value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_IntPtr,
                JavaScriptTestHelper.retrieve1_IntPtr,
                JavaScriptTestHelper.echo1_IntPtr,
                JavaScriptTestHelper.throw1_IntPtr,
                JavaScriptTestHelper.identity1_IntPtr,
                "number");
        }

        #endregion IntPtr

        #region VoidPtr

        [Theory]
        [MemberData(nameof(MarshalIntPtrCases))]
        public void JsImportVoidPtr(IntPtr xvalue)
        {
            void* value = (void*)xvalue;

            void* res;
            // SAFETY: To be audited
            unsafe
            {
                JavaScriptTestHelper.store1_VoidPtr(value);
                res = JavaScriptTestHelper.retrieve1_VoidPtr();
                Assert.True(value == res);
                res = JavaScriptTestHelper.echo1_VoidPtr(value);
            }
            Assert.True(value == res);

            var actualJsType = JavaScriptTestHelper.getType1();
            Assert.Equal("number", actualJsType);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.Is64BitProcess))]
        [InlineData(long.MaxValue)]
        [InlineData(long.MinValue)]
        [InlineData(1L << 53)]
        [InlineData(-(1L << 53))]
        public void JsImportIntPtrBeyondNumberPrecision(long value)
        {
            JSException ex = Assert.Throws<JSException>(() => JavaScriptTestHelper.store1_IntPtr((IntPtr)value));
            Assert.Contains("cannot be represented exactly as a JavaScript number", ex.Message);
        }

        #endregion VoidPtr

        #region Datetime
        [Theory]
        [MemberData(nameof(MarshalDateTimeCases))]
        public void JSImportDateTime(DateTime value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_DateTime,
                JavaScriptTestHelper.retrieve1_DateTime,
                JavaScriptTestHelper.echo1_DateTime,
                JavaScriptTestHelper.throw1_DateTime,
                JavaScriptTestHelper.identity1_DateTime,
                "object", "Date");
        }

        [Fact] // JavaScript Date has millisecond precision, the microseconds are lost during marshalling
        public async Task DateTimeMarshallingLosesMicrosecondComponentPrecisionLoss()
        {
            DateTime now = new DateTime(1995, 4, 1, 10, 43, 6, 94, microsecond: 20);
            DateTime t = JavaScriptTestHelper.ReturnDateTimeWithOffset(now, 0);
            Assert.NotEqual(now, t);
            DateTime nowWithJSPrecision = now.AddMicroseconds(-now.Microsecond);
            Assert.Equal(nowWithJSPrecision, t);
        }
        #endregion Datetime

        #region DateTimeOffset
        [Theory]
        [MemberData(nameof(MarshalDateTimeOffsetCases))]
        public void JSImportDateTimeOffset(DateTimeOffset value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_DateTimeOffset,
                JavaScriptTestHelper.retrieve1_DateTimeOffset,
                JavaScriptTestHelper.echo1_DateTimeOffset,
                JavaScriptTestHelper.throw1_DateTimeOffset,
                JavaScriptTestHelper.identity1_DateTimeOffset,
                "object", "Date");
        }

        #endregion DateTimeOffset

        #region NullableBoolean
        [Theory]
        [MemberData(nameof(MarshalNullableBooleanCases))]
        public void JsImportNullableBoolean(bool? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableBoolean,
                JavaScriptTestHelper.retrieve1_NullableBoolean,
                JavaScriptTestHelper.echo1_NullableBoolean,
                JavaScriptTestHelper.throw1_NullableBoolean,
                JavaScriptTestHelper.identity1_NullableBoolean,
                "boolean");
        }

        #endregion NullableBoolean

        #region NullableInt32
        [Theory]
        [MemberData(nameof(MarshalNullableInt32Cases))]
        public void JsImportNullableInt32(int? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableInt32,
                JavaScriptTestHelper.retrieve1_NullableInt32,
                JavaScriptTestHelper.echo1_NullableInt32,
                JavaScriptTestHelper.throw1_NullableInt32,
                JavaScriptTestHelper.identity1_NullableInt32,
                "number");
        }

        #endregion NullableInt32

        #region NullableBigInt64
        [Theory]
        [MemberData(nameof(MarshalNullableBigInt64Cases))]
        public void JsImportNullableBigInt64(long? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableBigInt64,
                JavaScriptTestHelper.retrieve1_NullableBigInt64,
                JavaScriptTestHelper.echo1_NullableBigInt64,
                JavaScriptTestHelper.throw1_NullableBigInt64,
                JavaScriptTestHelper.identity1_NullableBigInt64,
                "bigint");
        }

        #endregion NullableBigInt64

        #region NullableIntPtr
        [Theory]
        [MemberData(nameof(MarshalNullableIntPtrCases))]
        public void JsImportNullableIntPtr(IntPtr? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableIntPtr,
                JavaScriptTestHelper.retrieve1_NullableIntPtr,
                JavaScriptTestHelper.echo1_NullableIntPtr,
                JavaScriptTestHelper.throw1_NullableIntPtr,
                JavaScriptTestHelper.identity1_NullableIntPtr,
                "number");
        }

        #endregion NullableIntPtr

        #region NullableDouble
        [Theory]
        [MemberData(nameof(MarshalNullableDoubleCases))]
        public void JsImportNullableDouble(double? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableDouble,
                JavaScriptTestHelper.retrieve1_NullableDouble,
                JavaScriptTestHelper.echo1_NullableDouble,
                JavaScriptTestHelper.throw1_NullableDouble,
                JavaScriptTestHelper.identity1_NullableDouble,
                "number");
        }

        #endregion NullableDouble

        #region NullableDateTime
        [Theory]
        [MemberData(nameof(MarshalNullableDateTimeCases))]
        public void JsImportNullableDateTime(DateTime? value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_NullableDateTime,
                JavaScriptTestHelper.retrieve1_NullableDateTime,
                JavaScriptTestHelper.echo1_NullableDateTime,
                JavaScriptTestHelper.throw1_NullableDateTime,
                JavaScriptTestHelper.identity1_NullableDateTime,
                "object");
        }

        #endregion NullableDateTime

        #region String
        [Theory]
        [MemberData(nameof(MarshalStringCases))]
        public void JsImportString(string value)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_String,
                JavaScriptTestHelper.retrieve1_String,
                JavaScriptTestHelper.echo1_String,
                JavaScriptTestHelper.throw1_String,
                JavaScriptTestHelper.identity1_String
                , "string");
        }

        [Fact]
        public void JsImportNative()
        {
            if (JSHost.GlobalThis.HasProperty("window"))
            {
                var actual = JavaScriptTestHelper.NativeFunctionToString();
                Assert.StartsWith("http", actual);
            }
        }

        [Fact]
        public void JsImportInstanceMember()
        {
            var actual = JavaScriptTestHelper.MemberEcho("t-e-s-t");
            Assert.StartsWith("t-e-s-t-w-i-t-h-i-n-s-t-a-n-c-e", actual);
        }

        [Fact]
        public void JsImportReboundInstanceMember()
        {
            var actual = JavaScriptTestHelper.ReboundMemberEcho("t-e-s-t");
            Assert.StartsWith("t-e-s-t-w-i-t-h-i-n-s-t-a-n-c-e", actual);
        }

        #endregion String

        #region Object
        [Theory]
        [MemberData(nameof(MarshalObjectCases))]
        public void JSImportObject(object value, string clazz)
        {
            JsImportTest(value,
                JavaScriptTestHelper.store1_Object,
                JavaScriptTestHelper.retrieve1_Object,
                JavaScriptTestHelper.echo1_Object,
                JavaScriptTestHelper.throw1_Object,
                JavaScriptTestHelper.identity1_Object,
                "object", clazz);
        }

        #endregion Object

        #region Exception
        [Theory]
        [MemberData(nameof(MarshalExceptionCases))]
        public void JSImportException(Exception value, string clazz)
        {
            if (clazz == "JSTestError")
            {
                value = JavaScriptTestHelper.createException("!CreateEx!");
            }

            JsImportTest(value,
                JavaScriptTestHelper.store1_Exception,
                JavaScriptTestHelper.retrieve1_Exception,
                JavaScriptTestHelper.echo1_Exception,
                JavaScriptTestHelper.throw1_Exception,
                JavaScriptTestHelper.identity1_Exception,
                "object", clazz);
        }

        [Fact]
        public void JSImportReturnError()
        {
            var err = JavaScriptTestHelper.returnError() as Exception;
            Assert.NotNull(err);
            Assert.Contains("this-is-error", err.Message);
        }

        #endregion Exception

        #region JSObject
        [Theory]
        [MemberData(nameof(MarshalIJSObjectCases))]
        public void JSImportIJSObject(JSObject value, string clazz)
        {
            if (clazz == "JSData")
            {
                value = JavaScriptTestHelper.createData("!CreateJS!");
            }

            JsImportTest(value,
                JavaScriptTestHelper.store1_JSObject,
                JavaScriptTestHelper.retrieve1_JSObject,
                JavaScriptTestHelper.echo1_JSObject,
                JavaScriptTestHelper.throw1_JSObject,
                JavaScriptTestHelper.identity1_JSObject,
                "object", clazz);
        }

        #endregion JSObject

        #region ProxyOfProxy
        [Fact]
        public void ProxyOfProxyThrows()
        {
            // proxy of proxy should throw
            JavaScriptTestHelper.store1_Object(new object());
            Assert.Throws<JSException>(() => JavaScriptTestHelper.retrieve1_JSObject());
        }


        [Fact]
        public void ProxyOfIntThrows()
        {
            // JSObject proxy of int should throw
            JavaScriptTestHelper.store1_Int32(13);
            Assert.Throws<JSException>(() => JavaScriptTestHelper.retrieve1_JSObject());
        }
        #endregion

        #region Task

        [Fact]
        public async Task JsImportSleep()
        {
            await JavaScriptTestHelper.sleep(100);
        }

        // C# never reads the result of a Task without a result, so whatever its promise resolves to must not be marshaled.
        [Theory]
        [InlineData("null")]
        [InlineData("string")]
        [InlineData("object")]
        [InlineData("bigint")]
        [InlineData("int16array")]
        public async Task JsImportTaskWithoutResultIgnoresResolvedValue(string kind)
        {
            await JavaScriptTestHelper.ResolveVoidTaskWith(kind);
        }

        // C# completes a Task without a result with Void, which JS resolves to undefined: bound, and through object
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task JsImportTaskWithoutResultResolvesToUndefined(bool completed)
        {
            var tcs = new TaskCompletionSource();
            if (completed)
            {
                tcs.SetResult();
            }
            Task<string> bound = JavaScriptTestHelper.describeTaskResult(tcs.Task);
            Task<string> dynamic = JavaScriptTestHelper.describeFirstTaskResult(new object[] { tcs.Task });
            tcs.TrySetResult();
            Assert.Equal("undefined", await bound);
            Assert.Equal("undefined", await dynamic);
        }

        // the manual API can also say that the result of the Task is void
        [Fact]
        public async Task JsImportTaskOfVoidResultIgnoresResolvedValue()
        {
            await ResolveTaskOfVoidResultWith("bigint");
        }

        private static Task ResolveTaskOfVoidResultWith(string kind)
        {
            JSFunctionBinding binding = JSFunctionBinding.BindJSFunction("resolvePromiseWith", Utils.TestHelperModule,
                [JSMarshalerType.Task(JSMarshalerType.Void), JSMarshalerType.String]);
            Span<JSMarshalerArgument> arguments = stackalloc JSMarshalerArgument[3];
            arguments[0].Initialize();
            arguments[1].Initialize();
            arguments[2].ToJS(kind);
            JSFunctionBinding.InvokeJS(binding, arguments);
            arguments[1].ToManaged(out Task? task);
            return task!;
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))] // slow
        public async Task JsImportTaskTypes()
        {
            for (int i = 0; i < 100; i++)
            {
                object a = new object();
                Exception e = new Exception();
                JSObject j = JSHost.GlobalThis;
                Assert.Equal("test", await JavaScriptTestHelper.echopromise_String("test"));
                Assert.Same(a, await JavaScriptTestHelper.echopromise_Object(a));
                Assert.Same(e, await JavaScriptTestHelper.echopromise_Exception(e));
                Assert.Same(j, await JavaScriptTestHelper.echopromise_JSObject(j));
                GC.Collect();
                await Task.Delay(10);
            }
        }

        [Fact]
        public async Task JsImportThenVoid()
        {
            TaskCompletionSource tcs = new TaskCompletionSource();
            JavaScriptTestHelper.thenvoid(tcs.Task);
            GC.Collect();
            tcs.SetResult();

            GC.Collect();

            await Task.Yield();
        }

        [Fact]
        [OuterLoop]
        public async Task JsImportForeverMany()
        {
            for (int i = 0; i < 1000; i++)
            {
                if (i % 100 == 0)
                {
                    GC.Collect();
                    await Task.Yield();
                }
                var forever = JavaScriptTestHelper.forever();
                Assert.False(forever.IsCompleted);
            }
        }

        [Fact]
        public async Task JsImportVoidTaskPending()
        {
            GC.Collect();
            var pending = Task.Delay(1000);
            var res = JavaScriptTestHelper.await2(pending);
            GC.Collect();
            Assert.False(res.IsCompleted);
            await Task.Yield();
            GC.Collect();
            await res;
            GC.Collect();
            Assert.True(res.IsCompleted);
            GC.Collect();
        }

        [Fact]
        public async Task JsImportVoidTaskComplete()
        {
            GC.Collect();
            var resComplete = JavaScriptTestHelper.await2(Task.CompletedTask);
            GC.Collect();
            await Task.Delay(100);
            GC.Collect();
            await Task.Yield();
            GC.Collect();
            Assert.True(resComplete.IsCompleted);
            GC.Collect();
            await resComplete;
            GC.Collect();
        }

        [Fact]
        public async Task JsImportSleep2()
        {
            int ms = await JavaScriptTestHelper.sleep_Int(100);
            Assert.Equal(100, ms);
        }


        [Fact]
        public async Task JsImportTaskEchoComplete()
        {
            var task = JavaScriptTestHelper.echo1_Task(Task.CompletedTask);
            Assert.NotEqual(Task.CompletedTask, task);
            // yield to main loop, because "the respective handler function will be called asynchronously"
            // https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/Promise/then#return_value
            await Task.Delay(100);
            Assert.True(task.IsCompleted);
        }

        [Fact]
        public async Task JsImportTaskEchoPendingResult()
        {
            TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
            var task = JavaScriptTestHelper.echo1_Task(tcs.Task);
            Assert.NotEqual(tcs.Task, task);
            Assert.False(task.IsCompleted);

            tcs.SetResult("test");
            // yield to main loop, because "the respective handler function will be called asynchronously"
            await Task.Delay(100);
            Assert.True(task.IsCompleted);
            Assert.Equal(typeof(Task), task.GetType());
        }

        [Fact]
        public async Task JsImportTaskEchoPendingException()
        {
            TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
            var task = JavaScriptTestHelper.echo1_Task(tcs.Task);
            Assert.NotEqual(tcs.Task, task);
            Assert.False(task.IsCompleted);

            tcs.SetException(new Exception("Test"));
            // yield to main loop, because "the respective handler function will be called asynchronously"
            await Task.Delay(100);
            Assert.True(task.IsFaulted);
            await Assert.ThrowsAsync<Exception>(async () => await task);
        }

        [Theory]
        [MemberData(nameof(TaskCases))]
        public async Task JsImportTaskAwaitPendingResult(object result)
        {
            TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
            var task = JavaScriptTestHelper.await1(tcs.Task);
            Assert.NotEqual(tcs.Task, task);
            Assert.False(task.IsCompleted);

            tcs.SetResult(result);
            // yield to main loop, because "the respective handler function will be called asynchronously"
            await Task.Delay(100);
            Assert.True(task.IsCompleted);
            var res = await task;
            if (result != null && result.GetType() == typeof(int))
            {
                Assert.Equal(result, Convert.ToInt32(res));
            }
            else
            {
                Assert.Equal(result, res);
            }
        }

        [Fact]
        public async Task JsImportTaskAwaitPendingException()
        {
            TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
            var task = JavaScriptTestHelper.await1(tcs.Task);
            Assert.NotEqual(tcs.Task, task);
            Assert.False(task.IsCompleted);

            tcs.SetException(new Exception("Test"));
            // yield to main loop, because "the respective handler function will be called asynchronously"
            await Task.Delay(100);
            Assert.True(task.IsFaulted);
            await Assert.ThrowsAsync<Exception>(async () => await task);
        }

        [Fact]
        public async Task JsImportTaskAwaitPendingExceptionValue()
        {
            TaskCompletionSource<Exception> tcs = new TaskCompletionSource<Exception>();
            var task = JavaScriptTestHelper.await1_TaskOfException(tcs.Task);
            Assert.NotEqual(tcs.Task, task);
            Assert.False(task.IsCompleted);

            tcs.SetResult(new Exception("Test"));
            // yield to main loop, because "the respective handler function will be called asynchronously"
            await Task.Delay(100);
            Assert.True(task.IsCompletedSuccessfully);
            Assert.Equal("Test", task.Result.Message);
        }

        // a JSException is a JS Error which came to C# and now goes back, so JS should see the very same Error
        [Theory]
        [InlineData("Task", true)]
        [InlineData("TaskOfInt", true)]
        [InlineData("TaskAsObject", true)]
        [InlineData("Task", false)]
        [InlineData("TaskOfInt", false)]
        [InlineData("TaskAsObject", false)]
        public async Task JsImportTaskFaultedWithJSExceptionRejectsWithOriginalError(string shape, bool completed)
        {
            JSException jsException = JavaScriptTestHelper.CatchRemembered();
            TaskCompletionSource<int>? tcs = null;
            Task<int> task;
            if (completed)
            {
                task = Task.FromException<int>(jsException);
            }
            else
            {
                tcs = new TaskCompletionSource<int>();
                task = tcs.Task;
            }

            Task<string> described = shape switch
            {
                "Task" => JavaScriptTestHelper.describeRejection(task),
                "TaskOfInt" => JavaScriptTestHelper.describeRejection_TaskOfInt(task),
                "TaskAsObject" => JavaScriptTestHelper.describeRejection_Object(task),
                _ => throw new ArgumentException(shape, nameof(shape))
            };

            // the control, this Task faults after JS got it
            tcs?.SetException(jsException);

            Assert.Equal("same", await described);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task JsImportTaskFaultedWithJSExceptionRoundTripsToJSException(bool completed)
        {
            JSException jsException = JavaScriptTestHelper.CatchRemembered();
            TaskCompletionSource<object>? tcs = null;
            Task<object> task;
            if (completed)
            {
                task = Task.FromException<object>(jsException);
            }
            else
            {
                tcs = new TaskCompletionSource<object>();
                task = tcs.Task;
            }

            // JS awaits the Task and throws what it was rejected with
            Task<object> rethrown = JavaScriptTestHelper.await1(task);
            tcs?.SetException(jsException);

            JSException actual = await Assert.ThrowsAsync<JSException>(async () => await rethrown);
            Assert.Equal(jsException.Message, actual.Message);
        }

        [Fact]
        public async Task JsImportPendingTaskRejectsWhenResultMarshallingFails()
        {
            JSObject value = JavaScriptTestHelper.createData("disposed");
            value.Dispose();

            var source = new TaskCompletionSource<object>();
            Task<object> result = JavaScriptTestHelper.await1(source.Task);
            source.SetResult(value);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => result.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        [Fact]
        public async Task JsImportTaskAwait()
        {
            var task = JavaScriptTestHelper.awaitvoid(Task.CompletedTask);
            await Task.Delay(100);
            Assert.True(task.IsCompleted);
            await task;
        }

        [Fact]
        public async Task JsImportResolvedPromiseReturnsCompletedTask()
        {
            var promise = JavaScriptTestHelper.ReturnResolvedPromise();

            if (!PlatformDetection.IsMultithreadingSupported)
            {
                Assert.False(promise.IsCompleted);
            }

            await promise;
            Assert.True(promise.IsCompleted);
        }

        #endregion

        #region Action

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_EchoAction()
        {
            bool called = false;
            Action expected = () =>
            {
                called = true;
            };
            var actual = JavaScriptTestHelper.echo1_ActionAction(expected);
            Assert.NotEqual(expected, actual);
            Assert.False(called);
            actual();
            Assert.True(called);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void JsImportCallback_EchoActionThrows_MT()
        {
            bool called = false;
            Action expected = () =>
            {
                called = true;
            };
            var actual = JavaScriptTestHelper.echo1_ActionAction(expected);
            Assert.NotEqual(expected, actual);
            Assert.False(called);
            // with deputy thread, call back to C# from synchronous JS function is not allowed
            Assert.Throws<JSException>(()=>actual());
            Assert.False(called);
        }

        [Fact]
        public async Task JsImportCallback_Async()
        {
            bool called = false;
            var promise = JavaScriptTestHelper.backback_FuncIntIntFuncIntIntAsync((a,b) =>
            {
                called = true;
                return a + b;
            }, 123, 321);
            Assert.False(called);
            var actual = await promise;
            Assert.True(called);
            Assert.Equal(444, actual);
        }


        [Fact]
        [OuterLoop]
        public async Task JsImportCallback_EchoActionMany()
        {
            int a = 1;
            for (int i = 0; i < 1000; i++)
            {
                Action expected = () =>
                {
                    a += i;
                };
                var actual = JavaScriptTestHelper.echo1large_ActionAction(expected);
                Assert.NotEqual(expected, actual);
                if (i % 100 == 0)
                {
                    await Task.Yield();
                    GC.Collect();
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_Action()
        {
            bool called = false;
            JavaScriptTestHelper.back3_Action(() =>
            {
                called = true;
            });
            Assert.True(called);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportEcho_ActionAction()
        {
            bool called = false;
            Action res = JavaScriptTestHelper.echo1_ActionAction(() =>
            {
                called = true;
            });
            Assert.False(called);
            res.Invoke();
            Assert.True(called);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportEcho_ActionIntActionInt()
        {
            int calledA = -1;
            Action<int> res = JavaScriptTestHelper.echo1_ActionIntActionInt((a) =>
            {
                calledA = a;
            });
            Assert.Equal(-1, calledA);
            res.Invoke(42);
            Assert.Equal(42, calledA);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionInt()
        {
            int called = -1;
            JavaScriptTestHelper.back3_ActionInt((a) =>
            {
                called = a;
            }, 42);
            Assert.Equal(42, called);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_FunctionIntInt()
        {
            int called = -1;
            int res = JavaScriptTestHelper.back3_FunctionIntInt((a) =>
            {
                called = a;
                return a;
            }, 42);
            Assert.Equal(42, called);
            Assert.Equal(42, res);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportBackCallback_FunctionIntInt()
        {
            int called = -1;
            Func<int, int> res = JavaScriptTestHelper.backback_FuncIntFuncInt((a) =>
            {
                called = a;
                return a;
            }, 42);
            Assert.Equal(-1, called);
            int actual = res.Invoke(42);
            Assert.Equal(84, actual);
            Assert.Equal(84, called);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportBackCallback_FunctionIntIntIntInt()
        {
            int calledA = -1;
            int calledB = -1;
            Func<int, int, int> res = JavaScriptTestHelper.backback_FuncIntIntFuncIntInt((a, b) =>
            {
                calledA = a;
                calledB = b;
                return a + b;
            }, 42, 43);
            Assert.Equal(-1, calledA);
            Assert.Equal(-1, calledB);
            int actual = res.Invoke(40, 41);
            Assert.Equal(166, actual);
            Assert.Equal(82, calledA);
            Assert.Equal(84, calledB);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionIntInt()
        {
            int calledA = -1;
            int calledB = -1;
            JavaScriptTestHelper.back3_ActionIntInt((a, b) =>
            {
                calledA = a;
                calledB = b;
            }, 42, 43);
            Assert.Equal(42, calledA);
            Assert.Equal(43, calledB);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionLongLong()
        {
            long calledA = -1;
            long calledB = -1;
            JavaScriptTestHelper.back3_ActionLongLong((a, b) =>
            {
                calledA = a;
                calledB = b;
            }, 42, 43);
            Assert.Equal(42, calledA);
            Assert.Equal(43, calledB);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionIntLong()
        {
            int calledA = -1;
            long calledB = -1;
            JavaScriptTestHelper.back3_ActionIntLong((a, b) =>
            {
                calledA = a;
                calledB = b;
            }, 42, 43);
            Assert.Equal(42, calledA);
            Assert.Equal(43, calledB);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionIntLongDouble()
        {
            int calledA = -1;
            long calledB = -1;
            double calledC = -1;
            JavaScriptTestHelper.back4_ActionIntLongDouble((a, b, c) =>
            {
                calledA = a;
                calledB = b;
                calledC = c;
            }, 42, 43, 44.5);
            Assert.Equal(42, calledA);
            Assert.Equal(43, calledB);
            Assert.Equal(44.5, calledC);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_ActionIntThrow()
        {
            int called = -1;
            Exception expected = new Exception("test!!");
            Exception actual = Assert.Throws<Exception>(() => JavaScriptTestHelper.back3_ActionInt((a) =>
            {
                called = a;
                throw expected;
            }, 42));
            Assert.Equal(42, called);
            Assert.Same(expected, actual);
        }

        public static IEnumerable<object[]> NullDelegateToJSCases()
        {
            yield return new object[] { nameof(Action), (Func<string>)(() => JavaScriptTestHelper.describeDelegate_Action(null)) };
            yield return new object[] { "Action<int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_ActionOfInt(null)) };
            yield return new object[] { "Action<int, int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_ActionOfIntInt(null)) };
            yield return new object[] { "Action<int, int, int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_ActionOfIntIntInt(null)) };
            yield return new object[] { "Func<int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_FuncOfInt(null)) };
            yield return new object[] { "Func<int, int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_FuncOfIntInt(null)) };
            yield return new object[] { "Func<int, int, int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_FuncOfIntIntInt(null)) };
            yield return new object[] { "Func<int, int, int, int>", (Func<string>)(() => JavaScriptTestHelper.describeDelegate_FuncOfIntIntIntInt(null)) };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [MemberData(nameof(NullDelegateToJSCases))]
        public void JsImportCallback_NullDelegate(string delegateType, Func<string> describeInJS)
        {
            // a null delegate must reach JS as null, not as a function that fails when it is called
            Assert.Equal("null", describeInJS());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_NullFuncIsNotCallable()
        {
            // JS calls what it received, so a wrapper around a null delegate would throw NullReferenceException
            Assert.Equal("null", JavaScriptTestHelper.describeAndCallDelegate_FuncOfInt(null));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_FuncIsCallable()
        {
            // control for the null cases above
            Assert.Equal("function:42", JavaScriptTestHelper.describeAndCallDelegate_FuncOfInt(() => 42));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public void JsImportCallback_NullDelegateFromJS()
        {
            Assert.Null(JavaScriptTestHelper.returnNull_Action());
            Assert.Null(JavaScriptTestHelper.returnNull_FuncOfInt());
        }

        [Fact]
        public void JsImportMath()
        {
            Func<int, int, int> plus = Utils.CreateFunctionIntIntInt("a", "b", @"return a+b");
            Assert.Equal(3, plus(1, 2));
        }

        #endregion

        private void JsImportTest<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] T>(T value
            , Action<T> store1
            , Func<T> retrieve1
            , Func<T, T> echo1
            , Func<T, T> throw1
            , Func<T, bool> identity1
            , string jsType, string? jsClass = null)
        {
            if (value == null)
            {
                jsClass = null;
                jsType = "object";
            }

            // invoke 
            store1(value);
            var res = retrieve1();
            Assert.Equal(value, res);
            res = echo1(value);
            Assert.Equal(value, res);
            var equals = identity1(value);
            Assert.True(equals, "value not equals");

            var actualJsType = JavaScriptTestHelper.getType1();
            Assert.Equal(jsType, actualJsType);

            if (jsClass != null)
            {
                var actualJsClass = JavaScriptTestHelper.getClass1();
                Assert.Equal(jsClass, actualJsClass);
            }
            var exThrow0 = Assert.Throws<JSException>(() => JavaScriptTestHelper.throw0());
            Assert.Contains("throw-0-msg", exThrow0.Message);
            Assert.DoesNotContain(" at ", exThrow0.Message);
            if (!PlatformDetection.IsMultithreadingSupported)
            {
                Assert.Contains("throw0fn", exThrow0.StackTrace);
            }

            var exThrow1 = Assert.Throws<JSException>(() => throw1(value));
            Assert.Contains("throw1-msg", exThrow1.Message);
            Assert.DoesNotContain(" at ", exThrow1.Message);
            if (!PlatformDetection.IsMultithreadingSupported)
            {
                Assert.Contains("throw1fn", exThrow1.StackTrace);
            }
            else
            {
                Assert.Contains("omitted JavaScript stack trace", exThrow0.StackTrace);
            }

            // anything is a system.object, sometimes it would be JSObject wrapper
            if (typeof(T).IsPrimitive)
            {
                if (typeof(T) != typeof(long))
                {

                    object resBoxed = JavaScriptTestHelper.echo1_Object(value);
                    // js Number always boxes as double
                    if (typeof(T) == typeof(IntPtr))
                    {
                        //TODO Assert.Equal((IntPtr)(object)value, (IntPtr)(int)(double)resBoxed);
                    }
                    else if (typeof(T) == typeof(bool))
                    {
                        Assert.Equal((bool)(object)value, (bool)resBoxed);
                    }
                    else if (typeof(T) == typeof(char))
                    {
                        Assert.Equal((char)(object)value, (char)(double)resBoxed);
                    }
                    else
                    {
                        Assert.Equal(Convert.ToDouble(value), resBoxed);
                    }
                }

                //TODO var task = JavaScriptTestHelper.await1(Task.FromResult((object)value));
            }
            else if (typeof(T) == typeof(DateTime))
            {
                var resBoxed = JavaScriptTestHelper.echo1_Object(value);
                Assert.Equal(value, resBoxed);
            }
            else if (typeof(T) == typeof(DateTimeOffset))
            {
                var resBoxed = JavaScriptTestHelper.echo1_Object(value);
                Assert.Equal(((DateTimeOffset)(object)value).UtcDateTime, resBoxed);
            }
            else if (Nullable.GetUnderlyingType(typeof(T)) != null)
            {
                var vt = Nullable.GetUnderlyingType(typeof(T));
                if (vt != typeof(long))
                {
                    var resBoxed = JavaScriptTestHelper.echo1_Object(value);
                    if (resBoxed != null)
                    {
                        if (vt == typeof(bool))
                        {
                            Assert.Equal(((bool?)(object)value).Value, (bool)resBoxed);
                        }
                        else if (vt == typeof(char))
                        {
                            Assert.Equal(((char?)(object)value).Value, (char)resBoxed);
                        }
                        else if (vt == typeof(DateTime))
                        {
                            Assert.Equal(((DateTime?)(object)value).Value, resBoxed);
                        }
                        else if (vt == typeof(DateTimeOffset))
                        {
                            Assert.Equal(((DateTimeOffset?)(object)value).Value.UtcDateTime, resBoxed);
                        }
                        else if (vt == typeof(IntPtr))
                        {
                            // TODO Assert.Equal((double)((IntPtr?)(object)value).Value, resBoxed);
                        }
                        else
                        {
                            Assert.Equal(Convert.ToDouble(value), resBoxed);
                        }
                    }
                    else
                    {
                        Assert.Equal(value, default(T));
                    }
                }
            }
            else
            {
                var resObj = JavaScriptTestHelper.retrieve1_Object();
                if (resObj == null || resObj.GetType() != typeof(JSObject))
                {
                    Assert.Equal(value, resObj);
                }
            }

            if (typeof(Exception).IsAssignableFrom(typeof(T)))
            {
                // all exceptions are Exception
                var resEx = JavaScriptTestHelper.retrieve1_Exception();
                Assert.Equal((Exception)(object)value, resEx);
            }
        }
    }
}
