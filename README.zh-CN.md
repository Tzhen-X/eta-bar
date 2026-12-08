# eta-bar

[English](README.md) | 简体中文

**给 AI Coding Agent 装上进度条与粗略剩余时间（ETA）。**

> 哪怕是一个会高估或低估的粗略估计，也比干盯 `Thinking…` 强得多。

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![macOS 14+](https://img.shields.io/badge/macOS-14%2B%20SwiftUI-111827.svg)](macos/README.md)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%2F11%20WPF%20(.NET%208)-111827.svg)](windows/README.md)
[![Node.js >=22.5](https://img.shields.io/badge/Node.js-%3E%3D22.5%20(22.12%2B%20for%20SQLite)-10b981.svg)](core/package.json)

`eta-bar` 是面向 macOS 与 Windows 的轻量原生桌面伴侣，只解决一个核心问题：**「这个 Agent 现在干到哪一步了，大概还要等多久？」**

它采用 **Obsidian Ceramic（黑曜釉面）** 可拖拽悬浮卡片设计（同时提供紧迫度优先的单行紧凑胶囊、空闲微胶囊与 macOS 刘海停靠栏），可以自然摆放在 IDE 或编排工具旁，并且绝不抢占键盘焦点。

<p align="center">
  <img src="docs/assets/macos-floating-hud.png" alt="eta-bar macOS 黑曜釉面悬浮窗" width="46%" />
  &nbsp;&nbsp;
  <img src="docs/assets/windows-floating-hud.png" alt="eta-bar Windows 黑曜釉面悬浮窗" width="46%" />
</p>

<p align="center">
  <em>左：macOS SwiftUI 悬浮窗与紧凑胶囊 · 右：Windows WPF (.NET 8) 悬浮窗与紧凑胶囊</em>
</p>

---

## 设计理念与明确边界

软件开发任务往往在测试失败或遇到边界情况时突然扩充工作量。精确倒计时注定失真，因此 `eta-bar` 坦诚采用 **粗略时间分档**：

`<1m` · `~1-3m` · `~3-6m` · `~6-10m` · `~10-20m` · `~20-40m` · `~40-60m` · `~1-2h` · `~2-4h` · `~4-8h` · `~8-12h` · `~12h+`

- **工作量扩大可见：** 当 Agent 发现额外问题而下调百分比时，进度条上会留下一道柔和的峰值虚影标记，避免「伪装单调递增」。
- **早停滞识别：** 任务若持续零进展超过设定阈值（支持 1–60 分钟，默认 `3m`），状态会切换为冷静琥珀色告警（如 `Stalled 4m`、`Stalled 1h`、`Stalled 2h15m`）。
- **克制范围（明确不做）：** 绝不接入 API 额度/配额环、Token 费用统计、上下文容量表或完整聊天/Diff 视图。
- **合规红线：** 绝不读取任何第三方 OAuth 凭据、Cookie、系统钥匙串，也不调用未公开厂商私有接口。

---

## 核心特性

- **双端原生实现（`v0.2.0`）：**
  - **macOS（`macos/`）：** SwiftUI + AppKit 无边框不抢焦点悬浮窗、可选刘海侧翼停靠栏、单色菜单栏图标、Dock 显隐开关及原生 `SMAppService` 登录自启。
  - **Windows（`windows/`）：** `.NET 8` WPF `PerMonitorV2` 跨屏高分屏不抢焦点悬浮窗（`WS_EX_NOACTIVATE`）、屏幕边缘磁吸、智能反向展开锚定、系统托盘控制器及登录自启。
- **三页设置中心与实时中英双语切换（`跟随系统` / `English` / `简体中文`）：**
  - 一键切换悬浮窗、托盘/菜单栏与设置界面语言，实时生效无需重启。
  - 支持配置停滞告警阈值（`1–30 分钟` 常用档，最高支持 60 分钟）、独立完成胶囊停留时长（`3–10 秒`）、浮窗形态、空闲行为（自动隐藏 / 小胶囊）、任务跳转目标与非破坏性 **演示预览**。
  - 内置只读 **集成诊断（Integrations）** 页，自动检测核心 CLI 与本地状态源，并提供 **Claude Code**、**Codex CLI**、**Cursor**、**通用 Stdio JSON** 一键复制配置。
- **两条标准接入路径：**
  1. **标准 MCP 上报（`report_progress`）：** 任何支持 stdio MCP 的编程 Agent 都可直接调用。
  2. **可选只读 T3 Code 状态投影：** 严格以 `?mode=ro` 只读打开 `statev2.sqlite`，同步线程、子 Agent 进度、待审批与宿主已读状态，实现主界面处理后全局徽标自动消失。

<p align="center">
  <img src="docs/assets/macos-settings-zh.png" alt="eta-bar macOS 简体中文设置窗口" width="88%" />
</p>

<p align="center">
  <img src="docs/assets/windows-settings-zh.png" alt="eta-bar Windows 简体中文设置窗口" width="88%" />
</p>

---

## 快速上手

### 1. macOS（macOS 14+）

**从源码构建独立 `/Applications/eta-bar.app`（已内置 `core/`）：**

```bash
git clone https://github.com/Tzhen-X/eta-bar.git
cd eta-bar
./macos/scripts/build-app.sh --install
open /Applications/eta-bar.app
```

或打包可分发的 `.dmg` 与 `.sha256` 校验文件：

```bash
./macos/scripts/package-dmg.sh
```

> **未签名镜像提示：** 当前安装包采用本地自签名（ad-hoc）。若从下载的 `.dmg` 拖入 `/Applications` 后首次打开遇 Gatekeeper 拦截，可执行一次：
> ```bash
> xattr -dr com.apple.quarantine /Applications/eta-bar.app
> ```
> **Node.js 依赖说明：** 桌面安装包内置了 `core/src/cli.mjs` 脚本，运行环境需安装 Node.js `>=22.5.0`（若启用只读 SQLite 投影建议 `>=22.12.0`）。

### 2. Windows（Windows 10 / 11，x64）

**打包便携 ZIP（内含自包含 `.NET 8` 应用、内置 `core/` 与用户态安装脚本，需 `.NET 8 SDK` 与 `Node.js >=22.5.0`）：**

```powershell
git clone https://github.com/Tzhen-X/eta-bar.git
cd eta-bar
pwsh -File .\windows\scripts\package-windows.ps1
```

解压生成的 `windows\dist\eta-bar-0.2.0-win-x64.zip` 后，可直接双击运行 `EtaBar.exe`，或安装到当前用户目录 `%LOCALAPPDATA%\Programs\eta-bar` 并创建开始菜单快捷方式：

```powershell
pwsh -ExecutionPolicy Bypass -File .\Install-EtaBar.ps1 -Launch
```

本地开发调试可直接运行：

```powershell
dotnet test windows\EtaBar.sln -c Release
dotnet run --project windows\src\EtaBar.App -- --demo
```

> **Windows SmartScreen 提示：** 当前发布二进制尚未接入代码签名证书。首次运行如遇 SmartScreen 弹窗，点「更多信息 -> 仍要运行」或由源码本地构建即可。

### 3. 接入任意 MCP 编程 Agent

打开 `eta-bar` 设置页的 **集成（Integrations）** 标签，即可直接复制已适配本机路径的配置命令；或参考以下通用模板：

**Claude Code CLI：**

```bash
claude mcp add --transport stdio eta-bar -- node /path/to/eta-bar/core/src/cli.mjs mcp
```

**Codex CLI（`~/.codex/config.toml`）：**

```toml
[mcp_servers.eta-bar]
command = "node"
args = ["/path/to/eta-bar/core/src/cli.mjs", "mcp"]
```

**Cursor（`~/.cursor/mcp.json`）或通用 MCP JSON：**

```json
{
  "mcpServers": {
    "eta-bar": {
      "command": "node",
      "args": ["/path/to/eta-bar/core/src/cli.mjs", "mcp"]
    }
  }
}
```

也可单独运行核心 CLI 检查快照：

```bash
node core/src/cli.mjs snapshot --json
node core/src/cli.mjs watch --interval-ms 1000
```

---

## 仓库目录结构

```text
eta-bar/
├── core/                         # 零外部依赖 Node.js (>=22.5) MCP 服务、ETA/停滞计算与 CLI
│   ├── src/                      # cli.mjs, mcp-server.mjs, eta-engine.mjs, snapshot.mjs, store.mjs, t3-adapter.mjs
│   └── test/                     # node:test 核心逻辑、MCP、只读 SQLite 与开源清洁度检查
├── macos/                        # macOS 14+ Swift 6 原生伴侣
│   ├── Sources/                  # EtaBarCore, EtaBarUI, EtaBarApp
│   ├── Tests/EtaBarTests/        # Swift Testing 单测
│   └── scripts/                  # generate-icon.py, build-app.sh, package-dmg.sh
├── windows/                      # Windows .NET 8 WPF + 系统托盘原生伴侣
│   ├── src/                      # EtaBar.Core, EtaBar.App（含 Obsidian Ceramic AppIcon.ico）
│   ├── tests/EtaBar.Tests/       # xUnit 与 STA WPF 控件测试
│   └── scripts/                  # package-windows.ps1, Install-EtaBar.ps1, Uninstall-EtaBar.ps1
├── docs/
│   ├── ARCHITECTURE.md           # core/ 与双端共享的 schemaVersion: 1 契约文档
│   ├── DESIGN.md                 # Obsidian Ceramic 视觉规范与 Design Tokens
│   ├── assets/                   # macOS 与 Windows 高分屏展示图
│   └── concepts/                 # 早期视觉方案探索稿
├── CONTRIBUTING.md               # 开发指引、开源纯净规范与提交流程
└── LICENSE                       # MIT 协议
```

---

## 参与贡献与许可

欢迎提交符合 `eta-bar` 轻量定位的改进。提交 PR 前请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [AGENTS.md](AGENTS.md)。

本项目基于 [MIT License](LICENSE) 开源。
