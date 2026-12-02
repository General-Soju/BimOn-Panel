// ============================================================
// [파일 역할] 리본 버튼 아이콘 런타임 생성 — 파란 라운드 배경 + 말풍선 + AI 스파크 (에셋 파일 불필요)
// [핵심 메서드] Create — 지정 크기(16/32px)의 BitmapSource 렌더
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md D4(자체 브랜딩)
// [최종 동기화] 2026-08-02
// ============================================================

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BimOnPanel.Revit;

public static class RibbonIcon
{
    /// <summary>[CORE] size×size 아이콘을 렌더한다 (Revit 메인 스레드=STA에서 호출).</summary>
    public static BitmapSource Create(int size)
    {
        double s = size;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            // 배경: 라운드 사각 + 세로 그라데이션 (BimOn 블루)
            var bg = new LinearGradientBrush(
                Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x1D, 0x4E, 0xD8),
                new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, s, s), s * 0.22, s * 0.22);

            // 말풍선: 흰색 라운드 사각 + 왼쪽 아래 꼬리
            var bubbleRect = new Rect(s * 0.16, s * 0.20, s * 0.68, s * 0.44);
            dc.DrawRoundedRectangle(Brushes.White, null, bubbleRect, s * 0.10, s * 0.10);
            var tail = new StreamGeometry();
            using (StreamGeometryContext g = tail.Open())
            {
                g.BeginFigure(new Point(s * 0.28, s * 0.60), isFilled: true, isClosed: true);
                g.LineTo(new Point(s * 0.28, s * 0.80), true, false);
                g.LineTo(new Point(s * 0.46, s * 0.62), true, false);
            }
            tail.Freeze();
            dc.DrawGeometry(Brushes.White, null, tail);

            // AI 스파크: 말풍선 중앙의 4포인트 별
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)), null,
                CreateSpark(new Point(s * 0.50, s * 0.42), s * 0.15));
        }

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static Geometry CreateSpark(Point c, double r)
    {
        double inner = r * 0.32;
        var geo = new StreamGeometry();
        using (StreamGeometryContext g = geo.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), isFilled: true, isClosed: true);
            g.LineTo(new Point(c.X + inner, c.Y - inner), true, false);
            g.LineTo(new Point(c.X + r, c.Y), true, false);
            g.LineTo(new Point(c.X + inner, c.Y + inner), true, false);
            g.LineTo(new Point(c.X, c.Y + r), true, false);
            g.LineTo(new Point(c.X - inner, c.Y + inner), true, false);
            g.LineTo(new Point(c.X - r, c.Y), true, false);
            g.LineTo(new Point(c.X - inner, c.Y - inner), true, false);
        }
        geo.Freeze();
        return geo;
    }
}
