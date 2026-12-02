// ============================================================
// [파일 역할] BimOnMCP 1.1 작업 응답 해석 — 접수/실행/검증 결과 구별
// [핵심 메서드] Read — MCP text content의 작업 봉투를 찾는다
// [연결 문서] docs/FLOW.md #MCP-업데이트-연동
// [최종 동기화] 2026-11-08
// ============================================================
using System.Text.Json;

namespace BimOnPanel.Shell;

public sealed record JobResult(string JobId, string Status, string Verification, bool CancelRequested);

public static class JobResultReader
{
    /// <summary>[CORE] 임의 도구 JSON을 작업으로 오인하지 않도록 protocol=1을 확인한다.</summary>
    public static JobResult? Read(string content)
    {
        try { using var doc = JsonDocument.Parse(content); return ReadElement(doc.RootElement, 0); }
        catch (JsonException) { return null; }
    }

    private static JobResult? ReadElement(JsonElement e, int depth)
    {
        if (depth > 5) return null;
        if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray())
                if (ReadElement(item, depth + 1) is { } found) return found;
            return null;
        }
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("bimonJobProtocol", out var p) && p.ValueKind == JsonValueKind.Number &&
            p.TryGetInt32(out int version) && version == 1 &&
            e.TryGetProperty("job", out var job) && job.ValueKind == JsonValueKind.Object)
        {
            string? Str(string key) => job.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? id = Str("JobId"), state = Str("Status");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(state)) return null;
            return new(id, state, Str("Verification") ?? "not_checked",
                job.TryGetProperty("CancelRequested", out var c) && c.ValueKind == JsonValueKind.True);
        }
        if (e.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
        {
            try { using var nested = JsonDocument.Parse(text.GetString()!); return ReadElement(nested.RootElement, depth + 1); }
            catch (JsonException) { return null; }
        }
        return null;
    }
}
