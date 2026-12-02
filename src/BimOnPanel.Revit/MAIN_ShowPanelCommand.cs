// ============================================================
// [파일 역할] 리본 버튼 커맨드 — BimOn Panel DockablePane 표시
// [핵심 메서드] Execute — 등록된 패널을 Show (모델 접근 없음)
// [연결 문서] docs/FLOW.md #시나리오-3, BIMON_PANEL_SPEC.md F1
// [최종 동기화] 2026-08-02
// ============================================================

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimOnPanel.Revit;

[Transaction(TransactionMode.Manual)]
public sealed class ShowPanelCommand : IExternalCommand
{
    /// <summary>[CORE] 패널을 표시한다. 트랜잭션·모델 접근 없음.</summary>
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        DockablePane pane = commandData.Application.GetDockablePane(ChatPaneControl.PaneId);
        pane.Show();
        return Result.Succeeded;
    }
}
