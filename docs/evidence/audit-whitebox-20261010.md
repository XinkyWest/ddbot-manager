# 白盒审计报告 — 备份/回滚/缓存（REQ-INS-024~026、REQ-DWN、REQ-SEC）

- 日期：2026-10-10
- 审计方式：纯只读白盒（读源码 + docs/requirements.md，未运行程序、未联网、未触碰用户 ini/组件目录）
- 审计对象：`DDbot管理器\Util.cs`、`Versions.cs`、`Net.cs`、`Main.cs`、`ConfigForm.cs`（备份/回滚/缓存相关路径）
- 结论：**确认缺陷 5 条**（2 条致命、1 条中高、1 条中低、1 条低），另有 10 项核实无问题（含 6 个重点怀疑点的裁定）。

---

## 缺陷清单（按严重度排序）

### D1【致命】DDBOT 安装在缓存缺失时直接中止——下载分支永不可达，主流程瘫痪

- 位置：`Versions.cs:865-881`（DDInstallThread）+ `Util.cs:962-977`（CacheReady 的契约）
- 代码事实：
  - `CacheReady` 在 `!File.Exists(zip) || Length <= 1MB` 时返回 **false**，guidance=「缓存的 zip 尚未下载或为半截文件…需要重新下载」（Util.cs:965-970）。
  - DDInstallThread 把 false 当致命错误：`if (!Util.CacheReady(zip, ...)) { G.Log(...); return; }`（Versions.cs:867-872）。
  - 因此「跳过下载」之后的 else 下载分支（Versions.cs:875-881，含 DownloadResilient/MD5 校验）**只在缓存已存在时才可能执行——而那时根本不需要下载**，实际不可达。
- 触发条件：任何一次 DDBOT 全新安装或升级（缓存文件名 = `DDBOT_<tag>_<variant>_<urlhash>.zip`，新版本必然没有对应缓存）。UI 侧（StartDDBotInstall，Versions.cs:613-654）无预下载步骤，确认对话框照常通过后线程内直接 return。
- 影响：DDBOT 安装/升级功能整体失效；日志还误导用户「可点『清除已下载内容』…重试」（清了也没用）。直接违反 REQ-DWN-003/012 与安装主流程。用户点一次安装就 100% 复现。
- 对照：NapInstallThread 是**正确范式**——只在 `File.Exists(zip) && Length > 1MB` 时才调 CacheReady，否则走下载（Versions.cs:1173-1188）。
- 最小修法：把 DDInstallThread:867-881 改成与 NapInstallThread 相同的条件结构（缓存存在且 >1MB 才做 CacheReady 可用性检查，检查失败才 return；否则继续走既有 DownloadResilient 下载分支）。

### D2【致命】NapCat 的备份是「目录」，而 ListBackups/PruneBackups 只枚举「文件」——回滚永远找不到新式备份 + 备份永不清理（怀疑点 4，证实）

- 位置：`Util.cs:933`（ListBackups 用 `Directory.GetFiles`）、`Util.cs:908`（PruneBackups 同样）、`Versions.cs:1300`（StartNapCatRollback）、`Versions.cs:1167+1206`（NapInstallThread 用 robocopy 生成目录备份）、`ConfigForm.cs:1014-1016`
- 代码事实：
  - NapCat 备份形态 = `DDMbackup\NapCat\NapCat_<时间戳>_<tag>` **目录**（NapInstallThread:1167 拼名、:1206 robocopy /E 落地），并通过 AppendBackupRecord 记入 备份记录.txt（:1213）。
  - `Directory.GetFiles` 只返回文件、不返回子目录 → `ListBackups("NapCat")` 恒为空（唯一的文件 备份记录.txt 又被 RemoveAll 排除）。
  - StartNapCatRollback:1300 `Util.ListBackups("NapCat").Where(Directory.Exists)` —— 作者显然预期列表里有目录，实际一个都没有 → 永远落到旧版兼容分支 `napcatDir + ".bak"`（:1307），新式备份时代该分支不存在 → 报「没有可用备份——备份文件夹 …为空」。
- 三个连带后果：
  1. **REQ-INS-026 对 NapCat 完全失效**：装过新版后点「回滚 NapCat」必然失败（备份明明就在文件夹里）。
  2. **PruneBackups("NapCat", keep=1) 永不删除任何目录**（:1214、:1340）——每次安装/回滚新增一个几百 MB 的目录（`NapCat_*` + `回滚前_*`，:1323），在余 20G 的 2G 内存服务器上无限累积，违反 REQ-INS-024 的保留份数约束。
  3. 「打开备份文件夹」日志永远显示「NapCat 0 份」（ConfigForm.cs:1015），进一步误导。
- 修法时的两个坑（一并处理，否则修了还错）：
  - **选「最新」不能再用全列表字典序取末位**：`NapCat_`（'N'=0x4E）与 `回滚前_`（'回'=0x56DE）跨前缀按 Ordinal 排序时全部 `NapCat_*` 恒排在全部 `回滚前_*` 之前，与时间戳无关；取 `dirs[last]` 会把更旧的 `回滚前_`（回滚前被换下的坏目录）当成"最新备份"还原。应从名字解析 `\d{8}-\d{6}` 时间戳按时间取最新。
  - **PruneBackups 改枚举目录后**，若把 `回滚前_*` 也计入 keep=1，会把刚从备份还原出来的 `NapCat_*` 删掉、独留坏目录。`NapCat_*` 与 `回滚前_*` 应分开计数/清理（或 `回滚前_*` 不计入自动清理，交由用户经「打开备份文件夹」处置）。
  - ListBackups 若同时改为 `GetFileSystemEntries`（文件+目录），StartDDBotRollback 侧需过滤只取时间戳前缀**文件**（见 D3），避免把子目录当 DDBOT 备份候选。

### D3【中高】回滚「最新一份」的选择会被备份目录里的杂牌文件污染——可把非程序文件当备份还原，并删光真程序

- 位置：`Versions.cs:1016-1027`（取 `list[list.Count-1]` + `IndexOf('_')` 解析原名）、`Util.cs:927-939`（ListBackups 不过滤时间戳格式）
- 代码事实：ListBackups 返回目录内**全部文件**（只排除 备份记录.txt），按 Ordinal 排序后回滚取**末位**当最新。真备份名以时间戳开头（'2'=0x32），而 `desktop.ini`、用户手放的 zip/txt、任何首字符 > '2' 的文件（字母、汉字、下划线等几乎一切）都排在所有真备份之后 → 被当成「最新备份」。
- 触发条件：备份目录里出现任何非 `yyyyMMdd-HHmmss_` 命名的文件。`desktop.ini`（用户在资源管理器里自定义过文件夹图标/视图时 Windows 自动生成）即可触发；用户「往备份文件夹里塞了个旧 exe/压缩包」更直接。
- 影响（以 desktop.ini 为例）：`IndexOf('_')` 无下划线 → 原名=「desktop.ini」→ File.Copy 把它当备份还原进组件目录，随后「删除其它版本程序」循环（Versions.cs:1079-1083）把**真正的 DDBOT exe 全部删掉**，`DDBotInstalledExe` 被写成 desktop.ini → DDBOT 无法启动，需手工修复。违反 REQ-INS-026「取最新一份还原」。
- 最小修法：ListBackups（或两个回滚入口）过滤候选：仅接受 `^\d{8}-\d{6}_` 前缀的条目（NapCat 侧再按 D2 限定目录）。顺带把非时间戳杂项在日志里提示「已忽略 N 个非备份文件」。

### D4【中低】ValidateBackupDir 的「主目录=组件目录」守卫是死代码——主目录被误设为组件目录时备份悄悄落进组件目录，NapCat 回滚必卡死

- 位置：`Util.cs:835-848`；关联 `Versions.cs:1163-1165`、`Versions.cs:1325`
- 代码事实：守卫条件为 `comp.StartsWith(home.TrimEnd('\\','/') + "\\") && string.Equals(home.TrimEnd, comp.TrimEnd)` —— **两条自相矛盾**：comp==home 时第一条为假；comp 以 home+"\" 开头时第二条为假。永远不成立，注释宣称的防护（「主目录被误设成组件目录时备份会落进组件目录内部」）从不触发。
- 触发条件：用户把 ManagerHome 设成组件目录本身（如 `...\NapCat`）。此时 GetBackupRoot → `<NapCat目录>\DDMbackup`，备份落进组件目录内部（违反 REQ-INS-024）；NapInstallThread:1163 的守卫只查**反方向**（napcatDir 在 bakRoot 内），查不到这种情况；NapCat 回滚时 `Directory.Move(napcatDir → 其自己的子目录 回滚前_*)` 必抛 IOException，报错被归因为「可能被占用」（Versions.cs:1326-1330），误导排错。DDInstallThread 则完全无守卫（Versions.cs:916）。
- 最小修法：把组件目录传进校验，检查 `bakRoot` 是否位于组件目录之内（或 `Path.GetFileName(home)==组件名`）；命中即给中文引导。同时删掉现在的矛盾条件。

### D5【低】QQInstallThread 未接入 CacheReady——占用缓存被直接删除重下（300MB），完整性校验仅剩体积阈值

- 位置：`Versions.cs:1419-1434`（QQInstallThread）；对照 `Util.cs:953-977`
- 代码事实：QQ 缓存命中判定仍是旧逻辑 `File.Exists && >30MB` + `TestFileUsable`，未用统一的 CacheReady。差异：
  - 缓存被占用时不做「等 3 秒重试」，直接 `File.Delete` 删掉用户 300MB 安装包重新下载（失败则再下），而 DDBOT/NapCat 路径会等待重试并给中文引导；
  - 引导文案/日志口径与其它组件不一致；
  - 完整性仅有体积阈值（REQ-DWN-009 明言阈值「只能辅助筛查」）——但 QQ 官方包无公开校验和，此项属可接受的现实约束。
- 缓解事实：FastDownload 是 .part 原子落盘（Net.cs:36-80），新代码**不会**再产生 >30MB 的半截 exe（怀疑点 3 前半的结论），故仅旧版本遗留文件或外部放置文件可能误判，实际风险低。
- 最小修法：把 QQInstallThread 缓存命中分支改为「TestFileUsable 失败 → 复用 CacheReady 的等待重试语义（或至少先等 3 秒再删）」，删除前日志明示将重新下载 300MB。

---

## 附带记录（不计入缺陷的边缘项）

- **BackupFileName 同秒碰撞**（怀疑点 1 前半）：时间戳精确到秒 + 60 字符截断理论可撞名，但现调用点安装循环内文件名唯一、BeginInstallJob 对同组件串行、不同组件备份目录不同，**无现实触发路径**；仅「两个 >60 字符且前 60 字节相同的 exe 同秒备份」这一理论边缘。后果（File.Move 抛错→安装中止、部分 exe 已入备份）可经回滚恢复。建议顺手在 File.Move 前做 `dest 存在则加 (2)` 去重。
- **REQ-INS-025 边缘**：单文件且无变体标识 + 勾 CGO 时，`InstalledVariantFor` 按期望值记 "cgo"（Versions.cs:842-848）且无「包内没有该变体」说明（SelectDDBotPackageExe 仅对带标识单文件给说明）——与「按实际落盘文件记录 + 说明」有出入，建议对无标识单文件记 "cli"（真实形态约定）并补一句日志。
- **NapCat 回滚版本号双源不一致**：日志用备份记录版本（bakRecordVer，Versions.cs:1341），配置回写却用 `NapCatBackupVersion`（:1369），两源失配时日志与实际版本不符。小事，修 D2 时顺带统一。

## 核实过的无问题项

1. **FastDownload .part 原子落盘**（Net.cs:36-80）：part 写入→完成后 File.Replace/Move；取消/异常删 part；QQ 与 DDBOT/NapCat 同走此路径 → 半截文件不会冒充缓存（REQ-DWN-003 ✓，怀疑点 3 前半 ✓）。
2. **同名还原解析**（怀疑点 2 前半）：时间戳段 `yyyyMMdd-HHmmss` 不含下划线 → `IndexOf('_')` 取到的第一个下划线必是分隔符，原名含多个下划线（如 `DDBOT_windows_amd64.exe`）还原正确（Versions.cs:1023-1026 ✓）。
3. **记录-文件一致性**（怀疑点 1 后半）：PruneBackups 删文件不清 备份记录.txt，但回滚只按**实际存在**的文件列表选取，记录仅用于展示版本号，失配时回落 `DDBotBackupVersion`/「未知」→ 不会指向已删文件还原 ✓。
4. **CacheReady 3 秒等待**：仅 DDInstallThread/NapInstallThread 后台线程调用，不卡 UI ✓；<1MB 阈值对 DDBOT(8-24MB)/NapCat(28MB) 不会误伤正常包 ✓。
5. **ValidateBackupDir 失败早退**：DDInstallThread:918-923 / NapInstallThread:1156-1161 的 return 均在 try 内，finally 清 temp + FinishInstallJob → 作业状态正常回收；校验发生在**杀进程之前**（Versions.cs:918 vs :926）→ 不会先杀后弃；HoldDDBot 仅成功路径置位（:963），ApplyFinishedInstallJobs 消费（Util.cs:206-228）、Main.cs:616-650/:769 解除 → 不会卡死（怀疑点 5 ✓）。
6. **中文/空格路径**（怀疑点 6）：RunRobocopy 对 src/dst 加引号（Versions.cs:1274）；`cmd /c "bat"` 加引号（:1239）；.NET 文件 API 原生 Unicode；BackupFileName 的清洗正则含 `|`（Util.cs:857），记录行 split('|') 不会被注入 ✓。
7. **REQ-INS-025 主路径**：双 exe 包按复选框精确选变体、缺变体改装带日志说明、单包正常解压（Versions.cs:803-834）✓（边缘见附带记录）。
8. **REQ-INS-024 入口**：「打开备份文件夹」按钮存在且指向 DDMbackup（ConfigForm.cs:268-276、1002-1019）✓（计数口径受 D2 影响除外）。
9. **隐私（REQ-SEC-001/002）**：备份记录.txt 仅含 时间戳|版本|文件名；BackupFileName 只含程序名；下载/备份/回滚日志不含凭据、QQ 号、Token；备份名清洗过非法字符 ✓。
10. **保留份数与回退**：keep 从 ini 读取、坏值回落默认（DDBOT 3 / NapCat 1，Versions.cs:924、1166）✓（文件型备份实际生效；NapCat 目录型失效即 D2）。

## 重点怀疑点裁定汇总

| 怀疑点 | 裁定 |
|---|---|
| 1 同秒备份名碰撞 / 记录指向已删文件 | 无现实碰撞路径（见附带记录）；记录失配仅影响版本号展示，不影响还原安全 ✓ |
| 2 截断碰撞 / 多下划线还原名 / 杂牌文件 | 多下划线还原正确 ✓；杂牌文件污染「最新备份」选取 **成立（D3）**；截断碰撞仅理论边缘 |
| 3 CacheReady 3 秒 / 1MB 阈值 / QQ 路径 | 3 秒在后台线程 ✓、阈值合理 ✓；**QQ 未接 CacheReady（D5，低）**；另发现 CacheReady 在 DDInstallThread 被误用致下载不可达（**D1，致命**） |
| 4 ListBackups 对目录备份失效 | **证实（D2，致命）**：Directory.GetFiles 只返回文件，NapCat 目录备份对列表/清理/回滚三处全部不可见 |
| 5 ValidateBackupDir 失败后的收尾 | finally 完整、不卡 Hold ✓（守卫本身是死代码 → D4） |
| 6 中文/空格路径与 robocopy 引号 | 引号齐全、Unicode 安全 ✓ |
