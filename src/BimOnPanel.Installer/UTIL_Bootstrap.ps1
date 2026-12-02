# ============================================================
# [파일 역할] 설치 후 실행 환경 점검 — Claude Code 설치·로그인·API 키 부재 확인 (스펙 F7)
# [핵심 함수] Test-Environment — 4가지 점검 결과를 반환하고 사람이 읽을 안내를 출력
# [연결 문서] docs/USAGE.md #설치, BIMON_PANEL_SPEC.md F7 · §6 Phase 0 DoD⑤
# [최종 동기화] 2026-11-08
# ============================================================

[CmdletBinding()]
param([switch]$AutoInstallClaude)

function Test-Environment {
    $result = [ordered]@{ WebView2 = $false; ClaudeCli = $false; LoggedIn = $false; NoApiKey = $false }

    # 1) WebView2 런타임 — 패널 UI의 전제
    $keys = @(
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
    )
    foreach ($k in $keys) {
        $v = Get-ItemProperty $k -ErrorAction SilentlyContinue
        if ($v -and $v.pv) { $result.WebView2 = $true; Write-Host "  [OK] WebView2 런타임 $($v.pv)" -ForegroundColor Green; break }
    }
    if (-not $result.WebView2) {
        Write-Host "  [필요] WebView2 런타임 없음 — https://go.microsoft.com/fwlink/p/?LinkId=2124703 에서 설치" -ForegroundColor Yellow
    }

    # 2) Claude Code CLI
    $claude = Get-Command claude -ErrorAction SilentlyContinue
    if ($claude) {
        $result.ClaudeCli = $true
        Write-Host "  [OK] Claude Code $(& claude --version 2>$null)" -ForegroundColor Green
    }
    elseif ($AutoInstallClaude) {
        Write-Host "  Claude Code 설치 중…" -ForegroundColor Yellow
        try {
            Invoke-Expression (Invoke-RestMethod "https://claude.ai/install.ps1")
            $result.ClaudeCli = $null -ne (Get-Command claude -ErrorAction SilentlyContinue)
        }
        catch { Write-Host "  [실패] 자동 설치 실패: $_" -ForegroundColor Red }
    }
    else {
        Write-Host "  [필요] Claude Code 없음 — 터미널에서: irm https://claude.ai/install.ps1 | iex" -ForegroundColor Yellow
    }

    # 3) 로그인 상태 (구독 계정)
    if ($result.ClaudeCli) {
        try {
            $auth = & claude auth status 2>$null | ConvertFrom-Json
            if ($auth.loggedIn -and $auth.authMethod -eq "claude.ai") {
                $result.LoggedIn = $true
                Write-Host "  [OK] 로그인됨: $($auth.email) ($($auth.authMethod), $($auth.subscriptionType))" -ForegroundColor Green
            }
            else { Write-Host "  [필요] 미로그인 — 터미널에서: claude auth login" -ForegroundColor Yellow }
        }
        catch { Write-Host "  [확인 불가] auth status 실패 — claude auth login 을 실행해 보세요" -ForegroundColor Yellow }
    }

    # 4) API 키 부재 확인 — 있으면 구독 크레딧이 아니라 API로 과금될 수 있다 (스펙 DoD⑤)
    $apiKey = @(
        [Environment]::GetEnvironmentVariable("ANTHROPIC_API_KEY", "Process"),
        [Environment]::GetEnvironmentVariable("ANTHROPIC_API_KEY", "User"),
        [Environment]::GetEnvironmentVariable("ANTHROPIC_API_KEY", "Machine")
    ) | Where-Object { $_ }
    if ($apiKey) {
        Write-Host "  [주의] ANTHROPIC_API_KEY가 설정되어 있습니다 — 구독 크레딧이 아닌 API로 과금될 수 있습니다" -ForegroundColor Yellow
    }
    else {
        $result.NoApiKey = $true
        Write-Host "  [OK] API 키 환경 변수 없음 — 실제 사용량과 청구는 계정에서 확인하세요" -ForegroundColor Green
    }

    return $result
}

if ($MyInvocation.InvocationName -ne '.') { Test-Environment | Out-Null }
