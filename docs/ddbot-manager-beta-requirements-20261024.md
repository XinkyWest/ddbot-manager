# DDBOT 管理器 Beta — 完整产品需求书

- 文档版本：2026-10-24 v1.0（Zcode / GLM-5.3-Flash 起草，Codex 负责需求结构与终审）
- 证据基线：分支 `zcode/beta-only-tests-20261023-night`，HEAD `8b5951635ac38b2dfef5243db65480ae4d6b4c99`；包含其上全部已提交修复（R9/R10 停止归属启动链、身份门控、检测单飞/教程代次、慢停止后台化）。未提交产品 WIP：无（工作区仅本文档与证据目录）。
- 源码参考基线（9 个产品文件）：`DDBOT管理器Beta/{Util,Net,Versions,Main,ConfigForm,BotConfig,SubsPage,Templates,Onboarding}.cs` + `build.bat` + `avatars/4 张 PNG`。关键行号锚点：Util.cs:446（Defaults）、Onboarding.cs:20（Step 枚举）、Main.cs:212-213（NavItems/NavPages）、Main.cs:146（MainForm(bool uiOnly)）、ConfigForm.cs:507（SelectTab）。逐控件行号见配套 JSON 的 `source` 字段，未逐一核实的以"待定"标注。
- 证据分级（贯穿全文）：**【已定】**=用户明确定版；**【现状】**=当前源码实际行为；**【建议】**=合理设计待确认；**【待人工】**=需真人/真机验证；**【缺陷未验收】**=已知问题不得当需求。
- 配套文件：`ddbot-manager-beta-controls-20261024.json`（逐控件机器可读目录，与本文件 C-编号一一对应）、`ddbot-manager-beta-requirements-20261024.html`（同内容可读版）。三文件由同一转换脚本生成/核对，ID 一致。

## 1. 产品定位与约束

1.1 一句话：面向"零编程经验小白用户"的 DDBOT（QQ 机器人）保活管理器——托盘常驻、掉线邮件通知、组件安装/回滚/保活、扫码登录引导，全部 Windows 内置依赖。
1.2 用户画像：Windows 小白；可能同时装多套 DDBOT/NapCat；QQ 大号聊天、机器人小号挂机；不懂命令行；看到英文报错会慌。
1.3 硬约束【已定】：零额外运行依赖（.NET Framework 4.x 系统内置 + Windows 内置组件）；单 exe 便携；目标机 Windows Server 2022 / 2GB 内存 / 余量 ~20G 磁盘；全中文界面与报错；C#5 语法（系统 csc 可重建，不换技术栈）。
1.4 范围：本文档仅覆盖 **Beta**（`DDBOT管理器Beta`，ALAS 式一体窗）。正式版（`DDbot管理器`）布局不作为本产品依据；桌面旧安装（c2d68928）不是设计参考。
1.5 隐私红线【已定】：不含任何真实凭据；ini/Token/Cookie 不入 Git、不打印日志、不发未知服务；测试只用合成值。

## 2. 全局设计基准【现状】

2.1 DPI/尺寸：按 100% DPI 设计；主窗 `ClientSize 960×700`，`MinimumSize 940×680`（Main.cs BuildUi:234-235）；无边框（`FormBorderStyle.None`）自绘标题栏；`MaximizedBounds=工作区`（最大化不盖任务栏）；`StartPosition=Manual (80,40)`。
2.2 色板（Main.cs:216-227，ALAS 真值）：主内容 `#36393F`、标题栏/侧栏 `#202225`、hover `#40444B`、卡片 `#2F3136`、输入/日志底 `#292B30`、细线 `#21262D`、识别紫 `#7A77BB`（浅紫 `#9A97D0`）、正文 `#C9D1D9`、弱化 `#ADB5BD`、危险红 `#D6645A`。
2.3 字体：标题栏 "Microsoft YaHei UI" 11 Bold；正文/控件默认 WinForms 9pt 体系；小按钮 8pt（浏览/测速类）。
2.4 布局骨架：标题栏高 **48px**（Top，横向拉伸）；侧栏宽 **172px**（Left，纵向拉伸）；其余为主内容区（随窗缩放）。深色主题 `G.ApplyDarkThemeRecursive` 在 Shown 后应用（句柄齐才能 SetWindowTheme）。
2.5 缩放/高DPI规则【现状+建议】：控件以固定坐标+锚点（Anchor）随窗缩放；日志框等主要区域四向锚定【建议】逐控件在 JSON `anchor` 字段标注；未做 PerMonitorV2 清单，125% DPI 下以系统放大为准【待人工】。
2.6 单实例：命名 Mutex `Global\DDBOTManager_SingleInstance`，被占则弹窗后退出（R9 前已定，保留）。
2.7 配置文件：`ddbot-manager.ini` 与 exe 同目录（或 ManagerHome），首次启动生成占位；UTF-8；`键=值` 行式（详见 §11）。

## 3. 导航总图与全生命周期流程

3.1 导航（Main.cs:212-213，侧栏自上而下）：**主页 → 组件路径 → 邮件凭据 → 备用通道 → 机器人订阅 → 版本更新**（NavPages 映射嵌入 ConfigForm 的同名页签"备用通道与模板"）。导航按钮 6 个，选中态高亮紫；点击即切页，教程模式下受拦截规则约束（§7.5）。
3.2 首次到日常（主线）：
```
首次启动 → Onboarded 空 → 首启询问(是/否) ─是→ 新手教程(Step 状态机 §7)
                                    └否→ 手动配置提示（SMTP 可选）→ 主页
教程: 1 登录获取(Token) → 2 检查更新 → 3 装 DDBOT → 4 装 NapCat → 5 扫码/检测(V_Detect)
      → 连接配置(Connect: 写 WS/qrlogin→自动重启 DDBOT) → 认主(Owner) → 最终指令窗(完成, flag=0)
日常: 托盘常驻 → 保活/掉线邮件 → 掉线自动恢复 → 版本更新页升级(备份/回滚) → 订阅页管理平台
```
3.3 模块职责（可从零复建的分工）：`Main`=主窗/托盘/保活/重启入口；`ConfigForm`=设置页内容（嵌入主窗）；`Onboarding`=教程状态机；`BotConfig`=application.yaml 读写/预检/修复；`SubsPage`=订阅页+平台对话框；`Versions`=版本/下载/安装/回滚；`Net`=WS 注入/中继/HTTP；`Util`=ini/进程/工具函数；`Templates`=内嵌掉线/上线模板。

## 4. 主窗（MW）

4.1 标题栏（48px，背景 #202225）：
- C-MW-001 头像按钮（左上，~40×40，BuildAvatar）：点击循环切换 4 套形象（04-normal/04-night/06-normal/06-night.png 内嵌资源，AUTO-AVATAR-001），选择记 ini【键待定：Avatar*】；夜间形态即"休息状态"视觉。
- C-MW-002 标题文本 "DDBOT 管理器 Beta"（Logo 后，11pt Bold）。
- C-MW-003 最小化按钮 / C-MW-004 最大化-还原按钮 / C-MW-005 关闭按钮（右上三个自绘钮）。关闭=按 ini `CloseAction`：未设置→弹"退出还是最小化"询问（可记住选择）；`min`→隐藏到托盘；`exit`→`SafeExit()`（停中继/托盘清理/Refresh-Tray）。X 不直接销毁窗体（Main.cs:2499-2516）。
- C-MW-006 状态圆点+状态文本（标题栏右侧区 stateDot/stateText）：绿/红/黄反映三组件总体健康（数据来自 MonitorLoop 后台线程，UI 只贴字符串）。
4.2 侧栏（172px，背景 #202225）：6 个导航钮（C-NAV-001..006，按 §3.1 顺序）+ 底部【新手教程】入口钮（C-NAV-007，进入/恢复教程）与【退出教程】（教程中显示，永不屏蔽）。
4.3 主页（homePanel）：
- C-HOME-001 组件状态卡片：DDBOT/NapCat/DD_Screen 三行状态（[OK]/[未运行]/检测中），双击行=打开对应目录快捷方式（现状同设置页浏览目标）。
- C-HOME-002 日志框（Deep 底色、WordWrap、Bottom 随窗拉伸）：增量追加、贴底跟随、中间钉住、`LogLines`(默认200)条 UI 环形队列；完整日志落盘 manager.log（ManagerHome→exe 目录→%TEMP%，>2MB 轮转 .old）。
- C-HOME-003 快捷动作排（Bottom 锚，6×90px）：置顶/隐藏/退出/刷新状态/回到底部/停止下载（下载中可用，触发 `DlCancel`）。
- C-HOME-004 重启按钮排（Bottom|Left 锚）：重启 DDBOT / 重启 NapCat / 重启 DD_Screen / 一键重启——全部走 R9 归属核验停止（§12）+ 后台启动；重复点击受 Busy 单飞。
- C-HOME-005 测试注入掉线事件（Bottom|Right）：抢占 WS 发 bot_offline幀验证掉线链路；成功弹窗含"会重置掉线冷却"说明【现状 bug66 行为】。
- C-HOME-006 Go 构建信息行（版本下拉区共享逻辑，AUTO-GUI-014）：解析 exe 内 vcs.time 显示"yyyy-MM-dd HH:mm·cgo/cli"。
4.4 托盘（NotifyIcon）：图标=头像；双击=恢复主窗；右键菜单=打开主窗/重启 DDBOT/重启 NapCat/重启 DD_Screen/一键重启/退出（全部与主页按钮同函数，含优雅降级）。退出=SafeExit。托盘移除后刷新托盘区（SendMessage WM_PAINT 链）。
4.5 窗口行为：拖动=自绘标题栏命中拖拽；最小化到任务栏；最大化受 MaximizedBounds；还原后日志视口可能有重置顶部副作用【缺陷未验收，LOW，AUTO-UI-001 之外观察项】。

## 5. 设置页（嵌入 ConfigForm，页头背景 #36393F，内容卡片 #2F3136）

> 通用规则（全页适用）：每个路径类字段右侧"浏览..."钮（FolderBrowserDialog，允许新建）；输入即时生效于内存，**保存并同步**才落盘 ini 并同步 notify.conf；保存失败中文报错且回滚显示。控件精确坐标见 JSON；下表给容器/排布与行为契约。

5.1 组件路径页（tp1，ConfigForm.cs:89-118 AddFields 第一参，逐字段=当前源码真实顺序与标签）：
| ID | 控件(标签=源码字面) | 类型/输入约束 | 行为（点击/编辑后） | 键 | 位置 |
|---|---|---|---|---|---|
| C-CFG-001 | "DDBOT 目录" | 文本+浏览("dir") | 保存后 ResolveAllPaths 刷新 exe 名/WS；判据=目录含 DDBOT*.exe 且 application.yaml | `DDBotDir` | 字段第1行，标签列145px+输入360px（页面统一栅格） |
| C-CFG-002 | "NapCat 目录" | 文本+浏览 | 识别 NapCatWinBootMain.exe/napcat.bat/launcher*.bat | `NapCatDir` | 第2行 |
| C-CFG-003 | "DD_Screen 目录" | 文本+浏览 | DD_Screen 相关动作的目标目录 | `DDScrDir` | 第3行 |
| C-CFG-004 | "二维码文件路径" | 文本+浏览("png") | 掉线通知监控的 qrcode.png 路径 | `QrPngPath` | 第4行 |
| C-CFG-005 | "NapCat QQ号" | 文本，5-12位数字 | quickLogin 固化；ONLINE 回填同步于此 | `NapCatQQ` | 第5行 |
| C-CFG-006 | "NapCat自动拉起(1=开)" | 开关文本 | 默认0【R12】；1=进程消失退避恢复(10/30/60/120s,上限下一字段) | `NapCatAutoRestart` | 第6行 |
| C-CFG-007 | "自动重试上限" | 数字 | 自动恢复次数上限 | `NapCatMaxRecover`=5 | 第7行 |
| C-CFG-008 | "DDBOT自动拉起(1=开)" | 开关文本 | 默认0；保活拉起受 Hold/安装挂起门控 | `DDBotAutoPull` | 第8行 |
| C-CFG-009 | "DD_Screen拉起(1=开)" | 开关文本 | 默认0（原标签"DD_Screen自动拉起(1=开)"145px 列内截断，UIA 实证后改短——bug67） | `DDScrAutoPull` | 第9行 |
| C-CFG-010 | "注入掉线事件(1=开)" | 开关文本 | **生产功能**：置1后主窗测试注入不经 WS 抢占而是直接走本地注入路径；默认0。非"回归开关" | `InjectOffline` | 第10行 |
| C-CFG-011 | "DD_Screen URLS" | 文本 | 轮询地址，默认 `http://127.0.0.1:5000` | `DDScrUrls` | 第11行 |
| C-CFG-012 | "重新检测路径"钮 | Button 150×30 @(20,y1+6) | `ResolveAllPaths→FillFields→Onboarding.NotifyDetect`（教程外=纯刷新；教程 V_Detect=§7 流程） | — | 字段区下方 |
| C-CFG-013 | 检测顺序提示 | Label 274×34 | 字面："检测顺序：进程 → 目录 → 手动填写\n找不到先启动程序再点重新检测" | — | 检测钮右侧 |
| C-CFG-014..016 | "DDBOT/NapCat/DD_Screen 桌面快捷方式" ×3 | Button 150×30 横排 | 读输入框**实时值**建桌面快捷方式（不要求先保存） | — | y1+42 起，间距158 |
| C-CFG-017 | "保存并同步"（页底公共钮 saveBtn） | Button | 写 ini+生成 notify.conf+重启中继；失败中文原因回滚 | 全部 | 页底 |
| C-CFG-018 | "开机自动启动管理器（计划任务）"（autoStartChk） | CheckBox | COM API；未勾选且任务不存在=零动作零报错 | `AutoStart` | 页底 |
5.2 邮件凭据页（tp2，AddFields 第二组，7 字段）：
| ID | 标签(字面) | 键 | 说明 |
|---|---|---|---|
| C-MAIL-001..007 | "发件邮箱/发件人名称/SMTP 服务器/SMTP 账号/SMTP 授权码/SMTP 端口容错/通知收件人" | `MailFrom/MailFromName/SmtpHost/SmtpUser/SmtpPass/SmtpPorts/NotifyTo` | 默认值见 §10.1；授权码明文存 ini（页内 8pt 警示 Label 字面含"请勿分享该文件"、"端口容错示例 465,587,25——云服务器出站 25 常用被封，建议保留 465 在首位"） |
| C-MAIL-008 | 发送测试邮件 | — | 后台真发一封测试邮件（用户主动功能；测试沙箱禁发） |
5.3 备用通道与模板页（tp3，AddFields 第三组，3 字段+4 钮+提示）：
| ID | 控件 | 行为 | 键 |
|---|---|---|---|
| C-BAK-001 | "luckycola uid" | 备用通道账号 | `ColaUid` |
| C-BAK-002 | "luckycola appKey" | 备用通道密钥 | `ColaAppKey` |
| C-BAK-003 | "掉线通知冷却" | Go duration（15m/30m/1h），坏值回落 15m；保存写 notify.conf | `OfflineCoolMin` |
| C-BAK-004..007 | "安装 offline 模板"/"安装 online 模板"/"打开 offline 模板"/"打开 online 模板" 四钮 178×30 | 内嵌模板写 DDBOT\template（已存在先确认覆盖）；打开=notepad | — |
| C-BAK-008 | 模板/冷却提示 Label | 字面含"模板已内置于本程序…已存在会先确认是否覆盖""掉线通知冷却：两次掉线邮件的最小间隔" | — |
5.4 机器人订阅页（SubsPage）：平台卡片 7 个（B站/微博/推特+TwitCasting/YouTube/虎牙/斗鱼/acfun）+ NapCat WS 四输入框（NapCat WS 地址/DDBOT WS 地址/DDBOT WS 令牌/NapCat 令牌，C-SUB-101..104）+【恢复默认配置】+ 状态灯（绿=已配置/红=停用，AUTO-LOGIN-006）+【部署教程】。B站卡：配置=QrPopup 扫码（写入 yaml `bilibili.qrlogin=true`）；清除登录=清 SESSDATA/bili_jct 且 qrlogin=false（注释段内也清，AUTO-LOGIN-001/002/005）；设置入口有清除、扫码窗无清除（AUTO-LOGIN-004）。WS 写入=NapCat onebot11_*.json 文本级替换 + DDBOT yaml websocket 段同步 + 端口一致性检查（AUTO-FLOW-001）。Twitter 启用尾部挂 FFmpeg/CGO 检查（bug70）。
5.5 版本更新页（tp4，AddFields 第四组 + 版本区 + 公共钮）：
| ID | 控件(字面) | 行为 | 键 |
|---|---|---|---|
| C-VER-001..004 | "DDBOT 仓库/NapCat 仓库/QQ 版本镜像仓库/GitHub Token(可选)" | 文本框；Token 行右侧挂 68×24"登录获取"钮 | `DDBotRepo/NapCatRepo/QQRepo/GithubToken` |
| C-VER-005 | "登录获取" | Device Flow（§8.2 向导"GitHub 授权（首次使用需登录并创建应用）"，4 步文案+打开 GitHub/确定/取消） | `GithubClientId` |
| C-VER-006 | "安装主目录"+浏览 | 空→四入口强引导 | `ManagerHome` |
| C-VER-007 | "GitHub 镜像"下拉（OwnerDraw 右侧延迟标注，绿<800/黄<2500/红）+ "测速"/"自动选择" | 自动=测全部切最低；ini 存映射值 | `GithubMirror` |
| C-VER-008 | DDBOT/NapCat/QQ 三个版本下拉 | OwnerDrawVariable 折行+右侧日期；DDBOT=最新2 release+CI6 按日期混排；Measure/Draw 同引擎同宽；面板高=内容总高≤半屏 | — |
| C-VER-009 | 变体复选框 "使用 CGO 版(内置FFmpeg)" | 勾=CGO/不勾=CLI；即时落盘 | `DDBotVariant`(默认 cgo) |
| C-VER-010 | "忽略过滤"（qqIgnoreChk） | QQ 下拉全量重填（按 NapCat qqnt.json 过滤的开关） | — |
| C-VER-011 | "安装 DDBOT 更新"/"回滚 DDBOT"/"安装 NapCat 更新"/"回滚 NapCat"/"安装 QQ" 五钮 | 下载(.part 原子/可取消/多镜像)→备份→替换→Hold；回滚=还原备份并启动 | `DDBotVersion/NapCatVersion/DDBotInstalledExe/DDBotBackupKeep=3/NapCatBackupKeep=1` |
| C-VER-012 | "清除已下载内容" | 清 DDMdownload 子目录 | — |
| C-VER-013 | verLabel 多行结果框 "（尚未检查更新）" | 检查结果三行+真实数字口径 | — |
| C-VER-014 | "保存并同步"/"开机自动启动管理器（计划任务）"/页底提示"保存后立即生效：写入同目录 ddbot-manager.ini，并同步 DDBOT 的掉线通知配置" | 公共尾（=C-CFG-011/017/018 同一钮，Beta 嵌入后全页共享） | — |
5.6 机器人订阅页（tp5，SubsPage.Build）：
| ID | 控件(字面) | 行为 | 键 |
|---|---|---|---|
| C-SUB-001 | 顶部引导 "① 连接 NapCat 与 DDBOT：同机保持默认地址，端口须一致。② 选择直播平台，按提示登录并在 QQ 中发送订阅指令。" | — | — |
| C-SUB-002..005 | "① NapCat WS 地址"/"② DDBOT WS 地址"/"③ DDBOT WS 令牌"(留空=不校验)/"④ NapCat 令牌" | 四输入框；改动即时校验 | `NapCatWsUrl/DDBotWsAddr/DDBotWsToken/NapCatWsToken` |
| C-SUB-006 | "连接到 DDBOT（自动配置 NapCat）" | 双写 NapCat onebot11 json+DDBOT yaml websocket 段+端口一致性；失败中文原因不假成功 | — |
| C-SUB-007 | "恢复默认配置" | 四框重置（ws/addr 默认、令牌清空）并落盘 | — |
| C-SUB-008 | 平台订阅分组 "平台订阅（DDBOT 命令均以 / 开头，私聊机器人或群内 @机器人 发送）" | 7 平台卡：B站/微博/推特/YouTube/虎牙/斗鱼/acfun（推特卡合并 TwitCasting） | — |
| C-SUB-009 | 每卡状态灯 `PlatformIndicator_<名>` | 绿=已配置/红=停用 | — |
| C-SUB-010 | 每卡"配置"钮 | 打开平台对话框（B站/微博=QrPopup 扫码；推特+TwitCasting 合并对话框；YouTube 提示需代理；虎牙/斗鱼/acfun 给指令）；已配置显示"查看用法" | — |
| C-SUB-011 | 平台设置页"清除登录"（ClearPlatformLogin，136×32） | 确认文案"清除 xx 本地登录并重启 DDBOT？其他设置及已有订阅会保留。"→ClearLogin | — |
| C-SUB-012 | "部署教程（小白引导）" | 五步引导窗"DDBOT 部署教程（跟着点，一步到位）" | — |

## 6. 通知与后台行为

6.1 组件监测：MonitorLoop 后台线程 5s 周期采样（进程/状态行/WS 连接），UI 定时器只贴字符串；botTimer(5s, `BotCheckSec`) 负责保活拉起（受 InstallInProgress/Hold/自动拉起开关三重门控）。
6.2 掉线通知：NapCat 被踢→bot_offline 模板（主=本地中继 465/587/25 容错，备=luckycola）；进程消失/二维码变化=管理器侧通知，**两组独立冷却**（崩溃 15min 冷却；二维码 `QrNotifyCoolMin`=30min；掉线模板冷却 `OfflineCoolMin` 由 online 模板 setCooldown 解除）。发送结果落 `offline_notify.log`，标题带来源前缀；中文文案语义与日志一致。
6.3 三种"在线"证据严格区分（Codex 审查修正，不得混写）：
- **机器人 ONLINE**：NapCat 官方登录状态判定（本轮定版证据源）——QQ 已登录且 NapCat 处于登录完成态；用于 QQ 回填与教程推进。
- **平台登录成功**：B 站=SESSDATA+bili_jct 两字段齐备且**本轮**有效（qrlogin 写入+真实成功事件）；微博同理。
- **WS 已连**：NapCat→DDBOT 的 15630 回环 ESTABLISHED（2s 缓存）——只证明管道通，**不等于**登录成功，单独存在不得推进教程。
SCANNED（已扫码待手机确认）不属于任何一种成功。
6.4 自动恢复：NapCat 退避恢复与 QR 恢复（180s 冷却）两条路，均先 WS 注入再重启；DDBOT 更新后 Hold 保持关闭直到手动重启或检测到运行。

## 7. 新手教程状态机（Onboarding）

7.1 Step 枚举（Onboarding.cs:20）与 **flag 数字表（FlagOf 源码现状，键 `TutorialStep`，0=未运行）**：
| flag | Step | 含义/进入条件 | 完成条件 |
|---|---|---|---|
| 0 | Idle/Done | 未运行；显式退出/正常完成写 0 | — |
| 1 | AskHave | 首启询问弹出即落盘（Onboarding.cs:204 注释：直接赋值路径也落盘） | 是→flag9；否→手动配置提示 |
| 9 | N_Login | 第1步 Token 登录（独立 flag：恢复时能回到有气泡的步骤） | Token 落盘 |
| 2 | N_Check | 第2步 检查更新 | 版本列表出现 |
| 3 | N_InstallDD | 第3步 装 DDBOT | ini `DDBotVersion/InstalledVariant` 变化（快照+任务双通道） |
| 4 | N_InstallNap | 第4步 装 NapCat | ini `NapCatVersion` 变化 |
| 5 | N_Qr | 第5步 扫码登录机器人QQ | 真实登录成功（§9.1） |
| 6 | Connect | 连接配置 | qrlogin 写入→自动重启一次 |
| 7 | V_Detect | 重新检测路径（V_Detect 域含教程接管停止） | 路径有效→后台停止旧实例→进 Connect |
| 8 | Owner | 认主 | 点【我已完成认主】→最终指令窗 |
`Onboarded`（老用户不再首启询问）、`TutorialStep`（进度 flag）、`Active`（教程会话在途）三者职责分开【R07 已定】；主页【新手教程】钮按 flag≠0 走"返回教程"恢复、flag=0 走"重新开始"（AskHave），两语义不得混同【Codex 审查修正】。
7.2 进入条件：首启（Onboarded 空）→ AskHave 询问窗（是/否/X 三态：是=进教程；否=手动配置提示；X=视为稍后）；恢复入口=主页【新手教程】钮：flag≠0 → 恢复到对应步骤并重新弹气泡；flag=0 → 重新走 AskHave 并提示"当前没有已启动的教程"【R07 已定】。
7.3 每步气泡：锚定目标控件、显示"第 N 步"文案、可带按钮；进入即 `SaveStepFlag`；离开/退出取消相关异步（轮询/下载回调按代次丢弃）。
7.4 完成条件（按步）：N_Login=Token 落盘；N_Check=版本列表出现；N_InstallDD/N_InstallNap=ini 版本键变化（双通道：任务观测+快照，防缓存命中观测不到，Onboarding.cs 头注）；N_Qr=真实登录成功（§9）；V_Detect=路径有效→后台停止旧实例（单飞+代次，§12）→Connect；Connect=qrlogin 写入→自动重启一次（RestartDDBotSafe，单飞）；Owner=用户点【我已完成认主】（X=稍后再说不结束）→ 最终指令窗 → Finish（flag=0，Onboarded=1）。
7.5 拦截规则（BlockFilter）：教程期间拦截非目标控件鼠标按下；N_Qr/Owner 为自由导航步不拦；目标控件及其覆盖层、气泡、【退出教程】放行；Owner 步放行【重启 DDBOT】。错页提示="请回到『xx』页继续完成新手教程，或点击左侧【退出教程】结束引导"，主页日志去重节流（AUTO-R04-001/002）。
7.6 R01–R12 追踪：全部 12 条按 `docs/superpowers/plans/2026-10-21-beta-onboarding-qr.md` 原文为需求源；当前覆盖与未证见夜轮回执 §三/§九（R01 SMTP 直接用例、R03 真实拉起、完整主窗原生链 = 未证项）。

## 8. 弹窗目录

8.1 首启询问（AskHave）：居中小窗，是/否；EnterModal/ExitModal 互斥体系（`SuppressDialogs` 只在回归宿主置真）。
8.2 Device Flow 用户码窗（Main.ShowDeviceCodeWindow，可持有引用非阻塞）：显示用户码+复制+步骤说明；成功（Token 落盘）自动关；迟到 code 不重弹（AUTO-OQR-010/012）；保存失败关窗不残留（011）；client_id 无效 404→回弹向导；15 分钟超时、slow_down 退避。Token/用户码不入日志。
8.3 二维码窗（QrPopup）：NapCat/B站/微博共用；刷新二维码/过期文案"当前二维码已失效，请点击刷新二维码重新扫码登录机器人QQ"/等待态；已扫码待确认提示；真实成功→自动关+收尾（R07/R08/R11）；刷新走 NapCat 官方接口优先，失败才受控重启该目录 NapCat 一次（AUTO-HTTP-001..004）。
8.4 认主窗（"新手教程 - 认主"）：430×230 FixedDialog TopMost；复制指令/我已完成认主；X=稍后再说（ownerDismissed，不重复弹，可从主页重进）；完成→最终指令窗。
8.5 最终指令窗（SubsPage.ShowCmd）：展示 B 竇指令速查 + 底部两个开关钮【NapCat自动拉起：开/关】【DDBOT自动拉起：开/关】（ToggleAutoPull：落盘失败回滚显示并中文提示，AUTO-R12-001..004）；关闭=教程完成。
8.6 YAML 格式修复询问（R6 InstallYamlRepairConfirm）：缩进损坏→询问局部修复→备份/原子写/复检；歧义/拒绝=中止启动不改文件（AUTO-YML-005..008）。
8.7 其余：安装确认/备份说明、删除确认、下载失败（QQ 全渠道失败复制直链+提示迅雷）、测试注入成功说明（含冷却重置提示）。全部中文、可 Esc/取消（除流程必要模态），互斥经 EnterModal/ExitModal 体系。

## 9. 登录与在线判定语义【已定，R07/R09】

9.1 判据链（严格递进，缺一不可）：二维码文件出现（带 mtime 基线区分旧码）→ SCANNED（已扫码待手机确认）→ **ONLINE**（DDBOT 日志 "Bot online"/WS 15630 回环 ESTABLISHED，2s 缓存）。仅"进程存在/码文件消失/旧日志账号/配置段存在"不得判成功。
9.2 NapCat QQ 号回填（R09）：ONLINE 后从 NapCat API 取号→5-12 位数字校验→与会话匹配→写 `NapCatQQ`+同步组件路径页；失败退避 15s 可重试；写失败回滚内存并退避；掉线后旧会话回调按代次丢弃（AUTO-SES-001..006）。
9.3 快速登录：无 qrcode.png 且真实 ONLINE 也回填（AUTO-SES-001）；N_Qr 步快速登录无码推进（AUTO-FLOW-007）。
9.4 B站成功闭环：两字段 SESSDATA+bili_jct 齐备且**本轮**有效（会话代次隔离）→ 先关二维码窗再认主；旧 Cookie/单字段/过期/旧回调/其他平台成功/码文件还在=不假成功不误关（AUTO-R11-001..005、AUTO-OL-001..004）。
9.5 刷新/取消：每次刷新/关窗推进会话代次；服务端延迟 3s 仍成功（15s 超时）；restarting 返回明确原因；防并发（AUTO-HTTP-001..004）。

## 10. 配置键目录

10.1 ini 键（Defaults 全表，Util.cs:446-489，共 55 键）：组件路径 `DDBotDir/NapCatDir/DDScrDir`；QQ `NapCatQQ`；自动拉起 `NapCatAutoRestart/DDBotAutoPull/DDScrAutoPull`（默认全 0【R12】）+ `NapCatMaxRecover=5`；WS `DDBotWsAddr=127.0.0.1:15630/DDBotWsToken/NapCatWsUrl=ws://127.0.0.1:15630`；`InjectOffline=0/QrPngPath`；DD_Screen `DDScrUrls=http://127.0.0.1:5000/DDScrChrome`；邮件 `MailFrom/MailFromName=DDBOT 通知/SmtpHost=smtp.163.com/SmtpUser/SmtpPass/SmtpPorts=465,587,25/NotifyTo`；中继 `RelayPort=8787`；轮询 `BotCheckSec=5`；冷却 `QrNotifyCoolMin=30/OfflineCoolMin=15m`；备用 `ColaUid/ColaAppKey`；日志 `LogLines=200`；`AutoStart=0/Migrated`；仓库 `DDBotRepo=cnxysoft/DDBOT-WSa/NapCatRepo=NapNeko/NapCatQQ/QQRepo=Rodert/qq-versions`；网络 `GithubMirror=https://gh-proxy.com//GithubToken/GithubClientId`；`ManagerHome`；版本 `DDBotVersion/NapCatVersion/DDBotVariant=cgo/DDBotInstalledVariant/DDBotBackupVersion/NapCatBackupVersion/DDBotInstalledExe`；备份 `DDBotBackupKeep=3/NapCatBackupKeep=1`；显示 `DDBotShowCount=5/NapCatShowCount=5/QQShowCount=5`。保存时机：设置页【保存并同步】+ 各开关即时落盘（开关类）；原子性：临时文件+替换，失败回滚显示（R12）。
10.2 application.yaml（DDBOT 侧，只写已知段）：段落存在即启用；`bilibili{SESSDATA,bili_jct,qrlogin,interval}`、`weibo{sub,qrlogin,interval}`、`twitter{...}`、`websocket` 段；注释/缩进/换行/编码保留；停用=整段注释包裹（`# ddmanager-disabled: <段>`）。预检状态机 Valid/Repairable/Ambiguous→Pass/AskRepair/Abort（AUTO-YML-001..017）。
10.3 notify.conf（DDBOT 根目录，由管理器生成）：`relay_port/notify_to/smtp_*/cd_offline/test_mode` 等 7+ 键，模板以 findReadLine 消费；非法冷却回落 15m（AUTO-CFG-002）。
10.4 NapCat 侧：`config/onebot11_*.json` websocketClients 文本级替换（保其余字段，AUTO-WSC-001..007）；`config/webui.json` 运行时读 token（不写死）。

## 11. 进程归属与停止安全【已定，R9/R10】

11.1 唯一定罪入口 `Util.IsOwnedByDir(dir, exePath, cmdLine)`：① exe 路径规范化后严格位于配置目录下；或 ② 命令行**可证明启动链**（cmd `/c|/k` 直接执行/call/start "标题"+"脚本"/双击 bat 嵌套引号）目标为目录内真实存在的 .bat/.cmd/.exe。根相对 `\path`/盘符相对 `C:foo`/相对路径一律拒绝（不得借管理器 CWD/盘符推断）；仅提及/读取/作为参数不归属。
11.2 身份核验：PID+exe+命令行+启动时间四重；StartTime 读不到=身份不完整=保守跳过。`StopProcessGraceful`：**一切副作用（含 CloseMainWindow）前**复检同一实例；有窗先 WM_CLOSE 等待（≤3000ms），超时且仍是同实例才 Kill。
11.3 停止入口统一：NotifyDetect/RestartDDBotSafe/RestartNapCatSafe/安装前置全部走 StopOwnedDDBot/StopOwnedNapCat(Launchers/Boot)/StopOwnedDdScreenCmds；绝不按名全局杀；无法确认归属只记 PID 与原因。QQ 进程永不主动杀。
11.4 UI 线程纪律：耗时停止/启动全部后台化；单飞（Busy CAS）；取消/退出/步骤切换作废代次（TutorialGen 等会话代次模式）；重复点击不排队并行；ABA 旧回调不复活（R9S-011..016 为回归证据）。不确定一律跳过并中文日志。

## 12. 非功能需求

12.1 报错：全部中文、给真实原因（限流/仓库 404/网络原文 L10N）、每个弹窗对应真实原因；不用"未知错误"糊脸。
12.2 性能：WMI/枚举全离场（后台线程）；2GB 内存可跑（exe ~200KB，运行 ~40-80MB）；日志增渲染零视口扰动。
12.3 可观测：UI 日志环形队列 + manager.log 全量落盘 + offline_notify.log + 各目录日志；关键动作（停止/跳过/作废）有日志。
12.4 安全：TLS12 显式启用；Token 仅 HTTPS 官方域（AUTO-SEC）；第三方请求剥 Authorization；下载校验（PK 魔数/MD5/大小/独占探测/.part 原子）；凭据不打印、不提交、不外发。
12.5 数据不污染：绝不写用户 yaml 无关节节、绝不删码（保留区分新旧）、备份份数上限、缓存可清。

## 13. 验收矩阵（摘要；全量用例库=tests/，计数 172）

证据四类：**A 自动**（run-tests.ps1 宿主）/ **B 受控原生**（真实控件+受控接口，uiOnly 标注）/ **C 完整启动**（真实 exe 按绝对路径+身份链）/ **D 真人**。每条验收=前置+动作+观察+失败/取消/并发/持久化维度。

| 验收组 | 代表 ID | 覆盖 | 证据类 |
|---|---|---|---|
| 日志/解压/配置 | AUTO-LOG-001..006, ZIP-001..011, CFG-001..006 | A |
| 网络/模板/IO/安全 | AUTO-NET/TPL/IO/SEC/START | A |
| 安装备份回滚 | AUTO-INS-001..014 | A |
| 下载 | AUTO-DWN-001..005 | A |
| 版本 UI/Gui | AUTO-VER/GUI/DWN-005 | A |
| Device Flow/授权 | AUTO-AUT/JOB-001..006 | A |
| WS/登录/订阅 | AUTO-WSC/LOGIN-001..007 | A |
| 教程/二维码/YAML | AUTO-OQR-001..012, YML-001..017 | A |
| 会话/开关/模态 | AUTO-SES/R12/R11/R07/R04/OL/FLOW | A |
| 停止归属/单飞/代次 | AUTO-OWN/R9E-001..005/R9S-001..016 | A+B |
| 头像/主窗布局 | AUTO-AVATAR/UI-001..005 | A+B |
| 落盘安装回滚实机 | InstallLandingProbe 18/18 | B |
| 完整主窗原生走查 | R01/R03/R04/R07/R02/R11/R12 真机链 | **C 未证（留独立验收）** |
| 真人扫码/邮件 | B站/微博/SMTP 实发 | **D 未证（人工）** |

实施顺序建议（agent 从零复建）：① Util/Net/BotConfig 基础层+A 组基础用例 ② Versions 下载安装 ③ Main 主窗/托盘/保活 ④ ConfigForm 五页 ⑤ SubsPage ⑥ Onboarding 状态机 ⑦ 停止归属与单飞/代次 ⑧ 原生走查与真人项。完成定义=全部 A/B 绿 + C 项逐条截图证据 + D 项人工签认；不以旧 PASS 自证。

## 14. 待定项清单（不许编造）

1. 头像选择/休息态的 ini 键名与持久化格式【待定，建议 `AvatarIndex`】。
2. 教程 flag 中间步骤（N_Login..N_InstallNap）的数字映射值【待定，以 SaveStepFlag 现状为准】。
3. 逐控件像素坐标（BuildUi 约 1500 行未逐一摘录）【待定，以 JSON source 行号现场核对】。
4. 主窗"错误页/告警条"的完整规则（状态卡告警来源）【现状部分覆盖，建议补规格】。
5. 125% DPI 实机表现【待人工】。
6. R01 SMTP 直接用例、R03 真实拉起、完整主窗原生走查【未证，见 §13】。

