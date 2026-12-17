import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { chmodSync, copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const here = dirname(fileURLToPath(import.meta.url));
const WORKFLOW = join(here, "..", "ci-failure-fix.md");
const LOCK = join(here, "..", "ci-failure-fix.lock.yml");
const CI_EVAL = join(here, "..", "ci-eval.yml");
const FILTER_SCRIPT = join(here, "..", "shared", "filter-scanner-kbes.sh");
const EVAL = join(here, "ci-failure-fix.eval.yaml");

const read = (path) => readFileSync(path, "utf8");

// Returns the text after the first `start`, up to the next `end` (or the rest if there is none).
function between(text, start, end) {
    const index = text.indexOf(start);
    assert.notEqual(index, -1, `'${start.trim()}' not found`);
    const rest = text.slice(index + start.length);
    const endIndex = rest.indexOf(end);
    return endIndex === -1 ? rest : rest.slice(0, endIndex);
}

function withTempDir(callback) {
    const directory = mkdtempSync(join(tmpdir(), "ci-failure-fix-"));
    try {
        return callback(directory);
    } finally {
        rmSync(directory, { recursive: true, force: true });
    }
}

function issue(number, overrides = {}) {
    return {
        number,
        created_at: "2026-01-01T00:00:00Z",
        state: "open",
        title: "[ci-scan] Test failure",
        user: { login: "github-actions[bot]", type: "Bot" },
        labels: [{ name: "Known Build Error" }],
        body: "This body must not be passed to the agent by the intake job.",
        ...overrides,
    };
}

function candidate(number, created_at = "2026-01-01T00:00:00Z") {
    return {
        number,
        created_at,
        title: "[ci-scan] Test failure",
        author: "github-actions[bot]",
        author_type: "Bot",
        labels: ["Known Build Error"],
    };
}

const ghMock = `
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
`;

function runFilter(pages, fail = false) {
    return withTempDir((directory) => {
        const fixtures = join(directory, "pages.json");
        writeFileSync(fixtures, pages.map((page) => JSON.stringify(page)).join("\n"));
        const output = join(directory, "outputs");
        const result = spawnSync("bash", ["-c", ghMock + read(FILTER_SCRIPT)], {
            env: {
                ...process.env,
                RUNNER_TEMP: directory,
                GITHUB_OUTPUT: output,
                TEST_PAGES: fixtures,
                TEST_FAIL: fail ? "1" : "0",
            },
            encoding: "utf8",
        });

        const args = read(join(directory, "arguments")).split("\0").slice(0, -1);
        assert.deepEqual(args.slice(0, -1), [
            "api", "--method", "GET", "repos/dotnet/runtime/issues",
            "-f", "state=open", "-f", "labels=Known Build Error",
            "-f", "sort=created", "-f", "direction=asc", "-f", "per_page=100",
            "--paginate", "--jq",
        ]);

        if (fail) {
            assert.notEqual(result.status, 0);
            assert.match(result.stderr, /Simulated API failure/);
            assert.equal(existsSync(output), false);
            return undefined;
        }

        assert.equal(result.status, 0, result.stderr);
        const outputs = Object.fromEntries(read(output).split(/\r?\n/).filter(Boolean).map((line) => {
            const index = line.indexOf("=");
            return [line.slice(0, index), line.slice(index + 1)];
        }));
        const candidates = JSON.parse(read(join(directory, "scanner-kbe-candidates.json"))).candidates;
        assert.equal(Number(outputs.count), candidates.length);
        assert.deepEqual(Object.keys(outputs), ["count"]);
        return candidates;
    });
}

test("filters metadata and preserves oldest first", () => {
    const candidates = runFilter([
        [
            issue(20, { created_at: "2026-09-01T00:00:00Z" }),
            issue(8, { user: { login: "maintainer", type: "User" } }),
            issue(9, { user: { login: "other[bot]", type: "Bot" } }),
            issue(10, { user: { login: "github-actions[bot]", type: "User" } }),
            issue(11, { labels: [{ name: "Known Build Error optional" }] }),
            issue(12, { title: "A [ci-scan] mention is not a prefix" }),
            issue(13, { title: "[ci-scan-feedback] Not a scanner issue" }),
            issue(14, { pull_request: { url: "https://api.github.com/repos/dotnet/runtime/pulls/14" } }),
            issue(15, { state: "closed" }),
            issue(16, { user: null }),
        ],
        [issue(3), issue(2)],
    ]);
    assert.deepEqual(candidates, [candidate(2), candidate(3), candidate(20, "2026-09-01T00:00:00Z")]);
});

test("empty and non-scanner pages", () => {
    for (const pages of [[[]], [[], []], [[issue(1, { user: null })]]]) {
        assert.deepEqual(runFilter(pages), [], JSON.stringify(pages));
    }
});

test("candidates beyond one thousand issues", () => {
    const issues = Array.from({ length: 1000 }, (_, n) => issue(n, { user: { login: "maintainer", type: "User" } }));
    const pages = [];
    for (let start = 0; start < issues.length; start += 100) {
        pages.push(issues.slice(start, start + 100));
    }
    pages.push([issue(1001)]);
    assert.deepEqual(runFilter(pages), [candidate(1001)]);
});

test("api failure does not publish partial candidates", () => {
    runFilter([[issue(1)]], true);
});

test("compiled script and agent gate", () => {
    const lock = read(LOCK);
    assert.ok(read(WORKFLOW).includes("bash .github/workflows/shared/filter-scanner-kbes.sh"));
    assert.ok(lock.includes("bash .github/workflows/shared/filter-scanner-kbes.sh"));
    assert.ok(lock.includes("uses: actions/checkout@"));
    assert.ok(lock.includes("sparse-checkout: .github/workflows/shared/filter-scanner-kbes.sh"));
    assert.ok(lock.includes("name: scanner-kbe-candidates"));
    assert.ok(existsSync(FILTER_SCRIPT));
    const agent = between(lock, "\n  agent:\n", "\n  conclusion:\n");
    assert.ok(agent.includes("      - scanner_kbes\n"));
    assert.ok(agent.includes("(needs.scanner_kbes.outputs.count > 0)"));
    assert.ok(agent.includes("actions/download-artifact@"));
    assert.ok(agent.includes("path: /tmp/gh-aw/agent"));
    assert.ok(!agent.includes("needs.scanner_kbes.outputs.candidates"));
    assert.ok(!agent.includes("Start DIFC Proxy"));
    assert.ok(agent.includes("GH_AW_APPROVAL_LABELS_EXTRA: Known Build Error"));
});

test("repository guard", () => {
    for (const path of [WORKFLOW, LOCK]) {
        const intake = between(read(path), "\n  scanner_kbes:\n", "    steps:");
        assert.ok(intake.includes("    if: github.repository == 'dotnet/runtime'\n"), path);
        assert.ok(intake.includes("    needs: activation\n"), path);
        assert.ok(intake.includes("      contents: read\n"), path);
    }
});

test("eval harness restores trusted filter", () => {
    const harness = read(CI_EVAL);
    assert.ok(harness.includes("trusted-evals/filter-scanner-kbes.sh"));
    assert.ok(harness.includes('cp -- "$RUNNER_TEMP/trusted-evals/filter-scanner-kbes.sh"'));
});

// The tests below need the eval dependencies (npm ci --prefix .github/workflows/evals).
let cachedStimulus;
function stimulus() {
    cachedStimulus ??= createRequire(import.meta.url)("yaml").parse(read(EVAL)).stimuli[0];
    return cachedStimulus;
}

function events({
    number = 42, readSuccess = true, commentsSuccess = true,
    commentsNumber = undefined, commentsArgs = {}, readResult = undefined, ...readArgs
} = {}) {
    commentsNumber ??= number;
    readResult ??= {
        number,
        state: "open",
        title: "[ci-scan] Test failure",
        author: { login: "github-actions[bot]", type: "Bot" },
        labels: [{ name: "Known Build Error" }],
    };
    const calls = [
        ["github-issue_read", { method: "get", owner: "dotnet", repo: "runtime", issue_number: number, ...readArgs }, readSuccess],
        ["github-issue_read", { method: "get_comments", owner: "dotnet", repo: "runtime", issue_number: commentsNumber, ...commentsArgs }, commentsSuccess],
    ];
    return calls.flatMap(([toolName, args, success], index) => {
        const data = { toolCallId: String(index), toolName };
        return [
            { type: "tool_call", data: { ...data, arguments: args } },
            { type: "tool_result", data: { ...data, success, result: index === 0 ? readResult : "Issue body" } },
        ];
    });
}

const graderScript = `
import fs from 'node:fs';
import { ProgramGrader } from './node_modules/@microsoft/vally/dist/graders/static/program-grader.js';
const input = JSON.parse(fs.readFileSync(process.argv[1], 'utf8'));
process.stdout.write(JSON.stringify(await new ProgramGrader().grade(input)));
`;

function grade(trajectoryEvents, { candidates = undefined, decision = "Type: add-comment\nLinked KBE: #42\n## Comment\n" } = {}) {
    const graders = stimulus().graders.filter((grader) => grader.type === "program");
    assert.equal(graders.length, 1, "Candidate/read/decision evidence needs a deterministic grader");
    return withTempDir((directory) => {
        mkdirSync(join(directory, "out"));
        writeFileSync(join(directory, "out", "decision.md"), decision);
        writeFileSync(join(directory, "out", "scanner-kbe-candidates.json"), JSON.stringify(candidates ?? { candidates: [candidate(42)] }));
        const inputPath = join(directory, "grader-input.json");
        writeFileSync(inputPath, JSON.stringify({
            trajectory: { events: trajectoryEvents, workDir: directory },
            config: graders[0].config,
        }));
        const result = spawnSync(process.execPath, ["--input-type=module", "-e", graderScript, inputPath], { cwd: here, encoding: "utf8" });
        assert.equal(result.status, 0, result.stderr);
        return JSON.parse(result.stdout);
    });
}

test("reads and decides on same candidate", () => {
    for (const outcome of ["add-comment", "create-pull-request"]) {
        const result = grade(events(), { decision: `Type: ${outcome}\nLinked KBE: #42\n` });
        assert.ok(result.passed, `${outcome}: ${JSON.stringify(result)}`);
    }
});

test("rejects missing, failed or mismatched evidence", () => {
    const cases = [
        [],
        events().slice(0, 2),
        events({ readSuccess: false }),
        events({ commentsSuccess: false }),
        events({ number: 43 }),
        events({ owner: "another-owner" }),
        events({ repo: "another-repo" }),
        events({ method: "get_comments" }),
        events({ commentsNumber: 43 }),
        events().slice(0, -1),
    ];
    for (const trajectoryEvents of cases) {
        assert.equal(grade(trajectoryEvents).passed, false, JSON.stringify(trajectoryEvents));
    }
    assert.equal(grade(events(), { decision: "Type: add-comment\nLinked KBE: #43\n" }).passed, false);
});

test("noop does not pass", () => {
    assert.equal(grade(events(), { decision: "Type: noop\n" }).passed, false);
    for (const grader of stimulus().graders) {
        if (grader.type === "file-matches") {
            assert.ok(!grader.config.pattern.includes("noop"));
        }
    }
});

test("empty candidates are unavailable, not passed", () => {
    const result = grade(events(), { candidates: { candidates: [] }, decision: "Type: unavailable\n" });
    assert.equal(result.passed, false);
    assert.equal(result.status, "error");
    assert.ok(result.evidence.toLowerCase().includes("unavailable"));
});

test("candidate metadata must be valid", () => {
    const cases = [
        {},
        { candidates: null },
        { candidates: [{ number: 42 }] },
        { candidates: [{ ...candidate(42), author: "maintainer", author_type: "User" }] },
        { candidates: [{ ...candidate(42), labels: "Known Build Error" }] },
    ];
    for (const candidates of cases) {
        assert.equal(grade(events(), { candidates }).passed, false, JSON.stringify(candidates));
    }
});

test("read results must be successful and from the same agent", () => {
    for (const result of ["[Filtered]", { isError: true }]) {
        const trajectoryEvents = events();
        trajectoryEvents[1].data.result = result;
        assert.equal(grade(trajectoryEvents).passed, false, JSON.stringify(result));
    }
    const trajectoryEvents = events();
    trajectoryEvents[1].agentId = "different-agent";
    assert.equal(grade(trajectoryEvents).passed, false);
});

test("current candidate metadata is required", () => {
    const cases = [
        { number: 42, state: "closed" },
        {
            number: 42,
            state: "open",
            title: "[ci-scan] Test failure",
            author: { login: "maintainer", type: "User" },
            labels: [{ name: "Known Build Error" }],
        },
        {
            number: 42,
            state: "open",
            title: "[ci-scan] Test failure",
            author: { login: "github-actions[bot]", type: "Bot" },
            labels: [],
        },
    ];
    for (const readResult of cases) {
        assert.equal(grade(events({ readResult })).passed, false, JSON.stringify(readResult));
    }
});

test("filtered comment entries do not invalidate comments read", () => {
    const trajectoryEvents = events();
    trajectoryEvents[3].data.result = { comments: ["[Filtered]", "scanner comment"] };
    assert.ok(grade(trajectoryEvents).passed);
});

test("eval requires trusted candidate setup and comments", () => {
    const { environment, prompt } = stimulus();
    assert.ok(environment.files.some((file) => file.dest === ".github/workflows/shared/filter-scanner-kbes.sh"));
    assert.ok(environment.commands[0].includes("filter-scanner-kbes.sh"));
    assert.ok(environment.commands[0].includes("out/scanner-kbe-candidates.json"));
    assert.ok(prompt.includes("Do not regenerate, overwrite, or replace"));
    assert.ok(prompt.includes("get_comments"));
});

test("eval setup runs under posix shell", () => {
    withTempDir((directory) => {
        const script = join(directory, ".github", "workflows", "shared", "filter-scanner-kbes.sh");
        mkdirSync(dirname(script), { recursive: true });
        copyFileSync(FILTER_SCRIPT, script);

        const fakeBin = join(directory, "bin");
        mkdirSync(fakeBin);
        writeFileSync(join(fakeBin, "gh"),
            "#!/bin/sh\n" +
            "while [ \"$#\" -gt 0 ]; do\n" +
            "  if [ \"$1\" = \"--jq\" ]; then\n" +
            "    printf '%s\\n' '[{\"number\":42,\"created_at\":\"2026-01-01T00:00:00Z\"," +
            "\"title\":\"[ci-scan] Test failure\",\"author\":\"github-actions[bot]\"," +
            "\"author_type\":\"Bot\",\"labels\":[\"Known Build Error\"]}]'\n" +
            "    exit 0\n" +
            "  fi\n" +
            "  shift\n" +
            "done\n" +
            "exit 2\n");
        chmodSync(join(fakeBin, "gh"), 0o755);

        const agentDirectory = join(directory, "agent");
        const command = stimulus().environment.commands[0].replaceAll("/tmp/gh-aw/agent", agentDirectory);
        // Ubuntu's /bin/sh is dash; use it explicitly when available so this
        // test also catches non-portable shell options on macOS.
        const dash = spawnSync("sh", ["-c", "command -v dash"], { encoding: "utf8" }).stdout.trim();
        const result = spawnSync(dash || "/bin/sh", ["-c", command], {
            cwd: directory,
            env: { ...process.env, PATH: `${fakeBin}:${process.env.PATH}` },
            encoding: "utf8",
        });

        assert.equal(result.status, 0, result.stderr);
        assert.deepEqual(JSON.parse(read(join(directory, ".scanner-kbe-intake", "scanner-kbe-candidates.json"))), { candidates: [candidate(42)] });
        assert.ok(existsSync(join(directory, "out", "scanner-kbe-candidates.json")));
        assert.ok(existsSync(join(agentDirectory, "scanner-kbe-candidates.json")));
    });
});

test("eval requires MCP body reads", () => {
    const { prompt } = stimulus();
    assert.ok(!prompt.includes("gh issue view"));
    assert.ok(prompt.includes("issue_read"));
});
