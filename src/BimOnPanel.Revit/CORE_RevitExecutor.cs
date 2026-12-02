// ============================================================
// [파일 역할] 모델 접근 단일 관문 — 모드리스(WebView2/브리지)에서 Revit API를 쓰는 유일한 경로
// [핵심 메서드] RunAsync — ExternalEvent로 메인 스레드에 작업 위임 후 결과를 Task로 반환
// [연결 문서] docs/FLOW.md #시나리오-4, BIMON_PANEL_SPEC.md §5.4(스레딩)·F4
// [최종 동기화] 2026-08-02
// ============================================================

using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace BimOnPanel.Revit;

/// <summary>스펙 §5.4: 모델 접근·수정은 전부 이 관문을 지난다. Raise()는 어느 스레드에서든 안전하고,
/// 실제 작업은 Revit이 유휴 상태일 때 메인 스레드에서 실행된다.</summary>
public sealed class RevitExecutor : IExternalEventHandler
{
    public static RevitExecutor Instance { get; } = new();

    /// <summary>[CORE] 작업을 메인 스레드에서 실행하고 결과를 기다린다 (모드리스 UI에서 await 가능).</summary>
    public Task<T> RunAsync<T>(Func<UIApplication, T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(app =>
        {
            try { tcs.TrySetResult(work(app)); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        _event?.Raise();
        return tcs.Task;
    }

    public Task RunAsync(Action<UIApplication> work) =>
        RunAsync<object?>(app => { work(app); return null; });

    /// <summary>OnStartup에서 1회 호출 — ExternalEvent는 반드시 메인 스레드에서 생성해야 한다.</summary>
    public void Initialize() => _event ??= ExternalEvent.Create(this);

    public void Execute(UIApplication app)
    {
        while (_queue.TryDequeue(out var work))
        {
            try { work(app); }
            catch { /* 개별 작업 예외는 각 TCS로 전달됨 — 루프는 계속 */ }
        }
    }

    public string GetName() => "BimOn Panel Executor";

    private readonly ConcurrentQueue<Action<UIApplication>> _queue = new();
    private ExternalEvent? _event;
}
