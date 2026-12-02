// ============================================================
// [파일 역할] 패널 실행 설정 로드 — %APPDATA%\BimOn\panel.json (없으면 기본값) + mcp.json 경로 해석
// [핵심 메서드] Load — 설정 로드·작업 디렉터리 보장·mcp.json 탐색(개발 레포 폴백 포함)
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §5.1·F7
// [최종 동기화] 2026-12-01
// ============================================================

using System.IO;
using System.Text.Json;

namespace BimOnPanel.Shell;

/// <summary>재컴파일 없이 바꿀 수 있는 실행 설정 (스킬 Part 1.6 — 설정 외부화).</summary>
public sealed class PanelSettings
{
    /// <summary>[CORE] 설정을 로드하고 경로들을 확정한다. 실패해도 기본값으로 동작한다.</summary>
    public static PanelSettings Load()
    {
        var s = new PanelSettings();
        try
        {
            string file = Path.Combine(BimOnAppData, "panel.json");
            if (File.Exists(file))
                s = JsonSerializer.Deserialize<PanelSettings>(File.ReadAllText(file)) ?? s;
        }
        catch { /* 설정 파손 시 기본값 */ }

        Directory.CreateDirectory(s.WorkingDirectory);
        return s;
    }

    /// <summary>[CORE] 호스트별 MCP 설정 경로를 고른다 — AutoCAD 패널이 Revit 도구를 물지 않도록
    /// `mcp.autocad.json` → `mcp.json` 순으로 탐색한다 (명시 설정이 있으면 그것을 우선).</summary>
    public string? McpConfigFor(string hostName)
    {
        if (!string.IsNullOrWhiteSpace(McpConfigPath)) return McpConfigPath;
        string host = hostName.ToLowerInvariant();
        return FindConfig($"mcp.{host}.json") ?? (host == "revit" ? FindConfig("mcp.json") : null);
    }

    /// <summary>패널 Q&amp;A 기본 모델. 크레딧 다이어트를 위해 sonnet (Phase 0 관찰: opus 턴당 ~$0.34).</summary>
    public string? Model { get; set; } = "sonnet";
    public string Provider { get; set; } = "claude";
    public Dictionary<string, string> ProviderModels { get; set; } = new();
    public string? GeminiExecutable { get; set; }

    public static void SaveAI(PanelSettings settings)
    {
        string file = Path.Combine(BimOnAppData, "panel.json");
        Directory.CreateDirectory(BimOnAppData);
        var json = File.Exists(file) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject()
            : new System.Text.Json.Nodes.JsonObject();
        json["Provider"] = settings.Provider;
        json["Model"] = settings.Model;
        json["ProviderModels"] = JsonSerializer.SerializeToNode(settings.ProviderModels);
        json["GeminiExecutable"] = settings.GeminiExecutable;
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); File.Move(temp, file, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>턴 예산. 실측: --max-turns는 프로세스 런 누적 소진 — 엔진이 error_max_turns 시
    /// --resume 재기동으로 초기화하므로 사실상 "사용자 턴 1건당 최대 에이전트 턴 수"로 동작한다.</summary>
    public int MaxTurns { get; set; } = 30;

    public string PermissionMode { get; set; } = "default";

    /// <summary>null이면 %APPDATA%\BimOn\mcp.json → 개발 레포 config\mcp.json 순으로 탐색.</summary>
    public string? McpConfigPath { get; set; }

    /// <summary>리본 툴팁·패널 헤더에 표시할 제작자 이름.</summary>
    public string CreatorName { get; set; } = "Park Jung Geun (sojunbeer119@gmail.com)";

    /// <summary>권한 프롬프트 없이 자동 허용할 조회 계열 표식 (스펙 F5). 호스트 무관 —
    /// BimOn-Revit·BimOn-AutoCAD 어느 쪽이든 `__get_`/`__list_` 도구는 조용히 허용된다.</summary>
    public List<string> AutoAllowToolMarkers { get; set; } =
        ["__get_", "__list_", "__query_elements", "__dynamo_get_", "__dynamo_status", "__dynamo_search"];

    /// <summary>추가로 자동 허용할 도구 이름 접두사. "mcp__BimOn-AutoCAD__"를 넣으면 해당 호스트 전체 허용.</summary>
    public List<string> AutoAllowToolPrefixes { get; set; } = [];

    /// <summary>접두사 외에 정확한 이름으로 자동 허용할 도구 목록.</summary>
    public List<string> AutoAllowTools { get; set; } = [];

    /// <summary>모델을 변경하는 도구 — 자동 허용 대상이어도 **제안 카드**로 승격해 확인받는다 (스펙 D5·F4).</summary>
    public List<string> ModifyToolMarkers { get; set; } =
    [
        "set_element_parameter", "set_entity_property",      // Revit / AutoCAD 속성 변경
        "execute_script", "execute_saved_script",
        "dynamo_", "save_script", "delete_script", "submit_job", "cancel_job",
    ];

    /// <summary>컨텍스트 패키지 상한 (크레딧 다이어트 — 스펙 §5.3 오픈 퀘스천 기본값).</summary>
    public int MaxContextElements { get; set; } = 20;
    public int MaxParamsPerElement { get; set; } = 12;
    public bool IncludeWarnings { get; set; } = false;

    /// <summary>뷰 캡처 가로 픽셀 (스펙 F2: 크레딧 절약을 위해 기본 1280 이하).</summary>
    public int CapturePixelSize { get; set; } = 1280;

    /// <summary>대화 재개 시 화면에 복원할 최근 메시지 수 (0이면 복원 안 함).</summary>
    public int HistoryMessageCount { get; set; } = 20;

    /// <summary>도구가 모델 변경 계열인지 판정한다 (제안 카드 대상).</summary>
    public bool IsModifyTool(string toolName) =>
        toolName.EndsWith("__submit_job", StringComparison.Ordinal) ||
        toolName.EndsWith("__cancel_job", StringComparison.Ordinal) ||
        ModifyToolMarkers.Any(m => toolName.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>도구 이름이 자동 허용 대상인지 판정한다.</summary>
    public bool IsAutoAllowed(string toolName) =>
        AutoAllowTools.Contains(toolName) ||
        AutoAllowToolPrefixes.Any(p => toolName.StartsWith(p, StringComparison.Ordinal)) ||
        ((toolName.StartsWith("mcp__BimOn-Revit__", StringComparison.Ordinal) ||
          toolName.StartsWith("mcp__BimOn-AutoCAD__", StringComparison.Ordinal)) &&
         AutoAllowToolMarkers.Any(m => toolName.Contains(m, StringComparison.Ordinal)));

    /// <summary>claude 프로세스 작업 디렉터리 — 세션(--resume) 조회 범위가 여기 묶인다 (스펙 F6).</summary>
    public string WorkingDirectory { get; set; } = BimOnAppData;

    private static string BimOnAppData =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BimOn");

    /// <summary>설정 파일 탐색: 배포 위치(%APPDATA%\BimOn) → 애드인 폴더(및 그 config\) → 개발 레포 상위.
    /// NETLOAD처럼 Assembly.Location을 신뢰할 수 없는 환경을 대비해 여러 경로를 훑는다.</summary>
    private static string? FindConfig(string fileName)
    {
        string deployed = Path.Combine(BimOnAppData, fileName);
        if (File.Exists(deployed)) return deployed;

        foreach (string root in AddinDirectories())
        {
            var dir = new DirectoryInfo(root);
            while (dir is not null)
            {
                string beside = Path.Combine(dir.FullName, fileName);
                if (File.Exists(beside)) return beside;
                string inConfig = Path.Combine(dir.FullName, "config", fileName);
                if (File.Exists(inConfig)) return inConfig;
                dir = dir.Parent;
            }
        }
        return null;
    }

    /// <summary>애드인이 놓인 폴더 후보 (호스트 로딩 방식에 따라 비어 있을 수 있어 여러 개를 본다).</summary>
    private static IEnumerable<string> AddinDirectories()
    {
        string? fromAssembly = null;
        try
        {
            string loc = typeof(PanelSettings).Assembly.Location;
            if (!string.IsNullOrEmpty(loc)) fromAssembly = Path.GetDirectoryName(loc);
        }
        catch { /* 일부 로딩 방식은 Location이 비어 있다 */ }
        if (fromAssembly is not null) yield return fromAssembly;

        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir) && baseDir != fromAssembly) yield return baseDir;
    }
}
