// ============================================================
// [파일 역할] 애드인 진입점 — Ribbon 버튼 생성 + DockablePane 등록 + 종료 정리
// [핵심 메서드] OnStartup — 리본/패널 등록 (메인 스레드), OnShutdown — 엔진 프로세스 정리
// [연결 문서] docs/FLOW.md #시나리오-3, BIMON_PANEL_SPEC.md §3.1·F1
// [최종 동기화] 2026-08-02
// ============================================================

using System.Reflection;
using Autodesk.Revit.UI;
using BimOnPanel.Shell;

namespace BimOnPanel.Revit;

public sealed class App : IExternalApplication
{
    /// <summary>[CORE] Revit 시작 시 리본 버튼과 DockablePane을 등록한다 (메인 스레드 전용 구간).
    /// 버튼은 애드인(Add-Ins) 탭의 기존 "BimOn" 패널(BimOn MCP 설치분)에 합류하고, 없으면 만든다.</summary>
    public Result OnStartup(UIControlledApplication application)
    {
        var settings = PanelSettings.Load();
        RibbonPanel panel = FindOrCreateBimOnPanel(application);
        var button = new PushButtonData(
            "BimOnPanel_Show", "BimOn\nPanel",
            Assembly.GetExecutingAssembly().Location,
            "BimOnPanel.Revit.ShowPanelCommand")
        {
            ToolTip = $"BimOn Panel 열기 — Revit 안의 AI 동료 (Powered by Claude)\n제작: {settings.CreatorName}",
            LargeImage = RibbonIcon.Create(32),
            Image = RibbonIcon.Create(16),
        };
        panel.AddItem(button);

        RevitExecutor.Instance.Initialize(); // ExternalEvent는 메인 스레드에서 생성해야 한다
        PaneControl = new ChatPaneControl();
        application.RegisterDockablePane(ChatPaneControl.PaneId, "BimOn Panel", PaneControl);

        // 선택 변경 → 패널 칩 갱신 (스펙 F2). 이 이벤트 안에서는 트랜잭션 금지 — 조회만 한다.
        application.SelectionChanged += (_, _) => PaneControl?.NotifySelectionChanged();
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        PaneControl?.ShutdownBridge(); // 엔진(claude) 프로세스 잔존 방지
        PaneControl = null;
        return Result.Succeeded;
    }

    /// <summary>애드인 탭에서 "BimOn" 패널을 찾고, 없으면 생성한다 (동명 충돌 시 "BimOn Panel" 폴백).</summary>
    private static RibbonPanel FindOrCreateBimOnPanel(UIControlledApplication application)
    {
        foreach (RibbonPanel p in application.GetRibbonPanels())
            if (p.Name == "BimOn") return p;
        try { return application.CreateRibbonPanel("BimOn"); }
        catch (Exception) { return application.CreateRibbonPanel("BimOn Panel"); }
    }

    internal static ChatPaneControl? PaneControl { get; private set; }
}
