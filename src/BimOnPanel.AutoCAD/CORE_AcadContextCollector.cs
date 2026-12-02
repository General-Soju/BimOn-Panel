// ============================================================
// [파일 역할] AutoCAD 도면·선택 → 컨텍스트 패키지(§5.3) 변환 및 선택 요약
// [핵심 메서드] Collect — 도면/공간/선택 엔티티를 상한 적용해 수집 / SummarizeSelection — 칩용 요약
// [연결 문서] docs/FLOW.md #시나리오-7, BIMON_PANEL_SPEC.md §5.3
// [최종 동기화] 2026-08-03
// ============================================================

using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using BimOnPanel.Contracts;

namespace BimOnPanel.AutoCAD;

/// <summary>모든 메서드는 <see cref="AcadExecutor"/> 안(명령 컨텍스트)에서 호출해야 한다.
/// 좌표는 도면 단위 그대로 담고 단위 의미는 INSUNITS로 병기한다 (스킬 3.5: unitless 전제).</summary>
public static class AcadContextCollector
{
    /// <summary>[CORE] 질문에 첨부할 컨텍스트를 수집한다 (선택 없으면 도면/공간 정보만).</summary>
    public static ContextPackage Collect(Document doc, int maxElements, int maxParams, bool includeWarnings)
    {
        Database db = doc.Database;
        var pkg = new ContextPackage
        {
            Document = new DocumentContext
            {
                Title = DocumentTitle(doc),
                Host = "AutoCAD 2025",
                RevitVersion = "AutoCAD 2025",   // 스키마 하위호환 필드
                ActiveView = new ActiveViewContext
                {
                    Id = 0,
                    Name = LayoutName(doc),
                    ViewType = db.TileMode ? "ModelSpace" : "PaperSpace",
                },
            },
        };

        PromptSelectionResult sel = doc.Editor.SelectImplied();
        if (sel.Status != PromptStatus.OK || sel.Value is null) return pkg;

        using Transaction tr = db.TransactionManager.StartTransaction();
        int count = 0;
        foreach (SelectedObject so in sel.Value)
        {
            if (so is null || count >= maxElements) break;
            if (tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;

            pkg.Selection.Add(new SelectedElement
            {
                ElementId = ent.Handle.Value,          // 세션 밖에서도 유효한 영속 키 (스킬 3.4)
                Category = so.ObjectId.ObjectClass.DxfName,
                TypeName = ent.Layer,
                Params = CollectParams(ent, db, maxParams),
                Bbox = BoundingBox(ent),
            });
            count++;
        }
        tr.Commit();   // 읽기 전용이지만 커밋으로 정상 종료 (스킬 1.1)
        return pkg;
    }

    /// <summary>선택 칩용 요약 — (개수, "LINE 3, TEXT 1").</summary>
    public static (int Count, string Summary) SummarizeSelection(Document doc)
    {
        PromptSelectionResult sel = doc.Editor.SelectImplied();
        if (sel.Status != PromptStatus.OK || sel.Value is null) return (0, "");

        var byType = new Dictionary<string, int>();
        foreach (SelectedObject so in sel.Value)
        {
            if (so is null) continue;
            string name = so.ObjectId.ObjectClass.DxfName;
            byType[name] = byType.GetValueOrDefault(name) + 1;
        }
        string summary = string.Join(", ", byType.OrderByDescending(p => p.Value).Take(3)
            .Select(p => $"{p.Key} {p.Value}"));
        return (sel.Value.Count, summary);
    }

    /// <summary>스레드 저장용 도면 키(전체 경로)와 표시 제목.</summary>
    public static (string Key, string Title) GetDocumentKey(Document doc)
    {
        string name = doc.Name;   // 저장된 도면은 전체 경로, 미저장은 "Drawing1.dwg"
        return (string.IsNullOrWhiteSpace(name) ? "title:" + DocumentTitle(doc) : name, DocumentTitle(doc));
    }

    // ---------- private ----------

    private static Dictionary<string, string> CollectParams(Entity ent, Database db, int maxParams)
    {
        var p = new Dictionary<string, string>
        {
            ["Layer"] = ent.Layer,
            ["Linetype"] = ent.Linetype,
            ["Color"] = ent.Color.ToString(),
            ["INSUNITS"] = db.Insunits.ToString(),   // 단위 의미는 여기서만 드러난다 (스킬 3.5)
        };

        // 타입별 핵심 값만 (크레딧 다이어트 — 스펙 §5.3)
        switch (ent)
        {
            case Line line:
                p["Length"] = line.Length.ToString("F3");
                p["StartPoint"] = Fmt(line.StartPoint);
                p["EndPoint"] = Fmt(line.EndPoint);
                break;
            case Circle circle:
                p["Radius"] = circle.Radius.ToString("F3");
                p["Center"] = Fmt(circle.Center);
                break;
            case Polyline pl:
                p["Length"] = pl.Length.ToString("F3");
                p["Vertices"] = pl.NumberOfVertices.ToString();
                p["Closed"] = pl.Closed.ToString();
                break;
            case DBText text:
                p["TextString"] = text.TextString;
                p["Height"] = text.Height.ToString("F3");
                break;
            case MText mtext:
                p["TextString"] = mtext.Contents;
                break;
            case BlockReference block:
                p["BlockName"] = block.Name;
                p["Position"] = Fmt(block.Position);
                p["Rotation"] = block.Rotation.ToString("F4");
                break;
        }

        return p.Count <= maxParams
            ? p
            : p.Take(maxParams).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    private static BoundingBoxContext? BoundingBox(Entity ent)
    {
        try
        {
            Extents3d? ext = ent.Bounds;
            if (ext is null) return null;
            return new BoundingBoxContext
            {
                Min = [ext.Value.MinPoint.X, ext.Value.MinPoint.Y, ext.Value.MinPoint.Z],
                Max = [ext.Value.MaxPoint.X, ext.Value.MaxPoint.Y, ext.Value.MaxPoint.Z],
            };
        }
        catch { return null; }   // 일부 엔티티는 Bounds 접근 시 예외
    }

    private static string Fmt(Autodesk.AutoCAD.Geometry.Point3d p) =>
        $"({p.X:F3}, {p.Y:F3}, {p.Z:F3})";

    private static string DocumentTitle(Document doc)
    {
        string name = doc.Name;
        return string.IsNullOrWhiteSpace(name) ? "Drawing" : Path.GetFileNameWithoutExtension(name);
    }

    private static string LayoutName(Document doc)
    {
        try
        {
            using Transaction tr = doc.Database.TransactionManager.StartTransaction();
            var layout = (Layout)tr.GetObject(
                ((BlockTableRecord)tr.GetObject(doc.Database.CurrentSpaceId, OpenMode.ForRead)).LayoutId,
                OpenMode.ForRead);
            string name = layout.LayoutName;
            tr.Commit();
            return name;
        }
        catch { return doc.Database.TileMode ? "Model" : "Layout"; }
    }
}
