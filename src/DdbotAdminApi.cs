// DdbotAdminApi.cs - 对接新版 DDBOT Admin HTTP API（旧版未启用或 404 时静默降级为兼容模式）
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace DDBOTManager
{
    public class PushItem
    {
        public string Time = "";
        public string Site = "";
        public string Type = "";
        public long GroupCode;
        public string Target = "";
        public string Summary = "";
        public string Status = "";
    }

    public class SubItem
    {
        public string Site = "";
        public string ID = "";
        public string Type = "";
        public long GroupCode;
        public string Name = "";
    }

    public static class DdbotAdminApi
    {
        // 测试注入点（生产恒为 null，供本地 HttpListener 单元测试使用）
        internal static string BaseUrlOverride = null;
        internal static string TokenOverride = null;

        private static readonly object probeLock = new object();
        private static volatile bool probing = false;
        private static DateTime lastProbeAt = DateTime.MinValue;
        private static volatile bool available = false;
        private static bool? oneBotOnline = null;
        private static long uptimeSec = 0;
        private static string lastBaseUrl = "";
        private static string modeText = "未检测（兼容模式）";

        public static bool Available { get { return available; } }
        public static bool? OneBotOnline { get { lock (probeLock) { return oneBotOnline; } } }
        public static long UptimeSec { get { return uptimeSec; } }
        public static string BaseUrl { get { return lastBaseUrl; } }
        public static string ModeText { get { return modeText; } }

        internal static void ResetForTest()
        {
            BaseUrlOverride = null;
            TokenOverride = null;
            lock (probeLock)
            {
                probing = false;
                lastProbeAt = DateTime.MinValue;
                available = false;
                oneBotOnline = null;
                uptimeSec = 0;
                lastBaseUrl = "";
                modeText = "未检测（兼容模式）";
            }
        }

        /// <summary>从 application.yaml 的 admin 段读取启用状态、地址与 token（严禁向日志输出 token）。</summary>
        public static void ReadAdminConfig(out bool enabled, out string baseUrl, out string token)
        {
            enabled = false;
            baseUrl = "http://127.0.0.1:15631";
            token = "";

            if (!string.IsNullOrEmpty(BaseUrlOverride))
            {
                enabled = true;
                baseUrl = BaseUrlOverride.Trim().TrimEnd('/');
                token = TokenOverride ?? "";
                return;
            }

            try
            {
                if (!BotConfig.Exists() || BotConfig.IsSectionDisabled("admin")) return;
                Dictionary<string, string> sec = BotConfig.GetSection("admin");
                if (sec == null || sec.Count == 0) return;

                string en;
                if (sec.TryGetValue("enable", out en))
                {
                    en = CleanYamlScalar(en);
                    enabled = string.Equals(en, "true", StringComparison.OrdinalIgnoreCase) || en == "1";
                }

                string addr;
                if (sec.TryGetValue("addr", out addr))
                {
                    addr = CleanYamlScalar(addr);
                    if (!string.IsNullOrEmpty(addr)) baseUrl = NormalizeAddr(addr);
                }

                string tok;
                if (sec.TryGetValue("token", out tok))
                {
                    tok = CleanYamlScalar(tok);
                    if (!string.IsNullOrEmpty(tok)) token = tok;
                }
            }
            catch { }
        }

        private static string CleanYamlScalar(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.Length == 0) return "";
            char first = s[0];
            if (first == '"' || first == '\'')
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 1; i < s.Length; i++)
                {
                    char c = s[i];
                    if (first == '"' && c == '\\' && i + 1 < s.Length)
                    {
                        sb.Append(s[++i]);
                        continue;
                    }
                    if (first == '\'' && c == '\'' && i + 1 < s.Length && s[i + 1] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                        continue;
                    }
                    if (c == first) return sb.ToString();
                    sb.Append(c);
                }
                return sb.ToString().Trim();
            }
            int hash = s.IndexOf('#');
            if (hash >= 0) s = s.Substring(0, hash);
            return s.Trim();
        }

        private static string NormalizeAddr(string raw)
        {
            string s = (raw ?? "").Trim().TrimEnd('/');
            if (s.Length == 0) return "http://127.0.0.1:15631";
            if (s.StartsWith(":", StringComparison.Ordinal)) s = "127.0.0.1" + s;
            if (s.StartsWith("0.0.0.0:", StringComparison.Ordinal)) s = "127.0.0.1:" + s.Substring("0.0.0.0:".Length);
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                s = "http://" + s;
            return s;
        }

        /// <summary>异步低频探测 Admin API 健康与 OneBot 状态；不可用时自动退避 30 秒，绝不阻塞 UI。</summary>
        public static void KickProbe(bool force)
        {
            DateTime now = DateTime.Now;
            int minWaitSec = available ? 5 : 30;
            if (!force && (probing || (now - lastProbeAt).TotalSeconds < minWaitSec)) return;
            if (probing) return;
            probing = true;
            lastProbeAt = now;
            Task.Run(delegate
            {
                try { ProbeSync(); }
                finally { probing = false; }
            });
        }

        public static void ProbeSync()
        {
            bool enabled;
            string baseUrl, token;
            ReadAdminConfig(out enabled, out baseUrl, out token);
            lock (probeLock) { lastBaseUrl = baseUrl; }

            if (!enabled)
            {
                lock (probeLock)
                {
                    available = false;
                    oneBotOnline = null;
                    uptimeSec = 0;
                    modeText = "旧版/未启用 Admin API（兼容模式）";
                }
                return;
            }

            int code;
            string err;
            string body = Request("GET", "/api/v1/health", null, 3000, out code, out err);
            if (code >= 200 && code < 300 && !string.IsNullOrEmpty(body))
            {
                Dictionary<string, object> hd = Net.JsonDict(body);
                bool ok = hd != null && ConvertBool(Net.JsonGet(hd, "ok"));
                if (ok)
                {
                    long up = ConvertLong(Net.JsonGet(hd, "uptimeSec"));
                    bool? ob = null;
                    int obCode; string obErr;
                    string obBody = Request("GET", "/api/v1/onebot/status", null, 3000, out obCode, out obErr);
                    if (obCode >= 200 && obCode < 300 && !string.IsNullOrEmpty(obBody))
                    {
                        Dictionary<string, object> od = Net.JsonDict(obBody);
                        if (od != null && od.ContainsKey("online"))
                            ob = ConvertBool(Net.JsonGet(od, "online"));
                    }
                    lock (probeLock)
                    {
                        available = true;
                        uptimeSec = up;
                        oneBotOnline = ob;
                        modeText = "已连接新版 Admin API（" + baseUrl + "）";
                    }
                    return;
                }
            }

            lock (probeLock)
            {
                available = false;
                oneBotOnline = null;
                uptimeSec = 0;
                modeText = code == 401
                    ? "Admin API 鉴权失败（请核对 admin.token）"
                    : "旧版/未响应 Admin API（兼容模式）";
            }
        }

        public static bool TryReloadConfig(out string err)
        {
            err = "";
            bool enabled;
            string baseUrl, token;
            ReadAdminConfig(out enabled, out baseUrl, out token);
            if (!enabled)
            {
                err = "当前未启用新版 Admin API（admin.enable 未开启）";
                return false;
            }
            int code;
            string reqErr;
            string body = Request("POST", "/api/v1/config/reload", "{}", 6000, out code, out reqErr);
            if (code >= 200 && code < 300) return true;
            err = ExtractApiError(body, code, reqErr);
            return false;
        }

        public static bool GetPlatformAccount(string site, out bool loggedIn, out string name, out string msg, out string err)
        {
            loggedIn = false;
            name = "";
            msg = "";
            err = "";
            int code;
            string reqErr;
            string body = Request("GET", "/api/v1/platform/account?site=" + Uri.EscapeDataString(site ?? ""), null, 6000, out code, out reqErr);
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return false;
            }
            Dictionary<string, object> d = Net.JsonDict(body);
            if (d == null) { err = "账号响应格式异常"; return false; }
            loggedIn = ConvertBool(Net.JsonGet(d, "loggedIn"));
            name = Net.JsonStr(Net.JsonGet(d, "name"));
            msg = Net.JsonStr(Net.JsonGet(d, "message"));
            string uid = Net.JsonStr(Net.JsonGet(d, "uid"));
            if (string.Equals(site, "weibo", StringComparison.OrdinalIgnoreCase)
                && loggedIn && string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(msg)
                && (msg.IndexOf("取账号信息失败", StringComparison.Ordinal) >= 0
                    || msg.IndexOf("invalid character '<'", StringComparison.OrdinalIgnoreCase) >= 0
                    || msg.IndexOf("失效", StringComparison.Ordinal) >= 0
                    || msg.IndexOf("过期", StringComparison.Ordinal) >= 0
                    || msg.IndexOf("未登录", StringComparison.Ordinal) >= 0))
            {
                loggedIn = false;
            }
            return true;
        }

        /// <summary>
        /// 向新版 DDBOT Admin API 请求指定平台（bilibili / weibo）的无重启扫码登录二维码。
        /// 旧版无此接口、超时或解析失败时静默返回 false 并填充 err，绝不清凭证或重启 DDBOT。
        /// </summary>
        public static bool RequestLoginQrCode(string platform, out byte[] pngBytes, out string sessionId, out string err)
        {
            pngBytes = null;
            sessionId = "";
            err = "";

            string p = (platform ?? "").Trim().ToLowerInvariant();
            if (p != "bilibili" && p != "weibo")
            {
                err = "不支持的扫码平台：" + platform;
                return false;
            }

            bool enabled;
            string baseUrl, token;
            ReadAdminConfig(out enabled, out baseUrl, out token);
            if (!enabled)
            {
                err = "当前未启用新版 Admin API（兼容模式）";
                return false;
            }

            int code;
            string reqErr;
            string body = Request("POST", "/api/v1/login/qrcode", "{\"platform\":\"" + p + "\"}", 22000, out code, out reqErr);
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return false;
            }

            Dictionary<string, object> d = Net.JsonDict(body);
            if (d == null) { err = "二维码响应格式异常"; return false; }

            sessionId = Net.JsonStr(Net.JsonGet(d, "session"));
            string img = Net.JsonStr(Net.JsonGet(d, "image"));
            if (string.IsNullOrEmpty(img))
            {
                err = "响应未包含二维码图片";
                return false;
            }

            const string pngPrefix = "data:image/png;base64,";
            string b64 = img.StartsWith(pngPrefix, StringComparison.OrdinalIgnoreCase)
                ? img.Substring(pngPrefix.Length)
                : img;
            try
            {
                byte[] raw = Convert.FromBase64String(b64.Trim());
                if (raw.Length < 8 || raw[0] != 0x89 || raw[1] != 0x50 || raw[2] != 0x4E || raw[3] != 0x47)
                {
                    err = "二维码数据非有效 PNG";
                    return false;
                }
                pngBytes = raw;
                return true;
            }
            catch (Exception ex)
            {
                err = "二维码 Base64 解码失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 查询新版 DDBOT Admin API 扫码登录会话状态（GET /api/v1/login/qrcode/status?session=xxx）。
        /// state 常见值：waiting / scanned / confirmed / expired / failed。
        /// </summary>
        public static bool GetLoginQrStatus(string sessionId, out string state, out string message, out string err)
        {
            state = "";
            message = "";
            err = "";
            if (string.IsNullOrEmpty(sessionId))
            {
                err = "缺少扫码会话 ID";
                return false;
            }
            int code;
            string reqErr;
            string body = Request("GET", "/api/v1/login/qrcode/status?session=" + Uri.EscapeDataString(sessionId), null, 6000, out code, out reqErr);
            if (code == 404)
            {
                state = "expired";
                message = "扫码会话已结束，请重新获取二维码";
                return true;
            }
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return false;
            }
            Dictionary<string, object> d = Net.JsonDict(body);
            if (d == null) { err = "扫码状态响应格式异常"; return false; }
            state = Net.JsonStr(Net.JsonGet(d, "state"));
            message = Net.JsonStr(Net.JsonGet(d, "message"));
            return !string.IsNullOrEmpty(state);
        }

        /// <summary>
        /// 取消新版 DDBOT Admin API 扫码会话（POST /api/v1/login/qrcode/cancel），用户主动关闭扫码窗时调用。
        /// </summary>
        public static bool CancelLoginQrSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return false;
            try
            {
                int code;
                string reqErr;
                Request("POST", "/api/v1/login/qrcode/cancel", "{\"session\":\"" + sessionId.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}", 4000, out code, out reqErr);
                return code >= 200 && code < 300;
            }
            catch { return false; }
        }

        public static List<PushItem> GetPushes(int limit, string site, string status, out string err)
        {
            err = "";
            var list = new List<PushItem>();
            var qs = new StringBuilder();
            qs.Append("/api/v1/pushes?limit=").Append(limit > 0 ? limit : 50);
            if (!string.IsNullOrEmpty(site)) qs.Append("&site=").Append(Uri.EscapeDataString(site));
            if (!string.IsNullOrEmpty(status)) qs.Append("&status=").Append(Uri.EscapeDataString(status));

            int code;
            string reqErr;
            string body = Request("GET", qs.ToString(), null, 6000, out code, out reqErr);
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return list;
            }
            Dictionary<string, object> d = Net.JsonDict(body);
            if (d == null) { err = "推送列表解析失败"; return list; }
            foreach (object o in Net.JsonArr(Net.JsonGet(d, "pushes")))
            {
                Dictionary<string, object> item = Net.JsonObj(o);
                if (item == null) continue;
                list.Add(new PushItem
                {
                    Time = Net.JsonStr(Net.JsonGet(item, "time")),
                    Site = Net.JsonStr(Net.JsonGet(item, "site")),
                    Type = Net.JsonStr(Net.JsonGet(item, "type")),
                    GroupCode = ConvertLong(Net.JsonGet(item, "groupCode")),
                    Target = Net.JsonStr(Net.JsonGet(item, "target")),
                    Summary = Net.JsonStr(Net.JsonGet(item, "summary")),
                    Status = Net.JsonStr(Net.JsonGet(item, "status"))
                });
            }
            return list;
        }

        public static bool GetSubsSummary(out int total, out Dictionary<string, int> bySite, out string err)
        {
            total = 0;
            bySite = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            err = "";
            int code;
            string reqErr;
            string body = Request("GET", "/api/v1/subs/summary", null, 6000, out code, out reqErr);
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return false;
            }
            Dictionary<string, object> d = Net.JsonDict(body);
            if (d == null) { err = "订阅摘要解析失败"; return false; }
            total = (int)ConvertLong(Net.JsonGet(d, "total"));
            Dictionary<string, object> bs = Net.JsonObj(Net.JsonGet(d, "bySite"));
            if (bs != null)
            {
                foreach (var kv in bs) bySite[kv.Key] = (int)ConvertLong(kv.Value);
            }
            return true;
        }

        public static List<SubItem> GetSubsList(out string err)
        {
            err = "";
            var list = new List<SubItem>();
            int code;
            string reqErr;
            string body = Request("GET", "/api/v1/subs/list", null, 6000, out code, out reqErr);
            if (code < 200 || code >= 300 || string.IsNullOrEmpty(body))
            {
                err = ExtractApiError(body, code, reqErr);
                return list;
            }
            object[] arr = Net.JsonArray(body);
            if (arr == null) { err = "订阅列表解析失败"; return list; }
            foreach (object o in arr)
            {
                Dictionary<string, object> item = Net.JsonObj(o);
                if (item == null) continue;
                list.Add(new SubItem
                {
                    Site = Net.JsonStr(Net.JsonGet(item, "site")),
                    ID = Net.JsonStr(Net.JsonGet(item, "id")),
                    Type = Net.JsonStr(Net.JsonGet(item, "type")),
                    GroupCode = ConvertLong(Net.JsonGet(item, "groupCode")),
                    Name = Net.JsonStr(Net.JsonGet(item, "name"))
                });
            }
            return list;
        }

        public static bool AddSub(string site, string id, string type, long groupCode, out string err)
        {
            return MutateSub("/api/v1/subs/add", site, id, type, groupCode, out err);
        }

        public static bool RemoveSub(string site, string id, string type, long groupCode, out string err)
        {
            return MutateSub("/api/v1/subs/remove", site, id, type, groupCode, out err);
        }

        private static bool MutateSub(string path, string site, string id, string type, long groupCode, out string err)
        {
            err = "";
            var payload = new Dictionary<string, object>
            {
                { "site", site ?? "" },
                { "id", id ?? "" },
                { "type", string.IsNullOrEmpty(type) ? "live" : type },
                { "groupCode", groupCode }
            };
            string json = Net.Json.Serialize(payload);
            int code;
            string reqErr;
            string body = Request("POST", path, json, 8000, out code, out reqErr);
            if (code >= 200 && code < 300) return true;
            err = ExtractApiError(body, code, reqErr);
            return false;
        }

        private static string Request(string method, string pathAndQuery, string jsonBody, int timeoutMs, out int statusCode, out string err)
        {
            statusCode = 0;
            err = "";
            bool enabled;
            string baseUrl, token;
            ReadAdminConfig(out enabled, out baseUrl, out token);
            if (!enabled)
            {
                err = "未启用 Admin API";
                return null;
            }
            string url = baseUrl.TrimEnd('/') + pathAndQuery;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                if (req.RequestUri.IsLoopback) req.Proxy = null;
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "DDBOT-Manager";
                if (!string.IsNullOrEmpty(token))
                    req.Headers["Authorization"] = "Bearer " + token;
                if (jsonBody != null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bytes.Length;
                    using (Stream rs = req.GetRequestStream())
                        rs.Write(bytes, 0, bytes.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    statusCode = (int)resp.StatusCode;
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        return sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse errResp = wex.Response as HttpWebResponse;
                if (errResp != null)
                {
                    statusCode = (int)errResp.StatusCode;
                    try
                    {
                        using (StreamReader sr = new StreamReader(errResp.GetResponseStream(), Encoding.UTF8))
                            return sr.ReadToEnd();
                    }
                    catch { }
                }
                err = Util.L10N(wex.Message);
                return null;
            }
            catch (Exception ex)
            {
                err = Util.L10N(ex.Message);
                return null;
            }
        }

        private static string ExtractApiError(string body, int code, string reqErr)
        {
            if (!string.IsNullOrEmpty(body))
            {
                Dictionary<string, object> d = Net.JsonDict(body);
                if (d != null)
                {
                    string msg = Net.JsonStr(Net.JsonGet(d, "error"));
                    if (string.IsNullOrEmpty(msg)) msg = Net.JsonStr(Net.JsonGet(d, "message"));
                    if (!string.IsNullOrEmpty(msg)) return msg;
                }
            }
            if (code == 401 || code == 403) return "Admin API 鉴权失败（HTTP " + code + "）";
            if (code == 404) return "接口不存在（当前可能是旧版 DDBOT，HTTP 404）";
            if (code > 0) return "请求失败（HTTP " + code + "）";
            return string.IsNullOrEmpty(reqErr) ? "连接 Admin API 失败" : reqErr;
        }

        private static bool ConvertBool(object o)
        {
            if (o is bool) return (bool)o;
            if (o == null) return false;
            bool b;
            return bool.TryParse(o.ToString(), out b) && b;
        }

        private static long ConvertLong(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToInt64(o); }
            catch { long v; return long.TryParse(o.ToString(), out v) ? v : 0; }
        }

        // ================= 本地磁盘统计与安全日志清理（新旧版通用） =================

        public static void GetDiskStats(out long logsBytes, out long backupBytes, out long freeBytes)
        {
            logsBytes = 0;
            backupBytes = 0;
            freeBytes = -1;

            string ddDir = G.CfgGet("DDBotDir");
            string napDir = G.CfgGet("NapCatDir");
            string homeDir = G.CfgGet("ManagerHome");

            if (!string.IsNullOrEmpty(ddDir))
            {
                logsBytes += DirSize(Path.Combine(ddDir, "logs"));
                logsBytes += DirSize(Path.Combine(ddDir, "qq-logs"));
            }
            if (!string.IsNullOrEmpty(napDir))
                logsBytes += DirSize(Path.Combine(napDir, "logs"));

            if (!string.IsNullOrEmpty(homeDir))
                backupBytes += DirSize(Path.Combine(homeDir, "DDMbackup"));

            string driveProbe = !string.IsNullOrEmpty(ddDir) && Directory.Exists(ddDir) ? ddDir
                : (!string.IsNullOrEmpty(homeDir) && Directory.Exists(homeDir) ? homeDir : G.ScriptDir);
            try
            {
                if (!string.IsNullOrEmpty(driveProbe))
                {
                    string root = Path.GetPathRoot(Path.GetFullPath(driveProbe));
                    if (!string.IsNullOrEmpty(root))
                        freeBytes = new DriveInfo(root).AvailableFreeSpace;
                }
            }
            catch { freeBytes = -1; }
        }

        /// <summary>
        /// 严格白名单清理过期日志：仅删除 &lt;DDBotDir&gt;\logs\*.log、&lt;DDBotDir&gt;\qq-logs\*.log、
        /// &lt;NapCatDir&gt;\logs\*.log 中超过 keepDays 天的文件；绝不触碰配置、数据库或目录本身。
        /// </summary>
        public static void CleanOldLogs(int keepDays, out int deletedFiles, out long freedBytes)
        {
            deletedFiles = 0;
            freedBytes = 0;
            if (keepDays < 1) keepDays = 1;
            DateTime cutoff = DateTime.Now.AddDays(-keepDays);

            var dirs = new List<string>();
            string ddDir = G.CfgGet("DDBotDir");
            string napDir = G.CfgGet("NapCatDir");
            if (!string.IsNullOrEmpty(ddDir))
            {
                dirs.Add(Path.Combine(ddDir, "logs"));
                dirs.Add(Path.Combine(ddDir, "qq-logs"));
            }
            if (!string.IsNullOrEmpty(napDir))
                dirs.Add(Path.Combine(napDir, "logs"));

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "*.log", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(f);
                            if (fi.LastWriteTime < cutoff)
                            {
                                long len = fi.Length;
                                fi.Delete();
                                deletedFiles++;
                                freedBytes += len;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private static long DirSize(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "未知";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2") + " GB";
        }
    }
}
