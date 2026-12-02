// ============================================================
// [파일 역할] AutoCAD PaletteSet에 WebView2 채팅 UI 호스팅 (Revit DockablePane에 대응)
// [핵심 메서드] Show — 팔레트 생성/표시 / InitializeWebViewAsync — WebView2 + 브리지 배선
// [연결 문서] docs/FLOW.md #시나리오-7, BIMON_PANEL_SPEC.md §5.5
// [최종 동기화] 2026-08-03
// ============================================================

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Autodesk.AutoCAD.Windows;
using BimOnPanel.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BimOnPanel.AutoCAD;

/// <summary>PaletteSet은 WPF 요소를 AddVisual로 직접 받는다(2025 실측) — WinForms 래핑 불필요.</summary>
public static class PalettePanel
{
    /// <summary>[CORE] 팔레트를 표시한다. 최초 호출 시 WebView2를 초기화한다.</summary>
    public static void Show()
    {
        if (_paletteSet is null)
        {
            _paletteSet = new PaletteSet("BimOn Panel", "BIMONPANEL",
                new Guid("6c2f1a94-8e35-4b71-9d0c-2a7f5e4b31d8"))
            {
                Style = PaletteSetStyles.ShowPropertiesMenu
                      | PaletteSetStyles.ShowAutoHideButton
                      | PaletteSetStyles.ShowCloseButton,
                MinimumSize = new System.Drawing.Size(320, 400),
                DockEnabled = DockSides.Left | DockSides.Right,
            };

            _root = new Grid();
            _root.Children.Add(_webView);
            _root.Children.Add(_fallback);
            _paletteSet.AddVisual("Chat", _root);
        }

        _paletteSet.Visible = true;
        if (!_initialized)
        {
            _initialized = true;
            _ = InitializeAsync();
        }
    }

    /// <summary>AutoCAD 종료 시 엔진(claude) 프로세스 정리.</summary>
    public static void Shutdown()
    {
        try { _bridge?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); }
        catch { /* 종료 경로 — 무시 */ }
        _bridge = null;
    }

    // ---------- private ----------

    private static async Task InitializeAsync()
    {
        try
        {
            AcadExecutor.UiDispatcher = _webView.Dispatcher;

            // Revit 패널과 동일: 사용자 폴더로 격리하지 않으면 설치 폴더에 쓰기를 시도해 실패한다
            string dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BimOnPanel", "WebView2");
            Directory.CreateDirectory(dataDir);

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(userDataFolder: dataDir);
            await _webView.EnsureCoreWebView2Async(env);

            string uiDir = Path.Combine(
                Path.GetDirectoryName(typeof(PalettePanel).Assembly.Location) ?? ".", "UI");
            if (!File.Exists(Path.Combine(uiDir, "UI_panel.html")))
            {
                ShowFallback("UI 파일이 없습니다: " + Path.Combine(uiDir, "UI_panel.html"));
                return;
            }

            CoreWebView2 core = _webView.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(
                "bimonpanel.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);

            var ui = new PanelUiService(
                action => _webView.Dispatcher.BeginInvoke(action),
                json => core.PostWebMessageAsJson(json),
                Clipboard.SetText);
            _bridge = new PanelBridge(new AcadAdapter(), ui);
            core.WebMessageReceived += (_, args) => _ = _bridge.HandleWebMessageAsync(args.WebMessageAsJson);
            SelectionWatcher.Start(() => _bridge?.RefreshSelectionChip());

            core.Navigate("https://bimonpanel.local/UI_panel.html");
        }
        catch (Exception ex)
        {
            ShowFallback("패널 초기화 실패: " + ex.Message);
        }
    }

    private static void ShowFallback(string message)
    {
        _webView.Visibility = Visibility.Collapsed;
        _fallback.Text = message;
        _fallback.Visibility = Visibility.Visible;
    }

    private static PaletteSet? _paletteSet;
    private static Grid? _root;
    private static PanelBridge? _bridge;
    private static bool _initialized;

    private static readonly WebView2 _webView = new();
    private static readonly TextBlock _fallback = new()
    {
        Margin = new Thickness(12),
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed,
    };
}
