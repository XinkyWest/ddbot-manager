// Real HTTP -> async session -> textbox -> actual Save button -> independent disk.
// The runner isolates only the scheduled-task name in its execution source copy.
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

namespace CodexR30
{
    internal static class Probe
    {
        static string output, sandbox, dd, nap, dds;
        static MainForm host;
        static HttpListener server;
        static volatile bool online = true;
        static string account = "123456789";
        static int authCount, statusCount, infoCount, failed, checks;
        static readonly List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
        static void Check(string id, bool ok)
        {
            checks++; if (!ok) failed++;
            results.Add(new Dictionary<string, object> { { "id", id }, { "passed", ok } });
            Console.WriteLine((ok ? "PASS " : "FAIL ") + id);
        }
        static int Port() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
        static void Pump(int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(20); } }
        static bool Wait(Func<bool> condition, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { NapCatApi.Kick(); host.TickNapCatSession(); Pump(100); if (condition()) return true; }
            return false;
        }
        static void StartServer(int port)
        {
            server = new HttpListener(); server.Prefixes.Add("http://127.0.0.1:" + port + "/"); server.Start();
            var thread = new Thread(delegate()
            {
                while (server.IsListening)
                {
                    HttpListenerContext c;
                    try { c = server.GetContext(); } catch { break; }
                    try
                    {
                        string body;
                        using (var reader = new StreamReader(c.Request.InputStream)) body = reader.ReadToEnd();
                        string p = c.Request.Url.AbsolutePath, data;
                        if (p == "/api/auth/login") { Interlocked.Increment(ref authCount); data = "{\"Credential\":\"SYNTH-CREDENTIAL\"}"; }
                        else if (p == "/api/QQLogin/CheckLoginStatus")
                        { Interlocked.Increment(ref statusCount); data = "{\"isLogin\":" + (online ? "true" : "false") + ",\"coreReady\":" + (online ? "true" : "false") + ",\"isOffline\":false,\"qrLoginAccepted\":false,\"loginPhase\":\"test\",\"loginError\":\"\"}"; }
                        else if (p == "/api/QQLogin/GetQQLoginInfo")
                        { Interlocked.Increment(ref infoCount); data = "{\"uin\":\"" + account + "\",\"online\":" + (online ? "true" : "false") + ",\"uid\":\"SYNTH\",\"nickName\":\"synth\",\"avatarUrl\":\"\"}"; }
                        else { c.Response.StatusCode = 404; data = "{}"; }
                        byte[] b = Encoding.UTF8.GetBytes("{\"code\":0,\"data\":" + data + ",\"message\":\"ok\"}");
                        c.Response.ContentType = "application/json"; c.Response.ContentLength64 = b.Length;
                        c.Response.OutputStream.Write(b, 0, b.Length);
                    }
                    catch { }
                    finally { try { c.Response.Close(); } catch { } }
                }
            }); thread.IsBackground = true; thread.Start();
        }
        static Dictionary<string, TextBox> Fields()
        { return (Dictionary<string, TextBox>)typeof(ConfigForm).GetField("fields", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ConfigForm.Instance); }
        static string Disk(string key)
        {
            string line = File.ReadAllLines(Path.Combine(sandbox, "ddbot-manager.ini"), Encoding.UTF8).FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal));
            return line == null ? null : line.Substring(key.Length + 1);
        }
        static void RestorePaths()
        {
            G.CfgSet("ManagerHome", sandbox); G.CfgSet("DDBotDir", dd); G.CfgSet("NapCatDir", nap); G.CfgSet("DDScrDir", dds);
            G.CfgSet("QrPngPath", Path.Combine(nap, "cache/qrcode.png")); G.CfgSet("DDScrChrome", Path.Combine(dds, "chrome.exe"));
            G.DDBotExe = Path.Combine(dd, "DDBOT-owned.exe"); G.DDBotExeName = "DDBOT-owned"; G.MonitorDDBotName = "DDBOT-owned";
            G.MigrationInProgress = true; G.SuppressProcessLaunch = true;
            string prefix = Path.GetFullPath(sandbox) + Path.DirectorySeparatorChar;
            bool safe = Path.GetFullPath(G.CfgGet("ManagerHome")) == Path.GetFullPath(sandbox) && new[] { "DDBotDir", "NapCatDir", "DDScrDir", "QrPngPath", "DDScrChrome" }.All(k => Path.GetFullPath(G.CfgGet(k)).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (!safe) Console.WriteLine("PATH-OWNERSHIP " + string.Join(",", new[] { "ManagerHome", "DDBotDir", "NapCatDir", "DDScrDir", "QrPngPath", "DDScrChrome" }.Select(k => k + ":" + Path.GetFullPath(G.CfgGet(k)).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))));
            if (!safe || !Path.GetFullPath(G.IniPath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new Exception("sandbox ownership failed; fields=" + safe + "; iniUnderSandbox=" + Path.GetFullPath(G.IniPath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase) + "; iniUnderOutput=" + Path.GetFullPath(G.IniPath).StartsWith(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase));
        }
        static void SaveButton()
        {
            var cf = ConfigForm.Instance;
            Check("SAVE-PATHS-SAFE", new[] { "DDBotDir", "NapCatDir", "DDScrDir" }.All(k => Path.GetFullPath(Fields()[k].Text).StartsWith(Path.GetFullPath(sandbox) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
            Button b = cf.Controls.OfType<Button>().Single(x => x.Name == "SaveConfigButton");
            Check("SAVE-BUTTON-ACTUAL-VISIBLE", b.Visible && b.Enabled);
            int observed = 0; b.Click += delegate { observed++; };
            b.PerformClick();
            Check("SAVE-BUTTON-HANDLER-ONCE", observed == 1);
            RestorePaths();
        }
        static void BubbleGeometry(string id, string text)
        {
            using (var bubble = new BubbleTip())
            {
                bubble.Text = text; bubble.Size = BubbleTip.Measure(text, 520);
                bubble.Location = new Point(220, 230); host.Controls.Add(bubble);
                bubble.BringToFront(); host.TopMost = true; host.Activate(); Pump(150); bubble.Refresh();
                var prev = (Rectangle)typeof(BubbleTip).GetField("prevRect", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bubble);
                var next = (Rectangle)typeof(BubbleTip).GetField("nextRect", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bubble);
                var hs = TextRenderer.MeasureText(BubbleTip.SkipHintText, BubbleTip.hintFont);
                // The hint starts at the visible content's left padding. It must end before navigation.
                Check(id + "-HINT-FITS", 14 + hs.Width + 8 <= prev.Left);
                Check(id + "-BUTTONS-IN-BOUNDS", prev.Left >= 14 && next.Right <= bubble.Width - 14 && !prev.IntersectsWith(next));
                using (var shot = new Bitmap(bubble.Width, bubble.Height))
                {
                    using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(bubble.PointToScreen(Point.Empty), Point.Empty, shot.Size);
                    shot.Save(Path.Combine(output, id + ".png"));
                }
                host.Controls.Remove(bubble);
            }
        }
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        sealed class MouseTrace : IMessageFilter
        {
            internal int down, dbl, up;
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == 0x201) down++; if (m.Msg == 0x203) dbl++; if (m.Msg == 0x202) up++;
                return false;
            }
        }
        static void TutorialSet(string name, object value)
        { typeof(Onboarding).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value); }
        static void TutorialCall(string name)
        { typeof(Onboarding).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, name == "PollTick" ? new object[] { null, EventArgs.Empty } : null); }
        static void Snapshot(string name)
        {
            host.TopMost = false; host.TopMost = true; host.BringToFront(); host.Activate(); Pump(150);
            using (var shot = new Bitmap(host.Width, host.Height))
            {
                using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(host.Location, Point.Empty, shot.Size);
                shot.Save(Path.Combine(output, name + ".png"));
            }
        }
        static void NavigationProgress()
        {
            var trace = new MouseTrace(); Application.AddMessageFilter(trace);
            var cf = ConfigForm.Instance;
            var nav = (List<Button>)typeof(MainForm).GetField("navBtns", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host);
            int subscription = nav.FindIndex(b => b.Text.Contains("机器人订阅"));
            int versions = nav.FindIndex(b => b.Text.Contains("版本更新"));
            if (subscription < 0 || versions < 0) throw new Exception("actual navigation buttons missing");
            try
            {
                TutorialSet("step", Onboarding.Step.N_InstallNap); TutorialSet("snapNapVer", G.CfgGet("NapCatVersion"));
                host.OpenSettingsPage("版本更新"); TutorialCall("EnsureFilter");
                Check("B-JOB-STARTED", G.BeginInstallJob("NapCat")); G.DlRegister("NapCat");
                int ticks = 0;
                using (var timer = new System.Windows.Forms.Timer())
                {
                    timer.Interval = 70;
                    timer.Tick += delegate { ticks++; G.DlProgress("NapCat", Math.Min(99, ticks) * 100, 10000, 1.12, 15); TutorialCall("PollTick"); };
                    timer.Start(); Pump(180);
                    Check("B-PROGRESS-BEFORE-CLICK", cf.BubbleShowing && cf.BubbleTipText.Contains("正在下载"));
                    // Real queue sequence: single click followed by the second double-click message.
                    foreach (int msg in new[] { 0x201, 0x202, 0x203, 0x202 })
                        if (!PostMessage(nav[subscription].Handle, msg, msg == 0x202 ? IntPtr.Zero : (IntPtr)1, (IntPtr)0x000A000A)) throw new Exception("PostMessage failed");
                    Pump(250);
                    Check("B-REAL-CLICK-SEQUENCE-OBSERVED", trace.down == 1 && trace.dbl == 1 && trace.up == 2);
                    Check("B-DOUBLECLICK-LOCKS-PAGE", cf.CurrentPageName == "版本更新" && cf.BubbleShowing);
                    // Actual button event also covers keyboard/programmatic navigation past the mouse filter.
                    nav[subscription].PerformClick(); int first = ticks; Pump(550);
                    Check("B-WRONG-PAGE-ACTUAL-NAV", cf.CurrentPageName == "机器人订阅");
                    Check("B-LATE-PROGRESS-CONTINUES", ticks >= first + 4);
                    Check("B-WRONG-PAGE-NO-BUBBLE-OR-HOLES", !cf.BubbleShowing && (cf.CurrentHoles() == null || cf.CurrentHoles().Length == 0));
                    var shroud = typeof(Onboarding).GetField("shroud", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) as Form;
                    Check("B-WRONG-PAGE-NO-SHROUD", shroud == null || !shroud.Visible);
                    Snapshot("B-wrong-page-late-progress");
                    nav[versions].PerformClick(); Pump(180);
                    Check("B-RETURN-SINGLE-BUBBLE", cf.CurrentPageName == "版本更新" && cf.BubbleShowing && cf.Controls.OfType<BubbleTip>().Count(b => b.Visible) == 1);
                    Snapshot("B-return-page-single-bubble");
                    nav[subscription].PerformClick(); Pump(150);
                    G.MarkInstallResult("NapCat", "SYNTHETIC-DOWNLOAD-FAILURE"); G.FinishInstallJob("NapCat"); G.ApplyFinishedInstallJobs();
                    first = ticks; Pump(300);
                    Check("B-FAILURE-CONSUMED-WITHOUT-STALE-OVERLAY", ticks > first && !G.InstallJobRunning("NapCat") && !cf.BubbleShowing && cf.CurrentPageName == "机器人订阅");
                    timer.Stop();
                }
                // Completion consumes the real job registry and enters the next page.
                // The following QR guide is outside this download-page test's scope.
                bool oldSuppress = Onboarding.SuppressDialogs; Onboarding.SuppressDialogs = true;
                try
                {
                    TutorialSet("step", Onboarding.Step.N_InstallNap); TutorialSet("snapNapVer", G.CfgGet("NapCatVersion"));
                    host.OpenSettingsPage("版本更新"); Check("B-SUCCESS-JOB-STARTED", G.BeginInstallJob("NapCat"));
                    G.DlProgress("NapCat", 10000, 10000, 1.12, 0); TutorialCall("PollTick");
                    nav[subscription].PerformClick(); Check("B-SUCCESS-WRONG-PAGE-PREPARED", cf.CurrentPageName == "机器人订阅" && !cf.BubbleShowing);
                    // Do not permit startup of even the synthetic launcher during follow-on QR guidance.
                    foreach (string own in new[] { "launcher-win10-user.bat", "quickLogin.bat" })
                        if (File.Exists(Path.Combine(nap, own))) File.Delete(Path.Combine(nap, own));
                    G.FinishInstallJob("NapCat"); G.ApplyFinishedInstallJobs(); TutorialCall("PollTick");
                    var tutorialTimer = typeof(Onboarding).GetField("poll", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) as System.Windows.Forms.Timer;
                    if (tutorialTimer != null) tutorialTimer.Stop();
                    Check("B-SUCCESS-EXACT-NEXT-STEP", Onboarding.CurrentStep == Onboarding.Step.N_Qr);
                    Check("B-SUCCESS-NO-OLD-DOWNLOAD-OVERLAY", !G.InstallJobRunning("NapCat") && !cf.BubbleShowing && (cf.CurrentHoles() == null || cf.CurrentHoles().Length == 0));
                    Check("B-SUCCESS-HOME-PAGE", ((Control)typeof(MainForm).GetField("homePanel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host)).Visible);
                    Snapshot("B-completed-home-no-old-overlay");
                }
                finally { Onboarding.ExitTutorial(); Onboarding.SuppressDialogs = oldSuppress; }
            }
            finally
            {
                Application.RemoveMessageFilter(trace); TutorialCall("RemoveFilter");
                TutorialSet("step", Onboarding.Step.Idle); cf.HideOverlay(); G.FinishInstallJob("NapCat"); G.ApplyFinishedInstallJobs(); G.DlUnregister("NapCat");
            }
        }
        [STAThread] static int Main(string[] args)
        {
            output = args[0]; sandbox = Path.Combine(output, "sandbox"); Directory.CreateDirectory(sandbox);
            var watchdog = new Thread(delegate() { Thread.Sleep(75000); File.AppendAllText(Path.Combine(output, "watchdog.txt"), "TIMEOUT"); Environment.Exit(9); }); watchdog.IsBackground = true; watchdog.Start();
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { Check("UI-EXCEPTION-" + e.Exception.GetType().Name, false); };
                dd = Path.Combine(sandbox, "dd"); nap = Path.Combine(sandbox, "nap"); dds = Path.Combine(sandbox, "dds");
                foreach (string p in new[] { dd, nap, dds, Path.Combine(nap, "config") }) Directory.CreateDirectory(p);
                File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 1\r\n");
                int port = Port(); StartServer(port);
                File.WriteAllText(Path.Combine(nap, "config/webui.json"), "{\"port\":" + port + ",\"token\":\"SYNTH-TOKEN\"}");
                File.WriteAllText(Path.Combine(sandbox, "ddbot-manager.ini"), "ManagerHome=" + sandbox + "\r\nDDBotDir=" + dd + "\r\nNapCatDir=" + nap + "\r\nDDScrDir=" + dds + "\r\nRelayPort=" + Port() + "\r\nOnboarded=1\r\nTutorialStep=0\r\nAutoStart=0\r\nDDBotAutoPull=0\r\nNapCatAutoRestart=0\r\nDDScrAutoPull=0\r\nInjectOffline=0\r\nNapCatQQ=\r\nMailFrom=synth@example.invalid\r\nSmtpUser=synth\r\nSmtpPass=SYNTH\r\nNotifyTo=synth@example.invalid\r\n");
                G.ScriptDir = sandbox; G.MigrationInProgress = true; G.SuppressProcessLaunch = true;
                host = new MainForm(false);
                foreach (string name in new[] { "statusTimer", "botTimer" }) ((System.Windows.Forms.Timer)typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host)).Stop();
                RestorePaths(); host.Show(); host.OpenSettingsPage("组件路径");
                typeof(ConfigForm).GetMethod("FillFields", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ConfigForm.Instance, null);
                Util.SaveCfg(); Pump(100);
                Check("FULL-HOST-ISOLATED", G.MigrationInProgress && G.SuppressProcessLaunch && host.Visible);
                Check("NO-QQ-RETURN-OVERRIDES", NapCatApi.OnlineOverride == null && NapCatApi.QqNumberOverride == null);
                BubbleGeometry("BUBBLE-SHORT", "等待中");
                BubbleGeometry("BUBBLE-LONG", "正在下载 NapCat：48%（16.7 MB/34.2 MB），1.12 MB/s，剩余15秒——请勿重复点击");
                Check("HTTP-ASYNC-PERSIST", Wait(delegate { return G.CfgGet("NapCatQQ") == "123456789"; }, 12000));
                Check("AUTH-STATUS-INFO-REACHED", authCount > 0 && statusCount > 0 && infoCount > 0);
                Check("QQ-DISK-BEFORE-SAVE", Disk("NapCatQQ") == "123456789");
                Check("QQ-VISIBLE-FIELD", Fields()["NapCatQQ"].Text == "123456789");
                SaveButton();
                Check("QQ-MEMORY-AFTER-REAL-SAVE", G.CfgGet("NapCatQQ") == "123456789");
                Check("QQ-DISK-AFTER-REAL-SAVE", Disk("NapCatQQ") == "123456789");
                host.Dispose(); Net.RelayStop();
                host = new MainForm(false);
                foreach (string name in new[] { "statusTimer", "botTimer" }) ((System.Windows.Forms.Timer)typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host)).Stop();
                RestorePaths(); host.Show(); host.OpenSettingsPage("组件路径"); Pump(100);
                Check("REBUILT-FULL-HOST-READS-PERSISTED-QQ", G.CfgGet("NapCatQQ") == "123456789");
                Check("REBUILT-VISIBLE-QQ-FIELD", Fields()["NapCatQQ"].Text == "123456789");
                // A pending user edit must survive a later current-session account result.
                Fields()["NapCatQQ"].Text = "987654321"; online = false;
                Check("OFFLINE-OBSERVED", Wait(delegate { return !NapCatApi.IsOnline; }, 7000));
                account = "222333444"; online = true;
                Check("NEXT-SESSION-PERSIST", Wait(delegate { return G.CfgGet("NapCatQQ") == "222333444"; }, 10000));
                Check("USER-MANUAL-EDIT-PRESERVED", Fields()["NapCatQQ"].Text == "987654321");
                Check("NEXT-SESSION-DISK", Disk("NapCatQQ") == "222333444");
                // Exact final disk values are read independently, not from a supplied test number.
                string persisted = Disk("NapCatQQ");
                File.WriteAllText(Path.Combine(nap, "launcher-win10-user.bat"), "@echo off\r\nREM SYNTH\r\n");
                string bat = Util.EnsureQuickLoginBat(nap, Path.Combine(nap, "launcher-win10-user.bat"), persisted);
                Check("PERSISTED-ACCOUNT-QUICKLOGIN", File.ReadAllText(bat).Contains("222333444"));
                File.Delete(bat);
                // Invoke the normal production startup selector, with actual launch suppressed.
                // Its process-status return is intentionally not used as evidence of a real launch.
                var startup = System.Threading.Tasks.Task.Run(delegate
                {
                    return typeof(MainForm).GetMethod("StartNapCatChecked", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { nap, "SYNTHETIC-STARTUP-BOUNDARY" });
                });
                var startWait = Stopwatch.StartNew();
                while (!startup.IsCompleted && startWait.ElapsedMilliseconds < 35000) Pump(100);
                Check("NORMAL-STARTUP-BOUNDARY-COMPLETED", startup.IsCompleted && !startup.IsFaulted && G.SuppressProcessLaunch);
                Check("NORMAL-STARTUP-REGENERATED-PERSISTED-ACCOUNT", File.Exists(bat) && File.ReadAllText(bat).Contains("222333444") && !File.ReadAllText(bat).Contains("987654321"));
                NavigationProgress();
            }
            catch (Exception e) { Console.WriteLine(e); Check("UNEXPECTED-EXCEPTION", false); }
            finally
            {
                G.MigrationInProgress = true;
                try { if (host != null) host.Dispose(); } catch { }
                try { Net.RelayStop(); } catch { }
                try { if (server != null) server.Stop(); } catch { }
            }
            File.WriteAllText(Path.Combine(output, "results.json"), Net.Json.Serialize(new { passed = checks - failed, failed = failed, total = checks, cases = results }), Encoding.UTF8);
            return failed == 0 ? 0 : 1;
        }
    }
}
