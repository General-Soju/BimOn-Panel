// ============================================================
// [파일 역할] 자식 프로세스(claude) 구동·UTF8 스트림 배선·라인 단위 비동기 IO 래퍼
// [핵심 메서드] Start — UTF8(무BOM) 강제 + 라인 리더 기동 / WriteLineAsync — stdin 직렬화 기록
// [연결 문서] docs/FLOW.md #시나리오-1, BIMON_PANEL_SPEC.md §5.1 (C# 프로세스 처리 필수 사항)
// [최종 동기화] 2026-11-08
// ============================================================

using System.Diagnostics;
using System.Text;

namespace BimOnPanel.Engine;

/// <summary>프로세스 IO 추상화 — 테스트에서 mock으로 대체한다 (스펙 §9.5).</summary>
public interface IProcessHost : IAsyncDisposable
{
    event Action<string>? StdoutLineReceived;
    event Action<string>? StderrLineReceived;
    event Action<int>? Exited;
    bool IsRunning { get; }
    void Start(string fileName, string arguments, string workingDirectory);
    Task WriteLineAsync(string line, CancellationToken ct = default);
    Task StopAsync(TimeSpan gracePeriod);
}

/// <summary>실제 프로세스 호스트. 인코딩은 전부 UTF8(무BOM) — 한글 컨텍스트 깨짐 방지 (스펙 §5.1).</summary>
public sealed class ProcessHost : IProcessHost
{
    /// <summary>[CORE] 프로세스를 시작하고 stdout/stderr 라인 리더를 기동한다.</summary>
    public void Start(string fileName, string arguments, string workingDirectory)
    {
        if (_process is not null) throw new InvalidOperationException("이미 시작된 호스트입니다.");

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8NoBom,
            StandardOutputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
        };

        // 부모가 Claude Code/데스크톱 앱 세션이면 CLAUDE_CODE_SDK_HAS_OAUTH_REFRESH 등이 상속되어
        // 자식 CLI가 토큰 자체 갱신을 포기하고 401(OAuth expired)로 실패한다 (2026-08-02 실측).
        // 자식은 항상 독립 CLI로 구동한다 — 토큰 파일에는 접근하지 않는다(스펙 §9 금지 준수).
        AccountSession.Configure(psi);

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.Exited += (_, _) => Exited?.Invoke(SafeExitCode(p));
        if (!p.Start()) throw new InvalidOperationException($"프로세스 시작 실패: {fileName}");
        _process = p;

        _stdoutLoop = Task.Run(() => ReadLoopAsync(p.StandardOutput, l => StdoutLineReceived?.Invoke(l)));
        _stderrLoop = Task.Run(() => ReadLoopAsync(p.StandardError, l => StderrLineReceived?.Invoke(l)));
    }

    /// <summary>[CORE] stdin에 NDJSON 1줄 기록. 동시 호출은 세마포어로 직렬화한다.</summary>
    public async Task WriteLineAsync(string line, CancellationToken ct = default)
    {
        var p = _process ?? throw new InvalidOperationException("프로세스가 시작되지 않았습니다.");
        await _stdinLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await p.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await p.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { _stdinLock.Release(); }
    }

    public async Task StopAsync(TimeSpan gracePeriod)
    {
        var p = _process;
        if (p is null) return;
        try
        {
            try { p.StandardInput.Close(); } catch { /* 이미 닫힘 */ }
            using var cts = new CancellationTokenSource(gracePeriod);
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                // cmd.exe 래퍼 아래 node 자식까지 함께 종료해야 한다
                try { p.Kill(entireProcessTree: true); } catch { /* 이미 종료됨 */ }
            }
        }
        finally { _process = null; }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        _stdinLock.Dispose();
    }

    public bool IsRunning => _process is { HasExited: false };

    public event Action<string>? StdoutLineReceived;
    public event Action<string>? StderrLineReceived;
    public event Action<int>? Exited;

    private static async Task ReadLoopAsync(StreamReader reader, Action<string> onLine)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                if (line.Length > 0) onLine(line);
        }
        catch (Exception)
        {
            // 프로세스 종료 시 스트림이 닫히며 발생 — Exited 이벤트가 후속 처리를 담당
        }
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; } catch { return -1; }
    }

    private Process? _process;
    private Task? _stdoutLoop;
    private Task? _stderrLoop;
    private readonly SemaphoreSlim _stdinLock = new(1, 1);
}
