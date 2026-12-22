dotnet-pgo tool
===========================

This directory contains the complete source code for the experimental dotnet-pgo tool and associated libraries

This tool is used to produce .jittrace files which are used to time-shift JIT compilation from later in the process to earlier in the process, or to produce .mibc files which are used as input to the crossgen2 tool.

The general notion is to collect a trace of the application timeframe which is to be optimized using either dotnet trace, or perfview. Then run the dotnet-pgo tool to post-process the trace data into a profile data file that can be consumed by either the application at runtiome (.jittrace file) or the AOT crossgen2 compiler (.mibc file).

## Building the dotnet-pgo tool
Run dotnet build from the root directory

## Consuming a .jittrace file
Copy the code in the Microsoft.Diagnostics.JitTrace directory into the application, and then follow the following steps.

```
using Microsoft.Diagnostics.JitTrace
...
static void FunctionCalledAtStartup()
{
    JitTraceRuntime.Prepare(@"Somefile.jittrace");
}
```

## Consuming a .mibc file
Invoke the `crossgen2` tool with the --mibc option, passing the .mibc file created by dotnet-pgo.

When merging profiles for a specific set of assemblies, repeat `--include-reference` with each
allowed assembly's simple name. The merge omits methods and weighted call targets that reference
other assemblies. Type and method handles from other assemblies in retained instrumentation are
encoded as unknown; the profile retains the sample counts and numeric counters.

## Including CoreCLR Browser/Wasm interpreter methods

For a CoreCLR Browser/Wasm PGO trace, `create-mibc --include-interpreted-rundown`
also selects metadata-backed interpreter methods described by method-load/rundown
events. This complements ordinary instrumentation data, which remains enabled.
It does not require `DOTNET_InterpPGO` or fabricate invocation or branch counts.
Prepared code is evidence of method presence, not necessarily execution.
Use the updated browser PGO collector: it captures method/type identities before
the runtime provider stops by setting `EndEnumeration` on that session. An
unresolvable method identity is skipped with a warning; other profile data is
still processed. Older traces can contain code ranges without the
`MethodDetails` needed to resolve their identities, in which case recollect rather
than inferring generic arguments from display names.

The option requires a 32-bit Wasm trace. If architecture metadata is unavailable,
the explicit option asserts that the input is CoreCLR Browser/Wasm, with a warning.
It must not be used to classify JIT code from other platforms as interpreter code.
The option requires the original `.nettrace` so conversion retains the required
events. A converted `.etlx` may have discarded them and is not accepted with
this option.

Time filters still apply. Rundown records are timestamped when the trace stops,
not when methods execute. The tool warns when the selected window excludes
interpreter code-range records; widen the window if you want to include rundown.

`--include-methods` and `--exclude-methods` use the same PerfView-style names and typed
parameters whether the trace records a method signature or the tool reads it from metadata.

```console
dotnet-pgo create-mibc --include-interpreted-rundown --trace app.nettrace --reference "<matching-IL-directory>/*.dll" --output app.mibc
```

## Merging instrumentation allocations

A trace can carry several instrumentation allocations for one method, for example
when Browser/Wasm ReadyToRun inline copies use different schemas, or when the
runtime re-instruments a method with an incompatible schema. `create-mibc` sums
the counters of allocations that recorded execution and ignores unexecuted ones.
If both block and edge counters are present (for example interpreter block counters
and ReadyToRun edge counters), it keeps the edge counts if any are nonzero,
otherwise it keeps the block counts. Histograms from both kinds of allocations
are still merged.

## Creating a .mibc file from a method list

The `create-mibc-from-method-list` command creates a deterministic profile root set without collecting
a trace. This is an exploratory, general-purpose way to construct profiles; it is not required for
automatic hardware-intrinsic rooting in partial no-JIT compilations.

The input is a JSON object with the following properties:

- `runtime`, `os`, and `architecture`: non-empty strings written to the MIBC configuration.
- `methods`: a non-empty array of method entries.
- `methods[].type`: the assembly-qualified declaring type name. Constructed generic types must also
  use assembly-qualified generic arguments.
- `methods[].name`: the metadata method name.
- `methods[].parameterTypes`: optional assembly-qualified parameter type names used to select an
  overload. Omit only when the name and generic arity identify exactly one method.
- `methods[].genericArguments`: optional assembly-qualified type names for a closed generic method
  instantiation.

All referenced assemblies, including `System.Private.CoreLib`, must be passed with `--reference`.
Open generic types and methods are not supported. Duplicate resolved methods are rejected.

```json
{
  "runtime": "CoreCLR",
  "os": "linux",
  "architecture": "x64",
  "methods": [
    {
      "type": "Example.ProfileRoots, Example",
      "name": "Parse",
      "parameterTypes": [
        "System.String, System.Private.CoreLib"
      ]
    },
    {
      "type": "Example.ProfileRoots, Example",
      "name": "Create",
      "genericArguments": [
        "System.Int32, System.Private.CoreLib"
      ],
      "parameterTypes": [
        "System.Int32, System.Private.CoreLib"
      ]
    }
  ]
}
```

```console
dotnet-pgo create-mibc-from-method-list \
  --method-list methods.json \
  --reference System.Private.CoreLib.dll \
  --reference Example.dll \
  --output methods.mibc
```

## Example tracing commands used to generate the input to this tool:
Note, this tool requires MethodDetails events which are produced by the .NET 5.0 runtime, or by modifying the .NET Core 3 runtime to produce the event.

- Capture events from process 73060 where we capture both JIT and R2R events using EventPipe tracing
```
"dotnet trace collect -p 73060 --providers Microsoft-Windows-DotNETRuntime:0x6000080018:5"
```

- Capture events from process 73060 where we capture only JIT events using EventPipe tracing
```
"dotnet trace collect -p 73060 --providers Microsoft-Windows-DotNETRuntime:0x4000080018:5"
```

- Capture Jit and R2R events via perfview of all processes running using ETW tracing
```
"perfview collect -LogFile:logOfCollection.txt -DataFile:jittrace.etl -Zip:false -merge:false -providers:Microsoft-Windows-DotNETRuntime:0x6000080018:5"
```

## Example commands for using dotnet-pgo
- Given the etlfile jittrace.etl produced from perfview collect, create a matching jittrace file named jitdata.jittrace based on the data in the process named jittracetest that ran during collection of the etw data. While processing, print out all of the events processed, and warnings for methods which could not be processed.
```
H:\git\jittrace\src\Tools\dotnet-pgo\bin\Debug\netcoreapp3.0\dotnet-pgo.exe --trace-file  jittracewithlog.etl --process-name jittracetest --output-file-name withlog.jittrace --pgo-file-type jittrace --display-processed-events true
```
