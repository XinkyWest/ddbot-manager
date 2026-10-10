# DDBOT 管理器（C# WinForms）开发文档

> 对象：`<管理器目录>` 下 8 个 C# 源文件编译出的单文件 exe（exe 所在目录即 `<管理器目录>`）。
> 面向继续改代码的人。本文只写**当前源码的实际行为**，不复述需求书；需求编号 `REQ-XXX-NNN` 见 `docs/requirements.md`，用例编号 `TC-*` 见 `docs/test-cases.md`。
> 路径一律写 `<管理器目录>`/`<DDBOT目录>`/`<NapCat目录>`/`<主目录>`，不含任何真实路径、账号或令牌。

## 1. 定位与阅读顺序

管理器保活 DDBOT / NapCat / DD_Screen 三组件、检查更新与安装回滚、用内置邮件中继投递掉线通知、配置各平台直播订阅。运行环境只有系统内置 .NET Framework 4.x，**不得引入需额外安装的依赖**（REQ-ENV-002）。阅读顺序：第 2 章（线程与锁）→ 第 4 章（配置字典）→ 按改动区域读第 6~9 章 → 提交前读第 10、12 章。

## 2. 架构与线程模型

| 文件 | 职责 |
|---|---|
| `Main.cs` | `Program.Main`（单实例/异常兜底/TLS）、`MainForm`（托盘、状态、日志、按钮）、`MonitorLoop`、`StatusTimerTick`（2 秒消费后台结果）、`BotTimerTick`（保活+通知）、组件重启、NapCat 自动/扫码恢复、测试注入 |
| `Util.cs` | 全局状态 `G`（锁、日志队列、安装作业集合）、`Defaults`、`ReadIni/WriteIni/SaveCfg`、`WriteNotifyConf`、模板安装与打开、Task Scheduler COM 自启、桌面快捷方式、路径发现、`ExtractZip` 安全解压、`L10N` |
| `Net.cs` | `FastDownload`、请求头白名单、GitHub API 候选矩阵、镜像测速、邮件中继（SMTP 465/587/25）、通知发送、WS 掉线注入、Device Flow、JSON 辅助 |
| `Versions.cs` | `RunCheckUpdate`（DDBOT release+CI、NapCat、QQ 多源）、`DownloadResilient`、三组件安装与回滚线程、包身份与变体判定、兼容探针、FFmpeg 检查 |
| `ConfigForm.cs` | 五页签设置、版本/镜像下拉自绘、Device Flow 向导、`EnsureManagerHome`、`ConfirmAndApplyFields` |
| `BotConfig.cs` | `QrPopup`；`BotConfig` 按缩进读写 `application.yaml`；`NapCatConfig` 文本级改写 `onebot11_*.json` 的 `websocketClients`、读 `webui.json` 开免登录 WebUI |
| `SubsPage.cs` | 订阅页：四个 WS 输入框+状态灯、七个平台卡片配置/停用对话框、`Guide` 部署教程 |
| `Templates.cs` | 内嵌 `Embedded.OfflineTmpl`/`OnlineTmpl`（模板固化进 exe，不随包携带 .tmpl） |

**线程职责**

- **UI 线程**只渲染 + 消费后台投递结果；WMI/HTTP/SMTP/sleep/进程等待一律不得上 UI 线程（历史卡死根因）。
- **定时器**（均在 UI 线程）：`statusTimer` 2000 ms，依次消费 `PendingVerLists`/`PendingVerLabel`/`PendingMirrorSpeed`/`PendingMirrorPick`/`CfgUpdate`/`RefreshPaths` → `ApplyFinishedInstallJobs` → `PendingNapProbe` → `PendingDevFlow`；`botTimer` = `BotCheckSec`×1000（默认 5 秒，非法或 <3 回落 5），执行保活与掉线/扫码检测。
- **`MonitorLoop`**（后台 `Thread`，5 秒一轮）：查三组件进程 + WMI CPU/内存/磁盘写 `MonitorSnap`。`Ready` 位在首拍落地前为 false，`BotTimerTick` 直接返回，防误发崩溃邮件；DDBOT exe 名读 `G.MonitorDDBotName` 动态值（写死会在装新版后无限重复拉起）。
- **`RelayLoop`** 阻塞在 `GetContext()`，循环条件捕获**局部** `listener` 引用而非每轮读静态字段，否则"关闭再开启中继"会让旧线程挂到新 listener 上。
- **一次性后台作业**（`Task.Run`）：检查更新、兼容探针、镜像测速、Device Flow 轮询、三类安装/回滚、注入后日志轮询；只写 `G.Pending*`/`G.CfgUpdate`/`G.Log`，不碰控件。

**锁与投递协议**

| 锁 | 保护 |
|---|---|
| `G.ResLock` | `Pending*`、`CfgUpdate`、`RefreshPaths`、`HoldDDBot`、安装作业集合（跨线程结果唯一交接口） |
| `CfgLock` | `G.Cfg` 字典（`CfgGet/CfgSet/CfgSnapshot` 全持锁） |
| `LogLock` | 内存日志队列与 `LogVersion`（`DrainLog(out version)` 同锁取数组+版本号） |
| `LogFileLock` | `manager.log` 落盘（与队列锁**分离**，慢盘不阻塞 UI） |
| `snapLock` | `MonitorSnap`（叶节点锁） |

红线：① 锁序只有 `ResLock → CfgLock` 与 `ResLock → LogLock`（`BeginInstallJob`、`ApplyFinishedInstallJobs`、`StatusTimerTick` 持 `ResLock` 时写配置或日志），**不得反向**；② `LogLock` 与 `LogFileLock` 永不嵌套；③ **锁内不弹模态框**——弹窗/剪贴板/开浏览器一律 `G.Ui(...)` 投递，且消费 `Pending*` 前先置 null，否则模态消息循环里定时器继续 tick 会重复消费；④ `DlCancel`/`DevFlowCancel`/`MonitorDDBotName` 为 `volatile`，`G.DlActive` 用 `Interlocked`。

## 3. 构建与发布

`build.bat` 调系统 `csc.exe`（优先 `Framework64\v4.0.30319`，退回 `Framework`，都没有则退出码 2），参数 `/target:winexe /optimize+ /codepage:65001 /warn:0`，引用 WinForms、Drawing、Management、Web.Extensions、Microsoft.CSharp、IO.Compression(+.FileSystem)。**`/codepage:65001` 不可删**（源码是含中文注释的 UTF-8）；失败输出 `BUILD FAILED` 退出码 1。产物单 exe，模板已内嵌。

`Program.Main` 在 `Application.Run` 前必做三件事：① 命名互斥体 `Global\DDBOTManager_SingleInstance`（被拒退回 `Local\`）——**不能用中继端口能否绑定代替实例守卫**（http.sys 允许多进程共享前缀）；② `ThreadException`/`UnhandledException` 追加写 `crash.log`（`winexe` 默认弹 WER 后静默退出，没有它无法定位"点某按钮进程消失"）；③ 显式 `SecurityProtocol = Tls12|Tls11|Tls`——csc 直编的 exe 无 `TargetFrameworkAttribute`，.NET 默认只开 Ssl3|Tls，GitHub 与镜像 CDN 全要求 TLS 1.2+，同时 `DefaultConnectionLimit = 16`。

发布前刷新 `build-manifest.txt`（exe 与各源文件 sha256）供核对源码—构建对应关系（REQ-ENV-010）。**覆盖运行中的 exe**：把旧 exe 改名（如 `_old`），新编译的放回原名——进程不中断、下次启动生效，不要强杀；开机自启计划任务指向旧路径由启动时 `SetAutoStart(true, quiet)` 幂等重建覆盖。

## 4. 配置字典全集

ini 固定在 `<管理器目录>\ddbot-manager.ini`。`Defaults.Items` 定义 47 键默认（2026-10-10 增 `DDBotInstalledExe`/`DDBotBackupKeep`/`NapCatBackupKeep`），`Init` 先灌默认再 `ReadIni` 覆盖——**ini 缺键不崩，只取默认**；写回带 UTF-8 BOM。

| 键（默认） | 含义与生效时机 |
|---|---|
| `DDBotDir`/`NapCatDir`/`DDScrDir`/`QrPngPath`/`DDScrChrome`（空） | 组件目录与附属路径，保活每拍读，`ResolveAllPaths` 自动发现后写回；后两项为空时分别回落 `<NapCat目录>\cache\qrcode.png`、`<DDScr目录>\chrome-win64\chrome.exe` |
| `NapCatQQ`（空） | 重启 NapCat 时 launcher 的 `-q` 参数 |
| `NapCatAutoRestart`(0)/`DDBotAutoPull`(1)/`DDScrAutoPull`(0) | 三组件自动拉起开关，保活每拍读；手动重启按钮不受门控，关闭时只提示一次 |
| `NapCatMaxRecover`(5) | NapCat 自动恢复上限，非法回落 5 |
| `BotCheckSec`(5) | 保活周期（秒），**仅构造时读一次**，改后需重启管理器 |
| `DDBotWsAddr`(`127.0.0.1:15630`)/`DDBotWsToken`(空) | WS 注入连接目标与 Bearer 令牌，每次注入读 |
| `NapCatWsUrl`(`ws://127.0.0.1:15630`)/`NapCatWsToken`(空) | 订阅页写入 NapCat 配置并同步 DDBOT 侧；`NapCatWsToken` **不在 Defaults**，只在订阅页读写，取不到回落空串 |
| `InjectOffline`(0) | 允许 WS 抢占注入；每次 `SendOfflineEventViaWS` 读，测试按钮临时置 1 后恢复 |
| `DDScrUrls`(`http://127.0.0.1:5000`) | 透传为 DD_Screen 的 `URLS` 环境变量 |
| `MailFrom`(空)/`MailFromName`(`DDBOT 通知`)/`SmtpHost`(`smtp.163.com`)/`SmtpUser`(空)/`SmtpPass`(空) | 中继发信时读取；凭据明文存 ini，禁止随程序分发 |
| `SmtpPorts`(`465,587,25`) | 端口容错顺序，**中继线程启动时读一次**，改后需重开中继 |
| `NotifyTo`(空)/`RelayPort`(8787) | 收件人 / 中继端口（非法回落 8787 并落盘） |
| `QrNotifyCoolMin`(30)/`OfflineCoolMin`(`15m`) | 扫码通知冷却（分钟）/ 掉线冷却（**Go duration 文本**），保存时写 `notify.conf` |
| `ColaUid`/`ColaAppKey`（空） | 备用邮件通道凭据，写入 `notify.conf` |
| `LogLines`(200) | 内存日志上限，每条入队读；非法/非正回落 200 |
| `AutoStart`(0)/`Migrated`(空) | 自启计划任务 `DDBOTManager`，保存时写/删、启动时为 1 则静默幂等补建 / PS 版迁移标记，读到 `1` 即清零 |
| `DDBotRepo`/`NapCatRepo`/`QQRepo` | 三个版本数据源仓库，每次检查更新读 |
| `GithubMirror`(`https://gh-proxy.com/`) | 下载镜像前缀；`auto`=测速最低、`""`=直连，每次安装入口读 |
| `GithubToken`(空)/`GithubClientId`(空) | API/artifact 令牌 / Device Flow 的公开应用标识 |
| `ManagerHome`(空) | 安装主目录（下载缓存与组件子目录的根），安装与清缓存入口经 `EnsureManagerHome` 强引导 |
| `DDBotVersion`/`NapCatVersion`（空） | 已装版本号，安装后写、回滚时回退 |
| `DDBotVariant`(`cgo`) | **安装偏好**（cgo 内置 FFmpeg / cli 不内置），复选框 `CheckedChanged` 立即落盘 |
| `DDBotInstalledVariant`（空） | **实际**已装变体，安装线程按包/exe 名判定写入，FFmpeg 检查据此判断 |
| `DDBotBackupVersion`/`NapCatBackupVersion`（空） | 被替换的旧版本号，安装记录、回滚消费（最终版本以备份记录.txt 为准） |
| `DDBotInstalledExe`（空） | 实际落盘的程序文件名；`GetDDBotExe` 优先按它解析，保活/启动不猜名字 |
| `DDBotBackupKeep`（`3`）/`NapCatBackupKeep`（`1`） | 备份文件夹保留份数，超出按时间戳删最旧 |

`DDBotVariant`（偏好）与 `DDBotInstalledVariant`（实况）是两键，**不要混用**：勾着 CGO 但装单包条目时实况由安装结果决定。

保存链路："保存并同步" → `ConfirmAndApplyFields`（缺发件/账号/授权码/收件人时弹确认，选否则整体不写）→ `SaveCfg` → `WriteNotifyConf` → `ResolveAllPaths` → `SetAutoStart` → 若中继原本在跑则重建。

## 5. 日志体系

1. **内存队列**：上限 `LogLines`（默认 200）超出丢最旧；`LogVersion` 是**内容版本号**（入队与裁剪都 +1），UI 据此跳过无变化渲染——不能用队列长度判断，队列满后长度恒等而内容在变。`DrainLog(out version)` 同锁取快照+版本号。
2. **文本框**（上限 2000 行）两条渲染路径的共同硬约束：`EM_LINESCROLL` 是**相对**滚动，绝对定位 = 先大负数回顶再下滚 N 行；贴底判定用**物理行**（`EM_GETLINECOUNT`/`EM_GETFIRSTVISIBLELINE`）且带 +2 行容差；重建路径的裁剪位移 `deleted` 用**逻辑条目数**（`logShown - arr.Length`），与物理行混用会在折行下锚偏；跟随/锚定必须放在 `WM_SETREDRAW(0)` **恢复之后**（期间滚动条范围不重算，会被钳在旧最大值 = 贴底不跟随）；`WordWrap = true`。
3. **落盘**：`<主目录>\manager.log` → `<管理器目录>\manager.log` → `%TEMP%\DDBOTManager-manager.log`，按序试写（`FileMode.Append`，**不截断已有日志**）取首个可写者并缓存路径；>2 MB 轮转 `manager.log.old`；写失败**只提示一次**后静默。

排查以 `manager.log` 为准；窗口只留最近 N 条是 UI 策略，不是丢证据。

## 6. 网络与安全边界

**凭据只发往官方 API**：`ApplyRequestHeaders` 白名单——`User-Agent`/`Referer`/`Accept` 走 `HttpWebRequest` 专用属性（受限头，塞 Headers 集合会抛异常）；`Authorization` **仅当 `IsGitHubApiUrl` 成立**（https + host=api.github.com + port=443 + 无 userinfo）才附加，镜像 URL 里出现 github.com 不算官方来源。`GitHubApi` 候选矩阵：直连带 Token → 直连匿名 → 配置镜像（匿名）→ 三个实测支持 API 的镜像（匿名）；401/403/404 分别给出"Token 失效/匿名限流/仓库名错"的真实原因，不统一报"查询失败"。

**下载原子、完整、可取消**：`FastDownload` 是唯一下载通道（256 KB 分块、实时进度）。先写 `dest.part`，成功后 `File.Replace`/`Move`——缓存里的 `dest` 必定完整；`ContentLength >= 0` 时比对实际读取字节，不等即删 `.part` 抛错；`G.DlCancel` 由主窗"停止下载"置位，200 ms 看门狗调 `req.Abort()`，因此**阻塞在等响应时也能中断**；取消抛 `DownloadCancelledException`，上层识别为"中止整个安装"而非换源；`Interlocked` 维护 `G.DlActive`，日志行统一带 `[DDBOT]`/`[NapCat]`/`[QQ]` 前缀。`DownloadResilient` 最多 5 次（配置镜像 → 按测速延迟升序的 3 个预设 → 直连），腾讯域与 `api.github.com` 直链不走镜像（前者要防盗链 Referer，后者不能拼前缀）。缓存使用前 `TestFileUsable`（`FileShare.None` 独占打开）探测。

**解压预检**：`ExtractZip` 先全量预检再统一写盘——拒绝绝对路径与含 `:` 的备用数据流、逐段拒绝 `..`/结尾点或空格/非法字符/Windows 保留设备名、拼出的路径必须仍在安装根下、同一目标（**大小写不敏感**）不得重复；写盘前逐级 `RejectReparsePath` 拒绝联接与符号链接。任一条不过即整包中止，无部分写入。`skipTopDir` 用于跳过顶层目录（如保留 `config`）。

**外部配置文本级编辑**：`application.yaml` 按缩进读写——顶层 `key:` 为段落起点，只解析段内一层 `key: value`，写入固定 4 空格缩进、UTF-8 无 BOM；停用订阅 = 移除段落（DDBOT 以"存在段落即启用"判定）并连带删上方注释块。NapCat `onebot11_*.json` 在文本中定位 `network` 与其 `websocketClients` 数组，删除"同名 DDBOT 或同 URL"旧项后插入标准字段集（`name/enable/url/messagePostFormat/reportSelfMessage/reconnectInterval/token/debug/heartInterval`），其余字节原样保留，改完立即反序列化校验，写盘用临时文件 + `File.Replace`。**不得反序列化后整体序列化回写**——嵌套 `Dictionary` 元素序列化不可靠，会把 `websocketClients` 写空。取嵌套数组统一用兼容 `IEnumerable` 的 `AsArr`/`JsonArr`：`JavaScriptSerializer` 对根容器类型敏感，`Deserialize<Dictionary<...>>` 的嵌套数组是 `ArrayList`，直接 `as object[]` 会静默返回空数组并让 CI 条目凭空消失且无报错。

## 7. 版本与安装状态机

**主页版本显示（2026-10-10 用户需求）**：DDBOT 是 Go 程序，exe 内嵌 VCS 构建信息——`vcs.time=<UTC构建时间>`、`vcs.revision=<commit>`（CLI/CGO 都有，这就是"CLI 版本的版本规律"：日期+具体时间）。`Util.GetGoBuildInfoText(exe)` 读二进制解析并转本地时区，拼成 `2026-09-28 20:00·cgo`；无 vcs 信息回落 ini `DDBotVersion`。NapCat 版本从 `<NapCat目录>/logs` 最新日志头部抓 `Core Version:`（`GetNapCatCoreVersion`，PS 版同源）。两值缓存在 `G.DDBotVersionText/NapCatVersionText`（`ResolveAllPaths` 时经 `RefreshVersionTexts` 刷新一次，40MB 二进制扫描不能进 5 秒监控循环），MonitorLoop 把版本并进组件状态行。

**检查更新产出**：后台跑完把 `VerLists` 与多行文本投给 `G.PendingVerLists`/`G.PendingVerLabel`（**必须 CRLF 拼接**，多行 TextBox 不认裸 LF）。口径：DDBOT release 取最新 2 个（每版**一条**、条目内带 cli/cgo 两包地址，Label 不出现 CLI/CGO，由复选框决定装哪个）+ Actions CI 最新 6 个，按日期降序混排，**CI 查询失败不得静默**（写入真实原因并提示配 Token）；NapCat `per_page=100` 是分页上限不是总数，真实总数用 HEAD 读 `Link` 头 `rel="last"` 换算，查不到就只说"已列出 N 个"；QQ 多源合并（官方最新、镜像仓库归档、NapCat release body 推荐直链、历史推荐直链），同版本合一条多渠道条目、官方直链排首位，按已装 NapCat 的 `qqnt.json` 最低版本过滤（勾"忽略过滤"则全量），推荐直链进下拉前先 Range 探测，**明确 404 才剔除**。

**安装作业集合**：`BeginInstallJob` 在 `ResLock` 内拒绝同组件重入、有作业在跑且 `DlCancel` 置位时拒绝新作业、无作业时复位 `DlCancel`、DDBOT 另置 `InstallInProgress`（保活整段跳过）；后台线程 `FinishInstallJob` 只入队完成集，由 `ApplyFinishedInstallJobs` 在 `statusTimer` 内、**刷新路径之后**统一消费（否则保活下一拍仍读旧 exe 路径）。跨组件可并行，`DlCancel` 仅在全部作业结束后复位。

**Hold 语义**：DDBOT 更新安装后 `HoldDDBot → DDBotHold`，保活见 `DDBotHold && 未运行`**绝不拉起**，托盘显示"已更新，等待手动启动"；解除条件只有手动"重启 DDBOT"或保活发现已在运行。全新安装装完直接打开一次；回滚无 Hold、回滚完直接启动旧版。

**缓存身份与备份**：`DDBotCacheName(tag, variant, sourceUrl)` = `DDBOT_<安全tag>_<cli|cgo|single>_<源URL SHA256 前 8 字节>.zip`，变体与 URL 参与身份，同版本 CLI/CGO 不互相覆盖。

`SelectDDBotPackageExe(files, variant, out note)` 只认 `DDBOT*`：单文件时按变体核对并说明差异；多文件时精确匹配变体 → 其次选「不带变体标识」的那个（真实单包形态：CLI 就是不带标识的 `DDBOT-WSa.exe`）→ 再没有才用另一个并说明。**期望变体一路传到底、绝不因"只有单包"而清空**——2026-10-10 用户实测缺陷的根因正是期望变体被清空后按体积取最大，于是不勾 CGO 也装了 cgo。`InstalledVariantFor`/`ClassifyDDBotVariant` 按 exe 名判定实际变体。

**备份统一进 `<主目录>\DDMbackup\<组件>\`**（2026-10-10 用户定版，组件目录里不再堆 `.bak`）：
- DDBOT 更新：先关进程，把组件目录内**全部 `DDBOT*.exe`** move 进备份文件夹（原文件消失、目录只留新程序），再放新程序；
- 备份名 `yyyyMMdd-HHmmss_原程序名.exe`，**必须保留原程序名**（回滚要还原，否则程序不以 `DDBOT` 开头会让保活/启动找不到），版本号写入同目录「备份记录.txt」；
- `PruneBackups` 按时间戳保留最近 N 份：`DDBotBackupKeep`=3、`NapCatBackupKeep`=1（低配服务器磁盘约束）；
- NapCat：robocopy 整目录备份进备份文件夹（退出码 ≥8 判失败并中止、提示可能需管理员），回滚时先把当前目录挪进备份文件夹再整目录还原（失败移回）；
- 回滚：取备份文件夹最新一份还原（兼容旧式 `<exe>.bak`），还原后组件目录只留这一份、`DDBotInstalledExe` 记录实际文件名（`GetDDBotExe` 优先按它解析），版本号按备份记录回退；
- 界面：版本更新页「打开备份文件夹」直接打开 `DDMbackup\DDBOT`（界面提示文案已改：安装包在 `DDMdownload`、备份在 `DDMbackup`）。

## 8. 通知与模板契约

**notify.conf**：生成到 **`<DDBOT目录>\notify.conf`**（DDBOT 工作目录是进程 CWD，**不是** `template\` 下；位置写错模板会全部读空），UTF-8 无 BOM，8 键：`smtp_host`/`smtp_user`/`smtp_pass` ← `SmtpHost`/`SmtpUser`/`SmtpPass`，`notify_to` ← `NotifyTo`，`relay_port` ← `RelayPort`，`cd_offline` ← `OfflineCoolMin`（Go duration 守卫，非法回落 `15m`），`cola_uid`/`cola_appkey` ← `ColaUid`/`ColaAppKey`。测试期临时追加 `test_mode=1`（跳过冷却检查且不写冷却键）。

**中继与 SMTP**：模板请求 `http://127.0.0.1:<RelayPort>/send?mail=&title=&text=`，返回 `{"ok":true,"port":n}` 或 `{"ok":false,"err":...}`。端口按 `SmtpPorts` 顺序：465 走 `SslStream` 手写会话（.NET `SmtpClient` 不支持隐式 SSL）、587 STARTTLS、25 **不启用 SSL**（强行开启必失败）；正文 base64 按 76 字符折行。凭据缺失抛中文提示而非 .NET 英文参数异常。管理器自身的 `【掉线·NapCat崩溃】`（15 分钟冷却，硬编码常量）与 `【掉线·需扫码】`（`QrNotifyCoolMin` 分钟）经本地中继投递，两者冷却独立，人工重启 NapCat 的 180 秒静默期内都不发。

**模板与测试注入**：模板固化在 `Templates.cs`，"安装模板"写入 `<DDBOT目录>\template\`，目标已存在先弹**覆盖确认**（用户可能手工改过），UTF-8 无 BOM。注入链路：写 `test_mode=1` → 临时置 `InjectOffline=1` → `SendOfflineEventViaWS` 用 `ClientWebSocket` 连 `ws://<DDBotWsAddr>/`（可带 Bearer），发 `{"post_type":"notice","notice_type":"bot_offline","sub_type":"","self_id":0,"user_id":0,"time":<unix>}`（DDBOT 服务端只保留最后一条连接，管理器是抢占）→ 后台轮询 `<DDBOT目录>\offline_notify.log` 最多 15 秒 → `finally` 重写标准 conf 并 `StopOfflineWS` 让位。注入后 NapCat 重连会触发 `bot_online`，online 模板 `setCooldown "1s"` **清零掉线冷却**——真实冷却尚在生效时会被本次测试清掉，成功弹窗已注明。

## 9. UI 实现约定

`ConfigForm` ClientSize 640×600，五页签顺序为 组件路径 / 邮件凭据 / 备用通道与模板 / 机器人订阅 / 版本更新；字段行高 27 px、标签列 145 px、路径字段右侧"浏览..."按钮允许新建文件夹。

**版本下拉自绘**（三组件共用一套，`OwnerDrawVariable`、`DropDownWidth=540`、`IntegralHeight=false`）的核心不变量：

- `VerMeasureItem` 与 `VerDrawItem` **必须同一个 Font（`combo.Font`）、同一个 `VerWrapWidth`、同一个 `VerClipText`、同一个 `VerTextHeight`**。任一处另建 Font 或用 GDI+ `Graphics.MeasureString` 测量，都会让"测出行数"≠"画出行数"，末行被下一条目盖住。
- `VerWrapWidth = DropDownWidth - 滚动条宽 - VerReserveWidth() - 10`；`VerReserveWidth` 用固定样本 `"0000-00-00"` 测量并缓存，**绝不读条目清单**——Windows 在 `Items.Add` 期间就发 `WM_MEASUREITEM`，此时按条目取状态会拿到未赋值数据。
- `VerClipText` 限 3 行、超出补 `…`；`VerTextHeight` 用实测高 +12 px 余量，不做"行数×字高"推算。
- `FillCombo` **先赋条目清单再 `Items.Add`**，并在填充期间置 `Tag.Busy` 挂起 `TextChanged` 过滤器；过滤器基准必须是 `Versions.DDList/NapList/QQList` 主列表（用已过滤列表会永久丢全量）。
- `FitVerDropDown` 按 `GetItemHeight` 求和设 `DropDownHeight` 并限制半屏：装得下全展开、装不下交给滚动条，**绝不裁条目**；`OwnerDrawVariable` 下 WinForms 可能忽略该上限，验收必须看弹出窗口的真实像素高度而非属性值。

**锚点与基准**：主窗三排按钮统一 `Anchor=Bottom|Left`（"测试注入"用 `Bottom|Right`），日志框四向。变宽文本框**不要加 `Anchor=Right`**——控件 Add 到 TabPage 时页面仍是默认宽度，Right 锚基准是错的且 Show 后无法重算；改为在 `Shown`/`Resize` 里 `Width = Parent.ClientSize.Width - 24`。行坐标步进必须 ≥ 该控件实际高度（先 Add 的 z-order 更高，步进不足会被后加的盖住）。

**事件与闭包**：循环内挂事件先 `int k = i` 拷贝再捕获；事件处理器**不引用外层方法局部变量**，状态挂控件 `Tag` 或 static/global（处理器触发时作用域不保证，重开窗同步触发会抛"找不到属性 busy"）；分发函数每个入口都要有分支，少一个分支就是"按钮点了没反应且无日志"。镜像下拉（`OwnerDrawFixed`）必须显式画全：`FillRectangle` 底色 → `DrawString` → 右侧延迟文本（<800 ms 绿 / <2500 ms 黄 / 其余红）→ `DrawFocusRectangle` 放最后；所有 Font 显式指定。

## 10. 测试与证据体系

`tests\run-tests.ps1 -OutputDirectory <新目录>`：目录**必须不存在**（已存在直接抛错，历史证据永不覆盖）。产出 `compile.txt`、`manifest.json`（时间戳、PS/CLR 版本、系统、编译器时间戳、全部输入文件 sha256）、`execution.txt`、`results.json`、`RegressionTests.exe`、`sandbox\`。测试 exe 接收沙箱目录（同样必须不存在）与 `results.json` 路径，期间把 `TEMP`/`TMP` 重定向进沙箱——**不触碰真实临时目录、真实 ini、真实组件，不出网**。

用例分 `RegressionTests.cs`（基线 21 例，前缀 `AUTO-LOG/ZIP/CFG/NET/TPL/IO`）与 `ExtendedRegressionTests.cs`（扩展 31 例，前缀 `AUTO-SEC/INS/JOB/AUT/WSC/DWN`），合计 **52 例**。**新增用例**：写无参 `void` 方法、断言失败直接抛异常，在 `Main` 或 `RunExtended()` 里 `Run("AUTO-XXX-NNN", "<中文名>", <方法>)`，再跑到新证据目录；`AUTO-*` 是执行编号，不是用例编号，不要与 `TC-*` 混用。

`tests\build-ui-fixture.ps1 -OutputDirectory <新目录>` 编出 `DDBOTManager.UiSmoke.exe`：把 `G.ScriptDir`/`ManagerHome` 指向沙箱、关掉全部自动行为，只注入合成条目（11 条 DDBOT 含 3 条超长标题、100 条 NapCat、6 条 QQ），打开真实 `ConfigForm` 并 dump `geometry-shown/resized/closed.json` 与 `ui-errors.txt`。它**只验证设置窗口的合成渲染与几何**，不启动中继、保活、真实组件或自动更新，**不是全功能验收，也不是视觉验收**。

证据目录命名 `<类别>-<YYYYMMDD>`，重跑加新后缀、绝不复用：

| 证据目录 | 范围 | 结果 |
|---|---|---|
| `evidence/baseline-20261009` | 修复前基线 21 例 | **9 通过 / 12 失败**（日志落盘 6 例、ZIP 安全预检 5 例、点前缀条目 1 例） |
| `evidence/round1-20261009` | 修复后回归 21 例 | 21/21 |
| `evidence/round2-20261009` | 扩展后全量 52 例 | **52/52** |
| `evidence/ui-smoke-20261009` | 设置窗渲染桩 | 仅编译产物与 PID 记录；几何快照需在可交互会话运行后产生 |

⚠️ 以上是**隔离逻辑测试**（文件操作、纯函数、进程内状态机、本地 HTTP 回环），**不构成全功能验收**：真实 GUI 像素、真实邮件、GitHub 在线数据、扫码、生产机行为均未覆盖，须按 `docs/test-cases.md` 的能力标签（自动隔离 / 真实 GUI / 生产授权 / 人工扫码）另行取证。

## 11. 技术债与已知边界

如实描述当前实现，不是修改清单；需定版项见 `docs/requirements.md` 第 9.3 节。

1. **NapCat 退避与实际等待不符**：`NapCatAutoRecover` 按失败次数算 10/30/60/120 秒并写入日志与 `NapCatRecoverAt`，后台任务却是固定 `Thread.Sleep(10000)`；扫码恢复固定 4000 ms。失败计数只在下一拍由保活判断。
2. **YAML 仅一层缩进**：不解析多行块/列表/深层嵌套；写入固定 4 空格；仅 `RemoveSection` 连带删注释块。
3. **二维码成功判定靠文件状态**：文件消失或大小连续稳定即判"就绪/可能成功"，无上游成功信号；`QrPopup` 只用于订阅页配置对话框，保活链路上的 `qrcode.png` 变化走通知+自动重启而非弹窗。
4. **四 WS 输入框令牌契约未闭环**：`DDBotWsToken` 被写进 NapCat 客户端 token（为空时用 `NapCatWsToken` 兜底），二者最终落到同一 `token` 字段；**DDBOT 服务端鉴权键未写入 `application.yaml`**（`SetDDBotWsServer` 只写 `websocket.mode` 与 `websocket.ws-server` 两键）。
5. **教程文案与实际安装语义有差**：`Guide` 写"点『NapCat 安装』"，实际按钮是『安装 NapCat 更新』，同类入口名称需与界面逐一核对。
6. **Hold 不跨进程**：`DDBotHold` 仅在内存，重启管理器即失效。
7. **冷却语义混用**：`OfflineCoolMin` 名字带 Min 但值是 duration；NapCat 崩溃 15 分钟冷却是硬编码常量、非 ini 键。
8. **版本标识不一致**：主窗标题 `v5.0`、README 写 v5.1；以构建哈希与 `build-manifest.txt` 为准。
9. **迁移能力缺失**：`G.MigrationInProgress` 无写入点，监控线程的迁移跳过分支恒不生效；C# 版无迁移入口。
10. **镜像预设会失效**：15 个预置不可靠且测速无持久缓存；`auto` 未测速时退化为直连并提示。
11. **Token 失效只提示一次**（`TokenInvalidWarned` 静态标志），后续请求静默匿名降级。
12. **日志路径首次解析后缓存**：运行中改 `ManagerHome` 不迁移文件位置。
13. **并发下载无总览**：`DlActive` 只有计数，界面无"哪些作业在跑"，取消是全局的。
14. **源码注释含工作区绝对路径**，分发前需脱敏（REQ-ENV-009/010）。

## 12. 改动检查清单

- [ ] **线程**：新逻辑含阻塞（HTTP/SMTP/sleep/进程等待/WMI）？必须 `Task.Run`，结果经 `G.ResLock` 投递由 `statusTimer` 消费；UI 线程只渲染与消费。
- [ ] **锁**：无反向锁序（`ResLock → CfgLock/LogLock` 唯一方向）；锁内不弹窗、无阻塞 IO；`LogLock` 与 `LogFileLock` 不嵌套。
- [ ] **闭包与事件**：循环内先拷贝循环变量；处理器不引用外层局部变量，状态放 `Tag`/static；分发函数每个入口都有分支。
- [ ] **编码**：源码 UTF-8 且 `/codepage:65001` 不删；`Templates.cs` 是 verbatim 字符串，模板内双引号写两遍；ini 带 BOM、模板与 `notify.conf` 不带 BOM。
- [ ] **配置**：新键必须同时进 `Defaults.Items`，并写清"何时生效"（每拍读 / 启动读一次 / 仅保存时写）。
- [ ] **下载与解压**：保留 `.part` 原子、`Content-Length` 校验、取消上抛而非换源、`ExtractZip` 全量预检与符号链接拒绝、缓存独占探测；新日志行带 `[组件]` 前缀。
- [ ] **凭据**：`Authorization` 只发往 `api.github.com` 官方域；日志/异常/弹窗不得出现 Token、密码、授权码。
- [ ] **安装**：新入口接 `BeginInstallJob/FinishInstallJob`；DDBOT 更新保持 Hold、全新安装才启动；备份与 `*BackupVersion` 不丢。
- [ ] **UI**：改自绘下拉要同查 `VerClipText`/`VerWrapWidth`/`VerTextHeight`/`VerReserveWidth`/`FitVerDropDown`；行步进 ≥ 控件高；变宽文本框不加 `Anchor=Right`。
- [ ] **通知**：改模板同步重新生成 `Templates.cs`；`notify.conf` 键名与位置不变；`cd_offline` 必须合法 Go duration。
- [ ] **证据**：跑两个脚本到**全新**的 `evidence/<类别>-<日期>` 目录；新行为补 `AUTO-*` 用例；报告里明确区分"隔离测试通过"与"未验证"。
- [ ] **发布**：更新 `build-manifest.txt`；确认注释无本机绝对路径；必要时同步 README 与主窗版本标识。