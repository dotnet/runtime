# RyuJIT source architecture

This document describes the intended source boundaries for the incremental JIT modularization.
The directory moves are deliberately staged: a module boundary is introduced only when its
translation units, build registration, and include dependencies can be updated together.

## Current module roots

| Module | Responsibility | Current contents |
| --- | --- | --- |
| `core/cfg` | Control-flow graph algorithms and graph-level compiler infrastructure | `flowgraph.cpp` |
| `core/ir` | Shared IR metadata used by GenTree and value-number annotations | `valuenumtype.h` |
| `core/ssa` | SSA construction, SSA numbering, and rename state | `ssabuilder.h/.cpp`, `ssarenamestate.h/.cpp` |
| `analysis/dataflow` | Liveness and data-flow state computation | `liveness.cpp` |
| `analysis/known-bits` | Known-bit primitives and analysis | `knownbits.h`, `knownbitsanalysis.h/.cpp` |
| `analysis/scev` | Scalar-evolution representation, analysis, simplification, and interning | `scev.h`, `scev.cpp` |
| `analysis/value-numbering` | Value-number store, function table, and value-number computation | `valuenum.h`, `valuenumfuncs.h`, `valuenum.cpp` |
| `optimization/cse` | Common-subexpression elimination and its optimization heuristics | `optcse.h`, `optcse.cpp` |
| `optimization/loops` | Loop transformations built on CFG, SSA, and analysis results | `inductionvariableopts.cpp` |
| `optimization/range-checking` | Range-check elimination and range-check cloning | `rangecheck.h/.cpp`, `rangecheckcloning.h/.cpp` |

The remaining JIT translation units are still in the legacy directory. Their presence there is
intentional until their dependencies and build registration are migrated.

## Dependency direction

The intended dependency direction is:

```text
frontend
   |
   v
core (IR, CFG, SSA, compiler state)
   ^
   |
analysis --------------------+
   ^                         |
   |                         |
optimization ----------------+
   |
   v
machine-independent backend
   |
   v
target backends
```

Rules:

1. Core IR, CFG, and SSA code must not depend on optimization implementations.
2. Analysis modules may read core compiler state, but must not perform IR transformations.
3. Optimization modules may consume analysis results and mutate IR through established compiler APIs.
4. Target-specific register allocation, lowering, and code generation must remain behind explicit target boundaries.
5. Build registration is part of a module move. A source file is not considered migrated until the CMake source manifest and all direct include paths are updated.
6. Avoid broad umbrella headers between modules. Prefer forward declarations and narrow interfaces where practical.
7. Cache ownership and invalidation must be explicit whenever CFG, SSA, or IR mutation can invalidate an analysis result.
8. Module interfaces should include the allocator and IR primitives they actually use; they must not include `compiler.h` solely to obtain pointer declarations.

## Incremental migration plan

1. Continue reducing the dependency surface of the shared `compiler.h` header. SCEV now uses a forward declaration; Value Numbering no longer includes `compiler.h` from its own interface, and Range Check Cloning is included by its implementation rather than the global compiler header. The compiler still owns the ValueNumStore pointer and Value Numbering APIs, which need a separate state/API extraction.
2. Complete analysis-module moves and identify remaining shared IR metadata that must stay in the core layer.
3. Separate optimization passes by responsibility and make pass dependencies/invalidation explicit.
4. Introduce a machine-independent backend boundary, then isolate target-specific lowering, LSRA, and code generation.
5. Validate each stage with cross-architecture checked/release builds, JIT correctness tests, stress modes, and code-size/throughput comparisons.

This is a source-architecture migration, not a change to the JIT ABI or the managed execution
contract. The pass order and generated-code behavior must remain unchanged unless a separately
validated optimization intentionally changes them.
