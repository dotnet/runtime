// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Deterministic steps of the ci-pipeline-monitor skill: database setup, build and test failure extraction,
// Helix console log download, validation, report generation, GitHub updates, and ad-hoc database queries.

#:package Microsoft.Data.Sqlite@$(MicrosoftDataSqliteVersion)
#:package System.CommandLine@$(SystemCommandLineVersion)
#:property Configuration=Release
#:property TargetFramework=$(BundledNETCoreAppTargetFramework)
#:property PublishAot=false

using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

Console.OutputEncoding = Encoding.UTF8;

var dbOption = new Option<string>("--db") { Description = "Path to the SQLite database.", DefaultValueFactory = _ => "monitor.db" };
var requiredDbOption = new Option<string>("--db") { Description = "Path to the SQLite database.", Required = true };
var pipelinesOption = new Option<string>("--pipelines") { Description = "Path to pipelines.md.", DefaultValueFactory = _ => "pipelines.md" };

var setupCommand = new Command("setup", "Create monitor.db and fetch the latest build of every pipeline (Step 2).") { pipelinesOption, dbOption };
setupCommand.SetAction((result, _) => Steps.SetupAsync(result.GetValue(pipelinesOption)!, result.GetValue(dbOption)!));

var extractCommand = new Command("extract", "Extract failed tests of failing pipelines from the AzDO Test Results API (Step 3).") { requiredDbOption };
extractCommand.SetAction((result, _) => Steps.ExtractAsync(result.GetValue(requiredDbOption)!));

var logDirOption = new Option<string?>("--logdir") { Description = "Directory to save console logs to (default: helix-logs/ next to scripts/)." };
var fetchLogsCommand = new Command("fetch-logs", "Download the Helix console logs of failed tests (Step 3).") { requiredDbOption, logDirOption };
fetchLogsCommand.SetAction((result, _) => Steps.FetchLogsAsync(result.GetValue(requiredDbOption)!, result.GetValue(logDirOption)));

var validatePipelinesOption = new Option<string?>("--pipelines") { Description = "Path to pipelines.md (for the expected count)." };
var reportOption = new Option<string?>("--report") { Description = "Path to the generated report .md file." };
var logOption = new Option<string?>("--log") { Description = "Path to the debug .log file." };
var validateCommand = new Command("validate", "Validate monitor.db completeness and integrity (Step 5).") { requiredDbOption, validatePipelinesOption, reportOption, logOption };
validateCommand.SetAction((result, _) => Steps.ValidateAsync(
    result.GetValue(requiredDbOption)!, result.GetValue(validatePipelinesOption), result.GetValue(reportOption), result.GetValue(logOption)));

var validationWarningsOption = new Option<bool>("--validation-warnings") { Description = "Show a Needs Review section in Action Items for unresolved validation warnings." };
var reportCommand = new Command("report", "Generate the report from monitor.db into logs/ (Step 6).") { dbOption, validationWarningsOption };
reportCommand.SetAction((result, _) => Task.FromResult(Steps.Report(result.GetValue(dbOption)!, result.GetValue(validationWarningsOption))));

var goOption = new Option<bool>("--go") { Description = "Actually file issues and comments instead of performing a dry run." };
var updateGitHubCommand = new Command("update-github", "Generate GitHub issues and comments from monitor.db (dry run unless --go is passed).") { dbOption, goOption };
updateGitHubCommand.SetAction((result, _) => Task.FromResult(Steps.UpdateGitHub(result.GetValue(dbOption)!, result.GetValue(goOption))));

var sqlArgument = new Argument<string?>("sql") { Description = "SQL to run.", Arity = ArgumentArity.ZeroOrOne };
// Not --file, which `dotnet run` would take as its own option.
var sqlFileOption = new Option<string?>("--sql-file") { Description = "Read the SQL to run from a file." };
var jsonOption = new Option<bool>("--json") { Description = "Print rows as JSON instead of tab-separated values." };
var queryCommand = new Command("query", "Run ad-hoc SQL against monitor.db during triage.") { requiredDbOption, sqlArgument, sqlFileOption, jsonOption };
queryCommand.SetAction((result, _) => Task.FromResult(Steps.Query(
    result.GetValue(requiredDbOption)!, result.GetValue(sqlArgument), result.GetValue(sqlFileOption), result.GetValue(jsonOption))));

var rootCommand = new RootCommand("Deterministic steps of the ci-pipeline-monitor skill.");
foreach (Command command in new[] { setupCommand, extractCommand, fetchLogsCommand, validateCommand, reportCommand, updateGitHubCommand, queryCommand })
{
    rootCommand.Subcommands.Add(command);
}

return await rootCommand.Parse(args).InvokeAsync();

static class Steps
{
    private const string AdoOrg = "dnceng-public";
    private const string AdoProject = "public";
    private const string AdoBase = "https://dev.azure.com/dnceng-public/public/_apis";
    private const string HelixConsole = "https://helix.dot.net/api/2019-06-17/jobs/{0}/workitems/{1}/console";

    // Generic Helix error message that provides no useful diagnostic info.
    // When the API returns this, we store empty so the LLM extracts from the console log.
    private const string GenericHelixMessage = "The Helix Work Item failed.";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS pipelines (
            name            TEXT PRIMARY KEY,
            build_id        INTEGER,
            build_number    TEXT,
            result          TEXT NOT NULL,
            skip_reason     TEXT
        );

        CREATE TABLE IF NOT EXISTS failures (
            id                    INTEGER PRIMARY KEY,
            title                 TEXT NOT NULL,
            scope                 TEXT,
            test_name             TEXT NOT NULL,
            work_item             TEXT,
            failure_category      TEXT,
            exit_codes            TEXT,
            failing_since_date    TEXT,
            failing_since_build   TEXT,
            console_log_url       TEXT,
            source_test_result_id INTEGER,
            error_message         TEXT,
            stack_trace           TEXT,
            summary               TEXT,
            analysis              TEXT,
            github_issue_number   INTEGER,
            github_issue_url      TEXT,
            github_issue_state    TEXT,
            github_issue_assigned TEXT,
            labels                TEXT,
            milestone             TEXT DEFAULT '12.0.0',
            FOREIGN KEY (source_test_result_id) REFERENCES test_results(id)
        );

        CREATE TABLE IF NOT EXISTS failure_pipelines (
            failure_id      INTEGER NOT NULL REFERENCES failures(id),
            pipeline_name   TEXT NOT NULL,
            build_id        INTEGER,
            build_number    TEXT,
            PRIMARY KEY (failure_id, pipeline_name)
        );

        CREATE TABLE IF NOT EXISTS failure_tests (
            failure_id      INTEGER NOT NULL REFERENCES failures(id),
            pipeline_name   TEXT NOT NULL,
            run_name        TEXT NOT NULL,
            test_name       TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS test_results (
            id                INTEGER PRIMARY KEY AUTOINCREMENT,
            pipeline_name     TEXT NOT NULL,
            build_id          INTEGER NOT NULL,
            run_name          TEXT NOT NULL,
            test_name         TEXT NOT NULL,
            helix_job_id      TEXT,
            helix_work_item   TEXT,
            console_log_url   TEXT,
            exit_code         INTEGER,              -- from console log (script-extracted)
            console_log_path  TEXT,                 -- path to full console log file on disk
            error_message     TEXT,                 -- initially from AzDO Test Results API; may be enriched/overwritten by agent with console-log snippet
            stack_trace       TEXT,                 -- initially from AzDO Test Results API; may be enriched/overwritten by agent with console-log snippet
            failure_id        INTEGER,
            FOREIGN KEY (failure_id) REFERENCES failures(id)
        );
        """;

    private static readonly HttpClient s_http = CreateHttpClient();

    private static string ScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
    private static string SkillDirectory => Path.GetDirectoryName(ScriptDirectory())!;

    // ---------------------------------------------------------------------------------------------
    // setup (Step 2): create monitor.db and fetch the latest build of every pipeline.
    // ---------------------------------------------------------------------------------------------

    public static async Task<int> SetupAsync(string pipelinesArgument, string db)
    {
        // Resolve pipelines.md relative to the skill directory if not found
        string pipelinesPath = pipelinesArgument;
        if (!Path.Exists(pipelinesPath))
        {
            pipelinesPath = Path.Combine(SkillDirectory, "pipelines.md");
        }

        if (!Path.Exists(pipelinesPath))
        {
            Error($"ERROR: Cannot find pipelines.md at {pipelinesArgument} or {pipelinesPath}");
            return 1;
        }

        List<PipelineEntry> pipelines = ParsePipelinesMd(pipelinesPath);
        Error($"Parsed {pipelines.Count} pipelines from {pipelinesPath}");

        if (File.Exists(db))
        {
            File.Delete(db);
            Error($"Removed old {db}");
        }

        using SqliteConnection conn = Open(db);
        Execute(conn, Schema);
        Error($"Created {db} with schema");

        int passed = 0, failed = 0, skipped = 0;
        foreach (PipelineEntry p in pipelines)
        {
            if (p.Skip)
            {
                Execute(conn, "INSERT INTO pipelines (name, result, skip_reason) VALUES (@p0, 'skipped', @p1)", p.Name, p.SkipReason ?? "private");
                skipped++;
                Error($"  SKIP  {p.Name} ({p.SkipReason ?? "unknown"})");
                continue;
            }

            JsonElement? build = await FetchLatestBuildAsync(p.DefId!.Value);
            if (build is not JsonElement b)
            {
                Execute(conn, "INSERT INTO pipelines (name, result, skip_reason) VALUES (@p0, 'skipped', @p1)", p.Name, "no builds found");
                skipped++;
                Error($"  SKIP  {p.Name} (no builds)");
                continue;
            }

            long buildId = b.GetProperty("id").GetInt64();
            string buildNumber = JsonString(b, "buildNumber") ?? "";
            string result = JsonString(b, "result") ?? "unknown";

            if (result == "succeeded")
            {
                Execute(conn, "INSERT INTO pipelines (name, build_id, build_number, result) VALUES (@p0, @p1, @p2, @p3)", p.Name, buildId, buildNumber, result);
                passed++;
                Error($"  PASS  {p.Name} — build {buildId} ({result})");
            }
            else
            {
                // failed, partiallySucceeded, canceled, etc. — store as 'failed'.
                // extract refines to 'inconclusive' if there are 0 test failures.
                Execute(conn, "INSERT INTO pipelines (name, build_id, build_number, result) VALUES (@p0, @p1, @p2, @p3)", p.Name, buildId, buildNumber, "failed");
                failed++;
                Error($"  FAIL  {p.Name} — build {buildId} ({result})");
            }
        }

        int total = passed + failed + skipped;
        Error($"\nSummary: {total} pipelines — {passed} passed, {failed} failed, {skipped} skipped");
        return 0;
    }

    private sealed record PipelineEntry(string Name, int? DefId, bool Skip, string? SkipReason);

    // Parses pipelines.md to get the pipeline name → definition id mapping.
    private static List<PipelineEntry> ParsePipelinesMd(string path)
    {
        var pipelines = new List<PipelineEntry>();
        foreach (string line in File.ReadLines(path))
        {
            // Match table rows: | name | def_id | notes |
            Match m = Regex.Match(line, @"^\|\s*([^|]+?)\s*\|\s*([0-9]+|—)\s*\|\s*(.*?)\s*\|");
            if (!m.Success)
            {
                continue;
            }

            string name = m.Groups[1].Value.Trim();
            string defId = m.Groups[2].Value.Trim();
            string notes = m.Groups[3].Value.Trim().ToLowerInvariant();

            // Skip header rows
            if (name.StartsWith("Pipeline", StringComparison.Ordinal) || name.StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            if (Regex.IsMatch(notes, @"\bprivate"))
            {
                pipelines.Add(new(name, null, true, "private"));
            }
            else if (Regex.IsMatch(notes, @"\bskip"))
            {
                pipelines.Add(new(name, null, true, "skip"));
            }
            else if (defId == "—")
            {
                pipelines.Add(new(name, null, true, "missing_def_id"));
            }
            else
            {
                pipelines.Add(new(name, int.Parse(defId, CultureInfo.InvariantCulture), false, null));
            }
        }

        return pipelines;
    }

    // Fetches the latest completed main branch build for a pipeline definition.
    private static async Task<JsonElement?> FetchLatestBuildAsync(int defId)
    {
        string url = $"{AdoBase}/build/builds?definitions={defId}&branchName=refs/heads/main&statusFilter=completed&$top=1&api-version=7.1";
        string body;
        try
        {
            using HttpResponseMessage response = await GetAsync(url, TimeSpan.FromSeconds(30));
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return null;
            }

            body = await response.Content.ReadAsStringAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out JsonElement builds) || builds.GetArrayLength() == 0)
        {
            return null;
        }

        return builds[0].Clone();
    }

    // ---------------------------------------------------------------------------------------------
    // extract (Step 3): failed tests of failing pipelines from the AzDO Test Results API.
    //
    // The API returns errorMessage and stackTrace for most xUnit test failures. For crashes and
    // timeouts that kill the Helix work item, it returns a generic "The Helix Work Item failed..."
    // message — these are stored as empty so the LLM can extract the real error from the console log.
    // ---------------------------------------------------------------------------------------------

    public static async Task<int> ExtractAsync(string db)
    {
        // Read failing builds from the DB
        List<(long BuildId, string Name)> builds;
        using (SqliteConnection conn = Open(db))
        {
            builds = [.. Select(conn, "SELECT name, build_id FROM pipelines WHERE result = 'failed' ORDER BY name")
                .Select(r => (r.Long("build_id"), r.String("name")!))];
        }

        string token = GetToken();
        if (token.Length == 0)
        {
            Error("ERROR: Could not get Azure token. Set ADO_TOKEN or login with az cli.");
            return 1;
        }

        var allFailures = new List<TestFailure>();
        var zeroResultPipelines = new List<string>();
        foreach ((long buildId, string pipelineName) in builds)
        {
            Error($"Fetching failed tests for build {buildId} ({pipelineName})...");
            (List<TestFailure> failures, (string Type, string Detail)? error) = await FetchFailedTestsAsync(buildId, pipelineName, token);
            Error($"  Found {failures.Count} failed tests");
            if (error is { } e)
            {
                Error($"  WARNING: {e.Type}: {e.Detail}");
            }

            if (failures.Count == 0)
            {
                zeroResultPipelines.Add(pipelineName);
            }

            allFailures.AddRange(failures);
        }

        Error($"Total: {allFailures.Count} failed tests from {builds.Count} builds");

        using SqliteConnection connection = Open(db);
        int withError = 0;
        foreach (TestFailure f in allFailures)
        {
            Execute(connection,
                """
                INSERT INTO test_results
                   (pipeline_name, build_id, run_name, test_name,
                    helix_job_id, helix_work_item, console_log_url,
                    error_message, stack_trace)
                   VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)
                """,
                f.PipelineName, f.BuildId, f.RunName, f.TestName, f.HelixJobId, f.HelixWorkItem, f.ConsoleLogUrl,
                f.ErrorMessage.Length == 0 ? null : f.ErrorMessage,
                f.StackTrace.Length == 0 ? null : f.StackTrace);
            if (f.ErrorMessage.Length != 0)
            {
                withError++;
            }
        }

        Error($"Inserted {allFailures.Count} rows into test_results ({withError} with API error/stack)");

        // Mark pipelines with 0 test results as inconclusive
        foreach (string name in zeroResultPipelines)
        {
            Execute(connection,
                "UPDATE pipelines SET result = 'inconclusive', skip_reason = 'Build failed but no test failures detected via Test Results API, e.g., due to a cancelled leg' WHERE name = @p0",
                name);
        }

        if (zeroResultPipelines.Count != 0)
        {
            Error($"Marked {zeroResultPipelines.Count} pipelines as inconclusive (0 test failures from API)");
        }

        return 0;
    }

    private sealed record TestFailure(
        string PipelineName, long BuildId, string RunName, string TestName,
        string HelixJobId, string HelixWorkItem, string ConsoleLogUrl, string ErrorMessage, string StackTrace);

    // Gets an Azure DevOps bearer token from the ADO_TOKEN environment variable or the az cli.
    private static string GetToken()
    {
        string? token = Environment.GetEnvironmentVariable("ADO_TOKEN");
        if (!string.IsNullOrEmpty(token))
        {
            return token;
        }

        try
        {
            string[] azArguments = ["account", "get-access-token", "--resource", "499b84ac-1321-427f-aa17-267ca6975798", "--query", "accessToken", "-o", "tsv"];
            (int exitCode, string stdout, string stderr) = OperatingSystem.IsWindows()
                ? RunProcess("cmd", ["/c", "az", .. azArguments], TimeSpan.FromSeconds(30))
                : RunProcess("az", azArguments, TimeSpan.FromSeconds(30));
            if (exitCode != 0)
            {
                Error($"Error getting token from az cli (exit code {exitCode}): {stderr.Trim()}");
                return "";
            }

            token = stdout.Trim();
            if (token.Length == 0)
            {
                Error("Error getting token from az cli: empty access token.");
                return "";
            }

            return token;
        }
        catch (Exception e)
        {
            Error($"Error getting token: {e.Message}");
            return "";
        }
    }

    // Fetches all failed test results for a build. Returns the failures and, if a request failed, the error.
    private static async Task<(List<TestFailure>, (string Type, string Detail)?)> FetchFailedTestsAsync(long buildId, string pipelineName, string token)
    {
        var failures = new List<TestFailure>();
        var headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };

        // Step 1: Get test runs for this build
        string url = $"{AdoBase}/test/runs?buildUri=vstfs:///Build/Build/{buildId}&api-version=7.1";
        string body;
        try
        {
            using HttpResponseMessage response = await GetAsync(url, TimeSpan.FromSeconds(30), headers);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                Error($"ERROR: test/runs for build {buildId} returned HTTP {(int)response.StatusCode}");
                return (failures, ("http_error", $"test/runs returned HTTP {(int)response.StatusCode}"));
            }

            body = await response.Content.ReadAsStringAsync();
        }
        catch (TaskCanceledException e)
        {
            Error($"ERROR: test/runs request timed out for build {buildId}: {e.Message}");
            return (failures, ("timeout", $"test/runs timed out: {e.Message}"));
        }
        catch (HttpRequestException e)
        {
            Error($"ERROR: test/runs request failed for build {buildId}: {e.Message}");
            return (failures, ("request_failed", $"test/runs failed: {e.Message}"));
        }

        using JsonDocument runs = JsonDocument.Parse(body);

        // Step 2: For each run, get the failed results
        foreach (JsonElement run in JsonArray(runs.RootElement, "value"))
        {
            long runId = run.GetProperty("id").GetInt64();
            string runName = JsonString(run, "name") ?? "";

            const int PageSize = 1000;
            int skip = 0;
            while (true)
            {
                string resultsUrl = $"{AdoBase}/test/runs/{runId}/results?outcomes=Failed&$top={PageSize}&$skip={skip}&api-version=7.1";
                string resultsBody;
                try
                {
                    using HttpResponseMessage response = await GetAsync(resultsUrl, TimeSpan.FromSeconds(30), headers);
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        Error($"WARNING: results for run {runId} returned HTTP {(int)response.StatusCode}");
                        break;
                    }

                    resultsBody = await response.Content.ReadAsStringAsync();
                }
                catch (TaskCanceledException e)
                {
                    Error($"WARNING: results request timed out for run {runId}: {e.Message}");
                    break;
                }
                catch (HttpRequestException e)
                {
                    Error($"WARNING: results request failed for run {runId}: {e.Message}");
                    break;
                }

                using JsonDocument resultsDocument = JsonDocument.Parse(resultsBody);
                List<JsonElement> results = [.. JsonArray(resultsDocument.RootElement, "value")];
                if (results.Count == 0)
                {
                    break;
                }

                foreach (JsonElement r in results)
                {
                    string automatedName = JsonString(r, "automatedTestName") ?? JsonString(r, "testCaseTitle") ?? "";
                    // Strip .WorkItemExecution suffix
                    string testName = automatedName.EndsWith(".WorkItemExecution", StringComparison.Ordinal)
                        ? automatedName[..^".WorkItemExecution".Length]
                        : automatedName;

                    // Parse the comment JSON for Helix info
                    string helixJobId = "", helixWorkItem = "";
                    string? comment = JsonString(r, "comment");
                    if (!string.IsNullOrEmpty(comment))
                    {
                        try
                        {
                            using JsonDocument commentDocument = JsonDocument.Parse(comment);
                            if (commentDocument.RootElement.ValueKind == JsonValueKind.Object)
                            {
                                helixJobId = JsonString(commentDocument.RootElement, "HelixJobId") ?? "";
                                helixWorkItem = JsonString(commentDocument.RootElement, "HelixWorkItemName") ?? "";
                            }
                        }
                        catch (JsonException)
                        {
                        }
                    }

                    // Build the console URL if we have Helix info
                    string consoleLogUrl = helixJobId.Length != 0 && helixWorkItem.Length != 0
                        ? string.Format(CultureInfo.InvariantCulture, HelixConsole, helixJobId, helixWorkItem)
                        : "";

                    // Skip generic "Helix Work Item failed" messages — these provide no diagnostic
                    // value; the LLM will extract from console logs.
                    string apiError = JsonString(r, "errorMessage") ?? "";
                    string apiStack = JsonString(r, "stackTrace") ?? "";
                    if (apiError.StartsWith(GenericHelixMessage, StringComparison.Ordinal))
                    {
                        apiError = "";
                        apiStack = "";
                    }

                    failures.Add(new(pipelineName, buildId, runName, testName, helixJobId, helixWorkItem, consoleLogUrl, apiError, apiStack));
                }

                if (results.Count < PageSize)
                {
                    break;
                }

                skip += PageSize;
            }
        }

        return (failures, null);
    }

    // ---------------------------------------------------------------------------------------------
    // fetch-logs (Step 3): download the Helix console logs of failed tests.
    //
    // Saves each full log to disk and only extracts the exit code (a simple pattern match). The LLM
    // reads these files during triage to complete entries where the API returned generic or empty
    // error info (crashes, timeouts). Processes test_results rows where console_log_path IS NULL.
    // ---------------------------------------------------------------------------------------------

    public static async Task<int> FetchLogsAsync(string db, string? logDirectory)
    {
        // Default log directory: helix-logs/ next to scripts/
        logDirectory ??= Path.Combine(SkillDirectory, "helix-logs");
        Directory.CreateDirectory(logDirectory);

        using SqliteConnection conn = Open(db);

        // console_log_path IS NULL means not yet processed.
        List<Row> rows = Select(conn,
            """
            SELECT id, pipeline_name, run_name, test_name, console_log_url
               FROM test_results
               WHERE console_log_path IS NULL AND console_log_url IS NOT NULL AND console_log_url != ''
            """);

        Error($"Found {rows.Count} test_results rows needing log download");

        // Deduplicate by console_log_url — same URL = same log content
        var urlOrder = new List<string>();
        var urlToRows = new Dictionary<string, List<Row>>();
        foreach (Row row in rows)
        {
            string url = row.String("console_log_url")!;
            if (!urlToRows.TryGetValue(url, out List<Row>? entries))
            {
                urlToRows[url] = entries = [];
                urlOrder.Add(url);
            }

            entries.Add(row);
        }

        Error($"  {urlOrder.Count} unique console URLs to fetch");

        foreach (string url in urlOrder)
        {
            List<Row> entries = urlToRows[url];
            Row first = entries[0];
            string outPath = Path.Combine(logDirectory, MakeLogFileName(first.String("pipeline_name")!, first.String("test_name")!, url));

            Error($"Fetching {first.String("test_name")}...");
            try
            {
                (int totalLines, long? exitCode) = await FetchAndSaveAsync(url, outPath);
                // UPDATE all test_results rows that share this URL
                foreach (Row entry in entries)
                {
                    Execute(conn, "UPDATE test_results SET exit_code = @p0, console_log_path = @p1 WHERE id = @p2", exitCode, outPath, entry.Long("id"));
                }

                Error($"  OK: {totalLines} lines, exit={Python.Str(exitCode)}, saved to {outPath}, updated {entries.Count} rows");
            }
            catch (TaskCanceledException e)
            {
                Error($"  TIMEOUT: {e.Message}");
            }
            catch (Exception e)
            {
                Error($"  ERROR: {e.Message}");
            }
        }

        return 0;
    }

    // Fetches a Helix console log, saves the full content to disk, and returns its line count and exit code.
    private static async Task<(int TotalLines, long? ExitCode)> FetchAndSaveAsync(string url, string outPath)
    {
        using HttpResponseMessage response = await GetAsync(url, TimeSpan.FromSeconds(120));
        EnsureSuccess(response);
        string text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, text);

        int totalLines = text.Trim().Split('\n').Length;
        return (totalLines, ParseExitCode(text));
    }

    // Extracts the exit code of a console log (also used by validate to cross-check the database).
    private static long? ParseExitCode(string text)
    {
        // Check for timeout first (process killed, no meaningful exit code)
        if (text.Contains("Command timed out", StringComparison.Ordinal))
        {
            return null;
        }

        var exitCodes = new List<long>();
        foreach (string line in text.Trim().Split('\n'))
        {
            if (Regex.Match(line, @"exit code[:\s]+(-?[0-9]+)", RegexOptions.IgnoreCase) is { Success: true } m1)
            {
                exitCodes.Add(long.Parse(m1.Groups[1].Value, CultureInfo.InvariantCulture));
            }

            if (Regex.Match(line, @"_commandExitCode=([0-9]+)") is { Success: true } m2)
            {
                exitCodes.Add(long.Parse(m2.Groups[1].Value, CultureInfo.InvariantCulture));
            }

            if (Regex.Match(line, @"Exit Code:([0-9]+)") is { Success: true } m3)
            {
                exitCodes.Add(long.Parse(m3.Groups[1].Value, CultureInfo.InvariantCulture));
            }
        }

        if (exitCodes.Count == 0)
        {
            return null;
        }

        // Prefer the first non-zero exit code (actual test crash) over a trailing zero from
        // XUnitLogChecker or Helix wrapper cleanup.
        long exitCode = exitCodes.Find(c => c != 0) is long nonZero and not 0 ? nonZero : exitCodes[^1];

        // Coreclr multi-test convention: App Exit Code 100 means the test harness passed, but individual
        // tests may have failed, and the work item exits 0. -1 means "has individual test failures,
        // classify from error messages".
        if (exitCode == 100 && text.Contains("Command exited with 0", StringComparison.Ordinal))
        {
            exitCode = -1;
        }

        return exitCode;
    }

    // Creates a filesystem-safe file name for a console log, with a short hash of the URL to keep it
    // unique even when the human-readable part is truncated.
    private static string MakeLogFileName(string pipelineName, string testName, string consoleLogUrl)
    {
        string urlHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(consoleLogUrl)))[..8];
        string safe = Regex.Replace($"{pipelineName}__{testName}", @"[^\w\-.]", "_");
        // Leave room for the _<hash>.log suffix
        return $"{Python.Slice(safe, 100)}_{urlHash}.log";
    }

    // ---------------------------------------------------------------------------------------------
    // validate (Step 5): checks against the database, and optionally the report and debug log.
    // Prints PASS/FAIL for each check and exits with 1 if any check fails.
    // ---------------------------------------------------------------------------------------------

    public static async Task<int> ValidateAsync(string db, string? pipelinesPath, string? reportPath, string? logPath)
    {
        using SqliteConnection conn = Open(db);
        int failures = 0, warnings = 0, total = 0;

        bool CountCheck(string name, bool passed, string detail = "")
        {
            total++;
            if (!Check(name, passed, detail))
            {
                failures++;
                return false;
            }

            return true;
        }

        HashSet<string> tables = [.. Select(conn, "SELECT name FROM sqlite_master WHERE type='table'").Select(r => r.String(0)!)];
        bool hasTestResults = tables.Contains("test_results");

        Console.WriteLine("=== Data Completeness ===");

        // 1. All pipelines accounted for
        long pipelineCount = Count(conn, "SELECT COUNT(*) FROM pipelines");
        if (pipelinesPath is not null)
        {
            int expected = File.ReadLines(pipelinesPath).Count(line =>
                Regex.IsMatch(line, @"^\|\s*[^|]+\s*\|\s*([0-9]+|—)\s*\|")
                && !line.Trim().StartsWith("| Pipeline", StringComparison.Ordinal)
                && !line.Contains("---", StringComparison.Ordinal));
            CountCheck("All pipelines accounted for", pipelineCount == expected, $"{pipelineCount} in DB, {expected} in pipelines.md");
        }
        else
        {
            CountCheck("All pipelines accounted for", pipelineCount > 0, $"{pipelineCount} pipelines (no pipelines.md to compare)");
        }

        if (hasTestResults)
        {
            // 2. Every failing pipeline has test results
            List<string> missing = [.. Select(conn,
                """
                SELECT p.name FROM pipelines p
                WHERE p.result = 'failed'
                AND p.name NOT IN (SELECT DISTINCT pipeline_name FROM test_results)
                """).Select(r => r.String("name")!)];
            CountCheck("Every failing pipeline has test_results", missing.Count == 0, missing.Count != 0 ? $"missing: {Python.Repr(missing)}" : "");

            // 3. All console logs fetched (saved to disk)
            long unfetched = Count(conn,
                """
                SELECT COUNT(*) FROM test_results
                WHERE console_log_path IS NULL
                AND console_log_url IS NOT NULL AND console_log_url != ''
                """);
            CountCheck("All console logs fetched", unfetched == 0, unfetched != 0 ? $"{unfetched} rows still without console_log_path" : "");

            // 4. All failures triaged (assigned to a group)
            long untriaged = Count(conn, "SELECT COUNT(*) FROM test_results WHERE failure_id IS NULL");
            CountCheck("All test_results triaged (failure_id assigned)", untriaged == 0, untriaged != 0 ? $"{untriaged} rows without failure_id" : "");
        }
        else
        {
            Console.WriteLine("  [SKIP] test_results table not found — checks 2-4 skipped");
        }

        Console.WriteLine("\n=== Referential Integrity ===");

        // 5. No orphan failure_pipelines
        long orphanPipelines = Count(conn, "SELECT COUNT(*) FROM failure_pipelines WHERE failure_id NOT IN (SELECT id FROM failures)");
        CountCheck("No orphan failure_pipelines", orphanPipelines == 0, orphanPipelines != 0 ? $"{orphanPipelines} orphans" : "");

        // 6. No orphan failure_tests
        long orphanTests = Count(conn, "SELECT COUNT(*) FROM failure_tests WHERE failure_id NOT IN (SELECT id FROM failures)");
        CountCheck("No orphan failure_tests", orphanTests == 0, orphanTests != 0 ? $"{orphanTests} orphans" : "");

        // 7. Every failure has at least one pipeline
        List<Row> noPipeline = Select(conn, "SELECT id, title FROM failures WHERE id NOT IN (SELECT failure_id FROM failure_pipelines)");
        CountCheck("Every failure has at least one pipeline", noPipeline.Count == 0,
            noPipeline.Count != 0 ? $"missing: {Python.Repr(noPipeline.Select(r => Python.Tuple(r["id"], r["title"])))}" : "");

        // 8. Every failure has at least one test
        List<Row> noTest = Select(conn, "SELECT id, title FROM failures WHERE id NOT IN (SELECT failure_id FROM failure_tests)");
        CountCheck("Every failure has at least one test", noTest.Count == 0,
            noTest.Count != 0 ? $"missing: {Python.Repr(noTest.Select(r => Python.Tuple(r["id"], r["title"])))}" : "");

        Console.WriteLine("\n=== Data Quality ===");

        // 9. No empty critical fields in failures
        long badFailures = Count(conn,
            """
            SELECT COUNT(*) FROM failures
            WHERE error_message IS NULL OR error_message = ''
               OR test_name IS NULL OR test_name = ''
            """);
        CountCheck("No empty error_message or test_name in failures", badFailures == 0, badFailures != 0 ? $"{badFailures} rows with empty fields" : "");

        // 12. Each unique failure should appear only once in the triage results
        List<Row> duplicates = Select(conn,
            """
            SELECT test_name,
                   SUBSTR(error_message, 1, INSTR(error_message || CHAR(10), CHAR(10)) - 1) as error_sig,
                   COUNT(*) as cnt
            FROM failures
            GROUP BY test_name, error_sig HAVING cnt > 1
            """);
        CountCheck("Each test+error combination is triaged exactly once", duplicates.Count == 0,
            duplicates.Count != 0 ? $"duplicates: {Python.Repr(duplicates.Select(r => Python.Tuple(r[0], r[2])))}" : "");

        // 13. error_message appears verbatim in the console log file
        Console.WriteLine("\n=== Content Accuracy ===");
        if (hasTestResults)
        {
            var mismatches = new List<object>();
            int verified = 0;
            foreach (Row r in Select(conn,
                """
                SELECT f.id, f.error_message, f.source_test_result_id,
                       tr.console_log_path
                FROM failures f
                LEFT JOIN test_results tr ON f.source_test_result_id = tr.id
                WHERE f.error_message IS NOT NULL AND f.error_message != ''
                AND f.failure_category != 'infrastructure'
                """))
            {
                string? path = r.String("console_log_path");
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    // No source_test_result_id or log missing — try any log in the group
                    Row? fallback = Select(conn,
                        """
                        SELECT console_log_path FROM test_results
                        WHERE failure_id = @p0 AND console_log_path IS NOT NULL AND console_log_path != ''
                        LIMIT 1
                        """, r["id"]).FirstOrDefault();
                    if (fallback is not null)
                    {
                        path = fallback.String("console_log_path");
                    }

                    if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    {
                        continue;
                    }
                }

                string logContent = ReadText(path);
                string firstLine = "";
                foreach (string line in r.String("error_message")!.Split('\n'))
                {
                    string stripped = line.Trim();
                    if (stripped.Length != 0)
                    {
                        firstLine = Python.Slice(stripped, 80);
                        break;
                    }
                }

                if (firstLine.Length != 0 && !logContent.Contains(firstLine, StringComparison.Ordinal))
                {
                    mismatches.Add(Python.Tuple(r["id"], Python.Slice(firstLine, 60)));
                }
                else
                {
                    verified++;
                }
            }

            CountCheck("error_message matches console log", mismatches.Count == 0,
                mismatches.Count != 0 ? $"{mismatches.Count} mismatches: {Python.Repr(mismatches.Take(5))}" : $"verified {verified} failure groups");
        }

        // 14. exit_code in test_results matches the console log
        if (hasTestResults)
        {
            List<Row> rows = Select(conn,
                """
                SELECT tr.id, tr.console_log_path, tr.exit_code, f.failure_category
                FROM test_results tr
                JOIN failures f ON tr.failure_id = f.id
                WHERE tr.console_log_path IS NOT NULL AND tr.console_log_path != ''
                AND f.failure_category != 'infrastructure'
                """);
            // Validate once per unique console_log_path (shared logs are valid, just deduplicated by fetch-logs).
            var parsedExitCodes = new Dictionary<string, long?>();
            var exitMismatches = new List<object>();
            int skipped = 0;
            foreach (Row r in rows)
            {
                string path = r.String("console_log_path")!;
                long? dbExit = r.NullableLong("exit_code");
                // Skip rows with NULL (timeout) or -1 (coreclr multi-test) — no meaningful exit code to cross-check.
                if (dbExit is null or -1)
                {
                    skipped++;
                    continue;
                }

                if (!parsedExitCodes.TryGetValue(path, out long? logExit))
                {
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    parsedExitCodes[path] = logExit = ParseExitCode(ReadText(path));
                }

                if (logExit is not null && dbExit != logExit)
                {
                    exitMismatches.Add(Python.Tuple(r["id"], $"db={dbExit} log={logExit}"));
                }
            }

            CountCheck("exit_code matches console log", exitMismatches.Count == 0,
                exitMismatches.Count != 0
                    ? $"{exitMismatches.Count} mismatches: {Python.Repr(exitMismatches.Take(5))}"
                    : $"verified {rows.Count - skipped} rows, skipped {skipped} (NULL/-1 exit codes)");
        }

        // 15. failures.error_message is non-empty for every failure group
        if (hasTestResults)
        {
            List<Row> emptyErrors = Select(conn, "SELECT id, title FROM failures WHERE error_message IS NULL OR error_message = ''");
            CountCheck("Every failure has non-empty error_message", emptyErrors.Count == 0,
                emptyErrors.Count != 0
                    ? $"{emptyErrors.Count} failures with empty error_message: {Python.Repr(emptyErrors.Select(r => Python.Tuple(r["id"], Python.Slice(r.String("title")!, 50))))}"
                    : "");
        }

        // --- Checks based on past mistakes ---

        // 16a. Every failure has a console_log_url populated
        List<Row> noUrl = Select(conn, "SELECT id, title FROM failures WHERE console_log_url IS NULL OR console_log_url = ''");
        CountCheck("Every failure has console_log_url", noUrl.Count == 0,
            noUrl.Count != 0 ? $"missing: {Python.Repr(noUrl.Select(r => Python.Tuple(r["id"], r["title"])))}" : "");

        // 16b. error_message is the managed exception (e.g. "Fatal error.\nSystem.AccessViolationException: ..."),
        // not native debugger output (e.g. "Access violation - code c0000005" or "KERNELBASE!..."), which
        // belongs in analysis.
        string[] nativePatterns = [@"^Access violation - code", @"^KERNELBASE!", @"^ntdll!", @"^coreclr!", @"^(?:first|second) chance"];
        var nativeMessages = new List<object>();
        foreach (Row r in Select(conn, "SELECT id, title, error_message FROM failures WHERE error_message IS NOT NULL"))
        {
            string firstLine = (r.String("error_message") ?? "").Trim().Split('\n')[0].Trim();
            if (nativePatterns.Any(pattern => Regex.IsMatch(firstLine, pattern, RegexOptions.IgnoreCase)))
            {
                nativeMessages.Add(Python.Tuple(r["id"], Python.Slice(firstLine, 60)));
            }
        }

        CountCheck("error_message is managed exception (not native debugger output)", nativeMessages.Count == 0,
            nativeMessages.Count != 0 ? $"{nativeMessages.Count} failures with native debugger text as error_message: {Python.Repr(nativeMessages)}" : "");

        // 16c. NEW failures should not share an error pattern with matched failures. If a failure marked NEW
        // has the same error signature as a failure that IS matched to a GitHub issue, it likely should share
        // that issue (the LLM missed the match). Signature = first 3 non-empty error_message lines + first
        // non-empty stack_trace line (crash site), to distinguish same-exception-type failures with
        // different root causes.
        static string BuildSignature(string? errorMessage, string? stackTrace)
        {
            var lines = new List<string>();
            foreach (string line in (errorMessage ?? "").Split('\n'))
            {
                string s = line.Trim();
                if (s.Length != 0)
                {
                    lines.Add(Python.Slice(s, 120));
                    if (lines.Count >= 3)
                    {
                        break;
                    }
                }
            }

            foreach (string line in (stackTrace ?? "").Split('\n'))
            {
                string s = line.Trim();
                if (s.Length != 0)
                {
                    lines.Add(Python.Slice(s, 120));
                    break;
                }
            }

            return string.Join("\n", lines);
        }

        var matchedPatterns = new Dictionary<string, object?>();
        foreach (Row r in Select(conn,
            "SELECT id, github_issue_number, error_message, stack_trace FROM failures WHERE github_issue_number IS NOT NULL AND error_message IS NOT NULL"))
        {
            string signature = BuildSignature(r.String("error_message"), r.String("stack_trace"));
            if (signature.Length != 0)
            {
                matchedPatterns[signature] = r["github_issue_number"];
            }
        }

        var suspectNew = new List<object>();
        foreach (Row r in Select(conn,
            "SELECT id, title, error_message, stack_trace FROM failures WHERE github_issue_number IS NULL AND error_message IS NOT NULL"))
        {
            string signature = BuildSignature(r.String("error_message"), r.String("stack_trace"));
            if (signature.Length != 0 && matchedPatterns.TryGetValue(signature, out object? issueNumber))
            {
                suspectNew.Add(Python.Tuple(r["id"], r["title"], $"matches #{Python.Str(issueNumber)}"));
            }
        }

        CountCheck("NEW failures don't share error pattern with matched failures", suspectNew.Count == 0,
            suspectNew.Count != 0 ? $"suspect: {Python.Repr(suspectNew)}" : "");

        // 16d. Verify NEW failures have no matching GitHub issue by searching the GitHub API. The LLM may
        // skip or fabricate search results; this actually hits the GitHub Search API for each NEW failure's
        // test_name. Uses the unauthenticated API (10 requests/min), batched with rate-limit pauses.
        List<Row> newFailures = Select(conn, "SELECT id, title, test_name FROM failures WHERE github_issue_number IS NULL");
        var missedMatches = new List<object>();
        int searchFailures = 0;
        var batch = Stopwatch.StartNew();
        for (int i = 0; i < newFailures.Count; i++)
        {
            // Unauthenticated rate limit: 10 requests/min — pause after every 10th request
            if (i > 0 && i % 10 == 0)
            {
                double wait = 60 - batch.Elapsed.TotalSeconds;
                if (wait > 0)
                {
                    Console.WriteLine($"    [INFO] Rate limit: pausing {wait:F0}s before next batch");
                    await Task.Delay(TimeSpan.FromSeconds(wait));
                }

                batch.Restart();
            }

            Row r = newFailures[i];
            string testName = r.String("test_name")!;
            (long Number, string Title, string State)? foundIssue = null;
            try
            {
                string query = Uri.EscapeDataString(testName).Replace("%2F", "/", StringComparison.Ordinal);
                string url = $"https://api.github.com/search/issues?q={query}+repo:dotnet/runtime+is:issue&per_page=5";
                using HttpResponseMessage response = await GetAsync(url, TimeSpan.FromSeconds(15), new() { ["Accept"] = "application/vnd.github+json" });
                EnsureSuccess(response);
                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                foreach (JsonElement item in JsonArray(document.RootElement, "items"))
                {
                    string title = JsonString(item, "title") ?? "";
                    string issueText = title + " " + (JsonString(item, "body") ?? "");
                    if (issueText.Contains(testName, StringComparison.OrdinalIgnoreCase))
                    {
                        foundIssue = (item.GetProperty("number").GetInt64(), Python.Slice(title, 80), JsonString(item, "state") ?? "");
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"    [WARN] GitHub search failed for '{testName}': {e.Message}");
                searchFailures++;
            }

            if (foundIssue is { } found)
            {
                missedMatches.Add(Python.Tuple(r["id"], Python.Slice(r.String("title")!, 50), $"#{found.Number} '{found.Title}' ({found.State})"));
            }
        }

        int searched = newFailures.Count - searchFailures;
        if (searchFailures > 0 && missedMatches.Count != 0)
        {
            // Searches partially failed AND found real misses in what succeeded — FAIL
            CountCheck("NEW failures verified against GitHub search", false,
                $"searched {searched}/{newFailures.Count} (search failed for {searchFailures}), found existing issues for {missedMatches.Count}: {Python.Repr(missedMatches)}");
        }
        else if (searchFailures > 0)
        {
            // Searches partially failed but nothing bad found — WARN only
            CountCheck("NEW failures verified against GitHub search", true,
                $"searched {searched}/{newFailures.Count} (search failed for {searchFailures}); no missed matches in successful searches");
            Console.WriteLine($"    [WARN] {searchFailures} GitHub search requests failed (rate limit / network); check is incomplete but not blocking");
            warnings++;
        }
        else
        {
            CountCheck("NEW failures verified against GitHub search", missedMatches.Count == 0,
                missedMatches.Count != 0
                    ? $"found existing issues for {missedMatches.Count} 'NEW' failures: {Python.Repr(missedMatches)}"
                    : $"confirmed {newFailures.Count} NEW failures have no matching issue");
        }

        // 16f. error_message and stack_trace lines are not cut in the middle: every stored line must appear as
        // a complete line in the console log. This catches truncation bugs where a line is cut mid-sentence.
        if (hasTestResults)
        {
            var truncated = new List<object>();
            int checkedRows = 0;
            // Cache the parsed log lines per unique path to avoid re-reading large files
            var logLinesCache = new Dictionary<string, HashSet<string>?>();
            foreach (Row r in Select(conn,
                """
                SELECT tr.id, tr.console_log_path, tr.error_message, tr.stack_trace
                FROM test_results tr
                WHERE tr.console_log_path IS NOT NULL AND tr.console_log_path != ''
                """))
            {
                string path = r.String("console_log_path")!;
                if (!logLinesCache.TryGetValue(path, out HashSet<string>? logLines))
                {
                    if (!File.Exists(path))
                    {
                        logLinesCache[path] = null;
                        continue;
                    }

                    logLines = [];
                    foreach (string line in ReadText(path).Replace("\r", "", StringComparison.Ordinal).Split('\n'))
                    {
                        string stripped = line.Trim();
                        if (stripped.Length != 0)
                        {
                            logLines.Add(stripped);
                        }
                    }

                    logLinesCache[path] = logLines;
                }

                if (logLines is null)
                {
                    continue;
                }

                foreach ((string fieldName, string? fieldValue) in new[] { ("error_message", r.String("error_message")), ("stack_trace", r.String("stack_trace")) })
                {
                    if (string.IsNullOrEmpty(fieldValue) || fieldValue.StartsWith("N/A", StringComparison.Ordinal) || fieldValue == "?? at ??:0:0 (unresolved)")
                    {
                        continue;
                    }

                    foreach (string line in fieldValue.Split('\n'))
                    {
                        string stripped = line.Trim();
                        // Skip synthetic markers added by the LLM
                        if (stripped.Length == 0 || stripped.StartsWith("(unresolved)", StringComparison.Ordinal) || logLines.Contains(stripped))
                        {
                            continue;
                        }

                        // The line wasn't found as-is. If a log line starts with it, the stored line is truncated.
                        if (logLines.Any(logLine => logLine.Length > stripped.Length && logLine.StartsWith(stripped, StringComparison.Ordinal)))
                        {
                            truncated.Add(Python.Tuple(r["id"], fieldName, Python.Slice(stripped, 60)));
                            break; // one truncated line per field is enough
                        }
                    }
                }

                checkedRows++;
            }

            CountCheck("error_message/stack_trace lines are complete (not truncated)", truncated.Count == 0,
                truncated.Count != 0 ? $"{truncated.Count} truncated: {Python.Repr(truncated.Take(5))}" : $"verified {checkedRows} rows");
        }

        // 16g. Every failure's console_log_url must be valid if it has one
        if (hasTestResults)
        {
            HashSet<string?> validUrls = [.. Select(conn, "SELECT console_log_url FROM test_results").Select(r => r.String("console_log_url"))];
            int badUrls = 0;
            foreach (Row r in Select(conn, "SELECT id, title, console_log_url FROM failures WHERE console_log_url IS NOT NULL"))
            {
                string url = r.String("console_log_url")!;
                // HACK: valid console log URLs ending in this suffix sometimes aren't in test_results; treat them as fine.
                if (validUrls.Contains(url) || url.Contains("?helixlogtype=result", StringComparison.Ordinal))
                {
                    continue;
                }

                Console.WriteLine($"  [FAIL] Invalid console_log_url for failure {Python.Str(r["id"])}: '{url}'");
                badUrls++;
            }

            CountCheck("Every failure has a valid console_log_url", badUrls == 0, badUrls != 0 ? $"{badUrls} URL(s) were invalid (see above)" : "");
        }

        // Report checks (only if --report was passed)
        if (reportPath is not null)
        {
            Console.WriteLine("\n=== Report Sanity ===");
            if (!File.Exists(reportPath))
            {
                CountCheck("Report file exists", false, $"not found: {reportPath}");
            }
            else
            {
                string reportText = ReadText(reportPath);

                // 16. Report file exists and is non-empty
                CountCheck("Report file is non-empty", Python.Len(reportText) > 100, $"{Python.Len(reportText)} chars");

                // 17. Failure count in the report matches the DB (try each heading format)
                long dbFailureCount = Count(conn, "SELECT COUNT(*) FROM failures");
                int reportGroups = Regex.Matches(reportText, @"^FAILURE [0-9]+:", RegexOptions.Multiline).Count;
                if (reportGroups == 0)
                {
                    reportGroups = Regex.Matches(reportText, @"^### [0-9]+\.", RegexOptions.Multiline).Count;
                }

                if (reportGroups == 0)
                {
                    reportGroups = Regex.Matches(reportText, @"^## [0-9]+\.", RegexOptions.Multiline).Count;
                }

                CountCheck("Failure count matches DB", reportGroups == dbFailureCount, $"report={reportGroups}, db={dbFailureCount}");

                // 18. Every failing pipeline mentioned in the report
                List<string> missingInReport = [.. Select(conn, "SELECT name FROM pipelines WHERE result = 'failed'")
                    .Select(r => r.String("name")!).Where(name => !reportText.Contains(name, StringComparison.Ordinal))];
                CountCheck("All failing pipelines mentioned in report", missingInReport.Count == 0,
                    missingInReport.Count != 0 ? $"missing: {Python.Repr(missingInReport)}" : "");

                // 19. Every failure section in the report has a Console Log URL
                var missingConsoleLog = new List<string>();
                foreach (string section in Regex.Split(reportText, @"^-{20,}\s*\n(?=FAILURE [0-9]+:)", RegexOptions.Multiline))
                {
                    if (!Regex.IsMatch(section, @"^FAILURE [0-9]+:"))
                    {
                        continue;
                    }

                    Match title = Regex.Match(section, @"^(FAILURE [0-9]+:.*)");
                    bool hasConsoleLog = Regex.IsMatch(section, @"\*\*Console Log:\*\*\s*(?:\[.*?\]\(https?://\S+\)|<?https?://\S+>?)");
                    if (!hasConsoleLog)
                    {
                        missingConsoleLog.Add(title.Success ? Python.Slice(title.Groups[1].Value, 80) : "?");
                    }
                }

                CountCheck("Every failure section has Console Log URL in report", missingConsoleLog.Count == 0,
                    missingConsoleLog.Count != 0
                        ? $"{missingConsoleLog.Count} missing: " + string.Join(", ", missingConsoleLog.Take(5)) + (missingConsoleLog.Count > 5 ? "..." : "")
                        : "");

                // 20. Report Action Items don't say [NEW] for failures with a linked GitHub issue
                Match actionSection = Regex.Match(reportText, @"Action Items\s*={20,}\s*\n(.*?)(?:={20,}|$)", RegexOptions.Singleline);
                string actionText = actionSection.Success ? actionSection.Groups[1].Value : "";
                var reportMismatched = new List<object>();
                foreach (Row r in Select(conn, "SELECT id, test_name, github_issue_number FROM failures WHERE github_issue_number IS NOT NULL"))
                {
                    string testName = r.String("test_name")!;
                    // Find the action item line for this test name
                    foreach (string line in actionText.Split('\n'))
                    {
                        if (line.Contains(Python.Slice(testName, 40), StringComparison.Ordinal))
                        {
                            if (line.Contains("[NEW]", StringComparison.Ordinal) || line.Contains("needs issue filed", StringComparison.Ordinal))
                            {
                                reportMismatched.Add(Python.Tuple(r["id"], Python.Slice(testName, 50), $"has #{Python.Str(r["github_issue_number"])} but report says NEW"));
                            }

                            break;
                        }
                    }
                }

                CountCheck("Report Action Items consistent with DB issue mapping", reportMismatched.Count == 0,
                    reportMismatched.Count != 0 ? $"{reportMismatched.Count} mismatches: {Python.Repr(reportMismatched)}" : "");
            }
        }

        // Debug log checks (only if --log was passed)
        if (logPath is not null)
        {
            Console.WriteLine("\n=== Debug Log ===");
            if (!File.Exists(logPath))
            {
                CountCheck("Debug log file exists", false, $"not found: {logPath}");
            }
            else
            {
                string logText = ReadText(logPath);

                // 20. Debug log file exists and is non-empty
                CountCheck("Debug log file is non-empty", Python.Len(logText) > 100, $"{Python.Len(logText)} chars");

                // 21. Debug log contains all required step headers
                string[] requiredSteps =
                [
                    "Prerequisites", "Load Pipeline Definitions", "Fetch Latest Builds", "Extract Failed Tests",
                    "Fetch Helix Console Logs", "Triage", "Validate DB", "Generate Report",
                ];
                List<string> missingSteps = [.. requiredSteps.Where(step => !logText.Contains(step, StringComparison.Ordinal))];
                CountCheck("Debug log contains all step headers", missingSteps.Count == 0,
                    missingSteps.Count != 0 ? $"missing: {Python.Repr(missingSteps)}" : $"all {requiredSteps.Length} steps present");

                // 22. Debug log contains a SUMMARY section
                CountCheck("Debug log contains SUMMARY section", logText.Contains("SUMMARY", StringComparison.Ordinal));
            }
        }

        int passedCount = total - failures;
        Console.WriteLine($"\n{new string('=', 40)}");
        Console.WriteLine($"Results: {passedCount}/{total} passed, {failures} failed{(warnings != 0 ? $", {warnings} warnings" : "")}");
        if (failures != 0)
        {
            Console.WriteLine("❌ VALIDATION FAILED — fix issues before publishing report");
            return 1;
        }

        Console.WriteLine("✅ ALL CHECKS PASSED");
        return 0;
    }

    private static bool Check(string name, bool passed, string detail = "", bool warnOnly = false)
    {
        string status = !passed && warnOnly ? "WARN" : passed ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] {name}{(detail.Length != 0 ? $" — {detail}" : "")}");
        return passed;
    }

    // ---------------------------------------------------------------------------------------------
    // report (Step 6): print the report following the template, from the database.
    // ---------------------------------------------------------------------------------------------

    public static int Report(string db, bool validationWarnings)
    {
        if (!File.Exists(db))
        {
            Error($"Error: database {db} not found.");
            return 1;
        }

        using SqliteConnection conn = Open(db);

        // Reports go to the logs/ directory (sibling of scripts/)
        string logsDirectory = Path.Combine(SkillDirectory, "logs");
        Directory.CreateDirectory(logsDirectory);
        DateTime now = DateTime.UtcNow;
        string reportPath = Path.Combine(logsDirectory, $"test-report-{now:yyyy-MM-dd-HHmmss}.md");

        var lines = new List<string>();
        ReportHeader(conn, lines, now);
        ReportPipelineSummary(conn, lines);
        ReportFailureDetails(conn, lines);
        ReportGitHubIssueSummary(conn, lines);
        ReportActionItems(conn, lines, validationWarnings);
        lines.Add(new string('=', 80));
        lines.Add("End of report. Generated by ci-pipeline-monitor skill.");
        lines.Add(new string('=', 80));

        File.WriteAllText(reportPath, (string.Join("\n", lines) + "\n").ReplaceLineEndings());
        Console.WriteLine($"Report written to {reportPath}");
        return 0;
    }

    private static string BuildUrl(object? buildId) => $"https://dev.azure.com/{AdoOrg}/{AdoProject}/_build/results?buildId={Python.Str(buildId)}";

    private static string IssueUrl(Row row, string urlColumn = "github_issue_url", string numberColumn = "github_issue_number") =>
        Python.Truthy(row[urlColumn]) ? row.String(urlColumn)! : $"https://github.com/dotnet/runtime/issues/{Python.Str(row[numberColumn])}";

    private static void ReportHeader(SqliteConnection conn, List<string> output, DateTime now)
    {
        long total = Count(conn, "SELECT COUNT(*) FROM pipelines");
        long skipped = Count(conn, "SELECT COUNT(*) FROM pipelines WHERE result = 'skipped'");

        output.Add(new string('=', 80));
        output.Add("CI Pipeline Monitor — Test Report");
        output.Add($"Date:       {now:yyyy-MM-dd}");
        output.Add($"Org:        {AdoOrg}");
        output.Add($"Project:    {AdoProject}");
        output.Add("Branch:     refs/heads/main");
        output.Add($"Pipelines:  {total} total ({total - skipped} monitored, {skipped} skipped)");
        output.Add(new string('=', 80));
        output.Add("");
    }

    private static void ReportPipelineSummary(SqliteConnection conn, List<string> output)
    {
        long passedCount = Count(conn, "SELECT COUNT(*) FROM pipelines WHERE result = 'succeeded'");
        long failedCount = Count(conn, "SELECT COUNT(*) FROM pipelines WHERE result IN ('failed','partiallySucceeded')");
        long inconclusiveCount = Count(conn, "SELECT COUNT(*) FROM pipelines WHERE result = 'inconclusive'");

        output.Add(new string('=', 80));
        output.Add("Pipeline Summary");
        output.Add(new string('=', 80));
        output.Add("");
        output.Add($"Result: {passedCount} PASS, {failedCount} FAIL, {inconclusiveCount} INCONCLUSIVE (of {passedCount + failedCount + inconclusiveCount} monitored)");
        output.Add("");

        // Passed pipelines
        foreach (Row p in Select(conn, "SELECT name, build_id, build_number FROM pipelines WHERE result = 'succeeded' ORDER BY name"))
        {
            output.Add($"  ✅ {p.String("name")!.PadRight(50)} {p.String("build_number") ?? ""}");
            if (Python.Truthy(p["build_id"]))
            {
                output.Add($"     {BuildUrl(p["build_id"])}");
            }

            output.Add("");
        }

        // Failed pipelines — with unique test names per pipeline
        foreach (Row p in Select(conn, "SELECT name, build_id, build_number FROM pipelines WHERE result IN ('failed','partiallySucceeded') ORDER BY name"))
        {
            output.Add($"  ❌ {p.String("name")!.PadRight(50)} {p.String("build_number") ?? ""}");
            if (Python.Truthy(p["build_id"]))
            {
                output.Add($"     {BuildUrl(p["build_id"])}");
            }

            // Unique test_names failing in this pipeline, with issue info (cap at 5 per failure group)
            var seenTests = new HashSet<string>();
            var groupOrder = new List<long>();
            var groupCounts = new Dictionary<long, int>();
            var groupInfo = new Dictionary<long, Row>();
            foreach (Row row in Select(conn,
                """
                SELECT DISTINCT ft.test_name, f.id as failure_id, f.github_issue_number, f.github_issue_url, f.summary
                FROM failure_tests ft
                JOIN failures f ON ft.failure_id = f.id
                WHERE ft.pipeline_name = @p0
                ORDER BY f.id, ft.test_name
                """, p["name"]))
            {
                string testName = row.String("test_name")!;
                if (!seenTests.Add(testName))
                {
                    continue;
                }

                long failureId = row.Long("failure_id");
                if (!groupCounts.TryGetValue(failureId, out int groupCount))
                {
                    groupOrder.Add(failureId);
                    groupInfo[failureId] = row;
                }

                groupCounts[failureId] = ++groupCount;
                if (groupCount <= 5)
                {
                    if (Python.Truthy(row["github_issue_number"]))
                    {
                        output.Add($"     - [{failureId}] {testName} (#{Python.Str(row["github_issue_number"])}, {IssueUrl(row)})");
                    }
                    else
                    {
                        string brief = Python.Slice(row.String("summary") ?? "", 80);
                        output.Add(brief.Length != 0 ? $"     - [{failureId}] [New] {testName} ({brief})" : $"     - [{failureId}] [New] {testName}");
                    }
                }
            }

            foreach (long failureId in groupOrder)
            {
                int count = groupCounts[failureId];
                if (count > 5)
                {
                    Row row = groupInfo[failureId];
                    output.Add(Python.Truthy(row["github_issue_number"])
                        ? $"     - [{failureId}] ... and {count - 5} more (#{Python.Str(row["github_issue_number"])}, {IssueUrl(row)})"
                        : $"     - [{failureId}] [New] ... and {count - 5} more");
                }
            }

            output.Add("");
        }

        // Inconclusive pipelines (build failed/canceled, 0 test failures from the API)
        foreach (Row p in Select(conn, "SELECT name, build_id, build_number, skip_reason FROM pipelines WHERE result = 'inconclusive' ORDER BY name"))
        {
            string reason = p.String("skip_reason") ?? "unknown";
            output.Add(Python.Truthy(p["build_id"])
                ? $"  ⚠️ [{p.String("name")} {p.String("build_number") ?? ""}]({BuildUrl(p["build_id"])}): INCONCLUSIVE ({reason})"
                : $"  ⚠️ {p.String("name")}: INCONCLUSIVE ({reason})");
        }

        // Skipped pipelines (private/intentional opt-out — never fetched)
        foreach (Row p in Select(conn, "SELECT name, skip_reason FROM pipelines WHERE result = 'skipped' ORDER BY name"))
        {
            output.Add($"  ⏭️ {p.String("name")}: SKIPPED ({p.String("skip_reason") ?? "unknown"})");
        }

        output.Add("");
        output.Add("Notes:");
        output.Add("- ✅ = all tests passed");
        output.Add("- ❌ = one or more test failures");
        output.Add("- ⚠️ = inconclusive (build failed but no test failures detected via Test Results API)");
        output.Add("- ⏭️ = skipped (see reason per pipeline above)");
        output.Add("- [New] = no matching GitHub issue found — may need a new issue filed.");
        output.Add("");
    }

    private static void ReportFailureDetails(SqliteConnection conn, List<string> output)
    {
        output.Add(new string('=', 80));
        output.Add("Failure Details");
        output.Add(new string('=', 80));
        output.Add("");
        output.Add("The following unique test failures were found across all failing pipelines.");
        output.Add("Each failure category is listed once with all affected pipelines.");
        output.Add("");

        foreach (Row fail in Select(conn, "SELECT * FROM failures ORDER BY id"))
        {
            output.Add(new string('-', 80));
            output.Add(FailureTitleLine(fail));
            output.Add(new string('-', 80));

            // GitHub issue line
            if (Python.Truthy(fail["github_issue_number"]))
            {
                output.Add($"GitHub Issue: #{Python.Str(fail["github_issue_number"])} ({IssueUrl(fail)}) — {Python.Str(fail["github_issue_state"])}");
                if (Python.Truthy(fail["github_issue_assigned"]))
                {
                    output.Add($"Assigned to: @{Python.Str(fail["github_issue_assigned"])}");
                }
            }
            else
            {
                output.Add("GitHub Issue: NEW — needs issue filed");
            }

            if (Python.Truthy(fail["labels"]))
            {
                output.Add($"Labels: {Python.Str(fail["labels"])}");
            }

            output.Add($"Failing since: {Python.Str(fail["failing_since_date"])} (build {Python.Str(fail["failing_since_build"])})");
            output.Add("");
            output.Add($"Work item: {Python.Str(fail["work_item"])}");
            output.Add("");

            // Title / Labels / Milestone for issue filing
            output.Add($"Title: Test Failure: {Python.Str(fail["test_name"])}");
            output.Add($"Labels: {fail.String("labels") ?? ""}");
            output.Add($"Milestone: {Python.Str(fail["milestone"])}");
            output.Add("");

            output.Add("Body (paste as-is into GitHub issue):");
            output.Add("<<<");
            output.Add("**Summary:**");
            output.Add($"  {Python.Str(fail["summary"])}");
            output.Add("");

            List<Row> affected = AffectedPipelines(conn, fail);
            output.Add($"**Failed in ({affected.Count}):**");
            foreach (Row ap in affected)
            {
                output.Add($"- [{ap.String("pipeline_name")} {ap.String("build_number") ?? ""}]({BuildUrl(ap["build_id"])})");
            }

            output.Add("");
            AddConsoleLogAndSource(conn, fail, output);
            AddFailedTestsAndErrors(conn, fail, affected, output);
            output.Add(">>>");
            output.Add("");
        }
    }

    private static string FailureTitleLine(Row fail) => Python.Truthy(fail["scope"])
        ? $"FAILURE {Python.Str(fail["id"])}: {Python.Str(fail["title"])} ({Python.Str(fail["scope"])})"
        : $"FAILURE {Python.Str(fail["id"])}: {Python.Str(fail["title"])}";

    // The pipelines a failure was seen in — joined with pipelines to guarantee build_id/build_number.
    private static List<Row> AffectedPipelines(SqliteConnection conn, Row fail) => Select(conn,
        """
        SELECT fp.pipeline_name,
        COALESCE(fp.build_id, p.build_id) AS build_id,
        COALESCE(fp.build_number, p.build_number) AS build_number
        FROM failure_pipelines fp
        LEFT JOIN pipelines p ON fp.pipeline_name = p.name
        WHERE fp.failure_id = @p0 ORDER BY fp.pipeline_name
        """, fail["id"]);

    private static void AddConsoleLogAndSource(SqliteConnection conn, Row fail, List<string> output)
    {
        if (!Python.Truthy(fail["console_log_url"]))
        {
            return;
        }

        output.Add($"**Console Log:** [Console Log]({Python.Str(fail["console_log_url"])})");
        // Show which test result the error_message/stack_trace came from
        if (Python.Truthy(fail["source_test_result_id"]))
        {
            Row? source = Select(conn, "SELECT tr.pipeline_name, tr.build_id, tr.run_name, tr.test_name FROM test_results tr WHERE tr.id = @p0",
                fail["source_test_result_id"]).FirstOrDefault();
            if (source is not null)
            {
                string sourceUrl = $"{BuildUrl(source["build_id"])}&view=ms.vss-test-web.build-test-results-tab";
                output.Add($"**Source:** [{source.String("pipeline_name")} / {source.String("run_name")} / {source.String("test_name")}]({sourceUrl})");
            }
        }

        output.Add("");
    }

    private static void AddFailedTestsAndErrors(SqliteConnection conn, Row fail, List<Row> affected, List<string> output)
    {
        // Failed tests — grouped by pipeline if there are 2+ pipelines
        output.Add("**Failed tests:**");
        output.Add("```");
        if (affected.Count >= 2)
        {
            foreach (Row ap in affected)
            {
                output.Add(ap.String("pipeline_name")!);
                foreach (Row ft in Select(conn, "SELECT DISTINCT run_name FROM failure_tests WHERE failure_id = @p0 AND pipeline_name = @p1 ORDER BY run_name",
                    fail["id"], ap["pipeline_name"]))
                {
                    output.Add($"- {ft.String("run_name")}");
                }
            }
        }
        else
        {
            foreach (Row ft in Select(conn, "SELECT DISTINCT run_name FROM failure_tests WHERE failure_id = @p0 ORDER BY run_name", fail["id"]))
            {
                output.Add($"- {ft.String("run_name")}");
            }
        }

        // Unique test names (cap at 5)
        List<string> testNames = [.. Select(conn, "SELECT DISTINCT test_name FROM failure_tests WHERE failure_id = @p0 ORDER BY test_name", fail["id"])
            .Select(r => r.String("test_name")!)];
        foreach (string testName in testNames.Take(5))
        {
            output.Add($"  - {testName}");
        }

        if (testNames.Count > 5)
        {
            output.Add($"  - ... and {testNames.Count - 5} more");
        }

        output.Add("```");
        output.Add("");

        output.Add("**Error Message:**");
        output.Add("```");
        output.Add(Python.Truthy(fail["error_message"]) ? fail.String("error_message")! : "N/A");
        output.Add("```");
        output.Add("");

        output.Add("**Stack Trace:**");
        output.Add("```");
        output.Add(Python.Truthy(fail["stack_trace"]) ? fail.String("stack_trace")! : "N/A");
        output.Add("```");
        output.Add("");

        output.Add("**Analysis:**");
        output.Add(Python.Truthy(fail["analysis"]) ? fail.String("analysis")! : "<TODO: Analysis>");
    }

    // GitHub Issue Summary from the failures table (source of truth): failures with github_issue_number are
    // listed as known issues, the others as [New].
    private static void ReportGitHubIssueSummary(SqliteConnection conn, List<string> output)
    {
        output.Add(new string('=', 80));
        output.Add("GitHub Issue Summary");
        output.Add(new string('=', 80));
        output.Add("");

        var seenIssues = new HashSet<string>();
        var known = new List<Row>();
        var newFailures = new List<Row>();
        foreach (Row f in Select(conn,
            """
            SELECT f.id, f.title, f.test_name, f.github_issue_number,
                   f.github_issue_url, f.github_issue_state, f.github_issue_assigned,
                   f.labels,
                   (SELECT COUNT(DISTINCT pipeline_name) FROM failure_pipelines WHERE failure_id = f.id) AS pipe_count
            FROM failures f ORDER BY f.id
            """))
        {
            if (Python.Truthy(f["github_issue_number"]))
            {
                if (seenIssues.Add(Python.Str(f["github_issue_number"])))
                {
                    known.Add(f);
                }
            }
            else
            {
                newFailures.Add(f);
            }
        }

        foreach (Row row in known)
        {
            output.Add($"  #{Python.Str(row["github_issue_number"])} ({IssueUrl(row)})");
            output.Add($"    {Python.Str(row["title"])}");
            string assigned = Python.Truthy(row["github_issue_assigned"]) ? $" | Assigned: @{Python.Str(row["github_issue_assigned"])}" : "";
            output.Add($"    State: {(Python.Truthy(row["github_issue_state"]) ? row.String("github_issue_state") : "OPEN")}{assigned} | Pipelines affected: {Python.Str(row["pipe_count"])}");
            output.Add("");
        }

        foreach (Row row in newFailures)
        {
            output.Add($"  [New] Test Failure: {Python.Str(row["test_name"])}");
            output.Add($"    No matching GitHub issue found. Affects {Python.Str(row["pipe_count"])} pipeline(s).");
            if (Python.Truthy(row["labels"]))
            {
                output.Add($"    Suggested labels: {Python.Str(row["labels"])}");
            }

            output.Add("");
        }
    }

    // Action Items — things a human needs to act on: issues to file (NEW failures), high impact failures
    // (known issues affecting many pipelines or legs), and unresolved validation warnings.
    private static void ReportActionItems(SqliteConnection conn, List<string> output, bool validationWarnings)
    {
        output.Add(new string('=', 80));
        output.Add("Action Items");
        output.Add(new string('=', 80));
        output.Add("");

        List<Row> rows = Select(conn,
            """
            SELECT f.id, f.title, f.test_name, f.github_issue_number,
                   f.github_issue_url, f.failure_category,
                   (SELECT COUNT(*) FROM test_results WHERE failure_id = f.id) AS test_count,
                   (SELECT COUNT(DISTINCT pipeline_name) FROM failure_pipelines WHERE failure_id = f.id) AS pipe_count
            FROM failures f
            ORDER BY
                (SELECT COUNT(DISTINCT pipeline_name) FROM failure_pipelines WHERE failure_id = f.id) DESC,
                (SELECT COUNT(*) FROM test_results WHERE failure_id = f.id) DESC,
                f.id
            """);

        List<Row> newIssues = [.. rows.Where(r => !Python.Truthy(r["github_issue_number"]))];
        // High impact: affects >1 pipeline OR >5 individual test results
        List<Row> highImpact = [.. rows.Where(r => Python.Truthy(r["github_issue_number"]) && (r.Long("pipe_count") > 1 || r.Long("test_count") > 5))];

        output.Add("### 🆕 Issues to File");
        output.Add("");
        if (newIssues.Count != 0)
        {
            foreach (Row row in newIssues)
            {
                output.Add($"- [NEW] {Python.Str(row["test_name"])} ({row.Long("test_count")} test(s), {row.Long("pipe_count")} pipeline(s))");
                output.Add($"  See FAILURE {Python.Str(row["id"])} above for pre-formatted issue body.");
                output.Add("");
            }
        }
        else
        {
            output.Add("None — all failures matched to existing GitHub issues.");
            output.Add("");
        }

        if (highImpact.Count != 0)
        {
            output.Add("### 🔥 High Impact Failures");
            output.Add("");
            foreach (Row row in highImpact)
            {
                output.Add($"- {Python.Str(row["test_name"])} — #{Python.Str(row["github_issue_number"])} ({row.Long("test_count")} test(s), {row.Long("pipe_count")} pipeline(s))");
                output.Add($"  {IssueUrl(row)}");
                output.Add("");
            }
        }

        if (validationWarnings)
        {
            output.Add("### 👁️ Needs Review");
            output.Add("");
            output.Add("- Unresolved validation warnings — see debug log for details.");
            output.Add("");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // update-github: GitHub issues and comments from the database. Requires `gh repo set-default`.
    // ---------------------------------------------------------------------------------------------

    public static int UpdateGitHub(string db, bool go)
    {
        if (!File.Exists(db))
        {
            Error($"Error: database {db} not found.");
            return 1;
        }

        (int probeExitCode, _, string probeError) = RunProcess("gh", ["repo", "set-default", "-v"], Timeout.InfiniteTimeSpan);
        if (probeExitCode != 0 || probeError.Length != 0)
        {
            Error("You need to perform gh repo set-default");
            return 1;
        }

        using SqliteConnection conn = Open(db);
        int errorCount = 0;
        foreach (Row fail in Select(conn, "SELECT * FROM failures ORDER BY id"))
        {
            try
            {
                UpdateOneFailure(conn, fail, go);
            }
            catch (Exception e)
            {
                errorCount++;
                Console.WriteLine($"Failed processing failure #{Python.Str(fail["id"])}; continuing: {e.Message}");
            }
        }

        if (errorCount != 0)
        {
            Error("An error occurred, see output above");
            return 1;
        }

        return 0;
    }

    private static void UpdateOneFailure(SqliteConnection conn, Row fail, bool go)
    {
        Console.WriteLine($"--- {FailureTitleLine(fail)} ---");

        List<string> command = ["gh", "issue"];
        bool creatingNewIssue = !Python.Truthy(fail["github_issue_number"]);
        if (!creatingNewIssue)
        {
            Console.WriteLine($"GitHub Issue: #{Python.Str(fail["github_issue_number"])} ({IssueUrl(fail)}) — {Python.Str(fail["github_issue_state"])}");
            command.AddRange(["comment", IssueUrl(fail)]);
        }
        else
        {
            Console.WriteLine("GitHub Issue: NEW — creating new issue");
            command.Add("create");
            if (Python.Truthy(fail["labels"]))
            {
                foreach (string label in fail.String("labels")!.Split(','))
                {
                    if (label.Trim() is { Length: > 0 } stripped)
                    {
                        command.AddRange(["--label", stripped]);
                    }
                }
            }

            command.AddRange(["--title", $"Test Failure: {Python.Str(fail["test_name"])}"]);
            if (Python.Truthy(fail["milestone"]))
            {
                command.AddRange(["--milestone", fail.String("milestone")!]);
            }
        }

        var output = new List<string>();
        if (creatingNewIssue)
        {
            output.Add("**Summary:**");
            output.Add($"  {Python.Str(fail["summary"])}");
            output.Add("");
        }

        // Skip the builds that already have a stamp file
        string stampsDirectory = Path.Combine(ScriptDirectory(), "stamps");
        Directory.CreateDirectory(stampsDirectory);
        string StampPath(Row ap) => Path.Combine(stampsDirectory, $"{Python.Str(ap["build_id"])}.stamp");
        List<Row> affected = [.. AffectedPipelines(conn, fail).Where(ap => !File.Exists(StampPath(ap)))];
        if (affected.Count == 0)
        {
            Console.WriteLine("All affected builds have stamps; skipping.");
            return;
        }

        output.Add($"**Failed in ({affected.Count}):**");
        foreach (Row ap in affected)
        {
            output.Add($"- [{ap.String("pipeline_name")} {ap.String("build_number") ?? ""}]({BuildUrl(ap["build_id"])})");
        }

        output.Add("");
        AddConsoleLogAndSource(conn, fail, output);
        if (creatingNewIssue)
        {
            AddFailedTestsAndErrors(conn, fail, affected, output);
        }

        output.Add("");
        output.Add("**Generated by ci-pipeline-monitor/scripts/CiPipelineMonitor.cs**");

        string bodyPath = Path.GetTempFileName();
        File.WriteAllText(bodyPath, string.Join("\n", output));
        command.AddRange(["--body-file", bodyPath]);

        Console.WriteLine(Python.Repr(command));
        if (go)
        {
            (int exitCode, _, _) = RunProcess(command[0], command[1..], Timeout.InfiniteTimeSpan, captureOutput: false);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"'{string.Join(' ', command)}' exited with code {exitCode}");
            }

            foreach (Row ap in affected)
            {
                File.WriteAllText(StampPath(ap), "ok");
            }
        }
        else
        {
            Console.WriteLine($"--- {bodyPath} ---");
            foreach (string line in output)
            {
                Console.WriteLine(line);
            }

            Console.WriteLine($"--- END {bodyPath} ---");
        }

        Console.WriteLine();
        Console.WriteLine();

        // Not in a finally, so a failed command can be retried manually with the same body file.
        try
        {
            File.Delete(bodyPath);
        }
        catch (IOException)
        {
            // Failures to delete the temp file (e.g. locked by a virus scanner) are unimportant.
        }
    }

    // ---------------------------------------------------------------------------------------------
    // query: ad-hoc SQL against the database during triage (lookups, INSERT/UPDATE of triage tables).
    // ---------------------------------------------------------------------------------------------

    public static int Query(string db, string? sql, string? sqlFile, bool json)
    {
        if ((sql is null) == (sqlFile is null))
        {
            Error("Pass either the SQL to run or --sql-file <path>.");
            return 1;
        }

        if (!File.Exists(db))
        {
            Error($"Error: database {db} not found.");
            return 1;
        }

        using SqliteConnection conn = Open(db);
        using SqliteCommand command = conn.CreateCommand();
        command.CommandText = sql ?? File.ReadAllText(sqlFile!);
        using SqliteDataReader reader = command.ExecuteReader();
        do
        {
            if (reader.FieldCount == 0)
            {
                continue;
            }

            string[] columns = [.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)];
            var rows = new List<object?[]>();
            while (reader.Read())
            {
                rows.Add([.. Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i))]);
            }

            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(rows.Select(row => columns.Zip(row).ToDictionary(c => c.First, c => c.Second)),
                    new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            else
            {
                Console.WriteLine(string.Join('\t', columns));
                foreach (object?[] row in rows)
                {
                    Console.WriteLine(string.Join('\t', row.Select(value => value is null ? "NULL" : Convert.ToString(value, CultureInfo.InvariantCulture))));
                }
            }
        }
        while (reader.NextResult());

        if (reader.RecordsAffected > 0)
        {
            Console.WriteLine($"{reader.RecordsAffected} row(s) affected");
        }

        return 0;
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    private static void Error(string message) => Console.Error.WriteLine(message);

    // Reads a text file the way Python's text mode does (UTF-8 with replacement, universal newlines).
    private static string ReadText(string path) =>
        Encoding.UTF8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ci-pipeline-monitor");
        return client;
    }

    private static async Task<HttpResponseMessage> GetAsync(string url, TimeSpan timeout, Dictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (headers is not null)
        {
            foreach ((string name, string value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        // The whole response body is read within the timeout (HttpCompletionOption.ResponseContentRead).
        using var cancellation = new CancellationTokenSource(timeout);
        return await s_http.SendAsync(request, cancellation.Token);
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP Error {(int)response.StatusCode}: {response.ReasonPhrase}", null, response.StatusCode);
        }
    }

    private static string? JsonString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static IEnumerable<JsonElement> JsonArray(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, IEnumerable<string> arguments, TimeSpan timeout, bool captureOutput = true)
    {
        var startInfo = new ProcessStartInfo(fileName) { RedirectStandardOutput = captureOutput, RedirectStandardError = captureOutput, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)!;
        Task<string> stdout = captureOutput ? process.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        Task<string> stderr = captureOutput ? process.StandardError.ReadToEndAsync() : Task.FromResult("");
        if (!process.WaitForExit(timeout == Timeout.InfiniteTimeSpan ? -1 : (int)timeout.TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{fileName}' timed out after {timeout.TotalSeconds} seconds");
        }

        return (process.ExitCode, stdout.Result, stderr.Result);
    }

    private static SqliteConnection Open(string db)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        conn.Open();
        return conn;
    }

    private static SqliteCommand CreateCommand(SqliteConnection conn, string sql, object?[] parameters)
    {
        SqliteCommand command = conn.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < parameters.Length; i++)
        {
            command.Parameters.AddWithValue($"@p{i}", parameters[i] ?? DBNull.Value);
        }

        return command;
    }

    private static int Execute(SqliteConnection conn, string sql, params object?[] parameters)
    {
        using SqliteCommand command = CreateCommand(conn, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static long Count(SqliteConnection conn, string sql) => Convert.ToInt64(Select(conn, sql)[0][0], CultureInfo.InvariantCulture);

    private static List<Row> Select(SqliteConnection conn, string sql, params object?[] parameters)
    {
        using SqliteCommand command = CreateCommand(conn, sql, parameters);
        using SqliteDataReader reader = command.ExecuteReader();
        string[] columns = [.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)];
        var rows = new List<Row>();
        while (reader.Read())
        {
            rows.Add(new Row(columns, [.. Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i))]));
        }

        return rows;
    }
}

// A database row, accessible by column name or position.
sealed class Row(string[] columns, object?[] values)
{
    public object? this[int index] => values[index];
    public object? this[string column] => values[Array.FindIndex(columns, c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)) is int i and >= 0
        ? i
        : throw new KeyError(column)];

    public string? String(string column) => this[column] is { } value ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    public string? String(int index) => this[index] is { } value ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    public long Long(string column) => Convert.ToInt64(this[column], CultureInfo.InvariantCulture);
    public long? NullableLong(string column) => this[column] is { } value ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;

    private sealed class KeyError(string column) : Exception($"No column '{column}'");
}

// Formatting that matches the Python scripts the agent instructions were written against.
static class Python
{
    public static bool Truthy(object? value) => value switch
    {
        null => false,
        string s => s.Length != 0,
        long l => l != 0,
        double d => d != 0,
        _ => true,
    };

    // str(value): None for missing values.
    public static string Str(object? value) => value is null ? "None" : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    // len() and value[:length] count code points, not UTF-16 code units.
    public static int Len(string value) => value.EnumerateRunes().Count();

    public static string Slice(string value, int length)
    {
        int end = 0;
        for (int count = 0; end < value.Length && count < length; count++)
        {
            end += char.IsSurrogatePair(value, end) ? 2 : 1;
        }

        return value[..end];
    }

    public static object Tuple(params object?[] items) => new PyTuple(items);

    // repr() of strings, numbers, None, tuples and lists.
    public static string Repr(object? value) => value switch
    {
        null => "None",
        string s => ReprString(s),
        PyTuple t => t.Items.Length == 1 ? $"({Repr(t.Items[0])},)" : $"({string.Join(", ", t.Items.Select(Repr))})",
        System.Collections.IEnumerable items => $"[{string.Join(", ", items.Cast<object?>().Select(Repr))}]",
        _ => Str(value),
    };

    private static string ReprString(string s)
    {
        char quote = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
        var builder = new StringBuilder().Append(quote);
        foreach (char c in s)
        {
            builder.Append(c switch
            {
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when c == quote => $"\\{c}",
                _ => c.ToString(),
            });
        }

        return builder.Append(quote).ToString();
    }

    private sealed record PyTuple(object?[] Items);
}
