# ============================================================
# [파일 역할] 사내 배포 설치기 — 번들을 ApplicationPlugins에 배치하고 설정·환경을 준비
# [핵심 함수] Install-Bundle — 번들 복사(자동 로드) / Install-Config — mcp·panel 설정 배치
# [연결 문서] docs/USAGE.md #설치, BIMON_PANEL_SPEC.md F7 · 스킬 autodesk-marketplace-publishing Part 4
# [최종 동기화] 2026-11-08
# ============================================================

[CmdletBinding()]
param(
    [string] $BundlePath,
    [switch] $AllUsers,            # 전체 사용자 설치 (관리자 권한 필요)
    [switch] $AutoInstallClaude,
    [switch] $RemoveDevAddins,     # 개발용 .addin(레포 경로 참조) 제거 — 중복 로드 방지
    [switch] $Uninstall
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $BundlePath) { $BundlePath = Join-Path $scriptDir "..\..\dist\BimOnPanel.bundle" }

# per-user가 기본 — 관리자 권한이 필요 없고 Revit 2027의 경로 변경(ProgramData→Program Files) 영향도 받지 않는다
$pluginsRoot = if ($AllUsers) { "$env:ProgramFiles\Autodesk\ApplicationPlugins" }
               else           { "$env:APPDATA\Autodesk\ApplicationPlugins" }
$target      = Join-Path $pluginsRoot "BimOnPanel.bundle"
$bimonData   = Join-Path $env:APPDATA "BimOn"
$target = [IO.Path]::GetFullPath($target)
if ([IO.Path]::GetDirectoryName($target) -ne [IO.Path]::GetFullPath($pluginsRoot).TrimEnd('\')) { throw "잘못된 설치 경로" }
if (Get-Process Revit,acad -ErrorAction SilentlyContinue) { throw "Revit/AutoCAD 종료 후 설치하세요." }

function Install-Bundle {
    if (-not (Test-Path (Join-Path $BundlePath "PackageContents.xml"))) {
        throw "번들이 없습니다: $BundlePath  (먼저 MAIN_BuildBundle.ps1 을 실행하세요)"
    }
    if (Test-Path $target) {
        $backupDir = Join-Path $bimonData "backups"
        New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
        $backupPath = Join-Path $backupDir ("BimOnPanel-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".zip")
        Compress-Archive -LiteralPath $target -DestinationPath $backupPath
        Write-Host "  기존 설치 백업: $backupPath" -ForegroundColor DarkGray
        Remove-Item -LiteralPath $target -Recurse -Force
    }
    New-Item -ItemType Directory -Path $pluginsRoot -Force | Out-Null
    Copy-Item $BundlePath $target -Recurse -Force
    Write-Host "  [OK] 번들 설치: $target" -ForegroundColor Green
}

function Install-Config {
    New-Item -ItemType Directory -Path $bimonData -Force | Out-Null
    $repoConfig = Join-Path $PSScriptRoot "..\..\config"
    foreach ($f in Get-ChildItem $repoConfig -Filter "mcp*.json" -ErrorAction SilentlyContinue) {
        $dest = Join-Path $bimonData $f.Name
        if (Test-Path $dest) { Write-Host "  [건너뜀] 기존 설정 유지: $($f.Name)" -ForegroundColor DarkGray }
        else { Copy-Item $f.FullName $dest; Write-Host "  [OK] 설정 배치: $($f.Name)" -ForegroundColor Green }
    }
}

function Test-DevAddins {
    # 개발 중 Debug 빌드가 뿌린 .addin이 남아 있으면 번들과 함께 두 번 로드된다(리본 버튼 중복)
    $found = @()
    foreach ($dir in Get-ChildItem "$env:APPDATA\Autodesk\Revit\Addins" -Directory -ErrorAction SilentlyContinue) {
        $f = Join-Path $dir.FullName "BimOnPanel.addin"
        if (Test-Path $f) { $found += $f }
    }
    if (-not $found) { return }

    if ($RemoveDevAddins) {
        $found | ForEach-Object { Remove-Item $_ -Force; Write-Host "  [OK] 개발용 매니페스트 제거: $_" -ForegroundColor Green }
    }
    else {
        Write-Host "  [주의] 개발용 .addin이 남아 있어 패널이 두 번 로드될 수 있습니다:" -ForegroundColor Yellow
        $found | ForEach-Object { Write-Host "         $_" -ForegroundColor Yellow }
        Write-Host "         제거하려면 -RemoveDevAddins 옵션으로 다시 실행하세요." -ForegroundColor Yellow
    }
}

function Uninstall-All {
    if (Test-Path $target) { Remove-Item -LiteralPath $target -Recurse -Force; Write-Host "  제거됨: $target" -ForegroundColor Green }
    else { Write-Host "  설치된 번들 없음: $target" -ForegroundColor DarkGray }
    Write-Host "  설정($bimonData)과 대화 기록은 남겨 둡니다. 필요하면 직접 삭제하세요." -ForegroundColor DarkGray
}

# ---------- 실행 ----------
Write-Host "BimOn Panel 설치" -ForegroundColor Cyan

if ($Uninstall) { Uninstall-All; return }

if ($AllUsers -and -not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
        ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "-AllUsers 설치는 관리자 권한으로 실행해야 합니다."
}

Install-Bundle
Install-Config
Test-DevAddins

Write-Host "환경 점검" -ForegroundColor Cyan
. (Join-Path $PSScriptRoot "UTIL_Bootstrap.ps1")
$env0 = Test-Environment
if ($AutoInstallClaude -and -not $env0.ClaudeCli) {
    $env0 = & (Join-Path $PSScriptRoot "UTIL_Bootstrap.ps1") -AutoInstallClaude
}

Write-Host ""
Write-Host "설치 완료 — Revit/AutoCAD를 다시 시작하세요." -ForegroundColor Cyan
Write-Host "  Revit   : 애드인 탭 → BimOn 패널 → BimOn Panel" -ForegroundColor Gray
Write-Host "  AutoCAD : 명령행에 BIMONPANEL (NETLOAD 불필요)" -ForegroundColor Gray
