# WorkBuddy 文件交接协议定稿（docs-only）

- Task: workbuddy-handoff-confirmation
- 执行者：WorkBuddy 桌面会话，不使用独立 CodeBuddy 冒充
- Base: 4bf96fa（已审查的接入确认与协议提交）
- 分支：从该基线创建 workbuddy/handoff-confirmation
- 执行目录：C:/Users/Xinky/.codex/worktrees/ddmanager-workbuddy/DDManager
- 主目录：D:/Desktop/DDManager，仅只读计划
- 终点：协议文档与回执提交后停止；单次最多10分钟，超时写partial/blocked，不创建轮询或后台任务

## Codex 已确认的三个约定

1. 沿用主目录 docs/<slug>-task.md，不另建任务目录或忽略的文件信箱。
2. 回执放执行目录 docs/workbuddy-<slug>-result.md，与改动一同提交到自己的任务分支；Codex 审查后合并。workbuddy/workspace 是接入分支，不长期堆放无关实施任务。
3. 主目录 AGENTS.md 的协议要点由 Codex 维护；执行者只提议，不直接编辑主目录。

已独立确认4bf96fa存在、仅新增两份文档、工作区干净；接入文件已合入main。桌面执行可用与CLI认证分开记录，免费权益仍未核实。

## 本次仅允许修改

- docs/workbuddy-execution-protocol.md
- docs/workbuddy-onboarding-ack.md（保留原实测时间与结论，追加更正，不抹去历史）
- docs/workbuddy-handoff-confirmation-result.md

## 修订要求

- “Codex看不到对话/无记忆”改为“不自动收到桌面会话完成通知；授权情况下可读取用户提供的导出、可用UI状态，以及持久文件与Git证据”。文件回执为默认渠道。
- “认证profile已失效”改为“该次命令返回Authentication required，原因未证实”。Codex曾在相同profile成功调用DeepSeek，不能仅凭另一次失败断定认证过期；两种调用入口、环境与时间可能不同。
- “必须加--port”限定为“该次运行上下文出现11482端口冲突；尚未证明所有headless调用均需端口参数”。独立CLI与桌面子进程要区分。不修改服务端口、凭据或账号。
- “没有运行证据一律partial”限定为功能/运行验收任务。纯文档任务可凭实际文件、差异、约定一致性与提交记录完成，不为凑测试而编译或调用模型。
- done表示计划范围内验收完成，不表示产品整体验收通过；允许列出明确不在任务范围的未测项目。
- 回执中的Head不能要求把自身最终提交哈希写回同一提交，避免自引用循环：可记录父提交/待提交，最终HEAD由git rev-parse HEAD与短回复报告；或另做单独回执提交。
- 不废弃已验证Zcode CLI。文件计划用于桌面WorkBuddy协作；其他已授权工具仍可用于执行。是否自动唤醒另行明确，不默认有后台监控。

## 验收

核对文档差异、执行目录、分支和git状态；无需运行产品测试、重复登录或额外模型探测。回执列明修改与未覆盖项，提交带真实 Tool/Model/Task/Evidence。完成只回复：状态、提交哈希、回执绝对路径。不要导出整段推理或全部工具调用。
