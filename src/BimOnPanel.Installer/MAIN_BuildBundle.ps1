# ============================================================
# [파일 역할] 6개 조합(Revit·AutoCAD × 2025/2026/2027)을 하나의 .bundle로 빌드·조립
# [핵심 함수] Build-All — 버전별 빌드 후 Contents\<제품><버전>\ 배치 / New-PackageContents — 매니페스트 생성
# [연결 문서] docs/USAGE.md #배포, BIMON_PANEL_SPEC.md F7 · 스킬 autodesk-marketplace-publishing Part 4
# [최종 동기화] 2026-12-01
# ============================================================

[CmdletBinding()]
param(
    [string]   $Configuration = "Release",
    [string[]] $Versions      = @("2025", "2026", "2027"),
    [string]   $OutputRoot,
    [switch]   $SkipBuild,
    [switch]   $Zip
)

$ErrorActionPreference = "Stop"
# $PSScriptRoot는 param 기본값에서 비어 있을 수 있어(PS 5.1, -File 실행) 본문에서 해석한다
$scriptDir  = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo       = Resolve-Path (Join-Path $scriptDir "..\..")
if (-not $OutputRoot) { $OutputRoot = Join-Path $repo "dist" }
$bundleName = "BimOnPanel.bundle"
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$bundleDir  = [IO.Path]::GetFullPath((Join-Path $OutputRoot $bundleName))
if ([IO.Path]::GetDirectoryName($bundleDir) -ne $OutputRoot.TrimEnd('\')) { throw "잘못된 번들 경로" }

# AutoCAD 릴리스 코드 (레지스트리 실측: 2025=R25.0, 2026=R25.1, 2027=R26.0)
$acadSeries = @{ "2025" = "R25.0"; "2026" = "R25.1"; "2027" = "R26.0" }
# 2027부터 .NET 10
function Get-Tfm([string]$v) { if ([int]$v -ge 2027) { "net10.0-windows" } else { "net8.0-windows" } }

function Build-Host([string]$project, [string]$prop, [string]$version) {
    if ($SkipBuild) { return }
    Write-Host "  빌드: $project $version ($Configuration)" -ForegroundColor DarkGray
    & dotnet build (Join-Path $repo "src\$project") -c $Configuration "-p:$prop=$version" -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "$project $version 빌드 실패" }
}

function Copy-Payload([string]$project, [string]$version, [string]$targetDir) {
    $src = Join-Path $repo "src\$project\bin\$version\$Configuration\$(Get-Tfm $version)"
    if (-not (Test-Path $src)) { throw "빌드 산출물이 없습니다: $src" }
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    # pdb는 배포에서 제외 (용량·불필요)
    Copy-Item "$src\*" $targetDir -Recurse -Force -Exclude "*.pdb"
}

function New-RevitAddin([string]$targetDir) {
    # Assembly 경로는 .addin 위치 기준 상대 경로 — 번들이 어디에 설치되든 동작한다
    @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>BimOn Panel</Name>
    <Assembly>BimOnPanel.Revit.dll</Assembly>
    <AddInId>8f3a2b1c-6d4e-4a90-9c21-b5e7d0f1a2b3</AddInId>
    <FullClassName>BimOnPanel.Revit.App</FullClassName>
    <VendorId>PARK</VendorId>
    <VendorDescription>Park Jung Geun (sojunbeer119@gmail.com) — BimOn Panel (Powered by Claude)</VendorDescription>
  </AddIn>
</RevitAddIns>
"@ | Set-Content (Join-Path $targetDir "BimOnPanel.addin") -Encoding UTF8
}

function New-PackageContents {
    $comps = foreach ($v in $Versions) {
        # Revit: .addin 매니페스트를 ModuleName으로 지정 (스킬 Part 4 제품별 차이)
        @"
  <Components Description="Revit $v">
    <RuntimeRequirements OS="Win64" Platform="Revit" SeriesMin="R$v" SeriesMax="R$v" />
    <ComponentEntry AppName="BimOnPanel" Version="$appVersion" ModuleName="./Contents/Revit$v/BimOnPanel.addin"
                    AppDescription="Revit 안의 AI 동료 패널" />
  </Components>
  <Components Description="AutoCAD $v">
    <RuntimeRequirements OS="Win64" Platform="AutoCAD*" SeriesMin="$($acadSeries[$v])" SeriesMax="$($acadSeries[$v])" />
    <ComponentEntry AppName="BimOnPanel" Version="$appVersion" ModuleName="./Contents/AutoCAD$v/BimOnPanel.AutoCAD.dll"
                    AppDescription="AutoCAD 안의 AI 동료 패널"
                    LoadOnAutoCADStartup="False" LoadOnCommandInvocation="True">
      <Commands GroupName="BIMONPANEL">
        <Command Global="BIMONPANEL" Local="BIMONPANEL" />
      </Commands>
    </ComponentEntry>
  </Components>
"@
    }

    @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0" Version="$appVersion" ProductCode="{B1A7C3D2-9E45-4F80-A6C1-3D5E7F901B22}"
                    Name="BimOn Panel" Description="BIM 프로그램 안에서 AI에게 바로 묻는 패널 (Powered by Claude)"
                    Author="Park Jung Geun" ProductType="Application"
                    AppNameSpace="appstore.exchange.autodesk.com"
                    HelpFile="./Contents/README.html">
  <CompanyDetails Name="Park Jung Geun" Email="sojunbeer119@gmail.com" />
$($comps -join "`r`n")
</ApplicationPackage>
"@ | Set-Content (Join-Path $bundleDir "PackageContents.xml") -Encoding UTF8
}

function New-Readme([string]$contentsDir) {
    @"
<!DOCTYPE html><html lang="ko"><head><meta charset="utf-8"><title>BimOn Panel 사용 안내</title>
<style>body{font-family:'Malgun Gothic',sans-serif;max-width:720px;margin:32px auto;line-height:1.7;color:#1a1a1f}
code{background:#f1f1f4;padding:2px 6px;border-radius:4px}h2{margin-top:28px}</style></head><body>
<h1>BimOn Panel</h1>
<p>BIM 프로그램 안에서 화면을 떠나지 않고 AI에게 바로 묻는 패널입니다. Powered by Claude.</p>
<h2>여는 방법</h2>
<ul>
  <li><b>Revit</b> — 리본 <b>애드인 탭 → BimOn 패널 → BimOn Panel</b></li>
  <li><b>AutoCAD</b> — 명령행에 <code>BIMONPANEL</code> 입력</li>
</ul>
<h2>처음 한 번만 필요한 준비</h2>
<ol>
  <li>Claude Code 설치 (설치기가 자동 확인): <code>irm https://claude.ai/install.ps1 | iex</code></li>
  <li>터미널에서 <code>claude auth login</code> — 브라우저로 claude.ai 계정 로그인 1회</li>
</ol>
<p>로그인된 claude.ai 계정을 사용합니다. 별도 API 키는 필요하지 않습니다. 실제 사용 한도와 청구는 계정에서 확인하세요.</p>
<h2>주요 기능</h2>
<ul>
  <li>객체를 선택하고 물으면 문서·선택 정보가 자동으로 첨부됩니다.</li>
  <li>[📷] 버튼으로 화면을 캡처해 펜으로 표시하고 그 부분을 물을 수 있습니다.</li>
  <li>모델을 바꾸는 작업은 <b>제안 카드</b>로 먼저 확인받습니다. 응답 후 모델 반영 여부와 도구의 되돌리기 범위를 확인하세요.</li>
  <li>대화는 문서별로 이어지며, [⇄ 데스크톱]으로 내용을 내보내거나 지원되는 CLI 세션을 이어갑니다.</li>
</ul>
<h2>문제가 생기면</h2>
<p>패널 하단 상태줄에 사유가 표시됩니다. 로그인 만료라면 <code>claude auth login</code> 후 [연결] 버튼을 누르세요.</p>
</body></html>
"@ | Set-Content (Join-Path $contentsDir "README.html") -Encoding UTF8
}

# ---------- 실행 ----------
$appVersion = "1.1.3"

Write-Host "BimOn Panel 번들 빌드 ($Configuration, 버전: $($Versions -join ', '))" -ForegroundColor Cyan
if (Test-Path $bundleDir) { Remove-Item -LiteralPath $bundleDir -Recurse -Force }
$contents = Join-Path $bundleDir "Contents"
New-Item -ItemType Directory -Path $contents -Force | Out-Null

foreach ($v in $Versions) {
    Build-Host "BimOnPanel.Revit"   "RevitVersion" $v
    Build-Host "BimOnPanel.AutoCAD" "AcadVersion"  $v

    $revitDir = Join-Path $contents "Revit$v"
    Copy-Payload "BimOnPanel.Revit" $v $revitDir
    New-RevitAddin $revitDir

    Copy-Payload "BimOnPanel.AutoCAD" $v (Join-Path $contents "AutoCAD$v")
    Write-Host "  담음: Revit$v, AutoCAD$v" -ForegroundColor DarkGray
}

New-Readme $contents
New-PackageContents

$size = [math]::Round((Get-ChildItem $bundleDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)
Write-Host "완료: $bundleDir ($size MB)" -ForegroundColor Green

if ($Zip) {
    $zipPath = Join-Path $OutputRoot "BimOnPanel-$appVersion.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path $bundleDir -DestinationPath $zipPath
    Write-Host "압축: $zipPath" -ForegroundColor Green
}
