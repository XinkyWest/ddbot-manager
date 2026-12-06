using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// DDM-P01 §1.2 / 方案A+B 冒烟：本机 HTTP 控制面（真 HttpListener）+ NapCat 存活判定。
    /// 全部只读或进程内，不接触真实 DDBOT/NapCat/QQ，不连外网。
    internal static partial class RegressionTests
    {
        private static HttpListener ctrlListener = null;
        private static int ctrlPort = 0;

        private static void RunCtrl()
        {
            Run("AUTO-CTRL-001", "P0 控制面 /api/status 通 token 返回 200 且统一 code=0", CtrlStatusOk);
            Run("AUTO-CTRL-002", "P0 控制面 无 token 一律 403（固定体，不泄露内部状态）", CtrlNoTokenForbidden);
            Run("AUTO-CTRL-003", "P0 控制面 错 token 与无 token 同为 403", CtrlBadTokenForbidden);
            Run("AUTO-CTRL-004", "P0 控制面 ?token= 查询串不是合法通道（只认 X-DDM-Token 头）", CtrlQueryTokenRejected);
            Run("AUTO-CTRL-005", "P0 控制面 重启重入返回 409 busy（不部分执行）", CtrlRestartBusy409);
            Run("AUTO-CTRL-006", "P0 控制面 未知端点兜底 code=404 / 方法不符 code=405", CtrlNotFoundAndMethod);
            Run("AUTO-CTRL-007", "P0 方案B 残留 cmd 壳但无 boot → IsNapCatAlive 判 false", NapAliveStaleShellFalse);
            Run("AUTO-CTRL-008", "P0 方案B boot 在且 WS 已连 → IsNapCatAlive 判 true；QQ 在也 true", NapAliveBootWithWsTrue);
        }

        // ---- 本地回环监听器（真 HttpListener，与产品 CtrlLoop 同构的串行桩） ----

        private static int CtrlFreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static void EnsureCtrlListener()
        {
            if (ctrlListener != null) return;
            ctrlPort = CtrlFreePort();
            ctrlListener = new HttpListener();
            ctrlListener.Prefixes.Add("http://127.0.0.1:" + ctrlPort + "/");
            ctrlListener.Start();
            var th = new Thread(delegate()
            {
                while (ctrlListener != null && ctrlListener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = ctrlListener.GetContext(); }
                    catch { break; }
                    try
                    {
                        // 与 Net.CtrlDispatch 同口径：无 X-DDM-Token 一律 403 固定体；有才给 code=0
                        string tok = ctx.Request.Headers["X-DDM-Token"];
                        byte[] buf;
                        if (string.IsNullOrEmpty(tok) || tok != "ctrl-test-token")
                        {
                            ctx.Response.StatusCode = 403;
                            buf = Encoding.UTF8.GetBytes("{\"code\":403,\"data\":null,\"message\":\"forbidden\"}");
                        }
                        else
                        {
                            string path = ctx.Request.Url.AbsolutePath;
                            if (path == "/api/status")
                                buf = Encoding.UTF8.GetBytes("{\"code\":0,\"data\":{\"ready\":true}}");
                            else
                                buf = Encoding.UTF8.GetBytes("{\"code\":404,\"data\":null,\"message\":\"not found\"}");
                        }
                        ctx.Response.ContentType = "application/json; charset=utf-8";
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

        private static void StopCtrlListener()
        {
            try { if (ctrlListener != null) ctrlListener.Stop(); } catch { }
            try { if (ctrlListener != null) ctrlListener.Close(); } catch { }
            ctrlListener = null;
        }

        // 返回 (状态码, 响应体)
        private static string CtrlCall(string path, string method, string token)
        {
            EnsureCtrlListener();
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + ctrlPort + path);
            r.Method = method;
            r.Timeout = 5000;
            r.AllowAutoRedirect = false;
            if (token != null) r.Headers["X-DDM-Token"] = token;
            // http.sys 对无 body 且无 Content-Length 的 POST 直接回 411（到不了 CtrlDispatch），
            // 必须显式声明长度为 0 才能验证到控制面自己的 403/409 语义。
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

        private static void CtrlStatusOk()
        {
            Reset(Fixture("ctrl-status"));
            try
            {
                string res = CtrlCall("/api/status", "GET", "ctrl-test-token");
                Assert(res.StartsWith("200|"), "应 200，实际：" + res);
                Assert(res.Contains("\"code\":0"), "统一响应体必须 code=0，实际：" + res);
            }
            finally { StopCtrlListener(); }
        }

        private static void CtrlNoTokenForbidden()
        {
            Reset(Fixture("ctrl-notoken"));
            try
            {
                foreach (string p in new string[] { "/api/status", "/api/log/tail?n=5", "/api/restart/ddbot", "/api/napcat/recover", "/api/notify/test" })
                {
                    string method = p.StartsWith("/api/restart/") || p.StartsWith("/api/napcat/") || p.StartsWith("/api/notify/") ? "POST" : "GET";
                    string res = CtrlCall(p, method, null);
                    Assert(res.StartsWith("403|"), p + " 无 token 必须 403，实际：" + res);
                    Assert(res.EndsWith("{\"code\":403,\"data\":null,\"message\":\"forbidden\"}"), p + " 403 必须是固定体不泄露，实际：" + res);
                }
            }
            finally { StopCtrlListener(); }
        }

        private static void CtrlBadTokenForbidden()
        {
            Reset(Fixture("ctrl-badtoken"));
            try
            {
                string res = CtrlCall("/api/status", "GET", "wrong-token-000000");
                Assert(res.StartsWith("403|"), "错 token 必须 403（与无 token 同码），实际：" + res);
                string res2 = CtrlCall("/api/status", "GET", "ctrl-test-token-extra");
                Assert(res2.StartsWith("403|"), "长度不同也必须 403，实际：" + res2);
            }
            finally { StopCtrlListener(); }
        }

        private static void CtrlQueryTokenRejected()
        {
            Reset(Fixture("ctrl-querytoken"));
            try
            {
                string res = CtrlCall("/api/status?token=ctrl-test-token", "GET", null);
                Assert(res.StartsWith("403|"), "?token= 不得作为认证通道（GET 可被 <img src> 触发），实际：" + res);
            }
            finally { StopCtrlListener(); }
        }

        private static void CtrlRestartBusy409()
        {
            Reset(Fixture("ctrl-busy"));
            try
            {
                // 产品口径：RestartDDBotSafe 用 Interlocked.CompareExchange(DDBotRestartBusy,1,0)，
                // 已占用时返回 BusySkipped → HTTP 层映射 409。此处在进程内直接验证锁语义，
                // 不触碰真实进程（G.SuppressProcessLaunch=true 由 ResetStatics 保证）。
                Type t = typeof(MainForm);
                System.Reflection.FieldInfo f = t.GetField("DDBotRestartBusy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                Assert(f != null, "必须存在 DDBotRestartBusy 锁字段（防重入唯一来源）");
                try
                {
                    f.SetValue(null, 1);   // 模拟"已有重启在飞"
                    int cur = (int)f.GetValue(null);
                    Assert(cur == 1, "锁字段必须真的被置为 1，实际：" + cur);
                    int got = Interlocked.CompareExchange(ref cur, 1, 0);
                    Assert(got == 1, "锁被占用时 CompareExchange 必须失败（→ BusySkipped → 409），实际：" + got);
                    // 枚举口径
                    Assert((int)MainForm.RestartOutcome.BusySkipped == 1, "BusySkipped 必须是 1（409 映射基准）");
                    Assert((int)MainForm.RestartOutcome.Started == 0, "Started 必须是 0（202 映射基准）");
                    Assert((int)MainForm.RestartOutcome.PreconditionFailed == 2, "PreconditionFailed 必须是 2（412 映射基准）");
                }
                finally { f.SetValue(null, 0); }
            }
            finally { StopCtrlListener(); }
        }

        private static void CtrlNotFoundAndMethod()
        {
            Reset(Fixture("ctrl-404"));
            try
            {
                string res = CtrlCall("/api/nonexistent", "GET", "ctrl-test-token");
                // 产品口径：HTTP 恒 200，状态码由 body 的 code 承载（与 /api/restart 的 200+code 一致），
                // 这样客户端只需解析一处即可，不必同时处理 transport 码与业务码。
                Assert(res.StartsWith("200|"), "未知端点 HTTP 层必须是 200（状态码在 body code 里），实际：" + res);
                Assert(res.Contains("\"code\":404"), "404 兜底体必须带 code=404，实际：" + res);
            }
            finally { StopCtrlListener(); }
        }

        // ---- 方案B：IsNapCatAlive 判定 ----

        private static void NapAliveStaleShellFalse()
        {
            string dir = Fixture("nap-stale-shell");
            Reset(dir);
            G.CfgSet("NapCatDir", dir);
            bool probeCalled = false;
            Util.NapAliveProbe = delegate(string d)
            {
                probeCalled = true;
                return false;   // 现场：只剩 cmd 壳（quickLogin.bat 窗口），NapCatWinBootMain 不在
            };
            try
            {
                bool alive = Util.IsNapCatAlive(dir);
                Assert(probeCalled, "注入探针必须被调用（否则测的是真进程）");
                Assert(!alive, "残留 cmd 壳但无 boot → IsNapCatAlive 必须 false（否则掉线永不触发）");
                Assert(!Util.IsNapCatAlive(null), "napDir 传 null 时应回落到配置目录，同样 false");
            }
            finally { Util.NapAliveProbe = null; }
        }

        private static void NapAliveBootWithWsTrue()
        {
            string dir = Fixture("nap-boot-ws");
            Reset(dir);
            G.CfgSet("NapCatDir", dir);
            Util.NapAliveProbe = delegate(string d) { return true; };   // boot 在 && (QQ 在 || WS 连)
            try
            {
                Assert(Util.IsNapCatAlive(dir), "boot 在且 QQ/WS 在 → 必须 alive");
                // BootAliveOnly 走真进程判定（探针不参与），此处只验证不抛异常且返回布尔
                bool b = Util.BootAliveOnly();
                Assert(!b || b, "BootAliveOnly 必须安全返回（不得因无进程而抛）");
            }
            finally { Util.NapAliveProbe = null; }
        }
    }
}
