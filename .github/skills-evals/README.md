# Core-area guidance evaluations

These [Vally](https://microsoft.github.io/vally/) scenarios exercise review, triage, API-bar, and
coverage decisions. The main experiment compares the same model without an explicitly supplied
project skill (`baseline`), with the matching skill available for discovery (`skilled`), with that
skill available and an `AGENTS.md` instruction to invoke it (`explicit`), and with the skill contents
supplied as workspace instructions (`supplied`). `explicit` models an explicit workspace instruction,
not a user message. `generate-user-requested.mjs` derives a direct-request suite from the same
scenarios: each prompt is prefixed with a user request to invoke the matching skill, graders are
unchanged, and the `requested` variant reuses the `skilled` environment. Report skill activation
from trajectories separately from outcome scores.
The separate `area-experiment.yaml` registers `floating-point` in every variant and omits the global
`.github/copilot-instructions.md`, which would independently tell the agent to invoke `floating-point`.
Only the availability or delivery of `area-guidance` varies. The routed-skill grader checks for native
activation of `floating-point` or the full text of its staged `SKILL.md` in successful tool output.
Partial reads and filename matches are not enough. This is separate from semantic answer grading and
does not prove an individual agent loaded `floating-point` because of `area-guidance`; the baseline
can discover it independently. All variants in an experiment receive the same selected sources,
guidelines, and path-scoped instructions; the Copilot runtime may still supply built-in skills.
The supplied variant uses an `AGENTS.md` fixture, not native activation of the skill under test.

With Node.js 22.12 or later and npm installed, install the existing workflow eval toolchain. For a
comparison, copy the evals, skills, and fixture sources into a separate snapshot, then run from that
snapshot in PowerShell:

```powershell
npm ci --prefix .github\workflows\evals
$vally = (Resolve-Path .github\workflows\evals\node_modules\.bin\vally.cmd).Path
Set-Location <snapshot-directory>
& $vally experiment run .github\skills-evals\experiment.yaml --param MODEL=gpt-6-luna --param JUDGE_MODEL=gpt-6.1-sol --output-dir artifacts\skills-evals
& $vally experiment run .github\skills-evals\area-experiment.yaml --param MODEL=gpt-6-luna --param JUDGE_MODEL=gpt-6.1-sol --output-dir artifacts\skills-evals
node .github\skills-evals\generate-user-requested.mjs artifacts\user-requested --tool-dir <repository-root>\.github\workflows\evals
& $vally experiment run artifacts\user-requested\experiment.yaml --variant requested --param MODEL=gpt-6-luna --param JUDGE_MODEL=gpt-6.1-sol --output-dir artifacts\skills-evals
& $vally experiment run artifacts\user-requested\area-experiment.yaml --variant requested --param MODEL=gpt-6-luna --param JUDGE_MODEL=gpt-6.1-sol --output-dir artifacts\skills-evals
& $vally compare <main-experiment-output-directory> --judge-model gpt-6.1-sol
```

Use the timestamped output directory from either main experiment for `vally compare`, not a
`--variant requested` run, which contains no baseline. Set `MODEL`, `JUDGE_MODEL`, and the comparison
judge to available models. Use
`--eval-filter numerics/eval.yaml` to select one skill, `--variant explicit` to run one variant, and
`--param RUNS=3` for repeated trials. The
setup commands require `node` on `PATH`. Each stimulus is graded for a nonempty answer and against
its semantic rubric; inspect trajectories and judge evidence rather than treating scores as proof.
The supplied variant measures answers with the content as workspace instructions, not whether the
agent invoked a skill. The explicit variant requests the skill in a workspace instruction because
variants cannot change stimulus prompts; check skill activation in its trajectories. The generated
direct-request suite measures a user request on the same scenarios without a workspace instruction.
To compare it with `baseline` and `skilled`, use saved outcome scores in each variant's
`results.jsonl`. Match by scenario with the same model, judge, revision, and trial counts; the
requested prompt has an added user instruction but the graders are unchanged. These scenarios do not
evaluate native custom-agent registration or prove automatic skill routing, and the staged sources
are not a full repository checkout.

Vally's local executor is not a filesystem sandbox: inspect trajectories for
reads outside the staged trial workspace, including the snapshot and live checkout, before treating
results as isolated. Trials also have network access and may fetch the public documentation the
skills link to, or live repository sources; inspect web fetches as well, and keep facts that rubrics
depend on in the staged repository files. Run `node --test .github\skills-evals\routed-skill.test.mjs` to check the routed
skill grader's activation and full, partial, and failed read cases.
