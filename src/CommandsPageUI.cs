using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DDBOTManager
{
    /// R35：命令定制页（嵌入主窗）。只生成并复制命令文本，不发送、不执行。
    public class CommandsPage : Panel
    {
        class Row
        {
            public string Section, Title;
            public string[] Keywords;
            public Func<string> Build;
            public Func<string> Error;
            public Control[] Inputs;
            public TextBox Preview;
            public Button Copy;
            public Panel Line;
        }

        class Head
        {
            public string Name;
            public Panel Box;
        }

        readonly List<Row> rows = new List<Row>();
        readonly List<Head> heads = new List<Head>();
        Panel scroll;
        Panel headPanel;   // R40：页头（Top 停靠），ScrollLayout 用它计算 scroll 的 Top
        TextBox search, prefix;
        Label status;
        internal Control WatchIdBox;
        private bool relayoutBusy = false;

        public CommandsPage()
        {
            Dock = DockStyle.Fill;
            BackColor = MainForm.Back;
            ForeColor = MainForm.Fg;
            Font = new Font("Microsoft YaHei UI", 9f);

            var head = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = MainForm.Back };
            headPanel = head;
            Controls.Add(head);
            head.Controls.Add(new Label
            {
                Text = "命令定制",
                Location = new Point(18, 8),
                Size = new Size(160, 26),
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                ForeColor = MainForm.Fg
            });
            head.Controls.Add(new Label
            {
                Text = "生成后复制，到 QQ 群或私聊机器人发送。本页只复制文本，不会发送或执行任何命令。",
                Location = new Point(18, 34),
                Size = new Size(640, 20),
                ForeColor = MainForm.FgDim
            });
            head.Controls.Add(new Label { Text = "前缀", Location = new Point(18, 59), Size = new Size(34, 20), ForeColor = MainForm.FgDim });
            prefix = new TextBox
            {
                Location = new Point(54, 57), Size = new Size(42, 22),
                Text = CommandBuilder.Prefix, TextAlign = HorizontalAlignment.Center,
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(prefix);
            prefix.TextChanged += delegate
            {
                string err;
                if (!CommandBuilder.SetPrefix(prefix.Text, out err)) { status.Text = err; return; }
                Refresh1();
            };
            head.Controls.Add(prefix);
            search = new TextBox
            {
                Location = new Point(120, 57), Size = new Size(320, 22),
                BackColor = MainForm.Deep, ForeColor = MainForm.Fg, BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(search);
            Cue(search, "搜索命令 / 用途");
            search.TextChanged += delegate { Relayout(); };
            head.Controls.Add(search);

            status = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, ForeColor = MainForm.FgDim, Padding = new Padding(18, 0, 0, 0) };
            Controls.Add(status);

            scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = MainForm.Back };
            Controls.Add(scroll);
            scroll.Dock = DockStyle.None;
            Resize += delegate { Relayout(); };
            scroll.ClientSizeChanged += delegate { Relayout(); };

            BuildAll();
            ScrollLayout();
            Relayout();
            Refresh1();
            G.ApplyDarkThemeRecursive(this);
            HandleCreated += delegate { G.ApplyDarkThemeRecursive(this); Relayout(); };
        }

        /// R40：按 head.Bottom / status.Top 显式定位滚动区（不依赖 Dock 处理顺序）
        internal void ScrollLayout()
        {
            try
            {
                if (scroll == null || headPanel == null || status == null) return;
                int top = headPanel.Bottom;
                int bottom = ClientSize.Height - status.Height;
                scroll.SetBounds(0, top, ClientSize.Width, Math.Max(1, bottom - top));
            }
            catch { }
        }

        /// 占位提示：不写入 Text，避免占位符被当成命令参数
        static void Cue(TextBox t, string cue)
        {
            var l = new Label
            {
                Text = cue,
                ForeColor = MainForm.FgDim,
                BackColor = t.BackColor,
                AutoSize = false,
                Location = new Point(2, 3),
                Size = new Size(Math.Max(20, t.Width - 4), 18)
            };
            t.Controls.Add(l);
            Action sync = delegate { l.Visible = t.Text.Length == 0 && !t.Focused; };
            t.TextChanged += delegate { sync(); };
            t.GotFocus += delegate { sync(); };
            t.LostFocus += delegate { sync(); };
            sync();
        }

        int ContentWidth()
        {
            int w = scroll == null ? 720 : scroll.ClientSize.Width - 36;
            return Math.Max(520, w);
        }

        TextBox Input(int w, string def, string cue)
        {
            var t = new TextBox
            {
                Size = new Size(w, 24),
                Text = def ?? "",
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                BorderStyle = BorderStyle.FixedSingle
            };
            G.StyleDarkTextBox(t);
            if (!string.IsNullOrEmpty(cue)) Cue(t, cue);
            return t;
        }

        ComboBox Combo(int w, string[] items, int sel)
        {
            var c = new ComboBox
            {
                Size = new Size(w, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                FlatStyle = FlatStyle.Flat
            };
            c.Items.AddRange(items);
            if (items.Length > 0) c.SelectedIndex = Math.Max(0, Math.Min(sel, items.Length - 1));
            G.StyleDarkCombo(c);
            return c;
        }

        CheckBox Chk(int w, string text)
        {
            var ck = new CheckBox
            {
                Size = new Size(w, 22),
                Text = text,
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card,
                FlatStyle = FlatStyle.Flat
            };
            G.StyleDarkCheckBox(ck);
            return ck;
        }

        void EnsureHead(string section)
        {
            foreach (Head h in heads) if (h.Name == section) return;
            var box = new Panel { BackColor = MainForm.Back, Width = ContentWidth(), Height = 30 };
            box.Controls.Add(new Label
            {
                Text = section,
                Location = new Point(2, 4),
                Size = new Size(400, 22),
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = MainForm.AccentSoft
            });
            scroll.Controls.Add(box);
            heads.Add(new Head { Name = section, Box = box });
        }

        void AddRow(string section, string title, string[] keywords, Control[] inputs, Func<string> build, Func<string> error)
        {
            var line = new Panel { BackColor = MainForm.Card, Width = ContentWidth(), Height = 60 };
            G.StyleRoundedCard(line, 8, MainForm.Card, MainForm.Line);
            line.Controls.Add(new Label { Text = title, Location = new Point(14, 10), Size = new Size(142, 22), ForeColor = MainForm.Fg, BackColor = MainForm.Card });
            var prev = new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                Font = new Font("Consolas", 9f),
                Location = new Point(162, 34),
                Size = new Size(ContentWidth() - 162 - 98, 22)
            };
            G.StyleDarkTextBox(prev);
            line.Controls.Add(prev);
            var copy = new Button
            {
                Text = "复制",
                Location = new Point(ContentWidth() - 90, 8),
                Size = new Size(76, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = MainForm.Accent,
                ForeColor = Color.White
            };
            copy.FlatAppearance.BorderSize = 0;
            copy.FlatAppearance.MouseOverBackColor = MainForm.AccentSoft;
            G.StyleRoundedButton(copy, 6);
            line.Controls.Add(copy);

            var row = new Row { Section = section, Title = title, Keywords = keywords, Build = build, Error = error, Inputs = inputs, Preview = prev, Copy = copy, Line = line };
            copy.Click += delegate { CopyRow(row); };
            foreach (Control c in inputs)
            {
                line.Controls.Add(c);
                var tb = c as TextBox; if (tb != null) tb.TextChanged += delegate { Refresh1(); };
                var cb = c as ComboBox; if (cb != null) cb.SelectedIndexChanged += delegate { Refresh1(); };
                var ck = c as CheckBox; if (ck != null) ck.CheckedChanged += delegate { Refresh1(); };
            }
            scroll.Controls.Add(line);
            rows.Add(row);
        }

        void CopyRow(Row r)
        {
            string cmd = r.Build();
            if (string.IsNullOrEmpty(cmd))
            {
                r.Preview.ForeColor = MainForm.Danger;
                r.Preview.Text = r.Error() ?? "参数不完整";
                status.Text = "未生成：请先补齐参数";
                return;
            }
            try
            {
                Clipboard.SetDataObject(cmd, true);
                r.Preview.ForeColor = MainForm.Fg;
                r.Preview.Text = cmd;
                status.Text = "已复制：" + cmd;
            }
            catch (Exception ex)
            {
                r.Preview.ForeColor = MainForm.Danger;
                r.Preview.Text = "复制失败：" + ex.Message;
            }
        }

        void Refresh1()
        {
            foreach (Row r in rows)
            {
                string cmd = r.Build();
                if (!string.IsNullOrEmpty(cmd))
                {
                    r.Preview.ForeColor = MainForm.Fg;
                    r.Preview.Text = cmd;
                    r.Copy.Enabled = true;
                    r.Copy.BackColor = MainForm.Accent;
                    r.Copy.ForeColor = Color.White;
                    r.Copy.FlatAppearance.BorderSize = 0;
                }
                else
                {
                    r.Preview.ForeColor = MainForm.FgDim;
                    r.Preview.Text = r.Error() ?? "";
                    r.Copy.Enabled = false;
                    r.Copy.BackColor = MainForm.Deep;
                    r.Copy.ForeColor = MainForm.FgDim;
                    r.Copy.FlatAppearance.BorderSize = 1;
                    r.Copy.FlatAppearance.BorderColor = MainForm.Line;
                }
                r.Copy.Invalidate();
            }
        }

        string Query()
        {
            return search == null ? "" : search.Text.Trim().ToLowerInvariant();
        }

        static bool Hit(Row r, string q)
        {
            if (q.Length == 0) return true;
            if (r.Title.ToLowerInvariant().Contains(q)) return true;
            if (r.Section.ToLowerInvariant().Contains(q)) return true;
            if (r.Keywords != null)
                foreach (string k in r.Keywords) if (k.ToLowerInvariant().Contains(q)) return true;
            return false;
        }

        /// 过滤 + 重排：分区标题与行一起移动；不匹配的行必须隐藏（R40：
        /// 旧实现只设匹配行 Visible=true，从不隐藏不匹配行——搜索“日志”后 25 行仍全可见）
        internal void Relayout()
        {
            if (relayoutBusy) return;
            relayoutBusy = true;
            try
            {
                ScrollLayout();   // R40：滚动区随 head/status 位置同步
                if (search != null && headPanel != null && headPanel.ClientSize.Width > 320)
                {
                    search.Width = Math.Min(420, Math.Max(220, headPanel.ClientSize.Width - 156));
                }
                int width = ContentWidth();
                string q = Query();
                foreach (Row r in rows) r.Line.Visible = Hit(r, q);
                int y = 6;
                foreach (Head h in heads)
                {
                    bool any = false;
                    foreach (Row r in rows) if (r.Section == h.Name && r.Line.Visible) { any = true; break; }
                    h.Box.Visible = any;
                    if (!any) continue;
                    h.Box.Left = 18;
                    h.Box.Width = width;
                    h.Box.Top = y;
                    y += h.Box.Height + 2;
                    foreach (Row r in rows)
                    {
                        if (r.Section != h.Name || !r.Line.Visible) continue;
                        r.Line.Left = 18;
                        r.Line.Width = width;
                        r.Line.Top = y;
                        LayoutRow(r, width);
                        y += r.Line.Height + 8;
                    }
                    y += 4;
                }
            }
            finally { relayoutBusy = false; }
        }

        /// 输入放不下自动折行；预览与复制按钮始终在可用宽度内
        static void LayoutRow(Row r, int width)
        {
            int x = 162, line = 0, limit = width - 102;
            foreach (Control c in r.Inputs)
            {
                if (x + c.Width > limit && x > 162) { x = 162; line++; }
                c.Location = new Point(x, 8 + line * 28);
                x += c.Width + 8;
            }
            int bottom = 8 + line * 28 + 24;
            r.Preview.Location = new Point(162, bottom + 6);
            r.Preview.Size = new Size(Math.Max(120, width - 162 - 100), 22);
            r.Copy.Location = new Point(width - 90, 8);
            r.Line.Height = bottom + 6 + 22 + 10;
        }

        internal string BuildRowForTest(int i) { return rows[i].Build(); }
        internal void CopyForTest(int i) { CopyRow(rows[i]); }
        internal int RowCountForTest { get { return rows.Count; } }
        internal bool CopyEnabledForTest(int i) { return rows[i].Copy.Enabled; }
        internal string PreviewForTest(int i) { return rows[i].Preview.Text; }
        internal void SearchForTest(string q) { search.Text = q; Relayout(); }
        internal Rectangle RowBoundsForTest(int i) { return rows[i].Line.Bounds; }

        void BuildAll()
        {
            // ---- 订阅 / 退订（独立模块）----
            foreach (bool unwatch in new[] { false, true })
            {
                bool uw = unwatch;
                EnsureHead("订阅 / 退订");
                var id = Input(120, "", "UID/账号");
                if (!uw) WatchIdBox = id;
                var site = Combo(110, CommandBuilder.Sites, 0);
                var news = Chk(96, "动态");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false;
                priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("订阅 / 退订", uw ? "退订" : "订阅",
                    new[] { "watch", "unwatch", "订阅", "退订", "直播", "动态", "私聊" },
                    new Control[] { id, site, news, priv, grp },
                    delegate { string e; return CommandBuilder.Watch(uw, (string)site.SelectedItem, news.Checked, priv.Checked, grp.Text, id.Text, out e); },
                    delegate { string e; CommandBuilder.Watch(uw, (string)site.SelectedItem, news.Checked, priv.Checked, grp.Text, id.Text, out e); return e; });
            }
            {
                EnsureHead("订阅 / 退订");
                var site = Combo(110, CommandBuilder.Sites, 0);
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false;
                priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("订阅 / 退订", "查看订阅列表", new[] { "list", "列表", "订阅" },
                    new Control[] { site, priv, grp },
                    delegate { string e; return CommandBuilder.List((string)site.SelectedItem, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.List((string)site.SelectedItem, priv.Checked, grp.Text, out e); return e; });
            }

            // ---- 推送配置 ----
            {
                EnsureHead("推送配置");
                var id = Input(110, "", "订阅 ID");
                var on = Chk(60, "开");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false; priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("推送配置", "直播 @全体", new[] { "config", "at_all", "@全体" },
                    new Control[] { id, on, priv, grp },
                    delegate { string e; return CommandBuilder.ConfigAtAll(id.Text, on.Checked, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.ConfigAtAll(id.Text, on.Checked, priv.Checked, grp.Text, out e); return e; });
            }
            {
                EnsureHead("推送配置");
                var id = Input(110, "", "订阅 ID");
                var act = Combo(100, new[] { "add", "remove", "show", "clear" }, 0);
                var qq = Input(150, "", "QQ号 空格分隔");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false; priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("推送配置", "直播 @指定成员", new[] { "config", "at", "@成员" },
                    new Control[] { id, act, qq, priv, grp },
                    delegate { string e; return CommandBuilder.ConfigAt(id.Text, (string)act.SelectedItem, qq.Text, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.ConfigAt(id.Text, (string)act.SelectedItem, qq.Text, priv.Checked, grp.Text, out e); return e; });
            }
            foreach (string key in new[] { "title_notify", "offline_notify" })
            {
                string k = key;
                EnsureHead("推送配置");
                var id = Input(110, "", "订阅 ID");
                var on = Chk(60, "开");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false; priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("推送配置", k == "title_notify" ? "标题变更推送" : "下播推送",
                    new[] { "config", k, "推送" }, new Control[] { id, on, priv, grp },
                    delegate { string e; return CommandBuilder.ConfigToggle(k, id.Text, on.Checked, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.ConfigToggle(k, id.Text, on.Checked, priv.Checked, grp.Text, out e); return e; });
            }
            {
                EnsureHead("推送配置");
                var id = Input(110, "", "订阅 ID");
                var sub = Combo(110, new[] { "type", "not_type", "text", "show", "clear" }, 0);
                var vals = Input(180, "", "值 空格分隔");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false; priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("推送配置", "动态过滤", new[] { "config", "filter", "过滤", "动态" },
                    new Control[] { id, sub, vals, priv, grp },
                    delegate { string e; return CommandBuilder.ConfigFilter(id.Text, (string)sub.SelectedItem, vals.Text, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.ConfigFilter(id.Text, (string)sub.SelectedItem, vals.Text, priv.Checked, grp.Text, out e); return e; });
            }

            // ---- 权限 ----
            {
                EnsureHead("权限");
                var cmd = Input(120, "watch", "命令名");
                var qq = Input(110, "", "QQ号");
                var rev = Chk(60, "撤销");
                var role = Chk(110, "群管理员");
                var priv = Chk(92, "私聊");
                var grp = Input(96, "", "群号");
                grp.Visible = false; priv.CheckedChanged += delegate { grp.Visible = priv.Checked; };
                AddRow("权限", "授权 / 撤销 / 授群管", new[] { "grant", "授权", "撤销", "群管理员" },
                    new Control[] { cmd, qq, rev, role, priv, grp },
                    delegate { string e; return CommandBuilder.Grant(cmd.Text, qq.Text, rev.Checked, role.Checked, priv.Checked, grp.Text, out e); },
                    delegate { string e; CommandBuilder.Grant(cmd.Text, qq.Text, rev.Checked, role.Checked, priv.Checked, grp.Text, out e); return e; });
            }
            foreach (bool en in new[] { true, false })
            {
                bool e0 = en;
                EnsureHead("权限");
                var cmd = Input(120, "watch", "命令名");
                var scope = Combo(150, new[] { "当前群", "私聊-指定群", "全局" }, 0);
                var grp = Input(96, "", "群号");
                grp.Visible = false;
                scope.SelectedIndexChanged += delegate { grp.Visible = scope.SelectedIndex == 1; };
                AddRow("权限", e0 ? "启用命令" : "禁用命令", new[] { e0 ? "enable" : "disable", "启用", "禁用", "全局" },
                    new Control[] { cmd, scope, grp },
                    delegate
                    {
                        string e;
                        return CommandBuilder.EnableCmd(cmd.Text, e0, scope.SelectedIndex == 2, scope.SelectedIndex == 1, grp.Text, out e);
                    },
                    delegate
                    {
                        string e;
                        CommandBuilder.EnableCmd(cmd.Text, e0, scope.SelectedIndex == 2, scope.SelectedIndex == 1, grp.Text, out e); return e;
                    });
            }
            {
                EnsureHead("权限");
                var off = Chk(60, "关闭");
                var scope = Combo(150, new[] { "群内", "私聊-全局", "私聊-指定群" }, 0);
                var grp = Input(96, "", "群号");
                grp.Visible = false;
                scope.SelectedIndexChanged += delegate { grp.Visible = scope.SelectedIndex == 2; };
                AddRow("权限", "沉默模式", new[] { "silence", "沉默" }, new Control[] { off, scope, grp },
                    delegate
                    {
                        string e;
                        string sc = scope.SelectedIndex == 0 ? "group" : (scope.SelectedIndex == 1 ? "privateGlobal" : "privateGroup");
                        return CommandBuilder.Silence(off.Checked, sc, grp.Text, out e);
                    },
                    delegate { return "请选择作用范围"; });
            }
            {
                EnsureHead("权限");
                AddRow("权限", "查看管理员", new[] { "admin", "管理员" }, new Control[0],
                    delegate { return CommandBuilder.Admin(); }, delegate { return null; });
            }

            // ---- 管理与诊断 ----
            EnsureHead("管理与诊断");
            AddRow("管理与诊断", "设置管理员(首次)", new[] { "whosyourdaddy", "认主" }, new Control[0],
                delegate { return CommandBuilder.Simple("whosyourdaddy"); }, delegate { return null; });
            AddRow("管理与诊断", "BOT 信息", new[] { "sysinfo", "信息" }, new Control[0],
                delegate { return CommandBuilder.Simple("sysinfo"); }, delegate { return null; });
            AddRow("管理与诊断", "连通测试", new[] { "ping", "连通" }, new Control[0],
                delegate { return CommandBuilder.Simple("ping"); }, delegate { return null; });
            {
                var n = Input(80, "10", "");
                var kw = Input(160, "", "关键字(可选)");
                AddRow("管理与诊断", "查日志", new[] { "log", "日志" }, new Control[] { n, kw },
                    delegate { string e; return CommandBuilder.LogCmd(n.Text, kw.Text, out e); },
                    delegate { string e; CommandBuilder.LogCmd(n.Text, kw.Text, out e); return e; });
            }
            {
                var g = Input(110, "", "群号");
                var f = Chk(110, "强制清数据");
                AddRow("管理与诊断", "退出群", new[] { "quit", "退群" }, new Control[] { g, f },
                    delegate { string e; return CommandBuilder.Quit(g.Text, f.Checked, out e); },
                    delegate { string e; CommandBuilder.Quit(g.Text, f.Checked, out e); return e; });
            }
            {
                var m = Combo(110, new[] { "查看", "公开", "私人", "审核" }, 0);
                AddRow("管理与诊断", "运行模式", new[] { "mode", "模式" }, new Control[] { m },
                    delegate { string e; return CommandBuilder.Mode(m.SelectedIndex == 0 ? "" : (string)m.SelectedItem, out e); },
                    delegate { string e; CommandBuilder.Mode(m.SelectedIndex == 0 ? "" : (string)m.SelectedItem, out e); return e; });
            }
            foreach (bool friend in new[] { true, false })
            {
                bool fr = friend;
                var act = Combo(110, new[] { "查看", "同意", "拒绝", "全部同意", "全部拒绝" }, 0);
                var id = Input(90, "", "申请ID");
                AddRow("管理与诊断", fr ? "好友申请" : "群邀请", new[] { fr ? "好友申请" : "群邀请", "审核" },
                    new Control[] { act, id },
                    delegate
                    {
                        string e;
                        string a = act.SelectedIndex == 0 ? "view" : act.SelectedIndex == 1 ? "accept" : act.SelectedIndex == 2 ? "reject" : act.SelectedIndex == 3 ? "allAccept" : "allReject";
                        return CommandBuilder.RequestCmd(fr, a, id.Text, out e);
                    },
                    delegate
                    {
                        string e;
                        string a = act.SelectedIndex == 0 ? "view" : act.SelectedIndex == 1 ? "accept" : act.SelectedIndex == 2 ? "reject" : act.SelectedIndex == 3 ? "allAccept" : "allReject";
                        CommandBuilder.RequestCmd(fr, a, id.Text, out e); return e;
                    });
            }
            AddRow("管理与诊断", "检测异常订阅", new[] { "检测异常订阅", "异常" }, new Control[0],
                delegate { return CommandBuilder.Simple("检测异常订阅"); }, delegate { return null; });
            {
                var scope = Combo(150, new[] { "异常订阅", "指定群" }, 0);
                var gs = Input(150, "", "群号,群号");
                var site = Combo(120, new[] { "全部平台", "bilibili", "douyu", "huya", "acfun", "youtube", "weibo", "twitcasting", "twitter", "douyin" }, 0);
                var type = Combo(110, new[] { "全部类型", "live", "news" }, 0);
                gs.Visible = false;
                scope.SelectedIndexChanged += delegate { gs.Visible = scope.SelectedIndex == 1; };
                AddRow("管理与诊断", "清除订阅", new[] { "清除订阅", "清理" }, new Control[] { scope, gs, site, type },
                    delegate
                    {
                        string e;
                        return CommandBuilder.ClearSub(scope.SelectedIndex == 0, gs.Text,
                            site.SelectedIndex == 0 ? "" : (string)site.SelectedItem,
                            type.SelectedIndex == 0 ? "" : (string)type.SelectedItem, out e);
                    },
                    delegate
                    {
                        string e;
                        CommandBuilder.ClearSub(scope.SelectedIndex == 0, gs.Text,
                            site.SelectedIndex == 0 ? "" : (string)site.SelectedItem,
                            type.SelectedIndex == 0 ? "" : (string)type.SelectedItem, out e);
                        return e;
                    });
            }
            AddRow("管理与诊断", "退订更新通知", new[] { "退订更新", "更新通知" }, new Control[0],
                delegate { return CommandBuilder.Simple("退订更新"); }, delegate { return null; });

            // ---- 帮助 ----
            EnsureHead("帮助");
            {
                var cmd = Input(140, "watch", "命令名");
                AddRow("帮助", "命令帮助(-h)", new[] { "help", "帮助" }, new Control[] { cmd },
                    delegate { string e; return CommandBuilder.Help(cmd.Text, out e); },
                    delegate { string e; CommandBuilder.Help(cmd.Text, out e); return e; });
            }
        }
    }
}
