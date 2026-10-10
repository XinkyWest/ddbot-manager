# 文档-证据一致性审计报告（2026-10-10）

- 审计对象：`docs/requirements.md`（230 REQ）、`docs/test-cases.md`（243 TC）、`docs/test-report.md`（7 节）、`docs/development.md`、`docs/debugging-guide.md`、`AGENTS.md` 交接节、`docs/evidence/` 30 个目录（重点：baseline-20261009、round1/round2-20261009、final-20261009、final2-20261010、backup-final-20261010、guidance-20261010d、landing-final-20261010、landing-guidance-20261010、release-20261010、ui-geom-20261010、config-backup-20261010-231029）。
- 审计方式：只读。逐个解析 results.json / manifest.json / probe-result.txt / geometry-shown.json 原始数据并与文档声称比对；用 SHA-256 把 manifest 与当前 `DDbot管理器/*.cs`、`DDBOTManager.exe` 逐一核对；全库凭据模式扫描；脚本参数与文档命令静态比对。未运行被测程序、未联网、未读取用户 ini 内容（只算哈希）。
- 结论先行：**所有硬数字（57/57、18/18、55/55、52/52、21 例 12 失败、230/243、32 项差距）均与证据文件吻合，guidance-20261010d 的 manifest 哈希与当前源码完全一致**——报告测的确实是当前这一版。发现 **12 条文档级不一致/越界**（无一是"伪造通过"性质，全部为数字/路径/措辞同步问题）与 **5 条缺口**。

---

## ① 一致 ✓ 清单（核实通过项）

### A. 数字一致性（results.json / manifest.json 逐项比对）

| 声称（出处） | 证据实测 | 判定 |
|---|---|---|
| baseline「21 例中 12 例失败（日志 6、ZIP 6）」（report §2；development.md §10 表"日志 6 + ZIP 预检 5 + 点前缀 1"） | baseline-20261009/results.json：total=21，failed=12，失败构成 LOG×6 + ZIP×6 | ✓ |
| round1 21/21 | round1-20261009：21/21 | ✓ |
| round2 52/52 | round2-20261009：52/52 | ✓ |
| final 52/52 | final-20261009：52/52 | ✓ |
| 52 例分组「LOG 6、ZIP 11、CFG 5、NET 1、TPL 1、IO 2、SEC 2、INS 5、JOB 6、AUT 2、WSC 7、DWN 4」 | 逐 ID 清点合计恰 52，分组一致 | ✓ |
| §6「隔离回归扩到 55/55，证据 backup-final-20261010」 | backup-final-20261010：55/55（INS-006/007/008 在列） | ✓ |
| §7「隔离回归 57/57，证据 guidance-20261010d」 | guidance-20261010d：57/57（INS-009/010 在列） | ✓ |
| §6/§7「安装落盘探针 18/18」 | landing-final-20261010/sandbox/probe-result.txt 与 landing-guidance-20261010/sandbox/probe-result.txt 各恰 18 行、全 PASS、无 FAIL | ✓ |
| §3.2 保活 PID 28400 → 杀后 24788 | live-run-20261009/home/manager.log L29/L32 逐行吻合 | ✓ |
| §3.3/§3.9 口径「DDBOT 已列出 8 个（CI 共 46 列 6）/NapCat 100·约 500/QQ 6」 | manager.log L35–38 原文一致 | ✓ |
| §3.7「CI-37916867084 安装→保持关闭→回滚（备份版本 未知）→自动启动」 | manager.log L45–69 全链路吻合 | ✓ |
| §3.5「修复前 DDBOT 下拉 1 条/弹窗 28px；修复后 11 条」 | ui-verify-20261009/probe-combo2.json（1 条、540×28）与 ui-verify2-20261009/probe-combo2.json（11 条） | ✓ |
| config 字典 47 键（development.md §4） | Util.cs `Defaults.Items` 实数 47 | ✓ |

### B. 构建身份（manifest 哈希 ↔ 当前源码）

- **guidance-20261010d/manifest.json（§7 结论所依据轮）的 8 个生产源文件 SHA-256 与当前 `DDbot管理器/*.cs` 全部一致**；`build-manifest.txt` 与当前 exe（157e4732…）及源码一致 → **§7 的 57/57 与 18/18 测的确实是当前源码**。
- final2-20261010 / backup-final-20261010 的 Util.cs、Versions.cs 与当前源不同——这是 §7（编号 81）随后又修改源码的必然结果，且其 55 例全部被 57/57 超集在当前源上复跑覆盖，**不构成"报告测的构建不是当前源码"**，但引用这两轮数字时应知道它们对应 10-10 01:06 的中间版本（manifest 已如实记录，可复核）。

### C. 追溯完整性

- `test-cases.md` 实有 **243 个 `### TC-*` 章节**，逐节校验：**243/243 全部含 8 字段**（优先级/关联REQ/执行能力/状态/前置条件/操作步骤/具体预期/证据）且状态**全部为 NOT_RUN，无一预填执行结论**（与文档开篇声明相符）。
- REQ→TC 反向覆盖：**230/230 条 REQ 全部被至少一个 TC 的「关联REQ」引用（覆盖率 100%）**，超出"抽查 30 条"的审计要求；另抽 12 条做语义比对（REQ-LOG-001→TC-LOG-001、REQ-SEC-004→TC-SEC-003/004、REQ-VER-007→TC-VER-007、REQ-QRC-005→TC-QRC-006、REQ-INS-013→TC-INS-013/014、REQ-DWN-004→TC-DWN-004/005、REQ-AUT-007→TC-AUT-005、REQ-WSC-006→TC-WSC-006、REQ-SUB-003→TC-SUB-004/007/009、REQ-TPL-013→TC-TPL-010/TC-WSC-012、REQ-ENV-001→TC-ENV-001、REQ-GUI-006→TC-GUI-007/008），语义全部对题，无凑数映射。
- **TC-INS-027/028/029 ↔ REQ-INS-024/025/026 一一对应且语义吻合**：027=备份进文件夹+目录只留当前版本（REQ-INS-024）、028=单包双变体按勾选（REQ-INS-025）、029=回滚还原语义（REQ-INS-026，另挂 REQ-INS-017 合理）。
- 报告 §4 未执行清单（6 项）与 AGENTS「仍需用户本人参与（本轮未做，不得声称通过）」**逐条一致**。
- 「32 项已知差距」= requirements-reconciliation.md **G01–G32 恰 32 条**；报告列举的 5 个例子（NapCat 退避固定 10 秒/二维码以文件消失判成功/YAML 嵌套键压平/WS 令牌未写 DDBOT 服务端/教程文案不一致）分别命中 G01/G05/G09/G06/G12。
- 报告/AGENTS 明确的历史边界成立：test-cases.md 开篇与 §3 均声明"历史 PASS 不继承"；AGENTS「与历史的边界」明确 2026-10-05 三轮报告不继承。

### D. 声称边界（无越界的证据）

- 报告 §5 明写「交付结论为『本轮范围通过』，**不等同于全部 240 条用例通过**」、M18「**未做真实发信验证**（只有静态证据）」——未把隔离/静态结果说成实机通过。
- development.md §10 明写隔离回归「**不构成全功能验收**：真实 GUI 像素、真实邮件、GitHub 在线数据、扫码、生产机行为均未覆盖」。
- ui-geom-20261010 证据自带 scope 免责声明「synthetic ConfigForm only; not a full application launch or visual acceptance」，与 debugging-guide §2.3 的描述一致——证据方自己先降级了声称。
- requirements-reconciliation.md 明写「静态候选，不保证复现……不把代码推断写成已实测故障」。
- debugging-guide 的 19 个"可断言接缝"（IsGitHubApiUrl/ApplyRequestHeaders/DDBotCacheName/SelectDDBotPackageExe/InstalledVariantFor/BeginInstallJob/DrainLog/ExtractZip/TestFileUsable/FastDownload/RewriteWsClient/ConfirmAndApplyFields/WriteNotifyConf/CacheReady/ValidateBackupDir/PruneBackups/VerClipText/FitVerDropDown/VerMaxLines）**全部在源码中存在**；`RunCheckUpdate` 确为 `private static`（Versions.cs:54），反射桩教程与实际签名一致。

### E. 隐私

- **docs/ 四个 md + evidence 全部文本文件：零命中**——无 gho_/ghp_/github_pat_ 令牌、无 163/QQ 邮箱、无 736719642/3849080455、无 luckycola/WxPusher 凭据、无向日葵识别码。requirements.md 自述"不含真实账号"属实。
- 沙箱 live-run-20261009 的 ini 中 `GithubToken=` 为空 → 与报告 §5「沙箱内产生的真实 Token 已清除」相符。
- config-backup-20261010-231029：位于项目根（**不在交付目录 `DDbot管理器/` 内**；项目根非 git 仓库，无提交风险），**有 backup-manifest.json**（逐文件 SHA-256 + bytes + status，含一条如实记录的 `status: MISSING`）→ 符合"用户主动要求的备份、含凭据属预期"的判定条件。

### F. 可复现性（命令/参数静态核对）

- `run-tests.ps1`：参数 `-OutputDirectory`（Mandatory、目标已存在即抛错）与 AGENTS/development/debugging 三处描述一致；`/main:DDBOTManagerTests.RegressionTests`、`/codepage:65001`、产出 compile.txt/manifest.json/results.json/execution.txt/sandbox 全部属实。
- `build-ui-fixture.ps1 -OutputDirectory`、`capture-dropdown-by-send.ps1`（含 `-ScrollToTopIndex`）、`probe-combobox.ps1`（-ProcessId/-ComboOccurrence/-SettleMs）、`capture-dropdown-scrolled.ps1` 参数均与文档写法一致。
- 报告引用的证据目录 baseline/round1/round2/final/live-run/ui-verify/ui-verify2/ui-geom/backup-final/guidance-20261010d/landing-* /workspace-before.json **全部真实存在**（例外见 ②-7）。

---

## ② 不一致 / 越界（12 条，按严重度排列）

### U1.（最严重）报告对版本更新页按钮的全称断言与自己的证据数据矛盾

- 位置：`docs/test-report.md` §6（L147）；同句复制于 `AGENTS.md` L1151「几何数据核对版本更新页 12 按钮无溢出」。
- 声称：「版本更新页 **12 个按钮均无溢出（right ≤ 298**，页内可用宽 616）」。
- 实际（`docs/evidence/ui-geom-20261010/sandbox/geometry-shown.json`）：版本更新页确为 12 个按钮，但 right 最大 **599**（浏览…=599、安装 QQ=596、登录获取=529、回滚 NapCat=478……），只有**新增的『打开备份文件夹』** right=298。599 ≤ 616，"均无溢出"的**结论**碰巧成立，但括号里的量断言（right ≤ 298）被证据否定 11/12。
- 建议修正文案：「用几何数据核对版本更新页 12 个按钮均无溢出（新增『打开备份文件夹』right=298；12 按钮最大 right=599 ≤ 页内可用宽 616）。」

### U2. test-cases.md §4 用例总览表数字过期（240/26 vs 实际 243/29）

- 位置：`docs/test-cases.md` §4 末行「合计 …… **240**」与「安装、回滚与归档 | TC-INS-001–026 | 26」。
- 实际：正文实有 243 个 TC 章节（含 2026-10-10 补录的 TC-INS-027/028/029）；test-report.md L7 与 AGENTS「文档同步」都写 243。追溯锚点数字在文档内部自相矛盾。
- 建议：合计改 **243**，INS 行改「TC-INS-001–029 | 29」。

### U3. requirements.md 类别表 INS 行过期（023/23 vs 实际 026/26）

- 位置：`docs/requirements.md` 类别表「安装与回滚 | REQ-INS-001～023 | 23」。正文 L22 自称 230 条（227+INS-024~026），§4.8 表也实有 024–026；按类别表合计只有 227。
- 建议：该行改「REQ-INS-001～026 | 26」。

### U4. test-report.md 结论摘要与 §5 口径停在 55/240，未随 §7 更新

- 位置：L9「**55 项**隔离自动回归全部通过」；L125「不等同于全部 **240 条**用例通过」。
- 实际：§7 已把隔离回归升到 57/57（guidance-20261010d）；用例库为 243 条。
- 建议：L9 改「57 项」；L125 改「243 条」。

### U5. AGENTS.md 交接节交付物表保留旧口径（227 条 / 240 条 / 52 项 / 44 键）

- 位置：`AGENTS.md` L1035–1038。
- 实际：同文件 L1156–1159「文档同步」已写 230/243/57、development.md 写 47 键。只读前半部分的下一会话会照抄旧数（本文档的既有使用模式就是"继承最新会话进度"）。
- 建议：交付物表同步为 230/243/57/47，或在该表加一行「数字以 2026-10-10 备份变体轮『文档同步』小节为准」。

### U6. 「新增 AUTO-INS-004」实为编号复用改写，同一 AUTO 编号对应两代不同测试内容

- 位置：report §6（L143）与 AGENTS L1146「新增 `AUTO-INS-004` 单包双变体按勾选安装」。
- 实际：AUTO-INS-004 在 round2/final（52 例）已存在，旧内容是「明确相反变体包拒绝安装」；本轮在 final2 起把它**改写**为「单包含cli+cgo时按勾选安装对应变体」。同编号跨轮异义，历史 results.json 与新 results.json 的同名案例不可比。
- 建议：措辞改为「AUTO-INS-004 改写为单包双变体用例（原『明确相反变体包拒绝安装』由 AUTO-INS-005 的反向断言覆盖）」，或在 report §6 注明编号复用事实。（注：development.md 只对 TC-* 承诺"不重排"，AUTO 编号复用未违反成文规则，故列为措辞问题而非违规。）

### U7. probe-result.txt 引用路径差一级，按文档路径找不到文件

- 位置：report §6 L146、§7 L170；AGENTS L1150/L1176；`DDbot管理器/build-manifest.txt` 末行。
- 声称：`evidence/landing-final-20261010/probe-result.txt`、`evidence/landing-guidance-20261010/probe-result.txt`。
- 实际：两个目录顶层只有 probe.exe 与 sandbox/；文件实际在 `…/sandbox/probe-result.txt`。
- 建议：四处引用统一补 `sandbox/` 一级。

### U8. §3.5 的「11 条」与 §3.3 的「已列出 8 个条目」无换算说明

- 位置：report §3.3（8 条）与 §3.5 表（DDBOT 11 条）。
- 实际：11 = 合成 8 条 + 3 条 100+ 字压力标题（`tests/UiSmokeFixture.cs` L40/L48 自证：「隔离测试数据：11 个 DDBOT 条目（含 3 条 100+ 字标题）」）。两个数字各有硬证据、并非矛盾，但报告未说明，读者会当成数据打架。
- 建议：§3.5 表加注「11 = 合成 8 条真实形态条目 + 3 条超长压力条目（F-DRAW 约定）」。

### U9. 「用户真实 ini SHA-256 未变」缺时间边界，当前 ini 已变且无变更记录

- 位置：report §3.7 L91「全程 `ddbot-manager.ini`（真实目录）SHA-256 未变」、§5 L124；AGENTS「与历史的边界」。
- 实际：`workspace-before.json` 记录起点哈希 2638836c…（1047 字节）；当前 `DDbot管理器/ddbot-manager.ini` = 109ca07a…（1315 字节），config-backup（10-10 23:10）备份的也是 109ca07a。该声称在 10-09/10 轮证据窗口内成立；之后 ini 被合法改动（新增 GithubToken/DDBotVariant 等键），但**没有任何文档记录这次变化的时间与原因**（推测为用户本人 Device Flow 登录 + 程序写回，无证据佐证）。
- 建议：在 test-report.md §5 或 AGENTS 补一行「ini 未变声称仅覆盖 2026-10-09~10 轮；10-10 晚 ini 因（用户登录/配置）变更，快照见 config-backup-20261010-231029/backup-manifest.json」。

### U10. 部署说明与现实漂移 + evidence 根目录有一份无来源记录的裸 exe

- 位置：report §6 L149「旧文件保留在同目录」；`docs/evidence/legacy-build-20261010.exe`。
- 实际：`DDbot管理器/` 下已无 `DDBOTManager_running-20261010-0002.exe`；evidence 根有一枚未经任何 manifest/哈希记录的 exe（ef27e531…，既不等于 workspace-before 的旧 exe e7c7d4d3…，也不等于当前 exe 157e4732…），来源未记录。孤例不致误判，但破坏了 evidence 目录"每个文件可溯源"的成色。
- 建议：补一行说明（对应哪次构建、何时移入），或在下次清理时删除并在报告注明。

### U11. §6「同轮未做：真实 GitHub/NapCat 下载与安装……仍按 §4 记为未执行」与 §3.7 表述有张力

- 位置：report §6 L151 对照 §3.7。
- 实际：§3.7（10-09 轮）已实做真实 GitHub 下载 25MB→安装→回滚；§6 说"真实 GitHub 下载与安装"未执行、按 §4 记未执行——但 §4 并未列"真实 DDBOT 下载安装"（§4 只列 NapCat/QQ 真实安装）。本意应是"§6 探针本轮未重做真实下载（用预置缓存）"，措辞越界扩大了"未做"范围。
- 建议：改为「本轮探针未重做真实下载与安装（预置缓存替代）；真实下载链路的上一次实机证据见 §3.7」。

### U12.（轻微/观察项）中间失败轮未在报告叙事中提及

- 位置：`docs/evidence/guidance-20261010/`（compileExit=1，CS0103）与 `guidance-20261010c/`（56/57，AUTO-INS-010 FAIL：「空主目录的备份目录校验未给出引导」）。
- 实际：报告 §7 只引用最终 guidance-20261010d。失败中间轮被完整保留（审计链完整，值得肯定），不算隐瞒；但 debugging-guide §4 自己立的规矩「任何失败都要有可见路径」，报告叙事层面补一句更完整。
- 建议：§7 末尾加注「此前两次中间轮（compile 失败、AUTO-INS-010 FAIL）已修复，证据保留在 guidance-20261010{,c}」。

---

## ③ 缺口（该记未记）

1. **landing-* 探针证据无 manifest.json**：回归轮有全量源码哈希清单，探针轮（landing-final / landing-guidance）只有 probe.exe 二进制与时间戳。probe 与回归在同一时间窗构建（10-10 11:44 与 guidance-20261010d 同批），来源可信，但建议 probe 脚本也落一份输入源码 SHA-256 清单，使 18/18 与 57/57 同等可溯源。
2. **真实 ini 的 10-10 晚变更无记录**（见 U9）。
3. **legacy-build-20261010.exe 无来源记录**（见 U10）。
4. **§3.7 的「25.5MB」下载体积无日志对应行**：manager.log 只有「下载中（流式，实时显示进度）」，体积数字只能靠 DDMdownload 缓存文件反推。建议证据里留一行 size/Content-Length 记录。
5. **「13+5 项」的分解口径未展开**：L9 摘要出现「13+5 项安装/回滚落盘实机验证」，正文与 probe-result 18 条目之间没有 13/5 分组映射。建议在 §6 标注 13=安装段、5=回滚段（或按实际分组改写）。

## 隐私边界补充点名（非 docs/、非 config-backup 的两处例外）

- `DDbot管理器/ddbot-manager.ini` 含真实 `GithubToken=gho_…`（其余凭据键也在）。AGENTS.md 已明示「含真实凭据，不要删除、不要提交仓库」——属已知安排，但它与开源交付物**同目录**，打包/复制目录时最易误带。建议在 README 的分发清单里显式写「ddbot-manager.ini 不随分发」，发布脚本加排除。
- `AGENTS.md` L504–508 明文保留全套真实凭据（luckycola uid/appKey、163 授权码、收件 QQ 号、WxPusher token、向日葵识别码）。AGENTS.md 若随仓库/交付物外发即泄露。当前项目根非 git 仓库，无实际外泄动作；建议将凭据档迁出 AGENTS.md（如并入 config-backup 的受控位置）并在 AGENTS.md 留指针。

---

## 总判定

- 不一致/越界：**12 条**（U1 最严重；U2–U5 为追溯锚点数字过期；U6–U8 为措辞/说明缺口；U9–U11 为声称时间边界与范围；U12 轻微观察）。
- 缺口：5 条（均不推翻现有结论）。
- **判定：需修文档（小修），不需要重跑任何测试。** 代码与证据链本身扎实——全部声称的硬数字可复核、测的构建经 manifest 哈希证实就是当前源码、243 TC 与 230 REQ 追溯闭环成立、隐私在 docs/ 内干净。上述 12 条全部是文档同步/措辞层面的确定性修订（约 1~2 小时工作量），修完即可达到"文档=证据"的可交付状态。
