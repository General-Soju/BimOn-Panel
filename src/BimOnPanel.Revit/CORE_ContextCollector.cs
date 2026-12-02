// ============================================================
// [파일 역할] Revit 컨텍스트 수집 — 문서/활성 뷰/선택 요소/경고를 스펙 §5.3 패키지로 변환
// [핵심 메서드] Collect — ExternalEvent 안에서 호출되는 수집 본체 (메인 스레드 전용)
// [연결 문서] docs/FLOW.md #시나리오-4, BIMON_PANEL_SPEC.md §5.3·F2
// [최종 동기화] 2026-08-02
// ============================================================

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BimOnPanel.Contracts;

namespace BimOnPanel.Revit;

public static class ContextCollector
{
    /// <summary>[CORE] 현재 컨텍스트를 수집한다. 반드시 ExternalEvent(메인 스레드) 안에서 호출할 것.
    /// 크레딧 다이어트: 요소 수·파라미터 수를 상한으로 자른다 (스펙 §5.3).</summary>
    public static ContextPackage Collect(UIApplication app, int maxElements, int maxParamsPerElement,
        bool includeWarnings)
    {
        var pkg = new ContextPackage();
        UIDocument? uidoc = app.ActiveUIDocument;
        Document? doc = uidoc?.Document;
        if (uidoc is null || doc is null) return pkg;

        View? activeView = doc.ActiveView;
        pkg.Document = new DocumentContext
        {
            Title = doc.Title,
            Host = "Revit " + app.Application.VersionNumber,
            RevitVersion = app.Application.VersionNumber,
            ActiveView = activeView is null ? null : new ActiveViewContext
            {
                Id = activeView.Id.Value,
                Name = activeView.Name,
                ViewType = activeView.ViewType.ToString(),
            },
        };

        foreach (ElementId id in uidoc.Selection.GetElementIds().Take(maxElements))
        {
            Element? e = doc.GetElement(id);
            if (e is null || !e.IsValidObject) continue;
            pkg.Selection.Add(Describe(doc, e, maxParamsPerElement));
        }

        if (includeWarnings)
        {
            foreach (FailureMessage w in doc.GetWarnings().Take(20))
                pkg.Warnings.Add(new WarningContext
                {
                    Severity = w.GetSeverity().ToString(),
                    Description = w.GetDescriptionText(),
                    ElementIds = w.GetFailingElements().Select(i => i.Value).Take(10).ToList(),
                });
        }
        return pkg;
    }

    /// <summary>스레드 저장용 문서 키 — 저장된 문서는 경로, 미저장 문서는 제목 (스펙 F6).</summary>
    public static (string Key, string Title) GetDocumentKey(UIApplication app)
    {
        Document? doc = app.ActiveUIDocument?.Document;
        if (doc is null) return ("", "");
        string path = doc.PathName;
        return (string.IsNullOrWhiteSpace(path) ? "title:" + doc.Title : path, doc.Title);
    }

    /// <summary>선택 요약(칩용) — 카테고리별 개수. ExternalEvent 안에서 호출.</summary>
    public static (int Count, string Summary) SummarizeSelection(UIApplication app)
    {
        UIDocument? uidoc = app.ActiveUIDocument;
        Document? doc = uidoc?.Document;
        if (uidoc is null || doc is null) return (0, "");

        var byCategory = new Dictionary<string, int>();
        var ids = uidoc.Selection.GetElementIds();
        foreach (ElementId id in ids)
        {
            Element? e = doc.GetElement(id);
            if (e is null || !e.IsValidObject) continue;
            string cat = e.Category?.Name ?? "기타";
            byCategory[cat] = byCategory.GetValueOrDefault(cat) + 1;
        }
        string summary = string.Join(", ", byCategory.OrderByDescending(kv => kv.Value)
            .Take(3).Select(kv => $"{kv.Key} {kv.Value}"));
        return (ids.Count, summary);
    }

    private static SelectedElement Describe(Document doc, Element e, int maxParams)
    {
        var se = new SelectedElement
        {
            ElementId = e.Id.Value,
            Category = e.Category?.Name ?? "",
            TypeName = doc.GetElement(e.GetTypeId())?.Name ?? e.Name,
        };

        // 위치: BoundingBox는 뷰 의존·null 가능 (스킬 3.8)
        BoundingBoxXYZ? bb = e.get_BoundingBox(null);
        if (bb is not null)
            se.Bbox = new BoundingBoxContext
            {
                Min = [Round(bb.Min.X), Round(bb.Min.Y), Round(bb.Min.Z)],
                Max = [Round(bb.Max.X), Round(bb.Max.Y), Round(bb.Max.Z)],
            };

        // 파라미터: 표시 단위 문자열 우선(AsValueString), 없으면 원시값. 상한으로 잘라 크레딧 절약.
        int added = 0;
        foreach (Parameter p in e.Parameters)
        {
            if (added >= maxParams) break;
            if (p is null || !p.HasValue) continue;
            string name = p.Definition?.Name ?? "";
            if (name.Length == 0 || se.Params.ContainsKey(name)) continue;
            string? value = p.StorageType switch
            {
                StorageType.String => p.AsString(),
                StorageType.Integer => p.AsValueString() ?? p.AsInteger().ToString(),
                StorageType.Double => p.AsValueString(),
                StorageType.ElementId => doc.GetElement(p.AsElementId())?.Name,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(value)) continue;
            se.Params[name] = value!;
            added++;
        }
        return se;
    }

    private static double Round(double feet) => Math.Round(feet, 4);
}
