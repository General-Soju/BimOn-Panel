// ============================================================
// [파일 역할] Revit용 IHostAdapter 구현 — 셸의 모든 모델 접근을 ExternalEvent로 마샬링해 처리
// [핵심 메서드] CollectContextAsync / CaptureViewAsync / GetSelectionSummaryAsync (전부 메인 스레드 위임)
// [연결 문서] docs/FLOW.md #시나리오-4·5, BIMON_PANEL_SPEC.md §5.4·§6 Phase 4
// [최종 동기화] 2026-08-03
// ============================================================

using BimOnPanel.Contracts;
using BimOnPanel.Shell;

namespace BimOnPanel.Revit;

/// <summary>셸(호스트 무관)과 Revit API 사이의 유일한 접점. 이식 시 이 파일에 대응하는
/// 호스트별 구현만 새로 쓰면 된다 (AutoCAD: DocumentLock + 명령 컨텍스트).</summary>
public sealed class RevitAdapter : IHostAdapter
{
    public string HostName => "Revit";

    public Task<(string Key, string Title)> GetDocumentKeyAsync() =>
        RevitExecutor.Instance.RunAsync(ContextCollector.GetDocumentKey);

    public Task<(int Count, string Summary)> GetSelectionSummaryAsync() =>
        RevitExecutor.Instance.RunAsync(ContextCollector.SummarizeSelection);

    public Task<ContextPackage> CollectContextAsync(ContextLimits limits) =>
        RevitExecutor.Instance.RunAsync(app => ContextCollector.Collect(
            app, limits.MaxElements, limits.MaxParamsPerElement, limits.IncludeWarnings));

    public Task<string> CaptureViewAsync(int pixelSize)
    {
        ViewCapture.CleanupOld(TimeSpan.FromHours(6));
        return RevitExecutor.Instance.RunAsync(app => ViewCapture.Capture(app, pixelSize));
    }
}
