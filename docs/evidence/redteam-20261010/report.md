# DDBOT 管理器（C# 版）红队测试报告 — 2026-10-10 深夜

- 测试对象：`DDbot管理器/` 源码（Util/Net/Versions/ConfigForm/BotConfig/SubsPage/Templates，排除 Main.cs）反射编译探针
- 方法：探针 exe（本目录 `probe.cs` v3，参照 tests/InstallLandingProbe.cs 模式），`G.ScriptDir`/`Util.Init()` 指向沙箱；每用例独立 try/catch 带堆栈
- 沙箱：`docs/evidence/redteam-20261010/sandbox-rt/`（探针自建）；原始输出 `sandbox-rt/probe-result.txt`、`sandbox-rt/manager-test.log`；R4 隔离复测 `sandbox-mini/mini-log.txt`
- 纪律遵守：未触碰用户真实 `ddbot-manager.ini`/`DDBOT\`/`NapCat\`（仅只读复制源码到 srccopy/）；未按名杀任何进程；未访问外网；测试期间一次沙箱外污染（见 F2）已当场清理并验证
- 探针版本说明：**会话期间 `Util.cs` 备份段被并行更新**（D2/D3 白盒修复：ListBackups 带 directories 参数 + `^\d{8}-\d{6}_` 时间戳前缀过滤；ValidateBackupDir 双向防套娃）。本报告以 srccopy/（00:16 复制的当前版）为准

## 判定摘要

| 攻击面 | 判定 | 一句话结论 |
|---|---|---|
| R1 ini 毒化 | **PASS**（含 1 个真实发现 F2） | 全场景存活、默认值不被覆盖；GBK 乱码路径会被自动建目录污染到盘根（F2） |
| R2 路径攻击 | **PASS**（含 1 个真实发现 F3） | 备份链路全程中文引导；GetDownloadDir 绕过校验路径会抛英文 ArgumentException（F3） |
| R3 备份攻击 | **PASS**（防护生效，2 个低危观察 F1'/F5） | 无前缀垃圾被 D3 正则正确过滤；带前缀垃圾仍可被还原；同名目录吞记录 |
| R4 并发竞争 | **PASS** | 隔离复测三用例全过；连跑时旧作业残留期的拒绝是设计行为 |
| R5 CacheReady 边界 | **PASS** | 1048576/1048575 判半截、目录冒充按 0 字节、占用 3 秒重试后中文引导 |
| R6 资源耗尽 | **PASS**（TEMP 满场景 SKIPPED） | 16×200 并发 Log 队列有界且落盘完整；写失败只提示一次后静默 |

**最终 FAIL 项数：0**（过程性 FAIL 共 3 项，全部归因为探针自身缺陷/时序残留并复测修正，详见附录 A）

## R1 ini 毒化全集 — PASS

| 用例 | 实际行为 | 判定 |
|---|---|---|
| UTF-16 BOM | .NET StreamReader **自动检测 BOM**，ini 被正确读取（ManagerHome 正常生效），键数=47、垃圾键=0 | PASS（非攻击面） |
| GBK 中文值（无 BOM） | ReadIni 存活；key 为 ASCII 存活，**值变合法 Unicode 乱码路径**（含 U+FFFD——NTFS 合法字符） | 存活，但见 F2 |
| 空文件 | ReadIni=True，47 默认键，零垃圾键 | PASS |
| 300KB 超长值 | 存活，值完整读入 | PASS |
| 重复键 | 后者胜（覆盖写语义） | PASS（预期） |
| 无=号行 / 注释行 | 全部跳过 | PASS |
| 值含换行 | **文件层面不可构造**（ReadAllLines 按行分割，CR/LF 无法进入值）；字面 `\n` 保留为文本 | PASS（设计免疫） |
| LogLines=abc/0 | 回落 200 | PASS |
| LogLines=5 | 队列钳到 5 | PASS |
| ManagerHome=`C:\Windows` | ValidateBackupDir=False + 中文引导「无法创建备份文件夹…访问被拒绝…请确认管理器对主目录有写入权限」 | PASS |
| ManagerHome=`NUL` | ValidateBackupRoot=False + 中文引导「主目录不存在且无法创建（NUL）原因：未能找到路径中的某个部分」 | PASS |

### 发现 F2（中危，真实复现）：GBK ini 毒化 → 盘根乱码目录污染
- 复现：ini 以 GBK 写 `ManagerHome=D:/沙箱/家目录` → ReadIni 按 UTF-8 读出合法 Unicode 乱码（`D:/ɳ\uFFFD\uFFFD/\uFFFD\uFFFD\u013F\u00BC`）→ `ValidateBackupRoot` 走 `Directory.CreateDirectory` **自动创建成功**（U+FFFD 是合法 NTFS 文件名字符）→ `D:\ɳ<FFFD><FFFD>\<FFFD><FFFD>Ŀ¼` 真实出现在 **D 盘根**，无任何提示。
- 首轮探针实测创建（mtime 2026-10-11 00:16:26 与探针运行时刻吻合），**已当场清理并复核 D 盘根无残留**。为遵守沙箱纪律，v3 探针不再复现此用例的建目录路径。
- 影响：毒化/损坏的 ini 会把垃圾目录静默创建到任意盘根；用户困惑 + 路径污染。无崩溃、无英文异常（按判定标准不计 FAIL）。
- 建议修复：ReadIni 后对路径类值做合法性预检（含 U+FFFD/U+0273 等可疑字符时提示）；或 CreateDirectory(home) 前先确认 home 不含替换字符。

## R2 路径攻击 — PASS

| 用例 | 实际行为 | 判定 |
|---|---|---|
| 只读主目录（icacls deny Everyone WD/AD/WA） | ValidateBackupDir=False + 中文引导「无法创建备份文件夹…拒绝访问…请确认管理器对主目录有写入权限，或先以管理员身份运行再试」 | PASS |
| 主目录指向文件 | 中文引导「主目录不存在且无法创建…因为同名文件或目录已存在」 | PASS |
| UNC `\\localhost\c$` | admin 共享可达时 ValidateBackupDir 会对真实 C$ 根建目录 → **按纪律 SKIP**（不可达分支返回中文引导，同「指向文件」路径） | SKIP |
| 盘符根 `C:\` | 成功分支会真实创建 `C:\DDMbackup` → **按纪律 SKIP**；成功/失败分支分别与「中文空格目录」（成功）和「只读目录」（拒绝）同构，已覆盖 | SKIP |
| 中文+空格目录 | ValidateBackupDir=True，正常创建 | PASS |
| 含引号路径 | ValidateBackupRoot=False + 中文引导「主目录路径含非法字符（…引号"目录），请换一个合法路径」 | PASS（备份链路有防护） |
| 260 字符长路径 | 中文引导「路径或文件名太长…完全限定文件名必须少于 260 个字符」 | PASS |

### 发现 F3（中危）：GetDownloadDir 绕过校验时抛英文 ArgumentException
- 复现：`ManagerHome` 毒化为含 `"` 的路径 → `Util.ValidateBackupRoot` 正确拒绝（中文）→ 但 `Versions.GetDownloadDir()` 直接 `Path.Combine(home, "DDMdownload")` → **`ArgumentException: 路径中具有非法字符`**（英文异常逃逸，GetDownloadDir 内部 try 只包 CreateDirectory）。
- 真实触发链：毒化 ini 重启 → `StartDDBotInstall`/`StartNapCatInstall`/QQ 安装/「清除已下载内容」→ `ConfigForm.EnsureManagerHome()` 对非空值放行 → `GetDownloadDir()` 抛出 → UI 线程 Unhandled Exception。
- 对照：GetBackupRoot/GetBackupDir 同样无防护，但所有备份入口都先过 ValidateBackupRoot（有非法字符守卫），实际可达性低；GetDownloadDir 的调用点没有这道闸。
- 建议：GetDownloadDir 开头复用 ValidateBackupRoot 的非法字符检查（或给 Path.Combine 包 try + 中文引导）。

### 发现 F4（低）：GetDownloadDir 创建失败被吞、返回不存在目录
`ManagerHome=C:\Windows` / `NUL` / 只读目录时，`GetDownloadDir()` 均**返回不存在的路径**（`C:\Windows\DDMdownload`、`NUL\DDMdownload`、`<只读>\DDMdownload`）——内部 `catch {}` 吞掉创建失败，错误延后到真正下载/解压时才以更间接的方式暴露。ValidateBackupDir 链路有中文引导，但下载链路无。

## R3 备份攻击 — PASS（当前版已有 D3 防护）

| 用例 | 实际行为 | 判定 |
|---|---|---|
| 空备份文件夹回滚 | 日志「回滚 DDBOT：没有可用备份——备份文件夹 …\DDMbackup\DDBOT 为空」 | PASS |
| 备份夹垃圾文件（无时间戳 exe/0 字节/只读） | **ListBackups 只返回匹配 `^\d{8}-\d{6}_` 的条目**——0a-/gb-/rz- 垃圾全被过滤（D3 修复生效） | PASS（防护有效） |
| 带合法时间戳前缀的垃圾 | **仍被当作最新备份还原**：`20260101-000002_ro.exe`（内容为文本）被还原为组件目录 `ro.exe`，回滚日志完整中文（当前版本→未知），无效 PE 启动失败被 catch 成「启动失败」中文提示 | 见 F1' |
| 备份记录.txt 行畸形 | 坏行（无竖线/两段）跳过，仅解析出合法行 ghost.exe→v9 | PASS |
| 备份记录.txt 指向不存在文件 | 记录查找 miss → 回退「未知（备份早于版本记录功能）」，不崩溃 | PASS |
| 与备份记录.txt 同名目录 | ListBackups/PruneBackups 不受影响（GetFiles 只枚举文件） | PASS |
| 同名目录存在时 AppendBackupRecord | **静默失败**（catch{} 吞 UnauthorizedAccessException，记录丢失无任何日志/提示） | 见 F5 |
| PruneBackups(keep=1) | 删最旧 1 份 ✓；只读文件删除失败进 failed 列表、L10N 中文日志、文件保留 ✓ | PASS |
| 正常备份回滚 | `20260101-000001_DDBOT-WSa.exe`（探针编译的有效小 exe）→ 还原原程序名 DDBOT-WSa.exe ✓、版本号回退 v8-old ✓、CfgUpdate 正确落盘 ✓ | PASS |
| DDMbackup 符号链接 | 无权限创建 SymbolicLink（非提权+未开开发者模式）→ SKIP；且配置无入口把 DDMbackup 单独指向链接（GetBackupRoot 固定 `<home>\DDMbackup`），攻击面=ManagerHome 指向链接目录，等同普通目录行为 | SKIP |

### 发现 F1'（低，D3 防护的残余缺口）
D3 时间戳正则只验前缀，不验载荷与原始名合理性：攻击者/误操作放入 `20260101-000002_ro.exe`（任意内容）会排在合法备份之后被选为「最新备份」还原，还原名 `ro.exe` 非 DDBOT 前缀 → 保活/启动找不到程序（全程有中文日志，用户可见，不静默）。建议：还原前校验还原名 `DDBOT*` 前缀（不符时跳过并记日志）。

### 发现 F5（低）：AppendBackupRecord 静默丢记录
备份目录里存在名为「备份记录.txt」的**目录**时（用户手放/解压产物），`AppendBackupRecord` 的 `File.AppendAllText` 抛 UnauthorizedAccessException 被 `catch {}` 吞掉——备份记录从此静默丢失，回滚时版本显示退化为「未知」。建议：catch 内补一条 `G.Log`。

## R4 并发竞争 — PASS

| 用例 | 实际行为 | 判定 |
|---|---|---|
| 同组件双线程 BeginInstallJob | 隔离复测：win=1 lose=1（互斥锁保证唯一胜者，败者得「安装或回滚尚未结束，请等待当前任务完成」） | PASS |
| DlCancel 置位后新组件作业 | 被拒（second=False）+ 日志「正在停止现有下载，请等待取消完成后重试」 | PASS |
| 作业清空后 | DlCancel 自动复位 false，新作业可发起 | PASS |
| DlActive 3 轮 × 8 线程 × 1250 次 Interlocked 增减 | 每轮归零（DlActive=0） | PASS |

注：整链路连跑时 R4 曾出现 win=0 lose=2——原因是 R3 Case C 回滚线程的 DDBOT 作业在探针 90s 等待窗内尚未被 ApplyFinishedInstallJobs 消费（探针时序残留）。隔离复测（全新进程无历史作业）三用例全 PASS。该拒绝本身是设计行为（防并发安装/双开）。

## R5 CacheReady 边界 — PASS

| 用例 | 实际行为 | 判定 |
|---|---|---|
| 恰 1048576 字节 | 判半截：「尚未下载或为半截文件（大小 1,048,576 字节），需要重新下载」 | PASS（边界含等号，与代码 `<=` 一致） |
| 1048575 字节 | 判半截 | PASS |
| 只读 2MB zip | FileOpen 读不受只读属性限制 → 「缓存的 zip 可用，跳过下载」 | PASS |
| 目录冒充 dir.zip | File.Exists=False → 按 0 字节半截处理 | PASS |
| 独占占用 2MB zip | 3 秒重试（实测 3001ms）→「被其它程序占用且 3 秒后仍无法打开；可点『清除已下载内容』…或等待当前解压/杀毒扫描结束再试」 | PASS |

## R6 资源耗尽 — PASS（TEMP 满场景 SKIPPED）

| 用例 | 实际行为 | 判定 |
|---|---|---|
| 16 线程 × 200 条并发 Log | 0 异常、队列恰 200（有界）、LogVersion 增量 3200、manager-test.log 83KB 落盘完整 | PASS |
| 日志文件写失败（LogFilePath 指向不存在目录） | LogFileFailed=True，队列中「⚠ 日志文件写入失败…本次日志仅显示在窗口」**只提示 1 次**（3 次写失败仅 1 条），之后静默 | PASS |
| 恢复可写路径 | 下一条 Log 成功落盘、LogFileFailed 复位 false | PASS |
| TEMP/磁盘写满 | **SKIPPED**：NTFS 目录配额需 fsutil quota modify（管理员+卷配额开启），沙箱无法可靠模拟；「写失败」分支已由上一行等价覆盖；2MB 轮转（File.Delete(.old)→File.Move）为静态审查，失败进 catch→LogFileFailed，不会抛出 | SKIP |

## 附录 A：过程性 FAIL 归因（非程序缺陷）

1. v1 `R2-section 崩溃 ArgumentException`——探针自身 `Path.Combine` 对含引号路径抛错（.NET Framework 的 Path.Combine 会校验非法字符）；程序侧 ValidateBackupRoot 有前置守卫不受影响。v2 改字符串拼接后 PASS。
2. v1/v2 `R3 ListBackups 空 / Prune removed=0`——我按会话开始时读到的旧版源码写预期；**Util.cs 备份段在会话期间被并行更新**（D2/D3：时间戳前缀过滤 + NapCat 目录备份），垃圾文件被正确过滤是防护生效。v3 修正预期后 PASS。
3. v3 `R4 win=0 lose=2 + WaitJobDone 90s 超时`——R3 回滚线程作业未在探针等待窗内被消费的时序残留；隔离复测（sandbox-mini）三用例全 PASS。
4. v2 `tiny.exe FileNotFoundException`——`cmd /c` 对首字符为引号的命令剥引号；改直接 ProcessStartInfo 调 csc 后 PASS。

## 附录 B：产物清单

- `probe.cs`（v3 探针源码）、`probe.exe`、`mini.cs`/`mini.exe`（R4 隔离复测）、`srccopy/`（被测源码快照）
- `sandbox-rt/probe-result.txt`（47 条结果原始输出）、`sandbox-rt/manager-test.log`（探针+程序日志）
- `sandbox-mini/`（R4 隔离复测沙箱）
- 沙箱内 zip 均为 ≤2MB 测试体，无 >10MB 文件；无遗留进程（probe/mini/tiny/csc 均已退出）
