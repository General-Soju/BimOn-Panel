// ============================================================
// [파일 역할] CORE_NdjsonParser 단위 테스트 — 실제 CLI 출력 형태의 NDJSON 픽스처 검증
// [핵심 메서드] (테스트 전용)
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md §6 Phase 0
// [최종 동기화] 2026-11-17
// ============================================================

using BimOnPanel.Contracts;
using Xunit;

namespace BimOnPanel.Engine.Tests;

public class CORE_NdjsonParserTests
{
    [Fact]
    public void ExecutionErrorPreservesCliDetails()
    {
        var ev = Assert.IsType<ResultEvent>(NdjsonParser.Parse("""{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["No conversation found with session ID: missing"]}"""));
        Assert.True(ev.IsError);
        Assert.Equal("No conversation found with session ID: missing", ev.ResultText);
    }

    [Fact]
    public void Init_메시지에서_세션ID와_MCP서버를_읽는다()
    {
        const string line = """
            {"type":"system","subtype":"init","session_id":"abc-123","model":"claude-opus-5","tools":["Bash","mcp__BimOn-Revit__get_levels"],"mcp_servers":[{"name":"BimOn-Revit","status":"connected"}]}
            """;
        var ev = Assert.IsType<InitEvent>(NdjsonParser.Parse(line));
        Assert.Equal("abc-123", ev.SessionId);
        Assert.Equal("claude-opus-5", ev.Model);
        Assert.Contains("mcp__BimOn-Revit__get_levels", ev.Tools);
        Assert.Equal("BimOn-Revit", Assert.Single(ev.McpServers).Name);
    }

    [Fact]
    public void 한글_텍스트델타가_무손실로_파싱된다()
    {
        const string line = """
            {"type":"stream_event","session_id":"s","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"배관 구배는 1/50 입니다."}}}
            """;
        var ev = Assert.IsType<TextDeltaEvent>(NdjsonParser.Parse(line));
        Assert.Equal("배관 구배는 1/50 입니다.", ev.Text);
    }

    [Fact]
    public void Assistant_메시지에서_텍스트와_도구호출을_분리한다()
    {
        const string line = """
            {"type":"assistant","session_id":"s","message":{"role":"assistant","content":[{"type":"text","text":"조회하겠습니다."},{"type":"tool_use","id":"tu_1","name":"mcp__BimOn-Revit__get_levels","input":{"limit":10}}]}}
            """;
        var ev = Assert.IsType<AssistantMessageEvent>(NdjsonParser.Parse(line));
        Assert.Equal("조회하겠습니다.", ev.Text);
        var tu = Assert.Single(ev.ToolUses);
        Assert.Equal("mcp__BimOn-Revit__get_levels", tu.Name);
        Assert.Contains("\"limit\":10", tu.InputJson.Replace(" ", ""));
    }

    [Fact]
    public void Result_메시지에서_사용량과_비용을_읽는다()
    {
        const string line = """
            {"type":"result","subtype":"success","session_id":"s","result":"완료","is_error":false,"num_turns":3,"total_cost_usd":0.0123,"usage":{"input_tokens":100,"output_tokens":250}}
            """;
        var ev = Assert.IsType<ResultEvent>(NdjsonParser.Parse(line));
        Assert.Equal("완료", ev.ResultText);
        Assert.False(ev.IsError);
        Assert.Equal(3, ev.NumTurns);
        Assert.Equal(0.0123m, ev.TotalCostUsd);
        Assert.Equal(100, ev.InputTokens);
        Assert.Equal(250, ev.OutputTokens);
    }

    [Fact]
    public void ControlRequest_내포형과_평탄형을_모두_수용한다()
    {
        const string nested = """
            {"type":"control_request","request_id":"req_1","request":{"subtype":"can_use_tool","tool_name":"mcp__BimOn-Revit__set_element_parameter","input":{"elementId":42}}}
            """;
        var ev1 = Assert.IsType<PermissionRequestEvent>(NdjsonParser.Parse(nested));
        Assert.Equal("req_1", ev1.RequestId);
        Assert.Equal("mcp__BimOn-Revit__set_element_parameter", ev1.ToolName);
        Assert.Contains("42", ev1.InputJson);

        const string flat = """
            {"type":"control_request","request_id":"req_2","subtype":"can_use_tool","tool_name":"Bash","tool_input":{"command":"dir"}}
            """;
        var ev2 = Assert.IsType<PermissionRequestEvent>(NdjsonParser.Parse(flat));
        Assert.Equal("req_2", ev2.RequestId);
        Assert.Equal("Bash", ev2.ToolName);
        Assert.Contains("dir", ev2.InputJson);
    }

    [Fact]
    public void 비JSON_라인과_미지_타입은_스트림을_죽이지_않는다()
    {
        Assert.IsType<ParseErrorEvent>(NdjsonParser.Parse("npm WARN something"));
        Assert.IsType<UnknownEvent>(NdjsonParser.Parse("""{"type":"future_thing","x":1}"""));
        Assert.IsType<UnknownEvent>(NdjsonParser.Parse("""{"type":"system","subtype":"api_retry","attempt":2}"""));
    }
}
