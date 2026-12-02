// ============================================================
// [파일 역할] 계정 기반 AI 연결 — BimOn Studio의 검증된 로컬 연결 구현 이식
// [핵심 메서드] Initialize / AvailableModels / ExecuteText — 공식 클라이언트에 인증 위임
// [연결 문서] docs/FLOW.md #AI-모델-선택, docs/ARCHITECTURE.md
// [최종 동기화] 2026-12-01
// ============================================================
namespace BimOnPanel.Engine.Accounts;
public sealed record AccountModel(string Id, string Name, bool IsDefault);
public sealed record AgentInvocation(string ModelId, string Instructions, string Input, Action<string>? Progress = null, string? ResponseContract = null);
