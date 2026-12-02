// ============================================================
// [파일 역할] Gemini 재개 프로토콜과 도구 차단 회귀 테스트
// [핵심 메서드] ResumeUsesSameProfile — 실제 CLI 규격의 모의 스트림 검증
// [연결 문서] docs/FLOW.md #대화-입력-절약
// [최종 동기화] 2026-12-01
// ============================================================
using System.Text.Json;
using BimOnPanel.Engine.Accounts;
using Xunit;
namespace BimOnPanel.Engine.Tests;
public class CORE_GeminiConversationTests
{
    [Theory]
    [InlineData("system_message", false)]
    [InlineData("tool_call", true)]
    public async Task ResumeUsesSameProfileAndStillRejectsTools(string stepType, bool rejected)
    {
        string? profile = null; int calls = 0;
        var directory = Path.Combine(Path.GetTempPath(), "PanelGeminiTest-" + Guid.NewGuid());
        var adapter = new GeminiAccountAdapter(() => "fake.exe", directory, (start, emit, ct) =>
        {
            profile ??= start.Environment["USERPROFILE"];
            Assert.Equal(profile, start.Environment["USERPROFILE"]);
            if (start.ArgumentList.Contains("models")) { emit("gemini-test\tTest"); return Task.FromResult(0); }
            calls++;
            Assert.Equal(calls > 1, start.ArgumentList.Contains("--conversation"));
            emit(JsonSerializer.Serialize(new { @event = "init", conversation_id = "session-A", init = new { model = "gemini-test", permission_mode = "strict" } }));
            if (calls > 1) emit(JsonSerializer.Serialize(new { @event = "step_update", step_update = new { conversation_id = "session-A", step_type = stepType } }));
            emit(JsonSerializer.Serialize(new { @event = "result", result = new { conversation_id = "session-A", status = "SUCCESS", response = "ok" } }));
            return Task.FromResult(0);
        });
        try
        {
            var request = new AgentInvocation("gemini-test", "test", "hello");
            await adapter.ExecuteText(directory, request, () => Task.CompletedTask, default);
            if (rejected) await Assert.ThrowsAsync<AccountConnectionException>(() => adapter.ExecuteText(directory, request, () => Task.CompletedTask, default));
            else await adapter.ExecuteText(directory, request, () => Task.CompletedTask, default);
            Assert.Equal(2, calls);
        }
        finally { adapter.Dispose(); }
        Assert.False(Directory.Exists(profile));
    }
}
