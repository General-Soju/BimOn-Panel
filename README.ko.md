# BimOn Panel

[English](README.md) | **한국어**

**Revit·AutoCAD 안에서 AI와 대화하고, 현재 문서와 선택 객체를 함께 검토하는 Windows 애드인입니다.**

Claude Code, Codex(ChatGPT 계정), Gemini(Antigravity CLI)의 계정 기반 연결을 제공합니다. 상단에서 AI와 모델을 선택하며, 제공자별 지원 범위를 화면에 표시합니다.

- 제작자: **Park Jung Geun** · [General-Soju](https://github.com/General-Soju)
- 연락처: **sojunbeer119@gmail.com**
- 라이선스: **[MIT](LICENSE)**
- 현재 소스 기준: **1.1.3**

## 지원 범위

### 호스트 프로그램

| 프로그램 | 버전 | 런타임 |
|---|---|---|
| Autodesk Revit | 2025 / 2026 | .NET 8 |
| Autodesk Revit | 2027 | .NET 10 |
| Autodesk AutoCAD | 2025 / 2026 | .NET 8 |
| Autodesk AutoCAD | 2027 | .NET 10 |

버전별 DLL을 별도로 빌드하고 하나의 `BimOnPanel.bundle`로 묶습니다. Navisworks용 Panel은 현재 포함하지 않습니다.

### AI 연결

| 화면 선택 | 실제 실행 경로 | 대화·문서 컨텍스트 | MCP 조회·변경 | 이미지·주석 |
|---|---|---|---|---|
| Claude | Claude Code CLI · claude.ai 계정 | 지원 | 지원¹ | 지원 |
| GPT | Codex CLI의 app-server · ChatGPT 계정 | 지원 | 미지원 | 미지원 |
| Gemini | Antigravity `agy` CLI · Google 계정 | 지원 | 미지원 | 미지원 |

¹ 별도 **BimOnMCP 브리지와 해당 호스트 플러그인**이 필요합니다. 이 저장소는 Panel 소스이며 MCP 서버나 Autodesk 프로그램을 포함하지 않습니다. 모델 변경 도구는 제안/승인 절차를 거칩니다.

**데스크톱 AI 앱 자동 실행·직접 연결·대화 동기화 기능은 없습니다.** GPT 항목은 Codex 연결이며, Gemini 항목은 일반 `gemini` CLI가 아닌 `agy` 실행기 연결입니다. 데스크톱 앱 설치만으로 CLI 로그인이 보장되지는 않습니다.

## 주요 기능

- **AI·모델 선택:** Codex/Gemini는 실제 실행기에서 모델 목록을 가져옵니다. Claude는 모델 별칭을 선택하고 응답에서 확인한 실제 모델명을 표시합니다.
- **문서·선택 컨텍스트:** 문서, 활성 뷰, 선택 요소 정보를 질문에 첨부합니다. 기본 수집 제한은 요소 20개·요소당 속성 12개입니다.
- **캡처와 주석:** Claude 연결에서 현재 화면을 캡처하고 펜·화살표·도형·텍스트로 표시해 질문합니다.
- **작업 상태:** MCP의 대기·실행·완료·실패를 구분합니다. 응답이 끊겼다고 변경 작업을 자동으로 다시 실행하지 않습니다.
- **기록 복원:** 문서와 AI별 대화를 로컬에 보관합니다. AI를 바꾸면서 다른 AI에 기록을 자동 전송하지 않습니다.
- **대화 내보내기:** Markdown 내보내기와 대화 복사를 제공합니다. Claude Code 세션 재개는 별도 안내로 제공됩니다.

## 대화 유지와 입력 절약

Claude는 기존 세션을 유지하고 재개합니다. Codex/Gemini는 같은 세션에서 **4회 성공 응답**까지 이어가고, 다음 요청에서 최근 기록을 넣은 새 세션으로 교체합니다.

- 이어지는 요청에는 과거 메시지 배열을 다시 첨부하지 않습니다.
- 직전 성공 요청과 동일한 문서 스냅샷은 생략합니다. 변경된 선택·뷰·문서 정보는 다시 전송합니다.
- 오류·취소·재연결 후에는 필요한 기록과 스냅샷을 복원합니다.
- 복원 전송 범위는 **최근 20개 메시지**입니다. 더 오래된 원본은 로컬에 보관하지만 자동 요약·검색으로 모두 기억하는 기능은 아직 없습니다.

화면의 **전송 문자 수·중복 입력 감소량은 실제 토큰 절감률이나 청구액이 아닙니다.** 세션을 유지해도 공급자가 과거 컨텍스트를 처리하는 토큰은 발생할 수 있습니다.

## 준비 사항

- Windows x64와 사용할 Revit 또는 AutoCAD
- Microsoft Edge WebView2 Runtime
- 선택할 AI의 공식 CLI 및 로그인된 계정
- Claude에서 MCP 도구를 사용하려면 BimOnMCP 설치
- 소스 빌드 시 .NET 8 SDK, 2027용 빌드에는 .NET 10 SDK
- 호스트 애드인 빌드 시 해당 버전의 Autodesk API DLL: 설치된 제품에서 참조하며 저장소에 재배포하지 않습니다.

로그인은 공식 클라이언트에서 진행합니다. Claude는 `claude auth login`, Codex는 Codex의 ChatGPT 계정 로그인, Gemini는 Antigravity CLI의 Google 계정 로그인을 사용합니다. Panel은 API 키 방식으로 자동 전환하지 않으며, 토큰·브라우저 쿠키를 읽거나 복사해 인증하지 않습니다. 실제 사용 한도와 과금 조건은 각 계정 정책을 따릅니다.

## 빌드와 설치

PowerShell에서 실행합니다.

```powershell
git clone https://github.com/General-Soju/BimOn-Panel.git
cd BimOn-Panel

# Revit·AutoCAD × 2025/2026/2027 번들과 ZIP 생성
./src/BimOnPanel.Installer/MAIN_BuildBundle.ps1 -Zip

# Revit·AutoCAD를 종료한 다음 현재 사용자에게 설치
./src/BimOnPanel.Installer/MAIN_Install.ps1 -BundlePath ./dist/BimOnPanel.bundle
```

전체 빌드는 여섯 제품·버전의 API DLL을 요구합니다. 일부 버전만 설치했다면 다음처럼 범위를 줄일 수 있습니다. 아래 예도 Revit 2025와 AutoCAD 2025를 모두 빌드합니다.

```powershell
./src/BimOnPanel.Installer/MAIN_BuildBundle.ps1 -Versions 2025 -Zip
```

개별 프로젝트만 빌드하려면:

```powershell
dotnet build src/BimOnPanel.Revit -c Release -p:RevitVersion=2025
dotnet build src/BimOnPanel.AutoCAD -c Release -p:AcadVersion=2025
```

기본 설치 경로 탐지는 `C:\Program Files\Autodesk`와 `D:\Program Files\Autodesk`를 사용합니다. 다른 위치는 개별 빌드에서 `-p:RevitApiDir="설치 경로"` 또는 `-p:AcadDir="설치 경로"`를 지정하세요. Revit Debug 빌드는 개발용 `.addin`을 등록하므로 일반 사용에는 Release 번들 설치를 권장합니다.

설치 위치는 `%APPDATA%\Autodesk\ApplicationPlugins\BimOnPanel.bundle`입니다. 기존 번들은 백업하고, 기존 사용자 설정은 유지합니다. 저장소에는 빌드 결과나 실행 로그를 포함하지 않습니다.

## 사용 방법

1. **Revit:** 애드인 탭 → BimOn 패널 → BimOn Panel. **AutoCAD:** `BIMONPANEL` 명령.
2. AI와 모델을 선택하고 **적용**을 누릅니다.
3. 연결 상태와 해당 AI의 지원 기능을 확인합니다.
4. 필요한 객체를 선택한 뒤 질문합니다. 응답 중에는 AI·모델을 변경할 수 없습니다.
5. 다른 앱에서 이어가려면 **다른 AI에서 이어가기 → 대화 복사**, 또는 **내보내기**를 사용합니다.

‘Claude 준비 완료’는 엔진 초기화 성공입니다. MCP 연결 상태는 첫 요청에서 확인됩니다. 실패하면 오류 내용을 확인하고 **연결**로 다시 연결하세요. 실행 중이던 모델 변경 작업은 결과를 먼저 확인하세요.

## 설정과 데이터

사용자 설정 디렉터리: `%APPDATA%\BimOn`

| 파일/폴더 | 역할 |
|---|---|
| `panel.json` | AI·모델·실행기 경로와 컨텍스트 제한 |
| `mcp.json` | Revit용 MCP 서버 설정 |
| `mcp.autocad.json` | AutoCAD용 MCP 서버 설정 |
| `threads.json` | 문서별 Claude 세션 식별자 |
| `conversations/` | 문서·AI별 Codex/Gemini 대화 기록 |

`panel.json` 예시입니다. API 키나 자격증명을 넣지 않습니다.

```json
{
  "Provider": "claude",
  "Model": "sonnet",
  "ProviderModels": {},
  "GeminiExecutable": "C:\\path\\to\\agy.exe",
  "MaxContextElements": 20,
  "MaxParamsPerElement": 12
}
```

Gemini를 사용하지 않으면 `GeminiExecutable`을 생략할 수 있습니다. 사용할 때는 실제 설치된 `agy.exe` 경로로 바꾸세요. MCP 설정 예제는 [config](config)에 있으며 `%APPDATA%\BimOnAI\BimOnMcpBridge.exe`를 기본으로 사용합니다. 기존 설정 파일은 설치기가 덮어쓰지 않습니다.

질문과 첨부한 문서·선택·이미지 정보는 선택한 AI 서비스에 전송됩니다. 로컬 대화 기록에도 업무 내용이 포함될 수 있으므로 저장 위치를 고려해 사용하세요.

## 테스트

호스트 프로그램 없이 엔진·셸 회귀 테스트를 실행할 수 있습니다.

```powershell
dotnet test src/BimOnPanel.Engine.Tests

# UI DOM 테스트 전용 의존성 — 제품 실행에는 필요 없음
npm install --prefix artifacts/ui-test-runtime --no-save --package-lock=false jsdom@26.1.0
node src/BimOnPanel.UI/UTIL_PanelUiSmoke.cjs
```

현재 검증 기록: 자동 테스트 **61개**, UI DOM 테스트, 6개 제품·버전 빌드. 실제 계정으로 Codex·Gemini의 동일 세션 대화 유지와 Codex의 5번째 요청에서 세션 교체·복원을 확인했습니다. 이 기록은 모든 모델·계정·Autodesk 업데이트의 동작 보증이나 최신 UI의 여섯 호스트 실기 검증을 뜻하지 않습니다.

## 소스 구조

| 경로 | 역할 |
|---|---|
| `src/BimOnPanel.Engine` | CLI 프로세스, 계정 연결, 세션과 이벤트 처리 |
| `src/BimOnPanel.Contracts` | 메시지·문서 컨텍스트 DTO |
| `src/BimOnPanel.Shell` | 호스트 공용 연결·대화·승인·기록 처리 |
| `src/BimOnPanel.Revit` | Revit 어댑터와 리본·패널 |
| `src/BimOnPanel.AutoCAD` | AutoCAD 어댑터와 팔레트 |
| `src/BimOnPanel.UI` | WebView2 UI와 DOM 테스트 |
| `src/BimOnPanel.Installer` | 빌드·번들 설치·환경 점검 |
| `src/BimOnPanel.Spike` | 개발용 실제 CLI 연결 검증 도구 |
| `src/BimOnPanel.Engine.Tests` | 호스트 없는 자동 테스트 |

추가 설명: [구조](docs/ARCHITECTURE.md) · [처리 흐름](docs/FLOW.md) · [로드맵](docs/ROADMAP.md)

## 기여와 라이선스

버그 제보 시 호스트/버전, 선택 AI·모델, 재현 순서와 오류 메시지를 알려주세요. 계정 토큰·API 키·원본 업무 대화는 첨부하지 마세요. 변경 제안은 Issue 또는 Pull Request로 받을 수 있습니다.

이 프로젝트의 코드는 [MIT License](LICENSE)로 제공됩니다. Autodesk, AI 서비스, .NET 및 NuGet 의존성은 각각의 라이선스·이용약관을 따릅니다. 해당 제품의 바이너리나 계정 권한을 MIT 라이선스로 제공하는 것은 아닙니다.
