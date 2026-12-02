# BimOn Panel 공개 사양

현재 배포 범위와 설치 규격은 [README](README.md)를 기준으로 한다. 처리 구조는 [ARCHITECTURE](docs/ARCHITECTURE.md), 이벤트·세션 동작은 [FLOW](docs/FLOW.md)를 참고한다.

| 기능 | 현재 규격 |
|---|---|
| F1 대화 | AI·모델 선택, 전송·중지, 연결·실패 상태 |
| F2 캡처 | Claude 연결에서 화면 캡처 및 주석 |
| F4 변경 | MCP 변경 작업 제안·승인 |
| F5 권한 | 읽기 정책과 변경 승인 분리; 권한 우회 플래그 금지 |
| F6 기록 | 문서·AI별 로컬 기록, Claude resume, Codex/Gemini 제한된 세션 재사용 |
| F7 배포 | Revit·AutoCAD × 2025/2026/2027 번들 |

D8: 세션 식별자는 사용자 PC에 보관한다. D9: 명시적으로 Claude Code에 세션을 넘길 때 Panel 엔진을 닫는다. 일반 대화 복사는 세션을 놓지 않는다.

내부 개발 로그·사용자 대화·기계별 경로·계정 식별 기록은 공개 저장소에 포함하지 않는다.
