# WorkBuddy 执行协议（计划接收 + 状态回执）

> 适用于 WorkBuddy 作为执行者、Codex 作为计划方与验收方的协同。
> 上游规则：`docs/agent-collaboration.md`、`docs/agent-startup-task.md`。本文只补"计划怎么给我、我做完怎么让 Codex 知道"。

## 1. 身份与边界

- 执行目录：`C:/Users/Xinky/.codex/worktrees/ddmanager-workbuddy/DDManager`
- 分支：`workbuddy/workspace`
- 主目录 `D:/Desktop/DDManager` **只读**，不写入
- 每个实施任务从 Codex 指定的已验收基线切出独立任务分支，未经审查不合并 main

## 2. 计划从哪来

沿用仓库已有命名约定，不另建目录树：

| 方向 | 位置 | 谁写 |
|---|---|---|
| Codex → WorkBuddy | `D:/Desktop/DDManager/docs/<slug>-task.md` | Codex |
| WorkBuddy → Codex | 本 worktree `docs/workbuddy-<slug>-result.md` | WorkBuddy |

计划文件应含：目标、允许修改范围、禁止事项、验收条件、证据要求、基线提交。
缺"允许修改范围"或"验收条件"时，先回执 `Status: blocked` 问清，不自行扩大范围。

## 3. 我怎么知道有新计划

Codex 不会主动通知。触发方式只有三种：

1. 用户说"执行 Codex 的计划 / 看下有没有新任务"
2. 我在任务开始前扫一遍 `D:/Desktop/DDManager/docs/*-task.md` 与 `docs/` 最近改动
3. 定时任务轮询（需用户显式授权，且有截止条件）

不假设 Codex 已经写过计划；以文件实际存在为准。

## 4. Codex 怎么知道我做完后的状态

**Codex 看不到我的对话、推理和工具输出。** 它只能读到落盘的东西。所以每完成一件事，必须落盘三样：

1. **结果文档** `docs/workbuddy-<slug>-result.md`
2. **提交**（trailer 齐全：Tool / Model / Task / Evidence）
3. **证据路径**（测试输出、截图、日志的绝对路径）

三者缺一，Codex 就会认为任务未完成或无法验收。

## 5. 回执模板（照抄，字段不省）

```markdown
# <任务标题>

- Plan: docs/<slug>-task.md
- Branch: workbuddy/workspace
- Base: <基线提交哈希>
- Head: <本次提交哈希>
- Status: done | partial | blocked
- Model: <实际模型，未知写 unknown>
- Finished: <YYYY-MM-DD HH:mm>

## 改了什么
| 文件 | 变更 | 原因 |

## 跑了什么（真实输出）
命令与关键输出摘要。静态检查、冒烟、完整验收要分开标注，不能混写。

## 验收对照
| 计划的验收条件 | 结果 | 证据 |

## 未覆盖 / 风险
没做的事、没测的路径、残留物、回滚方式。

## 需要 Codex 决策
跨模块影响、接口变更、与主文档冲突之处。
```

## 6. 状态语义

- `done`：验收条件全部有证据支撑，无未覆盖项
- `partial`：主体完成，但明确列出未覆盖项，等 Codex 判断是否可接受
- `blocked`：缺前置条件（基线、权限、凭据、需求歧义），已停下不硬做

**不允许把"我改完了"写成 `done`。** 没有真实运行证据的一律 `partial`。

## 7. 上下文接续

Codex 是新进程、无记忆。任何跨会话可用的结论都要写进文件，不能只留在对话里。
长期有效的项目约束 → 主目录 `AGENTS.md`（由 Codex 维护，我只提议）。
本轮任务的细节 → 结果文档。
