#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Fetches the W3C conformance suites pinned in tests/suites.json into tests/suites/<name>.

.DESCRIPTION
  Each suite is fetched at exactly its pinned commit with a shallow fetch, so the download is one
  snapshot rather than the full history. Existing checkouts at the right commit are left alone.

.PARAMETER Suite
  Fetch only the named suites (for example "qt3"). Defaults to all.
#>
param(
    [string[]] $Suite
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$config = Get-Content (Join-Path $root 'tests/suites.json') -Raw | ConvertFrom-Json
$suitesDir = Join-Path $root 'tests/suites'
New-Item -ItemType Directory -Force $suitesDir | Out-Null

foreach ($entry in $config.suites.PSObject.Properties) {
    $name = $entry.Name
    if ($Suite -and $name -notin $Suite) { continue }
    $pin = $entry.Value
    $target = Join-Path $suitesDir $name

    if ($pin.archive) {
        $marker = Join-Path $target '.sha256'
        if ((Test-Path $marker) -and ((Get-Content $marker -Raw).Trim() -eq $pin.sha256)) {
            Write-Host "$name is already at $($pin.sha256)"
            continue
        }
        Write-Host "Fetching $name from $($pin.archive)"
        $zip = Join-Path ([IO.Path]::GetTempPath()) "$name-$([guid]::NewGuid()).zip"
        Invoke-WebRequest -Uri $pin.archive -OutFile $zip
        $actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $pin.sha256) { Remove-Item $zip; throw "SHA-256 mismatch for ${name}: expected $($pin.sha256), got $actual" }
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        New-Item -ItemType Directory -Force $target | Out-Null
        Expand-Archive $zip $target -Force
        Remove-Item $zip
        Set-Content $marker $pin.sha256
        continue
    }


    if (Test-Path (Join-Path $target '.git')) {
        $current = (git -C $target rev-parse HEAD).Trim()
        if ($current -eq $pin.commit) {
            Write-Host "$name is already at $($pin.commit)"
            continue
        }
    }
    else {
        New-Item -ItemType Directory -Force $target | Out-Null
        git -C $target init --quiet
        git -C $target remote add origin $pin.repository
    }

    Write-Host "Fetching $name at $($pin.commit) from $($pin.repository)"
    git -C $target fetch --quiet --depth 1 origin $pin.commit
    if ($LASTEXITCODE -ne 0) { throw "git fetch failed for $name" }
    git -C $target -c advice.detachedHead=false checkout --quiet --force FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { throw "git checkout failed for $name" }
}
