// ============================================================
// [파일 역할] UTIL_TranscriptReader 단위 테스트 — 실제 세션 JSONL 형태 픽스처로 복원 규칙 검증
// [핵심 메서드] (테스트 전용)
// [연결 문서] docs/FLOW.md #시나리오-6, BIMON_PANEL_SPEC.md F6
// [최종 동기화] 2026-08-02
// ============================================================

using Xunit;

namespace BimOnPanel.Engine.Tests;

public class UTIL_TranscriptReaderTests
{
    [Fact]
    public void 사용자와_어시스턴트_대화만_순서대로_복원한다()
    {
        string[] lines =
        [
            """{"type":"summary","summary":"이전 요약"}""",
            """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"레벨 목록 알려줘"}]}}""",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"조회하겠습니다."},{"type":"tool_use","id":"t1","name":"mcp__BimOn-Revit__get_levels","input":{}}]}}""",
            """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","content":"1F, 2F"}]}}""",
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"레벨은 1F, 2F 입니다."}]}}""",
        ];

        var result = TranscriptReader.ParseLines(lines);

        Assert.Equal(3, result.Count); // summary·tool_result 제외
        Assert.Equal(("user", "레벨 목록 알려줘"), (result[0].Role, result[0].Text));
        Assert.Equal("assistant", result[1].Role);
        Assert.Equal("조회하겠습니다.", result[1].Text);
        Assert.Equal("레벨은 1F, 2F 입니다.", result[2].Text);
    }

    [Fact]
    public void 컨텍스트_패키지는_화면_복원에서_제거된다()
    {
        string[] lines =
        [
            """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"이거 두께 얼마야?\n\n<bimon_context>\n{\"selection\":[{\"elementId\":42}]}\n</bimon_context>"}]}}""",
        ];

        var msg = Assert.Single(TranscriptReader.ParseLines(lines));
        Assert.Equal("이거 두께 얼마야?", msg.Text);
        Assert.DoesNotContain("bimon_context", msg.Text);
    }

    [Fact]
    public void 도구만_있는_어시스턴트_턴은_도구명으로_표시된다()
    {
        string[] lines =
        [
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"tool_use","id":"t9","name":"mcp__BimOn-Revit__get_rooms","input":{}}]}}""",
        ];

        var msg = Assert.Single(TranscriptReader.ParseLines(lines));
        Assert.Equal("tool", msg.Role);
        Assert.Equal("mcp__BimOn-Revit__get_rooms", msg.Text);
    }

    [Fact]
    public void 메타_서브에이전트_깨진줄은_건너뛴다()
    {
        string[] lines =
        [
            """{"type":"user","isMeta":true,"message":{"role":"user","content":[{"type":"text","text":"시스템 주입"}]}}""",
            """{"type":"assistant","isSidechain":true,"message":{"role":"assistant","content":[{"type":"text","text":"서브에이전트 응답"}]}}""",
            "이건 JSON이 아님",
            """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"살아남는 메시지"}]}}""",
        ];

        var msg = Assert.Single(TranscriptReader.ParseLines(lines));
        Assert.Equal("살아남는 메시지", msg.Text);
    }

    [Fact]
    public void 최근_N개만_남기고_긴_텍스트는_잘린다()
    {
        var lines = Enumerable.Range(1, 10).Select(i =>
            """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"메시지 N"}]}}"""
                .Replace("메시지 N", "메시지 " + i));

        var result = TranscriptReader.ParseLines(lines, maxMessages: 3);
        Assert.Equal(3, result.Count);
        Assert.Equal("메시지 8", result[0].Text);
        Assert.Equal("메시지 10", result[2].Text);

        string[] longLine =
        [
            """{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"AAAAAAAAAA"}]}}""",
        ];
        var truncated = Assert.Single(TranscriptReader.ParseLines(longLine, maxChars: 4));
        Assert.Equal("AAAA…", truncated.Text);
    }

    [Fact]
    public void 이미지_첨부는_표식으로_남는다()
    {
        string[] lines =
        [
            """{"type":"user","message":{"role":"user","content":[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBOR"}},{"type":"text","text":"여기 간섭?"}]}}""",
        ];

        var msg = Assert.Single(TranscriptReader.ParseLines(lines));
        Assert.Contains("[이미지 첨부]", msg.Text);
        Assert.Contains("여기 간섭?", msg.Text);
    }

    [Theory]
    [InlineData(@"C:\Users\PARK\AppData\Roaming\BimOn", "C--Users-PARK-AppData-Roaming-BimOn")]
    [InlineData(@"D:\개발관련\BimOnPanel", "D-------BimOnPanel")]
    public void 프로젝트_폴더명_인코딩은_실측과_일치한다(string path, string expected) =>
        Assert.Equal(expected, TranscriptReader.EncodeProjectFolder(path));
}
