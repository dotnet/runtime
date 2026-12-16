// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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

// counterpart of thenvoid: JS never observes the promise it was handed
export function dropArg(arg1) {
}

export async function tryGetAssemblyExports(assemblyName) {
    try {
        await App.runtime.getAssemblyExports(assemblyName);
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
    const exports = await App.runtime.getAssemblyExports("JavaScriptLibrary.dll");
    return exports.JavaScriptLibrary.JavaScriptInterop.ExportedMethod(a, b);
}

export function getInteropMeasureCount() {
    return typeof globalThis.performance?.getEntriesByType === "function"
        ? globalThis.performance.getEntriesByType("measure").length
        : -1;
}

export function isDevToolsInstrumentationEnabled() {
    return App.runtime.getConfig().devToolsInstrumentation === true;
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
    dllExports = await App.runtime.getAssemblyExports("System.Runtime.InteropServices.JavaScript.Tests.dll");
}

export async function invokeDeferredFirstTask() {
    const scope = dllExports.System.Runtime.InteropServices.JavaScript.Tests.JavaScriptTestHelper;
    const fn = scope.DeferredFirstTask;
    let failed = false;
    try {
        await fn(-1);
    } catch (error) {
        if (!error.message.includes("Deferred first-call failure")) throw error;
        failed = true;
    }
    if (!failed) throw new Error("The first async export did not reject");
    const values = await Promise.all([fn(19), fn(21)]);
    if (scope.DeferredFirstTask !== fn) throw new Error("Async export identity changed");
    return values[0] + values[1];
}

export function registerRawExportCatalog(assemblyName, exportNames) {
    const module = App.runtime.Module;
    const sp = module.stackSave();
    try {
        // A version-2, zero-argument signature with a void result.
        const pointer = module.stackAlloc(96);
        const heap = App.runtime.localHeapViewI32();
        heap.fill(0, pointer >>> 2, (pointer + 96) >>> 2);
        heap[pointer >>> 2] = 2;
        heap[(pointer + 64) >>> 2] = 1;
        App.runtime.INTERNAL.registerLazyCsFunctions(assemblyName, exportNames,
            Int32Array.from(exportNames, () => 2147483647), Int32Array.from(exportNames, () => pointer));
    } finally {
        module.stackRestore(sp);
    }
}

export function registerPayloadFailure(assemblyName, handle, signature) {
    App.runtime.INTERNAL.registerLazyCsFunctions(assemblyName,
        [`[${assemblyName}]Payload:Invoke#1`], [handle], [signature]);
}

const payloadReentryProbes = new Map();

export function probePayloadReentry(assemblyName) {
    payloadReentryProbes.get(assemblyName)();
}

export async function invokePayloadFailure(assemblyName, isAsync) {
    const fn = (await App.runtime.getAssemblyExports(assemblyName)).Payload.Invoke;
    for (let attempt = 0; attempt < 2; attempt++) {
        let failed = false;
        try {
            const result = fn(new Uint8Array([19, 23]));
            if (isAsync) await result;
        } catch (error) {
            if (!error.message.includes("Payload binding failure")) throw error;
            failed = true;
        }
        if (!failed) throw new Error("Binding failure did not propagate");
    }
    const pending = [];
    let rejected = 0;
    const checkReentryError = error => {
        if (!error.message.includes("cannot be bound recursively")) throw error;
        rejected++;
    };
    payloadReentryProbes.set(assemblyName, () => {
        try {
            const result = fn(new Uint8Array([1, 2]));
            if (!isAsync) throw new Error("Reentrant call was not rejected");
            pending.push(result.then(
                () => { throw new Error("Async reentrant call was not rejected"); },
                checkReentryError));
        } catch (error) {
            checkReentryError(error);
        }
    });
    try {
        const result = fn(new Uint8Array([19, 23]));
        const value = isAsync ? await result : result;
        await Promise.all(pending);
        if (rejected !== 2) throw new Error(`Expected two reentry failures, got ${rejected}`);
        return value;
    } finally {
        payloadReentryProbes.delete(assemblyName);
    }
}

export async function invokeRejectedPromiseBindingFailure(assemblyName, rejectionMessage) {
    const fn = (await App.runtime.getAssemblyExports(assemblyName)).Payload.Invoke;
    try {
        fn(Promise.reject(new Error(rejectionMessage)));
    } catch (error) {
        if (!error.message.includes("Payload binding failure")) throw error;
        return;
    }
    throw new Error("Binding failure did not propagate");
}

export async function inspectRawExportCatalog(assemblyName, typeName) {
    let scope = await App.runtime.getAssemblyExports(assemblyName);
    for (const part of typeName.replace(/\//g, ".").split(".")) {
        scope = scope[part];
    }
    if (scope.Echo !== scope["Echo.-17"] ||
        typeof scope["Echo.23"] !== "function" ||
        typeof scope["Unused.-2147483648"] !== "function") {
        throw new Error("Raw catalog discovery changed export paths or aliases");
    }
    const messages = [];
    for (const method of [scope.Echo, scope["Echo.-17"], scope["Echo.23"]]) {
        try {
            method();
            throw new Error("The test binder must throw");
        } catch (error) {
            messages.push(error.message);
        }
    }
    return messages.join("|");
}

// console.log('JavaScriptTestHelper:' Object.keys(globalThis.JavaScriptTestHelper));

export function delay(ms) {
    return new Promise(resolve => globalThis.setTimeout(resolve, ms));
}

export function reject(what) {
    return new Promise((_, reject) => globalThis.setTimeout(() => reject(what), 0));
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
