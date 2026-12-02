// ============================================================
// [파일 역할] Claude Code 장수명 세션 관리 — 구동/턴 큐잉(idle-only)/권한 회신/자동 재기동(+resume)
// [핵심 메서드] StartAsync — 프로세스 구동 + initialize 핸드셰이크 / SendUserTurnAsync — idle-only 턴 전송
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md §5.1·F5·F6
// [최종 동기화] 2026-12-01
// ============================================================

using System.Text;
using BimOnPanel.Contracts;

namespace BimOnPanel.Engine;

/// <summary>프로세스 1개 = 세션 1개. 스레드 안전. 이벤트는 IO 스레드에서 발화되므로
/// UI 셸은 자체 디스패처로 마샬링해야 한다 (Revit에선 ExternalEvent — 스펙 §5.4).</summary>
public sealed class ClaudeSession : IAsyncDisposable
{
    /// <summary>[CORE] 프로세스를 구동하고 initialize control 핸드셰이크를 보낸다.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        _options.Validate();
        await StartProcessAsync(_options.ResumeSessionId, ct).ConfigureAwait(false);
    }

    /// <summary>[CORE] 사용자 턴 1건을 보낸다. 턴 진행 중이면 큐에 대기(idle-only 전송 — 스펙 F6:
    /// mid-turn stdin 히스토리 유실 이슈 대응). 반환 Task는 해당 턴의 result 수신 시 완료된다.
    /// imageFilePath가 있으면 파일을 base64 image 블록으로 첨부한다 (PNG/JPEG).</summary>
    public Task<ResultEvent> SendUserTurnAsync(string text, string? imageFilePath = null)
    {
        var entry = new TurnEntry(text, imageFilePath,
            new TaskCompletionSource<ResultEvent>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_gate)
        {
            if (_stopping || (!IsReady && !_restarting))
                throw new InvalidOperationException("엔진이 연결되지 않았습니다. 연결 버튼으로 다시 연결하세요.");
            _queue.Enqueue(entry);
        }
        _ = PumpAsync();
        return entry.Tcs.Task;
    }

    /// <summary>응답 중지 — control_request(interrupt) 전송 (스펙 F1 [중지] 버튼).</summary>
    public Task InterruptAsync() => WriteAsync(WireMessages.InterruptRequest(NextRequestId()));

    /// <summary>이번 세션 동안 해당 도구를 항상 허용 (F5 다이얼로그의 [이번 세션 항상 허용]).</summary>
    public void AllowToolForSession(string toolName)
    {
        lock (_gate) _sessionAllowedTools.Add(toolName);
    }

    public async Task StopAsync()
    {
        _stopping = true;
        IsReady = false;
        _initialized?.TrySetCanceled();
        var host = _host;
        if (host is not null) await host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        FailPendingTurns("세션이 종료되었습니다.");
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_host is not null) await _host.DisposeAsync().ConfigureAwait(false);
    }

    // ---------- private ----------

    private async Task StartProcessAsync(string? resumeId, CancellationToken ct)
    {
        var launch = CliLocator.Resolve(_options.CliPath);
        var host = _hostFactory();
        var initialized = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _initialized = initialized;
        _initializeRequestId = NextRequestId();
        IsReady = false;
        host.StdoutLineReceived += line => { if (ReferenceEquals(_host, host) && !_stopping) OnStdoutLine(line); };
        host.StderrLineReceived += line => { if (ReferenceEquals(_host, host)) Diagnostic?.Invoke("[stderr] " + line); };
        host.Exited += code => { if (ReferenceEquals(_host, host)) OnProcessExited(code); };
        _host = host;
        ConnectionChanged?.Invoke("connecting", "Claude 연결 중…");
        try
        {
            host.Start(launch.FileName, launch.BuildArguments(BuildCliArguments(resumeId)), _options.WorkingDirectory);
            Diagnostic?.Invoke($"엔진 프로세스 시작 (resume={resumeId ?? "신규"})");
            await host.WriteLineAsync(WireMessages.InitializeRequest(_initializeRequestId), ct).ConfigureAwait(false);
            await initialized.Task.WaitAsync(_options.InitializeTimeout, ct).ConfigureAwait(false);
            if (!host.IsRunning || _stopping) throw new InvalidOperationException("연결 중 엔진이 종료되었습니다.");
            IsReady = true;
            ConnectionChanged?.Invoke("ready", "Claude 준비 완료 — MCP 상태는 첫 요청에서 확인합니다.");
        }
        catch
        {
            IsReady = false;
            if (ReferenceEquals(_host, host)) _host = null;
            await host.DisposeAsync().ConfigureAwait(false);
            ConnectionChanged?.Invoke("disconnected", "엔진 초기화 실패 — 다시 연결하세요.");
            throw;
        }
    }

    private string BuildCliArguments(string? resumeId)
    {
        // 실측(2026-08-02, CLI 2.1.138): --input-format stream-json은 -p(--print)와 함께만 동작.
        var sb = new StringBuilder("-p --input-format stream-json --output-format stream-json")
            .Append(" --verbose --include-partial-messages")
            .Append(" --max-turns ").Append(_options.MaxTurns)
            .Append(" --permission-mode ").Append(_options.PermissionMode);
        if (_options.RoutePermissionsToStdio) sb.Append(" --permission-prompt-tool stdio");
        if (_options.McpConfigPath is { } mcp)
        {
            sb.Append(" --mcp-config \"").Append(mcp).Append('"');
            if (_options.StrictMcpConfig) sb.Append(" --strict-mcp-config");
        }
        if (_options.SettingSources is not null)
            sb.Append(" --setting-sources \"").Append(_options.SettingSources).Append('"');
        if (_options.Model is { } model) sb.Append(" --model ").Append(model);
        if (_options.AllowedTools.Count > 0)
            sb.Append(" --allowedTools \"").Append(string.Join(",", _options.AllowedTools)).Append('"');
        if (resumeId is not null) sb.Append(" --resume ").Append(resumeId);
        foreach (var extra in _options.ExtraArguments) sb.Append(' ').Append(extra);
        return sb.ToString();
    }

    private void OnStdoutLine(string line)
    {
        foreach (var ev in NdjsonParser.ParseMany(line)) HandleEvent(ev);
    }

    private void HandleEvent(EngineEvent ev)
    {
        switch (ev)
        {
            case ControlResponseEvent control when control.RequestId == _initializeRequestId:
                if (control.Subtype == "success") _initialized?.TrySetResult(true);
                else _initialized?.TrySetException(new InvalidOperationException("Claude 초기화가 거부되었습니다."));
                break;
            case InitEvent init:
                SessionId = init.SessionId ?? SessionId;
                EventReceived?.Invoke(init);
                break;
            case PermissionRequestEvent perm:
                _ = HandlePermissionAsync(perm);
                EventReceived?.Invoke(perm);
                break;
            case ResultEvent result:
                SessionId = result.SessionId ?? SessionId;
                CompleteCurrentTurn(result);
                break;
            default:
                if (ev.SessionId is { } sid) SessionId ??= sid;
                EventReceived?.Invoke(ev);
                break;
        }
    }

    private async Task HandlePermissionAsync(PermissionRequestEvent perm)
    {
        PermissionDecision decision;
        bool preApproved;
        lock (_gate) preApproved = _sessionAllowedTools.Contains(perm.ToolName);

        if (preApproved)
            decision = PermissionDecision.Allowed;
        else if (PermissionHandler is { } handler)
        {
            try { decision = await handler(perm).ConfigureAwait(false); }
            catch (Exception ex) { decision = PermissionDecision.Denied("권한 핸들러 오류: " + ex.Message); }
        }
        else
            decision = PermissionDecision.Denied("권한 핸들러가 등록되지 않았습니다.");

        Diagnostic?.Invoke($"권한 {(decision.Allow ? "허용" : "거부")}: {perm.ToolName} (request_id={perm.RequestId})");
        await WriteAsync(decision.Allow
            ? WireMessages.ControlAllow(perm.RequestId, perm.InputJson)
            : WireMessages.ControlDeny(perm.RequestId, decision.Reason ?? "사용자가 거부했습니다."))
            .ConfigureAwait(false);
    }

    private void CompleteCurrentTurn(ResultEvent result)
    {
        TurnEntry? current;
        lock (_gate) { current = _current; _current = null; }
        current?.Tcs.TrySetResult(result);
        TurnCompleted?.Invoke(result);
        EventReceived?.Invoke(result);

        // 실측(2026-08-02): --max-turns는 프로세스 런 누적으로 소진됨 → 한도 도달 시
        // --resume 재기동으로 예산을 초기화해 다음 턴을 계속 받을 수 있게 한다.
        if (result.Subtype == "error_max_turns" && !_stopping)
        {
            Diagnostic?.Invoke("max-turns 한도 도달 — 세션을 --resume으로 재기동해 예산을 초기화합니다.");
            _ = RestartAsync();
        }
        else
        {
            _ = PumpAsync();
        }
    }

    private async Task PumpAsync()
    {
        TurnEntry? next = null;
        lock (_gate)
        {
            if (!_stopping && !_restarting && IsReady && _current is null && _queue.Count > 0 && _host is { IsRunning: true })
            {
                next = _queue.Dequeue();
                _current = next;
            }
        }
        if (next is null) return;
        try
        {
            string? imageBase64 = null;
            string mediaType = "image/png";
            if (next.ImageFilePath is { } path)
            {
                imageBase64 = Convert.ToBase64String(await File.ReadAllBytesAsync(path).ConfigureAwait(false));
                if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    mediaType = "image/jpeg";
            }
            await WriteAsync(WireMessages.UserTurn(next.Text, SessionId, imageBase64, mediaType)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            bool owned;
            lock (_gate) { owned = ReferenceEquals(_current, next); if (owned) _current = null; }
            if (owned) PublishFailure(next, "engine_send_failed", "전송 실패: " + ex.Message);
            _ = PumpAsync();
        }
    }

    private void OnProcessExited(int exitCode)
    {
        bool wasReady = IsReady;
        IsReady = false;
        _initialized?.TrySetException(new InvalidOperationException($"연결 중 엔진 종료 (exit={exitCode})"));
        if (_stopping || _restarting || !wasReady) return;
        Diagnostic?.Invoke($"엔진 프로세스 종료 감지 (exit={exitCode})");
        ConnectionChanged?.Invoke("disconnected", "엔진 연결이 끊어졌습니다. 진행 중 작업은 자동 재전송하지 않습니다.");
        TurnEntry? current;
        lock (_gate) { current = _current; _current = null; }
        if (current is not null)
            PublishFailure(current, "engine_process_exited",
                "엔진 프로세스가 종료되었습니다. 실행 중이던 MCP 작업은 결과를 확인한 후 다시 요청하세요.");

        if (Interlocked.Increment(ref _restartCount) <= _options.MaxRestarts)
        {
            Diagnostic?.Invoke($"자동 재기동 시도 {_restartCount}/{_options.MaxRestarts} (--resume {SessionId ?? "없음"})");
            _ = RestartAsync();
        }
        else
        {
            Diagnostic?.Invoke("재기동 한도 초과 — 세션을 중단합니다.");
            FailPendingTurns("엔진 재기동 한도를 초과했습니다.");
        }
    }

    private async Task RestartAsync()
    {
        lock (_gate) { if (_stopping || _restarting) return; _restarting = true; }
        IsReady = false;
        try
        {
            var old = _host;
            _host = null;
            if (old is not null) await old.DisposeAsync().ConfigureAwait(false);
            if (_stopping) return;
            await StartProcessAsync(SessionId ?? _options.ResumeSessionId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke("재기동 실패: " + ex.Message);
            FailPendingTurns("엔진 재기동 실패: " + ex.Message);
            return;
        }
        finally { _restarting = false; }
        await PumpAsync().ConfigureAwait(false);
    }

    private void FailPendingTurns(string reason)
    {
        List<TurnEntry> pending = [];
        lock (_gate)
        {
            if (_current is not null) { pending.Add(_current); _current = null; }
            while (_queue.Count > 0) pending.Add(_queue.Dequeue());
        }
        foreach (var t in pending) PublishFailure(t, "engine_stopped", reason);
    }

    private void PublishFailure(TurnEntry turn, string subtype, string reason)
    {
        var result = new ResultEvent { Subtype = subtype, IsError = true, ResultText = reason, SessionId = SessionId };
        if (!turn.Tcs.TrySetResult(result)) return;
        TurnCompleted?.Invoke(result);
        EventReceived?.Invoke(result);
    }

    private Task WriteAsync(string line) =>
        _host?.WriteLineAsync(line) ?? throw new InvalidOperationException("세션이 시작되지 않았습니다.");

    private string NextRequestId() =>
        $"req_{Interlocked.Increment(ref _requestCounter)}_{Guid.NewGuid():N}";

    // ---------- 속성/이벤트 ----------

    public bool IsReady { get; private set; }
    public event Action<string, string>? ConnectionChanged;
    private TaskCompletionSource<bool>? _initialized;
    private string? _initializeRequestId;

    public string? SessionId { get; private set; }
    public bool IsBusy { get { lock (_gate) return _current is not null; } }

    /// <summary>권한 요청 콜백. 미등록 시 기본 거부 (스펙 F5 — 말없이 허용하지 않는다).</summary>
    public Func<PermissionRequestEvent, Task<PermissionDecision>>? PermissionHandler { get; set; }

    public event Action<EngineEvent>? EventReceived;
    public event Action<ResultEvent>? TurnCompleted;
    public event Action<string>? Diagnostic;

    // ---------- 필드 ----------

    public ClaudeSession(EngineOptions options, Func<IProcessHost>? hostFactory = null)
    {
        _options = options;
        _hostFactory = hostFactory ?? (() => new ProcessHost());
    }

    private sealed record TurnEntry(string Text, string? ImageFilePath, TaskCompletionSource<ResultEvent> Tcs);

    private readonly EngineOptions _options;
    private readonly Func<IProcessHost> _hostFactory;
    private readonly object _gate = new();
    private readonly Queue<TurnEntry> _queue = new();
    private readonly HashSet<string> _sessionAllowedTools = [];
    private IProcessHost? _host;
    private TurnEntry? _current;
    private volatile bool _stopping;
    private volatile bool _restarting;
    private int _restartCount;
    private int _requestCounter;
}
