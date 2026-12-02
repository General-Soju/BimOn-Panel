// ============================================================
// [파일 역할] claude CLI 실행 파일 탐지 및 Windows 실행 형태(.exe / .cmd) 래핑 결정
// [핵심 메서드] Resolve — 네이티브 exe 우선, npm .cmd는 cmd.exe /s /c로 래핑
// [연결 문서] docs/FLOW.md #예외실패-흐름, BIMON_PANEL_SPEC.md F7 (claude --version 감지)
// [최종 동기화] 2026-08-02
// ============================================================

namespace BimOnPanel.Engine;

/// <summary>확정된 실행 방법. Arguments는 BuildArguments(cliArgs)로 완성한다.</summary>
public sealed record CliLaunch(string FileName, string? WrappedCmdPath)
{
    public string BuildArguments(string cliArgs) =>
        WrappedCmdPath is null
            ? cliArgs
            : $"/d /s /c \"\"{WrappedCmdPath}\" {cliArgs}\"";
}

public static class CliLocator
{
    /// <summary>[CORE] claude 실행 경로를 탐지한다. 못 찾으면 InvalidOperationException (F7 안내로 연결).</summary>
    public static CliLaunch Resolve(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Wrap(explicitPath);

        // 1) 네이티브 설치 (irm https://claude.ai/install.ps1 | iex)
        var native = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        if (File.Exists(native)) return new CliLaunch(native, null);

        // 2) PATH에서 탐색 (npm 설치는 claude.cmd)
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string d = dir.Trim();
            var exe = Path.Combine(d, "claude.exe");
            if (File.Exists(exe)) return new CliLaunch(exe, null);
            var cmd = Path.Combine(d, "claude.cmd");
            if (File.Exists(cmd)) return new CliLaunch("cmd.exe", cmd);
        }

        throw new InvalidOperationException(
            "claude CLI를 찾을 수 없습니다. 설치: irm https://claude.ai/install.ps1 | iex (BIMON_PANEL_SPEC.md F7)");
    }

    private static CliLaunch Wrap(string path) =>
        path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
            ? new CliLaunch("cmd.exe", path)
            : new CliLaunch(path, null);
}
