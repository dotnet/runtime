let dllExports;

let jsState = {};

let runtime;

export async function setup() {
    try {
        if (!getDotnetRuntime) {
            throw new Error("getDotnetRuntime is null or undefined");
        }
        if (!runtime) {
            runtime = getDotnetRuntime(0);
        }
        if (!runtime) {
            console.error(getDotnetRuntime);
            throw new Error("runtime is null or undefined");
        }
        dllExports = await runtime.getAssemblyExports("System.Runtime.InteropServices.JavaScript.Tests.dll");
        if (!dllExports) {
            throw new Error("dllExports is null or undefined");
        }
        jsState.id = getRndInteger(0, 1000);
        jsState.tid = getTid();
    }
    catch (e) {
        console.error("DOTNET: WebWorkerTestHelper.setup failed: " + globalThis.location);
        console.error("DOTNET: WebWorkerTestHelper.setup failed: " + e.toString());
        throw e;
    }
}

export function getState() {
    return jsState;
}

export function validateState(state) {
    try {
        if (!state) {
            throw new Error("state is null or undefined");
        }
        const isvalid = state.tid === jsState.tid && state.id === jsState.id;
        if (!isvalid) {
            console.log("Expected: ", JSON.stringify(jsState));
            console.log("Actual: ", JSON.stringify(state));
        }
        return isvalid;
    }
    catch (e) {
        console.error("DOTNET: WebWorkerTestHelper.validateState failed: " + e.toString());
        throw e;
    }
}

export async function promiseState() {
    await delay(10);
    return getState();
}

export async function promiseValidateState(state) {
    await delay(10);
    return validateState(state);
}

export function getTid() {
    if (typeof runtime.Module["_pthread_self"] === "function") {
        return runtime.Module["_pthread_self"]();
    }
    // identifies the JS realm (worker or UI thread) when pthread_self is not exported
    if (!globalThis.__webWorkerTestTid) {
        globalThis.__webWorkerTestTid = getRndInteger(1, 0x7fffffff);
    }
    return globalThis.__webWorkerTestTid;
}

export function delay(ms) {
    return new Promise(resolve => setTimeout(resolve, ms))
}

export function getRndInteger(min, max) {
    return Math.floor(Math.random() * (max - min)) + min;
}

export async function callMeBackSync(syncCallback) {
    syncCallback();
}

export async function callExportBackSync(syncExportName) {
    const WebWorkerTestHelper = dllExports.System.Runtime.InteropServices.JavaScript.Tests.WebWorkerTestHelper;
    const method = WebWorkerTestHelper[syncExportName]
    method();
}

export async function callExportBackSyncAfter(syncExportName, ms) {
    await delay(ms);
    await callExportBackSync(syncExportName);
}