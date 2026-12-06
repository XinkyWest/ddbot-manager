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
    // QA 回归：BUG1（持续掉线邮件被 30m 冷却吞掉）/ BUG2（三平台换码旧图未清空）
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
            Run("AUTO-QRN-007", "登录成功分支清零QrOutageSince与全部冷却字段", LoginSuccessResetsOutage);
            Run("AUTO-QRCLR-001", "ClearQrImage只清UI不删二维码文件与SESSDATA凭证", QrClearSafety);
            Run("AUTO-QRCLR-002", "PollQr遇文件消失或0字节立即清空且稳定期不清空不删文件", QrPollExpiry);
            Run("AUTO-QRCLR-003", "RemoveStaleQrPng白名单只删指定png且凭证与登录态字节不变", StalePngWhitelistSafety);
            Run("AUTO-QRCLR-004", "BotTimerTick残留码清理：旧png删除、本轮有效png保留、凭证不变", StalePngCallSiteGuards);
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
            G.LastQrNotifyAt = null; G.LastNapCatNotify = null;
            Assert(G.NapCatQrRecoverAt == null, "G.NapCatQrRecoverAt 必须存在且新实例为 null");
            Assert(G.LastQrNotifyAt == null, "G.LastQrNotifyAt 必须存在且可空 DateTime");
            try
            {
                using (var form = new MainForm(true))
                {
                    MethodInfo send = QrScanMethod();
                    // 场景1：首次二维码变化（无历史发信）→ 必须发信并打时间戳
                    G.LastQrNotifyAt = null;
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt != null, "首次二维码变化必须发信并记录 LastQrNotifyAt");

                    // 场景2：距上次发信5分钟（<30m）、afterRecovery=false → 静默冷却，时间戳不变
                    DateTime mark = DateTime.Now.AddMinutes(-5);
                    G.LastQrNotifyAt = mark;
                    int before = LogCount("扫码通知冷却中");
                    send.Invoke(form, new object[] { false });
                    Assert(G.LastQrNotifyAt == mark, "普通二维码抖动必须被30m冷却吞掉（时间戳不得更新）");
                    Assert(LogCount("扫码通知冷却中") > before, "冷却跳过应记录日志");

                    // 场景3：同样距上次5分钟、afterRecovery=true → 绕过冷却立即发信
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
                    // 模拟 NapCatQrRecover 每约180s重启冷却到期后再次出码：每轮 afterRecovery=true
                    // 即使距上一封仅4分钟（远小于30m），每轮都必须发信
                    for (int round = 1; round <= 4; round++)
                    {
                        DateTime fourMinAgo = DateTime.Now.AddMinutes(-4);
                        G.LastQrNotifyAt = fourMinAgo;
                        send.Invoke(form, new object[] { true });
                        Assert(G.LastQrNotifyAt > fourMinAgo,
                            "第" + round + "轮持续掉线应发信，不得被30m冷却吞掉");
                    }
                    // 反向：若某轮恢复误判为 afterRecovery=false，则会被冷却吞掉（证明用例有区分力）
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
                    // 崩溃分支仍用独立15m冷却：5分钟内不得因扫码告警改动而误发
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
                    // 场景：上一轮自动重启设 NapCatQrRecoverAt=T0+180；随后人工重启只改 NapCatMuteUntil，
                    // 静默期内码变化不发信也不刷新该字段 → 人工重启结束后它仍是过期旧值。
                    G.NapCatQrRecoverAt = DateTime.Now.AddMinutes(-60);
                    bool afterRecovery = G.NapCatQrRecoverAt != null && DateTime.Now >= G.NapCatQrRecoverAt.Value;
                    Assert(afterRecovery, "过期60分钟的 NapCatQrRecoverAt 会被判定为 afterRecovery=true（边界风险确实存在）");

                    // 后果：距上次发信仅5分钟（<30m）仍绕过冷却，且标题落到【掉线·仍未恢复】
                    DateTime recent = DateTime.Now.AddMinutes(-5);
                    G.LastQrNotifyAt = recent;
                    CaptureNotifyTitle(() => send.Invoke(form, new object[] { afterRecovery }), "掉线·仍未恢复");
                    Assert(G.LastQrNotifyAt > recent, "过期值会绕过30m冷却（即便本应走首封）");

                    // 登录成功分支已把 NapCatQrRecoverAt 置 null（Main.cs 登录成功重置分支），此时不会误判
                    G.NapCatQrRecoverAt = null;
                    afterRecovery = G.NapCatQrRecoverAt != null && DateTime.Now >= G.NapCatQrRecoverAt.Value;
                    Assert(!afterRecovery, "登录成功重置 NapCatQrRecoverAt=null 后不得再误判 afterRecovery");
                    G.LastQrNotifyAt = recent;
                    int before = LogCount("扫码通知冷却中");
                    send.Invoke(form, new object[] { afterRecovery });
                    Assert(G.LastQrNotifyAt == recent && LogCount("扫码通知冷却中") > before,
                        "重置后应回到普通冷却路径，避免下一封被误标为【仍未恢复】");
                }
            }
            finally { G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null; }
        }

        private static void PrepareNapQrTick(string dir, string qr, DateTime fileMtime)
        {
            Reset(dir);
            G.CfgSet("QrNotifyCoolMin", "30");
            G.CfgSet("NapAutoRestart", "0"); G.CfgSet("NapCatAutoRestart", "0");
            G.CfgSet("InjectOffline", "0"); G.CfgSet("DDBotAutoPull", "0");
            G.CfgSet("DDScrDir", ""); G.CfgSet("QrPngPath", qr);
            G.NapCatMuteUntil = null; G.NapCatRecoverFail = 0;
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
            PrepareNapQrTick(dir, qr, DateTime.Now);
            try
            {
                // 本轮掉线已持续 35 分钟（>=30m 冷却），但 NapCatQrRecoverAt 未过期（为 null）：
                // 新增 OR 分支必须让 afterRecovery=true，发【掉线·仍未恢复】，不被 30m 冷却吞
                G.QrOutageSince = DateTime.Now.AddMinutes(-35);
                G.NapCatQrRecoverAt = null;
                G.LastQrNotifyAt = DateTime.Now.AddMinutes(-2);   // 正常会落入冷却
                DateTime processStart = System.Diagnostics.Process.GetCurrentProcess().StartTime;
                G.LastQrMtime = processStart.AddMinutes(-1);        // 让 mt > LastQrMtime 触发变化分支
                CaptureNotifyTitle(() =>
                {
                    using (var form = new MainForm(true)) TickOnce(form);
                }, "掉线·仍未恢复");

                // 反向对照：掉线仅 5 分钟、NapCatQrRecoverAt 为 null → 普通冷却静默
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
                FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
                snapF.SetValue(null, new MonitorSnap());
            }
        }

        private static void LoginSuccessResetsOutage()
        {
            string dir = Fixture("login-reset-outage");
            PrepareNapQrTick(dir, Path.Combine(dir, "no-qr-here.png"), DateTime.MinValue);
            try
            {
                using (var form = new MainForm(true))
                {
                    FieldInfo popF = typeof(MainForm).GetField("NapQrPopMtime", BindingFlags.NonPublic | BindingFlags.Instance);
                    popF.SetValue(form, (DateTime?)DateTime.Now.AddMinutes(-10));  // 本轮曾弹过码
                    G.QrOutageSince = DateTime.Now.AddMinutes(-40);
                    G.LastQrNotifyAt = DateTime.Now.AddMinutes(-2);
                    G.LastNapCatNotify = DateTime.Now.AddMinutes(-2);
                    G.NapCatQrRecoverAt = DateTime.Now.AddMinutes(-30);
                    G.NapCatRecoverAt = DateTime.Now.AddMinutes(-30);
                    G.NapCatRecoverFail = 3;
                    TickOnce(form);
                    Assert(G.QrOutageSince == null, "登录成功必须清零 QrOutageSince");
                    Assert(G.LastQrNotifyAt == null && G.LastNapCatNotify == null, "登录成功必须清零两个通知冷却");
                    Assert(G.NapCatQrRecoverAt == null && G.NapCatRecoverAt == null && G.NapCatRecoverFail == 0,
                        "登录成功必须清零重启计数与重启冷却");
                    Assert((DateTime?)popF.GetValue(form) == null, "登录成功必须清零 NapQrPopMtime");
                }
            }
            finally
            {
                G.LastQrNotifyAt = null; G.LastNapCatNotify = null; G.QrOutageSince = null;
                G.NapCatQrRecoverAt = null; G.NapCatRecoverAt = null; G.NapCatRecoverFail = 0;
                FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
                snapF.SetValue(null, new MonitorSnap());
            }
        }

        // 通过本地 TCP 中继捕获 SendNotifyAsync 真实投递的标题，验证两种告警文案严格区分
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
                    // afterRecovery 场景：即使刚发过信，也必须投递【掉线·仍未恢复】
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

        private static void ClearQrSafetyCheck(QrPopup pop, string yaml, string yamlBefore, string qr, PictureBox pic)
        {
            FieldInfo f = typeof(QrPopup).GetField("poll", BindingFlags.NonPublic | BindingFlags.Instance);
            ((Timer)f.GetValue(pop)).Stop();   // 冻结自动轮询，断言完全确定
            MethodInfo clear = typeof(QrPopup).GetMethod("ClearQrImage");
            Assert(clear != null, "ClearQrImage 公开方法缺失");
            clear.Invoke(pop, new object[] { "旧二维码已失效，正在获取新码…" });
            Assert(pic.Image == null, "ClearQrImage 后旧图必须立即消失（白底）");
            Assert(File.Exists(qr), "ClearQrImage 绝不能删除二维码文件");
            Assert(File.ReadAllText(yaml) == yamlBefore, "ClearQrImage 绝不能改动 application.yaml 中的 SESSDATA/bili_jct/SUB 凭证");
            Assert(UiTree(pop).OfType<Label>().Any(l => l.Text.Contains("失效")), "状态文案应提示旧码失效");
        }

        private static void AssertBytesUnchanged(string path, byte[] baseline, string reason)
        {
            Assert(File.Exists(path), reason + "（文件被删除）");
            byte[] now = File.ReadAllBytes(path);
            Assert(now.Length == baseline.Length, reason + "（长度变化）");
            for (int i = 0; i < baseline.Length; i++)
                Assert(now[i] == baseline[i], reason + "（字节" + i + "变化）");
        }

        private static void StalePngWhitelistSafety()
        {
            string dir = Fixture("stale-png-whitelist");
            Reset(dir);
            string yaml = Path.Combine(dir, "application.yaml");
            string device = Path.Combine(dir, "device.json");
            string token = Path.Combine(dir, "session.token");
            string config = Path.Combine(dir, "config.json");
            byte[] yamlB = System.Text.Encoding.UTF8.GetBytes("bilibili:\r\n  SESSDATA: keep-session\r\n  bili_jct: keep-csrf\r\nweibo:\r\n  SUB: keep-sub\r\n  SESSDATA: keep-weibo\r\n");
            byte[] deviceB = System.Text.Encoding.UTF8.GetBytes("{\"uin\":\"12345\",\"loginState\":\"keep\"}");
            byte[] tokenB = System.Text.Encoding.UTF8.GetBytes("session-token-must-keep");
            byte[] configB = System.Text.Encoding.UTF8.GetBytes("{\"keep\":true}");
            File.WriteAllBytes(yaml, yamlB); File.WriteAllBytes(device, deviceB);
            File.WriteAllBytes(token, tokenB); File.WriteAllBytes(config, configB);

            MethodInfo m = typeof(MainForm).GetMethod("RemoveStaleQrPng", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(m != null, "RemoveStaleQrPng(string,string) 缺失");

            // ① 白名单内两种 png 被删除
            foreach (string name in new[] { "qrcode.png", "weibo_debug.png" })
            {
                string p = Path.Combine(dir, name);
                MakePng(p, 12, System.Drawing.Color.Red);
                File.SetLastWriteTime(p, DateTime.Now.AddDays(-10));
                m.Invoke(null, new object[] { p, "测试" });
                Assert(!File.Exists(p), "白名单残留 png 应被删除: " + name);
            }
            // ② 同目录凭证与登录态字节完全不变
            AssertBytesUnchanged(yaml, yamlB, "application.yaml 的 SESSDATA/bili_jct/SUB 不得改变");
            AssertBytesUnchanged(device, deviceB, "device.json QQ 登录态不得改变");
            AssertBytesUnchanged(token, tokenB, "session.token 不得删除");
            AssertBytesUnchanged(config, configB, "config.json 不得删除");

            // ④ 文件名不在白名单：即使 mtime 极旧也绝不删除
            foreach (string name in new[] { "QRCode.png.bak", "qrcode.PNG.tmp", "session.token", "config.json", "application.yaml", "device.json" })
            {
                string p = Path.Combine(dir, name);
                if (!File.Exists(p)) File.WriteAllBytes(p, System.Text.Encoding.UTF8.GetBytes("keep-" + name));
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

        private static void StalePngCallSiteGuards()
        {
            string dir = Fixture("stale-png-callsite");
            Reset(dir);
            string yaml = Path.Combine(dir, "application.yaml");
            string device = Path.Combine(dir, "device.json");
            byte[] yamlB = System.Text.Encoding.UTF8.GetBytes("bilibili:\r\n  SESSDATA: keep-session\r\n  bili_jct: keep-csrf\r\nweibo:\r\n  SUB: keep-sub\r\n");
            byte[] deviceB = System.Text.Encoding.UTF8.GetBytes("{\"uin\":\"12345\",\"loginState\":\"keep\"}");
            File.WriteAllBytes(yaml, yamlB); File.WriteAllBytes(device, deviceB);
            G.CfgSet("DDBotDir", dir);
            G.CfgSet("DDBotAutoPull", "0");
            G.CfgSet("DDScrDir", "");
            G.CfgSet("QrPngPath", Path.Combine(dir, "qq-qrcode.png"));   // 非白名单名 → QQ 残留清理也不得删
            G.DDBotExe = "regression"; G.DDBotExeName = "RegressionTests"; // 让 GetProcessesByName 命中测试进程自身
            G.MigrationInProgress = false;

            FieldInfo snapF = typeof(MainForm).GetField("snap", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo wasF = typeof(MainForm).GetField("NapCatWasRunning", BindingFlags.NonPublic | BindingFlags.Static);
            object oldSnap = snapF.GetValue(null); object oldWas = wasF.GetValue(null);
            string oldExeName = G.DDBotExeName;
            try
            {
                // A) 残留 png（mtime 远早于进程启动）→ 清理；凭证/登录态字节不变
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

                // B) 本轮有效 png（mtime 晚于进程启动）→ 绝不删除
                string freshBili = Path.Combine(dir, "qrcode.png");
                string freshWeibo = Path.Combine(dir, "weibo_debug.png");
                MakePng(freshBili, 12, System.Drawing.Color.Blue);
                MakePng(freshWeibo, 12, System.Drawing.Color.Green);
                File.SetLastWriteTime(freshBili, DateTime.Now);
                File.SetLastWriteTime(freshWeibo, DateTime.Now);
                using (var form = new MainForm(true))
                {
                    // 抑制弹窗：把"已弹过窗的码"设为未来时间，避免 fresh 分支打开扫码窗干扰后续用例
                    FieldInfo biliMtime = typeof(MainForm).GetField("DDBotQrPopMtime", BindingFlags.NonPublic | BindingFlags.Instance);
                    FieldInfo weiboMtime = typeof(MainForm).GetField("LastWeiboQrMtime", BindingFlags.NonPublic | BindingFlags.Instance);
                    biliMtime.SetValue(form, (DateTime?)DateTime.Now.AddDays(1));
                    weiboMtime.SetValue(form, (DateTime?)DateTime.Now.AddDays(1));
                    TickOnce(form);
                    FieldInfo popF = typeof(MainForm).GetField("ddbQrPop", BindingFlags.NonPublic | BindingFlags.Instance);
                    QrPopup opened = popF.GetValue(form) as QrPopup;
                    if (opened != null && !opened.IsDisposed) opened.Close();
                }
                Assert(File.Exists(freshBili), "本轮有效 B站二维码不得被删除");
                Assert(File.Exists(freshWeibo), "本轮有效微博二维码不得被删除");
                AssertBytesUnchanged(yaml, yamlB, "fresh 场景也不得改动 application.yaml");
                AssertBytesUnchanged(device, deviceB, "fresh 场景也不得改动 device.json");
            }
            finally
            {
                snapF.SetValue(null, oldSnap); wasF.SetValue(null, oldWas);
                G.DDBotExeName = oldExeName;
                G.LastQrNotifyAt = null; G.NapCatQrRecoverAt = null;
            }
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
                ClearQrSafetyCheck(pop, yaml, yamlBefore, qr, pic);
                pop.Close();
            }
            // 新码生成后按指纹自动重新加载（先清后显示）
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

                // 反向用例：文件存在、指纹不变、未 Scanned → 稳定期不清空、不删文件、不误判成功
                InvokePoll(pop); InvokePoll(pop); InvokePoll(pop);
                Assert(pic.Image != null, "有效码稳定期不得清空显示");
                Assert(File.Exists(qr), "有效码稳定期不得删除二维码文件");
                Assert(!pop.Scanned, "有效码稳定期不得误判扫码成功");

                // 场景：外部删除码文件 → 下一次轮询立即清空旧图
                File.Delete(qr);
                InvokePoll(pop);
                Assert(pic.Image == null, "文件消失后 PollQr 必须立即清空旧图");

                // 场景：写 0 字节 → 下一次轮询立即清空旧图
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
    }
}
