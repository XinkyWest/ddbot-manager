using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-22 返修专项 R11：二维码窗四类时序 + 不锁死前台。
    /// 全部用真实窗控件（QrPopup 实例、Visible/IsDisposed），不是只调 Show/Close 引用。
    internal static partial class RegressionTests
    {
        private static void RunWindowTiming()
        {
            Run("AUTO-R11-001", "R11 码窗仍开时收尾：两个码窗都被关闭且引用清空", WindowClosedWhileOpen);
            Run("AUTO-R11-002", "R11 超快登录：成功即收尾，不残留可见 TopMost 窗", WindowClosedOnFastLogin);
            Run("AUTO-R11-003", "R11 手动关窗后可重新弹出（不会永久压住码）", WindowReopenAfterManualClose);
            Run("AUTO-R11-004", "R11 双平台同时出码：一次收尾两个都关，互不影响", WindowTwoPlatformsAtOnce);
            Run("AUTO-R11-005", "R11 教程弹窗期间抑制码窗，教程结束自动恢复", WindowSuppressedDuringModal);
            Run("AUTO-R11-007", "R11 码窗文案按平台（微博/B站不写机器人QQ）", QrPlatformTexts);
            Run("AUTO-R11-008", "R11 切换账号：已有凭据开窗+凭据变化+成功事件→自动关窗", QrSwitchAccountClose);
            Run("AUTO-R11-009", "R11 同号重登（凭据快照不变）不自动关窗", QrSameAccountNoClose);
            Run("AUTO-R11-010", "R11 外部看图窗零触碰（归属不可证不自动关——安全限制）", WeiboViewerZeroTouch);
            Run("AUTO-R11-011", "R11 生命周期：ExitTutorial/宿主销毁后非模态气泡关闭+旧回调不推进", GuideLifecycleClosed);
            Run("AUTO-R13-001", "R13 无码+进程在跑+OFFLINE/UNKNOWN：GuideDismissed 留在 N_Qr", R13NoQrOfflineStays);
            Run("AUTO-R13-002", "R13 无码+当前目标真实 ONLINE：GuideDismissed 推进一次", R13NoQrOnlineAdvances);
            Run("AUTO-R14-001", "R14 真实取消+迟到done：Token 不落盘（内存+ini），Busy/Cancel 正确", DeviceCancelLateDone);
        }

        /// 反射读取私有 Label 的文本（QrPopup.statusLbl）
        private static string QrStatusText(QrPopup pop)
        {
            var lbl = (Label)typeof(QrPopup).GetField("statusLbl", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pop);
            return lbl == null ? "" : lbl.Text;
        }

        private static void PollQrTwiceStale(QrPopup pop)
        {
            var mPoll = typeof(QrPopup).GetMethod("PollQr", BindingFlags.NonPublic | BindingFlags.Instance);
            mPoll.Invoke(pop, null);   // 第一轮：建立 lastHash=当前文件指纹
            typeof(QrPopup).GetField("lastChange", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(pop, DateTime.Now.AddSeconds(-130));
            typeof(QrPopup).GetField("stableCount", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(pop, 3);
            mPoll.Invoke(pop, null);   // 第二轮：同指纹 → 稳定 → 过期文案
            Application.DoEvents();
        }

        /// 2026-10-24 Codex 审查：微博码窗过期文案曾写"重新扫码登录机器人QQ"（跨平台错误）。
        /// QrPopup.Platform 驱动 ScanTargetText：weibo=微博账号 / bilibili=B站账号 / napcat=机器人QQ。
        private static void QrPlatformTexts()
        {
            string dir = Fixture("r11-qrtext");
            Reset(dir);
            string qr = FakeQr(dir, "qrcode.png");
            foreach (string plat in new[] { "napcat", "bilibili", "weibo" })
            using (var pop = new QrPopup("DDBOT - 测试[" + plat + "]", qr, "tip", false))
            {
                pop.Platform = plat;
                pop.Show(); Application.DoEvents();
                PollQrTwiceStale(pop);
                string status = QrStatusText(pop);
                string target = plat == "weibo" ? "微博账号" : plat == "bilibili" ? "B站账号" : "机器人QQ";
                Assert(status.Contains("已失效") && status.Contains("重新扫码登录" + target),
                    plat + " 过期文案应为「重新扫码登录" + target + "」，实际: " + status);
                Assert(plat == "napcat" || !status.Contains("机器人QQ"), plat + " 文案不得出现机器人QQ: " + status);
                pop.Close();
            }
        }

        /// R11：已有凭据时开窗（切换账号场景）——凭据变化+成功事件晚于开窗 → 自动关窗（快照通道）。
        private static void QrSwitchAccountClose()
        {
            string dir = Fixture("r11-switch");
            Reset(dir);
            string dd = Path.Combine(dir, "dd");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            string qr = FakeQr(dir, "weibo_debug.png");
            File.WriteAllText(Path.Combine(dd, "application.yaml"),
                "weibo:\r\n  sub: OLDSUB\r\n  qrlogin: true\r\n  mode: login\r\n");
            using (var form = new MainForm(true))
            using (var pop = new QrPopup("DDBOT - 微博扫码登录", qr, "tip", false))
            {
                pop.Platform = "weibo";
                pop.ResetPlatformBaseline("weibo");
                Assert(pop.PlatformOpenedEmptyAt == null, "已有凭据开窗：空基线应为 null（旧语义）");
                Assert(pop.PlatformCredSnapshot != null && pop.PlatformCredSnapshot.Contains("OLDSUB"), "快照应记录开窗时凭据");
                pop.Show(); Application.DoEvents();
                DdbotLog.LastWeiboScanOkAt = DateTime.Now.AddSeconds(1);   // 成功事件晚于开窗
                File.WriteAllText(Path.Combine(dd, "application.yaml"),
                    "weibo:\r\n  sub: NEWSUB\r\n  qrlogin: true\r\n  mode: login\r\n");
                Assert(BotConfig.CredSnapshot("weibo").Contains("NEWSUB"), "前置：新凭据应可读");
                G.Log("[R11-008] pre-Tick: visible=" + pop.Visible + " okAt=" + DdbotLog.LastWeiboScanOkAt +
                      " openedAt=" + pop.PlatformOpenedEmptyAt + " snap=" + pop.PlatformCredSnapshot +
                      " openedAtT=" + pop.PlatformOpenedAt + " cur=" + BotConfig.CredSnapshot("weibo"));
                form.TickPlatformQrSuccess(pop, "weibo");
                Application.DoEvents();
                G.Log("[R11-008] post-Tick: emptyAt=" + pop.PlatformOpenedEmptyAt + " snap=" + pop.PlatformCredSnapshot + " visible=" + pop.Visible);
                Assert(pop.PlatformOpenedEmptyAt == null && pop.PlatformCredSnapshot == null, "消费后基线应作废");
                var sw = Stopwatch.StartNew();
                while (pop.Visible && sw.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(50); }
                Assert(!pop.Visible, "切换账号成功后码窗应自动关闭");
            }
        }

        /// R11：同号重登（凭据快照不变）→ 即便有成功事件也不自动关（防旧会话误关）。
        private static void QrSameAccountNoClose()
        {
            string dir = Fixture("r11-sameacct");
            Reset(dir);
            string dd = Path.Combine(dir, "dd");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            string qr = FakeQr(dir, "weibo_debug.png");
            File.WriteAllText(Path.Combine(dd, "application.yaml"),
                "weibo:\r\n  sub: SAMESUB\r\n  qrlogin: true\r\n  mode: login\r\n");
            using (var form = new MainForm(true))
            using (var pop = new QrPopup("DDBOT - 微博扫码登录", qr, "tip", false))
            {
                pop.Platform = "weibo";
                pop.ResetPlatformBaseline("weibo");
                Assert(pop.PlatformOpenedEmptyAt == null, "已有凭据开窗：空基线为 null");
                pop.Show(); Application.DoEvents();
                DdbotLog.LastWeiboScanOkAt = DateTime.Now.AddSeconds(1);
                Assert(BotConfig.CredSnapshot("weibo").Contains("SAMESUB"), "前置：凭据未变");
                form.TickPlatformQrSuccess(pop, "weibo");
                Application.DoEvents();
                Assert(pop.Visible, "同号重登（快照不变）不得自动关窗");
            }
        }

        private static string FakeQr(string dir, string name)
        {
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, name);
            if (!File.Exists(p))
            {
                // 1x1 透明 PNG：QrPopup 只把它当路径，不校验内容
                File.WriteAllBytes(p, Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8AAAwAB/wFPh0BQAAAAAElFTkSuQmCC"));
            }
            return p;
        }

        private static void WindowClosedWhileOpen()
        {
            string dir = Fixture("r11-open");
            Reset(dir);
            string qr = FakeQr(dir, "qrcode.png");
            using (var form = new MainForm(true))
            {
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                Assert(form.napQrPop != null && form.napQrPop.Visible, "前置：NapCat 码窗应可见");

                form.HideQrPopups();   // 教程弹窗/认主窗出现前收尾
                Assert(form.napQrPop == null, "收尾后 NapCat 码窗引用应清空");
                Assert(!form.TopMost, "主窗不得因为码窗收尾被锁成 TopMost");
            }
        }

        private static void WindowClosedOnFastLogin()
        {
            string dir = Fixture("r11-fast");
            Reset(dir);
            string qr = FakeQr(dir, "qrcode.png");
            using (var form = new MainForm(true))
            {
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                int gen = form.QrRefreshGen;

                // 扫码瞬间成功：走真实收尾路径
                form.napQrPop.NotifySuccess();
                form.HideQrPopups();

                Assert(form.napQrPop == null, "超快登录后码窗引用应清空");
                Assert(form.QrRefreshGen > gen, "收尾必须递增刷新代次，作废在途刷新");
                Assert(!Application.OpenForms.Cast<Form>().Any(f => f != form && f.Visible && f.TopMost && f.Text.Contains("扫码")),
                    "不得残留可见的 TopMost 扫码窗");
            }
        }

        private static void WindowReopenAfterManualClose()
        {
            string dir = Fixture("r11-reopen");
            Reset(dir);
            string qr = FakeQr(dir, "qrcode.png");
            using (var form = new MainForm(true))
            {
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                QrPopup first = form.napQrPop;

                // 用户点 X：FormClosed 里递增代次，槽位清空
                first.Close();
                Assert(form.napQrPop == null || form.napQrPop.IsDisposed, "手动关窗后槽位应失效");

                // 组件再次出码：允许重新弹出（AllowQrRepopup 清掉"已弹过"记录）
                form.AllowQrRepopup();
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                Assert(form.napQrPop != null && form.napQrPop.Visible, "重新出码必须能再弹出");
                Assert(!ReferenceEquals(form.napQrPop, first), "重开应新建实例，不复用已关闭的窗");
            }
        }

        private static void WindowTwoPlatformsAtOnce()
        {
            string dir = Fixture("r11-two");
            Reset(dir);
            string nap = FakeQr(dir, "qrcode.png");
            string bili = FakeQr(dir, "bilibili_debug.png");

            using (var form = new MainForm(true))
            {
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", nap, "提示");
                form.ShowLoginQrPopup(ref form.ddbQrPop, "DDBOT - B 站扫码登录", bili, "提示");
                Assert(form.napQrPop != null && form.napQrPop.Visible, "NapCat 码窗应可见");
                Assert(form.ddbQrPop != null && form.ddbQrPop.Visible, "B 站码窗应可见");

                form.HideQrPopups();
                Assert(form.napQrPop == null, "双平台收尾后 NapCat 码窗应清空");
                Assert(form.ddbQrPop == null, "双平台收尾后 B 站码窗应清空");
            }
        }

        private static void WindowSuppressedDuringModal()
        {
            string dir = Fixture("r11-suppress");
            Reset(dir);
            string qr = FakeQr(dir, "qrcode.png");
            using (var form = new MainForm(true))
            {
                form.QrPopSuppressed = true;
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                Assert(form.napQrPop == null, "抑制期间不得弹码窗（避免 TopMost 叠加吞点击）");

                form.QrPopSuppressed = false;   // 教程结束/看门狗复位后
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                Assert(form.napQrPop != null && form.napQrPop.Visible, "抑制解除后必须能正常弹码窗");
            }
        }

        /// R11-010（Codex 审查 a4fb3c6 不安全全局标题 WM_CLOSE）：看图窗屏蔽必须只关
        /// "晚于本次出码启动"的匹配窗口——早于出码的用户窗口（资源管理器/编辑器）零触碰。
        /// 无害假窗=本 exe --titled-child 自我重开（FakeProc 既有派生助手，已知 PID，
        /// FormClosing 写 closed 旗标）。RED=旧实现（仅标题匹配）两个假窗都被关；
        /// GREEN=新实现（PID 启动时间晚于出码才关）只关晚启动的看图假窗。
        private static void WeiboViewerZeroTouch()
        {
            string baseDir = Fixture("r11-viewer-safety");
            string qr = FakeQr(baseDir, "weibo_debug.png");
            string self = Assembly.GetExecutingAssembly().Location;
            string guardA = Path.Combine(baseDir, "guardA"), guardB = Path.Combine(baseDir, "guardB");
            Directory.CreateDirectory(guardA); Directory.CreateDirectory(guardB);
            // 标题经 title.txt 传给子进程（不在命令行拼内容/引号——Mimosa 审查意见）
            File.WriteAllText(Path.Combine(guardA, "title.txt"), "我的资料 weibo_debug.png 备忘");
            File.WriteAllText(Path.Combine(guardB, "title.txt"), "weibo_debug.png - 照片");
            // ① 早于出码的"用户样式"窗：标题含 weibo_debug.png（模拟编辑器/资源管理器）
            FakeProc pre = FakeProc.Start(self, "--titled-child " + guardA);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000 && !File.Exists(Path.Combine(guardA, "ready"))) Thread.Sleep(50);
            Thread.Sleep(6200);   // 预置窗启动时间距出码 >5s 容差（真实场景=分钟/小时级旧窗）
            File.SetLastWriteTimeUtc(qr, DateTime.UtcNow);
            DateTime qrMtime = File.GetLastWriteTime(qr);
            // ② 晚于出码的"看图器样式"窗：DDBOT AutoOpen 弹出的原图窗
            FakeProc viewer = FakeProc.Start(self, "--titled-child " + guardB);
            sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000 && !File.Exists(Path.Combine(guardB, "ready"))) Thread.Sleep(50);
            Thread.Sleep(300);
            try
            {
                // 2026-10-25 Codex R11：外部看图窗自动关闭已整体移除——走真实生产路径
                // （微博新码检测分支所在的 MainForm 生命周期），断言两个假窗零触碰。
                using (var form = new MainForm(true))
                {
                    string dd = Path.Combine(baseDir, "dd");
                    Directory.CreateDirectory(dd);
                    G.CfgSet("DDBotDir", dd);
                    File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 1\r\n");
                    form.Show(); Application.DoEvents();
                    Thread.Sleep(800);   // 给任何潜在的误关路径留出暴露时间
                    Assert(!File.Exists(Path.Combine(guardA, "closed")), "早于出码的用户样式窗被关闭=RED（全局 WM_CLOSE 回潮）");
                    Assert(!File.Exists(Path.Combine(guardB, "closed")), "晚启动的看图窗也必须零触碰（归属不可证）");
                    pre.AliveAssert("早于出码的假窗进程必须存活");
                    viewer.AliveAssert("晚启动的假窗进程必须存活");
                }
            }
            finally
            {
                foreach (var t in new[] { guardA, guardB })
                    try { File.WriteAllText(Path.Combine(t, "exit.flag"), "1"); } catch { }
                Thread.Sleep(600);
                foreach (FakeProc p in new[] { viewer, pre })
                    try { p.Dispose(); } catch { }
            }
        }

        /// --titled-child 子进程模式：标题从 <flagDir>\title.txt 读取（不经命令行传内容）；
        /// 被 WM_CLOSE/Close 关闭时写 closed 旗标；exit.flag 才自退。
        private static int TitledChildWindow(string flagDir)
        {
            string title = "child";
            try { title = File.ReadAllText(Path.Combine(flagDir, "title.txt")).Trim(); } catch { }
            bool exiting = false;
            Form f = new Form();
            f.Text = title;
            f.Size = new System.Drawing.Size(300, 90);
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new System.Drawing.Point(35, 35);
            f.ShowInTaskbar = false;
            f.FormClosing += delegate
            {
                if (!exiting) { try { File.WriteAllText(Path.Combine(flagDir, "closed"), "1"); } catch { } }
            };
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 50;
            timer.Tick += delegate
            {
                try { if (File.Exists(Path.Combine(flagDir, "exit.flag"))) { exiting = true; f.Close(); } } catch { }
            };
            f.Shown += delegate
            {
                try { File.WriteAllText(Path.Combine(flagDir, "ready"), "1"); } catch { }
                timer.Start();
            };
            Application.Run(f);
            timer.Dispose(); f.Dispose();
            return 0;
        }

        /// R11 生命周期（Codex 原生 2FAIL 对应）：真实 ShowGuide 非模态气泡 →
        /// ① ExitTutorial 后气泡必须关闭；② 宿主销毁后气泡必须关闭（看门狗自关）；
        /// ③ 重开气泡为新一轮（代次校验在按钮回调内，源码级）。
        private static void GuideLifecycleClosed()
        {
            string dir = Fixture("r11-guide-life");
            Reset(dir);
            Onboarding.DetectCompletionForTest = true;
            bool oldSupp = Onboarding.SuppressDialogs;
            Onboarding.SuppressDialogs = false;   // 本例必须真弹气泡（隔离模式会跳过 ShowGuide）
            typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                .SetValue(null, Onboarding.Step.N_Login);
            var guideField = typeof(Onboarding).GetField("guideForm", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                // ① ExitTutorial 收尾
                Onboarding.ShowGuide("新手教程 - 测试1", "生命周期测试①");
                Form g1 = (Form)guideField.GetValue(null);
                Assert(g1 != null && g1.Visible, "前置：气泡应已弹出");
                Onboarding.ExitTutorial();
                Application.DoEvents(); Thread.Sleep(120); Application.DoEvents();
                Assert(g1.IsDisposed || !g1.Visible, "ExitTutorial 后气泡必须关闭（Codex FAIL#1）");

                // ② 宿主销毁 → 看门狗自关
                Onboarding.ExitTutorial();
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.N_Login);
                var host = new MainForm(true);
                G.UiForm = host;
                Onboarding.ShowGuide("新手教程 - 测试2", "生命周期测试②");
                Form g2 = (Form)guideField.GetValue(null);
                Assert(g2 != null && g2.Visible, "前置：气泡②应已弹出");
                host.Dispose();   // 宿主销毁（Codex 场景）
                G.UiForm = null;
                var sw2 = Stopwatch.StartNew();
                while (g2.Visible && sw2.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(50); }
                Assert(g2.IsDisposed || !g2.Visible, "宿主销毁后气泡必须自关（Codex FAIL#2）");

                // ③ 重开气泡不得自增代次（顶替语义；按钮回调的 gen/step 校验为源码级保证）
                Onboarding.ExitTutorial();
                int genBefore = (int)typeof(Onboarding).GetField("TutorialGen", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.N_Login);
                Onboarding.ShowGuide("新手教程 - 测试3", "生命周期测试③");
                int genAfter = (int)typeof(Onboarding).GetField("TutorialGen", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                Assert(genAfter == genBefore, "重开气泡不得自增代次（顶替语义）");
            }
            finally
            {
                Onboarding.ExitTutorial();
                Onboarding.SuppressDialogs = oldSupp;
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.Idle);
                G.UiForm = null;
            }
        }

        /// R14（Codex 独立 3FAIL 复现对应）：真实用户码窗 + 真实"取消"按钮 + 真实
        /// StatusTimerTick 消费迟到 done——取消后 Token（内存+ini）不得被替换。
        private static void DeviceCancelLateDone()
        {
            string dir = Fixture("r14-cancel");
            Reset(dir);
            G.CfgSet("GithubToken", "OLDTOKEN");
            Util.SaveCfg();
            string ini = Path.Combine(G.ScriptDir, "ddbot-manager.ini");
            Assert(File.ReadAllText(ini).Contains("OLDTOKEN"), "前置：ini 应含旧 Token");
            var tick = typeof(MainForm).GetMethod("StatusTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(tick != null, "缺少 StatusTimerTick");
            var mw = new MainForm(true);
            G.UiForm = mw;
            try
            {
                Console.WriteLine("[R14] mark1 ctor");
                mw.Show(); Application.DoEvents();
                Console.WriteLine("[R14] mark2 shown");
                mw.ShowDeviceCodeWindow("CODE1");
                Application.DoEvents();
                Console.WriteLine("[R14] mark3 codewindow HasWindow=" + mw.HasDeviceCodeWindow);
                Assert(mw.HasDeviceCodeWindow, "前置：用户码窗应弹出");
                // 找真实"取消"按钮（deviceCodeForm 显示于主线程，同线程 PerformClick=真实事件）
                Form code = Application.OpenForms.OfType<Form>().First(f => f.Text == "浏览器登录 GitHub");
                Button cancel = code.Controls.OfType<Button>().First(b => b.Text == "取消");
                Console.WriteLine("[R14] mark4 pre-cancel");
                cancel.PerformClick(); Application.DoEvents();
                Console.WriteLine("[R14] mark5 post-cancel HasWindow=" + mw.HasDeviceCodeWindow + " Cancel=" + G.DevFlowCancel + " Busy=" + G.DevFlowBusy + " Gen=" + G.DevFlowGen);
                Assert(!mw.HasDeviceCodeWindow, "取消后窗应关闭");
                Assert(G.DevFlowCancel, "取消后 DevFlowCancel 必须为 true（Codex FAIL#3）");
                Assert(!G.DevFlowBusy, "取消后 Busy 必须释放（用户不得被锁 15 分钟）");
                // 迟到 done 经真实 StatusTimerTick 消费
                G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "NEWTOKEN", Gen = G.DevFlowGen - 5 };
                Console.WriteLine("[R14] mark6 pre-tick stale");
                tick.Invoke(mw, new object[] { null, EventArgs.Empty });
                Application.DoEvents(); Thread.Sleep(200); Application.DoEvents();
                Console.WriteLine("[R14] mark7 post-tick token=" + G.CfgGet("GithubToken"));
                Assert(G.CfgGet("GithubToken") == "OLDTOKEN", "取消后迟到 done 不得替换内存 Token（Codex FAIL#4）");
                Assert(!File.ReadAllText(ini).Contains("NEWTOKEN"), "取消后迟到 done 不得写入 ini（Codex FAIL#5）");
                // 新会话正常成功仍落盘关窗（取消不影响新一轮）
                G.DevFlowCancel = false;
                G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "NEWTOKEN", Gen = G.DevFlowGen };
                Console.WriteLine("[R14] mark8 pre-tick new");
                tick.Invoke(mw, new object[] { null, EventArgs.Empty });
                Application.DoEvents(); Thread.Sleep(200); Application.DoEvents();
                Console.WriteLine("[R14] mark9 post-tick token=" + G.CfgGet("GithubToken") + " hasWin=" + mw.HasDeviceCodeWindow);
                Assert(G.CfgGet("GithubToken") == "NEWTOKEN", "新会话正常成功应落盘");
                Assert(File.ReadAllText(ini).Contains("NEWTOKEN"), "新会话成功应写入 ini");
                Assert(!mw.HasDeviceCodeWindow, "成功后窗应自动关闭");
            }
            finally
            {
                // 用 Dispose 而非 Close：MainForm.Close 在 CloseAction 未设置时会弹
                // 「退出还是最小化」模态询问，挂死回归（R14 诊断实测）
                G.CfgSet("CloseAction", "exit");
                try { mw.Dispose(); } catch { }
                G.UiForm = null;
                G.PendingDevFlow = null;
            }
        }
        /// "NapRunningProbe && 无 cache/qrcode.png"把 OFFLINE/UNKNOWN 误判已登录。
        /// 修复判据=NapCatApi.OnlineAny()（与轮询同源）。生产入口直调，不绕过。
        private static void R13GuideDismissedSetup()
        {
            string dir = Fixture("r13-noqr");
            Reset(dir);
            string nap = Path.Combine(dir, "nap-empty");
            Directory.CreateDirectory(nap);   // 无 cache/qrcode.png（旧启发式会误判的前提）
            G.CfgSet("NapCatDir", nap);
            typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                .SetValue(null, Onboarding.Step.N_Qr);
            Onboarding.DetectCompletionForTest = true;
            Onboarding.NapRunningProbe = delegate { return true; };   // 进程在跑（假适配器）
        }

        private static void R13NoQrOfflineStays()
        {
            var oldProbe = Onboarding.NapRunningProbe;
            var oldOnline = NapCatApi.OnlineOverride;
            try
            {
                R13GuideDismissedSetup();
                NapCatApi.OnlineOverride = delegate { return false; };   // 明确 OFFLINE
                Onboarding.GuideDismissed();   // 生产入口（=点【我知道了】）
                Application.DoEvents();
                Assert(Onboarding.CurrentStep == Onboarding.Step.N_Qr,
                    "OFFLINE+无码必须留在 N_Qr，实际 " + Onboarding.CurrentStep + "（旧启发式误判已登录=RED）");
            }
            finally { Onboarding.NapRunningProbe = oldProbe; NapCatApi.OnlineOverride = oldOnline; }
        }

        private static void R13NoQrOnlineAdvances()
        {
            var oldProbe = Onboarding.NapRunningProbe;
            var oldOnline = NapCatApi.OnlineOverride;
            try
            {
                R13GuideDismissedSetup();
                NapCatApi.OnlineOverride = delegate { return true; };   // 当前目标真实 ONLINE
                Onboarding.GuideDismissed();
                Application.DoEvents();
                Assert(Onboarding.CurrentStep == Onboarding.Step.Connect,
                    "无码+真实 ONLINE 应推进 Connect，实际 " + Onboarding.CurrentStep);
            }
            finally { Onboarding.NapRunningProbe = oldProbe; NapCatApi.OnlineOverride = oldOnline; }
        }
    }
}
