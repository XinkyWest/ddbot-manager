// MailCommand.cs - R87 邮件回复远程指令引擎（IMAP-SSL 轮询收件箱，收到用户回复关键词后自动重发最新二维码）
// 特性：
//   1. 直接复用已配置的 SMTP 账号与授权码，留空 IMAP 服务器时自动由 SmtpHost 推导（如 smtp.163.com -> imap.163.com:993）；
//   2. 内置 RFC 2971 IMAP ID 握手（解决网易 163/126 邮箱 Unsafe Login 拒绝 SELECT INBOX 的问题）；
//   3. 严格发件人白名单（只响应来自 NotifyTo 通知收件人的邮件），首次连接记录最新 UID 不翻旧邮件；
//   4. 完整解码 RFC 2047 主题与 base64/quoted-printable/multipart 邮件正文，剥离引用原邮件后匹配自定义关键词（默认「重发」）；
//   5. 智能识别目标平台（优先看回复内容显式指定的 QQ/B站/微博，其次看回复原邮件主题，否则自动探测当前掉线平台），带 30 秒单平台防刷冷却。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DDBOTManager
{
    internal static class MailCommand
    {
        public sealed class ReceivedCommand
        {
            public long Uid;
            public string FromAddress = "";
            public string Subject = "";
            public string ReplyText = "";
            public List<string> Targets = new List<string>();
        }

        private static readonly object StateLock = new object();
        private static readonly Dictionary<string, DateTime> PlatformCooldown = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private static int pollBusy = 0;
        private static DateTime nextPollAt = DateTime.MinValue;
        private static long lastUid = 0;
        private static long lastUidValidity = 0;
        private static string lastMailboxKey = "";
        private static bool baselinePrimed = false;
        private static string lastErrorSummary = "";

        public const int NormalPollSec = 20;
        public const int ErrorBackoffSec = 120;
        public const int PlatformCooldownSec = 30;
        private const int MaxBodyFetchBytes = 131072;

        /// <summary>供单元测试重置轮询与冷却状态。</summary>
        internal static void ResetForTest()
        {
            lock (StateLock)
            {
                PlatformCooldown.Clear();
                nextPollAt = DateTime.MinValue;
                lastUid = 0;
                lastUidValidity = 0;
                lastMailboxKey = "";
                baselinePrimed = false;
                lastErrorSummary = "";
            }
            Interlocked.Exchange(ref pollBusy, 0);
        }

        /// <summary>返回首个有效重发关键词（用于外发告警邮件内的提示文案）。</summary>
        public static string PrimaryKeyword()
        {
            string raw = (G.CfgGet("MailResendKeyword") ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "重发";
            string[] parts = raw.Split(new char[] { ',', '，', ';', '；', '、', '|', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in parts)
            {
                string t = p.Trim();
                if (t.Length > 0) return t;
            }
            return "重发";
        }

        /// <summary>由显式 ImapHost 或 SmtpHost 推导 IMAP 主机与端口。</summary>
        public static string DeriveImapHost(string smtpHost, string explicitImapHost, out int port)
        {
            port = 993;
            string raw = (explicitImapHost ?? "").Trim();
            if (string.IsNullOrEmpty(raw))
            {
                string sh = (smtpHost ?? "").Trim();
                if (string.IsNullOrEmpty(sh)) return "";
                int colon = sh.IndexOf(':');
                if (colon > 0) sh = sh.Substring(0, colon).Trim();
                if (sh.StartsWith("smtp.", StringComparison.OrdinalIgnoreCase))
                    raw = "imap." + sh.Substring(5);
                else if (sh.StartsWith("mail.", StringComparison.OrdinalIgnoreCase) || sh.StartsWith("imap.", StringComparison.OrdinalIgnoreCase))
                    raw = sh;
                else if (sh.IndexOf('.') > 0)
                    raw = "imap." + sh;
                else
                    raw = sh;
            }
            int idx = raw.LastIndexOf(':');
            if (idx > 0 && idx < raw.Length - 1)
            {
                int parsed;
                if (int.TryParse(raw.Substring(idx + 1).Trim(), out parsed) && parsed >= 1 && parsed <= 65535)
                {
                    port = parsed;
                    raw = raw.Substring(0, idx).Trim();
                }
            }
            return raw;
        }

        /// <summary>从邮件头（如 "张三 &lt;a@b.com&gt;"）中提取规范化小写邮箱地址。</summary>
        public static string ExtractEmailAddress(string headerVal)
        {
            if (string.IsNullOrEmpty(headerVal)) return "";
            string decoded = DecodeMimeHeader(headerVal);
            Match m = Regex.Match(decoded, @"<([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})>");
            if (m.Success) return m.Groups[1].Value.Trim().ToLowerInvariant();
            Match m2 = Regex.Match(decoded, @"([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})");
            return m2.Success ? m2.Groups[1].Value.Trim().ToLowerInvariant() : "";
        }

        /// <summary>校验发件人是否命中 NotifyTo 或附加别名白名单 MailCmdAllowFrom（支持逗号/分号/空格分隔多个邮箱）。</summary>
        public static bool IsAllowedSender(string fromHeader, string notifyToCfg, string allowFromCfg = "")
        {
            string from = ExtractEmailAddress(fromHeader);
            if (string.IsNullOrEmpty(from)) return false;
            string combined = (notifyToCfg ?? "") + "," + (allowFromCfg ?? "");
            string[] allowed = combined.Split(new char[] { ',', '，', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string a in allowed)
            {
                string norm = ExtractEmailAddress(a);
                if (!string.IsNullOrEmpty(norm) && string.Equals(from, norm, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>检查文本是否命中配置的关键词列表（默认「重发」）。</summary>
        public static bool MatchesKeyword(string text, string keywordCfg)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string cfg = (keywordCfg ?? "").Trim();
            if (string.IsNullOrEmpty(cfg)) cfg = "重发";
            string[] keys = cfg.Split(new char[] { ',', '，', ';', '；', '、', '|', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string k in keys)
            {
                string t = k.Trim();
                if (t.Length > 0 && text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>解析邮件指令对应的目标平台列表：优先用户回复文本显式指定，其次原邮件主题，否则返回 auto。</summary>
        public static List<string> ResolveTargetPlatforms(string subject, string replyText)
        {
            var explicitTargets = ExtractPlatformsFromText(replyText);
            if (explicitTargets.Count > 0) return explicitTargets;

            var subjectTargets = ExtractPlatformsFromText(subject);
            if (subjectTargets.Count > 0) return subjectTargets;

            // 兼容主题不含 "QQ" 但明确是 QQ 掉线邮件（如【掉线·需扫码】DDBOT 掉线通知）
            string sub = subject ?? "";
            if (sub.IndexOf("掉线·需扫码", StringComparison.OrdinalIgnoreCase) >= 0 ||
                sub.IndexOf("掉线·需验证", StringComparison.OrdinalIgnoreCase) >= 0 ||
                sub.IndexOf("掉线·仍未恢复", StringComparison.OrdinalIgnoreCase) >= 0 ||
                sub.IndexOf("掉线通知", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new List<string> { "qq" };
            }

            return new List<string> { "auto" };
        }

        private static List<string> ExtractPlatformsFromText(string text)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(text)) return res;
            if (text.IndexOf("b站", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("bilibili", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("哔哩", StringComparison.OrdinalIgnoreCase) >= 0)
                res.Add("bilibili");
            if (text.IndexOf("微博", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("weibo", StringComparison.OrdinalIgnoreCase) >= 0)
                res.Add("weibo");
            if (Regex.IsMatch(text, @"(?<![a-z0-9])qq(?![a-z0-9])|napcat|机器人\s*qq", RegexOptions.IgnoreCase))
                res.Add("qq");
            return res;
        }

        /// <summary>解码 RFC 2047 编码邮件头（支持 UTF-8 / GBK / GB18030 的 B 与 Q 编码）。</summary>
        public static string DecodeMimeHeader(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string unfolded = Regex.Replace(raw, @"\r?\n[ \t]+", " ");
            // 相邻编码词之间的纯空白按 RFC 2047 应折叠去掉
            unfolded = Regex.Replace(unfolded, @"\?=[ \t]+=\?", "?==?");
            return Regex.Replace(unfolded, @"=\?([^?]+)\?([bBqQ])\?([^?]*)\?=", delegate(Match m)
            {
                try
                {
                    Encoding enc = ResolveEncoding(m.Groups[1].Value);
                    string mode = m.Groups[2].Value.ToUpperInvariant();
                    string data = m.Groups[3].Value;
                    if (mode == "B")
                    {
                        byte[] bytes = Convert.FromBase64String(data);
                        return enc.GetString(bytes);
                    }
                    else
                    {
                        byte[] bytes = DecodeQuotedPrintableBytes(data.Replace('_', ' '));
                        return enc.GetString(bytes);
                    }
                }
                catch { return m.Value; }
            });
        }

        /// <summary>从原始 RFC 2822 邮件中提取用户新回复的正文文本（自动解码 multipart/base64/QP 并剥离引用原文）。</summary>
        public static string ExtractReplyBodyText(string rawMessage)
        {
            if (string.IsNullOrEmpty(rawMessage)) return "";
            string plain = ExtractPartText(rawMessage);
            return StripQuotedReply(plain);
        }

        private static string ExtractPartText(string rawPart)
        {
            if (string.IsNullOrEmpty(rawPart)) return "";
            int sep = rawPart.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int sepLen = 4;
            if (sep < 0) { sep = rawPart.IndexOf("\n\n", StringComparison.Ordinal); sepLen = 2; }
            if (sep < 0) return rawPart.Trim();

            string hdrBlock = rawPart.Substring(0, sep);
            string body = rawPart.Substring(sep + sepLen);
            string ct = GetHeaderValue(hdrBlock, "Content-Type");
            string cte = GetHeaderValue(hdrBlock, "Content-Transfer-Encoding").Trim().ToLowerInvariant();

            if (ct.IndexOf("multipart/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Match bm = Regex.Match(ct, @"boundary\s*=\s*(?:""([^""]+)""|([^\s;]+))", RegexOptions.IgnoreCase);
                if (bm.Success)
                {
                    string boundary = bm.Groups[1].Success ? bm.Groups[1].Value : bm.Groups[2].Value;
                    string marker = "--" + boundary;
                    string[] chunks = body.Split(new string[] { marker }, StringSplitOptions.None);
                    string htmlFallback = "";
                    for (int i = 1; i < chunks.Length; i++)
                    {
                        string ch = chunks[i];
                        if (ch.StartsWith("--")) break;
                        ch = ch.TrimStart('\r', '\n');
                        int pSep = ch.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (pSep < 0) pSep = ch.IndexOf("\n\n", StringComparison.Ordinal);
                        if (pSep < 0) continue;
                        string subHdr = ch.Substring(0, pSep);
                        string subCt = GetHeaderValue(subHdr, "Content-Type");
                        if (subCt.IndexOf("multipart/", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string nested = ExtractPartText(ch);
                            if (!string.IsNullOrEmpty(nested)) return nested;
                        }
                        else if (string.IsNullOrEmpty(subCt) || subCt.IndexOf("text/plain", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string txt = ExtractPartText(ch);
                            if (!string.IsNullOrEmpty(txt)) return txt;
                        }
                        else if (subCt.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0 && string.IsNullOrEmpty(htmlFallback))
                        {
                            htmlFallback = StripHtml(ExtractPartText(ch));
                        }
                    }
                    return htmlFallback;
                }
            }

            string charset = "utf-8";
            Match cm = Regex.Match(ct, @"charset\s*=\s*(?:""([^""]+)""|([^\s;]+))", RegexOptions.IgnoreCase);
            if (cm.Success) charset = cm.Groups[1].Success ? cm.Groups[1].Value : cm.Groups[2].Value;
            Encoding enc = ResolveEncoding(charset);

            string decoded;
            try
            {
                if (cte == "base64")
                {
                    string clean = Regex.Replace(body, @"\s+", "");
                    decoded = enc.GetString(Convert.FromBase64String(clean));
                }
                else if (cte == "quoted-printable")
                {
                    decoded = enc.GetString(DecodeQuotedPrintableBytes(body));
                }
                else
                {
                    decoded = body;
                }
            }
            catch { decoded = body; }

            if (ct.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
                decoded = StripHtml(decoded);
            return decoded.Trim();
        }

        private static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = Regex.Replace(html, @"<(br|div|p|tr|li)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<style\b[^>]*>[\s\S]*?</style>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<script\b[^>]*>[\s\S]*?</script>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", "");
            s = s.Replace("&nbsp;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
            return s.Trim();
        }

        /// <summary>剥离邮箱客户端自动附带的引用原邮件区块，只保留用户最新输入的内容。</summary>
        internal static string StripQuotedReply(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder sb = new StringBuilder();
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.StartsWith(">")) continue;
                if (line.IndexOf("原始邮件", StringComparison.OrdinalIgnoreCase) >= 0 && line.StartsWith("-")) break;
                if (line.IndexOf("Original Message", StringComparison.OrdinalIgnoreCase) >= 0 && line.StartsWith("-")) break;
                if (Regex.IsMatch(line, @"^-{4,}\s*(Original|原始邮件|转发)", RegexOptions.IgnoreCase)) break;
                if (Regex.IsMatch(line, @"^(发件人|From)\s*[:：]", RegexOptions.IgnoreCase) && sb.Length > 0) break;
                if (Regex.IsMatch(line, @"^On .+ wrote:\s*$", RegexOptions.IgnoreCase) && sb.Length > 0) break;
                if (Regex.IsMatch(line, @"^在\s*\d{4}.+写道[:：]?\s*$") && sb.Length > 0) break;
                if (line.Length > 0)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(line);
                }
            }
            return sb.ToString().Trim();
        }

        internal static string GetHeaderValue(string headerBlock, string headerName)
        {
            if (string.IsNullOrEmpty(headerBlock) || string.IsNullOrEmpty(headerName)) return "";
            string unfolded = Regex.Replace(headerBlock, @"\r?\n[ \t]+", " ");
            Match m = Regex.Match(unfolded, @"(?mi)^" + Regex.Escape(headerName) + @"\s*:\s*(.+)$");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        private static Encoding ResolveEncoding(string charset)
        {
            if (string.IsNullOrEmpty(charset)) return Encoding.UTF8;
            string c = charset.Trim().ToLowerInvariant();
            if (c == "utf8" || c == "utf-8") return Encoding.UTF8;
            if (c == "gb2312" || c == "gbk" || c == "gb18030")
            {
                try { return Encoding.GetEncoding("gb18030"); } catch { }
                try { return Encoding.GetEncoding(936); } catch { }
            }
            try { return Encoding.GetEncoding(c); }
            catch { return Encoding.UTF8; }
        }

        private static byte[] DecodeQuotedPrintableBytes(string input)
        {
            if (string.IsNullOrEmpty(input)) return new byte[0];
            string cleaned = Regex.Replace(input, @"=\r?\n", "");
            var bytes = new List<byte>(cleaned.Length);
            for (int i = 0; i < cleaned.Length; i++)
            {
                char c = cleaned[i];
                if (c == '=' && i + 2 < cleaned.Length)
                {
                    string hex = cleaned.Substring(i + 1, 2);
                    byte val;
                    if (byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out val))
                    {
                        bytes.Add(val);
                        i += 2;
                        continue;
                    }
                }
                bytes.Add((byte)(c <= 0xFF ? c : '?'));
            }
            return bytes.ToArray();
        }

        /// <summary>单平台冷却检查与登记（默认 30 秒），防止邮件重复投递或误连击反复刷码。</summary>
        public static bool TryConsumePlatformCooldown(string platform)
        {
            string k = (platform ?? "auto").Trim().ToLowerInvariant();
            lock (StateLock)
            {
                DateTime last;
                if (PlatformCooldown.TryGetValue(k, out last) && (DateTime.Now - last).TotalSeconds < PlatformCooldownSec)
                    return false;
                PlatformCooldown[k] = DateTime.Now;
                return true;
            }
        }

        /// <summary>由 BotTimerTick 周期调用：满足条件且到点时在后台异步轮询一次 IMAP 收件箱。</summary>
        public static void TickAsync(Action<ReceivedCommand> onCommand)
        {
            if (onCommand == null) return;
            if (G.SuppressProcessLaunch) return;
            if (G.CfgGet("MailCmdEnabled") == "0") return;

            string user = (G.CfgGet("SmtpUser") ?? "").Trim();
            string pass = (G.CfgGet("SmtpPass") ?? "").Trim();
            string notifyTo = (G.CfgGet("NotifyTo") ?? "").Trim();
            int port;
            string host = DeriveImapHost(G.CfgGet("SmtpHost"), G.CfgGet("ImapHost"), out port);
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass) || string.IsNullOrEmpty(notifyTo))
                return;

            DateTime now = DateTime.Now;
            lock (StateLock)
            {
                if (now < nextPollAt) return;
                string mbKey = host + ":" + port + "|" + user.ToLowerInvariant();
                if (!string.Equals(mbKey, lastMailboxKey, StringComparison.OrdinalIgnoreCase))
                {
                    lastMailboxKey = mbKey;
                    lastUid = 0;
                    lastUidValidity = 0;
                    baselinePrimed = false;
                }
                nextPollAt = now.AddSeconds(NormalPollSec);
            }

            if (Interlocked.CompareExchange(ref pollBusy, 1, 0) != 0) return;
            string kwCfg = G.CfgGet("MailResendKeyword");
            string allowFromCfg = (G.CfgGet("MailCmdAllowFrom") ?? "").Trim();
            Task.Run(delegate
            {
                try
                {
                    string err;
                    var cmds = PollOnceCore(host, port, true, user, pass, notifyTo, kwCfg, out err, allowFromCfg);
                    if (!string.IsNullOrEmpty(err))
                    {
                        lock (StateLock)
                        {
                            nextPollAt = DateTime.Now.AddSeconds(ErrorBackoffSec);
                            if (!string.Equals(lastErrorSummary, err, StringComparison.Ordinal))
                            {
                                lastErrorSummary = err;
                                G.Log("【邮件指令】IMAP 轮询异常（已退避 " + ErrorBackoffSec + " 秒）：" + err);
                            }
                        }
                        return;
                    }
                    lock (StateLock) { lastErrorSummary = ""; }
                    foreach (var cmd in cmds)
                    {
                        try { onCommand(cmd); }
                        catch (Exception ex) { G.Log("【邮件指令】执行重发指令异常：" + ex.Message); }
                    }
                }
                catch (Exception ex)
                {
                    lock (StateLock) { nextPollAt = DateTime.Now.AddSeconds(ErrorBackoffSec); }
                    G.Log("【邮件指令】轮询线程异常：" + ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref pollBusy, 0);
                }
            });
        }

        /// <summary>
        /// 同步执行一次 IMAP 收件箱轮询（支持明文 TCP 供单元测试 Mock IMAP 服务器直接覆盖）。
        /// 首次运行仅记录当前最新 UID 基线，不触发历史旧邮件；后续轮询只处理 UID > lastUid 且发件人命中 NotifyTo 白名单的新邮件。
        /// </summary>
        internal static List<ReceivedCommand> PollOnceCore(
            string host, int port, bool useSsl, string user, string pass,
            string notifyToCfg, string keywordCfg, out string err, string allowFromCfg = "")
        {
            err = "";
            var cmds = new List<ReceivedCommand>();
            int tagSeq = 0;
            Func<string> nextTag = delegate { return "A" + (++tagSeq).ToString("D3"); };

            using (TcpClient tcp = new TcpClient())
            {
                IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(10000))
                {
                    err = "连接 IMAP 服务器超时（" + host + ":" + port + "）";
                    return cmds;
                }
                tcp.EndConnect(ar);
                tcp.ReceiveTimeout = 15000;
                tcp.SendTimeout = 15000;

                Stream stream = tcp.GetStream();
                SslStream ssl = null;
                if (useSsl)
                {
                    ssl = new SslStream(stream, false);
                    ssl.AuthenticateAsClient(host);
                    stream = ssl;
                }
                try
                {
                    using (var reader = new StreamReader(stream, Encoding.GetEncoding("iso-8859-1"), false, 4096, true))
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
                    {
                        writer.NewLine = "\r\n";
                        writer.AutoFlush = true;

                        string greet = reader.ReadLine();
                        if (string.IsNullOrEmpty(greet) || greet.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            err = "IMAP 欢迎语异常：" + (greet ?? "连接已关闭");
                            return cmds;
                        }

                        // 1. LOGIN（绝不在任何日志中记录 pass）
                        string loginTag = nextTag();
                        writer.WriteLine(loginTag + " LOGIN " + QuoteImap(user) + " " + QuoteImap(pass));
                        string loginStatus;
                        ReadTaggedResponse(reader, loginTag, out loginStatus);
                        if (!loginStatus.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                        {
                            err = "IMAP 登录失败（请检查邮箱是否开启 IMAP 服务及授权码是否正确）：" + loginStatus;
                            return cmds;
                        }

                        // 2. RFC 2971 ID（网易 163/126 必须发送客户端标识，否则 SELECT INBOX 会报 Unsafe Login）
                        string idTag = nextTag();
                        writer.WriteLine(idTag + " ID (\"name\" \"DDBOTManager\" \"version\" \"87\" \"vendor\" \"DDBOT\")");
                        string idStatus;
                        ReadTaggedResponse(reader, idTag, out idStatus);

                        // 3. SELECT INBOX
                        string selTag = nextTag();
                        writer.WriteLine(selTag + " SELECT INBOX");
                        string selStatus;
                        List<string> selLines = ReadTaggedResponse(reader, selTag, out selStatus);
                        if (!selStatus.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                        {
                            err = "IMAP 打开收件箱失败：" + selStatus;
                            return cmds;
                        }

                        long uidValidity = 0, uidNext = 0;
                        foreach (string l in selLines)
                        {
                            Match mv = Regex.Match(l, @"UIDVALIDITY\s+(\d+)", RegexOptions.IgnoreCase);
                            if (mv.Success) long.TryParse(mv.Groups[1].Value, out uidValidity);
                            Match mn = Regex.Match(l, @"UIDNEXT\s+(\d+)", RegexOptions.IgnoreCase);
                            if (mn.Success) long.TryParse(mn.Groups[1].Value, out uidNext);
                        }

                        bool needPrime;
                        long curLastUid;
                        lock (StateLock)
                        {
                            if (uidValidity > 0 && lastUidValidity > 0 && uidValidity != lastUidValidity)
                            {
                                baselinePrimed = false;
                                lastUid = 0;
                            }
                            if (uidValidity > 0) lastUidValidity = uidValidity;
                            needPrime = !baselinePrimed;
                            curLastUid = lastUid;
                        }

                        if (needPrime)
                        {
                            long initUid = uidNext > 1 ? (uidNext - 1) : 0;
                            if (initUid == 0)
                            {
                                List<long> allUids = SearchUids(reader, writer, nextTag, "ALL");
                                if (allUids.Count > 0) initUid = allUids[allUids.Count - 1];
                            }
                            lock (StateLock)
                            {
                                lastUid = initUid;
                                baselinePrimed = true;
                            }
                            string allowDesc = string.IsNullOrEmpty(allowFromCfg) ? notifyToCfg : (notifyToCfg + " / " + allowFromCfg);
                            G.Log("【邮件指令】IMAP 监听已就绪（" + host + ":" + port + "，仅响应来自 " + allowDesc + " 的「" + PrimaryKeyword() + "」回复）");
                            SendLogout(reader, writer, nextTag);
                            return cmds;
                        }

                        // 若 UIDNEXT 没推进，说明没有任何新邮件，直接退出零开销
                        if (uidNext > 0 && uidNext <= curLastUid + 1)
                        {
                            SendLogout(reader, writer, nextTag);
                            return cmds;
                        }

                        // 4. UID SEARCH UID <curLastUid+1>:*
                        List<long> newUids = SearchUids(reader, writer, nextTag, "UID " + (curLastUid + 1) + ":*");
                        var candidates = new List<long>();
                        foreach (long u in newUids)
                        {
                            if (u > curLastUid) candidates.Add(u);
                        }
                        if (candidates.Count > 10)
                            candidates = candidates.GetRange(candidates.Count - 10, 10);

                        foreach (long uid in candidates)
                        {
                            lock (StateLock) { if (uid > lastUid) lastUid = uid; }

                            // 先拉轻量 Header 核对发件人白名单
                            string hdrRaw = FetchLiteral(reader, writer, nextTag, uid, "BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)]");
                            if (string.IsNullOrEmpty(hdrRaw)) continue;

                            string fromHdr = GetHeaderValue(hdrRaw, "From");
                            string subHdr = DecodeMimeHeader(GetHeaderValue(hdrRaw, "Subject"));
                            if (!IsAllowedSender(fromHdr, notifyToCfg, allowFromCfg))
                            {
                                string fromAddr = ExtractEmailAddress(fromHdr);
                                if (!string.IsNullOrEmpty(fromAddr) &&
                                    (subHdr.IndexOf("DDBOT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     subHdr.IndexOf("掉线", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     subHdr.IndexOf("凭证失效", StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    G.Log("【邮件指令】忽略非白名单发件人 " + fromAddr + "（如需允许别名发指令，请在「邮件与通知」的「指令白名单别名」中添加）");
                                }
                                continue;
                            }
                            string fullRaw = FetchLiteral(reader, writer, nextTag, uid, "BODY.PEEK[]<0." + MaxBodyFetchBytes + ">");
                            string replyText = ExtractReplyBodyText(fullRaw);

                            // 仅在用户最新回复文本或主题中匹配关键词（防止匹配到原邮件正文里的提示词）
                            string cleanSub = Regex.Replace(subHdr, @"^(?:(?:Re|Fwd|Fw|回复|转发)\s*[:：]\s*)+", "", RegexOptions.IgnoreCase).Trim();
                            if (!MatchesKeyword(replyText, keywordCfg) && !MatchesKeyword(cleanSub, keywordCfg))
                                continue;

                            var rc = new ReceivedCommand
                            {
                                Uid = uid,
                                FromAddress = ExtractEmailAddress(fromHdr),
                                Subject = subHdr,
                                ReplyText = replyText,
                                Targets = ResolveTargetPlatforms(subHdr, replyText)
                            };
                            cmds.Add(rc);
                        }

                        SendLogout(reader, writer, nextTag);
                    }
                }
                finally
                {
                    if (ssl != null) try { ssl.Dispose(); } catch { }
                }
            }
            return cmds;
        }

        private static string QuoteImap(string s)
        {
            if (s == null) s = "";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static List<string> ReadTaggedResponse(StreamReader reader, string tag, out string statusText)
        {
            var lines = new List<string>();
            statusText = "";
            string prefix = tag + " ";
            while (true)
            {
                string line = reader.ReadLine();
                if (line == null) break;
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    statusText = line.Substring(prefix.Length).Trim();
                    break;
                }
                lines.Add(line);
            }
            return lines;
        }

        private static List<long> SearchUids(StreamReader reader, StreamWriter writer, Func<string> nextTag, string criteria)
        {
            var res = new List<long>();
            string tag = nextTag();
            writer.WriteLine(tag + " UID SEARCH " + criteria);
            string st;
            List<string> lines = ReadTaggedResponse(reader, tag, out st);
            if (!st.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) return res;
            foreach (string l in lines)
            {
                if (!l.StartsWith("* SEARCH", StringComparison.OrdinalIgnoreCase)) continue;
                string rest = l.Substring(8).Trim();
                if (string.IsNullOrEmpty(rest)) continue;
                string[] parts = rest.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string p in parts)
                {
                    long v;
                    if (long.TryParse(p, out v) && v > 0) res.Add(v);
                }
            }
            res.Sort();
            return res;
        }

        private static string FetchLiteral(StreamReader reader, StreamWriter writer, Func<string> nextTag, long uid, string section)
        {
            string tag = nextTag();
            writer.WriteLine(tag + " UID FETCH " + uid + " (" + section + ")");
            string prefix = tag + " ";
            StringBuilder literal = new StringBuilder();
            while (true)
            {
                string line = reader.ReadLine();
                if (line == null) break;
                if (line.StartsWith(prefix, StringComparison.Ordinal)) break;
                Match lm = Regex.Match(line, @"\{(\d+)\}\s*$");
                if (lm.Success)
                {
                    int len;
                    if (int.TryParse(lm.Groups[1].Value, out len) && len > 0)
                    {
                        char[] buf = new char[len];
                        int read = 0;
                        while (read < len)
                        {
                            int n = reader.Read(buf, read, len - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        if (literal.Length == 0 && read > 0)
                            literal.Append(buf, 0, read);
                    }
                }
            }
            return literal.ToString();
        }

        private static void SendLogout(StreamReader reader, StreamWriter writer, Func<string> nextTag)
        {
            try
            {
                string tag = nextTag();
                writer.WriteLine(tag + " LOGOUT");
                string st;
                ReadTaggedResponse(reader, tag, out st);
            }
            catch { }
        }
    }
}
