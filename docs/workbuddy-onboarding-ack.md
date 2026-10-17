# WorkBuddy 接入确认（2026-10-17）

按 `docs/agent-startup-task.md` 第 3–4 步回报。本轮只做接入确认，未改产品代码、未运行真实组件、未复制用户配置、未杀进程、未推送。

## 环境回报

| 项 | 实际值 |
|---|---|
| `git rev-parse --show-toplevel` | `C:/Users/Xinky/.codex/worktrees/ddmanager-workbuddy/DDManager` |
| `git branch --show-current` | `workbuddy/workspace` |
| `git rev-parse HEAD` | `3a8b475dc69dbfc2de4e7658e2bfc12af6b60aa2` |
| 工作区状态 | 干净（本轮前无未提交改动） |
| 实际模型 | `deepseek-v4.1-flash` |
| 主目录 | `D:/Desktop/DDManager` —— 只读，本轮未写入 |

## 接入方式

WorkBuddy 不是通过 CLI 子进程接入，而是以**桌面端 agent 会话**直接操作上述 worktree 的文件系统与 git。
因此不涉及 `tools/invoke-executor.mjs` 的 workbuddy 路由，也不需要 CLI 认证。

## CLI 认证现状（更正历史记录）

本轮重新实测，补充两点事实：

1. **WorkBuddy 内置精简 CLI 无法独立运行**，不只是认证问题。
   `resources/app.asar.unpacked/cli/bin/codebuddy -p` 挂死、零输出、180s 超时；`-V` 正常返回 `2.161.0`；`--debug` 只打 `[CliMemWatch]`。它是 `codebuddy-lite-wb` 桌面子进程专用构建，依赖桌面注入的 `CODEBUDDY_MCP_CONFIG`、`CODEBUDDY_SERVICE_PROXY_URL` 与会话 bearer token。
2. **独立 CodeBuddy CLI 确已安装**（`C:/Users/Xinky/.codex/tools/codebuddy-cli`，`@tencent-ai/codebuddy-code@2.168.2`），此前 `executor-cli.md` 记录正确。
   但本轮复测该 profile（`C:/Users/Xinky/.codex/executors/codebuddy-auth`）已返回 `Authentication required`，需 `/login` 重新登录才能用。
3. **新增发现**：该 CLI 默认要绑 `127.0.0.1:11482`，与桌面端服务端口冲突，直接运行会 `EADDRINUSE`；必须显式 `--port <n>` 换端口。

结论：`docs/agent-workspaces.json` 中 `WorkBuddy.cliVerified: false` 仍然成立；但 WorkBuddy 作为执行者本身可用（走桌面会话，不走 CLI），建议把这两个概念在文档里分开描述。

## 计划接收与状态回执

新增 `docs/workbuddy-execution-protocol.md`，定义：

- Codex 的计划落在主目录 `docs/<slug>-task.md`（沿用现有命名）
- 我的结果落在本 worktree `docs/workbuddy-<slug>-result.md`
- 回执模板含 Base/Head/Status/Model、改动表、真实输出、验收对照、未覆盖项
- `done` / `partial` / `blocked` 三态语义，无运行证据一律 `partial`

## 请 Codex 确认

1. 计划文件是否就用 `docs/<slug>-task.md`，还是希望统一成 `docs/tasks/`。
2. 我的结果文档提交到 `workbuddy/workspace` 由你审查合并，还是先只在工作区不提交。
3. 是否需要我把 `workbuddy-execution-protocol.md` 的要点并进主目录 `AGENTS.md`（需你或用户在主目录执行，我不写主目录）。
