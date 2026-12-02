// ============================================================
// [파일 역할] AutoCAD 도면 창 화면 캡처 — 펜 주석 질문(F2 확장)의 입력 소스
// [핵심 메서드] Capture — 도면 창 DC를 BitBlt로 떠서 지정 폭으로 축소 저장
// [연결 문서] docs/FLOW.md #시나리오-7, BIMON_PANEL_SPEC.md F2
// [최종 동기화] 2026-08-03
// ============================================================

using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace BimOnPanel.AutoCAD;

/// <summary>AutoCAD에는 Revit의 ImageExportOptions(보이는 영역 내보내기)에 해당하는 API가 없어
/// 창 화면을 직접 캡처한다. UI가 포함되지만 "여기 이 부분" 지목에는 오히려 자연스럽다.</summary>
public static class ScreenCapture
{
    /// <summary>[CORE] 지정 창을 캡처해 maxWidth 이하로 축소한 PNG 경로를 반환한다.</summary>
    public static string Capture(IntPtr windowHandle, int maxWidth)
    {
        if (windowHandle == IntPtr.Zero) throw new InvalidOperationException("캡처할 창을 찾지 못했습니다.");
        if (!GetClientRect(windowHandle, out RECT rc) || rc.Right <= 0 || rc.Bottom <= 0)
            throw new InvalidOperationException("창 크기를 읽지 못했습니다.");

        int w = rc.Right, h = rc.Bottom;
        using var full = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(full))
        {
            IntPtr dest = g.GetHdc();
            IntPtr src = GetDC(windowHandle);
            try { BitBlt(dest, 0, 0, w, h, src, 0, 0, SRCCOPY); }
            finally { ReleaseDC(windowHandle, src); g.ReleaseHdc(dest); }
        }

        string dir = Path.Combine(Path.GetTempPath(), "BimOnPanel", "capture");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"acad_{Guid.NewGuid():N}.png");

        if (w <= maxWidth)
        {
            full.Save(path, ImageFormat.Png);
            return path;
        }

        int nh = (int)(h * (maxWidth / (double)w));
        using var scaled = new Bitmap(maxWidth, nh, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, 0, 0, maxWidth, nh);
        }
        scaled.Save(path, ImageFormat.Png);
        return path;
    }

    /// <summary>오래된 캡처 임시 파일 정리 (best-effort).</summary>
    public static void CleanupOld(TimeSpan olderThan)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "BimOnPanel", "capture"));
            if (!dir.Exists) return;
            foreach (FileInfo f in dir.GetFiles("acad_*.png"))
                if (DateTime.UtcNow - f.LastWriteTimeUtc > olderThan)
                    try { f.Delete(); } catch { /* 사용 중 — 다음 기회에 */ }
        }
        catch { /* 정리 실패는 무시 */ }
    }

    private const int SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(
        IntPtr hdcDest, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);
}
