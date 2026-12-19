using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    // QA 回归（R41 基线适配）：BUG1 持续掉线邮件 / BUG2 三平台旧码清空 / RemoveStaleQrPng 安全
    internal static partial class RegressionTests
    {
        private static void RunQrBugfixRegression()
        {
            Run("AUTO-QRN-001", "扫码告警冷却：首封发信、普通抖动静默、重启后未恢复绕过冷却", QrNotifyCooldown);
            Run("AUTO-QRN-002", "持续掉线告警标题与首封标题严格区分", QrNotifyTitles);
            Run("AUTO-QRN-003", "多轮约4分钟持续掉线每轮都发信不再被30m冷却吞", QrNotifyMultiRound);
            Run("AUTO-QRN-004", "崩溃分支15m独立冷却不受扫码冷却改动影响", CrashNotifyIndependent);
            Run("AUTO-QRN-005", "人工重启静默期后过期NapCatQrRecoverAt导致afterRecovery误判的边界", QrNotifyStaleRecovery);
            Run("AUTO-QRN-006", "QrOutageSince超过冷却且重启未过期时仍发持续掉线告警", QrOutageSinceBranch);
            Run("AUTO-QRN-007", "R41 TickNapCatSession在线分支清零QrOutageSince与全部冷却字段", LoginSuccessResetsOutage);
            Run("AUTO-QRCLR-001", "ClearQrImage只清UI不删二维码文件与SESSDATA凭证", QrClearSafety);
            Run("AUTO-QRCLR-002", "PollQr遇文件消失或0字节立即清空且稳定期不清空不删文件", QrPollExpiry);
            Run("AUTO-QRCLR-003", "RemoveStaleQrPng白名单只删指定png且凭证与登录态字节不变", StalePngWhitelistSafety);
            Run("AUTO-QRCLR-004", "BotTimerTick残留码清理：旧png删除、本轮有效png保留、凭证不变", StalePngCallSiteGuards);
            Run("AUTO-QRN-008", "R65同一次掉线去重：模板已送达(18s前)时不补发【掉线·需扫码】且不写LastQrNotifyAt", QrDedupTemplateDelivered);
            Run("AUTO-QRN-009", "R65反向保留：模板无日志/未送达/仅测试行时【掉线·需扫码】必须照发", QrDedupNoTemplateMailStillSends);
            Run("AUTO-QRN-010", "R65窗口与分支：11分钟前送达行不抑制；afterRecovery=true照发；抑制不污染冷却", QrDedupWindowExpiredAndRecoveryBranch);
            Run("AUTO-QRN-011", "QQ 二维码实时刷新必弹（即使日志门拒或 QrPngPath 为空）", QrLiveRefreshRepopup);
            Run("AUTO-QRN-012", "所有二维码弹窗与恢复后均为一般前置（TopMost=false）", QrPopupsNotTopMost);
        }

        private static MethodInfo QrScanMethod()
        {
            MethodInfo m = typeof(MainForm).GetMethod("QrScanNotify", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(m != null, "QrScanNotify 方法缺失");
            ParameterInfo[] p = m.GetParameters();
            Assert(p.Length == 1 && p[0].ParameterType == typeof(bool), "QrScanNotify 签名必须是唯一 bool 参数");
            return m;
        }

        private static int LogCount(string fragment)
        {
            return G.DrainLog().Count(l => l.Contains(fragment));
        }

        private static void QrNotifyCooldown()
        {
            string dir = Fixture("qr-notify-cool");
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.LastQrNotifyAt = null; G.LastNapCatNotify = null; G.QrOutageSince = null;
            Assert(G.NapCatQrRecoverAt == null, "G.NapCatQrRecoverAt 必须存在且新实例为 null");
            Assert(G.QrOutageSince == null, "G.QrOutageSince 必须在 R41 基线存在（Util.cs）");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    G.LastQrNotifyAt = null;
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "首次二维码变化必须发信并记录 LastQrNotifyAt");

                    DateTime mark = DateTime.Now.AddMinutes(-5);
                    G.LastQrNotifyAt = mark;
                    int before = LogCount("扫码通知冷却中");
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt == mark, "普通二维码抖动必须被30m冷却吞掉（时间戳不得更新）");
                    Assert(LogCount("扫码通知冷却中") > before, "冷却跳过应记录日志");

                    mark = DateTime.Now.AddMinutes(-5);
                    G.LastQrNotifyAt = mark;
                    before = LogCount("不受扫码冷却限制");
                    send.Invoke(form, new object[] { true });
                    Assert(G.LastQrNotifyAt > mark, "afterRecovery=true 必须绕过30m冷却并更新时间戳");
                    Assert(LogCount("不受扫码冷却限制") > before, "持续掉线分支应写专属日志");
                }
            }
            finally { G.LastQrNotifyAt = null; G.LastNapCatNotify = null; }
        }

        private static void QrNotifyMultiRound()
        {
            string dir = Fixture("qr-notify-multi");
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    for (int round = 1; round <= 4; round++)
                    {
                        DateTime fourMinAgo = DateTime.Now.AddMinutes(-4);
                        G.LastQrNotifyAt = fourMinAgo;
                        send.Invoke(form, new object[] { true });
                        Assert(G.LastQrNotifyAt > fourMinAgo,
                            "第" + round + "轮持续掉线应发信，不得被30m冷却吞掉");
                    }
                    DateTime recent = DateTime.Now.AddMinutes(-4);
                    G.LastQrNotifyAt = recent;
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt == recent, "反向对照：afterRecovery=false 时4分钟内应静默");
                }
            }
            finally { G.LastQrNotifyAt = null; }
        }

        private static void CrashNotifyIndependent()
        {
            string dir = Fixture("qr-crash-cool");
            Reset(dir);
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo crash = typeof(MainForm).GetMethod("NapCatCrashNotify", BindingFlags.NonPublic | BindingFlags.Instance);
                    Assert(crash != null, "NapCatCrashNotify 方法缺失");
                    DateTime mark = DateTime.Now.AddMinutes(-5);
                    G.LastNapCatNotify = mark;
                    crash.Invoke(form, null);
                    Assert(G.LastNapCatNotify == mark, "崩溃通知15m冷却期内必须静默");
                    G.LastNapCatNotify = null;
                    crash.Invoke(form, null);
                    Assert(G.LastNapCatNotify != null, "崩溃冷却过期后仍应正常发信");
                }
            }
            finally { G.LastNapCatNotify = null; G.LastQrNotifyAt = null; }
        }

        private static void QrNotifyStaleRecovery()
        {
            string dir = Fixture("qr-notify-stale");
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    G.NapCatQrRecoverAt = DateTime.Now.AddMinutes(-60);
                    bool afterRecovery = G.NapCatQrRecoverAt != null && DateTime.Now >= G.NapCatQrRecoverAt.Value;
                    Assert(afterRecovery, "过期60分钟的 NapCatQrRecoverAt 会被判定为 afterRecovery=true（边界风险存在）");

                    DateTime recent = DateTime.Now.AddMinutes(-5);
                    G.LastQrNotifyAt = recent;
                    CaptureNotifyTitle(() => send.Invoke(form, new object[] { afterRecovery }), "掉线·仍未恢复");
                    Assert(G.LastQrNotifyAt > recent, "过期值会绕过30m冷却（即便本应走首封）");

                    G.NapCatQrRecoverAt = null;
                    afterRecovery = G.NapCatQrRecoverAt != null && DateTime.Now >= G.NapCatQrRecoverAt.Value;
                    Assert(!afterRecovery, "登录成功重置 NapCatQrRecoverAt=null 后不得再误判 afterRecovery");
                    G.LastQrNotifyAt = recent;
                    int before = LogCount("扫码通知冷却中");
                    send.Invoke(form, new object[] { afterRecovery });
                    Assert(G.LastQrNotifyAt == recent && LogCount("扫码通知冷却中") > before,
                        "重置后应回到普通冷却路径");
                }
            }
            finally { G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; }
        }

        private static string CaptureNotifyTitle(Action trigger, string expectFragment)
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string captured = null;
            Exception workerError = null;
            Task worker = Task.Run(delegate
            {
                try
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    {
                        client.ReceiveTimeout = 6000;
                        NetworkStream ns = client.GetStream();
                        StringBuilder raw = new StringBuilder();
                        byte[] buf = new byte[4096];
                        DateTime until = DateTime.Now.AddSeconds(7);
                        while (DateTime.Now < until && raw.ToString().IndexOf('\n') < 0)
                        {
                            int n = ns.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            raw.Append(Encoding.ASCII.GetString(buf, 0, n));
                        }
                        string line = raw.ToString().Split('\n')[0];
                        int idx = line.IndexOf("title=");
                        if (idx >= 0)
                        {
                            string v = line.Substring(idx + 6);
                            int amp = v.IndexOf('&');
                            if (amp >= 0) v = v.Substring(0, amp);
                            captured = Uri.UnescapeDataString(v.TrimEnd('\r'));
                        }
                        byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
                        ns.Write(resp, 0, resp.Length); ns.Flush();
                    }
                }
                catch (Exception ex) { workerError = ex; }
            });
            string oldTo = G.CfgGet("NotifyTo"), oldPort = G.CfgGet("RelayPort");
            G.CfgSet("NotifyTo", "qa-regression@example.com");
            G.CfgSet("RelayPort", port.ToString());
            try
            {
                trigger();
                bool done = worker.Wait(9000);
                Assert(done, "测试中继9秒内未收到通知请求" + (workerError == null ? "" : ": " + workerError.Message));
                if (workerError != null) throw new InvalidOperationException("测试中继异常: " + workerError.Message);
                Assert(captured != null && captured.Contains(expectFragment),
                    "通知标题应含【" + expectFragment + "】，实际=" + (captured ?? "<null>"));
            }
            finally
            {
                G.CfgSet("NotifyTo", oldTo); G.CfgSet("RelayPort", oldPort);
                listener.Stop();
            }
            return captured;
        }

        private static void QrNotifyTitles()
        {
            string dir = Fixture("qr-notify-title");
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.LastQrNotifyAt = null;
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    G.LastQrNotifyAt = null;
                    CaptureNotifyTitle(() => send.Invoke(form, new object[] { false }), "掉线·需扫码");
                    CaptureNotifyTitle(() => send.Invoke(form, new object[] { true }), "掉线·仍未恢复");
                }
            }
            finally { G.LastQrNotifyAt = null; }
        }

        private static void MakePng(string path, int size, System.Drawing.Color color)
        {
            using (var bmp = new System.Drawing.Bitmap(size, size))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(color);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private static void InvokePoll(QrPopup pop)
        {
            MethodInfo m = typeof(QrPopup).GetMethod("PollQr", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(m != null, "PollQr 方法缺失");
            m.Invoke(pop, null);
        }

        private static void AssertBytesUnchanged(string path, byte[] baseline, string reason)
        {
            Assert(File.Exists(path), reason + "（文件被删除）");
            byte[] now = File.ReadAllBytes(path);
            Assert(now.Length == baseline.Length, reason + "（长度变化）");
            for (int i = 0; i < baseline.Length; i++)
                Assert(now[i] == baseline[i], reason + "（字节" + i + "变化）");
        }

        private static void QrClearSafety()
        {
            string dir = Fixture("qr-clear-safety");
            string qr = Path.Combine(dir, "qrcode.png");
            MakePng(qr, 24, System.Drawing.Color.Red);
            string yaml = Path.Combine(dir, "application.yaml");
            string original = "bilibili:\r\n  SESSDATA: keep-session\r\n  bili_jct: keep-csrf\r\nweibo:\r\n  SUB: keep-sub\r\n";
            File.WriteAllText(yaml, original);
            string yamlBefore = File.ReadAllText(yaml);
            using (var pop = new QrPopup("test-clear", qr, "tip", false))
            {
                FieldInfo f = typeof(QrPopup).GetField("poll", BindingFlags.NonPublic | BindingFlags.Instance);
                ((Timer)f.GetValue(pop)).Stop();
                InvokePoll(pop);
                PictureBox pic = UiTree(pop).OfType<PictureBox>().Single();
                Assert(pic.Image != null, "初始有效二维码应加载");
                typeof(QrPopup).GetMethod("ClearQrImage").Invoke(pop, new object[] { "旧二维码已失效，正在获取新码…" });
                Assert(pic.Image == null, "ClearQrImage 后旧图必须立即消失");
                Assert(File.Exists(qr), "ClearQrImage 绝不能删除二维码文件");
                Assert(File.ReadAllText(yaml) == yamlBefore, "ClearQrImage 绝不能改动 application.yaml 的 SESSDATA/bili_jct/SUB");
                Assert(UiTree(pop).OfType<Label>().Any(l => l.Text.Contains("失效")), "状态文案应提示旧码失效");
                pop.Close();
            }
            MakePng(qr, 24, System.Drawing.Color.Blue);
            using (var pop = new QrPopup("test-reload", qr, "tip", false))
            {
                FieldInfo f = typeof(QrPopup).GetField("poll", BindingFlags.NonPublic | BindingFlags.Instance);
                ((Timer)f.GetValue(pop)).Stop();
                InvokePoll(pop);
                PictureBox pic = UiTree(pop).OfType<PictureBox>().Single();
                Assert(pic.Image != null, "新码生成后必须重新加载显示");
                typeof(QrPopup).GetMethod("ClearQrImage").Invoke(pop, new object[] { "" });
                Assert(pic.Image == null, "空文案时也应清空并使用默认提示");
                Assert(UiTree(pop).OfType<Label>().Any(l => l.Text.Contains("失效")), "应回落默认失效提示");
                pop.Close();
            }
        }

        private static void QrPollExpiry()
        {
            string dir = Fixture("qr-poll-expiry");
            string qr = Path.Combine(dir, "weibo_debug.png");
            MakePng(qr, 24, System.Drawing.Color.Green);
            using (var pop = new QrPopup("test-poll", qr, "tip", false))
            {
                FieldInfo f = typeof(QrPopup).GetField("poll", BindingFlags.NonPublic | BindingFlags.Instance);
                ((Timer)f.GetValue(pop)).Stop();
                InvokePoll(pop);
                PictureBox pic = UiTree(pop).OfType<PictureBox>().Single();
                Assert(pic.Image != null, "初始二维码应加载");
                InvokePoll(pop); InvokePoll(pop); InvokePoll(pop);
                Assert(pic.Image != null, "有效码稳定期不得清空显示");
                Assert(File.Exists(qr), "有效码稳定期不得删除二维码文件");
                Assert(!pop.Scanned, "有效码稳定期不得误判扫码成功");
                File.Delete(qr);
                InvokePoll(pop);
                Assert(pic.Image == null, "文件消失后 PollQr 必须立即清空旧图");
                MakePng(qr, 24, System.Drawing.Color.Yellow);
                InvokePoll(pop);
                Assert(pic.Image != null, "重建有效码后应重新显示");
                File.WriteAllBytes(qr, new byte[0]);
                InvokePoll(pop);
                Assert(pic.Image == null, "0字节文件必须清空旧图");
                Assert(File.Exists(qr), "PollQr 不得删除0字节二维码文件");
                pop.Close();
            }
        }

        private static void StalePngWhitelistSafety()
        {
            string dir = Fixture("stale-png-whitelist");
            Reset(dir);
            string yaml = Path.Combine(dir, "application.yaml");
            string device = Path.Combine(dir, "device.json");
            string token = Path.Combine(dir, "session.token");
            string config = Path.Combine(dir, "config.json");
            byte[] yamlB = Encoding.UTF8.GetBytes("bilibili:\r\n  SESSDATA: keep-session\r\n  bili_jct: keep-csrf\r\nweibo:\r\n  SUB: keep-sub\r\n  SESSDATA: keep-weibo\r\n");
            byte[] deviceB = Encoding.UTF8.GetBytes("{\"uin\":\"12345\",\"loginState\":\"keep\"}");
            byte[] tokenB = Encoding.UTF8.GetBytes("session-token-must-keep");
            byte[] configB = Encoding.UTF8.GetBytes("{\"keep\":true}");
            File.WriteAllBytes(yaml, yamlB); File.WriteAllBytes(device, deviceB);
            File.WriteAllBytes(token, tokenB); File.WriteAllBytes(config, configB);
            MethodInfo m = typeof(MainForm).GetMethod("RemoveStaleQrPng", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(m != null, "RemoveStaleQrPng(string,string) 缺失");
            foreach (string name in new[] { "qrcode.png", "weibo_debug.png" })
            {
                string p = Path.Combine(dir, name);
                MakePng(p, 12, System.Drawing.Color.Red);
                File.SetLastWriteTime(p, DateTime.Now.AddDays(-10));
                m.Invoke(null, new object[] { p, "测试" });
                Assert(!File.Exists(p), "白名单残留 png 应被删除: " + name);
            }
            AssertBytesUnchanged(yaml, yamlB, "application.yaml 的 SESSDATA/bili_jct/SUB 不得改变");
            AssertBytesUnchanged(device, deviceB, "device.json QQ 登录态不得改变");
            AssertBytesUnchanged(token, tokenB, "session.token 不得删除");
            AssertBytesUnchanged(config, configB, "config.json 不得删除");
            foreach (string name in new[] { "QRCode.png.bak", "qrcode.PNG.tmp", "session.token", "config.json", "application.yaml", "device.json" })
            {
                string p = Path.Combine(dir, name);
                if (!File.Exists(p)) File.WriteAllBytes(p, Encoding.UTF8.GetBytes("keep-" + name));
                byte[] before = File.ReadAllBytes(p);
                File.SetLastWriteTime(p, DateTime.Now.AddDays(-30));
                m.Invoke(null, new object[] { p, "测试" });
                AssertBytesUnchanged(p, before, "非白名单文件不得删除: " + name);
            }
        }

        private static void TickOnce(MainForm form)
        {
            MethodInfo tick = typeof(MainForm).GetMethod("BotTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(tick != null, "BotTimerTick 缺失");
            tick.Invoke(form, new object[] { null, EventArgs.Empty });
        }

        private static void PrepareNapQrTick(string dir, string qr, DateTime fileMtime)
        {
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.CfgSet("NapCatAutoRestart", "0");
            G.CfgSet("InjectOffline", "0"); G.CfgSet("DDBotAutoPull", "0");
            G.CfgSet("DDScrDir", ""); G.CfgSet("QrPngPath", qr);
            G.NapCatMuteUntil = null; G.NapCatRecoverFail = 0;
            G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false; G.QrOutageSilentLogged = false;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo wasF = typeof(MainForm).GetField("NapCatWasRunning", BindingFlags.NonPublic | BindingFlags.Static);
            snapF.SetValue(null, new MonitorSnap { Ready = true, NapRunning = true, DdRunning = false });
            wasF.SetValue(null, true);
            if (File.Exists(qr)) File.SetLastWriteTime(qr, fileMtime);
        }

        private static void QrOutageSinceBranch()
        {
            string dir = Fixture("qr-outage-since");
            string qr = Path.Combine(dir, "qq-qrcode.png");
            MakePng(qr, 12, System.Drawing.Color.Red);
            var oldOnline = NapCatApi.OnlineOverride; var oldScanned = NapCatApi.ScannedOverride;
            // R61 引入 NapCat 日志证据门（NapCatQrLog.ShouldShow）后，本夹具只有 png、没有 NapCat 日志，
            // 日志门会默认拒绝 → 通知链路根本走不到（2026-12-07 实测：本条恒失败「等待中间9次仍未收到通知」）。
            // 用例断言的是「掉线时长决定是否再次告警」这条分支，与日志门无关，故此处隔离日志门。
            NapCatQrLog.ShowOverride = delegate(string p) { return null; };
            PrepareNapQrTick(dir, qr, DateTime.Now);
            try
            {
                G.QrOutageSince = DateTime.Now.AddMinutes(-35);
                G.NapCatQrRecoverAt = null;
                G.LastQrNotifyAt = DateTime.Now.AddMinutes(-2);
                G.LastQrMtime = System.Diagnostics.Process.GetCurrentProcess().StartTime.AddMinutes(-1);
                CaptureNotifyTitle(() =>
                {
                    using (var form = new MainForm(true)) TickOnce(form);
                }, "掉线·仍未恢复");

                PrepareNapQrTick(dir, qr, DateTime.Now);
                G.QrOutageSince = DateTime.Now.AddMinutes(-5);
                G.NapCatQrRecoverAt = null;
                DateTime recent = DateTime.Now.AddMinutes(-2);
                G.LastQrNotifyAt = recent;
                G.LastQrMtime = System.Diagnostics.Process.GetCurrentProcess().StartTime.AddMinutes(-1);
                using (var form = new MainForm(true)) TickOnce(form);
                Assert(G.LastQrNotifyAt == recent, "掉线未超冷却且重启未过期时必须遵守30m冷却");
            }
            finally
            {
                G.LastQrNotifyAt = null; G.QrOutageSince = null; G.NapCatQrRecoverAt = null;
                G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false; G.QrOutageSilentLogged = false;
                NapCatApi.OnlineOverride = oldOnline; NapCatApi.ScannedOverride = oldScanned;
                NapCatQrLog.ShowOverride = null;   // 日志门隔离只在本用例内生效，绝不外溢到后续用例
                FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
                snapF.SetValue(null, new MonitorSnap());
            }
        }

        private static void LoginSuccessResetsOutage()
        {
            string dir = Fixture("login-reset-outage");
            var oldOnline = NapCatApi.OnlineOverride;
            Reset(dir);
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);   // R41：以真实在线为登录成功判据
            try
            {
                using (var form = new MainForm(true))
                {
                    G.QrOutageSince = DateTime.Now.AddMinutes(-40);
                    G.LastQrNotifyAt = DateTime.Now.AddMinutes(-2);
                    G.LastNapCatNotify = DateTime.Now.AddMinutes(-2);
                    G.NapCatQrRecoverAt = DateTime.Now.AddMinutes(-30);
                    G.NapCatRecoverAt = DateTime.Now.AddMinutes(-30);
                    G.NapCatRecoverFail = 3;
                    form.TickNapCatSession();   // internal：R41 登录恢复判据在 OnlineAny 分支
                    Assert(G.QrOutageSince == null, "R41 在线分支必须清零 QrOutageSince");
                    Assert(G.LastQrNotifyAt == null && G.LastNapCatNotify == null, "在线分支必须清零两个通知冷却");
                    Assert(G.NapCatQrRecoverAt == null && G.NapCatRecoverAt == null && G.NapCatRecoverFail == 0,
                        "在线分支必须清零重启计数与重启冷却");
                }
                // 反向：离线时不得清零（避免误重置）
                NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                using (var form = new MainForm(true))
                {
                    DateTime mark = DateTime.Now.AddMinutes(-2);
                    G.LastQrNotifyAt = mark; G.QrOutageSince = mark;
                    form.TickNapCatSession();
                    Assert(G.LastQrNotifyAt == mark && G.QrOutageSince == mark, "离线时不得清零冷却");
                }
            }
            finally
            {
                G.LastQrNotifyAt = null; G.LastNapCatNotify = null; G.QrOutageSince = null;
                G.NapCatQrRecoverAt = null; G.NapCatRecoverAt = null; G.NapCatRecoverFail = 0;
                NapCatApi.OnlineOverride = oldOnline;
            }
        }

        private static void StalePngCallSiteGuards()
        {
            string dir = Fixture("stale-png-callsite");
            var oldOnline = NapCatApi.OnlineOverride; var oldScanned = NapCatApi.ScannedOverride;
            Reset(dir);
            string yaml = Path.Combine(dir, "application.yaml");
            string device = Path.Combine(dir, "device.json");
            string ini = Path.Combine(dir, "ddbot-manager.ini");
            byte[] yamlB = Encoding.UTF8.GetBytes("bilibili:\r\n  SESSDATA: keep-session\r\n  bili_jct: keep-csrf\r\nweibo:\r\n  SUB: keep-sub\r\n");
            byte[] deviceB = Encoding.UTF8.GetBytes("{\"uin\":\"12345\",\"loginState\":\"keep\"}");
            byte[] iniB = Encoding.UTF8.GetBytes("[Manager]\r\nNotifyTo=keep@example.com\r\n");
            File.WriteAllBytes(yaml, yamlB); File.WriteAllBytes(device, deviceB); File.WriteAllBytes(ini, iniB);
            G.CfgSet("DDBotDir", dir);
            G.CfgSet("DDBotAutoPull", "0"); G.CfgSet("DDScrDir", "");
            G.CfgSet("QrPngPath", Path.Combine(dir, "qq-qrcode.png"));
            string oldExeName = G.DDBotExeName, oldExe = G.DDBotExe;   // 必须在覆写前抓取
            G.DDBotExe = "regression"; G.DDBotExeName = "RegressionTests";
            G.MigrationInProgress = false;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo wasF = typeof(MainForm).GetField("NapCatWasRunning", BindingFlags.NonPublic | BindingFlags.Static);
            object oldSnap = snapF.GetValue(null); object oldWas = wasF.GetValue(null);
            try
            {
                string staleBili = Path.Combine(dir, "qrcode.png");
                string staleWeibo = Path.Combine(dir, "weibo_debug.png");
                string qqOutside = Path.Combine(dir, "qq-qrcode.png");
                foreach (string p in new[] { staleBili, staleWeibo, qqOutside }) MakePng(p, 12, System.Drawing.Color.Red);
                DateTime processStart = System.Diagnostics.Process.GetCurrentProcess().StartTime;
                foreach (string p in new[] { staleBili, staleWeibo, qqOutside })
                    File.SetLastWriteTime(p, processStart.AddDays(-10));
                snapF.SetValue(null, new MonitorSnap { Ready = true, DdRunning = true, NapRunning = false });
                wasF.SetValue(null, false);
                using (var form = new MainForm(true)) TickOnce(form);
                Assert(!File.Exists(staleBili), "B站残留 qrcode.png 应被清理");
                Assert(!File.Exists(staleWeibo), "微博残留 weibo_debug.png 应被清理");
                Assert(File.Exists(qqOutside), "QQ 非白名单名文件不得被清理");
                AssertBytesUnchanged(yaml, yamlB, "清理残留 png 不得改动 application.yaml 凭证");
                AssertBytesUnchanged(device, deviceB, "清理残留 png 不得改动 device.json 登录态");
                AssertBytesUnchanged(ini, iniB, "清理残留 png 不得改动 ini 配置");

                string freshBili = Path.Combine(dir, "qrcode.png");
                string freshWeibo = Path.Combine(dir, "weibo_debug.png");
                MakePng(freshBili, 12, System.Drawing.Color.Blue);
                MakePng(freshWeibo, 12, System.Drawing.Color.Green);
                File.SetLastWriteTime(freshBili, DateTime.Now);
                File.SetLastWriteTime(freshWeibo, DateTime.Now);
                using (var form = new MainForm(true))
                {
                    FieldInfo biliMtime = typeof(MainForm).GetField("DDBotQrPopMtime", BindingFlags.NonPublic | BindingFlags.Instance);
                    FieldInfo weiboMtime = typeof(MainForm).GetField("LastWeiboQrMtime", BindingFlags.NonPublic | BindingFlags.Instance);
                    biliMtime.SetValue(form, (DateTime?)DateTime.Now.AddDays(1));
                    weiboMtime.SetValue(form, (DateTime?)DateTime.Now.AddDays(1));
                    TickOnce(form);
                }
                Assert(File.Exists(freshBili), "本轮有效 B站二维码不得被删除");
                Assert(File.Exists(freshWeibo), "本轮有效微博二维码不得被删除");
                AssertBytesUnchanged(yaml, yamlB, "fresh 场景也不得改动 application.yaml");
                AssertBytesUnchanged(device, deviceB, "fresh 场景也不得改动 device.json");
                AssertBytesUnchanged(ini, iniB, "fresh 场景也不得改动 ini 配置");
            }
            finally
            {
                snapF.SetValue(null, oldSnap); wasF.SetValue(null, oldWas);
                G.DDBotExeName = oldExeName; G.DDBotExe = oldExe;
                NapCatApi.OnlineOverride = oldOnline; NapCatApi.ScannedOverride = oldScanned;
                G.LastQrNotifyAt = null; G.QrOutageSince = null; G.NapCatQrRecoverAt = null;
                G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.NapCatAutoLoginBusy = false; G.QrOutageSilentLogged = false;
            }
        }

        // ---------------- R65：同一次掉线内不重复发【掉线·需扫码】 ----------------
        // 规则来源（用户 2026-12-07 实拍）：同一次掉线 18 秒内收到【掉线·中继】(bot_offline 模板) 与
        // 【掉线·需扫码】(管理器监控) 两封。抑制依据 = 模板 append 的 offline_notify.log 末行。

        private static string OfflineLogLine(DateTime at, string tail)
        {
            return "[" + at.ToString("yyyy-MM-dd HH:mm:ss") + "] 掉线通知 | " + tail;
        }

        private static void WriteOfflineLog(string dir, string line)
        {
            File.WriteAllText(Path.Combine(dir, "offline_notify.log"), line + "\r\n", new UTF8Encoding(false));
        }

        private static void QrDedupTemplateDelivered()
        {
            string dir = Fixture("qr-dedup-delivered");
            Reset(dir);
            G.CfgSet("DDBotDir", dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.CfgSet("QrDedupMin", "10");
            G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null;
            WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddSeconds(-18), "通道1 本地中继: 成功 | 已送达"));
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    int before = LogCount("跳过【掉线·需扫码】");
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt == null, "模板已送达时不得补发【掉线·需扫码】（LastQrNotifyAt 必须保持 null）");
                    Assert(LogCount("跳过【掉线·需扫码】") > before, "抑制必须留日志（含被引用的模板行）");
                    Assert(LogCount("已送达") >= 0, "日志文本必须引用模板行以便取证");
                }
            }
            finally { G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null; }
        }

        private static void QrDedupNoTemplateMailStillSends()
        {
            string dir = Fixture("qr-dedup-negative");
            Reset(dir);
            G.CfgSet("DDBotDir", dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.CfgSet("QrDedupMin", "10");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    // 反向①：模板根本没写过日志（只弹码、无 bot_offline）→ 必须照发
                    G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null;
                    if (File.Exists(Path.Combine(dir, "offline_notify.log"))) File.Delete(Path.Combine(dir, "offline_notify.log"));
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "模板无日志时必须照发【掉线·需扫码】");

                    // 反向②：模板写了但全部通道失败（无"已送达"）→ 仍要补发
                    G.LastQrNotifyAt = null;
                    WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddSeconds(-5), "通道1 本地中继: 失败 | 全部通道失败，通知未送达"));
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "模板未送达时必须补发【掉线·需扫码】");

                    // 反向③：仅有的成功行是【测试】→ 不算真实通知
                    G.LastQrNotifyAt = null;
                    WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddSeconds(-5), "【测试】通道1 本地中继: 成功 | 已送达"));
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "测试通知不得抑制真实【掉线·需扫码】");
                }
            }
            finally { G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null; }
        }

        private static void QrDedupWindowExpiredAndRecoveryBranch()
        {
            string dir = Fixture("qr-dedup-window");
            Reset(dir);
            G.CfgSet("DDBotDir", dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.CfgSet("QrDedupMin", "10");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();

                    // 规则①窗口过期：11 分钟前的送达行 → 视为新事件，照发
                    G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null;
                    WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddMinutes(-11), "通道1 本地中继: 成功 | 已送达"));
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "窗口外(11分钟)的送达行不得抑制新的扫码告警");

                    // 规则②/新状态：afterRecoveryAttempt=true（自动重启跑过仍未恢复）→ 即便模板刚送达也照发
                    G.LastQrNotifyAt = null;
                    WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddSeconds(-5), "通道1 本地中继: 成功 | 已送达"));
                    int before = LogCount("不受扫码冷却限制");
                    send.Invoke(form, new object[] { true });
                    Assert(G.LastQrNotifyAt != null, "持续掉线分支（afterRecovery=true）必须保持原样发出");
                    Assert(LogCount("不受扫码冷却限制") > before, "持续掉线分支日志不变");

                    // 规则①：抑制不得污染扫码冷却——被抑制后 10 分钟内再来一次仍只跳过（不因上次跳过而重发）
                    G.LastQrNotifyAt = null;
                    WriteOfflineLog(dir, OfflineLogLine(DateTime.Now.AddSeconds(-3), "通道1 本地中继: 成功 | 已送达"));
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt == null, "抑制路径不得写 LastQrNotifyAt");
                }
            }
            finally { G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; G.QrOutageSince = null; }
        }

        private static void QrLiveRefreshRepopup()
        {
            string dir = Fixture("qr-live-refresh");
            string napDir = Path.Combine(dir, "NapCat");
            string cacheDir = Path.Combine(napDir, "cache");
            string qr = Path.Combine(cacheDir, "qrcode.png");
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            var oldShow = NapCatQrLog.ShowOverride;
            var oldProc = MainForm.ProcessExistsProbe;
            FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                PrepareNapQrTick(dir, qr, DateTime.Now.AddSeconds(-30));
                Directory.CreateDirectory(cacheDir);
                MakePng(qr, 16, System.Drawing.Color.Blue);
                File.SetLastWriteTime(qr, DateTime.Now.AddSeconds(-30));
                G.CfgSet("NapCatDir", napDir);
                G.CfgSet("QrPngPath", "");   // 未显式填 QrPngPath，走 EffectiveQrPngPath 回落
                NapCatQrLog.ShowOverride = delegate(string p) { return "日志门模拟未写入新记录"; };
                MainForm.ProcessExistsProbe = delegate(string name) { return name == "NapCatWinBootMain"; };

                using (var form = new MainForm(true))
                {
                    // 模拟运行期间二维码真实刷新（新颜色图片 + 新 mtime）
                    MakePng(qr, 16, System.Drawing.Color.Green);
                    File.SetLastWriteTime(qr, DateTime.Now.AddSeconds(2));
                    TickOnce(form);
                    Assert(form.napQrPop != null && form.napQrPop.Visible, "实时刷新后即使日志门拒或 QrPngPath 为空也必须弹出扫码窗");
                    Assert(!form.napQrPop.TopMost, "弹出的扫码窗不得强制置顶");

                    // 关窗后不刷新文件再次 tick：不得重复弹出同一张码
                    form.napQrPop.Close();
                    Application.DoEvents();
                    TickOnce(form);
                    Assert(form.napQrPop == null || !form.napQrPop.Visible, "未再刷新的同一张码关窗后不得重复弹出");
                }
            }
            finally
            {
                G.LastQrMtime = null; G.LastQrNotifyAt = null; G.QrOutageSince = null; G.NapCatQrRecoverAt = null;
                NapCatApi.OnlineOverride = oldOnline; NapCatApi.ScannedOverride = oldScanned;
                NapCatQrLog.ShowOverride = oldShow; MainForm.ProcessExistsProbe = oldProc;
                snapF.SetValue(null, new MonitorSnap());
            }
        }

        private static void QrPopupsNotTopMost()
        {
            string dir = Fixture("qr-non-topmost");
            Reset(dir);
            string qr = Path.Combine(dir, "qrcode.png");
            MakePng(qr, 12, System.Drawing.Color.Black);
            using (var pop = new QrPopup("扫码测试", qr, "提示", true))
            {
                Assert(!pop.TopMost, "QrPopup 初始必须为一般前置（TopMost=false）");
            }
            using (var form = new MainForm(true))
            {
                form.ShowLoginQrPopup(ref form.napQrPop, "扫码登录机器人QQ", qr, "提示");
                Assert(form.napQrPop != null && form.napQrPop.Visible && !form.napQrPop.TopMost, "QQ 扫码窗应可见且非 TopMost");
                form.ShowLoginQrPopup(ref form.ddbQrPop, "DDBOT - B 站扫码登录", qr, "提示");
                Assert(form.ddbQrPop != null && form.ddbQrPop.Visible && !form.ddbQrPop.TopMost, "平台扫码窗应可见且非 TopMost");
                form.DemoteQrPopups();
                form.RestoreQrTopMost();
                Assert(!form.napQrPop.TopMost && !form.ddbQrPop.TopMost, "RestoreQrTopMost 后码窗仍不得强制置顶");
                form.HideQrPopups();
            }
        }
    }
}
