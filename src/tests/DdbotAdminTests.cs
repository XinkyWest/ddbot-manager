using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static void RunDdbotAdmin()
        {
            Run("AUTO-ADM-001", "新版与旧版 DDBOT 日志格式双兼容（B站扫码与中文上线提QQ号）", AdminLogCompat);
            Run("AUTO-ADM-002", "新版 DDBOT Admin API 读写、热重载与 Bearer 鉴权闭环", AdminApiRoundTrip);
            Run("AUTO-ADM-003", "旧版 DDBOT 无 Admin API / 404 时静默降级为兼容模式", AdminLegacyFallback);
            Run("AUTO-ADM-004", "安全日志清理严格白名单（只删超期 .log，不碰配置与数据库）", AdminSafeLogCleanup);
            Run("AUTO-ADM-005", "推送监控导航挂载且不改变原索引、不遮挡侧栏底部按钮", AdminPushNavLayout);
            Run("AUTO-ADM-006", "管理器自更新脚本含替换前备份、3秒存活检查与失败自动回滚", AdminSelfUpdateRollbackScript);
            Run("AUTO-ADM-007", "DDBOT与NapCat安装期暂关自动拉起、完成后恢复且不篡改用户开关", AdminInstallAutoPullLifecycle);
            Run("AUTO-ADM-008", "邮件 MIME 构造支持内嵌 cid 二维码 PNG 且无图时降级纯文本", AdminMimeInlineQrMail);
            Run("AUTO-ADM-009", "Admin API 无重启请求 B站/微博二维码及旧版 404 静默降级", AdminRequestLoginQrCode);
            Run("AUTO-ADM-010", "平台 Cookie 失效二次确认附带二维码、冷却防抖与恢复上线闭环", AdminPlatformQrNotifyAndRecover);
            Run("AUTO-ADM-011", "ReadAdminConfig 正确剥离行尾注释与引号且保留引号内 #", AdminYamlCommentAndQuoteClean);
            Run("AUTO-ADM-012", "微博 SUB 过期导致 uid 为空且报错时修正为未登录", AdminWeiboExpiredDetection);
            Run("AUTO-ADM-013", "CookieRenew 自动写入 YAML 并触发热重载且日志零明文", AdminCookieRenewAndReload);
            Run("AUTO-ADM-014", "CheckSiteCookie 开启自动续期后成功通知与失败回落二维码闭环", AdminCheckSiteCookieAutoRenewLoop);
            Run("AUTO-ADM-015", "ALAS 深色主题全页面/弹窗/表头/菜单配色一致性回归", AdminDarkThemeAudit);
            Run("AUTO-ADM-016", "R72 维护锁与椭圆开关组件及主页开机启动开关状态回归", AdminMaintenanceAndToggles);
            Run("AUTO-ADM-017", "R72 推送监控多维组合过滤/排序与订阅摘要去零回归", AdminPushMultiFilterAndSort);
            Run("AUTO-ADM-018", "R73 DDBOT日志wsclient断连与重启边界识别防历史误判", AdminWsClientOfflineLogBoundary);
            Run("AUTO-ADM-019", "R73 NapCat曾连通WebUI期间重启不可达禁止回落历史日志发假上线邮件", AdminNapCatEverAvailableGuard);
            Run("AUTO-ADM-020", "R73 TickNapCatSession上线通知60秒防重与Admin离线拦截", AdminOnlineNotifyCooldownAndGuard);
            Run("AUTO-ADM-021", "R74 控制面 /api/selfupdate 鉴权、状态查询与静默应用防重入闭环", AdminCtrlSelfUpdateApiLoop);
            Run("AUTO-ADM-022", "R74 控制面自更新已是最新与 force=1 强制重装及 CLI 转发语义", AdminCtrlSelfUpdateForceAndCliForward);
            Run("AUTO-ADM-023", "R74 命令行无实例 RunAutoUpdateSync 静默检查、落盘脚本与失败返回码", AdminCliRunAutoUpdateSync);
            Run("AUTO-ADM-024", "系统代理不可达时 HttpGet/HttpGetBytes/FetchHeaders/HttpPostForm 自动绕过代理回退直连", AdminDeadProxyFallbackHttp);
            Run("AUTO-ADM-025", "系统代理不可达时 FastDownload 自动绕过代理直连完成下载且 HTTP 错误不误触发回退", AdminDeadProxyFallbackFastDownload);
            Run("AUTO-ADM-026", "R75 主动代理探活、Windows方案表解析、SystemProxyActive 死代理识别与冷却复用", AdminSystemProxyProactiveHeal);
            Run("AUTO-ADM-027", "运行期动态系统代理刷新与自动镜像先检代理再测速选源闭环", AdminLiveProxyAndAutoMirrorOrder);
            Run("AUTO-ADM-028", "自更新单渠道三闸校验不短路、空壳 Release 过滤与 applying 态防覆盖", AdminSelfUpdateHardeningAudit);
            Run("AUTO-ADM-029", "自定义自动检查更新天数加减/输入持久化与版本更新页排版像素对齐校验", AdminUpdateIntervalStepperAndLayout);
            Run("AUTO-ADM-030", "NapCat WebUI 30秒探测超时与瞬断宽限防抖及上线通知真掉线确认闭环", AdminNapCat30sGraceAndOnlineNotifyGuard);
            Run("AUTO-ADM-031", "R77 管理器冷启动首拍 WebUI 未就绪时不误发假上线通知，真实离线后恢复才发", AdminColdStartNoFalseOnlineNotify);
            Run("AUTO-ADM-032", "R78 NapCat重启导致WebUI凭据返回Unauthorized时自动清空重登并重试成功", AdminNapCatUnauthorizedAutoRelogin);
            Run("AUTO-ADM-033", "R78 主动重启前InvalidateForRestart立即清除僵尸ST_ONLINE防误发假上线通知", AdminNapCatInvalidateForRestart);
            Run("AUTO-ADM-034", "R80 FetchQrToFile识别非PNG链接并回退真实cache二维码且活码期内不顶码", AdminQrLivePreserveAndPngFallback);
            Run("AUTO-ADM-035", "R81 B站与微博失效日志秒级识别与对称Cookie巡检范围校验", AdminCookieLogTriggerAndScope);
            Run("AUTO-ADM-036", "R81 微博SUB已获取日志关窗识别及主动关窗/扫码成功后不再重弹", AdminWeiboSubOkAndDismissGuard);
            Run("AUTO-ADM-037", "R81 Admin无重启扫码会话状态轮询(waiting/scanned/confirmed)与取消闭环", AdminNoRestartQrSessionLifecycle);
            Run("AUTO-ADM-038", "R82 EnsureQuickLoginBat智能兼容新版-q透传与老版内置-q参数", AdminQuickLoginBatArgStyle);
            Run("AUTO-ADM-039", "R82 NapCat快速登录与密码登录(成功/验证码/新设备)一次制通知且零凭据泄露", AdminNapCatQuickAndPasswordLoginOnce);
            Run("AUTO-ADM-040", "R82 离线二维码防风控一次制：连续轮换只发1封且不刷RefreshQr，上线后复位", AdminOfflineQrOncePerOutageAntiSpam);
            Run("AUTO-ADM-041", "R83 组件终端归属识别(拒WindowsTerminal与无关CMD)及三标签UI页面验证", AdminConsoleDockMatchAndPageUi);
            Run("AUTO-ADM-042", "R83 真实Win32窗口SetParent嵌入与管理器关闭自动释放(子窗口完好存活)", AdminConsoleDockRealAttachAndReleaseOnClose);
            Run("AUTO-ADM-043", "R84 组件终端隐藏三槽位防200x100缩微校验及最小/宽窗体无重叠布局", AdminConsoleHostHiddenSizeAndMinLayout);
            Run("AUTO-ADM-044", "R85 人工重启静默期内不阻塞单次快速登录与密码自动登录且未配密码时不误发掉线邮件", AdminManualRestartMuteUnblocksAutoLogin);
            Run("AUTO-ADM-045", "R85 控制面 /api/consoles/detach 与 /api/exit 鉴权及零损释放已嵌入组件窗口闭环", AdminCtrlDetachAndExitApiLoop);
            Run("AUTO-ADM-046", "R86 组件终端尺寸去重防 conhost 重排崩溃与无控制台窗口降级引导校验", AdminConsoleResizeDedupAndNoWindowGuide);
            Run("AUTO-ADM-047", "R87 邮件回复指令解析：IMAP推导、MIME解码、白名单校验、关键词与平台识别", AdminMailCommandParsingAndSecurity);
            Run("AUTO-ADM-048", "R87 邮件回复远程重发端到端：Mock IMAP(ID握手/UID基线/白名单)与微博/QQ重发闭环", AdminMailCommandEndToEndImapResend);
            Run("AUTO-ADM-049", "R88 后台无控制台窗口运行自动切换实时日志接入视图与ANSI剥离校验", AdminConsoleHeadlessLogFallbackView);
            Run("AUTO-ADM-050", "R90 富媒体通道假死(rich media transfer failed)去重计数、自动重启自愈与30分钟防风控冷却", AdminRichMediaTransferFailedWatchdog);
        }

        private static void ResetDdbotLogStatics()
        {
            Type t = typeof(DdbotLog);
            t.GetField("curPath", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
            t.GetField("curOffset", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, 0L);
            t.GetField("primed", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
            DdbotLog.LastBotOnlineAt = null;
            DdbotLog.LastBotUin = "";
            DdbotLog.LastBiliScanOkAt = null;
            DdbotLog.LastWeiboScanOkAt = null;
        }

        private static void AdminLogCompat()
        {
            string dir = Fixture("adm-log-compat");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            string logs = Path.Combine(dd, "logs");
            Directory.CreateDirectory(logs);
            G.CfgSet("DDBotDir", dd);
            string today = Path.Combine(logs, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            try
            {
                ResetDdbotLogStatics();
                File.WriteAllText(today, "", Encoding.UTF8);
                DdbotLog.Pump(); // Prime

                File.AppendAllText(today,
                    "time=\"2026-12-10T02:00:01+08:00\" level=info msg=\"bot 已上线：123456789\"\n" +
                    "time=\"2026-12-10T02:00:02+08:00\" level=info msg=\"B站扫码登录成功，已在当前进程生效\"\n",
                    Encoding.UTF8);
                DdbotLog.Pump();
                Assert(DdbotLog.LastBotUin == "123456789", "新版中文上线日志应提取 QQ 号，实际=" + DdbotLog.LastBotUin);
                Assert(DdbotLog.LastBiliScanOkAt != null, "新版简体「B站扫码登录成功」必须触发 LastBiliScanOkAt");

                DdbotLog.LastBiliScanOkAt = null;
                File.AppendAllText(today,
                    "time=\"2026-12-10T02:01:01+08:00\" level=info msg=\"Bot online: 987654321\"\n" +
                    "time=\"2026-12-10T02:01:02+08:00\" level=info msg=\"B站扫码登陆成功，请重启DDBOT-WSa\"\n",
                    Encoding.UTF8);
                DdbotLog.Pump();
                Assert(DdbotLog.LastBotUin == "987654321", "旧版英文上线日志应提取 QQ 号，实际=" + DdbotLog.LastBotUin);
                Assert(DdbotLog.LastBiliScanOkAt != null, "旧版「B站扫码登陆成功」必须继续兼容");
            }
            finally
            {
                ResetDdbotLogStatics();
            }
        }

        private static void AdminApiRoundTrip()
        {
            string dir = Fixture("adm-api-ok");
            Reset(dir);
            int port = FreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            bool authFailed = false;
            bool reloaded = false;
            bool subAdded = false;
            bool subRemoved = false;

            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string auth = ctx.Request.Headers["Authorization"] ?? "";
                    if (auth != "Bearer adm-test-tok")
                    {
                        authFailed = true;
                        byte[] b401 = Encoding.UTF8.GetBytes("{\"error\":\"unauthorized\"}");
                        ctx.Response.StatusCode = 401;
                        ctx.Response.OutputStream.Write(b401, 0, b401.Length);
                        ctx.Response.Close();
                        continue;
                    }
                    string path = ctx.Request.Url.AbsolutePath;
                    string resp = "{}";
                    if (path == "/api/v1/health") resp = "{\"ok\":true,\"uptimeSec\":42,\"version\":\"next-dev\"}";
                    else if (path == "/api/v1/onebot/status") resp = "{\"online\":true,\"good\":true}";
                    else if (path == "/api/v1/platform/account") resp = "{\"site\":\"bilibili\",\"loggedIn\":true,\"name\":\"测试号\"}";
                    else if (path == "/api/v1/subs/summary") resp = "{\"total\":2,\"bySite\":{\"bilibili\":1,\"douyin\":1}}";
                    else if (path == "/api/v1/pushes") resp = "{\"pushes\":[{\"time\":\"2026-12-10T02:00:00+08:00\",\"site\":\"bilibili\",\"type\":\"live\",\"groupCode\":10001,\"target\":\"测试主播\",\"summary\":\"开播了\",\"status\":\"sent\"}]}";
                    else if (path == "/api/v1/subs/list") resp = "[{\"site\":\"douyin\",\"id\":\"dy123\",\"type\":\"live\",\"groupCode\":10001,\"name\":\"抖音主播\"}]";
                    else if (path == "/api/v1/subs/add") { subAdded = true; resp = "{\"ok\":true}"; }
                    else if (path == "/api/v1/subs/remove") { subRemoved = true; resp = "{\"ok\":true}"; }
                    else if (path == "/api/v1/config/reload") { reloaded = true; resp = "{\"reload\":{\"ok\":true}}"; }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.ResetForTest();
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "adm-test-tok";

                DdbotAdminApi.ProbeSync();
                Assert(DdbotAdminApi.Available, "Admin API 探测应成功");
                Assert(DdbotAdminApi.OneBotOnline == true && DdbotAdminApi.UptimeSec == 42, "OneBot 在线与运行时长应正确解析");

                bool li; string nm, msg, err;
                Assert(DdbotAdminApi.GetPlatformAccount("bilibili", out li, out nm, out msg, out err) && li && nm == "测试号", "平台账号查询失败: " + err);

                var pushes = DdbotAdminApi.GetPushes(20, "", "", out err);
                Assert(pushes.Count == 1 && pushes[0].Site == "bilibili" && pushes[0].Status == "sent", "推送流水解析失败: " + err);

                int total; Dictionary<string, int> bySite;
                Assert(DdbotAdminApi.GetSubsSummary(out total, out bySite, out err) && total == 2 && bySite["douyin"] == 1, "订阅摘要解析失败: " + err);

                var subs = DdbotAdminApi.GetSubsList(out err);
                Assert(subs.Count == 1 && subs[0].Site == "douyin" && subs[0].ID == "dy123", "订阅列表解析失败: " + err);

                Assert(DdbotAdminApi.AddSub("huya", "9988", "live", 10001, out err) && subAdded, "添加订阅失败: " + err);
                Assert(DdbotAdminApi.RemoveSub("huya", "9988", "live", 10001, out err) && subRemoved, "删除订阅失败: " + err);
                Assert(DdbotAdminApi.TryReloadConfig(out err) && reloaded, "热重载配置失败: " + err);
                Assert(!authFailed, "所有请求都必须携带正确的 Bearer token");
            }
            finally
            {
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminLegacyFallback()
        {
            string dir = Fixture("adm-legacy");
            Reset(dir);
            int port = FreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();

            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    byte[] b = Encoding.UTF8.GetBytes("404 Not Found");
                    ctx.Response.StatusCode = 404;
                    ctx.Response.OutputStream.Write(b, 0, b.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.ResetForTest();
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.ProbeSync();
                Assert(!DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline == null, "404 时必须降级为不可用兼容模式");
                string err;
                Assert(!DdbotAdminApi.TryReloadConfig(out err) && err.Length > 0, "旧版热重载应返回 false 并给出原因");
            }
            finally
            {
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminSafeLogCleanup()
        {
            string dir = Fixture("adm-clean-logs");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            string ddLogs = Path.Combine(dd, "logs");
            string qqLogs = Path.Combine(dd, "qq-logs");
            string napLogs = Path.Combine(dir, "NapCat", "logs");
            Directory.CreateDirectory(ddLogs);
            Directory.CreateDirectory(qqLogs);
            Directory.CreateDirectory(napLogs);

            string old1 = Path.Combine(ddLogs, "2026-11-01.log");
            string old2 = Path.Combine(qqLogs, "2026-11-01.log");
            string old3 = Path.Combine(napLogs, "2026-11-01.log");
            string freshLog = Path.Combine(ddLogs, "today.log");
            string yaml = Path.Combine(dd, "application.yaml");
            string db = Path.Combine(dd, ".lsp.db");
            string ini = Path.Combine(dir, "ddbot-manager.ini");

            foreach (string f in new[] { old1, old2, old3, freshLog, yaml, db, ini })
            {
                File.WriteAllText(f, "keep-or-clean-sample-data", Encoding.UTF8);
            }
            DateTime oldTime = DateTime.Now.AddDays(-10);
            File.SetLastWriteTime(old1, oldTime);
            File.SetLastWriteTime(old2, oldTime);
            File.SetLastWriteTime(old3, oldTime);
            File.SetLastWriteTime(yaml, oldTime);
            File.SetLastWriteTime(db, oldTime);
            File.SetLastWriteTime(ini, oldTime);

            G.CfgSet("DDBotDir", dd);
            G.CfgSet("NapCatDir", Path.Combine(dir, "NapCat"));
            G.CfgSet("ManagerHome", dir);

            int del; long freed;
            DdbotAdminApi.CleanOldLogs(7, out del, out freed);
            Assert(del == 3 && freed > 0, "应仅删除 3 个过期 .log 文件，实际=" + del);
            Assert(!File.Exists(old1) && !File.Exists(old2) && !File.Exists(old3), "过期 .log 必须被清理");
            Assert(File.Exists(freshLog), "未过期的当天日志不得删除");
            Assert(File.Exists(yaml) && File.Exists(db) && File.Exists(ini), "白名单外配置与数据库即使很旧也绝不能删除");
        }

        private static void AdminPushNavLayout()
        {
            string dir = Fixture("adm-nav-layout");
            Reset(dir);
            string[] titles = MainForm.NavItemTitles;
            Assert(titles.Length == 8, "含组件终端页后导航总数应为 8");
            Assert(titles[0] == "主页" && titles[2] == "邮件与通知" && titles[4] == "命令定制" && titles[5] == "版本更新" && titles[6] == "推送监控" && titles[7] == "组件终端",
                "导航顺序必须符合 8 项最新布局，原索引不变且末项为组件终端");

            using (var form = new MainForm(true))
            {
                form.Show();
                form.OpenPushMonitorPage();
                Application.DoEvents();
                Assert(form.PushMonitorVisible, "切换到推送监控页后应可见");

                form.OpenConsoleHostPage();
                Application.DoEvents();
                Assert(form.ConsoleHostVisible, "切换到组件终端页后应可见");

                var navBtns = (List<Button>)typeof(MainForm).GetField("navBtns", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                var btnCheckUpdate = (Button)typeof(MainForm).GetField("btnCheckUpdate", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                Assert(navBtns.Count == 8 && btnCheckUpdate != null, "侧栏导航按钮与检查更新按钮必须齐全");
                Rectangle lastNavRect = navBtns[7].Bounds;
                Rectangle updRect = btnCheckUpdate.Bounds;
                Assert(!lastNavRect.IntersectsWith(updRect), "新增导航项不得与底部检查更新按钮重叠");
                form.Hide();
            }
        }

        private static void AdminSelfUpdateRollbackScript()
        {
            string dir = Fixture("adm-selfupdate-rollback");
            Reset(dir);
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string ps1 = Path.Combine(exeDir, "selfupdate_apply.ps1");
            try
            {
                if (File.Exists(ps1)) File.Delete(ps1);
                bool launched = SelfUpdate.LaunchUpdater(Path.Combine(dir, "DDBOTManager.new.exe"));
                Assert(launched && File.Exists(ps1), "测试模式下应生成 selfupdate_apply.ps1");
                string body = File.ReadAllText(ps1, Encoding.UTF8);
                Assert(body.IndexOf("_prev-", StringComparison.Ordinal) >= 0 && body.IndexOf("Copy-Item -LiteralPath $dst -Destination $bak", StringComparison.Ordinal) >= 0,
                    "替换前必须备份旧版管理器");
                Assert(body.IndexOf("Start-Sleep -Seconds 3", StringComparison.Ordinal) >= 0 && body.IndexOf("$needRollback", StringComparison.Ordinal) >= 0,
                    "替换后必须做存活检测并在失败或闪退时回滚");
                Assert(body.IndexOf("Copy-Item -LiteralPath $bak -Destination $dst", StringComparison.Ordinal) >= 0,
                    "回滚分支必须从备份还原旧版程序并重新拉起");
            }
            finally
            {
                try { if (File.Exists(ps1)) File.Delete(ps1); } catch { }
            }
        }

        private static void AdminInstallAutoPullLifecycle()
        {
            string dir = Fixture("adm-install-autopull");
            Reset(dir);
            G.CfgSet("DDBotAutoPull", "1");
            G.CfgSet("NapCatAutoRestart", "1");
            G.InstallInProgress = false;
            G.NapCatInstallInProgress = false;
            G.HoldDDBot = false;
            G.DDBotHold = false;
            try
            {
                Assert(G.BeginInstallJob("DDBOT"), "应允许启动 DDBOT 安装作业");
                Assert(G.BeginInstallJob("NapCat"), "应允许启动 NapCat 安装作业");
                Assert(G.InstallInProgress && G.NapCatInstallInProgress, "安装期间必须暂关 DDBOT 与 NapCat 自动拉起");

                G.FinishInstallJob("DDBOT");
                G.FinishInstallJob("NapCat");
                G.ApplyFinishedInstallJobs();

                Assert(!G.InstallInProgress && !G.NapCatInstallInProgress, "安装完成后必须自动恢复自动拉起状态");
                Assert(!G.DDBotHold, "未设置 HoldDDBot 时不得把 DDBOT 锁死在关闭状态");
                Assert(G.CfgGet("DDBotAutoPull") == "1" && G.CfgGet("NapCatAutoRestart") == "1", "用户自身的自动拉起配置不得被篡改");
            }
            finally
            {
                G.InstallInProgress = false;
                G.NapCatInstallInProgress = false;
                G.HoldDDBot = false;
                G.DDBotHold = false;
            }
        }

        private static byte[] MakeTestPng(byte tag)
        {
            return new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, tag };
        }

        private static void AdminMimeInlineQrMail()
        {
            byte[] png = MakeTestPng(0x42);
            string mimeWithQr = Net.BuildMimeMessageWithInlinePng(
                "DDBOT <bot@example.com>", "user@example.com", "【凭证失效】测试", "第一行\n第二行", png, "预计 3 分钟内有效");
            Assert(mimeWithQr.IndexOf("Content-Type: multipart/related;", StringComparison.Ordinal) >= 0, "含图邮件必须采用 multipart/related");
            Assert(mimeWithQr.IndexOf("Content-Type: multipart/alternative;", StringComparison.Ordinal) >= 0, "含图邮件必须内含 multipart/alternative");
            Assert(mimeWithQr.IndexOf("Content-Type: image/png; name=\"qrcode.png\"", StringComparison.Ordinal) >= 0, "含图邮件必须带 image/png 附件段");
            Assert(mimeWithQr.IndexOf("Content-ID: <qr@ddbot>", StringComparison.Ordinal) >= 0, "含图邮件必须带 cid:qr@ddbot");
            Assert(mimeWithQr.IndexOf(Convert.ToBase64String(png), StringComparison.Ordinal) >= 0, "含图邮件必须内嵌 PNG 的 Base64 数据");

            string mimePlain = Net.BuildMimeMessageWithInlinePng(
                "DDBOT <bot@example.com>", "user@example.com", "【上线通知】测试", "纯文本内容", null, null);
            Assert(mimePlain.IndexOf("Content-Type: text/plain; charset=utf-8", StringComparison.Ordinal) >= 0, "无图邮件必须降级为 text/plain");
            Assert(mimePlain.IndexOf("multipart/related", StringComparison.Ordinal) < 0, "无图邮件不得包含 multipart/related");
        }

        private static void AdminRequestLoginQrCode()
        {
            string dir = Fixture("adm-req-qr");
            Reset(dir);
            int port = FreePort();
            byte[] biliPng = MakeTestPng(0x11);
            byte[] weiboPng = MakeTestPng(0x22);
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            bool return404 = false;

            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    if (return404)
                    {
                        ctx.Response.StatusCode = 404;
                        byte[] b404 = Encoding.UTF8.GetBytes("{\"error\":\"not found\"}");
                        ctx.Response.OutputStream.Write(b404, 0, b404.Length);
                        ctx.Response.Close();
                        continue;
                    }
                    string reqBody;
                    using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) reqBody = sr.ReadToEnd();
                    string plat = reqBody.IndexOf("weibo", StringComparison.OrdinalIgnoreCase) >= 0 ? "weibo" : "bilibili";
                    byte[] raw = plat == "weibo" ? weiboPng : biliPng;
                    string resp = "{\"session\":\"sess-" + plat + "\",\"platform\":\"" + plat + "\",\"state\":\"waiting\",\"image\":\"data:image/png;base64," + Convert.ToBase64String(raw) + "\"}";
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok";

                byte[] gotBili; string sessBili; string errBili;
                Assert(DdbotAdminApi.RequestLoginQrCode("bilibili", out gotBili, out sessBili, out errBili), "应成功获取 B站二维码：" + errBili);
                Assert(sessBili == "sess-bilibili" && gotBili.Length == biliPng.Length && gotBili[11] == 0x11, "B站二维码字节与 session 必须匹配");

                byte[] gotWeibo; string sessWeibo; string errWeibo;
                Assert(DdbotAdminApi.RequestLoginQrCode("weibo", out gotWeibo, out sessWeibo, out errWeibo), "应成功获取微博二维码：" + errWeibo);
                Assert(sessWeibo == "sess-weibo" && gotWeibo.Length == weiboPng.Length && gotWeibo[11] == 0x22, "微博二维码字节与 session 必须匹配");

                return404 = true;
                byte[] gotOld; string sessOld; string errOld;
                Assert(!DdbotAdminApi.RequestLoginQrCode("bilibili", out gotOld, out sessOld, out errOld), "旧版 404 应返回 false");
                Assert(gotOld == null && (errOld.IndexOf("404", StringComparison.Ordinal) >= 0 || errOld.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0),
                    "旧版降级应返回 404/not found 错误信息，实际=" + errOld);
            }
            finally
            {
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminPlatformQrNotifyAndRecover()
        {
            string dir = Fixture("adm-cookie-qr-loop");
            Reset(dir);
            G.CfgSet("AttachQrInMail", "1");
            G.CfgSet("NativeOnlineNotify", "1");

            int port = FreePort();
            byte[] biliPng = MakeTestPng(0xA1);
            byte[] weiboPng = MakeTestPng(0xB2);
            bool biliLoggedInServer = false;
            bool weiboLoggedInServer = false;

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string path = ctx.Request.Url.AbsolutePath;
                    string resp = "{}";
                    if (path == "/api/v1/platform/account")
                    {
                        string site = ctx.Request.QueryString["site"] ?? "";
                        bool ok = site == "weibo" ? weiboLoggedInServer : biliLoggedInServer;
                        resp = ok
                            ? "{\"site\":\"" + site + "\",\"loggedIn\":true,\"name\":\"测试号\"}"
                            : "{\"site\":\"" + site + "\",\"loggedIn\":false,\"message\":\"cookie expired\"}";
                    }
                    else if (path == "/api/v1/login/qrcode")
                    {
                        string reqBody;
                        using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) reqBody = sr.ReadToEnd();
                        bool isWeibo = reqBody.IndexOf("weibo", StringComparison.OrdinalIgnoreCase) >= 0;
                        byte[] raw = isWeibo ? weiboPng : biliPng;
                        resp = "{\"session\":\"s1\",\"image\":\"data:image/png;base64," + Convert.ToBase64String(raw) + "\"}";
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            var sent = new List<Tuple<string, string, byte[], string>>();
            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok";
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c)
                {
                    sent.Add(Tuple.Create(t, b, p, c));
                };

                bool? biliState = null;
                bool? weiboState = null;
                DateTime? biliAlertAt = null;
                DateTime? weiboAlertAt = null;

                // 1) B站失效：应发出带 B站 PNG 的凭证失效邮件
                MainForm.CheckSiteCookie("bilibili", "B站", 3, ref biliState, ref biliAlertAt, 0);
                Assert(sent.Count == 1, "首次 B站失效应触发 1 封通知");
                Assert(sent[0].Item1.IndexOf("B站", StringComparison.Ordinal) >= 0 && sent[0].Item3 != null && sent[0].Item3[11] == 0xA1, "B站失效邮件必须附带 B站二维码");
                Assert(sent[0].Item4 != null && sent[0].Item4.IndexOf("3 分钟", StringComparison.Ordinal) >= 0, "B站二维码应标注约 3 分钟有效期");
                Assert(biliState == false && biliAlertAt != null, "B站状态应记为未登录并记录冷却时间");

                // 2) 冷却期内再次检查 B站：不得重复发信
                MainForm.CheckSiteCookie("bilibili", "B站", 3, ref biliState, ref biliAlertAt, 0);
                Assert(sent.Count == 1, "6 小时冷却期内 B站不得重复发码轰炸");

                // 3) 微博同时失效：状态隔离，必须照常发出微博二维码
                MainForm.CheckSiteCookie("weibo", "微博", 5, ref weiboState, ref weiboAlertAt, 0);
                Assert(sent.Count == 2, "B站冷却不得影响微博独立发送失效通知");
                Assert(sent[1].Item1.IndexOf("微博", StringComparison.Ordinal) >= 0 && sent[1].Item3 != null && sent[1].Item3[11] == 0xB2, "微博失效邮件必须附带微博二维码");

                // 4) B站扫码恢复：应发【恢复上线】纯文本通知并清零冷却
                biliLoggedInServer = true;
                MainForm.CheckSiteCookie("bilibili", "B站", 3, ref biliState, ref biliAlertAt, 0);
                Assert(sent.Count == 3, "B站恢复登录后应发送【恢复上线】通知");
                Assert(sent[2].Item1.IndexOf("恢复上线", StringComparison.Ordinal) >= 0 && sent[2].Item3 == null, "恢复上线通知应为纯文本且标题包含恢复上线");
                Assert(biliState == true && biliAlertAt == null, "B站恢复后应清零冷却计时以便下次真掉线立即告警");
            }
            finally
            {
                Net.NotifyCaptureForTest = null;
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminYamlCommentAndQuoteClean()
        {
            string dir = Fixture("adm-yaml-clean");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"),
                "admin:\n" +
                "  enable: true # 开关\n" +
                "  addr: \"127.0.0.1:15631\"   # 监听地址；想从其它机器/手机访问改成 0.0.0.0:15631\n" +
                "  token: \"tok#123\" # 保留引号内的井号\n",
                Encoding.UTF8);
            bool enabled; string baseUrl, token;
            DdbotAdminApi.ReadAdminConfig(out enabled, out baseUrl, out token);
            Assert(enabled, "带行尾注释的 enable: true 必须识别为 true");
            Assert(baseUrl == "http://127.0.0.1:15631", "带引号和行尾注释的 addr 必须解析正确，实际=" + baseUrl);
            Assert(token == "tok#123", "带引号的 token 必须保留内部 # 并剥离外部注释，实际=" + token);
        }

        private static void AdminWeiboExpiredDetection()
        {
            string dir = Fixture("adm-weibo-exp");
            Reset(dir);
            int port = FreePort();
            int mode = 0; // 0=过期HTML报错且无uid, 1=真实在线且有uid
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string resp = mode == 0
                        ? "{\"site\":\"weibo\",\"qrLogin\":true,\"loggedIn\":true,\"message\":\"SUB 已配置（取账号信息失败：invalid character '\\u003c' looking for beginning of value）\",\"mode\":\"login\"}"
                        : "{\"site\":\"weibo\",\"qrLogin\":true,\"loggedIn\":true,\"uid\":\"12345678\",\"name\":\"微博测试号\",\"mode\":\"login\"}";
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok";

                bool loggedIn; string name, msg, err;
                Assert(DdbotAdminApi.GetPlatformAccount("weibo", out loggedIn, out name, out msg, out err), "应成功解析微博账号响应");
                Assert(!loggedIn, "DDBOT 返回 loggedIn=true 但 uid 为空且报错取账号信息失败时，必须修正为 false");

                mode = 1;
                Assert(DdbotAdminApi.GetPlatformAccount("weibo", out loggedIn, out name, out msg, out err), "应成功解析在线微博响应");
                Assert(loggedIn && name == "微博测试号", "uid 非空且无报错时必须维持 loggedIn=true");
            }
            finally
            {
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminCookieRenewAndReload()
        {
            string dir = Fixture("adm-cookie-renew");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"),
                "weibo:\n" +
                "  sub: \"old_sub\"\n" +
                "bilibili:\n" +
                "  SESSDATA: \"old_sess\"\n" +
                "  bili_jct: \"old_jct\"\n",
                Encoding.UTF8);

            int port = FreePort();
            int reloadCount = 0;
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    if (ctx.Request.Url.AbsolutePath == "/api/v1/config/reload") reloadCount++;
                    byte[] bytes = Encoding.UTF8.GetBytes("{\"reload\":{\"ok\":true}}");
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok";
                CookieRenew.FetchOverrideForTest = delegate(string site)
                {
                    var d = new Dictionary<string, string>();
                    if (site == "weibo") d["sub"] = "SECRET_WEIBO_SUB_TOKEN_1234567890";
                    else if (site == "bilibili") { d["SESSDATA"] = "SECRET_BILI_SESS_99"; d["bili_jct"] = "SECRET_JCT_88"; }
                    return d;
                };

                G.DrainLog();
                string d1, d2;
                Assert(CookieRenew.TryRenewPlatform("weibo", true, out d1), "微博续期应成功：" + d1);
                Assert(CookieRenew.TryRenewPlatform("bilibili", true, out d2), "B站续期应成功：" + d2);
                Assert(reloadCount == 2, "两次续期应均触发 Admin API 热重载，实际=" + reloadCount);

                var wSec = BotConfig.GetSection("weibo");
                var bSec = BotConfig.GetSection("bilibili");
                Assert(wSec["sub"].Contains("SECRET_WEIBO_SUB_TOKEN_1234567890"), "微博 sub 应写入 application.yaml");
                Assert(bSec["SESSDATA"].Contains("SECRET_BILI_SESS_99") && bSec["bili_jct"].Contains("SECRET_JCT_88"), "B站凭据应写入 application.yaml");

                string allLogs = string.Join("\n", G.DrainLog());
                Assert(!allLogs.Contains("SECRET_WEIBO_SUB_TOKEN_1234567890")
                    && !allLogs.Contains("SECRET_BILI_SESS_99")
                    && !allLogs.Contains("SECRET_JCT_88"), "日志严禁出现任何明文 Cookie");
            }
            finally
            {
                CookieRenew.ResetForTest();
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminCheckSiteCookieAutoRenewLoop()
        {
            string dir = Fixture("adm-autorenew-loop");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "weibo:\n  sub: \"old\"\n", Encoding.UTF8);

            G.CfgSet("AutoRenewCookie", "1");
            G.CfgSet("AttachQrInMail", "1");
            G.CfgSet("NativeOnlineNotify", "1");

            int port = FreePort();
            bool weiboOk = false;
            byte[] weiboPng = MakeTestPng(0xC3);
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string path = ctx.Request.Url.AbsolutePath;
                    string resp = "{}";
                    if (path == "/api/v1/platform/account")
                    {
                        resp = weiboOk
                            ? "{\"site\":\"weibo\",\"loggedIn\":true,\"uid\":\"1001\",\"name\":\"微博主\"}"
                            : "{\"site\":\"weibo\",\"loggedIn\":false,\"message\":\"expired\"}";
                    }
                    else if (path == "/api/v1/config/reload")
                    {
                        resp = "{\"reload\":{\"ok\":true}}";
                    }
                    else if (path == "/api/v1/login/qrcode")
                    {
                        resp = "{\"session\":\"s2\",\"image\":\"data:image/png;base64," + Convert.ToBase64String(weiboPng) + "\"}";
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            var sent = new List<Tuple<string, string, byte[], string>>();
            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok";
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c)
                {
                    sent.Add(Tuple.Create(t, b, p, c));
                };

                // 场景 1：自动续期成功 → 发【自动续期成功】，不发二维码失效邮件
                CookieRenew.FetchOverrideForTest = delegate(string site)
                {
                    weiboOk = true;
                    return new Dictionary<string, string> { { "sub", "NEW_SUB_AUTO_RENEW_OK_123456" } };
                };
                bool? state = null;
                DateTime? alertAt = null;
                MainForm.CheckSiteCookie("weibo", "微博", 5, ref state, ref alertAt, 0);
                Assert(sent.Count == 1 && sent[0].Item1.IndexOf("自动续期成功", StringComparison.Ordinal) >= 0 && sent[0].Item3 == null,
                    "自动续期成功后应发送纯文本【自动续期成功】通知，不应发二维码邮件");
                Assert(state == true && alertAt == null, "自动续期成功后状态必须转为在线且清零冷却");

                // 场景 2：自动续期失败 → 无缝回落带二维码【凭证失效】邮件
                CookieRenew.ResetForTest();
                weiboOk = false;
                CookieRenew.FetchOverrideForTest = delegate(string site) { return null; };
                MainForm.CheckSiteCookie("weibo", "微博", 5, ref state, ref alertAt, 0);
                Assert(sent.Count == 2 && sent[1].Item1.IndexOf("凭证失效", StringComparison.Ordinal) >= 0 && sent[1].Item3 != null && sent[1].Item3[11] == 0xC3,
                    "自动续期失败必须回落发送带二维码的【凭证失效】告警");
                Assert(sent[1].Item2.IndexOf("自动续期", StringComparison.Ordinal) >= 0, "回落邮件正文应附注已尝试自动续期");
            }
            finally
            {
                CookieRenew.ResetForTest();
                Net.NotifyCaptureForTest = null;
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminDarkThemeAudit()
        {
            string dir = Fixture("adm-dark-theme");
            Reset(dir);

            using (var cmd = new CommandsPage())
            {
                var foundTb = new List<TextBox>();
                var foundCb = new List<ComboBox>();
                var disabledCopy = new List<Button>();
                Action<Control> walk = null;
                walk = delegate(Control c)
                {
                    if (c is TextBox) foundTb.Add((TextBox)c);
                    else if (c is ComboBox) foundCb.Add((ComboBox)c);
                    else if (c is Button && ((Button)c).Text == "复制" && !((Button)c).Enabled) disabledCopy.Add((Button)c);
                    foreach (Control ch in c.Controls) walk(ch);
                };
                walk(cmd);
                Assert(foundTb.Count > 0 && foundCb.Count > 0, "CommandsPage 必须包含输入与下拉控件");
                foreach (TextBox tb in foundTb)
                    Assert(tb.BackColor == MainForm.Deep && (tb.ForeColor == MainForm.Fg || tb.ForeColor == MainForm.FgDim), "命令定制页输入框必须使用 Deep/Fg(或FgDim) 配色");
                foreach (ComboBox cb in foundCb)
                    Assert(cb.BackColor == MainForm.Deep && cb.ForeColor == MainForm.Fg && cb.FlatStyle == FlatStyle.Flat && cb.DrawMode == DrawMode.OwnerDrawFixed, "命令定制页下拉框必须使用 Flat+OwnerDrawFixed+Deep/Fg 配色");
                Assert(disabledCopy.Count > 0, "CommandsPage 应包含未填参数时的禁用态复制按钮");
                foreach (Button b in disabledCopy)
                    Assert(b.BackColor == MainForm.Deep && b.ForeColor == MainForm.FgDim, "命令定制页禁用态复制按钮必须切至 Deep/FgDim 暗色样式");
            }

            string qr = Path.Combine(dir, "qr.png");
            File.WriteAllBytes(qr, MakeTestPng(0x01));
            using (var pop = new QrPopup("测试扫码", qr, "提示", false))
            {
                pop.ConfigureRefresh(delegate { return true; });
                PictureBox pic = (PictureBox)typeof(QrPopup).GetField("pic", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pop);
                Button btn = (Button)typeof(QrPopup).GetField("refreshQr", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pop);
                Assert(pop.BackColor == MainForm.Card && pop.ForeColor == MainForm.Fg, "QrPopup 窗体必须使用 Card/Fg 暗色主题");
                Assert(pic.BackColor == Color.White, "二维码图像区必须保持白底以确保可扫");
                Assert(btn != null && btn.FlatStyle == FlatStyle.Flat && btn.BackColor == MainForm.Accent, "QrPopup 刷新按钮必须使用 Accent 紫扁平样式");
            }

            using (var form = new MainForm(true))
            {
                var menu = (ContextMenuStrip)typeof(MainForm).GetField("avatarMenu", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                Assert(menu != null && menu.Renderer is G.DarkMenuRenderer && menu.BackColor == MainForm.Card, "头像菜单必须绑定 DarkMenuRenderer 与 Card 背景色");

                form.OpenPushMonitorPage();
                form.PerformLayout();
                var pushPage = (PushMonitorPage)typeof(MainForm).GetField("pushPage", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                var lvs = new List<ListView>();
                var sws = new List<G.DarkToggleSwitch>();
                var cbs = new List<ComboBox>();
                var topBtns = new List<Button>();
                Action<Control> walkPush = null;
                walkPush = delegate(Control c)
                {
                    if (c is ListView) lvs.Add((ListView)c);
                    else if (c is G.DarkToggleSwitch) sws.Add((G.DarkToggleSwitch)c);
                    else if (c is ComboBox) cbs.Add((ComboBox)c);
                    else if (c is Button)
                    {
                        string t = c.Text ?? "";
                        if (t == "刷新" || t == "热重载配置" || t == "打开 WebUI" || t == "清理7天前日志") topBtns.Add((Button)c);
                    }
                    foreach (Control ch in c.Controls) walkPush(ch);
                };
                walkPush(pushPage);
                Assert(lvs.Count == 2 && lvs[0].OwnerDraw && lvs[1].OwnerDraw, "推送监控双 ListView 必须开启 OwnerDraw 以消除白表头");
                Assert(sws.Count == 1 && sws[0].BackColor == MainForm.Card, "推送监控自动续期必须采用 DarkToggleSwitch+Card 配色");
                foreach (ComboBox cb in cbs)
                    Assert(cb.BackColor == MainForm.Deep && cb.ForeColor == MainForm.Fg && cb.DrawMode == DrawMode.OwnerDrawFixed, "推送监控下拉框必须采用 OwnerDrawFixed+Deep/Fg 深色绘制");
                Assert(topBtns.Count == 4, "推送监控顶部必须包含 4 个操作按钮");
                foreach (Button b in topBtns)
                    Assert(b.Left >= 0 && b.Right <= b.Parent.ClientSize.Width, "顶部操作按钮必须完整落在 topBar 宽度内（不越界也不左偏）");
            }
        }

        private static void AdminMaintenanceAndToggles()
        {
            string dir = Fixture("adm-r72-maint");
            Reset(dir);

            G.MaintenanceInProgress = false;
            G.MigrationInProgress = false;
            G.InstallInProgress = false;
            G.NapCatInstallInProgress = false;
            Assert(!G.IsAnyMaintenanceActive(), "全部维护标记为 false 时不应处于维护锁定态");
            G.MaintenanceInProgress = true;
            Assert(G.IsAnyMaintenanceActive(), "开启 MaintenanceInProgress 后必须锁定自动拉起守护");
            G.MaintenanceInProgress = false;
            G.MigrationInProgress = true;
            Assert(G.IsAnyMaintenanceActive(), "开启 MigrationInProgress 后必须锁定自动拉起守护");
            G.MigrationInProgress = false;

            using (var sw = new G.DarkToggleSwitch())
            {
                int fired = 0;
                sw.CheckedChanged += delegate { fired++; };
                sw.SetCheckedSilent(true);
                Assert(sw.Checked && fired == 0, "SetCheckedSilent 不得触发用户变更事件");
                sw.Checked = false;
                Assert(!sw.Checked && fired == 1, "切换 Checked 属性必须触发 CheckedChanged");
            }

            using (var form = new MainForm(true))
            {
                var sw = (G.DarkToggleSwitch)typeof(MainForm).GetField("homeAutoStartSwitch", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                Assert(sw != null && !sw.Checked, "主页开机启动开关默认应为关闭");
                Label st = (Label)typeof(MainForm).GetField("stateText", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                Assert(st != null && st.Width >= 220, "标题栏状态文字宽度必须充足以避免进程运行中文字被截断");
            }
        }

        private static void AdminPushMultiFilterAndSort()
        {
            var summary = PushMonitorPage.FormatSubsSummary(36, new Dictionary<string, int> {
                { "bilibili", 35 }, { "douyin", 0 }, { "weibo", 1 }, { "twitter", 0 }
            });
            Assert(summary.IndexOf("bilibili:35", StringComparison.Ordinal) >= 0
                && summary.IndexOf("weibo:1", StringComparison.Ordinal) >= 0
                && summary.IndexOf("douyin:0", StringComparison.Ordinal) < 0,
                "订阅摘要必须隐藏 0 订阅平台，实际：" + summary);

            var pushes = new List<PushItem>
            {
                new PushItem { Time = "2026-12-10T10:00:00", Site = "bilibili", Type = "live", GroupCode = 1001, Target = "111", Status = "sent", Summary = "主播A开播" },
                new PushItem { Time = "2026-12-10T11:00:00", Site = "bilibili", Type = "news", GroupCode = 1001, Target = "111", Status = "failed", Summary = "主播A动态" },
                new PushItem { Time = "2026-12-10T12:00:00", Site = "weibo", Type = "news", GroupCode = 2002, Target = "222", Status = "sent", Summary = "博主B发文" }
            };
            var p1 = PushMonitorPage.FilterAndSortPushes(pushes, "bilibili", "news", "1001", "failed", "主播A", 0, true);
            Assert(p1.Count == 1 && p1[0].Target == "111", "推送流水多维组合过滤（平台+类型+群号+状态+搜索）必须精准命中 1 条");

            var subs = new List<SubItem>
            {
                new SubItem { Site = "bilibili", GroupCode = 1001, ID = "999", Name = "测试主播", Type = "live" },
                new SubItem { Site = "bilibili", GroupCode = 2002, ID = "999", Name = "测试主播", Type = "news" },
                new SubItem { Site = "weibo", GroupCode = 2002, ID = "888", Name = "测试博主", Type = "news" }
            };
            var sById = PushMonitorPage.FilterAndSortSubs(subs, "", "", "", "999", 1, false);
            Assert(sById.Count == 2 && sById[0].GroupCode == 2002, "同一主播ID按群号降序过滤排序必须准确");
            var sByGroupType = PushMonitorPage.FilterAndSortSubs(subs, "bilibili", "2002", "news", "", -1, true);
            Assert(sByGroupType.Count == 1 && sByGroupType[0].Type == "news", "按平台+群号+类型多维过滤必须精准命中 1 条");
        }

        private static void AdminWsClientOfflineLogBoundary()
        {
            Assert(DdbotLog.IsOfflineLogLine("time=\"2026-12-11T12:48:29+08:00\" level=\"error\" msg=\"Read error: read tcp 127.0.0.1:15630->127.0.0.1:57595: wsarecv: An existing connection was forcibly closed by the remote host.\" module=\"wsclient\""),
                "必须识别 wsclient wsarecv Read error 为下线边界");
            Assert(DdbotLog.IsOfflineLogLine("time=\"2026-12-11T13:16:23+08:00\" level=\"info\" msg=\"WebSocket 服务端已启动：ws://127.0.0.1:15630/\" module=\"wsclient\""),
                "必须识别 WebSocket 服务端已启动 为进程重启边界");
            Assert(DdbotLog.IsOfflineLogLine("time=\"2026-12-11T12:00:00+08:00\" level=\"info\" msg=\"bot 已下线：3849080455\""),
                "必须识别中文 bot 已下线");

            string[] lines = new string[]
            {
                "time=\"2026-12-11T10:00:00+08:00\" level=\"info\" msg=\"bot 已上线：3849080455\" module=\"messenger\"",
                "time=\"2026-12-11T12:48:29+08:00\" level=\"error\" msg=\"Read error: read tcp 127.0.0.1:15630->127.0.0.1:57595: wsarecv: An existing connection was forcibly closed by the remote host.\" module=\"wsclient\""
            };
            bool hitBoundary;
            string uin;
            bool ok = DdbotLog.ScanLinesForOnline(lines, out hitBoundary, out uin);
            Assert(!ok && hitBoundary, "wsclient Read error 出现在 bot 已上线之后时必须判定离线且标记 hitOfflineBoundary");
        }

        private static void AdminNapCatEverAvailableGuard()
        {
            string dir = Fixture("adm-napcat-ever");
            Reset(dir);
            try
            {
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                NapCatApi.EverAvailable = true; // 模拟此前已连通 WebUI，当前重启中 state == ST_UNKNOWN

                Assert(!NapCatApi.OnlineAny(), "曾连通 WebUI 在重启不可达期间 OnlineAny 必须保守返回 false");
                Assert(!NapCatApi.ScannedAny(), "曾连通 WebUI 在重启不可达期间 ScannedAny 必须保守返回 false");

                G.QrOutageSince = DateTime.Now.AddSeconds(-30);
                G.CfgSet("NativeOnlineNotify", "1");
                var sent = new List<string>();
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c) { sent.Add(t); };

                using (var form = new MainForm(true))
                {
                    bool filled = form.TickNapCatSession();
                    Assert(!filled, "EverAvailable 期间 TickNapCatSession 不应触发在线回填");
                }
                Assert(sent.Count == 0, "EverAvailable 期间绝对不得发出假上线通知，实际：" + sent.Count);
                Assert(G.QrOutageSince != null, "EverAvailable 期间不得误清掉线计时 QrOutageSince");
            }
            finally
            {
                Net.NotifyCaptureForTest = null;
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                G.QrOutageSince = null;
            }
        }

        private static void AdminOnlineNotifyCooldownAndGuard()
        {
            string dir = Fixture("adm-online-cool");
            Reset(dir);
            bool online = false;
            var sent = new List<string>();
            try
            {
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                G.CfgSet("NativeOnlineNotify", "1");
                NapCatApi.OnlineOverride = delegate { return online; };
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c) { sent.Add(t); };

                using (var form = new MainForm(true))
                {
                    // 先掉线 -> 第一次上线：发 1 封【上线通知】
                    online = false;
                    form.TickNapCatSession();
                    online = true;
                    form.TickNapCatSession();
                    Assert(sent.Count == 1 && sent[0].IndexOf("上线通知", StringComparison.Ordinal) >= 0,
                        "首次恢复在线应发出 1 封上线通知，实际：" + sent.Count);

                    // 60s 内再次闪烁掉线 -> 上线：应被冷却抑制，不再发第 2 封
                    online = false;
                    form.TickNapCatSession();
                    online = true;
                    form.TickNapCatSession();
                    Assert(sent.Count == 1, "60 秒冷却期内再次上线必须跳过重复发送，实际：" + sent.Count);
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = null;
                Net.NotifyCaptureForTest = null;
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
            }
        }

        private static string RealCtrlHttp(int port, string path, string method, string token)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path);
            r.Method = method;
            r.Timeout = 5000;
            r.AllowAutoRedirect = false;
            r.Proxy = null;
            if (token != null) r.Headers["X-DDM-Token"] = token;
            if (method == "POST") r.ContentLength = 0;
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return ((int)resp.StatusCode) + "|" + sr.ReadToEnd();
            }
            catch (WebException ex)
            {
                HttpWebResponse resp = ex.Response as HttpWebResponse;
                if (resp == null) throw;
                using (resp)
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return ((int)resp.StatusCode) + "|" + sr.ReadToEnd();
            }
        }

        private static void AdminCtrlSelfUpdateApiLoop()
        {
            string dir = Fixture("adm-ctrl-selfupdate");
            Reset(dir);
            int port = CtrlFreePort();
            string tok = "r74-selfupdate-test-token-01";
            G.CfgSet("CtrlEnabled", "1");
            G.CfgSet("CtrlPort", port.ToString());
            G.CfgSet("CtrlToken", tok);
            G.CfgSet("ManagerLocalR", "74");
            SelfUpdate.ResetForTest();
            lock (G.ResLock) { G.PendingSelfUpdate = null; }
            try
            {
                Assert(Net.CtrlStart(), "真实控制面必须能成功启动");

                // 1. 鉴权与方法守卫
                Assert(RealCtrlHttp(port, "/api/selfupdate", "POST", null).StartsWith("403|"), "无 token 必须 403");
                Assert(RealCtrlHttp(port, "/api/selfupdate?token=" + tok, "POST", null).StartsWith("403|"), "查询串 token 必须 403");
                Assert(RealCtrlHttp(port, "/api/selfupdate/status", "GET", "wrong-token-123456").StartsWith("403|"), "错 token 必须 403");
                Assert(RealCtrlHttp(port, "/api/selfupdate", "GET", tok).StartsWith("405|"), "GET /api/selfupdate 必须 405");
                Assert(RealCtrlHttp(port, "/api/selfupdate/status", "POST", tok).StartsWith("405|"), "POST /api/selfupdate/status 必须 405");

                // 2. /api/status 包含管理器版本号
                string st = RealCtrlHttp(port, "/api/status", "GET", tok);
                Assert(st.StartsWith("200|") && st.Contains("\"localR\":74") && st.Contains("\"version\":\"R74\""),
                    "/api/status 必须返回管理器版本号，实际：" + st);

                // 3. 触发静默自更新 -> 后台走 check+download -> 投递 AutoApply=true 的 ready 结果
                string fakeNew = Path.Combine(dir, "DDBOTManager.new.exe");
                File.WriteAllText(fakeNew, "fake-bin");
                SelfUpdate.CheckOverrideForTest = delegate(bool manual, bool force)
                {
                    return new SelfUpdate.Result
                    {
                        Stage = "offer",
                        Manual = manual,
                        LocalR = 74,
                        RemoteR = 75,
                        Tag = "r75-20261211",
                        ReleaseName = "R75 Test",
                        Url = "https://example.invalid/DDBOTManager.exe",
                        AssetSize = 8
                    };
                };
                SelfUpdate.DownloadOverrideForTest = delegate(SelfUpdate.Result r)
                {
                    return new SelfUpdate.Result
                    {
                        Stage = "ready",
                        Manual = r.Manual,
                        LocalR = r.LocalR,
                        RemoteR = r.RemoteR,
                        Tag = r.Tag,
                        ReleaseName = r.ReleaseName,
                        LocalPath = fakeNew,
                        AssetSize = 8
                    };
                };

                string trig = RealCtrlHttp(port, "/api/selfupdate", "POST", tok);
                Assert(trig.StartsWith("200|") && trig.Contains("\"code\":0") && trig.Contains("\"accepted\":true"),
                    "POST /api/selfupdate 应受理并返回 code=0，实际：" + trig);

                // 等待后台线程完成进入 applying
                string suSt = "";
                for (int i = 0; i < 40; i++)
                {
                    suSt = RealCtrlHttp(port, "/api/selfupdate/status", "GET", tok);
                    if (suSt.Contains("\"state\":\"applying\"")) break;
                    Thread.Sleep(50);
                }
                Assert(suSt.Contains("\"state\":\"applying\"") && suSt.Contains("\"remoteR\":75") && suSt.Contains("\"tag\":\"r75-20261211\""),
                    "自更新状态应推进至 applying，实际：" + suSt);

                SelfUpdate.Result pending;
                lock (G.ResLock) { pending = G.PendingSelfUpdate; G.PendingSelfUpdate = null; }
                Assert(pending != null && pending.Stage == "ready" && pending.AutoApply,
                    "必须向 UI 投递 Stage=ready 且 AutoApply=true 的静默应用结果");

                // applying 阶段再次触发必须返回 409 busy
                string dup = RealCtrlHttp(port, "/api/selfupdate", "POST", tok);
                Assert(dup.StartsWith("200|") && dup.Contains("\"code\":409") && dup.Contains("\"busy\""),
                    "applying 期间重复触发必须返回 code=409 busy，实际：" + dup);
            }
            finally
            {
                Net.CtrlStop();
                SelfUpdate.ResetForTest();
                lock (G.ResLock) { G.PendingSelfUpdate = null; }
            }
        }

        private static void AdminCtrlSelfUpdateForceAndCliForward()
        {
            string dir = Fixture("adm-ctrl-selfupdate-force");
            Reset(dir);
            int port = CtrlFreePort();
            string tok = "r74-selfupdate-test-token-02";
            G.CfgSet("CtrlEnabled", "1");
            G.CfgSet("CtrlPort", port.ToString());
            G.CfgSet("CtrlToken", tok);
            G.CfgSet("ManagerLocalR", "74");
            SelfUpdate.ResetForTest();
            lock (G.ResLock) { G.PendingSelfUpdate = null; }
            try
            {
                Assert(Net.CtrlStart(), "控制面应启动");
                string fakeNew = Path.Combine(dir, "DDBOTManager.new.exe");
                File.WriteAllText(fakeNew, "fake-bin");
                SelfUpdate.CheckOverrideForTest = delegate(bool manual, bool force)
                {
                    return new SelfUpdate.Result
                    {
                        Stage = "none",
                        Manual = manual,
                        LocalR = 74,
                        RemoteR = 74,
                        Tag = "r74-20261211",
                        Url = "https://example.invalid/DDBOTManager.exe",
                        AssetSize = 8
                    };
                };
                SelfUpdate.DownloadOverrideForTest = delegate(SelfUpdate.Result r)
                {
                    return new SelfUpdate.Result
                    {
                        Stage = "ready",
                        Manual = r.Manual,
                        LocalR = r.LocalR,
                        RemoteR = r.RemoteR,
                        Tag = r.Tag,
                        LocalPath = fakeNew,
                        AssetSize = 8
                    };
                };

                // 不带 force：CLI 转发带 wait 应观测到 up_to_date 并返回 0，且不投递 PendingSelfUpdate
                int rc = SelfUpdate.TriggerControlApi(port, tok, false, true, 10);
                Assert(rc == 0, "已是最新时 TriggerControlApi(wait=true) 应返回 0，实际：" + rc);
                Assert(SelfUpdate.GetStatus().State == "up_to_date", "状态应为 up_to_date，实际：" + SelfUpdate.GetStatus().State);
                lock (G.ResLock) { Assert(G.PendingSelfUpdate == null, "已是最新不得投递安装任务"); }

                // 带 force=true：同版本也应进入下载并应用
                int rcForce = SelfUpdate.TriggerControlApi(port, tok, true, false, 10);
                Assert(rcForce == 0, "force=1 转发应返回 0，实际：" + rcForce);
                for (int i = 0; i < 40; i++)
                {
                    if (SelfUpdate.GetStatus().State == "applying") break;
                    Thread.Sleep(50);
                }
                Assert(SelfUpdate.GetStatus().State == "applying", "force=1 应推进至 applying，实际：" + SelfUpdate.GetStatus().State);

                // applying 期间 CLI 转发应收到 409 并返回退出码 4
                int rcBusy = SelfUpdate.TriggerControlApi(port, tok, false, false, 10);
                Assert(rcBusy == 4, "409 busy 时 CLI 转发应返回退出码 4，实际：" + rcBusy);
            }
            finally
            {
                Net.CtrlStop();
                SelfUpdate.ResetForTest();
                lock (G.ResLock) { G.PendingSelfUpdate = null; }
            }
        }

        private static void AdminCliRunAutoUpdateSync()
        {
            string dir = Fixture("adm-cli-selfupdate-sync");
            Reset(dir);
            SelfUpdate.ResetForTest();
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string ps1 = Path.Combine(exeDir, "selfupdate_apply.ps1");
            try
            {
                // 1. 已是最新 -> 返回 0，不生成替换脚本
                if (File.Exists(ps1)) File.Delete(ps1);
                SelfUpdate.CheckOverrideForTest = delegate(bool m, bool f)
                {
                    return new SelfUpdate.Result { Stage = "none", LocalR = 74, RemoteR = 74, Tag = "r74" };
                };
                Assert(SelfUpdate.RunAutoUpdateSync(false) == 0, "无更新时 RunAutoUpdateSync 应返回 0");
                Assert(!File.Exists(ps1), "无更新不得生成替换脚本");

                // 2. 有新版本 -> 下载并生成 selfupdate_apply.ps1（测试模式抑制拉起），返回 0
                string fakeNew = Path.Combine(dir, "DDBOTManager.new.exe");
                File.WriteAllText(fakeNew, "fake-bin");
                SelfUpdate.CheckOverrideForTest = delegate(bool m, bool f)
                {
                    return new SelfUpdate.Result { Stage = "offer", LocalR = 74, RemoteR = 75, Tag = "r75", Url = "https://example.invalid/DDBOTManager.exe" };
                };
                SelfUpdate.DownloadOverrideForTest = delegate(SelfUpdate.Result r)
                {
                    return new SelfUpdate.Result { Stage = "ready", LocalR = 74, RemoteR = 75, Tag = "r75", LocalPath = fakeNew };
                };
                Assert(SelfUpdate.RunAutoUpdateSync(false) == 0, "有更新且落盘脚本成功应返回 0");
                Assert(File.Exists(ps1), "应生成 selfupdate_apply.ps1");

                // 3. 新一轮 CLI 检查失败 -> 返回 1（先重置上一轮 applying 状态模拟独立进程调用）
                SelfUpdate.ResetForTest();
                SelfUpdate.CheckOverrideForTest = delegate(bool m, bool f)
                {
                    return new SelfUpdate.Result { Stage = "fail", Err = "mock network fail" };
                };
                Assert(SelfUpdate.RunAutoUpdateSync(false) == 1, "检查失败应返回 1");
            }
            finally
            {
                try { if (File.Exists(ps1)) File.Delete(ps1); } catch { }
                SelfUpdate.ResetForTest();
            }
        }

        private sealed class FixedDeadProxyForTest : IWebProxy
        {
            private readonly Uri proxyUri;
            public ICredentials Credentials { get; set; }
            public FixedDeadProxyForTest(int deadPort) { proxyUri = new Uri("http://127.0.0.1:" + deadPort + "/"); }
            public Uri GetProxy(Uri destination) { return proxyUri; }
            public bool IsBypassed(Uri host) { return false; }
        }

        private static void AdminDeadProxyFallbackHttp()
        {
            string dir = Fixture("adm-dead-proxy-http");
            Reset(dir);
            int livePort = CtrlFreePort();
            int deadPort = CtrlFreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + livePort + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); } catch { break; }
                    try
                    {
                        string path = ctx.Request.Url.AbsolutePath;
                        if (path == "/text")
                        {
                            byte[] b = Encoding.UTF8.GetBytes("{\"ok\":true}");
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentLength64 = b.Length;
                            ctx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (path == "/bytes")
                        {
                            byte[] b = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentLength64 = b.Length;
                            ctx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (path == "/head")
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.Headers["X-Test-Head"] = "yes";
                        }
                        else if (path == "/post")
                        {
                            string posted = "";
                            using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) posted = sr.ReadToEnd();
                            byte[] b = Encoding.UTF8.GetBytes("echo:" + posted);
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentLength64 = b.Length;
                            ctx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        else if (path == "/404")
                        {
                            byte[] b = Encoding.UTF8.GetBytes("not-found");
                            ctx.Response.StatusCode = 404;
                            ctx.Response.ContentLength64 = b.Length;
                            ctx.Response.OutputStream.Write(b, 0, b.Length);
                        }
                        ctx.Response.OutputStream.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                Net.ResetProxyStateForTest();
                Net.ProxyOverrideForTest = new FixedDeadProxyForTest(deadPort);
                Net.ProxySkipProactiveProbeForTest = true;   // 先验证被动 WebException 回退，且首轮失败后自动记住死代理

                int code;
                string body = Net.HttpGet("http://127.0.0.1:" + livePort + "/text", null, 5000, out code);
                Assert(code == 200 && body == "{\"ok\":true}", "死代理下 HttpGet 应自动回退直连成功，实际 code=" + code + " body=" + body);
                Assert(Net.ProxyReactiveFallbackCountForTest == 1, "首次撞死代理应触发 1 次被动回退并记入冷却缓存，实际：" + Net.ProxyReactiveFallbackCountForTest);

                string err;
                byte[] bin = Net.HttpGetBytes("http://127.0.0.1:" + livePort + "/bytes", null, 5000, out code, out err);
                Assert(code == 200 && bin != null && bin.Length == 4 && bin[0] == 0x89, "死代理下 HttpGetBytes 应命中冷却缓存直接绕过代理成功");

                Dictionary<string, string> rh;
                bool headOk = Net.FetchHeaders("http://127.0.0.1:" + livePort + "/head", "", 5000, out rh);
                Assert(headOk && rh.ContainsKey("X-Test-Head") && rh["X-Test-Head"] == "yes", "死代理下 FetchHeaders 应命中冷却缓存直接绕过代理成功");

                string postResp = Net.HttpPostForm("http://127.0.0.1:" + livePort + "/post", "a=1&b=2", out code);
                Assert(code == 200 && postResp == "echo:a=1&b=2", "死代理下 HttpPostForm 应命中冷却缓存直接绕过代理成功，实际：" + postResp);
                Assert(Net.ProxyFallbackCountForTest == 4 && Net.ProxyProactiveBypassCountForTest == 3,
                    "后续 3 次应命中死代理缓存直接主动绕过（总=4, 主动=3, 被动=1），实际：总=" + Net.ProxyFallbackCountForTest + " 主动=" + Net.ProxyProactiveBypassCountForTest);

                // 无代理时收到真实 404 不得触发代理回退
                Net.ResetProxyStateForTest();
                string nf = Net.HttpGet("http://127.0.0.1:" + livePort + "/404", null, 5000, out code);
                Assert(code == 404 && nf == "not-found", "真实 404 应直接返回状态码 404");
                Assert(Net.ProxyFallbackCountForTest == 0, "真实 HTTP 404 不得误触发代理回退");
            }
            finally
            {
                Net.ResetProxyStateForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminDeadProxyFallbackFastDownload()
        {
            string dir = Fixture("adm-dead-proxy-dl");
            Reset(dir);
            int livePort = CtrlFreePort();
            int deadPort = CtrlFreePort();
            byte[] payload = Encoding.UTF8.GetBytes("PK\x03\x04dummy-zip-payload-for-proxy-fallback");
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + livePort + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); } catch { break; }
                    try
                    {
                        if (ctx.Request.Url.AbsolutePath == "/pkg.zip")
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentLength64 = payload.Length;
                            ctx.Response.OutputStream.Write(payload, 0, payload.Length);
                        }
                        else
                        {
                            ctx.Response.StatusCode = 404;
                        }
                        ctx.Response.OutputStream.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                // 1. 主动探活：检测到本机回环死代理，首轮直接绕过代理下载，0 次被动重试
                Net.ResetProxyStateForTest();
                Net.ProxyOverrideForTest = new FixedDeadProxyForTest(deadPort);
                string dest = Path.Combine(dir, "pkg.zip");
                var logs = new List<string>();
                Net.FastDownload("http://127.0.0.1:" + livePort + "/pkg.zip", dest, "DDBOT-Test", null, "", delegate(string m) { logs.Add(m); }, "测试包");
                Assert(File.Exists(dest), "死代理下 FastDownload 应主动绕过代理直连并落盘目标文件");
                byte[] got = File.ReadAllBytes(dest);
                Assert(got.Length == payload.Length && got[0] == 'P' && got[1] == 'K', "下载内容必须完整一致");
                Assert(Net.ProxyProactiveBypassCountForTest == 1 && Net.ProxyReactiveFallbackCountForTest == 0,
                    "回环死代理应主动探活直接绕过，实际主动=" + Net.ProxyProactiveBypassCountForTest + " 被动=" + Net.ProxyReactiveFallbackCountForTest);
                Assert(logs.Exists(delegate(string m) { return m.Contains("自动绕过代理直连"); }), "进度日志应记录自动绕过代理直连");

                // 2. 真实 HTTP 404 应正常抛 WebException 且不误增回退计数
                Net.ResetProxyStateForTest();
                bool threw = false;
                try { Net.FastDownload("http://127.0.0.1:" + livePort + "/missing.zip", Path.Combine(dir, "missing.zip"), "DDBOT-Test", null, "", null, "测试包"); }
                catch (WebException) { threw = true; }
                Assert(threw && Net.ProxyFallbackCountForTest == 0, "404 下载失败应正常抛出且不触发代理回退");
            }
            finally
            {
                Net.ResetProxyStateForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminSystemProxyProactiveHeal()
        {
            string dir = Fixture("adm-sys-proxy-heal");
            Reset(dir);
            try
            {
                Util.ResetSystemProxyCacheForTest();
                Net.ResetProxyStateForTest();

                // 1. 解析 Windows IE 多协议方案表与简单格式
                string h; int p;
                Assert(Util.ParseProxyServerEndpoint("http=127.0.0.1:7890;https=127.0.0.1:7891;socks=127.0.0.1:7892", out h, out p)
                    && h == "127.0.0.1" && p == 7891, "方案表应优先解析 https 端点，实际：" + h + ":" + p);
                Assert(Util.ParseProxyServerEndpoint("127.0.0.1:10809", out h, out p)
                    && h == "127.0.0.1" && p == 10809, "简单 host:port 格式应正确解析");
                Assert(!Util.ParseProxyServerEndpoint("", out h, out p), "空串应返回 false");

                // 2. 注册表开了系统代理但端口不可达 -> SystemProxyActive 必须返回 false 并把该代理记入死代理缓存
                Util.SystemProxyServerOverrideForTest = delegate() { return "http=127.0.0.1:7890;https=127.0.0.1:7890;socks=127.0.0.1:7890"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return false; };
                Assert(!Util.SystemProxyActive(), "残留死代理时 SystemProxyActive 必须返回 false（避免把死直连排在镜像前面）");
                Assert(Net.IsProxyMarkedDead("127.0.0.1:7890"), "发现死代理后必须同步标记到 Net 死代理缓存");
                var cands = Versions.BuildDownloadCandidates("https://gh-proxy.com/", Util.SystemProxyActive());
                Assert(cands[0] == "https://gh-proxy.com/", "死代理下下载候选仍应镜像优先，实际首位：" + cands[0]);

                // 3. 代理端口恢复存活 -> 重置缓存后 SystemProxyActive 返回 true 且清除死代理标记
                Util.ResetSystemProxyCacheForTest();
                Util.SystemProxyServerOverrideForTest = delegate() { return "127.0.0.1:7890"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return host == "127.0.0.1" && port == 7890; };
                Assert(Util.SystemProxyActive(), "活代理时 SystemProxyActive 应返回 true");
                Assert(!Net.IsProxyMarkedDead("127.0.0.1:7890"), "活代理应清除死代理标记");
            }
            finally
            {
                Util.ResetSystemProxyCacheForTest();
                Net.ResetProxyStateForTest();
            }
        }

        private static void AdminLiveProxyAndAutoMirrorOrder()
        {
            string dir = Fixture("adm-live-proxy-auto-mirror");
            Reset(dir);
            try
            {
                Util.ResetSystemProxyCacheForTest();
                Net.ResetProxyStateForTest();
                Net.MirrorSpeedTestOverrideForTest = null;

                // 1. 运行期切换系统代理：从死代理 7890 -> 活代理 7897，CreateHttpRequest 必须实时切换（不锁死启动快照）
                Util.SystemProxyServerOverrideForTest = delegate() { return "127.0.0.1:7890"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return false; };
                bool bypassed;
                HttpWebRequest r1 = Net.CreateHttpRequest("https://example.invalid/a", false, out bypassed);
                Assert(bypassed && r1.Proxy == null, "死代理状态下 CreateHttpRequest 必须主动绕过并返回 Proxy=null");

                // 模拟运行期用户切换代理软件端口到 7897 且存活，ProbeSystemProxyNow 立即生效
                Util.SystemProxyServerOverrideForTest = delegate() { return "127.0.0.1:7897"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return host == "127.0.0.1" && port == 7897; };
                string pk; bool pdead;
                Assert(Util.ProbeSystemProxyNow(out pk, out pdead) && !pdead && pk == "127.0.0.1:7897",
                    "ProbeSystemProxyNow 必须立即感知新端口 7897 存活，实际：" + pk + " dead=" + pdead);
                HttpWebRequest r2 = Net.CreateHttpRequest("https://example.invalid/b", false, out bypassed);
                Assert(!bypassed && r2.Proxy != null && r2.Proxy.GetProxy(new Uri("https://example.invalid/b")).Port == 7897,
                    "运行期切到活代理 7897 后 CreateHttpRequest 必须立刻使用 7897，不锁死旧快照");

                // 2. 镜像设为 auto 时，EnsureAutoMirrorPicked 必须先实时探活处理死代理，再测延迟选最快源
                Util.SystemProxyServerOverrideForTest = delegate() { return "http=127.0.0.1:7890;https=127.0.0.1:7890"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return false; };
                G.CfgSet("GithubMirror", "auto");
                Util.SaveCfg();

                bool proxyDeadBeforeSpeedTest = false;
                bool includedDirectTarget = false;
                Net.MirrorSpeedTestOverrideForTest = delegate(List<string> targets)
                {
                    proxyDeadBeforeSpeedTest = Net.IsProxyMarkedDead("127.0.0.1:7890") && Util.IsSystemProxyDeadNow();
                    includedDirectTarget = targets != null && targets.Contains("");
                    var res = new Dictionary<string, int>();
                    foreach (string t in targets) res[t] = -1;
                    res["https://ghfast.top/"] = 120;
                    res["https://gh-proxy.com/"] = 450;
                    return res;
                };
                ConfigForm.EnsureAutoMirrorPicked();
                Assert(proxyDeadBeforeSpeedTest, "镜像=auto 时必须在测速前先完成系统代理检查并标记死代理");
                Assert(includedDirectTarget, "自动测速目标必须同时包含直连(\"\")与预设镜像");
                Assert(G.CfgGet("GithubMirror") == "https://ghfast.top/", "应自动选择并保存延迟最低的镜像，实际：" + G.CfgGet("GithubMirror"));

                // 3. 活代理下直连延迟最低时，应保存直连("")而非写坏配置
                Util.SystemProxyServerOverrideForTest = delegate() { return "127.0.0.1:7897"; };
                Util.TcpProbeOverrideForTest = delegate(string host, int port) { return port == 7897; };
                G.CfgSet("GithubMirror", "auto");
                Net.MirrorSpeedTestOverrideForTest = delegate(List<string> targets)
                {
                    var res = new Dictionary<string, int>();
                    foreach (string t in targets) res[t] = 500;
                    res[""] = 85;
                    return res;
                };
                ConfigForm.EnsureAutoMirrorPicked();
                Assert(G.CfgGet("GithubMirror") == "", "直连延迟最低时应自动选为直连(\"\")，实际：" + G.CfgGet("GithubMirror"));
            }
            finally
            {
                Net.MirrorSpeedTestOverrideForTest = null;
                Util.ResetSystemProxyCacheForTest();
                Net.ResetProxyStateForTest();
            }
        }

        private static void AdminSelfUpdateHardeningAudit()
        {
            string dir = Fixture("adm-selfupd-harden");
            Reset(dir);
            int port = CtrlFreePort();
            byte[] goodPayload = Encoding.UTF8.GetBytes("GOOD_RELEASE_BINARY_PAYLOAD_1234567890");
            string goodSha;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] h = sha.ComputeHash(goodPayload);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                goodSha = sb.ToString();
            }
            byte[] badHtml = Encoding.UTF8.GetBytes("<html>blocked by mirror</html>");

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); } catch { break; }
                    try
                    {
                        byte[] b = ctx.Request.Url.AbsolutePath == "/bad" ? badHtml : goodPayload;
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = b.Length;
                        ctx.Response.OutputStream.Write(b, 0, b.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                SelfUpdate.ResetForTest();
                G.SuppressProcessLaunch = true;
                string tmp = Path.Combine(dir, "dl.new.exe");
                var r = new SelfUpdate.Result { Tag = "r76", AssetSize = goodPayload.Length, AssetDigest = goodSha };

                // 1. 脏镜像返回 HTTP 200 HTML -> TryDownloadAndVerifyChannel 必须返回 false 并删掉脏文件（不短路后备源）
                long gotSize; string gotSha, err;
                bool okBad = SelfUpdate.TryDownloadAndVerifyChannel("http://127.0.0.1:" + port + "/bad", tmp, null, "", r, null, out gotSize, out gotSha, out err);
                Assert(!okBad && !File.Exists(tmp) && err.Contains("大小校验失败"), "脏包必须单渠道内拦截并删除临时文件，实际：" + err);

                // 2. 正常源 -> 三闸校验通过并落盘
                bool okGood = SelfUpdate.TryDownloadAndVerifyChannel("http://127.0.0.1:" + port + "/good", tmp, null, "", r, null, out gotSize, out gotSha, out err);
                Assert(okGood && File.Exists(tmp) && gotSize == goodPayload.Length && gotSha == goodSha, "正常源应通过大小与 sha256 校验，实际：" + err);

                // 3. applying 状态保护：StartCheck/RunAutoUpdateSync 拒入，且 PostResult 不允许普通结果覆盖待应用的 AutoApply ready
                Type suType = typeof(SelfUpdate);
                suType.GetMethod("SetStatus", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { "applying", 76, "r76", "r76", "" });
                Assert(SelfUpdate.IsApplying(), "applying 状态识别应为 true");
                Assert(SelfUpdate.RunAutoUpdateSync(false) == 4, "applying 态下 RunAutoUpdateSync 必须返回 4 (busy)");

                var readyAuto = new SelfUpdate.Result { Stage = "ready", AutoApply = true, RemoteR = 76, Tag = "r76" };
                var plainOffer = new SelfUpdate.Result { Stage = "offer", AutoApply = false, RemoteR = 76, Tag = "r76" };
                MethodInfo postMi = suType.GetMethod("PostResult", BindingFlags.NonPublic | BindingFlags.Static);
                lock (G.ResLock) { G.PendingSelfUpdate = null; }
                postMi.Invoke(null, new object[] { readyAuto });
                postMi.Invoke(null, new object[] { plainOffer });
                lock (G.ResLock)
                {
                    Assert(G.PendingSelfUpdate == readyAuto, "普通检查结果不得覆盖待应用的 AutoApply ready 结果");
                    G.PendingSelfUpdate = null;
                }

                // 4. 自动检查间隔天数合法范围与非法回落默认值 7
                G.CfgSet("ManagerUpdateIntervalDays", "3");
                Assert(SelfUpdate.GetCheckIntervalDays() == 3, "自定义 3 天应生效");
                G.CfgSet("ManagerUpdateIntervalDays", "0");
                Assert(SelfUpdate.GetCheckIntervalDays() == 7, "0 天非法应回落默认 7 天");
                G.CfgSet("ManagerUpdateIntervalDays", "999");
                Assert(SelfUpdate.GetCheckIntervalDays() == 7, "超上限应回落默认 7 天");
                G.CfgSet("ManagerUpdateIntervalDays", "abc");
                Assert(SelfUpdate.GetCheckIntervalDays() == 7, "非数字应回落默认 7 天");
            }
            finally
            {
                SelfUpdate.ResetForTest();
                lock (G.ResLock) { G.PendingSelfUpdate = null; }
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminUpdateIntervalStepperAndLayout()
        {
            PrepareUi("adm-update-stepper-layout");
            using (var form = new MainForm(true))
            {
                form.Show();
                Application.DoEvents();
                form.OpenSettingsPage("版本更新");
                Application.DoEvents();

                ConfigForm cfg = ConfigForm.Instance;
                Assert(cfg != null, "ConfigForm 实例必须存在");
                TabPage tp4 = cfg.tabs.SelectedTab;
                Assert(tp4 != null && tp4.Text == "版本更新", "当前应处于版本更新页");

                TextBox daysBox = UiTree(tp4).OfType<TextBox>().Single(t => t.Name == "UpdateIntervalDaysBox");
                Button decBtn = UiTree(tp4).OfType<Button>().Single(b => b.Name == "BtnUpdateDaysDec");
                Button incBtn = UiTree(tp4).OfType<Button>().Single(b => b.Name == "BtnUpdateDaysInc");

                // 1. 默认 7 天，点 + 变 8、点 - 变 7，均实时落盘
                Assert(daysBox.Text == "7" && SelfUpdate.GetCheckIntervalDays() == 7, "默认检查间隔应为 7 天，实际：" + daysBox.Text);
                incBtn.PerformClick();
                Assert(daysBox.Text == "8" && G.CfgGet("ManagerUpdateIntervalDays") == "8", "点 + 应加 1 天并保存");
                decBtn.PerformClick();
                Assert(daysBox.Text == "7" && G.CfgGet("ManagerUpdateIntervalDays") == "7", "点 - 应减 1 天并保存");

                // 2. 支持自定义直接输入 + 边界截断（最小 1、最大 90）
                daysBox.Text = "15";
                typeof(ConfigForm).GetMethod("ParseAndCommitUpdateDays", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(cfg, new object[] { true });
                Assert(daysBox.Text == "15" && SelfUpdate.GetCheckIntervalDays() == 15, "自定义输入 15 应保存生效");

                daysBox.Text = "0";
                typeof(ConfigForm).GetMethod("ParseAndCommitUpdateDays", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(cfg, new object[] { true });
                Assert(daysBox.Text == "1" && SelfUpdate.GetCheckIntervalDays() == 1, "输入 0 应钳制到下限 1 天");
                decBtn.PerformClick();
                Assert(daysBox.Text == "1", "下限 1 天继续点 - 不得小于 1");

                daysBox.Text = "120";
                typeof(ConfigForm).GetMethod("ParseAndCommitUpdateDays", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(cfg, new object[] { true });
                Assert(daysBox.Text == "90" && SelfUpdate.GetCheckIntervalDays() == 90, "输入 120 应钳制到上限 90 天");
                incBtn.PerformClick();
                Assert(daysBox.Text == "90", "上限 90 天继续点 + 不得超过 90");

                // 3. 排版对齐校验：全页统一左齐 16 / 输入列 178 / 右齐 696（含结果框与下载进度面板），且输入框不塌缩成 15px
                ComboBox mirrorCb = (ComboBox)typeof(ConfigForm).GetField("mirrorCombo", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(cfg);
                Button speedBtn = tp4.Controls.OfType<Button>().Single(b => b.Text == "测速");
                Button autoBtn = tp4.Controls.OfType<Button>().Single(b => b.Text == "自动选择");
                TextBox verBox = (TextBox)typeof(ConfigForm).GetField("verLabel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(cfg);
                Control dlPan = (Control)typeof(ConfigForm).GetField("dlPanel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(cfg);
                Assert(mirrorCb.Left == 178 && decBtn.Left == 178, "镜像下拉与检查间隔行必须统一左对齐到 178px");
                Assert(mirrorCb.Right + 6 <= speedBtn.Left && speedBtn.Right + 6 <= autoBtn.Left,
                    "镜像下拉、测速、自动选择按钮之间必须有清晰间距且无重叠");
                Assert(autoBtn.Right == 696 && verBox.Left == 16 && verBox.Right == 696 && dlPan.Left == 16 && dlPan.Right == 696,
                    "版本更新页各行、结果框与下载面板必须统一对齐 L=16..R=696，实际 autoR=" + autoBtn.Right + " verR=" + verBox.Right + " dlR=" + dlPan.Right);
                Assert(daysBox.BorderStyle == BorderStyle.FixedSingle && daysBox.Height >= 20,
                    "天数输入框必须带 FixedSingle 边框且高度 >=20px（不得塌缩成 15px），实际 H=" + daysBox.Height);
                Assert(decBtn.Top - mirrorCb.Top == 32, "相邻表单行间距必须统一为 32px");
            }
            G.UiForm = null;
        }

        private static void AdminNapCat30sGraceAndOnlineNotifyGuard()
        {
            string dir = Fixture("adm-napcat-30s-grace");
            Reset(dir);
            DateTime fakeNow = new DateTime(2026, 12, 13, 0, 51, 0);
            var sent = new List<string>();
            try
            {
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                NapCatApi.NowOverrideForTest = delegate { return fakeNow; };
                MainForm.SessionNowForTest = delegate { return fakeNow; };
                G.CfgSet("NativeOnlineNotify", "1");
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c) { sent.Add(t); };

                // 1. 验证 30 秒超时与 30 秒瞬断宽限期常量
                Assert(NapCatApi.ProbeTimeoutMs == 30000 && NapCatApi.OnlineUnreachableGraceSec == 30,
                    "NapCat 探测超时与在线瞬断宽限期必须为 30 秒");

                // 2. 已在线时遇到瞬时超时/不可达：30 秒宽限期内必须维持 ST_ONLINE，不误判离线
                NapCatApi.SetStateForTest(2 /* ST_ONLINE */, true);
                NapCatApi.HandleProbeFailure("超时 1");
                Assert(NapCatApi.IsOnline && NapCatApi.OnlineAny(), "首次超时不得把已在线误判为离线");

                fakeNow = fakeNow.AddSeconds(25);
                NapCatApi.HandleProbeFailure("超时 2");
                Assert(NapCatApi.IsOnline && NapCatApi.OnlineAny(), "25 秒内（<30s）连续超时仍应在宽限期内保持在线");

                // 超过 30 秒且连续失败 >=2 次：才正式降级为 ST_UNKNOWN（离线）
                fakeNow = fakeNow.AddSeconds(6); // 总计 31s
                NapCatApi.HandleProbeFailure("超时 3");
                Assert(!NapCatApi.IsOnline && !NapCatApi.OnlineAny(), "超过 30 秒宽限期仍不可达时应降级为离线");

                // 3. TickNapCatSession：已在线状态下遇到 <30s 的 ST_UNKNOWN 瞬断再恢复，不得误发【上线通知】
                bool online = true;
                NapCatApi.ResetStateForTest();
                NapCatApi.OnlineOverride = delegate { return online; };
                using (var form = new MainForm(true))
                {
                    form.TickNapCatSession(); // 建立初始在线状态 lastQqOnlineState = true
                    Assert(sent.Count == 0, "初始在线不得发上线通知");

                    // 瞬断 20 秒后恢复（State 为 ST_UNKNOWN，无掉线事件）
                    online = false;
                    form.TickNapCatSession();
                    fakeNow = fakeNow.AddSeconds(20);
                    form.TickNapCatSession();
                    online = true;
                    form.TickNapCatSession();
                    Assert(sent.Count == 0, "30 秒内的未知态瞬断恢复绝不得误发【上线通知】，实际：" + sent.Count);

                    // 真实持续离线 >= 30 秒后恢复：应发 1 封【上线通知】
                    online = false;
                    form.TickNapCatSession();
                    fakeNow = fakeNow.AddSeconds(31);
                    form.TickNapCatSession();
                    online = true;
                    form.TickNapCatSession();
                    Assert(sent.Count == 1, "持续离线满 30 秒后恢复应发出 1 封【上线通知】，实际：" + sent.Count);

                    // 180 秒冷却期内再次真掉线（31s）再恢复：仍应被冷却拦截，不重复发第 2 封
                    fakeNow = fakeNow.AddSeconds(60);
                    online = false;
                    form.TickNapCatSession();
                    fakeNow = fakeNow.AddSeconds(31);
                    form.TickNapCatSession();
                    online = true;
                    form.TickNapCatSession();
                    Assert(sent.Count == 1, "180 秒冷却期内不得连发第 2 封【上线通知】，实际：" + sent.Count);
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = null;
                NapCatApi.ResetStateForTest();
                MainForm.SessionNowForTest = null;
                Net.NotifyCaptureForTest = null;
                DdbotAdminApi.ResetForTest();
            }
        }

        private static void AdminColdStartNoFalseOnlineNotify()
        {
            string dir = Fixture("adm-cold-start-online");
            Reset(dir);
            DateTime fakeNow = new DateTime(2026, 12, 13, 2, 1, 0);
            var sent = new List<string>();
            try
            {
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                NapCatApi.NowOverrideForTest = delegate { return fakeNow; };
                MainForm.SessionNowForTest = delegate { return fakeNow; };
                G.CfgSet("NativeOnlineNotify", "1");
                G.CfgSet("DDBotDir", Path.Combine(dir, "empty-ddbot"));
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c) { sent.Add(t); };

                // 1. 管理器冷启动首拍：WebUI 尚未完成首次探测（ST_UNKNOWN, everAvailable=false），日志也无近两天上线记录
                using (var form = new MainForm(true))
                {
                    form.TickNapCatSession(); // t=0s: OnlineAny()=false（冷启动未知态）
                    fakeNow = fakeNow.AddSeconds(6);
                    NapCatApi.SetStateForTest(2 /* ST_ONLINE */, true); // 首轮 WebUI 探测返回在线
                    form.TickNapCatSession();
                    Assert(sent.Count == 0, "管理器冷启动首轮探测返回在线不得误发【上线通知】，实际：" + sent.Count);
                }

                // 2. 管理器冷启动首拍即收到 WebUI 明确离线（ST_OFFLINE），随后用户扫码登录成功 -> 必须发 1 封【上线通知】
                sent.Clear();
                NapCatApi.ResetStateForTest();
                NapCatApi.SetStateForTest(0 /* ST_OFFLINE */, true);
                using (var form = new MainForm(true))
                {
                    form.TickNapCatSession();
                    fakeNow = fakeNow.AddSeconds(5);
                    NapCatApi.SetStateForTest(2 /* ST_ONLINE */, true);
                    form.TickNapCatSession();
                    Assert(sent.Count == 1 && sent[0].IndexOf("上线通知", StringComparison.Ordinal) >= 0,
                        "冷启动明确 WebUI 离线后恢复上线应发出 1 封【上线通知】，实际：" + sent.Count);
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = null;
                NapCatApi.ResetStateForTest();
                MainForm.SessionNowForTest = null;
                Net.NotifyCaptureForTest = null;
                DdbotAdminApi.ResetForTest();
            }
        }

        private static void AdminNapCatUnauthorizedAutoRelogin()
        {
            string dir = Fixture("adm-napcat-relogin");
            Reset(dir);
            string napDir = Path.Combine(dir, "NapCat");
            string cfgDir = Path.Combine(napDir, "config");
            Directory.CreateDirectory(cfgDir);

            int port = FreePort();
            File.WriteAllText(Path.Combine(cfgDir, "webui.json"),
                "{\"port\":" + port + ",\"token\":\"testtok123\"}", new UTF8Encoding(false));
            G.CfgSet("NapCatDir", napDir);

            int loginCount = 0;
            string activeCred = "cred-v1";
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string path = ctx.Request.Url.AbsolutePath;
                    string auth = ctx.Request.Headers["Authorization"] ?? "";
                    string resp = "{}";
                    if (path == "/api/auth/login")
                    {
                        Interlocked.Increment(ref loginCount);
                        resp = "{\"code\":0,\"data\":{\"Credential\":\"" + activeCred + "\"},\"message\":\"success\"}";
                    }
                    else if (auth != "Bearer " + activeCred)
                    {
                        // 精确复现 NapCat 重启后旧 Bearer 令牌返回 HTTP 200 + code=-1 + Unauthorized
                        resp = "{\"code\":-1,\"message\":\"Unauthorized\"}";
                    }
                    else if (path == "/api/QQLogin/CheckLoginStatus")
                    {
                        resp = "{\"code\":0,\"data\":{\"isLogin\":true,\"coreReady\":true,\"loginPhase\":\"ready\",\"qrLoginAccepted\":false},\"message\":\"success\"}";
                    }
                    else if (path == "/api/QQLogin/RefreshQRcode")
                    {
                        resp = "{\"code\":0,\"data\":{\"qrcodeurl\":\"https://example.invalid/qr\"},\"message\":\"success\"}";
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                NapCatApi.ResetStateForTest();
                Assert(NapCatApi.IsUnauthorizedResponse("{\"code\":-1,\"message\":\"Unauthorized\"}"),
                    "必须识别 HTTP 200 + code=-1 + Unauthorized 为凭据失效");
                Assert(!NapCatApi.IsUnauthorizedResponse("{\"code\":0,\"data\":{\"isLogin\":false},\"message\":\"success\"}"),
                    "正常 data 响应不得误判为 Unauthorized");

                // 1. 首次探测拿到 cred-v1 并确认在线
                NapCatApi.ProbeNow();
                Assert(NapCatApi.IsOnline && loginCount == 1,
                    "首次 ProbeNow 应登录 1 次并识别在线，实际 loginCount=" + loginCount + ", state=" + NapCatApi.State);

                // 2. 模拟 NapCat 重启：服务端切换为 cred-v2，旧 cred-v1 返回 Unauthorized
                activeCred = "cred-v2";
                NapCatApi.ProbeNow();
                Assert(NapCatApi.IsOnline && loginCount == 2,
                    "ProbeNow 遇 Unauthorized 必须自动清空旧凭据重登 cred-v2 并维持在线，实际 loginCount=" + loginCount + ", state=" + NapCatApi.State);

                // 3. 再次切换为 cred-v3，调用 RefreshQr 必须自动重登成功而不是返回 Unauthorized
                activeCred = "cred-v3";
                string err = NapCatApi.RefreshQr();
                Assert(err == null && loginCount == 3,
                    "RefreshQr 遇 Unauthorized 必须自动重登成功，实际 err=" + (err ?? "<null>") + ", loginCount=" + loginCount);
            }
            finally
            {
                NapCatApi.ResetStateForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminNapCatInvalidateForRestart()
        {
            string dir = Fixture("adm-napcat-inv-restart");
            Reset(dir);
            var sent = new List<string>();
            try
            {
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                G.CfgSet("NativeOnlineNotify", "1");
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] p, string c) { sent.Add(t); };

                // 模拟此前在线（ST_ONLINE, everAvailable=true），随后管理器主动停掉 NapCat
                NapCatApi.SetStateForTest(2 /* ST_ONLINE */, true);
                Assert(NapCatApi.IsOnline && NapCatApi.OnlineAny(), "前置条件应为在线");

                NapCatApi.InvalidateForRestart();
                Assert(!NapCatApi.IsOnline && !NapCatApi.Available && NapCatApi.EverAvailable && !NapCatApi.OnlineAny(),
                    "InvalidateForRestart 后必须立即退出 ST_ONLINE 并保留 everAvailable，避免残留僵尸在线态");

                G.QrOutageSince = DateTime.Now.AddMinutes(-2);
                using (var form = new MainForm(true))
                {
                    form.TickNapCatSession();
                }
                Assert(sent.Count == 0, "主动重启清空在线态后绝不得误发【上线通知】，实际：" + sent.Count);

                // 验证 IsQqConfirmedOnline 在 WebUI 明确离线时不会被 OneBotOnline 抢占假阳覆盖
                NapCatApi.SetStateForTest(0 /* ST_OFFLINE */, true);
                typeof(DdbotAdminApi).GetField("available", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
                typeof(DdbotAdminApi).GetField("oneBotOnline", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, (bool?)true);
                Assert(!MainForm.IsQqConfirmedOnline(), "WebUI 明确离线时 IsQqConfirmedOnline 不得被 OfflineWS 抢占导致的 OneBotOnline=true 误判在线");
            }
            finally
            {
                Net.NotifyCaptureForTest = null;
                NapCatApi.ResetStateForTest();
                DdbotAdminApi.ResetForTest();
                G.QrOutageSince = null;
            }
        }

        private static void AdminQrLivePreserveAndPngFallback()
        {
            string dir = Fixture("adm-qr-live-png");
            Reset(dir);
            string napDir = Path.Combine(dir, "NapCat");
            string cfgDir = Path.Combine(napDir, "config");
            string cacheDir = Path.Combine(napDir, "cache");
            Directory.CreateDirectory(cfgDir);
            Directory.CreateDirectory(cacheDir);

            // 放一张真实 PNG 到 cache\qrcode.png（满足 >=100 字节且带 PNG 魔数）
            byte[] validPng = new byte[128];
            byte[] hdr = MakeTestPng(0x55);
            Array.Copy(hdr, validPng, Math.Min(hdr.Length, validPng.Length));
            string localQr = Path.Combine(cacheDir, "qrcode.png");
            File.WriteAllBytes(localQr, validPng);

            int port = FreePort();
            File.WriteAllText(Path.Combine(cfgDir, "webui.json"),
                "{\"port\":" + port + ",\"token\":\"tok80\"}", new UTF8Encoding(false));
            G.CfgSet("NapCatDir", napDir);
            G.CfgSet("QrPngPath", "");

            int refreshHits = 0;
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string path = ctx.Request.Url.AbsolutePath;
                    string resp = "{}";
                    string ctype = "application/json; charset=utf-8";
                    if (path == "/api/auth/login")
                        resp = "{\"code\":0,\"data\":{\"Credential\":\"c80\"},\"message\":\"success\"}";
                    else if (path == "/api/QQLogin/CheckLoginStatus")
                        resp = "{\"code\":0,\"data\":{\"isLogin\":false,\"coreReady\":false,\"qrcodeurl\":\"http://127.0.0.1:" + port + "/html-scan-page\"},\"message\":\"success\"}";
                    else if (path == "/html-scan-page")
                    {
                        ctype = "text/html; charset=utf-8";
                        resp = "<html><body>" + new string('x', 200) + "</body></html>";
                    }
                    else if (path == "/api/QQLogin/RefreshQRcode")
                    {
                        Interlocked.Increment(ref refreshHits);
                        resp = "{\"code\":0,\"data\":{\"qrcodeurl\":\"http://127.0.0.1:" + port + "/html-scan-page\"},\"message\":\"success\"}";
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = ctype;
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                NapCatApi.ResetStateForTest();
                string outPng = Path.Combine(dir, "fetched.png");
                string err = NapCatApi.FetchQrToFile(outPng);
                Assert(err == null && File.Exists(outPng), "qrcodeurl 返回 HTML 时 FetchQrToFile 必须回退真实 cache\\qrcode.png，实际 err=" + (err ?? "<null>"));
                byte[] got = File.ReadAllBytes(outPng);
                Assert(got.Length >= 100 && got[0] == 0x89 && got[1] == 0x50 && got[2] == 0x4E && got[3] == 0x47,
                    "落盘文件必须是合法 PNG 而非 HTML");

                // 活码期内（cache\qrcode.png 刚生成 <150s）：TickQrOutageRecover 不得调 RefreshQRcode 顶掉活码
                NapCatApi.SetStateForTest(0 /* ST_OFFLINE */, true);
                G.QrProbeMissingSince = DateTime.Now.AddSeconds(-30);
                G.QrProbeAt = null;
                G.QrProbeFail = 0;
                G.NapCatMuteUntil = null;
                using (var form = new MainForm(true))
                {
                    form.TickQrOutageRecover(true);
                }
                Assert(refreshHits == 0, "活码 150 秒内 TickQrOutageRecover 不得调 RefreshQRcode 顶掉用户正在扫的码，实际 hits=" + refreshHits);
            }
            finally
            {
                NapCatApi.ResetStateForTest();
                G.QrProbeMissingSince = null; G.QrProbeAt = null; G.QrProbeFail = 0;
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminCookieLogTriggerAndScope()
        {
            string dir = Fixture("adm-r81-cookie-scope");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);

            // 1. B站/微博失效日志识别
            Assert(DdbotLog.IsBiliCookieExpiredLog("time=\"2026-12-17T15:32:45+08:00\" level=\"info\" msg=\"已发送B站登录失效预警\" QQ=\"736719642\" module=\"bilibili-concern\""),
                "必须识别 B站登录失效预警日志");
            Assert(DdbotLog.IsBiliCookieExpiredLog("time=\"2026-12-17T15:32:45+08:00\" level=\"error\" msg=\"WebDynamicFeedAll failed\" RespCode=\"-101\" RespMsg=\"账号未登录\" module=\"bilibili-concern\""),
                "必须识别 B站 -101 账号未登录日志");
            Assert(DdbotLog.IsWeiboCookieExpiredLog("time=\"2026-12-17T15:31:14+08:00\" level=\"info\" msg=\"已发送微博 SUB 过期告警私聊\" QQ=\"736719642\" module=\"weibo-concern\""),
                "必须识别 微博 SUB 过期告警私聊日志");
            Assert(DdbotLog.IsWeiboCookieExpiredLog("time=\"2026-12-17T15:31:23+08:00\" level=\"info\" msg=\"已发送微博 Cookie 告警私聊\" IsRecovery=\"false\" QQ=\"736719642\" module=\"weibo-concern\""),
                "必须识别 微博 Cookie 异常私聊日志");
            Assert(!DdbotLog.IsWeiboCookieExpiredLog("time=\"2026-12-17T15:47:02+08:00\" level=\"info\" msg=\"已发送微博 Cookie 告警私聊\" IsRecovery=\"true\" QQ=\"736719642\" module=\"weibo-concern\""),
                "IsRecovery=true 的恢复日志不得误判为失效");

            // 2. 对称巡检范围：即使尚未填写 SESSDATA / SUB，只要开启 qrlogin: true 且未停用，B站与微博均纳入巡检
            File.WriteAllText(Path.Combine(dd, "application.yaml"),
                "bilibili:\n  qrlogin: true\n  SESSDATA: \"\"\n  bili_jct: \"\"\nweibo:\n  qrlogin: true\n  sub: \"\"\n",
                new UTF8Encoding(false));
            Assert(MainForm.ShouldCheckSiteCookie("bilibili", null), "B站开启 qrlogin 且未停用时即使无 Cookie 也应纳入巡检");
            Assert(MainForm.ShouldCheckSiteCookie("weibo", null), "微博开启 qrlogin 且未停用时即使无 SUB 也应纳入巡检");

            // 停用后不再巡检
            BotConfig.SetSectionEnabled("bilibili", false);
            Assert(!MainForm.ShouldCheckSiteCookie("bilibili", true), "停用 B站段后不应再纳入 Cookie 巡检");
        }

        private static void AdminWeiboSubOkAndDismissGuard()
        {
            string dir = Fixture("adm-r81-weibo-guard");
            Reset(dir);
            string dd = Path.Combine(dir, "DDBOT");
            string logDir = Path.Combine(dd, "logs");
            Directory.CreateDirectory(logDir);
            G.CfgSet("DDBotDir", dd);

            string wqr = Path.Combine(dd, "weibo_debug.png");
            File.WriteAllBytes(wqr, MakeTestPng(0x77));
            string todayLog = Path.Combine(logDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            File.WriteAllText(todayLog, "", new UTF8Encoding(false));

            try
            {
                ResetDdbotLogStatics();
                DdbotLog.DismissedWeiboQrid = null;
                DdbotLog.UserRequestedQrAt = null;
                DdbotLog.LastWeiboQrid = null;
                DdbotLog.LastWeiboQrAt = null;
                DdbotLog.Prime();

                // 1. 写入取码日志 + 手动请求窗口，验证初次允许展示
                File.AppendAllText(todayLog,
                    "time=\"" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss+08:00") + "\" level=\"info\" msg=\"QRCode ready, qrid=QR_TEST_81\" module=\"weibo-qr\"\n",
                    new UTF8Encoding(false));
                DdbotLog.Pump();
                DdbotLog.UserRequestedQrAt = DateTime.Now;
                string why;
                Assert(DdbotLog.WeiboQrShouldShow(wqr, out why), "新码初次展示应放行，实际拒绝原因：" + why);

                // 2. 用户主动点 X 关闭（即使仍在 5 分钟手动窗内），绝不再弹出同一张 qrid
                DdbotLog.DismissedWeiboQrid = "QR_TEST_81";
                Assert(!DdbotLog.WeiboQrShouldShow(wqr, out why), "用户主动关闭后即使在手动窗内也不得重弹");

                // 3. 清除关闭标记，模拟 DDBOT 输出 "SUB 已获取" 日志 -> Pump 必须置 LastWeiboScanOkAt 且阻止再弹
                DdbotLog.DismissedWeiboQrid = null;
                File.AppendAllText(todayLog,
                    "time=\"" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss+08:00") + "\" level=\"info\" msg=\"SUB 已获取\" module=\"weibo-qr\"\n",
                    new UTF8Encoding(false));
                DdbotLog.Pump();
                Assert(DdbotLog.LastWeiboScanOkAt != null, "DDBOT 输出 SUB 已获取 时必须置 LastWeiboScanOkAt 以驱动微博码窗自动关闭");
                Assert(!DdbotLog.WeiboQrShouldShow(wqr, out why), "扫码成功后即使在手动窗内也不得再次弹窗或重置倒计时");
            }
            finally
            {
                DdbotLog.DismissedWeiboQrid = null;
                DdbotLog.UserRequestedQrAt = null;
                ResetDdbotLogStatics();
            }
        }

        private static void AdminNoRestartQrSessionLifecycle()
        {
            string dir = Fixture("adm-r81-qr-session");
            Reset(dir);
            int port = FreePort();
            byte[] png = MakeTestPng(0x88);
            int pollCount = 0;
            bool canceled = false;

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    string path = ctx.Request.Url.AbsolutePath;
                    string resp = "{}";
                    if (path == "/api/v1/login/qrcode")
                    {
                        resp = "{\"session\":\"sess-r81\",\"platform\":\"weibo\",\"state\":\"waiting\",\"message\":\"请扫码\",\"image\":\"data:image/png;base64,"
                            + Convert.ToBase64String(png) + "\"}";
                    }
                    else if (path == "/api/v1/login/qrcode/status")
                    {
                        int n = Interlocked.Increment(ref pollCount);
                        string st = n == 1 ? "waiting" : (n == 2 ? "scanned" : "confirmed");
                        resp = "{\"session\":\"sess-r81\",\"platform\":\"weibo\",\"state\":\"" + st + "\",\"message\":\"ok\"}";
                    }
                    else if (path == "/api/v1/login/qrcode/cancel")
                    {
                        canceled = true;
                        resp = "{\"status\":\"ok\"}";
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(resp);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                DdbotAdminApi.BaseUrlOverride = "http://127.0.0.1:" + port;
                DdbotAdminApi.TokenOverride = "tok81";

                byte[] gotPng; string sid, err;
                Assert(DdbotAdminApi.RequestLoginQrCode("weibo", out gotPng, out sid, out err) && sid == "sess-r81" && gotPng != null,
                    "无重启请求微博二维码应返回有效 PNG 与 session，err=" + err);

                string st, msg;
                Assert(DdbotAdminApi.GetLoginQrStatus(sid, out st, out msg, out err) && st == "waiting", "第 1 次轮询应为 waiting");
                Assert(DdbotAdminApi.GetLoginQrStatus(sid, out st, out msg, out err) && st == "scanned", "第 2 次轮询应为 scanned");
                Assert(DdbotAdminApi.GetLoginQrStatus(sid, out st, out msg, out err) && st == "confirmed", "第 3 次轮询应为 confirmed");
                Assert(DdbotAdminApi.CancelLoginQrSession(sid) && canceled, "用户关闭弹窗应能取消服务端扫码会话");
            }
            finally
            {
                DdbotAdminApi.ResetForTest();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminQuickLoginBatArgStyle()
        {
            string dirNew = Fixture("r82-ql-new");
            string launcherNew = Path.Combine(dirNew, "launcher-win10-user.bat");
            File.WriteAllText(launcherNew,
                "@echo off\r\n\"%NAPCAT_LAUNCHER_PATH%\" \"%QQPath%\" \"%NAPCAT_INJECT_PATH%\" %*\r\nREM Example: -q 123456\r\n",
                new UTF8Encoding(false));
            Assert(!Util.LauncherExpectsBareQqArg(launcherNew), "透传 %* 的新版 launcher 必须使用 -q <QQ>");
            string batNew = Util.EnsureQuickLoginBat(dirNew, launcherNew, "3849080455");
            string txtNew = File.ReadAllText(batNew, Encoding.UTF8);
            Assert(txtNew.Contains("\"" + launcherNew + "\" -q 3849080455"),
                "新版 quickLogin.bat 必须传 -q <QQ>，实际：\n" + txtNew);

            string dirOld = Fixture("r82-ql-old");
            string launcherOld = Path.Combine(dirOld, "launcher-win10-user.bat");
            File.WriteAllText(launcherOld,
                "@echo off\r\n\"%NAPCAT_LAUNCHER_PATH%\" \"%QQPath%\" \"%NAPCAT_INJECT_PATH%\" -q %1\r\n",
                new UTF8Encoding(false));
            Assert(Util.LauncherExpectsBareQqArg(launcherOld), "自带 -q %1 的老版 launcher 应传位置参数");
            string batOld = Util.EnsureQuickLoginBat(dirOld, launcherOld, "3849080455");
            string txtOld = File.ReadAllText(batOld, Encoding.UTF8);
            Assert(txtOld.Contains("\"" + launcherOld + "\" 3849080455") && !txtOld.Contains("-q 3849080455"),
                "老版 quickLogin.bat 应兼容位置参数，实际：\n" + txtOld);
        }

        private static void AdminNapCatQuickAndPasswordLoginOnce()
        {
            string dir = Fixture("r82-pwd-login");
            Reset(dir);
            string cfgDir = Path.Combine(dir, "config");
            Directory.CreateDirectory(cfgDir);

            int port = FreePort();
            File.WriteAllText(Path.Combine(cfgDir, "webui.json"),
                "{\"host\":\"127.0.0.1\",\"port\":" + port + ",\"token\":\"tok-r82\"}", new UTF8Encoding(false));
            G.CfgSet("NapCatDir", dir);
            G.CfgSet("NapCatQQ", "3849080455");
            string plainPwd = "SuperSecret_R82_Test!";
            string expectedMd5 = Util.Md5Hex(plainPwd);
            Assert(expectedMd5.Length == 32 && expectedMd5 == expectedMd5.ToLowerInvariant(), "Md5Hex 应返回 32 位小写十六进制");
            G.CfgSet("NapCatPasswordMd5", expectedMd5);

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();

            int quickCalls = 0, pwdCalls = 0, mode = 0;   // 0=quick ok, 1=captcha, 2=newDevice, 3=pwd ok
            string seenMd5 = "";
            var th = new Thread(delegate()
            {
                try
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext ctx = listener.GetContext();
                        string path = ctx.Request.Url.AbsolutePath;
                        string reqBody = "";
                        using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) reqBody = sr.ReadToEnd();
                        string resp = "{\"code\":0,\"data\":null,\"message\":\"success\"}";
                        if (path == "/api/auth/login")
                            resp = "{\"code\":0,\"data\":{\"Credential\":\"cred-r82\"},\"message\":\"success\"}";
                        else if (path == "/api/QQLogin/CheckLoginStatus")
                            resp = "{\"code\":0,\"data\":{\"isLogin\":false,\"isOffline\":true,\"loginError\":\"\"},\"message\":\"success\"}";
                        else if (path == "/api/QQLogin/GetQuickLoginListNew")
                            resp = mode == 0
                                ? "{\"code\":0,\"data\":[\"3849080455\"],\"message\":\"success\"}"
                                : "{\"code\":0,\"data\":[],\"message\":\"success\"}";
                        else if (path == "/api/QQLogin/SetQuickLogin")
                        {
                            quickCalls++;
                            resp = "{\"code\":0,\"data\":null,\"message\":\"success\"}";
                        }
                        else if (path == "/api/QQLogin/PasswordLogin")
                        {
                            pwdCalls++;
                            if (reqBody.Contains(expectedMd5)) seenMd5 = expectedMd5;
                            if (mode == 1)
                                resp = "{\"code\":0,\"data\":{\"needCaptcha\":true,\"proofWaterUrl\":\"https://ti.qq.com/captcha?test=1\"},\"message\":\"success\"}";
                            else if (mode == 2)
                                resp = "{\"code\":0,\"data\":{\"needNewDevice\":true,\"jumpUrl\":\"https://ti.qq.com/device?test=2\"},\"message\":\"success\"}";
                            else
                                resp = "{\"code\":0,\"data\":null,\"message\":\"success\"}";
                        }
                        byte[] buf = Encoding.UTF8.GetBytes(resp);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();

            var sent = new List<string>();
            var oldCap = Net.NotifyCaptureForTest;
            var oldOnline = NapCatApi.OnlineOverride;
            Net.NotifyCaptureForTest = delegate(string t, string b, byte[] img, string cap) { sent.Add(t + "\n" + b); };
            try
            {
                NapCatApi.ResetStateForTest();
                string qerr;
                Assert(NapCatApi.TryQuickLogin("3849080455", out qerr) && quickCalls == 1,
                    "快速登录列表命中时应调用 SetQuickLogin，err=" + qerr);

                // 模拟快速登录不可用 + 密码登录触发验证码
                mode = 1;
                Assert(!NapCatApi.TryQuickLogin("3849080455", out qerr), "快速登录列表为空时不应盲调 SetQuickLogin");
                NapCatApi.PasswordLoginResult capRes = NapCatApi.TryPasswordLogin("3849080455", expectedMd5);
                Assert(capRes.NeedCaptcha && capRes.ProofWaterUrl == "https://ti.qq.com/captcha?test=1" && seenMd5 == expectedMd5,
                    "密码登录应识别 needCaptcha 与 proofWaterUrl 并传输 MD5");

                // 模拟新设备验证
                mode = 2;
                NapCatApi.PasswordLoginResult devRes = NapCatApi.TryPasswordLogin("3849080455", expectedMd5);
                Assert(devRes.NeedNewDevice && devRes.JumpUrl == "https://ti.qq.com/device?test=2",
                    "密码登录应识别 needNewDevice 与 jumpUrl");

                // 模拟密码登录直接成功
                mode = 3;
                NapCatApi.PasswordLoginResult okRes = NapCatApi.TryPasswordLogin("3849080455", expectedMd5);
                Assert(okRes.Ok, "密码登录 code=0 且无验证挑战时应返回 Ok=true");

                // 端到端一次制：验证码触发后仅发 1 封【掉线·需验证】且锁死 QrOutageNotified，且日志/邮件绝不泄露密码或 MD5
                mode = 1;
                pwdCalls = 0;
                sent.Clear();
                G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false;
                NapCatApi.OnlineOverride = delegate() { return false; };
                G.DrainLog();
                using (var form = new MainForm(true))
                {
                    form.TryOneShotAutoLoginCore(null, false, false);
                }
                Assert(pwdCalls == 1, "密码登录遇验证码只能尝试 1 次，实际=" + pwdCalls);
                Assert(sent.Count == 1 && sent[0].Contains("掉线·需验证") && sent[0].Contains("https://ti.qq.com/captcha?test=1"),
                    "触发验证码后应仅发 1 封含验证链接的通知，实际 count=" + sent.Count);
                Assert(G.QrOutageNotified, "触发验证码通知后必须置位 QrOutageNotified 禁止再次重试或发信");
                string allLogs = string.Join("\n", G.DrainLog().ToArray()) + "\n" + sent[0];
                Assert(!allLogs.Contains(plainPwd) && !allLogs.Contains(expectedMd5),
                    "日志与邮件绝不能泄露明文密码或 MD5 摘要");
            }
            finally
            {
                Net.NotifyCaptureForTest = oldCap;
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ResetStateForTest();
                G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false; G.QrOutageSilentLogged = false;
                G.CfgSet("NapCatPasswordMd5", "");
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminOfflineQrOncePerOutageAntiSpam()
        {
            string dir = Fixture("r82-qr-once");
            string qr = Path.Combine(dir, "qq-qrcode.png");
            MakePng(qr, 16, System.Drawing.Color.Red);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            var oldCap = Net.NotifyCaptureForTest;
            var oldShow = NapCatQrLog.ShowOverride;
            FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo wasF = typeof(MainForm).GetField("NapCatWasRunning", BindingFlags.NonPublic | BindingFlags.Static);
            object oldSnap = snapF.GetValue(null);
            object oldWas = wasF.GetValue(null);

            var sent = new List<string>();
            int refreshCalls = 0;
            int port = FreePort();
            string cfgDir = Path.Combine(dir, "config");
            Directory.CreateDirectory(cfgDir);
            File.WriteAllText(Path.Combine(cfgDir, "webui.json"),
                "{\"host\":\"127.0.0.1\",\"port\":" + port + ",\"token\":\"tok-r82-spam\"}", new UTF8Encoding(false));

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var th = new Thread(delegate()
            {
                try
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext ctx = listener.GetContext();
                        if (ctx.Request.Url.AbsolutePath == "/api/QQLogin/RefreshQRcode") refreshCalls++;
                        byte[] buf = Encoding.UTF8.GetBytes("{\"code\":0,\"data\":{\"Credential\":\"c\",\"qrcodeurl\":\"\"},\"message\":\"ok\"}");
                        ctx.Response.StatusCode = 200;
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();

            try
            {
                PrepareNapQrTick(dir, qr, DateTime.Now);
                G.CfgSet("NapCatDir", dir);
                G.CfgSet("NotifyTo", "anti-spam@example.com");
                NapCatApi.ResetStateForTest();
                NapCatApi.OnlineOverride = delegate() { return false; };
                NapCatApi.ScannedOverride = delegate() { return false; };
                NapCatQrLog.ShowOverride = delegate(string p) { return null; };
                Net.NotifyCaptureForTest = delegate(string t, string b, byte[] img, string cap) { sent.Add(t); };

                DateTime baseMt = DateTime.Now.AddSeconds(-10);
                G.LastQrMtime = baseMt.AddSeconds(-5);
                G.QrOutageSince = DateTime.Now.AddMinutes(-40);   // 模拟已超过 30 分钟冷却的整夜掉线
                using (var form = new MainForm(true))
                {
                    // 连续 5 次二维码文件轮换（模拟一夜 38 次每 2 分钟轮换）
                    for (int i = 1; i <= 5; i++)
                    {
                        MakePng(qr, 16, System.Drawing.Color.FromArgb(20 * i, 40, 80));
                        File.SetLastWriteTime(qr, baseMt.AddSeconds(i));
                        TickOnce(form);
                    }
                    Assert(sent.Count == 1, "同一次掉线内连续 5 次二维码轮换（即使超 30m）也只能发 1 封邮件，实际=" + sent.Count);
                    Assert(G.QrOutageNotified, "发完首封后 QrOutageNotified 必须保持 true");

                    // TickQrOutageRecover 在已通知状态下绝不能调用 RefreshQr
                    G.QrProbeMissingSince = DateTime.Now.AddMinutes(-5);
                    G.QrProbeAt = null;
                    File.SetLastWriteTime(qr, DateTime.Now.AddMinutes(-5));
                    form.TickQrOutageRecover(true);
                    Assert(refreshCalls == 0, "已发过单次离线通知后 TickQrOutageRecover 不得调用 RefreshQr，实际=" + refreshCalls);

                    // 真正恢复上线后必须复位单次通知锁与自动登录锁
                    G.NapCatAutoLoginTried = true;
                    NapCatApi.OnlineOverride = delegate() { return true; };
                    form.TickNapCatSession();
                    Assert(!G.QrOutageNotified && !G.NapCatAutoLoginTried,
                        "恢复在线后必须复位 QrOutageNotified 与 NapCatAutoLoginTried");
                }
            }
            finally
            {
                Net.NotifyCaptureForTest = oldCap;
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
                NapCatQrLog.ShowOverride = oldShow;
                NapCatApi.ResetStateForTest();
                snapF.SetValue(null, oldSnap);
                wasF.SetValue(null, oldWas);
                G.LastQrNotifyAt = null; G.QrOutageSince = null; G.NapCatQrRecoverAt = null;
                G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false; G.QrOutageSilentLogged = false;
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static void AdminConsoleDockMatchAndPageUi()
        {
            string dir = Fixture("r83-console-match");
            Reset(dir);
            string ddDir = Path.Combine(dir, "DDBOT");
            string napDir = Path.Combine(dir, "NapCat");
            string ddsDir = Path.Combine(dir, "DD_Screen");
            Directory.CreateDirectory(ddDir);
            Directory.CreateDirectory(napDir);
            Directory.CreateDirectory(ddsDir);
            string ddExe = Path.Combine(ddDir, "DDBOT-WSa.exe");
            string napBat = Path.Combine(napDir, "quickLogin.bat");
            string ddsExe = Path.Combine(ddsDir, "DD_Screen.exe");
            File.WriteAllText(ddExe, "");
            File.WriteAllText(napBat, "@echo off\r\n");
            File.WriteAllText(ddsExe, "");

            Assert(ConsoleDockManager.AutoDockEnabled, "AutoDockConsoles 默认必须开启");
            Assert(ConsoleDockManager.IsSupportedConsoleClass("ConsoleWindowClass"), "应支持经典 ConsoleWindowClass");
            Assert(!ConsoleDockManager.IsSupportedConsoleClass("CASCADIA_HOSTING_WINDOW_CLASS"), "必须显式拒绝 Windows Terminal UWP 宿主");

            Assert(ConsoleDockManager.MatchesComponentWindow("ddbot", "ConsoleWindowClass", "DDBOT", ddExe, "\"" + ddExe + "\"", ddDir),
                "本目录 DDBOT 控制台窗口必须命中");
            Assert(ConsoleDockManager.MatchesComponentWindow("napcat", "ConsoleWindowClass", "NapCat V4.18", @"C:\Windows\System32\cmd.exe", "cmd.exe /c \"" + napBat + "\"", napDir),
                "本目录 NapCat quickLogin 控制台窗口必须命中");
            Assert(ConsoleDockManager.MatchesComponentWindow("ddscr", "ConsoleWindowClass", "DD_Screen", ddsExe, "\"" + ddsExe + "\"", ddsDir),
                "本目录 DD_Screen 控制台窗口必须命中");
            Assert(!ConsoleDockManager.MatchesComponentWindow("ddbot", "ConsoleWindowClass", "管理员: 命令提示符", @"C:\Windows\System32\cmd.exe", "cmd.exe", ddDir),
                "普通无关 CMD 窗口绝不能被误接入");
            Assert(!ConsoleDockManager.MatchesComponentWindow("ddbot", "CASCADIA_HOSTING_WINDOW_CLASS", "DDBOT", ddExe, "\"" + ddExe + "\"", ddDir),
                "Windows Terminal 窗口绝不能被接入");

            using (var form = new MainForm(true))
            {
                form.Show();
                form.OpenConsoleHostPage();
                Application.DoEvents();
                Assert(form.ConsoleHostVisible, "应能切到组件终端页");
                ConsoleHostPage page = form.ConsoleHostPageInstance;
                Assert(page != null && page.ActiveSlotKey == "ddbot", "默认应选中 DDBOT 标签");
                page.SelectSlot("napcat");
                Assert(page.ActiveSlotKey == "napcat", "应能切换到 NapCat 标签");
                page.SelectSlot("ddscr");
                Assert(page.ActiveSlotKey == "ddscr", "应能切换到 DD_Screen 标签");
                form.Hide();
            }
        }

        private static void AdminConsoleDockRealAttachAndReleaseOnClose()
        {
            string dir = Fixture("r83-real-dock-release");
            Reset(dir);
            ConsoleDockManager.DetachAll("测试前清理");

            // 创建一个真实独立的顶级 Win32 窗体，模拟外部组件的独立窗口
            using (var fakeConsole = new Form())
            {
                fakeConsole.Text = "MockComponentConsole";
                fakeConsole.StartPosition = FormStartPosition.Manual;
                fakeConsole.Location = new Point(120, 120);
                fakeConsole.Size = new Size(420, 260);
                fakeConsole.Show();
                Application.DoEvents();
                IntPtr childHwnd = fakeConsole.Handle;
                Assert(childHwnd != IntPtr.Zero && ConsoleDockManager.IsWindow(childHwnd), "模拟组件窗口句柄必须有效");
                Assert(ConsoleDockManager.GetParent(childHwnd) == IntPtr.Zero, "接入前应为顶级窗口");

                try
                {
                    using (var form = new MainForm(true))
                    {
                        form.Show();
                        form.OpenConsoleHostPage();
                        Application.DoEvents();

                        Control host = form.ConsoleHostPageInstance.GetHostPanelForTest("ddbot");
                        Assert(host != null, "DDBOT 宿主容器必须存在");
                        bool attached = ConsoleDockManager.Attach("ddbot", childHwnd, System.Diagnostics.Process.GetCurrentProcess().Id, "MockComponentConsole", host);
                        Assert(attached, "真实 Win32 窗口 SetParent 接入必须成功");
                        Assert(ConsoleDockManager.IsSlotDocked("ddbot") && ConsoleDockManager.DockedCount == 1, "接入后槽位状态应为已接入");
                        Assert(ConsoleDockManager.GetParent(childHwnd) == host.Handle, "接入后父句柄必须等于宿主 Panel 句柄");

                        // 模拟关闭/销毁管理器（using 结束触发 Dispose → DetachAll）
                    }
                    Application.DoEvents();

                    // 关键断言：管理器关闭后，原外部窗口必须完好存活且已恢复为独立顶级窗口（绝不被级联销毁）
                    Assert(ConsoleDockManager.DockedCount == 0 && !ConsoleDockManager.IsSlotDocked("ddbot"),
                        "管理器关闭后已接入计数必须归零");
                    Assert(!fakeConsole.IsDisposed && ConsoleDockManager.IsWindow(childHwnd),
                        "管理器关闭后被托管组件窗口必须依然存活，绝不能随父窗一起销毁");
                    Assert(ConsoleDockManager.GetParent(childHwnd) == IntPtr.Zero,
                        "管理器关闭后被托管组件窗口必须解除父子关系还原为独立顶级窗口");
                }
                finally
                {
                    ConsoleDockManager.DetachAll("测试清理");
                    ConsoleDockManager.ClearManualReleased();
                }
            }
        }

        private static void AdminConsoleHostHiddenSizeAndMinLayout()
        {
            string dir = Fixture("r84-console-layout");
            Reset(dir);
            using (var form = new MainForm(true))
            {
                form.Show();
                Application.DoEvents();
                Assert(!form.ConsoleHostVisible, "启动默认停留在主页，组件终端页应处于隐藏状态");

                ConsoleHostPage page = form.ConsoleHostPageInstance;
                Assert(page != null, "ConsoleHostPage 必须已构造");

                // 关键防缩微断言：隐藏态下 3 个槽位宿主也必须全部完成大尺寸布局，绝不能是 200x100
                foreach (string k in ConsoleDockManager.SlotKeys)
                {
                    Control host = page.GetHostPanelForTest(k);
                    Assert(host != null, "槽位宿主缺失：" + k);
                    Assert(host.ClientSize.Width >= 680 && host.ClientSize.Height >= 440,
                        "隐藏态下槽位 " + k + " 尺寸不能缩微，实际=" + host.ClientSize.Width + "x" + host.ClientSize.Height);
                }

                form.OpenConsoleHostPage();
                foreach (Size sz in new[] { new Size(940, 680), new Size(1140, 750) })
                {
                    form.ClientSize = sz;
                    form.PerformLayout();
                    Application.DoEvents();

                    Control hdr = UiTree(page).Single(c => c.Name == "TerminalHeaderBar");
                    Control info = UiTree(page).Single(c => c.Name == "TerminalInfoBar");
                    var hdrCtrls = hdr.Controls.Cast<Control>().OrderBy(c => c.Left).ToList();
                    for (int i = 0; i < hdrCtrls.Count; i++)
                    {
                        Assert(hdr.ClientRectangle.Contains(hdrCtrls[i].Bounds),
                            "headerBar 控件越界 @" + sz + "：" + hdrCtrls[i].Name);
                        for (int j = i + 1; j < hdrCtrls.Count; j++)
                            Assert(!hdrCtrls[i].Bounds.IntersectsWith(hdrCtrls[j].Bounds),
                                "headerBar 控件重叠 @" + sz + "：" + hdrCtrls[i].Name + " vs " + hdrCtrls[j].Name);
                    }

                    var infoBtns = info.Controls.Cast<Control>().Where(c => c is Button).OrderBy(c => c.Left).ToList();
                    Control infoLbl = info.Controls.Cast<Control>().Single(c => c.Name == "TerminalActiveInfo");
                    Assert(infoLbl.Right + 8 <= infoBtns[0].Left,
                        "infoBar 状态文本与按钮间距不足 @" + sz);
                    foreach (Control b in infoBtns)
                        Assert(info.ClientRectangle.Contains(b.Bounds), "infoBar 按钮越界 @" + sz + "：" + b.Name);
                }
                form.Hide();
            }
        }

        private static void AdminManualRestartMuteUnblocksAutoLogin()
        {
            string dir = Fixture("r85-mute-autologin");
            Reset(dir);
            int port = CtrlFreePort();
            string ncDir = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(Path.Combine(ncDir, "config"));
            File.WriteAllText(Path.Combine(ncDir, "config", "webui.json"),
                "{\"host\":\"127.0.0.1\",\"port\":" + port + ",\"token\":\"t-r85\"}", Encoding.UTF8);

            G.CfgSet("NapCatDir", ncDir);
            G.CfgSet("NapCatQQ", "3849080455");
            G.CfgSet("NapCatPasswordMd5", "0123456789abcdef0123456789abcdef");
            G.CfgSet("QrAutoRecover", "1");

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();

            int pwdCalls = 0;
            int quickCalls = 0;
            bool loggedIn = false;
            var th = new Thread(delegate()
            {
                try
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext ctx = listener.GetContext();
                        string path = ctx.Request.Url.AbsolutePath;
                        string resp = "{\"code\":0,\"data\":null,\"message\":\"success\"}";
                        if (path == "/api/auth/login")
                            resp = "{\"code\":0,\"data\":{\"Credential\":\"cred-r85\"},\"message\":\"success\"}";
                        else if (path == "/api/QQLogin/CheckLoginStatus")
                            resp = loggedIn
                                ? "{\"code\":0,\"data\":{\"isLogin\":true,\"isOffline\":false,\"loginError\":\"\"},\"message\":\"success\"}"
                                : "{\"code\":0,\"data\":{\"isLogin\":false,\"isOffline\":true,\"loginError\":\"\"},\"message\":\"success\"}";
                        else if (path == "/api/QQLogin/GetQuickLoginListNew")
                        {
                            quickCalls++;
                            resp = "{\"code\":0,\"data\":[],\"message\":\"success\"}";
                        }
                        else if (path == "/api/QQLogin/PasswordLogin")
                        {
                            pwdCalls++;
                            loggedIn = true;
                            resp = "{\"code\":0,\"data\":null,\"message\":\"success\"}";
                        }
                        byte[] buf = Encoding.UTF8.GetBytes(resp);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();

            var sent = new List<string>();
            var oldCap = Net.NotifyCaptureForTest;
            var oldOnline = NapCatApi.OnlineOverride;
            Net.NotifyCaptureForTest = delegate(string t, string b, byte[] img, string cap) { sent.Add(t + "\n" + b); };
            NapCatApi.OnlineOverride = delegate() { return loggedIn; };
            try
            {
                // Subcase A: 240s 人工重启静默期内，TickQrOutageRecover 仍应立即触发密码自动登录并上线
                NapCatApi.ResetStateForTest();
                NapCatApi.ProbeNow();
                G.NapCatMuteUntil = DateTime.Now.AddSeconds(240);
                G.QrOutageNotified = false;
                G.NapCatAutoLoginTried = false;
                G.NapCatAutoLoginBusy = false;
                G.QrOutageSilentLogged = false;
                G.QrProbeAt = null;
                G.QrProbeFail = 0;
                G.QrProbeMissingSince = DateTime.Now.AddSeconds(-15);

                using (var form = new MainForm(true))
                {
                    form.TickQrOutageRecover(true);
                    DateTime deadline = DateTime.Now.AddSeconds(6);
                    while (DateTime.Now < deadline && (!loggedIn || G.NapCatAutoLoginBusy))
                        Thread.Sleep(50);

                    Assert(pwdCalls == 1, "人工重启静默期内应立即触发 1 次密码自动登录，实际 pwdCalls=" + pwdCalls);
                    Assert(loggedIn, "密码自动登录后应立即确认上线");
                    Assert(sent.Count == 0, "静默期内自动登录成功不应误发掉线邮件，实际 sent=" + sent.Count);

                    // Subcase B: 未配置密码且处于人工重启静默期时，只尝试快速登录，不抢发掉线二维码邮件且不锁死 QrOutageNotified
                    loggedIn = false;
                    quickCalls = 0;
                    sent.Clear();
                    G.CfgSet("NapCatPasswordMd5", "");
                    G.NapCatMuteUntil = DateTime.Now.AddSeconds(240);
                    G.QrOutageNotified = false;
                    G.NapCatAutoLoginTried = false;
                    G.NapCatAutoLoginBusy = false;
                    NapCatApi.ResetStateForTest();
                    NapCatApi.ProbeNow();

                    form.TryOneShotAutoLoginCore(null, false, false, true);
                    Assert(quickCalls >= 1, "未配密码时静默期内仍应先试一次快速登录");
                    Assert(sent.Count == 0, "未配密码且处于人工重启静默期时不应抢发掉线二维码邮件");
                    Assert(!G.QrOutageNotified, "静默期内抑制发信后不应提前置位 QrOutageNotified，确保静默期满后可正常兜底通知一次");
                }
            }
            finally
            {
                G.NapCatMuteUntil = null;
                Net.NotifyCaptureForTest = oldCap;
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ResetStateForTest();
                try { listener.Stop(); } catch { }
            }
        }

        private static void AdminCtrlDetachAndExitApiLoop()
        {
            string dir = Fixture("r85-ctrl-detach-exit");
            Reset(dir);
            int port = CtrlFreePort();
            string tok = "r85-ctrl-detach-exit-token";
            G.CfgSet("CtrlEnabled", "1");
            G.CfgSet("CtrlPort", port.ToString());
            G.CfgSet("CtrlToken", tok);

            Form oldUi = G.UiForm;
            Action oldExit = MainForm.ExitOverrideForTest;
            try
            {
                Assert(Net.CtrlStart(), "真实控制面必须能成功启动");
                using (var form = new MainForm(true))
                using (var fakeConsole = new Form())
                {
                    G.UiForm = form;
                    fakeConsole.Text = "DDManager-R85-DetachTest";
                    fakeConsole.FormBorderStyle = FormBorderStyle.Sizable;
                    fakeConsole.StartPosition = FormStartPosition.Manual;
                    fakeConsole.Location = new Point(-32000, -32000);
                    fakeConsole.Size = new Size(320, 220);
                    fakeConsole.Show();
                    IntPtr childHwnd = fakeConsole.Handle;

                    ConsoleDockManager.DetachAll("测试前清理");
                    ConsoleDockManager.ClearManualReleased();
                    var slotPanel = new Panel { Size = new Size(300, 200) };
                    form.Controls.Add(slotPanel);

                    Assert(ConsoleDockManager.Attach("ddbot", childHwnd, 48501, "DDManager-R85-DetachTest", slotPanel),
                        "测试前置接入虚拟窗口必须成功");
                    Assert(ConsoleDockManager.DockedCount == 1, "接入后 DockedCount 必须为 1");

                    Func<string, string, string, string> callCtrl = delegate(string path, string method, string t)
                    {
                        var task = System.Threading.Tasks.Task.Run(delegate { return RealCtrlHttp(port, path, method, t); });
                        while (!task.IsCompleted) { Application.DoEvents(); Thread.Sleep(10); }
                        return task.GetAwaiter().GetResult();
                    };

                    string st = callCtrl("/api/status", "GET", tok);
                    Assert(st.StartsWith("200|") && st.Contains("\"dockedConsoles\":1"),
                        "/api/status 必须包含 dockedConsoles:1，实际：" + st);

                    Assert(callCtrl("/api/consoles/detach", "POST", null).StartsWith("403|"), "无 token 调 detach 必须 403");
                    Assert(callCtrl("/api/consoles/detach", "GET", tok).StartsWith("405|"), "GET detach 必须 405");
                    Assert(callCtrl("/api/exit", "POST", null).StartsWith("403|"), "无 token 调 exit 必须 403");
                    Assert(callCtrl("/api/exit", "GET", tok).StartsWith("405|"), "GET exit 必须 405");

                    string det = callCtrl("/api/consoles/detach", "POST", tok);
                    Assert(det.StartsWith("200|") && det.Contains("\"releasedCount\":1") && det.Contains("\"detached\":true"),
                        "POST /api/consoles/detach 应返回 releasedCount=1，实际：" + det);
                    Assert(ConsoleDockManager.DockedCount == 0 && !ConsoleDockManager.IsSlotDocked("ddbot"),
                        "detach 后 DockedCount 必须归零");
                    Assert(!fakeConsole.IsDisposed && ConsoleDockManager.IsWindow(childHwnd) && ConsoleDockManager.GetParent(childHwnd) == IntPtr.Zero,
                        "detach 后子窗口必须完整存活并恢复为独立顶级窗口");

                    Assert(ConsoleDockManager.Attach("ddbot", childHwnd, 48501, "DDManager-R85-DetachTest", slotPanel),
                        "测试重新接入虚拟窗口必须成功");
                    int exitCalled = 0;
                    MainForm.ExitOverrideForTest = delegate() { Interlocked.Increment(ref exitCalled); };
                    string exRes = callCtrl("/api/exit", "POST", tok);
                    Assert(exRes.StartsWith("200|") && exRes.Contains("\"accepted\":true"),
                        "POST /api/exit 应返回 accepted:true，实际：" + exRes);
                    Assert(exitCalled == 1, "ExitOverrideForTest 应被调用 1 次");
                    Assert(ConsoleDockManager.DockedCount == 0 && !fakeConsole.IsDisposed && ConsoleDockManager.IsWindow(childHwnd) && ConsoleDockManager.GetParent(childHwnd) == IntPtr.Zero,
                        "/api/exit 退出前必须先零损释放已接入窗口");

                    Assert(Util.IsValidWin64Exe(Assembly.GetExecutingAssembly().Location),
                        "R85 必须以 /platform:x64 编译出 0x8664 PE，以兼容历史版本 SelfUpdate 校验");
                    string fakeHtml = Path.Combine(dir, "bad.exe");
                    File.WriteAllText(fakeHtml, "<html>error</html>", Encoding.UTF8);
                    Assert(!Util.IsValidPeExe(fakeHtml), "IsValidPeExe 必须拦截非 PE 的错误页");
                }
            }
            finally
            {
                MainForm.ExitOverrideForTest = oldExit;
                G.UiForm = oldUi;
                ConsoleDockManager.DetachAll("测试清理");
                ConsoleDockManager.ClearManualReleased();
                Net.CtrlStop();
            }
        }

        private static void AdminConsoleResizeDedupAndNoWindowGuide()
        {
            string dir = Fixture("r86-console-resize-dedup");
            Reset(dir);
            using (var fakeConsole = new Form())
            using (var form = new MainForm(true))
            {
                fakeConsole.Text = "DDManager-R86-ResizeTest";
                fakeConsole.StartPosition = FormStartPosition.Manual;
                fakeConsole.Location = new Point(-32000, -32000);
                fakeConsole.Size = new Size(400, 260);
                fakeConsole.Show();
                IntPtr childHwnd = fakeConsole.Handle;
                form.Show();
                form.OpenConsoleHostPage();
                Application.DoEvents();
                try
                {
                    ConsoleDockManager.DetachAll("测试前清理");
                    ConsoleDockManager.ClearManualReleased();
                    Control host = form.ConsoleHostPageInstance.GetHostPanelForTest("napcat");
                    Assert(host != null, "NapCat 宿主容器必须存在");
                    Assert(ConsoleDockManager.Attach("napcat", childHwnd, 48601, "NapCat", host),
                        "Attach 必须成功");
                    var slot = ConsoleDockManager.GetDocked("napcat");
                    Assert(slot != null && slot.LastHostW == host.ClientSize.Width && slot.LastHostH == host.ClientSize.Height,
                        "Attach 后应记录 LastHostW/LastHostH 尺寸去重基线");

                    // 相同尺寸再次调用 ResizeSlot 不应异常且保持基线不变
                    ConsoleDockManager.ResizeSlot("napcat", host);
                    Assert(slot.LastHostW == host.ClientSize.Width && slot.LastHostH == host.ClientSize.Height,
                        "同尺寸重复 ResizeSlot 应被去重跳过并保持基线一致");

                    // 缩放主窗体后 ResizeSlot 应更新到新尺寸
                    form.ClientSize = new Size(1080, 740);
                    form.PerformLayout();
                    Application.DoEvents();
                    Assert(slot.LastHostW == host.ClientSize.Width && slot.LastHostH == host.ClientSize.Height,
                        "主窗缩放后 LastHostW/LastHostH 必须同步更新");
                }
                finally
                {
                    ConsoleDockManager.DetachAll("测试清理");
                    ConsoleDockManager.ClearManualReleased();
                }
            }
        }

        private static void AdminMailCommandParsingAndSecurity()
        {
            int port;
            Assert(MailCommand.DeriveImapHost("smtp.163.com", "", out port) == "imap.163.com" && port == 993,
                "smtp.163.com 应自动推导为 imap.163.com:993");
            Assert(MailCommand.DeriveImapHost("smtp.qq.com", "imap.custom.net:1993", out port) == "imap.custom.net" && port == 1993,
                "显式 ImapHost:port 应优先于 SmtpHost");

            Assert(MailCommand.IsAllowedSender("=?utf-8?B?5bCP5pif5pif?= <736719642@qq.com>", "736719642@qq.com"),
                "编码显示名 + 匹配邮箱应通过白名单");
            Assert(!MailCommand.IsAllowedSender("xinkywest@qq.com", "736719642@qq.com", ""),
                "未配置别名白名单时，QQ 英文别名应被拦截");
            Assert(MailCommand.IsAllowedSender("=?utf-8?B?eGlua3l3ZXN0?= <xinkywest@qq.com>", "736719642@qq.com", "xinkywest@qq.com"),
                "配置 MailCmdAllowFrom 别名后，QQ 英文别名应放行");
            Assert(!MailCommand.IsAllowedSender("attacker@evil.com", "736719642@qq.com", "xinkywest@qq.com"),
                "非 NotifyTo 且非别名的陌生发件人必须被白名单拦截");

            string encSub = "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("Re: 【凭证失效】DDBOT 微博登录态已失效")) + "?=";
            string decSub = MailCommand.DecodeMimeHeader(encSub);
            Assert(decSub.Contains("微博登录态已失效"), "RFC 2047 UTF-8 Base64 主题必须正确解码，实际：" + decSub);

            string rawMail =
                "From: 736719642@qq.com\r\n" +
                "Subject: " + encSub + "\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n" +
                "Content-Transfer-Encoding: base64\r\n\r\n" +
                Convert.ToBase64String(Encoding.UTF8.GetBytes("重发\r\n\r\n------------------ 原始邮件 ------------------\r\n发件人: westxinky@163.com\r\n请勿匹配原文里的 B站 字样"));
            string reply = MailCommand.ExtractReplyBodyText(rawMail);
            Assert(reply == "重发", "ExtractReplyBodyText 应剥离引用原邮件只留用户回复，实际：" + reply);
            Assert(MailCommand.MatchesKeyword(reply, "重发,再来一次"), "默认关键词「重发」应命中");
            Assert(!MailCommand.MatchesKeyword("收到谢谢", "重发"), "无关回复不应误触发");

            var wbTargets = MailCommand.ResolveTargetPlatforms(decSub, reply);
            Assert(wbTargets.Count == 1 && wbTargets[0] == "weibo", "回复微博失效邮件应解析目标为 weibo");

            var qqTargets = MailCommand.ResolveTargetPlatforms("Re: 【掉线·需扫码】DDBOT 掉线通知", "重发");
            Assert(qqTargets.Count == 1 && qqTargets[0] == "qq", "回复掉线需扫码邮件应解析目标为 qq");

            var explicitBili = MailCommand.ResolveTargetPlatforms("新邮件", "重发 B站");
            Assert(explicitBili.Count == 1 && explicitBili[0] == "bilibili", "显式指定 B站 应解析目标为 bilibili");

            var autoTargets = MailCommand.ResolveTargetPlatforms("新邮件", "重发");
            Assert(autoTargets.Count == 1 && autoTargets[0] == "auto", "未指明平台且非回复告警主题时应回落 auto");
        }

        private static void AdminMailCommandEndToEndImapResend()
        {
            string dir = Fixture("r87-mailcmd-e2e");
            Reset(dir);
            MailCommand.ResetForTest();

            int imapPort = CtrlFreePort();
            int adminPort = CtrlFreePort();
            string ddDir = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(ddDir);
            File.WriteAllText(Path.Combine(ddDir, "application.yaml"),
                "admin:\n  enable: true\n  addr: \"127.0.0.1:" + adminPort + "\"\n  token: \"t-r87\"\n", Encoding.UTF8);
            G.CfgSet("DDBotDir", ddDir);
            G.CfgSet("MailCmdEnabled", "1");
            G.CfgSet("MailResendKeyword", "重发");
            G.CfgSet("NotifyTo", "736719642@qq.com");

            // 1. 启动 Mock DDBOT Admin API（提供无重启微博二维码）
            byte[] fakePng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
            string fakePngB64 = Convert.ToBase64String(fakePng);
            var adminListener = new HttpListener();
            adminListener.Prefixes.Add("http://127.0.0.1:" + adminPort + "/");
            adminListener.Start();
            var adminTh = new Thread(delegate()
            {
                try
                {
                    while (adminListener.IsListening)
                    {
                        var ctx = adminListener.GetContext();
                        string p = ctx.Request.Url.AbsolutePath;
                        string resp = "{\"ok\":true}";
                        if (p == "/api/v1/health") resp = "{\"ok\":true,\"uptimeSec\":10,\"version\":\"next-dev\"}";
                        else if (p == "/api/v1/login/qrcode") resp = "{\"ok\":true,\"session\":\"s-r87\",\"image\":\"data:image/png;base64," + fakePngB64 + "\"}";
                        byte[] buf = Encoding.UTF8.GetBytes(resp);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            adminTh.IsBackground = true;
            adminTh.Start();

            // 2. 启动 Mock IMAP 服务器（记录是否发了 RFC 2971 ID，两轮轮询：第 1 轮建立基线 UID=10，第 2 轮塞入 UID=11 陌生人与 UID=12 合法回复「重发」）
            var imapTcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, imapPort);
            imapTcp.Start();
            int phase = 0;
            bool sawIdCmd = false;
            string encWbSub = "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("Re: 【凭证失效】DDBOT 微博登录态已失效")) + "?=";
            string msg11Hdr = "From: spam@other.com\r\nSubject: " + encWbSub + "\r\nDate: Sun, 20 Dec 2026 17:10:00 +0800\r\n\r\n";
            string msg12Hdr = "From: 736719642@qq.com\r\nSubject: " + encWbSub + "\r\nDate: Sun, 20 Dec 2026 17:11:00 +0800\r\n\r\n";
            string msg12Full = "From: 736719642@qq.com\r\nSubject: " + encWbSub + "\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n" +
                Convert.ToBase64String(Encoding.UTF8.GetBytes("重发"));

            var imapTh = new Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        using (var client = imapTcp.AcceptTcpClient())
                        using (var ns = client.GetStream())
                        using (var rd = new StreamReader(ns, Encoding.GetEncoding("iso-8859-1")))
                        using (var wr = new StreamWriter(ns, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
                        {
                            wr.WriteLine("* OK Mock IMAP Ready");
                            string line;
                            while ((line = rd.ReadLine()) != null)
                            {
                                string[] parts = line.Split(new char[] { ' ' }, 3);
                                if (parts.Length < 2) continue;
                                string tag = parts[0];
                                string verb = parts[1].ToUpperInvariant();
                                if (verb == "LOGIN") wr.WriteLine(tag + " OK LOGIN completed");
                                else if (verb == "ID") { sawIdCmd = true; wr.WriteLine("* ID NIL"); wr.WriteLine(tag + " OK ID completed"); }
                                else if (verb == "SELECT")
                                {
                                    wr.WriteLine("* OK [UIDVALIDITY 1001] UIDs valid");
                                    wr.WriteLine("* OK [UIDNEXT " + (phase == 0 ? "11" : "13") + "] Predicted next UID");
                                    wr.WriteLine(tag + " OK [READ-WRITE] SELECT completed");
                                }
                                else if (verb == "UID" && parts.Length >= 3)
                                {
                                    string rest = parts[2];
                                    if (rest.StartsWith("SEARCH", StringComparison.OrdinalIgnoreCase))
                                    {
                                        wr.WriteLine(phase == 0 ? "* SEARCH 10" : "* SEARCH 11 12");
                                        wr.WriteLine(tag + " OK SEARCH completed");
                                    }
                                    else if (rest.StartsWith("FETCH 11 ", StringComparison.OrdinalIgnoreCase))
                                    {
                                        wr.WriteLine("* 2 FETCH (UID 11 BODY[HEADER.FIELDS (FROM SUBJECT DATE)] {" + msg11Hdr.Length + "}");
                                        wr.Write(msg11Hdr);
                                        wr.WriteLine(")");
                                        wr.WriteLine(tag + " OK FETCH completed");
                                    }
                                    else if (rest.StartsWith("FETCH 12 ", StringComparison.OrdinalIgnoreCase))
                                    {
                                        string payload = rest.IndexOf("HEADER.FIELDS", StringComparison.OrdinalIgnoreCase) >= 0 ? msg12Hdr : msg12Full;
                                        wr.WriteLine("* 3 FETCH (UID 12 BODY[] {" + payload.Length + "}");
                                        wr.Write(payload);
                                        wr.WriteLine(")");
                                        wr.WriteLine(tag + " OK FETCH completed");
                                    }
                                    else wr.WriteLine(tag + " OK UID noop");
                                }
                                else if (verb == "LOGOUT")
                                {
                                    wr.WriteLine("* BYE Mock IMAP");
                                    wr.WriteLine(tag + " OK LOGOUT completed");
                                    break;
                                }
                                else wr.WriteLine(tag + " OK");
                            }
                        }
                    }
                }
                catch { }
            });
            imapTh.IsBackground = true;
            imapTh.Start();

            var sentMails = new List<Tuple<string, string, int>>();
            var oldCap = Net.NotifyCaptureForTest;
            Net.NotifyCaptureForTest = delegate(string t, string b, byte[] img, string cap)
            {
                sentMails.Add(Tuple.Create(t, b, img == null ? 0 : img.Length));
            };
            try
            {
                string err;
                // 第 1 轮：建立基线（UID=10），不触发旧邮件
                var r1 = MailCommand.PollOnceCore("127.0.0.1", imapPort, false, "westxinky@163.com", "auth-pass", "736719642@qq.com", "重发", out err);
                Assert(string.IsNullOrEmpty(err) && r1.Count == 0, "首轮应仅建立基线不触发旧邮件，err=" + err);
                Assert(sawIdCmd, "IMAP 必须发送 RFC 2971 ID 指令以兼容网易 163 邮箱");

                // 第 2 轮：UID=11 陌生人被拦截，UID=12 白名单回复「重发」命中微博
                phase = 1;
                var r2 = MailCommand.PollOnceCore("127.0.0.1", imapPort, false, "westxinky@163.com", "auth-pass", "736719642@qq.com", "重发", out err);
                Assert(string.IsNullOrEmpty(err) && r2.Count == 1, "第 2 轮应仅命中 1 条白名单回复指令，实际=" + r2.Count + " err=" + err);
                Assert(r2[0].Uid == 12 && r2[0].Targets.Count == 1 && r2[0].Targets[0] == "weibo",
                    "命中的指令应为 UID=12 且目标 weibo");

                DdbotAdminApi.ResetForTest();
                using (var form = new MainForm(true))
                {
                    form.HandleMailCommand(r2[0]);
                    Assert(sentMails.Count == 1 && sentMails[0].Item1.Contains("重发·微博二维码") && sentMails[0].Item3 == fakePng.Length,
                        "HandleMailCommand 应成功无重启获取微博 PNG 并重发邮件，实际 count=" + sentMails.Count);

                    // 30 秒冷却期内再次重发同一平台应被拦截
                    form.HandleMailCommand(r2[0]);
                    Assert(sentMails.Count == 1, "30 秒防连击冷却期内重复请求不应重复发信");
                }
            }
            finally
            {
                Net.NotifyCaptureForTest = oldCap;
                MailCommand.ResetForTest();
                DdbotAdminApi.ResetForTest();
                try { imapTcp.Stop(); } catch { }
                try { adminListener.Stop(); } catch { }
            }
        }

        private static void AdminConsoleHeadlessLogFallbackView()
        {
            string dir = Fixture("r88-headless-logview");
            Reset(dir);
            string ncDir = Path.Combine(dir, "NapCat");
            string logDir = Path.Combine(ncDir, "logs");
            Directory.CreateDirectory(logDir);
            string oldLog = Path.Combine(logDir, "2026-12-19_10-00-00.log");
            string newLog = Path.Combine(logDir, "2026-12-20_17-30-00.log");
            File.WriteAllText(oldLog, "old line\n", Encoding.UTF8);
            File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddHours(-2));
            File.WriteAllText(newLog, "\x1B[32m[info]\x1B[0m NapCat 后台日志接入测试行\n第二行正常输出\n", Encoding.UTF8);

            G.CfgSet("NapCatDir", ncDir);
            Assert(string.Equals(ConsoleHostPage.FindLatestComponentLogFile("napcat"), newLog, StringComparison.OrdinalIgnoreCase),
                "应选中最新修改的 NapCat 日志文件");
            string tail = ConsoleHostPage.ReadLogTailText(newLog, 4096);
            Assert(tail.Contains("[info] NapCat 后台日志接入测试行") && !tail.Contains("\x1B["),
                "ReadLogTailText 应剥离 ANSI 转义序列并保留中文日志，实际：" + tail);

            using (var form = new MainForm(true))
            {
                form.Show();
                form.OpenConsoleHostPage();
                var page = form.ConsoleHostPageInstance;
                page.ComponentRunningOverrideForTest = delegate(string k) { return k == "napcat"; };
                page.SelectSlot("napcat");
                Application.DoEvents();

                Assert(page.IsLogFallbackActive("napcat"), "无控制台窗口但进程运行且存在日志时，必须激活日志接入模式");
                var logTb = UiTree(page).OfType<TextBox>().Single(c => c.Name == "ConsoleLogFallback_napcat");
                Assert(logTb.Visible && logTb.Text.Contains("NapCat 后台日志接入测试行"),
                    "实时日志文本框必须可见并渲染最新日志内容");
                var infoLbl = UiTree(page).OfType<Label>().Single(c => c.Name == "TerminalActiveInfo");
                Assert(infoLbl.Text.Contains("实时日志视图"), "状态栏必须明确提示已自动切换实时日志视图，实际：" + infoLbl.Text);
                form.Hide();
            }
        }

        private static void AdminRichMediaTransferFailedWatchdog()
        {
            string dir = Fixture("r90-rich-media-watchdog");
            Reset(dir);
            string ddDir = Path.Combine(dir, "DDBOT");
            string logDir = Path.Combine(ddDir, "logs");
            Directory.CreateDirectory(logDir);
            string todayLog = Path.Combine(logDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            File.WriteAllText(todayLog, "time=\"2026-12-26T22:00:00+08:00\" level=\"info\" msg=\"init\"\n", Encoding.UTF8);
            G.CfgSet("DDBotDir", ddDir);

            var oldCap = Net.NotifyCaptureForTest;
            var oldRestart = MainForm.RichMediaRestartOverrideForTest;
            var sent = new List<string>();
            int restarts = 0;
            Net.NotifyCaptureForTest = delegate(string t, string b, byte[] img, string cap) { sent.Add(t + "\n" + b); };
            MainForm.RichMediaRestartOverrideForTest = delegate() { restarts++; };
            try
            {
                ResetDdbotLogStatics();
                DdbotLog.ResetRichMediaFail();
                MainForm.LastRichMediaRecoverAt = null;
                G.NapCatMuteUntil = null;
                DdbotLog.Pump(); // prime offset

                // 1. 同一条推送失败 DDBOT 同秒连打 3 行 rich media transfer failed → 去重后只能计 1 次，绝不能误触发重启
                File.AppendAllText(todayLog,
                    "level=\"warning\" msg=\"SendApi error: retcode=1200 errMsg=rich media transfer failed\"\n" +
                    "level=\"error\" msg=\"群消息发送失败：rich media transfer failed\"\n" +
                    "level=\"error\" msg=\"request rejected: retcode=1200 rich media transfer failed\"\n",
                    Encoding.UTF8);
                DdbotLog.Pump();
                Assert(DdbotLog.RichMediaFailCount == 1, "同秒 3 行失败日志应去重为 1 次，实际=" + DdbotLog.RichMediaFailCount);

                using (var form = new MainForm(true))
                {
                    Assert(!form.TickRichMediaWatchdog() && restarts == 0, "仅 1 次失败不应触发自动重启");

                    // 2. 模拟间隔 >8 秒后第 2、第 3 次独立失败
                    DdbotLog.LastRichMediaFailAt = DateTime.Now.AddSeconds(-15);
                    File.AppendAllText(todayLog, "level=\"error\" msg=\"rich media transfer failed\"\n", Encoding.UTF8);
                    DdbotLog.Pump();
                    Assert(DdbotLog.RichMediaFailCount == 2, "第 2 次独立失败计数应为 2");
                    Assert(!form.TickRichMediaWatchdog() && restarts == 0, "2 次失败仍未达阈值 3");

                    DdbotLog.LastRichMediaFailAt = DateTime.Now.AddSeconds(-15);
                    File.AppendAllText(todayLog, "level=\"error\" msg=\"retcode=1200 NodeIKernelMsgService/sendMsg\"\n", Encoding.UTF8);
                    DdbotLog.Pump();
                    Assert(DdbotLog.RichMediaFailCount == 3, "第 3 次独立失败计数应为 3");

                    Assert(form.TickRichMediaWatchdog(), "达到 3 次独立失败必须触发自动自愈");
                    Assert(restarts == 1, "应调用 1 次 NapCat 重启，实际=" + restarts);
                    Assert(DdbotLog.RichMediaFailCount == 0, "触发自愈后失败计数应清零");
                    Assert(sent.Count == 1 && sent[0].Contains("自动自愈"), "应发送 1 封自动自愈邮件");

                    // 3. 30 分钟冷却期内再次累计 3 次失败也不得重复重启（防风控）
                    DdbotLog.RichMediaFailCount = 3;
                    DdbotLog.LastRichMediaFailAt = DateTime.Now;
                    Assert(!form.TickRichMediaWatchdog() && restarts == 1, "30 分钟冷却期内绝不得重复重启 NapCat");
                }
            }
            finally
            {
                Net.NotifyCaptureForTest = oldCap;
                MainForm.RichMediaRestartOverrideForTest = oldRestart;
                MainForm.LastRichMediaRecoverAt = null;
                DdbotLog.ResetRichMediaFail();
            }
        }
    }
}
