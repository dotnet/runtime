// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

({ fileName, traceMethod, uploadTrace }) => {
    globalThis.collectAndUpload = async () => {
        console.log(`Tracing ${fileName} started ${new Date().toISOString()}`);

        const options = { durationSeconds: 5.0 };
        if (uploadTrace) {
            options.skipDownload = true;
        }
        const traces = await globalThis.getDotnetRuntime(0)[traceMethod](options);

        console.log(`Tracing done ${new Date().toISOString()}`);

        if (!uploadTrace) {
            console.log("WASM EXIT 0");
            return;
        }

        const concatenated = new Uint8Array(traces.reduce((acc, curr) => acc + curr.byteLength, 0));
        let offset = 0;
        for (const trace of traces) {
            concatenated.set(new Uint8Array(trace), offset);
            offset += trace.byteLength;
        }

        console.log(`File ${fileName} size to upload: ${concatenated.byteLength} bytes ${new Date().toISOString()}`);
        await fetch(`/upload/${fileName}`, {
            headers: {
                "Content-Type": "application/octet-stream"
            },
            method: "POST",
            body: concatenated
        });
        console.log(`File uploaded successfully: ${new Date().toISOString()}`);
        await new Promise(resolve => setTimeout(resolve, 1000));
        console.log(`Shutting down: ${new Date().toISOString()}`);
        console.log("WASM EXIT 0");
    };
    console.log(`globalThis.collectAndUpload method created ${new Date().toISOString()}`);
}
