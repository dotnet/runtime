# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import os
from pathlib import Path
import re
import subprocess
import sys


CERT_SAVE_ERROR = "There was an error saving the HTTPS developer certificate to the current user personal certificate store."
LOG_SIGNALS = {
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
        print("warning: could not write safari-diagnostics.txt", file=sys.stderr)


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


if __name__ == "__main__":
    report_path = Path(os.environ["HELIX_WORKITEM_UPLOAD_ROOT"]) / "safari-diagnostics.txt"
    if sys.argv[1] == "dev-certs":
        sys.exit(dev_certs(report_path))
    if sys.argv[1] == "safari-driver":
        safari_driver(report_path)
    else:
        sys.exit("Unrecognized Safari Helix diagnostics command.")
