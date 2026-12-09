# Native compiler cache

Set `USE_SCCACHE=true` in the environment before running the build scripts to
cache native C and C++ compilations with [sccache](https://github.com/mozilla/sccache).
Install sccache separately and make it available on `PATH`.

To use another compatible executable, set `SCCACHE_EXECUTABLE` to its name or
full path as well. This variable has no effect unless `USE_SCCACHE` is `true`.

For example, on Unix:

```sh
export USE_SCCACHE=true
export SCCACHE_EXECUTABLE=/path/to/cache-tool
./build.sh clr
```

In Windows PowerShell:

```powershell
$env:USE_SCCACHE = 'true'
$env:SCCACHE_EXECUTABLE = 'C:\path to\cache-tool.exe'
.\build.cmd clr
```

On Windows, caching requires the Ninja generator (the default), not `-msbuild`.
Cache-enabled MSVC builds embed debug information in object files rather than
using a shared compiler PDB. sccache does not cache MSVC compilations that use
precompiled headers. On macOS, the build uses a wrapper to adapt
precompiled-header arguments before invoking the selected executable.

Reconfigure the native build after changing either environment variable; a
build that skips configuration continues using its previously configured launcher.
