// ============================================================
// [파일 역할] AutoCAD 애드인 진입점 — 명령 등록(BIMONPANEL) + 종료 정리
// [핵심 메서드] ShowPanel — 팔레트 표시 명령 / Terminate — 엔진 프로세스 정리
// [연결 문서] docs/USAGE.md #AutoCAD, BIMON_PANEL_SPEC.md §6 Phase 5
// [최종 동기화] 2026-08-03
// ============================================================

using Autodesk.AutoCAD.Runtime;
using BimOnPanel.AutoCAD;

[assembly: ExtensionApplication(typeof(AcadApp))]
[assembly: CommandClass(typeof(AcadApp))]

namespace BimOnPanel.AutoCAD;

public sealed class AcadApp : IExtensionApplication
{
    /// <summary>[CORE] BIMONPANEL 명령 — AI 패널을 연다 (도면 수정 없음, 세션 컨텍스트 불필요).</summary>
    [CommandMethod("BIMONPANEL", CommandFlags.Modal)]
    public void ShowPanel() => PalettePanel.Show();

    public void Initialize()
    {
        // 무거운 초기화는 하지 않는다 — 팔레트/WebView2는 첫 명령 실행 시 생성된다.
    }

    public void Terminate() => PalettePanel.Shutdown();
}
