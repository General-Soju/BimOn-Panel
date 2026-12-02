// ============================================================
// [파일 역할] 호스트별 MCP 설정 검증·경로 치환·설치 브리지 버전 진단
// [핵심 메서드] Prepare — 다른 호스트 폴백 차단 및 런타임 설정 생성
// [연결 문서] docs/FLOW.md #MCP-업데이트-연동
// [최종 동기화] 2026-11-08
// ============================================================
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BimOnPanel.Shell;

public sealed record McpConfiguration(string ConfigPath, string BridgePath, string Version);

public static class McpConfigurationResolver
{
    /// <summary>[CORE] 선택한 서버만 출력하며 원본 설정은 수정하지 않는다.</summary>
    public static McpConfiguration Prepare(string source, string host, string outputDirectory)
    {
        if (host is not ("Revit" or "AutoCAD")) throw new InvalidOperationException("지원하지 않는 MCP 호스트입니다.");
        var root = JsonNode.Parse(File.ReadAllText(source)) as JsonObject;
        string name = "BimOn-" + host;
        var server = root?["mcpServers"]?[name]?.DeepClone() as JsonObject
            ?? throw new InvalidOperationException($"{host} MCP 설정에 {name} 서버가 없습니다.");
        string command = Environment.ExpandEnvironmentVariables(server["command"]?.GetValue<string>() ?? "");
        if (!Path.IsPathFullyQualified(command) || !File.Exists(command))
            throw new FileNotFoundException("BimOnMCP 브리지를 찾지 못했습니다. BimOnMCP 설치 또는 McpConfigPath를 확인하세요.");
        var args = server["args"]?.AsArray().Select(a => a?.GetValue<string>()).ToArray() ?? [];
        int target = Array.IndexOf(args, "--target");
        if (target < 0 || target + 1 >= args.Length || args[target + 1] != host.ToLowerInvariant())
            throw new InvalidOperationException($"MCP --target이 {host}와 일치하지 않습니다.");
        server["command"] = command;
        Directory.CreateDirectory(outputDirectory);
        string path = Path.Combine(outputDirectory, $"mcp.{host.ToLowerInvariant()}.{Environment.ProcessId}.json");
        string json = new JsonObject { ["mcpServers"] = new JsonObject { [name] = server } }.ToJsonString();
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, json); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        string version = FileVersionInfo.GetVersionInfo(command).ProductVersion ?? "확인 불가";
        return new(path, command, version);
    }
}
