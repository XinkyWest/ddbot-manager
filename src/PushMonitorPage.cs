// PushMonitorPage.cs - 推送监控面板（健康与 Cookie 看板 / 推送流水 / 可视化订阅 / 热重载 / 日志清理）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DDBOTManager
{
    public class PushMonitorPage : Panel
    {
        private readonly MainForm owner;
        private readonly Label apiBadge;
        private readonly Label healthSummary;
        private readonly Label diskSummary;
        private readonly Button tabPushBtn;
        private readonly Button tabSubBtn;
        private readonly Panel pushSubPanel;
        private readonly Panel subManagePanel;

        private readonly ComboBox pushSiteBox;
        private readonly CheckBox pushFailOnly;
        private readonly ListView pushList;

        private readonly ComboBox subFilterSite;
        private readonly TextBox subSearchBox;
        private readonly ListView subList;
        private readonly ComboBox addSiteBox;
        private readonly TextBox addGroupBox;
        private readonly TextBox addIdBox;
        private readonly ComboBox addTypeBox;

        private List<PushItem> cachedPushes = new List<PushItem>();
        private List<SubItem> cachedSubs = new List<SubItem>();
        private volatile bool refreshing = false;
        private readonly CheckBox autoRenewChk;
        private readonly Button btnRenewNow;
        private bool suppressAutoRenewEvent = false;

        private static readonly string[] AllPlatforms = new[]
        {
            "bilibili", "weibo", "douyin", "huya", "douyu", "acfun",
            "youtube", "twitch", "twitter", "xhs", "xhh", "twitcasting"
        };

        public PushMonitorPage(MainForm host)
        {
            owner = host;
            Dock = DockStyle.Fill;
            BackColor = MainForm.Back;
            Padding = new Padding(16, 12, 16, 14);

            // ---- 顶部操作栏 ----
            Panel topBar = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = MainForm.Card };
            Controls.Add(topBar);

            apiBadge = new Label
            {
                Location = new Point(12, 12),
                Size = new Size(300, 20),
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = MainForm.AccentSoft,
                BackColor = MainForm.Card,
                Text = "Admin API：未检测"
            };
            topBar.Controls.Add(apiBadge);

            Button btnRefresh = MakeBtn("刷新", 0, 8, 68);
            btnRefresh.Click += delegate { RefreshAsync(); };
            topBar.Controls.Add(btnRefresh);

            Button btnReload = MakeBtn("热重载配置", 0, 8, 98);
            btnReload.Click += delegate { OnReloadClick(); };
            topBar.Controls.Add(btnReload);

            Button btnWebUi = MakeBtn("打开 WebUI", 0, 8, 100);
            btnWebUi.Click += delegate { OnOpenWebUi(); };
            topBar.Controls.Add(btnWebUi);

            Button btnClean = MakeBtn("清理7天前日志", 0, 8, 116);
            btnClean.Click += delegate { OnCleanLogs(); };
            topBar.Controls.Add(btnClean);

            Action layoutTopBar = delegate
            {
                int w = topBar.ClientSize.Width;
                if (w < 300) return;
                int right = w - 12;
                btnClean.Location = new Point(right - btnClean.Width, 8);
                right = btnClean.Left - 8;
                btnWebUi.Location = new Point(right - btnWebUi.Width, 8);
                right = btnWebUi.Left - 8;
                btnReload.Location = new Point(right - btnReload.Width, 8);
                right = btnReload.Left - 8;
                btnRefresh.Location = new Point(right - btnRefresh.Width, 8);
                apiBadge.Location = new Point(12, 12);
                apiBadge.Width = Math.Max(80, btnRefresh.Left - 20);
            };
            topBar.SizeChanged += delegate { layoutTopBar(); };
            layoutTopBar();

            // ---- 健康与磁盘摘要卡片 ----
            Panel sumCard = new Panel { Dock = DockStyle.Top, Height = 138, BackColor = MainForm.Card };
            Controls.Add(sumCard);
            Controls.SetChildIndex(sumCard, 0);

            Panel sep1 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = MainForm.Back };
            Controls.Add(sep1);
            Controls.SetChildIndex(sep1, 1);

            healthSummary = new Label
            {
                Location = new Point(14, 10),
                Size = new Size(720, 56),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 9.25f),
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card,
                Text = "正在检测 DDBOT 健康状态与平台账号..."
            };
            sumCard.Controls.Add(healthSummary);

            diskSummary = new Label
            {
                Location = new Point(14, 68),
                Size = new Size(720, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "磁盘与日志：统计中..."
            };
            sumCard.Controls.Add(diskSummary);

            autoRenewChk = new CheckBox
            {
                Location = new Point(14, 99),
                Size = new Size(246, 22),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card,
                Text = "Cookie 过期自动续期（B站/微博）",
                FlatStyle = FlatStyle.Flat,
                Checked = (G.CfgGet("AutoRenewCookie") == "1")
            };
            G.StyleDarkCheckBox(autoRenewChk);
            autoRenewChk.CheckedChanged += delegate
            {
                if (suppressAutoRenewEvent) return;
                string v = autoRenewChk.Checked ? "1" : "0";
                G.CfgSet("AutoRenewCookie", v);
                Util.SaveCfg();
                G.Log("已" + (autoRenewChk.Checked ? "开启" : "关闭") + " Cookie 过期自动续期（B站/微博）");
            };
            sumCard.Controls.Add(autoRenewChk);

            Button btnLoginBrowser = MakeBtn("登录续期浏览器", 268, 95, 126);
            btnLoginBrowser.Click += delegate { OnOpenRenewBrowser(); };
            sumCard.Controls.Add(btnLoginBrowser);

            btnRenewNow = MakeBtn("立即尝试续期", 402, 95, 114);
            btnRenewNow.Click += delegate { OnManualRenewCookies(); };
            sumCard.Controls.Add(btnRenewNow);

            Panel sep2 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = MainForm.Back };
            Controls.Add(sep2);
            Controls.SetChildIndex(sep2, 0);

            // ---- 子页签切换条 ----
            Panel tabHeader = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = MainForm.Back };
            Controls.Add(tabHeader);
            Controls.SetChildIndex(tabHeader, 0);

            tabPushBtn = MakeBtn("最近推送流水", 0, 2, 130);
            tabSubBtn = MakeBtn("订阅管理", 138, 2, 116);
            tabHeader.Controls.Add(tabPushBtn);
            tabHeader.Controls.Add(tabSubBtn);

            // ---- 主体容器（两子页切换）----
            Panel bodyHost = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card };
            Controls.Add(bodyHost);
            Controls.SetChildIndex(bodyHost, 0);

            // 1) 最近推送流水面板
            pushSubPanel = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card };
            bodyHost.Controls.Add(pushSubPanel);

            Panel pushFilter = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = MainForm.Card };
            pushSubPanel.Controls.Add(pushFilter);
            pushFilter.Controls.Add(new Label
            {
                Text = "平台：", Location = new Point(10, 10), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Card, Font = new Font("Microsoft YaHei UI", 9f)
            });
            pushSiteBox = new ComboBox
            {
                Location = new Point(52, 7), Width = 120, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            pushSiteBox.Items.Add("全部平台");
            foreach (string p in AllPlatforms) pushSiteBox.Items.Add(p);
            pushSiteBox.SelectedIndex = 0;
            pushSiteBox.SelectedIndexChanged += delegate { RenderPushes(); };
            G.StyleDarkCombo(pushSiteBox);
            pushFilter.Controls.Add(pushSiteBox);

            pushFailOnly = new CheckBox
            {
                Text = "仅看失败/跳过", Location = new Point(190, 9), Size = new Size(130, 22),
                FlatStyle = FlatStyle.Flat,
                ForeColor = MainForm.Fg, BackColor = MainForm.Card, Font = new Font("Microsoft YaHei UI", 9f)
            };
            G.StyleDarkCheckBox(pushFailOnly);
            pushFailOnly.CheckedChanged += delegate { RenderPushes(); };
            pushFilter.Controls.Add(pushFailOnly);

            pushList = MakeListView(new[]
            {
                new Tuple<string, int>("时间", 130),
                new Tuple<string, int>("平台", 72),
                new Tuple<string, int>("类型", 64),
                new Tuple<string, int>("群号", 96),
                new Tuple<string, int>("目标", 110),
                new Tuple<string, int>("状态", 64),
                new Tuple<string, int>("摘要", 220)
            });
            pushSubPanel.Controls.Add(pushList);
            pushSubPanel.Controls.SetChildIndex(pushList, 0);

            // 2) 订阅管理面板
            subManagePanel = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card, Visible = false };
            bodyHost.Controls.Add(subManagePanel);

            Panel subFilter = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = MainForm.Card };
            subManagePanel.Controls.Add(subFilter);
            subFilter.Controls.Add(new Label
            {
                Text = "筛选：", Location = new Point(10, 10), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Card, Font = new Font("Microsoft YaHei UI", 9f)
            });
            subFilterSite = new ComboBox
            {
                Location = new Point(52, 7), Width = 112, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            subFilterSite.Items.Add("全部平台");
            foreach (string p in AllPlatforms) subFilterSite.Items.Add(p);
            subFilterSite.SelectedIndex = 0;
            subFilterSite.SelectedIndexChanged += delegate { RenderSubs(); };
            G.StyleDarkCombo(subFilterSite);
            subFilter.Controls.Add(subFilterSite);

            subSearchBox = new TextBox
            {
                Location = new Point(174, 8), Width = 180,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(subSearchBox);
            subSearchBox.TextChanged += delegate { RenderSubs(); };
            subFilter.Controls.Add(subSearchBox);

            Button btnDelSub = MakeBtn("删除选中", 368, 6, 88);
            btnDelSub.ForeColor = MainForm.Danger;
            btnDelSub.Click += delegate { OnRemoveSelectedSub(); };
            subFilter.Controls.Add(btnDelSub);

            Panel addBar = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = MainForm.Deep };
            subManagePanel.Controls.Add(addBar);

            addSiteBox = new ComboBox
            {
                Location = new Point(10, 10), Width = 96, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            foreach (string p in AllPlatforms) addSiteBox.Items.Add(p);
            addSiteBox.SelectedIndex = 0;
            G.StyleDarkCombo(addSiteBox);
            addBar.Controls.Add(addSiteBox);

            addBar.Controls.Add(new Label
            {
                Text = "群号", Location = new Point(114, 13), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Deep, Font = new Font("Microsoft YaHei UI", 8.5f)
            });
            addGroupBox = new TextBox
            {
                Location = new Point(146, 10), Width = 104,
                BackColor = MainForm.Card, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(addGroupBox);
            addBar.Controls.Add(addGroupBox);

            addBar.Controls.Add(new Label
            {
                Text = "ID", Location = new Point(258, 13), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Deep, Font = new Font("Microsoft YaHei UI", 8.5f)
            });
            addIdBox = new TextBox
            {
                Location = new Point(278, 10), Width = 132,
                BackColor = MainForm.Card, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(addIdBox);
            addBar.Controls.Add(addIdBox);

            addTypeBox = new ComboBox
            {
                Location = new Point(418, 10), Width = 78, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            addTypeBox.Items.AddRange(new object[] { "live", "news", "all" });
            addTypeBox.SelectedIndex = 0;
            G.StyleDarkCombo(addTypeBox);
            addBar.Controls.Add(addTypeBox);

            Button btnAddSub = MakeBtn("添加订阅", 506, 8, 92);
            btnAddSub.BackColor = MainForm.Accent;
            btnAddSub.ForeColor = Color.White;
            btnAddSub.FlatAppearance.BorderSize = 0;
            btnAddSub.FlatAppearance.MouseOverBackColor = MainForm.AccentSoft;
            btnAddSub.Click += delegate { OnAddSub(); };
            addBar.Controls.Add(btnAddSub);

            subList = MakeListView(new[]
            {
                new Tuple<string, int>("平台", 84),
                new Tuple<string, int>("群号", 110),
                new Tuple<string, int>("主播/账号ID", 150),
                new Tuple<string, int>("名称", 180),
                new Tuple<string, int>("类型", 84)
            });
            subManagePanel.Controls.Add(subList);
            subManagePanel.Controls.SetChildIndex(subList, 0);

            tabPushBtn.Click += delegate { SwitchSubTab(true); };
            tabSubBtn.Click += delegate { SwitchSubTab(false); };
            SwitchSubTab(true);
            G.ApplyDarkThemeRecursive(this);
        }

        private void SwitchSubTab(bool showPush)
        {
            pushSubPanel.Visible = showPush;
            subManagePanel.Visible = !showPush;
            tabPushBtn.BackColor = showPush ? MainForm.Accent : MainForm.Card;
            tabPushBtn.ForeColor = showPush ? Color.White : MainForm.FgDim;
            tabSubBtn.BackColor = !showPush ? MainForm.Accent : MainForm.Card;
            tabSubBtn.ForeColor = !showPush ? Color.White : MainForm.FgDim;
        }

        private static Button MakeBtn(string text, int x, int y, int w)
        {
            Button b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                Font = new Font("Microsoft YaHei UI", 9f),
                TabStop = true
            };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = MainForm.Line;
            b.FlatAppearance.MouseOverBackColor = MainForm.NavHover;
            G.AttachDarkDisabledPaint(b);
            return b;
        }

        private static ListView MakeListView(Tuple<string, int>[] cols)
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = false,
                OwnerDraw = true,
                BorderStyle = BorderStyle.None,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            lv.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                using (SolidBrush bg = new SolidBrush(MainForm.Card))
                    e.Graphics.FillRectangle(bg, e.Bounds);
                using (Pen pen = new Pen(MainForm.Line))
                {
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
                }
                Rectangle tr = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 8), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, e.Font, tr, MainForm.FgDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            };
            lv.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
            lv.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = (e.ItemState & ListViewItemStates.Selected) != 0;
                using (SolidBrush bg = new SolidBrush(sel ? MainForm.Accent : MainForm.Deep))
                    e.Graphics.FillRectangle(bg, e.Bounds);
                Color tc = sel ? Color.White : MainForm.Fg;
                string txt = e.SubItem.Text ?? "";
                if (!sel && e.Header != null && e.Header.Text == "状态")
                {
                    if (txt.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0 || txt.Contains("失败") || txt.IndexOf("err", StringComparison.OrdinalIgnoreCase) >= 0)
                        tc = MainForm.Danger;
                    else if (txt.IndexOf("sent", StringComparison.OrdinalIgnoreCase) >= 0 || txt.Contains("成功") || txt.IndexOf("ok", StringComparison.OrdinalIgnoreCase) >= 0)
                        tc = Color.FromArgb(97, 211, 156);
                }
                Rectangle tr = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 8), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, txt, lv.Font, tr, tc,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            };
            lv.HandleCreated += delegate { G.ApplyDarkThemeRecursive(lv); };
            foreach (var c in cols) lv.Columns.Add(c.Item1, c.Item2);
            G.StyleDarkListViewHeader(lv);
            return lv;
        }

        public void RefreshAsync()
        {
            if (refreshing || IsDisposed) return;
            refreshing = true;
            suppressAutoRenewEvent = true;
            try { autoRenewChk.Checked = (G.CfgGet("AutoRenewCookie") == "1"); }
            finally { suppressAutoRenewEvent = false; }
            apiBadge.Text = "Admin API：刷新中...";
            Task.Run(delegate
            {
                try
                {
                    DdbotAdminApi.ProbeSync();
                    bool avail = DdbotAdminApi.Available;
                    bool? ob = DdbotAdminApi.OneBotOnline;
                    long up = DdbotAdminApi.UptimeSec;

                    string biliInfo = BotConfig.BiliConfigured() ? "B站：已配置" : "B站：未配置";
                    string weiboInfo = BotConfig.WeiboConfigured() ? "微博：已配置" : "微博：未配置";
                    string subsText = "订阅：仅新版 Admin API 可查";
                    var pushes = new List<PushItem>();
                    var subs = new List<SubItem>();

                    if (avail)
                    {
                        bool li; string nm, msg, err;
                        if (DdbotAdminApi.GetPlatformAccount("bilibili", out li, out nm, out msg, out err))
                            biliInfo = "B站：" + (li ? ("已登录" + (string.IsNullOrEmpty(nm) ? "" : "（" + nm + "）")) : ("未登录/失效" + (string.IsNullOrEmpty(msg) ? "" : " - " + msg)));
                        if (DdbotAdminApi.GetPlatformAccount("weibo", out li, out nm, out msg, out err))
                            weiboInfo = "微博：" + (li ? ("已登录" + (string.IsNullOrEmpty(nm) ? "" : "（" + nm + "）")) : ("访客/失效" + (string.IsNullOrEmpty(msg) ? "" : " - " + msg)));

                        int total; Dictionary<string, int> bySite;
                        if (DdbotAdminApi.GetSubsSummary(out total, out bySite, out err))
                        {
                            string parts = bySite.Count == 0 ? "无" : string.Join(" / ", bySite.Select(kv => kv.Key + ":" + kv.Value));
                            subsText = "订阅总数：" + total + "（" + parts + "）";
                        }
                        string pErr;
                        pushes = DdbotAdminApi.GetPushes(100, "", "", out pErr);
                        string sErr;
                        subs = DdbotAdminApi.GetSubsList(out sErr);
                    }

                    long logB, bakB, freeB;
                    DdbotAdminApi.GetDiskStats(out logB, out bakB, out freeB);

                    string healthLine = avail
                        ? string.Format("OneBot WS：{0}   运行时长：{1}   {2}   {3}\r\n{4}",
                            ob == true ? "在线" : (ob == false ? "断开" : "未知"),
                            FormatUptime(up), biliInfo, weiboInfo, subsText)
                        : string.Format("兼容模式：{0}\r\n{1}   {2}（如需实时推送流水、可视化订阅与热重载，请使用新版 DDBOT 并开启 admin.enable）",
                            DdbotAdminApi.ModeText, biliInfo, weiboInfo);

                    string diskLine = string.Format("日志占用：{0}   备份目录：{1}   磁盘剩余：{2}",
                        DdbotAdminApi.FormatBytes(logB),
                        DdbotAdminApi.FormatBytes(bakB),
                        DdbotAdminApi.FormatBytes(freeB));

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (IsDisposed) return;
                                apiBadge.Text = "Admin API：" + DdbotAdminApi.ModeText;
                                apiBadge.ForeColor = avail ? Color.FromArgb(115, 200, 140) : MainForm.AccentSoft;
                                healthSummary.Text = healthLine;
                                diskSummary.Text = diskLine;
                                cachedPushes = pushes;
                                cachedSubs = subs;
                                RenderPushes();
                                RenderSubs();
                            });
                        }
                        catch { }
                    }
                }
                catch { }
                finally { refreshing = false; }
            });
        }

        private void RenderPushes()
        {
            if (pushList == null || pushList.IsDisposed) return;
            string site = pushSiteBox.SelectedIndex > 0 ? pushSiteBox.SelectedItem.ToString() : "";
            bool failOnly = pushFailOnly.Checked;
            pushList.BeginUpdate();
            try
            {
                pushList.Items.Clear();
                foreach (PushItem p in cachedPushes)
                {
                    if (!string.IsNullOrEmpty(site) && !string.Equals(p.Site, site, StringComparison.OrdinalIgnoreCase)) continue;
                    if (failOnly && string.Equals(p.Status, "sent", StringComparison.OrdinalIgnoreCase)) continue;
                    string t = p.Time.Length > 19 ? p.Time.Substring(0, 19).Replace('T', ' ') : p.Time;
                    var item = new ListViewItem(new[]
                    {
                        t, p.Site, p.Type, p.GroupCode.ToString(), p.Target, p.Status, p.Summary
                    });
                    if (!string.Equals(p.Status, "sent", StringComparison.OrdinalIgnoreCase))
                        item.ForeColor = MainForm.Danger;
                    pushList.Items.Add(item);
                }
            }
            finally { pushList.EndUpdate(); }
        }

        private void RenderSubs()
        {
            if (subList == null || subList.IsDisposed) return;
            string site = subFilterSite.SelectedIndex > 0 ? subFilterSite.SelectedItem.ToString() : "";
            string q = (subSearchBox.Text ?? "").Trim();
            subList.BeginUpdate();
            try
            {
                subList.Items.Clear();
                foreach (SubItem s in cachedSubs)
                {
                    if (!string.IsNullOrEmpty(site) && !string.Equals(s.Site, site, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(q))
                    {
                        bool hit = (s.ID ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (s.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || s.GroupCode.ToString().Contains(q);
                        if (!hit) continue;
                    }
                    var item = new ListViewItem(new[]
                    {
                        s.Site, s.GroupCode.ToString(), s.ID, s.Name, s.Type
                    });
                    item.Tag = s;
                    subList.Items.Add(item);
                }
            }
            finally { subList.EndUpdate(); }
        }

        private void OnReloadClick()
        {
            Task.Run(delegate
            {
                string err;
                bool ok = DdbotAdminApi.TryReloadConfig(out err);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (ok)
                    {
                        G.Log("DDBOT 配置热重载成功（未重启进程，直播推送未中断）");
                        MessageBox.Show(owner, "DDBOT 配置已热重载生效，无需重启。", "热重载成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        RefreshAsync();
                    }
                    else
                    {
                        G.Log("热重载未生效（" + err + "）");
                        if (MessageBox.Show(owner,
                            "热重载不可用（" + err + "）。\r\n\r\n当前可能是旧版 DDBOT，是否改用重启 DDBOT 使配置生效？",
                            "热重载回落", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            owner.RestartDDBotSafe();
                        }
                    }
                });
            });
        }

        private void OnOpenWebUi()
        {
            bool enabled;
            string baseUrl, token;
            DdbotAdminApi.ReadAdminConfig(out enabled, out baseUrl, out token);
            if (!enabled)
            {
                MessageBox.Show(owner, "DDBOT 未启用 Admin WebUI（需新版 DDBOT 且 application.yaml 中 admin.enable 为 true）。", "无法打开 WebUI", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Uri u;
            if (Uri.TryCreate(baseUrl, UriKind.Absolute, out u) &&
                (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            {
                try { Process.Start(u.AbsoluteUri); }
                catch (Exception ex) { MessageBox.Show(owner, "打开浏览器失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        private void OnCleanLogs()
        {
            if (MessageBox.Show(owner,
                "确定清理超过 7 天的 .log 历史日志文件吗？\r\n（仅清理 DDBOT logs/qq-logs 与 NapCat logs 下的旧 .log，绝不碰配置与数据库）",
                "清理过期日志", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            int del; long freed;
            DdbotAdminApi.CleanOldLogs(7, out del, out freed);
            G.Log(string.Format("过期日志清理完成：删除 {0} 个文件，释放 {1}", del, DdbotAdminApi.FormatBytes(freed)));
            MessageBox.Show(owner, string.Format("已清理 {0} 个过期日志文件，释放 {1}。", del, DdbotAdminApi.FormatBytes(freed)),
                "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshAsync();
        }

        private void OnAddSub()
        {
            if (!DdbotAdminApi.Available)
            {
                MessageBox.Show(owner, "当前为兼容模式（未连接新版 DDBOT Admin API），请在群内使用订阅命令。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string site = addSiteBox.SelectedItem == null ? "bilibili" : addSiteBox.SelectedItem.ToString();
            string id = (addIdBox.Text ?? "").Trim();
            string type = addTypeBox.SelectedItem == null ? "live" : addTypeBox.SelectedItem.ToString();
            long groupCode;
            if (!long.TryParse((addGroupBox.Text ?? "").Trim(), out groupCode) || groupCode <= 0 || string.IsNullOrEmpty(id))
            {
                MessageBox.Show(owner, "请填写有效的群号和主播/账号 ID。", "参数不完整", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Task.Run(delegate
            {
                string err;
                bool ok = DdbotAdminApi.AddSub(site, id, type, groupCode, out err);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (ok)
                    {
                        G.Log(string.Format("已添加订阅：{0} {1} ({2}) → 群 {3}", site, id, type, groupCode));
                        addIdBox.Text = "";
                        RefreshAsync();
                    }
                    else
                    {
                        MessageBox.Show(owner, "添加订阅失败：" + err, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                });
            });
        }

        private void OnRemoveSelectedSub()
        {
            if (!DdbotAdminApi.Available || subList.SelectedItems.Count == 0) return;
            SubItem target = subList.SelectedItems[0].Tag as SubItem;
            if (target == null) return;
            if (MessageBox.Show(owner,
                string.Format("确定取消群 {0} 对 {1} ({2}) 的订阅吗？", target.GroupCode, target.ID, target.Site),
                "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            Task.Run(delegate
            {
                string err;
                bool ok = DdbotAdminApi.RemoveSub(target.Site, target.ID, target.Type, target.GroupCode, out err);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (ok)
                    {
                        G.Log(string.Format("已删除订阅：{0} {1} ({2}) 群 {3}", target.Site, target.ID, target.Type, target.GroupCode));
                        RefreshAsync();
                    }
                    else
                    {
                        MessageBox.Show(owner, "删除订阅失败：" + err, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                });
            });
        }

        private void OnOpenRenewBrowser()
        {
            string err;
            if (!CookieRenew.OpenLoginBrowser(out err))
            {
                MessageBox.Show(owner, err, "无法打开续期浏览器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(owner,
                "已启动自动续期专属浏览器，请在打开的窗口中登录微博与 B站。\n登录成功后直接关闭该浏览器窗口即可保存长效登录态。",
                "登录续期浏览器", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnManualRenewCookies()
        {
            btnRenewNow.Enabled = false;
            bool tryBili = BotConfig.BiliConfigured();
            bool tryWeibo = BotConfig.WeiboConfigured();
            if (!tryBili && !tryWeibo)
            {
                btnRenewNow.Enabled = true;
                MessageBox.Show(owner, "当前 application.yaml 中未检测到 B站或微博配置。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Task.Run(delegate
            {
                var msgs = new List<string>();
                if (tryBili)
                {
                    string d;
                    bool ok = CookieRenew.TryRenewPlatform("bilibili", true, out d);
                    msgs.Add("B站：" + (ok ? "成功（" + d + "）" : "未成功（" + d + "）"));
                }
                if (tryWeibo)
                {
                    string d;
                    bool ok = CookieRenew.TryRenewPlatform("weibo", true, out d);
                    msgs.Add("微博：" + (ok ? "成功（" + d + "）" : "未成功（" + d + "）"));
                }
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    btnRenewNow.Enabled = true;
                    RefreshAsync();
                    MessageBox.Show(owner, string.Join("\n", msgs.ToArray()), "立即尝试续期结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            });
        }

        private static string FormatUptime(long sec)
        {
            if (sec <= 0) return "0s";
            TimeSpan ts = TimeSpan.FromSeconds(sec);
            if (ts.TotalDays >= 1) return string.Format("{0}d {1}h", (int)ts.TotalDays, ts.Hours);
            if (ts.TotalHours >= 1) return string.Format("{0}h {1}m", (int)ts.TotalHours, ts.Minutes);
            return string.Format("{0}m {1}s", ts.Minutes, ts.Seconds);
        }
    }
}
