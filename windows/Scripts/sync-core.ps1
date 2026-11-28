<#
  Copies the generated core snapshot into the Windows app's asset folder.

  The repo rule is that shared scripts, rules and tokens are authored once in core/
  (js and rules are themselves generated from AppConstants.ets and the filter lists)
  and copied by each native shell. Windows follows ios/Scripts/sync-core.sh and
  android/Scripts/sync-core.sh so CI can diff the result and fail on drift.

  Everything here is byte-for-byte: the files are UTF-8 JavaScript and JSON, and
  Windows PowerShell 5.1's text cmdlets would re-encode them.
#>
[CmdletBinding()]
param(
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$jsSource = Join-Path $root 'core/js'
$rulesSource = Join-Path $root 'core/rules/android-network.json'
$tokensSource = Join-Path $root 'core/tokens/color.json'
$assetsRoot = Join-Path $PSScriptRoot '..\assets'

foreach ($path in @($jsSource, $rulesSource, $tokensSource)) {
    if (-not (Test-Path $path)) {
        throw "missing core asset '$path' - run: cd core && npm run export-js && npm run export-rules"
    }
}

$assetsRoot = (Resolve-Path (Join-Path $assetsRoot '.')).Path

# relative path -> absolute source path
$expected = [ordered]@{}
Get-ChildItem $jsSource -Filter *.js | ForEach-Object {
    $expected["js/$($_.Name)"] = $_.FullName
}
$expected['rules/android-network.json'] = (Resolve-Path $rulesSource).Path
$expected['tokens/color.json'] = (Resolve-Path $tokensSource).Path

function Get-FileHashOrNull([string]$path) {
    if (-not (Test-Path $path)) {
        return $null
    }
    return (Get-FileHash -Path $path -Algorithm SHA256).Hash
}

if ($Check) {
    $drift = @()
    foreach ($relative in $expected.Keys) {
        $target = Join-Path $assetsRoot $relative
        if (-not (Test-Path $target)) {
            $drift += "missing: $relative"
            continue
        }
        if ((Get-FileHashOrNull $target) -ne (Get-FileHashOrNull $expected[$relative])) {
            $drift += "drifted: $relative"
        }
    }

    $jsTarget = Join-Path $assetsRoot 'js'
    if (Test-Path $jsTarget) {
        Get-ChildItem $jsTarget -Filter *.js | ForEach-Object {
            if (-not $expected.Contains("js/$($_.Name)")) {
                $drift += "stale: js/$($_.Name)"
            }
        }
    }

    if ($drift.Count -gt 0) {
        $drift | ForEach-Object { Write-Error $_ -ErrorAction Continue }
        throw 'windows/assets is out of sync - run: powershell -File windows/Scripts/sync-core.ps1'
    }

    Write-Host 'windows/assets matches core/'
    return
}

$jsTarget = Join-Path $assetsRoot 'js'
foreach ($folder in @($jsTarget, (Join-Path $assetsRoot 'rules'), (Join-Path $assetsRoot 'tokens'))) {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
}

Get-ChildItem $jsTarget -Filter *.js -ErrorAction SilentlyContinue | Remove-Item -Force
foreach ($relative in $expected.Keys) {
    $target = Join-Path $assetsRoot $relative
    $parent = Split-Path -Parent $target
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
    Copy-Item -Path $expected[$relative] -Destination $target -Force
}

Write-Host "copied $($expected.Count) core assets into windows/assets"
