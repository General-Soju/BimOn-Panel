// ============================================================
// [파일 역할] 세션 기록(JSONL) 읽기 — 재개 시 패널에 이전 대화를 다시 그리기 위한 파서
// [핵심 메서드] ReadRecent — 세션 ID로 기록 파일을 찾아 최근 대화 추출 / ParseLines — 라인 파싱(테스트용)
// [연결 문서] docs/FLOW.md #시나리오-6, BIMON_PANEL_SPEC.md F6
// [최종 동기화] 2026-11-08
// ============================================================

using System.Text;
using System.Text.Json;

namespace BimOnPanel.Engine;

/// <summary>복원된 대화 한 줄. Role은 user / assistant / tool.</summary>
public sealed record TranscriptMessage(string Role, string Text);

/// <summary>Claude Code는 세션을 `~/.claude/projects/&lt;인코딩된 cwd&gt;/&lt;sessionId&gt;.jsonl`에 기록한다.
/// 이 파일을 읽어 패널이 재개 시 이전 대화를 화면에 복원한다 (읽기 전용 — 기록을 수정하지 않는다).</summary>
public static class TranscriptReader
{
    /// <summary>[CORE] 세션 기록에서 최근 대화를 읽는다. 파일이 없으면 빈 목록.</summary>
    public static IReadOnlyList<TranscriptMessage> ReadRecent(
        string sessionId, string workingDirectory, int maxMessages = 20, int maxChars = 3000)
    {
        string? file = FindTranscriptFile(sessionId, workingDirectory);
        if (file is null) return [];
        try { return ParseLines(File.ReadLines(file), maxMessages, maxChars); }
        catch { return []; }
    }

    /// <summary>기록 파일 경로 탐색 — 인코딩된 폴더를 먼저 보고, 없으면 projects 전체를 훑는다.</summary>
    public static string? FindTranscriptFile(string sessionId, string workingDirectory)
    {
        try
        {
            string config = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            string projects = Path.Combine(config, "projects");
            if (!Directory.Exists(projects)) return null;

            string direct = Path.Combine(projects, EncodeProjectFolder(workingDirectory), sessionId + ".jsonl");
            if (File.Exists(direct)) return direct;

            foreach (string dir in Directory.EnumerateDirectories(projects))
            {
                string candidate = Path.Combine(dir, sessionId + ".jsonl");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch { /* 접근 불가 — 복원 없이 진행 */ }
        return null;
    }

    /// <summary>cwd → 프로젝트 폴더명. 영숫자가 아닌 문자는 모두 '-'로 치환된다(실측 확인).</summary>
    public static string EncodeProjectFolder(string path)
    {
        var sb = new StringBuilder(path.Length);
        foreach (char c in path) sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        return sb.ToString();
    }

    /// <summary>[CORE] JSONL 라인 → 표시용 메시지. 도구 결과·메타·서브에이전트 기록은 제외한다.</summary>
    public static IReadOnlyList<TranscriptMessage> ParseLines(
        IEnumerable<string> lines, int maxMessages = 20, int maxChars = 3000)
    {
        var all = new List<TranscriptMessage>();
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            TranscriptMessage? msg;
            try { msg = ParseOne(line, maxChars); }
            catch { continue; } // 방어적: 한 줄이 깨져도 복원 전체를 포기하지 않는다
            if (msg is not null) all.Add(msg);
        }
        return all.Count <= maxMessages ? all : all[^maxMessages..];
    }

    private static TranscriptMessage? ParseOne(string line, int maxChars)
    {
        using JsonDocument doc = JsonDocument.Parse(line);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        if (IsTrue(root, "isMeta") || IsTrue(root, "isSidechain")) return null;
        string? type = GetString(root, "type");
        if (type is not ("user" or "assistant")) return null;
        if (!root.TryGetProperty("message", out JsonElement message)) return null;

        var text = new StringBuilder();
        string? toolName = null;

        if (message.TryGetProperty("content", out JsonElement content))
        {
            if (content.ValueKind == JsonValueKind.String)
                text.Append(content.GetString());
            else if (content.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement block in content.EnumerateArray())
                {
                    switch (GetString(block, "type"))
                    {
                        case "text":
                            if (text.Length > 0) text.Append('\n');
                            text.Append(GetString(block, "text"));
                            break;
                        case "tool_use":
                            toolName ??= GetString(block, "name");
                            break;
                        case "tool_result":
                            return null; // 도구 결과 에코는 대화가 아니다
                        case "image":
                            if (text.Length > 0) text.Append('\n');
                            text.Append("[이미지 첨부]");
                            break;
                    }
                }
            }
        }

        string result = StripContext(text.ToString()).Trim();
        if (result.Length == 0)
            return toolName is null ? null : new TranscriptMessage("tool", toolName);
        if (result.Length > maxChars) result = result[..maxChars] + "…";
        return new TranscriptMessage(type!, result);
    }

    /// <summary>패널이 붙인 컨텍스트 패키지는 화면에 다시 보여줄 필요가 없다.</summary>
    private static string StripContext(string text)
    {
        int start = text.IndexOf("<bimon_context>", StringComparison.Ordinal);
        if (start < 0) return text;
        int end = text.IndexOf("</bimon_context>", start, StringComparison.Ordinal);
        return end < 0 ? text[..start] : text[..start] + text[(end + "</bimon_context>".Length)..];
    }

    private static bool IsTrue(JsonElement el, string name) =>
        el.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() : null;
}
