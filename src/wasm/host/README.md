# Wasm App Host

WasmAppHost is used when `dotnet run` executes for projects targeting wasm.

## Command line arguments

- **--host** | **-h**: A host configuration name.
- **--runtime-config** | **-r**: A path for the runtimeconfig.json to use.
- **--extra-host-arg**: An additional argument to pass to the selected host. May be specified multiple times.
- **--no-silent**: Print host process output.
- **--use-staticwebassets**: Serve the application's static web assets.
- **--apply-cop-headers**: Apply COOP/COEP headers required by multi-threaded browser applications.

## Runtime config

The `runtimeconfig.template.json` is a template that used by the .NET runtime to run the application. The configuration for Wasm App Host is defined int the `wasmHostProperties`. Following properties can be applied.

- `webServerPort`: A port number to start HTTP server on, defaults to `9000`.
- `perHostConfig`: An array of configuration per host type.
- `defaultConfig`: A name of the default per-host configuration.

With `--use-staticwebassets`, WasmAppHost defaults to a host configuration named
`browser` with host type `browser` when `wasmHostProperties` or its `perHostConfig`
array is missing, or the array is empty. A user runtimeconfig template does not
need to include host settings. Other `wasmHostProperties` settings are preserved.
Explicit host configurations take precedence, and an unknown `--host` name still
produces an error. Without `--use-staticwebassets`, a host configuration remains
required.

## Per host configuration

Wasm App Host supports running the application on various hosts, like browser, node js, v8, etc. These hosts has configuration in the `wasmHostProperties/perHostConfig`. Each of the configurations in this array has a name that can be passed as a command-line argument `--host` (`-h`) when starting the application, or set as a `defaultConfig` in the `runtimeconfig.template.json`. If it's not specified, the first declaration is used.

> To use JavaScript engines or node, the executable needs to be present in the `PATH`.

Depending on the host type, various properties can be set.

### Browser

- `host: browser`: specifies that this configuration is for running on the browser.
- `html-path`: A relative path of an HTML file to open in the browser. Eg.: `index.html`

### V8

- `host: v8`: specifies that this configuration is for running with `V8`.
- `js-path`: A relative path of a JavaScript file to execute. Eg.: `main.mjs`

### Node JS

- `host: nodejs`: specifies that this configuration is for running with `NodeJS`.
- `js-path`: A relative path of a JavaScript file to execute. Eg.: `main.mjs`

### SpiderMonkey

- `host: spidermonkey`: specifies that this configuration is for running with `SpiderMonkey`.
- `js-path`: A relative path of a JavaScript file to execute. Eg.: `main.mjs`

### JavaScriptCore

- `host: javascriptcore`: specifies that this configuration is for running with `JavaScriptCore`.
- `js-path`: A relative path of a JavaScript file to execute. Eg.: `main.mjs`