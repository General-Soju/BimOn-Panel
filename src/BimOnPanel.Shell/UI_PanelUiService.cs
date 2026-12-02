// ============================================================
// [파일 역할] 호스트 공용 IPanelUi 구현 — 마샬링 위임자를 주입받아 웹뷰 전송·클립보드 처리
// [핵심 메서드] PostJson — 주입된 marshal로 UI 스레드에 넘긴 뒤 웹뷰로 전송
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §5.5
// [최종 동기화] 2026-08-03
// ============================================================

namespace BimOnPanel.Shell;

/// <summary>WPF·WinForms 어느 쪽이든 "UI 스레드로 넘기는 방법"만 위임받으면 동작한다
/// (Shell은 UI 프레임워크를 참조하지 않는다 — 사이드카 호스트에서도 재사용 가능).</summary>
public sealed class PanelUiService : IPanelUi
{
    /// <summary>[CORE] 어느 스레드에서 호출해도 안전하게 웹뷰로 JSON을 보낸다.</summary>
    public void PostJson(string json) =>
        _marshal(() =>
        {
            try { _postToWeb(json); } catch { /* 패널 닫힘 등 — 무시 */ }
        });

    public void SetClipboardText(string text) =>
        _marshal(() =>
        {
            try { _setClipboard(text); } catch { /* 클립보드 점유 등 — 무시 */ }
        });

    /// <param name="marshal">UI 스레드로 작업을 넘기는 방법 (WPF: Dispatcher.BeginInvoke).</param>
    /// <param name="postToWeb">WebView2로 JSON 전송 (UI 스레드에서 호출됨).</param>
    /// <param name="setClipboard">클립보드 복사 (UI 스레드에서 호출됨).</param>
    public PanelUiService(Action<Action> marshal, Action<string> postToWeb, Action<string> setClipboard)
    {
        _marshal = marshal;
        _postToWeb = postToWeb;
        _setClipboard = setClipboard;
    }

    private readonly Action<Action> _marshal;
    private readonly Action<string> _postToWeb;
    private readonly Action<string> _setClipboard;
}
