// BotConfig.cs — DDBOT application.yaml 读写 + NapCat onebot 配置写入 + 各平台订阅启用/停用
// 依据：D:\Desktop\DDManager\DDBOT\application.yaml 实测格式 + INSTALL.md 完整配置参考
//       NapCat napcat.mjs WebsocketClientConfigSchema（name/enable/url/messagePostFormat/
//       reportSelfMessage/reconnectInterval/token/debug/heartInterval）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DDBOTManager
{
    // ================= 二维码弹窗（扫码监测 + 自动关闭 + X 关闭） =================
    // 用途：NapCat QQ 登录码 / DDBOT B站登录码。扫码成功后二维码文件会被程序删除/不再更新
    //   （实测：扫码成功后 NapCat/DDBOT 会清掉 qrcode.png），据此判定成功并自动关窗。
    public class QrPopup : Form
    {
        private PictureBox pic;
        private Label tip;
        private Label statusLbl;
        private Timer poll;
        private string qrPath;
        private int stableCount = 0;
        private string lastHash = null;   // 二维码内容指纹（FNV-1a，相同大小的新码也能检出）
        private DateTime lastChange;
        public bool Scanned = false;
        public event Action ClosedByScan;
        private Button refreshQr;
        private Func<bool> refreshAction;
        private DateTime refreshAfter = DateTime.MinValue;
        private bool waitingForFreshQr;
        private string previousQrHash;
        private DateTime previousQrWrite;

        public void ConfigureRefresh(Func<bool> action)
        {
            refreshAction = action;
            if (refreshQr != null) return;
            ClientSize = new Size(420, 508);
            refreshQr = new Button { Name = "RefreshQr", Text = "重新获取二维码", Location = new Point(125, 470), Size = new Size(170, 28) };
            refreshQr.Click += delegate
            {
                refreshQr.Enabled = false;
                try
                {
                    string previousHash = FnvHash(qrPath);
                    DateTime previousWrite = File.Exists(qrPath) ? File.GetLastWriteTimeUtc(qrPath) : DateTime.MinValue;
                    if (refreshAction == null || !refreshAction()) { statusLbl.Text = "未重新获取二维码，请检查配置或稍后重试"; return; }
                    previousQrHash = previousHash; previousQrWrite = previousWrite; waitingForFreshQr = true;
                    ClearQrImage("正在重新生成二维码…");
                    Scanned = false;
                    refreshAfter = DateTime.Now.AddSeconds(5);
                }
                catch { statusLbl.Text = "重新获取失败，请检查 DDBOT 运行日志"; }
                finally { refreshQr.Enabled = DateTime.Now >= refreshAfter; }
            };
            Controls.Add(refreshQr);
        }

        /// 主动清空当前显示的旧二维码（换码/重新获取的统一起点，三平台行为一致）。
        /// 🔴 只清 UI 不碰文件——刚扫成功的有效码不能被误删；新码就绪后 PollQr 按指纹自动加载。
        public void ClearQrImage(string statusText)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { ClearQrImage(statusText); }); } catch { }
                return;
            }
            if (IsDisposed) return;
            if (pic.Image != null) { pic.Image.Dispose(); pic.Image = null; }
            try { pic.Invalidate(); } catch { }
            lastHash = null;
            stableCount = 0;
            statusLbl.Text = string.IsNullOrEmpty(statusText) ? "旧二维码已失效，正在获取新码…" : statusText;
        }

        public QrPopup(string title, string qrFile, string tipText, bool requireSettle)
        {
            qrPath = qrFile;
            Text = title;
            ClientSize = new Size(420, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            Font = new Font("Microsoft Sans Serif", 9);

            tip = new Label();
            tip.Location = new Point(10, 8); tip.Size = new Size(400, 40);
            tip.Text = tipText;
            tip.ForeColor = Color.Firebrick;
            tip.Font = new Font("Microsoft Sans Serif", 9, FontStyle.Bold);
            Controls.Add(tip);

            pic = new PictureBox();
            pic.Location = new Point(40, 54); pic.Size = new Size(340, 340);
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.White;
            Controls.Add(pic);

            statusLbl = new Label();
            statusLbl.Location = new Point(10, 402); statusLbl.Size = new Size(400, 22);
            statusLbl.Text = "等待二维码…";
            statusLbl.ForeColor = Color.DimGray;
            Controls.Add(statusLbl);

            Label hint = new Label();
            hint.Location = new Point(10, 428); hint.Size = new Size(400, 34);
            hint.Font = new Font("Microsoft Sans Serif", 8);
            hint.Text = requireSettle
                ? "扫码成功后本窗口会自动关闭；不需要扫码可直接点右上角 X 关闭。"
                : "配置完成后本窗口会自动关闭；不需要配置可直接点右上角 X 关闭。";
            Controls.Add(hint);

            poll = new Timer();
            poll.Interval = 1000;
            poll.Tick += (s, e) => PollQr();
            poll.Start();
            FormClosed += (s, e) => { poll.Stop(); poll.Dispose(); };
            Load += (s, e) => PollQr();
        }

        private void PollQr()
        {
            if (refreshQr != null && DateTime.Now >= refreshAfter) refreshQr.Enabled = true;
            try
            {
                if (!File.Exists(qrPath))
                {
                    // 🔴 文件消失 ≠ 登录成功（计划③验收：删码不误成功）——外部清理/进程异常退出
                    // 也会删码。只提示状态，用户自行判断；Success 仅由登录证据触发
                    // 🔴 但旧图必须立即清空：文件已不在，继续展示=诱导用户扫已失效的码（三平台统一）
                    if (pic.Image != null) ClearQrImage("旧二维码已失效，等待新二维码生成…");
                    else if (stableCount > 0 || Scanned) statusLbl.Text = "二维码已消失（如已扫码登录，请以管理器状态为准）";
                    else statusLbl.Text = "等待二维码生成…";
                    return;
                }
                FileInfo fi = new FileInfo(qrPath);
                if (fi.Length == 0)
                {
                    if (pic.Image != null) ClearQrImage("旧二维码已失效，等待新二维码生成…");
                    else statusLbl.Text = "等待二维码生成…";
                    return;
                }
                // 🔴 按内容指纹刷新（计划③）：相同大小的新二维码也能检出变化（旧逻辑只比文件大小）
                string h = FnvHash(qrPath);
                if (h == null) return;
                if (waitingForFreshQr)
                {
                    if (h == previousQrHash && fi.LastWriteTimeUtc == previousQrWrite)
                    { statusLbl.Text = "正在等待新二维码生成…"; return; }
                    waitingForFreshQr = false;
                }
                if (h != lastHash)
                {
                    lastHash = h;
                    lastChange = DateTime.Now;
                    stableCount = 0;
                    LoadImage();
                }
                else
                {
                    stableCount++;
                    int sec = (int)(DateTime.Now - lastChange).TotalSeconds;
                    statusLbl.Text = "等待扫码（二维码已就绪 " + sec + "s）";
                }
                if (stableCount >= 3 && !Scanned) statusLbl.Text = "二维码已就绪，请扫码";
            }
            catch { statusLbl.Text = "读取二维码失败：" ; }
        }

        // FNV-1a 64 位内容指纹（零依赖；PNG 几 KB，1s 轮询可接受；读失败返回 null 下轮重试）
        private static string FnvHash(string path)
        {
            try
            {
                ulong h = 14695981039346656037UL;
                foreach (byte b in File.ReadAllBytes(path)) { h ^= b; h *= 1099511628211UL; }
                return h.ToString("X16");
            }
            catch { return null; }
        }

        private void LoadImage()
        {
            try
            {
                // 拷贝后再读：避免与程序写文件冲突（半截文件会抛异常）
                string tmp = Path.Combine(Path.GetTempPath(), "dd_qr_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png");
                File.Copy(qrPath, tmp, true);
                Image img = Image.FromFile(tmp);
                Bitmap bmp = new Bitmap(img);
                img.Dispose();
                try { File.Delete(tmp); } catch { }
                Image old = pic.Image;
                pic.Image = bmp;
                if (old != null) old.Dispose();
            }
            catch { }
        }

        private void Success()
        {
            if (Scanned) return;
            Scanned = true;
            statusLbl.Text = "✔ 扫码成功";
            statusLbl.ForeColor = Color.Green;
            try { if (ClosedByScan != null) ClosedByScan(); } catch { }
            Timer t = new Timer();
            t.Interval = 900;
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { Close(); } catch { } };
            t.Start();
        }

        /// 外部主动关闭（如日志检测到登录成功）
        // 🔴 BeginInvoke 后必须 return（计划③）：旧代码异步投递后又同步执行一遍 Success（双触发）
        public void NotifySuccess() { if (InvokeRequired) { try { BeginInvoke((MethodInvoker)NotifySuccess); } catch { } return; } Success(); }
    }

    // ================= DDBOT application.yaml 读写 =================
    // ⚠ 无 YAML 库依赖（零依赖原则）：按缩进做段落的增删改，保留原文注释与顺序
    public static class BotConfig
    {
        public static string YamlPath()
        {
            string d = G.CfgGet("DDBotDir");
            if (string.IsNullOrEmpty(d)) return null;
            return Path.Combine(d, "application.yaml");
        }

        public static bool Exists() { string p = YamlPath(); return p != null && File.Exists(p); }

        private static string DisabledBegin(string section) { return "# ddmanager-disabled: " + section; }
        private static string DisabledEnd(string section) { return "# end-ddmanager-disabled: " + section; }
        public static bool IsSectionDisabled(string section)
        {
            try { return File.ReadAllLines(YamlPath()).Contains(DisabledBegin(section)); }
            catch { return false; }
        }

        // 注释保留整段；标记边界确保恢复时不会解开用户原有注释或相邻平台。
        public static bool SetSectionEnabled(string section, bool enabled)
        {
            if (!Regex.IsMatch(section ?? "", "^[a-zA-Z][a-zA-Z0-9]*$")) return false;
            try
            {
                string p = YamlPath(); var lines = File.ReadAllLines(p, Encoding.UTF8).ToList();
                int begin = lines.IndexOf(DisabledBegin(section)), end;
                if (begin >= 0)
                {
                    if (!enabled) return true;
                    end = lines.IndexOf(DisabledEnd(section), begin + 1);
                    if (end < 0) return false;
                    var restored = lines.Skip(begin + 1).Take(end - begin - 1).ToList();
                    if (restored.Any(l => !l.StartsWith("# "))) return false;
                    restored = restored.Select(l => l.Substring(2)).ToList();
                    lines.RemoveRange(begin, end - begin + 1); lines.InsertRange(begin, restored);
                }
                else
                {
                    begin = lines.FindIndex(l => Regex.IsMatch(l, "^" + section + @"\s*:", RegexOptions.IgnoreCase));
                    if (begin < 0) return false;
                    if (enabled) return true;
                    end = begin + 1;
                    while (end < lines.Count && !Regex.IsMatch(lines[end], @"^[^\s#][^:]*:") && !lines[end].StartsWith("# ddmanager-disabled: ")) end++;
                    var commented = lines.Skip(begin).Take(end - begin).Select(l => "# " + l).ToList();
                    commented.Insert(0, DisabledBegin(section)); commented.Add(DisabledEnd(section));
                    lines.RemoveRange(begin, end - begin); lines.InsertRange(begin, commented);
                }
                return WriteLoginYaml(p, lines);
            }
            catch { G.Log("平台配置修改失败，请检查文件是否可写或被占用"); return false; }
        }

        // 仅清目标平台登录字段，保留订阅、间隔和其他平台；一次原子写入避免半成功。
        public static bool ClearLogin(string section, bool qrLogin)
        {
            if (section != "bilibili" && section != "weibo") return false;
            try
            {
                string p = YamlPath(); var lines = File.ReadAllLines(p, Encoding.UTF8).ToList();
                bool disabled = IsSectionDisabled(section);
                int markerStart = -1, markerEnd = -1;
                if (disabled)
                {
                    markerStart = lines.IndexOf(DisabledBegin(section));
                    markerEnd = lines.IndexOf(DisabledEnd(section), markerStart + 1);
                    if (markerEnd < 0 || lines.Skip(markerStart + 1).Take(markerEnd - markerStart - 1).Any(l => !l.StartsWith("# "))) return false;
                    var restored = lines.Skip(markerStart + 1).Take(markerEnd - markerStart - 1).Select(l => l.Substring(2)).ToList();
                    lines.RemoveRange(markerStart, markerEnd - markerStart + 1); lines.InsertRange(markerStart, restored);
                }
                int start = lines.FindIndex(l => Regex.IsMatch(l, "^" + section + @"\s*:", RegexOptions.IgnoreCase));
                if (start < 0) { lines.Add(section + ":"); start = lines.Count - 1; }
                int end = start + 1;
                while (end < lines.Count && !Regex.IsMatch(lines[end], @"^[^\s#][^:]*:") && !lines[end].StartsWith("# ddmanager-disabled: ")) end++;
                string[] keys = section == "bilibili"
                    ? new[] { "SESSDATA", "bili_jct", "account", "password", "DedeUserID", "DedeUserID__ckMd5", "sid", "refresh_token", "access_token" }
                    : new[] { "sub", "cookie", "cookies", "SUBP" };
                var credentials = new System.Collections.Generic.HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
                int indent = 2;
                for (int i = start + 1; i < end; i++)
                    if (lines[i].Trim().Length > 0 && !lines[i].TrimStart().StartsWith("#"))
                    { indent = lines[i].Length - lines[i].TrimStart().Length; break; }
                bool hasQr = false;
                for (int i = start + 1; i < end; i++)
                {
                    string raw = lines[i]; int n = raw.Length - raw.TrimStart().Length;
                    int colon = raw.IndexOf(':');
                    if (n != indent || colon < 0 || raw.TrimStart().StartsWith("#")) continue;
                    string key = raw.Substring(0, colon).Trim();
                    if (credentials.Contains(key)) lines[i] = new string(' ', indent) + key + ": \"\"";
                    if (key.Equals("qrlogin", StringComparison.OrdinalIgnoreCase))
                    { lines[i] = new string(' ', indent) + "qrlogin: " + (qrLogin ? "true" : "false"); hasQr = true; }
                }
                if (!hasQr) lines.Insert(end, new string(' ', indent) + "qrlogin: " + (qrLogin ? "true" : "false"));
                if (disabled && !qrLogin)
                {
                    int count = markerEnd - markerStart - 1 + (hasQr ? 0 : 1);
                    var commented = lines.Skip(markerStart).Take(count).Select(l => "# " + l).ToList();
                    commented.Insert(0, DisabledBegin(section)); commented.Add(DisabledEnd(section));
                    lines.RemoveRange(markerStart, count); lines.InsertRange(markerStart, commented);
                }
                return WriteLoginYaml(p, lines);
            }
            catch { G.Log("清除登录失败，请检查配置文件是否可写或被占用"); return false; }
        }
        private static bool WriteLoginYaml(string p, System.Collections.Generic.List<string> lines)
        {
            string temp = p + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                File.Replace(temp, p, p + ".mgrbak"); return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        /// 读取某段落的键值（大小写不敏感，与 viper 的行为一致）
        public static Dictionary<string, string> GetSection(string section)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string p = YamlPath();
            if (p == null || !File.Exists(p)) return map;
            try
            {
                bool inSec = false;
                foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
                {
                    if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                    int indent = raw.Length - raw.TrimStart().Length;
                    if (indent == 0)
                    {
                        string head = raw.Split(':')[0].Trim();
                        inSec = head.Equals(section, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (inSec)
                    {
                        int ci = raw.IndexOf(':');
                        if (ci < 0) continue;
                        string k = raw.Substring(0, ci).Trim();
                        string v = raw.Substring(ci + 1).Trim();
                        if (k.Length > 0) map[k] = v;
                    }
                }
            }
            catch { }
            return map;
        }

        public static bool HasSection(string section)
        {
            string p = YamlPath();
            if (p == null || !File.Exists(p)) return false;
            foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
            {
                if (raw.Length == 0 || raw.StartsWith(" ") || raw.StartsWith("\t") || raw.StartsWith("#")) continue;
                string head = raw.Split(':')[0].Trim();
                if (head.Equals(section, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// 设置段落内的键（段落不存在则创建）；空值写为空
        public static bool SetValue(string section, string key, string value)
        {
            if (IsSectionDisabled(section) && !SetSectionEnabled(section, true)) return false;
            string p = YamlPath();
            if (p == null || !File.Exists(p)) return false;
            try
            {
                List<string> lines = File.ReadAllLines(p, Encoding.UTF8).ToList();
                int secStart = -1, secEnd = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string raw = lines[i];
                    if (secStart >= 0 && raw.StartsWith("# ddmanager-disabled: ")) { secEnd = i; break; }
                    if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                    int indent = raw.Length - raw.TrimStart().Length;
                    if (indent != 0) continue;
                    string head = raw.Split(':')[0].Trim();
                    if (secStart < 0)
                    {
                        if (head.Equals(section, StringComparison.OrdinalIgnoreCase)) secStart = i;
                    }
                    else { secEnd = i; break; }
                }
                    if (secStart < 0)
                    {
                        // 段落不存在 → 追加（官方 yaml 顶层段的子键统一 2 空格缩进）
                        if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                        lines.Add(section + ":");
                        lines.Add("  " + key + ": " + value);
                        BackupYaml(p);
                        File.WriteAllLines(p, lines, new UTF8Encoding(false));
                        return true;
                    }
                // 段级缩进跟随段内现有子键（weibo/bilibili 等官方段是 2 空格；写死 4 空格会破坏 yaml 结构）
                int secIndent = 2;
                for (int i = secStart + 1; i < secEnd; i++)
                {
                    string raw = lines[i];
                    if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                    int indent = raw.Length - raw.TrimStart().Length;
                    if (indent > 0) { secIndent = indent; break; }
                }
                for (int i = secStart + 1; i < secEnd; i++)
                {
                    string raw = lines[i];
                    if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                    int indent = raw.Length - raw.TrimStart().Length;
                    if (indent == 0) break;
                    // 只匹配与段级缩进一致的键行——子段（如 weibo.sub）里的同名键不属于本段
                    if (indent != secIndent) continue;
                    int ci = raw.IndexOf(':');
                    if (ci < 0) continue;
                    if (raw.Substring(0, ci).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = raw.Substring(0, indent) + key + ": " + value;
                        BackupYaml(p);
                        File.WriteAllLines(p, lines, new UTF8Encoding(false));
                        return true;
                    }
                }
                lines.Insert(secEnd, new string(' ', secIndent) + key + ": " + value);
                BackupYaml(p);
                File.WriteAllLines(p, lines, new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) { G.Log("写 application.yaml 失败: " + ex.Message); return false; }
        }

        /// 追加整段（用于 twitcasting/twitter 等需要多个键的平台）
        public static bool EnsureSection(string section, string[] kvLines)
        {
            if (IsSectionDisabled(section) && !SetSectionEnabled(section, true)) return false;
            if (HasSection(section))
            {
                foreach (string kv in kvLines)
                {
                    int ci = kv.IndexOf(':');
                    if (ci > 0 && !SetValue(section, kv.Substring(0, ci).Trim(), kv.Substring(ci + 1).Trim())) return false;
                }
                return true;
            }
            string p = YamlPath();
            if (p == null || !File.Exists(p)) return false;
            try
            {
                List<string> lines = File.ReadAllLines(p, Encoding.UTF8).ToList();
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                lines.Add(section + ":");
                foreach (string kv in kvLines) lines.Add("  " + kv);   // 官方 yaml 段级子键 2 空格缩进
                BackupYaml(p);
                File.WriteAllLines(p, lines, new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) { G.Log("写 application.yaml 失败: " + ex.Message); return false; }
        }

        /// 修改 application.yaml 前备份到同目录 .mgrbak（单份覆盖；启动失败时可指引用户恢复）
        private static void BackupYaml(string p)
        {
            try { File.Copy(p, p + ".mgrbak", true); } catch { }
        }

        /// 删除段落（停用订阅：移除该平台段落即可——DDBOT 以"存在段落即启用"判定）
        public static bool RemoveSection(string section)
        {
            string p = YamlPath();
            if (p == null || !File.Exists(p)) return false;
            try
            {
                List<string> lines = File.ReadAllLines(p, Encoding.UTF8).ToList();
                int start = -1, end = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string raw = lines[i];
                    if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith("#")) continue;
                    if (raw.Length - raw.TrimStart().Length != 0) continue;
                    string head = raw.Split(':')[0].Trim();
                    if (start < 0) { if (head.Equals(section, StringComparison.OrdinalIgnoreCase)) start = i; }
                    else { end = i; break; }
                }
                if (start < 0) return false;
                // 连同上方相邻注释块一起删（注释是该段的说明，留着会误导）
                int delStart = start;
                for (int i = start - 1; i >= 0; i--)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("#")) delStart = i; else break;
                }
                lines.RemoveRange(delStart, end - delStart);
                BackupYaml(p);
                File.WriteAllLines(p, lines, new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) { G.Log("改 application.yaml 失败: " + ex.Message); return false; }
        }

        // ---- 平台状态判定 ----
        internal static bool HasCredentialValue(string raw)
        {
            if (raw == null) return false;
            string value = raw.Trim();
            if (value.StartsWith("\""))
            {
                Match m = Regex.Match(value, "^\"(?:\\\\.|[^\"\\\\])*\"(?=\\s*(?:#|$))");
                if (!m.Success) return false;
                try { value = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string>(m.Value); }
                catch { return false; }
            }
            else if (value.StartsWith("'"))
            {
                Match m = Regex.Match(value, "^'((?:''|[^'])*)'\\s*(?:#.*)?$");
                if (!m.Success) return false;
                value = m.Groups[1].Value.Replace("''", "'");
            }
            else value = Regex.Replace(value, "(?:^|\\s+)#.*$", "");
            value = (value ?? "").Trim();
            return value.Length > 0 && value != "~" && !value.Equals("null", StringComparison.OrdinalIgnoreCase);
        }

        public static bool BiliConfigured()
        {
            Dictionary<string, string> b = GetSection("bilibili");
            string sess, jct;
            bool has = b.TryGetValue("SESSDATA", out sess) && b.TryGetValue("bili_jct", out jct)
                && HasCredentialValue(sess) && HasCredentialValue(jct);
            // 账号密码方式（当前官方标注不可用，但仍兼容判断）
            if (!has)
            {
                string acc, pwd;
                if (b.TryGetValue("account", out acc) && b.TryGetValue("password", out pwd)
                    && acc.Trim().Trim('"').Length > 0) has = true;
            }
            return has;
        }
        public static bool TwitcastingConfigured()
        {
            Dictionary<string, string> t = GetSection("twitcasting");
            string cid, cs;
            return t.TryGetValue("clientId", out cid) && t.TryGetValue("clientSecret", out cs)
                && cid.Trim().Trim('"').Length > 0 && cs.Trim().Trim('"').Length > 0;
        }
        public static bool TwitterConfigured() { return HasSection("twitter"); }
        public static bool WeiboConfigured()
        {
            string sub; var values = GetSection("weibo");
            return values.TryGetValue("sub", out sub) && HasCredentialValue(sub);
        }
        public static bool ProxyConfigured()
        {
            Dictionary<string, string> p = GetSection("proxy");
            string type;
            if (!p.TryGetValue("type", out type)) return false;
            type = type.Trim().Trim('"');
            return type.Length > 0 && !type.Equals("off", StringComparison.OrdinalIgnoreCase);
        }
    }

    // ================= NapCat OneBot 配置（WS 客户端） =================
    public static class NapCatConfig
    {
        public static List<string> OneBotFiles()
        {
            List<string> res = new List<string>();
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) return res;
            string cfg = Path.Combine(dir, "config");
            if (!Directory.Exists(cfg)) return res;
            foreach (string f in Directory.GetFiles(cfg, "onebot11_*.json")) res.Add(f);
            return res;
        }

        /// NapCat 是否已配置指向 DDBOT 的 WS 客户端
        public static bool IsWsConfigured(string expectUrl, string expectToken)
        {
            foreach (string f in OneBotFiles())
            {
                try
                {
                    Dictionary<string, object> d = JsonRead(f);
                    Dictionary<string, object> net = AsObj(d, "network");
                    foreach (object o in AsArr(net, "websocketClients"))
                    {
                        Dictionary<string, object> c = AsObj(o);
                        if (c == null) continue;
                        bool enable = AsBool(c, "enable");
                        string url = AsStr(c, "url").TrimEnd('/');
                        string tok = AsStr(c, "token").Trim();
                        if (!enable) continue;
                        if (expectUrl != null && !url.Equals(expectUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) continue;
                        if (!string.IsNullOrEmpty(expectToken) && !tok.Equals(expectToken.Trim(), StringComparison.Ordinal)) continue;
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        /// 文件里是否存在任意已启用的 WS 客户端（不比对 URL/Token）——
        /// 自检日志用于区分"完全没配"与"有连接但都不是指向 DDBOT 的"（如 astrobot 等）；
        /// 状态灯判定不用它（用户定版：其他程序的连接与本管理器无关）
        public static bool HasAnyEnabledWsClient()
        {
            foreach (string f in OneBotFiles())
            {
                try
                {
                    Dictionary<string, object> d = JsonRead(f);
                    Dictionary<string, object> net = AsObj(d, "network");
                    foreach (object o in AsArr(net, "websocketClients"))
                    {
                        Dictionary<string, object> c = AsObj(o);
                        if (c != null && AsBool(c, "enable")) return true;
                    }
                }
                catch { }
            }
            return false;
        }

/// 写入/更新 WS 客户端配置（幂等）。
        /// 不整体用 JavaScriptSerializer 回写（实测它对嵌套 Dictionary 元素序列化不可靠，
        /// 写入后 websocketClients 仍为空）；改为文本级定位替换，其余字段原样保留。
        public static bool WriteWsClient(string url, string token, out string msg)
        {
            List<string> files = OneBotFiles();
            if (files.Count == 0) { msg = "未找到 NapCat 的 onebot11_*.json 配置（NapCat 未安装或未登录过？）"; return false; }
            int ok = 0;
            var errs = new List<string>();
            foreach (string f in files)
            {
                try
                {
                    string txt = File.ReadAllText(f, Encoding.UTF8);
                    if (txt.Length > 0 && txt[0] == '﻿') txt = txt.Substring(1);
                    txt = RewriteWsClient(txt, url, token);
                    string temp = f + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllText(temp, txt, new UTF8Encoding(false));
                        File.Replace(temp, f, null);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    ok++;
                }
                catch (Exception ex) { errs.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            msg = ok > 0 ? ("已写入 " + ok + " 个 NapCat 配置文件"
                         + (errs.Count > 0 ? "（部分失败：" + string.Join("；", errs.ToArray()) + "）" : "")
                         + "，需重启 NapCat 生效")
                        : ("写入失败：" + string.Join("；", errs.ToArray()));
            return ok > 0;
        }

        internal static string RewriteWsClient(string text, string url, string token)
        {
            var parser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
            var root = parser.Deserialize<Dictionary<string, object>>(text);
            if (AsObj(root, "network") == null) throw new InvalidDataException("network 段缺失或不是对象，未修改配置");
            int rootStart = SkipJsonSpace(text, 0);
            int networkStart, networkEnd;
            if (!FindJsonMember(text, rootStart, "network", parser, out networkStart, out networkEnd))
                throw new InvalidDataException("network 段缺失，未修改配置");
            string entry = parser.Serialize(new Dictionary<string, object> {
                { "name", "DDBOT" }, { "enable", true }, { "url", url ?? "" },
                { "messagePostFormat", "array" }, { "reportSelfMessage", false },
                { "reconnectInterval", 5000 }, { "token", token ?? "" },
                { "debug", false }, { "heartInterval", 30000 }
            });
            int arrayStart, arrayEnd;
            string updated;
            if (FindJsonMember(text, networkStart, "websocketClients", parser, out arrayStart, out arrayEnd))
            {
                if (text[arrayStart] != '[') throw new InvalidDataException("websocketClients 不是数组，未修改配置");
                var clients = new List<string>();
                bool replaced = false;
                int cursor = SkipJsonSpace(text, arrayStart + 1);
                while (cursor < arrayEnd && text[cursor] != ']')
                {
                    int end = JsonValueEnd(text, cursor);
                    string raw = text.Substring(cursor, end - cursor);
                    var client = parser.DeserializeObject(raw) as Dictionary<string, object>;
                    bool match = client != null && (AsStr(client, "name").Equals("DDBOT", StringComparison.OrdinalIgnoreCase) ||
                        AsStr(client, "url").TrimEnd('/').Equals((url ?? "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
                    if (!match) clients.Add(raw);
                    else if (!replaced) { clients.Add(entry); replaced = true; }
                    cursor = SkipJsonSpace(text, end);
                    if (cursor < arrayEnd && text[cursor] == ',') cursor = SkipJsonSpace(text, cursor + 1);
                }
                if (!replaced) clients.Insert(0, entry);
                updated = text.Substring(0, arrayStart) + "[" + string.Join(",", clients.ToArray()) + "]" + text.Substring(arrayEnd);
            }
            else
            {
                int insertion = networkStart + 1;
                bool empty = text[SkipJsonSpace(text, insertion)] == '}';
                updated = text.Substring(0, insertion) + "\"websocketClients\":[" + entry + "]" +
                    (empty ? "" : ",") + text.Substring(insertion);
            }
            parser.Deserialize<Dictionary<string, object>>(updated);
            return updated;
        }

        private static int SkipJsonSpace(string text, int start)
        {
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
            return start;
        }

        private static int JsonValueEnd(string text, int start)
        {
            bool inString = false, escaped = false;
            int depth = 0;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') { inString = false; if (depth == 0) return i + 1; }
                }
                else if (c == '"') inString = true;
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']')
                {
                    if (depth == 0) return i;
                    if (--depth == 0) return i + 1;
                }
                else if (depth == 0 && (c == ',' || char.IsWhiteSpace(c))) return i;
            }
            if (depth != 0 || inString) throw new InvalidDataException("JSON 配置未闭合，未修改文件");
            return text.Length;
        }

        private static bool FindJsonMember(string text, int objectStart, string key,
            System.Web.Script.Serialization.JavaScriptSerializer parser, out int valueStart, out int valueEnd)
        {
            valueStart = valueEnd = -1;
            int cursor = SkipJsonSpace(text, objectStart + 1);
            while (cursor < text.Length && text[cursor] != '}')
            {
                int keyEnd = JsonValueEnd(text, cursor);
                string name = parser.Deserialize<string>(text.Substring(cursor, keyEnd - cursor));
                int colon = SkipJsonSpace(text, keyEnd);
                if (colon >= text.Length || text[colon] != ':') throw new InvalidDataException("JSON 成员缺少冒号，未修改配置");
                int start = SkipJsonSpace(text, colon + 1);
                int end = JsonValueEnd(text, start);
                if (name == key) { valueStart = start; valueEnd = end; return true; }
                cursor = SkipJsonSpace(text, end);
                if (cursor < text.Length && text[cursor] == ',') cursor = SkipJsonSpace(text, cursor + 1);
            }
            return false;
        }

        /// 读取 NapCat WebUI 配置（token 来自 NapCat 自己的文件，绝不写死在程序里）
        public static bool TryGetWebui(out string host, out int port, out string token, out string err)
        {
            host = "127.0.0.1"; port = 6099; token = ""; err = "";
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) { err = "未配置 NapCat 目录"; return false; }
            string f = Path.Combine(dir, "config", "webui.json");
            if (!File.Exists(f)) { err = "未找到 " + f + "（NapCat 未安装或未首次启动）"; return false; }
            try
            {
                Dictionary<string, object> d = JsonRead(f);
                string h = AsStr(d, "host"); if (h.Length > 0) host = h;
                string p2 = AsStr(d, "port"); int pi; if (int.TryParse(p2, out pi) && pi > 0) port = pi;
                token = AsStr(d, "token");
                bool off = AsBool(d, "disableWebUI");
                if (off) { err = "NapCat 的 WebUI 已被禁用（webui.json 里 disableWebUI=true）"; return false; }
                if (token.Length == 0) { err = "webui.json 中没有 token（NapCat 版本较旧？）"; return false; }
                return true;
            }
            catch (Exception ex) { err = "读取 webui.json 失败: " + ex.Message; return false; }
        }

        /// 打开 NapCat WebUI 并携带 token（免登录）。
        /// token 从 NapCat 自己的 webui.json 读取——绝不写死在程序里，只在本机拼进 URL，
        /// 不落盘、不进日志，开源分发不泄露任何凭据。
        public static bool OpenWebui(out string err)
        {
            err = "";
            string host, token; int port;
            if (!TryGetWebui(out host, out port, out token, out err)) return false;
            string useHost = (host == "0.0.0.0" || host == "::" || host.Length == 0) ? "127.0.0.1" : host;
            // host 来自用户本机 webui.json——白名单字符防 URL 结构注入（Mimosa L3）
            if (!System.Text.RegularExpressions.Regex.IsMatch(useHost, "^[A-Za-z0-9._-]+$"))
            { err = "webui.json 的 host 含异常字符，已拒绝打开"; return false; }
            var ub = new UriBuilder("http", useHost, port, "/webui", "?token=" + Uri.EscapeDataString(token));
            string url = ub.Uri.AbsoluteUri;
            try
            {
                Util.StartViaCmd("start \"\" \"%DDS_URL%\"", null,
                    new System.Collections.Hashtable { { "DDS_URL", url } });
                G.Log("已打开 NapCat WebUI（token 已自动携带，免登录）"); return true;
            }
            catch (Exception ex) { err = "打开浏览器失败: " + ex.Message; return false; }
        }

        // ---- JSON 读写（Newtonsoft 不可用，用 JavaScriptSerializer + 手工拼装）----
        private static readonly System.Web.Script.Serialization.JavaScriptSerializer J =
            new System.Web.Script.Serialization.JavaScriptSerializer() { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };

        public static Dictionary<string, object> JsonRead(string file)
        {
            string txt = File.ReadAllText(file, Encoding.UTF8);
            if (txt.Length > 0 && txt[0] == '﻿') txt = txt.Substring(1);
            return J.Deserialize<Dictionary<string, object>>(txt);
        }

        public static string JsonWrite(Dictionary<string, object> obj)
        {
            return J.Serialize(obj);
        }

        public static Dictionary<string, object> AsObj(Dictionary<string, object> d, string k)
        {
            if (d == null) return null;
            object v;
            return d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }
        public static Dictionary<string, object> AsObj(object o)
        {
            return o as Dictionary<string, object>;
        }
        private static List<object> AsArr(Dictionary<string, object> d, string k)
        {
            List<object> res = new List<object>();
            if (d == null) return res;
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return res;
            object[] arr = v as object[];
            if (arr != null) { res.AddRange(arr); return res; }
            // 🔴 JavaScriptSerializer 把 JSON 数组反序列化为 ArrayList（不是 object[]）——
            //    只认 object[] 会让"是否已配置"永远判 false（实测 status 灯常红）
            var lst = v as System.Collections.IEnumerable;
            if (lst != null) foreach (object o in lst) res.Add(o);
            return res;
        }
        public static string AsStr(Dictionary<string, object> d, string k)
        {
            if (d == null) return "";
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }
        public static bool AsBool(Dictionary<string, object> d, string k)
        {
            string s = AsStr(d, k);
            return s.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
