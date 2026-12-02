<!-- SYNC: 2026-12-02 -->
# ARCHITECTURE — 구성

Engine → CLI 및 공식 계정 실행기, Contracts → DTO, Shell → 호스트 공용 로직, Revit/AutoCAD → 호스트 어댑터, UI → WebView2, Installer → 버전별 번들이다.

## 실행 경계

- ClaudeSession: 장수명 stream-json 프로세스, 초기화 응답 확인, 턴 큐, 승인 회신, 재기동과 resume.
- AccountChat: Codex app-server와 Gemini agy 계정 연결. 현재 텍스트 대화 전용이며 도구는 차단한다.
- CORE_AISelection: AI·모델 목록 및 전환, 대화 전송, 연결 실패 처리.
- ContextTransfer: 직전 성공 요청에 전달한 기록·문서 정보의 중복 제거.
- AccountConversation: 문서·AI별 로컬 기록. ThreadStore: Claude 세션 ID 매핑.
- RevitExecutor/AcadExecutor: 호스트가 허용한 실행 문맥에서 API 사용.

계정 실행기 코드는 제작자의 BimOn Studio/AI_TEAM 구현에서 이식해 이 저장소에 포함했다. 다른 개발 저장소의 DLL이나 절대 경로에 의존하지 않는다. 공식 CLI 실행기는 별도 설치가 필요하다.

## 테스트

Engine.Tests는 호스트 API 없이 실행한다. UI/UTIL_PanelUiSmoke.cjs는 WebView 브리지 메시지를 모의 처리하는 DOM 테스트다. 둘 모두 실제 Revit·AutoCAD 화면의 최종 실기 시험을 대체하지 않는다.
