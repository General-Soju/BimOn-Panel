// ============================================================
// [파일 역할] 계정 인증 환경·MCP 작업 상태·호스트 설정 회귀 테스트
// [핵심 메서드] (테스트 전용)
// [연결 문서] docs/FLOW.md #MCP-업데이트-연동
// [최종 동기화] 2026-11-08
// ============================================================
using System.Diagnostics;
using System.Text.Json;
using BimOnPanel.Contracts;
using BimOnPanel.Shell;
using Xunit;

namespace BimOnPanel.Engine.Tests;

public class UTIL_AccountAndJobsTests
{
    [Fact]
    public void ChildUsesLoginProfileAndDoesNotInheritKeys()
    {
        var psi = new ProcessStartInfo();
        psi.Environment["ANTHROPIC_API_KEY"] = "not-a-real-key";
        psi.Environment["ANTHROPIC_AUTH_TOKEN"] = "dummy";
        psi.Environment["ANTHROPIC_BASE_URL"] = "https://example.invalid";
        psi.Environment["CLAUDE_CODE_OAUTH_TOKEN"] = "dummy";
        psi.Environment["CLAUDE_CODE_USE_BEDROCK"] = "1";
        psi.Environment["CLAUDE_CONFIG_DIR"] = "C:\\profile";
        AccountSession.Configure(psi);
        Assert.Equal("C:\\profile", psi.Environment["CLAUDE_CONFIG_DIR"]);
        Assert.DoesNotContain(psi.Environment.Keys, k => k.StartsWith("ANTHROPIC"));
        Assert.False(psi.Environment.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN"));
        Assert.False(psi.Environment.ContainsKey("CLAUDE_CODE_USE_BEDROCK"));
    }

    [Theory]
    [InlineData("claude.ai", true, true)]
    [InlineData("claude.ai", false, false)]
    [InlineData("api_key", true, false)]
    [InlineData("api_key_helper", true, false)]
    [InlineData("oauth_token", true, false)]
    public void OnlyClaudeAccountIsAccepted(string method, bool loggedIn, bool expected)
    {
        var result = AccountSession.Parse(JsonSerializer.Serialize(new { loggedIn, authMethod = method }));
        Assert.Equal(expected, result.IsClaudeAccount);
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("running")]
    [InlineData("succeeded")]
    [InlineData("failed")]
    [InlineData("unknown")]
    [InlineData("cancelled")]
    [InlineData("expired")]
    public void JobStatusSurvivesMcpTextWrapper(string status)
    {
        var body = JsonSerializer.Serialize(new { bimonJobProtocol = 1,
            job = new { JobId = "instance:job", Status = status, Verification = "not_checked", CancelRequested = true } });
        var wrapped = JsonSerializer.Serialize(new[] { new { type = "text", text = body } });
        var result = JobResultReader.Read(wrapped);
        Assert.NotNull(result);
        Assert.Equal(status, result.Status);
        Assert.Equal("not_checked", result.Verification);
        Assert.True(result.CancelRequested);
        Assert.Null(JobResultReader.Read("{\"job\":{\"JobId\":\"fake\",\"Status\":\"succeeded\"}}"));
    }

    [Fact]
    public void JobSubmissionRequiresCardEvenWithWholeServerAllow()
    {
        var s = new PanelSettings { ModifyToolMarkers = [], AutoAllowToolPrefixes = ["mcp__BimOn-Revit__"] };
        Assert.True(s.IsModifyTool("mcp__BimOn-Revit__submit_job"));
        Assert.True(s.IsModifyTool("mcp__BimOn-Revit__cancel_job"));
        Assert.True(new PanelSettings().IsAutoAllowed("mcp__BimOn-Revit__query_elements"));
        Assert.False(new PanelSettings().IsAutoAllowed("mcp__Unknown__get_secret"));
    }

    [Fact]
    public void ParallelToolResultsKeepIdsAndAllBlocks()
    {
        const string json = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"b","content":"second"},{"type":"tool_result","tool_use_id":"a","content":"first","is_error":true}]}}""";
        var events = NdjsonParser.ParseMany(json).Cast<ToolResultEvent>().ToArray();
        Assert.Equal(2, events.Length);
        Assert.Equal("b", events[0].ToolUseId);
        Assert.Equal("a", events[1].ToolUseId);
        Assert.True(events[1].IsError);
    }

    [Fact]
    public void McpRejectsWrongHostInsteadOfFallingBackToRevit()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"mcpServers":{"BimOn-Revit":{"command":"missing.exe","args":["--target","revit"]}}}""");
            Assert.Throws<InvalidOperationException>(() => McpConfigurationResolver.Prepare(path, "AutoCAD", Path.GetTempPath()));
        }
        finally { File.Delete(path); }
    }
}
