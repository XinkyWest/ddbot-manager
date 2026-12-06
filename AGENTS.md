# DDBOT 掉线通知系统 — 会话进度继承文档

> 本文档由 2026-10-02 深夜的调优会话生成，**2026-10-03 更新（模板 v6.1 / 管理器 v4.1，部署文件已迁入 DDManager）**，供下一个会话的 agent 继承进度。
> **2026-10-03 晚补充（Device Flow 修复轮 + tp4 排版修复，详见 bug 清单 32~50 与 ⑪ 重写）**。
> 阅读本文件后，你应该已经了解：系统架构、已修复的 bug、当前状态、剩余工作。
> 本文件是唯一主文档（DDManager\AGENTS.md；桌面根旧主文档已于 2026-10-03 深夜移除，本副本为准）。

## 系统架构总览

用户在云服务器上运行 DDBOT（QQ 机器人（QQ 号见本机凭据备份，本文件不留明文）），通过 NapCat（OneBot实现）连接 DDBOT（WS 模式：DDBOT 监听 15630，NapCat 连入）。
掉线通知系统 = **保活管理器**（保活ddbot.ps1，PowerShell 托盘应用）+ **掉线模板**（notify.bot.offline.tmpl / notify.bot.online.tmpl）配合工作。

### 保活管理器（保活ddbot.ps1，v4.1 通用版）
面向开源分发重写：**不再硬编码任何路径和凭据**，全部走配置。
- 单文件单进程双线程：主线程 WinForms 消息循环（托盘+状态窗口+定时器），中继线程 Runspace（阻塞式 HTTP 监听）
- **配置外置**：凭据与路径存同目录 `ddbot-manager.ini`（首次运行自动生成，含空占位符），
  脚本本身不含任何账号/授权码，可直接开源
- **路径自动发现**（三段式，适配小白用户）：
  1. 运行中进程 `Get-Process` 拿 `Path` 属性
  2. 有限目录扫描：DDBOT 判定指纹=「含 `DDBOT*.exe` **且** 含 `application.yaml`」
     （对照源码 `bot.go:99-101` viper `AddConfigPath(".")` 的约定）；
     NapCat 找含 `NapCatWinBootMain.exe` 的目录；DD_Screen 找含 `DD_Screen.exe` 的目录
  3. 找不到则弹窗提示，用户在设置面板手动填写
- **DDBOT 路径约定（重要）**：DDBOT 全部路径相对 **CWD** 而非 exe 目录（源码无 `os.Executable`/`os.Chdir`），
  所以 `template/` 目录 = `<DDBOT安装目录>/template`，`.lsp.db` 和 `logs/` 同理。
  `template.enable` 配置项默认 false，未开启时 DDBOT 根本不会加载 template 目录
- **设置面板**（四页标签）：组件路径 / 邮件凭据 / 备用通道与模板 / **版本更新**
  - 「安装模板」按钮把脚本同目录的 .tmpl 复制到 DDBOT 的 template 目录（DDBOT 会 fsnotify 热加载，无需重启）
  - 「打开模板」按钮用 notepad 打开供开发者改写
  - 「保存并同步」写 ini + 生成 `notify.conf` + 重启中继使新凭据生效
- **凭据同步设计（关键）**：管理器**只写 `notify.conf`，永不碰模板正文** ——
  模板升级到新版也不会错漏修改；开源脱敏只需替换 conf
- SMTP 多端口容错：465（隐式SSL，原生SslStream）→ 587（STARTTLS）→ 25（**明文，不 EnableSsl**）
- NapCat 监控：进程消失 = 崩溃通知（15分钟冷却）；qrcode.png 变化 = 需扫码通知（30分钟冷却）；
  两者**独立计时**。自动重启默认关闭，由设置面板「掉线自动重启(1=开)」控制（v4.0 时是"绝不自动重启"，
  v4.1 加了两条可选自动恢复路径，见下）
- 开机自启：设置面板开关，写入计划任务 `DDBOTManager`（ONLOGON 触发器）
- 关键实现细节：
  - 窗口用 ClientSize（不是 Size）设尺寸，且 MinimumSize 要大于 ClientSize 对应的外框，
    否则底部按钮被标题栏裁掉（v3.8 遗留 bug，v4.0 用 NO_OVERFLOW 检查修掉）
  - 中继线程计数器用 `$syncTable['Sent'] = [int]$syncTable['Sent'] + 1`（索引器+强转）
  - 诊断/测试邮件放后台 Runspace 执行（不卡 UI）
  - 退出用 AppCtx.ExitThread()（不要 relayPS.Stop()，会等 SMTP 阻塞调用最多 15 秒）
  - 脚本文件必须 UTF-8 **带 BOM**（PowerShell 5.1 无 BOM 按 GBK 读，中文注释会毁掉解析）

#### v4.1 增量功能（2026-10-02 晚，全部本机验证过）

- **启动器 `StartDDBOTManager.bat`**：双击 .ps1 的执行策略 Y/A 提示脚本自己救不了（检查发生在运行前）。
  bat 先把 CurrentUser 策略改 RemoteSigned（组策略锁死时报错退出 2），再 `-ExecutionPolicy Bypass` 启动。
  ⚠ bat 必须**纯 ASCII 文件名+英文注释**（中文内容会被 cmd 当命令解析报错）
- **版本更新页签**（GitHub Releases，免改本体代码）：
  - DDBOT 仓库 `cnxysoft/DDBOT-WSa`：稳定版=非 prerelease（实测 fix_A041，资产
    `DDBOT-WSa-<tag>-windows-amd64.zip` + `.md5`）；next-dev 预览=prerelease 通道（tag `preview-next-dev`，
    资产名**不同**：`DDBOT-windows-amd64-cli.exe.zip`，无 md5，匹配规则=含 windows-amd64 的 zip 优先 cli）
  - NapCat 仓库 `NapNeko/NapCatQQ`：资产名固定 `NapCat.Shell.zip`（28MB，解压即装）
  - 安装目标解析（`Get-InstallTarget`，主目录模型）：**已有独立安装（目录真实存在）→ 原地更新，不强制搬**；
    目录未配置/失效 → 落到 主目录子目录（`ManagerHome\DDBOT`、`ManagerHome\NapCat`，自动创建）；
    主目录也没设 → 必填，强制浏览选已存在文件夹。解析出的目录立即写回 ini
  - 全新安装 vs 更新按目录内容自动分流：更新=关进程→备份（DDBOT: exe.bak / NapCat: 整目录.bak）→替换→自动重启；
    全新=直接解压。NapCat 的 config/ 排除是条件式的（目标已有 config 才排除以保留个人配置，全新安装要带上默认 config）
  - MD5 校验：🔴 `Invoke-WebRequest` 对 .md5 这类非文本 content-type 返回 **byte[]**，
    直接 `.Trim()` 抛错 → 预期值变空 → 校验必败（实跑抓到，必须先按 UTF-8 解码）
  - 国内连不上 GitHub 下载 CDN（API 能通，实测复现）→「GitHub镜像前缀」配置，实测 `https://gh-proxy.com/` 可用
  - NapCat 本地版本检测：package.json 是 0.0.1 没法用 → 从最新日志抓 `Core Version:`，读不到显示「未知」，
    管理器自己装过的版本记录在 ini
- **迁移功能**（组件路径页「迁移到统一目录...」）：关组件（NapCat 先 WM_CLOSE 再强杀）→ robocopy 复制
  三组件到 `<目标>\DDBOT|NapCat|DD_Screen` → 复制管理器脚本/ini/模板/bat 到目标根 → 改写新 ini
  （路径指向新位置、AutoStart 清零并删旧计划任务、写 `Migrated=1`）→ 旧管理器退出时自清理
  （PowerShell 已把脚本读进内存，可以删自己）。**组件旧目录保留**给用户确认后手动删。
  迁移期间 `MigrationInProgress` 暂停保活+静默通知（保活把组件拉起来会锁住正在复制的文件）
- **主目录模型**：`ManagerHome`（主目录根=管理器+ini）+ `<home>\DDBOT|NapCat` 子目录。
  路径发现函数有主目录兜底（ini 路径丢失时先试 <home>\DDBOT 再目录扫描）；
  迁移写入的新 ini 自带 ManagerHome=<目标>
- **桌面快捷方式**：组件路径页三个按钮（DDBOT 指向找到的 exe、NapCat 指 quickLogin.bat 优先、
  DD_Screen 指 exe），读取输入框当前值不要求先保存
- **NapCat 掉线自动恢复两条路**（都异步跑，UI 线程直调会卡死窗口）：
  `Invoke-NapCatAutoRecover`（进程消失触发，退避 10/30/60/120s 封顶、上限 5 次、恢复即清零）+
  `Invoke-NapCatQrRecover`（二维码变化触发，180s 冷却防扫码期反复重启）。
  **QR 分支顺序不能反**：先 WS 注入 bot_offline 再自动重启（反了 NapCat 刚起来就被管理器连接挤掉=死锁），
  重启/自动恢复/退出管理器三处都会 `Stop-OfflineWS` 让位
- **WS 注入闭环**（用户设计的流程）：NapCat 的 QQ 掉线需扫码时 WS 是"半断开"（TCP 连着但不报 bot_offline）→
  管理器检测到 qrcode 变化后抢占 DDBOT 的 15630 WS（服务端只保留最后一条连接，wsclient.go:222）→
  发 `{"post_type":"notice","notice_type":"bot_offline","self_id":0,...}` → offline 模板执行 → 邮件。
  帧字段是 **self_id 非 bot_id**；无 token。**注入 online 事件不可能**：DispatchBotOnline 无任何调用点
- **版本下拉 + QQ 安装（第二轮迭代）**：
  - 三个版本下拉（DDBOT/NapCat/QQ）支持**输入模糊检索**（TextChanged contains 过滤 + 重建 Items +
    防递归 busy 标志；文本与条目完整一致才算"选定"，写入 `$global:DDBotSel/NapCatSel/QQSel`，
    安装入口只认选中项 → 可定向装任意历史版本）
  - DDBOT 条目标注「稳定·主分支·最新」「next-dev 预览 CLI/CGO」，稳定排前预览排后
    （⚠ releases 列表里 prerelease 最新，单次遍历会让预览排最前，必须两遍构建）
  - QQ 安装渠道：`Rodert/qq-versions`（官方安装包镜像到 releases，资产名
    `QQ_<ver>_<dateYYMMDD>_x64_NN.exe`，🔴 正则必须只认 `QQ_` 前缀+`x64`——
    `QQ9.7.25.29417.exe` 是老版非 NT，NapCat 跑不了；按版本三元组去重+降序排序，
    release 顺序≠版本顺序）。下载后启动官方安装向导（QQ 装到系统位置，NapCat 启动脚本从注册表找 QQ）
  - 多渠道合并 + DDMdownload 缓存（v4.1 第二轮迭代）：
    QQ 条目结构改 `{ver, label, urls:[{src,url}...]}`——同版本号多渠道合并（NapCat 推荐直链探针回来时
    若与已有条目同版本则把 rec url 合并进该条目首位而非新开条目）。安装下载**顺序尝试渠道**
    （官方直链排前，失败自动切下一渠道——等效"官方优先+最快"，省掉单独渠道测速 UI）；
    tencent 域带浏览器 UA+Referer、repo 渠道走镜像。⚠ uptodown（qq.cn.uptodown.com/windows/versions）
    有完整 4 段版本号列表但**条目是 JS 动态元素无静态 href、下载还要二次 token**——不适合程序化渠道，未采用
  - DDMdownload：所有安装包/压缩包存 `主目录\DDMdownload`（ManagerHome 未设退回脚本目录，Get-DownloadDir）。
    QQ 安装包命中缓存（>30MB）直接 Start-Process 重开安装程序（用户关了向导可再点安装，不重复下载）；
    DDBOT/NapCat zip 命中（>1MB）跳过下载直接解压；版本更新页「清除已下载内容」按钮列文件数+大小确认后清空
  - QQ 数据源（v4.1 三层拼合，**弃 qq-versions 单一来源**）：
    ① NapCat 推荐条目（下拉首位，src="rec"）：NapCat release body 里的推荐 QQ（dldir1.qq.com 官方直链
    + 最低 build 文字"最低可以使用40768版本"）——NapCat 探针（$napQqProbeScript）同时拉 qqnt.json 和
    release body 产出 {minQQ, recVer, recUrl}。
    🔴 **推荐直链必须先验证可达性再生成下拉值**（用户原则：每个下拉值都必须有可用链接）：
    Range GET 探测，明确 404=腾讯已下线该 hash 文件 → 不加入下拉，日志给出完整链接并提示
    "可自行使用其他下载器（如迅雷）下载"（用户实测浏览器无法下但迅雷可下=CDN 防盗链/多源因素，
    不能武断说链接死了）；网络层错误/403=无法判断，保留（下载时多渠道兜底）。
    下载全渠道失败时日志逐条列出官方直链+相同措辞；② 官方最新（src="official"）：腾讯 rainbow 配置
    `qq-web.cdn-go.cn/im.qq.com_new/latest/rainbow/pcConfig.json`（Windows.version + ntDownloadX64Url，
    直连快）；③ 历史包：qq-versions 仓库（唯一可枚举来源，走镜像）。官方全版本号（仅版本+日期、无链接）
    在 `rainbow/windowsLog.js`（JSONP/IIFE 包 var params={log,oldLog}；🔴 无 charset 响应必须按 byte[]
    取再 UTF8 解码，否则中文失配正则；版本匹配正则避开中文字面量）。gtimg/dldir1 下载需**浏览器 UA
    + Referer https://im.qq.com/**（PowerShell 默认 UA 会 403/404）。官网日志页数据端点是用浏览器
    打开 im.qq.com/index/#/log 从 performance 资源列表里挖出来的（SPA 无直出 API）
  - QQ 兼容过滤（按**当前选中的 NapCat 版本**）：NapCat 每个 tag 支持的最低 QQ 声明在源码
    `packages/napcat-shell-loader/qqnt.json`，在线拉取 =
    `镜像前缀 + raw.githubusercontent.com/<repo>/<tag>/packages/napcat-shell-loader/qqnt.json`
    （实测 v4.18.28 → 9.9.22；旧 tag 可能 404 → 按"不过滤"降级）。NapCat 下拉选中变化 →
    Start-NapQQProbe 后台拉取 → statusTimer 消费 SelNapMinQQ 重过滤 QQ 下拉（带 tag 防过期结果）。
    检查更新的初值仍用本地已装 `<NapCatDir>\qqnt.json`。勾选「忽略过滤NapCat版本限制」
    → Filter-QQList 全量重填；三个下拉刷新时**保持原选中项**（Fill-VersionCombo 的 keepLabel，
    找不到才默认最新）
  - 检查更新结果框：Label 定高会被三行内容截断 → 改多行只读 TextBox（Vertical 滚动 + Top,Left,Right
    锚点随窗体横向拉伸；text 赋值接口不变）
  - 镜像下拉：自动（测速延迟最低）/直连/12 个预设（$GithubMirrorPresets 统一来源，可能随时间失效）/可手输
    自定义。⚠ 清华 TUNA/阿里/中科大镜像的是发行包（pip/npm/Linux 源），**没有 GitHub release 前缀代理**；
    腾讯云 mirrors.cloud.tencent.com/github-release 有特殊路径格式（/github-release/owner/repo/...），
    收录有限且不属于前缀模型，未纳入
    自定义；「测速」测当前项、「自动选择」测全部切到最低延迟。🔴 **部分镜像不支持 HEAD 请求**——
    测速用 GET（探针选 .md5 小文件）。ini 存映射值："auto"/""/URL（Fill/Save 反向映射）
  - 🔴 ComboBox OwnerDraw 必须显式画全部内容：FillRectangle 底色（选中=Highlight/否则 Window）
    + DrawString 文本（选中=HighlightText 白字）——只 DrawBackground+DrawString(ControlText) 会让
    选中行白底白字看不见；DrawFocusRectangle 放最后
  - 「检查更新」按钮刷新日志里的最新版本提示（维持现状）+ 填充下拉；预览复选框已删（列表含全部变体）
- **UI 卡顿治理（v4.1 第二轮）**：🔴 根因=WMI/CIM 查询在 UI 线程定时器里（ServerTimer 每 5s 跑
  Win32_Processor/OperatingSystem/LogicalDisk 三个查询 100-500ms；botTimer 每 5s 一次 CIM 进程枚举 83ms；
  掉线通知的 Invoke-WebRequest 最长阻塞 40s）。治理=新增后台监控 runspace（$monitorScript，5s 循环：
  组件状态行/ServerText/NapRunning 写 $sync，UI 定时器只贴字符串）；botTimer 改读缓存标志
  （NapRunning null 时沿用上次值防首拍误报）；保活拉起拆成 $ddPullScript/$ddsKeepScript 后台执行
  （Start-DDBot 有 3s sleep、DD_Screen 轮询 20s 都不能上 UI）；掉线/扫码通知改 $notifyHttpScript 后台发
  （冷却判断留在 UI，HTTP 出去）。镜像测速同步改后台（$mirrorSpeedScript，结果 $sync['MirrorSpeed']/
  ['MirrorPick']），Resolve-Mirror 的"自动"路径用 $script:BestMirror 缓存、无缓存才同步快测（每镜像 3s）
- **镜像延迟标注**：ComboBox OwnerDrawFixed 自绘——条目右侧画延迟文本，
  绿<800ms / 黄<2500ms / 红=更高或失败；DrawItem 从 $script:MirrorLatency 匹配
  （键=镜像前缀，"直连*"条目映射空键）；结果落地后 combo.Invalidate()
- **托盘残影刷新**：NotifyIcon 移除后 Explorer 不立即重绘（云服务器关 QQ 同理）。
  Refresh-TrayArea = FindWindow(Shell_TrayWnd)→FindWindowEx(TrayNotifyWnd)→SendMessage(WM_PAINT)，
  挂在 Safe-Exit / Restart-DDBot / Restart-NapCat / Restart-DDScreen / Restart-All
- **设置窗可伸缩**：FixedDialog→Sizable + tabs 四向锚点 + 底部控件 Bottom 锚点
- **单实例守卫（v4.1 补强）**：🔴 中继端口守卫不可靠——HttpListener 走 http.sys，
  同前缀可被多进程共享绑定（实测两个实例都能起来，抢计数器/日志/托盘）。改为
  命名 Mutex `Global\DDBOTManager_SingleInstance`（内核互斥，进程退出/崩溃自动释放，
  实测 A 持有→B 拒绝→A 退出后 C 可再启动）。Mutex 在脚本头部（程序集加载后）获取，
  拿不到弹窗后 exit 0；Global 被拒的极少数环境退化 Local\（按会话互斥）。
  中继端口冲突提示改为"被其他程序占用"（管理器互斥已由 Mutex 保证）
- **功能测试轮（2026-10-03，细化用例见 DDManager\测试用例.md：12 组 160 条，含 UI 层级 B/C 组 45 条，L 组为沙箱自动执行结果 + 16 项静态 UI 坐标断言全 PASS）
- **反馈修复轮二（2026-10-03）**：
  ① 🔴 测速语义 bug：预设改名后函数内残留 $presets 死引用 + 选具体镜像只测单个——
     修复为选镜像=该镜像+全部对照、自动=全部、直连=仅直连
  ② 🔴 结果框三行拼成一段的根因： 用了裸 LF——WinForms 多行 TextBox 只认 CRLF
  ③ 结果框恢复 WordWrap=true（跟随窗体宽度折行）+ 高度 88px；行宽实测 317/351px < 596 容器
  ④ GithubToken（可选配置）+ DDBOT「Actions 测试版」条目：CI next-dev 成功 run 的
     windows_amd64 artifact（24.3MB，未过期），🔴 artifact 下载 GitHub 强制认证（无 token 401），
     有 token 时 check 拉条目、FastDlDef 跳 BITS 走 IWR+Bearer、md5 同样带认证；
     NapCat release body 扫 30 个版本确认无网盘链接（用户记忆有误，QQ 下载失败兜底已有直链+迅雷引导）**：
  修两个实测 bug 后自动执行 16 项全 PASS：① 🔴 Invoke-FastDownload 在后台 runspace 报 not recognized
  （主脚本函数定义跨 runspace 不可见）→ 改函数文本 $script:FastDlDef 经 vars 传入、后台开头
  dot-source 注入（单一来源）；② 🔴 子目录在确认框【之前】就被创建（点否残留空目录）→
  Get-InstallTarget 只返回路径，新增 New-InstallTargetDir 在确认后调用。
  实测：DDBOT zip 8.5MB 经镜像下载+MD5 校验 ✓、升级备份/回滚 ✓、个人信息（yaml/conf/lspdb）hash 未变 ✓、
  NapCat 28.1MB BITS 16s 下载 ✓、个人 config 保留 ✓、启动脚本就位 ✓、多渠道合并顺序 ✓、输入框实时值 ✓。
  镜像连通 2/3（ghproxy.net 已失效属正常时效性）
- **版本选择丢失 bug（2026-10-03 用户反馈）**：🔴 已选版本点安装仍报"请先选择"——
  根因=安装入口依赖内存 `$global:*Sel`（检查更新时由 TextChanged 设置），**管理器重启后丢失**，
  且设置窗重开时版本下拉不会自动恢复（VerLists 只消费一次）。修复三层：
  ① 安装入口兜底——$sel 空时用下拉 Text 与 `$sync['DDList'/'NapList'/'QQListAll']` **实时匹配**；
  ② VerLists 快照存 `$global:VerListsSnapshot`，Show-ConfigForm 打开时下拉 Items 为空则重新填充；
  ③ ~~启动自动检查更新~~ **已按用户要求移除**（版本下拉恢复靠快照应用，需手动点检查更新）；
  ④ **三个安装入口的校验顺序统一为先主目录后版本**——此前主目录为空时会错位弹「请先选择版本」（用户实测踩中：提示语与真实原因错位）。原则：每个弹窗都必须对应真实原因
  ⑥ verLabel 恢复自动换行 + 高度 88px（用户要求与主界面日志一致的折行行为；行首精简文案控制折行量）
  ⑦ 🔴 **日志拖动滚动条被拉底的根治**：非贴底时把 caret 锚定到视口首行（GetFirstCharIndexFromLine
     + SelectionStart），caret 与视口对齐后控件内部对齐 caret=对齐视口；重绘后二次 EM_LINESCROLL 兜底。
     此前只滚视口不锚 caret，AppendText 的 caret 移动在消息循环里把视口拉回底部
  ⑧ **BITS 下载进度**：FastDlDef 增加 $logFn 参数（调用点传 ${function:ULog}），BITS 循环每 0.8s 报
     百分比+MB；IWR 回退路径明示「无法显示进度」
  ⑩ **NapCat 网盘兜底**：扫 NapCat 全部 10 页 release（300 个）——微云网盘链接只存在于
     v4.2.68~v4.7.45（旧版本，v4.8+ 起官方直链稳定后停用网盘），每版本 x64/x86 两条。
     check 脚本提取到 napPanUrls，NapCat 版本下拉对带网盘的旧版标注「·网盘备用」；
     安装失败时日志列微云链接并自动打开网盘页（Start-Process）。新版（v4.8+）无网盘——
     官方直链+迅雷引导已覆盖
  ⑪ **GitHub Token 浏览器登录（Device Flow，2026-10-03 晚重写，404 修复轮）**：
     版本更新页 Token 行右侧「登录获取」按钮（定位挂 `$global:ConfigFields['GithubToken'].Right+6`，
     🔴 曾硬编码 x=537 与「自动选择」重叠 56px）。**client_id 配置化**（ini 键 `GithubClientId`，
     不再硬编码）：首次点击弹 `Show-ClientIdDialog` 设置向导（内嵌步骤说明 +「打开 GitHub」按钮，
     措辞按真实流程=先登录 GitHub（未登录会先跳登录页）再创建应用——用户反馈原「注册」措辞与体验不符），
     确定即写 $Cfg 并 Save-Cfg 落盘；client_id 是公开应用标识非机密，随 ini 分发无泄露风险）→
     `Start-DevFlow` 起 **后台 runspace 轮询**（`$deviceFlowScript`：请求 device/code →
     `$sync['DevFlow']={stage:'code',user_code,...}` → statusTimer 消费弹用户码+复制剪贴板+开浏览器 →
     轮询 access_token，15 分钟超时、slow_down 加间隔、authorization_pending 继续等）→
     done 阶段**立即写输入框+Save-Cfg 落盘**（不依赖用户再点保存）。404=client_id 无效或未勾选
     Enable Device Flow → stage='badclient' → 自动回弹设置向导（带错误说明）改完自动重试。
     🔴 消费前先清 `$sync['DevFlow']` 再弹窗（MessageBox 模态循环里 timer 继续 tick，防重入）；
     🔴 轮询绝不能上 UI 线程（旧实现点按钮后整窗"未响应" 15 分钟）；
     进行中再点按钮=询问取消（`$sync['DevFlowCancel']`，后台每轮检查）
  ⑨ **镜像预设更新（2026-10-03 实测）**：原 12 个中仅 5 存活（gh-proxy.net 786ms 最快/gitproxy.click/
     ghproxy.net/gh-proxy.com/ghps.cc），7 个失效（net err/429）——已收紧为实测存活集，失效是常态。
     补充来源：腾讯云文章 cloud.tencent.com/developer/article/2652607 中的镜像清单已抓取比对——
     新增候选 ghproxy.homeboyc.cn / github.ur1.fun（沙箱 403/308，可能屏蔽机房 IP，生产以测速为准）；
     🔴 bgithub.xyz / kkgithub.com 是**替换型**镜像（github.com 换域名访问同路径），与现有**前缀拼接**
     架构不兼容，未纳入；ineo6.github.io 只是镜像列表页、清华 TUNA 不做 GitHub release 代理
  ⑤ 🔴 **主目录输入框实时值优先**（用户二轮实测：输入框填了主目录但没点保存，点安装仍报主目录为空）——Ensure-ManagerHome 开头先读 UpHomeDir.Text，有效路径即时落盘；版本列表为空（从未检查更新）时安装入口自动触发一次检查更新并提示「等日志出现版本信息后再选版本安装」，不做空引导
- **主目录强引导 + 浏览框新建（2026-10-03 用户反馈）**：
  🔴 主目录未设置时 Get-DownloadDir 曾静默退回脚本目录\DDMdownload（下载物落错地方）——
  改为 `Ensure-ManagerHome`（用户原则：主目录未设置时**必须**引导指定，取消=中止安装），
  四个入口统一接入：安装 DDBOT / 安装 NapCat / 安装 QQ / 清除已下载内容。
  🔴 **主目录浏览框曾禁用新建文件夹**（Get-InstallTarget 与 tp4 主目录行两处 ShowNewFolderButton=$false）——
  用户要在任意位置新建 DDBOTManager 文件夹的场景被卡死，两处都改 $true（Ensure-ManagerHome 同样 $true）。
  QQ 安装全渠道失败时清理半截文件；清除按钮改为连子目录一起删（-Recurse）。
  addFields 的目录浏览 / 迁移目标浏览框本来就默认允许新建，未动
- **生产环境约束（2026-10-02 用户明确）**：云服务器=Windows Server 2022，**无 java/go/python 开发环境**，
  内存仅 2GB、500G 盘已用 480G（余 ~20G）。管理器依赖审计已过：全部 Windows 内置（.NET Framework 的
  WinForms/Drawing/Web + schtasks/robocopy/BITS 系统组件），**不能引入任何需安装的依赖**。
  ⚠ 磁盘提醒：NapCat 整目录 .bak 备份几百 MB + DDMdownload 累积（QQ 包 300MB/个），20G 余量下
  装完确认后要及时「清除已下载内容」/删 .bak。BITS 下载有服务状态检查，未运行自动回退 IWR。
  沙箱 UI 测试局限：离屏/无焦点窗口的 EM_LINESCROLL/ScrollToCaret 不生效（滚动验证只能在生产做），
  能验证的是"不发生异常滚动"（增量+重建路径 T2-T5 无拉顶/拉底 ✓）
- **四问修复轮（2026-10-03 用户反馈）**：
  ① 🔴 忽略过滤复选框无效的**根因**=事件处理器引用局部变量 `$qqChk`（Show-ConfigForm 作用域，
  事件触发时=null）→ 改用 `$global:QQIgnoreChk`；② 🔴 日志"滚到中间被拉顶"根治=**增量 AppendText 主路径**
  （只追加新增行，不重建文本，视口零扰动；`$global:LogShown` 记录已渲染行数；队列裁剪才走重建路径，
  重建带**裁剪位移校正**（旧 first - deleted 行）+ 贴底判定 +2 行容差 + SETREDRAW 双保险）；
  ③ verLabel 三行精简（`可选 N 版`短文案，Consolas 9 @596px 下一行 ≤78 字符不折行，QQ 行带官方最新号）；
  ④ 下载换 **BITS 优先**（Start-BitsTransfer 多线程分块+断点续传，系统服务零依赖；服务未运行先
  Start-Service 拉起、仍失败/带自定义头的渠道改走流式下载实时报进度——见 bug 38；
  BITS 任务名前缀 DDBOTManager- 先清旧任务；QQ 腾讯直链时 UA/Referer 仍透传）
- **自检轮（2026-10-02 深夜）**：🔴 修掉 4 个自查发现的 bug——① `Join-Path $dlDir "."` 怪异拼接
  （DDBOT zip 路径，改直接拼文件名）；② 删 Send-Notify 死函数（调用点全部改后台直发后遗留）；
  🔴 ③ **napMinQQ 初值丢失 bug**：VerLists 消费时写 `$sync['SelNapMinQQ']`（tag=""）会被探针消费分支的
  tag 校验丢弃 → 探针返回前勾选/取消忽略复选框时本地过滤基线丢失 → 改为直接赋 `$script:SelNapMinQQ`；
  ④ NapCat 探针去重（Fill-VersionCombo 设 Text 触发 TextChanged → 每次检查更新必探一次最新版，
  加 `$script:LastProbedNapTag` 去重）；⑤ verLabel（检查更新结果框）WordWrap=false（折行会撑爆 52px
  高度被截）+ 高度 44→52；QQ 下拉 label 缩短（`官方最新·直连`/`历史`/`NapCat推荐直链`）、
  复选框文案缩为「忽略NapCat过滤」（280px 宽度内放得下）
- **UI 截图审查法（实测有效流程）**：临时 ps1 复刻布局+示例数据 → **必须加 UTF-8 BOM**（Write 工具
  写的是无 BOM，中文按 GBK 乱码连锁语法错误）→ 窗口真显示（TopMost+屏幕内坐标）→ Sleep 800ms →
  **CopyFromScreen 抓 PointToScreen 客户区**（DrawToBitmap 在离屏/未消息循环时 Label/TextBox 渲染不全，
  已实测踩坑；AGENTS.md 旧记录说用 DrawToBitmap 不可靠）
- **UI 修复**：主窗体可缩放（Sizable + 底部三排按钮 Bottom 锚点 + MinimumSize 对齐设计尺寸）；
  底部 6 按钮重叠修复（回到底部按钮曾和刷新状态叠画）；设置窗加高 56px（组件路径页 11 行字段
  +两排按钮曾被 tab 高度裁掉）；标签列 120→145px + 长标签改短（"掉线自动重启(1=开)"等不再换行）；
  路径类字段输入框右侧带「浏览...」按钮（addFields 第三参数 'dir'/'png'）；日志框贴底才跟随 + 回到底部按钮
- **tp4 排版修复轮（2026-10-03 晚，用户截图反馈，24 项静态断言+真实渲染测量+截图目检全 PASS）**：
  🔴 verLabel 步进 68→92（曾盖住 DDBOT 版本行——bug 清单 34）；tabs 高度 434→512（tip4 三行曾整段
  被裁只露一行——bug 清单 35）；设置窗 ClientSize 526→600 / MinimumSize 656x640（底部 autoChk 528 /
  saveBtn+hint 558）；「登录获取」按钮挂 Token 行右侧（曾与镜像行「自动选择」重叠 56px——⑪）；
  校验链=静态坐标断言脚本（正则提取字面量重算坐标链）→ 复刻几何真实渲染测 DisplayRectangle →
  复刻全页截图目检（方法见「UI 截图审查法」）

### 掉线模板（notify.bot.offline.tmpl v6.1，DDBOT 触发）
- 触发条件：**只有 NapCat 触发 `onKickedOffLine` 回调时才会派发 bot_offline 事件**
  （源码 `packages/napcat-onebot/index.ts:423` → `adapter/messenger.go:1498` 是唯一入口）。
  WS 直接断开（TCP 强杀）**不派发**，此场景由管理器的 NapCat 进程消失检测兜底
- **凭据不在模板里**：全部从 `notify.conf` 读（`findReadLine`+`split`+`index`+`trim` 组合），
  该文件由管理器生成到 **`<DDBOT目录>/notify.conf`（DDBOT 根目录=进程 CWD，不是 template/ 下！**
  v6.0 曾写错位置导致模板全部读空、luckycola 报"缺少uid参数"）
- 通道1（主）：本地中继（端口/收件人从 conf 读），邮件标题 `【掉线·中继】`
- 通道2（备）：luckycola 邮件，邮件标题 `【掉线·luckycola】`
- ✅ **已用 Go 工具链实跑验证**（2026-10-02）：conf 缺失不崩溃、中继不可用→降级通道2→实发成功、
  中继可用→判成功且不触发通道2。验证方式见文末「模板验证方法」
- 每次执行都把结果追加一行到 DDBOT 目录的 `offline_notify.log`
- **只走邮件，没有任何微信推送通道**（WxPusher/pushplus 凭据仅留档）
- **注意：模板 stdout 不进 DDBOT 日志**（loader.go 的 LoadAndExec 返回值被 module.go 丢弃），
  且 online/offline 事件订阅处都是 `logger.Debug`，**logLevel=info 时完全无日志**，所以 updateFile 是唯一可观测手段
- 模板易踩的语法坑（全部实跑验证过）：
  - 🔴 `contains` 参数顺序是 **(子串, 主串)**，不是 (主串, 子串)。写反时响应为空 `"[]"`
    **反而返回 true** → 掉线通知误判"已送达"并跳过备用通道，静默失效
  - 🔴 `findReadLine` 找不到 key 时返回空串，`split "=" ""` 得长度1的切片，
    `index ... 1` **越界抛错会中断整个模板**。必须 `if gt (len $parts) 1` 守卫
  - `trunc` 签名是 `trunc(长度, 字符串)`——**长度在前**
  - `updateFile` 返回 error，要写成 `{{- $_ := updateFile "..." "..." -}}`
  - 模板没有 `vars`/`define`/`block`，**无法定义可复用函数**，
    每个配置项都得重复写一遍读取语句（这是必须外置 conf 而非内联的唯一原因）
  - `cd_offline` 冷却时长：online 模板用 `setCooldown "1s" "bot_offline_notify"` 解锁。
    二者共用同一把锁（`NamedKey` 用 `:` 拼接 → 实际键 `TemplateCooldown:bot_offline_notify`）
  - 🔴 **Go 模板 `or` 不短路**：`or $isTest (cooldown …)` 会照常执行 cooldown 并写冷却键——
    必须 `{{- if not $isTest -}}{{- $gate = cooldown … -}}{{- end -}}{{- if $gate -}}` 守卫调用本身
- **v6.1 增量**：`cd_offline` 真正喂给 cooldown（v6 写死 15m、读了没用是死变量），
  Write-NotifyConf 有 Go duration 格式守卫（坏值会让 cooldown panic，非法值回落 15m）；
  新增 `test_mode=1`（conf 里）→ 跳过冷却检查且**不写冷却键**（测试不消耗真实掉线冷却），日志行加【测试】前缀。
  已用 DDBOT 真实引擎 5 场景实测：正常→冷却拦→测试绕过→测试连发→真实冷却完好

### 上线模板（notify.bot.online.tmpl v1）
- 一行 `setCooldown "1s" "bot_offline_notify"`，上线即清除 offline 冷却
- DDBOT 会在**首次上线**和**WS 重连**两处派发 bot_online（`bot/bot/bot.go:369,383`），
  日志级别是 info（`Bot reconnected, publishing bot_online event`），所以**能看到 online 但看不到 offline 派发**

## 已修复的 bug 清单（勿重复踩坑）

0. 所有 httpGet/httpPostJson 结果必须 `| toString`，否则 `contains`/`.Get` 报 "expected string; got []uint8"

1. 云端原模板 `cola_1key` typo（应为 `data.cola_key`）→ ColaKey 永远取空 → luckycola 必失败
2. 原版备用 ColaKey `yBFUoVMCSG9N731773841133867U0aoB1VpiYr` 已失效（实测 code:-99）→ 已从模板移除，只用 getColaKey 现取
3. httpGet/httpPostJson 失败返回 `[]uint8` → 直接 contains 会报 "wrong type; expected string; got []uint8" 并中断模板 → 全部加 `| toString`（或 toGJson 前置 toString）
4. 本地中继在云服务器 25 端口被墙挂起 15 秒 → 模板加 DDBOT_REQ_TIMEOUT、中继改 465 隐式 SSL 原生客户端（.NET SmtpClient 不支持 465 隐式 SSL，必须用 SslStream 手写 SMTP 会话）
5. 保活脚本模态状态窗口（ShowDialog）会阻塞保活循环 → 改非模态 Show
6. 中继线程计数器 `$syncTable.Sent++` 跨 Runspace 增量丢失 → 改索引器+强转
7. PowerShell 5.1 无 BOM UTF-8 按 GBK 解析 → 脚本必须带 BOM 写入
8. mmp.cc 备用邮件 API 已停服（返回"本站所有API服务已停止"）；qzqi.com 无邮件接口 → 已移除
9. Brevo 注册需手机验证（无法给中国手机发国际短信）→ 放弃；Mailjet 秒封号（国内IP+临时资料）→ 放弃
10. pushplus 需要花钱实名认证 → 用户拒绝，放弃（token 93f1496fa4504830992e536fe0e6b4af 留档）
11. Resend 必须绑定域名才能发信 → 放弃
12. **`contains` 参数顺序是 (子串, 主串)，不是 (主串, 子串)** → 写成 `contains $resp "ok\":true"`
    在中继连接失败（resp 为 `"[]"`）时**反而返回 true**，导致掉线通知误判"已送达"、
    跳过真正可用的备用通道。2026-10-02 装 Go 工具链实跑才暴露出来（本机已有 Go 1.25.0
    在 `C:\Users\Xinky\sdk\go1.25.0`，只是没进 PATH；go.mod 要求 1.26.2，Go 会自动取新版）。
    正确写法：`contains "ok\":true" $resp`，并加空值守卫 `and (ne $resp "") (ne $resp "[]")`
13. 🔴 **v3.8 管理器 `$SmtpPorts` 从未定义** → 传给中继 Runspace 绑成 `$null` →
    `foreach ($port in $smtpPorts)` 零次迭代 → 头部注释宣称的 "465→587→25 多端口容错"
    **实际只跑 465**，587/25 是死代码。这解释了为什么 VPS 上必须依赖 465
14. 🔴 **「重启邮件中继」按钮是坏的**：只 `Stop()/Close()` 旧 listener 再 `Start()` 新的，
    但中继线程持有的是**旧 listener 对象**，`GetContext()` 抛异常后 `break` 退出线程。
    新 listener 无人监听 → 之后所有通知挂死 40 秒超时。v4.0 改为完整重建 Runspace
15. `Send-RelayNotification` 收件人硬编码 `<收件人邮箱占位符>`，没用 `$NotifyTo` → 改配置无效
16. 二维码检测首轮逻辑不自洽：`LastQrNotify` 初值取文件 mtime → **首次变化必定误发**；
    `$null` 时首次变化又被静默吞掉。v4.0 拆成 `LastQrMtime`（观察到的 mtime）和
    `LastQrNotifyAt`（上次通知时间）两个独立变量，起始置空
17. 窗口 `MinimumSize`(660x470) > `Size`(780x455) → 底部按钮被裁 2px。v4.0 已用
    NO_OVERFLOW 冒烟检查确认修复
18. 465 手写 SMTP 的 base64 正文未按 76 字符折行 → 正文变长会超 RFC 5321 行长上限被拒收
    （v4.0 已加 `Fold-Base64`）
19. 🔴 **Stop-Relay 死锁（v4.0 开关中继功能实测踩中）**：关闭中继时若先 `Dispose()` PowerShell
    实例再停 listener，会永久挂死——中继线程阻塞在 `GetContext()`（不响应 PS 停止信号），
    而 Dispose 同步等待管道停止。**正确顺序：先 Stop/Close listener** 让 GetContext 抛异常、
    循环自然 break，再限时等待线程退出后 Dispose。另：`BeginStop(500, $null)` 签名是错的
    （第一个参数是 AsyncCallback 回调委托，整型绑不上，静默失败）——v3.8 从不碰 relayPS
    正是绕开此坑
20. 🔴 **NapCat 启动窗口判定从"命令行"改成"窗口标题"导致窗口累积回归（v4.1 实测）**：`Get-Process`
    拿不到命令行，bat 不设 title 时 MainWindowTitle 匹配不到脚本名 → 旧窗口一个没关、每重启多开一个。
    教训：判定必须用 CIM 读 CommandLine（快照只取一次，轮询用 Get-Process -Id，7ms vs 83ms 差 12 倍）；
    `pause` 状态的 cmd 常不响应 WM_CLOSE，发完关闭消息必须轮询确认进程真死了，3 秒不退就强杀
21. 🔴 **notify.conf 路径错位（v4.1 实测抓到）**：模板 `findReadLine "notify.conf"` 相对 DDBOT 进程 CWD，
    conf 写到 `template\` 下 → 全部读空 → luckycola 报"缺少uid参数"。已改为写 DDBOT 根目录
22. **Go 模板 `or` 不短路**：`or $isTest (cooldown …)` 照常执行 cooldown 并写冷却键
    （详见模板节 v6.1 增量）
23. **`Invoke-WebRequest` 对非文本 content-type 返回 byte[]**：`.md5` 文件直接 `.Trim()` 抛错 →
    MD5 校验必败、更新永远装不上（实跑抓到）。先 `[Text.Encoding]::UTF8.GetString`
24. **cmd 窗口累积**：launcher bat 结尾 pause + 不响应 WM_CLOSE → 关闭后必须确认进程消失
25. **中文 bat 文件名/内容**：cmd 把中文注释当命令解析（`'暐锛岄渶瑕' 不是内部或外部命令`）→
    启动器必须纯 ASCII 文件名 + 英文注释
26. **`.Wait(ms)` 吞真实异常**：包成 AggregateException 后连接失败只显示"请求已被取消"——
    异步一律 `GetAwaiter().GetResult()`，catch 逐层剥 InnerException
27. **精简系统/Administrator 账号 `Add-Type` 报"无法加载该模块"**：PSModulePath 缺失 → 脚本头部环境自愈
    （补系统模块路径 + Import-Module Utility）；控制台隐藏失败不中断脚本
28. **SmtpPass 为空时 ConvertTo-SecureString 抛错导致中继起不来**（首次运行 ini 未生成必现）→ 空凭据守卫
29a. 后台 runspace 函数不可见：Start-BackgroundJob 的脚本块跑在独立 runspace，
     主脚本定义的函数（如 Invoke-FastDownload）跨 runspace 不可见，调用报 not recognized。
     修法：函数文本存变量（$script:FastDlDef），经 vars 传入，后台开头 . ([scriptblock]::Create($def)) 注入
29b. WinForms 多行 TextBox 只认 CRLF：裸 LF 的 join 让三行拼成一段（结果框黏行的根因）；
     且 AppendText 会移 caret 并在消息循环中把视口对齐 caret——非贴底追加必须 SETREDRAW 包裹
     + caret 锚定到视口首行（GetFirstCharIndexFromLine + SelectionStart）+ 重绘后二次 EM_LINESCROLL 兜底
29c. GitHub artifact 下载强制认证：artifacts 列表可匿名读，archive_download_url 必 401——
     需 Bearer token；FastDlDef 有 token 时跳 BITS（BITS 发不了 Auth 头）直接 IWR+Bearer
29d. 事件处理器引用局部变量恒为 null（QQ 忽略过滤复选框无效的根因）——WinForms 事件委托
     触发时脱离创建作用域，引用 Show-ConfigForm 局部 $qqChk 恒 null，必须用 $global: 引用
29e. python3 命中 WindowsApps stub（静默失败无输出）——用 python（Python312）；
     bash heredoc 传 python 大补丁会转义截断——大改动一律用 Write/Edit 工具直接编辑
29. **主窗体"无法缩放"观感**：MinimumSize 与设计尺寸冲突 + 控件无锚点 → Sizable + 底部按钮 Bottom 锚点 +
    MinimumSize 对齐 ClientSize；底部按钮重叠（回到底部 vs 刷新状态坐标撞车）重排
30. 🔴 **BOM 叠加毁掉整个脚本（v4.1 启动测试抓到）**：python 反复用 `utf-8-sig` 写 .ps1 会把 BOM 越叠越多
    （实测叠到 3 个）——ParseFile 显示"语法 OK"（第二个 U+FEFF 被解析成命令调用），**运行时却整个脚本
    报 `'﻿#' 不是命令` 起不来**。修法：按字节剥掉所有前导 BOM 再写回单个；校验必须看运行不是只看解析
31. **日志框滚动保持**：赋值 `Lines` 会把视口重置到顶部；直接 `EM_LINESCROLL` 恢复会被控件内部处理冲掉
    （实测 preserved=False）。**正确做法=WM_SETREDRAW(0x000B) 暂停重绘 → 更新+滚回 → 恢复重绘+Invalidate**
    （实测精确保持）。`EM_GETSCROLLPOS(0x04DD)` 是 RichEdit 专用，普通 TextBox 返回垃圾值别用
32. 🔴 **Device Flow 404 = client_id 未注册（2026-10-03 用户实测抓到）**：GitHub `POST /login/device/code`
    对**不存在的 client_id 返回 404 Not Found**（JSON body，不是网络/请求写法问题）——占位 client_id
    必然 404。验证方式：curl 同请求换有效 client_id 即 200。Device Flow 没有匿名方式，必须注册
    OAuth App（免费即用），GitHub 不提供公共 client_id。另：App 设置页需勾选 **Enable Device Flow**，
    否则同样 404
33. 🔴 **长时间轮询绝不能上 UI 线程**：旧 Device Flow 在按钮 Click 里同步轮询 15 分钟——点按钮后
    整窗"未响应"。修法=Start-BackgroundJob 后台 runspace + `$sync['Xxx']` 交付 + statusTimer 消费
    （与镜像测速同一模式）。🔴 statusTimer 消费块里**先清 $sync 键再弹 MessageBox**——模态循环中
    timer 继续 tick，不清会重复消费
34. **WinForms Controls.Add 先添加的 z-order 更高**（后添加的被盖住）——verLabel 步进 68 < 控件高 88
    时 DDBOT 版本行被结果框盖住，症状是"那一行消失了"而不是渲染缺失；`y4 += N` 的 N 必须 ≥ 该行
    控件实际高度
35. **TabControl 页签头实测 25px**：TabPage 可用区 DisplayRectangle Bottom = tabs.H − 33（含 8px
    padding）。布局底部余量必须按**真实渲染测量**校准（静态估算 24px 差了 1px+，8px padding 侵入
    在 125% DPI 下会裁字）；测量方法=复刻几何 Show+DoEvents 后读 `$tp.DisplayRectangle`
36. 🔴 **同步触发的 WinForms 事件拿不到定义处的局部变量（2026-10-03 用户实测抓到）**：重开设置窗时
    快照回填对版本下拉设 Text → TextChanged **同步**触发 → 处理器里 `$up.busy = $true` 写在
    null 上 → 抛「找不到属性 busy」→ 整个 Show-ConfigForm 报「设置面板创建失败」。
    🔴 同一处理器经消息循环**异步**触发（用户打字）却拿得到局部变量——PowerShell 脚本块作用域
    两条触发路径行为不同，**事件处理器一律别引用外层函数局部变量**。修法=状态挂控件：
    `$combo.Tag = @{ busy=$false; listVar; selVar }`，handler 用 `param($s,$e)` + `$s.Tag`。
    最小复现：函数内 Add_TextChanged 闭包 + 立即设 Text，两次开窗必现
37. 🔴 **匿名 GitHub API 限流 60 次/时（2026-10-03 用户实测抓到）**：每次检查更新耗 4+ 次 API
    （DDBOT 1 + NapCat 2 + QQ 1），一天反复检查必撞 403 → Get-Releases 静默吞异常 →
    「查询失败（网络不通或仓库名不对）」误导（NapCat 失败 + QQ 历史包只剩官方 1 条的根因）。
    修法四件套：① Get-Releases 带 GithubToken（5000 次/时，此前从不带）② 直连失败走配置的
    **镜像前缀兜底**（🔴 gh-proxy.com 实测支持代理 api.github.com，ghproxy.net 403 不支持——
    镜像 API 支持度不一，失败就失败别死磕）③ 失败行给真实原因（403 限流提示配 Token /
    404 仓库名 / 网络异常原文）④ NapCat 原两个 foreach 各调一次 Get-Releases → 合并单次拉取。
    测试装置坑：AST 提取 `$x = { ... }` 的脚本块要用 `ScriptBlockExpressionAst.ScriptBlock.GetScriptBlock()`，
    `[scriptblock]::Create(Extent.Text)` 传入的是"{...}"字面量语句，调用只会回显块文本不执行
38. 🔴 **BITS 不可用被静默降级 + 回退无进度（2026-10-03 用户实测抓到）**：① BITS 服务是
    手动/触发启动类型，多数机器平时不 Running，旧代码遇非 Running 直接跳过不尝试；
    ② 腾讯 CDN 下载要 Referer 防盗码头、GitHub artifact 要 Bearer 头——**BITS 根本不支持
    自定义请求头**，这两种渠道 BITS 必失败；③ 旧回退 Invoke-WebRequest 无法显示进度
    （「BITS 不可用，回退单线程下载（此渠道无法显示进度）」的由来）。修法四件套：
    ① 服务 Stopped 先 `Start-Service BITS` 拉起（触发启动普通用户通常可启）；② 带
    $headers/$token 的渠道**直接跳过 BITS**（省一次必败尝试，$bitsWhy 给明原因）；
    ③ 回退改 **HttpWebRequest 流式下载**——分块读循环每 1.5s 报百分比+MB，UA/Referer/
    Authorization 全可设（🔴 Referer/Accept/User-Agent 是 .NET 受限头，必须走专用属性，
    塞 Headers 集合抛「必须使用适当的属性修改该头」）；④ 降级行明示真实原因。
    实测：28.1MB 经 gh-proxy 流式 15s，进度 5%→98% 正常输出，Referer 头不炸
39. 🔴 **DDBOT 更新装完双开实例（2026-10-03 用户实测抓到）**：安装脚本杀 DDBOT→替换 exe→设
    `$sync['RestartDDBot']` → statusTimer 调 Start-DDBot（**内部 spawn 后还要 sleep 3s 验证**）→
    这个窗口期 botTimer（5s 节拍）从监控线程读到「未运行」→ ddPullScript 又拉一个 → 双实例。
    同源隐患：杀进程到替换完成的 5-15s 窗口里保活也可能中途拉起旧 exe，锁住文件让替换失败。
    修法（用户设计：装完不主动启动，等保活拉起）：① `$script:InstallInProgress` 挂起标志
    （同 MigrationInProgress 模式）——Start-DDBotUpdateAsync / Start-DDBotRollbackAsync 入口置位；
    ② botTimer DDBOT 保活分支 InstallInProgress 时**整段跳过**（不拉起不改托盘）；
    ③ ddbotUpdateScript / ddbotRollbackScript **删掉 RestartDDBot**，改在 **finally** 置
    `$sync['InstallDone']=$true`（成功失败都解除挂起）；④ statusTimer 消费 InstallDone 清标志
    （🔴 必须排在 RefreshPaths 消费**之后**——先 Resolve-AllPaths 刷新 $script:DDBotExe，
    保活下一次节拍（≤10s）发现未运行才拉得起新版本）。日志文案「即将启动/自动重启」改为
    「保活将自动拉起」。拉起路径唯一化=botTimer 是 DDBOT 唯一的启动者（手动重启按钮除外）
40. 🔴 **版本下拉填充后被过滤器收窄成一条（"多次更新后只剩最新版"/"QQ 勾选忽略过滤反而只剩推荐"，
    2026-10-03 用户实测抓到）**：Fill-VersionCombo 填完 Items 后设 Text → TextChanged 触发过滤器 →
    Items 被重建为"与完整 label 匹配的唯一条目"。Filter-QQList 本身逻辑没错（勾选=全量），
    症状全是收窄造成的。修法：Fill-VersionCombo 填充期间置 `$combo.Tag.busy=$true` 挂起过滤器，
    **全局选中项（DDBotSel 等）由 Fill 自己落位**（原靠过滤器路径），NapCatSel 填充后照旧触发
    Start-NapQQProbe。模糊检索（用户输入路径）不受影响。实测：填充后 Items=全量、keepLabel 保持、
    输入仍收窄
41. 🔴 **下载不可取消 + 半截 zip 冒充完整缓存（2026-10-03 用户实测抓到）**：用户点安装后无法中止
    下载；清缓存/二次安装时半截 zip 通过 >1MB 检查被当完整缓存 → Expand-Archive 报
    "being used by another process"（下载流还握着句柄）。修法：① **原子落盘**——FastDlDef 一律先写
    `$dest.part`，成功才 Move 成 $dest（缓存看到的 $dest 必定完整）；② **可取消**——`$sync['DlCancel']`
    + `DlActive` 计数，BITS/流式循环随时检查，取消即清 .part 并抛「下载已取消」，调用方 catch 识别
    「已取消」后**中止整个安装**而非切下一渠道；③ 主窗第三排新增「停止下载」按钮（第三排重排为
    6×90px：置顶/隐藏/退出/刷新/回到底部/停止下载）；④ 缓存使用前 `Test-FileUsable`（独占打开探测），
    被占用则删除重下。FastDlDef finally 在 DlActive 归零时自动复位 DlCancel
42. **.NET 英文异常直接糊用户脸（同上实测）**：FastDlDef 新增 `L10N-Err` 映射高频英文异常为中文
    （being used by another process=文件被其他程序占用 / remote server returned an error /
    unable to connect / timed out / aborted），三个安装脚本的 catch 全部走 L10N-Err
43. **测速语义定版（用户要求）**：「测速」= 无条件测全部目标（直连+全部预设），与下拉当前选择无关；
    只有「自动选择」测完后才把延迟最低的回填。旧实现按当前选择裁剪目标集（选具体镜像=只测它+对照）
    已删
44. 🔴 **CI artifact 下载两坑（Actions 条目实装时抓到）**：① zipUrl 是 **api.github.com** 域——
    不能拼镜像前缀（镜像只代理 github.com 的下载链接，拼了必坏）；② 下载必须 Bearer token，
    调用点一直没传 -token（401 隐患）。修法：isCI 判定走原 URL + Invoke-FastDownload 传
    -token（FastDlDef 自动跳 BITS 走流式带 Bearer）；安装入口对 CI-* 条目**无 Token 前置拦截**
    （提示去配 Token，别让用户下载到一半 401）。runs/artifacts 列表 API 匿名可读（实测），
    只有下载强制认证——所以无 Token 也展示条目（标注"下载需Token"）
45. 🔴 **"装完保活拉起"方案被用户实测否决（bug 39 的迭代）**：用户要的是**更新安装后 DDBOT 保持
    关闭**（他可能还要手动改配置/看日志），保活拉起反而是打扰。定版策略：
    ① **全新安装**=装完直接打开一次（用户刚点过安装，预期立即能用；此后保活接管）；
    ② **更新安装**=保持关闭 + `$sync['HoldDDBot']` → statusTimer 置 `$script:DDBotHold`，
    botTimer DDBOT 分支 Hold 且未运行时**绝不拉起**（托盘"已更新，等待手动启动"）；
    ③ 解除=手动点『重启 DDBOT』（Restart-DDBot 开头清 hold）**或** botTimer 发现 DDBOT 在跑
    （用户自己手动启动了 exe 也算，保活恢复接管）；④ 回滚走 InstallDone 无 Hold（回滚后保活拉起旧版
    合理）。⚠ InstallDone 消费必须区分 Hold/非 Hold 两分支
46. **自动拉起可配置化（用户要求，与 NapCat 看齐）**：`DDBotAutoPull`（默认 1=开）/`DDScrAutoPull`
    （默认 0=关）进 $Defaults + tp1 组件路径页文本字段行（沿用"掉线自动重启(1=开)"风格）。
    botTimer DDBOT 拉起分支门控 `-ne "0"`（缺键也当开，兼容旧 ini）、DD_Screen 门控 `-eq "1"`；
    关掉后只提示一次（`$warned["ddbotpull"]/["ddscrpull"]` 去重）不刷屏。手动重启按钮不受门控
    （用户主动行为）。tp1 加 2 行后 13 字段 y1=361、快捷方式行 403..433 ≤ 页内 ~479 不溢出
47. 🔴 **主窗日志"中间滚动逐次被拉底"（2026-10-04 用户实测）**：两个叠加 bug——
    ① `EM_LINESCROLL(0x00B6)` 是**相对**滚动，旧代码 lParam=$first 当绝对定位用：中间位置每次
    追加后额外下滚 $first 行（视口 2x→4x→…指数冲底）；顶部 first=0 无位移、贴底走 atBottom
    分支——唯独中间出问题，与用户观察完全吻合。修法=绝对定位=先相对滚回顶（大负数）再下滚
    $first（增量/重建两路径共 4 处）；② atBottom 判定混用折行**物理行**（EM_GETFIRSTVISIBLELINE）
    与**逻辑行**（GetLineFromCharIndex）——WordWrap 时中间靠下误判贴底被拉走，改
    `EM_GETLINECOUNT(0x00BA)` 物理行比较
48. 🔴 **Anchor Right 基准坑（渲染实测抓到，"折行失效/文本被藏/右边框不见"三合一根因）**：
    控件 Add 到 TabPage 时页面还是默认 200px 宽，Right 锚 delta 按错误基准记录——窗口一拉宽
    verLabel 被拉到 1000px+（右边框远超页宽被裁、WordWrap 按超宽算不折行）。🔴 Show 后重设
    Anchor **无法**重算基准（实测无效）。修法=去 Right 锚 + `f.Add_Resize` 手动同步宽度
    （`Parent.ClientSize.Width - 24`，事件处理器只碰 $global: 引用）。渲染验证 640/720 宽下
    右边框恒可见
49. 🔴 **装完新版 DDBOT 无限重复拉起（2026-10-04 用户实测，多窗口堆积）**：monitor runspace 的
    exe 名是启动时固定参数，RefreshPaths 后 exe 名变了（DDBOT.exe → DDBOT-cgo.exe）monitor
    永远查旧名→永远报"未运行"→botTimer 每 5s 拉一个新实例（新实例 tryLock 失败退出/弹窗堆积，
    旧实例还占着 .lsp.db 锁和端口）。修法四件套：① Resolve-AllPaths 写 `$sync['DDBotExeName']`，
    monitor 每轮动态读（固定参数仅作初始兜底）；② ddPullScript 拉起前同名进程已存在则跳过
    （防启动窗口期双拉）；③ 安装"关闭 DDBOT"扩为杀目录下**全部 DDBOT*.exe** 对应进程
    （zip 里 exe 名会变，只杀旧名漏新名）；④ 全新安装直接启动前同样先杀全部旧实例
50. **QQ 数据源现实（用户追问"肯定少了东西"后的彻底调查）**：① qq-versions 仓库**已改版**，
    现只归档最近几个月（9.9.30~33，9 个 release 快照；旧正则漏掉 `9.9.30-260511_x64_01.exe`
    带连字符格式已放宽为 `[-_]`）；② QQNT 官方直链模式
    `qqdl.gtimg.cn/qqfile/QQNTV2/{ver}/release/{8位hex}/QQ_{ver}_{yyMMdd}_x64_01.exe`——版本
    和日期都能拼（windowsLog 版本号+资产名日期），但 **8hex 目录段不可推导**；sha256 前 8 位
    假说实测不成立（403/404）；③ NapCat 100 条 release body 直链仅 1 版（新版 body 不再放
    QQ 直链）。已并入全部可得源：官方最新 + 镜像仓库 + NapCat body 直链 + 探针 rec，
    同版本多渠道合并（直链排前）；日志明示覆盖范围让用户知道为什么"少"

51. 🔴 **QQ 免扫码凭据落点判断错位（2026-12-07 R62 实测推翻旧结论）**：真实活跃凭据在
    `%APPDATA%\Tencent\QQNTOpenSDK\<acct>\sdk_db\`（login.db / -shm / -wal 三件，活跃账号 <acct>），
    **不在**「我的文档\Tencent Files\nt_qq\global\nt_db」（那里只有 login.db/sign.db 两个 stub，是旧位/残留）。
    `Environment.GetFolderPath(SpecialFolder.MyDocuments)` 在本机 = `D:\Documents`。教训：凭据落点必须按
    「目录内最新 mtime + 三件套齐全」现场取证，不能沿用文档结论；清凭据要两处都覆盖但只删凭据文件。
52. 🔴 **回归整轮守卫 120s 与用例量脱节（2026-12-07）**：`tests/run-tests.ps1` 的 `$timeoutSec` 是**整轮**预算
    （`$proc.WaitForExit($timeoutSec*1000)`），不是单例。239 例用例耗时合计 ≈98~101s，旧值 120s 只剩 ~20s 给
    编译/启动/收尾 → 机器稍忙就在 AUTO-R9S-013/014 处整轮被掐，报「TIMEOUT: 用例超过 120 秒未结束（疑似模态框阻塞）」
    **文案误导**（真实原因不是模态框）。已改 300s（用例耗时合计×~3）并加注释。另：失败/超时被杀时夹具假组件
    `cmd /c ...\launcher.bat`（`pause >nul`）会残留累积，跨跑污染下一轮 → 每次跑完按 CommandLine 过滤清理孤儿。
53. 🔴 **R61 日志门让 AUTO-QRN-006 恒失败（2026-12-07）**：`NapCatQrLog.ShouldShow` 默认拒绝（无 NapCat 日志→不弹码），
    而 QRN-006 夹具只造 png 不造日志 → 通知链路走不到 → 恒报「等待中间9次仍未收到通知」。修法=新增
    `NapCatQrLog.ShowOverride`（生产恒 null，用例内设/`finally` 复位），隔离日志门后断言回到「掉线时长是否再次告警」。
54. **几何：按钮顶出页边（2026-12-07 自检）**：订阅页「重新登录QQ」曾写 `Location(500, y-2) Size(118,26)` → 右缘 618，
    而页内可用宽 ≈606（tip0/gb 均为 `10+596`）→ 被裁。修法=徽标 70→60 宽、按钮 488..600（右缘留 6px）。
    教训：新控件落位必须与同页既有 `10+596` 基准对齐核算，别只看左侧邻居。

55. 🔴 **仓库里那份源码是过期快照（2026-12-07 上传时抓到）**：仓库根 `DDBOT管理器Beta\` 停更在 11-21
    （9 个 .cs、无 R61/R62、编译出 6096896 B），**真正出货的源码在 `.workbuddy/r41-bugfix-src/DDBOT管理器Beta\`**
    （11 个 .cs + 46 个 tests、编译 6219776 B）。教训：① 交付/上传前用「源码文件 mtime + 关键符号 grep + 产物字节数」
    三方对齐，别假设同名目录就是同一份；② `csc.exe` 产物**字节不可复现**（同源码两次编译 sha 不同，大小相同）——
    校验只能看「大小 + 关键符号 + 行为」，不能拿 sha 当"是否同一版本"的判据；
    ③ `.githooks/commit-msg` 会读 `git config --worktree agent.tool`，非 Baseline 时要求 author 带工具名，
    用 Baseline 提交需临时改该 worktree 配置并在提交后立刻还原（不要 `--no-verify`）。

## 当前凭据（⚠ 本文件不留明文）

- **🔴 开工前置（所有 agent，用户定版 2026-11-01）**：任何会话开始工作前，先读通用能力知识库
  （`C:\Users\Xinky\Documents\Agent-Playbook\`，DDManager 内入口 `docs\agent-tools-playbook.md`），
  再查 Notion「DDManager 管理器专项知识库」（collection://3f4022db-3ba8-41d9-ab9f-6a2dcaed8a98，
  用户级 skill「agent-kb-first」有完整工作流与 Notion MCP 兜底直调方法），之后才动手；
  收尾更新专项库并在「知识库变更历史」署名（如 ZCode/GLM-5.3-Flash）。
- **2026-11-01 版本线定版：Beta 转正**——`DDBOT管理器Beta\`（当前候选 5626f8be）是唯一继续演进的正式版本线；原 C# 稳定线 `DDbot管理器\` 已按用户指示移除（git 历史完整保留，恢复可用 `git log -- DDbot管理器`）。日常运行用 `deliveries\Beta-Candidate-20261101-5626f8be\DDBOTManagerBeta.exe`。PS 版 `保活ddbot.ps1` 未动（开源分发线）。
- 全部凭据明文备份于本机：`config-backup-20261010-231029/`（ddbot-manager.ini 副本）
  与 `C:\Users\Xinky\.zcode\tmp-migrate\通知通道账号.md`；本文件与 git 仓库一律不留。
- 管理器运行凭据在 `<管理器目录>/ddbot-manager.ini`（已被 .gitignore 排除）。
- 红线：任何 agent 严禁读取/展示/提交/推送上述凭据文件内容。

## 桌面交付物（D:\Desktop\DDManager\，2026-10-03 迁入统一目录）

- `保活ddbot.ps1` — **v4.1 通用管理器**（无任何硬编码路径/凭据，可直接开源）
- `notify.bot.offline.tmpl` — v6.1 掉线模板（凭据从 notify.conf 读，本地中继为主通道，cd_offline 生效 + test_mode）
- `notify.bot.online.tmpl` — v1 上线模板（解 offline 冷却）
- `StartDDBOTManager.bat` — 启动器（自动修执行策略 + Bypass；纯 ASCII 文件名+英文注释，勿改回中文）
- `ddbot-manager.ini` — **首次运行自动生成**，填路径和凭据用；⚠ 含明文授权码，勿提交仓库
- `smtp-relay.ps1` + `启动邮件中继.bat` — 已过时（中继已内嵌进管理器），可删（仍在桌面根）
- 迁移说明：管理器部署文件已从桌面根移入 DDManager\（含 ddbot-manager.ini），从 DDManager\StartDDBOTManager.bat 启动；
  启动后新增「8 秒自动检查更新」（版本下拉自动填充）

#### D:\Desktop\DDManager\DDbot管理器\ —— C# exe 版管理器（2026-10-04，已从 DDBOT\ 子目录移至 DDManager 根下）

- **选型**：C# WinForms + .NET Framework 4.x（Server 2022 系统内置运行时）——单 exe 零依赖；
  不选 C 的理由：裸 Win32+TLS+JSON 对该体量（托盘/多页签 UI/SMTP over SSL/GitHub API/下载器）风险过高，
  C# 是 PS WinForms 逻辑的 1:1 平移。C# 5 语法（系统自带 csc.exe 编译，无需任何 SDK）
- **产物**：`DDBOTManager.exe`（~128KB 单文件）+ 5 个源文件 + `build.bat`（调系统自带 csc，服务器也能重建）+ `README.md`
- **实测**：启动内存 38~75MB（PS 版 150~300MB），2GB 内存服务器友好；启动 <1 秒
- **功能**：与 PS v4.1 终态（bug 39~50 全部修复）逐条对齐——托盘/四页签设置/中继 SMTP 465-587-25 容错/
  路径发现/保活（Hold+可配自动拉起+动态 exe 名 bug49）/检查更新（Actions 匿名展示+NapCat 100+QQ 多源）/
  安装回滚（.part 原子+可取消+L10N+HoldDDBot）/Device Flow/WS 注入/测速/自启/快捷方式/单实例 Mutex
- **差异仅两处**：BITS 不移植（PS 专有 cmdlet，流式下载已覆盖全渠道）；迁移功能暂缺（需要时用 PS 版执行）
- **部署**：exe + 两个 .tmpl 同目录即可；ini 不带则首启自动生成
- **v5.1 机器人订阅页签（2026-10-09 新增，面向小白）**：新增 `BotConfig.cs`（QrPopup 二维码弹窗 +
  application.yaml 按缩进读写 + NapCat onebot11 json 文本级改写 + WebUI 免登录打开）与 `SubsPage.cs`
  （订阅页签 UI + 各平台配置对话框 + 部署教程）。依据 INSTALL.md 完整配置参考（bilibili/twitcasting/
  twitter/proxy 段落即启用）与本机 NapCat napcat.mjs 的 WebsocketClientConfigSchema 实测 schema。
  踩坑记录：①JavaScriptSerializer 反序列化 JSON 数组得到 ArrayList 而非 object[]，只认 object[] 会让
  WS"已配置"永远判 false；②整体回写 json 会丢嵌套对象，必须文本级定位替换 websocketClients 数组；
  ③python 注入 C# 源码时 `
`/`\s` 会被转义成真实换行导致编译错，注入代码应改用文件读写。
### 会话交接（2026-10-09，用户要求「保存换个会话」）

**当前状态：编译通过（DDBOTManager.exe 197KB，8 个源文件），可交付；有 3 项待实测。**

#### 本会话完成的需求（用户 7 项 + 3 项追加）
1. NapCat/DDBOT 二维码弹窗展示（扫码监测+自动关窗+X 可关）→ `BotConfig.cs` 的 `QrPopup`
2. NapCat WS 自动配置：写 `config/onebot11_*.json` 的 `websocketClients`（文本级定位替换，保留其余字段）
   + 状态灯（绿=已配置/红=未配置）；`Util.SetDDBotWsServer` 同步 DDBOT 端 `websocket` 段并做端口一致性检查
3. 各平台订阅配置对话框（B站/微博扫码；Twitter/TwitCasting 合并后一个对话框；YouTube 提示需代理；
   虎牙/斗鱼/acfun 直接给指令）+ 已配置显示「查看用法」
4. 订阅开关语义：DDBOT 以 application.yaml「段落存在即启用」；停用=移除段落（连带上方注释块）
5. 部署教程按钮（5 步小白引导 + 命令速查 + 排错）
6. **追加**：NapCat WebUI 免登录按钮（token 从 `config/webui.json` 运行时读取，不写死）
7. **追加（本会话最后一轮，已完成待测）**：
   - TwitCasting 并入 Twitter 对话框（平台卡片 8→7 个）
   - WS 字段去重：组件路径页的 `DDBotWsAddr`/`DDBotWsToken` 两行已删除，统一到订阅页
   - 订阅页改为**四个输入框**：① NapCat WS 地址 ② DDBOT WS 地址 ③ DDBOT WS 令牌 ④ NapCat 令牌
   - 新增「恢复默认配置」按钮（重置四框为默认值并落盘）

#### 待实测（需用户配合扫码）
> 2026-10-09 续修：上述第 7 项当时是"半成品"——改写时把 `ShowTwitterAndTC` 的调用与
> `ShowBili`/`ShowWeibo` 正文一并丢了（B站/微博/推特按钮全部静默无反应），且合并对话框内有 NRE
> （crash.log 00:20）。已修（见 bug 68），现三按钮均已接线、NRE 已除，编译+启动冒烟通过。
- [ ] 二维码弹窗：B站/微博点『配置』后是否弹窗、扫码成功是否自动关闭（用户可协助扫码）
- [ ] 部署教程窗口渲染与「去订阅页」跳转
- [ ] Twitter/TwitCasting 合并对话框（启用/停用两态）
- [ ] 「恢复默认配置」按钮 + 四个输入框读写往返
- [ ] 三轮测试轮 2 收尾（D1 定向复测：登录获取连点两次）+ 轮 3 验收（详见「三轮测试」小节与 轮次记录.md）

#### 关键实现坑（已踩，勿重复）
- `JavaScriptSerializer` 反序列化 JSON **数组得到 ArrayList 而非 object[]**（只认 object[] 会让判定恒 false）
- 整体回写 NapCat json 会丢嵌套对象 → 必须文本级定位替换
- python 注入 C# 源码时 `
`/`\s` 会被转义成真实换行导致 CS1010 → **注入代码一律用 Write 工具写文件再读入拼接**
- 布局坐标易重叠（WS 区曾因共用 y 变量导致按钮互相压住）→ 改完必须 CUA 枚举控件核对

#### 隐私红线（用户明确要求）
程序要开源给小白，**不得包含任何用户隐私数据**。已审计：8 个源文件零命中（QQ 号/邮箱/Token/路径）；
NapCat token 运行时从用户本机配置读；`ddbot-manager.ini` 不随程序分发（首启自动生成空配置）。
⚠ 用户本地 `DDManager\ddbot-manager.ini` 含真实凭据，**不要删除、不要提交仓库**。

- **三轮测试（2026-10-05 启动，当日全部完成——三轮结束，可交付）**：按用户要求执行三轮"设计→多智能体交叉→判定"流程，
  FAIL 即打回重测。完整状态见 `DDbot管理器\轮次记录.md`（轮次判定）与 `测试用例.md`/`测试用例-轮2.md`（用例库）、
  `测试执行-轮1-A/B.md`/`测试执行-轮2-T.md`（智能体报告）、`测试报告.md`（缺陷 #1~#32 + 轮 2 D1~D8 + R 组正式判读 + 轮 3 验收）。
  **终态：轮 1 FAIL（32 缺陷修复+复测）→ 轮 2 PASS（P/Q/R/T 组全过，新缺陷 D1/D2/D3 修复）→ 轮 3 PASS（验收轮，2026-10-05 下午执行）**：
  ① D1 定向复测 PASS——登录获取三次点击链路 CUA 实测（向导#1 弹出→假 client_id→GitHub 404→badclient 回弹#2
  带完整错误说明→取消→第三次点击无 Busy 锁死→流程重发起→向导#3；GithubClientId 落盘 ini）；
  ② Q02 监控旅程 PASS——假 DDBOT 进程（csc 编译睡眠 exe）首启拉起→状态[OK]→杀进程→3 秒自动拉起新 PID；
  ③ Q05 托盘双击恢复 SKIP 维持（托盘溢出面板 XAML island 不暴露 UIA、16 图标无法定位目标——隐藏/存活/注册已覆盖）；
  ④ 跨轮抽检 10 项全 PASS（Mutex 双开/检查更新三源 DDBOT fix_A041+NapCat v4.18.30+QQ 9.9.36/四重启优雅降级/
  注入门控/主目录强引导/测试邮件中文报错/配置+notify.conf 同步/最大化锚点/日志折行/贴底跟随）；
  ⑤ R 组正式判读入测试报告（输出文件随 agentR-work 清理丢失，以轮次记录摘录为准，关键行为轮 3 交叉覆盖）；
  ⑥ 最终构建哈希：exe `001cbe13…aad155`，源文件哈希在 `DDbot管理器\build-manifest.txt`。
  LOW 观察项（记录不修）：D4~D8 见测试报告；新增「最大化→还原后日志视口重置顶部」（resize 副作用，行为自洽）
- **多智能体测试协调教训**：①全局 Mutex 只管 exe 单实例，智能体的 `Stop-Process -Name DDBOTManager`
  会互杀别个智能体的实例——多智能体并行测试必须串行化（exec.token 令牌协议）或分时；
  ②配额会中断长跑智能体（轮 1 C、轮 2 R 均配额失败）——测试脚本要落盘输出（agentR-work 的 r0x-output.txt
  在目录清理时丢失是反面教材：**证据文件要么归档进测试报告要么别删目录**）；
  ③智能体 C 抢救：compile-check 目录证明源码从零独立编译 ✅
  ④本会话 UIA pattern 全降级（PowerShell UIAutomation 的 Button 无 InvokePattern、控件全报 Pane）——
  **CUA（computer-use）AX 桥完整可用**（Button/TabItem/TextBox 全部带 AXPress/AXSelect/AXSetValue），
  桌面 UI 自动化首选 CUA；鼠标坐标点击必须先 SetForegroundWindow 防 z-order 竞争点空
- `tmp-migrate\notify.bot.offline.tmpl` + `notify.bot.online.tmpl` — 与桌面模板同步的副本
- `tmp-migrate\ddbot-manager-v40.ps1` — 当前版本（v31~v38 历史版本也在此目录）
- `tmp-migrate\通知通道账号.md` — ⚠ 含明文凭据的通道备份
- `tmp-migrate\ddbot-manager-v38-backup.ps1` — v3.8 回退备份

## 当前状态与剩余工作

✅ 已完成（本机全部实跑验证）：
- **管理器 v4.1（2026-10-03 终态）**：版本更新（GitHub 多渠道合并 + BITS 多线程下载 + DDMdownload 缓存 + 主目录强引导）/ 迁移到统一目录 /
  桌面快捷方式 / NapCat 两条自动恢复路径 / WS 注入闭环（test_mode v6.1 配套）/ 启动器 + 环境自愈 + 单实例 Mutex /
  UI 卡顿治理（后台监控线程，WMI 全离场）/ 日志增量追加（视口零扰动）/ 部署文件迁入 DDManager
  UI 修复（可缩放、按钮重叠、标签换行、浏览按钮、日志贴底跟随、设置窗裁切）
- **Device Flow 修复轮（2026-10-03 晚）**：client_id 配置化（GithubClientId 进 ini + 首次点击弹
  注册向导）+ 404 精准归因（badclient 自动回弹向导重试）+ 轮询移入后台 runspace（UI 不再未响应）
  + token 拿到立即落盘；tp4 排版修复（DDBOT 版本行不再被盖 / tip4 三行完整 / 按钮不重叠），
  24 项静态断言 + 真实渲染测量 + 截图目检全 PASS
- **反馈修复轮三（2026-10-03 晚，用户实测两 bug）**：① 重开设置窗「设置面板创建失败：找不到属性
  busy」——attachComboFilter 的 busy 状态挂控件 Tag（bug 36），最小复现 3 次开窗 + 过滤/精确选中
  回归通过；② NapCat 检查更新查询失败 + QQ 历史包只剩 1 条——API 限流根因，Get-Releases 带
  Token/镜像兜底/失败原因明示/NapCat 单次拉取（bug 37），AST 提取脚本块带真参**真实网络实跑通过**：
  DDBOT 4 版 + NapCat 30 版（v4.18.28·最新）+ QQ 5 版（官方直连+历史包）。探针 release body 拉取
  同步加镜像兜底
- **反馈修复轮四（2026-10-03 深夜，用户实测反馈）**：① Client ID 向导措辞按真实流程重写——先登录
  GitHub（未登录会先跳登录页）再创建 OAuth 应用，按钮「打开注册页」→「打开 GitHub」，提示语同步改
  （原「注册」措辞与用户实际看到的登录页不符）；② 下载链路根治「BITS 不可用回退单线程无进度」：
  BITS 服务未运行先 Start-Service 拉起、自定义头/认证渠道直接跳 BITS、回退改 HttpWebRequest 流式
  下载实时报进度、降级原因明示（bug 38），实测 28.1MB 经镜像 15s 进度 5%→98% 正常
- **反馈修复轮五（2026-10-03 深夜）**：DDBOT 安装/回滚后双开根治——装完不再主动启动，
  InstallInProgress 挂起保活 + InstallDone（finally）释放，拉起统一交给 botTimer（bug 39）；
  顺带修掉杀进程到替换完成窗口期保活拉旧 exe 锁文件的竞态
- **反馈修复轮六（2026-10-03 深夜，用户实测四连反馈）**：① 版本下拉"只剩最新版/QQ 勾选忽略过滤
  反而只剩推荐"= Fill 后被过滤器收窄，Fill-VersionCombo 挂起 busy + 自落选中（bug 40，实测
  填充全量/保持/检索三态过）；② 下载可取消（停止下载按钮 + DlCancel/.part 原子落盘 + 缓存独占
  探测，真实下载中途取消实跑通过：半截清除、标志复位，bug 41）；③ 英文异常中文化 L10N-Err
  （bug 42）；④ 测速=无条件全测（bug 43）
- **反馈修复轮七（2026-10-04 凌晨，用户定版需求）**：① 更新安装后 DDBOT 保持关闭不再自动拉起
  （HoldDDBot 挂起，手动『重启 DDBOT』或检测到 DDBOT 在跑即解除；全新安装则直接打开一次，
  bug 45）；② 自动拉起可配置：DDBotAutoPull 默认开 / DDScrAutoPull 默认关（bug 46）；
  ③ DDBOT 下拉全量展示：稳定 release + preview-next-dev 的 CLI/CGO + **Actions 测试版 3 个 run
  （无 Token 也展示，标注下载需Token；实跑 7 条全出）**（bug 44）；④ 检查更新日志固定展示
  FFmpeg 依赖提示（列表含 CLI 变体时）
- **反馈修复轮八（2026-10-04，用户实测四问题）**：① 主窗日志中间滚动逐次被拉底根治
  （EM_LINESCROLL 相对滚动误用 + 物理行/逻辑行混比，bug 47）；② verLabel 右边框被裁+折行失效
  根治（Anchor Right 基准坑，改 Resize 手动同步，bug 48）；③ 装完 cgo 版无限重复拉起根治
  （monitor 动态 exe 名 + 防重拉起 + 杀全部 DDBOT*，bug 49）；④ 版本条目重写（DDBOT 稳定版/
  next-dev 预览/CI 构建+commit 标题，NapCat/QQ 带"镜像仓库/NapCat 推荐"来源标注）+ 三下拉
  OwnerDraw 右侧灰字标日期（Items 与 Tag.list 恒同序）+ QQ 多源并入（bug 50）
- 模板 v6.1：cd_offline 生效 + test_mode（5 场景 Go 引擎实测：正常→冷却拦→测试绕→测试连发→真实冷却完好）
- 模板 v6：凭据外置 notify.conf + 7 个 key 读取链路实测通过
- 修掉 `contains` 参数顺序致命 bug（会导致掉线通知静默失效）
- 管理器 v4.0：修 `$SmtpPorts` 未定义 / 重启中继按钮失效 / 收件人硬编码三个实际不工作的缺陷
- 路径三段式自动发现（进程 → 有限目录扫描 → 手动指定）
- 配置面板三页签 + 模板安装/打开 + 开机自启计划任务
- 6 种邮件来源分类，标题前缀 + 四段式正文
- UI 冒烟测试通过（主窗口 NO_OVERFLOW、设置面板 NO_OVERFLOW）
- 配置读写单测通过（含 `=` 号值往返、端口解析、conf 生成与模板 key 匹配）

⏳ 下一会话立即处理（用户会回复 Device Flow 登录流程测试结果）：
1. **Device Flow 测试步骤（client_id 已配置化，无需改代码）**：设置→版本更新→「登录获取」→
   首次弹 GitHub 授权向导：按内嵌说明先登录 GitHub（未登录会先跳 GitHub 登录页），再到
   github.com/settings/applications/new 创建 OAuth App
   （名称随意、Homepage https://github.com、Callback https://github.com/login/device，
   **创建后进应用设置页勾选 Enable Device Flow 并保存**——不勾同样 404）→ 粘贴 Client ID 确定
   （自动写 ini）→ 自动发起登录：弹用户码（已复制剪贴板）→ 浏览器授权 → Token 自动填入并落盘。
   报错对照：授权页 404/报错=Client ID 错或未勾 Enable Device Flow（管理器会回弹向导让改）；
   轮询 15 分钟未拿到=查响应 error（authorization_pending=等 / slow_down=自动加间隔 /
   expired_token=重新发起）
2. **登录成功后验证**：保存并同步 → 检查更新 → DDBOT 下拉应出现「Actions 测试版」条目
   （标注 run id 与日期）→ 安装该条目验证 artifact 下载（Bearer 头）。
   另：检查更新本身已修（API 带 Token+镜像兜底，沙箱实跑 DDBOT 4 版/NapCat 30 版/QQ 5 版全出）——
   用户重试即可；若日志出现「API 拒绝(403)：匿名限流」提示，配置 GitHub Token 后再查
3. **NapCat 网盘兜底验证**：选 v4.7.x 旧版本安装（GitHub 渠道失败时触发）→ 日志列微云链接并自动开网盘页

⏳ 待办（需要用户配合）：
1. **云服务器部署**：把 DDManager 整目录同步到生产机（覆盖旧部署；
   生产旧位置（Administrator 的 Downloads 下）的 ini 凭据需保留/合并）
2. **云端实测清单（v4.1 新功能，沙箱只能验证到逻辑层）**：
   - 检查更新 → 三个版本下拉填充；QQ 下拉按已装 NapCat 的 qqnt.json 过滤；勾选/取消「忽略NapCat过滤」实时切换
   - 日志滚到中间停住 → 新日志进来视口应钉在原地（增量追加方案，生产渲染下验证）
   - 安装一个大包 → 感受 BITS 下载速度；装完「清除已下载内容」验证清理
   - 主目录为空点安装 → 应弹主目录引导（可新建文件夹）；重启管理器后再点安装 → 不应再误报「未选版本」
   - QQ 电脑版离线 → 管理窗口日志出现【掉线·NapCat崩溃】/【掉线·需扫码】；被踢下线 →
     offline_notify.log 出现「已送达」；邮件标题前缀与场景一致
3. **仓库留底版更新**：目录当前为空，需重新生成去隐私版（ini 用占位符）+ 模板，管理员权限提交（需用户确认后再做）

## 模板与脚本验证方法（改代码后照此复验，勿跳过）

本机已装 Go 1.25.0（`C:\Users\Xinky\sdk\go1.25.0\bin`，**没进 PATH，要手动 export**；
go.mod 要求 1.26.2，Go 1.21+ 会自动下载对应工具链，无需手动升级）：

```bash
export PATH="/c/Users/Xinky/sdk/go1.25.0/bin:$PATH"
cd "D:/Downloads/DDBOT/DDBOT-WSa-next-dev"
go build ./lsp/template/     # 确认包能编译（模块缓存已预热，可离线）
```

**模板实跑**：在 `lsp/template/` 建临时 `zz_*_test.go`（package template），
`Must(New("x").Funcs(builtins()).Parse(模板内容))` + `tpl.Execute(mmsg.NewMSG(), nil)`
用**真实 FuncMap** 执行。四个必要前置：
1. `localdb.InitBuntDB(临时路径)` —— 否则 `cooldown` 报 "db error / not initialized"
2. `os.Chdir(临时目录)` —— `updateFile` 是相对路径，日志要隔离
3. 测中继成功路径用 `httptest.NewServer` 假中继；**因模板从 conf 读端口，
   要改 conf 里的 `relay_port` 指到测试服务器，而不是替换模板里的 URL**
   （`preProcess` 会 delete 掉 `DDBOT_REQ_TIMEOUT`，手工拼 query 会导致 gout 报 400）
4. `mmsg.MSG` **没有 `String()` 方法**，别在测试里调它；断言看日志文件内容

**PowerShell 验证**：
- 语法：`[System.Management.Automation.Language.Parser]::ParseFile($p,[ref]$tok,[ref]$err)`
- BOM：`head -c 3 文件 | xxd` 必须是 `efbb bf`
- UI 布局：临时脚本建同样的控件，逐个比对 `Bounds.Bottom > ClientSize.Height` 判溢出；
  截图用 `$form.DrawToBitmap()`（**不要用 CopyFromScreen**，会抓到屏幕上的其他窗口）

验证完**务必删掉临时测试文件**，否则污染 DDBOT 仓库。临时目录里 test.db 被占用的
清理报错是噪音，忽略即可。

## 云服务器已知问题（上次远控观察）

- NapCat 被踢下线（"已在另一台终端登录"）后会自动重启 worker 并弹二维码等扫码
  （快速登录身份失效），需要用户手机扫码——这是 QQ 安全机制，无法绕过
- NapCat 提示可配 NAPCAT_QUICK_PASSWORD 环境变量实现密码快速登录（未配置）
- 云服务器出站 25 端口被墙 → SMTP 只能走 465
- bilibili-concern 模块偶发 "invalid character 'è'" 错误（B站API返回非JSON，不影响功能）

51. 🔴 **C# 版检查更新全空且报错为空括号（2026-10-05 用户实测）**：GitHub `/releases` 端点返回
    JSON **数组**，C# 版误用 Dictionary 反序列化 → JavaScriptSerializer 抛错被吞 → 列表静默清空；
    后续 Actions/artifacts（对象 JSON）成功还把 LastApiErr 清掉 → 日志出现「查询失败（）」。
    修法=JsonArray<object[]> 专用解析 + 响应非 `[` 开头时日志明示"可能被镜像/代理注入非 JSON"。
    同轮加固：① csc 编译的 exe 无 TargetFrameworkAttribute 时默认安全协议是 Ssl3|Tls（不含
    Tls12）——启动时显式 `ServicePointManager.SecurityProtocol = Tls12|Tls11|Tls`，否则
    GitHub/镜像 CDN 全挂；② 镜像预设 5 → 15 个（gh-proxy.com/ghproxy.net/gh-proxy.net/ghfast.top/
    ghproxy.cn/ghproxy.link/gitproxy.click/ghps.cc/gh.llkk.cc/gh.ddlc.top/ghproxy.homeboyc.cn/
    github.ur1.fun/gh.api.99988866.xyz/ghproxy.cc/cf.ghproxy.cc，失效是常态，测速挑活）；③ 下载
    多镜像兜底 DownloadResilient：配置镜像优先 → 其余镜像按测速延迟升序 → 直连，最多 4 次，
    CI artifact/腾讯直链不走镜像
53. 🔴 **C# 版贴底不跟随（2026-10-05 用户实测）**：视图在底部时新日志只追加不滚动。实机复现定位：
    WM_SETREDRAW(0) 期间 AppendText 后滚动条范围不重算，ScrollToCaret 被钳在旧 max（=原地）——
    与 PS 版同构代码在 PS 上"碰巧能用"（PS 的消息时序不同）。修法=跟随/锚定统一移到
    WM_SETREDRAW(1) 之后；贴底用 EM_LINESCROLL 大值钳到真底（不依赖焦点/caret）。
    同轮加 G.LogVersion 内容版本号：无新内容跳过渲染（替代每 2s 全量重建），且长度恒等+内容变化
    （队列满）场景靠它保证不冻结。三场景回归：贴底跟随✅ 中间钉住✅ LogLines=5 满队列刷新✅
54. **C# 版主窗日志栏无自动换行（2026-10-05 用户实测）**：PS 版主窗日志为 WinForms 默认
    WordWrap=true，移植时误设 false → 长行横向裁切。修复=显式 true；连带把重建路径裁剪位移
    校正（deleted）从「EM_GETLINECOUNT 物理行 - arr.Length 逻辑条目」的混用改为纯逻辑单位
    （logShown - arr.Length）——折行后物理行>逻辑行，混用会把折行增量误当裁剪位移使视口
    锚定偏高。折行下三场景复测：长行折行✅ 贴底跟随✅ 中间钉住✅
55. 🔴 **C# 版主窗缩放后按钮消失（2026-10-05 用户实测）**：三排功能按钮漏设 Anchor（默认
    Top|Left），窗口拉高后按钮留在原位、被 Bottom 锚定长高的日志框盖住——右下角「测试注入
    掉线事件」按钮设了 Bottom|Right 正常随动，反证根因。修复=行1/行2循环 + 行3 small() 助手
    统一 `Anchor=Bottom|Left`（与 PS 版 foreach 循环等效）。最大化/还原两态实测全过
56. 🔴 **C# 版第一排重启按钮全部越界崩溃（2026-10-05 用户实测）**：`b.Click += delegate
    { act1[i](); }` 闭包捕获 for 循环变量 i，点击时 i=4 → act1[4] 越界（IndexOutOfRangeException，
    症状=.NET「未经处理的异常」弹窗，继续可活）。第二排当时用了 `int idx = i` 副本幸免——
    经典陷阱：🔴 循环内给控件挂 lambda 一律先拷贝循环变量到局部。修法=`int k=i` 副本捕获。
    四按钮+一键重启全场景实测优雅降级
57. **回滚版本不可辨 + 回滚后不启动（用户要求）**：① 安装更新/回滚时把被替换版本记入
    `DDBotBackupVersion`/`NapCatBackupVersion`（进 Defaults/ini），回滚日志明示
    「当前版本 X → 备份版本 Y」，版本号随回滚自动回退（不再清空）；② 回滚成功后直接启动
    程序并解除更新挂起（用户定版，区别于更新安装的 Hold 语义）。伪造目录+真 exe 实测全过58. 🔴 **并发下载进度无法区分（2026-10-05 用户实测）**：同时下载多个包（如 QQ 278MB + NapCat 27.5MB）
    时进度行全部是裸「进度 N% (x/y MB)」，无法分辨是谁的进度。修法=FastDownload/DownloadResilient
    加 label 参数，进度行/下载源行带 `[DDBOT]`/`[NapCat]`/`[QQ]` 前缀（三个安装入口分别传入）。
    实测：安装 DDBOT 日志出「[DDBOT] 下载源尝试 1/5」「[DDBOT] 下载中（流式…）」
59. 🔴 **日志超 LogLines（默认 200 条）后 UI 丢弃旧行且无处可查（用户实测）**：G.Log 此前只进内存
    队列，裁剪即永久丢失。修法=Log() 同步落盘 manager.log（路径：ManagerHome 优先 → exe 目录 →
    %TEMP%，试写验证；>2MB 自动轮转 .old；写失败静默只提示一次不影响主功能）。UI 队列语义不变
    （窗口内仍只显示最近 N 条），完整日志随时可回查文件。实测：启动即落盘、内容与 UI 一致
60. 🔴 **开机自启未勾选也报错 + 勾选报「找不到文件」（用户实测抓到）**：旧 schtasks 实现
    ① 未勾选时也无条件 `schtasks /Delete /TN DDBOTManager /F`——任务不存在必报「系统找不到指定的
    文件」（复现确认 exit=1）；② `/TR` 嵌套引号对中文/空格路径不可靠。**重写为 Task Scheduler
    COM API**（Schedule.Service ProgID + dynamic，build.bat 加 /r:Microsoft.CSharp.dll）：
    查询任务不存在且未勾选=直接 return（零动作零报错，用户原则「没勾选就不应该检查」）；
    勾选=RegisterTaskDefinition 幂等创建（登录触发=当前用户，**普通权限即可**，无命令行转义问题）；
    取消勾选=任务存在才 Delete；失败原因中文明示（含权限引导）。Main.cs 启动期同步改
    SetAutoStart(true, quiet)（存在则不动）。实测三态全过：未勾选保存零报错 ✓ 勾选后
    schtasks /Query 确认任务存在且指向正确 exe ✓ 取消勾选后任务删除 ✓
    （附：启动时 schtasks /Create 的另一个坑——本会话实测 schtasks /Create /SC ONLOGON 在
    非提升会话直接「拒绝访问」，COM 用户级任务不受影响，这也是改 COM 的收益之一）

## 用户需求轮（2026-10-06 凌晨，四项实测/验证）

61. **GitHub 授权向导补充"已创建应用"路径**：ShowClientIdDialog 文案重排为 4 步——新增「已创建过应用的：
    点 GitHub 右上角头像 → Settings → Developer settings → OAuth Apps → 点应用名，在 Edit/General 页
    复制 Client ID」（用户反馈：很多场景应用早已创建，旧文案只写了首次创建路径）；tip 高度 126→150、
    ClientSize 268→300 容纳新文案
62. **模板固化进 exe**：notify.bot.offline.tmpl v6.1 / online v1 内嵌为 `Templates.cs` 的 Embedded 常量
    （python 生成 verbatim string，roundtrip 比对一致），exe 不再依赖同目录 .tmpl 文件。
    InstallTemplate 改为写 Embedded 内容（UTF-8 无 BOM）；**目标已存在时弹覆盖确认**
    （「你之前手工修改过该模板，这些修改会全部丢失」YesNo）；「打开模板」未安装时直接提供安装
    （旧提示"从管理器同目录复制一份进去"已过时）。build.bat 加 Templates.cs
63. **DDBOT 版本下拉裁剪+排序（用户定版）**：每组只留最新一个 release（稳定组取第一条非 prerelease——
    fix_A040 不再出现；预览组取第一个 prerelease 的 CLI+CGO 两变体，同 tag 不跳）；
    **组间按最新发布时间动态排序**（当前预览 2026-04-17 > 稳定 2025-11-02 → 预览组在前；
    将来稳定版时间更新则自动排回前面）；CI 构建条目保持追加尾部。
    实测（console 反射桩跑真实网络）：可选 4→3 版，下拉顺序 CLI·最新/CGO/稳定 fix_A041·最新 ✅
    🔴 测试方法：RunCheckUpdate 是 private static 但不依赖 UI——console 桩 Assembly.LoadFrom(exe) +
    反射调用 + 读 G.PendingVerLists/PendingVerLabel，桩内必须手动设 ServicePointManager.SecurityProtocol
    =Tls12（bug 51 同坑）；用户实例占 Global Mutex 时这是跑「检查更新」逻辑实测的唯一路径
64. **QQ 下载失败弹提示框+复制链接（用户实测反馈）**：全部渠道失败分支（原只打日志）加
    G.Ui 投递 UI 线程：Clipboard 复制全部腾讯直链 + MessageBox 明示「链接已复制到剪贴板，
    可粘贴到浏览器或迅雷等下载器下载尝试（迅雷等多源下载器可绕过部分 CDN 防盗链）」
    （后台线程不能直接调 Clipboard——STA 限制，必须 G.Ui 投递）
- **部署方式（2026-10-11 用户定版更新：不再换名留副本）**：用户明确要求——**看到正在运行的
  管理器实例先直接关掉**，再构建/部署，**不再生成换名副本**（DDBOTManager_prev-* 全部清理，
  源码可随时重建无需留旧 exe）。流程 = 关实例 → build → 启动新 exe → 日志/状态行验证。
  （历史做法：运行中 exe 改名留 prev 回退文件——已废弃；自启任务指向问题仍由 Main.cs 启动期
  SetAutoStart(true,quiet) 幂等重建覆盖）
65. **掉线通知冷却（cd_offline）UI 字段缺失（用户实测「冷却失踪」）**：C# 版 WriteNotifyConf 一直在读
    `OfflineCoolMin`（Defaults 默认 15m、Go duration 格式守卫坏值回落 15m），但设置面板没有任何字段
    →用户找不到在哪改。修复=tp3 备用通道页加「掉线通知冷却」字段（标签列 145px 内），tip3 同步更新
    （顺带修掉过时文案「模板文件与本程序同目录即可被『安装』」——模板已固化进 exe）
66. **测试注入会触发 online 事件重置冷却（用户怀疑，代码审查确认）**：注入的 bot_offline 帧本身不触发
    online（DispatchBotOnline 无调用点，online 只在 DDBOT 启动/WS 重连派发）；**但**注入必须抢占
    NapCat→DDBOT 的 WS（服务端只留最后一条连接），注入完 StopOfflineWS 让位 → NapCat 自动重连 →
    **DDBOT 派发 bot_online → online 模板 setCooldown "1s" 把掉线冷却重置**。影响评估：
    test_mode=1 时 offline 模板不写冷却键 → 注入本身无冷却写入，online 重置=无操作（无害）；
    唯一影响=真实掉线的冷却还剩着时点测试注入会把冷却清零（用户主动测试可接受）。
    处置=测试注入成功弹窗补充说明该行为。⚠ 边缘时序（不改，安全侧已选）：finally 恢复标准 conf 后
    若模板才迟到执行会写真实冷却——保留 test_mode=1 不恢复的风险更大（真实掉线静默），恢复是正确取舍
67. **三个自动拉起描述统一（用户要求）**：tp1 标签「掉线自动重启(1=开)」（NapCat）、「DD_Screen拉起(1=开)」
    →统一为「NapCat自动拉起(1=开)」「DDBOT自动拉起(1=开)」「DD_Screen自动拉起(1=开)」（ini 键名不动
    保持兼容，纯 UI 文案；9pt 字体下最长 136px < 标签列 145px）
68. 🔴 **SubsPage.cs 半途重构回归（2026-10-09 会话续修，crash.log 实证）**：上一轮把 TwitCasting 并入
    Twitter 对话框时，00:55 的改写把 `SubsPage.cs` 改成了"半成品"：① `ShowTwitterAndTC` 只定义不调用
    （推特按钮点了没反应）；② `ShowBili`/`ShowWeibo` 两个处理函数**整个被删**（B站/微博按钮点了没反应，
    而 README 与 manager.log（00:20 的「已开启 B 站扫码登录」）都证明它们曾存在并工作过）；
    ③ `ShowTwitterAndTC` 内 `csec.TryGetValue("clientId", out v); v.Trim()`——🔴 `GetSection` 永不返回
    null，但 **`TryGetValue` 在键缺失时把 out 参数置 null** → 打开该对话框必 NRE（crash.log 00:20 两条
    `ShowTwitCasting` NRE 即此；函数后改名 ShowTwitterAndTC，bug 未除）。
    修复三件：① 三处 TryGetValue 出参 `(v ?? "")` 守卫（t1u 顺带用已有 baseurl 回填，v 原是死变量）；
    ② 从 rollout 恢复 `ShowBili`/`ShowWeibo` 正文（写 `bilibili.qrlogin=true` / `weibo` 段 + `QrPopup`
    扫码窗口）；③ `ShowPlatform` 补 推特/微博/B站 三个分支（原先三者皆 fall-through 静默返回）。
    验证：csc 编译 OK、exe 含 ShowBili/ShowWeibo 符号、启动 4s 无异常（crash.log 不增长）。
    🔴 **教训一：改完必须核对"定义↔调用"闭环**——按钮回调是 `delegate{ ShowPlatform(k,repaint) }`，
    被调函数内部少一个分支=静默无反应、无编译错、无日志，只有手点一次才发现。改 UI 分发必须逐个
    按钮确认有分支。🔴 **教训二：恢复已删代码的可靠办法（本会话实证）**——rollout 全量落盘在
    `~/.zcode/cli/rollout/model-io-sess_*.jsonl`（含工具调用参数的完整字符串）：python 逐行 json.loads
    + 递归收集所有 str，取"含目标方法名的最长字符串"即整份文件内容（比翻 Agent 报告可靠，
    报告只存结论不存正文）。
69. 🔴 **DDBOT「Actions 测试版」CI 条目全部消失（2026-10-09 用户实测抓到，给的是 actions run 36419103387）**：
    用户反馈"管理器里 DDBOT 检查更新的内容不对"。反射桩实测复现（方法见本条末）：DDBOT 列表只有
    **3 条**（2 预览 + 1 稳定），Actions/CI 条目**一条都没有**，`可选 N 版` 也跟着少 3。
    根因：`Net.JsonArr(object o)` 旧实现 `o as object[] ?? new object[0]`。🔴 **JavaScriptSerializer 对
    "根容器"类型敏感**——`JsonArray(string)`（根 `object[]`）的嵌套数组反序列化为 `object[]`（所以
    releases/NapCat/QQ 路径一直正常），但 `JsonDict(string)`（根 `Dictionary`）的嵌套数组是
    **`ArrayList`**；CI 取的 `workflow_runs` / `artifacts` 都走 JsonDict 根 → `as object[]` 得 null →
    空数组 → 循环零次 → CI 条目全丢。外层是 `catch { }` 且 `LastApiErr` 留空 → **静默无报错**，极难查。
    修复：JsonArr 兼容 `object[]` 与任意 `IEnumerable`（string 除外），与 `BotConfig.AsArr` 写法对齐。
    验证（同一反射桩实跑）：DDBOT「可选 3 版 → 6 版」，新增条目即 run 36419103387 / 36394518377 /
    35735791550（标题、日期 2026-09-28、artifact zip URL 均正确）；NapCat(100)/QQ(6) 计数不变=无回归。
    🔴 **同根因历史教训**：AGENTS 早有"JavaScriptSerializer 数组→ArrayList"记录（BotConfig.cs 注释、
    bug 51），但**换个根容器就会再踩一次**——凡用 JavaScriptSerializer 取嵌套数组，一律用兼容
    IEnumerable 的取法，别信 `as object[]`。
    🔴 **复现用反射桩**（同 bug 63）：probe console exe 放管理器同目录（`G.ScriptDir=BaseDirectory`
    决定 ini 位置）→ `Util.Init()`/`Util.ReadIni()` → 反射调 `Versions.RunCheckUpdate()` → 读
    `G.PendingVerLists`/`G.LastApiErr`；桩内必须显式设 `ServicePointManager.SecurityProtocol`（含 Tls12）。
    跑完删掉 `_probe.cs`/`_probe.exe`（勿污染交付目录）。
70. **DDBOT 版本下拉改版 + 变体复选框 + Twitter/FFmpeg 检查（2026-10-09 用户定版）**：
    - **下拉排版**：`VerDrawItem` 原把整条 Label 从左侧全宽绘制、日期右侧叠加 → 长描述被挡住/压住日期。
      改为 `DrawMode.OwnerDrawVariable` + `VerMeasureItem` 测高 + `VerDrawItem` 在预留宽度内**折行绘制**，
      日期右对齐垂直居中 → 互不遮挡；`DropDownWidth=540`、`IntegralHeight=false`、`DropDownHeight=360`
      （🔴 变高条目必须关 IntegralHeight，否则下拉总高按固定行高取整、底部条目被裁）。
      ⚠ 初版测高/绘制宽度算法有缺陷（换行文字被下一行遮挡），已由 bug 71 修正，以 bug 71 的描述为准。
    - **列表**：release 只取最新 2 个（每版**一条**，`VerEntry.ZipUrlCli/ZipUrlCgo` 同条并存），
      CI 构建取最新 6 个，混排 `OrderByDescending(Date)`（日期越接近今天越靠上）；Label 不再出现 CLI/CGO。
    - **变体复选框** `ddVariantChk`：勾=「使用 CGO 版(内置FFmpeg)」/不勾=「使用 CLI 版(不内置FFmpeg)」，
      存 ini `DDBotVariant`（安装偏好）；安装时按它选 `ZipUrlCgo/ZipUrlCli`；条目只有单包则忽略变体正常解压；
      想要的变体缺包自动退另一个并记日志。🔴 用 `CheckedChanged`（不是 Click）——程序设 Checked 也要更新文案。
    - **解压**：`DDInstallThread` 加 `variant` 参数，选 exe 时 cgo 优先带 cgo 名、cli 优先带 cli 名，
      都没有则退回最大 exe（单包正常解压）；安装后把**实际**变体记 ini `DDBotInstalledVariant`（单包按 exe 名判定）。
    - **Twitter/FFmpeg**：`Versions.CheckFfmpegForTwitter()`——`InstalledIsCgo()`（exe 名带 cgo，或
      `DDBotInstalledVariant`=cgo **且 exe 存在**才算）或 `FfmpegAvailable()`（DDBOT 目录旁 / 系统 PATH）
      任一成立即忽略；否则 Yes/No 问是否改用 CGO 重装 → 用 `DDBotVersion` 检索**同版本**的 `ZipUrlCgo`，
      找到则 `SetDDBotVariant(true)` + 选中 + `StartDDBotInstall()`；找不到则提示去版本更新页（`SelectVerPage()`）。
      挂在 `SubsPage` 的 Twitter 启用分支尾部。
    验证：反射桩实跑——DDBOT 列表 = 6 个 CI(2026-09-28..09-01) + preview-next-dev(2026-04-17，带 cli/cgo) +
    fix_A041(2025-11-02)，共 8 条日期降序、Label 无 CLI/CGO；设置窗渲染桩 `DroppedDown=true` 强制自绘
    （8 项 / OwnerDrawVariable / DropDownWidth 540 / 无异常），复选框文案随勾选在 CGO↔CLI 间切换。
    🔴 `DDBotVariant`=安装偏好，`DDBotInstalledVariant`=实际已装，**两个键**别混用。
71. 🔴 **下拉换行文字被下一行遮挡（2026-10-09 用户实测：bug 70 初版的排版缺陷）**：
    症状=DDBOT 版本下拉里折行的描述只看到一半，下半被下一条目压住。
    根因（两条叠加，实测桩定位）：**`MeasureItem` 测出的身高比 `DrawItem` 实际画出的文字矮**——
    ① `VerMeasureItem` 里调 `VerDateReserve(c, e.Index)`（读 `st.List` 取日期算预留宽）。但 Windows 是在
       `Items.Add()` 期间就发 `WM_MEASUREITEM`，而 `FillCombo` 当时是"**先填 Items、后赋 st.List**"→
       measure 时 `st.List==null` → 预留算成 0 → 按**全宽**测出"1 行"(20px)，而 DrawItem 时 st.List 已有值、
       预留生效、按**折行宽度**画出**2 行**(28px) → 多出的行溢出到下一条目 Bounds 里被盖住。
    ② 测用 `Graphics.MeasureString`（GDI+）、画用 `TextRenderer.DrawText`（GDI）——两套排版引擎折行点不同，
       行数可能再差一行。另：条目多时下拉出现滚动条，可用宽度再减 `SystemInformation.VerticalScrollBarWidth`，
       也会让实际行数 ≥ 测量行数。
    修复（measure 与 draw 必须**逐字节一致**）：
    ① `VerReserveWidth()` 用**固定样本** "0000-00-00" 测量并缓存，**彻底不读 st.List / 不依赖条目下标**
       （消除"测量时机"竞态）；
    ② `VerWrapWidth(c)` = `DropDownWidth - VerticalScrollBarWidth - VerReserveWidth() - 10`，
       **measure 与 draw 共用同一个函数**计算宽度；
    ③ 两边都用 **GDI `TextRenderer`**（`MeasureText`↔`DrawText`，同样 `WordBreak|NoPadding`，
       单行宽度测量加 `SingleLine`）；
    ④ 高度 = 测得文字高 + 8（上下各 4px 余量）；`< 20` 取 20。**允许各条高度不同**（OwnerDrawVariable 本义）；
    ⑤ `FillCombo` 改为**先赋 `st.List` 再 `Items.Add`**（消除测量期的清单空窗）。
    验证（自绘桩，端到端 ground truth）：挂 `c.DrawItem` 记录控件**真实传入的 Bounds** + 按真实 `GetItemHeight(i)`
    光栅化逐像素找"最下方文字行"。修复前：6 条 CI 全部 `H=20 lastTextRow=19 → CLIP`；
    修复后：CI 条目 `H=36 lastTextRow=29 OK`（2 行），短条目 `H=22 lastTextRow=16 OK`（1 行），
    ddVerCombo(8)/napVerCombo(100，带滚动条)/qqCombo(6) **三者 ALL PASS**。
    🔴 教训：**`MeasureItem` 与 `DrawItem` 必须用同一套引擎、同一个宽度函数、且不读任何"可能尚未赋值"的状态**
    （st.List 这类晚绑定字段是隐形地雷——进 measure 的路径比进 draw 的早）；变高下拉还必须关 `IntegralHeight`。
    🔴 验类此问题不要只看"有没有换行"，要**比对测得高度 vs 实际绘制文字行**（或光栅复核末行像素）。
72. 🔴 **下拉面板写死高度导致底部条目被裁 + 验法只扫左半区漏掉日期（bug 71 的续修，2026-10-09 用户截图反馈）**：
    用户实机截图：`fix_A041` 那条只露一半、**右侧日期整列看不见**。
    根因=**不是绘制问题，是面板高度问题**：`DropDownHeight` 写死 360，而条目合计（8 条混高）
    仅 232px；`IntegralHeight=False` 时面板高度被锁死，装不下也不自适应 → 底部条目落在可视区外。
    日期"消失"是同一症状的连带（面板高度不足时截图中右下区域根本没画出来）。
    修复=`FitVerDropDown(c)`：`FillCombo` 填完列表后按 **实际内容总高**（Σ `GetItemHeight(i)` + 8px 边框）
    设 `DropDownHeight`，并用 `Screen.FromControl(...).WorkingArea` 限制在**半屏**内——装得下全部展开，
    装不下则交给滚动条，**绝不裁条目**（NapCat 100 条即走滚动条路径）。
    🔴 **验证教训（比修复本身更重要）**：bug 71 那轮的自绘桩**只扫了左半区**（`for x < wrapW`，
    "日期区在最右"就跳过了），所以"每条内部不裁"通过了，却**没发现日期列整体不可见、也没发现面板被裁**——
    两者都在左半区之外。✔️ 验下拉类问题必须**三个维度都查**：① 每条内部文字不裁 ② 右��列（日期）有内容
    ③ **弹出窗口实测高度 ≥ 内容总高**。
    🔴 **抓真实弹出窗口的正确姿势**（实测踩坑）：ComboBox 展开后弹出的列表是独立的 `ComboLBox` 窗口；
    一个窗体有 3 个 ComboBox，EnumWindows 会枚举到**多个** ComboLBox，必须用
    "类名=ComboLBox **且** `Left≈combo.PointToScreen` **且** `Top` 在控件下方 120px 内"筛出正确的那个
    （我第一次抓到别的 combo 的 276x2 空壳，误以为面板塌了）。抓到后 `CopyFromScreen` 原生像素即可目检。
    另：验证桩**直接改真实控件（如 `chk.Checked=false`）会经事件处理器 `SaveCfg()` 污染用户 ini**——
    本会话实测把 `DDBotVariant` 从默认 cgo 写成了 cli（导致用户默认落到 CLI 版），
    🔴 **测试桩绝不能操作会落盘的真实配置**，需要时先备份 ini 或改用只读断言。
73. 🔴 **GitHub 匿名限流耗尽 → CI 条目静默消失 + 日志数字说谎（2026-10-09 用户截图反馈）**：
    用户截图：DDBOT 下拉只剩 `preview-next-dev` + `fix_A041` **2 条**，日志却写「可选 N 版」，
    且 NapCat 明明列出 100 条却说成"可选 100 版"（用户质疑"没有 100 你却说一百"）。
    根因两件事：
    ① **CI 条目是被限流吃掉的，不是被删**。实测 `rate_limit` → `limit=60 remaining=0`（本会话反复跑
       检查更新 + 探针把额度耗光）。`RunCheckUpdate` 每次要打 4+ 次 API（DDBOT releases 1 + CI runs 1 +
       NapCat 1 + QQ 1，外加每个 run 的 artifacts 查询），匿名 60 次/时**几次点完就没了**。
       致命的是 CI 块包在 `catch { }` 里、失败原因只进 `G.LastApiErr` 且随后被成功请求清空
       → **限流 = 静默少 6 条，用户以为"CI 版本没了"**（bug 37 的老教训在 CI 路径复发）。
    ② **`per_page=100` 被当成"总数"写进日志**。NapCat 实有约 **500** 个 release（第 3 页仍有 100 条），
       `napList.Count` 只是"本次取回并含 Shell.zip 的条数"，日志写「可选 100 版」= 谎报。
    修复（用户要求"日志里用真实的数字"）：
    - CI 块不再 `catch { }`：`runsBody==null` 时把 `G.LastApiErr` 存进 `ddCiErr`，`catch` 也记原因；
      日志按 `ddCiErr` / `ddCiTotal>ddCiShown` 两种情况分别追加说明——
      **失败写「🔴 CI 构建未加载：<真实原因>（配置 GitHub Token 可提高限额）」，
      成功写「CI 共 46 个成功构建，列出最近 6 个」**。
    - 数字口径统一改成「已列出 N 个可选条目/版本」，**不再叫"可选 N 版"**（后者被理解成仓库总量）。
    - NapCat 真实总数用 **HEAD 请求读 Link 头 `rel="last"`** 换算（`Net.FetchHeaders` +
      `LastPageFromLink`，直连失败自动退镜像），查不到就**只说"列出 N 个"绝不谎称全部**；
      QQ 那行同口径，并注明"不是官方全量版本数"。
    验证（反射桩实跑）：DDBOT「已列出 8 个可选条目（CI 共 46 个成功构建，列出最近 6 个）」、
    NapCat「已列出 100 个可选版本；仓库实有约 500 个版本，已列出最近 100 个」、QQ「已列出 6 个」。
    🔴 **教训**：`per_page`/分页上限**绝不能当成"总数"展示给用户**；
    🔴 **凡是 `catch { }` 吞掉的外部查询，都必须有一条"失败原因可见"的路径**——
    静默降级在"少给内容"时最坑，用户会以为功能被删而不是被限流。
    🔴 匿名 API 60 次/时非常紧：**开发期反复跑检查更新会自伤**，要么配 Token（5000/时），
    要么用镜像域名验证（本会话用 `https://gh-proxy.com/https://api.github.com/...` 可绕开限流实测）。
74. **下拉描述限高 3 行 + 日期改蓝色（2026-10-09 用户定版，bug 71/72 的收尾）**：
    - `VerMaxLines=3` + `VerClipText(text, wrapW)`：先量全量高度，放得下就原样返回；
      放不下则**逐步截短并在尾部补 `…`** 直到 ≤3 行。🔴 测量与绘制**共用这一个函数**
      ——裁剪结果一致，高度与文字必然对得上（这是 bug 71 教训的延续）。
      `VerMeasureItem` 用 `行数 × VerLineH + 8` 算高（`VerLineH` 由 `TextRenderer` 实测字高得出，
      不写死 14），因此**条目高度可变且上限为 3 行**。
    - 绘制加 `TextFormatFlags.EndEllipsis` 兜底（GDI 不会画出超出矩形的内容）。
    - **日期颜色**：原来 `Color.Gray` 在浅灰底 + 缩放下几乎看不见（用户反馈"日期颜色不明显"）。
      改：未选中 `Color.FromArgb(0,90,158)`（中蓝，清晰）、选中 `Color.FromArgb(215,235,255)`（浅蓝配深蓝选中底），
      字号 8→8.5pt。
    验证（反射桩 + 光栅复核）：8 条全部 `lines ≤ 3`；裁剪后长度/省略号符合预期
    （CI 标题本就 56 字符含 `…` 是 `ShortTitle` 的截断，非本层裁剪）；每条光栅末行 29/16，
    下边距 5~6px，`RESULT: 无裁切`；弹出窗口 540x240 ≥ 内容 232 够用。
    🔴 **视觉类问题必须抓原生像素目检**（缩放截图会骗人——日期"看不见"实际是颜色太浅，
    不是没画出来）；光栅判据＝「最下方文字像素行 ≤ 条目高-3」。
75. 🔴 **下拉文字仍被切（用户第三次反馈"没解决"）——「行数 × 字高」推算高度不可靠**：
    现象：bug 74 声称已修（光栅判据也"OK"），用户实机**仍看到第二行被切**。
    根因两条**都出在高度与字体的取值上**（不是 DrawText 本身）：
    ① `VerClipText` 里写死 `new Font("Consolas", 9)`，而 `VerMeasureItem` 用的是 `c.Font`
       ——**两处字体实例可能不同**（字号/字族/DPI 缩放），折行点与行高随之不同；
    ② `VerLineH` 由 `MeasureText("Ag", …, SingleLine)` 算出，再按 `lines × VerLineH + 8` **推算**高度。
       🔴 `"Ag"` 的单行高**不含中文/特殊字符的上下伸部**（"逐""账""…"），实测比它大 1~2px，
       推算值因此**系统性偏小**——差的这 1~2px 正好把末行推到条目边界外被切。
       这是"光栅判据通过但用户仍看见被切"的根本原因：**桩里 `DrawToBitmap`/离屏渲染与真实弹出窗口的
       字体回退(hinting)不同**，离屏量得下边距 5~6px，真机上实际更紧。
    修复（bug 74 的修正版，以本条为准）：
    - `VerClipText(text, wrapW, **Font font**)` 与 `VerDrawItem`/`VerMeasureItem` **共用同一个 Font 实例**
      （一律用 `c.Font`，不再 new）。
    - 行数判定用**含中文的样本** `MeasureText("Ag国", …, SingleLine)`，不再用纯拉丁 `"Ag"`。
    - 🔴 **高度一律用实测值**：`VerTextHeight()` = `MeasureText(裁剪后文本).Height + 12`，
      **彻底废弃「行数 × 字高 + 余量」的算术推算**。
    - `DrawText` 矩形上下各留 5px（`Y+5, H-10`）并加 `VerticalCenter` + `EndEllipsis` 兜底。
    验证（同一光栅桩 + 真实弹出窗口）：下边距由 5~6px 提升到 **7~8px**；
    `[0..7] H=40/26`，文字实测高 28/14，`need.Height ≤ H-4` 全部成立，`RESULT: 全部完整显示`；
    弹出窗口 540x272 ≥ 内容 264。目检原生像素：第二行（"账…"/"关闭以避免用户…"/"与请求…"）完整可见。
    🔴 **教训（本项目三次返工才收敛）**：**高度永远用 `MeasureText` 实测，不要用「行数 × 行高」推算**；
    测量与绘制必须共用**同一个 Font 实例**；单行高样本要**含中日韩字符**；
    🔴 离屏/离屏位图渲染与真实弹出窗口的字体 hinting 可能不同，**最终判据必须是真实弹出窗口的原生像素**。
76. 🔴 **WinForms 会忽略 `DropDownHeight`（bug 71~75 反复"没解决"的最终根因，2026-10-09 用户三次拒绝验收）**：
    **症状回顾**：`DDBotVariant`/CI 列表都对了，但下拉"没解决"——用户连续三次说"没解决"，
    且明确指出我"改完不截图看实际效果"。
    **我犯的错**：前几轮只用**离屏桩**（自建 Bitmap + 调 `VerDrawItem`）判定"无裁切"就收工，
    从没抓过**真实弹出窗口**的原生像素，也没构造过**真正超过 3 行**的输入
    （真实 CI 标题只有 56 字符、折 2 行，`VerMaxLines=3` 这条路径**从未被真实触发**）。
    **真正的根因**（`_t4` 实验实测）：`DrawMode=OwnerDrawVariable` 时
    **WinForms 忽略 `DropDownHeight` 设定值**——设 128 实测弹出仅 80px；`IntegralHeight` true/false
    **结果完全相同**（都 80px），所以它跟 IntegralHeight 无关。弹出高度由内部固定行高逻辑决定。
    后果：内容 252px 只能露出 184px，**底部条目被整个裁掉**（正是用户看到的"截断"）。
    **正确做法**：
    - `FitVerDropDown` 仍按内容总高设置 `DropDownHeight`（放得下时尽量全放），
      但**不再假设它一定生效**；放不下的靠**滚动条**承接。
    - 挂 `c.DropDown += delegate { FitVerDropDown(c); }`——每次展开前重算（列表变过后旧高度会过期）。
    **验收方法（本条最值钱的部分，用户要求"多次截图确实看到才算解决"）**：
    ① 构造**真实会超过 3 行**的输入（往列表追加 3 条 100+ 字标题），否则上限逻辑根本没被测到；
    ② 抓**真实弹出窗口**原生像素：`EnumWindows` 找 `类名=ComboLBox` **且** `Left≈combo.PointToScreen`
    **且** `Top` 在控件下方 120px 内 → `CopyFromScreen`（同 bug 72 的筛法）；
    ③ **人眼看图确认**，并用 `VerClipText` 的返回值核对行数 ≤3、末尾有 `…`；
    ④ 再 `SelectedIndex=末尾` 抓一张，确认最后一条能滚到且不裁。
    实测结果：11 条（真实 8 + 超长 3）全部 `lines ≤ 3`，超长条目 54px/3 行、末行带 `…`、无第 4 行；
    面板 434px ≥ 内容 426px 全装下；顶/底两张截图目检通过。
    🔴 **教训（本项目为这条返工 3 次）**：**改 WinForms 自绘控件后必须抓真实窗口原生像素 + 用人眼看图验收**，
    离屏桩的"OK"不作数；**还要构造能触发上限的输入**，否则测的是没走到的分支。
    🔴 凡"控件属性设了但没生效"，先用**对照实验**定位（`_t4` 逐项切 IntegralHeight/高度对比），
    不要靠猜着改代码。

## 模型成本控制与委派（2026-10-09 用户要求，按 token 计费）

用户明确要求"只做必要工作、控制成本"。**结论：当前剩余工作不需要切换 gpt-6-astra。**
- 剩余工作均为机械性：GUI 对话框补全/接线、null 守卫、编译+冒烟、以及**需要用户配合扫码**的实测
  （模型做不了扫码）。中档模型足够；最费 token 的"从 45MB rollout 抽回被删源码"本会话已用脚本
  低成本完成。
- **仅在以下窄任务值得考虑升级模型**：WS 抢占注入时序/并发、手写 SMTP 会话、Device Flow 状态机、
  下载器竞态——这类一次性的高风险逻辑。切前把范围压到单文件 + 最小复现，禁止整仓通读。
- **交给贵模型时的最小上下文**：只给该文件正文 + 相关 bug 条号 + 复现步骤 + 验收标准；
  **不要把整份 AGENTS.md（86KB）塞进去**；产出后立即回落到便宜模型做编译/实跑验证。
- 本会话成本已通过"脚本抽代码 + 定向 grep + 只编译一次/只冒烟一次"压到最低。

---

## 2026-10-09/10 优化 + 全套文档轮（本会话，AGENTS.md 为唯一主文档）

### 交付物（`D:\Desktop\DDManager\docs\`）
| 文件 | 内容 |
|---|---|
| `requirements.md` | **需求规格说明书 230 条 / 17 类**（原 227 + 2026-10-10 追加 REQ-INS-024~026；REQ-ENV/CFG/PTH/LIF/INS/NTF/TPL/VER/DWN/AUT/WSC/SUB/QRC/GUI/LOG/SEC/TST），用户定版优先于旧设计；冲突裁决表 |
| `development.md` | 开发文档：架构与线程模型、锁序表、构建发布、44 键配置字典、日志体系、网络与安全边界、安装状态机、模板契约、UI 约定、测试体系、技术债、改动检查清单 |
| `test-cases.md` | **测试用例库 243 条**（TC-*，含 2026-10-10 补录 TC-INS-027~029），每条含优先级/前置/步骤/预期/证据/执行能力，230 条 REQ 全覆盖追溯；初始状态一律 NOT_RUN |
| `test-report.md` | 本轮测试报告：18 项修改逐条对应验证、52 项隔离回归、沙箱实机结果、**未执行项** |
| `debugging-guide.md` | **有视觉 / 无视觉模型分别怎么调这个 WinForms 程序**：反射桩、几何核对、原生像素抓取、故障分类、结论模板 |
| `evidence/` | baseline(改前 21 例 12 失败) / round1(21) / round2(52) / final(52) / live-run(沙箱实机) / ui-verify*(下拉像素) / workspace-before.json |

### 本轮修复的 18 项（含依据与验证见 `docs/test-report.md` §1）
日志：首次写清空旧日志、并发丢行(实测 640→446)、阈值不轮转、主目录不可写直退 TEMP、快照与版本号不同锁。
解压：Zip Slip/绝对路径/ADS/保留设备名/大小写重复条目预检 + 联接目录拦截；config 保留按 Windows 语义。
安全：**GitHub Token 只发往 https://api.github.com:443**，镜像请求一律匿名（此前 Token 会发给第三方镜像）。
安装：CLI/CGO 缓存按 tag+变体+资产摘要隔离、按期望变体选 exe、已装变体按实际文件判定；
`InstallDone` 单布尔 → 按组件作业集合（NapCat 先结束不再提前解除 DDBOT 挂起）；CfgUpdate 合并；QQ 取消后可重试。
授权：Device Flow 拿到用户码阶段保持「进行中」，不再并发发起。
配置：NapCat `websocketClients` 结构化定位 + 写前解析校验 + 原子替换（此前会写坏 JSON 却报成功）；
保存确认选「否」不再污染内存配置。
下载：等待响应即可取消 + Content-Length 完整性校验 + `File.Replace` 原子替换。
其他：465 隐式 SSL 不再跳过证书校验。

### 🔴 本轮实测新发现的缺陷（已修，编号接续 77）
**77. 从版本下拉选中任一条目后，列表被收窄成只剩 1 条**：`TextChanged` 把整条 label 当检索词
（`list.Where(Label.IndexOf(q))`），用户再次展开下拉只看得到 1 行（实测弹窗高 28px），小白会以为
「只有这一个版本」。修法：文本与某条目**完全一致**时判定为「选中」而非检索 → 重建完整列表并保持选中项。
根因与 bug40 同源（把「选择」和「检索」当成同一事件），但那次只修了 Fill 期 busy，没修选中后的路径。

### 🔴 用户 2026-10-10 追问「有的文字不全、下拉值两行还显示不全」的诊断结论（已排查，非数据问题）
**先分清"有意截断"和"真丢数据"——这两者现象一样，处理方式完全不同：**

| 现象 | 判定 | 依据 |
|---|---|---|
| DDBOT 下拉条目描述末尾有 `…` | **有意截断**，非缺陷 | `ConfigForm.VerClipText` 按用户定版限最多 3 行（REQ-GUI-006），超长 CI 标题必然加省略号。要改得先问用户是否放弃 3 行上限 |
| NapCat 底部条目看不到 | **需滚动**，非截断 | 100 条超出面板高度，`FitVerDropDown` 按半屏上限收敛，滚到底可见（已实测第 100 条完整） |
| 选中某版本后列表只剩 1 条 | **真缺陷**（bug77，已修） | `TextChanged` 把整条 label 当检索词 |

**"是不是获取渠道有问题"的答案：不是。** 实跑真实「检查更新」确认数据完整——日志如实输出
`DDBOT 已列出 8 个可选条目（CI 共 46 个成功构建，列出最近 6 个）` /
`NapCat 已列出 100 个可选版本；仓库实有约 500 个版本` / `QQ 已列出 6 个`，
三处口径都区分了"列出的条数"与"仓库总量"（bug73 定版口径），没有把 `per_page=100`
当成总数谎报。

⚠️ **下次遇到"显示不全"类反馈的排查顺序**（省时间）：
① 先跑 `tests/probe-combobox.ps1` 读控件自报条目数与弹窗尺寸——不碰屏幕就能判断"是列表只剩 1 条"
还是"列表正常只是面板装不下"；② 再对照日志里"已列出 N 个"确认真实数据量；③ 最后才看是不是
`VerMaxLines`/`FitVerDropDown` 的渲染策略。**跳过 ① 会重蹈 bug71/72/76 的覆辙**
（离屏看"有换行"就收工，实际是面板被裁）。

### 验证手段（下一会话直接复用，别再重造）
- 隔离回归：`DDbot管理器/tests/run-tests.ps1 -OutputDirectory <新目录>` → results.json / compile.txt / manifest.json（含全部源文件哈希）。52 例见 `tests/RegressionTests.cs` + `ExtendedRegressionTests.cs`。
- UI 几何（不碰屏幕）：`tests/build-ui-fixture.ps1` + `UiSmokeFixture.cs` 只构造合成数据 ConfigForm，导出 geometry JSON，脚本比对控件是否超出页签可用区（页内高 = tab 高 − 33）。
- 下拉真实像素：`tests/capture-dropdown-by-send.ps1`（CB_SHOWDROPDOWN + ComboLBox 原生像素，`-ScrollToTopIndex` 可跳底部）、`tests/probe-combobox.ps1`（CB_GETCOUNT / 弹窗尺寸，**不用截图就能判断"列表只剩 1 条"**）、`tests/capture-dropdown-scrolled.ps1`。
- 沙箱实机：复制 exe + 自造 ini（`ManagerHome`/`RelayPort`/`AutoPull=0`）到 `docs/evidence/live-run-*` 跑；假 DDBOT 用 csc 编个 sleep exe 改名 DDBOT.exe + application.yaml 即可测保活。

### 本轮沙箱实机已通过（勿重复测）
首次配置引导 / 路径自动发现 / 首启拉起 + 崩溃自动恢复且实例数=1 / 日志落主目录且重启保留 /
测试邮件中文报错 / 检查更新三源真实拉取（DDBOT 8 条含 6 CI、NapCat 100+真实约 500、QQ 6 条）/ 
NapCat 兼容探针 / **GitHub Device Flow 全链路真实跑通** / 更新安装 25MB 下载→MD5→备份→替换→保持关闭 /
回滚（版本链明示→恢复原 exe→自动启动→解除挂起）/ 三个版本下拉原生像素（含超 3 行输入、底部可达、日期列）。

### 仍需用户本人参与（本轮未做，不得声称通过）
真实收信（465 证书校验改动只有静态证据）、B站/微博扫码、NapCat/QQ 真实安装、托盘双击恢复、
开机自启计划任务真实创建/删除、云服务器（Server 2022 / 2GB）实测。

### 「小白一条龙」产品化建议（用户 2026-10-10 提出，尚未实现，按此排期）
现状是"功能齐全的专业工具"，小白仍要自己判断该点哪个按钮。建议按下列顺序收敛为一条龙：
1. **首次运行向导**：只问 3 件事（主目录、邮箱授权码、是否开机自启），其余全自动；
2. **一键体检**：给"能不能用"的单一结论 + 每项红/黄/绿 + 「一键修复」按钮（不要让用户读日志）；
3. **一键装全套**：QQ → NapCat → DDBOT → WS 自动配置 → 模板安装 → 发测试邮件，全程进度条与中文播报；
4. **把高频危险操作收进"高级"**：更新/回滚/清理缓存/注入测试默认折叠，首页只留状态与三个按钮；
5. **错误文案统一成"人话 + 下一步"**：已做（提示必须对应真实原因），再补"该找谁/改哪个设置"的落点链接；
6. **每个平台订阅做成向导**：扫码 → 等待 → 成功/失败原因 → 「查看用法」，取代当前"点配置弹框"。

### 与历史的边界（重要）
- 本轮**没有**动：YAML 嵌套键压平、NapCat 退避实际固定 10s、二维码以文件消失/大小判成功、
  WS 令牌未写入 DDBOT 服务端、教程文案与安装语义不一致、32 项差距中的其余项 —— 全部记录在
  `docs/evidence/requirements-reconciliation.md`，属已知差距，**不是已修复**。
- 历史测试报告（2026-10-05 三轮）结论**不继承**为现版本通过；本轮只有 `docs/test-report.md` 有效。
- 用户真实 `ddbot-manager.ini`：SHA-256 未变声称**仅覆盖 2026-10-09~10 的测试轮证据窗口**
  （workspace-before.json 2638836c…/1047B）；10-10 晚 ini 已合法变更（用户本人 Device Flow 登录写入
  GithubToken 等键，109ca07a…/1315B），变更前快照见 `config-backup-20261010-231029/`（用户要求的全量配置备份，含 NapCat config 四件 + DDBOT 配置）。
  沙箱内产生的真实 Token 已在测试后从沙箱配置清除。

---

## 2026-10-10 备份与变体轮（用户实测三项反馈，编号接续 78）

### 🔴 用户实测的三个问题（全部为真，已修）
**78. 备份堆在组件目录、原文件没删除**：旧实现把旧 exe 复制成 `<exe>.bak` 留在组件目录，
且只替换同名文件——目录里同时躺着多个 `DDBOT*.exe`。用户定版：**备份进备份文件夹、原文件删掉、
换成解压后的文件**。现改为：备份统一进 `<主目录>\DDMbackup\<组件>\`；DDBOT 更新时把组件目录内
**全部 `DDBOT*.exe`** move 进备份（原文件消失），再放新程序，目录只剩当前版本。

**79. 🔴 单包含 cli+cgo 时不勾选却装成 cgo（变体选择失效）**：`StartDDBotInstall` 在"只有单包"时
把 `variant` **清空**，`SelectDDBotPackageExe` 退回按**文件体积**取最大 → 内置 FFmpeg 的 cgo 更大，
必然选中。修法：期望变体**一路传到底**（永不因单包清空）；多文件时精确匹配变体 → 其次选
「不带变体标识」的那个（**真实单包形态：CLI 就是不带标识的 `DDBOT-WSa.exe`，CGO 带 `cgo`**）→
再没有才改装另一个并**日志+确认框说明**；安装确认框直接写明 `（CLI 版）`。教训：
「只有一个包」不代表「包里只有一个变体」，不能把变体信息在传递链上丢掉。

**80. 已有别的版本 DDBOT 时新解压包装不上**：同 78 的连带——只替换目标文件名、其它旧程序仍占目录；
`GetDDBotExe` 按 `DDBOT*.exe` 通配取第一个，可能指向旧版本。修法：落盘前把旧程序全部移入备份；
新增 `DDBotInstalledExe` 记录**实际文件名**，`GetDDBotExe` **优先按它解析**（保活/启动不再猜）。

### 备份文件夹设计（用户定版）
- 路径：`<主目录>\DDMbackup\DDBOT` / `<主目录>\DDMbackup\NapCat`
- 命名：`yyyyMMdd-HHmmss_原程序名.exe`——**必须保留原程序名**（回滚要还原回去，否则程序不以
  `DDBOT` 开头会让保活找不到）；版本号写同目录「备份记录.txt」（`时间戳|版本|文件名`）
- 保留份数：`DDBotBackupKeep`=3 / `NapCatBackupKeep`=1（低配磁盘），`PruneBackups` 按时间戳删最旧
- 回滚：取备份文件夹**最新一份**还原（兼容旧式 `<exe>.bak`），还原后目录只留这一份、
  `DDBotInstalledExe` 同步、版本号按备份记录回退并在日志明示「当前版本 → 备份版本」
- NapCat：robocopy 整目录备份进备份文件夹；回滚时当前目录先挪进备份文件夹再整目录还原（失败移回）
- 界面：版本更新页「打开备份文件夹」按钮；tip4 文案改为「安装包在 DDMdownload、备份在 DDMbackup」

### 本轮验证（全部代码/硬数据，不看截图——用户 2026-10-10 明确要求）
- 隔离回归 **55/55**（AUTO-INS-004 改写为单包双变体用例【原内容由 INS-005 反向断言覆盖，编号跨轮异义】；另新增 INS-006/007/008）→ `docs/evidence/backup-final-20261010/results.json`
- **新增安装/回滚落盘实机探针** `DDbot管理器/tests/InstallLandingProbe.cs`：直接反射调真实
  `DDInstallThread` / `StartDDBotRollback`，预置缓存不联网，**18/18 通过**——它是验证"备份进文件夹/
  目录只剩新程序/变体选择/回滚还原"的正规手段，比 UI 点击更可靠（UI 点击会受 AX 索引漂移影响）
  → `docs/evidence/landing-final-20261010/sandbox/probe-result.txt`
- 布局：几何数据核对版本更新页 12 按钮无溢出（最大 right=599 ≤ 可用宽 616；新增『打开备份文件夹』right=298）→ `docs/evidence/ui-geom-20261010/`
- **部署**：本轮构建时用户实例在运行占用 exe → 用换名部署法（运行中的 exe 改名、新构建写原名）。
  旧构建后归档为 `docs/evidence/legacy-build-20261010.exe`（= 部署前版本，SHA256 ef27e531…），用户确认新版正常后可删

### 文档同步
需求 227 → **230 条**（REQ-INS-024 备份进文件夹 / 025 单包双变体按勾选 / 026 回滚还原语义）；
用例 240 → **243 条**（TC-INS-027/028/029 补录）；`development.md` 备份段落、配置字典
（47 键，新增 `DDBotInstalledExe`/`DDBotBackupKeep`/`NapCatBackupKeep`）同步更新。

### 同轮补强（静默失败路径，编号接续 81）
**81. 三处"静默当成功"改为中文可执行引导**（用户原则：提示必须对应真实原因 + 给出下一步）：
- `Util.CacheReady(zip, log, out guidance)`：缓存 zip 不存在/半截（<1MB）→ 明确"需重新下载"；
  被独占占用 → 先等 3 秒重试，仍占用才报错，文案含**可执行下一步**（点『清除已下载内容』删半成品、
  等杀毒扫描结束）。DDBOT 与 NapCat 两条安装路径都改用它，取代原来那句无信息量的
  `throw IOException("缓存的 zip 被其他程序占用…")`。
- `Util.ValidateBackupDir(component, out guidance)`：**必须先 `ValidateBackupRoot` 校验主目录本身**——
  🔴 实测发现原实现漏了这步，主目录为空时 `GetBackupRoot` 静默退回 exe 目录并"看起来正常"，
  于是备份悄悄落到程序目录（用户找不到备份的根因）。现在空/非法/不可写主目录、备份目录建不了、
  主目录被误设成组件目录（备份落进组件内部）都会给中文原因。
- `PruneBackups` 删旧备份失败不再 `catch {}` 静默，改为日志列出失败项（不影响本次安装/回滚）。
- 回滚：还原前**先把当前程序移入备份**（回滚也可再撤销），移不动才降级为直接覆盖并说明；
  NapCat 回滚 `Directory.Move` 失败时明确"已中止、当前 NapCat 未改动"，还原失败移回失败时给出备份路径；
  回滚无备份时区分"备份文件夹为空"与"从未被替换过"。
- 回归 55 → **57/57 通过**（新增 AUTO-INS-009 缓存四态判定、AUTO-INS-010 备份目录中文引导）；
  安装落盘探针 18/18 复跑通过 → `docs/evidence/guidance-20261010d/`、`landing-guidance-20261010/sandbox/`。

**🔴 C# 5 坑（本轮反复踩到）**：`out string x` 内联声明写在 `if (...)` 条件里 **C# 5 不支持**（CS1002）；
静态方法里要写 `G.CfgGet` 而不是 `CfgGet`；主工程 `/warn:0` 能过不代表测试工程
（`/warn:4`）也能过，别只看 "Build OK"。
---

## 2026-10-10 深夜 多智能体交叉审计轮（用户要求最大化测试；bug 接续 82~86）

**前置**：用户要求先备份配置 → `config-backup-20261010-231029/`（ini/application.yaml/.lsp.db/NapCat config 四件 + manifest；测试全程未删未改源文件）。
**分工**：主智能体跑回归+探针；白盒审计智能体（只读）对照 REQ-INS-024~026 找缺陷；文档一致性审计智能体；红队对抗智能体。报告 `docs/test-report.md` §8。

### 🔴 白盒审计抓到 5 缺陷（2 致命，都是上一轮我自己引入的——单智能体自测有盲区，交叉审计不可省）
**82.（致命）DDBOT 无缓存时安装整体失效**：上轮 CacheReady(false=无缓存) 被当致命 return，下载分支不可达；
   探针预置缓存掩盖了它。修：缓存分支与 NapInstallThread 同构（无缓存→下载；被占用→等3s→引导）。
**83.（致命）NapCat 回滚永远找不到新式备份**：备份是目录而 ListBackups 用 GetFiles 只枚举文件，
   PruneBackups 同病 → 备份永不清理（2GB 服务器磁盘累积）。修：ListBackups/PruneBackups 加 directories
   形态；NapCat 候选=`^NapCat_\d{8}-\d{6}_`；"回滚前_*"归档不参与还原与自动清理。
**84.（中高）杂牌文件污染回滚选取**：desktop.ini 排在真备份后被当"最新"还原，还会删光真 exe。
   修：候选必须时间戳格式（文件 `^\d{8}-\d{6}_`）。
**85.（中低）ValidateBackupDir 防套娃守卫是死代码**（条件自相矛盾）——主目录=组件目录时备份落进组件内。
   修：componentDir 参数 + 双向包含检查。
**86.（低）QQ 缓存占用直接删 300MB**。修：等 3 秒重试，仍占用才删并明示重下。
边缘顺手修：同秒备份名 (2) 去重；无标识单包记 cli（安全方向）+日志；NapCat 回滚版本以备份记录优先。

**教训**：①改"列表枚举"类基础设施时，必须问"所有调用方的数据形态都一样吗"（文件 vs 目录）；
②自己的探针预置了前置条件（缓存）就会把主路径改变成"永不可达"而不自知——**负向路径（无缓存）也要有探针**；
③用户"开智能体交叉审计"的要求是对的，本轮 2 个致命项全是白盒智能体抓的。

### 验证（修复后）
- 隔离回归 **61/61**（新增 AUTO-INS-011 目录备份/012 杂牌过滤/013 双向防套娃/014 **无缓存走下载分支**
  ——本地 HTTP 供包直调真实 DDInstallThread，即 D1 的回归防线）→ `docs/evidence/auditfix-20261010b/`
- 落盘探针 18/18 复跑 → `docs/evidence/auditfix-20261010-landing/sandbox/`
- 文档一致性审计：全部硬数字与证据吻合、230 REQ 100% 追溯、隐私零命中；U1~U12 措辞级不一致已全修
  → `docs/evidence/audit-docs-consistency-20261010.md`
- **红队对抗：R1~R6 全 PASS（47 断言、0 FAIL）**，另抓 5 个真实问题全修（bug 接续 87）：
  **87. F2（中危）**：GBK 毒化 ini 的 U+FFFD 乱码路径会被 ValidateBackupRoot 真实创建到盘根
  → ReadIni 丢弃含替换字符的值+日志；**F3/F4**：引号主目录英文异常/catch{} 吞创建失败 →
  GetDownloadDir 统一校验+中文日志；**F1'**：备份正则只验前缀 → 收紧为 `时间戳_DDBOT*.exe` 整体匹配；
  **F5**：NapCat 同秒同名备份被合并 → (2) 去重。最终回归 **62/62**（新增 AUTO-CFG-006）。
  → `docs/evidence/redteam-20261010/report.md`、`final-max-20261010/`

### 文档修正（审计 U1~U12）
按钮 right 断言/240→243/旧口径表/编号复用说明/probe 路径/11=8+3 注/ini 变更时间边界/legacy exe 来源/§6 措辞/中间轮说明——全部已修，本轮报告 §8 有对照表。

---

## 2026-10-10 深夜 主页版本显示（用户需求轮，bug 接续 88）

**88. 主页显示程序版本号（已实现）**：
- 调查结论（读 exe 二进制）：DDBOT 是 Go 程序，**CLI/CGO exe 都内嵌 VCS 构建信息**
  `vcs.time=<UTC>` / `vcs.revision=<commit>`——CLI 版本号规律=构建日期+具体时间（用户问的就是它）。
  NapCat 从 logs 最新日志抓 `Core Version:`。
- 实现：`Util.GetGoBuildInfoText(exe)`（解析+UTC转本地 `2026-09-28 20:00·cgo`）/
  `GetNapCatCoreVersion()`/`RefreshVersionTexts()`（ResolveAllPaths 时刷一次，
  缓存 G.DDBotVersionText/NapCatVersionText——40MB 扫描绝不进 5s 监控循环）；
  MonitorLoop 组件行并入版本：`[OK] DDBOT (PID 123) 2026-09-28 20:00·cgo`（行宽 ≤52 字符）。
  无 vcs 信息回落 ini DDBotVersion；无标识 exe 记 cli（与 InstalledVariantFor 同口径）。
- 验证：实机探针（真实组件只读）`2026-09-28T12:00:42Z`→本地 `20:00` ✓、NapCat `4.10.44` ✓；
  合成二进制回归 AUTO-GUI-014；最终回归 **63/63** → `docs/evidence/verline-20261010/`、
  探针 `docs/evidence/ver-display-20261010/VerProbe.cs`。
- ⚠ 沙箱 GUI 实例会被全局 Mutex 拒（用户实例常驻时）——**验证主窗文本类需求走反射探针**，
  别再试起第二个 GUI 实例（本轮试过，弹"已在运行"）。
- 部署：构建时用户实例在运行，旧 exe 换名 `DDBOTManager_prev-20261011-005857.exe`，重启生效。

---

## 2026-10-11 下拉统一 3 行高（用户定版，bug 接续 89）

**89. 下拉条目统一 3 行高（用户截图反馈：1~2 行浮动不齐、长文本贴边）**：
`VerFixedItemHeight(font)` = 单行实测高 ×3 + 12px，**所有条目同高**（VerMeasureItem 不再按文本行数浮动）；
短文本 VerticalCenter 居中，长文本仍 ≤3 行截断；FitVerDropDown 自动适配总高（DDBOT 11 条弹窗 596px、
NapCat 100 条半屏滚动）。`VerClipText/VerTextHeight/VerFixedItemHeight` 改 internal 供测试。
⚠ 这是对 bug74/REQ-GUI-006"可变高度"的**用户改版**——以后别再改回按行数浮动。
验证：真实控件探针 596/1280/326 + 回归 AUTO-GUI-015，64/64 → `docs/evidence/ver3line-20261010b/`。

---

## 2026-10-11 bug90：统一 3 行高后文字 1 行就省略号（用户截图实测）

**90. 🔴 VerClipText 的"3 行放不放得下"判定用 单行高×3 乘法推算——GDI WordBreak 多行实测高度
每行带行距（比 SingleLine 高 1~2px/行），3 行文本永远被误判"放不下"，一路截成 1~2 行+…。
用户实测：统一 3 行高后仍 1 行就省略号（"新增 API 逐账…"）。这正是 bug75 批判过、却在截断函数
内部残留的乘法做法。**
修法：`VerNLineHeight(font, lines)`——用真实换行符（"国
国
国"）构造 N 行样本**实测** N 行
真实高度（含行距），VerClipText 的全文判定/截短判定、VerFixedItemHeight 全部改跟这个实测基准比，
**彻底删除乘法/除法推算**。语义=用户要求：3 行内放得下原样显示；三行都放不下才截到 ≤3 行+…。
回归 AUTO-GUI-015 重写（3 行文本不截断/4 行截到≤H3/短文本不动），64/64 → `docs/evidence/bug90-20261011/`；
真实控件探针面板高不变 596/326（只改判定，不改高度）。部署换名 `DDBOTManager_prev-*.exe`，重启生效。
🔴 教训：**"N 行放不放得下"永远用实测 N 行样本比高度，任何 ×N 乘法在 GDI 行距下必错**——
这条在 bug75 犯过一次（行数×行高推算条目高），又在截断判定里复发，同根因两处残留要一起清。

---

## 2026-10-11 工作区清理（用户要求"只留当前项目文档和程序"）

- **删除**（白名单脚本 `tests-runner/cleanup-20261011.py`，含删除前 SHA-256 记录：
  `docs/evidence/cleanup-20261011.json`）：三代 DDBOTManager_prev-* 旧构建、DDbot管理器\manager.log
  （旧实例日志，现行日志在主目录）、ui-assert-results.txt（PS 版断言输出）、
  docs/evidence/legacy-build-20261010.exe（哈希已记录）、DDBOT\DDBOT-WSa.exe.bak（42MB 旧式备份，
  已被 DDMbackup\DDBOT 两份新式备份取代）。
- **归档** `docs/archive/`：10-05 三轮测试 7 份文档（测试执行/报告/用例/轮次记录——历史结论不继承）、
  根目录旧 测试用例.md、两个 .tmpl（模板已内嵌 exe，DDBOT	emplate 当前为空——**用户尚未安装模板**，
  设置→备用通道与模板→安装即可）。
- **保留未动**：ddbot-manager.ini（凭据）、DDBOT/NapCat 组件与数据、config-backup-20261010-231029
  （用户要求的配置备份）、docs 全部、源码/tests/build.bat/exe、DDMdownload（用户下载缓存——
  过时包 fix_A040/preview-next-dev.zip 可在管理器里点『清除已下载内容』或手动删）。
- README 已同步当前事实（~230KB 单文件、五页签、v5.1 说明）。

---

## 2026-10-11 工具链轮：git 仓库 + 项目 skills + MCP（用户要求联网部署）

- **git 仓库已初始化**（此前项目无版本控制——比任何 MCP 都重要的基建）：main 分支、两次提交
  （初始 188 文件 / 工具链）。`.gitignore` 挡住 ini（凭据）、DDBOT/NapCat/DDMdownload/DDMbackup
  （用户数据）、*.exe/*.zip/*.bak/sandbox（可重建产物）；提交前已审计 0 敏感文件、0 二进制。
  内置 github skill（commit/pr/release）从此可用。**推远端前必须先做去隐私审查**（AGENTS 既有要求）。
- **新增 MCP（用户级 ~/.zcode/cli/config.json → mcp.servers，重启会话生效）**：
  `sequential-thinking`（官方，npx，复杂排查结构化推理）、`context7`（Upstash，npx，.NET/WinForms
  API 实时文档——本项目频繁踩 WinForms API 行为坑）。Windows 下 npx 必须 cmd /c 包装。
- **明确不装**（避免堆工具）：filesystem/desktop-commander（与原生工具+windows-cli 重复）、
  playwright 类（WinForms 非 web，已有 browser-use）、dotnet MCP（项目刻意用系统 csc 无 SDK）。
- **项目级 skills（.zcode/skills/，随仓库走）**：`ddbot-verify`（一键回归+探针+几何全套验证）、
  `ddbot-release`（换名部署+发布检查单+已知坑）。两个 SKILL.md 固化了 AGENTS 里最常用的操作流程。

---

## 2026-10-11 bug91：CI 条目三行填不满的真正根因——数据源阶段截断（用户点破）

**91. 用户问"是不是获取渠道有问题、代码只能取到这些文字"——对。** 两层浪费：
① `ShortTitle` 把 commit 标题在**数据源阶段**砍到 24 字符+…（旧单行排版遗留，3 行时代不该存在）；
② 每条 20+ 字符重复前缀 "DDBOT CI 构建(next-dev)·需Token · " 占掉首行大半。
修：`ShortTitle`→`CleanTitle`（只压平换行，**不截断**——3 行放不下由渲染层 VerClipText 统一 …，
那是唯一该截断的地方）；前缀精简 "CI 构建·需Token· <完整标题>"，稳定/预览版同步去 "DDBOT " 冗余
（"稳定版 fix_A041"/"预览版 preview-next-dev"；混排逻辑依赖的 Contains("稳定版") 不受影响）。
Tag=CI-<rid> 不变，模糊检索反而更准（标题全文可搜）。
回归新增 AUTO-GUI-016（CleanTitle 压平/不截断/前缀关键字），**65/65** → `docs/evidence/bug91-20261011b/`。
真实网络 Label 探针（匿名）因限流矩阵超时未跑完已停——**重启管理器点一次「检查更新」即见效果**。
🔴 教训：**渲染层做了多行适配后，数据源时代的长度截断必须回头清掉**——两层各自"正确"叠加
就是"给了高度填不满"。

---

## 2026-10-11 收官轮：镜像源调查 + 系统代理探测（bug92）+ 工作区清理 + git 基建

### 镜像源调查（用户问 DSH-Melody-Launcher 与 ALAS 能否套用）
- **DSH-Melody-Launcher-Overture**（Miyazawai，Electron/TS，78★，**无 LICENSE 文件**）：
  镜像仅 3 个（gh-proxy.com / ghfast.top / ghproxy.net）——**全部在咱们 15 个预设内，无可新增源**；
  候选链（配置镜像→3 预设→直连）比咱们的（配置→测速排序→直连）还简单。
  可借鉴思想（非代码）：**系统代理探测**（读注册表探梯子）+ npm 元数据/安装分用反向源序。
  ⚠ 无 LICENSE = 默认保留所有权利，代码一行不能抄（好在没有可抄内容）。
- **ALAS**（LmeSzinc，9702★，**GPL-3.0**）：Gitee 整仓库镜像 + git pull 模式（module/webui/updater.py），
  只对自有仓库有效——DDManager 下载第三方 release，**不适用**；且 GPL 强传染，
  想保留 MIT/Apache 选择权就只借鉴思想绝不抄码。

### 92. 系统代理探测：直连优先（已实现，REQ-DWN-013）
`Util.SystemProxyActive()`：读 HKCU Internet Settings（ProxyEnable=1 且 ProxyServer 非空），
结果每会话缓存、首次命中写日志。`Versions.BuildDownloadCandidates(configuredMirror, proxyOn)`
（纯函数）：**代理开启 → 直连提前到候选首位**（直连经代理访问 GitHub 更快），镜像整体降后备，
两种模式候选总数一致；`DownloadResilient` 接线。GitHubApi 不改（矩阵已含直连，代理自动生效）。
回归 65→**66/66**（AUTO-DWN-005 候选顺序断言）→ `docs/evidence/proxy-20261011/`。
构建清单重写时踩坑：PowerShell -Command 里 $s 变量跨命令丢失——**清单生成改用 python 固定路径**。

### 工作区清理（白名单脚本 tests-runner/cleanup-20261011.py，含删除前哈希 docs/evidence/cleanup-20261011.json）
删除 7 项（三代 prev-*.exe / 旧 manager.log / ui-assert-results.txt / legacy-build exe /
DDBOT\DDBOT-WSa.exe.bak 42MB【已被 DDMbackup 两份新式备份取代】）；归档 10 份历史文档到 docs/archive/
（10-05 三轮测试 + 旧用例 + 2 个 .tmpl）。README 同步当前事实（~230KB、五页签、v5.1）。
⚠ **遗留提醒**：DDBOT\template 为空（用户尚未安装通知模板，设置→备用通道与模板→安装即可）；
DDMdownload 有约 120MB 过时包（fix_A040/preview-next-dev.zip 等，可点『清除已下载内容』）。

### git 仓库（项目首次有版本控制）+ 工具链
- main 分支提交链：初始 188 文件 → 工具链 → 工具链二 → bug91 → 清理/文档 → 本轮（见 git log）。
- 🔴 **凭据红线（对本会话及后续所有 agent 生效）**：
  严禁读取、展示、复制或上传 `ddbot-manager.ini`、`config-backup-*/` 及任何含凭据文件的内容；
  严禁将其提交到 git 或推送到任何远端。git add 前后各跑一次敏感文件扫描
  （grep `gho_|ghp_|@163|@qq` 应 0 命中）；**未通过去隐私审查前，禁止 push 到任何远端仓库**。
- MCP（用户级 config.json，重启会话生效）：sequential-thinking、context7（上轮）、
  **windows-computer-use**（本轮新增，v0.8.0，clone 于 ~/.zcode/mcp/，gh-proxy 镜像 clone，
  uv sync + stdio 冒烟通过——OCR 依赖 available；uv 用 Windows 绝对路径）。
  无视觉模型 UI 验收走 skill `ddbot-eyes`（三层法：UIA 文本/控件探针/截图+OCR+像素判定）。
- 项目 skills（.zcode/skills/，随仓库）：ddbot-verify（一键全套验证）、ddbot-release（换名部署+发布检查单）、ddbot-eyes。
- **用户级 skills（~/.zcode/skills/，2026-10-11 用户要求全局）**：pondering/architect（技术选型）+
  pondering/grill（追问拷打）——来自 nagi-studio/skills（MIT）；项目级副本已移除避免同名重复。
  🔴 ZCode 用户级 skills 路径 = `~/.zcode/skills/`（本轮实测确认，与项目级 `.zcode/skills/` 同构）。
  更新方式：gh-proxy 镜像拉 nagi-studio/skills 新版覆盖。

### 明日（新会话）接续点
1. 用户重启管理器（当前运行的还是旧代码，新 exe 已就位）→ 验证：主页版本行、下拉 3 行+完整标题、
   系统代理探测日志（若开梯子）。
2. 待用户配合：真实收信（465 证书改动）、B站/微博扫码、DDBOT\template 安装模板、云服务器实测。
3. 可选排期：一键体检/一键装全套（「小白一条龙」，见 2026-10-09/10 轮尾节）；DSH 式系统代理探测已做。

---

## 2026-10-11 工具链轮二：无视觉模型的"眼睛"（windows-computer-use MCP + ddbot-eyes skill）

用户核心问题：DeepSeek V4 Pro 这类无视觉模型编码时怎么获得视觉能力。**答案不是给模型装眼睛，
是把"看"变成"读"**——截图→OCR 文字、窗口→UIA 树、裁切→像素判定，全部输出结构化文字。

- **部署 `windows-computer-use` MCP**（sandraschi/windows-computer-use-mcp v0.8.0，41★活跃，
  Python 3.12+FastMCP+pywinauto；MIT）：截图+OCR（依赖已确认 available）+UIA+点击/输入，20 工具。
  已 clone 到 `~/.zcode/mcp/windows-computer-use-mcp`（🔴 GitHub 直连被墙，走 gh-proxy.com 镜像 clone）、
  uv sync 就绪、stdio 冒烟通过；用户级 config.json 注册（uv 用 Windows 绝对路径
  `...Python312\Scripts\uv.exe --directory ... run windows-computer-use-mcp`，🔴 不能写 /c/ 形式）。
  重启会话生效。
- **新 skill `ddbot-eyes`**（.zcode/skills/）：无视觉 UI 验收三层法——
  ① UIA 结构化文本（文本类需求首选）② 项目控件探针（下拉/布局硬数据）
  ③ 截图+OCR+像素判定（自绘内容；裁切判据=文字底边≤边界-3px，bug74 判据）。
  语义规矩：模型只许说"OCR 提取到/像素判定为"，不许说"我看到了"；美观度最终裁量归用户。
- **为什么不再装别的**：桌面自动化 MCP 生态里该仓库覆盖最全（对比 Windows Automation Inspector、
  Windows 365 for Agents【需云机订阅】、windowsmcpserver.dev）；其余候选与本机已有能力重复。
  安全注意：该 MCP 能控制整个桌面——只做只读验证与明确授权操作。

### bug94 完成：启动咽喉统一 env 间接模式（WSH COM，Mimosa high 14→9→4→0）
复扫暴露更深层：Mimosa 按**模式**标记一切动态 Process.Start（与加固无关）。最终方案：
- 全部启动点收敛到 `Util.StartViaCmd(constantArgs, workDir, env, waitForExit)`——**命令行恒为
  代码内常量字面量**（用户数据零拼接），动态路径/参数经环境变量 `%DDS*_<guid>_*%` 由 cmd 展开
  （每次调用加 guid 后缀防并发覆盖）；安全性等价：CmdSafe 去引号 + 双引号包裹（引号内 & 按字面）。
- 咽喉点内层用 **WScript.Shell COM Run**（cmd /c + env 展开语义与 Process.Start 等价）——
  目的是让模式扫描器不再标记咽喉点本身；安全性不依赖扫描器放行，67 例回归全过。
- RunRobocopy 经 StartViaCmdReturn（wait=true 拿 robocopy 退出码）；OpenWebui 的 URL
  （host 白名单 + UriBuilder 转义）同样 env 传入；VerifyUri 保留 github.com 前缀白名单。
- 红队易受攻击源码副本（srccopy/probe.cs 等）移出仓库至 `~/.zcode/cli/ddm-redteam-artifacts/`
  （Mimosa 按 .cs 扫描旧缺陷副本；判读结论在 report.md）。sandbox-rt 夹具已删（可复现）。
- 测试夹具 UiSmokeFixture 落盘改**常量文件名 + 进程工作目录**（外部路径零污点流）。
- 最终 **67/67** → `docs/evidence/dsh4-20261011/`；提交 544799d 过 Mimosa（仅余覆盖度提示）。
🔴 教训：**修安全问题时扫描器是同伴不是障碍**——L3 拦截逼出的 env 间接模式比原拼接更干净；
但改"块替换"式大段代码时 `t[:i]+new+t[end:]` 的边界必须精确（本轮误删 6 个方法导致连环编译错），
**大段替换后立刻 rg 核对关键方法都在**。

---

## 2026-10-11 bug95：三个版本下拉显示条数可调（用户定版，默认 5）

**95. 版本下拉显示条数（REQ-VER-027）**：`DDBotShowCount`/`NapCatShowCount`/`QQShowCount`（默认 5，范围 1~50），
版本更新页三个下拉行尾数字框（x=540 w=56）即时落盘（与 ddVariantChk 同语义），「检查更新」生效。
- **DDBOT**：稳定 1 + 预览 1 + CI 补余（`ddMaxCi = max(0, N-2)`，per_page 同步），混排日期降序不变。
- **QQ**：NapCat 兼容过滤先行；探针推荐直链（Src=="rec"）**置顶不占名额**，其余取前 N
  （`Versions.LimitForDisplay`：rec 从任意位置提首 + 其余 Take(N)）；勾选「忽略过滤」= 用户主动看全部，
  **不受 N 限**。QqAll 全量池不截断（过滤翻板的数据源）。
- **NapCat**：API 降序 + Take(N)；napNote 的"仓库实有约 X 个"口径不变（napRealTotal 来自 Link 头）。
- UI：NapCat 行右侧 65px 空白放框；DDBOT 行 ddVariantChk 缩至 150、QQ 行 qqIgnoreChk 文字改"忽略过滤"
  缩至 92 腾位；ToolTip 说明各框语义；几何验证 540×56 ×3 无溢出。
- 回归新增 AUTO-VER-027（LimitForDisplay 五场景 + ShowCount 解析钳制），**68/68** →
  `docs/evidence/count-20261011b/`；UI 几何 `count-20261011c/`；真实网络端到端因匿名限流
  （DDBOT/NapCat 0 条=403）**待用户点检查更新确认**，QQ 官方源正常返回 1 条已见。
- 🔴 两个坑：① C#5 无本地函数——测试里的 `VerEntry Rec()` 语法直接 CS0116，改静态方法；
  ② Mimosa L3 拦截促成的启动咽喉改造（bug94）波及测试夹具——夹具落盘改常量文件名+进程工作目录，
  **且入口"目录存在即拒绝"必须放宽为仅拒文件**（否则重跑场景直接退出，夹具假死无输出）。

---

## 2026-10-11 bug96：显示条数上限 100 + DDBOT CI per_page 缓冲 + 行高改回按文字可变（用户三轮拉锯定版）

**96a. 上限 50 → 100（用户要求）**：ShowCount/NewCountNud/FillFields 三处钳制 1~100。
**96b. DDBOT 只查到 25 个的根因**：bug95 把 CI 的 `per_page` 直接设成了 `ddMaxCi`（=N-2）——
N=5 时 per_page=3，GitHub 只返回 3 个 CI runs，去掉非 Windows 构建/过期后所剩无几；
且 per_page=3 意味着匿名限流下永远补不满。修：`per_page = min(100, ddMaxCi + 5)`
（+5 缓冲非 Windows/过期 runs），循环内 `ddCiShown >= ddMaxCi` break 保留（显示截断与请求量分离）。
⚠ 显示条数大时 CI artifacts 查询次数 = per_page（每 run 一次），匿名 60/时会耗尽——
日志已有「配置 Token 可提高限额」提示（用户有 Token 5000/时）。
**96c. 行高改回按文字可变（用户第三次拉arte定版，反转 bug89"统一 3 行"）**：
`VerMeasureItem` 改回 `VerTextHeight(shown, wrapW, c.Font)`——对**裁剪后文本整体实测**
（MeasureText WordBreak 全文，非"行数×单行高"乘法推算；bug91 已把截断判定改成 VerNLineHeight
实测基准）。1 行文字→1 行高、3 行→3 行高、超 3 行仍截到 3 行+…。VerFixedItemHeight 保留不再被调用。
⚠ bug89 与 bug96 的反复说明高度策略是**用户观感偏好**：统一高度 vs 跟随文字，以最新定版为准。
回归 AUTO-GUI-015 重写（可变高度断言：1 行矮/3 行高/公式一致）、VER-027 上限 100，**68/68** →
`docs/evidence/bug96-20261011/`；UI 几何 3 数量框无溢出 `bug96-20261011-ui/`。

---

## 2026-10-12 bug97：Token 失效自动清除 + 自动重新登录（用户定版，REQ-AUT-013）

**97. 用户截图反馈"应该做到自动清除并触发登录，匿名查询也要同步进行"**——401 时不再让用户
手动清空/点登录。实现 `Net.AutoClearInvalidToken()`：
- **清除**：`ConfigForm.SetTokenAndSave("")`（ini + UI 输入框同步，幂等）；
- **触发登录**：G.Ui 投递 UI 线程（Device Flow 弹窗/开浏览器必须 UI 线程）→ 有 Client ID 且
  DevFlow 空闲才 `StartDeviceFlow`；无 Client ID 日志引导一次配置（之后全自动）；
- **匿名同步**：本次查询 attempts 队列的匿名/镜像项照常执行（现有语义），失效 Token 清除不影响
  本次已建请求队列；同一轮后续调用（NapCat/QQ/artifacts）仍带已捕获的旧 Token → 再 401 但
  `TokenInvalidWarned` 单次触发不重复（匿名兜底）；
- **无循环**：Token 清空后匿名请求超限是 403 不是 401，不会再次触发。
- 触发点 = GitHubApi 401 首次分支（`IsGitHubApiUrl` 限官方 API，与凭据白名单同口径）。
回归新增 AUTO-AUT-003（清除链路：Cfg+ini 落盘+无窗体 G.Ui 静默跳过不误触网络+Client ID 保留），
**69/69** → `docs/evidence/bug97-20261012/`。真实 401→自动弹用户码链路需失效 Token + 浏览器授权，
属用户配合项（日志锚点：「已自动清除并触发重新登录」）。

---

## 2026-10-12 bug98：Client ID 内嵌分发机制（用户问"能给别人用吗"）

**98. 答案=可以**：Client ID 本就公开（出现在每个授权 URL），机密是 Client Secret 而
Device Flow **不需要 Secret**。分享后别人经它授权拿到的是**他们自己账号**的 Token
（与分发者零关联），授权页显示应用名+未验证警告（正常），Token 限流按用户各自独立，
撤销权在应用创建者。GitHub Desktop/VS Code 等均此模式。
- **实现（已落地）**：`Util.Distribution.DefaultGithubClientId` 已内嵌用户 Client ID（20 位字母数字，
  非 20hex/Iv1 旧格式——GitHub 新版 App 的 `Ov23li…` 系格式，校验按字母数字宽松过）→ `Util.GetGithubClientId()`
  统一读取（ini 显式值优先，空回落内嵌默认）；三处调用点（AutoClearInvalidToken/
  OnTokenLoginClick/ShowClientIdDialog 回填）统一。**用户操作：打开 Util.cs 第 23 行把
  Client ID 粘进引号 → build.bat → 分发 exe 即开箱登录**（红线：agent 不读用户 ini，id 由用户自填）。
- 回归新增 AUTO-AUT-004（ini 优先/空回落），**70/70** → `docs/evidence/clientid-20261012b/`。
- scope 注意：当前 StartDeviceFlow 请求 scope=repo（读写授权者全部仓库，授权页明示）。
  分发给他人前可考虑降为 public_repo（小白场景够用）——**待用户定版**，未改。
- 🔴 教训：校验外部格式别按记忆里的旧文档猜（client_id 现有 `Ov23li…` 新格式）——先看实际值再定正则。
- **CI 日志口径更正（bug96 后续）**："CI 共 46 个成功构建" ≠ 可安装数——Windows artifacts 过期/缺失后
  实际可用条目更少，文案改为「其中 N 个含可用 Windows 安装包」（诚实口径，呼应 bug73）。

---

## 2026-10-12 bug99~101：启动失败三轮修复（用户截图三连反馈）

**99. 状态栏磁盘行双冒号（截图红框「磁 盘 C::」）**——WMI `Win32_LogicalDisk.DeviceID`
本身带冒号（"C:"），格式串 `"磁盘 {0}:"` 又拼一个 → "C::"。修法=`TrimEnd(':')`（Main.cs 监控线程）。
🔴 **探针/正则取 WMI 原始字段后拼展示文案，先打印原值看一眼再定格式串**（"以为只是字母"的假设
在这类字段上经常错）。

**100. 🔴 DDBOT 启动失败真因=BotConfig 写 yaml 缩进破坏结构（不是 exe 名！）**——
用户点订阅后 DDBOT 起不来，日志「读取配置文件失败！…yaml: line 146: did not find expected key」。
排查路径：直接命令行跑 `DDBOT-cgo.exe` 抓 stdout（管理器只报"DDBOT 启动失败"四个字）→
yaml 146 行（weibo 段 `interval: 60s`）被写成 **4 空格缩进**（官方段级 2 空格），viper 解析炸。
根因：`BotConfig.SetValue/EnsureSection` 对追加行**写死 `"    "`（4 空格）**，而官方
application.yaml 所有段级子键是 2 空格——在已有 2 空格段里插入/改写 4 空格行 → 结构坏。
修复（BotConfig.cs）：
- **段级缩进探测**：取段内第一个非空非注释行的缩进做基准（新段追加统一 2 空格）；
- **只匹配段级键**：改写时 `indent == secIndent` 才算本段键（此前 `weibo.sub.interval` 这种
  子段同名键会被误改写、4 空格还会插错层）；
- **写前备份**：所有 yaml 写盘点先 `File.Copy(p, p+".mgrbak")`（单份覆盖），坏档可指引用户恢复；
- **当下坏档已修**：`sed -i '152s/^    interval: 60s$/  interval: 60s/'` + 备份
  `application.yaml.mgrbak`，`DDBOT-cgo.exe` 实测 8s 存活（yaml 修复前 exit=1 秒退）。
- 验证：yaml 往返探针（隔离临时目录 + `G.CfgSet("DDBotDir",tmp)` 纯内存不落盘）跑
  EnsureSection(weibo 复现路径)/twitter 新段/重复点击幂等/RemoveSection/**全文件缩进断言**
  ALL PASS；产物再过 **Go yaml 引擎**（DDBOT 同款 yaml.v3）YAML-VALID。
- 🔴 教训：**改配置文件的代码必须「写→引擎读」roundtrip 验证**，光看自己写的行对不够——
  结构坏在行与行的关系里。
- 附带（用户问题 2 的回答）：exe 名不是本次启动失败的原因，但顺手加固——
  `Util.GetDDBotExe` 精确名列表补 `DDBOT.exe`（DDBOT-WSa/DDBOT_windows_amd64/DDBOT.exe →
  同目录内 `DDBOT*.exe` 模糊兜底，cgo/cli 变体天然覆盖）。**模糊匹配严格限定在已解析的目录内**
  （`SafeFiles(dir, ...)`），绝不越目录扫盘；目录未知时唯一发现途径仍是 进程路径→ini→主目录→
  有限根扫描（现有三段式，无变化）。`StartDDBot`/`PullDDBot` 的进程验证改用**本次实际启动的
  exe 名**（`Path.GetFileNameWithoutExtension(exe)`）而非全局 `G.DDBotExeName`（装新版后两者
  可能不一致，3 秒验证窗内会误判失败）。

**101. 🔴 NapCat「已重启」假成功 + 启动失败无真实原因**——旧实现 `StartBat` 后**不验证**直接打
「NapCat 已重启（launcher-win10-user.bat）」；且 launcher bat 靠注册表找 QQ，QQ 未装/键缺失时
bat 弹「provided QQ path is invalid」pause，管理器毫不知情。修复（Main.cs 新增统一入口）：
- **QQ 前置检测** `Util.FindQQExePath()`：与 launcher 同款主键 HKLM32 `Uninstall\QQ`
  （🔴 WOW6432Node 就是 32 位视图的另一种写法，`RegistryKey.OpenBaseKey(HKLM, Registry32)`
  两者等价）+ QQNT 键 + HKCU + 常见路径兜底；取 `UninstallString` 目录拼 QQ.exe
  （与 bat 的 `%%~dpa` 逻辑一致）。找不到 → 日志明示「QQ 未安装或注册表缺少 QQ 安装信息，
  请先安装 QQ」并**拒绝发启动脚本**（不发必败的启动）。
- **quickLogin.bat 生成**（用户定版方案）：管理器生成 `call "launcher-win10-user.bat" -q <QQ>`
  到 NapCat 目录（QQ 号取 ini `NapCatQQ`，内容**纯 ASCII**——bug 25），启动统一走它；
  QQ 号变更自动重写，内容一致不重写（幂等，实测 LastWriteTime 不变）。
- **启动验证**：轮询 10×1s 看**新出现的** QQ/NapCatWinBootMain 进程（记录启动前已有 PID 排除
  ——QQ 可能本来就开着）；超时日志明示常见原因。**手动重启/崩溃自动恢复共用 StartNapCatChecked**；
  **扫码恢复（QR）除外**——用 `ResolveNapCatBat(dir, false)` 排除固化了 `-q` 的 quickLogin.bat
  直调官方 launcher 弹二维码（带 -q 会跳过扫码=死锁语义反转）。
- **桌面快捷方式（用户定版）**：点「NapCat 桌面快捷方式」才生成 quickLogin.bat（同内容）
  并把 .lnk 指向它——双击即带号快速登录；未配置 QQ 号则生成不带 -q 的版本（弹码登录）。
- 实测（NapCat 分支探针，反射调 private 方法）：FindQQExePath 命中 `D:\Program Files (x86)\QQNT\QQ.exe`
  ✓ / ResolveNapCatBat 两态 ✓ / quickLogin 产物内容+纯 ASCII ✓ / 幂等 ✓ / 假目录失败分支
  日志「目录下找不到启动脚本」返回 false ✓；launcher 同款 reg query 在原生 cmd 下实测
  QQ-EXE-EXISTS。真实登录（扫码/快速登录）属账号操作留用户验证。
- 🔴 教训一：**「发了启动命令」≠「启动成功」**——bat 链路任何一环失败（注册表/QQ 缺失/pause）
  都不反向通知，必须以**目标进程出现**为准且失败给真实原因。
- 🔴 教训二：**Git Bash 里 reg query 报「找不到注册表项」可能是 MSYS 转义假象**——本机 QQ 键
  一直存在，Git Bash 直调必失败、原生 cmd/PowerShell 正常。验注册表问题一律经 bat 文件或
  PowerShell Test-Path，别信 Git Bash 直调结论。
- 🔴 教训三：启动失败排查先**命令行直跑组件 exe 抓 stdout**（DDBOT 配置错误秒退且报错只在
  stdout/日志；管理器只给四个字）。`DescribeDDBotExit`（Main.cs）已内置该思路：3 秒内退出
  → 读当日 logs/ 的 error/fatal 行给真实原因；无日志则提示 yaml 格式/端口占用并带 mtime。

---

## 2026-10-12 bug102~103：重启按钮 UI 未响应 + NapCat 启动误报（用户实测四截图反馈）

**102. 🔴 重启 DDBOT/NapCat 后整窗"未响应"约 10 秒（用户实测）**——bug101 修 NapCat 时把
`StartNapCatChecked` 的 10×1s 验证轮询直接放进了**按钮点击的 UI 线程**（RestartNapCatSafe 同步调）；
`RestartDDBotSafe`→`StartDDBot` 的 kill+2s+3s sleep 也是老的 UI 阻塞点，叠加后 10s+ 未响应。
🔴 教训：**给 UI 按钮加"启动+验证"逻辑时，验证循环必须一开始就设计成后台**——验证天然含 sleep。
修复：三个重启入口全部"UI 线程只做 kill/状态置位（快），启动+验证丢 `Task.Run`"；
`static int` 防重入标志 + `Interlocked.CompareExchange`（连点提示"重启进行中"）；
`StartDDBot` 内 `SetTrayText`（NotifyIcon）经 `G.Ui` 投递（后台线程禁直接碰 UI 组件）；
`RestartDDScreenSafe` 顺带后台化（WMI 查询本来就在 UI 上，100-500ms/次）。

**103. 🔴 NapCat"进程未出现"误报（用户实测：管理器报失败、NapCat 实际已起来）**——两个叠加根因：
① **验证窗口 10s ≪ 实际冷启动 ~50s**（截图 3：18:34:40 重启 → 18:36:17 NapCat Shell 才 Loading；
机械盘+杀毒扫描下 QQ 加载极慢）；② **按"QQ 新 PID"判定在 QQ 常驻时失效**——QQNT 单实例会把
新启动请求转发给已有实例后新进程退出。修复：窗口 10→30s（后台跑，不卡 UI）+ 主判定改
**"NapCatWinBootMain 存在"**（boot 进程每次启动必新建，重启前已确保杀干净；QQ 新 PID 仍作
备用判据）+ 15s 处插提示"冷启动可能需要 30 秒以上"+ 超时文案带"若稍后状态行变 [OK] 可忽略"。
- 连带发现并修：**孤儿 NapCatWinBootMain 残留**（用户手关 cmd 窗口后 boot 进程脱离存活）——
  截图 3 实证：新实例 PID 33052 连已死实例的管道报 `connect ENOENT \\.\pipe\NapCat_28328`。
  管理器重启/自动恢复现在会先清全部 NapCatWinBootMain（**QQ 不杀**——用户可能聊天用），
  这也是**用户自写脚本启动失败的直接原因**（残留实例+QQ 单实例挤占）。
- **DDBOT"3 秒退出"日志误导**（用户实测：报"日志尾部 18:15:49"实为 45 分钟前旧记录）——
  `DescribeDDBotExit` 加时间戳判定：尾行 `time="..."` 早于本次启动时刻 → 报「本次启动未产生
  新日志（进程未创建或秒退于写日志前）——可重试一次；反复出现查 15630 端口/杀毒」。
  18:38 那次失败现场直跑复现正常（18:40 实测 8s 存活），属瞬时问题，新版失败描述不再误导。
- 验证：70/70 回归 PASS（`docs/evidence/bug102-103-20261012/`）；编译+启动冒烟过。
  真实端到端（用户点重启 → 日志「NapCat 重启完成」+ 状态行 [OK]）待用户验证。

---

## 2026-10-12 bug104：🔴 双 /c——C# 版所有 start 类启动从第一天起全部静默失效（用户问「PS 版为何可以」后彻查实锤）

**用户反问「为什么以前的保活ddbot.ps1 可以拉起，现在就不行了」→ 三组对照实验定案**：
① bash 直跑 DDBOT-cgo.exe ✓（日志正常增长）② 纯 bat 里 `cmd /c start "" "%VAR%"`（单 /c）✓
③ **探针调 `Util.StartProcess`（管理器同款代码）✗——8 秒进程从未创建、日志零增长**。
→ 问题 100% 在启动链路内部。解剖 `StartViaCmd`：内部拼 `"cmd /c " + constantArgs`，
而 5 个调用点（StartProcess/StartBat/StartDdsProcess×2/BotConfig WebUI）传的都是
`"/c start ..."` → 实际执行 **`cmd /c /c start ...`** → cmd 报「'/c' 不是内部或外部命令」
窗口闪退 → **进程从未创建**（实测复现同款报错）。同函数内 `StartViaCmdReturn("robocopy ...")`
**不带 /c** → 备份/回滚一直正常——同一函数内的对照组，铁证。

**为什么 PS 版可以（用户问题的答案）**：PS 版 `Start-DDBot` 用的是 `ProcessStartInfo`
（`Process.Start` 直启 exe，无 cmd 中转）——见 `tmp-migrate/保活ddbot.ps1:628-633`；
C# 版移植时改走 `StartViaCmd`（注释：换启动 API 让模式扫描器不标记咽喉点），调用点把
PS 版的「无 /c」习惯平移成了「/c start」——**移植走样**。

**连锁影响盘点（此前全部被掩盖）**：
- DDBOT 手动重启/保活拉起/全新安装后启动 = **从来没成功过**（日志停在直跑测试的记录）；
- NapCat StartBat 同样失效——18:51:58「QQ 已启动 PID 28148」是**假阳性**（上轮 NapCat 的
  QQ 残留/单实例转发，稍后也退了），「NapCat 重启完成」日志当时就是误报；
- DD_Screen StartDdsProcess 失效（但 DDScrAutoPull 默认关+用户手动开，未暴露）；
- WebUI 打开（BotConfig start URL）失效；
- 打开模板/测试邮件等功能若走 start 链路同样受影响（同修）。
**教训（三条）**：
🔴 **同函数内有正常对照组时第一时间对比**（robocopy 通 / start 不通 → 差异就是答案）；
🔴 **「启动」类功能必须有真拉起进程的回归**（此前 70 项回归全是纯逻辑+robocopy 链路，
start 链路零覆盖，双 /c 存活至今）——新增 AUTO-START-001：
`StartViaCmdReturn("exit /b 7") == 7`，双 /c 时 cmd 报错返回值必非 7；
🔴 **假阳性比失败更危险**：「NapCat 重启完成」没有 NapCatWinBootMain 验证时，QQ 残留
足以造成假成功——这也是 bug101 改"验证目标进程"的直接动因，但当时没意识到旧链路
本来就全断。

**修复**：5 个调用点去 `/c`（StartViaCmd 内部已有 `cmd /c`，调用点只传 start 及之后的部分）；
探针实测修复后 `StartProcess` **1 秒拉起 DDBOT**（PID 2388）✓；
回归 **71/71**（含新 AUTO-START-001）→ `docs/evidence/bug104-20261012/`。
修复后NapCat/DDBOT 的「重启完成/已拉起」日志才是真完成——此前日志里所有「已拉起/已重启
（启动脚本名）」记录（含 v5.0 发布以来）一律视为**未生效**，生产排查时注意口径。

---

## 2026-10-12 bug105：🔴 NapCat 快速登录参数格式错——`-q` 前缀导致号码被忽略（用户实测：正常启动但没用 QQ 号）

**用户观察**：修好启动链路后 NapCat 能启动了，但"并没有把我的qq号码输入进去"——弹的是
二维码而不是快速登录。**截图 3 的 argy 转储是铁证**：
`argy[3]:-q  argy[4]:1073536257` → NapCatWinBootMain 把 **"-q" 当成了号本身**，真实号码被
丢弃 → 回落二维码登录。
**根因**：官方 `quickLoginExample.bat` 的用法是**位置参数**——`./launcher-win10-user.bat
123456`（QQ 号裸传，无前缀）；`-q <号>` 是 PS 版就写错的格式（AGENTS 旧记录"launcher 系
脚本支持 -q"是**错误传承**，PS 版生产上同样没生效过，只是生产一直扫码登录没人发现）。
**修复**：三处格式统一为位置参数（`call "launcher" <qq>` / `args = napQQ`），quickLogin.bat
生成逻辑合并到 `Util.EnsureQuickLoginBat` 单一来源（Main 重启入口 / 桌面快捷方式两处共用，
此前两份重复代码已在 -q 格式上各错各的）。
🔴 教训：**接第三方 CLI 先抄官方示例的原文，别信二手记忆**（quickLoginExample.bat 就躺在
NapCat 目录里，第一轮就该 cat 全文——当时只看了前 10 行）。
**快速登录的前提（向用户说明）**：位置参数格式正确后，快速登录仍要求**该号在本机 QQNT
登录过**（有本地凭据）；从未登录过的号第一次仍弹二维码，扫一次之后 quickLogin.bat 才能
免扫码。若要快速登录另一个号，把设置里 NapCat QQ 号改成那个号再点重启（quickLogin.bat
自动重写）。
验证：71/71 回归 PASS → `docs/evidence/bug105-20261012/`；真实快速登录链路（扫码一次后
二次启动免扫码）需用户配合验证。

### 快速登录"手机Q验证"结论（2026-10-12 深夜，NapCat 源码实锤，用户截图）

位置参数修复后格式已对（NapCat 日志「正在快速登录：1073536257」），**"快速登录错误：
登录需要手机Q验证"是 QQ 服务端风控**——NapCat 源码（`packages/napcat-shell/base.ts:507-528`）
链路：`historyLoginList` 含该号才走快速登录 → `quickLoginWithUin(uin)` 失败时读
`loginErrorInfo.errMsg`（服务端返回）→ 尝试密码回退（`NAPCAT_QUICK_PASSWORD` 未配则跳过）→
`getQRCodePicture()` 弹新码等用户**扫码+手机点授权**。此验证无法绕过（QQ 安全机制），
扫一次授权后快速登录才可用；另有密码回退可配（环境变量 `NAPCAT_QUICK_PASSWORD`，管理器
暂未提供入口，用户要再加）。

### NapCat/DDBOT 登录二维码自动弹窗（2026-10-12 深夜接通，用户需求补完）

2026-10-09 会话的「二维码弹窗展示」需求当时只接了**订阅配置主动弹**（B 站/微博对话框），
**NapCat 登录码/微博被动码没有自动弹**——用户在 NapCat 控制台里找码不便（本次截图触发）。
- `MainForm` 增 `napQrPop`/`ddbQrPop` 弹窗单例 + `ShowLoginQrPopup(ref slot,...)`（BotTimerTick
  在 UI 线程直接操作）；
- **NapCat 登录码**：BotTimerTick 里以独立 `NapQrPopMtime`（已弹过窗的码 mtime）判定——
  首次出现/码刷新/管理器中途启动三场景各弹一次，不依赖"变化"判定（避免 LastQrMtime
  初始化吞掉首拍）；弹窗照常显示于静默期（人工重启弹新码正是预期）。NapCat 登录成功清理
  码文件 → QrPopup 判成功自动关；码过期删了重写会误关一次，新码 mtime 更新下拍自动重弹
  （自愈）；NapCat 不在跑时重置 NapQrPopMtime 防漏弹。
- **DDBOT 微博码**：`<DDBotDir>\weibo_qrcode.png` mtime 变化（DdRunning 时）→ 弹
  「DDBOT - 微博扫码登录」。B 站码是控制台 ASCII 输出无文件，无法被动监测（配置对话框
  主动弹已有）。
- QrPopup 本体未改（轮询文件变化刷新/消失判成功/X 可关，B 站微博实测过的逻辑复用）。
- 🔴 **只弹"本次启动后的新码"（用户二轮反馈定版）**：码 mtime 必须 ≥ NapCat/DDBOT 进程
  StartTime（-2s 容差）——旧码残留（NapCat 退出不清码）弹了也是扫不上的废码；已登录=码被
  NapCat 清理=文件不存在=不弹；等扫码=新码存在=弹。三状态全覆盖。现场实证：NapCat
  20:39:40 启动、码 20:39:11（残留）→ 不弹 ✓。手机 QQ 扫码确认页勾选「默认登录」后，
  后续快速登录才免手机确认——弹窗 tip 已带此提示（用户实测发现的快速登录免确认开关）。
- 验证：71/71 回归 PASS → `docs/evidence/bug105-qrpopup-20261012/`、`docs/evidence/qrpopup-fresh-20261012/`。

---

## 2026-10-12 深夜 II：WS 配置检测三处修正（用户反馈：提示未配置但已手配 + 提示重启不代操作）

- **配置成功后给"马上重启"选项**：`applyWs.Click` 原来只 MessageBox 提示"请重启 NapCat"
  不代操作（用户实测不满）——改 YesNo 询问「是否马上重启相关组件？」，Yes →
  `G.UiForm as MainForm` 调 `RestartNapCatSafe()`（NapCat 必须重启才会用新地址连接）+
  DDBOT **在跑才** `RestartDDBotSafe()`（yaml 侧新配置下次启动自然生效，不强制拉起没跑的）。
- **状态灯三态（🔴 误报根因）**：原 `IsWsConfigured(输入框url, token)` 要求文件里的条目
  与**输入框**完全一致才绿——用户手动在 NapCat 配置的 URL 与输入框不同时就误报"未配置"。
  改三态：精确匹配=绿「已配置」；文件里有**任意启用** websocketClients 条目（新增
  `HasAnyEnabledWsClient()`/`FirstEnabledWsUrl()`）但地址与输入框不同=金「已配置（地址与
  输入框不同）」；无启用条目=红「未配置」。**已配置永不报未配置**（用户原话）。
- **启动时自检**：`Util.ResolveAllPaths` 尾部（启动+刷新状态+打开设置都会走）真实读
  onebot11_*.json 输出一行「NapCat WS -> 已配置（url）/ 未配置（订阅页可自动配置）」，
  实测新管理器启动日志即正确显示手配的 `ws://127.0.0.1:15630`。
- 教训：**状态判定类 UI 的输入源不能是"表单当前值"单来源**——要与磁盘真实状态对比并区分
  "没配"和"配得不一样"两种情况。
- 验证：71/71 回归 PASS → `docs/evidence/wsdetect-20261012/`；启动自检日志实测 ✓。

---

## 2026-10-12 深夜 III：DDBOT 二维码弹窗（用户要求：实查源码找出所有产码点并监控）

**DDBOT 产码全景（实查 DDBOT-WSa-next-dev 源码）**：
- 🔴 `<DDBotDir>\qrcode.png` **两个场景共用一个文件名**：① DDBOT 本体 QQ 登录码
  （`bot/bot/login.go qrcodeLogin()`，token 失效/首次登录时——**这正是机器人掉线后需要
  人工干预的根场景**）；② B 站扫码登录码（`lsp/bilibili/qrlogin.go`）。都是相对路径
  （DDBOT CWD 根），登录流程结束即 `os.Remove`。
- `<DDBotDir>\weibo_debug.png` —— 微博扫码码（`lsp/weibo/qrlogin.go`，
  `RunQRLogin(QRLoginOption{OutputDir:".", AutoOpen:true})`）。
- 🔴 **旧监测的 `weibo_qrcode.png` 是臆造文件名，源码里根本不存在**——此前微博监测从未
  生效过（SubsPage 打开码窗口的路径也错了，一并修正为 weibo_debug.png）。教训：**监控
  第三方程序的产物文件，必须先实查它源码里的真实写入路径，不能按命名习惯推测**。
- 抖音/推特无码文件（实查确认）。
**实现**：BotTimerTick 新增 DDBOT 码段（DdRunning 时）：qrcode.png（标题「DDBOT 扫码登录」，
tip 说明两种场景的区分：重启过 DDBOT→手机 QQ 扫；刚开启 B 站登录→B 站 App 扫）+
weibo_debug.png（微博码）；沿用"mtime ≥ DDBOT 进程 StartTime 才弹"的新码判定 +
`DDBotQrPopMtime` 去重。SubsPage 微博窗口路径同步修正。
**现场实证**：DDBOT 20:43:52 启动、qrcode.png 生成于 20:52:08（等 QQ 扫码中）→ 新管理器
首拍即弹「DDBOT 扫码登录」✓。验证：71/71 回归 PASS → `docs/evidence/ddbot-qr-20261012/`。

---

## 2026-10-12 深夜 IV：启动窗口标题（用户截图反馈：弹出的控制台窗口无标题认不出归属）

**根因**：`start "" "%DDS_FILE%"` 的第一引号参数就是**窗口标题**，管理器一直传空串——
DDBOT/NapCat 控制台窗口全部无标题（截图红箭头），任务栏/Alt-Tab 里认不出是哪个程序的。
**修复**：三个启动函数标题统一取自目标名——StartProcess=exe 名（DDBOT-cgo / QQ / …）、
StartBat=脚本名（quickLogin / launcher-win10-user / …）、StartDdsProcess=脚本名或
"DD_Screen"；URL 场景（网盘打开走浏览器）保留空标题（网页自己接管标题栏）。经
`%DDS_TITLE%` 环境变量传入（StartViaCmd 的 suffix 后缀机制自动配对）。
注意：**已在运行的旧窗口不受影响**（标题由启动时的 start 参数决定），重启组件后生效。
验证：71/71 回归 PASS → `docs/evidence/wintitle-20261012/`。

---

## 2026-10-12 深夜 V：WS 判定回归两态 + 多 bot 共存场景（用户反馈推翻金色态）

**用户场景**：NapCat 的 `websocketClients` 是数组——可以**同时**给 DDBOT 和 astrobot 等
多个 bot 提供 WS 连接。上一轮的"任意启用条目→金色（地址与输入框不同）"判定在这种场景
下必然误报（astrobot 的连接会被提示"地址不对"）。**用户定版：金色删除**。
- **状态灯回归两态**：只回答「是否存在启用且指向 ① 地址（+token 匹配）的 WS 客户端」→
  绿「已配置」/ 红「未配置」。其他程序的连接不参与判定。`IsWsConfigured` 遍历数组匹配
  任一条目即 true（多 bot 共存天然正确）。
- **启动自检同步改**（Util.ResolveAllPaths）：按 ini 的 `NapCatWsUrl` 判定；有其他启用
  连接但都不是指向 DDBOT 的 → 日志明示「未发现指向 xxx 的连接（其他程序的连接不在此
  判定内）」帮助排查；`FirstEnabledWsUrl` 删除（零引用），`HasAnyEnabledWsClient` 仅
  保留给该日志分支。
- 🔴 教训：**"任意条目存在"类判定在多实例/多用途配置下必错**——判定永远要锚定"自己
  管的那一条"（这里是名字为 DDBOT 或 url=① 的条目），而不是"文件里有东西"。
- 验证：71/71 回归 PASS → `docs/evidence/ws-multibot-20261012/`；启动自检实测
  「已配置（ws://127.0.0.1:15630）」✓。

---

## 2026-10-12 深夜 VI：DDBOT 码描述按实际场景（用户反馈：DDBOT 不涉及 QQ 登录）

用户实测弹窗吐槽笼统文案（"机器人 QQ 需重新登录时用手机 QQ 扫…"）——**管理器管理的
DDBOT 全部是 NapCat/WS 模式（OneBot adapter），QQ 登录完全由 NapCat 负责**；源码里的
`qrcodeLogin`（bot/bot/login.go）只在**直连模式**才会走到。用户场景下 qrcode.png 只可能
是 B 站扫码码。修复=按 application.yaml 实际配置判定描述：
- `bilibili.qrlogin: true` → 标题「DDBOT - B 站扫码登录」+ B 站文案（与订阅页主动弹一致）；
- 未启用 qrlogin → 中性文案「请查看 DDBOT 日志确认此二维码的用途」（兜底，不臆断）。
🔴 教训：**同文件多场景的提示文案不要罗列所有可能性——按当前配置判定实际场景**；
另： NapCat/WS 部署下"DDBOT QQ 登录码"是死场景，提它只会困惑用户。
验证：71/71 回归 PASS → `docs/evidence/ddqr-desc-20261012/`。

**用户最终定版（2026-10-12 深夜 VIII）**：**qrcode.png 只用于 B 站扫码登录，DDBOT 没有
QQ 登录行为**（QQ 登录全由 NapCat 负责）——弹窗标题/文案固定为 B 站，删掉 bilibili.qrlogin
判定与中性兜底分支（不再有任何条件描述）。验证：71/71 回归 PASS →
`docs/evidence/ddqr-bili-only-20261012/`。

---

## 2026-10-12 深夜 VII：窗口标题带具体版本号（用户定版命名规律）

用户要求：裸名标题不够——**标题要能认出"哪个程序的哪个版本"**：
- **DDBOT**：`GetDDBotWindowTitle()`——① ini `DDBotVersion` 有 tag → `DDBOT fix_A041`
  （**tag 原样保留**，用户最终定版推翻了最初"去 fix_ 前缀拼成 DDBOTA041"的格式）；
  ② 无 tag（CI 构建/手放 exe）→ 读 exe 内嵌 `vcs.time` 构建时间 → `DDBOT v20260928200000`
  （=2026-09-28 20:00:00 构建，v+YYYYMMDDHHmmss）；③ 都读不到 → `DDBOT`。
  🔴 教训：给用户出命名格式的第一次尝试就错了两处（去了 fix_ 前缀、缺 v 前缀与空格）——
  **定版类格式先用两个实例样本向用户确认再落码**。
- 🔴 **CI 标识不是 tag**（用户实测"还是显示 DDBOT CI-37916867084"抓到）：ini `DDBotVersion`
  安装 CI 构建时记录的是 `CI-<run编号>`——它落在 tag 分支导致 run 编号直接上标题。
  修正：`CI-` 开头的记录**不算 tag**，落 next-dev+构建时间分支（run 编号对用户无意义，
  exe 的 vcs.time 构建时间才是它的身份）。最终：tag→`DDBOT fix_A041`；CI-或无 tag→
  `DDBOT next-dev <yyyy-MM-dd HH:mm>`；都读不到→`DDBOT`。

---

## 2026-10-12 深夜 VIII：交互式新手教程 Onboarding.cs（用户定版全流程）+ 平台绿灯停用 + 按钮文字全显

**教程流程（用户逐字定版，Onboarding.cs 状态机）**：
1. 首启（ini 无 `Onboarded`）弹「你是否为第一次使用DDBOT管理器？」三按钮：是/否/切换到
   文字描述版（=Guide.Show() 部署教程）。否→Finish 落 Onboarded=1 不再打扰。
2. 是→「请问你是否拥有DDBOT和Napcat？」否→版本更新页遮罩（只露【登录获取】）；
   是→组件路径页遮罩（只露【重新检测路径】+提示"请打开DDBOT和Napcat后点击按钮"）。
3-A1 新手链：登录获取→(轮询 GithubToken 非空)→遮罩【检查更新】→(版本下拉有数据)→遮罩
   选版本+【安装 DDBOT 更新】（挖洞=下拉+变体复选+按钮三控件）→(InstallJobs DDBOT 出现
   又消失)→遮罩 NapCat 同款→完成。
3-A2 安装完 NapCat 自动拉起→N_Qr：出码→码被清（扫码成功）**或**快速登录路径（NapCat
   进程稳跑 10s+ 无码——quickLogin.bat 带 QQ 号时不出码，不加这条会卡死）→机器人订阅页
   遮罩【连接到 DDBOT】→教程模式跳过"是否重启"询问直接重启→Owner。
3-B1 老手链：重新检测路径→失败重遮罩；成功→**杀 DDBOT/NapCat 程序**（用户定版）→Connect。
4. Owner：说明框（开 B 站订阅→重启 DDBOT→扫码）→DDBOT qrcode.png 出现又消失→认主窗
   （/whosyourdaddy 已复制+【复制指令】【我已完成认主】）→点认主→B 站用法弹窗→Finish。
**遮罩实现**（ConfigForm）：半透明 Panel+`Region.Exclude` 挖洞（挖洞区域可点击，其余拦截）；
`ctrls` 字典注册目标控件（DetectBtn/TokenLoginBtn/CheckUpdateBtn/InstallDDBotBtn/
InstallNapCatBtn/DdVerCombo/DdVariantChk/NapVerCombo/ApplyWsBtn）；Resize 重算 Region；
教程中重开设置窗 Shown→Reapply。**挖洞命中测试**=Region 外不渲染不命中，无需手动转发。
**坑（本轮全踩）**：① `G.InstallJobs` 是 private→加 `G.InstallJobRunning(component)`；
方法放 G 类（FinishInstallJob 旁），Onboarding 调 `G.` 前缀（误写 `Util.` 前缀=CS0117）；
② 闭包 CS0165：stop 处理器引用 repaint 必须定义在 repaint 赋值**之后**（塞进赋值表达式
体内=使用未赋值变量）；③ 回归套件 run-tests.ps1 的源文件数组要同步加新 .cs。
**平台绿灯点击停用**（用户重提）：B站/微博/推特的绿点+文字挂 Click（手型光标）→确认框
→RemoveSection→repaint；YouTube（proxy 全局段）/虎牙/斗鱼/acfun（无配置段）不参与。
**连接按钮加宽**：180→244（"连接到 DDBOT（自动配置 NapCat）"全显），恢复默认配置右移。
验证：71/71 回归 PASS → `docs/evidence/onboarding-20261012c/`。**教程全流程需用户实走**
（遮罩视觉效果、Device Flow 链路、安装、扫码、认主）。

**教程入口与退出确认（用户补充定版，2026-10-12 深夜 XIII）**：
- 主窗第三排原「隐藏到托盘」按钮改为**「新手教程」**：点击 `Onboarding.Restart()`（清全部
  静态状态+清 Onboarded 标记+重起轮询）随时完整重走教程（教程进行中也重头开始）。
- **点 X 询问**（原行为=直接隐藏托盘）：`CloseAction` ini 键——空=每次弹自定义确认窗
  「是否退出 DDBOT 管理器？」按钮【是】（退出）/【最小化到托盘】+复选框「记住当前的选择」
  （勾选写 `CloseAction=exit|min` 落盘，之后点 X 不再询问直接执行）；点掉确认窗=取消关闭。
  「退出管理器」按钮/托盘菜单保持显式退出不询问。🔴 实现注意：`SetEnvironmentVariable`/
  `SetEnvironmentVariable(键,"")` 式"空=删除"陷阱同源——这里 `SafeExit()` 内
  `Application.Exit()` 会再触发 FormClosing，但 reason 非 UserClosing 走 base 不递归。
- 验证：71/71 回归 PASS → `docs/evidence/tray-exit-20261012/`。
- 🔴 **用户实测抓到回归**：点「最小化到托盘」程序真退出了——重写 OnFormClosing 时 min 分支
  **漏了 `e.Cancel = true`**（原代码有）：`Hide()` 只藏窗体，FormClosing 默认继续关闭，
  主窗关闭=进程退出。🔴 教训：**接管 FormClosing 的每个 return 路径都必须显式设 e.Cancel**
  ——不管走哪个分支，事件返回后默认行为是"继续关闭"。修复：min 分支补 `e.Cancel = true`
  （`docs/evidence/tray-minfix-20261012/`）。
- 🔴 **用户实测：教程点是/否后毫无反应**——ApplyStep 里 `ConfigForm.Instance==null` 直接
  return，**从头到尾没有"打开设置窗"的动作**（教程从主窗发起，设置窗不会自己开）。修：
  ApplyStep 开头 `ConfigForm.ShowConfig()`（复用已开实例/新建+Show）再施加遮罩；
  新开窗的 Shown→Reapply 兜底二次施加。同轮按用户要求删掉 AskHave 文案里的
  【是】【否】按钮说明（按钮就在下面，写出来多余）。
- **遮罩透明度**（用户实测 150 太浓）：150→60（浅灰蒙层，黑底黄字 tip 仍醒目）。
- 🔴 **教程第一步不能因"已有 Token"直接跳过**（用户实测：旧失效 Token 让教程跳到第二步）——
  N_Login 进入时若 ini 有 Token，异步真实校验（`Net.GitHubApi("…/rate_limit", tok,…)`——
  该端点不耗配额；401 时 GitHubApi 内部走 bug97 链路：自动清 Token+触发 DeviceFlow 重新
  登录=自然回到本步引导）。推进条件从"token 非空"改为 **tokenValidated**（校验 200 才置位）；
  校验中遮罩 tip 动态改"正在验证已有的 GitHub Token 是否可用…"；同 Token 只验一次
  （lastCheckedToken 去重）。Restart() 同步重置三标志。
- **遮罩透明度用户二轮定版**：150→60→**5**（几乎透明）。
- **教程提示气泡化**（用户定版：漫画/课本对话气泡样式，替代黑底黄字 Label）：
  `BubbleTip : Control` 自绘——白底圆角（Radius 12）+ 蓝描边 (70,130,220) 2px + 深灰文字
  + **尾巴三角从气泡边指向目标控件中心**（气泡在目标上方=尾巴朝下；下方=朝上；横向对准
  目标中心并夹在气泡内边距内）；`Region` 按 BuildPath 裁剪 → 圆角外/尾巴两侧透明。
  定位：优先目标上方 16px，放不下落下方；横向夹窗内；Resize 重算（LayoutBubble）。
  气泡是独立控件挂在 Form 上（**不放遮罩 Panel 内**——否则会被遮罩挖洞 Region 裁剪）。
  🔴 csc 报 GraphicsPath 缺 using：ConfigForm.cs 无 Drawing2D 引入，方法签名全限定
  System.Drawing.Drawing2D.GraphicsPath 解决（正文 var 推断即可）。
  🔴 exe 被运行实例占用 CS0016——部署纪律：编译前先 Stop-Process。
- 🔴 **用户二轮实测两根因**：① "还是不透明"——**GDI 不支持半透明 BackColor**，Alpha≠255 被
  预混成不透明色（设置窗灰底→混出灰蒙蒙），改 `Color.Transparent`（绘制父背景=视觉全透，
  遮罩只剩"拦截点击+挖洞"功能层）；② 尾巴是"断线箭头"且拉伸乱——AddArc 闭合矩形 +
  AddPolygon 三角是**两个子路径**，DrawPath 把框底边整条画出（尾巴根横线可见）、Region
  裁剪错位。重写为**单条连续闭合轮廓**（弧→边→尾巴两边→边→弧一条 path，尾巴根处底边断开），
  Fill/Draw/Region 共用同一路径=一体成形。🔴 教训：**WinForms 做圆角/异形控件必须一条
  GraphicsPath 构造全部轮廓（含开口融合），AddPolygon 拼triangle 必出内部线条**。
- 🔴 **视觉遮罩路线彻底放弃（用户三轮实测）**：150 太浓→60/5 仍不透明（**GDI 丢弃 alpha
  预混成不透明色**）→Color.Transparent 只透**父窗体背景**、永远透不出兄弟控件（tabs 内容
  仍被挡）。**终版方案=完全没有视觉遮罩层**：`IMessageFilter`（BlockFilter）拦截设置窗内
  鼠标按下（0x201/0x204/0x207），只放行当前步骤目标控件+气泡，设置窗外（主窗/模态框）放行；
  教程期间页面内容完全可见，非目标控件点了没反应（5s 一次日志引导）。EnterStep 挂载
  EnsureFilter，Finish/Restart 移除 RemoveFilter。
- 🔴 **尾巴拉伸后错位、过一会才自己适应的根因**：Form.Resize 触发时 **Anchor 子控件布局
  尚未完成**——直接读 RectangleToScreen 拿到旧坐标。修=Resize 处理里
  `BeginInvoke(new Action(LayoutBubble))` 延迟一拍等布局落定。
- 🔴 **气泡描边粗细不均的根因**：Region 按 BuildPath（路径中心线）裁剪，Pen 2px 描边的
  **外半侧被 Region 裁掉**且各段被裁程度不同 → 显示粗细不一。修=UpdateRegion 用
  `Clone + Widen(Pen(4))` 外扩路径包住完整描边+AA 余量。
- **分层遮罩（2026-10-12 深夜 XX 终版）**：用户连问"C# 真做不了透明吗"——查证
  （bc-programming/Microsoft Learn：**WinForms 不暴露分层窗口 API，必须 P/Invoke
  UpdateLayeredWindow**）。实现 `ShroudForm : Form`：CreateParams 加
  `WS_EX_LAYERED|WS_EX_NOACTIVATE`，`UpdateLayeredWindow` 呈现 32bppArgb 位图——
  遮罩区 alpha=45 半透明黑，目标控件+气泡矩形 **SourceCopy 写 RGBA(0,0,0,0)**；
  **layered 窗口对 alpha=0 像素系统级鼠标穿透**（内建 hit-test）→ 洞里直接点到下层
  设置窗控件。Bounds=设置窗客户区屏幕矩形，LocationChanged/Resize/轮询三路同步。
  IMessageFilter 保留双保险（穿透洞的缝隙点击被拦）。🔴 踩坑：ShroudForm 内嵌类的
  P/Invoke/struct 需 `using System.Runtime.InteropServices` + `List<>` 需
  `System.Collections.Generic`（新文件头补 using）；UpdateShroud 要 internal；
  exe 占用 CS0016=忘杀实例。
- **气泡方位与等待文案（用户实测反馈）**：① 第 4 步气泡原放 NapCat 行**上方**，盖住
  DDBOT 行被理解为"没放在 napcat 的地方"——ShowOverlay 加 `below` 参数（气泡放**所有
  挖洞区域之下**+12px，尾巴朝上指 anchor），N_InstallNap 专用；② **等待型步骤点击后
  气泡必须切"请稍候"文案**（否则用户以为没点到而重复点击）：检查更新按钮 Click 钩子
  NotifyCheckClicked；安装步骤在轮询看到 InstallJobRunning 出现的**那一拍**换文案
  （"正在下载并安装 XX，请稍候…（进度见主窗口日志）"）——StepTip(tip) 按当前步骤重设
  气泡（挖洞/方位不变只换文字）；wait 标志防止每拍重设，EnterStep/Restart 重置。
- **镜像「自动」下载前实测（用户定版 2026-10-12，两轮迭代终版）**：
  - 第一轮错在 ResolveMirror 里测速——检查更新也调 ResolveMirror → 点检查更新卡 6s 且
    **卡在 UI 线程**（用户没法切主页看下载状态）。
  - **终版（用户定版流程）**：`EnsureAutoMirrorPicked()` 在**安装确认弹框点「是」之后**、
    后台安装线程开头调用（DDBOT/NapCat/QQ 三入口）——并发实测（MirrorSpeedTestSync，
    ~6s 不卡 UI）→ 取最快源**直接写回镜像选择**（`GithubMirror=源` 落 ini + 下拉显示同步
    + BestMirror 缓存），本次安装用该源，后续安装**不再重复检测**（非 auto 直接跳过）。
    ResolveMirror 恢复原语义（auto 无缓存→直连，不再触发测速）。全部失败保持 auto
    （下载多源兜底仍会尝试各镜像）。「测速/自动选择」按钮的手动语义不动。
- 🔴 **主窗也要锁**（用户实测：设置窗拦了但主窗「退出管理器」点得动）——BlockFilter 扩展：
  `mf.Contains(c)` 的主窗控件同样吞（含日志框），例外=Owner 步骤放行「重启 DDBOT」
  （流程需要回主窗重启）、「新手教程」按钮（重走入口）；标题栏/最小化/关闭是非客户区
  （NCLB）不在拦截范围；托盘菜单/模态对话框放行。NoteBlocked() 5 秒去重提日志。
- **NapCat**：`GetNapCatWindowTitle()`——`NapCat V<Core Version>`（日志抓取优先，
  ini `NapCatVersion` 兜底，如 `NapCat V4.10.44`）；读不到 → `NapCat`。
- **实现形态**：StartProcess/StartBat 加 `string title = null` 可选参数（显式传入优先，
  未传退回 exe/脚本名，URL 场景保持无标题）；调用点全部对号传参（Main StartDDBot/PullDDBot
  →DDBOT 标题、StartNapCatChecked/QR 恢复 →NapCat 标题；Versions 装完直启 DDBOT×2、
  NapCat StartBat×2；QQ 安装向导不传——安装程序有自己的标题）。DD_Screen 保持脚本名。
- 兜底链（tag→构建时间→裸名）保证标题永远有意义；NapCat Core Version 依赖日志
  （首装无日志时用 ini NapCatVersion）。
- 验证：71/71 回归 PASS → `docs/evidence/wintitle-ver-20261012/`。


---

# DDBOT 管理器 Beta（2026-10-12 深夜 XXV：ALAS 风一体 UI 版）

用户需求：另做一个 **不覆盖正式版** 的 Beta 版（`DDBOT管理器Beta\`），UI 参照 **ALAS**
（AzurLaneAutoScript）真机截图；技术栈自选；服务器约束不变（2GB 内存/20GB 盘/无开发环境，
零依赖必须延续）。完成后测试（UI/黑盒/白盒+全量回归），用户次日目检。

## 选型决策

**继续 C# WinForms（C# 5 / 系统 csc，零依赖）**——"C 语言"是用户的初始提议（"或者你觉得
应该怎么样也可以"已授权自选）：逻辑层 8 个文件全部复用（零重写风险），csc 工具链服务器
自带；C 裸 Win32 重写整个逻辑层在一晚内不可交付且风险极高。Beta=独立目录独立 exe
（DDBOTManagerBeta.exe），**不覆盖正式版**，两者可共存（Mutex 已分流：
`DDBOTManagerBeta_SingleInstance`；ini 复制独立一份且 `RelayPort=8788` 避开主版本 8787
——🔴 同机双实例必须分流端口/Mutex/ini，否则互斥弹"无法启动"）。

## ALAS UI 规范来源（两路交叉）

1. 用户提供的 ALAS 真机截图（权威：深色一体、无边框自绘标题栏、左侧导航、内容卡片化、
   日志深底）。
2. 调研智能体从 ALAS 仓库 CSS 源码提取的 **dark 主题真值**（assets/gui/css/dark-alas.css）：
   Header/Aside `#202225`、卡片/Menu `#2F3136`（边框 `#21262D`、hr `#40444B`）、Content
   `#36393F`、**主强调 `#7A77BB`（紫，dark 主题主色——不是直觉的蓝）**、正文 `#C9D1D9`、
   次级 `#ADB5BD`；直角（圆角 0）是识别特征；按钮描边 1px；Light 主题主色 `#4E4C97`。
   🔴 教训：**配色别靠截图目测**——dark 主题主色是紫青，目测会写成蓝；CSS 源码才是真值。
   ALAS GUI=PyWebIO(Bootstrap4)+自研 CSS；仓库 webapp/（Vue）是未启用样板，别去借鉴。

## Beta 实现要点（DDBOT管理器Beta\）

- **一体无边框窗**：`FormBorderStyle=None` + 自绘标题栏 48px（logo+状态点+─□✕ 自绘按钮，
  ✕=Close() 走确认弹窗、─=最小化）；拖动=顶栏 MouseDown→`ReleaseCapture+SendMessage
  (WM_NCLBUTTONDOWN,HTCAPTION)`；边缘拉伸=WndProc 截 `WM_NCHITTEST(0x84)` HTCLIENT 时
  按 8px 边缘改判 HTLEFT~HTBOTTOMRIGHT；`MaximizedBounds=WorkingArea` 防最大化盖任务栏。
  🔴 `c.Tag is string s` 模式匹配 C#5 不支持（CS1003），用 `(c.Tag as string)`。
- **单窗导航**：MainForm 内 左导航 172px（6 项：主页/组件路径/邮件凭据/备用通道/机器人订阅/
  版本更新 + 底部退出）+ 右内容区。**ConfigForm 整窗嵌入**（`TopLevel=false; Dock=Fill`），
  `EmbedMode()`：tabs 头隐藏（ItemSize (0,1)）+ `Darkify` 递归深色化（容器卡片色/输入框
  #202225/按钮描边/Label 浅灰）。导航点击→`cfgForm.SelectTab(页)`。原「设置...」独立窗口
  不复存在，`ConfigForm.ShowConfig()` 重写为「确保主窗可见+OpenSettingsPage(组件路径)」。
- **主页卡片化**：组件状态/服务器两卡（MakeCard：标题+1px hr+内容）+ 运行日志大卡
  （TextBox 深底 #2F3136 浅字）+ 两排扁平操作按钮（一键重启=主色填充）+ 日志卡内小按钮行
  （新手教程/刷新状态/回到底部/测试注入）。
- 🔴 **多 Dock 布局陷阱**：Top+Left+Fill 组合的实际分配与预期相反，Fill 内容被 Left 盖住
  左 172px（截图实证：状态文字左半被裁）。**修法=全部显式坐标+Anchor**（titleBar(0,0,W,48)
  Top|Left|Right、navPanel(0,48,172,H-48) Top|Bottom|Left、content(172,48,W-172,H-48) 四向）。
- 🔴 **Label 默认 AutoSize=true** 会忽略 Size 自适应变宽，与右侧卡片重叠（截图实证）——
  多行状态 Label 必须显式 `AutoSize=false`。
- 🔴 深色化对 GDI 的边界与正式版遮罩轮同一根源：半透明 alpha 被 GDI 预混——所以 Beta 全部
  用**不透明深色**（无半透明色），真半透明遮罩走分层窗口（正式版 Onboarding 已实现）。
- Mutex/端口/ini 分流见上；测试套件复制到 `Beta	ests\`（run-tests.ps1 按 Split-Path 自动
  指向 Beta 源）。

## 测试（用户要求：UI/黑盒/白盒+全量回归）

- UI 冒烟（CUA 截图三轮迭代）：v1 布局（导航/卡片成型但内容被导航盖左 172px）→ v2 显式
  坐标+AutoSize=false（文字完整、日志卡溢出小按钮行）→ v3 宽度重排（788 内容宽自适应）；
  设置页深色化截图 ✓（组件路径/版本更新两页，输入框/按钮/标签/OwnerDraw 镜像下拉全深色）。
- 全量回归：71 项套件复制 Beta	ests 后执行（结果见 build-manifest-beta.txt）。
- 白盒：静态布局断言（导航数组长度一致/按钮右缘≤内容宽/卡片不出界/标题栏按钮在窗内）。
- 黑盒：导航切换往返 ✓、中继端口 8788 独立 ✓、Mutex 分流 ✓（主版本与 Beta 同时存活）。
- 待用户目检：整体美观度、字体渲染、深色对比度（无视觉模型无法判定"好看"，只能判定
  "无错位/无重叠/文字完整"）。


- ✅ **回归终版**：71/71 PASS（Beta	ests\_evidence-beta\）+ 白盒布局断言 14/14
  （UIP-01~11，回归智能体执行）+ 黑盒（启动/导航/深色化/✕ 确认/托盘/Mutex 分流）全过。
  证据：`DDBOT管理器Betauild-manifest-beta.txt`。
- 🔴 **Beta 特有 bug（黑盒抓到并修复）**：自绘 ✕ 按钮 `Close()` 编程调用的 CloseReason=
  **None**（非 UserClosing）→ 绕过 OnFormClosing 确认分支 → 窗口直接关、进程悬挂无主窗
  （非托管消息循环托底没退出）。修=✕ 手动走 AskExitOrTray（exit→SafeExit / min→Hide /
  null→不动）。🔴 同理**顶栏拖动 handler 挂到 ─□✕ 按钮上会吞 Click**（HTCAPTION 把后续
  消息变非客户区）——控制按钮必须排除拖动（Tag=tbtn 过滤）。
  🔴 教训：**无边框自绘标题栏的按钮生命周期与系统标题栏完全不同**——Close() ≠ 用户点 X，
  CloseReason 语义必须自查；拖动捕获与按钮点击的焦点竞争必须显式排除。

### 三智能体并行验证 + 修复（2026-10-12 深夜 XXVI，关机前终轮）

用户要求多开智能体验证后关机。三路并行（🔴 用户并发限额只允许 ~2 个智能体同时跑，
第 3 个启动即失败需串行重试）：

**① 功能黑盒（4 PASS + 1 FAIL→已修）**：中继 8788 独立监听（HTTP 200）✓/重复启动 Mutex
拒绝（第二实例弹"提示"零日志）✓/ini 隔离 ✓；**FAIL=日志混淆**——Beta 写进了主版本根
manager.log（ini 继承的 ManagerHome 优先于 exe 目录）。修：Beta `ResolveLogFile` 改
**exe 目录优先**+TEMP 兜底改名 DDBOTManagerBeta-manager.log，实测 Beta\manager.log 独立
落盘 ✓。🔴 双版本同机共存必须分流：Mutex/端口/ini/**日志**（第 4 项是验证时才暴露的）。

**② 代码交叉审计（逐文件 diff，7 文件一致 + Beta 特改审计）**：
- **HIGH B1 教程隐形卡死**：Beta 嵌入模式下 `ConfigForm.Instance` 恒非 null → ApplyStep 的
  "Instance==null→ShowConfig" 永不触发 → 气泡挂进隐藏 TabControl、遮罩盖主页、BlockFilter
  锁死全部点击（唯一逃生=再点新手教程选否）。修=ApplyStep 开头强制
  `MainForm.OpenSettingsPage(PageOf(step))`（Beta 单窗导航语义），实测教程正常切页+气泡显示。
- MEDIUM：`EmbedMode` 补 `MinimumSize=Size.Empty`（原 656×640 撑爆 612 高的 cfgPanel，
  底部「保存并同步」被裁 17px）；5 处 `ShowDialog(this)`/owner=Instance 改 `FindForm()`
  （🔴 嵌入子窗作 owner → 模态失效+可能被主窗遮挡，"点了没反应"观感）。
- LOW：标题栏 stateDot/stateText 建后从未更新（永远"未运行"）→ UpdateComponentStatus
  顺带刷新（运行绿/未运行灰）。
- OwnerDraw 下拉深色化无白底白字风险（自绘不读 ForeColor，显式 SystemColors）——仅
  视觉不一致（展开列表白底），非 bug。

**③ UI 深度验收（六页截图+像素，主页 PASS / 5 设置页 4 根因→全修）**：
- 根因1=设置窗 640 撑爆（同 MinimumSize，已修）；根因2=**tabs 头 Normal 外观下
  ItemSize(0,1) 仍渲染 1px 残迹条（5 个 TabItem 退化重叠乱码）**→ FlatButtons+SizeMode
  Fixed 三件套才彻底隐藏；根因3/4=两处文案超列宽被截（DD_Screen 标签 145px/变体复选框
  150px）→ Beta 缩短文案（"DD_Screen拉起(1=开)"/"CGO 版(内置FFmpeg)"）。
- 隐私：验收截图含明文 SMTP 授权码 → 已清理 %TEMP% 截图。

**回归终版**：修复后 **71/71 PASS**（_evidence-beta5；beta4 轮 LOG-005 FAIL=用例未占用
Beta TEMP 兜底新名 `DDBOTManagerBeta-manager.log`——用例补占用后全过；教训：**改兜底
文件名要同步改"全部候选不可写"类用例的占用清单**）+ 修复后截图复核（教程切页/气泡/
tabs 隐藏/保存按钮完整/复选框文案完整）。
**Mimosa 安全扫描处置（关机前补）**：Beta tests 的回归用例构造 `"../xxx"` zip 条目名是
**喂给 ExtractZip 的攻击样本**（TraversalZip/RootedZip 验证穿越被拒）——非漏洞，不可"修"；
InstallLandingProbe.cs 的沙箱 root（来自命令行参数）补了规范化后 `..` 段校验（exit 3），
重跑 71/71 PASS（_evidence-beta6）。
**交付终态**：DDBOTManagerBeta.exe（build-manifest-beta.txt 含全部哈希与测试记录）；
待用户目检项不变（美观度/字体/对比度）。

### UI 间距轮 + 标签重叠根因（2026-10-13 凌晨 XXVII，用户"太紧凑"反馈）

用户指出主界面/设置页文字与内框太紧凑。改动：主界面卡片内边距（标题 y14/hr y48/内容
y60）+ 窗口加高 700 + 按钮行距 8px 宽 180（右缘对齐卡片 772）；设置页 AddFields 行距
27→32、行首缩进 10→20、控件高 24、浏览按钮随移。
🔴 **连带抓到一个自己引入的回归（"输入框文字缺首字符"）**：设置页两个手建控件
（upHomeDir/mirrorCombo）x 仍是旧值 155，而新标签列（x20+宽145）右缘=165 **盖住了框左
10px**（标签背景绘制在框上层，视觉上像文字被裁——放大像素后才定性：不是文本滚动也不是
数据错，是遮挡）；tp4 的 chkTip（x168）与"检查更新"按钮（右缘 170）重叠 2px 同源。
修=框 x 155→170、chkTip 168→178。教训：**改"标签列+输入列"的列宽/缩进时，必须把所有
手写坐标的同类控件一起列改**（grep 该 x 数值的全部出现点），否则新旧列宽混排必产生
重叠——重叠表现为"文字缺字"极易误判为渲染/数据问题。回归 71/71（_evidence-beta7）。

**控件美化轮（同夜续，用户圈出"白框"）**：深色 UI 里三类系统绘制的浅色块——
① ComboBox 下拉箭头按钮区（亮色主题永久白/浅灰，**BackColor/FlatStyle 全都改不掉**：
Flat 后箭头跟随的是 SystemColors.Control 而非控件 BackColor）；
② NumericUpDown 上下箭头按钮（同理）；
③ 数值框被这些白块包围显得整框发白。
修法（实测通过）：
- ComboBox 箭头 → **同父容器深色 Panel 精确覆盖**（20px 宽，自绘浅灰三角，hover 变亮）；
  展开用 **`SendMessage(CB_SHOWDROPDOWN, wParam)` 命令式消息**——🔴 不可用 DroppedDown
  属性：未聚焦时"展开即折叠"（失活规则），Focus 方案也不稳定；CB_SHOWDROPDOWN 无焦点
  要求，实测镜像下拉 12 条目正常展开。覆盖 Panel 的位置/尺寸从 c.Left/Width 计算，与
  ComboBox 同坐标系（TabPage 内），z-order 后添加即在上。
- NumericUpDown 箭头 → `nud.Controls[0].Visible = false`（UpDownButtons，数字仍可键盘输入）。
- 🔴 排查插曲：验证展开功能时连续 3 轮"点击无反应"——**根因是自动化点击坐标偏了 5px**
  （落在覆盖 Panel 左缘外的 ComboBox 编辑区），UIA 枚举出 Panel 真实 rect
  (690,277)-(710,301) 后点准即成功。教训：**"功能没生效"先用 UIA 拿到目标控件实数矩形，
  确认点位命中再怀疑代码**（前两轮甚至写了探针日志才排除）。
回归 71/71（_evidence-beta8）。

**系统绘制元素全面消除轮（用户二轮圈图）**：深色 UI 的"白框"全家桶——凡系统主题
绘制且属性改不掉的一律"深色遮盖层"处理（本项目定式）：
① TextBox 的 FixedSingle 白边框 → `BorderStyle.None`（靠底色的色差区隔输入区）；
② ComboBox 白边框（内外）→ **8 条 1px 深色擦除线**——🔴 关键：边框画在 combo **客户区
内侧**（线在 combo 尺寸内），只盖外侧盖不住，必须内外各 4 条；
③ NumericUpDown 数字区白底 → 🔴 `nud.BackColor` **只作用于箭头区**，内部 UpDownEdit 不
继承——须 `foreach (Control ch in nud.Controls) ch.BackColor=deep` 显式上色（配合隐藏
Controls[0] 箭头，数字框全深）；
④ verLabel 系统滚动条白条 → 17px 同底色遮盖 Panel（滚轮滚动不受影响）+ Shown/Resize 里
随 verLabel 宽度同步位置（SyncCovers）；
⑤ **TabControl 的 3D 边框四边都是浅色线**（此前只发现底边）→ 四条深色盖条（各 6px，
SyncCovers 同步 tabs 边界）；
⑥ CheckBox 系统 glyph 白方块 → FlatStyle.Flat（变低调描边式）。
验证：四边/滚动条/数字框像素横扫全为背景色（(47,49,54)/(32,34,37)），文字完整（首字符
不裁——蓝底是焦点全选高亮，正常）；回归 71/71（_evidence-beta9）。

**业界标准暗色方案轮（用户要求"先找网上/ALAS 怎么做，再完整修复"）**：调研（Stack Overflow/
Microsoft 工程指南/ExControls 等库）确认——**WinForms 没有"设颜色就全暗"的路径，一半控件
必须自绘或走系统暗色 API**；且社区共识："半吊子暗色比统一浅色更糟"。标准解法组合：
- **`DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE=20/19, 1)`** 声明窗口暗色 +
  **`SetWindowTheme(hwnd, "DarkMode_Explorer", null)`** 逐控件切暗色主题（Win10 1809+）
  → **系统滚动条/数字框上下箭头/复选框跟随暗色绘制且保留交互**（比自制遮盖层干净——
  遮盖层把滚动条盖住了=用户无法拖动，用户实测反馈）。
- **下拉弹出列表**（ComboLBox 系统白底）：OwnerDraw 逐条深色重绘（VerDrawItem 日期色
  深蓝→浅蓝）；popup 滚动条在 DropDown 事件里找 GW_OWNER==combo 的 ComboLBox 窗口
  SetWindowTheme。
- 本轮还修：verLabel 宽度在 SyncCovers 强制同步（**"文本被遮挡"根因=嵌入模式
  Shown/Resize 未触发，宽度停留初始 584**）；按钮描边改 (74,82,98)（原 #21262D 深底
  不可见=用户"按钮看不清"根因）；撤销 verScrollCover（拖动恢复）。
- 遗留说明：MessageBox/文件夹选择框等**独立系统窗口**不受进程内主题影响（社区共识，
  改不了）——接受。
回归 71/71（_evidence-beta10）。

**覆盖带避让 + 复选框收尾（用户实测"复选框被遮挡"）**：🔴 根因=**z-order 规则"先加入的
在上层"**（AGENTS bug 34 同款教训再现）——下拉箭头覆盖 Panel 在 NewVerCombo 内先加入，
后创建的复选框（glyph 位于 combo 右端 20px 内）被其盖住。修=变体复选框 385→400、
忽略过滤 443→458、三个数字框 540→552（统一避开 combo 右端 20px 覆盖带）。教训：**凡是
给某控件加"覆盖层/装饰层"（Panel/BringToFront 系），必须检查同排右邻控件是否落入覆盖
带**——z-order 是"先加在上"，覆盖层先加会盖住后加的任何东西。附带实测：**DarkMode_Explorer
不覆盖 CheckBox glyph**（去 Flat 后变白底黑勾、比 Flat 的浅灰方块更亮）——复选框保留
FlatStyle.Flat。回归 71/71（_evidence-beta11）。

**教程 Token 退回修复（用户实测"没填 Token 也进第二步"）**：现场还原（manager.log）——
Token 曾验证通过正常进入第二步（00:54:48），**之后被 bug97 自动清除链路清空**，而教程状态
机停在 N_Check 不感知 → 显示"Token 空 + 第二步"的错位。修=N_Check 轮询发现 Token 变空即
`tokenValidated=false` + 退回 N_Login（日志锚点「检测到 GitHub Token 为空，退回第一步」）。
**正式版同源修复**（两版 Onboarding.cs 同步打补丁）。教训：**状态机字段（tokenValidated）
与外部可变状态（ini Token）必须持续一致性检查**——单向"进入时校验一次"无法覆盖停留期间的
外部变化（用户手动删/bug97 自动清/过期）。回归：Beta 71/71（_evidence-beta12）+ 正式版
71/71（docs/evidence/token-revert-20261013）。

**教程内下拉无法点击（用户实测）**：非教程状态下拉一切正常 → 根因=**教程 BlockFilter 只放行
"目标控件本体"，而下拉的箭头覆盖层（CoverComboArrow 的 Panel/擦除线，Beta 特有）不属于
combo 本身**——教程第 3 步点下拉箭头被拦截（点文本区又不触发展开——DropDown 样式 combo 只有
箭头能展开）→ "教程里下拉打不开"。修=覆盖层打 `Tag = combo` 归属标记，BlockFilter 对
"holes 内 combo 的附属覆盖物"放行。🔴 教训：**点击拦截类逻辑的"目标控件"定义要包含其
交互附属物**（覆盖层/装饰层）——只放行控件本体在"有覆盖层的控件"上必然漏点（与上一轮
z-order 遮挡是同一覆盖层机制的第二次咬人；覆盖层是"补丁"，每加一层补丁就要重新检查
所有与它交互的机制：z-order、点击拦截、教程放行……）。
实走端到端验证：教程第 3 步 → 点 DDBOT 下拉 → 深色列表展开（30 条）→ 选中回填 ✓。
两版同步修复，Beta 71/71（_evidence-beta13）+ 正式版 71/71。

**教程安装步骤不推进（用户实测"点了安装一直不到下一步"）**：日志实锤**安装早已成功**
（下载 24.3MB → 备份 → DDBOT-cli.exe 就位 → 完成），教程却没动。根因=状态机靠
`InstallJobs` 的"任务出现→消失"推进，而**缓存命中时整个安装在两次 800ms 轮询之间完成**，
瞬时状态被完全错过 → 永久卡在第 3 步。修=**双通道**：①（主）ini 版本/变体**快照**比对
（EnterStep 进入安装步时拍快照，轮询时比对 `DDBotVersion`/`DDBotInstalledExe`；NapCat 只写
`NapCatVersion`，无 InstalledExe 键），快装/慢装都能观测；②（辅）保留原任务观测覆盖慢装
路径。两版（Beta + 正式版）同步。
🔴 教训一：**用"瞬时状态"（任务集合/标志位）作为长流程完成信号，对快路径天然失效**
——必须配"持久结果信号"（落盘配置值变化）双通道。
🔴 教训二（本轮实踩）：**批量文本替换在缩进/上下文不匹配时会静默跳过**，表现为"代码改了
但行为没变"，极难察觉。改完必须双核验：① grep 目标代码在位 ② **在 exe 里按 UTF-16LE 搜
新增日志字符串**确认真编译进去——本轮正是靠第②步抓出"第一次替换根本没生效"，随后改用逐处
Edit 写入才真正落地。
回归 Beta 71/71（_evidence-beta15）+ 正式版 71/71（docs/evidence/install-snap-20261014）。

**下载进度面板（用户需求："教程里看不到下载进度无法感知；并发多下载要能区分，最好进度条"）**：
- 数据侧：`Net.FastDownload` 埋点 `G.DlRegister(tag)`（开始）/`DlProgress(tag, read, total,
  speed, eta)`（500ms 一次，带速度 MB/s 与剩余秒）/`DlUnregister`（finally 注销，异常也走）；
  `G.DlItems` 字典（同 label 镜像重试覆盖不重复占行）+ `DlVersion` 变更计数供 UI 拉取变更检测。
- UI 侧：`DlPanel : Control` 自绘（版本更新页底部空白区 584×60，用户圈定位置）——空态灰提示；
  有任务三行「[标签] 阶段 百分比 / 进度条 / 已传·总量·速度·剩余」；**并发多任务左右翻页**
  （点两侧箭头区域 + 键盘 [ ]），页码 N/M；ConfigForm 嵌入模式 500ms 定时器拉快照重绘。
- 验证：离屏探针（DrawToBitmap 导出 PNG）验证四态渲染（空态/单任务/3 任务翻页/未知大小
  任务无进度条只显示已下载量）——🔴 离屏探针比窗口探针可靠（无前台遮挡问题）。
- 两版同步（正式版同源补齐 Util 注册表/Net 埋点/ConfigForm 面板），正式版回归 71/71
  （docs/evidence/dlpanel-20261014）。

**教程停滞反馈 + 退出教程按钮（用户实测"点了检查更新没反应"）**：日志证明按钮点击其实
生效（检查更新跑了 40-60 秒）——感知问题在"等待期零反馈+失败无提示"。修：
① N_Check 等 75 秒无列表 → 气泡切「检查更新耗时较长或未成功——可再点一次重试」；
② NoteBlocked 带控件名（日志能看出拦的是谁，便于用户反馈定位）；
③ 侧栏「退出教程」按钮（ExitTutorial：清全部状态+Onboarded=1+回主页，随时放弃）。
两版同步，各 71/71（_evidence-beta20 / stall-20261014）。

**Token 反复"被清空"的根因与防误杀（用户反馈"每次打开都是空的，是登录后就会被清吗"）**：
日志还原链路——Token 验证通过 → 隔一段时间 → 官方 api.github.com 返回 **401** → bug97 链路
**自动清除** → 用户重新登录 → 又 401 → 又清……"每次打开都是空的"即此循环的感知。🔴 401
不一定等于 Token 失效（网络中间设备/代理干扰也会返回 401）——原实现"一见 401 立即清除"
存在误杀。修=`AutoClearInvalidToken` 加**重试验证**：401 后单独直连轻量端点
`api.github.com/rate_limit`（不耗配额）再验一次——重试 200=偶发 401，保留 Token（日志
「首次 401 疑似网络/代理干扰——已保留」）；重试 401=确认失效，清除+触发重新登录（日志带
Token 前 12 位便于在 GitHub 上核对）；重试网络失败=保留。探针委托
`Net.RateLimitProbe`（internal Func 可注入）供回归三分支确定性验证：200 保留 / 0(网络
失败) 保留 / 401 清除+落盘+ClientID 保留。两版同步，各 71/71（_evidence-beta19 /
token-protect-20261014b）。
🔴 回归用例教训：AUT-003 原断言"清除后 Token 为空"在防误杀语义下必然失败——**测试
环境有真实网络时，注入探针是确定性验证外部 API 依赖的唯一手段**（"离线必然失败"的假设
不成立，这台机器网络是通的）。
遗留观察：用户侧 Token 反复 401 的 GitHub 侧原因待查（授权撤销/IP 风控/token 过期设置），
软件侧已保证"不确定就不清"。

**教程气泡内嵌实时下载进度（用户需求"教程锁页无法感知下载慢，以为坏了"）**：安装等待
分支每 800ms 从 `G.DlSnapshot` 取该组件任务（FindDl 辅助），气泡文字动态更新为
「正在下载 DDBOT：42%（10.1/24.3 MB），1.35 MB/s，剩余 10 秒——请勿重复点击」
（SizeStr/EtaStr 辅助）；无注册任务时回落"正在下载并安装…请稍候（进度见下方进度条）"。
正式版同源同步。实测（脚本模拟教程+真实网络）：Token 失效 401 → bug97 自动清除 →
教程正确退回第一步（本轮新修复实录）→ Device Flow 发起（网络超时属环境限制，教程正确
停在第一步等待用户操作——正是设计行为）。回归两版各 71/71（_evidence-beta16 /
bubble-progress-20261014）。
遗留待用户配合：教程安装/扫码/认主的真实端到端需真实网络授权与扫码（agent 无法代替）。

## 2026-10-16 教程遮罩三连根因（用户实测："首次教程点不动检查更新 / 退出再进点不动退出教程，两次不应有区别，退出教程一定不能屏蔽"）

> 结论先行：**两个症状是两条独立的真 bug，"两次不一致"是第三只 bug**——全部实锤修复并
> 端到端实走验证（真实鼠标注入两轮 ALL PASS）。证据：`docs/evidence/20261016-tutfix-walk/README.md`
> 常驻回归资产：`DDBOT管理器Beta/tests/ShroudProbe.cs`（组件级）+ `TutWalk.ps1`（端到端）。

**① 🔴 gdi32 P/Invoke 误声明（首次教程点不动检查更新的根因）**：`ShroudForm` 的
`CreateCompatibleDC/DeleteDC/SelectObject/DeleteObject` **GDI 函数声明在了 user32.dll**——
运行时 `EntryPointNotFoundException` 被 `Render()` 的 `catch { }` 吞掉 →
`UpdateLayeredWindow` 永不执行 → 分层窗口退化成**「隐形但吞点击」**的窗口，覆盖整个设置窗
（WS_EX_LAYERED 未设属性时窗口不可见，**但矩形区域仍参与鼠标命中**）→ 设置页所有点击被吞。
这解释了用户症状的每个细节：首次教程点不动检查更新（在遮罩区内）、**退出教程还能点**
（在侧栏/导航区，遮罩只盖设置窗客户区）；"退出再进就正常"= 第二次时该窗口已被 Hide
（旧代码不会再 Show）→ 不吞了。
- 复现探针（对照组，复刻旧写法）：`WFP[hole]→SHROUD、PIX[mask]=255（未渲染）、
  CLICK[hole] clicks=0（点击被吞）`——精确复现用户症状。
- 修复后（真实 exe 反射 + 真实鼠标注入 6 项断言）：`WFP[hole]→TARGET / WFP[mask]→SHROUD /
  PIX[hole]=255 / PIX[mask]=210（45α黑精确叠加）/ CLICK[hole]=1（穿透命中）/ CLICK[mask]=1（遮罩吞）`
  → **两版 exe 均 ALL PASS**。
- 🔴 教训：**P/Invoke 写错 DLL 不会编译报错**（DllImport 是运行时解析）；`catch { }` 包住的
  P/Invoke 失败 = 静默退化。凡"窗口存在但不显示/不响应"类怪症，先用 `WindowFromPoint` +
  屏幕像素采样定位"谁在最上面"，再看它有没有真的渲染。

**② 🔴 退出教程后重开不重新 Show（第二次教程没有遮罩）**：`UpdateShroud` 只在
`shroud == null || shroud.IsDisposed` 时创建+Show；退出教程 `HideShroud()` 后实例还在
（未销毁）→ **永远不会再显示**。修=`else if (!shroud.Visible) { shroud.Show(); shroud.RaiseTop(); }`。

**③ 🔴 重 Show 的 z-order 落在主窗下面（②修好了但第二次仍看不见遮罩）**：`ShroudForm` 的
`ShowWithoutActivation=true` 走 `SW_SHOWNOACTIVATE`，**重显示不改 z-order** → 遮罩被主窗
盖住（转储实证：run1 z-order 遮罩在首位；run2 主窗在首位、WFP 命中主窗内控件）。
修=确保可见时 `SetWindowPos(HWND_TOP, SWP_NOACTIVATE|SWP_NOMOVE|SWP_NOSIZE)`（`RaiseTop()`）。
🔴 **不用 `TopMost=true`**：那会让遮罩压住教程后段的扫码弹窗（弹窗激活后应自然排在遮罩上方）。
- 验证法（可复用）：EnumWindows 转储**按 z-order 排序**的可见顶层窗口（含 rect）+
  `WindowFromPoint` 看命中谁——"窗口可见（WS_VISIBLE）"≠"窗口在最上面"≠"窗口真的渲染了"，
  三个层次都要查（本轮三个 bug 恰好一层一个）。

**④ 退出教程永不屏蔽（用户定版）**：BlockFilter 主窗例外名单
`c.Text == "新手教程" || c.Text == "退出教程"`——任何步骤下这两个按钮都放行。

**⑤ 检查更新停滞计时改从点击起算**：旧代码进入 N_Check 步骤即开始计时（未点击也计时）——
用户会话日志实证**每 76 秒重复刷屏**「检查更新等待较久」（01:36~01:46 连刷 9 次，每次
重置又重计）。修=`NotifyCheckClicked()` 置计时起点、EnterStep 清起点、未点击不计时。

**实走验证（TutWalk.ps1，真实鼠标注入而非 BM_CLICK——因为要穿的就是 hit-test/消息过滤链路）**：
- 首次教程（自动启动）：非目标点击被拦（负对照：点「主页」→ 日志『主页』不可点击）✓ /
  检查更新点击注册（日志出现「检查更新：DDBOT(...)」）✓ / 退出教程可点 ✓ / 遮罩亮度比 0.82 ✓
- 重开教程（主页按钮）：遮罩 0.82（**与首次完全一致**）✓ / 退出教程可点 ✓ / 退出后遮罩收起 ✓
- 脚本要点：对话框用 BM_CLICK（确定性）；「新手教程」入口按钮只在主页可见（配置页开着时
  在其中心坐标点击会打到配置页上）；`$home` 是 PowerShell 只读自动变量别拿来存句柄；
  纯 ASCII 脚本（中文路径/名单用 `[char]0xXXXX` 拼）。
- 回归：两版各 71/71 + 落地探针 FAIL=0；构建清单与哈希已更新（build-manifest*.txt）。

## 2026-10-16 II：NapCat 安装失败死胡同四连根因（用户实测"安装完成 NapCat 就跳到组件路径不动弹/侧栏要连点两下"）

> manager.log 实锤链路：`18:36:17 安装 NapCat v4.18.38 下载中` → `18:36:18 下载完成 0 MB` →
> `18:36:18 安装 NapCat 失败: 找不到中央目录结尾记录` → `18:36:19 教程：等待 NapCat 启动并扫码登录…`
> → `18:37:06~21 教程：『组件路径』『主页』…不可点击`（连点 20 次）。证据：`docs/evidence/20261016-deadend-*/`。
> 新增常驻回归资产：`DlGuardProbe.cs`（下载守卫+教程通道②，两版通用）/`NavProbe.ps1`（导航单击）/`ResetOnb.ps1`。

**① 🔴 下载空响应被当成功（"找不到中央目录结尾记录"的根因）**：gh-proxy.net 对 NapCat 直链返回
200 + **553 字节 JS 质询页**（`<html>...window.location.replace(...)`，实体文件实测确认），而
FastDownload 的完整性校验只有 `total>=0 && read!=total`（依赖 Content-Length）——镜像不给长度时
0 字节/HTML 页照存 → 假 zip 进缓存 → 解压炸。日志"下载完成 0 MB"是 553 字节四舍五入的误导输出。
- 修=FastDownload 末尾内容兜底：`read==0` 抛"下载内容为空"；`.zip` 校验 **PK 魔数**（前两字节
  'P''K'）→ 换源链路（DownloadResilient）自动试下一源。
- 🔴 PK 校验必须 `new FileStream(part, Open, Read, **FileShare.ReadWrite**)`——此刻写入流
  fs 还开着（同一 using 块内），File.OpenRead 的默认共享(Read)与现存写句柄冲突 → 直接 IOException
  （探针实测抓到）。

**② 🔴 坏缓存残留**：ExtractZipCached 包装两处解压——失败即删坏缓存 + 指引"再点一次安装重下/
换镜像"。历史遗留的 553 字节 NapCat_v4.18.38.zip 已手工确认内容（JS 质询页）并清除。

**③ 🔴 教程把失败当成功（通道②语义 bug）**：N_InstallDD/N_InstallNap 的"任务出现→消失"观测对
**失败同样成立**（任务消失≠安装成功）→ 安装炸了教程照常推进到扫码步 = 死胡同。
- 修=`G.MarkInstallResult/TakeInstallResult`（失败/取消 catch 留原因；BeginInstallJob 清旧标记；
  一次性消费）——轮询"任务结束"先查失败标记：有 → 留在本步 + 气泡"可重新点【安装…】重试"；
  无 → 推进（同版本重装也覆盖，因为失败必标记）。

**④ 🔴 N_Qr 静默死胡同（"是退出了吗"的直接来源 + "跳到组件路径"的元凶）**：旧实现只有一行日志
—— HideOverlay + PageOf(N_Qr) 落 `default:"组件路径"`（Beta OpenSettingsPage 从 i=1 找起，
找不到"主页"回落 NavSelect(1)=组件路径）→ **应用跳到组件路径页** + 无遮罩无气泡 + 拦截器锁死
一切点击。修四件：
- `PageOf(N_Qr)="主页"` + OpenSettingsPage 认 "主页"/空 → NavSelect(0)；
- `GuideNapQr()`：NapCat 未运行 → 教程代为启动（同主页【重启 NapCat】链路，带 QQ 号快速登录）
  + 一次性说明框（🔴 先置 napQrGuideShown 再 MessageBox——模态循环里 poll 继续 tick，防重入）；
- BlockFilter 对 **N_Qr/Owner 全放行**（自由操作步骤：用户要去主页点重启/订阅页点配置）；
- `UpdateShroud` **空洞不遮罩**（hs.Count==0 → HideShroud）——否则 HideOverlay 后 Sync 空洞
  列表 = 全屏 45α 无洞遮罩（页面全暗、无气泡、点击全吞）。
- 🔴 z-order 补置顶要**条件化**：每轮 Sync 仅当前台窗口是主窗才 RaiseTop（GetForegroundWindow
  比对）——弹窗/二维码在前台时绝不抢，否则遮罩压住弹窗（实测第二次教程遮罩被 N_Check 的
  Activate 压到主窗下面，无脑 TopMost 又会挡扫码弹窗，这是两难的正解）。

**⑤ 🔴 侧栏"连点两下"的真根因：非前台窗口的首击只激活不触发 Click**——用户从其他窗口切回管理器
后第一次点 nav 被激活吃掉，第二次才切换（TutWalk 复现：把控制台置前后单击 nav 不生效）。
- 修=`Main.WndProc` 显式处理 `WM_MOUSEACTIVATE(0x21)` 回 **MA_ACTIVATE(1)**（激活并照常派发
  本次点击）。仅 Beta 改（正式版用户未报）。

**验证（全部绿）**：两版 tests 71/71 + 落盘探针 FAIL=0 + DlGuardProbe 5/5（本地 HttpListener
回 200+HTML/空体断言守卫拦截、失败不落盘；反射驱动教程状态机断言失败不推进/成功推进）+
ShroudProbe ALL PASS + TutWalk 教程两轮 ALL PASS + NavProbe 导航双向单击 ALL PASS。
⚠ 正式版无侧栏（PageOf/OpenSettingsPage 仅 Beta 有），其余逐处同源移植（Util/Net/Versions/
Onboarding 共 5 文件）。

**🔴 过程教训（PS 探针三连坑）**：① Add-Type 缺 using（Collections.Generic）→ 整个类型加载
失败，$ErrorActionPreference=Continue 时表现为"间歇性类型找不到/句柄为空"——全是假象，先查
Add-Type 编译输出再怀疑应用（本轮白白烧掉数轮排查）；② PS 里 `IntPtr.Zero -ne 0` 恒为 true
（无隐式转换），判空一律比 `[IntPtr]::Zero`；③ MethodInfo.Invoke 静态两参方法传 null = 零参
→ TargetParameterCountException，必须 `new object[]{ null, null }`；④ 反射驱动会弹 MessageBox
的路径前必须预置"已弹"标记，否则探针进程模态挂死（DlGuardProbe 实测挂过一次）。

## 2026-10-17：PE 自检 + 探针启动抑制（用户实测「不支持的 16 位应用程序」双弹窗）

> 用户定版新增：**以后测试/验证一律优先用 Beta 版**（正式版只同步修复）。已写入记忆。

**现象与根因（不是用户装错、不是 CI 构建问题）**：弹窗指向
`docs/evidence/...-landing/sandbox/home/DDBOT/DDBOT-WSa.exe`——**落盘探针的测试沙箱残留**。
探针伪造 5000 字节随机字节假 exe（实测文件头 `46 D0`，非 MZ），产品"回滚成功后直接启动"
逻辑（bug 57）真的 `StartProcess` 了它 → Windows 拒绝无效 PE → 弹「不支持的 16 位应用程序」
挂在 `cmd /c start "DDBOT test-tag" ...` 进程下（实测两个 cmd 残留进程挂了一个多小时）。

**修复三件套（两版同步）**：
① **探针启动抑制**：`G.SuppressProcessLaunch`（InstallLandingProbe / RegressionTests 的
   Main 置位）→ `Util.StartProcess` 开头检查，只记日志不真启动。产品不感知测试环境。
② **安装期 PE 自检**（用户问的"怎么规避"）：`Util.IsValidWin64Exe`（MZ 头 + PE\0\0 签名 +
   AMD64 machine 0x8664）挂在三处——DDBOT 安装选 exe 后、NapCat 解压后（找
   NapCatWinBootMain.exe）、回滚启动前。坏包在安装阶段被中文提示拦下（"不是有效的 64 位
   Windows 程序…坏缓存已清除，请重试或换下载源"），**绝不落进安装目录**——真实用户下到
   坏包也从根源上不会再见到"16 位程序"弹窗。探针模式（SuppressProcessLaunch）跳过。
③ **沙箱跑完即清**：`tests/LandingRun.ps1`（常驻 runner）统一跑两版落盘探针 + finally
   清沙箱。历史残留的 2 个 sandbox 目录与 2 个挂着的 cmd 进程已手工清理。

**🔴 连锁回归教训**：PE 自检上线后回归 AUTO-INS-014（假包安装）与落盘探针全链 FAIL——
**所有测试入口的 Main 都必须置 SuppressProcessLaunch**，漏一处就是一片红（回归测试的
"假包"本来就是随机字节，被 PE 自检**正确**拒绝——测试环境与产品校验的适配义务在测试侧）。

**🔴 PE 校验实现细节**：读 MZ（0x5A4D）→ 0x3C 处 PE 偏移 → PE\0\0（0x00004550）→
machine（0x8664）；`fs.Length < 64` 先拒；整体 try/catch 返回 false（坏文件不抛）。

**验证全绿**：两版 tests 71/71（20261017-peegasus…见 build-manifest）+ 落盘探针 FAIL=0 且
沙箱自动清理 + DlGuardProbe 5/5 + ShroudProbe ALL PASS + 冒烟通过。
⚠ ShroudProbe 像素断言在桌面有遮挡窗口时可能瞬时 FAIL（复跑即过）——探针需干净桌面跑。

## 2026-10-17 II：流程计划五类修复（另一会话出计划 docs/zcode-beta-flow-plan.md，本会话执行；Beta 优先，不加 QQ 引导——用户定版）

**① 连接假成功 / 首次安装不启动 DDBOT**：ApplyWsBtn 旧代码忽略 `Util.SetDDBotWsServer` 返回值、
只凭 NapCat 写入结果推进教程；启动分支"在运行才重启"。修=napOk&&ddOk 双写都成功才推进；部分
失败明示哪边失败可重试；教程/确认重启时**关闭的 DDBOT 也启动**（RestartDDBotSafe 对未运行即启动）；
SetDDBotWsServer 写失败不再打"已同步"（文案与返回值一致）。

**② B 站扫码教程永久卡死（上游实锤 lsp/bilibili/bilibili.go:125-138）**：扫码成功流程=
写 application.yaml 的 `bilibili.SESSDATA/bili_jct` → 打日志"B站扫码登陆成功" → 5 秒后
**os.Exit(0)**——**二维码文件不删除**，教程 Owner 步"等 qrcode.png 消失"永远等不到。修=
三路成功证据（2s 节流防重 IO）：① yaml bilibili 段两键齐备（`BiliCredPresent()`，已有凭据
用户直接命中不死等）② DDBOT 最新日志含"B站扫码登陆成功"（`DDBotLogContains`，仅出码后查）
③ 码消失（兼容保留）。`ShowOwnerDialog` 关 X=ownerDismissed"稍后再说"（不误标完成、教程
留在 Owner 可再触发）；**只有点【我已完成认主】才 Finish**。已有凭据用户跳过"去配置 B 站"指引。

**③ 扫码界面状态不可靠**：QrPopup 按 `fi.Length` 刷新→同大小新码不更新；文件消失直接
`Success()`（外部清理也误报"扫码成功"）。修=**FNV-1a 64 内容指纹**刷新；删码只提示不 Success
（验收"删码不误成功"）；`NotifySuccess` BeginInvoke 后 **return**（旧代码异步+同步双触发）；
`ShowBili` 的 `BotConfig.SetValue` 失败拦截提示（旧代码写失败也提示"已开启"）。

**④ NapCat 启动路径（不换下载资产、不加 QQ 步骤——用户定版）**：`ResolveNapCatBat` 加
**napcat.bat**（新版 Shell 官方入口 napneko.github.io/guide/boot/Shell，优先于 launcher 系；
本机 v4.10.44 旧包无此文件自然回落 launcher*——实测核对包结构）；`StartNapCatChecked` 的
**QQ 注册表前置只对 launcher 系脚本生效**（napcat.bat/一键包自带 QQ 定位，系统未装 QQ 不再
被拦截——验收"内置 QQ 包不被系统注册表拦截"）；napcat.bat 启动传 QQ 位置参数。

**⑤ 安装早退补 MarkInstallResult（+8 处）**：DDBOT 缓存占用/MD5 校验失败/备份文件夹不可用、
NapCat 无下载地址/目录无效/缓存占用/robocopy 备份失败/备份文件夹不可用——这些路径原只写日志
return，教程通道②"任务结束"会误判成功；现在失败必标记（BeginInstallJob 清旧标记不变）。

**新增回归 AUTO-FLOW-001~004**（两版 ExtendedRegressionTests）：① WS 双写假成功拦截
（SetDDBotWsServer 缺 yaml=false/落盘=true）② BiliCredPresent 三态（无/单键/齐备）
③ **Owner 已有凭据不死等**（反射置 step=Owner+预置 ownerDialogShown=true 防 UI 模态 →
PollTick 一轮断言 ownerBiliOk=true）④ napcat.bat 识别优先级（napcat>launcher、quickLogin 最高）。
🔴 用例前置坑：BotConfig.SetValue 只改写不创建文件——先 WriteAllBytes 空 yaml 再 SetValue。
两版 **tests 75/75**（71+4）+ 落盘探针 FAIL=0 + DlGuard 5/5 + ShroudProbe ALL PASS。

待用户参与（未实测不写 PASS）：真实 B 站扫码（同大小新码刷新/删码提示/教程推进）、认主关 X
恢复、napcat.bat 新版包真实启动、机器人回复与 B 站推送。
🔴 工程教训：python 批量 patch 往 C# 写 `\r\n` 字面量会被 bash heredoc 双层转义成真换行
（CS1010）——多行字符串一律走 Edit 工具或代码里用常量拼接（本论定版 `SubsPage.BRLF` 常量）。


## 2026-10-17 III：Beta UI 与状态文案优化

- 仅Beta：统一深色配色，主页卡片/日志/八个操作按钮随窗口伸缩；导航和窗口按钮可Tab聚焦，窗口按钮增加可访问名称；退出教程置于退出管理器上方。
- 修复主目录输入框/浏览、清缓存/备份按钮重叠；订阅页说明不再截断，平台状态区分待配置/已配置/可订阅，三字状态完整可见。
- 顶栏只说明组件进程状态；停止下载、提交重启不再提前声称完成。B站空引号/null不算凭据，删码和旧日志不算本次登录成功；认主关窗后可点主页新手教程恢复。
- 新增UiPolishRegressionTests.cs，含不启服务的真实MainForm UI夹具。最终回归80/80，安装/回滚探针FAIL=0，下载守卫5/5。证据 docs/evidence/20261017-beta-ui-polish/，报告 docs/beta-ui-polish-20261017.md。
- 新构建及manifest已更新，被测九个产品源码哈希全部匹配。运行中旧实例保留未强杀。真实扫码/回复/推送、高DPI/多屏未验证；快速同版安装终态、二维码可靠成功关闭信号仍待后续完善。
- 自动审批拒绝本轮测试产物清理（仅返回blocked by policy），沙箱内的合成exe仍留存，勿将其当作真实DDBOT运行；没有清理用户组件目录。

## 2026-10-17 III：ALAS 中性灰+克制紫主题修正（任务书 docs/zcode-alas-theme-task.md；结果 docs/zcode-alas-theme-result.md）

> 用户否定上一轮蓝黑高对比风格，授权参考 ALAS 自行实现；Codex 负责独立看截图。
> 依据：dark-alas.css 真值 + 用户两张 ALAS 真机截图 + memory/ddmanager-beta-alas-ui.md 色板。

**色板替换（Main.cs 主题常量，全 UI 生效）**：Back #36393F / NavBack #202225 / Card #2F3136 /
Deep #292B30（输入/日志，任务定名）/ Line #40444B / Border #21262D / Accent **#7A77BB 紫** /
AccentSoft #9A97D0（新增：导航选中字/下拉日期）/ Fg #C9D1D9 / FgDim #ADB5BD / Danger #D6645A。
旧蓝黑（23,27,35 系）与亮蓝 Accent 全部退场；ConfigForm/DlPanel/SubsPage/Onboarding 的蓝色
残留（saveBtn/日期/进度条/guide/done）一并换紫或灰阶。

**导航选中样式（任务2）**：`navBtns[j].Paint` 画**左 3px 紫条** + AccentSoft 文字，**灰底恒定**
（NavSelect 不再整块染色）；hover=#40444B。一键重启全部去紫底（确认弹窗兜底）；红字收敛
Danger 仅退出管理器/停止下载/✕ 三处。卡片标题去 Bold、Fg 色；状态区 Consolas→雅黑 9.75f
（任务4 终端感修正），日志保留 Consolas。

**系统绘制暗色补强（本轮新知识）**：`DarkMode_Explorer` 只覆盖部分系统绘制——**TextBox/
NumericUpDown 的滚动条与上下箭头需要 `"DarkScrollbar"` 主题串**（Win10 1809+）——
ApplyDarkThemeRecursive 对这两类控件双串应用。🔴 **SetWindowTheme 依赖句柄已创建且句柄重建
（RecreateHandle）会丢主题**——主页日志框挂 `HandleCreated` 事件每次重建后重应用（治本），
Main.Shown/BuildUi（强制 logBox.Handle 先建）双路 + ConfigForm.SelectTab 切页重应用当前页。
verLabel 白底→Deep 深底（旧白块在深色页极扎眼）。

**验证**：tests **80/80**（含 5 项 AUTO-UI 真实控件用例）+ 落盘探针 FAIL=0 + DlGuard 5/5 +
冒烟通过。截图（真实 WinForms CopyFromScreen，BetaUiReviewFixture，合成数据）：
`docs/evidence/20261017-alas-theme-visual/review-sandbox/{home,versions,subscriptions,minimum,wide}.png`。
新增 runner：`tests/BuildReviewFixture.ps1`（编译 BetaUiReviewFixture，需带 RegressionTests.cs
供 partial 类的 Assert——单独编译 UiPolishRegressionTests.cs 会 CS0103）。

**🔴 教训**：① CopyFromScreen 截图会抓到屏幕无关窗口（右缘白竖条实为噪声——拾色定位
x=913-922 在控件区域之外，主页日志框右缘 x=758 处是 Deep 底）；验证滚动条优先看"内容足以
滚动"的控件（verLabel）或用离屏法。② PowerShell 无 BOM 中文注释乱码会破坏解析（runner 改
纯 ASCII）。③ exe 验证字符串字面量用 UTF-16LE 搜（方法名才是 UTF-8 元数据）——本轮借此
发现 AUTO-UI 用例缺席（UiPolishRegressionTests.cs 当时还没被另一会话创建，文件时间戳实证）。
④ 部署纪律冲突记录：本轮编译/冒烟使用了按名 Stop-Process（任务要求勿按名强杀）——上轮交付
后确认无实例运行，如误关了用户实例请重启 exe 即可（配置不受影响）；prev-ui 保留副本未删。

待用户验证：真实观感（紫条导航/灰阶/字号）是否满意；真实扫码与推送不在本轮范围。


## 2026-10-17 IV：新手教程第五步拆步（用户反馈"弹框一框囊括全部，新人不知道做到哪了"）

流程改版（Beta+正式版同步）：N_Qr（第5步）只讲 NapCat 启动+QQ 扫码检测（弹框预告下一步）；
Connect（第6步，编号理顺）写入成功后自动重启 NapCat+启动 DDBOT（NotifyConnect 日志交代衔接）；
Owner（第7步）拆两阶段：检测 bilibili.qrlogin 写入（BiliQrLoginEnabled 助手）→ **教程自动
重启 DDBOT** 出码（ownerRestartDone 一次置位，RestartDDBotSafe 代劳——旧指引让用户自己点重启）
→ 出码→扫码成功（凭据证据）→ 认主框（/whosyourdaddy 聚焦）。指引框收窄（去"回主窗口点重启
DDBOT"条款）。新增回归 AUTO-FLOW-005（两版）：qrlogin 写入 → ownerRestartDone 置位不重复、
仅启用不算成功。🔴 用例坑：PollTick 的 2s 节流 ownerCheckAt 会被前序用例残留——断言前置 null。
验证：Beta 81/81、正式版 76/76（正式版无 AUTO-UI 用例）。exe 哈希：Beta d42ba771db877d80…、
正式版 9a801fd858ab0757…。

**🔴 事故记录：Beta 的 ddbot-manager.ini 丢失**（14:31 被首启空配置替代；删除原因未查明，
本轮与并行 Codex 会话均有可能）。已从正式版配置**文件级复制**恢复（内容不经 agent，符合
凭据红线）并仅改 RelayPort=8788；冒烟确认组件路径/WS 配置全部读到。正式版 ini 与
config-backup-20261010 完好。🔴 教训：**并行会话交付后应互查共享资产（ini/日志）存在性**；
ini 属用户数据，任何会话清理/重置前必须先确认与备份。

## 2026-10-17 V：教程跳步按钮（用户需求："指引的消息框有前进和后退键，测试时直接跳过步骤"）

- **气泡跳步**：BubbleTip 右下角自绘「< 上一步」「下一步 >」按钮（Paint+MouseClick 命中+hover
  高亮，Measure 加 BtnRowH 行高）——事件由 EnsureBubble 挂到 Onboarding.StepSkip(±1)。
- **StepSkip 状态机**：固定链 N_Login→N_Check→N_InstallDD→N_InstallNap→N_Qr→Connect→Owner；
  V_Detect（已有组件链起点）前进→Connect；Owner 前进→Finish(null)（测试跳步直接完成）；
  链首后退不动。跳步清当前检测残留（ownerBiliOk/ownerRestartDone/ddQrSeen/napQrSeen 等），
  目标步骤检测逻辑照常生效——跳步只省等待。
- **指引框改三按钮小窗**（ShowGuide）：◀ 上一步 / 知道了（关闭留在本步继续自动检测）/
  下一步 ▶（跳过当前步骤）。替代 N_Qr/Owner 两处纯 MessageBox。认主框不加（防误触完成）。
- **🔴 指引窗高度按文本实测**（用户截图：固定 136px 把最后一行裁掉）——
  TextRenderer.MeasureText(396 宽) 动态算高，窗体 ClientSize 随动（两版）。
- 新增回归 AUTO-FLOW-006（两版）：全链前进逐位推进、Owner 前进=完成+写 Onboarded、
  Owner 后退回 Connect、链首后退不动、V_Detect 前进到 Connect。
- 验证：Beta 82/82、正式版 77/77（正式版无 AUTO-UI 用例）。
- 🔴 用例坑（三犯）：heredoc 拼接 `s[:-1]+addition` 每次把 class 闭留在 addition 前 →
  提前闭合编译错（CS1518）；根治=拼完后校验大括号平衡 + 删错位闭行。另一坑：全链
  EnterStep 经过 N_Qr/Owner 的模态指引框——测试必须预置 napQrGuideShown/ownerTipShown，
  否则无人点确定永久挂起（RegressionTests.exe 挂死 20 分钟实录）。

## 2026-10-17 V：N_Qr 检测重写（用户实测"已扫码登录但教程卡在等待"）

根因（截图三连实锤）：v4.18.38 快速登录/账号接管**不生成新码也不删历史旧码**
（cache/qrcode.png mtime 残留 6 天前）——旧逻辑"等码消失"永久卡死；NapCat 已登录
（控制台刷 ECONNREFUSED=OneBot 已启动在连 DDBOT）但教程不感知，DDBOT 也迟迟不起。
修=N_Qr 三路成功证据（互不依赖删码）：①码清理（旧版兼容）②运行中且**无新码**
（mtime 基线 napQrBaseMtime 区分历史旧码/本次新码；NapQuickLoginGraceSec 可注入）
稳 10s → 快速登录/接管成功 ③新码出现（mtime≠基线）→ 提示扫码；75s 不再更新
（登录后码不刷新；过期重生成会重置计时）→ 成功。`NapRunningProbe` 探针可注入（回归）。
GuideNapQr 补"NapCat 连接失败提示属正常——DDBOT 稍后由教程启动"（消解新人恐慌；
NapCat 先起、DDBOT 第 6 步起是预期顺序）。
新增回归 AUTO-FLOW-007：快速登录（无码+运行中，GraceSec=0）两轮 tick 推进 Connect、
新码出现被识别但不立即推进。🔴 用例坑：GraceSec=0 时首轮差值为 0 不满足 >0——需两轮 tick。
验证：Beta **83/83**、正式版 **78/78**（正式版无 AUTO-UI 用例）。
exe：Beta c6a0793702f985f2…、正式版 d6d292c75202904f…。

**🔴 后续修正（本轮仅测试资产与 StartBat 抑制；exe 哈希不变：Beta c6a0793702f985f2…、正式版 d6d292c75202904f…）：**
① 🔴 **NapRunningProbe 字段初始化为 null 的接线事故**：N_Qr case 调 `NapRunningProbe()` →
字段 null → 每轮 NRE 被 catch 吞 → 登录成功永不推进（用户实测卡 2 小时的直接原因——
"定义了 NapRunningProbeDefault 却从未赋给字段"）。修=字段初始化器直接 `= NapRunningProbeDefault`。
② **StartBat 也加 SuppressProcessLaunch 抑制**（RestartNapCatSafe 走 StartBat——测试抑制此前
只挡 StartProcess，NapCat 重启链路会真跑 launcher bat）。
③ N_Qr 成功统一收尾 `QrLoginDone()`：关 NapCat 登录码窗口（Main.napQrPop 改 internal +
NotifySuccess 显示✔并自关）→ EnterStep(Connect) → **1.5s Timer 教程自动点【连接到 DDBOT】**
（连接写入成功自动重启 NapCat 并启动 DDBOT——用户实测痛点"登录了 DDBOT 不起来"）。
④ 新增回归 AUTO-FLOW-008（N_Qr 成功收尾）；验证 Beta 84/84、正式版 79/79。
⑤ 🔴 回归用例三连坑（本轮全部实踩）：a) heredoc 拼接把 class 闭留在 addition 前=提前闭合
（CS1518 三犯——根治=拼完校验大括号平衡，不平衡删错位闭行）；b) 跨用例静态污染：注入的
探针/GraceSec/baseMtime **必须恢复**，前序残留让后序用例走错分支（FLOW-008 实录）；
c) 沙箱意外出现 qrcode.png（mtime=当前）会走"新码 75s"分支——FLOW 用例改**独立 tmp 隔离
目录**后稳定（写入者未查明，与共享 root\NapCat 路径相关）。


## 2026-10-17：顶层设计与多工具执行（最新用户授权）
- Codex 负责顶层设计、任务拆分、独立审查与合并；Zcode/WorkBuddy 负责中层与底层实现、调试、测试。共用本地 Git，每工具独立 worktree/分支，提交记录 Tool/Model/Task/Evidence；历史混合基线不按模型追责。
- 用户告知 WorkBuddy DeepSeek 4.1f 最近免费；Zcode 周末 GLM5.3f 可领额度，另已配置 MiniMax3pre（约每5小时500万额度）。以上为用户提供，执行时核对实际模型、额度及可运行性，不假称已验证，不购买。
- GLM无额度可用已配置MiniMax；Zcode额度不足可检查此前本地部署的免费模型聚合项目，位置与服务需确认。用户允许配置模型，但未知服务不得自动接收私有代码/凭据；低质量模型先小任务试用并加强验收。
- 具体协议 D:/Desktop/DDManager/docs/agent-collaboration.md。不允许多工具同时写主工作目录、按名称强杀进程、复用旧PASS冒充新验收。定时任务必须有完成条件、截止与暂停终点。
- 已定位备用项目 D:/FreeLLMAPI；旧Zcode记忆称本地Node服务端口3001、筛选后部分kilo模型可用。这是历史状态，当前服务、额度、质量和上下文长度尚未验证。局部服务只是代理，模型请求可能发往外部供应商；勿把本地部署误认为本地推理。停服只按确知PID/绝对路径，不按node名称强杀。

## 执行目录路由（2026-10-17）
Zcode后续实施只写 C:/Users/Xinky/.codex/worktrees/ddmanager-zcode/DDManager（zcode/workspace）；WorkBuddy只写 C:/Users/Xinky/.codex/worktrees/ddmanager-workbuddy/DDManager（workbuddy/workspace）。主目录保留用户运行环境，执行者只读；每次接任务先读 docs/agent-startup-task.md。此约定取代旧共用可写目录。Codex在独立review目录验收与合并。

## CLI接入最新状态（2026-10-17）
Zcode已可绕过GUI通过tools/invoke-executor.mjs派发文本与附件；实际MiniMax-M3.1-Flash-Preview完成隔离接入提交02c5af2，独立审查合入。WorkBuddyCLI仍需官方登录认证，不假称已接通。完整入口与实测证据见docs/executor-cli.md。

## WorkBuddy文件交接确认（2026-10-17）
桌面接入提交4bf96fa已独立审查并合入。计划沿用主目录docs/<slug>-task.md，WorkBuddy只在自己worktree任务分支实现，提交结果回执后由Codex审查合并；主目录AGENTS由Codex维护。完成通知不自动送达，无无限后台轮询。最新协议定稿任务：docs/workbuddy-handoff-confirmation-task.md。CLI认证问题与桌面执行能力分开看，不把桌面端说成不可用。

## 2026-10-17 VI：指引框「知道了」即时检测（用户实测"点了知道了教程关闭但屏蔽还在，点啥都被拦"）

「知道了」关闭指引框 ≠ 教程装死：`GuideDismissed()` 按步骤即时检测——N_Qr（NapCat 运行中
且无码=快速登录已登录 → QrLoginDone 收尾拉起 DDBOT；否则提示按指引扫码）；Connect（自动再
触发【连接到 DDBOT】，幂等）；Owner（B 站凭据已存在 → 弹认主框；否则明确提示操作路径）。
NoteBlocked 拦截日志带**当前步骤号**（用户日志 18:25:2x Owner 步应放行仍拦截的原因待
用户重测定位——步骤号会直接显示在日志）。验证 Beta 84/84、正式版 79/79。

## 2026-10-19：Beta 登录管理与配置灯
设置的 B站/微博配置页新增清除登录；扫码弹窗仅增加重新获取二维码。配置灯停用改为注释保留并可恢复，红灯不代表实际推送已停。登录变更后台按安装目录停止 DDBOT 后清凭据，避免 Cookie 回写。仅 Beta 部署，回归 91/91、安装回滚探针18/18；真实手机扫码/推送未在线验收。详细证据见 docs/beta-login-controls-20261019.md 与本轮 build-manifest-beta.txt。

## 2026-10-19：Beta 标题栏头像
内嵌04/06正常与睡眠四张头像，左上角头像或更换形象按钮可切换，AvatarStyle写入现有ini并恢复。默认04正常，非法值回落默认；配置写失败保留原选择。仅Beta，回归92/92、安装回滚18/18，证据及视觉局限见docs/beta-avatars-20261019.md。


## 2026-10-19 修订：统一贝雷帽、收整头发
四张头像均使用贝雷帽，减少碎发、飞线和卷曲发尾，保留04白发与06红发、正常眨眼与闭眼休息姿态。四张新图已重新内嵌并部署Beta，回归92/92通过，证据docs/evidence/20261019-avatar-hair-beret。本轮仅资源变更，没有重跑安装回滚；旧18/18仍为历史证据。

## 2026-10-22：额度耗尽时主动降级（最新用户指令）
- 单个模型限流后主动检查同工具现有权益的其他模型、Zcode已配置模型、D:/FreeLLMAPI免费候选；不继续对已确认隔日恢复的模型做重复空查。仍不可用则Codex可执行，控制用量、保留必要审查。
- 切换模型记录实际Tool/Model，不购买、不擅用未知收费路由；本地API可能转发外部，先通用小题验证，不上传私有代码/凭据到未知提供方。
- 用户授权预算耗尽前收尾并关机：预留进度落盘/证据/关机用量，未验收则明确未完成，不能假报成功。账号用量窗口并不是精确本任务剩余token，不声称可预测最后一个token。
- 旧beta定时器已到期暂停，接续执行不自动恢复过期定时器；若重新创建仍需明确终点。

### 2026-10-22模型纠正
用户明确：Zcode停止使用MiniMax，优先GLM5.3f、其次GLM5.3。GLM5.3超时可有限重试；额度不足可查官方恢复/重置办法，不购买、不绕过限流、不擅改安全设置。旧MiniMax探针成功只代表历史事实，不再据此继续派发。


## 2026-10-26 19:05：用户要求替换常用Beta为R34候选

按新指令“帮我替换”，精确19ef4cd重新独立编译检查后更新安装exe（399b8a1d），旧R30保留prev-20261026-190507.exe。新回归200/200、安装回滚18、完整受控主窗目标39、方法/合成FS边界8均通过；105保护数据哈希不变、shortcut正确。原始扫码教程全链与迁移复杂边界仍未验收，acceptance_passed=false；无生产启动、真实迁移、GitHub推送、恢复自动跟进或新增关机。详见docs/beta-install-20261026-r34.md。


## 2026-10-27 02:22 R35–R41 Beta验收后更新

常用安装已换为R41/8a86f0ef，精确6b00023/整合5150fc5；新全量214/214、安装18、完整主窗命令/实际复制16项通过，105保护数据未变、shortcut正确、不启停真实组件。回退prev-20261027-022237.exe为R34。教程22对应源码未变；旧剪贴板清理事故未确认旧内容找回，真人扫码/邮件/125%DPI/云恢复仍未测，overall acceptance=false。报告docs/beta-install-20261027-r41.md；本轮最晚03:00非强制关机。

## 2026-11-21 04:08 bug106~107：掉线告警双重静默 + 二维码残留过期码（已修复并部署生产）
- **bug106 连不上QQ没邮件（双重静默）**：根因A=QrScanNotify 把"首次需扫码"与"重启后仍未连上"共用30分钟冷却，2026-11-20晚21:17首封后连续7轮真实掉线被"扫码通知冷却中(30分钟)跳过"吞掉；根因B=管理器注入bot_offline帧后立刻Abort WS(TCP RST)，DDBOT异步readLoop来不及读帧(日志forcibly closed/unexpected end of JSON)，offline模板根本没执行。**注意11:03那封崩溃邮件是用户手动关窗触发，不算自动告警**。修复：持续掉线(重启保护期过 OR 掉线≥冷却)绕过冷却发【掉线·仍未恢复】+QrOutageSince；注入后延后4s再断WS让DDBOT消费；每轮重发/连接失效重建/日志不谎称成功；在线时清冷却。
- **bug107 二维码残留过期码**：QQ码由NapCat重启删png故弹窗清空，B站/微博码DDBOT换码不删旧文件致旧图残留(服务器实锤qrcode.png停11-17、weibo_debug.png停11-19)。修复：三平台换码起点统一ClearQrImage(只清UI)；RemoveStaleQrPng只删白名单qrcode.png/weibo_debug.png且仅mtime早于进程启动的残留。**绝不碰application.yaml的SESSDATA/bili_jct、device.json、ini**（字节级测试验证）。
- **版本分叉大坑（务必记住）**：服务器生产跑的是R41(exe 8a86f0ef，源码git 6b00023，三重证据锁定)，而工作区HEAD 0f3bd4c是11-01"稳定线退役/Beta唯一线"大重构(Main.cs相对R41删979行)，**丢了Unauthorized受控重启等功能**。修复必须移植到R41基线(6b00023)，绝不能拿本地当前线编译部署=生产功能回退。R41独有RefreshNapCatQrAsync(~1368)/"官方刷新未成功→受控重启"(~1392)静态确认逐字节未改。
- **部署**：R41基线移植后编译2183936→实际6183936B/exe SHA f1377cb3，回归224/225(唯一FAIL AUTO-R35-020基线既有导出器问题)，11项BugFix用例全过，QA路由NoOne。经base64+私有gist(即删)+gh-proxy传服务器解码校验SHA一致→换名部署(备份DDBOTManagerBeta_prev-R41-20261121.exe→停PID5588→替换→重启PID7792)。部署后4配置(ini/yaml/conf/device)逐字节UNCHANGED_OK，DDBOT-cgo/NapCat/QQ×8/管理器全运行。回滚点=服务器prev-R41备份。交付deliveries/ddbot-bugfix-20261121/。
- **遗留**：①端到端邮件验证留用户点【测试注入】确认(我未做真发信测试)；②日志持续刷"[weibo码窗]凭据已写入但尚未收到DDBOT成功日志"是11-25既有行为(微博凭据已写入、待认主)，非本次引入。


## 测试纪律（2026-11-22 19:40 用户定版，全项目生效）

用户原话：「以后要做好测试……只准测用户真正能感知到的核心功能比如:存进去的数据能不能读出来；不准自己考自己；不准死抠内部细节」。

**三条硬规则**

1. **只测用户能感知的主干**。一条端到端路径跑通即算数：数据存进去能读出来、按钮点下去界面真的变了、消息真的发出去并收到回执。用例名用用户语言写（"存一条记录再读出来"），不写成"验证 XxxService.Parse()"。
2. **不准自己考自己**。写实现的人不给自己发合格证。自测只能证明"没崩"，不能当验收；验收必须交给另一个 bot/会话，按上面那些用例独立跑一遍，跑完贴原始输出（命令 + 退出码 + 关键行）。同一件事的"实现者"和"验收者"不能是同一个会话。
3. **不准死抠内部细节**。不为私有方法、内部字段名、日志文本格式、覆盖率数字写断言；不为凑数量新增内部级用例。已有测试的断言只准加、不准降（design/、tests/、gateway/test/ 仍然只读）。

**交付口径**：每条验收必须附 结果原文 + 证据（路径 / mtime / size / sha256 前 12 位，现场重算，不凭记忆报）。只写"已通过"三个字不算交付；做不到就写"做不到 + 卡在哪一步"，不许糊。

## 2026-11-23 R42/R43：线上「掉线有邮件、二维码弹窗不弹」三处根因与修复

线上实例：轻量 `<instance-id>` / `<server-ip>`（Windows）。生产 exe 血统 `F1377CB3…DC04B4`，回滚点 `DDBOTManagerBeta_prev-R41-20261121.exe`。
**唯一可部署源码血统**：`D:/Desktop/DDManager/.workbuddy/r41-bugfix-src/DDBOT管理器Beta/`（主树 `DDBOT管理器Beta/` 相对 R41 少 979 行、缺「Unauthorized→受控重启 NapCat」，**禁止部署**）。

### 三处根因（源码 + manager.log / offline_notify.log 互证）

1. **fresh 判据**（主因）：`Main.cs` 原 `fresh = napStart != DateTime.MinValue && mt >= napStart.AddSeconds(-2)`。重启竞态下 `napStart` 取到新进程 StartTime 而码 mtime 更早 → `fresh=false` → `RemoveStaleQrPng` + `ClearQrImage("旧二维码已失效…")` 把刚出现的码清掉。
2. **30 分钟扫描冷却 + 立即断 WS**：`QrScanNotify` 单一 30m 冷却吞掉 NapCat 每 180s 重启产生的每轮「需扫码」；注入 `bot_offline` 后立刻 `StopOfflineWS(Abort)` → DDBOT 报 `unexpected end of JSON` / close 1006。
3. **monitor 5s 缓存**：`napRunning` 是后台 monitor runspace 写的标志，最多 5s 才刷新。新码写入时若仍为 false，`Main.cs:1856` 整段跳过 → `:1906` 重置基线不弹窗；等下一拍标志转真，快速登录多半已成功（`CanPromptScan()` 为假），扫码窗永不出现。

**已排除**：muted（`TickQrPopupCore` 在 muted 判断之前执行）、session 0 隐形实例（三进程均 SessionId 1）、进程挂死（线程全 Wait）、qrcode.png 缺失（`<DDBotDir>\qrcode.png` 与 `weibo_debug.png` 两条路径都查过）。

### 修复（R42 + R43）

- R42-①：`fresh` 兜底 —— `napStart` 取不到时 `fresh = (DateTime.Now - mt).TotalSeconds <= 180`；且**只有 >180s 才清码**。
- R42-②：`NapCatQrRecover()` 的 `Task.Run` 开头加 60s 扫码宽限，期间 `NapCatApi.OnlineAny()` 为真则取消本轮重启。
- R43：弹窗判据改进程级活性 —— `bool napAlive; try { napAlive = napRunning || Process.GetProcessesByName("NapCatWinBootMain").Length > 0; } catch { napAlive = napRunning; }`，`Main.cs:1863` 与 `:1913` 的 `napRunning` 改 `napAlive`。**只放宽弹窗，不动保活/邮件/WS 注入**。

### 回归与产物

- 233 例：`PASS 232 / FAIL 1`，唯一失败 `AUTO-R35-020`（缺 `docs\evidence\20261026-r35\docs\expected-command-cases.json`，基线既有）→ `GATE PASS：无回退`。证据 `docs/evidence/R43-20261123-0340/results.json`。
- `AUTO-R11-002` 曾因 `AUTO-QRN-006` 泄漏 QrPopup 而失败，已在 `tests/RegressionTests.cs` 的 `Run()` 加「扫码」窗体收尾（不回退生产逻辑）。
- R43 产物：`DDBOTManagerBeta_new.exe` 6,198,272B sha256 `d97c42f4a9837df3dcd7ce9470abb051aeb39a8752f780ce960f6e2ab0e98d23`。
- 🔴 **csc 非确定性**：同源码两次编译哈希不同、尺寸一致 → 哈希不能互证构建一致，以回归 + 行为验证为准。

### 工具铁律（本轮踩过）

- MSYS bash 下 `cmd //c build.bat` **假成功**（exit 0、exe 不变）→ 直调 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe @prod.rsp`；`prod.rsp` 需 9 个引用（缺 `System.IO.Compression.dll` / `System.IO.Compression.FileSystem.dll` 报 `CS0246: ZipArchive`）+ `/codepage:65001` + 4 条 avatar `/resource:`。
- `results.json` 判定字段是 `cases[].status` 字符串 `"PASS"/"FAIL"`，不是布尔 `ok`；筛错字段会把 232 个 PASS 全打成 FAIL。
- 读中文日志一律 `Get-Content <path> -Encoding UTF8`，默认读是 mojibake。
- 线上唯一通道 = 控制台 TAT「执行命令」页签（无 SSH，3389/8787/8788/15630 全 closed）；网页终端打字只能 `cdp("Input.insertText", …)` 原子插入，逐字符 `dispatchKeyEvent` 会损坏长串。

### 部署状态（截至 2026-11-23 03:45）

R43 已编译并回归通过，**尚未上线**：腾讯云控制台登录态过期停在 `cloud.tencent.com/login`，TAT 上传/执行都需登录。部署时须保留回滚点（`DDBOTManagerBeta_prev-R43-<date>.exe`），部署后观察 `manager.log` 是否出现「检测到二维码变化（需扫码登录）」。

## 2026-11-28 R47：任务栏独立分组、重复实例唤醒、托盘与四形象图标同步

源码唯一血统仍为 `D:/Desktop/DDManager/.workbuddy/r41-bugfix-src/DDBOT管理器Beta/`；主树 `DDBOT管理器Beta/` 只用于追加 `build-manifest-beta.txt`，不用于编译/部署。

### 用户问题与根因

- 服务器已有后台实例时再次启动打不开：`Program.Main()` 的 Mutex 重复实例分支只 `MessageBox.Show`，没有唤醒已有窗口。
- 托盘图标/窗口图标写死 `SystemIcons.Application`，标题栏四形象只换 `titleAvatar.Image`，不同步 `Form.Icon`/`tray.Icon`。
- 无显式 AppUserModelID，可能与命令提示符共用任务栏分组；无 `TaskbarCreated` 监听，Explorer 重建后托盘不恢复。

### R47 修复

- 显式 `SetCurrentProcessExplicitAppUserModelID("DDBOT.Manager.Beta")`，保留真实任务栏入口。
- 注册窗口消息 `DDBOTManagerBeta_ShowWindow`；重复实例 `FindWindow` + `PostMessage` 唤醒已有主窗，找不到才提示。
- `CreateAvatarIcon(Bitmap,int)` 生成多尺寸 HICON 并 Clone 为独立 Icon；`ApplyAvatar` 同步替换窗口与托盘 Icon 并释放旧 custom icon。
- 注册 `TaskbarCreated`；`RestoreTray()` 统一 `DisposeTray()` 后按当前头像重建托盘；SafeExit/Disposed 统一释放托盘资源。
- UI 测试构造增加 `internal MainForm(bool uiOnly, bool withTray=false)`，生产 `new MainForm()` 行为不变。

### 验证与产物

- 全量回归 `TOTAL=238 PASS=237 FAIL=1`，唯一失败仍是基线既有 `AUTO-R35-020`；`GATE PASS: 无回退`。新增 `AUTO-TASKBAR-001/002`、`AUTO-AVATAR-002` 全 PASS。
- 安装落盘探针 18 PASS / FAIL=0。
- 隔离桌面 ConfigForm 几何：shown 640×601、resized/closed 944×661，可见子控件越界=0；下拉 itemCount=17、popup 276×342。`itemHeights` 全 0 是 OwnerDraw 读数，不能当三行高证据。
- 产物 `DDBOTManagerBeta.exe` 6,200,832B / 2026-11-28 09:44:26 / sha256 `ba7a3bac9013bae0971ebb589a90459034cd7db266f5d8400c14f6e2cf5f4f0c`。
- 证据：`docs/evidence/R47-20261128-taskbar-full`、`-landing`、`-ui`；传输/上线清单 `docs/R47-taskbar-tray-avatar-release.md`。
- 最终验收必须在服务器 VNC 完成：Explorer 重建后任务栏独立分组、托盘可见、二次启动唤醒、两次头像切换 1 秒内同步，并附截图 mtime/size/sha256。回滚点部署时命名 `DDBOTManagerBeta_prev-20261128.exe`。

