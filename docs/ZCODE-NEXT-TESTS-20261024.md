# Zcode 后续测试任务

## 派发状态

本任务由云端 Codex 准备，**PREPARED / NOT SENT**。云端没有 Zcode、Windows 桌面控制或向本地会话发消息的工具，不能把保存文档或 Git 推送当作已派发。
请有本地执行能力的原 Codex 会话将任务交给原 Zcode 对话；核对完整任务已送达并实际运行后，才将本地回执状态记为 SENT/RUNNING。

用户已明确要求继续由 Zcode 完成后续测试。Zcode 负责已有执行者 worktree 中的实现/调试/测试，Codex 负责协调和独立验收，不用 Codex 子代理冒充 Zcode。

## 已完成与源码身份

- 工具分支：`codex/beta-cloud-workflow-20261024`；草稿 PR：<https://github.com/XinkyWest/ddbot-manager-beta/pull/1>。
- 云端工具提交 `6c3323ba1d0d6f641430e1b171b96a2d091ebd12` 的 Windows CI 已实际成功：<https://github.com/XinkyWest/ddbot-manager-beta/actions/runs/40090360395>。
- 该轮应用构建、旧版完整回归 **92/92**、安装/回滚和下载守卫通过；两个探针原生退出码均为 0，导出工具 9/9。
- 已修云端 Windows 探针包装器的空 ExitCode 误判；不要重复把这个工具缺陷归为产品回归。
- 上述测试对应初始脱敏产品基线 `ca3daaa`，**不代表**本机新版候选验收。
- 本地交接候选 `5f64bf339cb5781aeec40cd300190d1ec492b38a`，产品提交 `a47a2c39c12f327ebb4cda494f0b42257f878be0`，仍未同步到云端。其历史独立 180/180 不等于完整 R17 已通过。

## 启动前核对

1. 读取本机 `docs/beta-remote-handoff-20261024.md`、最新 AGENTS.md、状态 JSON、`docs/zcode-beta-r17-native-trace-20261024.md` 和执行者回执。
2. 核对实际时间、完整 HEAD、tracked/untracked 状态，以及原执行者分支 `zcode/beta-only-tests-20261023-night`。有更新先说明差异，不回退、不覆盖 WIP，不混入未提交夹具。
3. 核对原 Zcode 对话 `DDManager zcode-beta Phase 0 handshake` 的实际模型与请求可用性。优先已有 GLM5.3-Flash，必要时 GLM5.3 有限重试；禁止 MiniMax、不购买、不绕限流，不代做登录/验证码。
4. 协调 Windows 桌面占用，读取当前可用的 computer-use 指引。不要用历史 PID/HWND/坐标操作窗口，不与另一执行者抢桌面。

## 优先完成的测试

先处理 R17 尚未证实的两点，再补完整受控 `MainForm(false)` 流程。每轮使用全新证据目录，记录阶段 trace、实际断言、异常和有界退出。

| 项目 | 必须观察并保存的结果 |
| --- | --- |
| 首启停 Idle | 分别覆盖全新配置、异常退出恢复、显式退出和重新开始。记录不含凭据的 ScriptDir、IniPath、Onboarded、TutorialStep、实际 Shown 和选项事件。MaybeStart 直接检查 Onboarded，不把 TutorialStep=7 当作已证根因。 |
| 夹具遍历阻塞 | 将树遍历缩到具体阻塞调用，保存最后成功阶段和看门狗退出原因。不删断言，不扩大超时来掩盖死锁，不使用 `||true`。 |
| R01 | 真实首次询问的“是/否/X”；邮箱未配置不阻断；无用户操作不凭空推进。 |
| R03/R04 | 缺 NapCat 的多次 tick 不重复启动；错误页面提示可见且不叠加。 |
| R07 | 每个有效教程 flag 前后退、异常退出/重启恢复；flag0 隐藏入口；显式退出清理定时器、回调和气泡。 |
| R02 | 用假 DeviceFlow 服务驱动真实用户码窗的 code/done/error/badclient。保存成功才关窗，保存失败可见；取消和旧代次不污染新会话、不清新 Busy。 |
| R11 | 完整主窗下二维码、用户码、教程、认主、指令窗的互锁、关闭及宿主销毁；无孤儿窗，旧回调不操作新窗。 |
| R12 | 指令窗的两个自动开关四组合，真实点击后重启读盘；新装默认关闭，已有用户值保留。 |
| QR/YAML | 本轮空→完整字段且当前平台成功事件后关窗；PNG 仍在也应关。SCANNED、旧值、单字段、错平台、失败、过期/旧代次不得误关。拒绝/歧义修复不产生停启、凭据写入或删码。 |
| UI | 100% DPI 真实控件几何、无遮挡截图；125% 未测须明示，不改用户系统设置。 |

已有 R17 “首轮 10/13 PASS”是执行者自报；已保存的另一轮只有 4 项、3 PASS / 1 FAIL，不能混用。旧 production 的 T5b 仍需 production-v2 的实际重开窗口成功关闭复验，不能靠历史 PASS 消除。

发现确认的产品缺陷后，只在原执行者 worktree 做最小修复，提交 Tool/Model/Task/Evidence。最终精确候选重新运行受影响专项、必要的全量和安装/回滚；不要无变化重复已有有效测试。保留失败与未运行状态，不能改断言凑通过。

## 同步云端源码

按照 `docs/LOCAL-CONTINUATION.md` 与仓库技能操作，使用 `tools/export_candidate.py` 从明确完整 SHA 导出不可变源码快照，核验清单并做脱敏审查后，推送到脱敏仓库独立 NOT ACCEPTED 调试分支。
保留工具/技能/CI，不推原始本机 Git 历史，不混入未提交源码。回执必须给出脱敏分支、远端提交及原始 source_commit，供云端核对；不能只给一个本地文件路径。

## 边界与截止

凭据留在原 Windows 用户的仓库外 DPAPI 私有文件；Zcode 只用合成数据。私有平台回放如有必要，由原用户下的 Codex 独立执行，不向 Zcode 或云端发送真实值。
不触碰生产 Cookie/ini/组件，不发真实邮件、不注入 WS、不安装 QQ。既有 QQ 已扫码，不再次以未扫码为由停住测试。
整体验收通过前不合并候选、不替换桌面实际 Beta，保留回退与需求书。

最新交接截止为北京时间 **2026-10-25 04:00**：03:40 停止新增产品修改，03:50 前保存报告并暂停跟进，按已授权流程非强制关机。实时核对并保留本机 03:58:58 兜底，不带 `/f`。旧 14:00 截止作废；到期后不恢复过期定时器。云端未修改或验证本机定时器状态。

## 回执与独立验收

在执行者文档中保存新回执并提供：

- 实际接收时间、当前状态（RUNNING / BLOCKED / READY FOR REVIEW），实际模型可用性，不输出密钥。
- 最终完整 HEAD、dirty 状态、每项 PASS/FAIL/未运行、证据目录及阶段 trace。
- 编译与运行退出码、测试总数、产物和源文件 SHA256；不复用旧文件充当新证据。
- 确认缺陷、修复内容、剩余限制；真人扫码与合成事件回放分列。
- 脱敏 GitHub 分支、远端 SHA、原始 source_commit，以及供 Codex 独立复验的具体入口。

只有实际完成并保存上述结果后才能标记任务完成；文档已读、消息已发或工作流存在都不等于验收通过。
