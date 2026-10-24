# 交给本地 Windows 会话的接续指令

云端能读取本地会话记录，但当前不能读取 Windows 磁盘、执行 Windows 桌面操作或恢复本机定时器。
下文可整段交给原本地会话。它包含已授权的提交、同步、测试与技能接续，无需重新整理需求。

---

继续 DDManager Beta。本次用户要求把必要的提交、同步、测试与技能一起完成。

用户还要求本地代为处理云环境“配置安装说明”页面：先按 `docs/ZCODE-NEXT-TESTS-20261024.md` 中的“本地 Codex 先处理云环境配置页面”完成核对、下一步、保存与发布，再交给原 Zcode 继续测试。用户无需手工填写或理解安装脚本和启动说明。

先读本机 `docs/beta-remote-handoff-20261024.md`、最新 AGENTS.md 和状态 JSON，核对当前时间。
交接的候选为 `5f64bf339cb5781aeec40cd300190d1ec492b38a`，产品为
`a47a2c39c12f327ebb4cda494f0b42257f878be0`；如果本地已有更新，先核实差异并选择明确的完整 SHA。
不要将未提交夹具混入精确验收，不改写执行者 worktree。

云端已经准备 `XinkyWest/ddbot-manager-beta` 的
`codex/beta-cloud-workflow-20261024` 分支，包含：

- `AGENTS.md` 和 `.agents/skills/ddbot-beta-workflow/SKILL.md`；
- `tools/export_candidate.py` 精确提交导出器及测试；
- `tools/cloud` 的安装、构建、回归与界面检查；
- Windows 完整回归和安装/下载探针的 GitHub Actions。

在新的临时目录克隆此分支，读取技能和文档。不要直接向原始本机仓库添加远端并推送历史。
使用该分支中的 Python 导出器，只读执行者 Git 提交，例如：

```powershell
python tools/export_candidate.py `
  --source-repo "$env:USERPROFILE/.codex/worktrees/ddmanager-zcode/DDManager" `
  --commit 5f64bf339cb5781aeec40cd300190d1ec492b38a `
  --output <不存在的新ZIP路径>
```

导出器读取提交 blob，不读取工作目录，保留二进制与换行。它输出 `src` 布局及
`docs/candidate-source.json` 的原始 SHA/逐文件 SHA256/NOT ACCEPTED 状态。
只带源码、测试、四个头像和列出的已提交文档；未跟踪交接文档不会被自动读取。
缺失可选文档会列在清单中，需独立核对；不要假称已经同步。

对导出内容做脱敏复核：有限的凭据模式扫描不能代替审查。不能包含真实 Cookie/ini/YAML、
数据库、日志、DPAPI 文件或原始 Git 历史。凭据留在原 Windows 用户的私有测试沙箱。

在刚创建的、确认干净的脱敏库临时克隆中，新建
`codex/beta-candidate-5f64-not-accepted` 调试分支。只在这个新克隆里移除旧的 tracked `src`，
核验 ZIP 路径和清单哈希后放入新 `src` 与选定文档，保留新技能/工具/CI。
检查 diff，提交带 Tool/Model/Task/Evidence 的源码快照并推送该调试分支。
这次授权包含必要的脱敏调试分支同步；不代表整体验收通过、合并 main 或部署授权。

随后由云端获取调试分支，核对 `candidate-source.json` 和实际源码，适配其构建清单，
再跑对应测试。原 Windows 继续完成 R17：完整 `MainForm(false)` 的首启是/否/X、
缺组件防重复、错页提示、所有教程 flag 恢复、DeviceFlow 成功/取消/保存失败/旧代次、
多窗互锁，以及两自动开关四组合的真实点击和读盘。

先复现教程停 Idle 与树遍历阻塞位置。不要把 TutorialStep=7 当作已证根因；记录不含凭据的
ScriptDir、IniPath、Onboarded、TutorialStep、Shown 与选项事件。保留阶段 trace 和有界退出。
在最终精确候选上重新独立全量、安装回滚、相关代次负例和 production-v2，结果用新目录。
历史 180/180 不能消除 production T5b 的未决结果，不删断言、不覆盖旧证据。

实现优先使用用户已有的 Zcode，Codex 作独立验收；不要用 Codex 子代理替代该执行者。
不购买、不绕限流，不再次索要真实扫码或把已扫码 QQ 说成未扫码。
完整验收前不改桌面实际 Beta、生产配置或组件，不发真实邮件、不注入 WS、不安装 QQ。

最后核对本机当前定时器和一次性关机兜底；交接快照中的状态不是实时状态。
遵守最新有效截止，旧的 14:00 已作废；本交接记录的是北京时间 2026-10-25 04:00。
到期前保存报告、暂停跟进，按已授权流程非强制关机，不带 `/f`。
云端不能替本地执行或证明这些动作。新会话若已过该截止，不恢复过期定时器。

最终交付需明确：本轮实际通过、失败、未运行与真人未测项；没有证据不宣称已完成。
