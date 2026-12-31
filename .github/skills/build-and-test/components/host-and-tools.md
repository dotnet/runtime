# Host, Tools, and Build Tasks

Covers `src/native/corehost/`, `src/installer/`, `src/tools`, `src/native/managed`, and
`src/tasks`. Check the [baseline for your component](../SKILL.md#baseline-sentinels) first.

## Host

**Build:** `./build.sh host -rc release -lc release`

**Test:** `./build.sh host.tests -rc release -lc release -test`

## Managed ILAssembler

For changes under `src/tools/ilasm/**`, including the managed library, CLI, tests,
targeting, or polyfills, use the focused subset rather than the general Tools baseline.

**Build:** `./build.sh tools.ilasm`

**Test:** `./build.sh tools.ilasm -test`

On Windows, use `.\build.cmd tools.ilasm` and `.\build.cmd tools.ilasm -test`.
The subset selects the ILAssembler library, CLI, package project, and test projects.

## Managed ILDisassembler

For changes under `src/tools/ildasm/**`, use the dedicated subset for the library,
CLI, package project, and tests.

**Build:** `./build.sh tools.ildasm`

**Test:** `./build.sh tools.ildasm -test`

On Windows, use `.\build.cmd tools.ildasm` and `.\build.cmd tools.ildasm -test`.
The round-trip tests use ILAssembler via a project reference, so they don't
require a separate `tools.ilasm` build.

## Tools

**Build:** `./build.sh tools+tools.ilasm`

**Test:** `./build.sh tools+tools.ilasm+tools.illinktests+tools.cdactests -test`

Use the focused commands above for changes limited to one managed IL tool.

## Build Tasks

**Build:** `./build.sh tasks`

No baseline is required — this is self-contained. If you go on to consume the tasks from a
workflow that does need one (e.g. libraries tests), apply that workflow's sentinel instead.

## Reference

- [Host Tests](/docs/workflow/testing/host/testing.md)
