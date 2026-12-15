# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

# Checks whether the given portable executables (e.g. EXE, DLL) were compiled with PGO.
# Requires link.exe on PATH (run from a Visual Studio developer environment).
# Exits with 1 if any file was not compiled with PGO, or 2 if a file could not be found or inspected.

param(
    [Parameter(Mandatory = $true, ValueFromRemainingArguments = $true)]
    [string[]] $Files
)

$ErrorActionPreference = 'Stop'

# Matches the coffgrp debug directory entry: four hex fields followed by the
# technology tag in parentheses (PGU = PGO optimized, PGI = instrumented, LTCG, ...).
$pgoPattern = 'coffgrp(?:\s+[0-9A-F]+){4}\s+\((\S*)\)'

$success = $true
foreach ($file in $Files) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        [Console]::Error.WriteLine("ERROR: Could not find file $file")
        exit 2
    }

    $headers = & link /dump /headers $file 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        [Console]::Error.WriteLine($headers)
        [Console]::Error.WriteLine("ERROR: 'link /dump /headers $file' failed with exit code $LASTEXITCODE")
        exit 2
    }

    $tech = 'UNKNOWN'
    $match = [regex]::Match($headers, $pgoPattern)
    if ($match.Success) {
        $tech = $match.Groups[1].Value
    }

    if ($tech -ceq 'PGU') {
        Write-Output "${file}: compiled with PGO ($tech)"
    }
    else {
        Write-Output "${file}: NOT compiled with PGO ($tech)"
        $success = $false
    }
}

if (-not $success) {
    [Console]::Error.WriteLine('ERROR: The files listed above must be compiled with PGO')
    exit 1
}

exit 0
