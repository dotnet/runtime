# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

from contextlib import closing
from http.client import HTTPConnection, HTTPException
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
import tempfile
import time
from urllib.parse import quote


CERT_SAVE_ERROR = "There was an error saving the HTTPS developer certificate to the current user personal certificate store."
LOG_SIGNALS = {
    "SafariDriver reported a launch refusal": r"safaridriver could not launch",
    "Safari remote automation": r"remote automation",
    "Configuration": r"not configured|not enabled|not allowed",
    "Authorization": r"authoriz|authenticat|not permitted|permission denied",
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


def safari_driver(report):
    if report.is_file():
        return

    try:
        result = subprocess.run(
            ["/usr/bin/log", "show", "--last", "5m", "--style", "compact", "--info",
             "--predicate", 'process == "safaridriver" OR '
             '((process == "authd" OR process == "securityd") AND eventMessage CONTAINS[c] "safaridriver")'],
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace", timeout=15,
        )
    except subprocess.TimeoutExpired:
        write_report(report, ["SafariDriver unified log query timed out."])
        return
    except OSError as error:
        write_report(report, [f"Could not run the unified log query (errno {error.errno})."])
        return

    write_report(report, [f"SafariDriver unified log query exited with {result.returncode}.", *summarize(result.stdout)])


def webdriver_request(port, method, path, body=None, timeout=10):
    with closing(HTTPConnection("127.0.0.1", port, timeout=timeout)) as connection:
        headers = {"Content-Type": "application/json"} if body is not None else {}
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        return response.status, response.read(64 * 1024)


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

    status, _ = webdriver_request(port, "DELETE", f"/session/{quote(session, safe='')}")
    lines.append(f"DELETE /session: HTTP {status}.")
    return 0 if status == 200 else 1


def probe(report):
    lock = Path("/tmp/wasmtestonsafari.lock")
    lines = []
    try:
        try:
            matches_console_user = Path("/dev/console").stat().st_uid == os.getuid()
            lines.append(f"Worker owns the graphical console: {matches_console_user}.")
        except OSError as error:
            lines.append(f"Could not check graphical console ownership (errno {error.errno}).")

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
                    lines.extend(summarize(output.read(64 * 1024).decode("utf-8", errors="replace")))
        finally:
            lock.rmdir()
    except (OSError, HTTPException, ValueError, subprocess.TimeoutExpired) as error:
        lines.append(f"SafariDriver probe failed: {type(error).__name__}.")
        return 1
    finally:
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
