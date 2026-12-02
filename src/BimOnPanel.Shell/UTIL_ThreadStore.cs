// ============================================================
// [파일 역할] 문서별 대화 스레드(세션 ID) 영속 저장 — %APPDATA%\BimOn\threads.json
// [핵심 메서드] Get/Save — 문서 키로 sessionId 조회·저장 / Remove — 새 대화 시작
// [연결 문서] docs/FLOW.md #시나리오-6, BIMON_PANEL_SPEC.md F6·D8
// [최종 동기화] 2026-08-02
// ============================================================

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BimOnPanel.Shell;

/// <summary>세션 ID는 이 PC의 ~/.claude/projects 아래 기록을 가리키는 **머신 로컬 값**이라
/// 공유 .rvt(ExtensibleStorage)에 넣지 않는다 (스펙 D8). 모델에 종속되는 핀 데이터는 Phase 3b에서 ES 사용.</summary>
public static class ThreadStore
{
    /// <summary>[CORE] 문서 키에 해당하는 스레드를 반환한다 (없으면 null).</summary>
    public static ThreadRecord? Get(string documentKey)
    {
        var all = Load();
        return all.TryGetValue(documentKey, out var rec) ? rec : null;
    }

    /// <summary>[CORE] 스레드를 저장한다 (세션 ID·갱신 시각).</summary>
    public static void Save(string documentKey, string sessionId, string documentTitle)
    {
        var all = Load();
        all[documentKey] = new ThreadRecord
        {
            SessionId = sessionId,
            DocumentTitle = documentTitle,
            UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        };
        Persist(all);
    }

    public static void Remove(string documentKey)
    {
        var all = Load();
        if (all.Remove(documentKey)) Persist(all);
    }

    private static Dictionary<string, ThreadRecord> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, ThreadRecord>>(File.ReadAllText(FilePath))
                       ?? [];
        }
        catch { /* 파손 시 새로 시작 */ }
        return [];
    }

    private static void Persist(Dictionary<string, ThreadRecord> all)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all, Indented));
        }
        catch { /* 저장 실패는 대화를 막지 않는다 */ }
    }

    /// <summary>저장 파일 경로. 기본은 %APPDATA%\BimOn\threads.json — 테스트에서 임시 경로로 대체한다.</summary>
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BimOn", "threads.json");

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

public sealed class ThreadRecord
{
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = "";
    [JsonPropertyName("documentTitle")] public string DocumentTitle { get; set; } = "";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}
