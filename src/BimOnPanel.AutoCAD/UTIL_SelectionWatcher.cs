// ============================================================
// [파일 역할] AutoCAD 선택 변경 감시 — 선택 칩 갱신 트리거 (Revit의 UIApplication.SelectionChanged 대응)
// [핵심 메서드] Start — 현재/이후 문서의 ImpliedSelectionChanged 구독
// [연결 문서] docs/FLOW.md #시나리오-7, BIMON_PANEL_SPEC.md F2
// [최종 동기화] 2026-08-03
// ============================================================

using Autodesk.AutoCAD.ApplicationServices;
using AcadApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace BimOnPanel.AutoCAD;

/// <summary>pickfirst 선택이 바뀔 때마다 콜백한다. 문서를 바꿔도 계속 동작하도록
/// DocumentActivated에서 새 문서에 다시 구독한다.</summary>
public static class SelectionWatcher
{
    /// <summary>[CORE] 감시를 시작한다 (중복 호출 안전).</summary>
    public static void Start(Action onSelectionChanged)
    {
        _callback = onSelectionChanged;
        if (_started) return;
        _started = true;

        DocumentCollection docs = AcadApplication.DocumentManager;
        docs.DocumentActivated += (_, e) => Subscribe(e.Document);
        docs.DocumentToBeDestroyed += (_, e) => Unsubscribe(e.Document);
        Subscribe(docs.MdiActiveDocument);
    }

    private static void Subscribe(Document? doc)
    {
        if (doc is null || !_subscribed.Add(doc)) return;
        doc.ImpliedSelectionChanged += OnImpliedSelectionChanged;
    }

    private static void Unsubscribe(Document? doc)
    {
        if (doc is null || !_subscribed.Remove(doc)) return;
        try { doc.ImpliedSelectionChanged -= OnImpliedSelectionChanged; } catch { /* 종료 중 */ }
    }

    private static void OnImpliedSelectionChanged(object? sender, EventArgs e)
    {
        try { _callback?.Invoke(); } catch { /* 칩 갱신 실패는 무시 */ }
    }

    private static readonly HashSet<Document> _subscribed = [];
    private static Action? _callback;
    private static bool _started;
}
