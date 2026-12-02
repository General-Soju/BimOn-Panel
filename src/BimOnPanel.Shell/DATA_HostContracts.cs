// ============================================================
// [파일 역할] 호스트(Revit/AutoCAD/…) 의존부를 감추는 계약 — 이식 시 이 2개만 구현하면 된다
// [핵심 메서드] IHostAdapter(모델 접근) / IPanelUi(웹뷰·UI 스레드·클립보드)
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §6 Phase 4
// [최종 동기화] 2026-08-03
// ============================================================

using BimOnPanel.Contracts;

namespace BimOnPanel.Shell;

/// <summary>호스트의 모델·문서에 접근하는 창구. **구현체가 내부에서 메인 스레드로 마샬링할 책임을 진다**
/// (Revit: ExternalEvent / AutoCAD: DocumentManager 명령 컨텍스트). 셸은 스레딩을 신경 쓰지 않는다.</summary>
public interface IHostAdapter
{
    /// <summary>호스트 이름 — UI 문구·로그용 ("Revit", "AutoCAD").</summary>
    string HostName { get; }

    /// <summary>스레드 저장용 문서 키(경로 등)와 표시 제목. 문서가 없으면 빈 문자열.</summary>
    Task<(string Key, string Title)> GetDocumentKeyAsync();

    /// <summary>선택 칩용 요약 — (선택 개수, "카테고리 N, …").</summary>
    Task<(int Count, string Summary)> GetSelectionSummaryAsync();

    /// <summary>질문에 첨부할 컨텍스트 패키지 (스펙 §5.3).</summary>
    Task<ContextPackage> CollectContextAsync(ContextLimits limits);

    /// <summary>현재 화면(보이는 영역) 캡처 → PNG 파일 경로.</summary>
    Task<string> CaptureViewAsync(int pixelSize);
}

/// <summary>컨텍스트 수집 상한 — 크레딧 다이어트 (스펙 §5.3).</summary>
public sealed record ContextLimits(int MaxElements, int MaxParamsPerElement, bool IncludeWarnings);

/// <summary>패널 UI 쪽 서비스. 구현체가 UI 스레드 마샬링을 책임진다.</summary>
public interface IPanelUi
{
    /// <summary>웹뷰로 JSON 메시지 전송 (어느 스레드에서 호출해도 안전해야 한다).</summary>
    void PostJson(string json);

    /// <summary>클립보드 복사 (데스크톱 핸드오프 명령).</summary>
    void SetClipboardText(string text);
}
