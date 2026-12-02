// ============================================================
// [파일 역할] 엔진(Claude Code stdout NDJSON) → 셸로 전달되는 이벤트 DTO 정의
// [핵심 메서드] (DTO 전용 — 로직 없음)
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §5.1
// [최종 동기화] 2026-11-08
// ============================================================

namespace BimOnPanel.Contracts;

/// <summary>엔진 stdout에서 파싱된 모든 이벤트의 베이스. RawJson은 원본 라인(디버그·방어적 재처리용).</summary>
public abstract record EngineEvent
{
    public string? SessionId { get; init; }
    public string RawJson { get; init; } = "";
}

/// <summary>system/init — 세션 시작. session_id는 --resume 재개의 키.</summary>
public sealed record InitEvent : EngineEvent
{
    public string? Model { get; init; }
    public IReadOnlyList<string> Tools { get; init; } = [];
    public IReadOnlyList<McpServerStatus> McpServers { get; init; } = [];
}

public sealed record McpServerStatus(string Name, string Status);

/// <summary>stream_event(content_block_delta/text_delta) — 토큰 단위 타이핑 렌더용.</summary>
public sealed record TextDeltaEvent : EngineEvent
{
    public string Text { get; init; } = "";
}

/// <summary>관심 없는 stream_event(블록 시작/종료 등). UI는 무시해도 된다.</summary>
public sealed record StreamNoiseEvent : EngineEvent
{
    public string EventType { get; init; } = "";
}

/// <summary>assistant — 완성된 어시스턴트 메시지(텍스트 + 도구 호출 목록).</summary>
public sealed record AssistantMessageEvent : EngineEvent
{
    public string Text { get; init; } = "";
    public IReadOnlyList<ToolUseInfo> ToolUses { get; init; } = [];
}

public sealed record ToolUseInfo(string Id, string Name, string InputJson);

/// <summary>user(tool_result) — 도구 실행 결과 에코.</summary>
public sealed record ToolResultEvent : EngineEvent
{
    public string? ToolUseId { get; init; }
    public string ContentSummary { get; init; } = "";
    public bool IsError { get; init; }
}

/// <summary>result — 턴 종료. 사용량·비용 포함 (DoD ⑤ 크레딧 검증 보조).</summary>
public sealed record ResultEvent : EngineEvent
{
    public string? Subtype { get; init; }
    public string? ResultText { get; init; }
    public bool IsError { get; init; }
    public int? NumTurns { get; init; }
    public decimal? TotalCostUsd { get; init; }
    public long? InputTokens { get; init; }
    public long? OutputTokens { get; init; }
}

/// <summary>control_request(can_use_tool) — 권한 요청. 셸이 다이얼로그를 띄우고 회신해야 한다 (스펙 F5).</summary>
public sealed record PermissionRequestEvent : EngineEvent
{
    public string? ToolUseId { get; init; }
    public string RequestId { get; init; } = "";
    public string ToolName { get; init; } = "";
    public string InputJson { get; init; } = "{}";
}

/// <summary>can_use_tool 이외의 control_request (초기화 응답 요구 등). 로깅·진단용.</summary>
public sealed record ControlRequestOtherEvent : EngineEvent
{
    public string RequestId { get; init; } = "";
    public string? Subtype { get; init; }
}

/// <summary>control_response — 우리가 보낸 control_request(initialize/interrupt)에 대한 응답.</summary>
public sealed record ControlResponseEvent : EngineEvent
{
    public string? RequestId { get; init; }
    public string? Subtype { get; init; }
}

/// <summary>알 수 없는 타입 — 방어적 파싱 원칙(스펙 §7)에 따라 무시 가능하게 분류만 한다.</summary>
public sealed record UnknownEvent : EngineEvent
{
    public string? Type { get; init; }
}

/// <summary>JSON 파싱 실패 라인 (npm 경고 등 비JSON stdout 포함). 스트림은 계속 진행한다.</summary>
public sealed record ParseErrorEvent : EngineEvent
{
    public string Error { get; init; } = "";
}

/// <summary>권한 요청에 대한 셸의 결정. Allow=false면 Reason이 거부 사유로 전달된다.</summary>
public sealed record PermissionDecision(bool Allow, string? Reason = null)
{
    public static PermissionDecision Allowed { get; } = new(true);
    public static PermissionDecision Denied(string reason) => new(false, reason);
}
