Both approaches replace the current single-range model in BuildFuncIntervals, where each local's interval is the smallest [start, end] that covers every point where it is live. Wasm makes the allocation problem simpler than on a real CPU: there's no spilling, and Wasm locals are effectively unlimited. Each tracked local gets one slot for the whole funclet, so the only goal is to use as few slots as possible, with low indices for the busiest locals.

## Liveness based graph coloring

Option 2: Liveness-based graph coloring (my recommendation)

Build an interference graph directly from liveness, then color it greedily.

1. Build the graph. For each block, start with live-out ∩ candidates, then walk the nodes backward.
   • At a def of v: make v interfere with every local currently live, then remove v from the live set.
   • At a use: add the local to the live set.
This is Chaitin's rule. It handles dead stores correctly because the def still conflicts with whatever is live, which is the case your earlier dead-store commit had to patch.

2. Store the graph as one bitset per tracked local. Tracking is capped at about 1,024 locals, so the matrix stays at or below about 128 KB.
3. Color greedily. Visit locals in order of weighted reference count, descending. Give each one the lowest slot of its Wasm type that no neighbor already holds. Pre-assign ABI parameters, SP, and FP first.

• Pros:
  • Precise.
  • Simpler than managing range lists.
  • Visiting hot locals first gives them low indices, which also fixes the one-byte versus two-byte index problem.
• Cons:
  • Greedy coloring isn't guaranteed to be optimal, because this interference graph isn't an interval graph. In practice it should land close to the maximum pressure; for ConvExprToLinqInContext that pressure is about 13.

Subtleties for either option

• Multiply-used locals: for LCL_VAR nodes marked MultiplyUsed, the real last use is at the consumer node, not the LCL_VAR node. The current code already extends the interval for this case, and the backward walk must do the same.
• Copy coalescing (optional): for a store like v = LCL_VAR w, skip the v–w edge so the two locals can share a slot.
• Temporaries: they currently get their own slots after the intervals. They could later be colored with the same graph.
• Funclets: these need no change. Liveness is already per funclet, and locals live into handlers are already excluded.

### Saving memory
Simpler alternative: no remapping or adjacency lists

• Give each candidate a VARSET row of the locals it interferes with.
• Give each slot a VARSET of the locals already assigned to it.
• A local can take a slot if its row and the slot's set share no locals, which VarSetOps::IsEmptyIntersection checks.
• The trade-off is memory: about 128 KB for the 170814 root function (n × tracked count = 1,016 × 1,024 bits), but only about 1.3 KB for a funclet with 10 locals.
• It's less code, and probing a slot takes only tracked count ÷ 64 word operations.

I'd start with the VARSET alternative for simplicity. I'd switch to the triangular matrix with adjacency lists only if throughput or memory measurements (for example, a SuperPMI tpdiff) show it's needed.