// CookieRenew.cs - 持久化浏览器 + CDP 自动续期 B站/微博 Cookie 并热重载 DDBOT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace DDBOTManager
{
    public static class CookieRenew
    {
        // 测试注入点（生产恒为 null）
        internal static Func<string, Dictionary<string, string>> FetchOverrideForTest = null;
        internal static string ProfileDirOverride = null;

        private static readonly object renewLock = new object();
        private static readonly Dictionary<string, DateTime> lastAttemptAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        internal static void ResetForTest()
        {
            FetchOverrideForTest = null;
            ProfileDirOverride = null;
            lock (renewLock) { lastAttemptAt.Clear(); }
        }

        public static string GetProfileDir()
        {
            if (!string.IsNullOrEmpty(ProfileDirOverride)) return ProfileDirOverride;
            string root = G.CfgGet("ManagerHome");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) root = G.ScriptDir;
            return Path.Combine(root, "cookie-profile");
        }

        public static string FindBrowserExe()
        {
            string ddChrome = G.CfgGet("DDScrChrome");
            if (!string.IsNullOrEmpty(ddChrome) && File.Exists(ddChrome)) return ddChrome;

            string ddScrDir = G.CfgGet("DDScrDir");
            if (!string.IsNullOrEmpty(ddScrDir))
            {
                string cand = Path.Combine(ddScrDir, "chrome-win64", "chrome.exe");
                if (File.Exists(cand)) return cand;
            }

            string[] paths = new string[]
            {
                @"C:\WIN64\chrome-win64\chrome.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            };
            foreach (string p in paths)
            {
                if (File.Exists(p)) return p;
            }
            return "";
        }

        /// <summary>启动可见持久化浏览器，供用户在服务器首次登录微博与 B站并保存登录态。</summary>
        public static bool OpenLoginBrowser(out string err)
        {
            err = "";
            string exe = FindBrowserExe();
            if (string.IsNullOrEmpty(exe))
            {
                err = "未找到 Chrome / Edge 浏览器，请在设置中确认组件路径或安装 Chrome / Edge";
                return false;
            }

            string profile = GetProfileDir();
            try
            {
                Directory.CreateDirectory(profile);
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.Arguments = "--user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check \"https://weibo.com/\" \"https://www.bilibili.com/\"";
                psi.UseShellExecute = false;
                if (G.SuppressProcessLaunch)
                {
                    G.Log("Cookie 续期：已构建登录浏览器命令（测试模式抑制启动）");
                    return true;
                }
                Process.Start(psi);
                G.Log("Cookie 续期：已打开专属登录浏览器，请登录微博/B站后关闭浏览器窗口以保存会话");
                return true;
            }
            catch (Exception ex)
            {
                err = "启动登录浏览器失败：" + ex.Message;
                return false;
            }
        }

        private static int AllocFreePort()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static string YamlDoubleQuote(string v)
        {
            string s = v ?? "";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string WaitCdpWsUrl(int port, Process proc, int maxWaitMs)
        {
            DateTime deadline = DateTime.Now.AddMilliseconds(maxWaitMs);
            while (DateTime.Now < deadline)
            {
                if (proc != null && proc.HasExited) return null;
                try
                {
                    int code;
                    string json = Net.HttpGet("http://127.0.0.1:" + port + "/json/version", null, 1500, out code);
                    if (code >= 200 && code < 300 && !string.IsNullOrEmpty(json))
                    {
                        Dictionary<string, object> d = Net.JsonDict(json);
                        string ws = Net.JsonStr(Net.JsonGet(d, "webSocketDebuggerUrl"));
                        if (!string.IsNullOrEmpty(ws)) return ws;
                    }
                }
                catch { }
                Thread.Sleep(300);
            }
            return null;
        }

        private static string ReceiveWsText(ClientWebSocket ws, int timeoutMs)
        {
            byte[] buf = new byte[16384];
            using (MemoryStream ms = new MemoryStream())
            using (CancellationTokenSource cts = new CancellationTokenSource(timeoutMs))
            {
                while (true)
                {
                    WebSocketReceiveResult r = ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).GetAwaiter().GetResult();
                    if (r.MessageType == WebSocketMessageType.Close) return null;
                    if (r.Count > 0) ms.Write(buf, 0, r.Count);
                    if (r.EndOfMessage) break;
                    if (ms.Length > 4 * 1024 * 1024) throw new Exception("CDP 响应超过大小上限");
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>无头启动持久化浏览器，经 CDP 读取目标平台续期后的 Cookie（严禁打印原文）。</summary>
        private static bool FetchCookiesViaCdp(string site, out Dictionary<string, string> cookies, out string err)
        {
            cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            err = "";

            if (FetchOverrideForTest != null)
            {
                Dictionary<string, string> mocked = FetchOverrideForTest(site);
                if (mocked == null || mocked.Count == 0)
                {
                    err = "模拟续期未返回有效 Cookie";
                    return false;
                }
                cookies = new Dictionary<string, string>(mocked, StringComparer.OrdinalIgnoreCase);
                return true;
            }

            string profile = GetProfileDir();
            if (!Directory.Exists(profile))
            {
                err = "尚未初始化续期浏览器，请先点击「登录续期浏览器」完成一次登录";
                return false;
            }

            string exe = FindBrowserExe();
            if (string.IsNullOrEmpty(exe))
            {
                err = "未找到 Chrome / Edge 浏览器";
                return false;
            }

            string targetUrl = string.Equals(site, "bilibili", StringComparison.OrdinalIgnoreCase)
                ? "https://www.bilibili.com/"
                : "https://weibo.com/";
            int port = AllocFreePort();
            Process proc = null;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                string proxyArg = Util.IsSystemProxyDeadNow() ? " --no-proxy-server" : "";
                psi.Arguments = "--headless=new --disable-gpu --no-first-run --no-default-browser-check"
                    + proxyArg
                    + " --remote-debugging-port=" + port
                    + " --user-data-dir=\"" + profile + "\""
                    + " \"" + targetUrl + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                proc = Process.Start(psi);

                string wsUrl = WaitCdpWsUrl(port, proc, 10000);
                if (string.IsNullOrEmpty(wsUrl))
                {
                    err = "未能连接续期浏览器调试端口（请确认已关闭「登录续期浏览器」窗口后重试）";
                    return false;
                }

                // 留足时间让页面完成访问并触发平台自动续期 Cookie
                Thread.Sleep(6000);

                using (ClientWebSocket ws = new ClientWebSocket())
                {
                    try { ws.Options.Proxy = null; } catch { }
                    using (CancellationTokenSource ctsConn = new CancellationTokenSource(5000))
                        ws.ConnectAsync(new Uri(wsUrl), ctsConn.Token).GetAwaiter().GetResult();

                    byte[] reqBytes = Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"Storage.getCookies\"}");
                    using (CancellationTokenSource ctsSend = new CancellationTokenSource(5000))
                        ws.SendAsync(new ArraySegment<byte>(reqBytes), WebSocketMessageType.Text, true, ctsSend.Token).GetAwaiter().GetResult();

                    Dictionary<string, object> msg = null;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        string raw = ReceiveWsText(ws, 8000);
                        if (string.IsNullOrEmpty(raw)) break;
                        Dictionary<string, object> parsed = Net.JsonDict(raw);
                        object idObj = Net.JsonGet(parsed, "id");
                        if (idObj != null && idObj.ToString() == "1")
                        {
                            msg = parsed;
                            break;
                        }
                    }

                    if (msg == null)
                    {
                        err = "读取浏览器 Cookie 超时";
                        return false;
                    }

                    Dictionary<string, object> errObj = Net.JsonObj(Net.JsonGet(msg, "error"));
                    if (errObj != null)
                    {
                        err = "CDP 错误：" + Net.JsonStr(Net.JsonGet(errObj, "message"));
                        return false;
                    }

                    Dictionary<string, object> resObj = Net.JsonObj(Net.JsonGet(msg, "result"));
                    object[] list = Net.JsonArr(Net.JsonGet(resObj, "cookies"));

                    string weiboSub = "";
                    string sinaSub = "";
                    string biliSess = "";
                    string biliJct = "";

                    foreach (object item in list)
                    {
                        Dictionary<string, object> c = Net.JsonObj(item);
                        if (c == null) continue;
                        string name = Net.JsonStr(Net.JsonGet(c, "name"));
                        string val = Net.JsonStr(Net.JsonGet(c, "value"));
                        string dom = Net.JsonStr(Net.JsonGet(c, "domain")).ToLowerInvariant();
                        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(val)) continue;

                        if (string.Equals(site, "weibo", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(name, "SUB", StringComparison.Ordinal))
                        {
                            if (dom.Contains("weibo.com")) weiboSub = val;
                            else if (dom.Contains("sina.com.cn") && string.IsNullOrEmpty(sinaSub)) sinaSub = val;
                        }
                        else if (string.Equals(site, "bilibili", StringComparison.OrdinalIgnoreCase)
                            && dom.Contains("bilibili.com"))
                        {
                            if (string.Equals(name, "SESSDATA", StringComparison.Ordinal)) biliSess = val;
                            else if (string.Equals(name, "bili_jct", StringComparison.Ordinal)) biliJct = val;
                        }
                    }

                    if (string.Equals(site, "weibo", StringComparison.OrdinalIgnoreCase))
                    {
                        string sub = !string.IsNullOrEmpty(weiboSub) ? weiboSub : sinaSub;
                        if (string.IsNullOrEmpty(sub) || sub.Length < 20)
                        {
                            err = "未在续期浏览器中找到有效的微博 SUB（可能浏览器内登录态也已过期，请重新点击「登录续期浏览器」）";
                            return false;
                        }
                        cookies["sub"] = sub;
                        return true;
                    }
                    else if (string.Equals(site, "bilibili", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(biliSess) || string.IsNullOrEmpty(biliJct))
                        {
                            err = "未在续期浏览器中找到有效的 B站 SESSDATA / bili_jct（请重新点击「登录续期浏览器」）";
                            return false;
                        }
                        cookies["SESSDATA"] = biliSess;
                        cookies["bili_jct"] = biliJct;
                        return true;
                    }

                    err = "不支持的续期平台：" + site;
                    return false;
                }
            }
            catch (Exception ex)
            {
                err = "无头浏览器读取 Cookie 失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (proc != null)
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    try { proc.Dispose(); } catch { }
                }
            }
        }

        /// <summary>尝试自动续期指定平台 Cookie（写入 application.yaml 并热重载 DDBOT）；绝不打印任何凭据值。</summary>
        public static bool TryRenewPlatform(string site, bool force, out string detail)
        {
            detail = "";
            string p = (site ?? "").Trim().ToLowerInvariant();
            if (p != "weibo" && p != "bilibili")
            {
                detail = "不支持的平台：" + site;
                return false;
            }

            lock (renewLock)
            {
                DateTime now = DateTime.Now;
                DateTime prev;
                if (!force && lastAttemptAt.TryGetValue(p, out prev) && (now - prev).TotalMinutes < 30)
                {
                    detail = "30 分钟内已尝试过自动续期，跳过重复执行";
                    return false;
                }
                lastAttemptAt[p] = now;

                Dictionary<string, string> cookies;
                string fetchErr;
                if (!FetchCookiesViaCdp(p, out cookies, out fetchErr))
                {
                    detail = fetchErr;
                    return false;
                }

                bool saved = false;
                if (p == "weibo")
                {
                    string sub;
                    if (!cookies.TryGetValue("sub", out sub) || string.IsNullOrEmpty(sub))
                    {
                        detail = "未提取到微博 SUB";
                        return false;
                    }
                    saved = BotConfig.SetValue("weibo", "sub", YamlDoubleQuote(sub));
                }
                else
                {
                    string sess, jct;
                    if (!cookies.TryGetValue("SESSDATA", out sess) || string.IsNullOrEmpty(sess)
                        || !cookies.TryGetValue("bili_jct", out jct) || string.IsNullOrEmpty(jct))
                    {
                        detail = "未提取到完整 B站凭据";
                        return false;
                    }
                    saved = BotConfig.SetValue("bilibili", "SESSDATA", YamlDoubleQuote(sess))
                        && BotConfig.SetValue("bilibili", "bili_jct", YamlDoubleQuote(jct));
                }

                if (!saved)
                {
                    detail = "写入 application.yaml 失败";
                    return false;
                }

                bool prevMaint = G.MaintenanceInProgress;
                G.MaintenanceInProgress = true;
                try {
                string reloadErr;
                if (DdbotAdminApi.TryReloadConfig(out reloadErr))
                {
                    detail = "已写入最新 Cookie 并触发 DDBOT 热重载";
                    G.Log("Cookie 自动续期（" + p + "）：已写入配置并热重载生效");
                }
                else
                {
                    detail = "已写入最新 Cookie 到 application.yaml（热重载提示：" + reloadErr + "）";
                    G.Log("Cookie 自动续期（" + p + "）：" + detail);
                }
                if (!G.SuppressProcessLaunch) System.Threading.Thread.Sleep(2500);
                return true;
                } finally { G.MaintenanceInProgress = prevMaint; }
            }
        }
    }
}
