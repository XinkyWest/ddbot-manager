// R27CProbe.cs -- R27 Bug C RED：合成 HTTP NapCat WebUI 服务驱动真实生产链
// 真实链：PrepareAuth(读 webui.json→login hash)→CheckLoginStatus→GetQQLoginInfo 解析→
//         TickNapCatSession→FillNapCatQqAsync(真实 HTTP)→ApplyNapCatQq→SaveCfg→独立读 ini
// 场景：S1 正确登录+coreReady+uin → 自动写 ini（RED：当前应失败或不写）
//       S2 重启读盘：重建 host 后 G.CfgGet 读到同一号
//       S3 非法/缺号：不写不误标
//       S4 quickLogin.bat 带同号（fake 启动适配器语义：只核 bat 内容）
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace R27CProbe
{
    internal static class Probe
    {
        private static string sandbox;
        private static string trace;
        private static int n = 0;
        private static int fails = 0;
        private static void Check(string id, string name, bool ok, string detail)
        {
            Mark((ok ? "PASS " : "FAIL ") + id + " " + name + (ok ? "" : " <- " + detail));
            if (!ok) fails++;
        }

        private static void Mark(string s)
        {
            n++;
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " #" + n + " " + s;
            try { File.AppendAllText(trace, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
            Console.WriteLine("[C] " + line);
        }

        private static string Sha256Hex(string input)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-", "").ToLowerInvariant();
        }

        private static HttpListener listener;
        private static int port;
        private static string servedUin = "";      // 合成当前登录 QQ（空=未登录）
        private static bool servedOnline = false;
        private static bool servedCoreReady = false;
        private static Thread srvThread;
        private static readonly ManualResetEventSlim srvStop = new ManualResetEventSlim(false);

        private static void StartServer(string token)
        {
            port = PickPort();
            listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            srvThread = new Thread((ThreadStart)delegate
            {
                while (!srvStop.IsSet)
                {
                    HttpListenerContext ctx = null;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    try
                    {
                        string path = ctx.Request.Url.AbsolutePath;
                        string body = "";
                        using (var r = new System.IO.StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                        Mark("HTTP " + path + " body=" + body);
                        try { File.AppendAllText(Path.Combine(sandbox, "server-req.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + path + " " + body + Environment.NewLine, new UTF8Encoding(false)); } catch { }
                        // 登录：验证 hash=SHA256(token+".napcat")
                        if (path == "/api/auth/login")
                        {
                            string want = "\"Credential\":\"CREDA-" + Sha256Hex(token).Substring(0, 8) + "\"";
                            string resp = "{\"code\":0,\"data\":{" + want + "},\"message\":\"ok\"}";
                            if (!body.Contains(Sha256Hex(token + ".napcat"))) resp = "{\"code\":-1,\"message\":\"bad hash\"}";
                            Write(ctx, resp);
                        }
                        else if (path == "/api/QQLogin/CheckLoginStatus")
                        {
                            string resp = "{\"code\":0,\"data\":{\"isLogin\":" + (servedOnline ? "true" : "false") +
                                ",\"isOffline\":false,\"loginPhase\":" + (servedOnline ? "\"login_success\"" : "\"qrcode_wait\"") +
                                ",\"qrLoginAccepted\":false,\"coreReady\":" + (servedCoreReady ? "true" : "false") +
                                ",\"qrcodeurl\":\"\",\"loginError\":\"\"}}";
                            Mark("SERVED CheckLoginStatus isLogin=" + servedOnline + " resp=" + resp);
                            Write(ctx, resp);
                        }
                        else if (path == "/api/QQLogin/GetQQLoginInfo")
                        {
                            // 实际 NapCat SelfInfo 形状：{...basicInfo(uin/uid/nickName), online, avatarUrl}
                            string resp = servedUin.Length > 0
                                ? "{\"code\":0,\"data\":{\"uin\":\"" + servedUin + "\",\"uid\":\"U-123\",\"nickName\":\"synth\",\"online\":true,\"avatarUrl\":\"\"},\"message\":\"ok\"}"
                                : "{\"code\":0,\"data\":{\"uin\":\"\",\"uid\":\"\",\"nickName\":\"\",\"online\":false,\"avatarUrl\":\"\"},\"message\":\"ok\"}";
                            Write(ctx, resp);
                        }
                        else Write(ctx, "{\"code\":0,\"data\":{},\"message\":\"ok\"}");
                    }
                    catch (Exception ex) { Mark("HTTP-ERR " + ex.Message); }
                    finally { try { ctx.Response.OutputStream.Close(); } catch { } }
                }
            });
            srvThread.IsBackground = true; srvThread.Start();
        }

        private static void Write(HttpListenerContext ctx, string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = b.Length;
            ctx.Response.OutputStream.Write(b, 0, b.Length);
        }

        private static int PickPort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p;
        }

        private static void WriteWebUiJson(string token)
        {
            // 合成 NapCat webui.json（真实形状：port/token）
            string napDir = Path.Combine(sandbox, "synth-nap");
            Directory.CreateDirectory(Path.Combine(napDir, "config"));
            File.WriteAllText(Path.Combine(napDir, "config", "webui.json"),
                "{\"port\":" + port + ",\"token\":\"" + token + "\"}");
        }

        private static MainForm mw;
        private static MethodInfo statusTick;

        [STAThread]
        private static int Main()
        {
            sandbox = Path.Combine(Path.GetTempPath(), "r27c-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(sandbox);
            trace = Path.Combine(sandbox, "trace.txt");
            Mark("BOOT pid=" + System.Diagnostics.Process.GetCurrentProcess().Id);
            var wd = new Thread((ThreadStart)delegate { Thread.Sleep(150000); Mark("WATCHDOG stage#" + n); Environment.Exit(8); });
            wd.IsBackground = true; wd.Start();
            try
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                { Mark("UI-EXC " + e.Exception.Message); };
                // 合成 ini + 合成 webui.json + 假服务
                string token = "SYNTH-TOKEN-123";
                StartServer(token);
                WriteWebUiJson(token);
                string dd = Path.Combine(sandbox, "synth-dd");
                Directory.CreateDirectory(dd);
                File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 1\r\n");
                File.WriteAllText(Path.Combine(sandbox, "ddbot-manager.ini"),
                    "ManagerHome=" + sandbox + "\r\nRelayPort=8931\r\nDDBotAutoPull=0\r\nNapCatAutoRestart=0\r\nDDScrAutoPull=0\r\nAutoStart=0\r\nInjectOffline=0\r\n" +
                    "DDBotDir=" + dd + "\r\nNapCatDir=" + Path.Combine(sandbox, "synth-nap") + "\r\nNapCatQQ=\r\n");
                G.ScriptDir = sandbox; Util.Init(); G.SuppressProcessLaunch = true;
                G.MigrationInProgress = true;   // 监控门控
                Onboarding.SuppressDialogs = false;
                Onboarding.AutoAnswerAskHave = 1;
                statusTick = typeof(MainForm).GetMethod("StatusTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
                Mark("INIT-DONE");

                mw = new MainForm(false);
                foreach (string fname in new[] { "statusTimer", "botTimer" })
                {
                    var f = typeof(MainForm).GetField(fname, BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f != null) { var t = (System.Windows.Forms.Timer)f.GetValue(mw); if (t != null) t.Stop(); }
                }
                G.MigrationInProgress = false;
                mw.Show();
                Mark("HOST-READY NapCatQQ ini=" + (File.ReadAllText(Path.Combine(sandbox, "ddbot-manager.ini")).Contains("NapCatQQ=")));

                // ===== S1：正确登录+coreReady+当前号 → TickNapCatSession 真实链（RED 预期：失败/不写）=====
                servedUin = "123456789"; servedOnline = true; servedCoreReady = true;
                Mark("S1-START serving uin=" + servedUin);
                // R27-C 定位：TickNapCatSession 在 BotTimerTick 内，前面有 s.Ready 门（监控线程
                // 首拍）——等待 Ready 落地再泵，否则 tick 走不到 QQ 链
                var botTick = typeof(MainForm).GetMethod("BotTimerTick", BindingFlags.NonPublic | BindingFlags.Instance);
                var readySw = Stopwatch.StartNew();
                bool readySeen = false;
                // R28：Kick 排队 ThreadPool Probe——等 NapCatApi 状态离开 UNKNOWN（说明
                // 真实 HTTP 已发生）或超时；同时用直接 HttpClient 验证服务器可达性
                while (readySw.ElapsedMilliseconds < 20000)
                {
                    botTick.Invoke(mw, new object[] { null, EventArgs.Empty });
                    Pump(300);
                    if (NapCatApi.Available) { readySeen = true; break; }
                }
                Mark("S1-READY-WAIT done readySeen=" + readySeen + " apiState=" + NapCatApi.State + " err=" + NapCatApi.LastError);
                // R28：Kick 的 2s minGap 阻止了首次探测后的立即重探——S1 置 servedOnline=true
                // 之后必须继续 Kick 让重探看到 true。直调 Kick（生产入口，BotTimerTick 同款）。
                var kickM = typeof(NapCatApi).GetMethod("Kick", BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < 20 && NapCatApi.State != 2; i++)
                {
                    kickM.Invoke(null, null);
                    Pump(700);
                    Mark("S1-KICK-" + i + " apiState=" + NapCatApi.State + " err=" + NapCatApi.LastError);
                }
                // 服务可达性独立验证（不经产品代码）
                try
                {
                    using (var wc = new WebClient())
                        Mark("SERVER-REACHABLE resp=" + wc.UploadString("http://127.0.0.1:" + port + "/api/QQLogin/CheckLoginStatus", "{}").Substring(0, 80));
                }
                catch (Exception ex) { Mark("SERVER-UNREACHABLE " + ex.Message); }
                for (int round = 0; round < 12 && G.CfgGet("NapCatQQ") != "123456789"; round++)
                {
                    botTick.Invoke(mw, new object[] { null, EventArgs.Empty });
                    kickM.Invoke(null, null);
                    var until = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(80); }
                }
                bool s1mem = G.CfgGet("NapCatQQ") == "123456789";
                string iniText = File.ReadAllText(Path.Combine(sandbox, "ddbot-manager.ini"));
                bool s1ini = iniText.Contains("NapCatQQ=123456789");
                Mark("S1-RESULT mem=" + G.CfgGet("NapCatQQ") + " memOK=" + s1mem + " iniOK=" + s1ini);
                Check("S1-MEM", "真实 HTTP 链回填内存 NapCatQQ", s1mem, "实际 " + G.CfgGet("NapCatQQ"));
                Check("S1-INI", "真实 HTTP 链落盘 NapCatQQ（独立读 ini）", s1ini, "ini 无该号");
                // 配置页可见字段同步（SyncNapCatQqField→ConfigForm fields）
                try
                {
                    var cf = ConfigForm.Instance;
                    if (cf != null)
                    {
                        var fld = typeof(ConfigForm).GetField("fields", BindingFlags.NonPublic | BindingFlags.Instance);
                        var dict = fld != null ? fld.GetValue(cf) as System.Collections.Generic.Dictionary<string, TextBox> : null;
                        if (dict != null && dict.ContainsKey("NapCatQQ"))
                            Check("S1-FIELD", "配置页可见字段已同步", dict["NapCatQQ"].Text == "123456789", "实际 " + dict["NapCatQQ"].Text);
                    }
                }
                catch (Exception ex) { Mark("S1-FIELD-SKIP " + ex.Message); }

                // ===== S2：销毁重建宿主→独立读盘同号 =====
                mw.Dispose(); mw = null;
                G.ScriptDir = sandbox; Util.Init();   // 独立读盘（不经测试内存）
                G.SuppressProcessLaunch = true;
                G.MigrationInProgress = true;
                mw = new MainForm(false);
                foreach (string fname in new[] { "statusTimer", "botTimer" })
                {
                    var f = typeof(MainForm).GetField(fname, BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f != null) { var t = (System.Windows.Forms.Timer)f.GetValue(mw); if (t != null) t.Stop(); }
                }
                G.MigrationInProgress = false;
                mw.Show(); Pump(400);
                Check("S2-RELOAD", "销毁重开宿主后从独立 ini 读到同号", G.CfgGet("NapCatQQ") == "123456789", "实际 " + G.CfgGet("NapCatQQ"));

                // ===== S4：quickLogin.bat 带同号（fake 启动适配器语义：核 bat 内容）=====
                string launcher = Path.Combine(sandbox, "synth-nap", "launcher-win10-user.bat");
                File.WriteAllText(launcher, "@echo off\r\nREM official launcher\r\n");
                string bat = Util.EnsureQuickLoginBat(Path.Combine(sandbox, "synth-nap"), launcher, "123456789");
                Check("S4-BAT", "quickLogin.bat 含当前已存号", bat != null && File.ReadAllText(bat).Contains("123456789"), "bat 不含号");

                // ===== S3：非法/缺号不写不误标 =====
                string before = G.CfgGet("NapCatQQ");
                servedUin = ""; servedOnline = false; servedCoreReady = false;
                G.PendingDevFlow = null;
                int gen1 = (int)typeof(MainForm).GetField("napQqGen", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mw);
                // 模拟空号结果（直接走 ApplyNapCatQq 归属路径）
                typeof(MainForm).GetMethod("ApplyNapCatQq", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(mw, new object[] { gen1, (int)typeof(MainForm).GetField("napQqPendingReq", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mw) == 0 ? 1 : (int)typeof(MainForm).GetField("napQqPendingReq", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mw), "" });
                Pump(300);
                Check("S3-EMPTY", "空号不写不覆盖", G.CfgGet("NapCatQQ") == before, "被覆盖为空");

                Mark("PROBE-DONE");
                try { srvStop.Set(); listener.Stop(); } catch { }
                try { mw.Dispose(); } catch { }
                return 0;
            }
            catch (Exception ex)
            {
                Mark("MAIN-THREW " + ex.Message);
                try { srvStop.Set(); listener.Stop(); } catch { }
                return 2;
            }
        }

        private static void Pump(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(60); }
        }
    }

    internal static class AssertC { public static void True(bool b, string w) { if (!b) throw new InvalidOperationException(w); } }
}
