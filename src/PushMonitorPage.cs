// PushMonitorPage.cs - 推送监控面板（健康与 Cookie 看板 / 多维筛选推送流水 / 可视化订阅 / 热重载 / 日志清理）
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
        private readonly ComboBox pushTypeBox;
        private readonly ComboBox pushGroupBox;
        private readonly ComboBox pushStatusBox;
        private readonly TextBox pushSearchBox;
        private readonly Label pushCountLabel;
        private readonly ListView pushList;

        private readonly ComboBox subFilterSite;
        private readonly ComboBox subFilterGroup;
        private readonly ComboBox subFilterType;
        private readonly TextBox subSearchBox;
        private readonly Label subCountLabel;
        private readonly ListView subList;

        private readonly ComboBox addSiteBox;
        private readonly TextBox addGroupBox;
        private readonly TextBox addIdBox;
        private readonly ComboBox addTypeBox;

        private List<PushItem> cachedPushes = new List<PushItem>();
        private List<SubItem> cachedSubs = new List<SubItem>();
        private volatile bool refreshing = false;
        private bool suppressFilterEvents = false;
        private int pushSortCol = -1;
        private bool pushSortAsc = true;
        private int subSortCol = -1;
        private bool subSortAsc = true;

        private readonly G.DarkToggleSwitch autoRenewSwitch;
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
            Panel topBar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = MainForm.Card };
            G.StyleRoundedCard(topBar, 10, MainForm.Card, MainForm.Line);
            Controls.Add(topBar);

            apiBadge = new Label
            {
                Location = new Point(14, 13),
                Size = new Size(300, 20),
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 9.2f),
                ForeColor = MainForm.AccentSoft,
                BackColor = MainForm.Card,
                Text = "Admin API：未检测"
            };
            topBar.Controls.Add(apiBadge);

            Button btnRefresh = MakeBtn("刷新", 0, 9, 66);
            btnRefresh.Click += delegate { RefreshAsync(); };
            topBar.Controls.Add(btnRefresh);

            Button btnReload = MakeBtn("热重载配置", 0, 9, 96);
            btnReload.Click += delegate { OnReloadClick(); };
            topBar.Controls.Add(btnReload);

            Button btnWebUi = MakeBtn("打开 WebUI", 0, 9, 98);
            btnWebUi.Click += delegate { OnOpenWebUi(); };
            topBar.Controls.Add(btnWebUi);

            Button btnClean = MakeBtn("清理7天前日志", 0, 9, 114);
            btnClean.Click += delegate { OnCleanLogs(); };
            topBar.Controls.Add(btnClean);

            Action layoutTopBar = delegate
            {
                int w = topBar.ClientSize.Width;
                if (w < 300) return;
                int right = w - 12;
                btnClean.Location = new Point(right - btnClean.Width, 9);
                right = btnClean.Left - 8;
                btnWebUi.Location = new Point(right - btnWebUi.Width, 9);
                right = btnWebUi.Left - 8;
                btnReload.Location = new Point(right - btnReload.Width, 9);
                right = btnReload.Left - 8;
                btnRefresh.Location = new Point(right - btnRefresh.Width, 9);
                apiBadge.Location = new Point(14, 13);
                apiBadge.Width = Math.Max(80, btnRefresh.Left - 20);
            };
            topBar.SizeChanged += delegate { layoutTopBar(); };
            layoutTopBar();

            // ---- 健康与磁盘摘要卡片 ----
            Panel sumCard = new Panel { Dock = DockStyle.Top, Height = 136, BackColor = MainForm.Card };
            G.StyleRoundedCard(sumCard, 10, MainForm.Card, MainForm.Line);
            Controls.Add(sumCard);
            Controls.SetChildIndex(sumCard, 0);

            Panel sep1 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = MainForm.Back };
            Controls.Add(sep1);
            Controls.SetChildIndex(sep1, 1);

            healthSummary = new Label
            {
                Location = new Point(14, 10),
                Size = new Size(720, 52),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card,
                Text = "正在检测 DDBOT 健康状态与平台账号..."
            };
            sumCard.Controls.Add(healthSummary);

            diskSummary = new Label
            {
                Location = new Point(14, 64),
                Size = new Size(720, 22),
                Font = new Font("Microsoft YaHei UI", 8.8f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "磁盘与日志：统计中..."
            };
            sumCard.Controls.Add(diskSummary);

            Action layoutSumCard = delegate
            {
                int w = Math.Max(200, sumCard.ClientSize.Width - 28);
                healthSummary.Width = w;
                diskSummary.Width = w;
            };
            sumCard.SizeChanged += delegate { layoutSumCard(); };
            layoutSumCard();

            Label autoRenewLbl = new Label
            {
                Location = new Point(14, 96),
                Size = new Size(204, 22),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card,
                Text = "Cookie 过期自动续期（B站/微博）"
            };
            sumCard.Controls.Add(autoRenewLbl);

            autoRenewSwitch = new G.DarkToggleSwitch
            {
                Name = "PushAutoRenewSwitch",
                AccessibleName = "Cookie 过期自动续期（B站/微博）",
                Location = new Point(222, 95),
                Size = new Size(100, 24),
                BackColor = MainForm.Card
            };
            autoRenewSwitch.SetCheckedSilent(G.CfgGet("AutoRenewCookie") == "1");
            autoRenewSwitch.CheckedChanged += delegate
            {
                if (suppressAutoRenewEvent) return;
                string v = autoRenewSwitch.Checked ? "1" : "0";
                G.CfgSet("AutoRenewCookie", v);
                Util.SaveCfg();
                G.Log("已" + (autoRenewSwitch.Checked ? "开启" : "关闭") + " Cookie 过期自动续期（B站/微博）");
            };
            sumCard.Controls.Add(autoRenewSwitch);

            Button btnLoginBrowser = MakeBtn("登录续期浏览器", 336, 93, 126);
            btnLoginBrowser.Click += delegate { OnOpenRenewBrowser(); };
            sumCard.Controls.Add(btnLoginBrowser);

            btnRenewNow = MakeBtn("立即尝试续期", 470, 93, 114);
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
            Panel bodyHost = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card, Padding = new Padding(1) };
            G.StyleRoundedCard(bodyHost, 10, MainForm.Card, MainForm.Line);
            Controls.Add(bodyHost);
            Controls.SetChildIndex(bodyHost, 0);

            // 1) 最近推送流水面板
            pushSubPanel = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card };
            bodyHost.Controls.Add(pushSubPanel);

            Panel pushFilter = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = MainForm.Card };
            pushSubPanel.Controls.Add(pushFilter);

            pushFilter.Controls.Add(MakeFilterLbl("平台", 14, 10));
            pushSiteBox = MakeFilterCombo(50, 7, 110);
            pushSiteBox.Items.Add("全部平台");
            foreach (string p in AllPlatforms) pushSiteBox.Items.Add(p);
            pushSiteBox.SelectedIndex = 0;
            pushSiteBox.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderPushes(); };
            pushFilter.Controls.Add(pushSiteBox);

            pushFilter.Controls.Add(MakeFilterLbl("类型", 170, 10));
            pushTypeBox = MakeFilterCombo(206, 7, 88);
            pushTypeBox.Items.Add("全部类型");
            pushTypeBox.Items.AddRange(new object[] { "live", "news" });
            pushTypeBox.SelectedIndex = 0;
            pushTypeBox.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderPushes(); };
            pushFilter.Controls.Add(pushTypeBox);

            pushFilter.Controls.Add(MakeFilterLbl("群号", 304, 10));
            pushGroupBox = MakeFilterCombo(340, 7, 126);
            pushGroupBox.Items.Add("全部群号");
            pushGroupBox.SelectedIndex = 0;
            pushGroupBox.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderPushes(); };
            pushFilter.Controls.Add(pushGroupBox);

            pushFilter.Controls.Add(MakeFilterLbl("状态", 476, 10));
            pushStatusBox = MakeFilterCombo(512, 7, 106);
            pushStatusBox.Items.AddRange(new object[] { "全部状态", "仅成功", "仅失败", "仅跳过" });
            pushStatusBox.SelectedIndex = 0;
            pushStatusBox.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderPushes(); };
            pushFilter.Controls.Add(pushStatusBox);

            pushFilter.Controls.Add(MakeFilterLbl("搜索", 14, 41));
            pushSearchBox = MakeFilterTextBox(50, 38, 286, "搜主播 ID / 标题 / 群号");
            pushSearchBox.TextChanged += delegate { if (!suppressFilterEvents) RenderPushes(); };
            pushFilter.Controls.Add(pushSearchBox);

            Button btnPushReset = MakeBtn("重置筛选", 346, 37, 84);
            btnPushReset.Height = 25;
            btnPushReset.Font = new Font("Microsoft YaHei UI", 8.5f);
            btnPushReset.Click += delegate
            {
                suppressFilterEvents = true;
                try
                {
                    pushSiteBox.SelectedIndex = 0;
                    pushTypeBox.SelectedIndex = 0;
                    pushGroupBox.SelectedIndex = 0;
                    pushStatusBox.SelectedIndex = 0;
                    pushSearchBox.Text = "";
                    pushSortCol = -1;
                    pushSortAsc = true;
                }
                finally { suppressFilterEvents = false; }
                RenderPushes();
            };
            pushFilter.Controls.Add(btnPushReset);

            pushCountLabel = new Label
            {
                Location = new Point(438, 41),
                Size = new Size(280, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "共 0 条（点击列头排序）"
            };
            pushFilter.Controls.Add(pushCountLabel);
            Action layoutPushFilter = delegate
            {
                int w = pushFilter.ClientSize.Width;
                if (w < 460) return;
                pushCountLabel.SetBounds(btnPushReset.Right + 8, 41, Math.Max(80, w - btnPushReset.Right - 20), 20);
            };
            pushFilter.SizeChanged += delegate { layoutPushFilter(); };
            layoutPushFilter();

            pushList = MakeListView(new[]
            {
                new Tuple<string, int>("时间", 140),
                new Tuple<string, int>("平台", 68),
                new Tuple<string, int>("类型", 60),
                new Tuple<string, int>("群号", 88),
                new Tuple<string, int>("目标", 106),
                new Tuple<string, int>("状态", 62),
                new Tuple<string, int>("摘要", 200)
            });
            pushList.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (pushSortCol == e.Column) pushSortAsc = !pushSortAsc;
                else { pushSortCol = e.Column; pushSortAsc = true; }
                RenderPushes();
            };
            pushSubPanel.Controls.Add(pushList);
            pushSubPanel.Controls.SetChildIndex(pushList, 0);

            // 2) 订阅管理面板
            subManagePanel = new Panel { Dock = DockStyle.Fill, BackColor = MainForm.Card, Visible = false };
            bodyHost.Controls.Add(subManagePanel);

            Panel subFilter = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = MainForm.Card };
            subManagePanel.Controls.Add(subFilter);

            subFilter.Controls.Add(MakeFilterLbl("平台", 14, 10));
            subFilterSite = MakeFilterCombo(50, 7, 114);
            subFilterSite.Items.Add("全部平台");
            foreach (string p in AllPlatforms) subFilterSite.Items.Add(p);
            subFilterSite.SelectedIndex = 0;
            subFilterSite.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderSubs(); };
            subFilter.Controls.Add(subFilterSite);

            subFilter.Controls.Add(MakeFilterLbl("群号", 174, 10));
            subFilterGroup = MakeFilterCombo(210, 7, 128);
            subFilterGroup.Items.Add("全部群号");
            subFilterGroup.SelectedIndex = 0;
            subFilterGroup.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderSubs(); };
            subFilter.Controls.Add(subFilterGroup);

            subFilter.Controls.Add(MakeFilterLbl("类型", 348, 10));
            subFilterType = MakeFilterCombo(384, 7, 96);
            subFilterType.Items.AddRange(new object[] { "全部类型", "live", "news", "all" });
            subFilterType.SelectedIndex = 0;
            subFilterType.SelectedIndexChanged += delegate { if (!suppressFilterEvents) RenderSubs(); };
            subFilter.Controls.Add(subFilterType);

            Button btnDelSub = MakeBtn("删除选中", 0, 6, 88);
            btnDelSub.ForeColor = MainForm.Danger;
            btnDelSub.Click += delegate { OnRemoveSelectedSub(); };
            subFilter.Controls.Add(btnDelSub);

            subFilter.Controls.Add(MakeFilterLbl("搜索", 14, 41));
            subSearchBox = MakeFilterTextBox(50, 38, 286, "搜主播名 / UID / 群号");
            subSearchBox.TextChanged += delegate { if (!suppressFilterEvents) RenderSubs(); };
            subFilter.Controls.Add(subSearchBox);

            Button btnSubReset = MakeBtn("重置筛选", 346, 37, 84);
            btnSubReset.Height = 25;
            btnSubReset.Font = new Font("Microsoft YaHei UI", 8.5f);
            btnSubReset.Click += delegate
            {
                suppressFilterEvents = true;
                try
                {
                    subFilterSite.SelectedIndex = 0;
                    subFilterGroup.SelectedIndex = 0;
                    subFilterType.SelectedIndex = 0;
                    subSearchBox.Text = "";
                    subSortCol = -1;
                    subSortAsc = true;
                }
                finally { suppressFilterEvents = false; }
                RenderSubs();
            };
            subFilter.Controls.Add(btnSubReset);

            subCountLabel = new Label
            {
                Location = new Point(438, 41),
                Size = new Size(280, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "共 0 条（点击列头排序）"
            };
            subFilter.Controls.Add(subCountLabel);
            Action layoutSubFilter = delegate
            {
                int w = subFilter.ClientSize.Width;
                if (w < 460) return;
                btnDelSub.Location = new Point(w - btnDelSub.Width - 12, 6);
                subCountLabel.SetBounds(btnSubReset.Right + 8, 41, Math.Max(80, w - btnSubReset.Right - 20), 20);
            };
            subFilter.SizeChanged += delegate { layoutSubFilter(); };
            layoutSubFilter();

            Panel addBar = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = MainForm.Deep };
            subManagePanel.Controls.Add(addBar);

            addSiteBox = new ComboBox
            {
                Location = new Point(14, 10), Width = 96, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            foreach (string p in AllPlatforms) addSiteBox.Items.Add(p);
            addSiteBox.SelectedIndex = 0;
            G.StyleDarkCombo(addSiteBox);
            addBar.Controls.Add(addSiteBox);

            addBar.Controls.Add(new Label
            {
                Text = "群号", Location = new Point(118, 13), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Deep, Font = new Font("Microsoft YaHei UI", 8.5f)
            });
            addGroupBox = new TextBox
            {
                Location = new Point(150, 10), Width = 104,
                BackColor = MainForm.Card, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(addGroupBox);
            addBar.Controls.Add(addGroupBox);

            addBar.Controls.Add(new Label
            {
                Text = "ID", Location = new Point(262, 13), AutoSize = true,
                ForeColor = MainForm.FgDim, BackColor = MainForm.Deep, Font = new Font("Microsoft YaHei UI", 8.5f)
            });
            addIdBox = new TextBox
            {
                Location = new Point(282, 10), Width = 132,
                BackColor = MainForm.Card, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(addIdBox);
            addBar.Controls.Add(addIdBox);

            addTypeBox = new ComboBox
            {
                Location = new Point(422, 10), Width = 78, DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, FlatStyle = FlatStyle.Flat
            };
            addTypeBox.Items.AddRange(new object[] { "live", "news", "all" });
            addTypeBox.SelectedIndex = 0;
            G.StyleDarkCombo(addTypeBox);
            addBar.Controls.Add(addTypeBox);

            Button btnAddSub = MakeBtn("添加订阅", 510, 8, 92);
            btnAddSub.BackColor = MainForm.Accent;
            btnAddSub.ForeColor = Color.White;
            G.StyleRoundedButton(btnAddSub, 6);
            btnAddSub.Click += delegate { OnAddSub(); };
            addBar.Controls.Add(btnAddSub);

            subList = MakeListView(new[]
            {
                new Tuple<string, int>("平台", 84),
                new Tuple<string, int>("群号", 108),
                new Tuple<string, int>("主播/账号ID", 148),
                new Tuple<string, int>("名称", 290),
                new Tuple<string, int>("类型", 96)
            });
            subList.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (subSortCol == e.Column) subSortAsc = !subSortAsc;
                else { subSortCol = e.Column; subSortAsc = true; }
                RenderSubs();
            };
            subManagePanel.Controls.Add(subList);
            subManagePanel.Controls.SetChildIndex(subList, 0);

            tabPushBtn.Click += delegate { SwitchSubTab(true); };
            tabSubBtn.Click += delegate { SwitchSubTab(false); };
            SwitchSubTab(true);
            G.ApplyDarkThemeRecursive(this);
        }

        private static Label MakeFilterLbl(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Font = new Font("Microsoft YaHei UI", 8.8f)
            };
        }

        private static ComboBox MakeFilterCombo(int x, int y, int w)
        {
            var cb = new ComboBox
            {
                Location = new Point(x, y),
                Width = w,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.8f)
            };
            G.StyleDarkCombo(cb);
            return cb;
        }

        private static TextBox MakeFilterTextBox(int x, int y, int w, string tip)
        {
            var tb = new TextBox
            {
                Location = new Point(x, y),
                Width = w,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 8.8f)
            };
            G.StyleDarkTextBox(tb);
            if (!string.IsNullOrEmpty(tip))
            {
                var cue = new Label
                {
                    Text = tip,
                    ForeColor = MainForm.FgDim,
                    BackColor = MainForm.Deep,
                    AutoSize = false,
                    Location = new Point(3, 2),
                    Size = new Size(Math.Max(20, w - 6), 18),
                    Font = new Font("Microsoft YaHei UI", 8f)
                };
                tb.Controls.Add(cue);
                Action sync = delegate { cue.Visible = tb.Text.Length == 0 && !tb.Focused; };
                tb.TextChanged += delegate { sync(); };
                tb.GotFocus += delegate { sync(); };
                tb.LostFocus += delegate { sync(); };
                sync();
            }
            return tb;
        }

        private void SwitchSubTab(bool showPush)
        {
            pushSubPanel.Visible = showPush;
            subManagePanel.Visible = !showPush;
            tabPushBtn.BackColor = showPush ? MainForm.Accent : MainForm.Card;
            tabPushBtn.ForeColor = showPush ? Color.White : MainForm.FgDim;
            tabSubBtn.BackColor = !showPush ? MainForm.Accent : MainForm.Card;
            tabSubBtn.ForeColor = !showPush ? Color.White : MainForm.FgDim;
            tabPushBtn.Invalidate();
            tabSubBtn.Invalidate();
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
            G.StyleRoundedButton(b, 6);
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
                    else if (txt.IndexOf("skip", StringComparison.OrdinalIgnoreCase) >= 0)
                        tc = MainForm.FgDim;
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

        internal static string FormatSubsSummary(int total, Dictionary<string, int> bySite)
        {
            if (bySite == null) return "订阅总数：" + total;
            var active = bySite.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => kv.Key + ":" + kv.Value).ToArray();
            string parts = active.Length == 0 ? "无" : string.Join(" / ", active);
            return "订阅总数：" + total + "（" + parts + "）";
        }

        private static void SyncDynamicCombo(ComboBox box, string allLabel, IEnumerable<string> values)
        {
            if (box == null || box.IsDisposed) return;
            string prev = box.SelectedIndex > 0 && box.SelectedItem != null ? box.SelectedItem.ToString() : null;
            var distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
            box.BeginUpdate();
            try
            {
                box.Items.Clear();
                box.Items.Add(allLabel);
                foreach (string v in distinct) box.Items.Add(v);
                if (prev != null)
                {
                    int idx = box.Items.IndexOf(prev);
                    box.SelectedIndex = idx >= 0 ? idx : 0;
                }
                else box.SelectedIndex = 0;
            }
            finally { box.EndUpdate(); }
        }

        public void RefreshAsync()
        {
            if (refreshing || IsDisposed) return;
            refreshing = true;
            suppressAutoRenewEvent = true;
            try { autoRenewSwitch.SetCheckedSilent(G.CfgGet("AutoRenewCookie") == "1"); }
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
                            subsText = FormatSubsSummary(total, bySite);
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
                        : string.Format("状态：{0}（升级新版 DDBOT 并开启 admin.enable 可看推送记录）\r\n{1}   {2}",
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

                                suppressFilterEvents = true;
                                try
                                {
                                    SyncDynamicCombo(pushTypeBox, "全部类型", new[] { "live", "news" }.Concat(pushes.Select(x => x.Type)));
                                    SyncDynamicCombo(pushGroupBox, "全部群号", pushes.Where(x => x.GroupCode > 0).Select(x => x.GroupCode.ToString()));
                                    SyncDynamicCombo(subFilterGroup, "全部群号", subs.Where(x => x.GroupCode > 0).Select(x => x.GroupCode.ToString()));
                                    SyncDynamicCombo(subFilterType, "全部类型", new[] { "live", "news", "all" }.Concat(subs.Select(x => x.Type)));
                                }
                                finally { suppressFilterEvents = false; }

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

        internal static List<PushItem> FilterAndSortPushes(
            IEnumerable<PushItem> source, string site, string type, string groupText, string statusFilter, string query, int sortCol, bool sortAsc)
        {
            if (source == null) return new List<PushItem>();
            string q = (query ?? "").Trim();
            var list = new List<PushItem>();
            foreach (PushItem p in source)
            {
                if (!string.IsNullOrEmpty(site) && !string.Equals(p.Site, site, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(type) && !string.Equals(p.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(groupText) && !string.Equals(p.GroupCode.ToString(), groupText, StringComparison.OrdinalIgnoreCase)) continue;
                if (statusFilter == "sent" && !string.Equals(p.Status, "sent", StringComparison.OrdinalIgnoreCase)) continue;
                if (statusFilter == "failed" && (p.Status ?? "").IndexOf("fail", StringComparison.OrdinalIgnoreCase) < 0 && !(p.Status ?? "").Contains("失败")) continue;
                if (statusFilter == "skipped" && (p.Status ?? "").IndexOf("skip", StringComparison.OrdinalIgnoreCase) < 0 && !(p.Status ?? "").Contains("跳过")) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (p.Target ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || (p.Summary ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || (p.Site ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || p.GroupCode.ToString().Contains(q);
                    if (!hit) continue;
                }
                list.Add(p);
            }
            if (sortCol >= 0)
            {
                list.Sort(delegate(PushItem a, PushItem b)
                {
                    int cmp = 0;
                    if (sortCol == 0) cmp = string.Compare(a.Time ?? "", b.Time ?? "", StringComparison.Ordinal);
                    else if (sortCol == 1) cmp = string.Compare(a.Site ?? "", b.Site ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 2) cmp = string.Compare(a.Type ?? "", b.Type ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 3) cmp = a.GroupCode.CompareTo(b.GroupCode);
                    else if (sortCol == 4) cmp = string.Compare(a.Target ?? "", b.Target ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 5) cmp = string.Compare(a.Status ?? "", b.Status ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 6) cmp = string.Compare(a.Summary ?? "", b.Summary ?? "", StringComparison.OrdinalIgnoreCase);
                    return sortAsc ? cmp : -cmp;
                });
            }
            return list;
        }

        internal static List<SubItem> FilterAndSortSubs(
            IEnumerable<SubItem> source, string site, string groupText, string type, string query, int sortCol, bool sortAsc)
        {
            if (source == null) return new List<SubItem>();
            string q = (query ?? "").Trim();
            var list = new List<SubItem>();
            foreach (SubItem s in source)
            {
                if (!string.IsNullOrEmpty(site) && !string.Equals(s.Site, site, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(groupText) && !string.Equals(s.GroupCode.ToString(), groupText, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(type) && !string.Equals(s.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (s.ID ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || (s.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || (s.Site ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                        || s.GroupCode.ToString().Contains(q);
                    if (!hit) continue;
                }
                list.Add(s);
            }
            if (sortCol >= 0)
            {
                list.Sort(delegate(SubItem a, SubItem b)
                {
                    int cmp = 0;
                    if (sortCol == 0) cmp = string.Compare(a.Site ?? "", b.Site ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 1) cmp = a.GroupCode.CompareTo(b.GroupCode);
                    else if (sortCol == 2) cmp = string.Compare(a.ID ?? "", b.ID ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 3) cmp = string.Compare(a.Name ?? "", b.Name ?? "", StringComparison.OrdinalIgnoreCase);
                    else if (sortCol == 4) cmp = string.Compare(a.Type ?? "", b.Type ?? "", StringComparison.OrdinalIgnoreCase);
                    return sortAsc ? cmp : -cmp;
                });
            }
            return list;
        }

        private void RenderPushes()
        {
            if (pushList == null || pushList.IsDisposed) return;
            string site = pushSiteBox.SelectedIndex > 0 ? pushSiteBox.SelectedItem.ToString() : "";
            string type = pushTypeBox.SelectedIndex > 0 ? pushTypeBox.SelectedItem.ToString() : "";
            string grp = pushGroupBox.SelectedIndex > 0 ? pushGroupBox.SelectedItem.ToString() : "";
            string st = pushStatusBox.SelectedIndex == 1 ? "sent" : (pushStatusBox.SelectedIndex == 2 ? "failed" : (pushStatusBox.SelectedIndex == 3 ? "skipped" : ""));
            string q = pushSearchBox == null ? "" : pushSearchBox.Text;

            List<PushItem> rows = FilterAndSortPushes(cachedPushes, site, type, grp, st, q, pushSortCol, pushSortAsc);
            if (pushCountLabel != null)
                pushCountLabel.Text = string.Format("显示 {0} / 共 {1} 条（点击列头排序）", rows.Count, cachedPushes.Count);

            pushList.BeginUpdate();
            try
            {
                pushList.Items.Clear();
                foreach (PushItem p in rows)
                {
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
            string grp = subFilterGroup.SelectedIndex > 0 ? subFilterGroup.SelectedItem.ToString() : "";
            string type = subFilterType.SelectedIndex > 0 ? subFilterType.SelectedItem.ToString() : "";
            string q = subSearchBox == null ? "" : subSearchBox.Text;

            List<SubItem> rows = FilterAndSortSubs(cachedSubs, site, grp, type, q, subSortCol, subSortAsc);
            if (subCountLabel != null)
                subCountLabel.Text = string.Format("显示 {0} / 共 {1} 条（点击列头排序）", rows.Count, cachedSubs.Count);

            subList.BeginUpdate();
            try
            {
                subList.Items.Clear();
                foreach (SubItem s in rows)
                {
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
                "确定清理 7 天前的 .log 历史日志吗？\r\n只删旧日志文件，不会碰配置和数据库。",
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
