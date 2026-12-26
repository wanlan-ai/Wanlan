# Wanlan

[English](README.md) | 中文

Wanlan Harness 是基于 [Microsoft Agent Framework](https://github.com/microsoft/agent-framework)（MAF）`HarnessAgent` 开发的开源 agent harness（智能体框架）。

提供 **桌面端（WPF）** 与 **控制台（CLI）** 两种入口。Wanlan 把大模型能力封装为可在本地工作区内读写代码、检索资料、执行命令的软件工程助理，并内置会话管理、上下文压缩、扩展市场（技能 / 插件 / MCP）与多级权限控制。

- 目标框架：.NET 10
- 桌面端：Windows 10 1809+ / Windows 11（WPF）
- 解决方案文件：`Wanlan.slnx`
- 默认启动项目：`src/Wanlan.Desktop`

## 开发者预览

Wanlan Harness 处于 _开发者预览_ 阶段，正在快速迭代。**未来将出现破坏兼容性的变更。**

运行本项目前，请阅读[安全说明](SAFETY.zh.md)。

## 功能特性

- **双入口**：WPF 图形界面与命令行 REPL，共享同一套核心装配逻辑。
- **双协议模型**：同时支持 OpenAI Chat Completions 与 Anthropic Messages 两种 API 格式，端点后缀自动归一化。
- **会话管理**：新建 / 恢复 / 重命名 / 置顶 / 归档 / 移除 / 拖拽排序，元数据持久化到工作区。
- **上下文压缩**：基于上下文窗口预算与最大输出 Token 自动触发压缩，支持长会话。
- **扩展生态**：技能、插件、MCP 三类扩展的安装、启停、移除与连接测试，带内置市场目录。
- **工作区工具**：时间获取、正则文本搜索、HTTP GET、Shell 执行，全部以工作区为边界；另含框架内置的文件读写与任务拆解工具。
- **权限控制**：手动审批 / 自动审批 / 完全访问 三种模式，危险命令黑名单始终生效。
- **可观测性**：可选 OpenTelemetry 追踪与框架内部日志输出。

## 快速开始

### 前置要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- 桌面端还需 Windows Desktop Runtime 10（SDK 已包含）
- 首次构建需联网还原 NuGet 包

### 构建

```powershell
dotnet build Wanlan.slnx
```

Release 构建：

```powershell
dotnet build Wanlan.slnx -c Release
```

### 运行桌面端（推荐）

```powershell
dotnet run --project src/Wanlan.Desktop
```

首次启动后，请前往 **设置 → 模型** 配置模型 ID 与 API Key。

### 运行 CLI

```powershell
dotnet run --project src/Wanlan.Cli -- --help
```

示例：

```powershell
$env:WANLAN_API_KEY = "sk-xxx"
dotnet run --project src/Wanlan.Cli -- --endpoint https://api.deepseek.com/v1 --model deepseek-chat
```

### 运行测试

```powershell
dotnet test Wanlan.slnx
```

## 配置

### 优先级

`appsettings.json` → 环境变量 → 命令行参数（CLI）。

### 桌面端设置

- 配置文件：`%APPDATA%\Wanlan\settings.json`
- 崩溃日志：`%APPDATA%\Wanlan\error.log`
- 若检测到旧版 `%APPDATA%\MyHarness\settings.json`，会自动复制迁移。

模型支持两种 API 格式：

| 格式 | 协议 | 端点处理 |
| --- | --- | --- |
| OpenAI Chat Completions | OpenAI | 自动补 `/chat/completions`，已填写则去重 |
| Anthropic Messages | Anthropic | 自动补 `/v1/messages`，已填写 `/v1/messages` 或 `/v1` 则去重 |

### 环境变量

| 变量 | 说明 |
| --- | --- |
| `WANLAN_ENDPOINT` | 请求端点 |
| `WANLAN_API_KEY` | API Key |
| `WANLAN_MODEL` | 模型 ID |
| `HARNESS_ENDPOINT` / `HARNESS_API_KEY` / `HARNESS_MODEL` | 旧版变量，仍兼容 |
| `Harness__Endpoint` 等 | 标准配置键（CLI） |

### 工作区数据目录

运行时数据统一位于工作区下的 `.wanlan/`：

```
<workdir>/.wanlan/
  sessions/                 # 会话状态、界面记录、侧栏索引
  memory/                   # 跨会话共享的文件记忆
  skills/                   # 已安装技能
  plugins/                  # 已安装插件
  extensions/state.json     # 扩展启停状态
  mcp.json                  # MCP 服务器配置
```

首次加载时若存在旧版 `.harness` 目录，会自动整体迁移为 `.wanlan`；迁移失败不会阻断启动。

## 项目结构

```
Wanlan.slnx                    # 解决方案入口
Wanlan.slnLaunch               # 启动配置：默认仅启动 Desktop
Directory.Build.props          # 全解决方案统一的编译属性
.editorconfig                  # C# 编码规范与命名约定
.gitignore
README.md / README.zh.md       # 项目说明（英文 / 中文）
LICENSE                        # MIT 许可证
SAFETY.md / SAFETY.zh.md       # 安全说明（英文 / 中文）
src/
  Wanlan.Core/                 # 共享核心库（Agent 装配、配置、会话、扩展、工具）
  Wanlan.Cli/                  # 控制台入口（REPL + 审批协调）
  Wanlan.Desktop/              # WPF 桌面端（界面、设置、市场、视图模型）
tests/
  Wanlan.Core.Tests/           # 核心库自动化测试（xUnit）
```

## 安全

Wanlan 内置工作区边界、危险命令黑名单与三级权限模式，但**不包含操作系统级沙箱隔离**。请在使用前阅读 [安全说明](SAFETY.zh.md)。

## 许可证

本项目基于 [MIT 许可证](LICENSE) 开源。
