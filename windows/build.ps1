<#
  Builds the Windows shell into windows/dist and, unless skipped, proves it runs.

  Steps: canonical-asset drift check -> core tests -> publish (self-contained win-x64)
         -> --smoke run of the published exe -> zip.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$SkipSmoke
)

$ErrorActionPreference = 'Stop'
$windowsRoot = $PSScriptRoot
$repoRoot = Split-Path -Parent $windowsRoot
$scriptsDir = Join-Path $windowsRoot 'Scripts'
$dist = Join-Path $windowsRoot 'dist'
$publishDir = Join-Path $dist 'ZhuoBrowser-win-x64'
$appProject = Join-Path $windowsRoot 'src\ZhuoBrowser.App\ZhuoBrowser.App.csproj'
$testProject = Join-Path $windowsRoot 'tests\ZhuoBrowser.Core.Tests\ZhuoBrowser.Core.Tests.csproj'

function Invoke-Step([string]$label, [scriptblock]$action) {
    Write-Host ''
    Write-Host "==> $label" -ForegroundColor Cyan
    & $action
    if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) {
        throw "$label failed (exit $LASTEXITCODE)"
    }
}

# 1. Shared scripts/rules must match core/ exactly; never build a drifted copy.
Invoke-Step 'Check core asset drift' {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $scriptsDir 'sync-core.ps1') -Check
}

# 2. Policy tests (URL parsing, blocker, session, reader, suggestions).
if (-not $SkipTests) {
    Invoke-Step 'Run core tests' {
        dotnet test $testProject -c $Configuration --nologo --verbosity minimal
    }
}

# 3. Publish. Framework-dependent would be smaller, but a self-contained folder runs on a
#    machine without the .NET desktop runtime installed.
if (Test-Path $dist) {
    Remove-Item $dist -Recurse -Force
}

Invoke-Step 'Publish win-x64' {
    # Note: do NOT add IncludeNativeLibrariesForSelfExtract here. With it, the SDK stops
    # publishing the 1.9 MB rule table (assets/rules/android-network.json), and the shipped
    # browser silently blocks nothing. Native WebView2/WPF DLLs next to the exe are fine.
    dotnet publish $appProject -c $Configuration -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:DebugType=none -p:GenerateDocumentationFile=false -o $publishDir --nologo
}

$rulesFile = Join-Path $publishDir 'assets\rules\android-network.json'
if (-not (Test-Path $rulesFile)) {
    throw "publish is missing $rulesFile - the ad-block rule table would be empty"
}

$exe = Join-Path $publishDir 'ZhuoBrowser.exe'
if (-not (Test-Path $exe)) {
    throw "publish did not produce $exe"
}

# 4. Smoke test the published binary: it must render, block a rule, enter reader mode, and
#    keep private tabs out of session.json.
if (-not $SkipSmoke) {
    Invoke-Step 'Smoke test published build' {
        $stateFile = Join-Path $env:LOCALAPPDATA 'ZhuoBrowser\state\smoke\smoke.json'
        Remove-Item $stateFile -Force -ErrorAction SilentlyContinue
        $process = Start-Process -FilePath $exe -ArgumentList '--smoke' -PassThru
        if (-not $process.WaitForExit(180000)) {
            $process.Kill()
            throw 'smoke test timed out'
        }

        if ($process.ExitCode -ne 0) {
            $report = if (Test-Path $stateFile) { Get-Content $stateFile -Raw } else { '(no smoke.json)' }
            throw "smoke test failed (exit $($process.ExitCode)):`n$report"
        }

        $report = Get-Content $stateFile -Raw | ConvertFrom-Json
        Write-Host ("smoke ok: blocked={0} reader={1} network={2} settings={3}" -f `
            $report.blockedCount, $report.readerActive, $report.networkNavigation, $report.settingsPanelCaptured)
        Copy-Item (Split-Path -Parent $stateFile) (Join-Path $dist 'smoke-report') -Recurse -Force
        $process.Dispose()
    }
}

# 5. Ship a zip next to the folder, with a short readme for testers.
$readme = @'
卓阅浏览器 Windows 预览版
=========================

运行
  ZhuoBrowser.exe           直接双击运行；首次启动会创建 WebView2 用户目录。
  需要 Windows 10 1903+ 与 WebView2 运行时（Windows 11 已内置）。

数据位置
  %LOCALAPPDATA%\ZhuoBrowser\state     设置 / 会话 / 历史 / 书签 (JSON)
  %LOCALAPPDATA%\ZhuoBrowser\WebView2  WebView2 用户数据（Cookie、缓存）
  下载文件保存在 %USERPROFILE%\Downloads\ZhuoBrowser

快捷键
  Ctrl+T / Ctrl+Shift+N   新建标签页 / 隐私标签页
  Ctrl+W                  关闭标签页
  Ctrl+L                  定位地址栏
  Ctrl+R / F5             刷新
  Ctrl+F                  页内查找
  Ctrl+D                  加入书签
  Ctrl+H / Ctrl+J         浏览记录 / 下载
  Ctrl+,                  设置
  F9                      阅读模式
  Alt+← / Alt+→           后退 / 前进

诊断
  ZhuoBrowser.exe --smoke   无界面自检：拦截、阅读模式、隐私标签、截图，结果写到
                            %LOCALAPPDATA%\ZhuoBrowser\state\smoke\smoke.json
'@
Set-Content -Path (Join-Path $publishDir 'README.txt') -Value $readme -Encoding UTF8

$zip = Join-Path $dist 'ZhuoBrowser-win-x64.zip'
Invoke-Step 'Zip package' {
    if (Test-Path $zip) {
        Remove-Item $zip -Force
    }

    # WebView2 helper processes can still hold the exe for a moment after the smoke run exits;
    # retry instead of failing the build on that race.
    for ($attempt = 1; $attempt -le 4; $attempt++) {
        try {
            Compress-Archive -Path $publishDir -DestinationPath $zip -CompressionLevel Optimal
            return
        }
        catch {
            if ($attempt -eq 4) {
                throw
            }

            Start-Sleep -Seconds 2
        }
    }
}

$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ''
Write-Host "Package: $zip ($sizeMb MB)" -ForegroundColor Green
Write-Host "Folder : $publishDir"
