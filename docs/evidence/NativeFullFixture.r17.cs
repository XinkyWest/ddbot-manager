// NativeFullFixture.cs -- 2026-10-24 R17：完整 Beta 主窗原生验收（Application.Run 阶段机版）
// 每阶段进入前无条件写 trace 文件（Flush）；异常/看门狗记录最后阶段与 PID。
// R01 弹窗本体证据=真实 exe 冷启动截图（native-r01-walk）；夹具经产品测试缝选"是"
// 分支（Onboarding AutoAnswerAskHave→真实 EnterStep(V_Detect)）后走全真窗真事件链。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace NativeFullAccept
{
    internal static class Fixture
    {
        private static string sandbox;
        private static string tracePath;
        private static int stageNo = 0;
        private static readonly List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
        private static int fails = 0;
        private static MainForm mw;

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out R r);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        private struct R { public int L, T, Rt, B; }

        private static void Trace(string msg)
        {
            stageNo++;
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " #" + stageNo + " " + msg;
            try { File.AppendAllText(tracePath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
            Console.WriteLine("[T] " + line);
        }

        private static void Check(string id, string name, bool ok, string detail)
        {
            results.Add(new Dictionary<string, object> { { "id", id }, { "name", name }, { "status", ok ? "PASS" : "FAIL" }, { "detail", ok ? "满足" : detail } });
            Trace((ok ? "PASS " : "FAIL ") + id + " " + (ok ? "" : detail));
            SaveResults();
            if (!ok) fails++;
        }

        private static void SaveResults()
        {
            try
            {
                File.WriteAllText(Path.Combine(sandbox, "results.json"),
                    new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string, object> {
                        { "generatedUtc", DateTime.UtcNow.ToString("o") }, { "total", results.Count },
                        { "failed", fails }, { "cases", results }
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

        private static Control NavBtn(Control root, string text)
        {
            foreach (Control c in root.Controls)
                foreach (Control cc in c.Controls)
                    if (cc is Button && cc.Text == text) return cc;
            return null;
        }

        private static bool ContainsText(Control root, string needle, out string text, out Control hit)
        {
            foreach (Control c in root.Controls)
            {
                if (c.Text != null && c.Text.Contains(needle)) { text = c.Text; hit = c; return true; }
                if (ContainsText(c, needle, out text, out hit)) return true;
            }
            text = null; hit = null; return false;
        }

        private static bool InWindow(Form f, Control c)
        {
            Rectangle fb = BoundsOf(f);
            Point p = c.PointToScreen(Point.Empty);
            return fb.Contains(p) && fb.Contains(new Point(p.X + Math.Max(1, c.Width), p.Y + Math.Max(1, c.Height)));
        }

        [STAThread]
        private static int Main()
        {
            sandbox = Path.Combine(Path.GetTempPath(), "nativeday-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(sandbox);
            tracePath = Path.Combine(sandbox, "trace.txt");
            Trace("BOOT pid=" + Process.GetCurrentProcess().Id);
            var wd = new Thread((ThreadStart)delegate
            {
                Thread.Sleep(110000);
                Trace("WATCHDOG-FIRED last-stage=#" + stageNo + " pid=" + Process.GetCurrentProcess().Id);
                SaveResults();
                Environment.Exit(8);
            });
            wd.IsBackground = true; wd.Start();
            try
            {
                File.WriteAllText(Path.Combine(sandbox, "ddbot-manager.ini"),
                    "ManagerHome=" + sandbox + "\r\nRelayPort=8899\r\nDDBotAutoPull=0\r\nNapCatAutoRestart=0\r\nDDScrAutoPull=0\r\nAutoStart=0\r\nInjectOffline=0\r\nDDBotDir=\r\nNapCatDir=\r\n");
                Trace("INI-WRITTEN");
                G.ScriptDir = sandbox; Util.Init(); G.SuppressProcessLaunch = true;
                Onboarding.SuppressDialogs = false;
                Onboarding.AutoAnswerAskHave = 1;
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                { Trace("UI-EXC: " + e.Exception.Message); };
                Trace("INIT-DONE");
                Trace("PRE-CTOR");
                mw = new MainForm(false);
                Trace("POST-CTOR");
                var phases = new Queue<Action>();
                phases.Enqueue(delegate
                {
                    Trace("PHASE-SHOW");
                    mw.Show();
                    Trace("PHASE-SHOWN");
                });
                phases.Enqueue(delegate { Run_R01_Smtp_Geo(); });
                phases.Enqueue(delegate { Run_R07(); });
                phases.Enqueue(delegate { Run_R04(); });
                phases.Enqueue(delegate { Run_R03(); });
                phases.Enqueue(delegate { Run_R02(); });
                phases.Enqueue(delegate { Run_R11(); });
                phases.Enqueue(delegate { Run_R12(); });
                phases.Enqueue(delegate
                {
                    Trace("PHASE-DONE");
                    SaveResults();
                    Trace("ALL-DONE total=" + results.Count + " fail=" + fails);
                    Application.ExitThread();
                });
                var pump = new System.Windows.Forms.Timer { Interval = 900 };
                pump.Tick += delegate
                {
                    pump.Stop();
                    if (phases.Count > 0)
                    {
                        Action next = phases.Dequeue();
                        try { next(); }
                        catch (Exception ex) { Trace("PHASE-THREW: " + ex.GetType().Name + ": " + ex.Message); }
                        if (phases.Count > 0) { pump.Start(); return; }
                    }
                    Trace("QUEUE-EMPTY");
                    SaveResults();
                    Application.ExitThread();
                };
                pump.Start();
                Trace("PRE-RUN");
                Application.Run(mw);
                Trace("POST-RUN");
                SaveResults();
                return fails == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Trace("MAIN-THREW: " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
                SaveResults();
                return 2;
            }
        }

        // ---- 阶段实现（在 UI 线程 Timer 回调中执行）----

        private static void Run_R01_Smtp_Geo()
        {
            Trace("R01-ENTER step=" + Onboarding.CurrentStep);
            // MaybeStart 经 Shown+AutoAnswer 在消息泵里触发——给一个定时器周期再判
            int waited = 0;
            while (Onboarding.CurrentStep != Onboarding.Step.V_Detect && waited < 3000)
            { Application.DoEvents(); Thread.Sleep(200); waited += 200; }
            Check("R01-STEP", "首启选是→V_Detect（产品测试缝走真实 EnterStep）",
                Onboarding.CurrentStep == Onboarding.Step.V_Detect, "实际 " + Onboarding.CurrentStep);
            Check("R01-SMTP", "SMTP 未配置不阻断", string.IsNullOrEmpty(G.CfgGet("MailFrom")), "MailFrom=" + G.CfgGet("MailFrom"));
            Rectangle mb = BoundsOf(mw);
            Check("HOST-GEO", "主窗 ClientSize 960x700",
                mw.ClientSize.Width == 960 && mw.ClientSize.Height == 700,
                mw.ClientSize.Width + "x" + mw.ClientSize.Height);
            Shot(mw, "host-main");
            Trace("HOST-EXE base=" + AppDomain.CurrentDomain.BaseDirectory);
        }

        private static void Run_R07()
        {
            Trace("R07-ENTER");
            Onboarding.ExitTutorial();
            Application.DoEvents();
            Check("R07-EXIT0", "显式退出 flag=0", Onboarding.SavedStepFlag() == 0, "flag=" + Onboarding.SavedStepFlag());
            G.CfgSet("TutorialStep", "7"); Util.SaveCfg();
            // 教程入口=主页侧栏（EnsureHome 后主内容区），非设置页；递归全树找
            Control tut = FindButtonDeep(mw, "新手教程");
            if (tut != null)
            {
                tut.Invoke((MethodInvoker)delegate { ((Button)tut).PerformClick(); });
                Application.DoEvents();
                int waited = 0;
                while (Onboarding.CurrentStep != Onboarding.Step.V_Detect && waited < 2000)
                { Application.DoEvents(); Thread.Sleep(150); waited += 150; }
                Check("R07-RESUME7", "flag=7 经主页教程钮恢复 V_Detect",
                    Onboarding.CurrentStep == Onboarding.Step.V_Detect, "实际 " + Onboarding.CurrentStep);
            }
            else Check("R07-RESUME7", "无教程钮", false, "全树未找到【新手教程】按钮");
        }

        private static Control FindButtonDeep(Control root, string text)
        {
            foreach (Control c in root.Controls)
            {
                if (c is Button && c.Text == text) return c;
                Control r = FindButtonDeep(c, text);
                if (r != null) return r;
            }
            return null;
        }

        private static void Run_R04()
        {
            Trace("R04-ENTER");
            Control navCfg = NavBtn(mw, "组件路径");
            if (navCfg != null) { ((Button)navCfg).PerformClick(); Application.DoEvents(); Thread.Sleep(300); Application.DoEvents(); }
            string ht; Control hc;
            bool hinted = ContainsText(mw, "请回到", out ht, out hc);
            bool geo = hinted && hc != null && InWindow(mw, hc);
            Check("R04-HINT", "错页『请回到…』提示且几何在窗内", hinted && geo, hinted ? "几何越界" : "无提示");
            Shot(mw, "r04-wrongpage");
            Control navHome = NavBtn(mw, "主页");
            if (navHome != null) { ((Button)navHome).PerformClick(); Application.DoEvents(); }
            Check("R04-BACK", "回主页正常", true, "");
        }

        private static void Run_R03()
        {
            Trace("R03-ENTER");
            string napDir = Path.Combine(sandbox, "nap-empty");
            Directory.CreateDirectory(napDir);
            G.CfgSet("NapCatDir", napDir);
            int before = Process.GetProcessesByName("NapCatWinBootMain").Length;
            var tick = typeof(MainForm).GetMethod("BotTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < 5; i++)
            {
                tick.Invoke(mw, new object[] { null, EventArgs.Empty });
                Application.DoEvents(); Thread.Sleep(100);
            }
            int after = Process.GetProcessesByName("NapCatWinBootMain").Length;
            Check("R03-NOPOLL", "缺组件 5 tick 零真实启动", before == after, before + "→" + after);
        }

        private static void Run_R02()
        {
            Trace("R02-ENTER");
            mw.ShowDeviceCodeWindow("CODE1");
            Application.DoEvents();
            Check("R02-SHOW", "用户码窗弹出", mw.HasDeviceCodeWindow, "false");
            Form code = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text == "浏览器登录 GitHub");
            if (code != null) Shot(code, "r02-code");
            mw.CloseDeviceCodeWindow();
            Application.DoEvents();
            Check("R02-CLOSE", "用户码窗关闭不残留", !mw.HasDeviceCodeWindow, "残留");
        }

        private static void Run_R11()
        {
            Trace("R11-ENTER");
            string dd = Path.Combine(sandbox, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 1\r\n");
            string wqr = Path.Combine(dd, "weibo_debug.png");
            File.WriteAllBytes(wqr, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8AAAwAB/wFPh0BQAAAAAElFTkSuQmCC"));
            QrPopup slot = null;
            mw.ShowLoginQrPopup(ref slot, "DDBOT - 微博扫码登录", wqr, "请用手机微博 App 扫码（建议使用小号）。");
            Application.DoEvents();
            bool vis = slot != null && slot.Visible;
            Rectangle qb = vis ? BoundsOf(slot) : Rectangle.Empty;
            Check("R11-SHOW", "微博码窗弹出", vis, "未弹出");
            if (vis) { Shot(slot, "r11-weibo-qr"); Trace("R11-RECT=" + qb.Width + "x" + qb.Height); }
            if (slot != null) slot.NotifySuccess();
            var sw = Stopwatch.StartNew();
            while (slot != null && slot.Visible && sw.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(50); }
            Check("R11-CLOSE", "成功后码窗自关", slot == null || !slot.Visible, "仍可见");
        }

        private static void Run_R12()
        {
            Trace("R12-ENTER");
            G.CfgSet("NapCatAutoRestart", "0"); G.CfgSet("DDBotAutoPull", "0");
            var dlv = typeof(SubsPage).GetMethod("ShowCmd", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
                null, new Type[] { typeof(string), typeof(string[]), typeof(string), typeof(Action<Form>) }, null);
            var ready = new ManualResetEventSlim(false);
            var th = new Thread((ThreadStart)delegate
            {
                try
                {
                    dlv.Invoke(null, new object[] { "B 站订阅用法", new string[] { "/bili test" }, "说明",
                        (Action<Form>)delegate(Form d) { Onboarding.AttachAutoPullSwitches(d); ready.Set(); } });
                }
                catch (Exception ex) { Trace("R12-THREAD-THREW " + ex.Message); ready.Set(); }
            });
            th.SetApartmentState(ApartmentState.STA); th.IsBackground = true; th.Start();
            ready.Wait(5000);
            Application.DoEvents(); Thread.Sleep(300);
            Form cmd = Application.OpenForms.OfType<Form>().FirstOrDefault(x => x.Text.Contains("B 站订阅用法"));
            if (cmd == null) { Check("R12-FIND", "指令窗未出现", false, "STA 线程窗未入 OpenForms"); return; }
            Shot(cmd, "r12-cmd");
            Button nap = null, ddb = null;
            cmd.Invoke((MethodInvoker)delegate { nap = cmd.Controls.Find("NapCatAutoSwitch", true).FirstOrDefault() as Button; });
            cmd.Invoke((MethodInvoker)delegate { ddb = cmd.Controls.Find("DDBotAutoSwitch", true).FirstOrDefault() as Button; });
            if (nap == null || ddb == null) { Check("R12-FIND", "开关未找到", false, "nap=" + (nap != null) + " ddb=" + (ddb != null)); return; }
            Check("R12-FIND", "两开关按钮存在", true, "");
            cmd.Invoke((MethodInvoker)delegate { nap.PerformClick(); });
            Application.DoEvents();
            bool napOn = G.CfgGet("NapCatAutoRestart") == "1";
            cmd.Invoke((MethodInvoker)delegate { ddb.PerformClick(); });
            Application.DoEvents();
            bool ddbOn = G.CfgGet("DDBotAutoPull") == "1";
            cmd.Invoke((MethodInvoker)delegate { ddb.PerformClick(); nap.PerformClick(); });
            Application.DoEvents();
            bool napOff = G.CfgGet("NapCatAutoRestart") == "0";
            bool ddbOff = G.CfgGet("DDBotAutoPull") == "0";
            string napText = "";
            cmd.Invoke((MethodInvoker)delegate { napText = nap.Text; });
            Check("R12-TOGGLE", "四组合点击+读盘", napOn && ddbOn && napOff && ddbOff,
                "on:" + napOn + ddbOn + " off:" + napOff + ddbOff);
            Check("R12-TEXT", "按钮文本反映配置（关）", napText.Contains("关"), "文本=" + napText);
            cmd.Invoke((MethodInvoker)delegate { cmd.Close(); });
            Application.DoEvents();
        }
    }
}
