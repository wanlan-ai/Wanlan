# Wanlan

English | [中文](README.zh.md)

Wanlan Harness is an open-source agent harness built on the [Microsoft Agent Framework](https://github.com/microsoft/agent-framework) (MAF) `HarnessAgent`.

It offers two entry points — a **WPF desktop app** and a **command-line REPL**. Wanlan wraps large-model capabilities into a software engineering assistant that can read and write code, search references, and execute commands inside a local workspace, with built-in session management, context compaction, an extension marketplace (skills / plugins / MCP), and tiered permission controls.

- Target framework: .NET 10
- Desktop: Windows 10 1809+ / Windows 11 (WPF)
- Solution file: `Wanlan.slnx`
- Default startup project: `src/Wanlan.Desktop`

## Developer Preview

Wanlan Harness is in _developer preview_ and iterating rapidly. **Breaking changes are expected.**

Please read the [Security Notes](SAFETY.md) before running this project.

## Features

- **Two entry points**: WPF GUI and a CLI REPL, sharing the same core agent assembly.
- **Dual-protocol models**: supports both OpenAI Chat Completions and Anthropic Messages API formats, with automatic endpoint suffix normalization.
- **Session management**: create / resume / rename / pin / archive / remove / drag-to-reorder, with metadata persisted in the workspace.
- **Context compaction**: automatic compaction based on context-window budget and max output tokens, enabling long-running sessions.
- **Extension ecosystem**: install, toggle, remove, and connection-test skills, plugins, and MCP servers, with a built-in marketplace catalog.
- **Workspace tools**: current time, regex text search, HTTP GET, and shell execution — all bounded to the workspace; plus framework built-in file read/write and task-breakdown tools.
- **Permission control**: Manual Approval / Auto Approval / Full Access modes, with a dangerous-command denylist always in effect.
- **Observability**: optional OpenTelemetry tracing and framework internal logging.

## Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Desktop also requires Windows Desktop Runtime 10 (included with the SDK)
- First build needs network access to restore NuGet packages

### Build

```powershell
dotnet build Wanlan.slnx
```

Release build:

```powershell
dotnet build Wanlan.slnx -c Release
```

### Run the desktop app (recommended)

```powershell
dotnet run --project src/Wanlan.Desktop
```

On first launch, go to **Settings → Models** to configure a model ID and API key.

### Run the CLI

```powershell
dotnet run --project src/Wanlan.Cli -- --help
```

Example:

```powershell
$env:WANLAN_API_KEY = "sk-xxx"
dotnet run --project src/Wanlan.Cli -- --endpoint https://api.deepseek.com/v1 --model deepseek-chat
```

### Run tests

```powershell
dotnet test Wanlan.slnx
```

## Configuration

### Precedence

`appsettings.json` → environment variables → command-line arguments (CLI).

### Desktop settings

- Config file: `%APPDATA%\Wanlan\settings.json`
- Crash log: `%APPDATA%\Wanlan\error.log`
- If a legacy `%APPDATA%\MyHarness\settings.json` is detected, it is copied over automatically.

Models support two API formats:

| Format | Protocol | Endpoint handling |
| --- | --- | --- |
| OpenAI Chat Completions | OpenAI | `/chat/completions` is appended automatically; duplicates are removed |
| Anthropic Messages | Anthropic | `/v1/messages` is appended automatically; existing `/v1/messages` or `/v1` is de-duplicated |

### Environment variables

| Variable | Description |
| --- | --- |
| `WANLAN_ENDPOINT` | Request endpoint |
| `WANLAN_API_KEY` | API key |
| `WANLAN_MODEL` | Model ID |
| `HARNESS_ENDPOINT` / `HARNESS_API_KEY` / `HARNESS_MODEL` | Legacy variables, still supported |
| `Harness__Endpoint` etc. | Standard configuration keys (CLI) |

### Workspace data directory

Runtime data lives under `.wanlan/` inside the workspace:

```
<workdir>/.wanlan/
  sessions/                 # session state, UI records, sidebar index
  memory/                   # file memory shared across sessions
  skills/                   # installed skills
  plugins/                  # installed plugins
  extensions/state.json     # extension enable/disable state
  mcp.json                  # MCP server configuration
```

If a legacy `.harness` directory exists on first load, it is migrated wholesale to `.wanlan`; migration failure does not block startup.

## Project Structure

```
Wanlan.slnx                    # solution entry
Wanlan.slnLaunch               # launch profile: starts Desktop only by default
Directory.Build.props          # solution-wide build properties
.editorconfig                  # C# coding conventions and naming rules
.gitignore
README.md / README.zh.md       # project docs (English / Chinese)
LICENSE                        # MIT License
SAFETY.md / SAFETY.zh.md       # security notes (English / Chinese)
src/
  Wanlan.Core/                 # shared core library (agent assembly, config, sessions, extensions, tools)
  Wanlan.Cli/                  # console entry (REPL + approval coordination)
  Wanlan.Desktop/              # WPF desktop (UI, settings, marketplace, view models)
tests/
  Wanlan.Core.Tests/           # core library automated tests (xUnit)
```

## Security

Wanlan ships with workspace boundaries, a dangerous-command denylist, and three permission modes — but it **does not include operating-system-level sandbox isolation**. Please read the [Security Notes](SAFETY.md) before use.

## License

This project is open-sourced under the [MIT License](LICENSE).
