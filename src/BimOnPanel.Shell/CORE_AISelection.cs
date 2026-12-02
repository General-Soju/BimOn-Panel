// ============================================================
// [파일 역할] AI·모델 선택, 계정 연결, 제공자별 대화 라우팅
// [핵심 메서드] ApplyAIAsync / ConnectAccountAsync / SendAccountAsync
// [연결 문서] docs/FLOW.md #AI-모델-선택
// [최종 동기화] 2026-12-01
// ============================================================
using System.Text.Json;
using BimOnPanel.Contracts;
using BimOnPanel.Engine;
using BimOnPanel.Engine.Accounts;
namespace BimOnPanel.Shell;
public sealed partial class PanelBridge
{
    private string SelectedModel => _settings.Provider == "claude" ? _settings.Model ?? "default"
        : _settings.ProviderModels.GetValueOrDefault(_settings.Provider, "default");
    private bool AccountBusy => _accountTurn is { IsCompleted: false };
    private void PostAIConfig() => Post(new { type = "aiConfig", provider = _settings.Provider,
        model = SelectedModel, capability = _settings.Provider == "claude" ? "대화 · MCP 조회/변경" : "대화 · 문서 컨텍스트 설명 (MCP 실행 미지원)" });

    private async Task<IReadOnlyList<AccountModel>> DiscoverModelsAsync(string provider)
    {
        if (provider == "claude") return [new("default", "Claude 기본 모델", true),
            new("sonnet", "Sonnet", false), new("opus", "Opus", false), new("haiku", "Haiku", false)];
        ValidateProvider(provider);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var client = CreateAccount(provider);
        return await client.ConnectAsync(timeout.Token);
    }
    private async Task LoadModelsAsync(string provider)
    {
        try
        {
            var models = await DiscoverModelsAsync(provider);
            Post(new { type = "modelCatalog", provider, models = models.Select(m => new { id = m.Id, name = m.Name, isDefault = m.IsDefault }).ToArray() });
        }
        catch (Exception ex) { Post(new { type = "modelCatalog", provider, error = ex.Message }); }
    }
    private static void ValidateProvider(string provider)
    { if (provider is not ("claude" or "gpt" or "gemini")) throw new InvalidOperationException("지원하지 않는 AI입니다."); }
    private IAccountChat CreateAccount(string provider) => _accountFactory?.Invoke(provider) ??
        new AccountChat(provider, Path.Combine(_settings.WorkingDirectory, "accounts", provider), _settings.GeminiExecutable);

    private async Task ApplyAIAsync(string provider, string model)
    {
        ValidateProvider(provider);
        await _connectionGate.WaitAsync();
        try
        {
            if (_session?.IsBusy == true || AccountBusy || _pendingPermissions.Count > 0)
                throw new InvalidOperationException("응답 또는 승인 처리가 끝난 후 AI·모델을 변경하세요.");
            if (_handedOff) throw new InvalidOperationException("먼저 패널로 되찾기를 누르세요.");
            var models = await DiscoverModelsAsync(provider);
            if (model == "default" && provider != "claude")
                model = models.FirstOrDefault(m => m.IsDefault)?.Id ?? models.FirstOrDefault()?.Id ?? "";
            if (!models.Any(m => m.Id == model)) throw new InvalidOperationException("선택한 모델을 현재 계정에서 사용할 수 없습니다.");
            if (provider == _settings.Provider && model == SelectedModel) { PostAIConfig(); return; }
            await StopSessionOnlyAsync();
            await StopAccountAsync();
            _settings.Provider = provider;
            if (provider == "claude") _settings.Model = model == "default" ? null : model;
            else _settings.ProviderModels[provider] = model;
            try { _saveAI(_settings); } catch (Exception ex) { PostStatus("info", "현재 창에 적용했지만 설정 저장 실패: " + ex.Message); }
            Post(new { type = "threadCleared" });
            PostAIConfig();
            if (provider == "claude")
            {
                var saved = ThreadStore.Get(_documentKey);
                if (saved is not null) ReplayHistory(saved.SessionId);
                await ConnectCoreAsync(false);
            }
            else await ConnectAccountAsync(true);
        }
        finally { _connectionGate.Release(); Post(new { type = "aiSelectionFinished" }); }
    }
    private async Task ConnectAccountAsync(bool replay)
    {
        if (_accountClient is not null) return;
        Post(new { type = "connectionState", state = "connecting" });
        PostStatus("starting", "선택한 AI 계정과 모델 확인 중…");
        _accountClient = CreateAccount(_settings.Provider);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var models = await _accountClient.ConnectAsync(timeout.Token);
            string model = SelectedModel;
            if (model == "default") model = models.FirstOrDefault(m => m.IsDefault)?.Id ?? models.FirstOrDefault()?.Id ?? "";
            if (!models.Any(m => m.Id == model)) throw new InvalidOperationException("저장된 모델을 사용할 수 없습니다. 모델을 다시 선택하세요.");
            _settings.ProviderModels[_settings.Provider] = model;
            _accountMessages = AccountConversation.Load(_settings.WorkingDirectory, _documentKey, _settings.Provider);
            if (replay) Post(new { type = "historyReplay", messages = _accountMessages.Select(m => new { role = m.Role, text = m.Text }).ToArray() });
            PostAIConfig();
            Post(new { type = "accountStatus", loggedIn = true, email = _settings.Provider == "gpt" ? "ChatGPT 계정" : "Google 계정 · 응답 시 인증 확인", subscription = "", authMethod = "account" });
            Post(new { type = "connectionState", state = "connected" });
            PostStatus("idle", "대화 준비 완료 — 문서 컨텍스트 설명 지원, MCP 실행은 Claude에서 지원합니다.");
        }
        catch { await StopAccountAsync(); Post(new { type = "connectionState", state = "disconnected" }); throw; }
    }
    private async Task SendAccountAsync(string text)
    {
        try
        {
            if (AccountBusy) throw new InvalidOperationException("현재 응답을 기다리거나 중지하세요.");
            if (_accountClient is null) await ConnectAsync(false);
            if (_accountClient is null) throw new InvalidOperationException("AI 계정 연결에 실패했습니다.");
            _accountCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            PostStatus("busy", "선택한 AI가 답변 중…");
            var snapshot = await _host.CollectContextAsync(new ContextLimits(_settings.MaxContextElements,
                _settings.MaxParamsPerElement, _settings.IncludeWarnings));
            var transfer = ContextTransfer.Build(_accountMessages, text, _host.HostName, snapshot,
                _accountClient.ContinuesConversation, _lastAccountSnapshot);
            string answer = await _accountClient.SendAsync(SelectedModel, transfer.Input, _accountCancellation.Token);
            _lastAccountSnapshot = transfer.Snapshot;
            Post(new { type = "contextTransfer", continued = transfer.Continued, snapshotReused = transfer.SnapshotReused,
                sentCharacters = transfer.Input.Length, baselineCharacters = transfer.FullCharacters });
            _accountMessages.Add(new("user", text)); _accountMessages.Add(new("assistant", answer));
            try { AccountConversation.Save(_settings.WorkingDirectory, _documentKey, _settings.Provider, _accountMessages); }
            catch (Exception ex) { PostStatus("diag", "대화 기록 저장 실패: " + ex.Message); }
            Post(new { type = "modelConfirmed", provider = _settings.Provider, model = SelectedModel });
            OnEngineEvent(new ResultEvent { ResultText = answer, Subtype = "success" });
        }
        catch (Exception ex)
        {
            OnEngineEvent(new ResultEvent { IsError = true, Subtype = "account_response_failed",
                ResultText = ex is OperationCanceledException ? "요청을 중지했거나 응답 시간이 초과되었습니다. 자동 재전송하지 않았습니다." : ex.Message });
            await StopAccountAsync();
            Post(new { type = "connectionState", state = "disconnected" });
        }
        finally { Interlocked.Exchange(ref _accountCancellation, null)?.Dispose(); }
    }
    private void CancelAccountTurn()
    {
        try { _accountCancellation?.Cancel(); }
        catch (ObjectDisposedException) { /* The response completed between reading the field and cancelling it. */ }
    }
    private async Task StopAccountAsync()
    {
        CancelAccountTurn();
        _lastAccountSnapshot = null;
        var client = _accountClient; _accountClient = null;
        if (client is not null) await client.DisposeAsync();
    }
    private string? _lastAccountSnapshot;
    private IAccountChat? _accountClient;
    private Func<string, IAccountChat>? _accountFactory;
    private Action<PanelSettings> _saveAI = PanelSettings.SaveAI;
    private List<AccountMessage> _accountMessages = [];
    private CancellationTokenSource? _accountCancellation;
    private Task? _accountTurn;
}
