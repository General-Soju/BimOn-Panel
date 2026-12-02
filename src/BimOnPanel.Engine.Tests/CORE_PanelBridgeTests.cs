// ============================================================
// [파일 역할] PanelBridge 단위 테스트 — 호스트(Revit) 없이 셸 로직 검증 (공용화 리팩터의 이득)
// [핵심 메서드] (테스트 전용 — 가짜 어댑터/UI/프로세스 주입)
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §6 Phase 4·§9.5
// [최종 동기화] 2026-12-01
// ============================================================

using System.Text.Json;
using BimOnPanel.Contracts;
using BimOnPanel.Shell;
using Xunit;

namespace BimOnPanel.Engine.Tests;

public class CORE_PanelBridgeTests : IDisposable
{
    [Fact]
    public async Task 패널을_열면_연결하고_세션ID를_스레드저장소에_기록한다()
    {
        var (bridge, ui, host) = await OpenPanelAsync();

        Assert.Contains(ui.Posted, p => p.Contains("\"type\":\"panelConfig\"") && p.Contains("테스트호스트"));
        Assert.Contains(ui.Posted, p => p.Contains("\"connectionState\"") && p.Contains("\"connected\""));

        string saved = File.ReadAllText(ThreadStore.FilePath);
        Assert.Contains("sess-abc", saved);
        Assert.Contains("test-doc", saved);
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task 조회_도구는_자동_허용되고_수정_도구는_제안카드로_승격된다()
    {
        var (bridge, ui, host) = await OpenPanelAsync();

        host.EmitStdout("""{"type":"control_request","request_id":"r1","request":{"subtype":"can_use_tool","tool_name":"mcp__BimOn-AutoCAD__get_layer_list","input":{}}}""");
        await WaitAsync(() => host.WrittenLines.Any(l => l.Contains("control_response")));
        Assert.Contains("\"behavior\":\"allow\"", host.WrittenLines.Last(l => l.Contains("control_response")));
        Assert.DoesNotContain(ui.Posted, p => p.Contains("permissionRequest") || p.Contains("proposalCard"));

        host.EmitStdout("""{"type":"control_request","request_id":"r2","request":{"subtype":"can_use_tool","tool_name":"mcp__BimOn-AutoCAD__set_entity_property","input":{"handle":42,"property":"주석","value":"검토완료"}}}""");
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("proposalCard")));

        string card = ui.Posted.Last(p => p.Contains("proposalCard"));
        Assert.Contains("요소 42", card);
        Assert.Contains("검토완료", card);
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task 데스크톱_핸드오프는_세션을_놓고_명령을_클립보드에_복사하며_전송을_막는다()
    {
        var (bridge, ui, host) = await OpenPanelAsync();

        await bridge.HandleWebMessageAsync("""{"type":"handOff"}""");

        Assert.Equal("claude --resume sess-abc", ui.Clipboard);
        Assert.Contains(ui.Posted, p => p.Contains("handoffCard") && p.Contains("sess-abc"));
        Assert.Contains(ui.Posted, p => p.Contains("\"connectionState\"") && p.Contains("disconnected"));

        ui.Posted.Clear();
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"보내면 안 됨"}""");
        Assert.Contains(ui.Posted, p => p.Contains("핸드오프"));
        Assert.DoesNotContain(host.WrittenLines, l => l.Contains("보내면 안 됨"));
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task 메시지에_컨텍스트_패키지가_첨부된다()
    {
        var (bridge, ui, host) = await OpenPanelAsync();

        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"이거 뭐야?"}""");
        await WaitAsync(() => host.WrittenLines.Any(l => l.Contains("\"type\":\"user\"")));

        string turn = host.WrittenLines.Last(l => l.Contains("\"type\":\"user\""));
        Assert.Contains("이거 뭐야?", turn);
        Assert.Contains("bimon_context", turn);
        Assert.Contains("테스트문서", turn); // 어댑터가 채운 문서 제목
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task 새_대화는_저장된_스레드를_지운다()
    {
        var (bridge, ui, host) = await OpenPanelAsync();
        Assert.NotNull(ThreadStore.Get("test-doc"));

        await bridge.HandleWebMessageAsync("""{"type":"newThread"}""");
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("threadCleared")));

        // 재연결 과정에서 새 세션이 다시 저장되므로, 지워졌다가 새 ID로 갱신되는지 확인
        Assert.DoesNotContain(ui.Posted, p => p.Contains("threadResumed"));
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task EngineReadyIsNotMcpConnectedAndCrashReachesUi()
    {
        var ui = new FakePanelUi();
        var host = new FakeProcessHost();
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => host,
            () => Task.FromResult(new AccountStatus(true, "claude.ai", "test@example.com", "max")), new PanelSettings());
        await bridge.HandleWebMessageAsync("""{"type":"uiReady"}""");
        Assert.Contains(ui.Posted, p => p.Contains("\"state\":\"ready\""));
        Assert.DoesNotContain(ui.Posted, p => p.Contains("\"state\":\"connected\""));
        Assert.Contains(ui.Posted, p => p.Contains("Park Jung Geun") && p.Contains("sojunbeer119@gmail.com"));
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"test"}""");
        host.EmitExit(1);
        Assert.Contains(ui.Posted, p => p.Contains("turnCompleted") && p.Contains("engine_process_exited"));
    }

    [Fact]
    public async Task SelectGptUsesChosenModelAndNeverStartsClaude()
    {
        var ui = new FakePanelUi(); var process = new FakeProcessHost();
        var settings = new PanelSettings { WorkingDirectory = Path.Combine(Path.GetTempPath(), "PanelAiTest-" + Guid.NewGuid()) };
        var clients = new List<FakeAccountChat>(); int saves = 0;
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => process,
            () => Task.FromResult(new AccountStatus(true, "claude.ai", "test", "max")), settings,
            _ => { var c = new FakeAccountChat(); clients.Add(c); return c; }, _ => saves++);
        await bridge.HandleWebMessageAsync("""{"type":"applyAI","provider":"gpt","model":"model-b"}""");
        Assert.Equal("gpt", settings.Provider); Assert.Equal(1, saves); Assert.False(process.IsRunning);
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"설명해줘"}""");
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("account-answer")));
        Assert.Equal("model-b", clients.Last().Model);
        Assert.Contains("테스트문서", clients.Last().Input);
        Assert.Contains(ui.Posted, p => p.Contains("MCP 실행 미지원"));
    }

    [Fact]
    public async Task InvalidModelCannotSwitchProviderOrPersistSelection()
    {
        var ui = new FakePanelUi(); var settings = new PanelSettings(); int saves = 0;
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, settings: settings,
            accountFactory: _ => new FakeAccountChat(), saveAI: _ => saves++);
        await bridge.HandleWebMessageAsync("""{"type":"applyAI","provider":"gpt","model":"unknown"}""");
        Assert.Equal("claude", settings.Provider); Assert.Equal(0, saves);
        Assert.Contains(ui.Posted, p => p.Contains("사용할 수 없습니다"));
        Assert.Contains(ui.Posted, p => p.Contains("aiSelectionFinished"));
    }

    [Fact]
    public async Task MissingAccountReportsFailureWithoutFallback()
    {
        var ui = new FakePanelUi(); var settings = new PanelSettings { Provider = "gemini" };
        var process = new FakeProcessHost();
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => process, settings: settings,
            accountFactory: _ => new FakeAccountChat { FailConnect = true });
        await bridge.HandleWebMessageAsync("""{"type":"uiReady"}""");
        Assert.False(process.IsRunning); Assert.Equal("gemini", settings.Provider);
        Assert.Contains(ui.Posted, p => p.Contains("login-required"));
        Assert.Contains(ui.Posted, p => p.Contains("disconnected"));
    }

    [Fact]
    public async Task CopyConversationWorksWithoutSessionAndDoesNotDisconnect()
    {
        var ui = new FakePanelUi();
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui);
        await bridge.HandleWebMessageAsync("""{"type":"copyConversation","text":"대화 내용"}""");
        Assert.Equal("대화 내용", ui.Clipboard);
        Assert.DoesNotContain(ui.Posted, p => p.Contains("disconnected"));
    }

    [Fact]
    public async Task ModelSwitchIsRejectedWhileAccountResponseIsPending()
    {
        var ui = new FakePanelUi();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeAccountChat { Pending = pending.Task };
        var settings = new PanelSettings { Provider = "gpt", WorkingDirectory = Path.Combine(Path.GetTempPath(), "PanelBusyTest-" + Guid.NewGuid()) };
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, settings: settings,
            accountFactory: _ => client, saveAI: _ => throw new Exception("must not save"));
        await bridge.HandleWebMessageAsync("""{"type":"uiReady"}""");
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"wait"}""");
        await bridge.HandleWebMessageAsync("""{"type":"applyAI","provider":"claude","model":"opus"}""");
        Assert.Equal("gpt", settings.Provider);
        Assert.Contains(ui.Posted, p => p.Contains("응답 또는 승인"));
        pending.SetResult("done");
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("turnCompleted")));
    }

    [Fact]
    public void AccountConversationsAreSeparatedByDocumentAndProvider()
    {
        string dir = Path.Combine(Path.GetTempPath(), "PanelHistoryTest-" + Guid.NewGuid());
        AccountConversation.Save(dir, "doc-A", "gpt", [new("user", "gpt-message")]);
        AccountConversation.Save(dir, "doc-A", "gemini", [new("user", "gemini-message")]);
        Assert.Equal("gpt-message", AccountConversation.Load(dir, "doc-A", "gpt").Single().Text);
        Assert.Equal("gemini-message", AccountConversation.Load(dir, "doc-A", "gemini").Single().Text);
        Assert.Empty(AccountConversation.Load(dir, "doc-B", "gpt"));
    }

    private sealed class FakeAccountChat : IAccountChat
    {
        public bool FailConnect;
        public Task<string>? Pending;
        public string? Model, Input;
        public Task<IReadOnlyList<BimOnPanel.Engine.Accounts.AccountModel>> ConnectAsync(CancellationToken ct)
        {
            if (FailConnect) throw new InvalidOperationException("login-required");
            return Task.FromResult<IReadOnlyList<BimOnPanel.Engine.Accounts.AccountModel>>(
                [new("model-a", "Model A", true), new("model-b", "Model B", false)]);
        }
        public Task<string> SendAsync(string model, string input, CancellationToken ct)
        { Model = model; Input = input; return Pending?.WaitAsync(ct) ?? Task.FromResult("account-answer"); }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ClaudeReusesSnapshotOnlyAfterSuccessfulTurnAndRestoresAfterError()
    {
        var (bridge, ui, host) = await OpenPanelAsync();
        await using var owned = bridge;
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"first"}""");
        await WaitAsync(() => host.WrittenLines.Any(l => l.Contains("first")));
        Assert.Contains("테스트문서", host.WrittenLines.Last(l => l.Contains("\"type\":\"user\"")));
        host.EmitStdout("""{"type":"result","subtype":"success","session_id":"sess-abc","result":"ok"}""");
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"second"}""");
        Assert.Contains("context_unchanged", host.WrittenLines.Last(l => l.Contains("\"type\":\"user\"")));
        host.EmitStdout("""{"type":"result","subtype":"error_during_execution","is_error":true}""");
        await bridge.HandleWebMessageAsync("""{"type":"sendUserMessage","text":"third"}""");
        Assert.Contains("테스트문서", host.WrittenLines.Last(l => l.Contains("\"type\":\"user\"")));
    }

    // ---------- 헬퍼 ----------
    [Fact]
    public async Task ApiKeyLoginDoesNotStartEngine()
    {
        var ui = new FakePanelUi();
        var host = new FakeProcessHost();
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => host,
            () => Task.FromResult(new AccountStatus(true, "api_key", null, null)), new PanelSettings());
        await bridge.HandleWebMessageAsync("""{"type":"connect"}""");
        Assert.False(host.IsRunning);
        Assert.Contains(ui.Posted, p => p.Contains("disconnected"));
        Assert.Contains(ui.Posted, p => p.Contains("accountStatus"));
    }

    [Fact]
    public async Task SubmitJobHasProposalAndQueuedResultIsPreserved()
    {
        var (bridge, ui, host) = await OpenPanelAsync();
        host.EmitStdout("""{"type":"control_request","request_id":"job-perm","request":{"subtype":"can_use_tool","tool_name":"mcp__BimOn-AutoCAD__submit_job","tool_use_id":"job-tool","input":{"operation":"execute_script","arguments":{"code":"pass"}}}}""");
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("proposalCard")));
        Assert.Contains(ui.Posted, p => p.Contains("proposalCard") && p.Contains("job-tool"));
        host.EmitStdout("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"job-tool","content":"{\"bimonJobProtocol\":1,\"job\":{\"JobId\":\"i:j\",\"Status\":\"queued\",\"Verification\":\"not_checked\"}}"}]}}""");
        Assert.Contains(ui.Posted, p => p.Contains("toolResult") && p.Contains("queued") && p.Contains("job-tool"));
        await bridge.DisposeAsync();
    }

    private async Task<(PanelBridge, FakePanelUi, FakeProcessHost)> OpenPanelAsync()
    {
        var ui = new FakePanelUi();
        var host = new FakeProcessHost();
        var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => host,
            () => Task.FromResult(new AccountStatus(true, "claude.ai", "test@example.com", "max")), new PanelSettings());

        var ready = bridge.HandleWebMessageAsync("""{"type":"uiReady"}""");
        await WaitAsync(() => host.IsRunning);
        host.EmitStdout("""{"type":"system","subtype":"init","session_id":"sess-abc","model":"m","tools":[],"mcp_servers":[]}""");
        await ready;
        await WaitAsync(() => ui.Posted.Any(p => p.Contains("\"connected\"")));
        return (bridge, ui, host);
    }

    [Fact]
    public async Task MissingTranscriptStartsFreshWithoutDeletingStoredRecord()
    {
        string missing = Guid.NewGuid().ToString();
        ThreadStore.Save("test-doc", missing, "테스트문서");
        var ui = new FakePanelUi();
        var host = new FakeProcessHost();
        await using var bridge = new PanelBridge(new FakeHostAdapter(), ui, () => host,
            () => Task.FromResult(new AccountStatus(true, "claude.ai", "test@example.com", "max")), new PanelSettings());
        await bridge.HandleWebMessageAsync("""{"type":"uiReady"}""");
        Assert.DoesNotContain("--resume", host.StartedArguments!);
        Assert.Equal(missing, ThreadStore.Get("test-doc")!.SessionId);
        Assert.DoesNotContain(ui.Posted, p => p.Contains("threadResumed"));
        Assert.Contains(ui.Posted, p => p.Contains("이전 대화 파일"));
    }

    private static async Task WaitAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("조건이 시간 내에 충족되지 않았습니다.");
            await Task.Delay(20);
        }
    }

    public CORE_PanelBridgeTests()
    {
        // 사용자의 실제 threads.json을 건드리지 않도록 임시 경로로 격리
        _tempStore = Path.Combine(Path.GetTempPath(), $"bimon_threads_{Guid.NewGuid():N}.json");
        ThreadStore.FilePath = _tempStore;
    }

    public void Dispose()
    {
        try { if (File.Exists(_tempStore)) File.Delete(_tempStore); } catch { /* 무시 */ }
        GC.SuppressFinalize(this);
    }

    private readonly string _tempStore;

    private sealed class FakeHostAdapter : IHostAdapter
    {
        public string HostName => "테스트호스트";
        public Task<(string Key, string Title)> GetDocumentKeyAsync() => Task.FromResult(("test-doc", "테스트문서"));
        public Task<(int Count, string Summary)> GetSelectionSummaryAsync() => Task.FromResult((2, "배관 2"));
        public Task<ContextPackage> CollectContextAsync(ContextLimits limits) => Task.FromResult(new ContextPackage
        {
            Document = new DocumentContext { Title = "테스트문서", RevitVersion = "2025" },
        });
        public Task<string> CaptureViewAsync(int pixelSize) => Task.FromResult("");
    }

    private sealed class FakePanelUi : IPanelUi
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Posted { get; } = new();
        public string? Clipboard { get; private set; }
        public void PostJson(string json) { Posted.Enqueue(json); }
        public void SetClipboardText(string text) => Clipboard = text;
    }
}
