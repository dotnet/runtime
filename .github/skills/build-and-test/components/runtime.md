# CoreCLR

Covering `src/coreclr/`. Confirm the component's
[baseline sentinel](../SKILL.md#baseline-sentinels) first.

## Rebuilding after an edit

The JIT, crossgen2, ILC and CoreLib are each copied to several directories under `artifacts/`. A
subset refreshes only some of the copies and exits 0 either way, so a successful build doesn't mean
that the code you run contains your edit. Build every subset in the row, with the same `-os`,
`-arch`, `-rc` and `-lc` as the baseline. With a warm tree this usually takes about a minute or less.

| Edited | Subsets |
|--------|---------|
| JIT (`src/coreclr/jit`) | `clr.jit+clr.tools` |
| JIT, using a native build's crossgen2 to target another architecture | `clr.alljits+clr.tools` |
| JIT-EE interface (`src/coreclr/inc/cor*.h`, `jiteeversionguid.h`), including after a merge | `clr.runtime+clr.jit+clr.tools+clr.nativecorelib` |
| crossgen2 or ILC (`src/coreclr/tools/aot`, `src/coreclr/tools/Common`) | `clr.tools` |
| VM, GC, interpreter | `clr.runtime` |
| System.Private.CoreLib | `clr.corelib+clr.nativecorelib` |

These rows also apply to `-os browser` and `-os wasi`. Then refresh what you run:

| Running | Also needed |
|---------|-------------|
| crossgen2 or ILC directly | Nothing. Under `artifacts/bin/coreclr/<OS>.<arch>.<config>/`, use `crossgen2-published/` or `ilc-published/`. For Browser/WASI, use `<build arch>/crossgen2/` or `<build arch>/ilc/`. |
| CoreLib code compiled by the edited JIT or crossgen2 | Add `clr.nativecorelib` |
| Library tests or `testhost` | Add `libs.pretest` |
| Anything in Core_Root | `src/tests/build.sh -generatelayoutonly <arch> <config> -os <OS>` after the build |
| Tests with `RunCrossGen2=1` | Regenerate Core_Root, then delete the tests' `IL-CG2` directories, which cache compiled images. If you used `WholeProgramCompositeBuildMode`, delete the tests' output directories and rebuild the tests instead; it also leaves a copy of CoreLib there. |

- **Don't copy binaries between output directories or run `ninja` directly.** crossgen2 has to match
  its JIT and jitinterface libraries, and copies are easy to miss.
- **Don't mix configurations.** Debug, Checked and Release runtimes have different layouts.
  `testhost` is named for the libraries configuration but contains whichever runtime was built last.
- **Check for a stale build before investigating a surprising result**, such as a fix with no effect
  or every method failing to compile. Compare the hash of the file you run with the one in
  `artifacts/bin/coreclr/<OS>.<arch>.<config>/` (`<build arch>/` below it for the Browser/WASI JIT).
- `src/tests/run.sh` warns about `STALE` files. Running `corerun` or a test's own script doesn't.

## Testing

**Test:** `cd src/tests && ./build.sh && ./run.sh`

For building or running an individual runtime test, see [`runtime-tests.md`](runtime-tests.md).

## Reference

- [Build CoreCLR](/docs/workflow/building/coreclr/README.md) · [Test CoreCLR](/docs/workflow/testing/coreclr/testing.md)
- [Debug crossgen2 and ILC](/docs/workflow/debugging/coreclr/debugging-aot-compilers.md)
