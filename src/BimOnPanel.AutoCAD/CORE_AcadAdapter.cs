// ============================================================
// [파일 역할] AutoCAD용 IHostAdapter 구현 — 셸의 모든 도면 접근을 명령 컨텍스트로 마샬링
// [핵심 메서드] CollectContextAsync / GetSelectionSummaryAsync / CaptureViewAsync
// [연결 문서] docs/FLOW.md #시나리오-7, BIMON_PANEL_SPEC.md §6 Phase 5
// [최종 동기화] 2026-08-03
// ============================================================

using AcadApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using BimOnPanel.Contracts;
using BimOnPanel.Shell;

namespace BimOnPanel.AutoCAD;

/// <summary>셸(호스트 무관)과 AutoCAD API 사이의 유일한 접점 — Revit의 RevitAdapter와 같은 자리.</summary>
public sealed class AcadAdapter : IHostAdapter
{
    public string HostName => "AutoCAD";

    public Task<(string Key, string Title)> GetDocumentKeyAsync() =>
        AcadExecutor.RunAsync(AcadContextCollector.GetDocumentKey);

    public Task<(int Count, string Summary)> GetSelectionSummaryAsync() =>
        AcadExecutor.RunAsync(AcadContextCollector.SummarizeSelection);

    public Task<ContextPackage> CollectContextAsync(ContextLimits limits) =>
        AcadExecutor.RunAsync(doc => AcadContextCollector.Collect(
            doc, limits.MaxElements, limits.MaxParamsPerElement, limits.IncludeWarnings));

    /// <summary>도면 창을 캡처한다. 창 핸들 획득은 UI 스레드에서 해야 안전하다.</summary>
    public async Task<string> CaptureViewAsync(int pixelSize)
    {
        ScreenCapture.CleanupOld(TimeSpan.FromHours(6));
        IntPtr handle = await AcadExecutor.RunAsync(doc => doc.Window.Handle);
        if (handle == IntPtr.Zero) handle = AcadApplication.MainWindow.Handle;
        return ScreenCapture.Capture(handle, pixelSize);
    }
}
