# DDBOT 管理器 Beta — 完整产品需求书（v2.2）

> Codex 独立复审补记（2026-10-24 03:35）：本文是产品需求与逐控件实现规格，不是全部产品功能已通过的证明。文档源提交 7be58a5；文档结构与配置/布局自检 24 PASS，260 控件、20 必填字段、97 验收条目。最新产品精确候选 854fbc5 已独立回归 179/179、安装/回滚通过；R13 离线无码不推进和在线推进双向专项通过。正文保留 bd0/95 等带日期历史候选证据以便追溯，当前结论以 beta-delivery-20261024.md 为准。完整原生教程全路径、真人平台扫码与真实邮件仍有未验项，未宣称无 bug。

- 文档版本：2026-10-24 **v2.2**（最终内容更正版；实际时间以本机时钟为准，本日截止时点不变）。起草：Zcode / GLM-5.3-Flash；Task：beta-complete-requirements-docs-session；需求结构与复审：Codex。v2.0（0060e76）按 9 个产品源文件逐行重写；v2.1 依复审意见修正二维码独立性/非模态引导；v2.2 依 `D:/Desktop/DDManager/docs/zcode-beta-docs-final-corrections-20261024.md` 修正"无码快速登录"规范错误（必须当前 ONLINE）、撤销无授权的"现状即定版"、同步候选 bd0c08a（外部看图窗自动关闭整体移除/气泡收尾已修 3PASS）、必填字段数按实际清点为 20。
- 证据基线：worktree `C:/Users/Xinky/.codex/worktrees/beta-requirements/DDManager`，文档提交链 0060e76→db448db（正文行号引用基线=产品码 8b59516）；**只读**核对原调试候选：`95ede33`（176/176）→ `bd0c08a`（气泡收尾看门狗已修+受控原生 3PASS、外部看图窗自动关闭**整体移除**；套件 177/177 见转发摘要 `C:/Users/Xinky/.codex/worktrees/ddmanager-zcode/DDManager/docs/product-change-summary-20261025.md`）。**R13（无码不推进）修复进行中**：exact bd0 实测 1 FAIL（OnlineOverride=false 仍 N_Qr→Connect，证据 `D:/Desktop/DDManager/docs/evidence/20261024-codex-noqr-offline-0314/results.json`）——本文按规范目标书写，不把该 bug 当已定实现。本会话只修改本文档三件套与自检脚本/报告，不改产品代码/构建脚本，不运行用户程序，不推送。
- 源码参考基线（9 个产品文件，全部逐行读取）：`DDBOT管理器Beta/` 下 `Main.cs`(2627 行)、`ConfigForm.cs`(1775)、`Onboarding.cs`(1489)、`Util.cs`(2710)、`Versions.cs`(1632)、`BotConfig.cs`(1326)、`SubsPage.cs`(752)、`Net.cs`(852)、`Templates.cs`(126)，另参照 `build.bat`、`avatars/`4 张 PNG、`tests/` 回归套件与需求源 `docs/superpowers/plans/2026-10-21-beta-onboarding-qr.md`（R01–R12 用户定版原文）。95ede33 新增语义按符号名定位（`Main.cs 95ede33: DemoteQrPopups` 等），行号以最终回执为准。JSON 每条记录的 `source` 字段给出文件与行号区间。
- 证据分级（贯穿全文）：**【已定】**=用户明确定版（R01–R12、历轮反馈，含 2026-10-24 二维码独立性/非模态引导定版）；**【现状】**=基线源码实际行为（附行号）；**【当前候选】**=95ede33 已实现待回执确认；**【当前候选·未验缺陷】**=候选已写但审查未通过/回执未证，规范目标单列；**【建议】**=合理设计待确认；**【待人工】**=需真人/真机验证；**【缺陷未验收】**=已知问题不得当需求。
- 配套文件：`ddbot-manager-beta-controls-20261024.json`（逐控件机器可读目录，与本文件控件编号一一对应）、`ddbot-manager-beta-requirements-20261024.html`（同内容可读版，含目录/搜索/打印）。自检报告与可复现自检脚本：`ddbot-manager-beta-requirements-20261024-selfcheck.md` / `.py`（随文档交付，仅读源码与三份交付物）。
- 阅读说明：正文面向两类读者——**人类第一次阅读**（按章节顺序即是产品全貌）与 **agent 无源码重建**（每章给出可执行坐标/公式/文案/验收，关键决定不依赖"看源码补齐"）。终端用户流程不含任何研发工具规则；代码引用只出现在溯源标注与附录。

## 1. 产品定位与约束

### 1.1 一句话定位

面向"零编程经验小白用户"的 DDBOT（QQ 直播订阅机器人）保活管理器：托盘常驻、掉线邮件通知、组件一键安装/回滚/保活、扫码登录引导、平台订阅配置，全部使用 Windows 内置依赖，单 exe 便携运行。

### 1.2 用户画像【已定】

- Windows 小白：不懂命令行，看到英文报错会慌；要求每个弹窗都对应真实原因、全中文。
- 可能同时安装多套 DDBOT/NapCat（管理器绝不能按进程名误杀另一套安装）。
- QQ 大号自己聊天用、机器人小号挂机；扫码登录一律引导用小号。
- 目标生产机：Windows Server 2022、2GB 内存、磁盘余量约 20G；不允许任何需安装的依赖。

### 1.3 硬约束【已定】

1. 零额外运行依赖：.NET Framework 4.x（系统内置 csc 可重建）+ Windows 内置组件；构建命令 `build.bat`（csc.exe /target:winexe，嵌入 4 张头像资源，输出 `DDBOTManagerBeta.exe`）。
2. C#5 语法（不换技术栈）；单 exe；UTF-8（带 BOM）源码 `/codepage:65001` 编译。
3. 全中文界面与报错；英文异常经 `Util.L10N` 映射（Util.cs:1739-1748）。
4. 隐私红线：不含任何真实凭据；ini/Token/Cookie 不入 Git、不打印日志、不发未知服务；发布版 Client ID 可内嵌（非机密，Util.cs:18-25 Distribution.DefaultGithubClientId）。

### 1.4 范围

本文档仅覆盖 **Beta**（`DDBOT管理器Beta/`，ALAS 式一体深色窗）。正式版（`DDbot管理器/` 旧式窗体）与桌面旧安装不作为本产品设计依据。与正式版的布局差异点：Beta 无边框自绘标题栏 + 左侧导航 + ConfigForm 整窗嵌入（页签头隐藏）；旧版顶部 TabControl 头在 Beta 中不可见。

### 1.5 全局导航图

主窗 = 标题栏（48px）+ 左侧导航（172px）+ 内容区（主页或嵌入的设置页）。导航项与目标（Main.cs:212-213）：

```
┌──────────────────────────────────────────────────────────────┐
│ 标题栏 48px：[头像42] DDBOT 管理器 ●状态文字   [─][□][✕]      │
├──────────┬───────────────────────────────────────────────────┤
│ 侧栏172px│  内容区 788×652（960×700 客户区基准）              │
│ 主页     │  ├ 主页 homePanel（卡片式：状态/服务器/日志/按钮）  │
│ 组件路径 │  └ 设置嵌入 cfgPanel：ConfigForm 整窗，页签头隐藏   │
│ 邮件凭据 │     页签顺序=组件路径/邮件凭据/备用通道与模板/       │
│ 备用通道 │       机器人订阅/版本更新（ConfigForm.cs:82-86）    │
│ 机器人订阅│                                                   │
│ 版本更新 │                                                   │
│ …底部：  │                                                   │
│ 返回教程 │                                                   │
│ 退出教程 │                                                   │
│ 退出管理器│                                                  │
└──────────┴───────────────────────────────────────────────────┘
```

### 1.6 全生命周期主线【已定 R01-R12】

```
首次启动（ini 无 Onboarded）
  → 首启询问「你是否为第一次使用」：是 / 否 / 切换到文字描述版
    ├ 是 → 追问「是否已拥有 DDBOT 和 NapCat」
    │    ├ 是（已有组件）→ 教程 V_Detect（组件路径页重新检测）
    │    └ 否（没有组件）→ 教程 N_Login → N_Check → N_InstallDD → N_InstallNap → N_Qr
    ├ 否 → 手动配置提示（仅路径缺失时；SMTP 永远可选，不参与判断）
    ├ 切换到文字描述版 → 部署教程窗（Guide.Show）→ 询问结束（不进交互教程）
    └ X/Esc → 仅结束询问（不进教程、不弹配置提示）
交互教程（Step 状态机，flag 数字表见 §12.2）
  V_Detect → Connect → Owner → 最终指令窗（完成 flag=0）
  N_Login → N_Check → N_InstallDD → N_InstallNap → N_Qr → Connect → Owner → 完成
日常运行：托盘常驻 + 保活（自动拉起可配，默认全关）+ 掉线/扫码邮件 + 版本更新（备份/回滚）
```

### 1.7 模块职责（agent 从零复建的分工表）

| 模块 | 文件 | 职责 |
|---|---|---|
| 入口/主窗 | Main.cs | 单实例 Mutex、crash.log、主窗构建、托盘、监控线程、保活定时器、重启入口、通知、测试注入、Device Flow 用户码窗、二维码弹窗调度 |
| 设置页 | ConfigForm.cs | 五个页签内容、保存链路、镜像测速、版本下拉自绘、Device Flow 向导、下载进度面板、教程气泡/遮罩挖洞 |
| 教程 | Onboarding.cs | Step 状态机、StepFlag 持久化、点击拦截、分层遮罩、每步气泡、轮询推进、认主/最终指令窗 |
| 配置读写 | BotConfig.cs | application.yaml 段落读写/预检/修复/备份、NapCat onebot11 json 写入、QrPopup 二维码窗 |
| 订阅页 | SubsPage.cs | WS 连接配置、7 平台卡、平台对话框、命令速查窗、部署教程窗 |
| 版本 | Versions.cs | 检查更新（DDBOT/NapCat/QQ 多源）、下载、安装、回滚、QQ 兼容探针、FFmpeg 检查 |
| 网络 | Net.cs | 流式下载、GitHub API 容错、镜像测速、SMTP 465/587/25 中继、WS 注入、Device Flow |
| 工具 | Util.cs | ini、路径发现、自启、快捷方式、日志、备份、进程归属停止、启动安全 |
| 模板 | Templates.cs | 内嵌掉线(v6.1)/上线(v1) Go 模板常量 |

## 2. 全局设计基准【现状】

### 2.1 窗体与 DPI

- 设计基准 **100% DPI**；主窗 `ClientSize 960×700`、`MinimumSize 940×680`、无边框 `FormBorderStyle.None`、`MaximizedBounds=屏幕工作区`（最大化不盖任务栏）、`StartPosition=Manual (80,40)`（Main.cs:232-239）。
- 未声明 PerMonitorV2；125% 以上 DPI 为系统位图放大【现状】【待人工：高 DPI 实机走查】。
- 无边框窗边缘拉伸：WM_NCHITTEST 把 8px 边缘判成 HTLEFT/HTRIGHT/HTTOP/HTBOTTOM 及四角（Main.cs:663-684）。
- 非前台首击直达控件：WM_MOUSEACTIVATE 返回 MA_ACTIVATE(1)，修复"从其他窗口切回时侧栏要连点两下"（Main.cs:658-662）。

### 2.2 色板（ALAS 真值，Main.cs:216-227）

| Token | 值 | 用途 |
|---|---|---|
| Back | #36393F | 主内容区 |
| NavBack | #202225 | 标题栏/侧栏 |
| NavHover | #40444B | hover 与分隔线 |
| Card | #2F3136 | 卡片/菜单/按钮底 |
| Deep | #292B30 | 输入框/日志底 |
| Line | #40444B | 按钮描边 |
| Border | #21262D | 细边界 |
| Accent | #7A77BB | 识别紫（主按钮/气泡描边/进度条） |
| AccentSoft | #9A97D0 | 浅紫（导航选中文字/日期） |
| Fg | #C9D1D9 | 正文 |
| FgDim | #ADB5BD | 次级文字 |
| Danger | #D6645A | 危险动作（✕/停止下载/退出管理器） |

### 2.3 字体【现状】

标题 Logo "Microsoft YaHei UI" 11 Bold；导航/退出按钮 YaHei UI 10；卡片标题 YaHei UI 10.5（正常字重）；主页按钮/状态文本 YaHei UI 9.5/9.75；全部输入框 Consolas 9；设置页小按钮与提示 "Microsoft Sans Serif" 8。

### 2.4 主题实现【现状】

- 窗口级：DwmSetWindowAttribute(20/19) 声明暗色（Util.cs:354-363）。
- 控件级：`G.ApplyDarkThemeRecursive` 对每个已建句柄 SetWindowTheme("DarkMode_Explorer")，TextBox/NumericUpDown 追加 "DarkScrollbar"（滚动条/上下箭头暗色，Util.cs:387-407）。Shown 后补一轮；logBox 挂 HandleCreated 每次句柄重建后重应用（Main.cs:454）。
- ConfigForm 嵌入时执行 `Darkify`：TabPage/Panel/GroupBox/Form→Card；TextBox→Deep+无边框；Button→Card+Line 描边（SaveConfigButton 保持 Accent）；ComboBox→Deep+Flat；CheckBox→Flat；NumericUpDown→Deep 并给内部 UpDownEdit 上色；Label→Card 底（ConfigForm.cs:446-504）。
- 下拉弹出列表（ComboLBox）按 owner 句柄定位后 SetWindowTheme 暗色（Util.cs:371-384）。

### 2.5 配置文件

- `ddbot-manager.ini` 与 exe 同目录（G.IniPath=ScriptDir，Util.cs:1016-1020）；UTF-8 **带 BOM** 写入（Util.cs:1049-1059），文件头 3 行注释（含"请勿提交到代码仓库"警示）。
- 读取：按 `键=值` 行解析；忽略空行与 `#`/`;` 注释；**值含 U+FFFD 乱码字符的键一律丢弃**（防毒化 ini 污染文件系统，Util.cs:1022-1047）。
- 首启无 ini：自动生成含占位符的默认文件并记日志（Main.cs:150-155）。

### 2.6 全局运行时纪律

- 单实例：命名 Mutex `Global\DDBOTManagerBeta_SingleInstance`（被拒环境回退 `Local\`），被占时 WaitOne(500ms) 后弹"DDBOT 管理器已在运行。"退出（Main.cs:22-36）。
- 全局异常落 `crash.log`（exe 目录，ThreadException/Unhandled 两通道，Main.cs:39-53）。
- 启动显式 `ServicePointManager.SecurityProtocol = Tls12|Tls11|Tls`，DefaultConnectionLimit=16（Main.cs:54-63）。
- UI 线程纪律：一切耗时操作（停止/启动/下载/SMTP/WMI）后台线程化；UI 定时器只贴字符串与消费投递结果（G.Pending* 队列 + ResLock）。
- 日志：内存环形队列（默认 200 条，键 LogLines）+ 同步落盘 `manager.log`（Beta 优先 exe 目录，与正式版隔离；>2MB 轮转 .old；写失败只提示一次，Util.cs:152-227）。

## 3. 标题栏（C-MW）

标题栏 Panel `titleBar`：Dock 语义上占顶部，实际显式坐标 (0,0,960,48)，锚 Top+Left+Right，背景 NavBack（Main.cs:243-248）。布局图（编号=控件 ID）：

```
┌────────────────────────────────────────────────────────────────────┐
│ [C-MW-001头像] C-MW-007"DDBOT 管理器"  C-MW-008●C-MW-009状态文字    │
│   (8,3,42×42)     (58,13,Autosize)      (230,20)(246,16,148×22)    │
│              [C-MW-002更换形象▾(400,8,110×30)]      [─][□][✕]      │
│                              C-MW-010(W-120) C-MW-011(W-80) C-MW-012(W-40) │
└────────────────────────────────────────────────────────────────────┘
```

| ID | 控件 | 位置尺寸 | 行为契约 |
|---|---|---|---|
| C-MW-001 | 头像 PictureBox（Name=TitleAvatar，AccessibilityName="当前形象，点击更换"） | (8,3,42×42)，Zoom，Cursor=Hand | 点击在头像下方弹出形象菜单（C-MW-003..006）；当前形象随 ini AvatarStyle 恢复 |
| C-MW-002 | 按钮"更换形象 ▾"（Name=ChangeAvatar） | (400,8,110×30)，Flat 无边框，Card 底 | 点击弹出同一形象菜单 |
| C-MW-003 | 形象菜单项"04 白发 · 正常" | ContextMenuStrip | 选择→ApplyAvatar("04-normal",save=true)：载入内嵌资源 DDBOTManager.Avatars.04-normal.png 缩放 80×80，写 ini AvatarStyle 并落盘；落盘失败弹"形象未更换：请检查配置是否可写，或重新获取完整的 Beta 程序。"并回滚显示 |
| C-MW-004 | 形象菜单项"04 白发 · 睡眠" | 同上 | 同上，值 04-night（夜间形态=视觉"休息状态"） |
| C-MW-005 | 形象菜单项"06 红发 · 正常" | 同上 | 同上，值 06-normal |
| C-MW-006 | 形象菜单项"06 红发 · 睡眠" | 同上 | 同上，值 06-night |
| C-MW-007 | 标题文字 "DDBOT 管理器" | (58,13)，AutoSize，YaHei UI 11 Bold | 纯展示 |
| C-MW-008 | 状态圆点 stateDot | (230,20,10×10) | 双组件（DDBOT+NapCat）进程均在跑→绿 #28C878；否则灰 #788291（Main.cs:2567-2574） |
| C-MW-009 | 状态文字 stateText | (246,16,148×22)，YaHei UI 9 | 文案三态："检测组件状态…"（首拍未落）/ "DDBOT / NapCat 进程运行中"（绿）/ "部分组件进程未运行"或"组件未运行"（灰）。数据源=监控线程快照，UI 只贴字符串 |
| C-MW-010 | 最小化钮 "─" | (W−120,0,40×48)，AccessibleName="最小化" | WindowState=Minimized；hover NavHover |
| C-MW-011 | 最大化/还原钮 "□" | (W−80,0,40×48)，AccessibleName="最大化或还原" | Normal↔Maximized 切换（受 MaximizedBounds 约束） |
| C-MW-012 | 关闭钮 "✕" | (W−40,0,40×48)，ForeColor=Danger，AccessibleName="关闭窗口" | 弹"退出 DDBOT 管理器"确认窗（C-DLG-040）：选退出→SafeExit()（关 Device Flow 窗/停中继/停注入 WS/清托盘/刷新托盘区/Application.Exit）；选最小化→Hide()；关掉确认框→不关不藏。三钮锚 Top+Right 随窗缩放 |

行为区 C-MW-013：标题栏空白处（Avatar 与 ─□✕ 之外）MouseDown → ReleaseCapture + SendMessage(WM_NCLBUTTONDOWN, HTCAPTION) 拖动窗口；最大化时禁用拖动；拖动**不得**挂在 ─□✕ 按钮上（否则按钮 Click 被吞，Main.cs:291-304）。Avatar 与其他非按钮子控件同样响应拖动（Picture 除外）。

## 4. 侧栏与导航（C-NAV）

导航面板 `navPanel` (0,48,172,652)，锚 Top+Bottom+Left，背景 NavBack。6 个导航钮 + 3 个底部功能钮：

| ID | 控件 | 位置尺寸 | 行为契约 |
|---|---|---|---|
| C-NAV-001 | 导航钮"主页" | (0,12,172×44)，左对齐，内边距 22，YaHei UI 10 | NavSelect(0)：显示 homePanel、隐藏 cfgPanel；通知教程 OnNavigate("主页") |
| C-NAV-002 | 导航钮"组件路径" | (0,58,172×44) | 切到嵌入页签"组件路径"（NavPages 映射，ConfigForm.SelectTab） |
| C-NAV-003 | 导航钮"邮件凭据" | (0,104,172×44) | 切到"邮件凭据" |
| C-NAV-004 | 导航钮"备用通道" | (0,150,172×44) | 切到"备用通道与模板"（注意：导航文案与页签名不同，映射表 NavPages） |
| C-NAV-005 | 导航钮"机器人订阅" | (0,196,172×44) | 切到"机器人订阅" |
| C-NAV-006 | 导航钮"版本更新" | (0,242,172×44) | 切到"版本更新" |
| C-NAV-101 | 按钮"退出教程" | (0,H−88,172×44)，锚 Bottom+Left | 仅教程进行中可见（Onboarding.Active）；点击 Onboarding.ExitTutorial()（flag 置 0、清遮罩/拦截/轮询、Onboarded=1）并回主页。**永不屏蔽**（BlockFilter 白名单） |
| C-NAV-102 | 按钮"返回教程" | (0,H−132,172×44)，锚 Bottom+Left | 仅 ini TutorialStep≠0 时可见（R07）；点击 Onboarding.ResumeTutorial()：flag=0→兜底提示"当前没有已启动的教程。可点主页【新手教程】重新开始。"；非法值→警告并回落起始步；合法→EnterStep 恢复对应步骤与气泡 |
| C-NAV-103 | 按钮"退出管理器" | (0,H−44,172×44)，ForeColor=Danger | 确认框"确定退出？中继和保活都会停止！"（Yes/No）→SafeExit() |

导航交互样式【现状】：底色恒 NavBack，hover→NavHover；选中项文字 AccentSoft 且左侧绘制 3px 紫条（按钮 Paint）；AccessibleDescription="当前页面"/"切换到X"。教程期间导航点击受 BlockFilter 约束（N_Qr/Owner 两步自由导航，其余步骤拦截并 toast 提示，见 §12.7）。

## 5. 主页（C-HOME）与托盘（C-TRAY）

主页 homePanel Dock Fill（内容区 788×652 基准）。三张卡片 + 两排功能按钮 + 一排小按钮；窗口缩放由 layoutHome 重排（Main.cs:554-570）：卡片高 200；按钮区 actionY=ClientHeight−104；两排按钮各高 36、行距 44，每排 4 个等宽 (width−36)/4、第 4 个拉伸占余宽。

```
┌─组件状态卡 C-HOME-001(16,14,376×200)─┐ ┌─服务器卡 C-HOME-003(400,14,372×200)┐
│ 标题"组件状态" + 分隔线               │ │ 标题"服务器" + 分隔线               │
│ C-HOME-002 状态多行文本(18,60)        │ │ C-HOME-004 CPU/内存/磁盘(18,60)     │
└──────────────────────────────────────┘ └────────────────────────────────────┘
┌─运行日志卡 C-HOME-005(16,226,756×310)──────────────────────────────────────┐
│ 标题"运行日志"  [C-HOME-015新手教程][C-HOME-016刷新状态][C-HOME-017回到底部] │
│ C-HOME-006 日志框(14,60,728×196，四向锚)            [C-HOME-018测试注入]     │
└────────────────────────────────────────────────────────────────────────────┘
[C-HOME-007 重启DDBOT][C-HOME-008 重启NapCat][C-HOME-009 重启DD_Screen][C-HOME-010 一键重启全部]   ←actionY=548
[C-HOME-011 发测试邮件][C-HOME-012 SMTP诊断][C-HOME-013 关闭/开启中继][C-HOME-014 停止下载]        ←592
```

| ID | 控件 | 位置/样式 | 行为契约（成功/失败/取消） |
|---|---|---|---|
| C-HOME-001 | 组件状态卡（Name=ComponentCard） | (16,14,376×200)，Card 底 | 容器：标题"组件状态"(16,14) + 分隔线 (16,48,1px Line) |
| C-HOME-002 | 状态多行文本 statusLabel | 卡内 (18,60)，随卡宽-36、高 128，YaHei UI 9.75 | 内容 6 行：DDBOT/NapCat/DD_Screen 三行状态（"[OK] DDBOT (PID n)" / "[..] DDBOT 未运行"，DDBOT 行尾附加构建信息"yyyy-MM-dd HH:mm·cgo/cli"，NapCat 行尾附加"v版本号"）；"[中继] OK 8787 已发N封"或"[中继] X 已关闭"；"拉起: N次 距上次: X天X时X分"；"更新: HH:mm:ss"。数据=监控线程 5s 快照；状态定时器 2s 贴字符串 |
| C-HOME-003 | 服务器卡（Name=ServerCard） | (400,14,372×200) | 容器：标题"服务器"+分隔线 |
| C-HOME-004 | 服务器信息 serverLabel | 卡内 (18,60,336×128) | CPU%（Win32_Processor.LoadPercentage）、内存"已用/总 GB (百分比)"、各固定磁盘"已用/总 GB (百分比)"；获取失败行显示"CPU: 获取失败"等；数据源=监控线程 WMI（后台），UI 零查询 |
| C-HOME-005 | 日志卡（Name=LogCard） | (16,226,756×310)（layoutHome 动态=max(180,actionY−238)） | 容器 |
| C-HOME-006 | 日志框 logBox | 卡内 (14,60,728×196)，锚四向，Consolas 9，WordWrap，只读，Deep 底 | 增量渲染：贴底跟随（EM_LINESCROLL 大值钳底）、中间视口钉住（绝对滚动=回顶+下滚 first 行，二次兜底）、队列裁剪位移按逻辑行校正（Main.cs:766-851）；UI 队列 LogLines(默认200) 条；完整日志落 manager.log |
| C-HOME-007 | 按钮"重启 DDBOT" | FlatBtn，(16,548,180×36)（行1第1），Card 底+Line 描边 | RestartDDBotSafe()：Busy 单飞（重复点击记日志忽略）；Hold 解除；后台停止本目录确知归属实例（跳过数记日志）→睡 2s→StartDDBot()（YAML 预检→启动→3s 验证）；完成后刷新托盘区 |
| C-HOME-008 | 按钮"重启 NapCat" | (208,548,180×36) | RestartNapCatSafe()：隔离模式直接跳过；未配置目录记日志；Busy 单飞；静默 240s（防误报崩溃邮件）；Net.StopOfflineWS→停止归属启动窗→睡 3s→清理孤儿 boot→睡 1s→StartNapCatChecked（QQ 前置检测/quickLogin.bat 生成/启动/30s 轮询验证，14s 时提示"QQ 冷启动可能需要 30 秒以上"） |
| C-HOME-009 | 按钮"重启 DD_Screen" | (400,548,180×36) | RestartDDScreenSafe()：未配置跳过；Busy 单飞；后台清归属残留 cmd→睡 1s→找启动脚本（DD_Screen.bat/start.bat/run.bat/启动.bat，否则直接 exe）→StartDdsProcess（带 URLS/ChromePath 环境变量）→3s 验证 |
| C-HOME-010 | 按钮"一键重启全部" | (592,548,180×36)（拉伸占余宽） | 确认框"确定重启全部组件？(DDBOT + DD_Screen + NapCat)"→依序 RestartDDBotSafe+RestartDDScreenSafe+RestartNapCatSafe+刷新托盘区；取消=无动作 |
| C-HOME-011 | 按钮"发测试邮件" | (16,592,180×36) | 后台经中继发"【测试】DDBOT 通知测试"（GET /send?title=…&text=…，40s 超时）；成功日志"[测试] 结果: {ok:true,port:N} (耗时 X s)"；失败"[测试] 失败 (耗时…): 原因"。用户主动测试功能，测试沙箱内禁发【约束】 |
| C-HOME-012 | 按钮"SMTP 诊断" | (208,592,180×36) | 后台逐端口（SmtpPorts 解析，缺省 465,587,25）真实发诊断邮件：465 走 SslStream 手写会话、其余走 SmtpClient（587=STARTTLS、25=明文）；逐行日志"[诊断] 端口 N : 成功/失败（原因）"；未配置收件人→"[诊断] 未配置收件人，无法发送诊断邮件" |
| C-HOME-013 | 按钮"关闭中继/开启中继" relayBtn | (400,592,180×36) | ToggleRelay：运行中→RelayStop+"邮件中继已手动关闭（模板将自动降级到备用通道）"；未运行→RelayStart(false)，失败"邮件中继开启失败，详见日志"。文案与颜色随状态刷新（运行=Firebrick 文字"关闭中继"，停止=Green"开启中继"） |
| C-HOME-014 | 按钮"停止下载" stopBtn，ForeColor=Danger | (592,592,180×36) | 无进行中下载→日志"当前没有进行中的下载"；否则 G.DlCancel=true+"已请求停止下载，正在等待后台取消并清理临时文件"；下载线程检测后抛"下载已取消"，清理 .part，安装中止 |
| C-HOME-015 | 按钮"新手教程"（即 topBtn 槽位） | 日志卡内 (14,264,96×26) | Onboarding.ResumeOrRestart()：Owner 步且用户曾关认主框→重新弹认主；否则完整重走（清状态/Onboarded 清空/MaybeStart）。教程进行中也可点=重头开始 |
| C-HOME-016 | 按钮"刷新状态" | (118,264,96×26) | UpdateComponentStatus()+UpdateServerStatsNow()（CPU 立即刷新异步） |
| C-HOME-017 | 按钮"回到底部" | (222,264,96×26) | 日志框 SelectionStart=TextLength+ScrollToCaret |
| C-HOME-018 | 按钮"测试注入" | (646,264,96×26)，锚 Bottom+Right | TestInjectOffline()（§16.6：写 test_mode=1→临时 InjectOffline=1→WS 注入 bot_offline→轮询 offline_notify.log 15s→成功/失败弹窗→finally 恢复 conf+断开注入 WS） |
| C-HOME-019 | Toast 浮层 toastLbl | 底部居中（动态宽 min(560,文本+44)，高 34，y=ClientHeight−132），底 #3A3C44 白字 | 教程拦截/错页提示的可见反馈；2200ms 自动消失；仅主窗内 |

### 5.1 托盘（C-TRAY）

| ID | 控件 | 行为契约 |
|---|---|---|
| C-TRAY-001 | NotifyIcon（Icon=系统应用图标，Text="DDBOT 管理器"，动态前缀"… - DDBOT 掉线/已更新，等待手动启动/未配置"≤60 字符） | 双击=ShowStatusWindow（Show+Normal+Activate）；卸载时 Visible=false+Dispose+RefreshTrayArea（WM_PAINT 链清残影） |
| C-TRAY-002 | 菜单"打开主窗口" | 同双击 |
| C-TRAY-003 | 菜单"重启 DDBOT" | 同 C-HOME-007 |
| C-TRAY-004 | 菜单"重启 NapCat" | 同 C-HOME-008 |
| C-TRAY-005 | 菜单"一键重启全部" | 同 C-HOME-010（无二次确认，直接执行） |
| C-TRAY-006 | 菜单"测试邮件" | 同 C-HOME-011 |
| C-TRAY-007 | 菜单"退出管理器" | SafeExit()（无确认，托盘语境视为明确意图） |

（菜单另含两条分隔线：打开主窗口之后、一键重启全部之后。）
## 6. 设置页通用规则（嵌入模式）

设置内容由 ConfigForm 整窗嵌入主窗（cfgPanel Dock Fill，ConfigForm.TopLevel=false；Main.cs:572-588）。嵌入时（ConfigForm.EmbedMode，ConfigForm.cs:415-438）：

- 清除 MinimumSize（原 656×640 会撑爆宿主，裁掉底部保存钮）；TabControl 改 FlatButtons+ItemSize(0,1) 彻底隐藏页签头；整窗 Darkify 深色化；SubsPage.RefreshAll；启动 500ms 下载进度刷新定时器。
- 页签顺序（构造序，即导航映射目标）：**组件路径 → 邮件凭据 → 备用通道与模板 → 机器人订阅 → 版本更新**（ConfigForm.cs:82-86；tp5 在 tp4 之前创建）。

通用规则（全页适用）：

1. **保存模型**：输入框编辑只改内存显示；点页底【保存并同步】才落盘。Save() 流程（ConfigForm.cs:737-770）：收集全部字段 Trim → 必填缺失确认（MailFrom/SmtpUser/SmtpPass/NotifyTo 缺失时弹"以下项未填写，邮件将无法发送：…仍要保存吗？"，选否=中止不落任何键）→ AutoStart/镜像映射/ManagerHome 写入 → Util.SaveCfg()（失败即返回，日志"配置写入失败: 原因"）→ WriteNotifyConf 同步（成功"已同步配置到 <路径>"，失败"notify.conf 同步失败（请确认 DDBOT 目录已配置）"）→ ResolveAllPaths → SetAutoStart → 若中继在运行则重建。
2. **浏览钮**：目录字段弹 FolderBrowserDialog（"选择目录"，允许新建；当前文本存在则定位）；png 字段弹 OpenFileDialog（Filter="PNG 图片|*.png|所有文件|*.*"）。选完写回输入框（未保存状态），**不**触发落盘。模态 owner 必须取顶层窗（FindForm()，嵌入模式修复）。
3. **字段栅格**（AddFields，ConfigForm.cs:646-694）：首行 y=20，行距 32；标签 (20,y,145×24)；输入框 (170,y)：路径类字段（DDBotDir/NapCatDir/DDScrDir/QrPngPath/DDScrUrls）宽 372，其余 300，高 24，Consolas 9；浏览钮 (输入框右+8, y+1, 62×24) 文字"浏览..."。
4. **教程遮罩挖洞**：ctrls 字典登记可作气泡目标的控件（DetectBtn/TokenLoginBtn/CheckUpdateBtn/DdVerCombo/DdVariantChk/InstallDDBotBtn/NapVerCombo/InstallNapCatBtn/ApplyWsBtn）；版本下拉的箭头覆盖件以 Tag=combo 归属，点击拦截时随目标放行。
5. 页底公共件（跨页共享，属设置窗体不属单页）：见 C-CFG-003/004/005。

| ID | 控件 | 位置（设置窗 640×600 客户区基准） | 行为契约 |
|---|---|---|---|
| C-CFG-001 | 设置窗容器（嵌入 cfgPanel） | Dock Fill | 承载 TabControl(8,8,624×512) 与页底公共件；深色化入口 |
| C-CFG-002 | TabControl（页签头隐藏） | (8,8,624×512)，锚四向 | 页切换仅由导航驱动（SelectTab 按 TabPage.Text 匹配；切换后对当前页重应用暗色主题） |
| C-CFG-003 | 按钮"保存并同步"（Name=SaveConfigButton） | (12,558,150×32)，锚 Bottom+Left，Accent 底白字 | 执行 §6 规则 1 全链；成功日志"配置已保存到 <ini 路径>"→"保存并同步完成" |
| C-CFG-004 | 复选框"开机自动启动管理器（计划任务）" autoStartChk | (12,528,300×24)，锚 Bottom+Left | 回填=AutoStart=1；保存时写 AutoStart 并调用 Util.SetAutoStart（Task Scheduler COM：任务名 DDBOTManager，当前用户登录触发，普通权限即可；未勾选且任务不存在=零动作零报错；失败日志含权限引导"请右键以管理员身份运行管理器后再勾选保存"） |
| C-CFG-005 | 提示"保存后立即生效：写入同目录 ddbot-manager.ini，并同步 DDBOT 的掉线通知配置" | (172,558,452×34)，8pt，锚 Bottom+Left | 静态说明 |

## 7. 组件路径页（C-TP1）

页容器=TabPage"组件路径"（页内坐标基准，宽约 608、高约 480；100%DPI）。字段 11 行（AddFields 第一组，ConfigForm.cs:89-101，顺序=源码字面）+ 检测钮 + 提示 + 3 个快捷方式钮（循环展开）。

```
y=20  [DDBOT 目录        ][输入框372][浏览]
y=52  [NapCat 目录       ][输入框372][浏览]
y=84  [DD_Screen 目录    ][输入框372][浏览]
y=116 [二维码文件路径    ][输入框372][浏览(png)]
y=148 [NapCat QQ号       ][输入框300]
y=180 [NapCat自动拉起(1=开)][输入框300]
y=212 [自动重试上限      ][输入框300]
y=244 [DDBOT自动拉起(1=开)][输入框300]
y=276 [DD_Screen拉起(1=开)][输入框300]
y=308 [注入掉线事件(1=开)][输入框300]
y=340 [DD_Screen URLS   ][输入框372]
y=372 [重新检测路径(20,378,150×30)]  [提示(326,378,274×34)]
y=414 [DDBOT 桌面快捷方式][NapCat 桌面快捷方式][DD_Screen 桌面快捷方式]
```

| ID | 控件 | 键 | 默认/校验 | 行为契约 |
|---|---|---|---|---|
| C-TP1-001 | 字段"DDBOT 目录"（标签+输入框 372 宽） | DDBotDir | 默认空；目录判据=含 DDBOT*.exe 且有 application.yaml（TestDDBotDir） | 保存后 ResolveAllPaths 刷新 DDBotExe/ExeName/MonitorDDBotName 与主页版本文本；日志"DDBOT -> <目录>"或"未找到（需在设置中手动指定）" |
| C-TP1-002 | 字段"NapCat 目录" | NapCatDir | 默认空；识别 NapCatWinBootMain.exe | 同上；未找到时提示"掉线监控不可用" |
| C-TP1-003 | 字段"DD_Screen 目录" | DDScrDir | 默认空；识别 DD_Screen.exe | 未找到提示"不启用保活"；另自动补 DDScrChrome=<目录>\chrome-win64\chrome.exe（存在时） |
| C-TP1-004 | 字段"二维码文件路径" | QrPngPath | 默认空；png 浏览 | 为空且 NapCat 目录就绪时自动补 <NapCatDir>\cache\qrcode.png；掉线扫码监控的观察文件 |
| C-TP1-005 | 字段"NapCat QQ号" | NapCatQQ | 默认空；5-12 位纯数字（回填校验同） | quickLogin.bat 固化用；登录成功后 R09 自动回填并同步本框 |
| C-TP1-006 | 字段"NapCat自动拉起(1=开)" | NapCatAutoRestart | 默认 0【R12】 | 1=进程消失退避恢复（10/30/60/120s，上限见下）+扫码恢复（180s 冷却）；读值≠"1"即视为关 |
| C-TP1-007 | 字段"自动重试上限" | NapCatMaxRecover | 默认 5；解析失败或 ≤0 回落 5 | 自动恢复连续失败达到上限→"暂停自动重试，请手动检查"；恢复运行即清零 |
| C-TP1-008 | 字段"DDBOT自动拉起(1=开)" | DDBotAutoPull | 默认 0【R12】 | 1=保活拉起（受 InstallInProgress/Hold 门控）；0=仅提示一次"DDBOT 未运行：自动拉起已关闭…" |
| C-TP1-009 | 字段"DD_Screen拉起(1=开)" | DDScrAutoPull | 默认 0【R12】（标签为短名：原名 145px 列内截断，UIA 实证后改） | 1=保活清理残留窗口并拉起 |
| C-TP1-010 | 字段"注入掉线事件(1=开)" | InjectOffline | 默认 0 | **生产掉线通知功能**：置 1 后 Net.SendOfflineEventViaWS 允许抢占 DDBOT 的 15630 WS 并发 bot_offline 帧（DDBOT 服务端只保留最后一条连接）。非"测试专用开关"【已定，Codex 审查修正】 |
| C-TP1-011 | 字段"DD_Screen URLS" | DDScrUrls | 默认 http://127.0.0.1:5000 | 启动 DD_Screen 时经环境变量 URLS 传入 |
| C-TP1-101 | 浏览钮（DDBOT 目录行右） | — | — | FolderBrowserDialog"选择目录" |
| C-TP1-102 | 浏览钮（NapCat 目录行右） | — | — | 同上 |
| C-TP1-103 | 浏览钮（DD_Screen 目录行右） | — | — | 同上 |
| C-TP1-104 | 浏览钮（二维码路径行右，png） | — | — | OpenFileDialog，Filter="PNG 图片\|*.png\|所有文件\|*.*" |
| C-TP1-201 | 按钮"重新检测路径"（ctrls[DetectBtn]，20,378,150×30） | — | — | 三段式检测：运行进程→有限目录扫描→手动值兜底；Detect 主目录子目录也参与；成功后回填输入框+记日志+QrPngPath/DDScrChrome 自动补全+SaveCfg；教程 V_Detect 步触发 Onboarding.NotifyDetect()（§12.5）；普通模式=纯刷新 |
| C-TP1-202 | 提示"检测顺序：进程 → 目录 → 手动填写\n找不到先启动程序再点重新检测" | — | — | (326,378,274×34) 8pt 静态 |
| C-TP1-301 | 按钮"DDBOT 桌面快捷方式"（20,414,150×30，8pt） | — | — | 读**输入框实时值**（不要求先保存）：目标=GetDDBotExe(输入值)；找不到弹"找不到 DDBOT 的可执行文件/启动脚本，请先在设置里确认路径。"；成功经 WScript.Shell 生成桌面 <名>.lnk 并弹"已创建桌面快捷方式：<路径>" |
| C-TP1-302 | 按钮"NapCat 桌面快捷方式"（178,414,150×30） | — | — | 目标=quickLogin.bat（点按时由 EnsureQuickLoginBat 生成：call 官方 launcher + 位置参数 QQ 号；QQ 号为空则生成无号版=双击弹二维码）；无任何启动脚本→退回 launcher*.bat；生成失败弹"生成 quickLogin.bat 失败，详见日志。" |
| C-TP1-303 | 按钮"DD_Screen 桌面快捷方式"（336,414,150×30） | — | — | 目标=<输入值>\DD_Screen.exe |

## 8. 邮件凭据页（C-TP2）

7 个字段（ConfigForm.cs:119-127）+ 底部警示。凭据仅存 ini 与 notify.conf，模板正文不含凭据。

| ID | 控件 | 键 | 默认/校验 | 说明 |
|---|---|---|---|---|
| C-TP2-001 | 字段"发件邮箱" | MailFrom | 默认空；**保存必填**（缺失走"配置不完整"确认） | SMTP 信封 MAIL FROM |
| C-TP2-002 | 字段"发件人名称" | MailFromName | 默认 "DDBOT 通知" | 显示名，465 通道按 UTF-8 B 编码 |
| C-TP2-003 | 字段"SMTP 服务器" | SmtpHost | 默认 smtp.163.com | 主机名 |
| C-TP2-004 | 字段"SMTP 账号" | SmtpUser | 默认空；保存必填 | AUTH LOGIN 用户 |
| C-TP2-005 | 字段"SMTP 授权码" | SmtpPass | 默认空；保存必填 | **明文存 ini**（页底警示）；不打印日志 |
| C-TP2-006 | 字段"SMTP 端口容错" | SmtpPorts | 默认 "465,587,25"；逗号分隔整数 | 依次尝试：465=隐式 SSL（SslStream 手写会话）；587=STARTTLS；25=明文（不 EnableSsl） |
| C-TP2-007 | 字段"通知收件人" | NotifyTo | 默认空；保存必填 | 中继/备用通道收件地址 |
| C-TP2-101 | 警示提示（20,250,560×34，8pt） | — | — | 字面："注意：授权码是明文保存在同目录 ddbot-manager.ini，请勿分享该文件。\n端口容错示例 465,587,25 —— 云服务器出站 25 常用被封，建议保留 465 在首位。" |

## 9. 备用通道与模板页（C-TP3）

3 个字段 + 4 个模板按钮 + 提示（ConfigForm.cs:133-148）。y3=20+3×32=116。

| ID | 控件 | 位置 | 键 | 行为契约 |
|---|---|---|---|---|
| C-TP3-001 | 字段"luckycola uid"（170,20,300×24） | — | ColaUid | 备用通道账号；保存后随 notify.conf 写 cola_uid= |
| C-TP3-002 | 字段"luckycola appKey" | — | ColaAppKey | 备用通道密钥；写 cola_appkey= |
| C-TP3-003 | 字段"掉线通知冷却" | — | OfflineCoolMin | Go duration 形态（如 15m/30m/1h）；**写入 notify.conf 前校验** ^(\d+(ms\|s\|m\|h))+$，坏值回落 15m（Util.cs:1074-1099）；模板冷却 cd_offline |
| C-TP3-101 | 按钮"安装 offline 模板"（20,122,178×30） | — | — | 把内嵌 Templates.cs 的 v6.1 offline 模板写到 <DDBotDir>\template\notify.bot.offline.tmpl（UTF-8 无 BOM）；目标已存在→覆盖确认"…如果你之前手工修改过该模板，这些修改会全部丢失！确定覆盖吗？"（否=保留并记日志）；DDBOT fsnotify 热加载无需重启；成功弹"已安装到:<路径>…DDBOT 会自动热加载" |
| C-TP3-102 | 按钮"安装 online 模板"（206,122,178×30） | — | — | 同上写 notify.bot.online.tmpl（v1，上线即清 offline 冷却） |
| C-TP3-103 | 按钮"打开 offline 模板"（392,122,178×30） | — | — | 文件存在→notepad 打开；不存在→询问"模板尚未安装到 DDBOT 的 template 目录。现在从管理器内置模板安装吗？（安装后即可打开编辑）"（是=先安装再开） |
| C-TP3-104 | 按钮"打开 online 模板"（20,158,178×30） | — | — | 同上 |
| C-TP3-105 | 提示（206,158,364×34，8pt） | — | — | 字面："模板已内置于本程序，『安装』写入 DDBOT\template（已存在会先确认是否覆盖）。\n掉线通知冷却：两次掉线邮件的最小间隔，格式如 15m / 30m / 1h，保存后写入 notify.conf。" |
## 10. 机器人订阅页（C-SUB）

页容器=TabPage"机器人订阅"，内容由 SubsPage.Build 构建（SubsPage.cs:19-298）。布局图（页内坐标，y 为行首）：

```
(10,6,596×34) C-SUB-001 两行引导
y=46   ① NapCat WS 地址 [wsBox 240]         ●C-SUB-003 状态灯  C-SUB-004 灯文字
y=73   ② DDBOT WS 地址 [addrBox 240]
y=100  ③ DDBOT WS 令牌 [tokBox 240]         (400,100)"留空=不校验"
y=127  ④ NapCat 令牌   [napTokBox 240]      (400,127)"NapCat 自身校验"
y=157  [C-SUB-010 连接到 DDBOT（自动配置 NapCat）244×28][C-SUB-011 恢复默认配置 120×28]
(10,191,596×250) C-SUB-012 GroupBox"平台订阅（DDBOT 命令均以 / 开头，私聊机器人或群内 @机器人 发送）"
  卡片栅格 4 列×2 行：bx=12+col×145, by=26+row×52（卡内坐标）
  每卡：[名称 80×20][状态灯 8×8 (bx+84,by+5)][灯文字 48×20 (bx+96,by)]
        [按钮 130×22 (bx,by+22)；推特卡 138×22]
  行1：B站(col0) 微博(col1) 推特(col2) YouTube(col3)   行2：虎牙 斗鱼 acfun
(10,449,150×30) C-SUB-300"部署教程（小白引导）"（Accent 底）
```

### 10.1 WS 连接区控件

| ID | 控件 | 键 | 默认/校验 | 行为契约 |
|---|---|---|---|---|
| C-SUB-001 | 引导文本 | — | — | 字面："① 连接 NapCat 与 DDBOT：同机保持默认地址，端口须一致。\n② 选择直播平台，按提示登录并在 QQ 中发送订阅指令。" |
| C-SUB-002 | 输入"① NapCat WS 地址"（155,46,240×22） | NapCatWsUrl | 默认 ws://127.0.0.1:15630（为空时回填默认）；**必须以 ws:// 或 wss:// 开头**（点击连接时校验） | NapCat 侧要连的目标；Text 改变即刷新状态灯 |
| C-SUB-003 | 状态灯 dot（405,50,14×14 Panel） | — | — | 判定=NapCatConfig.IsWsConfigured(①的地址, ③或④的令牌)：onebot11_*.json 里存在 enable=true 且 url 匹配（忽略大小写、去尾 /）且 token 匹配的客户端。绿 LimeGreen="已配置" / 红 Crimson="未配置"。**只回答"指向①地址的 DDBOT 连接配了没有"**——NapCat 可同时挂其他 bot 的连接，不参与判定、不做"地址不同"提示（用户定版，无金色态） |
| C-SUB-004 | 灯文字 dotLbl（423,46,70×22） | — | — | "已配置"（浅绿 #61D39C）/"未配置"（浅红 #FF8C82） |
| C-SUB-005 | 输入"② DDBOT WS 地址" | DDBotWsAddr | 默认 127.0.0.1:15630 | DDBOT 监听地址；写入 yaml websocket.ws-server；无冒号自动补 :15630 |
| C-SUB-006 | 输入"③ DDBOT WS 令牌" | DDBotWsToken | 默认空 | DDBOT 侧校验令牌 |
| C-SUB-007 | 提示"留空=不校验"（400,100,100×22，8pt） | — | — | 静态 |
| C-SUB-008 | 输入"④ NapCat 令牌" | NapCatWsToken | 默认空 | NapCat 侧 OneBot 鉴权令牌，与③独立 |
| C-SUB-009 | 提示"NapCat 自身校验"（400,127,100×22，8pt） | — | — | 静态 |
| C-SUB-010 | 按钮"连接到 DDBOT（自动配置 NapCat）"（10,157,244×28，8.5pt；ctrls[ApplyWsBtn]） | NapCatWsUrl/DDBotWsAddr/DDBotWsToken/NapCatWsToken | ws:// 前缀校验（不符弹"① NapCat WS 地址应以 ws:// 开头，例如 ws://127.0.0.1:15630"，标题"地址格式不对"） | 成功链：④键写 ini+SaveCfg → NapCatConfig.WriteWsClient（文本级定位替换 onebot11_*.json 的 network.websocketClients：name=DDBOT、enable=true、url、token、messagePostFormat=array、reconnectInterval=5000、heartInterval=30000；找不到 DDBOT 项则插入首位；保其余字段；写前 JSON 复验）→ Util.SetDDBotWsServer（yaml websocket.mode=ws-server + ws-server=②；端口一致性检查，不一致日志"⚠ 端口不一致：NapCat 连的是 N，DDBOT 监听的是 M"）→ RefreshAll+状态灯。**双写都成功**才算成功：教程中→自动 RestartNapCatSafe+RestartDDBotSafe+Onboarding.NotifyConnect()；非教程→确认框（§13 C-DLG-137 语义）"是否马上重启相关组件？"。失败：按失败侧提示"写入NapCat失败：…"/"写入DDBOT失败：…"/"写入NapCat 与 DDBOT 两边都失败：…"（标题"配置失败"），不推进教程 |
| C-SUB-011 | 按钮"恢复默认配置"（264,157,120×28） | 四键清空 | — | 确认框列出四项默认值（①=ws://127.0.0.1:15630 ②=127.0.0.1:15630 ③④=空）→Yes 才执行：四框重置+四键写 ini+SaveCfg+状态灯刷新+日志"已恢复默认 WS 配置"；取消=无动作 |
| C-SUB-012 | GroupBox"平台订阅（DDBOT 命令均以 / 开头，私聊机器人或群内 @机器人 发送）" | — | — | 容器 (10,191,596×250) |

### 10.2 平台卡实例（7 卡×4 子控件=28 个，全部展开）

每卡 4 个子控件：名称 Label / 状态灯 Panel（Name=PlatformIndicator_<平台>）/ 灯文字 Label / 按钮 Button。公共判定与行为：

- 灯颜色：已配置=#61D39C；未配置=IndianRed。灯文字四态：虎牙/斗鱼/acfun=「可订阅」；其余平台=「已配置」/「待配置」/「已停用」（IsSectionDisabled）。
- 配置状态判定：B站=BiliConfigured（SESSDATA+bili_jct 双字段有效值，兼容 account/password）；微博=WeiboConfigured（sub 有效）；推特=HasSection("twitter")；YouTube=ProxyConfigured（proxy.type 非空且非 off）。
- **灯可点击**（B站/微博/推特三卡）：停用/恢复确认（C-DLG-136）→BotConfig.SetSectionEnabled（整段注释包裹/还原，边界标记 # ddmanager-disabled: <段> / # end-ddmanager-disabled: <段>）；失败弹"配置写入失败，请检查 application.yaml 是否可写或被占用。"；语义=本地配置停用，**不保证**现有订阅停止推送（提示文案明示用 all off 命令）。YouTube 的 proxy 段是全局代理不在此列；虎牙/斗鱼/acfun 灯不可点。
- 按钮文字：B站/微博=「配置 / 登录管理」；其余已配置=「查看用法」、未配置=「配置」。点击 ShowPlatform 分发（SubsPage.cs:461-486）。

28 个子控件逐条（卡内坐标；row1 by=26、row2 by=78；bx=12/157/302/447）：

| ID | 平台 | 子控件 | 位置（卡内） | 尺寸 | 显示/行为 |
|---|---|---|---|---|---|
| C-SUB-101 | B站 | 名称 | (12,26) | 80×20 | "B站" 加粗 |
| C-SUB-102 | B站 | 状态灯 PlatformIndicator_B站 | (96,31) | 8×8 | BiliConfigured→绿 #61D39C / 否则 IndianRed；Cursor=Hand；点击=停用/恢复确认 |
| C-SUB-103 | B站 | 灯文字 | (108,26) | 48×20 | 已配置/待配置/已停用 |
| C-SUB-104 | B站 | 按钮 | (12,48) | 130×22 | "配置 / 登录管理"→ShowBili（登录管理窗） |
| C-SUB-201 | 微博 | 名称 | (157,26) | 80×20 | "微博" 加粗 |
| C-SUB-202 | 微博 | 状态灯 PlatformIndicator_微博 | (241,31) | 8×8 | WeiboConfigured→绿；点击=停用/恢复 |
| C-SUB-203 | 微博 | 灯文字 | (253,26) | 48×20 | 已配置/待配置/已停用 |
| C-SUB-204 | 微博 | 按钮 | (157,48) | 130×22 | "配置 / 登录管理"→ShowWeibo |
| C-SUB-301 | 推特 | 名称 | (302,26) | 80×20 | "推特" 加粗（卡合并 TwitCasting） |
| C-SUB-302 | 推特 | 状态灯 PlatformIndicator_推特(Twitter) | (386,31) | 8×8 | HasSection(twitter)→绿；点击=停用/恢复 |
| C-SUB-303 | 推特 | 灯文字 | (398,26) | 48×20 | 已配置/待配置/已停用 |
| C-SUB-304 | 推特 | 按钮 | (302,48) | 138×22 | "配置"/"查看用法"→ShowTwitterAndTC |
| C-SUB-401 | YouTube | 名称 | (447,26) | 80×20 | "YouTube" 加粗 |
| C-SUB-402 | YouTube | 状态灯 PlatformIndicator_YouTube | (531,31) | 8×8 | ProxyConfigured→绿；**不可点击**（proxy 是全局代理） |
| C-SUB-403 | YouTube | 灯文字 | (543,26) | 48×20 | 已配置/待配置（无停用态） |
| C-SUB-404 | YouTube | 按钮 | (447,48) | 130×22 | "配置"/"查看用法"→代理提示+命令窗 |
| C-SUB-501 | 虎牙 | 名称 | (12,78) | 80×20 | "虎牙" 加粗 |
| C-SUB-502 | 虎牙 | 状态灯 PlatformIndicator_虎牙 | (96,83) | 8×8 | 恒绿（无需配置）；不可点击 |
| C-SUB-503 | 虎牙 | 灯文字 | (108,78) | 48×20 | 恒"可订阅" |
| C-SUB-504 | 虎牙 | 按钮 | (12,100) | 130×22 | "查看用法"→ShowCmd（/huya …） |
| C-SUB-601 | 斗鱼 | 名称 | (157,78) | 80×20 | "斗鱼" 加粗 |
| C-SUB-602 | 斗鱼 | 状态灯 PlatformIndicator_斗鱼 | (241,83) | 8×8 | 恒绿；不可点击 |
| C-SUB-603 | 斗鱼 | 灯文字 | (253,78) | 48×20 | 恒"可订阅" |
| C-SUB-604 | 斗鱼 | 按钮 | (157,100) | 130×22 | "查看用法"→ShowCmd（/douyu …） |
| C-SUB-701 | acfun | 名称 | (302,78) | 80×20 | "acfun" 加粗 |
| C-SUB-702 | acfun | 状态灯 PlatformIndicator_acfun | (386,83) | 8×8 | 恒绿；不可点击 |
| C-SUB-703 | acfun | 灯文字 | (398,78) | 48×20 | 恒"可订阅" |
| C-SUB-704 | acfun | 按钮 | (302,100) | 130×22 | "查看用法"→ShowCmd（/acfun …） |
| C-SUB-300 | 按钮"部署教程（小白引导）"（10,449,150×30） | — | Guide.Show() 五步教程窗（C-DLG-110..114） |

推特启用尾部挂 FFmpeg 检查（Versions.CheckFfmpegForTwitter，Versions.cs:753-785）：InstalledIsCgo（exe 名带 cgo，或 DDBotInstalledVariant=cgo 且 exe 存在）或 FfmpegAvailable（DDBOT 目录旁/PATH 有 ffmpeg.exe）任一成立→忽略；否则询问"是否改用 CGO 版重新安装？"→用 DDBotVersion 检索同版本 ZipUrlCgo：找到→SetDDBotVariant(true)+选中+StartDDBotInstall()；找不到→提示去版本更新页（SelectVerPage）。🔴 `DDBotVariant`=安装偏好、`DDBotInstalledVariant`=实际已装，两个键不得混用。

## 11. 版本更新页（C-TP4）

页容器=TabPage"版本更新"。AddFields 4 行（y=20..116）+ 专属区（y4 自 148 起）。布局图：

```
y=20  [DDBOT 仓库][输入框300]        y=52 [NapCat 仓库][300]
y=84  [QQ 版本镜像仓库][300]          y=116 [GitHub Token(可选)][300][C-TP4-101 登录获取(476,115,68×24)]
y=148 [安装主目录][upHomeDir 360][浏览(537,147,62×24)]
y=175 [GitHub 镜像][combo(170,175,276×24)][测速(437,174,76×24)][自动选择(517,174,76×24)]
y=202 [检查更新(20,202,150×28)] [提示(178,206,428×22)]
(10,236,584×88) C-TP4-109 检查结果 verLabel（宽随页=Parent.Width−24，最少 300）
y=328 [DDBOT 版本][combo(170,328,224×24)][C-TP4-111 变体复选(400,329,150×22)][条数NUD(552,329,56×22)]
y=355 [NapCat 版本][combo(170,355,376×24)][条数NUD(552,356,56×22)]
y=382 [QQ 版本][combo(170,382,280×24)][忽略过滤(458,384,92×22)][条数NUD(552,383,56×22)]
y=415 [安装 DDBOT 更新][回滚 DDBOT][安装 NapCat 更新][回滚 NapCat][安装 QQ]  各114×30 @20/138/256/374/492
y=451 [清除已下载内容(20,150×26)][打开备份文件夹(178,130×26)][提示(316,451,290×48)]
(20,485,584×60) C-TP4-126 下载进度面板（锚 Bottom+Left+Right）
```

| ID | 控件 | 键 | 默认/校验 | 行为契约 |
|---|---|---|---|---|
| C-TP4-001 | 字段"DDBOT 仓库" | DDBotRepo | 默认 cnxysoft/DDBOT-WSa | releases/CI runs 的仓库源 |
| C-TP4-002 | 字段"NapCat 仓库" | NapCatRepo | 默认 NapNeko/NapCatQQ | 同上（含 qqnt.json 探针 raw 源） |
| C-TP4-003 | 字段"QQ 版本镜像仓库" | QQRepo | 默认 Rodert/qq-versions | QQ 历史包归档源 |
| C-TP4-004 | 字段"GitHub Token(可选)" | GithubToken | 默认空 | 提高匿名 60 次/时限额至 5000；CI artifact 下载必需；401 自动清除并触发重新登录（§16.4） |
| C-TP4-101 | 按钮"登录获取"（476,115,68×24，8pt；ctrls[TokenLoginBtn]） | GithubClientId | — | DevFlowBusy 时询问"正在等待浏览器授权中。取消当前流程并重新开始？"（是=置 G.DevFlowCancel）→取消报"已取消。重新点击「登录获取」可再次发起。"；无 Client ID 先弹向导（C-DLG-030..036，确定即写 ini）；随后 Net.StartDeviceFlow(cid)（§16.4）。Token/用户码不入日志正文以外的文件 |
| C-TP4-102 | 字段"安装主目录"（label 145+输入 360，Consolas 9） | ManagerHome | 默认空 | 下载缓存 <主目录>\DDMdownload、备份 <主目录>\DDMbackup、主目录模型安装目标 <主目录>\DDBOT\|NapCat；四入口（装 DDBOT/NapCat/QQ/清缓存）空时强引导 EnsureManagerHome（提示+FolderBrowserDialog 允许新建，取消=中止安装）；输入框实时值优先（有效即视为已设置） |
| C-TP4-103 | 主目录浏览钮（537,147,62×24） | — | — | FolderBrowserDialog"选择或新建主目录文件夹（组件安装到其子目录）"，ShowNewFolderButton=true |
| C-TP4-104 | 下拉"GitHub 镜像"（170,175,276×24，OwnerDrawFixed 条目高 20） | GithubMirror | 默认 https://gh-proxy.com/ | 条目=「自动（测速延迟最低）」「直连（不使用镜像）」+15 个预设（gh-proxy.com/ghproxy.net/gh-proxy.net/ghfast.top/ghproxy.cn/ghproxy.link/gitproxy.click/ghps.cc/gh.llkk.cc/gh.ddlc.top/ghproxy.homeboyc.cn/github.ur1.fun/gh.api.99988866.xyz/ghproxy.cc/cf.ghproxy.cc）；自绘右侧延迟标注：绿<800ms/黄<2500ms/红=更高或"失败"；保存映射：自动→"auto"、直连→""、http(s)://→原样补尾/、纯域名→补 https:// 前缀、不识别→日志"镜像配置未识别…保留原值"（不静默改 auto） |
| C-TP4-105 | 按钮"测速"（437,174,76×24） | — | — | **无条件全测**（直连+全部 15 预设，与当前选择无关，bug43 定版）；后台执行，日志逐行"镜像测速 <名> : Nms/失败（HTTP xxx）"；结果标注到下拉条目 |
| C-TP4-106 | 按钮"自动选择"（517,174,76×24） | — | — | 测全部后把延迟最低者回填下拉与 ini（PendingMirrorPick）；全失败→"所有镜像均测速失败，请检查网络（已保留当前选择）" |
| C-TP4-107 | 按钮"检查更新"（20,202,150×28；ctrls[CheckUpdateBtn]） | — | — | Onboarding.NotifyCheckClicked()（教程 N_Check 步等待起点）+ Versions.StartUpdateCheck()（后台）：拉取 DDBOT releases+CI runs/artifacts、NapCat releases(100)+Link 头真实总数、QQ 官方 rainbow+镜像仓库+NapCat body 直链；结果经 PendingVerLists/PendingVerLabel 投递：填充三下拉+verLabel 多行文本（CRLF）。失败原因逐项可见（403 限流提示配 Token/404 仓库名/网络原文），CI 失败追加"🔴 CI 构建未加载：<原因>（配置 GitHub Token 可提高限额）" |
| C-TP4-108 | 提示"拉取最新版本，填充下方三个下拉（下拉里可直接输入筛选）"（178,206,428×22，8pt） | — | — | 静态 |
| C-TP4-109 | 结果框 verLabel（10,236,584×88，多行只读，Consolas 9，Deep 底，垂直滚动，WordWrap） | — | — | 初始"（尚未检查更新）"；检查后三行：DDBOT 当前/最新/已列出 N 条目（+CI 说明）、NapCat 当前/最新/已列出 N（+仓库实有约 M）、QQ 官方最新/已列出 N（+过滤说明+"不是官方全量版本数"）；数字口径=「已列出」绝不谎称总数 |
| C-TP4-110 | 下拉"DDBOT 版本"（170,328,224×24，OwnerDrawVariable，DropDownWidth 540，IntegralHeight=false） | —（选中存内存 Versions.DDBotSel） | — | 列表=最新 2 个 release（每版一条，条内 ZipUrlCli/ZipUrlCgo 并存）+CI 构建（Label="CI 构建· <commit 标题>"，无 Token 加"·需Token"）按日期降序混排；条目统一 3 行高（实测行高+12），描述超 3 行以 … 截断（VerClipText 测绘同函数）；日期右列紫色右对齐；输入模糊检索（Text 陈包含过滤；与条目完全一致=恢复全量并选中）；弹出面板高=内容总高与 min(总高+8, 工作区−120) 取小（装不下走滚动条，绝不裁条目）；选中变化置 Versions.DDBotSel；下拉箭头由覆盖件接管（CB_SHOWDROPDOWN 消息，教程拦截随 Tag 放行） |
| C-TP4-111 | 复选框"CGO 版(内置FFmpeg)/CLI 版(需自备ffmpeg)"（400,329,150×22，8pt） | DDBotVariant | 默认勾选（=cgo）；文案随勾选切换 | CheckedChanged 即时写 DDBotVariant+SaveCfg（**保存偏好非安装**）；安装时据此选 ZipUrlCgo/Cli；单包条目按包内 exe 名挑选期望变体，缺变体自动退另一包并记日志（"安装包内只有 CLI 版…已改装该版本"） |
| C-TP4-112 | 数字框"DDBOT 版本下拉显示条数"（552,329,56×22，min2/max100） | DDBotShowCount | 默认 5（=稳定1+预览1+CI 补余） | ValueChanged 即时落盘；ToolTip 完整说明；显示截断 LimitForDisplay（推荐直链条目置顶不占名额） |
| C-TP4-113 | 下拉"NapCat 版本"（170,355,376×24） | —（NapCatSel） | — | 最近 100 个 release 里含 NapCat.Shell.zip 的条目，按日期降序取前 N；旧版带网盘的标注"·网盘备用"、最新"·最新"；选中变化触发 StartNapQQProbe(tag)（后台拉 qqnt.json 最低 QQ + release body 推荐直链，直链 Range 探测 404=不展示并日志引导迅雷） |
| C-TP4-114 | 数字框"NapCat 显示条数"（552,356,56×22，min1） | NapCatShowCount | 默认 5 | 同 C-TP4-112 语义 |
| C-TP4-115 | 下拉"QQ 版本"（170,382,280×24） | —（QQSel） | — | 多源合并：官方最新（rainbow pcConfig ntDownloadX64Url，同版本合并直链排最前、Label"（官方最新·直连·多渠道）"）+qq-versions 镜像仓库历史包（支持现行与 9.9.30-260511 连字符两种资产名）+NapCat body 直链；默认按已装 NapCat 的 qqnt.json 最低版本过滤（VerGE），勾忽略过滤=全量；官方条目恒在首位、其余版本号降序 |
| C-TP4-116 | 复选框"忽略过滤"（458,384,92×22，8pt） | — | — | 点击即以当前勾选重过滤 QQ 全量列表并回填下拉（保持原选中）；与 FilterQQList(showCount) 组合：ignore=不受显示条数限 |
| C-TP4-117 | 数字框"QQ 显示条数"（552,383,56×22，min1） | QQShowCount | 默认 5 | 同上 |
| C-TP4-118 | 按钮"安装 DDBOT 更新"（20,415,114×30，8pt；ctrls[InstallDDBotBtn]） | — | — | RunWithButtonBusy（置灰+"安装中…"，G.InstallInProgress 结束或 15 分钟兜底恢复）→StartDDBotInstall：EnsureManagerHome→选中校验（列表空=自动检查更新+引导"等日志出现版本信息后再选版本安装"）→CI 条目无 Token 前置拦截（"下载必须携带 GitHub Token"）→安装目标解析（已有目录原地更新，否则 <主目录>\DDBOT，SaveInstallTarget 回填组件路径框）→确认框（全新/更新两版文案，§13 C-DLG-130）→BeginInstallJob("DDBOT")（重复任务拒绝"安装或回滚尚未结束"）→后台：EnsureAutoMirrorPicked（镜像=auto 时实测选源写回）→缓存/下载（DDBOT_<tag>_<variant>_<sha8>.zip，CacheReady≥1MB+占用重试 3s）→MD5 校验（失败中止"本地文件未改动"）→解压（安全检查）→挑 exe（期望变体）→PE 自检（非有效 64 位程序=中止+清坏缓存）→备份校验（双向防套娃）→StopOwnedDDBot→旧 exe 全部移入备份文件夹（时间戳_原名，记录 备份记录.txt）→PruneBackups(keep=DDBotBackupKeep 默认3)→复制新 exe→写 DDBotVersion/DDBotInstalledExe/DDBotInstalledVariant→**更新安装=Hold 保持关闭**（"请手动点『重启 DDBOT』"）；**全新安装=直接启动一次**。失败：日志+MarkInstallResult（教程据此不推进）；取消：清 .part+日志"已取消（本地文件未改动）" |
| C-TP4-119 | 按钮"回滚 DDBOT"（138,415,114×30） | — | — | BeginInstallJob→后台取备份文件夹最新 DDBOT 备份（^\d{8}-\d{6}_DDBOT.*\.exe$，版本=备份记录）→日志明示"当前版本 X → 备份版本 Y"→StopOwnedDDBot→当前 exe 先移入备份（可再回滚）→还原原始程序名→删除组件目录内其它版本→PE 自检→**直接启动**+解除 Hold→版本号回退写 ini。无备份→"回滚 DDBOT：没有可用备份——…" |
| C-TP4-120 | 按钮"安装 NapCat 更新"（256,415,114×30；ctrls[InstallNapCatBtn]） | — | — | 同构 StartDDBotInstall（无 CI/Token 分支）；后台 NapInstallThread：整目录 robocopy 备份到 DDMbackup\NapCat\NapCat_<时间戳>_<tag>（退出码≥8=中止"若 NapCat 在 Program Files 下，请以管理员身份运行"）→静默 180s→StopOwnedNapCatLaunchers→解压（config/ 已存在则排除保留个人配置，全新安装带上默认 config）→PE 自检 NapCatWinBootMain.exe→找启动脚本重新拉起→写 NapCatVersion/NapCatBackupVersion。失败时若有网盘备用链接：日志列出并自动打开微云页 |
| C-TP4-121 | 按钮"回滚 NapCat"（374,415,114×30） | — | — | 取最新 NapCat_* 目录备份→静默 180s→停启动窗→当前目录移到 备份文件夹\NapCat\回滚前_<时间戳>（失败=中止"当前 NapCat 未改动"）→robocopy 还原（失败=原目录移回）→PruneBackups(keep=NapCatBackupKeep 默认1)→**直接拉起**→版本回退写 ini |
| C-TP4-122 | 按钮"安装 QQ"（492,415,114×30） | — | — | EnsureManagerHome→QQSel 校验→确认"将下载官方安装包（约 300MB，存于 主目录\DDMdownload）并启动安装向导"→后台多渠道顺序尝试（官方直链/推荐直链/历史直链/镜像仓库；腾讯域带浏览器 UA+Referer https://im.qq.com/，不走镜像）：缓存命中(>30MB)直接重开安装向导；成功(≥10MB 防错误页)→启动官方安装程序；全失败→删半截+日志逐条列腾讯直链+剪贴板复制+弹窗引导迅雷（C-DLG-133） |
| C-TP4-123 | 按钮"清除已下载内容"（20,451,150×26） | — | — | EnsureManagerHome→列 <主目录>\DDMdownload 条目：空→"下载缓存目录为空：<路径>"；确认框"删除下载缓存目录中的 N 项（共 X MB）？…删除不影响已安装的组件。"→逐项删除（含子目录）→弹"已删除 N 项。"；取消=无动作 |
| C-TP4-124 | 按钮"打开备份文件夹"（178,451,130×26） | — | — | ValidateBackupRoot（空/非法/不可创建给中文引导）；优先打开 DDMbackup\DDBOT（有内容时）；日志"已打开备份文件夹 <路径>（DDBOT N 份 / NapCat M 份）"；失败弹"打开失败: 原因+路径" |
| C-TP4-125 | 提示"安装包/压缩包在 主目录\DDMdownload（可清理）；被替换的旧程序在 主目录\DDMbackup（回滚用，自动保留最近几份）。"（316,451,290×48，8pt） | — | — | 静态 |
| C-TP4-126 | 下载进度面板 DlPanel（20,485,584×60，锚 Bottom+Left+Right，自绘双缓冲） | — | — | 无任务灰字"下载进度：暂无进行中的下载（安装/回滚时这里会显示实时进度）"；每任务三行：[标签]+阶段(连接中/下载中/校验/落盘)+百分比；进度条（Accent）；"已传/总量 · 速度 MB/s · 剩余 X 分 X 秒"；多任务左右翻页（点击两侧 26px 或键盘 ←/→）+"页/总"；500ms 定时器刷新（教程期间主页日志不可见的替代反馈） |
## 12. 新手教程状态机（Onboarding）

### 12.1 职责划分【已定 R07】

三个 ini 键职责严格分开：`Onboarded`（老用户标记，=1 后首启不再询问）、`TutorialStep`（进度 flag，0=未运行/已结束）、`Active`（内存中的会话在途状态，step∉{Idle,Done}）。**任何一条都不能替代另一条**：Onboarded=1 不代表 flag 非 0；flag 非 0 不代表 Active。

### 12.2 StepFlag 数字表【已定，源码 FlagOf/StepOfFlag，Onboarding.cs:227-260】

| flag | Step | 含义 | 进入条件 | 完成条件（推进） |
|---|---|---|---|---|
| 0 | Idle/Done | 未运行；显式退出/正常完成写 0 | — | — |
| 1 | AskHave | 首启追问「是否已拥有组件」弹出前即落盘（Onboarding.cs:204） | MaybeStart 选"是"或恢复到本步 | 是（已拥有）→flag7；否（没有）→flag9 |
| 9 | N_Login | 第 1 步 GitHub 登录获取（独立 flag：恢复时能回到有气泡的步骤） | AskHave 答"否" | GithubToken 落盘且经 rate_limit 实测可用（已有旧 Token 也要重验，失效自动清除并回本步） |
| 2 | N_Check | 第 2 步 检查更新 | N_Login 完成 | DdComboReady（DDBOT 下拉有数据）；Token 被清空→退回 flag9；75s 无列表→提示重试（不自动跳） |
| 3 | N_InstallDD | 第 3 步 安装 DDBOT | N_Check 完成 | 双通道：ini DDBotVersion 或 DDBotInstalledExe 变化（缓存快装观测）；或安装任务出现→消失且 TakeInstallFailure=null（慢装观测；失败=气泡改"安装失败——可重试"） |
| 4 | N_InstallNap | 第 4 步 安装 NapCat | N_InstallDD 完成 | 双通道同上（只看 NapCatVersion；NapCat 无 InstalledExe 键） |
| 5 | N_Qr | 第 5 步 扫码登录机器人QQ | N_InstallNap 完成 | **唯一成功证据=当前会话 NapCatApi.OnlineAny()（真实登录：NapCat 直查 isLogin 且 coreReady 优先，回落 DDBOT 日志 Bot online）**。码文件消失/进程存在/码停止刷新/"在跑且无码"都只是现象或展示情况，不推进教程【R09 定版+2026-10-24 no-QR 更正】 |
| 6 | Connect | 连接配置 | N_Qr 完成（QrLoginDone 自动代点）或 V_Detect 完成 | ApplyWsBtn 点击且双写成功（教程分支自动重启 NapCat+DDBOT 后 NotifyConnect→Owner） |
| 7 | V_Detect | 重新检测路径（"已有组件"链起点） | AskHave 答"是" | 路径有效→单飞+会话代次下后台归属停止旧 DDBOT/NapCat→完成回调（BeginInvoke 回 UI 且代次/步骤复验）→Connect |
| 8 | Owner | 认主 | Connect 完成 | B 站凭据写入 yaml（BiliCredPresent）→弹认主框→用户点【我已完成认主】→最终指令窗→Finish（flag=0、Onboarded=1）。关 X=「稍后再说」（ownerDismissed，不自动再弹，可从主页【新手教程】重进） |

步骤→页面映射（PageOf）：N_Login/N_Check/N_InstallDD/N_InstallNap→版本更新；N_Qr→主页；Connect/Owner→机器人订阅；V_Detect→组件路径。气泡锚定控件：TokenLoginBtn / CheckUpdateBtn / [DdVerCombo,DdVariantChk,InstallDDBotBtn] / [NapVerCombo,InstallNapCatBtn]（below=气泡放目标下方）/ 无（N_Qr）/ ApplyWsBtn / DetectBtn / 无（Owner 用引导小窗）。

### 12.3 进入与恢复

- MaybeStart（主窗 Shown 后）：Onboarded=1→不动。否则弹首启询问（C-DLG-001..005）：是→AskHave；否→Finish+手动配置提示（仅 DDBotDir/NapCatDir 缺失时，弹"现在打开设置面板手动指定吗？"，是=打开设置；**SMTP 不参与判断**）；切换到文字描述版→Guide.Show()+Finish；X/Esc→仅结束（日志"首次询问被关闭，不进入教程也不弹配置提示"）。
- ResumeTutorial（左栏"返回教程"）：见 C-NAV-102。
- ResumeOrRestart（主页"新手教程"钮）：Owner 步且 ownerDismissed→重弹认主（凭据在）；否则 Restart()=完全重置（清检测快照/气泡状态/Onboarded）→MaybeStart。
- EnterStep 统一动作：TutorialGen++（作废在途异步）→step 赋值→SaveStepFlag（写 TutorialStep，落盘失败日志"教程进度保存失败：配置文件不可写"）→SyncExitButton(true)→安装步拍快照（snapDDVer/snapDDVar/snapNapVer）→ApplyStep（导航到目标页+施气泡）→EnsurePoll（800ms）→EnsureFilter。
- 设置窗重开/移动/缩放：ConfigForm.Reapply/Resize/LocationChanged→遮罩与气泡重算（BeginInvoke 延迟一拍等布局落定，修"首次进教程点检查更新无效"）。

### 12.4 每步气泡文案（字面，ApplyStepCore）

- N_Login："第 1 步：点【登录获取】，按引导完成 GitHub 授权（免费，用于提高查询限额）"
- N_Check："第 2 步：点【检查更新】拉取可安装的版本列表"；等待文案"正在检查更新，请稍候…（通常 20~60 秒，超时会提示重试）"；停滞"检查更新耗时较长或未成功——可再点一次【检查更新】重试（详情见主窗口日志）"
- N_InstallDD："第 3 步：在 DDBOT 版本下拉选一个版本（稳定版推荐），再点【安装 DDBOT 更新】"；下载中实时"正在下载 DDBOT：N%（x/y MB，N MB/s，剩余…）——请勿重复点击"
- N_InstallNap："第 4 步：在 NapCat 版本下拉选最新版，再点【安装 NapCat 更新】"
- N_Qr（引导小窗）："第 5 步：扫码登录机器人QQ…教程已自动为你启动 NapCat…扫码时在手机上勾选「快速登录」…出现【连接失败/拒绝】提示属正常…"
- Connect："第 6 步：点【连接到 DDBOT】自动写入连接配置（完成后教程自动重启组件并打开 DDBOT）"
- V_Detect："请先打开 DDBOT 和 NapCat 的程序，然后点【重新检测路径】"
- Owner（引导小窗）："第 7 步：登录 B 站账号（最后一步）…1. 打开 设置→机器人订阅→B站，点【配置】 2. 用手机 B 站 App 扫码（推荐小号）…教程会自动检测：配置写入后自动重启 DDBOT 生成二维码；扫码成功后会弹出认主指引（私聊机器人 /whosyourdaddy）"；已有凭据则直接日志"可直接完成认主"。

### 12.5 V_Detect 检测与停止【已定 R9/R10】

NotifyDetect（教程内）：判 ok=DDBotDir 存在+NapCatDir 存在+GetDDBotExe 非 null；失败→日志+重施气泡（留在本步）。成功→DetectBusy CAS 单飞（重复点击提示"正在执行路径检测（含后台停止旧实例），请稍候"）→拍 TutorialGen→ThreadPool：代次复验→StopOwnedDDBot→代次复验→StopOwnedNapCat→日志"已关闭旧程序（归属确认停止 N 个，跳过 M 个…）"→AdvanceDetectCompleted（代次+步骤复验；有存活主窗→BeginInvoke 回 UI 再验一次→EnterStep(Connect)；宿主已销毁→放弃（DetectCompletionForTest 仅回归显式置真））。finally 复位 DetectBusy。

### 12.6 N_Qr 三态与收尾

- NapCat 未运行→教程代启动（RestartNapCatSafe，与主页同链路）；安装目录/启动文件缺失→只提示一次（napMissingWarned，进入本步重置）：日志"当前找不到napcat，请安装napcat或者根据新手教程引导安装"+模态"当前找不到 NapCat。请先安装 NapCat（回到第 4 步）…"【R03】。
- 码基线：进入本步拍 NapCatDir 下 cache\qrcode.png 的 mtime（历史旧码不误报）；提示三态："等待 NapCat 启动…"/"二维码已就绪，请扫码…"/"请用手机QQ扫码登录机器人QQ（二维码已弹出…）"/"等待二维码生成…（曾勾选快速登录时会自动继续）"。
- 成功→QrLoginDone：napQrPop.NotifySuccess（✔ 扫码成功→900ms 自关）→EnterStep(Connect)→1500ms 后代点 ApplyWsBtn（写入+自动重启组件+启动 DDBOT）。"知道了"即时检测（GuideDismissed）：**仅当前 OnlineAny()（目标会话真实 ONLINE）才收尾**；"NapCat 在跑且无码"只是展示情况，不构成登录成功——OFFLINE/UNKNOWN/SCANNED 待确认/刚启动未出码/码在自定义路径一律不推进【已定 2026-10-24；exact bd0 实测 1 FAIL 证据 docs/evidence/20261024-codex-noqr-offline-0314/results.json，R13 修复进行中】。
- 轮询期间允许自由导航（不拦截），主页可点【重启 NapCat】。

### 12.7 点击拦截（BlockFilter）与错页提示【已定 R04】

- 只拦鼠标按下（0x201/0x204/0x207）；N_Qr/Owner 两步全放行（自由导航）。
- 放行：当前步骤目标控件及其子、目标下拉的 Tag 归属覆盖件（箭头 Panel/擦除线）、气泡本体；主窗按钮中"新手教程"/"退出教程"恒放行；Owner 步放行"重启 DDBOT"。
- 拦截反馈：日志（5s 或控件变化去重）+Toast"教程进行中：请点气泡指引的按钮（『X』暂不可用）"。
- 错页提示（OnNavigate）：文案"请回到「X」页继续完成新手教程，或点击左侧【退出教程】结束引导"；同页去重键含页名（跨页切换必各提示一次，WrongPageHintCount 计数供测试）；回到正确页自动恢复气泡（ApplyStepNoNav 防递归）。错页不留错位遮罩（HideOverlay）。

### 12.8 遮罩（ShroudForm）与气泡（BubbleTip）

- 遮罩=分层窗口 per-pixel alpha：整屏 45α 半透明黑，目标控件与气泡矩形 alpha=0（天然鼠标穿透）；WS_EX_NOACTIVATE 不抢焦点；无洞不遮罩（N_Qr/Owner 收起）；仅当前台是主窗时补置顶（弹窗在前台绝不抢）；退出教程 Hide，重开重新 Show（两次教程无差别【已定】）。GDI 函数必须 gdi32.dll（曾写错 user32 致遮罩变不透明全吞点击）。
- 【已定 2026-10-24】引导窗与气泡改**非模态**：气泡与二维码窗并存（用户可一边看指引一边扫码，不需要点【知道了】才出现二维码）；新气泡顶替旧气泡（guideForm 关旧开新，过期气泡不悬挂等待）。旧 ShowDialog 模态气泡+TopMost 码窗实测互锁（连接步气泡+微博码窗谁也点不到），此互斥语义作废。
- 气泡=白底圆角+紫描边+尾巴（漫画对话框式）；宽 ≤520；文本区底部一行跳步链接"< 上一步"/"下一步 >"（点击 Onboarding.StepSkip(±1)：固定链 N_Login→N_Check→N_InstallDD→N_InstallNap→N_Qr→Connect→Owner；V_Detect 前进→Connect；Owner 前进→Finish；跳入步骤的检测逻辑照常生效）。生产可见可点。
- 气泡生命周期规范目标：随教程（退出教程/完成）/宿主（主窗销毁）/会话代次（步骤切换、TutorialGen 自增）收尾；收尾后旧按钮与回调一律无效。【当前候选 bd0c08a·已修】气泡看门狗 Timer（500ms）在宿主销毁/教程失活时自关孤儿气泡，按钮回调校验创建时会话代次与步骤——Codex 受控原生 3 PASS。

### 12.9 R01–R12 追踪表（需求源=docs/superpowers/plans/2026-10-21-beta-onboarding-qr.md）

| R | 要求（摘要） | 本版落点 | 状态 |
|---|---|---|---|
| R01 | 首启不弹 SMTP/旧配置框；只有明确答"否"才允许手动配置提示；SMTP 仍可选 | §12.3/§12.2；ResolveAllPathsSilent 只记日志不弹框（Main.cs:2615-2625） | 已实现；真实机全链【待人工】 |
| R02 | Device Flow 成功后用户码窗自动关；迟到 code 不重弹；保存失败明示 | C-DLG-020..024；deviceFlowCompleted 代次；SetTokenAndSave 返回值消费 | 已实现 |
| R03 | 第 5 步缺 NapCat 只提示一次、不循环拉起 | §12.6 napMissingWarned | 已实现 |
| R04 | 错页双击：收气泡+提示回正确页；主页日志去重节流 | §12.7 | 已实现 |
| R05 | 扫码窗"刷新二维码"+过期文案；去 NQRTICK 刷屏 | C-DLG-055；PollQr age≥120 文案 | 已实现 |
| R06 | 第 5 步标题"扫码登录机器人QQ"；账号称"机器人QQ" | 全文案核对（弹窗标题/提示/过期文案） | 已实现 |
| R07 | 成功自动关窗+返回教程+flag 数字化+退出/完成写 0+三键职责分立 | §12.1-12.2、C-NAV-101/102 | 已实现 |
| R08 | 先调查官方刷新接口；优先接口，失败才受控重启一次；防连点/代次 | NapCatApi.RefreshQr（POST /api/QQLogin/RefreshQRcode，15s 超时，restarting 哨兵不叠加重启）+qrRefreshGen | 已实现；接口证据=docs/napcat-qr-refresh-research-20261021.md |
| R09 | 登录成功取真实 QQ 号→校验→匹配→落盘+同步设置页；SCANNED/旧码/进程存在不算成功 | §14.2 TickNapCatSession/ApplyNapCatQq（15s 退避、代次、写失败回滚） | 已实现 |
| R10 | YAML 保留缩进/注释/编码；启动前预检询问；原子写+备份；歧义拒绝 | §15.2/§17.3 BotConfig 预检/修复 | 已实现 |
| R11 | B 站成功先关码窗再认主；三窗不互锁；Esc/取消有效 | §14.3 TickPlatformQrSuccess 三条件；EnterModal/ExitModal 抑制 | 已实现 |
| R12 | 最终指令窗两个独立自动拉起开关；新装默认全关；失败回滚显示 | C-DLG-105/106；ToggleAutoPull 回滚 | 已实现 |

## 13. 弹窗目录（C-DLG）

通用约束【已定 2026-10-24，用户定版】：全部中文；模态归属明确（嵌入模式 owner 必须顶层窗）；**三个二维码窗（NapCat/B站/微博）各自独立**——任何窗都不因另一窗/引导窗出现而关闭：①教程引导窗（第 5/7 步气泡窗）为**非模态**，与码窗并存，不抑制不降置顶；②真模态窗（首启询问/AskHave/认主/最终指令/修复确认及各 MessageBox）显示期间仅抑制"新弹码窗"+**降置顶**（DemoteQrPopups：TopMost=false，窗保持打开、模态可点），关闭后还原置顶（RestoreQrTopMost）——ShowDialog 会禁用同线程全部窗，TopMost 码窗盖在模态上=互锁，故不关闭、只降置顶；③ExitModal 解除抑制并 AllowQrRepopup（允许立即重弹）；看门狗：QrPopSuppressed 且 HasModalOpen=false 时自动复位。扫码成功仍各自关对应码窗并推进。

### 13.1 流程窗（固定布局逐控件）

| ID | 窗体/控件 | 布局 | 行为 |
|---|---|---|---|
| C-DLG-001 | 首启询问窗"新手教程"（360×148，FixedDialog，CenterScreen，TopMost） | — | 三按钮+一标签；X/Esc=仅结束 |
| C-DLG-002 | 文本"你是否为第一次使用 DDBOT 管理器？" | (20,16,320×24) | 静态 |
| C-DLG-003 | 按钮"是"（20,52,110×32） | — | 进 AskHave 追问（C-DLG-011） |
| C-DLG-004 | 按钮"否"（150,52,110×32） | — | 结束询问+手动配置提示（仅路径缺失） |
| C-DLG-005 | 按钮"切换到文字描述版"（20,96,240×36） | — | Guide.Show() 部署教程窗+结束询问 |
| C-DLG-011 | MessageBox"请问你是否已经拥有 DDBOT 和 NapCat？"（是/否，默认钮=否） | — | 是→flag7 V_Detect；否→flag9 N_Login |
| C-DLG-010 | MessageBox"检测到组件路径尚未配置。现在打开设置面板手动指定吗？（邮箱通知是可选项，可稍后再填）"（是/否） | — | 是→打开设置（组件路径页） |
| C-DLG-020 | Device Flow 用户码窗"浏览器登录 GitHub"（430×216，FixedDialog，CenterParent，**非阻塞 Show(owner)**，可持有引用） | — | 成功自动关（ApplyDeviceFlowToken→CloseDeviceCodeWindow）；失败/取消也关；同轮重复弹=更新用户码并 Activate；**授权已结束的迟到 code 不再弹**（deviceFlowCompleted 代次） |
| C-DLG-021 | 说明"浏览器已打开 github.com/login/device。在页面输入下面的用户码，然后点 Authorize：" | (18,14,394×42) | code 阶段同步：用户码复制到剪贴板（失败忽略）+仅 https://github.com/ 的授权页才允许 Process.Start（异常地址拒绝并记日志） |
| C-DLG-022 | 用户码大字（Consolas 16 Bold 居中） | (18,62,394×36) | 展示 user_code |
| C-DLG-023 | 提示"用户码已复制到剪贴板。授权成功后本窗口会自动关闭。" | (18,104,394×24) 灰 | 静态 |
| C-DLG-024 | 按钮"取消"（163,152,104×30） | — | 关窗（后台轮询读到 G.DevFlowCancel 后报"已取消。重新点击「登录获取」可再次发起。"） |
| C-DLG-030 | Client ID 向导"GitHub 授权（首次使用需登录并创建应用）"（470×300，FixedDialog，CenterParent） | — | 4 步文案（先登录 GitHub→已创建过应用的去 Settings→Developer settings→OAuth Apps 复制；没创建过的填 name/Homepage https://github.com/Callback https://github.com/login/device→**勾选 Enable Device Flow** 并保存）；badclient 自动回弹本窗并附错误 |
| C-DLG-031 | 说明 tip（10,10,450×150，8pt） | — | 字面见源码 ConfigForm.cs:1388 |
| C-DLG-032 | 错误行 err（10,166,450×34，Firebrick；仅 errMsg 非空时出现，后续控件 y+40） | — | badclient 文案+核对提示 |
| C-DLG-033 | Client ID 输入框（10,yv,300×22，Consolas） | — | 预填现有值（ini 或内嵌默认） |
| C-DLG-034 | 按钮"打开 GitHub"（316,yv−1,114×24） | — | 打开 https://github.com/settings/applications/new |
| C-DLG-035 | 按钮"确定"（10,yv+34,150×30，AcceptButton） | — | 空→提示"请先粘贴 Client ID（创建应用后在页面顶部显示）。"；非空→写 GithubClientId+SaveCfg+日志"GitHub Client ID 已保存到 ini"+返回触发登录 |
| C-DLG-036 | 按钮"取消"（166,yv+34,80×30，CancelButton） | — | 中止（不发起登录） |
| C-DLG-040 | 退出确认窗"退出 DDBOT 管理器"（380×158，FixedDialog，CenterParent） | — | ✕ 关闭语义入口 |
| C-DLG-041 | 文本"是否退出 DDBOT 管理器？退出会停止邮件中继与保活；最小化到托盘则后台继续运行。" | (16,14,352×44) | 静态 |
| C-DLG-042 | 复选框"记住当前的选择"（16,66,200×22） | CloseAction | 勾选后写 ini（exit/min），下次不再询问 |
| C-DLG-043 | 按钮"是"（40,104,110×32） | — | （勾选则记 exit）→SafeExit |
| C-DLG-044 | 按钮"最小化到托盘"（190,104,140×32） | — | （勾选则记 min）→Hide（FormClosing 必须 Cancel，否则窗体仍被关闭） |
| C-DLG-050 | NapCat 扫码窗（QrPopup 实例，标题"扫码登录机器人QQ"） | ClientSize 420×470（带刷新钮 508） | TopMost、FixedDialog、CenterScreen；1s 轮询文件内容指纹（FNV-1a）刷新图片；【已定 2026-10-24】与其他码窗各自独立，真模态期间仅降置顶不关窗（95ede33 DemoteQrPopups/RestoreQrTopMost）【当前候选】 |
| C-DLG-051 | 顶部提示（10,8,400×40，Firebrick Bold） | — | 字面："用手机QQ扫描下方二维码，登录机器人QQ（建议勾选「默认登录」，之后的快速登录才免确认）。" |
| C-DLG-052 | 二维码图片（40,54,340×340，Zoom，白底） | — | 拷贝临时文件后读取（防半截文件） |
| C-DLG-053 | 状态行（10,402,400×22，灰） | — | "等待二维码生成…"/"等待扫码（二维码已就绪 Ns）"/"正在重新生成二维码…"/"已扫码，请在手机上确认登录"（DarkOrange，**不关窗不当作成功**）/"二维码已消失（如已扫码登录，请以管理器状态为准）"（**文件消失≠成功**）/"✔ 扫码成功"（绿，900ms 后自动关） |
| C-DLG-054 | 底部提示"扫码成功后本窗口会自动关闭；不需要扫码可直接点右上角 X 关闭。"（10,428,400×34，8pt） | — | 平台码窗变体："配置完成后本窗口会自动关闭…" |
| C-DLG-055 | 按钮"重新获取二维码"（Name=RefreshQr，125,470,170×28） | — | R05：过期文案（age≥120s 红字）按平台称呼（95ede33 ScanTargetText：机器人QQ/B站账号/微博账号——修正微博码窗误写"机器人QQ"的跨平台文案错误）"当前二维码已失效，请点击刷新二维码重新扫码登录<平台称呼>"【当前候选】；点击：禁用钮→旧码指纹/时间记录→执行刷新动作→失败"未重新获取二维码，请检查配置或稍后重试"/异常"重新获取失败，请检查 DDBOT 运行日志"；等待新码（同指纹同时间=继续等；5s 冷却内禁点）。NapCat 窗刷新=NapCatApi.RefreshQr（官方接口优先，失败才受控重启该目录 NapCat 一次，qrRefreshGen 防并发/防关窗后复活）；平台窗刷新=确认"重新获取将清除旧登录并重启 DDBOT，继续？"→ApplyPlatformLogin |
| C-DLG-056 | B 站扫码窗（标题"DDBOT - B 站扫码登录"，提示"请用手机 B 站 App 扫描下方二维码登录（为防风险，请使用小号）。"） | — | 由 botTimer 监测 DDBOT 目录下 qrcode.png（只弹 DDBOT 启动后的新码；此文件**只用于 B 站扫码**，QQ 登录全由 NapCat 负责【已定】） |
| C-DLG-057 | 微博扫码窗（标题"DDBOT - 微博扫码登录"，文件 weibo_debug.png） | — | 同上；【已定 2026-10-24】扫码登录必须写 weibo.mode: login（缺省回落 guest 模式码不跑）；成功标记=日志"已写入配置 weibo.sub"（DDBOT 微博模块从不打"微博扫码登陆成功"）；DDBOT 自弹的系统看图窗**允许保留**（bd0c08a：自动关闭分支整体移除，窗口归属不可证明不操作外部窗，与码窗并存=记录在案的安全限制） |
| C-DLG-060 | 平台登录管理窗"<B站/微博>订阅配置"（480×205，FixedDialog，CenterParent，Card 底） | — | 扫码登录=清旧凭据+重启 DDBOT 取新码（§14.3）；同一平台码窗单例（loginWindows） |
| C-DLG-061 | 说明（16,14,448×100） | — | 字面："扫码登录：获取新码或切换账号，将重启 DDBOT。\n清除登录：清空本地登录凭据并关闭自动扫码，保留其他设置。\n这不会撤销网站上的会话，也不会删除已有订阅。\n停用配置请点击平台状态灯；实际推送请使用 QQ 订阅命令关闭。" |
| C-DLG-062 | 按钮"扫码登录"（Name=StartPlatformLogin，16,126,136×32，Accent） | — | 确认"将清除 X 的旧登录凭据并重启 DDBOT 获取二维码，继续？"→ApplyPlatformLogin(section,true)（R7 决策先行：yaml 可写预检失败=零副作用；成功→双钮禁用+状态"正在重新获取二维码…"+弹码窗） |
| C-DLG-063 | 按钮"清除登录"（Name=ClearPlatformLogin，172,126,136×32） | — | 确认"清除 X 本地登录并重启 DDBOT？其他设置及已有订阅会保留。"→ApplyPlatformLogin(section,false)：ClearLogin（凭据置空+qrlogin=false+读回校验 VerifyCleared）→旧码删除→不自动扫码 |
| C-DLG-064 | 按钮"查看订阅用法"（328,126,136×32） | — | ShowCmd（B 站：/bili b站主页链接或UID、/bili all on、/bili list、/bili unfollow、/bili watch；微博：/weibo 用户主页链接、/weibo all on、/weibo list） |
| C-DLG-065 | 状态行（Name=LoginState，16,172,448×24） | — | "当前：已保存登录凭据"/"当前：未保存登录凭据"/"当前：配置已停用"/"正在重新获取二维码…"/"正在清除本地登录…" |
| C-DLG-090 | 认主窗"新手教程 - 认主"（430×230，FixedDialog，CenterScreen，TopMost） | — | 打开前 /whosyourdaddy 已复制；X/Alt+F4=稍后再说（不结束教程）；真模态期间码窗降置顶不关窗、关闭后还原【已定 2026-10-24】 |
| C-DLG-091 | 文本"已检测到 B 站凭据，请确认 DDBOT 已重启。使用 QQ 大号私聊机器人发送：/whosyourdaddy（指令已复制。收到机器人确认后，再点完成。）" | (18,14,400×120) | 复制失败时改"复制失败，请手动输入。" |
| C-DLG-092 | 按钮"复制指令"（60,160,130×34） | — | 重写剪贴板 |
| C-DLG-093 | 按钮"我已完成认主"（230,160,150×34，Accent） | — | 唯一结束路径→最终指令窗→Finish("教程完成！DDBOT 已就绪。") |
| C-DLG-100 | 命令速查窗（ShowCmd）"<标题> - 使用说明"（520×320，CenterParent） | — | 通用窗：虎牙/斗鱼/acfun/YouTube/B站/微博用法与最终指令共用 |
| C-DLG-101 | 说明行（12,10,496×44，8pt） | — | note+「（发送方式：私聊机器人，或群内 @机器人 后发送）」 |
| C-DLG-102 | 命令列表 ListBox（12,60,496×150，Consolas 10） | — | Items=传入命令数组 |
| C-DLG-103 | 按钮"复制全部指令"（12,222,140×28） | — | 全部命令拼接复制+弹"已复制到剪贴板。" |
| C-DLG-104 | 按钮"关闭"（160,222,100×28） | — | 关窗 |
| C-DLG-105 | 按钮"NapCat自动拉起：开/关"（Name=NapCatAutoSwitch，12,H−36,236×28） | NapCatAutoRestart | R12：显示真实配置态；点击 ToggleAutoPull（写 ini 失败→回滚内存值+弹"NapCat自动拉起保存失败：配置文件不可写。已恢复原值…"）；新装默认关、教程不偷偷置 1 |
| C-DLG-106 | 按钮"DDBOT自动拉起：开/关"（Name=DDBotAutoSwitch，260,H−36,236×28） | DDBotAutoPull | 同上 |
| C-DLG-110 | 部署教程窗"DDBOT 部署教程（跟着点，一步到位）"（640×560，CenterParent） | — | 五步引导（装 NapCat→装 DDBOT→连接两者→认主→订阅）+命令速查+排错，全文见 SubsPage.cs:699-736 |
| C-DLG-111 | 内容列表（10,8,620×460，YaHei 9.5） | — | 静态文本行 |
| C-DLG-112 | 按钮"复制全文"（10,476,90×30） | — | 全部行拼接复制 |
| C-DLG-113 | 按钮"关闭"（110,476,90×30） | — | 关窗 |
| C-DLG-114 | 按钮"去『机器人订阅』页"（210,476,160×30） | — | 关窗+切到机器人订阅页 |
| C-DLG-140 | 教程引导窗（ShowGuide）"新手教程"（宽 430，高按文本实测） | — | 【已定 2026-10-24】**非模态**（f.Show 非 ShowDialog）CenterScreen：气泡与码窗并存，不抑制不降置顶；新 tip 顶替旧气泡（guideForm 关旧开新，guideOpen 于 FormClosed 复位）；退出教程/宿主销毁/代次切换收尾=气泡看门狗自关+回调代次校验（bd0c08a 已修，受控原生 3PASS【当前候选】） |
| C-DLG-141 | 正文 Label（18,14,396×textH+6） | — | 各步文案（§12.4） |
| C-DLG-142 | 按钮"< 上一步"（18,btnY,96×30） | — | 关窗+StepSkip(−1) |
| C-DLG-143 | 按钮"知道了"（166,btnY,96×30） | — | 关窗+GuideDismissed()（可推进自动走，不可走明确提示） |
| C-DLG-144 | 按钮"下一步 >"（314,btnY,96×30，Accent） | — | 关窗+StepSkip(+1) |
| C-DLG-150 | 气泡 BubbleTip（教程内非模态控件） | 宽≤520 | 白底+Accent 描边+尾巴指向目标；文案区+跳步行 |
| C-DLG-151 | 气泡跳步链接"< 上一步" | 右下角 | Onboarding.StepSkip(−1) |
| C-DLG-152 | 气泡跳步链接"下一步 >" | 右下角 | Onboarding.StepSkip(+1) |
| C-DLG-153 | MessageBox"当前找不到 NapCat。请先安装 NapCat（回到第 4 步），或按新手教程引导安装；装好后再点【下一步】。" | — | R03 单次提示 |
| C-DLG-154 | MessageBox"教程完成！DDBOT 已就绪。"（Finish 可选消息） | — | 完成 |
| C-DLG-155 | MessageBox"授权已成功，但配置写入失败，Token 未保存。请确认程序目录可写、配置文件未被占用后，重新点【登录获取】。"（保存失败，Warning） | — | R02 落盘失败必须可见 |

### 13.2 推特系合并对话框（C-DLG-070..089，560×430"推特订阅配置（Twitter / TwitCasting）"）

顶部提示："两项均为推特系订阅，可分别启用。nitter 镜像易失效，失效时需更换 baseurl 或补 useragent/cf_clearance。"

| ID | 控件 | 位置 | 行为 |
|---|---|---|---|
| C-DLG-070 | 窗体（FixedDialog，CenterParent） | 560×430 | 模态 |
| C-DLG-071 | 顶部提示（10,8,540×34，8.5pt） | — | 静态 |
| C-DLG-072 | GroupBox"① Twitter（Nitter 订阅）"（10,48,540×120） | — | 容器 |
| C-DLG-073 | 状态"当前状态：已启用/未启用"（12,24,180×20，绿/灰） | — | HasSection("twitter") |
| C-DLG-074 | 标签"nitter 镜像："（12,50,120×20） | — | 静态 |
| C-DLG-075 | 输入框 baseurl（130,48,300×22，Consolas） | — | 预填 twitter.baseurl（空=https://nitter.net/，去引号） |
| C-DLG-076 | 按钮"启用/停用"（440,48,90×24） | — | 启用=EnsureSection(twitter, baseurl+interval 300s+useragent/cfclearance 空)并挂 FFmpeg 检查；停用=RemoveSection（整段连同上方注释块删除）；都记"重启 DDBOT 生效" |
| C-DLG-077 | 命令说明（12,80,510×34，8pt） | — | "命令：/twitter 用户名或链接 · /twitter all on、off · /twitter list\n若镜像失效：浏览器访问 lightbrd.com 取 cookie，把 useragent / cf_clearance 填进 application.yaml 的 twitter 段" |
| C-DLG-078 | GroupBox"② TwitCasting（授权码模式，需注册应用获取）"（10,176,540×168） | — | 容器 |
| C-DLG-079 | 状态"当前状态：已配置 clientId/clientSecret/未配置"（12,24,200×20） | — | TwitcastingConfigured |
| C-DLG-080 | 标签"clientId："（12,52,110×20） | — | 静态 |
| C-DLG-081 | 输入框 clientId（125,50,300×22） | — | 预填 twitcasting.clientId |
| C-DLG-082 | 标签"clientSecret："（12,80,110×20） | — | 静态 |
| C-DLG-083 | 输入框 clientSecret（125,78,300×22） | — | 预填 |
| C-DLG-084 | 按钮"打开注册页"（12,108,120×24） | — | 打开 https://twitcasting.tv/developer.php |
| C-DLG-085 | 说明"developer.php 注册应用后复制两项（文档：apiv2-doc.twitcasting.tv）"（140,112,390×20，8pt） | — | 静态 |
| C-DLG-086 | 按钮"保存并启用/停用"（440,108,90×24） | — | 已配置→停用（RemoveSection+关窗）；未配置→两项都必填（否则"clientId 与 clientSecret 都要填写（点『打开注册页』注册应用获取）。"）→EnsureSection(twitcasting, clientId/clientSecret/broadcaster(title false,created true,image false)/nameStrategy "name")→关窗 |
| C-DLG-087 | 命令说明"命令：/tc 用户ID 或直播间链接 · /tc all on、off · /tc list"（12,138,510×20，8pt） | — | 静态 |
| C-DLG-088 | 按钮"完成"（10,352,160×30，AcceptButton） | — | 关窗 |
| C-DLG-089 | 按钮"关闭"（180,352,80×30，CancelButton） | — | 关窗（等同取消，未点启停则无变更） |

### 13.3 询问/结果框（MessageBox 规格表）

| ID | 标题 | 文案（字面/模式） | 按钮 | 语义 |
|---|---|---|---|---|
| C-DLG-130 | 安装确认 | DDBOT 全新："确定全新安装 DDBOT <tag>（<变体> 版）？目标目录：<dir>…"；更新："…将关闭 DDBOT，把现有程序移入备份文件夹（<路径>），再用新程序替换——组件目录里只保留新版本。application.yaml / template / 数据库不会被改动。"；NapCat 全新/更新；QQ："…约 300MB…" | Yes/No | 否=零动作 |
| C-DLG-131 | 覆盖确认 | "模板文件已存在：…如果你之前手工修改过该模板，这些修改会全部丢失！确定覆盖吗？" | Yes/No | 否=保留现有 |
| C-DLG-132 | 清除已下载内容 | "删除下载缓存目录中的 N 项（共 X MB）？…删除不影响已安装的组件。" | Yes/No | 否=无动作 |
| C-DLG-133 | QQ 下载失败 | "QQ <ver> 全部渠道下载失败（腾讯 CDN 已下线该链接或本机无法直连）。下载链接已复制到剪贴板，可粘贴到浏览器地址栏或迅雷等下载器下载尝试（迅雷等多源下载器可以绕过部分 CDN 防盗链）。也可以在 QQ 版本下拉里换其他版本/条目…" | OK | 链接自动复制（UI 线程投递） |
| C-DLG-134 | 注入测试成功 | "模板已执行，offline_notify.log 新增：…（测试行带【测试】前缀；测试不消耗真实冷却）注意：注入完成后 NapCat 会重连 DDBOT 并触发上线事件——online 模板会把掉线冷却重置为 1s…本次测试会把它清零。" | OK | 含冷却重置说明【现状 bug66 行为】 |
| C-DLG-135 | 注入测试：未确认执行 | 失败："注入失败，请查看日志（DDBOT 是否在跑、WS 地址是否正确）。"；超时："事件已发出但 15 秒内未见 offline_notify.log 更新。请检查：DDBOT 是否在跑、WS 地址…、template 目录的 notify.bot.offline.tmpl 是否为 v6.1。" | OK | finally 恢复 conf+断 WS |
| C-DLG-136 | 停用/恢复配置 | "停用/恢复 <平台> 配置？停用会注释保留该段，恢复会还原。重启 DDBOT 后生效。红灯仅表示配置停用，不保证现有订阅停止推送；请在 QQ 中使用对应平台的 all off 命令。" | Yes/No | 灯点击 |
| C-DLG-137 | 已配置（WS） | "<WriteWsClient 消息> NapCat 必须重启才会用新地址连接；DDBOT 需重启（或启动）以应用新配置。是否马上重启相关组件？" | Yes/No | 教程中跳过询问直接重启；非教程中该 MessageBox 显示前降置顶码窗、关闭后还原（95ede33 死锁修复）【当前候选】 |
| C-DLG-138 | 一键重启 | "确定重启全部组件？(DDBOT + DD_Screen + NapCat)" | Yes/No | 主页按钮 |
| C-DLG-139 | 配置不完整 | "以下项未填写，邮件将无法发送：<缺项列表>。仍要保存吗？" | Yes/No | 保存链 |
| C-DLG-156 | 配置缩进异常 | "<PreflightYaml 详情>是否自动补齐缩进（先备份原文件，其它内容不动）？" | Yes/No | 否=中止启动/写入（Ambiguous 一律中止不询问） |
| C-DLG-157 | 配置格式异常/修复失败/修复未生效 | "application.yaml 存在需要人工确认的格式问题，已中止本次启动：<详情>"等 | OK | 隔离模式只记日志不弹窗 |
| C-DLG-158 | 操作未执行（重启归属） | "请先设置有效的 DDBOT 目录和 application.yaml。"/"DDBOT 正在重启，请稍后重试。"/"登录变更检查未完成：<原因>" | OK | RestartDDBotForLogin 前置 |
| C-DLG-159 | 恢复默认配置（WS） | 四项默认值列表+"确定继续？" | Yes/No | C-SUB-011 |
| C-DLG-160 | 无法安装/提示类 | "版本列表为空，已自动在后台刷新版本数据。…请等主窗口日志出现 … 的最新版本信息后，在『…』下拉中选择版本，再点『安装 …』。"/"请在『…』下拉中选择要安装的版本…"/"该版本是 GitHub Actions 构建产物，下载必须携带 GitHub Token。…"/"尚未设置安装主目录，此项必填…"/"无法解析安装目录…"/"该版本没有可用的 Windows 安装包。"/"该条目没有可用的下载地址。" | OK | 各安装入口前置校验，原因与弹窗一一对应 |
## 14. 登录与在线判定语义【已定 R07/R09】

### 14.1 三种证据严格分开（不得混写）

| 证据 | 判定源 | 含义 | 用途 |
|---|---|---|---|
| **机器人 ONLINE** | NapCatApi.OnlineAny()：NapCat WebUI CheckLoginStatus（isLogin 且 coreReady）优先；WebUI 不可用回落 DDBOT 日志 Bot online（当天+昨天尾部 256KB，5s 缓存） | 机器人 QQ 已真实登录且核心就绪 | N_Qr 推进、关登录码窗、QQ 回填 |
| **平台登录成功** | B 站=BotConfig.BiliConfigured()（SESSDATA+bili_jct 双字段有效）+DdbotLog.LastBiliScanOkAt（"B站扫码登陆成功"日志）；微博=sub 有效+DdbotLog.LastWeiboScanOkAt——成功标记为日志"**已写入配置 weibo.sub**"（DDBOT 微博模块从不打"微博扫码登陆成功"，95ede33 已改对标记【当前候选】） | 该平台凭据本轮真实写入 | 平台码窗本轮自动关窗（R11） |
| **WS 已连** | Util.NapCatWsConnected()：存在指向 NapCatWsUrl 端口的回环 ESTABLISHED 连接（2s 缓存） | NapCat→DDBOT 管道通 | 状态观察用；**单独存在不推进任何流程** |

SCANNED（qrLoginAccepted，已扫码待手机确认）不属于任何一种成功：码窗只把状态行改为"已扫码，请在手机上确认登录"，不关窗、不取号。 NapCat 登录态探测协议（Util.cs:703-1012）：POST /api/auth/login（hash=sha256(webuiToken+".napcat")）取 Credential（50 分钟复用）→POST /api/QQLogin/CheckLoginStatus；凭据读 NapCatDir 下 config/webui.json（port 默认 6099；host 强制回环；请求 Proxy=null 防系统代理吞回环）。后台探测节流：正常 2s、连续失败 3 次后退 15s。

### 14.2 机器人 QQ 回填（R09）

TickNapCatSession（botTimer 节拍）：OnlineAny 且未回填且无在途且过了退避→FillNapCatQqAsync（后台 GetQQNumber：GetQQLoginInfo 的 online+uin，5-12 位纯数字校验）；掉线→napQqGen++ 作废在途回调。ApplyNapCatQq：代次/请求号归属确认（旧回调丢弃并日志）→取号失败→15s 退避重试（保留原值）→与 ini 相同→仅同步显示不重复保存→保存失败→回滚内存值+15s 退避+日志"机器人QQ号保存失败，已恢复原值…"→成功→"已回填机器人QQ号并保存"或"机器人QQ号已更新（检测到账号切换）并保存"+SyncNapCatQqField（同步组件路径页输入框）。每在线周期最多一次（成功置 napQqFilled）。WebUI 探测不可用（webui.json 缺失/端口 token 不符）时取号回落 DDBOT 日志 "Bot online: <uin>"（DDBOT 进程在跑+只读今昨日志尾；探测明确离线时不回落防旧日志误填）【95ede33 已实现】。

### 14.3 平台扫码闭环（R6/R7/R8/R11）

- 开窗基线（QrPopup.ResetPlatformBaseline）：创建/重开时凭据**为空**才记 PlatformOpenedEmptyAt；旧 Cookie 残留开窗基线=null，永不自动关窗。
- 本轮成功关窗（TickPlatformQrSuccess，三条件缺一不可）：①基线存在；②本轮凭据变有效；③平台成功事件（日志时间戳）不早于基线。满足→消费基线+NotifySuccess（✔→900ms 自关）；码文件仍在也关；关窗后旧码因 mtime 已消费不重弹。
- 扫码登录/清除登录动作（ApplyPlatformLogin）：会话代次 loginGen 每次入队自增；**只读决策先行**（EnsureYamlReadyForWrite：拒绝/歧义=零副作用，不停启组件不写凭据不删码）；Task 内：目录不变校验→StopOwnedDDBot（旧进程可能写回 Cookie）→ClearLogin（预检→凭据键置空+qrlogin 按请求置值→原子写→读回校验 VerifyCleared）→旧二维码文件删除（失败=记"旧二维码无法清理，请以新生成的二维码为准"并中止）→会话武装（基线=现在，**此处凭据必为空**，快速登录写入不抹基线）→completed：成功按 qrLogin 提示"已请求生成新的平台二维码/已清除平台本地登录，自动扫码已关闭"；失败 LoginWriteFailed 弹"操作未全部完成…"。DDBOT 重启由 RestartDDBotForLogin 收尾（wasRunning 或 startIfStopped 时启动）。
- 微博 mode: login【已定 2026-10-24】：扫码登录（qrLogin=true）写 weibo 段时必须同时写 `mode: login`——DDBOT 侧 weibo.mode 未配置且 sub 为空回落 guest 模式，扫码登录（weibo_debug.png）根本不跑（95ede33 ClearLogin 已实现）。
- 切换账号通道【已定 2026-10-24】：已有凭据时开窗（基线 null）不再"永不自动关"——开窗记录凭据快照（CredSnapshot：bilibili=SESSDATA+bili_jct 拼接、weibo=sub）与开窗时刻；平台成功事件晚于开窗**且**快照变化（=换了号）才自动关；同号重登（值不变）不自动关。旧 Cookie/单字段/失败/错平台仍不关窗【95ede33 已实现】。
- 竞态防护：防并发（单飞 DDBotRestartBusy）、旧回调不复活（代次+请求号+目录再校验）、refreshAfter 防连点、qrRefreshGen 防关窗后旧刷新触发重启。

### 14.4 快速登录

无码只是**展示情况**，不是成功判据【已定 2026-10-24，修正 v2.1 规范错误】：推进必须满足**当前目标会话真实 ONLINE**（OnlineAny：NapCat 直查 isLogin 且 coreReady 优先；回落日志判据时保留会话纪律——DDBOT 进程在跑+只读今昨日志尾）。OFFLINE/UNKNOWN/SCANNED 待确认/刚启动还没出码/二维码在自定义路径，都不得推进；**旧会话/历史 ONLINE 日志不能代替当前 ONLINE**（掉线重开的新会话必须重新取到当前在线证据）。真实 ONLINE 时码窗/码文件完全解耦（无码快速登录也照常回填 QQ 号）。exact bd0 实测：OnlineOverride=false 仍 N_Qr→Connect=1 FAIL（证据 docs/evidence/20261024-codex-noqr-offline-0314/results.json）——R13 修复进行中，本文按规范目标书写。R06 术语：目标账号一律称"机器人QQ"，手机端称"手机QQ"，不误改程序名与配置键。

## 15. 配置键目录

### 15.1 ini 键（ddbot-manager.ini）

`Defaults.Items`（Util.cs:446-476）共 **50 键**；另有 **5 个运行期写入键**（AvatarStyle/CloseAction/TutorialStep/Onboarded/NapCatWsToken，不在 Defaults 中，首次写入时落盘——NapCatWsToken 由订阅页"连接到 DDBOT/恢复默认配置"写入）。**合计 55 个可持久化键**。🔴 澄清：任务书"Defaults 55 键"的说法不准确——Defaults 实数 50（逐行清点），55 是"Defaults+运行期键"的总数，本表为准。

**路径与组件（13）**

| 键 | 默认 | 类型/约束 | 作用 | 可见控件 | 保存时机 |
|---|---|---|---|---|---|
| DDBotDir | "" | 目录 | DDBOT 安装目录（判据=DDBOT*.exe+application.yaml） | C-TP1-001 | 保存并同步；安装/检测后由程序写回 |
| NapCatDir | "" | 目录 | NapCat 安装目录 | C-TP1-002 | 同上 |
| DDScrDir | "" | 目录 | DD_Screen 目录 | C-TP1-003 | 同上 |
| QrPngPath | "" | 文件路径 | NapCat 登录码观察文件（默认 <NapCatDir>\cache\qrcode.png） | C-TP1-004 | 保存并同步；检测补全 |
| DDScrUrls | http://127.0.0.1:5000 | 文本 | DD_Screen 轮询地址 | C-TP1-011 | 保存并同步 |
| DDScrChrome | "" | 文件路径 | DD_Screen 的 chrome.exe（自动发现） | N/A（内部） | 检测补全 |
| NapCatQQ | "" | 5-12 位数字 | 机器人 QQ 号（quickLogin 固化/回填） | C-TP1-005 | 保存并同步；R09 回填即时 |
| ManagerHome | "" | 目录 | 主目录（DDMdownload/DDMbackup/组件子目录根） | C-TP4-102 | 保存并同步；强引导 |
| DDBotWsAddr | 127.0.0.1:15630 | host:port | DDBOT 监听地址 | C-SUB-005 | 连接到 DDBOT 即时+保存 |
| NapCatWsUrl | ws://127.0.0.1:15630 | ws URL | NapCat 侧连接目标 | C-SUB-002 | 同上 |
| DDBotWsToken | "" | 文本 | DDBOT 侧 WS 校验令牌 | C-SUB-006 | 同上 |
| NapCatWsToken | "" | 文本 | NapCat 侧 OneBot 令牌 | C-SUB-008 | 同上 |
| RelayPort | 8787 | 1-65535 | 中继监听端口（坏值回落 8787） | N/A（内部） | 保存并同步 |

**邮件与通知（9）**：MailFrom""/MailFromName "DDBOT 通知"/SmtpHost smtp.163.com/SmtpUser""/SmtpPass""/SmtpPorts "465,587,25"/NotifyTo""（全部可见 C-TP2-001..007，保存必填前四+收件人确认）；ColaUid""/ColaAppKey""（C-TP3-001/002）。

**保活与行为（8）**：NapCatAutoRestart 0、DDBotAutoPull 0、DDScrAutoPull 0（【R12】新装默认全关，值≠"0"/"1"按字面判定；C-TP1-006/008/009+C-DLG-105/106）；NapCatMaxRecover 5；InjectOffline 0（生产掉线注入开关）；BotCheckSec 5（保活周期秒，<3 按 5）；LogLines 200（UI 日志队列）；AutoStart 0（开机自启）。

**版本与仓库（15）**：DDBotRepo cnxysoft/DDBOT-WSa、NapCatRepo NapNeko/NapCatQQ、QQRepo Rodert/qq-versions（C-TP4-001..003）；GithubMirror https://gh-proxy.com/（映射值：auto/""/URL）、GithubToken""、GithubClientId""（空=用内嵌分发默认）、ManagerHome 已列；DDBotVersion""/NapCatVersion""（当前版本记录）；DDBotVariant cgo（安装偏好）/DDBotInstalledVariant""（实际已装）/DDBotBackupVersion""/NapCatBackupVersion""/DDBotInstalledExe""（实际 exe 名）；DDBotBackupKeep 3/NapCatBackupKeep 1；DDBotShowCount 5/NapCatShowCount 5/QQShowCount 5。

**其他（4）**：Migrated""（迁移标记，读后重置）；QrNotifyCoolMin 30（扫码通知冷却分钟）；OfflineCoolMin "15m"（掉线模板冷却，Go duration）；运行期：AvatarStyle（04-normal/04-night/06-normal/06-night）、CloseAction（exit/min）、TutorialStep（0-9 数字 flag）、Onboarded（1）。

### 15.2 DDBOT application.yaml（只写已知段，段落存在即启用）

- websocket：mode=ws-server、ws-server=<host:port>（连接到 DDBOT 双写）。
- bilibili：SESSDATA/bili_jct（凭据，清除置 ""）、qrlogin true/false、interval；停用=整段 `# ` 注释包裹+边界标记。
- weibo：sub/cookie/cookies/SUBP、qrlogin、**mode（扫码登录必须写 login，缺省 guest 码不跑）**；twitter：baseurl/interval/useragent/cfclearance；twitcasting：clientId/clientSecret/broadcaster(nameStrategy)；proxy：type（只读判定）。
- 读写纪律【已定 R10】：保留注释/缩进/换行/编码/BOM；段级缩进跟随段内现状（默认 2 空格）；写入前预检（§17.3）；原子写（临时文件+File.Replace，3 次重试）+备份 .mgrbak；清除后读回校验；绝不全局重排、绝不动无关段、绝不改 Cookie 值本身。

### 15.3 notify.conf（DDBOT 根目录=进程 CWD，管理器生成）

键：smtp_host/smtp_user/smtp_pass/notify_to/relay_port/cd_offline/cola_uid/cola_appkey（+测试注入时临时 test_mode=1，完成后恢复）。cd_offline 非法回落 15m；UTF-8 无 BOM；文件头注释"由 DDBOT 管理器自动生成，请勿手工编辑"。

### 15.4 NapCat 侧文件（只读或文本级替换）

- config/onebot11_*.json：network.websocketClients 文本级定位替换（§10.1 C-SUB-010）；其余字段原样保留；写前写后 JSON 校验。
- config/webui.json：只读（port/token/host/disableWebUI）；WebUI 打开与登录态探测共用；token 不落盘不入日志。

## 16. 后台行为与通知

### 16.1 线程与定时器

| 单元 | 周期 | 职责 |
|---|---|---|
| MonitorLoop 后台线程 | 5s | 三组件进程快照（DDBOT 用动态 exe 名）+CPU/内存/磁盘 WMI→MonitorSnap（Ready 首拍门控防误报） |
| statusTimer（UI） | 2s | RenderLog 增量渲染、状态行/标题栏状态、消费 G.Pending*（版本列表/标签/镜像测速/探针/Device Flow/配置更新/路径刷新/安装完成） |
| botTimer（UI） | BotCheckSec（默认 5，最小 3） | 保活门控（§16.2）、NapCat 会话回填、崩溃/扫码检测、二维码弹窗调度、DdbotLog.Pump、NapCatApi.Kick |
| 教程轮询（UI） | 800ms | 步骤推进（§12）、遮罩同步兜底 |
| 下载进度刷新（UI） | 500ms | DlPanel 重绘（嵌入模式） |
| NapCatApi 探测（后台） | 2s/退避 15s | WebUI 登录态 |

### 16.2 保活门控（botTimer DDBOT 分支顺序）

1. MigrationInProgress→整段跳过；2. 抑制看门狗；3. InstallInProgress→DDBOT 分支整段跳过；4. DDBotHold 且未运行→托盘"已更新，等待手动启动"（不拉起）；5. 未运行且目录有效→DDBotAutoPull≠"0"→后台 PullDDBot（防重：同名进程已存在跳过），否则只提示一次；6. 在跑→清 Hold。首启逻辑同门控（Main.cs:181-189）。DD_Screen 分支：DDScrAutoPull=="1" 才清理+拉起。拉起路径唯一化：botTimer 是 DDBOT 唯一自动启动者（手动按钮/安装流程除外）。

### 16.3 崩溃与扫码通知（两组独立冷却）

- NapCat 进程消失（基线 NapCatWasRunning，首拍不误报）：静默期（人工重启 240s/恢复 180s）内只记日志；否则【掉线·NapCat崩溃】邮件（15 分钟冷却）+NapCatAutoRecover（退避 10/30/60/120s，上限 NapCatMaxRecover；恢复运行清零）。
- 二维码变化（mtime>基线，且 NapCat 在跑）：静默期同上；否则【掉线·需扫码】邮件（QrNotifyCoolMin 默认 30 分钟）+先 Net.SendOfflineEventViaWS（抢占 WS 发 bot_offline→offline 模板邮件）再 NapCatQrRecover（180s 冷却，重启**不带 QQ 号**直调官方 launcher 弹码；顺序不能反，反了 NapCat 起来即被挤掉=死锁）。
- 弹码判定只弹"本次启动后生成的新码"（码 mtime≥进程启动时间−2s；残留旧码不弹【用户实测废码】）；NapCat 码窗成功关闭后记 mtime=已消费（NapCat 登录成功不删码文件）。
- 微博看图窗【已定 2026-10-24，bd0c08a】：DDBOT 微博扫码会用系统看图程序自动弹 weibo_debug.png 原图（lsp/weibo/concern.go AutoOpen 写死）——因窗口归属不可可靠证明，**自动关闭分支已整体移除**：允许外部查看器保留并与管理器码窗并存（记录在案的安全限制：未知外部窗一律不操作；95ede33 的"标题+晚启动"关闭方案作废）。

### 16.4 掉线通知链路与 GitHub 网络

- 模板链（DDBOT 侧）：bot_offline 事件→offline 模板→通道1 本地中继 http://127.0.0.1:<RelayPort>/send（8s 超时）→失败才通道2 luckycola（取 ColaKey→customMail，10s）；结果追加 DDBOT 目录 offline_notify.log（"已送达/全部通道失败"）；cd_offline 冷却由模板执行（online 模板上线 setCooldown 1s 解锁；or 不短路坑已在模板内规避）。测试注入=写 test_mode=1 跳过冷却且不写冷却键（§16.6）。
- 中继（Net.RelayStart）：HttpListener 127.0.0.1:<port>；坏端口回落 8787；首启被占→弹"端口已被其他程序占用，本实例将退出"并 Exit；运行中保存配置自动重建；SendRelayMail 缺凭据给中文提示（"收件人未配置（设置-邮件凭据）"等）；成功响应 {"ok":true,"port":N} 且 G.Sent++。
- GitHub API 容错（Net.GitHubApi）：尝试链=直连带 Token（8s 短超时防挂住）→直连匿名→镜像（配置镜像或 3 个 API 可用镜像 gh-proxy.com/ghproxy.cn/gitproxy.click，全超时）；404 短路（镜像同 API 无意义重试）；403 文案"匿名限流 60 次/时"；401→AutoClearInvalidToken（rate_limit 复验：200=保留、401=确认失效清除并自动重登、网络异常=保留待再验）；Token 仅用于官方 api.github.com（IsGitHubApiUrl 白名单），镜像只匿名。
- Device Flow（Net.StartDeviceFlow）：POST /login/device/code（scope=repo）→404=badclient（回弹向导）→code 阶段（剪贴板+开浏览器+非阻塞窗）→轮询 interval（默认 5s，min3，slow_down+5）15 分钟：authorization_pending 继续/expired_token/access_denied/其他→error；done→SetTokenAndSave（失败弹 C-DLG-155 并回滚内存）+关窗。DevFlowBusy 期间再点=询问取消。

### 16.5 下载管线（Net.FastDownload + Versions.DownloadResilient）

- FastDownload：.part 原子（成功才 Move/Replace）；500ms 进度（百分比+MB+速度+ETA 进 DlItem）；空响应守卫（0 字节=失败换源）；zip PK 魔数校验；取消（DlCancel 200ms 轮询 Abort）→清 .part 抛 DownloadCancelledException；DlActive 计数与任务注册表。
- DownloadResilient：候选源 BuildDownloadCandidates——系统代理开启=直连提前首位（2026-10-11 用户需求）；常规=配置镜像→测速排序预设（≤4）→直连兜底；腾讯直链/api.github.com 不走镜像；总尝试 ≤5；取消立即上抛中止整个安装。
- 缓存：DDBOT_<tag>_<variant|single>_<sha8>.zip、NapCat_<tag>.zip、QQ_<ver>_x64.exe（>30MB 视完整）；CacheReady 占用重试 3s；解压失败自动删坏缓存并中文指引。

### 16.6 测试注入掉线事件（主页按钮，用户主动功能）

流程：notify.conf 必须已存在（否则"找不到 notify.conf…请先在设置里保存一次。"）→写 test_mode=1→记 offline_notify.log 当前 mtime→临时置 InjectOffline=1（完事后还原）→SendOfflineEventViaWS（成功=抢占 WS+发帧）→失败弹"注入失败…"并恢复 conf+断 WS→后台轮询日志 15s：新增行→弹成功窗（含冷却重置说明）；超时→弹未确认窗→finally 恢复 notify.conf+StopOfflineWS+日志。**测试沙箱内禁发真实邮件**（回归用 SuppressProcessLaunch/隔离模式）。

## 17. 进程归属与停止安全【已定 R9/R10】

### 17.1 唯一定罪入口

`Util.IsOwnedByDir(dir, exePath, cmdLine)`（Util.cs:1999-2005）：① exe 路径规范化后严格位于配置目录下（PathUnderDir：全路径+分隔符边界，防同前缀兄弟目录）；或 ② 命令行**可证明启动链**（CmdLaunchTarget：cmd /c|/k 直接执行、call 转发、start "标题"+脚本双击形态）且目标是目录内真实存在的 .bat/.cmd/.exe。**拒绝**：根相对 \path、盘符相对 C:foo、相对路径（被测进程 CWD 不可知，不得借管理器环境推断）；仅提及/读取/作为参数不归属；扩展名+存在性不能证明被执行。

### 17.2 身份核验与优雅停止

- ProcessIdentity 四重：PID+exe 路径+命令行+启动时间；任一读不到=身份不完整=保守跳过（记 PID 与原因）。
- StopProcessGraceful：**一切副作用（含 CloseMainWindow）前**复检同一实例（PID+StartTime）；有窗先 WM_CLOSE 等 ≤3000ms；超时且仍同实例才 Kill（再等 3s）。PID 重用绝不误杀。
- 入口：StopOwnedDDBot（候选=当前 exe 名+目录内全部 DDBOT*.exe 名，去重后逐个核验）、StopOwnedNapCat(Launchers/Boot)、StopOwnedDdScreenCmds（cmd.exe 全量枚举→命令行预滤→身份复取→归属→停止；预滤不算 Skipped）。StopReport 四计数（Stopped/Skipped/Failed/Gone）与日志"跳过 N 个无法确认归属的进程（不按名称误杀）"。
- **QQ 进程永不主动杀**；GetNapCatLauncherCmds 仅限只读检测，禁止用于 Kill。

### 17.3 YAML 启动/写入闸门（R10）

PreflightYaml 只认已知键（bilibili.SESSDATA/bili_jct、weibo.sub）：Tab 缩进、值含冒号成映射、跨行引号标量、已知键落错段/无段可归属、疑似断行→**Ambiguous 一律拒绝**（不自动改）；同段缩进不一致→Repairable（询问）；目标缩进=段内已知键最大正缩进（无则 2）。RepairYamlIndent 字节级只补行首空格（CRLF/LF 混合/BOM/行尾原样保留）→原子替换+备份→完整复检不通过则还原原字节并报失败。启动入口（StartDDBot/StartDDBotForLogin 写入前）共用该闸门；预检异常也 Abort（不当"没问题"放行）。

### 17.4 UI 线程纪律与会话代次

单飞（Interlocked CAS：DDBotRestartBusy/NapCatRestartBusy/DDScrRestartBusy/DetectBusy/DevFlowBusy）；耗时全后台；代次（TutorialGen/napQqGen/qrRefreshGen/loginGen/deviceFlowCompleted/InstallFailures 一次性消费）作废旧回调；不确定跳过并中文日志；重复点击不排队（提示"…进行中，请稍后重试"或"忽略本次点击"）。测试钩子（生产恒 null/false）：StopOwnedDDBotHook/StartDDBotHook/OnlineOverride/QqNumberOverride/ScannedOverride/StopObserveHook/StopActHook/LoginConfirmHook/LoginFailHook/RepairConfirm/NapQqSyncForTest/SuppressDialogs/SuppressProcessLaunch/DetectCompletionForTest——隔离回归绝不触真实组件。

## 18. 安装 / 回滚 / 备份体系

- 备份根：<ManagerHome>\DDMbackup\<组件>\（主目录未设回退 exe 目录；ValidateBackupRoot/Dir 中文引导+**双向防套娃**：备份根不得在组件目录内、组件目录不得在备份根内）。
- 备份名：DDBOT=yyyyMMdd-HHmmss_原exe名（时间戳前缀+**原文件名**，保证回滚还原程序名）；NapCat=NapCat_时间戳_tag（整目录 robocopy）；记录文件 备份记录.txt（时间戳|版本|文件名）；PruneBackups 按 keep 保留（DDBotBackupKeep=3/NapCatBackupKeep=1；"回滚前_*"归档不参与清理）；ListBackups 严格正则（^\d{8}-\d{6}_DDBOT.*\.exe$ / ^NapCat_\d{8}-\d{6}_）防垃圾文件被还原。
- 安装顺序【已定 2026-10-10】：确认→缓存/下载→MD5（失败中止）→解压安全检查（reparse/绝对路径/.. /非法名/重复项）→挑 exe（期望变体）→PE 自检（MZ+PE+AMD64；坏包不落盘）→备份校验→停止（归属）→旧程序移入备份→Prune→新程序就位→写版本键→全新=直接启动/更新=Hold 保持关闭。
- 回滚：最新备份→版本明示"当前 X → 备份 Y"→停止→当前程序先入备份（可再回滚）→还原→删其它版本→PE 自检→**直接启动**+解除 Hold→版本号回退。
- 失败与取消：任何失败 MarkInstallResult（教程不推进+日志指引"可点『回滚 …』恢复"）；取消清 .part 与临时目录，本地文件未改动。

## 19. 非功能需求

1. **报错**：全中文+真实原因（L10N 映射：文件被占用/远程服务器错误/无法连接/超时/连接被中断）；每个弹窗对应真实原因（"主目录未设置"不得报"未选版本"）；英文异常不糊脸。
2. **性能**：WMI/进程枚举全在后台线程；UI 定时器只贴字符串；日志增量渲染视口零扰动；2GB 内存可跑（exe ~200KB，运行 ~40-80MB）。
3. **可观测**：UI 日志环形队列（LogLines）+manager.log 全量（>2MB 轮转）+offline_notify.log+crash.log；关键动作（停止/跳过/作废/取消/回滚）必有日志。
4. **安全**：TLS12 显式；Token 仅官方 API 域且镜像匿名；第三方请求剥 Authorization；下载校验（PK 魔数/MD5/大小/PE/独占探测/.part 原子）；启动命令行恒常量（数据经环境变量，CmdSafe 去引号；start 路径拒越界 ..）；webui host 白名单字符防注入；凭据不打印不入 Git 不外发。
5. **数据不污染**：绝不写 yaml 无关节节；绝不删码（区分新旧）；绝不按名全局杀进程；备份份数上限；缓存可清；ini 乱码值丢弃；解压目标拒 reparse point。
6. **零依赖**：全部 Windows 内置（WinForms/Drawing/Web/Management/Compression + WScript.Shell/Schedule.Service COM + csc）。
## 20. 验收矩阵

证据四类【已定】：**A 自动**=tests/ 回归宿主（run-tests.ps1，沙箱隔离，SuppressProcessLaunch）；**B 受控原生**=真实控件+隔离模式/探针（uiOnly 夹具、落盘探针）；**C 完整启动**=真实 exe 按绝对路径+身份链原生走查；**D 真人**=真实扫码/真实邮件。每条含前置、动作、通过判据（含失败/取消/并发/持久化维度）与验证方式。B/C/D 未全部通过前不得宣称整体验收。

| ID | 功能域 | 前置→动作→通过判据（失败/取消/并发/持久化） | 验证 |
|---|---|---|---|
| AC-UI-01 | 标题栏 | 启动→拖动/最小化/最大化还原/点✕→拖动生效、按钮随右锚；✕ 弹确认：exit/min/取消三态；勾记住后写 CloseAction 且不再问（持久化） | B |
| AC-UI-02 | 头像 | 点头像/更换形象钮→菜单 4 项；选择→头像变+AvatarStyle 落盘；ini 只读→弹失败提示且显示回滚 | A |
| AC-UI-03 | 状态指示 | 双组件跑/单跑/全停→绿点"运行中"/灰点部分或未运行；首拍前"检测组件状态…" | A |
| AC-UI-04 | 主页布局 | 960×700 与拉伸/最大化→卡片不裁切不重叠、按钮随动（layoutHome） | A+B |
| AC-UI-05 | 日志渲染 | 贴底跟随/中间钉住/长行折行/队列满刷新四场景视口正确 | A |
| AC-UI-06 | 主页按钮 | 8 钮几何+功能（重启三类/一键确认/测试邮件/诊断/中继开关文案色/停止下载无任务提示） | B |
| AC-UI-07 | 托盘 | 菜单 6 项功能；退出→中继停/托盘清/进程退；托盘区刷新 | B |
| AC-UI-08 | 窗体行为 | 8px 边缘拉伸；后台切回首击直达 | B |
| AC-NAV-01 | 导航 | 6 钮切换正确页（"备用通道"→页签"备用通道与模板"）；选中紫条 | B |
| AC-NAV-02 | 退出教程 | 教程中可见；点击→flag=0/遮罩清/Onboarded=1；再点新手教程可重走 | A |
| AC-NAV-03 | 返回教程 | flag≠0 可见；恢复对应步+气泡；flag=0→兜底提示；非法→警告回落 | A |
| AC-NAV-04 | 错页提示 | 教程中切错页→气泡收+提示一次/页；回正确页恢复 | A |
| AC-NAV-05 | 拦截 | 非目标点击拦截+Toast；N_Qr/Owner 自由；目标/覆盖件/气泡/退出教程/重启 DDBOT(Owner) 放行 | A |
| AC-CFG-01 | 保存链 | 必填缺失确认（否=零落盘）；是→ini+notify.conf+中继重建+ResolveAllPaths；落盘失败中止并日志 | A |
| AC-CFG-02 | ini 健壮 | 毒化 ini 乱码值丢弃；无 ini 首启生成占位 | A |
| AC-CFG-03 | 自启 | 未勾且无任务=零动作零报错；勾选=创建（普通权限）；取消=删除；失败含权限引导 | A+B |
| AC-CFG-04 | 镜像保存 | auto/直连/URL/纯域名/不识别 五分支映射正确（不识别保留原值） | A |
| AC-CFG-05 | 测速 | 测速=全测（16 目标）；自动选择回填最低；延迟色标；死镜像不误判最快 | A |
| AC-CFG-06 | 主题 | 嵌入后整窗深色；句柄重建后滚动条仍暗 | B |
| AC-TP1-01 | 路径检测 | 三段式发现/主目录兜底/失败提示；QrPngPath、DDScrChrome 自动补全；检测后 SaveCfg | A |
| AC-TP1-02 | 快捷方式 | 三钮实时值；NapCat→quickLogin.bat 生成（QQ 位置参数）；缺目标中文报错 | A+B |
| AC-TP1-03 | 浏览 | 目录/文件对话框；新建文件夹可用；取消不改文本 | B |
| AC-TP1-04 | 拉起开关 | 三开关 0/1 行为（默认全关；关闭只提示一次；Hold/Install 门控） | A |
| AC-TP2-01 | 邮件字段 | 7 字段读写往返；凭据不进日志/报告 | A |
| AC-TP3-01 | 模板 | 安装=内嵌内容写 template（UTF-8 无 BOM）；覆盖确认；打开未装→提供安装 | A |
| AC-TP3-02 | 冷却键 | 15m/30m/1h 合法；坏值回落 15m 写 conf | A |
| AC-TP4-01 | 检查更新 | 三源条目数与"已列出"口径；失败原因可见（403/404/网络/CI 单列）；NapCat 真实总数 Link 头 | A |
| AC-TP4-02 | CI 条目 | workflow_runs/artifacts 解析（ArrayList 兼容）；无 Token 展示+前置拦截；下载带 Bearer | A |
| AC-TP4-03 | 版本下拉 | 检索/精确选中恢复全量/折行 3 行 … /日期右列不裁/面板高=内容（三维度验证：行内/日期列/面板高） | B |
| AC-TP4-04 | 变体 | 复选框文案切换；安装按偏好选包；缺变体退另一包且日志；Variant 与 InstalledVariant 不混写 | A |
| AC-TP4-05 | 条数 NUD | 默认 5/范围/即时落盘/推荐直链置顶不占名额 | A |
| AC-TP4-06 | 主目录引导 | 空时四入口强引导（新建可用；取消=中止）；输入框实时值优先 | A+B |
| AC-TP4-07 | DDBOT 安装 | 缓存命中/下载/MD5 失败中止/PE 拦坏包/备份迁移/Hold 语义/失败标记/取消清理（全部维度） | A+B |
| AC-TP4-08 | DDBOT 回滚 | 无备份提示；版本明示；当前入备份；还原原名；删多余；启动；版本回退 | A+B |
| AC-TP4-09 | NapCat 安装/回滚 | robocopy 失败中止；config 保留/全新带默认；回滚"回滚前_"归档；失败开网盘页 | A |
| AC-TP4-10 | QQ 安装 | 多渠道顺序；缓存>30MB 重开；<10MB 判错误页；全失败复制链接+弹窗 | A |
| AC-TP4-11 | 下载 | 取消清 .part 中止安装；多源失败换源；进度面板翻页/键盘 | A |
| AC-TP4-12 | 缓存/备份入口 | 清除确认与计数；打开备份文件夹（含份数日志/校验引导） | B |
| AC-SUB-01 | WS 双写 | 成功链写 json+yaml+ini；教程自动双重启；非教程确认框 | A |
| AC-SUB-02 | 双写失败 | 单侧失败按侧提示；不推进教程；不假成功 | A |
| AC-SUB-03 | 状态灯 | 只认指向①的启用客户端；其他 bot 连接不干扰；实时刷新 | A |
| AC-SUB-04 | 恢复默认 | 确认→四框+四键重置；取消零动作 | A |
| AC-SUB-05 | 平台卡 | 灯四态；灯点击停用/恢复（确认/失败/持久化）；虎牙斗鱼 acfun 不可点 | A |
| AC-SUB-06 | 登录管理 | 扫码登录/清除/用法三钮链路；状态行五态 | A |
| AC-SUB-07 | 推特对话框 | 启用写段+FFmpeg 检查；停用删段；TC 必填与写入；取消无变更 | A |
| AC-SUB-08 | 命令窗 | YouTube 代理提示；四平台命令内容正确 | A |
| AC-SUB-09 | 部署教程 | 窗体渲染/复制全文/去订阅页跳转 | B |
| AC-QR-01 | 码窗 | 指纹刷新/过期 120s 文案（按平台称呼）/5s 冷却/半截文件不炸 | A+B |
| AC-QR-02 | 刷新 | NapCat 官方接口优先；restarting 不叠加重启；失败受控重启一次；关窗作废在途 | A |
| AC-QR-03 | 新码 | mtime≥进程启动−2s 才弹；成功后已消费不重弹；残留废码不弹 | A |
| AC-QR-04 | SCANNED | 已扫码待确认→只改提示不关窗不当成功 | A |
| AC-LOGIN-01 | ONLINE | 直查 isLogin+coreReady；WebUI 不可达回落日志；进程存在/旧码不判成功 | A |
| AC-LOGIN-02 | QQ 回填 | 校验/15s 退避/写失败回滚/账号切换文案/周期一次/旧回调丢弃 | A |
| AC-LOGIN-03 | 平台关窗 | 三条件缺一不可：旧 Cookie 基线 null/单字段/旧回调/他平台 不误关；码在也关；同号重登不自动关 | A |
| AC-LOGIN-04 | 决策先行 | 拒绝/歧义=零停零启零写零删（钩子计数） | A |
| AC-LOGIN-05 | ClearLogin | 读回校验失败不报成功；旧码删除失败中止；qrlogin 置值正确 | A |
| AC-DEV-01 | Device Flow | code 弹窗+剪贴板+开浏览器；done 自动关+落盘；取消/超时/拒绝/过期文案 | A |
| AC-DEV-02 | badclient | 404→回弹向导带错误；改后自动重发 | A |
| AC-DEV-03 | Token 落盘 | 保存失败弹窗+内存回滚；成功同步输入框 | A |
| AC-DEV-04 | 401 复验 | rate_limit 复验：200 保留/401 清除+重登/网络异常保留 | A |
| AC-NFY-01 | 中继 | 启停/坏端口回落 8787/首启占用退出/重建/缺凭据中文报错 | A |
| AC-NFY-02 | 崩溃通知 | 15min 冷却；人工重启静默；恢复清零 | A |
| AC-NFY-03 | 扫码通知 | 冷却默认 30min；先 WS 注入后自动重启（顺序错误=死锁回归） | A |
| AC-NFY-04 | 模板链 | 双通道降级；offline_notify.log"已送达/失败"语义；test_mode 绕冷却不写冷却键 | A |
| AC-NFY-05 | 测试注入 | 无 conf 拦截；成功窗含冷却重置说明；finally 恢复 conf+断 WS | A+B |
| AC-NFY-06 | SMTP | 诊断逐端口成败日志；测试邮件经中继 | B+D |
| AC-OWN-01 | 归属判定 | exe 在目录内/cmd 启动链/仅提及/相对路径/盘符相对/UNC 正反例 | A |
| AC-OWN-02 | 优雅停止 | WM_CLOSE 优先 3s；超时强杀；PID 重用复检不误杀 | A |
| AC-OWN-03 | 停止后台化 | 慢关窗实例（≥3s）UI 不阻塞 | A+B |
| AC-OWN-04 | 单飞+代次 | 重复点击不排队；退出/切步作废在途完成回调（已开始的停止不可回滚但不派发后续） | A |
| AC-OWN-05 | 自动恢复 | 退避 10/30/60/120；上限；恢复清零；QR 恢复 180s 冷却+不带 QQ 号 | A |
| AC-YML-01 | 预检三态 | Valid 放行/Repairable 询问/Ambiguous 拒绝（Tab/冒号/跨行引号/错段/断行五类） | A |
| AC-YML-02 | 修复 | 字节级补缩进；复检不过还原原字节；混合缩进目标=段内最大 | A |
| AC-YML-03 | 原子写 | 临时文件+Replace+备份；IOException 重试 3 次；读回校验 | A |
| AC-YML-04 | 停用标记 | 注释包裹/还原；边界标记不误伤相邻段/用户注释 | A |
| AC-YML-05 | 端口一致 | ①与②端口不一致警告；host 缺端口补 15630 | A |
| AC-TUT-01 | 首启询问 | 是/否/文字版/X 四分支；否→仅路径缺失提示；SMTP 不参与 | A |
| AC-TUT-02 | AskHave | 弹出即 flag=1；是→V_Detect；否→N_Login | A |
| AC-TUT-03 | StepFlag | 数字表与源码一致；恢复/非法回落/flag0 兜底/保存失败日志 | A |
| AC-TUT-04 | 安装步 | 双通道推进；快装观测；失败不推进+重试气泡；下载进度进气泡 | A |
| AC-TUT-05 | N_Qr | 当前 ONLINE 唯一证据；缺 NapCat 单次提示；快速登录仅在 ONLINE 时收尾 | A |
| AC-TUT-06 | Connect | 成功后代点/自动重启/进 Owner；N_Qr 收尾关对应码窗并推进（引导窗并存不阻塞） | A |
| AC-TUT-07 | 认主 | X=稍后不结束；重进路径；完成→指令窗→flag=0 | A |
| AC-TUT-08 | 最终开关 | 两开关显示真实态；失败回滚显示；新装默认关不偷置 | A |
| AC-TUT-09 | 跳步 | 前进/后退/链外步（V_Detect→Connect、Owner→完成）；目标检测照常 | A |
| AC-TUT-10 | 遮罩 | 挖洞对准目标（首帧延迟一拍）；两次教程一致；无洞不遮罩 | A+B |
| AC-QR-05 | 微博扫码 | 扫码登录写 mode: login（缺省 guest 码不跑）；成功标记="已写入配置 weibo.sub"；跨平台文案称呼正确（微博账号，不写"机器人QQ"） | A |
| AC-LOGIN-06 | 切换账号 | 已有凭据开窗→凭据快照变化+成功事件晚于开窗才自动关；同号重登不关；未知外部窗不操作 | A |
| AC-TUT-11 | 引导窗生命周期 | 引导窗非模态与码窗并存；新气泡顶替旧气泡；退出教程/宿主销毁/代次切换后气泡看门狗收尾、旧按钮回调无效（bd0c08a 已修，受控原生 3 PASS） | A |
| AC-TUT-12 | 离线无码不推进 | OnlineOverride=false+NapCat 在跑+无码 → 点【知道了】/GuideDismissed 停留 N_Qr 不推进（exact bd0 1 FAIL 回归用例） | A |
| AC-TUT-13 | 延迟出码不推进 | 刚启动未出码/SCANNED 待确认/自定义码路径均不推进；出码且当前 ONLINE 才进入 Connect | A |
| AC-LOGIN-07 | 旧会话不代替当前 ONLINE | 掉线重开的新会话：历史 ONLINE 日志/上一账号证据不得推进；须当前会话重新取到 ONLINE | A |
| AC-NFR-01 | 报错 | L10N 五类映射；弹窗=真实原因（错位反例回归） | A |
| AC-NFR-02 | UI 流畅 | 停止/启动/下载/WMI 全后台；重复点击单飞 | A |
| AC-NFR-03 | 日志 | 队列+manager.log+轮转+crash.log；写失败只提示一次 | A |
| AC-NFR-04 | 安全 | TLS12；Token 官方域；启动常量命令行；PE 校验；reparse 拒绝 | A |
| AC-NFR-05 | 不污染 | yaml 无关节不动；毒化 ini 丢弃；备份上限；缓存可清 | A |

## 21. 待人工 / 未验收 / 真正未知项

1. **【待人工】完整主窗原生走查（C 类证据）**：R01 SMTP 直接用例、R03 真实拉起、教程全链真人走查、托盘双击恢复、125% DPI 实机表现——现有证据均为 A/B 类（沙箱自动化+受控原生），不代表生产真机全链通过。
2. **【待人工】真人扫码/实发邮件（D 类）**：B站/微博真实扫码闭环、SMTP 实发到达率、luckycola 备用通道现网可用性（第三方服务时效性不受控）。
3. **【缺陷未验收/待复证】最大化→还原后日志视口可能重置顶部**：resize 副作用（现观察项）。规范目标=保留用户滚动位置、贴底才跟随；该问题**无用户授权不得定为"记录不修"**，须复证后按缺陷流程处理。
4. **【建议·待用户确认】**：①版本下拉"稳定版"当前可能长期落后于预览/CI（组间按日期混排已缓解）；②配置键账目已核实：Defaults 50 + 运行期 5（含 NapCatWsToken）= 55 可持久化键（任务书"Defaults 55 键"表述不准，已按实数澄清）——如需补键须走需求变更；③测试注入会把真实掉线冷却清零（上线事件重置冷却的模板设计行为），如需隔离须改模板语义（暂不改）。
4. **【外部依赖风险】**：GitHub 镜像时效（失效是常态，测速挑活）、qq-versions 归档范围、腾讯 CDN 防盗链策略、nitter 镜像存活——失败路径均有兜底与中文引导，但可用性不可承诺。
5. **【当前候选 bd0c08a】**（已实现且受控验证，正式回执未出）：三码窗独立+降置顶/还原、引导窗非模态与新气泡顶替、气泡收尾看门狗（受控原生 3 PASS）、weibo mode: login、weibo.sub 成功标记、切换账号凭据快照、QQ 号取号日志回落；**外部看图窗自动关闭已整体移除**（安全限制：外部查看器允许并存）。套件 177/177 FAIL=0（转发摘要）。
6. **【进行中·未验收】R13 无码不推进**：exact bd0 实测 1 FAIL（离线无码仍推进，证据 docs/evidence/20261024-codex-noqr-offline-0314/results.json）——原调试会话修复中；本文 §12.6/§14.4 按规范目标（当前 ONLINE 唯一判据）书写。
7. **未证项不变**：完整主窗原生走查（R01/R03/R04/R07）、真人扫码/邮件。

## 22. Agent 从零复建顺序（完成定义）

1. **基础层**：Util（ini/G/日志/L10N/启动安全/备份/归属停止）+Net（下载/GitHub API/中继/Device Flow）+BotConfig（yaml/QrPopup/NapCatConfig）→ 对应 A 组（AC-CFG-02、AC-OWN-01/02、AC-YML-01..05、AC-NFY-01）。
2. **版本层**：Versions（检查更新/下载/安装/回滚/探针）→ AC-TP4-01..12。
3. **主窗层**：Main（BuildUi/托盘/监控/保活/通知/测试注入）→ AC-UI-01..08、AC-NFY-02/03/05。
4. **设置页**：ConfigForm 五页+嵌入深色化+气泡/遮罩承载 → AC-CFG-01..06、AC-TP1..TP4 UI 项。
5. **订阅页**：SubsPage+平台对话框+Guide → AC-SUB-01..09。
6. **教程**：Onboarding 状态机+拦截+遮罩+弹窗链 → AC-TUT-01..10、AC-NAV-01..05。
7. **登录闭环**：三证据/回填/平台关窗/闸门 → AC-LOGIN-01..05、AC-QR-01..04。
8. **验收**：A/B 全绿→C 项逐条截图证据→D 项人工签认。**完成定义=四类证据齐备且无 FAIL；不以旧 PASS 自证。**

## 附录 A：控件目录 JSON 说明

- 文件 `ddbot-manager-beta-controls-20261024.json`；`meta` 记录基线与计数；`controls` 数组每条 **20 个必填字段**（实际 len 清点，v2.1 误写 21）：id/page/container/type/label/position/size/anchor/scroll/purpose/default/validation/enabled_visible/action_success/action_failure/action_cancel/config_key/save_timing/acceptance_ids/source。
- 字段纪律：无空串、无"待定"、无"以源码为准"占位；不适用写 "N/A"；坐标=容器内像素（100%DPI）或可执行布局公式；acceptance_ids 全部指向 §20 定义的 ID；source=文件:行号区间（本版 HEAD 实测）。
- 控件编号体系：C-MW（标题栏）/C-NAV（侧栏）/C-HOME（主页）/C-TRAY（托盘）/C-CFG（设置窗公共）/C-TP1..C-TP4（四个传统页）/C-SUB（订阅页，含平台卡 7 实例×4 子控件展开）/C-DLG（弹窗/浮层）。AddFields 循环、桌面快捷方式循环、平台卡循环、安装按钮循环全部展开为独立记录。

## 附录 C：按用户任务索引（人读导航，正文不删）

| 你想做什么 | 直接看 |
|---|---|
| 第一次部署（装组件/连接/认主） | §1.6 主线、§12 教程状态机、§7 组件路径、§11 版本更新（安装）、§10.1 连接到 DDBOT、§13.1 认主/最终指令 |
| 扫码登录（机器人QQ/B站/微博） | §14 登录与在线判定、§13.1 扫码窗/平台登录管理、§12.6 N_Qr、验收 AC-QR/AC-LOGIN |
| 清除登录/切换账号 | §14.3、§10.2 平台卡灯、C-DLG-063 |
| 订阅平台（命令/配置） | §10.2 平台卡、C-DLG-070..104、部署教程窗 C-DLG-110 |
| 升级/回滚组件 | §11 版本更新页、§18 安装备份体系、C-TP4-118..121 |
| 排错（掉线/邮件/下载失败/日志） | §16 后台行为与通知、§17 进程归属、§19 非功能、C-HOME-011/012/014/018、C-TP4-124 |

## 附录 B：本文与 v1.0 初稿的差异（Codex 审查修正对照）

| 初稿错误 | 本版修正 |
|---|---|
| Mutex 名写旧版 `DDBOTManager_SingleInstance` | Beta 实为 `DDBOTManagerBeta_SingleInstance`（Main.cs:26） |
| 头像键"待定，建议 AvatarIndex" | 实为 `AvatarStyle`，值=04/06 × normal/night（Main.cs:87-108） |
| QrPngPath/InjectOffline/DDScrUrls 页面归属写备用通道页 | 源码 AddFields 第一组=组件路径页（ConfigForm.cs:89-101）；InjectOffline=生产掉线注入开关，非回归开关 |
| ONLINE 归因 DDBOT 日志/WS 回环混写 | 三证据分立（§14.1）：机器人 ONLINE=NapCat 直查优先；平台登录=凭据+日志事件；WS=管道 |
| 教程 flag 留"待定" | 数字表按 FlagOf/StepOfFlag 全量给出（§12.2） |
| JSON 58 条空字段/一行混多控件 | 本版逐控件展开（数量见自检报告），必填字段零空值 |
| 首启询问漏"切换到文字描述版" | C-DLG-005 补全（Onboarding.cs:140-149） |

v2.2 增补（最终内容更正）：

| v2.1 过时表述 | v2.2 修正 |
|---|---|
| §14.4 "NapCat 在跑且无码→GuideDismissed 直接收尾" | 无码仅是展示情况；必须当前会话真实 ONLINE 才推进（exact bd0 实测 1 FAIL 证据在案，R13 修复中） |
| §21 "【现状即定版】视口重置…记录不修" | 撤销无授权定版：改【缺陷未验收/待复证】，目标=保留滚动位置、贴底跟随 |
| 微博看图窗"候选按标题+晚启动关闭" | bd0c08a 自动关闭分支整体移除；外部查看器允许并存（安全限制） |
| 气泡残留"未验缺陷 2 FAIL" | bd0c08a 看门狗收尾已修，受控原生 3 PASS |
| 每条 21 个必填字段 | 实际 20 个（len 清点） |

v2.1 增补（Codex 内容复审修正）：

| v2.0 过时表述 | v2.1 修正 |
|---|---|
| 【已定】"教程模态与二维码窗互斥，EnterModal→HideQrPopups" | 【已定 2026-10-24】三码窗各自独立：引导窗非模态并存；真模态仅抑制新弹+降置顶（不关窗），关闭还原；EnterModal 语义改为 DemoteQrPopups |
| 引导窗 ShowDialog 模态、需点【知道了】 | 非模态 f.Show；新气泡顶替旧气泡；气泡随教程/宿主/代次收尾（候选残留=未验缺陷） |
| 微博成功标记"微博扫码登陆成功" | "已写入配置 weibo.sub"；扫码登录必须写 mode: login |
| 切换账号"基线 null 永不自动关" | 凭据快照通道：快照变化+成功事件晚于开窗才关；同号重登不关 |
