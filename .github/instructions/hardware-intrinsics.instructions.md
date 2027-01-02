---
applyTo: "src/libraries/System.Private.CoreLib/src/System/Runtime/Intrinsics/**,src/libraries/System.Runtime.Intrinsics/**,src/tests/JIT/HardwareIntrinsics/**,src/tests/Common/GenerateHWIntrinsicTests/**,src/coreclr/jit/hwintrinsic*,src/coreclr/jit/simd*,src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt,src/mono/mono/mini/simd-intrinsics.c,src/mono/mono/mini/simd-methods.h"
---

# Hardware Intrinsics — Folder-Specific Guidance

- Load the `vectorization` skill and follow [`hardware-intrinsics-api-guidelines.md`](/docs/coding-guidelines/hardware-intrinsics-api-guidelines.md); load `floating-point` for floating-point element semantics.
- Public ISA API changes require matching managed and `PlatformNotSupported` surfaces, reference
  declarations, tests, and JIT support. Reuse shared JIT entries where appropriate; managed
  compositions do not require a new table entry.
- Cross-platform `Vector64/128/256/512` APIs must meet the same contract on every platform and in the
  software fallback. `Min`/`Max` propagate NaN and order signed zero; `*Number` selects the number
  over NaN. Do not apply ISA-specific or `*Native` behavior to the portable operations.
- Correctly rounded element-wise operations match scalar results; `MultiplyAddEstimate` can be fused
  or unfused. Portable floating-to-integer conversions saturate and map NaN to zero; only `Native`
  conversions permit platform-specific overflow/NaN results.
- `Native`/`Estimate` variation does not permit direct/indirect or ReadyToRun/JIT-tier disagreement
  within one process. Preserve negative ISA dependencies when ISA absence selects a different result.
- Verify the actual runtime's `IsSupported` and `IsHardwareAccelerated` results. CoreCLR feature groups
  and vector-width policy affect those results; CPU capability alone is not sufficient.
- Preserve each operand's width and addressing units. Byte-offset gather/scatter operations must not
  inherit element-index scaling; check the managed self-call, lowering, and test oracle together.
