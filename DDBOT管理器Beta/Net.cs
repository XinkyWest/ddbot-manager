// Net.cs - 下载器、GitHub API、邮件中继（SMTP 465/587/25 容错）、通知发送、WS 注入、Device Flow
using System;
using System.Collections.Generic;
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
                try { if (File.Exists(part)) File.Delete(part); } catch { }
                if (G.DlCancel) throw new DownloadCancelledException();
                rep(tag + "下载中（流式，实时进度）...");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = ua ?? "DDBOT-Manager";
                req.AllowAutoRedirect = true;
                req.Timeout = 30000;
                req.ReadWriteTimeout = 120000;
                ApplyRequestHeaders(req, headers, token);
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
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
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
                HttpWebResponse er = wex.Response as HttpWebResponse;
                if (er != null) { statusCode = (int)er.StatusCode; try { using (var rs = er.GetResponseStream()) using (var sr = new StreamReader(rs)) return sr.ReadToEnd(); } catch { } }
                return null;
            }
            catch { return null; }
        }

        /// 只取响应头（HEAD）：GitHub 用 Link 头里的 rel="last" 给出**分页总页数**，
        /// 据此换算真实总数——否则 per_page=100 会被当成"仓库一共 100 个版本"（2026-10-09 用户反馈）。
        public static bool FetchHeaders(string url, string token, int timeoutMs, out Dictionary<string, string> respHeaders)
        {
            respHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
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
            catch { return false; }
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
            // 🔴 防误杀（用户实测 Token 反复被清）：401 也可能来自网络中间设备/代理干扰，
            // 不一定是 Token 失效——先单独直连轻量端点 rate_limit 重试验证一次：
            //   重试 200 = 首次 401 是偶发（保留 Token，不清）；
            //   重试 401 = 确认失效（清除并触发重新登录）；
            //   重试网络失败(0/异常) = 无法确认（保留 Token，日志提示下次再验）。
            string tok = G.CfgGet("GithubToken").Trim();
            if (tok.Length > 0)
            {
                int code = RateLimitProbe != null ? RateLimitProbe(tok) : DefaultRateLimitProbe(tok);
                if (code >= 200 && code < 300)
                {
                    G.Log("Token 重试验证通过（首次 401 疑似网络/代理干扰）——已保留 Token 不清除");
                    TokenInvalidWarned = false;
                    return;
                }
                if (code != 401)
                {
                    G.Log("Token 重试验证网络异常(HTTP " + code + ")——无法确认失效，已保留 Token（下次访问再验）");
                    return;
                }
                G.Log("Token 重试验证仍为 401，确认已失效（" + (tok.Length > 12 ? tok.Substring(0, 12) + "…" : tok) + "）");
            }
            ConfigForm.SetTokenAndSave("");
            G.Log("失效 Token 已自动清除（ini + 输入框）——请点『登录获取』重新授权");
            G.Ui(delegate
            {
                string cid = Util.GetGithubClientId();
                if (cid.Length == 0)
                {
                    G.Log("未配置 GitHub Client ID，无法自动重新登录——请在版本更新页点『登录获取』按向导配置一次（之后即可全自动）");
                    return;
                }
                if (G.DevFlowBusy) { G.Log("重新登录流程已在进行中，跳过自动触发"); return; }
                G.Log("自动发起重新登录：浏览器将打开 GitHub 授权页（用户码见弹窗）");
                StartDeviceFlow(cid);
            });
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
                    lastErr = "认证失败(HTTP 401)：Token 无效或已过期——请重新『登录获取』或清空 Token";
                    if (a.Token.Length > 0 && IsGitHubApiUrl(a.Url) && !TokenInvalidWarned)
                    {
                        TokenInvalidWarned = true;
                        G.Log("GitHub Token 已失效(401)：已自动清除并触发重新登录；本次查询继续用匿名/镜像完成。");
                        AutoClearInvalidToken();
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
                G.Log("GitHub Token 已失效(401)：本次已自动用匿名/镜像降级重试；请重新『登录获取』或清空 Token 后保存。");
            }
            return null;
        }

        // ================= 镜像测速（后台线程执行，结果投递 UI） =================
        // 同步并发测速（下载线程用：镜像选「自动」时下载前实测一遍取最快源，用户定版 2026-10-12）。
        // 并发探测把总耗时压到单点超时上限（~6s）；返回 镜像->延迟ms（失败=-1）。
        public static Dictionary<string, int> MirrorSpeedTestSync(List<string> targets)
        {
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
                        lock (G.ResLock) { G.PendingMirrorPick = best; }
                        G.Log("已自动选择延迟最低的镜像: " + best + " (" + bestMs + " ms)");
                    }
                    else G.Log("所有镜像均测速失败，请检查网络（已保留当前选择）");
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

        private static void RelayLoop()
        {
            List<int> ports = new List<int>();
            foreach (string p in G.CfgGet("SmtpPorts").Split(','))
            {
                int pi; if (int.TryParse(p.Trim(), out pi)) ports.Add(pi);
            }
            if (ports.Count == 0) ports.AddRange(new int[] { 465, 587, 25 });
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
                    string portUsed = SendRelayMail(mail, title, text, ports);
                    string body = "{\"ok\":true,\"port\":" + portUsed + "}";
                    G.Sent++;
                    G.Log("中继 OK(port " + portUsed + ") -> " + mail);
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

        // SMTP 465 隐式 SSL 原生客户端（SmtpClient 不支持 465，必须 SslStream 手写会话）
        public static void SendSmtp465(string to, string subject, string bodyText)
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
                    writer.WriteLine("From: =?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(fn)) + "?= <" + G.CfgGet("MailFrom") + ">");
                    writer.WriteLine("To: <" + to + ">");
                    writer.WriteLine("Subject: =?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(subject)) + "?=");
                    writer.WriteLine("MIME-Version: 1.0");
                    writer.WriteLine("Content-Type: text/plain; charset=utf-8");
                    writer.WriteLine("Content-Transfer-Encoding: base64");
                    writer.WriteLine("");
                    writer.Write(Util.FoldBase64(bodyText));
                    r = sendCmd(".");
                    if (!r.StartsWith("250")) throw new Exception("body: " + r);
                    sendCmd("QUIT");
                }
            }
        }

        // 587 用 STARTTLS；25 多数是明文或仅在握手时升级，强行 EnableSsl 必失败
        public static void SendSmtpStartTls(string to, string subject, string bodyText, int port)
        {
            using (System.Net.Mail.MailMessage msg = new System.Net.Mail.MailMessage())
            {
                msg.From = new System.Net.Mail.MailAddress(G.CfgGet("MailFrom"), G.CfgGet("MailFromName"));
                msg.To.Add(to);
                msg.Subject = subject; msg.Body = bodyText;
                msg.SubjectEncoding = Encoding.UTF8; msg.BodyEncoding = Encoding.UTF8;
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

        public static string SendRelayMail(string to, string subject, string bodyText, List<int> ports)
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
                    if (port == 465) SendSmtp465(to, subject, bodyText);
                    else SendSmtpStartTls(to, subject, bodyText, port);
                    return port.ToString();
                }
                catch (Exception ex) { lastErr = "[" + port + "] " + ex.Message; }
            }
            throw new Exception(lastErr);
        }

        // ================= 通知发送（后台线程走中继，UI 不阻塞） =================
        public static void SendNotifyAsync(string title, string body)
        {
            Task.Run(delegate
            {
                try
                {
                    string to = G.CfgGet("NotifyTo");
                    if (string.IsNullOrEmpty(to)) { G.Log("未配置收件人，通知未发送"); return; }
                    string url = "http://127.0.0.1:" + G.CfgGet("RelayPort") + "/send?mail=" + Uri.EscapeDataString(to)
                        + "&title=" + Uri.EscapeDataString(title) + "&text=" + Uri.EscapeDataString(body);
                    int code;
                    string resp = HttpGet(url, null, 40000, out code);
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
                G.Log("注入掉线事件：未启用（InjectOffline='" + G.CfgGet("InjectOffline") + "'，需设为 1）");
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
                    ws = cws;   // 先挂上引用：ConnectAsync 抛异常时 catch 里也能 Abort/Dispose，不泄漏 socket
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
                //    自动重启冷却期内（NapCatQrRecover 提前 return 不断 WS）后续掉线一帧都不发，静默。
                long ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                string frame = "{\"post_type\":\"notice\",\"notice_type\":\"bot_offline\",\"sub_type\":\"\",\"self_id\":0,\"user_id\":0,\"time\":" + ts + "}";
                byte[] bytes = Encoding.UTF8.GetBytes(frame);
                ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
                // 🔴 措辞修正：SendAsync 只把帧交给本机内核缓冲，DDBOT 异步读取后才算送达；
                //    是否真正触发 offline 模板以 DDBOT 日志/offline_notify.log 为准（2026-11-20 实锤）。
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
            lock (G.ResLock)
            {
                if (G.DevFlowBusy) return;
                G.DevFlowBusy = true;
                G.DevFlowCancel = false;
            }
            G.Log("GitHub 登录：正在请求设备码...");
            Task.Run(delegate
            {
                Action<DevFlowResult> set = delegate(DevFlowResult r) { lock (G.ResLock) { G.PendingDevFlow = r; } };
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
                        { set(new DevFlowResult { Stage = "error", Msg = "已取消。重新点击「登录获取」可再次发起。" }); return; }
                        Thread.Sleep(interval * 1000);
                        if (G.DevFlowCancel)
                        { set(new DevFlowResult { Stage = "error", Msg = "已取消。重新点击「登录获取」可再次发起。" }); return; }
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
                        else if (err == "expired_token") { set(new DevFlowResult { Stage = "error", Msg = "用户码已过期，请重新点击「登录获取」" }); return; }
                        else if (err == "access_denied") { set(new DevFlowResult { Stage = "error", Msg = "已在浏览器中拒绝授权" }); return; }
                        else if (err.Length > 0) { set(new DevFlowResult { Stage = "error", Msg = "授权失败: " + err }); return; }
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
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.UserAgent = "DDBOT-Manager";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Accept = "application/json";
                req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                byte[] data = Encoding.UTF8.GetBytes(body);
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
                HttpWebResponse er = wex.Response as HttpWebResponse;
                if (er != null) { statusCode = (int)er.StatusCode; try { using (var rs = er.GetResponseStream()) using (var sr = new StreamReader(rs)) return sr.ReadToEnd(); } catch { } }
                return null;
            }
            catch { return null; }
        }
    }
}
