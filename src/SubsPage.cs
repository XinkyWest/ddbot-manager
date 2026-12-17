// SubsPage.cs — 「机器人订阅」页签：WS 连接配置 + 各平台订阅配置对话框 + 部署教程
// 独立成文件避免 ConfigForm 过长；由 ConfigForm 调用 ShowBotPage()
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DDBOTManager
{
    public static class SubsPage
    {
        // DDBOT 文档给出的默认 WS 地址（正向 ws-server 模式，NapCat 连过来）
        public const string DefaultWsUrl = "ws://127.0.0.1:15630";

        private static TabPage hostTabPage = null;
        private static Action wsRefreshAction = null;
        private static int probeSerial = 0;

        public static void Build(TabPage tp, ConfigForm host)
        {
            hostTabPage = tp;
            tp.AutoScroll = true;
            Color cardInner = Color.FromArgb(40, 43, 49);

            // ---- 顶部卡片：NapCat ↔ DDBOT 连接配置 ----
            Panel wsCard = new Panel
            {
                Location = new Point(16, 12),
                Size = new Size(680, 212),
                BackColor = cardInner,
                Tag = "KeepCard"
            };
            G.StyleRoundedCard(wsCard, 10, cardInner, MainForm.Line);
            tp.Controls.Add(wsCard);

            Label tip0 = new Label
            {
                Location = new Point(16, 12),
                Size = new Size(648, 38),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = cardInner,
                Text = "1. 先填好地址和令牌，点「连接到 DDBOT」就能连通机器人（同机保持默认即可）。\r\n2. 下方各平台可点开关启停，点按钮可扫码登录或查看群里怎么发命令。"
            };
            wsCard.Controls.Add(tip0);
            int y = 56;

            const string DefWsUrl = "ws://127.0.0.1:15630";
            const string DefWsAddr = "127.0.0.1:15630";

            // ① NapCat WS 地址
            Label wsLbl2 = new Label { Location = new Point(16, y + 2), Size = new Size(146, 22), Text = "① NapCat WS 地址", Font = new Font("Microsoft YaHei UI", 9f), ForeColor = MainForm.Fg, BackColor = cardInner };
            wsCard.Controls.Add(wsLbl2);
            TextBox wsBox = new TextBox { Location = new Point(166, y), Size = new Size(256, 24), Font = new Font("Consolas", 9f), Text = G.CfgGet("NapCatWsUrl") };
            if (wsBox.Text.Length == 0) wsBox.Text = DefWsUrl;
            wsCard.Controls.Add(wsBox);

            Panel dot = new Panel { Location = new Point(432, y + 5), Size = new Size(12, 12), Tag = "KeepCard" };
            wsCard.Controls.Add(dot);
            Label dotLbl = new Label { Location = new Point(450, y + 2), Size = new Size(76, 22), Font = new Font("Microsoft YaHei UI", 9f), BackColor = cardInner };
            wsCard.Controls.Add(dotLbl);

            Button relogin = new Button
            {
                Location = new Point(540, y - 2),
                Size = new Size(122, 28),
                Text = "重新登录QQ",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg
            };
            wsCard.Controls.Add(relogin);
            host.ctrls["NapReloginBtn"] = relogin;
            relogin.Click += delegate
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf == null) { MessageBox.Show("管理器尚未就绪，请稍后重试。", "操作未执行"); return; }
                string nd = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(nd) || !Directory.Exists(nd))
                {
                    MessageBox.Show("NapCat 路径未配置或目录不存在。\r\n请先到『设置 - 组件路径』指定 NapCat 目录，再点本按钮。",
                        "无法重新登录");
                    return;
                }
                int qqN = 0;
                try { qqN = Process.GetProcessesByName("QQ").Length; } catch { }
                string msg = "即将执行以下操作：\r\n" +
                    "  1. 备份并清除本机 QQ 免扫码登录信息（当前 " + QqLoginState.Present() + " 个文件）\r\n" +
                    "  2. 重启 NapCat 并弹出新的登录二维码\r\n\r\n" +
                    "注意：\r\n" +
                    "  · 会关闭电脑上正在运行的所有 QQ（当前 " + (qqN > 0 ? qqN + " 个" : "无") + "）\r\n" +
                    "  · 清除后需要用手机重新扫码登录\r\n" +
                    "  · 旧文件会备份在 NapCat\\login-backup-* 目录，随时可找回\r\n\r\n" +
                    "确定继续吗？";
                DialogResult r = MessageBox.Show(msg, "重新登录机器人QQ",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.OK) { G.Log("[手动重新登录QQ] 用户取消"); return; }
                if (mf.RestartQqLogin("manual")) G.Log("[手动重新登录QQ] 已受理，进度见主界面日志");
            };

            // ② DDBOT WS 地址
            y += 30;
            Label addrLbl = new Label { Location = new Point(16, y + 2), Size = new Size(146, 22), Text = "② DDBOT WS 地址", Font = new Font("Microsoft YaHei UI", 9f), ForeColor = MainForm.Fg, BackColor = cardInner };
            wsCard.Controls.Add(addrLbl);
            TextBox addrBox = new TextBox { Location = new Point(166, y), Size = new Size(256, 24), Font = new Font("Consolas", 9f), Text = G.CfgGet("DDBotWsAddr") };
            if (addrBox.Text.Length == 0) addrBox.Text = DefWsAddr;
            wsCard.Controls.Add(addrBox);

            // ③ DDBOT WS 令牌
            y += 30;
            Label tokLbl = new Label { Location = new Point(16, y + 2), Size = new Size(146, 22), Text = "③ DDBOT WS 令牌", Font = new Font("Microsoft YaHei UI", 9f), ForeColor = MainForm.Fg, BackColor = cardInner };
            wsCard.Controls.Add(tokLbl);
            TextBox tokBox = new TextBox { Location = new Point(166, y), Size = new Size(256, 24), Font = new Font("Consolas", 9f), Text = G.CfgGet("DDBotWsToken") };
            wsCard.Controls.Add(tokBox);
            Label tokTip = new Label { Location = new Point(432, y + 3), Size = new Size(140, 20), Font = new Font("Microsoft YaHei UI", 8.5f), ForeColor = MainForm.FgDim, BackColor = cardInner, Text = "留空则不校验" };
            wsCard.Controls.Add(tokTip);

            // ④ NapCat 令牌
            y += 30;
            Label napTokLbl = new Label { Location = new Point(16, y + 2), Size = new Size(146, 22), Text = "④ NapCat 令牌", Font = new Font("Microsoft YaHei UI", 9f), ForeColor = MainForm.Fg, BackColor = cardInner };
            wsCard.Controls.Add(napTokLbl);
            TextBox napTokBox = new TextBox { Location = new Point(166, y), Size = new Size(256, 24), Font = new Font("Consolas", 9f), Text = G.CfgGet("NapCatWsToken") };
            wsCard.Controls.Add(napTokBox);
            Label napTip = new Label { Location = new Point(432, y + 3), Size = new Size(180, 20), Font = new Font("Microsoft YaHei UI", 8.5f), ForeColor = MainForm.FgDim, BackColor = cardInner, Text = "NapCat 连接校验，可留空" };
            wsCard.Controls.Add(napTip);

            Action refresh = delegate
            {
                bool ok = NapCatConfig.IsWsConfigured(wsBox.Text, tokBox.Text.Trim().Length > 0 ? tokBox.Text.Trim() : napTokBox.Text.Trim());
                dot.BackColor = ok ? Color.LimeGreen : Color.Crimson;
                dotLbl.Text = ok ? "已配置" : "未配置";
                dotLbl.ForeColor = ok ? Color.FromArgb(97, 211, 156) : Color.FromArgb(255, 140, 130);
            };
            wsRefreshAction = refresh;

            y += 34;
            Button applyWs = new Button
            {
                Location = new Point(16, y),
                Size = new Size(260, 32),
                Text = "连接到 DDBOT（自动配置 NapCat）",
                Font = new Font("Microsoft YaHei UI", 8.8f),
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg
            };
            wsCard.Controls.Add(applyWs);
            host.ctrls["ApplyWsBtn"] = applyWs;

            Button resetWs = new Button
            {
                Location = new Point(288, y),
                Size = new Size(134, 32),
                Text = "恢复默认配置",
                Font = new Font("Microsoft YaHei UI", 8.8f),
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg
            };
            wsCard.Controls.Add(resetWs);

            wsCard.Height = applyWs.Bottom + 14;

            applyWs.Click += delegate
            {
                string url = wsBox.Text.Trim();
                if (!url.StartsWith("ws://") && !url.StartsWith("wss://"))
                {
                    if (G.SuppressProcessLaunch) { G.Log("连接配置未写入：WS 地址应以 ws:// 开头"); return; }
                    MessageBox.Show("① NapCat WS 地址应以 ws:// 开头，例如 " + DefWsUrl, "地址格式不对");
                    return;
                }
                string addr = addrBox.Text.Trim();
                string tok = tokBox.Text.Trim();
                G.CfgSet("NapCatWsUrl", url);
                G.CfgSet("DDBotWsAddr", addr);
                G.CfgSet("DDBotWsToken", tok);
                G.CfgSet("NapCatWsToken", napTokBox.Text.Trim());
                Util.SaveCfg();
                string msg;
                bool napOk = NapCatConfig.WriteWsClient(url, tok.Length > 0 ? tok : napTokBox.Text.Trim(), out msg);
                bool ddOk = Util.SetDDBotWsServer(url, addr);
                bool ok = napOk && ddOk;
                RefreshAll(false);
                try { refresh(); } catch { }
                if (ok)
                {
                    if (Onboarding.Active)
                    {
                        MainForm mf = G.UiForm as MainForm;
                        bool postBili = Onboarding.IsPostBiliReconnect;
                        if (mf != null)
                        {
                            if (!postBili) mf.RestartNapCatSafe();
                            mf.RestartDDBotSafe();
                        }
                        if (postBili) G.Log("教程：B 站扫码后的再连接完成（NapCat 保持在线，不重启）");
                        Onboarding.NotifyConnect();
                    }
                    else
                    {
                        MainForm mf0 = G.UiForm as MainForm;
                        if (mf0 != null) mf0.DemoteQrPopups();
                        DialogResult dr;
                        try
                        {
                            dr = MessageBox.Show(
                                msg + "\r\n\r\nNapCat 必须重启才会用新地址连接；DDBOT 需重启（或启动）以应用新配置。\r\n\r\n是否马上重启相关组件？",
                                "已配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        }
                        finally { if (mf0 != null) mf0.RestoreQrTopMost(); }
                        if (dr == DialogResult.Yes)
                        {
                            MainForm mf = G.UiForm as MainForm;
                            if (mf != null)
                            {
                                mf.RestartNapCatSafe();
                                mf.RestartDDBotSafe();
                            }
                            else G.Log("主窗不可用，请手动重启 NapCat 使配置生效");
                        }
                    }
                }
                else
                {
                    string side = !napOk && !ddOk ? "NapCat 与 DDBOT 两边都" : (!napOk ? "NapCat" : "DDBOT");
                    MessageBox.Show("写入" + side + "失败：" + msg + "\r\n\r\n请检查对应目录/权限后重试。", "配置失败");
                }
            };

            resetWs.Click += delegate
            {
                DialogResult dr = MessageBox.Show("将把四项输入框恢复为默认值：\r\n\r\n" +
                    "① NapCat WS 地址 = " + DefWsUrl + "\r\n② DDBOT WS 地址 = " + DefWsAddr +
                    "\r\n③ DDBOT WS 令牌 = （空）\r\n④ NapCat 令牌 = （空）\r\n\r\n确定继续？",
                    "恢复默认配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
                wsBox.Text = DefWsUrl;
                addrBox.Text = DefWsAddr;
                tokBox.Text = "";
                napTokBox.Text = "";
                G.CfgSet("NapCatWsUrl", DefWsUrl);
                G.CfgSet("DDBotWsAddr", DefWsAddr);
                G.CfgSet("DDBotWsToken", "");
                G.CfgSet("NapCatWsToken", "");
                Util.SaveCfg();
                try { refresh(); } catch { }
                G.Log("已恢复默认 WS 配置");
            };

            wsBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            addrBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            tokBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            napTokBox.TextChanged += (s, e) => { try { refresh(); } catch { } };

            // ---- 下方区：平台订阅卡片矩阵（2列卡片 + 显式椭圆启停开关 + 真实状态刷新） ----
            int sectTop = wsCard.Bottom + 14;
            Label platHead = new Label
            {
                Location = new Point(16, sectTop),
                Size = new Size(480, 24),
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = MainForm.AccentSoft,
                BackColor = MainForm.Card,
                Text = "直播平台订阅与账号状态"
            };
            tp.Controls.Add(platHead);

            Button refreshBtn = new Button
            {
                Location = new Point(576, sectTop - 2),
                Size = new Size(120, 28),
                Text = "刷新状态",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg
            };
            refreshBtn.Click += delegate { RefreshAll(true); };
            tp.Controls.Add(refreshBtn);

            string[] names = { "B站", "微博", "推特(Twitter)", "YouTube", "虎牙", "斗鱼", "acfun" };
            int gridTop = sectTop + 32;
            int cardW = 334, cardH = 82, gapX = 12, gapY = 10;
            var cardList = new List<Panel>();
            PlatformRepaints.Clear();
            RemoteStatusUpdaters.Clear();

            for (int i = 0; i < names.Length; i++)
            {
                int col = i % 2, row = i / 2;
                int cx = 16 + col * (cardW + gapX);
                int cy = gridTop + row * (cardH + gapY);

                Panel pc = new Panel
                {
                    Location = new Point(cx, cy),
                    Size = new Size(cardW, cardH),
                    BackColor = cardInner,
                    Tag = "KeepCard"
                };
                G.StyleRoundedCard(pc, 8, cardInner, MainForm.Line);
                tp.Controls.Add(pc);
                cardList.Add(pc);

                string key = names[i];
                string dispName = key == "推特(Twitter)" ? "推特 / TwitCasting" : key;

                Panel d = new Panel
                {
                    Name = "PlatformIndicator_" + key,
                    Location = new Point(14, 15),
                    Size = new Size(9, 9),
                    Tag = "KeepCard"
                };
                pc.Controls.Add(d);

                Label nm = new Label
                {
                    Location = new Point(28, 10),
                    Size = new Size(192, 20),
                    Text = dispName,
                    Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                    ForeColor = MainForm.Fg,
                    BackColor = cardInner
                };
                pc.Controls.Add(nm);

                Label dl = new Label
                {
                    Location = new Point(14, 33),
                    Size = new Size(306, 18),
                    Font = new Font("Microsoft YaHei UI", 8.2f),
                    ForeColor = MainForm.FgDim,
                    BackColor = cardInner,
                    AutoEllipsis = true
                };
                pc.Controls.Add(dl);

                string sec = key == "B站" ? "bilibili" : key == "微博" ? "weibo" : key == "推特(Twitter)" ? "twitter" : key == "YouTube" ? "proxy" : null;
                G.DarkToggleSwitch sw = null;
                if (sec != null)
                {
                    sw = new G.DarkToggleSwitch
                    {
                        Name = "PlatformSwitch_" + sec,
                        AccessibleName = dispName + "启用开关",
                        Location = new Point(cardW - 106, 9),
                        Size = new Size(96, 22),
                        OnText = "已启用",
                        OffText = "已停用",
                        BackColor = cardInner
                    };
                    pc.Controls.Add(sw);
                }

                Button b = new Button
                {
                    Location = new Point(14, 52),
                    Size = new Size(cardW - 28, 24),
                    Text = "配置",
                    Font = new Font("Microsoft YaHei UI", 8.5f),
                    BackColor = MainForm.Deep,
                    ForeColor = MainForm.Fg
                };
                pc.Controls.Add(b);

                bool? remoteOnline = null;
                string remoteHint = "";

                Action repaint = delegate
                {
                    bool on;
                    if (key == "B站") on = BotConfig.BiliConfigured();
                    else if (key == "微博") on = BotConfig.WeiboConfigured();
                    else if (key == "推特(Twitter)") on = BotConfig.TwitterConfigured();
                    else if (key == "YouTube") on = BotConfig.ProxyConfigured();
                    else on = true;

                    bool disabled = sec != null && BotConfig.IsSectionDisabled(sec);
                    bool needsConfig = sec != null;

                    if (disabled)
                    {
                        d.BackColor = Color.IndianRed;
                        dl.Text = "状态：已停用（打开右侧开关可恢复）";
                        dl.ForeColor = MainForm.FgDim;
                    }
                    else if (!needsConfig)
                    {
                        d.BackColor = Color.FromArgb(97, 211, 156);
                        dl.Text = "状态：免配置，可直接在群里发订阅命令";
                        dl.ForeColor = Color.FromArgb(97, 211, 156);
                    }
                    else if (!on)
                    {
                        d.BackColor = Color.IndianRed;
                        dl.Text = "状态：未配置（点下方按钮登录或设置）";
                        dl.ForeColor = Color.FromArgb(240, 140, 130);
                    }
                    else if ((key == "B站" || key == "微博") && remoteOnline == false)
                    {
                        d.BackColor = Color.IndianRed;
                        dl.Text = "状态：登录已失效" + (string.IsNullOrEmpty(remoteHint) ? "（点下方重新扫码）" : " - " + remoteHint);
                        dl.ForeColor = Color.FromArgb(240, 180, 90);
                    }
                    else if ((key == "B站" || key == "微博") && remoteOnline == true)
                    {
                        d.BackColor = Color.FromArgb(97, 211, 156);
                        dl.Text = "状态：已登录" + (string.IsNullOrEmpty(remoteHint) ? "" : "（" + remoteHint + "）");
                        dl.ForeColor = Color.FromArgb(97, 211, 156);
                    }
                    else
                    {
                        d.BackColor = Color.FromArgb(97, 211, 156);
                        dl.Text = (key == "B站" || key == "微博")
                            ? "状态：已保存登录信息"
                            : "状态：已配置";
                        dl.ForeColor = Color.FromArgb(97, 211, 156);
                    }

                    if (sw != null) sw.SetCheckedSilent(on && !disabled);
                    b.Text = (key == "B站" || key == "微博") ? "登录 / 账号管理"
                        : (!needsConfig ? "查看订阅命令" : (on ? "修改配置 / 查看用法" : "配置订阅"));
                };

                if (sec != null && sw != null)
                {
                    G.DarkToggleSwitch swRef = sw;
                    swRef.CheckedChanged += delegate
                    {
                        bool wantOn = swRef.Checked;
                        bool hasSec = BotConfig.HasSection(sec);
                        bool isDis = BotConfig.IsSectionDisabled(sec);

                        if (wantOn && !hasSec && !isDis)
                        {
                            // 从未配置过：直接弹出配置向导
                            ShowPlatform(key, repaint);
                            repaint();
                            return;
                        }
                        string verb = wantOn ? "恢复" : "停用";
                        string extraTip = sec == "proxy" ? "\r\n（此开关管理 application.yaml 的 proxy 全局代理段）" : "";
                        if (MessageBox.Show(verb + " " + dispName + " 配置？\r\n\r\n停用会注释保留该段，恢复会还原。重启（或热重载）DDBOT 后生效。" + extraTip,
                            verb + "平台配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        {
                            repaint();
                            return;
                        }
                        if (!BotConfig.SetSectionEnabled(sec, wantOn))
                        {
                            MessageBox.Show("配置写入失败，请检查 application.yaml 是否可写或被占用。", "操作失败");
                            repaint();
                            return;
                        }
                        remoteOnline = null;
                        G.Log("已" + verb + " " + dispName + " 配置，重启或热重载 DDBOT 后生效");
                        repaint();
                    };
                }

                b.Click += delegate { ShowPlatform(key, delegate { remoteOnline = null; repaint(); RefreshAll(true); }); };
                PlatformRepaints[key] = repaint;

                if (key == "B站" || key == "微博")
                {
                    string siteId = key == "B站" ? "bilibili" : "weibo";
                    RemoteStatusUpdaters[siteId] = delegate(bool? online, string hintText)
                    {
                        remoteOnline = online;
                        remoteHint = hintText ?? "";
                        repaint();
                    };
                }
            }

            int lastBottom = gridTop + ((names.Length + 1) / 2) * (cardH + gapY);
            Button guide = new Button
            {
                Location = new Point(16, lastBottom + 6),
                Size = new Size(156, 32),
                Text = "新手部署教程",
                Font = new Font("Microsoft YaHei UI", 9f),
                BackColor = MainForm.Accent,
                ForeColor = Color.White
            };
            tp.Controls.Add(guide);
            guide.Click += delegate { Guide.Show(); };

            tp.AutoScrollMinSize = new Size(0, lastBottom + 52);
            Action layoutSubs = delegate
            {
                try
                {
                    int totalW = Math.Max(660, Math.Min(740, tp.ClientSize.Width - 32));
                    wsCard.Width = totalW;
                    tip0.Width = totalW - 32;
                    relogin.Left = totalW - relogin.Width - 16;
                    refreshBtn.Left = 16 + totalW - refreshBtn.Width;
                    int cwLeft = (totalW - gapX) / 2;
                    int cwRight = totalW - gapX - cwLeft;
                    for (int idx = 0; idx < cardList.Count; idx++)
                    {
                        Panel pc = cardList[idx];
                        int col = idx % 2;
                        int cw = (col == 0) ? cwLeft : cwRight;
                        pc.Left = 16 + (col == 0 ? 0 : (cwLeft + gapX));
                        pc.Width = cw;
                        foreach (Control ch in pc.Controls)
                        {
                            if (ch is G.DarkToggleSwitch) ch.Left = cw - ch.Width - 10;
                            else if (ch is Button) ch.Width = cw - 28;
                            else if (ch is Label && ch.Location.Y >= 30) ch.Width = cw - 28;
                        }
                    }
                }
                catch { }
            };
            tp.SizeChanged += delegate { layoutSubs(); };
            layoutSubs();

            RefreshAll(false);
            try { refresh(); } catch { }
            if (tp.Tag == null) tp.Tag = new Action(refresh);
        }

        private static Dictionary<string, Action> PlatformRepaints = new Dictionary<string, Action>();
        private static Dictionary<string, Action<bool?, string>> RemoteStatusUpdaters = new Dictionary<string, Action<bool?, string>>();

        public static void RefreshAll()
        {
            RefreshAll(false);
        }

        public static void RefreshAll(bool probeRemote)
        {
            if (wsRefreshAction != null)
            {
                try { wsRefreshAction(); } catch { }
            }
            foreach (KeyValuePair<string, Action> kv in PlatformRepaints.ToArray())
                try { if (kv.Value != null) kv.Value(); } catch { }

            if (!probeRemote) return;
            int serial = System.Threading.Interlocked.Increment(ref probeSerial);
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    DdbotAdminApi.ProbeSync();
                    if (!DdbotAdminApi.Available) return;

                    bool biliOk = false, hasBili = false;
                    string biliName = "", biliMsg = "", err;
                    if (BotConfig.BiliConfigured() && !BotConfig.IsSectionDisabled("bilibili"))
                        hasBili = DdbotAdminApi.GetPlatformAccount("bilibili", out biliOk, out biliName, out biliMsg, out err);

                    bool weiboOk = false, hasWeibo = false;
                    string weiboName = "", weiboMsg = "";
                    if (BotConfig.WeiboConfigured() && !BotConfig.IsSectionDisabled("weibo"))
                        hasWeibo = DdbotAdminApi.GetPlatformAccount("weibo", out weiboOk, out weiboName, out weiboMsg, out err);

                    if (hostTabPage != null && !hostTabPage.IsDisposed && hostTabPage.IsHandleCreated)
                    {
                        hostTabPage.BeginInvoke((MethodInvoker)delegate
                        {
                            if (serial != probeSerial || hostTabPage.IsDisposed) return;
                            Action<bool?, string> u;
                            if (hasBili && RemoteStatusUpdaters.TryGetValue("bilibili", out u))
                                u(biliOk, biliOk ? biliName : biliMsg);
                            if (hasWeibo && RemoteStatusUpdaters.TryGetValue("weibo", out u))
                                u(weiboOk, weiboOk ? weiboName : weiboMsg);
                        });
                    }
                }
                catch { }
            });
        }

// ================= 推特系合并对话框（Twitter + TwitCasting） =================
        // 用户要求：TwitCasting 与 Twitter 放在一起（同属推特系订阅），一次对话框配好两项
        private static void ShowTwitterAndTC(Action repaint)
        {
            bool twOn = BotConfig.HasSection("twitter");
            bool tcOn = BotConfig.TwitcastingConfigured();

            Form dlg = new Form();
            dlg.Text = "推特 / TwitCasting 订阅配置";
            dlg.ClientSize = new Size(560, 440);
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.Font = new Font("Microsoft YaHei UI", 9f);

            Label tip = new Label();
            tip.Location = new Point(16, 10); tip.Size = new Size(528, 36);
            tip.Font = new Font("Microsoft YaHei UI", 8.5f);
            tip.Text = "两项可分开启用。\r\n如果 Nitter 镜像打不开，换一个可用地址，或在配置里填 cookie 即可。";
            dlg.Controls.Add(tip);

            // ---- Twitter ----
            GroupBox g1 = new GroupBox();
            g1.Location = new Point(16, 52); g1.Size = new Size(528, 122);
            g1.Text = "1. Twitter（通过 Nitter 镜像抓取）";
            dlg.Controls.Add(g1);
            Label t1s = new Label();
            t1s.Location = new Point(14, 24); t1s.Size = new Size(200, 20);
            t1s.Text = twOn ? "当前状态：已启用" : "当前状态：未启用";
            t1s.ForeColor = twOn ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            g1.Controls.Add(t1s);
            Label t1h = new Label();
            t1h.Location = new Point(14, 52); t1h.Size = new Size(106, 20);
            t1h.Text = "镜像地址：";
            g1.Controls.Add(t1h);
            TextBox t1u = new TextBox();
            t1u.Location = new Point(122, 50); t1u.Size = new Size(292, 22);
            t1u.Font = new Font("Consolas", 9);
            Dictionary<string, string> tsec = BotConfig.GetSection("twitter");
            string v; tsec.TryGetValue("baseurl", out v);
            t1u.Text = string.IsNullOrEmpty(v) ? "https://nitter.net/" : v.Trim().Trim('"');
            g1.Controls.Add(t1u);
            Button t1b = new Button();
            t1b.Location = new Point(422, 49); t1b.Size = new Size(92, 24);
            t1b.Text = twOn ? "停用" : "启用"; t1b.Font = new Font("Microsoft YaHei UI", 8.5f);
            g1.Controls.Add(t1b);
            Label t1n = new Label();
            t1n.Location = new Point(14, 82); t1n.Size = new Size(500, 34);
            t1n.Font = new Font("Microsoft YaHei UI", 8.2f);
            t1n.Text = "群内命令：/twitter 用户名或链接  |  /twitter all on|off  |  /twitter list\r\n镜像失效时，可在 application.yaml 的 twitter 段补充 useragent 和 cfclearance。";
            g1.Controls.Add(t1n);

            // ---- TwitCasting ----
            GroupBox g2 = new GroupBox();
            g2.Location = new Point(16, 184); g2.Size = new Size(528, 174);
            g2.Text = "2. TwitCasting（需先到官网创建应用获取密钥）";
            dlg.Controls.Add(g2);
            Label t2s = new Label();
            t2s.Location = new Point(14, 24); t2s.Size = new Size(240, 20);
            t2s.Text = tcOn ? "当前状态：已配置密钥" : "当前状态：未配置";
            t2s.ForeColor = tcOn ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            g2.Controls.Add(t2s);
            Label t2h = new Label();
            t2h.Location = new Point(14, 52); t2h.Size = new Size(106, 20);
            t2h.Text = "Client ID：";
            g2.Controls.Add(t2h);
            TextBox t2a = new TextBox();
            t2a.Location = new Point(122, 50); t2a.Size = new Size(392, 22);
            t2a.Font = new Font("Consolas", 9);
            Dictionary<string, string> csec = BotConfig.GetSection("twitcasting");
            csec.TryGetValue("clientId", out v); t2a.Text = (v ?? "").Trim().Trim('"');
            g2.Controls.Add(t2a);
            Label t2h2 = new Label();
            t2h2.Location = new Point(14, 82); t2h2.Size = new Size(106, 20);
            t2h2.Text = "Client Secret：";
            g2.Controls.Add(t2h2);
            TextBox t2b2 = new TextBox();
            t2b2.Location = new Point(122, 80); t2b2.Size = new Size(392, 22);
            t2b2.Font = new Font("Consolas", 9);
            csec.TryGetValue("clientSecret", out v); t2b2.Text = (v ?? "").Trim().Trim('"');
            g2.Controls.Add(t2b2);
            Button t2open = new Button();
            t2open.Location = new Point(14, 112); t2open.Size = new Size(116, 26);
            t2open.Text = "打开官网创建"; t2open.Font = new Font("Microsoft YaHei UI", 8.5f);
            g2.Controls.Add(t2open);
            Label t2n = new Label();
            t2n.Location = new Point(138, 116); t2n.Size = new Size(276, 20);
            t2n.Font = new Font("Microsoft YaHei UI", 8.2f);
            t2n.Text = "点左侧创建应用后，把密钥填到上面两格";
            g2.Controls.Add(t2n);
            Button t2b = new Button();
            t2b.Location = new Point(422, 112); t2b.Size = new Size(92, 26);
            t2b.Text = tcOn ? "停用" : "保存并启用"; t2b.Font = new Font("Microsoft YaHei UI", 8.5f);
            g2.Controls.Add(t2b);

            Label tcCmds = new Label();
            tcCmds.Location = new Point(14, 146); tcCmds.Size = new Size(500, 20);
            tcCmds.Font = new Font("Microsoft YaHei UI", 8.2f);
            tcCmds.Text = "群内命令：/tc 用户ID或直播间链接  |  /tc all on|off  |  /tc list";
            g2.Controls.Add(tcCmds);

            t1b.Click += delegate
            {
                if (BotConfig.HasSection("twitter"))
                {
                    BotConfig.RemoveSection("twitter");
                    G.Log("已停用 Twitter 订阅（移除 twitter 段），重启 DDBOT 生效");
                }
                else
                {
                    BotConfig.EnsureSection("twitter", new string[] { "baseurl: \"" + t1u.Text.Trim() + "\"", "interval: 300s", "useragent: \"\"", "cfclearance: \"\"" });
                    G.Log("已启用 Twitter 订阅（写入 twitter 段），重启 DDBOT 生效");
                    // Twitter 依赖 FFmpeg：非 CGO 版且本机无 ffmpeg 时，提示改用 CGO 重装（用户定版）
                    Versions.CheckFfmpegForTwitter();
                }
                repaint();
                t1b.Text = BotConfig.HasSection("twitter") ? "停用" : "启用";
                t1s.Text = BotConfig.HasSection("twitter") ? "当前状态：已启用" : "当前状态：未启用";
                t1s.ForeColor = BotConfig.HasSection("twitter") ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            };
            t2open.Click += delegate { try { Process.Start("https://twitcasting.tv/developer.php"); } catch { } };
            t2b.Click += delegate
            {
                if (BotConfig.TwitcastingConfigured())
                {
                    BotConfig.RemoveSection("twitcasting");
                    G.Log("已停用 TwitCasting 订阅（移除 twitcasting 段），重启 DDBOT 生效");
                    repaint(); dlg.Close();
                    return;
                }
                if (t2a.Text.Trim().Length == 0 || t2b2.Text.Trim().Length == 0)
                { MessageBox.Show("clientId 与 clientSecret 都要填写（点『打开注册页』注册应用获取）。", "还缺参数"); return; }
                BotConfig.EnsureSection("twitcasting", new string[] {
                    "clientId: " + t2a.Text.Trim(), "clientSecret: " + t2b2.Text.Trim(),
                    "broadcaster:", "  title: false", "  created: true", "  image: false",
                    "nameStrategy: \"name\"" });
                G.Log("已写入 twitcasting 配置，重启 DDBOT 生效");
                repaint(); dlg.Close();
            };

            Button ok = new Button();
            ok.Location = new Point(16, 372); ok.Size = new Size(140, 32); ok.Text = "完成";
            ok.BackColor = MainForm.Accent; ok.ForeColor = Color.White;
            ok.Click += delegate { dlg.Close(); };
            dlg.Controls.Add(ok);
            Button cancel = new Button();
            cancel.Location = new Point(166, 372); cancel.Size = new Size(88, 32); cancel.Text = "关闭";
            cancel.Click += delegate { dlg.Close(); };
            dlg.Controls.Add(cancel);
            dlg.AcceptButton = ok; dlg.CancelButton = cancel;
            G.StyleDarkDialog(dlg);
            dlg.ShowDialog();
        }

        // ================= 各平台配置对话框 =================
        private static void ShowPlatform(string name, Action repaint)
        {
            if (name == "虎牙") { ShowCmd("虎牙订阅", new string[] { "/huya 房间号或房间链接", "/huya all on|off", "/huya list" }, "虎牙无需额外配置，订阅后 DDBOT 会在该直播间开播时推送。"); return; }
            if (name == "斗鱼") { ShowCmd("斗鱼订阅", new string[] { "/douyu 房间号或房间链接", "/douyu all on|off", "/douyu list" }, "斗鱼无需额外配置。"); return; }
            if (name == "acfun") { ShowCmd("acfun 订阅", new string[] { "/acfun 直播号", "/acfun all on|off", "/acfun list" }, "acfun 无需额外配置。"); return; }

            if (name == "YouTube")
            {
                if (!BotConfig.ProxyConfigured())
                {
                    MessageBox.Show(
                        "订阅 YouTube 需要电脑能访问外网。\r\n\r\n" +
                        "如果无法直连，请先在 DDBOT 的 application.yaml 里填好 proxy 代理（例如 127.0.0.1:7890），\r\n" +
                        "配好后就可以在群里发下面的命令订阅了。",
                        "YouTube 需要代理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                ShowCmd("YouTube 订阅", new string[] { "/youtube 频道ID 或频道链接", "/youtube all on|off", "/youtube list" },
                    BotConfig.ProxyConfigured() ? "检测到已配置代理（proxy 段）。" : "未配置代理：无法直连 YouTube 时订阅不会推送。");
                return;
            }

            if (name == "推特(Twitter)") { ShowTwitterAndTC(repaint); return; }
            if (name == "B站") { ShowBili(repaint); return; }
            if (name == "微博") { ShowWeibo(repaint); return; }
        }

        // 设置页的登录管理与扫码窗口分离：清除登录只在设置配置页出现。
        private static void ShowBili(Action repaint) { ShowLoginSettings("bilibili", "B站", repaint); }
        private static void ShowWeibo(Action repaint) { ShowLoginSettings("weibo", "微博", repaint); }

        private static void ShowLoginSettings(string section, string name, Action repaint)
        {
            using (Form form = CreateLoginSettings(section, name, repaint)) form.ShowDialog(G.UiForm);
        }
        internal static Form CreateLoginSettings(string section, string name, Action repaint)
        {
                Form form = new Form();
                form.Text = name + "账号管理"; form.ClientSize = new Size(480, 200);
                form.Font = new Font("Microsoft YaHei UI", 9f);
                form.BackColor = MainForm.Card; form.ForeColor = MainForm.Fg;
                form.StartPosition = FormStartPosition.CenterParent; form.MaximizeBox = false;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                bool useAdminNoRestart = CanUseAdminQrLogin();
                Label info = new Label { Location = new Point(16, 14), Size = new Size(448, 92),
                    Text = useAdminNoRestart
                        ? "扫码登录：通过 DDBOT 管理接口直接获取二维码，无需重启 DDBOT。\r\n清除登录：只清空本地账号，不会删除已有订阅。\r\n想临时停用请关掉卡片开关，退订请在群里发命令。"
                        : "扫码登录：弹出新二维码或换号，会重启 DDBOT。\r\n清除登录：只清空本地账号，不会删除已有订阅。\r\n想临时停用请关掉卡片开关，退订请在群里发命令。" };
                Button login = new Button { Name = "StartPlatformLogin", Text = "扫码登录", Location = new Point(16, 126), Size = new Size(136, 32) };
                Button clear = new Button { Name = "ClearPlatformLogin", Text = "清除登录", Location = new Point(172, 126), Size = new Size(136, 32) };
                Button usage = new Button { Text = "查看订阅用法", Location = new Point(328, 126), Size = new Size(136, 32) };
                Label state = new Label { Name = "LoginState", Location = new Point(16, 172), Size = new Size(448, 24) };
                Action update = delegate
                {
                    if (repaint != null) repaint();
                    if (form.IsDisposed) return;
                    login.Enabled = clear.Enabled = true;
                    state.Text = BotConfig.IsSectionDisabled(section) ? "当前：配置已停用" :
                        (section == "bilibili" ? BotConfig.BiliConfigured() : BotConfig.WeiboConfigured()) ? "当前：已保存登录凭据" : "当前：未保存登录凭据";
                };
                form.Controls.AddRange(new Control[] { info, login, clear, usage, state });
                update();
                foreach (Button button in new[] { login, clear, usage })
                {
                    button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                    button.BackColor = MainForm.Deep; button.ForeColor = MainForm.Fg;
                }
                login.BackColor = MainForm.Accent;
                G.StyleDarkDialog(form);
                login.Click += delegate
                {
                    if (section == "weibo") DdbotLog.DismissedWeiboQrid = null;
                    else if (section == "bilibili") DdbotLog.DismissedBiliQrHash = null;

                    if (CanUseAdminQrLogin())
                    {
                        string qr0 = LoginQrPath(section);
                        QrPopup pop0 = CreatePlatformQr(section, qr0, delegate { update(); RefreshAll(true); });
                        if (!pop0.Visible) pop0.Show();
                        pop0.BringToFront();
                        pop0.Activate();
                        StartAdminPlatformQrLogin(section, pop0, delegate { update(); RefreshAll(true); });
                        state.Text = "已通过管理接口请求二维码（无需重启 DDBOT）";
                        return;
                    }
                    if (!ConfirmLoginAction("将清除 " + name + " 的旧登录凭据并重启 DDBOT 获取二维码，继续？")) return;
                    if (!ApplyPlatformLogin(section, true, update)) return;
                    login.Enabled = clear.Enabled = false; state.Text = "正在重新获取二维码…";
                    string qr = LoginQrPath(section);
                    QrPopup pop = CreatePlatformQr(section, qr, repaint);
                    // R7：基线不在这里重置——ApplyPlatformLogin 只是把清除任务入队（异步），
                    // 此时凭据还没清；此刻重置在旧凭据非空时会得到 null 基线，后续本轮成功永远不关窗。
                    // 基线统一在 ApplyPlatformLogin 的 completed(ok=true) 里按会话代次重置。
                    pop.Show();
                };
                clear.Click += delegate
                {
                    if (!ConfirmLoginAction("清除 " + name + " 本地登录并重启 DDBOT？其他设置及已有订阅会保留。")) return;
                    if (ApplyPlatformLogin(section, false, update))
                    { login.Enabled = clear.Enabled = false; state.Text = "正在清除本地登录…"; }
                };
                usage.Click += delegate
                {
                    if (section == "bilibili") ShowCmd("B站订阅", new[] { "/bili b站主页链接或UID", "/bili all on|off", "/bili list", "/bili unfollow", "/bili watch" }, "使用 all off 关闭对应范围内的推送；配置灯仅表示本地账号配置。");
                    else ShowCmd("微博订阅", new[] { "/weibo 用户主页链接", "/weibo all on|off", "/weibo list" }, "扫码登录后使用；配置灯不代表订阅推送开关。");
                };
                return form;
        }

        internal static string LoginQrPath(string section)
        {
            return Path.Combine(G.CfgGet("DDBotDir") ?? "", section == "weibo" ? "weibo_debug.png" : "qrcode.png");
        }
        internal static bool CanUseAdminQrLogin()
        {
            // 测试注入了旧版重启确认钩子时走旧路径，避免影响 R7/R8 既有回归用例；生产中 Admin API 可用即走无重启取码
            if (LoginConfirmHook != null) return false;
            return DdbotAdminApi.Available;
        }

        /// <summary>R81：通过新版 DDBOT Admin API（POST /api/v1/login/qrcode）无重启获取并轮询 B站/微博二维码。</summary>
        internal static bool StartAdminPlatformQrLogin(string section, QrPopup pop, Action onDone)
        {
            if (pop == null || pop.IsDisposed) return false;
            string name = section == "weibo" ? "微博" : "B站";
            int gen = pop.BeginAdminSession("正在向 DDBOT 获取" + name + "二维码（无需重启）…");
            G.Log("正在通过 DDBOT 管理接口无重启获取" + name + "登录二维码...");
            System.Threading.Tasks.Task.Run(delegate
            {
                byte[] pngBytes;
                string sessId, err;
                bool ok = DdbotAdminApi.RequestLoginQrCode(section, out pngBytes, out sessId, out err);
                if (pop.IsDisposed) return;
                if (ok && pngBytes != null && pngBytes.Length > 0)
                {
                    G.Log("已无重启获取" + name + "登录二维码（session=" + (sessId.Length > 8 ? sessId.Substring(0, 8) : sessId) + "）");
                    pop.ApplyAdminQrSession(gen, sessId, pngBytes, "请用手机 " + name + " App 扫码登录（无需重启 DDBOT）");
                }
                else
                {
                    string reason = string.IsNullOrEmpty(err) ? "获取失败" : err;
                    G.Log("无重启获取" + name + "二维码失败：" + reason);
                    pop.SetStatusText("获取二维码失败：" + reason + "（可点击「重新获取二维码」重试）", true);
                }
            });
            return true;
        }

        internal static QrPopup CreatePlatformQr(string section, string qr, Action repaint)
        {
            QrPopup existing;
            if (loginWindows.TryGetValue(section, out existing) && !existing.IsDisposed) return existing;
            string name = section == "weibo" ? "微博" : "B站";
            QrPopup pop = new QrPopup("DDBOT - " + name + "扫码登录", qr, "请用手机 " + name + " App 扫码（建议使用小号）", false);
            pop.Platform = section;   // 2026-10-24：平台文案（过期提示不再误写"机器人QQ"）
            loginWindows[section] = pop;
            pop.ResetPlatformBaseline(section);   // R6：创建时记录本轮基线（凭据为空才参与自动关窗）
            pop.ConfigureRefresh(delegate
            {
                if (section == "weibo") DdbotLog.DismissedWeiboQrid = null;
                else if (section == "bilibili") DdbotLog.DismissedBiliQrHash = null;
                if (CanUseAdminQrLogin())
                    return StartAdminPlatformQrLogin(section, pop, repaint);
                if (!ConfirmLoginAction("重新获取将清除旧登录并重启 DDBOT，继续？")) return false;
                return ApplyPlatformLogin(section, true, repaint);
            });
            pop.FormClosed += delegate
            {
                if (pop.UserDismissed && !pop.Scanned)
                {
                    // R81：用户故意点 X 关闭，标记当前码已关闭且消耗手动请求标记，绝不再次弹出同一张码
                    if (section == "weibo")
                    {
                        DdbotLog.UserRequestedQrAt = null;
                        if (!string.IsNullOrEmpty(DdbotLog.LastWeiboQrid))
                        {
                            DdbotLog.DismissedWeiboQrid = DdbotLog.LastWeiboQrid;
                            G.CfgSet("WeiboQrShownQrid", DdbotLog.LastWeiboQrid);
                            Util.SaveCfg();
                        }
                        G.Log("用户已主动关闭微博二维码弹窗，本次不再重复弹出");
                    }
                    else if (section == "bilibili")
                    {
                        string h = QrPopup.ComputeFileHash(qr);
                        if (!string.IsNullOrEmpty(h)) DdbotLog.DismissedBiliQrHash = h;
                        G.Log("用户已主动关闭B站二维码弹窗，本次不再重复弹出");
                    }
                }
                if (repaint != null) repaint();
            };
            return pop;
        }
        private static readonly Dictionary<string, QrPopup> loginWindows = new Dictionary<string, QrPopup>();

        /// 2026-10-24 死锁修复配套：线程模态期间把所有平台登录窗降置顶/还原（窗保持打开）。
        internal static void DemoteAllLoginWindows(bool topMost)
        {
            try
            {
                foreach (var kv in loginWindows)
                    if (kv.Value != null && !kv.Value.IsDisposed) kv.Value.TopMost = false;
            }
            catch { }
        }
        /// R7：登录/清除动作的用户确认钩子（生产=null=真实模态框；测试注入避免无泵挂死，
        /// 并能注入"拒绝"路径）。仅替换询问本身，不改变后续生产流程。
        internal static Func<string, bool> LoginConfirmHook = null;
        private static bool ConfirmLoginAction(string text)
        {
            if (LoginConfirmHook != null) return LoginConfirmHook(text);
            return MessageBox.Show(text, "扫码登录", MessageBoxButtons.YesNo) == DialogResult.Yes;
        }
        /// R7：每个平台的登录会话代次——ApplyPlatformLogin 每次入队自增；completed 回调只在
        /// 代次仍是自己时才重置窗口基线，防止迟到的旧回调覆盖新一轮会话状态。
        private static readonly Dictionary<string, int> loginGen = new Dictionary<string, int>();
        /// R6：按平台取当前存活的平台码窗（NapCat 码窗不走此表，天然平台隔离）
        internal static QrPopup GetLoginWindow(string section)
        {
            QrPopup p;
            return loginWindows.TryGetValue(section ?? "", out p) && !p.IsDisposed ? p : null;
        }
        internal static bool LoginWindowVisible(string section)
        {
            QrPopup p = GetLoginWindow(section);
            return p != null && p.Visible;
        }
        /// R7：internal 供生产路径回归直接驱动（走真实确认/决策/停启钩子，不做 ClearLogin 级 mock）。
        internal static bool ApplyPlatformLogin(string section, bool qrLogin, Action repaint)
        {
            MainForm main = G.UiForm as MainForm;
            if (main == null || G.InstallInProgress || G.MigrationInProgress)
            { MessageBox.Show("管理器尚未就绪或正在安装/迁移，请稍后重试。", "操作未执行"); return false; }
            // R61：手动「重新获取」意图——5 分钟窗内绕过微博码新鲜度/幂等门（DdbotLog.WeiboQrShouldShow）
            if (section == "weibo") DdbotLog.UserRequestedQrAt = DateTime.Now;
            // 换码起点先清掉旧图（QQ/B站/微博统一）：重新获取/扫码登录一旦发起，
            // 旧二维码立即标记为失效，防止用户在这段空窗期扫到过期码（文件删除仍在后台流程内）
            QrPopup openPop = GetLoginWindow(section);
            if (openPop != null && !openPop.IsDisposed)
                openPop.ClearQrImage("旧二维码已失效，正在获取新码…");
            // R7：本轮会话代次——入队即自增；completed 只认最新代次。
            int prevGen; loginGen.TryGetValue(section, out prevGen);
            int gen = prevGen + 1;
            loginGen[section] = gen;
            return main.RestartDDBotForLogin(delegate
            {
                if (!BotConfig.ClearLogin(section, qrLogin)) return false;
                try { string qr = LoginQrPath(section); if (File.Exists(qr)) File.Delete(qr); }
                catch { G.Log("旧二维码无法清理，请以新生成的二维码为准"); return false; }
                // R8：会话武装点=清除成功+旧码已删+组件尚未启动（先于任何 StartDDBot/Hook）。
                // 直接置基线、不重读凭据——此刻凭据必为空；快速登录（启动回调里就写入新凭据）
                // 不会像"完成回调重读"那样把已武装的有效会话抹掉。
                int armGen; loginGen.TryGetValue(section, out armGen);
                if (armGen == gen)
                {
                    QrPopup w = GetLoginWindow(section);
                    if (w != null && !w.IsDisposed) w.PlatformOpenedEmptyAt = DateTime.Now;
                }
                return true;
            }, delegate(bool ok)
            {
                if (repaint != null) repaint();
                if (!ok) { LoginWriteFailed(); return; }
                G.Log(qrLogin ? "已请求生成新的平台二维码" : "已清除平台本地登录，自动扫码已关闭");
                // R8：完成回调不再触碰基线——启动回调可能已完成快速登录（凭据非空），
                // 任何"重读凭据再定基线"都会抹掉有效会话（Codex R8 实测 FAIL 根因）。
            }, qrLogin,
            delegate
            {
                // R7：只读决策——先于停组件执行；拒绝/歧义返回 false 时零副作用
                //（不停启组件、不写凭据、不删二维码）。写入阶段 ClearLogin 内部会再次快路径复检。
                string stage, detail;
                return BotConfig.EnsureYamlReadyForWrite(BotConfig.RepairConfirm, out stage, out detail);
            });
        }
        /// R7：失败提示钩子（生产=null=真实模态框；测试注入记录器避免无泵挂死）。
        internal static Action<string> LoginFailHook = null;
        private static bool LoginWriteFailed()
        {
            if (LoginFailHook != null) { LoginFailHook("操作未全部完成"); return false; }
            MessageBox.Show("操作未全部完成，配置可能已更新。请查看管理器日志，检查 application.yaml 是否可写及 DDBOT 是否启动成功。", "操作失败"); return false;
        }
        internal static void ShowCmd(string title, string[] cmds, string note)
        {
            ShowCmd(title, cmds, note, null);
        }

        /// decorate：可选，调用方在窗体显示前追加自己的控件（R12 最终指令窗放自动拉起开关）
        internal static void ShowCmd(string title, string[] cmds, string note, Action<Form> decorate)
        {
            Form d = new Form();
            d.Text = title + " - 命令用法";
            d.ClientSize = new Size(520, 316);
            d.StartPosition = FormStartPosition.CenterParent;
            d.Font = new Font("Microsoft YaHei UI", 9f);
            Label n = new Label();
            n.Location = new Point(16, 12); n.Size = new Size(488, 46);
            n.Text = (note ?? "") + "\r\n发送方式：私聊机器人，或在群里 @机器人 后发送。";
            n.Font = new Font("Microsoft YaHei UI", 8.5f);
            d.Controls.Add(n);
            ListBox lb = new ListBox();
            lb.Location = new Point(16, 64); lb.Size = new Size(488, 150);
            lb.Font = new Font("Consolas", 10);
            lb.Items.AddRange(cmds);
            d.Controls.Add(lb);
            Button copy = new Button();
            copy.Location = new Point(16, 228); copy.Size = new Size(136, 30);
            copy.Text = "复制命令";
            copy.BackColor = MainForm.Accent; copy.ForeColor = Color.White;
            copy.Click += delegate
            {
                try { Clipboard.SetText(string.Join("\r\n", cmds)); MessageBox.Show("已复制到剪贴板。", "完成"); } catch { }
            };
            d.Controls.Add(copy);
            Button ok = new Button();
            ok.Location = new Point(162, 228); ok.Size = new Size(92, 30); ok.Text = "关闭";
            ok.Click += delegate { d.Close(); };
            d.Controls.Add(ok);
            if (decorate != null)
            {
                try { decorate(d); } catch (Exception ex) { G.Log("追加控件失败（已跳过）：" + Util.L10N(ex.Message)); }
            }
            G.StyleDarkDialog(d);
            d.ShowDialog();
        }
    }

    // ================= 新手部署教程 =================
    public static class Guide
    {
        public static void Show()
        {
            Form d = new Form();
            d.Text = "DDBOT 新手部署教程";
            d.ClientSize = new Size(640, 560);
            d.StartPosition = FormStartPosition.CenterParent;
            d.Font = new Font("Microsoft YaHei UI", 9f);
            ListBox lb = new ListBox();
            lb.Location = new Point(16, 14); lb.Size = new Size(608, 470);
            lb.Font = new Font("Microsoft YaHei UI", 9.2f);
            string[] steps = {
                "【第 1 步】安装 NapCat 和 QQ（建议用 QQ 小号）",
                "   1. 打开左侧「版本更新」，点「检查更新」拉取版本列表",
                "   2. 选好 QQ 和 NapCat 版本，依次点「安装 QQ」「安装 NapCat 更新」",
                "   3. 启动 NapCat，手机 QQ 扫码登录机器人小号",
                "",
                "【第 2 步】安装 DDBOT 机器人主体",
                "   1. 在「版本更新」页的「DDBOT 版本」里选一个版本（建议选稳定版）",
                "   2. 点「安装 DDBOT 更新」，确认后等待自动装好",
                "",
                "【第 3 步】把 NapCat 和 DDBOT 连起来",
                "   1. 打开左侧「机器人订阅」，地址保持默认 ws://127.0.0.1:15630",
                "   2. 点「连接到 DDBOT（自动配置 NapCat）」，右边圆点变绿就配好了",
                "   3. 按弹窗提示重启 NapCat 和 DDBOT 生效",
                "",
                "【第 4 步】设置机器人管理员",
                "   用你的大号 QQ 私聊机器人，发送：/whosyourdaddy",
                "   发完后你的 QQ 就是管理员（首次生效）。",
                "   如果不想被陌生人加群，可再发：/mode 私人",
                "",
                "【第 5 步】开始订阅直播 / 动态",
                "   1. 在「机器人订阅」里点 B站 卡片的「登录 / 账号管理」→ 扫码登录",
                "   2. 在群里发：/bili 主页链接或UID  就能订阅开播提醒",
                "   3. 虎牙 / 斗鱼 / AcFun 不用登录，直接发 /huya 房间号 即可",
                "",
                "【常用命令】",
                "   /whosyourdaddy       设自己为管理员（仅首次有效）",
                "   /mode 公开|私人|审核  切换运行模式",
                "   /bili 链接或UID       订阅 B站（/bili list 查看，/bili all off 关推送）",
                "   /huya 房间号          /douyu 房间号   /acfun 直播号",
                "",
                "【常见问题】",
                "   · 机器人不回复：回主页看 DDBOT 和 NapCat 是否都在运行",
                "   · 没收到推送：确认没开 /mode 私人，发 /bili list 看是否已订阅",
                "   · 详细报错：回主页看「运行日志」"
            };
            lb.Items.AddRange(steps);
            d.Controls.Add(lb);
            Button prev = new Button(); prev.Location = new Point(16, 500); prev.Size = new Size(100, 32); prev.Text = "复制全文";
            prev.Click += delegate { try { Clipboard.SetText(string.Join("\r\n", steps)); } catch { } };
            d.Controls.Add(prev);
            Button close = new Button(); close.Location = new Point(126, 500); close.Size = new Size(88, 32); close.Text = "关闭";
            close.Click += delegate { d.Close(); };
            d.Controls.Add(close);
            Button toSub = new Button(); toSub.Location = new Point(224, 500); toSub.Size = new Size(156, 32);
            toSub.Text = "去「机器人订阅」页";
            toSub.BackColor = MainForm.Accent; toSub.ForeColor = Color.White;
            toSub.Click += delegate { d.Close(); ConfigForm.SelectSubPage(); };
            d.Controls.Add(toSub);
            G.StyleDarkDialog(d);
            d.ShowDialog();
        }
    }
}
