// ============================================================
// [파일 역할] 활성 뷰 화면 영역을 PNG로 캡처 — 펜 주석 질문(F2 확장)의 입력 소스
// [핵심 메서드] Capture — ImageExportOptions로 보이는 영역만 내보내고 실제 생성 파일 경로 반환
// [연결 문서] docs/FLOW.md #시나리오-5, BIMON_PANEL_SPEC.md F2 · docs/ROADMAP.md 캡처+주석
// [최종 동기화] 2026-08-02
// ============================================================

using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimOnPanel.Revit;

public static class ViewCapture
{
    /// <summary>[CORE] 활성 뷰의 보이는 영역을 PNG로 내보낸다. 읽기 전용이라 트랜잭션은 없지만
    /// 모델 접근이므로 반드시 ExternalEvent(메인 스레드) 안에서 호출할 것.</summary>
    public static string Capture(UIApplication app, int pixelSize)
    {
        Document doc = app.ActiveUIDocument?.Document
            ?? throw new InvalidOperationException("활성 문서가 없습니다.");

        // Revit이 파일명에 뷰 이름을 덧붙이므로 전용 폴더로 내보낸 뒤 실제 파일을 찾는다.
        string dir = Path.Combine(Path.GetTempPath(), "BimOnPanel", "capture", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        var options = new ImageExportOptions
        {
            FilePath = Path.Combine(dir, "view.png"),
            ExportRange = ExportRange.VisibleRegionOfCurrentView,
            HLRandWFViewsFileType = ImageFileType.PNG,
            ShadowViewsFileType = ImageFileType.PNG,
            ImageResolution = ImageResolution.DPI_150,
            ZoomType = ZoomFitType.FitToPage,
            PixelSize = pixelSize,
            FitDirection = FitDirectionType.Horizontal,
        };
        doc.ExportImage(options);

        FileInfo? produced = new DirectoryInfo(dir).GetFiles("*.png")
            .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        return produced?.FullName
            ?? throw new InvalidOperationException("이미지 내보내기 결과 파일을 찾지 못했습니다.");
    }

    /// <summary>오래된 캡처 임시 폴더 정리 (best-effort).</summary>
    public static void CleanupOld(TimeSpan olderThan)
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "BimOnPanel", "capture"));
            if (!root.Exists) return;
            foreach (DirectoryInfo d in root.GetDirectories())
                if (DateTime.UtcNow - d.LastWriteTimeUtc > olderThan)
                    try { d.Delete(recursive: true); } catch { /* 사용 중 파일 — 다음 기회에 */ }
        }
        catch { /* 정리 실패는 무시 */ }
    }
}
