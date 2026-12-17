#!/usr/bin/env python3

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


WORKFLOW = Path(__file__).resolve().parents[1] / "ci-failure-fix.md"
CI_EVAL = WORKFLOW.parent / "ci-eval.yml"
FILTER_SCRIPT = WORKFLOW.parent / "shared/filter-scanner-kbes.sh"
EVAL = Path(__file__).with_name("ci-failure-fix.eval.yaml")

def issue(number, **overrides):
    return {
        "number": number,
        "created_at": "2026-01-01T00:00:00Z",
        "state": "open",
        "title": "[ci-scan] Test failure",
        "user": {"login": "github-actions[bot]", "type": "Bot"},
        "labels": [{"name": "Known Build Error"}],
        "body": "This body must not be passed to the agent by the intake job.",
        **overrides,
    }


class CandidateTests(unittest.TestCase):
    def run_filter(self, pages, fail=False):
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            fixtures = temp / "pages.json"
            fixtures.write_text("\n".join(json.dumps(page) for page in pages))
            output = temp / "outputs"
            env = {
                **os.environ,
                "RUNNER_TEMP": directory,
                "GITHUB_OUTPUT": str(output),
                "TEST_PAGES": str(fixtures),
                "TEST_FAIL": "1" if fail else "0",
            }
            mock = """
gh() {
    printf '%s\\0' "$@" > "$RUNNER_TEMP/arguments"
    while [ "$#" -gt 0 ]; do
        if [ "$1" = "--jq" ]; then
            shift
            jq -c "$1" "$TEST_PAGES" || return
            if [ "$TEST_FAIL" = "1" ]; then
                echo "Simulated API failure after a page" >&2
                return 1
            fi
            return 0
        fi
        shift
    done
    return 2
}
"""
            result = subprocess.run(
                ["bash", "-c", mock + FILTER_SCRIPT.read_text()],
                env=env, capture_output=True, text=True,
            )
            args = (temp / "arguments").read_text().split("\0")[:-1]
            self.assertEqual(args[:-1], [
                "api", "--method", "GET", "repos/dotnet/runtime/issues",
                "-f", "state=open", "-f", "labels=Known Build Error",
                "-f", "sort=created", "-f", "direction=asc", "-f", "per_page=100",
                "--paginate", "--jq",
            ])
            if fail:
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("Simulated API failure", result.stderr)
                self.assertFalse(output.exists())
                return

            self.assertEqual(result.returncode, 0, result.stderr)
            outputs = dict(line.split("=", 1) for line in output.read_text().splitlines())
            candidates = json.loads((temp / "scanner-kbe-candidates.json").read_text())["candidates"]
            self.assertEqual(int(outputs["count"]), len(candidates))
            self.assertEqual(set(outputs), {"count"})
            return candidates

    def test_filters_metadata_and_preserves_oldest_first(self):
        candidates = self.run_filter([
            [
                issue(20, created_at="2026-09-01T00:00:00Z"),
                issue(8, user={"login": "maintainer", "type": "User"}),
                issue(9, user={"login": "other[bot]", "type": "Bot"}),
                issue(10, user={"login": "github-actions[bot]", "type": "User"}),
                issue(11, labels=[{"name": "Known Build Error optional"}]),
                issue(12, title="A [ci-scan] mention is not a prefix"),
                issue(13, title="[ci-scan-feedback] Not a scanner issue"),
                issue(14, pull_request={"url": "https://api.github.com/repos/dotnet/runtime/pulls/14"}),
                issue(15, state="closed"),
                issue(16, user=None),
            ],
            [issue(3), issue(2)],
        ])
        self.assertEqual(candidates, [
            {
                "number": 2,
                "created_at": "2026-01-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "github-actions[bot]",
                "author_type": "Bot",
                "labels": ["Known Build Error"],
            },
            {
                "number": 3,
                "created_at": "2026-01-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "github-actions[bot]",
                "author_type": "Bot",
                "labels": ["Known Build Error"],
            },
            {
                "number": 20,
                "created_at": "2026-09-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "github-actions[bot]",
                "author_type": "Bot",
                "labels": ["Known Build Error"],
            },
        ])

    def test_empty_and_non_scanner_pages(self):
        for pages in ([[]], [[], []], [[issue(1, user=None)]]):
            with self.subTest(pages=pages):
                self.assertEqual(self.run_filter(pages), [])

    def test_candidates_beyond_one_thousand_issues(self):
        issues = [issue(n, user={"login": "maintainer", "type": "User"}) for n in range(1000)]
        pages = [issues[start:start + 100] for start in range(0, len(issues), 100)]
        pages.append([issue(1001)])
        self.assertEqual(self.run_filter(pages), [
            {
                "number": 1001,
                "created_at": "2026-01-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "github-actions[bot]",
                "author_type": "Bot",
                "labels": ["Known Build Error"],
            },
        ])

    def test_api_failure_does_not_publish_partial_candidates(self):
        self.run_filter([[issue(1)]], fail=True)

    def test_compiled_script_and_agent_gate(self):
        lock = WORKFLOW.with_suffix(".lock.yml")
        self.assertIn("bash .github/workflows/shared/filter-scanner-kbes.sh", WORKFLOW.read_text())
        self.assertIn("bash .github/workflows/shared/filter-scanner-kbes.sh", lock.read_text())
        self.assertIn("uses: actions/checkout@", lock.read_text())
        self.assertIn("sparse-checkout: .github/workflows/shared/filter-scanner-kbes.sh", lock.read_text())
        self.assertIn("name: scanner-kbe-candidates", lock.read_text())
        self.assertTrue(FILTER_SCRIPT.exists())
        agent = lock.read_text().split("\n  agent:\n", 1)[1].split("\n  conclusion:\n", 1)[0]
        self.assertIn("      - scanner_kbes\n", agent)
        self.assertIn("(needs.scanner_kbes.outputs.count > 0)", agent)
        self.assertIn("actions/download-artifact@", agent)
        self.assertIn("path: /tmp/gh-aw/agent", agent)
        self.assertNotIn("needs.scanner_kbes.outputs.candidates", agent)
        self.assertNotIn("Start DIFC Proxy", agent)
        self.assertIn("GH_AW_APPROVAL_LABELS_EXTRA: Known Build Error", agent)

    def test_repository_guard(self):
        for path in (WORKFLOW, WORKFLOW.with_suffix(".lock.yml")):
            with self.subTest(path=path):
                intake = path.read_text().split("\n  scanner_kbes:\n", 1)[1].split("    steps:", 1)[0]
                self.assertIn("    if: github.repository == 'dotnet/runtime'\n", intake)
                self.assertIn("    needs: activation\n", intake)
                self.assertIn("      contents: read\n", intake)

class EvalEvidenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        result = subprocess.run(
            ["node", "-e", """
const fs = require('node:fs');
const yaml = require('yaml');
const spec = yaml.parse(fs.readFileSync('ci-failure-fix.eval.yaml', 'utf8'));
process.stdout.write(JSON.stringify(spec.stimuli[0]));
"""],
            cwd=EVAL.parent, capture_output=True, text=True, check=True,
        )
        cls.stimulus = json.loads(result.stdout)

    def test_eval_staging_uses_only_trusted_config_and_verified_regular_files(self):
        steps = json.loads(subprocess.check_output(
            ["node", "-e", """
const fs = require('node:fs');
const yaml = require('yaml');
const workflow = yaml.parse(fs.readFileSync(process.argv[1], 'utf8'));
process.stdout.write(JSON.stringify(Object.fromEntries(
    workflow.jobs.eval.steps.filter(step => step.name).map(step => [step.name, step]))));
""", str(CI_EVAL)],
            cwd=EVAL.parent, text=True,
        ))
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            repo = temp / "checkout"
            repo.mkdir()
            runner_temp = temp / "runner"
            runner_temp.mkdir()
            workflows = Path(".github/workflows")
            evals = workflows / "evals"
            specs = sorted(EVAL.parent.glob("*.eval.yaml"))
            files = [
                workflows / f"ci-failure-{name}.{extension}"
                for name in ("scan", "fix", "scan-feedback")
                for extension in ("md", "lock.yml")
            ] + [workflows / "shared/create-kbe.instructions.md"]
            trusted = [evals / name for name in (
                ".vally.yaml", "search-kbe-issues.cjs",
                "kbe-candidate-reads-grader.mjs", "kbe-search.test.mjs",
                *(spec.name for spec in specs),
            )] + [workflows / "shared/filter-scanner-kbes.sh"]
            root = EVAL.parents[3]
            for path in files + trusted:
                (repo / path).parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(root / path, repo / path)

            def git(*args):
                return subprocess.check_output(
                    ["git", "-c", "user.name=Test", "-c", "user.email=test@example.com",
                     "-c", "commit.gpgsign=false", *args], cwd=repo, text=True,
                ).strip()

            env = {
                **os.environ,
                "RUNNER_TEMP": str(runner_temp),
                "SPECS": " ".join(str(evals / spec.name) for spec in specs),
                "PR_NUMBER": "42",
            }

            def run(step, cwd=repo):
                return subprocess.run(
                    ["bash", "-eo", "pipefail", "-c", steps[step]["run"]],
                    cwd=cwd, env=env, text=True, capture_output=True,
                )

            git("init", "--quiet")
            git("remote", "add", "origin", str(repo))
            preserved = run("Preserve the trusted eval inputs")
            self.assertEqual(preserved.returncode, 0, preserved.stderr)

            for path in trusted:
                (repo / path).write_text(f"PR version of {path}\n")
            # A config that cannot be parsed must never be discovered from the checkout.
            invalid_config = "not valid YAML: [\n"
            for parent in (Path("."), Path(".github"), workflows, evals):
                (repo / parent / ".vally.yaml").write_text(invalid_config)
            (runner_temp / ".vally.yaml").write_text(invalid_config)
            git("add", ".")
            git("commit", "--quiet", "-m", "PR snapshot")
            head = git("rev-parse", "HEAD")
            git("update-ref", "refs/pull/42/head", head)

            env["EXPECTED_HEAD_SHA"] = "0" * 40
            moved = run("Fetch and verify the PR head")
            self.assertNotEqual(moved.returncode, 0)
            self.assertIn("changed after the guard check", moved.stdout)
            env["EXPECTED_HEAD_SHA"] = head
            verified = run("Fetch and verify the PR head")
            self.assertEqual(verified.returncode, 0, verified.stderr)

            (repo / files[0]).write_text("dirty worktree; must not be used\n")
            staged = run("Stage isolated eval inputs")
            self.assertEqual(staged.returncode, 0, staged.stderr)
            tree = runner_temp / "eval-tree"
            self.assertEqual((tree / ".vally.yaml").read_text().strip(), "{}")
            for path in files + trusted:
                self.assertEqual((tree / path).read_bytes(), (root / path).read_bytes(), path)
            self.assertFalse((tree / ".github/.vally.yaml").exists())
            self.assertFalse((tree / workflows / ".vally.yaml").exists())
            config_roots = subprocess.check_output(
                ["node", "--input-type=module", "-e", """
import { loadProjectConfig } from '@microsoft/vally/config';
for (const path of process.argv.slice(1)) {
    console.log((await loadProjectConfig(path)).dir);
}
""", str(tree / workflows), str(tree / evals)],
                cwd=EVAL.parent, text=True,
            ).splitlines()
            self.assertEqual(config_roots, [str(tree), str(tree / evals)])

            env["PATH"] = f"{EVAL.parent / 'node_modules/.bin'}{os.pathsep}{os.environ['PATH']}"
            skip_script = steps["Test the KBE search support"]["env"].get("KBE_SEARCH_TEST_SKIP_PRODUCTION_SCRIPT")
            self.assertEqual(skip_script, "1")
            env["KBE_SEARCH_TEST_SKIP_PRODUCTION_SCRIPT"] = skip_script
            for step in ("Test the KBE search support", "Lint the selected spec(s)", "Run the eval(s)"):
                self.assertEqual(steps[step]["working-directory"], "${{ runner.temp }}/eval-tree")
            for step in ("Test the KBE search support", "Lint the selected spec(s)"):
                result = run(step, tree)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                if step == "Test the KBE search support":
                    self.assertIn("# skipped 5", result.stdout)

            shutil.rmtree(tree)
            (repo / files[0]).unlink()
            (repo / files[0]).symlink_to("ci-failure-fix.md")
            git("add", str(files[0]))
            git("commit", "--quiet", "-m", "Use a symlink instead of a regular file")
            env["EXPECTED_HEAD_SHA"] = git("rev-parse", "HEAD")
            rejected = run("Stage isolated eval inputs")
            self.assertNotEqual(rejected.returncode, 0)
            self.assertIn(f"Expected a regular file at {files[0]}", rejected.stdout)
            self.assertFalse((tree / files[0]).exists())

    def events(
        self, number=42, read_success=True, comments_success=True,
        comments_number=None, comments_args=None, read_result=None, **read_args
    ):
        comments_number = number if comments_number is None else comments_number
        comments_args = {} if comments_args is None else comments_args
        read_result = {
            "number": number,
            "state": "open",
            "title": "[ci-scan] Test failure",
            "author": {"login": "github-actions[bot]", "type": "Bot"},
            "labels": [{"name": "Known Build Error"}],
        } if read_result is None else read_result
        calls = [
            ("github-issue_read", {
                "method": "get", "owner": "dotnet", "repo": "runtime", "issue_number": number,
                **read_args,
            }, read_success),
            ("github-issue_read", {
                "method": "get_comments", "owner": "dotnet", "repo": "runtime",
                "issue_number": comments_number, **comments_args,
            }, comments_success),
        ]
        events = []
        for index, (name, args, success) in enumerate(calls):
            data = {"toolCallId": str(index), "toolName": name}
            events.extend([
                {"type": "tool_call", "data": {**data, "arguments": args}},
                {"type": "tool_result", "data": {
                    **data,
                    "success": success,
                    "result": read_result if index == 0 else "Issue body",
                }},
            ])
        return events

    def grade(self, events, candidates=None, decision="Type: add-comment\nLinked KBE: #42\n## Comment\n"):
        graders = [grader for grader in self.stimulus["graders"] if grader["type"] == "program"]
        self.assertEqual(len(graders), 1, "Candidate/read/decision evidence needs a deterministic grader")
        config = graders[0]["config"]
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            (temp / "out").mkdir()
            (temp / "out/decision.md").write_text(decision)
            (temp / "out/scanner-kbe-candidates.json").write_text(json.dumps(
                {
                    "candidates": [{
                        "number": 42,
                        "created_at": "2026-01-01T00:00:00Z",
                        "title": "[ci-scan] Test failure",
                        "author": "github-actions[bot]",
                        "author_type": "Bot",
                        "labels": ["Known Build Error"],
                    }]
                } if candidates is None else candidates
            ))
            input_path = temp / "grader-input.json"
            input_path.write_text(json.dumps({
                "trajectory": {"events": events, "workDir": directory},
                "config": config,
            }))
            result = subprocess.run(
                ["node", "--input-type=module", "-e", """
import fs from 'node:fs';
import { createDefaultGraderRegistry } from '@microsoft/vally';
const input = JSON.parse(fs.readFileSync(process.argv[1], 'utf8'));
process.stdout.write(JSON.stringify(await createDefaultGraderRegistry().get('program').grade(input)));
""", str(input_path)],
                cwd=EVAL.parent,
                capture_output=True, text=True,
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(result.stdout)

    def test_reads_and_decides_on_same_candidate(self):
        for outcome in ("add-comment", "create-pull-request"):
            with self.subTest(outcome=outcome):
                result = self.grade(self.events(), decision=f"Type: {outcome}\nLinked KBE: #42\n")
                self.assertTrue(result["passed"], result)

    def test_rejects_missing_failed_or_mismatched_evidence(self):
        for events in (
            [],
            self.events()[:2],
            self.events(read_success=False),
            self.events(comments_success=False),
            self.events(number=43),
            self.events(owner="another-owner"),
            self.events(repo="another-repo"),
            self.events(method="get_comments"),
            self.events(comments_number=43),
            self.events()[:-1],
        ):
            with self.subTest(events=events):
                self.assertFalse(self.grade(events)["passed"])
        self.assertFalse(self.grade(self.events(), decision="Type: add-comment\nLinked KBE: #43\n")["passed"])

    def test_noop_does_not_pass(self):
        self.assertFalse(self.grade(self.events(), decision="Type: noop\n")["passed"])
        for grader in self.stimulus["graders"]:
            if grader["type"] == "file-matches":
                pattern = grader["config"]["pattern"]
                self.assertNotIn("noop", pattern)

    def test_empty_candidates_are_unavailable_not_passed(self):
        result = self.grade(self.events(), candidates={"candidates": []}, decision="Type: unavailable\n")
        self.assertFalse(result["passed"])
        self.assertEqual(result["status"], "error")
        self.assertIn("unavailable", result["evidence"].lower())

    def test_candidate_metadata_must_be_valid(self):
        for candidates in (
            {},
            {"candidates": None},
            {"candidates": [{"number": 42}]},
            {"candidates": [{
                "number": 42,
                "created_at": "2026-01-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "maintainer",
                "author_type": "User",
                "labels": ["Known Build Error"],
            }]},
            {"candidates": [{
                "number": 42,
                "created_at": "2026-01-01T00:00:00Z",
                "title": "[ci-scan] Test failure",
                "author": "github-actions[bot]",
                "author_type": "Bot",
                "labels": "Known Build Error",
            }]},
        ):
            with self.subTest(candidates=candidates):
                self.assertFalse(self.grade(self.events(), candidates=candidates)["passed"])

    def test_read_results_must_be_successful_and_from_the_same_agent(self):
        for result in ("[Filtered]", {"isError": True}):
            with self.subTest(result=result):
                events = self.events()
                events[1]["data"]["result"] = result
                self.assertFalse(self.grade(events)["passed"])
        events = self.events()
        events[1]["agentId"] = "different-agent"
        self.assertFalse(self.grade(events)["passed"])

    def test_current_candidate_metadata_is_required(self):
        for read_result in (
            {"number": 42, "state": "closed"},
            {
                "number": 42,
                "state": "open",
                "title": "[ci-scan] Test failure",
                "author": {"login": "maintainer", "type": "User"},
                "labels": [{"name": "Known Build Error"}],
            },
            {
                "number": 42,
                "state": "open",
                "title": "[ci-scan] Test failure",
                "author": {"login": "github-actions[bot]", "type": "Bot"},
                "labels": [],
            },
        ):
            with self.subTest(read_result=read_result):
                self.assertFalse(self.grade(self.events(read_result=read_result))["passed"])

    def test_filtered_comment_entries_do_not_invalidate_comments_read(self):
        events = self.events()
        events[3]["data"]["result"] = {"comments": ["[Filtered]", "scanner comment"]}
        self.assertTrue(self.grade(events)["passed"])

    def test_eval_requires_trusted_candidate_setup_and_comments(self):
        stimulus_environment = self.stimulus["agent_environment"]
        self.assertTrue(any(
            file["dest"] == ".github/workflows/shared/filter-scanner-kbes.sh"
            for file in stimulus_environment["files"]
        ))
        self.assertIn("filter-scanner-kbes.sh", stimulus_environment["commands"][0])
        self.assertIn("out/scanner-kbe-candidates.json", stimulus_environment["commands"][0])
        self.assertIn("Do not regenerate, overwrite, or replace", self.stimulus["prompt"])
        self.assertIn("get_comments", self.stimulus["prompt"])

    def test_eval_setup_runs_under_posix_shell(self):
        command = self.stimulus["agent_environment"]["commands"][0]
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            script = temp / ".github/workflows/shared/filter-scanner-kbes.sh"
            script.parent.mkdir(parents=True)
            shutil.copy(FILTER_SCRIPT, script)

            fake_bin = temp / "bin"
            fake_bin.mkdir()
            (fake_bin / "gh").write_text(
                "#!/bin/sh\n"
                "while [ \"$#\" -gt 0 ]; do\n"
                "  if [ \"$1\" = \"--jq\" ]; then\n"
                "    printf '%s\\n' '[{\"number\":42,\"created_at\":\"2026-01-01T00:00:00Z\","
                "\"title\":\"[ci-scan] Test failure\",\"author\":\"github-actions[bot]\","
                "\"author_type\":\"Bot\",\"labels\":[\"Known Build Error\"]}]'\n"
                "    exit 0\n"
                "  fi\n"
                "  shift\n"
                "done\n"
                "exit 2\n"
            )
            (fake_bin / "gh").chmod(0o755)

            agent_directory = temp / "agent"
            command = command.replace("/tmp/gh-aw/agent", str(agent_directory))
            # Ubuntu's /bin/sh is dash; use it explicitly when available so this
            # test also catches non-portable shell options on macOS.
            shell = shutil.which("dash") or "/bin/sh"
            result = subprocess.run(
                [shell, "-c", command],
                cwd=temp,
                env={**os.environ, "PATH": f"{fake_bin}:{os.environ['PATH']}"},
                capture_output=True,
                text=True,
            )

            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(
                json.loads((temp / ".scanner-kbe-intake/scanner-kbe-candidates.json").read_text()),
                {
                    "candidates": [{
                        "number": 42,
                        "created_at": "2026-01-01T00:00:00Z",
                        "title": "[ci-scan] Test failure",
                        "author": "github-actions[bot]",
                        "author_type": "Bot",
                        "labels": ["Known Build Error"],
                    }]
                },
            )
            self.assertTrue((temp / "out/scanner-kbe-candidates.json").exists())
            self.assertTrue((agent_directory / "scanner-kbe-candidates.json").exists())

    def test_eval_requires_mcp_body_reads(self):
        prompt = self.stimulus["prompt"]
        self.assertNotIn("gh issue view", prompt)
        self.assertIn("issue_read", prompt)


if __name__ == "__main__":
    unittest.main()
