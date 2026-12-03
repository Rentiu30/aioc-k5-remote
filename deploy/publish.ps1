# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

<#
.SYNOPSIS
    Publishes self-contained aioc-k5-remote builds for Linux.
.DESCRIPTION
    Runs `dotnet publish` of src/AiocK5Remote.Server (Release, self-contained) for each runtime identifier into
    artifacts/publish/<rid>. The TypeScript UI is compiled by the build itself (build/TypeScript.targets).
.PARAMETER Rids
    Runtime identifiers to publish. Default: linux-x64 and linux-arm64.
.EXAMPLE
    ./deploy/publish.ps1
    ./deploy/publish.ps1 -Rids linux-arm64
#>
[CmdletBinding()]
param(
    [ValidateSet('linux-x64', 'linux-arm64')]
    [string[]] $Rids = @('linux-x64', 'linux-arm64')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/AiocK5Remote.Server/AiocK5Remote.Server.csproj'

foreach ($rid in $Rids) {
    $out = Join-Path $root "artifacts/publish/$rid"
    Write-Host "Publishing $rid -> $out"
    & dotnet publish $project -c Release -r $rid --self-contained true -o $out
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $rid (exit code $LASTEXITCODE)."
    }

    foreach ($required in @('AiocK5Remote.Server', 'wwwroot/js/app.js', 'wwwroot/js/rx-worklet.js', 'wwwroot/js/tx-worklet.js', 'libSystem.IO.Ports.Native.so')) {
        if (-not (Test-Path (Join-Path $out $required))) {
            throw "Publish output for $rid is missing $required."
        }
    }
}

Write-Host 'Publish complete.'
