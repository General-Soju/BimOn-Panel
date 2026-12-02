// ============================================================
// [파일 역할] GPT·Gemini 계정 대화와 실제 모델 목록을 Panel에 제공
// [핵심 메서드] ConnectAsync / SendAsync — 계정 검증·모델 선택·대화 실행
// [연결 문서] docs/FLOW.md #AI-모델-선택
// [최종 동기화] 2026-12-01
// ============================================================
using System.Text.Json.Nodes;
using BimOnPanel.Engine.Accounts;
namespace BimOnPanel.Engine;

public interface IAccountChat : IAsyncDisposable
{
    bool ContinuesConversation => false;
    Task<IReadOnlyList<AccountModel>> ConnectAsync(CancellationToken ct);
    Task<string> SendAsync(string model, string input, CancellationToken ct);
}

public sealed class AccountChat(string provider, string directory, string? geminiExecutable = null) : IAccountChat
{
    public async Task<IReadOnlyList<AccountModel>> ConnectAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        if (provider == "gpt")
        {
            _codex = new CodexAccountClient(CodexAccountClient.FindExecutable(), directory);
            await _codex.Initialize(ct);
            await _codex.RequireAccount(ct);
            return (await _codex.AvailableModels(ct)).Select(m => new AccountModel(
                m["model"]!.ToString(), m["displayName"]?.ToString() ?? m["model"]!.ToString(),
                m["isDefault"]?.GetValue<bool>() ?? false)).ToArray();
        }
        if (provider != "gemini") throw new InvalidOperationException("지원하지 않는 AI입니다.");
        _gemini = new GeminiAccountAdapter(
            () => string.IsNullOrWhiteSpace(geminiExecutable) ? GeminiAccountAdapter.FindExecutable() : geminiExecutable,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), GeminiAccountAdapter.RunProcess);
        return await _gemini.Models(Path.Combine(directory, "discovery"), ct);
    }

    public async Task<string> SendAsync(string model, string input, CancellationToken ct)
    {
        if (_failed) throw new InvalidOperationException("이전 요청의 결과가 불확실합니다. 연결을 새로 만든 뒤 기록을 복원하세요.");
        try { return await SendCoreAsync(model, input, ct); }
        catch { _failed = true; throw; }
    }
    private async Task<string> SendCoreAsync(string model, string input, CancellationToken ct)
    {
        if (_codex is not null)
        {
            var account = (await _codex.Call("account/read", new JsonObject { ["refreshToken"] = false }, ct))["account"];
            if (account?["type"]?.ToString() != "chatgpt" || string.IsNullOrWhiteSpace(account["email"]?.ToString()))
                throw new InvalidOperationException("ChatGPT 계정 식별 정보를 확인하지 못했습니다.");
            string identity = account["email"] + "|" + account["workspaceName"];
            if (_accountIdentity != null && identity != _accountIdentity) throw new InvalidOperationException("계정이 변경되었습니다. 새 대화에서 다시 연결하세요.");
            _accountIdentity = identity;
        }
        if (_turns > 0 && _model != model) throw new InvalidOperationException("모델 변경은 연결을 다시 만든 뒤 진행하세요.");
        if (!ContinuesConversation) { _codex?.ResetConversation(); _gemini?.ResetConversation(); _turns = 0; }
        var request = new AgentInvocation(model,
            "당신은 BimOn Panel의 BIM 도우미입니다. 제공된 대화와 문서 스냅샷만 사용해 한국어로 답하세요. " +
            "현재 연결은 대화 및 컨텍스트 설명용입니다. MCP 도구를 호출하거나 모델 변경을 했다고 주장하지 마세요. " +
            "실제 조회나 변경이 필요하면 Claude MCP 연결로 전환해야 함을 설명하세요.", input);
        JsonObject result = provider == "gpt"
            ? await (_codex ?? throw new InvalidOperationException("GPT 연결이 필요합니다.")).RunConversationText(directory, request, () => Task.CompletedTask, ct)
            : await (_gemini ?? throw new InvalidOperationException("Gemini 연결이 필요합니다.")).ExecuteText(directory, request, () => Task.CompletedTask, ct);
        string text = result["text"]?.ToString() ?? throw new InvalidOperationException("빈 응답입니다.");
        string id = result["threadId"]?.ToString() ?? throw new InvalidOperationException("세션 식별자가 없습니다.");
        if (_turns > 0 && id != LastSessionId) throw new InvalidOperationException("이어지는 대화의 세션이 달라졌습니다.");
        LastSessionId = id; _turns++; _model = model;
        LastUsage = result["usage"]?.DeepClone();
        return text;
    }
    public bool ContinuesConversation => !_failed && _turns > 0 && _turns < 4;
    public string? LastSessionId { get; private set; }
    public JsonNode? LastUsage { get; private set; }
    private bool _failed;
    private int _turns;
    private string? _model;
    private string? _accountIdentity;
    public async ValueTask DisposeAsync()
    {
        _turns = 0;
        if (_codex is not null) { await _codex.DisposeAsync(); _codex = null; }
        _gemini?.Dispose(); _gemini = null;
    }
    private CodexAccountClient? _codex;
    private GeminiAccountAdapter? _gemini;
}
