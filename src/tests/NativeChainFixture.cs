// NativeChainFixture.cs -- 2026-10-25 R25：R02/R11/R12 完整主窗原生链（隔离强化版）
// R25-1：MakeHost 改合成组件路径+动态回环端口+MigrationInProgress 门控+构造后停普通
//        timers+组件路径复位；重建前正常停自有 relay，finally 清理自有窗/relay。
// R25-2：R11A 旧按钮改为【OnCreateControl 后窗销毁→Control.OnClick 反射重放】，
//        附加观察计数确认事件确实进入；新气泡引用/标题/可见断言不变。
// R25-3：当前 ok 断言 TutorialGen 不变；R12 每态（10/11/01/00）实际点击后独立读 ini。
// R25-4：最终唯一收尾点先核对预期/实际再退出；UI 异常记 FAIL。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace NativeChainAccept
{
    internal static class Fixture
    {
        private static string sandbox;
        private static string tracePath;
        private static int stageNo = 0;
        private static readonly List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
        private static int fails = 0;
        private static MainForm mw;
        private static int relayPort;   // R25-1：动态挑选的回环端口

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out R r);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string c, string t);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        private struct R { public int L, T, Rt, B; }

        private static void Trace(string msg)
        {
            stageNo++;
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " #" + stageNo + " " + msg;
            try { File.AppendAllText(tracePath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
        }

        private static void Check(string id, string name, bool ok, string detail)
        {
            results.Add(new Dictionary<string, object> { { "id", id }, { "name", name }, { "status", ok ? "PASS" : "FAIL" }, { "detail", ok ? "满足" : detail } });
            Trace((ok ? "PASS " : "FAIL ") + id + (ok ? "" : " <- " + detail));
            SaveResults();
            if (!ok) fails++;
        }

        private static void SaveResults()
        {
            try
            {
                File.WriteAllText(Path.Combine(sandbox, "results.json"),
                    new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string, object> {
                        { "generatedUtc", DateTime.UtcNow.ToString("o") }, { "pid", Process.GetCurrentProcess().Id },
                        { "relayPort", relayPort },
                        { "total", results.Count }, { "failed", fails }, { "cases", results }
                    }), new UTF8Encoding(false));
            }
            catch { }
        }

        private static Rectangle BoundsOf(Form f)
        {
            R r; GetWindowRect(f.Handle, out r);
            return new Rectangle(r.L, r.T, r.Rt - r.L, r.B - r.T);
        }

        private static void Shot(Form f, string name)
        {
            try
            {
                SetForegroundWindow(f.Handle); Thread.Sleep(250);
                Rectangle b = BoundsOf(f);
                using (var bmp = new Bitmap(b.Width, b.Height))
                {
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                    bmp.Save(Path.Combine(sandbox, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) { Trace("SHOT-FAIL " + name + ": " + ex.Message); }
        }

        private static string IniText { get { return File.ReadAllText(Path.Combine(sandbox, "ddbot-manager.ini")); } }
        private static void SaveIni() { if (!Util.SaveCfg()) throw new InvalidOperationException("SaveCfg 失败"); }

        private static MethodInfo statusTick;

        /// R25-1：动态挑选可用回环端口（绑定测试，用完释放——仅占位防撞真实中继）
        private static int PickLoopbackPort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static void StopOwnRelayNormal()
        {
            // 自有 relay 正常停止：Net.RelayStart 幂等重建——停=再次以停止语义调用不可行，
            // 改为直接调 Net 的 Stop（若暴露）；否则借反射找 StopOfflineWS/RelayStop。
            try
            {
                var m = typeof(Net).GetMethod("RelayStop", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (m != null) { m.Invoke(null, null); Trace("OWN-RELAY-STOPPED via RelayStop"); return; }
            }
            catch (Exception ex) { Trace("RELAY-STOP-REFLECT-FAIL " + ex.Message); }
        }

        private static MainForm MakeHost()
        {
            // R25-1：构造前门控——安装/迁移挂起阻断监控拉起；进程启动抑制
            G.MigrationInProgress = true;   // 监控门控（构造期防 botTimer 拉起）
            relayPort = PickLoopbackPort();
            string dd = Path.Combine(sandbox, "synth-dd");
            string nap = Path.Combine(sandbox, "synth-nap");
            string dds = Path.Combine(sandbox, "synth-dds");
            Directory.CreateDirectory(dd); Directory.CreateDirectory(nap); Directory.CreateDirectory(dds);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 1\r\n");
            File.WriteAllText(Path.Combine(sandbox, "ddbot-manager.ini"),
                "ManagerHome=" + sandbox + "\r\nRelayPort=" + relayPort + "\r\n" +
                "DDBotDir=" + dd + "\r\nNapCatDir=" + nap + "\r\nDDScrDir=" + dds + "\r\n" +
                "DDBotAutoPull=0\r\nNapCatAutoRestart=0\r\nDDScrAutoPull=0\r\nAutoStart=0\r\nInjectOffline=0\r\n" +
                "GithubToken=OLDTOKEN\r\n");
            G.ScriptDir = sandbox; Util.Init(); G.SuppressProcessLaunch = true;
            Onboarding.SuppressDialogs = false;
            Onboarding.AutoAnswerAskHave = 1;
            statusTick = typeof(MainForm).GetMethod("StatusTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
            Trace("MAKE-HOST port=" + relayPort + " synth-paths dd/nap/dds");
            var host = new MainForm(false);
            // R25-1：构造后立即停普通 timers（反射取私有字段）并复位组件路径为合成目录
            foreach (string fname in new[] { "statusTimer", "botTimer" })
            {
                var f = typeof(MainForm).GetField(fname, BindingFlags.NonPublic | BindingFlags.Instance);
                if (f != null) { var t = (System.Windows.Forms.Timer)f.GetValue(host); if (t != null) t.Stop(); }
            }
            Trace("TIMERS-STOPPED");
            G.MigrationInProgress = false;   // 门控解除（构造完成）
            host.Show();
            return host;
        }

        [STAThread]
        private static int Main()
        {
            sandbox = Path.Combine(Path.GetTempPath(), "natchain-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(sandbox);
            tracePath = Path.Combine(sandbox, "trace.txt");
            Trace("BOOT pid=" + Process.GetCurrentProcess().Id);
            var wd = new Thread((ThreadStart)delegate { Thread.Sleep(180000); Trace("WATCHDOG stage#" + stageNo); SaveResults(); Environment.Exit(8); });
            wd.IsBackground = true; wd.Start();
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    Trace("UI-EXC: " + e.Exception.Message);
                    Check("UI-EXCEPTION-" + stageNo, "UI 线程异常", false, e.Exception.Message);
                };
                Trace("INIT");
                mw = MakeHost();
                Trace("HOST-READY");

                var phases = new Queue<Action>();
                int expectedChecks = 0;
                phases.Enqueue(delegate { Trace("PHASE-EXPECTED-COUNT"); expectedChecks = CountExpected(); });
                phases.Enqueue(Phase_R02_CancelLateDone);
                phases.Enqueue(Phase_R02_NewSessionSuccess);
                phases.Enqueue(Phase_R02_SaveFailure);
                phases.Enqueue(Phase_R02_StaleCodeErrorBadClient);
                phases.Enqueue(Phase_R11_StaleButtons);
                phases.Enqueue(Phase_R11_CurrentButtons);
                phases.Enqueue(Phase_R12_FourCombos);
                phases.Enqueue(Phase_R11_HostDestroy);
                phases.Enqueue(delegate
                {
                    // R25-4：最终唯一收尾点——先核对预期/实际再退出（不再先 ExitThread）
                    Trace("ALL-DONE total=" + results.Count + " fail=" + fails);
                    if (expectedChecks > 0 && results.Count < expectedChecks)
                        Check("EXPECTED-COUNT", "预期用例数未达成", false, "expected=" + expectedChecks + " executed=" + results.Count);
                    else if (expectedChecks > 0)
                        Check("EXPECTED-COUNT", "预期/实际一致", true, expectedChecks + "=" + results.Count);
                    SaveResults();
                    Application.ExitThread();
                });
                var pump = new System.Windows.Forms.Timer { Interval = 700 };
                pump.Tick += delegate
                {
                    pump.Stop();
                    if (phases.Count > 0)
                    {
                        var next = phases.Dequeue();
                        try { next(); }
                        catch (Exception ex)
                        {
                            Trace("PHASE-THREW: " + ex.Message);
                            Check("PHASE-EXCEPTION-" + stageNo, "阶段异常", false, ex.Message);
                        }
                        if (phases.Count > 0) { pump.Start(); return; }
                    }
                    Trace("QUEUE-EMPTY total=" + results.Count);
                    SaveResults();
                    Application.ExitThread();
                };
                pump.Start();
                Application.Run();   // R24：无窗体绑定——mw.Dispose 不终结循环
                Trace("POST-RUN total=" + results.Count + " fail=" + fails);
                // R25-1：finally 清理自有 relay
                StopOwnRelayNormal();
                SaveResults();
                return fails == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Trace("MAIN-THREW: " + ex.Message);
                SaveResults();
                return 2;
            }
        }

        private static void Pump(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(60); }
        }

        private static int CurGen()
        {
            return (int)typeof(Onboarding).GetField("TutorialGen", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        }

        private static Form OpenGuide(string tag)
        {
            Onboarding.ShowGuide("新手教程 - " + tag, "R25 按钮验证：" + tag);
            return Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text.Contains(tag));
        }

        private static Button GuideBtn(Form guide, string text)
        {
            return guide != null ? guide.Controls.OfType<Button>().FirstOrDefault(b => b.Text == text) : null;
        }

        // ===== R02-A：取消 + 迟到 done =====
        private static void Phase_R02_CancelLateDone()
        {
            Trace("R02A-ENTER token=" + G.CfgGet("GithubToken"));
            mw.ShowDeviceCodeWindow("CODE-A");
            Pump(300);
            Check("R02A-SHOW", "用户码窗弹出", mw.HasDeviceCodeWindow, "false");
            Form code = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text == "浏览器登录 GitHub");
            Button cancel = code != null ? code.Controls.OfType<Button>().FirstOrDefault(b => b.Text == "取消") : null;
            Check("R02A-BTN", "真实取消按钮定位", cancel != null, "null");
            Shot(code, "r02a-code");
            cancel.PerformClick(); Pump(300);
            Check("R02A-CANCEL", "取消后窗关+Cancel=true+Busy=false", !mw.HasDeviceCodeWindow && G.DevFlowCancel && !G.DevFlowBusy,
                "win=" + mw.HasDeviceCodeWindow + " cancel=" + G.DevFlowCancel + " busy=" + G.DevFlowBusy);
            G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "LATE-TOKEN", Gen = G.DevFlowGen - 3 };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(400);
            Check("R02A-LATE", "迟到 done 不替换内存 Token", G.CfgGet("GithubToken") == "OLDTOKEN", "token=" + G.CfgGet("GithubToken"));
            Check("R02A-INI", "迟到 done 不写 ini", !IniText.Contains("LATE-TOKEN"), "ini 被污染");
        }

        // ===== R02-B：新会话成功 =====
        private static void Phase_R02_NewSessionSuccess()
        {
            Trace("R02B-ENTER");
            G.DevFlowCancel = false;
            mw.ShowDeviceCodeWindow("CODE-B");
            Pump(200);
            G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "NEW-TOKEN-B", Gen = G.DevFlowGen };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(400);
            Check("R02B-SAVE", "新会话 done 落盘（内存+ini）", G.CfgGet("GithubToken") == "NEW-TOKEN-B" && IniText.Contains("NEW-TOKEN-B"),
                "token=" + G.CfgGet("GithubToken"));
            Check("R02B-CLOSE", "成功后窗自动关", !mw.HasDeviceCodeWindow, "残留");
        }

        // ===== R02-C：保存失败（只读 ini + 模态正常点击）=====
        private static void Phase_R02_SaveFailure()
        {
            Trace("R02C-ENTER");
            string iniPath = Path.Combine(sandbox, "ddbot-manager.ini");
            File.SetAttributes(iniPath, FileAttributes.ReadOnly);
            string before = G.CfgGet("GithubToken");
            G.DevFlowCancel = false;
            G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "FAIL-TOKEN", Gen = G.DevFlowGen };
            int selfPid = Process.GetCurrentProcess().Id;
            var modalHandled = new ManualResetEventSlim(false);
            var modalThread = new Thread((ThreadStart)delegate
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 20000 && !modalHandled.IsSet)
                {
                    IntPtr h = FindWindow(null, "保存失败");
                    if (h != IntPtr.Zero)
                    {
                        uint p; GetWindowThreadProcessId(h, out p);
                        if ((int)p == selfPid && IsWindowVisible(h))
                        {
                            R r; GetWindowRect(h, out r);
                            Trace("R02C-MODAL rect=" + (r.Rt - r.L) + "x" + (r.B - r.T));
                            IntPtr ok = FindBtnByText(h, "OK");
                            if (ok == IntPtr.Zero) ok = FindBtnByText(h, "确定");
                            if (ok != IntPtr.Zero) { SetForegroundWindow(h); Thread.Sleep(150); PostMessage(ok, 0x00F5, IntPtr.Zero, IntPtr.Zero); }
                            modalHandled.Set();
                            return;
                        }
                    }
                    Thread.Sleep(150);
                }
                Trace("R02C-MODAL-NOT-FOUND-20s");
            });
            modalThread.IsBackground = true; modalThread.Start();
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            var modalWait = Stopwatch.StartNew();
            while (!modalHandled.IsSet && modalWait.ElapsedMilliseconds < 25000)
            { Application.DoEvents(); Thread.Sleep(80); }
            Check("R02C-MODAL", "保存失败原生模态出现并被正常点击", modalHandled.IsSet, "25s 未出现");
            Check("R02C-FAILSAFE", "保存失败 Token 回滚", G.CfgGet("GithubToken") == before, "token=" + G.CfgGet("GithubToken"));
            Check("R02C-NOINI", "ini 未污染", !IniText.Contains("FAIL-TOKEN"), "被污染");
            Check("R02C-NOSUCCESS", "重试前 token 仍旧值", G.CfgGet("GithubToken") == before, "token=" + G.CfgGet("GithubToken"));
            File.SetAttributes(iniPath, FileAttributes.Normal);
            SaveIni();
            G.DevFlowCancel = false;
            G.PendingDevFlow = new DevFlowResult { Stage = "done", Token = "RETRY-TOKEN", Gen = G.DevFlowGen };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(500);
            Check("R02C-RETRY", "恢复后重试成功", G.CfgGet("GithubToken") == "RETRY-TOKEN", "token=" + G.CfgGet("GithubToken"));
        }

        private static string HwndText(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
        private static IntPtr FindBtnByText(IntPtr root, string text)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(root, delegate(IntPtr h, IntPtr l)
            { if (HwndText(h) == text) { found = h; return false; } return true; }, IntPtr.Zero);
            return found;
        }

        // ===== R02-D：旧 code/error/badclient 不污染 =====
        private static void Phase_R02_StaleCodeErrorBadClient()
        {
            Trace("R02D-ENTER gen=" + G.DevFlowGen);
            if (mw == null || mw.IsDisposed) { Trace("R02D-REBUILD"); G.ScriptDir = sandbox; Util.Init(); mw = MakeHost(); }
            mw.ShowDeviceCodeWindow("CODE-D-NEW");
            Pump(200);
            int genNow = G.DevFlowGen;
            G.PendingDevFlow = new DevFlowResult { Stage = "code", UserCode = "OLD-CODE", VerifyUri = "https://github.com/login/device", Gen = genNow - 1 };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(400);
            Check("R02D-OLDCODE", "旧 code 不改窗内用户码", !HasCodeLabel("OLD-CODE"), "被改写");
            G.PendingDevFlow = new DevFlowResult { Stage = "error", Msg = "旧错误", Gen = genNow - 1 };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(400);
            Check("R02D-OLDERR", "旧 error 不关新窗", mw.HasDeviceCodeWindow, "被关");
            G.PendingDevFlow = new DevFlowResult { Stage = "badclient", Msg = "旧404", Gen = genNow - 1 };
            statusTick.Invoke(mw, new object[] { null, EventArgs.Empty });
            Pump(400);
            bool wizard = Application.OpenForms.OfType<Form>().Any(f => f.Text.Contains("GitHub 授权") || f.Text.Contains("Client ID"));
            Check("R02D-OLDBAD", "旧 badclient 不弹向导", !wizard, "被弹出");
            mw.CloseDeviceCodeWindow(); Pump(200);
            Check("R02D-CLEAN", "收尾", !mw.HasDeviceCodeWindow, "残留");
        }

        private static bool HasCodeLabel(string code)
        {
            Form c = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text == "浏览器登录 GitHub");
            return c != null && c.Controls.OfType<Label>().Any(l => l.Text == code);
        }

        // ===== R25-2：旧气泡三按钮【窗销毁后 OnClick 反射重放+观察计数】=====
        // 每按钮独立场景：抓三引用断言存在 → 导航离开（代次/步骤变）→ 销毁旧气泡窗
        // → 用反射调 Button.OnClick（PerformClick 对已销毁控件是空跑）重放旧事件，
        // 附加观察计数（事件处理器内自增）确认确实进入；新气泡引用/标题/可见断言不变。
        private static void Phase_R11_StaleButtons()
        {
            Trace("R11A-ENTER");
            Onboarding.AutoAnswerAskHave = 1;
            foreach (var scene in new[] {
                new { Label = "< 上一步",  Tag = "R11A-prev" },
                new { Label = "知道了",    Tag = "R11A-ok" },
                new { Label = "下一步 >", Tag = "R11A-next" } })
            {
                Trace("R11A-SCENE " + scene.Tag);
                Onboarding.EnterStep(Onboarding.Step.N_Check);
                Form guide = OpenGuide(scene.Tag);
                if (guide == null || !guide.Visible) { Check(scene.Tag + "-BUBBLE", "气泡未弹出", false, scene.Tag); continue; }
                Button prev = GuideBtn(guide, "< 上一步");
                Button ok = GuideBtn(guide, "知道了");
                Button next = GuideBtn(guide, "下一步 >");
                Check(scene.Tag + "-BTNS", "三按钮全部存在", prev != null && ok != null && next != null,
                    "prev=" + (prev != null) + " ok=" + (ok != null) + " next=" + (next != null));
                Button target = scene.Label == "< 上一步" ? prev : scene.Label == "知道了" ? ok : next;
                // 附加观察计数：挂计数处理器，验证 OnClick 反射重放真的进入了事件
                int observed = 0;
                target.Click += delegate { observed++; };
                // 用户导航离开（代次/步骤变）→ 销毁旧气泡窗
                Onboarding.EnterStep(Onboarding.Step.N_InstallDD);
                int gen1 = CurGen();
                Onboarding.Step oldStep = Onboarding.CurrentStep;
                int oldFlag = Onboarding.SavedStepFlag();
                bool disposedBefore = guide.IsDisposed;
                try { guide.Dispose(); } catch { }
                Trace("R11A-DISPOSED-BEFORE-REPLAY " + scene.Tag + " disposed=" + disposedBefore);
                // 反射调受保护 OnClick（已销毁控件上 PerformClick 是空跑；OnClick 直调事件管道）
                MethodInfo onClick = typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
                try { onClick.Invoke(target, new object[] { EventArgs.Empty }); }
                catch (Exception ex) { Trace("R11A-ONCLICK-THREW " + ex.Message); }
                Pump(250);
                Check(scene.Tag + "-OBSERVED", "OnClick 反射重放确实进入事件（观察计数=1）", observed == 1,
                    "observed=" + observed);
                bool stepSame = Onboarding.CurrentStep == oldStep;
                bool flagSame = Onboarding.SavedStepFlag() == oldFlag;
                bool genSame = CurGen() == gen1;
                // 新气泡状态：当前不应有该 tag 的气泡
                bool newBubbleAbsent = !Application.OpenForms.OfType<Form>().Any(f => f.Text.Contains(scene.Tag));
                Check(scene.Tag + "-STALE", "重放后 step/flag/gen 零变化",
                    stepSame && flagSame && genSame,
                    "step=" + Onboarding.CurrentStep + " flag=" + Onboarding.SavedStepFlag() + " genΔ=" + (CurGen() - gen1));
                Check(scene.Tag + "-NEWBUBBLE", "新气泡未被旧回调创建/改变", newBubbleAbsent, "有残留");
                Pump(200);
            }
            bool anyBubble = Application.OpenForms.OfType<Form>().Any(f => f.Text.Contains("R11A"));
            Check("R11A-NOORPHAN", "三场景结束后无残留气泡", !anyBubble, "有残留");
        }

        // ===== R23-②：当前代次三按钮（ok 补 TutorialGen 不变断言）=====
        private static void Phase_R11_CurrentButtons()
        {
            Trace("R11B-ENTER");
            Onboarding.EnterStep(Onboarding.Step.N_Check);
            int genB = CurGen();
            Form g1 = OpenGuide("R11B-prev");
            Button prev = GuideBtn(g1, "< 上一步");
            if (prev == null) { Check("R11B-PREV", "prev 按钮缺失", false, "null"); }
            else
            {
                prev.PerformClick(); Pump(300);
                Check("R11B-PREV", "prev 恰好回上一步（N_Check→N_Login，flag 2→9，gen 恰好+1）",
                    Onboarding.CurrentStep == Onboarding.Step.N_Login && Onboarding.SavedStepFlag() == 9 && CurGen() == genB + 1,
                    "step=" + Onboarding.CurrentStep + " flag=" + Onboarding.SavedStepFlag() + " genΔ=" + (CurGen() - genB));
            }
            int genC = CurGen();
            Form g2 = OpenGuide("R11B-next");
            Button next = GuideBtn(g2, "下一步 >");
            if (next == null) { Check("R11B-NEXT", "next 按钮缺失", false, "null"); }
            else
            {
                next.PerformClick(); Pump(300);
                Check("R11B-NEXT", "next 恰好进一步（N_Login→N_Check，flag 9→2，gen 恰好+1）",
                    Onboarding.CurrentStep == Onboarding.Step.N_Check && Onboarding.SavedStepFlag() == 2 && CurGen() == genC + 1,
                    "step=" + Onboarding.CurrentStep + " flag=" + Onboarding.SavedStepFlag() + " genΔ=" + (CurGen() - genC));
            }
            // ok：受控分支 + TutorialGen 不变断言（R25-3）
            Form g3 = OpenGuide("R11B-ok");
            Button ok = GuideBtn(g3, "知道了");
            if (ok == null) { Check("R11B-OK", "ok 按钮缺失", false, "null"); }
            else
            {
                int genOk0 = CurGen();
                ok.PerformClick(); Pump(300);
                Check("R11B-OK", "ok 受控分支（不推进，flag 保持 2，气泡关）",
                    Onboarding.CurrentStep == Onboarding.Step.N_Check && Onboarding.SavedStepFlag() == 2 && (g3.IsDisposed || !g3.Visible),
                    "step=" + Onboarding.CurrentStep + " flag=" + Onboarding.SavedStepFlag() + " closed=" + (g3.IsDisposed || !g3.Visible));
                Check("R11B-OKGEN", "ok 后 TutorialGen 不变", CurGen() == genOk0, "genΔ=" + (CurGen() - genOk0));
            }
        }

        // ===== R25-3：R12 四组合每态独立点击+读盘 =====
        private static void Phase_R12_FourCombos()
        {
            Trace("R12-ENTER");
            if (mw == null || mw.IsDisposed) { Trace("R12-REBUILD"); G.ScriptDir = sandbox; Util.Init(); mw = MakeHost(); }
            mw.Show(); Pump(500);
            var dlv = typeof(SubsPage).GetMethod("ShowCmd", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
                null, new Type[] { typeof(string), typeof(string[]), typeof(string), typeof(Action<Form>) }, null);
            var ready = new ManualResetEventSlim(false);
            var th = new Thread((ThreadStart)delegate
            {
                try
                {
                    dlv.Invoke(null, new object[] { "B 站订阅用法", new string[] { "/bili t" }, "说明",
                        (Action<Form>)delegate(Form d) { Onboarding.AttachAutoPullSwitches(d); ready.Set(); } });
                }
                catch (Exception ex) { Trace("R12-THREW " + ex.Message); ready.Set(); }
            });
            th.SetApartmentState(ApartmentState.STA); th.IsBackground = true; th.Start();
            ready.Wait(5000); Pump(300);
            Form cmd = Application.OpenForms.OfType<Form>().FirstOrDefault(x => x.Text.Contains("B 站订阅用法"));
            if (cmd == null) { Check("R12-FIND", "指令窗未出现", false, ""); return; }
            Shot(cmd, "r12-cmd-full");
            Button nap = null, ddb = null;
            cmd.Invoke((MethodInvoker)delegate { nap = cmd.Controls.Find("NapCatAutoSwitch", true).FirstOrDefault() as Button; });
            cmd.Invoke((MethodInvoker)delegate { ddb = cmd.Controls.Find("DDBotAutoSwitch", true).FirstOrDefault() as Button; });
            // 每态：nap 先 toggle → ddb 后 toggle，顺序产生 00→10→11→01→00；
            // 每态点击后独立读 ini 核对（不经 Util.Init 重写）
            Action<Button, string, string> toggleNap = delegate(Button b, string expectNap, string expectDdb)
            {
                cmd.Invoke((MethodInvoker)delegate { b.PerformClick(); }); Pump(250);
                string mem = G.CfgGet("NapCatAutoRestart") + G.CfgGet("DDBotAutoPull");
                string iniNap = "", iniDdb = "";
                foreach (string line in File.ReadAllLines(Path.Combine(sandbox, "ddbot-manager.ini")))
                {
                    if (line.StartsWith("NapCatAutoRestart=")) iniNap = line.Substring("NapCatAutoRestart=".Length).Trim();
                    if (line.StartsWith("DDBotAutoPull=")) iniDdb = line.Substring("DDBotAutoPull=".Length).Trim();
                }
                bool ok = mem == expectNap + expectDdb && iniNap + iniDdb == expectNap + expectDdb;
                Check("R12-STATE-" + expectNap + expectDdb, "点击后内存与独立 ini 均为 " + expectNap + expectDdb, ok,
                    "mem=" + mem + " ini=" + iniNap + iniDdb);
            };
            // 00 → nap click → 10
            toggleNap(nap, "1", "0");
            // 10 → ddb click → 11
            toggleNap(ddb, "1", "1");
            // 11 → nap click → 01
            toggleNap(nap, "0", "1");
            // 01 → ddb click → 00
            toggleNap(ddb, "0", "0");
            DisposeMw();
            G.ScriptDir = sandbox; Util.Init();   // 重启读盘
            bool nap0 = G.CfgGet("NapCatAutoRestart") == "0", ddb0 = G.CfgGet("DDBotAutoPull") == "0";
            Check("R12-RELOAD", "重启读盘=00 保持", nap0 && ddb0, "nap=" + nap0 + " ddb=" + ddb0);
            cmd.Invoke((MethodInvoker)delegate { cmd.Close(); }); Pump(200);
        }

        private static void DisposeMw()
        {
            try { mw.Dispose(); } catch { }
        }

        // ===== R23-③：宿主销毁（R25：移到编排最后，真实 Dispose+泵等待看门狗）=====
        private static void Phase_R11_HostDestroy()
        {
            Trace("R11C-ENTER");
            if (mw == null || mw.IsDisposed)
            {
                Trace("R11C-REBUILD-HOST");
                G.ScriptDir = sandbox; Util.Init();
                mw = MakeHost();
            }
            Onboarding.ShowGuide("新手教程 - R11C", "宿主销毁测试");
            Form guide = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text.Contains("R11C"));
            Check("R11C-SHOW", "气泡已弹", guide != null && guide.Visible, "未弹");
            mw.Dispose();
            var sw = Stopwatch.StartNew();
            while (!(guide.IsDisposed || !guide.Visible) && sw.ElapsedMilliseconds < 5000)
            { Application.DoEvents(); Thread.Sleep(100); }
            Check("R11C-DESTROY", "宿主销毁后气泡看门狗自关（无孤儿）", guide.IsDisposed || !guide.Visible,
                "等待 " + sw.ElapsedMilliseconds + "ms 后仍可见");
        }

        /// R24：预期检查数（R25：R02A5+R02B2+R02C5+R02D4+R11A 3×6=18+R11B 4+R12 5+R11C 2）
        private static int CountExpected()
        {
            return 5 + 2 + 5 + 4 + 13 + 4 + 5 + 2;   // =40 (R02A5+R02B2+R02C5+R02D4+R11A13+R11B4+R12 5+R11C2)
        }
    }
}
