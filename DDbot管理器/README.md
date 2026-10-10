# DDBOT 管理器（C# exe 版）

> 当前版本 v5.1（2026-10）：机器人订阅页、NapCat WS 自动配置、统一 3 行版本下拉、
> 主页版本号显示（Go 构建时间·变体）、备份统一进 主目录\DDMbackup。详细文档见 `../docs/`。

PowerShell 版 `保活ddbot.ps1 v4.1` 的 C# 原生移植。编译产物是**单个 exe**，运行于
Windows Server 2022 / Win10/11 **内置的 .NET Framework 4.x**，服务器无需安装任何开发环境或运行时。

## 性能对比（同机实测）

| 指标 | PowerShell 版 | C# exe 版 |
|---|---|---|
| 安装包体积 | 脚本 227KB（需 PowerShell 引擎） | **~230KB 单文件**（内嵌通知模板） |
| 常驻内存 | 150~300MB（解释执行 + runspace） | **~40MB**（2GB 内存服务器友好） |
| 启动速度 | 2~4 秒（脚本解析） | **<1 秒**（原生 JIT） |
| UI 响应 | 依赖 PS 消息泵 | 原生 WinForms 消息循环 |

## 服务器部署（Windows Server 2022，2GB 内存）

把以下文件放到同一目录（如 `D:\DDBOTManager\`），双击 `DDBOTManager.exe` 即可：

- `DDBOTManager.exe`（本目录已编译好，也可在服务器上用 build.bat 重新编译）
- `notify.bot.offline.tmpl` + `notify.bot.online.tmpl`（掉线/上线模板，「安装模板」按钮会复制到 DDBOT 的 template 目录）
- `ddbot-manager.ini`（可选——不复制则首次运行自动生成占位版，在设置里填写）

注意：DDBOT 全部路径相对进程 CWD，`notify.conf` 由管理器写到 `<DDBOT目录>\notify.conf`，模板从 DDBOT 根目录读取。

## 从源码构建

任何 Windows 机器（含服务器本身）双击 `build.bat` 即可——它调用系统自带的
`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（.NET Framework 内置 C# 编译器），
**不需要安装 Visual Studio、.NET SDK 或任何开发环境**。源文件为 UTF-8（含中文注释），构建走 `/codepage:65001`。

## 功能对照（与 PS 版 v4.1 终态，含 bug 39~50 全部修复）

| 功能 | 状态 | 说明 |
|---|---|---|
| 托盘 + 主窗状态/日志（增量追加、视口保持 bug 47 修复） | ✅ | EM_LINESCROLL 绝对定位 + 物理行贴底判定 |
| 五页签设置面板（组件路径/邮件凭据/备用通道/机器人订阅/版本更新） | ✅ | 新增机器人订阅页（v5.1） |
| ini 配置读写（UTF-8 BOM）+ notify.conf 生成（cd_offline 守卫） | ✅ | |
| 路径三段式发现（进程→目录扫描→手动） | ✅ | |
| 邮件中继（HttpListener + SMTP 465 隐式SSL 手写会话 / 587 STARTTLS / 25 明文容错） | ✅ | |
| NapCat 崩溃/扫码通知（独立冷却）、测试邮件、SMTP 逐端口诊断 | ✅ | |
| WS 抢占注入 bot_offline（test_mode 测试注入按钮） | ✅ | ClientWebSocket |
| 保活：DDBOT 自动拉起（可配）/ DD_Screen（可配）/ NapCat 自动恢复（退避+上限） | ✅ | Hold 语义：更新安装保持关闭，手动重启解除 |
| 检查更新：DDBOT 稳定/预览 CLI-CGO/Actions CI（匿名展示+需Token标注） | ✅ | FFmpeg 提示 |
| NapCat 最近 100 版 + 网盘兜底标注 | ✅ | |
| QQ 多源（官方 rainbow + qq-versions 镜像 + NapCat body 直链合并）+ NapCat 兼容过滤 | ✅ | |
| 安装/更新/回滚 DDBOT & NapCat（.part 原子落盘、可取消、缓存独占探测、MD5 校验、整目录备份） | ✅ | |
| 下载实时进度 + 主窗「停止下载」+ 英文异常中文化 | ✅ | |
| 安装后策略：全新安装直接启动，更新安装保持关闭（HoldDDBot） | ✅ | |
| GitHub Device Flow 浏览器登录（Client ID 向导 + 后台轮询 + badclient 回弹） | ✅ | |
| 镜像测速/自动选择（无条件全测）+ 下拉延迟标注 | ✅ | |
| 版本下拉 OwnerDraw 右侧日期 + 模糊检索 + 过滤器挂起（bug 40） | ✅ | |
| 开机自启（计划任务）+ 桌面快捷方式 + 单实例 Mutex | ✅ | |
| 动态 exe 名监控（装完 cgo 版不再重复拉起，bug 49） | ✅ | |
| 迁移到统一目录 | ⏳ 暂缺 | 首次部署直接用主目录布局即可；如需可后续补 |
| BITS 下载通道 | ⏳ 不移植 | BITS cmdlet 为 PowerShell 专有；流式下载已覆盖全部渠道（含防盗链/认证头）且带进度可取消 |

## 与 PS 版的行为差异（仅两处）

1. **BITS 不再使用**：下载统一走流式（HttpWebRequest 分块读），这正是 PS 版最终的兜底通道，
   支持自定义 Referer/Bearer 头、实时进度、可取消——功能等价，少一条可选路径。
2. **迁移功能暂缺**：PS 版仍在（`保活ddbot.ps1`），需要迁移时用 PS 版执行一次即可。

## 源码结构

- `Util.cs` — 全局状态、ini/notify.conf、路径发现、自启、快捷方式、通用工具
- `Net.cs` — 流式下载器、GitHub API（镜像兜底+限流提示）、邮件中继与 SMTP、WS 注入、Device Flow
- `Versions.cs` — 检查更新（三组件全源）、安装/回滚线程、QQ 多源、NapCat QQ 探针
- `Main.cs` — 入口（单实例 Mutex）、主窗、托盘、监控线程、保活定时器、通知发送
- `ConfigForm.cs` — 五页签设置面板、版本下拉/过滤器、Client ID 向导

## 新增：机器人订阅页签（v5.1）

设置面板新增「机器人订阅」页签，面向零基础用户：

| 功能 | 说明 |
|---|---|
| NapCat WS 地址 | 默认 `ws://127.0.0.1:15630`，与 DDBOT 文档一致；右侧状态灯绿=已配置/红=未配置 |
| 连接到 DDBOT | 一键把 WS 客户端写进 NapCat 的 `config/onebot11_*.json`（幂等，可重复点），并同步 DDBOT 端 `websocket` 段；提示重启 NapCat 生效 |
| 打开 WebUI | 从 NapCat 的 `config/webui.json` 读 host/port/token，浏览器直接带 token 打开免登录 |
| 平台订阅卡片 | B站/微博/Twitter/TwitCasting/YouTube/虎牙/斗鱼/acfun，每项带状态灯：绿=已启用/灰=未配置 |
| B站/微博 | 点『配置』写入 application.yaml 开关并弹出二维码窗口（扫码成功自动关窗，右上角 X 可随时关闭） |
| Twitter | 写入/移除 `twitter` 段（启用=段落存在） |
| TwitCasting | 弹窗引导到 developer.php 注册，填 clientId/clientSecret 写 `twitcasting` 段 |
| YouTube | 提示需自备代理（管理器不代管），附指令速查 |
| 虎牙/斗鱼/acfun | 无需配置，直接展示指令 |
| 部署教程 | 5 步小白引导：装 NapCat→装 DDBOT→连 WS→/whosyourdaddy→订阅，附常用命令与排错 |

### 隐私与开源
- 源码不含任何 QQ 号、邮箱、Token、路径等隐私数据（已审计验证）
- NapCat 的 WebUI token / OneBot 配置在**运行时从用户本机的 NapCat 配置文件读取**，不写死、不入库、不进日志
- `ddbot-manager.ini` 不随程序分发，首次运行自动生成全空配置由用户自行填写

### 配置文件写法说明
- DDBOT `application.yaml`：**按缩进做段落增删改**，保留用户原有注释与字段顺序（DDBOT 以"段落存在即启用"判定订阅，『停用』= 移除该段并连带其上方注释块）
- NapCat `onebot11_*.json`：**文本级定位替换** `websocketClients` 数组，其余字段原样保留（不用 JSON 库整体回写，避免未知字段丢失）
