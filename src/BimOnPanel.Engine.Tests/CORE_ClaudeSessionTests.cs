// ============================================================
// [파일 역할] CORE_ClaudeSession 단위 테스트 — idle-only 큐잉·권한 회신·자동 재기동(resume)
// [핵심 메서드] (테스트 전용 — FakeProcessHost 주입)
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md F5·F6·§5.1
// [최종 동기화] 2026-12-01
// ============================================================

using BimOnPanel.Contracts;
using Xunit;

namespace BimOnPanel.Engine.Tests;

public class CORE_ClaudeSessionTests
{
    [Fact]
    public async Task 턴은_idle일_때만_전송되고_result_후_큐가_배출된다()
    {
        var (session, host) = await StartAsync();

        var turn1 = session.SendUserTurnAsync("첫 번째 질문");
        var turn2 = session.SendUserTurnAsync("두 번째 질문");
        await WaitUntilAsync(() => UserTurnCount(host) == 1);
        Assert.Equal(1, UserTurnCount(host)); // mid-turn 전송 금지 (스펙 F6)

        host.EmitStdout("""{"type":"result","subtype":"success","session_id":"s1","result":"답1","is_error":false}""");
        Assert.Equal("답1", (await turn1).ResultText);

        await WaitUntilAsync(() => UserTurnCount(host) == 2); // idle 전환 후 자동 배출
        host.EmitStdout("""{"type":"result","subtype":"success","session_id":"s1","result":"답2","is_error":false}""");
        Assert.Equal("답2", (await turn2).ResultText);
    }

    [Fact]
    public async Task 권한요청은_핸들러_결정대로_control_response로_회신된다()
    {
        var (session, host) = await StartAsync();
        session.PermissionHandler = _ => Task.FromResult(PermissionDecision.Allowed);

        host.EmitStdout("""{"type":"control_request","request_id":"req_9","request":{"subtype":"can_use_tool","tool_name":"mcp__BimOn-Revit__get_levels","input":{"a":1}}}""");

        await WaitUntilAsync(() => host.WrittenLines.Any(l => l.Contains("control_response")));
        var response = host.WrittenLines.Single(l => l.Contains("control_response"));
        Assert.Contains("req_9", response);
        Assert.Contains("\"behavior\":\"allow\"", response);
        Assert.Contains("updatedInput", response);
    }

    [Fact]
    public async Task 핸들러_미등록이면_기본_거부한다()
    {
        var (session, host) = await StartAsync();

        host.EmitStdout("""{"type":"control_request","request_id":"req_10","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{}}}""");

        await WaitUntilAsync(() => host.WrittenLines.Any(l => l.Contains("control_response")));
        Assert.Contains("\"behavior\":\"deny\"", host.WrittenLines.Single(l => l.Contains("control_response")));
    }

    [Fact]
    public async Task 프로세스_사망_시_세션ID로_resume_재기동한다()
    {
        var hosts = new List<FakeProcessHost>();
        var options = new EngineOptions { CliPath = @"C:\fake\claude.exe", McpConfigPath = null };
        var session = new ClaudeSession(options, () => { var h = new FakeProcessHost(); hosts.Add(h); return h; });
        await session.StartAsync();

        hosts[0].EmitStdout("""{"type":"system","subtype":"init","session_id":"sess-42","model":"m","tools":[],"mcp_servers":[]}""");
        var pending = session.SendUserTurnAsync("질문");
        await WaitUntilAsync(() => UserTurnCount(hosts[0]) == 1);

        hosts[0].EmitExit(1);
        var failed = await pending;
        Assert.True(failed.IsError); // 진행 중 턴은 오류 result로 종결

        await WaitUntilAsync(() => hosts.Count == 2);
        Assert.Contains("--resume sess-42", hosts[1].StartedArguments);
    }

    [Fact]
    public async Task max_turns_한도_결과시_resume으로_재기동해_예산을_초기화한다()
    {
        var hosts = new List<FakeProcessHost>();
        var options = new EngineOptions { CliPath = @"C:\fake\claude.exe", McpConfigPath = null };
        var session = new ClaudeSession(options, () => { var h = new FakeProcessHost(); hosts.Add(h); return h; });
        await session.StartAsync();
        hosts[0].EmitStdout("""{"type":"system","subtype":"init","session_id":"sess-77","model":"m","tools":[],"mcp_servers":[]}""");

        var turn = session.SendUserTurnAsync("긴 작업");
        await WaitUntilAsync(() => UserTurnCount(hosts[0]) == 1);
        hosts[0].EmitStdout("""{"type":"result","subtype":"error_max_turns","session_id":"sess-77","is_error":true,"result":"Reached max turns"}""");
        Assert.Equal("error_max_turns", (await turn).Subtype);

        await WaitUntilAsync(() => hosts.Count == 2); // 의도적 재기동
        Assert.Contains("--resume sess-77", hosts[1].StartedArguments);

        // 재기동 후 다음 턴이 새 호스트로 정상 전송되는지
        var next = session.SendUserTurnAsync("계속해줘");
        await WaitUntilAsync(() => UserTurnCount(hosts[1]) == 1);
        hosts[1].EmitStdout("""{"type":"result","subtype":"success","session_id":"sess-77","result":"이어서 완료","is_error":false}""");
        Assert.Equal("이어서 완료", (await next).ResultText);
    }

    [Fact]
    public async Task InitializeRequiresMatchingAcknowledgementAndTimesOut()
    {
        var host = new FakeProcessHost { AutoInitialize = false };
        await using var session = new ClaudeSession(new EngineOptions {
            CliPath = @"C:\fake\claude.exe", InitializeTimeout = TimeSpan.FromMilliseconds(100) }, () => host);
        var start = session.StartAsync();
        host.EmitStdout("""{"type":"control_response","response":{"subtype":"success","request_id":"unrelated"}}""");
        Assert.False(session.IsReady);
        Assert.Throws<InvalidOperationException>(() => { _ = session.SendUserTurnAsync("too early"); });
        await Assert.ThrowsAsync<TimeoutException>(() => start);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task ProcessExitPublishesFailureAndExhaustedSessionRejectsNewTurns()
    {
        var host = new FakeProcessHost();
        await using var session = new ClaudeSession(new EngineOptions {
            CliPath = @"C:\fake\claude.exe", MaxRestarts = 0 }, () => host);
        var results = new List<ResultEvent>();
        session.EventReceived += ev => { if (ev is ResultEvent r) results.Add(r); };
        await session.StartAsync();
        var active = session.SendUserTurnAsync("first");
        var queued = session.SendUserTurnAsync("second");
        host.EmitExit(1);
        Assert.True((await active).IsError);
        Assert.True((await queued).IsError);
        Assert.Equal(2, results.Count);
        Assert.False(session.IsReady);
        Assert.Throws<InvalidOperationException>(() => { _ = session.SendUserTurnAsync("third"); });
    }

    [Fact]
    public async Task MissingAttachmentPublishesFailureAndNextTurnStillRuns()
    {
        var (session, host) = await StartAsync();
        await using var owned = session;
        var results = new List<ResultEvent>();
        session.EventReceived += ev => { if (ev is ResultEvent r) results.Add(r); };
        var failed = await session.SendUserTurnAsync("image", Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"));
        Assert.Equal("engine_send_failed", failed.Subtype);
        Assert.Single(results);
        var next = session.SendUserTurnAsync("next");
        host.EmitStdout("""{"type":"result","subtype":"success","result":"ok"}""");
        Assert.False((await next).IsError);
    }

    [Fact]
    public async Task OldProcessEventsCannotCompleteNewProcessTurn()
    {
        var hosts = new List<FakeProcessHost>();
        await using var session = new ClaudeSession(new EngineOptions { CliPath = @"C:\fake\claude.exe",
            ResumeSessionId = "saved" }, () => { var h = new FakeProcessHost(); hosts.Add(h); return h; });
        await session.StartAsync();
        hosts[0].EmitExit(1);
        await WaitUntilAsync(() => hosts.Count == 2 && session.IsReady);
        Assert.Contains("--resume saved", hosts[1].StartedArguments);
        var next = session.SendUserTurnAsync("next");
        hosts[0].EmitStdout("""{"type":"result","subtype":"success","result":"stale"}""");
        Assert.False(next.IsCompleted);
        hosts[1].EmitStdout("""{"type":"result","subtype":"success","result":"fresh"}""");
        Assert.Equal("fresh", (await next).ResultText);
    }

    // ---------- 헬퍼 ----------

    private static async Task<(ClaudeSession, FakeProcessHost)> StartAsync()
    {
        var host = new FakeProcessHost();
        var options = new EngineOptions { CliPath = @"C:\fake\claude.exe", McpConfigPath = null };
        var session = new ClaudeSession(options, () => host);
        await session.StartAsync();
        host.EmitStdout("""{"type":"system","subtype":"init","session_id":"s1","model":"m","tools":[],"mcp_servers":[]}""");
        return (session, host);
    }

    private static int UserTurnCount(FakeProcessHost host)
    {
        lock (host.WrittenLines)
            return host.WrittenLines.Count(l => l.Contains("\"type\":\"user\""));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("조건이 시간 내에 충족되지 않았습니다.");
            await Task.Delay(20);
        }
    }
}
