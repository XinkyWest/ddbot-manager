# 协作设施落地记录

- 规则提交 ca94d6e：分工、提交模板、来源字段检查、运行配置/产物拦截。
- 历史混合基线 c92131e：保存两版当前 C# 源码、构建入口和测试脚本；不归责某个模型，不包含新复制的用户配置或凭据。既有其他未提交文档继续保留。
- 三个原生管理 worktree 已建立，详见 agent-workspaces.json；Zcode/WorkBuddy 的工作目录、分支和提交身份独立。核心 Git 仓库与 hooks 共用。
- 已为各工具分别配置提交模板，默认 Model: unknown，执行时填写实际模型。hook 正反例通过；此为防误操作辅助，非不可绕过的安全边界。
- Codex 审查目录执行 Beta 基线回归：83/83，FAIL=0；证据位于 C:/Users/Xinky/.codex/worktrees/ddmanager-review/DDManager/docs/evidence/collaboration-baseline-20261017/。没有启动真实组件或修改产品源码。
- 分工与额度降级偏好已写入 Codex 全局指令、Zcode 项目记忆索引与 WorkBuddy 记忆文件，WorkBuddy 原记忆已备份。
- 已定位 D:/FreeLLMAPI；没有读取其密钥、改模型、启动付费请求或验证当前额度。它是外部模型代理，不能据本地部署认定数据不出本机。
- 当前会话缺少客户端输入工具，未向两客户端派发接入确认，也未确认它们已切换工作目录；不能把设施准备完成当作客户端已执行。首次接入任务见 agent-startup-task.md，等待客户端回报目录/分支/实际模型/提交哈希。
- 本次不创建轮询任务、不推送、不覆盖历史用户修改、不停止用户进程。
