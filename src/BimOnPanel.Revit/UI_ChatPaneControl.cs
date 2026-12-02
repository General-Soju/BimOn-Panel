// ============================================================
// [파일 역할] DockablePane 콘텐츠 — WebView2 호스팅(UserDataFolder 격리) + 채팅 UI 로드 + 브리지 배선
// [핵심 메서드] SetupDockablePane — 패널 등록 / InitializeWebViewAsync — WebView2 초기화(가상 호스트 매핑)
// [연결 문서] docs/FLOW.md #시나리오-3, BIMON_PANEL_SPEC.md §5.5·F1
// [최종 동기화] 2026-08-02
// ============================================================

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using BimOnPanel.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BimOnPanel.Revit;

public sealed class ChatPaneControl : UserControl, IDockablePaneProvider
{
    public static readonly DockablePaneId PaneId =
        new(new Guid("8f3a2b1c-6d4e-4a90-9c21-b5e7d0f1a2b3"));

    /// <summary>[CORE] DockablePane에 이 컨트롤을 연결한다 (Revit 메인 스레드에서 호출됨).</summary>
    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState
        {
            DockPosition = DockPosition.Tabbed,
            TabBehind = DockablePanes.BuiltInDockablePanes.ProjectBrowser,
        };
    }

    /// <summary>선택 변경 알림 (SelectionChanged 이벤트 → 브리지 → UI 칩).</summary>
    public void NotifySelectionChanged() => _bridge?.RefreshSelectionChip();

    /// <summary>Revit 종료 시 엔진(claude) 프로세스를 정리한다 (best-effort, 5초 한도).</summary>
    public void ShutdownBridge()
    {
        try { _bridge?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); }
        catch { /* 종료 경로 — 예외 무시 */ }
    }

    public ChatPaneControl()
    {
        _fallback = new TextBlock
        {
            Margin = new Thickness(12),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        var grid = new Grid();
        grid.Children.Add(_webView);
        grid.Children.Add(_fallback);
        Content = grid;
        Loaded += OnLoaded;
    }

    // ---------- private ----------

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        try { await InitializeWebViewAsync(); }
        catch (Exception ex) { ShowFallback("패널 초기화 실패: " + ex.Message); }
    }

    /// <summary>[CORE] WebView2 초기화. UserDataFolder를 %LOCALAPPDATA%로 격리하지 않으면
    /// Revit 설치 폴더에 쓰기를 시도하다 실패한다 (WebView2 + Revit 알려진 함정).</summary>
    private async Task InitializeWebViewAsync()
    {
        string dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BimOnPanel", "WebView2");
        Directory.CreateDirectory(dataDir);

        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: dataDir);
        await _webView.EnsureCoreWebView2Async(env);

        string uiDir = Path.Combine(
            Path.GetDirectoryName(GetType().Assembly.Location) ?? ".", "UI");
        if (!File.Exists(Path.Combine(uiDir, "UI_panel.html")))
        {
            ShowFallback("UI 파일이 없습니다: " + Path.Combine(uiDir, "UI_panel.html"));
            return;
        }

        var core = _webView.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(
            "bimonpanel.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);

        var ui = new PanelUiService(
            action => Dispatcher.BeginInvoke(action),
            json => core.PostWebMessageAsJson(json),
            System.Windows.Clipboard.SetText);
        _bridge = new PanelBridge(new RevitAdapter(), ui);
        core.WebMessageReceived += (_, args) =>
            _ = _bridge.HandleWebMessageAsync(args.WebMessageAsJson);

        core.Navigate("https://bimonpanel.local/UI_panel.html");
    }

    private void ShowFallback(string message)
    {
        _webView.Visibility = Visibility.Collapsed;
        _fallback.Text = message;
        _fallback.Visibility = Visibility.Visible;
    }

    private readonly WebView2 _webView = new();
    private readonly TextBlock _fallback;
    private PanelBridge? _bridge;
    private bool _initialized;
}
