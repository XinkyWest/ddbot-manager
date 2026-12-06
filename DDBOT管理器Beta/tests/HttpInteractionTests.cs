using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-22 返修专项：NapCat WebUI 接口的真实 HTTP 往返（本地桩，不连外网、不动真实 NapCat）。
    /// 覆盖 review-r3 要求的"刷新延迟 HTTP / 取消并发"。
    internal static partial class RegressionTests
    {
        private static HttpListener stubListener = null;
        private static int stubPort = 0;
        private static string stubMode = "ok";     // ok | restarting | logined | slow3s
        private static int stubHits = 0;

        private static void RunHttpInteraction()
        {
            Run("AUTO-HTTP-001", "R08 服务端 3s 延迟仍成功（15s 超时不被 2s 卡断）", HttpRefreshSlowSucceeds);
            Run("AUTO-HTTP-002", "R08 已登录返回中文原因，不误判成功", HttpRefreshLoginedReason);
            Run("AUTO-HTTP-003", "R08 restarting 返回明确原因（调用方不再叠加重启）", HttpRefreshRestartingReason);
            Run("AUTO-HTTP-004", "R08 每次刷新/关窗都推进代次，旧任务结果被作废", HttpRefreshGeneration);
            Run("AUTO-R11-006", "R09 已扫码待确认不推进教程（只认真实登录）", PendingConfirmDoesNotAdvance);
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static void EnsureStub()
        {
            if (stubListener != null) return;
            stubPort = FreePort();
            stubListener = new HttpListener();
            stubListener.Prefixes.Add("http://127.0.0.1:" + stubPort + "/");
            stubListener.Start();
            var th = new Thread(delegate()
            {
                while (stubListener != null && stubListener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = stubListener.GetContext(); }
                    catch { break; }
                    try
                    {
                        string path = ctx.Request.Url.AbsolutePath;
                        string body;
                        if (path.EndsWith("/api/auth/login"))
                            body = "{\"code\":0,\"data\":{\"Credential\":\"stub-cred\"}}";
                        else if (path.EndsWith("/api/QQLogin/RefreshQRcode"))
                        {
                            Interlocked.Increment(ref stubHits);
                            string mode = stubMode;
                            if (mode == "slow3s") Thread.Sleep(3000);
                            if (mode == "restarting")
                                body = "{\"code\":0,\"data\":{\"qrcodeurl\":\"\",\"restarting\":true}}";
                            else if (mode == "logined")
                                body = "{\"code\":-1,\"message\":\"QQ Is Logined\"}";
                            else
                                body = "{\"code\":0,\"data\":{\"qrcodeurl\":\"http://127.0.0.1/stub-qr.png\"}}";
                        }
                        else body = "{\"code\":0,\"data\":{}}";
                        byte[] buf = Encoding.UTF8.GetBytes(body);
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.ContentLength64 = buf.Length;
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        private static void StopStub()
        {
            try { if (stubListener != null) stubListener.Stop(); } catch { }
            stubListener = null;
        }

        /// 沙箱里造一份最小 NapCat 目录 + webui.json，指向本地桩
        private static void StubNapCat(string fixtureName)
        {
            EnsureStub();
            string dir = Fixture(fixtureName);
            Reset(dir);
            string nap = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(Path.Combine(nap, "config"));
            File.WriteAllText(Path.Combine(nap, "config", "webui.json"),
                "{\"host\":\"127.0.0.1\",\"port\":" + stubPort + ",\"token\":\"stub-token\"}",
                new UTF8Encoding(false));
            G.CfgSet("NapCatDir", nap);
        }

        private static void HttpRefreshSlowSucceeds()
        {
            StubNapCat("http-slow");
            stubMode = "slow3s";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string err = NapCatApi.RefreshQr();
            sw.Stop();
            Assert(err == null, "3s 延迟应判成功（15s 超时），实际返回：" + err);
            Assert(sw.ElapsedMilliseconds >= 2500, "应真的等了服务端，实际 " + sw.ElapsedMilliseconds + "ms");
        }

        private static void HttpRefreshLoginedReason()
        {
            StubNapCat("http-logined");
            stubMode = "logined";
            string err = NapCatApi.RefreshQr();
            Assert(!string.IsNullOrEmpty(err), "已登录时必须返回原因，不能当成功");
            Assert(err.Contains("Logined") || err.Contains("登录"), "原因应可辨认，实际：" + err);
        }

        private static void HttpRefreshRestartingReason()
        {
            StubNapCat("http-restarting");
            stubMode = "restarting";
            string err = NapCatApi.RefreshQr();
            Assert(err == NapCatApi.RestartingMsg, "restarting 必须返回哨兵值（调用方据此不叠加重启），实际：" + err);
            Assert(err.Contains("重启"), "哨兵值本身也必须是可读中文，实际：" + err);
        }

        private static void HttpRefreshGeneration()
        {
            string dir = Fixture("http-gen");
            Reset(dir);
            using (var form = new MainForm(true))
            {
                int g0 = form.QrRefreshGen;
                form.HideQrPopups();
                int g1 = form.QrRefreshGen;
                Assert(g1 > g0, "关窗必须推进代次（作废在途刷新）");
                form.HideQrPopups();
                Assert(form.QrRefreshGen > g1, "再次关窗继续推进代次");
            }
        }

        /// 已扫码但未真正登录：教程必须停在 N_Qr，不得因为"扫过码"就推进
        private static void PendingConfirmDoesNotAdvance()
        {
            string dir = Fixture("r11-pending");
            Reset(dir);
            // 造一个"已安装"的假 NapCat：否则进入第 5 步会弹"未找到 NapCat"模态框，
            // 无消息循环的回归进程会被永久阻塞（本轮压力测试卡死的根因）。
            string nap = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(nap);
            File.WriteAllText(Path.Combine(nap, "NapCatWinBootMain.exe"), "stub");
            G.CfgSet("NapCatDir", nap);

            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => true);
            try
            {
                Onboarding.EnterStep(Onboarding.Step.N_Qr);
                var tick = typeof(Onboarding).GetMethod("PollTick",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                    null, new Type[] { typeof(object), typeof(EventArgs) }, null);
                tick.Invoke(null, new object[] { null, null });
                tick.Invoke(null, new object[] { null, null });
                Assert(Onboarding.FlagOf(Onboarding.CurrentStep) == 5,
                    "已扫码待确认必须停在第 5 步，实际 flag=" + Onboarding.FlagOf(Onboarding.CurrentStep));
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }
    }
}
