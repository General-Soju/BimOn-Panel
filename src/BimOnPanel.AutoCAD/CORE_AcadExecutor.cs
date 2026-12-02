// ============================================================
// [파일 역할] 모드리스(패널) → AutoCAD 메인 스레드 위임 — Revit ExternalEvent에 대응하는 관문
// [핵심 메서드] RunAsync — 읽기 전용(UI=메인 스레드 직행) / RunInCommandContextAsync — 쓰기용(향후)
// [연결 문서] docs/FLOW.md #시나리오-7, 스킬 autocad-net-api-development Part 1.2·1.3
// [최종 동기화] 2026-08-03
// ============================================================

using System.Windows.Threading;
using Autodesk.AutoCAD.ApplicationServices;
using AcadApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace BimOnPanel.AutoCAD;

/// <summary>AcDb는 단일 스레드다(스킬 1.3). 패널 콜백·엔진 IO 스레드에서 도면에 접근하려면 이 관문을 거친다.
/// **읽기는 명령 컨텍스트에 들어가지 않는다** — `ExecuteInCommandContextAsync`는 명령을 실행하는 효과가 있어
/// pickfirst(선택 세트)를 지워버리기 때문(2026-08-03 실측: 선택 칩이 항상 0으로 나오던 원인).
/// 패널은 도면을 수정하지 않으므로 DocumentLock도 불필요하다(수정은 MCP 도구가 자체 잠금으로 수행).</summary>
public static class AcadExecutor
{
    /// <summary>[CORE] 읽기 전용 도면 접근 — 메인(UI) 스레드에서 그대로 실행한다.</summary>
    public static async Task<T> RunAsync<T>(Func<Document, T> func)
    {
        if (UiDispatcher is { } d && !d.CheckAccess())
            return await d.InvokeAsync(() => RunAsync(func)).Task.Unwrap().ConfigureAwait(false);

        Document doc = AcadApplication.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("열린 도면이 없습니다.");
        return func(doc);
    }

    /// <summary>도면을 **수정**할 때 쓰는 경로 (현재 패널은 사용하지 않음).
    /// 명령 컨텍스트 + DocumentLock이 필요한 작업은 반드시 이쪽을 쓸 것 (스킬 1.2).</summary>
    public static async Task RunInCommandContextAsync(Action<Document> action)
    {
        if (UiDispatcher is { } d && !d.CheckAccess())
        {
            await d.InvokeAsync(() => RunInCommandContextAsync(action)).Task.Unwrap().ConfigureAwait(false);
            return;
        }

        DocumentCollection docs = AcadApplication.DocumentManager;
        await docs.ExecuteInCommandContextAsync(_ =>
        {
            Document doc = docs.MdiActiveDocument;
            using DocumentLock dl = doc.LockDocument();
            action(doc);
            return Task.CompletedTask;
        }, null);
    }

    /// <summary>패널 생성 시 주입 — 패널 UI 스레드(=AutoCAD 메인 스레드)의 Dispatcher.</summary>
    public static Dispatcher? UiDispatcher { get; set; }
}
