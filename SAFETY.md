# Wanlan Security Notes

English | [中文](SAFETY.zh.md)

This document describes Wanlan's security model, implemented safeguards, known limitations, and recommended safe-use practices. Please read it before first use.

## 1. Experimental Status

Wanlan Harness is experimental developer-preview software. It has not undergone a security audit and must not be treated as secure or suitable for production use.

This project can execute model-generated code and commands, load third-party plugins, and access the network, processes, credentials, and files made available to it. Flawed model output, defects, misconfiguration, malicious input, or untrusted plugins may damage the host computer, modify or delete files, leak data or credentials, or cause other unintended effects.

## 2. Security Model Overview

Wanlan is a **locally running** agent application. Model inference happens against the remote API you configure, while tool execution (file reads/writes, search, shell commands, etc.) runs on your machine. Wanlan mitigates the risk of agent misoperation through:

1. **Workspace boundary**: file reads/writes and search are confined to the designated working directory.
2. **Dangerous-command denylist**: `run_shell` always rejects a set of high-risk command patterns, regardless of permission mode.
3. **Three permission modes**: Manual Approval, Auto Approval, and Full Access, progressively relaxing approval controls.
4. **Human-in-the-loop approval**: in Manual Approval mode, dangerous tool calls require per-action user confirmation before execution.

> **Important**: Wanlan **does not provide operating-system-level sandbox isolation**. The process still runs as the current user with that user's full privileges. The safeguards are approval-policy and denylist mechanisms; they are not a substitute for judging whether the workspace content is trustworthy.

## 3. Workspace Boundary

- All file reads/writes, text search, and shell execution default to the directory specified by `--workdir` (the opened workspace on desktop).
- The shell subprocess's `WorkingDirectory` is set to that workspace root.
- Text search skips `.git`, `.wanlan`, `bin`, `obj`, `node_modules`, and `.vs`.
- Per-file search is capped at 1 MB; command output is truncated to 6000 chars; HTTP responses are truncated to 8000 chars to avoid accidentally ingesting oversized content.

Note: the boundary constrains the tools' default scope, but it **cannot prevent** an authorized shell command from using absolute paths to reach files outside the workspace. Evaluate risk in combination with the permission mode and the denylist.

## 4. Dangerous-Command Denylist (Always Active)

Before execution, `run_shell` matches the command against regex rules. Any hit is rejected outright, with a prompt asking the user to run it manually in a terminal. This denylist is active under **every permission mode**, including Full Access.

| Category | Pattern (case-insensitive) | Purpose |
| --- | --- | --- |
| Recursive delete | `rm ... -rf` / `rm -fr`, etc. | Prevent bulk file deletion |
| Privilege escalation | `sudo` | Prevent running with elevated rights |
| Recursive delete (PowerShell) | `Remove-Item ... -Recurse` | Prevent recursive deletion |
| Format | `format <drive>:` | Prevent disk formatting |
| Shutdown/reboot | `shutdown` / `reboot` | Prevent system power events |
| Force push | `push ... --force` / `push ... -f` | Prevent force-overwriting remote history |

See `DenyList` in `src/Wanlan.Core/Tools/WorkspaceTools.cs` for the implementation.

> The denylist is regex-based and cannot cover every dangerous variant (e.g. variable concatenation, base64 decoding, invocation via script files). It is a **last line of defense**, not a complete security boundary.

## 5. Permission Modes

The desktop app offers three permission modes on the main window; switching writes the choice back to settings immediately.

| Mode | Id | Behavior |
| --- | --- | --- |
| Manual Approval | `manual` | Dangerous-command interception is on; actions requiring approval are confirmed by the user one by one (recommended). |
| Auto Approval | `auto` | Dangerous-command interception is on; no approval cards are shown, and actions are auto-allowed. |
| Full Access | `full` | Approvals disabled, tool calls are auto-allowed; file tools remain rooted at the workspace, and the dangerous-command denylist still applies. Use only when you fully trust the workspace and model output. |

The CLI disables human approval via `--no-approval` (relaxing approvals), which is **not recommended** in untrusted workspaces.

Shell execution also has a 60-second timeout, after which the entire process tree is killed.

## 6. Sensitive Information

- API keys are stored in `%APPDATA%\Wanlan\settings.json` (desktop) or passed via environment variables / command line (CLI).
- **Never** commit `settings.json`, `.env`, or key-bearing `appsettings.*.json` to source control or ship them with distributions.
- The default configuration no longer ships with any API key; when unconfigured, the desktop prompts you to visit Settings, and the CLI prompts you to provide `WANLAN_API_KEY`.
- Session transcripts are saved under `.wanlan/sessions/` in the workspace and may contain conversation content and tool-call arguments. Avoid committing the entire `.wanlan/` directory to a public repo — `.gitignore` already ignores `.wanlan/`.

## 7. Extensions and MCP Security

- Plugins, skills, and MCP servers are **third-party code** that runs with the same privileges as the Wanlan host process.
- Install extensions only from trusted sources; review the source and description in the marketplace before installing.
- The MCP server config (`.wanlan/mcp.json`) may hold credentials for local tools or external services — keep it secure.

## 8. Known Limitations

1. **No OS-level sandbox**: the process runs as the current user; Full Access does not widen the file tools' scope, but shell commands are auto-allowed and may use them to reach files outside the workspace (still subject to the denylist).
2. **Incomplete denylist**: cannot stop every command-injection or obfuscation bypass.
3. **Network access**: the `http_get` tool can make outbound HTTP/HTTPS requests (20s timeout); the agent may use this to reach external addresses.
4. **Untrusted model output**: models may hallucinate or be steered by prompt injection to perform destructive actions — confirm manually before irreversible operations.
5. **Endpoint normalization**: endpoint normalization only appends path suffixes; it does not validate whether the address is trustworthy, and a misconfigured endpoint is not blocked.

## 9. Recommended Safe Practices

- Stay in **Manual Approval** mode by default, especially in unfamiliar workspaces or when handling sensitive code.
- Do not use Full Access in directories containing production secrets, user data, or irreversible operations (e.g. database migrations, force pushes).
- Periodically review `.wanlan/sessions/` and `%APPDATA%\Wanlan\settings.json` to ensure no leaked sensitive information.
- Use a least-privilege API key for the remote model service, with usage caps and alerts.
- Confirm that `.wanlan/` and `*.user` are ignored in version control.
- If you observe suspicious behavior, switch to Manual Approval or exit the app immediately, and review the session transcript.

## 10. Responsible Use

- Grant this project only the minimum permissions and access scope it needs.
- Prefer running it in a disposable virtual machine, container, or dedicated environment.
- Back up the files this project can access.
- Do not expose sensitive credentials or data to it unless you accept the associated risk.
- Review plugins, configuration, and commands before allowing them to run.

## 11. No Warranty, No Liability

Use Wanlan Harness with full awareness of the associated risks. This software is provided under the [MIT License](LICENSE), without warranty of any kind. To the maximum extent permitted by applicable law, the authors and copyright holders are not liable for computer damage, data loss or leakage, file loss, or other damages caused by using this project.

## 12. Reporting Vulnerabilities

If you discover a security vulnerability, please **do not** disclose the details in a public issue. Use the repository's private security advisory channel (e.g. GitHub Security Advisories) or contact the maintainers privately, including reproduction steps and impact. We will assess and fix it promptly.
