---
applyTo: "src/libraries/System.Numerics.Tensors/**"
---

# System.Numerics.Tensors — Folder-Specific Guidance

- Load the `tensors` skill, plus `vectorization` for operator `Invoke` overloads and `floating-point` for floating-point element semantics.
- `TensorPrimitives` operations follow the existing `Invoke*` + operator-struct pattern; scalar and
  every vector-width path must meet the operation's contract. IEEE min/max propagates NaN and orders
  signed zero; element-wise `*Number` selects the number over NaN. Platform-variation remarks do not
  waive these rules.
- `TensorPrimitives.Clamp` uses `Min(Max(x, min), max)` for supported vector element types and `Half`,
  including scalar execution without acceleration; other types use `T.Clamp` validation.
- `TensorPrimitives` reductions can reorder arithmetic. Tensor value reductions preserve logical
  scalar order; do not dismiss order-dependent tensor failures as expected vector rounding.
- Validate tensor shape, strides, overlap, and destination compatibility before writes. Trailing-axis
  broadcasting can discard leading singleton padding; default rank-zero empties compute as shape
  `[0]`, not a scalar. Preserve native-sized counts and non-dense logical traversal.
- The package also builds for `netstandard2.0` and .NET Framework; code outside `netcore/` must compile without .NET-only APIs.
