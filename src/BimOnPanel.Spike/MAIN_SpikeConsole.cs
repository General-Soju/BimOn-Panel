// ============================================================
// [파일 역할] Phase 0 스파이크 콘솔 — 장수명 stream-json 세션 DoD 검증 진입점 (Revit 불필요)
// [핵심 메서드] Main — 대화형 REPL / --script 자동 실행(!expect 검증 포함)
// [연결 문서] docs/USAGE.md #기본-사용법, BIMON_PANEL_SPEC.md §6 Phase 0 DoD
// [최종 동기화] 2026-12-01
// ============================================================

using System.Text;
using BimOnPanel.Contracts;
using BimOnPanel.Engine;

namespace BimOnPanel.Spike;

internal static class SpikeConsole
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try { Console.InputEncoding = Encoding.UTF8; } catch { /* 리디렉션 시 실패 가능 — 무시 */ }

        if (Array.IndexOf(args, "--account-provider") is int providerIndex && providerIndex >= 0)
        {
            string provider = args[providerIndex + 1];
            string? Read(string key) { int i = Array.IndexOf(args, key); return i >= 0 ? args[i + 1] : null; }
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await using var chat = new AccountChat(provider, Path.Combine(Path.GetTempPath(), "BimOnPanelSmoke", provider), Read("--account-cli"));
            var models = await chat.ConnectAsync(timeout.Token);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(models));
            if (Read("--account-prompt") is { } prompt)
            {
                string model = Read("--account-model") ?? models.FirstOrDefault(m => m.IsDefault)?.Id ?? models[0].Id;
                Console.WriteLine("SELECTED_MODEL=" + model);
                Console.WriteLine(await chat.SendAsync(model, prompt, timeout.Token));
                var firstSession = chat.LastSessionId;
                Console.WriteLine("SESSION=" + firstSession);
                Console.WriteLine("USAGE=" + chat.LastUsage?.ToJsonString());
                if (Read("--account-followup") is { } followup)
                {
                    Console.WriteLine(await chat.SendAsync(model, followup, timeout.Token));
                    Console.WriteLine("SESSION=" + chat.LastSessionId);
                    Console.WriteLine("USAGE=" + chat.LastUsage?.ToJsonString());
                    if (firstSession != chat.LastSessionId) throw new InvalidOperationException("Conversation was not continued");
                    Console.WriteLine("SAME_SESSION_CONFIRMED");
                    if (args.Contains("--account-rotation-test"))
                    {
                        for (int turn = 3; turn <= 5; turn++)
                        {
                            bool continuation = chat.ContinuesConversation;
                            Console.WriteLine(await chat.SendAsync(model, continuation ? followup : prompt + "\n" + followup, timeout.Token));
                            if (continuation != (turn < 5)) throw new InvalidOperationException("Rotation boundary mismatch");
                            if ((chat.LastSessionId == firstSession) != continuation) throw new InvalidOperationException("Rotation session mismatch");
                            Console.WriteLine("TURN=" + turn + " CONTINUED=" + continuation + " SESSION=" + chat.LastSessionId);
                        }
                        Console.WriteLine("ROTATION_AND_RESTORE_CONFIRMED");
                    }
                }
            }
            return 0;
        }

        if (args.Contains("--check-account"))
        {
            var account = await AccountSession.CheckAsync(Environment.CurrentDirectory);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(account));
            return account.IsClaudeAccount ? 0 : 1;
        }
        var cli = ParseArgs(args);

        if (cli.HistorySessionId is { } historyId)   // 기록 복원 점검 모드 (엔진 구동 없음)
        {
            var restored = TranscriptReader.ReadRecent(historyId, Environment.CurrentDirectory, cli.MaxTurns);
            Console.WriteLine($"=== 기록 복원 점검: {historyId} ({restored.Count}개) ===");
            foreach (var m in restored)
                Console.WriteLine($"[{m.Role}] {Truncate(m.Text.ReplaceLineEndings(" "), 120)}");
            return restored.Count > 0 ? 0 : 3;
        }

        var options = new EngineOptions
        {
            McpConfigPath = cli.McpConfig ?? FindDefaultMcpConfig(),
            PermissionMode = cli.PermissionMode,
            MaxTurns = cli.MaxTurns,
            Model = cli.Model,
            ResumeSessionId = cli.Resume,
            SettingSources = cli.SettingSources,
        };
        foreach (var t in cli.AllowedTools) options.AllowedTools.Add(t);
        foreach (var e in cli.ExtraArgs) options.ExtraArguments.Add(e);

        Console.WriteLine("=== BimOnPanel Phase 0 스파이크 ===");
        Console.WriteLine($"mcp-config     : {options.McpConfigPath ?? "(없음)"}");
        Console.WriteLine($"permission-mode: {options.PermissionMode} | max-turns: {options.MaxTurns} | auto-approve: {cli.AutoApprove}");
        Console.WriteLine();

        await using var session = new ClaudeSession(options);
        var stats = new DodStats();
        WireConsoleRendering(session, stats, cli.AutoApprove, cli.Verbose);

        try { await session.StartAsync(); }
        catch (Exception ex)
        {
            Console.Error.WriteLine("세션 시작 실패: " + ex.Message);
            return 1;
        }

        int exitCode = cli.ScriptPath is not null
            ? await RunScriptAsync(session, stats, cli.ScriptPath)
            : await RunInteractiveAsync(session);

        PrintSummary(session, stats);
        await session.StopAsync();
        return exitCode;
    }

    /// <summary>스크립트 모드: 일반 라인 = 사용자 턴 / "!expect 문자열" = 직전 결과 검증 (DoD 자동화).</summary>
    private static async Task<int> RunScriptAsync(ClaudeSession session, DodStats stats, string scriptPath)
    {
        if (!File.Exists(scriptPath))
        {
            Console.Error.WriteLine("스크립트 파일이 없습니다: " + scriptPath);
            return 1;
        }

        string? lastResultText = null;
        int failures = 0;
        foreach (var raw in await File.ReadAllLinesAsync(scriptPath, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            if (line.StartsWith("!image ", StringComparison.Ordinal))
            {
                // 형식: !image <경로> || <질문>  (E1: base64 image 블록 실측)
                var parts = line["!image ".Length..].Split("||", 2, StringSplitOptions.TrimEntries);
                if (parts.Length != 2) { Console.Error.WriteLine("!image 형식 오류: " + line); failures++; continue; }
                Console.WriteLine($"\n▶ 사용자(+이미지 {Path.GetFileName(parts[0])}): {parts[1]}");
                var imgTask = session.SendUserTurnAsync(parts[1], parts[0]);
                var imgDone = await Task.WhenAny(imgTask, Task.Delay(TimeSpan.FromSeconds(300)));
                if (imgDone != imgTask) { Console.Error.WriteLine("[오류] 이미지 턴 타임아웃"); failures++; continue; }
                var imgResult = await imgTask;
                lastResultText = imgResult.ResultText;
                stats.Record(imgResult);
                if (imgResult.IsError)
                {
                    Console.Error.WriteLine($"[오류] 이미지 턴 실패: {imgResult.Subtype} {imgResult.ResultText}");
                    failures++;
                }
                continue;
            }

            if (line.StartsWith("!expect ", StringComparison.Ordinal))
            {
                var expected = line["!expect ".Length..];
                bool ok = lastResultText?.Contains(expected, StringComparison.Ordinal) == true;
                Console.WriteLine($"[검증] \"{expected}\" 포함 여부: {(ok ? "통과" : "실패")}");
                if (!ok) failures++;
                continue;
            }

            Console.WriteLine($"\n▶ 사용자: {line}");
            var turnTask = session.SendUserTurnAsync(line);
            var completed = await Task.WhenAny(turnTask, Task.Delay(TimeSpan.FromSeconds(300)));
            if (completed != turnTask)
            {
                Console.Error.WriteLine("[오류] 턴 타임아웃(300초) — interrupt 전송");
                await session.InterruptAsync();
                failures++;
                continue;
            }
            var result = await turnTask;
            lastResultText = result.ResultText;
            stats.Record(result);
            if (result.IsError)
            {
                Console.Error.WriteLine($"[오류] 턴 실패: {result.Subtype} {result.ResultText}");
                failures++;
            }
        }
        return failures == 0 ? 0 : 2;
    }

    private static async Task<int> RunInteractiveAsync(ClaudeSession session)
    {
        Console.WriteLine("명령: /quit 종료, /stop 응답 중지. 그 외 입력은 사용자 턴으로 전송.\n");
        while (true)
        {
            Console.Write("\n> ");
            var line = Console.ReadLine();
            if (line is null || line.Trim() == "/quit") return 0;
            if (line.Trim().Length == 0) continue;
            if (line.Trim() == "/stop") { await session.InterruptAsync(); continue; }
            await session.SendUserTurnAsync(line); // idle-only 큐잉: 결과 수신까지 대기
        }
    }

    private static void WireConsoleRendering(ClaudeSession session, DodStats stats, bool autoApprove, bool verbose)
    {
        session.Diagnostic += msg => WriteColored(ConsoleColor.DarkGray, "[engine] " + msg);

        session.PermissionHandler = perm =>
        {
            stats.PermissionRequests.Add(perm.ToolName);
            WriteColored(ConsoleColor.Yellow,
                $"\n[권한 요청] 도구: {perm.ToolName}\n  입력: {Truncate(perm.InputJson, 300)}");
            if (autoApprove)
            {
                WriteColored(ConsoleColor.Yellow, "  → 자동 허용 (--auto-approve)");
                return Task.FromResult(PermissionDecision.Allowed);
            }
            Console.Write("  허용하시겠습니까? [y]허용 / [a]세션 항상 허용 / [n]거부: ");
            var key = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (key == "a")
            {
                session.AllowToolForSession(perm.ToolName);
                return Task.FromResult(PermissionDecision.Allowed);
            }
            return Task.FromResult(key == "y"
                ? PermissionDecision.Allowed
                : PermissionDecision.Denied("사용자가 콘솔에서 거부했습니다."));
        };

        session.EventReceived += ev =>
        {
            switch (ev)
            {
                case InitEvent init:
                    WriteColored(ConsoleColor.Cyan,
                        $"[세션 시작] id={init.SessionId} model={init.Model} MCP=[{string.Join(", ", init.McpServers.Select(s => $"{s.Name}:{s.Status}"))}]");
                    break;
                case TextDeltaEvent delta:
                    Console.Write(delta.Text);
                    break;
                case AssistantMessageEvent asst:
                    foreach (var tu in asst.ToolUses)
                    {
                        stats.ToolUses.Add(tu.Name);
                        WriteColored(ConsoleColor.Magenta, $"\n[도구 호출] {tu.Name} 실행 중… 입력: {Truncate(tu.InputJson, 200)}");
                    }
                    break;
                case ToolResultEvent tr:
                    WriteColored(tr.IsError ? ConsoleColor.Red : ConsoleColor.DarkMagenta,
                        $"[도구 결과{(tr.IsError ? ":오류" : "")}] {Truncate(tr.ContentSummary, 200)}");
                    break;
                case ResultEvent r:
                    Console.WriteLine();
                    WriteColored(ConsoleColor.Green,
                        $"[턴 완료] subtype={r.Subtype} turns={r.NumTurns} in={r.InputTokens} out={r.OutputTokens} cost=${r.TotalCostUsd?.ToString("F4") ?? "?"}");
                    break;
                case ParseErrorEvent pe when verbose:
                    WriteColored(ConsoleColor.DarkYellow, $"[파싱 불가] {Truncate(pe.RawJson, 160)}");
                    break;
                case UnknownEvent u when verbose:
                    WriteColored(ConsoleColor.DarkGray, $"[미지 타입] {u.Type}");
                    break;
            }
        };
    }

    private static void PrintSummary(ClaudeSession session, DodStats stats)
    {
        Console.WriteLine("\n=== Phase 0 DoD 요약 ===");
        Console.WriteLine($"세션 ID (--resume 재개용): {session.SessionId ?? "(미수신)"}");
        Console.WriteLine($"① 완료된 턴 수           : {stats.CompletedTurns} (2 이상이어야 통과)");
        Console.WriteLine($"② MCP 도구 호출          : {(stats.ToolUses.Count == 0 ? "(없음)" : string.Join(", ", stats.ToolUses.Distinct()))}");
        Console.WriteLine($"③ 권한 control 요청 수신 : {stats.PermissionRequests.Count}건 {(stats.PermissionRequests.Count > 0 ? "(" + string.Join(", ", stats.PermissionRequests.Distinct()) + ")" : "")}");
        Console.WriteLine($"④ 한글 무손실            : !expect 검증 라인 결과로 판단");
        Console.WriteLine($"⑤ 누적 보고 비용         : ${stats.TotalCost:F4} (구독 크레딧 차감 여부는 claude.ai 대시보드에서 확인)");
    }

    private static SpikeArgs ParseArgs(string[] args)
    {
        var a = new SpikeArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} 값 누락");
            switch (args[i])
            {
                case "--script": a.ScriptPath = Next(); break;
                case "--auto-approve": a.AutoApprove = true; break;
                case "--verbose": a.Verbose = true; break;
                case "--mcp-config": a.McpConfig = Next(); break;
                case "--permission-mode": a.PermissionMode = Next(); break;
                case "--model": a.Model = Next(); break;
                case "--resume": a.Resume = Next(); break;
                case "--max-turns": a.MaxTurns = int.Parse(Next()); break;
                case "--allowed-tools": a.AllowedTools.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries)); break;
                case "--setting-sources": a.SettingSources = Next(); break;
                case "--extra": a.ExtraArgs.Add(Next()); break; // CLI 인자 패스스루 (프로토콜 실측용)
                case "--history": a.HistorySessionId = Next(); break; // 기록 복원만 점검
                default: Console.Error.WriteLine("알 수 없는 인자 무시: " + args[i]); break;
            }
        }
        return a;
    }

    /// <summary>현재 디렉터리에서 위로 올라가며 config\mcp.json 탐색 (레포 루트 실행 가정).</summary>
    private static string? FindDefaultMcpConfig()
    {
        // 패널 배포본과 동일한 위치를 먼저 본다 (%APPDATA%\BimOn\mcp.json)
        string deployed = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BimOn", "mcp.json");
        if (File.Exists(deployed)) return deployed;

        var dir = new DirectoryInfo(Environment.CurrentDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "config", "mcp.json");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    private static void WriteColored(ConsoleColor color, string text)
    {
        var prev = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ForegroundColor = prev;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    private sealed class SpikeArgs
    {
        public string? ScriptPath;
        public bool AutoApprove;
        public bool Verbose;
        public string? McpConfig;
        public string PermissionMode = "default";
        public string? Model;
        public string? Resume;
        public int MaxTurns = 10;
        public List<string> AllowedTools = [];
        public List<string> ExtraArgs = [];
        public string? HistorySessionId;
        public string? SettingSources = "project";
    }

    private sealed class DodStats
    {
        public void Record(ResultEvent r)
        {
            if (!r.IsError) CompletedTurns++;
            if (r.TotalCostUsd is { } c) TotalCost += c;
        }

        public int CompletedTurns;
        public decimal TotalCost;
        public List<string> ToolUses { get; } = [];
        public List<string> PermissionRequests { get; } = [];
    }
}
