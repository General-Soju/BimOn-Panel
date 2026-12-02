// ============================================================
// [파일 역할] 이어지는 대화의 기록·문서 정보 중복 전송 제거
// [핵심 메서드] Build — 복원 요청과 이어지는 요청을 구분해 입력 구성
// [연결 문서] docs/FLOW.md #대화-입력-절약
// [최종 동기화] 2026-12-01
// ============================================================
using System.Text.Json;
using System.Text.Json.Nodes;
namespace BimOnPanel.Shell;
public sealed record ContextTransfer(string Input, string Snapshot, int FullCharacters, bool Continued, bool SnapshotReused)
{
    public static ContextTransfer Build(IReadOnlyList<AccountMessage> history, string question, string host,
        object snapshot, bool continued, string? previousSnapshot)
    {
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        string snapshotJson = JsonSerializer.Serialize(snapshot, options);
        var full = new JsonObject {
            ["history"] = JsonSerializer.SerializeToNode(history.TakeLast(20), options),
            ["question"] = question, ["host"] = host, ["snapshot"] = JsonNode.Parse(snapshotJson)
        };
        string fullInput = full.ToJsonString(options);
        bool reused = continued && snapshotJson == previousSnapshot;
        if (continued) full.Remove("history");
        else if (history.Count > 20) full["earlierHistoryOmitted"] = history.Count - 20;
        if (reused) { full.Remove("snapshot"); full["snapshotStatus"] = "unchanged_from_previous_successful_turn"; }
        return new(full.ToJsonString(options), snapshotJson, fullInput.Length, continued, reused);
    }
}
