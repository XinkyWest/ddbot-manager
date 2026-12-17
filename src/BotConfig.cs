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
        public bool UserDismissed = false;
        public bool AdminSessionMode = false;
        public string AdminLoginSessionId = null;
        private int adminSessionGen = 0;
        private volatile bool adminPollBusy = false;
        private DateTime lastAdminPollAt = DateTime.MinValue;
        public event Action ClosedByScan;
        private Button refreshQr;
        private Func<bool> refreshAction;
        private DateTime refreshAfter = DateTime.MinValue;
        private bool waitingForFreshQr;
        private string previousQrHash;
        private DateTime previousQrWrite;

        /// R6：平台码窗的"本轮基线"——创建/重开时凭据为空的时间点（null=开窗时已有凭据，
        /// 不参与自动关窗）。只有 MainForm.TickPlatformQrSuccess 消费：基线存在 + 凭据变有效
        /// + 本轮平台成功事件 ≥ 基线，三条件齐才关窗。NapCat 码窗不设此字段（平台隔离）。
        public DateTime? PlatformOpenedEmptyAt;

        /// 2026-10-24 用户实测：已有凭据时开窗（切换账号场景）基线为 null 永不自动关——
        /// 补凭据快照：开窗记录当时凭据值；平台成功事件晚于开窗**且**凭据值已变化（=换了号）
        /// 才关窗。同号重登（值不变）不自动关，避免旧会话误关。
        public string PlatformCredSnapshot = null;
        public DateTime PlatformOpenedAt = DateTime.MinValue;

        /// 平台标识：napcat / bilibili / weibo——决定过期/等待等文案的扫码对象称呼
        public string Platform = "napcat";

        /// 文案助手：按平台给出扫码对象称呼（机器人QQ / B站账号 / 微博账号）——
        /// 2026-10-24 Codex 审查：微博码窗曾写"重新扫码登录机器人QQ"（跨平台文案错误）
        public string ScanTargetText()
        {
            if (Platform == "weibo") return "微博账号";
            if (Platform == "bilibili") return "B站账号";
            return "机器人QQ";
        }

        /// R6：记录/重置本轮基线。仅在当前凭据确实为空时记录时间点；
        /// 凭据非空（旧 Cookie 残留）置 null，宁可不开自动关窗也不误关。
        /// 2026-10-24 增补：同时记录凭据快照与开窗时间（切换账号关窗判定用）。
        public void ResetPlatformBaseline(string section)
        {
            string snap = BotConfig.CredSnapshot(section);
            bool empty = string.IsNullOrEmpty(snap);
            PlatformCredSnapshot = snap ?? "";
            PlatformOpenedAt = DateTime.Now;
            PlatformOpenedEmptyAt = empty ? DateTime.Now : (DateTime?)null;
        }

        public void ConfigureRefresh(Func<bool> action)
        {
            refreshAction = action;
            if (refreshQr != null) return;
            ClientSize = new Size(420, 508);
            refreshQr = new Button
            {
                Name = "RefreshQr", Text = "重新获取二维码", Location = new Point(125, 470), Size = new Size(170, 28),
                FlatStyle = FlatStyle.Flat, BackColor = MainForm.Accent, ForeColor = Color.White
            };
            refreshQr.FlatAppearance.BorderSize = 0;
            refreshQr.FlatAppearance.MouseOverBackColor = MainForm.AccentSoft;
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

        /// 主动清空当前显示的旧二维码（换码/重新获取统一起点，三平台一致）。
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
            TopMost = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = MainForm.Card;
            ForeColor = MainForm.Fg;

            tip = new Label();
            tip.Location = new Point(14, 10); tip.Size = new Size(392, 40);
            tip.Text = tipText;
            tip.ForeColor = MainForm.Fg;
            tip.BackColor = MainForm.Card;
            tip.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            Controls.Add(tip);

            pic = new PictureBox();
            pic.Location = new Point(40, 54); pic.Size = new Size(340, 340);
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.White;
            Controls.Add(pic);

            statusLbl = new Label();
            statusLbl.Location = new Point(14, 402); statusLbl.Size = new Size(392, 22);
            statusLbl.Text = "等待二维码…";
            statusLbl.ForeColor = MainForm.FgDim;
            statusLbl.BackColor = MainForm.Card;
            Controls.Add(statusLbl);

            Label hint = new Label();
            hint.Location = new Point(14, 428); hint.Size = new Size(392, 34);
            hint.Font = new Font("Microsoft YaHei UI", 8.2f);
            hint.ForeColor = MainForm.FgDim;
            hint.BackColor = MainForm.Card;
            hint.Text = requireSettle
                ? "扫码成功后本窗口会自动关闭；不需要扫码可直接点右上角 X 关闭。"
                : "配置完成后本窗口会自动关闭；不需要配置可直接点右上角 X 关闭。";
            Controls.Add(hint);

            HandleCreated += delegate { try { G.ApplyDarkWindow(Handle); G.ApplyDarkThemeRecursive(this); } catch { } };

            poll = new Timer();
            poll.Interval = 1000;
            poll.Tick += (s, e) => PollQr();
            poll.Start();
            FormClosing += (s, e) =>
            {
                if (!Scanned && e.CloseReason == CloseReason.UserClosing) UserDismissed = true;
            };
            FormClosed += (s, e) =>
            {
                poll.Stop(); poll.Dispose();
                string sid = AdminLoginSessionId;
                AdminLoginSessionId = null;
                adminSessionGen++;
                if (!Scanned && !string.IsNullOrEmpty(sid))
                {
                    System.Threading.Tasks.Task.Run(delegate { DdbotAdminApi.CancelLoginQrSession(sid); });
                }
            };
            Load += (s, e) => PollQr();
        }

        /// <summary>进入无重启 Admin API 扫码会话等待态（清空旧图并取消上一个会话）。</summary>
        public int BeginAdminSession(string statusText)
        {
            AdminSessionMode = true;
            UserDismissed = false;
            Scanned = false;
            string oldSid = AdminLoginSessionId;
            AdminLoginSessionId = null;
            int gen = ++adminSessionGen;
            if (!string.IsNullOrEmpty(oldSid))
                System.Threading.Tasks.Task.Run(delegate { DdbotAdminApi.CancelLoginQrSession(oldSid); });
            ClearQrImage(string.IsNullOrEmpty(statusText) ? "正在向 DDBOT 获取最新二维码（无需重启）…" : statusText);
            return gen;
        }

        /// <summary>向无重启扫码窗写入新会话与 PNG 二维码字节（UI 线程安全）。</summary>
        public void ApplyAdminQrSession(int gen, string sessionId, byte[] pngBytes, string statusText)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { ApplyAdminQrSession(gen, sessionId, pngBytes, statusText); }); } catch { }
                return;
            }
            if (IsDisposed || gen != adminSessionGen) return;
            AdminSessionMode = true;
            AdminLoginSessionId = sessionId;
            lastChange = DateTime.Now;
            lastAdminPollAt = DateTime.MinValue;
            stableCount = 0;
            waitingForFreshQr = false;
            try
            {
                using (var ms = new MemoryStream(pngBytes))
                using (var img = Image.FromStream(ms))
                {
                    Bitmap bmp = new Bitmap(img);
                    Image old = pic.Image;
                    pic.Image = bmp;
                    if (old != null) old.Dispose();
                }
                statusLbl.Text = string.IsNullOrEmpty(statusText) ? "二维码已就绪，请扫码（无需重启 DDBOT）" : statusText;
                statusLbl.ForeColor = MainForm.FgDim;
            }
            catch (Exception ex)
            {
                ClearQrImage("二维码图片解析失败：" + ex.Message);
            }
        }

        public void SetStatusText(string text, bool isError)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { SetStatusText(text, isError); }); } catch { }
                return;
            }
            if (IsDisposed) return;
            statusLbl.Text = text ?? "";
            statusLbl.ForeColor = isError ? MainForm.Danger : MainForm.FgDim;
        }

        private void PollQr()
        {
            if (refreshQr != null && DateTime.Now >= refreshAfter) refreshQr.Enabled = true;
            if (Scanned) return;
            if (AdminSessionMode)
            {
                PollAdminQrSession();
                return;
            }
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
                // R05：过期文案——QQ 登录码有效期约 2 分钟，超时后明确告知用户点刷新
                if (stableCount >= 3 && !Scanned)
                {
                    int age = (int)(DateTime.Now - lastChange).TotalSeconds;
                    statusLbl.Text = age >= 120
                        ? "当前二维码已失效，请点击刷新二维码重新扫码登录" + ScanTargetText()
                        : "二维码已就绪，请扫码";
                    statusLbl.ForeColor = age >= 120 ? MainForm.Danger : MainForm.FgDim;
                }
            }
            catch { statusLbl.Text = "读取二维码失败，稍后自动重试"; }
        }

        private void PollAdminQrSession()
        {
            string sid = AdminLoginSessionId;
            if (string.IsNullOrEmpty(sid) || adminPollBusy) return;
            if ((DateTime.Now - lastAdminPollAt).TotalMilliseconds < 1800) return;
            lastAdminPollAt = DateTime.Now;
            adminPollBusy = true;
            int gen = adminSessionGen;
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    string st, msg, err;
                    bool ok = DdbotAdminApi.GetLoginQrStatus(sid, out st, out msg, out err);
                    if (!ok || IsDisposed || gen != adminSessionGen) return;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed || gen != adminSessionGen || Scanned) return;
                        if (string.Equals(st, "confirmed", StringComparison.OrdinalIgnoreCase))
                        {
                            AdminLoginSessionId = null;
                            G.Log(ScanTargetText() + "无重启扫码登录成功（DDBOT 已写入配置并生效）——关闭二维码窗口");
                            NotifySuccess();
                        }
                        else if (string.Equals(st, "scanned", StringComparison.OrdinalIgnoreCase))
                        {
                            ShowPendingConfirm();
                        }
                        else if (string.Equals(st, "expired", StringComparison.OrdinalIgnoreCase))
                        {
                            AdminLoginSessionId = null;
                            ClearQrImage("当前二维码已过期，请点击下方「重新获取二维码」");
                            statusLbl.ForeColor = MainForm.Danger;
                        }
                        else if (string.Equals(st, "failed", StringComparison.OrdinalIgnoreCase))
                        {
                            AdminLoginSessionId = null;
                            ClearQrImage("扫码失败：" + (string.IsNullOrEmpty(msg) ? "请重试" : msg));
                            statusLbl.ForeColor = MainForm.Danger;
                        }
                    });
                }
                catch { }
                finally { adminPollBusy = false; }
            });
        }

        public void UpdateQrPath(string newPath)
        {
            if (string.IsNullOrEmpty(newPath) || string.Equals(qrPath, newPath, StringComparison.OrdinalIgnoreCase)) return;
            qrPath = newPath;
            lastHash = null;
            stableCount = 0;
            waitingForFreshQr = false;
        }

        public void RefreshNow()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { RefreshNow(); }); } catch { }
                return;
            }
            PollQr();
        }

        // FNV-1a 64 位内容指纹（零依赖；PNG 几 KB，1s 轮询可接受；读失败返回 null 下轮重试）
        internal static string ComputeFileHash(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                ulong h = 14695981039346656037UL;
                foreach (byte b in File.ReadAllBytes(path)) { h ^= b; h *= 1099511628211UL; }
                return h.ToString("X16");
            }
            catch { return null; }
        }

        private static string FnvHash(string path)
        {
            return ComputeFileHash(path);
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
            statusLbl.ForeColor = Color.FromArgb(97, 211, 156);
            try { if (ClosedByScan != null) ClosedByScan(); } catch { }
            Timer t = new Timer();
            t.Interval = 900;
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { Close(); } catch { } };
            t.Start();
        }

        /// 外部主动关闭（如日志检测到登录成功）
        // 🔴 BeginInvoke 后必须 return（计划③）：旧代码异步投递后又同步执行一遍 Success（双触发）
        /// 已扫码待手机确认：只更新提示，不关窗、不当作登录成功。
        /// qrLoginAccepted 只代表手机已确认，core 尚未就绪，此时取号必然失败。
        public void ShowPendingConfirm()
        {
            if (InvokeRequired) { try { BeginInvoke((MethodInvoker)ShowPendingConfirm); } catch { } return; }
            try
            {
                if (Scanned) return;
                statusLbl.Text = "已扫码，请在手机上确认登录";
                statusLbl.ForeColor = Color.FromArgb(240, 185, 90);
            }
            catch { }
        }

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
            string stage0, why0;
            if (!EnsureYamlReadyForWrite(RepairConfirm, out stage0, out why0))
            {
                G.Log("平台配置修改未执行（" + StageText(stage0) + "）：" + why0);
                return false;
            }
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
        /// R6：写凭据前的完整闭环——检查 → 提示 → 用户同意修复 → 备份+原子局部修复 →
        /// 重新读取 → 复检。任何"不确定/拒绝/修复无效"都不写、不删码、不重启。
        public static Func<string, bool> RepairConfirm = null;

        /// 阶段名转中文，日志/提示都要能看懂
        internal static string StageText(string stage)
        {
            switch (stage)
            {
                case "ok": return "格式正常";
                case "repaired": return "已修复格式";
                case "refused": return "用户拒绝修复";
                case "ambiguous": return "存在需人工确认的格式问题";
                case "repair-failed": return "修复失败";
                case "repair-ineffective": return "修复后复检未通过";
                default: return "读取配置出错";
            }
        }

        public static bool EnsureYamlReadyForWrite(Func<string, bool> confirm, out string stage, out string detail)
        {
            stage = "ok"; detail = "";
            string d; List<int> lines;
            YamlState st;
            try { st = PreflightYaml(out d, out lines); }
            catch (Exception ex) { stage = "error"; detail = "读取 application.yaml 出错：" + ex.Message; return false; }
            if (st == YamlState.Valid) return true;
            if (st == YamlState.Ambiguous) { stage = "ambiguous"; detail = d; return false; }
            if (confirm == null || !confirm(d)) { stage = "refused"; detail = d; return false; }
            string rd;
            if (!RepairYamlIndent(lines, out rd)) { stage = "repair-failed"; detail = rd; return false; }
            try { st = PreflightYaml(out d, out lines); }
            catch (Exception ex) { stage = "error"; detail = "修复后复检出错：" + ex.Message; return false; }
            if (st != YamlState.Valid) { stage = "repair-ineffective"; detail = d; return false; }
            stage = "repaired"; detail = rd;
            return true;
        }

        /// 清除后的读回校验：目标凭据必须为空（或不存在），qrlogin 与请求一致
        private static bool VerifyCleared(string section, bool qrLogin)
        {
            try
            {
                System.Collections.Generic.Dictionary<string, string> sec = GetSection(section);
                if (sec == null) return false;
                string[] keys = section == "bilibili" ? new[] { "SESSDATA", "bili_jct" } : new[] { "sub" };
                foreach (string k in keys)
                {
                    string v;
                    if (sec.TryGetValue(k, out v))
                    {
                        string t = (v ?? "").Trim().Trim('"');
                        if (t.Length > 0) return false;
                    }
                }
                string q;
                if (sec.TryGetValue("qrlogin", out q))
                {
                    bool isTrue = (q ?? "").Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (isTrue != qrLogin) return false;
                }
                return true;
            }
            catch { return false; }
        }

        public static bool ClearLogin(string section, bool qrLogin)
        {
            if (section != "bilibili" && section != "weibo") return false;
            // R6：格式问题必须在这里就地修好，否则后面 WriteLoginYaml 会直接拒绝，
            // 表现为"点了清除登录但凭据没删"（用户实测）。
            string stage, why;
            if (!EnsureYamlReadyForWrite(RepairConfirm, out stage, out why))
            {
                G.Log("清除登录未执行（" + StageText(stage) + "）：" + why);
                return false;
            }
            if (stage == "repaired") G.Log("清除登录前已修复 YAML 缩进：" + why);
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
                bool hasQr = false, hasMode = false;
                for (int i = start + 1; i < end; i++)
                {
                    string raw = lines[i]; int n = raw.Length - raw.TrimStart().Length;
                    int colon = raw.IndexOf(':');
                    if (n != indent || colon < 0 || raw.TrimStart().StartsWith("#")) continue;
                    string key = raw.Substring(0, colon).Trim();
                    if (credentials.Contains(key)) lines[i] = new string(' ', indent) + key + ": \"\"";
                    if (key.Equals("qrlogin", StringComparison.OrdinalIgnoreCase))
                    { lines[i] = new string(' ', indent) + "qrlogin: " + (qrLogin ? "true" : "false"); hasQr = true; }
                    // 2026-10-24 用户实测：微博扫码登录必须写 mode: login——DDBOT 侧
                    // weibo.mode 未配置且 weibo.sub 为空时回落 guest 模式，扫码登录
                    // （RunQRLogin→weibo_debug.png）根本不跑，码窗永远等不到图（cfg/config.go:200）。
                    if (section == "weibo" && qrLogin && key.Equals("mode", StringComparison.OrdinalIgnoreCase))
                    { lines[i] = new string(' ', indent) + "mode: login"; hasMode = true; }
                }
                if (section == "weibo" && qrLogin && !hasMode) { lines.Insert(end, new string(' ', indent) + "mode: login"); end++; }
                if (!hasQr) lines.Insert(end, new string(' ', indent) + "qrlogin: " + (qrLogin ? "true" : "false"));
                if (disabled && !qrLogin)
                {
                    int count = markerEnd - markerStart - 1 + (hasQr ? 0 : 1);
                    var commented = lines.Skip(markerStart).Take(count).Select(l => "# " + l).ToList();
                    commented.Insert(0, DisabledBegin(section)); commented.Add(DisabledEnd(section));
                    lines.RemoveRange(markerStart, count); lines.InsertRange(markerStart, commented);
                }
                if (!WriteLoginYaml(p, lines)) return false;
                // R6：写成功不等于删干净——必须读回确认，再让 UI 报"已清除"
                if (!VerifyCleared(section, qrLogin))
                {
                    G.Log("清除登录写入后读回校验未通过（凭据仍在或 qrlogin 不符），不报告成功");
                    return false;
                }
                return true;
            }
            catch { G.Log("清除登录失败，请检查配置文件是否可写或被占用"); return false; }
        }
        private static bool WriteLoginYaml(string p, System.Collections.Generic.List<string> lines)
        {
            // R10：写入前同样预检——缩进损坏时把凭据写进去只会落到错误的段，
            // 宁可拒绝并说明原因，也不能"写成功了但语义错了"。
            string why; List<int> badLines;
            BotConfig.YamlState st;
            try { st = PreflightYaml(out why, out badLines); }
            catch (Exception ex)
            {
                G.Log("写入前检查 application.yaml 出错，已取消写入：" + ex.Message);
                return false;
            }
            if (st != BotConfig.YamlState.Valid)
            {
                G.Log("application.yaml 格式未通过预检（" + st + "），已取消写入：" + why);
                return false;
            }
            string temp = p + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                // flaky 根因：上一段代码可能刚用 FileShare.None 打开过该文件，
                // 句柄释放存在延迟，File.Replace 会瞬时抛 IOException。
                // 有限重试 3 次；真被长期占用仍然失败并返回 false（不掩盖真实失败）。
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try { File.Replace(temp, p, p + ".mgrbak"); return true; }
                    catch (IOException) { if (attempt == 2) throw; System.Threading.Thread.Sleep(60); }
                }
                return false;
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
        public static bool TwitterConfigured()
        {
            if (IsSectionDisabled("twitter") || !HasSection("twitter")) return false;
            Dictionary<string, string> t = GetSection("twitter");
            foreach (var kv in t)
            {
                if (HasCredentialValue(kv.Value)) return true;
            }
            return false;
        }
        // ================= R10：YAML 启动前预检（只碰已知键，绝不全局重排） =================
        public enum YamlState { Valid, Repairable, Ambiguous }

        private static readonly string[,] KnownKeys = new string[,] {
            { "bilibili", "SESSDATA" }, { "bilibili", "bili_jct" }, { "weibo", "sub" }
        };

        /// 行模型：保留原始文本与行尾，供字节级定位
        private class YLine
        {
            public int No;
            public string Text;          // 不含行尾
            public string Eol;           // \r\n / \n / ""
            public int Leading;          // 前导空格数
            public bool Tab;             // 是否 Tab 缩进
            public bool IsSection;       // 顶层段头
            public string Owner = "";    // 所属顶层段
        }

        private static string ExpectedSection(string key)
        {
            for (int k = 0; k < KnownKeys.GetLength(0); k++)
                if (key.Equals(KnownKeys[k, 1], StringComparison.OrdinalIgnoreCase)) return KnownKeys[k, 0];
            return null;
        }

        private static bool IsKnownKey(string key) { return ExpectedSection(key) != null; }

        /// 按行拆分并保留行尾（不重编码、不丢末尾换行）
        private static List<YLine> SplitKeepEol(string text)
        {
            List<YLine> res = new List<YLine>();
            int i = 0, no = 1;
            while (i <= text.Length)
            {
                if (i == text.Length) break;
                int j = text.IndexOf('\n', i);
                string body; string eol;
                if (j < 0) { body = text.Substring(i); eol = ""; i = text.Length; }
                else
                {
                    int end = j;
                    if (end > i && text[end - 1] == '\r') { body = text.Substring(i, end - 1 - i); eol = "\r\n"; }
                    else { body = text.Substring(i, end - i); eol = "\n"; }
                    i = j + 1;
                }
                YLine l = new YLine();
                l.No = no++; l.Text = body; l.Eol = eol;
                int sp = 0; while (sp < body.Length && body[sp] == ' ') sp++;
                l.Leading = sp;
                l.Tab = body.Length > sp && body[sp] == '\t';
                res.Add(l);
            }
            return res;
        }

        /// R10：段归属 + 段内缩进一致性判定。
        /// Valid=无需处理；Repairable=可局部补齐；Ambiguous=有歧义，不自动改。
        public static YamlState PreflightYaml(out string detail, out List<int> lines)
        {
            detail = ""; lines = new List<int>();
            string p = YamlPath();
            if (p == null || !File.Exists(p)) { detail = "未找到 application.yaml"; return YamlState.Ambiguous; }
            try
            {
                string text = File.ReadAllText(p, Encoding.UTF8);
                List<YLine> all = SplitKeepEol(text);

                // ① 标记顶层段头并给每行定归属（顶层已知键不当作段头，视为丢缩进的候选）
                string cur = "";
                foreach (YLine l in all)
                {
                    if (l.Text.Length == 0 || l.Text[0] == '#' || l.Leading > 0 || l.Tab) { l.Owner = cur; continue; }
                    int ci = l.Text.IndexOf(':');
                    if (ci <= 0) { l.Owner = cur; continue; }
                    string head = l.Text.Substring(0, ci).Trim();
                    if (!IsKnownKey(head)) { cur = head; l.IsSection = true; }
                    l.Owner = cur;
                }

                // ② 收集每个段内"已知键"的缩进值
                Dictionary<string, List<int>> indents = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
                foreach (YLine l in all)
                {
                    if (l.Text.Length == 0 || l.Text[0] == '#' || l.IsSection) continue;
                    int ci = l.Text.IndexOf(':');
                    if (ci <= 0) continue;
                    string head = l.Text.Substring(0, ci).Trim();
                    string expect = ExpectedSection(head);
                    if (expect == null) continue;
                    if (!indents.ContainsKey(expect)) indents[expect] = new List<int>();
                    indents[expect].Add(l.Leading);
                }

                string amb = "";
                List<int> rep = new List<int>();
                for (int idx = 0; idx < all.Count; idx++)
                {
                    YLine l = all[idx];
                    if (l.Text.Length == 0 || l.Text[0] == '#' || l.IsSection) continue;
                    int ci = l.Text.IndexOf(':');
                    if (ci <= 0) continue;
                    string head = l.Text.Substring(0, ci).Trim();
                    string expect = ExpectedSection(head);
                    if (expect == null) continue;
                    string rest = l.Text.Substring(ci + 1).Trim();
                    // 先剥掉行尾注释：`sub:   # 说明（mode: login 时可选）` 的值是空的，
                    // 注释里的冒号不是 YAML 语义，不能判歧义（真实用户文件第 149 行就是这种）。
                    rest = StripInlineComment(rest).Trim();

                    if (l.Tab) { amb += "第 " + l.No + " 行 " + head + " 使用 Tab 缩进；"; continue; }
                    // 只有": "或结尾冒号才真的把值变成映射（YAML 里 a:b 是合法纯量，不是歧义）
                    bool quoted = (rest.StartsWith("\"") && rest.EndsWith("\"")) || (rest.StartsWith("'") && rest.EndsWith("'"));
                    bool colonMakesMapping = !quoted && (rest.EndsWith(":") || rest.IndexOf(": ") >= 0 || rest.IndexOf(":	") >= 0);
                    if (colonMakesMapping)
                    { amb += "第 " + l.No + " 行 " + head + " 的值会被冒号解析成映射；"; continue; }
                    // R6：断行/多行引号标量——值以引号开头而行内引号数为奇数（行内未闭合）时，
                    // 该标量跨行（YAML 本身合法，但本管理器的逐行读写无法安全处理），
                    // 必须判歧义拒绝写入，否则改写后残行会留在文件里制造真正的坏 YAML。
                    if (rest.StartsWith("\"") || rest.StartsWith("'"))
                    {
                        char q = rest[0]; int qc = 0; const char BS = (char)92;
                        for (int i = 0; i < rest.Length; i++)
                        {
                            char c = rest[i];
                            if (q == '"' && c == BS) { i++; continue; }
                            if (c == q) qc++;
                        }
                        if (qc % 2 == 1)
                        { amb += "第 " + l.No + " 行 " + head + " 的值是跨行引号标量（断行），需人工整理；"; continue; }
                    }
                    // 已知键落在了别的段里：缩进进去会造出语义不同的"合法"YAML
                    if (!string.IsNullOrEmpty(l.Owner) && !l.Owner.Equals(expect, StringComparison.OrdinalIgnoreCase))
                    { amb += "第 " + l.No + " 行 " + head + " 位于 " + l.Owner + " 段，应属于 " + expect + " 段；"; continue; }
                    // 已知键在文件最前、没有任何段可归属
                    if (string.IsNullOrEmpty(l.Owner))
                    { amb += "第 " + l.No + " 行 " + head + " 前没有所属段；"; continue; }
                    // 断行：值为空且下一行缩进更深（像是被拆开的值）
                    if (rest.Length == 0 && idx + 1 < all.Count && all[idx + 1].Leading > l.Leading && all[idx + 1].Text.Trim().Length > 0)
                    { amb += "第 " + l.No + " 行 " + head + " 的值疑似断行；"; continue; }

                    // 同段缩进一致性：整段统一（哪怕都是 1 空格）视为合法，不误报
                    List<int> seg = indents.ContainsKey(expect) ? indents[expect] : null;
                    if (seg == null || seg.Count == 0) continue;
                    int maxIndent = 0; foreach (int v in seg) if (v > maxIndent) maxIndent = v;
                    // 0 缩进的已知键其实落在顶层，不是所属段的子键（review-r4 第 1 项）：
                    // 整段全为 0 时 mixed 为 false 会被误判 Valid，必须单独检出。
                    if (l.Leading == 0) { rep.Add(l.No); continue; }
                    bool mixed = false;
                    foreach (int v in seg) if (v != maxIndent) mixed = true;
                    if (!mixed) continue;              // 全段一致 → 合法
                    if (l.Leading < maxIndent) rep.Add(l.No);
                }

                if (amb.Length > 0) { detail = "存在歧义，未自动修改：" + amb; return YamlState.Ambiguous; }
                if (rep.Count > 0)
                {
                    List<string> ss = rep.ConvertAll(x => x.ToString());
                    detail = "检测到 " + rep.Count + " 处已知键缩进与同段其他键不一致（第 " + string.Join("、", ss.ToArray()) + " 行）";
                    lines = rep;
                    return YamlState.Repairable;
                }
                detail = "YAML 结构正常";
                return YamlState.Valid;
            }
            catch (Exception ex) { detail = "读取失败：" + ex.Message; return YamlState.Ambiguous; }
        }

        /// 字节级局部修复：只在该行行首补足空格，其余字节（含 CRLF/LF 混合、末尾无换行、BOM）原样保留。
        /// 先写临时文件，再 File.Replace 原子替换（带备份），失败时原文件不变。
        public static bool RepairYamlIndent(List<int> lines, out string detail)
        {
            detail = "";
            string p = YamlPath();
            if (p == null || !File.Exists(p)) { detail = "未找到 application.yaml"; return false; }
            if (lines == null || lines.Count == 0) { detail = "没有可修复的行"; return false; }
            string tmp = p + ".mgrnew";
            try
            {
                byte[] raw = File.ReadAllBytes(p);
                byte[] original = (byte[])raw.Clone();   // 失败/复检不过时用来还原
                List<int> starts = new List<int>(); starts.Add(0);
                for (int i = 0; i < raw.Length; i++) if (raw[i] == 0x0A && i + 1 < raw.Length) starts.Add(i + 1);

                // review-r4 第 2 项：目标缩进不能硬编码 2。
                // 每个段用"该段已有已知键的最大正缩进"作目标（4/1 混用补到 4），
                // 整段都是 0 缩进（没有正缩进可参照）时才回落到 2。
                Dictionary<string, int> targets = SectionTargetIndents(raw, starts);

                List<int> work = new List<int>(lines);
                work.Sort(); work.Reverse();   // 从后往前改，偏移不失效
                foreach (int ln in work)
                {
                    int li = ln - 1;
                    if (li < 0 || li >= starts.Count) continue;
                    int st = starts[li];
                    int sp = 0; while (st + sp < raw.Length && raw[st + sp] == 0x20) sp++;
                    string sec = SectionOfLine(raw, starts, li);
                    int target = 2;
                    if (!string.IsNullOrEmpty(sec) && targets.ContainsKey(sec)) target = targets[sec];
                    if (sp >= target) continue;
                    int need = target - sp;
                    byte[] nb = new byte[raw.Length + need];
                    Buffer.BlockCopy(raw, 0, nb, 0, st);
                    for (int k = 0; k < need; k++) nb[st + k] = 0x20;
                    Buffer.BlockCopy(raw, st, nb, st + need, raw.Length - st);
                    raw = nb;
                }
                File.WriteAllBytes(tmp, raw);
                string bak = p + ".mgrbak";
                if (File.Exists(bak)) File.Delete(bak);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try { File.Replace(tmp, p, bak, true); break; }
                    catch (IOException) { if (attempt == 2) throw; System.Threading.Thread.Sleep(60); }
                }
                // 写完必须完整复检：不通过就还原原字节并报失败（避免"修完还是坏的"和反复修复循环）
                string vd; List<int> vl;
                YamlState after = PreflightYaml(out vd, out vl);
                if (after != YamlState.Valid)
                {
                    try { File.WriteAllBytes(p, original); } catch { }
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    detail = "修复后复检未通过，已还原原文件：" + vd;
                    return false;
                }
                detail = "已补齐 " + lines.Count + " 处缩进（原文件备份为 .mgrbak）";
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                detail = "修复失败（原文件未改动）：" + ex.Message;
                return false;
            }
        }

        /// R6：剥离行尾注释。必须逐字符扫：引号内的 # 属于值（Cookie 里常见），
        /// 反斜杠转义在双引号内有效；只有"前面是空白或行首"的 # 才是注释起点。
        internal static string StripInlineComment(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            const char BS = (char)92;
            char quote = (char)0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != (char)0)
                {
                    if (c == BS && quote == '"') { i++; continue; }
                    if (c == quote) quote = (char)0;
                    continue;
                }
                if (c == '"' || c == (char)39) { quote = c; continue; }
                if (c == '#' && (i == 0 || s[i - 1] == ' ' || s[i - 1] == (char)9)) return s.Substring(0, i);
            }
            return s;
        }

        /// 每个段的目标缩进：该段已知键的最大正缩进；没有正缩进时回落到 2。
        private static Dictionary<string, int> SectionTargetIndents(byte[] raw, List<int> starts)
        {
            var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int li = 0; li < starts.Count; li++)
            {
                int st = starts[li];
                int sp = 0; while (st + sp < raw.Length && raw[st + sp] == 0x20) sp++;
                string t = LineText(raw, starts, li);
                if (t.Length == 0 || t[0] == '#' || sp > 0) continue;
                int ci = t.IndexOf(':');
                if (ci <= 0) continue;
                string head = t.Substring(0, ci).Trim();
                if (IsKnownKey(head)) continue;
                if (!res.ContainsKey(head)) res[head] = 0;
            }
            // 第二轮：收集每个段内已知键的正缩进最大值
            for (int li = 0; li < starts.Count; li++)
            {
                int st = starts[li];
                int sp = 0; while (st + sp < raw.Length && raw[st + sp] == 0x20) sp++;
                string t = LineText(raw, starts, li);
                if (t.Length == 0 || t[0] == '#' || sp == 0) continue;
                int ci = t.IndexOf(':');
                if (ci <= 0) continue;
                string head = t.Substring(0, ci).Trim();
                string expect = ExpectedSection(head);
                if (expect == null) continue;
                if (!res.ContainsKey(expect)) continue;
                if (sp > res[expect]) res[expect] = sp;
            }
            foreach (string k in new List<string>(res.Keys)) if (res[k] <= 0) res[k] = 2;
            return res;
        }

        /// 取第 li 行的文本（不含行尾 CR/LF）
        private static string LineText(byte[] raw, List<int> starts, int li)
        {
            int st = starts[li];
            // 首行要跳过 UTF-8 BOM，否则段名会带 ﻿ 前缀，目标缩进查不到、修完仍不一致
            if (li == 0 && raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) st += 3;
            int en = li + 1 < starts.Count ? starts[li + 1] : raw.Length;
            while (en > st && (raw[en - 1] == 0x0A || raw[en - 1] == 0x0D)) en--;
            return Encoding.UTF8.GetString(raw, st, en - st);
        }

        /// 该行所属的顶层段名（与 PreflightYaml 的归属规则一致）
        private static string SectionOfLine(byte[] raw, List<int> starts, int li)
        {
            string cur = "";
            for (int i = 0; i <= li && i < starts.Count; i++)
            {
                int st = starts[i];
                int sp = 0; while (st + sp < raw.Length && raw[st + sp] == 0x20) sp++;
                string t = LineText(raw, starts, i);
                if (t.Length == 0 || t[0] == '#' || sp > 0 || t[0] == '\t') continue;
                int ci = t.IndexOf(':');
                if (ci <= 0) continue;
                string head = t.Substring(0, ci).Trim();
                if (!IsKnownKey(head)) cur = head;
            }
            return cur;
        }
        public static bool WeiboConfigured()
        {
            string sub; var values = GetSection("weibo");
            return values.TryGetValue("sub", out sub) && HasCredentialValue(sub);
        }

        /// <summary>R81：检查 application.yaml 中指定平台（bilibili / weibo）是否开启了 qrlogin: true。</summary>
        public static bool IsPlatformQrLoginEnabled(string section)
        {
            try
            {
                if (IsSectionDisabled(section)) return false;
                var values = GetSection(section);
                string q;
                if (values.TryGetValue("qrlogin", out q) && q != null)
                    return string.Equals(q.Trim().Trim('"'), "true", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return false;
        }

        /// 2026-10-24：平台凭据快照（切换账号关窗判定用）——值拼接；同号重登不变、换号必变。
        /// bilibili=SESSDATA+bili_jct 拼接；weibo=sub。读失败返回 ""（=视同空凭据）。
        public static string CredSnapshot(string section)
        {
            try
            {
                var v = GetSection(section);
                if (section == "bilibili")
                {
                    string s, j;
                    v.TryGetValue("SESSDATA", out s);
                    v.TryGetValue("bili_jct", out j);
                    return (s ?? "") + "|" + (j ?? "");
                }
                string sub;
                v.TryGetValue("sub", out sub);
                return sub ?? "";
            }
            catch { return ""; }
        }
        public static bool ProxyConfigured()
        {
            if (IsSectionDisabled("proxy")) return false;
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
