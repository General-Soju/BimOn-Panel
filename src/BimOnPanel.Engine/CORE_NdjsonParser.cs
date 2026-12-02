// ============================================================
// [파일 역할] 엔진 stdout NDJSON 라인 → 타입별 EngineEvent 분기 파서 (방어적: 미지 타입 무시)
// [핵심 메서드] Parse — 한 줄을 파싱해 EngineEvent 파생형으로 반환 (절대 throw하지 않음)
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md §5.1·§7(방어적 파서)
// [최종 동기화] 2026-11-17
// ============================================================

using System.Text.Json;
using BimOnPanel.Contracts;

namespace BimOnPanel.Engine;

public static class NdjsonParser
{
    /// <summary>[CORE] 병렬 도구 결과 블록을 빠짐없이 전달한다.</summary>
    public static IReadOnlyList<EngineEvent> ParseMany(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && GetString(root, "type") == "user" &&
                root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object &&
                msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                var results = new List<EngineEvent>();
                foreach (var block in content.EnumerateArray())
                {
                    if (block.ValueKind != JsonValueKind.Object || GetString(block, "type") != "tool_result") continue;
                    results.Add(new ToolResultEvent
                    {
                        ToolUseId = GetString(block, "tool_use_id"), SessionId = GetString(root, "session_id"), RawJson = line,
                        ContentSummary = block.TryGetProperty("content", out var c) ?
                            (c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : c.GetRawText()) : "",
                        IsError = block.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True,
                    });
                }
                if (results.Count > 0) return results;
            }
        }
        catch (JsonException) { }
        return [Parse(line)];
    }

    /// <summary>[CORE] stdout 한 줄을 EngineEvent로 변환한다. 파싱 실패·미지 타입도 이벤트로 감싸서
    /// 스트림 전체를 죽이지 않는다 (스펙 §7: 파서는 방어적으로).</summary>
    public static EngineEvent Parse(string line)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(line); }
        catch (JsonException ex)
        {
            return new ParseErrorEvent { Error = ex.Message, RawJson = line };
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new ParseErrorEvent { Error = "JSON 객체가 아님", RawJson = line };

            string? type = GetString(root, "type");
            string? sessionId = GetString(root, "session_id");

            return type switch
            {
                "system" => ParseSystem(root, sessionId, line),
                "stream_event" => ParseStreamEvent(root, sessionId, line),
                "assistant" => ParseAssistant(root, sessionId, line),
                "user" => ParseToolResult(root, sessionId, line),
                "result" => ParseResult(root, sessionId, line),
                "control_request" => ParseControlRequest(root, sessionId, line),
                "control_response" => ParseControlResponse(root, sessionId, line),
                _ => new UnknownEvent { Type = type, SessionId = sessionId, RawJson = line },
            };
        }
    }

    private static EngineEvent ParseSystem(JsonElement root, string? sessionId, string line)
    {
        if (GetString(root, "subtype") != "init")
            return new UnknownEvent { Type = "system:" + GetString(root, "subtype"), SessionId = sessionId, RawJson = line };

        var tools = new List<string>();
        if (root.TryGetProperty("tools", out var t) && t.ValueKind == JsonValueKind.Array)
            foreach (var item in t.EnumerateArray())
                tools.Add(item.ValueKind == JsonValueKind.String
                    ? item.GetString() ?? ""
                    : GetString(item, "name") ?? "");

        var servers = new List<McpServerStatus>();
        if (root.TryGetProperty("mcp_servers", out var s) && s.ValueKind == JsonValueKind.Array)
            foreach (var item in s.EnumerateArray())
                servers.Add(new McpServerStatus(GetString(item, "name") ?? "", GetString(item, "status") ?? ""));

        return new InitEvent
        {
            SessionId = sessionId,
            Model = GetString(root, "model"),
            Tools = tools,
            McpServers = servers,
            RawJson = line,
        };
    }

    private static EngineEvent ParseStreamEvent(JsonElement root, string? sessionId, string line)
    {
        if (root.TryGetProperty("event", out var ev))
        {
            string evType = GetString(ev, "type") ?? "";
            if (evType == "content_block_delta" &&
                ev.TryGetProperty("delta", out var delta) &&
                GetString(delta, "type") == "text_delta")
            {
                return new TextDeltaEvent
                {
                    Text = GetString(delta, "text") ?? "",
                    SessionId = sessionId,
                    RawJson = line,
                };
            }
            return new StreamNoiseEvent { EventType = evType, SessionId = sessionId, RawJson = line };
        }
        return new StreamNoiseEvent { EventType = "", SessionId = sessionId, RawJson = line };
    }

    private static EngineEvent ParseAssistant(JsonElement root, string? sessionId, string line)
    {
        string text = "";
        var toolUses = new List<ToolUseInfo>();
        if (root.TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                switch (GetString(block, "type"))
                {
                    case "text":
                        text += GetString(block, "text");
                        break;
                    case "tool_use":
                        toolUses.Add(new ToolUseInfo(
                            GetString(block, "id") ?? "",
                            GetString(block, "name") ?? "",
                            block.TryGetProperty("input", out var input) ? input.GetRawText() : "{}"));
                        break;
                }
            }
        }
        return new AssistantMessageEvent { Text = text, ToolUses = toolUses, SessionId = sessionId, RawJson = line };
    }

    private static EngineEvent ParseToolResult(JsonElement root, string? sessionId, string line)
    {
        if (root.TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                if (GetString(block, "type") != "tool_result") continue;
                string summary = "";
                if (block.TryGetProperty("content", out var c))
                    summary = c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : c.GetRawText();
                return new ToolResultEvent
                {
                    ToolUseId = GetString(block, "tool_use_id"),
                    ContentSummary = summary,
                    IsError = block.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True,
                    SessionId = sessionId,
                    RawJson = line,
                };
            }
        }
        // 우리가 보낸 user 턴의 에코(--replay-user-messages) 등 — 무시 가능
        return new UnknownEvent { Type = "user:no_tool_result", SessionId = sessionId, RawJson = line };
    }

    private static EngineEvent ParseResult(JsonElement root, string? sessionId, string line)
    {
        long? inTok = null, outTok = null;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("input_tokens", out var i) && i.TryGetInt64(out var iv)) inTok = iv;
            if (usage.TryGetProperty("output_tokens", out var o) && o.TryGetInt64(out var ov)) outTok = ov;
        }
        decimal? cost = null;
        if (root.TryGetProperty("total_cost_usd", out var c) && c.ValueKind == JsonValueKind.Number)
            cost = c.GetDecimal();

        string? resultText = GetString(root, "result");
        if (string.IsNullOrWhiteSpace(resultText) &&
            root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            resultText = string.Join("\n", errors.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()));

        return new ResultEvent
        {
            Subtype = GetString(root, "subtype"),
            ResultText = string.IsNullOrWhiteSpace(resultText) ? null : resultText,
            IsError = root.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True,
            NumTurns = root.TryGetProperty("num_turns", out var nt) && nt.TryGetInt32(out var ntv) ? ntv : null,
            TotalCostUsd = cost,
            InputTokens = inTok,
            OutputTokens = outTok,
            SessionId = sessionId,
            RawJson = line,
        };
    }

    private static EngineEvent ParseControlRequest(JsonElement root, string? sessionId, string line)
    {
        string requestId = GetString(root, "request_id") ?? "";
        // 표준(SDK) 형태는 request 객체 내포, 일부 버전은 평탄화 — 두 형태 모두 수용
        JsonElement req = root.TryGetProperty("request", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested : root;
        string? subtype = GetString(req, "subtype");

        if (subtype == "can_use_tool")
        {
            string inputJson = "{}";
            if (req.TryGetProperty("input", out var input)) inputJson = input.GetRawText();
            else if (req.TryGetProperty("tool_input", out var ti)) inputJson = ti.GetRawText();
            return new PermissionRequestEvent
            {
                RequestId = requestId,
                ToolUseId = GetString(req, "tool_use_id"),
                ToolName = GetString(req, "tool_name") ?? "",
                InputJson = inputJson,
                SessionId = sessionId,
                RawJson = line,
            };
        }
        return new ControlRequestOtherEvent { RequestId = requestId, Subtype = subtype, SessionId = sessionId, RawJson = line };
    }

    private static EngineEvent ParseControlResponse(JsonElement root, string? sessionId, string line)
    {
        JsonElement res = root.TryGetProperty("response", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested : root;
        return new ControlResponseEvent
        {
            RequestId = GetString(res, "request_id") ?? GetString(root, "request_id"),
            Subtype = GetString(res, "subtype"),
            SessionId = sessionId,
            RawJson = line,
        };
    }

    private static string? GetString(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() : null;
}
