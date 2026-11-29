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
        $stateFile = Join-Path $env:LOCALAPPDATA 'ZhuoBrowser-smoke\state\smoke\smoke.json'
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
        Write-Host ("smoke ok: blocked={0} reader={1} frozen={2} woke={3} download={4} popup={5} network={6} settings={7} library={8} quickSites={9} theme={10} wallpaper={11} tabStrip={12} extensions={13} extManager={14} userScript={15} extSync={16}" -f `
            $report.blockedCount, $report.readerActive, $report.memorySaverFrozen, $report.restoredAfterFreeze, `
            $report.downloadCompleted, $report.popupNavigated, $report.networkNavigation, `
            $report.settingsPanelCaptured, $report.libraryPanelCaptured, $report.homeQuickSites, `
            $report.defaultTheme, $report.customWallpaperShown, $report.tabStripDoubleClickOpensTab, `
            $report.extensionRows, $report.extensionPendingAdopted, $report.userScriptRuns, $report.extensionSyncPushed)
        Copy-Item (Split-Path -Parent $stateFile) (Join-Path $dist 'smoke-report') -Recurse -Force
        $process.Dispose()
    }
}

# 5. Ship a zip next to the folder, with a short readme for testers.
$readme = @'
卓阅浏览器 Windows 桌面版
=========================

运行
  ZhuoBrowser.exe           直接双击运行；首次启动会创建 WebView2 用户目录。
  需要 Windows 10 1903+ 与 WebView2 运行时（Windows 11 已内置）。

数据位置
  %LOCALAPPDATA%\ZhuoBrowser\state\settings.json   设置
  %LOCALAPPDATA%\ZhuoBrowser\state\session.json    会话（含固定/缩放/滚动位置/最近关闭）
  %LOCALAPPDATA%\ZhuoBrowser\state\history.json    浏览记录
  %LOCALAPPDATA%\ZhuoBrowser\state\bookmarks.json  书签、文件夹与主页收藏
  %LOCALAPPDATA%\ZhuoBrowser\state\downloads.json  下载记录
  %LOCALAPPDATA%\ZhuoBrowser\state\reading-list.json 稍后阅读
  %LOCALAPPDATA%\ZhuoBrowser\state\articles      离线文章
  %LOCALAPPDATA%\ZhuoBrowser\state\bing-wallpapers.json 必应壁纸归档
  %LOCALAPPDATA%\ZhuoBrowser\state\extensions.json 已加载扩展
  %LOCALAPPDATA%\ZhuoBrowser\state\extensions      扩展目录
  %LOCALAPPDATA%\ZhuoBrowser\state\update.json     更新清单（可选）
  %LOCALAPPDATA%\ZhuoBrowser\state\account.json    登录凭据（DPAPI 加密）
  %LOCALAPPDATA%\ZhuoBrowser\state\wallpaper    壁纸缓存
  %LOCALAPPDATA%\ZhuoBrowser\state\icons           站点图标缓存
  %LOCALAPPDATA%\ZhuoBrowser\WebView2              WebView2 用户数据（Cookie、缓存）
  下载文件保存在 %USERPROFILE%\Downloads\ZhuoBrowser

快捷键
  Ctrl+T / Ctrl+Shift+N   新建标签页 / 隐私标签页
  Ctrl+Shift+T            恢复关闭的标签页
  Ctrl+W                  关闭标签页
  Ctrl+L                  定位地址栏
  Ctrl+R / F5             刷新
  Ctrl+F                  页内查找
  Ctrl+D                  收藏 / 编辑收藏
  Ctrl+H / Ctrl+J         书签与记录 / 下载
  Ctrl+,                  设置
  Ctrl+P / Ctrl+S         打印 / 保存网页
  Ctrl+Shift+S            保存到稍后阅读
  Ctrl+Shift+B            侧边栏
  Ctrl+Shift+D            分屏
  Ctrl+ + / Ctrl+ - / Ctrl+0  放大 / 缩小 / 重置本站缩放
  Ctrl+1 … Ctrl+9         切换到第 N 个 / 最后一个标签页
  F9                      阅读模式
  F11                     全屏
  Ctrl+Shift+E            扩展程序管理器
  Alt+← / Alt+→           后退 / 前进
  双击标签栏空白处        新建标签页（双击标签页本身：最大化 / 还原）

扩展程序
  扩展程序管理器（Ctrl+Shift+E）支持加载已解压的 Chrome/Edge 扩展，也可以直接安装 .zip / .crx
  扩展包（解压到 %LOCALAPPDATA%\ZhuoBrowser\state\extensions\packages），导入
  Tampermonkey / Greasemonkey 的 .user.js 用户脚本（元数据会转成 MV3 content script），
  或一键导入本机 Chrome/Edge/Chromium 里已安装的扩展（每个扩展取最新版本，已装的自动跳过）。
  启用状态、固定状态与站点权限会随账号同步；代码与安装目录不会上传，其他设备上显示为
  「来自其他设备」，在本机安装同一扩展后自动沿用这些设置。

新标签页
  右上角「背景」随时更换壁纸（无背景 / 品牌色渐变 / 必应每日壁纸 / 本地图片）；
  默认使用必应每日壁纸，取不到时回退为品牌色渐变。
  快捷访问默认显示 6 个常用站点，右键可编辑、移除、排序，网格末尾的「+」可自行添加。
  主题：设置 → 外观 → 主题（浅色为默认，可选深色或跟随系统）。

诊断
  ZhuoBrowser.exe --smoke   无界面自检：拦截、阅读模式、隐私标签、个人资料、扩展与扩展管理器、收藏与文件夹、图库面板、侧边栏、分屏、
                            稍后阅读、内存节省与滚动恢复、账号与设置/书签同步、更新、网络导航、新标签页快捷访问与壁纸、
                            主题切换、标签栏双击、会话持久化，截图与结果写到
                            %LOCALAPPDATA%\ZhuoBrowser-smoke\state\smoke\（独立于真实配置）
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
