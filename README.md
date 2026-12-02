# BimOn Panel

**English** | [한국어](README.ko.md)

**A Windows add-in for chatting with AI inside Revit and AutoCAD, with context from your current document and selected objects.**

Connect through Claude Code, Codex (ChatGPT account), or Gemini (Antigravity CLI). Select an AI provider and model in the panel and see which capabilities each provider supports.

- Author: **Park Jung Geun** · [General-Soju](https://github.com/General-Soju)
- Contact: **sojunbeer119@gmail.com**
- License: **[MIT](LICENSE)**
- Current source version: **1.1.3**

## Compatibility

### Host applications

| Application | Versions | Runtime |
|---|---|---|
| Autodesk Revit | 2025 / 2026 | .NET 8 |
| Autodesk Revit | 2027 | .NET 10 |
| Autodesk AutoCAD | 2025 / 2026 | .NET 8 |
| Autodesk AutoCAD | 2027 | .NET 10 |

Each version is built separately and packaged into one `BimOnPanel.bundle`. A Navisworks panel is not currently included.

### AI providers

| Panel option | Connection | Chat and document context | MCP queries and modifications | Images and annotations |
|---|---|---|---|---|
| Claude | Claude Code CLI · claude.ai account | Supported | Supported¹ | Supported |
| GPT | Codex CLI app-server · ChatGPT account | Supported | Not implemented | Not implemented |
| Gemini | Antigravity `agy` CLI · Google account | Supported | Not implemented | Not implemented |

¹ Requires the separate **BimOnMCP bridge and the plugin for the host application**. This repository contains the panel source; it does not include the MCP server or Autodesk applications. Model modification tools follow a proposal and approval workflow.

The panel does not launch AI desktop apps, connect directly to their UI, or synchronize their conversations. The **GPT** option uses Codex. The **Gemini** option uses `agy`, not the standalone `gemini` CLI. Installing a desktop app alone does not ensure that its CLI is signed in.

## Features

- **Provider and model selection:** Codex and Gemini model lists come from their installed executables. Claude uses model aliases and displays the actual model name reported in responses.
- **Document and selection context:** Attach document details, the active view, and selected elements to a question. Default limits are 20 elements and 12 properties per element.
- **Capture and annotation:** With Claude, capture the current screen and annotate it with a pen, arrows, shapes, or text before asking a question.
- **Task status:** Distinguish queued, running, completed, and failed MCP operations. Interrupted responses do not automatically retry model modifications.
- **Conversation restoration:** Store conversations locally by document and provider. Switching providers does not automatically send one provider's history to another.
- **Conversation export:** Export Markdown or copy the conversation. Separate instructions are available for resuming a Claude Code session.

## Conversation continuity and input reduction

Claude maintains and resumes its existing session. Codex and Gemini reuse a session for **four successful responses**, then start a new session with recent history on the next request.

- Follow-up requests do not resend the full message array.
- Document snapshots identical to the previous successful request are omitted. Changes to the selection, view, or document are sent again.
- Necessary history and snapshots are restored after errors, cancellation, or reconnection.
- Restoration includes the **latest 20 messages**. Older originals remain stored locally, but automatic summarization and retrieval of all earlier content are not implemented.

The displayed **character counts and reduction in duplicate input are not measured token savings or billing amounts**. Providers may still process prior context when a session is reused.

## Requirements

- Windows x64 and a supported Revit or AutoCAD installation
- Microsoft Edge WebView2 Runtime
- The official CLI for your chosen provider, signed in to your account
- BimOnMCP for Claude MCP tools
- .NET 8 SDK to build from source; .NET 10 SDK for 2027 builds
- The Autodesk API DLLs for each target version, referenced from your installed products and not redistributed in this repository

Sign in through the official client: `claude auth login` for Claude, ChatGPT account login in Codex, or Google account login in the Antigravity CLI. The panel does not automatically switch to API-key authentication or extract and copy tokens or browser cookies for authentication. Usage limits and billing terms depend on your provider account.

## Build and install

Run in PowerShell:

```powershell
git clone https://github.com/General-Soju/BimOn-Panel.git
cd BimOn-Panel

# Build Revit and AutoCAD 2025/2026/2027 into a bundle and ZIP
./src/BimOnPanel.Installer/MAIN_BuildBundle.ps1 -Zip

# Close Revit and AutoCAD, then install for the current user
./src/BimOnPanel.Installer/MAIN_Install.ps1 -BundlePath ./dist/BimOnPanel.bundle
```

The full build requires API DLLs for all six application/version combinations. To target fewer versions, specify them explicitly. This example still builds **both Revit 2025 and AutoCAD 2025**:

```powershell
./src/BimOnPanel.Installer/MAIN_BuildBundle.ps1 -Versions 2025 -Zip
```

To build an individual project:

```powershell
dotnet build src/BimOnPanel.Revit -c Release -p:RevitVersion=2025
dotnet build src/BimOnPanel.AutoCAD -c Release -p:AcadVersion=2025
```

Default installation detection checks `C:\Program Files\Autodesk` and `D:\Program Files\Autodesk`. For other locations, pass `-p:RevitApiDir="installation path"` or `-p:AcadDir="installation path"` when building an individual project. Revit Debug builds register a development `.addin`; use the Release bundle for normal installation.

The installer places the bundle at `%APPDATA%\Autodesk\ApplicationPlugins\BimOnPanel.bundle`, backs up an existing bundle, and preserves user settings. Build outputs and execution logs are excluded from this repository.

## Usage

The current panel UI includes Korean labels; their English meanings are shown below.

1. **Revit:** Add-Ins tab → BimOn panel → BimOn Panel. **AutoCAD:** run `BIMONPANEL`.
2. Select the provider and model, then click **적용 (Apply)**.
3. Check the connection status and the selected provider's supported capabilities.
4. Select any relevant objects and ask a question. Provider and model changes are disabled while a response is running.
5. To continue in another app, use **다른 AI에서 이어가기 (Continue in another AI) → 대화 복사 (Copy conversation)**, or **내보내기 (Export)**.

“Claude 준비 완료” (Claude ready) means the engine initialized successfully. MCP connectivity is checked on the first request. If a request fails, inspect the error and use **연결 (Connect)** to reconnect. Check the outcome of any model modification already in progress before retrying.

## Configuration and data

User configuration directory: `%APPDATA%\BimOn`

| File or directory | Purpose |
|---|---|
| `panel.json` | Provider, model, executable paths, and context limits |
| `mcp.json` | Revit MCP server configuration |
| `mcp.autocad.json` | AutoCAD MCP server configuration |
| `threads.json` | Claude session identifiers by document |
| `conversations/` | Codex/Gemini conversation history by document and provider |

Example `panel.json` (do not add API keys or credentials):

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

Omit `GeminiExecutable` if you do not use Gemini; otherwise, replace it with the installed `agy.exe` path. MCP examples in [config](config) default to `%APPDATA%\BimOnAI\BimOnMcpBridge.exe`. The installer does not overwrite existing configuration files.

Questions and attached document, selection, and image data are sent to the selected AI service. Local conversation files may also contain project information; take their storage location into account when using the panel.

## Testing

Engine and shell regression tests run without the host applications:

```powershell
dotnet test src/BimOnPanel.Engine.Tests

# Dependencies for UI DOM tests only; not required to run the product
npm install --prefix artifacts/ui-test-runtime --no-save --package-lock=false jsdom@26.1.0
node src/BimOnPanel.UI/UTIL_PanelUiSmoke.cjs
```

Validation to date includes **61 automated tests**, UI DOM tests, and builds for all six application/version combinations. Live account checks confirmed session reuse for Codex and Gemini, plus session rotation and history restoration on Codex's fifth request. This does not guarantee compatibility with every model, account, or Autodesk update, or constitute a live test of the latest UI in all six hosts.

## Source layout

| Path | Purpose |
|---|---|
| `src/BimOnPanel.Engine` | CLI processes, account connections, sessions, and events |
| `src/BimOnPanel.Contracts` | Message and document context DTOs |
| `src/BimOnPanel.Shell` | Shared connection, chat, approval, and history logic |
| `src/BimOnPanel.Revit` | Revit adapter, ribbon, and panel |
| `src/BimOnPanel.AutoCAD` | AutoCAD adapter and palette |
| `src/BimOnPanel.UI` | WebView2 UI and DOM tests |
| `src/BimOnPanel.Installer` | Build, bundle installation, and environment checks |
| `src/BimOnPanel.Spike` | Development tools for live CLI connection checks |
| `src/BimOnPanel.Engine.Tests` | Automated tests without host applications |

Additional documentation (currently in Korean): [Architecture](docs/ARCHITECTURE.md) · [Flow](docs/FLOW.md) · [Roadmap](docs/ROADMAP.md)

## Contributing and license

When reporting a bug, include the host application and version, selected provider and model, reproduction steps, and error message. Do not attach account tokens, API keys, or original project conversations. Issues and pull requests are welcome.

This project's code is available under the [MIT License](LICENSE). Autodesk products, AI services, .NET, and NuGet dependencies remain subject to their respective licenses and terms. Their binaries and account access are not granted under this project's MIT license.
