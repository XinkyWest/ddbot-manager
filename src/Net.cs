// Net.cs - 下载器、GitHub API、邮件中继（SMTP 465/587/25 容错）、通知发送、WS 注入、Device Flow
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DDBOTManager
{
    public class DownloadCancelledException : Exception
    {
        public DownloadCancelledException() : base("下载已取消") { }
    }

    public static class Net
    {
        // ================= 系统代理容错（主动探活 + 残留死代理自动绕过回退直连，R75） =================
        internal static IWebProxy ProxyOverrideForTest = null;
        internal static bool ProxySkipProactiveProbeForTest = false;
        internal static int ProxyFallbackCountForTest = 0;
        internal static int ProxyProactiveBypassCountForTest = 0;
        internal static int ProxyReactiveFallbackCountForTest = 0;

        private static readonly object ProxyStateLock = new object();
        private static string deadProxyKey = "";
        private static long deadProxyUntilTicks = 0;
        private static string liveProxyKey = "";
        private static long liveProxyUntilTicks = 0;
        private static long lastProxyFallbackLogTicks = 0;

        internal static void ResetProxyStateForTest()
        {
            ProxyOverrideForTest = null;
            ProxySkipProactiveProbeForTest = false;
            ProxyFallbackCountForTest = 0;
            ProxyProactiveBypassCountForTest = 0;
            ProxyReactiveFallbackCountForTest = 0;
            lock (ProxyStateLock)
            {
                deadProxyKey = "";
                deadProxyUntilTicks = 0;
                liveProxyKey = "";
                liveProxyUntilTicks = 0;
            }
            Interlocked.Exchange(ref lastProxyFallbackLogTicks, 0);
        }

        private static string ProxyKey(Uri proxyUri)
        {
            return proxyUri == null ? "" : (proxyUri.Host + ":" + proxyUri.Port);
        }

        internal static bool IsProxyMarkedDead(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            long now = DateTime.UtcNow.Ticks;
            lock (ProxyStateLock)
            {
                return string.Equals(deadProxyKey, key, StringComparison.OrdinalIgnoreCase) && now < deadProxyUntilTicks;
            }
        }

        internal static void MarkProxyDead(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            long now = DateTime.UtcNow.Ticks;
            lock (ProxyStateLock)
            {
                deadProxyKey = key;
                deadProxyUntilTicks = now + TimeSpan.FromSeconds(30).Ticks;
                if (string.Equals(liveProxyKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    liveProxyKey = "";
                    liveProxyUntilTicks = 0;
                }
            }
            LogProxyFallbackOnce(key);
        }

        internal static void ClearProxyDeadIfMatches(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            long now = DateTime.UtcNow.Ticks;
            lock (ProxyStateLock)
            {
                if (string.Equals(deadProxyKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    deadProxyKey = "";
                    deadProxyUntilTicks = 0;
                }
                liveProxyKey = key;
                liveProxyUntilTicks = now + TimeSpan.FromSeconds(15).Ticks;
            }
        }

        private static bool IsProxyLiveCached(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            long now = DateTime.UtcNow.Ticks;
            lock (ProxyStateLock)
            {
                return string.Equals(liveProxyKey, key, StringComparison.OrdinalIgnoreCase) && now < liveProxyUntilTicks;
            }
        }

        /// 获取本次请求生效的代理（消费 Util 15 秒实时系统代理快照，摆脱 .NET 启动快照冻僵）；
        /// 若检测到死代理冷却期、宿主机残留死代理或本机回环代理端口未监听，则主动绕过并改用 req.Proxy=null 直连。
        internal static HttpWebRequest CreateHttpRequest(string url, bool bypassProxy, out bool bypassedProactively)
        {
            bypassedProactively = false;
            Uri dst;
            bool validUri = Uri.TryCreate(url, UriKind.Absolute, out dst);

            if (!bypassProxy && validUri)
            {
                IWebProxy effProxy;
                if (ProxyOverrideForTest != null)
                {
                    effProxy = ProxyOverrideForTest;
                }
                else if (dst.IsLoopback)
                {
                    // 回环请求始终直连，避免被系统代理截胡
                    HttpWebRequest loReq = (HttpWebRequest)WebRequest.Create(url);
                    loReq.Proxy = null;
                    return loReq;
                }
                else
                {
                    string sysKey;
                    bool sysDead;
                    effProxy = Util.GetEffectiveSystemProxy(out sysKey, out sysDead);
                    if (sysDead)
                    {
                        bypassedProactively = true;
                        Interlocked.Increment(ref ProxyProactiveBypassCountForTest);
                        Interlocked.Increment(ref ProxyFallbackCountForTest);
                        HttpWebRequest directReq = (HttpWebRequest)WebRequest.Create(url);
                        directReq.Proxy = null;
                        return directReq;
                    }
                    if (effProxy == null)
                    {
                        HttpWebRequest directReq = (HttpWebRequest)WebRequest.Create(url);
                        directReq.Proxy = null;
                        return directReq;
                    }
                }

                if (effProxy != null)
                {
                    try
                    {
                        if (!effProxy.IsBypassed(dst))
                        {
                            Uri pxy = effProxy.GetProxy(dst);
                            if (pxy != null && !Uri.Equals(pxy, dst))
                            {
                                string key = ProxyKey(pxy);
                                bool dead = IsProxyMarkedDead(key);
                                if (!dead && !ProxySkipProactiveProbeForTest && pxy.IsLoopback && !IsProxyLiveCached(key))
                                {
                                    if (Util.IsTcpEndpointReachable(pxy.Host, pxy.Port, 350))
                                        ClearProxyDeadIfMatches(key);
                                    else
                                    {
                                        MarkProxyDead(key);
                                        dead = true;
                                    }
                                }
                                if (dead)
                                {
                                    bypassedProactively = true;
                                    Interlocked.Increment(ref ProxyProactiveBypassCountForTest);
                                    Interlocked.Increment(ref ProxyFallbackCountForTest);
                                    HttpWebRequest directReq = (HttpWebRequest)WebRequest.Create(url);
                                    directReq.Proxy = null;
                                    return directReq;
                                }
                                if (ProxyOverrideForTest != null && dst.IsLoopback)
                                {
                                    // .NET 4.x ServicePointManager 对 loopback 强制忽略 IWebProxy；
                                    // 仅在测试注入 ProxyOverrideForTest 且跳过主动探活时，把首轮连接真实导向代理端点复现死代理 ConnectFailure。
                                    HttpWebRequest pr = (HttpWebRequest)WebRequest.Create(new Uri(pxy, dst.PathAndQuery));
                                    pr.Proxy = ProxyOverrideForTest;
                                    return pr;
                                }
                                HttpWebRequest proxiedReq = (HttpWebRequest)WebRequest.Create(url);
                                proxiedReq.Proxy = effProxy;
                                return proxiedReq;
                            }
                        }
                    }
                    catch { }
                }
            }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            if (bypassProxy) req.Proxy = null;
            else if (ProxyOverrideForTest != null) req.Proxy = ProxyOverrideForTest;
            else req.Proxy = null;
            return req;
        }

        private static HttpWebRequest CreateHttpRequest(string url, bool bypassProxy)
        {
            bool ignored;
            return CreateHttpRequest(url, bypassProxy, out ignored);
        }

        internal static bool UsesEffectiveProxy(HttpWebRequest req, out string proxyKey)
        {
            proxyKey = "";
            if (req == null || req.Proxy == null) return false;
            try
            {
                if (req.Proxy.IsBypassed(req.RequestUri)) return false;
                Uri p = req.Proxy.GetProxy(req.RequestUri);
                if (p == null) return false;
                proxyKey = ProxyKey(p);
                if (ProxyOverrideForTest != null && object.ReferenceEquals(req.Proxy, ProxyOverrideForTest)) return true;
                return !Uri.Equals(p, req.RequestUri);
            }
            catch { return false; }
        }

        internal static bool ShouldBypassProxyAndRetry(WebException wex, HttpWebRequest req, out string proxyKey)
        {
            proxyKey = "";
            if (wex == null || req == null) return false;
            if (wex.Status == WebExceptionStatus.RequestCanceled) return false;
            if (wex.Response != null) return false;
            return UsesEffectiveProxy(req, out proxyKey);
        }

        private static void RecordReactiveProxyFallback(string proxyKey)
        {
            Interlocked.Increment(ref ProxyReactiveFallbackCountForTest);
            Interlocked.Increment(ref ProxyFallbackCountForTest);
            if (!string.IsNullOrEmpty(proxyKey)) MarkProxyDead(proxyKey);
            else LogProxyFallbackOnce("");
        }

        private static void LogProxyFallbackOnce(string proxyKey)
        {
            long now = DateTime.UtcNow.Ticks;
            long prev = Interlocked.Read(ref lastProxyFallbackLogTicks);
            if (now - prev < TimeSpan.FromSeconds(60).Ticks) return;
            if (Interlocked.CompareExchange(ref lastProxyFallbackLogTicks, now, prev) == prev)
            {
                string who = string.IsNullOrEmpty(proxyKey) ? "" : (" " + proxyKey);
                G.Log("【网络】检测到系统代理" + who + " 不可达（疑似残留代理未关闭），已自动绕过代理直连");
            }
        }

        // ================= 下载（流式 + 可取消 + .part 原子落盘，bug 41 全套） =================
        // BITS 为 PowerShell 专有 cmdlet，C# 版以流式下载为唯一通道（分块读 + 实时进度 + 断点无续传），
        // 覆盖所有渠道（腾讯防盗链 Referer / GitHub Bearer 均可设自定义头），功能等价且更可控
        public static void FastDownload(string url, string dest, string ua, Dictionary<string, string> headers, string token, Action<string> log, string label)
        {
            Action<string> rep = delegate(string m) { if (log != null) log(m); };
            // 多个下载并发时日志会交织，进度行必须带组件标签才能区分是谁的进度（用户实测反馈）
            string tag = string.IsNullOrEmpty(label) ? "" : "[" + label + "] ";
            // 🔴 教程期间看不到主页日志 → 注册结构化进度供 UI 进度面板消费（用户需求：可见进度条）
            string dlTag = string.IsNullOrEmpty(label) ? "下载" : label;
            Interlocked.Increment(ref G.DlActive);
            G.DlRegister(dlTag);
            string part = dest + ".part";
            try
            {
                if (G.DlCancel) throw new DownloadCancelledException();
                rep(tag + "下载中（流式，实时进度）...");
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    bool bypassProxy = (attempt > 0);
                    try { if (File.Exists(part)) File.Delete(part); } catch { }
                    if (G.DlCancel) throw new DownloadCancelledException();
                    bool bypassedProactively;
                    HttpWebRequest req = CreateHttpRequest(url, bypassProxy, out bypassedProactively);
                    if (bypassedProactively) rep(tag + "检测到系统代理不可达，已自动绕过代理直连...");
                    req.UserAgent = ua ?? "DDBOT-Manager";
                    req.AllowAutoRedirect = true;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 120000;
                    ApplyRequestHeaders(req, headers, token);
                    try
                    {
                        using (var cancelWatch = new System.Threading.Timer(delegate(object state)
                        {
                            if (G.DlCancel) { try { req.Abort(); } catch { } }
                        }, null, 0, 200))
                        {
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                            using (Stream rs = resp.GetResponseStream())
                            using (FileStream fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read))
                            {
                                long total = resp.ContentLength;
                                byte[] buf = new byte[262144];
                                long read = 0; long lastRep = 0; long lastBytes = 0; long lastMs = 0;
                                var sw = System.Diagnostics.Stopwatch.StartNew();
                                int n;
                                while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (G.DlCancel) throw new DownloadCancelledException();
                                    fs.Write(buf, 0, n);
                                    read += n;
                                    if (sw.ElapsedMilliseconds - lastRep >= 500)
                                    {
                                        lastRep = sw.ElapsedMilliseconds;
                                        // 进度面板更新（带速度与剩余时间——教程里看不到日志，只能靠它）
                                        long dt = lastMs == 0 ? 0 : sw.ElapsedMilliseconds - lastMs;
                                        double speed = dt > 0 ? (read - lastBytes) / 1048576.0 / (dt / 1000.0) : 0;
                                        int eta = (speed > 0.01 && total > read) ? (int)((total - read) / 1048576.0 / speed) : -1;
                                        G.DlProgress(dlTag, read, total, speed, eta);
                                        if (total > 0)
                                            rep(string.Format("{0}进度 {1}% ({2}/{3} MB)", tag, (int)(read * 100 / total), Math.Round(read / 1048576.0, 1), Math.Round(total / 1048576.0, 1)));
                                        else
                                            rep(string.Format("{0}已下载 {1} MB...", tag, Math.Round(read / 1048576.0, 1)));
                                        lastBytes = read; lastMs = sw.ElapsedMilliseconds;
                                    }
                                }
                                G.DlProgress(dlTag, read, total > 0 ? total : read, 0, 0);
                                if (total >= 0 && read != total) throw new IOException("下载内容不完整，已删除半截文件");
                                // 🔴 空响应守卫（用户实测：gh-proxy.net 返回 200 空体 → 0 MB"下载完成"→
                                // 空 zip 进缓存 → 安装报"找不到中央目录结尾记录"）。旧校验依赖 Content-Length
                                // （total>=0），镜像不给长度时 0 字节也算成功 → 这里按内容兜底
                                if (read == 0) throw new IOException("下载内容为空（0 字节）——下载源返回异常，将换下一源重试");
                                if (dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                {
                                    // 先刷盘再校验魔数，避免小包(<4KB)滞留在 FileStream 缓冲区导致误读 EOF
                                    fs.Flush();
                                    // 🔴 FileShare.ReadWrite：此刻写入流 fs 还开着（在本 using 块内），
                                    // File.OpenRead 的默认共享(Read)与现存写句柄冲突 → 直接 IOException
                                    using (FileStream zchk = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                    {
                                        int b1 = zchk.ReadByte(), b2 = zchk.ReadByte();
                                        if (b1 != 'P' || b2 != 'K')
                                            throw new IOException("下载内容不是有效的 zip 压缩包（源返回了错误数据），将换下一源重试");
                                    }
                                }
                            }
                            if (G.DlCancel) throw new DownloadCancelledException();
                            if (File.Exists(dest)) File.Replace(part, dest, null);
                            else File.Move(part, dest);
                        }
                        break;
                    }
                    catch (WebException wex)
                    {
                        string deadKey;
                        if (attempt == 0 && !G.DlCancel && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                        {
                            RecordReactiveProxyFallback(deadKey);
                            rep(tag + "系统代理不可达，已自动绕过代理直连重试...");
                            continue;
                        }
                        throw;
                    }
                }
            }
            catch
            {
                try { if (File.Exists(part)) File.Delete(part); } catch { }
                if (G.DlCancel) throw new DownloadCancelledException();
                throw;
            }
            finally
            {
                Interlocked.Decrement(ref G.DlActive);
                G.DlUnregister(dlTag);
                // 取消属于整个安装任务，不能在一次镜像尝试结束时复位。
            }
        }

        // ================= HTTP / GitHub API =================
        internal static bool IsGitHubApiUrl(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps &&
                uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) && uri.Port == 443 &&
                string.IsNullOrEmpty(uri.UserInfo);
        }

        internal static void ApplyRequestHeaders(HttpWebRequest req, Dictionary<string, string> headers, string token)
        {
            bool trusted = IsGitHubApiUrl(req.RequestUri.AbsoluteUri);
            if (headers != null)
            {
                foreach (var kv in headers)
                {
                    if (kv.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) req.UserAgent = kv.Value;
                    else if (kv.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase)) req.Referer = kv.Value;
                    else if (kv.Key.Equals("Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = kv.Value;
                    else if (kv.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                    {
                        // 这里的凭据仅用于 GitHub API；镜像 URL 中出现 github.com 不代表官方来源。
                        if (trusted) req.Headers["Authorization"] = kv.Value;
                    }
                    else req.Headers[kv.Key] = kv.Value;
                }
            }
            if (trusted && !string.IsNullOrEmpty(token)) req.Headers["Authorization"] = "Bearer " + token;
        }

        public static string HttpGet(string url, Dictionary<string, string> headers, int timeoutMs, out int statusCode)
        {
            statusCode = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpWebRequest req = null;
                try
                {
                    req = CreateHttpRequest(url, attempt > 0);
                    req.UserAgent = "DDBOT-Manager";
                    req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                    ApplyRequestHeaders(req, headers, null);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        statusCode = (int)resp.StatusCode;
                        using (var rs = resp.GetResponseStream())
                        using (var ms = new MemoryStream())
                        {
                            byte[] buf = new byte[65536]; int n;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                            return Encoding.UTF8.GetString(ms.ToArray());
                        }
                    }
                }
                catch (WebException wex)
                {
                    string deadKey;
                    if (attempt == 0 && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                    {
                        RecordReactiveProxyFallback(deadKey);
                        continue;
                    }
                    HttpWebResponse er = wex.Response as HttpWebResponse;
                    if (er != null) { statusCode = (int)er.StatusCode; try { using (var rs = er.GetResponseStream()) using (var sr = new StreamReader(rs)) return sr.ReadToEnd(); } catch { } }
                    return null;
                }
                catch { return null; }
            }
            return null;
        }

        /// 二进制 GET（二维码 PNG 等）：HttpGet 会把 body 按 UTF-8 解成 string，图片会被损坏，
        /// 所以取图必须走这里拿原始字节。statusCode=0 且返回 null 表示网络层失败。
        public static byte[] HttpGetBytes(string url, Dictionary<string, string> headers, int timeoutMs, out int statusCode, out string errText)
        {
            statusCode = 0; errText = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpWebRequest req = null;
                try
                {
                    req = CreateHttpRequest(url, attempt > 0);
                    req.UserAgent = "DDBOT-Manager";
                    req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                    ApplyRequestHeaders(req, headers, null);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        statusCode = (int)resp.StatusCode;
                        using (var rs = resp.GetResponseStream())
                        using (var ms = new MemoryStream())
                        {
                            byte[] buf = new byte[65536]; int n;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                            return ms.ToArray();
                        }
                    }
                }
                catch (WebException wex)
                {
                    string deadKey;
                    if (attempt == 0 && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                    {
                        RecordReactiveProxyFallback(deadKey);
                        continue;
                    }
                    HttpWebResponse er = wex.Response as HttpWebResponse;
                    if (er != null) statusCode = (int)er.StatusCode;
                    errText = wex.Message;
                    return null;
                }
                catch (Exception ex) { errText = ex.Message; return null; }
            }
            return null;
        }

        /// 只取响应头（HEAD）：GitHub 用 Link 头里的 rel="last" 给出**分页总页数**，
        /// 据此换算真实总数——否则 per_page=100 会被当成"仓库一共 100 个版本"（2026-10-09 用户反馈）。
        public static bool FetchHeaders(string url, string token, int timeoutMs, out Dictionary<string, string> respHeaders)
        {
            respHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpWebRequest req = null;
                try
                {
                    req = CreateHttpRequest(url, attempt > 0);
                    req.UserAgent = "DDBOT-Manager";
                    req.Method = "HEAD";
                    req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                    req.AllowAutoRedirect = true;
                    ApplyRequestHeaders(req, null, token);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        foreach (string key in resp.Headers.AllKeys)
                            respHeaders[key] = resp.Headers[key];
                        return true;
                    }
                }
                catch (WebException wex)
                {
                    string deadKey;
                    if (attempt == 0 && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                    {
                        RecordReactiveProxyFallback(deadKey);
                        continue;
                    }
                    return false;
                }
                catch { return false; }
            }
            return false;
        }

        /// 小范围 Range GET 探测直链是否被明确 404 下线（同样具备死代理自动绕过能力）。
        public static bool ProbeRangeReachable(string url, int timeoutMs)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpWebRequest req = null;
                try
                {
                    req = CreateHttpRequest(url, attempt > 0);
                    req.Method = "GET";
                    req.AddRange(0, 2047);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    using (var resp = (HttpWebResponse)req.GetResponse()) { return true; }
                }
                catch (WebException wex)
                {
                    string deadKey;
                    if (attempt == 0 && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                    {
                        RecordReactiveProxyFallback(deadKey);
                        continue;
                    }
                    HttpWebResponse er = wex.Response as HttpWebResponse;
                    if (er != null && (int)er.StatusCode == 404) return false;
                    return true;
                }
                catch { return true; }
            }
            return true;
        }

        /// 从 Link 头解析 rel="last" 的页码（失败返回 -1）
        public static int LastPageFromLink(Dictionary<string, string> respHeaders, int perPage)
        {
            if (respHeaders == null) return -1;
            string link;
            if (!respHeaders.TryGetValue("Link", out link) && !respHeaders.TryGetValue("link", out link)) return -1;
            if (string.IsNullOrEmpty(link)) return -1;
            Match m = Regex.Match(link, @"rel=""last""");
            if (!m.Success) return -1;          // 无 last 段说明只有一页
            int start = link.LastIndexOf("page=", StringComparison.OrdinalIgnoreCase);
            if (start < 0) return -1;
            start += 5;
            int end = link.IndexOfAny(new char[] { '&', '>' }, start);
            string num = end < 0 ? link.Substring(start) : link.Substring(start, end - start);
            int pages;
            return int.TryParse(num, out pages) && pages > 0 ? pages * perPage : -1;
        }

        public static bool TokenInvalidWarned = false;
        public static JavaScriptSerializer Json = new JavaScriptSerializer() { MaxJsonLength = int.MaxValue };

        // /releases 端点返回 JSON 数组——用 Dictionary 解析会抛错返回 null（曾导致版本列表全空且无报错）
        public static object[] JsonArray(string s)
        {
            try { return Json.Deserialize<object[]>(s); } catch { return null; }
        }

        public static Dictionary<string, object> JsonObj(object o) { return o as Dictionary<string, object>; }

        // 🔴 JavaScriptSerializer 对"根容器"类型敏感：`Deserialize<Dictionary<string,object>>` 的**嵌套数组**
        //    反序列化为 ArrayList（不是 object[]）——旧实现 `as object[]` 直接返回空数组，于是 Actions/CI
        //    的 workflow_runs / artifacts 全部解析为空 → CI 版本条目彻底消失且静默无报错（bug 69）。
        //    注意：`JsonArray(string)`（根为 object[]）的嵌套数组反而是 object[]，所以 releases/NapCat/QQ
        //    路径一直正常——只有走 JsonDict 根的 CI 路径踩坑。这里同时兼容 object[] 与任意 IEnumerable。
        public static object[] JsonArr(object o)
        {
            object[] a = o as object[];
            if (a != null) return a;
            System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
            if (en == null || o is string) return new object[0];
            List<object> list = new List<object>();
            foreach (object x in en) list.Add(x);
            return list.ToArray();
        }

        public static Dictionary<string, object> JsonDict(string s)
        {
            try { return Json.Deserialize<Dictionary<string, object>>(s); } catch { return null; }
        }

        public static string JsonStr(object o) { return o == null ? "" : o.ToString(); }
        public static object JsonGet(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v; return d.TryGetValue(key, out v) ? v : null;
        }

        // 实测支持代理 api.github.com 的镜像（2026-10-05，其余镜像对 API 返回 403/不支持）
        private static readonly string[] ApiCapableMirrors = {
            "https://gh-proxy.com/", "https://ghproxy.cn/", "https://gitproxy.click/"
        };

        // Token 仅用于官方 API 直连；第三方镜像只允许匿名请求。
        // 🔴 bug93（2026-10-11，套用 DSH 启动器 proxy.ts 的元数据超时思想）：
        //   api.github.com 在大陆是「挂住不回」而非快速报错——直连尝试必须用**短超时**快速切换到镜像
        //   （DSH 对 npm 元数据同样设 10s 上限），否则用户在每次检查更新里白等 25s×2。
        //   镜像（gh-proxy 系）是实时转发无同步延迟，保持调用方超时不变。
        internal class ApiAttempt { public string Url; public string Token; public int TimeoutMs; }

        internal static List<ApiAttempt> BuildApiAttempts(string url, string token, string mirror, int timeoutMs)
        {
            var list = new List<ApiAttempt>();
            List<string> mirrors = new List<string>();
            if (!string.IsNullOrEmpty(mirror) && mirror.StartsWith("http"))
                mirrors.Add(mirror.TrimEnd('/') + "/");
            else
                mirrors.AddRange(ApiCapableMirrors);
            int directTimeout = Math.Min(8000, timeoutMs);
            list.Add(new ApiAttempt { Url = url, Token = token ?? "", TimeoutMs = directTimeout });
            if (!string.IsNullOrEmpty(token))
                list.Add(new ApiAttempt { Url = url, Token = "", TimeoutMs = directTimeout });
            foreach (string m in mirrors.Distinct(StringComparer.OrdinalIgnoreCase))
                list.Add(new ApiAttempt { Url = m + url, Token = "", TimeoutMs = timeoutMs });
            return list;
        }

        /// 🔴 bug97（2026-10-12 用户定版）：Token 失效(401)时**自动清除并触发重新登录**——
        /// 不再让用户手动清空/点登录。匿名查询照常同步进行（attempts 队列后续项）。
        /// 清除走 ConfigForm.SetTokenAndSave（ini + UI 输入框同步，幂等）；
        /// 登录触发投递 UI 线程（Device Flow 的弹窗/开浏览器必须在 UI 线程），
        /// 已有 Client ID 才自动发起（没有则日志引导），DevFlow 进行中不重复发起。
        // 重试验证探针（可注入供回归测试；null = 默认直连 rate_limit）
        internal static Func<string, int> RateLimitProbe = null;
        private static int DefaultRateLimitProbe(string tok)
        {
            int code;
            Dictionary<string, string> hdr = new Dictionary<string, string>();
            hdr["User-Agent"] = "DDBOT-Manager";
            hdr["Authorization"] = "Bearer " + tok;
            HttpGet("https://api.github.com/rate_limit", hdr, 8000, out code);
            return code;
        }

        public static void AutoClearInvalidToken()
        {
            // R66.2（用户 2026-12-08）：401 全链路只留一行状态——
            //   「已失效 → 已清除 → 自动重新授权 → 本次用匿名/镜像继续」合并成一句，不再刷 4 行；
            //   成功后任何分支都不得再出现「重新登录 / 授权作废 / 请点登录获取」这类指令式文案。
            // 行为不变：先 rate_limit 复验防误杀（200=偶发保留 / 非 401=无法判定保留 / 401=确认清除）。
            string tok = G.CfgGet("GithubToken").Trim();
            if (tok.Length > 0)
            {
                int code = RateLimitProbe != null ? RateLimitProbe(tok) : DefaultRateLimitProbe(tok);
                if (code >= 200 && code < 300)
                {
                    G.Log("GitHub Token 复验通过（首次 401 疑似网络/代理干扰），已保留（" + Fingerprint(tok) + "）");
                    TokenInvalidWarned = false;
                    return;
                }
                if (code != 401)
                {
                    G.Log("GitHub Token 复验无法判定（HTTP " + code + "），已保留待下次校验（" + Fingerprint(tok) + "）");
                    return;
                }
            }
            bool cleared = ConfigForm.SetTokenAndSave("");
            string cid = Util.GetGithubClientId();
            bool canAuto = cleared && cid.Length > 0;
            G.Log(canAuto
                ? "GitHub Token 已失效，已自动清除并开始重新授权（无需操作），本次查询用匿名/镜像继续"
                : "GitHub Token 已失效" + (cleared ? "，已自动清除" : "（清除失败：配置不可写或被占用）")
                  + "；未配置 Client ID，无法自动重新授权，本次查询用匿名/镜像继续（可在「版本更新」页点「登录获取」按向导填写后重新授权）");
            if (!canAuto) return;
            G.Ui(delegate
            {
                if (G.DevFlowBusy) return;   // 已在授权中：不重复发起，也不另记一行
                StartDeviceFlow(Util.GetGithubClientId());
            });
        }

        /// <summary>Token 指纹（R66.2）：日志只允许出现长度 + 前 8 位哈希，绝不出现原文/前缀。</summary>
        internal static string Fingerprint(string tok)
        {
            if (string.IsNullOrEmpty(tok)) return "len=0";
            try
            {
                byte[] h;
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                    h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(tok));
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < 4; i++) sb.Append(h[i].ToString("x2"));
                return "len=" + tok.Length + " sha8=" + sb.ToString();
            }
            catch { return "len=" + tok.Length; }
        }

        public static string GitHubApi(string url, string token, string mirror, int timeoutMs)
        {
            G.LastApiErr = "";
            List<ApiAttempt> attempts = BuildApiAttempts(url, token, mirror, timeoutMs);
            bool saw401 = false;
            string lastErr = "";
            foreach (ApiAttempt a in attempts)
            {
                Dictionary<string, string> hdr = new Dictionary<string, string>();
                hdr["User-Agent"] = "DDBOT-Manager";
                if (a.Token.Length > 0) hdr["Authorization"] = "Bearer " + a.Token;
                int code;
                string body = HttpGet(a.Url, hdr, a.TimeoutMs, out code);
                if (body != null && code >= 200 && code < 300) { G.LastApiErr = ""; return body; }
                if (code == 401)
                {
                    saw401 = true;
                    lastErr = "认证失败(HTTP 401)：Token 已失效并自动清除，正在后台重新授权";
                    if (a.Token.Length > 0 && IsGitHubApiUrl(a.Url) && !TokenInvalidWarned)
                    {
                        TokenInvalidWarned = true;
                        AutoClearInvalidToken();   // R66.2：单行状态统一在 AutoClearInvalidToken 里记
                    }
                }
                else if (code == 403) lastErr = "API 拒绝(403)：匿名限流 60 次/时——稍后再试；部分镜像不支持 API";
                else if (code == 404)
                {
                    // 🔴 DSH「404 是确定答案」思想：镜像代理的是同一个 API，404 = 资源确实不存在，
                    //   换镜像重试不会有不同结果，只会浪费限流和时间——立即短路。
                    lastErr = "仓库不存在(404)：检查设置里的仓库名";
                    G.LastApiErr = lastErr;
                    return null;
                }
                else if (body != null) lastErr = "API 响应异常(HTTP " + code + ")";
                else lastErr = "网络不通（连接失败或超时）";
                G.LastApiErr = lastErr;
            }
            if (saw401 && !TokenInvalidWarned && !string.IsNullOrEmpty(token))
            {
                TokenInvalidWarned = true;
                AutoClearInvalidToken();   // R66.2：镜像渠道 401 也走同一行状态
            }
            return null;
        }

        // ================= 镜像测速（后台线程执行，结果投递 UI） =================
        // 测试注入点（生产恒为 null）：用于验证自动选源先检查代理再测速的顺序，不触碰外网
        internal static Func<List<string>, Dictionary<string, int>> MirrorSpeedTestOverrideForTest = null;

        // 同步并发测速（下载线程用：镜像选「自动」时下载前先检代理、再实测取最快源）。
        // 并发探测把总耗时压到单点超时上限（~6s）；返回 镜像->延迟ms（失败=-1）。
        public static Dictionary<string, int> MirrorSpeedTestSync(List<string> targets)
        {
            return MirrorSpeedTestSync(targets, false);
        }

        internal static Dictionary<string, int> MirrorSpeedTestSync(List<string> targets, bool proxyAlreadyProbed)
        {
            if (!proxyAlreadyProbed)
            {
                string pKey; bool pDead;
                Util.ProbeSystemProxyNow(out pKey, out pDead);
            }
            if (MirrorSpeedTestOverrideForTest != null)
                return MirrorSpeedTestOverrideForTest(targets);
            var res = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            string probe = "https://github.com/cnxysoft/DDBOT-WSa/releases/download/fix_A041/DDBOT-WSa-fix_A041-windows-amd64.zip.md5";
            System.Threading.Tasks.Parallel.ForEach(targets, delegate (string m)
            {
                string url = string.IsNullOrEmpty(m) ? probe : m.TrimEnd('/') + "/" + probe;
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int code;
                    string body = HttpGet(url, null, 6000, out code);
                    // 🔴 HttpGet 从不抛异常——必须按状态码判定成功（与 MirrorSpeedTest 同口径）
                    if (code >= 200 && code < 300 && !string.IsNullOrEmpty(body)) res[m] = (int)sw.Elapsed.TotalMilliseconds;
                    else res[m] = -1;
                }
                catch { res[m] = -1; }
            });
            return new Dictionary<string, int>(res);
        }

        public static void MirrorSpeedTest(List<string> targets, bool pick)
        {
            Task.Run(delegate
            {
                // 测速前先实时检查并处理系统代理（死代理先绕过、活代理先确认），避免被残留代理干扰测速结果
                string pKey; bool pDead;
                bool pActive = Util.ProbeSystemProxyNow(out pKey, out pDead);
                if (pDead) G.Log("镜像测速：检测到系统代理 " + pKey + " 不可达，已自动绕过代理再测速");
                else if (pActive && !string.IsNullOrEmpty(pKey)) G.Log("镜像测速：检测到系统代理 " + pKey + " 可用，将走当前代理测速");

                Dictionary<string, int> res = new Dictionary<string, int>();
                string best = null; int bestMs = int.MaxValue;
                string probe = "https://github.com/cnxysoft/DDBOT-WSa/releases/download/fix_A041/DDBOT-WSa-fix_A041-windows-amd64.zip.md5";
                foreach (string m in targets)
                {
                    string url = string.IsNullOrEmpty(m) ? probe : m.TrimEnd('/') + "/" + probe;
                    string name = string.IsNullOrEmpty(m) ? "直连" : m;
                    try
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        int code;
                        string body = HttpGet(url, null, 6000, out code);
                        sw.Stop();
                        // 🔴 HttpGet 从不抛异常——必须按状态码判定成功，否则死镜像反而"最快"（审查 HIGH）
                        if (code >= 200 && code < 300 && !string.IsNullOrEmpty(body))
                        {
                            int ms = (int)sw.Elapsed.TotalMilliseconds;
                            res[m] = ms;
                            G.Log(string.Format("镜像测速 {0} : {1}ms", name, ms));
                            if (ms < bestMs) { bestMs = ms; best = m; }
                        }
                        else
                        {
                            res[m] = -1;
                            G.Log("镜像测速 " + name + " : 失败（HTTP " + code + "）");
                        }
                    }
                    catch
                    {
                        res[m] = -1;
                        G.Log("镜像测速 " + name + " : 失败");
                    }
                }
                lock (G.ResLock) { G.PendingMirrorSpeed = res; }
                if (pick)
                {
                    if (best != null)
                    {
                        string display = string.IsNullOrEmpty(best) ? "直连（不使用镜像）" : best;
                        lock (G.ResLock) { G.PendingMirrorPick = display; }
                        G.Log("已自动选择最快的下载源：" + (string.IsNullOrEmpty(best) ? "直连" : best) + " (" + bestMs + " ms)");
                    }
                    else G.Log("所有镜像测速均失败，请检查网络（已保留当前设置）");
                }
            });
        }

        // ================= 邮件中继（DDBOT 模板经 127.0.0.1:port 调用） =================
        public static HttpListener RelayListener = null;
        public static Thread RelayThread = null;
        public static volatile bool RelayRunning = false;

        public static bool RelayStart(bool isFirst)
        {
            RelayStop();
            // 🔴 空/非法 RelayPort 必须回落默认：直接拼 URI 会前缀非法，且「无法启动」弹窗把
            //    真实原因（配置非法）错报成「端口被占用」（轮1-A 实测 X1）
            int rp;
            string portStr = G.CfgGet("RelayPort");
            if (!int.TryParse(portStr, out rp) || rp < 1 || rp > 65535)
            {
                rp = 8787;
                G.CfgSet("RelayPort", "8787");
                G.Log("RelayPort 配置无效（" + portStr + "），已回落默认 8787");
            }
            string prefix = "http://127.0.0.1:" + rp + "/";
            try
            {
                RelayListener = new HttpListener();
                RelayListener.Prefixes.Add(prefix);
                RelayListener.Start();
            }
            catch (Exception ex)
            {
                if (isFirst)
                {
                    MessageBox.Show("邮件中继端口 " + G.CfgGet("RelayPort") + " 已被其他程序占用，本实例将退出。\n\n请关闭占用该端口的程序，\n或在配置文件 ddbot-manager.ini 中修改 relay_port 后重试。", "无法启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Environment.Exit(0);
                }
                G.Log("邮件中继启动失败: " + ex.Message);
                return false;
            }
            RelayRunning = true;
            RelayThread = new Thread(RelayLoop);
            RelayThread.IsBackground = true;
            RelayThread.Start();
            G.Log("邮件中继已启动 (" + prefix + "，端口容错: " + G.CfgGet("SmtpPorts") + ")");
            return true;
        }

        public static void RelayStop()
        {
            RelayRunning = false;
            try { if (RelayListener != null) { RelayListener.Stop(); RelayListener.Close(); } } catch { }
            RelayListener = null;
        }

        private static List<int> ParseSmtpPorts()
        {
            List<int> ports = new List<int>();
            foreach (string p in G.CfgGet("SmtpPorts").Split(','))
            {
                int pi; if (int.TryParse(p.Trim(), out pi)) ports.Add(pi);
            }
            if (ports.Count == 0) ports.AddRange(new int[] { 465, 587, 25 });
            return ports;
        }

        private static void RelayLoop()
        {
            List<int> ports = ParseSmtpPorts();
            // 🔴 捕获局部引用：重建中继后旧线程检查的是旧对象（已 Stop）→ 自然退出，
            //    绝不能读静态字段挂到新 listener 上（双线程服务/线程泄漏）
            HttpListener listener = RelayListener;
            while (RelayRunning && listener != null && listener.IsListening)
            {
                HttpListenerContext ctx = null;
                try { ctx = listener.GetContext(); } catch { break; }
                try
                {
                    string q = ctx.Request.Url.Query;
                    NameValueCollection qp = ParseQuery(q);
                    string mail = qp["mail"]; if (string.IsNullOrEmpty(mail)) mail = G.CfgGet("NotifyTo");
                    string title = qp["title"]; if (string.IsNullOrEmpty(title)) title = "BOT通知";
                    string text = qp["text"]; if (text == null) text = "";
                    string caption = qp["caption"];
                    byte[] pngBytes = null;
                    if (string.Equals(ctx.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) && ctx.Request.HasEntityBody)
                    {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            byte[] chunk = new byte[8192];
                            int read;
                            while (ms.Length < 5 * 1024 * 1024 && (read = ctx.Request.InputStream.Read(chunk, 0, chunk.Length)) > 0)
                                ms.Write(chunk, 0, read);
                            if (ms.Length > 0) pngBytes = ms.ToArray();
                        }
                    }
                    string portUsed = SendRelayMail(mail, title, text, ports, pngBytes, caption);
                    string body = "{\"ok\":true,\"port\":" + portUsed + "}";
                    G.Sent++;
                    G.Log((pngBytes != null ? "中继 OK(含二维码, port " : "中继 OK(port ") + portUsed + ") -> " + mail);
                    byte[] buf = Encoding.UTF8.GetBytes(body);
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    ctx.Response.ContentLength64 = buf.Length;
                    ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                }
                catch (Exception ex)
                {
                    string e = ex.Message.Replace("\"", "'");
                    G.Log("中继 FAIL: " + e);
                    try
                    {
                        byte[] buf = Encoding.UTF8.GetBytes("{\"ok\":false,\"err\":\"" + e + "\"}");
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.ContentLength64 = buf.Length;
                        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                    }
                    catch { }
                }
                try { ctx.Response.Close(); } catch { }
            }
        }

        public static NameValueCollection ParseQuery(string query)
        {
            NameValueCollection nv = new NameValueCollection();
            if (string.IsNullOrEmpty(query)) return nv;
            if (query.StartsWith("?")) query = query.Substring(1);
            foreach (string pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq < 0) { if (pair.Length > 0) nv[Uri.UnescapeDataString(pair)] = ""; continue; }
                string k = Uri.UnescapeDataString(pair.Substring(0, eq).Replace("+", " "));
                string v = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace("+", " "));
                nv[k] = v;
            }
            return nv;
        }

        // ================= 控制接口的 15630 入站连接探针（DDM-P01） =================
        // 语义：DDBOT 在本机 <DDBotWsAddr> 上监听，NapCat 主动连入（WS 模式，wsclient.go:222 服务端只保留最后一条）。
        // 这里只问"本机是否有一条已建立的 TCP 连接落在那台主机的那个端口上"。
        // 🔴 不能复用 OfflineWS：那是管理器自己抢占 15630 的注入连接（Net.cs:1111），
        //    它存在恰恰说明 NapCat 没连上，语义正好相反。
        public static bool HasInboundWsConnection()
        {
            string addr = G.CfgGet("DDBotWsAddr");
            if (string.IsNullOrEmpty(addr)) addr = "127.0.0.1:15630";
            string host = addr;
            int port = 15630;
            int sep = addr.LastIndexOf(':');
            if (sep > 0)
            {
                host = addr.Substring(0, sep).Trim();
                int.TryParse(addr.Substring(sep + 1).Trim(), out port);
            }
            if (host.Length == 0) host = "127.0.0.1";
            if (port <= 0 || port > 65535) port = 15630;
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || host == ".") host = "127.0.0.1";

            System.Net.IPAddress target;
            // 主机名不回溯 DNS（同步解析会拖住控制接口线程），只有字面 IP 才能精确比对
            if (!System.Net.IPAddress.TryParse(host, out target)) return false;
            if (target.Equals(System.Net.IPAddress.Any) || target.Equals(System.Net.IPAddress.IPv6Any)) target = System.Net.IPAddress.Loopback;
            if (target.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && target.IsIPv4MappedToIPv6)
                target = target.MapToIPv4();

            try
            {
                System.Net.NetworkInformation.TcpConnectionInformation[] conns =
                    System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
                for (int i = 0; i < conns.Length; i++)
                {
                    var c = conns[i];
                    if (c.State != System.Net.NetworkInformation.TcpState.Established) continue;
                    // DDBOT 是本机服务端：本地端点 = 监听地址:端口，远端端点 = NapCat 的临时端口
                    if (c.LocalEndPoint.Port != port) continue;
                    if (target.Equals(System.Net.IPAddress.Any) || target.Equals(c.LocalEndPoint.Address)) return true;
                }
            }
            catch { return false; }
            return false;
        }

        // ================= HTTP 控制接口（DDM-P01 · 本机 127.0.0.1，仅回环） =================
        // 安全边界（三专家评审 B1-B5 定稿，改动前请先读）：
        //   · 只绑 127.0.0.1 + 校验 RemoteEndPoint，非回环一律 403
        //   · 令牌只从 X-DDM-Token 头取，**不支持 ?token= 查询串**（查询串会进代理 Referer、
        //     访问日志与浏览器历史，GET 端点还能被网页 <img src> 静默触发 = CSRF）
        //   · 令牌校验在路径分发之前，无令牌/错令牌**同状态码同固定响应体**
        //   · 启动失败只记日志降级，绝不 MessageBox/Environment.Exit（中继那套吞掉整个管理器）
        //   · 重启类不新增自己的防重入锁，直接映射既有 DDBotRestartBusy/NapCatRestartBusy/
        //     DDScrRestartBusy 的 RestartOutcome，避免"双轨锁 → 假成功"
        public static HttpListener CtrlListener = null;
        public static Thread CtrlThread = null;
        public static volatile bool CtrlRunning = false;
        // 最近一次控制请求的审计口径（测试与排障读取，不参与鉴权）
        public static volatile string CtrlLastPath = "";

        private const string CtrlForbiddenBody = "{\"code\":403,\"data\":null,\"message\":\"forbidden\"}";
        // 令牌校验缓存：避免每请求都去配置文件哈希比对
        private static string ctrlTokenCached = null;
        private static readonly object CtrlTokenLock = new object();

        // 首启生成令牌并写回 ini（Guid "N" = 32 位十六进制随机串）。
        // 写入失败必须让调用方知道：令牌没落盘下次启动会变，监听器不能起。
        public static string CtrlEnsureToken()
        {
            lock (CtrlTokenLock)
            {
                string t = G.CfgGet("CtrlToken");
                if (t != null) t = t.Trim();
                if (!string.IsNullOrEmpty(t) && t.Length >= 16)
                {
                    ctrlTokenCached = t;
                    return t;
                }
                t = Guid.NewGuid().ToString("N");
                G.CfgSet("CtrlToken", t);
                ctrlTokenCached = t;
                try
                {
                    Util.SaveCfg();
                    G.Log("控制接口：已生成访问令牌并写入配置文件（CtrlToken）");
                }
                catch (Exception ex)
                {
                    G.Log("控制接口：令牌写入配置文件失败（" + ex.Message + "），控制接口不启动");
                    return null;
                }
                return t;
            }
        }

        private static bool CtrlTokenMatches(HttpListenerContext ctx)
        {
            string want = ctrlTokenCached;
            if (string.IsNullOrEmpty(want)) return false;
            string got = ctx.Request.Headers["X-DDM-Token"];
            if (string.IsNullOrEmpty(got)) return false;
            byte[] a = Encoding.UTF8.GetBytes(got.Trim());
            byte[] b = Encoding.UTF8.GetBytes(want);
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static bool CtrlIsLoopback(HttpListenerContext ctx)
        {
            try
            {
                IPAddress ip = ctx.Request.RemoteEndPoint.Address;
                if (ip == null) return false;
                if (IPAddress.IsLoopback(ip)) return true;
                if (ip.IsIPv4MappedToIPv6) return IPAddress.IsLoopback(ip.MapToIPv4());
                return false;
            }
            catch { return false; }
        }

        public static bool CtrlStart()
        {
            CtrlStop();
            if (G.CfgGet("CtrlEnabled") != "1")
            {
                G.Log("控制接口未启用（CtrlEnabled≠1），跳过");
                return false;
            }
            int cp;
            string portStr = G.CfgGet("CtrlPort");
            if (!int.TryParse(portStr, out cp) || cp < 1 || cp > 65535)
            {
                cp = 8788;
                G.CfgSet("CtrlPort", "8788");
                G.Log("CtrlPort 配置无效（" + portStr + "），已回落默认 8788");
            }
            string token = CtrlEnsureToken();
            if (string.IsNullOrEmpty(token)) return false;   // 令牌没落盘 → 不启动（否则重启即失联）
            string prefix = "http://127.0.0.1:" + cp + "/";
            try
            {
                CtrlListener = new HttpListener();
                CtrlListener.Prefixes.Add(prefix);
                CtrlListener.Start();
            }
            catch (Exception ex)
            {
                // 🔴 绝不照抄中继的 MessageBox + Environment.Exit(0)：那会连带干掉托盘和保活
                G.Log("控制接口启动失败（端口 " + cp + " 可能被占用）：" + ex.Message + "，管理器继续运行");
                try { if (CtrlListener != null) CtrlListener.Close(); } catch { }
                CtrlListener = null;
                CtrlRunning = false;
                return false;
            }
            CtrlRunning = true;
            CtrlThread = new Thread(CtrlLoop);
            CtrlThread.IsBackground = true;
            CtrlThread.Start();
            G.Log("控制接口已启动 (" + prefix + "，令牌见配置文件 CtrlToken)");
            return true;
        }

        public static void CtrlStop()
        {
            CtrlRunning = false;
            try { if (CtrlListener != null) { CtrlListener.Stop(); CtrlListener.Close(); } } catch { }
            CtrlListener = null;
        }

        private static void CtrlLoop()
        {
            // 串行处理（与中继同构）：每请求独立 try/catch，任何异常都不允许掀翻循环
            HttpListener listener = CtrlListener;
            while (CtrlRunning && listener != null && listener.IsListening)
            {
                HttpListenerContext ctx = null;
                try { ctx = listener.GetContext(); } catch { break; }
                try
                {
                    CtrlDispatch(ctx);
                }
                catch (Exception ex)
                {
                    G.Log("控制接口处理异常: " + ex.Message);
                    try { CtrlWriteJson(ctx, 500, "{\"code\":500,\"data\":null,\"message\":\"internal error\"}"); } catch { }
                }
                try { ctx.Response.Close(); } catch { }
            }
        }

        private static void CtrlWriteJson(HttpListenerContext ctx, int status, string body)
        {
            byte[] buf = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.ContentLength64 = buf.Length;
            ctx.Response.OutputStream.Write(buf, 0, buf.Length);
        }

        private static string J(string s)
        {
            // 只做最小必要转义，其余交给调用方给的已是合法片段
            if (s == null) s = "";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') { sb.Append('\\'); sb.Append(c); }
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static void CtrlDispatch(HttpListenerContext ctx)
        {
            // ① 回环校验 —— 非本机来源连令牌都不给机会
            if (!CtrlIsLoopback(ctx))
            {
                G.Log("控制接口拒绝非本机来源: " + ctx.Request.RemoteEndPoint);
                CtrlWriteJson(ctx, 403, CtrlForbiddenBody);
                return;
            }
            // ② 令牌校验必须在路径分发之前，且 6 个端点全覆盖
            if (!CtrlTokenMatches(ctx))
            {
                CtrlWriteJson(ctx, 403, CtrlForbiddenBody);
                return;
            }
            string path = (ctx.Request.Url.AbsolutePath ?? "/").TrimEnd('/');
            if (path.Length == 0) path = "/";
            string method = ctx.Request.HttpMethod ?? "GET";
            CtrlLastPath = method + " " + path;
            NameValueCollection q = ParseQuery(ctx.Request.Url.Query);

            if (path == "/api/status")
            {
                if (method != "GET") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, "{\"code\":0,\"data\":" + CtrlStatusJson() + "}");
                return;
            }
            if (path == "/api/log/tail")
            {
                if (method != "GET") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, "{\"code\":0,\"data\":" + CtrlLogTailJson(q) + "}");
                return;
            }
            if (path == "/api/screenshot")
            {
                if (method != "GET") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlScreenshot(ctx, q);
                return;
            }
            if (path.StartsWith("/api/restart/"))
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                string target = path.Substring("/api/restart/".Length).Trim().ToLowerInvariant();
                CtrlWriteJson(ctx, 200, CtrlRestartJson(target));
                return;
            }
            if (path == "/api/napcat/recover")
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, CtrlNapCatRecoverJson());
                return;
            }
            if (path == "/api/notify/test")
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, CtrlNotifyTestJson());
                return;
            }
            if (path == "/api/selfupdate")
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, CtrlSelfUpdateJson(q));
                return;
            }
            if (path == "/api/selfupdate/status")
            {
                if (method != "GET") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                CtrlWriteJson(ctx, 200, "{\"code\":0,\"data\":" + CtrlSelfUpdateStatusJson() + "}");
                return;
            }
            if (path == "/api/consoles/detach")
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                int released = MainForm.DetachConsolesFromApi();
                G.Log("[ctrl] POST /api/consoles/detach -> released " + released);
                CtrlWriteJson(ctx, 200, "{\"code\":0,\"data\":{\"detached\":true,\"releasedCount\":" + released + "},\"message\":\"detached\"}");
                return;
            }
            if (path == "/api/exit")
            {
                if (method != "POST") { CtrlWriteJson(ctx, 405, "{\"code\":405,\"data\":null,\"message\":\"method not allowed\"}"); return; }
                bool ok = MainForm.ExitFromApi();
                G.Log("[ctrl] POST /api/exit -> " + (ok ? "accepted" : "rejected"));
                if (!ok) CtrlWriteJson(ctx, 200, "{\"code\":412,\"data\":null,\"message\":\"manager form not ready\"}");
                else CtrlWriteJson(ctx, 200, "{\"code\":0,\"data\":{\"accepted\":true},\"message\":\"exiting\"}");
                return;
            }
            CtrlWriteJson(ctx, 404, "{\"code\":404,\"data\":null,\"message\":\"not found\"}");
        }

        // ---- /api/status：独立 DTO，绝不扩 MonitorSnap（MonitorLoop 每拍整体重建，加字段会被清零） ----
        private static string CtrlStatusJson()
        {
            MonitorSnap s = null;
            try { s = MainForm.SnapCopy(); } catch { }
            StringBuilder sb = new StringBuilder(512);
            sb.Append('{');
            sb.Append("\"ready\":").Append(s != null && s.Ready ? "true" : "false");
            sb.Append(",\"ddbot\":{\"running\":").Append(s != null && s.DdRunning ? "true" : "false")
              .Append(",\"pid\":").Append(s != null ? s.DdPid.ToString() : "0")
              .Append(",\"text\":\"").Append(J(s != null ? s.DdText : "")).Append("\"}");
            sb.Append(",\"napcat\":{\"running\":").Append(s != null && s.NapRunning ? "true" : "false")
              .Append(",\"text\":\"").Append(J(s != null ? s.NapText : "")).Append("\"}");
            sb.Append(",\"ddscreen\":{\"running\":").Append(s != null && s.DdsRunning ? "true" : "false")
              .Append(",\"text\":\"").Append(J(s != null ? s.DdsText : "")).Append("\"}");
            sb.Append(",\"server\":\"").Append(J(s != null ? s.ServerText : "")).Append('"');

            // 管理器自身进程
            int pid = 0, sess = 0;
            try { pid = Process.GetCurrentProcess().Id; } catch { }
            try { sess = Process.GetCurrentProcess().SessionId; } catch { }
            sb.Append(",\"manager\":{\"pid\":").Append(pid)
              .Append(",\"sessionId\":").Append(sess)
              .Append(",\"localR\":").Append(SelfUpdate.LocalR())
              .Append(",\"version\":\"").Append(J(SelfUpdate.LocalDisplay())).Append("\"}");

            // QQ 进程
            int[] qq = new int[0];
            try { qq = Util.GetProcessIdsByName("QQ"); } catch { if (qq == null) qq = new int[0]; }
            sb.Append(",\"qq\":{\"running\":").Append(qq.Length > 0 ? "true" : "false").Append(",\"pids\":[").Append(JoinInts(qq)).Append("]}");

            // 15630 连接态：只认"有没有一条连着我方监听端口的连接"，不认 OfflineWS（那是管理器自己的注入连接）
            bool wsRin = false;
            try { wsRin = Net.HasInboundWsConnection(); } catch { }
            sb.Append(",\"ws\":{\"connected\":").Append(wsRin ? "true" : "false")
              .Append(",\"addr\":\"").Append(J(Util.SafeCfg("DDBotWsAddr"))).Append("\"}");

            // 二维码 mtime
            string qr = "";
            long qrTicks = 0;
            try { qr = Util.EffectiveQrPngPath(); if (!string.IsNullOrEmpty(qr) && File.Exists(qr)) qrTicks = File.GetLastWriteTimeUtc(qr).Ticks; } catch { }
            sb.Append(",\"qr\":{\"path\":\"").Append(J(qr)).Append("\",\"mtimeTicks\":").Append(qrTicks).Append('}');

            // 冷却/静默标志
            long mute = 0, qrCool = 0, recoverCool = 0;
            try { mute = MainForm.SafeTicks(delegate { return G.NapCatMuteUntil; }); } catch { }
            try { qrCool = MainForm.SafeTicks(delegate { return G.LastQrNotifyAt; }); } catch { }
            try { recoverCool = MainForm.SafeTicks(delegate { return G.NapCatRecoverAt; }); } catch { }
            sb.Append(",\"cooldown\":{\"napCatMuteUntilTicks\":").Append(mute)
              .Append(",\"lastQrNotifyTicks\":").Append(qrCool)
              .Append(",\"napCatRecoverTicks\":").Append(recoverCool)
              .Append(",\"recoverFail\":").Append(G.NapCatRecoverFail)
              .Append('}');

            sb.Append(",\"napAlive\":").Append(Util.SafeBool(delegate { return Util.IsNapCatAlive(null); }) ? "true" : "false");
            sb.Append(",\"dockedConsoles\":").Append(ConsoleDockManager.DockedCount);
            sb.Append('}');
            return sb.ToString();
        }

        private static string JoinInts(int[] a)
        {
            if (a == null || a.Length == 0) return "";
            StringBuilder sb = new StringBuilder(a.Length * 6);
            for (int i = 0; i < a.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(a[i]);
            }
            return sb.ToString();
        }

        private static string CtrlLogTailJson(NameValueCollection q)
        {
            int n;
            if (!int.TryParse(q["n"], out n)) n = 50;
            if (n < 1) n = 1;
            if (n > 500) n = 500;   // 夹紧：不允许一次把整个队列端出去、也不允许 n=0 空转
            string[] all;
            long ver;
            all = G.DrainLog(out ver);   // 快照，不改队列
            int start = all.Length > n ? all.Length - n : 0;
            StringBuilder sb = new StringBuilder(64 + n * 48);
            sb.Append("{\"total\":").Append(all.Length).Append(",\"version\":").Append(ver).Append(",\"lines\":[");
            for (int i = start; i < all.Length; i++)
            {
                if (i > start) sb.Append(',');
                sb.Append('"').Append(J(all[i])).Append('"');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string CtrlRestartJson(string target)
        {
            MainForm.RestartOutcome o;
            if (target == "ddbot") o = MainForm.RestartFromApi(0);
            else if (target == "napcat") o = MainForm.RestartFromApi(1);
            else if (target == "ddscreen") o = MainForm.RestartFromApi(2);
            else if (target == "all") o = MainForm.RestartFromApi(3);
            else return "{\"code\":404,\"data\":null,\"message\":\"unknown restart target\"}";
            string name = target;
            G.Log("[ctrl] POST /api/restart/" + name + " -> " + o);
            int code;
            string msg;
            if (o == MainForm.RestartOutcome.Started) { code = 0; msg = "started"; }
            else if (o == MainForm.RestartOutcome.BusySkipped) { code = 409; msg = "busy"; }
            else { code = 412; msg = "precondition failed"; }
            return "{\"code\":" + code + ",\"data\":{\"target\":\"" + J(name) + "\",\"outcome\":\"" + o + "\"},\"message\":\"" + msg + "\"}";
        }

        private static string CtrlNapCatRecoverJson()
        {
            bool ok = false;
            try { ok = MainForm.RecoverNapCatFromApi(); } catch (Exception ex) { G.Log("[ctrl] napcat/recover 异常: " + ex.Message); }
            G.Log("[ctrl] POST /api/napcat/recover -> " + (ok ? "accepted" : "rejected"));
            if (!ok) return "{\"code\":412,\"data\":null,\"message\":\"recover not started (isolation, busy, or cooldown)\"}";
            return "{\"code\":0,\"data\":{\"accepted\":true},\"message\":\"accepted\"}";
        }

        private static string CtrlNotifyTestJson()
        {
            try { SendNotifyAsync("管理器测试通知", "这是一条来自 HTTP 控制接口的测试通知（" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "）"); }
            catch (Exception ex) { G.Log("[ctrl] notify/test 异常: " + ex.Message); return "{\"code\":500,\"data\":null,\"message\":\"notify dispatch failed\"}"; }
            G.Log("[ctrl] POST /api/notify/test -> 已投递后台发送");
            return "{\"code\":0,\"data\":{\"queued\":true},\"message\":\"queued\"}";
        }

        private static string CtrlSelfUpdateJson(NameValueCollection q)
        {
            string fs = q != null ? (q["force"] ?? "") : "";
            bool force = fs == "1" || string.Equals(fs, "true", StringComparison.OrdinalIgnoreCase);
            bool started = SelfUpdate.StartAutoUpdate(force);
            G.Log("[ctrl] POST /api/selfupdate" + (force ? "?force=1" : "") + " -> " + (started ? "started" : "busy"));
            if (!started)
            {
                SelfUpdate.StatusSnap st = SelfUpdate.GetStatus();
                return "{\"code\":409,\"data\":{\"accepted\":false,\"state\":\"" + J(st.State) + "\"},\"message\":\"busy\"}";
            }
            return "{\"code\":0,\"data\":{\"accepted\":true,\"force\":" + (force ? "true" : "false")
                + ",\"localR\":" + SelfUpdate.LocalR() + ",\"version\":\"" + J(SelfUpdate.LocalDisplay())
                + "\"},\"message\":\"started\"}";
        }

        private static string CtrlSelfUpdateStatusJson()
        {
            SelfUpdate.StatusSnap st = SelfUpdate.GetStatus();
            StringBuilder sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"state\":\"").Append(J(st.State)).Append('"');
            sb.Append(",\"busy\":").Append(st.Busy ? "true" : "false");
            sb.Append(",\"localR\":").Append(st.LocalR);
            sb.Append(",\"version\":\"").Append(J(SelfUpdate.LocalDisplay())).Append('"');
            sb.Append(",\"remoteR\":").Append(st.RemoteR);
            sb.Append(",\"tag\":\"").Append(J(st.Tag)).Append('"');
            sb.Append(",\"releaseName\":\"").Append(J(st.ReleaseName)).Append('"');
            sb.Append(",\"error\":\"").Append(J(st.Err)).Append('"');
            sb.Append(",\"updatedAt\":\"").Append(J(st.UpdatedAt)).Append('"');
            sb.Append('}');
            return sb.ToString();
        }

        // 截图：整屏 CopyFromScreen -> JPEG -> base64（?q= 夹紧 [1,100]）
        private static void CtrlScreenshot(HttpListenerContext ctx, NameValueCollection q)
        {
            int quality = 70;
            string qs = q["q"];
            int qv;
            if (!string.IsNullOrEmpty(qs) && int.TryParse(qs, out qv))
            {
                quality = qv < 1 ? 1 : (qv > 100 ? 100 : qv);
            }
            try
            {
                System.Drawing.Rectangle r = System.Windows.Forms.SystemInformation.VirtualScreen;
                long tag = 0L;
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                    using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
                    {
                        System.Drawing.Imaging.ImageCodecInfo[] codecs = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders();
                        System.Drawing.Imaging.ImageCodecInfo jpg = null;
                        foreach (System.Drawing.Imaging.ImageCodecInfo ci in codecs)
                            if (ci.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid) { jpg = ci; break; }
                        using (System.Drawing.Imaging.EncoderParameters p = new System.Drawing.Imaging.EncoderParameters(1))
                        {
                            p.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                            bmp.Save(ms, jpg, p);
                        }
                        tag = ms.Length;
                        string b64 = Convert.ToBase64String(ms.ToArray());
                        string body = "{\"code\":0,\"data\":{\"format\":\"jpeg\",\"quality\":" + quality
                            + ",\"width\":" + r.Width + ",\"height\":" + r.Height
                            + ",\"bytes\":" + tag + ",\"base64\":\"" + b64 + "\"}}";
                        CtrlWriteJson(ctx, 200, body);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                G.Log("[ctrl] 截图失败: " + ex.Message);
                CtrlWriteJson(ctx, 500, "{\"code\":500,\"data\":null,\"message\":\"screenshot failed\"}");
            }
        }


        internal static Action<string, string, byte[], string> NotifyCaptureForTest = null;

        private static string EscapeHtml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;")
                    .Replace("\"", "&quot;")
                    .Replace("\r\n", "\n")
                    .Replace("\r", "\n")
                    .Replace("\n", "<br/>");
        }

        private static string BuildQrHtmlBody(string bodyText, string qrCaption)
        {
            StringBuilder html = new StringBuilder();
            html.Append("<!DOCTYPE html><html><body style=\"font-family:Microsoft YaHei,Segoe UI,sans-serif;font-size:14px;line-height:1.6;color:#222;\">");
            html.Append("<div>").Append(EscapeHtml(bodyText)).Append("</div>");
            html.Append("<div style=\"margin-top:16px;padding:12px;border:1px solid #e5e7eb;border-radius:6px;background:#fafafa;display:inline-block;\">");
            html.Append("<img src=\"cid:qr@ddbot\" alt=\"登录二维码\" style=\"max-width:280px;display:block;border:1px solid #ddd;padding:6px;background:#fff;\"/>");
            if (!string.IsNullOrEmpty(qrCaption))
                html.Append("<div style=\"margin-top:8px;font-size:12px;color:#555;\">").Append(EscapeHtml(qrCaption)).Append("</div>");
            html.Append("</div></body></html>");
            return html.ToString();
        }

        internal static string BuildMimeMessageWithInlinePng(string fromHeader, string to, string subject, string bodyText, byte[] pngBytes, string qrCaption)
        {
            StringBuilder msg = new StringBuilder();
            msg.Append("From: ").Append(fromHeader ?? "").Append("\r\n");
            msg.Append("To: <").Append(to ?? "").Append(">\r\n");
            msg.Append("Subject: =?utf-8?B?").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(subject ?? ""))).Append("?=\r\n");
            msg.Append("MIME-Version: 1.0\r\n");

            if (pngBytes == null || pngBytes.Length == 0)
            {
                msg.Append("Content-Type: text/plain; charset=utf-8\r\n");
                msg.Append("Content-Transfer-Encoding: base64\r\n");
                msg.Append("\r\n");
                msg.Append(Util.FoldBase64(bodyText ?? ""));
                return msg.ToString();
            }

            string relBoundary = "----=_DDBOT_REL_" + Guid.NewGuid().ToString("N");
            string altBoundary = "----=_DDBOT_ALT_" + Guid.NewGuid().ToString("N");
            string plainFull = string.IsNullOrEmpty(qrCaption) ? (bodyText ?? "") : ((bodyText ?? "") + "\r\n\r\n" + qrCaption);
            string htmlFull = BuildQrHtmlBody(bodyText ?? "", qrCaption);

            msg.Append("Content-Type: multipart/related; boundary=\"").Append(relBoundary).Append("\"; type=\"multipart/alternative\"\r\n");
            msg.Append("\r\n");

            msg.Append("--").Append(relBoundary).Append("\r\n");
            msg.Append("Content-Type: multipart/alternative; boundary=\"").Append(altBoundary).Append("\"\r\n");
            msg.Append("\r\n");

            msg.Append("--").Append(altBoundary).Append("\r\n");
            msg.Append("Content-Type: text/plain; charset=utf-8\r\n");
            msg.Append("Content-Transfer-Encoding: base64\r\n");
            msg.Append("\r\n");
            msg.Append(Util.FoldBase64(plainFull));

            msg.Append("--").Append(altBoundary).Append("\r\n");
            msg.Append("Content-Type: text/html; charset=utf-8\r\n");
            msg.Append("Content-Transfer-Encoding: base64\r\n");
            msg.Append("\r\n");
            msg.Append(Util.FoldBase64(htmlFull));

            msg.Append("--").Append(altBoundary).Append("--\r\n");

            msg.Append("--").Append(relBoundary).Append("\r\n");
            msg.Append("Content-Type: image/png; name=\"qrcode.png\"\r\n");
            msg.Append("Content-Transfer-Encoding: base64\r\n");
            msg.Append("Content-Disposition: inline; filename=\"qrcode.png\"\r\n");
            msg.Append("Content-ID: <qr@ddbot>\r\n");
            msg.Append("\r\n");
            msg.Append(Util.FoldBase64Bytes(pngBytes));

            msg.Append("--").Append(relBoundary).Append("--\r\n");
            return msg.ToString();
        }

        // SMTP 465 隐式 SSL 原生客户端（SmtpClient 不支持 465，必须 SslStream 手写会话）
        public static void SendSmtp465(string to, string subject, string bodyText, byte[] pngBytes = null, string qrCaption = null)
        {
            string host = G.CfgGet("SmtpHost");
            using (TcpClient tcp = new TcpClient(host, 465))
            using (SslStream ssl = new SslStream(tcp.GetStream(), false))
            {
                ssl.AuthenticateAsClient(host);
                using (StreamReader reader = new StreamReader(ssl, Encoding.UTF8))
                using (StreamWriter writer = new StreamWriter(ssl, new UTF8Encoding(false)))
                {
                    writer.NewLine = "\r\n"; writer.AutoFlush = true;
                    Func<string> readReply = delegate
                    {
                        string last = "";
                        while (true)
                        {
                            string line = reader.ReadLine();
                            if (line == null) throw new Exception("connection closed");
                            last = line;
                            if (line.Length >= 4 && line[3] == ' ') break;
                        }
                        return last;
                    };
                    Func<string, string> sendCmd = delegate(string c) { writer.WriteLine(c); return readReply(); };
                    string r = readReply();
                    if (!r.StartsWith("220")) throw new Exception("greeting: " + r);
                    r = sendCmd("EHLO ddbot-relay");
                    if (!r.StartsWith("250")) throw new Exception("EHLO: " + r);
                    string u64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(G.CfgGet("SmtpUser")));
                    string p64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(G.CfgGet("SmtpPass")));
                    r = sendCmd("AUTH LOGIN");
                    if (!r.StartsWith("334")) throw new Exception("AUTH: " + r);
                    r = sendCmd(u64);
                    if (!r.StartsWith("334")) throw new Exception("AUTH user: " + r);
                    r = sendCmd(p64);
                    if (!r.StartsWith("235")) throw new Exception("AUTH pass: " + r);
                    r = sendCmd("MAIL FROM:<" + G.CfgGet("MailFrom") + ">");
                    if (!r.StartsWith("250")) throw new Exception("MAIL FROM: " + r);
                    r = sendCmd("RCPT TO:<" + to + ">");
                    if (!r.StartsWith("250")) throw new Exception("RCPT TO: " + r);
                    r = sendCmd("DATA");
                    if (!r.StartsWith("354")) throw new Exception("DATA: " + r);
                    string fn = G.CfgGet("MailFromName");
                    string fromHeader = "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(fn)) + "?= <" + G.CfgGet("MailFrom") + ">";
                    writer.Write(BuildMimeMessageWithInlinePng(fromHeader, to, subject, bodyText, pngBytes, qrCaption));
                    r = sendCmd(".");
                    if (!r.StartsWith("250")) throw new Exception("body: " + r);
                    sendCmd("QUIT");
                }
            }
        }

        // 587 用 STARTTLS；25 多数是明文或仅在握手时升级，强行 EnableSsl 必失败
        public static void SendSmtpStartTls(string to, string subject, string bodyText, int port, byte[] pngBytes = null, string qrCaption = null)
        {
            using (System.Net.Mail.MailMessage msg = new System.Net.Mail.MailMessage())
            {
                msg.From = new System.Net.Mail.MailAddress(G.CfgGet("MailFrom"), G.CfgGet("MailFromName"));
                msg.To.Add(to);
                msg.Subject = subject;
                msg.SubjectEncoding = Encoding.UTF8;
                if (pngBytes == null || pngBytes.Length == 0)
                {
                    msg.Body = bodyText;
                    msg.BodyEncoding = Encoding.UTF8;
                }
                else
                {
                    string plainFull = string.IsNullOrEmpty(qrCaption) ? (bodyText ?? "") : ((bodyText ?? "") + "\r\n\r\n" + qrCaption);
                    System.Net.Mail.AlternateView plainView = System.Net.Mail.AlternateView.CreateAlternateViewFromString(plainFull, Encoding.UTF8, "text/plain");
                    System.Net.Mail.AlternateView htmlView = System.Net.Mail.AlternateView.CreateAlternateViewFromString(BuildQrHtmlBody(bodyText ?? "", qrCaption), Encoding.UTF8, "text/html");
                    MemoryStream imgStream = new MemoryStream(pngBytes);
                    System.Net.Mail.LinkedResource qrRes = new System.Net.Mail.LinkedResource(imgStream, "image/png");
                    qrRes.ContentId = "qr@ddbot";
                    qrRes.TransferEncoding = System.Net.Mime.TransferEncoding.Base64;
                    qrRes.ContentType.Name = "qrcode.png";
                    htmlView.LinkedResources.Add(qrRes);
                    msg.AlternateViews.Add(plainView);
                    msg.AlternateViews.Add(htmlView);
                }
                using (System.Net.Mail.SmtpClient smtp = new System.Net.Mail.SmtpClient(G.CfgGet("SmtpHost"), port))
                {
                    smtp.EnableSsl = (port == 587);
                    if (!string.IsNullOrEmpty(G.CfgGet("SmtpUser")) && !string.IsNullOrEmpty(G.CfgGet("SmtpPass")))
                        smtp.Credentials = new NetworkCredential(G.CfgGet("SmtpUser"), G.CfgGet("SmtpPass"));
                    smtp.Timeout = 15000;
                    smtp.Send(msg);
                }
            }
        }

        public static string SendRelayMail(string to, string subject, string bodyText, List<int> ports, byte[] pngBytes = null, string qrCaption = null)
        {
            // 凭据缺失时给出明确中文提示，而不是 .NET 的"参数 address 不能是空字符串"
            if (string.IsNullOrEmpty(to)) throw new Exception("收件人未配置（设置-邮件凭据）");
            if (string.IsNullOrEmpty(G.CfgGet("MailFrom"))) throw new Exception("发件邮箱未配置（设置-邮件凭据）");
            if (string.IsNullOrEmpty(G.CfgGet("SmtpUser")) || string.IsNullOrEmpty(G.CfgGet("SmtpPass")))
                throw new Exception("SMTP 账号或授权码未配置（设置-邮件凭据）");
            string lastErr = "";
            foreach (int port in ports)
            {
                try
                {
                    if (port == 465) SendSmtp465(to, subject, bodyText, pngBytes, qrCaption);
                    else SendSmtpStartTls(to, subject, bodyText, port, pngBytes, qrCaption);
                    return port.ToString();
                }
                catch (Exception ex) { lastErr = "[" + port + "] " + ex.Message; }
            }
            throw new Exception(lastErr);
        }

        // ================= 通知发送（后台线程走中继，UI 不阻塞；含图直接走 MIME 直发） =================
        public static void SendNotifyAsync(string title, string body)
        {
            SendNotifyAsync(title, body, null, null);
        }

        public static void SendNotifyAsync(string title, string body, byte[] pngBytes, string qrCaption)
        {
            if (NotifyCaptureForTest != null)
            {
                NotifyCaptureForTest(title, body, pngBytes, qrCaption);
                return;
            }
            Task.Run(delegate
            {
                try
                {
                    string to = G.CfgGet("NotifyTo");
                    if (string.IsNullOrEmpty(to)) { G.Log("未配置收件人，通知未发送"); return; }
                    string url = "http://127.0.0.1:" + G.CfgGet("RelayPort") + "/send?mail=" + Uri.EscapeDataString(to)
                        + "&title=" + Uri.EscapeDataString(title) + "&text=" + Uri.EscapeDataString(body);
                    if (!string.IsNullOrEmpty(qrCaption))
                        url += "&caption=" + Uri.EscapeDataString(qrCaption);
                    string resp = null;
                    if (pngBytes != null && pngBytes.Length > 0)
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.Proxy = null;
                        req.Method = "POST";
                        req.ContentType = "image/png";
                        req.ContentLength = pngBytes.Length;
                        req.Timeout = 40000;
                        req.ReadWriteTimeout = 40000;
                        req.ServicePoint.Expect100Continue = false;
                        using (Stream rs = req.GetRequestStream())
                            rs.Write(pngBytes, 0, pngBytes.Length);
                        using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
                        using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                            resp = sr.ReadToEnd();
                        G.Log("通知已投递(含二维码): " + title + " -> " + (resp == null ? "失败" : resp.Trim()));
                        return;
                    }
                    int code;
                    resp = HttpGet(url, null, 40000, out code);
                    G.Log("通知已投递: " + title + " -> " + (resp == null ? "失败" : resp.Trim()));
                }
                catch (Exception ex) { G.Log("通知发送异常: " + ex.Message); }
            });
        }

        // ================= 掉线事件注入（WS 抢占，DDBOT 服务端只留最后一条连接） =================
        public static WebSocket OfflineWS = null;

        public static void StopOfflineWS()
        {
            WebSocket ws = Interlocked.Exchange(ref OfflineWS, null);
            if (ws != null)
            {
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
                G.Log("已断开注入用 WS 连接（让位给 NapCat）");
            }
        }

        public static bool SendOfflineEventViaWS()
        {
            if (G.CfgGet("InjectOffline") != "1")
            {
                G.Log("掉线事件注入未开启（设置→组件路径 可开启；不影响正常使用）");
                return false;
            }
            if (string.IsNullOrEmpty(G.CfgGet("DDBotWsAddr"))) { G.Log("注入掉线事件：未配置 DDBOT WS 地址"); return false; }
            WebSocket ws = OfflineWS;
            try
            {
                if (ws == null || ws.State != WebSocketState.Open)
                {
                    // 旧连接已失效（NapCat 重连抢占/服务端断开）：清掉重建，避免拿死连接发帧
                    if (ws != null) { try { ws.Abort(); } catch { } try { ws.Dispose(); } catch { } OfflineWS = null; }
                    ClientWebSocket cws = new ClientWebSocket();
                    try { cws.Options.Proxy = null; } catch { }
                    ws = cws;   // 先挂引用：ConnectAsync 抛异常时 catch 里也能释放，不泄漏 socket
                    G.Log("注入 bot_offline 事件到 DDBOT (ws://" + G.CfgGet("DDBotWsAddr") + "/)...");
                    if (!string.IsNullOrEmpty(G.CfgGet("DDBotWsToken")))
                        cws.Options.SetRequestHeader("Authorization", "Bearer " + G.CfgGet("DDBotWsToken"));
                    Uri uri = new Uri("ws://" + G.CfgGet("DDBotWsAddr") + "/");
                    using (var cts = new CancellationTokenSource(8000))
                        cws.ConnectAsync(uri, cts.Token).GetAwaiter().GetResult();
                    if (cws.State != WebSocketState.Open) throw new Exception("连接状态异常: " + cws.State);
                    G.Log("  已抢占 DDBOT WS（NapCat 已被挤下线，此刻它本就不可用）");
                    OfflineWS = ws;
                }
                // 🔴 即使已有连接也必须每轮重发一帧：原实现 OfflineWS!=null 直接 return true，
                //    自动重启冷却期内后续掉线一帧都不发，静默。
                long ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                string frame = "{\"post_type\":\"notice\",\"notice_type\":\"bot_offline\",\"sub_type\":\"\",\"self_id\":0,\"user_id\":0,\"time\":" + ts + "}";
                byte[] bytes = Encoding.UTF8.GetBytes(frame);
                ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
                // 🔴 SendAsync 只把帧交给本机内核缓冲；是否触发 offline 模板以 DDBOT 日志/offline_notify.log 为准。
                G.Log("  bot_offline 帧已写入 WS（" + bytes.Length + " 字节；DDBOT 异步消费，执行结果以其日志/offline_notify.log 为准）");
                return true;
            }
            catch (Exception ex)
            {
                Exception e = ex;
                while (e.InnerException != null) e = e.InnerException;
                G.Log("注入失败: " + e.Message);
                OfflineWS = null;
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
                return false;
            }
        }

        // ================= GitHub Device Flow（后台轮询，UI 不卡） =================
        public static void StartDeviceFlow(string clientId)
        {
            int gen;
            lock (G.ResLock)
            {
                if (G.DevFlowBusy) return;
                G.DevFlowBusy = true;
                G.DevFlowCancel = false;
                G.DevFlowGen++;   // R14：新会话代次（取消/关闭/迟到结果据此作废）
                gen = G.DevFlowGen;
                MainForm.ResetDeviceFlowSession();   // R02：新一轮授权，清掉上一轮结束标记
            }
            G.Log("GitHub 登录：正在请求设备码...");
            Task.Run(delegate
            {
                // R14：结果发布前核对会话代次——取消/新会话后旧 done/code/error 一律丢弃
                Action<DevFlowResult> set = delegate(DevFlowResult r)
                {
                    r.Gen = gen;
                    lock (G.ResLock)
                    {
                        if (G.DevFlowGen != gen) return;   // 本会话已作废（用户取消/新会话/窗已关）
                        G.PendingDevFlow = r;
                    }
                };
                try
                {
                    string body = "client_id=" + Uri.EscapeDataString(clientId) + "&scope=repo";
                    int code;
                    string resp = HttpPostForm("https://github.com/login/device/code", body, out code);
                    if (code == 404)
                    {
                        set(new DevFlowResult { Stage = "badclient", Msg = "GitHub 返回 404：Client ID 无效（不存在或未启用 Device Flow）。" });
                        return;
                    }
                    if (resp == null) { set(new DevFlowResult { Stage = "error", Msg = "请求设备码失败（网络异常或超时）" }); return; }
                    Dictionary<string, object> d = JsonDict(resp);
                    string userCode = JsonStr(JsonGet(d, "user_code"));
                    string deviceCode = JsonStr(JsonGet(d, "device_code"));
                    string verifyUri = JsonStr(JsonGet(d, "verification_uri"));
                    if (string.IsNullOrEmpty(userCode) || string.IsNullOrEmpty(deviceCode))
                    { set(new DevFlowResult { Stage = "error", Msg = "GitHub 响应异常（未返回用户码）" }); return; }
                    set(new DevFlowResult { Stage = "code", UserCode = userCode, VerifyUri = string.IsNullOrEmpty(verifyUri) ? "https://github.com/login/device" : verifyUri });
                    int interval = 5; object iv = JsonGet(d, "interval");
                    if (iv != null) { try { interval = Math.Max(3, Convert.ToInt32(iv)); } catch { } }
                    DateTime deadline = DateTime.Now.AddSeconds(900);
                    while (DateTime.Now < deadline)
                    {
                        if (G.DevFlowCancel)
                        { set(new DevFlowResult { Stage = "error", Msg = "已取消本次授权。" }); return; }
                        Thread.Sleep(interval * 1000);
                        if (G.DevFlowCancel)
                        { set(new DevFlowResult { Stage = "error", Msg = "已取消本次授权。" }); return; }
                        string pbody = "client_id=" + Uri.EscapeDataString(clientId) + "&device_code=" + Uri.EscapeDataString(deviceCode)
                            + "&grant_type=urn:ietf:params:oauth:grant-type:device_code";
                        string pr = HttpPostForm("https://github.com/login/oauth/access_token", pbody, out code);
                        if (pr == null) continue;
                        Dictionary<string, object> pd = JsonDict(pr);
                        string at = JsonStr(JsonGet(pd, "access_token"));
                        if (!string.IsNullOrEmpty(at)) { set(new DevFlowResult { Stage = "done", Token = at }); return; }
                        string err = JsonStr(JsonGet(pd, "error"));
                        if (err == "authorization_pending") continue;
                        else if (err == "slow_down") interval += 5;
                        else if (err == "expired_token") { set(new DevFlowResult { Stage = "error", Msg = "用户码已过期，本次授权未完成" }); return; }
                        else if (err == "access_denied") { set(new DevFlowResult { Stage = "error", Msg = "已在浏览器中拒绝授权" }); return; }
                        else if ((err ?? "").Length > 0)
                        {
                            string em = err.Trim();
                            if (em.Length > 200) em = em.Substring(0, 200) + "…";
                            set(new DevFlowResult { Stage = "error", Msg = em.Length == 0 ? "授权失败" : "授权失败: " + em });
                            return;
                        }
                    }
                    set(new DevFlowResult { Stage = "error", Msg = "未在时限内完成授权（超时 15 分钟）" });
                }
                catch (Exception ex)
                {
                    set(new DevFlowResult { Stage = "error", Msg = "登录失败: " + ex.Message });
                }
            });
        }

        public static string HttpPostForm(string url, string body, out int statusCode)
        {
            statusCode = 0;
            byte[] data = Encoding.UTF8.GetBytes(body);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpWebRequest req = null;
                try
                {
                    req = CreateHttpRequest(url, attempt > 0);
                    req.Method = "POST";
                    req.UserAgent = "DDBOT-Manager";
                    req.ContentType = "application/x-www-form-urlencoded";
                    req.Accept = "application/json";
                    req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                    req.ContentLength = data.Length;
                    using (Stream rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        statusCode = (int)resp.StatusCode;
                        using (var rs = resp.GetResponseStream())
                        using (var sr = new StreamReader(rs, Encoding.UTF8))
                            return sr.ReadToEnd();
                    }
                }
                catch (WebException wex)
                {
                    string deadKey;
                    if (attempt == 0 && ShouldBypassProxyAndRetry(wex, req, out deadKey))
                    {
                        RecordReactiveProxyFallback(deadKey);
                        continue;
                    }
                    HttpWebResponse er = wex.Response as HttpWebResponse;
                    if (er != null) { statusCode = (int)er.StatusCode; try { using (var rs = er.GetResponseStream()) using (var sr = new StreamReader(rs)) return sr.ReadToEnd(); } catch { } }
                    return null;
                }
                catch { return null; }
            }
            return null;
        }
    }
}
