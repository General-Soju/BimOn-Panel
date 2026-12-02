// ============================================================
// [파일 역할] 셸 → 엔진 stdin으로 보내는 NDJSON 메시지 직렬화 (Agent SDK 와이어 포맷 준거)
// [핵심 메서드] UserTurn / ControlAllow / ControlDeny / InitializeRequest / InterruptRequest
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md §5.1·F5
// [최종 동기화] 2026-08-02
// ============================================================

using System.Text.Json;
using System.Text.Json.Nodes;

namespace BimOnPanel.Engine;

/// <summary>한 줄 = 한 메시지(NDJSON). 개행 없는 압축 JSON 문자열을 반환한다.</summary>
public static class WireMessages
{
    /// <summary>[CORE] 사용자 턴 1건. session_id는 init 수신 후부터 포함한다.
    /// imageBase64가 있으면 image 블록을 텍스트 앞에 첨부한다 (E1 실측 경로 — 캡처+주석 질문).</summary>
    public static string UserTurn(string text, string? sessionId = null,
        string? imageBase64 = null, string imageMediaType = "image/png")
    {
        var content = new JsonArray();
        if (imageBase64 is not null)
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject
                {
                    ["type"] = "base64",
                    ["media_type"] = imageMediaType,
                    ["data"] = imageBase64,
                },
            });
        content.Add(new JsonObject { ["type"] = "text", ["text"] = text });

        var msg = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = content },
            ["parent_tool_use_id"] = null,
        };
        if (sessionId is not null) msg["session_id"] = sessionId;
        return msg.ToJsonString(Compact);
    }

    /// <summary>[CORE] can_use_tool 허용 회신. updatedInput은 원 입력을 그대로 되돌려준다.</summary>
    public static string ControlAllow(string requestId, string toolInputJson)
    {
        JsonNode? input;
        try { input = JsonNode.Parse(toolInputJson); } catch { input = new JsonObject(); }
        return ControlResponse(requestId, new JsonObject
        {
            ["behavior"] = "allow",
            ["updatedInput"] = input,
        });
    }

    /// <summary>[CORE] can_use_tool 거부 회신.</summary>
    public static string ControlDeny(string requestId, string reason) =>
        ControlResponse(requestId, new JsonObject
        {
            ["behavior"] = "deny",
            ["message"] = reason,
        });

    /// <summary>세션 시작 직후 1회 — 클라이언트 능력(권한 콜백) 핸드셰이크.</summary>
    public static string InitializeRequest(string requestId) => new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = requestId,
        ["request"] = new JsonObject { ["subtype"] = "initialize", ["hooks"] = null },
    }.ToJsonString(Compact);

    /// <summary>응답 중지 (패널 [중지] 버튼 — 스펙 F1).</summary>
    public static string InterruptRequest(string requestId) => new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = requestId,
        ["request"] = new JsonObject { ["subtype"] = "interrupt" },
    }.ToJsonString(Compact);

    private static string ControlResponse(string requestId, JsonObject inner) => new JsonObject
    {
        ["type"] = "control_response",
        ["response"] = new JsonObject
        {
            ["subtype"] = "success",
            ["request_id"] = requestId,
            ["response"] = inner,
        },
    }.ToJsonString(Compact);

    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };
}
