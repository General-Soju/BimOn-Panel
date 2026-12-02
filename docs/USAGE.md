<!-- SYNC: 2026-12-02 -->
# USAGE — 설치·사용·검증

최신 [README](../README.md)의 준비 사항, 빌드와 설치, 설정 예제를 참고한다.

## 개발 확인

```powershell
dotnet test src/BimOnPanel.Engine.Tests
npm install --prefix artifacts/ui-test-runtime --no-save --package-lock=false jsdom@26.1.0
node src/BimOnPanel.UI/UTIL_PanelUiSmoke.cjs
```

실제 계정 호출은 자동 테스트에 포함하지 않는다. 개발용 Spike 콘솔의 --account-provider gpt 또는 gemini로 연결을 확인할 수 있다. --account-prompt를 주면 실제 AI 요청을 보내므로 해당 계정 사용량이 발생할 수 있다. Gemini 실행기 경로는 --account-cli로 지정한다. 잘못된 모델을 다른 모델로 자동 대체하지 않는다.

## 검증 범위

1.1.3 개발 시 자동 테스트 61개, UI DOM 테스트, 6개 제품·버전 빌드가 통과했다. 실제 Codex/Gemini 대화 세션 재사용과 Codex 5회차 세션 교체·복원을 확인했다. 업데이트마다 계정 모델 목록과 호스트 실기 동작을 재검증해야 한다.

## 제거

Revit·AutoCAD를 종료한 뒤 설치 스크립트에 -Uninstall을 지정한다. 사용자 설정과 대화 기록은 자동으로 삭제하지 않는다.
