// ============================================================
// [파일 역할] Claude Code 프로세스 구동 옵션 (CLI 경로·플래그·MCP 설정)
// [핵심 메서드] Validate — 금지 플래그(bypassPermissions 등) 차단
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §5.1·F5
// [최종 동기화] 2026-12-01
// ============================================================

namespace BimOnPanel.Engine;

/// <summary>세션 구동 옵션. 기본값은 BIMON_PANEL_SPEC.md §5.1 장수명 세션 기준.</summary>
public sealed class EngineOptions
{
    /// <summary>[CORE] 금지 조합을 차단한다 — 스펙 §9.4: 권한 우회는 어떤 경로에서도 금지.</summary>
    public void Validate()
    {
        if (string.Equals(PermissionMode, "bypassPermissions", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "PermissionMode=bypassPermissions는 BIMON_PANEL_SPEC.md §9(금지 사항)에 따라 사용할 수 없습니다.");
        foreach (var a in ExtraArguments)
            if (a.Contains("skip-permissions", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"금지된 인자입니다: {a} (BIMON_PANEL_SPEC.md §9 금지 사항)");
        if (MaxTurns < 1) throw new InvalidOperationException("MaxTurns는 1 이상이어야 합니다.");
    }

    /// <summary>claude 실행 파일 경로. null이면 UTIL_CliLocator가 자동 탐지한다.</summary>
    public string? CliPath { get; set; }

    /// <summary>BimOn MCP 서버만 담은 mcp.json 경로. null이면 --mcp-config를 생략한다.</summary>
    public string? McpConfigPath { get; set; }

    /// <summary>--strict-mcp-config: 사용자의 다른 MCP 서버 간섭 차단 (스펙 §5.1).</summary>
    public bool StrictMcpConfig { get; set; } = true;

    /// <summary>크레딧 가드레일 (스펙 §7: Q&amp;A 5 / 작업 10).</summary>
    public int MaxTurns { get; set; } = 10;

    /// <summary>CLI --permission-mode. bypassPermissions는 Validate가 차단한다.</summary>
    public string PermissionMode { get; set; } = "default";

    /// <summary>권한 요청을 stdin/stdout control 프로토콜(can_use_tool)로 라우팅.
    /// 실측(2026-12-01, CLI 2.1.138): --permission-prompt-tool stdio는 help에 없는 숨김 플래그지만 동작 확인.
    /// 이 플래그 없이는 headless에서 도구가 자동 거부된다.</summary>
    public bool RoutePermissionsToStdio { get; set; } = true;

    /// <summary>--setting-sources. 사용자 전역 허용목록의 간섭을 줄이기 위해 기본 project만 로드.</summary>
    public string? SettingSources { get; set; } = "project";

    /// <summary>null이면 사용자 기본 모델.</summary>
    public string? Model { get; set; }

    /// <summary>읽기 전용(조회 계열) 도구 기본 허용 목록 → --allowedTools (스펙 F5).</summary>
    public IList<string> AllowedTools { get; } = [];

    /// <summary>프로세스 재시작 시 이어갈 세션 ID (--resume).</summary>
    public string? ResumeSessionId { get; set; }

    /// <summary>프로세스 사망 시 자동 재기동 최대 횟수 (스펙 §5.1).</summary>
    public TimeSpan InitializeTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public int MaxRestarts { get; set; } = 3;

    /// <summary>작업 디렉터리. 세션 조회 범위가 디렉터리에 묶이므로 재개 시 동일해야 한다.</summary>
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;

    /// <summary>추가 CLI 인자 (실험용). Validate가 금지 플래그를 검사한다.</summary>
    public IList<string> ExtraArguments { get; } = [];
}
