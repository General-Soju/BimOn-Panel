// ============================================================
// [파일 역할] 셸 → 엔진으로 첨부되는 컨텍스트 패키지 스키마 (BIMON_PANEL_SPEC.md §5.3)
// [핵심 메서드] (DTO 전용 — 로직 없음)
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록
// [최종 동기화] 2026-08-02
// ============================================================

using System.Text.Json.Serialization;

namespace BimOnPanel.Contracts;

/// <summary>메시지 전송 시 함께 보내는 Revit 컨텍스트. 파라미터는 핵심 항목만 필터(크레딧 다이어트).</summary>
public sealed class ContextPackage
{
    [JsonPropertyName("type")] public string Type { get; set; } = "bimon_context";
    [JsonPropertyName("document")] public DocumentContext? Document { get; set; }
    [JsonPropertyName("selection")] public List<SelectedElement> Selection { get; set; } = [];
    [JsonPropertyName("pin")] public PinContext? Pin { get; set; }
    [JsonPropertyName("warnings")] public List<WarningContext> Warnings { get; set; } = [];
    [JsonPropertyName("screenshot")] public ScreenshotContext? Screenshot { get; set; }
}

public sealed class DocumentContext
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    /// <summary>호스트 프로그램 — "Revit 2025" / "AutoCAD 2025". 모델이 어느 프로그램인지 착각하지 않게 한다.</summary>
    [JsonPropertyName("host")] public string Host { get; set; } = "";
    [JsonPropertyName("revitVersion")] public string RevitVersion { get; set; } = "";
    [JsonPropertyName("activeView")] public ActiveViewContext? ActiveView { get; set; }
}

public sealed class ActiveViewContext
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("viewType")] public string ViewType { get; set; } = "";
}

public sealed class SelectedElement
{
    [JsonPropertyName("elementId")] public long ElementId { get; set; }
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("typeName")] public string TypeName { get; set; } = "";
    /// <summary>표시 단위 문자열 값. 배관 지름은 RBS_PIPE_OUTER_DIAMETER 기준(스펙 §5.3 주의).</summary>
    [JsonPropertyName("params")] public Dictionary<string, string> Params { get; set; } = [];
    [JsonPropertyName("bbox")] public BoundingBoxContext? Bbox { get; set; }
}

public sealed class BoundingBoxContext
{
    [JsonPropertyName("min")] public double[] Min { get; set; } = [];
    [JsonPropertyName("max")] public double[] Max { get; set; } = [];
}

public sealed class PinContext
{
    [JsonPropertyName("threadId")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("location")] public double[] Location { get; set; } = [];
    [JsonPropertyName("hostElementId")] public long? HostElementId { get; set; }
}

public sealed class WarningContext
{
    [JsonPropertyName("severity")] public string Severity { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("elementIds")] public List<long> ElementIds { get; set; } = [];
}

public sealed class ScreenshotContext
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("included")] public bool Included { get; set; }
}
