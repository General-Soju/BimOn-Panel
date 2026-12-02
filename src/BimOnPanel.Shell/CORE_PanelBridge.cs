// ============================================================
// [파일 역할] 채팅 UI ↔ Engine 라우팅의 호스트 무관 본체 — 연결·대화·권한/제안·캡처·영속화·핸드오프
// [핵심 메서드] HandleWebMessageAsync — UI→셸 분기 / PreparePanelAsync — 기록 먼저·연결은 뒤 / OnEngineEvent — 엔진→UI
// [연결 문서] docs/FLOW.md #시나리오-3·4·5·6, BIMON_PANEL_SPEC.md §5.5·F1·F2·F4·F5·F6
// [최종 동기화] 2026-12-01
// ============================================================

using System.Collections.Concurrent;
using System.Text.Json;
using BimOnPanel.Contracts;
using BimOnPanel.Engine;

namespace BimOnPanel.Shell;

/// <summary>호스트(Revit/AutoCAD)는 <see cref="IHostAdapter"/>·<see cref="IPanelUi"/>만 구현하면 된다.
/// 이 클래스에는 호스트 API 참조가 없다 — 이식의 경계선.</summary>
public sealed partial class PanelBridge : IAsyncDisposable
{
    /// <summary>[CORE] UI(JS) → 셸 메시지 분기.</summary>
    public async Task HandleWebMessageAsync(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            switch (root.TryGetProperty("type", out var t) ? t.GetString() : null)
            {
                case "uiReady":
                    Post(new { type = "panelConfig", creator = _settings.CreatorName, host = _host.HostName });
                    PostAIConfig();
                    RefreshSelectionChip();
                    await PreparePanelAsync();
                    break;

                case "loadModels":
                    await LoadModelsAsync(root.GetProperty("provider").GetString() ?? "claude");
                    break;
                case "applyAI":
                    await ApplyAIAsync(root.GetProperty("provider").GetString() ?? "claude", root.GetProperty("model").GetString() ?? "default");
                    break;
                case "copyConversation":
                    _ui.SetClipboardText(root.GetProperty("text").GetString() ?? "");
                    PostStatus("idle", "대화를 복사했습니다. 원하는 AI 앱의 새 대화에 붙여넣으세요.");
                    break;
                case "connect":
                    await ConnectAsync(replayHistory: true);
                    break;

                case "sendUserMessage":
                    string text = root.GetProperty("text").GetString() ?? "";
                    if (text.Trim().Length > 0) await SendUserMessageAsync(text);
                    break;

                case "handOff":
                    await HandOffAsync();
                    break;

                case "reclaim":
                    _handedOff = false;
                    Post(new { type = "handoffEnded" });
                    await ConnectAsync(replayHistory: true);
                    break;

                case "newThread":
                    if (AccountBusy || _session?.IsBusy == true) throw new InvalidOperationException("응답을 중지한 뒤 새 대화를 시작하세요.");
                    if (_settings.Provider != "claude")
                    {
                        await StopAccountAsync(); _accountMessages.Clear();
                        AccountConversation.Save(_settings.WorkingDirectory, _documentKey, _settings.Provider, _accountMessages);
                        Post(new { type = "threadCleared" }); await ConnectAsync(false); break;
                    }
                    await StopSessionOnlyAsync();
                    if (_documentKey.Length > 0) ThreadStore.Remove(_documentKey);
                    _handedOff = false;
                    Post(new { type = "threadCleared" });
                    await ConnectAsync(replayHistory: false);
                    break;

                case "exportMarkdown":
                    await ExportMarkdownAsync(root.GetProperty("markdown").GetString() ?? "");
                    break;

                case "captureView":
                    await CaptureViewAsync();
                    break;

                case "sendAnnotated":
                    await SendAnnotatedAsync(
                        root.GetProperty("text").GetString() ?? "",
                        root.GetProperty("dataUrl").GetString() ?? "");
                    break;

                case "interrupt":
                    CancelAccountTurn();
                    if (_session is not null) await _session.InterruptAsync();
                    PostStatus("busy", "중지 요청을 보냈습니다…");
                    break;

                case "permissionResponse":
                    ResolvePermission(
                        root.GetProperty("requestId").GetString() ?? "",
                        root.GetProperty("allow").GetBoolean(),
                        root.TryGetProperty("always", out var al) && al.GetBoolean());
                    break;
            }
        }
        catch (Exception ex)
        {
            PostStatus("error", "처리 실패: " + ex.Message);
            Post(new { type = "aiSelectionFinished" });
        }
    }

    /// <summary>[CORE] 패널을 열자마자 호출 — 엔진 없이 이전 대화를 먼저 보여주고(파일 읽기만),
    /// 이어서 백그라운드로 연결한다. 프로세스 기동은 토큰을 쓰지 않으므로 콜드스타트만 줄어든다.</summary>
    public async Task PreparePanelAsync()
    {
        try
        {
            (_documentKey, _documentTitle) = await _host.GetDocumentKeyAsync();
            if (_settings.Provider != "claude") { await ConnectAsync(true); return; }
            ThreadRecord? saved = _documentKey.Length > 0 ? ThreadStore.Get(_documentKey) : null;
            if (saved is not null && TranscriptReader.FindTranscriptFile(saved.SessionId, _settings.WorkingDirectory) is not null)
            {
                Post(new { type = "threadResumed", documentTitle = saved.DocumentTitle, updatedAt = saved.UpdatedAt });
                ReplayHistory(saved.SessionId);
            }
        }
        catch (Exception ex) { PostStatus("diag", "이전 대화 표시 실패: " + ex.Message); }

        await ConnectAsync(replayHistory: false);
    }

    /// <summary>선택 칩 갱신 (호스트의 선택 변경 이벤트에서 호출).</summary>
    public void RefreshSelectionChip() =>
        _ = _host.GetSelectionSummaryAsync().ContinueWith(t =>
        {
            if (t.IsFaulted) return;
            Post(new { type = "contextChipUpdate", count = t.Result.Count, summary = t.Result.Summary });
        });

    public async ValueTask DisposeAsync()
    {
        CancelAccountTurn();
        if (_accountTurn is not null) await _accountTurn;
        await StopAccountAsync();
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
    }

    public PanelBridge(IHostAdapter host, IPanelUi ui, Func<IProcessHost>? processHostFactory = null,
        Func<Task<AccountStatus>>? accountCheck = null, PanelSettings? settings = null,
        Func<string, IAccountChat>? accountFactory = null, Action<PanelSettings>? saveAI = null)
    {
        _host = host;
        _ui = ui;
        _processHostFactory = processHostFactory;
        _settings = settings ?? PanelSettings.Load();
        _accountFactory = accountFactory;
        _saveAI = saveAI ?? PanelSettings.SaveAI;
        if (_settings.Provider is not ("claude" or "gpt" or "gemini")) _settings.Provider = "claude";
        _accountCheck = accountCheck ?? (() => AccountSession.CheckAsync(_settings.WorkingDirectory));
    }

    // ---------- 연결 ----------

    /// <summary>[CORE] 엔진에 연결한다. 저장된 스레드가 있으면 --resume으로 이어간다 (스펙 F6).</summary>
    private async Task ConnectAsync(bool replayHistory)
    {
        await _connectionGate.WaitAsync();
        try { await ConnectCoreAsync(replayHistory); }
        finally { _connectionGate.Release(); }
    }

    private bool _mcpFailed;

    private async Task ConnectCoreAsync(bool replayHistory)
    {
        if (_settings.Provider != "claude") { await ConnectAccountAsync(replayHistory); return; }
        if (_session is { IsReady: true } && !_mcpFailed) return;
        if (_session is not null) await StopSessionOnlyAsync();
        if (_handedOff)
        {
            PostStatus("error", "Claude Desktop으로 넘긴 상태입니다. [패널로 되찾기] 후 연결하세요.");
            return;
        }

        Post(new { type = "connectionState", state = "connecting" });
        PostStatus("starting", "Claude 연결 중…");
        try
        {
            await StartSessionAsync(replayHistory);

        }
        catch (Exception ex)
        {
            Post(new { type = "connectionState", state = "disconnected" });
            PostStatus("error", "연결 실패: " + ex.Message + " — 연결 버튼으로 다시 시도하세요.");
        }
    }

    private async Task StartSessionAsync(bool replayHistory)
    {
        AccountStatus account = await _accountCheck();
        Post(new { type = "accountStatus", email = account.Email, subscription = account.Subscription,
            authMethod = account.AuthMethod, loggedIn = account.IsClaudeAccount });
        if (!account.IsClaudeAccount)
            throw new InvalidOperationException("Claude Code의 claude.ai 계정 로그인이 필요합니다. claude auth login 후 다시 연결하세요.");

        if (_documentKey.Length == 0)
            (_documentKey, _documentTitle) = await _host.GetDocumentKeyAsync();
        ThreadRecord? saved = _documentKey.Length > 0 ? ThreadStore.Get(_documentKey) : null;
        if (saved is not null && TranscriptReader.FindTranscriptFile(saved.SessionId, _settings.WorkingDirectory) is null)
        {
            PostStatus("info", "이전 대화 파일을 찾을 수 없어 새 대화로 연결합니다. 기존 기록은 삭제하지 않습니다.");
            saved = null;
        }

        string? mcpPath = _settings.McpConfigFor(_host.HostName);
        if (_host.HostName is "Revit" or "AutoCAD")
        {
            if (mcpPath is null) throw new InvalidOperationException($"{_host.HostName} MCP 설정이 없습니다.");
            var mcp = McpConfigurationResolver.Prepare(mcpPath, _host.HostName,
                Path.Combine(_settings.WorkingDirectory, "runtime"));
            mcpPath = mcp.ConfigPath;
            Post(new { type = "mcpInstallation", version = mcp.Version, path = mcp.BridgePath });
        }
        var options = new EngineOptions
        {
            McpConfigPath = mcpPath,
            SettingSources = "", // 사용자 로그인은 유지, 프로젝트 API키/helper/hook 설정은 상속하지 않는다.
            Model = _settings.Model,
            MaxTurns = _settings.MaxTurns,
            PermissionMode = _settings.PermissionMode,
            WorkingDirectory = _settings.WorkingDirectory,
            ResumeSessionId = saved?.SessionId,
        };
        var session = new ClaudeSession(options, _processHostFactory);
        _session = session;
        _mcpFailed = false;
        session.EventReceived += ev => { if (ReferenceEquals(_session, session)) OnEngineEvent(ev); };
        session.Diagnostic += msg => { if (ReferenceEquals(_session, session)) PostStatus("diag", msg); };
        session.ConnectionChanged += (state, detail) =>
        {
            if (!ReferenceEquals(_session, session)) return;
            Post(new { type = "connectionState", state });
            PostStatus(state == "disconnected" ? "error" : state == "connecting" ? "starting" : "idle", detail);
            if (state == "disconnected")
            {
                foreach (var pending in _pendingPermissions.Values)
                    pending.TrySetResult(PermissionDecision.Denied("엔진 연결이 종료되었습니다."));
                _pendingPermissions.Clear();
                _lastPermissionTool.Clear();
            }
        };
        session.PermissionHandler = OnPermissionRequestAsync;
        try { await session.StartAsync(); }
        catch { if (ReferenceEquals(_session, session)) _session = null; await session.DisposeAsync(); throw; }

        if (saved is not null && replayHistory)
        {
            Post(new { type = "threadResumed", documentTitle = saved.DocumentTitle, updatedAt = saved.UpdatedAt });
            ReplayHistory(saved.SessionId);
        }
    }

    private async Task StopSessionOnlyAsync()
    {
        if (_session is null) return;
        var s = _session;
        _lastClaudeSnapshot = null; _pendingClaudeSnapshot = null; _lastClaudeSessionId = null;
        _session = null;
        await s.DisposeAsync();
    }

    // ---------- 대화 ----------

    private async Task SendUserMessageAsync(string text)
    {
        if (_settings.Provider != "claude")
        {
            if (AccountBusy) { PostStatus("error", "현재 응답을 기다리거나 중지하세요."); return; }
            _accountTurn = SendAccountAsync(text); return;
        }
        try
        {
            if (_handedOff)
            {
                PostStatus("error", "이 대화는 Claude Desktop으로 넘겨진 상태입니다. [패널로 되찾기]를 먼저 누르세요.");
                Post(new { type = "turnCompleted", isError = true, resultText = "핸드오프 중 — 전송 취소됨" });
                return;
            }
            if (_session is not { IsReady: true }) await ConnectAsync(replayHistory: false);
            if (_session is null) return; // 연결 실패 — ConnectAsync가 안내를 이미 표시했다
            PostStatus("busy", "응답 생성 중…");
            _ = _session.SendUserTurnAsync(await AttachContextAsync(text));
        }
        catch (Exception ex)
        {
            PostStatus("error", "전송 실패: " + ex.Message);
        }
    }

    /// <summary>사용자 메시지에 스펙 §5.3 컨텍스트 패키지를 첨부한다 (선택 없으면 문서/뷰만).</summary>
    private async Task<string> AttachContextAsync(string text)
    {
        try
        {
            ContextPackage pkg = await _host.CollectContextAsync(new ContextLimits(
                _settings.MaxContextElements, _settings.MaxParamsPerElement, _settings.IncludeWarnings));
            string snapshotJson = JsonSerializer.Serialize(pkg, JsonOptions);
            bool reuse = _session?.SessionId is { } sessionId && sessionId == _lastClaudeSessionId && snapshotJson == _lastClaudeSnapshot;
            _pendingClaudeSnapshot = snapshotJson;
            string context = reuse ? "{\"context_unchanged\":true,\"reference\":\"previous_successful_turn\"}" : snapshotJson;
            // 호스트를 명시해 모델이 다른 프로그램(예: Revit) 도구를 찾지 않게 한다
            return $"{text}\n\n<bimon_context host=\"{_host.HostName}\">\n" +
                   $"이 대화는 {_host.HostName} 안의 BimOn Panel에서 진행됩니다. " +
                   $"{_host.HostName}용 BimOn 도구만 사용하세요. 현재 패널 프로세스 PID={Environment.ProcessId}.\n" +
                   "MCP 1.1 도구가 있으면 list_instances에서 이 PID의 인스턴스를 선택하고 list_documents로 활성 문서 ID를 확인하세요. " +
                   "변경은 submit_job에 실제 targetInstanceId/documentId와 고유 idempotencyKey를 전달하세요. " +
                   "queued/running은 완료가 아닙니다. get_job으로 확인한 뒤 별도로 결과를 조회하세요. " +
                   "unknown/응답 유실은 새 키로 자동 재실행하지 마세요. cancel_job은 실행 중 작업의 강제 중단이 아닙니다.\n" +
                   $"{context}\n</bimon_context>";
        }
        catch (Exception ex)
        {
            PostStatus("diag", "컨텍스트 수집 실패(무시하고 전송): " + ex.Message);
            return text;
        }
    }

    /// <summary>[CORE] 엔진 이벤트 → UI 렌더 메시지 변환 (IO 스레드에서 호출됨 → Post가 마샬링).</summary>
    private void OnEngineEvent(EngineEvent ev)
    {
        switch (ev)
        {
            case InitEvent init:
                bool mcpFailed = _mcpFailed = init.McpServers.Any(s => s.Status != "connected") ||
                    ((_host.HostName is "Revit" or "AutoCAD") && init.McpServers.Count == 0);
                Post(new { type = "connectionState", state = mcpFailed ? "degraded" : "connected" });
                if (mcpFailed) PostStatus("error", "Claude는 연결됐지만 MCP 연결을 확인하지 못했습니다. 연결 버튼으로 다시 확인하세요.");
                if (init.SessionId is { Length: > 0 } sid && _documentKey.Length > 0)
                    ThreadStore.Save(_documentKey, sid, _documentTitle); // 스레드 영속화 (스펙 F6)
                Post(new
                {
                    type = "sessionInfo",
                    sessionId = init.SessionId,
                    model = init.Model,
                    mcpServers = init.McpServers.Select(s => $"{s.Name}:{s.Status}").ToArray(),
                });
                break;
            case TextDeltaEvent delta:
                Post(new { type = "streamDelta", text = delta.Text });
                break;
            case AssistantMessageEvent asst:
                foreach (var tu in asst.ToolUses)
                    Post(new { type = "toolStatus", name = tu.Name, toolUseId = tu.Id, state = "running" });
                break;
            case ToolResultEvent tr:
                var job = JobResultReader.Read(tr.ContentSummary);
                Post(new { type = "toolResult", toolUseId = tr.ToolUseId,
                    summary = Truncate(tr.ContentSummary, 300), isError = tr.IsError, job });
                break;
            case ResultEvent result:
                if (_settings.Provider == "claude")
                {
                    _lastClaudeSnapshot = result.IsError ? null : _pendingClaudeSnapshot;
                    _lastClaudeSessionId = result.IsError ? null : _session?.SessionId;
                    _pendingClaudeSnapshot = null;
                }
                bool maxTurns = result.Subtype == "error_max_turns";
                Post(new
                {
                    type = "turnCompleted",
                    isError = result.IsError || maxTurns,
                    subtype = result.Subtype,
                    resultText = maxTurns
                        ? "처리 턴 한도에 도달해 응답이 중단되었습니다. \"계속해줘\"라고 입력하면 이어서 진행합니다."
                        : result.ResultText ?? (result.IsError ? "요청 처리에 실패했습니다 (" + result.Subtype + "). 연결 상태와 작업 결과를 확인하세요." : null),
                    costUsd = result.TotalCostUsd,
                    inputTokens = result.InputTokens,
                    outputTokens = result.OutputTokens,
                });
                PostStatus(result.IsError && !maxTurns ? "error" : "idle",
                    maxTurns ? "한도 도달 — \"계속해줘\"로 이어갈 수 있습니다."
                    : result.IsError ? (result.ResultText ?? "턴 실패") : "대기 중");
                break;
        }
    }

    // ---------- 권한 / 제안 카드 ----------

    private Task<PermissionDecision> OnPermissionRequestAsync(PermissionRequestEvent request)
    {
        bool isModify = _settings.IsModifyTool(request.ToolName);

        // 자동 허용 목록 (스펙 F5: 조회 계열 기본 허용). 단 모델 변경 도구는 항상 제안 카드로 승격 (D5).
        if (!isModify && _settings.IsAutoAllowed(request.ToolName))
        {
            PostStatus("diag", "자동 허용: " + request.ToolName);
            return Task.FromResult(PermissionDecision.Allowed);
        }

        var tcs = new TaskCompletionSource<PermissionDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPermissions[request.RequestId] = tcs;
        _lastPermissionTool[request.RequestId] = request.ToolName;
        Post(new
        {
            type = isModify ? "proposalCard" : "permissionRequest",
            requestId = request.RequestId,
            toolUseId = request.ToolUseId,
            toolName = request.ToolName,
            input = Truncate(request.InputJson, 500),
            summary = isModify ? SummarizeChange(request) : null,
        });

        // 무응답 방치 시 턴이 영구 대기하는 것 방지
        _ = Task.Delay(TimeSpan.FromMinutes(2)).ContinueWith(_ =>
        {
            if (_pendingPermissions.TryRemove(request.RequestId, out var pending))
                pending.TrySetResult(PermissionDecision.Denied("응답 시간 초과(2분)"));
        });
        return tcs.Task;
    }

    private void ResolvePermission(string requestId, bool allow, bool always)
    {
        if (!_pendingPermissions.TryRemove(requestId, out var tcs)) return;
        if (allow && always && _session is not null && _lastPermissionTool.TryGetValue(requestId, out var tool))
            _session.AllowToolForSession(tool);
        _lastPermissionTool.TryRemove(requestId, out _);
        tcs.TrySetResult(allow
            ? PermissionDecision.Allowed
            : PermissionDecision.Denied("사용자가 패널에서 거부했습니다."));
    }

    /// <summary>제안 카드용 변경 요약 — 도구 입력에서 대상 요소·파라미터·값을 뽑아 사람이 읽을 문장으로.</summary>
    private static string SummarizeChange(PermissionRequestEvent request)
    {
        if (request.ToolName.EndsWith("__submit_job", StringComparison.Ordinal))
            return "작업 접수 요청 — 대상·operation·arguments를 확인하세요. 접수 후 get_job으로 완료 여부를 확인합니다. " + Truncate(request.InputJson, 260);
        if (request.ToolName.EndsWith("__cancel_job", StringComparison.Ordinal))
            return "작업 취소 요청 — 대기 작업은 취소되며 실행 중 작업은 취소 요청만 기록됩니다. " + Truncate(request.InputJson, 160);
        try
        {
            using var doc = JsonDocument.Parse(request.InputJson);
            var root = doc.RootElement;
            string? Get(params string[] names)
            {
                foreach (var n in names)
                    if (root.TryGetProperty(n, out var v))
                        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
                return null;
            }

            string? elementId = Get("element_id", "elementId", "id", "handle");
            string? param = Get("parameter_name", "parameterName", "parameter", "property", "name");
            string? value = Get("value", "new_value", "newValue");
            string? code = Get("code", "script", "script_name", "scriptName");

            if (param is not null) return $"요소 {elementId ?? "?"} 의 [{param}] → \"{value ?? "?"}\" 로 변경";
            if (code is not null) return $"스크립트 실행 ({Truncate(code, 120)})";
            return $"모델 변경 요청 — 입력: {Truncate(request.InputJson, 160)}";
        }
        catch { return "모델 변경 요청 (입력 파싱 불가)"; }
    }

    // ---------- 캡처 + 주석 ----------

    private async Task CaptureViewAsync()
    {
        try
        {
            PostStatus("busy", "화면 캡처 중…");
            string path = await _host.CaptureViewAsync(_settings.CapturePixelSize);
            byte[] bytes = await File.ReadAllBytesAsync(path);
            Post(new { type = "captureReady", dataUrl = "data:image/png;base64," + Convert.ToBase64String(bytes) });
            PostStatus("idle", "주석을 그린 뒤 질문과 함께 전송하세요.");
        }
        catch (Exception ex)
        {
            PostStatus("error", "화면 캡처 실패: " + ex.Message);
            Post(new { type = "captureFailed" });
        }
    }

    private async Task SendAnnotatedAsync(string text, string dataUrl)
    {
        try
        {
            if (_settings.Provider != "claude") throw new InvalidOperationException("현재 AI 연결은 이미지 첨부를 지원하지 않습니다. Claude로 전환하세요.");
            if (_handedOff) throw new InvalidOperationException("핸드오프 중입니다. 패널로 되찾기 후 전송하세요.");
            int comma = dataUrl.IndexOf(',');
            if (comma < 0) throw new FormatException("이미지 데이터 형식 오류");

            string dir = Path.Combine(Path.GetTempPath(), "BimOnPanel", "annotated");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"annotated_{Guid.NewGuid():N}.png");
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(dataUrl[(comma + 1)..]));

            if (_session is not { IsReady: true }) await ConnectAsync(replayHistory: false);
            if (_session is null) return;
            PostStatus("busy", "응답 생성 중…");
            string payload = await AttachContextAsync(
                text.Trim().Length > 0 ? text : "첨부한 화면 이미지에 표시한 부분에 대해 설명해 주세요.");
            _ = _session.SendUserTurnAsync(payload, path);
        }
        catch (Exception ex)
        {
            PostStatus("error", "주석 이미지 전송 실패: " + ex.Message);
        }
    }

    // ---------- 영속화 / 핸드오프 / 내보내기 ----------

    /// <summary>재개한 세션의 이전 대화를 패널 화면에 복원한다 (기록 파일은 읽기만 한다).</summary>
    private void ReplayHistory(string sessionId)
    {
        try
        {
            var messages = TranscriptReader.ReadRecent(
                sessionId, _settings.WorkingDirectory, _settings.HistoryMessageCount);
            if (messages.Count == 0) return;
            Post(new
            {
                type = "historyReplay",
                messages = messages.Select(m => new { role = m.Role, text = m.Text }).ToArray(),
            });
        }
        catch (Exception ex) { PostStatus("diag", "기록 복원 건너뜀: " + ex.Message); }
    }

    /// <summary>[CORE] 대화를 Claude Desktop으로 넘긴다 — 세션 파일 충돌을 막기 위해 패널은 엔진을 놓는다 (D9).</summary>
    private async Task HandOffAsync()
    {
        if (_settings.Provider != "claude") { PostStatus("info", "이 AI는 대화 복사로 원하는 앱에서 이어갈 수 있습니다."); return; }
        if (_session?.IsBusy == true) { PostStatus("error", "응답이 끝난 뒤 대화를 이어가세요."); return; }
        string? sessionId = _session?.SessionId;
        if (sessionId is null) { PostStatus("error", "아직 시작된 대화가 없습니다."); return; }

        await StopSessionOnlyAsync();
        _handedOff = true;
        Post(new { type = "connectionState", state = "disconnected" });

        string command = $"claude --resume {sessionId}";
        try { _ui.SetClipboardText(command); } catch { /* 클립보드 실패는 무시 */ }

        Post(new { type = "handoffCard", sessionId, folder = _settings.WorkingDirectory, command });
        PostStatus("idle", "Claude Code 재개 안내를 표시했습니다. 앱은 자동으로 열리지 않습니다.");
    }

    /// <summary>대화 Markdown 내보내기 — UI에서 수집한 텍스트를 파일로 저장하고 탐색기를 연다.</summary>
    private async Task ExportMarkdownAsync(string markdown)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BimOn Panel");
            Directory.CreateDirectory(dir);
            string safeTitle = string.Join("_", (_documentTitle.Length > 0 ? _documentTitle : "대화")
                .Split(Path.GetInvalidFileNameChars()));
            string path = Path.Combine(dir, $"{safeTitle}_{DateTime.Now:yyyyMMdd_HHmm}.md");

            string header = $"# BimOn Panel 대화 — {_documentTitle} ({_host.HostName})\n\n" +
                            $"- 내보낸 시각: {DateTime.Now:yyyy-MM-dd HH:mm}\n" +
                            $"- 세션 ID: {_session?.SessionId ?? "(없음)"}\n\n---\n\n";
            await File.WriteAllTextAsync(path, header + markdown, System.Text.Encoding.UTF8);

            OpenInExplorer(path);
            PostStatus("idle", "내보냄: " + path);
        }
        catch (Exception ex) { PostStatus("error", "내보내기 실패: " + ex.Message); }
    }

    private static void OpenInExplorer(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            });
        }
        catch { /* 탐색기 실행 실패는 무시 */ }
    }

    // ---------- 공통 ----------

    private void PostStatus(string state, string detail) =>
        Post(new { type = "engineStatus", state, detail });

    private void Post(object message)
    {
        try { _ui.PostJson(JsonSerializer.Serialize(message, JsonOptions)); }
        catch { /* 패널 닫힘 등 — 무시 */ }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IHostAdapter _host;
    private readonly IPanelUi _ui;
    private readonly Func<IProcessHost>? _processHostFactory;
    private readonly PanelSettings _settings;
    private readonly Func<Task<AccountStatus>> _accountCheck;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<PermissionDecision>> _pendingPermissions = new();
    private readonly ConcurrentDictionary<string, string> _lastPermissionTool = new();
    private string? _lastClaudeSnapshot, _pendingClaudeSnapshot, _lastClaudeSessionId;
    private ClaudeSession? _session;
    private string _documentKey = "";
    private string _documentTitle = "";
    private bool _handedOff;
}
