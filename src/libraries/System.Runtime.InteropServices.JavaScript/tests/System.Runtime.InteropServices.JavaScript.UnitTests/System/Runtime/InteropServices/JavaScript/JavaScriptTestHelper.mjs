// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Managed tests in a Worker do not share the test runner's global.
globalThis.runtime0 ??= globalThis.getDotnetRuntime(0);

class JSData {
    constructor(name) {
        this.name = name;
    }
    echoMemberMethod(arg1) {
        return arg1 + "-w-i-t-h-" + this.name;
    }
    toString() {
        return `JSData("${this.name}")`;
    }
}

class JSTestError extends Error {
    constructor(message) {
        super(message)
    }
}

export function createData(name) {
    //console.log(`createData(name:"${name ? name : '<null>'}")`)
    return new JSData(name);
}

export function createException(name) {
    //console.log(`createException(name:"${name ? name : '<null>'}")`)
    return new JSTestError(name);
}

export function echo1(arg1) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }

    //console.log(`echo1(arg1:${arg1 !== null ? JSON.stringify(arg1): '<null>'})`)
    return arg1;
}

export function getMemoryViewByteLength(view) {
    return view.byteLength;
}

export function getArraySegmentByteLength(view) {
    try {
        return view.byteLength;
    } finally {
        view.dispose();
    }
}

export function disposeArraySegmentsIndependently(first, second) {
    const getCount = () => runtime0.INTERNAL.getProxyCounts()[2];
    const before = getCount();
    first.dispose();
    const afterFirst = getCount();
    second.dispose();
    return afterFirst === before - 1 && getCount() === afterFirst - 1;
}

export function describeSegment(view) {
    if (view === null || view === undefined) {
        return "null";
    }
    const wasDisposed = view.isDisposed;
    const length = view.length;
    const copyLength = view.slice().length;
    view.dispose();
    view.dispose();
    let throwsAfterDispose = false;
    try {
        void view.length;
    } catch (ex) {
        throwsAfterDispose = true;
    }
    return `${wasDisposed}:${length}:${copyLength}:${view.isDisposed}:${throwsAfterDispose}`;
}

export function echo1view(arg1, edit) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }

    // console.log(`echo1view(arg1:${arg1 !== null ? arg1 : '<null>'})`)
    // console.log(`echo1view(arg1:${arg1 !== null ? typeof arg1 : '<null>'})`)
    const cpy = arg1.slice();
    if (edit) {
        cpy[1] = cpy[0]
        arg1.set(cpy);
    }
    return arg1;
}

export function echo1array(arg1, edit) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }

    // console.log(`echo1view(arg1:${arg1 !== null ? arg1 : '<null>'})`)
    // console.log(`echo1view(arg1:${arg1 !== null ? typeof arg1 : '<null>'})`)
    if (edit) {
        arg1[1] = arg1[0]
    }
    return arg1;
}

export function echo1large(arg1) {
    try {
        arg1._large = new Uint8Array(10000000);
    }
    catch (ex) {
        console.log("echo1large " + ex)
    }
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }

    //console.log(`echo1large(arg1:${arg1 !== null ? typeof arg1: '<null>'})`)
    return () => {
        console.log("don't call me");
    };
}

export function store1(arg1) {
    //console.log(`store1(arg1:${arg1 !== null ? arg1 : '<null>'})`)
    globalThis.javaScriptTestHelper.store1val = arg1;
}

export function storeAt(arg1, arg2) {
    //console.log(`storeAt(arg1:${arg1 !== null ? arg1 : '<null>'})`)
    //console.log(`storeAt(arg2:${arg2 !== null ? arg2 : '<null>'})`)
    globalThis.javaScriptTestHelper.store1val = arg1[arg2];
    return arg1[arg2];
}

export function retrieve1() {
    const val = globalThis.javaScriptTestHelper.store1val;
    //console.log(`retrieve1(arg1:${val !== null ? val : '<null>'})`)
    return val;
}

export function throw0fn() {
    //console.log(`throw0()`)
    throw new Error('throw-0-msg');
}

export function returnError() {
    return new Error('this-is-error');
}

let rememberedError;

// throws a fresh Error and remembers it, so that a test can tell whether the very same object comes back to JS
export function throwRemembered() {
    rememberedError = new Error('remembered-error-msg');
    throw rememberedError;
}

// reports how the promise settled: "same" when it rejected with the Error that throwRemembered threw
export async function describeRejection(arg1) {
    try {
        await arg1;
        return "resolved";
    } catch (reason) {
        return reason === rememberedError ? "same" : `${reason?.constructor?.name}: ${reason?.message}`;
    }
}

export function catch1toString(message, functionName) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper[functionName];
    try {
        fn(message);
        return "bad";
    } catch (err) {
        return err.toString();
    }
}

export function catch1stack(message, functionName) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper[functionName];
    try {
        fn(message);
        return "bad";
    } catch (err) {
        return err.stack;
    }
}

export function throw1fn(arg1) {
    //console.log(`throw1(arg1:${arg1 !== null ? arg1 : '<null>'})`)
    throw new Error('throw1-msg ' + arg1);
}

export function throwretrieve1() {
    const val = globalThis.javaScriptTestHelper.store1val;
    //console.log(`retrieve1(arg1:${val !== null ? val : '<null>'})`)
    throw new Error('throwretrieve1 ' + val);
}

export function identity1(arg1) {
    const val = globalThis.javaScriptTestHelper.store1val;
    //console.log(`compare1(arg1:${arg1 !== null ? arg1 : '<null>'}) with ${val !== null ? val : '<null>'}`)
    if (val instanceof Date) {
        return arg1.valueOf() == val.valueOf();
    }
    if (Number.isNaN(val)) {
        return Number.isNaN(arg1);
    }
    return arg1 === val;
}

export function getType1() {
    const val = globalThis.javaScriptTestHelper.store1val;
    const vtype = typeof (val);
    // console.log(`getType1(arg1:${vtype !== null ? vtype : '<null>'})`)
    return vtype;
}

export function getClass1() {
    const val = globalThis.javaScriptTestHelper.store1val;
    const cname = val.constructor.name;
    // console.log(`getClass1(arg1:${cname !== null ? cname : '<null>'})`)
    return cname;
}
let dllExports;

export function invoke0V() {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper['Optimized0V'];
    fn();
}

export function invoke1V(arg1) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper['Optimized1V'];
    fn(arg1);
}

export function invoke1O(arg1) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper['Optimized1O'];
    fn(arg1);
}

export function invoke1R(arg1) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper['Optimized1R'];
    return fn(arg1);
}

export function invoke2R(arg1, arg2) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper['Optimized2R'];
    return fn(arg1, arg2);
}

export function invoke1(arg1, name) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    // console.log(`invoke1: ${name}(arg1:${arg1 !== null ? typeof arg1 : '<null>'})`)
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper[name];

    // console.log("invoke1:" + typeof fn);
    // console.log("invoke1:" + fn.toString());
    const res = fn(arg1);
    // console.log(`invoke1: res ${res !== null ? typeof res : '<null>'}`)
    return res;
}

export async function invoke1Async(arg1, name) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    // console.log(`invoke1: ${name}(arg1:${arg1 !== null ? typeof arg1 : '<null>'})`)
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper[name];

    await delay(10);

    // console.log("invoke1:" + typeof fn);
    // console.log("invoke1:" + fn.toString());
    const res = fn(arg1);
    // console.log(`invoke1: res ${res !== null ? typeof res : '<null>'}`)
    return res;
}

export function invoke2(arg1, name) {
    const fn = dllExports.JavaScriptTestHelperNoNamespace[name];
    //console.log("invoke1:" + fn.toString());
    const res = fn(arg1);
    // console.log(`invoke1: res ${res !== null ? typeof res : '<null>'}`)
    return res;
}

export function invokeExportWithPromiseWithDateMaxValue(exportName) {
    const fn1 = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper[exportName];
    const res = fn1(returnResolvedPromiseWithDateMaxValue());
    return res;
}

export function invokeExportWithDateMaxValue(exportName) {
    const fn1 = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper[exportName];
    const res = fn1(returnDateMaxValue());
    return res;
}

export function invokeDelegate_DateTimeWithOffset(delegate, date, offset) {
    return delegate(returnDateWithOffset(date, offset));
}

export function getInt32ArrayWithOutOfRangeValues() {
    return [0, 1, 2147483648, 3147483648, 9007199254740991, 9007199254740992];
}

export function returnResolvedPromise() {
    return Promise.resolve();
}

export function returnResolvedPromiseWithIntMaxValue() {
    return Promise.resolve(2147483647);
}

export function returnResolvedPromiseWithDateMaxValue() {
    return Promise.resolve(new Date(8640000000000000));
}

export function returnDateMaxValue() {
    return new Date(8640000000000000);
}

export function returnDateWithOffset(date, offset) {
    return new Date(date.getTime() + offset);
}

export async function invokeReturnCompletedTask() {
    await dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper.ReturnCompletedTask();
    return "resolved";
}

function resolveExport(exportName) {
    const fn = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper[exportName];
    if (typeof fn !== "function") throw new Error(`No such export ${exportName}`);
    return fn;
}

// calls a [JSExport] returning a Task. "drop" is the fire-and-forget shape reported in
// dotnet/runtime#132966, "catch" swallows the rejection without keeping the promise,
// "await" observes it, "throws" expects the call itself to throw instead of returning a Task.
export async function invokeExportAsyncNTimes(exportName, count, mode) {
    const fn = resolveExport(exportName);
    const observed = [];
    for (let i = 0; i < count; i++) {
        let res;
        try {
            res = fn();
        } catch (ex) {
            if (mode !== "throws") throw ex;
            // there is no promise to observe, the eagerly created one had to be released
            continue;
        }
        const thenable = res && typeof res.then === "function";
        if (mode === "await" && thenable) {
            observed.push(res.then(() => { }, () => { }));
        } else if (mode === "catch" && thenable) {
            res.then(() => { }, () => { });
        }
    }
    await Promise.all(observed);
}

// calls a [JSExport] returning a Task and reports how its promise settled, see describeRejection
export async function invokeExportDescribeRejection(exportName) {
    return await describeRejection(resolveExport(exportName)());
}

// passes a JS promise into a [JSExport] whose parameter is a Task
export async function invokeExportWithPromiseNTimes(exportName, count, settled) {
    const fn = resolveExport(exportName);
    const observed = [];
    for (let i = 0; i < count; i++) {
        const arg = settled ? Promise.resolve(42) : delay(1).then(() => 42);
        const res = fn(arg);
        if (res && typeof res.then === "function") {
            observed.push(res.then(() => { }, () => { }));
        }
    }
    await Promise.all(observed);
}

function valueOfKind(kind) {
    switch (kind) {
        case "undefined": return undefined;
        case "null": return null;
        case "string": return "text";
        case "object": return { probe: 1 };
        case "bigint": return 1n;
        case "int16array": return new Int16Array(2);
        default: throw new Error(`No such kind ${kind}`);
    }
}

export function resolvePromiseWith(kind) {
    return Promise.resolve(valueOfKind(kind));
}

export async function invokeExportWithPromiseResolvedWith(exportName, kind) {
    await resolveExport(exportName)(resolvePromiseWith(kind));
}

// a JS function that C# holds as a Func<Task>: its promise resolves to a value of the kind, which C# never reads
export function getFunctionOfTaskResolvedWith(kind) {
    return () => resolvePromiseWith(kind);
}

// a JS function that C# holds as a Func<Task<T>>: its promise resolves to the value, already or after a delay
export function getAsyncProducer(value, delayed) {
    return () => delayed ? delay(0).then(() => value) : Promise.resolve(value);
}

// what a JS caller of a [JSExport] got, as a string that tells null, undefined, 0 and the array type apart
function describeValue(value) {
    if (value === null) return "null";
    if (value === undefined) return "undefined";
    if (Array.isArray(value) || ArrayBuffer.isView(value)) return value.constructor.name + ":" + Array.prototype.join.call(value, ",");
    return typeof value + ":" + value;
}

export async function describeExportedTaskOfInt32Array(pending) {
    return describeValue(await getTestHelperExport("ExportedTaskOfInt32Array")(pending));
}

export async function describeExportedTaskOfNullable(value, pending) {
    return describeValue(await getTestHelperExport("ExportedTaskOfNullable")(value, pending));
}

// counterpart of thenvoid: JS never observes the promise it was handed
export function dropArg(arg1) {
}

export async function tryGetAssemblyExports(assemblyName) {
    try {
        await runtime0.getAssemblyExports(assemblyName);
        return "resolved";
    } catch (ex) {
        return "" + ex;
    }
}

// requires --expose-gc, which this test project passes via WasmXHarnessArgs
export function forceJsGc() {
    if (typeof globalThis.gc === "function") {
        globalThis.gc();
    }
}

export function invokeFuncWithOffset(fn, arg, offset) {
    return fn(arg + offset);
}

export function invokeStructClassRecords(arg1) {
    return [
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedClass.DoubleNestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedRecordClass.DoubleNestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedStruct.DoubleNestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelper.NestedRecordStruct.DoubleNestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperStruct.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperStruct.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperStruct.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperStruct.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordClass.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordClass.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordClass.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordClass.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordStruct.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordStruct.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordStruct.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNamespace.JavaScriptTestHelperRecordStruct.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedClass.DoubleNestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedRecordClass.DoubleNestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedStruct.DoubleNestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperNoNamespace.NestedRecordStruct.DoubleNestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperStructNoNamespace.EchoString(arg1),
        dllExports.JavaScriptTestHelperStructNoNamespace.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperStructNoNamespace.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperStructNoNamespace.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperStructNoNamespace.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordClassNoNamespace.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordClassNoNamespace.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordClassNoNamespace.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordClassNoNamespace.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordClassNoNamespace.NestedRecordStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordStructNoNamespace.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordStructNoNamespace.NestedClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordStructNoNamespace.NestedRecordClass.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordStructNoNamespace.NestedStruct.EchoString(arg1),
        dllExports.JavaScriptTestHelperRecordStructNoNamespace.NestedRecordStruct.EchoString(arg1),
    ];
}

export function echopromise(arg1) {
    if (globalThis.gc) {
        //console.log('globalThis.gc');
        globalThis.gc();
    }
    return new Promise(resolve => setTimeout(() => resolve(arg1), 0));
}

export async function awaitvoid(arg1) {
    // console.log("awaitvoid:" + typeof arg1);
    await arg1;
    // console.log("awaitvoid done");
}

// what a Task from C# resolves to: "undefined", "null" or the typeof of the value
export async function describeTaskResult(task) {
    const value = await task;
    return value === undefined ? "undefined" : value === null ? "null" : typeof value;
}

export function describeFirstTaskResult(tasks) {
    return describeTaskResult(tasks[0]);
}

export function thenvoid(arg1) {
    //console.log("thenvoid:" + typeof arg1);
    arg1.then(() => {
        // console.log("thenvoid then done");
    });
    //console.log("thenvoid done");
}

export async function await1(arg1) {
    try {
        // console.log("await1:" + typeof arg1);
        const value = await arg1;
        // console.log("await1 value:" + value);
        return value;
    } catch (ex) {
        // console.log("await1 ex:" + ex);
        throw ex;
    }
}

export async function await2(arg1) {
    //console.log("await2-1:" + typeof arg1);
    await arg1;
    //console.log("await2-2:" + typeof arg1);
}

export async function sleep(ms) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    // console.log("sleep:" + ms);
    await new Promise(resolve => setTimeout(resolve, ms));
    // console.log("sleep2:" + ms);
    return ms;
}

export async function forever() {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    // console.log("forever:" + ms);
    await new Promise(() => { });
}

export function back3(arg1, arg2, arg3) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    try {
        if (!(arg1 instanceof Function)) throw new Error('expecting Function!')
        //console.log(`back3(arg1:${arg1 !== null ? typeof (arg1) : '<null>'})`)
        //console.log(`back3(arg2:${arg2 !== null ? arg2 : '<null>'})`)
        //console.log(`back3(arg3:${arg3 !== null ? arg3 : '<null>'})`)

        // call it twice, to make sure it's persistent
        arg1(arg2, arg3);
        //console.log(`back3(arg2:${arg2 !== null ? arg2 : '<null>'})`)
        //console.log(`back3(arg3:${arg3 !== null ? arg3 : '<null>'})`)

        return arg1(arg2, arg3);
    }
    catch (ex) {
        // console.log(`back1 - catch`)
        throw ex;
    }
}

export function back4(arg1, arg2, arg3, arg4) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    try {
        if (!(arg1 instanceof Function)) throw new Error('expecting Function!')

        return arg1(arg2, arg3, arg4);
    }
    catch (ex) {
        throw ex;
    }
}

export function backback(arg1, arg2, arg3) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    // console.log('backback A')
    return (brg1, brg2) => {
        // console.log('backback B')
        try {
            var res = arg1(brg1 + arg2, brg2 + arg3);
            // console.log('backback C')
            return res
        }
        catch (e) {
            // console.log('backback E ' + e)
            throw e;
        }
    }
}

export async function backbackAsync(arg1, arg2, arg3) {
    if (globalThis.gc) {
        // console.log('globalThis.gc');
        globalThis.gc();
    }
    await delay(10);
    return arg1(arg2, arg3);
}

// reports what JS received for a delegate argument: "null", or the typeof of what it got
export function describeDelegate(callback) {
    if (callback === null) {
        return "null";
    }
    return typeof callback;
}

// like describeDelegate, but also calls what it got, so a wrapper that throws in C# shows up
export function describeAndCallDelegate(callback) {
    if (callback === null) {
        return "null";
    }
    try {
        return typeof callback + ":" + callback(7);
    } catch (e) {
        return typeof callback + ":threw:" + e;
    }
}

export function returnNull() {
    return null;
}

// reports what a [JSExport] method returned: "null", or the typeof of what it got
export function describeExportResult(name) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const result = JavaScriptTestHelper[name]();
    if (result === null) {
        return "null";
    }
    return typeof result;
}

export async function callJavaScriptLibrary(a, b) {
    const exports = await runtime0.getAssemblyExports("JavaScriptLibrary.dll");
    return exports.JavaScriptLibrary.JavaScriptInterop.ExportedMethod(a, b);
}

export function getInteropMeasureCount() {
    return typeof globalThis.performance?.getEntriesByType === "function"
        ? globalThis.performance.getEntriesByType("measure").length
        : -1;
}

export function isDevToolsInstrumentationEnabled() {
    return runtime0.getConfig().devToolsInstrumentation === true;
}

export function invokeJS(code) {
    const { Module, INTERNAL } = runtime0;
    const closedEval = function (Module, INTERNAL, code) {
        return eval(code);
    };
    const result = closedEval(Module, INTERNAL, code);
    return (result === undefined || result === null || typeof result === "string")
        ? null
        : result.toString();
}

export function createFunction(...parameters) {
    const body = parameters.pop();
    const parameterCount = parameters.length;
    const { INTERNAL } = runtime0;
    const userFunction = new Function(...parameters, "INTERNAL", body);
    return (...args) => {
        args[parameterCount] = INTERNAL;
        return userFunction(...args);
    };
}

export const instance = {}

globalThis.javaScriptTestHelper = instance;
globalThis.data = new JSData("i-n-s-t-a-n-c-e");
globalThis.rebound = {
    // our JSImport will try to bind it to `globalThis.rebound`
    // but it would stay bound to globalThis.data
    // because once the function is bound, it would stay bound to the first object and can't be re-bound subsequently
    // this line is actually the first binding, not the fact it's part of the class JSData
    echoMemberMethod: globalThis.data.echoMemberMethod.bind(globalThis.data)
}

export async function setup() {
    dllExports = await runtime0.getAssemblyExports("System.Runtime.InteropServices.JavaScript.Tests.dll");
}

// console.log('JavaScriptTestHelper:' Object.keys(globalThis.JavaScriptTestHelper));

export function delay(ms) {
    return new Promise(resolve => globalThis.setTimeout(resolve, ms));
}

export function reject(what) {
    return new Promise((_, reject) => globalThis.setTimeout(() => reject(what), 0));
}

// The value a test asks JS to throw, reject or resolve with. Built once per kind, so that a test
// can check that the same value comes back when C# rethrows the JSException into JS.
const revokedProxy = (() => {
    const { proxy, revoke } = Proxy.revocable({}, {});
    revoke();
    return proxy;
})();

const thrownValues = {
    "null": null,
    "undefined": undefined,
    "zero": 0,
    "false": false,
    "number": 42,
    "true": true,
    "bigint": 1n,
    "zero-bigint": 0n,
    "symbol": Symbol("thrown"),
    "nan": NaN,
    "empty-string": "",
    "empty-array": [],
    "string": "boom",
    "object": { code: 1 },
    "function": function thrownFunction() { },
    "error": new Error("thrown"),
    // String() cannot read these three
    "no-prototype": Object.create(null),
    "throwing-tostring": { toString() { throw new Error("toString throws"); } },
    "revoked-proxy": revokedProxy,
};

function thrownValue(kind) {
    if (!(kind in thrownValues)) throw new Error(`Unknown kind ${kind}`);
    return thrownValues[kind];
}

export function throwValue(kind) {
    throw thrownValue(kind);
}

export function rejectValue(kind) {
    return new Promise((_, reject) => globalThis.setTimeout(() => reject(thrownValue(kind)), 0));
}

export function resolveValue(kind) {
    return new Promise(resolve => globalThis.setTimeout(() => resolve(thrownValue(kind)), 0));
}

export function throwingFunction(kind) {
    return () => { throw thrownValue(kind); };
}

// An Error comes back as itself, any other value as an Error that has it as its cause.
export function isThrownValue(kind, value) {
    const thrown = thrownValue(kind);
    let isError = false;
    try {
        isError = thrown instanceof Error;
    } catch {
        // instanceof throws for a revoked Proxy
    }
    return isError
        ? Object.is(value, thrown)
        : value instanceof Error && Object.is(value.cause, thrown);
}

export function createErrorFrame() {
    const frame = document.createElement("iframe");
    frame.hidden = true;
    document.body.appendChild(frame);
    frame.testError = new frame.contentWindow.TypeError("cross-realm error");
    return frame;
}

export function removeErrorFrame(frame) {
    frame.remove();
}

export function createErrorWithCustomPrototype() {
    const error = new TypeError("branded error");
    // Keep the native Error brand without inheriting from this realm's Error.
    return Object.setPrototypeOf(error, { name: "TypeError", toString: Error.prototype.toString });
}

export function throwError(error) {
    throw error;
}

// throws instead of returning a Promise, so the pre-created Task is never adopted
export function throwBeforePromise() {
    throw new Error("intentionally thrown before returning a promise");
}

let setTimeoutHit = false;
let promiseThenHit = false;
export function beforeYield() {
    setTimeoutHit = false;
    promiseThenHit = false;
    setTimeout(() => {
        setTimeoutHit = true;
    }, 0);
    let res;
    new Promise((resolve) => {
        res = resolve;
    }).then(() => {
        promiseThenHit = true;
    });
    res();
}

export function isSetTimeoutHit() {
    return setTimeoutHit;
}

export function isPromiseThenHit() {
    return promiseThenHit;
}

// nested types, for JSNestedTypesTest

function getTestHelperExport(name) {
    return dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper[name];
}

// resolves to a function that adds value, right away when delayMs is 0
export function taskOfAdder(value, delayMs) {
    const adder = x => x + value;
    return delayMs === 0 ? Promise.resolve(adder) : delay(delayMs).then(() => adder);
}

export function taskOfNull() {
    return Promise.resolve(null);
}

export async function awaitAndCallAction(promise, value) {
    const action = await promise;
    action(value);
}

export async function invokeExportedTaskOfFunc(name, value) {
    const fn = await getTestHelperExport(name)();
    return fn(value);
}

// awaits the Task the C# callback returns; -1 stands for a null Task
export async function awaitFuncOfTask(callback) {
    const promise = callback();
    if (promise === null) {
        return -1;
    }
    return await promise;
}

// hands the C# callback a promise that is resolved, resolved later or rejected, or null
export function callActionOfTask(callback, mode, value) {
    if (mode === "resolved") {
        callback(Promise.resolve(value));
    } else if (mode === "delayed") {
        callback(delay(10).then(() => value));
    } else if (mode === "rejected") {
        callback(Promise.reject(new Error("nested-rejected")));
    } else {
        callback(null);
    }
}

export async function invokeExportedFuncOfTask(name, value) {
    const callback = getTestHelperExport(name)();
    return await callback(value);
}

// calls a JSExport that hands its callback one Task and returns another, and adds both results
export async function invokeExportWithTaskCallback(name) {
    let fromCallback = null;
    const result = getTestHelperExport(name)(promise => { fromCallback = promise; });
    return (await result) + (await fromCallback);
}

// composed nested types

// a promise of an async function: either resolves now or later, or rejects; or the function returns null, or the promise resolves to null
export function getTaskOfAsyncCallback(mode, value) {
    let callback = async () => value;
    if (mode === "inner-later") {
        callback = () => delay(10).then(() => value);
    } else if (mode === "inner-rejected") {
        callback = async () => { throw new Error("inner-rejected"); };
    } else if (mode === "inner-null") {
        callback = () => null;
    }
    if (mode === "outer-later") {
        return delay(10).then(() => callback);
    } else if (mode === "outer-rejected") {
        return Promise.reject(new Error("outer-rejected"));
    } else if (mode === "outer-null") {
        return Promise.resolve(null);
    }
    return Promise.resolve(callback);
}

// awaits the promise of a C# async callback, calls it twice and adds the results
export async function sumTaskOfAsyncCallback(promise) {
    const callback = await promise;
    if (callback === null) {
        return -1;
    }
    const first = await callback();
    const second = await callback();
    return first + second;
}

export async function sumExportedTaskOfAsyncCallback(outerPending, innerPending) {
    const callback = await getTestHelperExport("ExportedTaskOfAsyncCallback")(outerPending, innerPending);
    const first = await callback();
    const second = await callback();
    return first + second;
}

export function sumTaskOfAsyncCallbackInExport(mode, value) {
    return getTestHelperExport("SumTaskOfAsyncCallback")(getTaskOfAsyncCallback(mode, value));
}

export async function sumArrayFromAsyncCallback(callback) {
    const values = await callback();
    return values.reduce((sum, value) => sum + value, 0);
}

export async function callActionFromAsyncCallback(callback, value) {
    const action = await callback();
    action(value);
}

export function promiseOfValue(value) {
    return Promise.resolve(value);
}

export function callWithNumbers(callback) {
    callback([1, 2, 3]);
}

// Nullable, array and Task children in Tasks and delegates

export async function awaitTask(promise) {
    return await promise;
}

export async function awaitCallbackResult(callback) {
    return await callback();
}

// what the promise of a C# async callback resolves to, as a type name
export async function describeAsyncCallbackResult(callback) {
    return typeof (await callback());
}

export function callWithNullables(callback) {
    callback(5);
    callback(null);
    callback(undefined);
}

// null maps to 7, 7 to null, anything else to the value minus one
export function getBigIntMapper() {
    return value => value === null ? 7n : value === 7n ? null : value - 1n;
}

export function callWithNullElementArray(callback) {
    callback([{ name: "first" }, null]);
}

let lastArray;

export function getArrayRecorder() {
    return values => { lastArray = values; };
}

export function describeLastArray() {
    return lastArray.map(value => value === null ? "null" : typeof value === "object" ? value.name : String(value)).join(",");
}

let actionCalls = 0;

export function promiseOfAction(isNull) {
    return Promise.resolve(isNull ? null : () => { actionCalls++; });
}

export function getActionCalls() {
    return actionCalls;
}

export async function awaitAndCallPlainAction(promise) {
    const action = await promise;
    if (action === null) {
        return "null";
    }
    action();
    return "called";
}

let lastTaskOutcome;

// a function that takes a promise and remembers what it settles to
export function getTaskObserver() {
    return promise => { lastTaskOutcome = promise.then(() => "resolved", error => `rejected:${error.message}`); };
}

export function getLastTaskOutcome() {
    return lastTaskOutcome;
}

// ArraySegment inside a Task or delegate

// awaits the segment, runs a compacting GC in C#, doubles the bytes in place and returns the same segment
export async function editSegmentOfTask(promise) {
    const segment = await promise;
    getTestHelperExport("CollectGarbage")();
    const copy = segment.slice();
    segment.set(copy.map(b => b * 2));
    return segment;
}

export function getSegmentDoubler() {
    return segment => {
        const copy = segment.slice();
        segment.set(copy.map(b => b * 2));
    };
}

export function sumSegmentFromCallback(callback) {
    const segment = callback();
    return segment.slice().reduce((sum, b) => sum + b, 0);
}

export async function sumSegmentFromAsyncCallback(callback) {
    const segment = await callback();
    getTestHelperExport("CollectGarbage")();
    return segment.slice().reduce((sum, b) => sum + b, 0);
}

// what JS sees of a segment in nested positions, described by describeSegment
export async function describeSegmentOfTask(promise) {
    return describeSegment(await promise);
}

let lastSegmentDescription;

export function getSegmentRecorder() {
    return segment => { lastSegmentDescription = describeSegment(segment); };
}

export function describeLastSegment() {
    return lastSegmentDescription;
}

export function describeSegmentFromCallback(callback) {
    return describeSegment(callback());
}

export async function describeSegmentFromAsyncCallback(callback) {
    return describeSegment(await callback());
}

// delegates with a Nullable argument or result

// maps null to 0 and 0 to null, like MapNullable in C#
export function getNullableMapper() {
    return value => value === null ? 0 : value === 0 ? null : value + 1;
}

export function callNullableMapper(callback) {
    return JSON.stringify([callback(null), callback(0), callback(5)]);
}

let lastNullable;

export function getNullableRecorder() {
    return value => { lastNullable = value; };
}

export function describeLastNullable() {
    return lastNullable === null ? "null" : `${typeof lastNullable}:${lastNullable}`;
}

// composed types: arrays, segments, delegates and Tasks in every position

// Wraps every function and promise in a new one, so that a call crosses the boundary again in both directions.
export function deepWrap(value) {
    if (typeof value === "function") {
        return (...args) => deepWrap(value(...args.map(deepWrap)));
    }
    if (value !== null && value !== undefined && typeof value.then === "function") {
        return value.then(deepWrap);
    }
    return value;
}

// Calls the JSExport with the wrapped value and wraps what it returns.
export function invokeWrapped(value, name) {
    const JavaScriptTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = JavaScriptTestHelper[name];
    return deepWrap(fn(deepWrap(value)));
}
