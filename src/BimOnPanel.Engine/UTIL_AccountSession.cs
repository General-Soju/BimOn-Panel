// ============================================================
// [파일 역할] CLI의 로그인 계정 확인 및 자식 프로세스 인증 환경 정리
// [핵심 메서드] CheckAsync — 공식 auth status 조회 / Configure — 계정 로그인 경로 유지
// [연결 문서] docs/FLOW.md #로그인-계정-연결
// [최종 동기화] 2026-11-08
// ============================================================
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace BimOnPanel.Engine;

public sealed record AccountStatus(bool LoggedIn, string AuthMethod, string? Email, string? Subscription)
{
    public bool IsClaudeAccount => LoggedIn && AuthMethod == "claude.ai";
}

public static class AccountSession
{
    /// <summary>[CORE] 자격증명 파일을 읽지 않고 CLI가 선택한 인증 방식을 확인한다.</summary>
    public static async Task<AccountStatus> CheckAsync(string workingDirectory, CancellationToken ct = default)
    {
        var launch = CliLocator.Resolve();
        var psi = new ProcessStartInfo(launch.FileName, launch.BuildArguments("--setting-sources \"\" auth status"))
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        Configure(psi);
        using var process = new Process { StartInfo = psi };
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var json = await output.ConfigureAwait(false);
            await error.ConfigureAwait(false); // stderr는 자격증명 노출 방지를 위해 표시하지 않는다.
            if (process.ExitCode > 1) throw new InvalidOperationException("Claude 계정 상태를 확인하지 못했습니다.");
            return Parse(json);
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>[CORE] 프로세스 한정 정리. 사용자 환경변수·로그인 파일은 변경하지 않는다.</summary>
    public static void Configure(ProcessStartInfo psi)
    {
        foreach (string key in psi.Environment.Keys.ToArray())
        {
            // 별도 로그인 프로필을 쓰는 사용자의 설정 디렉터리는 반드시 보존한다.
            if (key.Equals("CLAUDE_CONFIG_DIR", StringComparison.OrdinalIgnoreCase)) continue;
            if (key.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase) ||
                key is "USE_LOCAL_OAUTH" or "USE_STAGING_OAUTH")
                psi.Environment.Remove(key);
        }
    }

    public static AccountStatus Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new(root.TryGetProperty("loggedIn", out var b) && b.ValueKind == JsonValueKind.True,
            Str("authMethod") ?? "none", Str("email"), Str("subscriptionType"));
    }
}
