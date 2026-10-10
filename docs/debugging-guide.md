# DDBOT 管理器调试实战指南：有视觉模型 vs 无视觉模型

对象：`DDbot管理器`（C# WinForms + .NET Framework 4.x，单 exe，源文件 8 个：
`Main.cs`/`ConfigForm.cs`/`Versions.cs`/`Net.cs`/`Util.cs`/`BotConfig.cs`/`SubsPage.cs`/`Templates.cs`）。
需求见 `docs/requirements.md`，用例见 `docs/test-cases.md`，根因见 `AGENTS.md`。本文只讲**怎么定位和解决问题**。

> 示例一律用占位路径（`<项目根>`）与合成数据，不含真实邮箱、QQ 号、Token、个人绝对路径；
> `example.invalid`、`fake-test-only` 是不可路由的假值。

**一句话结论**：无视觉模型能证明"逻辑正确、几何不溢出、编译通过"，**不能**证明"屏幕上好看、不裁切"；
本项目已因此返工三次（bug 71/72/74/76）。两类模型都要：在能力边界内给出可复查的证据，并标注哪些结论必须由另一方补齐。

---

## 1. 两种模型的差异与一条铁律

**有视觉模型**能拿到真实窗口原生像素、真实弹窗尺寸、真实字体 hinting 后的行高边距、颜色对比，故能判断
"文字是否被裁""颜色是否看不见""面板是否够高"（`EnumWindows` 抓 `ComboLBox` 实测矩形）。
**无视觉模型**只有源码、控件属性值、离屏位图、静态坐标断言、进程内返回值：能判断编译通过、逻辑分支可达、
控件几何不溢出；**不能**判断像素级呈现——离屏与真实弹窗字体回退不同，差 1~2px 就是"桩里 5px 边距、真机被切"；
弹窗高度只能读属性值，而 WinForms 在 `OwnerDrawVariable` 下**会忽略它**。

**铁律：离屏 DrawToBitmap / 自绘桩通过 ≠ 真实弹出窗口通过。** 四次返工的根因链：

- **bug 71**：`VerMeasureItem` 读 `st.List` 算日期预留宽，而 `FillCombo` 先填 `Items` 后赋 `st.List`，
  `Items.Add()` 期间就发 `WM_MEASUREITEM`，此刻 `st.List==null` → 测 1 行、实画 2 行，第二行被下一条盖住。
- **bug 72**：自绘桩**只扫左半区**（`for x < wrapW`），"每条内部不裁"过了，却漏掉右侧日期列整体不可见、
  面板高度不足导致底部条目被裁。
- **bug 74**：像素判据（末行 ≤ 条目高 − 3）报 OK，用户实机仍见第二行被切。根因：`VerClipText` 写死
  `new Font("Consolas",9)` 而 `VerMeasureItem` 用 `c.Font`；高度用"行数 × `"Ag"` 单行高"推算，
  而 `"Ag"` 不含中文伸部，实测小 1~2px。
- **bug 76**：`_t4` 对照实验实测，`OwnerDrawVariable` 时 WinForms **忽略 `DropDownHeight`**（设 128 实测弹出
  80px，`IntegralHeight` true/false 结果相同），底部条目整条被裁。

离屏"OK"只证明逻辑分支可达、绘制路径没崩，永不作为视觉验收。"属性设了没生效"要用**对照实验**定位，不要猜。

---

## 2. 无视觉模型的调试路径

### 2.1 反射桩：单实例被占时唯一能跑真逻辑的入口

管理器靠命名互斥体保证单实例，用户实例在跑时第二个 exe 必被拒。但 `Versions.RunCheckUpdate`
（`Versions.cs`，`private static`，不依赖 UI）可在 console 桩里反射调用：

```csharp
var asm = Assembly.LoadFrom(Path.Combine(dir, "DDBOTManager.exe"));
var tG = asm.GetType("DDBOTManager.G"); var tU = asm.GetType("DDBOTManager.Util");
string sb = Path.Combine(Path.GetTempPath(), "probe-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(sb);            // 关键1：ScriptDir/ManagerHome 指沙箱，不碰真实 ini
tG.GetField("ScriptDir", BindingFlags.Public|BindingFlags.Static).SetValue(null, sb);
tU.GetMethod("Init", BindingFlags.Public|BindingFlags.Static).Invoke(null, null);
tG.GetMethod("CfgSet", ...).Invoke(null, new object[]{ "ManagerHome", sb });
ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12   // 关键2：csc 编的 exe 无
    | SecurityProtocolType.Tls11 | SecurityProtocolType.Ssl3;       // TargetFrameworkAttribute，
                                                                 // 不加 Tls12 则 GitHub/镜像全挂（bug 51）
asm.GetType("DDBOTManager.Versions").GetMethod("RunCheckUpdate", BindingFlags.NonPublic|BindingFlags.Static)
    .Invoke(null, null);
// 结果读 G.PendingVerLists / G.PendingVerLabel / G.LastApiErr
```

桩只做"反射调用 + 读结果"，不改控件；**跑完删 `_probe.cs`/`_probe.exe`**（不在 `tests\` 下）。
bug 63 的"桩放管理器同目录"是旧做法，现套件已改沙箱。记录 exe 哈希 + 方法名 + 字段值贴进结论。

### 2.2 纯逻辑隔离测试（首选）

`DDbot管理器\tests\run-tests.ps1 -OutputDirectory <新目录>`：强制参数，目标目录已存在直接抛错
（`existing evidence is never overwritten`）。它编译 8 个源文件 + `tests\*.cs`，入口
`/main:DDBOTManagerTests.RegressionTests`，产出 `compile.txt`、`manifest.json`（各文件 SHA256 + 编译器时间戳 +
CLR/PS/OS 版本）、`sandbox\`、`results.json`、`execution.txt`。`RegressionTests.cs` 提供 `Run(id,name,Action)`、
`Assert(bool,reason)`、`Fixture(name)`、`Reset(path)`（清 `G.Cfg`/`G.ScriptDir`、`Util.Init()`、反射清 `G.LogQ`），
失败信息 `.Replace(root,"<sandbox>")` 脱敏；`ExtendedRegressionTests.cs` 的 `RunExtended()` 按前缀分组
（`AUTO-SEC`/`AUTO-INS`/`AUTO-JOB`/`AUTO-AUT`/`AUTO-WSC`/`AUTO-CFG`/`AUTO-ZIP`/`AUTO-DWN`）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "<项目根>\DDbot管理器\tests\run-tests.ps1" `
  -OutputDirectory "<项目根>\docs\evidence\mycheck-2026xx-xx"
```

读结果顺序：`results.json` 的 `total/passed/failed` → `manifest.json` 确认"测的是哪一版源码"（源文件改了但哈希
没变 = 证据无效）。**每轮一个新目录，不覆盖既有证据。** 新增用例只用合成数据（假 exe 名、假 URL、假 zip、
假 WS JSON），不读真实 ini/日志/NapCat 配置；需要 HTTP 就起本地 `HttpListener` 绑 `127.0.0.1`；
每条都要有**反向断言**——除正常解压外还要覆盖 `../` 越界、绝对路径、备用数据流 `file.txt:extra`、
保留设备名、大小写重复目标。

### 2.3 UI 几何检查（不截图，只算坐标）

`tests\build-ui-fixture.ps1 -OutputDirectory <新目录>` 编译 `/target:winexe /main:DDBOTManagerTests.UiSmokeFixture`。
`UiSmokeFixture` 的做法照抄：只构造 **`ConfigForm` 合成数据版**（不启中继/保活/联网），把
`DDBotAutoPull/NapCatAutoRestart/DDScrAutoPull/AutoStart/InjectOffline` 全设 0；灌入 8 条 DDBOT +
**3 条 100+ 字超长标题** + 100 条 NapCat + 6 条 QQ；挂 `Application.ThreadException` 写 `ui-errors.txt`；
在 `Shown`/`ResizeEnd`/`FormClosed` 调 `SaveGeometry` 导出 `geometry-*.json`（含 `clientWidth/Height` 与每个控件的
`type/text/parent/x/y/width/height/visible/enabled`），并保留文件里的
`"scope": "synthetic ConfigForm only; not a full application launch or visual acceptance"`——**这是给接手人的免责声明**。

```powershell
$g = Get-Content -Raw "<输出目录>\sandbox\geometry-shown.json" | ConvertFrom-Json
# 页签头实测 25px，TabPage 可用区 Bottom = 所属 TabControl 高度 - 33（含 8px padding，bug 35）
# 断言：parent 为 TabPage 的控件，(y + height) 必须 <= 该页 DisplayRectangle.Bottom
```

要点：五页全查（组件路径页 13 字段最易溢出）；至少比 `shown` 与 `resized` 两态；校验链加一步"正则提取字面量
重算坐标"，避免手算漂移。

### 2.4 请用户提供证据的标准格式

不要只写"请提供截图"，要给可执行清单：

```
拍照（每张都要看到窗口标题栏，避免拍到别的窗口）：
1. 主窗口：默认尺寸 + 最大化各一张（看按钮是否随布局移动、不被日志框覆盖）。
2. 设置窗口「版本更新」页：a. 页面整体；b. DDBOT 下拉**完全展开**（须同框拍到顶部第1条、中部、
   底部最后一条、右侧日期列）；c. 滚到最底部；d. NapCat 下拉展开（必有滚动条，最能暴露面板高度问题）；
   e. 勾选/取消 CGO/CLI 变体各一张。
3. 设置窗口其余四页（组件路径/邮件/备用通道与模板/机器人订阅）各一张完整页面。
4. 报错时把 MessageBox 完整拍下（含标题栏文字）。
文字证据（贴文本，不贴整文件）：manager.log 最后 60 行；crash.log 全文；offline_notify.log 最后 20 行。
```

**脱敏（写进请求里，别事后补救）**：邮箱、QQ 号、授权码、Token/Client ID、本机绝对路径（`C:\...`→`<家目录>`）、
含 token 的 WebUI 链接、远控识别码一律换 `***`，但**保留结构**（`key=***`）否则无法定位。
`ddbot-manager.ini` 不要贴，用 `key=***` 的键名清单代替。

### 2.5 三维下拉自查法（+ Pixel 判据）

无视觉模型可对**离屏自绘**做像素判据，但那是自检不是验收：挂 `VerDrawItem` 记录控件**真实传入的 Bounds**，
按真实 `GetItemHeight(i)` 光栅化，逐像素找最下方文字行，判据 = **最下方文字像素行 ≤ 条目高度 − 3**。三维必须全过：
① 每条内部文字不裁（像素判据）；② **右侧日期列有内容（扫描范围必须含右半区**，bug 72 就漏在这）；
③ 真实弹窗高度 ≥ 内容总高或可滚动——**③ 无视觉模型做不到，必须标"视觉待核"**。
结论写法要诚实：`像素判据 PASS；②③ 未验证，视觉待核，交有视觉模型或用户实机确认。`

### 2.6 可断言的接缝清单

都是 `static` + 无 UI 依赖，可直接在 `tests\` 里断言。**修 bug 优先给它补一条用例。**

| 接缝 | 断言什么 |
|---|---|
| `Net.IsGitHubApiUrl(url)`（`Net.cs`） | Token 只发往官方 API：https + api.github.com + 443 + 无 UserInfo；伪装主机/镜像/非 443 一律拒 |
| `Net.ApplyRequestHeaders(req, headers, token)`（`Net.cs`） | 非可信源剥离 `Authorization`；受限头走专用属性；**原字典不被改写** |
| `Versions.DDBotCacheName(tag,variant,url)`（`Versions.cs`） | 同版本 CLI/CGO 缓存名不同；不同资产 URL 隔离；无非法字符、不含原始 URL |
| `Versions.SelectDDBotPackageExe(paths,expected)`（`Versions.cs`） | 排除非 DDBOT 程序、匹配变体；**不匹配抛 `InvalidDataException`，不许静默退另一个** |
| `Versions.InstalledVariantFor(exeName,pkgVariant)`（`Versions.cs`） | 按真实文件名判定，不被旧名或偏好冒充（`DDBotVariant`=偏好、`DDBotInstalledVariant`=实际） |
| `G.BeginInstallJob`/`FinishInstallJob`/`ApplyFinishedInstallJobs`（`Util.cs`） | 同组件拒重入、跨组件可并行；NapCat 先完成**不得**解除 DDBOT 保活挂起 |
| `G.DrainLog()`/`DrainLog(out long version)`（`Util.cs`） | 内容与版本号是**同锁下的原子快照**；空快照对应版本 0 |
| `Util.ExtractZip(zip,dest,skipTopDir)`（`Util.cs`） | 越界/绝对路径/ADS/保留设备名/大小写重复**必须在任何写入前拒绝**；原因含中文 |
| `Util.TestFileUsable(path)`（`Util.cs`） | 独占打开探测：被占用 false、缺失 false |
| `Net.FastDownload(url,dest,ua,headers,token,log,label)`（`Net.cs`） | 完整响应原子替换缓存、**截断不发布半截文件**、停止能中断等待、并发计数归零 |
| `NapCatConfig.RewriteWsClient(text,url,token)`（`BotConfig.cs`） | 可插入、保留其他字段、**重复调用幂等**、嵌套同名不误替换、非法 JSON 拒绝写回 |
| `ConfigForm.ConfirmAndApplyFields(candidate, confirm)`（`ConfigForm.cs`） | 点"否"内存与落盘都不变；点"是"才提交候选 |
| `Util.WriteNotifyConf()` + `G.Defaults`（`Util.cs`） | `notify.conf` 落 DDBOT **根目录**（非 `template/`）；非法冷却回落；凭据键默认空 |

---

## 3. 有视觉模型的调试路径

AGENTS.md 已实测：**PowerShell UIAutomation 在本项目全量降级**（Button 无 `InvokePattern`、控件全报 `Pane`），
**必须用 computer-use（CUA）的 AX 桥**。踩过的坑：

1. **AX 树优先，坐标最后**：先 `get_app_state` 拿元素与 `index`，用 `AXPress/AXSelect/AXSetValue`。
2. **index 只在单次读取内有效**：弹窗、展开下拉、ResizeEnd 之后必须**重新观察再取 index**，沿用旧 index 会点空。
3. **模态 `MessageBox` 阻塞后续读取**：先识别对话框（标题+按钮文案）处理掉再继续。
4. **后台线程不能直接碰剪贴板**：复制动作都经 `G.Ui` 投递；验证时看"管理器提示已复制"，
   **不要读系统剪贴板内容**（可能把 token 带进上下文）。
5. **ComboBox 展开是独立的 `ComboLBox` 窗口**：一个窗体有 3 个下拉，`EnumWindows` 会枚举到多个。
   筛法三条件同时成立——**类名=`ComboLBox`** 且 **`Left ≈ combo.PointToScreen.X`** 且
   **`Top` 在控件下方 120px 内**；筛到后 `CopyFromScreen` 取原生像素。（曾抓到别的 combo 的 276×2 空壳，误判"面板塌了"。）
6. **坐标点击前先 `SetForegroundWindow`**，否则 z-order 竞争点到空气。
7. **`TabControl` 的 `TabItem` `AXPress` 不切页**：用坐标点页签头，或直接改 `SelectedIndex`。
8. **别改会落盘的控件**：桩里 `chk.Checked=false` 会经事件处理器触发 `SaveCfg()` 把用户偏好改掉
   （bug 72 实测把 `DDBotVariant` 从默认 cgo 写成 cli）。**先备份 ini，或只做只读断言。**

**不打扰用户**：桩窗口离屏/最小化/放副屏；不启中继、不发邮件、不拉起组件、不写用户配置；不点会开浏览器或
发外部请求的按钮；抓完立刻关窗。用户实例在跑时**不要 `Stop-Process -Name <进程名>`**，按 PID 精确杀自己起的那个。

**必须人眼确认的清单**（属性值/离屏位图不能替代）：

- [ ] **三个版本下拉各两次**（完全展开 + 滚到最底）：每条内部文字完整、右侧日期列清晰、最后一条能滚到且不裁。
- [ ] **必须用会超过 3 行的输入**（追加 3 条 100+ 字标题），否则 `VerMaxLines=3` 路径根本没被触发（bug 76 核心教训）。
- [ ] **设置窗口五页**各一张：重点看底部"保存+开机自启"是否被裁、长标签是否换行。
- [ ] **二维码弹窗**（`BotConfig.QrPopup`）：标题、二维码、关闭按钮、扫码成功后是否自动关窗。
- [ ] **GitHub 客户端 ID 向导**：四步文案完整、按钮与真实流程一致、错误回弹带原因说明。
- [ ] **失败提示框**（中继不可用/下载全渠道失败/配置不完整/路径被占用）：中文，说清对象、原因、下一步。
- [ ] **主窗日志区**：贴底跟随、滚到中间保持、长行折行，三个场景各一次。

---

## 4. 故障分类与首选动作

| 症状 | 先查 | 落点 |
|---|---|---|
| **卡顿/未响应** | UI 线程有无 WMI/CIM 或阻塞网络 | 搜 `ManagementObjectSearcher`/`Win32_Process`/`Invoke-WebRequest`；定时器回调不得有 100ms+ 同步 IO，外部调用进后台线程经 `G.Ui` 投递 |
| **数据静默变少** | 有无被 `catch { }` 吞掉的查询、有无 API 限流 | `RunCheckUpdate` 的 CI 块/NapCat 历史包块；失败原因须写进 `G.LastApiErr` 并进日志。**任何 `catch { }` 都要有"失败原因可见"的路径** |
| **某类版本整体消失** | 区分「限流」与「解析根容器」 | 限流看 `rate_limit` 剩余，日志写"CI 共 N 个成功构建，列出最近 6 个"。解析：`JavaScriptSerializer` 对**根容器**敏感——根 `Dictionary` 的嵌套数组是 `ArrayList` 而非 `object[]`，`as object[]` 得 null → 循环零次 → 静默为空。**凡取嵌套数组一律用兼容 `IEnumerable` 的 `Net.JsonArr`** |
| **数字说谎**（"可选100版"实为500） | 是否把 `per_page` 当总数 | 用 HEAD 读 `Link` 头 `rel="last"`（`Net.FetchHeaders`+`LastPageFromLink`）；查不到就只说"已列出 N 个" |
| **用户文件被写坏** | 是否"整体反序列化再整体回写" | `NapCatConfig.RewriteWsClient` 走文本级定位替换；写前校验可解析，非法则拒绝写回并保留原文件；写入用临时文件+原子替换 |
| **重复启动/多开实例** | 作业集合与保活门控 | `BeginInstallJob/FinishInstallJob/ApplyFinishedInstallJobs`（同组件拒重入）、`InstallInProgress`、`DDBotHold/HoldDDBot`；exe 名动态解析；拉起前查同名进程 |
| **英文异常糊脸** | 有无 L10N 映射 | `Net.FastDownload` 及三个安装入口的 `catch`；高频英文异常映射中文（文件被占用/远端返回错误/无法连接/超时/已中止） |
| **凭据可能外泄** | 请求头白名单 + 落盘范围 | `ApplyRequestHeaders`：`Authorization` 只在可信源设置，镜像/腾讯/伪装主机一律不发；审计 `G.Defaults` 中 `GithubToken/GithubClientId/MailFrom/SmtpUser/SmtpPass/NotifyTo/ColaUid/ColaAppKey` 全为空；源文件无真实凭据 |

---

## 5. 协作纪律

1. **多执行者不能按进程名互杀**：全局互斥体只管管理器单实例，但 `Stop-Process -Name <进程名>` 会杀掉别人的实例。
   **按 PID 精确终止**；需并行时用令牌协议串行化（令牌持有者独占 GUI，其他执行者只做无 GUI 的纯逻辑测试）。
2. **证据文件不得随目录清理丢失**：要么归档进测试报告，要么别删目录。`run-tests.ps1`/`build-ui-fixture.ps1`
   拒绝写入已存在目录就是为了每轮证据独立留存；清理时只删 `_probe.*` 这类临时桩。
3. **测试桩绝不能修改会落盘的真实配置**：`ScriptDir`/`ManagerHome` 指向一次性沙箱；要操作真实控件前先备份 ini，或改只读断言。
4. **配额中断时抢救已落盘证据**：输出边跑边落盘，被中断也要保住已有文件并在报告标注"未完成"。
5. **不为填报告重复真实网络/GUI 操作**：最小必要复现 + 定向上下文控制成本。

---

## 6. 结论模板

```
【已定位】<一句话根因>，证据：<文件:方法:行 或 用例 ID / 截图文件名>。
【已修复】<改了什么；关键约束：测量与绘制共用同一函数同一 Font / 高度用实测不用推算 / 拒绝原因中文…>。
【已回归】<本次实际执行的用例 ID 与结果>；
          命令：powershell -File tests\run-tests.ps1 -OutputDirectory <新目录>；
          manifest.json 源文件哈希 = <前 8 位>（证明测的是这一版）。
【待用户实测】<具体到窗口+页签+展开哪个下拉+滚到第几条+拍哪些区域>；
          原因：<离屏与真实弹窗字体 hinting 不同 / 扫码与真实投递无法本地替代>。
```

硬性纪律：**禁止把历史 PASS 当作本次通过**（历史只能写"历史参考（日期+轮次）"，本次必须挂本次用例 ID、
manifest 哈希、证据文件名）；**区分五种状态**（未执行/阻塞/部分验证/失败/通过），不得用"已修复"覆盖"视觉待核"；
**依赖真实像素的结论**（文字是否被裁、颜色是否可见、面板是否够高、弹窗是否被裁、模态框是否正确），
无视觉模型一律标 **视觉待核** 并附 §2.4 拍照清单，补齐后才能改判通过；
**外部依赖单独记账**（API 限流、镜像失效、真实邮件送达、扫码登录、上游不可用分别记录，不与本地逻辑缺陷混写）。