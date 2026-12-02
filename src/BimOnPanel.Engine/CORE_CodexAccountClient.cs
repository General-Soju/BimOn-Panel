// ============================================================
// [파일 역할] 계정 기반 AI 연결 — BimOn Studio의 검증된 로컬 연결 구현 이식
// [핵심 메서드] Initialize / AvailableModels / ExecuteText — 공식 클라이언트에 인증 위임
// [연결 문서] docs/FLOW.md #AI-모델-선택, docs/ARCHITECTURE.md
// [최종 동기화] 2026-12-01
// ============================================================
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace BimOnPanel.Engine.Accounts;

public sealed class AccountConnectionException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

// This local integration delegates authentication to Codex. It never reads/copies auth.json,
// OAuth tokens or browser cookies, and never falls back to API-key billing.
public sealed partial class CodexAccountClient : IAsyncDisposable
{
    private readonly Process process;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> pending = new();
    private readonly Channel<JsonObject> events = Channel.CreateBounded<JsonObject>(1024);
    private readonly SemaphoreSlim writer = new(1);
    private readonly Task reader;
    private readonly Task stderr;
    private int nextId;
    private int stopped;
    private const bool acceptDynamicTools = false;
    public string RuntimeVersion { get; private set; } = "";

    public static string FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("TEAMOPS_CODEX_EXE");
        if (!string.IsNullOrWhiteSpace(configured)) {
            if (!Path.IsPathFullyQualified(configured) || !IsCli(configured))
                throw new AccountConnectionException("runtime_missing", "TEAMOPS_CODEX_EXE 경로를 확인해 주세요.");
            return configured;
        }
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) {
            var candidate = Path.Combine(path.Trim('"'), OperatingSystem.IsWindows() ? "codex.exe" : "codex");
            if (!Path.IsPathFullyQualified(candidate)) continue;
            if (IsCli(candidate)) return candidate;
            if (OperatingSystem.IsWindows() && File.Exists(Path.Combine(path.Trim('"'), "codex.cmd"))) {
                var vendor = Path.Combine(path.Trim('"'), "node_modules", "@openai", "codex");
                if (Directory.Exists(vendor)) {
                    var native = Directory.EnumerateFiles(vendor, "codex.exe", SearchOption.AllDirectories).FirstOrDefault(IsCli);
                    if (native != null) return native;
                }
            }
        }
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        if (Directory.Exists(root)) {
            var candidate = Directory.EnumerateFiles(root, "codex.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(IsCli);
            if (candidate != null) return candidate;
        }
        throw new AccountConnectionException("runtime_missing", "Codex 실행 파일을 찾지 못했습니다. Codex 설치 또는 TEAMOPS_CODEX_EXE 설정이 필요합니다.");
    }

    private static bool IsCli(string path)
    {
        if (!File.Exists(path)) return false;
        if (!OperatingSystem.IsWindows()) return true;
        try {
            using var stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            return pe.PEHeaders.PEHeader?.Subsystem == System.Reflection.PortableExecutable.Subsystem.WindowsCui;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException) { return false; }
    }

    public static JsonObject ProbeConfig(IEnumerable<string> mcpNames)
    {
        var config = new JsonObject {
            ["model_provider"] = "openai", ["forced_login_method"] = "chatgpt",
            ["web_search"] = "disabled", ["project_doc_max_bytes"] = 0,
            ["features.skip_host_skill_discovery"] = true,
            ["service_tier"] = "default"
        };
        foreach (var flag in new[] { "apps", "plugins", "hooks", "codex_hooks", "plugin_hooks", "shell_tool", "unified_exec",
            "apply_patch_freeform", "js_repl", "code_mode", "multi_agent", "collab", "computer_use", "browser_use",
            "in_app_browser", "image_generation", "view_image", "skill_search", "tool_search", "shell_snapshot" })
            config["features." + flag] = false;
        // RPC config overrides use dotted key paths, not TOML quoted keys. Fail closed on
        // ambiguous names instead of accidentally leaving an inherited MCP server enabled.
        foreach (var name in mcpNames) {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9_-]+$"))
                throw new AccountConnectionException("unsupported_mcp_name", "MCP 이름을 안전하게 분리할 수 없어 연결 시험을 중단했습니다.");
            config[$"mcp_servers.{name}.enabled"] = false;
            config[$"mcp_servers.{name}.required"] = false;
        }
        return config;
    }

    public CodexAccountClient(string executable, string workingDirectory)
    {
        Directory.CreateDirectory(workingDirectory);
        var start = new ProcessStartInfo(executable) {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("app-server");
        foreach (var (key, value) in ProbeConfig([])) {
            start.ArgumentList.Add("-c"); start.ArgumentList.Add(key + "=" + value!.ToJsonString());
        }
        // Authentication must be from the user's Codex account, never ambient API credentials.
        start.Environment.Remove("OPENAI_API_KEY"); start.Environment.Remove("CODEX_API_KEY");
        try { process = Process.Start(start) ?? throw new AccountConnectionException("runtime_start", "Codex를 시작하지 못했습니다."); }
        catch (System.ComponentModel.Win32Exception) { throw new AccountConnectionException("runtime_start", "Codex 실행 파일을 시작하지 못했습니다. 설치 경로를 확인해 주세요."); }
        reader = ReadLoop();
        stderr = DrainStderr(); // Runtime diagnostics can contain account information; never persist verbatim.
    }

    private async Task DrainStderr() { try { while (await process.StandardError.ReadLineAsync() != null) { } } catch (IOException) { } }

    private async Task ReadLoop()
    {
        try {
            while (await process.StandardOutput.ReadLineAsync() is string line) {
                var message = JsonNode.Parse(line)?.AsObject() ?? throw new InvalidDataException();
                if (message["method"] != null && message["id"] != null) {
                    if (acceptDynamicTools && message["method"]!.ToString() == "item/tool/call") {
                        if (!events.Writer.TryWrite(message)) throw new InvalidDataException("Tool event overflow.");
                        continue;
                    }
                    // This first probe has no tools, approvals or credential-refresh callbacks.
                    await Send(new JsonObject { ["id"] = message["id"]!.DeepClone(),
                        ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Not supported by the connection probe." } }, CancellationToken.None);
                    Fail(new AccountConnectionException("unexpected_request", "연결 시험에서 허용하지 않은 도구·승인 요청이 발생했습니다."));
                    return;
                }
                if (message["id"] is JsonValue id && id.TryGetValue<int>(out var number) && pending.TryRemove(number, out var completion)) {
                    if (message["error"] != null) {
                        var error = new AccountConnectionException("rpc_error", "Codex 요청이 거부되었습니다. 오류 코드: " + message["error"]?["code"]);
                        completion.TrySetException(error);
                    }
                    else completion.TrySetResult(message["result"]?.AsObject() ?? new JsonObject());
                } else if (message["method"] != null && !events.Writer.TryWrite(message)) {
                    throw new AccountConnectionException("event_overflow", "실행 이벤트가 너무 많아 시험을 중단했습니다.");
                }
            }
            Fail(new AccountConnectionException("runtime_closed", "Codex 연결이 종료되었습니다. 상태를 다시 확인해 주세요."));
        } catch (Exception) when (Volatile.Read(ref stopped) != 0) { }
        catch (Exception ex) { Fail(ex is AccountConnectionException ? ex : new AccountConnectionException("protocol_error", "Codex 응답을 해석하지 못했습니다.")); }
    }

    private void Fail(Exception error)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        foreach (var pair in pending) if (pending.TryRemove(pair.Key, out var tcs)) tcs.TrySetException(error);
        events.Writer.TryComplete(error);
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
    }

    private async Task Send(JsonObject message, CancellationToken ct)
    {
        await writer.WaitAsync(ct);
        try { await process.StandardInput.WriteLineAsync(message.ToJsonString().AsMemory(), ct); await process.StandardInput.FlushAsync(ct); }
        finally { writer.Release(); }
    }

    public async Task<JsonObject> Call(string method, JsonObject? parameters, CancellationToken ct = default)
    {
        if (Volatile.Read(ref stopped) != 0) throw new AccountConnectionException("runtime_closed", "Codex 연결이 종료되었습니다.");
        var id = Interlocked.Increment(ref nextId);
        var completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(35));
        try {
            await Send(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters }, deadline.Token);
            return await completion.Task.WaitAsync(deadline.Token);
        } catch (OperationCanceledException) {
            var error = new AccountConnectionException("cancelled_or_timeout", "요청이 취소되었거나 응답 시간이 초과되었습니다. 자동으로 재실행하지 않습니다.");
            Fail(error); throw error;
        } finally { pending.TryRemove(id, out _); }
    }

    public async Task Initialize(CancellationToken ct = default, bool experimental = false)
    {
        var result = await Call("initialize", new JsonObject { ["clientInfo"] = new JsonObject {
            ["name"] = "bimon_panel", ["title"] = "BimOn Panel", ["version"] = "0.3.0" },
            ["capabilities"] = new JsonObject { ["experimentalApi"] = experimental } }, ct);
        RuntimeVersion = result["userAgent"]?.ToString() ?? "unknown";
        await Send(new JsonObject { ["method"] = "initialized" }, ct);
    }

    public async Task<JsonObject> Account(CancellationToken ct = default)
    {
        var result = await Call("account/read", new JsonObject { ["refreshToken"] = false }, ct);
        var type = result["account"]?["type"]?.ToString();
        return new JsonObject { ["connected"] = type == "chatgpt", ["authType"] = type ?? "none",
            ["provider"] = "codex_account", ["runtimeVersion"] = RuntimeVersion };
    }

    public async ValueTask DisposeAsync()
    {
        Fail(new AccountConnectionException("disposed", "연결을 닫았습니다."));
        await Task.WhenAll(reader, stderr);
        await process.WaitForExitAsync(); process.Dispose(); writer.Dispose();
    }
}
