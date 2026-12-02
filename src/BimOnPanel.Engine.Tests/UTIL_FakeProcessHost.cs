// ============================================================
// [파일 역할] 테스트용 IProcessHost 가짜 구현 — stdin 기록 캡처 + stdout/종료 이벤트 주입
// [핵심 메서드] EmitStdout — 파서 입력 주입 / WrittenLines — 세션이 보낸 NDJSON 검증
// [연결 문서] docs/ARCHITECTURE.md #구성요소-목록, BIMON_PANEL_SPEC.md §9.5 (프로세스 mock)
// [최종 동기화] 2026-12-01
// ============================================================

using BimOnPanel.Engine;

namespace BimOnPanel.Engine.Tests;

public sealed class FakeProcessHost : IProcessHost
{
    public void EmitStdout(string line) => StdoutLineReceived?.Invoke(line);
    public void EmitExit(int code) { IsRunning = false; Exited?.Invoke(code); }

    public void Start(string fileName, string arguments, string workingDirectory)
    {
        StartedFileName = fileName;
        StartedArguments = arguments;
        IsRunning = true;
    }

    public Task WriteLineAsync(string line, CancellationToken ct = default)
    {
        lock (WrittenLines) WrittenLines.Add(line);
        if (AutoInitialize && line.Contains("\"subtype\":\"initialize\""))
        {
            using var json = System.Text.Json.JsonDocument.Parse(line);
            var id = json.RootElement.GetProperty("request_id").GetString();
            EmitStdout(System.Text.Json.JsonSerializer.Serialize(new { type = "control_response",
                response = new { subtype = "success", request_id = id } }));
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(TimeSpan gracePeriod) { IsRunning = false; return Task.CompletedTask; }
    public ValueTask DisposeAsync() { IsRunning = false; return ValueTask.CompletedTask; }

    public bool AutoInitialize { get; set; } = true;
    public bool IsRunning { get; private set; }
    public string? StartedFileName { get; private set; }
    public string? StartedArguments { get; private set; }
    public List<string> WrittenLines { get; } = [];

    public event Action<string>? StdoutLineReceived;
    public event Action<string>? StderrLineReceived { add { } remove { } }
    public event Action<int>? Exited;
}
