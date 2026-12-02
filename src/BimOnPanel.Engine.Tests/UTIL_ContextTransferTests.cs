// ============================================================
// [파일 역할] 대화 입력 중복 제거 및 복원 경계 검증
// [핵심 메서드] Tests — 초기/이어감/변경/복원 입력 검증
// [연결 문서] docs/FLOW.md #대화-입력-절약
// [최종 동기화] 2026-12-01
// ============================================================
using System.Text.Json;
using BimOnPanel.Shell;
using Xunit;
namespace BimOnPanel.Engine.Tests;
public class UTIL_ContextTransferTests
{
    [Fact]
    public void ContinuedTurnOmitsOnlyPreviouslyAcceptedData()
    {
        var history = new List<AccountMessage> { new("user", new string('A', 1000)), new("assistant", "answer") };
        var snapshot = new { document = "A", parameters = new string('B', 4000) };
        var full = ContextTransfer.Build(history, "next", "Revit", snapshot, false, null);
        var next = ContextTransfer.Build(history, "next", "Revit", snapshot, true, full.Snapshot);
        using var parsed = JsonDocument.Parse(next.Input);
        Assert.False(parsed.RootElement.TryGetProperty("history", out _));
        Assert.False(parsed.RootElement.TryGetProperty("snapshot", out _));
        Assert.True(next.SnapshotReused);
        Assert.True(next.Input.Length < full.Input.Length / 10);
        var restored = ContextTransfer.Build(history, "next", "Revit", snapshot, false, full.Snapshot);
        using var recovery = JsonDocument.Parse(restored.Input);
        Assert.True(recovery.RootElement.TryGetProperty("history", out _));
        Assert.True(recovery.RootElement.TryGetProperty("snapshot", out _));
    }
    [Fact]
    public void ChangedOrClearedSelectionIsSentAgain()
    {
        var old = ContextTransfer.Build([], "first", "Revit", new { selection = new[] { 1 } }, false, null);
        var changed = ContextTransfer.Build([], "next", "Revit", new { selection = Array.Empty<int>() }, true, old.Snapshot);
        Assert.False(changed.SnapshotReused);
        Assert.Contains("snapshot", changed.Input);
        Assert.Contains("[]", changed.Input);
    }
    [Fact]
    public void RecoveryDisclosesHistoryWindowInsteadOfPretendingFullRecall()
    {
        var history = Enumerable.Range(0, 50).Select(i => new AccountMessage("user", i.ToString())).ToList();
        var request = ContextTransfer.Build(history, "next", "AutoCAD", new { }, false, null);
        using var json = JsonDocument.Parse(request.Input);
        Assert.Equal(30, json.RootElement.GetProperty("earlierHistoryOmitted").GetInt32());
        Assert.Equal(20, json.RootElement.GetProperty("history").GetArrayLength());
    }
}
