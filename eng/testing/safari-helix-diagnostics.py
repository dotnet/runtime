# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from contextlib import closing
from datetime import datetime
from http.client import HTTPConnection, HTTPException
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
import tempfile
from threading import Thread
import time
from urllib.parse import quote


CERT_SAVE_ERROR = "There was an error saving the HTTPS developer certificate to the current user personal certificate store."
LOG_SIGNALS = {
    "SafariDriver reported a launch refusal": r"safaridriver could not launch",
    "Safari remote automation": r"remote automation",
    "Configuration": r"not configured|not enabled|not allowed",
    "Authorization": r"authoriz|authenticat|not permitted|permission denied",
    "Authorization denied": r"errAuthorizationDenied|authorization (?:was )?(?:denied|failed)|permission denied",
    "Authorization interaction not allowed": r"errAuthorizationInteractionNotAllowed",
    "Authorization canceled": r"errAuthorizationCanceled",
    "Privacy policy": r"\bTCC\b|com\.apple\.TCC",
    "GUI session": r"GUI session|graphical session|bootstrap",
    "XPC connection": r"\bXPC\b",
    "Keychain": r"keychain|SecItemAdd|SecKeychain",
    "User interaction not allowed": r"interaction is not allowed|errSecInteractionNotAllowed",
    "Missing keychain or item": r"errSecNoSuchKeychain|errSecItemNotFound|keychain .*not found",
    "Duplicate keychain item": r"errSecDuplicateItem|item already exists",
}


def summarize(output):
    # Never copy a log message verbatim to a public artifact.
    signals = [name for name, pattern in LOG_SIGNALS.items() if re.search(pattern, output, re.IGNORECASE)]
    codes = sorted(set(re.findall(
        r"\b(?:OSStatus|NSOSStatusErrorDomain\s+Code)\s*[:=]?\s*\(?(-?[0-9]{1,10})\b",
        output, re.IGNORECASE,
    )))
    if codes:
        signals.append(f"OSStatus: {', '.join(codes[:10])}")
    return signals or ["No recognized diagnostic signals."]


def write_report(report, lines):
    try:
        report.write_text("\n".join(lines) + "\n", encoding="utf-8")
    except OSError:
        print(f"warning: could not write {report.name}", file=sys.stderr)


def dev_certs(report):
    try:
        result = subprocess.run(
            ["dotnet", "dev-certs", "https", "--verbose"],
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace",
        )
    except OSError as error:
        status = f"Could not run dotnet dev-certs https (errno {error.errno})."
        print(status, file=sys.stderr)
        write_report(report, [status])
        return 127 if isinstance(error, FileNotFoundError) else 126
    if result.returncode == 0:
        return 0

    exit_code = result.returncode if result.returncode > 0 else 128 - result.returncode
    status = f"dotnet dev-certs https exited with {exit_code}."
    print(status, file=sys.stderr)
    if CERT_SAVE_ERROR in result.stdout:
        print(CERT_SAVE_ERROR, file=sys.stderr)
        status += f"\n{CERT_SAVE_ERROR}"
    write_report(report, [status, *summarize(result.stdout)])
    return exit_code


def driver_log(window, predicate):
    try:
        result = subprocess.run(
            ["/usr/bin/log", "show", *window, "--style", "compact", "--info", "--predicate", predicate],
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace", timeout=15,
        )
    except subprocess.TimeoutExpired:
        return ["SafariDriver unified log query timed out."]
    except OSError as error:
        return [f"Could not run the unified log query (errno {error.errno})."]

    return [f"SafariDriver unified log query exited with {result.returncode}.", *summarize(result.stdout)]


SAFARI_AUTH_LOGS = '((process == "authd" OR process == "securityd") AND eventMessage CONTAINS[c] "safaridriver")'


def safari_driver(report):
    if not report.is_file() and not report.with_name("safari-probe.txt").is_file():
        write_report(report, driver_log(["--last", "5m"], f'process == "safaridriver" OR {SAFARI_AUTH_LOGS}'))


def probe_command(args, label, lines):
    try:
        result = subprocess.run(
            args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
            encoding="utf-8", errors="replace", timeout=10,
        )
    except subprocess.TimeoutExpired:
        lines.append(f"{label} timed out.")
    except OSError as error:
        lines.append(f"{label} could not run (errno {error.errno}).")
    else:
        lines.append(f"{label}: exit {result.returncode}.")
        return result
    return None


def probe_environment(lines):
    try:
        matches_console_user = Path("/dev/console").stat().st_uid == os.getuid()
        lines.append(f"Worker owns the graphical console: {matches_console_user}.")
    except OSError as error:
        lines.append(f"Could not check graphical console ownership (errno {error.errno}).")

    probe_command(["/bin/launchctl", "print", f"gui/{os.getuid()}"], "Worker GUI launchd domain", lines)
    manager = probe_command(["/bin/launchctl", "managername"], "Probe launchd context", lines)
    if manager is not None and manager.returncode == 0:
        name = manager.stdout.strip()
        if name not in ("Aqua", "Background", "LoginWindow", "StandardIO", "System"):
            name = "unrecognized"
        lines.append(f"Probe launchd session type: {name}.")

    cert = probe_command(["dotnet", "dev-certs", "https", "--check"], "HTTPS development certificate check", lines)
    if cert is not None:
        if cert.returncode == 0:
            lines.append("A valid HTTPS development certificate is present.")
        elif "no valid certificate found" in cert.stdout.lower():
            lines.append("No valid HTTPS development certificate was found.")


def webdriver_request(port, method, path, body=None, timeout=10):
    with closing(HTTPConnection("127.0.0.1", port, timeout=timeout)) as connection:
        headers = {"Content-Type": "application/json"} if body is not None else {}
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        return response.status, response.read(64 * 1024)


class ProbePage(BaseHTTPRequestHandler):
    title = "Safari Helix probe"

    def do_GET(self):
        body = f"<!doctype html><title>{self.title}</title>".encode("ascii")
        self.send_response(200)
        self.send_header("Content-Type", "text/html")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def probe_navigation(port, session_path, lines):
    with ThreadingHTTPServer(("127.0.0.1", 0), ProbePage) as page:
        thread = Thread(target=page.serve_forever)
        thread.start()
        try:
            url = f"http://127.0.0.1:{page.server_port}/"
            status, _ = webdriver_request(port, "POST", f"{session_path}/url", json.dumps({"url": url}))
            lines.append(f"Navigate to loopback page: HTTP {status}.")
            if status != 200:
                return False

            status, body = webdriver_request(port, "GET", f"{session_path}/title")
            response = json.loads(body) if status == 200 else None
            matches = isinstance(response, dict) and response.get("value") == ProbePage.title
            lines.append(f"Read page title: HTTP {status}; expected title matched: {matches}.")
            return matches
        finally:
            page.shutdown()
            thread.join()


def probe_session(driver, port, lines):
    deadline = time.monotonic() + 10
    while time.monotonic() < deadline:
        if driver.poll() is not None:
            lines.append(f"SafariDriver exited before answering GET /status (process status {driver.returncode}).")
            return 1
        try:
            status, _ = webdriver_request(port, "GET", "/status", timeout=1)
            break
        except (ConnectionRefusedError, TimeoutError):
            time.sleep(0.25)
    else:
        lines.append("SafariDriver did not answer GET /status within the startup budget.")
        return 1

    lines.append(f"GET /status: HTTP {status}.")
    if status != 200:
        return 1

    status, body = webdriver_request(port, "POST", "/session", '{"capabilities":{"alwaysMatch":{"browserName":"safari"}}}')
    lines.append(f"POST /session: HTTP {status}.")
    if status != 200:
        lines.extend(summarize(body.decode("utf-8", errors="replace")))
        return 1

    response = json.loads(body)
    value = response.get("value") if isinstance(response, dict) else None
    session = value.get("sessionId") if isinstance(value, dict) else None
    if not isinstance(session, str) or not session:
        lines.append("The session response did not contain a session ID.")
        return 1

    session_path = f"/session/{quote(session, safe='')}"
    try:
        navigated = probe_navigation(port, session_path, lines)
    finally:
        status, _ = webdriver_request(port, "DELETE", session_path)
        lines.append(f"DELETE /session: HTTP {status}.")
    return 0 if navigated and status == 200 else 1


def probe(report):
    lock = Path("/tmp/wasmtestonsafari.lock")
    lines = []
    try:
        probe_environment(lines)
        deadline = time.monotonic() + 60
        while True:
            try:
                lock.mkdir()
                break
            except FileExistsError:
                if time.monotonic() >= deadline:
                    lines.append("Timed out waiting for the Safari test lock.")
                    return 1
                time.sleep(1)

        try:
            with socket.socket() as listener:
                listener.bind(("127.0.0.1", 0))
                port = listener.getsockname()[1]

            with tempfile.TemporaryFile() as output:
                started = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
                driver = subprocess.Popen(["/usr/bin/safaridriver", "-p", str(port)], stdout=output, stderr=subprocess.STDOUT)
                try:
                    return probe_session(driver, port, lines)
                finally:
                    if driver.poll() is None:
                        driver.terminate()
                        try:
                            driver.wait(timeout=5)
                        except subprocess.TimeoutExpired:
                            driver.kill()
                            driver.wait(timeout=5)
                    output.seek(0)
                    lines.append("SafariDriver output signals:")
                    lines.extend(summarize(output.read(64 * 1024).decode("utf-8", errors="replace")))
                    lines.append("Unified log signals since driver launch:")
                    lines.extend(driver_log(
                        ["--start", started],
                        f'(process == "safaridriver" AND processID == {driver.pid}) OR {SAFARI_AUTH_LOGS}',
                    ))
        finally:
            lock.rmdir()
    except (OSError, HTTPException, ValueError, subprocess.TimeoutExpired) as error:
        lines.append(f"SafariDriver probe failed: {type(error).__name__}.")
        return 1
    finally:
        for step in ("GET /status", "POST /session", "Navigate to loopback page", "Read page title", "DELETE /session"):
            if not any(line.startswith(f"{step}:") for line in lines):
                lines.append(f"{step}: no result.")
        write_report(report, lines)
        print("\n".join(lines))


if __name__ == "__main__":
    upload_root = Path(os.environ["HELIX_WORKITEM_UPLOAD_ROOT"])
    report_path = upload_root / "safari-diagnostics.txt"
    if sys.argv[1] == "probe":
        sys.exit(probe(upload_root / "safari-probe.txt"))
    if sys.argv[1] == "dev-certs":
        sys.exit(dev_certs(report_path))
    if sys.argv[1] == "safari-driver":
        safari_driver(report_path)
    else:
        sys.exit("Unrecognized Safari Helix diagnostics command.")
